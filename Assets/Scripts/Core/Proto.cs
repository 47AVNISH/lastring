using System;
using System.Collections.Generic;

namespace LastRing.Core
{
    /// <summary>Message ids on the game TCP socket. Layout: [u16 length][u8 type][payload].</summary>
    public enum Msg : byte
    {
        // client → host
        Hello = 1,          // name, protocol version
        ClientState = 2,    // position/yaw snapshot from client
        Fire = 3,           // weapon, shot origin+dir, hit target?
        Reload = 4,
        SwitchSlot = 5,     // active weapon slot (0/1)
        StartMatch = 6,     // host only
        PickupCollect = 7,
        Leave = 8,
        Ping = 9,
        ThrowGrenade = 10,  // throw direction (dx, dy, dz)
        UseMedkit = 11,     // start heal channel
        Revive = 12,        // targetId, start(0/1) — DBNO revive channel
        VehicleInput = 13,  // steer, throttle (-1..1) while at the wheel
        EnterVehicle = 14,  // vehicleId
        ExitVehicle = 15,   // dismount
        Buy = 16,           // stationId, offerIndex — buy-station purchase
        PickClass = 17,     // classId - lobby class pick
        UseAbility = 18,    // activate the class ability
        PickLoadout = 19,   // loadout index - pre-match primary
        UseStreak = 20,     // streak index, target x/z - call a killstreak

        // host → client
        Welcome = 32,       // assigned id, team, seed, player list
        PlayerJoined = 33,
        PlayerLeft = 34,
        Snapshot = 35,      // authoritative world state at SnapshotHz
        Event = 36,         // damage / kill / respawn / pickup / zone / match
        Pong = 37,
        Error = 38,         // fatal, then disconnect
    }

    public enum EventKind : byte
    {
        Damaged = 1,        // victimId, attackerId, amount, hpLeft
        Killed = 2,         // victimId, killerId
        Respawned = 3,      // playerId, x, z, yaw
        MatchStarted = 4,   // seed, countdown
        MatchEnded = 5,     // winner team, isDraw, reason
        ZoneUpdate = 6,     // cx, cz, radius, phase, shrinking, timer
        PickupTaken = 7,    // pickupId, playerId
        SlotSwitched = 8,   // playerId, slot
        Reloaded = 9,       // playerId
        Countdown = 10,     // secondsLeft (int)
        StateChanged = 11,  // gameState, timer — lobby/countdown/playing/finished
        Fired = 12,         // shooterId, origin, dir, hitId — for tracers/sfx
        GrenadeThrown = 13, // playerId, origin, velocity — clients spawn visual
        GrenadeExploded = 14, // x, y, z — clients VFX
        MedkitStarted = 15, // playerId — clients show channel bar
        ArmorBroke = 16,    // playerId — clients VFX/toast
        Downed = 17,        // victimId, attackerId — DBNO knockdown
        Revived = 18,       // targetId, rescuerId
        ReviveState = 19,   // rescuerId, targetId, started — channel start/stop
        VehicleEnter = 20,  // vehicleId, playerId, seat — riders mount
        VehicleExit = 21,   // vehicleId, playerId — riders dismount
        VehicleDestroyed = 22, // vehicleId, attackerId(-1 none), x, z — wreck
        AirdropSpawned = 23, // pickupId, x, y, z, kind, level, weaponId(255 none),
                             // rarity, attachments, falling — full payload, so
                             // every client builds the crate from one message
        AirdropLanded = 24,  // pickupId, y — fall complete; cargo is active
        ItemBought = 25,     // playerId, offerIndex — a station purchase went
                             // through (state itself rides the next snapshot)
        AbilityUsed = 26,    // playerId, classId — class ability activated
                             // (effect state itself rides the next snapshot)
        StreakUsed = 27,     // playerId, streak, x, z — killstreak called
                             // (UAV timer rides the snapshot)
    }

    /// <summary>Builds and parses wire messages. Pure C# (testable outside Unity).</summary>
    public static class Proto
    {
        public const int HeaderSize = 3; // u16 length + u8 type

