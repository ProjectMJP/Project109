using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 전투 중 화면 하단에 표시되는 메인 전투 UI 컨테이너입니다.
/// 하위 UI로 BattleHandPanel(손패/덱), 턴 종료 버튼, 타깃팅 프리뷰, 시선 록온 인디케이터,
/// 타일 호버 조작 힌트 UI를 소유하며 PlayerBattleController와의 조작 상태 동기화를 총괄합니다.
/// </summary>
public class BattleUIPanel : UIPanelBase
{
    [Header("Sub Panels")]
    [SerializeField] private BattleHandPanel battleHandPanel;

    [Header("Turn End")]
    [SerializeField] private UnityEngine.UI.Button endTurnButton;
    [SerializeField] private GameObject endTurnHotkeyBadgeObject;
    [SerializeField] private TMPro.TextMeshProUGUI endTurnHotkeyBadgeText;

    [Header("Player Stamina Display")]
    [SerializeField] private GameObject staminaBadgeContainer;
    [SerializeField] private UnityEngine.UI.Image staminaBadgeImage;
    [SerializeField] private TMPro.TextMeshProUGUI staminaValueText;
    [SerializeField] private Color staminaNormalColor = Color.white;
    [SerializeField] private Color staminaPreviewColor = new Color(0.55f, 0.96f, 1f, 1f);

    [Header("Targeting Preview")]
    [SerializeField] private GameObject targetingPreviewContainer;
    [SerializeField] private CardUI targetingPreviewCardUI;
    [SerializeField] private UnityEngine.UI.Button cancelTargetingButton;

    [Header("Facing Lock Indicator")]
    [SerializeField] private BattleFacingLockIndicator facingLockIndicator;

    [Header("Tile Hover Hint")]
    [SerializeField] private BattleTileHoverHintUI tileHoverHintUI;

    [Header("Move Path Cost Overlay")]
    [SerializeField] private BattleMovePathCostOverlayUI movePathCostOverlayUI;

    public BattleHandPanel HandPanel => battleHandPanel;
    public BattleFacingLockIndicator FacingLockIndicator => facingLockIndicator;
    public BattleTileHoverHintUI TileHoverHintUI => tileHoverHintUI;
    public BattleMovePathCostOverlayUI MovePathCostOverlayUI => movePathCostOverlayUI;
    public UnityEngine.UI.Button EndTurnButton => endTurnButton;
    public GameObject StaminaBadgeContainer => staminaBadgeContainer;
    public TMPro.TextMeshProUGUI StaminaValueText => staminaValueText;
    public GameObject TargetingPreviewContainer => targetingPreviewContainer;
    public CardUI TargetingPreviewCardUI => targetingPreviewCardUI;
    public UnityEngine.UI.Button CancelTargetingButton => cancelTargetingButton;
    public bool IsTargetingActive => _isTargetingActive;
    public bool ShowHotkeyHints => HotkeyHintSettings.ShowHotkeyHints;
    public string CurrentEndTurnHotkeyHintText => (endTurnHotkeyBadgeObject != null && endTurnHotkeyBadgeObject.activeSelf && endTurnHotkeyBadgeText != null) ? endTurnHotkeyBadgeText.text : string.Empty;

    public override bool DestroyOnClose => false;
    public override bool CanCloseByCancel => false;

    private Player _boundPlayer;
    private PlayerBattleController _controller;
    private Character _boundCharacter;
    private BattlePointerHoverForwarder _endTurnHoverForwarder;
    private TMPro.TextMeshProUGUI _endTurnButtonText;
    private string _baseEndTurnButtonLabel;
    private bool _isTurnActive = false;
    private bool _isTargetingActive = false;
    private bool _isEndTurnHovered = false;
    private bool _isTileMoveHovered = false;
    private int _tileMoveHoverCost = 0;
    private int _tileMoveHoverRemaining = 0;
    private int _lastDisplayedStamina = int.MinValue;
    private int _lastDisplayedPreviewStamina = int.MinValue;
    private int _lastDisplayedMoveCost = int.MinValue;
    private bool _lastDisplayedHoverState = false;

