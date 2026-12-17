using System.Collections.Generic;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Optional imported-model layer (CC0 Kenney packs). Every lookup
    /// is allowed to fail: callers keep their procedural fallback, so a
    /// missing or half-imported pack can never break a match. Models are
    /// normalised on spawn (scale to a target height/length, feet on y=0) so
    /// the source pack's units do not matter.</summary>
    public static class ModelLibrary
    {
        private const string Root = "Models/Kenney/";

        private static readonly Dictionary<string, GameObject> Cache =
            new Dictionary<string, GameObject>();
        private static readonly HashSet<string> Missing = new HashSet<string>();

        /// <summary>Load (and cache) a model prefab. A key without a slash is
        /// resolved under <c>Models/Kenney/</c>; a key with one is treated as a
        /// full Resources path (KayKit packs use their own folders). Returns
        /// null when the asset is absent; the negative result is cached too,
        /// so a missing key costs one lookup for the whole session.</summary>
        public static GameObject Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (Cache.TryGetValue(key, out var cached)) return cached;
            if (Missing.Contains(key)) return null;

            // Three key styles: a bare Kenney name ("tree_oak"), a pack path
            // ("KayKit/City/dumpster"), or a full Resources path
            // ("Models/KayKit/City/dumpster").
            var path = key.StartsWith("Models/") ? key
                     : key.IndexOf('/') >= 0 ? "Models/" + key
                     : Root + key;
            var go = Resources.Load<GameObject>(path);
            if (go == null)
            {
                Missing.Add(key);
                return null;
            }
            Cache[key] = go;
            return go;
        }

        public static bool Has(string key) => Get(key) != null;

        /// <summary>Recolour an imported tree so its canopy and bark match the
        /// active map's procedural palette. Kenney nature materials are
        /// untextured flat colours, so <c>_Color</c> is the albedo and this is
        /// a true re-colour rather than a tint.</summary>
        public static void TintTree(GameObject go, Color bark, Color leaf)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                Material[] swap = null;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    string n = m.name.ToLowerInvariant();
                    Color? c = null;
                    if (n.Contains("leaf")) c = leaf;
                    else if (n.Contains("wood") || n.Contains("bark")) c = bark;
                    if (c == null) continue;
                    if (swap == null) swap = (Material[])mats.Clone();
                    swap[i] = Tinted(m, c.Value);
                }
                if (swap != null) r.sharedMaterials = swap;
            }
        }

        /// <summary>Recolour a rock: stone/soil to the procedural rock colour,
        /// moss to a muted olive so it does not glow against the terrain.</summary>
        public static void TintRock(GameObject go, Color stone)
        {
            var moss = new Color(0.24f, 0.29f, 0.16f);
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                Material[] swap = null;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    string n = m.name.ToLowerInvariant();
                    Color c = n.Contains("grass") || n.Contains("leaf") ? moss : stone;
                    if (swap == null) swap = (Material[])mats.Clone();
                    swap[i] = Tinted(m, c);
                }
                if (swap != null) r.sharedMaterials = swap;
            }
        }

        /// <summary>A renderer can carry several materials in one mesh (Kenney
        /// trees mix a bark and a leaf submesh in one renderer). A property
        /// block overrides the whole renderer, not one slot, so a flat model is
        /// recoloured by swapping in cached tinted clones instead. The cache is
        /// keyed by source material + colour, so every tree on a map still
        /// shares a handful of materials and batches as before.</summary>
        private static Material Tinted(Material src, Color c)
        {
            var key = (src.GetInstanceID(), c);
            if (TintCache.TryGetValue(key, out var cached)) return cached;

            var inst = new Material(src) { name = src.name + "_tint" };
            inst.color = c;
            TintCache[key] = inst;
            return inst;
        }

        private static readonly Dictionary<(int, Color), Material> TintCache =
            new Dictionary<(int, Color), Material>();

        /// <summary>Which bounding-box axis the target size applies to.</summary>
        public enum Fit { Height, Length, Width }

        /// <summary>Instantiate a model under <paramref name="parent"/> at a
        /// world position/yaw, strip its physics (the simulation owns
        /// collision), scale it uniformly so the chosen axis equals
        /// <paramref name="target"/>, and sit its lowest vertex on
        /// <paramref name="groundY"/>. Null when the asset is missing.</summary>
        public static GameObject Spawn(string key, Transform parent, Vector3 pos,
            float yaw, float target, Fit fit = Fit.Height, float groundY = 0f)
        {
            var src = Get(key);
            if (src == null) return null;

            var go = Object.Instantiate(src, parent);
            go.name = "model_" + key;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            StripPhysics(go);
            Normalise(go, target, fit, groundY);
            return go;
        }

        /// <summary>Like <see cref="Spawn(string, Transform, Vector3, float, float, Fit, float)"/> but re-centres the model on the
        /// requested point using its measured bounds. Imported kit pieces do
        /// not agree on where their pivot sits (a facade tile is authored
        /// corner-first, a roof centre-first), and a building placed by pivot
        /// drifts half its own width away from the collision box it is meant
        /// to dress.</summary>
        public static GameObject SpawnCentred(string key, Transform parent,
            Vector3 pos, float yaw, float target, Fit fit = Fit.Width)
        {
            var go = Spawn(key, parent, pos, yaw, target, fit);
            if (go == null) return null;
            var b = BoundsOf(go.GetComponentsInChildren<Renderer>());
            go.transform.position += new Vector3(pos.x - b.center.x, 0f,
                pos.z - b.center.z);
            return go;
        }

        /// <summary>Spawn a hand prop with its **longest horizontal axis
        /// rotated onto +Z** (a gun's barrel axis in this project), then fit
        /// that length to <paramref name="target"/>. Imported guns are authored
        /// facing wherever the artist felt like - Kenney's blasters are wide,
        /// Quaternius' are long - so guessing a yaw per pack is a bug farm.
        /// The caller re-measures to place the muzzle.</summary>
        public static GameObject SpawnBarrelForward(string key, Transform parent,
            Vector3 pos, float target)
        {
            var src = Get(key);
            if (src == null) return null;
            var go = Object.Instantiate(src, parent);
            go.name = "model_" + key;
            StripPhysics(go);

            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) { Object.Destroy(go); return null; }

            var b = BoundsOf(rs);
            // Measured off the FBX (Vertices arrays): every Kenney blaster is
            // long on Z with the muzzle at -Z once imported, which pointed the
            // barrel back at the player in first person (we saw the bore).
            // 180° about Y sends the muzzle to +Z. An X-long import is turned
            // from +X onto +Z instead.
            go.transform.rotation = Quaternion.Euler(0f,
                b.size.x > b.size.z ? -90f : 180f, 0f);
            b = BoundsOf(rs);
            float len = Mathf.Max(0.0001f, b.size.z);
            go.transform.localScale *= target / len;
            b = BoundsOf(rs);
            // Centre it in X/Z, sit it on its lowest point, at the requested spot.
            go.transform.position = pos + new Vector3(-b.center.x, -b.min.y, -b.center.z);
            return go;
        }

        /// <summary>Paint every renderer with one flat material. Kenney's kit
        /// ships a single grey material and relies on vertex colours, which the
        /// Standard shader ignores - so without this a "minigun" imports as a
        /// white toy. Assigns the whole sharedMaterials array: an FBX renderer
        /// with several submeshes keeps its original materials in slots 1..n
        /// if you only set sharedMaterial (that is why the first blaster pass
        /// still showed Kenney's purple paint on the body).</summary>
        public static void RecolourUniform(GameObject go, Color c)
        {
            var mat = Fx.Std(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        /// <summary>Two-tone tactical repaint for a multi-material kit gun:
        /// coloured (saturated) submeshes become the receiver colour, neutral
        /// grey metal parts become shaded metal. This keeps the model's
        /// panel break-up while replacing toy colours with a proper gunmetal
        /// silhouette (rarity pickups still pass a tinted body colour).</summary>
        public static void RecolourTwoTone(GameObject go, Color body, Color metal)
        {
            var bodyMat = Fx.Std(body);
            var matsField = new System.Collections.Generic.Dictionary<int, Material>();
            Material Shade(float k)
            {
                int key = Mathf.RoundToInt(Mathf.Clamp(k, 0.3f, 1.3f) * 100f);
                if (!matsField.TryGetValue(key, out var m))
                {
                    m = Fx.Std(new Color(
                        Mathf.Clamp01(metal.r * k), Mathf.Clamp01(metal.g * k),
                        Mathf.Clamp01(metal.b * k)));
                    matsField[key] = m;
                }
                return m;
            }
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Color c = mats[i] != null ? mats[i].color : Color.gray;
                    float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    float mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                    float sat = mx > 0.02f ? (mx - mn) / mx : 0f;
                    mats[i] = sat > 0.16f ? bodyMat : Shade(0.45f + mx * 0.75f);
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        /// <summary>Instantiate a model as a child at local zero, for character
        /// bodies and hand props. Grounding uses the parent's Y so the model's
        /// feet sit on the player's feet, not on world zero.</summary>
        public static GameObject SpawnLocal(string key, Transform parent,
            float target, Fit fit = Fit.Height)
        {
            var src = Get(key);
            if (src == null) return null;

            var go = Object.Instantiate(src, parent);
            go.name = "model_" + key;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            StripPhysics(go);
            Normalise(go, target, fit, parent.position.y);
            return go;
        }

        /// <summary>Apply the raycast layer to a model and all its children
        /// (imported hierarchies default to layer 0).</summary>
        public static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }

        private static void StripPhysics(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
            {
                c.enabled = false;          // leave the physics world immediately
                Object.Destroy(c);
            }
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true))
                Object.Destroy(rb);
        }

        private static void Normalise(GameObject go, float target, Fit fit, float groundY)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return;

            var b = BoundsOf(rs);
            float axis = fit == Fit.Length ? b.size.z : fit == Fit.Width ? b.size.x : b.size.y;
            if (axis <= 0.0001f) return;

            go.transform.localScale *= target / axis;

            // Re-measure after scaling, then drop the feet onto the ground.
            b = BoundsOf(rs);
            go.transform.position += Vector3.up * (groundY - b.min.y);
        }

        private static Bounds BoundsOf(Renderer[] rs)
        {
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }
    }
}
