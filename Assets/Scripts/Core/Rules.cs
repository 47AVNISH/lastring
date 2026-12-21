using System;

namespace LastRing.Core
{
    public enum Team : byte { Alpha = 0, Bravo = 1 }

    public enum WeaponId : byte
    {
        None = 0,
        Rifle = 1,
        Shotgun = 2,
        Pistol = 3,
        Smg = 4,
        Dmr = 5,
        Sniper = 6,
    }

    public enum GameState : byte
    {
        Lobby = 0,     // players joining, host can start
        Countdown = 1, // match starting (3..2..1)
        Playing = 2,
        Finished = 3,  // winner decided, back to lobby soon
    }

    /// <summary>Match ruleset. Royale is the shrinking-zone battle royale;
    /// Tdm is a fixed-team deathmatch with instant respawns and no zone;
    /// Domination is three-flag control; GunGame climbs a weapon ladder.</summary>
    public enum MatchMode : byte { Royale = 0, Tdm = 1, Domination = 2, GunGame = 3 }

    public enum EndReason : byte
    {
        Elimination = 0,
        ZoneTime = 1,
        ScoreLimit = 2,
        TimeLimit = 3,
    }

    /// <summary>Static weapon balance table. All client/server shared.</summary>
    public static class Weapons
    {
        public struct Def
        {
            public WeaponId Id;
            public string Name;
            public float Damage;        // per pellet / per bullet
            public int Pellets;         // shotgun > 1
            public float Range;         // metres
            public float FireInterval;  // seconds between shots
            public int MagSize;
            public float ReloadTime;
            public float Spread;        // degrees, base cone
            public float AdsSpread;     // degrees, aiming down sights
            public bool Automatic;
        }

        public static readonly Def Rifle = new Def
        {
            Id = WeaponId.Rifle, Name = "Rifle",
            Damage = 22f, Pellets = 1, Range = 70f,
            FireInterval = 0.11f, MagSize = 30, ReloadTime = 1.8f,
            Spread = 2.4f, AdsSpread = 0.7f, Automatic = true,
        };

        public static readonly Def Shotgun = new Def
        {
            Id = WeaponId.Shotgun, Name = "Shotgun",
            Damage = 9f, Pellets = 8, Range = 22f,
            FireInterval = 0.85f, MagSize = 6, ReloadTime = 2.4f,
            Spread = 6.5f, AdsSpread = 5.0f, Automatic = false,
        };

        public static readonly Def Pistol = new Def
        {
            Id = WeaponId.Pistol, Name = "Pistol",
            Damage = 26f, Pellets = 1, Range = 40f,
            FireInterval = 0.24f, MagSize = 12, ReloadTime = 1.3f,
            Spread = 1.8f, AdsSpread = 0.9f, Automatic = false,
        };

        // SMG: the close-range bullet hose — fastest fire, small hit.
        public static readonly Def Smg = new Def
        {
            Id = WeaponId.Smg, Name = "SMG",
            Damage = 14f, Pellets = 1, Range = 46f,
            FireInterval = 0.065f, MagSize = 32, ReloadTime = 1.6f,
            Spread = 3.4f, AdsSpread = 1.2f, Automatic = true,
        };

        // DMR: one tap per press, hits hard at range, rewards patience.
        public static readonly Def Dmr = new Def
        {
            Id = WeaponId.Dmr, Name = "DMR",
            Damage = 40f, Pellets = 1, Range = 110f,
            FireInterval = 0.30f, MagSize = 10, ReloadTime = 2.2f,
            Spread = 1.1f, AdsSpread = 0.22f, Automatic = false,
        };

        // Sniper: the slowest, hardest hit — a clean body shot plus one
        // follow-up finishes an unarmoured target; armour still buys time.
        public static readonly Def Sniper = new Def
        {
            Id = WeaponId.Sniper, Name = "SNIPER",
            Damage = 78f, Pellets = 1, Range = 180f,
            FireInterval = 1.05f, MagSize = 5, ReloadTime = 2.8f,
            Spread = 1.4f, AdsSpread = 0.04f, Automatic = false,
        };

