using System;
using System.IO;
using FishNet.Managing;
using FishNet.Transporting;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;
using Steamworks;
using UnityEngine;

namespace AugmentedFPS.Networking
{
    /// <summary>
    /// Manages Steamworks initialization (Test AppID 480 / Spacewar via steam_appid.txt),
    /// Steam Lobbies (Create, Friend Invite Overlay, Join by Lobby ID or Host SteamID64),
    /// and FishNet Multipass switching between FishySteamworks (Steam Relay) and Tugboat (LAN/Localhost testing).
    /// </summary>
    public class SteamLobbyManager : MonoBehaviour
    {
        public static SteamLobbyManager Instance { get; private set; }

        [Header("FishNet References")]
        public NetworkManager networkManager;
        public Multipass multipass;
        public FishySteamworks.FishySteamworks steamTransport;
        public Tugboat tugboatTransport;
        public FishNet.Object.NetworkObject duelManagerPrefab;

        public bool IsSteamInitialized { get; private set; }
        public string LocalSteamName { get; private set; } = "PLAYER";
        public ulong LocalSteamId { get; private set; }
        public CSteamID CurrentLobbyId { get; private set; } = CSteamID.Nil;
        public string CurrentLobbyCode => CurrentLobbyId.IsValid() ? CurrentLobbyId.m_SteamID.ToString() : string.Empty;
        public string StatusMessage { get; private set; } = "READY";
        public bool IsUsingSteamTransport { get; private set; } = true;

        public event Action OnStatusChanged;

        private const string LobbyKeyHostAddress = "HostAddress";
        private const string LobbyKeyGameTag = "AugmentedFPS_1v1";

        private Callback<LobbyCreated_t> cbLobbyCreated;
        private Callback<GameLobbyJoinRequested_t> cbJoinRequested;
        private Callback<LobbyEnter_t> cbLobbyEntered;

        private bool pendingSteamHost;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            if (networkManager == null) networkManager = GetComponent<NetworkManager>();
            if (multipass == null) multipass = GetComponent<Multipass>();
            if (steamTransport == null) steamTransport = GetComponent<FishySteamworks.FishySteamworks>();
            if (tugboatTransport == null) tugboatTransport = GetComponent<Tugboat>();

            TryInitializeSteam();
        }

        private void Start()
        {
            if (networkManager != null)
            {
                networkManager.ClientManager.OnClientConnectionState += HandleClientConnectionState;
                networkManager.ServerManager.OnServerConnectionState += HandleServerConnectionState;
            }
        }

        private void OnDestroy()
        {
            if (networkManager != null)
            {
                networkManager.ClientManager.OnClientConnectionState -= HandleClientConnectionState;
                networkManager.ServerManager.OnServerConnectionState -= HandleServerConnectionState;
            }
        }

        private void OnApplicationQuit()
        {
            LeaveLobbyInternal();
            if (IsSteamInitialized)
            {
                try { SteamAPI.Shutdown(); } catch { }
                IsSteamInitialized = false;
            }
        }

        private void Update()
        {
            if (IsSteamInitialized)
            {
                SteamAPI.RunCallbacks();
            }
        }

        public void TryInitializeSteam()
        {
            if (IsSteamInitialized) return;
            try
            {
                // Ensure Steamworks knows Test AppID 480 (Spacewar) even in standalone builds without manual copy
                EnsureSteamAppIdAvailable("480");

                if (!Packsize.Test())
                    Debug.LogWarning("[SteamLobbyManager] Steamworks Packsize test mismatch.");

                if (SteamAPI.Init())
                {
                    IsSteamInitialized = true;
                    LocalSteamId = SteamUser.GetSteamID().m_SteamID;
                    LocalSteamName = SteamFriends.GetPersonaName();
                    if (string.IsNullOrWhiteSpace(LocalSteamName)) LocalSteamName = "STEAM_PLAYER";

                    cbLobbyCreated = Callback<LobbyCreated_t>.Create(OnLobbyCreated);
                    cbJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
                    cbLobbyEntered = Callback<LobbyEnter_t>.Create(OnLobbyEntered);

                    SetStatus($"STEAM 연결됨: {LocalSteamName} (AppID {SteamUtils.GetAppID()})");
                    Debug.Log($"[SteamLobbyManager] Steamworks initialized! User={LocalSteamName}, SteamID={LocalSteamId}, AppID={SteamUtils.GetAppID()}");
                }
                else
                {
                    IsSteamInitialized = false;
                    LocalSteamName = "LOCAL_PLAYER";
                    SetStatus("Steam 연결 실패 — 스팀 로그인 확인 또는 LAN 테스트 사용");
                    Debug.LogWarning("[SteamLobbyManager] SteamAPI.Init() returned false. Ensure Steam is logged in and steam_appid.txt (480) is next to the .exe.");
                }
            }
            catch (Exception ex)
            {
                IsSteamInitialized = false;
                LocalSteamName = "LOCAL_PLAYER";
                SetStatus("Steam 초기화 불가 — LAN 테스트 모드 사용 가능");
                Debug.LogWarning($"[SteamLobbyManager] Steam init exception: {ex.Message}");
            }
        }

