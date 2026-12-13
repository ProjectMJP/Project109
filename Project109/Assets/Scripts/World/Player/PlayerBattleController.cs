using CardTypes;
using EventStructs;
using GameItem.Types;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerControlState
{
    Normal,
    Move,
    TargetSelection
}

/// <summary>
/// 전투 일반(카드) 모드에서 플레이어 시선 록온 상태를 표현하는 불변 스냅샷입니다.
/// </summary>
public readonly struct FacingLockState
{
    public readonly bool IsLocked;
    public readonly Character LockedCharacter;
    public readonly Tile LockedTile;
    public readonly bool IsHoveredForUnlock;

    public FacingLockState(bool isLocked, Character lockedCharacter, Tile lockedTile, bool isHoveredForUnlock)
    {
        IsLocked = isLocked;
        LockedCharacter = lockedCharacter;
        LockedTile = lockedTile;
        IsHoveredForUnlock = isHoveredForUnlock;
    }

    public Tile ResolvedTile =>
        LockedCharacter != null && LockedCharacter.characterMove != null
            ? LockedCharacter.characterMove.GetCurrentTile()
            : LockedTile;

    public bool EqualsState(FacingLockState other)
    {
        return IsLocked == other.IsLocked &&
               ReferenceEquals(LockedCharacter, other.LockedCharacter) &&
               ReferenceEquals(LockedTile, other.LockedTile) &&
               IsHoveredForUnlock == other.IsHoveredForUnlock;
    }
}

/// <summary>
/// 전투 중 플레이어 캐릭터의 턴을 제어하는 컨트롤러.
/// 전투 시작 ~ 전투 종료까지 유지된다.
/// </summary>
public class PlayerBattleController : ICharacterController, IOnBattleEnd, System.IDisposable
{
    /// <summary>
    /// 플레이어 턴 활성 상태가 변경되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<bool> OnTurnActiveChanged;

    /// <summary>
    /// 전투 UI에 손패 모드로의 전환을 요청할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnHandModeRequested;

    /// <summary>
    /// 전투 UI에 이동 모드로의 전환을 요청할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnMoveModeRequested;

    /// <summary>
    /// 단축키 등으로 전투 UI 모드 토글을 요청할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnToggleModeRequested;

    /// <summary>
    /// 이동력 스탯 UI 갱신이 필요할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnMoveStatsRefreshRequested;

    /// <summary>
    /// 턴 행동 버튼(턴 종료/모드 전환 등) 활성 상태 갱신이 필요할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnActionInteractableRefreshRequested;

    /// <summary>
    /// 손패 카드의 사용 가능 여부 표시 갱신이 필요할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnCardPlayabilityRefreshRequested;

    /// <summary>
    /// 카드 시전 시도가 사전 조건 또는 사거리 검증에서 거부되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<Card, CardPlayFailReason, string> OnCardPlayRejected;

    /// <summary>
    /// 카드 타깃팅 모드 진입 또는 해제 시 현재 타깃팅 중인 카드를 발행하는 이벤트입니다. (해제 시 null)
    /// </summary>
    public event System.Action<Card> OnTargetingStateChanged;

    /// <summary>
    /// 키보드 단축키(1~9)로 손패 카드가 선택되거나 선택 해제되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<Card> OnKeyboardSelectedCardChanged;

    /// <summary>
    /// 일반(카드) 모드에서 시선 록온 대상 또는 호버 해제 암시 상태가 변경되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<FacingLockState> OnFacingLockStateChanged;

    public const int TargetingZoomMinSingleRange = 2;
    public const float TargetingZoomMultiplierMidSingle = 1.16f;
    public const float TargetingZoomMultiplierDefaultArea = 1.18f;
    public const float TargetingZoomMultiplierLongSingle = 1.25f;
    public const float TargetingZoomMultiplierWideOrLongArea = 1.28f;

    private Card _lastNotifiedTargetingCard;
    private Card _keyboardSelectedCard;
    private bool _isTargetingZoomActive;

    private Character _lockedFacingCharacter;
    private Tile _lockedFacingTile;
    private bool _hasLockedFacingCharacter;
    private bool _hasLockedFacingTile;
    private bool _isHoveringLockedFacingTarget;
    private FacingLockState _lastNotifiedFacingLockState;

    /// <summary>
    /// 현재 시선 록온 상태인지 여부입니다.
    /// </summary>
    public bool IsFacingLocked =>
        (_lockedFacingCharacter != null && !_lockedFacingCharacter.isDead) ||
        _lockedFacingTile != null;

    /// <summary>
    /// 현재 시선이 록온된 캐릭터입니다. 타일 록온 또는 록 오프 상태이면 null입니다.
    /// </summary>
    public Character LockedFacingCharacter =>
        (_lockedFacingCharacter != null && !_lockedFacingCharacter.isDead) ? _lockedFacingCharacter : null;

    /// <summary>
    /// 현재 시선이 록온된 타일입니다. 캐릭터 록온 또는 록 오프 상태이면 null입니다.
    /// </summary>
    public Tile LockedFacingTile => _lockedFacingTile;

    /// <summary>
    /// 현재 마우스 커서가 록온된 대상 위에 올라가 있어 재클릭 해제 암시 상태인지 여부입니다.
    /// </summary>
    public bool IsHoveringLockedFacingTarget => _isHoveringLockedFacingTarget && IsFacingLocked;

    /// <summary>
    /// 현재 시선 록온 상태 스냅샷을 반환합니다.
    /// </summary>
    public FacingLockState CurrentFacingLockState
    {
        get
        {
            Character lockedChar = LockedFacingCharacter;
            Tile lockedTile = lockedChar == null ? _lockedFacingTile : null;
            bool isLocked = lockedChar != null || lockedTile != null;
            bool showIndicator = isLocked && (controlState == PlayerControlState.Normal || controlState == PlayerControlState.Move);
            return new FacingLockState(showIndicator, showIndicator ? lockedChar : null, showIndicator ? lockedTile : null, showIndicator && _isHoveringLockedFacingTarget);
        }
    }

    /// <summary>
    /// 카드 타깃팅 유형과 사거리/광역 범위에 따라 시야 확보용 자동 줌아웃 필요 여부와 배율을 계산합니다.
    /// </summary>
    public static bool ShouldZoomOutForTargeting(Card card, out float zoomMultiplier)
    {
        if (card == null || card.cardData == null)
        {
            zoomMultiplier = 1f;
            return false;
        }

        TargetType targetType = card.cardData.parsedTargetType;
        int maxRange = card.cardData.targetMaxDistance;
        IReadOnlyList<EffectArea> effectiveAreas = card.GetEffectiveEffectAreaList();
        bool hasAoE = effectiveAreas != null && effectiveAreas.Count > 0;

        switch (targetType)
        {
            case TargetType.AreaGround:
            case TargetType.MultiEnemy:
                zoomMultiplier = (hasAoE || maxRange >= 4)
                    ? TargetingZoomMultiplierWideOrLongArea
                    : TargetingZoomMultiplierDefaultArea;
                return true;

            case TargetType.SingleEnemy:
            case TargetType.SingleAlly:
                if (hasAoE)
                {
                    zoomMultiplier = maxRange >= 4
                        ? TargetingZoomMultiplierWideOrLongArea
                        : TargetingZoomMultiplierDefaultArea;
                    return true;
                }

                if (maxRange >= 4)
                {
                    zoomMultiplier = TargetingZoomMultiplierLongSingle;
                    return true;
                }

                if (maxRange >= TargetingZoomMinSingleRange)
                {
                    zoomMultiplier = TargetingZoomMultiplierMidSingle;
                    return true;
                }

                zoomMultiplier = 1f;
                return false;

            default:
                if (hasAoE || maxRange >= TargetingZoomMinSingleRange)
                {
                    zoomMultiplier = TargetingZoomMultiplierDefaultArea;
                    return true;
                }

                zoomMultiplier = 1f;
                return false;
        }
    }

    /// <summary>
    /// 현재 타깃팅 선택 중인 카드 인스턴스를 반환합니다. 타깃팅 중이 아니면 null입니다.
    /// </summary>
    public Card ActiveTargetingCard => controlState == PlayerControlState.TargetSelection ? activeCardForTargeting : null;

    /// <summary>
    /// 현재 키보드 단축키로 1차 선택된 손패 카드를 반환합니다.
    /// </summary>
    public Card KeyboardSelectedCard => _keyboardSelectedCard;

    public void Dispose()
    {
        OnBattleEnd();
        OnCardPlayRejected = null;
        OnTargetingStateChanged = null;
        OnKeyboardSelectedCardChanged = null;
        OnFacingLockStateChanged = null;
    }

