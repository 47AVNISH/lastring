using System.Collections.Generic;
using UnityEngine;
using LastRing.Core;
using LastRing.Unity.Net;

namespace LastRing.Unity
{
    /// <summary>Every pixel of UI, drawn with IMGUI so the whole game needs no
    /// scene files or canvas prefabs. Includes menus, the combat HUD, touch
    /// controls and the minimap.</summary>
    public sealed class HUD : MonoBehaviour
    {
        public static HUD I;

        private GameManager _gm;

        // styles (created lazily inside OnGUI)
        private GUIStyle _title, _h1, _label, _small, _btn, _btnBig, _btnMode, _btnKit, _btnMap, _center;
        private Texture2D _white, _circle, _vig;
        private Texture2D _btnBg, _btnBgHover, _btnBgActive;

        /// <summary>Amber edge accent used by every combat panel (CODM-style
        /// frames read better than plain black boxes).</summary>
        private static readonly Color Accent = new Color(1f, 0.72f, 0.18f);

        /// <summary>Default roster/stat text colour (soft white-grey so the
        /// amber accent stays the loudest thing on a panel).</summary>
        private static readonly Color LabelC = new Color(0.82f, 0.85f, 0.9f);

        // minimap
        private Texture2D _mapTex;
        private Color32[] _mapBase;
        private const int MapRes = 160;
        private float _mapNextUpdate;

        // ADS scope overlay + settings screen state
        private Texture2D _scope;
        private bool _settingsOpen;
        private bool _lockerOpen;
        private bool _loadoutOpen;
        private bool _onlineOpen;

        /// <summary>Last status string seen, so a lobby outcome plays its
        /// sound once instead of on every frame the label is drawn.</summary>
        private string _lastStatus = "";

        /// <summary>Last room code drawn in the host lobby, for the same
        /// once-only reason (the code is redrawn every frame).</summary>
        private string _lastHostCode = "";

        /// <summary>True for every status that means something went wrong —
        /// dead relay, refused join, missing fields. Drives the deny sound;
        /// the label style picks its own subset.</summary>
        private static bool StatusIsError(string s) =>
            s.StartsWith("Join failed") || s.StartsWith("Disconnected")
            || s.StartsWith("Relay failed") || s.StartsWith("Host timed out")
            || s.StartsWith("Enter a relay") || s.StartsWith("Enter the host");

        // Map maker: selected palette entry (Palette = eraser), rotation for
        // the next piece, and the cached "cell already taken by the arena"
        // grid so a tap can be refused before it is written.
        private int _mapTool;
        private int _mapRot;
        private bool[,] _mapFree;
        private int _mapFreeFor = -1;
        private int _mapPaintX = int.MinValue;
        private int _mapPaintZ = int.MinValue;
        private bool _mapDirty;
        private float _mapRefreshAt;
        private string _mapMsg = "";
        private float _mapMsgUntil;
        private readonly List<string> _mapUndo = new List<string>();
        private readonly List<string> _mapRedo = new List<string>();
        private bool _mapStroke;
        private Rect _mapTopBar;
        private Rect _mapBottomBar;
        private GUIStyle _mapTitle, _mapInfo, _mapMeta;
        private float _mapPinchDist;
        private Vector2 _mapPinchMid;
        private bool _mapPanning;
        private Vector2 _mapPanLast;
        // v1.20 phase 3: map rules sheet and the named map library.
        private bool _mapRulesOpen;
        private bool _mapLibOpen;
        private Rect _mapRulesRect;
        private Rect _mapLibRect;
        private string _mapLibName = "";
        private int _mapLibPage;

        private void Awake()
        {
            I = this;
            _gm = GetComponent<GameManager>();
            if (_gm == null) _gm = GameManager.I;
        }

        /// <summary>True while the settings overlay covers the pause menu —
        /// the pause rows must ignore taps aimed at settings.</summary>
        public static bool SettingsOpen => I != null && I._settingsOpen;

        private void OnDestroy()
        {
            if (I == this) I = null;
            DisposeOpPreview();
        }

        /// <summary>Open the settings overlay (pause menu's SETTINGS row is
        /// driven by InputManager, not IMGUI — see HUD.DrawPause).</summary>
        public void OpenSettings() => _settingsOpen = true;

        /* ================= entry ================= */

        private void OnGUI()
        {
            if (_gm == null) _gm = GameManager.I;
            if (_gm == null) return;

            EnsureTextures();
            BuildStylesIfNeeded();

            var oldMatrix = GUI.matrix;
            // Translate to the top-left of the safe area (identity on
            // desktop / no-notch screens) so edge UI clears phone notches.
            GUI.matrix = Matrix4x4.TRS(
                new Vector3(HudLayout.SafeOriginPx.x, HudLayout.SafeOriginPx.y, 0f),
                Quaternion.identity,
                new Vector3(HudLayout.Scale, HudLayout.Scale, 1f));

            try
            {
                float w = HudLayout.W, h = HudLayout.H;

                // Status is written from every mode — menu validation, the
                // connecting screen, a mid-match drop — so the sound edge
                // detects here, common to all of them. Inside DrawMenu it
                // would never fire once a join has started (Mode is no longer
                // Menu, so DrawConnecting draws the status instead).
                if (_gm.Status.Length > 0)
                {
                    if (_gm.Status != _lastStatus)
                    {
                        if (StatusIsError(_gm.Status)) Sfx.Play("deny", 0.7f);
                        else if (_gm.Status == "Connected") Sfx.Play("confirm", 0.7f);
                        _lastStatus = _gm.Status;
                    }
                }
                else _lastStatus = "";

                if (_gm.Mode == AppMode.Menu)
                {
                    if (_gm.Editing) DrawMapEditor(w, h);
                    else DrawMenu(w, h);
                }
                else
                {
                    DrawWorldLabels();
                    DrawCombatHud(w, h);
            DrawStreaks(w, h);
                    // The live touch cluster is hidden while paused/editing:
                    // the pause rows sit where the thumb controls were, and
                    // the layout editor draws its own outlined copy instead.
                    if (InputManager.TouchMode && _gm.Local != null && !_gm.Paused)
                        DrawTouchControls(w, h);
                    // Pause / view icons live in the top-right on every input
                    // scheme (they are customisable touch controls, but the
                    // desktop preview should still show where they are).
                    if (_gm.Local != null && !_gm.Paused) DrawTopIcons();

                    // Post-match results cover the combat HUD; the scoreboard
                    // (TAB / K-D button) sits on top during live play.
                    if (_gm.State == GameState.Finished) DrawResults(w, h);
                    else if (ShowScoreboard()) DrawScoreboard(w, h);

                    if (_gm.Local == null) DrawConnecting(w, h);
                    else if (_gm.State == GameState.Lobby && _gm.Mode == AppMode.Host) DrawHostLobby(w, h);
                    else if (_gm.State == GameState.Lobby) DrawClientLobby(w, h);

                    if (InputManager.HudEdit) DrawHudEdit(w, h);
                    else if (_gm.Paused) DrawPause(w, h);
                }

                // Settings is the top-most layer (menu or pause beneath);
                // leaving the pause screen closes it automatically.
                if (_settingsOpen && _gm.Mode != AppMode.Menu && !_gm.Paused)
                    _settingsOpen = false;
                if (InputManager.HudEdit && _settingsOpen) _settingsOpen = false;
                if (_settingsOpen) DrawSettings(w, h);

                // Locker sits above the main menu (cosmetics are picked
                // before queuing, so there is never a local player to update
                // mid-match).
                if (_lockerOpen && _gm.Mode != AppMode.Menu) _lockerOpen = false;
                if (_lockerOpen) DrawLocker(w, h);
                else if (_opRt != null) DisposeOpPreview();

                // Loadout is the gameplay twin of the Locker: pick the spawn
                // primary before hosting or joining.
                if (_loadoutOpen && _gm.Mode != AppMode.Menu) _loadoutOpen = false;
                if (_loadoutOpen) DrawLoadout(w, h);

                // Online sheet: relay host / join across the internet.
                if (_onlineOpen && _gm.Mode != AppMode.Menu) _onlineOpen = false;
                if (_onlineOpen) DrawOnline(w, h);
            }
            finally
            {
                GUI.matrix = oldMatrix;
            }
        }

        /* ================= main menu ================= */

        private void DrawMenu(float w, float h)
        {
            Dim(0.55f);

            float cx = w * 0.5f;
            float bw = 380f;

            GUI.Label(new Rect(0, h * 0.10f, w, 90), Rules.GameName, _title);
            // Amber accent bar under the title (CODM-style underscore).
            DrawRect(new Rect(cx - 160, h * 0.10f + 84, 320, 4),
                new Color(Accent.r, Accent.g, Accent.b, 0.85f));
            // Version tag, top-right — the build identifies itself.
            GUI.Label(new Rect(w - 176, 14, 162, 30), "v" + Application.version, _small);
            DrawRankCard();
            if (_gm.Status.Length > 0)
                GUI.Label(new Rect(0, h * 0.10f + 94, w, 30), _gm.Status,
                    _gm.Status.StartsWith("Join failed") || _gm.Status.StartsWith("Disconnected")
                        ? BadLabel() : _center);

            // Framed glass panel behind the form — sized to the content so
            // the room list stays inside the frame.
            var rooms = Discovery.RecentRooms();
            if (rooms.Count > 2) rooms = rooms.GetRange(0, 2);
            float formTop = h * 0.30f;
            float yName = formTop;
            float yMode = yName + 60f;
            float yMap = yMode + 92f;
            float yGo = yMap + 46f;
            float yKit = yGo + 62f;
            float yRooms = yKit + 104f;
            float roomsBlock = rooms.Count > 0 ? 24f + rooms.Count * 58f : 24f;
            float formBottom = yRooms + roomsBlock + 52f;
            DrawPanel(new Rect(cx - bw * 0.5f - 24, formTop - 54,
                bw + 48, formBottom - (formTop - 54)), 0.55f);

            // While settings, the locker or the loadout sheet is open the
            // menu beneath is display-only.
            GUI.enabled = !_settingsOpen && !_lockerOpen && !_loadoutOpen && !_onlineOpen;

            // Name row: full width — the field needs the room on phones.
            GUI.Label(new Rect(cx - bw * 0.5f, yName, 74, 58), "NAME", _label);
            _gm.PlayerName = GUI.TextField(new Rect(cx - bw * 0.5f + 78, yName + 6,
                bw - 78f, 42), _gm.PlayerName ?? "", 16);

            // Mode select: four rulesets in a 2x2 grid, amber underline on
            // the active one (CODM-style mode tiles).
            float mw = (bw - 8f) * 0.5f;
            var modeNames = new[] { "BATTLE ROYALE", "DEATHMATCH", "DOMINATION", "GUN GAME" };
            for (int i = 0; i < 4; i++)
            {
                float mx = cx - bw * 0.5f + (i % 2 == 0 ? 0f : mw + 8f);
                float my = yMode + (i < 2 ? 0f : 46f);
                var r = new Rect(mx, my, mw, 42f);
                if (Button(r, modeNames[i], _btnMode)) _gm.ModeSel = (MatchMode)i;
                if ((int)_gm.ModeSel == i)
                    DrawRect(new Rect(r.x + 4, r.yMax - 3, r.width - 8, 3), Accent);
            }

            // Map selector.
            float arrowW = 52f;
            if (Button(new Rect(cx - bw * 0.5f, yMap, arrowW, 42f), "<", _btn))
            {
                _gm.MapSel = WorldBuilder.Cycle(_gm.MapSel, -1);
                _gm.SelectMap(_gm.MapSel);
            }
            if (Button(new Rect(cx + bw * 0.5f - arrowW, yMap, arrowW, 42f), ">", _btn))
            {
                _gm.MapSel = WorldBuilder.Cycle(_gm.MapSel, 1);
                _gm.SelectMap(_gm.MapSel);
            }
            var mapStyle = new GUIStyle(_center);
            mapStyle.fontSize = 22;
            mapStyle.normal.textColor = new Color(1f, 0.85f, 0.45f);
            GUI.Label(new Rect(cx - bw * 0.5f + arrowW + 4f, yMap,
                bw - arrowW * 2f - 8f, 42f),
                "MAP  ·  " + WorldBuilder.Name(_gm.MapSel), mapStyle);

            // Launch row: host the selected ruleset / sandbox alone.
            if (Button(new Rect(cx - bw * 0.5f, yGo, bw * 0.60f - 4f, 58f),
                "HOST MATCH", _btnBig))
                _gm.HostGame();
            if (Button(new Rect(cx - bw * 0.5f + bw * 0.60f + 4f, yGo,
                bw * 0.40f - 4f, 58f), "SOLO", _btn))
                _gm.HostGame(solo: true);

            // Settings + Locker share their own row (half width each).
            // Settings + Locker + map maker share a row. The map maker is the
            // only way a player's own cover reaches a match, so it lives on
            // the main menu rather than inside settings.
            // Settings / Locker / Loadout on row 1 (three 121 px columns),
            // Map Maker / Online Play on row 2 (two 186 px columns). Two rows
            // keep the room list and the footer inside the 720 px design height.
            float yKit2 = yKit + 50f;
            float half = (bw - 8f) * 0.5f;
            float third = (bw - 16f) / 3f;
            if (Button(new Rect(cx - bw * 0.5f, yKit, third, 44f), "SETTINGS", _btnMode))
                _settingsOpen = true;
            if (Button(new Rect(cx - bw * 0.5f + third + 8f, yKit, third, 44f),
                "LOCKER", _btnMode))
                _lockerOpen = true;
            if (Button(new Rect(cx - bw * 0.5f + (third + 8f) * 2f, yKit, third, 44f),
                "LOADOUT", _btnMode))
                _loadoutOpen = true;
            if (Button(new Rect(cx - bw * 0.5f, yKit2, half, 44f),
                "MAP MAKER", _btnMode))
                _gm.OpenMapEditor();
            if (Button(new Rect(cx - bw * 0.5f + half + 8f, yKit2, half, 44f),
                "ONLINE PLAY", _btnMode))
            {
                _onlineOpen = true;
                _gm.Status = "";
                Sfx.Play("click", 0.6f);
            }

            // Discovered rooms.
            float ry = yRooms;
            if (rooms.Count > 0)
            {
                GUI.Label(new Rect(cx - bw * 0.5f, ry, bw, 24), "GAMES ON THIS WIFI", _small);
                ry += 26f;
                foreach (var room in rooms)
                {
                    string text = $"{room.HostName}   {room.Address}   ({room.Players}/{room.MaxPlayers})";
                    if (Button(new Rect(cx - bw * 0.5f, ry, bw, 52f), text, _btn))
                        _gm.JoinGame(room.Address);
                    ry += 58f;
                }
            }
            else
            {
                GUI.Label(new Rect(cx - bw * 0.5f, ry, bw, 24),
                    "No games found yet — or join by IP:", _small);
                ry += 26f;
            }

            // Manual join
            _gm.ManualIp = GUI.TextField(new Rect(cx - bw * 0.5f, ry, bw - 130, 42),
                _gm.ManualIp ?? "", 32);
            if (Button(new Rect(cx - bw * 0.5f + bw - 122, ry, 122, 42), "JOIN", _btn))
            {
                if (!string.IsNullOrWhiteSpace(_gm.ManualIp))
                    _gm.JoinGame(_gm.ManualIp.Trim());
            }

            GUI.enabled = true;

            string rules = Rules.ModeBlurb(_gm.ModeSel);
            if (MapLayout.HasRules)
                rules += "   ·   MAP: " + MapLayout.RulesText((int)_gm.ModeSel);
            GUI.Label(new Rect(0, h - 60f, w, 24), rules, _center);
            GUI.Label(new Rect(0, h - 34f, w, 24),
                "Same WiFi only · WASD + mouse or touch · V: first person", _small);
        }

        /* ================= connecting / lobbies ================= */

        /// <summary>Level badge, rank and XP bar in the menu's top-left
        /// corner: the one place progression is visible before a match.</summary>
        private void DrawRankCard()
        {
            Profile.EnsureLoaded();

            // The diag fingerprint is drawn in raw pixels at the very top of
            // the screen (GameManager.DiagTick), so push the card below it -
            // 74 raw px expressed in this scaled design space.
            float top = Mathf.Max(12f, 74f / Mathf.Max(0.5f, HudLayout.Scale));
            float d = top - 12f;

            var panel = new Rect(16f, top, 372f, 64f);
            DrawPanel(panel, 0.55f);

            var badge = new Rect(24f, 20f + d, 48f, 48f);
            DrawRect(badge, new Color(0.06f, 0.07f, 0.09f, 0.9f));
            DrawRect(new Rect(badge.x, badge.y, badge.width, 2f), Accent);
            DrawRect(new Rect(badge.x, badge.yMax - 2f, badge.width, 2f), Accent);
            DrawRect(new Rect(badge.x, badge.y, 2f, badge.height), Accent);
            DrawRect(new Rect(badge.xMax - 2f, badge.y, 2f, badge.height), Accent);

            var lv = new GUIStyle(_center) { fontSize = 26, fontStyle = FontStyle.Bold };
            lv.normal.textColor = Color.white;
            GUI.Label(badge, Profile.Level.ToString(), lv);

            var rank = new GUIStyle(_label) { fontSize = 19, fontStyle = FontStyle.Bold };
            rank.normal.textColor = Accent;
            GUI.Label(new Rect(82f, 16f + d, 290f, 24f), Profile.Rank, rank);

            int into = Progression.XpInto(Profile.Xp);
            int need = Progression.XpNeed(Profile.Xp);
            var det = new GUIStyle(_small) { fontSize = 14 };
            det.normal.textColor = new Color(1f, 1f, 1f, 0.72f);
            GUI.Label(new Rect(82f, 38f + d, 290f, 18f),
                "LEVEL " + Profile.Level + "   ·   "
                + (need > 0 ? into + " / " + need + " XP" : "MAX LEVEL")
                + "   ·   " + Profile.Matches
                + (Profile.Matches == 1 ? " MATCH" : " MATCHES"), det);

            DrawXpBar(new Rect(82f, 62f + d, 292f, 6f), into, need);
        }

        /// <summary>Amber XP fill on a dark trough.</summary>
        private void DrawXpBar(Rect r, int into, int need)
        {
            DrawRect(r, new Color(0f, 0f, 0f, 0.55f));
            if (need <= 0)
            {
                DrawRect(r, new Color(Accent.r, Accent.g, Accent.b, 0.85f));
                return;
            }
            float t = Mathf.Clamp01(into / (float)need);
            DrawRect(new Rect(r.x, r.y, r.width * t, r.height),
                new Color(Accent.r, Accent.g, Accent.b, 0.9f));
        }

        /// <summary>The round's XP payout, shown between the banner and the
        /// roster. Level-ups get the louder line.</summary>
        private void DrawMatchAward(float cx, float h)
        {
            var a = Profile.LastAward;
            if (!a.Valid) return;

            var panel = new Rect(cx - 320f, h * 0.30f - 58f, 640f, 50f);
            DrawPanel(panel, 0.5f);

            string head = a.LevelUp
                ? "LEVEL UP   ·   LEVEL " + a.LevelAfter + "  ·  "
                  + Progression.RankName(a.LevelAfter)
                : "LEVEL " + a.LevelAfter + "  ·  " + Progression.RankName(a.LevelAfter);
            var hs = new GUIStyle(_center) { fontSize = 19, fontStyle = FontStyle.Bold };
            hs.normal.textColor = a.LevelUp ? new Color(1f, 0.86f, 0.32f) : Color.white;
            GUI.Label(new Rect(panel.x + 10f, panel.y + 2f, panel.width - 20f, 24f),
                head + "   ·   +" + a.Reward.Total + " XP", hs);

            var det = new GUIStyle(_center) { fontSize = 12 };
            det.normal.textColor = new Color(1f, 1f, 1f, 0.65f);
            GUI.Label(new Rect(panel.x + 10f, panel.y + 25f, panel.width - 20f, 15f),
                "KILLS +" + a.Reward.Kills + "   ·   DAMAGE +" + a.Reward.Damage
                + "   ·   RESULT +" + a.Reward.Result + "   ·   BASE " + a.Reward.Base
                + (a.Reward.Practice ? "   ·   PRACTICE ×0.75" : ""), det);

            DrawXpBar(new Rect(panel.x + 10f, panel.y + 41f, panel.width - 20f, 5f),
                Progression.XpInto(Profile.Xp), Progression.XpNeed(Profile.Xp));
        }

