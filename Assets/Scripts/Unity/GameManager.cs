using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using LastRing.Core;
using LastRing.Unity.Net;

namespace LastRing.Unity
{
    public enum AppMode { Menu, Host, Client }

    /// <summary>Central orchestrator: menus, hosting, joining, the local player,
    /// remote players, firing, pickups, and all event routing. The actual match
    /// rules live in LastRing.Core (unit-tested), the sockets in Net/.</summary>
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager I;

        [Header("Mode")]
        public AppMode Mode = AppMode.Menu;
        public string Status = "";
        public string ManualIp = "";

        // Online play through the relay server (v1.22). The host still runs
        // the authoritative sim; the relay only forwards bytes so nobody has
        // to open a router port. LAN play (discovery / join by IP) is untouched.
        public string RelayAddr = "";     // "host:port", default port 47779
        public string JoinCode = "";      // room code typed by a joiner
        public bool OnlineHost;
        public string OnlineCode = "";    // room code the host registered
        private bool _joinViaRelay;
        private string _relayJoinHost = "";
        private int _relayJoinPort = LastRing.Unity.Net.RelayProtocol.DefaultPort;
        private string _relayJoinCode = "";
        private string _relayHostH = "";
        private int _relayPortH = LastRing.Unity.Net.RelayProtocol.DefaultPort;
        public string PlayerName;
        public bool Paused;

        [Header("Session")]
        public MatchSim Sim;
        public HostServer Server;
        public ClientNet Net;
        public int MyId = -1;
        public Team MyTeam;
        public GameState State = GameState.Lobby;
        public float StateTimer;
        public float MatchTime;
        public bool Solo;

        /// <summary>Solo-practice bots. Null outside a solo match.</summary>
        public BotDirector Bots;

        /// <summary>Lobby selection: ruleset and arena the host will start.
        /// Persisted so a playtest keeps the last choice.</summary>
        public MatchMode ModeSel = MatchMode.Royale;
        public MapId MapSel = MapId.Crossroads;

        /// <summary>Live Domination state mirrored for the HUD. The host
        /// refreshes these from the sim; clients from each snapshot.</summary>
        public readonly byte[] DomOwner = { 255, 255, 255 };
        public readonly byte[] DomProgress = new byte[3];
        public readonly byte[] DomCapturing = { 255, 255, 255 };
        public int DomScoreA, DomScoreB;

        /// <summary>The local player's Gun Game ladder step (0-based).</summary>
        public int GunTier;

        [Header("Players")]
        public LocalPlayer Local;
        public readonly Dictionary<int, PlayerVisual> Remotes = new Dictionary<int, PlayerVisual>();

        [Header("Presentation")]
        public string BannerText = "";
        public float BannerUntil;
        public float DamageFlash;
        float _flashSeen;   // rising edge of DamageFlash → phone haptic
        public float Hitmarker;

        /// <summary>World yaw (degrees) toward the last attacker and the time
        /// left on the HUD's damage-direction wedge. -999 = none.</summary>
        public float DamageFromYaw = -999f;
        public float DamageFromT;

        /// <summary>Visual recoil: degrees of upward camera kick built up by
        /// firing, held while the trigger is hot, eased out afterwards.</summary>
        float _recoil;
        float _recoilHold;
        float _recoilYaw;   // small horizontal sway that rides with the kick
        float _gunKick = 0f; // 0..1 weapon-model shove; decays every frame

        /// <summary>Extra cone opened by sustained fire, in degrees. Grows per
        /// shot and decays between shots, so tapping is accurate and holding
        /// the trigger walks the pattern wide. The crosshair reads it.</summary>
        float _bloom;
        public float SpreadBloom => _bloom;
        public int CountdownSec = -1;

        // Progression is banked exactly once per match, from the game loop,
        // so a results screen that is opened twice cannot double-award.
        private bool _progressAwarded;
        public readonly List<KeyValuePair<float, string>> KillFeed = new List<KeyValuePair<float, string>>();
        public string HostIp = "";

        /// <summary>Cached for the discovery beacon thread (read off-thread —
        /// must never touch collections directly).</summary>
        public volatile int HostPlayerCount;

        // internals
        private Transform _playersRoot;
        private Transform _pickupRoot;
        private Transform _vehicleRoot;
        private CameraRig _rig;
        private readonly Dictionary<int, GameObject> _pickupVisuals = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, GameObject> _chuteVisuals = new Dictionary<int, GameObject>();
        private readonly List<GameObject> _stationVisuals = new List<GameObject>();
        private float _orbit;
        private float _stateAcc, _pingAcc;
        private int _pingSeq;
        /// <summary>Smoothed round-trip to the host in milliseconds; -1 on
        /// the host itself or before the first Pong. Shown on the scoreboard
        /// so a laggy phone on the LAN is visible instead of mysterious.</summary>
        public int PingMs = -1;
        private float _pingSentAt = -1f;
        private int _pingSentSeq = -1;
        private int _lastCountdown = -1;
        private uint _seed;

        /* -------- vehicles (Phase C1) -------- */

        /// <summary>Rendered pose of one hull, smoothed toward the latest
        /// host/snapshot target so 20 Hz updates still drive smoothly.</summary>
        private sealed class VehView
        {
            public Vector3 Pos;
            public float Yaw, Speed, Hp;
            public bool Active;
            public Vector3 TargetPos;
            public float TargetYaw, TargetSpeed, TargetHp;
            public bool TargetActive;
            public bool Seeded;
        }

        private readonly Dictionary<int, VehicleVisual> _vehicleVisuals =
            new Dictionary<int, VehicleVisual>();
        private readonly Dictionary<int, VehView> _vehViews =
            new Dictionary<int, VehView>();
        private readonly List<Proto.SnapVehicle> _snapVehicles =
            new List<Proto.SnapVehicle>();

        /// <summary>Hull the local player can mount right now (-1 = none).</summary>
        public int EnterHintVehicle = -1;
        /// <summary>Hull the local player is riding (-1 = on foot).</summary>
        public int DrivingVehicle = -1;
        /// <summary>Live readouts for the driving HUD.</summary>
        public float LocalVehicleSpeed;
        public float LocalVehicleHp = Rules.VehicleHp;
        private int _prevDrivingVehicle = -1;
        private int _localVehicleId = -1;      // client: from own snapshot row
        private Vector3 _localSnapPos;
        private float _vehInputAcc;

        /// <summary>First-person view (TPP/FPP toggle: V key on desktop, the
        /// FPP button top-right on touch). Persisted so a phone remembers.</summary>
        public bool Fpp;
        private Transform _fpView;   // first-person arms + gun, parented to the camera

        /// <summary>Per-player scoreboard stats. Fed by sim events on the
        /// host and by the matching network events on clients, so the
        /// scoreboard and results screen show the same numbers everywhere.</summary>
        public struct PStat { public int Kills, Deaths; public float Dmg; }
        public readonly Dictionary<int, PStat> Stats = new Dictionary<int, PStat>();

        /// <summary>Center-screen "ELIMINATED &lt;name&gt;" popup timer.</summary>
        public string ElimName = "";
        public float ElimTimer;

        public PStat StatOf(int id)
        {
            Stats.TryGetValue(id, out var s);
            return s;
        }

        public void AddDamage(int attackerId, float amount)
        {
            if (attackerId < 0) return;
            var s = StatOf(attackerId);
            s.Dmg += amount;
            Stats[attackerId] = s;
        }

        public void AddKill(int victimId, int killerId)
        {
            var v = StatOf(victimId);
            v.Deaths++;
            Stats[victimId] = v;
            if (killerId >= 0)
            {
                var k = StatOf(killerId);
                k.Kills++;
                Stats[killerId] = k;
            }
        }

        /// <summary>Record who hit us and from where, so the HUD can arc a red
        /// wedge toward the attacker (PUBGM-style damage direction). Called
        /// from every local-damage path with a known attacker; zone ticks
        /// pass -1 and leave the wedge alone.</summary>
        private void MarkDamageFrom(int attackerId)
        {
            if (attackerId < 0 || attackerId == MyId || Local == null) return;
            if (Remotes.TryGetValue(attackerId, out var v))
                MarkDamageFrom(v.transform.position);
        }

        private void MarkDamageFrom(Vector3 src)
        {
            if (Local == null) return;
            Vector3 me = Local.transform.position;
            float dx = src.x - me.x, dz = src.z - me.z;
            if (dx * dx + dz * dz < 0.04f) return;
            DamageFromYaw = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            DamageFromT = 1.6f;
        }

        public void SetElim(string name)
        {
            ElimName = name;
            ElimTimer = 2.6f;
        }

        /// <summary>Host-only, called by the results screen: reset the match
        /// to the lobby and queue an instant restart for the next tick.</summary>
        public bool PlayAgainQueued;

        public void PlayAgain()
        {
            if (Mode != AppMode.Host || Sim == null) return;
            Sim.ReturnToLobby();
            PlayAgainQueued = true;
            Sfx.Play("click");
        }

        /* ================================================================
         *  Lifecycle
         * ================================================================ */

        private void Awake()
        {
            I = this;
            // Match the panel instead of a hard 60: a 120 Hz phone should
            // actually render 120. Settings.Load() (below) applies the
            // player's own cap, which defaults to "match the display".
            Application.targetFrameRate = Settings.RefreshRate();
            // vSync off is what makes targetFrameRate the real cap; it must be
            // set before the first display-mode request or Android keeps the
            // panel at 60 Hz.
            QualitySettings.vSyncCount = 0;
            Settings.ApplyFrameRate();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            // A PC test rig runs host and client side by side; without this
            // the unfocused window freezes (no Update, no reconnect timer).
            // Phones are always foreground, so this only affects the PC build.
            Application.runInBackground = true;
            InputManager.TouchMode = Application.isMobilePlatform;
            Fpp = PlayerPrefs.GetInt("fpp", 0) == 1;
            ModeSel = (MatchMode)Mathf.Clamp(PlayerPrefs.GetInt("lobby.mode", 0), 0, 3);
            MapSel = (MapId)Mathf.Clamp(PlayerPrefs.GetInt("lobby.map", 0), 0,
                WorldBuilder.MapCount - 1);
            PlayerName = "Player" + UnityEngine.Random.Range(100, 999);

            // Player-authored cover is per-arena, so the menu's selected map
            // decides which saved layout is live.
            MapStore.Load((int)MapSel);

            Sfx.Init(gameObject);
            Tracers.Init(transform);

            // Unity 6 deprecated Physics.autoSyncTransforms — there is no
            // auto-sync anymore, so runtime-created colliders only reach the
            // physics world through an explicit sync. Without it the map
            // renders perfectly while every ground query finds nothing —
            // the device sink loop. PhysProbe below then PROVES the sync
            // worked (and force-registers if it didn't).
            try
            {
                WorldBuilder.Build(MapSel);
            }
            catch (System.Exception e)
            {
                // A half-built map still renders; record exactly what broke
                // so the device diag log can explain a partial arena.
                BuildErr = e.GetType().Name + ": " + e.Message;
            }
            Physics.SyncTransforms();
            PhysProbe();

            _playersRoot = new GameObject("Players").transform;
            _pickupRoot = new GameObject("Pickups").transform;
            _vehicleRoot = new GameObject("Vehicles").transform;

            SetupCameraAndLight();
            Settings.Load();          // user options override the rig defaults
            RelayAddr = PlayerPrefs.GetString("set.relay", "");
            JoinCode = PlayerPrefs.GetString("set.joincode", "");
            ZoneRenderer.Create(transform);
            Discovery.StartListening();

            // Skybox-driven ambient: the sky colours every surface softly
            // (PUBGM/CODM look) instead of a flat grey fill. 1.42 rather
            // than 1.0 keeps shadow-side surfaces legible without washing
            // the sunlit ones out — it is also how the operator stays
            // visible when the sun is behind them: ambient is free (the
            // base pass already computes it), where a second directional
            // light costs a whole extra ForwardAdd pass over the scene.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1.42f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.0045f;
            RenderSettings.fogColor = new Color(0.66f, 0.76f, 0.88f);

            Status = "";
        }

        /// <summary>Android drops the display mode back to 60 Hz when the app
        /// is backgrounded, so the requested rate is re-sent on resume. On
        /// desktop this only re-sets targetFrameRate, which is harmless.</summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus) Settings.ApplyFrameRate(force: true);
        }

        private void SetupCameraAndLight()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 400f;

            // Procedural sky (gradient + sun disc) instead of a flat colour —
            // the single biggest "real game" upgrade. Fx.Sky ships the
            // shader through Resources so it survives player builds.
            var skyMat = Fx.Sky();
            if (skyMat != null)
            {
                skyMat.SetFloat("_SunSize", 0.035f);
                skyMat.SetFloat("_SunSizeConvergence", 3.5f);
                skyMat.SetFloat("_AtmosphereThickness", 1.15f);
                skyMat.SetFloat("_Exposure", 1.16f);
                skyMat.SetColor("_SkyTint", new Color(0.55f, 0.66f, 0.82f));
                skyMat.SetColor("_GroundColor", new Color(0.36f, 0.40f, 0.34f));
                RenderSettings.skybox = skyMat;
                cam.clearFlags = CameraClearFlags.Skybox;
            }
            else
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.66f, 0.76f, 0.88f);
            }
            _rig = cam.GetComponent<CameraRig>();
            if (_rig == null) _rig = cam.gameObject.AddComponent<CameraRig>();

            // Mobile graphics budget: soft shadows at a sane distance, 2x MSAA
            // on phones / 4x on desktop, uncapped (targetFrameRate owns it).
            // Shadow on/off and the MSAA level are user settings — the
            // Settings.Load() call right after this method applies them.
            QualitySettings.shadowDistance = Application.isMobilePlatform ? 70f : 110f;
            QualitySettings.shadowResolution = Application.isMobilePlatform
                ? ShadowResolution.Medium        // phones pay per texel
                : ShadowResolution.High;
            QualitySettings.vSyncCount = 0;

            if (FindFirstObjectByType<Light>() == null)
            {
                var sun = new GameObject("Sun");
                var light = sun.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.3f;
                light.color = new Color(1f, 0.955f, 0.88f);
                light.shadows = LightShadows.Soft;      // CODM-style soft contact shadows
                light.shadowStrength = 0.92f;
                light.shadowBias = 0.035f;
                light.shadowNormalBias = 0.35f;
                sun.transform.rotation = Quaternion.Euler(52f, -38f, 0f);
            }

            // NO second directional light here. A camera fill light was
            // added for the silhouette problem and removed after it cost
            // the frame rate: in the built-in forward renderer every extra
            // per-pixel light means one more additive pass over all
            // geometry — the whole scene drawn twice per frame — which
            // dropped the phone from ~120 fps to 40-60. The shadow side is
            // covered by the raised ambient above plus the emissive team
            // accents on the operator, neither of which costs a pass.
            // If the silhouette ever needs fixing again, do it in ambient
            // or in the character's material, never with a second light.
        }

        private void OnDestroy()
        {
            Server?.Stop();
            Net?.Close();
            Discovery.StopBeacon();
            Discovery.StopListening();
            if (I == this) I = null;
        }

        /* ================================================================
         *  Frame loop
         * ================================================================ */

        private void Update()
        {
            if (Mode == AppMode.Menu) Paused = false;

            // Android's back button (and Escape) exits the map maker first.
            if (Editing)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) CloseMapEditor();
                return;
            }
            // Escape backs out of the layout editor first, then toggles pause.
            if (Mode != AppMode.Menu && Input.GetKeyDown(KeyCode.Escape))
            {
                if (InputManager.HudEdit) InputManager.HudEdit = false;
                else Paused = !Paused;
            }
            if (!Paused) InputManager.HudEdit = false;
            InputManager.InputSuppressed = Paused;

            // Deferred physics re-check (see _physRecheck): one repair attempt
            // on the first live frame if the Awake probe couldn't see the map.
            if (!_physRecheck)
            {
                _physRecheck = true;
                if (PhysState != 0) PhysProbe();
            }

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            InputManager.Sample();

            // TPP/FPP view toggle (V key; the touch button calls ToggleFpp
            // directly from the HUD).
            if (InputManager.FppQueued)
            {
                InputManager.FppQueued = false;
                ToggleFpp();
            }

            // Pause from the touch HUD. Routed through InputManager (never an
            // IMGUI button): during play the desktop cursor lock pins IMGUI's
            // emulated mouse to the screen centre, so GUI.Button could never
            // receive a phone tap — that is why the pause/FPP buttons did
            // nothing on Android even after the v1.7 hit-test fix.
            if (InputManager.PauseQueued)
            {
                InputManager.PauseQueued = false;
                if (Mode != AppMode.Menu && State != GameState.Finished)
                    Paused = true;
            }

            // Pause-menu rows, hit-tested by InputManager for the same reason.
            if (InputManager.PauseChoice != 0)
            {
                int choice = InputManager.PauseChoice;
                InputManager.PauseChoice = 0;
                if (choice == 1)
                {
                    Paused = false;
                    InputManager.HudEdit = false;
                    Sfx.Play("click", 0.6f);
                }
                else if (choice == 2)
                {
                    HUD.I?.OpenSettings();
                    Sfx.Play("click", 0.6f);
                }
                else if (choice == 3)
                {
                    BackToMenu();
                }
                else if (choice == 4)
                {
                    InputManager.HudEdit = true;
                    InputManager.HudEditSelected = (int)HudCtrl.Fire;
                    Sfx.Play("click", 0.6f);
                }
            }

            // HUD layout editor toolbar (InputManager hit-tests the labels).
            if (InputManager.HudEditChoice != 0)
            {
                int c = InputManager.HudEditChoice;
                InputManager.HudEditChoice = 0;
                if (c == 1)
                {
                    InputManager.HudEdit = false;
                    HudConfig.Save();
                    Sfx.Play("click", 0.6f);
                }
                else if (c == 2)
                {
                    HudConfig.ResetAll();
                    InputManager.HudEditSelected = (int)HudCtrl.Fire;
                    Sfx.Play("click", 0.6f);
                }
                else if (c == 3 || c == 4)
                {
                    int sel = InputManager.HudEditSelected;
                    if (sel >= 0)
                    {
                        float d = c == 4 ? HudConfig.ScaleStep : -HudConfig.ScaleStep;
                        HudConfig.SetScale(sel, HudConfig.Scale(sel) + d);
                        HudConfig.Save();
                        Sfx.Play("click", 0.6f);
                    }
                }
            }

            if (ElimTimer > 0f) ElimTimer -= dt;

            // Sink-report instrumentation: F4 drops the character inside the
            // central platform (the old guaranteed trigger) and a 10 Hz Y
            // log records whatever happens next — fall, rescue, or loop.
            if (Input.GetKeyDown(KeyCode.F4) && Local != null)
                Local.Teleport(0f, 0f, 0f, Local.Yaw);

            // Art-inspection keys: F6 parks the player 8 m from the nearest
            // live hull, F7 from the nearest living enemy. Imported models are
            // only verifiable from a screenshot, and wandering to find one is
            // not a reliable test.
            if (Input.GetKeyDown(KeyCode.F6) && Local != null && Sim != null)
            {
                var best = (MatchSim.VehicleEntity)null;
                float bestD = float.MaxValue;
                var lp = Local.transform.position;
                foreach (var veh in Sim.Vehicles)
                {
                    float dx = veh.X - lp.x;
                    float dz = veh.Z - lp.z;
                    float d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = veh; }
                }
                if (best != null)
                {
                    float ox = lp.x - best.X;
                    float oz = lp.z - best.Z;
                    float len = Mathf.Sqrt(ox * ox + oz * oz);
                    if (len < 0.01f) { ox = 0f; oz = -1f; len = 1f; }
                    float px = best.X + ox / len * 8f;
                    float pz = best.Z + oz / len * 8f;
                    float yaw = Mathf.Atan2(best.X - px, best.Z - pz) * Mathf.Rad2Deg;
                    Local.Teleport(px, 0f, pz, yaw);
                }
            }

            if (Input.GetKeyDown(KeyCode.F7) && Local != null && Sim != null)
            {
                var lp = Local.transform.position;
                PlayerState best = null;
                float bestD = float.MaxValue;
                foreach (var p in Sim.Players)
                {
                    if (p == Server.Local || !p.Alive) continue;
                    float dx = p.X - lp.x, dz = p.Z - lp.z;
                    float d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = p; }
                }
                if (best != null)
                {
                    float dx = lp.x - best.X, dz = lp.z - best.Z;
                    float len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len < 0.01f) { dx = 0f; dz = -1f; len = 1f; }
                    float px = best.X + dx / len * 5.5f;
                    float pz = best.Z + dz / len * 5.5f;
                    float yaw = Mathf.Atan2(best.X - px, best.Z - pz) * Mathf.Rad2Deg;
                    Local.Teleport(px, 0f, pz, yaw);
                }
            }
            // Solo-only debug: end the practice round immediately so the
            // results/XP screen can be checked without farming 40 kills.
            if (Solo && Mode == AppMode.Host && Sim != null
                && State == GameState.Playing
                && Input.GetKeyDown(KeyCode.F9))
                Sim.EndMatch(MyTeam, EndReason.TimeLimit);

            // Solo-only QA: grant full killstreak progress so the strip and
            // airstrike can be exercised without farming bots.
            if (Solo && Mode == AppMode.Host && Sim != null
                && State == GameState.Playing && Local?.State != null
                && Input.GetKeyDown(KeyCode.F10))
                Local.State.StreakKills = 7;

            DiagTick(dt);
            TickStreakFx();

            // Lock only during live play: a locked cursor pins
            // Input.mousePosition to the window centre, which would make
            // every IMGUI lobby/connecting button unclickable on desktop
            // (mobile taps don't use the cursor, so they were unaffected).
            // F1's touch-layout preview needs the free cursor to click the
            // on-screen buttons, so it opts out of the lock too.
            // Phones NEVER lock: the pause/FPP buttons (and any IMGUI
            // remainder) must see the touch at its real pixel — a locked
            // cursor pins the emulated mouse to the centre and killed them.
            bool locked = !Application.isMobilePlatform
                && Mode != AppMode.Menu && !Paused && !InputManager.TouchForced
                && (State == GameState.Countdown || State == GameState.Playing);
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;

            Tracers.Tick(dt);
            if (DamageFlash > 0f) DamageFlash -= dt * 1.6f;
            if (Hitmarker > 0f) Hitmarker -= dt;

            // Recoil: hold briefly so sustained fire climbs, then ease out.
            if (_recoilHold > 0f)
            {
                _recoilHold -= dt;
                if (_recoilHold < 0f) _recoilHold = 0f;
            }
            else if (_recoil > 0f)
            {
                _recoil = Mathf.MoveTowards(_recoil, 0f, 16f * dt);
            }
            _recoilYaw = Mathf.MoveTowards(_recoilYaw, 0f, 22f * dt);
            _gunKick = Mathf.MoveTowards(_gunKick, 0f, 9f * dt);
            // Spread recovers between shots; aiming tightens the recovery so
            // a sustained aimed burst settles faster than a hip spray.
            if (_bloom > 0f)
                _bloom = Mathf.MoveTowards(_bloom, 0f,
                    (Local != null && Local.Aiming ? 7f : 4.6f) * dt);
            if (DamageFromT > 0f) DamageFromT -= dt;
            PruneKillFeed();
            TickProgress();

            switch (Mode)
            {
                case AppMode.Menu:
                    TickMenu(dt);
                    break;
                case AppMode.Host:
                    TickHost(dt);
                    break;
                case AppMode.Client:
                    TickClient(dt);
                    break;
            }

            // Remote action cues: footsteps, landings (and — for the host —
            // reloads/swaps, handled in ApplyRemoteExact) positioned at each
            // remote body, so other players can be heard as well as seen.
            if (Mode != AppMode.Menu && Local != null && !Paused
                && State == GameState.Playing)
                TickRemoteAudio(dt);

            // Phones buzz once per fresh damage flash (rising edge — the
            // flash itself decays above, so a volley only pulses when the
            // screen actually flares again). Handheld.Vibrate exists only in
            // the mobile API surface — desktop player assemblies strip it —
            // so the call is compiled out of Windows builds entirely.
