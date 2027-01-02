using System;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Prediction;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using FishNet.Utility.Template;
using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Match;

namespace AugmentedFPS.Networking
{
    /// <summary>
    /// FishNet v4 Client-Side Predicted (Prediction v2) + Lag-Compensated 1v1 FPS Player.
    /// Owns local 1st-person camera/ViewModel/ADS/recoil while syncing movement at 60Hz ticks
    /// with [Replicate]/[Reconcile] and validating every shot authoritatively on the Server
    /// using LagCompensationHistory + BallisticsEngine (full Ricochet, Piercing, Multishot, Vampiric).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(HealthComponent))]
    [RequireComponent(typeof(AugmentLoadout))]
    [RequireComponent(typeof(WeaponController))]
    [RequireComponent(typeof(LagCompensationHistory))]
    public class NetworkPlayerController : TickNetworkBehaviour
    {
        public static NetworkPlayerController LocalPlayer { get; private set; }

        public struct MoveReplicateData : IReplicateData
        {
            public Vector2 MoveInput;
            public float Yaw;
            public float Pitch;
            public bool Sprint;
            public bool Ads;
            public bool Crouch;
            public bool Jump;
            public bool Slide;
            private uint _tick;

            public void Dispose() { }
            public uint GetTick() => _tick;
            public void SetTick(uint value) => _tick = value;
        }

        public struct MoveReconcileData : IReconcileData
        {
            public Vector3 Position;
            public float VerticalVel;
            public bool IsSliding;
            public float SlideTimer;
            public float SlideCooldown;
            public Vector3 SlideDir;
            private uint _tick;

            public void Dispose() { }
            public uint GetTick() => _tick;
            public void SetTick(uint value) => _tick = value;
        }

        [Header("Rig References")]
        public Camera playerCamera;
        public AudioListener playerAudioListener;
        public Transform cameraPivot;
        public Transform viewModelMount;
        public GameObject thirdPersonVisuals;
        public TacticalCharacterAnimator characterAnimator;
        public Transform remoteMuzzlePoint;

        [Header("Components")]
        public CharacterController cc;
        public HealthComponent healthComponent;
        public AugmentLoadout augmentLoadout;
        public WeaponController weaponController;
        public LagCompensationHistory lagHistory;

        [Header("Movement Tuning (Matches Offline CoD FPSMotor)")]
        public float walkSpeed = 6.2f;
        public float sprintSpeed = 9.0f;
        public float crouchSpeed = 3.6f;
        public float adsMoveMultiplier = 0.62f;
        public float jumpHeight = 1.35f;
        public float gravity = -24f;
        public float slideInitialSpeed = 13.8f;
        public float slideDuration = 0.62f;
        public float slideCooldown = 0.45f;

        // FishNet v4 SyncVars
        public readonly SyncVar<int> PlayerSlot = new SyncVar<int>();
        public readonly SyncVar<string> SteamName = new SyncVar<string>("PLAYER");
        public readonly SyncVar<float> SyncedHealth = new SyncVar<float>(200f);
        public readonly SyncVar<int> WeaponIndex = new SyncVar<int>(0);
        public readonly SyncVar<int> OpticIndex = new SyncVar<int>(1);
        public readonly SyncVar<bool> ControlsEnabled = new SyncVar<bool>(false);

        public event Action<bool, bool> OnLocalHitConfirm; // (headshot, killed)
        public event Action<float, bool> OnLocalDamaged;   // (damage, headshot)

        public float NormalizedMoveSpeed { get; private set; }
        public bool IsSliding => simSlideTimer > 0f;

        // Predicted simulation state
        private float simVerticalVel;
        private float simSlideTimer;
        private float simSlideCooldown;
        private Vector3 simSlideDir;
        private bool simIsCrouching;
        private bool simIsSprinting;

        // One-time inputs accumulated between ticks
        private bool queuedJump;
        private bool queuedSlide;
        private bool adsToggleActive;
        private bool crouchToggleActive;

        // Local 1st-person look & camera feel
        private float localYaw;
        private float localPitch;
        private float recoilPitchOffset;
        private float recoilYawOffset;
        private float cameraRoll;
        private float cameraShake;
        private Vector2 frameLookDelta;
        private float stepAccum;
        private float hitFlashTimer;

        // Remote visual interpolation (for non-owner observers, e.g. Client watching Host)
        private float remotePitch;
        private Vector3 remoteTargetPos;
        private float remoteTargetYaw;
        private bool hasRemotePose;
        private bool remoteCrouched;
        private bool remoteSliding;
        private float remoteHorizSpeed;
        private bool remoteSprinting;
        private Vector3 lastVisualWorldPos;
        private Renderer[] thirdPersonRenderers;
        private Color[] originalThirdPersonColors;

