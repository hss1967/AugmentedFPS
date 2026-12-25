using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using UnityEngine;
using AugmentedFPS.Combat;
using AugmentedFPS.Core;
using AugmentedFPS.Match;

namespace AugmentedFPS.Networking
{
    public enum OnlineMatchState
    {
        Idle = 0,
        WaitingForOpponent = 1,
        Countdown = 2,
        Playing = 3,
        RoundEnd = 4,
        LoadoutDraft = 5,
        MatchEnd = 6
    }

    /// <summary>
    /// Server-authoritative 1v1 Multiplayer Match State Machine over FishNet v4 + FishySteamworks.
    /// Synchronizes map selection (Killhouse / Overpass 3-Lane 2F), First-to-5 rounds,
    /// alternating Spawn A/B sides, 200 HP combat, and simultaneous Weapon + Augment Drafts!
    /// </summary>
    public class NetworkDuelManager : NetworkBehaviour
    {
        public static NetworkDuelManager Instance { get; private set; }

        [Header("References")]
        public NetworkObject playerPrefab;
        public int winsRequired = 5;
        public float countdownDuration = 3f;

        // FishNet v4 SyncVars
        public readonly SyncVar<int> NetStateInt = new SyncVar<int>((int)OnlineMatchState.Idle);
        public readonly SyncVar<int> HostScore = new SyncVar<int>(0);
        public readonly SyncVar<int> ClientScore = new SyncVar<int>(0);
        public readonly SyncVar<int> RoundNumber = new SyncVar<int>(1);
        public readonly SyncVar<int> SelectedMapIndex = new SyncVar<int>(1);
        public readonly SyncVar<float> CountdownRemaining = new SyncVar<float>(0f);
        public readonly SyncVar<int> LastRoundWinnerSlot = new SyncVar<int>(-1);
        public readonly SyncVar<string> HostName = new SyncVar<string>("HOST");
        public readonly SyncVar<string> ClientName = new SyncVar<string>("WAITING...");
        public readonly SyncVar<bool> HostDraftReady = new SyncVar<bool>(false);
        public readonly SyncVar<bool> ClientDraftReady = new SyncVar<bool>(false);

        public OnlineMatchState State => (OnlineMatchState)NetStateInt.Value;
        public bool IsOnlineActive => IsSpawned && NetworkManager != null && (IsClientStarted || IsServerStarted);

        public static event Action<NetworkDuelManager> OnInstanceSpawned;
        public List<AugmentData> LocalDraftChoices { get; } = new List<AugmentData>();
        public event Action<OnlineMatchState> OnOnlineStateChanged;
        public event Action OnOnlineDataChanged;

        private readonly Dictionary<int, NetworkPlayerController> serverPlayersBySlot = new Dictionary<int, NetworkPlayerController>();
        private readonly Dictionary<int, List<int>> serverAugmentsBySlot = new Dictionary<int, List<int>>();
        private readonly Dictionary<int, NetworkConnection> serverConnsBySlot = new Dictionary<int, NetworkConnection>();
        private Coroutine serverRoutine;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            NetStateInt.OnChange += HandleStateSyncChanged;
            HostScore.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            ClientScore.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            RoundNumber.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            HostName.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            ClientName.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            HostDraftReady.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            ClientDraftReady.OnChange += (_, __, ___) => OnOnlineDataChanged?.Invoke();
            SelectedMapIndex.OnChange += HandleMapSyncChanged;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            serverPlayersBySlot.Clear();
            serverAugmentsBySlot.Clear();
            serverConnsBySlot.Clear();
            serverAugmentsBySlot[0] = new List<int>();
            serverAugmentsBySlot[1] = new List<int>();

            HostScore.Value = 0;
            ClientScore.Value = 0;
            RoundNumber.Value = 1;
            LastRoundWinnerSlot.Value = -1;
            HostDraftReady.Value = false;
            ClientDraftReady.Value = false;
            ClientName.Value = "WAITING...";

            if (RoundManager.Instance != null)
                SelectedMapIndex.Value = RoundManager.Instance.ActiveMapIndex;

            NetStateInt.Value = (int)OnlineMatchState.WaitingForOpponent;

            ServerManager.OnRemoteConnectionState += HandleRemoteConnectionState;
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            StopServerRoutine();
            if (ServerManager != null)
                ServerManager.OnRemoteConnectionState -= HandleRemoteConnectionState;
            serverPlayersBySlot.Clear();
            serverConnsBySlot.Clear();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            Instance = this;
            OnInstanceSpawned?.Invoke(this);
            SetOfflineActorsActive(false);

