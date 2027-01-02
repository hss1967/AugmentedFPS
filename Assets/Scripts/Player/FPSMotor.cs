using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;

namespace AugmentedFPS.Player
{
    /// <summary>
    /// Call of Duty-inspired first-person movement & camera controller:
    /// snappy WASD strafing, Shift sprint, tactical C/Ctrl slide with boost & camera roll,
    /// ADS FOV zoom & sensitivity scaling, recoil kick + recovery, and screen punch.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FPSMotor : MonoBehaviour
    {
        [Header("References")]
        public Camera playerCamera;
        public Transform cameraPivot;
        public WeaponController weaponController;
        public AugmentLoadout augmentLoadout;
        public HealthComponent healthComponent;

        [Header("Movement Tuning")]
        public float walkSpeed = 6.2f;
        public float sprintSpeed = 9.0f;
        public float crouchSpeed = 3.6f;
        public float adsMoveMultiplier = 0.62f;
        public float jumpHeight = 1.35f;
        public float gravity = -24f;

        [Header("Tactical Slide")]
        public float slideInitialSpeed = 13.8f;
        public float slideDuration = 0.62f;
        public float slideCooldown = 0.45f;

        [Header("Look & FOV")]
        public float mouseSensitivity = 2.1f;
        public float baseFov = 78f;
        public float sprintFovBonus = 6f;
        public float slideFovBonus = 9f;

        public bool ControlsEnabled { get; set; }
        public bool IsSliding => slideTimer > 0f;
        public bool IsSprinting { get; private set; }
        public bool IsCrouching { get; private set; }
        public float NormalizedMoveSpeed { get; private set; }

        private CharacterController cc;
        private Vector3 velocity;
        private Vector3 horizontalVel;
        private float yaw;
        private float pitch;
        private Vector2 frameLookDelta;
        private float recoilPitchOffset;
        private float recoilYawOffset;
        private float cameraRoll;
        private float cameraShakeIntensity;
        private float landingDip;
        private bool wasGrounded;

        private float slideTimer;
        private float slideCooldownTimer;
        private Vector3 slideDirection;
        private bool adsToggleActive;
        private bool crouchToggleActive;
        private float stepDistanceAccum;

        private const float StandingHeight = 1.8f;
        private const float CrouchHeight = 1.08f;
        private const float StandingCamY = 1.56f;
        private const float CrouchCamY = 0.88f;

        private void Awake()
        {
            cc = GetComponent<CharacterController>();
            if (weaponController == null) weaponController = GetComponent<WeaponController>();
            if (augmentLoadout == null) augmentLoadout = GetComponent<AugmentLoadout>();
            if (healthComponent == null) healthComponent = GetComponent<HealthComponent>();

            if (healthComponent != null)
                healthComponent.OnDamaged += HandleDamaged;

            ApplySettings();
            GameSettings.OnChanged += ApplySettings;
        }

        private void OnDestroy()
        {
            if (healthComponent != null)
                healthComponent.OnDamaged -= HandleDamaged;
            GameSettings.OnChanged -= ApplySettings;
        }

        private void ApplySettings()
        {
            mouseSensitivity = GameSettings.MouseSensitivity;
            baseFov = GameSettings.FieldOfView;
            if (!GameSettings.ToggleAds)
                adsToggleActive = false;
        }

        public void TeleportToSpawn(Vector3 pos, Quaternion rot)
        {
            cc.enabled = false;
            transform.position = pos;
            transform.rotation = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);
            yaw = rot.eulerAngles.y;
            pitch = 0f;
            recoilPitchOffset = 0f;
            recoilYawOffset = 0f;
            velocity = Vector3.zero;
            horizontalVel = Vector3.zero;
            slideTimer = 0f;
            slideCooldownTimer = 0f;
            adsToggleActive = false;
            crouchToggleActive = false;
            IsCrouching = false;
            IsSprinting = false;
            cc.height = StandingHeight;
            cc.center = new Vector3(0f, StandingHeight * 0.5f, 0f);
            cc.enabled = true;

            if (cameraPivot != null)
                cameraPivot.localPosition = new Vector3(0f, StandingCamY, 0f);
            if (playerCamera != null)
            {
                playerCamera.fieldOfView = baseFov;
                playerCamera.transform.localRotation = Quaternion.identity;
            }
        }

