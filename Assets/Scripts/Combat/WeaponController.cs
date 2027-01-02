using System;
using UnityEngine;
using AugmentedFPS.Core;

namespace AugmentedFPS.Combat
{
    /// <summary>
    /// Shared weapon controller for both Player (with authentic zeroed 1st-person 3D sights + ADS)
    /// and Bot (using world muzzle). Supports all 6 weapon categories: AR, SMG, SG, LMG, DMR, SR.
    /// </summary>
    public class WeaponController : MonoBehaviour
    {
        [Header("References")]
        public HealthComponent ownerHealth;
        public AugmentLoadout augmentLoadout;
        public Transform viewModelMount;
        public Transform worldMuzzleFallback;
        public GameObject sharedEotechPrefab;
        public bool isLocalPlayer = true;

        public WeaponData CurrentWeapon { get; private set; }
        public OpticType ActiveOptic { get; private set; } = OpticType.EOTechHolo;
        public float EffectiveAdsFov => WeaponCustomization.GetEffectiveAdsFov(CurrentWeapon, ActiveOptic);
        public int CurrentAmmo { get; private set; }
        public bool IsReloading { get; private set; }
        public float ReloadProgress { get; private set; }
        public float AdsBlend { get; private set; }
        public bool IsHoldingBreath { get; private set; }
        public bool IsOvercharged => overchargeTimer > 0f;
        public float OverchargeRemaining => Mathf.Max(0f, overchargeTimer);
        public bool IsScopedIn => CurrentWeapon != null && ActiveOptic == OpticType.SniperScope && AdsBlend > 0.86f;

        public event Action<ShotReport> OnShotFired;
        public event Action<WeaponData> OnWeaponEquipped;
        public event Action<Vector3, Vector3, Vector3, float> OnNetworkShotRequested;
        public bool deferBallisticsToNetwork;

        private float fireCooldown;
        private float reloadTimer;
        private float overchargeTimer;
        private bool triggerHeldLastFrame;

        // Procedural ViewModel & Optical Sight state
        private GameObject viewModelRoot;
        private Transform sightAnchor;
        private Transform muzzlePoint;
        private Light muzzleFlashLight;
        private GameObject warFxMuzzleFlash;
        private float muzzleFlashTimer;
        private float sightEyeReliefZ = 0.24f;
        private Vector3 computedAdsLocalPos;

        // Authentic ADS & weapon feel dynamics
        private float adsRawBlend;
        private float kickbackOffset;
        private float kickPitch;
        private float kickRoll;
        private float sprintBlend;
        private float bobTimer;
        private float breathTimer;
        private Vector2 swayOffset;
        private float swayRoll;

        [Header("Realistic PBR Weapon Materials (Optional - auto-wired by builder)")]
        public Material gunDarkMat;
        public Material gunMidMat;
        public Material gunPolymerMat;
        public Material gunRailMat;
        private Material sightDotRedMat;
        private Material sightDotTritiumMat;
        private Material sightGlassMat;
        private Material eotechReticleMat;

        private void Awake()
        {
            if (ownerHealth == null) ownerHealth = GetComponent<HealthComponent>();
            if (augmentLoadout == null) augmentLoadout = GetComponent<AugmentLoadout>();
            if (isLocalPlayer)
                WeaponCustomization.OnChanged += HandleCustomizationChanged;
        }

        private void OnDestroy()
        {
            if (isLocalPlayer)
                WeaponCustomization.OnChanged -= HandleCustomizationChanged;
        }

        private void HandleCustomizationChanged()
        {
            if (isLocalPlayer && CurrentWeapon != null && viewModelMount != null)
            {
                ActiveOptic = WeaponCustomization.GetOptic(CurrentWeapon.category);
                BuildViewModel(CurrentWeapon, ActiveOptic);
            }
        }

        public int EffectiveMagazineSize
        {
            get
            {
                if (CurrentWeapon == null) return 0;
                CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;
                return Mathf.Max(1, Mathf.RoundToInt(CurrentWeapon.magazineSize * Mathf.Max(0.5f, mods.magazineSizeMultiplier)));
            }
        }

        private float slideOverchargeCooldownTimer;

        public void EquipWeapon(WeaponData weapon)
        {
            if (weapon == null) return;
            CurrentWeapon = weapon;
            ActiveOptic = isLocalPlayer
                ? WeaponCustomization.GetOptic(weapon.category)
                : WeaponCustomization.GetDefaultOptic(weapon.category);
            CurrentAmmo = EffectiveMagazineSize;
            IsReloading = false;
            reloadTimer = 0f;
            ReloadProgress = 0f;
            fireCooldown = 0.1f;
            adsRawBlend = 0f;
            AdsBlend = 0f;
            kickbackOffset = 0f;
            kickPitch = 0f;
            kickRoll = 0f;
            swayOffset = Vector2.zero;

            if (isLocalPlayer && viewModelMount != null)
            {
                BuildViewModel(weapon, ActiveOptic);
            }

            OnWeaponEquipped?.Invoke(weapon);
        }

        public void ResetForRound()
        {
            if (CurrentWeapon != null)
            {
                CurrentAmmo = EffectiveMagazineSize;
            }
            IsReloading = false;
            reloadTimer = 0f;
            ReloadProgress = 0f;
            fireCooldown = 0f;
            overchargeTimer = 0f;
            slideOverchargeCooldownTimer = 0f;
            adsRawBlend = 0f;
            AdsBlend = 0f;
            IsHoldingBreath = false;
            kickbackOffset = 0f;
            kickPitch = 0f;
            kickRoll = 0f;
            swayOffset = Vector2.zero;
            swayRoll = 0f;
            sprintBlend = 0f;
            muzzleFlashTimer = 0f;
            if (muzzleFlashLight != null) muzzleFlashLight.enabled = false;
            if (isLocalPlayer && viewModelRoot != null && CurrentWeapon != null)
            {
                viewModelRoot.SetActive(true);
                viewModelRoot.transform.localPosition = CurrentWeapon.hipOffset;
                viewModelRoot.transform.localRotation = Quaternion.identity;
            }
        }

        /// <summary>
        /// Keeps the 1st-person viewmodel in a clean resting hip-fire pose during pre-round countdowns
        /// (when movement/firing controls are locked so TickWeapon is not running).
        /// </summary>
        public void UpdateIdlePose(float dt)
        {
            if (!isLocalPlayer || viewModelRoot == null || CurrentWeapon == null) return;
            adsRawBlend = 0f;
            AdsBlend = 0f;
            UpdateViewModelTransform(dt, false, false, 0f, Vector2.zero);
        }

        public void NotifySlideStarted()
        {
            if (augmentLoadout == null || CurrentWeapon == null) return;
            CombatModifiers mods = augmentLoadout.Modifiers;
            if (!mods.slideOvercharge || slideOverchargeCooldownTimer > 0f) return;

            CurrentAmmo = EffectiveMagazineSize;
            IsReloading = false;
            ReloadProgress = 0f;
            overchargeTimer = 2.2f;
            slideOverchargeCooldownTimer = 4.0f;

            if (isLocalPlayer && GameAudio.Instance != null)
                GameAudio.Instance.PlayReload(CurrentWeapon.category);
        }

