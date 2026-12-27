using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

/// <summary>
/// GameScene에서 사용할 Manager 클래스 ( DontDestroyOnLoad 미적용 싱글턴 )
/// GameScene 진입 시 세이브 데이터를 확인하여 은신처 또는 던전 서브씬을 가산 로드합니다.
/// </summary>
public class GameSceneManager : MonoBehaviour
{
    public static GameSceneManager instance { get; private set; }

    /// <summary>
    /// 타이틀 씬(MainMenu)에서 선택한 세이브 슬롯 번호 (정적 캐시)
    /// </summary>
    public static int selectedSaveSlot = 1;

    /// <summary>
    /// 현재 활성화된 세이브 슬롯 번호
    /// </summary>
    public int currentSaveSlot { get; private set; } = 1;

    /// <summary>
    /// 현재 던전 내부 서브씬에 진입해 있는지 여부입니다.
    /// </summary>
    public bool isInDungeon { get; private set; } = false;

    [Header("Player Settings")]
    [SerializeField]
    private AssetReferenceGameObject _playerCharacterReference;
    public Player player { get; set; }
    public TopHUDPanel topHUDPanel { get; private set; }

    [Header("Active SubScene Managers")]
    public HideoutManager currentHideoutManager { get; private set; }
    public RunManager currentDungeonManager => RunManager.instance;

    [Header("SubScene Settings")]
    [SerializeField]
    private string _hideoutScenePath = "Assets/Scenes/Release/HideoutScene.unity";

    [SerializeField]
    private string _dungeonScenePath = "Assets/Scenes/Release/DungeonScene.unity";

    public string HideoutScenePath => _hideoutScenePath;
    public string DungeonScenePath => _dungeonScenePath;

    private GameObject _spawnedPlayerObject;
    private RunSaveData _pendingSessionSaveData;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            currentSaveSlot = selectedSaveSlot;
            _pendingSessionSaveData = null;
            LuaManager.OnBeforeLuaEnvDispose -= DisposePlayerSession;
            LuaManager.OnBeforeLuaEnvDispose += DisposePlayerSession;
            SyncCameraTimeScale(BattleManager.GlobalBattleSpeed);
            SubscribeCameraEvents();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void OnEnable()
    {
        if (instance == this)
        {
            SubscribeCameraEvents();
        }
    }

    private void OnDisable()
    {
        if (instance == this)
        {
            UnsubscribeCameraEvents();
        }
    }