    /// <summary>
    /// 턴 종료 버튼의 포인터 진입/이탈을 감지하여 타임라인 패널 및 스태미나 미리보기에 호버 상태를 전달하는 경량 포워더입니다.
    /// </summary>
    private void Awake()
    {
        uiLayerType = UILayerType.Top;
        blockWorldInput = false;

        // 프리팹 직렬화 필드 유효성 검증 (Fail-Fast)
        if (battleHandPanel == null)
        {
            Debug.LogError("[BattleUIPanel] battleHandPanel이 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
        }

        // Modeless UX 개편: 레거시 BattleMovePanel 자식이 남아있다면 비활성화
        Transform legacyMovePanel = transform.Find("BattleMovePanel");
        if (legacyMovePanel != null)
        {
            legacyMovePanel.gameObject.SetActive(false);
        }

        if (tileHoverHintUI != null)
        {
            tileHoverHintUI.Hide();
        }

        if (movePathCostOverlayUI != null)
        {
            movePathCostOverlayUI.Hide();
        }

        if (facingLockIndicator == null)
        {
            Debug.LogWarning("[BattleUIPanel] facingLockIndicator가 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
        }
        else
        {
            facingLockIndicator.Hide();
        }

        if (endTurnButton == null)
        {
            Debug.LogError("[BattleUIPanel] endTurnButton이 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
        }
        else
        {
            RefreshEndTurnHotkeyHint();
        }

        if (targetingPreviewContainer != null)
        {
            targetingPreviewContainer.SetActive(false);

            if (targetingPreviewCardUI == null)
            {
                Debug.LogError("[BattleUIPanel] targetingPreviewCardUI가 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
            }

            if (cancelTargetingButton == null)
            {
                Debug.LogError("[BattleUIPanel] cancelTargetingButton이 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
            }
        }
        else
        {
            Debug.LogWarning("[BattleUIPanel] targetingPreviewContainer가 바인딩되지 않았습니다.", this);
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        if (battleHandPanel != null)
        {
            battleHandPanel.gameObject.SetActive(true);

            if (_controller != null)
            {
                battleHandPanel.BindBattleController(_controller);
            }
        }

        if (endTurnButton != null)
        {
            endTurnButton.onClick.RemoveAllListeners();
            endTurnButton.onClick.AddListener(HandleEndTurnClicked);

            if (_endTurnHoverForwarder == null)
            {
                _endTurnHoverForwarder = endTurnButton.GetComponent<BattlePointerHoverForwarder>();
            }
            if (_endTurnHoverForwarder != null)
            {
                _endTurnHoverForwarder.Bind(endTurnButton, HandleEndTurnHoverChanged);
            }
            else
            {
                Debug.LogError("[BattleUIPanel] endTurnButton에 필수 BattlePointerHoverForwarder 컴포넌트가 누락되었습니다. BattleUIPanel.prefab을 확인하세요.", endTurnButton);
            }
        }

        if (cancelTargetingButton != null)
        {
            cancelTargetingButton.onClick.RemoveAllListeners();
            cancelTargetingButton.onClick.AddListener(HandleCancelTargetingClicked);
        }

        SubscribeControllerEvents(_controller);

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandlePlayerStaminaChanged;
            _boundCharacter.OnCharacterStaminaChanged += HandlePlayerStaminaChanged;
        }

        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged += HandleShowHotkeyHintsChanged;

        // 패널 활성화 시 현재 턴·행동 가능 여부에 따라 버튼 상태 동기화
        _isTurnActive = _controller != null && _controller.IsPlayerTurnActive();
        _isEndTurnHovered = false;
        HandleTargetingStateChanged(_controller != null ? _controller.ActiveTargetingCard : null);
        HandleTileHoverHintChanged(_controller != null ? _controller.CurrentTileHoverHintState : default);
        RefreshEndTurnHotkeyHint();
        RefreshActionInteractableState();
        RefreshPlayerStaminaDisplay(force: true);
    }

    public override void OnClose()
    {
        // 자식 BattleHandPanel의 카드 UI 풀 반환(SetParent)은 부모 SetActive(false) 이전에 선행 수행
        if (battleHandPanel != null)
        {
            battleHandPanel.OnClose();
        }

        _isEndTurnHovered = false;
        _isTileMoveHovered = false;
        _tileMoveHoverCost = 0;
        _tileMoveHoverRemaining = 0;
        HandleTargetingStateChanged(null);
        HandleFacingLockStateChanged(default);
        HandleTileHoverHintChanged(default);

        if (BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetEndTurnHoverPreview(false);
            BattleTimelinePanel.Instance.ClearMoveHoverPreview();
        }

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.ClearStaminaCostPreview();
        }

        if (movePathCostOverlayUI != null)
        {
            movePathCostOverlayUI.Hide();
        }

        base.OnClose();
    }

    protected override void OnDisable()
    {
        base.OnDisable();

        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;

        if (endTurnButton != null)
        {
            endTurnButton.onClick.RemoveAllListeners();
        }

        if (cancelTargetingButton != null)
        {
            cancelTargetingButton.onClick.RemoveListener(HandleCancelTargetingClicked);
        }

        UnsubscribeControllerEvents(_controller);

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandlePlayerStaminaChanged;
        }

        _isEndTurnHovered = false;
        _isTileMoveHovered = false;
        _tileMoveHoverCost = 0;
        _tileMoveHoverRemaining = 0;
        HandleTargetingStateChanged(null);
        HandleFacingLockStateChanged(default);
        HandleTileHoverHintChanged(default);

        if (BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetEndTurnHoverPreview(false);
            BattleTimelinePanel.Instance.ClearMoveHoverPreview();
        }

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.ClearStaminaCostPreview();
        }

        if (movePathCostOverlayUI != null)
        {
            movePathCostOverlayUI.Hide();
        }
    }

    private void OnDestroy()
    {
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;

        UnsubscribeControllerEvents(_controller);

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandlePlayerStaminaChanged;
        }
    }

    private void SubscribeControllerEvents(PlayerBattleController controller)
    {
        if (controller == null)
        {
            return;
        }

        UnsubscribeControllerEvents(controller);
        controller.OnTargetingStateChanged += HandleTargetingStateChanged;
        controller.OnTurnActiveChanged += SetTurnActive;
        controller.OnActionInteractableRefreshRequested += RefreshActionInteractableState;
        controller.OnCardPlayabilityRefreshRequested += RefreshCardPlayability;
        controller.OnFacingLockStateChanged += HandleFacingLockStateChanged;
        controller.OnTileHoverHintChanged += HandleTileHoverHintChanged;
    }

    private void UnsubscribeControllerEvents(PlayerBattleController controller)
    {
        if (controller == null)
        {
            return;
        }

        controller.OnTargetingStateChanged -= HandleTargetingStateChanged;
        controller.OnTurnActiveChanged -= SetTurnActive;
        controller.OnActionInteractableRefreshRequested -= RefreshActionInteractableState;
        controller.OnCardPlayabilityRefreshRequested -= RefreshCardPlayability;
        controller.OnFacingLockStateChanged -= HandleFacingLockStateChanged;
        controller.OnTileHoverHintChanged -= HandleTileHoverHintChanged;
    }

    private void HandleTileHoverHintChanged(TileHoverHintState state)
    {
        bool showTileMovePreview = state.IsVisible && _isTurnActive && !_isTargetingActive && state.HasMoveCostPreview;
        bool previewStateChanged =
            _isTileMoveHovered != showTileMovePreview ||
            _tileMoveHoverCost != (showTileMovePreview ? state.MoveStaminaCost : 0) ||
            _tileMoveHoverRemaining != (showTileMovePreview ? state.RemainingStaminaAfterMove : 0);

        _isTileMoveHovered = showTileMovePreview;
        _tileMoveHoverCost = showTileMovePreview ? state.MoveStaminaCost : 0;
        _tileMoveHoverRemaining = showTileMovePreview ? state.RemainingStaminaAfterMove : 0;

        if (BattleTimelinePanel.Instance != null)
        {
            if (showTileMovePreview)
            {
                BattleTimelinePanel.Instance.SetMoveHoverPreview(_tileMoveHoverCost);
            }
            else
            {
                BattleTimelinePanel.Instance.ClearMoveHoverPreview();
            }
        }

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            if (showTileMovePreview && _boundCharacter != null)
            {
                BattleSideUnitHUDPanel.Instance.SetStaminaCostPreview(_boundCharacter, _tileMoveHoverCost);
            }
            else
            {
                BattleSideUnitHUDPanel.Instance.ClearStaminaCostPreview();
            }
        }

        if (movePathCostOverlayUI != null)
        {
            if (showTileMovePreview && _controller != null && _controller.PlayerMove != null && _boundCharacter != null)
            {
                movePathCostOverlayUI.ShowPath(_controller.PlayerMove.CurrentPreviewPath, _boundCharacter.CurrentMoveStaminaCost);
            }
            else
            {
                movePathCostOverlayUI.Hide();
            }
        }

        if (previewStateChanged)
        {
            RefreshPlayerStaminaDisplay(force: false);
        }

        if (tileHoverHintUI == null)
        {
            return;
        }

        if (!state.IsVisible || !_isTurnActive || _isTargetingActive)
        {
            tileHoverHintUI.Hide();
            return;
        }

        tileHoverHintUI.ApplyState(state);
    }

