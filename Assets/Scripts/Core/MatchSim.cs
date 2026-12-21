using System;
using System.Collections.Generic;

namespace LastRing.Core
{
    /// <summary>One player's authoritative state on the host.</summary>
    public sealed class PlayerState
    {
        public int Id;
        public string Name = "";
        public Team Team;
        public float X, Y, Z;           // position (Y = feet)
        public float Yaw;               // facing, degrees
        public float Pitch;             // look pitch, degrees
        public bool Moving;             // locomotion flag from client
        public bool Aiming;             // ADS flag from client (visual pose only)
        public float Hp = Rules.PlayerMaxHp;
        public bool Alive = true;

        // Two weapon slots (CODM-style ground loot). Slot 1 always starts
        // filled with the common rifle; slot 2 fills from loot.
        public WeaponInstance Gun1 = WeaponInstance.CreateStarting();
        public WeaponInstance Gun2 = WeaponInstance.Empty();
        public byte ActiveSlot;
        public WeaponInstance CurGun => ActiveSlot == 0 ? Gun1 : Gun2;
        public WeaponId Weapon => CurGun.Base;
        public int Ammo { get => CurGun.Mag; set => CurGun.Mag = value; }
        public int ReserveAmmo { get => CurGun.Reserve; set => CurGun.Reserve = value; }

        // Armor / utility.
        public int ArmorLevel;          // 0..3, 0 = no vest
        public float ArmorHp;           // remaining durability
        public int HelmetLevel;         // 0..2
        public int Grenades;
        public int Medkits;
        public int Credits;
        public float MedkitTimer;       // >0 while channeling a medkit

        // Class + ability (v7): picked in the lobby; ability state runs on
        // the host and rides snapshots to every client.
        public byte ClassId;            // PlayerClass (default Medic)
        // Loadout primary (v1.20): index into Loadouts, picked in the
        // menu. Persists across deaths like ClassId; host applies it on spawn.
        public byte Loadout;
        public float AbilityCd;         // seconds of cooldown left
        public float AbilityT;          // seconds of active effect left

        // Killstreaks (v1.20): kills since the last death and a bitmask of
        // streaks already called this life. Both reset on death.
        public byte StreakKills;
        public byte StreakUsed;

        public float RespawnTimer;      // >0 while dead, counts down
        public float SpawnProtect;      // seconds of invulnerability left
        public float FireCooldown;      // seconds until next shot allowed
        public float ReloadTimer;       // >0 while reloading
        public int Kills, Deaths;
        public bool Ready;              // lobby: ready to start
        public bool Connected = true;
        public float LastContact;       // timeout tracking
        public float DamageDealt;

        // Gun Game: kills promote you one ladder step (0 = first weapon).
        public byte GunTier;

        // DBNO — knocked down but not out: bleeding until a teammate revives.
        public bool Downed;
        public float BleedLeft;         // seconds until bleed-out death
        public float ReviveProgress;    // seconds of revive contact applied
        public int RevivingById = -1;   // teammate reviving me (-1 none)
        public int ReviveTargetId = -1; // teammate I'm reviving (-1 none)
        public int KnockedBy = -1;      // who knocked me down (-1 none)

        /// <summary>Clear every knockdown/revive field (spawn, death, lobby).</summary>
        public void ClearDowned()
        {
            Downed = false;
            BleedLeft = 0f;
            ReviveProgress = 0f;
            RevivingById = -1;
            ReviveTargetId = -1;
            KnockedBy = -1;
        }

        // Vehicle seat (-1 = on foot). While riding, the sim derives this
        // player's position from the hull every tick and blocks combat actions.
        public int VehicleId = -1;
        public int VehicleSeat = -1;
        public bool InVehicle => VehicleId >= 0;

        public void ClearVehicle()
        {
            VehicleId = -1;
            VehicleSeat = -1;
        }

        // Server-side movement helpers
        public float VelY;
        public bool Grounded = true;
        public byte Stance;              // 0 = stand, 1 = crouch, 2 = prone

        public void ResetForMatch(float x, float z, Team team)
        {
            X = x; Z = z; Y = 0f;
            Hp = Rules.PlayerMaxHp;
            Alive = true;
            Gun1 = WeaponInstance.CreateStarting();
            Gun2 = WeaponInstance.Empty();
            ActiveSlot = 0;
            ArmorLevel = 0; ArmorHp = 0f; HelmetLevel = 0;
            Grenades = 0; Medkits = 0; Credits = 0;
            MedkitTimer = 0f;
            AbilityCd = 0f; AbilityT = 0f;   // ClassId persists (lobby pick)
            StreakKills = 0; StreakUsed = 0;
            ClearDowned();
            ClearVehicle();
            RespawnTimer = 0f;
            SpawnProtect = Rules.RespawnProtectSec;
            FireCooldown = 0f;
            ReloadTimer = 0f;
            Stance = 0;
            Kills = 0; Deaths = 0;
            DamageDealt = 0f;
            VelY = 0f;
            Grounded = true;
            Team = team;
            Yaw = team == Team.Alpha ? 90f : -90f;
        }
    }

    /// <summary>Authoritative match simulation on the host: players, damage,
    /// respawns, zone, win condition. Pure C# — no Unity types — so the whole
    /// match flow is unit-testable outside the editor.</summary>
    public sealed class MatchSim
    {
        /// <summary>Salt so the client can rebuild the identical zone from the
        /// match seed (zone starts shrinking from a different RNG stream).</summary>
        public const uint ZoneSeedSalt = 0x5EEDF00Du;

        public readonly List<PlayerState> Players = new List<PlayerState>();
        public GameState State = GameState.Lobby;
        public ZoneSim Zone;
        public uint Seed;
        public float StateTimer;        // countdown / finish timer
        public float MatchTime;         // seconds since Playing
        public Team Winner;
        public bool HasWinner;
        public bool IsDraw;
        public EndReason Reason;

        public event Action<PlayerState, PlayerState, float> OnDamage; // victim, attacker, amount
        public event Action<PlayerState, PlayerState> OnKill;          // victim, killer
        public event Action<PlayerState> OnRespawn;
        public event Action<Team, EndReason> OnMatchEnd;
        public event Action OnMatchStart;
        public event Action<PlayerState> OnArmorBroke;                 // vest shattered
        public event Action<PlayerState, float> OnHeal;                // player, amount
        public event Action<PlayerState, byte> OnAbilityUsed;          // player, class
        public event Action<PlayerState, GrenadeEntity> OnGrenadeThrown;
        public event Action<GrenadeEntity> OnGrenadeExploded;
        public event Action<PlayerState, PlayerState> OnDowned;        // victim, attacker (DBNO)
        public event Action<PlayerState, PlayerState> OnRevived;       // target, rescuer
        public event Action<PlayerState, int, bool> OnReviveChannel;   // rescuer, targetId, started
        public event Action<VehicleEntity, PlayerState, int> OnVehicleEnter;   // hull, rider, seat
        public event Action<VehicleEntity, PlayerState> OnVehicleExit;         // hull, rider
        public event Action<VehicleEntity, PlayerState> OnVehicleDestroyed;    // wreck, attacker
        public event Action<Pickup> OnAirdropSpawned;                           // crate entering the zone
        public event Action<int, float> OnAirdropLanded;                        // crate id, ground y
        public event Action<PlayerState, int> OnItemBought;                     // buyer, offer index
        public event Action<PlayerState, int, float, float> OnStreakUsed;       // player, streak, target x/z
        public event Action<float, float> OnStrikeBoom;                         // airstrike explosion x/z

        /// <summary>A live grenade on the host sim (gravity + bounces).</summary>
        public sealed class GrenadeEntity
        {
            public int Id;
            public int OwnerId;
            public float X, Y, Z;
            public float VX, VY, VZ;
            public float Fuse;
        }

        /// <summary>One scheduled airstrike: the owner's bombs land along a
        /// short line at <see cref="X"/>/<see cref="Z"/>, one every
        /// <see cref="Rules.StrikeStep"/> seconds after the whistle.</summary>
        public sealed class StrikeEntity
        {
            public PlayerState Owner;
            public float X, Z;
            public float Start;      // MatchTime of the first bomb
            public int Done;         // bombs already exploded
        }

        /// <summary>Footprint + top height of a solid the grenades can bounce
        /// off. Fed from Unity's WorldBuilder (deterministic fixed seed) so
        /// the pure-C# sim knows the arena without depending on Unity.</summary>
        public sealed class Solid
        {
            public float MinX, MaxX, MinZ, MaxZ, Top;
        }

        public readonly List<Solid> Solids = new List<Solid>();
        public readonly List<GrenadeEntity> Grenades = new List<GrenadeEntity>();
        public readonly List<StrikeEntity> Strikes = new List<StrikeEntity>();

        /// <summary>Seconds of UAV intel left per team (v1.20). Client copies
        /// arrive in the snapshot; the minimap reveals enemies while > 0.</summary>
        public float UavA, UavB;

        public bool UavActive(Team t) =>
            t == Team.Alpha ? UavA > 0f : t == Team.Bravo ? UavB > 0f : false;

        private int _nextGrenadeId = 1;
        private int _airdropSeq;              // crates dropped this match
        private float _nextAirdropAt;         // MatchTime of the next drop

        /* ---------------- vehicles ---------------- */

        /// <summary>A drivable car: hull, four seats and the driver's latest
        /// steering input. The host steps its physics, so ram damage, wall
        /// bumps and seat placement all stay authoritative.</summary>
        public sealed class VehicleEntity
        {
            public int Id;
            public float X, Y, Z;         // hull centre (Y stays on the deck)
            public float Yaw;             // degrees
            public float Speed;           // m/s along the heading (signed)
            public float Hp = Rules.VehicleHp;
            public bool Active = true;    // false = wrecked: no seats, no drive
            public readonly int[] Occupants;
            public float Steer;           // -1..1 from the driver
            public float Throttle;        // -1..1 from the driver
            public float RamCooldown;     // gap between ram hits

            public VehicleEntity()
            {
                Occupants = new int[Rules.VehicleSeats];
                for (int i = 0; i < Occupants.Length; i++) Occupants[i] = -1;
            }

            public bool HasDriver => Occupants[0] >= 0;
            public bool AnyOccupant
            {
                get
                {
                    for (int i = 0; i < Occupants.Length; i++)
                        if (Occupants[i] >= 0) return true;
                    return false;
                }
            }
        }

        public readonly List<VehicleEntity> Vehicles = new List<VehicleEntity>();

        public VehicleEntity FindVehicle(int id) => Vehicles.Find(v => v.Id == id);

