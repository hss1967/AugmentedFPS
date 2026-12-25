using System;
using UnityEngine;

namespace AugmentedFPS.Core
{
    public enum BotDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2
    }

    /// <summary>
    /// Persistent PlayerPrefs-backed game options (Mouse Sensitivity, ADS Sensitivity, FOV,
    /// Hold/Toggle ADS, Invert Y, Crosshair Color, FPS Counter, Bot Difficulty, Audio).
    /// </summary>
    public static class GameSettings
    {
        private const string KeyMouseSens = "AFPS_MouseSens";
        private const string KeyAdsSensMult = "AFPS_AdsSensMult";
        private const string KeyFov = "AFPS_FOV";
        private const string KeyToggleAds = "AFPS_ToggleAds";
        private const string KeyInvertY = "AFPS_InvertY";
        private const string KeyCrosshairColor = "AFPS_CrosshairColor";
        private const string KeyShowFps = "AFPS_ShowFps";
        private const string KeyBotDifficulty = "AFPS_BotDifficulty";
        private const string KeySfxVol = "AFPS_SfxVol";
        private const string KeyAmbVol = "AFPS_AmbVol";

        public static readonly string[] CrosshairColorNames = { "WHITE", "CYAN", "GREEN", "AMBER", "CRIMSON" };

        private static bool loaded;

        private static float mouseSensitivity = 2.1f;
        private static float adsSensitivityMultiplier = 0.70f;
        private static float fieldOfView = 82f;
        private static bool toggleAds = false;
        private static bool invertY = false;
        private static int crosshairColorIndex = 0;
        private static bool showFps = true;
        private static BotDifficulty botDifficulty = BotDifficulty.Normal;
        private static float sfxVolume = 0.80f;
        private static float ambientVolume = 0.35f;

        public static event Action OnChanged;

        public static float MouseSensitivity
        {
            get { EnsureLoaded(); return mouseSensitivity; }
            set
            {
                EnsureLoaded();
                float v = Mathf.Clamp(value, 0.2f, 6.0f);
                if (Mathf.Approximately(mouseSensitivity, v)) return;
                mouseSensitivity = v;
                PlayerPrefs.SetFloat(KeyMouseSens, v);
                Notify();
            }
        }

        public static float AdsSensitivityMultiplier
        {
            get { EnsureLoaded(); return adsSensitivityMultiplier; }
            set
            {
                EnsureLoaded();
                float v = Mathf.Clamp(value, 0.2f, 1.5f);
                if (Mathf.Approximately(adsSensitivityMultiplier, v)) return;
                adsSensitivityMultiplier = v;
                PlayerPrefs.SetFloat(KeyAdsSensMult, v);
                Notify();
            }
        }

        public static float FieldOfView
        {
            get { EnsureLoaded(); return fieldOfView; }
            set
            {
                EnsureLoaded();
                float v = Mathf.Clamp(value, 65f, 115f);
                if (Mathf.Approximately(fieldOfView, v)) return;
                fieldOfView = v;
                PlayerPrefs.SetFloat(KeyFov, v);
                Notify();
            }
        }

        public static bool ToggleAds
        {
            get { EnsureLoaded(); return toggleAds; }
            set
            {
                EnsureLoaded();
                if (toggleAds == value) return;
                toggleAds = value;
                PlayerPrefs.SetInt(KeyToggleAds, value ? 1 : 0);
                Notify();
            }
        }

        public static bool InvertY
        {
            get { EnsureLoaded(); return invertY; }
            set
            {
                EnsureLoaded();
                if (invertY == value) return;
                invertY = value;
                PlayerPrefs.SetInt(KeyInvertY, value ? 1 : 0);
                Notify();
            }
        }

        public static int CrosshairColorIndex
        {
            get { EnsureLoaded(); return crosshairColorIndex; }
            set
            {
                EnsureLoaded();
                int v = ((value % CrosshairColorNames.Length) + CrosshairColorNames.Length) % CrosshairColorNames.Length;
                if (crosshairColorIndex == v) return;
                crosshairColorIndex = v;
                PlayerPrefs.SetInt(KeyCrosshairColor, v);
                Notify();
            }
        }

        public static bool ShowFps
        {
            get { EnsureLoaded(); return showFps; }
            set
            {
                EnsureLoaded();
                if (showFps == value) return;
                showFps = value;
                PlayerPrefs.SetInt(KeyShowFps, value ? 1 : 0);
                Notify();
            }
        }

        public static BotDifficulty BotDifficulty
        {
            get { EnsureLoaded(); return botDifficulty; }
            set
            {
                EnsureLoaded();
                if (botDifficulty == value) return;
                botDifficulty = value;
                PlayerPrefs.SetInt(KeyBotDifficulty, (int)value);
                Notify();
            }
        }

        public static float SfxVolume
        {
            get { EnsureLoaded(); return sfxVolume; }
            set
            {
                EnsureLoaded();
                float v = Mathf.Clamp01(value);
                if (Mathf.Approximately(sfxVolume, v)) return;
                sfxVolume = v;
                PlayerPrefs.SetFloat(KeySfxVol, v);
                Notify();
            }
        }

        public static float AmbientVolume
        {
            get { EnsureLoaded(); return ambientVolume; }
            set
            {
                EnsureLoaded();
                float v = Mathf.Clamp01(value);
                if (Mathf.Approximately(ambientVolume, v)) return;
                ambientVolume = v;
                PlayerPrefs.SetFloat(KeyAmbVol, v);
                Notify();
            }
        }

        public static Color GetCrosshairColor()
        {
            EnsureLoaded();
            switch (crosshairColorIndex)
            {
                case 1: return GamePalette.PlayerTeam;
                case 2: return GamePalette.HealthGood;
                case 3: return GamePalette.Accent;
                case 4: return GamePalette.EnemyTeam;
                default: return GamePalette.TextLight;
            }
        }

        public static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            mouseSensitivity = PlayerPrefs.GetFloat(KeyMouseSens, 2.1f);
            adsSensitivityMultiplier = PlayerPrefs.GetFloat(KeyAdsSensMult, 0.70f);
            fieldOfView = PlayerPrefs.GetFloat(KeyFov, 82f);
            toggleAds = PlayerPrefs.GetInt(KeyToggleAds, 0) == 1;
            invertY = PlayerPrefs.GetInt(KeyInvertY, 0) == 1;
            crosshairColorIndex = Mathf.Clamp(PlayerPrefs.GetInt(KeyCrosshairColor, 0), 0, CrosshairColorNames.Length - 1);
            showFps = PlayerPrefs.GetInt(KeyShowFps, 1) == 1;
            botDifficulty = (BotDifficulty)Mathf.Clamp(PlayerPrefs.GetInt(KeyBotDifficulty, 1), 0, 2);
            sfxVolume = PlayerPrefs.GetFloat(KeySfxVol, 0.80f);
            ambientVolume = PlayerPrefs.GetFloat(KeyAmbVol, 0.35f);
        }

        public static void ResetToDefaults()
        {
            loaded = true;
            mouseSensitivity = 2.1f;
            adsSensitivityMultiplier = 0.70f;
            fieldOfView = 82f;
            toggleAds = false;
            invertY = false;
            crosshairColorIndex = 0;
            showFps = true;
            botDifficulty = BotDifficulty.Normal;
            sfxVolume = 0.80f;
            ambientVolume = 0.35f;

            PlayerPrefs.SetFloat(KeyMouseSens, mouseSensitivity);
            PlayerPrefs.SetFloat(KeyAdsSensMult, adsSensitivityMultiplier);
            PlayerPrefs.SetFloat(KeyFov, fieldOfView);
            PlayerPrefs.SetInt(KeyToggleAds, 0);
            PlayerPrefs.SetInt(KeyInvertY, 0);
            PlayerPrefs.SetInt(KeyCrosshairColor, 0);
            PlayerPrefs.SetInt(KeyShowFps, 1);
            PlayerPrefs.SetInt(KeyBotDifficulty, (int)botDifficulty);
            PlayerPrefs.SetFloat(KeySfxVol, sfxVolume);
            PlayerPrefs.SetFloat(KeyAmbVol, ambientVolume);
            Notify();
        }

        public static void Save()
        {
            PlayerPrefs.Save();
        }

        private static void Notify()
        {
            OnChanged?.Invoke();
        }
    }
}
