using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using LastRing.Core;
using UnityEngine;

namespace LastRing.Unity.Net
{
    /// <summary>TCP connection wrapper: thread-safe framed sends, background
    /// receive thread that reassembles messages into an inbox queue.</summary>
    public sealed class TcpConn
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly Action<byte[]> _relaySend;   // non-null on a relay channel
        private readonly Action _relayClose;
        private readonly object _writeLock = new object();
        public volatile bool Alive = true;

        public readonly ConcurrentQueue<(Msg type, byte[] payload)> Inbox =
            new ConcurrentQueue<(Msg, byte[])>();

        public readonly Proto.Reassembler Reassembler = new Proto.Reassembler();

        public TcpConn(TcpClient client)
        {
            _client = client;
            _client.NoDelay = true;
            _stream = client.GetStream();
            var t = new Thread(ReadLoop) { IsBackground = true, Name = "tcp-read" };
            t.Start();
        }

        /// <summary>Virtual connection over the host's relay link: bytes
        /// arrive via <see cref="Ingest"/> from the relay read thread and
        /// sends are wrapped into relay DATA frames for this channel.</summary>
        public TcpConn(Action<byte[]> relaySend, Action relayClose)
        {
            _relaySend = relaySend;
            _relayClose = relayClose;
        }

        /// <summary>Feed bytes demultiplexed from the relay (read thread).</summary>
        public void Ingest(byte[] buf, int n) =>
            Reassembler.Feed(buf, 0, n, (type, payload) => Inbox.Enqueue((type, payload)));

        /// <summary>The relay reported this channel or the room gone.</summary>
        public void RemoteClosed()
        {
            if (!Alive) return;
            Alive = false;
            Inbox.Enqueue((Msg.Error, null));
        }

        private void ReadLoop()
        {
            var buf = new byte[8192];
            try
            {
                while (Alive)
                {
                    int n = _stream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    Reassembler.Feed(buf, 0, n, (type, payload) => Inbox.Enqueue((type, payload)));
                }
            }
            catch { /* connection dropped */ }
            Alive = false;
            Inbox.Enqueue((Msg.Error, null)); // sentinel: disconnected
        }

        public void Send(byte[] data)
        {
            if (!Alive) return;
            try
            {
                lock (_writeLock)
                {
                    if (_relaySend != null) _relaySend(data);
                    else _stream.Write(data, 0, data.Length);
                }
            }
            catch { Alive = false; }
        }

