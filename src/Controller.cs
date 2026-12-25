// Логика: слежение за подключением, запись настроек, поиск, проверка посадки, здоровье слуха.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PixelBuds
{
    public enum Link { NoRadio, NotPaired, Disconnected, Connecting, Connected }

    /// Оценка посадки. Unworn — наушник отказался начинать проверку, Unknown — не смог измерить или не ответил.
    public enum Seal { Unknown, Good, Loose, Noisy, Unworn, InCase }

    /// Проверять посадку нельзя. Текст — для пользователя.
    public class FitException : Exception
    {
        public FitException(string ru, string en) : base(L.T(ru, en)) { }
        public static FitException NoSound() { return new FitException("Звук компьютера не идёт в наушники. Подключите их и проверьте ещё раз.", "PC audio isn’t going to the earbuds. Connect them and check again."); }
    }

    public class Controller
    {
        public readonly Config Config;
        public readonly bool Demo;
        public volatile BudsState State = new BudsState();
        public readonly ProximityScanner Scanner = new ProximityScanner();
        public readonly AutoConnect Auto = new AutoConnect(DateTime.UtcNow);
        public BtDevice Device { get; private set; }
        public Link Link { get; private set; }

        public event Action Changed = delegate { };
        public event Action<string> Toast = delegate { };       // короткое сообщение внизу окна
        public event Action<string> Notice = delegate { };      // уведомление Windows
        public event Action Appeared = delegate { };            // открыли кейс или достали наушники: пора показать карточку
        public event Action Vanished = delegate { };            // кейс закрыли или связь пропала

        public event Action Moved = delegate { };               // наушник достали из кейса или вернули в него
        public DateTime MovedAt { get; private set; }           // когда это было: крышка в этот миг точно открыта
        public const double Lifted = 4;                         // и сколько секунд после этого считать её открытой

        volatile MaestroClient client;
        FakeBuds fake;              // симулятор вместо наушников
        ulong clientAddress;
        volatile bool ready, opening, stop, holdRequested, resumed;
        volatile int openFails;
        DateTime nextOpen, connectingUntil, manualUntil, nextExposure, nextFitEnd, attemptAt, seenAt, otherAt;
        readonly Presence presence = new Presence();
        volatile bool calling;      // рядом открыли кейс, и мы вызываем наушники из него
        bool arriving, otherAudio, wasShut;
        bool taken;                 // при последнем отключении наушники были не в кейсе
        int lowWarned = 101;
        volatile int rejects;       // отказы по ключу подряд, без удачных подключений между ними
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        public Controller(Config cfg, bool demo) { Config = cfg; Demo = demo; Link = Link.Disconnected; }

        public string Name { get { var d = Device; return d == null ? "Pixel Buds Pro 2" : d.Name; } }
        /// Наушники на связи с этим ПК, даже если звук ещё подключается.
        public bool Here { get { return presence.Here; } }
        /// Рядом открыт кейс.
        public bool CaseOpen { get { return presence.Lid; } }
        /// Наушники достали или открыли кейс, вот-вот подключатся.
        public bool Arriving { get { return arriving; } }
        /// Свежий заряд скоро придёт.
        public bool Reading { get { return Arriving || Link == Link.Connected && !Blocked; } }
        /// Заряд нынешний, а не с прошлого раза. Наушники в открытом кейсе отвечают и до того, как подключат звук.
        public bool Live { get { return Link == Link.Connected || client != null && State.HasRuntime; } }
        /// Наушники уже сопряжены с этим ПК.
        public bool Known { get { return Demo || FindDevice() != null; } }
        /// Канал настроек открыт, значения прочитаны.
        public bool Ready { get { return client != null && ready; } }
        /// Наушники подключены, но канал настроек раз за разом не открывается.
        public bool Blocked { get { return Link == Link.Connected && !Ready && openFails >= 3; } }

        /// Наушники не узнают этот компьютер: подключиться можно, только сопрягая их заново.
        public bool KeyLost { get { return rejects >= 2; } }

        public void Start()
        {
            Auto.Hits = Config.Get("signalHits", 0);
            if (Demo)
            {
                seenAt = DateTime.UtcNow;
                Preview(Link.Connected);
                OpenClient();
                Appeared();
                return;
            }
            SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) { resumed = true; wake.Set(); } };
            Scanner.Lid += () => wake.Set();
            new Thread(Loop) { IsBackground = true, Name = "controller" }.Start();
        }

        /// Показывает интерфейс в заданном состоянии без наушников (демо и снимки экранов).
        public void Preview(Link link, bool keyLost = false, bool here = false, bool lid = false)
        {
            presence.Update(DateTime.UtcNow, here || link == Link.Connected, link == Link.Connected, false, true, lid, lid);
            arriving = presence.Arriving || lid && Config.Get("auto", true) && link != Link.Connected;
            seenAt = DateTime.UtcNow;
            rejects = keyLost ? 2 : 0;
            Device = link == Link.NotPaired || link == Link.NoRadio ? null : new BtDevice { Name = "Pixel Buds Pro 2", Paired = true, IsAudio = true };
            Link = link;
            Changed();
        }

        public void Stop()
        {
            stop = true;
            wake.Set();
            Scanner.Set(false);
            quit.Cancel();
            StopRing().Wait(1500);
            fitGate.Wait(2000);         // прерванная проверка посадки возвращает наушники в обычный режим
            var c = client;
            if (c != null) c.Close();
        }

        void Loop()
        {
            while (!stop)
            {
                try { Tick(); }
                catch (Exception e) { Log.Write("Ошибка цикла: " + e); }
                // Доставание наушников надо заметить сразу. Одна проверка занимает около миллисекунды.
                wake.WaitOne(Device == null || Link == Link.Connected && Ready ? 2000 : 400);
            }
        }

        BtDevice FindDevice()
        {
            string want = Config.Get("device", "");
            BtDevice best = null;
            foreach (var d in Bt.Devices())
            {
                if (!d.Paired) continue;
                if (d.Address.ToString("X12") == want) return d;
                if (d.LooksLikeBuds && (best == null || d.Connected)) best = d;
            }
            return best;
        }

        void Tick()
        {
            var now = DateTime.UtcNow;
            var old = Link;
            var dev = FindDevice();
            Device = dev;
            if (resumed) { resumed = false; rejects = 0; Auto.Restart(now); Scanner.Set(false); }
            if (holdRequested) { holdRequested = false; Auto.Hold(now); }

            // Судим по звуковому устройству, а не по радиоканалу: канал держит открытым и само приложение,
            // поэтому после «Отключить» в Windows наушники иначе выглядели бы подключёнными и оставались заняты.
            if (dev == null) Link = Bt.RadioOn() ? Link.NotPaired : Link.NoRadio;
            else if (BtAudio.Active(dev) ?? dev.Connected) Link = Link.Connected;
            else Link = now < connectingUntil ? Link.Connecting : Link.Disconnected;

            if (Link == Link.Connected || dev == null) rejects = 0;
            else if (old == Link.Connecting && Link == Link.Disconnected && Bt.KeyRejected(dev.Address, attemptAt))
            {
                bool manual = now < manualUntil, known = KeyLost;
                rejects += manual ? 2 : 1;      // при ручном подключении наушники точно не выключаются
                Log.Write("Наушники отвергли ключ сопряжения" + (manual ? " (ручное подключение)" : ""));
                Auto.OnRejected(now);
                if (KeyLost && !known && !manual) Notice(Stranger);
            }

            bool put, inside, cased;
            var st = State;
            lock (st) { put = st.LeftInCase || st.RightInCase; inside = st.HasRuntime && st.LeftInCase && st.RightInCase; cased = !st.HasRuntime || put; }
            // Если связь оборвал пользователь, крышка ни при чём.
            if (old == Link.Connected && Link != Link.Connected && put && !Auto.Held) Scanner.CaseShut();
            bool was = presence.Here, wasLid = presence.Lid, wasArriving = arriving, ours = now < attemptAt.AddSeconds(15);
            bool shut = Scanner.LidClosed, opened = dev != null && Link != Link.Connected && Scanner.TakeOpened();
            bool card = presence.Update(now, dev != null && dev.Connected, Link == Link.Connected, ours, cased, dev != null && Scanner.LidOpen, opened);
            if (opened)
            {
                seenAt = now;
                Renew();
                if (!was) { nextOpen = now; openFails = 0; }
                taken = false;
                Auto.Release();
                otherAudio = BtAudio.OtherActive(dev); otherAt = now;
                if (otherAudio) Log.Write("Наушники в кейсе не вызываю: звук идёт на другое Bluetooth-устройство");
                calling = !otherAudio;
            }
            // Наушники в открытом кейсе отвечают, но сами ПК не вызывают. Заряд узнаём, вызвав их.
            calling &= presence.Lid && Link != Link.Connected && Config.Get("auto", true) && !Auto.Held && !KeyLost && openFails < 4;
            arriving = presence.Arriving || calling && (now - seenAt).TotalSeconds < 10;
            if (wasLid && !presence.Lid) Auto.Settle(now);
            if (presence.Here && !was)
            {
                Log.Write("Наушники на связи" + (ours ? " по запросу ПК" : ""));
                if (!presence.Lid) { seenAt = now; Renew(); }
                // Свой канал открываем вслед за звуком: встречные соединения могли бы помешать ему подключиться.
                // Если звука нет дольше обычного, читаем заряд и без него.
                if (!ours) { nextOpen = now.AddSeconds(2.5); openFails = 0; }
            }
            if (card) Appeared();
            else if ((was || wasLid) && !presence.Here && !presence.Lid || shut && !wasShut && inside) Vanished();
            wasShut = shut;

            Auto.Enabled = Config.Get("auto", true);
            Auto.Near = Config.Get("near", true);
            Auto.Threshold = Config.Get("rssi", -62);
            Auto.Exact = Scanner.Exact;
            Scanner.Target = dev == null ? 0 : dev.Address;
            Scanner.Threshold = Auto.Near ? Auto.Threshold : -80;
            Listen(now, dev, inside);

            var c = client;
            if (Link == Link.Connected)
            {
                if (old != Link.Connected)
                {
                    Log.Write("Подключены: " + dev.Name);
                    if (Auto.OnConnected(now, now < manualUntil)) Config.Set("signalHits", Auto.Hits);
                    connectingUntil = DateTime.MinValue;
                    nextOpen = now.AddMilliseconds(300);
                    nextExposure = now.AddMinutes(1);
                    openFails = 0;
                }
                if (c != null && clientAddress != dev.Address) c.Close();
                else if (c == null && !opening && now >= nextOpen && !(inside && shut)) OpenClient();
                if (Ready && now >= nextExposure) { nextExposure = now.AddMinutes(30); CheckExposure(); }
                if (Ready && now >= nextFitEnd && (Config.Get("fitOpen", true) || Config.Get("fitVolume", -1) >= 0)) { nextFitEnd = now.AddSeconds(15); LeaveFit(); }
            }
            else
            {
                if (old == Link.Connected)
                {
                    bool inCase; lock (State) inCase = State.LeftInCase || State.RightInCase;
                    Log.Write("Отключены" + (inCase ? " (были в кейсе)" : ""));
                    taken = !inCase;
                    Auto.OnDisconnected(now, inCase);
                    lowWarned = 101;
                }
                if (!presence.Arriving && !calling) { if (c != null) c.Close(); }
                else if (c == null && !opening && now >= nextOpen)
                {
                    if (!presence.Here) attemptAt = now;
                    OpenClient();
                }
                int? rssi = Scanner.Rssi;
                if (dev != null && Link == Link.Disconnected && !presence.Arriving && !calling && !KeyLost && Auto.ShouldTry(now, rssi, shut && rssi == null && !taken))
                {
                    string why = rssi == null ? "сигнала не слышно" : "сигнал " + rssi + " дБм";
                    if (BtAudio.OtherActive(dev)) Log.Write("Автоподключение отложено: звук идёт на другое Bluetooth-устройство");
                    else { Log.Write("Автоподключение, " + why); BeginConnect(dev, false); }
                }
            }
            if (old != Link || was != presence.Here || wasLid != presence.Lid || wasArriving != arriving) Changed();
        }

        /// Слушаем рассылки, пока наушники не подключены. А если подключены, но лежат в открытом кейсе, ждём, когда его закроют.
        /// Почти непрерывно слушаем, только когда это нужно и никому не мешает.
        void Listen(DateTime now, BtDevice dev, bool inside)
        {
            bool popup = Config.Get("popup", true), on = dev != null && (Link != Link.Connected || inside) && (popup || Auto.Enabled && Auto.Near), keen = false;
            int hour = (int)(now - new DateTime(2020, 1, 1)).TotalHours;
            if ((presence.Lid || presence.Here) && Config.Get("caseAt", 0) != hour) Config.Set("caseAt", hour);
            if (on && popup && Link == Link.Disconnected && !presence.Here && !presence.Lid && hour - Config.Get("caseAt", 0) < 48)
            {
                if ((now - otherAt).TotalSeconds > 15) { otherAt = now; otherAudio = BtAudio.OtherActive(dev); }
                // Кейс открывают руками, а значит, мышь и клавиатура в этот миг свободны. Пока ими работают,
                // радио не занимаем: мышь тоже может быть на Bluetooth. В игре и на презентации карточка всё равно не появится.
                double idle = Win.IdleSeconds();
                keen = !otherAudio && idle > 1.5 && idle < 600 && !Win.Busy();
            }
            Scanner.Set(on, keen);
        }

        /// Новая встреча с наушниками: прежний заряд больше не считается свежим.
        void Renew() { if (client == null) State = Carry(State); }

        /// Кейс сообщает заряд, только когда в нём лежит наушник, поэтому его последнее значение помним и между запусками.
        BudsState Carry(BudsState old)
        {
            var st = new BudsState();
            lock (old) { st.Left.Level = old.Left.Level; st.Right.Level = old.Right.Level; st.Case.Level = old.Case.Level; }
            if (st.Case.Level < 0) st.Case.Level = Config.Get("case", -1);
            st.Left.Stale = st.Right.Stale = st.Case.Stale = true;
            return st;
        }

        void BeginConnect(BtDevice dev, bool manual)
        {
            attemptAt = DateTime.UtcNow;
            connectingUntil = attemptAt.AddSeconds(12);
            Link = Link.Connecting;
            Changed();
            if (BtAudio.Request(dev, true) >= 0) return;
            Log.Write("У наушников нет звуковых устройств Windows");
            // Профили мог отключить и сам пользователь, поэтому включаем их только по его нажатию.
            if (manual) Bt.EnableAudioServices(dev.Address);
        }

        static string Stranger { get { return L.T("Наушники не узнают этот компьютер. Сопрягите их заново.", "The earbuds don’t recognize this PC. Pair them again."); } }

        public void ConnectNow()
        {
            var d = Device;
            if (d == null) return;
            if (Demo)
            {
                Preview(Link.Connecting);
                Task.Delay(1500).ContinueWith(t => { if (stop) return; Preview(Link.Connected); OpenClient(); });
                return;
            }
            manualUntil = DateTime.UtcNow.AddSeconds(20);
            Log.Write("Подключение по кнопке");
            Task.Run(() =>
            {
                try { BeginConnect(d, true); wake.Set(); }
                catch (Exception e) { Log.Write("Подключение: " + e); Toast(L.T("Не удалось подключиться", "Couldn’t connect")); }
            });
            Task.Delay(15000).ContinueWith(t =>
            {
                if (Link == Link.Disconnected) Toast(KeyLost ? Stranger : L.T("Наушники не отвечают. Откройте кейс или наденьте их.", "The earbuds aren’t responding. Open the case or put them in your ears."));
            });
        }

        public void DisconnectNow()
        {
            var d = Device;
            if (d == null) return;
            if (Demo) { var now = client; Preview(Link.Disconnected); if (now != null) now.Close(); return; }
            holdRequested = true;
            Log.Write("Отключение по кнопке");
            nextOpen = DateTime.UtcNow.AddSeconds(20);
            Task.Run(() =>
            {
                try
                {
                    var c = client;
                    if (c != null) c.Close();
                    if (BtAudio.Request(d, false) <= 0) Toast(L.T("Не удалось отключиться", "Couldn’t disconnect"));
                    wake.Set();
                }
                catch (Exception e) { Log.Write("Отключение: " + e); Toast(L.T("Не удалось отключиться", "Couldn’t disconnect")); }
            });
        }

        // --- Сопряжение ---

        public bool IsPairing { get; private set; }
        public Func<string> PairError { get; private set; }     // текст ошибки на том языке, который выбран сейчас

        public void Pair()
        {
            if (IsPairing) return;
            IsPairing = true; PairError = null;
            var stale = Device;     // ещё сопряжены, но ключ не подходит: Windows не найдёт их, пока он не удалён
            Changed();
            Task.Run(() =>
            {
                Func<string> err;
                try
                {
                    err = stale == null || Bt.Forget(stale.Address) ? Pairing.FindAndPair() :
                        () => L.T("Не удалось удалить прежнее сопряжение. Удалите наушники в параметрах Bluetooth и попробуйте ещё раз.", "Couldn’t remove the old pairing. Remove the earbuds in Bluetooth settings and try again.");
                }
                catch (Exception e) { Log.Write("Сопряжение: " + e); err = () => L.T("Не удалось выполнить сопряжение. Попробуйте ещё раз.", "Couldn’t pair the earbuds. Try again."); }
                PairError = err; IsPairing = false;
                if (err == null)
                {
                    Config.Set("device", "");
                    Config.Set("signalHits", 0);
                    Notice(L.T("Наушники сопряжены, подключаюсь", "Earbuds paired, connecting"));
                    wake.Set();
                    // Windows ставит звуковое устройство несколько секунд и обычно подключает его сама.
                    Task.Delay(6000).ContinueWith(t => { if (Link == Link.Disconnected) ConnectNow(); });
                }
                Changed();
            });
        }

        // --- Канал настроек ---

        async void OpenClient()
        {
            opening = true;
            var dev = Device;
            var began = DateTime.UtcNow;
            MaestroClient c = null;
            try
            {
                var io = await Task.Run(() => Demo ? (IDuplex)(fake = new FakeBuds(fake)) : new RfcommLink(dev.Address, RfcommLink.Maestro)).ConfigureAwait(false);
                var st = Carry(State);
                c = new MaestroClient(io, st);
                bool read = false, placed = false, left = false, right = false;
                c.Changed += () =>
                {
                    if (!read && st.HasRuntime)
                    {
                        read = true;
                        string s;
                        lock (st) s = "левый " + st.Left.Level + (st.LeftInCase ? " в кейсе" : "") + ", правый " + st.Right.Level + (st.RightInCase ? " в кейсе" : "") + ", кейс " + st.Case.Level;
                        double ms = (DateTime.UtcNow - seenAt).TotalMilliseconds;
                        Log.Write("Заряд прочитан" + (ms < 60000 ? " через " + (int)ms + " мс: " : ": ") + s);     // позже минуты «через» уже ни о чём не говорит
                    }
                    CheckBattery();
                    if (st.HasRuntime)
                    {
                        bool l, r;
                        lock (st) { l = st.LeftInCase; r = st.RightInCase; }
                        bool moved = placed && (l != left || r != right);
                        placed = true; left = l; right = r;
                        if (moved)
                        {
                            MovedAt = DateTime.UtcNow;
                            Log.Write("Наушники: левый " + (l ? "в кейсе" : "снаружи") + ", правый " + (r ? "в кейсе" : "снаружи"));
                            Moved();
                            Task.Delay(TimeSpan.FromSeconds(Lifted + 0.1)).ContinueWith(x => Changed());
                        }
                    }
                    Changed();
                };
                c.Closed += () => OnClosed(c);
                State = st;
                clientAddress = dev.Address;
                client = c;
                await c.Start().ConfigureAwait(false);
                await EndFit(c).ConfigureAwait(false);      // прошлая проверка посадки могла оборваться вместе со связью
                ready = true;
                openFails = 0;
                Changed();
            }
            catch (Exception e)
            {
                openFails++;
                Log.Write("Канал управления: " + e.Message);
                // Кейс только что открыли: наушники ещё включаются. Не дождались ответа — вызываем снова без паузы.
                double pause = calling ? ((DateTime.UtcNow - began).TotalSeconds > 3 ? 0 : 1) : openFails < 2 ? 1 : openFails < 3 ? 5 : 30;
                nextOpen = DateTime.UtcNow.AddSeconds(pause);
                if (c != null) c.Close();
                Changed();
            }
            finally { opening = false; wake.Set(); }
        }

        void OnClosed(MaestroClient c)
        {
            if (client != c) return;
            client = null;
            ready = false;
            var t = DateTime.UtcNow.AddSeconds(4);
            if (t > nextOpen) nextOpen = t;
            if (Demo && !stop && Link == Link.Connected) Task.Delay(200).ContinueWith(x => OpenClient());      // без наушников за связью следить некому
            wake.Set();
            Changed();
        }

        void CheckBattery()
        {
            var s = State;
            int low = s.LowestBud, level;
            bool inCase, stale;
            lock (s) { inCase = s.LeftInCase && s.RightInCase; level = s.Case.Level; stale = s.Case.Stale; }
            if (!stale && level >= 0 && level != Config.Get("case", -1)) Config.Set("case", level);
            if (low < 0) return;
            if (inCase || low > 25) { lowWarned = 101; return; }
            int step = low <= 10 ? 10 : low <= 20 ? 20 : 101;
            if (step < lowWarned) { lowWarned = step; Notice(L.T("Заряд наушников: {0}%", "Earbud battery: {0}%", low)); }
        }

        // --- Настройки наушников ---

        readonly Dictionary<int, object> queued = new Dictionary<int, object>();
        readonly HashSet<int> writing = new HashSet<int>();

        /// Меняет настройку: интерфейс обновляется сразу, при отказе значение возвращается.
        /// Частые изменения (ползунки) схлопываются до последнего значения.
        public async void Set(int id, object value)
        {
            var c = client;
            if (c == null || !ready) { Toast(L.T("Наушники не подключены", "The earbuds aren’t connected")); return; }
            object before = c.State.Raw(id);
            c.State.Put(id, value);
            Changed();
            lock (queued) { queued[id] = value; if (!writing.Add(id)) return; }
            while (true)
            {
                object v;
                lock (queued)
                {
                    if (!queued.TryGetValue(id, out v)) { writing.Remove(id); break; }
                    queued.Remove(id);
                }
                try
                {
                    await c.Write(id, v);
                    before = v;
                    lock (queued) if (!queued.ContainsKey(id)) Log.Write("Настройка " + id + " принята наушниками");
                }
                catch (Exception e)
                {
                    Log.Write("Запись настройки " + id + ": " + e.Message);
                    lock (queued) if (queued.ContainsKey(id)) continue;     // уже выбрано новое значение
                    c.State.Put(id, before);
                    var r = e as RpcException;
                    Toast(r != null && r.Status == 9 ? L.T("Сначала наденьте наушники", "Put your earbuds in first") :
                          r != null ? L.T("Наушники не приняли настройку", "The earbuds didn’t accept this setting") : L.T("Нет связи с наушниками", "No connection to the earbuds"));
                }
            }
            Changed();
        }

        public void SetAnc(int mode) { Set(Sid.Anc, (long)mode); }

        public async void TakeAudio()
        {
            var c = client;
            if (c == null) return;
            try { await c.TakeAudio(true); Log.Write("Звук переключён сюда"); Toast(L.T("Звук переключён на этот компьютер", "Audio switched to this PC")); }
            catch (Exception e) { Log.Write("Переключение звука: " + e.Message); Toast(L.T("Не удалось переключить звук", "Couldn’t switch the audio")); return; }
            await Task.Delay(3000);
            // Снова разрешаем переключение, иначе телефон не смог бы забрать звонок.
            try { await c.TakeAudio(false); }
            catch (Exception e) { Log.Write("Возврат переключения: " + e.Message); }
        }

        // --- Поиск ---

        readonly SemaphoreSlim ringGate = new SemaphoreSlim(1);
        volatile Ringer ringer;
        volatile int ringEpoch;         // растёт при выходе со страницы: запоздавшая команда не включит сигнал
        readonly object ringState = new object();       // что звонит: меняют и экран, и ответы наушников
        public bool RingLeft { get; private set; }
        public bool RingRight { get; private set; }

        public async void Ring(bool left, bool right)
        {
            var dev = Device;
            if (dev == null || Link != Link.Connected) { Toast(L.T("Наушники не подключены", "The earbuds aren’t connected")); return; }
            int epoch = ringEpoch;
            RingLeft = left; RingRight = right;
            Changed();
            await ringGate.WaitAsync();
            try
            {
                await Task.Run(() =>
                {
                    if (epoch != ringEpoch) return;
                    var r = ringer;
                    if (r == null)
                    {
                        r = new Ringer(Demo ? (IDuplex)new FakeRinger() : new RfcommLink(dev.Address, RfcommLink.FastPair));
                        if (epoch != ringEpoch) { r.Close(); return; }
                        r.Status += (l, rr) =>
                        {
                            lock (ringState)
                            {
                                if (ringer != r || epoch != ringEpoch) return;      // со страницы уже ушли: запоздавший ответ ничего не меняет
                                RingLeft = l; RingRight = rr;
                            }
                            Log.Write("Сигнал поиска, ответ наушников: левый " + (l ? "звонит" : "молчит") + ", правый " + (rr ? "звонит" : "молчит"));
                            Changed();
                        };
                        r.Failed += m => { if (ringer != r) return; ringer = null; RingLeft = RingRight = false; r.Close(); Toast(m); Changed(); };
                        ringer = r;
                    }
                    r.Ring(left, right);
                });
            }
            catch (Exception e)
            {
                Log.Write("Звонок: " + e.Message);
                var r = ringer; ringer = null;
                if (r != null) r.Close();
                RingLeft = RingRight = false;
                Toast(L.T("Не удалось отправить команду", "Couldn’t send the command"));
                Changed();
            }
            finally { ringGate.Release(); }
        }

        public Task StopRing()
        {
            lock (ringState) { ringEpoch++; RingLeft = RingRight = false; }
            return Task.Run(() =>
            {
                ringGate.Wait();
                try
                {
                    var r = ringer; ringer = null;
                    if (r == null) return;
                    // «Стоп» отправляем всегда. По последнему ответу судить нельзя: он мог прийти на предыдущую команду.
                    try { r.Ring(false, false); Thread.Sleep(600); }     // команда должна уйти до закрытия канала
                    catch (Exception e) { Log.Write("Остановка сигнала: " + e.Message); }
                    r.Close();
                }
                finally { ringGate.Release(); }
            });
        }

        // --- Проверка посадки ---

        const int FitVolume = 50;       // при тихом звуке наушники находят слишком много шума
        readonly SemaphoreSlim fitGate = new SemaphoreSlim(1);
        readonly CancellationTokenSource quit = new CancellationTokenSource();
        bool fitStuck;                  // наушники не вышли из режима проверки, и об этом уже записано

        /// Пороги официального приложения: прилегание хорошее от 80 до 200, шум не больше 40. 255 — измерить не удалось.
        public static Seal Judge(float fit, float noise)
        {
            return fit >= 255 || noise >= 255 ? Seal.Unknown : noise > 40 ? Seal.Noisy : fit > 80 && fit <= 200 ? Seal.Good : Seal.Loose;
        }

        /// Проверяет, плотно ли сидят наушники. Каждый измеряет сам, пока в нём играет звук; done получает оценку, как только она готова (true — левый).
        /// FitException — проверять нельзя, и в ней сказано почему.
        public Task FitTest(Action<bool, Seal> done, CancellationToken stop)
        {
            return Task.Run(async () =>
            {
                await fitGate.WaitAsync(stop);      // прежняя проверка ещё возвращает наушники в обычный режим
                try { using (var any = CancellationTokenSource.CreateLinkedTokenSource(stop, quit.Token)) await FitRounds(done, any.Token); }
                finally { RestoreVolume(true); fitGate.Release(); }
            });
        }

        async Task FitRounds(Action<bool, Seal> done, CancellationToken stop)
        {
            var open = new List<bool> { true, false };      // кто ещё не проверен
            Action<bool, Seal> say = (left, seal) => { lock (open) open.Remove(left); done(left, seal); };
            for (int round = 1; ; round++)
            {
                var c = client;
                if (c == null || !ready) throw new FitException("Наушники не на связи. Подключите их и проверьте ещё раз.", "The earbuds aren’t connected. Connect them and check again.");
                Exception error = null;
                try { await FitRound(c, open, say, stop); }
                catch (Exception e) { error = e; }
                await EndFit(c);
                stop.ThrowIfCancellationRequested();
                if (error == null) return;
                bool lost = error is IOException || error is SocketException || error is ObjectDisposedException;
                if (!lost) ExceptionDispatchInfo.Capture(error).Throw();
                if (round == 3) throw new FitException("Связь с наушниками всё время прерывается. Сядьте ближе к компьютеру и проверьте ещё раз.", "The connection keeps dropping. Sit closer to the PC and check again.");
                // Когда наушники вставляют в уши, они могут поменяться ролями, и связь на несколько секунд рвётся. Дожидаемся её и звука и начинаем заново.
                Log.Write("Проверка посадки: " + error.Message + ", начну заново");
                var until = DateTime.UtcNow.AddSeconds(20);
                while ((client == null || client == c || !ready || !Audible()) && DateTime.UtcNow < until) await Task.Delay(200, stop);
            }
        }

        /// Звук с этого ПК дойдёт до наушников.
        bool Audible()
        {
            int volume; bool muted;
            var dev = Device;
            return Demo || dev != null && BtAudio.Volume(dev, out volume, out muted);
        }

        async Task FitRound(MaestroClient c, List<bool> open, Action<bool, Seal> say, CancellationToken stop)
        {
            bool left, right, other;
            lock (c.State) { left = c.State.LeftInCase; right = c.State.RightInCase; other = c.State.OtherHostPlays; }
            if (left && right) throw new FitException("Оба наушника лежат в кейсе. Наденьте их и проверьте ещё раз.", "Both earbuds are in the case. Put them in your ears and check again.");
            if (other) throw new FitException("Сейчас играет другое устройство. Остановите на нём звук и проверьте ещё раз.", "Another device is playing. Stop its audio and check again.");
            if (left && open.Contains(true)) say(true, Seal.InCase);
            if (right && open.Contains(false)) say(false, Seal.InCase);
            var sides = open.ToArray();
            if (sides.Length == 0) return;
            if (!Demo)
            {
                int volume; bool muted;
                if (!BtAudio.Volume(Device, out volume, out muted)) throw FitException.NoSound();
                if (muted) throw new FitException("Звук наушников выключен в Windows. Включите его и проверьте ещё раз.", "The earbuds are muted in Windows. Unmute them and check again.");
                Log.Write("Проверка посадки, громкость была " + volume + "%");
                if (Config.Get("fitVolume", -1) < 0) Config.Set("fitVolume", volume);
                BtAudio.SetVolume(Device, FitVolume);
            }
            using (Demo ? null : new BtAudio.Tone(Device))
            {
                await Task.Delay(Demo ? 0 : 1000, stop);        // звук по Bluetooth начинается не сразу
                Config.Set("fitOpen", true);
                await c.Write(Sid.FitMode, 1L);
                await Task.Delay(Demo ? 0 : 1600, stop);        // наушникам нужно время, чтобы перейти в режим проверки
                var both = new List<Task>();
                foreach (bool side in sides) both.Add(FitSide(c, side, say, stop));
                await Task.WhenAll(both);
            }
        }

        /// Проверка одного наушника на его собственном канале.
        async Task FitSide(MaestroClient c, bool left, Action<bool, Seal> say, CancellationToken stop)
        {
            const string svc = "maestro_pw.EartipFitTest";
            string who = "Посадка, " + (left ? "левый: " : "правый: ");
            uint ch = c.SideChannel(left);
            for (int i = 1; ; i++)
            {
                Exception no;
                try { await c.Call(ch, svc, "StartTest", null, 10000); break; }
                catch (RpcException e) { no = e; }
                catch (TimeoutException e) { no = e; }
                Log.Write(who + "не начал, " + no.Message);
                // Код 9 — наушник не в ухе или не закончил прошлую проверку. Заканчиваем её и пробуем ещё раз.
                var refusal = no as RpcException;
                bool nine = refusal != null && refusal.Status == 9;
                await FitStop(c, ch);
                if (i == 2 || !nine) { say(left, nine ? Seal.Unworn : Seal.Unknown); return; }
                await Task.Delay(Demo ? 0 : 1000, stop);
            }

            // Слушать результат можно, только когда проверка уже идёт. Закончив её, наушник сам закроет поток, и верен последний результат.
            float fit = 255, noise = 255;
            int answers = 0;
            bool ended = false;
            string how = "закончил";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await c.Listen(ch, svc, "SubscribeToResults", d => { var m = new PbMsg(d); fit = m.Float(1); noise = m.Float(2); answers++; }, 40000, stop);
                ended = true;
            }
            catch (RpcException e) { how = "прервал проверку, " + e.Message; }
            catch (TimeoutException) { how = "не закончил"; }
            catch (OperationCanceledException) { how = "остановлен"; }
            Log.Write(who + how + ": " + clock.ElapsedMilliseconds / 1000 + " с, ответов " + answers + ", прилегание " + fit + ", шум " + noise);
            if (!ended) await FitStop(c, ch);
            stop.ThrowIfCancellationRequested();
            say(left, ended ? Judge(fit, noise) : Seal.Unknown);
        }

        /// Просит наушник закончить проверку. Отказ означает, что она и не шла.
        static async Task FitStop(MaestroClient c, uint ch)
        {
            try { await c.Call(ch, "maestro_pw.EartipFitTest", "EndTest", null); }
            catch (RpcException) { }
            catch (TimeoutException) { }
        }

        /// Возвращает наушники из режима проверки посадки. Не получилось — повторит LeaveFit.
        async Task EndFit(MaestroClient c)
        {
            if (!Config.Get("fitOpen", true)) return;
            try
            {
                await c.Write(Sid.FitMode, 0L).ConfigureAwait(false);
                Config.Set("fitOpen", false);
                fitStuck = false;
                Log.Write("Режим проверки посадки выключен");
            }
            catch (Exception e)
            {
                if (!fitStuck) Log.Write("Режим проверки посадки не выключен: " + e.Message);
                fitStuck = true;
            }
        }

        /// Доделывает за проверкой, которую оборвала потеря связи, или когда наушники отказались выйти из её режима.
        async void LeaveFit()
        {
            var c = client;
            if (c == null || !fitGate.Wait(0)) return;      // проверка идёт прямо сейчас
            try { RestoreVolume(false); await EndFit(c); }
            finally { fitGate.Release(); }
        }

        /// Возвращает громкость, какой она была до проверки посадки. Если с тех пор прошло время (just = false), то лишь когда её не поменял пользователь.
        void RestoreVolume(bool just)
        {
            int was = Config.Get("fitVolume", -1), now;
            bool muted;
            var dev = Device;
            if (was < 0 || dev == null) return;
            try
            {
                if (!BtAudio.Volume(dev, out now, out muted)) return;       // звук отключён: вернём, когда подключится
                if (just || Math.Abs(now - FitVolume) <= 5) BtAudio.SetVolume(dev, was);
                Config.Set("fitVolume", -1);
            }
            catch (COMException e) { Log.Write("Громкость после проверки посадки: " + e.Message); }
        }

        // --- Здоровье слуха ---

        public const double WeeklyLimit = 3.3903457e11, DailyLimit = 4.843351e10;
        public class Exposure { public double Week, Today; }

        static async Task<Exposure> ReadSide(MaestroClient c, bool left)
        {
            try
            {
                var m = new PbMsg(await c.Call(c.SideChannel(left), "maestro_pw.Dosimeter", "FetchDailySummaries", null).ConfigureAwait(false));
                long day = m.Int(1);
                var x = new Exposure { Today = m.Float(5) / DailyLimit };
                foreach (var f in m.Fields)
                {
                    if (f.Num != 2) continue;
                    var e = new PbMsg(f.Data);
                    long age = day - e.Int(1);
                    if (age >= 0 && age < 7) x.Week += e.Float(6) / WeeklyLimit;
                }
                return x;
            }
            catch (Exception e) { Log.Write("Дозиметр (" + (left ? "левый" : "правый") + "): " + e.Message); return null; }
        }

        /// Наушники измеряют независимо, показываем большее значение. null — нет данных.
        public async Task<Exposure> ReadExposure()
        {
            var c = client;
            if (c == null || !ready) return null;
            var both = await Task.WhenAll(ReadSide(c, true), ReadSide(c, false));
            if (both[0] == null || both[1] == null) return both[0] ?? both[1];
            return new Exposure { Week = Math.Max(both[0].Week, both[1].Week), Today = Math.Max(both[0].Today, both[1].Today) };
        }

        async void CheckExposure()
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (State.Int(Sid.LoudWarning) != 1 || Config.Get("exposureDay", "") == today) return;
            var x = await ReadExposure().ConfigureAwait(false);
            if (x == null || x.Week < 1) return;
            Config.Set("exposureDay", today);
            Notice(L.T("Недельная норма громкости превышена: {0}%", "Weekly sound limit exceeded: {0}%", Math.Round(x.Week * 100)));
        }

        /// Текущая громкость в децибелах. null — перестать следить.
        public void LiveDb(Action<double> onDb)
        {
            const string svc = "maestro_pw.Dosimeter", method = "SubscribeToLiveDb";
            var c = client;
            if (c == null || !ready) return;
            Task.Run(() =>
            {
                try
                {
                    if (onDb == null) c.Unsubscribe(c.Channel, svc, method);
                    else c.Subscribe(c.Channel, svc, method, d =>
                    {
                        double v = new PbMsg(d).Float(2);
                        onDb(v > 0 ? 10 * Math.Log10(v) : 0);
                    });
                }
                catch (Exception e) { Log.Write("Громкость: " + e.Message); }
            });
        }
    }
}
