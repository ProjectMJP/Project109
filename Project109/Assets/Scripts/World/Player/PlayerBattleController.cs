using CardTypes;
using EventStructs;
using GameItem.Types;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerControlState
{
    Normal,
    TargetSelection
}

/// <summary>
/// 내 턴 기본(Modeless) 상태에서 마우스 호버 중인 타일의 조작 힌트 유형입니다.
/// </summary>
public enum TileHoverHintType
{
    None = 0,
    MovableTile = 1,
    EnemyTile = 2,
    UnmovableTile = 3
}

/// <summary>
/// 내 턴 기본(Modeless) 상태에서 타일 호버 조작 힌트 UI에 전달하는 불변 스냅샷입니다.
/// </summary>
public readonly struct TileHoverHintState
{
    public readonly TileHoverHintType HintType;
    public readonly Vector2 ScreenPosition;
    public readonly Tile HoveredTile;
    public readonly int MoveStepCount;
    public readonly int MoveStaminaCost;
    public readonly int RemainingStaminaAfterMove;
    public readonly int PredictedCarryStamina;

    public TileHoverHintState(
        TileHoverHintType hintType,
        Vector2 screenPosition,
        Tile hoveredTile,
        int moveStepCount = 0,
        int moveStaminaCost = 0,
        int remainingStaminaAfterMove = 0,
        int predictedCarryStamina = 0)
    {
        HintType = hintType;
        ScreenPosition = screenPosition;
        HoveredTile = hoveredTile;
        MoveStepCount = moveStepCount;
        MoveStaminaCost = moveStaminaCost;
        RemainingStaminaAfterMove = remainingStaminaAfterMove;
        PredictedCarryStamina = predictedCarryStamina;
    }

    public bool IsVisible => HintType != TileHoverHintType.None;
    public bool HasMoveCostPreview => HintType == TileHoverHintType.MovableTile && MoveStaminaCost > 0;

    public bool EqualsState(TileHoverHintState other)
    {
        return HintType == other.HintType &&
               ReferenceEquals(HoveredTile, other.HoveredTile) &&
               MoveStepCount == other.MoveStepCount &&
               MoveStaminaCost == other.MoveStaminaCost &&
               RemainingStaminaAfterMove == other.RemainingStaminaAfterMove &&
               PredictedCarryStamina == other.PredictedCarryStamina &&
               (ScreenPosition - other.ScreenPosition).sqrMagnitude <= 0.25f;
    }
}