        /// <summary>Every weapon a loot roll can produce (ids 1..count).</summary>
        public const int RollableCount = 6;

        public static Def Get(WeaponId id)
        {
            switch (id)
            {
                case WeaponId.Rifle: return Rifle;
                case WeaponId.Shotgun: return Shotgun;
                case WeaponId.Pistol: return Pistol;
                case WeaponId.Smg: return Smg;
                case WeaponId.Dmr: return Dmr;
                case WeaponId.Sniper: return Sniper;
                default: return Pistol;
            }
        }
    }

    /// <summary>Weapon rarity tiers — CODM-style color ladder that scales a
    /// weapon's stats (white → green → blue → purple → orange).</summary>
    public enum Rarity : byte { Common = 0, Uncommon = 1, Rare = 2, Epic = 3, Legendary = 4 }

    /// <summary>Weapon attachments (bit flags). Higher-rolling loot comes
    /// with more attachments, CODM-style.</summary>
    [Flags]
    public enum Attachment : byte
    {
        None = 0,
        Scope = 1,         // ADS spread ×0.55
        ExtendedMag = 2,   // magazine ×1.5
        Grip = 4,          // hip spread ×0.75
        Stock = 8,         // reload time ×0.85
        Laser = 16,        // hip spread ×0.9
    }

    /// <summary>Ground-loot categories.</summary>
    public enum LootKind : byte
    {
        Health = 0, Ammo = 1, Weapon = 2, Armor = 3,
        Helmet = 4, Grenade = 5, Medkit = 6, Credits = 7,
    }

    /// <summary>What a buy-station offer grants.</summary>
    public enum BuyKind : byte { Vest, Helmet, Medkit, Grenade, Ammo, Gun }

    /// <summary>One row of the buy-station menu (fixed in Rules).</summary>
    public sealed class BuyOffer
    {
        public string Name;   // menu label
        public int Cost;      // credits charged
        public BuyKind Kind;
        public byte Level;    // vest/helmet level (0 otherwise)
    }

    /// <summary>Playable classes (picked in the lobby, fixed for the match).
    /// Each has one active ability with a cooldown — original takes on the
    /// CODM class formula, no copied names.</summary>
    public enum PlayerClass : byte { Medic = 0, Scout = 1, Breacher = 2, Sprinter = 3 }

    /// <summary>Pre-match loadout primaries (v1.20). Index 0 is the shipped
    /// rifle, so an unset loadout cannot change the game. The chosen weapon
    /// is what a player spawns with in every mode except Gun Game, where the
    /// ladder owns the gun. Loot, buys and pickups still override it.</summary>
    public static class Loadouts
    {
        public const int Count = 5;

        public static readonly string[] Names =
        { "RIFLE", "SMG", "SHOTGUN", "DMR", "SNIPER" };

        public static readonly string[] Desc =
        {
            "Balanced automatic · 30 rounds",
            "Fastest fire · close range",
            "Eight pellets · brutal up close",
            "Hard semi-auto · long lanes",
            "One heavy shot · hold the line",
        };

        public static WeaponId Weapon(int idx)
        {
            switch (idx)
            {
                case 1: return WeaponId.Smg;
                case 2: return WeaponId.Shotgun;
                case 3: return WeaponId.Dmr;
                case 4: return WeaponId.Sniper;
                default: return WeaponId.Rifle;
            }
        }

        public static int Clamp(int idx) =>
            idx < 0 ? 0 : idx >= Count ? Count - 1 : idx;
    }

    /// <summary>Killstreaks (v1.20): earned by kills in one life, called from
    /// the HUD or keys 6-8. Gun Game disables them; every death wipes the
    /// progress. Numbers are tuned for a 4v4 respawn match, not copied.</summary>
    public static class Streaks
    {
        public const int Count = 3;
        public const int Uav = 0, Supply = 1, Strike = 2;

        public static readonly string[] Names = { "UAV", "SUPPLY", "AIRSTRIKE" };
        public static readonly string[] Desc =
        {
            "Reveal enemies on your team's minimap",
            "Refill ammo, vest and grenades",
            "Bomb the area you are aiming at",
        };
        public static readonly byte[] Kills = { 3, 5, 7 };

