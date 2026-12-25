// Низкоуровневый протокол: protobuf, HDLC-кадры и пакеты pw_rpc.
// Формат описан в проекте qzed/pbpctrl (Apache-2.0 / MIT).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PixelBuds
{
    /// Минимальный кодировщик protobuf.
    public class Pb
    {
        readonly MemoryStream s = new MemoryStream();

        void Raw(ulong v)
        {
            while (v >= 0x80) { s.WriteByte((byte)(v | 0x80)); v >>= 7; }
            s.WriteByte((byte)v);
        }
        public Pb Var(int field, long v) { Raw((ulong)(field << 3)); Raw((ulong)v); return this; }
        public Pb Bool(int field, bool v) { return Var(field, v ? 1 : 0); }
        public Pb Fixed32(int field, uint v) { Raw((ulong)(field << 3 | 5)); s.Write(BitConverter.GetBytes(v), 0, 4); return this; }
        public Pb Float(int field, float v) { Raw((ulong)(field << 3 | 5)); s.Write(BitConverter.GetBytes(v), 0, 4); return this; }
        public Pb Bytes(int field, byte[] v) { Raw((ulong)(field << 3 | 2)); Raw((ulong)v.Length); s.Write(v, 0, v.Length); return this; }
        public Pb Str(int field, string v) { return Bytes(field, Encoding.UTF8.GetBytes(v)); }
        public Pb Msg(int field, Pb v) { return Bytes(field, v.Done()); }
        public byte[] Done() { return s.ToArray(); }
    }

    public class PbField
    {
        public int Num;
        public int Wire;
        public ulong Value;     // varint, fixed32, fixed64
        public byte[] Data;     // length-delimited
        public float AsFloat { get { return BitConverter.ToSingle(BitConverter.GetBytes((uint)Value), 0); } }
        public string AsString { get { return Encoding.UTF8.GetString(Data ?? new byte[0]); } }
    }

    /// Разобранное сообщение protobuf.
    public class PbMsg
    {
        public readonly List<PbField> Fields = new List<PbField>();

        public PbMsg(byte[] d)
        {
            int p = 0;
            while (d != null && p < d.Length)
            {
                ulong key = ReadVar(d, ref p);
                var f = new PbField { Num = (int)(key >> 3), Wire = (int)(key & 7) };
                switch (f.Wire)
                {
                    case 0: f.Value = ReadVar(d, ref p); break;
                    case 1: Need(d, p, 8); f.Value = BitConverter.ToUInt64(d, p); p += 8; break;
                    case 5: Need(d, p, 4); f.Value = BitConverter.ToUInt32(d, p); p += 4; break;
                    case 2:
                        ulong len = ReadVar(d, ref p);
                        if (len > (ulong)(d.Length - p)) throw new InvalidDataException("protobuf: обрезанное поле");
                        f.Data = new byte[(int)len];
                        Array.Copy(d, p, f.Data, 0, (int)len);
                        p += (int)len;
                        break;
                    default: throw new InvalidDataException("protobuf: неизвестный тип поля");
                }
                Fields.Add(f);
            }
        }

        static void Need(byte[] d, int p, int n) { if (d.Length - p < n) throw new InvalidDataException("protobuf: обрезанное поле"); }

        static ulong ReadVar(byte[] d, ref int p)
        {
            ulong r = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                Need(d, p, 1);
                byte b = d[p++];
                r |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return r;
            }
            throw new InvalidDataException("protobuf: слишком длинное число");
        }

        public PbField Get(int num)
        {
            for (int i = Fields.Count - 1; i >= 0; i--) if (Fields[i].Num == num) return Fields[i];
            return null;
        }
        public bool Has(int num) { return Get(num) != null; }
        public long Int(int num) { var f = Get(num); return f == null ? 0 : (long)f.Value; }
        public bool Bool(int num) { return Int(num) != 0; }
        public float Float(int num) { var f = Get(num); return f == null ? 0 : f.AsFloat; }
        public string Str(int num) { var f = Get(num); return f == null ? "" : f.AsString; }
        public PbMsg Msg(int num) { var f = Get(num); return new PbMsg(f == null ? null : f.Data); }
    }

    /// Кадры HDLC: 7E адрес(varint) управление данные CRC32 7E.
    public static class Hdlc
    {
        static readonly uint[] table = MakeTable();

        static uint[] MakeTable()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }

        public static uint Crc(byte[] d, int count)
        {
            uint c = 0xFFFFFFFF;
            for (int i = 0; i < count; i++) c = table[(c ^ d[i]) & 0xFF] ^ (c >> 8);
            return ~c;
        }

        public static byte[] Encode(uint address, byte control, byte[] data)
        {
            var body = new MemoryStream();
            while (address >> 7 != 0) { body.WriteByte((byte)((address & 0x7F) << 1)); address >>= 7; }
            body.WriteByte((byte)((address & 0x7F) << 1 | 1));
            body.WriteByte(control);
            body.Write(data, 0, data.Length);
            var raw = body.ToArray();
            body.Write(BitConverter.GetBytes(Crc(raw, raw.Length)), 0, 4);

            var res = new MemoryStream();
            res.WriteByte(0x7E);
            foreach (byte b in body.ToArray())
            {
                if (b == 0x7E || b == 0x7D) { res.WriteByte(0x7D); res.WriteByte((byte)(b ^ 0x20)); }
                else res.WriteByte(b);
            }
            res.WriteByte(0x7E);
            return res.ToArray();
        }
    }

    public class HdlcDecoder
    {
        readonly List<byte> buf = new List<byte>();
        bool esc;

        /// Возвращает содержимое кадра, когда он принят целиком, иначе null. Битые кадры отбрасываются.
        public byte[] Push(byte b, out uint address)
        {
            address = 0;
            if (b == 0x7E)
            {
                var d = buf.ToArray();
                buf.Clear();
                esc = false;
                if (d.Length < 6) return null;
                if (Hdlc.Crc(d, d.Length - 4) != BitConverter.ToUInt32(d, d.Length - 4)) return null;
                int p = 0;
                while (p < 5)
                {
                    address |= (uint)(d[p] >> 1) << (7 * p);
                    if ((d[p++] & 1) != 0) break;
                }
                if (d.Length - 4 - p < 1 || d[p] != 0x03) return null;
                p++;
                var data = new byte[d.Length - 4 - p];
                Array.Copy(d, p, data, 0, data.Length);
                return data;
            }
            if (b == 0x7D) { esc = true; return null; }
            if (esc) { b ^= 0x20; esc = false; }
            if (buf.Count > 65536) buf.Clear();
            buf.Add(b);
            return null;
        }
    }

    public class RpcPacket
    {
        public const int Request = 0, Response = 1, ClientError = 4, ServerError = 5, ServerStream = 7;

        public int Type;
        public uint Channel, Service, Method, Status, Call;
        public byte[] Payload = new byte[0];

        public static uint Hash(string s)
        {
            unchecked
            {
                uint h = (uint)s.Length, k = 65599;
                foreach (char c in s) { h += k * c; k *= 65599; }
                return h;
            }
        }

        // Стороны: 2 кейс, 3 левый, 5 датчики левого, 4 правый, 6 датчики правого; 10 и 13 — мы (Maestro A и B).
        public static uint AddressFor(uint channel)
        {
            uint[] targets = { 2, 3, 5, 4, 6 };
            if (channel < 18 || channel > 27) throw new ArgumentException("неизвестный канал " + channel);
            uint src = channel < 23 ? 10u : 13u;
            return src << 6 | targets[(channel - 18) % 5] << 10;
        }

        public byte[] Encode()
        {
            var pb = new Pb();
            if (Type != 0) pb.Var(1, Type);
            pb.Var(2, Channel).Fixed32(3, Service).Fixed32(4, Method);
            if (Payload.Length > 0) pb.Bytes(5, Payload);
            if (Status != 0) pb.Var(6, Status);
            if (Call != 0) pb.Var(7, Call);
            return Hdlc.Encode(AddressFor(Channel), 0x03, pb.Done());
        }

        public static RpcPacket Decode(byte[] d)
        {
            var m = new PbMsg(d);
            var pay = m.Get(5);
            return new RpcPacket
            {
                Type = (int)m.Int(1), Channel = (uint)m.Int(2), Service = (uint)m.Int(3), Method = (uint)m.Int(4),
                Payload = pay == null ? new byte[0] : pay.Data, Status = (uint)m.Int(6), Call = (uint)m.Int(7)
            };
        }
    }

    public class RpcException : Exception
    {
        public readonly uint Status;
        public RpcException(uint status) : base("код ответа " + status) { Status = status; }
    }
}
