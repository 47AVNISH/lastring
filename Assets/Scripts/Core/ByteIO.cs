using System;
using System.Text;

namespace LastRing.Core
{
    /// <summary>Little-endian binary writer. Pure .NET (no UnityEngine) so the
    /// protocol can be unit-tested outside the editor.</summary>
    public sealed class ByteWriter
    {
        private byte[] _buf;
        private int _len;

        public ByteWriter(int capacity = 256) { _buf = new byte[capacity]; }
        public int Length => _len;

        private void Ensure(int extra)
        {
            if (_len + extra <= _buf.Length) return;
            int cap = _buf.Length;
            while (cap < _len + extra) cap *= 2;
            Array.Resize(ref _buf, cap);
        }

        public ByteWriter U8(byte v) { Ensure(1); _buf[_len++] = v; return this; }
        public ByteWriter U16(ushort v) { Ensure(2); _buf[_len++] = (byte)v; _buf[_len++] = (byte)(v >> 8); return this; }
        public ByteWriter I32(int v) { Ensure(4); _buf[_len++] = (byte)v; _buf[_len++] = (byte)(v >> 8); _buf[_len++] = (byte)(v >> 16); _buf[_len++] = (byte)(v >> 24); return this; }
        public ByteWriter U32(uint v) { return I32(unchecked((int)v)); }

        public ByteWriter F32(float v)
        {
            var b = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            Ensure(4);
            Array.Copy(b, 0, _buf, _len, 4);
            _len += 4;
            return this;
        }

        public ByteWriter Str(string s)
        {
            s = s ?? "";
            var bytes = Encoding.UTF8.GetBytes(s);
            if (bytes.Length > 65535) throw new ArgumentException("string too long");
            U16((ushort)bytes.Length);
            Ensure(bytes.Length);
            Array.Copy(bytes, 0, _buf, _len, bytes.Length);
            _len += bytes.Length;
            return this;
        }

        public ByteWriter Raw(byte[] data, int offset, int count)
        {
            Ensure(count);
            Array.Copy(data, offset, _buf, _len, count);
            _len += count;
            return this;
        }

        public byte[] ToArray()
        {
            var result = new byte[_len];
            Array.Copy(_buf, result, _len);
            return result;
        }

        public void Reset() { _len = 0; }
    }

    /// <summary>Little-endian binary reader (see ByteWriter).</summary>
    public sealed class ByteReader
    {
        private readonly byte[] _buf;
        private int _pos;

        public ByteReader(byte[] buf) { _buf = buf; }
        public int Remaining => _buf.Length - _pos;

        public byte U8() { Check(1); return _buf[_pos++]; }
        public ushort U16() { Check(2); ushort v = (ushort)(_buf[_pos] | (_buf[_pos + 1] << 8)); _pos += 2; return v; }
        public int I32() { Check(4); int v = _buf[_pos] | (_buf[_pos + 1] << 8) | (_buf[_pos + 2] << 16) | (_buf[_pos + 3] << 24); _pos += 4; return v; }
        public uint U32() { return unchecked((uint)I32()); }

        public float F32()
        {
            Check(4);
            if (BitConverter.IsLittleEndian)
            {
                float v = BitConverter.ToSingle(_buf, _pos);
                _pos += 4;
                return v;
            }
            var tmp = new byte[4];
            Array.Copy(_buf, _pos, tmp, 0, 4);
            Array.Reverse(tmp);
            _pos += 4;
            return BitConverter.ToSingle(tmp, 0);
        }

        public string Str()
        {
            int len = U16();
            Check(len);
            var s = Encoding.UTF8.GetString(_buf, _pos, len);
            _pos += len;
            return s;
        }

        public byte[] Raw(int count) { Check(count); var a = new byte[count]; Array.Copy(_buf, _pos, a, 0, count); _pos += count; return a; }

        private void Check(int n)
        {
            if (_pos + n > _buf.Length) throw new FormatException($"protocol: need {n} bytes at {_pos}/{_buf.Length}");
        }
    }
}