        /// <summary>Seed the map's vehicles. Positions are rejected-sampled
        /// away from the arena's solids so a hull never spawns inside a wall;
        /// clients only ever learn positions from snapshots.</summary>
        public void GenerateVehicles()
        {
            Vehicles.Clear();
            var rng = new Prng(Seed ^ 0x4E1CE5u);
            float lim = Rules.MapHalfSize - 6f;
            int nextId = 0;

            // Authored car pads take the first hulls; the rest of the field
            // fills procedurally as before.
            if (MapLayout.Enabled)
            {
                for (int pad = 0; pad < MapLayout.MaxVehiclePads && nextId < Rules.VehicleCount; pad++)
                {
                    if (!MapLayout.FindMarker(MapLayout.VehiclePad, pad, out float vx, out float vz)) break;
                    if (VehicleBlocked(vx, vz)) continue;
                    Vehicles.Add(new VehicleEntity
                    {
                        Id = nextId++, X = vx, Z = vz, Yaw = rng.Range(0f, 360f),
                    });
                }
            }

            for (int id = nextId; id < Rules.VehicleCount; id++)
            {
                float x = 0f, z = 0f;
                for (int t = 0; t < 250; t++)
                {
                    rng.InsideCircle(lim, out x, out z);
                    if (!VehicleBlocked(x, z)) break;
                }
                Vehicles.Add(new VehicleEntity
                {
                    Id = id,
                    X = x, Z = z,
                    Yaw = rng.Range(0f, 360f),
                });
            }
        }

        private bool VehicleBlocked(float x, float z)
            => Blocked(x, z, Rules.VehicleRadius);

        /// <summary>True when a circle of radius <paramref name="r"/> at
        /// (x, z) overlaps any of the arena's solids.</summary>
        private bool Blocked(float x, float z, float r)
        {
            foreach (var s in Solids)
                if (x > s.MinX - r && x < s.MaxX + r &&
                    z > s.MinZ - r && z < s.MaxZ + r)
                    return true;
            return false;
        }

        /// <summary>Mount the first free seat of a nearby, intact hull.
        /// Cancels any channel the rider was running.</summary>
        public bool EnterVehicle(PlayerState p, int vehicleId)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false;
            var v = FindVehicle(vehicleId);
            if (v == null || !v.Active) return false;

            int seat = -1;
            for (int i = 0; i < v.Occupants.Length; i++)
                if (v.Occupants[i] < 0) { seat = i; break; }
            if (seat < 0) return false; // full

            float dx = p.X - v.X, dz = p.Z - v.Z;
            if (dx * dx + dz * dz > Rules.VehicleEnterRangeSq) return false;

            // Channels don't survive a mount (mine, and anyone's on me).
            CancelRevive(p);
            if (p.RevivingById >= 0)
            {
                var resc = Find(p.RevivingById);
                if (resc != null) CancelRevive(resc);
                p.RevivingById = -1;
                p.ReviveProgress = 0f;
            }
            p.MedkitTimer = 0f;
            p.ReloadTimer = 0f;

            v.Occupants[seat] = p.Id;
            p.VehicleId = v.Id;
            p.VehicleSeat = seat;
            SeatPlayer(v, p);
            OnVehicleEnter?.Invoke(v, p, seat);
            return true;
        }

        /// <summary>Dismount beside the hull (never inside a wall).</summary>
        public bool ExitVehicle(PlayerState p)
        {
            if (p == null || !p.InVehicle) return false;
            var v = FindVehicle(p.VehicleId);
            int seat = p.VehicleSeat;
            p.ClearVehicle();
            if (v != null && seat >= 0 && seat < v.Occupants.Length &&
                v.Occupants[seat] == p.Id)
                v.Occupants[seat] = -1;
            if (v == null) return true;

            // Stand off to the hull's right, pushed out of any solid.
            float rad = v.Yaw * (float)Math.PI / 180f;
            float ox = (float)Math.Cos(rad), oz = -(float)Math.Sin(rad);
            float ex = v.X + ox * (Rules.VehicleRadius + 1.1f);
            float ez = v.Z + oz * (Rules.VehicleRadius + 1.1f);
            if (VehicleBlocked(ex, ez))
            {
                ex = v.X - ox * (Rules.VehicleRadius + 1.1f);
                ez = v.Z - oz * (Rules.VehicleRadius + 1.1f);
                if (VehicleBlocked(ex, ez)) { ex = v.X; ez = v.Z; }
            }
            p.X = ex; p.Z = ez; p.Y = 0f;
            p.Grounded = true;
            p.VelY = 0f;
            OnVehicleExit?.Invoke(v, p);
            return true;
        }

        /// <summary>Latest steering input from the driver (host applies it on
        /// the next sim step). Ignored for anyone who isn't at the wheel.</summary>
        public bool SetVehicleInput(PlayerState p, float steer, float throttle)
        {
            if (p == null || !p.InVehicle || p.VehicleSeat != 0) return false;
            var v = FindVehicle(p.VehicleId);
            if (v == null || !v.Active) return false;
            v.Steer = Math.Max(-1f, Math.Min(1f, steer));
            v.Throttle = Math.Max(-1f, Math.Min(1f, throttle));
            return true;
        }

        /// <summary>Snap a seated player onto the hull's deck.</summary>
        private void SeatPlayer(VehicleEntity v, PlayerState p)
        {
            float rad = v.Yaw * (float)Math.PI / 180f;
            float ox = (float)Math.Cos(rad), oz = -(float)Math.Sin(rad);
            // Seats straddle the centreline: driver front-left, then the row.
            float side = (p.VehicleSeat % 2 == 0) ? -0.45f : 0.45f;
            float along = p.VehicleSeat >= 2 ? -0.7f : 0.35f;
            p.X = v.X + oz * side + ox * along;
            p.Z = v.Z - ox * side + oz * along;
            p.Y = 0f;
            p.Grounded = true;
            p.VelY = 0f;
            p.Moving = Math.Abs(v.Speed) > 0.6f;
        }

