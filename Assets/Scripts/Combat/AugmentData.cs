using UnityEngine;

namespace AugmentedFPS.Combat
{
    public enum AugmentType
    {
        RicochetRounds,
        PiercingCore,
        Multishot,
        ExplosivePayload, // Legacy slot (unused / removed)
        SlideOvercharge,
        QuickdrawRapid,
        VampiricRounds,
        LightweightFrame,
        Headhunter,       // NEW: +25% headshot multiplier, -35% ADS spread, -15% recoil
        JuggernautPlate,  // NEW: +40 Max HP per stack, -5% move speed
        ExtendedMag,      // NEW: +40% magazine size, -12% recoil, -20% hip spread
        HeavyCaliber,     // NEW: +16% damage, +25% range, -8% fire rate, +10% recoil
        LongshotOptics    // NEW: Up to +28% distance damage (18m..55m+), -20% recoil, -25% ADS spread
    }

    [CreateAssetMenu(fileName = "AugmentData", menuName = "AugmentedFPS/Augment Data")]
    public class AugmentData : ScriptableObject
    {
        public AugmentType augmentType;
        public string displayName;
        public string badgeCode;
        [TextArea(2, 3)] public string description;
        public Color accentColor = Color.yellow;
    }

    /// <summary>
    /// Aggregated runtime modifiers computed from all stacked Augments on a combatant.
    /// Shared identically by Offline Player, Offline Bot, and Online FishNet Server/Clients.
    /// </summary>
    public struct CombatModifiers
    {
        public int extraBounces;
        public float bounceDamageBonusPerHit;
        public int extraPierces;
        public float pierceMaxThickness;
        public int extraProjectiles;
        public int extraShotgunPellets;
        public float multishotDamageScale;
        public float explosiveRadius;
        public float explosiveDamageRatio;
        public bool slideOvercharge;
        public float slideOverchargeBonusRof;
        public float fireRateMultiplier;
        public float adsSpeedMultiplier;
        public float reloadTimeMultiplier;
        public float lifestealRatio;
        public float moveSpeedMultiplier;
        public float jumpHeightMultiplier;
        public float damageMultiplier;
        public float headshotBonusMultiplier;
        public float adsSpreadMultiplier;
        public float hipSpreadMultiplier;
        public float recoilMultiplier;
        public float magazineSizeMultiplier;
        public float rangeMultiplier;
        public float longshotMaxBonus;
        public float bonusMaxHealth;

        public static CombatModifiers Identity => new CombatModifiers
        {
            extraBounces = 0,
            bounceDamageBonusPerHit = 0f,
            extraPierces = 0,
            pierceMaxThickness = 2.0f,
            extraProjectiles = 0,
            extraShotgunPellets = 0,
            multishotDamageScale = 1f,
            explosiveRadius = 0f,
            explosiveDamageRatio = 0f,
            slideOvercharge = false,
            slideOverchargeBonusRof = 0f,
            fireRateMultiplier = 1f,
            adsSpeedMultiplier = 1f,
            reloadTimeMultiplier = 1f,
            lifestealRatio = 0f,
            moveSpeedMultiplier = 1f,
            jumpHeightMultiplier = 1f,
            damageMultiplier = 1f,
            headshotBonusMultiplier = 1f,
            adsSpreadMultiplier = 1f,
            hipSpreadMultiplier = 1f,
            recoilMultiplier = 1f,
            magazineSizeMultiplier = 1f,
            rangeMultiplier = 1f,
            longshotMaxBonus = 0f,
            bonusMaxHealth = 0f
        };
    }
}