        /// <summary>Post-match results: VICTORY / DEFEAT banner over the two
        /// team rosters with K/D/DMG columns, plus PLAY AGAIN for the host.</summary>
        private void DrawResults(float w, float h)
        {
            Dim(0.70f);

            bool won = _gm.Sim.HasWinner && _gm.Sim.Winner == _gm.MyTeam;
            float cx = w * 0.5f;

            var big = new GUIStyle(_title);
            big.fontSize = Mathf.RoundToInt(HudLayout.Scale * 64);
            big.normal.textColor = won ? Accent : new Color(1f, 0.45f, 0.4f);
            string headline = _gm.Sim.IsDraw ? "DRAW" : won ? "VICTORY" : "DEFEAT";
            GUI.Label(new Rect(0, h * 0.08f, w, 90), headline, big);
            GUI.Label(new Rect(0, h * 0.08f + 74, w, 30),
                _gm.Sim.IsDraw ? "MUTUAL ELIMINATION"
                    : _gm.Sim.Reason.ToString().ToUpper() + "  ·  "
                      + TeamName(_gm.Sim.Winner) + " WIN", _center);

            float panelW = Mathf.Min(640f, w - 40f);
            float x = cx - panelW * 0.5f;
            float y = h * 0.30f;
            DrawPanel(new Rect(x - 14, y - 14, panelW + 28, 372), 0.55f);

            var col = new GUIStyle(_center);
            col.fontSize = Mathf.RoundToInt(HudLayout.Scale * 17);

            foreach (Team team in new[] { Team.Alpha, Team.Bravo })
            {
                bool tWin = team == _gm.Sim.Winner;
                var hs = new GUIStyle(col);
                hs.normal.textColor = tWin ? Accent : LabelC;
                hs.alignment = TextAnchor.MiddleLeft;
                GUI.Label(new Rect(x + 6, y, panelW - 12, 30),
                    TeamName(team) + (tWin ? "   WINNERS" : ""), hs);
                y += 32f;

                GUI.Label(new Rect(x + 6, y, panelW * 0.44f, 22), "PLAYER", hs);
                var rs = new GUIStyle(hs);
                rs.alignment = TextAnchor.MiddleRight;
                GUI.Label(new Rect(x + panelW * 0.46f, y, panelW * 0.16f, 22), "K", rs);
                GUI.Label(new Rect(x + panelW * 0.63f, y, panelW * 0.16f, 22), "D", rs);
                GUI.Label(new Rect(x + panelW * 0.80f, y, panelW * 0.18f, 22), "DMG", rs);
                y += 26f;

                DrawRect(new Rect(x + 6, y - 3, panelW - 12, 1),
                    new Color(1f, 1f, 1f, 0.10f));
                y += 4f;

                foreach (var p in _gm.Sim.Players)
                {
                    if (p.Team != team) continue;
                    var s = _gm.StatOf(p.Id);
                    var ps = new GUIStyle(hs);
                    ps.normal.textColor = p.Id == _gm.MyId ? Color.white : LabelC;
                    GUI.Label(new Rect(x + 6, y, panelW * 0.44f, 24), p.Name, ps);
                    var ns = new GUIStyle(rs);
                    ns.normal.textColor = ps.normal.textColor;
                    GUI.Label(new Rect(x + panelW * 0.46f, y, panelW * 0.16f, 24), s.Kills.ToString(), ns);
                    GUI.Label(new Rect(x + panelW * 0.63f, y, panelW * 0.16f, 24), s.Deaths.ToString(), ns);
                    GUI.Label(new Rect(x + panelW * 0.80f, y, panelW * 0.18f, 24),
                        Mathf.RoundToInt(s.Dmg).ToString(), ns);
                    y += 26f;
                }
                y += 18f;
            }

            // Round payout sits between the banner and the restart controls.
            DrawMatchAward(cx, h);

            // Host runs the next round; clients wait for the host's restart
            // (or the auto-lobby countdown).
            if (_gm.Mode == AppMode.Host)
            {
                if (Button(new Rect(cx - 150, h - 120, 300, 60), "PLAY AGAIN", _btnBig))
                    _gm.PlayAgain();
            }
            else
            {
                GUI.Label(new Rect(0, h - 116, w, 30),
                    "Waiting for the host to start the next match…", _center);
            }
            if (Button(new Rect(cx - 150, h - 54, 300, 46),
                _gm.Solo ? "BACK TO MENU" : "BACK TO LOBBY", _btn))
                _gm.BackToMenu();
        }

        /// <summary>Live scoreboard: TAB on desktop, the K/D button on touch.</summary>
        private bool ShowScoreboard()
        {
            if (_gm.Sim == null || _gm.State != GameState.Playing) return false;
            return InputManager.TouchMode ? InputManager.ScoreToggle : InputManager.ScoreHeld;
        }

        private void DrawScoreboard(float w, float h)
        {
            Dim(0.55f);
            float cx = w * 0.5f;
            float panelW = Mathf.Min(560f, w - 40f);
            float x = cx - panelW * 0.5f;
            float y = h * 0.16f;
            DrawPanel(new Rect(x - 14, y - 14, panelW + 28, 388), 0.55f);

            // _title is 72 px - far taller than this 40 px row, so the old
            // call clipped "SCOREBOARD" into a row of bars. _h1 (34) fits.
            GUI.Label(new Rect(x, y, panelW, 40), "SCOREBOARD", _h1);
            if (_gm.PingMs >= 0)
            {
                var ns = new GUIStyle(_small) { fontSize = 15, alignment = TextAnchor.MiddleRight };
                ns.normal.textColor = _gm.PingMs < 80 ? Accent
                    : _gm.PingMs < 160 ? new Color(1f, 0.86f, 0.4f)
                    : new Color(1f, 0.45f, 0.35f);
                GUI.Label(new Rect(x, y, panelW, 40),
                    "PING " + _gm.PingMs + " ms", ns);
            }
            y += 46f;

            var col = new GUIStyle(_center);
            col.fontSize = Mathf.RoundToInt(HudLayout.Scale * 17);
            var hs = new GUIStyle(col);
            hs.alignment = TextAnchor.MiddleLeft;

            GUI.Label(new Rect(x + 6, y, panelW * 0.44f, 24), "PLAYER", hs);
            var rs = new GUIStyle(hs);
            rs.alignment = TextAnchor.MiddleRight;
            GUI.Label(new Rect(x + panelW * 0.46f, y, panelW * 0.16f, 24), "K", rs);
            GUI.Label(new Rect(x + panelW * 0.63f, y, panelW * 0.16f, 24), "D", rs);
            GUI.Label(new Rect(x + panelW * 0.80f, y, panelW * 0.18f, 24), "DMG", rs);
            y += 28f;
            DrawRect(new Rect(x + 6, y, panelW - 12, 1), new Color(1f, 1f, 1f, 0.10f));
            y += 6f;

            foreach (Team team in new[] { Team.Alpha, Team.Bravo })
            {
                var ts = new GUIStyle(hs);
                ts.normal.textColor = team == _gm.MyTeam ? Accent : LabelC;
                GUI.Label(new Rect(x + 6, y, panelW, 24), TeamName(team), ts);
                y += 24f;

                foreach (var p in _gm.Sim.Players)
                {
                    if (p.Team != team) continue;
                    var s = _gm.StatOf(p.Id);
                    var ps = new GUIStyle(hs);
                    ps.normal.textColor = p.Id == _gm.MyId ? Color.white : LabelC;
                    GUI.Label(new Rect(x + 18, y, panelW * 0.44f, 24), p.Name, ps);
                    var ns = new GUIStyle(rs);
                    ns.normal.textColor = ps.normal.textColor;
                    GUI.Label(new Rect(x + panelW * 0.46f, y, panelW * 0.16f, 24), s.Kills.ToString(), ns);
                    GUI.Label(new Rect(x + panelW * 0.63f, y, panelW * 0.16f, 24), s.Deaths.ToString(), ns);
                    GUI.Label(new Rect(x + panelW * 0.80f, y, panelW * 0.18f, 24),
                        Mathf.RoundToInt(s.Dmg).ToString(), ns);
                    y += 26f;
                }
                y += 8f;
            }
        }

        private static string TeamName(Team t) => t == Team.Alpha ? "ALPHA" : t == Team.Bravo ? "BRAVO" : "—";

        private void DrawConnecting(float w, float h)
        {
            Dim(0.4f);
            GUI.Label(new Rect(0, h * 0.40f, w, 50),
                string.IsNullOrEmpty(_gm.Status) ? "Connecting..." : _gm.Status, _h1);
            if (Button(new Rect(w * 0.5f - 110, h * 0.40f + 70, 220, 52), "CANCEL", _btn))
                _gm.BackToMenu();
        }

        private void DrawHostLobby(float w, float h)
        {
            Dim(0.35f);
            float bw = 420f;
            float cx = w * 0.5f;

            // The room code appearing IS the host's success moment — the
            // thing they were waiting for — so it chimes exactly once.
            string code = _gm.OnlineHost ? _gm.OnlineCode : "";
            if (code.Length > 0 && code != _lastHostCode)
                Sfx.Play("confirm", 0.7f);
            _lastHostCode = code;

            GUI.Label(new Rect(0, h * 0.08f, w, 54),
                _gm.OnlineHost
                    ? "HOSTING ONLINE  -  CODE " + _gm.OnlineCode
                    : "HOSTING - players join via " + _gm.HostIp, _h1);
            var mi = new GUIStyle(_center);
            mi.fontSize = 22;
            mi.normal.textColor = new Color(1f, 0.85f, 0.45f);
            GUI.Label(new Rect(0, h * 0.08f + 58, w, 26),
                _gm.OnlineHost ? ModeLine() + "  |  relay " + _gm.RelayAddr : ModeLine(), mi);

            DrawRoster(cx - bw * 0.5f, h * 0.20f, bw);
            DrawClassPicker(cx - bw * 0.5f, h * 0.47f, bw);

            bool can = _gm.Sim != null && _gm.Sim.CanStart;
            GUI.enabled = can;
            if (Button(new Rect(cx - 170, h * 0.68f, 340, 64),
                can ? "START MATCH" : "NEEDS 1 PLAYER PER TEAM", _btnBig))
                _gm.StartMatchAsHost();
            GUI.enabled = true;

            if (Button(new Rect(cx - 110, h * 0.68f + 76, 220, 48), "STOP HOSTING", _btn))
                _gm.BackToMenu();
        }

        private void DrawClientLobby(float w, float h)
        {
            Dim(0.35f);
            float bw = 420f;
            float cx = w * 0.5f;

            GUI.Label(new Rect(0, h * 0.12f, w, 54),
                _gm.State == GameState.Lobby ? "WAITING FOR HOST..." : "", _h1);
            var mi = new GUIStyle(_center);
            mi.fontSize = 22;
            mi.normal.textColor = new Color(1f, 0.85f, 0.45f);
            GUI.Label(new Rect(0, h * 0.12f + 58, w, 26),
                ModeLine(), mi);
            DrawRoster(cx - bw * 0.5f, h * 0.24f, bw);
            DrawClassPicker(cx - bw * 0.5f, h * 0.50f, bw);

            if (Button(new Rect(cx - 110, h * 0.70f, 220, 52), "LEAVE", _btn))
                _gm.BackToMenu();
        }

        /// <summary>Ruleset line shown in both lobbies: what the host picked.</summary>
        private string ModeLine()
        {
            MatchMode show = _gm.Sim != null ? _gm.Sim.Mode : _gm.ModeSel;
            string line = Rules.ModeName(show) + "  ·  " + WorldBuilder.Name(_gm.MapSel);
            string rt = MapLayout.RulesText((int)show);
            if (rt.Length > 0) line += "  ·  " + rt;
            return line;
        }

        private void DrawRoster(float x, float y, float width)
        {
            float colW = width * 0.5f - 6f;
            DrawTeamColumn(x, y, colW, Team.Alpha);
            DrawTeamColumn(x + colW + 12f, y, colW, Team.Bravo);
        }

        /// <summary>Lobby class picker: four class buttons (selected one
        /// gets a cyan border) plus the chosen ability's detail line.</summary>
        private void DrawClassPicker(float x, float y, float width)
        {
            var local = _gm.Local;
            if (local == null) return;
            int cur = Mathf.Min(local.DisplayClass, Rules.ClassCount - 1);

            var head = new GUIStyle(_small);
            head.fontSize = 16;
            head.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            GUI.Label(new Rect(x, y, width, 20), "PICK CLASS", head);

            var clsBtn = new GUIStyle(_btn);
            clsBtn.fontSize = 16;
            float gap = 6f;
            float bw = (width - gap * (Rules.ClassCount - 1)) / Rules.ClassCount;
            for (int i = 0; i < Rules.ClassCount; i++)
            {
                var r = new Rect(x + i * (bw + gap), y + 24f, bw, 46f);
                if (Button(r, Rules.Classes[i].Name, clsBtn))
                    _gm.PickClass(i);
                if (i == cur) // selection border, drawn over the edges only
                {
                    var c = new Color(0.3f, 0.95f, 0.85f);
                    DrawRect(new Rect(r.x, r.y, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.y + r.height - 3f, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.y, 3f, r.height), c);
                    DrawRect(new Rect(r.x + r.width - 3f, r.y, 3f, r.height), c);
                }
            }

            var sel = Rules.Classes[cur];
            var desc = new GUIStyle(_small);
            desc.fontSize = 15;
            desc.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            GUI.Label(new Rect(x, y + 76f, width, 22),
                sel.Ability + " — " + sel.Desc
                + "   (" + (int)sel.Cooldown + "s CD)", desc);
        }

        private void DrawTeamColumn(float x, float y, float width, Team team)
        {
            var head = new GUIStyle(_h1);
            head.fontSize = 26;
            head.normal.textColor = team == Team.Alpha
                ? new Color(0.45f, 0.7f, 1f) : new Color(1f, 0.55f, 0.5f);
            GUI.Label(new Rect(x, y, width, 32),
                team == Team.Alpha ? "ALPHA" : "BRAVO", head);

            float rowY = y + 36f;
            if (_gm.Mode == AppMode.Host && _gm.Sim != null)
            {
                foreach (var p in _gm.Sim.Players)
                {
                    if (p.Team != team) continue;
                    string you = p.Id == _gm.MyId ? "  (you)" : "";
                    string tag = "  [" + Rules.Classes[
                        Mathf.Min(p.ClassId, Rules.ClassCount - 1)].Short + "]";
                    GUI.Label(new Rect(x, rowY, width, 30), p.Name + you + tag, _label);
                    rowY += 32f;
                }
            }
            else
            {
                if (_gm.Local != null && _gm.Local.Team == team)
                {
                    string myTag = "  [" + Rules.Classes[
                        Mathf.Min(_gm.Local.DisplayClass, Rules.ClassCount - 1)].Short + "]";
                    GUI.Label(new Rect(x, rowY, width, 30),
                        _gm.PlayerName + "  (you)" + myTag, _label);
                    rowY += 32f;
                }
                foreach (var v in _gm.Remotes.Values)
                {
                    if (v.Team != team) continue;
                    string tag = "  [" + Rules.Classes[
                        Mathf.Min(v.ClassId, Rules.ClassCount - 1)].Short + "]";
                    GUI.Label(new Rect(x, rowY, width, 30), v.PlayerName + tag, _label);
                    rowY += 32f;
                }
            }

            // fillers so both columns look balanced
            int size = _gm.Mode == AppMode.Host && _gm.Sim != null
                ? CountTeam(_gm.Sim, team)
                : CountRemotes(team);
            for (int i = size; i < Rules.TeamSize; i++)
            {
                var dim = new GUIStyle(_small);
                dim.normal.textColor = new Color(1f, 1f, 1f, 0.25f);
                GUI.Label(new Rect(x, rowY, width, 30), "— open —", dim);
                rowY += 32f;
            }
        }

        private static int CountTeam(MatchSim sim, Team t)
        {
            int n = 0;
            foreach (var p in sim.Players) if (p.Team == t) n++;
            return n;
        }

        private int CountRemotes(Team t)
        {
            int n = 0;
            if (_gm.Local != null && _gm.Local.Team == t) n++;
            foreach (var v in _gm.Remotes.Values) if (v.Team == t) n++;
            return n;
        }

        private void DrawPause(float w, float h)
        {
            Dim(0.6f);
            GUI.Label(new Rect(0, h * 0.30f, w, 60), "PAUSED", _title);
            // Drawn only: the rows are hit-tested in InputManager
            // (HudLayout.PauseResumeRect etc.) so RESUME works even when
            // IMGUI's canvas is offset from the finger.
            GUI.Label(HudLayout.PauseResumeRect, "RESUME", _btnBig);
            GUI.Label(HudLayout.PauseSettingsRect, "SETTINGS", _btn);
            GUI.Label(HudLayout.PauseLeaveRect, "LEAVE GAME", _btn);
            GUI.Label(HudLayout.PauseCustomizeRect, "CUSTOMIZE HUD", _btn);
        }

        /* ================= HUD layout editor ================= */

        /// <summary>Drag-anywhere control layout (CODM/PUBGM style). Every
        /// button is outlined with its name; InputManager drives the drags
        /// and the DONE/RESET rows, so this is pure drawing.</summary>
        private void DrawHudEdit(float w, float h)
        {
            Dim(0.6f);
            GUI.Label(new Rect(0, h * 0.06f, w, 44), "CUSTOMIZE HUD", _title);
            var hint = new GUIStyle(_small);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontSize = 18;
            hint.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            GUI.Label(new Rect(0, h * 0.06f + 40f, w, 26),
                "DRAG TO MOVE  ·  PINCH TO RESIZE", hint);

            if (!InputManager.TouchMode)
                GUI.Label(new Rect(0, h * 0.06f + 66f, w, 24),
                    "touch layout preview is off - press F1", hint);

            var ring = new Color(1f, 0.8f, 0.25f, 0.85f);
            var selRing = new Color(0.35f, 1f, 0.65f, 1f);
            for (int i = 0; i < HudConfig.Count; i++)
            {
                Vector2 c = HudConfig.Pos(i);
                float r = HudConfig.Radius(i);
                bool sel = i == InputManager.HudEditSelected;
                DrawRing(c, r + (sel ? 7f : 4f), sel ? selRing : ring);

                // Same icon the live button uses, so the editor is unambiguous.
                var tex = Icons.Get(HudIcon(i));
                if (tex != null)
                {
                    var old = GUI.color;
                    GUI.color = sel ? selRing : new Color(1f, 1f, 1f, 0.55f);
                    float s = r * 1.05f;
                    GUI.DrawTexture(new Rect(c.x - s * 0.5f, c.y - s * 0.5f, s, s),
                        tex, ScaleMode.ScaleToFit, true);
                    GUI.color = old;
                }

                var st = new GUIStyle(_small);
                st.alignment = TextAnchor.MiddleCenter;
                st.fontSize = 14;
                st.normal.textColor = sel ? selRing : new Color(1f, 1f, 1f, 0.9f);
                GUI.Label(new Rect(c.x - 80, c.y + r + 2, 160, 22), HudConfig.Name(i), st);
            }

            DrawPanel(HudLayout.EditResetRect, 0.6f);
            GUI.Label(HudLayout.EditResetRect, "RESET", _btnBig);
            DrawPanel(HudLayout.EditDoneRect, 0.6f);
            GUI.Label(HudLayout.EditDoneRect, "DONE", _btnBig);

            // Size stepper: the same drags select which control it acts on,
            // and the label names it so there is no guessing.
            DrawPanel(HudLayout.EditMinusRect, 0.6f);
            GUI.Label(HudLayout.EditMinusRect, "-", _btnBig);
            DrawPanel(HudLayout.EditPlusRect, 0.6f);
            GUI.Label(HudLayout.EditPlusRect, "+", _btnBig);

            int sel2 = InputManager.HudEditSelected;
            string size = sel2 >= 0
                ? HudConfig.Name(sel2) + "  " +
                  Mathf.RoundToInt(HudConfig.Scale(sel2) * 100f) + "%"
                : "TAP A CONTROL";
            var sz = new GUIStyle(_small);
            sz.alignment = TextAnchor.MiddleLeft;
            sz.fontSize = 18;
            sz.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            GUI.Label(new Rect(144f, HudLayout.EditMinusRect.y, 260f, 48f), size, sz);
        }

        /// <summary>Icon shown for each editable control (shared by the live
        /// cluster and the layout editor).</summary>
        private static Icons.Kind HudIcon(int i)
        {
            switch ((HudCtrl)i)
            {
                case HudCtrl.Fire: return Icons.Kind.Fire;
                case HudCtrl.Jump: return Icons.Kind.Jump;
                case HudCtrl.Reload: return Icons.Kind.Reload;
                case HudCtrl.Switch: return Icons.Kind.Swap;
                case HudCtrl.Grenade: return Icons.Kind.Grenade;
                case HudCtrl.Medkit: return Icons.Kind.Medkit;
                case HudCtrl.Revive: return Icons.Kind.Revive;
                case HudCtrl.Enter: return Icons.Kind.Enter;
                case HudCtrl.Ability: return Icons.Kind.Ability;
                case HudCtrl.Aim: return Icons.Kind.Aim;
                case HudCtrl.Score: return Icons.Kind.Score;
                case HudCtrl.Pause: return Icons.Kind.Pause;
                default: return Icons.Kind.View;
            }
        }

        /// <summary>Hollow circle drawn as a dotted outline (uses the shared
        /// circle texture, so there is no line renderer or extra state).</summary>
        private void DrawRing(Vector2 c, float r, Color col)
        {
            const int seg = 36;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                DrawCircle(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r,
                    2.6f, col);
            }
        }

        /* ================= map maker ================= */