    private void HandleFacingLockStateChanged(FacingLockState state)
    {
        if (facingLockIndicator == null)
        {
            return;
        }

        if (!state.IsLocked || !BattleFacingLockIndicator.IsEnabled)
        {
            facingLockIndicator.Hide();
            return;
        }

        facingLockIndicator.ApplyState(state);
    }

    /// <summary>
    /// 턴 종료 버튼의 활성화/비활성화 상태를 설정합니다.
    /// </summary>
    public void SetEndTurnInteractable(bool interactable)
    {
        if (endTurnButton != null)
        {
            endTurnButton.interactable = interactable;
        }

        if (!interactable)
        {
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.SetEndTurnHoverPreview(false);
            }

            if (_isEndTurnHovered)
            {
                _isEndTurnHovered = false;
                RefreshPlayerStaminaDisplay(force: true);
            }
        }
    }

    /// <summary>
    /// 플레이어의 턴 활성화 여부에 따라 턴 종료 버튼 및 모드 전환 버튼을 활성화/비활성화하고,
    /// 턴이 끝났을 경우 즉시 카드(손패) 모드로 강제 복구합니다.
    /// </summary>
    public void SetTurnActive(bool isActive)
    {
        _isTurnActive = isActive;

        if (!isActive)
        {
            _isEndTurnHovered = false;
        }

        if (!isActive && _isTargetingActive)
        {
            HandleTargetingStateChanged(null);
        }

        RefreshActionInteractableState();
        RefreshPlayerStaminaDisplay(force: true);

        if (!isActive)
        {
            HandleTileHoverHintChanged(default);
        }
    }

    private void HandleEndTurnHoverChanged(bool isHovered)
    {
        bool effectiveHover = isHovered && _isTurnActive && endTurnButton != null && endTurnButton.interactable;
        if (_isEndTurnHovered == effectiveHover)
        {
            return;
        }

        _isEndTurnHovered = effectiveHover;
        RefreshPlayerStaminaDisplay(force: true);
    }

    private void HandlePlayerStaminaChanged(Character character)
    {
        RefreshPlayerStaminaDisplay(force: false);
    }

    /// <summary>
    /// 턴 종료 버튼 상단의 플레이어 현재 스태미나(및 턴 종료 버튼 호버 시 예상 이월 스태미나) 표시를 갱신합니다.
    /// </summary>
    public void RefreshPlayerStaminaDisplay(bool force = false)
    {
        if (staminaValueText == null)
        {
            return;
        }

        if (_boundCharacter == null)
        {
            if (force || _lastDisplayedStamina != int.MinValue)
            {
                staminaValueText.text = string.Empty;
                staminaValueText.color = staminaNormalColor;
                _lastDisplayedStamina = int.MinValue;
                _lastDisplayedPreviewStamina = int.MinValue;
                _lastDisplayedMoveCost = int.MinValue;
                _lastDisplayedHoverState = false;
            }
            return;
        }

        int currentStaminaInt = _boundCharacter.CurStaminaInt;
        bool showEndTurnPreview = _isEndTurnHovered && _isTurnActive && endTurnButton != null && endTurnButton.interactable;
        bool showTileMovePreview = !showEndTurnPreview && _isTileMoveHovered && _isTurnActive && !_isTargetingActive;

        if (showEndTurnPreview || showTileMovePreview)
        {
            int previewStaminaInt;
            int displayedMoveCost;
            if (showEndTurnPreview)
            {
                EventStructs.TurnEndStaminaInfo turnEndInfo = _boundCharacter.CalculateTurnEndStamina();
                float carriedStamina = Character.ComputeCarriedStamina(_boundCharacter.curStamina, _boundCharacter.overflowStamina, in turnEndInfo);
                previewStaminaInt = Mathf.FloorToInt(Mathf.Max(0f, carriedStamina) + Character.StaminaBoundaryEpsilon);
                displayedMoveCost = 0;
            }
            else
            {
                previewStaminaInt = Mathf.Max(0, _tileMoveHoverRemaining);
                displayedMoveCost = _tileMoveHoverCost;
            }

            if (!force &&
                _lastDisplayedHoverState &&
                _lastDisplayedStamina == currentStaminaInt &&
                _lastDisplayedPreviewStamina == previewStaminaInt &&
                _lastDisplayedMoveCost == displayedMoveCost)
            {
                return;
            }

            staminaValueText.text = displayedMoveCost > 0
                ? $"{currentStaminaInt} → {previewStaminaInt} (-{displayedMoveCost})"
                : $"{currentStaminaInt} → {previewStaminaInt}";
            staminaValueText.color = staminaPreviewColor;
            _lastDisplayedStamina = currentStaminaInt;
            _lastDisplayedPreviewStamina = previewStaminaInt;
            _lastDisplayedMoveCost = displayedMoveCost;
            _lastDisplayedHoverState = true;
            return;
        }

        if (!force && !_lastDisplayedHoverState && _lastDisplayedStamina == currentStaminaInt)
        {
            return;
        }

        staminaValueText.text = currentStaminaInt.ToString();
        staminaValueText.color = staminaNormalColor;
        _lastDisplayedStamina = currentStaminaInt;
        _lastDisplayedPreviewStamina = int.MinValue;
        _lastDisplayedMoveCost = int.MinValue;
        _lastDisplayedHoverState = false;
    }

    private void HandleEndTurnClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        if (_controller != null)
        {
            _controller.RequestEndTurn();
        }
        else if (RunManager.instance != null &&
                 RunManager.instance.battleManager != null &&
                 RunManager.instance.battleManager.battleState == BattleState.TurnInProgress &&
                 RunManager.instance.battleManager.currentTurnController is PlayerBattleController activePlayerController)
        {
            activePlayerController.RequestEndTurn();
        }
    }

    private void HandleCancelTargetingClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        if (_controller != null)
        {
            _controller.CancelCurrentState();
        }
    }

    private void HandleTargetingStateChanged(Card targetingCard)
    {
        _isTargetingActive = targetingCard != null;

        if (targetingPreviewContainer != null)
        {
            targetingPreviewContainer.SetActive(_isTargetingActive);

            if (_isTargetingActive && targetingPreviewCardUI != null)
            {
                targetingPreviewCardUI.UpdateCardInstance(targetingCard);
                ConfigureTargetingPreviewCard(targetingPreviewCardUI);
            }
        }

        if (battleHandPanel != null)
        {
            battleHandPanel.SetTargetingState(targetingCard);
        }

        if (_isTargetingActive)
        {
            HandleTileHoverHintChanged(default);
        }

        RefreshActionInteractableState();
    }

    private static void ConfigureTargetingPreviewCard(CardUI previewCardUI)
    {
        if (previewCardUI == null) return;

        previewCardUI.enableZoom = false;
        previewCardUI.usePlayGesture = false;
        previewCardUI.bIsCardHighlight = false;
        previewCardUI.bShowEffectAreaUI = false;
        previewCardUI.OffSelectHighlight();
        previewCardUI.SetInteractable(false);
    }

    /// <summary>
    /// 현재 턴 소유, 타깃팅 여부, 캐릭터 대기 상태 및 액션 큐 실행 상태에 맞춰 전투 액션 버튼 활성화 여부를 동기화합니다.
    /// </summary>
    public void RefreshActionInteractableState()
    {
        bool canAct = _isTurnActive && !_isTargetingActive;
        if (_controller != null)
        {
            canAct = canAct && _controller.CanPerformPlayerTurnAction();
        }

        SetEndTurnInteractable(canAct);

        RefreshCardPlayability();
    }

    private void HandleShowHotkeyHintsChanged(bool show)
    {
        RefreshEndTurnHotkeyHint();
        if (battleHandPanel != null)
        {
            battleHandPanel.RefreshHotkeyHints();
        }
    }

    /// <summary>
    /// 턴 종료 버튼의 라벨 텍스트와 좌상단 단축키 배지(E) 표시를 갱신합니다.
    /// </summary>
    public void RefreshEndTurnHotkeyHint()
    {
        if (endTurnButton == null)
        {
            return;
        }

        if (_endTurnButtonText == null)
        {
            TMPro.TextMeshProUGUI[] candidateTexts = endTurnButton.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true);
            for (int i = 0; i < candidateTexts.Length; i++)
            {
                TMPro.TextMeshProUGUI candidate = candidateTexts[i];
                if (candidate != null && candidate != endTurnHotkeyBadgeText && candidate.gameObject.name != "HotkeyHintText")
                {
                    _endTurnButtonText = candidate;
                    break;
                }
            }
        }

        if (_endTurnButtonText != null)
        {
            if (string.IsNullOrEmpty(_baseEndTurnButtonLabel))
            {
                string raw = _endTurnButtonText.text != null ? _endTurnButtonText.text.Trim() : string.Empty;
                if (raw.EndsWith(" [E]"))
                {
                    raw = raw.Substring(0, raw.Length - 4);
                }
                _baseEndTurnButtonLabel = string.IsNullOrEmpty(raw) ? "턴 종료" : raw;
            }

            _endTurnButtonText.text = _baseEndTurnButtonLabel;
        }

        if (endTurnHotkeyBadgeText == null && endTurnHotkeyBadgeObject != null)
        {
            endTurnHotkeyBadgeText = endTurnHotkeyBadgeObject.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
        }

        if (endTurnHotkeyBadgeObject == null)
        {
            return;
        }

        if (HotkeyHintSettings.ShowHotkeyHints)
        {
            if (endTurnHotkeyBadgeText != null)
            {
                endTurnHotkeyBadgeText.text = "E";
            }
            endTurnHotkeyBadgeObject.SetActive(true);
            endTurnHotkeyBadgeObject.transform.SetAsLastSibling();
        }
        else
        {
            endTurnHotkeyBadgeObject.SetActive(false);
        }
    }

    /// <summary>
    /// 손패 패널의 카드별 사용 가능 시각 피드백을 즉시 재평가합니다.
    /// </summary>
    public void RefreshCardPlayability()
    {
        if (battleHandPanel != null)
        {
            battleHandPanel.RefreshAllCardPlayability();
        }
    }

    /// <summary>
    /// 플레이어 인스턴스와 전투 컨트롤러를 바인딩합니다.
    /// </summary>
    public void BindPlayer(Player player, PlayerBattleController controller)
    {
        UnsubscribeControllerEvents(_controller);

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandlePlayerStaminaChanged;
        }

        _boundPlayer = player;
        _controller = controller;
        _boundCharacter = player != null ? player.character : null;
        _isTurnActive = _controller != null && _controller.IsPlayerTurnActive();
        _isEndTurnHovered = false;
        _isTileMoveHovered = false;
        _tileMoveHoverCost = 0;
        _tileMoveHoverRemaining = 0;

        if (BattleSideUnitHUDPanel.Instance != null)
        {
            BattleSideUnitHUDPanel.Instance.ClearStaminaCostPreview();
        }

        SubscribeControllerEvents(_controller);

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandlePlayerStaminaChanged;
            _boundCharacter.OnCharacterStaminaChanged += HandlePlayerStaminaChanged;
        }

        if (battleHandPanel != null)
        {
            battleHandPanel.BindBattleDeck(player != null ? player.battleDeck : null);
            battleHandPanel.BindBattleController(controller);
        }

        HandleTargetingStateChanged(_controller != null ? _controller.ActiveTargetingCard : null);
        HandleFacingLockStateChanged(_controller != null ? _controller.CurrentFacingLockState : default);
        HandleTileHoverHintChanged(_controller != null ? _controller.CurrentTileHoverHintState : default);
        RefreshActionInteractableState();
        RefreshPlayerStaminaDisplay(force: true);
    }
}