        public const float UavSeconds = 20f;
        public const float StrikeDelay = 1.4f;   // whistle → first bomb
        public const float StrikeStep = 0.22f;   // spacing between bombs
        public const int StrikeBombs = 5;
        public const float StrikeSpacing = 2.6f; // metres between bomb points
        public const float StrikeRadius = 5.5f;
        public const float StrikeDamage = 55f;
        public const float StrikeMaxRange = 80f;

        /// <summary>Bit test for a life's earned-and-unused streaks.</summary>
        public static bool Ready(int idx, int kills, int usedMask) =>
            idx >= 0 && idx < Count && (usedMask & (1 << idx)) == 0
            && kills >= Kills[idx];
    }

    /// <summary>Static definition of one class (Rules.Classes).</summary>
    public sealed class ClassDef
    {
        public string Name;      // "FIELD MEDIC"
        public string Ability;   // "RESTORE" — banner + menu label
        public string Short;     // touch-button label ("PULSE")
        public string Desc;      // lobby picker detail line
        public float Cooldown;   // seconds between activations
        public float Duration;   // seconds of effect (0 = instant)
    }

    /// <summary>A concrete gun: base weapon + rarity + attachments + live
    /// magazine/reserve state. Reference type so mag updates flow through
    /// every holder without copy-back boilerplate.</summary>
    public sealed class WeaponInstance
    {
        public WeaponId Base = WeaponId.None;
        public Rarity Rarity;
        public byte Attachments;
        public int Mag;
        public int Reserve;

        public static WeaponInstance Empty() => new WeaponInstance();

        public static WeaponInstance CreateStarting() => new WeaponInstance
        {
            Base = WeaponId.Rifle,
            Rarity = Rarity.Common,
            Mag = Weapons.Rifle.MagSize,
            Reserve = 90,
        };

        /// <summary>A clean common-tier gun with a full magazine, used by the
        /// respawn modes (TDM / Domination / Gun Game).</summary>
        public static WeaponInstance Create(WeaponId id)
        {
            var w = new WeaponInstance { Base = id, Rarity = Rarity.Common };
            w.Mag = w.MagSize;
            w.Reserve = w.Def.MagSize * 3;
            return w;
        }

        public bool Has(Attachment a) => (Attachments & (byte)a) != 0;

        // Rarity multipliers indexed by (int)Rarity.
        private static readonly float[] DmgMult = { 1.00f, 1.06f, 1.12f, 1.20f, 1.30f };
        private static readonly float[] MagMult = { 1.00f, 1.10f, 1.20f, 1.35f, 1.50f };
        private static readonly float[] SpreadMult = { 1.00f, 0.96f, 0.90f, 0.84f, 0.78f };

        public Weapons.Def Def => Weapons.Get(Base);

        public float Damage => Def.Damage * DmgMult[(int)Rarity];

        public int MagSize
        {
            get
            {
                float m = MagMult[(int)Rarity];
                if (Has(Attachment.ExtendedMag)) m *= 1.5f;
                return Math.Max(1, (int)Math.Round(Def.MagSize * m));
            }
        }

        public float Spread
        {
            get
            {
                float s = Def.Spread * SpreadMult[(int)Rarity];
                if (Has(Attachment.Grip)) s *= 0.75f;
                if (Has(Attachment.Laser)) s *= 0.90f;
                return s;
            }
        }

        public float AdsSpread
        {
            get
            {
                float s = Def.AdsSpread * SpreadMult[(int)Rarity];
                if (Has(Attachment.Scope)) s *= 0.55f;
                return s;
            }
        }

        public float ReloadTime
        {
            get
            {
                float t = Def.ReloadTime;
                if (Has(Attachment.Stock)) t *= 0.85f;
                return t;
            }
        }

        public float Range => Def.Range;
        public float FireInterval => Def.FireInterval;
        public bool Automatic => Def.Automatic;

        /// <summary>Roll a loot gun: weighted rarity, one distinct attachment
        /// per tier above common, full mag + reserve.</summary>
        public static WeaponInstance Roll(WeaponId id, Prng rng)
        {
            return Roll(id, rng, Rarity.Common);
        }