            if (RoundManager.Instance != null)
            {
                RoundManager.Instance.SelectMap(SelectedMapIndex.Value, playSound: false);
                RoundManager.Instance.SetTitleCameraActive(State == OnlineMatchState.WaitingForOpponent);
            }

            OnOnlineStateChanged?.Invoke(State);
            OnOnlineDataChanged?.Invoke();
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            SetOfflineActorsActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (RoundManager.Instance != null)
                RoundManager.Instance.EnterTitle();
            OnOnlineStateChanged?.Invoke(OnlineMatchState.Idle);
            OnOnlineDataChanged?.Invoke();
        }

        private void HandleRemoteConnectionState(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Started)
            {
                int slot = !serverConnsBySlot.ContainsKey(0) ? 0 : (!serverConnsBySlot.ContainsKey(1) ? 1 : -1);
                if (slot < 0)
                {
                    conn.Disconnect(immediately: false);
                    return;
                }

                serverConnsBySlot[slot] = conn;
                SpawnPlayerForConnection(conn, slot);
            }
            else if (args.ConnectionState == RemoteConnectionState.Stopped)
            {
                int removedSlot = -1;
                foreach (var kv in serverConnsBySlot)
                {
                    if (kv.Value == conn) { removedSlot = kv.Key; break; }
                }
                if (removedSlot >= 0)
                {
                    serverConnsBySlot.Remove(removedSlot);
                    serverPlayersBySlot.Remove(removedSlot);
                    if (removedSlot == 1) ClientName.Value = "WAITING...";
                    StopServerRoutine();
                    NetStateInt.Value = (int)OnlineMatchState.WaitingForOpponent;
                    SetAllControlsEnabled(false);
                }
            }
        }

        [Server]
        private void SpawnPlayerForConnection(NetworkConnection conn, int slot)
        {
            if (playerPrefab == null)
            {
                Debug.LogError("[NetworkDuelManager] playerPrefab is not assigned!");
                return;
            }

            Transform sp = GetSpawnPointForSlot(slot, RoundNumber.Value);
            Vector3 pos = sp != null ? sp.position : new Vector3(0f, 0.2f, slot == 0 ? -15f : 15f);
            Quaternion rot = sp != null ? sp.rotation : Quaternion.Euler(0f, slot == 0 ? 0f : 180f, 0f);

            NetworkObject nob = Instantiate(playerPrefab, pos, rot);
            NetworkPlayerController npc = nob.GetComponent<NetworkPlayerController>();
            if (npc != null)
            {
                npc.PlayerSlot.Value = slot;
                npc.WeaponIndex.Value = 0;
                npc.ControlsEnabled.Value = false;
            }

            ServerManager.Spawn(nob, conn);
        }

        [Server]
        public void RegisterServerPlayer(NetworkPlayerController player)
        {
            serverPlayersBySlot[player.PlayerSlot.Value] = player;
            ServerRefreshPlayerNames();

            // As soon as both Host (slot 0) and Client (slot 1) have spawned, start the 1v1 duel!
            if (serverPlayersBySlot.ContainsKey(0) && serverPlayersBySlot.ContainsKey(1) && State == OnlineMatchState.WaitingForOpponent)
            {
                StartServerMatch();
            }
        }

        [Server]
        public void UnregisterServerPlayer(NetworkPlayerController player)
        {
            if (serverPlayersBySlot.TryGetValue(player.PlayerSlot.Value, out NetworkPlayerController cur) && cur == player)
                serverPlayersBySlot.Remove(player.PlayerSlot.Value);
        }

        [Server]
        public void ServerRefreshPlayerNames()
        {
            if (serverPlayersBySlot.TryGetValue(0, out var p0)) HostName.Value = p0.SteamName.Value;
            if (serverPlayersBySlot.TryGetValue(1, out var p1)) ClientName.Value = p1.SteamName.Value;
        }

        public void NotifyLocalPlayerReady(NetworkPlayerController localPlayer)
        {
            OnOnlineDataChanged?.Invoke();
        }

        [Server]
        public void StartServerMatch()
        {
            StopServerRoutine();
            HostScore.Value = 0;
            ClientScore.Value = 0;
            RoundNumber.Value = 1;
            LastRoundWinnerSlot.Value = -1;
            serverAugmentsBySlot[0] = new List<int>();
            serverAugmentsBySlot[1] = new List<int>();

            foreach (var kv in serverPlayersBySlot)
                kv.Value.ObserversSyncAugments(Array.Empty<int>());

            serverRoutine = StartCoroutine(ServerCountdownAndPlayRoutine());
        }

        [Server]
        private IEnumerator ServerCountdownAndPlayRoutine()
        {
            HostDraftReady.Value = false;
            ClientDraftReady.Value = false;
            SetAllControlsEnabled(false);
            ResetAllPlayersToSpawns();

            NetStateInt.Value = (int)OnlineMatchState.Countdown;
            CountdownRemaining.Value = countdownDuration;

            int lastWhole = Mathf.CeilToInt(countdownDuration) + 1;
            while (CountdownRemaining.Value > 0f)
            {
                int whole = Mathf.CeilToInt(CountdownRemaining.Value);
                if (whole != lastWhole && whole > 0)
                {
                    lastWhole = whole;
                    ObserversPlayCountdownAudio(false);
                }
                CountdownRemaining.Value = Mathf.Max(0f, CountdownRemaining.Value - Time.deltaTime);
                yield return null;
            }

            CountdownRemaining.Value = 0f;
            ObserversPlayCountdownAudio(true);
            NetStateInt.Value = (int)OnlineMatchState.Playing;
            SetAllControlsEnabled(true);
        }

        [Server]
        public void ServerSyncAllPlayersHealthAndCheckDeath(int attackerSlot)
        {
            if (State != OnlineMatchState.Playing) return;

            int deadSlot = -1;
            foreach (var kv in serverPlayersBySlot)
            {
                NetworkPlayerController p = kv.Value;
                if (p == null) continue;
                p.SyncedHealth.Value = p.healthComponent.CurrentHealth;
                if (!p.healthComponent.IsAlive)
                    deadSlot = kv.Key;
            }

            if (deadSlot >= 0)
            {
                int winnerSlot = deadSlot == 0 ? 1 : 0;
                LastRoundWinnerSlot.Value = winnerSlot;
                if (winnerSlot == 0) HostScore.Value++;
                else ClientScore.Value++;

                SetAllControlsEnabled(false);
                ObserversPlayRoundResultAudio(winnerSlot);

                StopServerRoutine();
                serverRoutine = StartCoroutine(ServerRoundEndRoutine());
            }
        }

        [Server]
        private IEnumerator ServerRoundEndRoutine()
        {
            NetStateInt.Value = (int)OnlineMatchState.RoundEnd;
            yield return new WaitForSecondsRealtime(2.0f);

            if (HostScore.Value >= winsRequired || ClientScore.Value >= winsRequired)
            {
                NetStateInt.Value = (int)OnlineMatchState.MatchEnd;
                yield break;
            }

            HostDraftReady.Value = false;
            ClientDraftReady.Value = false;
            NetStateInt.Value = (int)OnlineMatchState.LoadoutDraft;
            ObserversRollDraftChoices();
        }

        [ServerRpc(RequireOwnership = false)]
        public void ServerPickAugmentAndReady(int augmentIndex, NetworkConnection sender = null)
        {
            if (State != OnlineMatchState.LoadoutDraft || sender == null) return;

            int slot = GetSlotForConnection(sender);
            if (slot < 0) return;
            if ((slot == 0 && HostDraftReady.Value) || (slot == 1 && ClientDraftReady.Value)) return;

            if (!serverAugmentsBySlot.ContainsKey(slot))
                serverAugmentsBySlot[slot] = new List<int>();

            if (RoundManager.Instance != null && augmentIndex >= 0 && augmentIndex < RoundManager.Instance.allAugments.Count)
            {
                serverAugmentsBySlot[slot].Add(augmentIndex);
                if (serverPlayersBySlot.TryGetValue(slot, out NetworkPlayerController npc))
                    npc.ObserversSyncAugments(serverAugmentsBySlot[slot].ToArray());
            }

            if (slot == 0) HostDraftReady.Value = true;
            else ClientDraftReady.Value = true;

            if (HostDraftReady.Value && ClientDraftReady.Value)
            {
                RoundNumber.Value++;
                StopServerRoutine();
                serverRoutine = StartCoroutine(ServerCountdownAndPlayRoutine());
            }
        }

        [ServerRpc(RequireOwnership = false)]
        public void ServerRequestRematch(NetworkConnection sender = null)
        {
            if (State != OnlineMatchState.MatchEnd) return;
            if (serverPlayersBySlot.ContainsKey(0) && serverPlayersBySlot.ContainsKey(1))
                StartServerMatch();
        }

        [ObserversRpc]
        private void ObserversPlayCountdownAudio(bool go)
        {
            if (GameAudio.Instance != null)
                GameAudio.Instance.PlayCountdownTick(go);
        }

        [ObserversRpc]
        private void ObserversPlayRoundResultAudio(int winnerSlot)
        {
            if (GameAudio.Instance != null && NetworkPlayerController.LocalPlayer != null)
                GameAudio.Instance.PlayRoundResult(NetworkPlayerController.LocalPlayer.PlayerSlot.Value == winnerSlot);
        }

        [ObserversRpc]
        private void ObserversRollDraftChoices()
        {
            LocalDraftChoices.Clear();
            if (RoundManager.Instance == null || RoundManager.Instance.allAugments == null) return;

            List<AugmentData> pool = new List<AugmentData>();
            for (int i = 0; i < RoundManager.Instance.allAugments.Count; i++)
            {
                AugmentData a = RoundManager.Instance.allAugments[i];
                if (a != null && a.augmentType != AugmentType.ExplosivePayload)
                    pool.Add(a);
            }

            int picks = Mathf.Min(3, pool.Count);
            for (int i = 0; i < picks; i++)
            {
                int r = UnityEngine.Random.Range(0, pool.Count);
                LocalDraftChoices.Add(pool[r]);
                pool.RemoveAt(r);
            }

            OnOnlineDataChanged?.Invoke();
        }

        private void HandleStateSyncChanged(int prev, int next, bool asServer)
        {
            OnlineMatchState st = (OnlineMatchState)next;
            if (IsClientStarted)
            {
                bool locked = st == OnlineMatchState.Countdown || st == OnlineMatchState.Playing || st == OnlineMatchState.RoundEnd;
                Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !locked;

                if (RoundManager.Instance != null)
                    RoundManager.Instance.SetTitleCameraActive(st == OnlineMatchState.WaitingForOpponent);

                if (NetworkPlayerController.LocalPlayer != null && NetworkPlayerController.LocalPlayer.playerCamera != null)
                    NetworkPlayerController.LocalPlayer.playerCamera.gameObject.SetActive(st != OnlineMatchState.WaitingForOpponent);
            }

            OnOnlineStateChanged?.Invoke(st);
            OnOnlineDataChanged?.Invoke();
        }

        private void HandleMapSyncChanged(int prev, int next, bool asServer)
        {
            if (RoundManager.Instance != null)
                RoundManager.Instance.SelectMap(next, playSound: false);
        }

        [Server]
        private void SetAllControlsEnabled(bool enabled)
        {
            foreach (var kv in serverPlayersBySlot)
            {
                if (kv.Value != null)
                    kv.Value.ControlsEnabled.Value = enabled;
            }
        }

        [Server]
        private void ResetAllPlayersToSpawns()
        {
            foreach (var kv in serverPlayersBySlot)
            {
                Transform sp = GetSpawnPointForSlot(kv.Key, RoundNumber.Value);
                Vector3 pos = sp != null ? sp.position : new Vector3(0f, 0.2f, kv.Key == 0 ? -15f : 15f);
                Quaternion rot = sp != null ? sp.rotation : Quaternion.Euler(0f, kv.Key == 0 ? 0f : 180f, 0f);
                kv.Value.ServerResetForRound(pos, rot);
            }
        }

        private Transform GetSpawnPointForSlot(int slot, int round)
        {
            if (RoundManager.Instance == null) return null;
            bool swap = (round % 2) == 0;
            bool useA = (slot == 0) ? !swap : swap;
            return useA ? RoundManager.Instance.spawnPointA : RoundManager.Instance.spawnPointB;
        }

        private int GetSlotForConnection(NetworkConnection conn)
        {
            foreach (var kv in serverConnsBySlot)
            {
                if (kv.Value == conn) return kv.Key;
            }
            return -1;
        }

        private void SetOfflineActorsActive(bool active)
        {
            if (RoundManager.Instance == null) return;
            if (RoundManager.Instance.playerMotor != null)
                RoundManager.Instance.playerMotor.gameObject.SetActive(active);
            if (RoundManager.Instance.botAI != null)
                RoundManager.Instance.botAI.gameObject.SetActive(active);
        }

        private void StopServerRoutine()
        {
            if (serverRoutine != null)
            {
                StopCoroutine(serverRoutine);
                serverRoutine = null;
            }
        }
    }
}
