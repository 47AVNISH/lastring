using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Renders the battle-royale zone as a translucent cylinder wall
    /// around the current safe circle.</summary>
    public sealed class ZoneRenderer : MonoBehaviour
    {
        private GameObject _wall;
        private Renderer _rend;
        private Material _mat;

        public static ZoneRenderer Create(Transform root)
        {
            var go = new GameObject("ZoneWall");
            go.transform.SetParent(root, false);
            var zr = go.AddComponent<ZoneRenderer>();

            zr._wall = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(zr._wall.GetComponent<Collider>());
            zr._wall.name = "zoneCylinder";
            zr._wall.transform.SetParent(go.transform, false);

            zr._mat = Fx.Sprite(Color.white);
            zr._wall.GetComponent<Renderer>().sharedMaterial = zr._mat;
            zr._rend = zr._wall.GetComponent<Renderer>();
            return zr;
        }

        private void Update()
        {
            var sim = GameManager.I?.Sim;
            if (sim == null || sim.Zone == null || sim.Mode != MatchMode.Royale
                || GameManager.I.State == GameState.Lobby)
            {
                if (_wall.activeSelf) _wall.SetActive(false);
                return;
            }
            if (!_wall.activeSelf) _wall.SetActive(true);

            var zone = sim.Zone;
            float h = 60f;
            _wall.transform.position = new Vector3(zone.CenterX, h * 0.5f, zone.CenterZ);
            _wall.transform.localScale = new Vector3(zone.Radius * 2f, h * 0.5f, zone.Radius * 2f);

            Color c = zone.Shrinking
                ? new Color(1f, 0.45f, 0.15f, 0.30f)
                : new Color(0.2f, 0.75f, 1f, 0.22f);
            // Gentle pulse while holding so the wall reads as alive.
            c.a += Mathf.Sin(Time.time * 2.2f) * 0.04f;
            _mat.color = c;
        }
    }
}