    private void SetKeyboardSelectedCard(Card card)
    {
        if (ReferenceEquals(_keyboardSelectedCard, card))
        {
            return;
        }

        _keyboardSelectedCard = card;
        OnKeyboardSelectedCardChanged?.Invoke(_keyboardSelectedCard);
    }

    private void NotifyTargetingStateChanged(Card targetingCard)
    {
        UpdateTargetingCameraZoom(targetingCard);

        if (ReferenceEquals(_lastNotifiedTargetingCard, targetingCard))
        {
            return;
        }

        _lastNotifiedTargetingCard = targetingCard;
        OnTargetingStateChanged?.Invoke(targetingCard);
    }

    private void UpdateTargetingCameraZoom(Card targetingCard)
    {
        if (targetingCard != null && ShouldZoomOutForTargeting(targetingCard, out float zoomMultiplier))
        {
            _isTargetingZoomActive = true;
            bool handledViaInput = PlayerInputController.HasInstance &&
                                   PlayerInputController.instance.RequestCameraZoomMultiplier(zoomMultiplier);
            if (!handledViaInput && CameraController.instance != null)
            {
                CameraController.instance.SetZoomMultiplier(zoomMultiplier);
            }
        }
        else
        {
            ResetTargetingCameraZoomIfActive();
        }
    }

    private void ResetTargetingCameraZoomIfActive()
    {
        if (!_isTargetingZoomActive)
        {
            return;
        }

        _isTargetingZoomActive = false;
        bool handledViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraZoomReset();
        if (!handledViaInput && CameraController.instance != null)
        {
            CameraController.instance.ResetZoom();
        }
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

    /// <summary>
    /// PlayerInputController가 살아있는 경우에만 전투 입력 이벤트 구독을 안전하게 해제합니다.
    /// </summary>
    private void UnsubscribeInputEvents()
    {
        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnTouchClickEvent -= HandleGlobalClick;
            PlayerInputController.instance.OnPointerHoverEvent -= HandlePointerHover;
            PlayerInputController.instance.OnPointerHoverExitEvent -= HandlePointerHoverExit;
            PlayerInputController.instance.OnCancelEvent -= HandleCancelInput;
            PlayerInputController.instance.OnCardHotkeyEvent -= HandleCardHotkey;
            PlayerInputController.instance.OnEndTurnHotkeyEvent -= HandleEndTurnHotkey;
            PlayerInputController.instance.OnToggleMoveModeHotkeyEvent -= HandleToggleMoveModeHotkey;
        }
    }

    #region ICharacterController

    private Character _controlledCharacter;
    public Character controlledCharacter => _controlledCharacter;

    #endregion

    // 현재 플레이어 조작 상태
    public PlayerControlState controlState { get; private set; } = PlayerControlState.Normal;
    private Card activeCardForTargeting;
    private readonly List<Character> _multiSelectedTargets = new List<Character>();
    public List<Character> MultiSelectedTargets => _multiSelectedTargets;
    private int _moveRequestToken = 0;

    #region Targeting Strategies

    private static readonly Dictionary<TargetType, ITargetingStrategy> _strategies = new()
    {
        { TargetType.Self, new SelfTargetingStrategy() },
        { TargetType.AllEnemies, new AllEnemiesTargetingStrategy() },
        { TargetType.AreaSelf, new AreaSelfTargetingStrategy() },
        { TargetType.RandomEnemy, new RandomEnemyTargetingStrategy() },
        { TargetType.SingleEnemy, new SingleEnemyTargetingStrategy() },
        { TargetType.AreaGround, new AreaGroundTargetingStrategy() },
        { TargetType.MultiEnemy, new MultiEnemyTargetingStrategy() },
        { TargetType.Directional, new DirectionalTargetingStrategy() },
        { TargetType.SingleAlly, new SingleAllyTargetingStrategy() },
        { TargetType.AllAllies, new AllAlliesTargetingStrategy() }
    };

    public ITargetingStrategy GetTargetingStrategy(TargetType type)
    {
        return _strategies.TryGetValue(type, out var strategy) ? strategy : _strategies[TargetType.Self];
    }

    #endregion

    #region References

    private readonly Player player;

    private readonly PlayerBattleMove playerMove;

    private readonly BattleTargetQuery _targetQuery;
    private readonly BattleWorldPicker _worldPicker;
    private readonly BattleTargetingPreviewer _targetingPreviewer;

    public BattleTargetQuery TargetQuery => _targetQuery;
    public BattleWorldPicker WorldPicker => _worldPicker;
    public BattleTargetingPreviewer TargetingPreviewer => _targetingPreviewer;
    public PlayerBattleMove PlayerMove => playerMove;

    #endregion

    #region Battle Deck (전투 중 카드 덱 관리)

    public BattleDeck battleDeck => player != null ? player.battleDeck : null;

    #endregion

    public PlayerBattleController(Player player)
    {
        this.player = player;
        this._controlledCharacter = player != null ? player.character : null;
        this._targetQuery = new BattleTargetQuery(this._controlledCharacter);
        this._worldPicker = new BattleWorldPicker(this._targetQuery);
        this._targetingPreviewer = new BattleTargetingPreviewer(this._controlledCharacter, this._targetQuery, this._multiSelectedTargets);

        // PlayerBattleMove 초기화
        if (this._controlledCharacter != null)
        {
            CharacterMove charMove = this._controlledCharacter.characterMove;
            if (charMove != null)
            {
                playerMove = new PlayerBattleMove(charMove);
            }
            else
            {
                Debug.LogWarning("PlayerBattleController: CharacterMove 또는 InputController가 없습니다.");
            }
        }
    }

    public void OnBattleStart()
    {
        if (player != null)
        {
            player.InitBattleDeck();
        }

        if (UIManager.instance != null)
        {
            BattleManager battleManager = RunManager.instance != null ? RunManager.instance.battleManager : null;
            UIManager.instance.OpenBattleHUD(player, this, battleManager);
        }

        if (_controlledCharacter != null)
        {
            _controlledCharacter.eventBus.Add<IOnBattleEnd>(this);
            _controlledCharacter.OnCharacterStateChanged -= HandleControlledCharacterStateChanged;
            _controlledCharacter.OnCharacterStateChanged += HandleControlledCharacterStateChanged;
            _controlledCharacter.OnCharacterMoveRangeChanged -= HandleControlledCharacterMoveRangeChanged;
            _controlledCharacter.OnCharacterMoveRangeChanged += HandleControlledCharacterMoveRangeChanged;
            if (_controlledCharacter.effectManager != null)
            {
                _controlledCharacter.effectManager.OnEffectAdded -= HandleControlledCharacterEffectChanged;
                _controlledCharacter.effectManager.OnEffectAdded += HandleControlledCharacterEffectChanged;
                _controlledCharacter.effectManager.OnEffectRemoved -= HandleControlledCharacterEffectChanged;
                _controlledCharacter.effectManager.OnEffectRemoved += HandleControlledCharacterEffectChanged;
            }
        }

        ActionQueueManager.OnGlobalBusyStateChanged -= HandleActionQueueBusyChanged;
        ActionQueueManager.OnGlobalBusyStateChanged += HandleActionQueueBusyChanged;
    }

    public void OnBattleEnd()
    {
        CancelCurrentState();
        if (GameMap.current != null)
        {
            GameMap.current.IsHoverExternallyControlled = false;
        }
        _targetingPreviewer.ClearTargetingHighlights();
        _moveRequestToken++;
        if (playerMove != null)
        {
            playerMove.ClearCanMoveTiles();
        }
        controlState = PlayerControlState.Normal;
        ClearFacingLock();
        _targetingPreviewer.ResetHoverCache();
        bonusDrawThisTurn = 0;
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        ResetTargetingCameraZoomIfActive();

        UnsubscribeInputEvents();
        ActionQueueManager.OnGlobalBusyStateChanged -= HandleActionQueueBusyChanged;

        if (_controlledCharacter != null)
        {
            _controlledCharacter.eventBus.Remove<IOnBattleEnd>(this);
            _controlledCharacter.OnCharacterStateChanged -= HandleControlledCharacterStateChanged;
            _controlledCharacter.OnCharacterMoveRangeChanged -= HandleControlledCharacterMoveRangeChanged;
            if (_controlledCharacter.effectManager != null)
            {
                _controlledCharacter.effectManager.OnEffectAdded -= HandleControlledCharacterEffectChanged;
                _controlledCharacter.effectManager.OnEffectRemoved -= HandleControlledCharacterEffectChanged;
            }
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.CloseBattleHUD();
        }

        if (player != null)
        {
            player.DisposeBattleDeck(suppressEvents: true);
        }
    }

