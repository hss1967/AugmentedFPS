using System;
using System.Collections.Generic;
using UnityEngine;
using AugmentedFPS.Core;

namespace AugmentedFPS.Combat
{
    public struct ShotReport
    {
        public bool hitTarget;
        public bool headshot;
        public bool killedTarget;
        public int maxBouncesUsed;
        public float totalDamageDealt;
    }

    /// <summary>
    /// Shared ballistic solver for both Player and Bot.
    /// Supports hitscan/segmented rays with wall Ricochet (Vector3.Reflect), Cover Piercing,
    /// Multishot pellets, Explosive Payload splash, and Vampiric healing.
    /// </summary>
    public static class BallisticsEngine
    {
        public static ShotReport FireWeapon(
            HealthComponent shooter,
            WeaponData weapon,
            CombatModifiers mods,
            Vector3 rayOrigin,
            Vector3 visualMuzzlePos,
            Vector3 forward,
            float spreadDeg,
            bool isLocalPlayer)
        {
            ShotReport report = default;
            if (weapon == null) return report;

            bool isShotgun = weapon.pelletsPerShot > 1;
            int totalPellets = Mathf.Max(1, weapon.pelletsPerShot + (isShotgun ? mods.extraShotgunPellets : mods.extraProjectiles));
            float pelletDamageScale = (!isShotgun && mods.extraProjectiles > 0) ? mods.multishotDamageScale : 1f;

            float effectiveSpread = spreadDeg;
            if (mods.extraProjectiles > 0 && !isShotgun)
            {
                // Distinct tactical burst fan spread when Multishot adds extra bullets to precision guns
                effectiveSpread = Mathf.Max(effectiveSpread, 1.65f);
            }

            List<Vector3> tracerPoints = new List<Vector3>(8);

            for (int p = 0; p < totalPellets; p++)
            {
                Vector3 dir = ApplySpread(forward, p == 0 && totalPellets > 1 && !isShotgun ? spreadDeg : effectiveSpread);
                TraceSingleProjectile(
                    shooter,
                    weapon,
                    mods,
                    pelletDamageScale,
                    rayOrigin,
                    visualMuzzlePos,
                    dir,
                    isLocalPlayer,
                    tracerPoints,
                    ref report);
            }

            if (report.totalDamageDealt > 0f && mods.lifestealRatio > 0f && shooter != null)
            {
                shooter.Heal(report.totalDamageDealt * mods.lifestealRatio);
            }

            return report;
        }