    private void SubscribeCameraEvents()
    {
        BattleManager.OnBattleSpeedChanged -= SyncCameraTimeScale;
        BattleManager.OnBattleSpeedChanged += SyncCameraTimeScale;

        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.OnCameraRecenterHotkeyEvent -= HandleCameraRecenterHotkeyEvent;
            PlayerInputController.instance.OnCameraRecenterHotkeyEvent += HandleCameraRecenterHotkeyEvent;
        }
    }

    private void UnsubscribeCameraEvents()
    {
        BattleManager.OnBattleSpeedChanged -= SyncCameraTimeScale;

        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnCameraRecenterHotkeyEvent -= HandleCameraRecenterHotkeyEvent;
        }
    }

    private void SyncCameraTimeScale(float speed)
    {
        if (CameraController.instance != null)
        {
            CameraController.instance.SetTimeScale(speed);
        }
    }

    private void HandleCameraRecenterHotkeyEvent()
    {
        HandleCameraRecenterHotkey();
    }

    /// <summary>
    /// Space 단축키 입력 시 현재 대상(비전투=플레이어, 전투=현재 턴 유닛)으로 카메라를 즉시 포커싱하거나 이동 중이면 추적을 재결합합니다.
    /// </summary>
    public bool HandleCameraRecenterHotkey()
    {
        if (UIManager.instance != null && (UIManager.instance.IsWorldInputBlocked || UIManager.instance.HasActivePopup))
        {
            return false;
        }

        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
        {
            return false;
        }

        Character target = ResolveCameraRecenterTarget();
        if (target == null)
        {
            return false;
        }

        if (target.currentState == CharacterState.Move)
        {
            bool handledViaInput = PlayerInputController.HasInstance &&
                                   PlayerInputController.instance.RequestCameraFollow(target.transform);
            if (!handledViaInput && CameraController.instance != null)
            {
                CameraController.instance.StartFollow(target.transform);
            }
        }
        else
        {
            bool focusedViaInput = PlayerInputController.HasInstance &&
                                   PlayerInputController.instance.RequestCameraFocus(target.transform.position);
            if (!focusedViaInput && CameraController.instance != null)
            {
                CameraController.instance.FocusOnPosition(target.transform.position);
            }
        }

        return true;
    }

    private Character ResolveCameraRecenterTarget()
    {
        if (RunManager.instance != null &&
            RunManager.instance.battleManager != null &&
            RunManager.instance.battleManager.battleState != BattleState.None &&
            RunManager.instance.battleManager.battleState != BattleState.BattleEnd)
        {
            ICharacterController turnCtrl = RunManager.instance.battleManager.currentTurnController;
            if (turnCtrl != null && turnCtrl.controlledCharacter != null)
            {
                return turnCtrl.controlledCharacter;
            }
        }

        if (player != null)
        {
            return player.character;
        }

        return null;
    }

    private void DisposePlayerSession()
    {
        if (player != null)
        {
            player.Dispose();
            player = null;
        }
    }

    private void OnDestroy()
    {
        UnsubscribeCameraEvents();
        LuaManager.OnBeforeLuaEnvDispose -= DisposePlayerSession;
        DisposePlayerSession();

        _pendingSessionSaveData = null;
        if (_spawnedPlayerObject != null)
        {
            Addressables.ReleaseInstance(_spawnedPlayerObject);
            _spawnedPlayerObject = null;
        }

        if (instance == this)
        {
            instance = null;
        }
    }

    // 고아 ID(삭제·비활성화 모드) 감지 시 경고 선택 팝업 대기 상태
    private RunSaveData _pendingOrphanSaveData;
    private SaveOrphanValidationResult _pendingOrphanReport;
    // 손상/상위 버전 세이브 감지 시 무음 초기화 차단 및 경고 복구 팝업 대기 상태
    private SaveLoadStatus _pendingSaveLoadFailureStatus = SaveLoadStatus.Success;
    public SaveLoadStatus PendingSaveLoadFailureStatus => _pendingSaveLoadFailureStatus;

    private void Start()
    {
        InitializeSessionAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    private async UniTaskVoid InitializeSessionAsync(CancellationToken cancellationToken)
    {
        try
        {
            SyncCameraTimeScale(BattleManager.GlobalBattleSpeed);

            if (GameItemRewardManager.instance != null && ModLoader.Instance != null)
            {
                GameItemRewardManager.instance.InitializeDatabases(
                    ModLoader.Instance.CardDatabase,
                    ModLoader.Instance.RelicDatabase,
                    ModLoader.Instance.DropTableDatabase);
            }

            // 1. 플레이어 인스턴스 비동기 초기화 (AssetReferenceGameObject 인스턴스화 및 바인딩)
            await InitializePlayerAsync(cancellationToken);

            if (cancellationToken.IsCancellationRequested || this == null)
            {
                return;
            }

            // 손상/상위 버전 세이브가 감지된 경우 무음 초기화하지 않고 경고 복구 팝업을 표시한 뒤 사용자 선택 대기
            if (_pendingSaveLoadFailureStatus == SaveLoadStatus.Corrupted)
            {
                ShowCorruptedSaveRecoveryPopup();
                return;
            }
            if (_pendingSaveLoadFailureStatus == SaveLoadStatus.NewerVersion)
            {
                ShowNewerVersionSavePopup();
                return;
            }

            // 고아 ID가 감지된 경우 세이브를 자동 파기하지 않고 경고 선택 팝업을 표시한 뒤 사용자 선택 대기
            if (_pendingOrphanReport != null && _pendingOrphanReport.HasOrphans)
            {
                ShowOrphanSaveRecoveryPopup();
                return;
            }

            // 2. 세션 상주 TopHUD 생성 및 플레이어 바인딩
            InitializeTopHUD();

            // 3. 서브씬 로드 (은신처 or 던전)
            await InitializeSubSceneAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 씬 전환·오브젝트 파괴에 의한 정상 취소는 무시
        }
    }

    private void ShowCorruptedSaveRecoveryPopup()
    {
        string title = "세이브 파일 손상 감지";
        string message =
            $"슬롯 {currentSaveSlot}의 세이브 파일과 백업(.bak)이 손상되어 불러올 수 없습니다.\n" +
            "자동 초기화를 중단했으며 파일은 현재 보존된 상태입니다.\n\n" +
            "• [타이틀로 돌아가기]: 손상된 세이브 파일을 보존한 채 타이틀로 복귀합니다.\n" +
            "• [세이브 초기화 후 시작]: 해당 슬롯을 삭제하고 새 게임으로 시작합니다.";

        if (UIManager.instance != null)
        {
            UIManager.instance.ShowConfirmDialog(
                title,
                message,
                onConfirm: HandleCorruptedSaveResetAndStart,
                onCancel: HandleCorruptedSaveReturnToTitle,
                confirmLabel: "세이브 초기화 후 시작",
                cancelLabel: "타이틀로 돌아가기");
        }
        else
        {
            Debug.LogWarning("[GameSceneManager] UIManager가 없어 손상 세이브 경고 팝업을 표시할 수 없습니다. 파일을 보존한 채 타이틀로 복귀합니다.");
            HandleCorruptedSaveReturnToTitle();
        }
    }

    private void ShowNewerVersionSavePopup()
    {
        string title = "상위 버전 세이브 감지";
        string message =
            $"슬롯 {currentSaveSlot}의 세이브 파일은 현재 게임보다 최신 버전에서 저장되었습니다.\n" +
            "데이터 유실을 방지하기 위해 불러오기 및 덮어쓰기를 차단했습니다.\n\n" +
            "게임을 최신 버전으로 업데이트한 뒤 다시 시도해주세요.";

        if (UIManager.instance != null)
        {
            UIManager.instance.ShowConfirmDialog(
                title,
                message,
                onConfirm: HandleCorruptedSaveReturnToTitle,
                onCancel: HandleCorruptedSaveReturnToTitle,
                confirmLabel: "타이틀로 돌아가기",
                cancelLabel: "닫기");
        }
        else
        {
            Debug.LogWarning("[GameSceneManager] UIManager가 없어 상위 버전 세이브 경고 팝업을 표시할 수 없습니다. 파일을 보존한 채 타이틀로 복귀합니다.");
            HandleCorruptedSaveReturnToTitle();
        }
    }

    /// <summary>
    /// 손상/상위 버전 경고 팝업 선택지: 디스크 세이브를 건드리지 않고 타이틀 씬으로 복귀합니다.
    /// </summary>
    public void HandleCorruptedSaveReturnToTitle()
    {
        _pendingSaveLoadFailureStatus = SaveLoadStatus.Success;
        _pendingOrphanSaveData = null;
        _pendingOrphanReport = null;
        _pendingSessionSaveData = null;
        LoadMainMenuScene();
    }

    /// <summary>
    /// 손상 세이브 경고 팝업 선택지: 손상 슬롯을 명시적으로 삭제하고 기본 플레이어로 새 게임을 시작합니다.
    /// </summary>
    public void HandleCorruptedSaveResetAndStart()
    {
        _pendingSaveLoadFailureStatus = SaveLoadStatus.Success;
        _pendingOrphanSaveData = null;
        _pendingOrphanReport = null;
        _pendingSessionSaveData = null;

        SaveSystem.DeleteSaveFile(currentSaveSlot);
        SaveSystem.InitializeDefaultPlayer(player);

        InitializeTopHUD();
        InitializeSubSceneAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 지정 슬롯 세이브를 로드해 플레이어에 적용합니다.
    /// 손상(Corrupted) 또는 상위 버전(NewerVersion)인 경우 무음 초기화를 차단하고 상태를 보류합니다.
    /// </summary>
    public SaveLoadStatus ApplyLoadedSlotStateToPlayer(int slotIndex)
    {
        _pendingOrphanSaveData = null;
        _pendingOrphanReport = null;
        _pendingSessionSaveData = null;
        _pendingSaveLoadFailureStatus = SaveLoadStatus.Success;

        if (SaveSystem.TryLoadGameData(slotIndex, out RunSaveData loadedData, out SaveLoadStatus loadStatus))
        {
            if (loadStatus == SaveLoadStatus.RecoveredFromBackup)
            {
                Debug.LogWarning($"[GameSceneManager] 슬롯 {slotIndex} 주 세이브 손상으로 백업(.bak)에서 복구되었습니다.");
            }

            SaveOrphanValidationResult orphanReport = SaveSystem.ValidateSaveOrphans(loadedData);
            if (orphanReport.HasOrphans)
            {
                _pendingOrphanSaveData = loadedData;
                _pendingOrphanReport = orphanReport;
                Debug.LogWarning($"[GameSceneManager] 슬롯 {slotIndex}에서 고아 ID가 감지되어 세이브 복원을 보류합니다.");
            }
            else
            {
                _pendingSessionSaveData = loadedData;
                SaveSystem.RestoreSession(loadedData);
            }

            return loadStatus;
        }

        if (loadStatus == SaveLoadStatus.NotFound)
        {
            SaveSystem.InitializeDefaultPlayer(player);
            return loadStatus;
        }

        // Corrupted 또는 NewerVersion: 무음 InitializeDefaultPlayer 호출 및 덮어쓰기 원천 차단
        _pendingSaveLoadFailureStatus = loadStatus;
        Debug.LogWarning($"[GameSceneManager] 슬롯 {slotIndex} 세이브 로드 실패({loadStatus})로 자동 초기화를 차단하고 경고 복구 대기로 전환합니다.");
        return loadStatus;
    }

    private void ShowOrphanSaveRecoveryPopup()
    {
        string title = "모드 데이터 누락 감지";
        string message = _pendingOrphanReport != null
            ? _pendingOrphanReport.BuildWarningMessage()
            : "세이브 파일에서 찾을 수 없는 모드 항목이 감지되었습니다.";

        if (UIManager.instance != null)
        {
            UIManager.instance.ShowConfirmDialog(
                title,
                message,
                onConfirm: HandleOrphanAbandonRunToHideout,
                onCancel: HandleOrphanReturnToTitle,
                confirmLabel: "런 포기 후 은신처 귀환",
                cancelLabel: "타이틀로 돌아가기");
        }
        else
        {
            Debug.LogWarning("[GameSceneManager] UIManager가 없어 고아 ID 경고 팝업을 표시할 수 없습니다. 세이브를 보존한 채 타이틀로 복귀합니다.");
            HandleOrphanReturnToTitle();
        }
    }

    /// <summary>
    /// 고아 ID 경고 팝업 선택지 ①: 세이브 파일을 건드리지 않고 타이틀 씬으로 복귀합니다.
    /// </summary>
    public void HandleOrphanReturnToTitle()
    {
        _pendingOrphanSaveData = null;
        _pendingOrphanReport = null;
        _pendingSessionSaveData = null;

        if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.LoadScene("MainMenu");
        }
        else
        {
            TimeScaleCoordinator.ResetAll();
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }
    }

    /// <summary>
    /// 고아 ID 경고 팝업 선택지 ②: 진행 중 런을 포기하고 영구 메타를 보존한 채 은신처로 귀환합니다.
    /// </summary>
    public void HandleOrphanAbandonRunToHideout()
    {
        RunSaveData orphanData = _pendingOrphanSaveData;
        _pendingOrphanSaveData = null;
        _pendingOrphanReport = null;

        RunSaveData sanitized = SaveSystem.AbandonRunPreservingMeta(orphanData, player, currentSaveSlot);
        _pendingSessionSaveData = sanitized;

        InitializeTopHUD();
        InitializeSubSceneAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// AssetReferenceGameObject를 통해 플레이어 캐릭터를 비동기 인스턴스화하고 바인딩합니다.
    /// </summary>
    public async UniTask InitializePlayerAsync(CancellationToken cancellationToken = default)
    {
        if (player != null) return;

        if (_playerCharacterReference == null || !_playerCharacterReference.RuntimeKeyIsValid())
        {
            Debug.LogError("[GameSceneManager] Player Character AssetReference가 설정되지 않았거나 유효하지 않습니다.");
            return;
        }

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        GameObject spawnedObject = null;
        try
        {
            AsyncOperationHandle<GameObject> handle = _playerCharacterReference.InstantiateAsync(Vector3.zero, Quaternion.identity);
            spawnedObject = await handle.ToUniTask(cancellationToken: effectiveToken, autoReleaseWhenCanceled: true);
        }
        catch (OperationCanceledException)
        {
            if (spawnedObject != null)
            {
                Addressables.ReleaseInstance(spawnedObject);
            }
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[GameSceneManager] Player Character AssetReference 인스턴스화 실패: {ex}");
            return;
        }
        finally
        {
            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }

        if (this == null)
        {
            if (spawnedObject != null)
            {
                Addressables.ReleaseInstance(spawnedObject);
            }
            return;
        }

        if (spawnedObject == null)
        {
            Debug.LogError("[GameSceneManager] Player Character AssetReference 인스턴스화 결과가 null입니다.");
            return;
        }

        _spawnedPlayerObject = spawnedObject;
        _spawnedPlayerObject.name = "PlayerCharacter";

        Character character = _spawnedPlayerObject.GetComponent<Character>();
        if (character == null)
        {
            Debug.LogError("[GameSceneManager] 생성된 PlayerCharacter 프리팹에 Character 컴포넌트가 존재하지 않습니다.");
            return;
        }
        character.faction = CharacterFaction.Player;

        player = new Player(character);
        Debug.Log("[GameSceneManager] Player Character AssetReference 인스턴스화 및 Player 바인딩 완료.");

        // 세이브 데이터가 있으면 1회만 디스크에서 읽어 무결성/고아 ID 검증 후 플레이어 복원 및 서브씬 초기화에 재사용합니다.
        ApplyLoadedSlotStateToPlayer(currentSaveSlot);
    }

    /// <summary>
    /// 세션 상주 TopHUD를 생성하고 Player의 스탯 및 유물 이벤트를 바인딩합니다.
    /// </summary>
    public void InitializeTopHUD()
    {
        if (player == null || UIManager.instance == null) return;

        GameObject hudObj = UIManager.instance.OpenUI(UIConstants.PANEL_TOP_HUD, UILayerType.Top, true);
        if (hudObj != null && hudObj.TryGetComponent<TopHUDPanel>(out var hud))
        {
            topHUDPanel = hud;
            hud.BindPlayer(player);
            SyncTopHUDMode();
            Debug.Log("[GameSceneManager] TopHUDPanel이 생성되어 Player와 바인딩되었습니다.");
        }
    }

    /// <summary>
    /// 현재 던전 진입 여부(isInDungeon)에 맞춰 상단 HUD 표시 모드를 동기화합니다.
    /// </summary>
    public void SyncTopHUDMode()
    {
        SyncTopHUDMode(isInDungeon ? TopHUDDisplayMode.Dungeon : TopHUDDisplayMode.Hideout);
    }

    /// <summary>
    /// 지정한 구역 모드(은신처 / 던전)로 상단 HUD 표시 상태를 동기화합니다.
    /// </summary>
    public void SyncTopHUDMode(TopHUDDisplayMode mode)
    {
        if (topHUDPanel != null)
        {
            topHUDPanel.SetDisplayMode(mode);
            return;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.SetTopHUDMode(mode);
        }
    }

    #region SubScene Transitions

    /// <summary>
    /// 세이브 데이터를 읽어 던전 내 종료 여부에 따라 적절한 서브씬(던전 또는 은신처)을 비동기 가산 로드합니다.
    /// </summary>
    public async UniTask InitializeSubSceneAsync(CancellationToken cancellationToken = default)
    {
        RunSaveData saveData = _pendingSessionSaveData;
        if (saveData == null)
        {
            SaveSystem.TryLoadGameData(currentSaveSlot, out saveData);
        }
        _pendingSessionSaveData = null;

        bool savedInDungeon = saveData != null && saveData.isInDungeon;
        string targetSubScenePath = savedInDungeon ? _dungeonScenePath : _hideoutScenePath;
        isInDungeon = savedInDungeon;

        SyncTopHUDMode();
        OnSceneLocationChanged?.Invoke();

        if (SceneLoadManager.instance == null)
        {
            Debug.LogError("[GameSceneManager] SceneLoadManager 인스턴스를 찾을 수 없어 서브씬을 불러오지 못했습니다.");
            return;
        }

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        try
        {
            Debug.Log($"[GameSceneManager] 세이브 데이터 검사 완료 (슬롯 {currentSaveSlot}, 던전 진입 상태: {isInDungeon}). 서브씬('{targetSubScenePath}') 로딩을 시작합니다.");
            await SceneLoadManager.instance.LoadInitialSubSceneAsync(targetSubScenePath, effectiveToken);

            if (effectiveToken.IsCancellationRequested || this == null)
            {
                return;
            }

            // 던전 서브씬 로드 완료 후 앞서 로드한 런 데이터를 그대로 재사용하여 복원
            if (isInDungeon && saveData != null && currentDungeonManager != null)
            {
                SaveSystem.RestoreRunData(saveData, currentDungeonManager);
                currentDungeonManager.ResumeRunAfterLoad();
                Debug.Log($"[GameSceneManager] 서브씬 로드 완료 후 던전 런 데이터 복원 및 재개 완료 (슬롯 {currentSaveSlot})");
            }
            SyncTopHUDMode();
            OnSceneLocationChanged?.Invoke();
        }
        finally
        {
            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }
    }

    public static event System.Action OnSceneLocationChanged;

    /// <summary>
    /// 은신처에서 던전 서브씬으로 비동기 전환합니다. (단일 출격 창구)
    /// </summary>
    public async UniTask TransitionToDungeonAsync(CancellationToken cancellationToken = default)
    {
        if (isInDungeon)
        {
            Debug.LogWarning("[GameSceneManager] 이미 던전 서브씬에 진입한 상태입니다.");
            return;
        }

        if (SceneLoadManager.instance == null)
        {
            Debug.LogError("[GameSceneManager] SceneLoadManager 인스턴스가 없습니다.");
            return;
        }

        bool previousInDungeon = isInDungeon;
        isInDungeon = true;
        if (UIManager.instance != null)
        {
            UIManager.instance.DestroyExploreMap();
        }
        if (LuaManager.Instance != null)
        {
            LuaManager.Instance.ResetAllChoiceStates();
        }
        SyncTopHUDMode(TopHUDDisplayMode.Dungeon);
        OnSceneLocationChanged?.Invoke();
        Debug.Log($"[GameSceneManager] 던전 서브씬('{_dungeonScenePath}')으로 전환을 시작합니다.");

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        bool transitionSucceeded = false;
        bool fadeOutTriggered = false;
        try
        {
            await SceneLoadManager.instance.TransitionToSubSceneAsync(_dungeonScenePath, effectiveToken, autoFadeOut: false);
            if (effectiveToken.IsCancellationRequested || this == null)
            {
                return;
            }

            transitionSucceeded = true;

            // 새 런 시작 이중 안전망: 플레이어 시작 골드(100G) 지급, 신규 탐험 맵 생성 및 0층(축복 제단) 스테이지 즉시 로드
            PreparePlayerForNewDungeonRun();
            if (currentDungeonManager != null)
            {
                currentDungeonManager.StartNewRun(15);
                fadeOutTriggered = true;
            }

            // 던전 진입 세이브 저장 (0층 mapDataId/stageSeed 확정 이후 원자 저장)
            if (!SaveSystem.TrySaveGame(currentDungeonManager, currentSaveSlot, out string saveError))
            {
                Debug.LogWarning($"[GameSceneManager] 던전 진입 자동 저장 실패(슬롯 {currentSaveSlot}): {saveError}");
            }
            SyncTopHUDMode(TopHUDDisplayMode.Dungeon);
            OnSceneLocationChanged?.Invoke();

            if (!fadeOutTriggered && SceneLoadManager.instance != null)
            {
                SceneLoadManager.instance.FadeOutAsync(0.5f, this.GetCancellationTokenOnDestroy()).Forget();
                fadeOutTriggered = true;
            }
        }
        finally
        {
            if (!transitionSucceeded && this != null)
            {
                isInDungeon = previousInDungeon;
                SyncTopHUDMode();
                OnSceneLocationChanged?.Invoke();
            }

            // autoFadeOut: false로 진입했으나 중간 취소·예외 등으로 FadeOut이 호출되지 않은 경우 암전 고착 방지
            if (!fadeOutTriggered &&
                SceneLoadManager.instance != null &&
                !SceneLoadManager.instance.IsTransitionActive &&
                SceneLoadManager.instance.screenFader != null)
            {
                SceneLoadManager.instance.screenFader.HideImmediate();
            }

            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }
    }

    /// <summary>
    /// 던전에서 은신처 서브씬으로 비동기 복귀합니다. (런 종료/정산 시 단일 복귀 창구)
    /// </summary>
    public async UniTask TransitionToHideoutAsync(bool forceTransition = false, CancellationToken cancellationToken = default)
    {
        if (!isInDungeon && !forceTransition)
        {
            Debug.LogWarning("[GameSceneManager] 이미 은신처 서브씬에 위치하고 있습니다.");
            return;
        }

        if (SceneLoadManager.instance == null)
        {
            Debug.LogError("[GameSceneManager] SceneLoadManager 인스턴스가 없습니다.");
            return;
        }

        bool previousInDungeon = isInDungeon;
        isInDungeon = false;
        if (RunManager.instance != null)
        {
            RunManager.instance.ResetRunProgress();
        }
        if (LuaManager.Instance != null)
        {
            LuaManager.Instance.ResetAllChoiceStates();
        }
        SyncTopHUDMode(TopHUDDisplayMode.Hideout);
        OnSceneLocationChanged?.Invoke();
        Debug.Log($"[GameSceneManager] 은신처 서브씬('{_hideoutScenePath}')으로 복귀를 시작합니다.");

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        bool transitionSucceeded = false;
        try
        {
            await SceneLoadManager.instance.TransitionToSubSceneAsync(_hideoutScenePath, effectiveToken);
            if (effectiveToken.IsCancellationRequested || this == null)
            {
                return;
            }

            transitionSucceeded = true;

            // 은신처 복귀 확정: 공통 런 초기화(StarterKit 복원, Gold=0, 캐시 UI 정리) 및 은신처 상태 원자 저장
            FinalizeRunToHideoutState(saveImmediately: true);
        }
        finally
        {
            if (!transitionSucceeded && this != null)
            {
                isInDungeon = previousInDungeon;
                SyncTopHUDMode();
                OnSceneLocationChanged?.Invoke();
            }

            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }
    }

    /// <summary>
    /// 내부 상태 전환 및 테스트용으로 던전 진입 플래그(isInDungeon)를 갱신합니다.
    /// </summary>
    public void SetInDungeonState(bool value)
    {
        isInDungeon = value;
        SyncTopHUDMode();
    }

    /// <summary>
    /// 새 던전 런 입장 시 플레이어의 잔여 전투 상태를 정리하고 시작 골드(100G)를 지급합니다.
    /// </summary>
    public void PreparePlayerForNewDungeonRun()
    {
        if (player == null)
        {
            return;
        }

        player.ResetTransientCombatState();

        if (player.character != null)
        {
            player.character.curHealth = player.character.maxHealth;
        }

        if (player.playerStat != null)
        {
            player.playerStat.ShopRerollCount = 0;
            player.playerStat.ShopCardRemovalCount = 0;
            player.playerStat.UpgradeRerollUsedCount = 0;
            player.playerStat.InGameCurrencyGold = StarterKitService.ResolveRunStartGold(player);
        }
    }

    /// <summary>
    /// 모든 런 종료 경로(전투 패배·런 포기·보스 클리어)에서 공통 호출하는 단일 런 초기화 경로입니다.
    /// 런 귀속 데이터(탐험 맵·노드·미수령 보상·캐시 UI·전투 상태)를 파기하고,
    /// 현재 장착된 StarterKit 기준으로 덱·유물·최대 HP를 복원하며 Gold=0으로 초기화한 뒤 영구 메타를 보존해 원자 저장합니다.
    /// </summary>
    public void FinalizeRunToHideoutState(bool saveImmediately = true, bool preserveDeathFeedback = false)
    {
        isInDungeon = false;

        if (LuaManager.Instance != null)
        {
            LuaManager.Instance.ResetAllChoiceStates();
        }

        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager actionQueue = ActionQueueManager.Instance;
            if (actionQueue != null)
            {
                actionQueue.ClearQueue(invokeCanceled: false);
            }
        }

        if (RunManager.instance != null)
        {
            RunManager.instance.ResetRunProgress(preserveDeathFeedback);
        }
        else
        {
            if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
            {
                DialogueManager.Instance.EndDialogue(markNodeInteractionFinished: false);
            }

            if (UIManager.instance != null)
            {
                UIManager.instance.CloseBattleHUD();
                UIManager.instance.DestroyExploreMap();
                UIManager.instance.ClearWorldUILayer();
                UIManager.instance.ClearEffectAreaTiles();
            }
        }

        if (player != null)
        {
            player.ResetTransientCombatState();
            SaveSystem.InitializeDefaultPlayer(player);

            if (player.character != null)
            {
                player.character.isDead = false;
                player.character.currentState = CharacterState.Idle;
                player.character.shield = 0f;
                player.character.curHealth = player.character.maxHealth;
            }

            if (player.playerStat != null)
            {
                player.playerStat.InGameCurrencyGold = 0;
                player.playerStat.ShopRerollCount = 0;
                player.playerStat.ShopCardRemovalCount = 0;
                player.playerStat.UpgradeRerollUsedCount = 0;
            }
        }

        if (saveImmediately)
        {
            if (!SaveSystem.TrySaveGame(null, currentSaveSlot, out string saveError))
            {
                Debug.LogWarning($"[GameSceneManager] 런 종료 은신처 저장 실패(슬롯 {currentSaveSlot}): {saveError}");
            }
        }

        SyncTopHUDMode(TopHUDDisplayMode.Hideout);
        OnSceneLocationChanged?.Invoke();
    }

    /// <summary>
    /// 전투 패배 등으로 던전 런을 종료하고 즉시 은신처 상태 세이브를 디스크에 기록합니다.
    /// (타이틀 복귀 경로에서도 사망한 던전 세이브가 잔존하지 않도록 보장합니다.)
    /// </summary>
    public void FinalizeDefeatedRunState(bool saveImmediately = true)
    {
        FinalizeRunToHideoutState(saveImmediately);
    }

    /// <summary>
    /// 플레이어 캐릭터의 사망/전투 상태를 복구하고 체력을 최대치로 회복합니다.
    /// </summary>
    public void RestorePlayerCharacterState()
    {
        if (player != null)
        {
            player.ResetTransientCombatState();
            if (player.character != null)
            {
                player.character.curHealth = player.character.maxHealth;
            }
        }
    }

    /// <summary>
    /// 게임 오버 후 플레이어·런 상태를 초기화하고 은신처로 복귀 전환합니다.
    /// </summary>
    public void ReturnToHideoutAfterGameOver()
    {
        FinalizeRunToHideoutState(saveImmediately: false);
        TransitionToHideoutAsync(forceTransition: true).Forget();
    }

    /// <summary>
    /// 진행 중 런을 포기하고 공통 런 초기화를 거쳐 은신처로 복귀 전환합니다.
    /// </summary>
    public void AbandonRunToHideout()
    {
        AbandonRunToHideoutAsync().Forget();
    }

    /// <summary>
    /// 진행 중 런을 포기하고 공통 런 초기화를 거쳐 은신처로 비동기 복귀합니다.
    /// </summary>
    public UniTask AbandonRunToHideoutAsync(CancellationToken cancellationToken = default)
    {
        FinalizeRunToHideoutState(saveImmediately: true);
        return TransitionToHideoutAsync(forceTransition: true, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// 보스 클리어 후 공통 런 초기화를 거쳐 은신처로 복귀 전환합니다.
    /// </summary>
    public void CompleteRunToHideout()
    {
        CompleteRunToHideoutAsync().Forget();
    }

    /// <summary>
    /// 보스 클리어 후 공통 런 초기화를 거쳐 은신처로 비동기 복귀합니다.
    /// </summary>
    public UniTask CompleteRunToHideoutAsync(CancellationToken cancellationToken = default)
    {
        FinalizeRunToHideoutState(saveImmediately: true);
        return TransitionToHideoutAsync(forceTransition: true, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// 게임 오버 후 플레이어·런 상태를 초기화하고 패배 세이브를 확정한 뒤 타이틀 씬으로 이동합니다.
    /// </summary>
    public void ReturnToTitleAfterGameOver()
    {
        FinalizeRunToHideoutState(saveImmediately: true);
        LoadMainMenuScene();
    }

    /// <summary>
    /// 일시정지 메뉴에서 생존 상태의 진행 상황을 안전 저장한 뒤 타이틀 씬으로 이동합니다.
    /// </summary>
    public void SaveAndReturnToTitle()
    {
        bool isPlayerDead = player != null &&
                            player.character != null &&
                            player.character.isDead;

        if (!isPlayerDead)
        {
            RunManager activeRun = isInDungeon ? RunManager.instance : null;
            if (!SaveSystem.TrySaveGame(activeRun, currentSaveSlot, out string saveError))
            {
                Debug.LogWarning($"[GameSceneManager] 타이틀 복귀 전 저장 실패(슬롯 {currentSaveSlot}): {saveError}");
            }
        }

        LoadMainMenuScene();
    }

    private static void LoadMainMenuScene()
    {
        TimeScaleCoordinator.ResetAll();
        if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.LoadScene("MainMenu");
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }
    }
    #endregion
}