        private static void EnsureSteamAppIdAvailable(string appId)
        {
            try
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId")))
                    Environment.SetEnvironmentVariable("SteamAppId", appId);
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")))
                    Environment.SetEnvironmentVariable("SteamGameId", appId);

#if !UNITY_EDITOR
                string exeDir = Directory.GetParent(Application.dataPath)?.FullName;
                if (!string.IsNullOrEmpty(exeDir))
                {
                    string appIdPath = Path.Combine(exeDir, "steam_appid.txt");
                    if (!File.Exists(appIdPath))
                        File.WriteAllText(appIdPath, appId + "\n");
                }
#endif
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // STEAM 1v1 HOST / INVITE / JOIN (AppID 480 + FishySteamworks Relay)
        // ------------------------------------------------------------------
        public void HostSteamMatch()
        {
            if (!IsSteamInitialized)
            {
                SetStatus("Steam 클라이언트를 먼저 실행하고 로그인해 주세요! (또는 LAN 호스트 사용)");
                return;
            }

            if (networkManager == null || multipass == null || steamTransport == null)
            {
                SetStatus("NetworkManager / FishySteamworks 설정을 찾을 수 없습니다.");
                return;
            }

            Disconnect(keepStatus: true);
            IsUsingSteamTransport = true;
            pendingSteamHost = true;
            multipass.SetClientTransport(steamTransport);

            SetStatus("스팀 1v1 로비 생성 중...");
            SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, 2);
        }

        public void OpenSteamInviteOverlay()
        {
            if (!IsSteamInitialized)
            {
                SetStatus("Steam이 실행되어 있지 않습니다.");
                return;
            }

            if (CurrentLobbyId.IsValid())
            {
                SteamFriends.ActivateGameOverlayInviteDialog(CurrentLobbyId);
                SetStatus("스팀 친구 초대 오버레이를 열었습니다.");
            }
            else
            {
                SetStatus("먼저 [스팀 방 만들기]로 로비를 생성해 주세요.");
            }
        }

        public void CopyLobbyIdToClipboard()
        {
            if (CurrentLobbyId.IsValid())
            {
                GUIUtility.systemCopyBuffer = CurrentLobbyCode;
                SetStatus($"로비 ID 복사 완료: {CurrentLobbyCode}");
            }
            else if (IsSteamInitialized && LocalSteamId != 0)
            {
                GUIUtility.systemCopyBuffer = LocalSteamId.ToString();
                SetStatus($"내 SteamID64 복사 완료: {LocalSteamId}");
            }
        }

        public void JoinSteamById(string rawInput)
        {
            if (!IsSteamInitialized)
            {
                SetStatus("Steam 클라이언트를 먼저 실행하고 로그인해 주세요!");
                return;
            }

            string trimmed = (rawInput ?? string.Empty).Trim();
            if (!ulong.TryParse(trimmed, out ulong parsedId) || parsedId == 0)
            {
                SetStatus("유효한 스팀 로비 ID 또는 호스트 SteamID64(숫자)를 입력해 주세요.");
                return;
            }

            Disconnect(keepStatus: true);
            IsUsingSteamTransport = true;
            pendingSteamHost = false;
            multipass.SetClientTransport(steamTransport);

            CSteamID cId = new CSteamID(parsedId);
            if (cId.IsLobby())
            {
                SetStatus($"스팀 로비({parsedId}) 참가 중...");
                SteamMatchmaking.JoinLobby(cId);
            }
            else
            {
                // Direct Host SteamID64 connection over Steam Relay
                SetStatus($"호스트({parsedId})에 스팀 릴레이 연결 중...");
                steamTransport.SetClientAddress(trimmed);
                networkManager.ClientManager.StartConnection(trimmed);
            }
        }

