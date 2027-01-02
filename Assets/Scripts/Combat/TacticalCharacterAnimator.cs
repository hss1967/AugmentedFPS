using System;
using UnityEngine;
using AugmentedFPS.Core;

namespace AugmentedFPS.Combat
{
    /// <summary>
    /// Articulated procedural animation controller for the 3D Tactical Operator character.
    /// Drives full-body CoD-style combat locomotion (8-way walk/strafe, tactical sprint,
    /// crouch-walk, knee slide, jump/land, aim-pitch tracking, firing recoil, reload, death collapse)
    /// and dynamically equips the character's active 3D WeaponData prefab in hand.
    /// Shared identically by both Offline DuelBotAI and Online FishNet NetworkPlayerController!
    /// </summary>
    public class TacticalCharacterAnimator : MonoBehaviour
    {
        [Header("Skeleton Bones (Auto-bound by name if unassigned)")]
        public Transform hips;
        public Transform spineLower;
        public Transform chest;
        public Transform neck;
        public Transform head;
        public Transform shoulderL;
        public Transform elbowL;
        public Transform shoulderR;
        public Transform elbowR;
        public Transform hipL;
        public Transform kneeL;
        public Transform footL;
        public Transform hipR;
        public Transform kneeR;
        public Transform footR;
        public Transform weaponSocket;
        public Transform muzzlePoint;

        [Header("Runtime Animation Inputs")]
        public Vector3 worldVelocity;
        public bool isGrounded = true;
        public bool isSprinting;
        public bool isCrouching;
        public bool isSliding;
        public bool isReloading;
        public bool isDead;
        public float aimPitch; // degrees (-70 up .. +70 down)

        private float walkCycle;
        private float breathPhase;
        private float crouchBlend;
        private float slideBlend;
        private float sprintBlend;
        private float airBlend;
        private float reloadBlend;
        private float deathBlend;
        private float recoilKick;
        private float landDip;
        private float smoothFwd;
        private float smoothStrafe;
        private bool wasGrounded = true;
        private float hitFlashTimer;
        private float deathFallSign = 1f;

        private Vector3 hipsRestPos;
        private bool restCaptured;

        private GameObject equippedWeaponVisual;
        private Renderer[] characterRenderers;
        private Color[] originalColors;
        private MaterialPropertyBlock flashMpb;
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            AutoBindBones();
            CacheCharacterRenderers();
        }

        public void AutoBindBones()
        {
            if (hips == null) hips = FindDeepChild(transform, "Hips");
            if (spineLower == null) spineLower = FindDeepChild(transform, "SpineLower");
            if (chest == null) chest = FindDeepChild(transform, "Chest");
            if (neck == null) neck = FindDeepChild(transform, "Neck");
            if (head == null) head = FindDeepChild(transform, "Head");
            if (shoulderL == null) shoulderL = FindDeepChild(transform, "ShoulderL");
            if (elbowL == null) elbowL = FindDeepChild(transform, "ElbowL");
            if (shoulderR == null) shoulderR = FindDeepChild(transform, "ShoulderR");
            if (elbowR == null) elbowR = FindDeepChild(transform, "ElbowR");
            if (hipL == null) hipL = FindDeepChild(transform, "HipL");
            if (kneeL == null) kneeL = FindDeepChild(transform, "KneeL");
            if (footL == null) footL = FindDeepChild(transform, "FootL");
            if (hipR == null) hipR = FindDeepChild(transform, "HipR");
            if (kneeR == null) kneeR = FindDeepChild(transform, "KneeR");
            if (footR == null) footR = FindDeepChild(transform, "FootR");
            if (weaponSocket == null) weaponSocket = FindDeepChild(transform, "WeaponSocket");
            if (muzzlePoint == null) muzzlePoint = FindDeepChild(transform, "RemoteMuzzle");

            if (hips != null && !restCaptured)
            {
                hipsRestPos = hips.localPosition;
                restCaptured = true;
            }
        }

