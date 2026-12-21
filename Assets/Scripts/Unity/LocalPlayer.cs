using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>The local player's CharacterController + predicted state.
    /// On the host, `State` is the authoritative PlayerState; on clients these
    /// fields are predictions refreshed by snapshots.</summary>
    public sealed class LocalPlayer : MonoBehaviour
    {
        public int Id;
        public Team Team;
        public string PlayerName = "";

        /// <summary>Host only — the authoritative state. Null on clients.</summary>
        public PlayerState State;

        public PlayerVisual Visual;
        public CharacterController Ctrl;

        // Camera angles (also drive aim).
        public float Yaw;
        public float Pitch = -5f;

        // Predicted state (client); on host these mirror State.
        public float Hp = Rules.PlayerMaxHp;
        public bool Alive = true;

        // DBNO state — clients mirror these from snapshots; on the host the
        // authoritative values live in State (Display* picks the right one).
        public bool Downed;
        public float BleedLeft;
        public byte RevivePctOnMe;       // % a teammate has revived me
        public int ReviveTargetId = -1;  // whom I'm reviving (client prediction)

        // Two weapon slots + full loot inventory (CODM-style). On the host,
        // Display* reads the authoritative State instead.
        public WeaponInstance Gun1 = WeaponInstance.CreateStarting();
        public WeaponInstance Gun2 = WeaponInstance.Empty();
        public byte ActiveSlot;
        public int ArmorLevel;
        public float ArmorHp;
        public int HelmetLevel;
        public int Grenades;
        public int Medkits;
        public int Credits;
        public float MedkitLeft;

        // Class + ability (v7): mirrored from snapshots on clients; on the
        // host Display* reads the authoritative State instead.
        public byte ClassId;
        public byte StreakKills;   // snapshot mirror; State is authoritative
        public byte StreakUsed;
        public float AbilityCd;
        public float AbilityT;

        public WeaponInstance CurGun => ActiveSlot == 0 ? Gun1 : Gun2;
        public WeaponId Weapon => CurGun.Base;
        public int Ammo { get => CurGun.Mag; set => CurGun.Mag = value; }
        public int Reserve { get => CurGun.Reserve; set => CurGun.Reserve = value; }

        public float FireCooldown;
        public float ReloadLeft;

        public bool Grounded;
        public bool Moving;

        /// <summary>Full-speed sprint: stick pushed to the rim (touch) or
        /// Shift (desktop) while on foot, moving and not aiming. Drives the
        /// camera FOV kick, the lowered weapon pose and faster footsteps.
        /// Crouched or prone never sprints.</summary>
        public bool Sprinting => !Driving && !DisplayDowned && Grounded && Moving
                                 && InputManager.Sprint && !Aiming && Stance == 0;

        // Stance (protocol 12): 0 stand, 1 crouch, 2 prone. Local prediction;
        // the host mirrors it into PlayerState.Stance so it rides snapshots.
        public byte Stance;
        public bool Crouched => Stance == 1;
        public bool Prone => Stance == 2;

        /// <summary>First-person camera eye height for the current stance.</summary>
        public float EyeHeight => Stance == 2 ? 0.55f : Stance == 1 ? 1.05f : 1.62f;

        // Vault (jump against a low obstacle): a short scripted arc over the
        // top; the CharacterController is off while it plays.
        private bool _vaulting;
        private float _vaultT;
        private Vector3 _vaultFrom, _vaultTo;

        /// <summary>True while riding a vehicle: the hull owns the transform,
        /// so locomotion is suspended and only free-look/cooldowns run.</summary>
        public bool Driving;

        /// <summary>Aiming down sights this frame (set by GameManager from
        /// InputManager; drives camera zoom and the ADS spread).</summary>
        public bool Aiming;

        private Vector3 _vel;
        public float SprintMult = 1f;

        /// <summary>Vertical velocity — shown on the diagnostic overlay so a
        /// recording of a fall carries the numbers.</summary>
        public float VelY => _vel.y;

        /// <summary>Downward speed at the instant a fall ended, consumed by
        /// GameManager to play the landing thud (0 = nothing to play).</summary>
        public float LandImpact;

        public static LocalPlayer Create(int id, string name, Team team, bool isHost, Transform root)
        {
            var go = new GameObject(isHost ? "HostPlayer" : "ClientPlayer");
            go.transform.SetParent(root, false);
            go.layer = 9;

            var lp = go.AddComponent<LocalPlayer>();
            lp.Id = id;
            lp.PlayerName = name;
            lp.Team = team;

            var cc = go.AddComponent<CharacterController>();
            cc.height = Rules.StandHeight;
            cc.radius = 0.4f;
            cc.center = new Vector3(0f, Rules.StandHeight * 0.5f, 0f);
            cc.slopeLimit = 50f;
            cc.stepOffset = 0.35f;
            lp.Ctrl = cc;

            lp.Visual = PlayerVisual.Create(id, name, team, isLocal: true,
                root: root, outfit: Settings.SkinOutfit);
            lp.Visual.transform.SetParent(go.transform, false);
            lp.Visual.transform.localPosition = Vector3.zero;

            return lp;
        }

        /// <summary>Move from input; call every frame while alive and in a match.</summary>
        /// <summary>Set by GroundProbe: the short feet-down ray proved ground
        /// contact this frame even when the CharacterController's own sweep
        /// missed it (see GroundProbe).</summary>
        private bool _groundProbe;

        /// <summary>Diag: last GroundProbe outcome — 0 skipped (ascending),
        /// 1 ray hit, 2 ray missed; ProbeHitY is the hit height (999 = no
        /// hit). The overlay and diag log read these so a device recording
        /// shows exactly what the probe saw.</summary>
        public int ProbeState;
        public float ProbeHitY = 999f;

        /// <summary>Diag: the CharacterController's raw sweep flag before the
        /// GroundProbe OR — the log records `g` (combined) and `sg` (sweep)
        /// separately so a device run can tell which half is failing.</summary>
        public bool SweepGrounded => Ctrl != null && Ctrl.isGrounded;

        public void TickMovement(float dt)
        {
            if (!Alive) return;

            // Look
            Yaw += InputManager.LookDelta.x;
            Pitch = Mathf.Clamp(Pitch + InputManager.LookDelta.y, -65f, 75f);

            // At the wheel the hull owns the transform: free-look and weapon
            // cooldowns keep ticking, locomotion does not.
            if (Driving)
            {
                _vel = Vector3.zero;
                Grounded = true;
                Moving = false;
                InputManager.JumpQueued = false;
                InputManager.CrouchQueued = false;
                InputManager.ProneQueued = false;
                if (Stance != 0) { Stance = 0; RefreshCapsule(); }
                if (FireCooldown > 0f) FireCooldown -= dt;
                if (ReloadLeft > 0f)
                {
                    ReloadLeft -= dt;
                    if (ReloadLeft <= 0f) FinishReloadPrediction();
                }
                MedkitLeft = 0f;
                return;
            }

            // Vault mid-flight: the arc owns the transform until it lands.
            if (_vaulting) { TickVault(dt); return; }

            // Stance toggles. A downed player crawls at a fixed stance.
            bool downed = DisplayDowned;
            if (downed) { if (Stance != 0) { Stance = 0; RefreshCapsule(); } }
            else
            {
                if (InputManager.CrouchQueued) OnCrouchPressed();
                if (InputManager.ProneQueued) OnPronePressed();
            }
            InputManager.CrouchQueued = false;
            InputManager.ProneQueued = false;

            // Locomotion — downed players crawl (DBNO), no sprint, no jump.
            Vector2 move = InputManager.Move;
            // Sprinter SLIPSTREAM: ×speed for the active window (the state
            // rides snapshots, so host and client agree to ±50 ms).
            float boost = !downed && DisplayAbilityT > 0f
                && DisplayClass == (byte)PlayerClass.Sprinter
                ? Rules.SlipstreamMult : 1f;
            float stanceMult = Stance == 1 ? Rules.CrouchSpeedMult
                : Stance == 2 ? Rules.ProneSpeedMult : 1f;
            bool sprinting = InputManager.Sprint && Stance == 0;
            float speed = downed ? Rules.DownedSpeed
                : Rules.PlayerSpeed * (sprinting ? Rules.SprintMultiplier : 1f)
                  * stanceMult * boost;
            Vector3 wish = (Quaternion.Euler(0f, Yaw, 0f) * new Vector3(move.x, 0f, move.y)) * speed;

            Vector3 flat = new Vector3(_vel.x, 0f, _vel.z);
            flat = Vector3.MoveTowards(flat, wish, speed * 8f * dt);
            _vel.x = flat.x;
            _vel.z = flat.z;

            bool wasGrounded = Grounded;
            Grounded = Ctrl.isGrounded || _groundProbe;
            if (Grounded && !wasGrounded && _vel.y < -4f) LandImpact = -_vel.y;
            if (Grounded && _vel.y < 0f) _vel.y = -2f;
            if (InputManager.JumpQueued && Grounded && !downed)
            {
                // Jump from a stance stands up (prone -> crouch -> stand) if
                // there is headroom; standing, it vaults a low obstacle or
                // jumps normally.
                if (Stance == 1) { if (CanStand()) SetStance(0); }
                else if (Stance == 2) SetStance(1);
                else if (!TryVault()) _vel.y = Rules.JumpSpeed;
            }
            InputManager.JumpQueued = false;
            if (_vaulting) return;
            _vel.y -= Rules.Gravity * dt;

            Ctrl.Move(_vel * dt);

            // Keep inside the arena (the border walls also stop us, this is a
            // safety net against tunneling).
            Vector3 p = transform.position;
            float lim = Rules.MapHalfSize - 0.5f;
            p.x = Mathf.Clamp(p.x, -lim, lim);
            p.z = Mathf.Clamp(p.z, -lim, lim);
            if (p.y < -0.5f)
            {
                // Below the ground plane (top y=0; standing reads y=0.08).
                // Any negative y is impossible in this arena — there are no
                // pits, the map is walled and clamped to +-59.5 — so rescue
                // immediately rather than waiting for a deep fall. A capsule
                // parked at y=-1.5 is already invisible-from-below (the ground
                // backface-culls from inside) and would sit there forever if
                // we only reacted at y<-5.
                // Land on the real surface at this spot — ground, roof,
                // platform crown — never a blind y=0 that could drop us
                // straight back into the same hole.
                // Slide clear of any solid first, THEN land: raycasting y at
                // the original spot would drop us on a platform crown we have
                // already been slid off, leaving us to fall 3 m for no reason.
                Unstick(ref p);
                p.y = SurfaceBelow(p.x, p.z) + Ctrl.skinWidth;
                _vel.y = 0f;
            }
            GroundProbe(ref p);
            transform.position = p;
            Grounded = Ctrl.isGrounded || _groundProbe;
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);

            Moving = move.sqrMagnitude > 0.01f;

            if (FireCooldown > 0f) FireCooldown -= dt;
            if (ReloadLeft > 0f)
            {
                ReloadLeft -= dt;
                if (ReloadLeft <= 0f) FinishReloadPrediction();
            }
            if (MedkitLeft > 0f)
            {
                if (Moving) MedkitLeft = 0f; // mirrors the sim's cancel rule
                else MedkitLeft -= dt;
            }
        }

        /// <summary>Change stance (0 stand / 1 crouch / 2 prone). Standing up is
        /// refused when something solid is directly overhead so the resized
        /// capsule never clips into a roof or doorway lintel.</summary>
        private void SetStance(byte s)
        {
            if (s == Stance) return;
            if (s == 0 && !CanStand()) return;
            Stance = s;
            RefreshCapsule();
        }

        private void OnCrouchPressed()
        {
            if (Stance == 0) SetStance(1);
            else if (Stance == 1) SetStance(0);
            else SetStance(1);
        }

        private void OnPronePressed()
        {
            if (Stance == 2) SetStance(0);
            else SetStance(2);
        }

        /// <summary>Resize the CharacterController for the current stance; the
        /// feet stay at the transform origin, so only height/centre change.</summary>
        private void RefreshCapsule()
        {
            if (Ctrl == null) return;
            float h = Stance == 2 ? Rules.ProneHeight
                : Stance == 1 ? Rules.CrouchHeight : Rules.StandHeight;
            Ctrl.height = h;
            Ctrl.center = new Vector3(0f, h * 0.5f, 0f);
        }

        /// <summary>Is there room for a full-height standing capsule here?</summary>
        private bool CanStand()
        {
            float r = Ctrl.radius - 0.02f;
            Vector3 p = transform.position;
            const int mask = ~((1 << 8) | (1 << 9));
            return !Physics.CheckCapsule(p + Vector3.up * (r + 0.05f),
                p + Vector3.up * (Rules.StandHeight - r), r, mask,
                QueryTriggerInteraction.Ignore);
        }

        /// <summary>Vault a low obstacle directly ahead: a wall at waist height
        /// whose clear top sits between VaultMinRise and VaultMaxRise above
        /// the feet. Returns true when the arc started.</summary>
        private bool TryVault()
        {
            if (Stance != 0 || Ctrl == null) return false;
            const int mask = ~((1 << 8) | (1 << 9));
            Vector3 fwd = Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
            Vector3 p = transform.position;
            if (!Physics.Raycast(p + Vector3.up * 0.55f, fwd, out var wall, 1.05f,
                    mask, QueryTriggerInteraction.Ignore))
                return false;
            Vector3 over = wall.point + fwd * 0.35f;
            if (!Physics.Raycast(new Vector3(over.x, p.y + 1.6f, over.z), Vector3.down,
                    out var top, 1.9f, mask, QueryTriggerInteraction.Ignore))
                return false;
            float rise = top.point.y - p.y;
            if (rise < Rules.VaultMinRise || rise > Rules.VaultMaxRise) return false;
            Vector3 land = new Vector3(over.x + fwd.x * 0.25f,
                top.point.y + Ctrl.skinWidth + 0.02f, over.z + fwd.z * 0.25f);
            // Standing room on top: reject a ledge with a wall or roof above.
            if (Physics.CheckCapsule(land + Vector3.up * 0.45f,
                    land + Vector3.up * (Rules.StandHeight - 0.4f), 0.32f, mask,
                    QueryTriggerInteraction.Ignore))
                return false;
            _vaultFrom = p;
            _vaultTo = land;
            _vaultT = 0f;
            _vaulting = true;
            _vel = Vector3.zero;
            Ctrl.enabled = false;
            return true;
        }

        private void TickVault(float dt)
        {
            _vaultT += dt;
            float k = Mathf.Clamp01(_vaultT / Rules.VaultTime);
            float ky = Mathf.SmoothStep(0f, 1f, k);
            float kh = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k * 1.5f));
            Vector3 pos = Vector3.Lerp(_vaultFrom, _vaultTo, kh);
            pos.y = Mathf.Lerp(_vaultFrom.y, _vaultTo.y, ky)
                    + Mathf.Sin(k * Mathf.PI) * 0.22f;
            transform.position = pos;
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            Moving = true;
            if (FireCooldown > 0f) FireCooldown -= dt;
            if (ReloadLeft > 0f)
            {
                ReloadLeft -= dt;
                if (ReloadLeft <= 0f) FinishReloadPrediction();
            }
            if (k >= 1f)
            {
                _vaulting = false;
                Ctrl.enabled = true;
                transform.position = _vaultTo;
                _groundProbe = false;
                _vel = Vector3.zero;
            }
        }

        /// <summary>Height of the topmost world surface at (x, z). Raycast
        /// from far above so a rescue lands ON whatever the player is
        /// embedded in (roof, platform crown) instead of assuming y=0.
        /// Players (layers 8/9) and triggers are never hit.</summary>
        private static float SurfaceBelow(float x, float z)
        {
            const int mask = ~((1 << 8) | (1 << 9));
            if (Physics.Raycast(new Vector3(x, 100f, z), Vector3.down,
                out var hit, 300f, mask, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return 0f;
        }

        /// <summary>Raycast ground check from just above the feet. The
        /// CharacterController's own isGrounded can miss: spawn and rescue
        /// both land the capsule at exactly the surface height, and a
        /// downward sweep that starts coincident with the floor reports no
        /// contact on some platforms (seen on device — grounded read 0,
        /// gravity accumulated, the capsule sank through the floor and the
        /// rescue dropped it flush again: an endless fall/snap loop). This
        /// ray proves contact regardless of sweep behaviour, and any capsule
        /// at or below the skin band is lifted back to surface + skinWidth
        /// so the next sweep has clear space to hit. The origin stays near
        /// the feet, so a roof overhead (which SurfaceBelow's sky-high ray
        /// would hit) is never mistaken for the floor below.</summary>
        private void GroundProbe(ref Vector3 p)
        {
            // Ascending (jump apex frames): never claim ground mid-flight,
            // or a held jump button would chain jumps.
            if (_vel.y > 0f) { _groundProbe = false; ProbeState = 0; return; }

            const int mask = ~((1 << 8) | (1 << 9));
            const float above = 0.25f;
            float reach = Ctrl.skinWidth + 0.15f; // floors up to ~23 cm below the feet
            if (!Physics.Raycast(new Vector3(p.x, p.y + above, p.z), Vector3.down,
                    out var hit, above + reach, mask, QueryTriggerInteraction.Ignore))
            {
                _groundProbe = false;
                ProbeState = 2;
                ProbeHitY = 999f;
                return;
            }
            _groundProbe = true;
            ProbeState = 1;
            ProbeHitY = hit.point.y;
            float rest = hit.point.y + Ctrl.skinWidth;
            if (p.y < rest) p.y = rest; // flush or sunk: lift onto the surface
        }

        /// <summary>Slide horizontally out of any solid the rescue landed us
        /// inside. Landing on a roof clears us; landing in the gap between two
        /// walls does not, and the controller would then eject the capsule
        /// downward again — the exact loop this whole path exists to break.
        /// Sweeps outward in a spiral and takes the first clear spot.</summary>
        private static void Unstick(ref Vector3 p)
        {
            const float pad = 0.9f;
            for (int i = 1; i <= 32; i++)
            {
                if (!Blocked(p.x, p.z, pad)) return;
                float a = i * 0.55f;
                float r = 1.2f + i * 0.6f;
                p.x += Mathf.Cos(a) * r * 0.35f;
                p.z += Mathf.Sin(a) * r * 0.35f;
            }
        }

        private static bool Blocked(float x, float z, float pad)
        {
            foreach (var s in WorldBuilder.Solids)
                if (x > s.MinX - pad && x < s.MaxX + pad &&
                    z > s.MinZ - pad && z < s.MaxZ + pad) return true;
            return false;
        }

        public bool IsReloading => State != null ? State.ReloadTimer > 0f : ReloadLeft > 0f;

        public int DisplayAmmo => State != null ? State.Ammo : Ammo;
        public int DisplayReserve => State != null ? State.ReserveAmmo : Reserve;
        public WeaponId DisplayWeapon => State != null ? State.Weapon : Weapon;
        public float DisplayHp => State != null ? State.Hp : Hp;
        public float DisplayCooldown => State != null ? State.FireCooldown : FireCooldown;
        public WeaponInstance DisplayGun => State != null ? State.CurGun : CurGun;
        public WeaponInstance DisplayGun1 => State != null ? State.Gun1 : Gun1;
        public WeaponInstance DisplayGun2 => State != null ? State.Gun2 : Gun2;
        public byte DisplaySlot => State != null ? State.ActiveSlot : ActiveSlot;
        public int DisplayGrenades => State != null ? State.Grenades : Grenades;
        public int DisplayMedkits => State != null ? State.Medkits : Medkits;
        public int DisplayCredits => State != null ? State.Credits : Credits;
        public int DisplayArmorLevel => State != null ? State.ArmorLevel : ArmorLevel;
        public float DisplayArmorHp => State != null ? State.ArmorHp : ArmorHp;
        public int DisplayHelmet => State != null ? State.HelmetLevel : HelmetLevel;
        public byte DisplayClass => State != null ? State.ClassId : ClassId;
        public byte DisplayStreakKills => State != null ? State.StreakKills : StreakKills;
        public byte DisplayStreakUsed => State != null ? State.StreakUsed : StreakUsed;
        public float DisplayAbilityCd => State != null ? State.AbilityCd : AbilityCd;
        public float DisplayAbilityT => State != null ? State.AbilityT : AbilityT;
        public float DisplayMedkitLeft =>
            State != null ? Mathf.Max(0f, State.MedkitTimer) : Mathf.Max(0f, MedkitLeft);

        public bool DisplayDowned => State != null ? State.Downed : Downed;
        public float DisplayBleedLeft =>
            State != null ? Mathf.Max(0f, State.BleedLeft) : Mathf.Max(0f, BleedLeft);
        public int DisplayReviveTargetId =>
            State != null ? State.ReviveTargetId : ReviveTargetId;
        public int DisplayRevivePctOnMe => State != null
            ? Mathf.Clamp(Mathf.RoundToInt(State.ReviveProgress / Rules.ReviveChannel * 100f), 0, 100)
            : RevivePctOnMe;

        /// <summary>Begin a reload. Returns true only when one actually
        /// starts, so the caller can play the reload sound for real instead
        /// of on a press that was blocked (empty reserve, full magazine,
        /// still cycling).</summary>
        public bool StartReloadPrediction()
        {
            var g = CurGun;
            if (g.Base == WeaponId.None || g.Mag >= g.MagSize || g.Reserve <= 0)
                return false;
            if (State != null)
            {
                GameManager.I.Server?.LocalReload();
                return true;
            }
            if (ReloadLeft > 0f) return false;
            ReloadLeft = g.ReloadTime;
            return true;
        }

        private void FinishReloadPrediction()
        {
            var g = CurGun;
            int take = Mathf.Min(g.MagSize - g.Mag, g.Reserve);
            g.Mag += take;
            g.Reserve -= take;
            ReloadLeft = 0f;
        }

        public void ApplySnapshotState(Proto.SnapPlayer sp)
        {
            bool alive = (sp.Flags & 1) != 0;
            Hp = sp.Hp;
            if (alive && !Alive) { Alive = true; Visual.Alive = true; }
            if (!alive && Alive) { Alive = false; Visual.Alive = false; }

            ActiveSlot = sp.ActiveSlot;
            Gun1.Base = sp.Gun1Base;
            Gun1.Rarity = (Rarity)sp.Gun1Rarity;
            Gun1.Attachments = sp.Gun1Att;
            Gun1.Mag = sp.Gun1Mag;
            Gun1.Reserve = sp.Gun1Res;
            Gun2.Base = sp.Gun2Base;
            Gun2.Rarity = (Rarity)sp.Gun2Rarity;
            Gun2.Attachments = sp.Gun2Att;
            Gun2.Mag = sp.Gun2Mag;
            Gun2.Reserve = sp.Gun2Res;
            ArmorLevel = sp.ArmorLevel;
            ArmorHp = sp.ArmorHp;
            HelmetLevel = sp.HelmetLevel;
            Grenades = sp.Grenades;
            Medkits = sp.Medkits;
            Credits = sp.Credits;
            MedkitLeft = sp.MedkitActive ? Mathf.Max(MedkitLeft, 0.1f) : 0f;
            ClassId = sp.Class;
            AbilityCd = sp.AbilityCd;
            AbilityT = sp.AbilityT;
            StreakKills = sp.StreakKills;
            StreakUsed = sp.StreakUsed;

            // DBNO mirror.
            Downed = sp.Downed;
            BleedLeft = sp.Downed ? sp.BleedPct / 100f * Rules.KnockBleedSec : 0f;
            RevivePctOnMe = sp.Downed ? sp.RevivePct : (byte)0;
            Visual.Downed = Downed;

            if (sp.FireCooldown > FireCooldown) FireCooldown = sp.FireCooldown;
            RespawnSec = sp.RespawnInt;
            Visual.Hp = sp.Hp;
            Visual.Weapon = sp.Weapon;
            Visual.WeaponRarity = sp.ActiveSlot == 0 ? sp.Gun1Rarity : sp.Gun2Rarity;
            Visual.Ammo = sp.Ammo;
            Visual.RespawnSec = sp.RespawnInt;
        }

        public int RespawnSec = -1;

        public void Teleport(float x, float y, float z, float yaw)
        {
            Ctrl.enabled = false;
            transform.position = new Vector3(x, y, z);
            Ctrl.enabled = true;
            _groundProbe = false; // unknown ground state at the new spot
            Yaw = yaw;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            _vel = Vector3.zero;
            _vaulting = false;
            Stance = 0;
            RefreshCapsule();
            Visual.Teleport(x, y, z, yaw);
        }

        public void SetDead()
        {
            Alive = false;
            Visual.Alive = false;
            Downed = false;
            BleedLeft = 0f;
            RevivePctOnMe = 0;
            ReviveTargetId = -1;
            _vel = Vector3.zero;
            _vaulting = false;
            if (Ctrl != null && !Ctrl.enabled) Ctrl.enabled = true;
            Stance = 0;
            RefreshCapsule();
        }

        public void SetAliveAt(float x, float y, float z, float yaw)
        {
            Alive = true;
            Visual.Alive = true;
            Hp = Rules.PlayerMaxHp;
            Gun1 = WeaponInstance.CreateStarting();
            Gun2 = WeaponInstance.Empty();
            ActiveSlot = 0;
            ArmorLevel = 0; ArmorHp = 0f; HelmetLevel = 0;
            Grenades = 0; Medkits = 0; Credits = 0;
            MedkitLeft = 0f;
            ReloadLeft = 0f;
            FireCooldown = 0f;
            Downed = false;
            BleedLeft = 0f;
            RevivePctOnMe = 0;
            ReviveTargetId = -1;
            Visual.Downed = false;
            Teleport(x, y, z, yaw);
        }
    }
}