        public void Close()
        {
            Alive = false;
            try
            {
                if (_relayClose != null) _relayClose();
                else _client.Close();
            }
            catch { /* ignore */ }
        }
    }

    /// <summary>Host-side server: accepts clients, owns the authoritative
    /// MatchSim, broadcasts snapshots and events. All simulation calls happen
    /// on the main thread — GameManager calls <see cref="Pump"/> and
    /// <see cref="Tick"/> once per frame.</summary>
    public sealed class HostServer
    {
        public readonly MatchSim Sim;
        private TcpListener _listener;
        private RelayHostLink _relay;
        private volatile bool _running;

        private sealed class Client
        {
            public TcpConn Conn;
            public PlayerState Ps;      // null until Hello arrives
            public int Id;              // 0 until greeted
            public float LastRecv;
        }

        // Keyed by connection so ungreeted sockets are manageable too.
        private readonly Dictionary<TcpConn, Client> _clients = new Dictionary<TcpConn, Client>();
        private int _nextId = 1;

        private float _snapAcc;
        private float _zoneAcc;

        /// <summary>Wall-clock seconds, advanced by Tick — used for timeouts.</summary>
        public float TimeNow;

        /// <summary>Set by GameManager so the host's own actions can be applied.</summary>
        public PlayerState Local;

        /// <summary>GameManager hooks — the host never receives its own
        /// PlayerJoined/PlayerLeft messages, so it creates/removes remote
        /// visuals through these instead.</summary>
        public Action<int, string, Team> OnPlayerJoined;
        public Action<int> OnPlayerLeft;

        public HostServer(MatchSim sim) => Sim = sim;

        public int PlayerCount
        {
            get
            {
                int n = 0;
                foreach (var c in _clients.Values) if (c.Ps != null) n++;
                return n + (Local != null ? 1 : 0);
            }
        }

        public void Start()
        {
            _listener = new TcpListener(IPAddress.Any, Rules.TcpPort);
            _listener.Start();
            _running = true;
            var t = new Thread(AcceptLoop) { IsBackground = true, Name = "tcp-accept" };
            t.Start();
        }

        /// <summary>Online mode: register this host on the relay server and
        /// accept joining clients as multiplexed channels instead of opening
        /// a local listener. Returns false + an error message when the relay
        /// cannot be reached or the room code is already in use.</summary>
        public bool StartRelay(string host, int port, string code, out string error)
        {
            error = null;
            try
            {
                var link = new RelayHostLink(host, port, code);
                link.OnOpen = conn => _mainQueue.Enqueue(() =>
                {
                    _clients[conn] = new Client { Conn = conn, LastRecv = TimeNow };
                    Debug.Log("[host] relay channel opened");
                });
                _relay = link;
                _running = true;
                link.Start();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[host] relay start failed: " + e);
                var st = (e.StackTrace ?? "").Split('\n');
                error = e.GetType().Name + ": " + e.Message
                    + (st.Length > 0 ? " @" + st[0].Trim() : "");
                try { _relay?.Close(); } catch { }
                _relay = null;
                return false;
            }
        }

        /// <summary>Add the hosting player to the roster and take ownership of
        /// its authoritative state. Must run before clients connect.</summary>
        public PlayerState AddLocalPlayer(string name)
        {
            int id = _nextId++;
            var ps = new PlayerState
            {
                Id = id,
                Name = name,
                Team = TeamBalancer.Pick(0, 0),
            };
            Sim.Players.Add(ps);
            Local = ps;
            return ps;
        }

        /// <summary>Solo practice only: add a host-driven bot to a side. Bots
        /// are ordinary <see cref="PlayerState"/>s, so snapshots, the
        /// scoreboard and the kill feed treat them exactly like a client.</summary>
        public PlayerState AddBot(string name, Team team)
        {
            var ps = new PlayerState
            {
                Id = _nextId++,
                Name = name,
                Team = team,
            };
            Sim.Players.Add(ps);
            return ps;
        }

        public void Stop()
        {
            _running = false;
            try { _relay?.Close(); } catch { /* ignore */ }
            _relay = null;
            try { _listener?.Stop(); } catch { /* ignore */ }
            foreach (var c in _clients.Values) c.Conn.Close();
            _clients.Clear();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    var tcp = _listener.AcceptTcpClient();
                    var conn = new TcpConn(tcp);
                    _mainQueue.Enqueue(() =>
                    {
                        _clients[conn] = new Client { Conn = conn, LastRecv = TimeNow };
                        Debug.Log("[host] connection opened");
                    });
                }
                catch
                {
                    if (_running) Thread.Sleep(100);
                    else break;
                }
            }
        }

        private readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();

        /* ------------- main-thread pump ------------- */

        public void Pump()
        {
            while (_mainQueue.TryDequeue(out var a)) SafeRun(a);

            // Drain each connection's inbox. Keys are snapshotted because
            // handlers may disconnect (mutating the dictionary).
            var conns = new List<TcpConn>(_clients.Keys);
            foreach (var conn in conns)
            {
                if (!_clients.TryGetValue(conn, out var c)) continue;
                while (c.Conn.Inbox.TryDequeue(out var msg))
                {
                    if (msg.payload == null) { Disconnect(conn, "closed"); break; }
                    c.LastRecv = TimeNow;
                    SafeRun(() => Handle(c, msg.type, msg.payload));
                    if (!_clients.ContainsKey(conn)) break; // handler dropped it
                }
                if (!c.Conn.Alive && _clients.ContainsKey(conn)) Disconnect(conn, "dead");
            }

            // Timeouts (snapshot of keys first — Disconnect mutates).
            foreach (var conn in new List<TcpConn>(_clients.Keys))
            {
                var c = _clients[conn];
                if (c.Ps != null && TimeNow - c.LastRecv > Rules.ClientTimeout)
                    Disconnect(conn, "timeout");
            }
        }

        private static void SafeRun(Action a)
        {
            try { a(); } catch (Exception e) { Debug.LogWarning("[host] handler: " + e); }
        }

        /* ------------- message handling ------------- */

        private void Handle(Client c, Msg type, byte[] p)
        {
            if (type == Msg.Hello)
            {
                if (c.Ps != null) return; // double hello
                Proto.ReadHello(p, out int ver, out string name);
                if (ver != Rules.ProtocolVersion)
                {
                    c.Conn.Send(Proto.ErrorMsg("protocol version mismatch"));
                    Disconnect(c.Conn, "bad version");
                    return;
                }
                if (Sim.State != GameState.Lobby)
                {
                    c.Conn.Send(Proto.ErrorMsg("match in progress - try again after this round"));
                    Disconnect(c.Conn, "busy");
                    return;
                }

                int id = _nextId++;
                var team = TeamBalancer.Pick(Sim.CountTeam(Team.Alpha), Sim.CountTeam(Team.Bravo));
                var ps = new PlayerState
                {
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(name) ? "Player" + id : name.Trim(),
                    Team = team,
                };
                Sim.Players.Add(ps);
                c.Ps = ps;
                c.Id = id;

                var roster = new List<(int, string, Team, bool)>();
                foreach (var q in Sim.Players) roster.Add((q.Id, q.Name, q.Team, q.Ready));
                c.Conn.Send(Proto.Welcome(id, team, Sim.Seed, Sim.State,
                    Sim.Mode, Sim.MapId,
                    MapLayout.Enabled ? MapLayout.Encode() : "", roster));

                Broadcast(Proto.PlayerJoined(id, ps.Name, team));
                OnPlayerJoined?.Invoke(id, ps.Name, team);
                Debug.Log($"[host] {ps.Name} joined as {team} (id {id})");
                return;
            }

            if (c.Ps == null) return; // everything else needs a greeting

            switch (type)
            {
                case Msg.ClientState:
                    Proto.ReadClientState(p, out float x, out float y, out float z,
                        out float yaw, out float pitch, out bool grounded, out bool moving,
                        out byte slot, out bool aiming);
                    // A rider's position is derived from the hull each sim
                    // step — only their free-look comes from the wire.
                    if (!c.Ps.InVehicle)
                    {
                        c.Ps.X = x; c.Ps.Y = y; c.Ps.Z = z;
                        c.Ps.Grounded = grounded; c.Ps.Moving = moving;
                    }
                    c.Ps.Yaw = yaw; c.Ps.Pitch = pitch;
                    c.Ps.Aiming = aiming;
                    if (slot != c.Ps.ActiveSlot) Sim.SwitchSlot(c.Ps, slot);
                    break;

                case Msg.Fire:
                {
                    Proto.ReadFire(p, out _, out float ox, out float oy, out float oz,
                        out float dx, out float dy, out float dz, out int hitId, out bool hs,
                        out float dist, out int pellets);
                    bool wasReloading = c.Ps.ReloadTimer > 0f;
                    if (!Sim.ConsumeShot(c.Ps)) return;
                    if (hitId != -1) Sim.ApplyHit(c.Ps, hitId, dist, hs, pellets);
                    Broadcast(Proto.EvFired(c.Ps.Id, ox, oy, oz, dx, dy, dz, hitId),
                        exceptId: c.Ps.Id);
                    if (!wasReloading && c.Ps.ReloadTimer > 0f)
                        Broadcast(Proto.EvReloaded(c.Ps.Id), exceptId: c.Ps.Id);
                    break;
                }

                case Msg.Reload:
                    if (Sim.StartReload(c.Ps))
                        Broadcast(Proto.EvReloaded(c.Ps.Id), exceptId: c.Ps.Id);
                    break;

                case Msg.SwitchSlot:
                {
                    var r = new ByteReader(p);
                    byte sw = r.U8();
                    if (Sim.SwitchSlot(c.Ps, sw))
                        Broadcast(Proto.EvSlotSwitched(c.Ps.Id, sw), exceptId: c.Ps.Id);
                    break;
                }

                case Msg.PickupCollect:
                {
                    var r = new ByteReader(p);
                    int pickupId = r.I32();
                    bool replace = r.U8() != 0;
                    if (Sim.TryCollect(c.Ps, pickupId, out _, replace))
                        Broadcast(Proto.EvPickupTaken(pickupId, c.Ps.Id));
                    break;
                }

                case Msg.ThrowGrenade:
                {
                    var r = new ByteReader(p);
                    float dx = r.F32(), dy = r.F32(), dz = r.F32();
                    if (Sim.ThrowGrenade(c.Ps, dx, dy, dz) && Sim.Grenades.Count > 0)
                    {
                        var g = Sim.Grenades[Sim.Grenades.Count - 1];
                        Broadcast(Proto.EvGrenadeThrown(c.Ps.Id, g.X, g.Y, g.Z,
                            g.VX, g.VY, g.VZ), exceptId: c.Ps.Id);
                    }
                    break;
                }

                case Msg.UseMedkit:
                    if (Sim.UseMedkit(c.Ps))
                        Broadcast(Proto.EvMedkitStarted(c.Ps.Id), exceptId: c.Ps.Id);
                    break;

                case Msg.Revive:
                {
                    // The sim answers with OnReviveChannel → WireHostEvents
                    // broadcasts EvReviveState to everyone (incl. requester).
                    var r = new ByteReader(p);
                    int targetId = r.I32();
                    bool start = r.U8() != 0;
                    if (start) Sim.TryRevive(c.Ps, targetId);
                    else Sim.CancelRevive(c.Ps);
                    break;
                }

                case Msg.VehicleInput:
                {
                    var r = new ByteReader(p);
                    Sim.SetVehicleInput(c.Ps, r.F32(), r.F32());
                    break;
                }

                case Msg.EnterVehicle:
                {
                    var r = new ByteReader(p);
                    // OnVehicleEnter → WireHostEvents broadcasts EvVehicleEnter.
                    Sim.EnterVehicle(c.Ps, r.I32());
                    break;
                }

                case Msg.ExitVehicle:
                    // OnVehicleExit → WireHostEvents broadcasts EvVehicleExit.
                    Sim.ExitVehicle(c.Ps);
                    break;

                case Msg.Buy:
                {
                    var r = new ByteReader(p);
                    // OnItemBought → WireHostEvents broadcasts EvItemBought.
                    Sim.TryBuy(c.Ps, r.I32(), r.I32());
                    break;
                }

                case Msg.PickClass:
                {
                    // Lobby-only class pick; the choice rides back on the
                    // next snapshot (20 Hz — clients see it immediately).
                    byte cls = new ByteReader(p).U8();
                    if (Sim.State == GameState.Lobby && cls < Rules.ClassCount)
                        c.Ps.ClassId = cls;
                    break;
                }

                case Msg.PickLoadout:
                {
                    // Pre-match primary; validated here so a modified client
                    // cannot smuggle an out-of-range index into the sim.
                    byte ld = new ByteReader(p).U8();
                    if (ld < Loadouts.Count)
                        c.Ps.Loadout = ld;
                    break;
                }

                case Msg.UseAbility:
                    // OnAbilityUsed → WireHostEvents broadcasts EvAbilityUsed.
                    Sim.UseAbility(c.Ps);
                    break;

                case Msg.UseStreak:
                {
                    // Killstreak call; UseStreak validates the life's progress
                    // and the target before anything is committed.
                    var r = new ByteReader(p);
                    byte idx = r.U8();
                    float sx = r.F32(), sz = r.F32();
                    Sim.UseStreak(c.Ps, idx, sx, sz);
                    break;
                }

                case Msg.Ping:
                {
                    var r = new ByteReader(p);
                    c.Conn.Send(Proto.Pong(r.I32()));
                    break;
                }

                case Msg.Leave:
                    Disconnect(c.Conn, "left");
                    break;
            }
        }

        /* ------------- host's own actions (no loopback) ------------- */

        public void LocalFire(float ox, float oy, float oz, float dx, float dy, float dz,
            int hitId, bool headshot, float dist, int pellets)
        {
            var ps = Local;
            if (ps == null) return;
            bool wasReloading = ps.ReloadTimer > 0f;
            if (!Sim.ConsumeShot(ps)) return;
            if (hitId != -1) Sim.ApplyHit(ps, hitId, dist, headshot, pellets);
            Broadcast(Proto.EvFired(ps.Id, ox, oy, oz, dx, dy, dz, hitId));
            if (!wasReloading && ps.ReloadTimer > 0f)
                Broadcast(Proto.EvReloaded(ps.Id));
        }

        public void LocalReload()
        {
            if (Local != null && Sim.StartReload(Local))
                Broadcast(Proto.EvReloaded(Local.Id));
        }

        public void LocalSwitch(byte slot)
        {
            if (Local != null && Sim.SwitchSlot(Local, slot))
                Broadcast(Proto.EvSlotSwitched(Local.Id, slot));
        }

        public void LocalThrow(float dx, float dy, float dz)
        {
            if (Local != null && Sim.ThrowGrenade(Local, dx, dy, dz) && Sim.Grenades.Count > 0)
            {
                var g = Sim.Grenades[Sim.Grenades.Count - 1];
                Broadcast(Proto.EvGrenadeThrown(Local.Id, g.X, g.Y, g.Z,
                    g.VX, g.VY, g.VZ));
            }
        }

        public void LocalMedkit()
        {
            if (Local != null && Sim.UseMedkit(Local))
                Broadcast(Proto.EvMedkitStarted(Local.Id));
        }

        public bool LocalCollect(int pickupId, bool replaceActive = false)
        {
            if (Local != null && Sim.TryCollect(Local, pickupId, out _, replaceActive))
            {
                Broadcast(Proto.EvPickupTaken(pickupId, Local.Id));
                return true;
            }
            return false;
        }

        /// <summary>Host player's own revive request. The sim fires
        /// OnReviveChannel, which WireHostEvents turns into a broadcast.</summary>
        public void LocalRevive(int targetId, bool start)
        {
            if (Local == null) return;
            if (start) Sim.TryRevive(Local, targetId);
            else Sim.CancelRevive(Local);
        }

        /// <summary>Steering for the host's own car (applied on the next sim
        /// step; no event needed — snapshots carry the hull's pose).</summary>
        public void LocalVehicleInput(float steer, float throttle)
        {
            if (Local != null) Sim.SetVehicleInput(Local, steer, throttle);
        }

        /// <summary>Mount/dismount for the host player. The sim fires
        /// OnVehicleEnter/Exit, which WireHostEvents broadcasts.</summary>
        public void LocalEnterVehicle(int vehicleId)
        {
            if (Local != null) Sim.EnterVehicle(Local, vehicleId);
        }

        public void LocalExitVehicle()
        {
            if (Local != null) Sim.ExitVehicle(Local);
        }

        /* ------------- broadcasts / disconnect ------------- */

        public void Broadcast(byte[] data, int exceptId = -1)
        {
            foreach (var kv in _clients)
                if (kv.Value.Id != exceptId) kv.Value.Conn.Send(data);
        }

        private void Disconnect(TcpConn conn, string why)
        {
            if (!_clients.TryGetValue(conn, out var c)) return;
            _clients.Remove(conn);
            c.Conn.Close();
            if (c.Ps == null) { Debug.Log($"[host] connection dropped ({why})"); return; }

            Sim.Players.Remove(c.Ps);
            Broadcast(Proto.PlayerLeft(c.Id));
            OnPlayerLeft?.Invoke(c.Id);
            Debug.Log($"[host] player {c.Id} ({c.Ps.Name}) left: {why}");

            if (Sim.State == GameState.Playing)
            {
                bool a = Sim.CountTeam(Team.Alpha) > 0;
                bool b = Sim.CountTeam(Team.Bravo) > 0;
                if (a && !b) Sim.Forfeit(Team.Alpha);
                else if (b && !a) Sim.Forfeit(Team.Bravo);
            }
        }

        /* ------------- periodic outgoing ------------- */

        public void Tick(float dt)
        {
            TimeNow += dt;

            _snapAcc += dt;
            if (_snapAcc >= 1f / Rules.SnapshotHz)
            {
                _snapAcc = 0f;
                var list = new List<Proto.SnapPlayer>(Sim.Players.Count);
                foreach (var p in Sim.Players)
                {
                    byte flags = 0;
                    if (p.Alive) flags |= 1;
                    if (p.Grounded) flags |= 2;
                    if (p.Moving) flags |= 4;
                    if (p.SpawnProtect > 0f) flags |= 8;
                    if (p.Downed) flags |= 16;
                    if (p.Aiming) flags |= 32;   // ADS -> remote aim pose
                    list.Add(new Proto.SnapPlayer
                    {
                        Id = p.Id,
                        X = p.X, Y = p.Y, Z = p.Z,
                        Yaw = p.Yaw, Pitch = p.Pitch,
                        Hp = p.Hp,
                        Flags = flags,
                        Downed = p.Downed,
                        BleedPct = p.Downed
                            ? (byte)Math.Max(0, Math.Min(100,
                                (int)(p.BleedLeft / Rules.KnockBleedSec * 100f)))
                            : (byte)0,
                        RevivePct = p.Downed
                            ? (byte)Math.Max(0, Math.Min(100,
                                (int)(p.ReviveProgress / Rules.ReviveChannel * 100f)))
                            : (byte)0,
                        Weapon = p.Weapon,
                        Ammo = p.Ammo,
                        FireCooldown = p.FireCooldown,
                        RespawnInt = p.Alive ? -1
                            : (int)Math.Ceiling(Math.Max(0f, p.RespawnTimer)),

                        ActiveSlot = p.ActiveSlot,
                        Gun1Base = p.Gun1.Base,
                        Gun1Rarity = (byte)p.Gun1.Rarity,
                        Gun1Att = p.Gun1.Attachments,
                        Gun1Mag = p.Gun1.Mag,
                        Gun1Res = p.Gun1.Reserve,
                        Gun2Base = p.Gun2.Base,
                        Gun2Rarity = (byte)p.Gun2.Rarity,
                        Gun2Att = p.Gun2.Attachments,
                        Gun2Mag = p.Gun2.Mag,
                        Gun2Res = p.Gun2.Reserve,
                        ArmorLevel = p.ArmorLevel,
                        ArmorHp = p.ArmorHp,
                        HelmetLevel = p.HelmetLevel,
                        Grenades = p.Grenades,
                        Medkits = p.Medkits,
                        Credits = p.Credits,
                        Class = p.ClassId,
                        AbilityCd = p.AbilityCd,
                        AbilityT = p.AbilityT,
                        MedkitActive = p.MedkitTimer > 0f,
                        VehicleId = p.VehicleId,
                        VehicleSeat = p.VehicleSeat,
                        GunTier = p.GunTier,
                    });
                }

                var vehs = new List<Proto.SnapVehicle>(Sim.Vehicles.Count);
                foreach (var v in Sim.Vehicles)
                    vehs.Add(new Proto.SnapVehicle
                    {
                        Id = v.Id,
                        X = v.X, Y = v.Y, Z = v.Z,
                        Yaw = v.Yaw, Speed = v.Speed, Hp = v.Hp,
                        Active = v.Active,
                    });

                List<Proto.SnapDomPoint> dom = null;
                if (Sim.Mode == MatchMode.Domination)
                {
                    dom = new List<Proto.SnapDomPoint>(Sim.Points.Length);
                    foreach (var pt in Sim.Points)
                        dom.Add(new Proto.SnapDomPoint
                        {
                            Owner = pt.Owner,
                            Progress = (byte)Math.Max(0, Math.Min(100,
                                (int)(pt.Progress * 100f))),
                            Capturing = pt.Capturing,
                        });
                }

                Broadcast(Proto.Snapshot(Sim.MatchTime, Sim.State, list, null, vehs,
                    dom, Sim.DomScoreA, Sim.DomScoreB, Sim.UavA, Sim.UavB));
            }

            _zoneAcc += dt;
            if (_zoneAcc >= 0.5f)
            {
                _zoneAcc = 0f;
                var z = Sim.Zone;
                Broadcast(Proto.EvZone(z.CenterX, z.CenterZ, z.Radius, z.Phase,
                    z.Shrinking, z.TimeUntilChange));
            }
        }
    }
}
