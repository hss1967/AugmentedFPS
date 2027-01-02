using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Match;
using AugmentedFPS.Networking;
using AugmentedFPS.Player;

namespace AugmentedFPS.UI
{
    /// <summary>
    /// Complete palette-styled uGUI HUD & shell:
    /// Title Screen, In-Game Combat HUD (dynamic crosshair, SR scope overlay, hitmarkers,
    /// animated health bar, ammo/reload, active augments), Between-Round Loadout & Augment 3-pick UI,
    /// Pause Menu (with SFX/Ambient sliders), and Match End Screen.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        public static GameHUD Instance { get; private set; }
        public bool IsOptionsOpen => optionsPanel != null && optionsPanel.activeSelf;
        public bool IsGunsmithOpen => gunsmithPanel != null && gunsmithPanel.activeSelf;
        public bool IsMultiplayerOpen => multiplayerPanel != null && multiplayerPanel.activeSelf;

        public RoundManager roundManager;
        public FPSMotor playerMotor;
        public HealthComponent playerHealth;
        public WeaponController playerWeapon;
        public AugmentLoadout playerAugments;
        public GunsmithPreview gunsmithPreview;

        private Font uiFont;
        private Sprite solidSprite;

        // Screen groups
        private GameObject titlePanel;
        private Text titlePromptText;
        private readonly List<Button> titleMapButtons = new List<Button>();
        private readonly List<Image> titleMapButtonBgs = new List<Image>();
        private Text titleMapDescText;
        private GameObject combatPanel;
        private GameObject draftPanel;
        private GameObject pausePanel;
        private GameObject optionsPanel;
        private GameObject gunsmithPanel;
        private GameObject multiplayerPanel;
        private GameObject onlineWaitingPanel;
        private Text mpStatusText;
        private Text mpWaitingInfoText;
        private InputField mpJoinInput;
        private NetworkPlayerController boundNetPlayer;
        private GameObject matchEndPanel;
        private Text fpsCounterText;

        // Gunsmith controls
        private int gunsmithSelectedWeaponIdx;
        private readonly List<Button> gsWeaponBtns = new List<Button>();
        private readonly List<Image> gsWeaponBgs = new List<Image>();
        private readonly List<Button> gsOpticBtns = new List<Button>();
        private readonly List<Image> gsOpticBgs = new List<Image>();
        private Text gsWeaponTitleText;
        private Text gsWeaponStatsText;

        // Options controls
        private Slider optSensSlider;
        private Text optSensValueText;
        private Slider optAdsSensSlider;
        private Text optAdsSensValueText;
        private Slider optFovSlider;
        private Text optFovValueText;
        private Slider optSfxSlider;
        private Text optSfxValueText;
        private Slider optAmbSlider;
        private Text optAmbValueText;
        private Text optAdsModeBtnText;
        private Text optInvertYBtnText;
        private Text optCrosshairBtnText;
        private Image optCrosshairSwatch;
        private Text optBotDiffBtnText;
        private Text optShowFpsBtnText;
        private bool suppressOptionCallbacks;
        private float fpsTimer;
        private int fpsFrames;

        // Combat HUD elements
        private Text playerScoreText;
        private Text botScoreText;
        private Text roundHeaderText;
        private Text botInfoText;
        private Text centerBannerText;
        private Image healthFillImage;
        private Text healthNumberText;
        private Text activeAugmentsText;
        private Text slideBuffText;
        private Text weaponTagText;
        private Text weaponNameText;
        private Text ammoText;
        private Image reloadFillImage;
        private GameObject reloadBarRoot;
        private Image damageVignette;

        // Crosshair, Hitmarker & Sniper Scope
        private RectTransform crosshairRoot;
        private CanvasGroup crosshairGroup;
        private RectTransform chTop, chBottom, chLeft, chRight;
        private Image[] crosshairTickImages;
        private GameObject sniperScopeOverlay;
        private Text scopeBreathHintText;
        private CanvasGroup hitmarkerGroup;
        private Image[] hitmarkerLines;

        // Draft UI dynamic containers
        private Text draftHeaderText;
        private Text draftBotStatusText;
        private readonly List<Button> weaponButtons = new List<Button>();
        private readonly List<Image> weaponButtonBgs = new List<Image>();
        private readonly List<WeaponData> weaponButtonData = new List<WeaponData>();
        private Text selectedWeaponStatsText;

        private readonly List<Button> augmentButtons = new List<Button>();
        private readonly List<Text> augmentTitleTexts = new List<Text>();
        private readonly List<Text> augmentBadgeTexts = new List<Text>();
        private readonly List<Text> augmentDescTexts = new List<Text>();
        private readonly List<Image> augmentAccentStripes = new List<Image>();

        // Match End
        private Text matchEndTitleText;
        private Text matchEndScoreText;
        private Text matchEndAugmentsText;

        // Animated feedback states
        private float displayedHealth = 200f;
        private float hitmarkerTimer;
        private float damageFlashAlpha;
        private float crosshairSpreadVisual = 12f;

        private void Awake()
        {
            Instance = this;
            GameSettings.EnsureLoaded();
            uiFont = LoadSafeFont();
            solidSprite = CreateWhiteSprite();
            BuildCanvasHierarchy();
            GameSettings.OnChanged += ApplyVisualSettings;
            ApplyVisualSettings();
        }

        private void Start()
        {
            if (roundManager == null) roundManager = RoundManager.Instance;
            if (roundManager != null)
            {
                if (playerMotor == null) playerMotor = roundManager.playerMotor;
                if (playerHealth == null) playerHealth = roundManager.playerHealth;
                if (playerWeapon == null) playerWeapon = roundManager.playerWeapon;
                if (playerAugments == null) playerAugments = roundManager.playerAugments;

                roundManager.OnStateChanged += HandleStateChanged;
                roundManager.OnMatchDataUpdated += RefreshMatchData;
                PopulateWeaponButtons();
                PopulateTitleMapButtons();
                HandleStateChanged(roundManager.State);
                RefreshMatchData();
            }

            if (playerWeapon != null) playerWeapon.OnShotFired += HandlePlayerShotFired;
            if (playerHealth != null) playerHealth.OnDamaged += HandlePlayerDamaged;

            if (SteamLobbyManager.Instance != null)
                SteamLobbyManager.Instance.OnStatusChanged += RefreshMultiplayerStatus;
            NetworkDuelManager.OnInstanceSpawned += BindNetworkDuelManager;
            if (NetworkDuelManager.Instance != null)
                BindNetworkDuelManager(NetworkDuelManager.Instance);
            RefreshMultiplayerStatus();
        }

        private NetworkDuelManager boundDuelManager;

        private void BindNetworkDuelManager(NetworkDuelManager dm)
        {
            if (dm == null || dm == boundDuelManager) return;
            UnbindNetworkDuelManager();
            boundDuelManager = dm;
            boundDuelManager.OnOnlineStateChanged += HandleOnlineStateChanged;
            boundDuelManager.OnOnlineDataChanged += RefreshOnlineMatchData;
        }

        private void UnbindNetworkDuelManager()
        {
            if (boundDuelManager != null)
            {
                boundDuelManager.OnOnlineStateChanged -= HandleOnlineStateChanged;
                boundDuelManager.OnOnlineDataChanged -= RefreshOnlineMatchData;
                boundDuelManager = null;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            GameSettings.OnChanged -= ApplyVisualSettings;
            if (roundManager != null)
            {
                roundManager.OnStateChanged -= HandleStateChanged;
                roundManager.OnMatchDataUpdated -= RefreshMatchData;
            }
            if (playerWeapon != null) playerWeapon.OnShotFired -= HandlePlayerShotFired;
            if (playerHealth != null) playerHealth.OnDamaged -= HandlePlayerDamaged;
            if (SteamLobbyManager.Instance != null)
                SteamLobbyManager.Instance.OnStatusChanged -= RefreshMultiplayerStatus;
            NetworkDuelManager.OnInstanceSpawned -= BindNetworkDuelManager;
            UnbindNetworkDuelManager();
            UnbindLocalNetPlayer();
        }

        public void OpenMultiplayer()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            RefreshMultiplayerStatus();
            if (multiplayerPanel != null) multiplayerPanel.SetActive(true);
        }

