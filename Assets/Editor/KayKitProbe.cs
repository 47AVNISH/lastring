using System.Text;
using UnityEditor;
using UnityEngine;

namespace LastRing.EditorTools
{
    /// <summary>One-shot inspector for the KayKit packs: prints every clip,
    /// avatar type and city-block bounds into the batch log, so the runtime
    /// loader can be written against the real names instead of guesses.</summary>
    public static class KayKitProbe
    {
        private static readonly string[] Assets =
        {
            "Assets/Resources/Models/KayKit/Characters/Knight.fbx",
            "Assets/Resources/Models/KayKit/Characters/Ranger.fbx",
            "Assets/Resources/Models/KayKit/Characters/Rogue.fbx",
            "Assets/Resources/Models/KayKit/Anims/Rig_Medium_General.fbx",
            "Assets/Resources/Models/KayKit/Anims/Rig_Medium_MovementBasic.fbx",
        };

        public static void Run()
        {
            foreach (var path in Assets)
            {
                var log = new StringBuilder("[KayKit] " + path + "\n");
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (o is AnimationClip clip)
                        log.Append($"  clip '{clip.name}' len={clip.length:F2}\n");
                    else if (o is Avatar avatar)
                        log.Append($"  avatar '{avatar.name}' valid={avatar.isValid} human={avatar.isHuman}\n");
                    else if (o is GameObject go)
                        DumpGo(go, log);
                }
                Debug.Log(log.ToString());
            }

            foreach (var f in new[] { "building_A", "building_B", "building_C",
                "building_D", "building_E", "building_F", "watertower", "streetlight" })
            {
                var p = $"Assets/Resources/Models/KayKit/City/{f}.fbx";
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) { Debug.Log($"[KayKit] city {f} missing"); continue; }
                var inst = (GameObject)Object.Instantiate(go);
                var rs = inst.GetComponentsInChildren<Renderer>();
                if (rs.Length == 0) { Debug.Log($"[KayKit] city {f} no renderers"); continue; }
                var b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                Debug.Log($"[KayKit] city {f} size={b.size.x:F2} x {b.size.y:F2} x {b.size.z:F2} " +
                          $"minY={b.min.y:F2} mats={rs.Length}");
                Object.DestroyImmediate(inst);
            }
        }

        private static void DumpGo(GameObject go, StringBuilder log)
        {
            log.Append($"  prefab '{go.name}'\n");
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                var b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                log.Append($"    bounds {b.size.x:F2} x {b.size.y:F2} x {b.size.z:F2} minY={b.min.y:F2} renderers={rs.Length}\n");
            }
            int n = 0;
            foreach (var t in go.GetComponentsInChildren<Transform>())
            {
                if (n++ > 40) break;
                log.Append($"    bone {t.name}\n");
            }
        }
    }
}