        /// <summary>Roll a loot gun guaranteed to be at least
        /// <paramref name="minRarity"/> — used by airdrop crates, whose payload
        /// is Epic or Legendary with every attachment slot filled.</summary>
        public static WeaponInstance Roll(WeaponId id, Prng rng, Rarity minRarity)
        {
            var rarity = RollRarity(rng);
            if (rarity < minRarity) rarity = minRarity;
            byte att = 0;
            for (int i = 0; i < (int)rarity; i++)
            {
                for (int tries = 0; tries < 8; tries++)
                {
                    var a = (Attachment)(1 << rng.Range(0, 5));
                    if ((att & (byte)a) == 0) { att |= (byte)a; break; }
                }
            }
            var w = new WeaponInstance { Base = id, Rarity = rarity, Attachments = att };
            w.Mag = w.MagSize;
            w.Reserve = w.Def.MagSize * 3;
            return w;
        }

        public static Rarity RollRarity(Prng rng)
        {
            int roll = rng.Range(0, 100);
            if (roll < 30) return Rarity.Common;
            if (roll < 55) return Rarity.Uncommon;
            if (roll < 75) return Rarity.Rare;
            if (roll < 90) return Rarity.Epic;
            return Rarity.Legendary;
        }

        public WeaponInstance Clone() => new WeaponInstance
        {
            Base = Base, Rarity = Rarity, Attachments = Attachments,
            Mag = Mag, Reserve = Reserve,
        };
    }

    /// <summary>Tunable match constants shared by host and clients.</summary>
    public static class Rules
    {
        public const int TeamSize = 4;                 // 4v4
        public const int MaxPlayers = TeamSize * 2;
        public const float PlayerMaxHp = 100f;
        public const float PlayerSpeed = 6.2f;         // m/s
        public const float SprintMultiplier = 1.45f;
        public const float JumpSpeed = 7.0f;
        public const float Gravity = 18f;

        // Stances (protocol 12): crouch and prone trade speed for a lower
        // profile — harder to hit, tighter spread. Heights drive the local
        // CharacterController and the remote hit capsule alike.
        public const float StandHeight = 1.8f;
        public const float CrouchHeight = 1.25f;
        public const float ProneHeight = 0.75f;
        public const float CrouchSpeedMult = 0.55f;
        public const float ProneSpeedMult = 0.30f;
        public const float CrouchSpreadMult = 0.85f;
        public const float ProneSpreadMult = 0.65f;
        // Vault: a low obstacle in front (top between MinRise and MaxRise above
        // the feet) is climbed over with the jump button.
        public const float VaultMinRise = 0.45f;
        public const float VaultMaxRise = 1.35f;
        public const float VaultTime = 0.30f;
        public const float PlayerHeight = 1.8f;
        public const float PlayerRadius = 0.4f;
        public const float RespawnProtectSec = 2.5f;   // spawn shield after respawn
        public const float CorpseSec = 4f;

        // Battle-royale zone. Radius in metres, map half-extent = MapHalfSize.
        public const float MapHalfSize = 60f;          // 120x120 m map
        public const float ZoneStartRadius = 56f;
        public const float ZoneDamagePerSec = 6f;      // outside the zone
        public const float ZonePhaseWait = 18f;        // hold time before shrink
        public const float ZoneShrinkTime = 14f;       // time to shrink to next radius
        public const float ZoneEndRadius = 4f;
        public const float ZoneTick = 0.5f;            // server zone damage tick

        public const float MatchTimeLimit = 480f;      // 8 min → zone-time winner

        // Team deathmatch: fixed teams, instant respawns, no zone or loot.
        public const int TdmKillsToWin = 40;           // first team to 40
        public const float TdmTimeLimit = 420f;        // 7 min hard cap
        public const float TdmRespawnSec = 2.5f;
        public const float TdmSpawnProtectSec = 1.5f;

