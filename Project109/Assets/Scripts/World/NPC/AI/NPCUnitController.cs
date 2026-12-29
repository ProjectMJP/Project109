using System;
using System.Collections.Generic;
using CardTypes;
using EventStructs;
using UnityEngine;

public class NPCUnitController : ICharacterController, IDisposable, ILuaOwnedResource
{
    public Character controlledCharacter { get; private set; }

    private NPCUnitData _unitData;
    public NPCUnitData unitData => _unitData;
    private string _nextPlannedCardId; // 다음 턴에 실행 예정인 고정 카드 ID (의도 노출용)
    private bool _nextAdvanceBeforeCast; // Self/AllAllies 카드의 전진 후 시전 여부
    private bool _hasLockedCard;
    private bool _isDisposed;
    public bool IsDisposed => _isDisposed;
    public int CachedCardPoolCount => _cardPool.Count;
    public int ExecutedCardCount { get; private set; }
    public int SkippedActionCount { get; private set; }

    private EnemyIntentInfo _currentIntent;
    public EnemyIntentInfo CurrentIntent => _currentIntent;
    public event Action<EnemyIntentInfo> OnIntentChanged;

    private readonly Func<string, CardData> _cardLookup;
    private readonly BattleTargetQuery _targetQuery;
    public BattleTargetQuery TargetQuery => _targetQuery;

    /// <summary>현재 적 AI 무작위 타깃 추첨 RNG에 주입된 시드 값입니다.</summary>
    public int CurrentRandomSeed => _targetQuery != null ? _targetQuery.CurrentRandomSeed : 0;

    /// <summary>
    /// 적 AI의 무작위 타깃 추첨(RandomEnemy) 전용 System.Random 시드를 주입합니다. (전역 UnityEngine.Random 미오염)
    /// </summary>
    public void SetRandomSeed(int seed)
    {
        _targetQuery?.SetRandomSeed(seed);
    }

    /// <summary>
    /// Lua 적 AI 전용 결정론 시드 RNG로 [minInclusive, maxExclusive) 범위 정수를 반환합니다.
    /// </summary>
    public int NextRandomRange(int minInclusive, int maxExclusive)
    {
        return _targetQuery != null ? _targetQuery.NextRandomRange(minInclusive, maxExclusive) : minInclusive;
    }

    /// <summary>
    /// 최우선 적대 유닛까지의 육각 격자 거리를 반환합니다. (대상 부재 시 int.MaxValue)
    /// </summary>
    public int GetDistanceToPriorityHostile()
    {
        Character hostile = FindClosestHostile();
        if (hostile == null || controlledCharacter == null) return int.MaxValue;
        return GetDistance(controlledCharacter, hostile);
    }
    private Func<int, string> _phaseCardSelector;
    private XLua.LuaTable _luaTable;
    private bool _ownsLuaTable;
    private readonly List<object> _luaEventProxies = new List<object>();
    private readonly Dictionary<string, Card> _cardPool = new Dictionary<string, Card>();
    private readonly List<Vector2Int> _aoeCoordsScratch = new List<Vector2Int>(16);
    private readonly HashSet<Vector2Int> _aoeCoordSetScratch = new HashSet<Vector2Int>();

    // 보스 다중 페이즈 상태 (HP 50% 강제 컷 없음 — 생존 시 배리어 직후 전환 + Intent 즉시 재설정)
    public int CurrentPhase { get; private set; } = 1;
    public bool HasTransitionedToPhase2 => CurrentPhase >= 2;
    public bool EnableBossPhaseTransition { get; set; }
    public float Phase2ThresholdRatio { get; set; } = 0.5f;
    public event Action<NPCUnitController, int> OnPhaseChanged;
    private bool _phaseTransitionQueued;

    public NPCUnitController(Character character, NPCUnitData unitData, Func<string, CardData> cardLookup = null)
    {
        controlledCharacter = character;
        _unitData = unitData;
        _cardLookup = cardLookup;
        _targetQuery = new BattleTargetQuery(controlledCharacter);
        LuaManager.RegisterResource(this);

        if (_unitData != null)
        {
            if (controlledCharacter != null)
            {
                controlledCharacter.hasATBTurn = _unitData.hasATBTurn;
                controlledCharacter.isTaunt = _unitData.isTaunt;
                controlledCharacter.unitMonsterType = _unitData.monsterType ?? string.Empty;
                controlledCharacter.isBossUnit = _unitData.isBoss;
                controlledCharacter.ClearUnitTags();
                if (_unitData.unitTags != null)
                {
                    for (int i = 0; i < _unitData.unitTags.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(_unitData.unitTags[i]))
                        {
                            controlledCharacter.AddUnitTag(_unitData.unitTags[i]);
                        }
                    }
                }
            }
            Phase2ThresholdRatio = _unitData.phase2HealthRatioThreshold > 0f ? _unitData.phase2HealthRatioThreshold : 0.5f;
            EnableBossPhaseTransition = _unitData.isBoss || string.Equals(_unitData.monsterType, "Boss", StringComparison.OrdinalIgnoreCase);
        }

        // 루아 테이블 복제 및 바인딩
        if (_unitData != null && _unitData.luaPrototype != null)
        {
            if (LuaManager.Instance != null)
            {
                _luaTable = LuaManager.Instance.NewInstance(_unitData.luaPrototype);
                _ownsLuaTable = true;
            }
            else
            {
                // EditMode 단위 테스트 등 LuaManager.Instance가 없는 환경에서도 프로토타입으로 동작 지원
                _luaTable = _unitData.luaPrototype;
                _ownsLuaTable = false;
            }

            if (_luaTable != null)
            {
                try
                {
                    if (_luaTable.Get<object>("OnPhaseChange") != null)
                    {
                        EnableBossPhaseTransition = true;
                    }
                    var luaOnInit = _luaTable.Get<Action<XLua.LuaTable, Character, NPCUnitController>>("OnInit");
                    luaOnInit?.Invoke(_luaTable, controlledCharacter, this);

                    if (controlledCharacter != null && controlledCharacter.eventBus != null)
                    {
                        LuaEventBinder.BindCharacterEvents(_luaTable, controlledCharacter.eventBus, _luaEventProxies, EventPriority.PassiveRelic);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[NPCUnitController] 루아 OnInit 실행 오류: {e.Message}");
                }
            }
        }

        if (controlledCharacter != null)
        {
            controlledCharacter.OnCharacterDied += HandleCharacterDied;
            controlledCharacter.OnCharacterHealthChanged += HandleHealthChangedForBossPhase;
        }

        EvaluateNextIntent();
    }

    /// <summary>
    /// 페이즈별 카드 ID 결정 콜백을 등록합니다. (Lua 스크립트가 없을 때 폴백/테스트용으로 사용)
    /// </summary>
    public void SetPhaseCardSelector(Func<int, string> selector)
    {
        _phaseCardSelector = selector;
        EvaluateNextIntent();
    }

