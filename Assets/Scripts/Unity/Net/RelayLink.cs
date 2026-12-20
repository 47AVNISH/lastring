using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace LastRing.Unity.Net
{
    /// <summary>Wire helpers shared with relay/Program.cs (keep in sync).</summary>
    public static class RelayProtocol
    {
        public const int DefaultPort = 47779;
        public const byte FrameOpen = 1, FrameClose = 2, FrameData = 3, FrameKick = 4;

        public static string ReadLine(Stream s, int max)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < max; i++)
            {
                int b = s.ReadByte();
                if (b < 0) break;
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
            }
            return sb.ToString();
        }

        public static void WriteLine(Stream s, string line)
        {
            var b = Encoding.UTF8.GetBytes(line + "\n");
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        public static void WriteInt(Stream s, int v) =>
            s.Write(BitConverter.GetBytes(v), 0, 4);

        public static int ReadInt(Stream s)
        {
            var b = new byte[4];
            int got = 0;
            while (got < 4)
            {
                int n = s.Read(b, got, 4 - got);
                if (n <= 0) throw new EndOfStreamException();
                got += n;
            }
            return BitConverter.ToInt32(b, 0);
        }

        public static byte[] ReadExact(Stream s, int len)
        {
            var b = new byte[len];
            int got = 0;
            while (got < len)
            {
                int n = s.Read(b, got, len - got);
                if (n <= 0) return null;
                got += n;
            }
            return b;
        }
    }

    /// <summary>
    /// Host-side relay link: one outbound TCP connection to the relay server,
    /// multiplexed into one virtual <see cref="TcpConn"/> per joining client.
    /// The relay never runs game logic; the host stays authoritative.
    /// </summary>
    public sealed class RelayHostLink
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private readonly ConcurrentDictionary<int, TcpConn> _conns =
            new ConcurrentDictionary<int, TcpConn>();
        private volatile bool _running;

        /// <summary>Called on the relay read thread when a joiner appears.</summary>
        public Action<TcpConn> OnOpen;
        /// <summary>Called on the relay read thread when the link dies.</summary>
        public Action OnClosed;

        public RelayHostLink(string host, int port, string code)
        {
            _tcp = new TcpClient { NoDelay = true };
            var ar = _tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
                throw new TimeoutException("relay connect timeout");
            _tcp.EndConnect(ar);
            _stream = _tcp.GetStream();
            _stream.ReadTimeout = 5000;
            _stream.WriteTimeout = 5000;
            RelayProtocol.WriteLine(_stream, "LR1 HOST " + code.ToUpperInvariant() + " host");
            string resp = RelayProtocol.ReadLine(_stream, 200);
            _stream.ReadTimeout = Timeout.Infinite;
            _stream.WriteTimeout = Timeout.Infinite;
            if (resp != "OK")
            {
                try { _tcp.Close(); } catch { }
                throw new Exception(string.IsNullOrEmpty(resp) ? "relay closed" : resp);
            }
        }

        public void Start()
        {
            _running = true;
            new Thread(ReadLoop) { IsBackground = true, Name = "relay-host-read" }.Start();
        }

        private void ReadLoop()
        {
            try
            {
                while (_running)
                {
                    int type = _stream.ReadByte();
                    if (type < 0) break;
                    if (type == RelayProtocol.FrameOpen)
                    {
                        int ch = RelayProtocol.ReadInt(_stream);
                        int channel = ch;
                        var conn = new TcpConn(
                            data => SendData(channel, data),
                            () => SendKick(channel));
                        _conns[ch] = conn;
                        OnOpen?.Invoke(conn);
                    }
                    else if (type == RelayProtocol.FrameClose)
                    {
                        int ch = RelayProtocol.ReadInt(_stream);
                        if (_conns.TryRemove(ch, out var conn)) conn.RemoteClosed();
                    }
                    else if (type == RelayProtocol.FrameData)
                    {
                        int ch = RelayProtocol.ReadInt(_stream);
                        int len = RelayProtocol.ReadInt(_stream);
                        if (len < 0 || len > 512 * 1024) break;
                        var data = RelayProtocol.ReadExact(_stream, len);
                        if (data == null) break;
                        if (_conns.TryGetValue(ch, out var conn)) conn.Ingest(data, data.Length);
                    }
                    else break;
                }
            }
            catch { /* link dropped */ }
            _running = false;
            foreach (var kv in _conns)
                if (_conns.TryRemove(kv.Key, out var c)) c.RemoteClosed();
            OnClosed?.Invoke();
        }

        private void SendData(int channel, byte[] data)
        {
            lock (_writeLock)
            {
                if (!_running) return;
                try
                {
                    _stream.WriteByte(RelayProtocol.FrameData);
                    RelayProtocol.WriteInt(_stream, channel);
                    RelayProtocol.WriteInt(_stream, data.Length);
                    _stream.Write(data, 0, data.Length);
                }
                catch { _running = false; }
            }
        }

        private void SendKick(int channel)
        {
            lock (_writeLock)
            {
                if (!_running) return;
                try
                {
                    _stream.WriteByte(RelayProtocol.FrameKick);
                    RelayProtocol.WriteInt(_stream, channel);
                }
                catch { _running = false; }
            }
        }

        public void Close()
        {
            _running = false;
            foreach (var kv in _conns)
                if (_conns.TryRemove(kv.Key, out var c)) c.RemoteClosed();
            try { _tcp.Close(); } catch { }
        }
    }
}