        public static byte[] Frame(Msg type, ByteWriter w)
        {
            var payload = w.ToArray();
            var frame = new byte[HeaderSize + payload.Length];
            int len = payload.Length + 1; // includes type byte
            frame[0] = (byte)len;
            frame[1] = (byte)(len >> 8);
            frame[2] = (byte)type;
            Array.Copy(payload, 0, frame, HeaderSize, payload.Length);
            return frame;
        }

        /// <summary>
        /// Incremental stream reassembler: feed raw TCP bytes, get complete messages.
        /// </summary>
        public sealed class Reassembler
        {
            private byte[] _buf = new byte[4096];
            private int _count;

            /// <summary>Append received bytes; invokes onMsg for each complete message.</summary>
            public void Feed(byte[] data, int offset, int count, Action<Msg, byte[]> onMsg)
            {
                while (true)
                {
                    Ensure(_count + count);
                    Array.Copy(data, offset, _buf, _count, count);
                    _count += count;
                    count = 0;

                    int consumed = 0;
                    while (_count - consumed >= HeaderSize)
                    {
                        int len = _buf[consumed] | (_buf[consumed + 1] << 8);
                        if (len < 1 || len > 1024 * 1024)
                            throw new FormatException($"bad frame length {len}");
                        // Frame = [u16 length][u8 type][payload]; `len` counts
                        // type+payload, so the full frame is 2 + len bytes.
                        if (_count - consumed < 2 + len) break; // incomplete

                        var type = (Msg)_buf[consumed + 2];
                        int payloadLen = len - 1;
                        var payload = new byte[payloadLen];
                        Array.Copy(_buf, consumed + HeaderSize, payload, 0, payloadLen);
                        consumed += HeaderSize + payloadLen;
                        onMsg(type, payload);
                    }

                    if (consumed > 0)
                    {
                        Array.Copy(_buf, consumed, _buf, 0, _count - consumed);
                        _count -= consumed;
                    }
                    if (count == 0) break;
                }
            }

            private void Ensure(int need)
            {
                if (need <= _buf.Length) return;
                int cap = _buf.Length;
                while (cap < need) cap *= 2;
                Array.Resize(ref _buf, cap);
            }
        }

        /* ---------------- Hello ---------------- */

        public static byte[] Hello(string name)
        {
            var w = new ByteWriter();
            w.I32(Rules.ProtocolVersion);
            w.Str(name);
            return Frame(Msg.Hello, w);
        }

        public static void ReadHello(byte[] p, out int version, out string name)
        {
            var r = new ByteReader(p);
            version = r.I32();
            name = r.Str();
        }

        /* ---------------- Welcome ---------------- */

        public static byte[] Welcome(int myId, Team team, uint seed, GameState state,
            MatchMode mode, byte mapId, string layout,
            IEnumerable<(int id, string name, Team team, bool ready)> players)
        {
            var w = new ByteWriter();
            w.I32(myId);
            w.U8((byte)team);
            w.U32(seed);
            w.U8((byte)state);
            w.U8((byte)mode);
            w.U8(mapId);
            w.Str(layout ?? "");
            w.U8((byte)Rules.TeamSize);
            int n = 0;
            foreach (var _ in players) n++;
            w.U8((byte)n);
            foreach (var p in players)
            {
                w.I32(p.id);
                w.Str(p.name);
                w.U8((byte)p.team);
                w.U8(p.ready ? (byte)1 : (byte)0);
            }
            return Frame(Msg.Welcome, w);
        }

        public static void ReadWelcome(byte[] p, out int myId, out Team team, out uint seed,
            out GameState state, out MatchMode mode, out byte mapId, out string layout,
            out int teamSize,
            out List<(int id, string name, Team team, bool ready)> players)
        {
            var r = new ByteReader(p);
            myId = r.I32();
            team = (Team)r.U8();
            seed = r.U32();
            state = (GameState)r.U8();
            mode = (MatchMode)r.U8();
            mapId = r.U8();
            layout = r.Str();
            teamSize = r.U8();
            int n = r.U8();
            players = new List<(int, string, Team, bool)>(n);
            for (int i = 0; i < n; i++)
            {
                int id = r.I32();
                string name = r.Str();
                var t = (Team)r.U8();
                bool ready = r.U8() != 0;
                players.Add((id, name, t, ready));
            }
        }

