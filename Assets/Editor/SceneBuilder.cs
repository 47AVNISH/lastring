using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LastRing.EditorTools
{
    /// <summary>Creates the Main scene and player settings programmatically —
    /// no hand-authored .unity YAML. Also usable as a headless compile check:
    ///   Unity -batchmode -quit -projectPath royale -executeMethod LastRing.EditorTools.SceneBuilder.BatchCheck
    /// exits non-zero if any script fails to compile (the method never runs).</summary>
    public static class SceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Main.unity";

        [MenuItem("LastRing/Create Main Scene")]
        public static void CreateSceneFromMenu()
        {
            Build();
            Debug.Log("[LastRing] Main scene created at " + ScenePath);
        }

        /// <summary>Batch entry point: build the scene, then exit 0.</summary>
        public static void BatchCheck()
        {
            Build();
            Debug.Log("LASTRING_BATCH_OK");
            EditorApplication.Exit(0);
        }

        /// <summary>Batch entry point: full Windows standalone player build.
        ///   Unity -batchmode -quit -projectPath royale -executeMethod LastRing.EditorTools.SceneBuilder.BatchBuildPlayer
        /// Exits 0 with LASTRING_BUILD_OK, or 1 with LASTRING_BUILD_FAILED.</summary>
        public static void BatchBuildPlayer()
        {
            Build();

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Builds/Windows/LastRing.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                Debug.LogError("LASTRING_BUILD_FAILED " + report.summary.result +
                               " errors=" + report.summary.totalErrors);
                EditorApplication.Exit(1);
            }

            Debug.Log("LASTRING_BUILD_OK bytes=" + report.summary.totalSize);
            EditorApplication.Exit(0);
        }

        /// <summary>Batch entry point: Android APK (needs the Android Build
        /// Support + SDK/NDK/JDK modules installed).
        ///   Unity -batchmode -quit -projectPath royale -executeMethod LastRing.EditorTools.SceneBuilder.BatchBuildAndroid
        /// Exits 0 with LASTRING_APK_OK, or 1 with LASTRING_APK_FAILED.</summary>
        public static void BatchBuildAndroid()
        {
            Build();

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Builds/Android/LastRing.apk",
                target = BuildTarget.Android,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                Debug.LogError("LASTRING_APK_FAILED " + report.summary.result +
                               " errors=" + report.summary.totalErrors);
                EditorApplication.Exit(1);
            }

            Debug.Log("LASTRING_APK_OK bytes=" + report.summary.totalSize);
            EditorApplication.Exit(0);
        }

        private static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
                AssetDatabase.CreateFolder("Assets", "Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            EnsureReferenceMaterials();

            PlayerSettings.productName = "LastRing";
            PlayerSettings.companyName = "LastRing";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.lastring.game");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.lastring.game");
            // Landscape-only, but both ways — flipping the phone 180° must
            // not fight the app (mobile UX pass).
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>Ship reference materials in Resources/ so their shaders are
        /// always included in player builds — Shader.Find returns null in
        /// builds for shaders nothing references, and our scene is empty.</summary>
        private static void EnsureReferenceMaterials()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            EnsureMaterial("Assets/Resources/fx_standard.mat", "Standard");
            EnsureMaterial("Assets/Resources/fx_sprite.mat", "Sprites/Default");
            EnsureMaterial("Assets/Resources/fx_sky.mat", "Skybox/Procedural");
        }

        private static void EnsureMaterial(string path, string shaderName)
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) return;
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[LastRing] editor shader not found: " + shaderName);
                return;
            }
            AssetDatabase.CreateAsset(new Material(shader), path);
            Debug.Log("[LastRing] created reference material " + path);
        }
    }
}
