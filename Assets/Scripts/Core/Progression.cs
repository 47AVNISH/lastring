using System;

namespace LastRing.Core
{
    /// <summary>Experience and rank maths, kept pure so the curve, the rank
    /// bands and the match payout are all testable without Unity.
    ///
    /// LastRing has no account and no server, so progression is a local
    /// record of how much the player has actually played: XP only ever
    /// grows, and a match's payout is derived from that match's own stats.
    /// Nothing here can be bought or transferred, which is the point - it
    /// exists to give a LAN night a sense of continuity.</summary>
    public static class Progression
    {
        public const int MaxLevel = 50;

        /// <summary>XP needed to go from <paramref name="level"/> to the
        /// next one. Grows slowly (50, 68, 86 ...) so early levels arrive in
        /// a session and the last ten are a long-term goal.</summary>
        public static int Step(int level)
        {
            if (level < 1 || level >= MaxLevel) return 0;
            return 50 + 18 * (level - 1);
        }

        /// <summary>Lifetime XP required to *reach* a level. Level 1 is 0.</summary>
        public static int TotalFor(int level)
        {
            if (level <= 1) return 0;
            if (level > MaxLevel) level = MaxLevel;
            int total = 0;
            for (int l = 1; l < level; l++) total += Step(l);
            return total;
        }

        /// <summary>Current level for a lifetime XP figure, clamped to
        /// 1..<see cref="MaxLevel"/>.</summary>
        public static int LevelAt(int xp)
        {
            if (xp <= 0) return 1;
            int level = 1;
            while (level < MaxLevel && xp >= TotalFor(level + 1)) level++;
            return level;
        }

        /// <summary>XP earned inside the current level (progress bar fill).</summary>
        public static int XpInto(int xp)
        {
            int l = LevelAt(xp);
            int into = xp - TotalFor(l);
            return into < 0 ? 0 : into;
        }

        /// <summary>Size of the current level band; 0 at the cap.</summary>
        public static int XpNeed(int xp)
        {
            int l = LevelAt(xp);
            return l >= MaxLevel ? 0 : Step(l);
        }

        /// <summary>Rank title shown next to the level badge.</summary>
        public static string RankName(int level)
        {
            if (level < 1) level = 1;
            if (level >= MaxLevel) return "LEGEND";
            if (level >= 46) return "WARLORD";
            if (level >= 41) return "COMMANDER";
            if (level >= 36) return "COLONEL";
            if (level >= 31) return "MAJOR";
            if (level >= 26) return "CAPTAIN";
            if (level >= 21) return "LIEUTENANT";
            if (level >= 16) return "SERGEANT";
            if (level >= 11) return "CORPORAL";
            if (level >= 6) return "PRIVATE";
            return "RECRUIT";
        }

        /// <summary>Payout breakdown for one finished match. Separate fields
        /// so the results screen can itemise instead of showing a mystery
        /// number.</summary>
        public struct Reward
        {
            public int Base;
            public int Kills;
            public int Damage;
            public int Result;
            public int Total;
            /// <summary>True when the reduced solo-practice rate applied, so
            /// the results screen can say why the parts do not add up to
            /// <see cref="Total"/>.</summary>
            public bool Practice;
        }

        /// <summary>XP for one match. Kill and damage XP are capped so a
        /// single lopsided practice round cannot skip several levels; the
        /// result bonus keeps winning worth more than farming.</summary>
        public static Reward MatchXp(int kills, float damage, bool win, bool draw,
            bool practice)
        {
            var r = new Reward();
            r.Base = 50;
            r.Kills = Clamp(kills, 0, 40) * 12;
            r.Damage = Clamp((int)(damage / 120f), 0, 120);
            r.Result = draw ? 25 : win ? 60 : 20;

            float mult = practice ? 0.75f : 1f;
            r.Practice = practice;
            r.Total = (int)Math.Round((r.Base + r.Kills + r.Damage + r.Result) * mult);
            return r;
        }

        private static int Clamp(int v, int lo, int hi) =>
            v < lo ? lo : v > hi ? hi : v;
    }
}