    /// <summary>
    /// 카드 풀에서 카드를 가져오거나 최초 1회 생성하여 캐싱합니다.
    /// 몬스터 사망 시 Dispose()에서 일괄 해제됩니다.
    /// </summary>
    private Card GetOrLoadCard(string cardId)
    {
        if (_isDisposed || string.IsNullOrEmpty(cardId)) return null;

        if (_cardPool.TryGetValue(cardId, out Card cachedCard))
        {
            return cachedCard;
        }

        CardData cardData = null;
        if (_cardLookup != null)
        {
            cardData = _cardLookup.Invoke(cardId);
        }

        if (cardData == null && ModLoader.Instance != null && ModLoader.Instance.CardDatabase != null)
        {
            ModLoader.Instance.CardDatabase.TryGetValue(cardId, out cardData);
        }

        if (cardData != null)
        {
            int runtimeId = -100 - _cardPool.Count;
            Card newCard = ModObjectFactory.CreateCard(
                cardData,
                controlledCharacter,
                runtimeId,
                fallbackToPrototypeWithoutLuaManager: true);
            _cardPool[cardId] = newCard;
            return newCard;
        }

        return null;
    }

    public void OnTurnStart()
    {
        if (_isDisposed || controlledCharacter == null || controlledCharacter.isDead)
        {
            return;
        }

        // 1. 이벤트 버스 트리거
        if (controlledCharacter.eventBus != null)
        {
            CombatEventDispatcher.DispatchTurnStart(controlledCharacter.eventBus);
        }

        // 기절(Stun) 등 턴 시작 이벤트로 턴이 즉시 종료되었다면 행동을 진행하지 않고 중단
        if (RunManager.instance != null && RunManager.instance.battleManager != null
            && !ReferenceEquals(RunManager.instance.battleManager.currentTurnController, this))
        {
            return;
        }

        // 2. 사전 고정된 의도가 없을 때만 새로 평가하고, 이미 고정되어 있으면 현재 타일/스태미나 기준 도달 여부만 재계산
        if (!_hasLockedCard || string.IsNullOrEmpty(_nextPlannedCardId))
        {
            EvaluateNextIntent();
        }
        else
        {
            RefreshIntentState(isTurnStart: true);
        }

        // 3. 결정된 카드가 있을 시, 실시간으로 타겟 위치에 기반해 이동과 공격을 큐에 계획
        if (!string.IsNullOrEmpty(_nextPlannedCardId))
        {
            ExecutePlannedAction(_nextPlannedCardId);
        }
        else
        {
            // 폴백 행동: 턴 종료
            EndNPCTurn(didExecuteCard: false, executedCardId: null);
        }
    }

    private void ExecutePlannedAction(string cardId)
    {
        Card plannedCard = GetOrLoadCard(cardId);
        if (plannedCard == null || plannedCard.cardData == null)
        {
            EndNPCTurn(didExecuteCard: false, executedCardId: cardId);
            return;
        }

        Character hostileTarget = FindClosestHostile();
        GameMap gameMap = ResolveGameMap();
        Tile currentTile = (controlledCharacter != null && controlledCharacter.characterMove != null)
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;

        // [실시간 이동 비용 + 카드 시전 잔여 스태미나 통합 예산 계산]
        PlanMoveAndCastDecision(
            plannedCard,
            controlledCharacter != null ? controlledCharacter.CurStaminaInt : 0,
            hostileTarget,
            gameMap,
            currentTile,
            out Tile moveTarget,
            out bool canPlayCardAfterMove,
            out bool canReachTarget);

        bool shouldMove = (moveTarget != null && moveTarget != currentTile);
        bool canUseCard = canPlayCardAfterMove && canReachTarget;

        if (!canUseCard)
        {
            if (shouldMove)
            {
                Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 카드 '{cardId}' 사거리/조건 미달로 이동 후 턴을 조기 종료합니다 ({moveTarget.GetCoordToString()}).");
                ActionQueueManager.Instance.EnqueueAction(new EnemyMoveAction(controlledCharacter, moveTarget), forceEnqueue: true);
                ActionQueueManager.Instance.EnqueueAction(new CustomCallbackAction(
                    controlledCharacter,
                    callback: () =>
                    {
                        OrientForMoveOnlyEarlyEnd(plannedCard);
                        EndNPCTurn(didExecuteCard: false, executedCardId: cardId);
                    },
                    onCanceled: () => EndNPCTurn(didExecuteCard: false, executedCardId: cardId)
                ), forceEnqueue: true);
            }
            else
            {
                Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 카드 '{cardId}'의 사용 조건 또는 사거리를 만족하지 못해 행동 없이 턴을 조기 종료합니다.");
                OrientForMoveOnlyEarlyEnd(plannedCard);
                EndNPCTurn(didExecuteCard: false, executedCardId: cardId);
            }
            return;
        }

        // 1. 이동 필요 시 이동 완료 후 사거리/조건을 재검증한 뒤 카드 시전 또는 조기 종료
        if (shouldMove)
        {
            Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 타겟 '{hostileTarget.name}'에게 카드 '{cardId}'를 쓰기 위해 타일 {moveTarget.GetCoordToString()}로 이동합니다.");
            ActionQueueManager.Instance.EnqueueAction(new EnemyMoveAction(controlledCharacter, moveTarget), forceEnqueue: true);
            ActionQueueManager.Instance.EnqueueAction(new CustomCallbackAction(
                controlledCharacter,
                callback: () => HandlePostMoveDecision(plannedCard),
                onCanceled: () => EndNPCTurn(didExecuteCard: false, executedCardId: cardId)
            ), forceEnqueue: true);
            return;
        }

        // 2. 제자리 시전: 카드 시전 액션 및 턴 종료 콜백 적재
        EnqueueCardPlayAndEndTurn(plannedCard, hostileTarget, currentTile);
    }

    /// <summary>
    /// 이동 완료 후 실제 도착 타일 기준으로 시전 조건과 사거리를 재판정하여 카드 시전 또는 조기 턴 종료를 수행합니다.
    /// </summary>
    private void HandlePostMoveDecision(Card plannedCard)
    {
        string plannedCardId = plannedCard != null ? plannedCard.cardName : null;
        if (_isDisposed || controlledCharacter == null || controlledCharacter.isDead || IsBattleEnded())
        {
            EndNPCTurn(didExecuteCard: false, executedCardId: plannedCardId);
            return;
        }

        if (plannedCard == null || plannedCard.cardData == null || !plannedCard.CanPlay(controlledCharacter))
        {
            Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 이동 후 카드 '{plannedCard?.cardName}' 사용 조건을 만족하지 못해 턴을 조기 종료합니다.");
            OrientForMoveOnlyEarlyEnd(plannedCard);
            EndNPCTurn(didExecuteCard: false, executedCardId: plannedCardId);
            return;
        }

        Character postMoveHostile = FindClosestHostile();
        Tile currentTileAfterMove = (controlledCharacter.characterMove != null)
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (RequiresHostileTarget(plannedCard.cardData) && !IsHostileInCardRangeAndLoS(plannedCard, currentTileAfterMove, postMoveHostile, ResolveGameMap()))
        {
            Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 이동 완료 후 사거리 내 적이 없어 턴을 조기 종료합니다.");
            OrientForMoveOnlyEarlyEnd(plannedCard);
            EndNPCTurn(didExecuteCard: false, executedCardId: plannedCardId);
            return;
        }

        EnqueueCardPlayAndEndTurn(plannedCard, postMoveHostile, currentTileAfterMove);
    }

