using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using AugmentedFPS.AI;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Player;

namespace AugmentedFPS.Match
{
    public enum MatchState
    {
        Title,
        Countdown,
        Playing,
        RoundEnd,
        LoadoutDraft,
        Paused,
        MatchEnd
    }

    [Serializable]
    public class ArenaMapConfig
    {
        public string mapName = "KILLHOUSE";
        public string mapSubtitle = "근접 1v1";
        public GameObject arenaRoot;
        public Transform spawnPointA;
        public Transform spawnPointB;
        public Transform[] tacticalWaypoints;
        public Vector3 titleOrbitCenter = new Vector3(0f, 1.3f, 0f);
        public float titleOrbitRadius = 10.2f;
        public float titleOrbitHeight = 4.4f;
    }

    /// <summary>
    /// Single-owner state machine controlling the 1v1 Augmented FPS match:
    /// Title (orbiting arena backdrop) -> Countdown -> Playing -> RoundEnd ->
    /// LoadoutDraft (swap any of 6 weapons + pick 1 of 3 stacking Augments) -> next round -> MatchEnd.
    /// </summary>
    public class RoundManager : MonoBehaviour
    {
        public static RoundManager Instance { get; private set; }

        [Header("Match Settings")]
        public int winsRequired = 5;
        public float countdownDuration = 3f;

        [Header("Catalogs")]
        public List<WeaponData> allWeapons = new List<WeaponData>();
        public List<AugmentData> allAugments = new List<AugmentData>();

        [Header("Scene Actors")]
        public FPSMotor playerMotor;
        public HealthComponent playerHealth;
        public WeaponController playerWeapon;
        public AugmentLoadout playerAugments;

        public DuelBotAI botAI;
        public HealthComponent botHealth;
        public WeaponController botWeapon;
        public AugmentLoadout botAugments;

        [Header("Cameras & Spawns")]
        public Camera titleCamera;
        public Transform spawnPointA;
        public Transform spawnPointB;

        [Header("Playable Maps")]
        public List<ArenaMapConfig> arenaMaps = new List<ArenaMapConfig>();

        private const string PrefKeySelectedMap = "AFPS_SelectedMap";

        public MatchState State { get; private set; } = MatchState.Title;
        public int ActiveMapIndex { get; private set; }
        public ArenaMapConfig ActiveMap => (arenaMaps != null && arenaMaps.Count > 0)
            ? arenaMaps[Mathf.Clamp(ActiveMapIndex, 0, arenaMaps.Count - 1)]
            : null;
        public int PlayerScore { get; private set; }
        public int BotScore { get; private set; }
        public int RoundNumber { get; private set; } = 1;
        public float CountdownRemaining { get; private set; }
        public bool LastRoundPlayerWon { get; private set; }
        public string LastRoundSummary { get; private set; }
        public List<AugmentData> CurrentDraftChoices { get; } = new List<AugmentData>();
        public WeaponData SelectedPlayerWeapon { get; private set; }
        public AugmentData LastBotPickedAugment { get; private set; }

        public event Action<MatchState> OnStateChanged;
        public event Action OnMatchDataUpdated;

        private MatchState stateBeforePause;
        private float titleOrbitAngle;
        private Coroutine activeRoutine;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            // Defensively strip any removed/null augments (e.g. removed ExplosivePayload)
            allAugments.RemoveAll(a => a == null || a.augmentType == AugmentType.ExplosivePayload);

            if (playerHealth != null) playerHealth.OnDied += HandleCombatantDied;
            if (botHealth != null) botHealth.OnDied += HandleCombatantDied;

            // Default to the newly added 3-Lane + 2nd Floor map (index 1) if available, else saved choice
            if (arenaMaps != null && arenaMaps.Count > 0)
            {
                int defaultIdx = arenaMaps.Count > 1 ? 1 : 0;
                int savedIdx = PlayerPrefs.GetInt(PrefKeySelectedMap, defaultIdx);
                SelectMap(Mathf.Clamp(savedIdx, 0, arenaMaps.Count - 1), playSound: false);
            }

