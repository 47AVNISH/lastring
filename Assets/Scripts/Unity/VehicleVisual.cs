using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Procedural box-car built from primitives — no imported assets.
    /// Each hull gets a palette colour so teammates can tell cars apart, the
    /// body leans into acceleration and turns, and a destroyed hull goes
    /// matte black.</summary>
    public sealed class VehicleVisual : MonoBehaviour
    {
        public int Id;
        public bool Active = true;
        public float Hp = Rules.VehicleHp;

        private Transform _tilt;          // body + cabin + wheels lean here
        private readonly Transform[] _wheels = new Transform[4];
        private float _wheelSpin;         // accumulated roll, degrees
        private float _steer;             // front-wheel yaw, degrees
        private Renderer[] _all;          // every hull renderer
        private Color[] _allBase;         // ...and their pristine colours
        private float _lastSpeed;
        private float _lastYaw;

        /// <summary>Radius of the box car's wheel (cylinder radius 0.5 scaled
        /// by 0.88). Used to convert ground speed into roll.</summary>
        private const float WheelRadius = 0.44f;

        private static readonly int[] Palette =
        {
            0xE8B33A, 0x4FA3D1, 0xD9534F, 0x7FC26B, 0xB07CC6,
        };

        private int _paint = -1;
        private bool _imported;       // true when the hull is an imported model

        /// <summary>Recolour the body panels with the player's locker paint.
        /// Applied to the local driver's car; the rest keep their per-id
        /// palette so cars remain distinguishable on the field.</summary>
        public void SetPaint(int paint)
        {
            if (paint == _paint || _allBase == null) return;
            if (_imported) { _paint = paint; return; } // CC0 hulls keep their paint
            _paint = paint;
            Skins.Vehicle(paint, out Color body, out _);
            if (_allBase.Length > 0) _allBase[0] = body;          // hull
            if (_allBase.Length > 1) _allBase[1] = body * 0.90f;  // hood
            if (_allBase.Length > 2) _allBase[2] = body * 0.82f;  // cabin
        }

        public static VehicleVisual Create(int id, Transform root)
        {
            var go = new GameObject("vehicle_" + id);
            go.transform.SetParent(root, false);
            // Layer 8: raycastable (so the hull can be shot) but ignored by
            // the camera's wall-pull spherecast, which would otherwise slam
            // the third-person camera into the car's own body while driving.
            SetLayer(go, 8);

            var v = go.AddComponent<VehicleVisual>();
            v.Id = id;
            v.Build(id);
            return v;
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }

        private void Build(int id)
        {
            Color baseCol = IdToColor(id);
            _tilt = new GameObject("tilt").transform;
            _tilt.SetParent(transform, false);

            // Optional imported hull (CC0 Kenney car kit). The simulation
            // treats every vehicle as the same radius, so swapping the mesh is
            // purely cosmetic; a missing model falls back to the box car.
            string key = id % 3 == 0 ? "car_suv" : id % 3 == 1 ? "car_sedan" : "car_van";
            var model = ModelLibrary.Spawn(key, _tilt, Vector3.zero, 0f, 4.3f,
                ModelLibrary.Fit.Length);
            if (model != null)
            {
                BuildImported(model);
                return;
            }

            // Body panels.
            Box(_tilt, "hull", new Vector3(0f, 0.72f, 0f),
                new Vector3(2.1f, 0.85f, 4.5f), baseCol);
            Box(_tilt, "hood", new Vector3(0f, 1.16f, 1.45f),
                new Vector3(1.9f, 0.16f, 1.5f), baseCol * 0.9f);
            Box(_tilt, "cabin", new Vector3(0f, 1.52f, -0.45f),
                new Vector3(1.85f, 0.82f, 2.2f), baseCol * 0.82f);

            // Glass so the cabin reads as a car, not a block.
            Color glass = new Color(0.16f, 0.22f, 0.28f);
            Box(_tilt, "glass_f", new Vector3(0f, 1.5f, 0.7f),
                new Vector3(1.7f, 0.66f, 0.1f), glass);
            Box(_tilt, "glass_r", new Vector3(0f, 1.5f, -1.58f),
                new Vector3(1.7f, 0.6f, 0.1f), glass);

            // Bumpers + roof rail (dark trim).
            var trim = new Color(0.17f, 0.18f, 0.2f);
            Box(_tilt, "bumper_f", new Vector3(0f, 0.5f, 2.3f),
                new Vector3(2.15f, 0.34f, 0.3f), trim);
            Box(_tilt, "bumper_r", new Vector3(0f, 0.5f, -2.3f),
                new Vector3(2.15f, 0.34f, 0.3f), trim);
            Box(_tilt, "rail", new Vector3(0f, 1.97f, -0.45f),
                new Vector3(1.5f, 0.12f, 1.7f), trim);

            // Headlights / taillights.
            Box(_tilt, "light_l", new Vector3(-0.72f, 0.92f, 2.26f),
                new Vector3(0.44f, 0.24f, 0.12f), new Color(1f, 0.95f, 0.75f));
            Box(_tilt, "light_r", new Vector3(0.72f, 0.92f, 2.26f),
                new Vector3(0.44f, 0.24f, 0.12f), new Color(1f, 0.95f, 0.75f));
            Box(_tilt, "tail_l", new Vector3(-0.72f, 0.92f, -2.26f),
                new Vector3(0.4f, 0.2f, 0.12f), new Color(0.85f, 0.15f, 0.12f));
            Box(_tilt, "tail_r", new Vector3(0.72f, 0.92f, -2.26f),
                new Vector3(0.4f, 0.2f, 0.12f), new Color(0.85f, 0.15f, 0.12f));

            // Wheels — cylinders laid on their side, parented to the hull so
            // they lean with it. The front pair steers and all four roll with
            // ground speed, which is what sells a car as moving on wheels
            // rather than sliding on a sled.
            var wheelCol = new Color(0.11f, 0.11f, 0.12f);
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? -1.02f : 1.02f;
                float sz = i < 2 ? 1.45f : -1.45f;
                var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Destroy(w.GetComponent<Collider>());
                w.name = "wheel_" + i;
                w.transform.SetParent(_tilt, false);
                w.transform.localPosition = new Vector3(sx, WheelRadius, sz);
                w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                w.transform.localScale = new Vector3(0.88f, 0.3f, 0.88f);
                w.GetComponent<Renderer>().sharedMaterial = Fx.Std(wheelCol);
                _wheels[i] = w.transform;
            }

            // Every renderer plus its pristine colour: damage/wreck tinting
            // always recomputes from the original instead of compounding.
            _all = GetComponentsInChildren<Renderer>();
            _allBase = new Color[_all.Length];
            for (int i = 0; i < _all.Length; i++)
                _allBase[i] = _all[i].sharedMaterial.color;
        }

        /// <summary>An imported hull keeps its own multi-material paint; we
        /// only add the raycast hitbox the snapshot-driven damage code needs.</summary>
        private void BuildImported(GameObject model)
        {
            _imported = true;
            ModelLibrary.SetLayer(model, 8);

            var hit = new GameObject("hitbox");
            hit.transform.SetParent(_tilt, false);
            hit.layer = 8;
            var bc = hit.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0.8f, 0f);
            bc.size = new Vector3(2.15f, 1.6f, 4.4f);

            _all = GetComponentsInChildren<Renderer>();
            _allBase = new Color[_all.Length];
            for (int i = 0; i < _all.Length; i++)
                if (_all[i].sharedMaterial != null)
                    _allBase[i] = _all[i].sharedMaterial.color;
        }

        private static Color IdToColor(int id)
        {
            int rgb = Palette[Mathf.Abs(id) % Palette.Length];
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private static Renderer Box(Transform parent, string name, Vector3 pos,
            Vector3 scale, Color col)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>()); // only the hull keeps one
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = Fx.Std(col);
            return go.GetComponent<Renderer>();
        }

        /// <summary>Host/snapshot driven: pose, body lean and wrecked repaint.</summary>
        public void ApplyState(bool active, float hp, float speed, float yaw, float dt)
        {
            Active = active;
            Hp = hp;

            // Body lean: pitch into acceleration, roll into the turn.
            if (dt > 0.0001f && _tilt != null)
            {
                float accel = (speed - _lastSpeed) / dt;
                float yawRate = Mathf.DeltaAngle(_lastYaw, yaw) / dt;
                _lastSpeed = speed;
                _lastYaw = yaw;
                float pitch = Mathf.Clamp(-accel * 0.16f, -5f, 5f);
                float roll = Mathf.Clamp(-yawRate * speed * 0.10f, -6f, 6f);
                var want = Quaternion.Euler(pitch, 0f, roll);
                _tilt.localRotation = Quaternion.Slerp(_tilt.localRotation, want,
                    1f - Mathf.Exp(-8f * dt));

                // Wheels: all four roll with signed ground speed, the front
                // pair steers into the turn. yawRate is deg/s and positive is
                // a right turn, so the sign needs no flip forward - only when
                // reversing, where the same wheel input produces the opposite
                // heading change.
                float circumference = 2f * Mathf.PI * WheelRadius;
                _wheelSpin = Mathf.Repeat(
                    _wheelSpin + speed / circumference * 360f * dt, 360f);
                float dir = speed >= 0f ? 1f : -1f;
                float wantSteer = Mathf.Clamp(yawRate * dir * 0.28f, -28f, 28f);
                _steer = Mathf.Lerp(_steer, wantSteer, 1f - Mathf.Exp(-10f * dt));
                for (int i = 0; i < _wheels.Length; i++)
                {
                    if (_wheels[i] == null) continue;
                    _wheels[i].localRotation =
                        Quaternion.Euler(0f, i < 2 ? _steer : 0f, 0f) *
                        Quaternion.AngleAxis(_wheelSpin, Vector3.right) *
                        Quaternion.Euler(0f, 0f, 90f);
                }
            }

            if (_all == null) return;
            bool wrecked = !active;
            if (_imported)
            {
                if (!wrecked) return; // CC0 paint is left alone until it burns
                var charred = new Color(0.10f, 0.10f, 0.11f);
                foreach (var r in _all)
                {
                    if (r == null) continue;
                    var mpb = new MaterialPropertyBlock();
                    r.GetPropertyBlock(mpb);
                    mpb.SetColor("_Color", charred);
                    r.SetPropertyBlock(mpb);
                }
                return;
            }
            // While merely damaged the panels darken toward soot; everything
            // else keeps its hue. A wreck goes uniformly charred.
            float panelTint = Mathf.Lerp(0.22f, 1f, Mathf.Clamp01(hp / Rules.VehicleHp));
            for (int i = 0; i < _all.Length; i++)
            {
                var r = _all[i];
                if (r == null) continue;
                Color c = _allBase[i];
                if (wrecked) c *= 0.30f;
                else if (i < 3) c *= panelTint;   // hull, hood, cabin
                r.sharedMaterial.color = c;
            }
        }
    }
}
