// Работа с Bluetooth Windows: список устройств, RFCOMM, подключение звука, BLE-сигнал, сопряжение.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Foundation;

namespace PixelBuds
{
    public class BtDevice
    {
        public ulong Address;
        public string Name;
        public bool Connected, Paired, IsAudio;
        public bool LooksLikeBuds { get { return Name.IndexOf("pixel buds", StringComparison.OrdinalIgnoreCase) >= 0; } }
    }

    public static class Bt
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SearchParams
        {
            public int Size;
            public int Authenticated, Remembered, Unknown, Connected, Inquiry;
            public byte Timeout;
            public IntPtr Radio;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct SystemTime { public short a, b, c, d, e, f, g, h; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DeviceInfo
        {
            public int Size;
            public ulong Address;
            public uint Class;
            public int Connected, Remembered, Authenticated;
            public SystemTime Seen, Used;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
        }

        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr BluetoothFindFirstDevice(ref SearchParams p, ref DeviceInfo d);
        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool BluetoothFindNextDevice(IntPtr h, ref DeviceInfo d);
        [DllImport("bthprops.cpl")]
        static extern bool BluetoothFindDeviceClose(IntPtr h);
        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)]
        static extern int BluetoothSetServiceState(IntPtr radio, ref DeviceInfo d, ref Guid service, int flags);

        static List<DeviceInfo> Find()
        {
            var res = new List<DeviceInfo>();
            var p = new SearchParams { Authenticated = 1, Remembered = 1, Connected = 1 };
            p.Size = Marshal.SizeOf(p);
            var d = new DeviceInfo();
            d.Size = Marshal.SizeOf(d);
            IntPtr h = BluetoothFindFirstDevice(ref p, ref d);
            if (h == IntPtr.Zero) return res;
            try
            {
                do { res.Add(d); d = new DeviceInfo(); d.Size = Marshal.SizeOf(d); }
                while (BluetoothFindNextDevice(h, ref d));
            }
            finally { BluetoothFindDeviceClose(h); }
            return res;
        }

        /// Известные Windows устройства (без поиска в эфире).
        public static List<BtDevice> Devices()
        {
            var res = new List<BtDevice>();
            foreach (var d in Find())
                res.Add(new BtDevice
                {
                    Address = d.Address, Name = d.Name ?? "", Connected = d.Connected != 0,
                    Paired = d.Authenticated != 0 || d.Remembered != 0, IsAudio = (d.Class >> 8 & 0x1F) == 4
                });
            return res;
        }

        /// Включает профили A2DP и гарнитуры, если Windows ещё не создала для них звуковые устройства.
        public static void EnableAudioServices(ulong address)
        {
            foreach (var x in Find())
            {
                if (x.Address != address) continue;
                foreach (string id in new[] { "0000110B-0000-1000-8000-00805F9B34FB", "0000111E-0000-1000-8000-00805F9B34FB" })
                {
                    var d = x; d.Size = Marshal.SizeOf(d);
                    var g = new Guid(id);
                    int r = BluetoothSetServiceState(IntPtr.Zero, ref d, ref g, 1);
                    if (r != 0) Log.Write("Включение профиля " + id.Substring(4, 4) + ": код " + r);
                }
            }
        }