        /* ---------------- ClientState ---------------- */

        public static byte[] ClientState(float x, float y, float z, float yaw,
            float pitch, bool grounded, bool moving, byte activeSlot, bool aiming,
            byte stance = 0)
        {
            var w = new ByteWriter();
            w.F32(x); w.F32(y); w.F32(z);
            w.F32(yaw); w.F32(pitch);
            byte flags = 0;
            if (grounded) flags |= 1;
            if (moving) flags |= 2;
            if (aiming) flags |= 4;      // ADS: mirrored to snapshots as 32
            if (stance == 1) flags |= 8; // crouch: mirrored as 64
            else if (stance == 2) flags |= 16; // prone: mirrored as 128
            w.U8(flags);
            w.U8(activeSlot);
            return Frame(Msg.ClientState, w);
        }

        public static void ReadClientState(byte[] p, out float x, out float y, out float z,
            out float yaw, out float pitch, out bool grounded, out bool moving,
            out byte activeSlot, out bool aiming, out byte stance)
        {
            var r = new ByteReader(p);
            x = r.F32(); y = r.F32(); z = r.F32();
            yaw = r.F32(); pitch = r.F32();
            byte flags = r.U8();
            grounded = (flags & 1) != 0;
            moving = (flags & 2) != 0;
            aiming = (flags & 4) != 0;
            stance = (flags & 16) != 0 ? (byte)2 : (flags & 8) != 0 ? (byte)1 : (byte)0;
            activeSlot = r.U8();
        }

        /* ---------------- Fire ---------------- */

        public static byte[] Fire(WeaponId weapon, float ox, float oy, float oz,
            float dx, float dy, float dz, int hitId, bool headshot, float hitDist,
            int pellets)
        {
            var w = new ByteWriter();
            w.U8((byte)weapon);
            w.F32(ox); w.F32(oy); w.F32(oz);
            w.F32(dx); w.F32(dy); w.F32(dz);
            w.I32(hitId);          // -1 = no hit
            w.U8(headshot ? (byte)1 : (byte)0);
            w.F32(hitDist);
            w.I32(pellets);        // pellets that hit the target (shotgun > 1)
            return Frame(Msg.Fire, w);
        }

        public static void ReadFire(byte[] p, out WeaponId weapon,
            out float ox, out float oy, out float oz,
            out float dx, out float dy, out float dz,
            out int hitId, out bool headshot, out float hitDist,
            out int pellets)
        {
            var r = new ByteReader(p);
            weapon = (WeaponId)r.U8();
            ox = r.F32(); oy = r.F32(); oz = r.F32();
            dx = r.F32(); dy = r.F32(); dz = r.F32();
            hitId = r.I32();
            headshot = r.U8() != 0;
            hitDist = r.F32();
            pellets = r.I32();
        }

        /* ---------------- Snapshot ---------------- */

        public struct SnapPlayer
        {
            public int Id;
            public float X, Y, Z, Yaw, Pitch;
            public float Hp;
            public byte Flags;         // 1=alive, 2=grounded, 4=moving, 8=protected, 16=downed
            public bool Downed;        // DBNO (mirrors flags bit 16)
            public byte BleedPct;      // % of bleed time left (downed)
            public byte RevivePct;     // % revive channel done (downed)
            public WeaponId Weapon;    // active gun base (convenience)
            public int Ammo;           // active mag (convenience)
            public float FireCooldown; // for remote muzzle cadence
            public int RespawnInt;     // seconds, -1 = alive/na

            // Full inventory (CODM-style loot state).
            public byte ActiveSlot;
            public WeaponId Gun1Base, Gun2Base;
            public byte Gun1Rarity, Gun2Rarity;
            public byte Gun1Att, Gun2Att;
            public int Gun1Mag, Gun2Mag, Gun1Res, Gun2Res;
            public int ArmorLevel;
            public float ArmorHp;
            public int HelmetLevel;
            public int Grenades, Medkits, Credits;

            // Class + ability state (v7).
            public byte Class;       // PlayerClass picked in the lobby
            public float AbilityCd;  // seconds of cooldown left
            public float AbilityT;   // seconds of active effect left
            public bool MedkitActive;