    /// <summary>
    /// 이번 턴에만 임시로 적용되는 드로우 보너스/패널티 (버프, 유물 등이 설정 가능)
    /// </summary>
    public int bonusDrawThisTurn { get; set; } = 0;

    /// <summary>
    /// 이번 턴 드로우 보너스/패널티를 가산합니다.
    /// </summary>
    public void AddBonusDrawThisTurn(int count)
    {
        bonusDrawThisTurn += count;
    }

    /// <summary>
    /// 이번 턴에 드로우할 카드 장수를 계산하여 반환합니다.
    /// (PlayerStat의 BaseDrawCount 기본값 + 이번 턴 임시 보너스 합산)
    /// </summary>
    public int GetTurnDrawCount()
    {
        int baseCount = (player != null && player.playerStat != null) ? player.playerStat.BaseDrawCount : 5;
        return Mathf.Max(0, baseCount + bonusDrawThisTurn);
    }

    public void OnTurnStart()
    {
        _moveRequestToken++;

        // 1. 이벤트 버스 — 등록된 IOnTurnStart들 호출 (버프, 유물 등에서 AddBonusDrawThisTurn 호출 가능)
        CombatEventDispatcher.DispatchTurnStart(controlledCharacter.eventBus);

        // 기절(Stun) 등 턴 시작 이벤트로 턴이 즉시 종료되었다면 드로우를 진행하지 않고 중단
        if (RunManager.instance != null && RunManager.instance.battleManager != null
            && !ReferenceEquals(RunManager.instance.battleManager.currentTurnController, this))
        {
            OnTurnActiveChanged?.Invoke(false);
            return;
        }

        // 2. 카드 드로우 (BattleDeck.OnHandChanged를 통해 BattleHandPanel 자동 갱신)
        battleDeck.DrawCards(GetTurnDrawCount());

        // 3. 이번 턴 보정치 리셋 (다음 턴에는 기본값으로 자동 원복)
        bonusDrawThisTurn = 0;

        // 4. 전역 클릭, 취소 및 전투 단축키 이벤트 구독
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.OnTouchClickEvent -= HandleGlobalClick;
            PlayerInputController.instance.OnTouchClickEvent += HandleGlobalClick;
            PlayerInputController.instance.OnPointerHoverEvent -= HandlePointerHover;
            PlayerInputController.instance.OnPointerHoverEvent += HandlePointerHover;
            PlayerInputController.instance.OnPointerHoverExitEvent -= HandlePointerHoverExit;
            PlayerInputController.instance.OnPointerHoverExitEvent += HandlePointerHoverExit;
            PlayerInputController.instance.OnCancelEvent -= HandleCancelInput;
            PlayerInputController.instance.OnCancelEvent += HandleCancelInput;
            PlayerInputController.instance.OnCardHotkeyEvent -= HandleCardHotkey;
            PlayerInputController.instance.OnCardHotkeyEvent += HandleCardHotkey;
            PlayerInputController.instance.OnEndTurnHotkeyEvent -= HandleEndTurnHotkey;
            PlayerInputController.instance.OnEndTurnHotkeyEvent += HandleEndTurnHotkey;
            PlayerInputController.instance.OnToggleMoveModeHotkeyEvent -= HandleToggleMoveModeHotkey;
            PlayerInputController.instance.OnToggleMoveModeHotkeyEvent += HandleToggleMoveModeHotkey;
        }
        if (playerMove != null)
        {
            playerMove.ClearCanMoveTiles();
        }
        controlState = PlayerControlState.Normal;
        ClearFacingLock();
        _targetingPreviewer.ResetHoverCache();
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        OnHandModeRequested?.Invoke();
        OnTurnActiveChanged?.Invoke(true);
        OnMoveStatsRefreshRequested?.Invoke();
    }

    /// <summary>
    /// 현재 전투 상태 및 턴 소유자가 이 플레이어 컨트롤러인지 반환합니다.
    /// </summary>
    public bool IsPlayerTurnActive()
    {
        if (RunManager.instance == null || RunManager.instance.battleManager == null)
        {
            return false;
        }

        BattleManager battleManager = RunManager.instance.battleManager;
        return battleManager.battleState == BattleState.TurnInProgress &&
               ReferenceEquals(battleManager.currentTurnController, this);
    }

    /// <summary>
    /// 현재 플레이어가 이동모드 전환 또는 턴 종료 등 턴 내 조작을 수행할 수 있는 상태인지 반환합니다.
    /// </summary>
    public bool CanPerformPlayerTurnAction()
    {
        if (controlledCharacter == null || controlledCharacter.isDead)
        {
            return false;
        }

        if (controlledCharacter.currentState != CharacterState.Idle)
        {
            return false;
        }

        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy)
        {
            return false;
        }

        return IsPlayerTurnActive();
    }

    /// <summary>
    /// 현재 플레이어가 이동 모드로 진입하거나 이동 모드를 유지할 수 있는지 판정합니다.
    /// (턴 행동 가능, 잔여 이동력 > 0, 속박/고정 아님, 실제 이동 가능한 인접 타일 1개 이상 존재)
    /// </summary>
    public bool CanEnterMoveMode()
    {
        if (!CanPerformPlayerTurnAction() || playerMove == null)
        {
            return false;
        }

        if (controlledCharacter.curMoveRange <= 0 ||
            controlledCharacter.IsRooted() ||
            controlledCharacter.IsAnchored())
        {
            return false;
        }

        return playerMove.HasReachableTile();
    }

    private void HandleControlledCharacterStateChanged(Character character, CharacterState state)
    {
        OnActionInteractableRefreshRequested?.Invoke();
    }

    private void HandleControlledCharacterMoveRangeChanged(Character character)
    {
        RefreshMoveAvailabilityAndAutoExitIfNeeded();
    }

    private void HandleControlledCharacterEffectChanged(Effect effect)
    {
        RefreshMoveAvailabilityAndAutoExitIfNeeded();
    }

    private void RefreshMoveAvailabilityAndAutoExitIfNeeded()
    {
        OnMoveStatsRefreshRequested?.Invoke();

        if (controlState == PlayerControlState.Move &&
            controlledCharacter != null &&
            controlledCharacter.currentState == CharacterState.Idle &&
            !CanEnterMoveMode())
        {
            if (playerMove != null)
            {
                playerMove.ClearCanMoveTiles();
            }
            controlState = PlayerControlState.Normal;
            NotifyFacingLockStateChanged();
            OnHandModeRequested?.Invoke();
            OnCardPlayabilityRefreshRequested?.Invoke();
        }

        OnActionInteractableRefreshRequested?.Invoke();
    }

    private void HandleActionQueueBusyChanged(bool isBusy)
    {
        OnActionInteractableRefreshRequested?.Invoke();
    }

    public void OnTurnEnd()
    {
        _moveRequestToken++;

        // 1. 이벤트 버스 — 등록된 IOnTurnEnd들 호출
        CombatEventDispatcher.DispatchTurnEnd(controlledCharacter.eventBus);

        // 2. 손패 → 묘지 이동 (BattleDeck.OnHandChanged를 통해 BattleHandPanel 자동 갱신)
        battleDeck.DiscardHand();

        // 3. 이동 비활성화 및 칸 정리
        if (playerMove != null)
        {
            playerMove.ClearCanMoveTiles();
        }

        // 4. 이벤트 구독 해제
        UnsubscribeInputEvents();
        if (controlState == PlayerControlState.TargetSelection)
        {
            _multiSelectedTargets.Clear();
            activeCardForTargeting = null;
            if (GameMap.current != null)
            {
                GameMap.current.IsHoverExternallyControlled = false;
            }
            if (UIManager.instance != null)
            {
                UIManager.instance.ClearEffectAreaTiles();
            }
            else if (GameMap.current != null)
            {
                GameMap.current.ClearCardRange();
            }
        }
        controlState = PlayerControlState.Normal;
        ClearFacingLock();
        _targetingPreviewer.ResetHoverCache();
        bonusDrawThisTurn = 0;

        _targetingPreviewer.ClearTargetingHighlights();
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        ResetTargetingCameraZoomIfActive();

        OnTurnActiveChanged?.Invoke(false);
    }

    /// <summary>
    /// 플레이어의 턴 종료를 요청합니다.
    /// </summary>
    public void RequestEndTurn()
    {
        if (!CanPerformPlayerTurnAction())
        {
            Debug.LogWarning("[PlayerBattleController] 현재 플레이어가 턴을 종료할 수 있는 상태가 아닙니다.");
            return;
        }

        _moveRequestToken++;

        if (controlState == PlayerControlState.TargetSelection)
        {
            _multiSelectedTargets.Clear();
            activeCardForTargeting = null;
            if (GameMap.current != null)
            {
                GameMap.current.IsHoverExternallyControlled = false;
            }
            if (UIManager.instance != null)
            {
                UIManager.instance.ClearEffectAreaTiles();
            }
            else if (GameMap.current != null)
            {
                GameMap.current.ClearCardRange();
            }
            _targetingPreviewer.ClearTargetingHighlights();
            NotifyTargetingStateChanged(null);
        }

        // 턴 종료 요청 즉시 이동 가능 타일 인디케이터 및 상태 정리, UI 버튼 비활성화 (반응성 및 중복 클릭 방지)
        SetKeyboardSelectedCard(null);
        if (playerMove != null)
        {
            playerMove.ClearCanMoveTiles();
        }
        controlState = PlayerControlState.Normal;
        ClearFacingLock();

        OnTurnActiveChanged?.Invoke(false);

        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            RunManager.instance.battleManager.EndTurn(this);
        }
    }

    #region Card Operations

    /// <summary>
    /// 카드를 실제로 사용하는 파이프라인
    /// </summary>
    public void UseCard(Card card, List<Character> targets, Vector2Int targetPosition)
    {
        _targetingPreviewer.ClearDamagePreviews();
        SetKeyboardSelectedCard(null);
        // 즉시 실행하지 않고 액션 큐에 위임
        CardPlayAction playAction = new CardPlayAction(controlledCharacter, card, targets, targetPosition);
        ActionQueueManager.Instance.EnqueueAction(playAction);
    }

    /// <summary>
    /// 카드 시전 시도 (사전 유효성 검사 후 지정형 카드는 타겟팅 모드로 진입, 비지정형은 즉시 시전)
    /// </summary>
    public void TryUseCard(Card card)
    {
        if (card == null) return;

        // 0. 플레이어 턴 여부 검사
        if (RunManager.instance != null &&
            RunManager.instance.battleManager != null &&
            RunManager.instance.battleManager.currentTurnController != null &&
            !ReferenceEquals(RunManager.instance.battleManager.currentTurnController, this))
        {
            Debug.LogWarning("[PlayerBattleController] 현재 플레이어의 턴이 아니므로 카드를 사용할 수 없습니다.");
            OnCardPlayRejected?.Invoke(card, CardPlayFailReason.NotPlayerTurn, "현재 플레이어의 턴이 아닙니다.");
            return;
        }

        if (controlledCharacter == null || controlledCharacter.currentState != CharacterState.Idle)
        {
            Debug.LogWarning("[PlayerBattleController] 캐릭터가 대기(Idle) 상태가 아니므로 카드를 사용할 수 없습니다.");
            OnCardPlayRejected?.Invoke(card, CardPlayFailReason.CharacterBusy, "현재 행동 중입니다.");
            return;
        }

        // 1. 액션 큐 실행 중 조작 방지 잠금
        if (ActionQueueManager.Instance.IsBusy)
        {
            Debug.LogWarning("[PlayerBattleController] 이전 행동을 수행 중입니다. 카드 사용이 무시됩니다.");
            OnCardPlayRejected?.Invoke(card, CardPlayFailReason.CharacterBusy, "현재 행동 중입니다.");
            return;
        }

        // 2. 실시간 다중 비용 및 시전 가능 조건 검사
        if (!card.TryCheckPlayable(controlledCharacter, out CardPlayFailReason failReason, out string failMsg))
        {
            Debug.LogWarning($"[PlayerBattleController] 시전 요구조건이 충족되지 않아 '{card.cardName}' 카드를 사용할 수 없습니다.");
            OnCardPlayRejected?.Invoke(card, failReason, failMsg);
            return;
        }

        TargetType parsedTargetType = card.cardData != null ? card.cardData.parsedTargetType : TargetType.SingleEnemy;

        // 3. [★ 핵심] 사거리 내 유효 대상 존재 여부 사전 검증 (Fail-Fast)
        if (!HasValidTargetsInRange(card, parsedTargetType))
        {
            Debug.LogWarning($"[PlayerBattleController] '{card.cardName}' 시전 실패: 사거리 내에 유효한 대상이 없습니다.");
            if (controlState == PlayerControlState.TargetSelection)
            {
                CancelCurrentState();
            }
            OnCardPlayRejected?.Invoke(card, CardPlayFailReason.NoValidTargets, "사거리 내에 유효한 대상이 없습니다.");
            return;
        }

        // 이미 다른 카드로 타겟팅 중이었다면 이전 타겟팅 상태 안전하게 리셋
        if (controlState == PlayerControlState.TargetSelection)
        {
            CancelCurrentState();
        }

        Vector2Int casterPos = Vector2Int.zero;
        if (controlledCharacter.characterMove != null && controlledCharacter.characterMove.GetCurrentTile() != null)
        {
            casterPos = controlledCharacter.characterMove.GetCurrentTile().GetCoord();
        }

        // 4. 타깃팅 전략 위임 처리
        ITargetingStrategy strategy = GetTargetingStrategy(parsedTargetType);

        if (strategy.IsManualSelectionRequired)
        {
            // 수동 지정형: 타겟팅 모드로 진입
            _targetingPreviewer.ClearTargetingHighlights();
            _multiSelectedTargets.Clear();
            controlState = PlayerControlState.TargetSelection;
            activeCardForTargeting = card;
            _isHoveringLockedFacingTarget = false;
            NotifyFacingLockStateChanged();
            if (GameMap.current != null)
            {
                GameMap.current.IsHoverExternallyControlled = true;
            }

            if (UIManager.instance != null)
            {
                UIManager.instance.UpdateEffectAreaUI(casterPos, card);
            }

            _targetingPreviewer.ApplyTargetingHighlights(_targetingPreviewer.TargetingPreviewBuffer, activeCardForTargeting);
            NotifyTargetingStateChanged(activeCardForTargeting);

            Debug.Log($"[TargetSelection] {card.cardData?.cardName} 카드의 대상을 지정해 주세요. (TargetType: {parsedTargetType})");
        }
        else
        {
            // 즉시 시전형: 전략을 통해 대상을 즉시 수집 후 시전
            List<Character> immediateTargets = strategy.CollectImmediateTargets(this, card, casterPos);
            UseCard(card, immediateTargets, casterPos);

            if (UIManager.instance != null)
            {
                UIManager.instance.ClearEffectAreaTiles();
            }
            else if (GameMap.current != null)
            {
                GameMap.current.ClearEffectAreaTiles();
            }
        }
    }

    /// <summary>
    /// 카드의 타깃팅 유형과 사거리를 기반으로 현재 유효한 대상이 존재하는지 사전에 검증합니다.
    /// </summary>
    public bool HasValidTargetsInRange(Card card, TargetType targetType)
    {
        if (card == null || card.cardData == null) return false;
        return GetTargetingStrategy(targetType).HasValidTargets(this, card);
    }

    /// <summary>
    /// 손패 UI의 실시간 시각 피드백(글로우/딤/코스트 색상)을 위해 카드의 현재 시전 가능 상태를 평가합니다.
    /// </summary>
    public CardPlayabilityVisualState EvaluateCardPlayabilityVisual(Card card, out bool isCostInsufficient)
    {
        isCostInsufficient = false;
        if (card == null || card.IsDisposed || controlledCharacter == null)
        {
            return CardPlayabilityVisualState.UnplayableCondition;
        }

        isCostInsufficient = controlledCharacter.curStamina < card.currentCost;

        bool hasBattleManager = RunManager.instance != null && RunManager.instance.battleManager != null;
        if ((hasBattleManager && !IsPlayerTurnActive()) ||
            controlledCharacter.isDead ||
            controlledCharacter.currentState != CharacterState.Idle ||
            (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy))
        {
            return isCostInsufficient
                ? CardPlayabilityVisualState.InsufficientStamina
                : CardPlayabilityVisualState.UnplayableCondition;
        }

        if (!card.TryCheckPlayable(controlledCharacter, out CardPlayFailReason failReason, out _))
        {
            if (failReason == CardPlayFailReason.InsufficientStamina)
            {
                isCostInsufficient = true;
                return CardPlayabilityVisualState.InsufficientStamina;
            }
            return CardPlayabilityVisualState.UnplayableCondition;
        }

        TargetType targetType = card.cardData != null ? card.cardData.parsedTargetType : TargetType.SingleEnemy;
        if (!HasValidTargetsInRange(card, targetType))
        {
            return CardPlayabilityVisualState.UnplayableCondition;
        }

        return CardPlayabilityVisualState.Playable;
    }

    private int _lastBattleCancelFrame = -1;

    /// <summary>
    /// 현재 배틀 컨트롤러가 타깃팅, 키보드 카드 선택 또는 시선 록온 등 ESC/우클릭으로 취소 가능한 하위 조작 상태인지 반환합니다.
    /// (이동 모드는 버튼 또는 모드 토글 단축키로만 전환하며 ESC/우클릭 취소 대상이 아닙니다.)
    /// </summary>
    public bool HasActiveBattleCancelTarget => controlState == PlayerControlState.TargetSelection || _keyboardSelectedCard != null || IsFacingLocked;

    /// <summary>
    /// 현재 프레임에 배틀 타깃팅/이동 취소가 이미 소비되었는지 반환합니다.
    /// </summary>
    public bool IsBattleCancelConsumedThisFrame => _lastBattleCancelFrame == Time.frameCount;

    /// <summary>
    /// 모달 팝업·대화·드래그 가드 등으로 전투 단축키 입력이 차단되어야 하는지 검사합니다.
    /// </summary>
    private bool IsBattleHotkeyBlocked()
    {
        if (PlayerInputController.HasInstance && PlayerInputController.instance.IsWorldInputBlocked)
        {
            return true;
        }

        if (UIManager.instance != null &&
            (UIManager.instance.IsWorldInputBlocked || UIManager.instance.HasActivePopup))
        {
            return true;
        }

        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
        {
            return true;
        }

        if (UIDragInputGuard.IsAnyUIDragging)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 숫자 단축키(1~9, 0-based 인덱스) 입력 처리:
    /// 수동 지정형 카드는 즉시 타깃팅 진입, 즉시 시전형 카드는 1차 입력 시 선택·하이라이트 후 재입력 시 시전합니다.
    /// </summary>
    public void HandleCardHotkey(int handIndex)
    {
        if (IsBattleHotkeyBlocked() || battleDeck == null || battleDeck.hand == null)
        {
            return;
        }

        if (handIndex < 0 || handIndex >= battleDeck.hand.Count)
        {
            return;
        }

        if (controlState == PlayerControlState.Move)
        {
            CancelCurrentState();
        }

        Card card = battleDeck.hand[handIndex];
        if (card == null)
        {
            return;
        }

        TargetType targetType = card.cardData != null ? card.cardData.parsedTargetType : TargetType.SingleEnemy;
        ITargetingStrategy strategy = GetTargetingStrategy(targetType);

        if (strategy.IsManualSelectionRequired)
        {
            SetKeyboardSelectedCard(null);
            TryUseCard(card);
            return;
        }

        if (ReferenceEquals(_keyboardSelectedCard, card))
        {
            SetKeyboardSelectedCard(null);
            TryUseCard(card);
        }
        else
        {
            if (controlState == PlayerControlState.TargetSelection)
            {
                CancelCurrentState();
            }
            SetKeyboardSelectedCard(card);
        }
    }

    /// <summary>
    /// 턴 종료 단축키(E) 입력 처리입니다.
    /// </summary>
    public void HandleEndTurnHotkey()
    {
        if (IsBattleHotkeyBlocked() || controlState == PlayerControlState.TargetSelection)
        {
            return;
        }

        RequestEndTurn();
    }

    /// <summary>
    /// 카드 모드 ↔ 이동 모드 토글 단축키(Tab / Q / M) 입력 처리입니다.
    /// </summary>
    public void HandleToggleMoveModeHotkey()
    {
        if (IsBattleHotkeyBlocked() || controlState == PlayerControlState.TargetSelection)
        {
            return;
        }

        if (!CanPerformPlayerTurnAction())
        {
            return;
        }

        if (controlState != PlayerControlState.Move && !CanEnterMoveMode())
        {
            return;
        }

        SetKeyboardSelectedCard(null);

        if (OnToggleModeRequested != null)
        {
            OnToggleModeRequested.Invoke();
        }
        else if (controlState == PlayerControlState.Move)
        {
            CancelCurrentState();
        }
        else
        {
            EnablePlayerMove();
        }
    }

    /// <summary>
    /// 입력 컨트롤러의 취소(ESC/우클릭) 이벤트 수신 시 호출됩니다.
    /// 모달 팝업이 열려 있거나 동일 프레임에 팝업 닫기가 먼저 소비된 경우 타깃팅/이동 취소가 중복 실행되지 않도록 방어합니다.
    /// </summary>
    private void HandleCancelInput()
    {
        if (PlayerInputController.instance != null &&
            (PlayerInputController.instance.IsWorldInputBlocked || PlayerInputController.instance.WasWorldInputBlockedOnCancel))
        {
            return;
        }

        if (UIManager.instance != null &&
            (UIManager.instance.IsWorldInputBlocked || UIManager.instance.HasActivePopup || UIManager.instance.IsCancelConsumedThisFrame))
        {
            return;
        }

        if (HasActiveBattleCancelTarget && PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.ConsumeCancel();
        }

        // 이동 모드에서는 ESC/우클릭으로 모드를 종료하지 않고 시선 록온만 해제한다.
        if (controlState == PlayerControlState.Move)
        {
            if (IsFacingLocked)
            {
                _lastBattleCancelFrame = Time.frameCount;
                ClearFacingLock();
            }
            return;
        }

        CancelCurrentState();
    }

    /// <summary>
    /// 현재 조작 상태(이동 모드, 타겟 모드, 키보드 선택 상태) 취소
    /// </summary>
    public void CancelCurrentState()
    {
        _moveRequestToken++;
        if (controlState == PlayerControlState.Normal)
        {
            if (_keyboardSelectedCard != null)
            {
                _lastBattleCancelFrame = Time.frameCount;
                SetKeyboardSelectedCard(null);
            }
            else if (IsFacingLocked)
            {
                _lastBattleCancelFrame = Time.frameCount;
                ClearFacingLock();
            }
            NotifyTargetingStateChanged(null);
            return;
        }
        _lastBattleCancelFrame = Time.frameCount;
        SetKeyboardSelectedCard(null);

        Debug.Log($"[PlayerBattleController] 조작 취소. 이전 상태: {controlState}");

        if (controlState == PlayerControlState.TargetSelection)
        {
            _multiSelectedTargets.Clear();
            activeCardForTargeting = null;
            if (GameMap.current != null)
            {
                GameMap.current.IsHoverExternallyControlled = false;
            }
            if (UIManager.instance != null)
            {
                UIManager.instance.ClearEffectAreaTiles();
            }
            else if (GameMap.current != null)
            {
                GameMap.current.ClearCardRange();
            }

            _targetingPreviewer.ClearTargetingHighlights();
        }
        else if (controlState == PlayerControlState.Move)
        {
            if (playerMove != null)
            {
                playerMove.ClearCanMoveTiles();
            }
        }

        controlState = PlayerControlState.Normal;
        NotifyFacingLockStateChanged();
        NotifyTargetingStateChanged(null);
        OnHandModeRequested?.Invoke();
        OnCardPlayabilityRefreshRequested?.Invoke();
    }

    /// <summary>
    /// 이동 모드를 활성화하기 위한 상태 전이 메서드. 플레이어 턴이 아니거나 이동 불가 시 false를 반환하고 차단합니다.
    /// </summary>
    public bool EnablePlayerMove()
    {
        if (!CanEnterMoveMode())
        {
            Debug.LogWarning("[PlayerBattleController] 현재 플레이어가 이동할 수 있는 상태가 아니므로 이동 모드로 전환할 수 없습니다.");
            OnHandModeRequested?.Invoke();
            OnActionInteractableRefreshRequested?.Invoke();
            return false;
        }

        if (controlState == PlayerControlState.TargetSelection)
        {
            CancelCurrentState();
        }

        _moveRequestToken++;
        SetKeyboardSelectedCard(null);
        playerMove.CheckCanMoveTiles();
        controlState = PlayerControlState.Move;
        _isHoveringLockedFacingTarget = false;
        NotifyFacingLockStateChanged();

        OnMoveModeRequested?.Invoke();

        if (PlayerInputController.HasInstance && !PlayerInputController.instance.IsPointerHoverBlocked)
        {
            HandleMoveModePointerHover(PlayerInputController.instance.GetCurrentPointerPosition());
        }
        return true;
    }

    /// <summary>
    /// 전투 이동 완료 시 호출되어 기존 시선 록온 자동 회전을 적용하고, 잔여 이동력과 도달 가능 타일 유무에 따라 이동 모드를 유지하거나 손패 모드로 복귀합니다.
    /// 취소·턴 종료·전투 종료 등으로 토큰이 무효화된 지연 콜백은 즉시 무시합니다.
    /// </summary>
    public void HandleBattleMoveCompleted(int moveToken)
    {
        if (moveToken != _moveRequestToken || controlState != PlayerControlState.Move)
        {
            return;
        }

        // 이동 완료 시 기존 시선 록온 유지 및 록온 대상 방향으로 자동 회전 (록온 타일 위 도착 또는 대상 사망 시 자동 해제)
        ReapplyOrClearFacingLockAfterMove();

        OnMoveStatsRefreshRequested?.Invoke();

        bool isBattleActiveAndPlayerTurn = true;
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            BattleManager battleManager = RunManager.instance.battleManager;
            isBattleActiveAndPlayerTurn =
                battleManager.battleState != BattleState.None &&
                battleManager.battleState != BattleState.BattleEnd &&
                (battleManager.currentTurnController == null || ReferenceEquals(battleManager.currentTurnController, this));
        }

        bool isMoveEligible =
            playerMove != null &&
            controlledCharacter != null &&
            !controlledCharacter.isDead &&
            !controlledCharacter.IsRooted() &&
            !controlledCharacter.IsAnchored() &&
            isBattleActiveAndPlayerTurn &&
            controlledCharacter.curMoveRange > 0;

        if (isMoveEligible)
        {
            playerMove.CheckCanMoveTiles();
            if (playerMove.canMoveTiles != null && playerMove.canMoveTiles.Count > 0)
            {
                OnMoveStatsRefreshRequested?.Invoke();
                OnActionInteractableRefreshRequested?.Invoke();
                return;
            }
        }

        if (playerMove != null)
        {
            playerMove.ClearCanMoveTiles();
        }
        controlState = PlayerControlState.Normal;
        NotifyFacingLockStateChanged();
        OnHandModeRequested?.Invoke();
        OnActionInteractableRefreshRequested?.Invoke();
        OnCardPlayabilityRefreshRequested?.Invoke();
    }

    private void ReapplyOrClearFacingLockAfterMove()
    {
        PruneInvalidFacingLock();
        if (!IsFacingLocked)
        {
            return;
        }

        Tile playerTile = (controlledCharacter != null && controlledCharacter.characterMove != null)
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;

        if (_lockedFacingCharacter != null)
        {
            TryRotatePlayerTowardCharacter(_lockedFacingCharacter);
            NotifyFacingLockStateChanged(force: true);
            return;
        }

        if (_lockedFacingTile != null)
        {
            if (playerTile != null && ReferenceEquals(playerTile, _lockedFacingTile))
            {
                ClearFacingLock();
                return;
            }

            TryRotatePlayerTowardTile(_lockedFacingTile);
            NotifyFacingLockStateChanged(force: true);
        }
    }

    /// <summary>
    /// 일반(카드) 모드 또는 이동 모드에서 플레이어 캐릭터의 시선을 자유 회전/록온할 수 있는 상태인지 판정합니다.
    /// </summary>
    private bool CanRotatePlayerFacing()
    {
        if (controlState != PlayerControlState.Normal && controlState != PlayerControlState.Move) return false;
        if (controlledCharacter == null || controlledCharacter.isDead || controlledCharacter.currentState != CharacterState.Idle || controlledCharacter.characterMove == null || controlledCharacter.IsAnchored())
        {
            return false;
        }
        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy)
        {
            return false;
        }
        if (RunManager.instance != null &&
            RunManager.instance.battleManager != null &&
            RunManager.instance.battleManager.currentTurnController != null &&
            !ReferenceEquals(RunManager.instance.battleManager.currentTurnController, this))
        {
            return false;
        }
        return true;
    }

    private void NotifyFacingLockStateChanged(bool force = false)
    {
        FacingLockState nextState = CurrentFacingLockState;
        if (!force && nextState.EqualsState(_lastNotifiedFacingLockState))
        {
            return;
        }

        _lastNotifiedFacingLockState = nextState;
        OnFacingLockStateChanged?.Invoke(nextState);
    }

    private void UnsubscribeLockedCharacterEvents()
    {
        if (_lockedFacingCharacter != null)
        {
            _lockedFacingCharacter.OnCharacterStateChanged -= HandleLockedCharacterStateChanged;
            if (_lockedFacingCharacter.characterMove != null)
            {
                _lockedFacingCharacter.characterMove.OnTileChanged -= HandleLockedCharacterTileChanged;
            }
        }
    }

    private void PruneInvalidFacingLock()
    {
        if ((_hasLockedFacingCharacter && (_lockedFacingCharacter == null || _lockedFacingCharacter.isDead)) ||
            (_hasLockedFacingTile && _lockedFacingTile == null))
        {
            ClearFacingLock();
        }
    }

    /// <summary>
    /// 현재 활성화된 시선 록온 상태를 해제(록 오프)합니다.
    /// </summary>
    public void ClearFacingLock()
    {
        UnsubscribeLockedCharacterEvents();
        bool hadState = _hasLockedFacingCharacter || _hasLockedFacingTile || _isHoveringLockedFacingTarget;
        _lockedFacingCharacter = null;
        _lockedFacingTile = null;
        _hasLockedFacingCharacter = false;
        _hasLockedFacingTile = false;
        _isHoveringLockedFacingTarget = false;

        if (hadState || _lastNotifiedFacingLockState.IsLocked)
        {
            NotifyFacingLockStateChanged();
        }
    }

    /// <summary>
    /// 지정된 캐릭터에 시선을 록온합니다. 대상이 이동하면 시선도 함께 추적하며, 사망 시 자동 해제됩니다.
    /// </summary>
    public bool LockFacingOnCharacter(Character target)
    {
        if (!TryRotatePlayerTowardCharacter(target))
        {
            return false;
        }

        UnsubscribeLockedCharacterEvents();
        _lockedFacingCharacter = target;
        _lockedFacingTile = null;
        _hasLockedFacingCharacter = true;
        _hasLockedFacingTile = false;
        _isHoveringLockedFacingTarget = false;

        target.OnCharacterStateChanged -= HandleLockedCharacterStateChanged;
        target.OnCharacterStateChanged += HandleLockedCharacterStateChanged;
        if (target.characterMove != null)
        {
            target.characterMove.OnTileChanged -= HandleLockedCharacterTileChanged;
            target.characterMove.OnTileChanged += HandleLockedCharacterTileChanged;
        }

        NotifyFacingLockStateChanged(force: true);
        return true;
    }

    /// <summary>
    /// 지정된 타일 방향에 시선을 록온합니다.
    /// </summary>
    public bool LockFacingOnTile(Tile targetTile)
    {
        if (!TryRotatePlayerTowardTile(targetTile))
        {
            return false;
        }

        UnsubscribeLockedCharacterEvents();
        _lockedFacingCharacter = null;
        _lockedFacingTile = targetTile;
        _hasLockedFacingCharacter = false;
        _hasLockedFacingTile = true;
        _isHoveringLockedFacingTarget = false;

        NotifyFacingLockStateChanged(force: true);
        return true;
    }

    /// <summary>
    /// 일반(카드) 모드 또는 이동 모드에서 플레이어 캐릭터를 지정된 타일 방향으로 회전시킵니다.
    /// </summary>
    public bool TryRotatePlayerTowardTile(Tile targetTile)
    {
        if (targetTile == null || !CanRotatePlayerFacing())
        {
            return false;
        }

        Tile playerTile = controlledCharacter.characterMove.GetCurrentTile();
        if (playerTile != null && ReferenceEquals(playerTile, targetTile))
        {
            return false;
        }

        Vector3 diff = targetTile.transform.position - controlledCharacter.transform.position;
        if (diff.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        controlledCharacter.characterMove.LookAtTile(targetTile);
        RefreshKeyboardSelectedImmediatePreview();
        return true;
    }

    private void HandleLockedCharacterStateChanged(Character character, CharacterState state)
    {
        if (character == null || character.isDead || state == CharacterState.Die || !ReferenceEquals(character, _lockedFacingCharacter))
        {
            ClearFacingLock();
        }
    }

    private void HandleLockedCharacterTileChanged(Character character, Tile previousTile, Tile nextTile)
    {
        if (character == null || character.isDead || !ReferenceEquals(character, _lockedFacingCharacter))
        {
            ClearFacingLock();
            return;
        }

        if (CanRotatePlayerFacing())
        {
            TryRotatePlayerTowardCharacter(character);
        }

        NotifyFacingLockStateChanged(force: true);
    }

    /// <summary>
    /// 일반(카드) 모드 또는 이동 모드에서 스태미나나 턴 행동을 소모하지 않고 플레이어 캐릭터를 지정된 대상 방향으로 회전시킵니다.
    /// </summary>
    public bool TryRotatePlayerTowardCharacter(Character target)
    {
        if (!CanRotatePlayerFacing())
        {
            return false;
        }
        if (target == null || target.isDead || ReferenceEquals(target, controlledCharacter))
        {
            return false;
        }

        Tile targetTile = target.characterMove != null ? target.characterMove.GetCurrentTile() : null;
        if (targetTile != null)
        {
            Vector3 tileDiff = targetTile.transform.position - controlledCharacter.transform.position;
            if (tileDiff != Vector3.zero)
            {
                controlledCharacter.characterMove.LookAtTile(targetTile);
                RefreshKeyboardSelectedImmediatePreview();
                return true;
            }
        }

        Vector3 diff = target.transform.position - controlledCharacter.transform.position;
        if (diff != Vector3.zero)
        {
            controlledCharacter.characterMove.SetFacingDirection(CharacterMove.GetDirectionFromVector(diff), true);
            RefreshKeyboardSelectedImmediatePreview();
            return true;
        }

        return false;
    }

    /// <summary>
    /// 일반(카드) 모드, 이동 모드 및 타깃팅 모드 중 마우스 커서 이동에 따라 자유 시선 추적, 록온 호버 해제 암시, 이동 루트 미리보기 또는 폭발 범위(AoE) 타일·피격 예정 유닛 하이라이트를 갱신합니다.
    /// </summary>
    private void HandlePointerHover(Vector2 screenPos)
    {
        if (controlState == PlayerControlState.Normal)
        {
            HandleNormalModePointerHover(screenPos);
            return;
        }

        if (controlState == PlayerControlState.Move)
        {
            HandleMoveModePointerHover(screenPos);
            return;
        }

        if (controlState != PlayerControlState.TargetSelection || activeCardForTargeting == null)
        {
            return;
        }

        // UI 위를 가리키고 있을 경우 월드 호버 갱신 무시 및 커서 타일 강조 해제
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            if (GameMap.current != null)
            {
                GameMap.current.ClearHoveredTile();
            }
            return;
        }

        Tile hoveredTile = _worldPicker.GetTileFromScreenPosition(screenPos);
        Character tileHoveredChar = (hoveredTile != null &&
                                     hoveredTile.occupyingCharacter != null &&
                                     !hoveredTile.occupyingCharacter.isDead)
            ? hoveredTile.occupyingCharacter
            : null;
        Vector2Int hoveredCoord = hoveredTile != null ? hoveredTile.GetCoord() : new Vector2Int(-999, -999);

        if (GameMap.current != null)
        {
            GameMap.current.SetHoveredTile(hoveredTile);
        }

        // 타일 좌표와 타일 점유 캐릭터가 모두 동일할 때만 중복 갱신 스킵
        if (!_targetingPreviewer.TryUpdateHoverCache(hoveredCoord, tileHoveredChar))
        {
            return;
        }

        Tile playerTile = controlledCharacter != null && controlledCharacter.characterMove != null
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;
        Vector2Int playerCoord = playerTile != null ? playerTile.GetCoord() : Vector2Int.zero;

        bool isInRange = false;
        if (hoveredTile != null && playerTile != null && activeCardForTargeting.cardData != null)
        {
            int distance = Tile.GetDistance(playerTile, hoveredTile);
            int minDistance = activeCardForTargeting.cardData.targetMinDistance;
            int maxDistance = activeCardForTargeting.cardData.targetMaxDistance;
            isInRange = distance >= minDistance && distance <= maxDistance;
        }

        if (isInRange && hoveredTile != null && GameMap.current != null)
        {
            // 유효 사거리 내 타일이면 사거리(R) 유지 + 해당 타일 중심 폭발 범위(G) 실시간 표시
            LookDirection facing = (controlledCharacter != null && controlledCharacter.characterMove != null)
                ? controlledCharacter.characterMove.facingDirection
                : LookDirection.East;
            GameMap.current.ShowCardAoE(playerCoord, hoveredCoord, activeCardForTargeting, facing);
        }
        else if (GameMap.current != null)
        {
            // 사거리 밖이거나 타일이 없으면 사거리만 유지 표시
            GameMap.current.ShowCardRange(playerCoord, activeCardForTargeting.cardData);
        }

        _targetingPreviewer.UpdateHoverPreview(
            activeCardForTargeting,
            hoveredTile,
            hoveredCoord,
            isInRange,
            tileHoveredChar);
    }

    /// <summary>
    /// 일반(카드) 모드에서 록온 대상 캐릭터를 순수 바닥 타일 기준으로 판정합니다.
    /// 3D 캐릭터 상체 콜라이더가 뒤쪽 빈 타일을 가리는 문제를 원천 차단하기 위해
    /// 클릭/호버된 타일의 점유 유닛만 반환합니다. (카드 타깃팅 모드의 3D 콜라이더 스냅은 별도 유지)
    /// </summary>
    private Character ResolveNormalModeTargetCharacter(Tile targetTile)
    {
        if (targetTile != null &&
            targetTile.occupyingCharacter != null &&
            !targetTile.occupyingCharacter.isDead)
        {
            return targetTile.occupyingCharacter;
        }

        return null;
    }

    private void HandleNormalModePointerHover(Vector2 screenPos)
    {
        PruneInvalidFacingLock();

        // 프리룩 제거: 록 오프 상태에서는 호버만으로 회전하지 않음
        if (!IsFacingLocked)
        {
            return;
        }

        // 커서가 UI 위에 있거나 월드 호버가 차단된 경우 호버 해제 암시만 해제
        if ((PlayerInputController.HasInstance && PlayerInputController.instance.IsPointerHoverBlocked) ||
            (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
        {
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            return;
        }

        // 록온 상태: 록온 대상 위에 커서가 다시 올라갔는지(재클릭 해제 암시)만 갱신
        Tile lockHoveredTile = _worldPicker.GetTileFromScreenPosition(screenPos);
        UpdateFacingLockHoverState(lockHoveredTile);
    }

    private void UpdateFacingLockHoverState(Tile hoveredTile)
    {
        if (!IsFacingLocked)
        {
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            return;
        }

        Character lockHoveredChar = ResolveNormalModeTargetCharacter(hoveredTile);
        bool isHoveringLocked = false;

        if (_lockedFacingCharacter != null)
        {
            isHoveringLocked = ReferenceEquals(lockHoveredChar, _lockedFacingCharacter);
            if (!isHoveringLocked && lockHoveredChar == null && hoveredTile != null && _lockedFacingCharacter.characterMove != null)
            {
                isHoveringLocked = ReferenceEquals(hoveredTile, _lockedFacingCharacter.characterMove.GetCurrentTile());
            }
        }
        else if (_lockedFacingTile != null)
        {
            isHoveringLocked = lockHoveredChar == null && ReferenceEquals(hoveredTile, _lockedFacingTile);
        }

        if (_isHoveringLockedFacingTarget != isHoveringLocked)
        {
            _isHoveringLockedFacingTarget = isHoveringLocked;
            NotifyFacingLockStateChanged();
        }
    }

    private void HandleMoveModePointerHover(Vector2 screenPos)
    {
        if (controlState != PlayerControlState.Move || playerMove == null)
        {
            return;
        }

        PruneInvalidFacingLock();

        if (controlledCharacter == null ||
            controlledCharacter.isDead ||
            controlledCharacter.currentState != CharacterState.Idle ||
            (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy))
        {
            playerMove.ClearMoveRoutePreview();
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            return;
        }

        if ((PlayerInputController.HasInstance && PlayerInputController.instance.IsPointerHoverBlocked) ||
            (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
        {
            playerMove.ClearMoveRoutePreview();
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            return;
        }

        Tile hoveredTile = _worldPicker.GetTileFromScreenPosition(screenPos);
        HandleMoveModeHoverTile(hoveredTile);
        UpdateFacingLockHoverState(hoveredTile);
    }

    /// <summary>
    /// 이동 모드 중 지정된 호버 타일에 대한 이동 루트 미리보기를 갱신합니다.
    /// </summary>
    public void HandleMoveModeHoverTile(Tile hoveredTile)
    {
        if (controlState != PlayerControlState.Move || playerMove == null)
        {
            return;
        }

        if (controlledCharacter == null ||
            controlledCharacter.isDead ||
            controlledCharacter.currentState != CharacterState.Idle ||
            (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy))
        {
            playerMove.ClearMoveRoutePreview();
            return;
        }

        playerMove.UpdateMoveRoutePreview(hoveredTile);
    }

    private void HandlePointerHoverExit()
    {
        if (_isHoveringLockedFacingTarget)
        {
            _isHoveringLockedFacingTarget = false;
            NotifyFacingLockStateChanged();
        }

        if (controlState == PlayerControlState.Move && playerMove != null)
        {
            playerMove.ClearMoveRoutePreview();
        }
    }

    /// <summary>
    /// 즉시 시전형(Directional/AreaSelf/AllEnemies/RandomEnemy) 카드 호버·선택 시 예상 피해 미리보기를 표시합니다.
    /// </summary>
    public void PreviewImmediateCardHover(Card card)
    {
        if (controlState != PlayerControlState.Normal)
        {
            return;
        }

        if (card == null || card.cardData == null || controlledCharacter == null || controlledCharacter.isDead)
        {
            _targetingPreviewer.ClearDamagePreviews();
            return;
        }

        TargetType targetType = card.cardData.parsedTargetType;
        if (GetTargetingStrategy(targetType).IsManualSelectionRequired)
        {
            _targetingPreviewer.ClearDamagePreviews();
            return;
        }

        _targetingPreviewer.PreviewImmediateCardHover(card);
    }

    /// <summary>
    /// 즉시 시전형 카드 호버 종료 시 표시된 예상 피해 미리보기를 숨깁니다.
    /// </summary>
    public void ClearImmediateCardHoverPreview()
    {
        if (controlState == PlayerControlState.TargetSelection)
        {
            return;
        }

        _targetingPreviewer.ClearDamagePreviews();
    }

    private void RefreshKeyboardSelectedImmediatePreview()
    {
        if (controlState == PlayerControlState.Normal && _keyboardSelectedCard != null)
        {
            PreviewImmediateCardHover(_keyboardSelectedCard);
        }
    }

    private void HandleFacingLockClick(Tile targetTile, Tile playerTile)
    {
        PruneInvalidFacingLock();

        Character clickedChar = ResolveNormalModeTargetCharacter(targetTile);
        if (clickedChar != null)
        {
            if (ReferenceEquals(clickedChar, controlledCharacter))
            {
                if (IsFacingLocked)
                {
                    ClearFacingLock();
                }
                RequestBattleCameraFocus(clickedChar.transform.position);
                return;
            }

            if (ReferenceEquals(_lockedFacingCharacter, clickedChar))
            {
                ClearFacingLock();
            }
            else
            {
                LockFacingOnCharacter(clickedChar);
            }

            RequestBattleCameraFocus(clickedChar.transform.position);
            return;
        }

        if (targetTile != null)
        {
            if (playerTile != null && ReferenceEquals(targetTile, playerTile))
            {
                if (IsFacingLocked)
                {
                    ClearFacingLock();
                }
                return;
            }

            if (_lockedFacingCharacter == null && ReferenceEquals(_lockedFacingTile, targetTile))
            {
                ClearFacingLock();
            }
            else
            {
                if (LockFacingOnTile(targetTile))
                {
                    Vector3 diff = targetTile.transform.position - controlledCharacter.transform.position;
                    LookDirection targetDir = CharacterMove.GetDirectionFromVector(diff);
                    Debug.Log($"[PlayerBattleController] 시선 록온 회전: {targetDir} (diff: ({diff.x:F2}, {diff.z:F2}))");
                }
            }
            return;
        }

        // 맵 바깥 빈 공간 클릭 시 록온 해제
        if (IsFacingLocked)
        {
            ClearFacingLock();
        }
    }

    private void HandleGlobalClick(Vector2 pos)
    {
        // UI 요소 클릭 시 월드 조작 무시
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (controlledCharacter == null || controlledCharacter.isDead || controlledCharacter.currentState != CharacterState.Idle || (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy))
        {
            return;
        }

        Tile targetTile = _worldPicker.GetTileFromScreenPosition(pos);
        string hitObjectName = targetTile != null ? targetTile.name : "None";
        Vector3 hitPoint = targetTile != null ? targetTile.transform.position : Vector3.zero;

        // 상세 디버그 로그 출력
        Tile playerTile = (controlledCharacter != null && controlledCharacter.characterMove != null)
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;
        Vector2Int playerCoord = playerTile != null ? playerTile.GetCoord() : new Vector2Int(-1, -1);
        Vector2Int targetCoord = targetTile != null ? targetTile.GetCoord() : new Vector2Int(-1, -1);
        Vector3 playerWorldPos = controlledCharacter.transform.position;
        Vector3 targetWorldPos = targetTile != null ? targetTile.transform.position : Vector3.zero;

        Debug.Log($"[PlayerBattleController] 화면 클릭 감지!\n" +
                  $"▶ 스크린 좌표: ({pos.x:F1}, {pos.y:F1})\n" +
                  $"▶ 히트 오브젝트: '{hitObjectName}', 히트 월드 좌표: ({hitPoint.x:F2}, {hitPoint.y:F2}, {hitPoint.z:F2})\n" +
                  $"▶ 플레이어 현재 위치: {playerCoord} ({playerWorldPos.x:F2}, {playerWorldPos.y:F2}, {playerWorldPos.z:F2})\n" +
                  $"▶ 클릭된 대상 타일: {targetCoord} ({targetWorldPos.x:F2}, {targetWorldPos.y:F2}, {targetWorldPos.z:F2})\n" +
                  $"▶ 현재 조작 상태: {controlState}");

        if (controlState == PlayerControlState.Normal)
        {
            HandleFacingLockClick(targetTile, playerTile);
            return;
        }

        if (controlState == PlayerControlState.Move)
        {
            if (targetTile == null)
            {
                if (IsFacingLocked)
                {
                    ClearFacingLock();
                }
                return;
            }

            // 1순위: 이동 가능 타일 클릭 시 이동 실행 (기존 시선 록온은 유지하며 도착 시 자동 회전)
            if (playerMove != null &&
                playerMove.canMoveTiles != null &&
                playerMove.canMoveTiles.Contains(targetTile) &&
                controlledCharacter != null &&
                !controlledCharacter.isDead &&
                controlledCharacter.currentState == CharacterState.Idle)
            {
                int moveToken = ++_moveRequestToken;
                bool postStartReady = false;
                bool pendingSyncCompletion = false;

                if (playerMove.ExecuteMoveToTile(targetTile, () =>
                {
                    if (postStartReady)
                    {
                        HandleBattleMoveCompleted(moveToken);
                    }
                    else
                    {
                        pendingSyncCompletion = true;
                    }
                }))
                {
                    playerMove.ClearCanMoveTiles();
                    OnMoveStatsRefreshRequested?.Invoke();

                    postStartReady = true;
                    if (pendingSyncCompletion)
                    {
                        HandleBattleMoveCompleted(moveToken);
                    }
                    return;
                }
            }

            // 2순위: 그 외 타일(캐릭터 점유 타일, 본인 타일, 사거리 밖/이동 불가 타일) 클릭 시 시선 록온 토글
            HandleFacingLockClick(targetTile, playerTile);
            return;
        }

        if (targetTile != null)
        {
            switch (controlState)
            {
                case PlayerControlState.TargetSelection:
                    // 타겟팅 모드: 사거리 유효성 검사 후 최종 시전
                    if (activeCardForTargeting != null)
                    {
                        Tile currentTile = (controlledCharacter != null && controlledCharacter.characterMove != null)
                            ? controlledCharacter.characterMove.GetCurrentTile()
                            : null;
                        if (currentTile != null)
                        {
                            int distance = Tile.GetDistance(currentTile, targetTile);
                            int minDistance = activeCardForTargeting.cardData.targetMinDistance;
                            int maxDistance = activeCardForTargeting.cardData.targetMaxDistance;

                            if (distance >= minDistance && distance <= maxDistance)
                            {
                                TargetType targetType = activeCardForTargeting.cardData != null ? activeCardForTargeting.cardData.parsedTargetType : TargetType.SingleEnemy;
                                ITargetingStrategy strategy = GetTargetingStrategy(targetType);

                                if (strategy.TryCollectTargetsOnTileClicked(this, activeCardForTargeting, targetTile, out List<Character> targets, out Vector2Int targetPos))
                                {
                                    UseCard(activeCardForTargeting, targets, targetPos);

                                    activeCardForTargeting = null;
                                    if (GameMap.current != null)
                                    {
                                        GameMap.current.IsHoverExternallyControlled = false;
                                    }

                                    if (UIManager.instance != null)
                                    {
                                        UIManager.instance.ClearEffectAreaTiles();
                                    }
                                    else if (GameMap.current != null)
                                    {
                                        GameMap.current.ClearCardRange();
                                    }
                                    controlState = PlayerControlState.Normal;
                                    _targetingPreviewer.ClearTargetingHighlights();
                                    PruneInvalidFacingLock();
                                    NotifyFacingLockStateChanged();
                                    NotifyTargetingStateChanged(null);
                                }
                                else if (targetType == TargetType.MultiEnemy && _multiSelectedTargets.Count > 0)
                                {
                                    _targetingPreviewer.ApplyTargetingHighlights(_multiSelectedTargets, activeCardForTargeting);
                                    _targetingPreviewer.UpdateDamagePreviews(activeCardForTargeting, _multiSelectedTargets, targetTile.GetCoord());
                                }
                            }
                            else
                            {
                                Debug.LogWarning("사거리를 벗어난 타겟 타일입니다.");
                            }
                        }
                    }
                    break;
            }
        }
    }

    #endregion
}

