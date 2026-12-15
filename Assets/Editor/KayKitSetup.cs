using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LastRing.EditorTools
{
    /// <summary>Switch the KayKit animation FBX files to Legacy and print
    /// their binding paths. Legacy clips can be added to a plain
    /// <see cref="Animation"/> component at runtime, which avoids authoring an
    /// AnimatorController asset for every character.</summary>
    public static class KayKitSetup
    {
        private static readonly string[] Anims =
        {
            "Assets/Resources/Models/KayKit/Anims/Rig_Medium_General.fbx",
            "Assets/Resources/Models/KayKit/Anims/Rig_Medium_MovementBasic.fbx",
        };

        public static void Run()
        {
            foreach (var path in Anims)
            {
                var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi == null) { Debug.Log("[KayKitSetup] no importer " + path); continue; }
                mi.animationType = ModelImporterAnimationType.Legacy;
                mi.SaveAndReimport();
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            foreach (var path in Anims)
            {
                var log = new StringBuilder("[KayKitSetup] " + path + "\n");
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(o is AnimationClip clip)) continue;
                    if (clip.name.StartsWith("__preview")) continue;
                    log.Append($"  clip '{clip.name}' legacy={clip.legacy} len={clip.length:F2}\n");
                    if (clip.name == "Walking_A" || clip.name == "Idle_A"
                        || clip.name == "Use_Item")
                    {
                        var binds = AnimationUtility.GetCurveBindings(clip);
                        int n = 0;
                        foreach (var b in binds)
                        {
                            if (n++ > 8) break;
                            log.Append($"    path '{b.path}' prop {b.propertyName}\n");
                        }
                    }
                }
                Debug.Log(log.ToString());
            }

            Debug.Log("[KayKitSetup] Resources folder=" +
                Resources.LoadAll<AnimationClip>("Models/KayKit/Anims").Length +
                " general=" + Resources.LoadAll<AnimationClip>(
                    "Models/KayKit/Anims/Rig_Medium_General").Length +
                " movement=" + Resources.LoadAll<AnimationClip>(
                    "Models/KayKit/Anims/Rig_Medium_MovementBasic").Length);
            Debug.Log("[KayKitSetup] load Knight=" +
                (Resources.Load<GameObject>("Models/KayKit/Characters/Knight") != null) +
                " kenney=" +
                (Resources.Load<GameObject>("Models/Kenney/tree_oak") != null) +
                " allModels=" +
                string.Join(",", Resources.LoadAll<GameObject>("Models")
                    .Select(g => g.name).Take(30)));
        }
    }
}