        /// <summary>Top-down grid editor over the live arena. Tapping a cell
        /// writes a piece into <see cref="MapLayout"/>, which the arena
        /// applies immediately, so what the player draws is what the match
        /// will contain. The grid is projected through the orthographic
        /// editor camera, so a cell is exactly a square on screen.</summary>
        private void DrawMapEditor(float w, float h)
        {
            if (_mapTitle == null)
            {
                _mapTitle = new GUIStyle(_label)
                {
                    fontSize = 26,
                    fontStyle = FontStyle.Bold,
                };
                _mapTitle.normal.textColor = new Color(1f, 0.93f, 0.55f);
                _mapInfo = new GUIStyle(_small)
                {
                    fontSize = 17,
                    alignment = TextAnchor.MiddleLeft,
                };
                _mapInfo.normal.textColor = new Color(1f, 1f, 1f, 0.8f);
                // Top-bar meta: one small line that never wraps into the
                // title or the grid, whatever rules tag is appended.
                _mapMeta = new GUIStyle(_mapInfo)
                {
                    fontSize = 15,
                    wordWrap = false,
                    clipping = TextClipping.Clip,
                };
            }

            EnsureMapFree();

            // Keyboard: Ctrl+Z undoes a stroke, Ctrl+Y (or Ctrl+Shift+Z)
            // redoes it. The buttons below do the same on a phone.
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            {
                if (Input.GetKeyDown(KeyCode.Z))
                {
                    if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                        MapRedo();
                    else MapUndoNow();
                }
                else if (Input.GetKeyDown(KeyCode.Y)) MapRedo();
            }

            // --- grid + pieces ------------------------------------------
            var cam = Camera.main;
            float sx, sy;
            Vector2 o;
            if (cam != null && cam.orthographic)
            {
                o = HudLayout.PxToGui(cam.WorldToScreenPoint(Vector3.zero));
                var ex = HudLayout.PxToGui(
                    cam.WorldToScreenPoint(new Vector3(1f, 0f, 0f)));
                var ez = HudLayout.PxToGui(
                    cam.WorldToScreenPoint(new Vector3(0f, 0f, 1f)));
                sx = ex.x - o.x;
                sy = o.y - ez.y;
            }
            else
            {
                // Camera switches on the frame after the editor opens.
                o = new Vector2(w * 0.5f, h * 0.5f);
                sx = sy = 0f;
            }

            if (sx > 0.001f && sy > 0.001f)
            {
                DrawMapGrid(o, sx, sy);
                DrawMapPieces(o, sx, sy);
            }

            // --- top bar (after the grid, so it is never overdrawn) ------
            _mapTopBar = new Rect(0f, 0f, w, 78f);
            DrawPanel(_mapTopBar, 0.82f);

            GUI.Label(new Rect(20f, 8f, 340f, 34f), "MAP MAKER", _mapTitle);
            string ruleTag = "";
            if (MapLayout.HasRules)
            {
                ruleTag = "   ·   ";
                string sep = "";
                if (MapLayout.Mode >= 0)
                {
                    ruleTag += _ruleModesShort[Mathf.Clamp(MapLayout.Mode, 0, 3)];
                    sep = " ";
                }
                if (MapLayout.Score > 0)
                {
                    ruleTag += sep + MapLayout.Score + " PTS";
                    sep = " ";
                }
                if (MapLayout.Minutes > 0)
                    ruleTag += sep + MapLayout.Minutes + " MIN";
            }
            GUI.Label(new Rect(20f, 40f, 510f, 28f),
                WorldBuilder.Name(_gm.MapSel) + "   ·   " + MapLayout.Count + "/" +
                MapLayout.MaxPieces + "   ·   " +
                (_mapTool >= MapLayout.Palette
                    ? "ERASER"
                    : MapLayout.CountType(_mapTool) + " " + MapLayout.Name(_mapTool)) +
                ruleTag,
                _mapMeta);

            // Nine actions, ordered right to left: DONE, SAVE, UNDO, REDO,
            // COPY, IMPORT, CLEAR, RULES, MAPS (the named library). The GUI
            // canvas is a fixed 1280-wide design space on every device, so
            // this row fits portrait phones too.
            float bw3 = Mathf.Clamp((w - 600f) / 9f, 58f, 88f);
            float bx = w - 14f;
            var done = new Rect(bx - bw3, 12f, bw3, 54f); bx = done.x - 6f;
            var save = new Rect(bx - bw3, 12f, bw3, 54f); bx = save.x - 6f;
            var undo = new Rect(bx - bw3, 12f, bw3, 54f); bx = undo.x - 6f;
            var redo = new Rect(bx - bw3, 12f, bw3, 54f); bx = redo.x - 6f;
            var copy = new Rect(bx - bw3, 12f, bw3, 54f); bx = copy.x - 6f;
            var paste = new Rect(bx - bw3, 12f, bw3, 54f); bx = paste.x - 6f;
            var clear = new Rect(bx - bw3, 12f, bw3, 54f); bx = clear.x - 6f;
            var rules = new Rect(bx - bw3, 12f, bw3, 54f); bx = rules.x - 6f;
            var maps = new Rect(bx - bw3, 12f, bw3, 54f);

            if (Button(save, "SAVE", _btnMap))
            {
                MapStore.Save((int)_gm.MapSel);
                Flash("LAYOUT SAVED");
                Sfx.Play("click");
            }
            if (Button(rules, "RULES", _btnMap))
            {
                _mapRulesOpen = !_mapRulesOpen;
                _mapLibOpen = false;
                Sfx.Play("click");
            }
            if (Button(maps, "MAPS", _btnMap))
            {
                _mapLibOpen = !_mapLibOpen;
                _mapRulesOpen = false;
                Sfx.Play("click");
            }
            if (Button(undo, "UNDO", _btnMap)) MapUndoNow();
            if (Button(redo, "REDO", _btnMap)) MapRedo();
            if (Button(copy, "COPY", _btnMap))
            {
                string code = MapLayout.Encode();
                if (code.Length == 0) Flash("NOTHING TO COPY");
                else
                {
                    GUIUtility.systemCopyBuffer = code;
                    Flash("CODE COPIED · " + code.Length + " CHARS");
                }
                Sfx.Play("click");
            }
            if (Button(paste, "PASTE", _btnMap)) MapImport();
            if (Button(clear, "CLEAR", _btnMap))
            {
                MapPushUndo();
                _gm.ClearLayout();
                _mapPaintX = int.MinValue;
                MapRefreshNow();
                Flash("LAYOUT CLEARED");
            }
            if (Button(done, "DONE", _btnMap))
            {
                _mapRulesOpen = false;
                _mapLibOpen = false;
                _gm.CloseMapEditor();
                return;
            }

            // --- bottom palette: two rows of eight ------------------------
            // Row 1 is the eight cover pieces; row 2 is the six v1.20 markers
            // (spawn pads, flags, car pads) plus ERASE and ROTATE. Two rows
            // keep every chip finger-sized on a phone instead of squeezing
            // sixteen labels into one line.
            const float botH = 164f;
            _mapBottomBar = new Rect(0f, h - botH, w, botH);
            DrawPanel(_mapBottomBar, 0.86f);

            float pad = 12f, gap = 8f;
            float bw2 = Mathf.Max(64f, (w - pad * 2f - gap * 7f) / 8f);
            float row1 = h - botH + 10f;
            float row2 = row1 + 54f;
            const float chipH = 46f;

            for (int i = 0; i < MapLayout.Palette; i++)
            {
                float ry = i < 8 ? row1 : row2;
                int col = i < 8 ? i : i - 8;
                var r = new Rect(pad + col * (bw2 + gap), ry, bw2, chipH);
                if (Button(r, MapLayout.Name(i), _btnMap)) _mapTool = i;
                // Colour chip in the top-right corner: at x+8 it sat on top of
                // the first letter of CONTAINER/DOORWAY.
                DrawRect(new Rect(r.xMax - 19f, r.y + 7f, 12f, 12f),
                    Rgb(MapLayout.ColorOf(i)));
                DrawRect(new Rect(r.x + 6f, r.yMax - 7f, r.width - 12f, 4f),
                    i == _mapTool ? Accent : new Color(1f, 1f, 1f, 0.18f));
            }

            var er = new Rect(pad + 6 * (bw2 + gap), row2, bw2, chipH);
            if (Button(er, "ERASE", _btnMap)) _mapTool = MapLayout.Palette;
            DrawRect(new Rect(er.x + 6f, er.yMax - 7f, er.width - 12f, 4f),
                _mapTool >= MapLayout.Palette ? Accent : new Color(1f, 1f, 1f, 0.18f));

            var rot = new Rect(pad + 7 * (bw2 + gap), row2, bw2, chipH);
            if (Button(rot, "ROT " + _mapRot * 90 + "°", _btnMap))
                _mapRot = (_mapRot + 1) & 3;

            GUI.Label(new Rect(pad, row2 + chipH + 5f, w - pad * 2f, 24f),
                _mapMsgUntil > Time.time
                    ? _mapMsg
                    : "TAP A CELL TO PLACE   ·   DRAG TO PAINT   ·   PINCH TO ZOOM   ·   TWO-FINGER DRAG TO PAN",
                _mapInfo);

            // Hover and tap are classified before the floating panels run, so
            // a tap that closes/loads a panel can never also paint the cell
            // underneath it; both rects are constant while a panel is open.
            var ptr = PointerGui();
            bool overUi = ptr.HasValue && MapOverUi(ptr.Value);

            // Rules sheet / map library float over the grid.
            if (_mapRulesOpen) DrawMapRules(w);
            if (_mapLibOpen) DrawMapLibrary(w);

            // Hover and tap go last: the bars' rects are known by now, so a
            // tap on SAVE/CLEAR can never also place a piece under the button.
            if (sx > 0.001f && sy > 0.001f &&
                !MapGesture(sx, sy, overUi))
                DrawMapPointer(o, sx, sy);

            // Saving and rebuilding the arena every painted cell would stutter
            // a drag on a phone, so the live apply is throttled; the 2D overlay
            // already shows each piece the moment it is written.
            bool down = PaintDown();
            if (!down) _mapStroke = false;   // the next press starts a new undo step
            if (_mapDirty && (!down || Time.unscaledTime >= _mapRefreshAt))
            {
                _mapDirty = false;
                _mapRefreshAt = Time.unscaledTime + 0.30f;
                WorldBuilder.RefreshLayout();
                Physics.SyncTransforms();
                MapStore.Save((int)_gm.MapSel);
            }
        }

        private bool MapOverUi(Vector2 p) =>
            _mapTopBar.Contains(p) || _mapBottomBar.Contains(p)
            || (_mapRulesOpen && _mapRulesRect.Contains(p))
            || (_mapLibOpen && _mapLibRect.Contains(p));

        private static readonly string[] _ruleModeNames =
            { "LOBBY DEFAULT", "BATTLE ROYALE", "TEAM DEATHMATCH", "DOMINATION", "GUN GAME" };
        private static readonly string[] _ruleModesShort = { "BR", "TDM", "DOM", "GUN" };

        /// <summary>Score-limit steps: DEFAULT → 10..100 by 5 → 125..500 by 25 → DEFAULT.</summary>
        private static int NextScoreLimit(int v, int dir)
        {
            if (dir > 0)
            {
                if (v <= 0) return 10;
                if (v < 100) return Mathf.Min(100, v + 5);
                if (v < MapLayout.MaxScore) return Mathf.Min(MapLayout.MaxScore, ((v / 25) + 1) * 25);
                return 0;
            }
            if (v <= 0) return MapLayout.MaxScore;
            if (v <= 10) return 0;
            if (v <= 100) return v - 5;
            int n = ((v - 1) / 25) * 25;
            return n < 100 ? 100 : n;
        }

        private static int NextMinutes(int v, int dir)
        {
            if (dir > 0) return v >= MapLayout.MaxMinutes ? 0 : Mathf.Min(MapLayout.MaxMinutes, Mathf.Max(0, v) + 1);
            return v <= 0 ? MapLayout.MaxMinutes : v - 1;
        }

        /// <summary>Per-map rules sheet (v1.20 phase 3): forced mode plus the
        /// score and clock overrides that travel inside the layout code.
        /// Changes save the arena immediately because the host reads them
        /// when a match starts.</summary>
        private void DrawMapRules(float w)
        {
            float pw = 620f, ph = 356f;
            var r = new Rect((w - pw) * 0.5f, 88f, pw, ph);
            _mapRulesRect = r;
            DrawPanel(r, 0.96f);
            GUI.Label(new Rect(r.x + 20f, r.y + 8f, pw - 130f, 36f), "MAP RULES", _mapTitle);
            if (Button(new Rect(r.xMax - 104f, r.y + 10f, 88f, 38f), "CLOSE", _btnMap))
            {
                _mapRulesOpen = false;
                Sfx.Play("click");
            }

            var lab = new GUIStyle(_mapInfo) { fontSize = 19, fontStyle = FontStyle.Bold };
            lab.normal.textColor = Color.white;
            var val = new GUIStyle(_mapInfo)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 19,
                fontStyle = FontStyle.Bold,
            };
            val.normal.textColor = new Color(1f, 0.85f, 0.45f);

            bool changed = false;
            float y = r.y + 58f;

            // MODE
            GUI.Label(new Rect(r.x + 24f, y, 230f, 44f), "MODE", lab);
            var mMinus = new Rect(r.x + 266f, y, 54f, 44f);
            var mVal = new Rect(mMinus.xMax + 4f, y, 194f, 44f);
            var mPlus = new Rect(mVal.xMax + 4f, y, 54f, 44f);
            if (Button(mMinus, "<", _btnMap))
            {
                MapLayout.Mode = MapLayout.Mode <= -1 ? 3 : MapLayout.Mode - 1;
                changed = true;
            }
            GUI.Label(mVal, _ruleModeNames[Mathf.Clamp(MapLayout.Mode + 1, 0, 4)], val);
            if (Button(mPlus, ">", _btnMap))
            {
                MapLayout.Mode = MapLayout.Mode >= 3 ? -1 : MapLayout.Mode + 1;
                changed = true;
            }
            y += 50f;

            // SCORE LIMIT
            GUI.Label(new Rect(r.x + 24f, y, 230f, 44f), "SCORE LIMIT", lab);
            var sMinus = new Rect(mMinus.x, y, 54f, 44f);
            var sVal = new Rect(mVal.x, y, 194f, 44f);
            var sPlus = new Rect(mPlus.x, y, 54f, 44f);
            if (Button(sMinus, "<", _btnMap))
            {
                MapLayout.Score = NextScoreLimit(MapLayout.Score, -1);
                changed = true;
            }
            GUI.Label(sVal, MapLayout.Score > 0 ? MapLayout.Score.ToString() : "DEFAULT", val);
            if (Button(sPlus, ">", _btnMap))
            {
                MapLayout.Score = NextScoreLimit(MapLayout.Score, 1);
                changed = true;
            }
            y += 50f;

            // TIME LIMIT
            GUI.Label(new Rect(r.x + 24f, y, 230f, 44f), "TIME LIMIT", lab);
            var tMinus = new Rect(mMinus.x, y, 54f, 44f);
            var tVal = new Rect(mVal.x, y, 194f, 44f);
            var tPlus = new Rect(mPlus.x, y, 54f, 44f);
            if (Button(tMinus, "<", _btnMap))
            {
                MapLayout.Minutes = NextMinutes(MapLayout.Minutes, -1);
                changed = true;
            }
            GUI.Label(tVal, MapLayout.Minutes > 0 ? MapLayout.Minutes + " MIN" : "DEFAULT", val);
            if (Button(tPlus, ">", _btnMap))
            {
                MapLayout.Minutes = NextMinutes(MapLayout.Minutes, 1);
                changed = true;
            }
            y += 54f;

            if (changed)
            {
                MapStore.Save((int)_gm.MapSel);
                Sfx.Play("click");
            }

            var note = new GUIStyle(_mapInfo) { wordWrap = true, fontSize = 16 };
            GUI.Label(new Rect(r.x + 24f, y, pw - 48f, 46f),
                "SCORE / TIME DEFAULT = MODE RULES. RULES AND MARKERS TRAVEL WITH THE MAP CODE AND DRIVE THE MATCH.",
                note);
            y += 50f;

