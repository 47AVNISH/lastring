using System.Collections.Generic;
using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Visual representation of one player: a chunky low-poly soldier
    /// built from primitives — team helmet/vest, swinging arms and legs (walk
    /// cycle driven by actual motion), a per-weapon gun model with rarity
    /// accent, and a muzzle flash. Remote players are driven by an
    /// interpolation buffer of snapshots; the local player follows its own
    /// CharacterController.</summary>
    public sealed class PlayerVisual : MonoBehaviour
    {
        public int Id;
        public string PlayerName = "";
        public Team Team;
        public bool IsLocal;

        public float Hp = Rules.PlayerMaxHp;
        public bool Alive = true;
        public WeaponId Weapon = WeaponId.Rifle;
        public byte WeaponRarity;          // rarity of the ACTIVE gun (accent colour)
        public int Ammo;
        public float FireCooldown;
        public int RespawnSec = -1;
        public byte Flags;

        // DBNO — knocked down but alive (bleeding out until revived).
        public bool Downed;
        public byte BleedPct;           // % of bleed time left
        public byte RevivePct;          // % revive channel done
        public byte Stance;             // 0 stand, 1 crouch, 2 prone (flags 64/128)
        private CapsuleCollider _hitCol;
        private float _poseCrouch, _poseProne;
        public byte ClassId;            // PlayerClass (v7, from snapshots)
        public float AbilityCd;         // seconds of cooldown left
        public float AbilityT;          // seconds of active effect left
        public int Outfit;              // cosmetic palette index (Skins)

        public Transform GunPivot;         // tilts with aim pitch (GameManager writes this)

        /// <summary>Optic aperture centre in gun-model space (set by
        /// RebuildGun; FPP ADS positions the viewmodel so this point lands on
        /// the screen centre). Pistol default covers the iron-sight case.</summary>
        public Vector3 SightLocal = new Vector3(0f, 0.1f, 0.3f);

        private Transform _mesh;           // container — whole soldier hides while dead
        private Transform _legL, _legR, _kneeL, _kneeR,
            _armL, _armR, _elbowL, _elbowR;

        // Pose weights for the two-handed hold. GameManager writes the local
        // player's weights from the same blends that move GunPivot; remotes
        // infer a sprint from speed. Smoothed here so a pose change eases.
        public float AimPose, SprintPose, ReloadPose;

        /// <summary>Smoothed horizontal speed (m/s) from the walk-cycle sampler —
        /// the remote-audio pass uses it for footstep cadence and volume.</summary>
        public float Speed => _speed;

        /// <summary>Grounded bit of the last snapshot/exact flags.</summary>
        public bool Grounded => (Flags & Proto.FlagGrounded) != 0;

        // Remote-audio bookkeeping (GameManager.TickRemoteAudio / the host's
        // exact update). Kept here so it works for host remotes and client
        // remotes alike without per-id dictionaries.
        [System.NonSerialized] public float StepAcc;
        [System.NonSerialized] public bool WasAirborne;
        [System.NonSerialized] public bool NetReloading;
        [System.NonSerialized] public byte NetSlot;
        [System.NonSerialized] public bool NetInit;
        private float _poseAim, _poseSprint, _poseReload;
        private GameObject _gunModel;
        private GameObject _muzzle;
        private float _muzzleT;
        private WeaponId _builtWeapon = WeaponId.None;
        private byte _builtRarity = 255;

        // Hit flash (torso/head flash white).
        private readonly List<Renderer> _flashRends = new List<Renderer>();
        private readonly List<Color> _flashBase = new List<Color>();
        private float _hitFlash;
        private float _flinch;          // hit-reaction lean-back, 1 -> 0
        private float _deathT;          // seconds since a remote body died

        // Walk cycle + idle bob.
        private Vector3 _lastPos;
        private float _speed, _walkPhase;

        // Snapshot interpolation buffer for remote players.
        private struct Snap
        {
            public float Time;
            public float X, Y, Z, Yaw, Pitch;
        }
        private readonly List<Snap> _snaps = new List<Snap>();

        public static PlayerVisual Create(int id, string name, Team team,
            bool isLocal, Transform root, int outfit = -1)
        {
            var go = new GameObject(isLocal ? "PlayerLocal" : "Player_" + id);
            go.transform.SetParent(root, false);
            var v = go.AddComponent<PlayerVisual>();
            v.Id = id;
            v.PlayerName = name;
            v.Team = team;
            v.IsLocal = isLocal;
            v.Outfit = outfit >= 0 ? outfit : Skins.DeriveOutfit(id, team);
            v.BuildMesh();
            return v;
        }

        private void BuildMesh()
        {
            Skins.Outfit(Team, Outfit, out Color baseCol, out Color teamDark,
                out Color gear, out Color sleeve, out Color pants);
            if (IsLocal) baseCol = Color.Lerp(baseCol, Color.white, 0.12f);
            var skin = new Color(0.80f, 0.60f, 0.47f);
            var teamCol = Team == Team.Alpha
                ? new Color(0.25f, 0.50f, 0.95f)
                : Team == Team.Bravo ? new Color(0.95f, 0.32f, 0.28f)
                : new Color(0.70f, 0.72f, 0.75f);

            _mesh = new GameObject("mesh").transform;
            _mesh.SetParent(transform, false);

            // Lifted from the original near-black values: at these levels the
            // kit still reads as dark tactical gear, but it no longer collapses
            // into a single silhouette the moment the sun is behind the player
            // (the "I can't see my character" complaint).
            var dark = new Color(0.23f, 0.24f, 0.27f);      // boots, gloves, mask
            var strapC = new Color(0.31f, 0.32f, 0.35f);
            var packC = new Color(0.37f, 0.38f, 0.41f);

            // ---- torso: hips -> abdomen -> chest, with a plate carrier and
            // a bright team stripe so the side reads at 40 m.
            AddCube(_mesh, "pelvis", new Vector3(0f, 0.96f, 0f),
                new Vector3(0.42f, 0.16f, 0.27f), pants);
            var abdomen = AddCube(_mesh, "abdomen", new Vector3(0f, 1.08f, 0f),
                new Vector3(0.41f, 0.18f, 0.26f), baseCol);
            var torso = AddCube(_mesh, "torso", new Vector3(0f, 1.30f, 0f),
                new Vector3(0.50f, 0.34f, 0.30f), baseCol);
            var vest = AddCube(_mesh, "vest", new Vector3(0f, 1.27f, 0.005f),
                new Vector3(0.54f, 0.34f, 0.36f), gear);
            AddCube(_mesh, "yoke", new Vector3(0f, 1.455f, 0f),
                new Vector3(0.62f, 0.085f, 0.30f), gear);
            AddCube(_mesh, "chestStripe", new Vector3(0f, 1.39f, 0.185f),
                new Vector3(0.50f, 0.055f, 0.025f), teamCol, 0.40f);
            AddCube(_mesh, "plateL", new Vector3(-0.13f, 1.24f, 0.195f),
                new Vector3(0.19f, 0.22f, 0.035f), teamDark);
            AddCube(_mesh, "plateR", new Vector3(0.13f, 1.24f, 0.195f),
                new Vector3(0.19f, 0.22f, 0.035f), teamDark);
            AddCube(_mesh, "plateBack", new Vector3(0f, 1.28f, -0.195f),
                new Vector3(0.40f, 0.28f, 0.035f), teamDark);
            AddCube(_mesh, "camoStripe", new Vector3(0f, 1.125f, 0f),
                new Vector3(0.47f, 0.06f, 0.31f),
                Color.Lerp(baseCol, gear, 0.65f));
            AddCube(_mesh, "padL", new Vector3(-0.335f, 1.455f, 0f),
                new Vector3(0.16f, 0.11f, 0.30f), teamDark, 0.32f);
            AddCube(_mesh, "padR", new Vector3(0.335f, 1.455f, 0f),
                new Vector3(0.16f, 0.11f, 0.30f), teamDark, 0.32f);

            // Utility belt + three pouches (mag, medical, grenade).
            AddCube(_mesh, "belt", new Vector3(0f, 0.995f, 0f),
                new Vector3(0.45f, 0.075f, 0.30f), strapC);
            AddCube(_mesh, "pouchMag", new Vector3(-0.16f, 0.94f, 0.165f),
                new Vector3(0.11f, 0.13f, 0.075f), gear);
            AddCube(_mesh, "pouchMed", new Vector3(0f, 0.94f, 0.17f),
                new Vector3(0.12f, 0.12f, 0.07f), new Color(0.75f, 0.2f, 0.18f));
            AddCube(_mesh, "pouchGren", new Vector3(0.16f, 0.94f, 0.165f),
                new Vector3(0.10f, 0.13f, 0.075f), gear);

            // Backpack with straps + bedroll on top.
            AddCube(_mesh, "pack", new Vector3(0f, 1.29f, -0.27f),
                new Vector3(0.34f, 0.40f, 0.17f), packC);
            // Team plate on the pack: in third person the back is what the
            // player stares at all match, so this is the single most useful
            // surface for identification — it stays lit even when the sun is
            // directly behind the operator.
            AddCube(_mesh, "packPlate", new Vector3(0f, 1.30f, -0.362f),
                new Vector3(0.27f, 0.29f, 0.02f), teamCol, 0.45f);
            AddCube(_mesh, "packRoll", new Vector3(0f, 1.52f, -0.25f),
                new Vector3(0.29f, 0.10f, 0.14f), gear);
            AddCube(_mesh, "packStrapL", new Vector3(-0.13f, 1.30f, 0.188f),
                new Vector3(0.045f, 0.30f, 0.02f), dark);
            AddCube(_mesh, "packStrapR", new Vector3(0.13f, 1.30f, 0.188f),
                new Vector3(0.045f, 0.30f, 0.02f), dark);

            // ---- head: neck, face, balaclava, helmet with a team band,
            // goggles and an offset NVG stub.
            AddCube(_mesh, "neck", new Vector3(0f, 1.53f, 0f),
                new Vector3(0.16f, 0.09f, 0.16f), dark);
            var head = AddSphere(_mesh, "head", new Vector3(0f, 1.66f, 0.01f),
                new Vector3(0.37f, 0.38f, 0.38f), skin);
            AddCube(_mesh, "mask", new Vector3(0f, 1.58f, 0.17f),
                new Vector3(0.26f, 0.12f, 0.09f), dark);
            var helmet = AddSphere(_mesh, "helmet", new Vector3(0f, 1.715f, 0f),
                new Vector3(0.46f, 0.33f, 0.47f), teamDark);
            AddCube(_mesh, "helmetBand", new Vector3(0f, 1.72f, 0f),
                new Vector3(0.47f, 0.055f, 0.48f), teamCol, 0.42f);
            AddCube(_mesh, "helmetBrim", new Vector3(0f, 1.655f, 0.19f),
                new Vector3(0.44f, 0.04f, 0.13f), teamDark);
            AddCube(_mesh, "visor", new Vector3(0f, 1.665f, 0.20f),
                new Vector3(0.31f, 0.085f, 0.035f),
                new Color(0.08f, 0.13f, 0.17f));
            AddCube(_mesh, "lens", new Vector3(0f, 1.668f, 0.222f),
                new Vector3(0.24f, 0.04f, 0.012f),
                new Color(0.35f, 0.65f, 0.75f));
            AddCube(_mesh, "nvg", new Vector3(0.11f, 1.80f, 0.10f),
                new Vector3(0.075f, 0.07f, 0.13f), dark);

            // ---- legs: hip -> knee -> boot (the walk cycle swings at the
            // hip and bends the knee), with thigh gear up top.
            _legL = AddLimb(_mesh, "legL", new Vector3(-0.135f, 0.94f, 0f),
                new Vector3(0.205f, 0.44f, 0.23f), pants, -0.22f);
            _legR = AddLimb(_mesh, "legR", new Vector3(0.135f, 0.94f, 0f),
                new Vector3(0.205f, 0.44f, 0.23f), pants, -0.22f);
            _kneeL = AddLimb(_legL, "kneeL", new Vector3(0f, -0.44f, 0f),
                new Vector3(0.205f, 0.48f, 0.23f), pants, -0.24f);
            _kneeR = AddLimb(_legR, "kneeR", new Vector3(0f, -0.44f, 0f),
                new Vector3(0.205f, 0.48f, 0.23f), pants, -0.24f);
            foreach (var knee in new[] { _kneeL, _kneeR })
            {
                AddCube(knee, "boot", new Vector3(0f, -0.475f, 0.045f),
                    new Vector3(0.22f, 0.13f, 0.31f), dark);
                AddCube(knee, "bootCuff", new Vector3(0f, -0.36f, 0f),
                    new Vector3(0.225f, 0.10f, 0.24f), gear);
                AddCube(knee, "kneePad", new Vector3(0f, -0.02f, 0.12f),
                    new Vector3(0.175f, 0.15f, 0.06f), teamDark);
            }
            AddCube(_legR, "holster", new Vector3(0.115f, -0.26f, 0.01f),
                new Vector3(0.06f, 0.19f, 0.11f), dark);
            AddCube(_legL, "thighPouch", new Vector3(-0.11f, -0.28f, 0.02f),
                new Vector3(0.05f, 0.13f, 0.10f), gear);

            // ---- arms: shoulder -> elbow -> glove so the operator can hold
            // the gun in both hands instead of swinging two planks.
            _armL = BuildArm("armL", -0.345f, sleeve, teamDark, teamCol, gear,
                dark, out _elbowL);
            _armR = BuildArm("armR", 0.345f, sleeve, teamDark, teamCol, gear,
                dark, out _elbowR);

            // Gun pivot: in front of the right chest, where the posed hands
            // meet. GameManager moves this for aim / sprint / reload.
            var pivot = new GameObject("gunPivot");
            pivot.transform.SetParent(_mesh, false);
            pivot.transform.localPosition = new Vector3(0.34f, 1.25f, 0.34f);
            GunPivot = pivot.transform;

            // Muzzle flash — hidden until a shot.
            _muzzle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(_muzzle.GetComponent<Collider>());
            _muzzle.name = "muzzle";
            _muzzle.transform.SetParent(GunPivot, false);
            _muzzle.transform.localPosition = new Vector3(0f, 0f, 0.9f);
            _muzzle.transform.localScale = Vector3.zero;
            _muzzle.GetComponent<Renderer>().sharedMaterial =
                Fx.Sprite(new Color(1f, 0.88f, 0.35f, 0.95f));
            _muzzle.SetActive(false);

            RebuildGun();

            RegisterFlash(torso, baseCol);
            RegisterFlash(vest, gear);
            RegisterFlash(abdomen, baseCol);
            RegisterFlash(head, skin);
            RegisterFlash(helmet, teamDark);

            // Hit collider — what enemy raycasts hit (layer 8). The local
            // player needs none: other machines render their own copy.
            if (!IsLocal)
            {
                var col = gameObject.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 0.9f, 0f);
                col.radius = 0.4f;
                col.height = 1.8f;
                _hitCol = col;
                SetLayerRecursive(gameObject, 8);
            }
            else
            {
                SetLayerRecursive(gameObject, 9); // excluded from own aim ray
            }

            _lastPos = transform.position;
        }

        /// <summary>Two-segment arm: shoulder pivot with an elbow child.
        /// Positive x = the player's right arm.</summary>
        private Transform BuildArm(string name, float x, Color sleeveC, Color padC,
            Color bandC, Color cuffC, Color gloveC, out Transform elbow)
        {
            var shoulder = new GameObject(name).transform;
            shoulder.SetParent(_mesh, false);
            shoulder.localPosition = new Vector3(x, 1.44f, 0f);
            AddCube(shoulder, name + "_upper", new Vector3(0f, -0.16f, 0f),
                new Vector3(0.15f, 0.32f, 0.16f), sleeveC);
            AddCube(shoulder, "shoulderPad", new Vector3(Mathf.Sign(x) * 0.02f, -0.015f, 0f),
                new Vector3(0.175f, 0.115f, 0.22f), padC);
            AddCube(shoulder, name + "_band", new Vector3(0f, -0.235f, 0f),
                new Vector3(0.158f, 0.052f, 0.170f), bandC);
            elbow = new GameObject(name + "_elbow").transform;
            elbow.SetParent(shoulder, false);
            elbow.localPosition = new Vector3(0f, -0.32f, 0f);
            AddCube(elbow, name + "_fore", new Vector3(0f, -0.14f, 0f),
                new Vector3(0.132f, 0.28f, 0.142f), sleeveC);
            AddCube(elbow, name + "_cuff", new Vector3(0f, -0.235f, 0f),
                new Vector3(0.142f, 0.055f, 0.152f), cuffC);
            AddCube(elbow, "glove", new Vector3(0f, -0.30f, 0.01f),
                new Vector3(0.14f, 0.105f, 0.155f), gloveC);
            return shoulder;
        }

        /* ---------------- primitive helpers ---------------- */

        private static Transform AddCube(Transform parent, string name, Vector3 pos,
            Vector3 scale, Color c, float glow = 0f)
        {
            return AddPart(parent, PrimitiveType.Cube, name, pos, scale, c,
                Quaternion.identity, glow);
        }

        private static Transform AddSphere(Transform parent, string name, Vector3 pos,
            Vector3 scale, Color c)
        {
            return AddPart(parent, PrimitiveType.Sphere, name, pos, scale, c,
                Quaternion.identity, 0f);
        }

        private static Transform AddPart(Transform parent, PrimitiveType type,
            string name, Vector3 pos, Vector3 scale, Color c, Quaternion rot,
            float glow = 0f)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>()); // decorative only
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial =
                glow > 0f ? Fx.Glow(c, glow) : Fx.Std(c);
            return go.transform;
        }

        /// <summary>A limb mesh hanging below a pivot at the joint.</summary>
        private static Transform AddLimb(Transform parent, string name, Vector3 jointPos,
            Vector3 scale, Color c, float meshY)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = jointPos;
            AddCube(pivot, name + "_mesh", new Vector3(0f, meshY, 0f), scale, c);
            return pivot;
        }

        private void RegisterFlash(Transform t, Color baseCol)
        {
            var r = t.GetComponent<Renderer>();
            if (r == null) return;
            _flashRends.Add(r);
            _flashBase.Add(baseCol);
        }

        /* ---------------- gun models ---------------- */

        /// <summary>Accent colour per rarity (mirrors the HUD palette).</summary>
        public static Color RarityAccent(Rarity r)
        {
            switch (r)
            {
                case Rarity.Uncommon: return new Color(0.35f, 0.9f, 0.45f);
                case Rarity.Rare: return new Color(0.35f, 0.6f, 1f);
                case Rarity.Epic: return new Color(0.75f, 0.4f, 1f);
                case Rarity.Legendary: return new Color(1f, 0.6f, 0.15f);
                default: return new Color(0.75f, 0.76f, 0.78f);
            }
        }

        /// <summary>Diagnostic: which gun source the last build used
        /// ("kit:Kenney/Blaster/x" or "proc"), printed in the diag header.</summary>
        public static string LastGun = "?";

        /// <summary>Imported blaster per weapon. Kenney's kit is CC0; the
        /// mapping is by role (the longest models are the marksman/bolt guns)
        /// and lives here so a bad pairing is one edit, not a hunt.</summary>
        private static string BlasterKey(WeaponId id)
        {
            switch (id)
            {
                case WeaponId.Pistol: return "Kenney/Blaster/blasterA";
                case WeaponId.Smg: return "Kenney/Blaster/blasterG";
                case WeaponId.Shotgun: return "Kenney/Blaster/blasterJ";
                case WeaponId.Dmr: return "Kenney/Blaster/blasterE";
                case WeaponId.Sniper: return "Kenney/Blaster/blasterF";
                default: return "Kenney/Blaster/blasterD";
            }
        }

        private static float BlasterLength(WeaponId id) =>
            id == WeaponId.Pistol ? 0.34f
            : id == WeaponId.Smg ? 0.62f
            : id == WeaponId.Shotgun ? 0.86f
            : id == WeaponId.Dmr ? 1.06f
            : id == WeaponId.Sniper ? 1.22f
            : 0.94f;

        /// <summary>Designed primitive gun per weapon — receiver, handguard,
        /// barrel, muzzle device, stock, magazine and a real optic with a
        /// "sight" marker child (GameManager centres the FPP aim on it). Used
        /// by the player model and by weapon loot pickups (rarityTint tints
        /// the body with the rarity colour so pickups read at distance).</summary>
        public static GameObject BuildGunModel(WeaponId id, byte rarity,
            bool rarityTint, int finish = -1)
        {
            // Imported blaster (Kenney, CC0) when the pack is present. Its
            // silhouette is a real gun - receiver, barrel, stock, optic -
            // where the procedural build below is a stack of boxes. The
            // primitive build stays as the fallback, and as the thing loot
            // pickups use if the pack is missing.
            string bkey = BlasterKey(id);
            var blaster = ModelLibrary.Has(bkey)
                ? ModelLibrary.SpawnBarrelForward(bkey, null, Vector3.zero,
                    BlasterLength(id))
                : null;
            if (blaster != null)
            {
                LastGun = "kit:" + bkey.Substring(bkey.LastIndexOf('/') + 1);
                var gRoot = new GameObject("gun_" + id);
                blaster.transform.SetParent(gRoot.transform, false);

                var rs = blaster.GetComponentsInChildren<Renderer>();
                var bb = rs[0].bounds;
                foreach (var r in rs) bb.Encapsulate(r.bounds);

                // Barrel axis on y = 0 and the muzzle at the same tip the
                // procedural gun uses, so the flash and tracer origin line up
                // whichever model is in hand.
                float tip = BlasterLength(id) * 0.52f;
                blaster.transform.localPosition +=
                    new Vector3(0f, -bb.center.y, tip - bb.max.z);

                // The imported blaster is two-tone only, so the Locker's
                // WEAPON FINISH has to drive those two tones directly —
                // otherwise the finish swatches change nothing on the kit gun.
                Color twoA, twoB;
                if (rarityTint)
                {
                    twoA = Color.Lerp(new Color(0.18f, 0.19f, 0.21f),
                        RarityAccent((Rarity)rarity), 0.65f);
                    twoB = new Color(0.34f, 0.35f, 0.37f);
                }
                else if (finish >= 0)
                {
                    Skins.Weapon(finish, out var fBody, out var fMetal, out var fWood);
                    twoA = fBody;
                    twoB = Color.Lerp(fMetal, fWood, 0.35f);
                }
                else
                {
                    twoA = new Color(0.16f, 0.17f, 0.19f);
                    twoB = new Color(0.34f, 0.35f, 0.37f);
                }
                ModelLibrary.RecolourTwoTone(blaster, twoA, twoB);

                var sight = new GameObject("sight");
                sight.transform.SetParent(gRoot.transform, false);
                sight.transform.localPosition = new Vector3(
                    0f, bb.max.y - bb.center.y - 0.02f,
                    tip - BlasterLength(id) * 0.28f);
                return gRoot;
            }

            LastGun = "proc";
            var root = new GameObject("gun_" + id);
            var accent = RarityAccent((Rarity)rarity);
            Skins.Weapon(finish < 0 ? 0 : finish,
                out Color body, out Color steel, out Color wood);
            if (finish < 0)
            {
                body = rarityTint
                    ? Color.Lerp(new Color(0.18f, 0.19f, 0.21f), accent, 0.7f)
                    : new Color(0.15f, 0.15f, 0.17f);
                steel = new Color(0.10f, 0.10f, 0.12f);
                wood = new Color(0.34f, 0.25f, 0.16f);
            }
            var rail = new Color(0.09f, 0.09f, 0.11f);   // picatinny rail
            var gripC = new Color(0.13f, 0.13f, 0.15f);  // polymer grip
            var glass = new Color(0.16f, 0.28f, 0.34f);  // optic lens
            // Modern carbines ship with polymer furniture; only the shotgun
            // and the marksman/bolt guns keep the wooden look.
            var stock = id == WeaponId.Shotgun || id == WeaponId.Dmr
                        || id == WeaponId.Sniper
                ? wood : Color.Lerp(wood, body, 0.6f);

            // Shared: pistol grip + trigger guard read on every long gun.
            void Grip(float z)
            {
                GP(root, new Vector3(0f, -0.10f, z), new Vector3(0.055f, 0.15f, 0.085f),
                    gripC, Quaternion.Euler(-16f, 0f, 0f));
                GP(root, new Vector3(0f, -0.045f, z + 0.055f),
                    new Vector3(0.05f, 0.02f, 0.07f), steel, Quaternion.identity);
            }
            // Muzzle device: fat brake + tip hole.
            void Muzzle(float z)
            {
                GP(root, new Vector3(0f, 0f, z), new Vector3(0.062f, 0.062f, 0.10f),
                    steel, Quaternion.identity);
                GP(root, new Vector3(0f, 0f, z + 0.055f), new Vector3(0.034f, 0.034f, 0.03f),
                    Color.black, Quaternion.identity);
            }
            // Top rail strip along the receiver.
            void Rail(float z, float len)
            {
                GP(root, new Vector3(0f, 0.062f, z), new Vector3(0.045f, 0.018f, len),
                    rail, Quaternion.identity);
            }

            // Optic: rail block, body tube, lens, rear aperture ring — and
            // the "sight" marker exactly at the aperture centre so ADS can
            // park the reticle on the screen centre.
            void Optic(float z, float tubeR, float len, bool lens)
            {
                var sight = new GameObject("sight");
                sight.transform.SetParent(root.transform, false);
                float y = 0.062f + 0.018f / 2f + tubeR + 0.01f;
                sight.transform.localPosition = new Vector3(0f, y, z);

                GP(root, new Vector3(0f, 0.062f + 0.028f, z),
                    new Vector3(0.06f, 0.04f, len * 0.5f), rail, Quaternion.identity);
                GP(root, new Vector3(0f, y, z), new Vector3(tubeR * 2f, tubeR * 2f, len),
                    rail, Quaternion.identity);
                if (lens)
                    GP(root, new Vector3(0f, y, z + len * 0.5f + 0.005f),
                        new Vector3(tubeR * 1.7f, tubeR * 1.7f, 0.015f), glass,
                        Quaternion.identity);
                // Rear aperture: 4 thin cubes make a ring without a torus mesh.
                float rr = tubeR * 0.55f, rt = 0.012f;
                GP(root, new Vector3(0f, y + rr, z - len * 0.5f),
                    new Vector3(rr * 2f, rt, rt), rail, Quaternion.identity);
                GP(root, new Vector3(0f, y - rr, z - len * 0.5f),
                    new Vector3(rr * 2f, rt, rt), rail, Quaternion.identity);
                GP(root, new Vector3(rr, y, z - len * 0.5f),
                    new Vector3(rt, rr * 2f, rt), rail, Quaternion.identity);
                GP(root, new Vector3(-rr, y, z - len * 0.5f),
                    new Vector3(rt, rr * 2f, rt), rail, Quaternion.identity);
            }
            // Tiny red-dot emitter visible inside the tube.
            void Dot(float z, float y)
            {
                GP(root, new Vector3(0f, y, z), new Vector3(0.016f, 0.016f, 0.012f),
                    new Color(1f, 0.15f, 0.1f), Quaternion.identity);
            }

            switch (id)
            {
                case WeaponId.Rifle: // full-length AR pattern: handguard, tall mag, stock
                    GP(root, new Vector3(0f, 0f, 0.16f), new Vector3(0.075f, 0.10f, 0.44f),
                        body, Quaternion.identity);                        // receiver
                    GP(root, new Vector3(0f, 0.0f, 0.52f), new Vector3(0.062f, 0.07f, 0.30f),
                        body, Quaternion.identity);                        // handguard
                    for (int i = 0; i < 3; i++)                            // vent slots
                        GP(root, new Vector3(0f, 0.045f, 0.44f + i * 0.085f),
                            new Vector3(0.066f, 0.012f, 0.045f), steel, Quaternion.identity);
                    GP(root, new Vector3(0f, 0.005f, 0.775f), new Vector3(0.036f, 0.036f, 0.22f),
                        steel, Quaternion.identity);                       // barrel
                    Muzzle(0.885f);
                    GP(root, new Vector3(0f, -0.115f, 0.13f), new Vector3(0.052f, 0.16f, 0.085f),
                        accent, Quaternion.Euler(9f, 0f, 0f));             // magazine
                    GP(root, new Vector3(0f, -0.235f, 0.115f), new Vector3(0.046f, 0.075f, 0.07f),
                        accent, Quaternion.Euler(18f, 0f, 0f));
                    Grip(0.02f);
                    GP(root, new Vector3(0f, -0.005f, -0.21f), new Vector3(0.06f, 0.075f, 0.26f),
                        body, Quaternion.identity);                        // buffer tube
                    GP(root, new Vector3(0f, -0.02f, -0.33f), new Vector3(0.07f, 0.125f, 0.20f),
                        stock, Quaternion.identity);                       // stock
                    GP(root, new Vector3(0f, -0.085f, -0.36f), new Vector3(0.066f, 0.045f, 0.10f),
                        gripC, Quaternion.identity);                       // buttpad
                    Rail(0.16f, 0.42f);
                    Optic(0.20f, 0.028f, 0.11f, true);                     // red-dot sight
                    Dot(0.255f, 0.062f + 0.053f);
                    break;

                case WeaponId.Shotgun: // pump gun: fat tube, pump grip, shell carrier
                    GP(root, new Vector3(0f, 0f, 0.22f), new Vector3(0.082f, 0.095f, 0.46f),
                        body, Quaternion.identity);                        // receiver
                    GP(root, new Vector3(0f, -0.028f, 0.55f), new Vector3(0.052f, 0.052f, 0.42f),
                        steel, Quaternion.identity);                       // mag tube
                    GP(root, new Vector3(0f, 0.02f, 0.62f), new Vector3(0.055f, 0.055f, 0.34f),
                        steel, Quaternion.identity);                       // barrel
                    GP(root, new Vector3(0f, -0.075f, 0.50f), new Vector3(0.075f, 0.06f, 0.16f),
                        wood, Quaternion.Euler(0f, 0f, 0f));               // pump grip
                    Muzzle(0.80f);
                    GP(root, new Vector3(0f, -0.05f, 0.28f), new Vector3(0.06f, 0.05f, 0.12f),
                        accent, Quaternion.identity);                      // shell carrier
                    GP(root, new Vector3(0f, -0.02f, -0.06f), new Vector3(0.07f, 0.115f, 0.16f),
                        wood, Quaternion.Euler(-10f, 0f, 0f));             // wrist/grip
                    GP(root, new Vector3(0f, -0.01f, -0.26f), new Vector3(0.072f, 0.12f, 0.30f),
                        wood, Quaternion.identity);                        // stock
                    GP(root, new Vector3(0f, -0.07f, -0.38f), new Vector3(0.068f, 0.05f, 0.09f),
                        gripC, Quaternion.identity);                       // buttpad
                    Rail(0.16f, 0.24f);
                    Optic(0.14f, 0.022f, 0.08f, true);                     // bead-dot sight
                    Dot(0.185f, 0.062f + 0.043f);
                    break;

                case WeaponId.Pistol: // slide, frame, beavertail — no optic
                    GP(root, new Vector3(0f, 0.035f, 0.10f), new Vector3(0.058f, 0.075f, 0.26f),
                        steel, Quaternion.identity);                       // slide
                    for (int i = 0; i < 3; i++)                            // slide serrations
                        GP(root, new Vector3(0f, 0.035f, -0.015f + i * 0.028f),
                            new Vector3(0.062f, 0.06f, 0.008f), rail, Quaternion.identity);
                    GP(root, new Vector3(0f, -0.015f, 0.10f), new Vector3(0.05f, 0.045f, 0.24f),
                        body, Quaternion.identity);                        // frame
                    GP(root, new Vector3(0f, 0.04f, 0.245f), new Vector3(0.03f, 0.03f, 0.03f),
                        Color.black, Quaternion.identity);                 // bore
                    GP(root, new Vector3(0f, -0.095f, 0.015f), new Vector3(0.052f, 0.15f, 0.085f),
                        gripC, Quaternion.Euler(-18f, 0f, 0f));            // grip
                    GP(root, new Vector3(0f, 0.082f, 0.215f), new Vector3(0.012f, 0.022f, 0.012f),
                        accent, Quaternion.identity);                      // front sight
                    GP(root, new Vector3(0f, 0.082f, -0.02f), new Vector3(0.05f, 0.02f, 0.012f),
                        accent, Quaternion.identity);                      // rear sight
                    {
                        var sight = new GameObject("sight");
                        sight.transform.SetParent(root.transform, false);
                        sight.transform.localPosition = new Vector3(0f, 0.082f, 0.02f);
                    }
                    break;

                case WeaponId.Smg: // compact PDW: short receiver, folding stock, long mag
                    GP(root, new Vector3(0f, 0f, 0.14f), new Vector3(0.072f, 0.095f, 0.34f),
                        body, Quaternion.identity);                        // receiver
                    GP(root, new Vector3(0f, 0.005f, 0.38f), new Vector3(0.052f, 0.058f, 0.20f),
                        steel, Quaternion.identity);                       // shroud
                    GP(root, new Vector3(0f, 0.005f, 0.545f), new Vector3(0.03f, 0.03f, 0.14f),
                        steel, Quaternion.identity);                       // barrel
                    GP(root, new Vector3(0f, 0.005f, 0.63f), new Vector3(0.05f, 0.05f, 0.05f),
                        rail, Quaternion.identity);                        // flash hider
                    GP(root, new Vector3(0f, -0.145f, 0.13f), new Vector3(0.048f, 0.20f, 0.075f),
                        accent, Quaternion.Euler(6f, 0f, 0f));             // long mag
                    GP(root, new Vector3(0f, -0.26f, 0.11f), new Vector3(0.042f, 0.07f, 0.06f),
                        accent, Quaternion.Euler(14f, 0f, 0f));
                    Grip(0.0f);
                    GP(root, new Vector3(0f, 0.01f, -0.14f), new Vector3(0.05f, 0.07f, 0.16f),
                        steel, Quaternion.identity);                       // hinge block
                    GP(root, new Vector3(0f, -0.02f, -0.26f), new Vector3(0.045f, 0.09f, 0.10f),
                        steel, Quaternion.Euler(0f, 0f, 0f));              // folding brace
                    GP(root, new Vector3(0f, -0.02f, -0.31f), new Vector3(0.055f, 0.11f, 0.045f),
                        gripC, Quaternion.identity);                       // butt plate
                    Rail(0.10f, 0.28f);
                    Optic(0.13f, 0.026f, 0.10f, true);                     // compact dot
                    Dot(0.185f, 0.062f + 0.051f);
                    break;

                case WeaponId.Dmr: // marksman: 20" profile, ACOG, cheek riser
                    GP(root, new Vector3(0f, 0f, 0.24f), new Vector3(0.07f, 0.095f, 0.52f),
                        body, Quaternion.identity);                        // receiver
                    GP(root, new Vector3(0f, 0f, 0.62f), new Vector3(0.055f, 0.06f, 0.34f),
                        body, Quaternion.identity);                        // handguard
                    for (int i = 0; i < 4; i++)
                        GP(root, new Vector3(0f, 0.042f, 0.55f + i * 0.075f),
                            new Vector3(0.059f, 0.012f, 0.04f), steel, Quaternion.identity);
                    GP(root, new Vector3(0f, 0.005f, 0.92f), new Vector3(0.032f, 0.032f, 0.34f),
                        steel, Quaternion.identity);                       // barrel
                    Muzzle(1.085f);
                    GP(root, new Vector3(0f, -0.115f, 0.22f), new Vector3(0.05f, 0.15f, 0.08f),
                        accent, Quaternion.Euler(8f, 0f, 0f));             // magazine
                    Grip(0.06f);
                    GP(root, new Vector3(0f, -0.015f, -0.22f), new Vector3(0.065f, 0.11f, 0.34f),
                        wood, Quaternion.identity);                        // stock
                    GP(root, new Vector3(0f, 0.055f, -0.22f), new Vector3(0.05f, 0.035f, 0.22f),
                        wood, Quaternion.identity);                        // cheek riser
                    GP(root, new Vector3(0f, -0.075f, -0.37f), new Vector3(0.062f, 0.045f, 0.09f),
                        gripC, Quaternion.identity);
                    Rail(0.24f, 0.50f);
                    Optic(0.34f, 0.036f, 0.17f, true);                     // ACOG tube
                    Dot(0.415f, 0.062f + 0.058f);
                    break;

                case WeaponId.Sniper: // bolt gun: heavy barrel, big scope, bipod
                    GP(root, new Vector3(0f, 0f, 0.28f), new Vector3(0.068f, 0.09f, 0.58f),
                        body, Quaternion.identity);                        // action
                    GP(root, new Vector3(0f, 0.005f, 0.86f), new Vector3(0.042f, 0.042f, 0.62f),
                        steel, Quaternion.identity);                       // heavy barrel
                    GP(root, new Vector3(0f, 0.005f, 1.20f), new Vector3(0.055f, 0.055f, 0.07f),
                        rail, Quaternion.identity);                        // muzzle brake
                    GP(root, new Vector3(0f, -0.02f, 0.62f), new Vector3(0.055f, 0.05f, 0.16f),
                        steel, Quaternion.identity);                       // bolt shroud
                    GP(root, new Vector3(0.05f, 0.03f, 0.50f), new Vector3(0.02f, 0.02f, 0.09f),
                        accent, Quaternion.Euler(0f, 0f, 24f));            // bolt handle
                    GP(root, new Vector3(0f, -0.11f, 0.24f), new Vector3(0.048f, 0.10f, 0.10f),
                        accent, Quaternion.identity);                      // magwell
                    GP(root, new Vector3(0f, -0.075f, 0.02f), new Vector3(0.05f, 0.12f, 0.09f),
                        gripC, Quaternion.Euler(-18f, 0f, 0f));            // grip
                    GP(root, new Vector3(0f, -0.01f, -0.24f), new Vector3(0.07f, 0.12f, 0.42f),
                        wood, Quaternion.identity);                        // stock
                    GP(root, new Vector3(0f, 0.06f, -0.28f), new Vector3(0.052f, 0.035f, 0.24f),
                        wood, Quaternion.identity);                        // cheek riser
                    GP(root, new Vector3(0f, -0.075f, -0.44f), new Vector3(0.066f, 0.05f, 0.10f),
                        gripC, Quaternion.identity);                       // buttpad
                    // Bipod folded under the handguard.
                    GP(root, new Vector3(-0.045f, -0.075f, 0.75f), new Vector3(0.016f, 0.09f, 0.016f),
                        steel, Quaternion.Euler(0f, 0f, 28f));
                    GP(root, new Vector3(0.045f, -0.075f, 0.75f), new Vector3(0.016f, 0.09f, 0.016f),
                        steel, Quaternion.Euler(0f, 0f, -28f));
                    Rail(0.28f, 0.44f);
                    Optic(0.40f, 0.042f, 0.24f, true);                     // big scope
                    Dot(0.50f, 0.062f + 0.064f);
                    break;
            }
            return root;
        }

        private static void GP(GameObject root, Vector3 pos, Vector3 scale, Color c, Quaternion rot)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>()); // bullets pass through
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = Fx.Std(c);
        }

        private void RebuildGun()
        {
            // Detach the muzzle from the dying model first — Destroy kills
            // children too, and the flash must survive weapon swaps.
            if (_muzzle != null) _muzzle.transform.SetParent(GunPivot, false);
            if (_gunModel != null) Destroy(_gunModel);
            _builtWeapon = Weapon;
            _builtRarity = WeaponRarity;
            if (Weapon == WeaponId.None || GunPivot == null) return;

            _gunModel = BuildGunModel(Weapon, WeaponRarity, rarityTint: false,
                finish: IsLocal ? Settings.SkinWeapon : -1);
            _gunModel.transform.SetParent(GunPivot, false);
            _gunModel.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            // Cant 15° outboard on the CHILD (GameManager rewrites the pivot's
            // rotation with aim pitch every snapshot) so the barrel shows a
            // readable profile from the over-shoulder camera instead of a
            // 4px end-on sliver. While aiming GameManager eases the cant to
            // near zero so the optic lines up with the crosshair.
            _gunModel.transform.localRotation = Quaternion.Euler(0f, 15f, 0f);

            // Optic aperture centre in model space — GameManager centres the
            // FPP aim picture on this marker.
            var sight = _gunModel.transform.Find("sight");
            SightLocal = sight != null
                ? sight.localPosition
                : new Vector3(0f, 0.1f, 0.3f);

            float tip = Weapon == WeaponId.Pistol ? 0.28f
                : Weapon == WeaponId.Shotgun ? 0.85f
                : Weapon == WeaponId.Smg ? 0.66f
                : Weapon == WeaponId.Dmr ? 1.14f
                : Weapon == WeaponId.Sniper ? 1.24f
                : 0.94f;
            if (_muzzle != null)
            {
                // Follow the canted barrel: reparent under the gun model so
                // the flash sits at the yawed muzzle tip.
                _muzzle.transform.SetParent(_gunModel.transform, false);
                _muzzle.transform.localPosition = new Vector3(0f, 0f, tip);
            }
        }

        /// <summary>Brief flash at the gun tip (host fires immediately; clients
        /// get it from the Fired event).</summary>
        public void MuzzleFlash()
        {
            if (_muzzle == null) return;
            _muzzle.SetActive(true);
            _muzzleT = 0.06f;
            float s = 0.13f + UnityEngine.Random.value * 0.08f;
            _muzzle.transform.localScale = new Vector3(s, s, s);
            _muzzle.transform.localRotation =
                Quaternion.Euler(0f, 0f, UnityEngine.Random.value * 360f);
        }

        /* ---------------- remote interpolation ---------------- */

        public void QueueSnapshot(float x, float y, float z, float yaw, float pitch)
            => QueueSnapshot(Time.time, x, y, z, yaw, pitch);

        /// <summary>Queue a pose stamped with an explicit clock — the host
        /// feeds simulation time so interpolation does not depend on the
        /// render rate.</summary>
        public void QueueSnapshot(float time, float x, float y, float z, float yaw, float pitch)
        {
            _snaps.Add(new Snap
            {
                Time = time,
                X = x, Y = y, Z = z,
                Yaw = yaw, Pitch = pitch,
            });
            if (_snaps.Count > 30) _snaps.RemoveAt(0);
        }

        /// <summary>Render the remote player at (now − interp delay).</summary>
        public void RenderInterpolated(float renderTime)
        {
            if (_snaps.Count == 0) return;

            if (_snaps.Count == 1 || renderTime <= _snaps[0].Time)
            {
                Apply(_snaps[0]);
                return;
            }

            // Ahead of the buffer: a snapshot is late or a packet was lost.
            // Extrapolate briefly along the last known velocity instead of
            // freezing - the freeze is exactly what reads as a hitch on a
            // 120 Hz screen, where a 33 ms stall is four dropped frames.
            if (renderTime > _snaps[_snaps.Count - 1].Time)
            {
                var last = _snaps[_snaps.Count - 1];
                float age = renderTime - last.Time;
                if (_snaps.Count >= 2 && age < 0.5f)
                {
                    var prev = _snaps[_snaps.Count - 2];
                    float span = last.Time - prev.Time;
                    if (span > 0.0005f && age <= 1.5f * span)
                    {
                        float k = 1f + age / span;
                        transform.position = Vector3.Lerp(
                            new Vector3(prev.X, prev.Y, prev.Z),
                            new Vector3(last.X, last.Y, last.Z), k);
                        transform.rotation = Quaternion.Euler(0f,
                            Mathf.LerpAngle(prev.Yaw, last.Yaw, k), 0f);
                        GunPivot.localRotation = Quaternion.Euler(
                            Mathf.Lerp(prev.Pitch, last.Pitch, k), 0f, 0f);
                        return;
                    }
                }
                Apply(last);
                return;
            }

            for (int i = _snaps.Count - 1; i >= 0; i--)
            {
                if (_snaps[i].Time <= renderTime)
                {
                    if (i + 1 >= _snaps.Count) { Apply(_snaps[i]); return; }
                    var a = _snaps[i];
                    var b = _snaps[i + 1];

                    // A teleport (respawn, vehicle, revive warp) must not be
                    // slid across the map over one sample.
                    if ((new Vector3(b.X, b.Y, b.Z) - new Vector3(a.X, a.Y, a.Z))
                        .sqrMagnitude > 100f) { Apply(b); return; }

                    float span = b.Time - a.Time;
                    float t = span > 0.0001f ? Mathf.Clamp01((renderTime - a.Time) / span) : 1f;
                    float yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
                    Vector3 pos = Vector3.Lerp(new Vector3(a.X, a.Y, a.Z),
                                               new Vector3(b.X, b.Y, b.Z), t);
                    transform.position = pos;
                    transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    GunPivot.localRotation = Quaternion.Euler(Mathf.Lerp(a.Pitch, b.Pitch, t), 0f, 0f);
                    return;
                }
            }
            Apply(_snaps[_snaps.Count - 1]);
        }

        private void Apply(Snap s)
        {
            transform.position = new Vector3(s.X, s.Y, s.Z);
            transform.rotation = Quaternion.Euler(0f, s.Yaw, 0f);
            GunPivot.localRotation = Quaternion.Euler(s.Pitch, 0f, 0f);
        }

        public void Teleport(float x, float y, float z, float yaw)
        {
            _snaps.Clear();
            transform.position = new Vector3(x, y, z);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            _lastPos = transform.position;
            _speed = 0f;
        }

        /* ---------------- per-frame presentation ---------------- */

        private void Update()
        {
            float dt = Time.deltaTime;

            // Dead: the local corpse hides at once (its camera stays put);
            // a remote body falls, holds a beat, then sinks through the floor.
            if (!Alive && !IsLocal)
            {
                _deathT += dt;
                if (_deathT > 0.45f)
                {
                    Vector3 p = transform.position;
                    transform.position = new Vector3(p.x,
                        Mathf.Lerp(p.y, -1.6f, dt * 4f), p.z);
                }
            }
            else _deathT = 0f;

            // Motion sample first (always) so respawns don't spike the walk.
            Vector3 delta = transform.position - _lastPos;
            _lastPos = transform.position;
            if (dt > 1e-5f)
            {
                if (delta.sqrMagnitude > 100f) _speed = 0f; // teleport-scale jump
                else
                {
                    float speed = new Vector2(delta.x, delta.z).magnitude / dt;
                    _speed = Mathf.Lerp(_speed, speed, Mathf.Clamp01(dt * 10f));
                }
            }

            // Rebuild the gun when the active weapon (or rarity) changes.
            if (Weapon != _builtWeapon || WeaponRarity != _builtRarity) RebuildGun();

            // Muzzle flash decay.
            if (_muzzleT > 0f)
            {
                _muzzleT -= dt;
                if (_muzzleT <= 0f && _muzzle != null) _muzzle.SetActive(false);
            }

            // Hit flash.
            if (_hitFlash > 0f)
            {
                _hitFlash -= dt * 5f;
                float k = Mathf.Clamp01(_hitFlash);
                for (int i = 0; i < _flashRends.Count; i++)
                {
                    var r = _flashRends[i];
                    if (r != null)
                        r.material.color = Color.Lerp(_flashBase[i], Color.white, k);
                }
            }

            // Hit flinch: the body jerks back for a beat so a landed shot
            // reads on the target, not just in the hit marker.
            if (_flinch > 0f) _flinch -= dt * 6f;

            if (_mesh == null) return;
            // A remote corpse stays up for the fall, then hides while the
            // root finishes sinking (the local body hides immediately).
            bool corpse = Alive || (!IsLocal && _deathT < 1.4f);
            _mesh.gameObject.SetActive(corpse);
            if (!corpse) return;
            if (!Alive)
            {
                // Collapse onto the back — an exponential settle works from
                // standing or straight out of the DBNO tip-over.
                _mesh.localRotation = Quaternion.Slerp(_mesh.localRotation,
                    Quaternion.Euler(-88f, 0f, 0f), 1f - Mathf.Exp(-9f * dt));
                return;
            }

            // DBNO pose: tip over onto the back while downed (Slerp so the
            // collapse reads as an animation, not a snap). The hit flinch is
            // folded into the same target so the two can't fight each other.
            bool poseDown = Downed;
            // Stance blend weights (smoothed): crouch folds the operator into
            // a squat, prone lays the body flat along +forward.
            float kc = Stance == 1 ? 1f : 0f;
            float kp = Stance == 2 ? 1f : 0f;
            if (poseDown) { kc = 0f; kp = 0f; }
            _poseCrouch = Mathf.MoveTowards(_poseCrouch, kc, dt * 7f);
            _poseProne = Mathf.MoveTowards(_poseProne, kp, dt * 7f);

            Quaternion want;
            if (poseDown) want = Quaternion.Euler(-82f, 0f, 0f);
            else if (_poseProne > 0.001f)
                want = Quaternion.Slerp(Quaternion.Euler(6f * _poseCrouch, 0f, 0f),
                    Quaternion.Euler(82f, 0f, 0f), _poseProne);
            else want = Quaternion.Euler(6f * _poseCrouch, 0f, 0f);
            if (_flinch > 0f)
                want *= Quaternion.Euler(-9f * Mathf.Clamp01(_flinch), 0f, 0f);
            _mesh.localRotation = Quaternion.Slerp(_mesh.localRotation, want,
                Mathf.Clamp01(dt * 10f));

            // Body height: crouch squats 0.41 m lower (the legs fold so the
            // boots stay on the ground), prone drops near the floor. The
            // remote idle bob rides on top instead of overwriting y.
            float wantY = Mathf.Lerp(0f, -0.41f, _poseCrouch);
            wantY = Mathf.Lerp(wantY, -0.02f, _poseProne);
            if (!IsLocal && !poseDown) wantY += Mathf.Sin(Time.time * 2f) * 0.02f;
            var lp = _mesh.localPosition;
            lp.x = 0f; lp.z = 0f;
            lp.y = Mathf.Lerp(lp.y, wantY, Mathf.Clamp01(dt * 12f));
            _mesh.localPosition = lp;

            // Hit capsule follows the stance so a crouched or prone body is
            // genuinely harder to hit (and a prone body's capsule lies along
            // +forward where the mesh is drawn).
            if (_hitCol != null)
            {
                float th = Stance == 2 ? 1.7f : Stance == 1 ? Rules.CrouchHeight : Rules.StandHeight;
                int dir = Stance == 2 ? 2 : 1;
                Vector3 cc = Stance == 2 ? new Vector3(0f, 0.30f, 0.80f)
                    : new Vector3(0f, th * 0.5f, 0f);
                float cr = Stance == 2 ? 0.32f : 0.4f;
                _hitCol.direction = dir;
                _hitCol.height = Mathf.MoveTowards(_hitCol.height, th, dt * 7f);
                _hitCol.center = Vector3.MoveTowards(_hitCol.center, cc, dt * 4f);
                _hitCol.radius = Mathf.MoveTowards(_hitCol.radius, cr, dt * 4f);
            }

            // Walk cycle from actual motion — works for the local controller
            // and for snapshot-interpolated remotes alike. Stances damp the
            // swing: a squat shuffles, a prone body crawls.
            float swing = Mathf.Clamp01(_speed / 5f)
                          * (1f - _poseCrouch * 0.5f) * (1f - _poseProne * 0.75f);
            _walkPhase += dt * (4f + _speed * 1.7f);
            float ang = Mathf.Sin(_walkPhase) * 42f * swing;
            // Crouch folds both legs into a squat: thighs forward (negative
            // X), knees folded back (positive X).
            float squatThigh = -78f * _poseCrouch;
            float squatKnee = 112f * _poseCrouch;
            if (_legL != null) _legL.localRotation = Quaternion.Euler(ang + squatThigh, 0f, 0f);
            if (_legR != null) _legR.localRotation = Quaternion.Euler(-ang + squatThigh, 0f, 0f);
            // Knees bend backward only: locked through mid-stance, a deep
            // flex at mid-swing so the boot never scuffs, a little give at
            // heel strike and toe-off. The right knee runs a half-phase
            // behind the left so each leg bends on ITS forward swing.
            float kneeL = Mathf.Max(0f, 10f - 55f * Mathf.Cos(_walkPhase)) * swing;
            float kneeR = Mathf.Max(0f, 10f + 55f * Mathf.Cos(_walkPhase)) * swing;
            if (_kneeL != null) _kneeL.localRotation = Quaternion.Euler(kneeL + squatKnee, 0f, 0f);
            if (_kneeR != null) _kneeR.localRotation = Quaternion.Euler(kneeR + squatKnee, 0f, 0f);

            // Two-handed weapon hold. Weights ease so aim / sprint / reload
            // never snap; remotes take ADS from the snapshot flag (32) and
            // infer sprint from speed (their gun follows pitch either way).
            float aimT = AimPose;
            float sprT = IsLocal ? SprintPose : Mathf.Clamp01((_speed - 4.2f) / 1.6f);
            float relT = IsLocal ? ReloadPose : 0f;
            float pk = 1f - Mathf.Exp(-12f * dt);
            _poseAim = Mathf.Lerp(_poseAim, aimT, pk);
            _poseSprint = Mathf.Lerp(_poseSprint, sprT, pk);
            _poseReload = Mathf.Lerp(_poseReload, relT, pk);

            float aim = _poseAim, spr = _poseSprint, rel = _poseReload;
            // Right (trigger) arm: grip in front of the chest; aim raises
            // it; sprint tucks it low; reload keeps the hand on the grip.
            float rX = Mathf.Lerp(-38f, -78f, aim);
            float rY = Mathf.Lerp(-8f, -5f, aim);
            float rZ = Mathf.Lerp(-6f, -2f, aim);
            float rE = Mathf.Lerp(-58f, -30f, aim);
            rX = Mathf.Lerp(rX, -22f, spr);
            rY = Mathf.Lerp(rY, -16f, spr);
            rE = Mathf.Lerp(rE, -74f, spr);
            rX = Mathf.Lerp(rX, -34f, rel);
            rE = Mathf.Lerp(rE, -52f, rel);
            // Left (support) arm: reaches across to the handguard; reload
            // drops it toward the magazine.
            float lX = Mathf.Lerp(-46f, -76f, aim);
            float lY = Mathf.Lerp(10f, 4f, aim);
            float lZ = Mathf.Lerp(62f, 56f, aim);
            float lE = Mathf.Lerp(-52f, -32f, aim);
            lX = Mathf.Lerp(lX, -30f, spr);
            lZ = Mathf.Lerp(lZ, 70f, spr);
            lE = Mathf.Lerp(lE, -66f, spr);
            lX = Mathf.Lerp(lX, -18f, rel);
            lZ = Mathf.Lerp(lZ, 22f, rel);
            lE = Mathf.Lerp(lE, -86f, rel);

            float swayAmt = 1f - Mathf.Clamp01(aim * 0.8f);
            float armSwing = ang * 0.16f * swayAmt;
            if (_armR != null) _armR.localRotation = Quaternion.Euler(rX - armSwing, rY, rZ);
            if (_armL != null) _armL.localRotation = Quaternion.Euler(lX + armSwing, lY, lZ);
            if (_elbowR != null) _elbowR.localRotation = Quaternion.Euler(rE, 0f, 0f);
            if (_elbowL != null) _elbowL.localRotation = Quaternion.Euler(lE, 0f, 0f);
        }

        /// <summary>Does a bullet impact at <paramref name="worldHit"/> count
        /// as a headshot against this body in its current stance? Standing and
        /// crouched use the familiar height rule; a prone body lies along
        /// +forward, so its head is the far end of the capsule.</summary>
        public bool IsHeadshot(Vector3 worldHit)
        {
            Vector3 d = worldHit - transform.position;
            if (Stance == 2) return Vector3.Dot(d, transform.forward) > 1.25f;
            return d.y >= (Stance == 1 ? 1.0f : 1.45f);
        }

        public void FlashDamage()
        {
            _hitFlash = 1f;
            _flinch = 1f;   // body jerks back — the shot reads on the target
        }

        public void ResetVisual(float x, float y, float z, float yaw)
        {
            Alive = true;
            Hp = Rules.PlayerMaxHp;
            RespawnSec = -1;
            Downed = false;
            BleedPct = 0;
            RevivePct = 0;
            Stance = 0;
            _poseCrouch = 0f;
            _poseProne = 0f;
            _flinch = 0f;
            _deathT = 0f;
            Teleport(x, y, z, yaw);
            transform.position = new Vector3(x, y, z);
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
