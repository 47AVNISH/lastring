using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using LastRing.Core;

namespace LastRing.Unity.Net
{
    /// <summary>Room discovery over LAN broadcast. Hosts shout a beacon every
    /// second on UDP 47778; clients listen and build a room list.</summary>
    public static class Discovery
    {
        public sealed class Room
        {
            public string Address;
            public string HostName;
            public int Players;
            public int MaxPlayers;
            public float LastSeen;
        }

        private const string Magic = "LRB1";

        private static UdpClient _rx;
        private static UdpClient _tx;
        private static Thread _rxThread;
        private static Thread _beaconThread;
        private static volatile bool _running;
        private static volatile bool _beaconing;

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, Room> _rooms = new Dictionary<string, Room>();

        private static string _hostName = "Host";
        private static Func<int> _playerCount;

        public static void StartListening()
        {
            if (_rx != null) return;
            try
            {
                _rx = new UdpClient();
                _rx.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _rx.Client.Bind(new IPEndPoint(IPAddress.Any, Rules.UdpDiscoveryPort));
                _rx.EnableBroadcast = true;
                _running = true;
                _rxThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "discovery-rx" };
                _rxThread.Start();
            }
            catch (Exception e)
            {
                Console.WriteLine("[discovery] listen failed: " + e.Message);
                _rx = null;
            }
        }

        public static void StopListening()
        {
            _running = false;
            try { _rx?.Close(); } catch { /* ignore */ }
            _rx = null;
            lock (_lock) _rooms.Clear();
        }

        public static void StartBeacon(string hostName, Func<int> playerCount)
        {
            _hostName = hostName;
            _playerCount = playerCount;
            if (_beaconing) return;
            _beaconing = true;
            _beaconThread = new Thread(BeaconLoop) { IsBackground = true, Name = "discovery-tx" };
            _beaconThread.Start();
        }

        public static void StopBeacon()
        {
            _beaconing = false;
            try { _tx?.Close(); } catch { /* ignore */ }
            _tx = null;
        }

        private static void BeaconLoop()
        {
            try
            {
                _tx = new UdpClient { EnableBroadcast = true };
                var ep = new IPEndPoint(IPAddress.Broadcast, Rules.UdpDiscoveryPort);
                while (_beaconing)
                {
                    try
                    {
                        int players = _playerCount?.Invoke() ?? 0;
                        var w = new ByteWriter();
                        w.Str(Magic);
                        w.I32(Rules.ProtocolVersion);
                        w.I32(Rules.TcpPort);
                        w.I32(players);
                        w.I32(Rules.MaxPlayers);
                        w.Str(Rules.GameName);
                        w.Str(_hostName);
                        var bytes = w.ToArray();
                        _tx.Send(bytes, bytes.Length, ep);
                    }
                    catch { /* transient */ }
                    Thread.Sleep(1000);
                }
            }
            catch { /* socket closed */ }
        }

        private static void ReceiveLoop()
        {
            var ep = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _rx.Receive(ref ep);
                    var r = new ByteReader(data);
                    string magic = r.Str();
                    if (magic != Magic) continue;
                    int ver = r.I32();
                    int port = r.I32();
                    int players = r.I32();
                    int max = r.I32();
                    r.Str(); // game name
                    string host = r.Str();
                    if (ver != Rules.ProtocolVersion) continue;

                    string addr = ep.Address.ToString();
                    lock (_lock)
                    {
                        if (!_rooms.TryGetValue(addr, out var room))
                        {
                            room = new Room { Address = addr };
                            _rooms[addr] = room;
                        }
                        room.HostName = host;
                        room.Players = players;
                        room.MaxPlayers = max;
                        room.LastSeen = Now();
                    }
                }
                catch (SocketException) { if (_running) continue; else break; }
                catch (ObjectDisposedException) { break; }
                catch { /* bad packet — keep listening */ }
            }
        }

        private static readonly DateTime _epoch = DateTime.UtcNow;

        private static float Now() => (float)(DateTime.UtcNow - _epoch).TotalSeconds;

        /// <summary>Fresh rooms (heard from within the last 4 seconds).</summary>
        public static List<Room> RecentRooms()
        {
            var result = new List<Room>();
            float now = Now();
            lock (_lock)
            {
                var stale = new List<string>();
                foreach (var kv in _rooms)
                {
                    if (now - kv.Value.LastSeen > 4f) stale.Add(kv.Key);
                    else result.Add(kv.Value);
                }
                foreach (var k in stale) _rooms.Remove(k);
            }
            return result;
        }

        /// <summary>This machine's LAN IPv4 (for the "join by IP" hint).</summary>
        public static string LocalIPv4()
        {
            try
            {
                foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                        return ip.ToString();
            }
            catch { /* ignore */ }
            return "?";
        }
    }
}