        // Domination: three capture points, score ticks for every flag held.
        // Positions are map-independent and every map reserves a clear ring
        // around them, so the flags are always fightable.
        public const float DomPointAX = -32f;
        public const float DomPointAZ = 4f;
        public const float DomPointBX = 32f;
        public const float DomPointBZ = 4f;
        public const float DomPointCX = 0f;
        public const float DomPointCZ = -34f;
        public const float DomCaptureRadius = 6.5f;
        public const float DomCaptureRadiusSq = DomCaptureRadius * DomCaptureRadius;
        public const float DomCaptureSec = 7f;         // solo hold time to flip
        public const float DomScorePerPoint = 1f;      // points per owned flag/sec
        public const int DomScoreLimit = 200;
        public const float DomTimeLimit = 480f;        // 8 min hard cap
        public const float DomRespawnSec = 3f;
        public const float DomSpawnProtectSec = 1.5f;

        // Gun Game: every elimination promotes you one weapon up the ladder.
        // A kill with the last weapon finishes the match for your team.
        public static readonly WeaponId[] GunGameLadder =
        {
            WeaponId.Rifle, WeaponId.Smg, WeaponId.Shotgun,
            WeaponId.Dmr, WeaponId.Sniper, WeaponId.Pistol,
        };
        public const int GunGameSteps = 6;
        public const float GunGameTimeLimit = 480f;
        public const float GunGameRespawnSec = 3f;

        public static string ModeName(MatchMode m)
        {
            switch (m)
            {
                case MatchMode.Tdm: return "TEAM DEATHMATCH";
                case MatchMode.Domination: return "DOMINATION";
                case MatchMode.GunGame: return "GUN GAME";
                default: return "BATTLE ROYALE";
            }
        }

        public static string ModeBlurb(MatchMode m)
        {
            switch (m)
            {
                case MatchMode.Tdm:
                    return "TEAM DEATHMATCH \u00B7 FIRST TO " + TdmKillsToWin +
                        " \u00B7 NO ZONE";
                case MatchMode.Domination:
                    return "DOMINATION \u00B7 HOLD FLAGS \u00B7 FIRST TO " + DomScoreLimit;
                case MatchMode.GunGame:
                    return "GUN GAME \u00B7 EVERY KILL UPGRADES \u00B7 FINISH WITH THE PISTOL";
                default:
                    return "BATTLE ROYALE \u00B7 SHRINKING ZONE \u00B7 LAST TEAM STANDING";
            }
        }

        /// <summary>Respawn modes share the no-zone, no-loot loop (TDM,
        /// Domination, Gun Game); Royale is the only one-life mode.</summary>
        public static bool IsRespawnMode(MatchMode m) => m != MatchMode.Royale;

        /// <summary>Weapon granted for a Gun Game tier (clamped).</summary>
        public static WeaponId GunGameWeapon(int tier) =>
            GunGameLadder[Math.Clamp(tier, 0, GunGameLadder.Length - 1)];

        public static bool NearDomPoint(float x, float z, float margin)
        {
            float ax = x - DomPointAX, az = z - DomPointAZ;
            float bx = x - DomPointBX, bz = z - DomPointBZ;
            float cx = x - DomPointCX, cz = z - DomPointCZ;
            float m = DomCaptureRadius + margin;
            return ax * ax + az * az < m * m
                || bx * bx + bz * bz < m * m
                || cx * cx + cz * cz < m * m;
        }

        // Pickup spawn cadence: total pickups on map at start.
        public const int HealthPackCount = 10;
        public const int AmmoPackCount = 8;
        public const float HealthPackHeal = 40f;
        public const float PickupRespawnSec = 30f;

        // Battle-royale loot (CODM-style).
        public const int WeaponSlotCount = 2;
        public const int WeaponPickupCount = 14;
        public const int ArmorPickupCount = 6;
        public const int HelmetPickupCount = 4;
        public const int GrenadePickupCount = 6;
        public const int MedkitPickupCount = 5;
        public const int CreditPickupCount = 6;
        public const int MaxGrenades = 3;
        public const int MaxMedkits = 3;
        public const int MaxReserveAmmo = 180;
        public const int AmmoPackRefill = 60;

