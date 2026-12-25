using UnityEngine;

namespace AugmentedFPS.Combat
{
    [CreateAssetMenu(fileName = "WeaponData", menuName = "AugmentedFPS/Weapon Data")]
    public class WeaponData : ScriptableObject
    {
        [Header("Identity")]
        public string weaponName = "M4A1";
        public WeaponCategory category = WeaponCategory.AR;
        public string shortTag = "AR";
        [TextArea(1, 2)] public string description = "Balanced assault rifle.";

        [Header("Ballistics & Damage")]
        public FireMode fireMode = FireMode.FullAuto;
        public float damage = 28f;
        public float headshotMultiplier = 1.65f;
        public float fireRateRpm = 680f;
        public int magazineSize = 30;
        public float reloadTime = 1.75f;
        public int pelletsPerShot = 1;
        public float range = 90f;

        [Header("Handling & ADS")]
        public float hipSpreadDeg = 2.6f;
        public float adsSpreadDeg = 0.25f;
        public float adsFov = 54f;
        public float adsSpeed = 12f;
        public float moveSpeedMultiplier = 1.0f;
        public bool useSniperScopeOverlay = false;

        [Header("Recoil")]
        public float recoilPitch = 1.3f;
        public float recoilYaw = 0.45f;
        public float recoilKickback = 0.06f;

        [Header("Custom 3D Weapon & Optic Prefabs (Optional - overrides primitive viewmodel)")]
        public GameObject customGunPrefab;
        public Material customGunMaterial;
        public Vector3 customGunEulerOffset = Vector3.zero;
        public float customGunTargetLength = 0.85f;
        public string[] hideSubmeshNames;
        public float muzzleHeightRatio = 0.68f;

        [Header("Custom 3D Optic Attachment (e.g. EOTech EXPS3)")]
        public GameObject customOpticPrefab;
        public float customOpticTargetLength = 0.095f;
        public Vector3 customOpticEulerOffset = Vector3.zero;
        public Vector3 customOpticRailOffset = new Vector3(0f, 0.0f, -0.04f);
        public float customEyeReliefZ = 0.23f;

        [Header("Procedural ViewModel Proportions (Fallback when no custom prefab)")]
        public Vector3 bodyScale = new Vector3(0.08f, 0.11f, 0.46f);
        public Vector3 barrelScale = new Vector3(0.032f, 0.032f, 0.34f);
        public Vector3 magScale = new Vector3(0.045f, 0.16f, 0.085f);
        public bool hasTopScope = false;
        public bool hasDrumMag = false;
        public Vector3 hipOffset = new Vector3(0.24f, -0.21f, 0.46f);
        public Vector3 adsOffset = new Vector3(0f, -0.145f, 0.34f);

        public float SecondsBetweenShots => 60f / Mathf.Max(30f, fireRateRpm);
    }
}