        private static void TraceSingleProjectile(
            HealthComponent shooter,
            WeaponData weapon,
            CombatModifiers mods,
            float pelletDamageScale,
            Vector3 rayOrigin,
            Vector3 visualMuzzlePos,
            Vector3 direction,
            bool isLocalPlayer,
            List<Vector3> tracerPoints,
            ref ShotReport report)
        {
            tracerPoints.Clear();
            tracerPoints.Add(visualMuzzlePos);

            Vector3 currentOrigin = rayOrigin;
            Vector3 currentDir = direction.normalized;
            float maxRange = weapon.range * Mathf.Max(0.5f, mods.rangeMultiplier);
            float remainingDist = maxRange;
            float traveledDist = 0f;
            int bouncesRemaining = mods.extraBounces;
            int piercesRemaining = mods.extraPierces;
            int bouncesDone = 0;
            bool bouncedAny = false;
            Vector3 lastImpactPos = currentOrigin + currentDir * remainingDist;
            bool hadImpact = false;

            const int maxSteps = 12;
            for (int step = 0; step < maxSteps && remainingDist > 0.1f; step++)
            {
                RaycastHit[] hits = Physics.RaycastAll(currentOrigin, currentDir, remainingDist, ~0, QueryTriggerInteraction.Collide);
                if (hits.Length == 0)
                {
                    tracerPoints.Add(currentOrigin + currentDir * remainingDist);
                    break;
                }

                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

                bool foundValidHit = false;
                RaycastHit chosenHit = default;

                for (int i = 0; i < hits.Length; i++)
                {
                    Collider col = hits[i].collider;
                    if (col == null) continue;

                    // Ignore CharacterController movement capsules so bullets always reach exact Head/Body Hitboxes!
                    if (col is CharacterController)
                        continue;

                    // Ignore shooter's own colliders
                    if (shooter != null && col.transform.IsChildOf(shooter.transform))
                        continue;

                    // Ignore other triggers unless they are Hitbox triggers
                    if (col.isTrigger && col.GetComponent<Hitbox>() == null)
                        continue;

                    chosenHit = hits[i];
                    foundValidHit = true;
                    break;
                }

                if (!foundValidHit)
                {
                    tracerPoints.Add(currentOrigin + currentDir * remainingDist);
                    break;
                }

                tracerPoints.Add(chosenHit.point);
                lastImpactPos = chosenHit.point;
                hadImpact = true;
                remainingDist -= chosenHit.distance;
                traveledDist += chosenHit.distance;

                Hitbox hitbox = chosenHit.collider.GetComponent<Hitbox>();
                if (hitbox != null && hitbox.owner != null && hitbox.owner != shooter)
                {
                    float dmg = weapon.damage * pelletDamageScale * Mathf.Max(0.5f, mods.damageMultiplier);
                    dmg *= (1f + bouncesDone * mods.bounceDamageBonusPerHit);

                    // Longshot Optics distance ramp (0% below 18m -> full bonus at 55m+)
                    if (mods.longshotMaxBonus > 0f && traveledDist > 18f)
                    {
                        float longT = Mathf.Clamp01((traveledDist - 18f) / 37f);
                        dmg *= (1f + mods.longshotMaxBonus * longT);
                    }

                    if (hitbox.isHeadshot)
                        dmg *= weapon.headshotMultiplier * Mathf.Max(1f, mods.headshotBonusMultiplier);

                    bool killed = hitbox.owner.TakeDamage(dmg, currentDir, hitbox.isHeadshot);
                    report.hitTarget = true;
                    report.headshot |= hitbox.isHeadshot;
                    report.killedTarget |= killed;
                    report.totalDamageDealt += dmg;
                    report.maxBouncesUsed = Mathf.Max(report.maxBouncesUsed, bouncesDone);

                    Color hitSparkColor = hitbox.isHeadshot ? GamePalette.AccentBright : GamePalette.EnemyTeam;
                    TracerVfx.SpawnSparkBurst(chosenHit.point, chosenHit.normal, hitSparkColor, hitbox.isHeadshot ? 9 : 5, 0.065f);
                    if (CombatVfxLibrary.Instance != null)
                        CombatVfxLibrary.Instance.SpawnSurfaceImpact(chosenHit.point, chosenHit.normal, ImpactSurfaceType.SoftBody, false);

                    if (mods.explosiveRadius > 0f)
                        ApplyExplosion(shooter, chosenHit.point, weapon.damage * mods.explosiveDamageRatio, mods.explosiveRadius, ref report);

                    break;
                }

                // Environment surface hit (Wall / Cover / Floor)
                ImpactSurfaceType surface = CombatVfxLibrary.ClassifySurface(chosenHit.collider);
                if (piercesRemaining > 0)
                {
                    float maxThick = Mathf.Max(2.0f, mods.pierceMaxThickness);
                    // Try to find the exit point on the far side of this cover
                    Ray backRay = new Ray(chosenHit.point + currentDir * (maxThick + 0.2f), -currentDir);
                    if (chosenHit.collider.Raycast(backRay, out RaycastHit exitHit, maxThick + 0.2f))
                    {
                        float thickness = Vector3.Distance(chosenHit.point, exitHit.point);
                        if (thickness < maxThick)
                        {
                            piercesRemaining--;
                            TracerVfx.SpawnSparkBurst(chosenHit.point, chosenHit.normal, GamePalette.PlayerTeam, 4, 0.05f);
                            TracerVfx.SpawnSparkBurst(exitHit.point, exitHit.normal, GamePalette.PlayerTeam, 4, 0.05f);
                            if (CombatVfxLibrary.Instance != null)
                            {
                                CombatVfxLibrary.Instance.SpawnSurfaceImpact(chosenHit.point, chosenHit.normal, surface, false);
                                CombatVfxLibrary.Instance.SpawnSurfaceImpact(exitHit.point, exitHit.normal, surface, false);
                            }
                            currentOrigin = exitHit.point + currentDir * 0.04f;
                            remainingDist -= (thickness + 0.04f);
                            traveledDist += (thickness + 0.04f);
                            continue;
                        }
                    }
                }

                if (bouncesRemaining > 0)
                {
                    bouncesRemaining--;
                    bouncesDone++;
                    bouncedAny = true;
                    currentDir = Vector3.Reflect(currentDir, chosenHit.normal).normalized;
                    currentOrigin = chosenHit.point + chosenHit.normal * 0.04f;

                    TracerVfx.SpawnSparkBurst(chosenHit.point, chosenHit.normal, GamePalette.AccentBright, 7, 0.075f);
                    if (CombatVfxLibrary.Instance != null)
                        CombatVfxLibrary.Instance.SpawnSurfaceImpact(chosenHit.point, chosenHit.normal, ImpactSurfaceType.Metal, true);
                    if (GameAudio.Instance != null)
                        GameAudio.Instance.PlayRicochet(chosenHit.point);
                    continue;
                }

                // Final environment stop
                TracerVfx.SpawnSparkBurst(chosenHit.point, chosenHit.normal, GamePalette.CoverTrim, 4, 0.05f);
                if (CombatVfxLibrary.Instance != null)
                    CombatVfxLibrary.Instance.SpawnSurfaceImpact(chosenHit.point, chosenHit.normal, surface, false);
                if (mods.explosiveRadius > 0f)
                    ApplyExplosion(shooter, chosenHit.point, weapon.damage * mods.explosiveDamageRatio, mods.explosiveRadius, ref report);
                break;
            }

            if (hadImpact && mods.explosiveRadius > 0f && bouncesRemaining == mods.extraBounces && !report.hitTarget)
            {
                // Already handled at stop
            }

            Color tracerColor = bouncedAny
                ? GamePalette.AccentBright
                : (isLocalPlayer ? GamePalette.Accent : GamePalette.EnemyTeam);
            float width = bouncedAny ? 0.048f : (weapon.category == WeaponCategory.SR ? 0.052f : 0.028f);
            float duration = bouncedAny ? 0.26f : (weapon.category == WeaponCategory.SR ? 0.28f : 0.13f);
            TracerVfx.SpawnTracer(tracerPoints, tracerColor, width, duration);
        }