        // Armor / helmets — armor eats a slice of every bullet hit until its
        // durability runs out; helmets blunt headshots.
        public const float ArmorAbsorbFrac = 0.65f;
        public static readonly float[] ArmorMaxHp = { 0f, 40f, 70f, 110f };
        public const int ArmorMaxLevel = 3;
        public const int HelmetMaxLevel = 2;
        public const float HelmetHeadshotReduction = 0.15f;

        // Airdrops — a crate parachutes into the zone on a schedule, worth
        // fighting for: guaranteed Epic+ gun with every attachment, drawn from
        // one reserved id block so crate ids never collide with ground loot.
        public const int AirdropIdBase = 10000;       // first crate pickup id
        public const float AirdropFirstAt = 60f;      // seconds to first drop
        public const float AirdropInterval = 90f;     // seconds between drops
        public const float AirdropFallTime = 7f;      // seconds of descent
        public const float AirdropSpawnHeight = 45f;  // metres above ground
        public const float AirdropCrateRadius = 1.2f; // ground clearance radius
        public const Rarity AirdropMinRarity = Rarity.Epic;

        // Buy stations (CODM-style shops): a few seeded terminals on the map
        // all serving the same fixed offer list. Desktop taps keys 1-5, touch
        // taps the menu rows; the host validates station, reach, credits and
        // caps on every purchase.
        public const int BuyStationCount = 3;
        public const float BuyStationRadius = 1.6f;   // clearance from solids
        public const float BuyRange = 3.5f;           // metres to reach a shop
        public const float BuyRangeSq = BuyRange * BuyRange;
        public const int KillCredit = 50;             // credits per elimination
        public const Rarity BuyGunMinRarity = Rarity.Epic;

        // The fixed station menu — key/row index maps into this array.
        public static readonly BuyOffer[] BuyOffers =
        {
            new BuyOffer { Name = "VEST MK II",   Cost = 75,  Kind = BuyKind.Vest,   Level = 2 },
            new BuyOffer { Name = "HELMET MK II", Cost = 50,  Kind = BuyKind.Helmet, Level = 2 },
            new BuyOffer { Name = "MEDKIT",       Cost = 40,  Kind = BuyKind.Medkit },
            new BuyOffer { Name = "FRAG GRENADE", Cost = 30,  Kind = BuyKind.Grenade },
            new BuyOffer { Name = "EPIC GUN",     Cost = 150, Kind = BuyKind.Gun },
        };

        // Classes — one active ability each, picked in the lobby. Effects:
        //   Medic    RESTORE     instant heal pulse (self + nearby allies)
        //   Scout    REVEAL      friendly minimaps ping nearby enemies
        //   Breacher OVERCHARGE  weapon damage ×1.5 for a few seconds
        //   Sprinter SLIPSTREAM  movement speed ×1.35 for a few seconds
        public static readonly ClassDef[] Classes =
        {
            new ClassDef { Name = "FIELD MEDIC", Ability = "RESTORE", Short = "PULSE",
                Desc = "Heal 40 HP on you, 30 HP on allies within 6 m",
                Cooldown = 45f, Duration = 0f },
            new ClassDef { Name = "SCOUT", Ability = "REVEAL", Short = "SCAN",
                Desc = "Enemies within 25 m ping on friendly minimaps for 6 s",
                Cooldown = 40f, Duration = 6f },
            new ClassDef { Name = "BREACHER", Ability = "OVERCHARGE", Short = "DMG+",
                Desc = "Weapon damage ×1.5 for 6 s",
                Cooldown = 45f, Duration = 6f },
            new ClassDef { Name = "SPRINTER", Ability = "SLIPSTREAM", Short = "RUN+",
                Desc = "Movement speed ×1.35 for 6 s",
                Cooldown = 40f, Duration = 6f },
        };
        public const byte ClassCount = 4;

        public const float AbilityHealSelf = 40f;      // RESTORE: caster heal
        public const float AbilityHealTeam = 30f;      // RESTORE: ally heal
        public const float AbilityHealRange = 6f;      // RESTORE: ally radius
        public const float AbilityHealRangeSq = AbilityHealRange * AbilityHealRange;
        public const float RevealRange = 25f;          // REVEAL: ping radius
        public const float RevealRangeSq = RevealRange * RevealRange;
        public const float OverchargeMult = 1.5f;      // OVERCHARGE: damage ×
        public const float SlipstreamMult = 1.35f;     // SLIPSTREAM: speed ×