        private void CacheCharacterRenderers()
        {
            flashMpb = new MaterialPropertyBlock();
            Renderer[] all = GetComponentsInChildren<Renderer>(true);
            var list = new System.Collections.Generic.List<Renderer>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (weaponSocket != null && all[i].transform.IsChildOf(weaponSocket)) continue;
                list.Add(all[i]);
            }
            characterRenderers = list.ToArray();
            originalColors = new Color[characterRenderers.Length];
            for (int i = 0; i < characterRenderers.Length; i++)
            {
                if (characterRenderers[i].sharedMaterial != null && characterRenderers[i].sharedMaterial.HasProperty(ColorId))
                    originalColors[i] = characterRenderers[i].sharedMaterial.GetColor(ColorId);
                else
                    originalColors[i] = Color.white;
            }
        }

        /// <summary>
        /// Triggers a crisp upper-body/arm recoil jolt whenever the character fires a shot.
        /// </summary>
        public void TriggerFireKick(float strength = 1f)
        {
            recoilKick = Mathf.Clamp(recoilKick + 0.85f * strength, 0f, 1.45f);
        }

        /// <summary>
        /// Flashes character armor briefly on bullet impact without mutating shared PBR materials.
        /// </summary>
        public void TriggerHitFlash(float duration = 0.11f)
        {
            hitFlashTimer = Mathf.Max(hitFlashTimer, duration);
        }

        /// <summary>
        /// Resets death/slide/crouch pose cleanly at the start of a new round.
        /// </summary>
        public void ResetPose()
        {
            isDead = false;
            isSliding = false;
            isCrouching = false;
            isSprinting = false;
            isReloading = false;
            deathBlend = 0f;
            slideBlend = 0f;
            crouchBlend = 0f;
            sprintBlend = 0f;
            recoilKick = 0f;
            hitFlashTimer = 0f;
            deathFallSign = UnityEngine.Random.value > 0.5f ? 1f : -1f;
            ClearHitFlashImmediate();
        }

        /// <summary>
        /// Swaps the 3rd-person 3D weapon model held in the character's right hand & updates MuzzlePoint.
        /// </summary>
        public Transform SetEquippedWeapon(WeaponData weapon)
        {
            AutoBindBones();
            if (weaponSocket == null) return muzzlePoint;

            // Remove ALL previous 3rd-person weapon visuals cleanly (keep RemoteMuzzle only!)
            if (equippedWeaponVisual != null)
            {
                Destroy(equippedWeaponVisual);
                equippedWeaponVisual = null;
            }
            for (int i = weaponSocket.childCount - 1; i >= 0; i--)
            {
                Transform ch = weaponSocket.GetChild(i);
                if (ch.name.Equals("RemoteMuzzle", StringComparison.OrdinalIgnoreCase)) continue;
                if (ch.name.Equals("DefaultCarbineProp", StringComparison.OrdinalIgnoreCase)) continue;
                Destroy(ch.gameObject);
            }
            Transform fallbackProp = weaponSocket.Find("DefaultCarbineProp");
            if (fallbackProp != null) fallbackProp.gameObject.SetActive(weapon == null || weapon.customGunPrefab == null);

            if (weapon == null || weapon.customGunPrefab == null)
                return muzzlePoint;

            equippedWeaponVisual = new GameObject($"TP_{weapon.shortTag}");
            equippedWeaponVisual.transform.SetParent(weaponSocket, false);

            GameObject inst = Instantiate(weapon.customGunPrefab, equippedWeaponVisual.transform, false);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.Euler(weapon.customGunEulerOffset);
            inst.transform.localScale = Vector3.one;

            foreach (Collider col in inst.GetComponentsInChildren<Collider>(true))
                Destroy(col);

            // Compute bounds and scale cleanly to world 3rd-person firearm length
            Bounds raw = ComputeBoundsInSpace(equippedWeaponVisual.transform, inst);
            float rawLen = Mathf.Max(raw.size.x, Mathf.Max(raw.size.y, raw.size.z));
            float tpLen = weapon.customGunTargetLength > 0.1f ? weapon.customGunTargetLength * 0.96f : 0.85f;
            float sc = rawLen > 0.001f ? (tpLen / rawLen) : 1f;
            inst.transform.localScale = Vector3.one * sc;

            Bounds scaled = ComputeBoundsInSpace(equippedWeaponVisual.transform, inst);
            // Position grip/rear-center near the right hand socket, pointing straight +Z forward!
            inst.transform.localPosition = new Vector3(
                -scaled.center.x,
                -scaled.center.y + 0.015f,
                -scaled.min.z - tpLen * 0.28f);

            Bounds finalB = ComputeBoundsInSpace(weaponSocket, inst);

            // Apply dedicated M4A1 material if specified
            if (weapon.customGunMaterial != null)
            {
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] ms = r.sharedMaterials;
                    for (int i = 0; i < ms.Length; i++) ms[i] = weapon.customGunMaterial;
                    r.sharedMaterials = ms;
                }
            }

            if (muzzlePoint == null)
            {
                GameObject mp = new GameObject("RemoteMuzzle");
                mp.transform.SetParent(weaponSocket, false);
                muzzlePoint = mp.transform;
            }
            float mzY = Mathf.Lerp(finalB.min.y, finalB.max.y, Mathf.Clamp01(weapon.muzzleHeightRatio));
            muzzlePoint.localPosition = new Vector3(0f, mzY, finalB.max.z + 0.03f);
            return muzzlePoint;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f) return;
            if (hips == null) return;

            UpdateHitFlash(dt);

            // Smooth state blends
            crouchBlend = Mathf.Lerp(crouchBlend, (isCrouching && !isSliding && !isDead) ? 1f : 0f, dt * 11f);
            slideBlend  = Mathf.Lerp(slideBlend,  (isSliding && !isDead) ? 1f : 0f, dt * 14f);
            sprintBlend = Mathf.Lerp(sprintBlend, (isSprinting && !isCrouching && !isSliding && !isDead) ? 1f : 0f, dt * 10f);
            airBlend    = Mathf.Lerp(airBlend,    (!isGrounded && !isDead) ? 1f : 0f, dt * 12f);
            reloadBlend = Mathf.Lerp(reloadBlend, (isReloading && !isDead) ? 1f : 0f, dt * 9f);
            deathBlend  = Mathf.Lerp(deathBlend,  isDead ? 1f : 0f, dt * 6.5f);
            recoilKick  = Mathf.MoveTowards(recoilKick, 0f, dt * 6.2f);

            if (isGrounded && !wasGrounded && !isDead)
                landDip = 0.14f;
            wasGrounded = isGrounded;
            landDip = Mathf.MoveTowards(landDip, 0f, dt * 0.9f);

            // Project horizontal world velocity into character local space (forward / strafe)
            Vector3 horizVel = new Vector3(worldVelocity.x, 0f, worldVelocity.z);
            float rawFwd = Vector3.Dot(horizVel, transform.forward);
            float rawStrafe = Vector3.Dot(horizVel, transform.right);
            smoothFwd = Mathf.Lerp(smoothFwd, rawFwd, dt * 12f);
            smoothStrafe = Mathf.Lerp(smoothStrafe, rawStrafe, dt * 12f);

            float horizSpeed = new Vector2(smoothFwd, smoothStrafe).magnitude;
            float moveNorm = Mathf.Clamp01(horizSpeed / 6.2f);
            if (isDead || slideBlend > 0.55f) moveNorm = 0f;

            float cycleFreq = Mathf.Lerp(6.8f, 10.6f, sprintBlend) * Mathf.Lerp(1f, 0.82f, crouchBlend);
            if (moveNorm > 0.04f && isGrounded)
                walkCycle += dt * cycleFreq * Mathf.Clamp(horizSpeed / 4.2f, 0.45f, 1.55f);

            breathPhase += dt * 2.2f;
            float breath = Mathf.Sin(breathPhase);

            // ---- 1. HIPS / PELVIS POSITION & ORIENTATION ----
            float strideSin = Mathf.Sin(walkCycle);
            float strideCos = Mathf.Cos(walkCycle);
            float stepBob = Mathf.Abs(strideSin) * 0.055f * moveNorm * (1f - airBlend) * (1f - slideBlend);
            float crouchDrop = crouchBlend * 0.25f;
            float slideDrop = slideBlend * 0.46f;
            float deathDrop = deathBlend * 0.76f;

            Vector3 targetHipPos = hipsRestPos + new Vector3(
                strideCos * 0.022f * moveNorm * (1f - slideBlend),
                stepBob - crouchDrop - slideDrop - landDip - deathDrop,
                -slideBlend * 0.10f);
            hips.localPosition = targetHipPos;

            float hipPitch = crouchBlend * 14f - slideBlend * 28f + sprintBlend * 10f * moveNorm;
            float hipYaw   = -strideSin * 7.5f * moveNorm * (1f - slideBlend) - smoothStrafe * 1.4f;
            float hipRoll  = -Mathf.Clamp(smoothStrafe * 1.3f, -8f, 8f) + slideBlend * 10f;
            Quaternion aliveHipRot = Quaternion.Euler(hipPitch, hipYaw, hipRoll);
            Quaternion deadHipRot  = Quaternion.Euler(-84f, deathFallSign * 22f, deathFallSign * 16f);
            hips.localRotation = Quaternion.Slerp(aliveHipRot, deadHipRot, deathBlend);

            // ---- 2. SPINE & CHEST (Counter-stabilized + Aim Pitch + Recoil!) ----
            float clampedPitch = Mathf.Clamp(aimPitch, -55f, 55f);
            if (spineLower != null)
            {
                float spPitch = crouchBlend * 12f + sprintBlend * 9f * moveNorm - slideBlend * 10f + clampedPitch * 0.25f - recoilKick * 3.5f;
                float spYaw   = strideSin * 4.5f * moveNorm * (1f - slideBlend) + 12f * (1f - sprintBlend); // Slight combat blading stance!
                spineLower.localRotation = Quaternion.Euler(spPitch, spYaw, 0f);
            }
            if (chest != null)
            {
                float chPitch = clampedPitch * 0.45f + breath * 1.2f - recoilKick * 5.0f + crouchBlend * 6f + sprintBlend * 6f * moveNorm;
                float chYaw   = -12f * (1f - sprintBlend) + sprintBlend * 14f * moveNorm;
                chest.localRotation = Quaternion.Euler(chPitch, chYaw, -recoilKick * 2.2f);
            }
            if (head != null)
            {
                float hdPitch = clampedPitch * 0.30f - crouchBlend * 18f - sprintBlend * 10f * moveNorm + slideBlend * 18f - recoilKick * 3f;
                float hdYaw   = Mathf.Sin(breathPhase * 0.45f) * 3.5f * (1f - moveNorm);
                head.localRotation = Quaternion.Euler(hdPitch, hdYaw, 0f);
            }

            // ---- 3. LEGS (8-Way Walk/Strafe, Sprint, Crouch, Knee-Slide, Jump) ----
            float dirSign = smoothFwd >= -0.35f ? 1f : -1f;
            float strideAmp = Mathf.Lerp(32f, 52f, sprintBlend) * moveNorm * (1f - crouchBlend * 0.25f);
            float strafeAmp = Mathf.Clamp(smoothStrafe / 6f, -1f, 1f) * 18f;

            // Left Leg
            float lSwing = strideSin * strideAmp * dirSign;
            float lKneeLift = Mathf.Max(0f, strideCos * dirSign) * Mathf.Lerp(34f, 58f, sprintBlend) * moveNorm;
            float lHipPitch = -lSwing - crouchBlend * 48f - airBlend * 26f - slideBlend * 62f; // Lead leg extends forward on slide!
            float lHipRoll  = -Mathf.Max(0f, -strafeAmp) * Mathf.Abs(strideCos) - slideBlend * 8f;
            float lKneeBend = 8f + lKneeLift + crouchBlend * 78f + airBlend * 38f + slideBlend * 12f;
            float lFootPitch = -(lHipPitch + lKneeBend) * 0.65f;

            // Right Leg (180 deg out of phase)
            float rSwing = -strideSin * strideAmp * dirSign;
            float rKneeLift = Mathf.Max(0f, -strideCos * dirSign) * Mathf.Lerp(34f, 58f, sprintBlend) * moveNorm;
            float rHipPitch = -rSwing - crouchBlend * 42f - airBlend * 16f + slideBlend * 14f; // Trail leg tucks under on slide!
            float rHipRoll  = Mathf.Max(0f, strafeAmp) * Mathf.Abs(strideCos) + slideBlend * 14f;
            float rKneeBend = 10f + rKneeLift + crouchBlend * 72f + airBlend * 24f + slideBlend * 108f;
            float rFootPitch = -(rHipPitch + rKneeBend) * 0.65f;

            if (hipL != null)  hipL.localRotation  = Quaternion.Euler(lHipPitch * (1f - deathBlend), 0f, lHipRoll * (1f - deathBlend));
            if (kneeL != null) kneeL.localRotation = Quaternion.Euler(lKneeBend * (1f - deathBlend * 0.7f), 0f, 0f);
            if (footL != null) footL.localRotation = Quaternion.Euler(lFootPitch * (1f - deathBlend), 0f, 0f);

            if (hipR != null)  hipR.localRotation  = Quaternion.Euler(rHipPitch * (1f - deathBlend), 0f, rHipRoll * (1f - deathBlend));
            if (kneeR != null) kneeR.localRotation = Quaternion.Euler(rKneeBend * (1f - deathBlend * 0.7f), 0f, 0f);
            if (footR != null) footR.localRotation = Quaternion.Euler(rFootPitch * (1f - deathBlend), 0f, 0f);

            // ---- 4. ARMS & TWO-HANDED RIFLE COMBAT GRIP (Ready / Sprint / Recoil / Reload) ----
            float armBob = strideCos * 3.5f * moveNorm;

            // Right Arm (Trigger hand + Rifle grip)
            if (shoulderR != null)
            {
                float rShPitch = -50f + armBob - recoilKick * 12f + sprintBlend * 14f - reloadBlend * 12f;
                float rShYaw   = -16f - sprintBlend * 24f;
                float rShRoll  = 12f + sprintBlend * 10f + slideBlend * 14f;
                shoulderR.localRotation = Quaternion.Euler(
                    Mathf.Lerp(rShPitch, -18f, deathBlend),
                    Mathf.Lerp(rShYaw, 22f, deathBlend),
                    Mathf.Lerp(rShRoll, 45f, deathBlend));
            }
            if (elbowR != null)
            {
                float rElPitch = -56f - recoilKick * 8f - sprintBlend * 18f;
                elbowR.localRotation = Quaternion.Euler(Mathf.Lerp(rElPitch, -14f, deathBlend), 0f, 0f);
            }

            // Left Arm (Support hand reaching forward to rifle handguard, dips to magwell on reload!)
            if (shoulderL != null)
            {
                float reloadDipL = Mathf.Sin(Time.time * 5.5f) * 14f * reloadBlend;
                float lShPitch = -58f - armBob - recoilKick * 9f + sprintBlend * 18f + reloadBlend * 28f + reloadDipL;
                float lShYaw   = 36f + sprintBlend * 18f - reloadBlend * 18f;
                float lShRoll  = -16f - slideBlend * 10f;
                shoulderL.localRotation = Quaternion.Euler(
                    Mathf.Lerp(lShPitch, -12f, deathBlend),
                    Mathf.Lerp(lShYaw, -26f, deathBlend),
                    Mathf.Lerp(lShRoll, -42f, deathBlend));
            }
            if (elbowL != null)
            {
                float lElPitch = -48f - recoilKick * 6f - sprintBlend * 16f - reloadBlend * 22f;
                elbowL.localRotation = Quaternion.Euler(Mathf.Lerp(lElPitch, -16f, deathBlend), 0f, 0f);
            }

            // Weapon Socket (child of Chest) points dead-straight +Z forward, tilts into tactical sprint/reload/recoil!
            if (weaponSocket != null)
            {
                weaponSocket.localPosition = new Vector3(
                    0.115f - sprintBlend * 0.04f,
                    0.075f - recoilKick * 0.015f - sprintBlend * 0.02f,
                    0.255f - recoilKick * 0.038f);
                weaponSocket.localRotation = Quaternion.Euler(
                    -recoilKick * 8f - sprintBlend * 14f + reloadBlend * 12f,
                    -sprintBlend * 28f - reloadBlend * 12f,
                    sprintBlend * 14f + slideBlend * 18f - reloadBlend * 16f);
            }
        }

        private void UpdateHitFlash(float dt)
        {
            if (hitFlashTimer <= 0f || characterRenderers == null) return;
            hitFlashTimer -= dt;
            bool active = hitFlashTimer > 0f;
            for (int i = 0; i < characterRenderers.Length; i++)
            {
                Renderer r = characterRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(flashMpb);
                if (active)
                {
                    flashMpb.SetColor(ColorId, Color.Lerp(originalColors[i], GamePalette.AccentBright, 0.72f));
                    flashMpb.SetColor(EmissionId, GamePalette.AccentBright * 0.45f);
                }
                else
                {
                    flashMpb.Clear();
                }
                r.SetPropertyBlock(flashMpb);
            }
        }

        private void ClearHitFlashImmediate()
        {
            if (characterRenderers == null) return;
            for (int i = 0; i < characterRenderers.Length; i++)
            {
                if (characterRenderers[i] == null) continue;
                characterRenderers[i].SetPropertyBlock(null);
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
                if (t.name.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                    return t;
            return null;
        }

        private static Bounds ComputeBoundsInSpace(Transform spaceRoot, GameObject go)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            bool has = false;
            Bounds res = new Bounds(Vector3.zero, Vector3.zero);
            Matrix4x4 inv = spaceRoot.worldToLocalMatrix;
            for (int i = 0; i < rends.Length; i++)
            {
                MeshFilter mf = rends[i].GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = inv * rends[i].transform.localToWorldMatrix;
                Vector3 c = mb.center, e = mb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 pt = m.MultiplyPoint3x4(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                    if (!has) { res = new Bounds(pt, Vector3.zero); has = true; }
                    else res.Encapsulate(pt);
                }
            }
            return res;
        }
    }
}