        public void StartReload()
        {
            if (CurrentWeapon == null || IsReloading) return;
            if (CurrentAmmo >= EffectiveMagazineSize) return;

            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;
            IsReloading = true;
            reloadTimer = CurrentWeapon.reloadTime * mods.reloadTimeMultiplier;
            ReloadProgress = 0f;

            if (isLocalPlayer && GameAudio.Instance != null)
                GameAudio.Instance.PlayReload(CurrentWeapon.category);
        }

        public void TickWeapon(
            float dt,
            bool wantFire,
            bool wantAds,
            bool wantHoldBreath,
            bool isSprinting,
            bool isSliding,
            float moveSpeedNormalized,
            Vector2 lookDelta,
            Vector3 rayOrigin,
            Vector3 aimDirection,
            out Vector2 recoilKickDegrees)
        {
            recoilKickDegrees = Vector2.zero;
            if (CurrentWeapon == null) return;

            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;

            if (fireCooldown > 0f) fireCooldown -= dt;
            if (overchargeTimer > 0f) overchargeTimer -= dt;
            if (slideOverchargeCooldownTimer > 0f) slideOverchargeCooldownTimer -= dt;
            if (muzzleFlashTimer > 0f)
            {
                muzzleFlashTimer -= dt;
                if (muzzleFlashLight != null) muzzleFlashLight.enabled = muzzleFlashTimer > 0f;
            }

            // Reload progression
            if (IsReloading)
            {
                float totalReload = Mathf.Max(0.25f, CurrentWeapon.reloadTime * mods.reloadTimeMultiplier);
                reloadTimer -= dt;
                ReloadProgress = Mathf.Clamp01(1f - (reloadTimer / totalReload));
                if (reloadTimer <= 0f)
                {
                    CurrentAmmo = EffectiveMagazineSize;
                    IsReloading = false;
                    ReloadProgress = 0f;
                }
            }

            // Smooth CoD ADS transition with natural shoulder-in curve + optic handling weight
            bool effectiveAds = wantAds && !IsReloading && !isSprinting;
            float adsRate = (CurrentWeapon.adsSpeed * 0.42f) * mods.adsSpeedMultiplier * WeaponCustomization.GetAdsSpeedMultiplier(ActiveOptic);
            adsRawBlend = Mathf.MoveTowards(adsRawBlend, effectiveAds ? 1f : 0f, dt * adsRate);
            AdsBlend = Ease.OutCubic(adsRawBlend);

            IsHoldingBreath = wantHoldBreath && AdsBlend > 0.65f &&
                              (ActiveOptic == OpticType.SniperScope || ActiveOptic == OpticType.AcogScope ||
                               CurrentWeapon.category == WeaponCategory.SR || CurrentWeapon.category == WeaponCategory.DMR);

            // Firing trigger rules
            bool fireRequested = CurrentWeapon.fireMode == FireMode.FullAuto
                ? wantFire
                : (wantFire && !triggerHeldLastFrame);
            triggerHeldLastFrame = wantFire;

            if (fireRequested && !IsReloading && fireCooldown <= 0f)
            {
                if (CurrentAmmo <= 0)
                {
                    StartReload();
                }
                else
                {
                    FireOnce(mods, rayOrigin, aimDirection, moveSpeedNormalized, isSliding, out recoilKickDegrees);
                }
            }

            // Animate 1st-person ViewModel with exact optical zeroing & sway
            if (isLocalPlayer && viewModelRoot != null)
            {
                UpdateViewModelTransform(dt, isSprinting, isSliding, moveSpeedNormalized, lookDelta);
            }
        }

        private void FireOnce(
            CombatModifiers mods,
            Vector3 rayOrigin,
            Vector3 aimDirection,
            float moveSpeedNormalized,
            bool isSliding,
            out Vector2 recoilKickDegrees)
        {
            CurrentAmmo--;

            float rofMult = mods.fireRateMultiplier + (overchargeTimer > 0f ? mods.slideOverchargeBonusRof : 0f);
            fireCooldown = CurrentWeapon.SecondsBetweenShots / Mathf.Max(0.25f, rofMult);

            float hipSp = CurrentWeapon.hipSpreadDeg * Mathf.Max(0.25f, mods.hipSpreadMultiplier);
            float adsSp = CurrentWeapon.adsSpreadDeg * Mathf.Max(0.20f, mods.adsSpreadMultiplier);
            float spread = Mathf.Lerp(hipSp, adsSp, AdsBlend);
            if (!isSliding)
                spread += moveSpeedNormalized * Mathf.Lerp(1.1f, 0.14f, AdsBlend);
            else
                spread += 0.35f;

            // Slight scope breathing sway when firing SR/DMR without holding breath
            if (AdsBlend > 0.7f && !IsHoldingBreath && (CurrentWeapon.category == WeaponCategory.SR || CurrentWeapon.category == WeaponCategory.DMR))
            {
                spread += 0.08f;
            }

            Vector3 visualMuzzle = muzzlePoint != null
                ? muzzlePoint.position
                : (worldMuzzleFallback != null ? worldMuzzleFallback.position : rayOrigin + aimDirection * 0.6f);

            ShotReport report = default;
            if (deferBallisticsToNetwork)
            {
                OnNetworkShotRequested?.Invoke(rayOrigin, visualMuzzle, aimDirection, spread);
            }
            else
            {
                report = BallisticsEngine.FireWeapon(
                    ownerHealth,
                    CurrentWeapon,
                    mods,
                    rayOrigin,
                    visualMuzzle,
                    aimDirection,
                    spread,
                    isLocalPlayer);
            }

            // Authentic ADS vs Hip visual kick (ADS kicks straight into shoulder with crisp sight picture)
            float adsKickScale = Mathf.Lerp(1f, 0.52f, AdsBlend);
            kickbackOffset = Mathf.Min(0.11f, kickbackOffset + CurrentWeapon.recoilKickback * Mathf.Lerp(1f, 0.65f, AdsBlend));
            kickPitch = Mathf.Min(10f, kickPitch + CurrentWeapon.recoilPitch * 1.9f * adsKickScale);
            kickRoll = Mathf.Clamp(kickRoll + UnityEngine.Random.Range(-1.4f, 1.4f) * adsKickScale, -3.5f, 3.5f);

            muzzleFlashTimer = 0.032f;
            if (muzzleFlashLight != null) muzzleFlashLight.enabled = !IsScopedIn;
            if (isLocalPlayer)
            {
                if (warFxMuzzleFlash != null && !IsScopedIn)
                    CombatVfxLibrary.TriggerMuzzleBurst(warFxMuzzleFlash);
            }
            else if (CombatVfxLibrary.Instance != null)
            {
                CombatVfxLibrary.Instance.SpawnWorldMuzzleFlash(visualMuzzle, aimDirection, 0.45f);
            }

            if (GameAudio.Instance != null)
            {
                GameAudio.Instance.PlayGunshot(CurrentWeapon.category, visualMuzzle, isLocalPlayer);
                if (isLocalPlayer && report.hitTarget)
                    GameAudio.Instance.PlayHitmarker(report.headshot, report.killedTarget);
            }

            float adsRecoilScale = Mathf.Lerp(1f, 0.68f, AdsBlend) * Mathf.Max(0.35f, mods.recoilMultiplier);
            float yaw = UnityEngine.Random.Range(-CurrentWeapon.recoilYaw, CurrentWeapon.recoilYaw) * adsRecoilScale;
            float pitch = CurrentWeapon.recoilPitch * adsRecoilScale;
            recoilKickDegrees = new Vector2(yaw, pitch);

            OnShotFired?.Invoke(report);

            if (CurrentAmmo <= 0)
            {
                StartReload();
            }
        }