        private void HandleDamaged(float dmg, Vector3 dir, bool headshot)
        {
            cameraShakeIntensity = Mathf.Min(2.4f, cameraShakeIntensity + (headshot ? 1.5f : 0.85f));
        }

        private void Update()
        {
            if (!ControlsEnabled || (healthComponent != null && !healthComponent.IsAlive))
            {
                NormalizedMoveSpeed = 0f;
                if (weaponController != null && (healthComponent == null || healthComponent.IsAlive))
                    weaponController.UpdateIdlePose(Time.deltaTime);
                return;
            }

            float dt = Time.deltaTime;
            HandleMouseLook(dt);
            HandleMovement(dt);
            HandleWeaponAndCamera(dt);
        }

        private bool EvaluateWantAds()
        {
            if (GameSettings.ToggleAds)
            {
                if (Input.GetMouseButtonDown(1))
                    adsToggleActive = !adsToggleActive;
                if (weaponController != null && weaponController.IsReloading)
                    adsToggleActive = false;
                return adsToggleActive;
            }
            return Input.GetMouseButton(1);
        }

        private void HandleMouseLook(float dt)
        {
            float baseAdsScale = weaponController != null && weaponController.ActiveOptic == OpticType.SniperScope
                ? 0.40f
                : 0.85f;
            float adsScale = weaponController != null
                ? Mathf.Lerp(1f, baseAdsScale * GameSettings.AdsSensitivityMultiplier, weaponController.AdsBlend)
                : 1f;

            float mx = Input.GetAxisRaw("Mouse X") * mouseSensitivity * adsScale;
            float rawMy = Input.GetAxisRaw("Mouse Y") * mouseSensitivity * adsScale;
            float my = GameSettings.InvertY ? -rawMy : rawMy;
            frameLookDelta = new Vector2(mx, my);

            yaw += mx;
            pitch = Mathf.Clamp(pitch - my, -86f, 86f);

            // Smooth recoil recovery
            recoilPitchOffset = Mathf.Lerp(recoilPitchOffset, 0f, dt * 9f);
            recoilYawOffset = Mathf.Lerp(recoilYawOffset, 0f, dt * 10f);

            transform.rotation = Quaternion.Euler(0f, yaw + recoilYawOffset, 0f);
        }