        private static void ApplyExplosion(
            HealthComponent shooter,
            Vector3 center,
            float maxSplashDmg,
            float radius,
            ref ShotReport report)
        {
            if (CombatVfxLibrary.Instance != null && CombatVfxLibrary.Instance.explosionPrefab != null)
                CombatVfxLibrary.Instance.SpawnExplosion(center, radius);
            else
                TracerVfx.SpawnExplosionRing(center, radius);
            if (GameAudio.Instance != null)
                GameAudio.Instance.PlayExplosion(center);

            Collider[] cols = Physics.OverlapSphere(center, radius, ~0, QueryTriggerInteraction.Collide);
            HashSet<HealthComponent> damaged = new HashSet<HealthComponent>();

            for (int i = 0; i < cols.Length; i++)
            {
                Hitbox hb = cols[i].GetComponent<Hitbox>();
                if (hb == null || hb.owner == null || hb.owner == shooter) continue;
                if (!damaged.Add(hb.owner)) continue;

                float dist = Vector3.Distance(center, hb.owner.transform.position + Vector3.up);
                float falloff = Mathf.Clamp01(1f - (dist / radius) * 0.7f);
                float dmg = maxSplashDmg * falloff;
                bool killed = hb.owner.TakeDamage(dmg, (hb.owner.transform.position - center).normalized, false);
                report.hitTarget = true;
                report.killedTarget |= killed;
                report.totalDamageDealt += dmg;
            }
        }

        private static Vector3 ApplySpread(Vector3 forward, float spreadDeg)
        {
            if (spreadDeg <= 0.001f) return forward.normalized;
            float yaw = UnityEngine.Random.Range(-spreadDeg, spreadDeg);
            float pitch = UnityEngine.Random.Range(-spreadDeg, spreadDeg);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            return (Quaternion.LookRotation(forward) * rot * Vector3.forward).normalized;
        }
    }
}