        private void UpdateViewModelTransform(float dt, bool isSprinting, bool isSliding, float moveSpeedNormalized, Vector2 lookDelta)
        {
            // Keep 3D sight visible during ADS for AR/SMG/SG/LMG/DMR; transition cleanly into circular scope for SR at peak ADS
            viewModelRoot.SetActive(!IsScopedIn);

            kickbackOffset = Mathf.Lerp(kickbackOffset, 0f, dt * 18f);
            kickPitch = Mathf.Lerp(kickPitch, 0f, dt * 16f);
            kickRoll = Mathf.Lerp(kickRoll, 0f, dt * 15f);
            sprintBlend = Mathf.Lerp(sprintBlend, (isSprinting && AdsBlend < 0.08f) ? 1f : 0f, dt * 10f);

            // Mouse-look rotational inertia sway (subtle during ADS so the optic stays locked & responsive)
            float swayScale = Mathf.Lerp(0.0085f, 0.0014f, AdsBlend);
            Vector2 targetSway = new Vector2(
                Mathf.Clamp(-lookDelta.x * swayScale, -0.028f, 0.028f),
                Mathf.Clamp(-lookDelta.y * swayScale, -0.022f, 0.022f));
            swayOffset = Vector2.Lerp(swayOffset, targetSway, dt * 12f);
            float targetSwayRoll = Mathf.Clamp(-lookDelta.x * Mathf.Lerp(1.6f, 0.35f, AdsBlend), -6f, 6f);
            swayRoll = Mathf.Lerp(swayRoll, targetSwayRoll, dt * 10f);

            // Movement bobbing (minimized in ADS so aiming feels rock-solid like CoD)
            bobTimer += dt * (moveSpeedNormalized > 0.1f ? (isSprinting ? 12.5f : 8.5f) : 1.6f);
            float bobAmp = (moveSpeedNormalized > 0.1f ? 0.011f : 0.0018f) * Mathf.Lerp(1f, 0.12f, AdsBlend);
            Vector3 bobOffset = new Vector3(
                Mathf.Cos(bobTimer * 0.5f) * bobAmp,
                Mathf.Abs(Mathf.Sin(bobTimer)) * bobAmp * 1.1f,
                0f);

            // Subtle breathing sway when ADSing (steadied by holding Shift on DMR/SR)
            breathTimer += dt * 1.35f;
            float breathAmp = IsHoldingBreath ? 0.00015f : Mathf.Lerp(0.0004f, 0.0012f, AdsBlend);
            Vector3 breathOffset = new Vector3(
                Mathf.Sin(breathTimer) * breathAmp,
                Mathf.Sin(breathTimer * 2f) * breathAmp * 0.65f,
                0f);

            // Interpolate from Hip pose to EXACT optically-zeroed ADS pose
            Vector3 basePos = Vector3.Lerp(CurrentWeapon.hipOffset, computedAdsLocalPos, AdsBlend);

            // Slight natural arc during shoulder-in transition (0 -> 0.5 -> 1)
            float transitionArc = Mathf.Sin(AdsBlend * Mathf.PI);
            basePos.y -= transitionArc * 0.012f;

            if (isSliding)
                basePos += new Vector3(-0.045f, -0.035f, 0.02f) * (1f - AdsBlend * 0.85f);

            basePos += new Vector3(0.03f, -0.06f, -0.04f) * sprintBlend;
            basePos += bobOffset + breathOffset;
            basePos.x += swayOffset.x;
            basePos.y += swayOffset.y;
            basePos.z -= kickbackOffset;

            if (IsReloading)
            {
                float reloadDip = Mathf.Sin(ReloadProgress * Mathf.PI) * 0.18f;
                basePos.y -= reloadDip;
            }

            viewModelRoot.transform.localPosition = basePos;

            // Rotation: shoulder-in cant levels out cleanly to 0 deg at full ADS
            float shoulderCant = transitionArc * -6.5f;
            Vector3 euler = new Vector3(-kickPitch, 0f, kickRoll + swayRoll + shoulderCant);
            euler += new Vector3(14f, -26f, 10f) * sprintBlend;
            if (isSliding)
                euler.z += 15f * (1f - AdsBlend * 0.85f);
            if (IsReloading)
                euler.x += Mathf.Sin(ReloadProgress * Mathf.PI) * 32f;

            viewModelRoot.transform.localRotation = Quaternion.Euler(euler);
        }

        /// <summary>
        /// Builds a standalone 3D showcase copy of any weapon + chosen optic for the Main Menu Gunsmith turntable.
        /// </summary>
        public GameObject BuildStandalonePreview(Transform parent, WeaponData weapon, OpticType optic)
        {
            EnsureMaterials();
            GameObject savedRoot = viewModelRoot;
            Transform savedAnchor = sightAnchor;
            Transform savedMuzzle = muzzlePoint;
            Light savedLight = muzzleFlashLight;
            GameObject savedFlash = warFxMuzzleFlash;
            Vector3 savedAdsPos = computedAdsLocalPos;
            float savedRelief = sightEyeReliefZ;

            viewModelRoot = new GameObject($"Preview_{weapon.shortTag}");
            viewModelRoot.transform.SetParent(parent, false);
            BuildWeaponVisualInternal(weapon, optic, attachRuntimeMuzzleVfx: false);
            GameObject built = viewModelRoot;

            // Restore live player viewmodel fields cleanly
            viewModelRoot = savedRoot;
            sightAnchor = savedAnchor;
            muzzlePoint = savedMuzzle;
            muzzleFlashLight = savedLight;
            warFxMuzzleFlash = savedFlash;
            computedAdsLocalPos = savedAdsPos;
            sightEyeReliefZ = savedRelief;
            return built;
        }

        private void BuildViewModel(WeaponData weapon, OpticType optic)
        {
            if (viewModelRoot != null)
            {
                viewModelRoot.transform.SetParent(null, false);
                Destroy(viewModelRoot);
            }

            EnsureMaterials();

            viewModelRoot = new GameObject($"VM_{weapon.shortTag}");
            viewModelRoot.transform.SetParent(viewModelMount, false);
            BuildWeaponVisualInternal(weapon, optic, attachRuntimeMuzzleVfx: true);
            viewModelRoot.transform.localPosition = weapon.hipOffset;
            viewModelRoot.transform.localRotation = Quaternion.identity;
        }

