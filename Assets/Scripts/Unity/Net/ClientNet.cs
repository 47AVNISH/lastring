using System;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading;
using LastRing.Core;
using UnityEngine;

namespace LastRing.Unity.Net
{
    /// <summary>Client-side TCP: connects to the host, pumps messages on the
    /// main thread, sends at a controlled rate.</summary>
    public sealed class ClientNet
    {
        public TcpConn Conn;
        public bool Connected;
        public bool DisconnectRequested;
        public float LastRecvTime;
        public float LastSendTime;
        /// <summary>Set once the Hello has gone out on this connection, so a
        /// reconnect (new ClientNet) starts its handshake again.</summary>
        public bool HelloSent;
        /// <summary>Time.time when the TCP connect was *started* - the
        /// receive-timeout grace period must count from here, not from
        /// LastRecvTime == 0, or the first frame after connecting looks like
        /// a five-second silence and the client hangs up on its own host.</summary>
        public float ConnectStartedAt;

        private volatile bool _connecting;

        public void Connect(string address, int port, Action<string> onFail)
        {
            _connecting = true;
            ConnectStartedAt = Time.time;
            var thread = new Thread(() =>
            {
                try
                {
                    var tcp = new TcpClient();
                    tcp.NoDelay = true;
                    var ar = tcp.BeginConnect(address, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
                        throw new TimeoutException("connect timeout");
                    tcp.EndConnect(ar);
                    Conn = new TcpConn(tcp);
                    Connected = true;
                    _connecting = false;
                }
                catch (Exception e)
                {
                    _connecting = false;
                    onFail?.Invoke(e.Message);
                }
            }) { IsBackground = true, Name = "tcp-connect" };
            thread.Start();
        }

        /// <summary>Online mode: connect to the relay server and join the
        /// room with <paramref name="code"/>. After the OK line the relay
        /// becomes a raw byte pipe to the host, so the rest of the client is
        /// identical to a direct LAN connection.</summary>
        public void ConnectRelay(string host, int port, string code, Action<string> onFail)
        {
            _connecting = true;
            ConnectStartedAt = Time.time;
            var thread = new Thread(() =>
            {
                try
                {
                    var tcp = new TcpClient { NoDelay = true };
                    var ar = tcp.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
                        throw new TimeoutException("relay connect timeout");
                    tcp.EndConnect(ar);
                    var stream = tcp.GetStream();
                    stream.ReadTimeout = 5000;
                    stream.WriteTimeout = 5000;
                    RelayProtocol.WriteLine(stream, "LR1 JOIN " + code.ToUpperInvariant());
                    string resp = RelayProtocol.ReadLine(stream, 200);
                    stream.ReadTimeout = Timeout.Infinite;
                    stream.WriteTimeout = Timeout.Infinite;
                    if (resp != "OK")
                    {
                        try { tcp.Close(); } catch { }
                        throw new Exception(string.IsNullOrEmpty(resp) ? "relay closed" : resp);
                    }
                    Conn = new TcpConn(tcp);
                    Connected = true;
                    _connecting = false;
                }
                catch (Exception e)
                {
                    _connecting = false;
                    onFail?.Invoke(e.Message);
                }
            }) { IsBackground = true, Name = "relay-connect" };
            thread.Start();
        }

        public bool Connecting => _connecting;

        /// <summary>Drain the inbox on the main thread.</summary>
        public void Pump(float now, Action<Msg, byte[]> onMsg, Action onDisconnect)
        {
            if (Conn == null) return;
            while (Conn.Inbox.TryDequeue(out var msg))
            {
                if (msg.payload == null)
                {
                    Connected = false;
                    onDisconnect?.Invoke();
                    return;
                }
                LastRecvTime = now;
                try { onMsg(msg.type, msg.payload); }
                catch (Exception e) { Debug.LogWarning("[client] msg error: " + e); }
            }
            if (!Conn.Alive && Connected)
            {
                Connected = false;
                onDisconnect?.Invoke();
            }
        }

        public void Send(byte[] data)
        {
            if (Conn == null || !Conn.Alive) return;
            Conn.Send(data);
        }

        public void Close()
        {
            Connected = false;
            if (Conn != null)
            {
                try { Send(Proto.Leave()); } catch { /* ignore */ }
                Conn.Close();
                Conn = null;
            }
        }
    }
}