        /// <summary>Step every hull: drive physics, seat placement, rams and
        /// wreck checks. Called once per sim step while playing.</summary>
        private void TickVehicles(float dt)
        {
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                if (!v.Active) continue;

                // A seat whose rider vanished (disconnect) frees itself.
                for (int s = 0; s < v.Occupants.Length; s++)
                {
                    if (v.Occupants[s] < 0) continue;
                    var occ = Find(v.Occupants[s]);
                    if (occ == null || !occ.Connected || !occ.Alive || occ.Downed ||
                        occ.VehicleId != v.Id || occ.VehicleSeat != s)
                    {
                        if (occ != null) occ.ClearVehicle();
                        v.Occupants[s] = -1;
                    }
                }

                DriveVehicle(v, dt);

                for (int s = 0; s < v.Occupants.Length; s++)
                {
                    if (v.Occupants[s] < 0) continue;
                    var occ = Find(v.Occupants[s]);
                    if (occ != null) SeatPlayer(v, occ);
                }

                if (v.RamCooldown > 0f) v.RamCooldown -= dt;
                RamPlayers(v);
            }
        }

        /// <summary>Simple arcade car: throttle → speed, stick → yaw scaled by
        /// grip, hull slides along walls instead of tunnelling through them.</summary>
        private void DriveVehicle(VehicleEntity v, float dt)
        {
            float throttle = v.HasDriver ? v.Throttle : 0f;
            float steer = v.HasDriver ? v.Steer : 0f;
            if (!v.HasDriver) { v.Steer = 0f; v.Throttle = 0f; }

            if (throttle > 0.05f)
                v.Speed += throttle * Rules.VehicleAccel * dt;
            else if (throttle < -0.05f)
                v.Speed += (v.Speed > 0.5f ? throttle * Rules.VehicleBrake
                                           : throttle * Rules.VehicleAccel * 0.65f) * dt;
            else
            {
                float d = Rules.VehicleDrag * dt;
                if (v.Speed > 0f) v.Speed = Math.Max(0f, v.Speed - d);
                else if (v.Speed < 0f) v.Speed = Math.Min(0f, v.Speed + d);
            }
            v.Speed = Math.Max(-Rules.VehicleReverseSpeed,
                       Math.Min(Rules.VehicleMaxSpeed, v.Speed));

            // Steering needs rolling speed; a parked car won't turn.
            if (Math.Abs(v.Speed) > 0.05f)
            {
                float grip = Math.Min(1f, Math.Abs(v.Speed) / Rules.VehicleGripSpeed);
                float dir = v.Speed >= 0f ? 1f : -1f;
                // Yaw is degrees everywhere else (spawn range, wire, visuals);
                // TurnRate is rad/s, so convert before integrating.
                v.Yaw += steer * Rules.VehicleTurnRate * (180f / (float)Math.PI) * grip * dir * dt;
            }

            float rad = v.Yaw * (float)Math.PI / 180f;
            float dx = (float)Math.Sin(rad) * v.Speed * dt;
            float dz = (float)Math.Cos(rad) * v.Speed * dt;

            // Axis-separated slide: blocked axes bleed speed, the other slides.
            if (!VehicleBlocked(v.X + dx, v.Z)) v.X += dx;
            else v.Speed *= 0.25f;
            if (!VehicleBlocked(v.X, v.Z + dz)) v.Z += dz;
            else v.Speed *= 0.25f;

            float lim = Rules.MapHalfSize - Rules.VehicleRadius - 1f;
            v.X = Math.Max(-lim, Math.Min(lim, v.X));
            v.Z = Math.Max(-lim, Math.Min(lim, v.Z));
            v.Y = 0f;
        }

        /// <summary>Running something over hurts it — and shoves the hull off.</summary>
        private void RamPlayers(VehicleEntity v)
        {
            if (Math.Abs(v.Speed) < Rules.VehicleRamMinSpeed || v.RamCooldown > 0f)
                return;
            foreach (var p in Players)
            {
                if (!p.Connected || !p.Alive || p.Downed || p.InVehicle) continue;
                float dx = p.X - v.X, dz = p.Z - v.Z;
                if (dx * dx + dz * dz > Rules.VehicleRamRadiusSq) continue;
                float power = Math.Min(1f, Math.Abs(v.Speed) / Rules.VehicleMaxSpeed);
                ApplyDamage(p, FindDriver(v), Rules.VehicleRamDamage * power);
                v.RamCooldown = Rules.VehicleRamCooldown;
                v.Speed *= 0.72f; // the hull loses momentum on impact
                break;
            }
        }

        private PlayerState FindDriver(VehicleEntity v) =>
            v.HasDriver ? Find(v.Occupants[0]) : null;

        /// <summary>Damage a hull; at zero hp it explodes, ejects everyone
        /// aboard and is left behind as a burnt-out wreck.</summary>
        public bool DamageVehicle(VehicleEntity v, float amount, PlayerState attacker)
        {
            if (v == null || !v.Active || amount <= 0f) return false;
            if (State != GameState.Playing) return false;

            v.Hp -= amount;
            if (v.Hp > 0f) return true;
            v.Hp = 0f;
            v.Active = false;
            v.Speed = 0f;
            v.Steer = 0f;
            v.Throttle = 0f;

            float wx = v.X, wz = v.Z;
            for (int s = 0; s < v.Occupants.Length; s++)
            {
                int id = v.Occupants[s];
                v.Occupants[s] = -1;
                var occ = id >= 0 ? Find(id) : null;
                if (occ == null) continue;
                occ.ClearVehicle();
                occ.X = wx + Rules.VehicleRadius + 1f;
                occ.Z = wz;
                occ.Y = 0f;
                ApplyDamage(occ, attacker, Rules.VehicleBlastDamage);
            }
            OnVehicleDestroyed?.Invoke(v, attacker);
            return true;
        }

        private float _zoneTickAcc;

        public MatchSim(uint seed)
        {
            Seed = seed;
            Zone = new ZoneSim(seed);
        }

        public PlayerState Find(int id) => Players.Find(p => p.Id == id);

        public int CountTeam(Team t)
        {
            int n = 0;
            foreach (var p in Players) if (p.Team == t && p.Connected) n++;
            return n;
        }

        /// <summary>Players still in the fight — downed players count too
        /// (they can be revived); only fully eliminated ones drop out.</summary>
        public int AliveTeam(Team t)
        {
            int n = 0;
            foreach (var p in Players) if (p.Team == t && p.Alive && p.Connected) n++;
            return n;
        }

        /* ---------------- lobby ---------------- */

        /// <summary>Ruleset for this match. Set by the host before the
        /// countdown and replicated in Welcome; both sides must agree or the
        /// zone/score rules diverge.</summary>
        public MatchMode Mode = MatchMode.Royale;

        /// <summary>Selected arena (WorldBuilder.MapId). The host picks it
        /// before hosting and it must match on every peer, so it rides in
        /// Welcome and every peer builds the identical map.</summary>
        public byte MapId;

        /// <summary>Solo practice: the lone player may start without a rival
        /// team. Win checks require both teams to have a connected player, so
        /// a solo match runs indefinitely (zone, pickups and respawns stay
        /// active) until the player leaves.</summary>
        public bool Solo;

        /// <summary>Per-match rule overrides from a map-maker ruleset (v1.20
        /// phase 3). 0 = the mode's own default. The host applies them before
        /// the countdown and they ride in Welcome's layout code, so both sims
        /// end the match on the same tick.</summary>
        public int ScoreLimit;
        public float TimeLimit;

        /// <summary>Score needed to win: TDM kills / Domination points, or
        /// the mode default when the map has no override.</summary>
        public int EffectiveScoreLimit => ScoreLimit > 0 ? ScoreLimit
            : Mode == MatchMode.Domination ? Rules.DomScoreLimit
            : Rules.TdmKillsToWin;

        /// <summary>Hard clock cap in seconds: the map override when set,
        /// otherwise the mode's own limit.</summary>
        public float EffectiveTimeLimit => TimeLimit > 0f ? TimeLimit
            : Mode == MatchMode.Tdm ? Rules.TdmTimeLimit
            : Mode == MatchMode.Domination ? Rules.DomTimeLimit
            : Mode == MatchMode.GunGame ? Rules.GunGameTimeLimit
            : Rules.MatchTimeLimit;

        /// <summary>Pull the score and clock overrides from the active
        /// map-maker ruleset, if one is enabled. The host calls this right
        /// after setting <see cref="Mode"/>; the mode itself is already
        /// resolved through MapLayout.EffectiveMode.</summary>
        public void ApplyMapRules()
        {
            if (!MapLayout.Enabled)
            {
                ScoreLimit = 0;
                TimeLimit = 0f;
                return;
            }
            ScoreLimit = MapLayout.Score;
            TimeLimit = MapLayout.Minutes > 0 ? MapLayout.Minutes * 60f : 0f;
        }

        // Map-maker markers (v1.20 phase 3), resolved once at BeginMatch:
        // respawns, capture points and vehicle pads follow the authored layout.
        private bool _padA, _padB;
        private float _padAX, _padAZ, _padBX, _padBZ;

        private void ResolveMarkers()
        {
            _padA = MapLayout.Enabled && MapLayout.FindMarker(MapLayout.SpawnA, out _padAX, out _padAZ);
            _padB = MapLayout.Enabled && MapLayout.FindMarker(MapLayout.SpawnB, out _padBX, out _padBZ);
        }

        private void ResolveCapturePoints()
        {
            var a = Points[0]; a.X = Rules.DomPointAX; a.Z = Rules.DomPointAZ; Points[0] = a;
            var b = Points[1]; b.X = Rules.DomPointBX; b.Z = Rules.DomPointBZ; Points[1] = b;
            var c = Points[2]; c.X = Rules.DomPointCX; c.Z = Rules.DomPointCZ; Points[2] = c;
            if (!MapLayout.Enabled) return;
            SetFlag(0, MapLayout.FlagA);
            SetFlag(1, MapLayout.FlagB);
            SetFlag(2, MapLayout.FlagC);
        }

        private void SetFlag(int i, int marker)
        {
            if (!MapLayout.FindMarker(marker, out float fx, out float fz)) return;
            // A hand-edited or imported code could put a flag inside a wall;
            // keep the default point rather than making it uncapturable.
            if (Blocked(fx, fz, 0.5f)) return;
            var pt = Points[i];
            pt.X = fx; pt.Z = fz;
            Points[i] = pt;
        }

        /// <summary>Team deathmatch score = that team's total kills.</summary>
        public int Score(Team t)
        {
            int n = 0;
            foreach (var p in Players) if (p.Team == t) n += p.Kills;
            return n;
        }

        /* ---------------- Domination ---------------- */

        /// <summary>One control flag. Owner is 255 while neutral. Progress
        /// runs 0..1 toward <see cref="Capturing"/> and is reset when a flag
        /// flips; contested flags neither gain nor lose.</summary>
        public struct CapturePoint
        {
            public float X, Z;
            public byte Owner;
            public float Progress;
            public byte Capturing;   // 0 Alpha, 1 Bravo, 255 none
            public bool Contested;
        }

        public readonly CapturePoint[] Points =
        {
            new CapturePoint { X = Rules.DomPointAX, Z = Rules.DomPointAZ,
                               Owner = 255, Capturing = 255 },
            new CapturePoint { X = Rules.DomPointBX, Z = Rules.DomPointBZ,
                               Owner = 255, Capturing = 255 },
            new CapturePoint { X = Rules.DomPointCX, Z = Rules.DomPointCZ,
                               Owner = 255, Capturing = 255 },
        };

        private float _domA, _domB;
        public int DomScoreA => (int)_domA;
        public int DomScoreB => (int)_domB;

        /// <summary>Capture-point control tick: presence flips neutral flags,
        /// enemies stall/roll back an owned flag, and every held flag pays
        /// score once per second.</summary>
        private void TickDomination(float dt)
        {
            for (int i = 0; i < Points.Length; i++)
            {
                var pt = Points[i];
                int ca = 0, cb = 0;
                foreach (var p in Players)
                {
                    if (!p.Connected || !p.Alive || p.Downed) continue;
                    float dx = p.X - pt.X, dz = p.Z - pt.Z;
                    if (dx * dx + dz * dz > Rules.DomCaptureRadiusSq) continue;
                    if (p.Team == Team.Alpha) ca++; else cb++;
                }

                pt.Contested = ca > 0 && cb > 0;
                int press = ca > cb ? 0 : cb > ca ? 1 : -1;

                if (press < 0)
                {
                    // Empty or fully contested: capture meter bleeds off.
                    pt.Progress = Math.Max(0f, pt.Progress - dt * 0.6f / Rules.DomCaptureSec);
                    if (ca == 0 && cb == 0) pt.Capturing = 255;
                }
                else if (pt.Owner == press)
                {
                    // Held by the pressing team — clear any enemy progress.
                    pt.Progress = Math.Max(0f, pt.Progress - dt * 1.5f / Rules.DomCaptureSec);
                    if (pt.Progress <= 0f) pt.Capturing = 255;
                }
                else
                {
                    if (pt.Capturing != press) { pt.Capturing = (byte)press; pt.Progress = 0f; }
                    int n = Math.Max(ca, cb);
                    // More bodies = faster flip, but one player always works.
                    pt.Progress += dt * (1f + 0.35f * (n - 1)) / Rules.DomCaptureSec;
                    if (pt.Progress >= 1f)
                    {
                        pt.Owner = (byte)press;
                        pt.Progress = 0f;
                        pt.Capturing = 255;
                    }
                }
                Points[i] = pt;
            }

            int ownedA = 0, ownedB = 0;
            foreach (var pt in Points)
            {
                if (pt.Owner == 0) ownedA++;
                else if (pt.Owner == 1) ownedB++;
            }
            _domA += dt * ownedA * Rules.DomScorePerPoint;
            _domB += dt * ownedB * Rules.DomScorePerPoint;
        }

        public bool CanStart => State == GameState.Lobby && (Solo
            ? CountTeam(Team.Alpha) + CountTeam(Team.Bravo) >= 1
            : CountTeam(Team.Alpha) >= 1 && CountTeam(Team.Bravo) >= 1);

        public void StartCountdown()
        {
            if (!CanStart) return;
            State = GameState.Countdown;
            StateTimer = 3f;
        }

        private void BeginMatch()
        {
            uint spawnSeed = Seed;
            var rng = new Prng(spawnSeed ^ 0xBEEF1234u);
            Zone = new ZoneSim(Seed ^ ZoneSeedSalt);
            Vehicles.Clear();
            Pickups.Clear();
            Strikes.Clear();
            UavA = 0f; UavB = 0f;
            ResolveMarkers();
            foreach (var p in Players)
            {
                if (!p.Connected) continue;
                p.ResetForMatch(0f, 0f, p.Team);
                if (Rules.IsRespawnMode(Mode))
                {
                    p.ArmorLevel = 1;
                    p.ArmorHp = Rules.ArmorMaxHp[1];
                    p.GunTier = 0;
                    if (Mode == MatchMode.GunGame)
                        p.Gun1 = WeaponInstance.Create(Rules.GunGameWeapon(0));
                    else
                        p.Gun1 = WeaponInstance.Create(Loadouts.Weapon(p.Loadout));
                    PlaceTdmSpawn(p, rng);
                }
                else PlaceSpawn(p, rng);
            }
            State = GameState.Playing;
            MatchTime = 0f;
            HasWinner = false;
            IsDraw = false;
            StateTimer = 0f;
            _zoneTickAcc = 0f;
            _airdropSeq = 0;
            _nextAirdropAt = Rules.AirdropFirstAt;
            _domA = 0f;
            _domB = 0f;
            for (int i = 0; i < Points.Length; i++)
            {
                var pt = Points[i];
                pt.Owner = 255;
                pt.Progress = 0f;
                pt.Capturing = 255;
                pt.Contested = false;
                Points[i] = pt;
            }
            ResolveCapturePoints();
            if (Mode == MatchMode.Royale) GenerateVehicles();
            OnMatchStart?.Invoke();
        }

        /// <summary>Try to land a spawn near a team's authored spawn pad.
        /// Returns false when the map has no pad for that team or every
        /// sample is blocked / outside the zone, so callers keep their
        /// procedural fallback.</summary>
        private bool TryPadSpawn(Team team, Prng rng, float spread,
            bool mustBeInZone, out float x, out float z)
        {
            bool has = team == Team.Alpha ? _padA : _padB;
            float cx = team == Team.Alpha ? _padAX : _padBX;
            float cz = team == Team.Alpha ? _padAZ : _padBZ;
            x = cx;
            z = cz;
            if (!has) return false;

            const float clear = Rules.PlayerRadius + 0.5f;
            float lim = Rules.MapHalfSize - 5f;
            for (int t = 0; t < 24; t++)
            {
                float tx = Math.Clamp(cx + rng.Range(-spread, spread), -lim, lim);
                float tz = Math.Clamp(cz + rng.Range(-spread, spread), -lim, lim);
                if (Blocked(tx, tz, clear)) continue;
                if (mustBeInZone && !Zone.Contains(tx, tz, 0f)) continue;
                x = tx;
                z = tz;
                return true;
            }
            // The pad itself may be the only clear cell in a walled-in corner.
            if (!Blocked(cx, cz, clear) && (!mustBeInZone || Zone.Contains(cx, cz, 0f)))
                return true;
            return false;
        }

        /// <summary>TDM respawn: fixed team base (Alpha west, Bravo east) with
        /// a small jitter, rejected-sampled clear of geometry. Never depends on
        /// the zone, which does not move in this mode.</summary>
        private void PlaceTdmSpawn(PlayerState p, Prng rng)
        {
            float side = p.Team == Team.Alpha ? -1f : 1f;
            const float clear = Rules.PlayerRadius + 0.5f;
            float x = side * (Rules.MapHalfSize - 16f);
            float z = 0f;
            if (!TryPadSpawn(p.Team, rng, 3.5f, false, out x, out z))
            {
                for (int t = 0; t < 40; t++)
                {
                    x = side * (Rules.MapHalfSize - 16f) + rng.Range(-7f, 7f);
                    z = rng.Range(-16f, 16f);
                    x = Math.Clamp(x, -Rules.MapHalfSize + 5f, Rules.MapHalfSize - 5f);
                    z = Math.Clamp(z, -Rules.MapHalfSize + 5f, Rules.MapHalfSize - 5f);
                    if (!Blocked(x, z, clear)) break;
                }
            }
            p.X = x;
            p.Z = z;
            p.Y = 0f;
            p.Yaw = p.Team == Team.Alpha ? 90f : -90f;
        }

        /// <summary>Put a player inside the current zone, on their team's side
        /// of the map (Alpha west, Bravo east). Always inside the zone — even
        /// late-game when the circle is small — so respawns are not instant
        /// zone damage. NEVER inside a solid: a capsule spawned embedded in
        /// geometry is ejected downward through the floor by the Character
        /// controller, falls, and the y&lt;−5 rescue drops it back into the
        /// same hole — an endless sink loop.</summary>
        private void PlaceSpawn(PlayerState p, Prng rng)
        {
            // An authored spawn pad wins when it is clear and inside the zone;
            // otherwise fall through to the procedural team-side search.
            if (TryPadSpawn(p.Team, rng, 3f, true, out float padX, out float padZ))
            {
                p.X = padX;
                p.Z = padZ;
                p.Y = 0f;
                return;
            }

            float side = p.Team == Team.Alpha ? -1f : 1f;
            float spread = Math.Min(Rules.MapHalfSize - 16f, Zone.Radius * 0.75f);
            const float clear = Rules.PlayerRadius + 0.5f;
            float x = Zone.CenterX, z = Zone.CenterZ;
            bool placed = false;

            // Team-side samples first — each must clear the solids as well
            // as the zone edge (buildings/crates cover ~15% of the map).
            for (int t = 0; t < 24 && !placed; t++)
            {
                x = Zone.CenterX + side * spread + rng.Range(-5f, 5f);
                z = Zone.CenterZ + rng.Range(-spread * 0.55f, spread * 0.55f);
                x = Math.Clamp(x, -Rules.MapHalfSize + 6f, Rules.MapHalfSize - 6f);
                z = Math.Clamp(z, -Rules.MapHalfSize + 6f, Rules.MapHalfSize - 6f);
                placed = Zone.Contains(x, z, -3f) && !Blocked(x, z, clear);
            }

            // Fallback (tiny late-game circle, or an unlucky patch of map):
            // ring-scan outward from the zone centre — the centre itself is
            // the 18×18 platform, so rings start past it — taking the first
            // clear spot, preferring one still inside the circle.
            float fbX = 0f, fbZ = 0f;
            bool haveFallback = false;
            for (float r = 4f; r <= Rules.MapHalfSize - 6f && !placed; r += 2f)
            {
                for (int i = 0; i < 16 && !placed; i++)
                {
                    float a = rng.Range(0f, (float)(Math.PI * 2.0));
                    x = Zone.CenterX + (float)Math.Cos(a) * r;
                    z = Zone.CenterZ + (float)Math.Sin(a) * r;
                    x = Math.Clamp(x, -Rules.MapHalfSize + 6f, Rules.MapHalfSize - 6f);
                    z = Math.Clamp(z, -Rules.MapHalfSize + 6f, Rules.MapHalfSize - 6f);
                    if (Blocked(x, z, clear)) continue;
                    if (Zone.Contains(x, z)) { placed = true; break; }
                    if (!haveFallback) { fbX = x; fbZ = z; haveFallback = true; }
                }
                // Past the circle no in-zone spot can appear any more.
                if (r > Zone.Radius + 2f && haveFallback) break;
            }
            if (!placed && haveFallback) { x = fbX; z = fbZ; }

            p.X = x;
            p.Z = z;
            p.Y = 0f;
        }

        /* ---------------- per-tick update ---------------- */

        public void Tick(float dt)
        {
            switch (State)
            {
                case GameState.Countdown:
                    StateTimer -= dt;
                    if (StateTimer <= 0f) BeginMatch();
                    break;

                case GameState.Playing:
                    TickPlaying(dt);
                    break;

                case GameState.Finished:
                    StateTimer -= dt;
                    if (StateTimer <= 0f) BackToLobby();
                    break;
            }
        }

        private void TickPlaying(float dt)
        {
            MatchTime += dt;

            // UAV intel burns down in real match time (the value syncs to
            // clients through the snapshot so their minimap agrees).
            if (UavA > 0f) UavA = Math.Max(0f, UavA - dt);
            if (UavB > 0f) UavB = Math.Max(0f, UavB - dt);

            // Airdrops: host-scheduled crates parachuting into the zone.
            // (Clients only run Zone.Tick + TickPickups — they learn about
            // crates from the AirdropSpawned/landed events.)
            if (Mode == MatchMode.Royale && MatchTime >= _nextAirdropAt)
            {
                _nextAirdropAt = MatchTime + Rules.AirdropInterval;
                SpawnAirdrop();
            }

            // Zone — battle royale only. The respawn modes keep the circle
            // static and harmless so the arena is the whole play space.
            bool zoneDamageTick = false;
            if (Mode == MatchMode.Royale)
            {
                Zone.Tick(dt);
                _zoneTickAcc += dt;
                zoneDamageTick = _zoneTickAcc >= Rules.ZoneTick;
                if (zoneDamageTick) _zoneTickAcc -= Rules.ZoneTick;
            }

            foreach (var p in Players)
            {
                if (!p.Connected) continue;

                // Timers
                if (p.FireCooldown > 0f) p.FireCooldown -= dt;
                if (p.SpawnProtect > 0f) p.SpawnProtect -= dt;
                if (p.AbilityCd > 0f) p.AbilityCd -= dt;
                if (p.AbilityT > 0f) p.AbilityT -= dt;
                if (p.ReloadTimer > 0f)
                {
                    p.ReloadTimer -= dt;
                    if (p.ReloadTimer <= 0f) FinishReload(p);
                }

                if (!p.Alive)
                {
                    p.RespawnTimer -= dt;
                    if (p.RespawnTimer <= 0f) Respawn(p);
                    continue;
                }

                // DBNO: bleed out while downed; the zone finishes a downed
                // player instantly (any damage while downed is lethal).
                if (p.Downed)
                {
                    p.BleedLeft -= dt;
                    if (p.BleedLeft <= 0f)
                    {
                        var knocker = p.KnockedBy >= 0 ? Find(p.KnockedBy) : null;
                        if (knocker != null && (!knocker.Connected || knocker.Team == p.Team))
                            knocker = null;
                        Kill(p, knocker); // bleed-out credits the knocker
                        continue;
                    }
                    if (zoneDamageTick && Zone.NeedsDamage(p.X, p.Z))
                        ApplyDamage(p, null, Rules.ZoneDamagePerSec * Rules.ZoneTick,
                            ignoreShield: true, useArmor: false);
                    continue;
                }

                // Revive channel: stay in contact with a downed teammate until
                // the bar fills; moving, taking damage or separation breaks it.
                if (p.ReviveTargetId >= 0)
                {
                    var t = Find(p.ReviveTargetId);
                    bool ok = t != null && t.Downed && t.Connected && t.Team == p.Team
                        && !p.Moving
                        && (t.RevivingById == -1 || t.RevivingById == p.Id);
                    if (ok)
                    {
                        float rx = p.X - t.X, ry = p.Y - t.Y, rz = p.Z - t.Z;
                        ok = rx * rx + ry * ry + rz * rz <= Rules.ReviveRangeSq;
                    }
                    if (!ok) StopRevive(p);
                    else
                    {
                        t.RevivingById = p.Id;
                        t.ReviveProgress += dt;
                        if (t.ReviveProgress >= Rules.ReviveChannel) Revive(t, p);
                    }
                }

                // Medkit channel — moving cancels it (damage cancels in
                // ApplyDamage), completion heals.
                if (p.MedkitTimer > 0f)
                {
                    if (p.Moving)
                    {
                        p.MedkitTimer = 0f;
                    }
                    else
                    {
                        p.MedkitTimer -= dt;
                        if (p.MedkitTimer <= 0f)
                        {
                            float before = p.Hp;
                            p.Hp = Math.Min(Rules.PlayerMaxHp, p.Hp + Rules.MedkitHeal);
                            OnHeal?.Invoke(p, p.Hp - before);
                        }
                    }
                }

                // Zone damage (burns armor-free: the zone ignores vests).
                if (zoneDamageTick && Zone.NeedsDamage(p.X, p.Z))
                {
                    ApplyDamage(p, null, Rules.ZoneDamagePerSec * Rules.ZoneTick,
                        ignoreShield: true, useArmor: false);
                }
            }

            TickGrenades(dt);
            TickVehicles(dt);
            TickStrikes();
            if (Mode == MatchMode.Domination) TickDomination(dt);

            // Win checks
            int alphaAlive = AliveTeam(Team.Alpha);
            int bravoAlive = AliveTeam(Team.Bravo);
            bool alphaConnected = CountTeam(Team.Alpha) > 0;
            bool bravoConnected = CountTeam(Team.Bravo) > 0;

            if (State == GameState.Playing) // may have changed via elimination
            {
                if (Mode == MatchMode.Tdm)
                {
                    int sa = Score(Team.Alpha), sb = Score(Team.Bravo);
                    int target = EffectiveScoreLimit;
                    if (sa >= target && sa > sb)
                        EndMatch(Team.Alpha, EndReason.ScoreLimit);
                    else if (sb >= target && sb > sa)
                        EndMatch(Team.Bravo, EndReason.ScoreLimit);
                    else if (MatchTime >= EffectiveTimeLimit)
                    {
                        if (sa == sb) EndDraw();
                        else EndMatch(sa > sb ? Team.Alpha : Team.Bravo,
                            EndReason.TimeLimit);
                    }
                }
                else if (Mode == MatchMode.Domination)
                {
                    int target = EffectiveScoreLimit;
                    if (DomScoreA >= target && DomScoreA > DomScoreB)
                        EndMatch(Team.Alpha, EndReason.ScoreLimit);
                    else if (DomScoreB >= target && DomScoreB > DomScoreA)
                        EndMatch(Team.Bravo, EndReason.ScoreLimit);
                    else if (MatchTime >= EffectiveTimeLimit)
                    {
                        if (DomScoreA == DomScoreB) EndDraw();
                        else EndMatch(DomScoreA > DomScoreB ? Team.Alpha : Team.Bravo,
                            EndReason.TimeLimit);
                    }
                }
                else if (Mode == MatchMode.GunGame)
                {
                    if (MatchTime >= EffectiveTimeLimit)
                    {
                        int sa = Score(Team.Alpha), sb = Score(Team.Bravo);
                        if (sa == sb) EndDraw();
                        else EndMatch(sa > sb ? Team.Alpha : Team.Bravo,
                            EndReason.TimeLimit);
                    }
                }
                else if (alphaConnected && bravoConnected)
                {
                    if (alphaAlive == 0 && bravoAlive == 0)
                        EndDraw(); // zone killed both in the same tick
                    else if (alphaAlive == 0)
                        EndMatch(Team.Bravo, EndReason.Elimination);
                    else if (bravoAlive == 0)
                        EndMatch(Team.Alpha, EndReason.Elimination);
                    else if (MatchTime >= EffectiveTimeLimit)
                    {
                        // Time! Most alive wins; tie → fewer total deaths wins; else draw→Alpha.
                        Team w = alphaAlive > bravoAlive ? Team.Alpha
                               : bravoAlive > alphaAlive ? Team.Bravo
                               : TiebreakByDeaths();
                        EndMatch(w, EndReason.ZoneTime);
                    }
                    else if (Zone.Done)
                    {
                        // Zone fully closed: whoever survives longer wins via
                        // zone damage eventually — but stop stalemates after a grace.
                        if (MatchTime >= EffectiveTimeLimit)
                            EndMatch(TiebreakByDeaths(), EndReason.ZoneTime);
                    }
                }
            }
        }

        private Team TiebreakByDeaths()
        {
            int ad = 0, bd = 0;
            foreach (var p in Players)
            {
                if (p.Team == Team.Alpha) ad += p.Deaths;
                else bd += p.Deaths;
            }
            // Fewer deaths = better. Equal → Alpha (deterministic).
            if (bd < ad) return Team.Bravo;
            return Team.Alpha;
        }

        /// <summary>End the match immediately (e.g. a team quit mid-game).</summary>
        public void Forfeit(Team winner) => EndMatch(winner, EndReason.Elimination);

        /// <summary>Public route to the private BackToLobby: used by the
        /// host's results screen (PLAY AGAIN) to reset for the next round.</summary>
        public void ReturnToLobby() => BackToLobby();

        public void EndMatch(Team winner, EndReason reason)
        {
            if (State != GameState.Playing) return;
            State = GameState.Finished;
            StateTimer = 6f;
            Winner = winner;
            Reason = reason;
            HasWinner = true;
            IsDraw = false;
            OnMatchEnd?.Invoke(winner, reason);
        }

        private void EndDraw()
        {
            if (State != GameState.Playing) return;
            State = GameState.Finished;
            StateTimer = 6f;
            HasWinner = false;
            IsDraw = true;
            Reason = EndReason.Elimination;
            // Notify with a placeholder team; listeners must check IsDraw.
            OnMatchEnd?.Invoke(default, Reason);
        }

        private void BackToLobby()
        {
            State = GameState.Lobby;
            HasWinner = false;
            IsDraw = false;
            StateTimer = 0f;
            foreach (var p in Players)
            {
                p.Ready = false;
                p.Alive = true;
                p.Hp = Rules.PlayerMaxHp;
                p.ClearDowned();
                p.ClearVehicle();
            }
            foreach (var v in Vehicles)
            {
                v.Active = true;
                v.Hp = Rules.VehicleHp;
                v.Speed = 0f;
                v.Steer = 0f;
                v.Throttle = 0f;
                for (int i = 0; i < v.Occupants.Length; i++) v.Occupants[i] = -1;
            }
            Zone = new ZoneSim(Seed);
        }

        /* ---------------- damage / death / respawn ---------------- */

        public bool ApplyDamage(PlayerState victim, PlayerState attacker,
            float amount, bool ignoreShield = false, bool useArmor = true)
        {
            if (State != GameState.Playing) return false;
            if (victim == null || !victim.Alive || !victim.Connected) return false;
            if (victim.SpawnProtect > 0f && !ignoreShield) return false;
            if (attacker != null && attacker.Id == victim.Id) return false;
            if (attacker != null && attacker.Team == victim.Team) return false; // no friendly fire

            // Vest soaks a slice of the hit until its durability runs out.
            if (useArmor && victim.ArmorHp > 0f)
            {
                float absorb = Math.Min(victim.ArmorHp, amount * Rules.ArmorAbsorbFrac);
                victim.ArmorHp -= absorb;
                amount -= absorb;
                if (victim.ArmorHp <= 0f)
                {
                    victim.ArmorHp = 0f;
                    victim.ArmorLevel = 0;
                    OnArmorBroke?.Invoke(victim);
                }
            }

            float applied = Math.Min(amount, victim.Hp);
            victim.Hp -= applied;
            if (attacker != null) attacker.DamageDealt += applied;
            if (applied > 0f)
            {
                victim.MedkitTimer = 0f;   // damage cancels healing
                if (victim.ReviveTargetId >= 0) StopRevive(victim); // ...and reviving
            }
            OnDamage?.Invoke(victim, attacker, applied);

            if (victim.Hp <= 0f)
            {
                if (Rules.IsRespawnMode(Mode))
                    Kill(victim, attacker);          // no DBNO in respawn modes
                else if (victim.Downed)
                    Kill(victim, attacker);          // any damage while downed = out
                else if (attacker != null)
                    KnockDown(victim, attacker);    // player damage → DBNO knockdown
                else
                    Kill(victim, attacker);          // zone/environment = out
            }
            return true;
        }

        /// <summary>Lethal player damage puts the victim on their knees
        /// instead of eliminating them — they bleed out unless a teammate
        /// revives them within <see cref="Rules.KnockBleedSec"/>.</summary>
        private void KnockDown(PlayerState victim, PlayerState attacker)
        {
            victim.ClearDowned(); // wipes any stale revive/bleed fields
            victim.Hp = 0f;
            victim.Downed = true;
            victim.BleedLeft = Rules.KnockBleedSec;
            victim.KnockedBy = attacker?.Id ?? -1;
            victim.ReloadTimer = 0f;
            victim.MedkitTimer = 0f;
            victim.FireCooldown = 0f;
            OnDowned?.Invoke(victim, attacker);
        }

        private void Kill(PlayerState victim, PlayerState killer)
        {
            if (victim.InVehicle) ExitVehicle(victim); // a corpse doesn't drive
            victim.Hp = 0f;
            victim.Alive = false;
            victim.Deaths++;
            victim.RespawnTimer = Mode == MatchMode.Tdm ? Rules.TdmRespawnSec
                : Mode == MatchMode.GunGame ? Rules.GunGameRespawnSec
                : Mode == MatchMode.Domination ? Rules.DomRespawnSec
                : 3f;
            victim.ReloadTimer = 0f;
            victim.MedkitTimer = 0f;
            victim.ClearDowned();
            // Killstreaks are per life: any death (enemy, bleed-out, zone)
            // wipes the progress and the used-this-life mask.
            victim.StreakKills = 0;
            victim.StreakUsed = 0;
            if (killer != null && killer.Id != victim.Id)
            {
                killer.Kills++;
                if (Mode != MatchMode.GunGame && killer.StreakKills < 255)
                    killer.StreakKills++;
                killer.Credits += Rules.KillCredit; // kill → credit → shop
                if (Mode == MatchMode.GunGame)
                {
                    // Ladder promotion: a pistol kill at the top ends it.
                    if (killer.GunTier >= Rules.GunGameSteps - 1)
                        EndMatch(killer.Team, EndReason.ScoreLimit);
                    else
                    {
                        killer.GunTier++;
                        killer.Gun1 = WeaponInstance.Create(
                            Rules.GunGameWeapon(killer.GunTier));
                        killer.Gun2 = WeaponInstance.Empty();
                        killer.ActiveSlot = 0;
                    }
                }
                else if (Rules.IsRespawnMode(Mode))
                {
                    // CODM-style resupply: a kill tops the mag and floors the
                    // reserve, so a surviving streak never ends holding an
                    // empty rifle (these modes have no ground loot to refresh from).
                    var g = killer.CurGun;
                    if (g != null && g.Base != WeaponId.None)
                    {
                        g.Mag = g.MagSize;
                        g.Reserve = Math.Max(g.Reserve, 90);
                    }
                }
            }
            OnKill?.Invoke(victim, killer);
        }

        private void Respawn(PlayerState p)
        {
            var rng = new Prng((uint)(Seed ^ (uint)(p.Id * 7919 + PhaseSeed())));
            bool respawnMode = Rules.IsRespawnMode(Mode);
            if (respawnMode)
            {
                PlaceTdmSpawn(p, rng);
                p.Gun1 = WeaponInstance.Create(
                    Mode == MatchMode.GunGame
                        ? Rules.GunGameWeapon(p.GunTier)
                        : Loadouts.Weapon(p.Loadout));
                p.Gun2 = WeaponInstance.Empty();
                p.ActiveSlot = 0;
                p.ArmorLevel = 1;
                p.ArmorHp = Rules.ArmorMaxHp[1];
                p.HelmetLevel = 0;
                p.Grenades = 0;
                p.Medkits = 0;
                p.Credits = 0;
            }
            else PlaceSpawn(p, rng);
            p.Hp = Rules.PlayerMaxHp;
            p.Alive = true;
            p.SpawnProtect = respawnMode
                ? Rules.DomSpawnProtectSec : Rules.RespawnProtectSec;
            // Inventory survives a practice respawn — you keep what you looted.
            p.ReloadTimer = 0f;
            p.MedkitTimer = 0f;
            p.VelY = 0f;
            OnRespawn?.Invoke(p);
        }

        private int PhaseSeed() => Zone?.Phase ?? 0;

        /* ---------------- weapons ---------------- */

        /// <summary>Host-side fire validation: rate limit + ammo, then let the
        /// client's hit report through <see cref="ApplyHit"/>.</summary>
        public bool CanFire(PlayerState p)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false; // no shooting from a moving hull
            if (p.FireCooldown > 0f || p.ReloadTimer > 0f) return false;
            return p.Ammo > 0;
        }

        /// <summary>Called after a successful shot: consumes ammo, sets cooldown.
        /// Returns false if the shot should be rejected (out of ammo).</summary>
        public bool ConsumeShot(PlayerState p)
        {
            if (!CanFire(p)) return false;
            var g = p.CurGun;
            g.Mag--;
            p.FireCooldown = g.FireInterval;
            if (g.Mag == 0 && g.Reserve > 0) StartReload(p);
            return true;
        }

        public bool StartReload(PlayerState p)
        {
            if (p == null || p.Downed) return false;
            var g = p.CurGun;
            if (p.ReloadTimer > 0f || g.Mag >= g.MagSize) return false;
            if (g.Reserve <= 0) return false;
            p.ReloadTimer = g.ReloadTime;
            return true;
        }

        private void FinishReload(PlayerState p)
        {
            var g = p.CurGun;
            int need = g.MagSize - g.Mag;
            int take = Math.Min(need, g.Reserve);
            g.Mag += take;
            g.Reserve -= take;
            p.ReloadTimer = 0f;
        }

        /// <summary>Swap between the two weapon slots (CODM-style).</summary>
        public bool SwitchSlot(PlayerState p, byte slot)
        {
            if (p == null || !p.Alive || p.Downed || slot >= Rules.WeaponSlotCount) return false;
            var g = slot == 0 ? p.Gun1 : p.Gun2;
            if (g == null || g.Base == WeaponId.None) return false; // empty slot
            if (p.ActiveSlot == slot) return false;
            p.ActiveSlot = slot;
            p.ReloadTimer = 0f;
            p.MedkitTimer = 0f; // swapping cancels the heal channel
            return true;
        }

        /// <summary>Server validates a client's shot hit report: distance and
        /// line-of-sight are the client's responsibility for now (LAN trust);
        /// we re-check range, headshots and friendly fire here.</summary>
        public bool ApplyHit(PlayerState shooter, int victimId, float distance,
            bool headshot, int pellets = 1)
        {
            if (shooter == null || !shooter.Alive || shooter.Downed) return false;
            // Breacher OVERCHARGE: ×damage for the active window (hulls too).
            float boost = shooter.AbilityT > 0f
                && shooter.ClassId == (byte)PlayerClass.Breacher
                ? Rules.OverchargeMult : 1f;
            // The client reports distance and pellet count, so neither may be
            // trusted: a modded packet could claim 60 pellets at 0 m and one
            // tap a squad. Everything is clamped to the gun actually in hand,
            // which the host owns.
            var held = shooter.CurGun;
            if (distance < 0f) distance = 0f;
            if (pellets > held.Def.Pellets) pellets = held.Def.Pellets;
            if (pellets < 1) pellets = 1;
            // Hulls share the hit-id space as negative ids (see Rules).
            int vehId = Rules.VehicleIdFromHit(victimId);
            if (vehId >= 0)
            {
                var veh = FindVehicle(vehId);
                if (veh == null || distance > held.Range * 1.25f) return false;
                return DamageVehicle(veh, held.Damage * pellets * boost, shooter);
            }
            var victim = Find(victimId);
            if (victim == null || !victim.Alive) return false;
            var gun = held;
            if (distance > gun.Range * 1.25f) return false; // generous lag slack

            float dmg = gun.Damage * pellets * (headshot ? 2f : 1f) * boost;
            if (headshot && victim.HelmetLevel > 0)
                dmg *= 1f - Rules.HelmetHeadshotReduction * victim.HelmetLevel;
            return ApplyDamage(victim, shooter, dmg);
        }

        /* ---------------- grenades / medkits ---------------- */

        /// <summary>Throw the player's next grenade along a direction
        /// (host-simulated: gravity, bounces, fuse, radius damage).</summary>
        public bool ThrowGrenade(PlayerState p, float dx, float dy, float dz)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false;
            if (p.Grenades <= 0) return false;
            float len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 0.1f) return false;
            dx /= len; dy /= len; dz /= len;

            p.Grenades--;
            var g = new GrenadeEntity
            {
                Id = _nextGrenadeId++,
                OwnerId = p.Id,
                X = p.X, Y = p.Y + 1.4f, Z = p.Z,
                VX = dx * Rules.GrenadeSpeed,
                VY = dy * Rules.GrenadeSpeed + Rules.GrenadeUpBias,
                VZ = dz * Rules.GrenadeSpeed,
                Fuse = Rules.GrenadeFuse,
            };
            Grenades.Add(g);
            OnGrenadeThrown?.Invoke(p, g);
            return true;
        }

        /// <summary>Start channeling a medkit (movement cancels, damage
        /// cancels, completion heals).</summary>
        public bool UseMedkit(PlayerState p)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false;
            if (p.ReviveTargetId >= 0) return false; // channels don't stack
            if (p.Medkits <= 0 || p.MedkitTimer > 0f || p.Hp >= Rules.PlayerMaxHp) return false;
            p.Medkits--;
            p.MedkitTimer = Rules.MedkitChannel;
            return true;
        }

        /// <summary>Call a killstreak (v1.20). Host-authoritative: validates
        /// the life's kill count and used mask, applies the effect and fires
        /// <see cref="OnStreakUsed"/>. The airstrike target is clamped to
        /// range and the arena so a client cannot shell the outfield.</summary>
        public bool UseStreak(PlayerState p, int idx, float tx, float tz)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed)
                return false;
            if (Mode == MatchMode.GunGame) return false;
            if (!Streaks.Ready(idx, p.StreakKills, p.StreakUsed)) return false;
            p.StreakUsed |= (byte)(1 << idx);

            if (idx == Streaks.Uav)
            {
                if (p.Team == Team.Alpha) UavA = Math.Max(UavA, Streaks.UavSeconds);
                else if (p.Team == Team.Bravo) UavB = Math.Max(UavB, Streaks.UavSeconds);
                else return false;
            }
            else if (idx == Streaks.Supply)
            {
                var g = p.CurGun;
                if (g != null && g.Base != WeaponId.None)
                {
                    g.Mag = g.MagSize;
                    g.Reserve = Math.Max(g.Reserve, g.MagSize * 3);
                }
                p.ArmorLevel = Math.Max(p.ArmorLevel, 1);
                p.ArmorHp = Rules.ArmorMaxHp[p.ArmorLevel];
                p.Grenades = Math.Max(p.Grenades, 2);
            }
            else if (idx == Streaks.Strike)
            {
                float dx = tx - p.X, dz = tz - p.Z;
                float d2 = dx * dx + dz * dz;
                float max = Streaks.StrikeMaxRange;
                if (d2 > max * max && d2 > 0.001f)
                {
                    float d = (float)Math.Sqrt(d2);
                    tx = p.X + dx / d * max;
                    tz = p.Z + dz / d * max;
                }
                float lim = Rules.MapHalfSize - 2f;
                tx = Math.Max(-lim, Math.Min(lim, tx));
                tz = Math.Max(-lim, Math.Min(lim, tz));
                Strikes.Add(new StrikeEntity
                {
                    Owner = p,
                    X = tx, Z = tz,
                    Start = MatchTime + Streaks.StrikeDelay,
                });
            }
            else return false;

            OnStreakUsed?.Invoke(p, idx, tx, tz);
            return true;
        }

        /// <summary>Run the scheduled airstrikes: one bomb every
        /// <see cref="Streaks.StrikeStep"/> seconds, walking the line.</summary>
        private void TickStrikes()
        {
            for (int i = Strikes.Count - 1; i >= 0; i--)
            {
                var s = Strikes[i];
                while (s.Done < Streaks.StrikeBombs
                       && MatchTime >= s.Start + s.Done * Streaks.StrikeStep)
                {
                    float off = (s.Done - (Streaks.StrikeBombs - 1) * 0.5f)
                                * Streaks.StrikeSpacing;
                    StrikeBoom(s.X + off, s.Z, s.Owner);
                    s.Done++;
                }
                if (s.Done >= Streaks.StrikeBombs) Strikes.RemoveAt(i);
            }
        }

        private void StrikeBoom(float x, float z, PlayerState owner)
        {
            OnStrikeBoom?.Invoke(x, z);
            float r2 = Streaks.StrikeRadius * Streaks.StrikeRadius;
            foreach (var p in Players)
            {
                if (!p.Alive || p.Downed || p.InVehicle) continue;
                float dx = p.X - x, dz = p.Z - z;
                if (dx * dx + dz * dz > r2) continue;
                ApplyDamage(p, owner, Streaks.StrikeDamage);
            }
        }

        /// <summary>Activate the player's class ability. Host-authoritative:
        /// validates state, life, mount and cooldown first, then applies the
        /// class effect and fires OnAbilityUsed (wire event + feedback).
        /// The duration-based effects (Scout/Breacher/Sprinter) simply read
        /// AbilityT off snapshots — only the Medic heals here.</summary>
        public bool UseAbility(PlayerState p)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false; // no abilities from a seat
            if (p.AbilityCd > 0f) return false;
            var def = Rules.Classes[p.ClassId];
            p.AbilityCd = def.Cooldown;
            p.AbilityT = def.Duration;

            if (p.ClassId == (byte)PlayerClass.Medic)
            {
                float before = p.Hp;
                p.Hp = Math.Min(Rules.PlayerMaxHp, p.Hp + Rules.AbilityHealSelf);
                if (p.Hp > before) OnHeal?.Invoke(p, p.Hp - before);

                foreach (var q in Players)
                {
                    if (q.Team != p.Team || q.Id == p.Id) continue;
                    if (!q.Alive || q.Downed || q.Hp >= Rules.PlayerMaxHp) continue;
                    float dx = q.X - p.X, dz = q.Z - p.Z;
                    if (dx * dx + dz * dz > Rules.AbilityHealRangeSq) continue;
                    float hb = q.Hp;
                    q.Hp = Math.Min(Rules.PlayerMaxHp, q.Hp + Rules.AbilityHealTeam);
                    OnHeal?.Invoke(q, q.Hp - hb);
                }
            }

            OnAbilityUsed?.Invoke(p, p.ClassId);
            return true;
        }

        /* ---------------- DBNO revives ---------------- */

        /// <summary>Start channeling a revive on a downed teammate. One
        /// rescuer per target; contact is re-validated every tick (moving,
        /// damage or separation breaks it and resets the progress).</summary>
        public bool TryRevive(PlayerState rescuer, int targetId)
        {
            if (State != GameState.Playing || rescuer == null || !rescuer.Alive || rescuer.Downed)
                return false;
            if (rescuer.InVehicle) return false; // can't reach a body from a seat
            if (rescuer.ReviveTargetId >= 0) return false; // already channeling
            var t = Find(targetId);
            if (t == null || !t.Downed || !t.Connected || t.Team != rescuer.Team) return false;

            // Another rescuer's claim is only live while their channel is;
            // a disconnected player leaves a stale claim we can reclaim.
            if (t.RevivingById >= 0)
            {
                var cur = Find(t.RevivingById);
                if (cur != null && cur.Connected && cur.ReviveTargetId == t.Id)
                    return false;
                t.RevivingById = -1;
                t.ReviveProgress = 0f;
            }

            float dx = rescuer.X - t.X, dy = rescuer.Y - t.Y, dz = rescuer.Z - t.Z;
            if (dx * dx + dy * dy + dz * dz > Rules.ReviveRangeSq) return false;

            rescuer.ReviveTargetId = t.Id;
            rescuer.MedkitTimer = 0f; // revive replaces the heal channel
            t.RevivingById = rescuer.Id;
            t.ReviveProgress = 0f;
            OnReviveChannel?.Invoke(rescuer, t.Id, true);
            return true;
        }

        /// <summary>Stop the rescuer's channel (explicit cancel). Progress on
        /// the target resets — contact must be re-established from zero.</summary>
        public void CancelRevive(PlayerState rescuer)
        {
            if (rescuer != null && rescuer.ReviveTargetId >= 0) StopRevive(rescuer);
        }

        /// <summary>Drop the channel and notify. Target may be null when the
        /// downed player disconnected mid-revive.</summary>
        private void StopRevive(PlayerState rescuer)
        {
            int targetId = rescuer.ReviveTargetId;
            if (targetId < 0) return;
            var t = Find(targetId);
            if (t != null && t.RevivingById == rescuer.Id)
            {
                t.RevivingById = -1;
                t.ReviveProgress = 0f;
            }
            rescuer.ReviveTargetId = -1;
            OnReviveChannel?.Invoke(rescuer, targetId, false);
        }

        /// <summary>Channel complete: the target is back on their feet with a
        /// chunk of health (CODM-style partial revive).</summary>
        private void Revive(PlayerState target, PlayerState rescuer)
        {
            target.ClearDowned();
            target.Hp = Math.Min(Rules.PlayerMaxHp, Rules.ReviveHp);
            target.VelY = 0f;
            rescuer.ReviveTargetId = -1;
            OnRevived?.Invoke(target, rescuer);
        }

        private void TickGrenades(float dt)
        {
            for (int i = Grenades.Count - 1; i >= 0; i--)
            {
                var g = Grenades[i];
                g.Fuse -= dt;

                g.VY -= Rules.Gravity * dt;
                float px = g.X, py = g.Y, pz = g.Z;
                float nx = g.X + g.VX * dt;
                float ny = g.Y + g.VY * dt;
                float nz = g.Z + g.VZ * dt;

                // Ground bounce.
                if (ny <= 0.1f)
                {
                    ny = 0.1f;
                    if (g.VY < 0f) g.VY = -g.VY * Rules.GrenadeBounceDamp;
                    g.VX *= 0.7f; g.VZ *= 0.7f;
                    if (Math.Abs(g.VY) < 1.2f) g.VY = 0f;
                }

                // Map bounds.
                float lim = Rules.MapHalfSize - 0.5f;
                if (nx > lim || nx < -lim)
                { nx = Math.Max(-lim, Math.Min(lim, nx)); g.VX = -g.VX * 0.4f; }
                if (nz > lim || nz < -lim)
                { nz = Math.Max(-lim, Math.Min(lim, nz)); g.VZ = -g.VZ * 0.4f; }

                // Solids: land on top faces, bounce off sides.
                foreach (var s in Solids)
                {
                    bool inside = nx > s.MinX - 0.12f && nx < s.MaxX + 0.12f &&
                                  nz > s.MinZ - 0.12f && nz < s.MaxZ + 0.12f;
                    if (!inside) continue;

                    if (py >= s.Top && ny < s.Top)
                    {
                        // Crossed the top face downward → land on it.
                        ny = s.Top;
                        if (g.VY < 0f) g.VY = -g.VY * Rules.GrenadeBounceDamp;
                        g.VX *= 0.7f; g.VZ *= 0.7f;
                        if (Math.Abs(g.VY) < 1.2f) g.VY = 0f;
                        break;
                    }
                    if (ny < s.Top && py < s.Top)
                    {
                        // Inside the box → bounce back the way it came.
                        bool wasOutsideX = px < s.MinX - 0.12f || px > s.MaxX + 0.12f;
                        if (wasOutsideX) { nx = px; g.VX = -g.VX * Rules.GrenadeBounceDamp; }
                        else { nz = pz; g.VZ = -g.VZ * Rules.GrenadeBounceDamp; }
                        break;
                    }
                }

                g.X = nx; g.Y = ny; g.Z = nz;

                if (g.Fuse <= 0f)
                {
                    Grenades.RemoveAt(i);
                    Explode(g);
                    OnGrenadeExploded?.Invoke(g);
                }
            }
        }

        private void Explode(GrenadeEntity g)
        {
            float r2 = Rules.GrenadeRadius * Rules.GrenadeRadius;
            var owner = Find(g.OwnerId); // null if the thrower disconnected
            foreach (var p in Players)
            {
                if (!p.Connected || !p.Alive) continue;
                float dx = p.X - g.X, dy = (p.Y + 0.9f) - g.Y, dz = p.Z - g.Z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > r2) continue;
                float dist = (float)Math.Sqrt(d2);
                float falloff = 1f - 0.6f * (dist / Rules.GrenadeRadius);
                ApplyDamage(p, owner, Rules.GrenadeDamage * falloff); // FF rules apply
            }
            // Hulls take the same blast (rider stays sealed inside).
            foreach (var v in Vehicles)
            {
                if (!v.Active) continue;
                float dx = v.X - g.X, dz = v.Z - g.Z;
                float d2 = dx * dx + dz * dz;
                if (d2 > r2) continue;
                float dist = (float)Math.Sqrt(d2);
                float falloff = 1f - 0.6f * (dist / Rules.GrenadeRadius);
                DamageVehicle(v, Rules.GrenadeDamage * falloff, owner);
            }
        }

        /* ---------------- pickups / ground loot ---------------- */

        public struct Pickup
        {
            public int Id;
            public float X, Y, Z;
            public LootKind Kind;
            public byte Level;           // armor/helmet level, credit amount
            public WeaponInstance Gun;   // Kind == Weapon
            public bool Active;
            public float RespawnIn;
            public bool Airdrop;         // reserved-id crate: never respawns
            public bool Falling;         // mid-descent: visible but not looted yet
            public float FallT;          // seconds elapsed in the descent
        }

        public readonly List<Pickup> Pickups = new List<Pickup>();

        /// <summary>A buy station: a seeded terminal that serves the fixed
        /// Rules.BuyOffers menu to anyone standing within BuyRange.</summary>
        public struct BuyStation
        {
            public int Id;
            public float X, Z;
        }

        public readonly List<BuyStation> Stations = new List<BuyStation>();

        public void GeneratePickups()
        {
            Pickups.Clear();
            GenerateStations();
            var rng = new Prng(Seed ^ 0x99117733u);
            int id = 0;

            for (int i = 0; i < Rules.HealthPackCount; i++)
                AddLoot(ref id, LootKind.Health, 0, null, rng);
            for (int i = 0; i < Rules.AmmoPackCount; i++)
                AddLoot(ref id, LootKind.Ammo, 0, null, rng);
            for (int i = 0; i < Rules.WeaponPickupCount; i++)
            {
                var wid = (WeaponId)(1 + rng.Range(0, Weapons.RollableCount));
                AddLoot(ref id, LootKind.Weapon, 0, WeaponInstance.Roll(wid, rng), rng);
            }
            for (int i = 0; i < Rules.ArmorPickupCount; i++)
                AddLoot(ref id, LootKind.Armor, (byte)rng.Range(1, Rules.ArmorMaxLevel + 1), null, rng);
            for (int i = 0; i < Rules.HelmetPickupCount; i++)
                AddLoot(ref id, LootKind.Helmet, (byte)rng.Range(1, Rules.HelmetMaxLevel + 1), null, rng);
            for (int i = 0; i < Rules.GrenadePickupCount; i++)
                AddLoot(ref id, LootKind.Grenade, 0, null, rng);
            for (int i = 0; i < Rules.MedkitPickupCount; i++)
                AddLoot(ref id, LootKind.Medkit, 0, null, rng);
            for (int i = 0; i < Rules.CreditPickupCount; i++)
                AddLoot(ref id, LootKind.Credits, (byte)(rng.Range(1, 4) * 25), null, rng);
        }

        /// <summary>Seed the map's buy stations — same rejection-sampling
        /// pattern as vehicles, so both sides (which build the same arena
        /// from the fixed map seed) derive identical, solids-clear spots.</summary>
        private void GenerateStations()
        {
            Stations.Clear();
            var rng = new Prng(Seed ^ 0x57A710u);
            float lim = Rules.MapHalfSize - 8f;
            for (int id = 0; id < Rules.BuyStationCount; id++)
            {
                float x = 0f, z = 0f;
                for (int t = 0; t < 250; t++)
                {
                    rng.InsideCircle(lim, out x, out z);
                    if (!Blocked(x, z, Rules.BuyStationRadius)) break;
                }
                Stations.Add(new BuyStation { Id = id, X = x, Z = z });
            }
        }

        private void AddLoot(ref int id, LootKind kind, byte level,
            WeaponInstance gun, Prng rng)
        {
            rng.InsideCircle(Rules.MapHalfSize - 8f, out float x, out float z);
            Pickups.Add(new Pickup
            {
                Id = id++,
                X = x, Y = 0.5f, Z = z,
                Kind = kind,
                Level = level,
                Gun = gun,
                Active = true,
                RespawnIn = 0f,
            });
        }

        /// <summary>Insert an airdrop crate into the loot list from a wire
        /// payload. Shared verbatim by the host (fresh drop) and clients
        /// (AirdropSpawned event), so both sides hold the exact same pickup.
        /// While <paramref name="falling"/> the crate is visible but not yet
        /// collectible; TickPickups walks it down and lands it.</summary>
        public Pickup AddAirdrop(int id, float x, float y, float z,
            byte kind, byte level, byte weaponId, byte rarity,
            byte attachments, bool falling)
        {
            var pk = new Pickup
            {
                Id = id,
                X = x, Y = y, Z = z,
                Kind = (LootKind)kind,
                Level = level,
                Active = !falling,
                RespawnIn = -1f,        // airdrop crates never respawn
                Airdrop = true,
                Falling = falling,
                FallT = 0f,
            };
            if (pk.Kind == LootKind.Weapon)
            {
                pk.Gun = new WeaponInstance
                {
                    Base = (WeaponId)weaponId,
                    Rarity = (Rarity)rarity,
                    Attachments = attachments,
                };
                pk.Gun.Mag = pk.Gun.MagSize;
                pk.Gun.Reserve = pk.Gun.Def.MagSize * 3;
            }
            Pickups.Add(pk);
            return pk;
        }

        /// <summary>Host: drop a crate into the current zone — inside the
        /// circle, clear of solids, carrying a guaranteed Epic+ gun.</summary>
        private void SpawnAirdrop()
        {
            var rng = new Prng(Seed ^ 0xA1D40C4Du ^ (uint)_airdropSeq);
            float x = Zone.CenterX, z = Zone.CenterZ;
            for (int t = 0; t < 250; t++)
            {
                rng.InsideCircle(Zone.Radius * 0.8f, out float ox, out float oz);
                x = Math.Clamp(Zone.CenterX + ox,
                    -Rules.MapHalfSize + 4f, Rules.MapHalfSize - 4f);
                z = Math.Clamp(Zone.CenterZ + oz,
                    -Rules.MapHalfSize + 4f, Rules.MapHalfSize - 4f);
                if (!Blocked(x, z, Rules.AirdropCrateRadius)) break;
            }
            var gun = WeaponInstance.Roll(
                (WeaponId)(1 + rng.Range(0, Weapons.RollableCount)), rng, Rules.AirdropMinRarity);
            var pk = AddAirdrop(Rules.AirdropIdBase + _airdropSeq++,
                x, Rules.AirdropSpawnHeight, z,
                (byte)LootKind.Weapon, 0, (byte)gun.Base,
                (byte)gun.Rarity, gun.Attachments, falling: true);
            OnAirdropSpawned?.Invoke(pk);
        }

        /// <summary>Apply a loot pickup's effect to a player. Shared verbatim
        /// by the host (authoritative) and clients (prediction), so both sides
        /// stay in sync. Returns false when the pickup would change nothing
        /// (full hp, full slots, worse armor, ...).</summary>
        public static bool ApplyLoot(PlayerState p, Pickup pk, bool allowReplaceActive)
        {
            switch (pk.Kind)
            {
                case LootKind.Health:
                    if (p.Hp >= Rules.PlayerMaxHp) return false;
                    p.Hp = Math.Min(Rules.PlayerMaxHp, p.Hp + Rules.HealthPackHeal);
                    return true;

                case LootKind.Ammo:
                {
                    var g = p.CurGun;
                    if (g.Reserve >= Rules.MaxReserveAmmo) return false;
                    g.Reserve = Math.Min(Rules.MaxReserveAmmo, g.Reserve + Rules.AmmoPackRefill);
                    return true;
                }

                case LootKind.Weapon:
                {
                    // Clone: the ground pickup respawns with the same instance.
                    var gun = pk.Gun.Clone();
                    if (p.ActiveSlot == 0)
                    {
                        if (p.Gun2.Base == WeaponId.None) { p.Gun2 = gun; return true; }
                        if (allowReplaceActive) { p.Gun1 = gun; p.ReloadTimer = 0f; return true; }
                        return false;
                    }
                    if (p.Gun1.Base == WeaponId.None) { p.Gun1 = gun; return true; }
                    if (allowReplaceActive) { p.Gun2 = gun; p.ReloadTimer = 0f; return true; }
                    return false;
                }

                case LootKind.Armor:
                    if (pk.Level < 1 || pk.Level > Rules.ArmorMaxLevel) return false;
                    if (pk.Level < p.ArmorLevel) return false;
                    if (pk.Level == p.ArmorLevel &&
                        p.ArmorHp >= Rules.ArmorMaxHp[pk.Level]) return false;
                    p.ArmorLevel = pk.Level;
                    p.ArmorHp = Rules.ArmorMaxHp[pk.Level];
                    return true;

                case LootKind.Helmet:
                    if (pk.Level < 1 || pk.Level > Rules.HelmetMaxLevel) return false;
                    if (pk.Level <= p.HelmetLevel) return false;
                    p.HelmetLevel = pk.Level;
                    return true;

                case LootKind.Grenade:
                    if (p.Grenades >= Rules.MaxGrenades) return false;
                    p.Grenades++;
                    return true;

                case LootKind.Medkit:
                    if (p.Medkits >= Rules.MaxMedkits) return false;
                    p.Medkits++;
                    return true;

                case LootKind.Credits:
                    p.Credits += pk.Level;
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>Try to collect a pickup within reach. Host-authoritative;
        /// <paramref name="allowReplaceActive"/> is set only by an explicit
        /// swap prompt (both weapon slots full).</summary>
        public bool TryCollect(PlayerState p, int pickupId, out Pickup collected,
            bool allowReplaceActive = false)
        {
            collected = default;
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false; // loot is picked up on foot
            int idx = Pickups.FindIndex(k => k.Id == pickupId && k.Active);
            if (idx < 0) return false;
            var pk = Pickups[idx];
            if (pk.Falling) return false; // still under the parachute
            float dx = p.X - pk.X, dy = (p.Y + 0.9f) - pk.Y, dz = p.Z - pk.Z;
            if (dx * dx + dy * dy + dz * dz > Rules.PickupRangeSq) return false;

            if (!ApplyLoot(p, pk, allowReplaceActive)) return false;

            var upd = pk;
            upd.Active = false;
            upd.RespawnIn = Rules.PickupRespawnSec;
            Pickups[idx] = upd;
            collected = pk;
            return true;
        }

        /// <summary>Buy an offer from a station. Host-authoritative: checks
        /// the station, reach, credits and the offer's own caps first, then
        /// deducts the cost and fires OnItemBought (wire event + feedback).</summary>
        public bool TryBuy(PlayerState p, int stationId, int offerIndex)
        {
            if (State != GameState.Playing || p == null || !p.Alive || p.Downed) return false;
            if (p.InVehicle) return false; // shops are for pedestrians
            if (stationId < 0 || stationId >= Stations.Count) return false;
            var st = Stations[stationId];
            float dx = p.X - st.X, dz = p.Z - st.Z;
            if (dx * dx + dz * dz > Rules.BuyRangeSq) return false;
            if (offerIndex < 0 || offerIndex >= Rules.BuyOffers.Length) return false;
            var offer = Rules.BuyOffers[offerIndex];
            if (p.Credits < offer.Cost) return false;
            if (!ApplyBuy(p, offer)) return false;
            p.Credits -= offer.Cost;
            OnItemBought?.Invoke(p, offerIndex);
            return true;
        }

        /// <summary>Grant an offer's effect. Returns false when it would
        /// change nothing (already maxed, slots full) — the purchase then
        /// aborts before any credits are spent. Non-gun offers reuse the
        /// ground-loot rules verbatim, so a bought item and a picked-up one
        /// can never diverge.</summary>
        private bool ApplyBuy(PlayerState p, BuyOffer offer)
        {
            if (offer.Kind == BuyKind.Gun)
            {
                var rng = new Prng(Seed ^ 0xB0B0B0Bu ^ (uint)(p.Id * 31 + p.Credits));
                var gun = WeaponInstance.Roll(
                    (WeaponId)(1 + rng.Range(0, Weapons.RollableCount)), rng, Rules.BuyGunMinRarity);
                return ApplyLoot(p, new Pickup
                { Kind = LootKind.Weapon, Gun = gun }, allowReplaceActive: false);
            }

            LootKind kind;
            switch (offer.Kind)
            {
                case BuyKind.Vest: kind = LootKind.Armor; break;
                case BuyKind.Helmet: kind = LootKind.Helmet; break;
                case BuyKind.Medkit: kind = LootKind.Medkit; break;
                case BuyKind.Grenade: kind = LootKind.Grenade; break;
                default: kind = LootKind.Ammo; break;
            }
            return ApplyLoot(p, new Pickup { Kind = kind, Level = offer.Level }, false);
        }

        public void TickPickups(float dt)
        {
            if (State != GameState.Playing) return;
            for (int i = 0; i < Pickups.Count; i++)
            {
                var pk = Pickups[i];

                // Airdrop descent: walk the crate down its fall curve, then
                // land it (collectible from then on; the host's landing event
                // is the authoritative snap for clients).
                if (pk.Falling)
                {
                    pk.FallT += dt;
                    float t = Math.Min(1f, pk.FallT / Rules.AirdropFallTime);
                    pk.Y = Rules.AirdropSpawnHeight
                        + (0.5f - Rules.AirdropSpawnHeight) * t;
                    if (t >= 1f)
                    {
                        pk.Falling = false;
                        pk.Active = true;
                        pk.Y = 0.5f;
                        Pickups[i] = pk;
                        OnAirdropLanded?.Invoke(pk.Id, pk.Y);
                        continue;
                    }
                    Pickups[i] = pk;
                    continue;
                }

                if (pk.Active) continue;
                if (pk.Airdrop) continue;   // looted crates never respawn
                pk.RespawnIn -= dt;
                if (pk.RespawnIn <= 0f) { pk.Active = true; pk.RespawnIn = 0f; }
                Pickups[i] = pk;
            }
        }
    }
}
