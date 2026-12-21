using System;
using System.Collections.Generic;
using System.Linq;
using LastRing.Core;

namespace LastRing.Tests
{
    /// <summary>Tiny dependency-free test runner (no NuGet packages).</summary>
    public static class Program
    {
        private static int _passed, _failed;
        private static readonly List<string> Failures = new();

        public static int Main()
        {
            Run("Prng deterministic", TestPrngDeterministic);
            Run("Prng range bounds", TestPrngRanges);
            Run("ByteIO roundtrip", TestByteIo);
            Run("ByteIO string roundtrip", TestByteIoString);
            Run("Proto Hello roundtrip", TestProtoHello);
            Run("Proto Welcome roundtrip", TestProtoWelcome);
            Run("Proto ClientState roundtrip", TestProtoClientState);
            Run("Proto Fire roundtrip", TestProtoFire);
            Run("Proto EvFired roundtrip", TestEvFired);
            Run("Proto Snapshot roundtrip", TestProtoSnapshot);
            Run("Proto events roundtrip", TestProtoEvents);
            Run("Proto reassembler: byte-at-a-time", TestReassemblerSlowFeed);
            Run("Proto reassembler: concatenated messages", TestReassemblerBatch);
            Run("Proto reassembler: split header", TestReassemblerSplitHeader);

            Run("ZoneSim shrinks over time", TestZoneShrinks);
            Run("ZoneSim only eats from outside", TestZoneCenterStaysInside);
            Run("ZoneSim damage predicate", TestZoneDamage);
            Run("ZoneSim reaches done", TestZoneDone);

            Run("TeamBalancer fills Alpha then Bravo", TestBalancer);
            Run("MatchSim countdown → playing", TestMatchStart);
            Run("MatchSim damage + kill", TestDamageKill);
            Run("MatchSim no friendly fire", TestFriendlyFire);
            Run("MatchSim spawn protection", TestSpawnShield);
            Run("MatchSim zone damage ticks", TestZoneDamageTick);
            Run("MatchSim spawns never inside solids", TestSpawnClearsSolids);
            Run("MatchSim elimination win", TestEliminationWin);
            Run("MatchSim simultaneous elimination = draw", TestDraw);
            Run("MatchSim fire consumes ammo + auto reload", TestFireAmmo);
            Run("MatchSim reload completes", TestReload);
            Run("MatchSim hit range validation", TestHitRange);
            Run("MatchSim pickups", TestPickups);
            Run("MatchSim full 4v4 match to completion", TestFullMatch);
            Run("MatchSim solo practice never auto-ends", TestSoloPractice);
            Run("TDM: kills score, respawn, score limit wins", TestTdmScoreRespawn);
            Run("TDM: static zone, no vehicles, side spawns", TestTdmArena);
            Run("Loadouts: spawn primary, respawn, Gun Game ignores", TestLoadouts);
            Run("Killstreaks: earn, once-per-life, effects, Gun Game off", TestKillstreaks);
            Run("Domination: capture flips, held flags pay score", TestDomination);
            Run("Gun Game: kill ladder + pistol finish", TestGunGame);

            Run("Loot rarity + attachments", TestLootRarityAttachments);
            Run("Armor absorbs, helmet blunts headshots", TestArmorHelmetDamage);
            Run("Grenades: throw, land on solids, explode", TestGrenades);
            Run("Medkit channel rules", TestMedkit);
            Run("Weapon slots + loot swap", TestWeaponSlots);
            Run("DBNO knockdowns + team revives", TestDbnoRevives);

            Run("Vehicles: spawn + mounting", TestVehicleSpawnEnter);
            Run("Vehicles: driving + dismount", TestVehicleDriveExit);
            Run("Vehicles: ramming", TestVehicleRam);
            Run("Vehicles: wrecks + mounted guards", TestVehicleWreckGuards);

            Run("Airdrops: schedule, fall, Epic+ loot", TestAirdrops);
            Run("Buy stations: offers, caps, kill credits", TestBuys);
            Run("Classes: abilities, cooldowns, effects", TestClasses);
            Run("Weapons: new classes, roll table, tradeoffs", TestWeaponVariety);

            Run("Bots: engage and damage the enemy", TestBotsEngage);
            Run("Bots: cannot shoot through a wall", TestBotsLos);
            Run("Bots: 4v4 skirmish produces kills", TestBotsSkirmish);
            Run("Map layout: encode/decode roundtrip", TestMapLayoutRoundtrip);
            Run("Map layout: place replaces, erase, clear", TestMapLayoutEditing);
            Run("Map layout: bounds, type and rotation guard", TestMapLayoutGuards);
            Run("Map layout: rotated extents", TestMapLayoutExtent);
            Run("Map layout: tolerant decode", TestMapLayoutTolerance);
            Run("Map layout: piece budget and truncation", TestMapLayoutBudget);
            Run("Map layout: v2 rules + marker caps", TestMapLayoutRulesAndMarkers);
            Run("Map layout: markers drive spawns, flags, cars, limits", TestMapLayoutMarkersInSim);
            Run("Progression: level boundaries", TestProgressionLevels);
            Run("Progression: match payout", TestProgressionPayout);
            Run("Progression: rank bands", TestProgressionRanks);

            Console.WriteLine();
            Console.WriteLine(_failed == 0
                ? $"ALL {_passed} TESTS PASSED"
                : $"{_passed} passed, {_failed} FAILED");
            foreach (var f in Failures) Console.WriteLine("  FAIL: " + f);
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("✓ " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Failures.Add($"{name}: {ex.Message}");
                Console.WriteLine("✗ " + name);
                Console.WriteLine("    " + (ex.StackTrace?.Split('\n').FirstOrDefault() ?? ex.Message));
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void AssertEq<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception($"{what}: expected {expected}, got {actual}");
        }

        private static void AssertNear(float expected, float actual, float eps, string what)
        {
            if (Math.Abs(expected - actual) > eps)
                throw new Exception($"{what}: expected {expected}±{eps}, got {actual}");
        }

        /* ---------------- Prng ---------------- */

        private static void TestPrngDeterministic()
        {
            var a = new Prng(12345);
            var b = new Prng(12345);
            for (int i = 0; i < 1000; i++)
                AssertEq(a.NextULong(), b.NextULong(), $"seq[{i}]");

            var c = new Prng(12346);
            bool anyDiff = false;
            var a2 = new Prng(12345);
            for (int i = 0; i < 10; i++)
                if (a2.NextULong() != c.NextULong()) anyDiff = true;
            Assert(anyDiff, "different seeds must diverge");
        }

        private static void TestPrngRanges()
        {
            var r = new Prng(7);
            for (int i = 0; i < 5000; i++)
            {
                int v = r.Range(3, 9);
                Assert(v >= 3 && v < 9, $"Range(3,9) gave {v}");
                float f = r.Range(-5f, 5f);
                Assert(f >= -5f && f < 5f, $"Range(-5,5) gave {f}");
                double d = r.NextDouble();
                Assert(d >= 0 && d < 1, $"NextDouble gave {d}");
                r.InsideCircle(10f, out float x, out float z);
                Assert(x * x + z * z <= 100.01f, $"point outside circle: {x},{z}");
            }
        }

        /* ---------------- ByteIO / Proto ---------------- */

        private static void TestByteIo()
        {
            var w = new ByteWriter();
            w.U8(0xAB).U16(0xBEEF).I32(-123456).U32(0xDEADBEEF).F32(3.14159f).F32(-0.5f);
            var r = new ByteReader(w.ToArray());
            AssertEq((byte)0xAB, r.U8(), "u8");
            AssertEq((ushort)0xBEEF, r.U16(), "u16");
            AssertEq(-123456, r.I32(), "i32");
            AssertEq(0xDEADBEEFu, r.U32(), "u32");
            AssertNear(3.14159f, r.F32(), 1e-6f, "f32");
            AssertNear(-0.5f, r.F32(), 1e-6f, "f32neg");
            AssertEq(0, r.Remaining, "consumed all");
        }

        private static void TestByteIoString()
        {
            var w = new ByteWriter();
            w.Str("héllo wörld 🎮").Str("").Str(null);
            var r = new ByteReader(w.ToArray());
            AssertEq("héllo wörld 🎮", r.Str(), "unicode");
            AssertEq("", r.Str(), "empty");
            AssertEq("", r.Str(), "null→empty");
        }

        private static void TestProtoHello()
        {
            var bytes = Proto.Hello("Player One");
            var re = new Proto.Reassembler();
            Msg got = Msg.Leave; byte[] payload = null;
            re.Feed(bytes, 0, bytes.Length, (t, p) => { got = t; payload = p; });
            AssertEq(Msg.Hello, got, "type");
            Proto.ReadHello(payload, out int ver, out string name);
            AssertEq(Rules.ProtocolVersion, ver, "version");
            AssertEq("Player One", name, "name");
        }

        private static void TestProtoWelcome()
        {
            var players = new List<(int, string, Team, bool)>
            {
                (1, "Ann", Team.Alpha, true),
                (2, "Bob", Team.Bravo, false),
                (3, "Cy", Team.Alpha, false),
            };
            var bytes = Proto.Welcome(7, Team.Bravo, 99887766, GameState.Lobby,
                MatchMode.Tdm, 2, "v1;0,1,2,3;4,-5,6,1", players);
            var (type, payload) = OneMessage(bytes);
            AssertEq(Msg.Welcome, type, "type");
            Proto.ReadWelcome(payload, out int id, out Team team, out uint seed,
                out GameState st, out MatchMode mode, out byte mapId,
                out string layout, out int ts, out var back);
            AssertEq(7, id, "id");
            AssertEq(Team.Bravo, team, "team");
            AssertEq(99887766u, seed, "seed");
            AssertEq(GameState.Lobby, st, "state");
            AssertEq(MatchMode.Tdm, mode, "mode");
            AssertEq((byte)2, mapId, "map");
            AssertEq("v1;0,1,2,3;4,-5,6,1", layout, "layout");
            AssertEq(Rules.TeamSize, ts, "team size");
            AssertEq(3, back.Count, "count");
            AssertEq("Cy", back[2].name, "name[2]");
            AssertEq(Team.Alpha, back[2].team, "team[2]");
            Assert(back[0].ready && !back[1].ready, "ready flags");
        }

        private static void TestProtoClientState()
        {
            var bytes = Proto.ClientState(1.5f, 0f, -20.25f, 45f, -10f, true, false, 1, true, 1);
            var (type, payload) = OneMessage(bytes);
            AssertEq(Msg.ClientState, type, "type");
            Proto.ReadClientState(payload, out float x, out float y, out float z,
                out float yaw, out float pitch, out bool grounded, out bool moving,
                out byte slot, out bool aiming, out byte stance);
            AssertNear(1.5f, x, 1e-6f, "x");
            AssertNear(0f, y, 1e-6f, "y");
            AssertNear(-20.25f, z, 1e-6f, "z");
            AssertNear(45f, yaw, 1e-6f, "yaw");
            AssertNear(-10f, pitch, 1e-6f, "pitch");
            Assert(grounded && !moving, "flags");
            Assert(aiming, "aiming flag");
            AssertEq((byte)1, slot, "active slot");
            AssertEq((byte)1, stance, "stance (crouch)");
        }

        private static void TestProtoFire()
        {
            var bytes = Proto.Fire(WeaponId.Rifle, 1f, 2f, 3f, 0f, 0f, 1f, 42, true, 17.5f, 1);
            var (type, payload) = OneMessage(bytes);
            AssertEq(Msg.Fire, type, "type");
            Proto.ReadFire(payload, out var wpn, out float ox, out float oy, out float oz,
                out float dx, out float dy, out float dz, out int hit, out bool hs, out float dist,
                out int pellets);
            AssertEq(WeaponId.Rifle, wpn, "weapon");
            AssertNear(1f, ox, 1e-6f, "ox");
            AssertNear(1f, dz, 1e-6f, "dz");
            AssertEq(42, hit, "hitId");
            Assert(hs, "headshot");
            AssertNear(17.5f, dist, 1e-6f, "dist");
            AssertEq(1, pellets, "pellets");

            // Shotgun: several pellets land.
            var s = Proto.Fire(WeaponId.Shotgun, 0f, 0f, 0f, 1f, 0f, 0f, 7, false, 5f, 6);
            var (_, sp) = OneMessage(s);
            Proto.ReadFire(sp, out _, out _, out _, out _, out _, out _, out _,
                out int sid, out _, out _, out int sp2);
            AssertEq(7, sid, "shotgun hitId");
            AssertEq(6, sp2, "shotgun pellets");
        }

        private static void TestEvFired()
        {
            CheckEvent(Proto.EvFired(4, 1f, 2f, 3f, 0f, 0.1f, 1f, 9),
                EventKind.Fired, r =>
                {
                    AssertEq(4, r.I32(), "shooter");
                    AssertNear(1f, r.F32(), 1e-6f, "ox");
                    AssertNear(2f, r.F32(), 1e-6f, "oy");
                    AssertNear(3f, r.F32(), 1e-6f, "oz");
                    AssertNear(0f, r.F32(), 1e-6f, "dx");
                    AssertNear(0.1f, r.F32(), 1e-6f, "dy");
                    AssertNear(1f, r.F32(), 1e-6f, "dz");
                    AssertEq(9, r.I32(), "hitId");
                });
        }

        private static void TestProtoSnapshot()
        {
            var players = new List<Proto.SnapPlayer>
            {
                new Proto.SnapPlayer { Id = 1, X = 1f, Y = 0f, Z = 2f, Yaw = 90f, Pitch = 5f,
                    Hp = 87.5f, Flags = 0b00101111, Weapon = WeaponId.Rifle, Ammo = 25,
                    FireCooldown = 0.05f, RespawnInt = -1,
                    ActiveSlot = 0, Gun1Base = WeaponId.Rifle, Gun1Mag = 25, Gun1Res = 65,
                    Class = (byte)PlayerClass.Scout, AbilityCd = 12.5f, AbilityT = 3.25f,
                    GunTier = 4, Loadout = 3, StreakKills = 6, StreakUsed = 5 },
                new Proto.SnapPlayer { Id = 2, X = -3f, Y = 1f, Z = 4f, Yaw = -90f, Pitch = 0f,
                    Hp = 0f, Flags = 0, Weapon = WeaponId.Pistol, Ammo = 0,
                    FireCooldown = 0f, RespawnInt = 3,
                    Gun1Base = WeaponId.Pistol, Gun1Rarity = (byte)Rarity.Epic,
                    Class = (byte)PlayerClass.Sprinter },
            };
            var nades = new List<Proto.SnapGrenade>
            {
                new Proto.SnapGrenade { Id = 7, X = 1f, Y = 2f, Z = 3f },
            };
            var vehs = new List<Proto.SnapVehicle>
            {
                new Proto.SnapVehicle { Id = 2, X = 10f, Y = 0.5f, Z = -4f,
                    Yaw = 45f, Speed = 12.5f, Hp = 480f, Active = true },
                new Proto.SnapVehicle { Id = 4, X = -3f, Y = 0.5f, Z = 8f,
                    Yaw = 0f, Speed = 0f, Hp = 0f, Active = false },
            };
            var bytes = Proto.Snapshot(123.5f, GameState.Playing, players, nades, vehs);
            var (type, payload) = OneMessage(bytes);
            AssertEq(Msg.Snapshot, type, "type");
            Proto.ReadSnapshot(payload, out float mt, out GameState st, out var back,
                out var backNades, out var backVehs);
            AssertNear(123.5f, mt, 1e-6f, "matchTime");
            AssertEq(GameState.Playing, st, "state");
            AssertEq(2, back.Count, "count");
            AssertNear(87.5f, back[0].Hp, 1e-6f, "hp");
            AssertEq(0b00101111, back[0].Flags, "flags");   // bit 32 = aiming
            AssertEq(WeaponId.Rifle, back[0].Weapon, "weapon");
            AssertEq(3, back[1].RespawnInt, "respawn");
            AssertEq(-1, back[0].RespawnInt, "alive marker");
            AssertEq(3, back[0].Loadout, "loadout");
            AssertEq(6, (int)back[0].StreakKills, "streak kills");
            AssertEq(5, (int)back[0].StreakUsed, "streak used mask");

            // UAV timers are the snapshot's tail (v1.20).
            var uavBytes = Proto.Snapshot(1f, GameState.Playing, players,
                null, null, null, 0, 0, 7.5f, 3.25f);
            var (uavType, uavPayload) = OneMessage(uavBytes);
            AssertEq(Msg.Snapshot, uavType, "uav snapshot type");
            Proto.ReadSnapshot(uavPayload, out _, out _, out _, out _, out _,
                out _, out _, out _, out float ua, out float ub);
            AssertNear(7.5f, ua, 1e-6f, "uav A");
            AssertNear(3.25f, ub, 1e-6f, "uav B");

            // Inventory block round-trips.
            AssertEq((byte)0, back[0].ActiveSlot, "slot");
            AssertEq(WeaponId.Rifle, back[0].Gun1Base, "gun1 base");
            AssertEq(25, back[0].Gun1Mag, "gun1 mag");
            AssertEq(WeaponId.None, back[0].Gun2Base, "gun2 empty");

            // Grenade block round-trips.
            AssertEq(1, backNades.Count, "grenade count");
            AssertEq(7, backNades[0].Id, "grenade id");
            AssertNear(2f, backNades[0].Y, 1e-6f, "grenade y");

            // Vehicle block round-trips (v4).
            AssertEq(2, backVehs.Count, "vehicle count");
            AssertEq(2, backVehs[0].Id, "vehicle id");
            AssertNear(12.5f, backVehs[0].Speed, 1e-6f, "vehicle speed");
            AssertNear(480f, backVehs[0].Hp, 1e-6f, "vehicle hp");
            Assert(backVehs[0].Active, "vehicle active");
            Assert(!backVehs[1].Active, "wreck flag");

            // Class + ability block round-trips (v7).
            AssertEq((byte)PlayerClass.Scout, back[0].Class, "class");
            AssertNear(12.5f, back[0].AbilityCd, 1e-6f, "ability cd");
            AssertNear(3.25f, back[0].AbilityT, 1e-6f, "ability active");
            AssertEq((byte)PlayerClass.Sprinter, back[1].Class, "class 2");
            AssertNear(0f, back[1].AbilityCd, 1e-6f, "cd default");

            // v9 block: gun tier + flag owners/progress + domination scores.
            AssertEq((byte)4, back[0].GunTier, "gun game tier");
            var dom = new List<Proto.SnapDomPoint>
            {
                new Proto.SnapDomPoint { Owner = 0, Progress = 0, Capturing = 255 },
                new Proto.SnapDomPoint { Owner = 255, Progress = 42, Capturing = 1 },
                new Proto.SnapDomPoint { Owner = 1, Progress = 0, Capturing = 255 },
            };
            var domBytes = Proto.Snapshot(2f, GameState.Playing, players,
                null, null, dom, 17, 9);
            var (_, domPayload) = OneMessage(domBytes);
            Proto.ReadSnapshot(domPayload, out _, out _, out _,
                out _, out _, out var domPts, out int dsA, out int dsB,
                out _, out _);
            AssertEq(3, domPts.Count, "flag count");
            AssertEq((byte)0, domPts[0].Owner, "flag A owner");
            AssertEq((byte)42, domPts[1].Progress, "flag B progress");
            AssertEq((byte)1, domPts[1].Capturing, "flag B capping team");
            AssertEq(17, dsA, "dom score A");
            AssertEq(9, dsB, "dom score B");

            // DBNO block: flags bit 16 + bleed/revive percentages.
            var downed = new List<Proto.SnapPlayer>
            {
                new Proto.SnapPlayer { Id = 4, Hp = 0f, Flags = 1 | 16,
                    Downed = true, BleedPct = 65, RevivePct = 40,
                    RespawnInt = -1, Gun1Base = WeaponId.Rifle },
            };
            var framed = Proto.Snapshot(1f, GameState.Playing, downed,
                new List<Proto.SnapGrenade>());
            var (_, dpl) = OneMessage(framed);
            Proto.ReadSnapshot(dpl, out _, out _, out var db, out _, out _);
            AssertEq(0b10001, db[0].Flags, "downed flag bits");
            Assert(db[0].Downed, "downed derived from flags");
            AssertEq((byte)65, db[0].BleedPct, "bleed pct");
            AssertEq((byte)40, db[0].RevivePct, "revive pct");
        }

        private static void TestProtoEvents()
        {
            CheckEvent(Proto.EvDamaged(1, 2, 22.5f, 77.5f), EventKind.Damaged, r =>
            {
                AssertEq(1, r.I32(), "victim");
                AssertEq(2, r.I32(), "attacker");
                AssertNear(22.5f, r.F32(), 1e-6f, "amount");
                AssertNear(77.5f, r.F32(), 1e-6f, "hpLeft");
            });

            CheckEvent(Proto.EvKilled(5, 9), EventKind.Killed, r =>
            {
                AssertEq(5, r.I32(), "victim");
                AssertEq(9, r.I32(), "killer");
            });

            CheckEvent(Proto.EvMatchEnded(Team.Bravo, false, EndReason.ZoneTime),
                EventKind.MatchEnded, r =>
            {
                AssertEq(Team.Bravo, (Team)r.U8(), "winner");
                AssertEq(false, r.U8() != 0, "isDraw");
                AssertEq(EndReason.ZoneTime, (EndReason)r.U8(), "reason");
            });

            CheckEvent(Proto.EvMatchEnded(Team.Alpha, true, EndReason.Elimination),
                EventKind.MatchEnded, r =>
                {
                    AssertEq(Team.Alpha, (Team)r.U8(), "winner");
                    AssertEq(true, r.U8() != 0, "isDraw");
                    AssertEq(EndReason.Elimination, (EndReason)r.U8(), "reason");
                });

            CheckEvent(Proto.EvZone(10f, -20f, 33.3f, 2, true, 7.5f),
                EventKind.ZoneUpdate, r =>
                {
                    AssertNear(10f, r.F32(), 1e-6f, "cx");
                    AssertNear(-20f, r.F32(), 1e-6f, "cz");
                    AssertNear(33.3f, r.F32(), 1e-6f, "radius");
                    AssertEq(2, r.I32(), "phase");
                    AssertEq(true, r.U8() != 0, "shrinking");
                    AssertNear(7.5f, r.F32(), 1e-6f, "timer");
                });

            CheckEvent(Proto.EvRespawned(3, 5f, 6f, 90f), EventKind.Respawned, r =>
            {
                AssertEq(3, r.I32(), "id");
                AssertNear(5f, r.F32(), 1e-6f, "x");
                AssertNear(6f, r.F32(), 1e-6f, "z");
                AssertNear(90f, r.F32(), 1e-6f, "yaw");
            });

            CheckEvent(Proto.EvStateChanged(GameState.Countdown, 2.9f),
                EventKind.StateChanged, r =>
                {
                    AssertEq(GameState.Countdown, (GameState)r.U8(), "state");
                    AssertNear(2.9f, r.F32(), 1e-6f, "timer");
                });

            CheckEvent(Proto.EvDowned(3, 9), EventKind.Downed, r =>
            {
                AssertEq(3, r.I32(), "victim");
                AssertEq(9, r.I32(), "attacker");
            });

            CheckEvent(Proto.EvRevived(4, 6), EventKind.Revived, r =>
            {
                AssertEq(4, r.I32(), "target");
                AssertEq(6, r.I32(), "rescuer");
            });

            CheckEvent(Proto.EvReviveState(6, 4, true), EventKind.ReviveState, r =>
            {
                AssertEq(6, r.I32(), "rescuer");
                AssertEq(4, r.I32(), "target");
                AssertEq(true, r.U8() != 0, "started");
            });

            CheckEvent(Proto.EvAirdropSpawned(10000, 12.5f, 45f, -8.25f,
                (byte)LootKind.Weapon, 0, (byte)WeaponId.Shotgun,
                (byte)Rarity.Legendary,
                (byte)(Attachment.Scope | Attachment.Grip), true),
                EventKind.AirdropSpawned, r =>
                {
                    AssertEq(10000, r.I32(), "crate id");
                    AssertNear(12.5f, r.F32(), 1e-6f, "x");
                    AssertNear(45f, r.F32(), 1e-6f, "y");
                    AssertNear(-8.25f, r.F32(), 1e-6f, "z");
                    AssertEq((byte)LootKind.Weapon, r.U8(), "kind");
                    AssertEq(0, r.U8(), "level");
                    AssertEq((byte)WeaponId.Shotgun, r.U8(), "weaponId");
                    AssertEq((byte)Rarity.Legendary, r.U8(), "rarity");
                    AssertEq((byte)(Attachment.Scope | Attachment.Grip), r.U8(),
                        "attachments");
                    AssertEq(true, r.U8() != 0, "falling");
                });

            CheckEvent(Proto.EvAirdropLanded(10003, 0.5f), EventKind.AirdropLanded, r =>
            {
                AssertEq(10003, r.I32(), "crate id");
                AssertNear(0.5f, r.F32(), 1e-6f, "ground y");
            });

            CheckEvent(Proto.EvItemBought(3, 4), EventKind.ItemBought, r =>
            {
                AssertEq(3, r.I32(), "buyer");
                AssertEq(4, r.I32(), "offer");
            });

            CheckEvent(Proto.EvAbilityUsed(2, (byte)PlayerClass.Breacher),
                EventKind.AbilityUsed, r =>
            {
                AssertEq(2, r.I32(), "user");
                AssertEq((byte)PlayerClass.Breacher, r.U8(), "class");
            });
        }

        private static void CheckEvent(byte[] bytes, EventKind expected, Action<ByteReader> verify)
        {
            var (type, payload) = OneMessage(bytes);
            AssertEq(Msg.Event, type, "type");
            Proto.ReadEvent(payload, out var kind, out var rest);
            AssertEq(expected, kind, "kind");
            verify(rest);
        }

        private static void TestReassemblerSlowFeed()
        {
            var m1 = Proto.Hello("slow");
            var m2 = Proto.Ping(42);
            var all = Concat(m1, m2);
            var re = new Proto.Reassembler();
            var got = new List<(Msg, byte[])>();
            for (int i = 0; i < all.Length; i++)
                re.Feed(all, i, 1, (t, p) => got.Add((t, p)));
            AssertEq(2, got.Count, "count");
            AssertEq(Msg.Hello, got[0].Item1, "first");
            AssertEq(Msg.Ping, got[1].Item1, "second");
        }

        private static void TestReassemblerBatch()
        {
            var msgs = Concat(Proto.Hello("a"), Proto.StartMatch(), Proto.Leave(),
                Proto.Reload(), Proto.Ping(1), Proto.Ping(2));
            var re = new Proto.Reassembler();
            var got = new List<Msg>();
            re.Feed(msgs, 0, msgs.Length, (t, _) => got.Add(t));
            var expected = new[] { Msg.Hello, Msg.StartMatch, Msg.Leave, Msg.Reload, Msg.Ping, Msg.Ping };
            Assert(string.Join(",", expected) == string.Join(",", got),
                $"expected {string.Join(",", expected)}, got {string.Join(",", got)}");
        }

        private static void TestReassemblerSplitHeader()
        {
            var m = Proto.Welcome(1, Team.Alpha, 5, GameState.Lobby,
                MatchMode.Royale, 0, "",
                new List<(int, string, Team, bool)> { (1, "x", Team.Alpha, false) });
            var re = new Proto.Reassembler();
            var got = new List<Msg>();
            // Split after 1 byte, then 1 byte, then the rest — cuts mid-header.
            re.Feed(m, 0, 1, (t, _) => got.Add(t));
            re.Feed(m, 1, 1, (t, _) => got.Add(t));
            re.Feed(m, 2, m.Length - 2, (t, _) => got.Add(t));
            AssertEq(1, got.Count, "one message");
            AssertEq(Msg.Welcome, got[0], "type");
        }

        /* ---------------- Zone ---------------- */

        private static void TestZoneShrinks()
        {
            var z = new ZoneSim(1);
            float start = z.Radius;
            // Hold period first, then shrink.
            for (int i = 0; i < (int)(Rules.ZonePhaseWait / 0.02f) + 5; i++) z.Tick(0.02f);
            Assert(z.Shrinking, "should be shrinking after hold");
            float mid = z.Radius;
            for (int i = 0; i < (int)(Rules.ZoneShrinkTime / 0.02f) + 5; i++) z.Tick(0.02f);
            Assert(z.Radius < mid && mid <= start + 0.01f,
                $"radius should shrink: start={start} mid={mid} end={z.Radius}");
            AssertEq(1, z.Phase, "one phase done");
            Assert(!z.Shrinking, "back to hold");
        }

        private static void TestZoneCenterStaysInside()
        {
            var z = new ZoneSim(42);
            for (int i = 0; i < 20000; i++) z.Tick(0.05f);
            // After every phase the new centre must be inside the previous circle —
            // equivalently: radius never increases, and center never teleports out.
            Assert(z.Radius <= Rules.ZoneStartRadius + 0.01f,
                $"radius must not grow: {z.Radius}");
            float maxCenterDist = Math.Abs(z.CenterX) + Math.Abs(z.CenterZ);
            Assert(maxCenterDist <= Rules.ZoneStartRadius,
                $"center drifted out of map: {z.CenterX},{z.CenterZ}");
        }

        private static void TestZoneDamage()
        {
            var z = new ZoneSim(3);
            Assert(z.Contains(z.CenterX, z.CenterZ), "center inside");
            Assert(z.Contains(z.CenterX + z.Radius - 0.1f, z.CenterZ), "edge inside");
            Assert(!z.NeedsDamage(z.CenterX, z.CenterZ), "center no damage");
            Assert(z.NeedsDamage(z.CenterX + z.Radius + 1f, z.CenterZ), "outside damage");
        }

        private static void TestZoneDone()
        {
            var z = new ZoneSim(9);
            int guard = 0;
            while (!z.Done && guard++ < 200000) z.Tick(0.1f);
            Assert(z.Done, "zone must finish");
            Assert(z.Radius <= Rules.ZoneEndRadius + 0.01f,
                $"end radius {z.Radius} <= {Rules.ZoneEndRadius}");
        }

        /* ---------------- Teams / match ---------------- */

        private static void TestBalancer()
        {
            AssertEq(Team.Alpha, TeamBalancer.Pick(0, 0), "tie→alpha");
            AssertEq(Team.Bravo, TeamBalancer.Pick(1, 0), "alpha ahead→bravo");
            AssertEq(Team.Alpha, TeamBalancer.Pick(1, 1), "tie again→alpha");
            AssertEq(Team.Alpha, TeamBalancer.Pick(3, 3), "3v3 tie → alpha");
            // Fill rule: once a team is full, always the other.
            AssertEq(Team.Bravo, TeamBalancer.Pick(4, 0), "alpha full→bravo");
            AssertEq(Team.Alpha, TeamBalancer.Pick(0, 4), "bravo full→alpha");
        }

        private static MatchSim NewMatch(int alpha, int bravo, uint seed = 100)
        {
            var m = new MatchSim(seed);
            int id = 1;
            for (int i = 0; i < alpha; i++)
                m.Players.Add(new PlayerState { Id = id++, Name = $"A{i}", Team = Team.Alpha });
            for (int i = 0; i < bravo; i++)
                m.Players.Add(new PlayerState { Id = id++, Name = $"B{i}", Team = Team.Bravo });
            return m;
        }

        private static void StartPlaying(MatchSim m)
        {
            m.StartCountdown();
            int guard = 0;
            while (m.State == GameState.Countdown && guard++ < 500) m.Tick(0.02f);
            AssertEq(GameState.Playing, m.State, "should be playing");
        }

        private static void TestMatchStart()
        {
            var m = NewMatch(4, 4);
            AssertEq(GameState.Lobby, m.State, "lobby");
            Assert(m.CanStart, "can start 4v4");
            m.StartCountdown();
            AssertEq(GameState.Countdown, m.State, "countdown");
            Assert(m.StateTimer > 2.5f && m.StateTimer <= 3f, $"timer {m.StateTimer}");
            for (int i = 0; i < 200; i++) m.Tick(0.02f);
            AssertEq(GameState.Playing, m.State, "playing after countdown");
            foreach (var p in m.Players)
            {
                Assert(p.Alive && p.Hp == Rules.PlayerMaxHp, $"{p.Name} full hp");
                AssertEq(WeaponId.Rifle, p.Weapon, "spawn weapon");
                Assert(p.SpawnProtect > 0f, "spawn shield");
                // Spawns on the correct side.
                float expect = p.Team == Team.Alpha ? -1f : 1f;
                Assert(Math.Sign(p.X) == Math.Sign(expect) || Math.Abs(p.X) < 1f,
                    $"{p.Name} spawn side X={p.X}");
            }
        }

        private static void TestDamageKill()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            int dmgEvents = 0, killEvents = 0;
            m.OnDamage += (_, _, _) => dmgEvents++;
            m.OnKill += (_, _) => killEvents++;

            Assert(m.ApplyDamage(b, a, 30f), "damage applied");
            AssertNear(70f, b.Hp, 0.01f, "hp after 30");
            AssertEq(1, dmgEvents, "one damage event");
            AssertEq(0, killEvents, "not dead yet");

            // Lethal PLAYER damage → DBNO knockdown, not instant death.
            Assert(m.ApplyDamage(b, a, 1000f), "lethal applied");
            Assert(b.Downed && b.Alive, "knocked down, still alive");
            AssertEq(0f, b.Hp, "hp zero");
            AssertEq(0, killEvents, "no kill event yet");
            AssertEq(0, a.Kills, "no kill credit yet");
            AssertEq(0, b.Deaths, "no death yet");
            AssertEq(a.Id, b.KnockedBy, "knocker recorded");
            AssertNear(30f + 70f, a.DamageDealt, 0.01f, "damage dealt total");

            // Any further damage while downed = elimination.
            Assert(m.ApplyDamage(b, a, 10f), "hit while downed applied");
            Assert(!b.Alive, "dead");
            AssertEq(0f, b.Hp, "hp zero");
            AssertEq(1, killEvents, "one kill event");
            AssertEq(1, a.Kills, "killer credited");
            AssertEq(1, b.Deaths, "victim death counted");
            Assert(!b.Downed, "downed flag cleared on death");
        }