        private void HandleMovement(float dt)
        {
            if (slideCooldownTimer > 0f) slideCooldownTimer -= dt;

            bool grounded = cc.isGrounded;
            if (grounded && !wasGrounded && velocity.y < -4f)
            {
                landingDip = Mathf.Clamp(-velocity.y * 0.015f, 0.04f, 0.16f);
                if (GameAudio.Instance != null) GameAudio.Instance.PlayLanding(transform.position, true);
                stepDistanceAccum = 0f;
            }
            wasGrounded = grounded;

            float inputX = Input.GetAxisRaw("Horizontal");
            float inputZ = Input.GetAxisRaw("Vertical");
            Vector3 wishDir = (transform.right * inputX + transform.forward * inputZ);
            if (wishDir.sqrMagnitude > 1f) wishDir.Normalize();

            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;
            float weaponMoveMult = weaponController != null && weaponController.CurrentWeapon != null
                ? weaponController.CurrentWeapon.moveSpeedMultiplier
                : 1f;
            float speedMult = mods.moveSpeedMultiplier * weaponMoveMult;

            bool wantAds = EvaluateWantAds();
            bool sprintPressedFresh = Input.GetKeyDown(KeyCode.LeftShift) && inputZ > 0.2f && !wantAds && !IsSliding;
            if (sprintPressedFresh)
            {
                adsToggleActive = false;
                crouchToggleActive = false; // Fresh Shift press stands up into sprint without breaking C->C slide-cancel
            }
            bool wantSprint = Input.GetKey(KeyCode.LeftShift) && inputZ > 0.2f && !wantAds && !IsSliding && !crouchToggleActive;
            if (wantSprint) adsToggleActive = false;

            bool cDown = Input.GetKeyDown(KeyCode.C);
            bool ctrlDown = Input.GetKeyDown(KeyCode.LeftControl);
            bool crouchPressed = cDown || ctrlDown;
            bool ctrlHeld = Input.GetKey(KeyCode.LeftControl);

            // Trigger tactical slide when pressing crouch during sprint
            bool startedSlide = false;
            if (crouchPressed && grounded && IsSprinting && slideCooldownTimer <= 0f && !IsSliding)
            {
                slideTimer = slideDuration;
                slideCooldownTimer = slideDuration + slideCooldown;
                slideDirection = wishDir.sqrMagnitude > 0.05f ? wishDir : transform.forward;
                IsSprinting = false;
                IsCrouching = true;
                crouchToggleActive = false;
                startedSlide = true;

                if (GameAudio.Instance != null) GameAudio.Instance.PlaySlide();
                if (weaponController != null) weaponController.NotifySlideStarted();
            }
            else if (cDown && IsSliding)
            {
                // Press C during slide -> slide-cancel into crouched stance (true CoD C->C->Space combo!)
                slideTimer = 0f;
                IsCrouching = true;
                crouchToggleActive = true;
            }
            else if (cDown && !IsSliding)
            {
                crouchToggleActive = !crouchToggleActive;
            }

            if (IsSliding)
            {
                slideTimer -= dt;
                float slideProgress = 1f - Mathf.Clamp01(slideTimer / slideDuration);
                float curSlideSpeed = Mathf.Lerp(slideInitialSpeed, crouchSpeed * 1.25f, Ease.OutCubic(slideProgress)) * speedMult;
                horizontalVel = slideDirection * curSlideSpeed;

                // Jump-cancel slide for crisp CoD movement
                if (Input.GetButtonDown("Jump") && grounded)
                {
                    slideTimer = 0f;
                    IsCrouching = false;
                    crouchToggleActive = false;
                    velocity.y = Mathf.Sqrt((jumpHeight * mods.jumpHeightMultiplier) * -2f * gravity);
                }
            }
            else if (!startedSlide)
            {
                IsCrouching = crouchToggleActive || ctrlHeld;
                IsSprinting = wantSprint && !IsCrouching;

                float targetSpeed = IsCrouching ? crouchSpeed : (IsSprinting ? sprintSpeed : walkSpeed);
                targetSpeed *= speedMult;

                if (weaponController != null && weaponController.AdsBlend > 0.05f)
                    targetSpeed *= Mathf.Lerp(1f, adsMoveMultiplier, weaponController.AdsBlend);

                Vector3 targetHoriz = wishDir * targetSpeed;
                float accel = grounded ? 18f : 6.5f;
                horizontalVel = Vector3.Lerp(horizontalVel, targetHoriz, dt * accel);

                if (grounded && Input.GetButtonDown("Jump"))
                {
                    if (IsCrouching)
                    {
                        // Stand up cleanly from crouch without jumping
                        IsCrouching = false;
                        crouchToggleActive = false;
                    }
                    else
                    {
                        velocity.y = Mathf.Sqrt((jumpHeight * mods.jumpHeightMultiplier) * -2f * gravity);
                    }
                }
            }

            if (grounded && velocity.y < 0f)
                velocity.y = -2.5f;
            else
                velocity.y += gravity * dt;

            Vector3 motion = (horizontalVel + Vector3.up * velocity.y) * dt;
            cc.Move(motion);

            // Cadence-driven studio footsteps (silent while sliding or airborne)
            if (grounded && !IsSliding && horizontalVel.magnitude > 0.6f)
            {
                stepDistanceAccum += horizontalVel.magnitude * dt;
                float stride = IsSprinting ? 2.55f : (IsCrouching ? 1.85f : 2.15f);
                if (stepDistanceAccum >= stride)
                {
                    stepDistanceAccum -= stride;
                    if (GameAudio.Instance != null)
                        GameAudio.Instance.PlayFootstep(transform.position, IsSprinting, true, IsCrouching);
                }
            }
            else if (!grounded)
            {
                stepDistanceAccum = 0f;
            }

            NormalizedMoveSpeed = Mathf.Clamp01(horizontalVel.magnitude / (sprintSpeed * speedMult));

            // Smooth capsule height & camera pivot crouch/slide transition
            float desiredHeight = (IsCrouching || IsSliding) ? CrouchHeight : StandingHeight;
            cc.height = Mathf.Lerp(cc.height, desiredHeight, dt * 14f);
            cc.center = new Vector3(0f, cc.height * 0.5f, 0f);

            landingDip = Mathf.Lerp(landingDip, 0f, dt * 12f);
            float desiredCamY = ((IsCrouching || IsSliding) ? CrouchCamY : StandingCamY) - landingDip;
            if (cameraPivot != null)
            {
                Vector3 p = cameraPivot.localPosition;
                p.y = Mathf.Lerp(p.y, desiredCamY, dt * 15f);
                cameraPivot.localPosition = p;
            }
        }