            if (allWeapons.Count > 0)
            {
                SelectedPlayerWeapon = allWeapons[0];
                if (playerWeapon != null) playerWeapon.EquipWeapon(SelectedPlayerWeapon);
                if (botWeapon != null) botWeapon.EquipWeapon(allWeapons[0]);
            }

            EnterTitle();
        }

        public void SelectMap(int index, bool playSound = true)
        {
            if (arenaMaps == null || arenaMaps.Count == 0) return;
            ActiveMapIndex = Mathf.Clamp(index, 0, arenaMaps.Count - 1);
            PlayerPrefs.SetInt(PrefKeySelectedMap, ActiveMapIndex);

            for (int i = 0; i < arenaMaps.Count; i++)
            {
                if (arenaMaps[i] != null && arenaMaps[i].arenaRoot != null)
                    arenaMaps[i].arenaRoot.SetActive(i == ActiveMapIndex);
            }

            ArenaMapConfig active = arenaMaps[ActiveMapIndex];
            if (active != null)
            {
                if (active.spawnPointA != null) spawnPointA = active.spawnPointA;
                if (active.spawnPointB != null) spawnPointB = active.spawnPointB;
                if (botAI != null && active.tacticalWaypoints != null && active.tacticalWaypoints.Length > 0)
                    botAI.tacticalWaypoints = active.tacticalWaypoints;
            }

            if (playSound && GameAudio.Instance != null)
                GameAudio.Instance.PlayUiClick();

            OnMatchDataUpdated?.Invoke();
        }

        private void OnDestroy()
        {
            if (playerHealth != null) playerHealth.OnDied -= HandleCombatantDied;
            if (botHealth != null) botHealth.OnDied -= HandleCombatantDied;
        }

