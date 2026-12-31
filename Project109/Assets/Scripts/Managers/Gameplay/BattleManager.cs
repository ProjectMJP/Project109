using System;
using System.Collections.Generic;
using EventStructs;
using UnityEngine;

public enum BattleState
{
    None,
    Intro,
    Combat,
    TurnInProgress,
    BattleEnd,
}

public enum BattleResultType
{
    Victory,
    Defeat,
    Escape,
}

public class BattleManager : IInitializable, IDisposable
{
    private const string PREF_BATTLE_SPEED_INDEX = "Settings_BattleSpeedIndex";
    public static readonly float[] SpeedSteps = { 1.0f, 1.5f, 2.0f };
    public static int CurrentSpeedIndex { get; private set; }
    public static float GlobalBattleSpeed => SpeedSteps[CurrentSpeedIndex];
    public static event Action<float> OnBattleSpeedChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadSavedBattleSpeedOnStartup()
    {
        int savedIndex = PlayerPrefs.GetInt(PREF_BATTLE_SPEED_INDEX, 0);
        SetGlobalBattleSpeedIndex(savedIndex, savePrefs: false);
    }

    public static void SetGlobalBattleSpeedIndex(int index, bool savePrefs = true)
    {
        int clampedIndex = Mathf.Clamp(index, 0, SpeedSteps.Length - 1);
        CurrentSpeedIndex = clampedIndex;

        float speed = GlobalBattleSpeed;
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            RunManager.instance.battleManager.battleTimeScale = speed;
        }

        if (savePrefs)
        {
            PlayerPrefs.SetInt(PREF_BATTLE_SPEED_INDEX, clampedIndex);
            PlayerPrefs.Save();
        }