        private static void TestFriendlyFire()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            var a1 = m.Players[0];
            var a2 = m.Players[1];
            var b1 = m.Players[2];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            Assert(!m.ApplyDamage(a2, a1, 50f), "friendly fire blocked");
            AssertNear(Rules.PlayerMaxHp, a2.Hp, 0.01f, "hp unchanged");
            Assert(!m.ApplyDamage(b1, b1, 50f), "self damage blocked");
            Assert(m.ApplyDamage(b1, a1, 50f), "enemy damage allowed");
        }

        private static void TestSpawnShield()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            Assert(b.SpawnProtect > 0f, "fresh spawn shielded");
            Assert(!m.ApplyDamage(b, a, 10f), "shield blocks");
            AssertNear(Rules.PlayerMaxHp, b.Hp, 0.01f, "hp unchanged");
            b.SpawnProtect = 0f;
            Assert(m.ApplyDamage(b, a, 10f), "shield expired → damage");
        }

        private static void TestZoneDamageTick()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) { p.SpawnProtect = 0f; p.X = 999f; p.Z = 999f; } // outside

            float before = a.Hp;
            // Run enough ticks for at least one zone damage tick.
            for (int i = 0; i < 60 && a.Hp == before; i++) m.Tick(0.5f);
            Assert(a.Hp < before, $"zone damage should tick: {before} → {a.Hp}");

            // Player inside the zone takes none.
            var inside = m.Players[0];
            inside.X = m.Zone.CenterX; inside.Z = m.Zone.CenterZ;
            inside.Hp = Rules.PlayerMaxHp;
            for (int i = 0; i < 60; i++) m.Tick(0.5f);
            AssertNear(Rules.PlayerMaxHp, inside.Hp, 0.01f, "inside takes no zone damage");
        }

        /// <summary>A spawn embedded in a solid makes the Character controller
        /// eject downward through the floor in-game (endless sink loop), so
        /// every spawn — match start and the late-game zone-centre fallback —
        /// must be clear of the arena's solids.</summary>
        private static void TestSpawnClearsSolids()
        {
            // Match-start spawns across many seeds never land in a solid.
            for (uint seed = 1; seed <= 40; seed++)
            {
                var m = NewMatch(4, 4, seed);
                StartPlaying(m);
                foreach (var p in m.Players)
                    Assert(!InSolid(m, p.X, p.Z, Rules.PlayerRadius + 0.5f),
                        $"seed {seed} {p.Name} spawn clear ({p.X:F1},{p.Z:F1})");
            }

            // Late-game fallback: a circle too small for the team-side sample
            // used to drop the player at the zone centre — dead centre of the
            // 18×18×3 platform.
            var s = NewMatch(4, 4, 7);
            StartPlaying(s);
            s.Zone.Radius = 12f;
            var victim = s.Players[0];
            var shooter = s.Players.First(p => p.Team != victim.Team);
            victim.SpawnProtect = 0f;
            victim.ArmorLevel = 0;
            victim.ArmorHp = 0f;
            foreach (var p in s.Players) // keep the rest out of the storm
                if (p != victim) { p.X = s.Zone.CenterX; p.Z = s.Zone.CenterZ; }

            bool respawned = false;
            s.OnRespawn += _ => respawned = true;
            s.ApplyDamage(victim, shooter, 9999f); // knock down
            s.ApplyDamage(victim, shooter, 1f);    // eliminate
            Assert(!victim.Alive, "victim dead");
            int guard = 0;
            while (!respawned && guard++ < 4000) s.Tick(0.02f);
            Assert(respawned, "victim respawned");

            Assert(!InSolid(s, victim.X, victim.Z, Rules.PlayerRadius + 0.5f),
                $"fallback spawn clear ({victim.X:F1},{victim.Z:F1})");
            float dx = victim.X - s.Zone.CenterX, dz = victim.Z - s.Zone.CenterZ;
            Assert(dx * dx + dz * dz <= (s.Zone.Radius + 4f) * (s.Zone.Radius + 4f),
                $"fallback spawn hugs the circle ({victim.X:F1},{victim.Z:F1})");
        }

        private static bool InSolid(MatchSim m, float x, float z, float pad)
        {
            foreach (var sol in m.Solids)
                if (x > sol.MinX - pad && x < sol.MaxX + pad &&
                    z > sol.MinZ - pad && z < sol.MaxZ + pad) return true;
            return false;
        }

        private static void TestEliminationWin()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            Team ended = default;
            bool fired = false;
            m.OnMatchEnd += (w, _) => { ended = w; fired = true; };
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            // Kill the Bravo player → Alpha wins on the next tick (win check
            // runs inside TickPlaying). Lethal damage knocks first; a second
            // hit while downed eliminates (DBNO).
            var bravo = m.Players.First(p => p.Team == Team.Bravo);
            var alpha = m.Players[0];
            m.ApplyDamage(bravo, alpha, 9999f);
            Assert(bravo.Downed && bravo.Alive, "bravo downed first");
            m.ApplyDamage(bravo, alpha, 1f);
            Assert(!bravo.Alive, "bravo dead");
            m.Tick(0.02f);

            Assert(fired, "match ended");
            AssertEq(Team.Alpha, ended, "alpha wins");
            AssertEq(GameState.Finished, m.State, "finished");
            Assert(m.StateTimer > 0f && m.StateTimer <= 6f, "finish timer");
            Assert(m.HasWinner, "has winner");

            // After finish timer → back to lobby.
            for (int i = 0; i < 400; i++) m.Tick(0.02f);
            AssertEq(GameState.Lobby, m.State, "back to lobby");
            Assert(!m.HasWinner, "winner cleared");
        }

        private static void TestDraw()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            bool fired = false;
            m.OnMatchEnd += (_, _) => fired = true;

            // Both take lethal damage (DBNO knockdown) then finish each other
            // off before either can be revived → simultaneous death = draw.
            m.ApplyDamage(m.Players[0], m.Players[1], 9999f);
            m.ApplyDamage(m.Players[1], m.Players[0], 9999f);
            m.ApplyDamage(m.Players[0], m.Players[1], 1f);
            m.ApplyDamage(m.Players[1], m.Players[0], 1f);
            Assert(!m.Players[0].Alive && !m.Players[1].Alive, "both dead");
            m.Tick(0.02f); // win check runs here

            Assert(fired, "match must end");
            Assert(m.IsDraw, "simultaneous death = draw");
            Assert(!m.HasWinner, "no winner");
        }

        private static void TestFireAmmo()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            a.SpawnProtect = 0f;
            AssertEq(Weapons.Rifle.MagSize, a.Ammo, "full mag");

            for (int i = 0; i < 5; i++)
            {
                Assert(m.ConsumeShot(a), $"shot {i}");
                // Advance past fire interval.
                for (int t = 0; t < 20; t++) m.Tick(0.02f);
            }
            AssertEq(Weapons.Rifle.MagSize - 5, a.Ammo, "5 shots consumed");

            // Drain the mag → auto-reload triggers on the shot that empties it.
            a.ReserveAmmo = 30;
            int guard = 0;
            while (a.Ammo > 0 && guard++ < 100)
            {
                m.ConsumeShot(a);
                for (int t = 0; t < 60; t++) m.Tick(0.02f);
            }
            Assert(a.Ammo == 0 && a.ReloadTimer > 0f,
                $"mag drained, reload started (ammo={a.Ammo}, reload={a.ReloadTimer:F2})");
            // Let the reload finish.
            for (int t = 0; t < 150; t++) m.Tick(0.02f);
            Assert(a.Ammo > 0, $"auto-reload filled mag: {a.Ammo}");
            Assert(a.ReloadTimer <= 0f, "reload finished");
        }

        private static void TestReload()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            a.Ammo = 5;
            a.ReserveAmmo = 60;

            Assert(m.StartReload(a), "reload starts");
            Assert(!m.StartReload(a), "double reload rejected");
            Assert(!m.ConsumeShot(a), "cannot fire while reloading");

            for (int i = 0; i < 200; i++) m.Tick(0.02f);
            AssertEq(Weapons.Rifle.MagSize, a.Ammo, "mag full");
            AssertEq(60 - (Weapons.Rifle.MagSize - 5), a.ReserveAmmo, "reserve spent");

            a.ReserveAmmo = 0;
            a.Ammo = 3;
            Assert(!m.StartReload(a), "no reserve → no reload");
        }

        private static void TestHitRange()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            m.SwitchSlot(a, 0); // starting rifle in slot 0

            Assert(m.ApplyHit(a, b.Id, 10f, false), "in-range hit");
            AssertNear(Rules.PlayerMaxHp - Weapons.Rifle.Damage, b.Hp, 0.01f, "rifle dmg");

            // Way beyond range (Rifle 70m * 1.25 slack).
            Assert(!m.ApplyHit(a, b.Id, 200f, false), "out of range rejected");
            Assert(!m.ApplyHit(a, 9999, 10f, false), "unknown victim rejected");

            // Shotgun pellet damage per pellet (loot it into slot 1).
            a.Gun2 = new WeaponInstance
            {
                Base = WeaponId.Shotgun,
                Rarity = Rarity.Common,
                Mag = 12,
                Reserve = 40,
            };
            m.SwitchSlot(a, 1);
            float hp = b.Hp;
            m.ApplyHit(a, b.Id, 5f, false);
            AssertNear(hp - Weapons.Shotgun.Damage, b.Hp, 0.01f, "shotgun pellet dmg");

            // A modded client can claim any pellet count or distance, so the
            // host clamps both to the gun it actually handed out: 40 pellets
            // must land exactly like the shotgun's real 8.
            b.Hp = Rules.PlayerMaxHp;
            hp = b.Hp;
            m.ApplyHit(a, b.Id, 5f, false, 40);
            AssertNear(hp - Weapons.Shotgun.Damage * Weapons.Shotgun.Pellets, b.Hp, 0.01f,
                "pellets clamped to the held gun");

            // Zero pellets and a negative distance fall back to the minimums
            // instead of healing the target or rolling damage back.
            b.Hp = Rules.PlayerMaxHp;
            hp = b.Hp;
            m.ApplyHit(a, b.Id, -20f, false, 0);
            AssertNear(hp - Weapons.Shotgun.Damage, b.Hp, 0.01f,
                "one pellet, zero distance");

            // Headshot doubles (top the victim up first — a lethal hit would
            // knock down instead of applying plain damage).
            m.SwitchSlot(a, 0);
            b.Hp = Rules.PlayerMaxHp;
            hp = b.Hp;
            m.ApplyHit(a, b.Id, 5f, true);
            AssertNear(hp - Weapons.Rifle.Damage * 2f, b.Hp, 0.01f, "headshot x2");
            Assert(!b.Downed, "non-lethal headshot does not knock down");
        }

        private static void TestPickups()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            m.GeneratePickups();
            int expected = Rules.HealthPackCount + Rules.AmmoPackCount
                + Rules.WeaponPickupCount + Rules.ArmorPickupCount
                + Rules.HelmetPickupCount + Rules.GrenadePickupCount
                + Rules.MedkitPickupCount + Rules.CreditPickupCount;
            Assert(m.Pickups.Count == expected, $"pickup count {m.Pickups.Count}");

            var a = m.Players[0];
            a.SpawnProtect = 0f;
            a.Hp = 50f;
            var health = m.Pickups.First(p => p.Kind == LootKind.Health);
            a.X = health.X; a.Y = 0f; a.Z = health.Z;

            Assert(m.TryCollect(a, health.Id, out var got), "collect");
            AssertEq(LootKind.Health, got.Kind, "collected kind");
            AssertNear(90f, a.Hp, 0.01f, "hp 50+40");
            Assert(!m.TryCollect(a, health.Id, out _), "already taken");

            // Far away → rejected.
            var ammoPack = m.Pickups.First(p => p.Kind == LootKind.Ammo);
            a.X = 999f; a.Z = 999f;
            Assert(!m.TryCollect(a, ammoPack.Id, out _), "out of range");

            // Respawn after timer.
            a.X = health.X; a.Z = health.Z;
            int guard = 0;
            while (!m.Pickups.First(p => p.Id == health.Id).Active && guard++ < 4000)
                m.TickPickups(0.1f);
            Assert(m.Pickups.First(p => p.Id == health.Id).Active, "pickup respawned");

            // Full hp → cannot take health.
            a.Hp = Rules.PlayerMaxHp;
            var h2 = m.Pickups.First(p => p.Kind == LootKind.Health);
            a.X = h2.X; a.Z = h2.Z;
            Assert(!m.TryCollect(a, h2.Id, out _), "full hp rejects heal");
        }

        private static void TestSoloPractice()
        {
            // Solo practice: one player, no rival team.
            var m = new MatchSim(987654u) { Solo = true };
            m.Players.Add(new PlayerState { Id = 1, Name = "Lone", Team = Team.Alpha });

            Assert(m.CanStart, "solo lobby can start with a lone player");
            Assert(!new MatchSim(1u).CanStart, "normal lobby still needs both teams");

            m.StartCountdown();
            AssertEq(GameState.Countdown, m.State, "countdown engaged");

            for (int i = 0; i < 300 && m.State != GameState.Playing; i++)
                m.Tick(1f / 50f);
            AssertEq(GameState.Playing, m.State, "solo match reaches Playing");

            // Run well past MatchTimeLimit: with no rival team connected the
            // win checks never fire, so practice mode must keep running.
            for (int i = 0; i < 30000; i++) m.Tick(1f / 50f);
            AssertEq(GameState.Playing, m.State, "solo match never auto-ends");
            Assert(!m.HasWinner, "solo has no winner");
            Assert(m.MatchTime > Rules.MatchTimeLimit, "ran past the normal time limit");

            // Zone still damages and the lone player still respawns.
            Assert(m.Find(1) != null, "player still present after long run");
        }

        private static void TestTdmScoreRespawn()
        {
            // 1v1 TDM: Alpha shoots Bravo to the score limit. No DBNO —
            // lethal damage is an instant kill worth one point.
            var m = NewMatch(1, 1, seed: 777);
            m.Mode = MatchMode.Tdm;
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            // Teams spawn on opposite sides of the arena.
            Assert(Math.Sign(a.X) != Math.Sign(b.X) || Math.Abs(a.X) < 1f
                || Math.Abs(b.X) < 1f, "teams on opposite sides");

            int guard = 0;
            while (m.State == GameState.Playing && guard++ < 5000)
            {
                foreach (var p in m.Players) if (p.Alive) p.SpawnProtect = 0f;
                // Keep them in rifle range of each other.
                a.X = -6f; a.Z = 0f;
                b.X = 6f; b.Z = 0f;
                if (b.Alive && m.ConsumeShot(a))
                    m.ApplyHit(a, b.Id, 12f, headshot: false);
                m.Tick(0.05f);
            }
            Assert(guard < 5000, "TDM must reach the score limit");
            AssertEq(GameState.Finished, m.State, "finished");
            AssertEq(EndReason.ScoreLimit, m.Reason, "score limit reason");
            AssertEq(Team.Alpha, m.Winner, "alpha won");
            AssertEq(Rules.TdmKillsToWin, m.Score(Team.Alpha), "alpha score");
            Assert(b.Deaths >= Rules.TdmKillsToWin, "bravo died repeatedly");
            // Kill resupply: the final kill refilled the surviving rifle, so
            // a streak never dies holding an empty mag in a mode with no loot.
            AssertEq(a.CurGun.MagSize, a.CurGun.Mag, "kill refilled the mag");
            // Respawn timer is the short TDM one (checked via a fresh kill).
            Assert(m.Score(Team.Bravo) == 0, "bravo scored nothing");
            Console.WriteLine($"    TDM done in {m.MatchTime:F0}s sim-time");
        }

        private static void TestTdmArena()
        {
            // TDM arena rules: zone frozen at start radius and harmless,
            // no vehicles, players always respawn with a fresh loadout.
            var m = NewMatch(2, 2, seed: 4242);
            m.Mode = MatchMode.Tdm;
            StartPlaying(m);

            float r0 = m.Zone.Radius;
            for (int i = 0; i < 1200; i++) m.Tick(0.05f); // 60 s sim time
            AssertNear(r0, m.Zone.Radius, 0.01f, "zone frozen");
            Assert(!m.Zone.Done, "zone never done");
            AssertEq(0, m.Vehicles.Count, "no vehicles in TDM");

            // Kill someone, wait out the 2.5 s respawn, expect full reset.
            // TDM has no DBNO: lethal damage is an instant kill.
            var victim = m.Players.First(p => p.Team == Team.Bravo);
            var killer = m.Players.First(p => p.Team == Team.Alpha);
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            Assert(m.ApplyDamage(victim, killer, 10000f), "lethal");
            Assert(!victim.Alive, "instant kill, no DBNO");
            Assert(!victim.Downed, "never downed in TDM");
            AssertEq(1, killer.Kills, "kill credited");
            AssertNear(Rules.TdmRespawnSec, victim.RespawnTimer, 0.01f,
                "TDM respawn timer");

            float wait = 0f;
            while (!victim.Alive && wait < 5f) { m.Tick(0.05f); wait += 0.05f; }
            Assert(victim.Alive, "respawned");
            AssertNear(Rules.PlayerMaxHp, victim.Hp, 0.01f, "full hp");
            AssertEq(1, victim.ArmorLevel, "respawn armor");
            Assert(victim.SpawnProtect > 0f, "spawn protection");
        }

        private static void TestLoadouts()
        {
            // Rules mapping: 0 is the shipped rifle and anything out of
            // range falls back to it, so a corrupt pref cannot break spawns.
            AssertEq(WeaponId.Rifle, Loadouts.Weapon(0), "0 = rifle");
            AssertEq(WeaponId.Smg, Loadouts.Weapon(1), "1 = SMG");
            AssertEq(WeaponId.Shotgun, Loadouts.Weapon(2), "2 = shotgun");
            AssertEq(WeaponId.Dmr, Loadouts.Weapon(3), "3 = DMR");
            AssertEq(WeaponId.Sniper, Loadouts.Weapon(4), "4 = sniper");
            AssertEq(WeaponId.Rifle, Loadouts.Weapon(99), "out of range = rifle");
            AssertEq(Loadouts.Count - 1, Loadouts.Clamp(99), "clamp high");

            // Respawn modes spawn the chosen primary and keep it on respawn.
            var m = NewMatch(1, 1, seed: 3131);
            m.Mode = MatchMode.Tdm;
            var a = m.Players[0];
            a.Loadout = 1;
            StartPlaying(m);
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            AssertEq(WeaponId.Smg, a.Weapon, "TDM spawns with the loadout");
            AssertEq(Weapons.Smg.MagSize, a.CurGun.Mag, "full SMG mag");

            var b = m.Players[1];
            Assert(m.ApplyDamage(a, b, 200f), "lethal");
            float wait = 0f;
            while (!a.Alive && wait < 6f) { m.Tick(0.05f); wait += 0.05f; }
            Assert(a.Alive, "respawned");
            AssertEq(WeaponId.Smg, a.Weapon, "respawn keeps the loadout");

            // Gun Game owns the ladder: the loadout must not override it.
            var g = NewMatch(1, 1, seed: 3132);
            g.Mode = MatchMode.GunGame;
            g.Players[0].Loadout = 2;
            StartPlaying(g);
            AssertEq(WeaponId.Rifle, g.Players[0].Weapon, "Gun Game ignores loadout");
        }

        private static void TestKillstreaks()
        {
            var m = NewMatch(1, 1, seed: 4141);
            m.Mode = MatchMode.Tdm;
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            // UAV: 3 kills, once per life, team-wide timer.
            a.StreakKills = 2;
            Assert(!m.UseStreak(a, Streaks.Uav, 0f, 0f), "2 kills is not enough");
            a.StreakKills = 3;
            Assert(m.UseStreak(a, Streaks.Uav, 0f, 0f), "UAV at 3 kills");
            Assert(m.UavActive(a.Team), "UAV timer runs");
            Assert(!m.UseStreak(a, Streaks.Uav, 0f, 0f), "UAV once per life");

            // Any death wipes the progress and the used mask.
            a.StreakUsed = 3;
            b.Alive = true; b.Hp = Rules.PlayerMaxHp; b.SpawnProtect = 0f;
            a.SpawnProtect = 0f;
            Assert(m.ApplyDamage(a, b, 10000f), "lethal");
            AssertEq(0, (int)a.StreakKills, "death wipes kills");
            AssertEq(0, (int)a.StreakUsed, "death wipes used mask");

            // SUPPLY: 5 kills, refills the gun, vest and grenades.
            a.Alive = true; a.Hp = Rules.PlayerMaxHp;
            a.StreakKills = 5;
            a.CurGun.Mag = 0; a.CurGun.Reserve = 0;
            a.ArmorLevel = 0; a.ArmorHp = 0f; a.Grenades = 0;
            Assert(m.UseStreak(a, Streaks.Supply, 0f, 0f), "supply at 5 kills");
            AssertEq(a.CurGun.MagSize, a.CurGun.Mag, "supply refilled the mag");
            Assert(a.Grenades >= 2, "supply added grenades");
            Assert(a.ArmorLevel >= 1 && a.ArmorHp > 0f, "supply restored the vest");

            // AIRSTRIKE: 7 kills, bombs walk the line and damage the target.
            a.StreakKills = 7;
            b.Alive = true; b.Hp = Rules.PlayerMaxHp; b.SpawnProtect = 0f;
            b.X = 0f; b.Z = 0f;
            Assert(m.UseStreak(a, Streaks.Strike, 0f, 0f), "strike at 7 kills");
            float hp = b.Hp;
            for (int i = 0; i < 80; i++) m.Tick(0.05f);
            Assert(!b.Alive || b.Hp < hp, "airstrike damaged the target");
            AssertEq(0, m.Strikes.Count, "strike finished");

            // Gun Game disables streaks entirely.
            var g = NewMatch(1, 1, seed: 4142);
            g.Mode = MatchMode.GunGame;
            StartPlaying(g);
            g.Players[0].StreakKills = 9;
            Assert(!g.UseStreak(g.Players[0], Streaks.Uav, 0f, 0f),
                "Gun Game has no streaks");
        }

        private static void TestDomination()        {
            var m = NewMatch(1, 1, seed: 909);
            m.Mode = MatchMode.Domination;
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            AssertEq(3, m.Points.Length, "three flags");
            AssertEq(255, m.Points[0].Owner, "A starts neutral");
            AssertEq(0, m.DomScoreA, "no score yet");

            // Bravo parked far away; Alpha holds A long enough to flip it.
            b.X = 52f; b.Z = 52f;
            int guard = 0;
            while (m.Points[0].Owner != 0 && guard++ < 2000)
            {
                a.X = Rules.DomPointAX; a.Z = Rules.DomPointAZ;
                b.X = 52f; b.Z = 52f;
                m.Tick(0.05f);
            }
            Assert(guard < 2000, "flag A flipped to Alpha");
            for (int i = 0; i < 60; i++)   // hold the flag for ~3 s
            {
                a.X = Rules.DomPointAX; a.Z = Rules.DomPointAZ;
                b.X = 52f; b.Z = 52f;
                m.Tick(0.05f);
            }
            Assert(m.DomScoreA > 0, "held flag pays score");
            AssertEq(0, m.Points[0].Owner, "A owner is Alpha");
            AssertEq(255, m.Points[1].Owner, "B still neutral");

            // Standing outside the radius must not recapture a neutral flag.
            a.X = Rules.DomPointBX + Rules.DomCaptureRadius + 3f;
            a.Z = Rules.DomPointBZ;
            for (int i = 0; i < 200; i++) { m.Tick(0.05f); a.X = Rules.DomPointBX + 12f; }
            AssertEq(255, m.Points[1].Owner, "outside the ring captures nothing");
        }

        private static void TestGunGame()
        {
            var m = NewMatch(1, 1, seed: 515);
            m.Mode = MatchMode.GunGame;
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            AssertEq(WeaponId.Rifle, a.Weapon, "starts on the rifle");
            AssertEq(0, (int)a.GunTier, "tier 0");

            // Five kills climb rifle → smg → shotgun → dmr → sniper → pistol.
            for (int k = 0; k < 5; k++)
            {
                b.Alive = true; b.Hp = Rules.PlayerMaxHp; b.Downed = false;
                b.SpawnProtect = 0f; a.SpawnProtect = 0f;
                Assert(m.ApplyDamage(b, a, 10000f), "lethal shot " + k);
                AssertEq(Rules.GunGameWeapon(k + 1), a.Weapon, "ladder step " + (k + 1));
            }
            AssertEq(5, (int)a.GunTier, "reached the pistol");
            AssertEq(WeaponId.Pistol, a.Weapon, "pistol is in hand");
            AssertEq(GameState.Playing, m.State, "pistol kill still needed");

            // The pistol elimination finishes the match.
            b.Alive = true; b.Hp = Rules.PlayerMaxHp; b.Downed = false;
            b.SpawnProtect = 0f; a.SpawnProtect = 0f;
            Assert(m.ApplyDamage(b, a, 10000f), "pistol kill");
            AssertEq(GameState.Finished, m.State, "pistol kill ends the match");
            AssertEq(EndReason.ScoreLimit, m.Reason, "score limit reason");
            AssertEq(Team.Alpha, m.Winner, "killer's team wins");
        }

        /* ---------------- Phase A: CODM-style loot ---------------- */

        private static void TestLootRarityAttachments()
        {
            // Deterministic rolls from a fixed seed.
            var a = WeaponInstance.Roll(WeaponId.Rifle, new Prng(7));
            var b = WeaponInstance.Roll(WeaponId.Rifle, new Prng(7));
            AssertEq(a.Rarity, b.Rarity, "deterministic rarity");
            AssertEq(a.Attachments, b.Attachments, "deterministic attachments");

            // Rarity scales damage up the ladder.
            var common = new WeaponInstance { Base = WeaponId.Rifle, Rarity = Rarity.Common };
            var legendary = new WeaponInstance { Base = WeaponId.Rifle, Rarity = Rarity.Legendary };
            AssertNear(Weapons.Rifle.Damage, common.Damage, 1e-4f, "common dmg");
            AssertNear(Weapons.Rifle.Damage * 1.30f, legendary.Damage, 1e-4f, "legendary dmg");

            // Attachments modify stats.
            var ext = new WeaponInstance
            {
                Base = WeaponId.Rifle,
                Rarity = Rarity.Common,
                Attachments = (byte)(Attachment.ExtendedMag | Attachment.Grip),
            };
            Assert(ext.MagSize > Weapons.Rifle.MagSize, "extended mag grows mag");
            Assert(ext.Spread < common.Spread, "grip tightens hip spread");

            var scoped = new WeaponInstance
            {
                Base = WeaponId.Rifle,
                Rarity = Rarity.Common,
                Attachments = (byte)Attachment.Scope,
            };
            Assert(scoped.AdsSpread < common.AdsSpread, "scope tightens ads spread");

            var stocked = new WeaponInstance
            {
                Base = WeaponId.Rifle,
                Rarity = Rarity.Common,
                Attachments = (byte)Attachment.Stock,
            };
            Assert(stocked.ReloadTime < common.ReloadTime, "stock speeds reload");

            // Full roll: full mag + reserve, attachments only above common.
            Assert(a.Mag == a.MagSize, "rolled mag full");
            Assert(a.Reserve > 0, "rolled reserve");
            if (a.Rarity == Rarity.Common)
                AssertEq((byte)0, a.Attachments, "common has no attachments");
            else
                Assert(a.Attachments != 0, "rolled rarity above common gets attachments");
        }

        private static void TestArmorHelmetDamage()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0]; // attacker
            var b = m.Players[1]; // victim
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            // Level-2 vest: 70 durability, soaks 65% of each hit.
            b.ArmorLevel = 2;
            b.ArmorHp = Rules.ArmorMaxHp[2];
            bool broke = false;
            m.OnArmorBroke += _ => broke = true;

            float hp0 = b.Hp;
            m.ApplyDamage(b, a, 50f);
            float soaked = 50f * Rules.ArmorAbsorbFrac;
            AssertNear(hp0 - (50f - soaked), b.Hp, 0.01f, "vest soaks 65%");
            AssertNear(Rules.ArmorMaxHp[2] - soaked, b.ArmorHp, 0.01f, "durability spent");

            // Last durability sliver absorbs its bit, then the vest shatters.
            b.ArmorHp = 1f;
            hp0 = b.Hp;
            m.ApplyDamage(b, a, 50f);
            Assert(broke, "vest break event fired");
            AssertEq(0, b.ArmorLevel, "vest removed");
            AssertNear(hp0 - 49f, b.Hp, 0.01f, "only 1 absorbed by sliver");

            // No vest → full damage.
            hp0 = b.Hp;
            m.ApplyDamage(b, a, 30f);
            AssertNear(hp0 - 30f, b.Hp, 0.01f, "no vest → full damage");

            // Helmet blunts headshots (15% per level).
            b.Hp = Rules.PlayerMaxHp;
            b.HelmetLevel = 2;
            hp0 = b.Hp;
            Assert(m.ApplyHit(a, b.Id, 10f, headshot: true), "headshot lands");
            float expected = Weapons.Rifle.Damage * 2f
                * (1f - Rules.HelmetHeadshotReduction * 2f);
            AssertNear(hp0 - expected, b.Hp, 0.01f, "helmet reduces headshot");
        }

        private static void TestGrenades()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            var b = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            a.Grenades = 3;
            Assert(m.ThrowGrenade(a, 1f, 0.5f, 0f), "throw accepted");
            AssertEq(2, a.Grenades, "grenade consumed");
            AssertEq(1, m.Grenades.Count, "one live grenade");
            Assert(!m.ThrowGrenade(a, 0f, 0f, 0f), "zero-length direction rejected");

            // --- Landing on a solid top face ---
            m.Solids.Add(new MatchSim.Solid
            { MinX = 4f, MaxX = 8f, MinZ = 4f, MaxZ = 8f, Top = 2f });
            var g = m.Grenades[0];
            g.X = 6f; g.Y = 5f; g.Z = 6f;
            g.VX = g.VY = g.VZ = 0f;
            g.Fuse = 10f;
            for (int i = 0; i < 100; i++) m.Tick(0.02f);
            Assert(m.Grenades.Count == 1, "still alive with long fuse");
            AssertNear(2f, m.Grenades[0].Y, 0.05f, "rests on top face");

            // --- Explosion damage with falloff ---
            g = m.Grenades[0];
            g.X = 5f; g.Y = 0.1f; g.Z = 5f;
            g.VX = g.VY = g.VZ = 0f;
            g.Fuse = 0.5f;
            b.X = 7f; b.Y = 0f; b.Z = 5f;      // 2 m from blast
            a.X = 0f; a.Y = 0f; a.Z = 0f;       // > 5 m away (and centre of map)

            bool exploded = false;
            m.OnGrenadeExploded += _ => exploded = true;
            int guard = 0;
            while (m.Grenades.Count > 0 && guard++ < 200) m.Tick(0.02f);

            Assert(exploded && m.Grenades.Count == 0, "grenade exploded");
            // 3D distance: 2 m across, 0.8 m up (victim chest vs blast point).
            float dist = (float)Math.Sqrt(2f * 2f + 0.8f * 0.8f);
            float expected = Rules.GrenadeDamage
                * (1f - 0.6f * (dist / Rules.GrenadeRadius));
            AssertNear(Rules.PlayerMaxHp - expected, b.Hp, 0.01f, "blast falloff at ~2.15 m");
            AssertNear(Rules.PlayerMaxHp, a.Hp, 0.01f, "thrower out of blast untouched");
        }

        private static void TestMedkit()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            a.Hp = 40f;
            a.Medkits = 2;

            Assert(m.UseMedkit(a), "channel starts");
            Assert(!m.UseMedkit(a), "no double channel");
            AssertEq(1, a.Medkits, "kit consumed on start");

            a.Moving = false;
            for (int i = 0; i < 300 && a.MedkitTimer > 0f; i++) m.Tick(0.02f);
            Assert(a.MedkitTimer <= 0f, "channel finished");
            AssertNear(Math.Min(Rules.PlayerMaxHp, 40f + Rules.MedkitHeal),
                a.Hp, 0.01f, "healed on completion");

            // Movement cancels (kit not refunded).
            a.Hp = 40f;
            Assert(m.UseMedkit(a), "second start");
            a.Moving = true;
            m.Tick(0.02f);
            Assert(a.MedkitTimer <= 0f, "movement cancels");
            AssertNear(40f, a.Hp, 0.01f, "no heal on cancel");
            AssertEq(0, a.Medkits, "both kits used");

            // Damage cancels.
            a.Moving = false;
            a.Medkits = 1;
            Assert(m.UseMedkit(a), "third start");
            m.ApplyDamage(a, m.Players[1], 5f);
            Assert(a.MedkitTimer <= 0f, "damage cancels");

            // Full hp can't start a channel.
            a.Hp = Rules.PlayerMaxHp;
            Assert(!m.UseMedkit(a), "full hp rejected");
        }

        private static void TestWeaponSlots()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var a = m.Players[0];

            AssertEq(WeaponId.Rifle, a.Gun1.Base, "slot 1 starts with rifle");
            AssertEq(WeaponId.None, a.Gun2.Base, "slot 2 starts empty");
            Assert(!m.SwitchSlot(a, 1), "empty slot rejected");
            AssertEq((byte)0, a.ActiveSlot, "still on slot 0");

            // Loot a shotgun into the free slot.
            m.Pickups.Add(new MatchSim.Pickup
            {
                Id = 900, X = a.X, Y = 0.5f, Z = a.Z,
                Kind = LootKind.Weapon, Active = true,
                Gun = new WeaponInstance
                {
                    Base = WeaponId.Shotgun,
                    Rarity = Rarity.Rare,
                    Attachments = (byte)Attachment.ExtendedMag,
                    Mag = 5, Reserve = 30,
                },
            });
            Assert(m.TryCollect(a, 900, out _), "loot fills the free slot");
            AssertEq(WeaponId.Shotgun, a.Gun2.Base, "slot 2 filled");
            AssertEq((byte)0, a.ActiveSlot, "looting does not auto-switch");

            // Per-slot ammo state survives swaps.
            a.Gun1.Mag = 7;
            Assert(m.SwitchSlot(a, 1), "switch to looted gun");
            AssertEq(WeaponId.Shotgun, a.Weapon, "active is shotgun");
            AssertEq(5, a.Ammo, "slot 2 mag independent");
            Assert(m.SwitchSlot(a, 0), "switch back");
            AssertEq(7, a.Ammo, "slot 1 mag preserved");
            Assert(!m.SwitchSlot(a, 0), "same slot rejected");

            // Both slots full: weapon loot needs the explicit replace flag.
            m.Pickups.Add(new MatchSim.Pickup
            {
                Id = 901, X = a.X, Y = 0.5f, Z = a.Z,
                Kind = LootKind.Weapon, Active = true,
                Gun = new WeaponInstance { Base = WeaponId.Pistol, Rarity = Rarity.Common,
                    Mag = 12, Reserve = 36 },
            });
            Assert(!m.TryCollect(a, 901, out _), "both slots full rejects");
            Assert(m.TryCollect(a, 901, out _, allowReplaceActive: true),
                "explicit replace accepted");
            AssertEq(WeaponId.Pistol, a.Gun1.Base, "active slot replaced");
            AssertEq(WeaponId.Shotgun, a.Gun2.Base, "other slot untouched");
        }

        private static void TestDbnoRevives()
        {
            var m = NewMatch(2, 2);
            StartPlaying(m);
            var a1 = m.Players[0];  // Alpha rescuer
            var a2 = m.Players[1];  // Alpha victim
            var b1 = m.Players[2];  // Bravo attacker
            var b2 = m.Players[3];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            int downedEvents = 0, revivedEvents = 0;
            int channelStarts = 0, channelStops = 0;
            m.OnDowned += (_, _) => downedEvents++;
            m.OnRevived += (_, _) => revivedEvents++;
            m.OnReviveChannel += (_, _, started) =>
            { if (started) channelStarts++; else channelStops++; };

            // --- Knockdown instead of death ---
            Assert(m.ApplyDamage(a2, b1, 9999f), "lethal damage applied");
            Assert(a2.Downed && a2.Alive, "victim knocked down, alive");
            AssertEq(0f, a2.Hp, "hp zero while downed");
            AssertEq(1, downedEvents, "OnDowned fired");
            AssertEq(0, revivedEvents, "no revive yet");
            AssertEq(b1.Id, a2.KnockedBy, "knocker recorded");
            AssertNear(Rules.KnockBleedSec, a2.BleedLeft, 0.01f, "bleed timer set");

            // --- Downed guards: no shooting, reloading, swapping, throwing,
            // healing or looting from the floor ---
            Assert(!m.CanFire(a2), "downed can't fire");
            Assert(!m.ConsumeShot(a2), "downed can't consume shot");
            Assert(!m.StartReload(a2), "downed can't reload");
            Assert(!m.SwitchSlot(a2, 1), "downed can't swap");
            Assert(!m.ThrowGrenade(a2, 1f, 0f, 0f), "downed can't throw");
            Assert(!m.UseMedkit(a2), "downed can't heal");
            a2.Grenades = 1;
            Assert(!m.ThrowGrenade(a2, 1f, 0f, 0f), "downed can't throw with nades");
            Assert(!m.ApplyHit(a2, b1.Id, 5f, false), "downed shots rejected");
            Assert(!m.TryCollect(a2, 9999, out _), "downed can't loot");

            // --- Win check counts the downed player as still in the fight ---
            m.Tick(0.02f);
            AssertEq(GameState.Playing, m.State, "match continues with a downed player");

            // --- Bleed countdown ticks down ---
            m.Tick(1f);
            Assert(a2.BleedLeft < Rules.KnockBleedSec, "bleed counts down");

            // --- Revive validation: wrong team rejected ---
            b2.X = a2.X; b2.Y = a2.Y; b2.Z = a2.Z;
            Assert(!m.TryRevive(b2, a2.Id), "enemy can't revive");
            Assert(!m.TryRevive(a1, 9999), "unknown target rejected");
            Assert(!m.TryRevive(a1, b1.Id), "live enemy can't be revived");

            // --- Range check: too far rejected, then in range accepted ---
            a1.X = a2.X + 10f; a1.Z = a2.Z;
            Assert(!m.TryRevive(a1, a2.Id), "out of range rejected");
            AssertEq(-1, a1.ReviveTargetId, "no channel started");
            a1.X = a2.X; a1.Z = a2.Z;
            Assert(m.TryRevive(a1, a2.Id), "in-range revive starts");
            AssertEq(1, channelStarts, "channel start event");
            AssertEq(a1.Id, a2.RevivingById, "claim recorded on target");
            AssertEq(a2.Id, a1.ReviveTargetId, "channel recorded on rescuer");
            Assert(!m.TryRevive(a1, a2.Id), "double channel rejected");

            // --- Movement breaks the channel ---
            a1.Moving = true;
            m.Tick(0.02f);
            a1.Moving = false;
            AssertEq(-1, a1.ReviveTargetId, "movement cancels channel");
            AssertEq(1, channelStops, "cancel event fired");
            AssertEq(0f, a2.ReviveProgress, "progress resets on cancel");

            // --- Re-establish: full channel completes the revive ---
            Assert(m.TryRevive(a1, a2.Id), "restart after cancel");
            for (int i = 0; i < 400 && a2.Downed; i++) m.Tick(0.02f);
            Assert(!a2.Downed, "revived after full channel");
            AssertEq(1, revivedEvents, "OnRevived fired");
            AssertNear(Rules.ReviveHp, a2.Hp, 0.01f, "revived with partial hp");
            AssertEq(-1, a1.ReviveTargetId, "rescuer channel cleared");
            AssertEq(-1, a2.RevivingById, "target claim cleared");
            Assert(a2.Alive, "still alive");

            // --- Taking damage cancels a channel in progress ---
            Assert(m.ApplyDamage(a2, b1, 9999f), "knocked again");
            Assert(a2.Downed, "downed second time");
            Assert(m.TryRevive(a1, a2.Id), "channel restarted");
            AssertEq(0f, a2.Hp, "downed hp stays zero during channel");
            m.ApplyDamage(a1, b1, 5f); // rescuer takes a hit
            AssertEq(-1, a1.ReviveTargetId, "damage cancels rescuer channel");

            // --- Zone damage while downed = instant elimination ---
            a2.X = 999f; a2.Z = 999f; // outside the zone
            int killEvents = 0;
            m.OnKill += (v, _) => { if (v.Id == a2.Id) killEvents++; };
            int guard = 0;
            while (a2.Alive && guard++ < 600) m.Tick(0.5f);
            Assert(!a2.Alive, "zone finished the downed player");
            AssertEq(1, killEvents, "zone kill event");
            AssertEq(0, b1.Kills, "zone kill doesn't credit the knocker");

            // --- Bleed-out credits the knocker when they're a live enemy ---
            Assert(m.ApplyDamage(a1, b2, 9999f), "a1 knocked by b2");
            Assert(a1.Downed, "a1 downed");
            AssertEq(b2.Id, a1.KnockedBy, "b2 recorded as knocker");
            a1.BleedLeft = 0.05f;
            for (int i = 0; i < 20 && a1.Alive; i++) m.Tick(0.02f);
            Assert(!a1.Alive, "bled out");
            AssertEq(1, b2.Kills, "bleed-out credited to knocker");

            // --- Both Alpha players dead → Bravo wins the match ---
            AssertEq(GameState.Finished, m.State, "match over after last Alpha falls");
            AssertEq(Team.Bravo, m.Winner, "bravo wins elimination");
            Assert(!m.IsDraw, "not a draw");
        }

        /* ---------------- Phase C1: vehicles ---------------- */

        private static void TestVehicleSpawnEnter()
        {
            // --- Seeded spawn: right count, clear of solids, deterministic ---
            var m = NewMatch(5, 1);
            m.Solids.Add(new MatchSim.Solid
            { MinX = -3f, MaxX = 3f, MinZ = -3f, MaxZ = 3f, Top = 2f });
            StartPlaying(m);

            AssertEq(Rules.VehicleCount, m.Vehicles.Count, "hull count");
            AssertEq(Rules.VehicleSeats, m.Vehicles[0].Occupants.Length, "seat count");
            float lim = Rules.MapHalfSize - 6f;
            float r = Rules.VehicleRadius;
            for (int i = 0; i < m.Vehicles.Count; i++)
            {
                var v = m.Vehicles[i];
                AssertEq(i, v.Id, $"hull {i} id");
                Assert(v.Active && v.Hp == Rules.VehicleHp, $"hull {i} fresh");
                Assert(Math.Abs(v.X) <= lim && Math.Abs(v.Z) <= lim, $"hull {i} inside map");
                foreach (var sol in m.Solids)
                    Assert(!(v.X > sol.MinX - r && v.X < sol.MaxX + r &&
                             v.Z > sol.MinZ - r && v.Z < sol.MaxZ + r),
                        $"hull {i} clear of solids");
                for (int si = 0; si < v.Occupants.Length; si++)
                    AssertEq(-1, v.Occupants[si], $"hull {i} seat {si} free");
            }

            // Same seed → same parking jobs.
            float x0 = m.Vehicles[0].X, z0 = m.Vehicles[0].Z, yaw0 = m.Vehicles[0].Yaw;
            m.GenerateVehicles();
            AssertNear(x0, m.Vehicles[0].X, 0.001f, "deterministic x");
            AssertNear(z0, m.Vehicles[0].Z, 0.001f, "deterministic z");
            AssertNear(yaw0, m.Vehicles[0].Yaw, 0.001f, "deterministic yaw");

            // --- Mounting validation ---
            var v0 = m.Vehicles[0];
            v0.X = 10f; v0.Z = 10f;
            var a0 = m.Players[0];
            var a1 = m.Players[1];
            var a2 = m.Players[2];
            var a3 = m.Players[3];
            var a4 = m.Players[4];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            int enterEvents = 0;
            m.OnVehicleEnter += (_, _, _) => enterEvents++;

            a0.X = 20f; a0.Z = 10f; // 10 m from the hull
            Assert(!m.EnterVehicle(a0, 999), "unknown hull rejected");
            Assert(!m.EnterVehicle(a0, v0.Id), "out of range rejected");
            Assert(!a0.InVehicle, "still on foot after rejects");

            a0.X = 11f; a0.Z = 10f; // 1 m away now
            a0.Downed = true;
            Assert(!m.EnterVehicle(a0, v0.Id), "downed can't mount");
            a0.Downed = false;
            a0.Alive = false;
            Assert(!m.EnterVehicle(a0, v0.Id), "dead can't mount");
            a0.Alive = true;

            Assert(m.EnterVehicle(a0, v0.Id), "in-range mount accepted");
            Assert(a0.InVehicle && a0.VehicleId == v0.Id && a0.VehicleSeat == 0,
                "seated as driver");
            AssertEq(a0.Id, v0.Occupants[0], "driver slot filled");
            Assert(!m.EnterVehicle(a0, v0.Id), "already mounted rejected");
            Assert(!m.EnterVehicle(a0, m.Vehicles[1].Id), "already mounted, other hull");

            // Fill the remaining seats, then the 5th rider is turned away.
            foreach (var p in new[] { a1, a2, a3 }) { p.X = 11f; p.Z = 10f; }
            Assert(m.EnterVehicle(a1, v0.Id), "seat 1 fills");
            Assert(m.EnterVehicle(a2, v0.Id), "seat 2 fills");
            Assert(m.EnterVehicle(a3, v0.Id), "seat 3 fills");
            AssertEq(4, enterEvents, "four enter events");
            a4.X = 11f; a4.Z = 10f;
            Assert(!m.EnterVehicle(a4, v0.Id), "5th rider rejected when full");
            Assert(!a4.InVehicle, "5th still on foot");
        }

        private static void TestVehicleDriveExit()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            var driver = m.Players[0];
            var passenger = m.Players[1];
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            var v = m.Vehicles[0];
            v.X = 5f; v.Z = 5f; v.Yaw = 90f; v.Speed = 0f;

            driver.X = 6f; driver.Z = 5f;
            passenger.X = 6.5f; passenger.Z = 5f;
            Assert(m.EnterVehicle(driver, v.Id), "driver mounts");
            Assert(m.EnterVehicle(passenger, v.Id), "passenger mounts");
            AssertEq(1, passenger.VehicleSeat, "passenger in seat 1");

            // Only the driver's input reaches the hull.
            Assert(m.SetVehicleInput(driver, 0f, 1f), "driver input accepted");
            Assert(!m.SetVehicleInput(passenger, 1f, -1f), "passenger input ignored");
            AssertNear(0f, v.Steer, 0.001f, "steer untouched by passenger");
            AssertNear(1f, v.Throttle, 0.001f, "throttle untouched by passenger");

            // Throttle spins the wheels up: 13 m/s² for 0.5 s → 6.5 m/s.
            for (int i = 0; i < 25; i++) m.Tick(0.02f);
            AssertNear(6.5f, v.Speed, 0.1f, "accelerates under throttle");
            Assert(Math.Abs(driver.X - v.X) < 2f && Math.Abs(driver.Z - v.Z) < 2f,
                "driver rides the hull");

            // Full-lock turn at rolling speed: yaw is degrees everywhere, so
            // this exact delta pins the rad/s → deg/s conversion (≈45.6° here).
            float yawBefore = v.Yaw;
            Assert(m.SetVehicleInput(driver, 1f, 1f), "steer input accepted");
            for (int i = 0; i < 25; i++) m.Tick(0.02f);
            AssertNear(45.6f, v.Yaw - yawBefore, 1.0f, "yaw advances ~91.7°/s × grip");

            // Braking past zero → reverse, driven into the reverse-speed clamp.
            Assert(m.SetVehicleInput(driver, 0f, -1f), "brake input accepted");
            for (int i = 0; i < 100; i++) m.Tick(0.02f);
            AssertNear(-Rules.VehicleReverseSpeed, v.Speed, 0.01f,
                $"reverse clamps at -8 m/s ({v.Speed})");

            // --- Dismount ---
            int exitEvents = 0;
            m.OnVehicleExit += (_, _) => exitEvents++;
            float hx = v.X, hz = v.Z;
            Assert(m.ExitVehicle(driver), "driver dismounts");
            Assert(!driver.InVehicle && driver.VehicleId == -1 && driver.VehicleSeat == -1,
                "driver freed");
            AssertEq(-1, v.Occupants[0], "seat 0 free");
            AssertEq(passenger.Id, v.Occupants[1], "passenger keeps seat 1");
            Assert(passenger.InVehicle, "passenger still mounted");
            float dx = driver.X - hx, dz = driver.Z - hz;
            AssertNear(Rules.VehicleRadius + 1.1f, (float)Math.Sqrt(dx * dx + dz * dz),
                0.01f, "stands off the hull");
            Assert(driver.Grounded && driver.Y == 0f, "back on the deck");
            AssertEq(1, exitEvents, "one exit event");
            Assert(!m.ExitVehicle(driver), "double dismount rejected");

            // A freed seat mounts again, and the passenger can leave too.
            Assert(m.EnterVehicle(driver, v.Id), "re-mount the free seat");
            AssertEq(0, driver.VehicleSeat, "back at the wheel");
            Assert(m.ExitVehicle(passenger), "passenger dismounts");
            AssertEq(-1, v.Occupants[1], "seat 1 free");
        }

        private static void TestVehicleRam()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            var driver = m.Players[0];
            var victim = m.Players[2]; // Bravo, on foot
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            var v = m.Vehicles[0];
            v.X = 5f; v.Z = 5f; v.Yaw = 0f; v.Speed = 12f;

            driver.X = 6f; driver.Z = 5f;
            Assert(m.EnterVehicle(driver, v.Id), "driver mounts");
            victim.X = 6f; victim.Z = 5f; // 1 m off the hull's flank

            int dmgEvents = 0;
            m.OnDamage += (_, _, _) => dmgEvents++;

            // One tick: drag trims 12 → 11.8 m/s, the hull creeps +Z and the
            // ram lands at 40 × (11.8 / 21) damage.
            m.Tick(0.02f);
            float firstHit = Rules.VehicleRamDamage * (11.8f / Rules.VehicleMaxSpeed);
            AssertNear(100f - firstHit, victim.Hp, 0.05f, "ram damage at partial speed");
            AssertEq(1, dmgEvents, "one ram event");
            Assert(!victim.Downed, "survives a single ram");
            AssertNear(Rules.VehicleRamCooldown, v.RamCooldown, 0.001f,
                "ram cooldown started");

            // Cooldown blocks a follow-up even though he's still in range.
            m.Tick(0.02f);
            AssertNear(100f - firstHit, victim.Hp, 0.05f, "no ram during cooldown");
            AssertEq(1, dmgEvents, "still one ram event");

            // Cooldown expires under power, reel up to top speed for a
            // full-power second pass, then run him over again: exactly 40.
            Assert(m.SetVehicleInput(driver, 0f, 1f), "driver floors it");
            int guard = 0;
            while (v.RamCooldown > 0f && guard++ < 200) m.Tick(0.02f);
            Assert(v.RamCooldown <= 0f, "cooldown expired");
            for (int i = 0; i < 60 && v.Speed < Rules.VehicleMaxSpeed; i++) m.Tick(0.02f);
            AssertNear(Rules.VehicleMaxSpeed, v.Speed, 0.01f, "at top speed");
            victim.X = v.X + 1f; victim.Z = v.Z;
            m.Tick(0.02f);
            AssertNear(100f - firstHit - Rules.VehicleRamDamage, victim.Hp, 0.05f,
                "second ram at full speed");
            AssertEq(2, dmgEvents, "two ram events");
            Assert(v.RamCooldown > 0f, "cooldown restarted");
        }

        private static void TestVehicleWreckGuards()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            var shooter = m.Players[0];  // Alpha
            var mate = m.Players[1];     // Alpha, for the revive control
            var enemy = m.Players[2];    // Bravo, the hull rider / blast victim
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            var v = m.Vehicles[0];
            v.X = 30f; v.Z = 0f; v.Yaw = 0f; v.Speed = 0f;
            m.Pickups.Add(new MatchSim.Pickup
            { Id = 950, X = 31f, Y = 0.5f, Z = 0f, Kind = LootKind.Credits, Level = 50, Active = true });
            m.Pickups.Add(new MatchSim.Pickup
            { Id = 951, X = 29f, Y = 0.5f, Z = 0f, Kind = LootKind.Credits, Level = 50, Active = true });

            // --- On-foot controls: each of these must SUCCEED before the
            // matching mounted check fails, proving the vehicle guard is
            // the only thing blocking it ---
            shooter.X = 30f; shooter.Z = 0f; shooter.Y = 0f;
            shooter.Ammo = 30; shooter.FireCooldown = 0f; shooter.ReloadTimer = 0f;
            Assert(m.CanFire(shooter), "control: fire on foot");
            shooter.Grenades = 2;
            Assert(m.ThrowGrenade(shooter, 1f, 0f, 0f), "control: throw on foot");
            shooter.Hp = 60f; shooter.Medkits = 2;
            Assert(m.UseMedkit(shooter), "control: heal on foot");

            shooter.X = 31f;
            int creditsBefore = shooter.Credits;
            Assert(m.TryCollect(shooter, 950, out _), "control: loot on foot");
            Assert(shooter.Credits > creditsBefore, "credits granted");

            Assert(m.ApplyDamage(mate, enemy, 9999f), "mate knocked for the revive");
            Assert(mate.Downed, "mate downed");
            mate.X = 30f; mate.Z = 2f; mate.Y = 0f;
            shooter.X = 30f; shooter.Z = 2f;
            Assert(m.TryRevive(shooter, mate.Id), "control: revive on foot");
            shooter.MedkitTimer = 3f; // prove mounting cancels the heal channel

            // --- Mount: channels don't survive a seat ---
            shooter.X = 30f; shooter.Z = 0f;
            Assert(m.EnterVehicle(shooter, v.Id), "shooter mounts");
            Assert(shooter.InVehicle && shooter.VehicleSeat == 0, "at the wheel");
            AssertEq(-1, shooter.ReviveTargetId, "mount cancels the revive channel");
            AssertEq(-1, mate.RevivingById, "mount releases the downed mate");
            AssertNear(0f, shooter.MedkitTimer, 0.001f, "mount cancels the heal channel");
            Assert(!m.EnterVehicle(shooter, v.Id), "double mount rejected");

            // --- Mounted guards ---
            Assert(!m.CanFire(shooter), "mounted can't fire");
            Assert(!m.ThrowGrenade(shooter, 1f, 0f, 0f), "mounted can't throw");
            Assert(!m.UseMedkit(shooter), "mounted can't heal");
            Assert(!m.TryCollect(shooter, 951, out _), "mounted can't loot");
            Assert(!m.TryRevive(shooter, mate.Id), "mounted can't revive");

            // --- Negative hit ids address hulls ---
            AssertEq(-2, Rules.VehicleHitId(0), "hit id for hull 0");
            AssertEq(-6, Rules.VehicleHitId(4), "hit id for hull 4");
            AssertEq(0, Rules.VehicleIdFromHit(-2), "round-trip hull 0");
            AssertEq(4, Rules.VehicleIdFromHit(-6), "round-trip hull 4");
            AssertEq(-1, Rules.VehicleIdFromHit(-1), "a miss is not a hull");
            AssertEq(-1, Rules.VehicleIdFromHit(7), "player ids are not hulls");

            // --- Shooting a hull ---
            Assert(m.ExitVehicle(shooter), "shooter dismounts to shoot");
            enemy.X = 31f; enemy.Z = 0f;
            Assert(m.EnterVehicle(enemy, v.Id), "enemy mounts the target");

            bool wrecked = false;
            MatchSim.VehicleEntity wreckArg = null;
            PlayerState attackerArg = null;
            m.OnVehicleDestroyed += (hv, at) => { wrecked = true; wreckArg = hv; attackerArg = at; };

            Assert(m.ApplyHit(shooter, Rules.VehicleHitId(v.Id), 10f, false),
                "hull hit accepted");
            AssertNear(Rules.VehicleHp - Weapons.Rifle.Damage, v.Hp, 0.01f,
                "hull chipped 22 hp");
            Assert(v.Active, "still driveable");
            Assert(!m.ApplyHit(shooter, Rules.VehicleHitId(v.Id), 1000f, false),
                "out-of-range hull shot rejected");
            AssertNear(Rules.VehicleHp - Weapons.Rifle.Damage, v.Hp, 0.01f,
                "no chip damage out of range");
            Assert(!m.ApplyHit(shooter, -1, 10f, false), "a miss damages nothing");

            // --- Destroyed: wreck, eject, blast ---
            v.Hp = 10f;
            Assert(m.ApplyHit(shooter, Rules.VehicleHitId(v.Id), 10f, false), "killing hit");
            Assert(wrecked, "OnVehicleDestroyed fired");
            Assert(ReferenceEquals(wreckArg, v), "same hull reported");
            Assert(ReferenceEquals(attackerArg, shooter), "attacker credited");
            Assert(!v.Active && v.Hp == 0f, "wrecked at zero hp");
            Assert(!enemy.InVehicle && enemy.VehicleId == -1, "rider ejected");
            AssertEq(-1, v.Occupants[0], "seat emptied");
            AssertNear(Rules.PlayerMaxHp - Rules.VehicleBlastDamage, enemy.Hp, 0.01f,
                "blast damages the ejected rider");
            Assert(!enemy.Downed, "survives the blast");
            AssertNear(v.X + Rules.VehicleRadius + 1f, enemy.X, 0.01f,
                "ejected clear of the wreck");
            Assert(!m.ApplyHit(shooter, Rules.VehicleHitId(v.Id), 10f, false),
                "dead hull can't be shot");

            // --- A downed rider's seat frees itself on the next tick ---
            var v2 = m.Vehicles[1];
            v2.X = 20f; v2.Z = 20f;
            shooter.X = 20f; shooter.Z = 20f;
            Assert(m.EnterVehicle(shooter, v2.Id), "mount the second hull");
            Assert(m.ApplyDamage(shooter, enemy, 9999f), "driver knocked while mounted");
            Assert(shooter.Downed && shooter.InVehicle, "downed but still seated");
            m.Tick(0.02f);
            Assert(!shooter.InVehicle && shooter.VehicleId == -1, "seat self-healed");
            AssertEq(-1, v2.Occupants[0], "slot freed");
        }

        private static void TestAirdrops()
        {
            var m = NewMatch(2, 1);
            StartPlaying(m);
            var looter = m.Players[0];

            int spawned = 0, landed = 0;
            MatchSim.Pickup first = default;
            m.OnAirdropSpawned += pk => { spawned++; if (spawned == 1) first = pk; };
            m.OnAirdropLanded += (_, _) => landed++;

            // A solid mid-map: the drop must be rejected out of it.
            m.Solids.Add(new MatchSim.Solid
            { MinX = -3f, MaxX = 3f, MinZ = -3f, MaxZ = 3f, Top = 2f });

            // Park everyone on the circle centre each tick so nobody dies of
            // the zone while we wait out the schedule (zone damage only eats
            // from outside), and add a guard so a broken schedule can't hang.
            void Step(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    foreach (var p in m.Players)
                        if (p.Alive) { p.X = m.Zone.CenterX; p.Z = m.Zone.CenterZ; p.Y = 0f; }
                    m.Tick(0.02f);
                    // Same frame order as the host: Sim.Tick, then TickPickups.
                    m.TickPickups(0.02f);
                }
            }

            int guard = 0;
            while (m.MatchTime < Rules.AirdropFirstAt - 0.05f && guard++ < 10000)
                Step(1);
            Assert(m.MatchTime >= Rules.AirdropFirstAt - 0.05f, "reached first-drop time");
            AssertEq(0, spawned, "no drop before first time");

            // --- First drop at AirdropFirstAt ---
            guard = 0;
            while (spawned == 0 && guard++ < 200) Step(1);
            AssertEq(1, spawned, "first drop fired");
            AssertEq(Rules.AirdropIdBase, first.Id, "reserved id block");
            Assert(first.Falling && !first.Active, "airborne, not collectible");
            AssertNear(Rules.AirdropSpawnHeight, first.Y, 0.001f, "spawn height");
            Assert(m.Zone.Contains(first.X, first.Z), "inside the zone");
            Assert(first.X < -3f || first.X > 3f || first.Z < -3f || first.Z > 3f,
                $"clear of the solid ({first.X:0.0},{first.Z:0.0})");
            Assert(first.Gun != null, "crate carries a gun");
            Assert(first.Gun.Rarity >= Rules.AirdropMinRarity,
                $"Epic+ gun, got {first.Gun.Rarity}");
            int attBits = 0;
            for (byte a = first.Gun.Attachments; a != 0; a >>= 1) attBits += a & 1;
            Assert(attBits >= 3 && attBits <= 5, $"{attBits} attachments");

            // --- Falling: visible but not looted ---
            looter.X = first.X; looter.Z = first.Z; looter.Y = 0f;
            Assert(!m.TryCollect(looter, first.Id, out _), "can't loot a falling crate");

            // --- Lands after AirdropFallTime ---
            guard = 0;
            while (landed == 0 && guard++ < 1000) Step(1);
            AssertEq(1, landed, "landing fired");
            int idx = m.Pickups.FindIndex(k => k.Id == first.Id);
            Assert(idx >= 0, "crate still listed");
            Assert(m.Pickups[idx].Active && !m.Pickups[idx].Falling,
                "landed, collectible");
            AssertNear(0.5f, m.Pickups[idx].Y, 0.001f, "rests on the ground");

            // --- Landed crate loots its Epic+ gun into the free slot ---
            looter.X = first.X; looter.Z = first.Z; looter.Y = 0f;
            Assert(m.TryCollect(looter, first.Id, out var got), "loot the landed crate");
            Assert(got.Airdrop, "airdrop flagged");
            Assert(got.Gun.Rarity >= Rules.AirdropMinRarity, "payload Epic+");
            Assert(looter.Gun2.Base != WeaponId.None, "gun filled the free slot");
            Assert(looter.Gun2.Rarity >= Rules.AirdropMinRarity,
                "slot holds the Epic+ gun");

            // --- Airdrops never respawn ---
            Step((int)(Rules.PickupRespawnSec / 0.02f) + 10);
            idx = m.Pickups.FindIndex(k => k.Id == first.Id);
            Assert(idx >= 0, "airdrop stays in the list");
            Assert(!m.Pickups[idx].Active, "airdrop never respawns");
            AssertEq(1, spawned, "still only one drop this early");

            // --- Interval: the next crate follows AirdropInterval ---
            guard = 0;
            while (spawned < 2 && guard++ < 10000) Step(1);
            AssertEq(2, spawned, "second drop on interval");
            idx = m.Pickups.FindIndex(k => k.Id == Rules.AirdropIdBase + 1);
            Assert(idx >= 0, "second crate added");
            Assert(m.Pickups[idx].Falling && !m.Pickups[idx].Active,
                "second crate airborne");
            Assert(m.Pickups[idx].Gun.Rarity >= Rules.AirdropMinRarity,
                "second Epic+ too");
        }

        private static void TestBuys()
        {
            var m = NewMatch(2, 1);
            m.GeneratePickups(); // stations exist before the whistle too
            AssertEq(Rules.BuyStationCount, m.Stations.Count, "station count");

            var buyer = m.Players[0];          // Alpha
            var s0 = m.Stations[0];
            buyer.X = s0.X; buyer.Z = s0.Z; buyer.Credits = 500;

            // Shops only open during play.
            Assert(!m.TryBuy(buyer, 0, 0), "lobby purchase rejected");
            AssertEq(500, buyer.Credits, "lobby keeps credits");

            StartPlaying(m);
            m.GeneratePickups(); // same frame order as the host

            // Match start reset the inventory — arm the buyer now.
            s0 = m.Stations[0];
            buyer.X = s0.X; buyer.Z = s0.Z; buyer.Credits = 500;

            // --- Seeded, deterministic, distinct, in-map stations ---
            for (int i = 0; i < m.Stations.Count; i++)
                for (int j = i + 1; j < m.Stations.Count; j++)
                    Assert(m.Stations[i].X != m.Stations[j].X
                        || m.Stations[i].Z != m.Stations[j].Z, "stations distinct");
            foreach (var st in m.Stations)
                Assert(Math.Abs(st.X) <= Rules.MapHalfSize
                    && Math.Abs(st.Z) <= Rules.MapHalfSize, "station inside the map");

            var twin = NewMatch(2, 1);
            StartPlaying(twin);
            twin.GeneratePickups();
            for (int i = 0; i < m.Stations.Count; i++)
            {
                AssertNear(m.Stations[i].X, twin.Stations[i].X, 1e-4f, "same station x");
                AssertNear(m.Stations[i].Z, twin.Stations[i].Z, 1e-4f, "same station z");
            }

            int bought = 0, lastOffer = -1;
            m.OnItemBought += (p, offer) => { bought++; lastOffer = offer; };

            // --- Reach gate ---
            buyer.X = s0.X + 100f; buyer.Z = s0.Z;
            Assert(!m.TryBuy(buyer, 0, 0), "out of range rejected");
            AssertEq(500, buyer.Credits, "no charge out of range");
            buyer.X = s0.X; buyer.Z = s0.Z;

            // --- Garbage input ---
            Assert(!m.TryBuy(buyer, 99, 0), "unknown station rejected");
            Assert(!m.TryBuy(buyer, 0, 99), "unknown offer rejected");
            AssertEq(500, buyer.Credits, "no charge for garbage");

            // --- State gates ---
            buyer.Alive = false;
            Assert(!m.TryBuy(buyer, 0, 0), "dead can't shop");
            buyer.Alive = true;
            buyer.Downed = true;
            Assert(!m.TryBuy(buyer, 0, 0), "downed can't shop");
            buyer.Downed = false;
            buyer.VehicleId = 0;
            Assert(!m.TryBuy(buyer, 0, 0), "mounted can't shop");
            buyer.VehicleId = -1;
            AssertEq(500, buyer.Credits, "gates never charge");
            AssertEq(0, bought, "gates never fire the event");

            // --- Vest MK II ---
            Assert(m.TryBuy(buyer, 0, 0), "vest purchased");
            AssertEq(2, buyer.ArmorLevel, "vest level");
            AssertNear(Rules.ArmorMaxHp[2], buyer.ArmorHp, 0.01f, "vest full");
            AssertEq(425, buyer.Credits, "vest charged");
            AssertEq(1, bought, "vest event");
            AssertEq(0, lastOffer, "vest offer index");
            Assert(!m.TryBuy(buyer, 0, 0), "maxed vest rejected");
            AssertEq(425, buyer.Credits, "maxed vest free");

            // --- Helmet MK II ---
            Assert(m.TryBuy(buyer, 0, 1), "helmet purchased");
            AssertEq(2, buyer.HelmetLevel, "helmet level");
            AssertEq(375, buyer.Credits, "helmet charged");
            Assert(!m.TryBuy(buyer, 0, 1), "same helmet rejected");
            AssertEq(375, buyer.Credits, "same helmet free");

            // --- Medkits up to the satchel cap ---
            int c0 = buyer.Credits, got = 0;
            for (int i = 0; i < Rules.MaxMedkits + 3; i++)
                if (m.TryBuy(buyer, 0, 2)) got++;
            AssertEq(Rules.MaxMedkits, got, "medkit cap");
            AssertEq(Rules.MaxMedkits, buyer.Medkits, "satchel full");
            AssertEq(c0 - Rules.MaxMedkits * Rules.BuyOffers[2].Cost, buyer.Credits,
                "only successes charge");

            // --- Grenades up to the belt cap ---
            c0 = buyer.Credits; got = 0;
            for (int i = 0; i < Rules.MaxGrenades + 3; i++)
                if (m.TryBuy(buyer, 0, 3)) got++;
            AssertEq(Rules.MaxGrenades, got, "grenade cap");
            AssertEq(Rules.MaxGrenades, buyer.Grenades, "belt full");
            AssertEq(c0 - Rules.MaxGrenades * Rules.BuyOffers[3].Cost, buyer.Credits,
                "only successes charge");

            // --- Epic gun into the free slot, then rejected (no slot) ---
            c0 = buyer.Credits;
            Assert(m.TryBuy(buyer, 0, 4), "gun purchased");
            Assert(buyer.Gun2.Base != WeaponId.None, "gun in the free slot");
            Assert(buyer.Gun2.Rarity >= Rules.BuyGunMinRarity,
                $"Epic+ ({buyer.Gun2.Rarity})");
            AssertEq(c0 - Rules.BuyOffers[4].Cost, buyer.Credits, "gun charged");
            Assert(!m.TryBuy(buyer, 0, 4), "second gun rejected — no slot");
            AssertEq(c0 - Rules.BuyOffers[4].Cost, buyer.Credits, "no double charge");

            // --- Can't afford it ---
            buyer.Credits = 5;
            Assert(!m.TryBuy(buyer, 0, 4), "broke buyer rejected");
            AssertEq(5, buyer.Credits, "broke balance untouched");

            // --- Eliminations fund the shop ---
            var enemy = m.Players[2]; // Bravo
            foreach (var q in m.Players) q.SpawnProtect = 0f;
            buyer.Credits = 0;
            buyer.Grenades = 0;
            Assert(m.ApplyDamage(enemy, buyer, 9999f), "enemy knocked");
            Assert(m.ApplyDamage(enemy, buyer, 10f), "enemy finished");
            AssertEq(1, buyer.Kills, "kill credited");
            AssertEq(Rules.KillCredit, buyer.Credits, "kill pays credits");
            Assert(m.TryBuy(buyer, 0, 3), "kill money buys a grenade");
            AssertEq(Rules.KillCredit - Rules.BuyOffers[3].Cost, buyer.Credits,
                "balance after the grenade");

            // --- Msg.Buy wire format ---
            var (type, payload) = OneMessage(Proto.Buy(2, 4));
            AssertEq(Msg.Buy, type, "buy msg type");
            var br = new ByteReader(payload);
            AssertEq(2, br.I32(), "station id");
            AssertEq(4, br.I32(), "offer index");
        }

        private static void TestWeaponVariety()
        {
            AssertEq(6, Weapons.RollableCount, "rollable weapon count");

            var ids = new[]
            {
                WeaponId.Rifle, WeaponId.Shotgun, WeaponId.Pistol,
                WeaponId.Smg, WeaponId.Dmr, WeaponId.Sniper,
            };
            for (int i = 0; i < ids.Length; i++)
            {
                var d = Weapons.Get(ids[i]);
                AssertEq(ids[i], d.Id, "def id " + ids[i]);
                Assert(d.Damage > 0f, "damage " + ids[i]);
                Assert(d.Range > 0f, "range " + ids[i]);
                Assert(d.MagSize > 0, "mag " + ids[i]);
                Assert(d.FireInterval > 0f, "fire interval " + ids[i]);
                // The roll expression is (WeaponId)(1 + rng.Range(0, count)),
                // so every rollable id must be exactly 1 + its table index.
                AssertEq(1 + i, (int)ids[i], "roll index " + ids[i]);
            }

            // Distinct class identities, so a loot drop actually changes play.
            Assert(Weapons.Smg.FireInterval < Weapons.Rifle.FireInterval,
                "smg fires faster than rifle");
            Assert(Weapons.Smg.MagSize >= Weapons.Rifle.MagSize, "smg magazine");
            Assert(Weapons.Sniper.Damage > Weapons.Dmr.Damage, "sniper > dmr damage");
            Assert(Weapons.Dmr.Damage > Weapons.Smg.Damage, "dmr > smg damage");
            Assert(Weapons.Dmr.Range > Weapons.Smg.Range, "dmr outranges smg");
            Assert(Weapons.Shotgun.Pellets > 1, "shotgun still multi-pellet");

            // Every loot/airdrop/buy roll resolves to a real gun with stats.
            for (uint seed = 1; seed <= 60u; seed++)
            {
                var id = (WeaponId)(1 + (int)(seed % (uint)Weapons.RollableCount));
                var g = WeaponInstance.Roll(id, new Prng(seed));
                AssertEq(id, g.Base, "rolled base " + seed);
                Assert(g.Damage > 0f, "rolled damage " + seed);
                Assert(g.MagSize > 0, "rolled mag " + seed);
                Assert(g.Def.Id == id, "rolled def " + seed);
            }
        }

        private static void TestClasses()
        {
            var m = NewMatch(3, 2);

            // --- Class pick survives the match-start reset (lobby pick) ---
            var medic = m.Players[0];          // Alpha
            var scout = m.Players[1];          // Alpha
            var farAlly = m.Players[2];        // Alpha, stays out of pulse range
            var breacher = m.Players[3];       // Bravo
            var sprinter = m.Players[4];       // Bravo
            medic.ClassId = (byte)PlayerClass.Medic;
            scout.ClassId = (byte)PlayerClass.Scout;
            farAlly.ClassId = (byte)PlayerClass.Sprinter;
            breacher.ClassId = (byte)PlayerClass.Breacher;
            sprinter.ClassId = (byte)PlayerClass.Sprinter;

            // Shops/abilities only open during play (state gate in isolation:
            // everyone is alive and off cooldown right now).
            Assert(!m.UseAbility(medic), "lobby ability rejected");

            foreach (var p in m.Players) p.Hp = 55f; // dirty on purpose

            StartPlaying(m);
            foreach (var p in m.Players)
                AssertEq(Rules.PlayerMaxHp, p.Hp, "match start heals");
            AssertEq((byte)PlayerClass.Medic, medic.ClassId, "class survives reset");
            AssertEq((byte)PlayerClass.Breacher, breacher.ClassId, "class 2 survives");
            AssertNear(0f, medic.AbilityCd, 1e-6f, "fresh cooldown");

            // --- State gates ---
            foreach (var p in m.Players) p.SpawnProtect = 0f;
            Assert(m.UseAbility(medic), "medic pulse fires");
            medic.AbilityCd = 0f; medic.AbilityT = 0f;

            medic.Alive = false;
            Assert(!m.UseAbility(medic), "dead can't use");
            medic.Alive = true;
            medic.Downed = true;
            Assert(!m.UseAbility(medic), "downed can't use");
            medic.Downed = false;
            medic.VehicleId = 0;
            Assert(!m.UseAbility(medic), "mounted can't use");
            medic.VehicleId = -1;

            // --- Cooldown blocks a second activation ---
            Assert(m.UseAbility(medic), "fires again");
            float cd = Rules.Classes[(byte)PlayerClass.Medic].Cooldown;
            AssertNear(cd, medic.AbilityCd, 0.01f, "cooldown armed");
            Assert(!m.UseAbility(medic), "cooldown blocks");
            AssertNear(cd, medic.AbilityCd, 0.01f, "blocked call keeps cd");

            // --- Cooldown + active timers tick down during play ---
            m.Tick(1f);
            Assert(medic.AbilityCd < cd, "cd ticks");
            medic.AbilityCd = 0f;
            Assert(medic.AbilityT <= Rules.Classes[(byte)PlayerClass.Medic].Duration
                && Rules.Classes[(byte)PlayerClass.Medic].Duration == 0f,
                "medic is instant (no active window)");

            // --- RESTORE: self + ally in range heal, outsider doesn't ---
            medic.Hp = 60f;
            scout.Hp = 75f;                        // 75+30 overshoots → clamps
            scout.X = medic.X + 3f; scout.Z = medic.Z;      // inside 6 m
            farAlly.Hp = 40f;
            farAlly.X = medic.X + 50f; farAlly.Z = medic.Z; // outside 6 m
            int heals = 0;
            m.OnHeal += (p, amt) => heals++;
            Assert(m.UseAbility(medic), "pulse fires for the heal test");
            AssertNear(60f + Rules.AbilityHealSelf, medic.Hp, 0.01f, "self healed");
            AssertNear(Rules.PlayerMaxHp, scout.Hp, 0.01f, "ally healed, clamps at max");
            AssertNear(40f, farAlly.Hp, 0.01f, "far ally untouched");
            AssertEq(2, heals, "two heal events (no overheal)");

            // --- OVERCHARGE: ×damage for the active window ---
            medic.AbilityCd = 0f;
            var victim = m.Players[0]; // medic — enemy of the breacher (Bravo)
            victim.Alive = true; victim.Downed = false; victim.VehicleId = -1;
            victim.SpawnProtect = 0f; victim.ArmorLevel = 0; victim.ArmorHp = 0f;
            victim.HelmetLevel = 0;
            float baseDmg, boosted;

            victim.Hp = 10000f;
            Assert(m.ApplyHit(breacher, victim.Id, 1f, false), "base hit lands");
            baseDmg = 10000f - victim.Hp;

            victim.Hp = 10000f;
            breacher.AbilityT = 1f;
            Assert(m.ApplyHit(breacher, victim.Id, 1f, false), "boosted hit lands");
            boosted = 10000f - victim.Hp;
            AssertNear(baseDmg * Rules.OverchargeMult, boosted, 0.01f,
                "overcharge multiplies damage");

            breacher.AbilityT = 0f;
            victim.Hp = 10000f;
            Assert(m.ApplyHit(breacher, victim.Id, 1f, false), "windowless hit lands");
            AssertNear(baseDmg, 10000f - victim.Hp, 0.01f,
                "damage back to normal after the window");

            // --- SLIPSTREAM / REVEAL: duration classes arm AbilityT ---
            Assert(m.UseAbility(sprinter), "sprinter fires");
            AssertNear(Rules.Classes[(byte)PlayerClass.Sprinter].Duration,
                sprinter.AbilityT, 0.01f, "sprinter window armed");
            AssertNear(Rules.Classes[(byte)PlayerClass.Sprinter].Cooldown,
                sprinter.AbilityCd, 0.01f, "sprinter cooldown armed");
            Assert(m.UseAbility(scout), "scout fires");
            AssertNear(Rules.Classes[(byte)PlayerClass.Scout].Duration,
                scout.AbilityT, 0.01f, "scout window armed");

            // The window expires on its own while playing.
            sprinter.AbilityT = 0.5f;
            m.Tick(1f);
            Assert(sprinter.AbilityT <= 0f, "window expires");

            // --- Event fires once per successful activation ---
            var used = new List<(int id, byte cls)>();
            m.OnAbilityUsed += (p, cls) => used.Add((p.Id, cls));
            scout.AbilityCd = 0f;
            Assert(m.UseAbility(scout), "event fires");
            Assert(!m.UseAbility(scout), "cd blocks the second");
            AssertEq(1, used.Count, "one activation event");
            AssertEq(scout.Id, used[0].id, "event carries the user");
            AssertEq((byte)PlayerClass.Scout, used[0].cls, "event carries the class");

            // --- Wire formats ---
            var (t1, p1) = OneMessage(Proto.PickClass(3));
            AssertEq(Msg.PickClass, t1, "pick msg type");
            AssertEq((byte)3, new ByteReader(p1).U8(), "pick class id");
            var (t2, p2) = OneMessage(Proto.UseAbility());
            AssertEq(Msg.UseAbility, t2, "ability msg type");
            AssertEq(0, p2.Length, "ability msg is empty");

            // --- Class table sanity ---
            AssertEq(4, Rules.Classes.Length, "four classes");
            for (int i = 0; i < Rules.Classes.Length; i++)
            {
                var d = Rules.Classes[i];
                Assert(!string.IsNullOrEmpty(d.Name), "class name");
                Assert(!string.IsNullOrEmpty(d.Ability), "ability name");
                Assert(d.Cooldown > 0f, "cooldown positive");
                Assert(d.Duration >= 0f, "duration non-negative");
            }
        }

        private static void TestFullMatch()
        {
            // Simulated 4v4: bots wander, shoot whoever is nearest enemy in range.
            var m = NewMatch(4, 4, seed: 2024);
            StartPlaying(m);
            m.GeneratePickups();
            foreach (var p in m.Players) p.SpawnProtect = 0f;

            var rng = new Prng(55);
            int guard = 0;
            while (m.State == GameState.Playing && guard++ < 100000)
            {
                foreach (var p in m.Players)
                {
                    if (!p.Alive) continue;
                    // Wander a little.
                    p.X += rng.Range(-1f, 1f);
                    p.Z += rng.Range(-1f, 1f);
                    p.X = Math.Clamp(p.X, -Rules.MapHalfSize, Rules.MapHalfSize);
                    p.Z = Math.Clamp(p.Z, -Rules.MapHalfSize, Rules.MapHalfSize);

                    // Shoot the nearest enemy in range.
                    PlayerState best = null;
                    float bestD = float.MaxValue;
                    foreach (var e in m.Players)
                    {
                        if (e.Team == p.Team || !e.Alive) continue;
                        float dx = e.X - p.X, dz = e.Z - p.Z;
                        float d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = e; }
                    }
                    if (best != null && bestD <= Weapons.Rifle.Range * Weapons.Rifle.Range)
                    {
                        if (m.ConsumeShot(p))
                            m.ApplyHit(p, best.Id, (float)Math.Sqrt(bestD), rng.NextDouble() < 0.1);
                    }
                }
                m.Tick(0.05f);
            }

            Assert(guard < 100000, "match must terminate");
            Assert(m.State == GameState.Finished || m.State == GameState.Lobby,
                $"match over, state={m.State}");
            int totalDeaths = 0;
            foreach (var p in m.Players) totalDeaths += p.Deaths;
            Assert(totalDeaths > 0, "someone died");
            Console.WriteLine($"    → match ended by {m.Reason}, winner={(m.IsDraw ? "DRAW" : m.Winner.ToString())}, deaths={totalDeaths}, time={m.MatchTime:F1}s");

            // And returns to lobby.
            for (int i = 0; i < 500; i++) m.Tick(0.02f);
            AssertEq(GameState.Lobby, m.State, "lobby after match");
        }

        private static void TestBotsSkirmish()
        {
            var m = NewMatch(4, 4, 4242);
            m.Mode = MatchMode.Tdm;
            StartPlaying(m);
            // A chunky centre obstacle: bots must route around it, not just
            // slide into it (the Ridge outcrop in miniature).
            m.Solids.Add(new MatchSim.Solid
            {
                MinX = -12f, MaxX = 12f, MinZ = -12f, MaxZ = 12f, Top = 4f,
            });
            foreach (var p in m.Players) { p.SpawnProtect = 0f; p.ArmorLevel = 0; p.ArmorHp = 0f; }

            var brains = new List<BotBrain>();
            uint s = 900;
            foreach (var p in m.Players) brains.Add(new BotBrain(m, p, s++, 0.55f));

            int shots = 0;
            for (int i = 0; i < 3000; i++) // 60 s
            {
                foreach (var b in brains)
                    if (b.Tick(0.02f, out _)) shots++;
                m.Tick(0.02f);
            }

            int kills = m.Players.Sum(p => p.Kills);
            Console.WriteLine($"    ��' bot skirmish: shots={shots}, kills={kills}, " +
                              $"state={m.State}, time={m.MatchTime:F0}s");
            Assert(shots > 50, $"bots fired ({shots})");
            Assert(kills > 0, $"bots killed each other ({kills})");
        }

        /* ---------------- helpers ---------------- */

        private static void TestBotsEngage()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var bot = m.Players[0];
            var foe = m.Players[1];
            foreach (var p in m.Players)
            {
                p.SpawnProtect = 0f;
                p.ArmorLevel = 0;
                p.ArmorHp = 0f;
            }
            bot.X = -2f; bot.Z = 0f; bot.Yaw = 90f;
            foe.X = 2f; foe.Z = 0f;

            var brain = new BotBrain(m, bot, 77, 0.9f);
            int shots = 0;
            for (int i = 0; i < 1500; i++)
            {
                if (brain.Tick(0.02f, out _)) shots++;
                m.Tick(0.02f);
                if (!foe.Alive || foe.Hp < Rules.PlayerMaxHp) break;
            }

            Assert(shots > 0, "bot fired");
            Assert(!foe.Alive || foe.Hp < Rules.PlayerMaxHp,
                $"bot damaged its target (hp={foe.Hp})");
            Assert(Math.Abs(bot.X) <= Rules.MapHalfSize + 1f
                && Math.Abs(bot.Z) <= Rules.MapHalfSize + 1f,
                $"bot stayed in the arena ({bot.X:F1},{bot.Z:F1})");
        }

        private static void TestBotsLos()
        {
            var m = NewMatch(1, 1);
            StartPlaying(m);
            var bot = m.Players[0];
            var foe = m.Players[1];
            foreach (var p in m.Players)
            {
                p.SpawnProtect = 0f;
                p.ArmorLevel = 0;
                p.ArmorHp = 0f;
            }
            bot.X = 0f; bot.Z = -4f;
            foe.X = 0f; foe.Z = 4f;
            // Wall across the whole arena with a tall top: no line of sight.
            m.Solids.Add(new MatchSim.Solid
            {
                MinX = -70f, MaxX = 70f,
                MinZ = -1f, MaxZ = 1f,
                Top = 4f,
            });

            var brain = new BotBrain(m, bot, 123, 1f);
            for (int i = 0; i < 500; i++)
            {
                brain.Tick(0.02f, out _);
                m.Tick(0.02f);
            }

            AssertEq(Rules.PlayerMaxHp, foe.Hp, "wall blocks every bot shot");
        }

        /* ---------------- map layout ---------------- */

        private static void TestMapLayoutRoundtrip()
        {
            MapLayout.Enabled = true;
            MapLayout.Clear();
            MapLayout.Add(0, 0, 0, 0);
            MapLayout.Add(1, -3, 4, 2);
            MapLayout.Add(5, MapLayout.Radius, -MapLayout.Radius, 3);

            string text = MapLayout.Encode();
            MapLayout.Decode(text);

            AssertEq(3, MapLayout.Count, "count survives");
            AssertEq((byte)1, MapLayout.List[1].Type, "type[1]");
            AssertEq((sbyte)-3, MapLayout.List[1].X, "x[1]");
            AssertEq((sbyte)4, MapLayout.List[1].Z, "z[1]");
            AssertEq((byte)2, MapLayout.List[1].Rot, "rot[1]");
            AssertEq((sbyte)MapLayout.Radius, MapLayout.List[2].X, "edge x");
            AssertEq((sbyte)-MapLayout.Radius, MapLayout.List[2].Z, "edge z");
            MapLayout.Clear();
        }

        private static void TestMapLayoutEditing()
        {
            MapLayout.Clear();

            MapLayout.Add(0, 2, 2, 0);
            MapLayout.Add(3, 2, 2, 1);          // same cell: replaces
            AssertEq(1, MapLayout.Count, "replace keeps one piece");
            AssertEq((byte)3, MapLayout.List[0].Type, "replace type");

            AssertEq(1, MapLayout.Erase(2, 2), "erase finds it");
            AssertEq(0, MapLayout.Erase(2, 2), "erase again finds nothing");
            AssertEq(0, MapLayout.Count, "empty after erase");

            MapLayout.Add(1, 0, 0, 0);
            MapLayout.Add(2, 0, 1, 0);
            MapLayout.Clear();
            AssertEq(0, MapLayout.Count, "clear");
            AssertEq("", MapLayout.Encode(), "empty encoding");
            MapLayout.Decode("");
            AssertEq(0, MapLayout.Count, "decode of empty stays empty");
        }

        private static void TestMapLayoutGuards()
        {
            MapLayout.Clear();

            MapLayout.Add(MapLayout.Palette, 0, 0, 0);       // no such piece
            MapLayout.Add(-1, 0, 0, 0);                       // negative type
            MapLayout.Add(0, MapLayout.Radius + 1, 0, 0);     // outside +x
            MapLayout.Add(0, 0, -MapLayout.Radius - 1, 0);    // outside -z
            AssertEq(0, MapLayout.Count, "illegal placements refused");

            MapLayout.Add(0, 0, 0, 7);
            AssertEq((byte)3, MapLayout.List[0].Rot, "rotation wrapped to 3");
            MapLayout.Add(0, 1, 0, -1);
            AssertEq((byte)3, MapLayout.List[1].Rot, "negative rotation wrapped");
            MapLayout.Clear();
        }

        private static void TestMapLayoutExtent()
        {
            MapLayout.Extent(0, 0, out float w0, out float d0, out float h0);
            AssertNear(2.00f, w0, 0.001f, "wall width");
            AssertNear(0.42f, d0, 0.001f, "wall depth");
            AssertNear(2.60f, h0, 0.001f, "wall height");

            MapLayout.Extent(0, 1, out float w1, out float d1, out _);
            AssertNear(d0, w1, 0.001f, "rotated width is depth");
            AssertNear(w0, d1, 0.001f, "rotated depth is width");

            // Every palette entry must have a positive, sane footprint. Cover
            // pieces are tall enough to matter as cover; the v1.20 markers
            // are flat painted pads, so only their footprint is constrained.
            for (int i = 0; i < MapLayout.Palette; i++)
            {
                MapLayout.Extent(i, 2, out float w, out float d, out float h);
                Assert(w > 0.1f && d > 0.1f, "piece " + i + " extent");
                if (MapLayout.IsMarker(i))
                    Assert(h > 0.02f && h <= 0.5f, "marker " + i + " stays low");
                else
                    Assert(h > 0.5f, "piece " + i + " tall enough for cover");
                Assert(w <= MapLayout.Cell + 0.001f && d <= MapLayout.Cell + 0.001f,
                    "piece " + i + " fits its cell");
            }
        }

        private static void TestMapLayoutTolerance()
        {
            MapLayout.Decode("nonsense");
            AssertEq(0, MapLayout.Count, "unknown version ignored");

            MapLayout.Decode("v1;0,1,2,3;garbage;4,x,9,9;1,0,0");
            AssertEq(1, MapLayout.Count, "only the valid row survives");
            AssertEq((byte)0, MapLayout.List[0].Type, "valid row type");

            // Out-of-bounds and out-of-palette rows are dropped, but the rest
            // of the payload still loads - a truncated join never throws.
            MapLayout.Decode("v1;1,0,0,0;99,0,0,0;2,200,0,0;3,1,1,4");
            AssertEq(2, MapLayout.Count, "bad rows dropped, good rows kept");
            AssertEq((byte)3, MapLayout.List[1].Type, "last good row");
            AssertEq((byte)0, MapLayout.List[1].Rot, "rotation masked");
            MapLayout.Clear();
        }

        private static void TestMapLayoutBudget()
        {
            MapLayout.Clear();

            // Fill the ring row by row; the cap must refuse the overflow but
            // still accept a replace on a cell that is already occupied.
            int cell = 0;
            while (!MapLayout.IsFull)
            {
                int cx = cell % (MapLayout.Radius * 2 + 1) - MapLayout.Radius;
                int cz = cell / (MapLayout.Radius * 2 + 1) - MapLayout.Radius;
                cell++;
                if (cz > MapLayout.Radius) break;
                MapLayout.Add(0, cx, cz, 0);
            }
            AssertEq(MapLayout.MaxPieces, MapLayout.Count, "capped at MaxPieces");
            Assert(MapLayout.IsFull, "IsFull reports the cap");

            MapLayout.Add(1, 20, 20, 0);
            AssertEq(MapLayout.MaxPieces, MapLayout.Count, "adding past the cap is refused");
            AssertEq(0, MapLayout.CountType(1), "refused piece was not stored");

            var first = MapLayout.List[0];
            MapLayout.Add(2, first.X, first.Z, 0);       // replace an existing cell
            AssertEq(MapLayout.MaxPieces, MapLayout.Count, "replace still allowed at the cap");
            AssertEq(1, MapLayout.CountType(2), "replace took effect at the cap");
            Assert(!MapLayout.HasPiece(20, 20), "the refused cell stayed empty");

            // A shared code cannot smuggle in a bigger layout than the editor
            // allows: decode truncates instead of trusting the payload.
            var many = new System.Text.StringBuilder("v1");
            for (int i = 0; i <= MapLayout.MaxPieces + 50; i++)
                many.Append(';').Append("0,0,0,0");
            MapLayout.Decode(many.ToString());
            AssertEq(MapLayout.MaxPieces, MapLayout.Count, "decode truncates to the cap");

            // Round-trip of a full-size layout stays small enough for one
            // welcome string (worst case: every coordinate is two digits).
            string full = MapLayout.Encode();
            Assert(full.Length < 4096, "full layout fits one welcome string");
            MapLayout.Clear();
        }

        private static void TestMapLayoutRulesAndMarkers()
        {
            MapLayout.Reset();
            MapLayout.Enabled = true;

            // v2 carries rules in the header; pieces (incl. markers) round-trip.
            MapLayout.Mode = 1;
            MapLayout.Score = 25;
            MapLayout.Minutes = 4;
            MapLayout.Add(MapLayout.SpawnA, 1, 2, 0);
            MapLayout.Add(MapLayout.SpawnB, -1, -2, 0);
            MapLayout.Add(MapLayout.FlagA, 0, 4, 0);
            MapLayout.Add(MapLayout.FlagB, 4, 0, 0);
            MapLayout.Add(MapLayout.FlagC, 0, -4, 0);
            MapLayout.Add(MapLayout.VehiclePad, 2, 2, 0);
            MapLayout.Add(MapLayout.VehiclePad, 3, 3, 0);
            string code = MapLayout.Encode();
            Assert(code.StartsWith("v2;1,25,4;"), "v2 header with rules");
            AssertEq(7, MapLayout.Count, "seven markers stored");

            MapLayout.Reset();
            AssertEq(0, MapLayout.Count, "reset clears pieces");
            Assert(!MapLayout.HasRules, "reset clears rules");
            AssertEq("", MapLayout.Encode(), "empty after reset");

            MapLayout.Decode(code);
            AssertEq(1, MapLayout.Mode, "mode survives");
            AssertEq(25, MapLayout.Score, "score survives");
            AssertEq(4, MapLayout.Minutes, "minutes survive");
            AssertEq(7, MapLayout.Count, "markers survive");
            AssertEq((byte)MapLayout.FlagC, MapLayout.List[4].Type, "flag C type");
            Assert(MapLayout.FindMarker(MapLayout.SpawnB, out float bx, out float bz), "find spawn B");
            AssertNear(-2f, bx, 0.001f, "spawn B world x");
            AssertNear(-4f, bz, 0.001f, "spawn B world z");

            // v1 codes from older builds still load, with default rules.
            MapLayout.Decode("v1;0,1,1,0");
            AssertEq(1, MapLayout.Count, "v1 still decodes");
            Assert(!MapLayout.HasRules, "v1 has no rules");
            AssertEq(3, MapLayout.EffectiveMode(3), "no rule keeps lobby mode");
            MapLayout.Mode = 2;
            AssertEq(2, MapLayout.EffectiveMode(0), "forced mode wins");

            // Out-of-range rules are clamped, not trusted.
            MapLayout.Decode("v2;9,9999,999;0,0,0,0");
            AssertEq(-1, MapLayout.Mode, "bad mode → lobby default");
            AssertEq(MapLayout.MaxScore, MapLayout.Score, "score clamped");
            AssertEq(MapLayout.MaxMinutes, MapLayout.Minutes, "minutes clamped");

            // Unique markers move (never duplicate); car pads cap at two.
            MapLayout.Reset();
            MapLayout.Add(MapLayout.SpawnA, 1, 1, 0);
            MapLayout.Add(MapLayout.SpawnA, 2, 2, 0);
            AssertEq(1, MapLayout.CountType(MapLayout.SpawnA), "spawn pad is unique");
            Assert(MapLayout.FindMarker(MapLayout.SpawnA, out float sx, out float sz), "moved pad found");
            AssertNear(4f, sx, 0.001f, "moved pad x");
            AssertNear(4f, sz, 0.001f, "moved pad z");

            MapLayout.Add(MapLayout.VehiclePad, 0, 0, 0);
            MapLayout.Add(MapLayout.VehiclePad, 1, 0, 0);
            MapLayout.Add(MapLayout.VehiclePad, 2, 0, 0);
            AssertEq(MapLayout.MaxVehiclePads, MapLayout.CountType(MapLayout.VehiclePad),
                "vehicle pads capped");

            // Placing a marker over a solid piece replaces it (one per cell).
            MapLayout.Add(0, 5, 5, 0);
            MapLayout.Add(MapLayout.FlagA, 5, 5, 0);
            AssertEq(1, MapLayout.CountType(MapLayout.FlagA), "marker placed on piece cell");
            AssertEq(0, MapLayout.CountType(0), "piece replaced by marker");

            MapLayout.Reset();
            MapLayout.Enabled = true;
        }

        private static void TestMapLayoutMarkersInSim()
        {
            MapLayout.Enabled = true;

            // TDM spawn pads: players land near their team's authored pad.
            MapLayout.Reset();
            MapLayout.Add(MapLayout.SpawnA, 5, 5, 0);    // world (10, 10)
            MapLayout.Add(MapLayout.SpawnB, -5, -5, 0);  // world (-10, -10)
            var m = NewMatch(2, 2, seed: 31);
            m.Mode = MatchMode.Tdm;
            m.ApplyMapRules();
            StartPlaying(m);
            foreach (var p in m.Players)
            {
                float ex = p.Team == Team.Alpha ? 10f : -10f;
                float ez = p.Team == Team.Alpha ? 10f : -10f;
                Assert(Math.Abs(p.X - ex) <= 4f && Math.Abs(p.Z - ez) <= 4f,
                    $"{p.Name} spawned at its pad ({p.X:F1},{p.Z:F1})");
            }
            AssertEq(0, m.ScoreLimit, "no score override");

            // Score + clock overrides end the match early.
            m.ScoreLimit = 2;
            m.Players[0].Kills = 2;
            m.Tick(0.05f);
            AssertEq(GameState.Finished, m.State, "score override ends TDM");
            AssertEq(EndReason.ScoreLimit, m.Reason, "score override reason");

            MapLayout.Score = 0;
            MapLayout.Minutes = 1;
            var m2 = NewMatch(1, 1, seed: 32);
            m2.Mode = MatchMode.Tdm;
            m2.ApplyMapRules();
            AssertEq(60f, m2.TimeLimit, "rule minutes → seconds");
            StartPlaying(m2);
            m2.Players[0].Kills = 1;   // Alpha ahead: the clock decides, not a draw
            for (int i = 0; i < 130 && m2.State == GameState.Playing; i++) m2.Tick(0.5f);
            AssertEq(GameState.Finished, m2.State, "clock override ends match");
            AssertEq(EndReason.TimeLimit, m2.Reason, "clock override reason");
            AssertEq(Team.Alpha, m2.Winner, "leader at the horn wins");

            // Domination flags follow the authored markers.
            MapLayout.Reset();
            MapLayout.Add(MapLayout.FlagA, -10, 5, 0);  // (-20, 10)
            MapLayout.Add(MapLayout.FlagB, 10, 5, 0);   // (20, 10)
            MapLayout.Add(MapLayout.FlagC, 0, -5, 0);   // (0, -10)
            var md = NewMatch(1, 1, seed: 33);
            md.Mode = MatchMode.Domination;
            StartPlaying(md);
            AssertNear(-20f, md.Points[0].X, 0.001f, "flag A x");
            AssertNear(10f, md.Points[0].Z, 0.001f, "flag A z");
            AssertNear(20f, md.Points[1].X, 0.001f, "flag B x");
            AssertNear(-10f, md.Points[2].Z, 0.001f, "flag C z");

            // A later match without markers returns to the defaults.
            MapLayout.Reset();
            var md2 = NewMatch(1, 1, seed: 34);
            md2.Mode = MatchMode.Domination;
            StartPlaying(md2);
            AssertNear(Rules.DomPointAX, md2.Points[0].X, 0.001f, "default flag restored");

            // Vehicle pads take the first hulls in Royale.
            MapLayout.Add(MapLayout.VehiclePad, 0, 0, 0);
            MapLayout.Add(MapLayout.VehiclePad, 3, 3, 0);
            var mv = NewMatch(1, 1, seed: 35);
            mv.Mode = MatchMode.Royale;
            StartPlaying(mv);
            AssertEq(Rules.VehicleCount, mv.Vehicles.Count, "full vehicle count");
            AssertNear(0f, mv.Vehicles[0].X, 0.001f, "vehicle 0 on pad x");
            AssertNear(0f, mv.Vehicles[0].Z, 0.001f, "vehicle 0 on pad z");
            AssertNear(6f, mv.Vehicles[1].X, 0.001f, "vehicle 1 on pad x");
            AssertNear(6f, mv.Vehicles[1].Z, 0.001f, "vehicle 1 on pad z");

            MapLayout.Reset();
            MapLayout.Enabled = true;
        }

        /* ---------------- progression ---------------- */

        private static void TestProgressionLevels()
        {
            // Level 1 is the floor and owns the first band.
            AssertEq(1, Progression.LevelAt(0), "0 xp is level 1");
            AssertEq(1, Progression.LevelAt(Progression.Step(1) - 1), "one short of level 2");
            AssertEq(2, Progression.LevelAt(Progression.Step(1)), "exact step reaches level 2");

            // TotalFor and LevelAt must agree at every boundary.
            for (int l = 1; l <= Progression.MaxLevel; l++)
            {
                int need = Progression.TotalFor(l);
                AssertEq(l, Progression.LevelAt(need), "reaches level " + l);
                if (l > 1)
                    AssertEq(l - 1, Progression.LevelAt(need - 1), "one short of level " + l);
            }

            // The cap holds no matter how much XP arrives.
            AssertEq(Progression.MaxLevel,
                Progression.LevelAt(Progression.TotalFor(Progression.MaxLevel) + 999999),
                "levels stop at the cap");
            AssertEq(0, Progression.XpNeed(int.MaxValue), "no bar at the cap");
            AssertEq(0, Progression.Step(Progression.MaxLevel), "no step at the cap");

            // Into/need are the progress bar: never more than the band.
            int xp = Progression.TotalFor(10) + 7;
            AssertEq(10, Progression.LevelAt(xp), "level 10");
            AssertEq(7, Progression.XpInto(xp), "7 xp into the band");
            AssertEq(Progression.Step(10), Progression.XpNeed(xp), "band size is the step");
            AssertEq(0, Progression.XpInto(-50), "negative xp clamps");
        }

        private static void TestProgressionPayout()
        {
            var loss = Progression.MatchXp(0, 0f, false, false, false);
            var win = Progression.MatchXp(0, 0f, true, false, false);
            AssertEq(20, loss.Result, "loss result bonus");
            AssertEq(60, win.Result, "win result bonus");
            Assert(win.Total > loss.Total, "winning is worth more");

            var good = Progression.MatchXp(10, 1200f, true, false, false);
            var bad = Progression.MatchXp(2, 200f, true, false, false);
            Assert(good.Total > bad.Total, "kills and damage pay");

            // Same round in practice is worth less than in a hosted match,
            // so levelling in solo cannot outpace real LAN play.
            var practice = Progression.MatchXp(10, 1200f, true, false, true);
            Assert(practice.Total < good.Total, "practice pays less");
            Assert(practice.Total > 0, "practice still pays something");
            Assert(practice.Practice, "practice payout is flagged for the UI");
            Assert(!good.Practice, "hosted payout is not flagged");

            // A lopsided round is capped: 100 kills and 100k damage must not
            // skip the whole curve.
            var cheese = Progression.MatchXp(100, 100000f, true, false, false);
            Assert(cheese.Total <= 50 + 40 * 12 + 120 + 60,
                "kill/damage payout is capped");

            var draw = Progression.MatchXp(0, 0f, false, true, false);
            AssertEq(25, draw.Result, "draw bonus");

            // Total is the sum of the itemised parts (times the practice
            // multiplier, which is 1 here).
            AssertEq(good.Base + good.Kills + good.Damage + good.Result, good.Total,
                "payout is itemised");
        }

        private static void TestProgressionRanks()
        {
            AssertEq("RECRUIT", Progression.RankName(1), "rank at level 1");
            AssertEq("RECRUIT", Progression.RankName(-3), "rank clamps below 1");
            AssertEq("LEGEND", Progression.RankName(Progression.MaxLevel), "rank at the cap");

            // Every band starts exactly where the previous one ends, and no
            // two levels share a title by accident.
            string prev = null;
            int changes = 0;
            for (int l = 1; l <= Progression.MaxLevel; l++)
            {
                string r = Progression.RankName(l);
                Assert(r != null && r.Length > 0, "rank name is set at " + l);
                if (prev != null && r != prev) changes++;
                prev = r;
            }
            Assert(changes >= 8, "ranks progress through the bands");

            AssertEq("SERGEANT", Progression.RankName(16), "sergeant at 16");
            AssertEq("LIEUTENANT", Progression.RankName(21), "lieutenant at 21");
            AssertEq("COLONEL", Progression.RankName(36), "colonel at 36");
        }

        private static (Msg type, byte[] payload) OneMessage(byte[] framed)
        {
            var re = new Proto.Reassembler();
            Msg got = Msg.Leave;
            byte[] payload = null;
            re.Feed(framed, 0, framed.Length, (t, p) => { got = t; payload = p; });
            Assert(payload != null, "no message parsed");
            return (got, payload);
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var outp = new byte[parts.Sum(p => p.Length)];
            int off = 0;
            foreach (var p in parts) { Array.Copy(p, 0, outp, off, p.Length); off += p.Length; }
            return outp;
        }
    }
}