            // Loadout primary (v1.20): Rules.Loadouts index, used on spawn.
            public byte Loadout;

            // Killstreaks (v1.20): kills this life + used-this-life mask.
            public byte StreakKills, StreakUsed;

            // Vehicle seat (-1 = on foot). Mirrors the snapshot's vehicle
            // list so clients can hide/restore rider models uniformly.
            // (No field initializers: structs forbid them pre-C#10, and every
            // construction site — writer and reader — assigns these explicitly.)
            public int VehicleId;
            public int VehicleSeat;

            // Gun Game promotion tier (0 = first ladder weapon).
            public byte GunTier;
        }

        // SnapPlayer.Flags bits (one place, so the wire snapshot and the host's
        // exact remote updates can never disagree).
        public const byte FlagAlive = 1, FlagGrounded = 2, FlagMoving = 4,
            FlagProtected = 8, FlagDowned = 16, FlagAiming = 32,
            FlagCrouch = 64, FlagProne = 128;

        public static byte SnapFlags(PlayerState p)
        {
            byte f = 0;
            if (p.Alive) f |= FlagAlive;
            if (p.Grounded) f |= FlagGrounded;
            if (p.Moving) f |= FlagMoving;
            if (p.SpawnProtect > 0f) f |= FlagProtected;
            if (p.Downed) f |= FlagDowned;
            if (p.Aiming) f |= FlagAiming;
            if (p.Stance == 1) f |= FlagCrouch;
            else if (p.Stance == 2) f |= FlagProne;
            return f;
        }

        /// <summary>Stance decoded from snapshot flags (0 stand / 1 crouch / 2 prone).</summary>
        public static byte StanceFromFlags(byte flags) =>
            (flags & FlagProne) != 0 ? (byte)2 : (flags & FlagCrouch) != 0 ? (byte)1 : (byte)0;

        private static void WriteGun(ByteWriter w, WeaponInstance g)
        {
            w.U8((byte)g.Base);
            w.U8((byte)g.Rarity);
            w.U8(g.Attachments);
            w.I32(g.Mag);
            w.I32(g.Reserve);
        }

        private static void ReadGun(ByteReader r, out WeaponId bas, out byte rarity,
            out byte att, out int mag, out int reserve)
        {
            bas = (WeaponId)r.U8();
            rarity = r.U8();
            att = r.U8();
            mag = r.I32();
            reserve = r.I32();
        }

        /// <summary>A live grenade as seen by clients (positions only — the
        /// host owns the physics).</summary>
        public struct SnapGrenade
        {
            public int Id;
            public float X, Y, Z;
        }

        /// <summary>A hull as seen by clients — host owns the physics.</summary>
        public struct SnapVehicle
        {
            public int Id;
            public float X, Y, Z;
            public float Yaw;
            public float Speed;
            public float Hp;
            public bool Active;   // false = wreck
        }

        /// <summary>One Domination flag as clients see it: owner (255 =
        /// neutral) and capture progress 0..100 toward the capturing team.</summary>
        public struct SnapDomPoint
        {
            public byte Owner;
            public byte Progress;
            public byte Capturing;   // team currently filling the bar (255 = none)
        }