        public void CloseMultiplayer()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            if (multiplayerPanel != null) multiplayerPanel.SetActive(false);
        }

        public void OpenOptions()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            SyncOptionsUiFromSettings();
            if (optionsPanel != null) optionsPanel.SetActive(true);
        }

        public void CloseOptions()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            GameSettings.Save();
            if (optionsPanel != null) optionsPanel.SetActive(false);
        }

        public void OpenGunsmith()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            if (titlePanel != null) titlePanel.SetActive(false);
            if (gunsmithPanel != null) gunsmithPanel.SetActive(true);
            if (roundManager != null) roundManager.SetTitleCameraActive(false);
            if (gunsmithPreview != null) gunsmithPreview.SetActive(true);
            RefreshGunsmithUI();
        }

        public void CloseGunsmith()
        {
            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
            if (gunsmithPanel != null) gunsmithPanel.SetActive(false);
            if (gunsmithPreview != null) gunsmithPreview.SetActive(false);
            if (roundManager != null && roundManager.State == MatchState.Title)
            {
                roundManager.SetTitleCameraActive(true);
                if (titlePanel != null) titlePanel.SetActive(true);
            }
        }

        private void ApplyVisualSettings()
        {
            Color chCol = GameSettings.GetCrosshairColor();
            if (crosshairTickImages != null)
            {
                for (int i = 0; i < crosshairTickImages.Length; i++)
                {
                    if (crosshairTickImages[i] != null)
                        crosshairTickImages[i].color = chCol;
                }
            }
            if (fpsCounterText != null)
                fpsCounterText.gameObject.SetActive(GameSettings.ShowFps);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            // Live FPS counter (updated every 0.25s for readability)
            if (fpsCounterText != null && GameSettings.ShowFps)
            {
                fpsFrames++;
                fpsTimer += dt;
                if (fpsTimer >= 0.25f)
                {
                    int fps = Mathf.RoundToInt(fpsFrames / fpsTimer);
                    fpsCounterText.text = $"{fps} FPS";
                    fpsCounterText.color = fps >= 55 ? GamePalette.HealthGood : (fps >= 30 ? GamePalette.Accent : GamePalette.EnemyTeam);
                    fpsFrames = 0;
                    fpsTimer = 0f;
                }
            }

            if (titlePromptText != null && titlePanel != null && titlePanel.activeSelf)
            {
                Color c = GamePalette.TextLight;
                c.a = Mathf.Lerp(0.42f, 1f, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.8f));
                titlePromptText.color = c;
            }

            if (NetworkDuelManager.Instance != null && NetworkDuelManager.Instance.IsOnlineActive)
            {
                BindLocalNetPlayerIfNeeded();
                OnlineMatchState ost = NetworkDuelManager.Instance.State;
                if (ost == OnlineMatchState.Countdown || ost == OnlineMatchState.Playing || ost == OnlineMatchState.RoundEnd)
                    UpdateOnlineCombatHud(dt);
                else if (ost == OnlineMatchState.LoadoutDraft)
                    HandleOnlineDraftShortcuts();
                return;
            }

            if (roundManager == null) return;

            if (roundManager.State == MatchState.Countdown || roundManager.State == MatchState.Playing || roundManager.State == MatchState.RoundEnd)
            {
                UpdateCombatHud(dt);
            }
            else if (roundManager.State == MatchState.LoadoutDraft)
            {
                HandleDraftShortcuts();
            }
        }

        private void HandleDraftShortcuts()
        {
            for (int i = 0; i < 6 && i < roundManager.allWeapons.Count; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    roundManager.SelectPlayerWeapon(roundManager.allWeapons[i]);
                    break;
                }
            }
        }

        private void HandlePlayerShotFired(ShotReport report)
        {
            crosshairSpreadVisual = Mathf.Min(42f, crosshairSpreadVisual + 12f);
            if (report.hitTarget)
            {
                hitmarkerTimer = report.killedTarget ? 0.28f : 0.16f;
                Color col = report.killedTarget
                    ? GamePalette.EnemyTeam
                    : (report.headshot ? GamePalette.AccentBright : GamePalette.TextLight);
                if (hitmarkerLines != null)
                {
                    for (int i = 0; i < hitmarkerLines.Length; i++)
                        hitmarkerLines[i].color = col;
                }
            }
        }

        private void HandlePlayerDamaged(float dmg, Vector3 dir, bool headshot)
        {
            damageFlashAlpha = Mathf.Clamp(damageFlashAlpha + 0.45f, 0f, 0.72f);
        }

        private void HandleStateChanged(MatchState state)
        {
            titlePanel.SetActive(state == MatchState.Title);
            combatPanel.SetActive(state == MatchState.Countdown || state == MatchState.Playing || state == MatchState.RoundEnd);
            draftPanel.SetActive(state == MatchState.LoadoutDraft);
            pausePanel.SetActive(state == MatchState.Paused);
            matchEndPanel.SetActive(state == MatchState.MatchEnd);
            if (optionsPanel != null && state != MatchState.Title && state != MatchState.Paused)
                optionsPanel.SetActive(false);
            if (gunsmithPanel != null && state != MatchState.Title)
            {
                gunsmithPanel.SetActive(false);
                if (gunsmithPreview != null) gunsmithPreview.SetActive(false);
            }

            if (state == MatchState.LoadoutDraft)
            {
                RefreshDraftUI();
            }
            else if (state == MatchState.MatchEnd)
            {
                RefreshMatchEndUI();
            }
            else if (state == MatchState.RoundEnd)
            {
                centerBannerText.gameObject.SetActive(true);
                centerBannerText.text = roundManager.LastRoundPlayerWon
                    ? $"ROUND {roundManager.RoundNumber} WON\n<size=24>{roundManager.LastRoundSummary}</size>"
                    : $"ROUND {roundManager.RoundNumber} LOST\n<size=24>{roundManager.LastRoundSummary}</size>";
                centerBannerText.color = roundManager.LastRoundPlayerWon ? GamePalette.PlayerTeam : GamePalette.EnemyTeam;
            }
        }

        private void RefreshMatchData()
        {
            if (roundManager == null) return;
            playerScoreText.text = roundManager.PlayerScore.ToString();
            botScoreText.text = roundManager.BotScore.ToString();
            roundHeaderText.text = $"ROUND {roundManager.RoundNumber}  ·  FIRST TO {roundManager.winsRequired}";

            string botWep = roundManager.botWeapon != null && roundManager.botWeapon.CurrentWeapon != null
                ? $"{roundManager.botWeapon.CurrentWeapon.shortTag} ({roundManager.botWeapon.CurrentWeapon.weaponName})"
                : "-";
            int botAugCount = roundManager.botAugments != null ? roundManager.botAugments.Acquired.Count : 0;
            botInfoText.text = $"BOT: {botWep}  |  AUGMENTS: {botAugCount}";

            RefreshActiveAugmentBadges();
            HighlightSelectedWeaponButton();
            RefreshTitleMapSelection();
        }

        private void UpdateCombatHud(float dt)
        {
            // Countdown banner
            if (roundManager.State == MatchState.Countdown)
            {
                centerBannerText.gameObject.SetActive(true);
                int sec = Mathf.Max(1, Mathf.CeilToInt(roundManager.CountdownRemaining));
                centerBannerText.text = $"ROUND {roundManager.RoundNumber}\n<size=68>{sec}</size>";
                centerBannerText.color = GamePalette.Accent;
            }
            else if (roundManager.State == MatchState.Playing)
            {
                centerBannerText.gameObject.SetActive(false);
            }

            // Smoothly animated health bar
            if (playerHealth != null)
            {
                displayedHealth = Mathf.Lerp(displayedHealth, playerHealth.CurrentHealth, dt * 12f);
                float ratio = Mathf.Clamp01(displayedHealth / Mathf.Max(1f, playerHealth.MaxHealth));
                healthFillImage.fillAmount = ratio;
                healthFillImage.color = ratio > 0.35f ? GamePalette.HealthGood : GamePalette.EnemyTeam;
                healthNumberText.text = Mathf.CeilToInt(playerHealth.CurrentHealth).ToString();
            }

            // Weapon & ammo
            if (playerWeapon != null && playerWeapon.CurrentWeapon != null)
            {
                WeaponData w = playerWeapon.CurrentWeapon;
                weaponTagText.text = w.shortTag;
                weaponNameText.text = w.weaponName;
                int maxMag = playerWeapon.EffectiveMagazineSize;
                ammoText.text = playerWeapon.IsReloading
                    ? "RELOADING..."
                    : $"{playerWeapon.CurrentAmmo} <size=20>/ {maxMag}</size>";
                ammoText.color = playerWeapon.CurrentAmmo <= Mathf.Max(1, maxMag / 5)
                    ? GamePalette.EnemyTeam
                    : GamePalette.TextLight;

                reloadBarRoot.SetActive(playerWeapon.IsReloading);
                if (playerWeapon.IsReloading)
                    reloadFillImage.fillAmount = playerWeapon.ReloadProgress;

                // Slide Overcharge indicator
                if (playerWeapon.IsOvercharged)
                {
                    slideBuffText.gameObject.SetActive(true);
                    slideBuffText.text = $"OVERCHARGE {playerWeapon.OverchargeRemaining:0.0}s";
                }
                else
                {
                    slideBuffText.gameObject.SetActive(false);
                }

                // Sniper Scope overlay vs Smoothly Fading Dynamic Crosshair
                bool scoped = playerWeapon.IsScopedIn;
                sniperScopeOverlay.SetActive(scoped);
                if (scoped && scopeBreathHintText != null)
                {
                    scopeBreathHintText.text = playerWeapon.IsHoldingBreath ? "STEADY AIM (HOLDING BREATH)" : "HOLD [SHIFT] TO STEADY AIM";
                    scopeBreathHintText.color = playerWeapon.IsHoldingBreath ? GamePalette.HealthGood : GamePalette.TextMuted;
                }

                float chAlpha = scoped ? 0f : Mathf.Clamp01(1f - playerWeapon.AdsBlend * 1.85f);
                if (crosshairGroup != null) crosshairGroup.alpha = chAlpha;
                crosshairRoot.gameObject.SetActive(chAlpha > 0.01f);

                float targetSpread = 10f + w.hipSpreadDeg * 3.8f;
                if (playerMotor != null) targetSpread += playerMotor.NormalizedMoveSpeed * 12f;
                targetSpread = Mathf.Lerp(targetSpread, 4f, playerWeapon.AdsBlend);
                crosshairSpreadVisual = Mathf.Lerp(crosshairSpreadVisual, targetSpread, dt * 14f);

                chTop.anchoredPosition = new Vector2(0f, crosshairSpreadVisual);
                chBottom.anchoredPosition = new Vector2(0f, -crosshairSpreadVisual);
                chLeft.anchoredPosition = new Vector2(-crosshairSpreadVisual, 0f);
                chRight.anchoredPosition = new Vector2(crosshairSpreadVisual, 0f);
            }

            // Hitmarker fade
            if (hitmarkerTimer > 0f)
            {
                hitmarkerTimer -= dt;
                hitmarkerGroup.alpha = Mathf.Clamp01(hitmarkerTimer / 0.14f);
            }
            else
            {
                hitmarkerGroup.alpha = 0f;
            }

            // Damage vignette fade
            if (damageFlashAlpha > 0f)
            {
                damageFlashAlpha = Mathf.Max(0f, damageFlashAlpha - dt * 1.9f);
                Color vc = GamePalette.EnemyTeam;
                vc.a = damageFlashAlpha * 0.45f;
                damageVignette.color = vc;
            }
        }

        private void RefreshActiveAugmentBadges()
        {
            if (playerAugments == null || activeAugmentsText == null) return;
            if (playerAugments.Acquired.Count == 0)
            {
                activeAugmentsText.text = "AUGMENTS: NONE";
                return;
            }

            Dictionary<string, int> counts = new Dictionary<string, int>();
            for (int i = 0; i < playerAugments.Acquired.Count; i++)
            {
                string code = playerAugments.Acquired[i].badgeCode;
                counts[code] = counts.TryGetValue(code, out int c) ? c + 1 : 1;
            }

            StringBuilder sb = new StringBuilder("AUGMENTS: ");
            bool first = true;
            foreach (var kv in counts)
            {
                if (!first) sb.Append("  ·  ");
                sb.Append(kv.Key).Append(" x").Append(kv.Value);
                first = false;
            }
            activeAugmentsText.text = sb.ToString();
        }

        private void PopulateWeaponButtons()
        {
            if (roundManager == null) return;
            for (int i = 0; i < weaponButtons.Count; i++)
            {
                if (i < roundManager.allWeapons.Count)
                {
                    WeaponData w = roundManager.allWeapons[i];
                    weaponButtonData[i] = w;
                    weaponButtons[i].gameObject.SetActive(true);
                    Text label = weaponButtons[i].GetComponentInChildren<Text>();
                    label.text = $"<size=22><b>[{i + 1}] {w.shortTag}</b></size>\n<size=14>{w.weaponName}</size>";
                    WeaponData captured = w;
                    weaponButtons[i].onClick.RemoveAllListeners();
                    weaponButtons[i].onClick.AddListener(() => roundManager.SelectPlayerWeapon(captured));
                }
                else
                {
                    weaponButtons[i].gameObject.SetActive(false);
                }
            }
            HighlightSelectedWeaponButton();
        }

        private void HighlightSelectedWeaponButton()
        {
            if (roundManager == null || roundManager.SelectedPlayerWeapon == null) return;
            WeaponData sel = roundManager.SelectedPlayerWeapon;
            for (int i = 0; i < weaponButtons.Count; i++)
            {
                bool isSel = weaponButtonData[i] == sel;
                weaponButtonBgs[i].color = isSel ? GamePalette.PlayerTeam : GamePalette.CardBg;
                Text label = weaponButtons[i].GetComponentInChildren<Text>();
                if (label != null) label.color = isSel ? GamePalette.Shadow : GamePalette.TextLight;
            }

            if (selectedWeaponStatsText != null)
            {
                string modeStr = sel.fireMode == FireMode.FullAuto ? "AUTO" : (sel.fireMode == FireMode.BoltAction ? "BOLT" : "SEMI");
                string pelletInfo = sel.pelletsPerShot > 1 ? $" x{sel.pelletsPerShot}" : "";
                selectedWeaponStatsText.text =
                    $"<b>[{sel.shortTag}] {sel.weaponName}</b>  —  DMG {sel.damage:0}{pelletInfo}  |  RPM {sel.fireRateRpm:0} ({modeStr})  |  MAG {sel.magazineSize}  |  ADS FOV {sel.adsFov:0}°  |  {sel.description}";
            }
        }

        private void RefreshDraftUI()
        {
            draftHeaderText.text = roundManager.LastRoundPlayerWon
                ? $"ROUND {roundManager.RoundNumber} VICTORY  —  LOADOUT & AUGMENT DRAFT"
                : $"ROUND {roundManager.RoundNumber} DEFEAT  —  LOADOUT & AUGMENT DRAFT";
            draftHeaderText.color = roundManager.LastRoundPlayerWon ? GamePalette.PlayerTeam : GamePalette.Accent;

            string botWep = roundManager.botWeapon != null && roundManager.botWeapon.CurrentWeapon != null
                ? $"{roundManager.botWeapon.CurrentWeapon.shortTag} ({roundManager.botWeapon.CurrentWeapon.weaponName})"
                : "-";
            string botAug = roundManager.LastBotPickedAugment != null ? roundManager.LastBotPickedAugment.displayName : "-";
            draftBotStatusText.text = $"NEXT ROUND BOT LOADOUT:  {botWep}   |   BOT PICKED:  {botAug}";

            PopulateWeaponButtons();

            for (int i = 0; i < augmentButtons.Count; i++)
            {
                if (i < roundManager.CurrentDraftChoices.Count)
                {
                    AugmentData aug = roundManager.CurrentDraftChoices[i];
                    augmentButtons[i].gameObject.SetActive(true);
                    augmentButtons[i].interactable = true;
                    int stacks = playerAugments != null ? playerAugments.GetStackCount(aug.augmentType) : 0;
                    augmentBadgeTexts[i].text = stacks > 0 ? $"{aug.badgeCode}  (STACK {stacks} → {stacks + 1})" : aug.badgeCode;
                    augmentTitleTexts[i].text = aug.displayName;
                    augmentDescTexts[i].text = aug.description;
                    augmentAccentStripes[i].color = aug.accentColor;

                    AugmentData captured = aug;
                    augmentButtons[i].onClick.RemoveAllListeners();
                    augmentButtons[i].onClick.AddListener(() => roundManager.PickPlayerAugmentAndStartNextRound(captured));
                }
                else
                {
                    augmentButtons[i].gameObject.SetActive(false);
                }
            }
        }

        private void RefreshMatchEndUI()
        {
            bool won = roundManager.PlayerScore >= roundManager.winsRequired;
            matchEndTitleText.text = won ? "MATCH VICTORY" : "MATCH DEFEAT";
            matchEndTitleText.color = won ? GamePalette.PlayerTeam : GamePalette.EnemyTeam;
            matchEndScoreText.text = $"FINAL SCORE   {roundManager.PlayerScore}  —  {roundManager.BotScore}";

            if (playerAugments != null && playerAugments.Acquired.Count > 0)
            {
                StringBuilder sb = new StringBuilder("YOUR BUILD: ");
                for (int i = 0; i < playerAugments.Acquired.Count; i++)
                {
                    if (i > 0) sb.Append("  ·  ");
                    sb.Append(playerAugments.Acquired[i].displayName);
                }
                matchEndAugmentsText.text = sb.ToString();
            }
            else
            {
                matchEndAugmentsText.text = "YOUR BUILD: PURE GUNPLAY";
            }
        }

        // ------------------------------------------------------------------
        // Programmatic Canvas Construction (palette-styled, zero default skin)
        // ------------------------------------------------------------------
        private void BuildCanvasHierarchy()
        {
            Canvas canvas = gameObject.GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = gameObject.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (gameObject.GetComponent<GraphicRaycaster>() == null)
                gameObject.AddComponent<GraphicRaycaster>();

            BuildTitleScreen();
            BuildCombatHud();
            BuildDraftScreen();
            BuildPauseScreen();
            BuildMatchEndScreen();
            BuildOptionsScreen();
            BuildGunsmithScreen();
            BuildMultiplayerScreens();

            // Always-on-top optional FPS counter (top-right corner)
            fpsCounterText = CreateText(transform, "FpsCounter", "60 FPS", 18, FontStyle.Bold, GamePalette.HealthGood, TextAnchor.UpperRight);
            SetRect(fpsCounterText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-84f, -26f), new Vector2(130f, 30f));
        }

        private void BuildTitleScreen()
        {
            titlePanel = CreatePanel(transform, "TitlePanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.45f));

            Text title = CreateText(titlePanel.transform, "GameTitle", "AUGMENTED FPS", 88, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(title.rectTransform, new Vector2(0.5f, 0.72f), new Vector2(0.5f, 0.72f), Vector2.zero, new Vector2(1100f, 120f));

            Text sub = CreateText(titlePanel.transform, "Subtitle", "1v1 GUNFIGHT DUEL  ·  6 WEAPON CLASSES  ·  200 HP  ·  STACKING AUGMENTS", 22, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(sub.rectTransform, new Vector2(0.5f, 0.625f), new Vector2(0.5f, 0.625f), Vector2.zero, new Vector2(1150f, 44f));

            // Map selector row (supports switching live across Killhouse, Overpass 3-Lane 2F, & Industrial Compound!)
            Text mapLbl = CreateText(titlePanel.transform, "MapSelectLabel", "SELECT ARENA MAP / 맵 선택", 16, FontStyle.Bold, GamePalette.TextMuted, TextAnchor.MiddleCenter);
            SetRect(mapLbl.rectTransform, new Vector2(0.5f, 0.555f), new Vector2(0.5f, 0.555f), Vector2.zero, new Vector2(600f, 28f));

            string[] defaultMapNames = { "KILLHOUSE", "OVERPASS 3-LANE", "INDUSTRIAL COMPOUND" };
            for (int i = 0; i < 3; i++)
            {
                int mapIdx = i;
                float xOff = (i - 1) * 345f;
                Button mBtn = CreateButton(titlePanel.transform, $"TitleMapBtn_{i}", defaultMapNames[i], GamePalette.CardBg, GamePalette.TextLight, 17);
                SetRect(mBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.495f), new Vector2(0.5f, 0.495f), new Vector2(xOff, 0f), new Vector2(325f, 56f));
                mBtn.onClick.AddListener(() =>
                {
                    if (roundManager != null) roundManager.SelectMap(mapIdx);
                });
                titleMapButtons.Add(mBtn);
                titleMapButtonBgs.Add(mBtn.GetComponent<Image>());
            }

            titleMapDescText = CreateText(titlePanel.transform, "MapDescText", "", 15, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleCenter);
            SetRect(titleMapDescText.rectTransform, new Vector2(0.5f, 0.44f), new Vector2(0.5f, 0.44f), Vector2.zero, new Vector2(900f, 28f));

            Button startBtn = CreateButton(titlePanel.transform, "StartButton", "PLAY 1v1 vs BOT", GamePalette.PlayerTeam, GamePalette.Shadow, 25);
            SetRect(startBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.355f), new Vector2(0.5f, 0.355f), new Vector2(-190f, 0f), new Vector2(355f, 66f));
            startBtn.onClick.AddListener(() => roundManager.StartNewMatch());

            Button mpBtn = CreateButton(titlePanel.transform, "TitleMultiplayerBtn", "ONLINE 1v1 (STEAM)", GamePalette.HealthGood, GamePalette.Shadow, 25);
            SetRect(mpBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.355f), new Vector2(0.5f, 0.355f), new Vector2(190f, 0f), new Vector2(355f, 66f));
            mpBtn.onClick.AddListener(OpenMultiplayer);

            Button gunsmithBtn = CreateButton(titlePanel.transform, "TitleGunsmithBtn", "GUNSMITH / 총기 커스텀", GamePalette.Accent, GamePalette.Shadow, 21);
            SetRect(gunsmithBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.265f), new Vector2(0.5f, 0.265f), Vector2.zero, new Vector2(320f, 52f));
            gunsmithBtn.onClick.AddListener(OpenGunsmith);

            Button optBtn = CreateButton(titlePanel.transform, "TitleOptionsBtn", "OPTIONS / 설정", GamePalette.CardBg, GamePalette.TextLight, 19);
            SetRect(optBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.185f), new Vector2(0.5f, 0.185f), Vector2.zero, new Vector2(280f, 46f));
            optBtn.onClick.AddListener(OpenOptions);

            titlePromptText = CreateText(titlePanel.transform, "Prompt", "PRESS SPACE OR CLICK TO DEPLOY", 18, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(titlePromptText.rectTransform, new Vector2(0.5f, 0.105f), new Vector2(0.5f, 0.105f), Vector2.zero, new Vector2(700f, 36f));
        }

        private void PopulateTitleMapButtons()
        {
            if (roundManager == null || roundManager.arenaMaps == null) return;
            for (int i = 0; i < titleMapButtons.Count; i++)
            {
                bool valid = i < roundManager.arenaMaps.Count && roundManager.arenaMaps[i] != null;
                titleMapButtons[i].gameObject.SetActive(valid);
                if (valid)
                {
                    ArenaMapConfig cfg = roundManager.arenaMaps[i];
                    Text lbl = titleMapButtons[i].GetComponentInChildren<Text>();
                    if (lbl != null)
                        lbl.text = $"<b>{cfg.mapName}</b>\n<size=13>{cfg.mapSubtitle}</size>";
                }
            }
            RefreshTitleMapSelection();
        }

        private void RefreshTitleMapSelection()
        {
            if (roundManager == null || roundManager.arenaMaps == null || roundManager.arenaMaps.Count == 0) return;
            for (int i = 0; i < titleMapButtons.Count; i++)
            {
                if (i >= roundManager.arenaMaps.Count) continue;
                bool isSel = i == roundManager.ActiveMapIndex;
                titleMapButtonBgs[i].color = isSel ? GamePalette.Accent : GamePalette.CardBg;
                Text lbl = titleMapButtons[i].GetComponentInChildren<Text>();
                if (lbl != null) lbl.color = isSel ? GamePalette.Shadow : GamePalette.TextLight;
            }

            if (titleMapDescText != null && roundManager.ActiveMap != null)
            {
                titleMapDescText.text = $"선택된 맵: {roundManager.ActiveMap.mapName} ({roundManager.ActiveMap.mapSubtitle})";
            }
        }

        private void BuildCombatHud()
        {
            combatPanel = CreatePanel(transform, "CombatHUD", Color.clear);

            // Damage flash overlay (non-blocking)
            damageVignette = CreatePanel(combatPanel.transform, "DamageFlash", Color.clear).GetComponent<Image>();
            damageVignette.raycastTarget = false;

            // Sniper Scope overlay
            sniperScopeOverlay = BuildSniperScopeOverlay(combatPanel.transform);
            sniperScopeOverlay.SetActive(false);

            // Top Scoreboard
            GameObject topBar = CreatePanel(combatPanel.transform, "ScoreBar", GamePalette.PanelBg);
            SetRect(topBar.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(540f, 64f));

            playerScoreText = CreateText(topBar.transform, "PlayerScore", "0", 38, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleCenter);
            SetRect(playerScoreText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(58f, 0f), new Vector2(90f, 56f));

            botScoreText = CreateText(topBar.transform, "BotScore", "0", 38, FontStyle.Bold, GamePalette.EnemyTeam, TextAnchor.MiddleCenter);
            SetRect(botScoreText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-58f, 0f), new Vector2(90f, 56f));

            roundHeaderText = CreateText(topBar.transform, "RoundHeader", "ROUND 1", 18, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(roundHeaderText.rectTransform, new Vector2(0.5f, 0.65f), new Vector2(0.5f, 0.65f), Vector2.zero, new Vector2(340f, 28f));

            botInfoText = CreateText(topBar.transform, "BotInfo", "BOT: AR", 13, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleCenter);
            SetRect(botInfoText.rectTransform, new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.25f), Vector2.zero, new Vector2(360f, 22f));

            // Center countdown / round result banner
            centerBannerText = CreateText(combatPanel.transform, "CenterBanner", "", 48, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            centerBannerText.supportRichText = true;
            SetRect(centerBannerText.rectTransform, new Vector2(0.5f, 0.65f), new Vector2(0.5f, 0.65f), Vector2.zero, new Vector2(900f, 180f));

            // Dynamic Crosshair
            GameObject chObj = new GameObject("Crosshair");
            chObj.transform.SetParent(combatPanel.transform, false);
            crosshairRoot = chObj.AddComponent<RectTransform>();
            crosshairGroup = chObj.AddComponent<CanvasGroup>();
            SetRect(crosshairRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(100f, 100f));

            chTop = CreateCrosshairTick(crosshairRoot, "Top", new Vector2(2.5f, 11f));
            chBottom = CreateCrosshairTick(crosshairRoot, "Bottom", new Vector2(2.5f, 11f));
            chLeft = CreateCrosshairTick(crosshairRoot, "Left", new Vector2(11f, 2.5f));
            chRight = CreateCrosshairTick(crosshairRoot, "Right", new Vector2(11f, 2.5f));
            crosshairTickImages = new[]
            {
                chTop.GetComponent<Image>(),
                chBottom.GetComponent<Image>(),
                chLeft.GetComponent<Image>(),
                chRight.GetComponent<Image>()
            };

            // CoD Hitmarker X
            GameObject hmObj = new GameObject("Hitmarker");
            hmObj.transform.SetParent(combatPanel.transform, false);
            RectTransform hmRect = hmObj.AddComponent<RectTransform>();
            SetRect(hmRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
            hitmarkerGroup = hmObj.AddComponent<CanvasGroup>();
            hitmarkerGroup.alpha = 0f;
            hitmarkerLines = new Image[4];
            float[] angles = { 45f, 135f, 225f, 315f };
            for (int i = 0; i < 4; i++)
            {
                GameObject seg = new GameObject($"HM_{i}");
                seg.transform.SetParent(hmRect, false);
                Image img = seg.AddComponent<Image>();
                img.sprite = solidSprite;
                img.color = GamePalette.TextLight;
                img.raycastTarget = false;
                RectTransform r = img.rectTransform;
                r.sizeDelta = new Vector2(3f, 13f);
                float rad = angles[i] * Mathf.Deg2Rad;
                r.anchoredPosition = new Vector2(Mathf.Sin(rad) * 11f, Mathf.Cos(rad) * 11f);
                r.localRotation = Quaternion.Euler(0f, 0f, -angles[i]);
                hitmarkerLines[i] = img;
            }

            // Bottom-Left: Health & Augments
            GameObject healthBox = CreatePanel(combatPanel.transform, "HealthBox", GamePalette.PanelBg);
            SetRect(healthBox.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(215f, 82f), new Vector2(360f, 108f));

            healthNumberText = CreateText(healthBox.transform, "HealthNum", "200", 36, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleLeft);
            SetRect(healthNumberText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(88f, -28f), new Vector2(140f, 44f));

            slideBuffText = CreateText(healthBox.transform, "SlideBuff", "OVERCHARGE", 15, FontStyle.Bold, GamePalette.AccentBright, TextAnchor.MiddleRight);
            SetRect(slideBuffText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-110f, -28f), new Vector2(190f, 30f));
            slideBuffText.gameObject.SetActive(false);

            GameObject barBg = CreatePanel(healthBox.transform, "HealthBarBg", GamePalette.Shadow);
            SetRect(barBg.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -2f), new Vector2(324f, 16f));

            GameObject barFillObj = new GameObject("HealthBarFill");
            barFillObj.transform.SetParent(barBg.transform, false);
            healthFillImage = barFillObj.AddComponent<Image>();
            healthFillImage.sprite = solidSprite;
            healthFillImage.type = Image.Type.Filled;
            healthFillImage.fillMethod = Image.FillMethod.Horizontal;
            healthFillImage.color = GamePalette.HealthGood;
            StretchFill(healthFillImage.rectTransform);

            activeAugmentsText = CreateText(healthBox.transform, "ActiveAugments", "AUGMENTS: NONE", 13, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleLeft);
            SetRect(activeAugmentsText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(324f, 24f));

            // Bottom-Right: Weapon & Ammo
            GameObject weaponBox = CreatePanel(combatPanel.transform, "WeaponBox", GamePalette.PanelBg);
            SetRect(weaponBox.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-215f, 82f), new Vector2(360f, 108f));

            weaponTagText = CreateText(weaponBox.transform, "WeaponTag", "AR", 22, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleLeft);
            SetRect(weaponTagText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(54f, -24f), new Vector2(72f, 30f));

            weaponNameText = CreateText(weaponBox.transform, "WeaponName", "M4A1", 18, FontStyle.Bold, GamePalette.TextMuted, TextAnchor.MiddleLeft);
            SetRect(weaponNameText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(162f, -24f), new Vector2(160f, 30f));

            ammoText = CreateText(weaponBox.transform, "AmmoText", "30 / 30", 36, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleRight);
            ammoText.supportRichText = true;
            SetRect(ammoText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-128f, -6f), new Vector2(220f, 48f));

            reloadBarRoot = CreatePanel(weaponBox.transform, "ReloadBarBg", GamePalette.Shadow);
            SetRect(reloadBarRoot.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(324f, 8f));
            GameObject reloadFillObj = new GameObject("ReloadFill");
            reloadFillObj.transform.SetParent(reloadBarRoot.transform, false);
            reloadFillImage = reloadFillObj.AddComponent<Image>();
            reloadFillImage.sprite = solidSprite;
            reloadFillImage.type = Image.Type.Filled;
            reloadFillImage.fillMethod = Image.FillMethod.Horizontal;
            reloadFillImage.color = GamePalette.Accent;
            StretchFill(reloadFillImage.rectTransform);
            reloadBarRoot.SetActive(false);

            // Subtle bottom-center controls reminder
            Text hint = CreateText(combatPanel.transform, "ControlsHint", "WASD Move  ·  SHIFT Sprint  ·  C Slide  ·  RMB ADS  ·  R Reload  ·  ESC Pause", 13, FontStyle.Normal, new Color(GamePalette.TextLight.r, GamePalette.TextLight.g, GamePalette.TextLight.b, 0.65f), TextAnchor.MiddleCenter);
            SetRect(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(820f, 24f));
        }

        private GameObject BuildSniperScopeOverlay(Transform parent)
        {
            GameObject root = new GameObject("SniperScope");
            root.transform.SetParent(parent, false);
            RectTransform rootRect = root.AddComponent<RectTransform>();
            StretchFill(rootRect);

            // Aspect-ratio-proof matte black surround outside the circular scope aperture (works on 4:3, 16:9, 21:9, etc.)
            GameObject leftMatte = CreatePanel(root.transform, "ScopeLeftMatte", Color.black);
            leftMatte.GetComponent<Image>().raycastTarget = false;
            RectTransform lm = leftMatte.GetComponent<RectTransform>();
            lm.anchorMin = new Vector2(0f, 0f);
            lm.anchorMax = new Vector2(0.5f, 1f);
            lm.offsetMin = Vector2.zero;
            lm.offsetMax = new Vector2(-430f, 0f);

            GameObject rightMatte = CreatePanel(root.transform, "ScopeRightMatte", Color.black);
            rightMatte.GetComponent<Image>().raycastTarget = false;
            RectTransform rm = rightMatte.GetComponent<RectTransform>();
            rm.anchorMin = new Vector2(0.5f, 0f);
            rm.anchorMax = new Vector2(1f, 1f);
            rm.offsetMin = new Vector2(430f, 0f);
            rm.offsetMax = Vector2.zero;

            GameObject topMatte = CreatePanel(root.transform, "ScopeTopMatte", Color.black);
            topMatte.GetComponent<Image>().raycastTarget = false;
            RectTransform tm = topMatte.GetComponent<RectTransform>();
            tm.anchorMin = new Vector2(0f, 0.5f);
            tm.anchorMax = new Vector2(1f, 1f);
            tm.offsetMin = new Vector2(0f, 430f);
            tm.offsetMax = Vector2.zero;

            GameObject botMatte = CreatePanel(root.transform, "ScopeBotMatte", Color.black);
            botMatte.GetComponent<Image>().raycastTarget = false;
            RectTransform bm = botMatte.GetComponent<RectTransform>();
            bm.anchorMin = new Vector2(0f, 0f);
            bm.anchorMax = new Vector2(1f, 0.5f);
            bm.offsetMin = Vector2.zero;
            bm.offsetMax = new Vector2(0f, -430f);

            // Procedural 512x512 Circular Scope Lens Mask (true circular aperture with soft internal edge shadow)
            GameObject maskObj = new GameObject("CircularScopeMask");
            maskObj.transform.SetParent(root.transform, false);
            Image maskImg = maskObj.AddComponent<Image>();
            maskImg.sprite = CreateCircularScopeSprite(512);
            maskImg.raycastTarget = false;
            SetRect(maskImg.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1040f, 1040f));

            // Razor-thin mil-dot crosshairs + outer heavy stadia posts
            Color lineCol = new Color(0.05f, 0.05f, 0.06f, 0.92f);
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(880f, 1.5f), lineCol);
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1.5f, 880f), lineCol);

            // Heavy outer tactical stadia bars
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(-300f, 0f), new Vector2(280f, 5f), Color.black);
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(300f, 0f), new Vector2(280f, 5f), Color.black);
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -300f), new Vector2(5f, 280f), Color.black);

            // Mil-dot rangefinder ticks along horizontal & vertical axes
            for (int i = 1; i <= 4; i++)
            {
                float offset = i * 44f;
                float tickLen = (i % 2 == 0) ? 14f : 8f;
                CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(-offset, 0f), new Vector2(1.5f, tickLen), lineCol);
                CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(offset, 0f), new Vector2(1.5f, tickLen), lineCol);
                CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -offset), new Vector2(tickLen, 1.5f), lineCol);
                CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, offset), new Vector2(tickLen, 1.5f), lineCol);
            }

            // Crisp illuminated red center dot
            CreateScopeBar(root.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(5f, 5f), GamePalette.EnemyTeam);

            // Hold-breath steadiness indicator at bottom of scope ring
            scopeBreathHintText = CreateText(root.transform, "BreathHint", "HOLD [SHIFT] TO STEADY AIM", 16, FontStyle.Bold, GamePalette.TextMuted, TextAnchor.MiddleCenter);
            SetRect(scopeBreathHintText.rectTransform, new Vector2(0.5f, 0.14f), new Vector2(0.5f, 0.14f), Vector2.zero, new Vector2(420f, 28f));

            return root;
        }

        private static Sprite CreateCircularScopeSprite(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color[] pixels = new Color[size * size];
            float half = size * 0.5f;
            float innerRadius = 0.72f;
            float outerRadius = 0.84f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r <= innerRadius)
                    {
                        // Subtle optical glass tint inside lens
                        pixels[y * size + x] = new Color(0.05f, 0.10f, 0.14f, 0.06f);
                    }
                    else if (r >= outerRadius)
                    {
                        pixels[y * size + x] = Color.black;
                    }
                    else
                    {
                        float t = (r - innerRadius) / (outerRadius - innerRadius);
                        float alpha = Mathf.SmoothStep(0.06f, 1f, t * t);
                        pixels[y * size + x] = new Color(0f, 0f, 0f, alpha);
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private void CreateScopeBar(Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color)
        {
            GameObject g = CreatePanel(parent, "ScopeEl", color);
            g.GetComponent<Image>().raycastTarget = false;
            SetRect(g.GetComponent<RectTransform>(), anchor, anchor, pos, size);
        }

        private void BuildDraftScreen()
        {
            draftPanel = CreatePanel(transform, "LoadoutDraftPanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.90f));

            draftHeaderText = CreateText(draftPanel.transform, "DraftHeader", "ROUND COMPLETE — LOADOUT & AUGMENT DRAFT", 36, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(draftHeaderText.rectTransform, new Vector2(0.5f, 0.90f), new Vector2(0.5f, 0.90f), Vector2.zero, new Vector2(1400f, 60f));

            draftBotStatusText = CreateText(draftPanel.transform, "DraftBotStatus", "BOT LOADOUT", 18, FontStyle.Bold, GamePalette.EnemyTeam, TextAnchor.MiddleCenter);
            SetRect(draftBotStatusText.rectTransform, new Vector2(0.5f, 0.84f), new Vector2(0.5f, 0.84f), Vector2.zero, new Vector2(1400f, 34f));

            // Section 1: 6 Weapon Swap Buttons (AR, SMG, SG, LMG, DMR, SR)
            Text wepLabel = CreateText(draftPanel.transform, "WepSectionLabel", "1. SELECT WEAPON FOR NEXT ROUND (ALL 6 CLASSES)", 20, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(wepLabel.rectTransform, new Vector2(0.5f, 0.77f), new Vector2(0.5f, 0.77f), Vector2.zero, new Vector2(1200f, 32f));

            float btnWidth = 225f;
            float spacing = 18f;
            float totalW = 6 * btnWidth + 5 * spacing;
            float startX = -totalW * 0.5f + btnWidth * 0.5f;

            for (int i = 0; i < 6; i++)
            {
                Button btn = CreateButton(draftPanel.transform, $"WeaponBtn_{i}", "AR", GamePalette.CardBg, GamePalette.TextLight, 18);
                btn.GetComponentInChildren<Text>().supportRichText = true;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.67f), new Vector2(0.5f, 0.67f), new Vector2(startX + i * (btnWidth + spacing), 0f), new Vector2(btnWidth, 92f));
                weaponButtons.Add(btn);
                weaponButtonBgs.Add(btn.GetComponent<Image>());
                weaponButtonData.Add(null);
            }

            selectedWeaponStatsText = CreateText(draftPanel.transform, "WeaponStats", "", 17, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleCenter);
            selectedWeaponStatsText.supportRichText = true;
            SetRect(selectedWeaponStatsText.rectTransform, new Vector2(0.5f, 0.58f), new Vector2(0.5f, 0.58f), Vector2.zero, new Vector2(1460f, 40f));

            // Section 2: 3 Augment Cards
            Text augLabel = CreateText(draftPanel.transform, "AugSectionLabel", "2. PICK 1 AUGMENT TO STACK & DEPLOY NEXT ROUND", 22, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(augLabel.rectTransform, new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), Vector2.zero, new Vector2(1200f, 36f));

            float cardW = 430f;
            float cardSpacing = 36f;
            float cardStartX = -(cardW + cardSpacing);

            for (int i = 0; i < 3; i++)
            {
                GameObject cardObj = CreatePanel(draftPanel.transform, $"AugmentCard_{i}", GamePalette.CardBg);
                SetRect(cardObj.GetComponent<RectTransform>(), new Vector2(0.5f, 0.27f), new Vector2(0.5f, 0.27f), new Vector2(cardStartX + i * (cardW + cardSpacing), 0f), new Vector2(cardW, 300f));

                Button btn = cardObj.AddComponent<Button>();
                ColorBlock cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
                cb.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
                btn.colors = cb;

                // Top accent bar
                GameObject stripe = CreatePanel(cardObj.transform, "AccentStripe", GamePalette.Accent);
                SetRect(stripe.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(cardW, 12f));

                Text badge = CreateText(cardObj.transform, "Badge", "RICOCHET", 16, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
                SetRect(badge.rectTransform, new Vector2(0.5f, 0.84f), new Vector2(0.5f, 0.84f), Vector2.zero, new Vector2(cardW - 32f, 30f));

                Text title = CreateText(cardObj.transform, "Title", "Augment Name", 28, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
                SetRect(title.rectTransform, new Vector2(0.5f, 0.66f), new Vector2(0.5f, 0.66f), Vector2.zero, new Vector2(cardW - 32f, 44f));

                Text desc = CreateText(cardObj.transform, "Desc", "Description", 19, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleCenter);
                SetRect(desc.rectTransform, new Vector2(0.5f, 0.36f), new Vector2(0.5f, 0.36f), Vector2.zero, new Vector2(cardW - 44f, 110f));

                Text cta = CreateText(cardObj.transform, "CTA", "[ CLICK TO SELECT & DEPLOY ]", 15, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleCenter);
                SetRect(cta.rectTransform, new Vector2(0.5f, 0.11f), new Vector2(0.5f, 0.11f), Vector2.zero, new Vector2(cardW - 32f, 28f));

                augmentButtons.Add(btn);
                augmentBadgeTexts.Add(badge);
                augmentTitleTexts.Add(title);
                augmentDescTexts.Add(desc);
                augmentAccentStripes.Add(stripe.GetComponent<Image>());
            }
        }

        private void BuildPauseScreen()
        {
            pausePanel = CreatePanel(transform, "PausePanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.82f));

            GameObject box = CreatePanel(pausePanel.transform, "PauseBox", GamePalette.CardBg);
            SetRect(box.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(440f, 420f));

            Text title = CreateText(box.transform, "PauseTitle", "PAUSED", 42, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(title.rectTransform, new Vector2(0.5f, 0.84f), new Vector2(0.5f, 0.84f), Vector2.zero, new Vector2(360f, 52f));

            Button resumeBtn = CreateButton(box.transform, "ResumeBtn", "RESUME", GamePalette.PlayerTeam, GamePalette.Shadow, 22);
            SetRect(resumeBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.64f), new Vector2(0.5f, 0.64f), Vector2.zero, new Vector2(320f, 56f));
            resumeBtn.onClick.AddListener(() => roundManager.ResumeGame());

            Button optionsBtn = CreateButton(box.transform, "PauseOptionsBtn", "OPTIONS / 설정", GamePalette.Accent, GamePalette.Shadow, 21);
            SetRect(optionsBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.48f), new Vector2(0.5f, 0.48f), Vector2.zero, new Vector2(320f, 52f));
            optionsBtn.onClick.AddListener(OpenOptions);

            Button restartBtn = CreateButton(box.transform, "RestartBtn", "RESTART MATCH", GamePalette.CoverPrimary, GamePalette.TextLight, 20);
            SetRect(restartBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.32f), new Vector2(0.5f, 0.32f), Vector2.zero, new Vector2(320f, 48f));
            restartBtn.onClick.AddListener(() => roundManager.StartNewMatch());

            Button titleBtn = CreateButton(box.transform, "TitleBtn", "MAIN TITLE", GamePalette.Wall, GamePalette.TextMuted, 18);
            SetRect(titleBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.17f), new Vector2(0.5f, 0.17f), Vector2.zero, new Vector2(320f, 46f));
            titleBtn.onClick.AddListener(() => roundManager.EnterTitle());
        }

        private void BuildOptionsScreen()
        {
            optionsPanel = CreatePanel(transform, "OptionsPanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.92f));

            GameObject box = CreatePanel(optionsPanel.transform, "OptionsBox", GamePalette.CardBg);
            SetRect(box.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1060f, 680f));

            // Top accent header bar
            GameObject topAccent = CreatePanel(box.transform, "TopAccent", GamePalette.PlayerTeam);
            SetRect(topAccent.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(1060f, 8f));

            Text title = CreateText(box.transform, "OptionsTitle", "OPTIONS / 설정", 38, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(title.rectTransform, new Vector2(0.5f, 0.92f), new Vector2(0.5f, 0.92f), Vector2.zero, new Vector2(600f, 48f));

            // Column headers
            Text leftHdr = CreateText(box.transform, "LeftHdr", "CONTROLS & CAMERA (조작 / 시야)", 18, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleLeft);
            SetRect(leftHdr.rectTransform, new Vector2(0.5f, 0.82f), new Vector2(0.5f, 0.82f), new Vector2(-250f, 0f), new Vector2(440f, 30f));

            Text rightHdr = CreateText(box.transform, "RightHdr", "DISPLAY, GAMEPLAY & AUDIO (편의 / 오디오)", 18, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleLeft);
            SetRect(rightHdr.rectTransform, new Vector2(0.5f, 0.82f), new Vector2(0.5f, 0.82f), new Vector2(250f, 0f), new Vector2(440f, 30f));

            // --- LEFT COLUMN (Controls & Camera) ---
            float leftX = -250f;
            CreateOptionSlider(box.transform, "마우스 감도 (SENSITIVITY)", leftX, 0.72f, 0.2f, 6.0f, out optSensSlider, out optSensValueText, val =>
            {
                if (suppressOptionCallbacks) return;
                GameSettings.MouseSensitivity = val;
                optSensValueText.text = val.ToString("0.00");
            });

            CreateOptionSlider(box.transform, "정조준 감도 배율 (ADS SENS)", leftX, 0.58f, 0.2f, 1.5f, out optAdsSensSlider, out optAdsSensValueText, val =>
            {
                if (suppressOptionCallbacks) return;
                GameSettings.AdsSensitivityMultiplier = val;
                optAdsSensValueText.text = $"{val:0.00}x";
            });

            CreateOptionSlider(box.transform, "시야각 (FOV)", leftX, 0.44f, 65f, 115f, out optFovSlider, out optFovValueText, val =>
            {
                if (suppressOptionCallbacks) return;
                float rounded = Mathf.Round(val);
                GameSettings.FieldOfView = rounded;
                optFovValueText.text = $"{rounded:0}°";
            });

            optAdsModeBtnText = CreateOptionToggleRow(box.transform, "정조준 방식 (ADS MODE)", leftX, 0.30f, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                GameSettings.ToggleAds = !GameSettings.ToggleAds;
                SyncOptionsUiFromSettings();
            });

            optInvertYBtnText = CreateOptionToggleRow(box.transform, "Y축 반전 (INVERT Y)", leftX, 0.20f, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                GameSettings.InvertY = !GameSettings.InvertY;
                SyncOptionsUiFromSettings();
            });

            // --- RIGHT COLUMN (Display, Gameplay & Audio) ---
            float rightX = 250f;
            CreateOptionSlider(box.transform, "효과음 볼륨 (SFX VOLUME)", rightX, 0.72f, 0f, 1f, out optSfxSlider, out optSfxValueText, val =>
            {
                if (suppressOptionCallbacks) return;
                GameSettings.SfxVolume = val;
                optSfxValueText.text = $"{Mathf.RoundToInt(val * 100f)}%";
            });

            CreateOptionSlider(box.transform, "배경음 볼륨 (AMBIENT VOLUME)", rightX, 0.58f, 0f, 1f, out optAmbSlider, out optAmbValueText, val =>
            {
                if (suppressOptionCallbacks) return;
                GameSettings.AmbientVolume = val;
                optAmbValueText.text = $"{Mathf.RoundToInt(val * 100f)}%";
            });

            optCrosshairBtnText = CreateOptionToggleRow(box.transform, "크로스헤어 색상 (CROSSHAIR)", rightX, 0.44f, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                GameSettings.CrosshairColorIndex = GameSettings.CrosshairColorIndex + 1;
                SyncOptionsUiFromSettings();
            }, out optCrosshairSwatch);

            optBotDiffBtnText = CreateOptionToggleRow(box.transform, "봇 난이도 (BOT DIFFICULTY)", rightX, 0.30f, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                int next = ((int)GameSettings.BotDifficulty + 1) % 3;
                GameSettings.BotDifficulty = (BotDifficulty)next;
                SyncOptionsUiFromSettings();
            });

            optShowFpsBtnText = CreateOptionToggleRow(box.transform, "FPS 표시 (SHOW FPS)", rightX, 0.20f, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                GameSettings.ShowFps = !GameSettings.ShowFps;
                SyncOptionsUiFromSettings();
            });

            // --- BOTTOM ACTION BAR ---
            Button resetBtn = CreateButton(box.transform, "ResetDefaultsBtn", "기본값 복원 (RESET)", GamePalette.CoverPrimary, GamePalette.TextLight, 18);
            SetRect(resetBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.08f), new Vector2(0.5f, 0.08f), new Vector2(-175f, 0f), new Vector2(280f, 50f));
            resetBtn.onClick.AddListener(() =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                GameSettings.ResetToDefaults();
                SyncOptionsUiFromSettings();
            });

            Button closeBtn = CreateButton(box.transform, "CloseOptionsBtn", "적용 및 닫기 (APPLY)", GamePalette.PlayerTeam, GamePalette.Shadow, 20);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.08f), new Vector2(0.5f, 0.08f), new Vector2(175f, 0f), new Vector2(280f, 50f));
            closeBtn.onClick.AddListener(CloseOptions);

            SyncOptionsUiFromSettings();
            optionsPanel.SetActive(false);
        }

        private void BuildGunsmithScreen()
        {
            // Transparent backdrop so the live 3D rotating gun turntable shines cleanly in the center!
            gunsmithPanel = CreatePanel(transform, "GunsmithPanel", Color.clear);
            gunsmithPanel.GetComponent<Image>().raycastTarget = false;

            // Top Title Header Bar
            GameObject topBar = CreatePanel(gunsmithPanel.transform, "GunsmithTopBar", GamePalette.PanelBg);
            SetRect(topBar.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(1920f, 88f));

            Text gsTitle = CreateText(topBar.transform, "GsTitle", "GUNSMITH / 총기 커스텀", 36, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleLeft);
            SetRect(gsTitle.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(320f, 0f), new Vector2(560f, 52f));

            Text gsHint = CreateText(topBar.transform, "GsHint", "중앙 3D 총기를 마우스로 드래그해 360° 회전  ·  조준경 장착/해제 즉시 저장", 16, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleRight);
            SetRect(gsHint.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-420f, 0f), new Vector2(680f, 36f));

            // Left Panel: 6 Weapon Class Selectors
            GameObject leftPanel = CreatePanel(gunsmithPanel.transform, "GsWeaponList", GamePalette.PanelBg);
            SetRect(leftPanel.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(195f, -15f), new Vector2(330f, 680f));

            Text wepHdr = CreateText(leftPanel.transform, "GsWepHdr", "무기 선택 (6 CLASSES)", 18, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleLeft);
            SetRect(wepHdr.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -32f), new Vector2(280f, 32f));

            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                Button btn = CreateButton(leftPanel.transform, $"GsWepBtn_{i}", "AR", GamePalette.CardBg, GamePalette.TextLight, 18);
                btn.GetComponentInChildren<Text>().supportRichText = true;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -95f - i * 94f), new Vector2(286f, 80f));
                btn.onClick.AddListener(() =>
                {
                    if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                    gunsmithSelectedWeaponIdx = idx;
                    RefreshGunsmithUI();
                });
                gsWeaponBtns.Add(btn);
                gsWeaponBgs.Add(btn.GetComponent<Image>());
            }

            // Right Panel: Optic Attachment Selector (Attach / Detach!)
            GameObject rightPanel = CreatePanel(gunsmithPanel.transform, "GsOpticPanel", GamePalette.PanelBg);
            SetRect(rightPanel.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-235f, -15f), new Vector2(410f, 680f));

            gsWeaponTitleText = CreateText(rightPanel.transform, "GsSelTitle", "M4A1 Tactical", 26, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleLeft);
            SetRect(gsWeaponTitleText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(360f, 40f));

            Text opticHdr = CreateText(rightPanel.transform, "GsOpticHdr", "조준경 슬롯 (OPTIC ATTACHMENT)", 16, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleLeft);
            SetRect(opticHdr.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -76f), new Vector2(360f, 28f));

            OpticType[] opticOptions =
            {
                OpticType.None,
                OpticType.EOTechHolo,
                OpticType.MicroRedDot,
                OpticType.AcogScope,
                OpticType.SniperScope
            };

            for (int i = 0; i < opticOptions.Length; i++)
            {
                OpticType capturedOptic = opticOptions[i];
                Button btn = CreateButton(rightPanel.transform, $"GsOpticBtn_{i}", WeaponCustomization.GetOpticDisplayName(capturedOptic), GamePalette.CardBg, GamePalette.TextLight, 17);
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -135f - i * 74f), new Vector2(360f, 62f));
                btn.onClick.AddListener(() =>
                {
                    if (roundManager == null || gunsmithSelectedWeaponIdx >= roundManager.allWeapons.Count) return;
                    WeaponData w = roundManager.allWeapons[gunsmithSelectedWeaponIdx];
                    WeaponCustomization.SetOptic(w.category, capturedOptic);
                    if (GameAudio.Instance != null)
                    {
                        GameAudio.Instance.PlayUiClick();
                        GameAudio.Instance.PlayWeaponEquip();
                    }
                    RefreshGunsmithUI();
                });
                gsOpticBtns.Add(btn);
                gsOpticBgs.Add(btn.GetComponent<Image>());
            }

            gsWeaponStatsText = CreateText(rightPanel.transform, "GsStats", "", 16, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.UpperLeft);
            gsWeaponStatsText.supportRichText = true;
            SetRect(gsWeaponStatsText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 108f), new Vector2(360f, 110f));

            // Bottom Action Buttons inside Right Panel
            Button resetBtn = CreateButton(rightPanel.transform, "GsResetBtn", "초기화", GamePalette.CoverPrimary, GamePalette.TextLight, 17);
            SetRect(resetBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-95f, 38f), new Vector2(165f, 48f));
            resetBtn.onClick.AddListener(() =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                WeaponCustomization.ResetAll();
                RefreshGunsmithUI();
            });

            Button doneBtn = CreateButton(rightPanel.transform, "GsDoneBtn", "완료 / 돌아가기", GamePalette.PlayerTeam, GamePalette.Shadow, 18);
            SetRect(doneBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(95f, 38f), new Vector2(180f, 48f));
            doneBtn.onClick.AddListener(CloseGunsmith);

            gunsmithPanel.SetActive(false);
        }

        private void RefreshGunsmithUI()
        {
            if (roundManager == null || roundManager.allWeapons.Count == 0) return;
            gunsmithSelectedWeaponIdx = Mathf.Clamp(gunsmithSelectedWeaponIdx, 0, roundManager.allWeapons.Count - 1);

            for (int i = 0; i < gsWeaponBtns.Count; i++)
            {
                if (i < roundManager.allWeapons.Count)
                {
                    WeaponData w = roundManager.allWeapons[i];
                    OpticType opt = WeaponCustomization.GetOptic(w.category);
                    bool isSel = i == gunsmithSelectedWeaponIdx;
                    gsWeaponBtns[i].gameObject.SetActive(true);
                    gsWeaponBgs[i].color = isSel ? GamePalette.PlayerTeam : GamePalette.CardBg;
                    Text lbl = gsWeaponBtns[i].GetComponentInChildren<Text>();
                    lbl.color = isSel ? GamePalette.Shadow : GamePalette.TextLight;
                    lbl.text = $"<b>{w.shortTag} · {w.weaponName}</b>\n<size=13>OPTIC: {WeaponCustomization.GetOpticShortLabel(opt)}</size>";
                }
                else
                {
                    gsWeaponBtns[i].gameObject.SetActive(false);
                }
            }

            WeaponData selWep = roundManager.allWeapons[gunsmithSelectedWeaponIdx];
            OpticType selOptic = WeaponCustomization.GetOptic(selWep.category);
            gsWeaponTitleText.text = $"[{selWep.shortTag}] {selWep.weaponName}";

            for (int i = 0; i < gsOpticBtns.Count; i++)
            {
                bool active = (int)selOptic == i;
                gsOpticBgs[i].color = active ? GamePalette.Accent : GamePalette.CardBg;
                Text lbl = gsOpticBtns[i].GetComponentInChildren<Text>();
                if (lbl != null) lbl.color = active ? GamePalette.Shadow : GamePalette.TextLight;
            }

            float adsFov = WeaponCustomization.GetEffectiveAdsFov(selWep, selOptic);
            float adsMult = WeaponCustomization.GetAdsSpeedMultiplier(selOptic);
            string speedPct = adsMult >= 1f ? $"+{Mathf.RoundToInt((adsMult - 1f) * 100f)}%" : $"{Mathf.RoundToInt((adsMult - 1f) * 100f)}%";
            gsWeaponStatsText.text =
                $"<b>현재 장착</b>: {WeaponCustomization.GetOpticDisplayName(selOptic)}\n" +
                $"<b>정조준 시야각(ADS FOV)</b>: {adsFov:0}°\n" +
                $"<b>정조준 속도 보정</b>: {speedPct}\n" +
                $"<size=14>{selWep.description}</size>";

            if (gunsmithPreview != null)
                gunsmithPreview.ShowWeapon(selWep, selOptic);
        }

        private void SyncOptionsUiFromSettings()
        {
            if (optSensSlider == null) return;
            suppressOptionCallbacks = true;

            optSensSlider.value = GameSettings.MouseSensitivity;
            optSensValueText.text = GameSettings.MouseSensitivity.ToString("0.00");

            optAdsSensSlider.value = GameSettings.AdsSensitivityMultiplier;
            optAdsSensValueText.text = $"{GameSettings.AdsSensitivityMultiplier:0.00}x";

            optFovSlider.value = GameSettings.FieldOfView;
            optFovValueText.text = $"{GameSettings.FieldOfView:0}°";

            optSfxSlider.value = GameSettings.SfxVolume;
            optSfxValueText.text = $"{Mathf.RoundToInt(GameSettings.SfxVolume * 100f)}%";

            optAmbSlider.value = GameSettings.AmbientVolume;
            optAmbValueText.text = $"{Mathf.RoundToInt(GameSettings.AmbientVolume * 100f)}%";

            optAdsModeBtnText.text = GameSettings.ToggleAds ? "토글 (TOGGLE)" : "홀드 (HOLD)";
            optInvertYBtnText.text = GameSettings.InvertY ? "ON" : "OFF";
            optCrosshairBtnText.text = GameSettings.CrosshairColorNames[GameSettings.CrosshairColorIndex];
            if (optCrosshairSwatch != null) optCrosshairSwatch.color = GameSettings.GetCrosshairColor();

            switch (GameSettings.BotDifficulty)
            {
                case BotDifficulty.Easy: optBotDiffBtnText.text = "쉬움 (EASY)"; break;
                case BotDifficulty.Hard: optBotDiffBtnText.text = "어려움 (HARD)"; break;
                default: optBotDiffBtnText.text = "보통 (NORMAL)"; break;
            }

            optShowFpsBtnText.text = GameSettings.ShowFps ? "ON" : "OFF";

            suppressOptionCallbacks = false;
        }

        private void CreateOptionSlider(
            Transform parent,
            string label,
            float offsetX,
            float anchorY,
            float minVal,
            float maxVal,
            out Slider slider,
            out Text valueText,
            UnityEngine.Events.UnityAction<float> onChanged)
        {
            Text lbl = CreateText(parent, label + "_Lbl", label, 16, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleLeft);
            SetRect(lbl.rectTransform, new Vector2(0.5f, anchorY), new Vector2(0.5f, anchorY), new Vector2(offsetX - 45f, 22f), new Vector2(350f, 24f));

            valueText = CreateText(parent, label + "_Val", "0", 17, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleRight);
            SetRect(valueText.rectTransform, new Vector2(0.5f, anchorY), new Vector2(0.5f, anchorY), new Vector2(offsetX + 170f, 22f), new Vector2(100f, 24f));

            GameObject sliderGo = new GameObject(label + "_Slider");
            sliderGo.transform.SetParent(parent, false);
            RectTransform rt = sliderGo.AddComponent<RectTransform>();
            SetRect(rt, new Vector2(0.5f, anchorY), new Vector2(0.5f, anchorY), new Vector2(offsetX, -10f), new Vector2(440f, 18f));

            GameObject bg = CreatePanel(sliderGo.transform, "Bg", GamePalette.Shadow);
            StretchFill(bg.GetComponent<RectTransform>());

            GameObject fillArea = new GameObject("FillArea");
            fillArea.transform.SetParent(sliderGo.transform, false);
            StretchFill(fillArea.AddComponent<RectTransform>());

            GameObject fill = CreatePanel(fillArea.transform, "Fill", GamePalette.PlayerTeam);
            StretchFill(fill.GetComponent<RectTransform>());

            GameObject handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(sliderGo.transform, false);
            StretchFill(handleArea.AddComponent<RectTransform>());

            GameObject handle = CreatePanel(handleArea.transform, "Handle", GamePalette.TextLight);
            handle.GetComponent<RectTransform>().sizeDelta = new Vector2(16f, 22f);

            slider = sliderGo.AddComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.minValue = minVal;
            slider.maxValue = maxVal;
            slider.onValueChanged.AddListener(onChanged);
        }

        private Text CreateOptionToggleRow(Transform parent, string label, float offsetX, float anchorY, UnityEngine.Events.UnityAction onClick)
        {
            return CreateOptionToggleRow(parent, label, offsetX, anchorY, onClick, out _);
        }

        private Text CreateOptionToggleRow(Transform parent, string label, float offsetX, float anchorY, UnityEngine.Events.UnityAction onClick, out Image swatch)
        {
            Text lbl = CreateText(parent, label + "_Lbl", label, 16, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleLeft);
            SetRect(lbl.rectTransform, new Vector2(0.5f, anchorY), new Vector2(0.5f, anchorY), new Vector2(offsetX - 85f, 0f), new Vector2(270f, 38f));

            Button btn = CreateButton(parent, label + "_Btn", "VALUE", GamePalette.Wall, GamePalette.TextLight, 15);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(0.5f, anchorY), new Vector2(0.5f, anchorY), new Vector2(offsetX + 135f, 0f), new Vector2(170f, 40f));
            btn.onClick.AddListener(onClick);

            GameObject swObj = CreatePanel(btn.transform, "Swatch", Color.clear);
            SetRect(swObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(12f, 22f));
            swatch = swObj.GetComponent<Image>();
            swatch.raycastTarget = false;

            return btn.GetComponentInChildren<Text>();
        }

        private void BuildMatchEndScreen()
        {
            matchEndPanel = CreatePanel(transform, "MatchEndPanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.88f));

            matchEndTitleText = CreateText(matchEndPanel.transform, "MatchEndTitle", "MATCH VICTORY", 76, FontStyle.Bold, GamePalette.PlayerTeam, TextAnchor.MiddleCenter);
            SetRect(matchEndTitleText.rectTransform, new Vector2(0.5f, 0.68f), new Vector2(0.5f, 0.68f), Vector2.zero, new Vector2(1000f, 110f));

            matchEndScoreText = CreateText(matchEndPanel.transform, "MatchEndScore", "5 — 2", 36, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(matchEndScoreText.rectTransform, new Vector2(0.5f, 0.56f), new Vector2(0.5f, 0.56f), Vector2.zero, new Vector2(800f, 54f));

            matchEndAugmentsText = CreateText(matchEndPanel.transform, "MatchEndAugs", "", 20, FontStyle.Normal, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(matchEndAugmentsText.rectTransform, new Vector2(0.5f, 0.46f), new Vector2(0.5f, 0.46f), Vector2.zero, new Vector2(1200f, 60f));

            Button againBtn = CreateButton(matchEndPanel.transform, "PlayAgainBtn", "PLAY AGAIN", GamePalette.PlayerTeam, GamePalette.Shadow, 26);
            SetRect(againBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.32f), new Vector2(0.5f, 0.32f), new Vector2(-170f, 0f), new Vector2(300f, 66f));
            againBtn.onClick.AddListener(() =>
            {
                if (NetworkDuelManager.Instance != null && NetworkDuelManager.Instance.IsOnlineActive)
                    NetworkDuelManager.Instance.ServerRequestRematch();
                else
                    roundManager.StartNewMatch();
            });

            Button titleBtn = CreateButton(matchEndPanel.transform, "BackTitleBtn", "TITLE SCREEN", GamePalette.CoverPrimary, GamePalette.TextLight, 24);
            SetRect(titleBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.32f), new Vector2(0.5f, 0.32f), new Vector2(170f, 0f), new Vector2(300f, 66f));
            titleBtn.onClick.AddListener(() =>
            {
                if (NetworkDuelManager.Instance != null && NetworkDuelManager.Instance.IsOnlineActive && SteamLobbyManager.Instance != null)
                    SteamLobbyManager.Instance.Disconnect();
                else
                    roundManager.EnterTitle();
            });
        }

        // ------------------------------------------------------------------
        // STEAM 1v1 MULTIPLAYER LOBBY & ONLINE MATCH HUD
        // ------------------------------------------------------------------
        private void BuildMultiplayerScreens()
        {
            multiplayerPanel = CreatePanel(transform, "MultiplayerPanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.90f));
            GameObject card = CreatePanel(multiplayerPanel.transform, "MpCard", GamePalette.PanelBg);
            SetRect(card.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(920f, 640f));

            Text hdr = CreateText(card.transform, "MpTitle", "ONLINE 1v1 MULTIPLAYER (STEAM · AppID 480)", 32, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(hdr.rectTransform, new Vector2(0.5f, 0.91f), new Vector2(0.5f, 0.91f), Vector2.zero, new Vector2(860f, 48f));

            mpStatusText = CreateText(card.transform, "MpStatus", "STEAM 상태 확인 중...", 17, FontStyle.Bold, GamePalette.HealthGood, TextAnchor.MiddleCenter);
            SetRect(mpStatusText.rectTransform, new Vector2(0.5f, 0.83f), new Vector2(0.5f, 0.83f), Vector2.zero, new Vector2(860f, 36f));

            // Row 1: Steam Host / Invite / Copy
            Button hostSteamBtn = CreateButton(card.transform, "HostSteamBtn", "스팀 1v1 방 만들기\n<size=13>Steam Lobby + FishySteamworks</size>", GamePalette.PlayerTeam, GamePalette.Shadow, 20);
            hostSteamBtn.GetComponentInChildren<Text>().supportRichText = true;
            SetRect(hostSteamBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.68f), new Vector2(0.5f, 0.68f), new Vector2(-210f, 0f), new Vector2(390f, 76f));
            hostSteamBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.HostSteamMatch();
            });

            Button inviteBtn = CreateButton(card.transform, "InviteSteamBtn", "스팀 친구 초대\n<size=13>Steam Overlay Invite</size>", GamePalette.Accent, GamePalette.Shadow, 20);
            inviteBtn.GetComponentInChildren<Text>().supportRichText = true;
            SetRect(inviteBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.68f), new Vector2(0.5f, 0.68f), new Vector2(210f, 0f), new Vector2(390f, 76f));
            inviteBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.OpenSteamInviteOverlay();
            });

            // Row 2: Join by Lobby ID / SteamID64
            Text joinLbl = CreateText(card.transform, "JoinLbl", "스팀 로비 ID 또는 호스트 SteamID64 입력 (LAN 접속 시 IP 입력):", 16, FontStyle.Bold, GamePalette.TextLight, TextAnchor.MiddleLeft);
            SetRect(joinLbl.rectTransform, new Vector2(0.5f, 0.53f), new Vector2(0.5f, 0.53f), new Vector2(0f, 0f), new Vector2(810f, 30f));

            mpJoinInput = CreateInputField(card.transform, "MpJoinInput", "로비 ID / SteamID64 또는 127.0.0.1");
            SetRect(mpJoinInput.GetComponent<RectTransform>(), new Vector2(0.5f, 0.45f), new Vector2(0.5f, 0.45f), new Vector2(-125f, 0f), new Vector2(560f, 52f));

            Button joinSteamBtn = CreateButton(card.transform, "JoinSteamBtn", "스팀 참가 (JOIN)", GamePalette.HealthGood, GamePalette.Shadow, 19);
            SetRect(joinSteamBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.45f), new Vector2(0.5f, 0.45f), new Vector2(285f, 0f), new Vector2(240f, 52f));
            joinSteamBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null && mpJoinInput != null)
                    SteamLobbyManager.Instance.JoinSteamById(mpJoinInput.text);
            });

            // Row 3: LAN / Localhost 1-PC Test (Tugboat fallback)
            Text lanLbl = CreateText(card.transform, "LanLbl", "로컬 1PC 테스트 (스팀 계정 1개로 빌드 2개 테스트 시):", 15, FontStyle.Normal, GamePalette.TextMuted, TextAnchor.MiddleLeft);
            SetRect(lanLbl.rectTransform, new Vector2(0.5f, 0.33f), new Vector2(0.5f, 0.33f), Vector2.zero, new Vector2(810f, 26f));

            Button lanHostBtn = CreateButton(card.transform, "LanHostBtn", "LAN 호스트 (127.0.0.1)", GamePalette.CardBg, GamePalette.TextLight, 17);
            SetRect(lanHostBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.25f), new Vector2(-210f, 0f), new Vector2(390f, 48f));
            lanHostBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.HostLanMatch();
            });

            Button lanJoinBtn = CreateButton(card.transform, "LanJoinBtn", "LAN 참가 (IP / 127.0.0.1)", GamePalette.CardBg, GamePalette.TextLight, 17);
            SetRect(lanJoinBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.25f), new Vector2(210f, 0f), new Vector2(390f, 48f));
            lanJoinBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null)
                    SteamLobbyManager.Instance.JoinLanMatch(mpJoinInput != null ? mpJoinInput.text : "127.0.0.1");
            });

            // Bottom close / copy buttons
            Button copyBtn = CreateButton(card.transform, "MpCopyIdBtn", "내 로비/스팀 ID 복사", GamePalette.CoverPrimary, GamePalette.TextLight, 17);
            SetRect(copyBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.10f), new Vector2(-150f, 0f), new Vector2(260f, 48f));
            copyBtn.onClick.AddListener(() =>
            {
                if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.CopyLobbyIdToClipboard();
            });

            Button closeBtn = CreateButton(card.transform, "MpCloseBtn", "닫기 / 돌아가기", GamePalette.EnemyTeam, GamePalette.TextLight, 18);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.10f), new Vector2(150f, 0f), new Vector2(260f, 48f));
            closeBtn.onClick.AddListener(CloseMultiplayer);

            multiplayerPanel.SetActive(false);

            // Waiting-for-opponent overlay (shown while Host waits for Player 2 to join)
            onlineWaitingPanel = CreatePanel(transform, "OnlineWaitingPanel", new Color(GamePalette.Shadow.r, GamePalette.Shadow.g, GamePalette.Shadow.b, 0.65f));
            GameObject wCard = CreatePanel(onlineWaitingPanel.transform, "WaitCard", GamePalette.PanelBg);
            SetRect(wCard.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 360f));

            Text wTitle = CreateText(wCard.transform, "WaitTitle", "1v1 상대 플레이어 대기 중...", 34, FontStyle.Bold, GamePalette.Accent, TextAnchor.MiddleCenter);
            SetRect(wTitle.rectTransform, new Vector2(0.5f, 0.80f), new Vector2(0.5f, 0.80f), Vector2.zero, new Vector2(720f, 52f));

            mpWaitingInfoText = CreateText(wCard.transform, "WaitInfo", "", 18, FontStyle.Normal, GamePalette.TextLight, TextAnchor.MiddleCenter);
            SetRect(mpWaitingInfoText.rectTransform, new Vector2(0.5f, 0.55f), new Vector2(0.5f, 0.55f), Vector2.zero, new Vector2(720f, 90f));

            Button wInvite = CreateButton(wCard.transform, "WaitInviteBtn", "스팀 친구 초대", GamePalette.Accent, GamePalette.Shadow, 19);
            SetRect(wInvite.GetComponent<RectTransform>(), new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), new Vector2(-235f, 0f), new Vector2(210f, 54f));
            wInvite.onClick.AddListener(() => { if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.OpenSteamInviteOverlay(); });

            Button wCopy = CreateButton(wCard.transform, "WaitCopyBtn", "로비 ID 복사", GamePalette.PlayerTeam, GamePalette.Shadow, 19);
            SetRect(wCopy.GetComponent<RectTransform>(), new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), Vector2.zero, new Vector2(210f, 54f));
            wCopy.onClick.AddListener(() => { if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.CopyLobbyIdToClipboard(); });

            Button wLeave = CreateButton(wCard.transform, "WaitLeaveBtn", "방 나가기", GamePalette.EnemyTeam, GamePalette.TextLight, 19);
            SetRect(wLeave.GetComponent<RectTransform>(), new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), new Vector2(235f, 0f), new Vector2(210f, 54f));
            wLeave.onClick.AddListener(() => { if (SteamLobbyManager.Instance != null) SteamLobbyManager.Instance.Disconnect(); });

            onlineWaitingPanel.SetActive(false);
        }

        private InputField CreateInputField(Transform parent, string name, string placeholderText)
        {
            GameObject go = CreatePanel(parent, name, GamePalette.Shadow);
            InputField field = go.AddComponent<InputField>();

            Text txt = CreateText(go.transform, "Text", "", 20, FontStyle.Normal, GamePalette.TextLight, TextAnchor.MiddleLeft);
            txt.supportRichText = false;
            txt.raycastTarget = true;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            txt.rectTransform.offsetMin = new Vector2(14f, 6f);
            txt.rectTransform.offsetMax = new Vector2(-14f, -6f);

            Text ph = CreateText(go.transform, "Placeholder", placeholderText, 18, FontStyle.Italic, GamePalette.TextMuted, TextAnchor.MiddleLeft);
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            ph.rectTransform.offsetMin = new Vector2(14f, 6f);
            ph.rectTransform.offsetMax = new Vector2(-14f, -6f);

            field.textComponent = txt;
            field.placeholder = ph;
            return field;
        }

        private void RefreshMultiplayerStatus()
        {
            if (SteamLobbyManager.Instance == null) return;
            if (mpStatusText != null)
            {
                mpStatusText.text = SteamLobbyManager.Instance.StatusMessage;
                mpStatusText.color = SteamLobbyManager.Instance.IsSteamInitialized ? GamePalette.HealthGood : GamePalette.Accent;
            }
            if (mpWaitingInfoText != null)
            {
                string code = SteamLobbyManager.Instance.CurrentLobbyCode;
                string modeStr = SteamLobbyManager.Instance.IsUsingSteamTransport
                    ? (string.IsNullOrEmpty(code) ? "스팀 릴레이 로비 준비 중..." : $"스팀 로비 ID: <b>{code}</b>\n(자동 복사됨 — 친구 초대 또는 ID 전달)")
                    : "LAN / 로컬 호스트 (127.0.0.1:7770)\n두 번째 클라이언트에서 [LAN 참가]를 눌러 접속하세요!";
                mpWaitingInfoText.supportRichText = true;
                mpWaitingInfoText.text = $"{modeStr}\n<size=15>{SteamLobbyManager.Instance.StatusMessage}</size>";
            }
        }

        private void BindLocalNetPlayerIfNeeded()
        {
            if (NetworkPlayerController.LocalPlayer == boundNetPlayer) return;
            UnbindLocalNetPlayer();
            boundNetPlayer = NetworkPlayerController.LocalPlayer;
            if (boundNetPlayer != null)
            {
                boundNetPlayer.OnLocalHitConfirm += HandleOnlineHitConfirm;
                boundNetPlayer.OnLocalDamaged += HandleOnlineLocalDamaged;
            }
        }

        private void UnbindLocalNetPlayer()
        {
            if (boundNetPlayer != null)
            {
                boundNetPlayer.OnLocalHitConfirm -= HandleOnlineHitConfirm;
                boundNetPlayer.OnLocalDamaged -= HandleOnlineLocalDamaged;
                boundNetPlayer = null;
            }
        }

        private void HandleOnlineHitConfirm(bool headshot, bool killed)
        {
            hitmarkerTimer = killed ? 0.28f : 0.16f;
            Color col = killed ? GamePalette.EnemyTeam : (headshot ? GamePalette.AccentBright : GamePalette.TextLight);
            if (hitmarkerLines != null)
            {
                for (int i = 0; i < hitmarkerLines.Length; i++)
                    hitmarkerLines[i].color = col;
            }
        }

        private void HandleOnlineLocalDamaged(float dmg, bool headshot)
        {
            damageFlashAlpha = Mathf.Clamp(damageFlashAlpha + 0.45f, 0f, 0.72f);
        }

        private void HandleOnlineStateChanged(OnlineMatchState ost)
        {
            if (ost == OnlineMatchState.Idle)
            {
                if (onlineWaitingPanel != null) onlineWaitingPanel.SetActive(false);
                UnbindLocalNetPlayer();
                if (roundManager != null) HandleStateChanged(roundManager.State);
                return;
            }

            titlePanel.SetActive(false);
            if (multiplayerPanel != null) multiplayerPanel.SetActive(false);
            if (optionsPanel != null) optionsPanel.SetActive(false);
            if (gunsmithPanel != null) { gunsmithPanel.SetActive(false); if (gunsmithPreview != null) gunsmithPreview.SetActive(false); }
            pausePanel.SetActive(false);

            if (onlineWaitingPanel != null) onlineWaitingPanel.SetActive(ost == OnlineMatchState.WaitingForOpponent);
            combatPanel.SetActive(ost == OnlineMatchState.Countdown || ost == OnlineMatchState.Playing || ost == OnlineMatchState.RoundEnd);
            draftPanel.SetActive(ost == OnlineMatchState.LoadoutDraft);
            matchEndPanel.SetActive(ost == OnlineMatchState.MatchEnd);

            RefreshMultiplayerStatus();
            RefreshOnlineMatchData();

            if (ost == OnlineMatchState.LoadoutDraft)
                RefreshOnlineDraftUI();
            else if (ost == OnlineMatchState.MatchEnd)
                RefreshOnlineMatchEndUI();
            else if (ost == OnlineMatchState.RoundEnd && NetworkDuelManager.Instance != null)
            {
                int mySlot = NetworkPlayerController.LocalPlayer != null ? NetworkPlayerController.LocalPlayer.PlayerSlot.Value : 0;
                bool iWon = NetworkDuelManager.Instance.LastRoundWinnerSlot.Value == mySlot;
                centerBannerText.gameObject.SetActive(true);
                centerBannerText.text = iWon
                    ? $"ROUND {NetworkDuelManager.Instance.RoundNumber.Value} WON\n<size=24>OPPONENT ELIMINATED</size>"
                    : $"ROUND {NetworkDuelManager.Instance.RoundNumber.Value} LOST\n<size=24>ELIMINATED</size>";
                centerBannerText.color = iWon ? GamePalette.PlayerTeam : GamePalette.EnemyTeam;
            }
        }

        private void RefreshOnlineMatchData()
        {
            NetworkDuelManager dm = NetworkDuelManager.Instance;
            if (dm == null || !dm.IsOnlineActive) return;

            playerScoreText.text = dm.HostScore.Value.ToString();
            botScoreText.text = dm.ClientScore.Value.ToString();
            roundHeaderText.text = $"ONLINE 1v1  ·  ROUND {dm.RoundNumber.Value}  ·  FIRST TO {dm.winsRequired}";
            botInfoText.text = $"{dm.HostName.Value}  VS  {dm.ClientName.Value}";

            if (dm.State == OnlineMatchState.LoadoutDraft)
                RefreshOnlineDraftUI();

            RefreshOnlineActiveAugments();
        }

        private void RefreshOnlineActiveAugments()
        {
            NetworkPlayerController lp = NetworkPlayerController.LocalPlayer;
            if (lp == null || lp.augmentLoadout == null || activeAugmentsText == null) return;
            var acq = lp.augmentLoadout.Acquired;
            if (acq.Count == 0)
            {
                activeAugmentsText.text = "AUGMENTS: NONE";
                return;
            }
            Dictionary<string, int> counts = new Dictionary<string, int>();
            for (int i = 0; i < acq.Count; i++)
                counts[acq[i].badgeCode] = counts.TryGetValue(acq[i].badgeCode, out int c) ? c + 1 : 1;
            StringBuilder sb = new StringBuilder("AUGMENTS: ");
            bool first = true;
            foreach (var kv in counts)
            {
                if (!first) sb.Append("  ·  ");
                sb.Append(kv.Key).Append(" x").Append(kv.Value);
                first = false;
            }
            activeAugmentsText.text = sb.ToString();
        }

        private void UpdateOnlineCombatHud(float dt)
        {
            NetworkDuelManager dm = NetworkDuelManager.Instance;
            NetworkPlayerController lp = NetworkPlayerController.LocalPlayer;
            if (dm == null) return;

            if (dm.State == OnlineMatchState.Countdown)
            {
                centerBannerText.gameObject.SetActive(true);
                int sec = Mathf.Max(1, Mathf.CeilToInt(dm.CountdownRemaining.Value));
                centerBannerText.text = $"ROUND {dm.RoundNumber.Value}\n<size=68>{sec}</size>";
                centerBannerText.color = GamePalette.Accent;
            }
            else if (dm.State == OnlineMatchState.Playing)
            {
                centerBannerText.gameObject.SetActive(false);
            }

            if (lp != null)
            {
                float curHp = lp.SyncedHealth.Value;
                displayedHealth = Mathf.Lerp(displayedHealth, curHp, dt * 12f);
                float maxHp = 200f + (lp.augmentLoadout != null ? lp.augmentLoadout.Modifiers.bonusMaxHealth : 0f);
                float ratio = Mathf.Clamp01(displayedHealth / Mathf.Max(1f, maxHp));
                healthFillImage.fillAmount = ratio;
                healthFillImage.color = ratio > 0.35f ? GamePalette.HealthGood : GamePalette.EnemyTeam;
                healthNumberText.text = Mathf.CeilToInt(curHp).ToString();

                WeaponController wc = lp.weaponController;
                if (wc != null && wc.CurrentWeapon != null)
                {
                    WeaponData w = wc.CurrentWeapon;
                    weaponTagText.text = w.shortTag;
                    weaponNameText.text = w.weaponName;
                    int maxMag = wc.EffectiveMagazineSize;
                    ammoText.text = wc.IsReloading ? "RELOADING..." : $"{wc.CurrentAmmo} <size=20>/ {maxMag}</size>";
                    ammoText.color = wc.CurrentAmmo <= Mathf.Max(1, maxMag / 5) ? GamePalette.EnemyTeam : GamePalette.TextLight;
                    reloadBarRoot.SetActive(wc.IsReloading);
                    if (wc.IsReloading) reloadFillImage.fillAmount = wc.ReloadProgress;

                    slideBuffText.gameObject.SetActive(wc.IsOvercharged);
                    if (wc.IsOvercharged) slideBuffText.text = $"OVERCHARGE {wc.OverchargeRemaining:0.0}s";

                    bool scoped = wc.IsScopedIn;
                    sniperScopeOverlay.SetActive(scoped);
                    float chAlpha = scoped ? 0f : Mathf.Clamp01(1f - wc.AdsBlend * 1.85f);
                    if (crosshairGroup != null) crosshairGroup.alpha = chAlpha;
                    crosshairRoot.gameObject.SetActive(chAlpha > 0.01f);

                    float targetSpread = 10f + w.hipSpreadDeg * 3.8f + lp.NormalizedMoveSpeed * 12f;
                    targetSpread = Mathf.Lerp(targetSpread, 4f, wc.AdsBlend);
                    crosshairSpreadVisual = Mathf.Lerp(crosshairSpreadVisual, targetSpread, dt * 14f);
                    chTop.anchoredPosition = new Vector2(0f, crosshairSpreadVisual);
                    chBottom.anchoredPosition = new Vector2(0f, -crosshairSpreadVisual);
                    chLeft.anchoredPosition = new Vector2(-crosshairSpreadVisual, 0f);
                    chRight.anchoredPosition = new Vector2(crosshairSpreadVisual, 0f);
                }
            }

            if (hitmarkerTimer > 0f)
            {
                hitmarkerTimer -= dt;
                hitmarkerGroup.alpha = Mathf.Clamp01(hitmarkerTimer / 0.14f);
            }
            else hitmarkerGroup.alpha = 0f;

            if (damageFlashAlpha > 0f)
            {
                damageFlashAlpha = Mathf.Max(0f, damageFlashAlpha - dt * 1.9f);
                Color vc = GamePalette.EnemyTeam;
                vc.a = damageFlashAlpha * 0.45f;
                damageVignette.color = vc;
            }
        }

        private void HandleOnlineDraftShortcuts()
        {
            NetworkPlayerController lp = NetworkPlayerController.LocalPlayer;
            if (lp == null || roundManager == null) return;
            for (int i = 0; i < 6 && i < roundManager.allWeapons.Count; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    lp.ServerSelectWeapon(i);
                    break;
                }
            }
        }

        private void RefreshOnlineDraftUI()
        {
            NetworkDuelManager dm = NetworkDuelManager.Instance;
            NetworkPlayerController lp = NetworkPlayerController.LocalPlayer;
            if (dm == null || roundManager == null) return;

            int mySlot = lp != null ? lp.PlayerSlot.Value : 0;
            bool myWon = dm.LastRoundWinnerSlot.Value == mySlot;
            bool myReady = mySlot == 0 ? dm.HostDraftReady.Value : dm.ClientDraftReady.Value;
            bool oppReady = mySlot == 0 ? dm.ClientDraftReady.Value : dm.HostDraftReady.Value;

            draftHeaderText.text = myWon
                ? $"ROUND {dm.RoundNumber.Value} VICTORY  —  ONLINE LOADOUT & AUGMENT DRAFT"
                : $"ROUND {dm.RoundNumber.Value} DEFEAT  —  ONLINE LOADOUT & AUGMENT DRAFT";
            draftHeaderText.color = myWon ? GamePalette.PlayerTeam : GamePalette.Accent;
            draftBotStatusText.text = myReady
                ? "선택 완료! 상대 플레이어의 증강 선택을 기다리는 중..."
                : (oppReady ? "상대방 선택 완료! 무기 & 증강을 선택하면 바로 다음 라운드 시작" : $"{dm.HostName.Value} VS {dm.ClientName.Value} — 무기 교체 후 증강 1개 선택");

            int selWepIdx = lp != null ? lp.WeaponIndex.Value : 0;
            for (int i = 0; i < weaponButtons.Count; i++)
            {
                if (i < roundManager.allWeapons.Count)
                {
                    int capturedIdx = i;
                    WeaponData w = roundManager.allWeapons[i];
                    bool isSel = i == selWepIdx;
                    weaponButtons[i].gameObject.SetActive(true);
                    weaponButtonBgs[i].color = isSel ? GamePalette.PlayerTeam : GamePalette.CardBg;
                    Text label = weaponButtons[i].GetComponentInChildren<Text>();
                    label.text = $"<size=22><b>[{i + 1}] {w.shortTag}</b></size>\n<size=14>{w.weaponName}</size>";
                    label.color = isSel ? GamePalette.Shadow : GamePalette.TextLight;
                    weaponButtons[i].onClick.RemoveAllListeners();
                    weaponButtons[i].onClick.AddListener(() =>
                    {
                        if (NetworkPlayerController.LocalPlayer != null)
                        {
                            NetworkPlayerController.LocalPlayer.ServerSelectWeapon(capturedIdx);
                            if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                        }
                    });
                }
                else weaponButtons[i].gameObject.SetActive(false);
            }

            for (int i = 0; i < augmentButtons.Count; i++)
            {
                if (i < dm.LocalDraftChoices.Count)
                {
                    AugmentData aug = dm.LocalDraftChoices[i];
                    int augCatalogIdx = roundManager.allAugments.IndexOf(aug);
                    augmentButtons[i].gameObject.SetActive(true);
                    augmentButtons[i].interactable = !myReady;
                    int stacks = lp != null && lp.augmentLoadout != null ? lp.augmentLoadout.GetStackCount(aug.augmentType) : 0;
                    augmentBadgeTexts[i].text = stacks > 0 ? $"{aug.badgeCode}  (STACK {stacks} → {stacks + 1})" : aug.badgeCode;
                    augmentTitleTexts[i].text = aug.displayName;
                    augmentDescTexts[i].text = aug.description;
                    augmentAccentStripes[i].color = aug.accentColor;

                    augmentButtons[i].onClick.RemoveAllListeners();
                    augmentButtons[i].onClick.AddListener(() =>
                    {
                        if (GameAudio.Instance != null) GameAudio.Instance.PlayUiClick();
                        dm.ServerPickAugmentAndReady(augCatalogIdx);
                    });
                }
                else augmentButtons[i].gameObject.SetActive(false);
            }
        }

        private void RefreshOnlineMatchEndUI()
        {
            NetworkDuelManager dm = NetworkDuelManager.Instance;
            NetworkPlayerController lp = NetworkPlayerController.LocalPlayer;
            if (dm == null) return;

            int mySlot = lp != null ? lp.PlayerSlot.Value : 0;
            bool won = (mySlot == 0 && dm.HostScore.Value >= dm.winsRequired) || (mySlot == 1 && dm.ClientScore.Value >= dm.winsRequired);
            matchEndTitleText.text = won ? "ONLINE MATCH VICTORY" : "ONLINE MATCH DEFEAT";
            matchEndTitleText.color = won ? GamePalette.PlayerTeam : GamePalette.EnemyTeam;
            matchEndScoreText.text = $"{dm.HostName.Value}  {dm.HostScore.Value}  —  {dm.ClientScore.Value}  {dm.ClientName.Value}";
            matchEndAugmentsText.text = "PLAY AGAIN으로 바로 리매치하거나 TITLE SCREEN으로 나갈 수 있습니다.";
        }

        // ------------------------------------------------------------------
        // UI Helpers
        // ------------------------------------------------------------------
        private RectTransform CreateCrosshairTick(Transform parent, string name, Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Image img = go.AddComponent<Image>();
            img.sprite = solidSprite;
            img.color = GamePalette.TextLight;
            img.raycastTarget = false;
            img.rectTransform.sizeDelta = size;
            return img.rectTransform;
        }

        private GameObject CreatePanel(Transform parent, string name, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Image img = go.AddComponent<Image>();
            img.sprite = solidSprite;
            img.color = color;
            StretchFill(img.rectTransform);
            return go;
        }

        private Text CreateText(Transform parent, string name, string content, int fontSize, FontStyle style, Color color, TextAnchor align)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Text txt = go.AddComponent<Text>();
            txt.font = uiFont;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }

        private Button CreateButton(Transform parent, string name, string label, Color bgColor, Color textColor, int fontSize)
        {
            GameObject go = CreatePanel(parent, name, bgColor);
            Button btn = go.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            cb.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            btn.colors = cb;

            Text t = CreateText(go.transform, "Label", label, fontSize, FontStyle.Bold, textColor, TextAnchor.MiddleCenter);
            StretchFill(t.rectTransform);
            return btn;
        }

        private static void StretchFill(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
        }

        private static Font LoadSafeFont()
        {
            Font osFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Segoe UI", "Arial" }, 28);
            if (osFont != null) return osFont;
            Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f != null) return f;
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        private static Sprite CreateWhiteSprite()
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
        }
    }
}