#if UNITY_ANDROID || UNITY_IOS
            if (Application.isMobilePlatform && DamageFlash > _flashSeen + 0.01f)
                Handheld.Vibrate();
#endif
            _flashSeen = DamageFlash;

            // Game input (fire / reload / switch) once a match object exists.
            TickVehicleFrame(dt);
            UpdateReviveHint();
            UpdateBuyStationHint();
            if (Mode != AppMode.Menu && Local != null && !Paused)
                HandleGameInput(dt);
        }

        // Sink-report instrumentation: 10 Hz Y samples written next to the
        // executable so a soak run produces hard numbers (spawn phase, then
        // the F4 inside-platform repro). Temporary — remove with the overlay.
        private StreamWriter _diagW;
        private float _diagAcc;
        private bool _diagDead;
        private bool _diagHeader;

        /// <summary>Diag format revision — stamped into every log line and
        /// the overlay, so a log file always identifies the build that wrote
        /// it (old builds have no `rev=` field at all).</summary>
        private const string DiagRev = "r14"; // v1.23: fps fix (no fill light) + procedural audio

        /// <summary>Diag: WorldBuilder.Build exception message ("" = clean).
        /// A thrown build leaves a partial arena AND skips the collider
        /// registration below it — the log must be able to say so.</summary>
        public static string BuildErr = "";

        /// <summary>Diag: startup physics verification — 0 = platform crown
        /// visible to raycasts, 1 = invisible until every collider was
        /// force-registered (disable/enable re-inserts the shape with its
        /// current pose), 2 = still invisible (physics world empty).</summary>
        public static int PhysState = -1;

        /// <summary>Diag: collider count in the loaded scene at startup.</summary>
        public static int ColliderCount = -1;

        /// <summary>One-shot deferred physics re-check on the first frame —
        /// covers a device whose physics world finishes initializing after
        /// Awake (the Awake probe then reports 2 and this repairs it before
        /// any gameplay query depends on it).</summary>
        private bool _physRecheck;

        private static bool ProbeWorld() =>
            Physics.Raycast(new Vector3(0f, 100f, 0f), Vector3.down, out _, 300f,
                ~((1 << 8) | (1 << 9)), QueryTriggerInteraction.Ignore);

        /// <summary>Prove the physics world can see the map before a single
        /// frame runs. The platform crown always sits at the origin, so one
        /// ray answers the device question (map renders / queries find
        /// nothing). If it misses, toggle every collider off and on — that
        /// re-inserts each shape into PhysX with its CURRENT transform, which
        /// repairs the stale-pose case SyncTransforms alone couldn't — then
        /// retry. The verdict rides into the diag log and overlay.</summary>
        private static void PhysProbe()
        {
            try
            {
                var cols = UnityEngine.Object.FindObjectsByType<Collider>(
                    FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                ColliderCount = cols.Length;
                if (ProbeWorld()) { PhysState = 0; return; }
                foreach (var c in cols)
                {
                    c.enabled = false;
                    c.enabled = true;
                }
                Physics.SyncTransforms();
                PhysState = ProbeWorld() ? 1 : 2;
            }
            catch (System.Exception e)
            {
                BuildErr = "probe " + e.GetType().Name + ": " + e.Message;
                PhysState = 2;
            }
        }

        /// <summary>Control ray from 5 m above the feet straight down: any hit
        /// proves the physics world has a collider at this spot at all,
        /// independent of GroundProbe's short-range logic. `far=0` while the
        /// map renders = colliders never registered with physics.</summary>
        private static bool FarRay(Vector3 p, out float hy)
        {
            const int mask = ~((1 << 8) | (1 << 9));
            if (Physics.Raycast(new Vector3(p.x, p.y + 5f, p.z), Vector3.down,
                    out var h, 10f, mask, QueryTriggerInteraction.Ignore))
            {
                hy = h.point.y;
                return true;
            }
            hy = 999f;
            return false;
        }

        /// <summary>Tap context for 1.5 s after any finger lands: raw screen
        /// px and the GUI point the same tap maps to (plus whether it hit a
        /// touch button). On a phone this proves drawn button and tap point
        /// agree — if they disagree, taps land somewhere the eye doesn't.</summary>
        private static string TapDiag()
        {
            if (Time.time - InputManager.LastTapTime > 1.5f) return "";
            return $" tap={InputManager.LastTapPx.x:F0},{InputManager.LastTapPx.y:F0}" +
                   $"@g{InputManager.LastTapGui.x:F0},{InputManager.LastTapGui.y:F0}" +
                   $" b={(InputManager.LastTapButton ? 1 : 0)} ";
        }

        /// <summary>One-off line in the diag log for a state transition that a
        /// 0.1 s telemetry row would blur (join, welcome, drop, reconnect).
        /// LAN bugs are almost always "who dropped whom, and when".</summary>
        private void DiagNote(string what)
        {
            try
            {
                if (_diagW == null) return;
                _diagW.WriteLine($"{Time.realtimeSinceStartup:F1} NOTE {what}");
                _diagW.Flush();
            }
            catch { /* the log is a diagnostic, never a dependency */ }
        }

        private void DiagTick(float dt)
        {            if (_diagDead) return;

            // Open and fingerprint even before a match exists: the screen /
            // safe-area geometry must be readable from the log without
            // starting a game (it is the HUD-vs-tap mapping).
            if (_diagW == null)
            {
                try
                {
                    // Android's dataPath sits inside the read-only APK dir;
                    // persistentDataPath is the writable app storage.
                    string dir = Application.platform == RuntimePlatform.Android
                        ? Application.persistentDataPath
                        : Path.Combine(Application.dataPath, "..");
                    string path = Path.Combine(dir, "lastring_diag.log");
                    try
                    {
                        _diagW = File.CreateText(path);
                    }
                    catch (IOException)
                    {
                        // A second instance on one PC (host + client on the
                        // same WiFi for testing) cannot share the log name.
                        path = Path.Combine(dir,
                            "lastring_diag_" + Environment.TickCount + ".log");
                        _diagW = File.CreateText(path);
                    }
                }
                catch (Exception)
                {
                    _diagDead = true;
                    _diagW = null;
                    return;
                }
            }
            if (!_diagHeader)
            {
                // One-shot build fingerprint: collider count, whether the
                // auto-sync setting is actually ON at runtime, the startup
                // probe verdict (0 ok / 1 healed / 2 empty) and any Build
                // exception — the four facts that decide the device case.
                _diagHeader = true;
                var sa = Screen.safeArea;
                _diagW.WriteLine(
                    $"# rev={DiagRev} v{Application.version} cols={ColliderCount} " +
                    $"phys={PhysState} " +
                    $"err={(string.IsNullOrEmpty(BuildErr) ? "none" : BuildErr)} " +
                    $"gun={PlayerVisual.LastGun} " +
                    $"big={(string.IsNullOrEmpty(WorldBuilder.BigScenery) ? "?" : WorldBuilder.BigScenery)}");
                // Screen/safe-area/scale, once: if the HUD's canvas does not
                // map 1:1 onto Screen.width/height here, drawn buttons and
                // taps disagree — the exact failure the playtest reported.
                _diagW.WriteLine(
                    $"# scr={Screen.width}x{Screen.height} " +
                    $"sa={sa.xMin:F0},{sa.yMin:F0},{sa.width:F0},{sa.height:F0} " +
                    $"sc={HudLayout.Scale:F2} g={HudLayout.W:F0}x{HudLayout.H:F0} " +
                    $"so={HudLayout.SafeOriginPx.x:F0},{HudLayout.SafeOriginPx.y:F0} " +
                    $"touch={(InputManager.TouchMode ? 1 : 0)} " +
                    $"gyro={Settings.GyroMode} gyros={SystemInfo.supportsGyroscope} " +
                    $"gy={InputManager.GyroFrame} inv={Settings.GyroInvert} " +
                    $"gyr={InputManager.GyroYaw:F0}/{InputManager.GyroPitch:F0} " +
                    $"mode={(int)ModeSel} map={(int)MapSel} " +
                    $"mr={(int)MapLayout.Mode},{MapLayout.Score},{MapLayout.Minutes} mc={MapLayout.Count} " +
                    $"fps={Application.targetFrameRate} hz={Settings.RefreshRate()} " +
                    $"rf={(Time.smoothDeltaTime > 0.0001f ? Mathf.RoundToInt(1f / Time.smoothDeltaTime) : 0)} " +
                    $"hudc={HudConfig.CustomCount} huds={HudConfig.SizeCount}");
                _diagW.Flush();
            }

            if (Local == null) return;
            _diagAcc += dt;
            if (_diagAcc < 0.1f) return;
            _diagAcc = 0f;
            try
            {
                var t = Local.transform.position;
                bool far = FarRay(t, out float fh);
                // Same control ray with the layer mask and trigger filter
                // lifted: raw=1 while far=0 means the mask/filter is eating
                // the hit; raw=0 with cols>0 means stale poses; raw=0 with
                // cols=0 means the colliders were never created.
                bool raw = Physics.Raycast(new Vector3(t.x, t.y + 5f, t.z), Vector3.down,
                    out _, 10f, ~(1 << 9), QueryTriggerInteraction.Collide);
                _diagW.WriteLine(
                    $"{Time.realtimeSinceStartup:F1} rev={DiagRev} y={t.y:F2} vy={Local.VelY:F1} " +
                    $"g={(Local.Grounded ? 1 : 0)} sg={(Local.SweepGrounded ? 1 : 0)} " +
                    $"pr={Local.ProbeState} hy={Local.ProbeHitY:F2} " +
                    $"far={(far ? 1 : 0)} fh={fh:F2} raw={(raw ? 1 : 0)} " +
                    $"en={(Local.Ctrl != null && Local.Ctrl.enabled ? 1 : 0)} " +
                    $"pz={(Paused ? 1 : 0)} fpp={(Fpp ? 1 : 0)} " +
                    $"mm={(int)(Sim != null ? Sim.Mode : ModeSel)} " +
                    $"lim={(Sim != null ? Sim.EffectiveScoreLimit : 0)}/{(Sim != null ? Sim.EffectiveTimeLimit : 0f):F0} " +
                    $"map={(int)WorldBuilder.Current} " +
                    $"dm={DomScoreA}-{DomScoreB} gt={GunTier} rc={_recoil:F1} " +
                    $"dp={WorldBuilder.Dressing} bl={WorldBuilder.Blocks} " +
                    $"ml={WorldBuilder.LayoutPieces} mc={MapLayout.Count} " +
                    $"gun={PlayerVisual.LastGun} " +
                    $"sk={Local.DisplayStreakKills}/{Local.DisplayStreakUsed} " +
                    $"ua={(Sim != null ? Mathf.CeilToInt(MyTeam == Team.Alpha ? Sim.UavA : Sim.UavB) : 0)} " +
                    $"lv={Profile.Level} xp={Profile.Xp} ping={PingMs} " +
                    $"bs={(Bots != null ? Bots.Shots : 0)} " +
                    $"bt={(Bots != null ? Bots.WithTarget : 0)} " +
                    TapDiag() +
                    $"x={t.x:F1} z={t.z:F1} {Mode} {State}");
                _diagW.Flush();
            }
            // Android's dataPath is read-only: any failure (not just IOException)
            // must disable logging permanently, never throw every 0.1 s.
            catch (Exception)
            {
                _diagDead = true;
                _diagW = null;
            }
        }

        /// <summary>Diagnostic overlay (v1.1): build tag + live local-player
        /// Y so a phone recording of the sink report carries the numbers.
        /// Temporary — remove once the report is pinned down.</summary>
        private void OnGUI()
        {
            // The permanent debug line lives at the top-left; the map maker
            // puts its own title there.
            if (Editing) return;
            var prevMatrix = GUI.matrix;
            var prevColor = GUI.color;
            var prevSize = GUI.skin.label.fontSize;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = new Color(1f, 1f, 0.6f, 0.95f);
            GUI.skin.label.fontSize = 18;
            string line;
            if (Local == null)
            {
                line = $"LastRing v{Application.version} diag | {Mode} {State}";
            }
            else
            {
                var lp = Local.transform.position;
                bool far = FarRay(lp, out float fh);
                line = $"LastRing v{Application.version} diag | rev={DiagRev} Y={lp.y:F2}" +
                       $" vy={Local.VelY:F1} grounded={(Local.Grounded ? 1 : 0)}" +
                       $" sg={(Local.SweepGrounded ? 1 : 0)} pr={Local.ProbeState}" +
                       $" hy={Local.ProbeHitY:F2} far={(far ? 1 : 0)} fh={fh:F2}" +
                       $" driving={(Local.Driving ? 1 : 0)} alive={(Local.Alive ? 1 : 0)}" +
                       $" pz={(Paused ? 1 : 0)} fpp={(Fpp ? 1 : 0)}" +
                       $" mode={Mode} state={State}";
                GUI.Label(new Rect(200, 8, 1500, 26), line);

                // Second line: the physics verdict, live on the phone screen
                // so a playtest video carries it without pulling the log file.
                bool raw = Physics.Raycast(new Vector3(lp.x, lp.y + 5f, lp.z),
                    Vector3.down, out _, 10f, ~(1 << 9), QueryTriggerInteraction.Collide);
                GUI.Label(new Rect(200, 36, 1700, 24),
                    $"cols={ColliderCount} phys={PhysState} raw={(raw ? 1 : 0)}" +
                    $" wb={(string.IsNullOrEmpty(BuildErr) ? 1 : 0)}" +
                    (string.IsNullOrEmpty(BuildErr) ? "" : " err=" + BuildErr));
                GUI.skin.label.fontSize = prevSize;
                GUI.color = prevColor;
                GUI.matrix = prevMatrix;
                return;
            }
            GUI.Label(new Rect(200, 8, 1500, 26), line);
            GUI.skin.label.fontSize = prevSize;
            GUI.color = prevColor;
            GUI.matrix = prevMatrix;
        }

        private void LateUpdate()
        {
            if (Editing)
            {
                // Map maker: exact top-down orthographic view, which also
                // means GUI cell rects are uniform squares - tap targets and
                // drawn grid can never disagree.
                var cam = _rig != null ? _rig.transform : Camera.main.transform;
                var c = cam.GetComponent<Camera>();
                if (c != null)
                {
                    c.orthographic = true;
                    // Fit the whole editable ring in BOTH axes: on a portrait
                    // screen the vertical size has to grow by 1/aspect.
                    c.orthographicSize = MapFitSize(c) / Mathf.Max(1f, MapZoom);

                    MapPanLimit(c.orthographicSize, c.aspect,
                        out float mx, out float mz);
                    MapPanX = Mathf.Clamp(MapPanX, -mx, mx);
                    MapPanZ = Mathf.Clamp(MapPanZ, -mz, mz);
                }

                cam.position = new Vector3(MapPanX, 90f, MapPanZ);
                cam.rotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else if (Mode == AppMode.Menu)
            {
                _orbit += Time.deltaTime * 0.055f;
                var cam = _rig != null ? _rig.transform : Camera.main.transform;
                cam.position = new Vector3(Mathf.Cos(_orbit) * 82f, 36f, Mathf.Sin(_orbit) * 82f);
                cam.LookAt(new Vector3(0f, 4f, 0f));
            }
            else if (Local != null && _rig != null)
            {
                _rig.Target = Local;
                _rig.FollowLate();

                // Wall-jammed camera: rather than filling the frame with the
                // local helmet, hide the body until there is room again (the
                // first-person viewmodel is a camera child, so it is unaffected).
                if (Local.Visual != null)
                {
                    bool show = DrivingVehicle < 0 && !Fpp
                                && _rig.CameraDistance > 1.45f;
                    if (Local.Visual.gameObject.activeSelf != show)
                        Local.Visual.gameObject.SetActive(show);
                }

                UpdateFpView();
            }

            // Remote interpolation: the host replays the poses queued on the
            // sim clock, clients replay snapshots on the wall clock. Both
            // render a fraction of a tick behind the simulation, which is
            // what removes the 50 Hz stepping on a 120 Hz screen.
            if (Mode == AppMode.Host)
            {
                float rt = _simClock - SimStep;
                foreach (var v in Remotes.Values)
                    if (v.Alive) v.RenderInterpolated(rt);
            }
            else if (Mode == AppMode.Client)
            {
                float rt = Time.time - Rules.InterpDelay;
                foreach (var v in Remotes.Values)
                    if (v.Alive) v.RenderInterpolated(rt);
            }
        }

        /* ================================================================
         *  Menu
         * ================================================================ */

        private void TickMenu(float dt)
        {
            // gentle ambient tracers? no — just idle.
        }

        public void HostGame(bool solo = false)
        {
            Server?.Stop();
            Net?.Close();
            _reconnecting = false;
            _reconnectLeft = 0;

            _seed = (uint)Environment.TickCount ^ (uint)UnityEngine.Random.Range(1, int.MaxValue);
            // Rebuild the arena before the sim exists, so the host's solids,
            // minimap and spawn search all describe the chosen map.
            WorldBuilder.Build(MapSel);
            WorldBuilder.RefreshLayout();
            Physics.SyncTransforms();
            PlayerPrefs.SetInt("lobby.mode", (int)ModeSel);
            PlayerPrefs.SetInt("lobby.map", (int)MapSel);
            PlayerPrefs.Save();
            Sim = NewSim(_seed);
            Sim.Solo = solo;
            // A saved map ruleset can force the mode, score and clock. The
            // layout code (with rules) rides in Welcome, so clients apply the
            // exact same limits.
            Sim.Mode = (MatchMode)MapLayout.EffectiveMode((int)ModeSel);
            Sim.ApplyMapRules();
            Sim.MapId = (byte)MapSel;
            _simClock = 0f;
            _simAcc = 0f;
            Solo = solo;
            Server = new HostServer(Sim);
            if (OnlineHost)
            {
                if (!Server.StartRelay(_relayHostH, _relayPortH, OnlineCode, out string rerr))
                {
                    OnlineHost = false;
                    OnlineCode = "";
                    Server = null;
                    BackToMenu();
                    Status = "Relay failed: " + rerr;
                    return;
                }
            }
            else Server.Start();
            WireHostEvents();

            var ps = Server.AddLocalPlayer(PlayerName);
            MyId = ps.Id;
            MyTeam = ps.Team;

            // The host never receives its own PlayerJoined/PlayerLeft
            // messages — create/destroy remote visuals from server hooks.
            Server.OnPlayerJoined = (id, name, team) =>
            {
                if (id != MyId && !Remotes.ContainsKey(id))
                    CreateRemote(id, name, team);
            };
            Server.OnPlayerLeft = id =>
            {
                if (Remotes.TryGetValue(id, out var v))
                {
                    if (v != null) Destroy(v.gameObject);
                    Remotes.Remove(id);
                }
            };

            Local = LocalPlayer.Create(ps.Id, PlayerName, ps.Team, isHost: true, root: _playersRoot);
            Local.State = ps;
            ps.Loadout = (byte)Settings.LoadoutPrimary;
            PlaceInLobby(ps.Id, out float lx, out float lz, out float lyaw);
            Local.Teleport(lx, 0f, lz, lyaw);
            ps.X = lx; ps.Z = lz; ps.Yaw = lyaw;

            Mode = AppMode.Host;
            State = GameState.Lobby;
            Status = "";
            HostIp = Discovery.LocalIPv4();
            HostPlayerCount = 1;

            if (solo) SpawnSoloBots();

            if (solo)
            {
                // Practice mode: no lobby, no discovery beacon - straight to
                // the countdown. Bots fill both teams, so the match plays out
                // and can actually end; PLAY AGAIN restarts it.
                Sim.StartCountdown();
                State = GameState.Countdown;
                StateTimer = Sim.StateTimer;
            }
            else if (!OnlineHost)
            {
                Discovery.StartBeacon(PlayerName, () => HostPlayerCount);
            }
            Sfx.Play("click");
        }

        /// <summary>Parse a relay address ("host" or "host:port").</summary>
        private static bool ParseRelay(string addr, out string host, out int port)
        {
            host = "";
            port = LastRing.Unity.Net.RelayProtocol.DefaultPort;
            if (string.IsNullOrWhiteSpace(addr)) return false;
            addr = addr.Trim();
            if (addr.StartsWith("tcp://")) addr = addr.Substring(6);
            int c = addr.LastIndexOf(':');
            if (c > 0 && c < addr.Length - 1)
            {
                host = addr.Substring(0, c).Trim();
                if (!int.TryParse(addr.Substring(c + 1), out port))
                    port = LastRing.Unity.Net.RelayProtocol.DefaultPort;
            }
            else host = addr;
            return host.Length > 0 && port > 0 && port < 65536;
        }

        private static string NewRelayCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var sb = new System.Text.StringBuilder(6);
            for (int i = 0; i < 4; i++)
                sb.Append(chars[UnityEngine.Random.Range(0, chars.Length)]);
            return sb.ToString();
        }

        /// <summary>Host online: register this match on the relay with a fresh
        /// room code, then enter the normal host lobby.</summary>
        public void HostOnline()
        {
            if (!ParseRelay(RelayAddr, out string rh, out int rp))
            {
                Status = "Enter a relay address first (host:port)";
                return;
            }
            RelayAddr = rh + ":" + rp;
            PlayerPrefs.SetString("set.relay", RelayAddr);
            PlayerPrefs.Save();
            _relayHostH = rh;
            _relayPortH = rp;
            OnlineHost = true;
            OnlineCode = NewRelayCode();
            HostGame(false);
            if (OnlineHost)
            {
                PlayerPrefs.SetString("lobby.lastcode", OnlineCode);
                PlayerPrefs.Save();
                DiagNote("relay host " + RelayAddr + " code " + OnlineCode);
            }
        }

        /// <summary>Join online: connect to the relay and ask for the host's
        /// room code. The relay then becomes a byte pipe to the host.</summary>
        public void JoinOnline()
        {
            if (!ParseRelay(RelayAddr, out string rh, out int rp))
            {
                Status = "Enter a relay address first (host:port)";
                return;
            }
            string code = (JoinCode ?? "").Trim().ToUpperInvariant();
            if (code.Length < 3)
            {
                Status = "Enter the host's room code";
                return;
            }
            RelayAddr = rh + ":" + rp;
            JoinCode = code;
            PlayerPrefs.SetString("set.relay", RelayAddr);
            PlayerPrefs.SetString("set.joincode", code);
            PlayerPrefs.Save();
            _joinViaRelay = true;
            _relayJoinHost = rh;
            _relayJoinPort = rp;
            _relayJoinCode = code;
            _fatalError = false;
            _reconnectLeft = 3;
            BeginJoin(rh);
        }

        /// <summary>Solo practice fills both sides with host-driven bots:
        /// three teammates and four opponents. Hosted LAN matches never spawn
        /// bots - this runs only from <see cref="HostGame"/>'s solo flag.</summary>
        private void SpawnSoloBots()
        {
            Bots = new BotDirector();
            Bots.OnShot = (p, s) =>
            {
                // Clients need the tracer/gunshot event; the host plays its
                // own FX directly because it never receives its broadcasts.
                Server.Broadcast(Proto.EvFired(p.Id, s.Ox, s.Oy, s.Oz,
                    s.Dx, s.Dy, s.Dz, s.HitId));
                OnRemoteFired(p.Id, s.Ox, s.Oy, s.Oz, s.Dx, s.Dy, s.Dz, s.HitId);
            };

            Team foe = MyTeam == Team.Alpha ? Team.Bravo : Team.Alpha;
            string a = MyTeam == Team.Alpha ? "A" : "B";
            string b = MyTeam == Team.Alpha ? "B" : "A";
            for (int i = 0; i < Rules.TeamSize - 1; i++)
                AddSoloBot($"BOT {a}{i + 1}", MyTeam, 0.40f);
            for (int i = 0; i < Rules.TeamSize; i++)
                AddSoloBot($"BOT {b}{i + 1}", foe, 0.46f);
        }

        private void AddSoloBot(string name, Team team, float skill)
        {
            var ps = Server.AddBot(name, team);
            PlaceInLobby(ps.Id, out float x, out float z, out float yaw);
            ps.X = x; ps.Z = z; ps.Yaw = yaw;
            CreateRemote(ps.Id, ps.Name, team);
            uint seed = _seed ^ (uint)(ps.Id * 0x9E3779B1);
            Bots.Add(Sim, ps, seed, skill);
        }

        /// <summary>Menu-only map switch: rebuild the arena so the lobbyless
        /// preview (and the next host's solids) match the selection.</summary>
        public void SelectMap(MapId id)
        {
            MapSel = id;
            PlayerPrefs.SetInt("lobby.map", (int)id);
            PlayerPrefs.Save();
            // Each arena carries its own hand-placed cover.
            MapStore.Load((int)id);
            if (Mode != AppMode.Menu) return; // never swap geometry mid-match
            try
            {
                WorldBuilder.Build(id);
                WorldBuilder.RefreshLayout();
                Physics.SyncTransforms();
                PhysProbe();
            }
            catch (System.Exception e)
            {
                BuildErr = e.GetType().Name + ": " + e.Message;
            }
            Sfx.Play("click");
        }

        /* ================= in-game map maker ================= */

        /// <summary>True while the map maker owns the screen: the menu HUD is
        /// replaced by the grid editor and the camera looks straight down at
        /// the live arena. Matches can't start in this state.</summary>
        public bool Editing;

        /// <summary>Editor camera: 1 shows the whole editable ring, 4 is the
        /// closest look. Pan is in metres and clamped to the ring.</summary>
        public float MapZoom = 1f;
        public float MapPanX, MapPanZ;

        /// <summary>Orthographic half-height that fits the ring inside the
        /// editor bars, before zoom.</summary>
        private static float MapFitSize(Camera c)
        {
            float half = MapLayout.Radius * MapLayout.Cell + 1f;
            float fitY = half / 0.80f;
            float fitX = half / 0.94f / Mathf.Max(0.2f, c.aspect);
            return Mathf.Max(fitY, fitX);
        }

        /// <summary>How far the editor camera may slide at the current zoom,
        /// so the view never leaves the arena.</summary>
        private static void MapPanLimit(float size, float aspect,
            out float maxX, out float maxZ)
        {
            float ext = MapLayout.Radius * MapLayout.Cell + 1f;
            maxX = Mathf.Max(0f, ext - size * aspect);
            maxZ = Mathf.Max(0f, ext - size);
        }

        public void ClampMapView()
        {
            var c = Camera.main;
            if (c == null) return;
            float size = MapFitSize(c) / Mathf.Max(1f, MapZoom);
            MapPanLimit(size, c.aspect, out float mx, out float mz);
            MapPanX = Mathf.Clamp(MapPanX, -mx, mx);
            MapPanZ = Mathf.Clamp(MapPanZ, -mz, mz);
        }

        /// <summary>Open the map maker on the selected arena. The procedural
        /// map is already built by SelectMap; rebuilding here is only a
        /// safety net for a cold start.</summary>
        public void OpenMapEditor()
        {
            if (Mode != AppMode.Menu) return;
            MapStore.Load((int)MapSel);
            try
            {
                WorldBuilder.Build(MapSel);
                WorldBuilder.RefreshLayout();
                Physics.SyncTransforms();
                PhysProbe();
            }
            catch (System.Exception e)
            {
                BuildErr = e.GetType().Name + ": " + e.Message;
            }
            Editing = true;
            MapZoom = 2f;
            MapPanX = 0f;
            MapPanZ = 0f;
            Sfx.Play("click");
        }

        /// <summary>Leave the editor. The layout is already live in the arena;
        /// only the camera has to go back to the menu orbit.</summary>
        public void CloseMapEditor()
        {
            if (!Editing) return;
            Editing = false;
            MapStore.Save((int)MapSel);
            var cam = Camera.main;
            if (cam != null) cam.orthographic = false;
            Sfx.Play("click");
        }

        /// <summary>Wipe the current arena's layout and its saved copy.</summary>
        public void ClearLayout()
        {
            MapStore.Clear((int)MapSel);
            WorldBuilder.RefreshLayout();
            Physics.SyncTransforms();
            Sfx.Play("click");
        }

        public void JoinGame(string address)
        {
            _joinViaRelay = false;
            _fatalError = false;
            _reconnectLeft = 3;      // fresh budget for a fresh join
            BeginJoin(address);
        }

        private void BeginJoin(string address)
        {
            _hostAddress = address;
            Server?.Stop();
            Net?.Close();
            PingMs = -1;
            _pingSentAt = -1f;
            Status = _joinViaRelay
                ? "Connecting via relay " + _relayJoinHost + " ..."
                : "Connecting to " + address + " ...";
            Mode = AppMode.Client;
            State = GameState.Lobby;
            var net = new ClientNet();
            Net = net;
            Action<string> onFail = err =>
            {
                if (Status.StartsWith("Connecting")) Status = "Join failed: " + err;
                DiagNote("connect failed: " + err);
                _joinFailed = true;
            };
            if (_joinViaRelay)
                net.ConnectRelay(_relayJoinHost, _relayJoinPort, _relayJoinCode, onFail);
            else
                net.Connect(address, Rules.TcpPort, onFail);
            Sfx.Play("click");
        }

        private bool _joinFailed;

        // Auto-reconnect: only before/after a match. Mid-match the host has
        // already dropped the player from its sim, and rejoining with a new
        // id would leave a ghost on the scoreboard - so a live drop still
        // ends cleanly, while a lobby drop quietly rejoins.
        private bool _fatalError;        // host said no (busy / wrong build)
        private string _hostAddress = "";
        private int _reconnectLeft;
        private bool _reconnecting;
        private float _reconnectAt;

        private bool CanReconnect() =>
            !_fatalError
            && !string.IsNullOrEmpty(_hostAddress)
            && _reconnectLeft > 0
            && (State == GameState.Lobby || State == GameState.Finished);

        private void StartReconnect()
        {
            _reconnectLeft--;
            _reconnecting = true;
            _reconnectAt = Time.time + 4f;
            Status = "Connection lost · rejoining in 4 s ("
                     + _reconnectLeft + " left)";
            DiagNote($"reconnect scheduled to {_hostAddress} ({_reconnectLeft} retries left)");
        }

        public void BackToMenu()
        {
            Server?.Stop(); Server = null;
            Net?.Close(); Net = null;
            PingMs = -1;
            _pingSentAt = -1f;
            _reconnecting = false;
            _reconnectLeft = 0;
            _hostAddress = "";
            _fatalError = false;
            OnlineHost = false;
            OnlineCode = "";
            _joinViaRelay = false;
            Bots = null;
            Discovery.StopBeacon();

            foreach (var v in Remotes.Values) if (v != null) Destroy(v.gameObject);
            Remotes.Clear();
            if (Local != null) Destroy(Local.gameObject);
            Local = null;
            ClearPickupVisuals();
            ClearGrenadeVisuals();
            ClearVehicleVisuals();
            Tracers.Clear();

            Sim = null;
            MyId = -1;
            State = GameState.Lobby;
            MatchTime = 0f;
            _simClock = 0f;
            _simAcc = 0f;
            DomScoreA = DomScoreB = 0;
            for (int i = 0; i < 3; i++) { DomOwner[i] = 255; DomProgress[i] = 0; DomCapturing[i] = 255; }
            GunTier = 0;
            CountdownSec = -1;
            KillFeed.Clear();
            BannerText = "";
            Paused = false;
            Solo = false;
            InputManager.ResetAll();
            Mode = AppMode.Menu;
        }

        /// <summary>Ring spot in the pre-match lobby, nudged around the circle
        /// until it is clear of the arena's solids — a spot inside a building
        /// makes the Character controller depenetrate downward and sink
        /// through the floor while players wait out the countdown.</summary>
        private static void PlaceInLobby(int id, out float x, out float z, out float yaw)
        {
            float ang = id * 1.9f;
            x = 0f;
            z = 0f;
            for (int i = 0; i < 32; i++)
            {
                float a = ang + i * 0.35f; // up to ~1.8 turns of the ring
                x = Mathf.Cos(a) * 24f;
                z = Mathf.Sin(a) * 24f;
                if (!LobbySpotBlocked(x, z)) break;
            }
            yaw = Mathf.Atan2(-x, -z) * Mathf.Rad2Deg;
        }

        private static bool LobbySpotBlocked(float x, float z)
        {
            const float pad = 0.9f;
            foreach (var s in WorldBuilder.Solids)
                if (x > s.MinX - pad && x < s.MaxX + pad &&
                    z > s.MinZ - pad && z < s.MaxZ + pad) return true;
            return false;
        }

        /// <summary>Create a sim seeded with the arena's solid boxes so
        /// grenades bounce off the same geometry every machine renders.</summary>
        private static MatchSim NewSim(uint seed)
        {
            var s = new MatchSim(seed);
            s.Solids.AddRange(WorldBuilder.Solids);
            return s;
        }

        /* ================================================================
         *  Host frame
         * ================================================================ */

        private const float SimStep = 1f / 50f;
        private float _simAcc;
        private float _simClock;   // monotonic simulation time for interpolation

        private void TickHost(float dt)
        {
            if (Sim == null || Server == null) return;

            Server.Pump();
            HostPlayerCount = Server.PlayerCount;

            // Fixed-step simulation.
            _simAcc += dt;
            int steps = 0;
            while (_simAcc >= SimStep && steps < 5)
            {
                Sim.Tick(SimStep);
                Bots?.Tick(SimStep);
                _simClock += SimStep;
                QueueRemoteSnaps();
                _simAcc -= SimStep;
                steps++;
            }
            if (steps == 5) _simAcc = 0f;

            Server.Tick(dt);
            MatchTime = Sim.MatchTime;
            StateTimer = Sim.StateTimer;
            SyncDomFromSim();
            if (Server.Local != null) GunTier = Server.Local.GunTier;
            NoticeGunTier();

            DetectStateChanges();

            // Results screen "PLAY AGAIN": the host drops the sim back to the
            // lobby state and instantly starts the next countdown (both teams
            // are still connected, so CanStart holds).
            if (PlayAgainQueued && State == GameState.Lobby)
            {
                PlayAgainQueued = false;
                Sim.StartCountdown();
            }

            // Countdown beeps.
            if (State == GameState.Countdown)
            {
                int s = Mathf.CeilToInt(Sim.StateTimer);
                if (s != _lastCountdown)
                {
                    _lastCountdown = s;
                    CountdownSec = s;
                    Server.Broadcast(Proto.EvCountdown(s));
                    Sfx.Play("countdown");
                }
            }

            // Local player movement + authoritative write-back.
            if (Local != null)
            {
                Local.TickMovement(dt);
                var ps = Server.Local;
                // A rider's transform is derived from the hull each sim step —
                // only the free-look angles are still the player's to report.
                if (!ps.InVehicle && !Local.Driving)
                {
                    ps.X = Local.transform.position.x;
                    ps.Y = Local.transform.position.y;
                    ps.Z = Local.transform.position.z;
                    ps.Moving = Local.Moving;
                    ps.Grounded = Local.Grounded;
                }
                ps.Yaw = Local.Yaw;
                ps.Pitch = Local.Pitch;
                ps.Aiming = Local.Aiming;
                // DBNO pose for the host's own body (the host never gets a
                // snapshot of itself — the sim state is the truth).
                if (Local.Visual != null) Local.Visual.Downed = ps.Downed;
                if (Local.Visual != null)
                {
                    // Keep the third-person body's gun in step with the
                    // authoritative loadout (matters most in Gun Game, where
                    // the weapon changes mid-life).
                    Local.Visual.Weapon = ps.Weapon;
                    Local.Visual.WeaponRarity = (byte)ps.CurGun.Rarity;
                    Local.Visual.Ammo = ps.Ammo;
                }
                // Weapon/inventory state flows the other way: State is
                // authoritative on the host and feeds the Display* reads.
            }

            // Apply authoritative state to remote visuals (exact, no interp).
            foreach (var p in Sim.Players)
            {
                if (p.Id == MyId) continue;
                if (!Remotes.TryGetValue(p.Id, out var v)) continue;
                ApplyRemoteExact(v, p);
            }
            // Pickups + hulls
            Sim.TickPickups(dt);
            SyncPickupVisuals();
            SyncGrenadeVisualsFromSim();
            SyncVehiclesFromSim();
            if (State == GameState.Playing && Local != null && Local.Alive
                && !Local.DisplayDowned && DrivingVehicle < 0)
                HostTryAutoCollect();
        }

        private void ApplyRemoteExact(PlayerVisual v, PlayerState p)
        {
            SetRiderVisible(v, p.VehicleId < 0);
            // Host-side remote sounds. Clients hear these from EvReloaded /
            // EvSlotSwitched; the host is never in its own broadcast, so it
            // reads the same transitions straight off the authoritative state.
            if (p.Alive)
            {
                var at = new Vector3(p.X, p.Y, p.Z);
                if (v.NetInit)
                {
                    if (p.ReloadTimer > 0f && !v.NetReloading)
                        Sfx.PlayAt("reload", at, 0.7f);
                    if (p.ActiveSlot != v.NetSlot)
                        Sfx.PlayAt("switch", at, 0.6f);
                }
                v.NetReloading = p.ReloadTimer > 0f;
                v.NetSlot = p.ActiveSlot;
                v.NetInit = true;
            }
            else { v.NetReloading = false; v.NetInit = false; }
            v.Flags = Proto.SnapFlags(p);
            v.Hp = p.Hp;
            v.Weapon = p.Weapon;
            v.WeaponRarity = (byte)p.CurGun.Rarity;
            v.Ammo = p.Ammo;
            v.RespawnSec = p.Alive ? -1 : (int)Mathf.Ceil(Mathf.Max(0f, p.RespawnTimer));
            v.Downed = p.Downed;
            v.BleedPct = p.Downed
                ? (byte)Mathf.Clamp(Mathf.RoundToInt(p.BleedLeft / Rules.KnockBleedSec * 100f), 0, 100)
                : (byte)0;
            v.RevivePct = p.Downed
                ? (byte)Mathf.Clamp(Mathf.RoundToInt(p.ReviveProgress / Rules.ReviveChannel * 100f), 0, 100)
                : (byte)0;
            if (p.Alive)
            {
                if (!v.Alive) { v.Alive = true; v.ResetVisual(p.X, p.Y, p.Z, p.Yaw); }
                v.transform.position = new Vector3(p.X, p.Y, p.Z);
                v.transform.rotation = Quaternion.Euler(0f, p.Yaw, 0f);
                if (v.GunPivot != null)
                    v.GunPivot.localRotation = Quaternion.Euler(p.Pitch, 0f, 0f);
                v.AimPose = p.Aiming ? 1f : 0f;
            }
            else if (v.Alive)
            {
                v.Alive = false;
            }
        }

        /// <summary>Positional cues for every remote body: footsteps whose
        /// cadence and volume follow the actual speed the interpolation buffer
        /// produces, and a landing thud when the snapshot's grounded bit comes
        /// back after being airborne. Runs on host and client alike; the host
        /// already mirrors grounded/moving into PlayerVisual.Flags via
        /// ApplyRemoteExact, clients via the snapshot flags.</summary>
        private void TickRemoteAudio(float dt)
        {
            foreach (var v in Remotes.Values)
            {
                if (!v.Alive || v.Downed)
                {
                    v.StepAcc = 0f;
                    v.WasAirborne = false;
                    continue;
                }
                bool grounded = v.Grounded;
                if (grounded && v.WasAirborne)
                    Sfx.PlayAt("land", v.transform.position, 0.42f, 0.95f);
                v.WasAirborne = !grounded;

                float sp = v.Speed;
                if (grounded && sp > 0.8f)
                {
                    float gap = sp > 4.6f ? 0.32f : 0.46f;
                    v.StepAcc += dt;
                    if (v.StepAcc >= gap)
                    {
                        v.StepAcc = 0f;
                        float vol = 0.06f + Mathf.Clamp01(sp / 6.5f) * 0.38f;
                        Sfx.PlayAt("step", v.transform.position, vol,
                            UnityEngine.Random.Range(0.88f, 1.1f));
                    }
                }
                else v.StepAcc = 0f;
            }
        }

        /// <summary>Sample every remote's authoritative pose on the fixed
        /// simulation clock. Rendering replays these a step behind, so a
        /// 120 Hz panel draws 120 distinct poses instead of repeating 50.</summary>
        private void QueueRemoteSnaps()
        {
            if (Sim == null) return;
            foreach (var p in Sim.Players)
            {
                if (p.Id == MyId || !p.Alive) continue;
                if (!Remotes.TryGetValue(p.Id, out var v)) continue;
                v.QueueSnapshot(_simClock, p.X, p.Y, p.Z, p.Yaw, p.Pitch);
            }
        }

        /// <summary>Copy the host's flag ownership into the HUD mirror.</summary>
        private void SyncDomFromSim()
        {
            if (Sim == null || Sim.Mode != MatchMode.Domination) return;
            int n = Mathf.Min(3, Sim.Points.Length);
            for (int i = 0; i < n; i++)
            {
                DomOwner[i] = Sim.Points[i].Owner;
                DomProgress[i] = (byte)Mathf.Clamp(
                    Mathf.RoundToInt(Sim.Points[i].Progress * 100f), 0, 100);
                DomCapturing[i] = Sim.Points[i].Capturing;
            }
            DomScoreA = Sim.DomScoreA;
            DomScoreB = Sim.DomScoreB;
        }

        /// <summary>Gun Game promotion toast: a new weapon appears in the
        /// hands mid-life, and silence there reads as a bug. Fires only on an
        /// upward step; -1 seed means the opening rifle never announces.</summary>
        private int _seenGunTier = -1;

        private void NoticeGunTier()
        {
            if (_seenGunTier == GunTier) return;
            bool promote = GunTier > _seenGunTier && _seenGunTier >= 0;
            _seenGunTier = GunTier;
            if (!promote || Sim == null || Sim.Mode != MatchMode.GunGame) return;

            string name = Rules.GunGameWeapon(GunTier).ToString().ToUpperInvariant();
            Banner(GunTier >= Rules.GunGameSteps - 1
                ? "FINAL WEAPON · " + name + " · ONE KILL TO WIN"
                : "UPGRADE · " + name + $" · STEP {GunTier + 1}/{Rules.GunGameSteps}",
                2.2f);
            Sfx.Play("pickup", 0.8f);
        }

        /* ================================================================
         *  Client frame
         * ================================================================ */

        private void TickClient(float dt)
        {
            // A scheduled retry: rebuild the connection to the same host.
            if (_reconnecting)
            {
                if (Time.time < _reconnectAt) return;
                _reconnecting = false;
                BeginJoin(_hostAddress);
                return;
            }

            if (_joinFailed)
            {
                _joinFailed = false;
                if (CanReconnect())
                {
                    StartReconnect();
                    return;
                }
                DiagNote("join failed, no retries left - back to menu");
                BackToMenu();
                return;
            }

            var net = Net;
            if (net == null) { BackToMenu(); return; }

            if (net.Connecting) return; // waiting for TCP

            net.Pump(Time.time, OnClientMsg, () =>
            {
                if (Status.StartsWith("Connecting") || Status == "Connected")
                    Status = "Disconnected from host";
                DiagNote("pump disconnect");
                _joinFailed = true;
            });

            // Handshake: the host only creates a player (and answers with
            // Welcome) once it knows the name and protocol version. Sent from
            // the frame loop rather than the connect thread, which must not
            // touch Unity objects.
            if (net.Conn != null && !net.HelloSent)
            {
                net.HelloSent = true;
                net.Send(Proto.Hello(PlayerName));
                net.LastRecvTime = Time.time;
                DiagNote("hello sent to " + _hostAddress);
            }

            float lastSeen = Mathf.Max(net.LastRecvTime, net.ConnectStartedAt);
            if (net.Connected && Time.time - lastSeen > Rules.ClientTimeout)
            {
                Status = "Host timed out";
                DiagNote($"client timeout (last seen {Time.time - lastSeen:F1}s ago)");
                _joinFailed = true;
                return;
            }

            if (Local == null) return; // still waiting for Welcome

            Local.TickMovement(dt);

            // Send my state at ClientSendHz.
            _stateAcc += dt;
            if (_stateAcc >= 1f / Rules.ClientSendHz)
            {
                _stateAcc = 0f;
                net.Send(Proto.ClientState(
                    Local.transform.position.x, Local.transform.position.y, Local.transform.position.z,
                    Local.Yaw, Local.Pitch, Local.Grounded, Local.Moving, Local.DisplaySlot,
                    Local.Aiming));
            }

            // Keep-alive ping.
            _pingAcc += dt;
            if (_pingAcc >= 2f)
            {
                _pingAcc = 0f;
                _pingSentSeq = _pingSeq;
                _pingSentAt = Time.time;
                net.Send(Proto.Ping(_pingSeq++));
            }

            // Zone runs locally (deterministic copy of the host's) — BR only.
            if (State == GameState.Playing && Sim != null && Sim.Zone != null
                && Sim.Mode == MatchMode.Royale)
                Sim.Zone.Tick(dt);

            // Pickups
            if (Sim != null && State == GameState.Playing)
            {
                Sim.TickPickups(dt);
                SyncPickupVisuals();
                if (Local.Alive && !Local.DisplayDowned && DrivingVehicle < 0)
                    ClientTryAutoCollect();
            }
        }

        /* ================================================================
         *  Client message handling
         * ================================================================ */

        private void OnClientMsg(Msg type, byte[] p)
        {
            switch (type)
            {
                case Msg.Welcome:
                    HandleWelcome(p);
                    break;

                case Msg.PlayerJoined:
                {
                    Proto.ReadPlayerJoined(p, out int id, out string name, out Team team);
                    if (id == MyId || Remotes.ContainsKey(id)) break;
                    CreateRemote(id, name, team);
                    // Keep the client's roster in step: the scoreboard and the
                    // ALPHA/BRAVO headers read Sim.Players even on a client.
                    if (Sim != null && Sim.Find(id) == null)
                        Sim.Players.Add(new PlayerState { Id = id, Name = name, Team = team });
                    break;
                }

                case Msg.PlayerLeft:
                {
                    int id = Proto.ReadPlayerLeft(p);
                    if (Sim != null && id != MyId) Sim.Players.RemoveAll(q => q.Id == id);
                    if (Remotes.TryGetValue(id, out var v))
                    {
                        Destroy(v.gameObject);
                        Remotes.Remove(id);
                    }
                    break;
                }

                case Msg.Snapshot:
                    HandleSnapshot(p);
                    break;

                case Msg.Event:
                    HandleEvent(p);
                    break;

                case Msg.Error:
                {
                    var r = new ByteReader(p);
                    Status = r.Str();
                    DiagNote("host refused: " + Status);
                    _fatalError = true;   // do not retry a refused join
                    _joinFailed = true;
                    break;
                }

                case Msg.Pong:
                {
                    // RTT sample: match the sequence so a late Pong for an
                    // old ping cannot report a bogus doubled latency.
                    var r = new ByteReader(p);
                    int seq = r.I32();
                    if (seq == _pingSentSeq && _pingSentAt > 0f)
                    {
                        int ms = Mathf.RoundToInt((Time.time - _pingSentAt) * 1000f);
                        PingMs = PingMs < 0 ? ms : (PingMs * 3 + ms) / 4;
                        _pingSentAt = -1f;
                    }
                    break;
                }
            }
        }

        private void HandleWelcome(byte[] p)
        {
            Proto.ReadWelcome(p, out int id, out Team team, out uint seed,
                out GameState st, out MatchMode mode, out byte mapId,
                out string layout, out int teamSize, out var roster);

            MyId = id;
            MyTeam = team;
            _seed = seed;
            ModeSel = mode;
            MapSel = (MapId)mapId;
            DiagNote($"welcome id={id} team={team} state={st} map={mapId} layout={layout.Length}ch");
            // The host owns the map AND the hand-placed cover: decode its
            // layout before the arena is built, then re-apply so a map that
            // was already built from the local menu picks up host pieces.
            MapLayout.Decode(layout);
            MapLayout.Enabled = !string.IsNullOrEmpty(layout);
            // The host owns map choice: rebuild before the sim captures solids.
            WorldBuilder.Build(MapSel);
            WorldBuilder.RefreshLayout();
            Physics.SyncTransforms();
            Sim = NewSim(seed);
            Sim.Mode = (MatchMode)MapLayout.EffectiveMode((int)mode);
            Sim.ApplyMapRules();
            Sim.MapId = mapId;
            State = st;

            PlaceInLobby(id, out float lx, out float lz, out float lyaw);
            Local = LocalPlayer.Create(id, PlayerName, team, isHost: false, root: _playersRoot);
            Local.Teleport(lx, 0f, lz, lyaw);

            foreach (var r in roster)
                if (r.id != MyId && !Remotes.ContainsKey(r.id))
                    CreateRemote(r.id, r.name, r.team);

            // The client's sim exists for the zone and mode bookkeeping, never
            // for stepping players - but the scoreboard, results table and
            // team headers all read Sim.Players, so mirror the roster in.
            Sim.Players.Clear();
            foreach (var r in roster)
                Sim.Players.Add(new PlayerState
                {
                    Id = r.id,
                    Name = r.name,
                    Team = r.team,
                    Alive = true,
                    Hp = Rules.PlayerMaxHp,
                    Loadout = r.id == id ? (byte)Settings.LoadoutPrimary : (byte)0,
                });

            // Tell the host which primary the menu picked. Late: the Welcome
            // handshake has completed, so the host has a connection + state
            // and can store it before the countdown ends.
            Net?.Send(Proto.PickLoadout((byte)Settings.LoadoutPrimary));

            Status = "Connected";
            _reconnecting = false;
            _reconnectLeft = 3;      // connection proven: refresh the budget
            Sfx.Play("click");
        }

        private void CreateRemote(int id, string name, Team team)
        {
            PlaceInLobby(id, out float x, out float z, out float yaw);
            var v = PlayerVisual.Create(id, name, team, isLocal: false, root: _playersRoot);
            v.Teleport(x, 0f, z, yaw);
            Remotes[id] = v;
        }

        private void HandleSnapshot(byte[] p)
        {
            Proto.ReadSnapshot(p, out float matchTime, out GameState st,
                out var players, out var grenades, out var vehicles,
                out var dom, out int domA, out int domB,
                out float uavA, out float uavB);
            MatchTime = matchTime;
            DomScoreA = domA;
            DomScoreB = domB;
            if (Sim != null) { Sim.UavA = uavA; Sim.UavB = uavB; }
            for (int i = 0; i < 3; i++)
            {
                DomOwner[i] = i < dom.Count ? dom[i].Owner : (byte)255;
                DomProgress[i] = i < dom.Count ? dom[i].Progress : (byte)0;
                DomCapturing[i] = i < dom.Count ? dom[i].Capturing : (byte)255;
            }
            if (st != State) SetClientState(st, StateTimer);

            foreach (var sp in players)
            {
                bool alive = (sp.Flags & 1) != 0;

                if (sp.Id == MyId)
                {
                    if (Local == null) continue;
                    _localSnapPos = new Vector3(sp.X, sp.Y, sp.Z);
                    _localVehicleId = sp.VehicleId;
                    GunTier = sp.GunTier;
                    NoticeGunTier();
                    bool wasAlive = Local.Alive;
                    Local.ApplySnapshotState(sp);
                    if (alive && !wasAlive)
                    {
                        Local.SetAliveAt(sp.X, sp.Y, sp.Z, sp.Yaw);
                    }
                    else if (alive)
                    {
                        float d = Vector3.Distance(Local.transform.position,
                            new Vector3(sp.X, sp.Y, sp.Z));
                        if (d > 8f) Local.Teleport(sp.X, sp.Y, sp.Z, sp.Yaw);
                    }
                    continue;
                }

                if (!Remotes.TryGetValue(sp.Id, out var v)) continue;
                SetRiderVisible(v, sp.VehicleId < 0); // riders hide inside the hull
                v.Hp = sp.Hp;
                v.Weapon = sp.Weapon;
                v.WeaponRarity = sp.ActiveSlot == 0 ? sp.Gun1Rarity : sp.Gun2Rarity;
                v.Ammo = sp.Ammo;
                v.Flags = sp.Flags;
                v.RespawnSec = sp.RespawnInt;
                v.Downed = sp.Downed;
                v.BleedPct = sp.BleedPct;
                v.RevivePct = sp.RevivePct;
                v.ClassId = sp.Class;
                v.AbilityCd = sp.AbilityCd;
                v.AbilityT = sp.AbilityT;
                if (alive)
                {
                    if (!v.Alive) v.Alive = true;
                    v.QueueSnapshot(sp.X, sp.Y, sp.Z, sp.Yaw, sp.Pitch);
                    v.AimPose = (sp.Flags & 32) != 0 ? 1f : 0f;
                }
                else if (v.Alive)
                {
                    v.Alive = false;
                }
            }

            SyncGrenadeVisuals(grenades);
            SyncVehicles(vehicles);
        }

        /* ================================================================
         *  Events (client)
         * ================================================================ */

        private void HandleEvent(byte[] p)
        {
            Proto.ReadEvent(p, out var kind, out var r);
            switch (kind)
            {
                case EventKind.Damaged:
                {
                    int victim = r.I32();
                    int attacker = r.I32();
                    float amount = r.F32();
                    float hpLeft = r.F32();
                    AddDamage(attacker, amount);
                    if (victim == MyId && Local != null)
                    {
                        Local.Hp = hpLeft;
                        Local.Visual.Hp = hpLeft;
                        DamageFlash = 1f;
                        MarkDamageFrom(attacker);
                        Sfx.Play("hurt", 0.9f);
                    }
                    else if (Remotes.TryGetValue(victim, out var v))
                    {
                        v.Hp = hpLeft;
                        v.FlashDamage();
                    }
                    if (attacker == MyId && victim != MyId)
                    {
                        Hitmarker = 0.22f;
                        Sfx.Play("hit", 0.8f);
                    }
                    break;
                }

                case EventKind.Killed:
                {
                    int victim = r.I32();
                    int killer = r.I32();
                    AddKill(victim, killer);
                    if (killer == MyId && victim != MyId) SetElim(NameOf(victim));
                    string kn = killer >= 0 ? NameOf(killer) : "THE ZONE";
                    AddKillFeed(kn + "  >  " + NameOf(victim));
                    Sfx.Play("kill", 0.8f);
                    if (victim == MyId) Local?.SetDead();
                    else if (Remotes.TryGetValue(victim, out var v)) v.Alive = false;
                    break;
                }

                case EventKind.Respawned:
                {
                    int pid = r.I32();
                    float x = r.F32(), z = r.F32(), yaw = r.F32();
                    if (pid == MyId) Local?.SetAliveAt(x, 0f, z, yaw);
                    else if (Remotes.TryGetValue(pid, out var v)) v.ResetVisual(x, 0f, z, yaw);
                    break;
                }

                case EventKind.MatchStarted:
                {
                    uint seed = r.U32();
                    float cd = r.F32();
                    if (Sim == null) Sim = NewSim(seed);
                    Sim.Seed = seed;
                    Sim.Zone = new ZoneSim(seed ^ MatchSim.ZoneSeedSalt);
                    if (Sim.Mode == MatchMode.Royale)
                    {
                        Sim.GeneratePickups();
                        RebuildPickupVisuals();
                    }
                    ClearGrenadeVisuals();
                    ClearVehicleVisuals();
                    _strikeFx.Clear();
                    KillFeed.Clear();
                    Stats.Clear();
                    ElimTimer = 0f;
                    Banner("FIGHT!", 2f);
                    Sfx.Play("start");
                    break;
                }

                case EventKind.MatchEnded:
                {
                    var winner = (Team)r.U8();
                    bool draw = r.U8() != 0;
                    var reason = (EndReason)r.U8();
                    string text = draw ? "DRAW!"
                        : winner == Team.Alpha ? "ALPHA WINS!" : "BRAVO WINS!";
                    Banner(text + "\n" + (reason == EndReason.ZoneTime ? "zone time"
                        : reason == EndReason.ScoreLimit ? "score limit"
                        : reason == EndReason.TimeLimit ? "time limit"
                        : "elimination"), 5f);
                    Sfx.Play("end");
                    break;
                }

                case EventKind.ZoneUpdate:
                {
                    float cx = r.F32(), cz = r.F32(), radius = r.F32();
                    int phase = r.I32();
                    r.U8(); // shrinking
                    r.F32(); // timer
                    var z = Sim?.Zone;
                    if (z != null && (z.Phase != phase || Mathf.Abs(z.Radius - radius) > 4f))
                    {
                        z.CenterX = cx; z.CenterZ = cz; z.Radius = radius; z.Phase = phase;
                    }
                    break;
                }

                case EventKind.PickupTaken:
                {
                    int pickupId = r.I32();
                    int playerId = r.I32();
                    ClientOnPickupTaken(pickupId, playerId);
                    break;
                }

                case EventKind.SlotSwitched:
                {
                    int pid = r.I32();
                    byte slot = r.U8();
                    if (pid == MyId && Local != null) Local.ActiveSlot = slot;
                    else if (Remotes.TryGetValue(pid, out var sv))
                        Sfx.PlayAt("switch", sv.transform.position, 0.6f);
                    break;
                }

                case EventKind.GrenadeThrown:
                {
                    int pid = r.I32();
                    float ox = r.F32(), oy = r.F32(), oz = r.F32();
                    r.F32(); r.F32(); r.F32(); // velocity — snapshot owns positions
                    Vector3 pos = pid == MyId && Local != null
                        ? Local.transform.position
                        : (Remotes.TryGetValue(pid, out var s) ? s.transform.position
                            : new Vector3(ox, oy, oz));
                    Sfx.PlayAt("throw", pos, 0.8f);
                    break;
                }

                case EventKind.GrenadeExploded:
                {
                    float x = r.F32(), y = r.F32(), z = r.F32();
                    SpawnBoom(new Vector3(x, y, z));
                    break;
                }

                case EventKind.MedkitStarted:
                {
                    int pid = r.I32();
                    if (pid == MyId && Local != null) Local.MedkitLeft = Rules.MedkitChannel;
                    break;
                }

                case EventKind.ArmorBroke:
                {
                    int pid = r.I32();
                    if (pid == MyId)
                    {
                        Banner("VEST BROKEN", 1.2f);
                        Sfx.Play("hurt", 0.7f);
                    }
                    break;
                }

                case EventKind.Downed:
                {
                    int victim = r.I32();
                    int attacker = r.I32();
                    string an = attacker >= 0 ? NameOf(attacker) : "THE ZONE";
                    AddKillFeed(an + " knocked " + NameOf(victim));
                    if (victim == MyId)
                    {
                        if (Local != null)
                        {
                            Local.Downed = true;
                            Local.BleedLeft = Rules.KnockBleedSec;
                            Local.Visual.Downed = true;
                        }
                        Banner("YOU ARE DOWN", 2f);
                        DamageFlash = 1f;
                        MarkDamageFrom(attacker);
                        Sfx.Play("hurt", 1f);
                    }
                    else if (Remotes.TryGetValue(victim, out var v))
                    {
                        v.Downed = true;
                        v.FlashDamage();
                        Sfx.PlayAt("kill", v.transform.position, 0.75f);
                    }
                    if (attacker == MyId && victim != MyId)
                    {
                        Hitmarker = 0.22f;
                        Sfx.Play("hit", 0.9f);
                    }
                    break;
                }

                case EventKind.Revived:
                {
                    int target = r.I32();
                    int rescuer = r.I32();
                    AddKillFeed(NameOf(rescuer) + " revived " + NameOf(target));
                    if (target == MyId)
                    {
                        if (Local != null)
                        {
                            Local.Downed = false;
                            Local.BleedLeft = 0f;
                            Local.RevivePctOnMe = 0;
                            Local.Visual.Downed = false;
                        }
                        Banner("REVIVED!", 1.5f);
                        Sfx.Play("heal", 1f);
                    }
                    else if (Remotes.TryGetValue(target, out var v))
                    {
                        v.Downed = false;
                        v.RevivePct = 0;
                    }
                    if (rescuer == MyId && Local != null) Local.ReviveTargetId = -1;
                    if (rescuer == MyId) Sfx.Play("heal", 0.9f);
                    break;
                }

                case EventKind.ReviveState:
                {
                    int rescuer = r.I32();
                    int target = r.I32();
                    bool started = r.U8() != 0;
                    // The host's verdict on my own request (accept + every
                    // movement/damage/range cancel it detects).
                    if (rescuer == MyId && Local != null)
                        Local.ReviveTargetId = started ? target : -1;
                    break;
                }

                case EventKind.Reloaded:
                {
                    // Remote reload reads through position + pan; the local
                    // reload already plays from the key / auto-reload path.
                    int pid = r.I32();
                    if (pid != MyId && Remotes.TryGetValue(pid, out var rl))
                        Sfx.PlayAt("reload", rl.transform.position, 0.7f);
                    break;
                }

                case EventKind.Countdown:
                    CountdownSec = r.I32();
                    Sfx.Play("countdown");
                    break;

                case EventKind.StateChanged:
                {
                    var st = (GameState)r.U8();
                    float timer = r.F32();
                    SetClientState(st, timer);
                    break;
                }

                case EventKind.Fired:
                {
                    int shooter = r.I32();
                    float ox = r.F32(), oy = r.F32(), oz = r.F32();
                    float dx = r.F32(), dy = r.F32(), dz = r.F32();
                    int hitId = r.I32();
                    OnRemoteFired(shooter, ox, oy, oz, dx, dy, dz, hitId);
                    break;
                }

                case EventKind.VehicleEnter:
                {
                    r.I32();              // vehicleId — pose arrives in snapshots
                    int playerId = r.I32();
                    r.U8();               // seat
                    if (playerId != MyId && Remotes.TryGetValue(playerId, out var rv))
                        SetRiderVisible(rv, false);
                    if (playerId == MyId) Sfx.Play("click", 0.7f);
                    break;
                }

                case EventKind.VehicleExit:
                {
                    r.I32();
                    int playerId = r.I32();
                    if (playerId != MyId && Remotes.TryGetValue(playerId, out var rv))
                        SetRiderVisible(rv, true);
                    if (playerId == MyId) Sfx.Play("click", 0.6f);
                    break;
                }

                case EventKind.VehicleDestroyed:
                {
                    int vehId = r.I32();
                    r.I32();              // attackerId — no kill credit on hulls
                    float x = r.F32(), z = r.F32();
                    if (_vehViews.TryGetValue(vehId, out var hv)) hv.TargetActive = false;
                    SpawnBoom(new Vector3(x, 1.1f, z));
                    if (Local != null && DrivingVehicle == vehId)
                        Banner("YOUR RIDE IS DONE", 1.6f);
                    break;
                }

                case EventKind.AirdropSpawned:
                {
                    int id = r.I32();
                    float x = r.F32(), y = r.F32(), z = r.F32();
                    byte lootKind = r.U8(), level = r.U8();
                    byte wid = r.U8(), rar = r.U8(), att = r.U8();
                    bool falling = r.U8() != 0;
                    if (Sim == null || Sim.Pickups.FindIndex(p => p.Id == id) >= 0)
                        break;
                    var pk = Sim.AddAirdrop(id, x, y, z, lootKind, level,
                        wid, rar, att, falling);
                    AddPickupVisual(pk);
                    AddKillFeed("AIRDROP INCOMING");
                    Sfx.Play("zone", 0.5f);
                    break;
                }

                case EventKind.AirdropLanded:
                {
                    // Authoritative snap: the host's crate just touched down.
                    int id = r.I32();
                    float y = r.F32();
                    int idx = Sim != null ? Sim.Pickups.FindIndex(p => p.Id == id) : -1;
                    if (idx >= 0)
                    {
                        var pk = Sim.Pickups[idx];
                        pk.Falling = false;
                        pk.Active = true;
                        pk.Y = y;
                        Sim.Pickups[idx] = pk;
                    }
                    break;
                }

                case EventKind.ItemBought:
                {
                    int pid = r.I32();
                    int offer = r.I32();
                    if (pid == MyId) BuyFeedback(offer);
                    break;
                }

                case EventKind.AbilityUsed:
                {
                    int pid = r.I32();
                    byte cls = r.U8();
                    AbilityFeedback(pid, cls);
                    break;
                }

                case EventKind.StreakUsed:
                {
                    int pid = r.I32();
                    byte idx = r.U8();
                    float x = r.F32(), z = r.F32();
                    StreakFeedback(pid, idx, x, z, isHost: false);
                    break;
                }
            }
        }

        /// <summary>Confirm an ability activation: banner + sound when it's
        /// mine, a kill-feed line for everyone else's. Effect state itself
        /// arrives on the next snapshot.</summary>
        private void AbilityFeedback(int playerId, byte cls)
        {
            if (cls >= Rules.Classes.Length) return;
            var def = Rules.Classes[cls];
            if (playerId == MyId)
            {
                Banner(def.Ability, 1.4f);
                Sfx.Play("start", 0.7f);
            }
            else AddKillFeed(NameOf(playerId) + "  ·  " + def.Ability);
        }

        /// <summary>Confirm a purchase for the buyer. Both sides run this —
        /// the host never receives its own broadcast, so the WireHostEvents
        /// lambda calls it too. Granted state itself arrives via snapshot.</summary>
        private void BuyFeedback(int offerIndex)
        {
            if (offerIndex < 0 || offerIndex >= Rules.BuyOffers.Length) return;
            var offer = Rules.BuyOffers[offerIndex];
            Banner("BOUGHT  " + offer.Name + "  -$" + offer.Cost, 1.6f);
            Sfx.Play("pickup", 0.9f);
        }

        private void SetClientState(GameState st, float timer)
        {
            State = st;
            StateTimer = timer;
            if (st == GameState.Countdown) CountdownSec = Mathf.CeilToInt(timer);
            if (st == GameState.Lobby)
            {
                CountdownSec = -1;
                KillFeed.Clear();
            }
        }

        /// <summary>Tracer tint per weapon class — orange for the shotgun
        /// spread, icy blue for the sniper, warm yellow for everything else.</summary>
        private static Color TraceColor(WeaponId w)
        {
            switch (w)
            {
                case WeaponId.Shotgun: return new Color(1f, 0.7f, 0.3f);
                case WeaponId.Sniper: return new Color(0.65f, 0.85f, 1f);
                case WeaponId.Dmr: return new Color(1f, 0.8f, 0.45f);
                case WeaponId.Smg: return new Color(1f, 0.95f, 0.6f);
                default: return new Color(1f, 0.9f, 0.5f);
            }
        }

        /// <summary>Procedural report for a weapon (clips in Sfx.Init).</summary>
        private static string ShotClip(WeaponId w)
        {
            switch (w)
            {
                case WeaponId.Shotgun: return "shotgun";
                case WeaponId.Smg: return "smg";
                case WeaponId.Dmr: return "dmr";
                case WeaponId.Sniper: return "sniper";
                default: return "shot";
            }
        }

        /// <summary>Upward camera kick per shot, by weapon class. Tuned up
        /// from the first pass (0.5° on the rifle): at 120 Hz the old values
        /// read as almost no recoil at all.</summary>
        private static float RecoilKick(WeaponId w)
        {
            switch (w)
            {
                case WeaponId.Shotgun: return 2.8f;
                case WeaponId.Sniper: return 3.4f;
                case WeaponId.Dmr: return 2.0f;
                case WeaponId.Smg: return 0.55f;
                case WeaponId.Pistol: return 1.2f;
                default: return 0.95f;
            }
        }

        private static float RecoilMax(WeaponId w) =>
            w == WeaponId.Shotgun || w == WeaponId.Sniper ? 9f
            : w == WeaponId.Smg ? 6.5f : 7.5f;

        private void OnRemoteFired(int shooter, float ox, float oy, float oz,
            float dx, float dy, float dz, int hitId)
        {
            Vector3 dir = new Vector3(dx, dy, dz).normalized;

            // The SHOOTER's weapon drives tracer colour + gunshot sound
            // (earlier this read the victim's weapon — wrong on hits).
            WeaponId w = WeaponId.Rifle;
            var shooterV = Remotes.TryGetValue(shooter, out var sv) ? sv : null;
            if (shooterV != null) w = shooterV.Weapon;
            else if (shooter == MyId && Local != null) w = Local.DisplayWeapon;

            Vector3 end;
            if (hitId >= 0 && Remotes.TryGetValue(hitId, out var victim))
                end = victim.transform.position + Vector3.up * 1.1f;
            else if (hitId <= -2 && _vehViews.TryGetValue(Rules.VehicleIdFromHit(hitId), out var hv))
                end = hv.Pos + Vector3.up * 0.9f;
            else if (shooter == MyId && Local != null)
                end = Local.transform.position + Vector3.up * 1.4f + dir * 30f;
            else end = new Vector3(ox, oy, oz) + dir * 40f;

            Tracers.Spawn(new Vector3(ox, oy, oz), end, TraceColor(w));

            Vector3 sPos = shooter == MyId && Local != null
                ? Local.transform.position
                : (shooterV != null ? shooterV.transform.position : new Vector3(ox, oy, oz));
            if (shooterV != null) shooterV.MuzzleFlash();
            else if (shooter == MyId && Local != null) Local.Visual?.MuzzleFlash();
            Sfx.PlayAt(ShotClip(w), sPos, 0.85f);

            if (hitId == MyId) DamageFlash = Mathf.Max(DamageFlash, 0.35f);
        }

        /* ================================================================
         *  Host: sim event wiring + state transitions
         * ================================================================ */

        /// <summary>Bank the finished match into <see cref="Profile"/> once.
        /// Both host and client run this from their own scoreboard, so every
        /// player levels up for the round they actually played.</summary>
        private void TickProgress()
        {
            if (State != GameState.Finished)
            {
                // A new round begins in Playing/Countdown; arm the award again.
                if (State == GameState.Playing || State == GameState.Countdown)
                    _progressAwarded = false;
                return;
            }
            if (_progressAwarded || Sim == null) return;
            _progressAwarded = true;

            var s = StatOf(MyId);
            bool won = Sim.HasWinner && Sim.Winner == MyTeam;
            Profile.Award(s.Kills, s.Deaths, s.Dmg, won, Sim.IsDraw, Solo);
        }

        private void DetectStateChanges()
        {
            if (Sim == null) return;

            if (Sim.State != State)
            {
                State = Sim.State;
                StateTimer = Sim.StateTimer;
                if (State == GameState.Finished)
                {
                    // Hold the results screen open before the auto-lobby.
                    Sim.StateTimer = 14f;
                    StateTimer = 14f;
                }
                Server.Broadcast(Proto.EvStateChanged(State, StateTimer));

                if (State == GameState.Playing)
                {
                    Stats.Clear();
                    if (Sim.Mode == MatchMode.Royale)
                    {
                        Sim.GeneratePickups();
                        RebuildPickupVisuals();
                    }
                    ClearVehicleVisuals();
                    Server.Broadcast(Proto.EvMatchStarted(Sim.Seed, 3f));
                    KillFeed.Clear();
                    Banner("FIGHT!", 2f);
                    Sfx.Play("start");

                    // Teleport local player to its spawn.
                    var ps = Server.Local;
                    Local.SetAliveAt(ps.X, ps.Y, ps.Z, ps.Yaw);
                }
                else if (State == GameState.Lobby)
                {
                    ClearPickupVisuals();
                    _lastCountdown = -1;
                    CountdownSec = -1;
                    // Fresh seed for the next round.
                    _seed = (uint)Environment.TickCount ^ (uint)Time.frameCount * 2654435761u;
                    Sim.Seed = _seed;

                    // Solo practice has no lobby to return to. PLAY AGAIN is
                    // consumed right after this call; if it was not pressed,
                    // leave the match and go back to the menu.
                    if (Solo && !PlayAgainQueued)
                    {
                        BackToMenu();
                        return;
                    }
                }
                else if (State == GameState.Playing)
                {
                    _lastCountdown = -1;
                }
            }

            StateTimer = Sim.StateTimer;
        }

        /// <summary>Wire MatchSim events → network broadcasts (host only).</summary>
        public void WireHostEvents()
        {
            if (Sim == null) return;

            Sim.OnDamage += (victim, attacker, amount) =>
            {
                if (attacker != null) AddDamage(attacker.Id, amount);
                Server.Broadcast(Proto.EvDamaged(victim.Id, attacker?.Id ?? -1, amount, victim.Hp));
                if (victim.Id == MyId)
                {
                    DamageFlash = 1f;
                    if (attacker != null)
                        MarkDamageFrom(new Vector3(attacker.X, attacker.Y, attacker.Z));
                    Sfx.Play("hurt", 0.9f);
                }
                else if (Remotes.TryGetValue(victim.Id, out var v)) v.FlashDamage();

                if (attacker != null && attacker.Id == MyId && victim.Id != MyId)
                {
                    Hitmarker = 0.22f;
                    Sfx.Play("hit", 0.8f);
                }
            };

            Sim.OnKill += (victim, killer) =>
            {
                AddKill(victim.Id, killer?.Id ?? -1);
                if (killer != null && killer.Id == MyId && victim.Id != MyId)
                    SetElim(victim.Name);
                string kn = killer != null ? killer.Name : "THE ZONE";
                AddKillFeed(kn + "  >  " + victim.Name);
                Server.Broadcast(Proto.EvKilled(victim.Id, killer?.Id ?? -1));
                Vector3 pos = new Vector3(victim.X, victim.Y, victim.Z);
                Sfx.PlayAt("kill", pos, 0.85f);
                if (victim.Id == MyId) Local?.SetDead();
                else if (Remotes.TryGetValue(victim.Id, out var v)) v.Alive = false;
            };

            Sim.OnRespawn += p =>
            {
                Server.Broadcast(Proto.EvRespawned(p.Id, p.X, p.Z, p.Yaw));
                if (p.Id == MyId) Local?.SetAliveAt(p.X, p.Y, p.Z, p.Yaw);
                else if (Remotes.TryGetValue(p.Id, out var v)) v.ResetVisual(p.X, p.Y, p.Z, p.Yaw);
            };

            Sim.OnMatchEnd += (winner, reason) =>
            {
                bool draw = Sim.IsDraw;
                Server.Broadcast(Proto.EvMatchEnded(winner, draw, reason));
                string text = draw ? "DRAW!"
                    : winner == Team.Alpha ? "ALPHA WINS!" : "BRAVO WINS!";
                Banner(text + "\n" + (reason == EndReason.ZoneTime ? "zone time"
                        : reason == EndReason.ScoreLimit ? "score limit"
                        : reason == EndReason.TimeLimit ? "time limit"
                        : "elimination"), 5f);
                Sfx.Play("end");
            };

            Sim.OnArmorBroke += p =>
            {
                Server.Broadcast(Proto.EvArmorBroke(p.Id));
                if (p.Id == MyId) { Banner("VEST BROKEN", 1.2f); Sfx.Play("hurt", 0.7f); }
            };

            Sim.OnDowned += (victim, attacker) =>
            {
                string an = attacker != null ? attacker.Name : "THE ZONE";
                AddKillFeed(an + " knocked " + victim.Name);
                Server.Broadcast(Proto.EvDowned(victim.Id, attacker?.Id ?? -1));
                if (victim.Id == MyId)
                {
                    Banner("YOU ARE DOWN", 2f);
                    DamageFlash = 1f;
                    if (attacker != null)
                        MarkDamageFrom(new Vector3(attacker.X, attacker.Y, attacker.Z));
                    Sfx.Play("hurt", 1f);
                }
                else
                {
                    Vector3 pos = new Vector3(victim.X, victim.Y, victim.Z);
                    Sfx.PlayAt("kill", pos, 0.75f);
                    if (Remotes.TryGetValue(victim.Id, out var v))
                    {
                        v.Downed = true;
                        v.FlashDamage();
                    }
                }
                if (attacker != null && attacker.Id == MyId && victim.Id != MyId)
                {
                    Hitmarker = 0.22f;
                    Sfx.Play("hit", 0.9f);
                }
            };

            Sim.OnRevived += (target, rescuer) =>
            {
                AddKillFeed(rescuer.Name + " revived " + target.Name);
                Server.Broadcast(Proto.EvRevived(target.Id, rescuer.Id));
                if (target.Id == MyId || rescuer.Id == MyId) Sfx.Play("heal", 1f);
                if (target.Id == MyId && Local != null)
                {
                    Banner("REVIVED!", 1.5f);
                    Local.Visual.Downed = false;
                }
                else if (Remotes.TryGetValue(target.Id, out var v))
                {
                    v.Downed = false;
                    v.RevivePct = 0;
                }
                if (rescuer.Id == MyId && Local != null) Local.ReviveTargetId = -1;
            };

            Sim.OnReviveChannel += (rescuer, targetId, started) =>
            {
                Server.Broadcast(Proto.EvReviveState(rescuer.Id, targetId, started));
                if (rescuer.Id == MyId && Local != null)
                    Local.ReviveTargetId = started ? targetId : -1;
            };

            Sim.OnGrenadeExploded += g =>
            {
                Server.Broadcast(Proto.EvGrenadeExploded(g.X, g.Y, g.Z));
                SpawnBoom(new Vector3(g.X, g.Y, g.Z));
            };

            // Vehicles: the host never gets its own broadcasts back, so its
            // local rider is driven from Sim state in TickVehicleFrame while
            // remote riders are mirrored from these events (clients) or from
            // ApplyRemoteExact (host).
            Sim.OnVehicleEnter += (veh, rider, seat) =>
            {
                Server.Broadcast(Proto.EvVehicleEnter(veh.Id, rider.Id, seat));
                Sfx.PlayAt("click", new Vector3(rider.X, rider.Y, rider.Z), 0.7f);
            };

            Sim.OnVehicleExit += (veh, rider) =>
            {
                Server.Broadcast(Proto.EvVehicleExit(veh.Id, rider.Id));
                Sfx.PlayAt("click", new Vector3(rider.X, rider.Y, rider.Z), 0.6f);
            };

            Sim.OnVehicleDestroyed += (veh, attacker) =>
            {
                Server.Broadcast(Proto.EvVehicleDestroyed(
                    veh.Id, attacker?.Id ?? -1, veh.X, veh.Z));
                SpawnBoom(new Vector3(veh.X, 1.1f, veh.Z));
                AddKillFeed((attacker != null ? attacker.Name : "THE ZONE")
                    + " wrecked a ride");
                if (attacker != null && attacker.Id == MyId)
                    Banner("VEHICLE DESTROYED", 1.2f);
            };

            Sim.OnAirdropSpawned += pk =>
            {
                // Host already holds the crate (SpawnAirdrop added it) — it
                // just needs its visual, then the wire payload for clients.
                AddPickupVisual(pk);
                AddKillFeed("AIRDROP INCOMING");
                Sfx.Play("zone", 0.5f);
                Server.Broadcast(Proto.EvAirdropSpawned(pk.Id, pk.X, pk.Y, pk.Z,
                    (byte)pk.Kind, pk.Level,
                    pk.Gun != null ? (byte)pk.Gun.Base : (byte)0,
                    pk.Gun != null ? (byte)pk.Gun.Rarity : (byte)0,
                    pk.Gun != null ? pk.Gun.Attachments : (byte)0,
                    pk.Falling));
            };

            Sim.OnAirdropLanded += (id, y) =>
            {
                // Sim state already landed locally; clients get the snap.
                Server.Broadcast(Proto.EvAirdropLanded(id, y));
            };

            Sim.OnItemBought += (p, offer) =>
            {
                Server.Broadcast(Proto.EvItemBought(p.Id, offer));
                if (p.Id == MyId) BuyFeedback(offer);
            };

            Sim.OnAbilityUsed += (p, cls) =>
            {
                Server.Broadcast(Proto.EvAbilityUsed(p.Id, cls));
                AbilityFeedback(p.Id, cls);
            };

            Sim.OnStreakUsed += (p, idx, x, z) =>
            {
                Server.Broadcast(Proto.EvStreakUsed(p.Id, (byte)idx, x, z));
                StreakFeedback(p.Id, idx, x, z, isHost: true);
            };

            Sim.OnStrikeBoom += (x, z) =>
                SpawnBoom(new Vector3(x, 1.1f, z));

            Sim.OnHeal += (p, amount) =>
            {
                if (amount <= 0f) return;
                if (p.Id == MyId) Sfx.Play("heal", 0.9f);
            };
        }

        /* ================================================================
         *  Vehicles
         * ================================================================ */

        /// <summary>Refresh hull targets from a host sim pass or a snapshot.
         /// The host copies exactly; clients keep a smoothed pose so 20 Hz
         /// updates still drive and ride smoothly.</summary>
        private void SyncVehicles(IReadOnlyList<Proto.SnapVehicle> list)
        {
            // Drop hulls that vanished (match reset).
            if (_vehViews.Count > 0)
            {
                var stale = new List<int>();
                foreach (var kv in _vehViews)
                {
                    bool live = false;
                    foreach (var v in list) if (v.Id == kv.Key) { live = true; break; }
                    if (!live) stale.Add(kv.Key);
                }
                foreach (var id in stale)
                {
                    _vehViews.Remove(id);
                    if (_vehicleVisuals.TryGetValue(id, out var vis) && vis != null)
                        Destroy(vis.gameObject);
                    _vehicleVisuals.Remove(id);
                }
            }

            foreach (var s in list)
            {
                if (!_vehViews.TryGetValue(s.Id, out var view))
                {
                    view = new VehView();
                    _vehViews[s.Id] = view;
                }
                view.TargetPos = new Vector3(s.X, s.Y, s.Z);
                view.TargetYaw = s.Yaw;
                view.TargetSpeed = s.Speed;
                view.TargetHp = s.Hp;
                view.TargetActive = s.Active;
                if (!view.Seeded)
                {
                    view.Seeded = true;
                    view.Pos = view.TargetPos;
                    view.Yaw = view.TargetYaw;
                    view.Speed = view.TargetSpeed;
                    view.Hp = view.TargetHp;
                    view.Active = view.TargetActive;
                }
                if (Mode == AppMode.Host) // the host owns exact state
                {
                    view.Pos = view.TargetPos;
                    view.Yaw = view.TargetYaw;
                    view.Speed = view.TargetSpeed;
                    view.Hp = view.TargetHp;
                    view.Active = view.TargetActive;
                }
            }
        }

        private void SyncVehiclesFromSim()
        {
            if (Sim == null) return;
            _snapVehicles.Clear();
            foreach (var v in Sim.Vehicles)
                _snapVehicles.Add(new Proto.SnapVehicle
                {
                    Id = v.Id, X = v.X, Y = v.Y, Z = v.Z,
                    Yaw = v.Yaw, Speed = v.Speed, Hp = v.Hp, Active = v.Active,
                });
            SyncVehicles(_snapVehicles);
        }

        /// <summary>Per frame: smooth the hulls, keep their visuals and the
        /// local rider in step, then work out the mount hint + steering feed.</summary>
        private void TickVehicleFrame(float dt)
        {
            if (Mode == AppMode.Menu || Sim == null)
            {
                DrivingVehicle = -1;
                EnterHintVehicle = -1;
                return;
            }

            foreach (var kv in _vehViews)
            {
                var v = kv.Value;
                if (!v.Seeded) continue;
                float k = 1f - Mathf.Exp(-16f * dt);
                v.Pos = Vector3.Lerp(v.Pos, v.TargetPos, k);
                v.Yaw = Mathf.LerpAngle(v.Yaw, v.TargetYaw, k);
                v.Speed = Mathf.Lerp(v.Speed, v.TargetSpeed, k);
                v.Hp = Mathf.Lerp(v.Hp, v.TargetHp, k);
                v.Active = v.TargetActive;
            }

            foreach (var kv in _vehViews)
            {
                if (!_vehicleVisuals.TryGetValue(kv.Key, out var vis) || vis == null)
                {
                    vis = VehicleVisual.Create(kv.Key, _vehicleRoot);
                    _vehicleVisuals[kv.Key] = vis;
                }
                var v = kv.Value;
                vis.transform.position = v.Pos;
                vis.transform.rotation = Quaternion.Euler(0f, v.Yaw, 0f);
                vis.ApplyState(v.Active, v.Hp, v.Speed, v.Yaw, dt);
            }

            // Which hull am I aboard? The host reads its own sim state,
            // clients mirror their snapshot row.
            int driving = Mode == AppMode.Host
                ? (Server != null && Server.Local != null ? Server.Local.VehicleId : -1)
                : _localVehicleId;
            if (driving >= 0 && !_vehViews.ContainsKey(driving)) driving = -1;
            DrivingVehicle = driving;

            // Paint the car the local player is driving with their locker
            // finish (visual only; the shared world state is untouched).
            if (driving >= 0 && _vehicleVisuals.TryGetValue(driving, out var dv)
                && dv != null)
                dv.SetPaint(Settings.SkinVehicle);

            if (Local != null)
            {
                if (driving != _prevDrivingVehicle)
                {
                    SetRiding(driving >= 0);
                    _prevDrivingVehicle = driving;
                }
                if (driving >= 0 && _vehViews.TryGetValue(driving, out var mine))
                {
                    Local.transform.position = mine.Pos; // hull owns the transform
                    LocalVehicleSpeed = mine.Speed;
                    LocalVehicleHp = mine.Hp;
                }
                else
                {
                    LocalVehicleSpeed = 0f;
                    LocalVehicleHp = Rules.VehicleHp;
                }
            }

            // Pull the third-person camera back so the whole car fits.
            if (_rig != null)
            {
                bool riding = DrivingVehicle >= 0;
                _rig.Distance = riding ? 6.6f : 4.6f;
                _rig.Height = riding ? 2.3f : 1.55f;
                // FPP applies on foot only — at the wheel the hull owns the
                // view. Also keeps body/viewmodel state in sync every frame.
                _rig.Fpp = Fpp && !riding && Local != null && Mode != AppMode.Menu;

                // ADS: only on foot, alive and not paused. Feeds the camera
                // zoom here and the tighter spread inside TryFire.
                bool canAim = !riding && Local != null && Local.Alive
                              && !Local.DisplayDowned && !Paused
                              && State == GameState.Playing;
                Local.Aiming = canAim && InputManager.AimActive;
                _rig.Aim = Local.Aiming;
                // Per-weapon zoom: the sniper pulls down hardest, the SMG
                // barely zooms so close fights stay readable.
                _rig.FovAim = Local.DisplayWeapon == WeaponId.Sniper ? 20f
                    : Local.DisplayWeapon == WeaponId.Dmr ? 34f
                    : Local.DisplayWeapon == WeaponId.Smg ? 56f
                    : 46f;

                // TPP aim pose: the gun rises to the eye and squares up so
                // the optic sits beside the crosshair (the HUD reticle does
                // the precise aiming; this makes the zoom read as AIMING,
                // not as a shoulder peek). Smoothed, FPP body is hidden.
                _aimPose = Mathf.MoveTowards(_aimPose,
                    Local.Aiming && !Fpp ? 1f : 0f, Time.deltaTime * 9f);

                // Sprint lowers the gun across the chest; reloading tilts it
                // muzzle-down so the mag well reads. Both yield to ADS.
                _sprintPose = Mathf.MoveTowards(_sprintPose,
                    Local.Sprinting && !Fpp && !Local.Aiming ? 1f : 0f,
                    Time.deltaTime * 8f);
                _reloadPose = Mathf.MoveTowards(_reloadPose,
                    Local.IsReloading && !Fpp && !Local.Aiming ? 1f : 0f,
                    Time.deltaTime * 6f);

                if (Local.Visual != null && Local.Visual.GunPivot != null)
                {
                    var gp = Local.Visual.GunPivot;
                    // The operator's arms follow the same blends as the gun.
                    Local.Visual.AimPose = _aimPose;
                    Local.Visual.SprintPose = _sprintPose;
                    Local.Visual.ReloadPose = _reloadPose;
                    Vector3 hold = Vector3.Lerp(GunPivotHip, GunPivotAim, _aimPose);
                    hold = Vector3.Lerp(hold, GunPivotSprint, _sprintPose);
                    hold = Vector3.Lerp(hold, GunPivotReload, _reloadPose);
                    // Weapon recoil: a short shove back/up that decays. The
                    // camera climb is applied separately in CameraRig; this is
                    // what the player sees on the model itself.
                    hold += new Vector3(0f, 0.03f * _gunKick, -0.09f * _gunKick);
                    gp.localPosition = hold;
                    if (gp.childCount > 0)
                    {
                        Quaternion cant = Quaternion.Slerp(
                            Quaternion.Euler(0f, 15f, 0f),
                            Quaternion.Euler(0f, 3f, 0f), _aimPose);
                        cant = Quaternion.Slerp(cant,
                            Quaternion.Euler(-24f, 24f, 0f), _sprintPose);
                        cant = Quaternion.Slerp(cant,
                            Quaternion.Euler(34f, 12f, -8f), _reloadPose);
                        cant = cant * Quaternion.Euler(-7f * _gunKick, 0f, 0f);
                        gp.GetChild(0).localRotation = cant;
                    }
                }
                _rig.Recoil = Local.Aiming ? _recoil * 0.7f : _recoil;
                _rig.RecoilYaw = Local.Aiming ? _recoilYaw * 0.7f : _recoilYaw;
                _rig.Sprint = !_rig.Fpp && Local.Sprinting && !Local.Aiming;
                SyncViewState();
            }

            // Footsteps: cadence follows the actual move state, so walking,
            // sprinting and strafing all read through audio. The local player
            // and every remote both emit them (remotes via TickRemoteAudio).
            bool stepping = !Paused && State == GameState.Playing && Local.Alive
                            && !Local.Driving && Local.Grounded && Local.Moving;
            if (stepping)
            {
                _stepAcc += dt;
                float gap = Local.Sprinting ? 0.33f : 0.52f;
                if (_stepAcc >= gap)
                {
                    _stepAcc = 0f;
                    Sfx.Play("step", Local.Sprinting ? 0.34f : 0.22f,
                        UnityEngine.Random.Range(0.9f, 1.12f));
                }
            }
            else _stepAcc = 0f;

            // Landing thud: LocalPlayer records the impact speed when a fall
            // ends; a short hop is below its threshold and stays silent.
            if (!Paused && State == GameState.Playing && Local != null
                && Local.LandImpact > 0f)
            {
                float impact = Local.LandImpact;
                Local.LandImpact = 0f;
                Sfx.Play("land", Mathf.Clamp01(0.25f + impact * 0.05f), 1f);
            }

            UpdateEnterHint();
            if (DrivingVehicle >= 0) SendVehicleInput(dt);
        }

        /// <summary>Mount/dismount for the local player (E key or the
        /// contextual ENTER/EXIT touch button).</summary>
        private void ToggleVehicle()
        {
            if (State != GameState.Playing || Local == null || !Local.Alive
                || Local.DisplayDowned)
                return;

            if (DrivingVehicle >= 0)
            {
                if (Mode == AppMode.Host) Server.LocalExitVehicle();
                else Net?.Send(Proto.ExitVehicle());
                Sfx.Play("click", 0.6f);
                return;
            }

            int id = EnterHintVehicle;
            if (id < 0) return;
            if (Mode == AppMode.Host) Server.LocalEnterVehicle(id);
            else Net?.Send(Proto.EnterVehicle(id));
            Sfx.Play("click", 0.6f);
        }

        /// <summary>Feed the stick to the hull: the host applies it straight
        /// to its own sim, clients send it at the normal client rate.</summary>
        private void SendVehicleInput(float dt)
        {
            if (Local == null) return;
            float steer = InputManager.Move.x;
            float throttle = InputManager.Move.y;
            if (Mode == AppMode.Host)
            {
                Server.LocalVehicleInput(steer, throttle);
                return;
            }
            _vehInputAcc += dt;
            if (_vehInputAcc < 1f / Rules.ClientSendHz) return;
            _vehInputAcc = 0f;
            Net?.Send(Proto.VehicleInput(steer, throttle));
        }

        /// <summary>Nearest intact hull within mounting reach.</summary>
        private void UpdateEnterHint()
        {
            EnterHintVehicle = -1;
            if (Local == null || State != GameState.Playing) return;
            if (!Local.Alive || Local.DisplayDowned || DrivingVehicle >= 0) return;
            if (_vehViews.Count == 0) return;

            Vector3 me = Local.transform.position;
            float best = Rules.VehicleEnterRangeSq;
            int bestId = -1;
            foreach (var kv in _vehViews)
            {
                var v = kv.Value;
                if (!v.Active) continue;
                float dx = me.x - v.Pos.x, dz = me.z - v.Pos.z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= best) { best = d2; bestId = kv.Key; }
            }
            EnterHintVehicle = bestId;
        }

        /// <summary>Hide the local soldier while it rides inside a hull (the
        /// car becomes the avatar) and stop its CharacterController fighting
        /// the hull's collision. Stepping out resumes both at the sim's exit
        /// point (host) or the latest snapshot row (client).</summary>
        private void SetRiding(bool riding)
        {
            if (Local == null) return;
            Local.Driving = riding;
            SyncViewState();

            if (riding)
            {
                if (Local.Ctrl != null) Local.Ctrl.enabled = false;
                Banner("AT THE WHEEL — STICK/WASD TO DRIVE, E TO EXIT", 2.4f);
                Sfx.Play("start", 0.8f);
                return;
            }

            Vector3 p = Mode == AppMode.Host && Server != null && Server.Local != null
                ? new Vector3(Server.Local.X, Server.Local.Y, Server.Local.Z)
                : _localSnapPos;
            if (Local.Ctrl != null) Local.Ctrl.enabled = false;
            Local.transform.position = p;
            if (Local.Ctrl != null) Local.Ctrl.enabled = true;
        }

        /// <summary>The third-person body shows only on foot and out of FPP;
        /// the first-person arms/gun show only while FPP is active and not
        /// driving (the hull owns the view at the wheel). Cheap enough to
        /// run every frame; also called from ToggleFpp/SetRiding.</summary>
        private void SyncViewState()
        {
            if (Local != null && Local.Visual != null)
            {
                bool showBody = DrivingVehicle < 0 && !Fpp
                                && (_rig == null || _rig.CameraDistance > 1.45f);
                if (Local.Visual.gameObject.activeSelf != showBody)
                    Local.Visual.gameObject.SetActive(showBody);
            }

            bool showView = Fpp && DrivingVehicle < 0 && Local != null
                            && Mode != AppMode.Menu;
            if (showView) EnsureFpView();
            if (_fpView != null && _fpView.gameObject.activeSelf != showView)
                _fpView.gameObject.SetActive(showView);
            if (showView) SyncFpWeapon();
        }

        /// <summary>TPP ↔ FPP. Persisted; the HUD button calls this directly,
        /// the desktop V key arrives via InputManager.FppQueued.</summary>
        public void ToggleFpp()
        {
            Fpp = !Fpp;
            PlayerPrefs.SetInt("fpp", Fpp ? 1 : 0);
            PlayerPrefs.Save();
            SyncViewState();
        }

        /// <summary>Blocky first-person arms + rifle parented to the camera —
        /// same primitive art style as the rest of the world. Built once,
        /// toggled with SyncViewState.</summary>
        private void EnsureFpView()
        {
            if (_fpView != null || _rig == null) return;
            var root = new GameObject("FpView").transform;
            root.SetParent(_rig.transform, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;

            // Sleeve picks up the player's locker outfit but desaturated —
            // a saturated team blue at 0.6 m reads as a wall, not an arm.
            Color sleeve = new Color(0.22f, 0.25f, 0.31f);
            var vis = Local != null ? Local.Visual : null;
            if (vis != null)
            {
                Skins.Outfit(vis.Team, vis.Outfit, out _, out _, out _,
                    out Color sl, out _);
                sleeve = Color.Lerp(sl, new Color(0.14f, 0.15f, 0.18f), 0.78f);
            }
            var skin = new Color(0.86f, 0.65f, 0.50f);

            // Arms + hands group: hidden while aiming down sights, because at
            // the zoomed FOV they fill half the screen and their job (thumbs
            // on the gun) is invisible anyway.
            var arms = new GameObject("fp_arms").transform;
            arms.SetParent(root, false);

            void ArmPart(string name, Vector3 localPos, Vector3 scale, Color c,
                Vector3? euler = null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(arms, false);
                go.transform.localPosition = localPos;
                go.transform.localEulerAngles = euler ?? Vector3.zero;
                go.transform.localScale = scale;
                go.GetComponent<Renderer>().sharedMaterial = Fx.Std(c);
            }

            // Arms reach up from the bottom edge of the frame (their lower end
            // deliberately off-screen) to the grip/handguard. Coordinates are
            // gun-local: these parts are re-parented under the active gun so
            // they follow every bob, sprint tuck and reload tilt.
            // One bent right arm (forearm + upper arm) from the bottom-right
            // corner up to the grip, so it reads as an arm instead of a
            // board propped under the gun. The support hand sits on the
            // handguard; its forearm hides behind the receiver.
            ArmPart("armR1", new Vector3(0.085f, -0.30f, -0.05f),
                new Vector3(0.105f, 0.105f, 0.50f), sleeve, new Vector3(118f, -43f, 0f));
            ArmPart("armR2", new Vector3(0.25f, -0.69f, -0.24f),
                new Vector3(0.115f, 0.115f, 0.46f), sleeve, new Vector3(127f, -43f, 0f));
            ArmPart("handR", new Vector3(0.012f, -0.10f, 0.05f),
                new Vector3(0.10f, 0.10f, 0.10f), skin);
            ArmPart("handL", new Vector3(0f, -0.035f, 0.50f),
                new Vector3(0.095f, 0.095f, 0.095f), skin);

            _fpArms = arms;
            _fpArmsOn = true;

            _fpView = root;
            root.gameObject.SetActive(false);
            SyncFpWeapon();
        }

        private GameObject _fpGun;
        private Transform _fpArms;
        private bool _fpArmsOn = true;
        private float _fpAim;                  // smoothed 0..1 ADS blend
        private float _fpHoldSprint;           // smoothed FPP sprint tuck
        private float _fpHoldReload;           // smoothed FPP reload tilt
        private float _bobT;                   // viewmodel walk-bob phase
        private float _aimPose;                // smoothed TPP raise-to-eye blend

        /// <summary>Local player's gun-anchor poses: relaxed hip carry vs the
        /// raised shoulder-aim (optic toward the crosshair).</summary>
        private static readonly Vector3 GunPivotHip = new Vector3(0.34f, 1.25f, 0.34f);
        private static readonly Vector3 GunPivotAim = new Vector3(0.30f, 1.48f, 0.40f);
        private static readonly Vector3 GunPivotSprint = new Vector3(0.32f, 1.14f, 0.28f);
        private static readonly Vector3 GunPivotReload = new Vector3(0.30f, 1.18f, 0.30f);
        private float _sprintPose;             // smoothed lowered-weapon blend
        private float _reloadPose;             // smoothed reload-tilt blend
        private float _stepAcc;                // footstep cadence accumulator
        private static readonly Vector3 FpGunHip = new Vector3(0.26f, -0.23f, 0.98f);
        private Vector3 _fpSightLocal = new Vector3(0f, 0.1f, 0.3f);
        private const float FpGunBaseScale = 0.85f;
        private const float FpSightDist = 0.62f;  // eye relief while aiming
        private WeaponId _fpGunWeapon = WeaponId.None;
        private byte _fpGunRarity = 255;
        private int _fpGunSkin = -1;

        /// <summary>Per-frame viewmodel presentation: the hands tuck away and
        /// the gun slides to the sights while aiming. The gun is also scaled
        /// by the FOV ratio, because the viewmodel shares the world camera —
        /// without it a 46° ADS zoom turned the receiver into a wall of grey.</summary>
        private void UpdateFpView()
        {
            if (_fpView == null || !_fpView.gameObject.activeSelf) return;

            float want = _rig != null && _rig.Aim ? 1f : 0f;
            _fpAim = Mathf.MoveTowards(_fpAim, want, Time.deltaTime * 8f);

            if (_fpArms != null)
            {
                bool on = _fpAim < 0.5f;
                if (_fpArmsOn != on)
                {
                    _fpArmsOn = on;
                    _fpArms.gameObject.SetActive(on);
                }
            }

            if (_fpGun != null)
            {
                float fovScale = 1f;
                if (_rig != null && _rig.FovFpp > 1f)
                {
                    float t = Mathf.Tan(_rig.CurrentFov * 0.5f * Mathf.Deg2Rad)
                            / Mathf.Tan(_rig.FovFpp * 0.5f * Mathf.Deg2Rad);
                    fovScale = Mathf.Clamp(t, 0.45f, 1.15f);
                }
                float scale = FpGunBaseScale * fovScale;

                // Aim pose: optic on the screen axis. The gun squares up
                // (no yaw cant) and positions itself so the sight marker
                // lands exactly at (0, 0, eyeRelief) — dead centre.
                Vector3 aimPos = new Vector3(0f, 0f, FpSightDist)
                               - scale * _fpSightLocal;
                var aimRot = Quaternion.identity;

                _fpGun.transform.localPosition =
                    Vector3.Lerp(FpGunHip, aimPos, _fpAim);
                _fpGun.transform.localRotation =
                    Quaternion.Slerp(Quaternion.Euler(0f, -3f, 0f), aimRot, _fpAim);

                // Hold poses (never while aiming): sprint tucks the gun low
                // and across the chest, reloading tips the muzzle down.
                bool holdable = Local != null && _fpAim < 0.05f;
                float sprint = holdable && Local.Sprinting ? 1f : 0f;
                float reload = holdable && Local.IsReloading ? 1f : 0f;
                _fpHoldSprint = Mathf.MoveTowards(_fpHoldSprint, sprint,
                    Time.deltaTime * 9f);
                _fpHoldReload = Mathf.MoveTowards(_fpHoldReload, reload,
                    Time.deltaTime * 7f);
                if (_fpHoldSprint > 0f || _fpHoldReload > 0f)
                {
                    _fpGun.transform.localPosition +=
                        new Vector3(0.03f, -0.10f, -0.04f) * _fpHoldSprint
                        + new Vector3(0f, -0.03f, 0.01f) * _fpHoldReload;
                    _fpGun.transform.localRotation *=
                        Quaternion.Euler(-20f * _fpHoldSprint + 24f * _fpHoldReload,
                                         10f * _fpHoldSprint + 8f * _fpHoldReload,
                                         8f * _fpHoldSprint - 6f * _fpHoldReload);
                }

                // Walk bob: a small figure-eight so the viewmodel feels
                // attached to the body. Fades out while aiming, speeds up on a
                // sprint. Cheap sin/cos, no extra objects.
                if (Local != null && Local.Moving && Local.Grounded
                    && !Local.Aiming && Mode != AppMode.Menu)
                {
                    _bobT += Time.deltaTime * (Local.Sprinting ? 10f : 6.6f);
                    float amp = 0.013f * (Local.Sprinting ? 1.5f : 1f);
                    _fpGun.transform.localPosition += new Vector3(
                        Mathf.Cos(_bobT) * amp * 0.8f,
                        Mathf.Abs(Mathf.Sin(_bobT)) * amp, 0f);
                    _fpGun.transform.localRotation *=
                        Quaternion.Euler(Mathf.Sin(_bobT * 2f) * amp * 120f,
                                         0f,
                                         Mathf.Cos(_bobT) * amp * 70f);
                }
                else _bobT = 0f;
                _fpGun.transform.localScale = Vector3.one * scale;
            }
        }

        /// <summary>First-person gun follows the ACTIVE weapon, its rarity
        /// accent and the player's chosen finish — a looted SMG used to
        /// render as the starter rifle in FPP.</summary>
        private void SyncFpWeapon()
        {
            if (_fpView == null || Local == null) return;
            var w = Local.DisplayWeapon;
            var gun = Local.DisplayGun;
            byte rarity = gun != null ? (byte)gun.Rarity : (byte)0;
            int finish = Settings.SkinWeapon;
            if (_fpGun != null && w == _fpGunWeapon && rarity == _fpGunRarity
                && finish == _fpGunSkin)
                return;

            _fpGunWeapon = w;
            _fpGunRarity = rarity;
            _fpGunSkin = finish;

            // Detach the arm rig first — it lives under the current gun and
            // would otherwise be destroyed along with it.
            if (_fpArms != null) _fpArms.SetParent(_fpView, false);
            if (_fpGun != null) Destroy(_fpGun);
            _fpGun = null;
            if (w == WeaponId.None)
            {
                if (_fpArms != null) { _fpArms.gameObject.SetActive(false); _fpArmsOn = false; }
                return;
            }

            _fpGun = PlayerVisual.BuildGunModel(w, rarity, false, finish);
            _fpGun.name = "fp_gun";
            var sight = _fpGun.transform.Find("sight");
            _fpSightLocal = sight != null ? sight.localPosition
                : new Vector3(0f, 0.1f, 0.3f);
            _fpGun.transform.SetParent(_fpView, false);
            _fpGun.transform.localPosition = FpGunHip;
            _fpGun.transform.localRotation = Quaternion.Euler(0f, -3f, 0f);
            _fpGun.transform.localScale = Vector3.one * FpGunBaseScale;
            foreach (var c in _fpGun.GetComponentsInChildren<Collider>()) Destroy(c);
            // Arms live under the gun so the hands stay welded to the
            // grip/handguard while it bobs, sprints and reloads.
            if (_fpArms != null)
            {
                _fpArms.SetParent(_fpGun.transform, false);
                _fpArms.localPosition = Vector3.zero;
                _fpArms.localRotation = Quaternion.identity;
                _fpArms.localScale = Vector3.one;
            }
        }

        private static void SetRiderVisible(PlayerVisual v, bool visible)
        {
            if (v == null) return;
            if (v.gameObject.activeSelf != visible) v.gameObject.SetActive(visible);
        }

        private void ClearVehicleVisuals()
        {
            foreach (var go in _vehicleVisuals.Values) if (go != null) Destroy(go);
            _vehicleVisuals.Clear();
            _vehViews.Clear();
            DrivingVehicle = -1;
            _prevDrivingVehicle = -1;
            _localVehicleId = -1;
            EnterHintVehicle = -1;
            LocalVehicleSpeed = 0f;
            LocalVehicleHp = Rules.VehicleHp;
            if (Local != null)
            {
                Local.Driving = false;
                if (Local.Ctrl != null) Local.Ctrl.enabled = true;
                if (Local.Visual != null) Local.Visual.gameObject.SetActive(true);
            }
            if (_rig != null) { _rig.Distance = 4.6f; _rig.Height = 1.55f; }
        }

        /* ================================================================
         *  Input → actions
         * ================================================================ */

        private void HandleGameInput(float dt)
        {
            if (Local == null || !Local.Alive) { ConsumeQueues(); return; }
            if (State == GameState.Finished) { ConsumeQueues(); return; }

            // Revive toggle — checked before the downed gate so the queue
            // never sticks (a downed player's press is dropped inside).
            if (InputManager.ReviveQueued)
            {
                InputManager.ReviveQueued = false;
                ToggleRevive();
            }

            // Mount/dismount — also before the downed gate for the same
            // reason (a downed player's press is dropped inside ToggleVehicle).
            if (InputManager.EnterQueued)
            {
                InputManager.EnterQueued = false;
                ToggleVehicle();
            }

            // Buy station — before the downed gate so the press never sticks
            // (TryBuyFromUI drops it when shopping is impossible anyway).
            if (InputManager.BuyQueued >= 0)
            {
                int offer = InputManager.BuyQueued;
                InputManager.BuyQueued = -1;
                TryBuyFromUI(offer);
            }

            // Class ability — same reason: ToggleAbility re-checks every
            // gate itself, so a blocked press is simply consumed.
            if (InputManager.AbilityQueued)
            {
                InputManager.AbilityQueued = false;
                ToggleAbility();
            }

            // Killstreaks: keys 6-8 or the HUD tiles queue an index.
            if (InputManager.StreakQueued >= 0)
            {
                int streak = InputManager.StreakQueued;
                InputManager.StreakQueued = -1;
                UseStreak(streak);
            }

            // Downed (DBNO): crawl only — no fire, reload, swap, throw, heal.
            if (Local.DisplayDowned) { ConsumeQueues(); return; }

            // At the wheel: steering only. No shooting, swapping, healing or
            // throwing from a hull — dismount to fight (Rules blocks it too).
            if (DrivingVehicle >= 0) { ConsumeQueues(); return; }

            // Weapon swap: toggles between the two slots (CODM-style).
            if (InputManager.SwitchQueued)
            {
                InputManager.SwitchQueued = false;
                byte next = Local.DisplaySlot == 0 ? (byte)1 : (byte)0;
                bool moved = false;
                if (Mode == AppMode.Host)
                {
                    Server.LocalSwitch(next);
                    moved = true;
                }
                else
                {
                    if ((next == 0 ? Local.Gun1 : Local.Gun2).Base != WeaponId.None)
                    {
                        Local.ActiveSlot = next;
                        Local.ReloadLeft = 0f;
                        Local.MedkitLeft = 0f;
                        Net?.Send(Proto.SwitchSlot(next));
                        moved = true;
                    }
                }
                // An empty second slot is a real outcome, not a click: say so.
                Sfx.Play(moved ? "switch" : "deny", moved ? 0.7f : 0.55f);
            }

            if (InputManager.ReloadQueued)
            {
                InputManager.ReloadQueued = false;
                if (Local.StartReloadPrediction()) Sfx.Play("reload", 0.75f);
            }

            if (InputManager.GrenadeQueued)
            {
                InputManager.GrenadeQueued = false;
                ThrowGrenade();
            }

            if (InputManager.MedkitQueued)
            {
                InputManager.MedkitQueued = false;
                UseMedkit();
            }

            if (InputManager.FireHeld) TryFire();
        }

        /// <summary>Throw along the camera's aim (slight up-bias added by the
        /// sim). Host applies directly; clients request.</summary>
        private void ThrowGrenade()
        {
            if (State != GameState.Playing || Local.DisplayDowned
                || Local.DisplayGrenades <= 0) return;
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 d = cam.transform.forward;
            if (Mode == AppMode.Host) Server.LocalThrow(d.x, d.y, d.z);
            else Net?.Send(Proto.ThrowGrenade(d.x, d.y, d.z));
            Sfx.Play("throw", 0.7f);
        }

        private void UseMedkit()
        {
            if (State != GameState.Playing || Local.DisplayDowned) return;
            if (Local.DisplayReviveTargetId >= 0) return; // channels don't stack
            if (Local.DisplayMedkits <= 0) return;
            if (Local.DisplayMedkitLeft > 0f) return;
            if (Local.DisplayHp >= Rules.PlayerMaxHp) return;
            if (Mode == AppMode.Host) Server.LocalMedkit();
            else
            {
                Local.MedkitLeft = Rules.MedkitChannel;
                Net?.Send(Proto.UseMedkit());
            }
            Sfx.Play("click", 0.5f);
        }

        private void ConsumeQueues()
        {
            InputManager.SwitchQueued = false;
            InputManager.ReloadQueued = false;
            InputManager.GrenadeQueued = false;
            InputManager.MedkitQueued = false;
            InputManager.ReviveQueued = false;
            InputManager.EnterQueued = false;
            InputManager.BuyQueued = -1;
            InputManager.AbilityQueued = false;
            InputManager.StreakQueued = -1;
        }

        /// <summary>Nearest downed teammate within revive reach (for the
        /// prompt + touch button); -1 when there's nobody to pick up.</summary>
        public int ReviveTargetHint = -1;

        private void UpdateReviveHint()
        {
            ReviveTargetHint = -1;
            if (Local == null || State != GameState.Playing) return;
            if (!Local.Alive || Local.DisplayDowned) return;
            if (DrivingVehicle >= 0) return; // sealed inside a hull

            // Self-heal a stale channel prediction: if the target vanished
            // (disconnect — no event for that) or is already up, drop it.
            if (Local.DisplayReviveTargetId >= 0)
            {
                bool live = Remotes.TryGetValue(Local.DisplayReviveTargetId, out var ch)
                    && ch != null && ch.Downed;
                if (!live && Mode == AppMode.Client) Local.ReviveTargetId = -1;
                return; // busy channeling — no new hint
            }

            Vector3 me = Local.transform.position;
            float best = Rules.ReviveRangeSq;
            foreach (var kv in Remotes)
            {
                var v = kv.Value;
                if (v == null || !v.Alive || !v.Downed || v.Team != Local.Team) continue;
                Vector3 d = v.transform.position - me;
                float d2 = d.x * d.x + d.y * d.y + d.z * d.z;
                if (d2 <= best) { best = d2; ReviveTargetHint = kv.Key; }
            }
        }

        /// <summary>Nearest buy station within reach (drives the menu and
        /// the key/row input); -1 when there's no shop to use.</summary>
        public int BuyStationHint = -1;

        private void UpdateBuyStationHint()
        {
            BuyStationHint = -1;
            InputManager.BuyMenuOpen = false;
            if (Sim == null || State != GameState.Playing || Local == null) return;
            if (Rules.IsRespawnMode(Sim.Mode)) return; // no economy in respawn modes
            if (!Local.Alive || Local.DisplayDowned) return;
            if (DrivingVehicle >= 0) return; // sealed inside a hull

            Vector3 me = Local.transform.position;
            float best = Rules.BuyRangeSq;
            for (int i = 0; i < Sim.Stations.Count; i++)
            {
                var st = Sim.Stations[i];
                float dx = me.x - st.X, dz = me.z - st.Z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= best) { best = d2; BuyStationHint = i; }
            }
            InputManager.BuyMenuOpen = BuyStationHint >= 0;
        }

        /// <summary>Purchase an offer from the station the hint picked.
        /// The host applies and broadcasts immediately; clients send the
        /// request and hear back through EvItemBought (the granted state
        /// itself rides the next snapshot).</summary>
        public void TryBuyFromUI(int offer)
        {
            if (State != GameState.Playing || Local == null || BuyStationHint < 0) return;
            if (!Local.Alive || Local.DisplayDowned || DrivingVehicle >= 0) return;
            if (Mode == AppMode.Host)
                Sim.TryBuy(Local.State, BuyStationHint, offer);
            else
                Net?.Send(Proto.Buy(BuyStationHint, offer));
        }

        /// <summary>Lobby class pick — the host applies it directly, clients
        /// ask the host; the choice rides back on the next snapshot.</summary>
        public void PickClass(int cls)
        {
            if (State != GameState.Lobby || Local == null) return;
            if (cls < 0 || cls >= Rules.ClassCount) return;
            if (Mode == AppMode.Host && Local.State != null)
                Local.State.ClassId = (byte)cls;
            else
                Net?.Send(Proto.PickClass((byte)cls));
            Sfx.Play("click", 0.5f);
        }

        /// <summary>Call a killstreak. Host: applied + broadcast from
        /// WireHostEvents; client: send the intent with the current aim point
        /// (the host re-validates and clamps it).</summary>
        public void UseStreak(int idx)
        {
            if (State != GameState.Playing || Local == null || Local.State == null)
                return;
            if (idx < 0 || idx >= Streaks.Count) return;
            StreakTarget(out float tx, out float tz);
            if (Mode == AppMode.Host)
            {
                if (Sim != null) Sim.UseStreak(Local.State, idx, tx, tz);
            }
            else
            {
                Net?.Send(Proto.UseStreak((byte)idx, tx, tz));
            }
            Sfx.Play("click", 0.6f);
        }

        /// <summary>Ground point under the crosshair (airstrike target).
        /// Falls back to 45 m straight ahead when aiming at the sky.</summary>
        private void StreakTarget(out float x, out float z)
        {
            x = Local != null ? Local.transform.position.x : 0f;
            z = Local != null ? Local.transform.position.z : 0f;
            var cam = _rig != null ? _rig.transform
                : (Camera.main != null ? Camera.main.transform : null);
            if (cam == null) return;
            if (Physics.Raycast(cam.position, cam.forward, out var hit, 300f,
                    ~((1 << 8) | (1 << 9)), QueryTriggerInteraction.Ignore))
            {
                x = hit.point.x;
                z = hit.point.z;
            }
            else
            {
                x += cam.forward.x * 45f;
                z += cam.forward.z * 45f;
            }
        }

        /// <summary>Feedback + client-side airstrike booms. The host gets one
        /// OnStrikeBoom callback per bomb, so it must not schedule a second
        /// cosmetic run; clients only have the single used event.</summary>
        private void StreakFeedback(int playerId, int idx, float x, float z, bool isHost)
        {
            if (idx < 0 || idx >= Streaks.Count) return;
            string nm = Streaks.Names[idx];
            if (playerId == MyId)
            {
                Banner(nm + (idx == Streaks.Strike ? "  INBOUND" : "  ONLINE"), 1.8f);
                Sfx.Play("start", 0.7f);
            }
            else if (playerId >= 0)
                AddKillFeed(NameOf(playerId) + "  ·  " + nm);

            if (idx == Streaks.Strike && !isHost) ScheduleStrike(x, z);
        }

        private readonly List<(float t, float x, float z)> _strikeFx =
            new List<(float, float, float)>();

        private void ScheduleStrike(float x, float z)
        {
            float t0 = Time.time + Streaks.StrikeDelay;
            for (int i = 0; i < Streaks.StrikeBombs; i++)
            {
                float off = (i - (Streaks.StrikeBombs - 1) * 0.5f)
                            * Streaks.StrikeSpacing;
                _strikeFx.Add((t0 + i * Streaks.StrikeStep, x + off, z));
            }
        }

        private void TickStreakFx()
        {
            for (int i = _strikeFx.Count - 1; i >= 0; i--)
            {
                var s = _strikeFx[i];
                if (Time.time < s.t) continue;
                SpawnBoom(new Vector3(s.x, 1.1f, s.z));
                _strikeFx.RemoveAt(i);
            }
        }

        /// <summary>Activate the class ability (C key / touch button).
        /// The host applies and broadcasts immediately; clients send the
        /// request and hear back through EvAbilityUsed.</summary>
        public void ToggleAbility()
        {
            if (State != GameState.Playing || Local == null) return;
            if (!Local.Alive || Local.DisplayDowned || DrivingVehicle >= 0) return;
            if (Mode == AppMode.Host)
                Sim.UseAbility(Local.State);
            else
                Net?.Send(Proto.UseAbility());
        }

        /// <summary>Start/stop the revive channel on the nearest downed
        /// teammate. The host validates every tick and answers with an
        /// EvReviveState event; clients show the channel only once it lands.</summary>
        private void ToggleRevive()
        {
            if (State != GameState.Playing || Local == null || !Local.Alive
                || Local.DisplayDowned)
                return;

            if (Local.DisplayReviveTargetId >= 0)
            {
                if (Mode == AppMode.Host) Server.LocalRevive(-1, false);
                else
                {
                    Local.ReviveTargetId = -1; // optimistic stop (host confirms)
                    Net?.Send(Proto.Revive(-1, false));
                }
                return;
            }

            int target = ReviveTargetHint;
            if (target < 0) return;
            if (Mode == AppMode.Host) Server.LocalRevive(target, true);
            else Net?.Send(Proto.Revive(target, true));
            Sfx.Play("click", 0.6f);
        }

        /// <summary>Raycast-based hitscan with weapon spread; shotgun fires a
        /// pellet burst. Host validates and applies; clients request.</summary>
        private void TryFire()
        {
            if (Local == null || !Local.Alive || State != GameState.Playing) return;
            if (Local.DisplayDowned) return; // DBNO: no shooting from the floor
            if (Local.Driving) return;       // no shooting from a moving hull
            if (Paused) return;
            if (Local.DisplayCooldown > 0f || Local.IsReloading) return;
            if (Local.DisplayAmmo <= 0)
            {
                if (Local.StartReloadPrediction()) Sfx.Play("reload", 0.75f);
                return;
            }

            var gun = Local.DisplayGun;
            var def = gun.Def;
            var cam = Camera.main;
            if (cam == null) return;

            Vector3 origin = cam.transform.position;
            Vector3 baseDir = cam.transform.forward;
            // ADS trades the wide hip cone for the tight aimed cone, and
            // bloom adds whatever sustained fire has opened on top.
            float baseSpread = (Local.Aiming ? gun.AdsSpread : gun.Spread) * 0.45f;
            float spread = baseSpread + _bloom;

            int bestId = -1;
            float bestDist = gun.Range;
            int bestPellets = 0;
            bool bestHead = false;

            // Hulls ride in the same raycast but report negative hit ids.
            int bestVehId = -1;
            float bestVehDist = gun.Range;
            int bestVehPellets = 0;

            const int aimMask = ~(1 << 9); // everything except own body

            for (int i = 0; i < def.Pellets; i++)
            {
                Vector3 dir = baseDir;
                if (spread > 0.01f)
                {
                    dir = Quaternion.Euler(
                        UnityEngine.Random.Range(-spread, spread),
                        UnityEngine.Random.Range(-spread, spread), 0f) * baseDir;
                }

                if (!Physics.Raycast(origin, dir, out RaycastHit hit, def.Range,
                        aimMask, QueryTriggerInteraction.Ignore))
                    continue;

                var v = hit.collider.GetComponentInParent<PlayerVisual>();
                if (v == null || v.IsLocal || !v.Alive)
                {
                    var hv = hit.collider.GetComponentInParent<VehicleVisual>();
                    if (hv != null && hv.Active)
                    {
                        if (hv.Id == bestVehId)
                        {
                            bestVehPellets++;
                            if (hit.distance < bestVehDist) bestVehDist = hit.distance;
                        }
                        else if (bestVehId == -1 || hit.distance < bestVehDist)
                        {
                            bestVehId = hv.Id;
                            bestVehPellets = 1;
                            bestVehDist = hit.distance;
                        }
                    }
                    continue;
                }

                // Tally pellets per victim; keep the target with the most hits.
                if (v.Id == bestId)
                {
                    bestPellets++;
                    if (hit.distance < bestDist) bestDist = hit.distance;
                    bestHead |= hit.point.y - v.transform.position.y >= 1.45f;
                }
                else if (bestId == -1 || hit.distance < bestDist)
                {
                    if (v.Id != bestId) bestPellets = 0;
                    bestId = v.Id;
                    bestPellets++;
                    bestDist = hit.distance;
                    bestHead = hit.point.y - v.transform.position.y >= 1.45f;
                }
            }

            // The closer of the two candidates wins (a player can stand
            // behind a hull, and a hull can block a player shot).
            if (bestVehId >= 0 && (bestId == -1 || bestVehDist < bestDist))
            {
                bestId = Rules.VehicleHitId(bestVehId);
                bestDist = bestVehDist;
                bestPellets = Mathf.Max(1, bestVehPellets);
                bestHead = false;
                Hitmarker = 0.22f; // hulls fire no Damaged event back
            }

            // Muzzle: right of camera, slightly down.
            Vector3 muzzle = origin + cam.transform.forward * 0.6f
                           + cam.transform.right * 0.25f - cam.transform.up * 0.12f;
            Vector3 end = bestId != -1
                ? origin + baseDir * bestDist
                : origin + baseDir * gun.Range;

            int pelletsOnTarget = bestId != -1 ? Mathf.Max(1, bestPellets) : 0;

            Local.FireCooldown = gun.FireInterval;

            if (Mode == AppMode.Host)
            {
                Server.LocalFire(muzzle.x, muzzle.y, muzzle.z,
                    baseDir.x, baseDir.y, baseDir.z,
                    bestId, bestHead, bestDist, pelletsOnTarget);
            }
            else
            {
                Net?.Send(Proto.Fire(gun.Base,
                    muzzle.x, muzzle.y, muzzle.z,
                    baseDir.x, baseDir.y, baseDir.z,
                    bestId, bestHead, bestDist, pelletsOnTarget));
                Local.Ammo--;
                if (Local.Ammo <= 0 && Local.Reserve > 0)
                    Local.ReloadLeft = gun.ReloadTime;
            }

            Tracers.Spawn(muzzle, end, TraceColor(def.Id));
            Local.Visual?.MuzzleFlash();
            Sfx.Play(ShotClip(def.Id),
                Mode == AppMode.Host ? 1f : 0.9f,
                UnityEngine.Random.Range(0.95f, 1.05f));

            // Recoil climb: short upward kick per shot, held while the
            // trigger stays hot so sustained fire walks up (CODM feel) and
            // eases back once you let off.
            float kick = RecoilKick(def.Id);
            float kickMax = RecoilMax(def.Id);
            _recoil = Mathf.Min(_recoil + kick, kickMax);
            // A little alternating side-sway keeps long bursts from climbing
            // in one perfectly straight line (CODM-style pattern).
            _recoilYaw += UnityEngine.Random.Range(-0.30f, 0.30f) * kick;
            _recoilYaw = Mathf.Clamp(_recoilYaw, -3.5f, 3.5f);
            _recoilHold = 0.18f;
            _gunKick = 1f; // weapon-model shove, on top of the camera climb

            // Bloom: each shot opens the cone, aimed fire much less. Capped
            // relative to the weapon's own base cone so a shotgun cannot
            // become useless after three shells.
            float bloomGain = BloomGain(def.Id) * (Local.Aiming ? 0.35f : 1f);
            _bloom = Mathf.Min(_bloom + bloomGain, baseSpread * 2.2f + 1.6f);
        }

        /// <summary>How much the cone opens per shot, by weapon class.</summary>
        private static float BloomGain(WeaponId w)
        {
            switch (w)
            {
                case WeaponId.Shotgun: return 1.10f;
                case WeaponId.Sniper: return 0.95f;
                case WeaponId.Dmr: return 0.40f;
                case WeaponId.Smg: return 0.30f;
                case WeaponId.Pistol: return 0.34f;
                default: return 0.24f;   // rifle: predictable spray
            }
        }

        /* ================================================================
         *  Pickups
         * ================================================================ */

        private bool InPickupRange(LocalPlayer p, MatchSim.Pickup pk)
        {
            float dx = p.transform.position.x - pk.X;
            float dy = (p.transform.position.y + 0.9f) - pk.Y;
            float dz = p.transform.position.z - pk.Z;
            return dx * dx + dy * dy + dz * dz <= 2.2f * 2.2f;
        }

        /// <summary>Pure check: would collecting this pickup change anything?
        /// Mirrors MatchSim.ApplyLoot's rejections without mutating state.</summary>
        private bool WouldGain(MatchSim.Pickup pk)
        {
            var l = Local;
            if (l == null) return false;
            switch (pk.Kind)
            {
                case LootKind.Health:
                    return l.DisplayHp < Rules.PlayerMaxHp;
                case LootKind.Ammo:
                    return l.DisplayGun.Reserve < Rules.MaxReserveAmmo;
                case LootKind.Weapon:
                    // Auto-pick only with a free slot; both-full swaps come
                    // in a later phase with an explicit prompt.
                    return l.State != null
                        ? l.State.Gun1.Base == WeaponId.None || l.State.Gun2.Base == WeaponId.None
                        : l.Gun1.Base == WeaponId.None || l.Gun2.Base == WeaponId.None;
                case LootKind.Armor:
                {
                    int lvl = l.DisplayArmorLevel;
                    return pk.Level > lvl ||
                           (pk.Level == lvl && l.DisplayArmorHp < Rules.ArmorMaxHp[lvl]);
                }
                case LootKind.Helmet:
                    return pk.Level > l.DisplayHelmet;
                case LootKind.Grenade:
                    return l.DisplayGrenades < Rules.MaxGrenades;
                case LootKind.Medkit:
                    return l.DisplayMedkits < Rules.MaxMedkits;
                case LootKind.Credits:
                    return true;
                default:
                    return false;
            }
        }

        private static string RarityName(Rarity r)
        {
            switch (r)
            {
                case Rarity.Uncommon: return "UNCOMMON";
                case Rarity.Rare: return "RARE";
                case Rarity.Epic: return "EPIC";
                case Rarity.Legendary: return "LEGENDARY";
                default: return "COMMON";
            }
        }

        /// <summary>Toast text for a collected pickup (CODM-style).</summary>
        private static string LootLabel(MatchSim.Pickup pk)
        {
            switch (pk.Kind)
            {
                case LootKind.Weapon:
                    return pk.Gun != null
                        ? $"{RarityName(pk.Gun.Rarity)} {pk.Gun.Def.Name.ToUpper()}"
                        : "WEAPON";
                case LootKind.Armor: return $"LEVEL {pk.Level} VEST";
                case LootKind.Helmet: return $"LEVEL {pk.Level} HELMET";
                case LootKind.Grenade: return "GRENADE";
                case LootKind.Medkit: return "MEDKIT";
                case LootKind.Credits: return $"+{pk.Level} CREDITS";
                case LootKind.Health: return "MED PACK";
                case LootKind.Ammo: return "AMMO";
                default: return "LOOT";
            }
        }

        private void HostTryAutoCollect()
        {
            // Index loop, NOT foreach: TryCollect writes Pickups[idx] which
            // bumps the List enumerator version and would throw on MoveNext.
            for (int i = 0; i < Sim.Pickups.Count; i++)
            {
                var pk = Sim.Pickups[i];
                if (!pk.Active) continue;
                if (!InPickupRange(Local, pk)) continue;
                if (!WouldGain(pk)) continue;

                if (Server.LocalCollect(pk.Id))
                {
                    SetPickupVisual(pk.Id, false);
                    Sfx.Play("pickup");
                    Banner(LootLabel(pk), 1.1f);
                }
            }
        }

        private void ClientTryAutoCollect()
        {
            // Index loop — same enumerator-invalidation reason as the host.
            for (int i = 0; i < Sim.Pickups.Count; i++)
            {
                var pk = Sim.Pickups[i];
                if (!pk.Active) continue;
                if (!InPickupRange(Local, pk)) continue;
                if (!WouldGain(pk)) continue;

                Net?.Send(Proto.PickupCollect(pk.Id));
                SetSimPickupInactive(pk.Id);
                SetPickupVisual(pk.Id, false);
                Sfx.Play("pickup");
                Banner(LootLabel(pk), 1.1f);
            }
        }

        private void ClientOnPickupTaken(int pickupId, int playerId)
        {
            bool mine = playerId == MyId;
            bool wasActive = false;
            if (Sim != null)
            {
                int idx = Sim.Pickups.FindIndex(k => k.Id == pickupId);
                if (idx >= 0)
                {
                    wasActive = Sim.Pickups[idx].Active;
                    if (wasActive)
                    {
                        var pk = Sim.Pickups[idx];
                        pk.Active = false;
                        pk.RespawnIn = Rules.PickupRespawnSec;
                        Sim.Pickups[idx] = pk;
                    }
                }
            }
            SetPickupVisual(pickupId, false);
            if (mine && wasActive)
            {
                Sfx.Play("pickup");
                int idx = Sim.Pickups.FindIndex(k => k.Id == pickupId);
                if (idx >= 0) Banner(LootLabel(Sim.Pickups[idx]), 1.1f);
            }
        }

        private void SetSimPickupInactive(int pickupId)
        {
            int idx = Sim.Pickups.FindIndex(k => k.Id == pickupId);
            if (idx < 0) return;
            var pk = Sim.Pickups[idx];
            if (!pk.Active) return;
            pk.Active = false;
            pk.RespawnIn = Rules.PickupRespawnSec;
            Sim.Pickups[idx] = pk;
        }

        private void RebuildPickupVisuals()
        {
            ClearPickupVisuals();
            if (Sim == null) return;
            foreach (var pk in Sim.Pickups) AddPickupVisual(pk);
            RebuildStationVisuals();
        }

        /// <summary>Buy stations: plinth, post, glowing offer screen. Built
        /// with the loot shapes so match restarts clean up the same way.</summary>
        private void RebuildStationVisuals()
        {
            foreach (var go in _stationVisuals) if (go != null) Destroy(go);
            _stationVisuals.Clear();
            if (Sim == null) return;
            foreach (var st in Sim.Stations)
            {
                var root = new GameObject("buystation_" + st.Id);
                root.transform.SetParent(_pickupRoot, false);
                root.transform.position = new Vector3(st.X, 0f, st.Z);
                LootPart(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.15f, 0f),
                    new Vector3(1.2f, 0.3f, 1.2f), new Color(0.16f, 0.17f, 0.2f));
                LootPart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1f, 0f),
                    new Vector3(0.7f, 1.4f, 0.7f), new Color(0.22f, 0.24f, 0.28f));
                LootPart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.35f, 0.36f),
                    new Vector3(0.56f, 0.5f, 0.06f), new Color(0.3f, 0.95f, 0.85f));
                LootPart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.95f, 0f),
                    new Vector3(0.9f, 0.12f, 0.9f), new Color(0.3f, 0.95f, 0.85f));
                _stationVisuals.Add(root);
            }
        }

        /// <summary>Create the visual for one pickup. Also used for crates
        /// that arrive mid-match via the AirdropSpawned event.</summary>
        private void AddPickupVisual(MatchSim.Pickup pk)
        {
            if (_pickupVisuals.ContainsKey(pk.Id)) return;
            // Root carries the shared spin+bob from SyncPickupVisuals;
            // children build the per-kind silhouette.
            var root = new GameObject("loot_" + pk.Kind);
            root.transform.SetParent(_pickupRoot, false);
            root.transform.position = new Vector3(pk.X, pk.Y, pk.Z);
            BuildLootShape(root.transform, pk);
            _pickupVisuals[pk.Id] = root;
        }

        private void BuildLootShape(Transform root, MatchSim.Pickup pk)
        {
            if (pk.Airdrop) { BuildAirdropShape(root, pk); return; }
            Color col = LootColor(pk);
            switch (pk.Kind)
            {
                case LootKind.Weapon: // actual gun model, rarity-tinted
                {
                    var gun = PlayerVisual.BuildGunModel(
                        pk.Gun != null ? pk.Gun.Base : WeaponId.Rifle,
                        pk.Gun != null ? (byte)pk.Gun.Rarity : (byte)0,
                        rarityTint: true);
                    gun.transform.SetParent(root, false);
                    gun.transform.localRotation = Quaternion.Euler(18f, 0f, 0f);
                    gun.transform.localScale = Vector3.one * 1.8f;
                    break;
                }

                case LootKind.Armor: // vest: body + shoulder yoke
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0f, 0f),
                        new Vector3(0.62f, 0.55f, 0.34f), col);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.30f, 0f),
                        new Vector3(0.68f, 0.16f, 0.38f), col * 0.75f);
                    break;

                case LootKind.Helmet: // dome + brim
                    LootPart(root, PrimitiveType.Sphere, new Vector3(0f, 0.05f, 0f),
                        new Vector3(0.5f, 0.44f, 0.5f), col);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, -0.08f, 0.14f),
                        new Vector3(0.42f, 0.08f, 0.3f), col * 0.75f);
                    break;

                case LootKind.Grenade: // sphere + spoon knob
                    LootPart(root, PrimitiveType.Sphere, new Vector3(0f, 0f, 0f),
                        new Vector3(0.34f, 0.34f, 0.34f), col);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.19f, 0f),
                        new Vector3(0.1f, 0.1f, 0.1f), new Color(0.25f, 0.25f, 0.25f));
                    break;

                case LootKind.Medkit:
                case LootKind.Health: // box + white cross
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0f, 0f),
                        new Vector3(0.52f, 0.4f, 0.38f), col);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.21f, 0f),
                        new Vector3(0.3f, 0.05f, 0.1f), Color.white);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.21f, 0f),
                        new Vector3(0.1f, 0.05f, 0.3f), Color.white);
                    break;

                case LootKind.Credits: // coin block
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0f, 0f),
                        new Vector3(0.42f, 0.42f, 0.42f), col,
                        Quaternion.Euler(20f, 0f, 0f));
                    break;

                default: // Ammo: box with a darker band
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0f, 0f),
                        new Vector3(0.48f, 0.32f, 0.34f), col);
                    LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0f, 0.18f),
                        new Vector3(0.4f, 0.24f, 0.04f), col * 0.6f);
                    break;
            }
        }

        /// <summary>Supply crate: rarity-tinted box with a cargo band, plus a
        /// parachute (canopy + four risers) that hides once it touches down.</summary>
        private void BuildAirdropShape(Transform root, MatchSim.Pickup pk)
        {
            Color crate = LootColor(pk); // Epic purple / Legendary gold

            // Crate body: box, mid band, lid latch.
            LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f),
                new Vector3(1.3f, 0.9f, 1.3f), crate);
            LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f),
                new Vector3(1.34f, 0.22f, 1.34f), crate * 0.45f);
            LootPart(root, PrimitiveType.Cube, new Vector3(0f, 0.94f, 0f),
                new Vector3(0.34f, 0.08f, 0.34f), new Color(0.14f, 0.14f, 0.15f));

            // Parachute — child of the crate root so it rides the fall, and
            // toggled off by SyncPickupVisuals the moment the crate lands.
            var chute = new GameObject("chute");
            chute.transform.SetParent(root, false);
            LootPart(chute.transform, PrimitiveType.Sphere, new Vector3(0f, 3.1f, 0f),
                new Vector3(3.2f, 1.2f, 3.2f), new Color(0.96f, 0.96f, 0.99f));
            LootPart(chute.transform, PrimitiveType.Sphere, new Vector3(0f, 3.45f, 0f),
                new Vector3(2.1f, 0.75f, 2.1f), crate * 0.85f);
            for (int i = 0; i < 4; i++)
            {
                float sx = (i == 0 || i == 3) ? 1f : -1f;   // +x corners first
                float sz = i < 2 ? 1f : -1f;
                // Line from the crate's top corner to the canopy rim:
                // midpoint + tilt of 26.4° off vertical, axis in the XZ plane.
                var axis = new Vector3(sz * 0.7071f, 0f, -sx * 0.7071f);
                LootPart(chute.transform, PrimitiveType.Cube,
                    new Vector3(sx * 0.84f, 1.72f, sz * 0.84f),
                    new Vector3(0.05f, 1.84f, 0.05f),
                    new Color(0.84f, 0.84f, 0.88f),
                    Quaternion.AngleAxis(26.4f, axis));
            }
            _chuteVisuals[pk.Id] = chute;
        }

        private static void LootPart(Transform root, PrimitiveType type, Vector3 pos,
            Vector3 scale, Color c, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>()); // bullets pass through
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = Fx.Std(c);
        }

        /// <summary>Minimap + world color per loot kind (weapons tint by rarity).</summary>
        public static Color LootColor(MatchSim.Pickup pk)
        {
            switch (pk.Kind)
            {
                case LootKind.Weapon:
                    switch (pk.Gun?.Rarity ?? Rarity.Common)
                    {
                        case Rarity.Uncommon: return new Color(0.35f, 0.9f, 0.45f);
                        case Rarity.Rare: return new Color(0.35f, 0.6f, 1f);
                        case Rarity.Epic: return new Color(0.75f, 0.4f, 1f);
                        case Rarity.Legendary: return new Color(1f, 0.6f, 0.15f);
                        default: return new Color(0.9f, 0.9f, 0.9f);
                    }
                case LootKind.Armor: return new Color(0.3f, 0.8f, 0.95f);
                case LootKind.Helmet: return new Color(0.6f, 0.75f, 0.9f);
                case LootKind.Grenade: return new Color(0.45f, 0.95f, 0.4f);
                case LootKind.Medkit: return new Color(1f, 0.45f, 0.55f);
                case LootKind.Credits: return new Color(1f, 0.85f, 0.25f);
                case LootKind.Health: return new Color(0.95f, 0.25f, 0.3f);
                case LootKind.Ammo: return new Color(0.95f, 0.85f, 0.25f);
                default: return Color.white;
            }
        }

        /* ---------------- grenades (visuals) ---------------- */

        private readonly Dictionary<int, GameObject> _grenadeVisuals =
            new Dictionary<int, GameObject>();

        /// <summary>Host: positions come from its own sim each frame.
        /// Client: rebuilt from snapshots.</summary>
        private void SyncGrenadeVisualsFromSim()
        {
            if (Sim == null) return;
            _snapGrenades.Clear();
            foreach (var g in Sim.Grenades)
                _snapGrenades.Add(new Proto.SnapGrenade
                { Id = g.Id, X = g.X, Y = g.Y, Z = g.Z });
            SyncGrenadeVisuals(_snapGrenades);
        }

        private readonly List<Proto.SnapGrenade> _snapGrenades =
            new List<Proto.SnapGrenade>();

        private void SyncGrenadeVisuals(List<Proto.SnapGrenade> list)
        {
            // Remove grenades that are gone (exploded).
            if (_grenadeVisuals.Count > 0)
            {
                var stale = new List<int>();
                foreach (var kv in _grenadeVisuals)
                {
                    bool live = false;
                    foreach (var g in list) if (g.Id == kv.Key) { live = true; break; }
                    if (!live) stale.Add(kv.Key);
                }
                foreach (var id in stale)
                {
                    if (_grenadeVisuals[id] != null) Destroy(_grenadeVisuals[id]);
                    _grenadeVisuals.Remove(id);
                }
            }

            foreach (var g in list)
            {
                if (!_grenadeVisuals.TryGetValue(g.Id, out var go) || go == null)
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Destroy(go.GetComponent<Collider>());
                    go.name = "grenade";
                    go.transform.SetParent(_pickupRoot, false);
                    go.transform.localScale = new Vector3(0.28f, 0.28f, 0.28f);
                    go.GetComponent<Renderer>().sharedMaterial =
                        Fx.Std(new Color(0.2f, 0.25f, 0.2f));
                    _grenadeVisuals[g.Id] = go;
                }
                go.transform.position = new Vector3(g.X, g.Y, g.Z);
            }
        }

        /// <summary>Expanding + fading sphere at the blast point.</summary>
        private void SpawnBoom(Vector3 pos)
        {
            Sfx.PlayAt("explosion", pos, 1f);
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.name = "boom";
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * 1.5f;
            go.GetComponent<Renderer>().sharedMaterial =
                Fx.Std(new Color(1f, 0.65f, 0.2f));
            var b = go.AddComponent<FxBubble>();
            b.Life = 0.4f;
            b.MaxScale = Rules.GrenadeRadius * 1.4f;
            b.Color = new Color(1f, 0.5f, 0.15f);
            if (Local != null && Vector3.Distance(Local.transform.position, pos) < 6f)
                DamageFlash = Mathf.Max(DamageFlash, 0.4f);
        }

        private void ClearGrenadeVisuals()
        {
            foreach (var go in _grenadeVisuals.Values) if (go != null) Destroy(go);
            _grenadeVisuals.Clear();
        }

        private void SyncPickupVisuals()
        {
            if (Sim == null) return;
            foreach (var pk in Sim.Pickups)
            {
                if (_pickupVisuals.TryGetValue(pk.Id, out var go) && go != null)
                {
                    // Falling crates are visible too — they're the whole
                    // point of watching the sky.
                    bool visible = pk.Active || pk.Falling;
                    if (go.activeSelf != visible) go.SetActive(visible);
                    if (!visible) continue;

                    // Parachute only exists while the crate is airborne.
                    if (_chuteVisuals.TryGetValue(pk.Id, out var chute)
                        && chute != null && chute.activeSelf != pk.Falling)
                        chute.SetActive(pk.Falling);

                    if (pk.Falling)
                    {
                        // Follow the fall exactly — no bob, no spin.
                        go.transform.position = new Vector3(pk.X, pk.Y, pk.Z);
                    }
                    else
                    {
                        go.transform.Rotate(0f, 60f * Time.deltaTime, 0f, Space.World);
                        go.transform.position = new Vector3(pk.X,
                            pk.Y + Mathf.Sin(Time.time * 3f + pk.Id) * 0.12f, pk.Z);
                    }
                }
            }
        }

        private void SetPickupVisual(int id, bool active)
        {
            if (_pickupVisuals.TryGetValue(id, out var go) && go != null)
                go.SetActive(active);
        }

        private void ClearPickupVisuals()
        {
            foreach (var go in _pickupVisuals.Values) if (go != null) Destroy(go);
            _pickupVisuals.Clear();
            foreach (var go in _chuteVisuals.Values) if (go != null) Destroy(go);
            _chuteVisuals.Clear();
        }

        /* ================================================================
         *  Small helpers
         * ================================================================ */

        public void StartMatchAsHost()
        {
            if (Mode == AppMode.Host && Sim != null && Sim.CanStart)
            {
                Sim.StartCountdown();
                Sfx.Play("click");
            }
        }

        public void Banner(string text, float seconds)
        {
            BannerText = text;
            BannerUntil = Time.time + seconds;
        }

        public void AddKillFeed(string line)
        {
            KillFeed.Add(new KeyValuePair<float, string>(Time.time, line));
            if (KillFeed.Count > 5) KillFeed.RemoveAt(0);
        }

        private void PruneKillFeed()
        {
            for (int i = KillFeed.Count - 1; i >= 0; i--)
                if (Time.time - KillFeed[i].Key > 6f) KillFeed.RemoveAt(i);
        }

        public string NameOf(int id)
        {
            if (id < 0) return "ZONE";
            if (id == MyId) return PlayerName;
            if (Remotes.TryGetValue(id, out var v)) return v.PlayerName;
            if (Mode == AppMode.Host && Sim != null)
            {
                var p = Sim.Find(id);
                if (p != null) return p.Name;
            }
            return "?";
        }
    }
}
