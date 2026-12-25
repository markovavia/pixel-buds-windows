// Клиент Maestro (настройки, заряд) и Fast Pair (звонок для поиска).
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PixelBuds
{
    /// Двусторонний поток байтов: настоящий RFCOMM-сокет или симулятор.
    public interface IDuplex
    {
        int Read(byte[] buffer);        // 0 — соединение закрыто
        void Write(byte[] data);
        void Close();
    }

    /// Номера полей SettingValue.
    public static class Sid
    {
        public const int AutoOta = 1, InEar = 2, GestureEnable = 4, GestureControl = 7, Multipoint = 11,
            AncLoop = 12, Anc = 13, FitMode = 14, VolumeEq = 15, Eq = 16, Balance = 17, Mono = 19,
            LoudWarning = 21, Conversation = 22, CaseSounds = 27, ReturnSound = 28, HeadGestures = 29,
            Bedtime = 36, TranslateAnc = 37, TapToMute = 38;

        public static readonly int[] All = {
            Anc, Eq, VolumeEq, Balance, Mono, Conversation, GestureEnable, GestureControl, AncLoop, InEar,
            Multipoint, HeadGestures, TapToMute, CaseSounds, ReturnSound, LoudWarning, AutoOta, Bedtime, TranslateAnc };
    }

    public class Cell
    {
        public int Level = -1;      // -1 — неизвестно
        public bool Charging, Wireless;
        public bool Stale;          // последнее известное значение (кейс молчит, пока в нём нет наушников)
    }

    /// Текущее состояние наушников. Все обращения — под lock(this).
    public class BudsState
    {
        public Cell Left = new Cell(), Right = new Cell(), Case = new Cell();
        public bool LeftInCase, RightInCase, HasRuntime;
        public bool OtherHostPlays;
        public readonly Dictionary<int, object> Settings = new Dictionary<int, object>();   // long или byte[]
        public string FwLeft = "", FwRight = "", FwCase = "", SnLeft = "", SnRight = "", SnCase = "";

        public long? Int(int id)
        {
            lock (this) { object o; return Settings.TryGetValue(id, out o) && o is long ? (long?)(long)o : null; }
        }
        public PbMsg Msg(int id)
        {
            lock (this) { object o; return Settings.TryGetValue(id, out o) && o is byte[] ? new PbMsg((byte[])o) : null; }
        }
        public object Raw(int id) { lock (this) { object o; Settings.TryGetValue(id, out o); return o; } }
        public void Put(int id, object v) { lock (this) { if (v == null) Settings.Remove(id); else Settings[id] = v; } }

        public int LowestBud
        {
            get
            {
                lock (this)
                {
                    if (Left.Level < 0) return Right.Level;
                    if (Right.Level < 0) return Left.Level;
                    return Math.Min(Left.Level, Right.Level);
                }
            }
        }

        // Баланс хранится как «зигзаг»: чётные — влево, нечётные — вправо.
        public static int BalanceFromRaw(long raw) { return (raw & 1) != 0 ? (int)(raw >> 1) + 1 : -(int)(raw >> 1); }
        public static long BalanceToRaw(int v)
        {
            v = Math.Max(-100, Math.Min(100, v));
            return v > 0 ? (long)(v - 1) << 1 | 1 : (long)(-v) << 1;
        }

        public static byte[] EqToRaw(float[] b)
        {
            var pb = new Pb();
            for (int i = 0; i < 5; i++) pb.Float(i + 1, Math.Max(-6f, Math.Min(6f, b[i])));
            return pb.Done();
        }
        public static float[] EqFromMsg(PbMsg m)
        {
            var r = new float[5];
            if (m != null) for (int i = 0; i < 5; i++) r[i] = m.Float(i + 1);
            return r;
        }

        /// Действие удержания: 5 — режимы звука, 6 — ассистент.
        public static int HoldAction(PbMsg m, bool left)
        {
            return m == null ? 0 : (int)m.Msg(left ? 1 : 2).Msg(4).Int(1);
        }
        public static byte[] HoldToRaw(int left, int right)
        {
            return new Pb().Msg(1, new Pb().Msg(4, new Pb().Var(1, left))).Msg(2, new Pb().Msg(4, new Pb().Var(1, right))).Done();
        }
        public static byte[] LoopToRaw(bool active, bool off, bool aware, bool adaptive)
        {
            return new Pb().Bool(1, active).Bool(2, off).Bool(3, aware).Bool(4, adaptive).Done();
        }
    }

    public class MaestroClient
    {
        const string Svc = "maestro_pw.Maestro";
        readonly IDuplex io;
        readonly object gate = new object();
        readonly Dictionary<string, TaskCompletionSource<byte[]>> pending = new Dictionary<string, TaskCompletionSource<byte[]>>();
        readonly Dictionary<string, Action<byte[]>> streams = new Dictionary<string, Action<byte[]>>();
        readonly TaskCompletionSource<uint> announced = new TaskCompletionSource<uint>();
        readonly Dictionary<string, SemaphoreSlim> turns = new Dictionary<string, SemaphoreSlim>();     // ответы различаются только по методу
        int closed;

        public readonly BudsState State;
        public uint Channel { get; private set; }
        public event Action Changed = delegate { };
        public event Action Closed = delegate { };

        public MaestroClient(IDuplex io, BudsState state) { this.io = io; State = state; }

        static string Key(uint ch, uint svc, uint method) { return ch + ":" + svc + ":" + method; }

        public void Close()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            try { io.Close(); } catch { }
            List<TaskCompletionSource<byte[]>> list;
            lock (gate) { list = new List<TaskCompletionSource<byte[]>>(pending.Values); pending.Clear(); streams.Clear(); }
            foreach (var t in list) Task.Run(() => t.TrySetException(new System.IO.IOException("соединение закрыто")));
            Task.Run(() => announced.TrySetException(new System.IO.IOException("соединение закрыто")));
            Task.Run(() => Closed());
        }

        public async Task Start()
        {
            var th = new Thread(ReadLoop) { IsBackground = true, Name = "maestro-read" };
            th.Start();

            // Наушники сами присылают сведения о прошивке и этим сообщают рабочий канал.
            if (await Task.WhenAny(announced.Task, Task.Delay(2000)).ConfigureAwait(false) != announced.Task)
            {
                foreach (uint ch in new uint[] { 18, 19, 21, 23, 24, 26 }) Send(RpcPacket.Request, ch, Svc, "GetSoftwareInfo", null);
                if (await Task.WhenAny(announced.Task, Task.Delay(3000)).ConfigureAwait(false) != announced.Task)
                    throw new TimeoutException("наушники не ответили");
            }
            Channel = await announced.Task.ConfigureAwait(false);
            Log.Write("Maestro: канал " + Channel);

            Subscribe(Channel, Svc, "SubscribeRuntimeInfo", OnRuntime);
            Subscribe(Channel, Svc, "SubscribeToSettingsChanges", OnSetting);
            Subscribe(Channel, "maestro_pw.Multipoint", "SubscribeToQuietModeStatus", delegate(byte[] d)
            {
                lock (State) State.OtherHostPlays = new PbMsg(d).Bool(1);
                Changed();
            });

            foreach (int id in Sid.All)
            {
                try { OnSetting(await Call(Channel, Svc, "ReadSetting", new Pb().Var(4, id).Done()).ConfigureAwait(false)); }
                catch (RpcException e) { Log.Write("Настройка " + id + " недоступна: " + e.Message); }
                catch (TimeoutException) { Log.Write("Настройка " + id + ": нет ответа"); }
            }
            try
            {
                var hw = new PbMsg(await Call(Channel, Svc, "GetHardwareInfo", null).ConfigureAwait(false)).Msg(7);
                lock (State) { State.SnCase = hw.Str(1); State.SnRight = hw.Str(2); State.SnLeft = hw.Str(3); }
            }
            catch (RpcException) { }
            catch (TimeoutException) { }
            Changed();
        }

        void ReadLoop()
        {
            var dec = new HdlcDecoder();
            var buf = new byte[4096];
            try
            {
                while (true)
                {
                    int n = io.Read(buf);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++)
                    {
                        uint addr;
                        var frame = dec.Push(buf[i], out addr);
                        if (frame == null) continue;
                        try { Handle(RpcPacket.Decode(frame)); }
                        catch (System.IO.InvalidDataException e) { Log.Write("Пакет пропущен: " + e.Message); }
                    }
                }
            }
            catch (Exception e) { if (closed == 0) Log.Write("Соединение Maestro прервано: " + e.Message); }
            Close();
        }

        void Handle(RpcPacket p)
        {
            if (p.Type == RpcPacket.Response && p.Method == RpcPacket.Hash("GetSoftwareInfo") && p.Status == 0)
            {
                var m = new PbMsg(p.Payload);
                var fw = m.Msg(4);
                lock (State) { State.FwCase = fw.Msg(1).Str(2); State.FwRight = fw.Msg(2).Str(2); State.FwLeft = fw.Msg(3).Str(2); }
                Task.Run(() => announced.TrySetResult(p.Channel));
                return;
            }
            string key = Key(p.Channel, p.Service, p.Method);
            TaskCompletionSource<byte[]> tcs = null;
            Action<byte[]> stream = null;
            lock (gate)
            {
                if (p.Type == RpcPacket.ServerStream || p.Type == RpcPacket.Response) streams.TryGetValue(key, out stream);
                // Ответ на подписку приходит, когда поток закончился: дальше слушать нечего.
                if ((p.Type == RpcPacket.Response || p.Type == RpcPacket.ServerError) && pending.TryGetValue(key, out tcs)) { pending.Remove(key); streams.Remove(key); }
            }
            if (stream != null && (p.Payload.Length > 0 || p.Type == RpcPacket.ServerStream)) stream(p.Payload);
            if (p.Type == RpcPacket.ServerError || p.Status != 0 && tcs == null) Log.Write("Ошибка RPC " + p.Method.ToString("x8") + ": " + p.Status);
            if (tcs == null) return;
            // Продолжения не должны выполняться в потоке чтения.
            if (p.Status == 0 && p.Type == RpcPacket.Response) Task.Run(() => tcs.TrySetResult(p.Payload));
            else Task.Run(() => tcs.TrySetException(new RpcException(p.Status)));
        }

        void Send(int type, uint ch, string svc, string method, byte[] payload, uint status = 0)
        {
            var p = new RpcPacket { Type = type, Channel = ch, Service = RpcPacket.Hash(svc), Method = RpcPacket.Hash(method), Status = status };
            if (payload != null) p.Payload = payload;
            var bytes = p.Encode();
            lock (io) io.Write(bytes);
        }

        public async Task<byte[]> Call(uint ch, string svc, string method, byte[] payload, int ms = 4000)
        {
            string key = Key(ch, RpcPacket.Hash(svc), RpcPacket.Hash(method));
            SemaphoreSlim turn;
            lock (gate) if (!turns.TryGetValue(key, out turn)) turns[key] = turn = new SemaphoreSlim(1);
            await turn.WaitAsync().ConfigureAwait(false);
            try
            {
                var tcs = new TaskCompletionSource<byte[]>();
                lock (gate)
                {
                    if (closed != 0) throw new System.IO.IOException("соединение закрыто");
                    pending[key] = tcs;
                }
                // Отправка может ждать радиоканал, поэтому не выполняется в потоке интерфейса.
                await Task.Run(() => Send(RpcPacket.Request, ch, svc, method, payload)).ConfigureAwait(false);
                if (await Task.WhenAny(tcs.Task, Task.Delay(ms)).ConfigureAwait(false) != tcs.Task)
                {
                    lock (gate) pending.Remove(key);
                    throw new TimeoutException("наушники не ответили");
                }
                return await tcs.Task.ConfigureAwait(false);
            }
            finally { turn.Release(); }
        }

        public void Subscribe(uint ch, string svc, string method, Action<byte[]> handler)
        {
            lock (gate) streams[Key(ch, RpcPacket.Hash(svc), RpcPacket.Hash(method))] = handler;
            Send(RpcPacket.Request, ch, svc, method, null);
        }

        /// Слушает поток, который наушники закрывают сами, и заканчивается вместе с ним. Отказ и обрыв связи — исключения.
        public async Task Listen(uint ch, string svc, string method, Action<byte[]> handler, int ms, CancellationToken stop)
        {
            lock (gate) streams[Key(ch, RpcPacket.Hash(svc), RpcPacket.Hash(method))] = handler;
            try
            {
                var end = Call(ch, svc, method, null, ms);
                using (stop.Register(() => Task.Run(() => Unsubscribe(ch, svc, method)))) await end.ConfigureAwait(false);
            }
            finally { Unsubscribe(ch, svc, method); }
        }

        /// Прекращает слушать поток. Если его конца ждёт Listen, она заканчивается отменой.
        public void Unsubscribe(uint ch, string svc, string method)
        {
            string key = Key(ch, RpcPacket.Hash(svc), RpcPacket.Hash(method));
            TaskCompletionSource<byte[]> tcs;
            lock (gate)
            {
                if (!streams.Remove(key)) return;
                if (pending.TryGetValue(key, out tcs)) pending.Remove(key);
            }
            if (tcs != null) Task.Run(() => tcs.TrySetCanceled());
            try { Send(RpcPacket.ClientError, ch, svc, method, null, 1); } catch { }
        }

        void OnRuntime(byte[] d)
        {
            var m = new PbMsg(d);
            var bat = m.Msg(6);
            var place = m.Msg(7);
            lock (State)
            {
                ReadCell(bat, 1, State.Case, true);
                ReadCell(bat, 2, State.Left, false);
                ReadCell(bat, 3, State.Right, false);
                State.RightInCase = place.Bool(1);
                State.LeftInCase = place.Bool(2);
                State.HasRuntime = true;
            }
            Changed();
        }

        static void ReadCell(PbMsg bat, int field, Cell c, bool keep)
        {
            if (!bat.Has(field))
            {
                c.Charging = false;
                if (keep) c.Stale = true; else c.Level = -1;
                return;
            }
            var m = bat.Msg(field);
            int st = (int)m.Int(2);
            c.Level = (int)Math.Max(0, Math.Min(100, m.Int(1)));
            c.Charging = st >= 2;
            c.Wireless = st == 3;
            c.Stale = false;
        }

        void OnSetting(byte[] d)
        {
            var m = new PbMsg(d);
            if (!m.Has(4)) return;      // временные состояния (перевод, микрофон) не показываем
            foreach (var f in m.Msg(4).Fields)
                State.Put(f.Num, f.Num == Sid.TranslateAnc ? (object)new PbMsg(f.Data).Int(1) : f.Wire == 2 ? (object)f.Data : (long)f.Value);
            Changed();
        }

        public Task Write(int id, object value)
        {
            var s = new Pb();
            if (id == Sid.TranslateAnc) s.Msg(id, new Pb().Var(1, (long)value));     // единственный флаг во вложенном сообщении
            else if (value is byte[]) s.Bytes(id, (byte[])value); else s.Var(id, (long)value);
            return Call(Channel, Svc, "WriteSetting", new Pb().Msg(4, s).Done());
        }

        /// hold — забрать звук на этот ПК; без hold — снова разрешить другим устройствам его забирать.
        public Task TakeAudio(bool hold)
        {
            return Call(Channel, "maestro_pw.Multipoint", "ForceMultipointSwitch",
                new Pb().Var(1, Channel < 23 ? 10 : 13).Bool(2, !hold).Done());
        }

        /// Канал конкретного наушника: проверка посадки и дозиметр работают отдельно для каждого.
        public uint SideChannel(bool left) { return (Channel < 23 ? 19u : 24u) + (left ? 0u : 2u); }
    }

    /// Поиск наушников через Google Fast Pair.
    public class Ringer
    {
        readonly IDuplex io;
        public event Action<bool, bool> Status = delegate { };      // левый, правый звонит
        public event Action<string> Failed = delegate { };
        volatile bool closed;

        public Ringer(IDuplex io)
        {
            this.io = io;
            new Thread(Loop) { IsBackground = true, Name = "fastpair-read" }.Start();
        }

        public static byte[] Frame(byte group, byte code, params byte[] data)
        {
            var r = new byte[4 + data.Length];
            r[0] = group; r[1] = code; r[2] = (byte)(data.Length >> 8); r[3] = (byte)data.Length;
            data.CopyTo(r, 4);
            return r;
        }

        public void Ring(bool left, bool right) { io.Write(Frame(4, 1, (byte)((right ? 1 : 0) | (left ? 2 : 0)))); }
        public void Close() { closed = true; try { io.Close(); } catch { } }

        void Loop()
        {
            var acc = new List<byte>();
            var buf = new byte[1024];
            try
            {
                while (true)
                {
                    int n = io.Read(buf);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++) acc.Add(buf[i]);
                    while (acc.Count >= 4)
                    {
                        int len = acc[2] << 8 | acc[3];
                        if (acc.Count < 4 + len) break;
                        byte g = acc[0], c = acc[1];
                        var d = acc.GetRange(4, len).ToArray();
                        acc.RemoveRange(0, 4 + len);
                        if (g == 4 && c == 1 && len > 0)
                        {
                            io.Write(Frame(0xFF, 1, 4, 1));
                            Status((d[0] & 2) != 0, (d[0] & 1) != 0);
                        }
                        else if (g == 0xFF && c == 2 && len >= 3 && d[1] == 4) Failed(L.T("Наушники отклонили команду", "The earbuds rejected the command"));
                    }
                }
            }
            catch (Exception e) { if (!closed) Log.Write("Fast Pair: " + e.Message); }
            if (!closed) Failed(L.T("Связь с наушниками прервана", "Lost the connection to the earbuds"));
        }
    }
}
