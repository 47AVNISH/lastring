using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Build-safe material factory. Shader.Find("Standard") returns
    /// null in player builds when nothing in the build references the shader
    /// (our scene is empty), so SceneBuilder ships reference materials in
    /// Resources/ — anything under Resources is always included, dragging its
    /// shader into the build too. We clone those. If they're somehow missing,
    /// fall back to the engine's default material, which always ships.</summary>
    public static class Fx
    {
        private static Material _std;
        private static Material _sprite;
        private static Material _sky;

        /// <summary>Opaque tinted material (Standard shader).</summary>
        public static Material Std(Color c)
        {
            if (_std == null) _std = Load("fx_standard", "Standard");
            return new Material(_std) { color = c };
        }

        /// <summary>Tinted material with a matching self-lit lift (Standard
        /// shader, _EMISSION on). Used for team accents: without it the
        /// helmet band, shoulder pads and back plate fall into silhouette
        /// the moment the sun is behind the player, and the operator reads
        /// as one dark blob instead of a soldier you can identify.
        ///
        /// The keyword itself is enabled on the shipped fx_standard.mat, not
        /// here: Unity strips shader variants no asset references, so turning
        /// _EMISSION on at runtime would silently do nothing in a player
        /// build. This only sets the colour — black on the base material
        /// means every ordinary Fx.Std part still emits nothing.</summary>
        /// <param name="c">Albedo tint.</param>
        /// <param name="lift">Emission as a fraction of the tint (0.3–0.5
        /// reads as "lit marking", not neon).</param>
        public static Material Glow(Color c, float lift)
        {
            var m = Std(c);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * lift);
            m.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return m;
        }

        /// <summary>Procedural skybox material (gradient + sun disc). Null
        /// only if the shader truly isn't there — callers fall back to a
        /// solid clear colour.</summary>
        public static Material Sky()
        {
            if (_sky == null)
            {
                _sky = Resources.Load<Material>("fx_sky");
                if (_sky == null)
                {
                    var shader = Shader.Find("Skybox/Procedural");
                    if (shader != null) _sky = new Material(shader);
                }
            }
            return _sky == null ? null : new Material(_sky);
        }

        /// <summary>Transparent tinted material (Sprites/Default shader).</summary>
        public static Material Sprite(Color c)
        {
            if (_sprite == null) _sprite = Load("fx_sprite", "Sprites/Default");
            return new Material(_sprite) { color = c };
        }

        private static Material Load(string resourcesName, string shaderName)
        {
            // Primary: reference material created by SceneBuilder (build-safe).
            var fromResources = Resources.Load<Material>(resourcesName);
            if (fromResources != null) return fromResources;

            // Editor (or a build made after SceneBuilder ran): direct lookup.
            var shader = Shader.Find(shaderName);
            if (shader != null) return new Material(shader);

            // Last resort: the engine default material always ships.
            try
            {
                var fallback = Resources.GetBuiltinResource<Material>("Default-Material.mat");
                if (fallback != null)
                {
                    Debug.LogWarning("[Fx] " + shaderName + " missing — using default material");
                    return fallback;
                }
            }
            catch { /* fall through */ }

            Debug.LogError("[Fx] no material available for " + shaderName);
            return new Material(Shader.Find("Hidden/InternalErrorShader"));
        }
    }

    /// <summary>Expanding + fading sphere for explosion VFX. Attach to a
    /// renderer's GameObject; destroys itself when done.</summary>
    public sealed class FxBubble : MonoBehaviour
    {
        public float Life = 0.4f;
        public float MaxScale = 7f;
        public Color Color = new Color(1f, 0.5f, 0.15f);

        private float _t;
        private Renderer _r;
        private Material _m;
        private float _startScale;

        private void Start()
        {
            _r = GetComponent<Renderer>();
            if (_r != null)
            {
                _m = _r.material; // instance — safe to fade
            }
            _startScale = transform.localScale.x;
        }

        private void Update()
        {
            _t += Time.deltaTime;
            float f = Mathf.Clamp01(_t / Mathf.Max(0.01f, Life));
            float scale = Mathf.Lerp(_startScale, MaxScale, f);
            transform.localScale = new Vector3(scale, scale, scale);
            if (_m != null)
            {
                var c = Color;
                c.a = 1f - f;
                _m.color = c;
            }
            if (f >= 1f) Destroy(gameObject);
        }
    }
}