            if (Button(new Rect(r.x + 24f, y, 186f, 42f), "RESET RULES", _btnMap))
            {
                MapLayout.Mode = -1;
                MapLayout.Score = 0;
                MapLayout.Minutes = 0;
                MapStore.Save((int)_gm.MapSel);
                Flash("RULES RESET TO MODE DEFAULTS");
            }
        }

        /// <summary>Named map library (v1.20 phase 3): save the current arena
        /// under a name, load a saved build onto this arena, or delete it.
        /// Stored in MapStore as the same share codes COPY/IMPORT use.</summary>
        private void DrawMapLibrary(float w)
        {
            float pw = 660f, ph = 404f;
            var r = new Rect((w - pw) * 0.5f, 88f, pw, ph);
            _mapLibRect = r;
            DrawPanel(r, 0.96f);
            GUI.Label(new Rect(r.x + 20f, r.y + 8f, pw - 140f, 36f), "MAP LIBRARY", _mapTitle);
            if (Button(new Rect(r.xMax - 104f, r.y + 10f, 88f, 38f), "CLOSE", _btnMap))
            {
                _mapLibOpen = false;
                Sfx.Play("click");
            }

            var nameStyle = new GUIStyle(GUI.skin.textField) { fontSize = 19 };
            _mapLibName = GUI.TextField(new Rect(r.x + 20f, r.y + 56f, pw - 172f, 44f),
                _mapLibName ?? "", 16, nameStyle);
            if (Button(new Rect(r.xMax - 142f, r.y + 56f, 122f, 44f), "SAVE AS", _btnMap))
            {
                string code = MapLayout.Encode();
                string clean = MapStore.CleanName(_mapLibName);
                if (clean.Length == 0) Flash("TYPE A MAP NAME FIRST");
                else if (code.Length == 0) Flash("NOTHING TO SAVE");
                else if (MapStore.LibrarySave(clean, code))
                {
                    _mapLibName = "";
                    Flash("SAVED TO LIBRARY · " + clean);
                    Sfx.Play("click");
                }
                else Flash("LIBRARY FULL · " + MapStore.MaxLibrary + " MAPS");
            }

            var rowLab = new GUIStyle(_mapInfo)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
            };
            rowLab.normal.textColor = Color.white;
            var pageLab = new GUIStyle(_mapInfo)
            {
                fontSize = 18,
                alignment = TextAnchor.MiddleCenter,
            };

            const int perPage = 4;
            int total = MapStore.LibraryCount;
            int pages = Mathf.Max(1, (total + perPage - 1) / perPage);
            _mapLibPage = Mathf.Clamp(_mapLibPage, 0, pages - 1);
            float y = r.y + 112f;
            if (total == 0)
            {
                var emptyNote = new GUIStyle(_mapInfo) { wordWrap = true };
                GUI.Label(new Rect(r.x + 20f, y + 16f, pw - 40f, 60f),
                    "NO SAVED MAPS YET — TYPE A NAME AND TAP SAVE AS TO KEEP THIS ARENA.",
                    emptyNote);
            }
            else
            {
                for (int k = 0; k < perPage; k++)
                {
                    int i = _mapLibPage * perPage + k;
                    if (i >= total) break;
                    var rowR = new Rect(r.x + 16f, y, pw - 32f, 48f);
                    DrawRect(rowR, k % 2 == 0 ? new Color(1f, 1f, 1f, 0.05f)
                                              : new Color(1f, 1f, 1f, 0.02f));
                    GUI.Label(new Rect(rowR.x + 10f, rowR.y, rowR.width - 224f, 48f),
                        MapStore.LibraryName(i), rowLab);
                    if (Button(new Rect(rowR.xMax - 204f, rowR.y + 4f, 104f, 40f), "LOAD", _btnMap))
                    {
                        string old = MapLayout.Encode();
                        MapLayout.Decode(MapStore.LibraryCode(i));
                        _mapUndo.Add(old);
                        if (_mapUndo.Count > 16) _mapUndo.RemoveAt(0);
                        _mapRedo.Clear();
                        MapRefreshNow();
                        _mapLibOpen = false;
                        Flash("LOADED " + MapStore.LibraryName(i));
                        Sfx.Play("click");
                        break;
                    }
                    if (Button(new Rect(rowR.xMax - 92f, rowR.y + 4f, 84f, 40f), "DEL", _btnMap))
                    {
                        string n = MapStore.LibraryName(i);
                        if (MapStore.LibraryDelete(i)) Flash("REMOVED " + n);
                        Sfx.Play("click");
                        break;
                    }
                    y += 52f;
                }
            }

            if (pages > 1)
            {
                if (Button(new Rect(r.x + 20f, r.yMax - 54f, 78f, 42f), "<", _btnMap))
                    _mapLibPage = (_mapLibPage + pages - 1) % pages;
                GUI.Label(new Rect(r.x + 104f, r.yMax - 54f, pw - 208f, 42f),
                    (_mapLibPage + 1) + " / " + pages, pageLab);
                if (Button(new Rect(r.xMax - 98f, r.yMax - 54f, 78f, 42f), ">", _btnMap))
                    _mapLibPage = (_mapLibPage + 1) % pages;
            }
        }

        private void DrawMapGrid(Vector2 o, float sx, float sy)
        {
            const float R = MapLayout.Radius;
            var line = new Color(1f, 1f, 1f, 0.16f);
            float span = (2f * R + 1f) * MapLayout.Cell;

            for (int i = -MapLayout.Radius; i <= MapLayout.Radius + 1; i++)
            {
                float gx = o.x + (i - 0.5f) * MapLayout.Cell * sx;
                DrawRect(new Rect(gx, o.y - (R + 0.5f) * MapLayout.Cell * sy,
                    1f, span * sy), line);

                float gy = o.y - (i - 0.5f) * MapLayout.Cell * sy;
                DrawRect(new Rect(o.x - (R + 0.5f) * MapLayout.Cell * sx,
                    gy, span * sx, 1f), line);
            }

            // Ring border: amber so the editable area is unmistakable.
            float x0 = o.x - (R + 0.5f) * MapLayout.Cell * sx;
            float y0 = o.y - (R + 0.5f) * MapLayout.Cell * sy;
            float wid = span * sx, hei = span * sy;
            var edge = new Color(Accent.r, Accent.g, Accent.b, 0.55f);
            DrawRect(new Rect(x0, y0, wid, 2f), edge);
            DrawRect(new Rect(x0, y0 + hei - 2f, wid, 2f), edge);
            DrawRect(new Rect(x0, y0, 2f, hei), edge);
            DrawRect(new Rect(x0 + wid - 2f, y0, 2f, hei), edge);
        }

        private void DrawMapPieces(Vector2 o, float sx, float sy)
        {
            for (int i = 0; i < MapLayout.List.Count; i++)
            {
                var p = MapLayout.List[i];
                MapLayout.Extent(p.Type, p.Rot, out float pw, out float pd, out _);
                float wx = MapLayout.WorldX(p.X);
                float wz = MapLayout.WorldZ(p.Z);
                var r = new Rect(
                    o.x + (wx - pw * 0.5f) * sx,
                    o.y - (wz + pd * 0.5f) * sy,
                    Mathf.Max(2f, pw * sx), Mathf.Max(2f, pd * sy));
                var c = Rgb(MapLayout.ColorOf(p.Type));
                if (p.Type == 6)
                {
                    // Doorway: draw the two posts, not the gap, so the
                    // editor and the minimap show where you can walk.
                    bool along = (p.Rot & 1) == 0;
                    float post = 0.45f;
                    float off = (pw - post) * 0.5f;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float px = wx + (along ? s * off : 0f);
                        float pz = wz + (along ? 0f : s * off);
                        var pr = new Rect(
                            o.x + (px - (along ? post : pd) * 0.5f) * sx,
                            o.y - (pz + (along ? pd : post) * 0.5f) * sy,
                            Mathf.Max(2f, (along ? post : pd) * sx),
                            Mathf.Max(2f, (along ? pd : post) * sy));
                        DrawRect(new Rect(pr.x - 1f, pr.y - 1f, pr.width + 2f, pr.height + 2f),
                            new Color(0f, 0f, 0f, 0.45f));
                        DrawRect(pr, new Color(c.r, c.g, c.b, 0.9f));
                    }
                    continue;
                }
                // Dark outline first so a grey pillar still reads on a grey
                // road, then the fill.
                DrawRect(new Rect(r.x - 1f, r.y - 1f, r.width + 2f, r.height + 2f),
                    new Color(0f, 0f, 0f, 0.45f));
                DrawRect(r, new Color(c.r, c.g, c.b, 0.9f));
            }
        }

        private void DrawMapPointer(Vector2 o, float sx, float sy)
        {
            Vector2? ptr = PointerGui();
            bool down = PaintDown();

            if (!ptr.HasValue)
            {
                _mapPaintX = int.MinValue;
                return;
            }
            var p = ptr.Value;
            if (MapOverUi(p))
            {
                _mapPaintX = int.MinValue;
                return;
            }

            int cx, cz;
            if (!CellAt(p, o, sx, sy, out cx, out cz))
            {
                _mapPaintX = int.MinValue;
                return;
            }

            var r = CellRect(cx, cz, o, sx, sy);
            bool blocked = !_mapFree[cx + MapLayout.Radius, cz + MapLayout.Radius];

            DrawRect(r, blocked
                ? new Color(0.95f, 0.25f, 0.20f, 0.26f)
                : new Color(1f, 0.86f, 0.32f, 0.28f));
            DrawRect(new Rect(r.x, r.y, r.width, 2f), Accent);
            DrawRect(new Rect(r.x, r.yMax - 2f, r.width, 2f), Accent);
            DrawRect(new Rect(r.x, r.y, 2f, r.height), Accent);
            DrawRect(new Rect(r.xMax - 2f, r.y, 2f, r.height), Accent);

            if (!down)
            {
                _mapPaintX = int.MinValue;
                _mapPaintZ = int.MinValue;
                return;
            }
            if (cx == _mapPaintX && cz == _mapPaintZ) return;

            _mapPaintX = cx;
            _mapPaintZ = cz;
            ApplyCell(cx, cz, blocked);
        }

        private bool MapGesture(float sx, float sy, bool overUi)
        {
            // Two fingers pan; their distance apart also pinches. One finger
            // is painting, which is why pan needs the second touch at all.
            if (Input.touchCount >= 2)
            {
                var t0 = Input.GetTouch(0);
                var t1 = Input.GetTouch(1);
                Vector2 a = HudLayout.PxToGui(t0.position);
                Vector2 b = HudLayout.PxToGui(t1.position);
                Vector2 mid = (a + b) * 0.5f;
                float dist = Vector2.Distance(a, b);

                if (_mapPinchDist > 0.01f && dist > 0.01f)
                {
                    _gm.MapZoom = Mathf.Clamp(_gm.MapZoom * (dist / _mapPinchDist),
                        1f, 4f);
                    Vector2 d = mid - _mapPinchMid;
                    _gm.MapPanX -= d.x / Mathf.Max(0.001f, sx);
                    _gm.MapPanZ -= d.y / Mathf.Max(0.001f, sy);
                }
                _mapPinchDist = dist;
                _mapPinchMid = mid;
                _mapPaintX = int.MinValue;
                _mapStroke = false;      // a pan must not merge into a paint stroke
                return true;
            }

            _mapPinchDist = 0f;
            _mapPinchMid = Vector2.zero;

            // Desktop: wheel zooms, right/middle drag pans - the same view
            // the phone gets from pinch + two-finger drag, so a Windows build
            // can be laid out by mouse.
            if (!overUi)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f)
                    _gm.MapZoom = Mathf.Clamp(
                        _gm.MapZoom * (1f + wheel * 0.15f), 1f, 4f);
            }

            if (Input.GetMouseButton(1) || Input.GetMouseButton(2))
            {
                Vector2 p = HudLayout.PxToGui(Input.mousePosition);
                if (_mapPanning)
                {
                    Vector2 d = p - _mapPanLast;
                    _gm.MapPanX -= d.x / Mathf.Max(0.001f, sx);
                    _gm.MapPanZ -= d.y / Mathf.Max(0.001f, sy);
                }
                _mapPanLast = p;
                _mapPanning = true;
                _mapPaintX = int.MinValue;
                return true;
            }

            _mapPanning = false;
            return false;
        }

        private void ApplyCell(int cx, int cz, bool blocked)
        {
            // Work out whether this cell would actually change anything
            // *before* pushing an undo snapshot: tapping a blocked cell or a
            // cell that is already blank must not create an empty undo step.
            if (_mapTool >= MapLayout.Palette)
            {
                if (!MapLayout.HasPiece(cx, cz)) return;
            }
            else
            {
                if (blocked)
                {
                    Flash("THAT CELL IS ALREADY BUILT ON");
                    return;
                }
                if (MapLayout.IsFull && !MapLayout.HasPiece(cx, cz))
                {
                    Flash("LAYOUT FULL · " + MapLayout.MaxPieces + " PIECES");
                    return;
                }
            }

            // A stroke is one undo step, not one cell: pushing per cell would
            // make a 20-cell drag take 20 taps of UNDO to reverse.
            if (!_mapStroke)
            {
                MapPushUndo();
                _mapStroke = true;
            }

            if (_mapTool >= MapLayout.Palette) MapLayout.Erase(cx, cz);
            else MapLayout.Add(_mapTool, cx, cz, _mapRot);

            _mapDirty = true;
            Sfx.Play("click", 0.5f);
        }

        /// <summary>Snapshot the layout before a stroke. Depth is small on
        /// purpose: a layout is a couple of kilobytes of text and a phone
        /// should not hold a hundred copies.</summary>
        private void MapPushUndo()
        {
            _mapUndo.Add(MapLayout.Encode());
            if (_mapUndo.Count > 16) _mapUndo.RemoveAt(0);
            _mapRedo.Clear();
        }

        private void MapUndoNow()
        {
            if (_mapUndo.Count == 0)
            {
                Flash("NOTHING TO UNDO");
                return;
            }
            _mapRedo.Add(MapLayout.Encode());
            string s = _mapUndo[_mapUndo.Count - 1];
            _mapUndo.RemoveAt(_mapUndo.Count - 1);
            MapLayout.Decode(s);
            MapRefreshNow();
            Flash("UNDONE");
        }

        private void MapRedo()
        {
            if (_mapRedo.Count == 0)
            {
                Flash("NOTHING TO REDO");
                return;
            }
            _mapUndo.Add(MapLayout.Encode());
            string s = _mapRedo[_mapRedo.Count - 1];
            _mapRedo.RemoveAt(_mapRedo.Count - 1);
            MapLayout.Decode(s);
            MapRefreshNow();
            Flash("REDONE");
        }

        /// <summary>Import a layout from the clipboard, so a built map can be
        /// shared over any chat app - no server, no account, no file. The code
        /// is the same "v2;..." (or older "v1;...") string the host ships in
        /// Welcome.</summary>
        private void MapImport()
        {
            string code = (GUIUtility.systemCopyBuffer ?? "").Trim();
            if (!code.StartsWith("v1") && !code.StartsWith("v2"))
            {
                Flash("CLIPBOARD HAS NO LAYOUT CODE");
                return;
            }

            string old = MapLayout.Encode();
            MapLayout.Decode(code);
            if (MapLayout.Count == 0 && !MapLayout.HasRules)
            {
                MapLayout.Decode(old);              // nothing usable: keep what was there
                Flash("CODE NOT RECOGNISED");
                return;
            }

            _mapUndo.Add(old);
            if (_mapUndo.Count > 16) _mapUndo.RemoveAt(0);
            _mapRedo.Clear();
            MapRefreshNow();
            Flash("IMPORTED " + MapLayout.Count + " PIECES" +
                (MapLayout.Minutes > 0 ? " · " + MapLayout.Minutes + " MIN" : ""));
        }

        /// <summary>Rebuild the live arena and persist, immediately. Used by
        /// undo/redo/import, which must not wait for the drag throttle.</summary>
        private void MapRefreshNow()
        {
            _mapDirty = false;
            _mapPaintX = int.MinValue;
            _mapPaintZ = int.MinValue;
            WorldBuilder.RefreshLayout();
            Physics.SyncTransforms();
            MapStore.Save((int)_gm.MapSel);
        }

        /// <summary>Cells the arena already occupies, computed once per map.
        /// They are refused rather than overwritten so hand-placed cover can
        /// never end up buried inside a building.</summary>
        private void EnsureMapFree()
        {
            int id = (int)_gm.MapSel;
            if (_mapFree != null && _mapFreeFor == id) return;

            int n = MapLayout.Radius * 2 + 1;
            _mapFree = new bool[n, n];
            for (int z = -MapLayout.Radius; z <= MapLayout.Radius; z++)
            for (int x = -MapLayout.Radius; x <= MapLayout.Radius; x++)
                _mapFree[x + MapLayout.Radius, z + MapLayout.Radius] =
                    !WorldBuilder.CellBlocked(x, z);
            _mapFreeFor = id;
        }

        private void Flash(string text)
        {
            _mapMsg = text;
            _mapMsgUntil = Time.time + 1.8f;
        }

        private bool PaintDown()
        {
            if (Input.touchCount > 0)
            {
                var t = Input.GetTouch(0);
                return t.phase == TouchPhase.Began
                    || t.phase == TouchPhase.Moved
                    || t.phase == TouchPhase.Stationary;
            }
            return Input.GetMouseButton(0);
        }

        private static Vector2? PointerGui()
        {
            if (Input.touchCount > 0) return HudLayout.PxToGui(Input.GetTouch(0).position);
            if (Input.mousePresent) return HudLayout.PxToGui(Input.mousePosition);
            return null;
        }

        private static bool CellAt(Vector2 p, Vector2 o, float sx, float sy,
            out int cx, out int cz)
        {
            cx = cz = 0;
            if (sx <= 0.001f || sy <= 0.001f) return false;

            float wx = (p.x - o.x) / sx;
            float wz = -(p.y - o.y) / sy;
            int x = Mathf.RoundToInt(wx / MapLayout.Cell);
            int z = Mathf.RoundToInt(wz / MapLayout.Cell);
            if (x < -MapLayout.Radius || x > MapLayout.Radius) return false;
            if (z < -MapLayout.Radius || z > MapLayout.Radius) return false;

            cx = x;
            cz = z;
            return true;
        }

        private static Rect CellRect(int cx, int cz, Vector2 o, float sx, float sy)
        {
            float cell = MapLayout.Cell;
            return new Rect(
                o.x + (cx - 0.5f) * cell * sx,
                o.y - (cz + 0.5f) * cell * sy,
                cell * sx, cell * sy);
        }

        private static Color Rgb(int rgb) => new Color(
            ((rgb >> 16) & 0xFF) / 255f,
            ((rgb >> 8) & 0xFF) / 255f,
            (rgb & 0xFF) / 255f);

        /* ================= settings ================= */

        private void DrawSettings(float w, float h)
        {
            Dim(0.74f);
            GUI.Label(new Rect(0, h * 0.06f, w, 52), "SETTINGS", _title);

            float x = w * 0.5f - 270f, y = h * 0.16f;
            const float rowW = 540f, gap = 6f;
            const int rows = 9;
            // Fit all nine rows (plus BACK) on a 16:9 phone canvas too.
            float rowH = Mathf.Clamp((h * 0.72f - gap * (rows - 1)) / rows, 34f, 46f);

            StepRow(new Rect(x, y, rowW, rowH), "TOUCH SENSITIVITY",
                ref Settings.SensTouch, 0.05f, 0.35f, 0.02f, "0.00");
            y += rowH + gap;
            CycleRow(new Rect(x, y, rowW, rowH), "GYROSCOPE",
                ref Settings.GyroMode, _gyroLabels);
            y += rowH + gap;
            StepRow(new Rect(x, y, rowW, rowH), "GYRO SENSITIVITY",
                ref Settings.GyroSens, 0.2f, 3.0f, 0.1f, "0.0");
            y += rowH + gap;
            ToggleRow(new Rect(x, y, rowW, rowH), "GYRO INVERT", ref Settings.GyroInvert);
            y += rowH + gap;
            StepRow(new Rect(x, y, rowW, rowH), "MOUSE SENSITIVITY",
                ref Settings.SensMouse, 0.05f, 0.60f, 0.05f, "0.00");
            y += rowH + gap;
            StepRow(new Rect(x, y, rowW, rowH), "SOUND VOLUME",
                ref Settings.Volume, 0f, 1f, 0.1f, "0%");
            y += rowH + gap;
            ToggleRow(new Rect(x, y, rowW, rowH), "SHADOWS", ref Settings.Shadows);
            y += rowH + gap;
            CycleRow(new Rect(x, y, rowW, rowH), "FRAME RATE",
                ref Settings.FpsCap, _fpsLabels);
            y += rowH + gap;
            CycleRow(new Rect(x, y, rowW, rowH), "ANTI-ALIASING", ref Settings.Msaa);
            y += rowH + gap + 10f;

            if (Button(new Rect(w * 0.5f - 130, y, 260, 52), "BACK", _btnBig))
            {
                Settings.Save();
                _settingsOpen = false;
            }
        }

        private static readonly string[] _gyroLabels = { "OFF", "ALWAYS", "ADS ONLY" };
        private static readonly string[] _fpsLabels = { "AUTO", "60", "90", "120" };

        /// <summary>Label + value + [−][+] stepper row; changes save and
        /// apply immediately (same code path for touch and mouse).</summary>
        private void StepRow(Rect r, string label, ref float val,
            float min, float max, float step, string fmt)
        {
            DrawPanel(r, 0.5f);
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 320, r.height), label, _label);
            var vs = new GUIStyle(_center);
            vs.fontSize = 22;
            vs.alignment = TextAnchor.MiddleRight;
            GUI.Label(new Rect(r.x + r.width - 300, r.y, 120, r.height),
                val.ToString(fmt), vs);
            if (Button(new Rect(r.xMax - 172, r.y + 6, 54, r.height - 12), "-", _btn))
            { val = Mathf.Max(min, val - step); Settings.Save(); }
            if (Button(new Rect(r.xMax - 60, r.y + 6, 54, r.height - 12), "+", _btn))
            { val = Mathf.Min(max, val + step); Settings.Save(); }
        }

        private void ToggleRow(Rect r, string label, ref bool on)
        {
            DrawPanel(r, 0.5f);
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 220, r.height), label, _label);
            if (Button(new Rect(r.xMax - 172, r.y + 6, 116, r.height - 12),
                on ? "ON" : "OFF", _btn))
            { on = !on; Settings.Save(); }
        }

        private void CycleRow(Rect r, string label, ref int val)
        {
            DrawPanel(r, 0.5f);
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 260, r.height), label, _label);
            string cur = val == 0 ? "OFF" : val + "x";
            if (Button(new Rect(r.xMax - 172, r.y + 6, 116, r.height - 12), cur, _btn))
            {
                val = val == 0 ? 2 : val == 2 ? 4 : 0;
                Settings.Save();
            }
        }

        /// <summary>Cycle row with explicit display labels (gyroscope modes).</summary>
        private void CycleRow(Rect r, string label, ref int val, string[] labels)
        {
            DrawPanel(r, 0.5f);
            GUI.Label(new Rect(r.x + 16, r.y, r.width - 280, r.height), label, _label);
            int i = Mathf.Clamp(val, 0, labels.Length - 1);
            if (Button(new Rect(r.xMax - 192, r.y + 6, 136, r.height - 12), labels[i], _btn))
            {
                val = (i + 1) % labels.Length;
                Settings.Save();
            }
        }

        /* ================= locker (cosmetics) ================= */

        /// <summary>Outfit / gun finish / vehicle paint picker. Every swatch
        /// is drawn from the same palettes the world uses, so what the player
        /// picks here is exactly what the models wear.</summary>
        private void DrawLocker(float w, float h)
        {
            Dim(0.88f);
            GUI.Label(new Rect(0, h * 0.045f, w, 56), "LOCKER", _title);
            var hint = new GUIStyle(_small);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontSize = 16;
            hint.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(new Rect(0, h * 0.045f + 64f, w, 24),
                "TAKES EFFECT NEXT MATCH  ·  SAVED AUTOMATICALLY", hint);

            float x = w * 0.5f - 330f;
            float y = 136f;

            LockerRow(x, y, "CHARACTER OUTFIT", Skins.OutfitNames,
                ref Settings.SkinOutfit, i =>
                {
                    Skins.Outfit(Team.Alpha, i, out var torso, out var helmet,
                        out var vest, out _, out _);
                    return new[] { torso, helmet, vest };
                });
            y += 122f;

            LockerRow(x, y, "WEAPON FINISH", Skins.WeaponNames,
                ref Settings.SkinWeapon, i =>
                {
                    Skins.Weapon(i, out var body, out var metal, out var wood);
                    return new[] { body, metal, wood };
                });
            y += 122f;

            LockerRow(x, y, "VEHICLE PAINT", Skins.VehicleNames,
                ref Settings.SkinVehicle, i =>
                {
                    Skins.Vehicle(i, out var body, out var trim);
                    return new[] { body, trim, body * 1.25f };
                });
            y += 118f;

            // Live operator preview: a private camera renders the real
            // PlayerVisual (selected outfit + gun finish) into a texture
            // beside the swatches, turning slowly so every side reads.
            var pr = new Rect(w - 318f, 136f, 292f, 430f);
            DrawPanel(pr, 0.55f);
            var cap = new GUIStyle(_small);
            cap.fontSize = 13;
            cap.alignment = TextAnchor.MiddleCenter;
            cap.normal.textColor = new Color(1f, 1f, 1f, 0.65f);
            GUI.Label(new Rect(pr.x, pr.yMax + 6f, pr.width, 20f),
                "OPERATOR  ·  " + Skins.OutfitNames[
                    Mathf.Clamp(Settings.SkinOutfit, 0, Skins.OutfitNames.Length - 1)], cap);
            if (Event.current.type == EventType.Repaint)
            {
                UpdateOpPreview();
                if (_opRt != null)
                    GUI.DrawTexture(new Rect(pr.x + 4f, pr.y + 4f,
                        pr.width - 8f, pr.height - 8f), _opRt);
            }

            if (Button(new Rect(w * 0.5f - 130, y, 260, 52), "BACK", _btnBig))
            {
                Settings.Save();
                _lockerOpen = false;
                Sfx.Play("click", 0.6f);
            }
        }

        /* ---- Locker operator turntable (v1.21) ---- */

        private const int OpPreviewLayer = 30;
        private const int OpPreviewMask = 1 << OpPreviewLayer;
        private RenderTexture _opRt;
        private Camera _opCam;
        private Transform _opRoot;
        private PlayerVisual _opVisual;
        private GameObject _opKey, _opRim;
        private int _opShownOutfit = -1, _opShownWeapon = -1;
        private float _opYaw = 18f;

        private void DisposeOpPreview()
        {
            if (_opRoot != null) Destroy(_opRoot.gameObject);
            if (_opCam != null) Destroy(_opCam.gameObject);
            if (_opKey != null) Destroy(_opKey);
            if (_opRim != null) Destroy(_opRim);
            if (_opRt != null) { _opRt.Release(); Destroy(_opRt); }
            _opRoot = null; _opCam = null; _opKey = null; _opRim = null; _opRt = null;
            _opVisual = null; _opShownOutfit = -1; _opShownWeapon = -1;
        }

        private void EnsureOpPreview()
        {
            if (_opRt != null) return;
            const float ox = 0f, oy = -400f, oz = 0f;
            _opRt = new RenderTexture(284, 422, 24, RenderTextureFormat.ARGB32)
            {
                name = "OpPreviewRT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear,
            };
            var camGo = new GameObject("OpPreviewCam");
            _opCam = camGo.AddComponent<Camera>();
            _opCam.enabled = false;               // rendered by hand per Repaint
            _opCam.targetTexture = _opRt;
            _opCam.clearFlags = CameraClearFlags.SolidColor;
            _opCam.backgroundColor = new Color(0.07f, 0.085f, 0.105f, 1f);
            _opCam.cullingMask = OpPreviewMask;
            _opCam.fieldOfView = 28f;
            _opCam.nearClipPlane = 0.1f;
            _opCam.farClipPlane = 15f;
            _opCam.allowHDR = false;
            // 6 m back: the portrait RT's horizontal FOV is narrow, and
            // the rifle needs ~1 m each side to never clip while turning.
            camGo.transform.position = new Vector3(ox, oy + 1.00f, oz + 6.0f);
            camGo.transform.LookAt(new Vector3(ox, oy + 0.92f, oz));

            var rootGo = new GameObject("OpPreviewRoot");
            rootGo.transform.position = new Vector3(ox, oy, oz);
            _opRoot = rootGo.transform;

            _opKey = MakePreviewLight("OpKeyLight", new Vector3(42f, 158f, 0f), 1.05f,
                new Color(1f, 0.97f, 0.92f));
            _opRim = MakePreviewLight("OpRimLight", new Vector3(18f, -38f, 0f), 0.45f,
                new Color(0.62f, 0.75f, 1f));
        }

        private static GameObject MakePreviewLight(string name, Vector3 euler,
            float intensity, Color c)
        {
            var go = new GameObject(name);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = c;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = OpPreviewMask;
            go.transform.rotation = Quaternion.Euler(euler);
            return go;
        }

        private static void SetPreviewLayer(GameObject go)
        {
            go.layer = OpPreviewLayer;
            foreach (Transform c in go.transform) SetPreviewLayer(c.gameObject);
        }

        private void UpdateOpPreview()
        {
            EnsureOpPreview();
            // Rebuild only when the palette actually changed: the operator is
            // the real PlayerVisual, so the preview cannot drift from play.
            if (_opVisual == null || Settings.SkinOutfit != _opShownOutfit
                || Settings.SkinWeapon != _opShownWeapon)
            {
                if (_opVisual != null) Destroy(_opVisual.gameObject);
                var go = PlayerVisual.Create(0, "preview", Team.Alpha, isLocal: true,
                    root: _opRoot, outfit: Settings.SkinOutfit);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                SetPreviewLayer(go.gameObject);
                _opVisual = go.GetComponent<PlayerVisual>();
                _opShownOutfit = Settings.SkinOutfit;
                _opShownWeapon = Settings.SkinWeapon;
            }
            _opYaw = Mathf.Repeat(_opYaw + Time.unscaledDeltaTime * 26f, 360f);
            _opRoot.localRotation = Quaternion.Euler(0f, _opYaw, 0f);
            if (_opCam != null) _opCam.Render();
        }

        private void LockerRow(float x, float y, string title, string[] names,
            ref int sel, System.Func<int, Color[]> swatch)
        {
            var titleStyle = new GUIStyle(_label);
            titleStyle.wordWrap = false;
            GUI.Label(new Rect(x, y, 660, 34), title, titleStyle);

            const float sw = 100f, gap = 8f, top = 40f, sh = 64f;
            for (int i = 0; i < names.Length && i < 6; i++)
            {
                var r = new Rect(x + i * (sw + gap), y + top, sw, sh);
                bool chosen = i == sel;
                DrawPanel(r, chosen ? 0.95f : 0.55f);

                var cols = swatch(i);
                float bandW = r.width / cols.Length;
                for (int b = 0; b < cols.Length; b++)
                    DrawRect(new Rect(r.x + b * bandW + 2f, r.y + 2f,
                        bandW - 4f, r.height * 0.56f), cols[b]);

                var st = new GUIStyle(_small);
                st.alignment = TextAnchor.MiddleCenter;
                st.fontSize = 12;
                st.wordWrap = false;
                st.clipping = TextClipping.Clip;
                st.normal.textColor = chosen ? Accent : new Color(1f, 1f, 1f, 0.75f);
                GUI.Label(new Rect(r.x, r.y + r.height * 0.58f, r.width,
                    r.height * 0.40f), names[i], st);

                if (chosen)
                {
                    var c = Accent;
                    DrawRect(new Rect(r.x, r.y, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.yMax - 3f, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.y, 3f, r.height), c);
                    DrawRect(new Rect(r.xMax - 3f, r.y, 3f, r.height), c);
                }

                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    sel = i;
                    Settings.Save();
                    Sfx.Play("click", 0.6f);
                }
            }
        }

        /// <summary>Killstreak strip: three tiles under the score bar. Locked
        /// tiles show the kills still needed, earned tiles say READY and are
        /// tappable (or keys 6-8). Gun Game owns the gun, so no streaks
        /// there — the gun ladder uses the same strip position.</summary>
        private void DrawStreaks(float w, float h)
        {
            var local = _gm.Local;
            if (local == null || _gm.Sim == null) return;
            if (_gm.State != GameState.Playing) return;
            if (_gm.Sim.Mode == MatchMode.GunGame) return;
            if (!local.Alive || local.DisplayDowned) return;

            int kills = local.DisplayStreakKills;
            int used = local.DisplayStreakUsed;
            const float tw = 130f, gap = 8f, th = 36f;
            float total = Streaks.Count * tw + (Streaks.Count - 1) * gap;
            float x = w * 0.5f - total * 0.5f;
            float y = 108f;

            var nameSt = new GUIStyle(_small);
            nameSt.fontSize = 14;
            nameSt.fontStyle = FontStyle.Bold;
            var subSt = new GUIStyle(_small);
            subSt.fontSize = 11;

            for (int i = 0; i < Streaks.Count; i++)
            {
                var r = new Rect(x + i * (tw + gap), y, tw, th);
                bool spent = (used & (1 << i)) != 0;
                bool ready = !spent && kills >= Streaks.Kills[i];
                DrawPanel(r, ready ? 0.92f : 0.45f);

                string key = InputManager.TouchMode ? "" : (i + 6) + " ";
                nameSt.normal.textColor = ready ? Accent
                    : spent ? new Color(1f, 1f, 1f, 0.28f)
                    : new Color(1f, 1f, 1f, 0.7f);
                GUI.Label(new Rect(r.x + 4f, r.y + 1f, r.width - 8f, 20f),
                    key + Streaks.Names[i], nameSt);

                string sub = spent ? "USED"
                    : ready ? "READY"
                    : kills + "/" + Streaks.Kills[i];
                subSt.normal.textColor = ready ? new Color(0.35f, 0.95f, 0.45f)
                    : new Color(1f, 1f, 1f, 0.55f);
                GUI.Label(new Rect(r.x + 4f, r.y + 18f, r.width - 8f, 16f), sub, subSt);

                if (!spent)
                {
                    float prog = Mathf.Clamp01((float)kills / Streaks.Kills[i]);
                    DrawRect(new Rect(r.x + 2f, r.yMax - 3f,
                        (r.width - 4f) * prog, 2f),
                        ready ? new Color(0.35f, 0.95f, 0.45f)
                              : new Color(1f, 1f, 1f, 0.35f));
                }

                if (ready && GUI.Button(r, GUIContent.none, GUIStyle.none))
                    _gm.UseStreak(i);
            }
        }

        /* ================= online (relay) ================= */

        /// <summary>Online play sheet: enter the relay address, host a room
        /// (gets a 4-letter code) or join one with the host's code. The relay
        /// only forwards bytes; LAN play stays on the menu's discovery list
        /// and needs none of this.</summary>
        private void DrawOnline(float w, float h)
        {
            Dim(0.88f);
            GUI.Label(new Rect(0, h * 0.045f, w, 56), "ONLINE PLAY", _title);
            var hint = new GUIStyle(_small);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontSize = 16;
            hint.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(new Rect(0, h * 0.045f + 64f, w, 24),
                "PLAY OVER THE INTERNET THROUGH A RELAY  -  NO PORT FORWARDING", hint);

            float pw = 620f, x = w * 0.5f - pw * 0.5f;
            float y = 150f;
            DrawPanel(new Rect(x - 20f, y - 16f, pw + 40f, 372f), 0.55f);

            var lbl = new GUIStyle(_small);
            lbl.fontSize = 15;
            lbl.alignment = TextAnchor.MiddleLeft;
            lbl.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            var note = new GUIStyle(_small);
            note.fontSize = 13;
            note.alignment = TextAnchor.MiddleLeft;
            note.normal.textColor = new Color(1f, 1f, 1f, 0.5f);

            GUI.Label(new Rect(x, y, 150, 30), "RELAY SERVER", lbl);
            _gm.RelayAddr = GUI.TextField(new Rect(x + 156f, y, pw - 156f, 42f),
                _gm.RelayAddr ?? "", 64);
            GUI.Label(new Rect(x, y + 48f, pw, 20f),
                "host:port of a relay (default port 47779). Run relay/ from the repo on any", note);
            GUI.Label(new Rect(x, y + 66f, pw, 20f),
                "PC or VPS that both players can reach. LAN on the same WiFi needs no relay.", note);

            float yHost = y + 108f;
            if (Button(new Rect(x, yHost, 300f, 54f), "HOST ONLINE", _btnBig))
            {
                _gm.RelayAddr = _gm.RelayAddr?.Trim() ?? "";
                _gm.HostOnline();
            }
            GUI.Label(new Rect(x + 316f, yHost + 4f, pw - 316f, 46f),
                "Creates a room code you share with friends.\nThey join with that code on the same relay.", note);

            float yJoin = yHost + 76f;
            GUI.Label(new Rect(x, yJoin, 100, 46), "CODE", lbl);
            string code = GUI.TextField(new Rect(x + 72f, yJoin, 110f, 42f),
                (_gm.JoinCode ?? "").ToUpperInvariant(), 8).ToUpperInvariant();
            _gm.JoinCode = code;
            if (Button(new Rect(x + 196f, yJoin, 210f, 46f), "JOIN ONLINE", _btnMode))
            {
                _gm.RelayAddr = _gm.RelayAddr?.Trim() ?? "";
                _gm.JoinOnline();
            }
            GUI.Label(new Rect(x + 418f, yJoin + 10f, pw - 418f, 26f),
                "host's room code", note);

            var st = new GUIStyle(_small);
            st.fontSize = 16;
            st.alignment = TextAnchor.MiddleLeft;
            st.normal.textColor = new Color(1f, 0.6f, 0.5f);
            if (!string.IsNullOrEmpty(_gm.Status))
                GUI.Label(new Rect(x, yJoin + 62f, pw, 24f), _gm.Status, st);

            if (Button(new Rect(w * 0.5f - 130f, 556f, 260f, 52f), "BACK", _btnBig))
            {
                PlayerPrefs.SetString("set.relay", _gm.RelayAddr ?? "");
                PlayerPrefs.SetString("set.joincode", _gm.JoinCode ?? "");
                PlayerPrefs.Save();
                _onlineOpen = false;
                Sfx.Play("click", 0.6f);
            }
        }

        /* ================= loadout (spawn primary) ================= */

        /// <summary>Pre-match primary picker. Persisted in
        /// <see cref="Settings.LoadoutPrimary"/> and applied by the host on
        /// spawn; the sheet is read-only during a match, like the Locker.</summary>
        private void DrawLoadout(float w, float h)
        {
            Dim(0.88f);
            GUI.Label(new Rect(0, h * 0.045f, w, 56), "LOADOUT", _title);
            var hint = new GUIStyle(_small);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontSize = 16;
            hint.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(new Rect(0, h * 0.045f + 64f, w, 24),
                "SPAWN PRIMARY  ·  SAVED AUTOMATICALLY", hint);

            const float sw = 112f, gap = 8f, sh = 150f;
            float total = Loadouts.Count * sw + (Loadouts.Count - 1) * gap;
            float x = w * 0.5f - total * 0.5f;
            float y = h * 0.22f;

            var band = new[]
            {
                new Color(0.32f, 0.40f, 0.30f),
                new Color(0.30f, 0.36f, 0.44f),
                new Color(0.42f, 0.34f, 0.24f),
                new Color(0.46f, 0.42f, 0.30f),
                new Color(0.24f, 0.26f, 0.30f),
            };

            var nameSt = new GUIStyle(_small);
            nameSt.fontSize = 18;
            nameSt.fontStyle = FontStyle.Bold;
            var statSt = new GUIStyle(_small);
            statSt.fontSize = 12;
            statSt.normal.textColor = new Color(1f, 1f, 1f, 0.7f);

            for (int i = 0; i < Loadouts.Count; i++)
            {
                var r = new Rect(x + i * (sw + gap), y, sw, sh);
                bool chosen = i == Settings.LoadoutPrimary;
                DrawPanel(r, chosen ? 0.95f : 0.55f);
                DrawRect(new Rect(r.x + 4f, r.y + 4f, r.width - 8f, 56f), band[i]);

                // A tiny barrel/receiver silhouette so the cards read as
                // weapons even on a small phone screen.
                var gun = Loadouts.Weapon(i);
                var def = Weapons.Get(gun);
                float len = (r.width - 28f) * Mathf.Clamp(def.Range / 180f, 0.42f, 1f);
                var steel = new Color(0.10f, 0.11f, 0.13f);
                DrawRect(new Rect(r.x + 14f, r.y + 24f, len, 5f), steel);
                DrawRect(new Rect(r.x + 14f, r.y + 20f, len * 0.34f, 13f), steel);
                DrawRect(new Rect(r.x + 18f + len * 0.24f, r.y + 33f, 8f, 15f), steel);

                GUI.Label(new Rect(r.x, r.y + 66f, r.width, 26f),
                    Loadouts.Names[i], nameSt);
                string stats = def.Pellets > 1
                    ? $"{def.Damage:F0}×{def.Pellets} · {def.MagSize}"
                    : $"{def.Damage:F0} DMG · {def.MagSize}";
                GUI.Label(new Rect(r.x, r.y + 94f, r.width, 20f), stats, statSt);
                GUI.Label(new Rect(r.x, r.y + 114f, r.width, 20f),
                    Mathf.RoundToInt(60f / def.FireInterval) + " RPM", statSt);

                if (chosen)
                {
                    var c = Accent;
                    DrawRect(new Rect(r.x, r.y, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.yMax - 3f, r.width, 3f), c);
                    DrawRect(new Rect(r.x, r.y, 3f, r.height), c);
                    DrawRect(new Rect(r.xMax - 3f, r.y, 3f, r.height), c);
                }

                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    Settings.LoadoutPrimary = i;
                    Settings.Save();
                    Sfx.Play("click", 0.6f);
                }
            }

            int sel = Loadouts.Clamp(Settings.LoadoutPrimary);
            var desc = new GUIStyle(_small);
            desc.fontSize = 17;
            desc.normal.textColor = new Color(1f, 1f, 1f, 0.9f);
            GUI.Label(new Rect(0, y + sh + 18f, w, 26),
                Loadouts.Names[sel] + " — " + Loadouts.Desc[sel], desc);

            var note = new GUIStyle(_small);
            note.fontSize = 14;
            note.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            GUI.Label(new Rect(0, y + sh + 48f, w, 24),
                "Applies to your spawn. Gun Game ignores it; loot, buys and pickups still override it.",
                note);

            if (Button(new Rect(w * 0.5f - 130, h * 0.72f, 260, 52), "BACK", _btnBig))
            {
                _loadoutOpen = false;
                Sfx.Play("click", 0.6f);
            }
        }

        /* ================= combat HUD ================= */

        /// <summary>Physical screen centre in GUI units. The game camera
        /// renders to the whole display, so the reticle has to sit on the
        /// display's centre - not on the safe-area canvas centre, which drifts
        /// sideways/down when a phone has a cutout or a rounded corner.</summary>
        private static Vector2 AimCenter() =>
            HudLayout.PxToGui(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));

        private void DrawCombatHud(float w, float h)
        {
            var local = _gm.Local;
            if (local == null) return;

            // Damage flash + hitmarker (full screen)
            if (_gm.DamageFlash > 0f)
                DrawOverlay(new Color(0.85f, 0.1f, 0.1f,
                    Mathf.Clamp01(_gm.DamageFlash) * 0.32f));

            // Vignette under every HUD element — dark corners, clear centre.
            // Stretched over physical pixels so it frames the whole display,
            // not just the safe canvas.
            if (_vig != null)
            {
                var oldC = GUI.color;
                var prev = GUI.matrix;
                GUI.color = Color.white;
                GUI.matrix = Matrix4x4.identity;
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _vig);
                GUI.matrix = prev;
                GUI.color = oldC;
            }

            // Damage direction: a red wedge on a ring around the reticle,
            // rotated toward whoever hit us (fades with the 1.6 s timer).
            if (_gm.DamageFromT > 0f)
            {
                var aim = AimCenter();
                float rel = Mathf.DeltaAngle(local.Yaw, _gm.DamageFromYaw);
                var prev = GUI.matrix;
                GUIUtility.RotateAroundPivot(rel, aim);
                float a = Mathf.Clamp01(_gm.DamageFromT / 1.6f);
                float cx = aim.x, cy = aim.y;
                DrawRect(new Rect(cx - 30f, cy - 128f, 60f, 9f),
                    new Color(1f, 0.18f, 0.12f, 0.55f * a));
                DrawRect(new Rect(cx - 18f, cy - 118f, 36f, 6f),
                    new Color(1f, 0.18f, 0.12f, 0.35f * a));
                GUI.matrix = prev;
            }

            // Crosshair (or the scope overlay while aiming down sights)
            if (local.Alive && !local.DisplayDowned && _gm.State == GameState.Playing)
            {
                var aim = AimCenter();
                float cx = aim.x, cy = aim.y;

                if (local.Aiming)
                {
                    // Per-weapon optic overlay, drawn for TPP and FPP alike:
                    // sniper → full lens, DMR → ACOG chevron, everything
                    // else → a red-dot ring. The 3D optic on the gun model
                    // sits at the same screen point (FPP centres on the
                    // sight marker), so overlay and model read together.
                    switch (local.DisplayWeapon)
                    {
                        case WeaponId.Sniper:
                            DrawScopeLens(w, h, cx, cy);
                            break;
                        case WeaponId.Dmr:
                            DrawAcog(cx, cy);
                            break;
                        default:
                            DrawRedDot(cx, cy);
                            break;
                    }
                }
                else
                {
                    // 4 arms + centre dot, each outlined dark so the reticle
                    // reads against sky, walls and ground alike. The gap opens
                    // with bloom, so the reticle tells the truth about spread.
                    var dark = new Color(0f, 0f, 0f, 0.65f);
                    float gap = 4f + Mathf.Clamp(_gm.SpreadBloom * 7f, 0f, 22f);
                    Rect[] arms =
                    {
                        new Rect(cx - 1.5f, cy - gap - 9f, 3f, 9f),
                        new Rect(cx - 1.5f, cy + gap, 3f, 9f),
                        new Rect(cx - gap - 9f, cy - 1.5f, 9f, 3f),
                        new Rect(cx + gap, cy - 1.5f, 9f, 3f),
                    };
                    foreach (var a in arms)
                        DrawRect(new Rect(a.x - 1f, a.y - 1f, a.width + 2f, a.height + 2f), dark);
                    foreach (var a in arms)
                        DrawRect(a, Color.white);
                    DrawRect(new Rect(cx - 3f, cy - 3f, 6f, 6f), dark);
                    DrawRect(new Rect(cx - 1.5f, cy - 1.5f, 3f, 3f), Color.white);
                }

                if (_gm.Hitmarker > 0f)
                {
                    var c = new Color(1f, 0.25f, 0.2f, Mathf.Clamp01(_gm.Hitmarker * 6f));
                    DrawRect(new Rect(cx - 14, cy - 14, 8, 3), c);
                    DrawRect(new Rect(cx - 14, cy - 14, 3, 8), c);
                    DrawRect(new Rect(cx + 6, cy - 14, 8, 3), c);
                    DrawRect(new Rect(cx + 11, cy - 14, 3, 8), c);
                    DrawRect(new Rect(cx - 14, cy + 11, 8, 3), c);
                    DrawRect(new Rect(cx - 14, cy + 6, 3, 8), c);
                    DrawRect(new Rect(cx + 6, cy + 11, 8, 3), c);
                    DrawRect(new Rect(cx + 11, cy + 6, 3, 8), c);
                }

                // Elimination popup: who you just took out.
                if (_gm.ElimTimer > 0f && !string.IsNullOrEmpty(_gm.ElimName))
                {
                    float a = Mathf.Clamp01(_gm.ElimTimer * 1.4f);
                    var es = new GUIStyle(_center);
                    es.fontSize = Mathf.RoundToInt(HudLayout.Scale * 30);
                    es.normal.textColor = new Color(1f, 0.78f, 0.25f, a);
                    GUI.Label(new Rect(0, cy + 74, w, 44), "ELIMINATED  " + _gm.ElimName, es);
                }
            }

            // Bottom-left: health
            float hp = Mathf.Max(0f, local.DisplayHp);
            float hpFrac = hp / Rules.PlayerMaxHp;
            var hpRect = new Rect(24, h - 66, 300, 30);
            DrawPanel(hpRect);
            var hpCol = Color.Lerp(new Color(0.95f, 0.25f, 0.2f), new Color(0.3f, 0.9f, 0.35f), hpFrac);
            DrawRect(new Rect(hpRect.x + 2, hpRect.y + 2, (hpRect.width - 4) * hpFrac, hpRect.height - 4), hpCol);
            string hpTxt = Mathf.CeilToInt(hp).ToString();
            var hpShadow = new GUIStyle(_h1);
            hpShadow.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(hpRect.x + 9, hpRect.y - 1, 120, 34), hpTxt, hpShadow);
            GUI.Label(new Rect(hpRect.x + 8, hpRect.y - 2, 120, 34), hpTxt, _h1);

            // Armor (vest durability) above the weapon slots. TDM has a fixed
            // starter vest, so the bar would never move — skip it there.
            int armorLvl = local.DisplayArmorLevel;
            if (armorLvl > 0 && (_gm.Sim == null
                || !Rules.IsRespawnMode(_gm.Sim.Mode)))
            {
                float maxA = Rules.ArmorMaxHp[armorLvl];
                float aFrac = maxA > 0f ? Mathf.Clamp01(local.DisplayArmorHp / maxA) : 0f;
                var vr = new Rect(24, h - 134, 300, 15);
                DrawPanel(vr, 0.5f);
                DrawRect(new Rect(vr.x + 1, vr.y + 1, (vr.width - 2) * aFrac, vr.height - 2),
                    new Color(0.3f, 0.8f, 0.95f));
                var vs = new GUIStyle(_small);
                vs.fontSize = 13;
                vs.alignment = TextAnchor.MiddleLeft;
                vs.normal.textColor = Color.white;
                string helmet = local.DisplayHelmet > 0 ? $" · HELMET L{local.DisplayHelmet}" : "";
                GUI.Label(new Rect(vr.x + 6, vr.y - 3, 280, 20), $"VEST L{armorLvl}{helmet}", vs);
            }

            // weapon slots
            DrawWeaponSlots(new Rect(24, h - 108, 300, 34), local);

            // Bottom-right: ammo
            if (local.Alive && !local.DisplayDowned)
            {
                string ammo = local.IsReloading ? "RELOADING" :
                    $"{local.DisplayAmmo} / {local.DisplayReserve}";
                var ar = new Rect(w - 250, h - 78, 226, 52);
                DrawPanel(ar, 0.5f);
                var amStyle = new GUIStyle(_h1);
                amStyle.fontSize = local.IsReloading ? 26 : 38;
                amStyle.alignment = TextAnchor.MiddleCenter;
                if (local.IsReloading)
                {
                    amStyle.normal.textColor = Color.white;
                    float frac = 1f - Mathf.Clamp01(
                        (ModeReloadLeft(local)) / Mathf.Max(0.01f,
                        local.DisplayGun.ReloadTime));
                    GUI.Label(ar, ammo, amStyle);
                    DrawRect(new Rect(ar.x + 6, ar.y + ar.height - 8, (ar.width - 12) * frac, 4),
                        new Color(1f, 0.85f, 0.3f));
                }
                else
                {
                    // Low ammo reads amber, empty reads red — the two states
                    // that actually need a reaction mid-fight.
                    int magSize = Mathf.Max(1, local.DisplayGun.MagSize);
                    amStyle.normal.textColor =
                        local.DisplayAmmo == 0 ? new Color(1f, 0.35f, 0.3f)
                        : local.DisplayAmmo <= magSize / 4f ? new Color(1f, 0.78f, 0.25f)
                        : Color.white;
                    GUI.Label(ar, ammo, amStyle);
                }

                // Utility row: grenades / medkits / credits. TDM has no
                // economy, so the cash cell is replaced by a wider pair of
                // utility cells instead of showing a dead "$0" chip.
                var ur = new Rect(w - 250, h - 146, 226, 28);
                DrawPanel(ur, 0.5f);
                bool respawnHud = _gm.Sim != null && Rules.IsRespawnMode(_gm.Sim.Mode);
                float cellW = respawnHud ? 105f : 70f;
                DrawUtilityCell(ur.x + 4, ur.y + 4, cellW, 20,
                    "G " + local.DisplayGrenades,
                    local.DisplayGrenades > 0 ? new Color(0.5f, 0.95f, 0.45f)
                                              : new Color(1f, 1f, 1f, 0.35f));
                DrawUtilityCell(ur.x + 8 + cellW, ur.y + 4, cellW, 20,
                    "M " + local.DisplayMedkits,
                    local.DisplayMedkits > 0 ? new Color(1f, 0.5f, 0.55f)
                                             : new Color(1f, 1f, 1f, 0.35f));
                if (!respawnHud)
                    DrawUtilityCell(ur.x + 152, ur.y + 4, 70, 20,
                        "$" + local.DisplayCredits, new Color(1f, 0.85f, 0.3f));

                // Class ability chip: ability name + READY / countdown / ACTIVE
                var abr = new Rect(w - 250, h - 208, 226, 26);
                DrawPanel(abr, 0.5f);
                var abs = new GUIStyle(_small);
                abs.fontSize = 15;
                abs.alignment = TextAnchor.MiddleLeft;
                float abCd = local.DisplayAbilityCd;
                float abT = local.DisplayAbilityT;
                var clsDef = Rules.Classes[
                    Mathf.Min(local.DisplayClass, Rules.ClassCount - 1)];
                string abState = abT > 0f ? "ACTIVE " + abT.ToString("0.0") + "s"
                    : abCd > 0f ? Mathf.CeilToInt(abCd) + "s"
                    : "READY [C]";
                abs.normal.textColor = abT > 0f ? new Color(1f, 0.75f, 0.25f)
                    : abCd > 0f ? new Color(1f, 1f, 1f, 0.4f)
                    : new Color(0.3f, 0.95f, 0.95f);
                GUI.Label(new Rect(abr.x + 8, abr.y + 2, abr.width - 16, abr.height - 4),
                    clsDef.Ability + "   " + abState, abs);

                // Medkit channel progress
                float healLeft = local.DisplayMedkitLeft;
                if (healLeft > 0f)
                {
                    float hFrac = 1f - Mathf.Clamp01(healLeft / Rules.MedkitChannel);
                    var cr = new Rect(w - 250, h - 166, 226, 14);
                    DrawPanel(cr, 0.5f);
                    DrawRect(new Rect(cr.x + 2, cr.y + 2, (cr.width - 4) * hFrac, cr.height - 4),
                        new Color(0.4f, 0.95f, 0.5f));
                    var hs = new GUIStyle(_small);
                    hs.fontSize = 12;
                    hs.normal.textColor = Color.white;
                    GUI.Label(new Rect(cr.x + 6, cr.y - 2, 214, 18), "HEALING", hs);
                }
            }

            // Top-center: alive counts + timer
            GetAlive(out int aAlive, out int bAlive, out int aTotal, out int bTotal);
            var topRect = new Rect(w * 0.5f - 190, 12, 380, 44);
            DrawPanel(topRect, 0.5f);
            var al = new GUIStyle(_label); al.fontSize = 26; al.alignment = TextAnchor.MiddleLeft;
            al.normal.textColor = new Color(0.45f, 0.7f, 1f);
            var bl = new GUIStyle(al); bl.alignment = TextAnchor.MiddleRight;
            bl.normal.textColor = new Color(1f, 0.55f, 0.5f);
            if (_gm.Sim != null && _gm.Sim.Mode == MatchMode.Domination)
            {
                GUI.Label(new Rect(topRect.x + 12, topRect.y, 150, 44),
                    $"ALPHA  {_gm.DomScoreA}", al);
                GUI.Label(new Rect(topRect.x + topRect.width - 162, topRect.y, 150, 44),
                    $"{_gm.DomScoreB}  BRAVO", bl);
                var mr = new GUIStyle(al);
                mr.alignment = TextAnchor.MiddleCenter;
                mr.normal.textColor = Color.white;
                int tsd = Mathf.Max(0, Mathf.FloorToInt(_gm.MatchTime));
                GUI.Label(new Rect(topRect.x + 150, topRect.y, 80, 44),
                    $"{tsd / 60}:{tsd % 60:00}", mr);
                DrawDomFlags(new Rect(topRect.x - 104, topRect.y, 96, 44));
            }
            else if (_gm.Sim != null && _gm.Sim.Mode == MatchMode.GunGame)
            {
                int sa = _gm.Sim.Score(Team.Alpha), sb = _gm.Sim.Score(Team.Bravo);
                GUI.Label(new Rect(topRect.x + 12, topRect.y, 150, 44),
                    $"ALPHA  {sa}", al);
                GUI.Label(new Rect(topRect.x + topRect.width - 162, topRect.y, 150, 44),
                    $"{sb}  BRAVO", bl);
                var ggT = new GUIStyle(al);
                ggT.alignment = TextAnchor.MiddleCenter;
                ggT.normal.textColor = Color.white;
                int ggs = Mathf.Max(0, Mathf.FloorToInt(_gm.MatchTime));
                GUI.Label(new Rect(topRect.x + 150, topRect.y, 80, 44),
                    $"{ggs / 60}:{ggs % 60:00}", ggT);
                DrawGunLadder(new Rect(w * 0.5f - 190, 108, 380, 34));
            }
            else if (_gm.Sim != null && _gm.Sim.Mode == MatchMode.Tdm)
            {
                int sa = _gm.Sim.Score(Team.Alpha), sb = _gm.Sim.Score(Team.Bravo);
                GUI.Label(new Rect(topRect.x + 12, topRect.y, 150, 44),
                    $"ALPHA  {sa}", al);
                GUI.Label(new Rect(topRect.x + topRect.width - 162, topRect.y, 150, 44),
                    $"{sb}  BRAVO", bl);
                var mr = new GUIStyle(al);
                mr.alignment = TextAnchor.MiddleCenter;
                mr.normal.textColor = Color.white;
                int tsd = Mathf.Max(0, Mathf.FloorToInt(_gm.MatchTime));
                GUI.Label(new Rect(topRect.x + 150, topRect.y, 80, 44),
                    $"{tsd / 60}:{tsd % 60:00}", mr);
            }
            else if (_gm.Sim != null && _gm.Sim.Solo)
            {
                var sl = new GUIStyle(al);
                sl.normal.textColor = new Color(1f, 0.85f, 0.4f);
                GUI.Label(new Rect(topRect.x + 12, topRect.y, 220, 44), "SOLO PRACTICE", sl);
            }
            else
            {
                GUI.Label(new Rect(topRect.x + 12, topRect.y, 150, 44), $"ALPHA {aAlive}/{aTotal}", al);
                GUI.Label(new Rect(topRect.x + topRect.width - 162, topRect.y, 150, 44),
                    $"{bTotal}/{bAlive} BRAVO", bl);
            }
            var ml = new GUIStyle(al); ml.alignment = TextAnchor.MiddleCenter;
            ml.normal.textColor = Color.white;
            int secs = Mathf.Max(0, Mathf.FloorToInt(_gm.MatchTime));
            // Solo: the mode label owns the left two-thirds — park the timer
            // at the right end so they don't collide. The score modes already
            // drew their own timer between the two scores.
            bool tdm = _gm.Sim != null && (_gm.Sim.Mode == MatchMode.Tdm
                || _gm.Sim.Mode == MatchMode.Domination
                || _gm.Sim.Mode == MatchMode.GunGame);
            float timerX = tdm ? topRect.x + 150
                : _gm.Sim != null && _gm.Sim.Solo
                ? topRect.x + topRect.width - 92
                : topRect.x + 150;
            if (!tdm)
                GUI.Label(new Rect(timerX, topRect.y, 80, 44),
                    $"{secs / 60}:{secs % 60:00}", ml);

            // Compass strip (CODM-style): heading ticks and cardinals under
            // the score bar, so callouts ("NE, two enemies") have a reference.
            DrawCompass(w, local.Yaw);

            // Zone status (top-right, under the pause button area)
            DrawZoneStatus(w);

            // Kill feed (right side)
            float ky = 108f;
            for (int i = _gm.KillFeed.Count - 1; i >= 0; i--)
            {
                var line = new GUIStyle(_small);
                line.alignment = TextAnchor.MiddleRight;
                line.fontSize = 20;
                float age = Time.time - _gm.KillFeed[i].Key;
                line.normal.textColor = new Color(1f, 1f, 1f, Mathf.Clamp01(6f - age));
                GUI.Label(new Rect(w - 420, ky, 400, 26), _gm.KillFeed[i].Value, line);
                ky += 28f;
            }

            // Minimap (top-left)
            DrawMinimap(new Rect(16, 16, 168, 168));

            // Buy-station menu (left column, under the minimap)
            DrawBuyMenu();

            // Countdown
            if (_gm.State == GameState.Countdown)
            {
                int s = _gm.CountdownSec >= 1
                    ? _gm.CountdownSec
                    : Mathf.Max(1, Mathf.CeilToInt(_gm.StateTimer));
                var cd = new GUIStyle(_title);
                cd.fontSize = 160;
                GUI.Label(new Rect(0, h * 0.25f, w, 200), s.ToString(), cd);
            }

            // Death overlay
            if (!local.Alive && _gm.State == GameState.Playing)
            {
                Dim(0.45f);
                GUI.Label(new Rect(0, h * 0.32f, w, 70), "ELIMINATED", _title);
                if (local.RespawnSec >= 0)
                    GUI.Label(new Rect(0, h * 0.32f + 80, w, 46),
                        "respawning in " + local.RespawnSec, _h1);
            }

            // DBNO overlay — downed but alive, bleeding out.
            if (local.Alive && local.DisplayDowned && _gm.State == GameState.Playing)
            {
                Dim(0.40f);
                GUI.Label(new Rect(0, h * 0.30f, w, 70), "YOU ARE DOWN", _title);

                float bleed = local.DisplayBleedLeft;
                float bFrac = Mathf.Clamp01(bleed / Rules.KnockBleedSec);
                var bb = new Rect(w * 0.5f - 160, h * 0.30f + 84, 320, 18);
                DrawRect(bb, new Color(0, 0, 0, 0.6f));
                DrawRect(new Rect(bb.x + 2, bb.y + 2, (bb.width - 2) * bFrac, bb.height - 4),
                    Color.Lerp(new Color(0.9f, 0.2f, 0.15f), new Color(1f, 0.8f, 0.3f), bFrac));

                var ds = new GUIStyle(_h1);
                ds.fontSize = 24;
                ds.alignment = TextAnchor.MiddleCenter;
                GUI.Label(new Rect(0, h * 0.30f + 106, w, 40),
                    $"bleeding out in {Mathf.CeilToInt(bleed)}s", ds);

                int pct = local.DisplayRevivePctOnMe;
                if (pct > 0)
                {
                    var rb = new Rect(w * 0.5f - 160, h * 0.30f + 152, 320, 16);
                    DrawRect(rb, new Color(0, 0, 0, 0.6f));
                    DrawRect(new Rect(rb.x + 2, rb.y + 2, (rb.width - 2) * pct / 100f,
                        rb.height - 4), new Color(0.35f, 0.95f, 0.5f));
                    var rs = new GUIStyle(_small);
                    rs.fontSize = 14;
                    rs.alignment = TextAnchor.MiddleCenter;
                    rs.normal.textColor = Color.white;
                    GUI.Label(new Rect(rb.x, rb.y - 20, rb.width, 18),
                        "BEING REVIVED — stay still", rs);
                }
                else
                {
                    var ws = new GUIStyle(_small);
                    ws.fontSize = 16;
                    ws.alignment = TextAnchor.MiddleCenter;
                    ws.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
                    GUI.Label(new Rect(0, h * 0.30f + 152, w, 22),
                        "waiting for a teammate to revive you", ws);
                }
            }

            // Revive channel — I'm the rescuer.
            int rt = local.DisplayReviveTargetId;
            if (rt >= 0 && _gm.State == GameState.Playing)
            {
                if (_gm.Remotes.TryGetValue(rt, out var rtarget))
                {
                    float frac = Mathf.Clamp01(rtarget.RevivePct / 100f);
                    var rr = new Rect(w * 0.5f - 150, h * 0.62f, 300, 20);
                    DrawRect(rr, new Color(0, 0, 0, 0.6f));
                    DrawRect(new Rect(rr.x + 2, rr.y + 2, (rr.width - 2) * frac, rr.height - 4),
                        new Color(0.35f, 0.95f, 0.5f));
                    var rrs = new GUIStyle(_small);
                    rrs.fontSize = 15;
                    rrs.alignment = TextAnchor.MiddleCenter;
                    rrs.normal.textColor = Color.white;
                    GUI.Label(new Rect(rr.x, rr.y - 24, rr.width, 20),
                        "REVIVING " + rtarget.PlayerName, rrs);
                }
            }
            else if (_gm.ReviveTargetHint >= 0 && _gm.State == GameState.Playing
                     && _gm.Remotes.TryGetValue(_gm.ReviveTargetHint, out var hintV))
            {
                var ps2 = new GUIStyle(_h1);
                ps2.fontSize = 22;
                ps2.alignment = TextAnchor.MiddleCenter;
                ps2.normal.textColor = new Color(0.5f, 1f, 0.6f);
                string key = InputManager.TouchMode ? "TAP REVIVE" : "PRESS F";
                GUI.Label(new Rect(0, h * 0.62f - 4, w, 30),
                    key + " — revive " + hintV.PlayerName, ps2);
            }
            else if (_gm.EnterHintVehicle >= 0 && _gm.State == GameState.Playing)
            {
                var es = new GUIStyle(_h1);
                es.fontSize = 22;
                es.alignment = TextAnchor.MiddleCenter;
                es.normal.textColor = new Color(0.55f, 0.85f, 1f);
                string ekey = InputManager.TouchMode ? "TAP ENTER" : "PRESS E";
                GUI.Label(new Rect(0, h * 0.62f - 4, w, 30),
                    ekey + " — take the vehicle", es);
            }

            // Vehicle HUD — speedo + hull integrity while at the wheel.
            if (_gm.DrivingVehicle >= 0)
            {
                var vs = new GUIStyle(_h1);
                vs.fontSize = 36;
                vs.alignment = TextAnchor.MiddleCenter;
                vs.normal.textColor = new Color(1f, 0.92f, 0.4f);
                GUI.Label(new Rect(w * 0.5f - 200, h - 132, 400, 46),
                    Mathf.RoundToInt(Mathf.Abs(_gm.LocalVehicleSpeed) * 3.6f) + " km/h", vs);

                var hb = new Rect(w * 0.5f - 110, h - 76, 220, 14);
                DrawRect(hb, new Color(0, 0, 0, 0.6f));
                float hf = Mathf.Clamp01(_gm.LocalVehicleHp / Rules.VehicleHp);
                DrawRect(new Rect(hb.x + 2, hb.y + 2, (hb.width - 2) * hf, hb.height - 4),
                    Color.Lerp(new Color(0.9f, 0.25f, 0.2f), new Color(0.4f, 0.95f, 0.5f), hf));
                var hs = new GUIStyle(_small);
                hs.fontSize = 13;
                hs.alignment = TextAnchor.MiddleCenter;
                hs.normal.textColor = new Color(1f, 1f, 1f, 0.8f);
                GUI.Label(new Rect(hb.x, hb.y - 18, hb.width, 16), "HULL", hs);
            }

            // Banner. Suppressed on the results screen: the VICTORY/DEFEAT
            // headline there already says it, and an 84 px "ALPHA WINS!"
            // bleeding through the scoreboard panel was unreadable.
            if (!string.IsNullOrEmpty(_gm.BannerText) && Time.time < _gm.BannerUntil
                && _gm.State != GameState.Finished)
            {
                float alpha = Mathf.Clamp01((_gm.BannerUntil - Time.time) * 2f);
                var bs = new GUIStyle(_title);
                bs.fontSize = 84;
                bs.normal.textColor = new Color(1f, 0.92f, 0.4f, alpha);
                GUI.Label(new Rect(0, h * 0.34f, w, 220), _gm.BannerText, bs);
            }

            // Pause + TPP/FPP are drawn with the rest of the touch cluster
            // (DrawTouchControls) so they can be moved and resized like
            // every other control; their taps are hit-tested in InputManager.
        }

        private float ModeReloadLeft(LocalPlayer p)
        {
            // Host reads the authoritative timer; clients their prediction.
            if (p.State != null) return p.State.ReloadTimer;
            return p.ReloadLeft;
        }

        private void DrawUtilityCell(float x, float y, float w, float h,
            string text, Color col)
        {
            var st = new GUIStyle(_small);
            st.fontSize = 17;
            st.alignment = TextAnchor.MiddleCenter;
            st.normal.textColor = col;
            GUI.Label(new Rect(x, y, w, h), text, st);
        }

        private static Color RarityColor(Rarity r)
        {
            switch (r)
            {
                case Rarity.Uncommon: return new Color(0.45f, 0.95f, 0.5f);
                case Rarity.Rare: return new Color(0.45f, 0.65f, 1f);
                case Rarity.Epic: return new Color(0.8f, 0.5f, 1f);
                case Rarity.Legendary: return new Color(1f, 0.65f, 0.2f);
                default: return new Color(0.92f, 0.92f, 0.92f);
            }
        }

        private void DrawWeaponSlots(Rect area, LocalPlayer local)
        {
            // Respawn modes hand every player one loadout weapon — a second
            // "EMPTY" slot would read as a bug, so show a single wide slot.
            bool single = _gm.Sim != null && Rules.IsRespawnMode(_gm.Sim.Mode);
            if (single)
            {
                var gun = local.DisplayGun;
                var r = new Rect(area.x, area.y, area.width, area.height);
                DrawRect(r, new Color(1f, 0.85f, 0.3f, 0.85f));
                var ts = new GUIStyle(_small);
                ts.fontSize = 17;
                ts.alignment = TextAnchor.MiddleCenter;
                if (gun == null || gun.Base == WeaponId.None)
                {
                    ts.normal.textColor = new Color(1f, 1f, 1f, 0.3f);
                    GUI.Label(r, "UNARMED", ts);
                }
                else
                {
                    ts.normal.textColor = Color.black;
                    GUI.Label(r, gun.Def.Name.ToUpper(), ts);
                }
                return;
            }

            float slotW = (area.width - 4f) / 2f;
            for (int i = 0; i < 2; i++)
            {
                var gun = i == 0 ? local.DisplayGun1 : local.DisplayGun2;
                var r = new Rect(area.x + i * (slotW + 4f), area.y, slotW, area.height);
                bool on = local.DisplaySlot == i;
                bool empty = gun == null || gun.Base == WeaponId.None;

                DrawRect(r, on ? new Color(1f, 0.85f, 0.3f, 0.85f) : new Color(0, 0, 0, 0.45f));
                if (!on && !empty) // rarity strip on inactive slots
                    DrawRect(new Rect(r.x, r.y, 5f, r.height), RarityColor(gun.Rarity));

                var st = new GUIStyle(_small);
                st.fontSize = 17;
                st.alignment = TextAnchor.MiddleCenter;
                if (empty)
                {
                    st.normal.textColor = new Color(1, 1, 1, 0.3f);
                    GUI.Label(r, "EMPTY", st);
                }
                else
                {
                    st.normal.textColor = on ? Color.black : RarityColor(gun.Rarity);
                    GUI.Label(r, gun.Def.Name.ToUpper() + "  " + (i + 1), st);
                }
            }
        }

        /* ================= compass ================= */

        /// <summary>Slim heading tape under the score bar: ticks every 15°,
        /// cardinals every 45°, a centre pointer and a numeric readout. Uses
        /// the same amber accent as the rest of the combat HUD.</summary>
        private void DrawCompass(float w, float yaw)
        {
            float cw = Mathf.Min(440f, w * 0.36f);
            const float bh = 28f, span = 72f;
            float x = w * 0.5f - cw * 0.5f;
            float y = 60f;
            DrawPanel(new Rect(x, y, cw, bh), 0.40f);

            float heading = Mathf.Repeat(yaw, 360f);
            int first = Mathf.FloorToInt((heading - span) / 15f) * 15;
            int last = Mathf.CeilToInt((heading + span) / 15f) * 15;
            for (int deg = first; deg <= last; deg += 15)
            {
                float rel = Mathf.DeltaAngle(heading, deg);
                if (Mathf.Abs(rel) > span) continue;
                float px = x + cw * 0.5f + rel / span * cw * 0.5f;
                int norm = ((deg % 360) + 360) % 360;
                bool major = norm % 45 == 0;
                float th = major ? 9f : 5f;
                DrawRect(new Rect(px - 0.75f, y + bh - 4f - th, 1.5f, th),
                    new Color(1f, 1f, 1f, major ? 0.7f : 0.3f));
                if (major)
                {
                    var s = new GUIStyle(_small);
                    s.fontSize = 13;
                    s.alignment = TextAnchor.MiddleCenter;
                    s.normal.textColor = norm == 0
                        ? Accent : new Color(1f, 1f, 1f, 0.82f);
                    GUI.Label(new Rect(px - 22f, y, 44f, 18f),
                        CompassLabel(norm), s);
                }
            }
            // Centre pointer + numeric heading.
            DrawRect(new Rect(x + cw * 0.5f - 1f, y + bh - 13f, 2f, 11f), Accent);
            var hs = new GUIStyle(_small);
            hs.fontSize = 12;
            hs.alignment = TextAnchor.MiddleCenter;
            hs.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            GUI.Label(new Rect(x, y + bh + 1f, cw, 16f),
                Mathf.RoundToInt(heading).ToString("000") + "°", hs);
        }

        private static string CompassLabel(int deg)
        {
            switch (deg)
            {
                case 0: return "N";
                case 45: return "NE";
                case 90: return "E";
                case 135: return "SE";
                case 180: return "S";
                case 225: return "SW";
                case 270: return "W";
                case 315: return "NW";
                default: return "";
            }
        }

        /// <summary>Three flag chips beside the Domination score bar: fill =
        /// owner, thin bar along the bottom = live capture progress.</summary>
        private void DrawDomFlags(Rect r)
        {
            float gw = (r.width - 8f) / 3f;
            var letter = new GUIStyle(_small);
            letter.fontSize = 18;
            letter.alignment = TextAnchor.MiddleCenter;
            letter.normal.textColor = Color.white;
            for (int i = 0; i < 3; i++)
            {
                var cell = new Rect(r.x + i * (gw + 4f), r.y + 2f, gw, r.height - 4f);
                byte owner = _gm.DomOwner[i];
                Color c = owner == 0 ? new Color(0.38f, 0.64f, 1f)
                         : owner == 1 ? new Color(1f, 0.46f, 0.42f)
                         : new Color(0.5f, 0.52f, 0.58f);
                DrawPanel(cell, 0.72f);
                DrawRect(new Rect(cell.x, cell.y, cell.width, 4f), c);
                GUI.Label(cell, ((char)('A' + i)).ToString(), letter);
                int prog = _gm.DomProgress[i];
                if (prog > 0)
                {
                    byte lead = _gm.DomCapturing[i];
                    Color pc = lead == 0 ? new Color(0.38f, 0.64f, 1f)
                             : lead == 1 ? new Color(1f, 0.46f, 0.42f)
                             : new Color(0.75f, 0.77f, 0.8f);
                    DrawRect(new Rect(cell.x + 2f, cell.yMax - 5f,
                        (cell.width - 4f) * prog / 100f, 3f), pc);
                }
            }
        }

        /// <summary>Gun Game ladder: six pips, cleared ones green, the one in
        /// hand amber. Names are short enough for a phone at 720p.</summary>
        private void DrawGunLadder(Rect r)
        {
            DrawPanel(r, 0.5f);
            var names = new[] { "RIFLE", "SMG", "SHOT", "DMR", "SNIPE", "PISTOL" };
            float cw = (r.width - 12f) / 6f;
            var st = new GUIStyle(_small);
            st.fontSize = 12;
            st.alignment = TextAnchor.MiddleCenter;
            for (int i = 0; i < 6; i++)
            {
                var cell = new Rect(r.x + 6f + i * cw, r.y + 4f, cw - 2f, r.height - 8f);
                bool done = i < _gm.GunTier;
                bool cur = i == _gm.GunTier;
                DrawRect(cell, cur ? new Color(1f, 0.85f, 0.32f, 0.22f)
                                   : new Color(1f, 1f, 1f, 0.06f));
                st.normal.textColor = cur ? new Color(1f, 0.86f, 0.36f)
                                    : done ? new Color(0.45f, 0.95f, 0.5f)
                                    : new Color(1f, 1f, 1f, 0.38f);
                GUI.Label(cell, names[i], st);
            }
        }

        /* ================= optic overlays ================= */

        /// <summary>Red-dot sight: glowing centre dot inside a thin ring with
        /// a dark outline, so it reads on any background.</summary>
        private void DrawRedDot(float cx, float cy)
        {
            var glow = new Color(1f, 0.2f, 0.12f, 0.22f);
            var red = new Color(1f, 0.22f, 0.14f, 0.95f);
            var dark = new Color(0f, 0f, 0f, 0.55f);
            // glow halo → dark ring → red ring → dot
            DrawRingD(cx, cy, 15f, 3.4f, glow);
            DrawRingD(cx, cy, 13f, 2.6f, dark);
            DrawRingD(cx, cy, 12f, 1.8f, red);
            DrawRect(new Rect(cx - 2.5f, cy - 2.5f, 5f, 5f), red);
        }

        /// <summary>ACOG-style reticle: dark ring, amber chevron with a tail
        /// and two range posts under it.</summary>
        private void DrawAcog(float cx, float cy)
        {
            var amber = new Color(1f, 0.62f, 0.10f, 0.95f);
            var dark = new Color(0f, 0f, 0f, 0.5f);
            DrawRingD(cx, cy, 46f, 2.4f, dark);
            DrawRingD(cx, cy, 44f, 1.4f, new Color(1f, 1f, 1f, 0.25f));
            // Chevron: two diagonal strokes meeting at centre, plus tail.
            var prev = GUI.matrix;
            foreach (float s in new[] { -1f, 1f })
            {
                GUI.matrix = Matrix4x4.TRS(new Vector3(cx, cy, 0f),
                    Quaternion.Euler(0f, 0f, s * 45f), Vector3.one);
                DrawRect(new Rect(-1.5f, -26f, 3f, 27f), amber);
            }
            GUI.matrix = prev;
            DrawRect(new Rect(cx - 1.5f, cy + 2f, 3f, 12f), amber);
            // Range posts.
            DrawRect(new Rect(cx - 30f, cy + 26f, 2f, 7f), amber);
            DrawRect(new Rect(cx + 28f, cy + 26f, 2f, 7f), amber);
        }

        /// <summary>Full sniper lens: black surround, round lens with the
        /// shared scope texture, mil-dot cross and range ticks.</summary>
        private void DrawScopeLens(float w, float h, float cx, float cy)
        {
            if (_scope == null) return;
            float s = Mathf.Min(w, h) * 0.92f;
            // Black out the entire display first (physical pixels), then draw
            // the lens on the safe canvas. Filling only the safe canvas would
            // leave a bright sliver along a phone's cutout edge.
            DrawOverlay(new Color(0f, 0f, 0f, 0.99f));

            var old = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(cx - s * 0.5f, cy - s * 0.5f, s, s), _scope);
            GUI.color = old;

            // Mil dots along both axes (outer dots dimmer).
            var dot = new Color(1f, 1f, 1f, 0.85f);
            for (int i = 1; i <= 4; i++)
            {
                float d = 22f + i * 22f;
                var c = new Color(1f, 1f, 1f, 0.9f - i * 0.14f);
                DrawRect(new Rect(cx - 2f, cy - d - 2f, 4f, 4f), c);
                DrawRect(new Rect(cx - 2f, cy + d - 2f, 4f, 4f), c);
                DrawRect(new Rect(cx - d - 2f, cy - 2f, 4f, 4f), c);
                DrawRect(new Rect(cx + d - 2f, cy - 2f, 4f, 4f), c);
            }
            // Range ticks below centre + thin lens rim.
            var tick = new Color(1f, 1f, 1f, 0.55f);
            for (int i = 1; i <= 3; i++)
                DrawRect(new Rect(cx - 9f, cy + 26f + i * 20f, 18f, 2f), tick);
            DrawRingD(cx, cy, s * 0.405f, 2f, new Color(0.75f, 0.82f, 0.9f, 0.5f));
        }

        /// <summary>Ring via quarter-rect strip: 36 short segments — matches
        /// DrawRing's approach but with configurable thickness.</summary>
        private void DrawRingD(float cx, float cy, float r, float th, Color col)
        {
            const int seg = 36;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                DrawRect(new Rect(
                    cx + Mathf.Cos(a) * r - th * 0.5f,
                    cy + Mathf.Sin(a) * r - th * 0.5f,
                    th, th), col);
            }
        }

        private void DrawZoneStatus(float w)
        {
            var z = _gm.Sim?.Zone;
            if (_gm.Sim != null && Rules.IsRespawnMode(_gm.Sim.Mode))
            {
                var ts = new GUIStyle(_label);
                ts.fontSize = 22;
                ts.alignment = TextAnchor.MiddleRight;
                ts.normal.textColor = new Color(1f, 0.85f, 0.45f, 0.9f);
                string line = _gm.Sim.Mode == MatchMode.Domination
                    ? $"HOLD FLAGS · FIRST TO {_gm.Sim.EffectiveScoreLimit}"
                    : _gm.Sim.Mode == MatchMode.GunGame
                    ? "GUN GAME · PISTOL KILL WINS"
                    : $"TEAM DEATHMATCH · FIRST TO {_gm.Sim.EffectiveScoreLimit}";
                GUI.Label(new Rect(w - 460, 96, 440, 30), line, ts);
                return;
            }
            if (z == null || _gm.State != GameState.Playing) return;

            string text;
            Color col;
            if (z.Shrinking)
            {
                text = "ZONE CLOSING";
                col = new Color(1f, 0.55f, 0.2f);
            }
            else
            {
                int t = Mathf.CeilToInt(z.TimeUntilChange);
                text = $"zone shrinks in {t}s";
                col = new Color(0.5f, 0.85f, 1f);
            }

            var st = new GUIStyle(_label);
            st.fontSize = 24;
            st.alignment = TextAnchor.MiddleRight;
            st.normal.textColor = col;
            GUI.Label(new Rect(w - 420, 64, 400, 32), text, st);
        }

        private void GetAlive(out int aAlive, out int bAlive, out int aTotal, out int bTotal)
        {
            aAlive = bAlive = aTotal = bTotal = 0;
            if (_gm.Mode == AppMode.Host && _gm.Sim != null)
            {
                foreach (var p in _gm.Sim.Players)
                {
                    if (p.Team == Team.Alpha) { aTotal++; if (p.Alive) aAlive++; }
                    else { bTotal++; if (p.Alive) bAlive++; }
                }
                return;
            }
            if (_gm.Local != null)
            {
                var t = _gm.Local.Team;
                if (t == Team.Alpha) { aTotal++; if (_gm.Local.Alive) aAlive++; }
                else { bTotal++; if (_gm.Local.Alive) bAlive++; }
            }
            foreach (var v in _gm.Remotes.Values)
            {
                if (v.Team == Team.Alpha) { aTotal++; if (v.Alive) aAlive++; }
                else { bTotal++; if (v.Alive) bAlive++; }
            }
        }

        /* ================= world labels ================= */

        private void DrawWorldLabels()
        {
            var cam = Camera.main;
            if (cam == null) return;

            foreach (var v in _gm.Remotes.Values)
            {
                if (v == null || !v.Alive) continue;
                Vector3 sp = cam.WorldToScreenPoint(v.transform.position + Vector3.up * 2.45f);
                if (sp.z <= 0f) continue;

                Vector2 g = HudLayout.PxToGui(sp);
                float gx = g.x, gy = g.y;

                var st = new GUIStyle(_small);
                st.fontSize = 18;
                st.alignment = TextAnchor.MiddleCenter;
                st.normal.textColor = v.Downed
                    ? new Color(1f, 0.85f, 0.3f)
                    : (v.Team == Team.Alpha
                        ? new Color(0.55f, 0.78f, 1f) : new Color(1f, 0.6f, 0.55f));
                if (v.Downed)
                    GUI.Label(new Rect(gx - 90, gy - 56, 180, 22),
                        $"DOWN {Mathf.CeilToInt(v.BleedPct / 100f * Rules.KnockBleedSec)}s", st);
                GUI.Label(new Rect(gx - 90, gy - 30, 180, 24), v.PlayerName, st);

                // hp bar
                float frac = Mathf.Clamp01(v.Hp / Rules.PlayerMaxHp);
                var bar = new Rect(gx - 40, gy - 6, 80, 7);
                DrawRect(bar, new Color(0, 0, 0, 0.6f));
                DrawRect(new Rect(bar.x + 1, bar.y + 1, (bar.width - 2) * frac, bar.height - 2),
                    Color.Lerp(new Color(0.95f, 0.3f, 0.25f), new Color(0.35f, 0.95f, 0.4f), frac));
            }
        }

        /* ================= touch controls ================= */

        // One neutral grey surface for every touch button (v1.23). The
        // cluster used to be colour-coded per action (red fire, blue jump,
        // yellow reload, green swap, pink medkit, cyan ability) and read as a
        // rainbow over the map. Every button now shares the same grey;
        // state is carried by opacity alone:
        //   TouchFill    idle
        //   TouchFillOn  active (aim locked, ability running, scoreboard up,
        //                reviving, driving, FPP on)
        //   TouchFillCd  cooling down (ability timer)
        //   TouchFillOff unavailable (no grenades / medkits left)
        // The base grey is a slate tone, dark enough to read as a disc over
        // sunlit concrete and light enough to hold the white icon on a dark
        // wall — a lighter grey vanished into the pavement.
        private static readonly Color TouchFill = new Color(0.40f, 0.43f, 0.47f, 0.58f);
        private static readonly Color TouchFillOn = new Color(0.56f, 0.60f, 0.64f, 0.74f);
        private static readonly Color TouchFillOff = new Color(0.38f, 0.41f, 0.45f, 0.26f);
        private static readonly Color TouchFillCd = new Color(0.38f, 0.41f, 0.45f, 0.36f);
        private static readonly Color TouchIconOn = new Color(1f, 1f, 1f, 1f);

        private void DrawTouchControls(float w, float h)
        {
            var iconCol = new Color(1f, 1f, 1f, 0.9f);
            var iconDim = new Color(1f, 1f, 1f, 0.42f);

            // Movement stick
            Vector2 origin = InputManager.MoveActive
                ? InputManager.MoveOriginGui
                : new Vector2(w * 0.15f, h * 0.72f);
            Vector2 knob = InputManager.MoveActive
                ? InputManager.MoveKnobGui
                : origin;
            DrawCircle(origin, HudLayout.MoveRadius, InputManager.MoveActive
                ? new Color(1f, 1f, 1f, 0.22f) : new Color(1f, 1f, 1f, 0.12f));
            DrawCircle(knob, HudLayout.MoveRadius * 0.42f, new Color(1f, 1f, 1f, 0.35f));

            DrawIconButton(HudLayout.FirePos, HudLayout.FireR, Icons.Kind.Fire,
                TouchFill, iconCol);
            DrawIconButton(HudLayout.JumpPos, HudLayout.JumpR, Icons.Kind.Jump,
                TouchFill, iconCol);
            DrawIconButton(HudLayout.ReloadPos, HudLayout.ReloadR, Icons.Kind.Reload,
                TouchFill, iconCol);
            DrawIconButton(HudLayout.SwitchPos, HudLayout.SwitchR, Icons.Kind.Swap,
                TouchFill, iconCol);

            var local = _gm.Local;
            int nades = local != null ? local.DisplayGrenades : 0;
            int kits = local != null ? local.DisplayMedkits : 0;
            DrawIconButton(HudLayout.GrenadePos, HudLayout.GrenadeR,
                Icons.Kind.Grenade,
                nades > 0 ? TouchFill : TouchFillOff,
                nades > 0 ? iconCol : iconDim,
                nades > 0 ? nades.ToString() : null);
            DrawIconButton(HudLayout.MedkitPos, HudLayout.MedkitR,
                Icons.Kind.Medkit,
                kits > 0 ? TouchFill : TouchFillOff,
                kits > 0 ? iconCol : iconDim,
                kits > 0 ? kits.ToString() : null);

            // Class ability — bolt icon; the cooldown seconds take the icon's
            // place while it recharges, so the button is never a plain blob.
            float abCd = local != null ? local.DisplayAbilityCd : 0f;
            bool abOn = local != null && local.DisplayAbilityT > 0f;
            Color abFill = abOn ? TouchFillOn : abCd > 0f ? TouchFillCd : TouchFill;
            if (abCd > 0f)
                DrawCircleButton(HudLayout.AbilityPos, HudLayout.AbilityR,
                    Mathf.CeilToInt(abCd).ToString(), abFill, iconDim);
            else
                DrawIconButton(HudLayout.AbilityPos, HudLayout.AbilityR,
                    Icons.Kind.Ability, abFill, abOn ? TouchIconOn : iconCol);

            // ADS toggle — brightens while the aim is locked on.
            bool aiming = local != null && local.Aiming;
            DrawIconButton(HudLayout.AimPos, HudLayout.AimR, Icons.Kind.Aim,
                aiming ? TouchFillOn : TouchFill,
                aiming ? TouchIconOn : iconCol);

            // Scoreboard toggle — top of the right cluster.
            DrawIconButton(HudLayout.ScorePos, HudLayout.ScoreR, Icons.Kind.Score,
                InputManager.ScoreToggle ? TouchFillOn : TouchFill,
                InputManager.ScoreToggle ? TouchIconOn : iconCol);

            // Pause + view toggle (top-right by default, fully movable).
            // Drawn by DrawTopIcons for every input scheme.

            // Contextual REVIVE button — only while a teammate needs pickup
            // (or while I'm channeling, so the stop action stays reachable).
            bool reviving = local != null && local.DisplayReviveTargetId >= 0;
            if (reviving || _gm.ReviveTargetHint >= 0)
                DrawIconButton(HudLayout.RevivePos, HudLayout.ReviveR,
                    Icons.Kind.Revive,
                    reviving ? TouchFillOn : TouchFill,
                    reviving ? TouchIconOn : iconCol);

            // Contextual ENTER/EXIT button — mountable hull nearby, or exit
            // while driving.
            bool driving = _gm.DrivingVehicle >= 0;
            if (driving || _gm.EnterHintVehicle >= 0)
                DrawIconButton(HudLayout.EnterPos, HudLayout.EnterR,
                    Icons.Kind.Enter,
                    driving ? TouchFillOn : TouchFill,
                    driving ? TouchIconOn : iconCol);
        }

        /// <summary>Pause + TPP/FPP icons. On phones these are ordinary
        /// HudConfig controls (move/resize in the editor, taps hit-tested in
        /// InputManager); on desktop the same positions are shown and the
        /// keyboard (ESC / V) does the work.</summary>
        private void DrawTopIcons()
        {
            DrawIconButton(HudLayout.PausePos, HudLayout.PauseR, Icons.Kind.Pause,
                TouchFill, new Color(1f, 1f, 1f, 0.9f));
            DrawIconButton(HudLayout.FppPos, HudLayout.FppR, Icons.Kind.View,
                _gm.Fpp ? TouchFillOn : TouchFill,
                _gm.Fpp ? TouchIconOn : new Color(1f, 1f, 1f, 0.9f));
        }

        /// <summary>Circular button with a procedural icon (no text).</summary>
        private void DrawIconButton(Vector2 c, float r, Icons.Kind icon,
            Color fill, Color iconColor, string badge = null)
        {
            DrawCircle(c, r, fill);
            var tex = Icons.Get(icon);
            if (tex != null)
            {
                var old = GUI.color;
                GUI.color = iconColor;
                float s = r * 1.02f;
                GUI.DrawTexture(new Rect(c.x - s * 0.5f, c.y - s * 0.5f, s, s),
                    tex, ScaleMode.ScaleToFit, true);
                GUI.color = old;
            }
            if (!string.IsNullOrEmpty(badge))
            {
                var st = new GUIStyle(_small);
                st.fontSize = Mathf.RoundToInt(r * 0.42f);
                st.alignment = TextAnchor.MiddleCenter;
                st.normal.textColor = iconColor;
                GUI.Label(new Rect(c.x + r * 0.30f, c.y + r * 0.24f,
                    r * 0.9f, r * 0.6f), badge, st);
            }
        }

        /// <summary>Circular button with a short text label (cooldowns, etc.).</summary>
        private void DrawCircleButton(Vector2 c, float r, string text, Color fill, Color textColor)
        {
            DrawCircle(c, r, fill);
            var st = new GUIStyle(_small);
            st.fontSize = Mathf.RoundToInt(r * 0.42f);
            st.alignment = TextAnchor.MiddleCenter;
            st.normal.textColor = textColor;
            GUI.Label(new Rect(c.x - r, c.y - r * 0.55f, r * 2, r), text, st);
        }

        /* ================= minimap ================= */

        private void DrawMinimap(Rect r)
        {
            if (Time.time >= _mapNextUpdate)
            {
                _mapNextUpdate = Time.time + 0.2f;
                UpdateMinimap();
            }
            DrawPanel(r, 0.6f);
            GUI.DrawTexture(new Rect(r.x + 3, r.y + 3, r.width - 6, r.height - 6), _mapTex);

            var st = new GUIStyle(_small);
            st.fontSize = 15;
            st.normal.textColor = new Color(1f, 1f, 1f, 0.7f);
            GUI.Label(new Rect(r.x + 6, r.y + r.height - 22, 60, 18), "N", st);

            // Killstreak UAV: seconds of team intel left (v1.20).
            var sim = _gm.Sim;
            if (sim != null && _gm.Local != null && _gm.State == GameState.Playing
                && sim.UavActive(_gm.Local.Team))
            {
                float left = _gm.Local.Team == Team.Alpha ? sim.UavA : sim.UavB;
                var us = new GUIStyle(_small);
                us.fontSize = 13;
                us.alignment = TextAnchor.MiddleRight;
                us.normal.textColor = new Color(0.45f, 0.95f, 1f);
                GUI.Label(new Rect(r.x + r.width - 66, r.y + 4, 60, 18),
                    "UAV " + Mathf.CeilToInt(left), us);
            }
        }

        /// <summary>Buy-station menu: five fixed offers as rows under the
        /// minimap. Keys 1-5 on desktop, tappable rows on touch (the rows
        /// are hit-tested in InputManager, so they're plain labels here).
        /// Unaffordable offers dim instead of disappearing.</summary>
        private void DrawBuyMenu()
        {
            if (_gm.BuyStationHint < 0 || _gm.State != GameState.Playing) return;
            var local = _gm.Local;
            if (local == null || !local.Alive || local.DisplayDowned) return;

            var panel = new Rect(HudLayout.BuyPanelX - 6f, HudLayout.BuyPanelY - 30f,
                HudLayout.BuyRowW + 12f,
                30f + Rules.BuyOffers.Length * (HudLayout.BuyRowH + HudLayout.BuyRowGap) + 4f);
            DrawRect(panel, new Color(0f, 0f, 0f, 0.55f));

            var head = new GUIStyle(_small);
            head.fontSize = 16;
            head.normal.textColor = new Color(0.3f, 0.95f, 0.85f);
            GUI.Label(new Rect(panel.x + 8f, panel.y + 5f, panel.width - 16f, 22f),
                "BUY STATION    $" + local.DisplayCredits, head);

            var nameSt = new GUIStyle(_small);
            nameSt.fontSize = 16;
            var costSt = new GUIStyle(_small);
            costSt.fontSize = 16;
            costSt.alignment = TextAnchor.MiddleRight;

            for (int i = 0; i < Rules.BuyOffers.Length; i++)
            {
                var offer = Rules.BuyOffers[i];
                var r = HudLayout.BuyRowRect(i);
                bool afford = local.DisplayCredits >= offer.Cost;
                DrawRect(r, afford ? new Color(1f, 1f, 1f, 0.10f)
                                   : new Color(1f, 1f, 1f, 0.04f));
                string key = InputManager.TouchMode ? "" : (i + 1) + "   ";
                nameSt.normal.textColor = afford ? Color.white
                                                 : new Color(1f, 1f, 1f, 0.35f);
                costSt.normal.textColor = afford ? new Color(1f, 0.85f, 0.25f)
                                                 : new Color(1f, 1f, 1f, 0.3f);
                GUI.Label(new Rect(r.x + 8f, r.y + 4f, r.width - 74f, r.height - 8f),
                    key + offer.Name, nameSt);
                GUI.Label(new Rect(r.x + r.width - 66f, r.y + 4f, 58f, r.height - 8f),
                    "$" + offer.Cost, costSt);
            }
        }

        private void UpdateMinimap()
        {
            if (_mapBase == null)
            {
                _mapTex = new Texture2D(MapRes, MapRes, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                };
                _mapBase = new Color32[MapRes * MapRes];
                BuildBaseMap();
            }

            var px = (Color32[])_mapBase.Clone();

            var z = _gm.Sim?.Zone;
            float half = Rules.MapHalfSize + 4f;

            // Zone: fill outside with translucent red, ring in white. Only the
            // battle royale has a zone; the score modes stay clean.
            bool showZone = _gm.Sim == null || _gm.Sim.Mode == MatchMode.Royale;
            if (z != null && showZone && _gm.State != GameState.Playing)
            { /* lobby: no zone */ }
            if (z != null && showZone && (_gm.State == GameState.Playing || _gm.State == GameState.Countdown))
            {
                float zcx = WorldToMap(z.CenterX, half);
                float zcz = WorldToMap(z.CenterZ, half);
                float zr = z.Radius / (half * 2f) * MapRes;
                float r2 = zr * zr;
                float ring = 2.2f;
                for (int y = 0; y < MapRes; y++)
                {
                    for (int x = 0; x < MapRes; x++)
                    {
                        float dx = x - zcx, dy = y - zcz;
                        float d2 = dx * dx + dy * dy;
                        int i = y * MapRes + x;
                        if (d2 > r2)
                        {
                            var c = px[i];
                            px[i] = new Color32(c.r, (byte)(c.g * 0.6f), (byte)(c.b * 0.6f), c.a);
                        }
                        else if (d2 > (zr - ring) * (zr - ring))
                        {
                            px[i] = new Color32(255, 255, 255, 230);
                        }
                    }
                }
            }

            // Pickups
            if (_gm.Sim != null)
            {
                foreach (var pk in _gm.Sim.Pickups)
                {
                    if (!pk.Active && !pk.Falling) continue;
                    DrawDot(px, pk.X, pk.Z, half, (Color32)GameManager.LootColor(pk), 2);
                }

                // Buy stations — fixed shops (cyan).
                foreach (var st in _gm.Sim.Stations)
                    DrawDot(px, st.X, st.Z, half, new Color32(60, 240, 220, 255), 3);

                // Domination flags — A/B/C painted in the owner's colour.
                if (_gm.Sim.Mode == MatchMode.Domination)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var fp = _gm.Sim.Points[i];
                        float fx = fp.X, fz = fp.Z;
                        byte owner = _gm.DomOwner[i];
                        Color32 c = owner == 0 ? new Color32(70, 140, 255, 255)
                                  : owner == 1 ? new Color32(255, 80, 70, 255)
                                  : new Color32(210, 212, 220, 255);
                        DrawDot(px, fx, fz, half, new Color32(20, 22, 26, 255), 7);
                        DrawDot(px, fx, fz, half, c, 5);
                        DrawDot(px, fx, fz, half, new Color32(255, 255, 255, 255), 1);
                    }
                }

                // Scout REVEAL: while a friendly scout's ability is active,
                // enemies within range of that scout ping on my minimap.
                // Killstreak UAV (v1.20) is a team-wide full-map reveal.
                var myTeam = _gm.Local != null ? _gm.Local.Team : Team.Alpha;
                bool uav = _gm.Sim.UavActive(myTeam);
                Vector3 scoutPos = default;
                bool haveScout = false;
                if (_gm.Local != null && _gm.Local.Alive
                    && _gm.Local.Team == myTeam
                    && _gm.Local.DisplayClass == (byte)PlayerClass.Scout
                    && _gm.Local.DisplayAbilityT > 0f)
                {
                    scoutPos = _gm.Local.transform.position;
                    haveScout = true;
                }
                if (!haveScout)
                {
                    foreach (var sc in _gm.Remotes.Values)
                    {
                        if (sc == null || !sc.Alive) continue;
                        if (sc.ClassId != (byte)PlayerClass.Scout || sc.AbilityT <= 0f) continue;
                        if (sc.Team != myTeam) continue; // only my scout helps me
                        scoutPos = sc.transform.position;
                        haveScout = true;
                        break;
                    }
                }
                if (haveScout || uav)
                {
                    foreach (var e in _gm.Remotes.Values)
                    {
                        if (e == null || !e.Alive || e.Team == myTeam) continue;
                        float ex = e.transform.position.x - scoutPos.x;
                        float ez = e.transform.position.z - scoutPos.z;
                        if (!uav && ex * ex + ez * ez > Rules.RevealRangeSq) continue;
                        DrawDot(px, e.transform.position.x, e.transform.position.z,
                            half, new Color32(255, 70, 60, 255), 3);
                    }
                }
            }

            // Players
            foreach (var v in _gm.Remotes.Values)
                if (v.Alive)
                    DrawDot(px, v.transform.position.x, v.transform.position.z, half,
                        v.Team == Team.Alpha ? new Color32(80, 150, 255, 255)
                                             : new Color32(255, 90, 80, 255), 3);
            if (_gm.Local != null && _gm.Local.Alive)
                DrawDot(px, _gm.Local.transform.position.x, _gm.Local.transform.position.z, half,
                    new Color32(255, 255, 255, 255), 3);

            _mapTex.SetPixels32(px);
            _mapTex.Apply(false);
        }

        private static float WorldToMap(float v, float half) =>
            (v + half) / (half * 2f) * MapRes;

        private void DrawDot(Color32[] px, float wx, float wz, float half, Color32 col, int radius)
        {
            int cx = Mathf.RoundToInt(WorldToMap(wx, half));
            int cy = Mathf.RoundToInt(WorldToMap(wz, half));
            for (int y = cy - radius; y <= cy + radius; y++)
            {
                if (y < 0 || y >= MapRes) continue;
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    if (x < 0 || x >= MapRes) continue;
                    px[y * MapRes + x] = col;
                }
            }
        }

        private void BuildBaseMap()
        {
            var ground = new Color32(58, 76, 54, 255);
            var wall = new Color32(120, 126, 136, 255);
            float half = Rules.MapHalfSize + 4f;

            for (int i = 0; i < _mapBase.Length; i++) _mapBase[i] = ground;

            foreach (var o in WorldBuilder.Obstacles)
            {
                int x0 = Mathf.RoundToInt(WorldToMap(o.xMin, half));
                int x1 = Mathf.RoundToInt(WorldToMap(o.xMax, half));
                int y0 = Mathf.RoundToInt(WorldToMap(o.yMin, half));
                int y1 = Mathf.RoundToInt(WorldToMap(o.yMax, half));
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(MapRes, y1); y++)
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(MapRes, x1); x++)
                        _mapBase[y * MapRes + x] = wall;
            }

            // border
            for (int i = 0; i < MapRes; i++)
            {
                _mapBase[i] = new Color32(90, 96, 106, 255);
                _mapBase[(MapRes - 1) * MapRes + i] = new Color32(90, 96, 106, 255);
                _mapBase[i * MapRes] = new Color32(90, 96, 106, 255);
                _mapBase[i * MapRes + MapRes - 1] = new Color32(90, 96, 106, 255);
            }
        }

        /* ================= primitives ================= */

        private void EnsureTextures()
        {
            if (_white == null)
            {
                _white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
            }
            if (_circle == null)
            {
                const int s = 64;
                _circle = new Texture2D(s, s, TextureFormat.RGBA32, false);
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = x - (s - 1) * 0.5f, dy = y - (s - 1) * 0.5f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / (s * 0.5f);
                        float a = Mathf.Clamp01((1f - d) * 4f); // soft edge
                        _circle.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                _circle.Apply();
            }
            if (_vig == null)
            {
                // Radial vignette: transparent centre, dark corners — a cheap
                // "lens" that ties the frame together like a console shooter.
                // Kept gentle: on a wide phone a strong rectangle of darkness
                // reads as a black border rather than a lens.
                const int vs = 128;
                _vig = new Texture2D(vs, vs, TextureFormat.RGBA32, false);
                for (int y = 0; y < vs; y++)
                    for (int x = 0; x < vs; x++)
                    {
                        float dx = (x - (vs - 1) * 0.5f) / (vs * 0.5f);
                        float dy = (y - (vs - 1) * 0.5f) / (vs * 0.5f);
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01((d - 0.70f) / 0.30f);
                        a = a * a * 0.30f;
                        _vig.SetPixel(x, y, new Color(0.02f, 0.02f, 0.04f, a));
                    }
                _vig.Apply();
            }
            if (_btnBg == null) _btnBg = MakeFlat(new Color(0.07f, 0.09f, 0.13f, 0.92f));
            if (_btnBgHover == null) _btnBgHover = MakeFlat(new Color(0.13f, 0.17f, 0.24f, 0.96f));
            if (_btnBgActive == null) _btnBgActive = MakeFlat(new Color(0.04f, 0.05f, 0.08f, 0.96f));
            if (_scope == null)
            {
                // Round scope window: transparent lens, opaque black
                // surround, thin white cross with a centre gap.
                const int s = 128;
                _scope = new Texture2D(s, s, TextureFormat.RGBA32, false);
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = (x - (s - 1) * 0.5f) / (s * 0.5f);
                        float dy = (y - (s - 1) * 0.5f) / (s * 0.5f);
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01((d - 0.78f) * 6f);
                        bool line = (Mathf.Abs(dx) < 0.015f || Mathf.Abs(dy) < 0.015f)
                                    && d > 0.10f && d < 0.76f;
                        _scope.SetPixel(x, y, line
                            ? new Color(1f, 1f, 1f, 0.9f)
                            : new Color(0f, 0f, 0f, a));
                    }
                _scope.Apply();
            }
        }

        private static Texture2D MakeFlat(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void BuildStylesIfNeeded()
        {
            if (_title != null) return;

            _title = new GUIStyle(GUI.skin.label)
            {
                fontSize = 72,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
            };
            _title.normal.textColor = new Color(1f, 0.93f, 0.45f);

            _h1 = new GUIStyle(GUI.skin.label)
            {
                fontSize = 34,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
            };
            _h1.normal.textColor = Color.white;

            _label = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleLeft };
            _label.normal.textColor = Color.white;

            _small = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            _small.normal.textColor = new Color(1f, 1f, 1f, 0.85f);

            _center = new GUIStyle(_small);

            _btn = new GUIStyle(GUI.skin.button) { fontSize = 24, fontStyle = FontStyle.Bold };
            _btnBig = new GUIStyle(GUI.skin.button) { fontSize = 26, fontStyle = FontStyle.Bold };
            _btnMode = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
            _btnKit = new GUIStyle(GUI.skin.button) { fontSize = 20, fontStyle = FontStyle.Bold };
            // Map-editor chips are short but plentiful: a smaller face with
            // tighter padding so UNDO/REDO/IMPORT never clip inside a 94 px
            // slot on a phone-width canvas.
            _btnMap = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold };

            // Dark glass buttons instead of the stock light-grey skin ones.
            foreach (var s in new[] { _btn, _btnBig, _btnMode, _btnKit, _btnMap })
            {
                s.normal.background = _btnBg;
                s.normal.textColor = Color.white;
                s.hover.background = _btnBgHover;
                s.hover.textColor = new Color(1f, 0.85f, 0.4f);
                s.active.background = _btnBgActive;
                s.active.textColor = new Color(1f, 0.72f, 0.18f);
                s.focused.background = _btnBgHover;
                s.focused.textColor = Color.white;
                s.padding = new RectOffset(14, 14, 8, 8);
            }
            _btnMap.padding = new RectOffset(6, 6, 6, 6);
        }

        private GUIStyle BadLabel()
        {
            var s = new GUIStyle(_center);
            s.normal.textColor = new Color(1f, 0.45f, 0.4f);
            return s;
        }

        private bool Button(Rect r, string text, GUIStyle style)
        {
            return GUI.Button(r, text, style);
        }

        private void DrawRect(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        /// <summary>Near-black glass panel with a thin amber edge — the
        /// frame every combat readout sits in (CODM-style).</summary>
        private void DrawPanel(Rect r, float alpha = 0.55f)
        {
            DrawRect(r, new Color(0.03f, 0.04f, 0.06f, alpha));
            DrawRect(new Rect(r.x, r.y, r.width, 1.5f),
                new Color(Accent.r, Accent.g, Accent.b, 0.6f));
            DrawRect(new Rect(r.x, r.yMax - 1.5f, r.width, 1.5f),
                new Color(Accent.r, Accent.g, Accent.b, 0.3f));
        }

        private void DrawCircle(Vector2 c, float radius, Color col)
        {
            var old = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(new Rect(c.x - radius, c.y - radius, radius * 2f, radius * 2f), _circle);
            GUI.color = old;
        }

        private void Dim(float alpha)
        {
            // A dim is a full-screen effect: draw it in physical pixels so a
            // phone's safe-area inset (notch, cutout, rounded corner) can never
            // leave an undimmed strip along an edge.
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            DrawRect(new Rect(0f, 0f, Screen.width, Screen.height),
                new Color(0f, 0f, 0.04f, alpha));
            GUI.matrix = prev;
        }

        /// <summary>Full-screen tint/overlay in physical pixels, so it covers
        /// the whole display rather than only the safe canvas.</summary>
        private void DrawOverlay(Color c)
        {
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), c);
            GUI.matrix = prev;
        }
    }
}