        public static byte[] Snapshot(float matchTime, GameState state,
            IReadOnlyList<SnapPlayer> players, IReadOnlyList<SnapGrenade> grenades = null,
            IReadOnlyList<SnapVehicle> vehicles = null,
            IReadOnlyList<SnapDomPoint> dom = null,
            int domScoreA = 0, int domScoreB = 0,
            float uavA = 0f, float uavB = 0f)
        {
            var w = new ByteWriter();
            w.F32(matchTime);
            w.U8((byte)state);
            w.U8((byte)players.Count);
            foreach (var p in players)
            {
                w.I32(p.Id);
                w.F32(p.X); w.F32(p.Y); w.F32(p.Z);
                w.F32(p.Yaw); w.F32(p.Pitch);
                w.F32(p.Hp);
                w.U8(p.Flags);
                w.U8((byte)p.Weapon);
                w.I32(p.Ammo);
                w.F32(p.FireCooldown);
                w.I32(p.RespawnInt);

                // Inventory block.
                w.U8(p.ActiveSlot);
                w.U8((byte)p.Gun1Base); w.U8(p.Gun1Rarity); w.U8(p.Gun1Att);
                w.I32(p.Gun1Mag); w.I32(p.Gun1Res);
                w.U8((byte)p.Gun2Base); w.U8(p.Gun2Rarity); w.U8(p.Gun2Att);
                w.I32(p.Gun2Mag); w.I32(p.Gun2Res);
                w.U8((byte)p.ArmorLevel);
                w.F32(p.ArmorHp);
                w.U8((byte)p.HelmetLevel);
                w.U8((byte)p.Grenades);
                w.U8((byte)p.Medkits);
                w.I32(p.Credits);
                w.U8(p.Class);
                w.F32(p.AbilityCd);
                w.F32(p.AbilityT);
                w.U8(p.MedkitActive ? (byte)1 : (byte)0);
                w.U8(p.BleedPct);
                w.U8(p.RevivePct);
                w.U8(p.VehicleId < 0 ? (byte)255 : (byte)p.VehicleId);
                w.U8(p.VehicleSeat < 0 ? (byte)255 : (byte)p.VehicleSeat);
                w.U8(p.GunTier);
                w.U8(p.Loadout);
                w.U8(p.StreakKills);
                w.U8(p.StreakUsed);
            }

            // Domination state: three flags + the running score. Always
            // present (zeros in other modes) so the reader stays branch-free.
            w.U8(3);
            for (int i = 0; i < 3; i++)
            {
                w.U8(dom != null && i < dom.Count ? dom[i].Owner : (byte)255);
                w.U8(dom != null && i < dom.Count ? dom[i].Progress : (byte)0);
                w.U8(dom != null && i < dom.Count ? dom[i].Capturing : (byte)255);
            }
            w.I32(domScoreA);
            w.I32(domScoreB);

            int ng = grenades?.Count ?? 0;
            w.U8((byte)ng);
            if (grenades != null)
                foreach (var g in grenades)
                {
                    w.I32(g.Id);
                    w.F32(g.X); w.F32(g.Y); w.F32(g.Z);
                }

            int nv = vehicles?.Count ?? 0;
            w.U8((byte)nv);
            if (vehicles != null)
                foreach (var v in vehicles)
                {
                    w.I32(v.Id);
                    w.F32(v.X); w.F32(v.Y); w.F32(v.Z);
                    w.F32(v.Yaw); w.F32(v.Speed); w.F32(v.Hp);
                    w.U8(v.Active ? (byte)1 : (byte)0);
                }
            w.F32(uavA);
            w.F32(uavB);
            return Frame(Msg.Snapshot, w);
        }

        public static void ReadSnapshot(byte[] p, out float matchTime, out GameState state,
            out List<SnapPlayer> players, out List<SnapGrenade> grenades,
            out List<SnapVehicle> vehicles)
        {
            ReadSnapshot(p, out matchTime, out state, out players, out grenades,
                out vehicles, out _, out _, out _, out _, out _);
        }

