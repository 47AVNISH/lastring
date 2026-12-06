using System.Collections.Generic;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Pooled bullet tracers: thin glowing streaks that live for a
    /// fraction of a second.</summary>
    public static class Tracers
    {
        private sealed class Tracer
        {
            public GameObject Go;
            public float Age;
            public float Life;
            public Renderer Rend;
            public Color Color;
        }

        private static readonly List<Tracer> Active = new List<Tracer>();
        private static Transform _root;
        private static Material _mat;

        public static void Init(Transform root)
        {
            _root = root;
            if (_mat == null)
            {
                _mat = Fx.Sprite(Color.white);
            }
        }

        public static void Spawn(Vector3 from, Vector3 to, Color color, float width = 0.05f)
        {
            if (_root == null) return;
            Vector3 dir = to - from;
            float len = dir.magnitude;
            if (len < 0.05f) return;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "tracer";
            go.transform.SetParent(_root, false);
            go.transform.position = from + dir * 0.5f;
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.localScale = new Vector3(width, width, len);

            var rend = go.GetComponent<Renderer>();
            var mat = new Material(_mat) { color = color };
            rend.sharedMaterial = mat;

            Active.Add(new Tracer
            {
                Go = go,
                Age = 0f,
                Life = 0.075f,
                Rend = rend,
                Color = color,
            });
        }

        public static void Tick(float dt)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var t = Active[i];
                t.Age += dt;
                if (t.Age >= t.Life)
                {
                    Object.Destroy(t.Go);
                    Active.RemoveAt(i);
                    continue;
                }
                float k = 1f - t.Age / t.Life;
                var c = t.Color;
                c.a = k;
                t.Rend.material.color = c;
                var s = t.Go.transform.localScale;
                s.x = s.y = Mathf.Lerp(0.01f, 0.05f, k);
                t.Go.transform.localScale = s;
            }
        }

        public static void Clear()
        {
            foreach (var t in Active) if (t.Go != null) Object.Destroy(t.Go);
            Active.Clear();
        }
    }
}