        OnBattleSpeedChanged?.Invoke(speed);
    }

    public static void SetGlobalBattleSpeed(float speed, bool savePrefs = true)
    {
        int bestIndex = 0;
        float minDiff = float.MaxValue;
        for (int i = 0; i < SpeedSteps.Length; i++)
        {
            float diff = Mathf.Abs(SpeedSteps[i] - speed);
            if (diff < minDiff)
            {
                minDiff = diff;
                bestIndex = i;
            }
        }

        SetGlobalBattleSpeedIndex(bestIndex, savePrefs);
    }

    public static void CycleGlobalBattleSpeed()
    {
        int nextIndex = (CurrentSpeedIndex + 1) % SpeedSteps.Length;
        SetGlobalBattleSpeedIndex(nextIndex, savePrefs: true);
    }

    public BattleManager()
    {
        battleTimeScale = GlobalBattleSpeed;
        OnBattleSpeedChanged -= HandleBattleSpeedChanged;
        OnBattleSpeedChanged += HandleBattleSpeedChanged;
    }

    public void Initialize()
    {
        // 초기화 필요한 멤버 변수가 있다면 여기서 처리
        battleTimeScale = GlobalBattleSpeed;
        OnBattleSpeedChanged -= HandleBattleSpeedChanged;
        OnBattleSpeedChanged += HandleBattleSpeedChanged;
    }

    private void HandleBattleSpeedChanged(float speed)
    {
        battleTimeScale = speed;
        if (CameraController.instance != null)
        {
            CameraController.instance.SetTimeScale(speed);
        }
    }

    public void Dispose()
    {
        OnBattleSpeedChanged -= HandleBattleSpeedChanged;
        GameMap.OnAnyTileTerrainChanged -= HandleMapTileTerrainChanged;
        UnsubscribeGlobalVfxEvents();
        OnBattleIntroRequested = null;
        OnBattleWon = null;
        OnBattleLost = null;
        OnBattleEnded = null;
        OnTurnStarted = null;
        OnTimelineDirty = null;
        OnBattlefieldStateChanged = null;

        if (LuaManager.IsShuttingDown || LuaManager.IsDisposing)
        {
            // 종료/LuaEnv 해제 경로에서는 Lua OnTurnEnd·OnBattleEnd 콜백을 유발하지 않고 안전 정리만 수행합니다.
            CleanupCombatantsForShutdown();
            battleState = BattleState.None;
            accumulativeGoldReward = 0;

            if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
            {
                GameSceneManager.instance.player.DisposeBattleDeck(suppressEvents: true);
            }
        }
        else
        {
            ClearBattle();
        }
    }

    #region Battle Events

    /// <summary>전투 인트로 연출 시작 요청 이벤트. 구독자가 연출 완료 후 인자로 넘겨진 onComplete(StartCombat)를 호출합니다.</summary>
    public event Action<Action> OnBattleIntroRequested;

    /// <summary>전투 승리 시 발행되는 이벤트 (상위 시스템에서 보상 및 맵 상태 복귀 처리)</summary>
    public event Action OnBattleWon;

    /// <summary>전투 패배 시 발행되는 이벤트</summary>
    public event Action OnBattleLost;

    /// <summary>전투 종료 시 결과 타입과 함께 발행되는 이벤트</summary>
    public event Action<BattleResultType> OnBattleEnded;

    /// <summary>유닛(아군/적군)의 턴이 시작될 때 해당 컨트롤러와 함께 발행되는 이벤트</summary>
    public event Action<ICharacterController> OnTurnStarted;

    /// <summary>턴 시작/종료·전투원 합류/사망 등으로 타임라인 순서 재계산이 필요할 때 발행됩니다.</summary>
    public event Action OnTimelineDirty;

    /// <summary>전투 개시, 턴 전환, 유닛 이동/이펙트/사망 등으로 전장 상태가 변해 카드 사용 가능성 재평가가 필요할 때 발행됩니다.</summary>
    public event Action OnBattlefieldStateChanged;

    #endregion

    #region Battle State

    public BattleState battleState { get; private set; } = BattleState.None;

    private struct TurnReadyEntry
    {
        public ICharacterController controller;
        public bool isConsecutivePriority;
    }

    private List<ICharacterController> playerTeam = new();
    private List<ICharacterController> enemyTeam = new();
    private readonly List<TurnReadyEntry> _turnReadyQueue = new();
    private readonly List<Character> _pendingDeadCharacters = new();
    private readonly List<Character> _flushDeadCharactersBuffer = new();
    private readonly Queue<Action> _postResolutionHooks = new();
    private readonly TimelinePredictor _timelinePredictor = new TimelinePredictor();
    private Action _flushResolutionBarrierCallback;
    private ICharacterController _pendingStunTurnInterruption;
    private ICharacterController _primaryPlayerController;
    public IReadOnlyList<ICharacterController> PlayerTeam => playerTeam;
    public IReadOnlyList<ICharacterController> EnemyTeam => enemyTeam;
    public ICharacterController currentTurnController { get; private set; }
    public int TurnReadyQueueCount => _turnReadyQueue.Count;
    public float battleTimeScale = 1f;
    public int accumulativeGoldReward { get; set; }

    /// <summary>현재 전투 정산 배리어 스코프가 활성 중인지 여부입니다.</summary>
    public bool IsInResolutionScope => CombatResolutionBarrier.IsInScope;

    /// <summary>현재 중첩된 전투 정산 배리어 스코프 깊이입니다.</summary>
    public int ResolutionScopeDepth => CombatResolutionBarrier.ScopeDepth;

    /// <summary>
    /// 중첩 가능한 전투 정산 배리어 스코프를 시작합니다.
    /// 배리어 내부에서는 사망 시 즉시 승패 종료·EndTurn·적 비활성화·Lua Dispose를 수행하지 않고 지연 대기열에 적재합니다.
    /// </summary>
    public void BeginResolutionScope()
    {
        if (_flushResolutionBarrierCallback == null)
        {
            _flushResolutionBarrierCallback = FlushResolutionBarrier;
        }
        CombatResolutionBarrier.RegisterHost(this, _flushResolutionBarrierCallback);
        CombatResolutionBarrier.BeginScope();
    }

    /// <summary>
    /// 전투 정산 배리어 스코프를 종료합니다.
    /// 최외곽 배리어가 닫힐 때 ① FIFO 반응 큐 정산 → ② 패배 최우선 승패 판정 → ③ 지연 사망 정리/Dispose 순으로 확정합니다.
    /// </summary>
    public void EndResolutionScope()
    {
        CombatResolutionBarrier.EndScope();
    }

    /// <summary>배리어 내 FIFO 연쇄 반응 큐에 반응 콜백을 적재합니다. (총 상한 64회)</summary>
    public bool EnqueueReaction(Action reaction)
    {
        return CombatResolutionBarrier.EnqueueReaction(reaction);
    }

    /// <summary>전투 속행 시 배리어 종료 단계(사망 정리 직후)에 실행할 후속 훅(예: 보스 페이즈 전환)을 예약합니다.</summary>
    public void EnqueuePostResolutionHook(Action hook)
    {
        if (hook == null) return;
        _postResolutionHooks.Enqueue(hook);
    }

    /// <summary>
    /// 현재 전투원들의 다음 1회 행동 순서 및 플레이어 다음 차례(이월 포함)를 예측합니다. (GC 무할당)
    /// </summary>
    public void PredictTimeline(List<TimelineEntry> results, in TimelinePreviewRequest preview = default)
    {
        ICharacterController consecutivePriorityController = null;
        for (int i = 0; i < _turnReadyQueue.Count; i++)
        {
            if (_turnReadyQueue[i].isConsecutivePriority)
            {
                consecutivePriorityController = _turnReadyQueue[i].controller;
                break;
            }
        }

        _timelinePredictor.Predict(playerTeam, enemyTeam, currentTurnController, results, in preview, consecutivePriorityController);
    }

    /// <summary>
    /// 전장의 아군 및 적군 컨트롤러 목록의 독립 스냅샷을 반환합니다.
    /// 순회 중 재진입 호출이나 사망/제거로 인한 컬렉션 변조를 방지합니다.
    /// </summary>
    public IReadOnlyList<ICharacterController> GetAllCombatants()
    {
        List<ICharacterController> snapshot = new List<ICharacterController>(playerTeam.Count + enemyTeam.Count);
        snapshot.AddRange(playerTeam);
        snapshot.AddRange(enemyTeam);
        return snapshot;
    }

    /// <summary>
    /// 전장의 아군 및 적군 컨트롤러 목록을 호출자 버퍼에 무할당으로 채웁니다.
    /// </summary>
    public void FillAllCombatantsNonAlloc(List<ICharacterController> results)
    {
        if (results == null) return;
        results.Clear();
        for (int i = 0; i < playerTeam.Count; i++)
        {
            results.Add(playerTeam[i]);
        }
        for (int i = 0; i < enemyTeam.Count; i++)
        {
            results.Add(enemyTeam[i]);
        }
    }

    #endregion

    #region Battle Lifecycle

    public void InitBattle(List<ICharacterController> players, List<ICharacterController> enemies)
    {
        // 이전 전투 잔여 데이터 강제 정리 (선행 호출된 playerBattleController.OnBattleStart()의 BattleDeck은 유지)
        ClearBattle(disposePlayerBattleDeck: false);
        _deathVfxPlayedInstanceIds.Clear();
        CombatVFXServiceLocator.ClearAllActive();
        if (Application.isPlaying && CombatVFXServiceLocator.Current == null)
        {
            _ = CombatVFXManager.Instance;
        }
        if (CombatVFXServiceLocator.Current is CombatVFXManager vfxManager)
        {
            vfxManager.PrewarmCorePresets();
        }
        else if (Application.isPlaying && CombatVFXManager.Instance != null)
        {
            CombatVFXManager.Instance.PrewarmCorePresets();
        }
        SubscribeGlobalVfxEvents();
        CombatResolutionBarrier.RegisterHost(this, FlushResolutionBarrier);
        GameMap.OnAnyTileTerrainChanged -= HandleMapTileTerrainChanged;
        GameMap.OnAnyTileTerrainChanged += HandleMapTileTerrainChanged;
        battleTimeScale = GlobalBattleSpeed;
        if (CameraController.instance != null)
        {
            CameraController.instance.SetTimeScale(battleTimeScale);
        }

        playerTeam = new List<ICharacterController>();
        if (players != null)
        {
            foreach (var combatant in players)
            {
                if (combatant == null || combatant.controlledCharacter == null)
                {
                    Debug.LogError("[BattleManager] InitBattle: playerTeam에 null 컨트롤러 또는 controlledCharacter가 null인 요소가 전달되었습니다.");
                    continue;
                }
                playerTeam.Add(combatant);
            }
        }

        enemyTeam = new List<ICharacterController>();
        if (enemies != null)
        {
            foreach (var combatant in enemies)
            {
                if (combatant == null || combatant.controlledCharacter == null)
                {
                    Debug.LogError("[BattleManager] InitBattle: enemyTeam에 null 컨트롤러 또는 controlledCharacter가 null인 요소가 전달되었습니다.");
                    continue;
                }
                enemyTeam.Add(combatant);
            }
        }

        if (playerTeam.Count == 0)
        {
            Debug.LogError("[BattleManager] InitBattle: 유효한 플레이어 전투원이 없어 전투 초기화를 중단합니다.");
            return;
        }

        // 플레이어 본체 컨트롤러 고정 (소환수 생존 여부와 무관하게 본체 사망 시 즉시 패배 판정)
        _primaryPlayerController = null;
        for (int i = 0; i < playerTeam.Count; i++)
        {
            if (playerTeam[i] != null && playerTeam[i].controlledCharacter != null &&
                playerTeam[i].controlledCharacter.faction == CharacterFaction.Player)
            {
                _primaryPlayerController = playerTeam[i];
                break;
            }
        }
        if (_primaryPlayerController == null)
        {
            _primaryPlayerController = playerTeam[0];
        }

        // 스태미나 초기화 + 사망 이벤트 구독 (플레이어 → 적 순서)
        foreach (var combatant in playerTeam)
            InitCombatant(combatant);
        foreach (var combatant in enemyTeam)
            InitCombatant(combatant);

        battleState = BattleState.Intro;
        ApplyCombatGridVisibility(true, immediate: false);

        // UI 계층이 구독 중이면 인트로 연출 위임, 구독자가 없으면 기존 UIManager 확인 또는 즉시 전투 개시
        if (OnBattleIntroRequested != null)
        {
            OnBattleIntroRequested.Invoke(StartCombat);
        }
        else if (UIManager.instance != null)
        {
            GameObject noticeUI = UIManager.instance.OpenUI(UIConstants.PANEL_BATTLE_NOTICE, UILayerType.Popup, true);
            if (noticeUI != null && noticeUI.TryGetComponent<UIBattleNotice>(out var battleNotice))
            {
                battleNotice.ShowNotice(BattleNoticeType.BattleStart, StartCombat);
            }
            else
            {
                StartCombat();
            }
        }
        else
        {
            StartCombat();
        }
    }

    public void StartCombat()
    {
        if (battleState != BattleState.Intro) return;

        battleState = BattleState.Combat;

        // BattleStart 이벤트 (플레이어 우선) - 배리어 + 스냅샷 순회로 Lua 콜백 중 조기 Dispose 및 컬렉션 변조 예외 차단
        CombatResolutionBarrier.BeginScope();
        try
        {
            List<ICharacterController> startOrder = new List<ICharacterController>(playerTeam.Count + enemyTeam.Count);
            startOrder.AddRange(playerTeam);
            startOrder.AddRange(enemyTeam);

            for (int i = 0; i < startOrder.Count; i++)
            {
                ICharacterController combatant = startOrder[i];
                if (combatant != null && combatant.controlledCharacter != null &&
                    !combatant.controlledCharacter.isDead &&
                    combatant.controlledCharacter.eventBus != null)
                {
                    CombatEventDispatcher.DispatchBattleStart(combatant.controlledCharacter.eventBus);
                }
            }
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        if (battleState == BattleState.BattleEnd || battleState == BattleState.None)
        {
            return;
        }

        RefreshAllEnemyIntents();
        OnTimelineDirty?.Invoke();
        OnBattlefieldStateChanged?.Invoke();
        Debug.Log("[BattleManager] Battle start intro finished. Combat began.");
    }

    /// <summary>
    /// 전투 중 아군/적군 추가 (소환, 증원 등)
    /// </summary>
    public void AddCombatant(ICharacterController controller, bool isPlayerTeam)
    {
        if (controller == null || controller.controlledCharacter == null)
        {
            Debug.LogError("[BattleManager] AddCombatant: null 컨트롤러 또는 controlledCharacter가 null인 전투원은 추가할 수 없습니다.");
            return;
        }

        if (isPlayerTeam)
            playerTeam.Add(controller);
        else
            enemyTeam.Add(controller);

        InitCombatant(controller);
        if (controller.controlledCharacter.eventBus != null)
        {
            CombatEventDispatcher.DispatchBattleStart(controller.controlledCharacter.eventBus);
        }
        RefreshAllEnemyIntents();
        OnTimelineDirty?.Invoke();
        OnBattlefieldStateChanged?.Invoke();
    }

    private void InitCombatant(ICharacterController combatant)
    {
        if (combatant == null || combatant.controlledCharacter == null)
        {
            Debug.LogError("[BattleManager] InitCombatant: combatant 또는 controlledCharacter가 null입니다.");
            return;
        }

        combatant.controlledCharacter.ResetCharacterForBattle();
        combatant.controlledCharacter.OnCharacterDied += OnCharacterDied;
        SubscribeCombatantIntentEvents(combatant.controlledCharacter);
        combatant.controlledCharacter.NotifyJoinedBattle();
    }

    public void Update(float dt)
    {
        if (battleState != BattleState.Combat) return;
        if (dt <= 0f || Time.timeScale <= 0f) return;

        float scaledDt = dt * battleTimeScale;
        if (scaledDt <= 0f) return;

        // 턴 대기 큐 선검사: 이미 임계에 도달한 대기 유닛이 있으면 추가 월드 틱 없이 비재귀 StartTurn 승계
        if (TryDequeueNextReadyCombatant(out ICharacterController queuedCombatant))
        {
            StartTurn(queuedCombatant);
            return;
        }

        // 모든 전투원에 대해 공정하게 스태미나 틱을 먼저 진행 (프레임 dt 누수 방지)
        // 1프레임 BattleTick 전체를 정산 배리어로 래핑하여 DoT 동시 사망 시 순회 왜곡·조기 Dispose를 차단한다.
        BeginResolutionScope();
        try
        {
            // 플레이어 팀 및 적 팀 틱 순차 진행 (단일 헬퍼 호출로 코드 중복 및 Fake Null 위험 제거)
            TickTeamCombatants(playerTeam, scaledDt);
            TickTeamCombatants(enemyTeam, scaledDt);
            if (GameMap.current != null)
            {
                GameMap.current.TickTimedZones(scaledDt);
            }
        }
        finally
        {
            EndResolutionScope();
        }

        if (battleState != BattleState.Combat) return;

        // 턴 획득 조건을 만족한 전투원 중 최대 초과자(동률 플레이어 우선)에게 턴 부여 (배리어 정산 후 생존/비기절 확인)
        if (TryDequeueNextReadyCombatant(out ICharacterController nextCombatant))
        {
            StartTurn(nextCombatant);
        }
    }

    private void TickTeamCombatants(List<ICharacterController> team, float scaledDt)
    {
        for (int i = 0; i < team.Count; i++)
        {
            var combatant = team[i];
            if (combatant == null || combatant.controlledCharacter == null || combatant.controlledCharacter.isDead) continue;

            combatant.controlledCharacter.BattleTick(scaledDt);
            if (combatant.controlledCharacter.isDead || combatant.controlledCharacter.curCharacterStat == null) continue;
            if (!combatant.controlledCharacter.hasATBTurn) continue;
            if (combatant.controlledCharacter.IsIncapacitated()) continue;

            if (combatant.controlledCharacter.curStamina >= combatant.controlledCharacter.curCharacterStat.maxStamina)
            {
                EnqueueTurnReady(combatant, isConsecutivePriority: false);
            }
        }
    }

    private void EnqueueTurnReady(ICharacterController controller, bool isConsecutivePriority)
    {
        if (controller == null || controller.controlledCharacter == null) return;
        Character c = controller.controlledCharacter;
        if (c.isDead || !c.hasATBTurn || c.IsIncapacitated()) return;

        for (int i = 0; i < _turnReadyQueue.Count; i++)
        {
            if (ReferenceEquals(_turnReadyQueue[i].controller, controller))
            {
                if (isConsecutivePriority)
                {
                    _turnReadyQueue.RemoveAt(i);
                    _turnReadyQueue.Insert(0, new TurnReadyEntry
                    {
                        controller = controller,
                        isConsecutivePriority = true,
                    });
                }
                return;
            }
        }

        var entry = new TurnReadyEntry
        {
            controller = controller,
            isConsecutivePriority = isConsecutivePriority,
        };

        if (isConsecutivePriority)
        {
            _turnReadyQueue.Insert(0, entry);
        }
        else
        {
            _turnReadyQueue.Add(entry);
        }
    }

    private void RemoveFromTurnReadyQueue(ICharacterController controller)
    {
        if (controller == null) return;
        for (int i = _turnReadyQueue.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_turnReadyQueue[i].controller, controller))
            {
                _turnReadyQueue.RemoveAt(i);
            }
        }
    }

    private void RemoveFromTurnReadyQueue(Character character)
    {
        if (character == null) return;
        for (int i = _turnReadyQueue.Count - 1; i >= 0; i--)
        {
            if (_turnReadyQueue[i].controller == null || _turnReadyQueue[i].controller.controlledCharacter == character)
            {
                _turnReadyQueue.RemoveAt(i);
            }
        }
    }

    private bool IsActiveCombatant(ICharacterController controller)
    {
        if (controller == null) return false;
        for (int i = 0; i < playerTeam.Count; i++)
        {
            if (ReferenceEquals(playerTeam[i], controller)) return true;
        }
        for (int i = 0; i < enemyTeam.Count; i++)
        {
            if (ReferenceEquals(enemyTeam[i], controller)) return true;
        }
        return false;
    }

    private bool TryDequeueNextReadyCombatant(out ICharacterController selected)
    {
        selected = null;

        // 무효화된 대기 항목(사망, 기절, 스태미나 삭감으로 임계 미달, 이탈) 선제 정리
        for (int i = _turnReadyQueue.Count - 1; i >= 0; i--)
        {
            ICharacterController ctrl = _turnReadyQueue[i].controller;
            Character c = ctrl != null ? ctrl.controlledCharacter : null;
            if (ctrl == null || c == null || c.isDead || !c.hasATBTurn || c.IsIncapacitated() ||
                c.curCharacterStat == null || c.curStamina < c.curCharacterStat.maxStamina ||
                !IsActiveCombatant(ctrl))
            {
                _turnReadyQueue.RemoveAt(i);
            }
        }

        if (_turnReadyQueue.Count == 0) return false;

        // 1순위: 이월 정산으로 연속 턴 우선권을 얻어 최상단에 삽입된 유닛 (무제한 우선권)
        for (int i = 0; i < _turnReadyQueue.Count; i++)
        {
            if (_turnReadyQueue[i].isConsecutivePriority)
            {
                selected = _turnReadyQueue[i].controller;
                _turnReadyQueue.RemoveAt(i);
                return true;
            }
        }

        // 2순위: 최대 overflowStamina, 동률 시 플레이어 팀 우선
        int bestIndex = -1;
        float maxOverflow = float.MinValue;
        bool bestIsPlayer = false;

        for (int i = 0; i < _turnReadyQueue.Count; i++)
        {
            ICharacterController candidate = _turnReadyQueue[i].controller;
            float overflow = candidate.controlledCharacter.overflowStamina;
            bool isPlayerTeam = IsPlayerTeamController(candidate);

            bool shouldReplace;
            if (bestIndex < 0)
            {
                shouldReplace = true;
            }
            else if (isPlayerTeam)
            {
                shouldReplace = (!bestIsPlayer && overflow >= maxOverflow - 0.0001f) ||
                                (bestIsPlayer && overflow > maxOverflow);
            }
            else
            {
                shouldReplace = (!bestIsPlayer && overflow > maxOverflow) ||
                                (bestIsPlayer && overflow > maxOverflow + 0.0001f);
            }

            if (shouldReplace)
            {
                bestIndex = i;
                maxOverflow = overflow;
                bestIsPlayer = isPlayerTeam;
            }
        }

        if (bestIndex >= 0)
        {
            selected = _turnReadyQueue[bestIndex].controller;
            _turnReadyQueue.RemoveAt(bestIndex);
            return true;
        }

        return false;
    }

    public void RequestTurnStart(Character character)
    {
        if (battleState != BattleState.Combat) return;
        if (character == null || !character.hasATBTurn) return;

        ICharacterController controller = FindController(character);

        if (controller != null)
            StartTurn(controller);
    }

    private void StartTurn(ICharacterController controller)
    {
        RemoveFromTurnReadyQueue(controller);
        battleState = BattleState.TurnInProgress;
        currentTurnController = controller;
        controller.controlledCharacter.currentTurn++;
        controller.controlledCharacter.ExpireTurnStartModifiers();

        // 턴 시작 시 자연 회복 등으로 maxStamina를 초과한 경우 maxStamina로 보정
        if (controller.controlledCharacter != null && controller.controlledCharacter.curCharacterStat != null)
        {
            if (controller.controlledCharacter.curStamina > controller.controlledCharacter.curCharacterStat.maxStamina)
            {
                controller.controlledCharacter.curStamina = controller.controlledCharacter.curCharacterStat.maxStamina;
            }
        }

        if (controller.controlledCharacter != null)
        {
            controller.controlledCharacter.UpdateShieldDuration(); // 턴 시작 시 실드 지속 시간 갱신 (만료 정산)
        }

        if (CameraController.instance != null)
        {
            CameraController.instance.SetTimeScale(battleTimeScale);
        }

        if (controller.controlledCharacter != null)
        {
            RequestBattleCameraFocus(ResolveTurnStartFocusPosition(controller));
        }

        OnTurnStarted?.Invoke(controller);
        CombatResolutionBarrier.BeginScope();
        try
        {
            controller.OnTurnStart();
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        if (battleState != BattleState.BattleEnd && battleState != BattleState.None)
        {
            OnTimelineDirty?.Invoke();
            OnBattlefieldStateChanged?.Invoke();
        }
    }

    /// <summary>
    /// 현재 턴을 종료한다. 플레이어가 턴 종료 버튼을 누르거나, AI가 행동을 마쳤을 때 호출.
    /// requester가 전달된 경우 현재 턴 소유자인지 검증하여 무효한 콜백의 턴 가로채기를 방어합니다.
    /// </summary>
    public void EndTurn(ICharacterController requester = null)
    {
        if (currentTurnController == null) return;

        // 호출자가 지정되어 있는데 현재 턴 소유자가 아니면 무시 (stale 콜백 또는 사망 유닛의 부정 턴 종료 방어)
        if (requester != null && requester != currentTurnController)
        {
            Debug.LogWarning($"[BattleManager] EndTurn ignored: Requester ({requester}) is not current turn controller ({currentTurnController})");
            return;
        }

        ICharacterController endingController = currentTurnController;
        Character endingCharacter = endingController.controlledCharacter;

        CombatResolutionBarrier.BeginScope();
        try
        {
            // 1. 턴 종료 스태미나 변동량 선계산 (OnTurnEnd에서 버프/유물이 제거·초기화되기 전에 실행)
            EventStructs.TurnEndStaminaInfo turnEndInfo = endingCharacter != null
                ? endingCharacter.CalculateTurnEndStamina()
                : default;

            // 2. 턴 종료 이벤트 실행 (버프 스택 감소/제거, 덱 버리기 등 — 배리어 내 실행으로 Lua 콜스택 조기 Dispose 차단)
            endingController.OnTurnEnd();

            if (battleState == BattleState.BattleEnd)
            {
                currentTurnController = null;
                OnTimelineDirty?.Invoke();
                OnBattlefieldStateChanged?.Invoke();
                return;
            }

            // 3. 선계산 결과 커밋 및 UntilTurnEnd 스탯 모디파이어 만료 처리
            if (endingCharacter != null)
            {
                endingCharacter.isFreeFrenzyThisTurn = false;
                endingCharacter.nextAttackFlatDamageBonusThisTurn = 0;
                endingCharacter.dashMoveStack = 0;
                endingCharacter.ResetShieldBlockedDamage();
                endingCharacter.CommitTurnEndStamina(in turnEndInfo);
            }
            // 실드 지속시간 차감은 다음 턴 시작(StartTurn) 시점으로 이관됨

            currentTurnController = null;
            battleState = BattleState.Combat;

            // 4. 이월 정산으로 즉시 curStamina >= maxStamina 달성 시 동기 재귀 호출 없이 대기 큐 최상단 삽입 (연속 턴 우선권 무제한)
            if (endingCharacter != null &&
                !endingCharacter.isDead &&
                !endingCharacter.IsIncapacitated() &&
                endingCharacter.curCharacterStat != null &&
                endingCharacter.curStamina >= endingCharacter.curCharacterStat.maxStamina)
            {
                EnqueueTurnReady(endingController, isConsecutivePriority: true);
            }
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        if (battleState != BattleState.BattleEnd && battleState != BattleState.None)
        {
            RefreshAllEnemyIntents();
            OnTimelineDirty?.Invoke();
            OnBattlefieldStateChanged?.Invoke();
        }
    }

    #region Enemy Intent Synchronization

    private readonly List<Character> _dyingVisualCharacters = new List<Character>(8);
    private readonly HashSet<int> _deathVfxPlayedInstanceIds = new HashSet<int>(8);
    private bool _isGlobalVfxEventsSubscribed;
    private const float AutoEventVfxDuplicateWindow = 0.08f;

    private static readonly Color BackstabSparkColor = new Color(1.00f, 0.82f, 0.30f, 1f);
    private static readonly Color CollisionRingColor = new Color(1.00f, 0.72f, 0.24f, 1f);

    private void SubscribeGlobalVfxEvents()
    {
        if (_isGlobalVfxEventsSubscribed) return;
        _isGlobalVfxEventsSubscribed = true;
        Character.OnCharacterShieldGained += HandleGlobalShieldGainedVfx;
        Character.OnCharacterHealedIndicator += HandleGlobalHealedVfx;
        DestructibleObject.OnAnyHit += HandleDestructibleHitJuice;
        DestructibleObject.OnAnyDestroyed += HandleDestructibleDestroyedJuice;
    }

    private void UnsubscribeGlobalVfxEvents()
    {
        if (!_isGlobalVfxEventsSubscribed) return;
        _isGlobalVfxEventsSubscribed = false;
        Character.OnCharacterShieldGained -= HandleGlobalShieldGainedVfx;
        Character.OnCharacterHealedIndicator -= HandleGlobalHealedVfx;
        DestructibleObject.OnAnyHit -= HandleDestructibleHitJuice;
        DestructibleObject.OnAnyDestroyed -= HandleDestructibleDestroyedJuice;
    }

    private void HandleDestructibleHitJuice(DestructibleObject destructible, DamageInfo info)
    {
        if (destructible == null || destructible.isDead || (info.damageFlags & DamageFlag.Preview) != 0)
        {
            return;
        }

        if (CameraController.instance != null)
        {
            CameraController.instance.AddShake(0.12f, 0.12f);
        }
    }

    private void HandleDestructibleDestroyedJuice(DestructibleObject destructible)
    {
        if (destructible == null)
        {
            return;
        }

        if (CameraController.instance != null)
        {
            CameraController.instance.AddShake(0.24f, 0.20f);
            CameraController.instance.TriggerHitStop(0.04f, -1f, tier: 2);
        }
    }

    private void SubscribeCombatantIntentEvents(Character character)
    {
        if (character == null) return;

        character.OnCharacterHitVisual -= HandleCombatantHitVisual;
        character.OnCharacterHitVisual += HandleCombatantHitVisual;

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= HandleCombatantEffectAddedVfx;
            character.effectManager.OnEffectAdded += HandleCombatantEffectAddedVfx;
        }

        if (character.characterMove != null)
        {
            character.characterMove.OnTileChanged -= HandleCombatantTileChanged;
            character.characterMove.OnTileChanged += HandleCombatantTileChanged;
            character.characterMove.OnFacingDirectionChanged -= HandleCombatantFacingChanged;
            character.characterMove.OnFacingDirectionChanged += HandleCombatantFacingChanged;
        }

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= HandleCombatantEffectChanged;
            character.effectManager.OnEffectAdded += HandleCombatantEffectChanged;

            character.effectManager.OnEffectStacked -= HandleCombatantEffectChanged;
            character.effectManager.OnEffectStacked += HandleCombatantEffectChanged;

            character.effectManager.OnEffectRemoved -= HandleCombatantEffectChanged;
            character.effectManager.OnEffectRemoved += HandleCombatantEffectChanged;
        }
    }

    private void UnsubscribeCombatantIntentEvents(Character character)
    {
        if (character == null) return;

        character.OnCharacterHitVisual -= HandleCombatantHitVisual;

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= HandleCombatantEffectAddedVfx;
        }

        if (character.characterMove != null)
        {
            character.characterMove.OnTileChanged -= HandleCombatantTileChanged;
            character.characterMove.OnFacingDirectionChanged -= HandleCombatantFacingChanged;
        }

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= HandleCombatantEffectChanged;
            character.effectManager.OnEffectStacked -= HandleCombatantEffectChanged;
            character.effectManager.OnEffectRemoved -= HandleCombatantEffectChanged;
        }
    }

    private static readonly Color TileFlashHealthColor = new Color(1.00f, 0.58f, 0.36f, 1f);
    private static readonly Color TileFlashShieldColor = new Color(0.58f, 0.88f, 1.00f, 1f);
    private static readonly Color TileFlashBackstabColor = new Color(1.00f, 0.80f, 0.25f, 1f);
    private static readonly Color TileFlashFatalColor = new Color(1.00f, 0.28f, 0.24f, 1f);

    /// <summary>
    /// 피격 정보(DamageInfo)에 따라 카메라 셰이크·히트스톱·타일 임팩트 강도를 결정론적으로 산출합니다.
    /// 일반 피격은 마이크로 셰이크(히트스톱 없음), 강타·배후(1.5x)·충돌·처치 시 차등 강화합니다.
    /// </summary>
    public static void EvaluateHitJuice(
        Character target,
        in DamageInfo info,
        out float shakeIntensity,
        out float shakeDuration,
        out float hitStopDuration,
        out float tileIntensity,
        out Color tileFlashColor)
    {
        shakeIntensity = 0f;
        shakeDuration = 0f;
        hitStopDuration = 0f;
        tileIntensity = 0f;
        tileFlashColor = TileFlashHealthColor;

        if ((info.damageFlags & DamageFlag.Preview) != 0)
        {
            return;
        }

        bool hasHpDamage = info.hpDamageAmount > 0f;
        bool hasShieldDamage = info.shieldDamageAmount > 0f;
        if (!hasHpDamage && !hasShieldDamage)
        {
            return;
        }

        if (info.isFatal)
        {
            shakeIntensity = 0.34f;
            shakeDuration = 0.25f;
            hitStopDuration = 0.07f;
            tileIntensity = 1.45f;
            tileFlashColor = TileFlashFatalColor;
            return;
        }

        // 무효화·실드 완전 흡수 분기를 배후(1.5x)/충돌/강타 분기보다 최우선 평가 (unity-architecture-rule §2.5)
        bool isFullShieldAbsorb = !info.isShieldBroken && (info.isBlocked || (hasShieldDamage && !hasHpDamage));
        if (isFullShieldAbsorb)
        {
            shakeIntensity = 0.06f;
            shakeDuration = 0.09f;
            hitStopDuration = 0f;
            tileIntensity = 0.60f;
            tileFlashColor = TileFlashShieldColor;
            return;
        }

        if (info.isBackstab && info.isShieldBroken)
        {
            shakeIntensity = 0.30f;
            shakeDuration = 0.24f;
            hitStopDuration = 0.058f;
            tileIntensity = 1.35f;
            tileFlashColor = TileFlashBackstabColor;
            return;
        }

        if (info.isBackstab)
        {
            shakeIntensity = 0.28f;
            shakeDuration = 0.22f;
            hitStopDuration = 0.055f;
            tileIntensity = 1.30f;
            tileFlashColor = TileFlashBackstabColor;
            return;
        }

        if (info.isShieldBroken)
        {
            shakeIntensity = 0.24f;
            shakeDuration = 0.20f;
            hitStopDuration = 0.048f;
            tileIntensity = 1.25f;
            tileFlashColor = TileFlashShieldColor;
            return;
        }

        if ((info.damageFlags & DamageFlag.Collision) != 0)
        {
            shakeIntensity = 0.22f;
            shakeDuration = 0.18f;
            hitStopDuration = 0.045f;
            tileIntensity = 1.20f;
            tileFlashColor = TileFlashHealthColor;
            return;
        }

        bool isHeavyHit = hasHpDamage &&
                          (info.finalDamageAmount >= 15 ||
                           (target != null && target.maxHealth > 0f && info.hpDamageAmount >= target.maxHealth * 0.25f));
        if (isHeavyHit)
        {
            shakeIntensity = 0.20f;
            shakeDuration = 0.18f;
            hitStopDuration = 0.04f;
            tileIntensity = 1.15f;
            tileFlashColor = TileFlashHealthColor;
            return;
        }

        shakeIntensity = 0.10f;
        shakeDuration = 0.12f;
        hitStopDuration = 0f;
        tileIntensity = 0.85f;
        tileFlashColor = TileFlashHealthColor;
    }

    private void HandleCombatantHitVisual(Character target, DamageInfo info)
    {
        EvaluateHitJuice(
            target,
            in info,
            out float shakeIntensity,
            out float shakeDuration,
            out float hitStopDuration,
            out float tileIntensity,
            out Color tileFlashColor);

        if (CameraController.instance != null)
        {
            if (shakeIntensity > 0f && shakeDuration > 0f)
            {
                CameraController.instance.AddShake(shakeIntensity, shakeDuration);
            }

            if (hitStopDuration > 0f)
            {
                int hitStopTier = info.isFatal ? 4
                    : (info.isBackstab || info.isShieldBroken) ? 3
                    : ((info.damageFlags & DamageFlag.Collision) != 0) ? 2
                    : 1;
                CameraController.instance.TriggerHitStop(hitStopDuration, -1f, hitStopTier);
            }
        }

        if (tileIntensity > 0f && target != null && target.characterMove != null)
        {
            Tile tile = target.characterMove.GetCurrentTile();
            if (tile != null)
            {
                tile.PlayImpactFeedback(tileIntensity, tileFlashColor);
            }
        }

        if (target != null && CombatVFXServiceLocator.Current != null)
        {
            EvaluateHitVfx(
                in info,
                out int primaryPresetId,
                out int secondaryPresetId,
                out bool triggerBackstabSpark,
                out bool triggerCollisionRing);

            float battleSpeed = Mathf.Max(0.1f, GlobalBattleSpeed);
            Vector3 hitPos = target.transform.position + Vector3.up * 0.85f;
            Vector3 groundPos = target.transform.position + Vector3.up * 0.10f;

            if (primaryPresetId != CombatVFXPresetRegistry.NoneId)
            {
                CombatVFXRequest primaryReq = CombatVFXRequest.Create(primaryPresetId, hitPos, Quaternion.identity, speedScale: battleSpeed);
                CombatVFXServiceLocator.Play(in primaryReq);
            }

            if (secondaryPresetId != CombatVFXPresetRegistry.NoneId)
            {
                CombatVFXRequest secondaryReq = CombatVFXRequest.Create(secondaryPresetId, hitPos, Quaternion.identity, speedScale: battleSpeed);
                CombatVFXServiceLocator.Play(in secondaryReq);
            }

            if (triggerBackstabSpark)
            {
                CombatVFXRequest backstabReq = CombatVFXRequest.Create(
                    CombatVFXPresetRegistry.HitImpactId,
                    hitPos + Vector3.up * 0.12f,
                    Quaternion.identity,
                    BackstabSparkColor,
                    scale: 1.45f,
                    speedScale: battleSpeed);
                CombatVFXServiceLocator.Play(in backstabReq);
            }

            if (triggerCollisionRing)
            {
                CombatVFXRequest collisionReq = CombatVFXRequest.Create(
                    CombatVFXPresetRegistry.AoEWaveId,
                    groundPos,
                    Quaternion.identity,
                    CollisionRingColor,
                    scale: 1.15f,
                    speedScale: battleSpeed);
                CombatVFXServiceLocator.Play(in collisionReq);
            }
        }
    }

    /// <summary>
    /// 피격 정보(DamageInfo)에 따라 실드 방어/파괴/일반 피격 VFX 및 배후·충돌 특수 임팩트 조합을 결정론적으로 산출합니다.
    /// </summary>
    public static void EvaluateHitVfx(
        in DamageInfo info,
        out int primaryPresetId,
        out int secondaryPresetId,
        out bool triggerBackstabSpark,
        out bool triggerCollisionRing)
    {
        primaryPresetId = CombatVFXPresetRegistry.NoneId;
        secondaryPresetId = CombatVFXPresetRegistry.NoneId;
        triggerBackstabSpark = false;
        triggerCollisionRing = false;

        if ((info.damageFlags & DamageFlag.Preview) != 0)
        {
            return;
        }

        bool hasHpDamage = info.hpDamageAmount > 0f;
        bool hasShieldDamage = info.shieldDamageAmount > 0f;
        if (!hasHpDamage && !hasShieldDamage)
        {
            return;
        }

        // 실드 완전 흡수 시 배후 스파크·충돌 링 등 과장된 강조 VFX를 선행 차단합니다.
        bool isFullShieldAbsorb = !info.isShieldBroken && (info.isBlocked || (hasShieldDamage && !hasHpDamage));
        if (isFullShieldAbsorb)
        {
            primaryPresetId = CombatVFXPresetRegistry.ShieldBlockId;
            return;
        }

        if (info.isShieldBroken)
        {
            primaryPresetId = CombatVFXPresetRegistry.ShieldBreakId;
            if (hasHpDamage)
            {
                secondaryPresetId = CombatVFXPresetRegistry.HitImpactId;
            }
        }
        else
        {
            primaryPresetId = CombatVFXPresetRegistry.HitImpactId;
            if (hasShieldDamage)
            {
                secondaryPresetId = CombatVFXPresetRegistry.ShieldBlockId;
            }
        }

        triggerBackstabSpark = info.isBackstab;
        triggerCollisionRing = (info.damageFlags & DamageFlag.Collision) != 0;
    }

    private void HandleGlobalShieldGainedVfx(Character target, float amount)
    {
        if (amount <= 0f || target == null || CombatVFXServiceLocator.Current == null || !IsRegisteredCombatant(target))
        {
            return;
        }

        CombatVFXRequest req = CombatVFXRequest.Create(
            CombatVFXPresetRegistry.ShieldGainId,
            target.transform.position + Vector3.up * 0.10f,
            Quaternion.identity,
            speedScale: Mathf.Max(0.1f, GlobalBattleSpeed),
            suppressDuplicateWindow: AutoEventVfxDuplicateWindow);
        CombatVFXServiceLocator.Play(in req);
    }

    private void HandleGlobalHealedVfx(Character target, float amount)
    {
        if (amount <= 0f || target == null || CombatVFXServiceLocator.Current == null || !IsRegisteredCombatant(target))
        {
            return;
        }

        CombatVFXRequest req = CombatVFXRequest.Create(
            CombatVFXPresetRegistry.HealId,
            target.transform.position + Vector3.up * 0.10f,
            Quaternion.identity,
            speedScale: Mathf.Max(0.1f, GlobalBattleSpeed),
            suppressDuplicateWindow: AutoEventVfxDuplicateWindow);
        CombatVFXServiceLocator.Play(in req);
    }

    private void HandleCombatantEffectAddedVfx(Effect effect)
    {
        if (effect == null || effect.Data == null || effect.target == null)
        {
            return;
        }

        bool isDebuff = effect.Data.effectType == EffectType.Debuff;
        AudioServiceLocator.PlaySFX(
            isDebuff ? AudioCueKeys.SFX_COMBAT_DEBUFF : AudioCueKeys.SFX_COMBAT_BUFF,
            AudioServiceLocator.DefaultSfxPitchVariance);

        if (CombatVFXServiceLocator.Current == null)
        {
            return;
        }

        int presetId = isDebuff
            ? CombatVFXPresetRegistry.DebuffMarkId
            : CombatVFXPresetRegistry.BuffAuraId;

        CombatVFXRequest req = CombatVFXRequest.Create(
            presetId,
            effect.target.transform.position + Vector3.up * 0.10f,
            Quaternion.identity,
            speedScale: Mathf.Max(0.1f, GlobalBattleSpeed),
            suppressDuplicateWindow: AutoEventVfxDuplicateWindow);
        CombatVFXServiceLocator.Play(in req);
    }

    private bool IsRegisteredCombatant(Character target)
    {
        if (target == null) return false;
        if (FindControllerInList(playerTeam, target) != null) return true;
        return FindControllerInList(enemyTeam, target) != null;
    }

    private bool IsPrimaryPlayerCharacter(Character target)
    {
        if (target == null) return false;
        if (_primaryPlayerController != null && _primaryPlayerController.controlledCharacter == target)
        {
            return true;
        }
        return GameSceneManager.instance != null &&
               GameSceneManager.instance.player != null &&
               GameSceneManager.instance.player.character == target;
    }

    private void TriggerDeathVfxIfNeeded(Character deadCharacter)
    {
        if (deadCharacter == null || !_deathVfxPlayedInstanceIds.Add(deadCharacter.GetInstanceID()))
        {
            return;
        }

        Vector3 deathPos = deadCharacter.transform.position + Vector3.up * 0.25f;
        bool isPlayer = IsPrimaryPlayerCharacter(deadCharacter);

        if (isPlayer)
        {
            if (CombatVFXServiceLocator.Current != null)
            {
                CombatVFXRequest playerDeathReq = CombatVFXRequest.Create(
                    CombatVFXPresetRegistry.PlayerDeathId,
                    deathPos,
                    Quaternion.identity,
                    scale: 1.55f,
                    useUnscaledTime: true,
                    speedScale: 1f);
                CombatVFXServiceLocator.Play(in playerDeathReq);
            }

            if (CameraController.instance != null)
            {
                CameraController.instance.AddShake(0.48f, 0.40f);
                CameraController.instance.TriggerSlowMotion(0.30f, 0.18f);
            }
        }
        else if (CombatVFXServiceLocator.Current != null)
        {
            CombatVFXRequest enemyDeathReq = CombatVFXRequest.Create(
                CombatVFXPresetRegistry.DeathBurstId,
                deathPos,
                Quaternion.identity,
                scale: 1.15f,
                speedScale: Mathf.Max(0.1f, GlobalBattleSpeed));
            CombatVFXServiceLocator.Play(in enemyDeathReq);
        }
    }

    private void FlushDyingVisualCharactersImmediate()
    {
        for (int i = 0; i < _dyingVisualCharacters.Count; i++)
        {
            Character c = _dyingVisualCharacters[i];
            if (c == null) continue;

            CharacterActionMotion actionMotion = c.GetComponent<CharacterActionMotion>();
            if (actionMotion != null)
            {
                actionMotion.CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);
            }

            if (c.gameObject.activeSelf)
            {
                c.gameObject.SetActive(false);
            }
        }

        _dyingVisualCharacters.Clear();
    }

    private void HandleCombatantTileChanged(Character character, Tile previousTile, Tile newTile)
    {
        RefreshAllEnemyIntents();
        OnBattlefieldStateChanged?.Invoke();
    }

    private void HandleCombatantFacingChanged(Character character, LookDirection previousDirection, LookDirection newDirection)
    {
        if (character == null || character.faction != CharacterFaction.Player)
        {
            return;
        }

        RefreshAllEnemyIntents();
        OnBattlefieldStateChanged?.Invoke();
    }

    private void HandleCombatantEffectChanged(Effect effect)
    {
        bool isActiveTurnStunned =
            battleState == BattleState.TurnInProgress &&
            currentTurnController != null &&
            currentTurnController.controlledCharacter != null &&
            !currentTurnController.controlledCharacter.isDead &&
            effect != null &&
            effect.Data != null &&
            effect.Data.effectName == "Stun" &&
            ReferenceEquals(effect.target, currentTurnController.controlledCharacter) &&
            currentTurnController.controlledCharacter.IsIncapacitated();

        if (isActiveTurnStunned)
        {
            if (CombatResolutionBarrier.IsInScope)
            {
                _pendingStunTurnInterruption = currentTurnController;
            }
            else
            {
                InterruptCurrentTurnByStun(currentTurnController);
                return;
            }
        }

        RefreshAllEnemyIntents();
        OnTimelineDirty?.Invoke();
        OnBattlefieldStateChanged?.Invoke();
    }

    private void InterruptCurrentTurnByStun(ICharacterController stunnedController)
    {
        if (battleState != BattleState.TurnInProgress ||
            stunnedController == null ||
            !ReferenceEquals(currentTurnController, stunnedController))
        {
            return;
        }

        Character stunnedChar = stunnedController.controlledCharacter;
        if (stunnedChar != null && stunnedChar.characterMove != null)
        {
            stunnedChar.characterMove.StopMoving();
        }

        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: true);
        }

        EndTurn(stunnedController);
    }

    private void HandleMapTileTerrainChanged(GameMap map, Tile tile, TerrainType previousTerrain, TerrainType newTerrain)
    {
        if (map == null || map != GameMap.current) return;
        if (previousTerrain == newTerrain) return;

        // 파괴 오브젝트/벽 제거 등으로 지형이 개방되거나 변경되면 즉시 적 Intent를 재계산합니다.
        RefreshAllEnemyIntents();
        OnBattlefieldStateChanged?.Invoke();
    }

    /// <summary>
    /// 전투 중 살아있는 적 NPC들의 행동 예고 상태를 현재 타일 위치 및 버프/디버프에 맞춰 즉시 재계산합니다.
    /// (현재 턴 실행 중인 적 자신은 이동-공격 액션 큐 교란 방지를 위해 제외합니다.)
    /// </summary>
    public void RefreshAllEnemyIntents()
    {
        if (battleState != BattleState.Combat && battleState != BattleState.TurnInProgress)
        {
            return;
        }

        for (int i = 0; i < enemyTeam.Count; i++)
        {
            ICharacterController controller = enemyTeam[i];
            if (controller == null || controller.controlledCharacter == null || controller.controlledCharacter.isDead)
            {
                continue;
            }

            if (battleState == BattleState.TurnInProgress && ReferenceEquals(controller, currentTurnController))
            {
                continue;
            }

            if (controller is NPCUnitController npcController)
            {
                npcController.RefreshIntentState(isTurnStart: false);
            }
        }
    }

    #endregion

    #region Helper Methods (Zero-Alloc)

    /// <summary>
    /// 캐릭터에 대응하는 ICharacterController를 무할당(Zero-Alloc)으로 검색합니다.
    /// </summary>
    public ICharacterController FindController(Character character)
    {
        if (character == null) return null;

        ICharacterController controller = FindControllerInList(playerTeam, character);
        if (controller != null) return controller;

        return FindControllerInList(enemyTeam, character);
    }

    private ICharacterController FindControllerInList(List<ICharacterController> list, Character character)
    {
        if (character == null || list == null) return null;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].controlledCharacter == character)
                return list[i];
        }
        return null;
    }

    private bool RemoveCombatantByCharacter(List<ICharacterController> list, Character character)
    {
        if (character == null || list == null) return false;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].controlledCharacter == character)
            {
                list.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    #endregion

    #endregion

    #region Battle End

    private void OnCharacterDied(Character deadCharacter)
    {
        if (battleState == BattleState.BattleEnd || deadCharacter == null) return;

        TriggerDeathVfxIfNeeded(deadCharacter);

        // 배리어 활성 중에는 즉시 승패 확정·EndTurn·적 비활성화·Lua Dispose를 수행하지 않고 지연 대기열에만 적재한다.
        if (!_pendingDeadCharacters.Contains(deadCharacter))
        {
            _pendingDeadCharacters.Add(deadCharacter);
        }

        if (CombatResolutionBarrier.IsInScope)
        {
            return;
        }

        // 배리어 밖에서 단독 사망이 발생한 경우에도 동일한 정산 파이프라인으로 즉시 확정한다.
        FlushResolutionBarrier();
    }

    /// <summary>
    /// 정산 배리어 종료 시점의 단일 확정 파이프라인:
    /// ① FIFO 반응 큐 정산 (상한 64회)
    /// ② 승패 판정 (플레이어 본체 사망 = 패배 최우선 > 적 전멸 = 승리; 종료 시 피격 회전·페이즈 전환 생략 후 일괄 Dispose)
    /// ③ 전투 속행 시 지연 사망 적 정리/Dispose → 사망 턴 소유자 강제 종료 → 후속 훅(보스 페이즈 전환 등) → Intent/타임라인 갱신
    /// </summary>
    private void FlushResolutionBarrier()
    {
        const int maxFlushPasses = 16;
        bool stateMutated = false;

        for (int pass = 0; pass < maxFlushPasses; pass++)
        {
            // ① 배리어 내 잔여 FIFO 연쇄 반응 큐 순차 정산 (상한 64회)
            CombatResolutionBarrier.DrainReactions();

            if (battleState == BattleState.BattleEnd || battleState == BattleState.None)
            {
                _pendingDeadCharacters.Clear();
                _postResolutionHooks.Clear();
                _pendingStunTurnInterruption = null;
                return;
            }

            if (_pendingDeadCharacters.Count == 0 && _postResolutionHooks.Count == 0 && _pendingStunTurnInterruption == null)
            {
                break;
            }

            stateMutated = true;

            // 승리 시에도 마지막 적의 전리품 골드가 누락되지 않도록 지연 사망 적의 골드를 선집계한다.
            for (int i = 0; i < _pendingDeadCharacters.Count; i++)
            {
                Character deadChar = _pendingDeadCharacters[i];
                if (deadChar != null && deadChar.faction == CharacterFaction.Enemy)
                {
                    AccumulateEnemyDeathGold(deadChar);
                }
            }

            // ② 승패 판정 — 플레이어 본체 사망 = 패배 최우선 > 적 전멸 = 승리
            bool isDefeat = EvaluateDefeatCondition();
            bool isVictory = !isDefeat && EvaluateVictoryCondition();

            if (isDefeat)
            {
                _pendingDeadCharacters.Clear();
                _postResolutionHooks.Clear();
                _pendingStunTurnInterruption = null;
                CombatFacing.ClearActiveCastSession();
                LoseBattle();
                return;
            }

            if (isVictory)
            {
                _pendingDeadCharacters.Clear();
                _postResolutionHooks.Clear();
                _pendingStunTurnInterruption = null;
                CombatFacing.ClearActiveCastSession();
                WinBattle();
                return;
            }

            // ③ 전투 속행 시: 지연 사망자 정리(비활성화 및 _cardPool/EffectManager Lua Dispose)
            bool hadDeadCharacters = _pendingDeadCharacters.Count > 0;
            if (hadDeadCharacters)
            {
                _flushDeadCharactersBuffer.Clear();
                _flushDeadCharactersBuffer.AddRange(_pendingDeadCharacters);
                _pendingDeadCharacters.Clear();

                for (int i = 0; i < _flushDeadCharactersBuffer.Count; i++)
                {
                    FinalizeDeadCombatant(_flushDeadCharactersBuffer[i]);
                }
                _flushDeadCharactersBuffer.Clear();
            }

            // 사망 또는 턴 도중 기절한 캐릭터가 현재 턴 소유자일 경우 진행 중 액션 중단 후 턴 강제 종료
            ICharacterController pendingStunController = _pendingStunTurnInterruption;
            _pendingStunTurnInterruption = null;

            if (currentTurnController != null &&
                (currentTurnController.controlledCharacter == null || currentTurnController.controlledCharacter.isDead))
            {
                EndTurn();
            }
            else if (pendingStunController != null && ReferenceEquals(currentTurnController, pendingStunController))
            {
                InterruptCurrentTurnByStun(pendingStunController);
            }

            // 보스 페이즈 전환 등 전투 속행 시점 후속 훅 삽입 실행
            while (_postResolutionHooks.Count > 0 && battleState != BattleState.BattleEnd && battleState != BattleState.None)
            {
                Action hook = _postResolutionHooks.Dequeue();
                try
                {
                    hook?.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[BattleManager] 배리어 후속 훅 실행 중 예외 발생:\n{ex}");
                }
            }

            // EndTurn / 기절 턴 중단 / 보스 페이즈 훅 실행 중 추가 사망·연쇄 반응이 적재되지 않았다면 정산 완료
            if (!CombatResolutionBarrier.HasPendingReactions &&
                _pendingDeadCharacters.Count == 0 &&
                _postResolutionHooks.Count == 0 &&
                _pendingStunTurnInterruption == null)
            {
                break;
            }
        }

        if (stateMutated && battleState != BattleState.BattleEnd && battleState != BattleState.None)
        {
            RefreshAllEnemyIntents();
            OnTimelineDirty?.Invoke();
            OnBattlefieldStateChanged?.Invoke();
        }
    }

    private void AccumulateEnemyDeathGold(Character deadCharacter)
    {
        ICharacterController controller = FindControllerInList(enemyTeam, deadCharacter);
        if (controller is NPCUnitController npcController && npcController.unitData != null)
        {
            int goldDrop = UnityEngine.Random.Range(npcController.unitData.minDropGoldAmount, npcController.unitData.maxDropGoldAmount + 1);
            accumulativeGoldReward += goldDrop;
            Debug.Log($"[BattleManager] 적 '{deadCharacter.name}' 처치 전리품 골드 {goldDrop} 누적 (현재 총 누적: {accumulativeGoldReward})");
        }
    }

    private bool EvaluateDefeatCondition()
    {
        // 전투 패배 조건 고정: 아군 소환수 생존 여부와 무관하게 플레이어 본체 사망 시 즉시 패배
        if (_primaryPlayerController != null)
        {
            Character primaryChar = _primaryPlayerController.controlledCharacter;
            if (primaryChar == null || primaryChar.isDead)
            {
                return true;
            }
        }

        for (int i = 0; i < _pendingDeadCharacters.Count; i++)
        {
            Character deadChar = _pendingDeadCharacters[i];
            if (deadChar != null &&
                (deadChar.faction == CharacterFaction.Player ||
                 (_primaryPlayerController != null && ReferenceEquals(deadChar, _primaryPlayerController.controlledCharacter))))
            {
                return true;
            }
        }

        int livingPlayerTeamCount = 0;
        for (int i = 0; i < playerTeam.Count; i++)
        {
            ICharacterController combatant = playerTeam[i];
            if (combatant == null || combatant.controlledCharacter == null) continue;

            Character c = combatant.controlledCharacter;
            if (c.faction == CharacterFaction.Player && c.isDead)
            {
                return true;
            }

            if (!c.isDead)
            {
                livingPlayerTeamCount++;
            }
        }

        return livingPlayerTeamCount == 0;
    }

    private bool EvaluateVictoryCondition()
    {
        for (int i = 0; i < enemyTeam.Count; i++)
        {
            ICharacterController combatant = enemyTeam[i];
            if (combatant != null && combatant.controlledCharacter != null && !combatant.controlledCharacter.isDead)
            {
                return false;
            }
        }

        return true;
    }

    private void FinalizeDeadCombatant(Character deadCharacter)
    {
        if (deadCharacter == null) return;

        ICharacterController enemyController = FindControllerInList(enemyTeam, deadCharacter);
        RemoveFromTurnReadyQueue(deadCharacter);
        RemoveCombatantByCharacter(playerTeam, deadCharacter);
        RemoveCombatantByCharacter(enemyTeam, deadCharacter);

        deadCharacter.OnCharacterDied -= OnCharacterDied;
        UnsubscribeCombatantIntentEvents(deadCharacter);

        if (deadCharacter.faction == CharacterFaction.Enemy)
        {
            if (deadCharacter.characterMove != null)
            {
                deadCharacter.characterMove.StopMoving();
            }
            if (deadCharacter.effectManager != null)
            {
                deadCharacter.effectManager.ClearAllEffects(true);
            }
            deadCharacter.NotifyLeftBattle();

            CharacterActionMotion actionMotion = Application.isPlaying ? deadCharacter.GetComponent<CharacterActionMotion>() : null;
            if (actionMotion != null && deadCharacter.gameObject.activeInHierarchy)
            {
                if (!_dyingVisualCharacters.Contains(deadCharacter))
                {
                    _dyingVisualCharacters.Add(deadCharacter);
                }

                Character capturedDead = deadCharacter;
                actionMotion.PlayDeathMotion(() =>
                {
                    _dyingVisualCharacters.Remove(capturedDead);
                    if (capturedDead != null)
                    {
                        capturedDead.gameObject.SetActive(false);
                    }
                });
            }
            else
            {
                deadCharacter.gameObject.SetActive(false);
            }

            if (enemyController is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        else
        {
            deadCharacter.NotifyLeftBattle();
        }
    }

    public void WinBattle()
    {
        if (battleState == BattleState.BattleEnd) return;
        battleState = BattleState.BattleEnd;

        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance != null)
        {
            ActionQueueManager.Instance.ClearQueue();
        }

        CleanupCombatants(preserveDyingEnemyVisuals: true);
        ResetBattleCameraState(preserveDeathFeedback: true);
        ApplyCombatGridVisibility(false, immediate: false);

        // 상위 시스템에 전투 승리 알림 (RunManager가 맵 상태 복귀 및 보상 상자 스폰 처리)
        OnBattleWon?.Invoke();
        OnBattleEnded?.Invoke(BattleResultType.Victory);
    }

    public void LoseBattle()
    {
        if (battleState == BattleState.BattleEnd) return;
        battleState = BattleState.BattleEnd;

        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance != null)
        {
            ActionQueueManager.Instance.ClearQueue();
        }

        CleanupCombatants();
        ResetBattleCameraState(preserveDeathFeedback: true);
        ApplyCombatGridVisibility(false, immediate: false);

        // 상위 시스템에 전투 패배 알림
        OnBattleLost?.Invoke();
        OnBattleEnded?.Invoke(BattleResultType.Defeat);
    }

    private void CleanupCombatants(bool preserveDyingEnemyVisuals = false)
    {
        if (currentTurnController != null)
        {
            currentTurnController.OnTurnEnd();
            currentTurnController = null;
        }

        foreach (var combatant in playerTeam)
        {
            if (combatant == null || combatant.controlledCharacter == null) continue;

            combatant.controlledCharacter.OnCharacterDied -= OnCharacterDied;
            UnsubscribeCombatantIntentEvents(combatant.controlledCharacter);

            if (combatant.controlledCharacter.eventBus != null)
            {
                CombatEventDispatcher.DispatchBattleEnd(combatant.controlledCharacter.eventBus);
            }
            if (combatant.controlledCharacter.isDead)
            {
                if (combatant.controlledCharacter.characterMove != null)
                {
                    combatant.controlledCharacter.characterMove.StopMoving();
                }
                if (combatant.controlledCharacter.effectManager != null)
                {
                    combatant.controlledCharacter.effectManager.ClearAllEffects(true);
                }
                combatant.controlledCharacter.NotifyLeftBattle();
            }
            else
            {
                combatant.controlledCharacter.ResetCharacterForBattle();
                combatant.controlledCharacter.NotifyLeftBattle();
            }
        }
        foreach (var combatant in enemyTeam)
        {
            if (combatant == null || combatant.controlledCharacter == null) continue;

            combatant.controlledCharacter.OnCharacterDied -= OnCharacterDied;
            UnsubscribeCombatantIntentEvents(combatant.controlledCharacter);

            if (combatant.controlledCharacter.eventBus != null)
            {
                CombatEventDispatcher.DispatchBattleEnd(combatant.controlledCharacter.eventBus);
            }

            if (combatant.controlledCharacter.isDead)
            {
                if (combatant.controlledCharacter.characterMove != null)
                {
                    combatant.controlledCharacter.characterMove.StopMoving();
                }
                if (combatant.controlledCharacter.effectManager != null)
                {
                    combatant.controlledCharacter.effectManager.ClearAllEffects(true);
                }
                combatant.controlledCharacter.NotifyLeftBattle();

                if (preserveDyingEnemyVisuals && Application.isPlaying && combatant.controlledCharacter.gameObject.activeInHierarchy)
                {
                    Character deadEnemy = combatant.controlledCharacter;
                    if (!_dyingVisualCharacters.Contains(deadEnemy))
                    {
                        CharacterActionMotion actionMotion = deadEnemy.GetComponent<CharacterActionMotion>();
                        if (actionMotion != null)
                        {
                            _dyingVisualCharacters.Add(deadEnemy);
                            Character capturedDead = deadEnemy;
                            actionMotion.PlayDeathMotion(() =>
                            {
                                _dyingVisualCharacters.Remove(capturedDead);
                                if (capturedDead != null)
                                {
                                    capturedDead.gameObject.SetActive(false);
                                }
                            });
                        }
                        else
                        {
                            deadEnemy.gameObject.SetActive(false);
                        }
                    }
                }
                else
                {
                    combatant.controlledCharacter.gameObject.SetActive(false);
                }
            }
            else
            {
                combatant.controlledCharacter.ResetCharacterForBattle();
                combatant.controlledCharacter.NotifyLeftBattle();
            }

            if (combatant is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        if (!preserveDyingEnemyVisuals)
        {
            FlushDyingVisualCharactersImmediate();
        }
        UnsubscribeGlobalVfxEvents();
        playerTeam.Clear();
        enemyTeam.Clear();
        _turnReadyQueue.Clear();
        _pendingDeadCharacters.Clear();
        _flushDeadCharactersBuffer.Clear();
        _postResolutionHooks.Clear();
        _pendingStunTurnInterruption = null;
        _primaryPlayerController = null;
        if (UIManager.instance != null)
        {
            UIManager.instance.ClearWorldUILayer();
        }
    }

    private void CleanupCombatantsForShutdown()
    {
        currentTurnController = null;
        FlushDyingVisualCharactersImmediate();
        UnsubscribeGlobalVfxEvents();
        CombatVFXServiceLocator.ClearAllActive();

        for (int i = 0; i < playerTeam.Count; i++)
        {
            ICharacterController combatant = playerTeam[i];
            if (combatant != null && combatant.controlledCharacter != null)
            {
                combatant.controlledCharacter.OnCharacterDied -= OnCharacterDied;
                UnsubscribeCombatantIntentEvents(combatant.controlledCharacter);
            }
        }

        for (int i = 0; i < enemyTeam.Count; i++)
        {
            ICharacterController combatant = enemyTeam[i];
            if (combatant != null)
            {
                if (combatant.controlledCharacter != null)
                {
                    combatant.controlledCharacter.OnCharacterDied -= OnCharacterDied;
                    UnsubscribeCombatantIntentEvents(combatant.controlledCharacter);
                }

                if (combatant is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }

        playerTeam.Clear();
        enemyTeam.Clear();
        _turnReadyQueue.Clear();
        _pendingDeadCharacters.Clear();
        _flushDeadCharactersBuffer.Clear();
        _postResolutionHooks.Clear();
        _pendingStunTurnInterruption = null;
        _primaryPlayerController = null;
        CharacterMove.StopAllActiveForcedMoveVisuals(flushPendingCallbacks: false);
        if (GameMap.current != null)
        {
            GameMap.current.ClearTimedZones();
        }
        GameMap.OnAnyTileTerrainChanged -= HandleMapTileTerrainChanged;
        CombatResolutionBarrier.UnregisterHost(this);
        ApplyCombatGridVisibility(false, immediate: true);
    }

    /// <summary>
    /// 전투 종료 및 매니저 상태 완전 초기화.
    /// 승리·패배 직후 맵 전환 경로에서는 preserveDeathFeedback를 true로 전달해
    /// 사망 모션 및 결정타 카메라 셰이크·히트스톱/슬로우모션이 즉시 삭제되지 않도록 보존합니다.
    /// </summary>
    public void ClearBattle(bool disposePlayerBattleDeck = true, bool preserveDeathFeedback = false)
    {
        CleanupCombatants(preserveDyingEnemyVisuals: preserveDeathFeedback);
        CharacterMove.StopAllActiveForcedMoveVisuals(flushPendingCallbacks: preserveDeathFeedback);
        if (GameMap.current != null)
        {
            GameMap.current.ClearTimedZones();
        }
        GameMap.OnAnyTileTerrainChanged -= HandleMapTileTerrainChanged;
        CombatResolutionBarrier.UnregisterHost(this);
        ResetBattleCameraState(preserveDeathFeedback: preserveDeathFeedback);
        if (!preserveDeathFeedback)
        {
            ApplyCombatGridVisibility(false, immediate: true);
        }
        battleState = BattleState.None;
        accumulativeGoldReward = 0;

        // 전투 복제 카드 및 이벤트 리스너 안전 해제
        if (disposePlayerBattleDeck && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            GameSceneManager.instance.player.DisposeBattleDeck();
        }
    }

    /// <summary>
    /// 턴 시작 시 카메라가 포커싱할 월드 목표 좌표를 계산합니다.
    /// 플레이어 턴에는 (플레이어 위치 + 생존 적들의 위치 평균)의 중간 지점을 반환하고,
    /// 생존 적이 없거나 적 턴인 경우에는 해당 턴 유닛의 위치를 반환합니다.
    /// </summary>
    public Vector3 ResolveTurnStartFocusPosition(ICharacterController controller)
    {
        if (controller == null || controller.controlledCharacter == null)
        {
            return Vector3.zero;
        }

        Vector3 unitPos = controller.controlledCharacter.transform.position;
        if (!IsPlayerTeamController(controller))
        {
            return unitPos;
        }

        Vector3 enemySum = Vector3.zero;
        int livingEnemyCount = 0;
        for (int i = 0; i < enemyTeam.Count; i++)
        {
            ICharacterController enemy = enemyTeam[i];
            if (enemy == null || enemy.controlledCharacter == null || enemy.controlledCharacter.isDead)
            {
                continue;
            }

            enemySum += enemy.controlledCharacter.transform.position;
            livingEnemyCount++;
        }

        if (livingEnemyCount == 0)
        {
            return unitPos;
        }

        Vector3 enemiesCentroid = enemySum / livingEnemyCount;
        return (unitPos + enemiesCentroid) * 0.5f;
    }

    private bool IsPlayerTeamController(ICharacterController controller)
    {
        for (int i = 0; i < playerTeam.Count; i++)
        {
            if (ReferenceEquals(playerTeam[i], controller))
            {
                return true;
            }
        }

        return controller.controlledCharacter != null &&
               controller.controlledCharacter.faction == CharacterFaction.Player;
    }

    private static void RequestBattleCameraFocus(Vector3 worldPos)
    {
        bool focusedViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFocus(worldPos);
        if (!focusedViaInput && CameraController.instance != null)
        {
            CameraController.instance.FocusOnPosition(worldPos);
        }
    }

    private static void ResetBattleCameraState(bool preserveDeathFeedback = false)
    {
        bool stopHandled = PlayerInputController.HasInstance &&
                           PlayerInputController.instance.RequestCameraStopFollow(null);
        if (!stopHandled && CameraController.instance != null)
        {
            CameraController.instance.StopFollow(null);
        }

        bool zoomHandled = PlayerInputController.HasInstance &&
                           PlayerInputController.instance.RequestCameraZoomReset();
        if (!zoomHandled && CameraController.instance != null)
        {
            CameraController.instance.ResetZoom();
        }

        if (!preserveDeathFeedback && CameraController.instance != null)
        {
            CameraController.instance.ClearShakeImmediate();
            CameraController.instance.CancelHitStopImmediate();
        }
    }

    private static void ApplyCombatGridVisibility(bool visible, bool immediate)
    {
        if (GameMap.current != null)
        {
            GameMap.current.SetHexHoverEnabled(visible);
            GameMap.current.SetGridVisibility(visible, immediate: immediate);
        }
    }

    #endregion
}
