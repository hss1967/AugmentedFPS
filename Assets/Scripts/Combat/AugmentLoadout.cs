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
                        break;
                    case AugmentType.Multishot:
                        m.extraProjectiles += 1;
                        break;
                    case AugmentType.ExplosivePayload:
                        m.explosiveRadius = m.explosiveRadius <= 0f ? 2.8f : m.explosiveRadius + 0.8f;
                        m.explosiveDamageRatio += 0.35f;
                        break;
                    case AugmentType.SlideOvercharge:
                        m.slideOvercharge = true;
                        m.slideOverchargeBonusRof += 0.30f;
                        break;
                    case AugmentType.QuickdrawRapid:
                        m.fireRateMultiplier += 0.20f;
                        m.adsSpeedMultiplier += 0.40f;
                        m.reloadTimeMultiplier *= 0.80f;
                        break;
                    case AugmentType.VampiricRounds:
                        m.lifestealRatio += 0.25f;
                        break;
                    case AugmentType.LightweightFrame:
                        m.moveSpeedMultiplier += 0.18f;
                        break;
                }
            }

            Modifiers = m;
        }
    }
}