        public static void ReadSnapshot(byte[] p, out float matchTime, out GameState state,
            out List<SnapPlayer> players, out List<SnapGrenade> grenades,
            out List<SnapVehicle> vehicles, out List<SnapDomPoint> dom,
            out int domScoreA, out int domScoreB, out float uavA, out float uavB)
        {
            var r = new ByteReader(p);
            matchTime = r.F32();
            state = (GameState)r.U8();
            int n = r.U8();
            players = new List<SnapPlayer>(n);
            for (int i = 0; i < n; i++)
            {
                var sp = new SnapPlayer
                {
                    Id = r.I32(),
                    X = r.F32(), Y = r.F32(), Z = r.F32(),
                    Yaw = r.F32(), Pitch = r.F32(),
                    Hp = r.F32(),
                    Flags = r.U8(),
                    Weapon = (WeaponId)r.U8(),
                    Ammo = r.I32(),
                    FireCooldown = r.F32(),
                    RespawnInt = r.I32(),
                };
                sp.ActiveSlot = r.U8();
                ReadGun(r, out sp.Gun1Base, out sp.Gun1Rarity, out sp.Gun1Att,
                    out sp.Gun1Mag, out sp.Gun1Res);
                ReadGun(r, out sp.Gun2Base, out sp.Gun2Rarity, out sp.Gun2Att,
                    out sp.Gun2Mag, out sp.Gun2Res);
                sp.ArmorLevel = r.U8();
                sp.ArmorHp = r.F32();
                sp.HelmetLevel = r.U8();
                sp.Grenades = r.U8();
                sp.Medkits = r.U8();
                sp.Credits = r.I32();
                sp.Class = r.U8();
                sp.AbilityCd = r.F32();
                sp.AbilityT = r.F32();
                sp.MedkitActive = r.U8() != 0;
                sp.Downed = (sp.Flags & 16) != 0;
                sp.BleedPct = r.U8();
                sp.RevivePct = r.U8();
                byte veh = r.U8();
                sp.VehicleId = veh == 255 ? -1 : veh;
                byte seat = r.U8();
                sp.VehicleSeat = seat == 255 ? -1 : seat;
                sp.GunTier = r.U8();
                sp.Loadout = r.U8();
                sp.StreakKills = r.U8();
                sp.StreakUsed = r.U8();
                players.Add(sp);
            }

            dom = new List<SnapDomPoint>(3);
            int nd = r.U8();
            for (int i = 0; i < nd; i++)
                dom.Add(new SnapDomPoint { Owner = r.U8(), Progress = r.U8(), Capturing = r.U8() });
            domScoreA = r.I32();
            domScoreB = r.I32();

            grenades = new List<SnapGrenade>();
            int ng = r.U8();
            for (int i = 0; i < ng; i++)
            {
                grenades.Add(new SnapGrenade
                {
                    Id = r.I32(),
                    X = r.F32(), Y = r.F32(), Z = r.F32(),
                });
            }

            vehicles = new List<SnapVehicle>();
            int nv = r.U8();
            for (int i = 0; i < nv; i++)
            {
                vehicles.Add(new SnapVehicle
                {
                    Id = r.I32(),
                    X = r.F32(), Y = r.F32(), Z = r.F32(),
                    Yaw = r.F32(), Speed = r.F32(), Hp = r.F32(),
                    Active = r.U8() != 0,
                });
            }

            uavA = r.F32();
            uavB = r.F32();
        }

        /* ---------------- Events ---------------- */