        // DBNO — down-but-not-out knockdowns + team revives (CODM-style).
        // Lethal PLAYER damage drops a player to their knees instead of
        // eliminating them; they bleed out unless a teammate picks them up.
        public const float KnockBleedSec = 20f;       // bleed-out time while downed
        public const float ReviveChannel = 5f;        // seconds of contact to revive
        public const float ReviveHp = 50f;            // hp restored on revive
        public const float DownedSpeed = 2.1f;        // crawl speed while downed
        public const float ReviveRange = 3f;          // metres of revive contact
        public const float ReviveRangeSq = ReviveRange * ReviveRange;

        // Vehicles — CODM-style ground transport. The driver steers with the
        // movement stick; everyone rides sealed inside (no shooting, healing
        // or looting from a car), so a hull is protection you pay for with a
        // destructible, 600 hp body that anyone can focus down.
        public const int VehicleCount = 5;
        public const int VehicleSeats = 4;
        public const float VehicleHp = 600f;
        public const float VehicleMaxSpeed = 21f;      // m/s forward
        public const float VehicleReverseSpeed = 8f;   // m/s backward
        public const float VehicleAccel = 13f;         // m/s² on the throttle
        public const float VehicleBrake = 26f;         // m/s² stopping power
        public const float VehicleDrag = 10f;          // m/s² coast-down
        public const float VehicleTurnRate = 1.6f;     // rad/s at full grip
        public const float VehicleGripSpeed = 7f;      // speed for full steering
        public const float VehicleRadius = 1.7f;       // hull radius (metres)
        public const float VehicleEnterRangeSq = 4f * 4f;
        public const float VehicleRamDamage = 40f;     // per ram at full speed
        public const float VehicleRamMinSpeed = 8f;    // below this: no ram
        public const float VehicleRamRadiusSq = 2.3f * 2.3f;
        public const float VehicleRamCooldown = 0.7f;  // between ram hits
        public const float VehicleShotRadiusSq = 2.4f * 2.4f; // 2D shot hitbox
        public const float VehicleBlastRadius = 5f;    // wreck explosion
        public const float VehicleBlastDamage = 55f;

        // Shooting into a vehicle reports a negative hit id: -1 is a miss,
        // anything <= -2 is vehicle (-(id + 2)).
        public static int VehicleHitId(int vehicleId) => -(vehicleId + 2);
        public static int VehicleIdFromHit(int hitId) => hitId <= -2 ? -hitId - 2 : -1;

        // Throwables / healing.
        public const float GrenadeDamage = 55f;
        public const float GrenadeRadius = 5f;
        public const float GrenadeFuse = 2.0f;
        public const float GrenadeSpeed = 14f;
        public const float GrenadeUpBias = 4.5f;
        public const float GrenadeBounceDamp = 0.4f;
        public const float MedkitHeal = 75f;
        public const float MedkitChannel = 2.2f;
        public const float PickupRangeSq = 2.2f * 2.2f;

        // Networking
        public const int TcpPort = 47777;              // game traffic
        public const int UdpDiscoveryPort = 47778;     // LAN room discovery
        public const float SnapshotHz = 30f;           // state broadcast rate
        public const float ClientSendHz = 30f;
        public const float InterpDelay = 0.10f;        // remote-player buffer
        public const float SnapshotPeriod = 1f / SnapshotHz;
        public const float ClientTimeout = 6f;
        public const int ProtocolVersion = 12;        // v12: stance in ClientState + snapshot flags
        public const string GameName = "LastRing";
    }

    /// <summary>Team assignment: fills Alpha first, then Bravo (auto-balance).</summary>
    public static class TeamBalancer
    {
        public static Team Pick(int alphaCount, int bravoCount)
        {
            if (alphaCount >= Rules.TeamSize) return Team.Bravo;
            if (bravoCount >= Rules.TeamSize) return Team.Alpha;
            return alphaCount <= bravoCount ? Team.Alpha : Team.Bravo;
        }
    }
}