    private void EnqueueCardPlayAndEndTurn(Card plannedCard, Character hostileTarget, Tile currentTile)
    {
        GameMap gameMap = ResolveGameMap();
        LookDirection? preCastFacing = (controlledCharacter != null && controlledCharacter.characterMove != null)
            ? (LookDirection?)controlledCharacter.characterMove.facingDirection
            : null;
        List<Character> targets = CollectTargetsForCard(plannedCard, hostileTarget, currentTile, gameMap, out Vector2Int targetPos);

        if (RequiresHostileTarget(plannedCard.cardData) && (targets == null || targets.Count == 0))
        {
            Debug.Log($"[NPCAI] '{controlledCharacter.name}'이 카드 '{plannedCard.cardName}'의 유효 타깃이 없어(사선 차단 등) 헛시전을 취소하고 턴을 조기 종료합니다.");
            OrientForMoveOnlyEarlyEnd(plannedCard);
            EndNPCTurn(didExecuteCard: false, executedCardId: plannedCard.cardName);
            return;
        }

        // 카드 시전 액션을 큐에 적재 (AI 전용 강제 적재)
        CardPlayAction playAction = new CardPlayAction(controlledCharacter, plannedCard, targets, targetPos, preCastFacing);
        ActionQueueManager.Instance.EnqueueAction(playAction, forceEnqueue: true);

        // 액션 완료 후 턴을 마치는 콜백 액션을 큐에 추가 (실제 시전 커밋 여부 전달)
        string executedCardId = plannedCard.cardName;
        ActionQueueManager.Instance.EnqueueAction(new CustomCallbackAction(
            controlledCharacter,
            callback: () => EndNPCTurn(didExecuteCard: playAction.HasCommittedCost, executedCardId: executedCardId),
            onCanceled: () => EndNPCTurn(didExecuteCard: playAction.HasCommittedCost, executedCardId: executedCardId)
        ), forceEnqueue: true);
    }

    /// <summary>
    /// 플레이어와 동일한 공용 타깃 수집 규칙(SingleEnemy/AreaSelf/Directional/AreaGround/AllEnemies/SingleAlly/AllAllies 등)으로
    /// 적 AI 카드의 실제 피격·적용 대상을 수집합니다. 대상 지정 전 6방향 시선 회전을 선실행합니다.
    /// </summary>
    public List<Character> CollectTargetsForCard(Card plannedCard, Character primaryHostile, Tile currentTile, GameMap gameMap, out Vector2Int targetPos)
    {
        List<Character> targets = new List<Character>();
        Vector2Int casterCoord = currentTile != null
            ? currentTile.GetCoord()
            : (controlledCharacter != null ? controlledCharacter.GetGridPosition() : Vector2Int.zero);
        targetPos = casterCoord;

        if (plannedCard == null || plannedCard.cardData == null || controlledCharacter == null)
        {
            return targets;
        }

        CardData cardData = plannedCard.cardData;
        TargetType targetType = cardData.parsedTargetType;
        Tile hostileTile = (primaryHostile != null && primaryHostile.characterMove != null)
            ? primaryHostile.characterMove.GetCurrentTile()
            : null;

        switch (targetType)
        {
            case TargetType.Self:
                targetPos = casterCoord;
                return targets;

            case TargetType.AllAllies:
                targetPos = casterCoord;
                return _targetQuery.GetAllLivingAllies();

            case TargetType.SingleAlly:
                {
                    Character chosenAlly = FindBestAllyTargetInRange(cardData.targetMinDistance, cardData.targetMaxDistance);
                    Tile allyTile = (chosenAlly != null && chosenAlly.characterMove != null)
                        ? chosenAlly.characterMove.GetCurrentTile()
                        : currentTile;
                    if (allyTile != null)
                    {
                        targetPos = allyTile.GetCoord();
                        if (controlledCharacter.characterMove != null && allyTile != currentTile)
                        {
                            controlledCharacter.characterMove.LookAtTile(allyTile);
                        }
                    }

                    if (gameMap != null)
                    {
                        LookDirection facing = controlledCharacter.characterMove != null ? controlledCharacter.characterMove.facingDirection : LookDirection.East;
                        CollectTargetsInAoeCoords(
                            gameMap, casterCoord, targetPos, plannedCard, facing, TargetType.SingleAlly,
                            includeFallbackCoord: true, fallbackCoord: targetPos,
                            alwaysIncludeExtraCoord: false, extraCoord: default,
                            outputTargets: targets);
                    }
                    else if (chosenAlly != null && !chosenAlly.isDead)
                    {
                        targets.Add(chosenAlly);
                    }
                    return targets;
                }

            case TargetType.AllEnemies:
                targetPos = hostileTile != null ? hostileTile.GetCoord() : casterCoord;
                return _targetQuery.GetAllLivingEnemies();

            case TargetType.AreaSelf:
                {
                    targetPos = casterCoord;
                    IReadOnlyList<EffectArea> effectiveAreas = plannedCard.GetEffectiveEffectAreaList();
                    if (gameMap != null && effectiveAreas != null && effectiveAreas.Count > 0)
                    {
                        LookDirection facing = controlledCharacter.characterMove != null ? controlledCharacter.characterMove.facingDirection : LookDirection.East;
                        CollectTargetsInAoeCoords(
                            gameMap, casterCoord, casterCoord, plannedCard, facing, TargetType.SingleEnemy,
                            includeFallbackCoord: false, fallbackCoord: default,
                            alwaysIncludeExtraCoord: true, extraCoord: casterCoord,
                            outputTargets: targets);
                    }
                    else
                    {
                        targets = _targetQuery.GetEnemiesInRange(cardData.targetMinDistance, cardData.targetMaxDistance);
                    }
                    return targets;
                }

            case TargetType.Directional:
                {
                    if (hostileTile != null && controlledCharacter.characterMove != null && hostileTile != currentTile)
                    {
                        controlledCharacter.characterMove.LookAtTile(hostileTile);
                    }
                    targetPos = hostileTile != null ? hostileTile.GetCoord() : casterCoord;
                    if (gameMap != null)
                    {
                        LookDirection facing = controlledCharacter.characterMove != null ? controlledCharacter.characterMove.facingDirection : LookDirection.East;
                        CollectTargetsInAoeCoords(
                            gameMap, casterCoord, casterCoord, plannedCard, facing, TargetType.SingleEnemy,
                            includeFallbackCoord: false, fallbackCoord: default,
                            alwaysIncludeExtraCoord: false, extraCoord: default,
                            outputTargets: targets);
                    }
                    else if (primaryHostile != null && !primaryHostile.isDead)
                    {
                        targets.Add(primaryHostile);
                    }
                    return targets;
                }

            case TargetType.AreaGround:
                {
                    if (hostileTile != null)
                    {
                        targetPos = hostileTile.GetCoord();
                        if (controlledCharacter.characterMove != null && hostileTile != currentTile)
                        {
                            controlledCharacter.characterMove.LookAtTile(hostileTile);
                        }
                    }
                    if (gameMap != null)
                    {
                        LookDirection facing = controlledCharacter.characterMove != null ? controlledCharacter.characterMove.facingDirection : LookDirection.East;
                        CollectTargetsInAoeCoords(
                            gameMap, casterCoord, targetPos, plannedCard, facing, TargetType.SingleEnemy,
                            includeFallbackCoord: true, fallbackCoord: targetPos,
                            alwaysIncludeExtraCoord: false, extraCoord: default,
                            outputTargets: targets);
                    }
                    else if (primaryHostile != null && !primaryHostile.isDead)
                    {
                        targets.Add(primaryHostile);
                    }
                    return targets;
                }

            case TargetType.RandomEnemy:
                {
                    targetPos = hostileTile != null ? hostileTile.GetCoord() : casterCoord;
                    List<Character> candidates = _targetQuery.GetEnemiesInRange(cardData.targetMinDistance, cardData.targetMaxDistance);
                    return _targetQuery.PickRandomTargets(candidates, cardData.targetCount, cardData.allowDuplicateTarget);
                }

            case TargetType.MultiEnemy:
                {
                    if (hostileTile != null)
                    {
                        targetPos = hostileTile.GetCoord();
                        if (controlledCharacter.characterMove != null && hostileTile != currentTile)
                        {
                            controlledCharacter.characterMove.LookAtTile(hostileTile);
                        }
                    }
                    List<Character> inRange = _targetQuery.GetEnemiesInRange(cardData.targetMinDistance, cardData.targetMaxDistance);
                    inRange.Sort((a, b) =>
                    {
                        int tauntCmp = b.isTaunt.CompareTo(a.isTaunt);
                        return tauntCmp != 0 ? tauntCmp : GetDistance(controlledCharacter, a).CompareTo(GetDistance(controlledCharacter, b));
                    });
                    int count = Mathf.Min(Mathf.Max(1, cardData.targetCount), inRange.Count);
                    for (int i = 0; i < count; i++)
                    {
                        targets.Add(inRange[i]);
                    }
                    return targets;
                }

            case TargetType.SingleEnemy:
            default:
                {
                    if (hostileTile != null)
                    {
                        targetPos = hostileTile.GetCoord();
                        if (controlledCharacter.characterMove != null && hostileTile != currentTile)
                        {
                            controlledCharacter.characterMove.LookAtTile(hostileTile);
                        }
                    }
                    if (gameMap != null)
                    {
                        LookDirection facing = controlledCharacter.characterMove != null ? controlledCharacter.characterMove.facingDirection : LookDirection.East;
                        CollectTargetsInAoeCoords(
                            gameMap, casterCoord, targetPos, plannedCard, facing, TargetType.SingleEnemy,
                            includeFallbackCoord: true, fallbackCoord: targetPos,
                            alwaysIncludeExtraCoord: false, extraCoord: default,
                            outputTargets: targets);
                    }
                    else if (primaryHostile != null && !primaryHostile.isDead)
                    {
                        targets.Add(primaryHostile);
                    }
                    return targets;
                }
        }
    }

