using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameItem.Types;
using UnityEngine;

public class RunManager : MonoBehaviour
{
    public static RunManager instance { get; private set; }

    public BattleManager battleManager { get; private set; }

    [Header("Scene References")]
    [SerializeField] private GameMap sceneGameMap;
    public GameMap SceneGameMap => sceneGameMap;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;

            // DontDestroyOnLoad(this.gameObject);
            battleManager = new();
            battleManager.Initialize();
            battleManager.OnBattleWon += HandleBattleWon;
            battleManager.OnBattleLost += HandleBattleLost;

            // 씬에 배치된 GameMap이 인스펙터에 미할당된 경우 자동 탐색
            if (sceneGameMap == null)
            {
                sceneGameMap = GameMap.current != null ? GameMap.current : UnityEngine.Object.FindFirstObjectByType<GameMap>();
            }

            currentStage = new StageManager();
            currentStage.Initialize(sceneGameMap);

            exploreMapManager = new ExploreMapManager();

            if (string.IsNullOrEmpty(currentMapName))
            {
                currentMapName = LocationTypeRegistry.DefaultLocationKey;
            }
            if (currentStageLevel <= 0)
            {
                currentStageLevel = 1;
            }

            EnsurePlayerInstancesInitialized();
            HandleCameraBattleSpeedChanged(BattleManager.GlobalBattleSpeed);
            BattleManager.OnBattleSpeedChanged -= HandleCameraBattleSpeedChanged;
            BattleManager.OnBattleSpeedChanged += HandleCameraBattleSpeedChanged;
            LuaManager.OnBeforeLuaEnvDispose -= CleanupRunManagers;
            LuaManager.OnBeforeLuaEnvDispose += CleanupRunManagers;
        }
        else
        {
            Destroy(this.gameObject);
        }
    }

    private void HandleCameraBattleSpeedChanged(float speed)
    {
        if (CameraController.instance != null)
        {
            CameraController.instance.SetTimeScale(speed);
        }
    }

    [Header("Player Controllers")]
    public PlayerBattleController playerBattleController;
    public PlayerExploreController playerExploreController;

    private ICharacterController _activePlayerController;
    public ICharacterController activePlayerController => _activePlayerController;

    [Header("Stage & Map")]
    //맵 관련 변수
    public string currentMapName = LocationTypeRegistry.DefaultLocationKey;
    public int currentStageLevel = 1;
    public int currentExploreMapFloor = 0;
    public int CurrentRunSeed { get; set; }
    [System.NonSerialized] public ExploreNode currentExploreNode;
    [System.NonSerialized] public ExploreNode beforeExploreNode;
    [System.NonSerialized] private BattleData _activeBattleData;

    public StageManager currentStage;
    public ExploreMapManager exploreMapManager;
    public ExploreMapUI currentExploreUI;

    public static event System.Action OnRunLocationChanged;
    public static event System.Action OnNodeContextChanged;

    [Header("Pending Node Reward Session")]
    public PendingRewardSession pendingRewardSession = new PendingRewardSession();

    private PendingRewardCoordinator _rewardCoordinator;
    public PendingRewardCoordinator RewardCoordinator => _rewardCoordinator ??= new PendingRewardCoordinator(
        getOrCreateSession: () => pendingRewardSession ?? (pendingRewardSession = new PendingRewardSession()),
        getSession: () => pendingRewardSession,
        getCurrentNode: () => currentExploreNode,
        notifyNodeContextChanged: NotifyNodeContextChanged,
        saveGame: SaveGame);

    public bool HasPendingRewards => RewardCoordinator.HasPendingRewards;
    public bool CanReopenPendingRewards => RewardCoordinator.CanReopenPendingRewards;
    public int PendingRewardCount => RewardCoordinator.PendingRewardCount;

    public ShopNPC ActiveNodeShopNPC { get; private set; }
    private ActiveShopSaveData _restoredShopState;
    private bool _isNodeTransitioning;
    private bool _isResettingOrTransitioningNode;
    private bool _isCurrentNodeProceedReady;
    public bool CanReopenCurrentNodeShop => ActiveNodeShopNPC != null && ActiveNodeShopNPC.gameObject != null && ActiveNodeShopNPC.gameObject.activeInHierarchy;

    /// <summary>
    /// 현재 노드의 전투 또는 주요 상호작용을 마쳐 '다음으로 진행' 버튼으로 탐험 맵을 열 수 있는 상태인지 여부입니다.
    /// 전투 진행 중, 보스 노드(은신처 귀환 대상), 씬/노드 전환 중, 은신처 상태에서는 항상 false를 반환합니다.
    /// </summary>
    public bool CanProceedToNextNode
    {
        get
        {
            if (_isNodeTransitioning || _isResettingOrTransitioningNode)
            {
                return false;
            }

            if (GameSceneManager.instance != null && !GameSceneManager.instance.isInDungeon)
            {
                return false;
            }

            if (SceneLoadManager.instance != null && SceneLoadManager.instance.IsTransitionActive)
            {
                return false;
            }

            if (IsCurrentNodeBoss())
            {
                return false;
            }

            if (IsBattleInProgress())
            {
                return false;
            }

            return _isCurrentNodeProceedReady || (currentExploreNode != null && currentExploreNode.isCleared);
        }
    }

    public bool IsCurrentNodeBoss()
    {
        if (currentExploreNode != null &&
            currentExploreNode.encounterData != null &&
            currentExploreNode.encounterData.encountType == EncountType.Boss)
        {
            return true;
        }

        if (currentStage != null &&
            currentStage.currentMapData != null &&
            currentStage.currentMapData.EncountType == EncountType.Boss)
        {
            return true;
        }

        return false;
    }

    private bool IsBattleInProgress()
    {
        if (currentStage != null && currentStage.currentMapState == MapState.Battle)
        {
            return true;
        }

        if (battleManager != null &&
            battleManager.battleState != BattleState.None &&
            battleManager.battleState != BattleState.BattleEnd)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 현재 노드의 주요 상호작용/전투 완료 상태를 확정하고 필요 시 자동 저장 및 HUD 갱신 이벤트를 발행합니다.
    /// </summary>
    public void MarkCurrentNodeCompleted(bool saveIfInDungeon = true, bool notify = true)
    {
        if (_isResettingOrTransitioningNode)
        {
            return;
        }

        if (currentExploreNode != null)
        {
            currentExploreNode.isCleared = true;
        }

        _isCurrentNodeProceedReady = !IsCurrentNodeBoss();

        if (saveIfInDungeon && GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            SaveGame();
        }

        if (notify)
        {
            NotifyNodeContextChanged();
        }
    }

    /// <summary>
    /// 상점 창을 닫았을 때 현재 상점 노드의 진행 가능 상태를 활성화하고 필요 시 저장합니다.
    /// (상점 최초 입장 전에는 미노출 기본값을 유지하며, 창 닫기 이후 '재입장' 버튼과 함께 노출됩니다.)
    /// </summary>
    public void NotifyCurrentNodeShopClosed()
    {
        if (_isResettingOrTransitioningNode)
        {
            return;
        }

        bool isStoreNode = currentExploreNode != null &&
                           currentExploreNode.encounterData != null &&
                           currentExploreNode.encounterData.encountType == EncountType.Store;
        bool hasActiveShop = ActiveNodeShopNPC != null;
        if (!isStoreNode && !hasActiveShop)
        {
            NotifyNodeContextChanged();
            return;
        }

        bool shouldSave = false;
        if (isStoreNode && !currentExploreNode.isCleared)
        {
            currentExploreNode.isCleared = true;
            shouldSave = true;
        }

        _isCurrentNodeProceedReady = !IsCurrentNodeBoss();

        if (shouldSave && GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            SaveGame();
        }

        NotifyNodeContextChanged();
    }

    /// <summary>
    /// 던전 비전투 노드의 이벤트·시설 대화가 정상 종료되었을 때 진행 가능 상태를 갱신합니다.
    /// (상점 노드·보스 노드·전투 개시 대화·은신처 대화에서는 오활성화를 차단합니다.)
    /// </summary>
    public void NotifyCurrentNodeDialogueEnded(InteractableObject trigger = null)
    {
        if (_isResettingOrTransitioningNode)
        {
            return;
        }

        if (GameSceneManager.instance != null && !GameSceneManager.instance.isInDungeon)
        {
            return;
        }

        if (IsBattleInProgress() || IsCurrentNodeBoss())
        {
            return;
        }

        bool isStoreContext = trigger is ShopNPC ||
                              (currentExploreNode != null &&
                               currentExploreNode.encounterData != null &&
                               currentExploreNode.encounterData.encountType == EncountType.Store);
        if (isStoreContext)
        {
            return;
        }

        _isCurrentNodeProceedReady = true;
        NotifyNodeContextChanged();
    }

    /// <summary>
    /// 세이브 복원 또는 스테이지 로드 직후 현재 노드의 완료 상태를 재평가해 '다음으로 진행' 노출 플래그를 동기화합니다.
    /// </summary>
    public void ReevaluateCurrentNodeProceedState(bool notify = true)
    {
        bool shouldBeReady = currentExploreNode != null &&
                             currentExploreNode.isCleared &&
                             !IsCurrentNodeBoss() &&
                             !IsBattleInProgress() &&
                             (GameSceneManager.instance == null || GameSceneManager.instance.isInDungeon);

        _isCurrentNodeProceedReady = shouldBeReady;

        if (notify)
        {
            NotifyNodeContextChanged();
        }
    }

    public void SetActiveNodeShop(ShopNPC shopNpc)
    {
        ActiveNodeShopNPC = shopNpc;
        NotifyNodeContextChanged();
    }

    public ActiveShopSaveData ExportActiveShopStateForSave()
    {
        if (currentExploreNode != null &&
            currentExploreNode.encounterData != null &&
            currentExploreNode.encounterData.encountType == EncountType.Store)
        {
            if (ActiveNodeShopNPC != null)
            {
                return ActiveNodeShopNPC.ExportSaveState(currentExploreNode.floor, currentExploreNode.index);
            }

            if (_restoredShopState != null &&
                _restoredShopState.isValid &&
                _restoredShopState.nodeFloor == currentExploreNode.floor &&
                _restoredShopState.nodeIndex == currentExploreNode.index)
            {
                return _restoredShopState.Clone();
            }
        }

        return null;
    }

    public void RestoreActiveShopStateFromSave(ActiveShopSaveData savedShopState)
    {
        _restoredShopState = (savedShopState != null && savedShopState.isValid)
            ? savedShopState.Clone()
            : null;
    }

    public bool TryGetSavedShopStateForCurrentNode(out ActiveShopSaveData savedShopState)
    {
        if (_restoredShopState != null &&
            _restoredShopState.isValid &&
            currentExploreNode != null &&
            _restoredShopState.nodeFloor == currentExploreNode.floor &&
            _restoredShopState.nodeIndex == currentExploreNode.index)
        {
            savedShopState = _restoredShopState;
            return true;
        }

        savedShopState = null;
        return false;
    }

    public void ReopenCurrentNodeShop()
    {
        if (CanReopenCurrentNodeShop)
        {
            ActiveNodeShopNPC.OpenShopDirectly();
        }
    }

    private void Start()
    {
        // 1. 플레이어 컨트롤러 인스턴스 초기화 (Player 자체는 GameSceneManager가 소유)
        EnsurePlayerInstancesInitialized();
        if (_activePlayerController == playerExploreController &&
            playerExploreController != null &&
            (currentStage == null || currentStage.currentMapState != MapState.Battle))
        {
            playerExploreController.Activate();
        }
        SyncDungeonHUDMode();
        OnRunLocationChanged?.Invoke();

        // 2. 리워드 매니저 정적 데이터베이스 주입 및 아이템 목록 동기화
        if (GameItemRewardManager.instance != null && ModLoader.Instance != null)
        {
            GameItemRewardManager.instance.InitializeDatabases(
                ModLoader.Instance.CardDatabase,
                ModLoader.Instance.RelicDatabase,
                ModLoader.Instance.DropTableDatabase);
        }
    }

    /// <summary>
    /// 플레이어 배틀/탐색 컨트롤러가 아직 생성되지 않은 경우 1회만 생성합니다. (멱등 보장)
    /// Start() 이전의 세이브 복원 또는 맵 상태 전환 시점에서도 안전하게 선초기화되며,
    /// 이미 활성화된 _activePlayerController를 덮어쓰지 않습니다.
    /// </summary>
    public bool EnsurePlayerInstancesInitialized()
    {
        if (playerBattleController != null && playerExploreController != null)
        {
            if (_activePlayerController == null)
            {
                _activePlayerController = playerExploreController;
            }
            return true;
        }

        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null)
        {
            return false;
        }

        if (playerBattleController == null)
        {
            playerBattleController = new PlayerBattleController(player);
        }

        if (playerExploreController == null)
        {
            playerExploreController = new PlayerExploreController(player);
        }

        if (_activePlayerController == null)
        {
            _activePlayerController = playerExploreController;
        }

        return true;
    }

    private void Update()
    {
        if (currentStage != null && currentStage.currentMapState == MapState.Battle)
        {
            battleManager?.Update(Time.deltaTime);
        }
    }

    /// <summary>
    /// 던전 런 종료 시 또는 은신처 복귀 시 층수, 노드, 맵 데이터, 캐시된 탐험 맵 UI 및 잔여 전투 큐를 완전히 리셋합니다.
    /// </summary>
    public void ResetRunProgress(bool preserveDeathFeedback = false)
    {
        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager actionQueue = ActionQueueManager.Instance;
            if (actionQueue != null)
            {
                actionQueue.ClearQueue(invokeCanceled: false);
            }
        }

        if (playerBattleController != null)
        {
            playerBattleController.CancelCurrentState();
            playerBattleController.OnBattleEnd();
        }

        if (battleManager != null)
        {
            battleManager.ClearBattle(disposePlayerBattleDeck: true, preserveDeathFeedback: preserveDeathFeedback);
        }

        _isResettingOrTransitioningNode = true;
        try
        {
            if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
            {
                DialogueManager.Instance.EndDialogue(markNodeInteractionFinished: false);
            }

            ActiveNodeShopNPC = null;
            _restoredShopState = null;
            _activeBattleData = null;
            _isNodeTransitioning = false;
            CloseNodeRewardAndShopPanels();
            ClearPendingRewards(notify: false);
            _isCurrentNodeProceedReady = false;
        }
        finally
        {
            _isResettingOrTransitioningNode = false;
        }

        currentMapName = LocationTypeRegistry.DefaultLocationKey;
        currentStageLevel = 1;
        currentExploreMapFloor = 0;
        CurrentRunSeed = 0;
        currentExploreNode = null;
        beforeExploreNode = null;

        if (exploreMapManager != null)
        {
            exploreMapManager.ClearMap();
        }

        if (currentExploreUI != null)
        {
            currentExploreUI.ClearExploreMap();
            currentExploreUI = null;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.CloseBattleHUD();
            UIManager.instance.DestroyExploreMap();
            UIManager.instance.ClearWorldUILayer();
            UIManager.instance.ClearEffectAreaTiles();
        }

        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null)
        {
            GameSceneManager.instance.player.playerStat.ShopRerollCount = 0;
            GameSceneManager.instance.player.playerStat.ShopCardRemovalCount = 0;
            GameSceneManager.instance.player.playerStat.UpgradeRerollUsedCount = 0;
        }

        OnRunLocationChanged?.Invoke();
        NotifyNodeContextChanged();

        Debug.Log("[RunManager] 런 진행 데이터(스테이지, 층수, 탐험 노드, 맵, 캐시 UI)가 초기화되었습니다.");
    }

    /// <summary>
    /// 은신처에서 새 던전 런으로 출격할 때 이전 런 잔재를 완전히 파기하고 신규 시드로 새 탐험 맵을 생성합니다. (이중 안전망)
    /// </summary>
    public void PrepareNewRun(int mapLength = 15, int? runSeedOverride = null)
    {
        ResetRunProgress();

        if (exploreMapManager == null)
        {
            exploreMapManager = new ExploreMapManager();
        }

        int resolvedSeed = (runSeedOverride.HasValue && runSeedOverride.Value != 0)
            ? runSeedOverride.Value
            : ExploreMapManager.GenerateNonZeroRunSeed();
        CurrentRunSeed = resolvedSeed;

        exploreMapManager.GenerateMap(mapLength, currentStageLevel, runSeedOverride: CurrentRunSeed);

        if (GameItemRewardManager.instance != null)
        {
            GameItemRewardManager.instance.SetRunSeed(CurrentRunSeed);
        }

        ExploreMapData mapData = exploreMapManager.MapData;
        if (mapData != null && mapData.floors != null && mapData.floors.Count > 0 &&
            mapData.floors[0] != null && mapData.floors[0].nodes != null && mapData.floors[0].nodes.Count > 0)
        {
            currentExploreNode = mapData.floors[0].nodes[0];
            currentExploreNode.isVisited = true;
        }

        SyncDungeonHUDMode();
        OnRunLocationChanged?.Invoke();
        NotifyNodeContextChanged();
        Debug.Log("[RunManager] 새 던전 런 초기화 및 신규 탐험 맵 생성을 완료했습니다.");
    }

    /// <summary>
    /// 새 던전 런을 초기화하고 0층 시작 방(축복 제단 포함)을 즉시 스테이지에 로드합니다.
    /// 세이브 복원 경로(ResumeRunAfterLoad)와 동일하게 현재 노드의 맵·플레이어·NPC 스폰을 보장합니다.
    /// </summary>
    public void StartNewRun(int mapLength = 15, int? runSeedOverride = null)
    {
        PrepareNewRun(mapLength, runSeedOverride);
        EnsurePlayerInstancesInitialized();

        if (currentExploreNode != null)
        {
            LoadCurrentNodeDataInMap();
        }
        else if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.FadeOutAsync(0.35f).Forget();
        }

        NotifyNodeContextChanged();
    }

    private void SyncDungeonHUDMode()
    {
        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.SyncTopHUDMode(TopHUDDisplayMode.Dungeon);
            return;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.SetTopHUDMode(TopHUDDisplayMode.Dungeon);
        }
    }


    public void SaveGame()
    {
        TrySaveGame(out _);
    }

    public bool TrySaveGame()
    {
        return TrySaveGame(out _);
    }

    public bool TrySaveGame(out string errorMessage)
    {
        int slot = GameSceneManager.instance != null ? GameSceneManager.instance.currentSaveSlot : 1;
        return SaveSystem.TrySaveGame(this, slot, out errorMessage);
    }

    /// <summary>
    /// 탐험 맵 UI가 생성되지 않았거나 노드가 비어 있으면 생성·초기화하고, 화면에 표시되도록 엽니다.
    /// </summary>
    public ExploreMapUI OpenOrShowExploreMap(int mapLength = 15)
    {
        if (UIManager.instance == null) return null;

        ExploreMapUI exploreMapUI = UIManager.instance.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP);
        if (exploreMapUI == null)
        {
            // 비활성 상태로 먼저 생성하여 CreateExploreMap 이후 PushActiveUIPanel 시 OnOpen(화살표/시각 동기화)이 한 번에 실행되도록 함
            exploreMapUI = UIManager.instance.OpenUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP, UILayerType.Popup, false);
        }

        if (exploreMapUI == null) return null;

        currentExploreUI = exploreMapUI;

        ExploreMapData activeMapData = exploreMapManager != null ? exploreMapManager.MapData : null;
        if (exploreMapUI.MapNodes == null || exploreMapUI.MapNodes.Count == 0 || !exploreMapUI.IsSyncedWithMapData(activeMapData))
        {
            exploreMapUI.CreateExploreMap(mapLength);
        }

        if (!exploreMapUI.gameObject.activeSelf)
        {
            UIManager.instance.PushActiveUIPanel(exploreMapUI);
        }

        return exploreMapUI;
    }

    /// <summary>
    /// 세이브 데이터 복원 후 노드 진행 상태에 맞춰 현재 방 맵을 재구축하고, 이미 완료된 방이면 탐험 맵 창을 함께 엽니다.
    /// </summary>
    public void ResumeRunAfterLoad()
    {
        EnsurePlayerInstancesInitialized();
        SyncDungeonHUDMode();
        OnRunLocationChanged?.Invoke();

        if (currentExploreNode != null)
        {
            LoadCurrentNodeDataInMap();
            ReevaluateCurrentNodeProceedState(notify: false);
            if (currentExploreNode.isCleared && !HasPendingRewards && !IsCurrentNodeBoss())
            {
                OpenOrShowExploreMap();
            }
        }
        else
        {
            ReevaluateCurrentNodeProceedState(notify: false);
            OpenOrShowExploreMap();
        }

        NotifyNodeContextChanged();
        if (HasPendingRewards)
        {
            OpenPendingRewardUI();
        }
    }

    /// <summary>
    /// 전투 시드와 적 슬롯 인덱스를 조합해 적 AI 무작위 타깃 추첨(RandomEnemy)용 독립 시드를 파생합니다.
    /// </summary>
    public static int DeriveEnemyTargetSeed(int battleSeed, int enemyIndex)
    {
        return unchecked((battleSeed * 1009) ^ ((enemyIndex + 1) * 0x45D9F3B) ^ 0x3A8C1E75);
    }

    private int ResolveCurrentBattleSeed()
    {
        if (currentExploreNode != null && currentExploreNode.encounterData != null)
        {
            EncounterData enc = currentExploreNode.encounterData;
            if (enc.stageSeed != 0)
            {
                return enc.stageSeed;
            }
            return StageManager.ComputeDeterministicStageSeed(
                currentExploreNode.floor,
                currentExploreNode.index,
                enc.mapDataId,
                enc.battleDataId);
        }

        return System.Environment.TickCount;
    }

    public void OnMapStateChanged(MapState newState)
    {
        EnsurePlayerInstancesInitialized();

        // 이전 탐색 컨트롤러 해제
        if (_activePlayerController == playerExploreController && playerExploreController != null)
        {
            playerExploreController.Deactivate();
        }

        if (newState == MapState.Battle)
        {
            if (playerBattleController == null)
            {
                Debug.LogError("[RunManager] playerBattleController가 초기화되지 않아 전투 상태 전환을 중단합니다.");
                return;
            }

            _isCurrentNodeProceedReady = false;
            _activePlayerController = playerBattleController;

            // 이전 전투 잔여 상태를 먼저 정리한 뒤, 동기 인트로 경로에서도 BattleDeck·IOnBattleEnd 구독이 선행 완료되도록 OnBattleStart 호출
            if (battleManager != null)
            {
                battleManager.ClearBattle();
            }

            int battleSeed = ResolveCurrentBattleSeed();
            playerBattleController.OnBattleStart(battleSeed);

            // 전투 매니저 시작!
            List<ICharacterController> players = new List<ICharacterController> { playerBattleController };
            List<ICharacterController> enemies = new List<ICharacterController>();
            if (currentStage != null && currentStage.currentEnemyControllers != null)
            {
                for (int i = 0; i < currentStage.currentEnemyControllers.Count; i++)
                {
                    ICharacterController enemyController = currentStage.currentEnemyControllers[i];
                    if (enemyController is NPCUnitController npcController)
                    {
                        npcController.SetRandomSeed(DeriveEnemyTargetSeed(battleSeed, i));
                    }
                    enemies.Add(enemyController);
                }
            }

            if (battleManager != null)
            {
                battleManager.InitBattle(players, enemies);
            }

            GameMap battleMap = (currentStage != null && currentStage.currentGameMap != null)
                ? currentStage.currentGameMap
                : GameMap.current;
            bool isBattleActiveAfterInit = battleManager == null ||
                                           (battleManager.battleState != BattleState.None && battleManager.battleState != BattleState.BattleEnd);
            if (battleMap != null && isBattleActiveAfterInit)
            {
                battleMap.SetHexHoverEnabled(true);
                battleMap.SetGridVisibility(true, immediate: false);
            }

            if (AudioManager.Instance != null)
            {
                bool isBossBattle =
                    (currentExploreNode != null && currentExploreNode.encounterData != null && currentExploreNode.encounterData.encountType == EncountType.Boss) ||
                    (currentStage != null && currentStage.currentMapData != null && currentStage.currentMapData.EncountType == EncountType.Boss);
                AudioManager.Instance.PlayBGM(isBossBattle ? AudioCueKeys.BGM_BATTLE_BOSS : AudioCueKeys.BGM_BATTLE_NORMAL);
            }
        }
        else
        {
            _activePlayerController = playerExploreController;
            if (playerExploreController != null)
            {
                playerExploreController.Activate();
            }

            if (AudioManager.HasInstance)
            {
                AudioManager.Instance.StopBGM(1.0f);
            }

            if (UIManager.instance != null)
            {
                UIManager.instance.ClearWorldUILayer();
            }
            GameMap nonBattleMap = (currentStage != null && currentStage.currentGameMap != null)
                ? currentStage.currentGameMap
                : GameMap.current;
            if (nonBattleMap != null)
            {
                nonBattleMap.SetHexHoverEnabled(false);
                nonBattleMap.SetGridVisibility(false, immediate: false);
            }

            if (battleManager != null)
            {
                // 전투 승리/패배(BattleEnd) 직후 맵 전환 시에는 사망 모션 및 결정타 셰이크·히트스톱을 보존합니다.
                bool preserveDeathFeedback = battleManager.battleState == BattleState.BattleEnd;
                battleManager.ClearBattle(disposePlayerBattleDeck: true, preserveDeathFeedback: preserveDeathFeedback);
            }
        }
    }

    #region Battle Event Handlers

    #region Pending Reward Session (PendingRewardCoordinator 위임)

    public void NotifyNodeContextChanged()
    {
        OnNodeContextChanged?.Invoke();
    }

    public int GetDefaultCardChoiceCount() => RewardCoordinator.GetDefaultCardChoiceCount();

    public void ClearPendingRewards(bool notify = true) => RewardCoordinator.ClearPendingRewards(notify);

    public void NotifyPendingRewardUIClosed() => RewardCoordinator.NotifyPendingRewardUIClosed();

    public List<PendingRewardEntry> ExportPendingRewardsForSave() => RewardCoordinator.ExportPendingRewardsForSave();

    public void RestorePendingRewardsFromSave(List<PendingRewardEntry> savedEntries) => RewardCoordinator.RestorePendingRewardsFromSave(savedEntries);

    public void PopulateBattleVictoryRewards(int bonusGold = 0, BattleData battleData = null)
        => RewardCoordinator.PopulateBattleVictoryRewards(bonusGold, battleData ?? ResolveCurrentBattleData());

    public void PopulateRewardDataToSession(RewardData rewardData, int bonusGold = 0) => RewardCoordinator.PopulateRewardDataToSession(rewardData, bonusGold);

    public PendingRewardEntry AddSingleRewardToSession(RewardType rewardType, string referenceID, int amount = 1)
        => RewardCoordinator.AddSingleRewardToSession(rewardType, referenceID, amount);

    public RewardListUIHandler OpenPendingRewardUI() => RewardCoordinator.OpenPendingRewardUI();

    public bool TryClaimPendingReward(string entryId, CardData selectedCard = null, RelicData resolvedRelic = null)
        => RewardCoordinator.TryClaimPendingReward(entryId, selectedCard, resolvedRelic);

    public void CloseNodeRewardAndShopPanels() => RewardCoordinator.CloseNodeRewardAndShopPanels();

    #endregion

    private void HandleBattleWon()
    {
        Debug.Log("[RunManager] 전투 승리 이벤트 수신: 맵 상태 복귀 및 보상 처리 시작");
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_BATTLE_VICTORY, 0f);

        if (currentStage != null)
        {
            currentStage.currentMapState = MapState.None;
        }

        // 전투 중 누적된 처치 골드를 미수령 보상 세션에 적재 (저주 찬탈자의 탐욕 골드 -20% 배율 반영)
        int battleGold = (battleManager != null) ? battleManager.accumulativeGoldReward : 0;
        if (battleManager != null)
        {
            battleManager.accumulativeGoldReward = 0; // 중복 합산 방지
        }
        if (battleGold > 0 && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            battleGold = Mathf.RoundToInt(battleGold * GameSceneManager.instance.player.GetBattleGoldRewardMultiplier());
        }

        BattleData activeBattleData = ResolveCurrentBattleData();
        _activeBattleData = null;
        PopulateBattleVictoryRewards(battleGold, activeBattleData);

        if (currentExploreNode != null)
        {
            currentExploreNode.isCleared = true;
            if (currentExploreNode.encounterData != null &&
                currentExploreNode.encounterData.encountType == EncountType.Boss &&
                GameSceneManager.instance != null &&
                GameSceneManager.instance.player != null)
            {
                GameSceneManager.instance.player.MarkWeaponClassCleared(GameSceneManager.instance.player.CurrentWeaponClass);
            }
        }
        _isCurrentNodeProceedReady = !IsCurrentNodeBoss();
        SaveGame();

        OnMapStateChanged(MapState.None);
        NotifyNodeContextChanged();
        OpenPendingRewardUI();
    }

    private void HandleBattleLost()
    {
        Debug.Log("[RunManager] 전투 패배 이벤트 수신: 메타 정산 및 런 종료 원자 저장 후 게임 오버 패널을 엽니다.");
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_BATTLE_DEFEAT, 0f);

        int defeatedFloor = currentExploreMapFloor;
        string defeatedMapName = currentMapName;
        int defeatedGold = 0;
        int settledMemoryShards = 0;

        Player activePlayer = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (activePlayer != null && activePlayer.playerStat != null)
        {
            defeatedGold = activePlayer.playerStat.InGameCurrencyGold;

            // 미수령 보상 세션에 남아 있는 기억의 조각이 있으면 유실되지 않도록 패배 정산에 반영
            if (pendingRewardSession != null && pendingRewardSession.Count > 0)
            {
                List<PendingRewardEntry> pendingEntries = pendingRewardSession.ExportEntriesCopy();
                for (int i = 0; i < pendingEntries.Count; i++)
                {
                    PendingRewardEntry entry = pendingEntries[i];
                    if (entry != null && entry.rewardType == RewardType.MemorySharp && entry.amount > 0)
                    {
                        activePlayer.playerStat.InGameCurrencyMemorySharp += entry.amount;
                    }
                }
            }

            settledMemoryShards = activePlayer.playerStat.InGameCurrencyMemorySharp;
        }

        // GameOver 화면 진입 전 런 종료(isInDungeon = false), 플레이어 은신처 복원(Gold=0) 및 메타 정산을 즉시 원자 저장 (강제 종료 퍼마데스 회피·재화 유실 차단)
        bool preserveDeathFeedback = battleManager != null && battleManager.battleState == BattleState.BattleEnd;
        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.FinalizeRunToHideoutState(saveImmediately: true, preserveDeathFeedback: preserveDeathFeedback);
        }
        else
        {
            ResetRunProgress(preserveDeathFeedback: preserveDeathFeedback);
        }

        if (UIManager.instance != null)
        {
            GameOverPanel panel = UIManager.instance.OpenUI<GameOverPanel>(UIConstants.PANEL_GAME_OVER, UILayerType.Popup, true);
            if (panel != null)
            {
                panel.Setup(defeatedFloor, defeatedMapName, defeatedGold, settledMemoryShards);
            }
        }
    }

    #endregion

    private void CleanupRunManagers()
    {
        BattleManager.OnBattleSpeedChanged -= HandleCameraBattleSpeedChanged;
        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager actionQueue = ActionQueueManager.Instance;
            if (actionQueue != null)
            {
                actionQueue.ClearQueue(invokeCanceled: false);
            }
        }

        // C# 컨트롤러 및 매니저 생명주기 마무리 (Dispose 일괄 호출, 멱등 보장)
        if (playerBattleController != null)
        {
            playerBattleController.Dispose();
            playerBattleController = null;
        }
        if (playerExploreController != null)
        {
            playerExploreController.Dispose();
            playerExploreController = null;
        }
        _activePlayerController = null;

        if (battleManager != null)
        {
            battleManager.OnBattleWon -= HandleBattleWon;
            battleManager.OnBattleLost -= HandleBattleLost;
            battleManager.Dispose();
            battleManager = null;
        }

        if (currentStage != null)
        {
            currentStage.Dispose();
            currentStage = null;
        }

        ActiveNodeShopNPC = null;
        _restoredShopState = null;
        _activeBattleData = null;
        _isNodeTransitioning = false;
        _isResettingOrTransitioningNode = false;
        _isCurrentNodeProceedReady = false;
        ClearPendingRewards(notify: false);
    }

    void OnDestroy()
    {
        if (instance != null && instance != this)
        {
            return;
        }

        LuaManager.OnBeforeLuaEnvDispose -= CleanupRunManagers;
        CleanupRunManagers();

        if (instance == this)
        {
            instance = null;
        }
    }

    /// <summary>
    /// 플레이어가 전투 중 탐험 지도 이동 제한을 우회할 수 있는지(테스트 통행증 등) 확인합니다.
    /// </summary>
    public bool HasBattleMapLockBypass(Player playerOverride = null)
    {
        Player player = playerOverride ?? (GameSceneManager.instance != null ? GameSceneManager.instance.player : null);
        return player != null && player.playerStat != null && player.playerStat.CanBypassBattleMapLock;
    }

    /// <summary>
    /// 현재 게임 상태에 따라 탐험 지도를 통해 다음 노드로 이동할 수 있는지 판정합니다.
    /// </summary>
    public bool CanMoveToNextNode(out string blockReason)
    {
        bool isDialogueActive = DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive;
        return CanMoveToNextNode(null, isDialogueActive, out blockReason);
    }

    /// <summary>
    /// 플레이어 및 대화 상태 주입을 지원하여 탐험 지도 다음 노드 이동 가능 여부와 차단 사유를 판정합니다.
    /// </summary>
    public bool CanMoveToNextNode(Player playerOverride, bool isDialogueActive, out string blockReason)
    {
        if (isDialogueActive)
        {
            blockReason = "NPC 대화 중에는 다음 노드로 이동할 수 없습니다.";
            return false;
        }

        bool isBattleActive =
            (currentStage != null && currentStage.currentMapState == MapState.Battle) ||
            (battleManager != null && battleManager.battleState != BattleState.None && battleManager.battleState != BattleState.BattleEnd);

        if (isBattleActive)
        {
            if (HasBattleMapLockBypass(playerOverride))
            {
                blockReason = string.Empty;
                return true;
            }

            blockReason = "전투를 완료해야 다음 노드로 이동할 수 있습니다.";
            return false;
        }

        blockReason = string.Empty;
        return true;
    }

    /// <summary>
    /// 테스트 우회 등으로 전투 중 다음 노드로 강제 이동할 때 액션 큐, 전투 상태, 컨트롤러 및 전투 UI를 안전하게 정리합니다.
    /// </summary>
    public void CleanupActiveBattleForForcedMove()
    {
        _activeBattleData = null;

        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager.Instance.ClearQueue();
        }

        if (currentStage != null)
        {
            currentStage.currentMapState = MapState.None;
        }

        if (playerBattleController != null)
        {
            playerBattleController.CancelCurrentState();
        }

        OnMapStateChanged(MapState.None);

        // OnMapStateChanged 내부의 DispatchBattleEnd를 타지 못했거나 잔여 UI가 남은 경우를 대비한 멱등 정리 보장
        if (playerBattleController != null)
        {
            playerBattleController.OnBattleEnd();
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.ClearEffectAreaTiles();
        }
    }

    public void MoveToNode(ExploreNodeUI nextNodeUI)
    {
        if (nextNodeUI == null || nextNodeUI.NodeData == null) return;
        if (_isNodeTransitioning)
        {
            Debug.LogWarning("[RunManager] 노드 이동 전환이 이미 진행 중이므로 중복 요청을 무시합니다.");
            return;
        }

        if (!CanMoveToNextNode(out string blockReason))
        {
            Debug.LogWarning($"[RunManager] 노드 이동이 차단되었습니다: {blockReason}");
            return;
        }

        if ((currentStage != null && currentStage.currentMapState == MapState.Battle) ||
            (battleManager != null && battleManager.battleState != BattleState.None))
        {
            CleanupActiveBattleForForcedMove();
        }

        _isResettingOrTransitioningNode = true;
        try
        {
            ActiveNodeShopNPC = null;
            _restoredShopState = null;
            _activeBattleData = null;
            _isNodeTransitioning = false;
            CloseNodeRewardAndShopPanels();
            ClearPendingRewards(notify: false);
            _isCurrentNodeProceedReady = false;
        }
        finally
        {
            _isResettingOrTransitioningNode = false;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.ClearWorldUILayer();
        }

        // 이전의 노드를 저장 후 다음 노드로 변경
        beforeExploreNode = currentExploreNode;
        if (beforeExploreNode != null)
        {
            beforeExploreNode.isVisited = true;
        }

        currentExploreNode = nextNodeUI != null ? nextNodeUI.NodeData : null;
        if (currentExploreNode != null)
        {
            currentExploreNode.isVisited = true;
        }
        currentExploreMapFloor += 1;
        OnRunLocationChanged?.Invoke();
        NotifyNodeContextChanged();

        // 다음 층으로 이동했으므로 플레이어 시야 범위 내의 노드 데이터 공개 상태 갱신
        if (exploreMapManager != null)
        {
            int checkLength = GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null
                ? GameSceneManager.instance.player.playerStat.MapFloorCheckLength
                : 3;
            exploreMapManager.RevealNodesByFloor(currentExploreMapFloor, checkLength);
        }

        bool willTransitionWithFade = SceneLoadManager.instance != null;
        if (willTransitionWithFade)
        {
            _isNodeTransitioning = true;
        }

        // 이동 시작 시 화면에 열려있는 ExploreMap 창 닫기 요청
        if (UIManager.instance != null)
        {
            UIManager.instance.CloseUI(UIConstants.PANEL_EXPLORE_MAP);
        }

        if (willTransitionWithFade)
        {
            TransitionCurrentNodeWithFadeAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }
        else
        {
            LoadCurrentNodeDataInMap();
            SaveGame();
        }
    }

    private async UniTaskVoid TransitionCurrentNodeWithFadeAsync(CancellationToken cancellationToken)
    {
        bool fadeOutTriggered = false;
        try
        {
            if (SceneLoadManager.instance != null)
            {
                await SceneLoadManager.instance.FadeInAsync(0.35f, cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested || this == null)
            {
                return;
            }

            LoadCurrentNodeDataInMap();
            fadeOutTriggered = true;
            SaveGame();
        }
        catch (OperationCanceledException)
        {
            // 씬 전환 또는 파괴에 의한 정상 취소는 무시
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        finally
        {
            _isNodeTransitioning = false;
            NotifyNodeContextChanged();
            if (!fadeOutTriggered &&
                SceneLoadManager.instance != null &&
                !SceneLoadManager.instance.IsTransitionActive &&
                SceneLoadManager.instance.screenFader != null)
            {
                SceneLoadManager.instance.screenFader.HideImmediate();
            }
        }
    }

    private void LoadCurrentNodeDataInMap()
    {
        _activeBattleData = null;
        Debug.Log("currentExploreNode = " + (currentExploreNode != null ? currentExploreNode.encounterData.encountType.ToString() : "null"));

        if (currentExploreNode != null && currentStage != null)
        {
            currentStage.GenerateStage(currentExploreNode);

            switch (currentExploreNode.encounterData.extraEncountType)
            {
                case ExtraEncountType.None:
                    break;
                case ExtraEncountType.Insight:
                    if (!string.IsNullOrEmpty(currentExploreNode.encounterData.interactableDataId) &&
                        ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase != null &&
                        ModLoader.Instance.InteractableDatabase.TryGetValue(currentExploreNode.encounterData.interactableDataId, out var interactableData))
                    {
                        currentStage.GenerateNPC(currentStage.currentMapData, EncountType.Secret, interactableData, currentExploreNode.isExtraInteractableUsed);
                    }
                    break;
                case ExtraEncountType.ShineWell:
                    break;
            }

            if (currentStage.currentMapData != null && !string.IsNullOrWhiteSpace(currentStage.currentMapData.locationType))
            {
                currentMapName = LocationTypeRegistry.GetCanonicalKey(currentStage.currentMapData.locationType);
            }
            else if (currentExploreNode.encounterData != null && !string.IsNullOrWhiteSpace(currentExploreNode.encounterData.locationType))
            {
                currentMapName = LocationTypeRegistry.GetCanonicalKey(currentExploreNode.encounterData.locationType);
            }
            else if (string.IsNullOrEmpty(currentMapName))
            {
                currentMapName = LocationTypeRegistry.DefaultLocationKey;
            }

            if (currentStageLevel <= 0)
            {
                currentStageLevel = 1;
            }

            // 맵 생성이 끝난 후 RunManager에게 상태 전이 알림
            OnMapStateChanged(currentStage.currentMapState);
            ReevaluateCurrentNodeProceedState(notify: false);
            OnRunLocationChanged?.Invoke();
            NotifyNodeContextChanged();
        }

        if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.FadeOutAsync(0.35f).Forget();
        }
    }

    public void SpawnMonsterInBattleNodeData(BattleData nodeData)
    {
        if (nodeData == null || currentStage == null) return;

        string loc = (currentStage.currentMapData != null && !string.IsNullOrWhiteSpace(currentStage.currentMapData.locationType))
            ? LocationTypeRegistry.GetCanonicalKey(currentStage.currentMapData.locationType)
            : LocationTypeRegistry.DefaultLocationKey;
        Character playerChar = (GameSceneManager.instance != null && GameSceneManager.instance.player != null) ? GameSceneManager.instance.player.character : null;

        int currentFloor = currentExploreNode != null ? currentExploreNode.floor : -1;
        _activeBattleData = nodeData;
        _isCurrentNodeProceedReady = false;
        currentStage.GenerateStage(loc, EncountType.Battle, playerChar, null, nodeData, floor: currentFloor);
        if (currentStage.currentMapState != MapState.Battle)
        {
            _activeBattleData = null;
            OnMapStateChanged(currentStage.currentMapState);
            NotifyNodeContextChanged();
            return;
        }
        OnMapStateChanged(MapState.Battle);
        NotifyNodeContextChanged();
    }

    private BattleData ResolveCurrentBattleData()
    {
        if (_activeBattleData != null)
        {
            return _activeBattleData;
        }

        if (currentExploreNode != null &&
            currentExploreNode.encounterData != null &&
            !string.IsNullOrEmpty(currentExploreNode.encounterData.battleDataId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.BattleDatabase != null &&
            ModLoader.Instance.BattleDatabase.TryGetValue(currentExploreNode.encounterData.battleDataId, out BattleData battleData))
        {
            return battleData;
        }

        return null;
    }

    /// <summary>
    /// 망각의 샘(회복) 선택 시 플레이어 체력을 비율만큼 회복하고 노드 완료 및 자동 저장을 수행합니다.
    /// </summary>
    public bool ExecuteRestoreHeal(float healRatio = 0.3f)
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.character == null)
        {
            return false;
        }

        float maxHp = player.character.maxHealth;
        int healAmount = Mathf.RoundToInt(maxHp * healRatio);
        player.character.TakeHeal(new EventStructs.HealInfo(null, player.character, healAmount, EventStructs.HealFlag.Normal));
        Debug.Log($"[RunManager] 망각의 샘 회복: +{healAmount} (Current: {player.character.curHealth}/{player.character.maxHealth})");

        MarkRestoreNodeCompletedAndSave();
        return true;
    }

    /// <summary>
    /// 망각의 샘(카드 제거) 선택 시 지정된 카드를 덱에서 제거하고 노드 완료 및 자동 저장을 수행합니다.
    /// </summary>
    public bool ExecuteRestoreEraseCard(int cardRuntimeId)
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.deck == null)
        {
            return false;
        }

        player.deck.RemoveCard(cardRuntimeId);
        MarkRestoreNodeCompletedAndSave();
        return true;
    }

    private void MarkRestoreNodeCompletedAndSave()
    {
        MarkCurrentNodeCompleted(saveIfInDungeon: true, notify: true);
    }
}
