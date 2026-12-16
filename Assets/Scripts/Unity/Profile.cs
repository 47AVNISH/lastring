using LastRing.Core;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Local player record: lifetime XP plus the handful of counters
    /// the menu shows. There is no account and no server, so this is simply a
    /// few PlayerPrefs keys - which also means it survives an app update and
    /// needs no migration step.</summary>
    public static class Profile
    {
        private const string KXp = "pr.xp";
        private const string KMatches = "pr.matches";
        private const string KWins = "pr.wins";
        private const string KKills = "pr.kills";
        private const string KDeaths = "pr.deaths";

        public static int Xp { get; private set; }
        public static int Matches { get; private set; }
        public static int Wins { get; private set; }
        public static int Kills { get; private set; }
        public static int Deaths { get; private set; }

        private static bool _loaded;

        public static int Level => Progression.LevelAt(Xp);
        public static string Rank => Progression.RankName(Level);

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            Xp = Mathf.Max(0, PlayerPrefs.GetInt(KXp, 0));
            Matches = Mathf.Max(0, PlayerPrefs.GetInt(KMatches, 0));
            Wins = Mathf.Max(0, PlayerPrefs.GetInt(KWins, 0));
            Kills = Mathf.Max(0, PlayerPrefs.GetInt(KKills, 0));
            Deaths = Mathf.Max(0, PlayerPrefs.GetInt(KDeaths, 0));
        }

        /// <summary>XP earned by the most recent match, for the results
        /// screen. Cleared when the next match starts.</summary>
        public struct MatchAward
        {
            public Progression.Reward Reward;
            public int XpBefore;
            public int LevelBefore;
            public int LevelAfter;
            public bool LevelUp;
            public bool Valid;
        }

        private static MatchAward _last;

        public static MatchAward LastAward
        {
            get { EnsureLoaded(); return _last; }
        }

        public static void ClearLastAward() => _last = default;

        /// <summary>Bank one finished match. Called once per match from the
        /// game loop (not from the UI), so opening and closing the results
        /// screen cannot award XP twice.</summary>
        public static MatchAward Award(int kills, int deaths, float damage,
            bool win, bool draw, bool practice)
        {
            EnsureLoaded();

            var a = new MatchAward
            {
                Reward = Progression.MatchXp(kills, damage, win, draw, practice),
                XpBefore = Xp,
                LevelBefore = Level,
                Valid = true,
            };

            int before = Xp;
            Xp += a.Reward.Total;
            a.LevelAfter = Level;
            a.LevelUp = a.LevelAfter > a.LevelBefore;

            Matches++;
            if (win) Wins++;
            Kills += Mathf.Max(0, kills);
            Deaths += Mathf.Max(0, deaths);

            // Safety net: a corrupt pref must never produce a negative total,
            // and totals only ever move forward from here.
            if (Xp < before) Xp = before;

            PlayerPrefs.SetInt(KXp, Xp);
            PlayerPrefs.SetInt(KMatches, Matches);
            PlayerPrefs.SetInt(KWins, Wins);
            PlayerPrefs.SetInt(KKills, Kills);
            PlayerPrefs.SetInt(KDeaths, Deaths);
            PlayerPrefs.Save();

            _last = a;
            return a;
        }

        /// <summary>Wipe the record. Not exposed in the UI on purpose - a
        /// LAN night's levels are the point - but kept for tooling, tests and
        /// a future "start over" option.</summary>
        public static void Reset()
        {
            PlayerPrefs.DeleteKey(KXp);
            PlayerPrefs.DeleteKey(KMatches);
            PlayerPrefs.DeleteKey(KWins);
            PlayerPrefs.DeleteKey(KKills);
            PlayerPrefs.DeleteKey(KDeaths);
            PlayerPrefs.Save();
            Xp = Matches = Wins = Kills = Deaths = 0;
            _last = default;
            _loaded = true;
        }
    }
}