    private void CollectTargetsInAoeCoords(
        GameMap gameMap,
        Vector2Int casterCoord,
        Vector2Int targetPos,
        Card plannedCard,
        LookDirection facing,
        TargetType collectTargetType,
        bool includeFallbackCoord,
        Vector2Int fallbackCoord,
        bool alwaysIncludeExtraCoord,
        Vector2Int extraCoord,
        List<Character> outputTargets)
    {
        _aoeCoordsScratch.Clear();
        _aoeCoordSetScratch.Clear();
        try
        {
            CharacterFaction? casterFaction = controlledCharacter != null ? (CharacterFaction?)controlledCharacter.faction : null;
            gameMap.CalculateCardAoECoordsNonAlloc(casterCoord, targetPos, plannedCard, facing, _aoeCoordsScratch, casterFaction);
            for (int i = 0; i < _aoeCoordsScratch.Count; i++)
            {
                _aoeCoordSetScratch.Add(_aoeCoordsScratch[i]);
            }

            if (includeFallbackCoord && _aoeCoordSetScratch.Count == 0)
            {
                _aoeCoordSetScratch.Add(fallbackCoord);
            }

            if (alwaysIncludeExtraCoord)
            {
                _aoeCoordSetScratch.Add(extraCoord);
            }

            if (_aoeCoordSetScratch.Count > 0)
            {
                _targetQuery.CollectCharactersInCoordsNonAlloc(_aoeCoordSetScratch, collectTargetType, outputTargets);
            }
        }
        finally
        {
            _aoeCoordsScratch.Clear();
            _aoeCoordSetScratch.Clear();
        }
    }

    private Character FindBestAllyTargetInRange(int minDistance, int maxDistance)
    {
        List<Character> allies = _targetQuery.GetAlliesInRange(minDistance, maxDistance);
        Character best = null;
        float lowestHpRate = float.MaxValue;
        for (int i = 0; i < allies.Count; i++)
        {
            Character ally = allies[i];
            if (ally == null || ally.isDead) continue;
            float hpRate = ally.curHealthRate;
            if (best == null || hpRate < lowestHpRate)
            {
                lowestHpRate = hpRate;
                best = ally;
            }
        }
        return best;
    }

    private bool IsBattleEnded()
    {
        if (RunManager.instance == null || RunManager.instance.battleManager == null)
        {
            return false;
        }

        BattleState state = RunManager.instance.battleManager.battleState;
        return state == BattleState.BattleEnd || state == BattleState.None;
    }

    /// <summary>
    /// MoveOnly 조기 턴 종료 직전에 다음 예상 이동 1칸 방향으로 6축 회전하며,
    /// 유효 경로가 없을 경우 최근접 적대 유닛의 타일 방향을 폴백 응시합니다.
    /// </summary>
    public void OrientForMoveOnlyEarlyEnd(Card plannedCard)
    {
        if (_isDisposed || controlledCharacter == null || controlledCharacter.isDead ||
            controlledCharacter.IsIncapacitated() || controlledCharacter.characterMove == null)
        {
            return;
        }

        Character hostileTarget = FindClosestHostile();
        GameMap gameMap = ResolveGameMap();
        Tile currentTile = controlledCharacter.characterMove.GetCurrentTile();
        if (currentTile == null)
        {
            return;
        }

        Tile lookTargetTile = null;
        if (plannedCard != null && hostileTarget != null && gameMap != null)
        {
            Tile optimalDest = AIPositionPlanner.PlanOptimalPosition(controlledCharacter, hostileTarget, plannedCard, gameMap);
            if (optimalDest != null && optimalDest != currentTile)
            {
                Tile nextStepTile = AIPositionPlanner.GetClampedMoveTarget(controlledCharacter, optimalDest, gameMap, moveStepBudgetOverride: 1);
                if (nextStepTile != null && nextStepTile != currentTile)
                {
                    lookTargetTile = nextStepTile;
                }
            }
        }

        if (lookTargetTile == null && hostileTarget != null && hostileTarget.characterMove != null)
        {
            Tile hostileTile = hostileTarget.characterMove.GetCurrentTile();
            if (hostileTile != null && hostileTile != currentTile)
            {
                lookTargetTile = hostileTile;
            }
        }

        if (lookTargetTile != null)
        {
            controlledCharacter.characterMove.LookAtTile(lookTargetTile);
        }
    }