        private void HandleWeaponAndCamera(float dt)
        {
            if (Input.GetKeyDown(KeyCode.R) && weaponController != null)
                weaponController.StartReload();

            bool wantFire = Input.GetMouseButton(0);
            bool wantAds = GameSettings.ToggleAds ? adsToggleActive : Input.GetMouseButton(1);
            bool wantHoldBreath = Input.GetKey(KeyCode.LeftShift) && wantAds;

            if (weaponController != null && playerCamera != null)
            {
                weaponController.TickWeapon(
                    dt,
                    wantFire,
                    wantAds,
                    wantHoldBreath,
                    IsSprinting,
                    IsSliding,
                    NormalizedMoveSpeed,
                    frameLookDelta,
                    playerCamera.transform.position,
                    playerCamera.transform.forward,
                    out Vector2 recoilKick);

                if (recoilKick.sqrMagnitude > 0f)
                {
                    recoilYawOffset += recoilKick.x;
                    recoilPitchOffset = Mathf.Min(12f, recoilPitchOffset + recoilKick.y);
                    cameraShakeIntensity = Mathf.Min(1.2f, cameraShakeIntensity + recoilKick.y * 0.14f);
                }
            }

            // Camera FOV (Hip / Sprint / Slide / ADS)
            if (playerCamera != null)
            {
                float targetFov = baseFov;
                if (IsSliding) targetFov += slideFovBonus;
                else if (IsSprinting) targetFov += sprintFovBonus;

                if (weaponController != null && weaponController.CurrentWeapon != null)
                {
                    // Keep ADS zoom proportional to chosen Gunsmith optic & player FOV
                    float scaledAdsFov = Mathf.Min(weaponController.EffectiveAdsFov, baseFov * 0.85f);
                    targetFov = Mathf.Lerp(targetFov, scaledAdsFov, weaponController.AdsBlend);
                }

                playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, targetFov, dt * 14f);

                // Camera roll (strafe lean + slide bank) + micro screen shake
                float strafeInput = Input.GetAxisRaw("Horizontal");
                float targetRoll = IsSliding ? -5.5f : (-strafeInput * 1.4f * (1f - (weaponController != null ? weaponController.AdsBlend : 0f)));
                cameraRoll = Mathf.Lerp(cameraRoll, targetRoll, dt * 10f);

                cameraShakeIntensity = Mathf.Lerp(cameraShakeIntensity, 0f, dt * 14f);
                float shakeX = (Mathf.PerlinNoise(Time.time * 45f, 1.3f) - 0.5f) * cameraShakeIntensity * 1.4f;
                float shakeY = (Mathf.PerlinNoise(2.7f, Time.time * 45f) - 0.5f) * cameraShakeIntensity * 1.4f;

                float finalPitch = Mathf.Clamp(pitch - recoilPitchOffset + shakeX, -88f, 88f);
                playerCamera.transform.localRotation = Quaternion.Euler(finalPitch, shakeY, cameraRoll);
            }
        }
    }
}
