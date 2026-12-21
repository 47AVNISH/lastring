using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Layout of the touch controls, in GUI-design units (a virtual
    /// 1280-wide landscape canvas). Both the input hit-testing and the OnGUI
    /// drawing read these so visuals and logic always agree.</summary>
    public static class HudLayout
    {
        public static float Scale = 1f;   // screen px → GUI units
        public static float W = 1280f;    // GUI canvas size
        public static float H = 720f;

        // Top-left of the safe canvas in screen px (0,0 on desktop or any
        // screen without a notch). The GUI matrix translates here so nothing
        // renders under a phone's notch / rounded corners, and PxToGui
        // subtracts it so touch hit-tests land on the same pixels.
        public static Vector2 SafeOriginPx;

        public static void Update()
        {
            Scale = Mathf.Max(0.55f, Screen.width / 1280f);
            var sa = Screen.safeArea;
            // Guard: some DPI-scaled desktop windows report a "safe area" that
            // is not inside the screen at all (observed here: a 1920x1080
            // window with sa=(240,120,1920,1080)). Honouring that phantom
            // inset shifted the whole HUD away from its own IMGUI hit boxes —
            // drawn buttons and clicks disagreed by exactly that offset. A
            // real notch/cutout inset is always contained in the screen, so
            // anything outside it is discarded.
            if (sa.width <= 0f || sa.height <= 0f
                || sa.xMin < 0f || sa.yMin < 0f
                || sa.xMax > Screen.width + 0.5f || sa.yMax > Screen.height + 0.5f)
                sa = new Rect(0f, 0f, Screen.width, Screen.height);
            SafeOriginPx = new Vector2(sa.xMin, Screen.height - sa.yMax);
            W = sa.width / Scale;
            H = sa.height / Scale;
        }

        /// <summary>Screen px (Unity: origin bottom-left) → GUI units
        /// (origin = top-left of the safe canvas, y grows down). Every touch
        /// hit-test and screen-space projection must go through this —
        /// screen space and GUI space disagree about the Y direction.</summary>
        public static Vector2 PxToGui(Vector2 px) =>
            new Vector2((px.x - SafeOriginPx.x) / Scale,
                        (Screen.height - SafeOriginPx.y - px.y) / Scale);

        // Touch buttons. Centres and radii both come from HudConfig
        // (player-customisable, persisted), so drawing, hit-testing and the
        // layout editor always agree.
        public static float FireR => HudConfig.Radius((int)HudCtrl.Fire);
        public static float JumpR => HudConfig.Radius((int)HudCtrl.Jump);
        public static float ReloadR => HudConfig.Radius((int)HudCtrl.Reload);
        public static float SwitchR => HudConfig.Radius((int)HudCtrl.Switch);
        public static float GrenadeR => HudConfig.Radius((int)HudCtrl.Grenade);
        public static float MedkitR => HudConfig.Radius((int)HudCtrl.Medkit);
        public static float ReviveR => HudConfig.Radius((int)HudCtrl.Revive);
        public static float EnterR => HudConfig.Radius((int)HudCtrl.Enter);
        public static float AbilityR => HudConfig.Radius((int)HudCtrl.Ability);
        public static float AimR => HudConfig.Radius((int)HudCtrl.Aim);
        public static float ScoreR => HudConfig.Radius((int)HudCtrl.Score);
        public static float PauseR => HudConfig.Radius((int)HudCtrl.Pause);
        public static float FppR => HudConfig.Radius((int)HudCtrl.Fpp);
        public static float CrouchR => HudConfig.Radius((int)HudCtrl.Crouch);
        public static float ProneR => HudConfig.Radius((int)HudCtrl.Prone);
        public static float ShoulderR => HudConfig.Radius((int)HudCtrl.Shoulder);

        public static Vector2 FirePos => HudConfig.Pos((int)HudCtrl.Fire);
        public static Vector2 JumpPos => HudConfig.Pos((int)HudCtrl.Jump);
        public static Vector2 ReloadPos => HudConfig.Pos((int)HudCtrl.Reload);
        public static Vector2 SwitchPos => HudConfig.Pos((int)HudCtrl.Switch);
        public static Vector2 GrenadePos => HudConfig.Pos((int)HudCtrl.Grenade);
        public static Vector2 MedkitPos => HudConfig.Pos((int)HudCtrl.Medkit);
        public static Vector2 RevivePos => HudConfig.Pos((int)HudCtrl.Revive);
        public static Vector2 EnterPos => HudConfig.Pos((int)HudCtrl.Enter);
        public static Vector2 AbilityPos => HudConfig.Pos((int)HudCtrl.Ability);
        public static Vector2 AimPos => HudConfig.Pos((int)HudCtrl.Aim);
        // Scoreboard (K/D) button: top-right area, same top-origin GUI space
        // PxToGui produces (y grows down).
        public static Vector2 ScorePos => HudConfig.Pos((int)HudCtrl.Score);

        // Pause + view toggle are ordinary customisable controls now (same
        // HudConfig positions/radii as every thumb button), so a player can
        // move them out from under the K/D circle or wherever they prefer.
        public static Vector2 PausePos => HudConfig.Pos((int)HudCtrl.Pause);
        public static Vector2 FppPos => HudConfig.Pos((int)HudCtrl.Fpp);
        public static Vector2 CrouchPos => HudConfig.Pos((int)HudCtrl.Crouch);
        public static Vector2 PronePos => HudConfig.Pos((int)HudCtrl.Prone);
        public static Vector2 ShoulderPos => HudConfig.Pos((int)HudCtrl.Shoulder);

        // Pause-menu rows. Must match HUD.DrawPause exactly; hit-tested in
        // InputManager so the menu stays usable even if IMGUI's canvas is
        // offset (see HUD note on the pause button).
        public static Rect PauseResumeRect => new Rect(W * 0.5f - 160f, H * 0.48f, 320f, 60f);
        public static Rect PauseSettingsRect => new Rect(W * 0.5f - 160f, H * 0.48f + 76f, 320f, 60f);
        public static Rect PauseLeaveRect => new Rect(W * 0.5f - 160f, H * 0.48f + 152f, 320f, 60f);
        public static Rect PauseCustomizeRect => new Rect(W * 0.5f - 160f, H * 0.48f + 228f, 320f, 60f);

        // HUD edit-mode toolbar (top centre). Drawn as labels, hit-tested
        // here like every other control.
        public static Rect EditDoneRect => new Rect(W * 0.5f + 12f, 12f, 150f, 48f);
        public static Rect EditResetRect => new Rect(W * 0.5f - 162f, 12f, 150f, 48f);

        // Size stepper (bottom-left, out of the way of the top toolbar).
        // The movement stick is not sampled while the editor is open.
        public static Rect EditMinusRect => new Rect(16f, H - 64f, 56f, 48f);
        public static Rect EditPlusRect => new Rect(80f, H - 64f, 56f, 48f);

        /// <summary>True when a GUI-space point sits on one of the buttons.</summary>
        public static bool OnButton(Vector2 gui)
        {
            return (gui - FirePos).sqrMagnitude <= FireR * FireR
                || (gui - JumpPos).sqrMagnitude <= JumpR * JumpR
                || (gui - ReloadPos).sqrMagnitude <= ReloadR * ReloadR
                || (gui - SwitchPos).sqrMagnitude <= SwitchR * SwitchR
                || (gui - GrenadePos).sqrMagnitude <= GrenadeR * GrenadeR
                || (gui - MedkitPos).sqrMagnitude <= MedkitR * MedkitR
                || (gui - RevivePos).sqrMagnitude <= ReviveR * ReviveR
                || (gui - EnterPos).sqrMagnitude <= EnterR * EnterR
                || (gui - AbilityPos).sqrMagnitude <= AbilityR * AbilityR
                || (gui - AimPos).sqrMagnitude <= AimR * AimR
                || (gui - ScorePos).sqrMagnitude <= ScoreR * ScoreR
                || (gui - PausePos).sqrMagnitude <= PauseR * PauseR
                || (gui - FppPos).sqrMagnitude <= FppR * FppR
                || (gui - CrouchPos).sqrMagnitude <= CrouchR * CrouchR
                || (gui - PronePos).sqrMagnitude <= ProneR * ProneR
                || (gui - ShoulderPos).sqrMagnitude <= ShoulderR * ShoulderR;
        }

        // Movement stick zone: left 45% of the screen, below 35% from top.
        public static float MoveZoneMaxX => W * 0.45f;
        public static float MoveZoneMinY => H * 0.35f;
        public const float MoveRadius = 96f;

        // Buy-station menu: left column under the minimap. Rows are
        // hit-tested in InputManager (never IMGUI buttons) so a tap can't
        // both buy and start the movement stick.
        public const float BuyPanelX = 16f;
        public const float BuyPanelY = 200f;
        public const float BuyRowW = 250f;
        public const float BuyRowH = 44f;
        public const float BuyRowGap = 6f;

        public static Rect BuyRowRect(int i) =>
            new Rect(BuyPanelX, BuyPanelY + i * (BuyRowH + BuyRowGap), BuyRowW, BuyRowH);

        /// <summary>True when a GUI-space point sits on one of the buy rows.</summary>
        public static bool TryBuyRow(Vector2 gui, out int index)
        {
            for (int i = 0; i < Rules.BuyOffers.Length; i++)
                if (BuyRowRect(i).Contains(gui)) { index = i; return true; }
            index = -1;
            return false;
        }
    }

    /// <summary>Unified input: twin-stick touch controls on mobile, WASD + mouse
    /// on desktop. Sampled once per frame from GameManager.Update.</summary>
    public static class InputManager
    {
        // Movement stick visuals (GUI units) for HUD drawing.
        public static bool MoveActive;
        public static Vector2 MoveOriginGui;
        public static Vector2 MoveKnobGui;
        public static Vector2 Move;            // final -1..1 (y+ = forward)

        public static Vector2 LookDelta;       // degrees this frame

        public static bool FireHeld;
        public static bool JumpQueued;
        public static bool ReloadQueued;
        public static bool SwitchQueued;
        public static bool GrenadeQueued;
        public static bool MedkitQueued;
        public static bool ReviveQueued;   // F key / contextual REVIVE button
        public static bool EnterQueued;    // E key / contextual ENTER-EXIT button
        public static int BuyQueued = -1;  // Alpha1-5 / menu row → offer index
        public static bool BuyMenuOpen;    // last frame: hint found a station
        public static bool AbilityQueued;  // C key / ability button press
        public static int StreakQueued = -1; // Alpha6-8 / streak tile press
        public static bool FppQueued;      // V key: TPP/FPP view toggle
        public static bool CrouchQueued;   // Ctrl / CROUCH button (toggle stance)
        public static bool ProneQueued;    // Z / PRONE button (toggle stance)
        public static bool ShoulderSwap;   // T / SHOULDER button (camera side)
        public static bool PauseQueued;    // touch pause button press
        public static int PauseChoice;     // pause menu: 1 resume / 2 settings / 3 leave / 4 customize
        // HUD layout edit mode (opened from pause). Turning it off drops any
        // in-flight drag, so reopening the editor can never resume a stale
        // finger or pinch from the last session.
        private static bool _hudEdit;
        public static bool HudEdit
        {
            get { return _hudEdit; }
            set
            {
                _hudEdit = value;
                if (!value) { _editDragId = -1; _editCtrl = -1; _editPinch0 = 0f; }
            }
        }
        public static int HudEditChoice;   // edit toolbar: 1 done / 2 reset / 3 size- / 4 size+
        public static int HudEditSelected = -1; // control the editor acts on
        // Last finger-down context, for the diag log (see GameManager.TapDiag).
        public static Vector2 LastTapPx;
        public static Vector2 LastTapGui;
        public static bool LastTapButton;
        public static float LastTapTime = -99f;
        public static bool AimHeld;        // RMB held (desktop ADS)
        public static bool AimToggle;      // ADS button toggled (touch ADS)
        public static bool ScoreHeld;      // TAB held (desktop scoreboard)
        public static bool ScoreToggle;    // K/D button toggled (touch)
        public static bool Sprint;

        /// <summary>True while the player wants to be aiming down sights.</summary>
        public static bool AimActive => AimHeld || AimToggle;

        public static bool TouchMode;
        public static bool TouchForced;        // F1: pin the mobile HUD on desktop
        public static bool InputSuppressed;    // pause overlay open

        public static float MouseSensitivity = 0.20f;
        public static float TouchSensitivity = 0.14f;

        // Gyroscope: 0 off, 1 always, 2 only while aiming down sights.
        // Applied by Settings.Apply(). Rate comes from the device gyro in
        // screen space, so the phone's physical orientation is already
        // accounted for (see SampleGyro).
        public static int GyroMode;
        public static float GyroSens = 1.2f;

        private static int _moveTouchId = -1;
        private static int _lookTouchId = -1;
        private static bool _synthDown;   // F1 preview: mouse button currently "touching"
        private static bool _gyroOn;
        private static int _editDragId = -1;
        private static int _editCtrl = -1;
        private static Vector2 _editGrab;
        private static float _editPinch0;    // two-finger pinch distance at grab
        private static float _editScale0 = 1f;

        /// <summary>The one touch shape the hit-test loop consumes — real
        /// fingers and the F1 mouse preview both map into it, so the preview
        /// exercises the exact same code path a phone would.</summary>
        private struct MiniTouch
        {
            public int fingerId;
            public Vector2 position;
            public TouchPhase phase;
        }
        private static Vector2 _moveOriginPx;
        private static Vector2 _lookLastPx;

        public static void ResetAll()
        {
            MoveActive = false;
            Move = Vector2.zero;
            LookDelta = Vector2.zero;
            FireHeld = false;
            JumpQueued = false;
            ReloadQueued = false;
            SwitchQueued = false;
            GrenadeQueued = false;
            MedkitQueued = false;
            ReviveQueued = false;
            EnterQueued = false;
            BuyQueued = -1;
            AbilityQueued = false;
            StreakQueued = -1;
            PauseQueued = false;
            FppQueued = false;
            CrouchQueued = false;
            ProneQueued = false;
            ShoulderSwap = false;
            PauseChoice = 0;
            HudEditChoice = 0;
            _moveTouchId = -1;
            _lookTouchId = -1;
            _synthDown = false;
            _editDragId = -1;
            _editCtrl = -1;
            _editPinch0 = 0f;
            _editScale0 = 1f;
            AimHeld = false;
            AimToggle = false;
            ScoreHeld = false;
            ScoreToggle = false;
        }

        public static void Sample()
        {
            HudLayout.Update();

            // F1 previews the mobile HUD on desktop (Phase E QA): forces the
            // touch layout on until pressed again — the auto-revert below
            // respects the flag so mouse movement doesn't instantly undo it.
            if (Input.GetKeyDown(KeyCode.F1))
            {
                TouchForced = !TouchForced;
                TouchMode = TouchForced;
            }

            // Touch switches to the mobile layout (desktop touch screens and
            // editors can test it); real mouse/keyboard input switches back,
            // so a touch-laptop never gets stuck in one scheme. Touch wins
            // while a finger is down, and phones keep touch mode for good —
            // they have no mouse to fall back to.
            if (Input.touchCount > 0) TouchMode = true;
            else if (!TouchForced && TouchMode && !Application.isMobilePlatform &&
                     (Input.anyKey ||
                      Mathf.Abs(Input.GetAxis("Mouse X")) > 0.01f ||
                      Mathf.Abs(Input.GetAxis("Mouse Y")) > 0.01f))
                TouchMode = false;

            LookDelta = Vector2.zero;
            if (InputSuppressed)
            {
                Move = Vector2.zero;
                MoveActive = false;
                FireHeld = false;
                JumpQueued = ReloadQueued = SwitchQueued = false;
                GrenadeQueued = MedkitQueued = ReviveQueued = EnterQueued = false;
                BuyQueued = -1;
                AbilityQueued = false;
                StreakQueued = -1;
                FppQueued = false;
                CrouchQueued = ProneQueued = false;
                PauseQueued = false;
                // Pause ate the gesture mid-touch: drop every tracked finger
                // so the menu close can't resume a stale drag (which left the
                // camera dead — or jumping wildly from an old position — the
                // first time pause/FPP was tapped on a phone).
                _moveTouchId = -1;
                _lookTouchId = -1;
                _synthDown = false;
                // Do NOT return: the pause menu's own rows are read here, for
                // the same reason the pause button is (IMGUI can miss taps on
                // a scaled canvas).
                if (HudEdit) SampleHudEdit();
                else SamplePausedTouch();
                return;
            }

            if (TouchMode) SampleTouch();
            else SampleDesktop();
            SampleGyro();
        }

        private static void SampleDesktop()
        {
            float ix = 0f, iz = 0f;
            if (Input.GetKey(KeyCode.W)) iz += 1f;
            if (Input.GetKey(KeyCode.S)) iz -= 1f;
            if (Input.GetKey(KeyCode.D)) ix += 1f;
            if (Input.GetKey(KeyCode.A)) ix -= 1f;
            Move = new Vector2(ix, iz);
            if (Move.sqrMagnitude > 1f) Move.Normalize();

            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (locked)
            {
                // Steady hand while aiming down sights.
                float sensMul = AimActive ? 0.55f : 1f;
                LookDelta = new Vector2(Input.GetAxis("Mouse X") * MouseSensitivity * 10f * sensMul,
                                        -Input.GetAxis("Mouse Y") * MouseSensitivity * 10f * sensMul);
                FireHeld = Input.GetMouseButton(0);
                AimHeld = Input.GetMouseButton(1);
            }
            else
            {
                FireHeld = false;
                AimHeld = false;
            }
            ScoreHeld = Input.GetKey(KeyCode.Tab);

            if (Input.GetKeyDown(KeyCode.Space)) JumpQueued = true;
            if (Input.GetKeyDown(KeyCode.R)) ReloadQueued = true;
            if (Input.GetKeyDown(KeyCode.Q)) SwitchQueued = true;
            if (Input.GetKeyDown(KeyCode.G)) GrenadeQueued = true;
            if (Input.GetKeyDown(KeyCode.H)) MedkitQueued = true;
            if (Input.GetKeyDown(KeyCode.F)) ReviveQueued = true;
            if (Input.GetKeyDown(KeyCode.E)) EnterQueued = true;
            if (Input.GetKeyDown(KeyCode.C)) AbilityQueued = true; // class ability
            if (Input.GetKeyDown(KeyCode.V)) FppQueued = true;     // TPP/FPP view
            if (Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl))
                CrouchQueued = true;                               // crouch toggle
            if (Input.GetKeyDown(KeyCode.Z)) ProneQueued = true;   // prone toggle
            if (Input.GetKeyDown(KeyCode.T)) ShoulderSwap = !ShoulderSwap; // camera side
            // Buy menu: keys 1-5 map straight into the offers array.
            for (int i = 0; i < Rules.BuyOffers.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) BuyQueued = i;
            // Killstreaks: keys 6-8, clear of the buy rows.
            for (int i = 0; i < Streaks.Count; i++)
                if (Input.GetKeyDown(KeyCode.Alpha6 + i)) StreakQueued = i;
            Sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Sprint && Move.magnitude > 0.9f) { /* sprint while moving */ }
        }

        /// <summary>Pause menu row hit-test, run while input is suppressed.
        /// Same rule as the pause/FPP buttons: never depend on IMGUI to see a
        /// finger, so RESUME can always be reached (a stuck pause menu is the
        /// worst possible bug on a phone with no Escape key).</summary>
        private static void SamplePausedTouch()
        {
            // Settings overlays the pause menu; those taps belong to it.
            if (HUD.SettingsOpen) return;

            Vector2 pos = default;
            bool down = false;
            // Any finger that just landed counts — not just touch 0 (a thumb
            // may already be resting on the screen when the menu opens).
            for (int i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                if (t.phase == TouchPhase.Began) { pos = t.position; down = true; break; }
            }
            if (!down)
            {
                if (Input.touchCount > 0) return;   // fingers down, none new
                if (!Input.GetMouseButtonDown(0)) return;
                pos = Input.mousePosition;
                down = true;
            }
            if (!down) return;

            Vector2 gui = HudLayout.PxToGui(pos);
            LastTapPx = pos;
            LastTapGui = gui;
            LastTapTime = Time.time;

            bool hit = false;
            if (HudLayout.PauseResumeRect.Contains(gui)) { PauseChoice = 1; hit = true; }
            else if (HudLayout.PauseSettingsRect.Contains(gui)) { PauseChoice = 2; hit = true; }
            else if (HudLayout.PauseLeaveRect.Contains(gui)) { PauseChoice = 3; hit = true; }
            else if (HudLayout.PauseCustomizeRect.Contains(gui)) { PauseChoice = 4; hit = true; }
            LastTapButton = hit;
        }

        /// <summary>HUD layout editor: drag any control to a new spot, RESET
        /// restores the shipped layout, DONE returns to the pause menu.
        /// Runs while input is suppressed (the game is paused), and reports
        /// the outcome through HudEditChoice so GameManager owns the state
        /// change — same pattern as the pause menu.</summary>
        private static void SampleHudEdit()
        {
            Vector2 pos = default;
            bool began = false, held = false, ended = false;
            int id = -1;

            // Real fingers first; the F1 mouse preview stands in as -99.
            // The finger that owns the drag wins over every other touch, and
            // a new Began only starts a drag when nothing is being dragged —
            // otherwise a second finger resting on the screen would steal
            // the update stream mid-drag.
            int chosen = -1;
            for (int i = 0; i < Input.touchCount; i++)
            {
                if (Input.GetTouch(i).fingerId == _editDragId && _editDragId != -1)
                { chosen = i; break; }
            }
            if (chosen < 0 && _editDragId == -1)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    if (Input.GetTouch(i).phase == TouchPhase.Began)
                    { chosen = i; break; }
                }
            }
            if (chosen >= 0)
            {
                var t = Input.GetTouch(chosen);
                pos = t.position;
                id = t.fingerId;
                began = t.phase == TouchPhase.Began;
                held = t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary;
                ended = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
            }
            else if (Input.touchCount == 0)
            {
                bool down = Input.GetMouseButtonDown(0);
                bool on = Input.GetMouseButton(0);
                bool up = Input.GetMouseButtonUp(0);
                if (down || on || up || _synthDown)
                {
                    if (down) _synthDown = true;
                    pos = Input.mousePosition;
                    id = -99;
                    began = down;
                    held = on && !down;
                    ended = up && !down;
                    if (ended) _synthDown = false;
                }
            }
            else return; // fingers down but none belongs to this drag

            if (!began && !held && !ended) return;

            Vector2 gui = HudLayout.PxToGui(pos);
            if (began)
            {
                LastTapPx = pos;
                LastTapGui = gui;
                LastTapTime = Time.time;
                LastTapButton = false;

                if (HudLayout.EditDoneRect.Contains(gui)) { HudEditChoice = 1; return; }
                if (HudLayout.EditResetRect.Contains(gui)) { HudEditChoice = 2; return; }
                if (HudLayout.EditMinusRect.Contains(gui)) { HudEditChoice = 3; return; }
                if (HudLayout.EditPlusRect.Contains(gui)) { HudEditChoice = 4; return; }

                int c = HudConfig.Hit(gui);
                if (c >= 0)
                {
                    _editCtrl = c;
                    HudEditSelected = c;
                    _editDragId = id;
                    _editGrab = gui - HudConfig.Pos(c);
                    _editPinch0 = 0f;
                    LastTapButton = true;
                }
            }
            else if (held)
            {
                if (id == _editDragId && _editCtrl >= 0)
                {
                    // A second finger turns the drag into a pinch: the
                    // selected control scales with the finger spread while
                    // its centre stays put. Position dragging pauses until
                    // the second finger lifts, so resizing can't also shove
                    // the control across the screen.
                    int other = -1;
                    for (int i = 0; i < Input.touchCount; i++)
                        if (Input.GetTouch(i).fingerId != _editDragId) { other = i; break; }

                    if (other >= 0)
                    {
                        float d = Vector2.Distance(
                            HudLayout.PxToGui(Input.GetTouch(other).position), gui);
                        if (_editPinch0 <= 0f)
                        {
                            _editPinch0 = Mathf.Max(1f, d);
                            _editScale0 = HudConfig.Scale(_editCtrl);
                        }
                        else HudConfig.SetScale(_editCtrl,
                            _editScale0 * d / _editPinch0);
                    }
                    else
                    {
                        _editPinch0 = 0f;
                        HudConfig.SetPos(_editCtrl, gui - _editGrab);
                    }
                }
            }
            else if (ended)
            {
                if (id == _editDragId)
                {
                    if (_editCtrl >= 0)
                    {
                        if (_editPinch0 <= 0f) HudConfig.SetPos(_editCtrl, gui - _editGrab);
                        HudConfig.Save();
                    }
                    _editDragId = -1;
                    _editCtrl = -1;
                    _editPinch0 = 0f;
                }
            }
        }

        /// <summary>Gyroscope look, derived from absolute ATTITUDE deltas
        /// instead of raw angular rates. The attitude quaternion lives in an
        /// Earth-fixed reference frame, so a delta taken in that frame is a
        /// real-world rotation: its component about true vertical is always
        /// yaw, no matter how the phone is held. The pitch axis is rebuilt
        /// every frame from where the screen currently faces (horizontal,
        /// perpendicular to the screen normal), so a mid-match orientation
        /// change or a 180° body turn cannot invert an axis. This replaces
        /// the Screen.orientation table (and the gravity/rate mix, whose two
        /// sensors report in different frames on some Android builds) — the
        /// root of the "worked until I rotated it, then it inverted" bug.</summary>
        private static void SampleGyro()
        {
            bool want = GyroMode > 0 && SystemInfo.supportsGyroscope;
            if (Input.gyro.enabled != want)
            {
                Input.gyro.enabled = want;
                _gyroOn = want;
                _gyroPrevValid = false;
            }
            if (!want || !_gyroOn) return;
            if (InputSuppressed) { _gyroPrevValid = false; return; }
            if (GyroMode == 2 && !AimActive) { _gyroPrevValid = false; return; }

            Quaternion q = Input.gyro.attitude;
            // A zeroed quaternion appears for a frame or two right after the
            // sensor wakes; starting from it would fling the view.
            if (q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f) return;

            if (!_gyroPrevValid) { _gyroPrev = q; _gyroPrevValid = true; return; }
            Quaternion prev = _gyroPrev;
            _gyroPrev = q;

            // World-frame rotation this frame: q_new = dq * q_prev.
            Quaternion dq = q * Quaternion.Inverse(prev);
            dq.ToAngleAxis(out float deg, out Vector3 axis);
            if (deg > 180f) deg -= 360f;
            float mag = Mathf.Abs(deg);
            if (mag < 0.008f) return;             // sensor idle noise
            if (mag > 90f) return;                // teleport / garbage frame
            Vector3 w = axis * deg;               // degrees this frame, world frame

            // True vertical in the attitude frame. `gravity` is a device-space
            // vector, so it must be rotated by the same quaternion; fall back
            // to the device's own up only if the sensor has no reading yet.
            Vector3 up = q * (-Input.gyro.gravity);
            if (up.sqrMagnitude < 0.25f) up = q * Vector3.up;
            up.Normalize();

            // Pitch axis: horizontal, in the screen plane, perpendicular to
            // the direction the screen faces. Rebuilt from the live attitude,
            // so yawing the body rotates the axis with the player and a
            // physical tilt always reads the same way round.
            Vector3 face = q * Vector3.forward;                 // screen normal
            face -= up * Vector3.Dot(face, up);
            if (face.sqrMagnitude > 0.04f)
            {
                face.Normalize();
                GyroFrame = 3;
            }
            else
            {
                // Phone held flat: the display's own up axis is horizontal.
                face = q * Vector3.up;
                face -= up * Vector3.Dot(face, up);
                if (face.sqrMagnitude < 1e-4f) { GyroFrame = 4; return; }
                face.Normalize();
                GyroFrame = 4;
            }

            Vector3 pitchAxis = Vector3.Cross(up, face);
            float yawDeg = Vector3.Dot(w, up);
            float pitchDeg = Vector3.Dot(w, pitchAxis);
            GyroYaw = yawDeg / Mathf.Max(Time.deltaTime, 1e-4f);    // deg/s
            GyroPitch = pitchDeg / Mathf.Max(Time.deltaTime, 1e-4f);

            LookDelta += new Vector2(yawDeg, pitchDeg)
                       * ((GyroInvert != 0 ? -1f : 1f) * GyroSens);
        }

        private static Quaternion _gyroPrev;
        private static bool _gyroPrevValid;

        /// <summary>3 = attitude-adaptive (screen normal), 4 = attitude flat-phone
        /// fallback, 0 = no sensor. Diag-only (header gy= field).</summary>
        public static int GyroFrame;

        /// <summary>Live gyro rates in deg/s, diag-only, so a device log shows
        /// exactly which axis the sensor produced.</summary>
        public static float GyroYaw;
        public static float GyroPitch;

        /// <summary>Player-facing escape hatch for a device that reports the
        /// opposite physical axis convention: flips yaw and pitch together.</summary>
        public static int GyroInvert;

        private static void SampleTouch()
        {
            bool fire = false;

            // With F1 forcing the mobile layout on desktop, the mouse stands
            // in for a single finger (fingerId -99) so the touch HUD can be
            // click-tested without a phone — everything below then runs the
            // exact same hit-test path a real finger would.
            int realTouches = Input.touchCount;
            bool synth = realTouches == 0 && TouchForced;
            int total = synth ? 1 : realTouches;

            for (int i = 0; i < total; i++)
            {
                MiniTouch t;
                if (synth)
                {
                    bool down = Input.GetMouseButtonDown(0);
                    bool held = Input.GetMouseButton(0);
                    if (down) _synthDown = true;
                    if (!down && !held && !_synthDown) continue;
                    TouchPhase ph = down ? TouchPhase.Began
                                  : held ? TouchPhase.Moved
                                  : TouchPhase.Ended;
                    if (ph == TouchPhase.Ended) _synthDown = false;
                    t = new MiniTouch
                    {
                        fingerId = -99,
                        position = Input.mousePosition,
                        phase = ph
                    };
                }
                else
                {
                    var r = Input.GetTouch(i);
                    t = new MiniTouch
                    {
                        fingerId = r.fingerId,
                        position = r.position,
                        phase = r.phase
                    };
                }

                Vector2 gui = HudLayout.PxToGui(t.position);

                if (t.phase == TouchPhase.Began)
                {
                    // Diag breadcrumb: where the finger landed in raw px and in
                    // the HUD's canvas units, and whether that hit a button.
                    LastTapPx = t.position;
                    LastTapGui = gui;
                    LastTapButton = HudLayout.OnButton(gui);
                    LastTapTime = Time.time;
                    // Buy rows come first: a tap on the menu must never
                    // fall through into the movement stick or look drag.
                    if (BuyMenuOpen && HudLayout.TryBuyRow(gui, out int buyIdx))
                    {
                        BuyQueued = buyIdx;
                        continue;
                    }

                    if (HudLayout.OnButton(gui))
                    {
                        if ((gui - HudLayout.FirePos).sqrMagnitude <= HudLayout.FireR * HudLayout.FireR)
                            fire = true;
                        else if ((gui - HudLayout.JumpPos).sqrMagnitude <= HudLayout.JumpR * HudLayout.JumpR)
                            JumpQueued = true;
                        else if ((gui - HudLayout.ReloadPos).sqrMagnitude <= HudLayout.ReloadR * HudLayout.ReloadR)
                            ReloadQueued = true;
                        else if ((gui - HudLayout.SwitchPos).sqrMagnitude <= HudLayout.SwitchR * HudLayout.SwitchR)
                            SwitchQueued = true;
                        else if ((gui - HudLayout.GrenadePos).sqrMagnitude <= HudLayout.GrenadeR * HudLayout.GrenadeR)
                            GrenadeQueued = true;
                        else if ((gui - HudLayout.MedkitPos).sqrMagnitude <= HudLayout.MedkitR * HudLayout.MedkitR)
                            MedkitQueued = true;
                        else if ((gui - HudLayout.RevivePos).sqrMagnitude <= HudLayout.ReviveR * HudLayout.ReviveR)
                            ReviveQueued = true;
                        else if ((gui - HudLayout.EnterPos).sqrMagnitude <= HudLayout.EnterR * HudLayout.EnterR)
                            EnterQueued = true;
                        else if ((gui - HudLayout.AbilityPos).sqrMagnitude <= HudLayout.AbilityR * HudLayout.AbilityR)
                            AbilityQueued = true;
                        else if ((gui - HudLayout.AimPos).sqrMagnitude <= HudLayout.AimR * HudLayout.AimR)
                            AimToggle = !AimToggle;
                        else if ((gui - HudLayout.ScorePos).sqrMagnitude <= HudLayout.ScoreR * HudLayout.ScoreR)
                            ScoreToggle = !ScoreToggle;
                        else if ((gui - HudLayout.PausePos).sqrMagnitude <= HudLayout.PauseR * HudLayout.PauseR)
                            PauseQueued = true;
                        else if ((gui - HudLayout.FppPos).sqrMagnitude <= HudLayout.FppR * HudLayout.FppR)
                            FppQueued = true;
                        else if ((gui - HudLayout.CrouchPos).sqrMagnitude <= HudLayout.CrouchR * HudLayout.CrouchR)
                            CrouchQueued = true;
                        else if ((gui - HudLayout.PronePos).sqrMagnitude <= HudLayout.ProneR * HudLayout.ProneR)
                            ProneQueued = true;
                        else if ((gui - HudLayout.ShoulderPos).sqrMagnitude <= HudLayout.ShoulderR * HudLayout.ShoulderR)
                            ShoulderSwap = !ShoulderSwap;
                        continue;
                    }

                    if (gui.x < HudLayout.MoveZoneMaxX && gui.y > HudLayout.MoveZoneMinY && _moveTouchId < 0)
                    {
                        _moveTouchId = t.fingerId;
                        _moveOriginPx = t.position;
                    }
                    else if (gui.x >= HudLayout.MoveZoneMaxX && _lookTouchId < 0)
                    {
                        _lookTouchId = t.fingerId;
                        _lookLastPx = t.position;
                    }
                }
                else if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                {
                    if (t.fingerId == _moveTouchId)
                    {
                        // Screen Δy points up, GUI y points down — flip so the
                        // knob rises above the origin on an upward drag and
                        // forward reads as +Move.y (same as W on desktop).
                        Vector2 delta = new Vector2(t.position.x - _moveOriginPx.x,
                                                    _moveOriginPx.y - t.position.y)
                                        / HudLayout.Scale;
                        Vector2 clamped = Vector2.ClampMagnitude(delta, HudLayout.MoveRadius);
                        Vector2 origin = HudLayout.PxToGui(_moveOriginPx);
                        InputManager.MoveActive = true;
                        MoveOriginGui = origin;
                        MoveKnobGui = origin + clamped;
                        Move = new Vector2(clamped.x / HudLayout.MoveRadius,
                                           -clamped.y / HudLayout.MoveRadius);
                        if (t.phase == TouchPhase.Moved) { /* knob follows */ }
                    }
                    else if (t.fingerId == _lookTouchId)
                    {
                        // Same Y flip as the stick: finger up must read as a
                        // negative LookDelta (look up), matching the mouse.
                        Vector2 deltaGui = new Vector2(t.position.x - _lookLastPx.x,
                                                       _lookLastPx.y - t.position.y)
                                           / HudLayout.Scale;
                        _lookLastPx = t.position;
                        LookDelta += deltaGui * TouchSensitivity * 10f
                                   * (AimActive ? 0.55f : 1f);
                    }

                    // A touch that began on the FIRE button and stays there keeps firing.
                    if (HudLayout.OnButton(HudLayout.PxToGui(t.position)) &&
                        (HudLayout.PxToGui(t.position) - HudLayout.FirePos).sqrMagnitude <= HudLayout.FireR * HudLayout.FireR)
                        fire = true;
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    if (t.fingerId == _moveTouchId)
                    {
                        _moveTouchId = -1;
                        MoveActive = false;
                        Move = Vector2.zero;
                        MoveOriginGui = MoveKnobGui = Vector2.zero;
                    }
                    if (t.fingerId == _lookTouchId) _lookTouchId = -1;
                }
            }

            // Any touch currently inside the fire circle holds the trigger
            // (covers the case where the Began frame was consumed above).
            if (!fire)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var t = Input.GetTouch(i);
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) continue;
                    Vector2 gui = HudLayout.PxToGui(t.position);
                    if ((gui - HudLayout.FirePos).sqrMagnitude <= HudLayout.FireR * HudLayout.FireR)
                    {
                        fire = true;
                        break;
                    }
                }
            }

            FireHeld = fire;
            Sprint = Move.magnitude > 0.92f;
        }
    }
}
