using System;
using UnityEngine;
using AugmentedFPS.Combat;

namespace AugmentedFPS.Core
{
    public enum OpticType
    {
        None = 0,
        EOTechHolo = 1,
        MicroRedDot = 2,
        AcogScope = 3,
        SniperScope = 4
    }

    /// <summary>
    /// Persistent per-weapon Gunsmith optic customization (saved via PlayerPrefs).
    /// Supports attaching/detaching optics on all 6 weapon classes (AR, SMG, SG, LMG, DMR, SR).
    /// </summary>
    public static class WeaponCustomization
    {
        private const string KeyPrefix = "AFPS_Optic_";

        public static event Action OnChanged;

        public static OpticType GetDefaultOptic(WeaponCategory category)
        {
            switch (category)
            {
                case WeaponCategory.AR: return OpticType.EOTechHolo;
                case WeaponCategory.SMG: return OpticType.EOTechHolo;
                case WeaponCategory.SG: return OpticType.EOTechHolo;
                case WeaponCategory.LMG: return OpticType.EOTechHolo;
                case WeaponCategory.DMR: return OpticType.AcogScope;
                case WeaponCategory.SR: return OpticType.SniperScope;
                default: return OpticType.EOTechHolo;
            }
        }

        public static OpticType GetOptic(WeaponCategory category)
        {
            string key = KeyPrefix + category;
            if (!PlayerPrefs.HasKey(key))
                return GetDefaultOptic(category);
            int raw = PlayerPrefs.GetInt(key, (int)GetDefaultOptic(category));
            return (OpticType)Mathf.Clamp(raw, 0, 4);
        }

        public static void SetOptic(WeaponCategory category, OpticType optic)
        {
            string key = KeyPrefix + category;
            if (GetOptic(category) == optic && PlayerPrefs.HasKey(key)) return;
            PlayerPrefs.SetInt(key, (int)optic);
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }

        public static void ResetAll()
        {
            foreach (WeaponCategory cat in Enum.GetValues(typeof(WeaponCategory)))
            {
                PlayerPrefs.SetInt(KeyPrefix + cat, (int)GetDefaultOptic(cat));
            }
            PlayerPrefs.Save();
            OnChanged?.Invoke();
        }

        public static string GetOpticDisplayName(OpticType optic)
        {
            switch (optic)
            {
                case OpticType.None: return "조준경 해제 (IRON / NONE)";
                case OpticType.EOTechHolo: return "EOTech EXPS3 (HOLO)";
                case OpticType.MicroRedDot: return "마이크로 레드도트 (RED DOT)";
                case OpticType.AcogScope: return "ACOG 2.5x 스코프 (ACOG)";
                case OpticType.SniperScope: return "고배율 저격 스코프 (6x SCOPE)";
                default: return optic.ToString();
            }
        }

        public static string GetOpticShortLabel(OpticType optic)
        {
            switch (optic)
            {
                case OpticType.None: return "NONE";
                case OpticType.EOTechHolo: return "HOLO";
                case OpticType.MicroRedDot: return "DOT";
                case OpticType.AcogScope: return "ACOG";
                case OpticType.SniperScope: return "6x";
                default: return "-";
            }
        }

        public static float GetEffectiveAdsFov(WeaponData weapon, OpticType optic)
        {
            if (weapon == null) return 55f;
            switch (optic)
            {
                case OpticType.None: return Mathf.Clamp(weapon.adsFov + 8f, 48f, 68f);
                case OpticType.EOTechHolo: return Mathf.Clamp(weapon.adsFov, 48f, 60f);
                case OpticType.MicroRedDot: return Mathf.Clamp(weapon.adsFov + 4f, 52f, 64f);
                case OpticType.AcogScope: return 36f;
                case OpticType.SniperScope: return 22f;
                default: return weapon.adsFov;
            }
        }

        public static float GetAdsSpeedMultiplier(OpticType optic)
        {
            switch (optic)
            {
                case OpticType.None: return 1.15f;        // Fastest snappy ADS without optic weight
                case OpticType.MicroRedDot: return 1.08f; // Light reflex sight
                case OpticType.EOTechHolo: return 1.00f;  // Balanced
                case OpticType.AcogScope: return 0.88f;   // Mid-range optic weight
                case OpticType.SniperScope: return 0.72f; // Heavy sniper scope
                default: return 1f;
            }
        }
    }
}