        private void OnLobbyCreated(LobbyCreated_t callback)
        {
            if (callback.m_eResult != EResult.k_EResultOK)
            {
                pendingSteamHost = false;
                SetStatus($"스팀 로비 생성 실패: {callback.m_eResult}");
                return;
            }

            CurrentLobbyId = new CSteamID(callback.m_ulSteamIDLobby);
            string hostSteamId = SteamUser.GetSteamID().m_SteamID.ToString();
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, LobbyKeyHostAddress, hostSteamId);
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, "game", LobbyKeyGameTag);
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, "name", $"{LocalSteamName}'s 1v1");

            GUIUtility.systemCopyBuffer = CurrentLobbyCode;

            multipass.SetClientTransport(steamTransport);
            steamTransport.SetClientAddress(hostSteamId);

            // Start FishySteamworks transport specifically (index 0) + local Host Client
            multipass.StartConnection(server: true, index: 0);
            networkManager.ClientManager.StartConnection(hostSteamId);

            SetStatus($"스팀 방 생성 완료! 로비 ID(복사됨): {CurrentLobbyCode} — 상대 대기 중");
            Debug.Log($"[SteamLobbyManager] Steam Lobby Created: {CurrentLobbyCode}, HostSteamID={hostSteamId}");
        }

        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t callback)
        {
            Debug.Log($"[SteamLobbyManager] Steam Friend Invite accepted -> Joining Lobby {callback.m_steamIDLobby}");
            Disconnect(keepStatus: true);
            IsUsingSteamTransport = true;
            pendingSteamHost = false;
            if (multipass != null && steamTransport != null)
                multipass.SetClientTransport(steamTransport);

            SetStatus("스팀 친구 초대 수락 — 로비 참가 중...");
            SteamMatchmaking.JoinLobby(callback.m_steamIDLobby);
        }

        private void OnLobbyEntered(LobbyEnter_t callback)
        {
            CurrentLobbyId = new CSteamID(callback.m_ulSteamIDLobby);
            if (pendingSteamHost || networkManager.IsServerStarted)
            {
                pendingSteamHost = false;
                return;
            }

            string hostAddress = SteamMatchmaking.GetLobbyData(CurrentLobbyId, LobbyKeyHostAddress);
            if (string.IsNullOrEmpty(hostAddress))
            {
                SetStatus("로비에서 호스트 정보를 찾지 못했습니다.");
                return;
            }

            multipass.SetClientTransport(steamTransport);
            steamTransport.SetClientAddress(hostAddress);
            networkManager.ClientManager.StartConnection(hostAddress);
            SetStatus($"스팀 로비 입장 완료 — 호스트({hostAddress}) 연결 중...");
        }

        // ------------------------------------------------------------------
        // LAN / LOCALHOST 1v1 (Tugboat — 1-PC Two-Build Testing Without 2 Steam Accounts)
        // ------------------------------------------------------------------
        public void HostLanMatch()
        {
            if (networkManager == null || multipass == null || tugboatTransport == null)
            {
                SetStatus("Tugboat Transport 설정을 찾을 수 없습니다.");
                return;
            }

            Disconnect(keepStatus: true);
            IsUsingSteamTransport = false;
            pendingSteamHost = false;
            multipass.SetClientTransport(tugboatTransport);
            tugboatTransport.SetClientAddress("127.0.0.1");

            // Start Tugboat server (index 1) + local Host Client
            multipass.StartConnection(server: true, index: 1);
            networkManager.ClientManager.StartConnection("127.0.0.1");
            SetStatus("LAN / 로컬 호스트 시작됨 (127.0.0.1:7770) — 상대 접속 대기 중");
        }

        public void JoinLanMatch(string ipAddress)
        {
            if (networkManager == null || multipass == null || tugboatTransport == null)
            {
                SetStatus("Tugboat Transport 설정을 찾을 수 없습니다.");
                return;
            }

            string addr = string.IsNullOrWhiteSpace(ipAddress) ? "127.0.0.1" : ipAddress.Trim();
            Disconnect(keepStatus: true);
            IsUsingSteamTransport = false;
            pendingSteamHost = false;
            multipass.SetClientTransport(tugboatTransport);
            tugboatTransport.SetClientAddress(addr);
            networkManager.ClientManager.StartConnection(addr);
            SetStatus($"LAN 접속 시도 중 ({addr}:7770)...");
        }

        public void Disconnect(bool keepStatus = false)
        {
            pendingSteamHost = false;
            LeaveLobbyInternal();

            if (networkManager != null)
            {
                if (networkManager.ClientManager != null && networkManager.ClientManager.Started)
                    networkManager.ClientManager.StopConnection();
                if (multipass != null)
                {
                    if (multipass.GetConnectionState(server: true, transportIndex: 0) != LocalConnectionState.Stopped)
                        multipass.StopConnection(server: true, index: 0);
                    if (multipass.GetConnectionState(server: true, transportIndex: 1) != LocalConnectionState.Stopped)
                        multipass.StopConnection(server: true, index: 1);
                }
            }

            if (!keepStatus)
                SetStatus(IsSteamInitialized ? $"STEAM 연결됨: {LocalSteamName}" : "연결 종료됨");
        }

        private void LeaveLobbyInternal()
        {
            if (IsSteamInitialized && CurrentLobbyId.IsValid())
            {
                try { SteamMatchmaking.LeaveLobby(CurrentLobbyId); } catch { }
            }
            CurrentLobbyId = CSteamID.Nil;
        }

        private void HandleServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                if (NetworkDuelManager.Instance == null && duelManagerPrefab != null && networkManager != null)
                {
                    FishNet.Object.NetworkObject nob = Instantiate(duelManagerPrefab);
                    networkManager.ServerManager.Spawn(nob);
                }
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                LeaveLobbyInternal();
            }
            OnStatusChanged?.Invoke();
        }

        private void HandleClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                if (!networkManager.IsServerStarted)
                    SetStatus("서버 연결 성공! 1v1 매치 준비 중...");
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                if (!pendingSteamHost)
                    SetStatus(IsSteamInitialized ? $"연결 종료 — STEAM: {LocalSteamName}" : "연결 종료됨");
            }
            OnStatusChanged?.Invoke();
        }

        private void SetStatus(string msg)
        {
            StatusMessage = msg;
            OnStatusChanged?.Invoke();
        }
    }
}