        private void BuildWeaponVisualInternal(WeaponData weapon, OpticType optic, bool attachRuntimeMuzzleVfx)
        {
            // Use imported real 3D FBX gun model when assigned on WeaponData
            if (weapon.customGunPrefab != null)
            {
                BuildCustom3DWeaponViewModel(weapon, optic, attachRuntimeMuzzleVfx);
                return;
            }

            float bodyY = weapon.bodyScale.y;
            float bodyZ = weapon.bodyScale.z;
            float topSurfaceY = bodyY * 0.5f;

            // 1. Main Receiver Body
            CreatePart("Receiver", PrimitiveType.Cube, Vector3.zero, weapon.bodyScale, gunDarkMat);

            // 2. Buttstock / Cheek Rest
            CreatePart("Stock", PrimitiveType.Cube,
                new Vector3(0f, -bodyY * 0.08f, -bodyZ * 0.62f),
                new Vector3(weapon.bodyScale.x * 0.72f, bodyY * 0.78f, bodyZ * 0.42f),
                gunPolymerMat);

            // 3. Handguard / Shroud
            float handguardLen = weapon.barrelScale.z * 0.62f;
            float handguardZ = bodyZ * 0.5f + handguardLen * 0.45f;
            CreatePart("Handguard", PrimitiveType.Cube,
                new Vector3(0f, bodyY * 0.05f, handguardZ),
                new Vector3(weapon.bodyScale.x * 0.84f, bodyY * 0.74f, handguardLen),
                gunPolymerMat);

            // 4. Full-Length Top Picatinny Rail
            float railLen = bodyZ * 0.92f + handguardLen * 0.75f;
            float railCenterZ = handguardLen * 0.34f;
            float railY = topSurfaceY + 0.011f;
            CreatePart("TopRail", PrimitiveType.Cube,
                new Vector3(0f, railY, railCenterZ),
                new Vector3(weapon.bodyScale.x * 0.52f, 0.018f, railLen),
                gunRailMat);

            // 5. Barrel + Muzzle Brake
            float barrelZ = bodyZ * 0.5f + weapon.barrelScale.z * 0.52f;
            float barrelY = bodyY * 0.14f;
            CreatePart("Barrel", PrimitiveType.Cube,
                new Vector3(0f, barrelY, barrelZ),
                weapon.barrelScale,
                gunMidMat);

            float muzzleZ = bodyZ * 0.5f + weapon.barrelScale.z * 1.03f;
            CreatePart("MuzzleBrake", PrimitiveType.Cube,
                new Vector3(0f, barrelY, muzzleZ),
                new Vector3(weapon.barrelScale.x * 1.32f, weapon.barrelScale.y * 1.32f, 0.055f),
                gunDarkMat);

            // 6. Shotgun Pump Forend & Underbarrel Tube
            if (weapon.category == WeaponCategory.SG)
            {
                CreatePart("UnderTube", PrimitiveType.Cube,
                    new Vector3(0f, -bodyY * 0.22f, barrelZ * 0.88f),
                    new Vector3(0.034f, 0.034f, weapon.barrelScale.z * 0.88f),
                    gunMidMat);
                CreatePart("PumpForend", PrimitiveType.Cube,
                    new Vector3(0f, -bodyY * 0.22f, handguardZ + 0.06f),
                    new Vector3(0.066f, 0.062f, 0.19f),
                    gunPolymerMat);
            }

            // 7. Magazine / Box Drum
            if (weapon.hasDrumMag)
            {
                CreatePart("BoxMag", PrimitiveType.Cube,
                    new Vector3(0f, -bodyY * 0.76f, 0.06f),
                    weapon.magScale,
                    gunMidMat);
            }
            else if (weapon.category != WeaponCategory.SG)
            {
                GameObject mag = CreatePart("Magazine", PrimitiveType.Cube,
                    new Vector3(0f, -bodyY * 0.86f, 0.07f),
                    weapon.magScale,
                    gunMidMat);
                mag.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
            }

            // 8. Pistol Grip
            GameObject grip = CreatePart("Grip", PrimitiveType.Cube,
                new Vector3(0f, -bodyY * 0.82f, -bodyZ * 0.28f),
                new Vector3(0.040f, 0.13f, 0.052f),
                gunPolymerMat);
            grip.transform.localRotation = Quaternion.Euler(-14f, 0f, 0f);

            // 9. Attach Player-Chosen Gunsmith Optic (or Iron Sights when None!)
            float sightBaseY = railY + 0.009f;
            float sightCenterZ = -0.02f;
            float frontSightZ = bodyZ * 0.5f + weapon.barrelScale.z * 0.88f;

            AttachChosenOpticOnRail(weapon, optic, sightBaseY, sightCenterZ, frontSightZ, null);

            if (attachRuntimeMuzzleVfx)
                AttachMuzzleNode(weapon, new Vector3(0f, barrelY, muzzleZ + 0.04f));
        }

        private void AttachChosenOpticOnRail(WeaponData weapon, OpticType optic, float railTopY, float opticZ, float frontSightZ, Bounds? customGunBounds)
        {
            GameObject holoPrefab = weapon.customOpticPrefab != null ? weapon.customOpticPrefab : sharedEotechPrefab;

            switch (optic)
            {
                case OpticType.None:
                    if (customGunBounds.HasValue)
                    {
                        // Real 3D gun with optic removed -> zero directly along top receiver/iron-sight line!
                        sightEyeReliefZ = 0.24f;
                        float ironY = weapon.category == WeaponCategory.AR
                            ? customGunBounds.Value.max.y - 0.018f // M4 carry handle peep sight center
                            : customGunBounds.Value.max.y + 0.012f;
                        SetSightAnchor(new Vector3(0f, ironY, opticZ));
                    }
                    else
                    {
                        BuildGhostRingIronSights(railTopY, opticZ, frontSightZ, out Vector3 ironAnchor);
                        sightEyeReliefZ = 0.25f;
                        SetSightAnchor(ironAnchor);
                    }
                    break;

                case OpticType.EOTechHolo:
                    if (holoPrefab != null)
                    {
                        Bounds b = customGunBounds ?? new Bounds(new Vector3(0f, railTopY - 0.05f, 0f), new Vector3(0.08f, 0.10f, 0.5f));
                        Vector3 railOff = customGunBounds.HasValue ? weapon.customOpticRailOffset : new Vector3(0f, 0f, opticZ);
                        float targetLen = weapon.customOpticTargetLength > 0.01f ? weapon.customOpticTargetLength : 0.092f;
                        MountCustom3DOptic(holoPrefab, targetLen, new Vector3(0f, 180f, 0f), railOff, b, out Vector3 holoAnchor);
                        sightEyeReliefZ = weapon.customEyeReliefZ > 0.05f ? weapon.customEyeReliefZ : 0.21f;
                        SetSightAnchor(holoAnchor);
                    }
                    else
                    {
                        BuildHolographicOptic(railTopY, opticZ, frontSightZ, 0.058f, 0.044f, 0.080f, true, out Vector3 procHoloAnchor);
                        sightEyeReliefZ = 0.23f;
                        SetSightAnchor(procHoloAnchor);
                    }
                    break;

                case OpticType.MicroRedDot:
                    BuildMicroReflexOptic(railTopY, opticZ + 0.01f, frontSightZ, out Vector3 dotAnchor, includeBackupFront: false);
                    sightEyeReliefZ = 0.22f;
                    SetSightAnchor(dotAnchor);
                    break;

                case OpticType.AcogScope:
                    BuildAcogOptic(railTopY, opticZ - 0.02f, out Vector3 acogAnchor);
                    sightEyeReliefZ = 0.16f;
                    SetSightAnchor(acogAnchor);
                    break;

                case OpticType.SniperScope:
                    BuildSniperScope(railTopY, opticZ - 0.01f, out Vector3 srAnchor);
                    sightEyeReliefZ = 0.12f;
                    SetSightAnchor(srAnchor);
                    break;
            }
        }