        private const float StandingHeight = 1.8f;
        private const float CrouchHeight = 1.08f;
        private const float StandingCamY = 1.56f;
        private const float CrouchCamY = 0.88f;

        private void Awake()
        {
            if (cc == null) cc = GetComponent<CharacterController>();
            if (healthComponent == null) healthComponent = GetComponent<HealthComponent>();
            if (augmentLoadout == null) augmentLoadout = GetComponent<AugmentLoadout>();
            if (weaponController == null) weaponController = GetComponent<WeaponController>();
            if (lagHistory == null) lagHistory = GetComponent<LagCompensationHistory>();

            SetTickCallbacks(TickCallback.Tick | TickCallback.PostTick);

            WeaponIndex.OnChange += HandleWeaponIndexChanged;
            OpticIndex.OnChange += HandleOpticIndexChanged;
            SyncedHealth.OnChange += HandleSyncedHealthChanged;

            if (thirdPersonVisuals != null)
            {
                if (characterAnimator == null)
                    characterAnimator = thirdPersonVisuals.GetComponentInChildren<TacticalCharacterAnimator>(true);
                thirdPersonRenderers = thirdPersonVisuals.GetComponentsInChildren<Renderer>(true);
                originalThirdPersonColors = new Color[thirdPersonRenderers.Length];
                for (int i = 0; i < thirdPersonRenderers.Length; i++)
                {
                    if (thirdPersonRenderers[i].sharedMaterial != null)
                        originalThirdPersonColors[i] = thirdPersonRenderers[i].sharedMaterial.color;
                }
            }
            lastVisualWorldPos = transform.position;
        }

        private void OnDestroy()
        {
            if (LocalPlayer == this) LocalPlayer = null;
            WeaponIndex.OnChange -= HandleWeaponIndexChanged;
            OpticIndex.OnChange -= HandleOpticIndexChanged;
            SyncedHealth.OnChange -= HandleSyncedHealthChanged;
            if (weaponController != null)
                weaponController.OnNetworkShotRequested -= HandleLocalWeaponShotRequested;
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            healthComponent.SetMaxHealth(200f);
            healthComponent.ResetHealth();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            healthComponent.SetMaxHealth(200f);
            healthComponent.ResetHealth();
            SyncedHealth.Value = healthComponent.MaxHealth;
            if (NetworkDuelManager.Instance != null)
                NetworkDuelManager.Instance.RegisterServerPlayer(this);
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            if (NetworkDuelManager.Instance != null)
                NetworkDuelManager.Instance.UnregisterServerPlayer(this);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            ConfigureOwnershipRig();

            if (IsOwner)
            {
                LocalPlayer = this;
                string myName = SteamLobbyManager.Instance != null ? SteamLobbyManager.Instance.LocalSteamName : "PLAYER";
                ServerSetSteamName(myName);

                WeaponData initialWep = GetWeaponByIndex(WeaponIndex.Value);
                if (initialWep != null)
                {
                    OpticType myOptic = WeaponCustomization.GetOptic(initialWep.category);
                    ServerSetOptic((int)myOptic);
                }

                EquipWeaponLocal(WeaponIndex.Value);
                if (NetworkDuelManager.Instance != null)
                    NetworkDuelManager.Instance.NotifyLocalPlayerReady(this);
            }
            else
            {
                EquipWeaponLocal(WeaponIndex.Value);
            }
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (LocalPlayer == this) LocalPlayer = null;
        }

