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
        public static bool GyroInvert;           // escape hatch for odd sensors

        /// <summary>Frame-rate cap: 0 = match the display (up to 120),
        /// 1 = 60, 2 = 90, 3 = 120. Phones with a 120 Hz panel were being
        /// pinned to 60 by the old hard-coded targetFrameRate.</summary>
        public static int FpsCap;

        // Cosmetics (locker). 0 = the shipped default look.
        public static int SkinOutfit;
        public static int SkinWeapon;
        public static int SkinVehicle;
        public static int SkinCharacter;   // 0 = procedural soldier; 1..3 optional bodies

        /// <summary>Loadout primary index (Loadouts) used on spawn.</summary>
        public static int LoadoutPrimary;

        public static void Load()
        {
            SensTouch = Mathf.Clamp(PlayerPrefs.GetFloat("set.sensTouch", 0.14f), 0.05f, 0.35f);
            SensMouse = Mathf.Clamp(PlayerPrefs.GetFloat("set.sensMouse", 0.20f), 0.05f, 0.60f);
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat("set.vol", 1f));
            Shadows = PlayerPrefs.GetInt("set.shadows", 1) == 1;
            Msaa = PlayerPrefs.GetInt("set.msaa", Application.isMobilePlatform ? 2 : 4);
            GyroMode = Mathf.Clamp(PlayerPrefs.GetInt("set.gyro", 0), 0, 2);
            GyroSens = Mathf.Clamp(PlayerPrefs.GetFloat("set.gyroSens", 1.2f), 0.2f, 3.0f);
            GyroInvert = PlayerPrefs.GetInt("set.gyroInv", 0) == 1;
            FpsCap = Mathf.Clamp(PlayerPrefs.GetInt("set.fps", 0), 0, 3);
            SkinOutfit = Mathf.Clamp(PlayerPrefs.GetInt("set.skinOutfit", 0), 0, Skins.OutfitCount - 1);
            SkinWeapon = Mathf.Clamp(PlayerPrefs.GetInt("set.skinWeapon", 0), 0, Skins.WeaponCount - 1);
            SkinVehicle = Mathf.Clamp(PlayerPrefs.GetInt("set.skinVehicle", 0), 0, Skins.VehicleCount - 1);
            SkinCharacter = Mathf.Clamp(PlayerPrefs.GetInt("set.skinChar", 0), 0, Skins.CharCount - 1);
            LoadoutPrimary = LastRing.Core.Loadouts.Clamp(
                PlayerPrefs.GetInt("set.loadout", 0));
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
            PlayerPrefs.SetInt("set.gyroInv", GyroInvert ? 1 : 0);
            PlayerPrefs.SetInt("set.fps", FpsCap);
            PlayerPrefs.SetInt("set.skinOutfit", SkinOutfit);
            PlayerPrefs.SetInt("set.skinWeapon", SkinWeapon);
            PlayerPrefs.SetInt("set.skinVehicle", SkinVehicle);
            PlayerPrefs.SetInt("set.skinChar", SkinCharacter);
            PlayerPrefs.SetInt("set.loadout", LoadoutPrimary);
            PlayerPrefs.Save();
            Apply();
        }

        /// <summary>The display's refresh rate, clamped to what the game is
        /// willing to render (60..120). Android sometimes reports 0/NaN for
        /// the current mode, so anything implausible falls back to 60.</summary>
        public static int RefreshRate()
        {
            float hz = 0f;
            try { hz = (float)Screen.currentResolution.refreshRateRatio.value; }
            catch { hz = 0f; }
            if (float.IsNaN(hz) || hz < 30f || hz > 240f) hz = 60f;
            return Mathf.Clamp(Mathf.RoundToInt(hz), 60, 120);
        }

        /// <summary>Effective frame cap after the user's choice.</summary>
        public static int TargetFps()
        {
            switch (FpsCap)
            {
                case 1: return 60;
                case 2: return 90;
                case 3: return 120;
                default: return RefreshRate();
            }
        }

        /// <summary>Apply the frame cap AND ask Android for a matching display
        /// mode. targetFrameRate alone leaves a 120 Hz panel running at 60 —
        /// Unity never switches the mode unless the app requests it, which is
        /// exactly the "60 fps on a 120 Hz phone" report. SetResolution with a
        /// RefreshRate is the supported request; on desktop it is never
        /// called, and on a phone already at the right mode it is a no-op.</summary>
        private static int _appliedFps = -1;

        public static void ApplyFrameRate(bool force = false)
        {
            int fps = TargetFps();
            Application.targetFrameRate = fps;
            if (!Application.isMobilePlatform) return;
            // Only touch the display mode when the request actually changes:
            // a locker swatch click also runs Apply(), and re-requesting the
            // mode on every tap makes the panel flicker.
            if (!force && fps == _appliedFps) return;
            _appliedFps = fps;
            try
            {
                Screen.SetResolution(Screen.width, Screen.height,
                    FullScreenMode.FullScreenWindow,
                    new RefreshRate { numerator = (uint)fps, denominator = 1 });
            }
            catch
            {
                // Some vendors throw from the Java bridge; the frame cap above
                // is still in effect, so the game simply stays where it is.
                _appliedFps = -1;
            }
        }

        /// <summary>Push every setting into the live systems — safe to call
        /// after any change; nothing here allocates.</summary>
        public static void Apply()
        {
            InputManager.TouchSensitivity = SensTouch;
            InputManager.MouseSensitivity = SensMouse;
            InputManager.GyroMode = GyroMode;
            InputManager.GyroSens = GyroSens;
            InputManager.GyroInvert = GyroInvert ? 1 : 0;
            Sfx.Volume = Volume;
            QualitySettings.shadows = Shadows ? ShadowQuality.All : ShadowQuality.Disable;
            QualitySettings.antiAliasing = Msaa;
            // Phones default to vSync off in GameManager, so this is the real
            // cap; on desktop the same value keeps the sim/visual pair honest.
            ApplyFrameRate();
        }
    }
}