        public static byte[] EvDamaged(int victimId, int attackerId, float amount, float hpLeft)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Damaged);
            w.I32(victimId); w.I32(attackerId);
            w.F32(amount); w.F32(hpLeft);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvKilled(int victimId, int killerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Killed);
            w.I32(victimId); w.I32(killerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvRespawned(int playerId, float x, float z, float yaw)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Respawned);
            w.I32(playerId);
            w.F32(x); w.F32(z); w.F32(yaw);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvMatchStarted(uint seed, float countdown)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.MatchStarted);
            w.U32(seed);
            w.F32(countdown);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvMatchEnded(Team winner, bool isDraw, EndReason reason)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.MatchEnded);
            w.U8((byte)winner);
            w.U8(isDraw ? (byte)1 : (byte)0);
            w.U8((byte)reason);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvZone(float cx, float cz, float radius, int phase,
            bool shrinking, float timer)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.ZoneUpdate);
            w.F32(cx); w.F32(cz); w.F32(radius);
            w.I32(phase);
            w.U8(shrinking ? (byte)1 : (byte)0);
            w.F32(timer);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvPickupTaken(int pickupId, int playerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.PickupTaken);
            w.I32(pickupId); w.I32(playerId);
            return Frame(Msg.Event, w);
        }

        /// <summary>A crate is in the air (or already parked, when Falling
        /// is false). The whole loot payload rides this one event so a client
        /// that joins the sky mid-fall still renders the right cargo.</summary>
        public static byte[] EvAirdropSpawned(int pickupId,
            float x, float y, float z, byte kind, byte level,
            byte weaponId, byte rarity, byte attachments, bool falling)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.AirdropSpawned);
            w.I32(pickupId);
            w.F32(x); w.F32(y); w.F32(z);
            w.U8(kind); w.U8(level);
            w.U8(weaponId); w.U8(rarity); w.U8(attachments);
            w.U8(falling ? (byte)1 : (byte)0);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvAirdropLanded(int pickupId, float y)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.AirdropLanded);
            w.I32(pickupId);
            w.F32(y);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvItemBought(int playerId, int offerIndex)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.ItemBought);
            w.I32(playerId);
            w.I32(offerIndex);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvAbilityUsed(int playerId, byte classId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.AbilityUsed);
            w.I32(playerId);
            w.U8(classId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvSlotSwitched(int playerId, byte slot)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.SlotSwitched);
            w.I32(playerId);
            w.U8(slot);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvGrenadeThrown(int playerId,
            float ox, float oy, float oz, float vx, float vy, float vz)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.GrenadeThrown);
            w.I32(playerId);
            w.F32(ox); w.F32(oy); w.F32(oz);
            w.F32(vx); w.F32(vy); w.F32(vz);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvGrenadeExploded(float x, float y, float z)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.GrenadeExploded);
            w.F32(x); w.F32(y); w.F32(z);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvMedkitStarted(int playerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.MedkitStarted);
            w.I32(playerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvArmorBroke(int playerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.ArmorBroke);
            w.I32(playerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvDowned(int victimId, int attackerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Downed);
            w.I32(victimId);
            w.I32(attackerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvRevived(int targetId, int rescuerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Revived);
            w.I32(targetId);
            w.I32(rescuerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvReviveState(int rescuerId, int targetId, bool started)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.ReviveState);
            w.I32(rescuerId);
            w.I32(targetId);
            w.U8(started ? (byte)1 : (byte)0);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvReloaded(int playerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Reloaded);
            w.I32(playerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvFired(int shooterId, float ox, float oy, float oz,
            float dx, float dy, float dz, int hitId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Fired);
            w.I32(shooterId);
            w.F32(ox); w.F32(oy); w.F32(oz);
            w.F32(dx); w.F32(dy); w.F32(dz);
            w.I32(hitId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvStateChanged(GameState state, float timer)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.StateChanged);
            w.U8((byte)state);
            w.F32(timer);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvCountdown(int secondsLeft)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.Countdown);
            w.I32(secondsLeft);
            return Frame(Msg.Event, w);
        }

        /// <summary>Parse an Event payload: first byte is EventKind, rest depends.</summary>
        public static void ReadEvent(byte[] p, out EventKind kind, out ByteReader rest)
        {
            var r = new ByteReader(p);
            kind = (EventKind)r.U8();
            rest = r;
        }

        /* ---------------- misc ---------------- */

        public static byte[] Ping(int seq)
        {
            var w = new ByteWriter();
            w.I32(seq);
            return Frame(Msg.Ping, w);
        }

        public static byte[] Pong(int seq)
        {
            var w = new ByteWriter();
            w.I32(seq);
            return Frame(Msg.Pong, w);
        }

        public static byte[] ErrorMsg(string text)
        {
            var w = new ByteWriter();
            w.Str(text);
            return Frame(Msg.Error, w);
        }

        public static byte[] Leave()
        {
            return Frame(Msg.Leave, new ByteWriter());
        }

        public static byte[] StartMatch()
        {
            return Frame(Msg.StartMatch, new ByteWriter());
        }

        public static byte[] Reload()
        {
            return Frame(Msg.Reload, new ByteWriter());
        }

        public static byte[] SwitchSlot(byte slot)
        {
            var w = new ByteWriter();
            w.U8(slot);
            return Frame(Msg.SwitchSlot, w);
        }

        public static byte[] PickupCollect(int pickupId, bool replaceActive = false)
        {
            var w = new ByteWriter();
            w.I32(pickupId);
            w.U8(replaceActive ? (byte)1 : (byte)0);
            return Frame(Msg.PickupCollect, w);
        }

        public static byte[] ThrowGrenade(float dx, float dy, float dz)
        {
            var w = new ByteWriter();
            w.F32(dx); w.F32(dy); w.F32(dz);
            return Frame(Msg.ThrowGrenade, w);
        }

        public static byte[] UseMedkit()
        {
            return Frame(Msg.UseMedkit, new ByteWriter());
        }

        /// <summary>Start (or stop, with <paramref name="start"/> false) a
        /// revive channel on a downed teammate. The host replies with an
        /// EvReviveState event confirming or dropping the request.</summary>
        public static byte[] Revive(int targetId, bool start)
        {
            var w = new ByteWriter();
            w.I32(targetId);
            w.U8(start ? (byte)1 : (byte)0);
            return Frame(Msg.Revive, w);
        }

        /// <summary>Steering while at the wheel: stick x/y as -1..1.</summary>
        public static byte[] VehicleInput(float steer, float throttle)
        {
            var w = new ByteWriter();
            w.F32(steer); w.F32(throttle);
            return Frame(Msg.VehicleInput, w);
        }

        public static byte[] EnterVehicle(int vehicleId)
        {
            var w = new ByteWriter();
            w.I32(vehicleId);
            return Frame(Msg.EnterVehicle, w);
        }

        public static byte[] ExitVehicle()
        {
            return Frame(Msg.ExitVehicle, new ByteWriter());
        }

        /// <summary>Buy <paramref name="offerIndex"/> from station
        /// <paramref name="stationId"/>. The host validates everything and
        /// answers with EvItemBought (or silence when it rejects).</summary>
        public static byte[] Buy(int stationId, int offerIndex)
        {
            var w = new ByteWriter();
            w.I32(stationId);
            w.I32(offerIndex);
            return Frame(Msg.Buy, w);
        }

        /// <summary>Lobby class pick. The host validates the id, stores it
        /// and the choice rides back on the next snapshot.</summary>
        public static byte[] PickClass(byte classId)
        {
            var w = new ByteWriter();
            w.U8(classId);
            return Frame(Msg.PickClass, w);
        }

        /// <summary>Pre-match loadout primary. The host validates the index
        /// and the value rides back on the next snapshot.</summary>
        public static byte[] PickLoadout(byte loadout)
        {
            var w = new ByteWriter();
            w.U8(loadout);
            return Frame(Msg.PickLoadout, w);
        }

        /// <summary>Call a killstreak. The host validates the earn state and
        /// clamps the airstrike target; clients only send the intent.</summary>
        public static byte[] UseStreak(byte streak, float x, float z)
        {
            var w = new ByteWriter();
            w.U8(streak);
            w.F32(x); w.F32(z);
            return Frame(Msg.UseStreak, w);
        }

        public static byte[] EvStreakUsed(int playerId, byte streak, float x, float z)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.StreakUsed);
            w.I32(playerId);
            w.U8(streak);
            w.F32(x); w.F32(z);
            return Frame(Msg.Event, w);
        }

        /// <summary>Activate the class ability. Host-authoritative: silence
        /// means it was rejected (cooldown, state, range…).</summary>
        public static byte[] UseAbility()
        {
            return Frame(Msg.UseAbility, new ByteWriter());
        }

        public static byte[] EvVehicleEnter(int vehicleId, int playerId, int seat)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.VehicleEnter);
            w.I32(vehicleId); w.I32(playerId); w.U8((byte)seat);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvVehicleExit(int vehicleId, int playerId)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.VehicleExit);
            w.I32(vehicleId); w.I32(playerId);
            return Frame(Msg.Event, w);
        }

        public static byte[] EvVehicleDestroyed(int vehicleId, int attackerId, float x, float z)
        {
            var w = new ByteWriter();
            w.U8((byte)EventKind.VehicleDestroyed);
            w.I32(vehicleId); w.I32(attackerId);
            w.F32(x); w.F32(z);
            return Frame(Msg.Event, w);
        }

        public static byte[] PlayerJoined(int id, string name, Team team)
        {
            var w = new ByteWriter();
            w.I32(id); w.Str(name); w.U8((byte)team);
            return Frame(Msg.PlayerJoined, w);
        }

        public static void ReadPlayerJoined(byte[] p, out int id, out string name, out Team team)
        {
            var r = new ByteReader(p);
            id = r.I32(); name = r.Str(); team = (Team)r.U8();
        }

        public static byte[] PlayerLeft(int id)
        {
            var w = new ByteWriter();
            w.I32(id);
            return Frame(Msg.PlayerLeft, w);
        }

        public static int ReadPlayerLeft(byte[] p) => new ByteReader(p).I32();
    }
}