        private void AttachMuzzleNode(WeaponData weapon, Vector3 localPos)
        {
            GameObject mp = new GameObject("MuzzlePoint");
            mp.transform.SetParent(viewModelRoot.transform, false);
            mp.transform.localPosition = localPos;
            muzzlePoint = mp.transform;

            muzzleFlashLight = mp.AddComponent<Light>();
            muzzleFlashLight.type = LightType.Point;
            muzzleFlashLight.color = GamePalette.AccentBright;
            muzzleFlashLight.range = 4.5f;
            muzzleFlashLight.intensity = 3.2f;
            muzzleFlashLight.enabled = false;

            if (CombatVfxLibrary.Instance != null)
            {
                float flashScale = weapon.category == WeaponCategory.SR || weapon.category == WeaponCategory.SG ? 0.34f : 0.24f;
                warFxMuzzleFlash = CombatVfxLibrary.Instance.AttachViewModelMuzzleFlash(muzzlePoint, flashScale);
            }
            else
            {
                warFxMuzzleFlash = null;
            }
        }

        private void SetSightAnchor(Vector3 localSightCenter)
        {
            GameObject anchor = new GameObject("SightAnchor");
            anchor.transform.SetParent(viewModelRoot.transform, false);
            anchor.transform.localPosition = localSightCenter;
            sightAnchor = anchor.transform;

            // MATHEMATICAL ZEROING:
            // Placing viewModelRoot at (-sightX, -sightY, eyeReliefZ - sightZ) puts
            // sightAnchor at EXACTLY (0, 0, eyeReliefZ) on the camera center ray!
            computedAdsLocalPos = new Vector3(
                -localSightCenter.x,
                -localSightCenter.y,
                sightEyeReliefZ - localSightCenter.z);
        }

        private void BuildGhostRingIronSights(float railTopY, float rearZ, float frontZ, out Vector3 anchorPos)
        {
            float ringCenterY = railTopY + 0.034f;
            float ringW = 0.036f;
            float ringH = 0.028f;
            float bar = 0.005f;

            // Rear ghost-ring aperture (4 thin walls forming a crisp open sight window)
            CreatePart("RearBase", PrimitiveType.Cube, new Vector3(0f, railTopY + 0.008f, rearZ), new Vector3(ringW + 0.01f, 0.016f, 0.032f), gunDarkMat);
            CreatePart("RearL", PrimitiveType.Cube, new Vector3(-ringW * 0.5f, ringCenterY, rearZ), new Vector3(bar, ringH, 0.024f), gunDarkMat);
            CreatePart("RearR", PrimitiveType.Cube, new Vector3(ringW * 0.5f, ringCenterY, rearZ), new Vector3(bar, ringH, 0.024f), gunDarkMat);
            CreatePart("RearTop", PrimitiveType.Cube, new Vector3(0f, ringCenterY + ringH * 0.5f, rearZ), new Vector3(ringW + bar, bar, 0.024f), gunDarkMat);

            // Side tritium alignment dots on rear sight
            CreatePart("RearDotL", PrimitiveType.Cube, new Vector3(-ringW * 0.5f, ringCenterY, rearZ - 0.013f), new Vector3(0.003f, 0.003f, 0.002f), sightDotTritiumMat);
            CreatePart("RearDotR", PrimitiveType.Cube, new Vector3(ringW * 0.5f, ringCenterY, rearZ - 0.013f), new Vector3(0.003f, 0.003f, 0.002f), sightDotTritiumMat);

            // Front sight post + protective ears + glowing front bead EXACTLY at ringCenterY!
            float postH = 0.026f;
            CreatePart("FrontPostBase", PrimitiveType.Cube, new Vector3(0f, railTopY + 0.006f, frontZ), new Vector3(0.026f, 0.012f, 0.026f), gunDarkMat);
            CreatePart("FrontPostBlade", PrimitiveType.Cube, new Vector3(0f, ringCenterY - postH * 0.5f, frontZ), new Vector3(0.004f, postH, 0.010f), gunDarkMat);
            CreatePart("FrontEarL", PrimitiveType.Cube, new Vector3(-0.013f, ringCenterY - 0.003f, frontZ), new Vector3(0.0035f, postH + 0.004f, 0.014f), gunMidMat);
            CreatePart("FrontEarR", PrimitiveType.Cube, new Vector3(0.013f, ringCenterY - 0.003f, frontZ), new Vector3(0.0035f, postH + 0.004f, 0.014f), gunMidMat);
            CreatePart("FrontBead", PrimitiveType.Cube, new Vector3(0f, ringCenterY, frontZ - 0.005f), new Vector3(0.0038f, 0.0038f, 0.0038f), sightDotRedMat);

            anchorPos = new Vector3(0f, ringCenterY, rearZ);
        }

        private void BuildMicroReflexOptic(float railTopY, float opticZ, float frontZ, out Vector3 anchorPos, bool includeBackupFront = true)
        {
            float baseH = 0.014f;
            float winW = 0.044f;
            float winH = 0.034f;
            float frame = 0.0042f;
            float centerY = railTopY + baseH + winH * 0.5f;

            // Low-profile riser mount
            CreatePart("ReflexBase", PrimitiveType.Cube, new Vector3(0f, railTopY + baseH * 0.5f, opticZ), new Vector3(winW + 0.006f, baseH, 0.056f), gunDarkMat);

            // Thin open window frame
            CreatePart("ReflexL", PrimitiveType.Cube, new Vector3(-winW * 0.5f, centerY, opticZ), new Vector3(frame, winH, 0.036f), gunDarkMat);
            CreatePart("ReflexR", PrimitiveType.Cube, new Vector3(winW * 0.5f, centerY, opticZ), new Vector3(frame, winH, 0.036f), gunDarkMat);
            CreatePart("ReflexTop", PrimitiveType.Cube, new Vector3(0f, centerY + winH * 0.5f, opticZ), new Vector3(winW + frame, frame, 0.036f), gunDarkMat);

            // Faint tinted glass plane
            CreatePart("ReflexGlass", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(winW - frame, winH - frame, 0.0015f), sightGlassMat);

            // Crisp floating red dot right at (0, centerY)
            CreatePart("ReflexDot", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(0.0017f, 0.0017f, 0.0017f), sightDotRedMat);

            if (includeBackupFront)
                CreatePart("BackupFront", PrimitiveType.Cube, new Vector3(0f, railTopY + 0.012f, frontZ), new Vector3(0.012f, 0.022f, 0.018f), gunMidMat);

            anchorPos = new Vector3(0f, centerY, opticZ);
        }