/// <summary>
/// 전투 기본 상태에서 플레이어 시선 록온(적 유닛 전용) 상태를 표현하는 불변 스냅샷입니다.
/// </summary>
public readonly struct FacingLockState
{
    public readonly bool IsLocked;
    public readonly Character LockedCharacter;
    public readonly bool IsHoveredForUnlock;

    public FacingLockState(bool isLocked, Character lockedCharacter, bool isHoveredForUnlock)
    {
        IsLocked = isLocked;
        LockedCharacter = lockedCharacter;
        IsHoveredForUnlock = isHoveredForUnlock;
    }

    public Tile ResolvedTile =>
        LockedCharacter != null && LockedCharacter.characterMove != null
            ? LockedCharacter.characterMove.GetCurrentTile()
            : null;

    public bool EqualsState(FacingLockState other)
    {
        return IsLocked == other.IsLocked &&
               ReferenceEquals(LockedCharacter, other.LockedCharacter) &&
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
    /// 이동력 스탯 UI 갱신이 필요할 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action OnMoveStatsRefreshRequested;

    /// <summary>
    /// 턴 행동 버튼(턴 종료 등) 활성 상태 갱신이 필요할 때 발행되는 이벤트입니다.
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
    /// 전투 기본 상태에서 시선 록온 대상 또는 호버 해제 암시 상태가 변경되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<FacingLockState> OnFacingLockStateChanged;

    /// <summary>
    /// 내 턴 기본 상태에서 호버 중인 타일의 조작 힌트 상태가 변경되었을 때 발행되는 이벤트입니다.
    /// </summary>
    public event System.Action<TileHoverHintState> OnTileHoverHintChanged;

    public const int TargetingZoomMinSingleRange = 2;
    public const float TargetingZoomMultiplierMidSingle = 1.16f;
    public const float TargetingZoomMultiplierDefaultArea = 1.18f;
    public const float TargetingZoomMultiplierLongSingle = 1.25f;
    public const float TargetingZoomMultiplierWideOrLongArea = 1.28f;

    public const float LockOnZoomDeadzoneDistance = 5.0f;
    public const float LockOnZoomPerWorldUnit = 0.06f;
    public const float LockOnZoomMaxMultiplier = 1.35f;

    private Card _lastNotifiedTargetingCard;
    private Card _keyboardSelectedCard;
    private bool _isBattleCameraZoomActive;
    private bool _isTurnEnding;

    private Character _lockedFacingCharacter;
    private bool _hasLockedFacingCharacter;
    private bool _isHoveringLockedFacingTarget;
    private FacingLockState _lastNotifiedFacingLockState;
    private TileHoverHintState _lastNotifiedTileHoverHintState;

    /// <summary>
    /// 현재 시선 록온 상태인지 여부입니다. (적 유닛 전용)
    /// </summary>
    public bool IsFacingLocked => _lockedFacingCharacter != null && !_lockedFacingCharacter.isDead;

    /// <summary>
    /// 현재 시선이 록온된 적 캐릭터입니다. 록 오프 상태이면 null입니다.
    /// </summary>
    public Character LockedFacingCharacter =>
        (_lockedFacingCharacter != null && !_lockedFacingCharacter.isDead) ? _lockedFacingCharacter : null;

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
            bool isLocked = lockedChar != null;
            bool showIndicator = isLocked && controlState == PlayerControlState.Normal;
            return new FacingLockState(showIndicator, showIndicator ? lockedChar : null, showIndicator && _isHoveringLockedFacingTarget);
        }
    }

    /// <summary>
    /// 마지막으로 발행된 타일 호버 조작 힌트 상태입니다.
    /// </summary>
    public TileHoverHintState CurrentTileHoverHintState => _lastNotifiedTileHoverHintState;

    /// <summary>
    /// 록온 시 카메라가 포커스할 플레이어와 록온 대상 유닛의 중간 지점을 계산합니다.
    /// </summary>
    public static Vector3 ComputeLockOnCameraFocusPosition(Vector3 playerPos, Vector3 targetPos)
    {
        return (playerPos + targetPos) * 0.5f;
    }

    /// <summary>
    /// 플레이어와 록온 대상 유닛 간 수평 거리가 Deadzone을 초과하는지 판정하고 Cap 이내의 줌아웃 배율을 계산합니다.
    /// </summary>
    public static bool ShouldZoomOutForLockOn(Vector3 playerPos, Vector3 targetPos, out float zoomMultiplier)
    {
        float dx = targetPos.x - playerPos.x;
        float dz = targetPos.z - playerPos.z;
        float planarDistance = Mathf.Sqrt(dx * dx + dz * dz);

        if (planarDistance <= LockOnZoomDeadzoneDistance)
        {
            zoomMultiplier = 1f;
            return false;
        }

        float excessDistance = planarDistance - LockOnZoomDeadzoneDistance;
        zoomMultiplier = Mathf.Min(LockOnZoomMaxMultiplier, 1f + excessDistance * LockOnZoomPerWorldUnit);
        return true;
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
        int maxRange = card.GetEffectiveMaxDistance();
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
        OnTileHoverHintChanged = null;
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
        RefreshBattleCameraZoom();

        if (ReferenceEquals(_lastNotifiedTargetingCard, targetingCard))
        {
            return;
        }

        _lastNotifiedTargetingCard = targetingCard;
        OnTargetingStateChanged?.Invoke(targetingCard);
    }

    private void RefreshBattleCameraZoom()
    {
        Card targetingCard = ActiveTargetingCard;
        if (targetingCard != null && ShouldZoomOutForTargeting(targetingCard, out float targetingZoomMultiplier))
        {
            ApplyBattleCameraZoomMultiplier(targetingZoomMultiplier);
            return;
        }

        Character lockedChar = LockedFacingCharacter;
        if (lockedChar != null && controlledCharacter != null &&
            ShouldZoomOutForLockOn(controlledCharacter.transform.position, lockedChar.transform.position, out float lockOnZoomMultiplier))
        {
            ApplyBattleCameraZoomMultiplier(lockOnZoomMultiplier);
            return;
        }

        ResetBattleCameraZoomIfActive();
    }

    private void ApplyBattleCameraZoomMultiplier(float zoomMultiplier)
    {
        _isBattleCameraZoomActive = true;
        bool handledViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraZoomMultiplier(zoomMultiplier);
        if (!handledViaInput && CameraController.instance != null)
        {
            CameraController.instance.SetZoomMultiplier(zoomMultiplier);
        }
    }

    private void ResetBattleCameraZoomIfActive()
    {
        if (!_isBattleCameraZoomActive)
        {
            return;
        }

        _isBattleCameraZoomActive = false;
        bool handledViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraZoomReset();
        if (!handledViaInput && CameraController.instance != null)
        {
            CameraController.instance.ResetZoom();
        }
    }

    private void FocusCameraOnLockOnMidpoint()
    {
        Character lockedChar = LockedFacingCharacter;
        if (lockedChar == null || controlledCharacter == null)
        {
            return;
        }

        Vector3 midpoint = ComputeLockOnCameraFocusPosition(controlledCharacter.transform.position, lockedChar.transform.position);
        RequestBattleCameraFocus(midpoint);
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
            PlayerInputController.instance.OnRightClickEvent -= HandleRightClick;
            PlayerInputController.instance.OnPointerHoverEvent -= HandlePointerHover;
            PlayerInputController.instance.OnPointerHoverExitEvent -= HandlePointerHoverExit;
            PlayerInputController.instance.OnCancelEvent -= HandleCancelInput;
            PlayerInputController.instance.OnCardHotkeyEvent -= HandleCardHotkey;
            PlayerInputController.instance.OnEndTurnHotkeyEvent -= HandleEndTurnHotkey;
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

    public void OnBattleStart(int? battleSeed = null)
    {
        _isTurnEnding = false;
        int? deckSeed = null;
        if (battleSeed.HasValue)
        {
            deckSeed = unchecked((battleSeed.Value * 397) ^ 0x51F7D2A1);
            int targetSeed = unchecked((battleSeed.Value * 733) ^ 0x2C1B3C6D);
            _targetQuery?.SetRandomSeed(targetSeed);
        }

        if (player != null)
        {
            player.InitBattleDeck(deckSeed);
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
            _controlledCharacter.OnCharacterStaminaChanged -= HandleControlledCharacterStaminaChanged;
            _controlledCharacter.OnCharacterStaminaChanged += HandleControlledCharacterStaminaChanged;
            _controlledCharacter.OnCharacterStatChanged -= HandleControlledCharacterStatChanged;
            _controlledCharacter.OnCharacterStatChanged += HandleControlledCharacterStatChanged;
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
        _isTurnEnding = true;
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
        ClearTileHoverHint();
        _targetingPreviewer.ResetHoverCache();
        bonusDrawThisTurn = 0;
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        ResetBattleCameraZoomIfActive();

        UnsubscribeInputEvents();
        ActionQueueManager.OnGlobalBusyStateChanged -= HandleActionQueueBusyChanged;

        if (_controlledCharacter != null)
        {
            _controlledCharacter.eventBus.Remove<IOnBattleEnd>(this);
            _controlledCharacter.OnCharacterStateChanged -= HandleControlledCharacterStateChanged;
            _controlledCharacter.OnCharacterStaminaChanged -= HandleControlledCharacterStaminaChanged;
            _controlledCharacter.OnCharacterStatChanged -= HandleControlledCharacterStatChanged;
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
        _isTurnEnding = false;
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

        // 4. 전역 클릭, 단발 우클릭, 취소 및 전투 단축키 이벤트 구독
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.OnTouchClickEvent -= HandleGlobalClick;
            PlayerInputController.instance.OnTouchClickEvent += HandleGlobalClick;
            PlayerInputController.instance.OnRightClickEvent -= HandleRightClick;
            PlayerInputController.instance.OnRightClickEvent += HandleRightClick;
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
        }
        controlState = PlayerControlState.Normal;
        ClearFacingLock();
        ClearTileHoverHint();
        _targetingPreviewer.ResetHoverCache();
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        OnTurnActiveChanged?.Invoke(true);
        RefreshModelessMoveTiles();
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
    /// 현재 플레이어가 내 턴 기본(Modeless) 상태에서 즉시 타일 좌클릭 이동을 수행할 수 있는지 판정합니다.
    /// (Normal 상태, 턴 행동 가능, 1칸 이상 이동 가능한 스태미나 보유, 속박/고정/이동 봉쇄 아님, 실제 이동 가능한 인접 타일 1개 이상 존재)
    /// </summary>
    public bool CanMoveNow()
    {
        if (controlState != PlayerControlState.Normal || !CanPerformPlayerTurnAction() || playerMove == null)
        {
            return false;
        }

        if (controlledCharacter.IsVoluntaryMoveBlocked() ||
            controlledCharacter.GetAffordableMoveTiles() <= 0)
        {
            return false;
        }

        return playerMove.HasReachableTile();
    }

    /// <summary>
    /// 현재 플레이어가 내 턴 기본(Modeless) 상태에서 이동 가능 칸 표시를 복원할 수 있는지 판정합니다.
    /// (타깃팅·키보드 선택·UI 드래그 중이 아니고, 플레이어 턴 이동 가능 상태일 때만 true)
    /// </summary>
    public bool CanRestoreModelessMoveTiles()
    {
        if (_keyboardSelectedCard != null || UIDragInputGuard.IsAnyUIDragging)
        {
            return false;
        }

        return CanMoveNow();
    }

    /// <summary>
    /// 카드 호버·드래그·선택 미리보기 해제 후 선택/타깃팅 중인 카드가 없고
    /// 플레이어 이동 가능 상태라면 이동 가능 칸 표시를 즉시 복원합니다.
    /// </summary>
    public bool RestoreModelessMoveTilesIfApplicable()
    {
        if (!CanRestoreModelessMoveTiles())
        {
            return false;
        }

        RefreshModelessMoveTiles();
        return playerMove != null && playerMove.canMoveTiles != null && playerMove.canMoveTiles.Count > 0;
    }

    /// <summary>
    /// 내 턴 기본(Modeless) 상태에서 이동 가능 타일 범위와 인디케이터를 최신 상태로 동기화합니다.
    /// </summary>
    public void RefreshModelessMoveTiles()
    {
        if (playerMove != null)
        {
            if (CanMoveNow())
            {
                playerMove.CheckCanMoveTiles();
                if (playerMove.canMoveTiles == null || playerMove.canMoveTiles.Count == 0)
                {
                    playerMove.ClearCanMoveTiles();
                }
            }
            else
            {
                playerMove.ClearCanMoveTiles();
            }
        }

        OnMoveStatsRefreshRequested?.Invoke();
        OnActionInteractableRefreshRequested?.Invoke();
    }

    private void HandleControlledCharacterStateChanged(Character character, CharacterState state)
    {
        if (state == CharacterState.Idle)
        {
            RefreshModelessMoveTiles();
        }
        else
        {
            if (playerMove != null)
            {
                playerMove.ClearCanMoveTiles();
            }
            ClearTileHoverHint();
            OnActionInteractableRefreshRequested?.Invoke();
        }
    }

    private void HandleControlledCharacterStaminaChanged(Character character)
    {
        if (_isTurnEnding || !IsPlayerTurnActive() || controlState != PlayerControlState.Normal)
        {
            return;
        }

        RefreshModelessMoveTiles();
    }

    private void HandleControlledCharacterStatChanged(Character character, int statId)
    {
        if (statId != StatTargetRegistry.MoveStaminaCostId && statId != StatTargetRegistry.MaxStaminaId)
        {
            return;
        }

        if (_isTurnEnding || !IsPlayerTurnActive() || controlState != PlayerControlState.Normal)
        {
            return;
        }

        RefreshModelessMoveTiles();
    }

    private void HandleControlledCharacterEffectChanged(Effect effect)
    {
        RefreshModelessMoveTiles();
    }

    private void HandleActionQueueBusyChanged(bool isBusy)
    {
        if (isBusy)
        {
            if (playerMove != null)
            {
                playerMove.ClearCanMoveTiles();
            }
            ClearTileHoverHint();
            OnActionInteractableRefreshRequested?.Invoke();
        }
        else
        {
            RefreshModelessMoveTiles();
        }
    }

    public void OnTurnEnd()
    {
        _isTurnEnding = true;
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
        ClearTileHoverHint();
        _targetingPreviewer.ResetHoverCache();
        bonusDrawThisTurn = 0;

        _targetingPreviewer.ClearTargetingHighlights();
        SetKeyboardSelectedCard(null);
        NotifyTargetingStateChanged(null);
        ResetBattleCameraZoomIfActive();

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

        _isTurnEnding = true;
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
        ClearTileHoverHint();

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
    public void UseCard(Card card, List<Character> targets, Vector2Int targetPosition, LookDirection? restoreFacingOnCancel = null)
    {
        _targetingPreviewer.ClearDamagePreviews();
        SetKeyboardSelectedCard(null);
        // 즉시 실행하지 않고 액션 큐에 위임
        CardPlayAction playAction = new CardPlayAction(controlledCharacter, card, targets, targetPosition, restoreFacingOnCancel);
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
            // 수동 지정형: 타겟팅 모드로 진입 (이동 가능 타일 인디케이터와 타일 호버 힌트는 일시 숨김)
            if (playerMove != null)
            {
                playerMove.ClearCanMoveTiles();
            }
            ClearTileHoverHint();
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
    /// 입력 컨트롤러의 취소(ESC/단발 우클릭) 이벤트 수신 시 호출됩니다.
    /// - ESC: 모달 팝업 닫기(선행) > 타깃팅 취소 > 키보드 카드 선택 취소 > 시선 록온 해제 순으로 처리합니다.
    /// - 단발 우클릭: 카드 선택(타깃팅 또는 키보드 카드 선택)만 최우선 취소하고 ConsumeCancel()을 호출합니다.
    ///   (카드 미선택 상태의 단발 우클릭은 소비하지 않아 HandleRightClick에서 제자리 회전 + 록온 해제로 처리됩니다.)
    /// </summary>
    private void HandleCancelInput()
    {
        // 카드 등 UI 드래그 진행 중이거나 동일 프레임에 드래그/취소가 소비된 경우 전투 취소 개입 차단
        if (UIDragInputGuard.IsAnyUIDragging ||
            UIDragInputGuard.WasDragCanceledThisFrame ||
            (PlayerInputController.HasInstance && PlayerInputController.instance.WasCancelConsumed))
        {
            return;
        }

        bool isEscapeCancel = PlayerInputController.HasInstance && PlayerInputController.instance.IsEscapeCancel;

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

        bool hasCardSelectionCancelTarget = controlState == PlayerControlState.TargetSelection || _keyboardSelectedCard != null;

        if (!isEscapeCancel)
        {
            if (!hasCardSelectionCancelTarget)
            {
                return;
            }

            if (PlayerInputController.HasInstance)
            {
                PlayerInputController.instance.ConsumeCancel();
            }

            CancelCurrentState();
            return;
        }

        if (HasActiveBattleCancelTarget && PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.ConsumeCancel();
        }

        CancelCurrentState();
    }

    /// <summary>
    /// 현재 조작 상태(타겟팅 모드, 키보드 카드 선택, 시선 록온) 취소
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
                RestoreModelessMoveTilesIfApplicable();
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

        controlState = PlayerControlState.Normal;
        NotifyFacingLockStateChanged();
        NotifyTargetingStateChanged(null);
        RefreshModelessMoveTiles();
        OnCardPlayabilityRefreshRequested?.Invoke();
    }

    /// <summary>
    /// 전투 이동 완료 시 호출되어 기존 시선 록온 자동 회전·카메라 중간 지점 포커스/줌을 갱신하고,
    /// 잔여 이동력 및 도달 가능 타일에 맞춰 Modeless 이동 가능 타일 인디케이터를 재계산합니다.
    /// 취소·턴 종료·전투 종료 등으로 토큰이 무효화된 지연 콜백은 즉시 무시합니다.
    /// </summary>
    public void HandleBattleMoveCompleted(int moveToken)
    {
        if (moveToken != _moveRequestToken || controlState != PlayerControlState.Normal)
        {
            return;
        }

        // 이동 완료 시 기존 시선 록온 유지 및 록온 대상 방향으로 자동 회전 + 중간 지점 포커스/줌 갱신
        ReapplyOrClearFacingLockAfterMove();

        RefreshModelessMoveTiles();
        OnCardPlayabilityRefreshRequested?.Invoke();
    }

    private void ReapplyOrClearFacingLockAfterMove()
    {
        PruneInvalidFacingLock();
        if (!IsFacingLocked)
        {
            return;
        }

        if (_lockedFacingCharacter != null)
        {
            TryRotatePlayerTowardCharacter(_lockedFacingCharacter);
            NotifyFacingLockStateChanged(force: true);
            FocusCameraOnLockOnMidpoint();
            RefreshBattleCameraZoom();
        }
    }

    /// <summary>
    /// 내 턴 기본(Normal) 상태에서 플레이어 캐릭터의 시선을 자유 회전/록온할 수 있는 상태인지 판정합니다.
    /// </summary>
    private bool CanRotatePlayerFacing()
    {
        if (controlState != PlayerControlState.Normal) return false;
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

    private bool IsLockableEnemyCharacter(Character candidate)
    {
        if (candidate == null || candidate.isDead || controlledCharacter == null || ReferenceEquals(candidate, controlledCharacter))
        {
            return false;
        }

        return controlledCharacter.IsHostileTo(candidate);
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

    private void NotifyTileHoverHintChanged(TileHoverHintState nextState, bool force = false)
    {
        if (!force && nextState.EqualsState(_lastNotifiedTileHoverHintState))
        {
            return;
        }

        _lastNotifiedTileHoverHintState = nextState;
        OnTileHoverHintChanged?.Invoke(nextState);
    }

    private void ClearTileHoverHint()
    {
        if (_lastNotifiedTileHoverHintState.HintType != TileHoverHintType.None)
        {
            NotifyTileHoverHintChanged(default, force: true);
        }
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
        if (_hasLockedFacingCharacter && (_lockedFacingCharacter == null || _lockedFacingCharacter.isDead))
        {
            ClearFacingLock();
        }
    }

    /// <summary>
    /// 현재 활성화된 시선 록온 상태를 해제(록 오프)하고 록온 줌아웃을 원래 줌으로 복귀시킵니다.
    /// </summary>
    public void ClearFacingLock()
    {
        UnsubscribeLockedCharacterEvents();
        bool hadState = _hasLockedFacingCharacter || _isHoveringLockedFacingTarget;
        _lockedFacingCharacter = null;
        _hasLockedFacingCharacter = false;
        _isHoveringLockedFacingTarget = false;

        if (hadState || _lastNotifiedFacingLockState.IsLocked)
        {
            NotifyFacingLockStateChanged();
        }

        RefreshBattleCameraZoom();
    }

    /// <summary>
    /// 지정된 적 캐릭터에 시선을 록온합니다. 대상이 이동하면 시선·중간 지점 포커스·줌도 함께 추적하며, 사망 시 자동 해제됩니다.
    /// </summary>
    public bool LockFacingOnCharacter(Character target)
    {
        if (!IsLockableEnemyCharacter(target) || !TryRotatePlayerTowardCharacter(target))
        {
            return false;
        }

        UnsubscribeLockedCharacterEvents();
        _lockedFacingCharacter = target;
        _hasLockedFacingCharacter = true;
        _isHoveringLockedFacingTarget = false;

        target.OnCharacterStateChanged -= HandleLockedCharacterStateChanged;
        target.OnCharacterStateChanged += HandleLockedCharacterStateChanged;
        if (target.characterMove != null)
        {
            target.characterMove.OnTileChanged -= HandleLockedCharacterTileChanged;
            target.characterMove.OnTileChanged += HandleLockedCharacterTileChanged;
        }

        NotifyFacingLockStateChanged(force: true);
        FocusCameraOnLockOnMidpoint();
        RefreshBattleCameraZoom();
        return true;
    }

    /// <summary>
    /// 내 턴 기본 상태에서 플레이어 캐릭터를 지정된 타일 방향으로 회전시킵니다.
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

    /// <summary>
    /// 내 턴 기본 상태에서 플레이어 캐릭터를 지정된 월드 좌표 방향으로 회전시킵니다.
    /// </summary>
    public bool TryRotatePlayerTowardWorldPoint(Vector3 worldPoint)
    {
        if (!CanRotatePlayerFacing())
        {
            return false;
        }

        Vector3 diff = worldPoint - controlledCharacter.transform.position;
        diff.y = 0f;
        if (diff.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        controlledCharacter.characterMove.SetFacingDirection(CharacterMove.GetDirectionFromVector(diff), true);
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
        FocusCameraOnLockOnMidpoint();
        RefreshBattleCameraZoom();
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
    /// 기본(Modeless) 상태 및 타깃팅 모드 중 마우스 커서 이동에 따라 이동 루트 미리보기, 록온 호버 해제 암시,
    /// 타일 호버 조작 힌트 또는 폭발 범위(AoE) 타일·피격 예정 유닛 하이라이트를 갱신합니다.
    /// </summary>
    private void HandlePointerHover(Vector2 screenPos)
    {
        if (controlState == PlayerControlState.Normal)
        {
            HandleNormalModePointerHover(screenPos);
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
            int minDistance = activeCardForTargeting.GetEffectiveMinDistance();
            int maxDistance = activeCardForTargeting.GetEffectiveMaxDistance();
            isInRange = distance >= minDistance && distance <= maxDistance;
        }

        if (isInRange && hoveredTile != null && GameMap.current != null)
        {
            // 유효 사거리 내 타일이면 사거리(R) 유지 + 해당 타일 중심 폭발 범위(G) 실시간 표시
            LookDirection facing = (controlledCharacter != null && controlledCharacter.characterMove != null)
                ? controlledCharacter.characterMove.facingDirection
                : LookDirection.East;
            CharacterFaction? casterFaction = controlledCharacter != null ? (CharacterFaction?)controlledCharacter.faction : null;
            GameMap.current.ShowCardAoE(playerCoord, hoveredCoord, activeCardForTargeting, facing, casterFaction);
        }
        else if (GameMap.current != null)
        {
            // 사거리 밖이거나 타일이 없으면 사거리만 유지 표시 (강화 사거리 반영)
            GameMap.current.ShowCardRange(playerCoord, activeCardForTargeting);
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

        // 커서가 UI 위에 있거나 월드 호버가 차단된 경우 이동 미리보기·록온 해제 암시·타일 호버 힌트를 모두 정리
        if ((PlayerInputController.HasInstance && PlayerInputController.instance.IsPointerHoverBlocked) ||
            (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
        {
            if (playerMove != null)
            {
                playerMove.ClearMoveRoutePreview();
            }
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            ClearTileHoverHint();
            return;
        }

        if (controlledCharacter == null ||
            controlledCharacter.isDead ||
            controlledCharacter.currentState != CharacterState.Idle ||
            (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy) ||
            !IsPlayerTurnActive())
        {
            if (playerMove != null)
            {
                playerMove.ClearMoveRoutePreview();
            }
            if (_isHoveringLockedFacingTarget)
            {
                _isHoveringLockedFacingTarget = false;
                NotifyFacingLockStateChanged();
            }
            ClearTileHoverHint();
            return;
        }

        Tile hoveredTile = _worldPicker.GetTileFromScreenPosition(screenPos);
        HandleModelessHoverTile(hoveredTile, screenPos);
        UpdateFacingLockHoverState(hoveredTile);
    }

    /// <summary>
    /// 내 턴 기본(Modeless) 상태에서 지정된 호버 타일에 대한 이동 루트 미리보기와 타일 조작 힌트 유형을 갱신합니다.
    /// </summary>
    public void HandleModelessHoverTile(Tile hoveredTile, Vector2 screenPos = default)
    {
        if (controlState != PlayerControlState.Normal)
        {
            ClearTileHoverHint();
            return;
        }

        if (controlledCharacter == null ||
            controlledCharacter.isDead ||
            controlledCharacter.currentState != CharacterState.Idle ||
            (ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy))
        {
            if (playerMove != null)
            {
                playerMove.ClearMoveRoutePreview();
            }
            ClearTileHoverHint();
            return;
        }

        if (playerMove != null)
        {
            playerMove.UpdateMoveRoutePreview(hoveredTile);
        }

        TileHoverHintType hintType = ResolveTileHoverHintType(hoveredTile);
        if (hintType == TileHoverHintType.None)
        {
            ClearTileHoverHint();
        }
        else if (hintType == TileHoverHintType.MovableTile)
        {
            int steps = (playerMove != null && playerMove.CurrentPreviewPath != null)
                ? playerMove.CurrentPreviewPath.Count
                : 0;
            int moveCost = controlledCharacter.CalculateMoveStaminaCost(steps);
            int remaining = Mathf.Max(0, controlledCharacter.CurStaminaInt - moveCost);
            TurnEndStaminaInfo turnEndInfo = controlledCharacter.CalculateTurnEndStaminaForRemaining(remaining);
            float carried = Character.ComputeCarriedStamina(remaining, controlledCharacter.overflowStamina, in turnEndInfo);
            int carryInt = Mathf.FloorToInt(Mathf.Max(0f, carried) + Character.StaminaBoundaryEpsilon);
            NotifyTileHoverHintChanged(new TileHoverHintState(hintType, screenPos, hoveredTile, steps, moveCost, remaining, carryInt));
        }
        else
        {
            NotifyTileHoverHintChanged(new TileHoverHintState(hintType, screenPos, hoveredTile));
        }
    }

    /// <summary>
    /// 지정된 호버 타일에 표시할 조작 힌트 유형을 판정합니다.
    /// - 이동 가능 타일: [L] 이동 (비용/잔여/이월) · [R] 회전
    /// - 적 타일: [L] 록온 · [R] 회전
    /// - 그 외 이동 불가 타일(본인 타일 제외): [R] 회전
    /// </summary>
    public TileHoverHintType ResolveTileHoverHintType(Tile hoveredTile)
    {
        if (hoveredTile == null || controlledCharacter == null || controlledCharacter.isDead)
        {
            return TileHoverHintType.None;
        }

        Tile playerTile = controlledCharacter.characterMove != null
            ? controlledCharacter.characterMove.GetCurrentTile()
            : null;
        if (playerTile != null && ReferenceEquals(hoveredTile, playerTile))
        {
            return TileHoverHintType.None;
        }

        if (playerMove != null &&
            playerMove.canMoveTiles != null &&
            playerMove.canMoveTiles.Contains(hoveredTile) &&
            controlledCharacter.GetAffordableMoveTiles() > 0 &&
            !controlledCharacter.IsVoluntaryMoveBlocked())
        {
            return TileHoverHintType.MovableTile;
        }

        Character hoveredChar = ResolveNormalModeTargetCharacter(hoveredTile);
        if (IsLockableEnemyCharacter(hoveredChar))
        {
            return TileHoverHintType.EnemyTile;
        }

        return TileHoverHintType.UnmovableTile;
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

        if (_isHoveringLockedFacingTarget != isHoveringLocked)
        {
            _isHoveringLockedFacingTarget = isHoveringLocked;
            NotifyFacingLockStateChanged();
        }
    }

    private void HandlePointerHoverExit()
    {
        if (_isHoveringLockedFacingTarget)
        {
            _isHoveringLockedFacingTarget = false;
            NotifyFacingLockStateChanged();
        }

        if (playerMove != null)
        {
            playerMove.ClearMoveRoutePreview();
        }

        ClearTileHoverHint();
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

    /// <summary>
    /// 내 턴 + 카드 미선택 기본 상태에서 단발 우클릭 시 커서/타일 방향을 향해 제자리 회전하고,
    /// 단발 회전이 확정되면 기존 시선 록온을 자동 해제합니다.
    /// </summary>
    private void HandleRightClick(Vector2 screenPos)
    {
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (controlState != PlayerControlState.Normal || !CanRotatePlayerFacing())
        {
            return;
        }

        if (!IsPlayerTurnActive())
        {
            return;
        }

        Tile targetTile = _worldPicker.GetTileFromScreenPosition(screenPos);
        bool rotated = false;

        if (targetTile != null)
        {
            rotated = TryRotatePlayerTowardTile(targetTile);
        }
        else if (Camera.main != null && controlledCharacter != null)
        {
            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            Plane playerPlane = new Plane(Vector3.up, new Vector3(0f, controlledCharacter.transform.position.y, 0f));
            if (playerPlane.Raycast(ray, out float enter) && enter >= 0f)
            {
                rotated = TryRotatePlayerTowardWorldPoint(ray.GetPoint(enter));
            }
        }

        if (rotated && IsFacingLocked)
        {
            ClearFacingLock();
        }
    }

    private void HandleEnemyLockClick(Tile targetTile, Tile playerTile)
    {
        PruneInvalidFacingLock();

        if (targetTile == null)
        {
            // 맵 바깥 빈 공간 클릭 시 록온 해제
            if (IsFacingLocked)
            {
                ClearFacingLock();
            }
            return;
        }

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

            // 적(유닛)이 있는 타일만 좌클릭 록온 허용
            if (IsLockableEnemyCharacter(clickedChar))
            {
                if (ReferenceEquals(_lockedFacingCharacter, clickedChar))
                {
                    ClearFacingLock();
                }
                else
                {
                    LockFacingOnCharacter(clickedChar);
                }
            }
            return;
        }

        if (playerTile != null && ReferenceEquals(targetTile, playerTile))
        {
            if (IsFacingLocked)
            {
                ClearFacingLock();
            }
        }
        // 벽/빈 이동 불가 타일 좌클릭은 록온을 허용하지 않아 오조작을 방지합니다.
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
            if (targetTile == null)
            {
                if (IsFacingLocked)
                {
                    ClearFacingLock();
                }
                return;
            }

            // 1순위: 내 턴 기본(Modeless) 상태에서 이동 가능 타일 좌클릭 시 즉시 이동 실행
            if (playerMove != null &&
                playerMove.canMoveTiles != null &&
                playerMove.canMoveTiles.Contains(targetTile) &&
                CanMoveNow())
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
                    ClearTileHoverHint();
                    OnMoveStatsRefreshRequested?.Invoke();

                    postStartReady = true;
                    if (pendingSyncCompletion)
                    {
                        HandleBattleMoveCompleted(moveToken);
                    }
                    return;
                }
            }

            // 2순위: 적 유닛 타일 한정 록온 토글 (벽/빈 이동 불가 타일 록온 금지)
            HandleEnemyLockClick(targetTile, playerTile);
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
                            int minDistance = activeCardForTargeting.GetEffectiveMinDistance();
                            int maxDistance = activeCardForTargeting.GetEffectiveMaxDistance();

                            if (distance >= minDistance && distance <= maxDistance)
                            {
                                TargetType targetType = activeCardForTargeting.cardData != null ? activeCardForTargeting.cardData.parsedTargetType : TargetType.SingleEnemy;
                                ITargetingStrategy strategy = GetTargetingStrategy(targetType);

                                LookDirection? preCastFacing = (controlledCharacter != null && controlledCharacter.characterMove != null)
                                    ? (LookDirection?)controlledCharacter.characterMove.facingDirection
                                    : null;
                                if (strategy.TryCollectTargetsOnTileClicked(this, activeCardForTargeting, targetTile, out List<Character> targets, out Vector2Int targetPos))
                                {
                                    UseCard(activeCardForTargeting, targets, targetPos, preCastFacing);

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

