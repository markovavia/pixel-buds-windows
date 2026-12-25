// Служебные режимы: самопроверка (--selftest), снимки экранов (--render), логотипы для магазина (--logos), диагностика Bluetooth (--diag).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PixelBuds
{
    static class Pump
    {
        /// Обрабатывает события интерфейса, пока не выполнится условие. false — не дождались.
        public static bool Until(Func<bool> ok, int ms = 5000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (!ok())
            {
                if (DateTime.UtcNow > end) return false;
                var fr = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => fr.Continue = false));
                Dispatcher.PushFrame(fr);
                Thread.Sleep(5);
            }
            return true;
        }
        public static void For(int ms) { Until(() => false, ms); }
        public static void Attach() { SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext()); }
    }

    public static class SelfTest
    {
        static readonly StringBuilder log = new StringBuilder();
        static int fail, count;

        static void Check(string name, bool ok) { count++; log.AppendLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) fail++; }
        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

        static void Section(string name, Action a)
        {
            log.AppendLine("--- " + name);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try { a(); } catch (Exception e) { Check("исключение: " + e, false); }
            log.AppendLine("      " + clock.ElapsedMilliseconds + " мс");
        }

        /// part — номер раздела, с единицы: разделы не зависят друг от друга, поэтому их можно гонять одновременно, каждый в своём процессе. 0 — все подряд.
        public static int Run(string file, int part)
        {
            L.Use("ru");        // проверки ищут кнопки по русским названиям, какой бы язык ни был в Windows
            int n = 0;
            Action<string, Action> run = (name, a) => { n++; if (part == 0 || part == n) Section(name, a); };
            run("Протокол", Protocol);
            run("Обмен с симулятором", () => Client().Wait());
            run("Контроллер", Control);
            run("Автоподключение", Auto);
            run("Windows (только чтение)", Windows);
            run("Интерфейс", Interface);
            run("Правила вёрстки", Design);
            run("Правила вёрстки, английский язык", () => { L.Use("en"); try { Design(); } finally { L.Use("ru"); } });
            run("Microsoft Store", FromStore);
            run("Установка и обновление", Installing);
            run("Кейс и индикатор", Moves);
            log.AppendLine(fail == 0 ? "ВСЕ ПРОВЕРКИ ПРОЙДЕНЫ: " + count : "ОШИБОК: " + fail + " из " + count);
            File.WriteAllText(file, log.ToString(), Encoding.UTF8);
            return fail;
        }

        // Эталоны взяты из тестов pbpctrl или собраны вручную по описанию формата, а не посчитаны этим же кодом.
        static void Protocol()
        {
            Func<float, float, Seal> judge = Controller.Judge;
            Check("посадка: пороги официального приложения", judge(142, 12) == Seal.Good && judge(200, 40) == Seal.Good && judge(80, 12) == Seal.Loose && judge(201, 12) == Seal.Loose
                && judge(142, 41) == Seal.Noisy && judge(255, 12) == Seal.Unknown && judge(142, 255) == Seal.Unknown);
            var bass = new BtAudio.Bass();
            double peak = 0, least = 0, most = -100;
            for (int part = 0; part < 100; part++)      // десять секунд кусками по 100 мс; первую секунду звук нарастает
            {
                double sum = 0;
                for (int i = 0; i < 4800; i++) { double v = bass.Next(); sum += v * v; peak = Math.Max(peak, Math.Abs(v)); }
                double db = 10 * Math.Log10(sum / 4800);
                if (part >= 10) { least = Math.Min(least, db); most = Math.Max(most, db); }
            }
            Check("посадка: звук ровный, без тихих мест и перегрузки", least > -11 && most < -9 && peak < 0.9);
            Check("CRC32", Hdlc.Crc(Encoding.ASCII.GetBytes("test test test"), 14) == 0x235b6a02);
            Check("HDLC: пустой кадр", Hex(Hdlc.Encode(0x010203, 3, new byte[0])) == "7e060809038b3bf7427e");
            Check("HDLC: экранирование", Hex(Hdlc.Encode(0x010203, 3, new byte[] { 5, 6, 7, 0x7d, 0x7e, 0x7f, 0xff })) == "7e060809030506077d5d7d5e7fffe62d17c67e");
            Check("хеш службы", RpcPacket.Hash("maestro_pw.Maestro") == 0x7ede71ea);
            Check("хеш метода", RpcPacket.Hash("GetSoftwareInfo") == 0x7199fa44 && RpcPacket.Hash("SubscribeToSettingsChanges") == 0x2821adf5);
            Check("адрес канала 21 (A -> правый)", RpcPacket.AddressFor(21) == (10u << 6 | 4u << 10));
            Check("адрес канала 24 (B -> левый)", RpcPacket.AddressFor(24) == (13u << 6 | 3u << 10));

            var req = new RpcPacket { Channel = 19, Service = 0x7ede71ea, Method = 0x7199fa44 }.Encode();
            Check("запрос: заголовок кадра", Hex(req).StartsWith("7e003b03"));
            Check("запрос: тело пакета", Hex(req).Contains("10131dea71de7d5e2544fa9971"));     // 7e внутри экранирован
            Check("запись ANC", Hex(new Pb().Msg(4, new Pb().Var(Sid.Anc, 2)).Done()) == "22026802");
            Check("номер поля больше 15", Hex(new Pb().Bool(Sid.TapToMute, true).Done()) == "b00201");

            var dec = new HdlcDecoder(); uint a = 0; byte[] got = null;
            var bad = Hdlc.Encode(5, 3, new byte[] { 1, 2, 3 }); bad[4] ^= 1;
            foreach (byte b in bad) if (dec.Push(b, out a) != null) got = bad;
            Check("битый кадр отброшен", got == null);
            foreach (byte b in Hdlc.Encode(0x010203, 3, new byte[] { 0x7e, 0x7d, 9 })) { uint x; var r = dec.Push(b, out x); if (r != null) { got = r; a = x; } }
            Check("кадр после битого принят", got != null && Hex(got) == "7e7d09" && a == 0x010203);

            bool bal = true;
            for (int v = -100; v <= 100; v++) if (BudsState.BalanceFromRaw(BudsState.BalanceToRaw(v)) != v) bal = false;
            Check("баланс туда-обратно", bal && BudsState.BalanceToRaw(100) == 199 && BudsState.BalanceToRaw(-100) == 200 && BudsState.BalanceToRaw(0) == 0);
            bool threw = false;
            try { new PbMsg(new byte[] { 0x22, 0x7F, 1 }); } catch (InvalidDataException) { threw = true; }
            Check("обрезанный protobuf отклонён", threw);
            Check("команда звонка", Hex(Ringer.Frame(4, 1, 3)) == "0401000103");
        }

        static async Task Client()
        {
            var fake = new FakeBuds();
            var c = new MaestroClient(fake, new BudsState());
            await c.Start().ConfigureAwait(false);
            var s = c.State;
            Check("канал определён", c.Channel == 19 && c.SideChannel(false) == 21);
            Check("заряд", s.Left.Level == 86 && s.Right.Level == 92 && s.Right.Charging && s.Case.Level == 64 && !s.Left.Charging);
            Check("правый в кейсе", s.RightInCase && !s.LeftInCase);
            Check("прошивка и серийный номер", s.FwLeft == "4.467" && s.SnRight == "DEMO-RIGHT");
            Check("звук у другого устройства", s.OtherHostPlays);
            Check("все настройки прочитаны", Sid.All.All(id => s.Raw(id) != null));
            Check("удержание", BudsState.HoldAction(s.Msg(Sid.GestureControl), true) == 5 && BudsState.HoldAction(s.Msg(Sid.GestureControl), false) == 6);

            // Ждём само событие, а не отмеренное время: когда компьютер занят, на него может не хватить и 200 мс.
            Func<Func<bool>, Task> until = async ok => { for (int i = 0; i < 500 && !ok(); i++) await Task.Delay(10).ConfigureAwait(false); };
            Func<int, object, Func<bool>, Task> write = async (id, v, ok) => { await c.Write(id, v).ConfigureAwait(false); await until(ok).ConfigureAwait(false); };
            await write(Sid.Anc, 4L, () => s.Int(Sid.Anc) == 4).ConfigureAwait(false);
            Check("ANC записан и пришло уведомление", s.Int(Sid.Anc) == 4);
            await write(Sid.Mono, 0L, () => s.Int(Sid.Mono) == 0).ConfigureAwait(false);
            Check("false не теряется", s.Int(Sid.Mono) == 0);
            bool was = s.Int(Sid.TranslateAnc) == 1;
            await write(Sid.TranslateAnc, 0L, () => s.Int(Sid.TranslateAnc) == 0).ConfigureAwait(false);
            Check("вложенный флаг (шумодав при переводе)", was && s.Int(Sid.TranslateAnc) == 0);
            await write(Sid.Eq, BudsState.EqToRaw(new[] { 1f, 2f, 3f, -4f, 9f }), () => BudsState.EqFromMsg(s.Msg(Sid.Eq))[0] == 1f).ConfigureAwait(false);
            var eq = BudsState.EqFromMsg(s.Msg(Sid.Eq));
            Check("эквалайзер и ограничение ±6", eq[0] == 1f && eq[3] == -4f && eq[4] == 6f);
            fake.Refuse = Sid.Anc;
            uint code = 0;
            try { await c.Write(Sid.Anc, 1L).ConfigureAwait(false); } catch (RpcException e) { code = e.Status; }
            Check("отказ наушников распознан", code == 9);
            bool closed = false; c.Closed += () => closed = true;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            fake.Close();
            await until(() => closed).ConfigureAwait(false);
            log.AppendLine("      разрыв замечен через " + clock.ElapsedMilliseconds + " мс");
            Check("разрыв замечен", closed);
            bool io = false;
            try { await c.Write(Sid.Anc, 1L).ConfigureAwait(false); } catch (IOException) { io = true; }
            Check("запись после разрыва не зависает", io);
        }

        static void Control()
        {
            var cfg = new Config(false);
            var ctl = new Controller(cfg, true);
            string toast = null; ctl.Toast += m => toast = m;
            var notices = new List<string>(); ctl.Notice += notices.Add;
            FakeBuds.Stuck = true;
            ctl.Start();
            SpinWait.SpinUntil(() => ctl.Ready, 5000);
            FakeBuds.Stuck = false;
            Check("готов к работе", ctl.Ready);
            Check("посадка: режим проверки, оставшийся с прошлого раза, выключен", new PbMsg(FakeBuds.Last.Stored(Sid.FitMode)).Int(Sid.FitMode) == 0);
            for (int i = -60; i <= 60; i++) ctl.Set(Sid.Balance, BudsState.BalanceToRaw(i));
            Func<bool> last = () => new PbMsg(FakeBuds.Last.Stored(Sid.Balance)).Int(Sid.Balance) == BudsState.BalanceToRaw(60);
            SpinWait.SpinUntil(last, 5000); Thread.Sleep(100);
            Check("частые изменения: до наушников дошло последнее", last());

            FakeBuds.Last.Refuse = Sid.Anc;
            ctl.SetAnc(1);
            SpinWait.SpinUntil(() => toast != null, 2000);
            Check("отказ: значение вернулось, есть подсказка", ctl.State.Int(Sid.Anc) == 2 && toast == "Сначала наденьте наушники");
            FakeBuds.Last.Refuse = -1;

            // Быстрые нажатия и уход со страницы: сигнал не должен остаться включённым.
            ctl.Ring(true, false); ctl.Ring(true, true);
            Check("звонят оба", SpinWait.SpinUntil(() => FakeRinger.Ringing == 3 && ctl.RingLeft && ctl.RingRight, 2000));     // ответы приходят чуть позже команд
            ctl.StopRing().Wait(3000);
            Check("звонок остановлен", FakeRinger.Ringing == 0 && !ctl.RingLeft);
            ctl.Ring(true, false); ctl.StopRing().Wait(3000); Thread.Sleep(100);
            Check("уход со страницы сразу после нажатия", FakeRinger.Ringing == 0 && !ctl.RingLeft);
            // По радио всё идёт с задержкой: ответ на старую команду приходит, когда со страницы уже ушли.
            FakeRinger.WriteLag = 150; FakeRinger.ReplyLag = 60;
            ctl.Ring(true, false); ctl.Ring(true, true);
            SpinWait.SpinUntil(() => FakeRinger.Ringing == 2, 3000); Thread.Sleep(50);
            ctl.StopRing().Wait(3000);
            Check("поиск: запоздавший ответ не возвращает «звонит»", FakeRinger.Ringing == 0 && !ctl.RingLeft && !ctl.RingRight);
            FakeRinger.WriteLag = 0; FakeRinger.ReplyLag = 100;
            ctl.Ring(true, false); ctl.Ring(false, false); ctl.Ring(true, false);
            SpinWait.SpinUntil(() => !ctl.RingLeft, 3000);      // ответ «молчу» на вторую команду, а третья уже включила сигнал
            ctl.StopRing().Wait(3000);
            Check("поиск: частые нажатия и уход со страницы — сигнал выключен", FakeRinger.Ringing == 0);
            FakeRinger.ReplyLag = 0;

            var x = ctl.ReadExposure().Result;
            Check("дозиметр: старые дни не учтены", x != null && Math.Abs(x.Week - 0.27) < 0.01 && Math.Abs(x.Today - 0.4) < 0.01);
            Fitting(ctl, cfg);

            FakeBuds.Last.Battery(18, 40, false); SpinWait.SpinUntil(() => notices.Count == 1, 5000);
            FakeBuds.Last.Battery(17, 40, false); SpinWait.SpinUntil(() => ctl.State.Left.Level == 17, 5000); Thread.Sleep(100);
            FakeBuds.Last.Battery(9, 40, false); SpinWait.SpinUntil(() => notices.Count == 2, 5000); Thread.Sleep(100);
            Check("низкий заряд: по одному уведомлению на 20% и 10%", notices.Count == 2 && notices[1].Contains("9%"));
            Check("кейс помнит последний заряд, когда молчит", ctl.State.Case.Level == 64 && ctl.State.Case.Stale && cfg.Get("case", 0) == 64);
            ctl.Stop();
        }

        /// Проверка посадки: левый в симуляторе сидит плотно, правый — нет.
        static void Fitting(Controller ctl, Config cfg)
        {
            var got = new ConcurrentDictionary<bool, Seal>();
            CancellationTokenSource stop = null;
            Func<Task> begin = () => { got.Clear(); stop = new CancellationTokenSource(); return ctl.FitTest((left, seal) => got[left] = seal, stop.Token); };
            // Чем кончилась проверка: null — оценками.
            Func<Task, string> end = t =>
            {
                try { return t.Wait(8000) ? null : "зависла"; }
                catch (AggregateException e) { var x = e.GetBaseException(); return x is OperationCanceledException ? "остановлена" : x is FitException ? "нельзя" : x.ToString(); }
            };
            Func<Seal, Seal, bool> both = (left, right) => got.Count == 2 && got[true] == left && got[false] == right;
            Func<long> mode = () => new PbMsg(FakeBuds.Last.Stored(Sid.FitMode)).Int(Sid.FitMode);
            Func<bool> normal = () => mode() == 0 && !cfg.Get("fitOpen", true);
            Action started = () => { SpinWait.SpinUntil(() => mode() == 1, 3000); Thread.Sleep(80); };

            Check("посадка: пока играет другое устройство, не проверяем", end(begin()) == "нельзя" && got.Count == 0);
            ctl.TakeAudio();
            SpinWait.SpinUntil(() => !ctl.State.OtherHostPlays, 3000);
            Check("посадка: наушник в кейсе пропущен, второй проверен", end(begin()) == null && both(Seal.Good, Seal.InCase) && normal());
            FakeBuds.Last.Battery(86, 92, false);
            SpinWait.SpinUntil(() => !ctl.State.RightInCase, 3000);
            Check("посадка: оценка каждого наушника, верен последний результат", end(begin()) == null && both(Seal.Good, Seal.Loose));
            Check("посадка: режим проверки выключен", normal());
            FakeBuds.Last.Unworn = 2;
            Check("посадка: левый не надет, правый всё равно проверен", end(begin()) == null && both(Seal.Unworn, Seal.Loose) && normal());
            FakeBuds.Last.Unworn = 0;
            FakeBuds.Last.Hang(true);
            Check("посадка: прошлая проверка не закончена — начинаем заново", end(begin()) == null && both(Seal.Good, Seal.Loose));

            FakeBuds.Last.FitTime = 60000;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var t1 = begin(); started(); stop.Cancel();
            Check("посадка: остановка сразу возвращает обычный режим", end(t1) == "остановлена" && clock.ElapsedMilliseconds < 3000 && got.Count == 0 && normal());
            FakeBuds.Last.FitTime = 300;
            Check("посадка: после остановки проверяется снова", end(begin()) == null && both(Seal.Good, Seal.Loose));
            FakeBuds.Last.FitTime = 60000;
            bool halted = true;
            for (int i = 0; i < 40; i++) { var t = begin(); Thread.Sleep(i / 2); stop.Cancel(); halted &= end(t) == "остановлена" && normal(); }
            Check("посадка: остановить можно в любой миг", halted);
            FakeBuds.Last.FitTime = 300;
            var t2 = begin(); var t3 = ctl.FitTest((left, seal) => { }, CancellationToken.None);
            Check("посадка: вторая проверка ждёт первую", end(t2) == null && end(t3) == null && both(Seal.Good, Seal.Loose) && normal());

            // Связь рвётся посреди проверки, как бывает, когда наушники вставляют в уши.
            var was = FakeBuds.Last;
            was.FitTime = 60000; var t4 = begin(); started();
            was.FitTime = 300; was.Close();
            Check("посадка: связь прервалась — проверка сама началась заново", end(t4) == null && both(Seal.Good, Seal.Loose) && normal() && FakeBuds.Last != was);
            was = FakeBuds.Last;
            was.FitTime = 60000; var t5 = begin(); started();
            was.Close(); stop.Cancel();
            Check("посадка: связь прервалась, проверку остановили — обычный режим вернула новая связь", end(t5) == "остановлена" && SpinWait.SpinUntil(() => FakeBuds.Last != was && normal(), 3000));
            SpinWait.SpinUntil(() => ctl.Ready, 3000);
        }

        /// Прогоняет решения раз в 2 секунды и возвращает моменты попыток (секунды от начала).
        static List<int> Sim(AutoConnect a, ref DateTime now, int seconds, Func<int, int?> rssi)
        {
            var res = new List<int>();
            for (int s = 0; s < seconds; s += 2) { if (a.ShouldTry(now, rssi(s))) res.Add(s); now = now.AddSeconds(2); }
            return res;
        }

        static void Auto()
        {
            const int hour = 3600;
            DateTime t = new DateTime(2026, 1, 1);
            Func<int, AutoConnect> make = hits => new AutoConnect(t) { Hits = hits };
            Func<int, int?> near = s => -55, far = s => -80, none = s => null;

            Check("включили ПК, наушники рядом: подключает сразу", Sim(make(3), ref t, 60, near)[0] == 0);
            Check("наушники далеко: не подключает", Sim(make(3), ref t, hour, far).Count == 0);
            Check("наушников нет: не дёргает радио", Sim(make(3), ref t, hour, none).Count == 0);
            var r = Sim(make(0), ref t, hour, none);
            Check("расстояние не измерить: пробует сам, но всё реже", r[0] >= 12 && r[0] < 20 && r[1] - r[0] >= 60 && r.Count > 8 && r.Count < 14);
            var any = make(3); any.Near = false;
            Check("«любое расстояние»: сигнал не нужен", Sim(any, ref t, 60, none)[0] == 0);
            var off = make(3); off.Enabled = false;
            Check("выключено: не подключает", Sim(off, ref t, hour, near).Count == 0);

            var a = make(3);
            a.Hold(t); a.OnDisconnected(t, false);
            Check("отключили вручную, лежат рядом: не перехватывает", Sim(a, ref t, hour, near).Count == 0);
            r = Sim(a, ref t, 300, s => s < 90 ? (int?)null : -55);
            Check("унесли и принесли: подключает снова", r.Count > 0 && r[0] == 90);

            a = make(3); a.OnDisconnected(t, false);
            r = Sim(a, ref t, hour, near);
            Check("связь оборвалась сама: ждёт 10 минут", r.Count > 0 && r[0] >= 600 && r[0] < 610);
            a = make(3); a.OnDisconnected(t, false);
            r = Sim(a, ref t, 300, s => s < 80 ? (int?)null : -55);
            Check("вышли из комнаты и вернулись", r.Count > 0 && r[0] == 80);
            a = make(0); Sim(a, ref t, 40, near); a.OnDisconnected(t, false);
            Check("без доверия к сигналу: пауза 5 минут", Sim(a, ref t, hour, near)[0] == 300);
            a = make(0); a.OnDisconnected(t, true);
            Check("убрали в кейс: новая попытка через минуту", Sim(a, ref t, hour, near)[0] == 60);
            a = make(0); Sim(a, ref t, 40, near); a.OnRejected(t);
            r = Sim(a, ref t, 60, near);
            Check("отказ по ключу: повтор через 15 секунд", r[0] >= 15 && r[0] < 18);
            Check("закрытый кейс рядом: попытки редеют", Sim(make(3), ref t, hour, near).Count <= 18);
            a = make(3); a.Hold(t); a.Restart(t);
            Check("ПК вышел из сна: снова подключает", Sim(a, ref t, 60, near)[0] == 0);

            a = make(0);
            for (int i = 0; i < 3; i++) { a.Restart(t); Sim(a, ref t, 4, near); a.OnConnected(t, false); }
            Check("три подключения по сигналу: расстоянию можно верить", a.Trusted);
            a.Restart(t); Sim(a, ref t, 60, none);
            Check("подключили вручную без сигнала: доверие снято", a.OnConnected(t, true) && !a.Trusted);
            a = make(2); Sim(a, ref t, 2, near); t = t.AddMinutes(5); a.OnConnected(t, false);
            Check("случайное совпадение доверия не добавляет", a.Hits == 2);
            a = make(0); a.Exact = true;
            Check("маяк узнан по адресу: без сигнала не подключает", Sim(a, ref t, hour, none).Count == 0);

            r = new List<int>(); a = make(0);
            for (int s = 0; s < hour; s += 2) { if (a.ShouldTry(t, null, true)) r.Add(s); t = t.AddSeconds(2); }
            Check("кейс рядом закрыт: наушники не вызывает", r.Count == 0);
            a = make(3); a.Settle(t);
            Check("кейс только что закрыли: 15 секунд не трогает", Sim(a, ref t, 60, near)[0] >= 14);
            a = make(3); a.Hold(t); a.Release();
            Check("отключили вручную, но открыли кейс снова: подключает", !a.Held && Sim(a, ref t, 60, near)[0] == 0);

            Lids(t);

            var p = new Presence();
            Check("достали наушники: карточка сразу, не дожидаясь звука", p.Update(t, true, false, false, true) && p.Here);
            Check("подключился звук: второй карточки нет", !p.Update(t.AddSeconds(1), true, true, false, true));
            p.Update(t.AddSeconds(5), false, false, false, true);
            Check("убрали наушники: связи нет", !p.Here);
            Check("достали снова через 3 секунды: карточка снова", p.Update(t.AddSeconds(8), true, false, false, true));
            p.Update(t.AddSeconds(9), true, true, false, false); p.Update(t.AddSeconds(20), false, false, false, false);
            Check("связь мигнула на краю зоны: карточка не мелькает", !p.Update(t.AddSeconds(30), true, true, false, false));
            p.Update(t.AddSeconds(40), false, false, false, false);
            Check("вернулись через минуту: карточка", p.Update(t.AddSeconds(100), true, false, false, false));
            p = new Presence();
            Check("связь начало приложение: сначала ждёт звука", !p.Update(t, true, false, true, true) && p.Update(t.AddSeconds(1), true, true, true, true));
            p = new Presence(); p.Update(t, true, false, false, true); p.Update(t.AddSeconds(3), false, false, false, true);
            Check("связь без звука повторяется: карточка не мелькает", !p.Update(t.AddSeconds(6), true, false, false, true) && p.Update(t.AddSeconds(7), true, true, false, true));
            p = new Presence(); p.Update(t, true, false, false, true);
            bool coming = p.Arriving;
            p.Update(t.AddSeconds(1), true, true, false, true); p.Update(t.AddSeconds(3), true, false, false, true);
            Check("звук подключился и отключён вручную: не «подключаюсь»", coming && !p.Arriving && p.Here);
            p = new Presence(); p.Update(t, true, false, false, true); p.Update(t.AddSeconds(9), true, false, false, true);
            Check("звука нет 8 секунд: больше не «подключаюсь»", !p.Arriving && p.Here);
            p = new Presence(); p.Update(t, true, false, true, true);
            Check("связь начало приложение: ждать наушники незачем", !p.Arriving && p.Here);

            p = new Presence();
            Check("открыли крышку, наушники внутри и молчат: карточка сразу", p.Update(t, false, false, false, true, true, true) && p.Lid && !p.Here);
            bool again = p.Update(t.AddSeconds(3), true, false, true, true, true) | p.Update(t.AddSeconds(5), true, true, true, true, true) | p.Update(t.AddSeconds(9), true, true, true, false, false);
            Check("наушники ответили, подключились, их достали: второй карточки нет", !again && p.Here);
            p.Update(t.AddSeconds(60), false, false, false, true, false);
            Check("закрыли и открыли крышку снова: карточка снова", !p.Lid && !p.Here && p.Update(t.AddSeconds(63), false, false, false, true, true, true));
            again = p.Update(t.AddSeconds(66), true, false, true, true, true) | p.Update(t.AddSeconds(66.4), false, false, true, true, true) | p.Update(t.AddSeconds(69), true, true, true, true, true);
            Check("связь мигнула при открытой крышке: карточка не мелькает", !again);
            p = new Presence(); p.Update(t, false, false, false, true, true, true); p.Update(t.AddSeconds(20), false, false, false, true, false);
            Check("крышку закрыли, потом достали наушники в другой раз: карточка", p.Update(t.AddSeconds(90), true, false, false, true));
        }

        static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        /// Строение рассылок снято с настоящего кейса Pixel Buds Pro 2, а содержимое полей выдумано: записанное с устройства — его отпечаток.
        /// Внутри полей нарочно стоят байты, похожие на чужие заголовки.
        static void Lids(DateTime t)
        {
            Func<string, bool?> lid = s => FastPairAd.Parse(Hex(s)).LidOpen;
            bool open = true, closed = true, buds = true;
            foreach (string s in "104001020304210506190708090A 10401A1A1A1A211A1A191A1A1A1A 1040464646462146461946464646 1040000000002100001900000000 1040FFFFFFFF21FFFF19FFFFFFFF".Split(' ')) open &= lid(s) == true;
            foreach (string s in "1040010203042105061A0708090A 1040191919192119191A19191919 1040464646462146461A46464646 1040000000002100001A00000000".Split(' ')) closed &= lid(s) == false;
            foreach (string s in "104001020304210506460708090A 1040191919192119194619191919 104001020304210506460708090A1A0B0C0D0E 10401A1A1A1A211A1A461A1A1A1A190B0C0D0E".Split(' ')) { var ad = FastPairAd.Parse(Hex(s)); buds &= ad.FromBuds && ad.LidOpen == null; }
            Check("рассылка кейса: крышка открыта", open);
            Check("рассылка кейса: крышка закрыта", closed);
            Check("рассылка самих наушников не принята за кейс", buds);
            bool odd = false;
            foreach (string s in "|10|19|1A19|101919|001A19|00401122334411AA".Split('|')) odd |= lid(s) != null;
            Check("чужие и оборванные рассылки не приняты за кейс", !odd);

            const ulong box = 1, renamed = 2, other = 3;
            var w = new LidWatch(); w.Reset(t);
            Check("закрытый кейс рядом", !w.Hear(t, box, false, true) && w.Closed(t) && !w.Open(t));
            t = t.AddSeconds(5);
            Check("крышку открыли", w.Hear(t, box, true, true) && w.Open(t) && !w.Closed(t));
            int extra = 0;
            for (int i = 0; i < 2000; i++) { t = t.AddSeconds(1); if (w.Hear(t, i < 900 ? box : renamed, true, i % 7 != 0)) extra++; }
            Check("крышка открыта полчаса, адрес сменился: повторов нет", extra == 0 && w.Open(t));
            w.Hear(t = t.AddSeconds(2), renamed, false, false);
            Check("закрыли, унося: закрыт", w.Closed(t) && !w.Open(t));
            Check("открыли вдалеке: молчит, поднесли ближе: открыли", !w.Hear(t.AddSeconds(5), renamed, true, false) && w.Hear(t.AddSeconds(8), renamed, true, true));
            Check("чужой кейс вдалеке не замечен", !w.Hear(t.AddSeconds(9), other, true, false) && !w.Hear(t.AddSeconds(10), other, false, false));

            w = new LidWatch(); w.Reset(t); w.Hear(t, box, true, true); w.Reset(t = t.AddMinutes(40)); w.Reset(t = t.AddMinutes(1));
            Check("слушали с перерывом, кейс всё ещё открыт: повтора нет", !w.Open(t) && !w.Closed(t) && !w.Hear(t.AddSeconds(2), box, true, true) && w.Open(t.AddSeconds(2)));
            w = new LidWatch(); w.Reset(t); w.Hear(t, box, true, true); w.Reset(t = t.AddMinutes(40));
            Check("после перерыва кейс молчал, потом открылся: открыли", w.Hear(t.AddMinutes(3), box, true, true));

            w = new LidWatch(); w.Reset(t); w.Hear(t, box, true, true); w.Shut(t = t.AddSeconds(20));
            Check("связь с кейсом пропала: старые сигналы не в счёт", !w.Open(t) && !w.Hear(t.AddSeconds(1), box, true, true) && !w.Open(t.AddSeconds(1)));
            Check("но если крышка и дальше открыта: открыли", w.Hear(t.AddSeconds(4), box, true, true));
            w.Shut(t = t.AddSeconds(20));
            Check("наушники раз за разом забирает телефон: карточка не повторяется", !w.Hear(t.AddSeconds(4), box, true, true));
            w.Hear(t.AddSeconds(5), box, false, true);
            Check("закрытие услышано: следующее открытие снова в счёт", w.Hear(t.AddSeconds(6), box, true, true));
        }

        static void Windows()
        {
            Check("адаптер Bluetooth включён", Bt.RadioOn());
            Check("список устройств читается", Bt.Devices().Count > 0);
            var nobody = new BtDevice { Address = 1, Name = "нет-такого-устройства" };
            Check("чужие звуковые устройства не затронуты", BtAudio.Request(nobody, true) == -1 && BtAudio.Active(nobody) == null);
            Check("пустое имя не совпадает со всеми", BtAudio.Request(new BtDevice { Address = 1, Name = "" }, true) == -1);
        }

        /// В пакете — настоящие папка и автозапуск этого пакета. Обычному файлу проверять нечего, кроме того, что он не в пакете.
        static void FromStore()
        {
            bool inside = Paths.Dir.Contains(@"\Packages\");
            if (!Store.Packaged) { Check("обычный файл: данные не в пакете", !inside); return; }
            Check("пакет: данные в его папке", inside);
            bool was = Autostart.Enabled;
            Autostart.Enabled = true;
            Check("пакет: автозапуск включается", Autostart.Enabled);
            Autostart.Enabled = false;
            Check("пакет: автозапуск выключается", !Autostart.Enabled);
            Autostart.Enabled = was;
        }

        /// Рисунок повторяет то, что происходит с настоящим кейсом.
        static void Moves()
        {
            Theme.NoAnim = true;
            Pump.Attach();
            Theme.Apply(Skin.All[0], false);
            var c = new Controller(new Config(false), true);
            c.Preview(Link.Disconnected);
            var p = Pose.Of(c);
            Check("наушников нет: кейс закрыт, индикатор просто погаснет", !p.Lid && p.Brief && !p.LeftIn && !p.RightIn);
            c.Preview(Link.Disconnected, false, false, true);
            p = Pose.Of(c);
            Check("кейс открыли: наушники внутри, индикатор «дышит» белым", p.Lid && p.LeftIn && p.RightIn && p.Led == Led.WhiteBreath);
            int moved = 0;
            c.Moved += () => moved++;
            c.Start();
            Check("наушники ответили", Pump.Until(() => c.Ready && c.State.RightInCase) && moved == 0);

            Action<string, Action, Func<Pose, bool>> step = (name, act, ok) => { act(); Check(name, Pump.Until(() => ok(Pose.Of(c)), 2000)); };
            var b = FakeBuds.Last;
            step("достали правый: оба снаружи, индикатор погас", () => b.Place(false, false), x => x.Lid && !x.LeftIn && !x.RightIn && x.Led == Led.Off);
            Check("перенос замечен", Pump.Until(() => moved == 1, 1000));
            step("вернули левый", () => b.Place(true, false), x => x.LeftIn && !x.RightIn && x.Led == Led.WhiteBreath);
            step("заряд кейса меньше 20%: медленно мигает оранжевым", () => b.Place(true, true, 19), x => x.Led == Led.OrangeBlink);
            step("ровно 20% — ещё белый", () => b.Place(true, true, 20), x => x.Led == Led.WhiteBreath);
            step("наушники заряжены полностью: горит ровно", () => b.Battery(100, 100, false, true), x => x.LeftIn && x.RightIn && x.Led == Led.White);

            Func<int, bool, Led> shut = (level, plugged) => { var st = new BudsState(); st.Case.Level = level; st.Case.Charging = plugged; return Pose.Shut(st); };
            Check("кейс закрыт: белый, а меньше 20% — оранжевый", shut(64, false) == Led.White && shut(19, false) == Led.Orange && shut(-1, false) == Led.White);
            Check("кейс закрыт и заряжается: «дышит», а полный горит ровно", shut(64, true) == Led.WhiteBreath && shut(10, true) == Led.OrangeBreath && shut(100, true) == Led.White);

            b.Place(true, true);
            Pump.Until(() => c.State.Left.Level == 86);
            var card = new CardView(c, () => { });
            Check("карточка: кейс закрыли с наушниками внутри", card.Shut() && Visible(card).Contains("Кейс закрыт"));
            card.Refresh();
            Check("карточка: новости не открывают закрытый кейс", Visible(card).Contains("Кейс закрыт"));
            b.Place(false, false);
            Pump.Until(() => !c.State.LeftInCase && !c.State.RightInCase);
            Check("карточка: наушники снаружи — закрывать нечего", !new CardView(c, () => { }).Shut());

            var m = new Motion();
            m.Show(new Pose { Lid = true, LeftIn = true, RightIn = true, Known = true, Led = Led.WhiteBreath }, false);
            m.Show(new Pose { Lid = true }, false);
            Check("где наушники, неизвестно: рисунок остаётся прежним", m.Left == 0 && m.Right == 0 && m.Lid == 1);
            c.Stop();
        }

        static byte[] Bytes(string s) { return Encoding.UTF8.GetBytes(s); }

        /// Ответ GitHub о последнем выпуске, только нужные поля.
        internal static byte[] Reply(string tag, byte[] file, string url = "https://github.com/x/PixelBuds.exe", bool sum = true)
        {
            string sha;
            using (var h = System.Security.Cryptography.SHA256.Create()) sha = Hex(h.ComputeHash(file));
            return Bytes("{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"THIRD-PARTY-NOTICES.md\",\"browser_download_url\":\"https://github.com/x/y\"},{\"name\":\"PixelBuds.exe\",\"browser_download_url\":\"" + url + "\"" + (sum ? ",\"digest\":\"sha256:" + sha + "\"" : "") + "}]}");
        }

        static void Installing()
        {
            // Ставим не по-настоящему: во временную папку и в отдельный раздел реестра.
            string dir = Path.Combine(Path.GetTempPath(), "PixelBuds-test-" + Guid.NewGuid().ToString("N")), key = @"Software\PixelBudsPC.test-" + Guid.NewGuid().ToString("N");
            Func<string, object> reg = name => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\" + key, name, null);
            try
            {
                var s = new Setup(Path.Combine(dir, "app"), Path.Combine(dir, "menu"), key);
                Check("установка: сначала не установлена", !s.Installed && !s.Here);
                s.Install(Setup.Me);
                string link = Directory.GetFiles(Path.Combine(dir, "menu"))[0];
                Check("установка: файл на месте и такой же", s.Installed && File.ReadAllBytes(s.Exe).SequenceEqual(File.ReadAllBytes(Setup.Me)));
                Check("установка: ярлык ведёт на установленный файл", Path.GetFileNameWithoutExtension(link) == Setup.Name && string.Equals(Path.GetFileName(Shortcut.Target(link)), "PixelBuds.exe"));
                Check("установка: есть в списке программ", (string)reg("DisplayVersion") == Setup.Version.ToString() && ((string)reg("UninstallString")).EndsWith("--uninstall") && (int)reg("EstimatedSize") > 100);
                s.Install(Setup.Me);
                Check("установка: поверх прежней", s.Installed && !File.Exists(s.Exe + ".new"));

                byte[] me = File.ReadAllBytes(Setup.Me);
                bool ran = false;
                Updater.Swap(s.Exe, me, Setup.Version, () => ran = true);
                Check("обновление: новый файл на месте, прежний отложен", ran && s.Installed && File.Exists(s.Exe + ".old"));
                bool threw = false;
                try { Updater.Swap(s.Exe, me, new Version(9, 9, 9), () => { }); } catch (InvalidDataException) { threw = true; }
                Check("обновление: файл с другой версией не ставится", threw && s.Installed && !File.Exists(s.Exe + ".new"));
                threw = false;
                File.AppendAllText(s.Exe, "метка");
                long mark = new FileInfo(s.Exe).Length;
                try { Updater.Swap(s.Exe, me, Setup.Version, () => { throw new InvalidOperationException(); }); } catch (InvalidOperationException) { threw = true; }
                Check("обновление: новый не запустился — вернулся прежний", threw && new FileInfo(s.Exe).Length == mark);
                s.Remove();
                Check("удаление: не осталось ничего", !Directory.Exists(Path.Combine(dir, "app")) && !File.Exists(link) && reg("DisplayName") == null);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
            }

            var file = Bytes("новая программа");
            var cfg = new Config(false);
            var asked = new List<string>();
            byte[] says = Reply("v1.2.0", file), gives = file;
            bool offline = false;
            var u = new Updater(cfg, url => { asked.Add(url); if (offline) throw new System.Net.WebException("нет сети"); return asked.Last().EndsWith("latest") ? says : gives; }, new Version(1, 1, 0));
            var news = new List<Version>(); Release put = null;
            u.News += news.Add; u.Apply = (b, r) => put = r;
            var now = DateTime.UtcNow;
            Check("обновления: ни разу не проверяли — пора", u.Due(now) && u.Last == null);
            u.Check(false).Wait();
            Check("обновления: нашлась новая версия, сказали один раз", u.State == Upd.Available && u.Found.Version == new Version(1, 2, 0) && news.Count == 1);
            Check("обновления: следующая проверка через сутки", !u.Due(now.AddHours(23)) && u.Due(now.AddHours(25)) && u.Due(now.AddDays(-3)));
            u.Check(false).Wait();
            Check("обновления: о той же версии больше не напоминаем", news.Count == 1);
            gives = Bytes("подмена"); u.Install().Wait();
            Check("обновления: файл с чужой суммой не ставится", put == null && u.State == Upd.Available && u.Error != null);
            gives = file; u.Install().Wait();
            Check("обновления: скачали, сверили, поставили", put != null && put.Version == new Version(1, 2, 0) && asked.Last() == "https://github.com/x/PixelBuds.exe");

            u = new Updater(cfg, url => says, new Version(1, 2, 0)); u.Check(true).Wait();
            Check("обновления: такая же версия не новее", u.State == Upd.Latest && u.Found == null);
            u = new Updater(cfg, url => says, new Version(1, 10, 0)); u.Check(true).Wait();
            Check("обновления: 1.10 новее, чем 1.2", u.State == Upd.Latest);
            u = new Updater(cfg, url => { throw new System.Net.WebException("нет сети"); }); u.Check(true).Wait();
            Check("обновления: без сети — понятный ответ и повтор через час", u.State == Upd.Idle && u.Error() != "" && !u.Due(DateTime.UtcNow.AddMinutes(30)));
            cfg.Set("update", false);
            Check("обновления: выключили — сами не ищем", !u.Due(now.AddDays(9)));
            Check("обновления: без контрольной суммы или файла не предлагаем", Release.Parse(Encoding.UTF8.GetString(Reply("v2.0.0", file, "https://github.com/x", false))) == null && Release.Parse("{\"tag_name\":\"v2.0.0\",\"assets\":[]}") == null && Release.Parse("[]") == null);
        }

        /// Окно с обновлением и вопросом об установке. found — версия, которая вышла.
        internal static Flyout Fresh(Controller c, string found, bool ask)
        {
            var u = new Updater(c.Config, url => Reply(found, new byte[0]));
            if (found != null) u.Check(true).Wait();
            c.Config.Set("place", ask ? "ask" : "here");
            var f = new Flyout(c) { ShowSample = () => { } };
            f.Attach(u, () => false);
            return f;
        }

        internal static IEnumerable<Morph> Buttons(object o)
        {
            var d = o as DependencyObject;
            if (d == null) yield break;
            var m = d as Morph;
            if (m != null && m.Click != null) yield return m;
            foreach (object ch in LogicalTreeHelper.GetChildren(d)) foreach (var x in Buttons(ch)) yield return x;
        }

        static void Interface()
        {
            Theme.NoAnim = true;
            Pump.Attach();
            Theme.Apply(Skin.All[0], false);
            var ctl = new Controller(new Config(false), true);
            var fly = new Flyout(ctl);
            fly.LookChanged = () => { L.Use(ctl.Config.Get("lang", "ru")); Theme.Apply(Skin.Find(ctl.Config.Get("skin", "")), true); fly.Build(); };
            ctl.Start();
            Check("симулятор готов", Pump.Until(() => ctl.Ready));
            Pump.For(50);

            Func<string, int, Morph> find = (name, nth) => Buttons(fly.Content).Where(b => AutomationProperties.GetName(b) == name).Skip(nth).FirstOrDefault();
            Action<string, int> click = (name, nth) =>
            {
                var b = find(name, nth);
                if (b == null) { Check("кнопка «" + name + "» есть", false); return; }
                b.Click();
                Pump.For(120);
            };
            Func<int, long> stored = id => new PbMsg(FakeBuds.Last.Stored(id)).Int(id);

            foreach (int mode in Flyout.AncOrder)
            {
                click(Flyout.AncName(mode), 0);
                Check("режим «" + Flyout.AncName(mode) + "»", stored(Sid.Anc) == mode && find(Flyout.AncName(mode), 0).Checked());
            }
            click("Звук", 0); click("Распознавание разговора", 0);
            Check("распознавание разговора выключилось", stored(Sid.Conversation) == 0);
            click("Эквалайзер", 0); click("Мощный бас", 0);
            Check("пресет эквалайзера", BudsState.EqFromMsg(new PbMsg(FakeBuds.Last.Stored(Sid.Eq)).Msg(Sid.Eq))[0] == 5f);
            click("Назад", 0);
            Check("из эквалайзера назад в «Звук», там видно название пресета", Visible(fly.Content).Contains("Мощный бас") && find("Моно", 0) != null);
            click("Моно", 0);
            Check("моно", stored(Sid.Mono) == 1);
            click("Проверка посадки", 0);
            Func<string, int> times = text => Texts(fly.Content).Count(x => x.Replace('\u00A0', ' ').Contains(text));
            click("Начать проверку", 0);
            Check("посадка: играет другое устройство — проверка не началась, и написано почему", Pump.Until(() => times("Не проверен") == 2 && times("Сейчас играет другое устройство") == 1 && find("Начать проверку", 0) != null, 2000));
            ctl.TakeAudio(); FakeBuds.Last.Battery(86, 92, false);
            Pump.Until(() => !ctl.State.OtherHostPlays && !ctl.State.RightInCase);
            FakeBuds.Last.FitTime = 60000;
            click("Начать проверку", 0);
            Check("посадка: видно, что проверка идёт и сколько ещё ждать", times("Проверяю…") == 2 && times("Осталось не больше 45 секунд") == 1);
            click("Остановить", 0);
            Check("посадка: проверку можно остановить", Pump.Until(() => times("Не проверен") == 2 && find("Начать проверку", 0) != null && find("Начать проверку", 0).IsEnabled, 3000));
            FakeBuds.Last.FitTime = 100;
            click("Начать проверку", 0);
            Check("проверка посадки показала оба результата и совет", Pump.Until(() => times("Сидит плотно") == 1 && times("Сидит неплотно") == 1 && times("поставьте насадку другого размера") == 1, 4000));
            FakeBuds.Last.FitTime = 60000;
            click("Начать проверку", 0);
            bool on = Pump.Until(() => stored(Sid.FitMode) == 1, 2000);
            click("Назад", 0);
            Check("посадка: ушли со страницы — проверка остановлена", on && Pump.Until(() => stored(Sid.FitMode) == 0, 3000));

            click("Назад", 0); click("Управление", 0);
            click("Режим звука", 1);
            var hold = new PbMsg(FakeBuds.Last.Stored(Sid.GestureControl)).Msg(Sid.GestureControl);
            Check("удержание: меняется только правый", BudsState.HoldAction(hold, true) == 5 && BudsState.HoldAction(hold, false) == 5);
            click("Адаптивный", 0);
            var loop = new PbMsg(FakeBuds.Last.Stored(Sid.AncLoop)).Msg(Sid.AncLoop);
            Check("удержание: режим убран из круга", loop.Bool(1) && loop.Bool(3) && !loop.Bool(4) && !loop.Bool(2));
            click("Прозрачность", 0);
            loop = new PbMsg(FakeBuds.Last.Stored(Sid.AncLoop)).Msg(Sid.AncLoop);
            Check("удержание: меньше двух режимов нельзя", loop.Bool(1) && loop.Bool(3));
            click("Жесты головой", 0);
            Check("жесты головой: свои значения", stored(Sid.HeadGestures) == 1);

            click("Назад", 0); click("Найти наушники", 0); click("Левый", 0);
            Check("поиск: левый звонит", Pump.Until(() => FakeRinger.Ringing == 2, 2000));
            click("Назад", 0);
            Check("поиск: замолчал при выходе", Pump.Until(() => FakeRinger.Ringing == 0, 2000));

            click("Подключение к ПК", 0); click("Подключать автоматически", 0); click("Карточка при открытии кейса", 0);
            Check("параметры приложения", !ctl.Config.Get("auto", true) && !ctl.Config.Get("popup", true));
            click("Подключать автоматически", 0); click("Любое", 0);
            Check("расстояние «любое»", !ctl.Config.Get("near", true));
            click("~3 метра", 0);
            Check("расстояние «~3 метра»", ctl.Config.Get("near", false) && ctl.Config.Get("rssi", 0) == -74);
            click("Отключить", 0);
            Check("пример: отключились и сами обратно не подключаемся", ctl.Link == Link.Disconnected && Pump.Until(() => !ctl.Ready) && !Pump.Until(() => ctl.Ready, 500));
            click("Подключить", 0);
            Check("пример: подключились снова", Pump.Until(() => ctl.Link == Link.Connected && ctl.Ready, 4000));
            click("Назад", 0); click("Настройки", 0); click("Пион", 0);
            Check("цвет наушников", ctl.Config.Get("skin", "") == "peony" && Theme.Skin.Id == "peony");
            click("Шумодав при переводе", 0);
            Check("шумодав при переводе", new PbMsg(FakeBuds.Last.Stored(Sid.TranslateAnc)).Msg(Sid.TranslateAnc).Int(1) == 0);

            Languages(ctl, fly, click);

            foreach (Link link in Enum.GetValues(typeof(Link)))
                foreach (string page in Snapshots.Pages)
                {
                    var c2 = new Controller(new Config(false), true);
                    c2.Preview(link);
                    var f2 = new Flyout(c2);
                    f2.Go(page);
                    Pump.For(1);
                }
            Check("все страницы открываются в любом состоянии связи", true);

            var c3 = new Controller(new Config(false), true);
            var f3 = new Flyout(c3);
            Func<string, bool> shown = x => Visible(f3.Content).Contains(x);
            c3.Preview(Link.Disconnected); Pump.For(60);
            Check("просто отключены: предлагает подключить", shown("Подключить") && !shown("Сопрячь заново"));
            c3.Preview(Link.Disconnected, true); Pump.For(60);
            Check("ключ потерян: предлагает сопрячь заново", !shown("Подключить") && shown("Сопрячь заново") && shown("Сопряжение сбилось"));
            f3.Go("link"); Pump.For(60);
            Check("ключ потерян: на странице подключения есть поиск", shown("Найти и сопрячь"));
            c3.Preview(Link.Connected); Pump.For(60);
            Check("подключились: предложение убрано", !shown("Найти и сопрячь"));
            c3.Preview(Link.NoRadio); Pump.For(60);
            Check("Bluetooth выключен: на странице подключения есть кнопка «Включить»", shown("Включить") && !shown("Подключить"));
            c3.Preview(Link.Connected); Pump.For(60);

            bool asked = false;
            var c6 = new Controller(new Config(false), true);
            var f6 = new Flyout(c6) { ShowSample = () => asked = true };
            c6.Preview(Link.NoRadio); f6.Go("link"); Pump.For(60);
            bool offered = Visible(f6.Content).Contains("Посмотреть пример");
            Buttons(f6.Content).First(b => AutomationProperties.GetName(b) == "Посмотреть пример").Click();
            Check("пример открывается без наушников и даже без Bluetooth", offered && asked);
            c6.Preview(Link.Connected); Pump.For(60);
            Check("с наушниками пример не предлагается", !Visible(f6.Content).Contains("Посмотреть пример"));
            f6.Sample = true; f6.Go("main"); Pump.For(60);
            Check("в примере сказано, что наушники не подключены", Visible(f6.Content).Contains("Пример: наушники не подключены"));

            // Плашка на вложенных страницах: что случилось и кнопка, которая это исправит.
            var c5 = new Controller(new Config(false), true);
            var f5 = new Flyout(c5);
            Func<string, bool> seen = x => Visible(f5.Content).Contains(x);
            Action<string, string, string> banner = (page, says, button) =>
            {
                f5.Go("main"); f5.Go(page); Pump.For(60);
                Check("плашка «" + says.Replace("|", ": ") + "»" + (button == null ? " без кнопки" : " с кнопкой «" + button + "»"),
                    says.Split('|').All(seen) && (button == null ? !seen("Подключить") && !seen("Сопрячь") && !seen("Включить") : seen(button)));
            };
            c5.Preview(Link.NoRadio); banner("sound", "Bluetooth выключен|Настройки недоступны", "Включить");
            c5.Preview(Link.NotPaired); banner("find", "Не сопряжены|Сигнал недоступен", "Сопрячь");
            c5.Preview(Link.Disconnected); banner("fit", "Не подключены|Проверка недоступна", "Подключить");
            c5.Preview(Link.Disconnected, true); banner("health", "Сопряжение сбилось|Данные недоступны", "Сопрячь");
            c5.Preview(Link.Connecting); banner("touch", "Подключаюсь…|Обычно это занимает пару секунд", null);

            var late = new Controller(new Config(false), true);
            var f4 = new Flyout(late);
            f4.Go("health"); Pump.For(60);
            bool empty = Visible(f4.Content).Contains("Данные недоступны") && !Visible(f4.Content).Contains("недельной нормы ВОЗ");
            late.Start();
            Check("здоровье слуха: открыто до подключения, цифры пришли сами", empty && Pump.Until(() => Visible(f4.Content).Any(x => x.EndsWith("%")) && Visible(f4.Content).Any(x => x.EndsWith(" дБ"))));
            f4.Go("main"); late.Stop();

            bool closed = false;
            var card = new CardView(ctl, () => closed = true);
            Check("карточка: заряд кейса и обоих наушников", Visible(card).Contains("Подключены") && Visible(card).Count(x => x.EndsWith("%")) == 3);
            foreach (var x in card.Children) { var m = x as Morph; if (m != null) m.Click(); }
            Check("карточка: крестик закрывает", closed);
            c3.Preview(Link.Disconnected, false, true);
            Check("нажали «Отключить», связь ещё держится: не «Подключаюсь…»", Flyout.StatusText(c3) == "Не подключены" && Visible(new CardView(c3, () => { })).Contains("Не подключены"));
            c3.Preview(Link.Disconnected);
            var away = Visible(new CardView(c3, () => { }));
            Check("карточка: наушники не на связи", away.Contains("Откройте кейс рядом с компьютером") && !away.Contains("—"));
            c3.Preview(Link.Disconnected, false, true);
            Check("карточка: кейс только что открыли", Visible(new CardView(c3, () => { })).Contains("Подключаюсь…"));
            c3.Preview(Link.Disconnected, false, false, true);
            Check("карточка: крышка открыта, наушники внутри", Visible(new CardView(c3, () => { })).Contains("Подключаюсь…"));
            c3.Config.Set("auto", false); c3.Preview(Link.Disconnected, false, false, true);
            Check("карточка: автоподключение выключено", Visible(new CardView(c3, () => { })).Contains("Кейс открыт"));
            c3.Config.Set("auto", true);
            ctl.Stop();
        }

        /// Русские буквы там, где их видно или слышно: надписи, имена для экранного диктора, подсказки.
        static IEnumerable<string> Russian(DependencyObject root)
        {
            foreach (var o in Shown(root))
            {
                var t = o as System.Windows.Controls.TextBlock;
                var e = o as FrameworkElement;
                var tip = e == null ? null : e.ToolTip as System.Windows.Controls.ToolTip;
                foreach (string s in new[] { t == null ? "" : t.Text, AutomationProperties.GetName(o), AutomationProperties.GetHelpText(o), tip == null ? "" : ((System.Windows.Controls.TextBlock)tip.Content).Text })
                    if (s != "Русский" && Russian(s)) yield return s;       // название языка не переводится
            }
        }
        static bool Russian(string s) { return s.Any(c => c >= 'А' && c <= 'я' || c == 'ё' || c == 'Ё'); }

        static void Languages(Controller ctl, Flyout fly, Action<string, int> click)
        {
            Func<bool> russian = () => { Lay(fly, 1032); return Russian((DependencyObject)fly.Content).Any(); };
            click("English", 0);
            Check("язык: выбрали английский, окно сразу по-английски", ctl.Config.Get("lang", "") == "en" && Visible(fly.Content).Contains("Settings") && !russian());
            click("Back", 0); click("Sound", 0); click("Equalizer", 0); click("Light bass", 0);
            Check("язык: дробные числа с точкой", BudsState.EqFromMsg(ctl.State.Msg(Sid.Eq))[0] == -4 && L.T("", "{0}", 1.5) == "1.5");
            Check("язык: карточка по-английски", Visible(new CardView(ctl, () => { })).Contains("Connected"));
            using (var m = Tray.Menu(ctl, () => { }, () => { }))
            {
                Tray.Fill(m, ctl, () => { }, () => { });
                Check("язык: меню значка по-английски", m.Items.Count > 5 && !m.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(x => Russian(x.Text ?? "")));
            }
            click("Back", 0); click("Back", 0); click("Settings", 0); click("Русский", 0);
            Check("язык: вернули русский", ctl.Config.Get("lang", "") == "ru" && Visible(fly.Content).Contains("Настройки") && russian() && L.T("{0}", "", 1.5) == "1,5");

            bool fits = true;
            foreach (string id in new[] { "ru", "en" })
                foreach (int mode in Flyout.AncOrder)
                {
                    L.Use(id);
                    ctl.State.Put(Sid.Anc, (long)mode);
                    // Самый длинный вариант: по сто процентов везде.
                    fits &= System.Text.RegularExpressions.Regex.Replace(Tray.Tip(ctl), @"\d+%|—", "100%").Length <= 63;
                }
            L.Use("ru");
            Check("подсказка значка помещается целиком на обоих языках", fits);
        }

        /// Раскладывает окно так, как оно встало бы на экране с такой высотой рабочей области.
        public static readonly double[] Scales = { 1, 1.25, 1.5, 1.75, 2, 2.25 };

        internal static void Lay(Flyout f, double height)
        {
            var e = (FrameworkElement)f.Content;
            f.Height = height;
            f.Content = null;
            e.Measure(new Size(f.Width, height)); e.Arrange(new Rect(0, 0, f.Width, height)); e.UpdateLayout();
            f.Content = e;
        }

        static IEnumerable<DependencyObject> Shown(DependencyObject o)
        {
            var e = o as UIElement;
            if (e != null && e.Visibility != Visibility.Visible) yield break;
            yield return o;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var x in Shown(VisualTreeHelper.GetChild(o, i))) yield return x;
        }

        /// Место элемента относительно видимой части окна, без оптического сдвига текста в строке.
        static Rect Place(FrameworkElement e, Visual root)
        {
            var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
            var lift = e.RenderTransform as TranslateTransform;
            r.Offset(-Dim.Shade, -Dim.Shade - (lift == null ? 0 : lift.Y));
            return r;
        }

        static double Contrast(Brush a, Brush b)
        {
            Func<byte, double> lin = v => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            Func<Brush, double> lum = x => { var c = ((SolidColorBrush)x).Color; return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B); };
            double p = lum(a), q = lum(b);
            return (Math.Max(p, q) + 0.05) / (Math.Min(p, q) + 0.05);
        }

        /// Правила Material 3, по которым собрано большое окно: проверяются на каждой странице и в каждом состоянии связи.
        static void Design()
        {
            Theme.NoAnim = true;
            Pump.Attach();
            var wrong = new Dictionary<string, List<string>>();
            Action<string, bool, string> rule = (name, ok, where) => { if (!wrong.ContainsKey(name)) wrong[name] = new List<string>(); if (!ok) wrong[name].Add(where); };

            foreach (var skin in Skin.All)
                foreach (bool dark in new[] { false, true })
                {
                    Theme.Apply(skin, dark);
                    string at = skin.Name + (dark ? ", тёмная" : ", светлая");
                    foreach (var x in new[] { new[] { Theme.OnSurface, Theme.Surface }, new[] { Theme.OnSurface, Theme.Container }, new[] { Theme.OnSurface, Theme.SecondaryCont }, new[] { Theme.OnVariant, Theme.Surface }, new[] { Theme.OnVariant, Theme.Container },
                        new[] { Theme.Primary, Theme.Surface }, new[] { Theme.OnPrimary, Theme.Primary }, new[] { Theme.OnPrimaryCont, Theme.PrimaryCont }, new[] { Theme.OnInverse, Theme.Inverse } })
                        rule("контраст текста не ниже 4,5", Contrast(x[0], x[1]) >= 4.5, at + " " + Contrast(x[0], x[1]).ToString("0.0"));
                    foreach (var x in new[] { new[] { Theme.Primary, Theme.Container }, new[] { Theme.Error, Theme.Surface }, new[] { Theme.Outline, Theme.Container } })
                        rule("контраст значков и границ не ниже 3", Contrast(x[0], x[1]) >= 3, at + " " + Contrast(x[0], x[1]).ToString("0.0"));
                }

            double real = Win.Scale;
            foreach (double k in Scales)
            {
                Win.Scale = k;
                foreach (var t in Typo.All)
                {
                    var x = Ui.Text("Н", t, Theme.OnSurface);
                    double line = (t.Line * x.FontFamily.Baseline / x.FontFamily.LineSpacing + ((TranslateTransform)x.RenderTransform).Y) * k;
                    rule("буквы стоят на целой точке экрана при масштабе 100–225%", Math.Abs(line - Math.Round(line)) < 0.001, k + ": " + t.Size + "/" + t.Line + ": " + line);
                }
            }
            Win.Scale = real;

            Theme.Apply(Skin.All[0], false);
            var live = new Controller(new Config(false), true);
            live.Start();
            Pump.Until(() => live.Ready);
            var states = new List<Controller> { live };
            foreach (Link link in Enum.GetValues(typeof(Link))) { var c = new Controller(new Config(false), true); c.Preview(link); states.Add(c); }
            var lost = new Controller(new Config(false), true); lost.Preview(Link.Disconnected, true); states.Add(lost);
            foreach (var c in states)
            {
                var f = new Flyout(c) { ShowSample = () => { } };
                f.Height = 1032; f.Go("main");
                foreach (string page in Snapshots.Pages)
                {
                    f.Go(page);
                    Pump.For(page == "health" && c == live ? 200 : 1);
                    Lay(f, 1032);
                    Rules(f, page + " " + (c == live ? "" : c == lost ? "KeyLost" : c.Link.ToString()), rule);
                    if (page == "main") rule("главный экран на Full HD целиком, без прокрутки", f.scroll.Most < 0.5, c.Link + " " + f.scroll.Most);
                    foreach (double low in new[] { 700.0, 560.0 }) Scrolls(f, page, low, page + " " + c.Link + " " + low, rule);
                    f.Height = 1032;
                }
                f.Go("main");
            }
            foreach (string found in new[] { null, "v11.12.13" })
                foreach (bool ask in new[] { false, true })
                    foreach (var c in new[] { live, lost })
                    {
                        var f = Fresh(c, found, ask);
                        f.Height = 1032; f.Go("main");
                        foreach (string page in new[] { "main", "more", "install" })
                        {
                            string where = page + ", обновление " + (found ?? "нет") + ", " + (ask ? "спрашиваем" : "ответили") + ", " + c.Link;
                            f.Go(page); Pump.For(1); Lay(f, 1032); Rules(f, where, rule);
                            if (page == "main") rule("главный экран на Full HD целиком, без прокрутки", f.scroll.Most < 0.5, where + " " + f.scroll.Most);
                            Scrolls(f, page, 560, where, rule);
                            f.Height = 1032;
                        }
                        f.Go("main");
                    }
            lost.Config.Set("login", "ask");
            var first = new Flyout(lost) { Height = 1032 };
            first.Go("main"); first.Go(first.Question); Pump.For(1); Lay(first, 1032); Rules(first, "login", rule);
            Scrolls(first, "login", 560, "login", rule);
            var later = Buttons(first.Content).FirstOrDefault(b => AutomationProperties.GetName(b) == L.T("Не сейчас", "Not now"));
            rule("автозапуск: спросили, отказ запомнили", first.Question == "login" && later != null, "вопрос");
            if (later != null) later.Click();
            rule("автозапуск: спросили, отказ запомнили", first.Question == null && lost.Config.Get("login", "") == "told", "ответ");
            var fit = new Flyout(live);
            fit.Height = 1032; fit.Go("main"); fit.Go("fit"); Lay(fit, 1032);
            Func<string, Morph> key = name => Buttons(fit.Content).FirstOrDefault(b => AutomationProperties.GetName(b) == name);
            Action<string, string> stage = (press, until) =>
            {
                double top = Place(key(press), (Visual)fit.Content).Top;
                key(press).Click();
                bool came = Pump.Until(() => key(until) != null && key(until).IsEnabled, 3000);
                Pump.For(30);
                Lay(fit, 1032);
                rule("проверка посадки: кнопка на каждом шаге на месте", came && Math.Abs(Place(key(until), (Visual)fit.Content).Top - top) < 0.5, press + " → " + until);
                Rules(fit, "fit, " + press + " → " + until, rule);
            };
            string begin = L.T("Начать проверку", "Start check"), halt = L.T("Остановить", "Stop");
            stage(begin, begin);        // играет другое устройство
            live.TakeAudio(); FakeBuds.Last.Battery(86, 92, false);
            Pump.Until(() => !live.State.OtherHostPlays && !live.State.RightInCase);
            FakeBuds.Last.FitTime = 60000; stage(begin, halt); stage(halt, begin);
            FakeBuds.Last.FitTime = 50; key(begin).Click(); Pump.For(400); Lay(fit, 1032); Rules(fit, "fit, итог", rule);
            live.Stop();
            foreach (var r in wrong) Check(r.Key + (r.Value.Count == 0 ? "" : " — " + r.Value.Count + ": " + string.Join("; ", r.Value.Distinct().Take(6))), r.Value.Count == 0);
        }

        static void Rules(Flyout f, string at, Action<string, bool, string> rule)
        {
            var root = (Visual)f.Content;
            Func<FrameworkElement, Rect> box = e => Place(e, root);
            Func<double, double, bool> same = (a, b) => Math.Abs(a - b) < 0.6;
            double prev = double.NaN;
            if (L.English) foreach (string s in Russian(root).DefaultIfEmpty("")) rule("в английском окне нет русских букв", s == "", at + " «" + s + "»");
            foreach (FrameworkElement e in f.body.Children)
            {
                if (e.Visibility != Visibility.Visible) continue;
                var r = box(e);
                if (!double.IsNaN(prev)) rule("между блоками 8, 12, 16 или 24", new[] { 8.0, 12, 16, 24 }.Any(x => same(r.Top - prev, x)), at + " " + (r.Top - prev));
                prev = r.Bottom;
            }
            foreach (var o in Shown(root))
            {
                var t = o as System.Windows.Controls.TextBlock;
                if (t != null && t.Text != "")
                {
                    string who = at + " «" + t.Text + "»";
                    rule("шрифты только из шкалы", Typo.All.Any(x => x.Size == t.FontSize && x.Line == t.LineHeight && x.Strong == (t.FontWeight == FontWeights.SemiBold)), who + " " + t.FontSize);
                    rule("текст нигде не обрезан", System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) == null, who);
                    if (t.TextAlignment == TextAlignment.Left && System.Windows.Controls.Grid.GetColumn(t) != 2)
                    {
                        double x = box(t).X;
                        rule("левый край текста на линиях 24, 32 и 72", same(x, 24) || same(x, 32) || same(x, Dim.Key), who + " " + x);
                    }
                }
                var m = o as Morph;
                if (m == null) continue;
                var b = box(m);
                string name = at + " «" + AutomationProperties.GetName(m) + "»";
                if (m.Background == Theme.Container || m.Background == Theme.PrimaryCont) rule("плашки от поля до поля: 16 слева и справа", same(b.Left, Dim.Pad) && same(b.Right, Dim.Wide - Dim.Pad), name + " " + b);
                var says = m.Child as System.Windows.Controls.TextBlock;
                if (says != null) rule("подпись не прижата к краям кнопки: по 8 с каждой стороны", says.DesiredSize.Width + 16 <= b.Width + 0.5, name + " " + (b.Width - says.DesiredSize.Width) / 2);
                if (m.Click != null) rule("цели не меньше 40", b.Width >= Dim.Small - 0.5 && b.Height >= Dim.Small - 0.5, name + " " + b.Size);
                var panel = VisualTreeHelper.GetParent(m) as System.Windows.Controls.Panel;
                if (panel != null && m.Click != null)
                {
                    Func<string> order = () => string.Join(" ", Enumerable.Range(0, panel.Children.Count).Select(i => panel.Children.IndexOf((UIElement)VisualTreeHelper.GetChild(panel, i))));
                    string was = order(); m.Ring(true);
                    rule("кольцо фокуса не меняет порядок обхода по Tab", order() == was, name + ": " + was + " → " + order());
                    m.Ring(false);
                }
                var row = m as Row;
                if (row == null) continue;
                name = at + " «" + row.Title.Text + "»";
                rule("строки не ниже 56, с пояснением — 72", b.Height >= (row.Sub == null ? Dim.One : Dim.Two) - 0.5, name + " " + b.Height);
                rule("название и пояснение умещаются в одну строчку", row.Title.ActualHeight < 25 && (row.Sub == null || row.Sub.ActualHeight < 21), name);
                foreach (FrameworkElement e in row.Box.Children)
                    if (System.Windows.Controls.Grid.GetColumn(e) == 2 && e.Visibility == Visibility.Visible)
                        rule("правый край кнопок и переключателей на одной линии", same(box(e).Right + e.Margin.Right, Dim.Wide - 2 * Dim.Pad), name + " " + box(e).Right);
            }
        }

        /// Низкий экран: в начале страницы нижний край растворяется, в конце последняя строка видна целиком.
        static void Scrolls(Flyout f, string page, double height, string at, Action<string, bool, string> rule)
        {
            f.Height = height;
            f.Go("main"); f.Go(page);
            Lay(f, height);
            var s = f.scroll;
            var root = (FrameworkElement)f.Content;
            rule("окно не выше экрана", root.ActualHeight <= height + 0.5, at + " " + root.ActualHeight);
            if (s.Most < 0.5) { rule("всё поместилось — затухания нет", s.Above == 0 && s.Below == 0, at); return; }
            rule("есть продолжение — нижний край растворяется", s.Above == 0 && s.Below > 0, at + " " + s.Below);
            s.Jump(s.Most); Lay(f, height);
            var last = f.body.Children.Cast<FrameworkElement>().Last(x => x.Visibility == Visibility.Visible);
            double left = root.ActualHeight - 2 * Dim.Shade - Place(last, root).Bottom;
            rule("в конце последняя строка видна целиком, под ней поле 16", s.Below == 0 && s.Above > 0 && Math.Abs(left - Dim.Pad) < 0.6, at + " " + left);
        }

        /// Только то, что видно на экране: без скрытых блоков.
        static IEnumerable<string> Visible(object o)
        {
            var e = o as UIElement;
            if (e != null && e.Visibility != Visibility.Visible) yield break;
            var t = o as System.Windows.Controls.TextBlock;
            if (t != null) { yield return t.Text; yield break; }
            var d = o as DependencyObject;
            if (d != null) foreach (object ch in LogicalTreeHelper.GetChildren(d)) foreach (string x in Visible(ch)) yield return x;
        }

        static IEnumerable<string> Texts(object o)
        {
            var t = o as System.Windows.Controls.TextBlock;
            if (t != null) { yield return t.Text; yield break; }
            var d = o as DependencyObject;
            if (d != null) foreach (object ch in LogicalTreeHelper.GetChildren(d)) foreach (string x in Texts(ch)) yield return x;
        }
    }

    /// Снимки всех экранов в PNG для проверки вёрстки.
    public static class Snapshots
    {
        public static readonly string[] Pages = { "main", "sound", "eq", "touch", "find", "fit", "health", "link", "more" };

        public static int Run(string dir, string lang)
        {
            Directory.CreateDirectory(dir);
            L.Use(lang);
            Theme.NoAnim = true;
            Pump.Attach();
            Theme.Apply(Skin.All[0], false);
            var live = new Controller(new Config(false), true);
            live.Start();
            Pump.Until(() => live.Ready);
            Pump.For(50);

            Shoot(live, "porcelain", false, dir, "", Pages);
            Scrolled(live, "main", 640, dir);
            Scrolled(live, "more", 640, dir);
            Glyphs(Path.Combine(dir, "symbols.png"));
            foreach (double k in SelfTest.Scales) foreach (string page in new[] { "main", "sound", "link" }) Scaled(live, page, k, dir);
            foreach (string page in Pages) Exact(live, page, dir);
            Shoot(live, "peony", true, dir, "", "main", "sound", "link");
            Shoot(live, "wintergreen", false, dir, "", "main");
            Shoot(live, "moonstone", true, dir, "", "health");
            Card(live, Path.Combine(dir, "card-dark.png"));
            Theme.Apply(Skin.All[0], false);
            Card(live, Path.Combine(dir, "card.png"));
            var opening = new Controller(new Config(false), true);
            opening.Preview(Link.Disconnected, false, true);
            Card(opening, Path.Combine(dir, "card-opening.png"));
            opening.Preview(Link.Disconnected);
            Card(opening, Path.Combine(dir, "card-off.png"));
            Frames(Path.Combine(dir, "frames.png"));
            Theme.Apply(Skin.Find("moonstone"), true);
            Menu(live, Path.Combine(dir, "menu.png"));

            live.State.Put(Sid.Anc, 0L);
            FakeBuds.Last.Battery(14, 38, false);
            Pump.For(80);
            Shoot(live, "hazel", true, dir, "-notworn", "main");
            foreach (var link in new[] { Link.NoRadio, Link.NotPaired, Link.Disconnected, Link.Connecting })
            {
                var c = new Controller(new Config(false), true);
                c.Preview(link);
                Shoot(c, "porcelain", false, dir, "-" + link, link == Link.Disconnected ? Pages : new[] { "main", "link" });
            }
            var lost = new Controller(new Config(false), true);
            lost.Preview(Link.Disconnected, true);
            Shoot(lost, "porcelain", false, dir, "-KeyLost", "main", "link");
            Icons(Path.Combine(dir, "tray.png"));
            foreach (bool ask in new[] { false, true })
            {
                Theme.Apply(Skin.All[0], ask);
                var f = SelfTest.Fresh(live, ask ? null : "v1.1.0", ask); f.Height = tall;
                f.Go("main");
                foreach (string page in ask ? new[] { "install", "more" } : new[] { "main", "more", "install" })
                {
                    f.Go(page); Pump.For(40);
                    if (page == "more") { f.Height = 1600; SelfTest.Lay(f, 1600); f.scroll.Jump(f.scroll.Most); }
                    Save((FrameworkElement)f.Content, (int)f.Width, page == "more" ? 1600 : tall, Path.Combine(dir, "app-" + page + (ask ? "-ask" : "") + ".png"));
                    f.Height = tall;
                }
                f.Go("main");
            }
            foreach (bool dark in new[] { false, true })
            {
                Theme.Apply(Skin.All[0], dark);
                var f = new Flyout(lost) { Height = tall };
                f.Go("main"); f.Go("login"); Pump.For(40);
                Save((FrameworkElement)f.Content, (int)f.Width, tall, Path.Combine(dir, "app-login" + (dark ? "-dark" : "") + ".png"));
                f.Go("main");
            }
            Fitting(live, dir);
            live.Stop();
            return 0;
        }

        /// Проверка посадки: идёт и закончилась.
        static void Fitting(Controller ctl, string dir)
        {
            Theme.Apply(Skin.All[0], false);
            ctl.TakeAudio();
            Pump.Until(() => !ctl.State.OtherHostPlays && !ctl.State.RightInCase);
            foreach (bool done in new[] { false, true })
            {
                FakeBuds.Last.FitTime = done ? 50 : 60000;
                var f = new Flyout(ctl) { Height = tall };
                f.Go("main"); f.Go("fit");
                SelfTest.Lay(f, tall);
                SelfTest.Buttons(f.Content).First(b => AutomationProperties.GetName(b) == L.T("Начать проверку", "Start check")).Click();
                Pump.For(300);
                Save((FrameworkElement)f.Content, (int)f.Width, tall, Path.Combine(dir, "fit-porcelain-" + (done ? "done" : "running") + ".png"));
                f.Go("main");
                Pump.For(100);
            }
        }

        static int tall = 1032;

        static void Shoot(Controller ctl, string skin, bool dark, string dir, string suffix, params string[] pages)
        {
            Theme.Apply(Skin.Find(skin), dark);
            var f = new Flyout(ctl) { Height = tall, ShowSample = () => { } };
            f.Go("main");
            foreach (string page in pages)
            {
                f.Go(page);
                Pump.For(page == "health" ? 300 : 40);
                Save((FrameworkElement)f.Content, (int)f.Width, tall, Path.Combine(dir, page + "-" + skin + (dark ? "-dark" : "") + suffix + ".png"));
            }
            f.Go("main");
        }

        /// Точка в точку, как на экране с масштабом 100%.
        static void Exact(Controller ctl, string page, string dir)
        {
            Theme.Apply(Skin.All[0], false);
            var f = new Flyout(ctl) { Height = tall };
            f.Go("main"); f.Go(page);
            Pump.For(page == "health" ? 300 : 40);
            Save((FrameworkElement)f.Content, (int)f.Width, tall, Path.Combine(dir, page + "-1x.png"), 1);
            f.Go("main");
        }

        /// Как окно выглядит на экране с другим масштабом: и округление размеров, и сдвиг букв считаются для него.
        static void Scaled(Controller ctl, string page, double k, string dir)
        {
            Theme.Apply(Skin.All[0], false);
            double real = Win.Scale;
            Win.Scale = k;
            var f = new Flyout(ctl) { Height = 640 };
            f.Go("main"); f.Go(page);
            Pump.For(1);
            var e = (FrameworkElement)f.Content;
            f.Content = null;
            VisualTreeHelper.SetRootDpi(e, new DpiScale(k, k));
            Save(e, (int)f.Width, 640, Path.Combine(dir, page + "-" + k * 100 + "%.png"), k);
            Win.Scale = real;
        }

        /// Страница в низком окне: в начале, посередине и в конце прокрутки.
        static void Scrolled(Controller ctl, string page, int height, string dir)
        {
            Theme.Apply(Skin.All[0], false);
            var f = new Flyout(ctl) { Height = height };
            f.Go("main"); f.Go(page);
            foreach (double at in new[] { 0, 0.5, 1 })
            {
                f.scroll.Jump(at * f.scroll.Most);
                Save((FrameworkElement)f.Content, (int)f.Width, height, Path.Combine(dir, page + "-" + height + "-" + (int)(at * 100) + ".png"));
            }
        }

        static void Save(FrameworkElement e, int w, int h, string file, double k = 1.5)
        {
            var win = e.Parent as Window;
            if (win != null) win.Content = null;
            e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout();
            Png(e, (int)(w * k), (int)(h * k), k, file);
            if (win != null) win.Content = e;
        }

        static void Png(Visual v, int w, int h, double k, string file)
        {
            var bmp = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var s = File.Create(file)) enc.Save(s);
        }

        /// Логотипы для пакета Microsoft Store: тот же рисунок, что на значке программы, во всех размерах, которые просит Windows.
        public static int Logos(string dir)
        {
            Directory.CreateDirectory(dir);
            Theme.Apply(Skin.All[0], false);
            foreach (int k in new[] { 100, 125, 150, 200, 400 })
            {
                Logo(dir, "StoreLogo.scale-" + k, 50 * k / 100.0, 1);
                Logo(dir, "Square44x44Logo.scale-" + k, 44 * k / 100.0, 1);
                Logo(dir, "Square150x150Logo.scale-" + k, 150 * k / 100.0, 0.6);
            }
            foreach (int px in new[] { 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256 })
                foreach (string plate in new[] { "", "_altform-unplated", "_altform-lightunplated" }) Logo(dir, "Square44x44Logo.targetsize-" + px + plate, px, 1);
            return 0;
        }

        /// part — какую часть картинки занимает значок, остальное — поля.
        static void Logo(string dir, string name, double size, double part)
        {
            int px = (int)Math.Ceiling(size);
            double n = px * part, k = n / 108, edge = (px - n) / 2;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x8F, 0xC9, 0xAD), Color.FromRgb(0x4E, 0x8A, 0x70), 60), null, new Rect(edge, edge, n, n), n * 0.24, n * 0.24);
                BudsArt.Device(dc, -1, new Point(edge + n * 0.47 + 4 * k, edge + n * 0.51 - 2 * k), k, false);
            }
            Png(v, px, px, 1, Path.Combine(dir, name + ".png"));
        }

        static void Card(Controller ctl, string file)
        {
            var v = new CardView(ctl, () => { });
            v.Measure(new Size(360, double.PositiveInfinity));
            Save(v, 360, (int)Math.Ceiling(v.DesiredSize.Height), file);
        }

        /// Раскадровка: крышка кейса открывается, наушники выезжают.
        static void Frames(string file)
        {
            var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Background = Theme.Container };
            // Крышка, левый, правый, яркость, цвет.
            foreach (var t in new[] { new[] { 0, 0, 0, 0.0, 0 }, new[] { 0.3, 0, 0, 0.3, 0 }, new[] { 0.7, 0, 0, 1.0, 0 }, new[] { 1, 0, 0, 1.0, 0 },
                new[] { 1, 0.2, 0, 1.0, 0 }, new[] { 1, 0.45, 0, 0.5, 0 }, new[] { 1, 0.55, 0.3, 0.1, 0 }, new[] { 1, 1, 1, 0.0, 0 },
                new[] { 1, 0, 1, 1.0, 1 }, new[] { 0.5, 0, 1, 0.5, 1 }, new[] { 0, 0, 1, 1.0, 1 }, new[] { 0, 0, 0, 1.0, 0 } })
            {
                var a = new BudsArt { Places = true, Width = 296, Height = 94, Margin = new Thickness(12, 34, 12, 14) };
                a.Show(new Pose { Led = t[4] > 0 ? Led.Orange : Led.White }, false);
                a.Lid = t[0]; a.Left = t[1]; a.Right = t[2]; a.Light = t[3];
                g.Children.Add(a);
            }
            Save(g, 1280, 435, file);
        }

        /// Все встроенные значки крупно: видно, не испорчен ли чей-то контур.
        static void Glyphs(string file)
        {
            var g = new System.Windows.Controls.WrapPanel { Background = Brushes.White };
            foreach (string n in Symbol.Names)
            {
                var s = new System.Windows.Controls.StackPanel { Width = 104, Margin = new Thickness(2, 8, 2, 4) };
                s.Children.Add(new Symbol(n, 64, Brushes.Black)); s.Children.Add(Ui.Centered(n, Typo.BodySmall, Brushes.Gray));
                g.Children.Add(s);
            }
            foreach (int m in Flyout.AncOrder) g.Children.Add(new System.Windows.Controls.Viewbox { Width = 64, Height = 64, Margin = new Thickness(22, 8, 22, 4), Child = new AncIcon(m, Brushes.Black) });
            Save(g, 1080, 480, file);
        }

        static void Menu(Controller ctl, string file)
        {
            var m = Tray.Menu(ctl, () => { }, () => { });
            Tray.Fill(m, ctl, () => { }, () => { });
            m.CreateControl();
            m.PerformLayout();
            using (var b = new System.Drawing.Bitmap(m.Width, m.Height)) { m.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, m.Width, m.Height)); b.Save(file); }
        }

        static void Icons(string file)
        {
            using (var bmp = new System.Drawing.Bitmap(8 + 44 * 8, 48))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                int n = 0;
                foreach (bool dark in new[] { true, false })
                {
                    using (var bg = new System.Drawing.SolidBrush(dark ? System.Drawing.Color.FromArgb(32, 32, 32) : System.Drawing.Color.FromArgb(238, 238, 238))) g.FillRectangle(bg, n * 44, 0, 400, 48);
                    foreach (int lvl in new[] { -1, 100, 62, 14 }) using (var i = Tray.Draw(lvl, dark, 32)) g.DrawImage(i, 8 + 44 * n++, 8);
                }
                bmp.Save(file);
            }
        }
    }

    /// Отчёт о том, что Windows знает о наушниках. Ничего не подключает и не меняет.
    public static class Diag
    {
        public static int Run(string file)
        {
            var s = new StringBuilder();
            s.AppendLine("Windows, сборка " + Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild", "?") + ", адаптер Bluetooth: " + (Bt.RadioOn() ? "включён" : "выключен"));
            s.AppendLine("Устройства:");
            foreach (var d in Bt.Devices())
            {
                var a = BtAudio.Active(d);
                s.AppendLine("  " + d.Name + " | канал " + (d.Connected ? "есть" : "нет") + " | звук " + (a == null ? "неизвестно" : a.Value ? "подключён" : "отключён") + (d.LooksLikeBuds ? " | <- наушники" : ""));
            }
            s.AppendLine("Звуковые устройства Bluetooth:");
            foreach (string l in BtAudio.Describe()) s.AppendLine("  " + l);
            var scan = new ProximityScanner();
            scan.Set(true, true);
            Thread.Sleep(8000);
            s.AppendLine("Сигнал наушников: " + (scan.Rssi == null ? "не слышно" : scan.Rssi + " дБм") + "; кейса: " +
                (scan.CaseRssi == null ? "не слышно (закрытый кейс молчит)" : scan.CaseRssi + " дБм, " + (scan.LidOpen ? "открыт" : "закрыт")));
            scan.Set(false);
            foreach (var d in Bt.Devices())
                if (d.LooksLikeBuds)
                    s.AppendLine("Отказ по ключу сопряжения за сутки: " + (Bt.KeyRejected(d.Address, DateTime.UtcNow.AddDays(-1)) ? "был" : "нет") +
                        "; звук на другом Bluetooth-устройстве: " + (BtAudio.OtherActive(d) ? "да" : "нет"));
            File.WriteAllText(file, s.ToString(), Encoding.UTF8);
            return 0;
        }
    }
}