        private void BuildHolographicOptic(float railTopY, float opticZ, float frontZ, float winW, float winH, float hoodLen, bool withSideTicks, out Vector3 anchorPos, bool includeBackupFront = false)
        {
            float baseH = 0.018f;
            float frame = 0.0052f;
            float centerY = railTopY + baseH + winH * 0.5f;

            // EOTech-style chunky battery base
            CreatePart("HoloBase", PrimitiveType.Cube, new Vector3(0f, railTopY + baseH * 0.5f, opticZ + 0.015f), new Vector3(winW + 0.012f, baseH, hoodLen + 0.03f), gunDarkMat);

            // Armored outer hood (left, right, top)
            CreatePart("HoloL", PrimitiveType.Cube, new Vector3(-winW * 0.5f, centerY, opticZ), new Vector3(frame, winH, hoodLen), gunDarkMat);
            CreatePart("HoloR", PrimitiveType.Cube, new Vector3(winW * 0.5f, centerY, opticZ), new Vector3(frame, winH, hoodLen), gunDarkMat);
            CreatePart("HoloTop", PrimitiveType.Cube, new Vector3(0f, centerY + winH * 0.5f, opticZ), new Vector3(winW + frame, frame, hoodLen), gunDarkMat);

            // Inner metallic bezel trim
            CreatePart("HoloTrimL", PrimitiveType.Cube, new Vector3(-winW * 0.44f, centerY, opticZ), new Vector3(0.002f, winH - 0.006f, hoodLen * 0.72f), gunMidMat);
            CreatePart("HoloTrimR", PrimitiveType.Cube, new Vector3(winW * 0.44f, centerY, opticZ), new Vector3(0.002f, winH - 0.006f, hoodLen * 0.72f), gunMidMat);

            // Subtle holographic glass tint
            CreatePart("HoloGlass", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(winW - frame * 1.4f, winH - frame * 1.4f, 0.0015f), sightGlassMat);

            // Crisp Holographic Reticle (center dot + 4 short EOTech ticks)
            CreatePart("HoloDot", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(0.0015f, 0.0015f, 0.0015f), sightDotRedMat);
            if (withSideTicks)
            {
                float tickDist = 0.0056f;
                CreatePart("TickL", PrimitiveType.Cube, new Vector3(-tickDist, centerY, opticZ), new Vector3(0.0030f, 0.0009f, 0.0012f), sightDotRedMat);
                CreatePart("TickR", PrimitiveType.Cube, new Vector3(tickDist, centerY, opticZ), new Vector3(0.0030f, 0.0009f, 0.0012f), sightDotRedMat);
                CreatePart("TickT", PrimitiveType.Cube, new Vector3(0f, centerY + tickDist, opticZ), new Vector3(0.0009f, 0.0030f, 0.0012f), sightDotRedMat);
                CreatePart("TickB", PrimitiveType.Cube, new Vector3(0f, centerY - tickDist, opticZ), new Vector3(0.0009f, 0.0030f, 0.0012f), sightDotRedMat);
            }

            if (includeBackupFront)
                CreatePart("FrontBlock", PrimitiveType.Cube, new Vector3(0f, railTopY + 0.014f, frontZ), new Vector3(0.016f, 0.026f, 0.022f), gunMidMat);

            anchorPos = new Vector3(0f, centerY, opticZ);
        }

        private void BuildAcogOptic(float railTopY, float opticZ, out Vector3 anchorPos)
        {
            float mountH = 0.020f;
            float ringSize = 0.056f;
            float bar = 0.0065f;
            float tubeLen = 0.145f;
            float centerY = railTopY + mountH + ringSize * 0.5f;

            // Sturdy ACOG mount base
            CreatePart("AcogMount", PrimitiveType.Cube, new Vector3(0f, railTopY + mountH * 0.5f, opticZ), new Vector3(0.036f, mountH, 0.085f), gunDarkMat);

            // Hollow 4-sided optical housing so you genuinely see THROUGH the optic glass!
            CreatePart("AcogL", PrimitiveType.Cube, new Vector3(-ringSize * 0.5f, centerY, opticZ), new Vector3(bar, ringSize, tubeLen), gunDarkMat);
            CreatePart("AcogR", PrimitiveType.Cube, new Vector3(ringSize * 0.5f, centerY, opticZ), new Vector3(bar, ringSize, tubeLen), gunDarkMat);
            CreatePart("AcogT", PrimitiveType.Cube, new Vector3(0f, centerY + ringSize * 0.5f, opticZ), new Vector3(ringSize + bar, bar, tubeLen), gunDarkMat);
            CreatePart("AcogB", PrimitiveType.Cube, new Vector3(0f, centerY - ringSize * 0.5f, opticZ), new Vector3(ringSize + bar, bar, tubeLen), gunDarkMat);

            // Top fiber-optic light collector strip (iconic ACOG detail!)
            CreatePart("AcogFiber", PrimitiveType.Cube, new Vector3(0f, centerY + ringSize * 0.5f + 0.006f, opticZ + 0.015f), new Vector3(0.008f, 0.006f, 0.08f), sightDotRedMat);

            // Tinted lens + etched fine ACOG crosshair & glowing center chevron dot
            CreatePart("AcogGlass", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(ringSize - bar, ringSize - bar, 0.0015f), sightGlassMat);
            CreatePart("AcogLineH", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(ringSize - bar * 1.6f, 0.0009f, 0.0012f), gunDarkMat);
            CreatePart("AcogLineV", PrimitiveType.Cube, new Vector3(0f, centerY - 0.009f, opticZ), new Vector3(0.0009f, ringSize * 0.45f, 0.0012f), gunDarkMat);
            CreatePart("AcogCenterDot", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ), new Vector3(0.0017f, 0.0017f, 0.0017f), sightDotRedMat);

            anchorPos = new Vector3(0f, centerY, opticZ - tubeLen * 0.45f);
        }