        private void ConfigureOwnershipRig()
        {
            bool owner = IsOwner;
            healthComponent.isPlayer = owner;

            if (playerCamera != null) playerCamera.gameObject.SetActive(owner);
            if (playerAudioListener != null) playerAudioListener.enabled = owner;
            if (thirdPersonVisuals != null) thirdPersonVisuals.SetActive(!owner);

            // Disable local player's own hitboxes so our raycasts never hit ourselves
            foreach (Hitbox hb in GetComponentsInChildren<Hitbox>(true))
                hb.gameObject.SetActive(!owner);

            // Non-owner client observer (e.g. Client watching Host) uses smooth server pose snapshots
            if (!owner && !IsServerStarted)
            {
                if (cc != null) cc.enabled = false;
                remoteTargetPos = transform.position;
                remoteTargetYaw = transform.eulerAngles.y;
                hasRemotePose = true;
            }

            if (weaponController != null)
            {
                weaponController.isLocalPlayer = owner;
                weaponController.deferBallisticsToNetwork = owner;
                weaponController.viewModelMount = owner ? viewModelMount : null;
                weaponController.worldMuzzleFallback = remoteMuzzlePoint;
                weaponController.OnNetworkShotRequested -= HandleLocalWeaponShotRequested;
                if (owner)
                    weaponController.OnNetworkShotRequested += HandleLocalWeaponShotRequested;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            UpdateRemoteHitFlash(dt);

            if (!IsOwner)
            {
                if (!IsServerStarted && hasRemotePose)
                {
                    // Smoothly interpolate Host / remote player pose on non-owner clients
                    float dist = Vector3.Distance(transform.position, remoteTargetPos);
                    if (dist > 6f)
                        transform.position = remoteTargetPos;
                    else
                        transform.position = Vector3.Lerp(transform.position, remoteTargetPos, 1f - Mathf.Exp(-24f * dt));

                    Quaternion targetRot = Quaternion.Euler(0f, remoteTargetYaw, 0f);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-24f * dt));

                    // Remote 3D spatialized footsteps
                    if (remoteHorizSpeed > 0.8f && SyncedHealth.Value > 0f)
                    {
                        stepAccum += remoteHorizSpeed * dt;
                        float stride = remoteSprinting ? 2.45f : (remoteCrouched ? 1.55f : 1.95f);
                        if (stepAccum >= stride)
                        {
                            stepAccum -= stride;
                            if (GameAudio.Instance != null)
                                GameAudio.Instance.PlayFootstep(transform.position, remoteSprinting, false, remoteCrouched);
                        }
                    }
                }

                // Drive articulated 3D Tactical Operator animations for remote opponent!
                if (characterAnimator != null)
                {
                    Vector3 estVel = dt > 0.0001f ? (transform.position - lastVisualWorldPos) / dt : Vector3.zero;
                    lastVisualWorldPos = transform.position;
                    bool slidingNow = IsServerStarted ? (simSlideTimer > 0f) : remoteSliding;
                    bool crouchedNow = IsServerStarted ? simIsCrouching : remoteCrouched;
                    bool sprintingNow = IsServerStarted ? simIsSprinting : remoteSprinting;
                    bool groundedNow = IsServerStarted ? (cc == null || cc.isGrounded) : (Mathf.Abs(estVel.y) < 1.2f);

                    characterAnimator.worldVelocity = estVel;
                    characterAnimator.isGrounded = groundedNow;
                    characterAnimator.isSliding = slidingNow;
                    characterAnimator.isCrouching = crouchedNow && !slidingNow;
                    characterAnimator.isSprinting = sprintingNow;
                    characterAnimator.aimPitch = remotePitch;
                    characterAnimator.isDead = SyncedHealth.Value <= 0f;
                }
                else if (thirdPersonVisuals != null)
                {
                    bool crouchedNow = IsServerStarted ? (simIsCrouching || simSlideTimer > 0f) : remoteCrouched;
                    Vector3 s = thirdPersonVisuals.transform.localScale;
                    s.y = Mathf.Lerp(s.y, crouchedNow ? 0.68f : 1f, dt * 14f);
                    thirdPersonVisuals.transform.localScale = s;
                }

                if (cameraPivot != null)
                    cameraPivot.localRotation = Quaternion.Euler(remotePitch, 0f, 0f);
                return;
            }

            if (!ControlsEnabled.Value || SyncedHealth.Value <= 0f)
            {
                NormalizedMoveSpeed = 0f;
                if (weaponController != null && SyncedHealth.Value > 0f)
                    weaponController.UpdateIdlePose(dt);
                return;
            }

            // Capture one-time inputs cleanly for the next 60Hz tick
            if (Input.GetKeyDown(KeyCode.Space))
            {
                if (!IsSliding && (crouchToggleActive || simIsCrouching))
                {
                    // Stand up cleanly from crouch without jumping
                    crouchToggleActive = false;
                }
                else
                {
                    queuedJump = true;
                    crouchToggleActive = false;
                }
            }
            if (Input.GetKeyDown(KeyCode.LeftShift) && Input.GetAxisRaw("Vertical") > 0.2f && !EvaluateWantAds() && !IsSliding)
            {
                crouchToggleActive = false;
            }
            if (Input.GetKeyDown(KeyCode.C))
            {
                if (IsSliding)
                {
                    // Press C during slide -> slide-cancel into crouched stance (true CoD C->C->Space combo!)
                    queuedSlide = true;
                    crouchToggleActive = true;
                }
                else if (simIsSprinting && cc.isGrounded && simSlideCooldown <= 0f)
                {
                    queuedSlide = true;
                    crouchToggleActive = false;
                }
                else
                {
                    crouchToggleActive = !crouchToggleActive;
                }
            }
            if (Input.GetKeyDown(KeyCode.LeftControl))
            {
                queuedSlide = true;
            }