    private void EndNPCTurn(bool didExecuteCard = false, string executedCardId = null)
    {
        if (!_isDisposed && controlledCharacter != null && !controlledCharacter.isDead && !IsBattleEnded())
        {
            if (didExecuteCard)
            {
                ExecutedCardCount++;
                InvokeLuaLifecycleCallback("OnCardExecuted", executedCardId);
            }
            else
            {
                SkippedActionCount++;
                InvokeLuaLifecycleCallback("OnActionSkipped", executedCardId);
            }
        }

        bool hasBattleEnded = false;

        // 턴 종료 처리
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            RunManager.instance.battleManager.EndTurn(this);
            BattleState state = RunManager.instance.battleManager.battleState;
            hasBattleEnded = (state == BattleState.BattleEnd || state == BattleState.None);
        }

        // 턴 종료 후 다음 턴의 의도 새로 평가·고정 (플레이어 UI 예고용)
        if (!_isDisposed && !hasBattleEnded && controlledCharacter != null && !controlledCharacter.isDead)
        {
            EvaluateNextIntent();
        }
    }

    private void InvokeLuaLifecycleCallback(string callbackName, string cardId)
    {
        if (_luaTable == null || LuaManager.IsShuttingDown || LuaManager.IsDisposing)
        {
            return;
        }

        try
        {
            var luaCallback = _luaTable.Get<Action<XLua.LuaTable, Character, string>>(callbackName);
            luaCallback?.Invoke(_luaTable, controlledCharacter, cardId);
        }
        catch (Exception e)
        {
            Debug.LogError($"[NPCUnitController] Lua {callbackName} 실행 오류: {e.Message}");
        }
    }

    public void OnTurnEnd()
    {
        if (controlledCharacter != null && controlledCharacter.eventBus != null)
        {
            CombatEventDispatcher.DispatchTurnEnd(controlledCharacter.eventBus);
        }
    }

    private void HandleCharacterDied(Character deadChar)
    {
        // 정산 배리어 내부에서는 실행 중인 카드(_cardPool) 및 Lua 콜스택 Use-After-Dispose를 막기 위해
        // 즉시 Dispose하지 않고 배리어 종료 시 BattleManager가 일괄 해제하도록 지연한다.
        if (CombatResolutionBarrier.IsInScope)
        {
            return;
        }

        Dispose();
    }

    public void ReleaseLuaResources()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _nextPlannedCardId = null;
        _nextAdvanceBeforeCast = false;
        _hasLockedCard = false;

        if (controlledCharacter != null)
        {
            controlledCharacter.OnCharacterDied -= HandleCharacterDied;
            controlledCharacter.OnCharacterHealthChanged -= HandleHealthChangedForBossPhase;
            controlledCharacter.ClearUnitTags();
            if (controlledCharacter.eventBus != null && _luaEventProxies.Count > 0)
            {
                LuaEventBinder.UnbindCharacterEvents(controlledCharacter.eventBus, _luaEventProxies);
            }
        }
        LuaEventBinder.DisposeProxies(_luaEventProxies);

        // 캐싱된 모든 카드의 Lua 바인딩 및 이벤트 버스 구독 해제
        foreach (var card in _cardPool.Values)
        {
            card?.Dispose();
        }
        _cardPool.Clear();
        _aoeCoordsScratch.Clear();
        _aoeCoordSetScratch.Clear();

        if (_luaTable != null)
        {
            if (_ownsLuaTable && LuaManager.IsLuaEnvAlive)
            {
                _luaTable.Dispose();
            }
            _luaTable = null;
        }

        _currentIntent = default;
        OnIntentChanged = null;
        OnPhaseChanged = null;
        _phaseCardSelector = null;
    }

    private void HandleHealthChangedForBossPhase(Character character)
    {
        // 보스 페이즈 전환은 HP 50% 강제 컷 없이(폭딜 스킵 처치 허용) 생존 상태에서만 정산 배리어 직후 실행한다.
        if (!EnableBossPhaseTransition || CurrentPhase >= 2 || _phaseTransitionQueued || _isDisposed)
        {
            return;
        }

        if (character == null || character.isDead || character.curHealth <= 0f || character.maxHealth <= 0f)
        {
            return;
        }

        float hpRatio = character.curHealth / character.maxHealth;
        if (hpRatio > Phase2ThresholdRatio)
        {
            return;
        }

        _phaseTransitionQueued = true;
        if (RunManager.instance != null && RunManager.instance.battleManager != null && CombatResolutionBarrier.IsInScope)
        {
            RunManager.instance.battleManager.EnqueuePostResolutionHook(ExecutePhase2Transition);
        }
        else if (CombatResolutionBarrier.IsInScope)
        {
            CombatResolutionBarrier.EnqueueReaction(ExecutePhase2Transition);
        }
        else
        {
            ExecutePhase2Transition();
        }
    }

    private void ExecutePhase2Transition()
    {
        if (_isDisposed || controlledCharacter == null || controlledCharacter.isDead ||
            controlledCharacter.curHealth <= 0f || CurrentPhase >= 2 || IsBattleEnded())
        {
            return;
        }

        CurrentPhase = 2;

        if (_luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            try
            {
                var luaOnPhaseChange = _luaTable.Get<Action<XLua.LuaTable, Character, int>>("OnPhaseChange");
                luaOnPhaseChange?.Invoke(_luaTable, controlledCharacter, CurrentPhase);
            }
            catch (Exception e)
            {
                Debug.LogError($"[NPCUnitController] Lua OnPhaseChange 실행 오류: {e.Message}");
            }
        }

        OnPhaseChanged?.Invoke(this, CurrentPhase);

        // 전환 직후 기존 1페이즈 고정 Intent(_nextPlannedCardId)를 예외적으로 해제하고 2페이즈 패턴으로 즉시 재설정
        EvaluateNextIntent();
    }

    /// <summary>
    /// 루아 스크립트 결정을 기반으로 다음 턴에 실행할 카드를 평가·고정하고 의도 스냅샷을 갱신합니다.
    /// </summary>
    public void EvaluateNextIntent()
    {
        _nextPlannedCardId = null;
        _nextAdvanceBeforeCast = false;
        _hasLockedCard = false;

        if (_isDisposed)
        {
            _currentIntent = default;
            return;
        }

        if (controlledCharacter == null || controlledCharacter.isDead)
        {
            RefreshIntentState(isTurnStart: false);
            return;
        }

        // 1. 루아 AI 스크립트 의사결정 함수 호출 시도
        if (_luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            // Evaluate 함수 (Table 반환) 호출 검사
            var luaEvaluate = _luaTable.Get<Func<XLua.LuaTable, Character, XLua.LuaTable>>("Evaluate");
            if (luaEvaluate != null)
            {
                try
                {
                    XLua.LuaTable decision = luaEvaluate.Invoke(_luaTable, controlledCharacter);
                    if (decision != null)
                    {
                        string cardId = decision.Get<string>("cardId");
                        object advObj = decision.Get<object>("advanceBeforeCast");
                        bool advanceBeforeCast = advObj is bool b && b;
                        decision.Dispose();
                        if (!string.IsNullOrEmpty(cardId))
                        {
                            _nextPlannedCardId = cardId;
                            _nextAdvanceBeforeCast = advanceBeforeCast;
                            _hasLockedCard = true;
                            RefreshIntentState(isTurnStart: false);
                            return;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[NPCUnitController] Lua Evaluate 실행 오류: {e.Message}");
                }
            }

            // ChooseCard 함수 (String 반환) 호출 검사
            var luaChooseCard = _luaTable.Get<Func<XLua.LuaTable, Character, string>>("ChooseCard");
            if (luaChooseCard != null)
            {
                try
                {
                    string cardId = luaChooseCard.Invoke(_luaTable, controlledCharacter);
                    if (!string.IsNullOrEmpty(cardId))
                    {
                        _nextPlannedCardId = cardId;
                        _hasLockedCard = true;
                        RefreshIntentState(isTurnStart: false);
                        return;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[NPCUnitController] Lua ChooseCard 실행 오류: {e.Message}");
                }
            }
        }

        if (_phaseCardSelector != null)
        {
            string selectedCardId = _phaseCardSelector.Invoke(CurrentPhase);
            if (!string.IsNullOrEmpty(selectedCardId))
            {
                _nextPlannedCardId = selectedCardId;
                _hasLockedCard = true;
                RefreshIntentState(isTurnStart: false);
                return;
            }
        }

        RefreshIntentState(isTurnStart: false);
    }

    /// <summary>
    /// 고정된 카드 의도(_nextPlannedCardId)는 유지한 채, 현재 위치·사거리·버프/디버프 상태를 반영하여
    /// 예고 아이콘 분류와 예상 수치를 실시간으로 재계산합니다.
    /// </summary>
    public void RefreshIntentState(bool isTurnStart = false)
    {
        if (_isDisposed)
        {
            _currentIntent = default;
            return;
        }

        if (controlledCharacter == null || controlledCharacter.isDead)
        {
            _currentIntent = default;
            UpdateIntentHUD();
            return;
        }

        // 1. 기절 상태 확인 (고정된 _nextPlannedCardId는 유지하여 해제 시 기존 의도로 복원)
        if (controlledCharacter.effectManager != null && controlledCharacter.effectManager.HasEffect("Stun"))
        {
            _currentIntent = new EnemyIntentInfo
            {
                intentType = EnemyIntentType.Stunned,
                cardId = _nextPlannedCardId,
                plannedCard = GetOrLoadCard(_nextPlannedCardId),
                targetCharacter = null,
                plannedMoveTile = null,
                requiresMove = false,
                canReachTarget = false,
                estimatedValue = 0,
                isValid = true
            };
            UpdateIntentHUD();
            return;
        }

        // 2. 예정 카드 조회
        Card plannedCard = GetOrLoadCard(_nextPlannedCardId);
        if (plannedCard == null || plannedCard.cardData == null)
        {
            _currentIntent = new EnemyIntentInfo
            {
                intentType = EnemyIntentType.None,
                cardId = _nextPlannedCardId,
                plannedCard = null,
                targetCharacter = null,
                plannedMoveTile = null,
                requiresMove = false,
                canReachTarget = false,
                estimatedValue = 0,
                isValid = false
            };
            UpdateIntentHUD();
            return;
        }

        CardData cardData = plannedCard.cardData;
        float expectedStamina = isTurnStart
            ? controlledCharacter.curStamina
            : (controlledCharacter.curCharacterStat != null ? controlledCharacter.curCharacterStat.maxStamina : controlledCharacter.curStamina);

        Character hostileTarget = FindClosestHostile();
        GameMap gameMap = ResolveGameMap();
        Tile currentTile = (controlledCharacter.characterMove != null) ? controlledCharacter.characterMove.GetCurrentTile() : null;

        PlanMoveAndCastDecision(
            plannedCard,
            expectedStamina,
            hostileTarget,
            gameMap,
            currentTile,
            out Tile moveTarget,
            out bool canPlayCardAfterMove,
            out bool canReachTarget);

        bool requiresMove = (moveTarget != null && moveTarget != currentTile);

        // 3. 스태미나(이동+시전 예산) 및 무장해제(Disarm) 등 시전 가능 조건 평가
        if (!canPlayCardAfterMove)
        {
            EnemyIntentType fallbackType = requiresMove
                ? EnemyIntentType.MoveOnly
                : (RequiresHostileTarget(cardData) && hostileTarget == null ? EnemyIntentType.None : EnemyIntentType.Stunned);

            _currentIntent = new EnemyIntentInfo
            {
                intentType = fallbackType,
                cardId = _nextPlannedCardId,
                plannedCard = plannedCard,
                targetCharacter = requiresMove ? hostileTarget : null,
                plannedMoveTile = requiresMove ? moveTarget : null,
                requiresMove = requiresMove,
                canReachTarget = false,
                estimatedValue = 0,
                isValid = (fallbackType != EnemyIntentType.None)
            };
            UpdateIntentHUD();
            return;
        }

        // 4. 이동 후 도착 예정 타일 기준 타깃 사거리 및 직사 사선 도달 가능 여부 판정
        if (!canReachTarget)
        {
            EnemyIntentType resolvedFallback = requiresMove
                ? EnemyIntentType.MoveOnly
                : (hostileTarget == null ? EnemyIntentType.None : EnemyIntentType.Stunned);

            _currentIntent = new EnemyIntentInfo
            {
                intentType = resolvedFallback,
                cardId = _nextPlannedCardId,
                plannedCard = plannedCard,
                targetCharacter = hostileTarget,
                plannedMoveTile = requiresMove ? moveTarget : null,
                requiresMove = requiresMove,
                canReachTarget = false,
                estimatedValue = 0,
                isValid = (resolvedFallback != EnemyIntentType.None)
            };
            UpdateIntentHUD();
            return;
        }

        // 5. 도달 가능 시 카드 성격 및 실시간 버프/디버프 반영 예상 수치 계산
        bool hasDamage = cardData.baseValues != null && cardData.baseValues.TryGetValue("damage", out float dmgVal) && dmgVal > 0f;
        bool isAttack = hasDamage || cardData.cardType == "Attack";
        bool hasShield = cardData.baseValues != null && cardData.baseValues.TryGetValue("shield", out float shieldVal) && shieldVal > 0f;

        int estimatedValue = 0;
        if (isAttack)
        {
            DamageFlag simFlags = DamageFlag.Preview;
            if (Character.HasChargeKeyword(cardData) ||
                (controlledCharacter.isJuggernautActive && Character.IsJuggernautChargeEligible(plannedCard)))
            {
                simFlags |= DamageFlag.Charge;
            }
            DamageInfo simInfo = new DamageInfo(controlledCharacter, hostileTarget, plannedCard.GetEffectiveValue("damage"), simFlags);

            // 이동 예정 타일(plannedMoveTile) 기준 CombatFacing 정후면 1.5x 시뮬레이션 (실제 TakeDamage Stage 0과 동일)
            Tile attackOriginTile = (requiresMove && moveTarget != null) ? moveTarget : currentTile;
            if (hostileTarget != null && attackOriginTile != null)
            {
                Vector2Int attackOriginCoord = attackOriginTile.GetCoord();
                Vector2Int targetCoord = hostileTarget.GetGridPosition();
                LookDirection fallbackFacing = controlledCharacter.characterMove != null
                    ? controlledCharacter.characterMove.facingDirection
                    : LookDirection.East;
                LookDirection simCasterFacing = attackOriginCoord != targetCoord
                    ? HexMath.DirectionFromCoords(attackOriginCoord, targetCoord, fallbackFacing)
                    : fallbackFacing;

                CombatFacing.ResolveCardFacingOrigin(
                    cardData,
                    attackOriginCoord,
                    simCasterFacing,
                    targetCoord,
                    out FacingOriginMode facingMode,
                    out Vector2Int resolvedOriginCoord,
                    out LookDirection resolvedTravelDir,
                    plannedCard.GetEffectiveEffectAreaList());

                if (facingMode == FacingOriginMode.TravelDirection)
                {
                    simInfo.SetIncomingTravelDirection(resolvedTravelDir);
                }
                else if (facingMode == FacingOriginMode.OriginCoord)
                {
                    simInfo.SetOriginCoord(resolvedOriginCoord);
                }
                else
                {
                    simInfo.SetOriginCoord(attackOriginCoord);
                }

                CombatFacing.ApplyFacingToDamageInfo(hostileTarget, ref simInfo, out _, out _);
            }

            Character.ApplyCasterAttackPreModifiers(controlledCharacter, hostileTarget, ref simInfo, isReaction: false, consumeFlags: false);

            if (controlledCharacter.eventBus != null)
            {
                CombatEventDispatcher.DispatchBeforeDealDamage(controlledCharacter.eventBus, ref simInfo);
            }
            if (hostileTarget != null)
            {
                hostileTarget.EvaluateDamageImmunityAndBeforeTakeDamage(ref simInfo, suppressTargetEvents: false);
            }
            estimatedValue = Character.ComputeFinalDamage(in simInfo);
        }
        else if (hasShield)
        {
            estimatedValue = Mathf.Max(0, Mathf.RoundToInt(plannedCard.GetEffectiveValue("shield")));
        }

        EnemyIntentType resolvedType;
        if (TryParseIntentTypeOverride(cardData.intentType, out EnemyIntentType overrideType))
        {
            resolvedType = overrideType;
        }
        else if (isAttack)
        {
            resolvedType = requiresMove ? EnemyIntentType.AttackMove : EnemyIntentType.Attack;
        }
        else if (hasShield)
        {
            resolvedType = EnemyIntentType.Defend;
        }
        else if (cardData.parsedTargetType == TargetType.Self ||
                 cardData.parsedTargetType == TargetType.SingleAlly ||
                 cardData.parsedTargetType == TargetType.AllAllies)
        {
            resolvedType = EnemyIntentType.Buff;
        }
        else if (RequiresHostileTarget(cardData) || cardData.parsedTargetType == TargetType.AllEnemies)
        {
            resolvedType = EnemyIntentType.Debuff;
        }
        else
        {
            resolvedType = EnemyIntentType.Special;
        }

        _currentIntent = new EnemyIntentInfo
        {
            intentType = resolvedType,
            cardId = _nextPlannedCardId,
            plannedCard = plannedCard,
            targetCharacter = hostileTarget,
            plannedMoveTile = requiresMove ? moveTarget : null,
            requiresMove = requiresMove,
            canReachTarget = true,
            estimatedValue = estimatedValue,
            isValid = true
        };

        UpdateIntentHUD();
    }

    private static bool RequiresHostileTarget(CardData cardData)
    {
        if (cardData == null) return false;
        TargetType targetType = cardData.parsedTargetType;
        if (targetType == TargetType.AreaSelf)
        {
            bool hasDamage = cardData.baseValues != null
                && cardData.baseValues.TryGetValue("damage", out float dmg)
                && dmg > 0f;
            return hasDamage || string.Equals(cardData.cardType, "Attack", StringComparison.OrdinalIgnoreCase);
        }

        return targetType == TargetType.SingleEnemy
            || targetType == TargetType.MultiEnemy
            || targetType == TargetType.Directional
            || targetType == TargetType.RandomEnemy
            || targetType == TargetType.AreaGround;
    }

    /// <summary>
    /// 가용 스태미나 풀(이동 비용 + 카드 시전 코스트 통합 예산)을 기준으로
    /// 이동 목표 타일과 카드 시전 가능 여부를 계산합니다.
    /// RefreshIntentState와 ExecutePlannedAction이 이 단일 헬퍼를 공유해 예고와 실행을 100% 일치시킵니다.
    /// </summary>
    private void PlanMoveAndCastDecision(
        Card plannedCard,
        float availableStamina,
        Character hostileTarget,
        GameMap gameMap,
        Tile currentTile,
        out Tile moveTarget,
        out bool canPlayCardAfterMove,
        out bool canReachTarget)
    {
        moveTarget = null;
        canPlayCardAfterMove = false;
        canReachTarget = true;

        if (plannedCard == null || plannedCard.cardData == null || controlledCharacter == null)
        {
            canReachTarget = false;
            return;
        }

        CardData cardData = plannedCard.cardData;
        bool requiresHostile = RequiresHostileTarget(cardData);
        bool canAffordCardAtStart = plannedCard.CanPlayWithStamina(controlledCharacter, availableStamina);
        int cardCost = Mathf.Max(0, plannedCard.currentCost);
        int castMoveBudget = canAffordCardAtStart
            ? controlledCharacter.GetAffordableMoveTilesForStamina(Mathf.Max(0f, availableStamina - cardCost))
            : 0;
        int moveOnlyBudget = controlledCharacter.GetAffordableMoveTilesForStamina(availableStamina);

        if (requiresHostile)
        {
            if (hostileTarget == null || gameMap == null || currentTile == null)
            {
                canPlayCardAfterMove = canAffordCardAtStart;
                canReachTarget = hostileTarget != null && IsHostileInCardRangeAndLoS(plannedCard, currentTile, hostileTarget, gameMap);
                return;
            }

            Tile optimalDest = AIPositionPlanner.PlanOptimalPosition(controlledCharacter, hostileTarget, plannedCard, gameMap);
            if (optimalDest == null)
            {
                canPlayCardAfterMove = false;
                canReachTarget = false;
                return;
            }

            // 1. 이미 현재 타일에서 사거리/LoS를 만족하는 경우 (이동 불필요)
            if (optimalDest == currentTile)
            {
                moveTarget = currentTile;
                canPlayCardAfterMove = canAffordCardAtStart;
                canReachTarget = IsHostileInCardRangeAndLoS(plannedCard, currentTile, hostileTarget, gameMap);
                return;
            }

            // 2. 카드 코스트를 남긴 잔여 스태미나 예산(castMoveBudget)으로 사거리 진입이 가능한지 선검사
            if (canAffordCardAtStart && castMoveBudget > 0)
            {
                Tile castCandidate = AIPositionPlanner.GetClampedMoveTarget(
                    controlledCharacter, optimalDest, gameMap, castMoveBudget, consumeCache: false);
                if (castCandidate != null && IsHostileInCardRangeAndLoS(plannedCard, castCandidate, hostileTarget, gameMap))
                {
                    moveTarget = castCandidate;
                    canPlayCardAfterMove = true;
                    canReachTarget = true;
                    return;
                }
            }

            // 3. 이동+시전 동시 불가 시 전체 가용 스태미나(moveOnlyBudget)로 최대한 접근하는 MoveOnly 폴백
            moveTarget = moveOnlyBudget > 0
                ? AIPositionPlanner.GetClampedMoveTarget(controlledCharacter, optimalDest, gameMap, moveOnlyBudget, consumeCache: true)
                : currentTile;
            canPlayCardAfterMove = false;
            canReachTarget = false;
            return;
        }

        // Self / AllAllies 등 적대 대상 불필요 카드
        canReachTarget = true;
        if (_nextAdvanceBeforeCast && hostileTarget != null && gameMap != null && currentTile != null)
        {
            Tile approachDest = AIPositionPlanner.PlanApproachPosition(controlledCharacter, hostileTarget, gameMap, desiredMinDistance: 1);
            if (approachDest != null && approachDest != currentTile)
            {
                if (canAffordCardAtStart)
                {
                    moveTarget = castMoveBudget > 0
                        ? AIPositionPlanner.GetClampedMoveTarget(controlledCharacter, approachDest, gameMap, castMoveBudget, consumeCache: true)
                        : currentTile;
                    canPlayCardAfterMove = true;
                }
                else
                {
                    moveTarget = moveOnlyBudget > 0
                        ? AIPositionPlanner.GetClampedMoveTarget(controlledCharacter, approachDest, gameMap, moveOnlyBudget, consumeCache: true)
                        : currentTile;
                    canPlayCardAfterMove = false;
                }
                return;
            }
        }

        moveTarget = currentTile;
        canPlayCardAfterMove = canAffordCardAtStart;
    }

    private bool IsHostileInCardRangeAndLoS(Card plannedCard, Tile originTile, Character hostileTarget, GameMap gameMap)
    {
        if (plannedCard == null || plannedCard.cardData == null || originTile == null || hostileTarget == null)
        {
            return false;
        }

        Tile hostileTile = (hostileTarget.characterMove != null) ? hostileTarget.characterMove.GetCurrentTile() : null;
        if (hostileTile == null)
        {
            return false;
        }

        if (gameMap != null)
        {
            return gameMap.CanCardHitTargetFromTile(originTile, hostileTile, plannedCard, controlledCharacter);
        }

        int dist = Tile.GetDistance(originTile, hostileTile);
        return dist >= plannedCard.GetEffectiveMinDistance() && dist <= plannedCard.GetEffectiveMaxDistance();
    }

    private static bool TryParseIntentTypeOverride(string intentTypeStr, out EnemyIntentType intentType)
    {
        intentType = EnemyIntentType.None;
        if (string.IsNullOrWhiteSpace(intentTypeStr)) return false;

        if (Enum.TryParse(intentTypeStr.Trim(), true, out EnemyIntentType parsed) && parsed != EnemyIntentType.None)
        {
            intentType = parsed;
            return true;
        }

        return false;
    }

    private GameMap ResolveGameMap()
    {
        if (RunManager.instance != null && RunManager.instance.currentStage != null && RunManager.instance.currentStage.currentGameMap != null)
        {
            return RunManager.instance.currentStage.currentGameMap;
        }

        if (GameMap.current != null)
        {
            return GameMap.current;
        }

        Tile currentTile = (controlledCharacter != null && controlledCharacter.characterMove != null)
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;
        return currentTile != null ? currentTile.ownerMap : null;
    }

    /// <summary>
    /// 도발(isTaunt) 보유 적대 유닛을 최우선으로, 없을 시 최단 육각 거리 적대 유닛을 반환합니다.
    /// </summary>
    public Character FindPriorityHostile()
    {
        return FindClosestHostile();
    }

    private Character FindClosestHostile()
    {
        if (controlledCharacter == null) return null;

        Character bestTaunt = null;
        int minTauntDist = int.MaxValue;
        Character bestNormal = null;
        int minNormalDist = int.MaxValue;

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            IReadOnlyList<ICharacterController> all = RunManager.instance.battleManager.GetAllCombatants();
            for (int i = 0; i < all.Count; i++)
            {
                ICharacterController controller = all[i];
                if (controller == null || controller.controlledCharacter == null) continue;

                Character target = controller.controlledCharacter;
                if (!controlledCharacter.IsHostileTo(target)) continue;

                int dist = GetDistance(controlledCharacter, target);
                if (target.isTaunt)
                {
                    if (dist < minTauntDist)
                    {
                        minTauntDist = dist;
                        bestTaunt = target;
                    }
                }
                else if (dist < minNormalDist)
                {
                    minNormalDist = dist;
                    bestNormal = target;
                }
            }

            return bestTaunt != null ? bestTaunt : bestNormal;
        }

        // RunManager가 없는 단위 테스트 환경 폴백: GameMap 점유 캐릭터에서 적대 대상 탐색
        GameMap gameMap = ResolveGameMap();
        if (gameMap != null)
        {
            List<List<Tile>> tileMap = gameMap.GetTileMap();
            if (tileMap != null)
            {
                for (int c = 0; c < tileMap.Count; c++)
                {
                    List<Tile> col = tileMap[c];
                    if (col == null) continue;
                    for (int r = 0; r < col.Count; r++)
                    {
                        Tile tile = col[r];
                        if (tile == null || tile.occupyingCharacter == null) continue;
                        Character candidate = tile.occupyingCharacter;
                        if (!controlledCharacter.IsHostileTo(candidate)) continue;

                        int dist = GetDistance(controlledCharacter, candidate);
                        if (candidate.isTaunt)
                        {
                            if (dist < minTauntDist)
                            {
                                minTauntDist = dist;
                                bestTaunt = candidate;
                            }
                        }
                        else if (dist < minNormalDist)
                        {
                            minNormalDist = dist;
                            bestNormal = candidate;
                        }
                    }
                }
                return bestTaunt != null ? bestTaunt : bestNormal;
            }
        }

        return null;
    }

    private int GetDistance(Character c1, Character c2)
    {
        if (c1 == null || c2 == null || c1.characterMove == null || c2.characterMove == null) return int.MaxValue;
        return Tile.GetDistance(c1.characterMove.GetCurrentTile(), c2.characterMove.GetCurrentTile());
    }

    private void UpdateIntentHUD()
    {
        // HUD 및 타임라인 등 구독자 동기화 (World -> UI 역참조 없이 Character 모델 이벤트로 전달)
        if (controlledCharacter != null)
        {
            controlledCharacter.UpdateIntent(in _currentIntent);
        }
        OnIntentChanged?.Invoke(_currentIntent);
    }
}
