using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LastRing.Relay;

/// <summary>
/// Minimal TCP byte relay for LastRing online play. The game is still
/// host-authoritative: one player hosts, the relay only forwards bytes
/// between that host and the joining clients so nobody has to open a port.
///
/// Protocol (keep in sync with Assets/Scripts/Unity/Net/RelayLink.cs):
///   handshake line:  "LR1 HOST <CODE> <NAME>\n"   or   "LR1 JOIN <CODE>\n"
///   reply line:      "OK\n" or "ERR <reason>\n"
///   host <-> relay frames (little-endian):
///     1 OPEN   [u8 1][i32 channel]
///     2 CLOSE  [u8 2][i32 channel]
///     3 DATA   [u8 3][i32 channel][i32 len][bytes...]
///     4 KICK   [u8 4][i32 channel]          (host -> relay only)
///   joiner <-> relay: raw game bytes after the OK line. The relay wraps
///   joiner bytes into DATA frames for the host and unwraps DATA for the joiner.
/// </summary>
internal static class Program
{
    private const byte FrameOpen = 1, FrameClose = 2, FrameData = 3, FrameKick = 4;
    private const int MaxFrame = 512 * 1024;
    private const int MaxJoiners = 8;

    private sealed class Room
    {
        public string Code;
        public TcpClient Host;
        public NetworkStream HostStream;
        public readonly object HostWrite = new();
        public readonly object JoinersLock = new();
        public readonly Dictionary<int, TcpClient> Joiners = new();
        public int NextChannel = 1;
        public volatile bool Alive = true;
    }

    private static readonly Dictionary<string, Room> Rooms = new(StringComparer.Ordinal);
    private static readonly object RoomsLock = new();

    private static int Main(string[] args)
    {
        int port = 47779;
        if (args.Length > 0 && int.TryParse(args[0], out int p)) port = p;
        else if (int.TryParse(Environment.GetEnvironmentVariable("LASTRING_RELAY_PORT"), out p)) port = p;

        // Optional second arg "local" binds loopback only (no firewall prompt,
        // for same-machine tests). Normal use binds all interfaces.
        bool localOnly = args.Length > 1 && args[1] == "local";
        IPAddress bind = localOnly ? IPAddress.Loopback : IPAddress.Any;
        var listener = new TcpListener(bind, port);
        listener.Start();
        Console.WriteLine($"[relay] LastRing relay listening on {bind}:{port}");
        while (true)
        {
            TcpClient c;
            try { c = listener.AcceptTcpClient(); }
            catch (Exception e) { Console.WriteLine("[relay] accept: " + e.Message); continue; }
            c.NoDelay = true;
            new Thread(() => { try { Handle(c); } catch (Exception e) { Console.WriteLine("[relay] conn: " + e.Message); } })
                { IsBackground = true, Name = "relay-conn" }.Start();
        }
    }

