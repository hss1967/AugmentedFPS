using UnityEngine;

namespace AugmentedFPS.Combat
{
    public enum AugmentType
    {
        RicochetRounds,
        PiercingCore,
        Multishot,
        ExplosivePayload,
        SlideOvercharge,
        QuickdrawRapid,
        VampiricRounds,
        LightweightFrame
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
    /// </summary>
    public struct CombatModifiers
    {
        public int extraBounces;
        public float bounceDamageBonusPerHit;
        public int extraPierces;
        public int extraProjectiles;
        public float explosiveRadius;
        public float explosiveDamageRatio;
        public bool slideOvercharge;
        public float slideOverchargeBonusRof;
        public float fireRateMultiplier;
        public float adsSpeedMultiplier;
        public float reloadTimeMultiplier;
        public float lifestealRatio;
        public float moveSpeedMultiplier;

        public static CombatModifiers Identity => new CombatModifiers
        {
            extraBounces = 0,
            bounceDamageBonusPerHit = 0f,
            extraPierces = 0,
            extraProjectiles = 0,
            explosiveRadius = 0f,
            explosiveDamageRatio = 0f,
            slideOvercharge = false,
            slideOverchargeBonusRof = 0f,
            fireRateMultiplier = 1f,
            adsSpeedMultiplier = 1f,
            reloadTimeMultiplier = 1f,
            lifestealRatio = 0f,
            moveSpeedMultiplier = 1f
        };
    }
}