            HandleOwnerLookAndWeapon(dt);
        }

        private void HandleOwnerLookAndWeapon(float dt)
        {
            float baseAdsScale = weaponController != null && weaponController.ActiveOptic == OpticType.SniperScope ? 0.40f : 0.85f;
            float adsScale = weaponController != null
                ? Mathf.Lerp(1f, baseAdsScale * GameSettings.AdsSensitivityMultiplier, weaponController.AdsBlend)
                : 1f;

            float mx = Input.GetAxisRaw("Mouse X") * GameSettings.MouseSensitivity * adsScale;
            float rawMy = Input.GetAxisRaw("Mouse Y") * GameSettings.MouseSensitivity * adsScale;
            float my = GameSettings.InvertY ? -rawMy : rawMy;
            frameLookDelta = new Vector2(mx, my);

            localYaw += mx;
            localPitch = Mathf.Clamp(localPitch - my, -86f, 86f);

            recoilPitchOffset = Mathf.Lerp(recoilPitchOffset, 0f, dt * 9f);
            recoilYawOffset = Mathf.Lerp(recoilYawOffset, 0f, dt * 10f);

            transform.rotation = Quaternion.Euler(0f, localYaw + recoilYawOffset, 0f);

            bool wantAds = EvaluateWantAds();
            bool wantFire = Input.GetMouseButton(0);
            bool wantReload = Input.GetKeyDown(KeyCode.R);
            bool wantHoldBreath = Input.GetKey(KeyCode.LeftShift) && wantAds;

            // Smooth camera height, roll, shake & FOV
            float targetCamY = (simIsCrouching || IsSliding) ? CrouchCamY : StandingCamY;
            if (cameraPivot != null)
            {
                Vector3 p = cameraPivot.localPosition;
                p.y = Mathf.Lerp(p.y, targetCamY, dt * 14f);
                cameraPivot.localPosition = p;
                float effectivePitch = Mathf.Clamp(localPitch - recoilPitchOffset, -89f, 89f);
                cameraPivot.localRotation = Quaternion.Euler(effectivePitch, 0f, 0f);
            }

            float targetRoll = IsSliding ? -4.5f : -Input.GetAxisRaw("Horizontal") * 1.1f * (1f - (weaponController != null ? weaponController.AdsBlend : 0f));
            cameraRoll = Mathf.Lerp(cameraRoll, targetRoll, dt * 10f);
            cameraShake = Mathf.Max(0f, cameraShake - dt * 5.5f);
            float shakeX = (Mathf.PerlinNoise(Time.time * 40f, 0f) - 0.5f) * cameraShake;
            float shakeY = (Mathf.PerlinNoise(0f, Time.time * 40f) - 0.5f) * cameraShake;

            if (playerCamera != null)
            {
                playerCamera.transform.localRotation = Quaternion.Euler(shakeX, shakeY, cameraRoll);
                float adsTargetFov = weaponController != null ? weaponController.EffectiveAdsFov : 54f;
                float moveFov = GameSettings.FieldOfView + (IsSliding ? 9f : (simIsSprinting ? 6f : 0f));
                float desiredFov = Mathf.Lerp(moveFov, adsTargetFov, weaponController != null ? weaponController.AdsBlend : 0f);
                playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, desiredFov, dt * 14f);
            }