    private static void Handle(TcpClient client)
    {
        var stream = client.GetStream();
        string line;
        try { line = ReadLine(stream, 200); } catch { try { client.Close(); } catch { } return; }
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[0] != "LR1")
        {
            try { SendLine(stream, "ERR bad handshake"); } catch { }
            client.Close();
            return;
        }
        if (parts[1] == "HOST") HandleHost(client, stream, parts[2].ToUpperInvariant());
        else if (parts[1] == "JOIN") HandleJoin(client, stream, parts[2].ToUpperInvariant());
        else { try { SendLine(stream, "ERR bad role"); } catch { } client.Close(); }
    }

    private static void HandleHost(TcpClient client, NetworkStream stream, string code)
    {
        if (code.Length < 3 || code.Length > 8)
        {
            try { SendLine(stream, "ERR bad code"); } catch { }
            client.Close();
            return;
        }
        var room = new Room { Code = code, Host = client, HostStream = stream };
        lock (RoomsLock)
        {
            if (Rooms.ContainsKey(code))
            {
                try { SendLine(stream, "ERR code in use"); } catch { }
                client.Close();
                return;
            }
            Rooms[code] = room;
        }
        SendLine(stream, "OK");
        Console.WriteLine($"[relay] room {code} opened by {client.Client.RemoteEndPoint}");
        var buf4 = new byte[4];
        try
        {
            while (room.Alive)
            {
                int type = stream.ReadByte();
                if (type < 0) break;
                if (type == FrameData)
                {
                    int ch = ReadInt(stream, buf4);
                    int len = ReadInt(stream, buf4);
                    if (len < 0 || len > MaxFrame) break;
                    var data = ReadExact(stream, len);
                    if (data == null) break;
                    TcpClient joiner = null;
                    lock (room.JoinersLock) room.Joiners.TryGetValue(ch, out joiner);
                    if (joiner != null)
                    {
                        try { joiner.GetStream().Write(data, 0, data.Length); }
                        catch { DropJoiner(room, ch, joiner, notifyHost: false); }
                    }
                }
                else if (type == FrameKick)
                {
                    int ch = ReadInt(stream, buf4);
                    TcpClient joiner = null;
                    lock (room.JoinersLock)
                    {
                        if (room.Joiners.TryGetValue(ch, out joiner)) room.Joiners.Remove(ch);
                    }
                    if (joiner != null) { try { joiner.Close(); } catch { } }
                }
                else break;
            }
        }
        catch { }
        room.Alive = false;
        lock (RoomsLock) { if (Rooms.TryGetValue(code, out var r) && r == room) Rooms.Remove(code); }
        List<TcpClient> js;
        lock (room.JoinersLock)
        {
            js = new List<TcpClient>(room.Joiners.Values);
            room.Joiners.Clear();
        }
        foreach (var j in js) { try { j.Close(); } catch { } }
        try { client.Close(); } catch { }
        Console.WriteLine($"[relay] room {code} closed");
    }

    private static void HandleJoin(TcpClient client, NetworkStream stream, string code)
    {
        Room room;
        lock (RoomsLock) Rooms.TryGetValue(code, out room);
        if (room == null || !room.Alive)
        {
            try { SendLine(stream, "ERR no such room"); } catch { }
            client.Close();
            return;
        }
        int ch;
        lock (room.JoinersLock)
        {
            if (room.Joiners.Count >= MaxJoiners)
            {
                try { SendLine(stream, "ERR room full"); } catch { }
                client.Close();
                return;
            }
            ch = room.NextChannel++;
            room.Joiners[ch] = client;
        }
        lock (room.HostWrite)
        {
            try
            {
                room.HostStream.WriteByte(FrameOpen);
                WriteInt(room.HostStream, ch);
                room.HostStream.Flush();
            }
            catch
            {
                DropJoiner(room, ch, client, notifyHost: false);
                try { SendLine(stream, "ERR host gone"); } catch { }
                client.Close();
                return;
            }
        }
        SendLine(stream, "OK");
        Console.WriteLine($"[relay] room {code} + joiner ch{ch} from {client.Client.RemoteEndPoint}");
        var buf = new byte[8192];
        try
        {
            while (room.Alive)
            {
                int n = stream.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                lock (room.HostWrite)
                {
                    room.HostStream.WriteByte(FrameData);
                    WriteInt(room.HostStream, ch);
                    WriteInt(room.HostStream, n);
                    room.HostStream.Write(buf, 0, n);
                }
            }
        }
        catch { }
        DropJoiner(room, ch, client, notifyHost: true);
    }

    private static void DropJoiner(Room room, int ch, TcpClient joiner, bool notifyHost)
    {
        lock (room.JoinersLock)
        {
            if (room.Joiners.TryGetValue(ch, out var j) && j == joiner) room.Joiners.Remove(ch);
        }
        try { joiner.Close(); } catch { }
        if (!notifyHost) return;
        try
        {
            lock (room.HostWrite)
            {
                room.HostStream.WriteByte(FrameClose);
                WriteInt(room.HostStream, ch);
            }
        }
        catch { }
    }

    private static string ReadLine(NetworkStream s, int max)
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

    private static void SendLine(NetworkStream s, string line)
    {
        var b = Encoding.UTF8.GetBytes(line + "\n");
        s.Write(b, 0, b.Length);
        s.Flush();
    }

    private static int ReadInt(NetworkStream s, byte[] buf4)
    {
        int got = 0;
        while (got < 4)
        {
            int n = s.Read(buf4, got, 4 - got);
            if (n <= 0) throw new EndOfStreamException();
            got += n;
        }
        return BitConverter.ToInt32(buf4, 0);
    }

    private static void WriteInt(NetworkStream s, int v) =>
        s.Write(BitConverter.GetBytes(v), 0, 4);

    private static byte[] ReadExact(NetworkStream s, int len)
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
