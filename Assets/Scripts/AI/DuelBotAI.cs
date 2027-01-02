using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;

namespace AugmentedFPS.AI
{
    /// <summary>
    /// Tactical 1v1 Killhouse Bot sharing the exact same WeaponController, HealthComponent,
    /// and AugmentLoadout as the player so multiplayer conversion stays clean.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class DuelBotAI : MonoBehaviour
    {
        [Header("References")]
        public Transform targetPlayer;
        public Transform eyePoint;
        public Transform visualRoot;
        public TacticalCharacterAnimator characterAnimator;
        public WeaponController weaponController;
        public HealthComponent healthComponent;
        public AugmentLoadout augmentLoadout;
        public Transform[] tacticalWaypoints;

        [Header("Combat Tuning")]
        public float baseMoveSpeed = 5.3f;
        public float aimSpreadDegrees = 3.2f;
        public float reactionDelay = 0.24f;
        public float detectionRange = 105f;

        public bool CombatEnabled { get; set; }

        private CharacterController cc;
        private Vector3 velocity;
        private int currentWaypointIndex;
        private float strafeSign = 1f;
        private float strafeSwitchTimer;
        private float sightTimer;
        private float burstTimer;
        private float burstPauseTimer;
        private float bankShotCooldown;
        private float hitFlashTimer;
        private float botStepAccum;
        private float stuckTimer;
        private Vector3 lastStuckCheckPos;
        private Vector3 lastSeenPlayerPos;
        private bool hasLastSeen;
        private Vector3 lastFramePos;
        private float botAimPitch;
        private Renderer[] bodyRenderers;
        private Color[] originalColors;

        private void Awake()
        {
            cc = GetComponent<CharacterController>();
            if (weaponController == null) weaponController = GetComponent<WeaponController>();
            if (healthComponent == null) healthComponent = GetComponent<HealthComponent>();
            if (augmentLoadout == null) augmentLoadout = GetComponent<AugmentLoadout>();
            if (characterAnimator == null && visualRoot != null)
                characterAnimator = visualRoot.GetComponentInChildren<TacticalCharacterAnimator>(true);

            if (healthComponent != null)
                healthComponent.OnDamaged += HandleDamaged;
            if (weaponController != null)
                weaponController.OnWeaponEquipped += HandleBotWeaponEquipped;

            ApplyDifficultySettings();
            GameSettings.OnChanged += ApplyDifficultySettings;

            CacheRenderers();
            lastFramePos = transform.position;
        }

        private void OnDestroy()
        {
            if (healthComponent != null)
                healthComponent.OnDamaged -= HandleDamaged;
            if (weaponController != null)
                weaponController.OnWeaponEquipped -= HandleBotWeaponEquipped;
            GameSettings.OnChanged -= ApplyDifficultySettings;
        }

        private void HandleBotWeaponEquipped(WeaponData w)
        {
            if (characterAnimator == null) return;
            Transform mz = characterAnimator.SetEquippedWeapon(w);
            if (mz != null && weaponController != null)
                weaponController.worldMuzzleFallback = mz;
        }

        private void ApplyDifficultySettings()
        {
            switch (GameSettings.BotDifficulty)
            {
                case BotDifficulty.Easy:
                    baseMoveSpeed = 4.3f;
                    aimSpreadDegrees = 5.4f;
                    reactionDelay = 0.42f;
                    break;
                case BotDifficulty.Hard:
                    baseMoveSpeed = 6.2f;
                    aimSpreadDegrees = 1.8f;
                    reactionDelay = 0.14f;
                    break;
                default:
                    baseMoveSpeed = 5.3f;
                    aimSpreadDegrees = 3.2f;
                    reactionDelay = 0.24f;
                    break;
            }
        }

        private void CacheRenderers()
        {
            if (visualRoot == null) return;
            bodyRenderers = visualRoot.GetComponentsInChildren<Renderer>();
            originalColors = new Color[bodyRenderers.Length];
            for (int i = 0; i < bodyRenderers.Length; i++)
            {
                if (bodyRenderers[i].sharedMaterial != null)
                    originalColors[i] = bodyRenderers[i].sharedMaterial.color;
            }
        }

        public void TeleportToSpawn(Vector3 pos, Quaternion rot)
        {
            cc.enabled = false;
            transform.position = pos;
            transform.rotation = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);
            velocity = Vector3.zero;
            sightTimer = 0f;
            burstTimer = Random.Range(0.45f, 0.9f);
            burstPauseTimer = 0f;
            hasLastSeen = false;
            hitFlashTimer = 0f;
            stuckTimer = 0f;
            lastStuckCheckPos = pos;
            if (tacticalWaypoints != null && tacticalWaypoints.Length > 0)
                currentWaypointIndex = Random.Range(0, tacticalWaypoints.Length);
            cc.enabled = true;
            lastFramePos = pos;
            botAimPitch = 0f;
            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(true);
                visualRoot.localPosition = Vector3.zero;
            }
            if (characterAnimator != null)
            {
                characterAnimator.ResetPose();
                if (weaponController != null && weaponController.CurrentWeapon != null)
                    HandleBotWeaponEquipped(weaponController.CurrentWeapon);
            }
        }

        private void HandleDamaged(float dmg, Vector3 dir, bool headshot)
        {
            hitFlashTimer = 0.11f;
            if (characterAnimator != null) characterAnimator.TriggerHitFlash(0.11f);
            // React quickly when hit
            if (targetPlayer != null)
            {
                lastSeenPlayerPos = targetPlayer.position;
                hasLastSeen = true;
            }
            strafeSign = -strafeSign;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            UpdateVisualLife(dt);

            if (!CombatEnabled || healthComponent == null || !healthComponent.IsAlive || targetPlayer == null)
                return;

            HealthComponent playerHealth = targetPlayer.GetComponent<HealthComponent>();
            if (playerHealth != null && !playerHealth.IsAlive) return;

            Vector3 eyePos = eyePoint != null ? eyePoint.position : transform.position + Vector3.up * 1.45f;
            Vector3 playerTargetPos = targetPlayer.position + Vector3.up * 1.25f;
            Vector3 toPlayer = playerTargetPos - eyePos;
            float distToPlayer = toPlayer.magnitude;

            bool hasDirectLos = CheckLineOfSight(eyePos, playerTargetPos, distToPlayer);
            if (hasDirectLos)
            {
                lastSeenPlayerPos = targetPlayer.position;
                hasLastSeen = true;
                sightTimer += dt;
            }
            else
            {
                sightTimer = Mathf.Max(0f, sightTimer - dt * 2f);
            }

            // Decide movement vector
            CombatModifiers mods = augmentLoadout != null ? augmentLoadout.Modifiers : CombatModifiers.Identity;
            float weaponMoveMult = weaponController != null && weaponController.CurrentWeapon != null
                ? weaponController.CurrentWeapon.moveSpeedMultiplier
                : 1f;
            float speed = baseMoveSpeed * mods.moveSpeedMultiplier * weaponMoveMult;

            Vector3 moveDir;
            Vector3 lookTarget;

            if (hasDirectLos)
            {
                lookTarget = playerTargetPos;
                strafeSwitchTimer -= dt;
                if (strafeSwitchTimer <= 0f)
                {
                    strafeSign = Random.value > 0.5f ? 1f : -1f;
                    strafeSwitchTimer = Random.Range(0.75f, 1.6f);
                }

                Vector3 flatToPlayer = new Vector3(toPlayer.x, 0f, toPlayer.z).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, flatToPlayer);

                float preferredDist = GetPreferredDistance();
                float forwardBias = 0f;
                if (weaponController != null && weaponController.IsReloading)
                    forwardBias = -0.8f;
                else if (distToPlayer > preferredDist + 3.5f)
                    forwardBias = 0.65f;
                else if (distToPlayer < preferredDist - 2.5f)
                    forwardBias = -0.55f;

                moveDir = (right * strafeSign + flatToPlayer * forwardBias).normalized;
            }
            else
            {
                Vector3 navTarget = PickNavigationTarget();
                Vector3 toNav = navTarget - transform.position;
                float horizDist = new Vector2(toNav.x, toNav.z).magnitude;
                float vertDist = Mathf.Abs(toNav.y);
                if (horizDist < 2.0f && vertDist < 2.2f && tacticalWaypoints != null && tacticalWaypoints.Length > 0)
                {
                    currentWaypointIndex = PickNextWaypointIndex();
                    hasLastSeen = false;
                }

                // Stuck recovery when navigating larger 3-lane & 2nd-floor geometry
                stuckTimer += dt;
                if (stuckTimer >= 1.15f)
                {
                    float moved = Vector3.Distance(transform.position, lastStuckCheckPos);
                    lastStuckCheckPos = transform.position;
                    stuckTimer = 0f;
                    if (moved < 0.45f)
                    {
                        hasLastSeen = false;
                        currentWaypointIndex = PickNextWaypointIndex();
                        strafeSign = -strafeSign;
                    }
                }

                Vector3 flatNav = new Vector3(toNav.x, 0f, toNav.z);
                moveDir = flatNav.sqrMagnitude > 0.01f ? flatNav.normalized : Vector3.zero;
                lookTarget = hasLastSeen ? (lastSeenPlayerPos + Vector3.up * 1.25f) : (transform.position + moveDir * 6f + Vector3.up * 1.25f);
            }

            // Rotate smoothly toward lookTarget
            Vector3 flatLook = lookTarget - transform.position;
            flatLook.y = 0f;
            if (flatLook.sqrMagnitude > 0.01f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(flatLook.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, dt * (hasDirectLos ? 11f : 6.5f));
            }

            // Apply movement & gravity
            if (cc.isGrounded && velocity.y < 0f) velocity.y = -2f;
            else velocity.y += -24f * dt;

            cc.Move((moveDir * speed + Vector3.up * velocity.y) * dt);

            // 3D spatialized enemy footsteps so the player can hear the Bot flanking!
            if (cc.isGrounded && moveDir.sqrMagnitude > 0.05f)
            {
                botStepAccum += speed * dt;
                float stride = !hasDirectLos ? 2.4f : 2.0f;
                if (botStepAccum >= stride)
                {
                    botStepAccum -= stride;
                    if (GameAudio.Instance != null)
                        GameAudio.Instance.PlayFootstep(transform.position, !hasDirectLos, false);
                }
            }

            // Firing logic (direct LOS or ricochet bank shot!)
            bool wantFire = false;
            Vector3 fireDir = (playerTargetPos - eyePos).normalized;

            if (hasDirectLos && sightTimer >= reactionDelay)
            {
                if (burstPauseTimer > 0f)
                {
                    burstPauseTimer -= dt;
                }
                else
                {
                    burstTimer -= dt;
                    wantFire = true;
                    if (burstTimer <= 0f)
                    {
                        burstTimer = Random.Range(0.45f, 1.05f);
                        burstPauseTimer = Random.Range(0.22f, 0.48f);
                    }
                }
                fireDir = AddBotInaccuracy(fireDir, aimSpreadDegrees);
            }
            else if (!hasDirectLos && mods.extraBounces > 0 && hasLastSeen)
            {
                bankShotCooldown -= dt;
                if (bankShotCooldown <= 0f && TryFindRicochetShot(eyePos, lastSeenPlayerPos + Vector3.up * 1.1f, out Vector3 bankDir))
                {
                    wantFire = true;
                    fireDir = bankDir;
                    bankShotCooldown = 0.65f;
                }
            }

            // Track vertical aim pitch for natural upper-body & head aiming animation
            Vector3 toLook = lookTarget - eyePos;
            float horizLookDist = new Vector2(toLook.x, toLook.z).magnitude;
            float targetPitch = horizLookDist > 0.25f ? -Mathf.Atan2(toLook.y, horizLookDist) * Mathf.Rad2Deg : 0f;
            botAimPitch = Mathf.Lerp(botAimPitch, Mathf.Clamp(targetPitch, -45f, 45f), dt * 10f);

            int ammoBefore = weaponController != null ? weaponController.CurrentAmmo : 0;
            if (weaponController != null)
            {
                weaponController.TickWeapon(
                    dt,
                    wantFire,
                    hasDirectLos && distToPlayer > 10f,
                    false,
                    !hasDirectLos,
                    false,
                    moveDir.magnitude,
                    Vector2.zero,
                    eyePos,
                    fireDir,
                    out _);
                if (characterAnimator != null && weaponController.CurrentAmmo < ammoBefore)
                    characterAnimator.TriggerFireKick(1f);
            }

            if (characterAnimator != null)
            {
                characterAnimator.isSprinting = !hasDirectLos && moveDir.sqrMagnitude > 0.2f;
                characterAnimator.isReloading = weaponController != null && weaponController.IsReloading;
                characterAnimator.aimPitch = botAimPitch;
            }
        }

        private float GetPreferredDistance()
        {
            if (weaponController == null || weaponController.CurrentWeapon == null) return 12f;
            switch (weaponController.CurrentWeapon.category)
            {
                case WeaponCategory.SG: return 5.5f;
                case WeaponCategory.SMG: return 9.0f;
                case WeaponCategory.AR: return 13.5f;
                case WeaponCategory.LMG: return 15.0f;
                case WeaponCategory.DMR: return 18.0f;
                case WeaponCategory.SR: return 21.0f;
                default: return 12f;
            }
        }

        private Vector3 PickNavigationTarget()
        {
            if (hasLastSeen) return lastSeenPlayerPos;
            if (tacticalWaypoints != null && tacticalWaypoints.Length > 0)
            {
                currentWaypointIndex = Mathf.Clamp(currentWaypointIndex, 0, tacticalWaypoints.Length - 1);
                if (tacticalWaypoints[currentWaypointIndex] != null)
                    return tacticalWaypoints[currentWaypointIndex].position;
            }
            return targetPlayer.position;
        }

        private int PickNextWaypointIndex()
        {
            if (tacticalWaypoints == null || tacticalWaypoints.Length <= 1) return 0;
            // Prefer a reachable nearby/next waypoint so the bot smoothly traverses lanes and climbs 2nd-floor ramps
            int bestIdx = Random.Range(0, tacticalWaypoints.Length);
            float bestScore = float.MaxValue;
            for (int tries = 0; tries < 4; tries++)
            {
                int cand = Random.Range(0, tacticalWaypoints.Length);
                if (cand == currentWaypointIndex || tacticalWaypoints[cand] == null) continue;
                float d = Vector3.Distance(transform.position, tacticalWaypoints[cand].position);
                float vertPenalty = Mathf.Abs(tacticalWaypoints[cand].position.y - transform.position.y) * 2.5f;
                float score = Mathf.Abs(d - 14f) + vertPenalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = cand;
                }
            }
            return bestIdx;
        }

        private bool CheckLineOfSight(Vector3 eyePos, Vector3 targetPos, float dist)
        {
            if (dist > detectionRange) return false;
            Vector3 dir = (targetPos - eyePos).normalized;
            if (Physics.Raycast(eyePos, dir, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Collide))
            {
                if (hit.collider.transform.IsChildOf(targetPlayer))
                    return true;
                Hitbox hb = hit.collider.GetComponent<Hitbox>();
                if (hb != null && hb.owner != null && hb.owner.isPlayer)
                    return true;
            }
            return false;
        }

        private bool TryFindRicochetShot(Vector3 eyePos, Vector3 targetPos, out Vector3 shootDir)
        {
            shootDir = Vector3.zero;
            // Probe 8 horizontal angles to see if a 1-bounce shot lands near the player
            for (int i = 0; i < 8; i++)
            {
                float angle = i * 45f;
                Vector3 probeDir = Quaternion.Euler(0f, angle, 0f) * transform.forward;
                if (Physics.Raycast(eyePos, probeDir, out RaycastHit wallHit, 18f))
                {
                    if (wallHit.collider.GetComponent<Hitbox>() != null) continue;
                    Vector3 reflected = Vector3.Reflect(probeDir, wallHit.normal).normalized;
                    Vector3 toTarget = (targetPos - wallHit.point).normalized;
                    if (Vector3.Dot(reflected, toTarget) > 0.92f)
                    {
                        shootDir = probeDir;
                        return true;
                    }
                }
            }
            return false;
        }

        private Vector3 AddBotInaccuracy(Vector3 dir, float deg)
        {
            float yaw = Random.Range(-deg, deg);
            float pitch = Random.Range(-deg * 0.65f, deg * 0.65f);
            return (Quaternion.LookRotation(dir) * Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward).normalized;
        }

        private void UpdateVisualLife(float dt)
        {
            if (visualRoot == null) return;

            if (characterAnimator != null)
            {
                Vector3 actualVel = dt > 0.0001f ? (transform.position - lastFramePos) / dt : Vector3.zero;
                lastFramePos = transform.position;
                bool alive = healthComponent == null || healthComponent.IsAlive;
                characterAnimator.worldVelocity = CombatEnabled && alive ? actualVel : Vector3.zero;
                characterAnimator.isGrounded = cc == null || cc.isGrounded;
                characterAnimator.isDead = !alive;
                if (!CombatEnabled || !alive)
                {
                    characterAnimator.isSprinting = false;
                    characterAnimator.isReloading = false;
                }
                return;
            }

            // Fallback bob for legacy primitive visuals
            float bob = Mathf.Sin(Time.time * 3.8f) * 0.025f;
            visualRoot.localPosition = new Vector3(0f, bob, 0f);

            if (bodyRenderers == null) return;
            if (hitFlashTimer > 0f)
            {
                hitFlashTimer -= dt;
                for (int i = 0; i < bodyRenderers.Length; i++)
                {
                    if (bodyRenderers[i] != null)
                        bodyRenderers[i].material.color = hitFlashTimer > 0f ? GamePalette.AccentBright : originalColors[i];
                }
            }
        }
    }
}