        private void BuildSniperScope(float railTopY, float opticZ, out Vector3 anchorPos)
        {
            float mountH = 0.024f;
            float eyeSize = 0.058f;
            float bar = 0.007f;
            float scopeLen = 0.30f;
            float centerY = railTopY + mountH + eyeSize * 0.5f;

            // Dual scope rings
            CreatePart("ScopeRingRear", PrimitiveType.Cube, new Vector3(0f, railTopY + mountH * 0.5f, opticZ - 0.05f), new Vector3(0.044f, mountH, 0.022f), gunMidMat);
            CreatePart("ScopeRingFront", PrimitiveType.Cube, new Vector3(0f, railTopY + mountH * 0.5f, opticZ + 0.08f), new Vector3(0.044f, mountH, 0.022f), gunMidMat);

            // Hollow sniper scope body so the pull-in animation shows looking down the tube before full scope overlay!
            CreatePart("ScopeL", PrimitiveType.Cube, new Vector3(-eyeSize * 0.5f, centerY, opticZ + 0.03f), new Vector3(bar, eyeSize, scopeLen), gunDarkMat);
            CreatePart("ScopeR", PrimitiveType.Cube, new Vector3(eyeSize * 0.5f, centerY, opticZ + 0.03f), new Vector3(bar, eyeSize, scopeLen), gunDarkMat);
            CreatePart("ScopeT", PrimitiveType.Cube, new Vector3(0f, centerY + eyeSize * 0.5f, opticZ + 0.03f), new Vector3(eyeSize + bar, bar, scopeLen), gunDarkMat);
            CreatePart("ScopeB", PrimitiveType.Cube, new Vector3(0f, centerY - eyeSize * 0.5f, opticZ + 0.03f), new Vector3(eyeSize + bar, bar, scopeLen), gunDarkMat);

            // Elevation & windage turrets
            CreatePart("TurretTop", PrimitiveType.Cube, new Vector3(0f, centerY + eyeSize * 0.5f + 0.012f, opticZ + 0.02f), new Vector3(0.022f, 0.018f, 0.022f), gunMidMat);
            CreatePart("TurretSide", PrimitiveType.Cube, new Vector3(eyeSize * 0.5f + 0.012f, centerY, opticZ + 0.02f), new Vector3(0.018f, 0.022f, 0.022f), gunMidMat);

            // Scope glass & preview crosshair during draw-in
            CreatePart("ScopeGlass", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ - 0.06f), new Vector3(eyeSize - bar, eyeSize - bar, 0.0015f), sightGlassMat);
            CreatePart("ScopeCrossH", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ - 0.06f), new Vector3(eyeSize - bar, 0.0012f, 0.0012f), gunDarkMat);
            CreatePart("ScopeCrossV", PrimitiveType.Cube, new Vector3(0f, centerY, opticZ - 0.06f), new Vector3(0.0012f, eyeSize - bar, 0.0012f), gunDarkMat);

            anchorPos = new Vector3(0f, centerY, opticZ - scopeLen * 0.45f);
        }

        private void BuildCustom3DWeaponViewModel(WeaponData weapon, OpticType optic, bool attachRuntimeMuzzleVfx)
        {
            GameObject gunHolder = new GameObject("GunModel");
            gunHolder.transform.SetParent(viewModelRoot.transform, false);

            GameObject gunInst = Instantiate(weapon.customGunPrefab, gunHolder.transform, false);
            gunInst.transform.localPosition = Vector3.zero;
            gunInst.transform.localRotation = Quaternion.Euler(weapon.customGunEulerOffset);
            gunInst.transform.localScale = Vector3.one;

            // Strip any colliders; manage DefaultScope & removable iron sights cleanly!
            foreach (Collider col in gunInst.GetComponentsInChildren<Collider>(true))
                Destroy(col);

            Transform builtInScope = null;
            foreach (Transform child in gunInst.GetComponentsInChildren<Transform>(true))
            {
                if (child.name.Equals("DefaultScope", StringComparison.OrdinalIgnoreCase))
                    builtInScope = child;
            }

            bool useBuiltInSniperScope = (builtInScope != null && optic == OpticType.SniperScope);
            if (builtInScope != null)
                builtInScope.gameObject.SetActive(useBuiltInSniperScope);

            if (optic != OpticType.None && weapon.hideSubmeshNames != null && weapon.hideSubmeshNames.Length > 0)
            {
                foreach (Transform child in gunInst.GetComponentsInChildren<Transform>(true))
                {
                    if (useBuiltInSniperScope && child == builtInScope) continue;
                    for (int h = 0; h < weapon.hideSubmeshNames.Length; h++)
                    {
                        if (!string.IsNullOrEmpty(weapon.hideSubmeshNames[h]) &&
                            child.name.Equals(weapon.hideSubmeshNames[h], StringComparison.OrdinalIgnoreCase))
                        {
                            child.gameObject.SetActive(false);
                        }
                    }
                }
            }

            // Compute raw bounds of visible gun geometry in viewModelRoot local space
            Bounds rawBounds = ComputeLocalBounds(viewModelRoot.transform, gunInst);
            float rawLen = Mathf.Max(rawBounds.size.x, Mathf.Max(rawBounds.size.y, rawBounds.size.z));
            float scaleFactor = rawLen > 0.0001f ? (weapon.customGunTargetLength / rawLen) : 1f;
            gunHolder.transform.localScale = Vector3.one * scaleFactor;

            // Recompute scaled bounds and center gun cleanly
            Bounds scaledBounds = ComputeLocalBounds(viewModelRoot.transform, gunInst);
            Vector3 centerOffset = new Vector3(
                -scaledBounds.center.x,
                -scaledBounds.center.y,
                -scaledBounds.center.z + weapon.customGunTargetLength * 0.12f);
            gunHolder.transform.localPosition = centerOffset;

            Bounds finalGunBounds = ComputeLocalBounds(viewModelRoot.transform, gunInst);

            // Apply dedicated PBR gun material if assigned, else preserve curated Mat_* PBR materials
            ApplyWeaponPbrMaterials(gunInst, weapon.customGunMaterial);

            if (useBuiltInSniperScope)
            {
                // Zero cleanly onto the AX50's built-in 3D Schmidt & Bender PM II scope!
                Bounds scopeBounds = ComputeLocalBounds(viewModelRoot.transform, builtInScope.gameObject);
                sightEyeReliefZ = 0.14f;
                SetSightAnchor(new Vector3(scopeBounds.center.x, Mathf.Lerp(scopeBounds.min.y, scopeBounds.max.y, 0.56f), scopeBounds.min.z + 0.04f));
            }
            else
            {
                // Attach the player's chosen Gunsmith optic (None / EXPS3 Holo / Micro Red-Dot / ACOG / Sniper Scope)
                float railY = finalGunBounds.max.y + weapon.customOpticRailOffset.y;
                float opticZ = weapon.customOpticRailOffset.z;
                AttachChosenOpticOnRail(weapon, optic, railY, opticZ, finalGunBounds.max.z - 0.08f, finalGunBounds);
            }

            // Place MuzzlePoint cleanly at the front barrel tip (+Z max)
            if (attachRuntimeMuzzleVfx)
            {
                float muzzleY = Mathf.Lerp(finalGunBounds.min.y, finalGunBounds.max.y, weapon.muzzleHeightRatio);
                AttachMuzzleNode(weapon, new Vector3(0f, muzzleY, finalGunBounds.max.z + 0.02f));
            }
        }

        private void MountCustom3DOptic(GameObject opticPrefab, float targetLength, Vector3 eulerOffset, Vector3 railOffset, Bounds gunBounds, out Vector3 sightCenterLocal)
        {
            GameObject opticHolder = new GameObject("OpticMount");
            opticHolder.transform.SetParent(viewModelRoot.transform, false);

            GameObject opticInst = Instantiate(opticPrefab, opticHolder.transform, false);
            opticInst.transform.localPosition = Vector3.zero;
            opticInst.transform.localRotation = Quaternion.Euler(eulerOffset);
            opticInst.transform.localScale = Vector3.one;

            foreach (Collider col in opticInst.GetComponentsInChildren<Collider>(true))
                Destroy(col);

            Bounds rawOptic = ComputeLocalBounds(viewModelRoot.transform, opticInst);
            float rawOpticLen = Mathf.Max(rawOptic.size.x, Mathf.Max(rawOptic.size.y, rawOptic.size.z));
            float opticScale = rawOpticLen > 0.0001f ? (targetLength / rawOpticLen) : 1f;
            opticHolder.transform.localScale = Vector3.one * opticScale;

            Bounds scaledOptic = ComputeLocalBounds(viewModelRoot.transform, opticInst);

            // Sit optic base flush onto the top of the receiver rail + fine per-gun rail offset
            Vector3 railPos = new Vector3(
                -scaledOptic.center.x + railOffset.x,
                gunBounds.max.y - scaledOptic.min.y + railOffset.y,
                railOffset.z - scaledOptic.center.z);
            opticHolder.transform.localPosition = railPos;

            // Style EXPS3 / Optic submeshes (anodized body, steel bolts, transparent glass, glowing holographic reticle!)
            Transform reticleTransform = null;
            Renderer reticleRenderer = null;
            foreach (Renderer r in opticInst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                Material[] mats = r.sharedMaterials;
                bool modified = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string mn = mats[i].name.ToLowerInvariant();
                    if (mn.Contains("sight") || mn.Contains("reticle"))
                    {
                        mats[i] = eotechReticleMat;
                        reticleTransform = r.transform;
                        reticleRenderer = r;
                        modified = true;
                    }
                    else if (mn.Contains("holo") || mn.Contains("glass") || mn.Contains("lens"))
                    {
                        mats[i] = sightGlassMat;
                        modified = true;
                    }
                    else if (mn.Contains("bolt") || mn.Contains("screw"))
                    {
                        mats[i] = gunMidMat;
                        modified = true;
                    }
                    else if (mats[i].mainTexture == null)
                    {
                        mats[i] = gunDarkMat;
                        modified = true;
                    }
                }
                if (modified) r.sharedMaterials = mats;
            }

            if (reticleRenderer != null)
            {
                // Exact center of the real 3D reticle lens inside EXPS3!
                Bounds retBounds = ComputeLocalBounds(viewModelRoot.transform, reticleRenderer.gameObject);
                sightCenterLocal = retBounds.center;
            }
            else
            {
                Bounds finalOptic = ComputeLocalBounds(viewModelRoot.transform, opticInst);
                sightCenterLocal = new Vector3(0f, Mathf.Lerp(finalOptic.min.y, finalOptic.max.y, 0.62f), finalOptic.center.z);
            }
        }

        private void ApplyWeaponPbrMaterials(GameObject gunInst, Material dedicatedGunMaterial = null)
        {
            foreach (Renderer r in gunInst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;

                string n = r.name.ToLowerInvariant();
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (dedicatedGunMaterial != null)
                    {
                        mats[i] = dedicatedGunMaterial;
                        changed = true;
                        continue;
                    }
                    if (mats[i] != null && (mats[i].mainTexture != null || mats[i].name.StartsWith("Mat_", StringComparison.OrdinalIgnoreCase))) continue;
                    // Differentiate polymer furniture (stock, grip, handguard, mag) vs steel receiver/bolt/barrel
                    if (n.Contains("priklad") || n.Contains("ruchka") || n.Contains("tzevyo") || n.Contains("mag") || n.Contains("grip") || n.Contains("stock"))
                        mats[i] = gunPolymerMat;
                    else if (n.Contains("zatvor") || n.Contains("kurok") || n.Contains("puli") || n.Contains("detail") || n.Contains("rail"))
                        mats[i] = gunMidMat;
                    else
                        mats[i] = gunDarkMat;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private static bool IsLocallyActiveWithin(Transform stopAt, Transform node)
        {
            Transform cur = node;
            while (cur != null)
            {
                if (!cur.gameObject.activeSelf) return false;
                if (cur == stopAt) return true;
                cur = cur.parent;
            }
            return true;
        }

        private static Bounds ComputeLocalBounds(Transform spaceRoot, GameObject target)
        {
            // Include inactive so bounds compute accurately even when Main Camera is inactive (e.g. Title/Gunsmith/MatchStart)
            Renderer[] rends = target.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds result = new Bounds(Vector3.zero, Vector3.zero);
            Matrix4x4 worldToLocal = spaceRoot.worldToLocalMatrix;

            for (int i = 0; i < rends.Length; i++)
            {
                // Skip ONLY submeshes explicitly hidden inside the gun prefab (e.g. derjat_low, pritzel_low)
                if (!IsLocallyActiveWithin(target.transform, rends[i].transform)) continue;

                Mesh mesh = null;
                MeshFilter mf = rends[i].GetComponent<MeshFilter>();
                if (mf != null) mesh = mf.sharedMesh;
                else if (rends[i] is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                if (mesh == null) continue;

                Bounds mb = mesh.bounds;
                Matrix4x4 toRoot = worldToLocal * rends[i].transform.localToWorldMatrix;
                Vector3 ext = mb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 pt = toRoot.MultiplyPoint3x4(mb.center + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz));
                    if (!hasBounds) { result = new Bounds(pt, Vector3.zero); hasBounds = true; }
                    else result.Encapsulate(pt);
                }
            }
            return result;
        }

        private void EnsureMaterials()
        {
            if (gunDarkMat == null)
                gunDarkMat = GamePalette.CreateStandardMaterial("VM_GunDark", GamePalette.GunMetalDark, 0.55f, 0.48f);
            if (gunMidMat == null)
                gunMidMat = GamePalette.CreateStandardMaterial("VM_GunMid", GamePalette.GunMetalMid, 0.50f, 0.42f);
            if (gunPolymerMat == null)
                gunPolymerMat = GamePalette.CreateStandardMaterial("VM_GunPolymer", GamePalette.GunPolymer, 0.15f, 0.30f);
            if (gunRailMat == null)
                gunRailMat = GamePalette.CreateStandardMaterial("VM_GunRail", GamePalette.CoverTrim, 0.65f, 0.55f);

            if (sightDotRedMat == null)
            {
                sightDotRedMat = new Material(GamePalette.FindSafeShader("Unlit/Color")) { name = "VM_SightRedDot" };
                sightDotRedMat.color = GamePalette.EnemyTeam;
            }
            if (sightDotTritiumMat == null)
            {
                sightDotTritiumMat = new Material(GamePalette.FindSafeShader("Unlit/Color")) { name = "VM_SightTritium" };
                sightDotTritiumMat.color = GamePalette.HealthGood;
            }
            if (sightGlassMat == null)
            {
                sightGlassMat = new Material(GamePalette.FindSafeShader("Sprites/Default")) { name = "VM_SightGlass" };
                sightGlassMat.color = new Color(1f, 1f, 1f, 0f);
            }
            if (eotechReticleMat == null)
            {
                eotechReticleMat = new Material(GamePalette.FindSafeShader("Sprites/Default")) { name = "VM_EotechReticle" };
                eotechReticleMat.mainTexture = CreateEotechReticleTexture(512);
                eotechReticleMat.color = Color.white;
            }
        }

        private static Texture2D CreateEotechReticleTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[size * size];
            Color clear = new Color(0f, 0f, 0f, 0f);
            Color redCore = new Color(1f, 0.12f, 0.08f, 1f);
            Color redGlow = new Color(1f, 0.25f, 0.15f, 0.42f);

            float half = size * 0.5f;
            float ringR = 0.19f;
            float ringThickness = 0.010f;
            float dotR = 0.014f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = clear;

                    // 1. Crisp 1-MOA center aiming dot
                    if (dist <= dotR)
                        c = redCore;
                    else if (dist <= dotR + 0.008f)
                        c = redGlow;

                    // 2. Compact EOTech 65-MOA outer ring
                    float ringDelta = Mathf.Abs(dist - ringR);
                    if (ringDelta <= ringThickness)
                        c = redCore;
                    else if (ringDelta <= ringThickness + 0.006f && c.a < redGlow.a)
                        c = redGlow;

                    // 3. 4 iconic EOTech cardinal tick marks (N/S/E/W)
                    bool inVerticalTick = Mathf.Abs(dx) <= 0.008f && Mathf.Abs(dy) >= ringR - 0.025f && Mathf.Abs(dy) <= ringR + 0.045f;
                    bool inHorizTick = Mathf.Abs(dy) <= 0.008f && Mathf.Abs(dx) >= ringR - 0.025f && Mathf.Abs(dx) <= ringR + 0.045f;
                    if (inVerticalTick || inHorizTick)
                        c = redCore;

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private GameObject CreatePart(string partName, PrimitiveType type, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(viewModelRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }
    }
}
