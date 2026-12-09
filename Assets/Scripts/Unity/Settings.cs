using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>User settings, persisted in PlayerPrefs and applied live.
    /// CODM-style options: look sensitivity (touch + mouse), SFX volume,
    /// shadow quality and anti-aliasing. Defaults follow the platform
    /// (phones get 2x MSAA, desktop 4x) until the user overrides them.</summary>
    public static class Settings
    {
        public static float SensTouch = 0.14f;   // 0.05 .. 0.35, step 0.02
        public static float SensMouse = 0.20f;   // 0.05 .. 0.60, step 0.05
        public static float Volume = 1f;         // 0 .. 1, step 0.1
        public static bool Shadows = true;
        public static int Msaa = 2;              // 0 / 2 / 4
        public static int GyroMode;              // 0 off / 1 always / 2 ADS only
        public static float GyroSens = 1.2f;     // 0.2 .. 3.0, step 0.1

        public static void Load()
        {
            SensTouch = Mathf.Clamp(PlayerPrefs.GetFloat("set.sensTouch", 0.14f), 0.05f, 0.35f);
            SensMouse = Mathf.Clamp(PlayerPrefs.GetFloat("set.sensMouse", 0.20f), 0.05f, 0.60f);
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat("set.vol", 1f));
            Shadows = PlayerPrefs.GetInt("set.shadows", 1) == 1;
            Msaa = PlayerPrefs.GetInt("set.msaa", Application.isMobilePlatform ? 2 : 4);
            GyroMode = Mathf.Clamp(PlayerPrefs.GetInt("set.gyro", 0), 0, 2);
            GyroSens = Mathf.Clamp(PlayerPrefs.GetFloat("set.gyroSens", 1.2f), 0.2f, 3.0f);
            Apply();
        }

        public static void Save()
        {
            PlayerPrefs.SetFloat("set.sensTouch", SensTouch);
            PlayerPrefs.SetFloat("set.sensMouse", SensMouse);
            PlayerPrefs.SetFloat("set.vol", Volume);
            PlayerPrefs.SetInt("set.shadows", Shadows ? 1 : 0);
            PlayerPrefs.SetInt("set.msaa", Msaa);
            PlayerPrefs.SetInt("set.gyro", GyroMode);
            PlayerPrefs.SetFloat("set.gyroSens", GyroSens);
            PlayerPrefs.Save();
            Apply();
        }

        /// <summary>Push every setting into the live systems — safe to call
        /// after any change; nothing here allocates.</summary>
        public static void Apply()
        {
            InputManager.TouchSensitivity = SensTouch;
            InputManager.MouseSensitivity = SensMouse;
            InputManager.GyroMode = GyroMode;
            InputManager.GyroSens = GyroSens;
            Sfx.Volume = Volume;
            QualitySettings.shadows = Shadows ? ShadowQuality.All : ShadowQuality.Disable;
            QualitySettings.antiAliasing = Msaa;
        }
    }
}
