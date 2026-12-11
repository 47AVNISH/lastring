using System.Collections.Generic;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Procedurally generated sound effects — no audio assets needed.
    /// Every clip is synthesised once at startup.</summary>
    public static class Sfx
    {
        private const int Rate = 44100;
        private static AudioSource _src;
        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static System.Random _rng = new System.Random(12345);

        /// <summary>Master SFX volume (user setting, 0..1) — multiplied into
        /// every one-shot so the settings screen controls all sound.</summary>
        public static float Volume = 1f;

        public static void Init(GameObject host)
        {
            _src = host.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.spatialBlend = 0f;
            _src.volume = 1f;

            Clips["shot"] = Make("shot", 0.10f, (t, n) =>
            {
                // Noise burst + low thump: a cheap gunshot.
                float env = Mathf.Exp(-t * 45f);
                float noise = (float)(n * 2 - 1) * env;
                float thump = Mathf.Sin(2f * Mathf.PI * 90f * t) * Mathf.Exp(-t * 25f) * 0.8f;
                return noise * 0.55f + thump;
            });

            Clips["shotgun"] = Make("shotgun", 0.16f, (t, n) =>
            {
                float env = Mathf.Exp(-t * 28f);
                float noise = (float)(n * 2 - 1) * env;
                float thump = Mathf.Sin(2f * Mathf.PI * 60f * t) * Mathf.Exp(-t * 16f);
                return noise * 0.6f + thump * 0.9f;
            });

            // SMG: short, high, dry crack — the fastest firing gun needs the
            // cheapest tail or overlapping shots turn into mush.
            Clips["smg"] = Make("smg", 0.07f, (t, n) =>
            {
                float env = Mathf.Exp(-t * 70f);
                float noise = (float)(n * 2 - 1) * env;
                float thump = Mathf.Sin(2f * Mathf.PI * 150f * t) * Mathf.Exp(-t * 40f);
                return noise * 0.5f + thump * 0.6f;
            });

            // DMR: one hard, mid-pitched report per trigger press.
            Clips["dmr"] = Make("dmr", 0.22f, (t, n) =>
            {
                float env = Mathf.Exp(-t * 30f);
                float noise = (float)(n * 2 - 1) * env;
                float crack = Mathf.Sin(2f * Mathf.PI * 210f * t) * Mathf.Exp(-t * 34f);
                float body = Mathf.Sin(2f * Mathf.PI * 80f * t) * Mathf.Exp(-t * 18f);
                return noise * 0.55f + crack * 0.5f + body * 0.7f;
            });

            // Sniper: deep boom with a long decaying tail.
            Clips["sniper"] = Make("sniper", 0.5f, (t, n) =>
            {
                float env = Mathf.Exp(-t * 9f);
                float noise = (float)(n * 2 - 1) * env * 0.55f;
                float boom = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(95f, 40f, t / 0.5f) * t)
                    * Mathf.Exp(-t * 7f);
                float crack = Mathf.Sin(2f * Mathf.PI * 900f * t) * Mathf.Exp(-t * 60f) * 0.5f;
                return noise + boom * 0.95f + crack;
            });

            Clips["hit"] = Make("hit", 0.05f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * 950f * t) * Mathf.Exp(-t * 70f));

            Clips["hurt"] = Make("hurt", 0.14f, (t, n) =>
            {
                float env = Mathf.Exp(-t * 22f);
                return ((float)(n * 2 - 1) * 0.4f + Mathf.Sin(2f * Mathf.PI * 140f * t) * 0.8f) * env;
            });

            Clips["kill"] = Make("kill", 0.30f, (t, n) =>
            {
                float f = Mathf.Lerp(520f, 130f, t / 0.30f);
                return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 9f);
            });

            Clips["pickup"] = Make("pickup", 0.16f, (t, n) =>
            {
                float f = t < 0.08f ? 660f : 990f;
                return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 14f) * 0.8f;
            });

            Clips["click"] = Make("click", 0.04f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * 1250f * t) * Mathf.Exp(-t * 90f));

            Clips["countdown"] = Make("countdown", 0.12f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * 700f * t) * Mathf.Exp(-t * 35f));

            Clips["start"] = Make("start", 0.45f, (t, n) =>
            {
                float f = Mathf.Lerp(440f, 880f, t / 0.45f);
                return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 6f) * 0.9f;
            });

            Clips["end"] = Make("end", 0.7f, (t, n) =>
            {
                float f = Mathf.Lerp(660f, 220f, t / 0.7f);
                return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 4.5f) * 0.9f;
            });

            Clips["zone"] = Make("zone", 0.5f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(300f, 180f, t / 0.5f) * t) * Mathf.Exp(-t * 5f) * 0.7f);

            Clips["explosion"] = Make("explosion", 0.55f, (t, n) =>
            {
                // Deep rumble + noise blast, like a frag grenade.
                float env = Mathf.Exp(-t * 7f);
                float noise = (float)(n * 2 - 1) * env;
                float boom = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(120f, 45f, t / 0.55f) * t)
                    * Mathf.Exp(-t * 6f);
                return noise * 0.65f + boom * 0.95f;
            });

            Clips["throw"] = Make("throw", 0.18f, (t, n) =>
            {
                // Whoosh: filtered noise sweeping up then away.
                float env = Mathf.Sin(Mathf.Clamp01(t / 0.18f) * Mathf.PI);
                return (float)(n * 2 - 1) * env * 0.35f;
            });

            Clips["heal"] = Make("heal", 0.35f, (t, n) =>
            {
                float f = Mathf.Lerp(520f, 780f, t / 0.35f);
                return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 5f) * 0.6f;
            });

            Clips["step"] = Make("step", 0.09f, (t, n) =>
            {
                // Boot on gravel: a short low thud plus a granular crunch.
                float thud = Mathf.Sin(2f * Mathf.PI * 92f * t) * Mathf.Exp(-t * 30f);
                float grit = ((float)(n * 2 - 1) * 0.55f
                              + Mathf.Sin(2f * Mathf.PI * 1900f * t) * 0.2f)
                             * Mathf.Exp(-t * 80f);
                return thud * 0.85f + grit;
            });
        }

        private static AudioClip Make(string name, float seconds, System.Func<float, float, float> gen)
        {
            int len = Mathf.CeilToInt(seconds * Rate);
            var data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / Rate;
                data[i] = Mathf.Clamp(gen(t, (float)_rng.NextDouble()), -1f, 1f) * 0.7f;
            }
            var clip = AudioClip.Create(name, len, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static void Play(string name, float volume = 1f, float pitch = 1f)
        {
            if (_src == null || !Clips.TryGetValue(name, out var clip)) return;
            _src.pitch = pitch;
            _src.PlayOneShot(clip, Mathf.Clamp01(volume * Volume));
            _src.pitch = 1f;
        }

        /// <summary>Play at a world position: attenuated by distance from the
        /// main camera and panned to the side the sound came from.</summary>
        public static void PlayAt(string name, Vector3 worldPos, float maxVol = 1f)
        {
            var cam = Camera.main;
            if (cam == null) { Play(name, maxVol); return; }
            float dist = Vector3.Distance(cam.transform.position, worldPos);
            float vol = Mathf.Clamp01(1f - dist / 55f) * maxVol * Volume;
            if (vol <= 0.02f) return;
            float pan = 0f;
            Vector3 right = cam.transform.right;
            Vector3 to = (worldPos - cam.transform.position).normalized;
            pan = Mathf.Clamp(Vector3.Dot(to, right), -1f, 0.85f) * 0.7f;
            if (_src == null || !Clips.TryGetValue(name, out var clip)) return;
            _src.panStereo = pan;
            _src.PlayOneShot(clip, vol);
            _src.panStereo = 0f;
        }
    }
}