            if (weaponController != null && playerCamera != null)
            {
                if (wantReload) weaponController.StartReload();
                weaponController.TickWeapon(
                    dt,
                    wantFire,
                    wantAds,
                    wantHoldBreath,
                    simIsSprinting,
                    IsSliding,
                    NormalizedMoveSpeed,
                    frameLookDelta,
                    playerCamera.transform.position,
                    playerCamera.transform.forward,
                    out Vector2 recoilKick);

                if (recoilKick.sqrMagnitude > 0.0001f)
                {
                    recoilPitchOffset = Mathf.Min(12f, recoilPitchOffset + recoilKick.y);
                    recoilYawOffset = Mathf.Clamp(recoilYawOffset + recoilKick.x, -4f, 4f);
                    cameraShake = Mathf.Min(1.6f, cameraShake + recoilKick.y * 0.14f);
                }
            }
        }

        private bool EvaluateWantAds()
        {
            if (GameSettings.ToggleAds)
            {
                if (Input.GetMouseButtonDown(1)) adsToggleActive = !adsToggleActive;
                if (weaponController != null && weaponController.IsReloading) adsToggleActive = false;
                return adsToggleActive;
            }
            return Input.GetMouseButton(1);
        }

        // ------------------------------------------------------------------
        // FISHNET v4 TICK PREDICTION v2 ([Replicate] + [Reconcile])
        // ------------------------------------------------------------------
        protected override void TimeManager_OnTick()
        {
            // Non-owner clients receive smooth authoritative server poses via ObserversSyncRemotePose
            if (!IsOwner && !IsServerStarted) return;

            PerformReplicate(BuildMoveInput());

            if (IsServerStarted)
            {
                if (lagHistory != null)
                    lagHistory.RecordTick(TimeManager.LocalTick);

                // Broadcast authoritative pose to non-owner clients (fixes Host frozen on Client!)
                ObserversSyncRemotePose(
                    transform.position,
                    transform.eulerAngles.y,
                    IsOwner ? localPitch : remotePitch,
                    simIsCrouching,
                    simSlideTimer > 0f,
                    NormalizedMoveSpeed * sprintSpeed,
                    simIsSprinting,
                    Channel.Unreliable);
            }
        }

        protected override void TimeManager_OnPostTick()
        {
            if (!IsOwner && !IsServerStarted) return;
            CreateReconcile();
        }

        [ObserversRpc(ExcludeOwner = true, ExcludeServer = true)]
        private void ObserversSyncRemotePose(
            Vector3 pos,
            float yaw,
            float pitch,
            bool crouched,
            bool sliding,
            float horizSpeed,
            bool sprinting,
            Channel channel = Channel.Unreliable)
        {
            remoteTargetPos = pos;
            remoteTargetYaw = yaw;
            remotePitch = pitch;
            remoteCrouched = crouched;
            remoteSliding = sliding;
            remoteHorizSpeed = horizSpeed;
            remoteSprinting = sprinting;
            hasRemotePose = true;
        }

        private MoveReplicateData BuildMoveInput()
        {
            if (!IsOwner) return default;

            bool canMove = ControlsEnabled.Value && SyncedHealth.Value > 0f;
            MoveReplicateData data = new MoveReplicateData
            {
                MoveInput = canMove ? new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")) : Vector2.zero,
                Yaw = localYaw,
                Pitch = localPitch,
                Sprint = canMove && Input.GetKey(KeyCode.LeftShift),
                Ads = canMove && EvaluateWantAds(),
                Crouch = canMove && (crouchToggleActive || Input.GetKey(KeyCode.LeftControl)),
                Jump = canMove && queuedJump,
                Slide = canMove && queuedSlide
            };

            queuedJump = false;
            queuedSlide = false;
            return data;
        }

        public override void CreateReconcile()
        {
            MoveReconcileData rd = new MoveReconcileData
            {
                Position = transform.position,
                VerticalVel = simVerticalVel,
                IsSliding = simSlideTimer > 0f,
                SlideTimer = simSlideTimer,
                SlideCooldown = simSlideCooldown,
                SlideDir = simSlideDir
            };
            PerformReconcile(rd);
        }

        [Replicate]
        private void PerformReplicate(MoveReplicateData rd, ReplicateState state = ReplicateState.Invalid, Channel channel = Channel.Unreliable)
        {
            float dt = (float)TimeManager.TickDelta;

            if (!IsOwner)
            {
                transform.rotation = Quaternion.Euler(0f, rd.Yaw, 0f);
                remotePitch = rd.Pitch;
            }

            if (!ControlsEnabled.Value || SyncedHealth.Value <= 0f)
            {
                if (cc.enabled) cc.Move(new Vector3(0f, -2f, 0f) * dt);
                return;
            }

            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;
            float weaponMoveMult = weaponController != null && weaponController.CurrentWeapon != null
                ? weaponController.CurrentWeapon.moveSpeedMultiplier
                : 1f;
            float totalSpeedMult = mods.moveSpeedMultiplier * weaponMoveMult;

            Quaternion yawRot = Quaternion.Euler(0f, rd.Yaw, 0f);
            Vector3 forward = yawRot * Vector3.forward;
            Vector3 right = yawRot * Vector3.right;
            Vector3 wishDir = (right * rd.MoveInput.x + forward * rd.MoveInput.y);
            if (wishDir.sqrMagnitude > 1f) wishDir.Normalize();

            simSlideCooldown = Mathf.Max(0f, simSlideCooldown - dt);
            bool grounded = cc.isGrounded;

            if (rd.Slide && simSlideTimer > 0f)
            {
                // Slide-cancel on pressing C during slide -> remain crouched
                simSlideTimer = 0f;
                simIsCrouching = true;
            }
            else if (rd.Slide && grounded && simSlideTimer <= 0f && simSlideCooldown <= 0f && rd.Sprint && wishDir.sqrMagnitude > 0.2f)
            {
                simSlideTimer = slideDuration;
                simSlideCooldown = slideDuration + slideCooldown;
                simSlideDir = wishDir.normalized;
                if (IsOwner && state.ContainsTicked())
                {
                    if (weaponController != null) weaponController.NotifySlideStarted();
                    if (GameAudio.Instance != null) GameAudio.Instance.PlaySlide();
                }
            }

            if (rd.Jump && grounded)
            {
                simSlideTimer = 0f;
                simVerticalVel = Mathf.Sqrt((jumpHeight * mods.jumpHeightMultiplier) * -2f * gravity);
            }

            Vector3 horizMove;
            if (simSlideTimer > 0f)
            {
                simSlideTimer -= dt;
                float t = Mathf.Clamp01(simSlideTimer / slideDuration);
                float currentSlideSpeed = Mathf.Lerp(walkSpeed * 0.7f, slideInitialSpeed * totalSpeedMult, t);
                horizMove = simSlideDir * currentSlideSpeed;
                simIsSprinting = false;
                simIsCrouching = true;
            }
            else
            {
                simIsCrouching = rd.Crouch;
                simIsSprinting = rd.Sprint && !rd.Ads && !simIsCrouching && rd.MoveInput.y > 0.25f;
                float targetSpeed = walkSpeed;
                if (simIsSprinting) targetSpeed = sprintSpeed;
                else if (simIsCrouching) targetSpeed = crouchSpeed;
                if (rd.Ads) targetSpeed *= adsMoveMultiplier;
                targetSpeed *= totalSpeedMult;
                horizMove = wishDir * targetSpeed;
            }

            float targetHeight = (simIsCrouching || simSlideTimer > 0f) ? CrouchHeight : StandingHeight;
            cc.height = targetHeight;
            cc.center = new Vector3(0f, targetHeight * 0.5f, 0f);

            if (grounded && simVerticalVel < 0f) simVerticalVel = -2f;
            else simVerticalVel += gravity * dt;

            if (cc.enabled)
                cc.Move((horizMove + Vector3.up * simVerticalVel) * dt);

            float horizSpeed = horizMove.magnitude;
            NormalizedMoveSpeed = Mathf.Clamp01(horizSpeed / Mathf.Max(0.1f, sprintSpeed));

            // Footsteps on non-replay ticks only
            if (state.ContainsTicked() && grounded && simSlideTimer <= 0f && horizSpeed > 0.8f)
            {
                stepAccum += horizSpeed * dt;
                float stride = simIsSprinting ? 2.45f : (simIsCrouching ? 1.55f : 1.95f);
                if (stepAccum >= stride)
                {
                    stepAccum -= stride;
                    if (GameAudio.Instance != null)
                        GameAudio.Instance.PlayFootstep(transform.position, simIsSprinting, IsOwner);
                }
            }
        }

        [Reconcile]
        private void PerformReconcile(MoveReconcileData rd, Channel channel = Channel.Unreliable)
        {
            simVerticalVel = rd.VerticalVel;
            simSlideTimer = rd.SlideTimer;
            simSlideCooldown = rd.SlideCooldown;
            simSlideDir = rd.SlideDir;

            cc.enabled = false;
            transform.position = rd.Position;
            cc.enabled = true;
        }

        // ------------------------------------------------------------------
        // SERVER-AUTHORITATIVE LAG-COMPENSATED SHOOTING
        // ------------------------------------------------------------------
        private void HandleLocalWeaponShotRequested(Vector3 rayOrigin, Vector3 visualMuzzle, Vector3 aimDir, float spreadDeg)
        {
            if (!IsOwner) return;
            uint shotTick = TimeManager != null ? TimeManager.LocalTick : 0u;
            ServerFireShot(rayOrigin, visualMuzzle, aimDir, spreadDeg, shotTick);
        }

        [ServerRpc]
        private void ServerFireShot(Vector3 rayOrigin, Vector3 visualMuzzle, Vector3 aimDir, float spreadDeg, uint shotTick)
        {
            if (!ControlsEnabled.Value || healthComponent == null || !healthComponent.IsAlive) return;
            WeaponData weapon = GetWeaponByIndex(WeaponIndex.Value);
            if (weapon == null) return;

            // Clamp origin near player's eye position to prevent teleport-shoot exploits
            Vector3 expectedEye = transform.position + Vector3.up * 1.45f;
            if (Vector3.Distance(rayOrigin, expectedEye) > 2.2f)
                rayOrigin = expectedEye;

            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;

            ShotReport report;
            LagCompensationHistory.RollbackAllExcept(lagHistory, shotTick);
            try
            {
                report = BallisticsEngine.FireWeapon(
                    healthComponent,
                    weapon,
                    mods,
                    rayOrigin,
                    visualMuzzle,
                    aimDir.normalized,
                    spreadDeg,
                    isLocalPlayer: false);
            }
            finally
            {
                LagCompensationHistory.RestoreAll();
            }

            // Broadcast remote gunshot audio & muzzle flash to opponent
            ObserversPlayRemoteShot(visualMuzzle, aimDir.normalized, (int)weapon.category);

            // Sync shooter health (in case Vampiric lifesteal healed the shooter)
            SyncedHealth.Value = healthComponent.CurrentHealth;

            // Sync all players' health & detect kill
            if (NetworkDuelManager.Instance != null)
                NetworkDuelManager.Instance.ServerSyncAllPlayersHealthAndCheckDeath(PlayerSlot.Value);

            if (report.hitTarget)
            {
                TargetNotifyHitmarker(Owner, report.headshot, report.killedTarget);
            }
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversPlayRemoteShot(Vector3 muzzlePos, Vector3 dir, int categoryInt)
        {
            if (characterAnimator != null)
                characterAnimator.TriggerFireKick(1f);

            if (GameAudio.Instance != null)
                GameAudio.Instance.PlayGunshot((WeaponCategory)categoryInt, muzzlePos, isLocalPlayer: false);

            if (CombatVfxLibrary.Instance != null)
            {
                Vector3 spawnPos = remoteMuzzlePoint != null ? remoteMuzzlePoint.position : muzzlePos;
                CombatVfxLibrary.Instance.SpawnWorldMuzzleFlash(spawnPos, dir, 0.45f);
            }
        }

        [TargetRpc]
        private void TargetNotifyHitmarker(NetworkConnection target, bool headshot, bool killed)
        {
            if (GameAudio.Instance != null)
                GameAudio.Instance.PlayHitmarker(headshot, killed);
            OnLocalHitConfirm?.Invoke(headshot, killed);
        }

        // ------------------------------------------------------------------
        // SERVER / RPC LOADOUT, TELEPORT & HEALTH SYNC
        // ------------------------------------------------------------------
        [ServerRpc]
        private void ServerSetSteamName(string nameVal)
        {
            string clean = string.IsNullOrWhiteSpace(nameVal) ? $"PLAYER {PlayerSlot.Value + 1}" : nameVal.Trim();
            if (clean.Length > 18) clean = clean.Substring(0, 18);
            SteamName.Value = clean;
            if (NetworkDuelManager.Instance != null)
                NetworkDuelManager.Instance.ServerRefreshPlayerNames();
        }

        [ServerRpc]
        public void ServerSelectWeapon(int idx)
        {
            if (RoundManager.Instance == null || idx < 0 || idx >= RoundManager.Instance.allWeapons.Count) return;
            WeaponIndex.Value = idx;
            WeaponData w = RoundManager.Instance.allWeapons[idx];
            if (weaponController != null) weaponController.EquipWeapon(w);
        }

        [ServerRpc]
        public void ServerSetOptic(int opticInt)
        {
            OpticIndex.Value = opticInt;
        }

        [Server]
        public void ServerResetForRound(Vector3 spawnPos, Quaternion spawnRot)
        {
            float bonusHp = augmentLoadout != null ? augmentLoadout.Modifiers.bonusMaxHealth : 0f;
            healthComponent.SetMaxHealth(200f + bonusHp);
            healthComponent.ResetHealth();
            SyncedHealth.Value = healthComponent.MaxHealth;
            if (lagHistory != null) lagHistory.ClearHistory();

            ApplyTeleportLocal(spawnPos, spawnRot);
            ObserversTeleportForRound(spawnPos, spawnRot);
        }

        [ObserversRpc]
        private void ObserversTeleportForRound(Vector3 spawnPos, Quaternion spawnRot)
        {
            ApplyTeleportLocal(spawnPos, spawnRot);
            if (weaponController != null) weaponController.ResetForRound();
            if (thirdPersonVisuals != null && !IsOwner) thirdPersonVisuals.SetActive(true);
        }

        private void ApplyTeleportLocal(Vector3 spawnPos, Quaternion spawnRot)
        {
            bool shouldEnableCc = IsOwner || IsServerStarted;
            if (cc != null) cc.enabled = false;
            transform.position = spawnPos;
            transform.rotation = Quaternion.Euler(0f, spawnRot.eulerAngles.y, 0f);
            if (cc != null)
            {
                cc.height = StandingHeight;
                cc.center = new Vector3(0f, StandingHeight * 0.5f, 0f);
                cc.enabled = shouldEnableCc;
            }

            remoteTargetPos = spawnPos;
            remoteTargetYaw = spawnRot.eulerAngles.y;
            lastVisualWorldPos = spawnPos;
            remoteCrouched = false;
            remoteSliding = false;
            remoteHorizSpeed = 0f;
            remoteSprinting = false;
            hasRemotePose = true;
            if (characterAnimator != null) characterAnimator.ResetPose();

            localYaw = spawnRot.eulerAngles.y;
            localPitch = 0f;
            recoilPitchOffset = 0f;
            recoilYawOffset = 0f;
            simVerticalVel = 0f;
            simSlideTimer = 0f;
            simSlideCooldown = 0f;
            simIsCrouching = false;
            simIsSprinting = false;
            adsToggleActive = false;
            crouchToggleActive = false;
            queuedJump = false;
            queuedSlide = false;
        }

        [ObserversRpc]
        public void ObserversSyncAugments(int[] augmentIndices)
        {
            if (augmentLoadout == null || RoundManager.Instance == null) return;
            augmentLoadout.ClearAll();
            if (augmentIndices == null) return;
            for (int i = 0; i < augmentIndices.Length; i++)
            {
                int idx = augmentIndices[i];
                if (idx >= 0 && idx < RoundManager.Instance.allAugments.Count)
                    augmentLoadout.AddAugment(RoundManager.Instance.allAugments[idx]);
            }
        }

        private void HandleWeaponIndexChanged(int prev, int next, bool asServer)
        {
            EquipWeaponLocal(next);
        }

        private void HandleOpticIndexChanged(int prev, int next, bool asServer)
        {
            if (IsOwner)
                EquipWeaponLocal(WeaponIndex.Value);
        }

        private void HandleSyncedHealthChanged(float prev, float next, bool asServer)
        {
            if (next < prev)
            {
                float dmg = prev - next;
                if (IsOwner)
                {
                    cameraShake = Mathf.Min(2.4f, cameraShake + 0.9f);
                    OnLocalDamaged?.Invoke(dmg, dmg >= 45f);
                }
                else
                {
                    hitFlashTimer = 0.12f;
                    if (characterAnimator != null) characterAnimator.TriggerHitFlash(0.12f);
                }
            }

            if (!IsOwner)
            {
                if (characterAnimator != null)
                    characterAnimator.isDead = next <= 0f;
                else if (thirdPersonVisuals != null)
                    thirdPersonVisuals.SetActive(next > 0f);
            }
        }

        private void EquipWeaponLocal(int idx)
        {
            WeaponData w = GetWeaponByIndex(idx);
            if (w != null && weaponController != null)
            {
                if (IsOwner)
                {
                    OpticType myOpt = WeaponCustomization.GetOptic(w.category);
                    if ((int)myOpt != OpticIndex.Value && IsClientStarted)
                        ServerSetOptic((int)myOpt);
                }
                weaponController.EquipWeapon(w);
                if (!IsOwner && characterAnimator != null)
                {
                    Transform mz = characterAnimator.SetEquippedWeapon(w);
                    if (mz != null)
                    {
                        remoteMuzzlePoint = mz;
                        weaponController.worldMuzzleFallback = mz;
                    }
                }
            }
        }

        private static WeaponData GetWeaponByIndex(int idx)
        {
            if (RoundManager.Instance == null || RoundManager.Instance.allWeapons == null || RoundManager.Instance.allWeapons.Count == 0)
                return null;
            return RoundManager.Instance.allWeapons[Mathf.Clamp(idx, 0, RoundManager.Instance.allWeapons.Count - 1)];
        }

        private void UpdateRemoteHitFlash(float dt)
        {
            if (IsOwner || characterAnimator != null || thirdPersonRenderers == null) return;
            if (hitFlashTimer > 0f)
            {
                hitFlashTimer -= dt;
                bool flash = hitFlashTimer > 0f;
                for (int i = 0; i < thirdPersonRenderers.Length; i++)
                {
                    if (thirdPersonRenderers[i] != null && thirdPersonRenderers[i].material != null)
                        thirdPersonRenderers[i].material.color = flash ? Color.white : originalThirdPersonColors[i];
                }
            }
        }
    }
}