        private void Update()
        {
            if (State == MatchState.Title)
            {
                if (Networking.NetworkDuelManager.Instance != null && Networking.NetworkDuelManager.Instance.IsOnlineActive)
                {
                    if (Networking.NetworkDuelManager.Instance.State == Networking.OnlineMatchState.WaitingForOpponent)
                        AnimateTitleCamera();
                    return;
                }

                AnimateTitleCamera();
                if (UI.GameHUD.Instance != null && UI.GameHUD.Instance.IsOptionsOpen)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        UI.GameHUD.Instance.CloseOptions();
                    return;
                }
                if (UI.GameHUD.Instance != null && UI.GameHUD.Instance.IsGunsmithOpen)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        UI.GameHUD.Instance.CloseGunsmith();
                    return;
                }
                if (UI.GameHUD.Instance != null && UI.GameHUD.Instance.IsMultiplayerOpen)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        UI.GameHUD.Instance.CloseMultiplayer();
                    return;
                }
                if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return))
                {
                    StartNewMatch();
                }
            }
            else if (State == MatchState.Playing || State == MatchState.Countdown)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    PauseGame();
                }
            }
            else if (State == MatchState.Paused)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    if (UI.GameHUD.Instance != null && UI.GameHUD.Instance.IsOptionsOpen)
                        UI.GameHUD.Instance.CloseOptions();
                    else
                        ResumeGame();
                }
            }
        }

        private void AnimateTitleCamera()
        {
            if (titleCamera == null) return;
            titleOrbitAngle += Time.unscaledDeltaTime * 5.2f;
            float rad = titleOrbitAngle * Mathf.Deg2Rad;
            ArenaMapConfig active = ActiveMap;
            Vector3 center = active != null ? active.titleOrbitCenter : new Vector3(0f, 1.3f, 0f);
            float radius = active != null ? active.titleOrbitRadius : 10.2f;
            float height = active != null ? active.titleOrbitHeight : 4.4f;
            Vector3 offset = new Vector3(Mathf.Sin(rad) * radius, height, Mathf.Cos(rad) * radius);
            titleCamera.transform.position = center + offset;
            titleCamera.transform.LookAt(center);
        }

        public void EnterTitle()
        {
            StopActiveRoutine();
            Time.timeScale = 1f;
            SetCursorLocked(false);
            SetCombatActive(false);
            SetCameraMode(useTitleCam: true);
            SetState(MatchState.Title);
        }

        public void StartNewMatch()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();

            StopActiveRoutine();
            Time.timeScale = 1f;

            PlayerScore = 0;
            BotScore = 0;
            RoundNumber = 1;
            LastBotPickedAugment = null;

            if (playerAugments != null) playerAugments.ClearAll();
            if (botAugments != null) botAugments.ClearAll();

            SetCameraMode(useTitleCam: false);

            if (allWeapons.Count > 0)
            {
                SelectedPlayerWeapon = allWeapons[0];
                if (playerWeapon != null) playerWeapon.EquipWeapon(SelectedPlayerWeapon);
                if (botWeapon != null) botWeapon.EquipWeapon(allWeapons[UnityEngine.Random.Range(0, allWeapons.Count)]);
            }

            OnMatchDataUpdated?.Invoke();
            activeRoutine = StartCoroutine(RunRoundCountdownRoutine());
        }

        public void SelectPlayerWeapon(WeaponData weapon)
        {
            if (weapon == null) return;
            SelectedPlayerWeapon = weapon;
            if (playerWeapon != null) playerWeapon.EquipWeapon(weapon);
            if (GameAudio.Instance != null)
            {
                GameAudio.Instance.PlayUiClick();
                GameAudio.Instance.PlayWeaponEquip();
            }
            OnMatchDataUpdated?.Invoke();
        }

        public void PickPlayerAugmentAndStartNextRound(AugmentData chosen)
        {
            if (State != MatchState.LoadoutDraft) return;
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();

            if (chosen != null && playerAugments != null)
                playerAugments.AddAugment(chosen);

            RoundNumber++;
            OnMatchDataUpdated?.Invoke();
            StopActiveRoutine();
            activeRoutine = StartCoroutine(RunRoundCountdownRoutine());
        }

        public void PauseGame()
        {
            if (State != MatchState.Playing && State != MatchState.Countdown) return;
            stateBeforePause = State;
            Time.timeScale = 0f;
            SetCombatActive(false);
            SetCursorLocked(false);
            SetState(MatchState.Paused);
        }

        public void ResumeGame()
        {
            if (State != MatchState.Paused) return;
            Time.timeScale = 1f;
            SetCursorLocked(true);
            SetState(stateBeforePause);
            SetCombatActive(stateBeforePause == MatchState.Playing);
        }

        private IEnumerator RunRoundCountdownRoutine()
        {
            Time.timeScale = 1f;
            SetCursorLocked(true);
            SetCombatActive(false);
            PositionCombatantsForRound();

            SetState(MatchState.Countdown);

            int lastWhole = Mathf.CeilToInt(countdownDuration) + 1;
            CountdownRemaining = countdownDuration;

            while (CountdownRemaining > 0f)
            {
                int whole = Mathf.CeilToInt(CountdownRemaining);
                if (whole != lastWhole && whole > 0)
                {
                    lastWhole = whole;
                    if (GameAudio.Instance != null) GameAudio.Instance.PlayCountdownTick(false);
                }
                CountdownRemaining -= Time.deltaTime;
                yield return null;
            }

            CountdownRemaining = 0f;
            if (GameAudio.Instance != null) GameAudio.Instance.PlayCountdownTick(true);
            SetState(MatchState.Playing);
            SetCombatActive(true);
        }

        private void HandleCombatantDied(HealthComponent victim)
        {
            if (State != MatchState.Playing) return;

            bool playerWon = !victim.isPlayer;
            LastRoundPlayerWon = playerWon;

            if (playerWon)
            {
                PlayerScore++;
                LastRoundSummary = "ELIMINATED OPPONENT";
            }
            else
            {
                BotScore++;
                LastRoundSummary = "ELIMINATED BY BOT";
            }

            if (GameAudio.Instance != null) GameAudio.Instance.PlayRoundResult(playerWon);

            SetCombatActive(false);
            OnMatchDataUpdated?.Invoke();

            StopActiveRoutine();
            activeRoutine = StartCoroutine(RoundEndSequenceRoutine(playerWon));
        }

        private IEnumerator RoundEndSequenceRoutine(bool playerWon)
        {
            SetState(MatchState.RoundEnd);

            // Dramatic CoD kill slow-motion moment
            Time.timeScale = 0.28f;
            yield return new WaitForSecondsRealtime(0.75f);
            Time.timeScale = 1f;
            yield return new WaitForSecondsRealtime(1.1f);

            if (PlayerScore >= winsRequired || BotScore >= winsRequired)
            {
                SetCursorLocked(false);
                SetState(MatchState.MatchEnd);
                yield break;
            }

            // Prepare between-round Weapon Swap + Augment 3-choice draft
            PrepareBotNextRoundLoadout();
            RollAugmentChoices(3);
            SetCursorLocked(false);
            SetState(MatchState.LoadoutDraft);
            OnMatchDataUpdated?.Invoke();
        }

        private void PrepareBotNextRoundLoadout()
        {
            if (allWeapons.Count > 0 && botWeapon != null)
            {
                WeaponData nextBotWeapon = allWeapons[UnityEngine.Random.Range(0, allWeapons.Count)];
                botWeapon.EquipWeapon(nextBotWeapon);
            }
            if (allAugments.Count > 0 && botAugments != null)
            {
                LastBotPickedAugment = allAugments[UnityEngine.Random.Range(0, allAugments.Count)];
                botAugments.AddAugment(LastBotPickedAugment);
            }
        }

        private void RollAugmentChoices(int count)
        {
            CurrentDraftChoices.Clear();
            if (allAugments.Count == 0) return;

            List<AugmentData> pool = new List<AugmentData>(allAugments);
            int picks = Mathf.Min(count, pool.Count);
            for (int i = 0; i < picks; i++)
            {
                int idx = UnityEngine.Random.Range(0, pool.Count);
                CurrentDraftChoices.Add(pool[idx]);
                pool.RemoveAt(idx);
            }
        }

        private void PositionCombatantsForRound()
        {
            bool swapSides = (RoundNumber % 2) == 0;
            Transform pSpawn = swapSides ? spawnPointB : spawnPointA;
            Transform bSpawn = swapSides ? spawnPointA : spawnPointB;

            if (playerHealth != null)
            {
                float pBonus = playerAugments != null ? playerAugments.Modifiers.bonusMaxHealth : 0f;
                playerHealth.SetMaxHealth(200f + pBonus);
                playerHealth.ResetHealth();
            }
            if (botHealth != null)
            {
                float bBonus = botAugments != null ? botAugments.Modifiers.bonusMaxHealth : 0f;
                botHealth.SetMaxHealth(200f + bBonus);
                botHealth.ResetHealth();
            }
            if (playerWeapon != null) playerWeapon.ResetForRound();
            if (botWeapon != null) botWeapon.ResetForRound();

            if (playerMotor != null && pSpawn != null)
                playerMotor.TeleportToSpawn(pSpawn.position, pSpawn.rotation);
            if (botAI != null && bSpawn != null)
                botAI.TeleportToSpawn(bSpawn.position, bSpawn.rotation);
        }

        private void SetCombatActive(bool active)
        {
            if (playerMotor != null) playerMotor.ControlsEnabled = active;
            if (botAI != null) botAI.CombatEnabled = active;
        }

        public void SetTitleCameraActive(bool active)
        {
            if (titleCamera != null) titleCamera.gameObject.SetActive(active);
        }

        private void SetCameraMode(bool useTitleCam)
        {
            if (titleCamera != null) titleCamera.gameObject.SetActive(useTitleCam);
            if (playerMotor != null && playerMotor.playerCamera != null)
                playerMotor.playerCamera.gameObject.SetActive(!useTitleCam);
        }

        private void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void SetState(MatchState next)
        {
            State = next;
            OnStateChanged?.Invoke(next);
        }

        private void StopActiveRoutine()
        {
            if (activeRoutine != null)
            {
                StopCoroutine(activeRoutine);
                activeRoutine = null;
            }
        }
    }
}
