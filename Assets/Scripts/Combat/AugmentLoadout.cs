using System.Collections.Generic;
using UnityEngine;

namespace AugmentedFPS.Combat
{
    public class AugmentLoadout : MonoBehaviour
    {
        private readonly List<AugmentData> acquired = new List<AugmentData>();
        public IReadOnlyList<AugmentData> Acquired => acquired;

        public CombatModifiers Modifiers { get; private set; } = CombatModifiers.Identity;

        public void ClearAll()
        {
            acquired.Clear();
            Recalculate();
        }

        public void AddAugment(AugmentData augment)
        {
            if (augment == null) return;
            acquired.Add(augment);
            Recalculate();
        }

        public int GetStackCount(AugmentType type)
        {
            int count = 0;
            for (int i = 0; i < acquired.Count; i++)
            {
                if (acquired[i].augmentType == type) count++;
            }
            return count;
        }

        private void Recalculate()
        {
            CombatModifiers m = CombatModifiers.Identity;
            int multishotStacks = 0;

            for (int i = 0; i < acquired.Count; i++)
            {
                switch (acquired[i].augmentType)
                {
                    case AugmentType.RicochetRounds:
                        m.extraBounces += 2;
                        m.bounceDamageBonusPerHit += 0.25f;
                        break;

                    case AugmentType.PiercingCore:
                        m.extraPierces += 1;
                        m.pierceMaxThickness = Mathf.Min(3.4f, m.pierceMaxThickness + 0.5f);
                        m.damageMultiplier += 0.10f;
                        break;

                    case AugmentType.Multishot:
                        multishotStacks++;
                        m.extraProjectiles += 1;
                        m.extraShotgunPellets += 2;
                        break;

                    case AugmentType.ExplosivePayload:
                        // Removed from pool; kept harmless for legacy assets
                        break;

                    case AugmentType.SlideOvercharge:
                        m.slideOvercharge = true;
                        m.slideOverchargeBonusRof += 0.22f;
                        break;

                    case AugmentType.QuickdrawRapid:
                        m.fireRateMultiplier += 0.14f;
                        m.adsSpeedMultiplier += 0.30f;
                        m.reloadTimeMultiplier *= 0.85f;
                        break;

                    case AugmentType.VampiricRounds:
                        m.lifestealRatio += 0.18f;
                        break;

                    case AugmentType.LightweightFrame:
                        m.moveSpeedMultiplier += 0.13f;
                        m.jumpHeightMultiplier += 0.15f;
                        break;

                    case AugmentType.Headhunter:
                        m.headshotBonusMultiplier += 0.25f;
                        m.adsSpreadMultiplier *= 0.65f;
                        m.recoilMultiplier *= 0.85f;
                        break;

                    case AugmentType.JuggernautPlate:
                        m.bonusMaxHealth += 40f;
                        m.moveSpeedMultiplier -= 0.05f;
                        break;

                    case AugmentType.ExtendedMag:
                        m.magazineSizeMultiplier += 0.40f;
                        m.recoilMultiplier *= 0.88f;
                        m.hipSpreadMultiplier *= 0.80f;
                        break;

                    case AugmentType.HeavyCaliber:
                        m.damageMultiplier += 0.16f;
                        m.rangeMultiplier += 0.25f;
                        m.fireRateMultiplier -= 0.08f;
                        m.recoilMultiplier *= 1.10f;
                        break;

                    case AugmentType.LongshotOptics:
                        m.longshotMaxBonus += 0.28f;
                        m.recoilMultiplier *= 0.80f;
                        m.adsSpreadMultiplier *= 0.75f;
                        break;
                }
            }

            // Rebalanced Multishot per-pellet damage scaling for single-bullet guns:
            // 1 stack (2 bullets): 0.65x each -> max 130% total dmg (instead of broken 200%!)
            // 2 stacks (3 bullets): 0.50x each -> max 150% total dmg
            if (multishotStacks > 0)
            {
                float targetMaxTotal = 1f + 0.30f * multishotStacks;
                m.multishotDamageScale = targetMaxTotal / (1f + multishotStacks);
            }

            // Healthy 1v1 balance caps so stacked late rounds stay skill-driven and readable
            m.lifestealRatio = Mathf.Min(0.50f, m.lifestealRatio);
            m.moveSpeedMultiplier = Mathf.Clamp(m.moveSpeedMultiplier, 0.78f, 1.36f);
            m.jumpHeightMultiplier = Mathf.Clamp(m.jumpHeightMultiplier, 0.85f, 1.45f);
            m.fireRateMultiplier = Mathf.Clamp(m.fireRateMultiplier, 0.65f, 1.75f);
            m.reloadTimeMultiplier = Mathf.Clamp(m.reloadTimeMultiplier, 0.45f, 1.30f);
            m.recoilMultiplier = Mathf.Clamp(m.recoilMultiplier, 0.35f, 1.60f);
            m.adsSpreadMultiplier = Mathf.Clamp(m.adsSpreadMultiplier, 0.20f, 1.50f);
            m.hipSpreadMultiplier = Mathf.Clamp(m.hipSpreadMultiplier, 0.30f, 1.50f);
            m.bonusMaxHealth = Mathf.Min(160f, m.bonusMaxHealth);
            m.longshotMaxBonus = Mathf.Min(0.70f, m.longshotMaxBonus);

            Modifiers = m;
        }
    }
}
