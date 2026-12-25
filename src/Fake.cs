// Симулятор наушников для --demo и тестов. Говорит на том же протоколе, что и устройство.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PixelBuds
{
    public class FakeBuds : IDuplex
    {
        readonly BlockingCollection<byte[]> toHost = new BlockingCollection<byte[]>();
        readonly HdlcDecoder dec = new HdlcDecoder();
        readonly Dictionary<int, byte[]> settings = new Dictionary<int, byte[]>();
        readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        public const uint Ch = 19;
        public static FakeBuds Last;        // для тестов: что на самом деле дошло до наушников
        public int Refuse = -1;             // для тестов: отказывать в записи этой настройки

        // Проверка посадки. Каналы наушников, где она идёт и где слушают результат.
        readonly HashSet<uint> testing = new HashSet<uint>(), listening = new HashSet<uint>();
        public int Unworn, FitTime = 300;   // для тестов: кто не надет (1 — правый, 2 — левый, 3 — оба) и сколько миллисекунд идёт проверка
        public static bool Stuck;           // для тестов: наушники остались в режиме проверки посадки с прошлого раза

        public byte[] Stored(int id) { lock (settings) return settings[id]; }

        /// Для тестов: проверка этого наушника когда-то началась и не закончилась.
        public void Hang(bool left) { lock (testing) testing.Add(left ? 19u : 21u); }

        // Заряд и положение: сначала правый лежит в кейсе и заряжается. quiet — звук идёт с другого устройства.
        byte[] runtime = new Pb().Msg(6, new Pb().Msg(1, new Pb().Var(1, 64).Var(2, 1)).Msg(2, new Pb().Var(1, 86).Var(2, 1)).Msg(3, new Pb().Var(1, 92).Var(2, 2)))
            .Msg(7, new Pb().Bool(1, true).Bool(2, false)).Done();
        bool quiet = true;

        /// Присылает новый заряд. Пока оба наушника вне кейса, кейс о себе не сообщает.
        public void Battery(int left, int right, bool charging, bool inside = false)
        {
            int st = charging ? 2 : 1;
            runtime = new Pb().Msg(6, new Pb().Msg(2, new Pb().Var(1, left).Var(2, st)).Msg(3, new Pb().Var(1, right).Var(2, st))).Msg(7, new Pb().Bool(1, inside).Bool(2, inside)).Done();
            Reply(Ch, "maestro_pw.Maestro", "SubscribeRuntimeInfo", RpcPacket.ServerStream, runtime);
        }

        /// Для тестов и показа: какие наушники в кейсе, заряд кейса и на проводе ли он.
        public void Place(bool leftIn, bool rightIn, int box = 64, bool plugged = false)
        {
            var bat = new Pb();
            if (leftIn || rightIn || plugged) bat.Msg(1, new Pb().Var(1, box).Var(2, plugged ? 2 : 1));
            bat.Msg(2, new Pb().Var(1, 86).Var(2, leftIn ? 2 : 1)).Msg(3, new Pb().Var(1, 92).Var(2, rightIn ? 2 : 1));
            runtime = new Pb().Msg(6, bat).Msg(7, new Pb().Bool(1, rightIn).Bool(2, leftIn)).Done();
            Reply(Ch, "maestro_pw.Maestro", "SubscribeRuntimeInfo", RpcPacket.ServerStream, runtime);
        }

        /// same — прежняя связь с теми же наушниками: они помнят и настройки, и незаконченную проверку посадки.
        public FakeBuds(FakeBuds same = null)
        {
            foreach (string n in new[] { "GetSoftwareInfo", "GetHardwareInfo", "SubscribeRuntimeInfo", "WriteSetting", "ReadSetting",
                "SubscribeToSettingsChanges", "SubscribeToQuietModeStatus", "ForceMultipointSwitch", "StartTest", "EndTest",
                "SubscribeToResults", "FetchDailySummaries", "SubscribeToLiveDb" }) names[RpcPacket.Hash(n)] = n;
            foreach (int id in new[] { 1, 2, 4, 11, 15, 22, 27, 28, 36 }) settings[id] = new Pb().Bool(id, id != 1).Done();
            settings[19] = new Pb().Bool(19, false).Done();
            settings[21] = new Pb().Bool(21, true).Done();
            settings[38] = new Pb().Bool(38, false).Done();
            settings[29] = new Pb().Var(29, 2).Done();
            settings[13] = new Pb().Var(13, 2).Done();
            settings[17] = new Pb().Var(17, 0).Done();
            settings[14] = new Pb().Var(14, Stuck ? 1 : 0).Done();
            settings[16] = new Pb().Bytes(16, BudsState.EqToRaw(new[] { 3f, 1.5f, -1f, 0.5f, 2f })).Done();
            settings[7] = new Pb().Bytes(7, BudsState.HoldToRaw(5, 6)).Done();
            settings[12] = new Pb().Bytes(12, BudsState.LoopToRaw(true, false, true, true)).Done();
            settings[37] = new Pb().Msg(37, new Pb().Bool(1, true)).Done();
            if (same != null)
            {
                lock (same.settings) foreach (var x in same.settings) settings[x.Key] = x.Value;
                lock (same.testing) testing.UnionWith(same.testing);
                runtime = same.runtime; quiet = same.quiet; Unworn = same.Unworn; FitTime = same.FitTime;
            }
            Last = this;        // в самом конце: другой поток может спросить настройки сразу
            Reply(Ch, "maestro_pw.Maestro", "GetSoftwareInfo", RpcPacket.Response, Software(), 0, 0xFFFFFFFF);
        }

        static byte[] Software()
        {
            Func<string, Pb> v = s => new Pb().Str(1, "1760000000").Str(2, s);
            return new Pb().Msg(4, new Pb().Msg(1, v("4.30")).Msg(2, v("4.467")).Msg(3, v("4.467"))).Done();
        }

        void Reply(uint ch, string svc, string method, int type, byte[] payload, uint status = 0, uint call = 0)
        {
            Reply(ch, RpcPacket.Hash(svc), RpcPacket.Hash(method), type, payload, status, call);
        }
        void Reply(uint ch, uint svc, uint method, int type, byte[] payload, uint status, uint call)
        {
            if (toHost.IsAddingCompleted) return;
            toHost.Add(new RpcPacket { Type = type, Channel = ch, Service = svc, Method = method, Payload = payload ?? new byte[0], Status = status, Call = call }.Encode());
        }

        public int Read(byte[] b)
        {
            byte[] d;
            try { d = toHost.Take(); } catch (InvalidOperationException) { return 0; }
            d.CopyTo(b, 0);
            return d.Length;
        }
        public void Close() { toHost.CompleteAdding(); }

        public void Write(byte[] data)
        {
            foreach (byte b in data)
            {
                uint a;
                var f = dec.Push(b, out a);
                if (f != null) Handle(RpcPacket.Decode(f));
            }
        }

        /// Заканчивает проверку посадки. false — она и не шла.
        bool FitDone(uint ch, float fit)
        {
            bool heard;
            lock (testing) { if (!testing.Remove(ch)) return false; heard = listening.Remove(ch); }
            if (!heard) return true;
            Reply(ch, "maestro_pw.EartipFitTest", "SubscribeToResults", RpcPacket.ServerStream, new Pb().Float(1, fit).Float(2, fit < 255 ? 12f : 255f).Done());
            Reply(ch, "maestro_pw.EartipFitTest", "SubscribeToResults", RpcPacket.Response, null);
            return true;
        }

        void Handle(RpcPacket p)
        {
            string n; names.TryGetValue(p.Method, out n);
            if (p.Type == RpcPacket.ClientError && n == "SubscribeToResults") lock (testing) listening.Remove(p.Channel);
            if (p.Type != RpcPacket.Request) return;
            Action<byte[]> ok = d => Reply(p.Channel, p.Service, p.Method, RpcPacket.Response, d, 0, 0);
            Action refuse = () => Reply(p.Channel, p.Service, p.Method, RpcPacket.Response, null, 9, 0);
            Action<byte[]> stream = d => Reply(p.Channel, p.Service, p.Method, RpcPacket.ServerStream, d, 0, 0);
            switch (n)
            {
                case "GetSoftwareInfo": if (p.Channel == Ch) ok(Software()); break;
                case "GetHardwareInfo": ok(new Pb().Var(1, 6).Msg(7, new Pb().Str(1, "DEMO-CASE").Str(2, "DEMO-RIGHT").Str(3, "DEMO-LEFT")).Done()); break;
                case "SubscribeRuntimeInfo": stream(runtime); break;
                case "SubscribeToQuietModeStatus": stream(quiet ? new Pb().Bool(1, true).Done() : null); break;
                case "ReadSetting":
                    byte[] v;
                    if (settings.TryGetValue((int)new PbMsg(p.Payload).Int(4), out v)) ok(new Pb().Bytes(4, v).Done());
                    else Reply(p.Channel, p.Service, p.Method, RpcPacket.ServerError, null, 2, 0);
                    break;
                case "WriteSetting":
                    var raw = new PbMsg(p.Payload).Get(4).Data;
                    int id = new PbMsg(raw).Fields[0].Num;
                    if (id == Refuse) { refuse(); break; }
                    lock (settings) settings[id] = raw;
                    ok(null);
                    Reply(Ch, "maestro_pw.Maestro", "SubscribeToSettingsChanges", RpcPacket.ServerStream, new Pb().Bytes(4, raw).Done());
                    break;
                case "ForceMultipointSwitch":
                    quiet = false;
                    ok(null);
                    Reply(Ch, "maestro_pw.Multipoint", "SubscribeToQuietModeStatus", RpcPacket.ServerStream, null);
                    break;
                // Как у настоящих наушников: слушать результат можно, только когда проверка уже идёт; последний результат — окончательный,
                // после него наушник сам заканчивает проверку и закрывает поток.
                case "StartTest":
                    bool on = (Unworn & (p.Channel == 19 ? 2 : 1)) == 0 && new PbMsg(Stored(Sid.FitMode)).Int(Sid.FitMode) == 1;
                    lock (testing) on = on && testing.Add(p.Channel);
                    if (!on) { refuse(); break; }
                    ok(null);
                    Task.Delay(FitTime).ContinueWith(t => FitDone(p.Channel, p.Channel == 19 ? 142f : 61f));
                    break;
                case "SubscribeToResults":
                    bool runs;
                    lock (testing) if (runs = testing.Contains(p.Channel)) listening.Add(p.Channel);
                    if (runs) stream(new Pb().Float(1, 255f).Float(2, 255f).Done()); else refuse();
                    break;
                case "EndTest": if (FitDone(p.Channel, 255f)) ok(null); else refuse(); break;
                case "FetchDailySummaries":
                    ok(new Pb().Var(1, 100).Msg(2, new Pb().Var(1, 98).Float(6, (float)(0.27 * Controller.WeeklyLimit)))
                        .Msg(2, new Pb().Var(1, 90).Float(6, 9e11f)).Float(5, (float)(0.4 * Controller.DailyLimit)).Done());
                    break;
                case "SubscribeToLiveDb": stream(new Pb().Float(2, (float)Math.Pow(10, 6.8)).Done()); break;
            }
        }
    }

    public class FakeRinger : IDuplex
    {
        public static volatile int Ringing;     // для тестов: 1 — правый, 2 — левый, 3 — оба
        public static volatile int WriteLag, ReplyLag;      // для тестов: сколько миллисекунд идут команда и ответ
        readonly BlockingCollection<byte[]> q = new BlockingCollection<byte[]>();
        public int Read(byte[] b)
        {
            byte[] d;
            try { d = q.Take(); } catch (InvalidOperationException) { return 0; }
            if (ReplyLag > 0) Thread.Sleep(ReplyLag);
            d.CopyTo(b, 0); return d.Length;
        }
        public void Write(byte[] d) { if (d[0] == 4) { if (WriteLag > 0) Thread.Sleep(WriteLag); Ringing = d[4]; q.Add(Ringer.Frame(0xFF, 1, 4, 1)); q.Add(d); } }
        public void Close() { q.CompleteAdding(); }
    }
}