        /// Отвергли ли наушники ключ сопряжения после указанного момента.
        /// Сам запрос на подключение об этом не сообщает: Windows пишет отказ только в системный журнал.
        public static bool KeyRejected(ulong address, DateTime sinceUtc)
        {
            string mac = Regex.Replace(address.ToString("x12"), "(..)(?!$)", "$1:");
            string query = "*[System[Provider[@Name='BTHUSB' or @Name='BTHMINI'] and EventID=16 and TimeCreated[@SystemTime>='" +
                sinceUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) + "']]]";
            try
            {
                using (var r = new EventLogReader(new EventLogQuery("System", PathType.LogName, query)))
                    for (EventRecord e; (e = r.ReadEvent()) != null; )
                        using (e)
                            foreach (var p in e.Properties)
                                if (Convert.ToString(p.Value).IndexOf(mac, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch (EventLogException x) { Log.Write("Системный журнал: " + x.Message); }
            catch (UnauthorizedAccessException x) { Log.Write("Системный журнал: " + x.Message); }
            return false;
        }

        /// Удаляет сопряжение. true — устройства в Windows больше нет.
        public static bool Forget(ulong address)
        {
            int r = BluetoothRemoveDevice(ref address);
            Log.Write("Удаление прежнего сопряжения: код " + r);
            return r == 0 || r == 1168;     // 1168 — устройство уже удалено
        }
        [DllImport("bthprops.cpl")] static extern int BluetoothRemoveDevice(ref ulong address);

        public static bool RadioOn()
        {
            var p = new int[] { 4 };
            IntPtr radio;
            IntPtr h = BluetoothFindFirstRadio(p, out radio);
            if (h == IntPtr.Zero) return false;
            CloseHandle(radio);
            BluetoothFindRadioClose(h);
            return true;
        }
        [DllImport("bthprops.cpl")] static extern IntPtr BluetoothFindFirstRadio(int[] p, out IntPtr radio);
        [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }

    /// Адрес RFCOMM (SOCKADDR_BTH): Windows сама находит порт по UUID службы.
    class BtEndPoint : EndPoint
    {
        readonly ulong address; readonly Guid service;
        public BtEndPoint(ulong a, Guid s) { address = a; service = s; }
        public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }
        public override SocketAddress Serialize()
        {
            var sa = new SocketAddress(AddressFamily, 30);
            var a = BitConverter.GetBytes(address);
            for (int i = 0; i < 8; i++) sa[2 + i] = a[i];
            var g = service.ToByteArray();
            for (int i = 0; i < 16; i++) sa[10 + i] = g[i];
            return sa;
        }
        public override EndPoint Create(SocketAddress sa) { return this; }
    }

    public class RfcommLink : IDuplex
    {
        public static readonly Guid Maestro = new Guid("25e97ff7-24ce-4c4c-8951-f764a708f7b5");
        public static readonly Guid FastPair = new Guid("df21fe2c-2515-4fdb-8886-f12c4d67927c");
        readonly Socket s;

        public RfcommLink(ulong address, Guid service)
        {
            s = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
            try { s.Connect(new BtEndPoint(address, service)); }
            catch { s.Close(); throw; }
        }
        public int Read(byte[] b) { return s.Receive(b, 0, b.Length, SocketFlags.None); }
        public void Write(byte[] d) { int p = 0; while (p < d.Length) p += s.Send(d, p, d.Length - p, SocketFlags.None); }
        public void Close() { try { s.Shutdown(SocketShutdown.Both); } catch { } s.Close(); }
    }

    /// Подключение и отключение звука — то же, что кнопка «Подключить» в параметрах Windows.
    public static class BtAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection { void GetCount(out int n); void Item(int i, out IMMDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void OpenPropertyStore(int access, out IPropertyStore s);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out int state);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore { void GetCount(out int n); void GetAt(int i, out PropKey k); void GetValue(ref PropKey k, out PropVar v); }
        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceTopology { void GetConnectorCount(out int n); void GetConnector(int i, out IConnector c); }
        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IConnector
        {
            void GetConnectorType(out int t); void GetDataFlow(out int f); void ConnectTo(IConnector c); void Disconnect();
            void IsConnected(out int b); void GetConnectedTo(out IConnector c);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string s);
            void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string s);
        }
        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IKsControl { [PreserveSig] int KsProperty(ref KsProp p, int len, IntPtr data, int dataLen, out int ret); }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            void Initialize(int share, uint flags, long buffer, long period, ref WaveFormat f, IntPtr session);
            void GetBufferSize(out int frames); void GetStreamLatency(out long t); void GetCurrentPadding(out int frames);
            void IsFormatSupported(int share, ref WaveFormat f, out IntPtr closest); void GetMixFormat(out IntPtr f); void GetDevicePeriod(out long usual, out long least);
            void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr h);
            void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioRenderClient { void GetBuffer(int frames, out IntPtr data); void ReleaseBuffer(int frames, int flags); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr n); void UnregisterControlChangeNotify(IntPtr n); void GetChannelCount(out int n);
            void SetMasterVolumeLevel(float db, IntPtr ctx); void SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            void GetMasterVolumeLevel(out float db); void GetMasterVolumeLevelScalar(out float v);
            void SetChannelVolumeLevel(int ch, float db, IntPtr ctx); void SetChannelVolumeLevelScalar(int ch, float v, IntPtr ctx);
            void GetChannelVolumeLevel(int ch, out float db); void GetChannelVolumeLevelScalar(int ch, out float v);
            void SetMute(int on, IntPtr ctx); void GetMute(out int on);
        }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Fmt; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVar { public short Vt, a, b, c; public IntPtr P, Q; }
        [StructLayout(LayoutKind.Sequential)] struct KsProp { public Guid Set; public int Id, Flags; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVar v);

        class Endpoint { public string Id, Name, Filter; public int State; }

        static IMMDeviceEnumerator shared;
        static IMMDeviceEnumerator Enumerator { get { return shared ?? (shared = (IMMDeviceEnumerator)new MMDeviceEnumerator()); } }

        /// Звуковые устройства Windows, работающие через Bluetooth, включая отключённые.
        static List<Endpoint> BluetoothEndpoints()
        {
            var res = new List<Endpoint>();
            IMMDeviceCollection col;
            Enumerator.EnumAudioEndpoints(2, 0xF, out col);
            int n; col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    IMMDevice ep; col.Item(i, out ep);
                    var e = new Endpoint();
                    ep.GetId(out e.Id);
                    ep.GetState(out e.State);
                    var iid = typeof(IDeviceTopology).GUID;
                    object o; ep.Activate(ref iid, 1, IntPtr.Zero, out o);
                    IConnector con; ((IDeviceTopology)o).GetConnector(0, out con);
                    con.GetDeviceIdConnectedTo(out e.Filter);
                    if (e.Filter == null || e.Filter.IndexOf("bth", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    e.Name = FriendlyName(ep);
                    res.Add(e);
                }
                catch (Exception) { }       // у виртуальных и удалённых устройств нет топологии — они нам не нужны
            }
            return res;
        }

        static readonly Regex addressInPath = new Regex("[0-9a-f]{12}(?=_c)", RegexOptions.IgnoreCase);

        static bool Belongs(Endpoint e, BtDevice dev)
        {
            var m = addressInPath.Match(e.Filter);
            if (m.Success) return string.Equals(m.Value, dev.Address.ToString("X12"), StringComparison.OrdinalIgnoreCase);
            // У профиля гарнитуры адреса в пути нет: Windows называет такие устройства «Наушники (имя …)».
            // Имя сверяем целиком, чтобы «AirPods» не совпали с «AirPods Pro».
            return dev.Name.Length > 0 && Regex.IsMatch(e.Name, @"\(" + Regex.Escape(dev.Name) + @"(\)$| Hands-Free)", RegexOptions.IgnoreCase);
        }

        static IKsControl Control(Endpoint e)
        {
            IMMDevice filter; Enumerator.GetDevice(e.Filter, out filter);
            var iid = typeof(IKsControl).GUID;
            object o; filter.Activate(ref iid, 1, IntPtr.Zero, out o);
            return (IKsControl)o;
        }

        static ulong cachedFor;
        static bool gone;       // устройство удалено: после нового сопряжения список изменится
        static DateTime cachedAt;
        static List<string> cached = new List<string>();

        /// Подключён ли звук. null — Windows не знает звуковых устройств у этих наушников. Вызывается из одного потока.
        public static bool? Active(BtDevice dev)
        {
            if (cachedFor != dev.Address || (DateTime.UtcNow - cachedAt).TotalSeconds > (gone || cached.Count == 0 ? 5 : 60))
            {
                var list = new List<string>();
                foreach (var e in BluetoothEndpoints()) if (Belongs(e, dev)) list.Add(e.Id);
                cached = list; cachedFor = dev.Address; cachedAt = DateTime.UtcNow;
            }
            bool known = false;
            gone = false;
            foreach (string id in cached)
            {
                IMMDevice d = null;
                try
                {
                    int st;
                    Enumerator.GetDevice(id, out d);
                    d.GetState(out st);
                    if (st == 1) return true;
                    if (st == 4) gone = true;
                    if (st != 2) known = true;      // 2 — устройство выключено пользователем, о связи это не говорит
                }
                catch (COMException) { cachedAt = DateTime.MinValue; }      // устройство исчезло — перечитаем список
                finally { if (d != null) Marshal.ReleaseComObject(d); }
            }
            return known ? (bool?)false : null;
        }

        /// Подключены ли к ПК другие Bluetooth-наушники или колонка. Тогда звук у них сами не перехватываем.
        public static bool OtherActive(BtDevice dev)
        {
            foreach (var e in BluetoothEndpoints()) if (e.State == 1 && !Belongs(e, dev)) return true;
            return false;
        }

        /// Просит Windows подключить или отключить звук. Возвращает число принятых запросов, -1 — звуковых устройств нет.
        public static int Request(BtDevice dev, bool connect)
        {
            int sent = 0;
            var done = new HashSet<string>();
            foreach (var e in BluetoothEndpoints())
            {
                if (!Belongs(e, dev) || !done.Add(e.Filter)) continue;
                try
                {
                    var p = new KsProp { Set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), Id = connect ? 0 : 1, Flags = 1 };
                    int ret, hr = Control(e).KsProperty(ref p, Marshal.SizeOf(p), IntPtr.Zero, 0, out ret);
                    if (hr >= 0) sent++; else Log.Write("Звук: " + e.Name + " — запрос отклонён 0x" + hr.ToString("X8"));
                }
                catch (Exception x) { Log.Write("Звук: " + e.Name + " — " + x.Message); }
            }
            return done.Count == 0 ? -1 : sent;
        }

        /// Звуковой выход наушников, null — не подключён. Гарнитура годится, только если стереовыхода нет совсем: в ней почти нет басов.
        static IMMDevice Output(BtDevice dev)
        {
            var e = BluetoothEndpoints().Where(x => x.State != 4 && Belongs(x, dev)).OrderBy(x => addressInPath.IsMatch(x.Filter) ? 0 : 1).ThenBy(x => x.State).FirstOrDefault();
            if (e == null || e.State != 1) return null;
            IMMDevice d; Enumerator.GetDevice(e.Id, out d);
            return d;
        }

        static T Open<T>(IMMDevice d)
        {
            var iid = typeof(T).GUID;
            object o; d.Activate(ref iid, 1, IntPtr.Zero, out o);
            return (T)o;
        }

        /// Громкость наушников в процентах. false — звук не подключён.
        public static bool Volume(BtDevice dev, out int percent, out bool muted)
        {
            percent = 0; muted = false;
            var d = Output(dev);
            if (d == null) return false;
            var v = Open<IAudioEndpointVolume>(d);
            float x; int m;
            v.GetMasterVolumeLevelScalar(out x); v.GetMute(out m);
            percent = (int)Math.Round(x * 100); muted = m != 0;
            return true;
        }

        public static void SetVolume(BtDevice dev, int percent)
        {
            var d = Output(dev);
            if (d != null) Open<IAudioEndpointVolume>(d).SetMasterVolumeLevelScalar(percent / 100f, IntPtr.Zero);
        }

        /// Ровный звук с сильным басом: неплотная насадка теряет прежде всего низкие частоты, а тихие места мешают измерению.
        /// Ноты и обертоны как в pbpctrl: с таким звуком проверка посадки подтверждена на Pixel Buds Pro 2.
        public class Bass
        {
            public const int Rate = 48000;
            static readonly double[] notes = { 82.4, 123.5, 110, 164.8, 146.8, 98, 130.8, 92.5 }, overtones = { 1, 0.16, 0.22, 0.12, 0.1, 0.05 };
            long n;
            double phase, freq = notes[0];

            /// Следующая точка звуковой волны, от -1 до 1.
            public double Next()
            {
                double v = 0, fade = Math.Min(1, (double)n / Rate);         // за первую секунду звук нарастает
                freq += (notes[n++ / (Rate * 3 / 4) % notes.Length] - freq) / (0.005 * Rate);       // ноты сменяются плавно, чтобы не щёлкало
                phase = (phase + freq / Rate) % 1;
                for (int i = 0; i < overtones.Length; i++) v += overtones[i] * Math.Sin(2 * Math.PI * phase * (i + 1));
                return Math.Tanh(v * 1.1) * 0.48 * fade * fade;
            }
        }

        /// Играет Bass прямо в наушниках, какой бы выход ни был выбран в Windows.
        public sealed class Tone : IDisposable
        {
            readonly IAudioClient client;
            readonly IAudioRenderClient render;
            readonly int size;
            readonly ManualResetEvent stop = new ManualResetEvent(false);
            readonly Thread thread;

            public Tone(BtDevice dev) : this(Output(dev)) { }

            Tone(IMMDevice d)
            {
                if (d == null) throw FitException.NoSound();
                client = Open<IAudioClient>(d);
                var f = new WaveFormat { Tag = 1, Channels = 2, Rate = Bass.Rate, Bytes = Bass.Rate * 4, Block = 4, Bits = 16 };
                client.Initialize(0, 0x88000000, 2000000, 0, ref f, IntPtr.Zero);       // общий режим, буфер 0,2 с; в формат устройства Windows переводит сама
                client.GetBufferSize(out size);
                var iid = typeof(IAudioRenderClient).GUID;
                object o; client.GetService(ref iid, out o);
                render = (IAudioRenderClient)o;
                thread = new Thread(Play) { IsBackground = true, Name = "tone", Priority = ThreadPriority.AboveNormal };
                thread.Start();
            }

            void Play()
            {
                try
                {
                    var bass = new Bass();
                    var wave = new short[size * 2];
                    double left = 1;        // при остановке звук затихает за 50 мс, без щелчка
                    for (bool first = true, end = false; left > 0; first = false)
                    {
                        int queued; client.GetCurrentPadding(out queued);
                        int n = size - queued;
                        for (int i = 0; i < n; i++)
                        {
                            if (end) left = Math.Max(0, left - 1 / (0.05 * Bass.Rate));
                            wave[2 * i] = wave[2 * i + 1] = (short)(bass.Next() * left * 32767);
                        }
                        if (n > 0)
                        {
                            IntPtr p; render.GetBuffer(n, out p);
                            Marshal.Copy(wave, 0, p, n * 2);
                            render.ReleaseBuffer(n, 0);
                        }
                        if (first) client.Start();
                        if (end) Thread.Sleep(20); else end = stop.WaitOne(50);
                    }
                    Thread.Sleep(200);      // доигрывает то, что уже в буфере
                    client.Stop();
                }
                catch (Exception e) { Log.Write("Звук для проверки посадки: " + e.Message); }       // обычно пропала связь
                finally { Marshal.ReleaseComObject(render); Marshal.ReleaseComObject(client); }
            }

            public void Dispose() { stop.Set(); thread.Join(1500); }
        }

        /// Описание для --diag. Ничего не подключает.
        public static List<string> Describe()
        {
            var res = new List<string>();
            foreach (var e in BluetoothEndpoints())
            {
                string ks;
                try { Control(e); ks = "управляемо"; } catch (Exception x) { ks = "не управляется: " + x.Message; }
                res.Add(e.Name + " | состояние " + e.State + " | " + ks + " | " + e.Filter);
            }
            return res;
        }

        static string FriendlyName(IMMDevice d)
        {
            IPropertyStore s; d.OpenPropertyStore(0, out s);
            var k = new PropKey { Fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
            PropVar v; s.GetValue(ref k, out v);
            string r = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : "";
            PropVariantClear(ref v);
            return r ?? "";
        }
    }

    /// Слушает рассылки наушников и кейса: насколько они близко и открыта ли крышка.
    public class ProximityScanner
    {
        class Signal
        {
            int last;
            DateTime when = DateTime.MinValue;
            /// Сглаживаем спад, но сразу следуем за более сильным сигналом.
            public void Put(int r, DateTime now) { last = (now - when).TotalSeconds < 4 && r < last ? (last * 3 + r) / 4 : r; when = now; }
            public int? Get(double seconds) { return (DateTime.UtcNow - when).TotalSeconds < seconds ? (int?)last : null; }
        }

        readonly object gate = new object();
        readonly LidWatch lids = new LidWatch();
        Signal buds = new Signal();
        readonly Signal box = new Signal();
        BluetoothLEAdvertisementWatcher w;
        DeviceWatcher search;
        ulong target;
        DateTime openedAt, retryAt;
        volatile bool legacy;
        BluetoothError lastError;

        /// Крышка открылась или закрылась.
        public event Action Lid = delegate { };

        /// Сигнал от этой силы и выше означает «рядом».
        public volatile int Threshold = -62;

        /// Рассылку с адресом наушников уже слышали. После этого чужие наушники не учитываются.
        public bool Exact { get; private set; }

        /// Адрес наушников. Обычно рассылка идёт с временного адреса, и тогда годятся любые наушники Fast Pair.
        public ulong Target { set { if (target != value) { target = value; Exact = false; } } }

        /// Сила сигнала самих наушников в дБм или null, если их не слышно. В закрытом кейсе они молчат.
        public int? Rssi { get { lock (gate) return buds.Get(8); } }
        /// Сила сигнала кейса.
        public int? CaseRssi { get { lock (gate) return box.Get(30); } }
        /// Рядом открыт кейс.
        public bool LidOpen { get { lock (gate) return lids.Open(DateTime.UtcNow); } }
        /// Кейс рядом закрыт.
        public bool LidClosed { get { lock (gate) return lids.Closed(DateTime.UtcNow); } }

        /// true один раз после каждого открытия крышки. Если наушники ещё числятся подключёнными, событие ждёт до десяти секунд.
        public bool TakeOpened()
        {
            lock (gate) { bool r = (DateTime.UtcNow - openedAt).TotalSeconds < 10; openedAt = DateTime.MinValue; return r; }
        }

        /// Связь пропала, когда наушники лежали в кейсе.
        public void CaseShut() { lock (gate) if ((DateTime.UtcNow - openedAt).TotalSeconds >= 10) lids.Shut(DateTime.UtcNow); }

        /// keen — слушать почти непрерывно. Обычно Windows включает приёмник на 18 мс из каждых 118, и короткие рассылки пропадают.
        public void Set(bool on, bool keen = false)
        {
            try
            {
                var now = DateTime.UtcNow;
                if (on && (w == null || w.Status == BluetoothLEAdvertisementWatcherStatus.Aborted || w.Status == BluetoothLEAdvertisementWatcherStatus.Stopped))
                {
                    if (w != null && now < retryAt) return;
                    retryAt = now.AddSeconds(5);
                    lock (gate) lids.Reset(now);
                    // Pixel Buds Pro 2 ведут рассылку только в расширенном формате Bluetooth 5.
                    w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive, AllowExtendedAdvertisements = !legacy };
                    w.SignalStrengthFilter.SamplingInterval = TimeSpan.Zero;
                    w.Received += OnReceived;
                    w.Stopped += OnStopped;
                    w.Start();
                }
                else if (!on && w != null)
                {
                    w.Received -= OnReceived;
                    w.Stopped -= OnStopped;
                    w.Stop();
                    w = null;
                    lock (gate) lids.Reset(now);
                }
            }
            catch (Exception e) { Log.Write("BLE-сканер: " + e.Message); w = null; }
            try { Search(on && keen); }
            catch (Exception e) { Log.Write("BLE-поиск: " + e.Message); search = null; }
        }

        void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
        {
            if (e.Error == BluetoothError.NotSupported) legacy = true;      // старый адаптер: принимаем хотя бы обычные рассылки
            if (e.Error != lastError) Log.Write("BLE-сканер остановился: " + e.Error);
            lastError = e.Error;
        }

        /// Пока идёт поиск устройств самой Windows, приёмник работает почти непрерывно.
        void Search(bool on)
        {
            if (search != null && (!on || search.Status == DeviceWatcherStatus.Aborted || search.Status == DeviceWatcherStatus.Stopped))
            {
                var old = search;
                search = null;
                if (old.Status == DeviceWatcherStatus.Started || old.Status == DeviceWatcherStatus.EnumerationCompleted) old.Stop();
            }
            if (!on || search != null) return;
            search = DeviceInformation.CreateWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false), new string[0], DeviceInformationKind.AssociationEndpoint);
            // Без подписки на все три события Windows не продолжает поиск.
            search.Added += (s, e) => { }; search.Updated += (s, e) => { }; search.Removed += (s, e) => { };
            search.Start();
        }

        static byte[] Bytes(BluetoothLEAdvertisementDataSection d)
        {
            var b = new byte[d.Data.Length];
            if (b.Length > 0) Windows.Storage.Streams.DataReader.FromBuffer(d.Data).ReadBytes(b);
            return b;
        }

        void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            byte[] fast = null;
            bool earbud = false;
            foreach (var d in e.Advertisement.DataSections)
            {
                if (d.DataType == 0x16 && d.Data.Length > 2)
                {
                    var b = Bytes(d);
                    if (b[0] == 0x2C && b[1] == 0xFE) fast = b.Skip(2).ToArray();
                }
                else if (d.DataType == 0x19 && d.Data.Length == 2) { var b = Bytes(d); earbud = b[0] == 0x41 && b[1] == 0x09; }     // вид устройства: вкладыши
            }
            Take(e.BluetoothAddress, e.RawSignalStrengthInDBm, fast, earbud);
        }

        /// fast — данные Google Fast Pair, если они есть в рассылке; earbud — устройство называет себя вкладышами.
        public void Take(ulong address, int rssi, byte[] fast, bool earbud)
        {
            bool mine = target != 0 && address == target, changed = false;
            if (rssi <= -127 || fast == null && !earbud && !mine) return;
            var ad = fast == null ? null : FastPairAd.Parse(fast);
            lock (gate)
            {
                var now = DateTime.UtcNow;
                if (ad != null && ad.LidOpen != null)
                {
                    bool wasOpen = lids.Open(now), wasClosed = lids.Closed(now), fresh = lids.Hear(now, address, ad.LidOpen.Value, rssi >= Threshold);
                    bool open = lids.Open(now), closed = lids.Closed(now);
                    box.Put(rssi, now);
                    if (fresh) openedAt = now; else if (!open) openedAt = DateTime.MinValue;
                    changed = fresh || open != wasOpen || closed != wasClosed;
                    if (fresh || open && !wasOpen || closed && !wasClosed)
                        Log.Write("Кейс " + (fresh ? "открыли" : open ? "по-прежнему открыт" : "закрыт") + ", сигнал " + rssi + " дБм");
                }
                else if (mine || !Exact)
                {
                    if (mine && !Exact) { Exact = true; buds = new Signal(); }
                    buds.Put(rssi, now);
                }
            }
            if (changed) Lid();
        }
    }

    public static class Pairing
    {
        internal static T Wait<T>(IAsyncOperation<T> op, int seconds)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > end) { op.Cancel(); throw new TimeoutException("Windows не ответила вовремя"); }
                Thread.Sleep(20);
            }
            if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
            return op.GetResults();
        }

        /// Ищет Pixel Buds в режиме сопряжения и сопрягает их. Возвращает null при успехе или текст для пользователя.
        public static Func<string> FindAndPair()
        {
            DeviceInformation found = null;
            var ready = new ManualResetEvent(false);
            var seen = new Dictionary<string, DeviceInformation>();
            Action<DeviceInformation> look = d =>
            {
                if ((d.Name ?? "").IndexOf("pixel buds", StringComparison.OrdinalIgnoreCase) < 0) return;
                found = d;
                ready.Set();
            };
            var w = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(false));
            TypedEventHandler<DeviceWatcher, DeviceInformation> added = (s, d) => { lock (seen) { seen[d.Id] = d; look(d); } };
            // Имя устройства нередко приходит позже самого устройства.
            TypedEventHandler<DeviceWatcher, DeviceInformationUpdate> updated = (s, u) =>
            {
                lock (seen) { DeviceInformation d; if (seen.TryGetValue(u.Id, out d)) { d.Update(u); look(d); } }
            };
            TypedEventHandler<DeviceWatcher, DeviceInformationUpdate> removed = (s, u) => { lock (seen) seen.Remove(u.Id); };
            w.Added += added; w.Updated += updated; w.Removed += removed;
            w.Start();
            bool ok = ready.WaitOne(40000);
            w.Added -= added; w.Updated -= updated; w.Removed -= removed;
            if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted) w.Stop();
            Log.Write("Поиск для сопряжения: устройств рядом " + seen.Count + (ok ? ", наушники найдены" : ", наушников нет"));
            if (!ok) return () => L.T("Наушники не найдены. Проверьте, что крышка кейса открыта, а индикатор мигает белым, и попробуйте ещё раз.",
                "No earbuds found. Make sure the case lid is open and the light is pulsing white, then try again.");

            var custom = found.Pairing.Custom;
            TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs> accept = (s, a) => a.Accept();
            custom.PairingRequested += accept;
            var r = Wait(custom.PairAsync(DevicePairingKinds.ConfirmOnly), 45);
            custom.PairingRequested -= accept;
            Log.Write("Сопряжение: " + r.Status);
            if (r.Status == DevicePairingResultStatus.Paired || r.Status == DevicePairingResultStatus.AlreadyPaired) return null;
            return () => L.T("Windows не смогла выполнить сопряжение ({0}). Попробуйте ещё раз.", "Windows couldn’t pair the earbuds ({0}). Try again.", r.Status);
        }
    }
}
