using CardTypes;
using LitMotion;
using LitMotion.Extensions;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class BattleHandPanel : UIPanelBase
{
    [Header("Layout Settings")]
    public Transform contentTransform;
    public float maxPanelWidth = 900f;
    public float defaultCardSpacing = 160f;

    [Header("Animation Settings")]
    [SerializeField] private float drawDuration = 0.28f;
    [SerializeField] private float drawStaggerInterval = 0.05f;
    [SerializeField] private float drawStartScale = 0.2f;
    [SerializeField] private float drawStartRotationZ = 15f;
    [SerializeField] private float layoutDuration = 0.2f;
    [SerializeField] private float discardDuration = 0.22f;
    [SerializeField] private float discardStaggerInterval = 0.03f;
    [SerializeField] private float maxDiscardStagger = 0.15f;
    [SerializeField] private float discardEndScale = 0.2f;
    [SerializeField] private float discardEndRotationZ = -15f;
    [SerializeField] private float castDuration = 0.24f;
    [SerializeField] private float castRiseOffsetY = 185f;
    [SerializeField] private float castPopScale = 1.16f;
    [SerializeField] private Vector2 fallbackDrawOffset = new Vector2(-450f, -120f);
    [SerializeField] private Vector2 fallbackDiscardOffset = new Vector2(450f, -120f);

    [Header("Deck Pile UI")]
    [SerializeField] private Button drawPileButton;
    [SerializeField] private TextMeshProUGUI drawCountText;
    [SerializeField] private Button usedPileButton;
    [SerializeField] private TextMeshProUGUI usedCountText;

    [Header("Bottom Peek & Hover Reveal Settings")]
    [SerializeField] private float restingCardYOffset = -105f;
    [SerializeField] private float hoverRevealScale = 1.1f;
    [SerializeField] private float hoverRevealYOffset = 140f;
    [SerializeField] private float handPlayDragThresholdY = 250f;

    [Header("Targeting Layout Settings")]
    [SerializeField] private float targetingSlideDownOffset = 175f;
    [SerializeField] private float targetingSelectedCardExtraOffset = 90f;
    [SerializeField] private float targetingSlideDuration = 0.18f;

    [Header("Unplayable Feedback UI")]
    [SerializeField] private TextMeshProUGUI unplayableFeedbackText;
    [SerializeField] private CanvasGroup unplayableFeedbackCanvasGroup;
    [SerializeField] private RectTransform unplayableFeedbackRect;

    public bool ShowHotkeyHints => HotkeyHintSettings.ShowHotkeyHints;

    public float RestingCardYOffset => restingCardYOffset;
    public float HoverRevealYOffset => hoverRevealYOffset;
    public float DrawStaggerInterval => Mathf.Max(0f, drawStaggerInterval);
    public float CastDuration => Mathf.Max(0f, castDuration);
    public float CastRiseOffsetY => castRiseOffsetY;
    public float CastPopScale => Mathf.Max(1f, castPopScale);
    public int CastAnimationStartedCount { get; private set; }
    public int DiscardAnimationStartedCount { get; private set; }
    public int LastScheduledDrawSfxCount { get; private set; }
    public float LastScheduledMaxDrawSfxDelay { get; private set; }
    public Func<Transform, GameObject> CardUIFactoryOverrideForTest { get; set; }

    private static readonly string[] HotkeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9" };
    private readonly Dictionary<RectTransform, Canvas> _canvasCache = new Dictionary<RectTransform, Canvas>(4);

    private sealed class HandCardEntry
    {
        public Card card;
        public GameObject cardObj;
        public CardUI cardUI;
        public RectTransform rectTransform;
        public MotionHandle posHandle;
        public MotionHandle scaleHandle;
        public MotionHandle rotHandle;
        public MotionHandle alphaHandle;
        public MotionHandle sfxDelayHandle;
        public bool isDiscarding;
        public bool isCasting;
        public bool isReturnedToPool;
        public Action onDrawComplete;
        public Action onDrawSfxStart;
        public Action onDiscardComplete;
        public UnityEngine.Events.UnityAction onCardClick;
    }

    private readonly List<HandCardEntry> activeCardUIs = new List<HandCardEntry>();
    private readonly Dictionary<Card, HandCardEntry> _activeEntryMap = new Dictionary<Card, HandCardEntry>();
    private readonly List<HandCardEntry> _discardingEntries = new List<HandCardEntry>();
    private readonly Stack<HandCardEntry> _entryPool = new Stack<HandCardEntry>();
    private readonly HashSet<Card> _pendingCastAnimationCards = new HashSet<Card>();

    // 손패 차분 동기화용 재사용 스크래치 컬렉션
    private readonly HashSet<Card> _newHandSet = new HashSet<Card>();
    private readonly HashSet<Card> _seenNewHandCards = new HashSet<Card>();
    private readonly List<HandCardEntry> _scratchOrderedEntries = new List<HandCardEntry>();
    private readonly List<HandCardEntry> _scratchRemovedEntries = new List<HandCardEntry>();
    private readonly HashSet<HandCardEntry> _scratchNewlyDrawnSet = new HashSet<HandCardEntry>();

    private const float FeedbackDefaultY = 210f;
    private const float FeedbackStartY = 195f;
    private const float FeedbackTargetY = 230f;
    private const float FeedbackMoveDuration = 0.25f;
    private const float FeedbackHoldDuration = 0.60f;
    private const float FeedbackFadeDuration = 0.35f;

    private BattleDeck _boundDeck;
    private PlayerBattleController _boundController;
    private Character _boundCharacter;
    private BattleManager _boundBattleManager;
    private Card _targetingCard;
    private MotionHandle _feedbackMoveHandle;
    private MotionHandle _feedbackFadeHandle;
    private Action _onFeedbackFadeComplete;
    private bool _suppressDrawSfxForInitialSync;
    private int _lastEvaluatedStaminaInt = int.MinValue;
    private bool _lastEvaluatedTurnActive = false;

    public bool IsTargetingMode => _targetingCard != null;
    public Card TargetingCard => _targetingCard;

    private void Awake()
    {
        uiLayerType = UILayerType.Top;
        blockWorldInput = false;

        // Modeless UX 개편: 프리팹에 남아있는 레거시 이동 모드 전환 버튼 숨김
        Transform legacyMoveButton = transform.Find("SwitchToMoveButton");
        if (legacyMoveButton != null)
        {
            legacyMoveButton.gameObject.SetActive(false);
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        if (drawPileButton != null)
        {
            drawPileButton.onClick.RemoveAllListeners();
            drawPileButton.onClick.AddListener(OnDrawPileClicked);
        }

        if (usedPileButton != null)
        {
            usedPileButton.onClick.RemoveAllListeners();
            usedPileButton.onClick.AddListener(OnUsedPileClicked);
        }

        // 바인딩된 덱이 없으면 현재 플레이어의 전투 덱 자동 바인딩 시도
        if (_boundDeck == null && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            BindBattleDeck(GameSceneManager.instance.player.battleDeck);
        }

        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;
        HotkeyHintSettings.OnShowHotkeyHintsChanged += HandleShowHotkeyHintsChanged;

        RefreshHotkeyHints();
        RefreshAllCardPlayability();
    }

    public override void OnClose()
    {
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;

        CancelFeedbackMotions();
        if (unplayableFeedbackRect != null)
        {
            unplayableFeedbackRect.gameObject.SetActive(false);
        }

        UnbindBattleController();
        UnbindBattleDeck();
        _targetingCard = null;
        // 부모 SetActive(false) 이전에 SetParent를 수반하는 풀 반환을 선행 완료
        ClearHandUI(allowPoolReturn: true);
        base.OnClose();
    }

    protected override void OnDisable()
    {
        base.OnDisable();

        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;

        CancelFeedbackMotions();
        if (unplayableFeedbackRect != null)
        {
            unplayableFeedbackRect.gameObject.SetActive(false);
        }

        UnbindBattleController();
        UnbindBattleDeck();
        _targetingCard = null;
        // OnDisable() 중에는 Transform.SetParent() 풀 반환을 금지하고 비정상 비활성화 폴백 정리만 수행
        ClearHandUI(allowPoolReturn: false);
    }

    private void HandleShowHotkeyHintsChanged(bool show)
    {
        RefreshHotkeyHints();
    }

    /// <summary>
    /// 전역 단축키 표시 설정에 맞춰 손패 카드 배지(1~9)를 일괄 동기화합니다.
    /// </summary>
    public void RefreshHotkeyHints()
    {
        bool showHints = HotkeyHintSettings.ShowHotkeyHints;
        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry != null && !entry.isDiscarding && entry.cardUI != null)
            {
                entry.cardUI.SetHotkeyHint(showHints && i < HotkeyLabels.Length ? HotkeyLabels[i] : null);
            }
        }
    }

    /// <summary>
    /// 손패의 단축키 힌트 표시 여부를 설정하고 즉시 반영합니다.
    /// </summary>
    public void SetShowHotkeyHints(bool show)
    {
        HotkeyHintSettings.SetShowHotkeyHints(show, savePrefs: false);
        RefreshHotkeyHints();
    }

    /// <summary>
    /// 지정한 손패 슬롯 인덱스의 CardUI 컴포넌트를 반환합니다.
    /// </summary>
    public CardUI GetHandCardUI(int index)
    {
        if (index < 0 || index >= activeCardUIs.Count)
        {
            return null;
        }
        HandCardEntry entry = activeCardUIs[index];
        return entry != null ? entry.cardUI : null;
    }

    /// <summary>
    /// 카드 타깃팅 모드 진입·해제에 맞춰 손패 카드를 하단으로 내려 시야를 확보하거나 원래 위치로 복귀시킵니다.
    /// </summary>
    public void SetTargetingState(Card targetingCard)
    {
        if (ReferenceEquals(_targetingCard, targetingCard))
        {
            return;
        }

        _targetingCard = targetingCard;
        bool isTargeting = _targetingCard != null;

        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.isDiscarding || entry.cardUI == null)
            {
                continue;
            }

            entry.cardUI.ForceExitHoverZoom(immediate: true);
            entry.cardUI.CancelHoverMotions();
            entry.cardUI.SetInteractable(!isTargeting);
        }

        ApplyCardLayout(null);
    }

    private BattleHandLayoutConfig CreateLayoutConfig()
    {
        return new BattleHandLayoutConfig(
            maxPanelWidth,
            defaultCardSpacing,
            restingCardYOffset,
            targetingSlideDownOffset,
            targetingSelectedCardExtraOffset);
    }

    /// <summary>
    /// 플레이어의 전투 덱을 바인딩하여 손패 변경(OnHandChanged) 이벤트를 수신합니다.
    /// </summary>
    public void BindPlayer(Player player)
    {
        BindBattleDeck(player != null ? player.battleDeck : null);
    }

    /// <summary>
    /// 전투 덱을 바인딩하고 손패 UI 및 덱 카운터를 즉시 갱신합니다.
    /// </summary>
    public void BindBattleDeck(BattleDeck deck)
    {
        if (_boundDeck == deck) return;

        UnbindBattleDeck();
        _boundDeck = deck;

        if (_boundDeck != null)
        {
            _boundDeck.IsDrawSfxHandledByView = true;
            _boundDeck.OnHandChanged += HandleHandChanged;
            _boundDeck.OnCardPlayedFromHand += HandleCardPlayedFromHand;
            _boundDeck.OnDrawPileChanged += RefreshDrawPileCount;
            _boundDeck.OnDiscardPileChanged += RefreshDiscardPileCount;

            _suppressDrawSfxForInitialSync = true;
            try
            {
                RefreshHand(_boundDeck.hand);
            }
            finally
            {
                _suppressDrawSfxForInitialSync = false;
            }
            RefreshDrawPileCount();
            RefreshDiscardPileCount();
        }
    }

    /// <summary>
    /// 등록된 전투 덱 이벤트 구독을 해제합니다.
    /// </summary>
    public void UnbindBattleDeck()
    {
        if (_boundDeck != null)
        {
            _boundDeck.IsDrawSfxHandledByView = false;
            _boundDeck.OnHandChanged -= HandleHandChanged;
            _boundDeck.OnCardPlayedFromHand -= HandleCardPlayedFromHand;
            _boundDeck.OnDrawPileChanged -= RefreshDrawPileCount;
            _boundDeck.OnDiscardPileChanged -= RefreshDiscardPileCount;
            _boundDeck = null;
        }
        _pendingCastAnimationCards.Clear();
    }

    private void HandleCardPlayedFromHand(Card card)
    {
        if (card != null)
        {
            _pendingCastAnimationCards.Add(card);
        }
    }

    /// <summary>
    /// 전투 컨트롤러를 바인딩하여 카드 시전 실패, 단축키 선택, 스태미나·전장 상태 변화에 따른 사용 가능 여부를 실시간 구독합니다.
    /// </summary>
    public void BindBattleController(PlayerBattleController controller)
    {
        if (_boundController == controller)
        {
            RefreshBattleControllerDynamicSubscriptions();
            RefreshAllCardPlayability();
            return;
        }

        UnbindBattleController();
        _boundController = controller;

        if (_boundController != null)
        {
            _boundController.OnCardPlayRejected += ShowUnplayableFeedback;
            _boundController.OnKeyboardSelectedCardChanged += HandleKeyboardSelectedCardChanged;
            RefreshBattleControllerDynamicSubscriptions();
        }

        RefreshAllCardPlayability();
    }

    private void RefreshBattleControllerDynamicSubscriptions()
    {
        Character targetChar = _boundController != null ? _boundController.controlledCharacter : null;
        if (!ReferenceEquals(_boundCharacter, targetChar))
        {
            if (_boundCharacter != null)
            {
                _boundCharacter.OnCharacterStaminaChanged -= HandleCharacterStaminaChanged;
                if (_boundCharacter.characterMove != null)
                {
                    _boundCharacter.characterMove.OnTileChanged -= HandleCharacterTileChanged;
                }
            }

            _boundCharacter = targetChar;
            if (_boundCharacter != null)
            {
                _boundCharacter.OnCharacterStaminaChanged -= HandleCharacterStaminaChanged;
                _boundCharacter.OnCharacterStaminaChanged += HandleCharacterStaminaChanged;
                if (_boundCharacter.characterMove != null)
                {
                    _boundCharacter.characterMove.OnTileChanged -= HandleCharacterTileChanged;
                    _boundCharacter.characterMove.OnTileChanged += HandleCharacterTileChanged;
                }
            }
        }

        BattleManager targetBm = RunManager.instance != null ? RunManager.instance.battleManager : null;
        if (!ReferenceEquals(_boundBattleManager, targetBm))
        {
            if (_boundBattleManager != null)
            {
                _boundBattleManager.OnBattlefieldStateChanged -= HandleBattlefieldStateChanged;
            }

            _boundBattleManager = targetBm;
            if (_boundBattleManager != null)
            {
                _boundBattleManager.OnBattlefieldStateChanged -= HandleBattlefieldStateChanged;
                _boundBattleManager.OnBattlefieldStateChanged += HandleBattlefieldStateChanged;
            }
        }
    }

    /// <summary>
    /// 등록된 전투 컨트롤러 및 상태 변화 이벤트 구독을 해제합니다.
    /// </summary>
    public void UnbindBattleController()
    {
        if (_boundBattleManager != null)
        {
            _boundBattleManager.OnBattlefieldStateChanged -= HandleBattlefieldStateChanged;
            _boundBattleManager = null;
        }

        if (_boundCharacter != null)
        {
            _boundCharacter.OnCharacterStaminaChanged -= HandleCharacterStaminaChanged;
            if (_boundCharacter.characterMove != null)
            {
                _boundCharacter.characterMove.OnTileChanged -= HandleCharacterTileChanged;
            }
            _boundCharacter = null;
        }

        if (_boundController != null)
        {
            _boundController.OnCardPlayRejected -= ShowUnplayableFeedback;
            _boundController.OnKeyboardSelectedCardChanged -= HandleKeyboardSelectedCardChanged;
            _boundController = null;
        }

        _lastEvaluatedStaminaInt = int.MinValue;
        _lastEvaluatedTurnActive = false;
    }

    private void HandleCharacterStaminaChanged(Character character)
    {
        if (activeCardUIs.Count == 0)
        {
            return;
        }

        bool isTurnActive = _boundController != null && _boundController.IsPlayerTurnActive();
        int staminaInt = character != null ? Mathf.FloorToInt(character.curStamina) : 0;

        // ATB 충전 중 턴 비활성 상태에서 정수 스태미나가 변하지 않았다면 불필요한 재평가 생략
        if (!isTurnActive && !_lastEvaluatedTurnActive && staminaInt == _lastEvaluatedStaminaInt)
        {
            return;
        }

        RefreshAllCardPlayability();
    }

    private void HandleCharacterTileChanged(Character character, Tile previousTile, Tile newTile)
    {
        RefreshAllCardPlayability();
    }

    private void HandleBattlefieldStateChanged()
    {
        RefreshAllCardPlayability();
    }

    private void HandleKeyboardSelectedCardChanged(Card selectedCard)
    {
        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.isDiscarding || entry.cardUI == null)
            {
                continue;
            }

            entry.cardUI.SetKeyboardSelected(selectedCard != null && ReferenceEquals(entry.card, selectedCard));
        }

        if (selectedCard != null)
        {
            if (UIManager.instance != null)
            {
                UIManager.instance.UpdateEffectAreaUI(selectedCard);
            }
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.SetCardHoverPreview(selectedCard);
            }
            if (_boundController != null)
            {
                _boundController.PreviewImmediateCardHover(selectedCard);
            }
        }
        else if (!IsTargetingMode)
        {
            if (UIManager.instance != null)
            {
                UIManager.instance.ClearEffectAreaTiles();
            }
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.ClearCardHoverPreview();
            }
            if (_boundController != null)
            {
                _boundController.ClearImmediateCardHoverPreview();
                _boundController.RestoreModelessMoveTilesIfApplicable();
            }
        }
    }

    /// <summary>
    /// 현재 손패의 모든 카드에 대해 스태미나·사거리·조건 기반 사용 가능 시각 상태(글로우/딤/코스트 색상)를 일괄 갱신합니다.
    /// </summary>
    public void RefreshAllCardPlayability()
    {
        if (_boundController != null)
        {
            RefreshBattleControllerDynamicSubscriptions();
        }

        _lastEvaluatedTurnActive = _boundController != null && _boundController.IsPlayerTurnActive();
        _lastEvaluatedStaminaInt = _boundCharacter != null ? Mathf.FloorToInt(_boundCharacter.curStamina) : int.MinValue;

        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.isDiscarding || entry.cardUI == null || entry.card == null)
            {
                continue;
            }

            if (_boundController != null)
            {
                CardPlayabilityVisualState state = _boundController.EvaluateCardPlayabilityVisual(entry.card, out bool isCostInsufficient);
                entry.cardUI.SetPlayabilityVisualState(state, isCostInsufficient);
            }
            else
            {
                entry.cardUI.SetPlayabilityVisualState(CardPlayabilityVisualState.Default);
            }
        }
    }

    /// <summary>
    /// 카드 사용 불가 사유 텍스트를 손패 위 중앙에 플로팅 경고 배지로 표시합니다.
    /// </summary>
    public void ShowUnplayableFeedback(Card card, CardPlayFailReason reason, string message)
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_UNPLAYABLE, 0.03f);
        string resolvedMessage = !string.IsNullOrEmpty(message) ? message : GetDefaultFeedbackMessage(reason);
        if (string.IsNullOrEmpty(resolvedMessage))
        {
            return;
        }

        CancelFeedbackMotions();
        EnsureUnplayableFeedbackUI();

        if (unplayableFeedbackText == null || unplayableFeedbackRect == null || unplayableFeedbackCanvasGroup == null)
        {
            return;
        }

        unplayableFeedbackText.text = resolvedMessage;
        unplayableFeedbackRect.gameObject.SetActive(true);
        unplayableFeedbackRect.SetAsLastSibling();

        float posX = unplayableFeedbackRect.anchoredPosition.x;
        Vector2 startPos = new Vector2(posX, FeedbackStartY);
        Vector2 targetPos = new Vector2(posX, FeedbackTargetY);

        unplayableFeedbackRect.anchoredPosition = startPos;
        unplayableFeedbackCanvasGroup.alpha = 1f;

        if (!Application.isPlaying || !gameObject.activeInHierarchy || !unplayableFeedbackRect.gameObject.activeInHierarchy)
        {
            unplayableFeedbackRect.anchoredPosition = targetPos;
            return;
        }

        if (_onFeedbackFadeComplete == null)
        {
            _onFeedbackFadeComplete = HandleFeedbackFadeComplete;
        }

        _feedbackMoveHandle = LMotion.Create(startPos, targetPos, FeedbackMoveDuration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToAnchoredPosition(unplayableFeedbackRect);

        _feedbackFadeHandle = LMotion.Create(1f, 0f, FeedbackFadeDuration)
            .WithDelay(FeedbackHoldDuration, DelayType.FirstLoop, skipValuesDuringDelay: false)
            .WithEase(Ease.InQuad)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .WithOnComplete(_onFeedbackFadeComplete)
            .BindToAlpha(unplayableFeedbackCanvasGroup);
    }

    private void EnsureUnplayableFeedbackUI()
    {
        if (unplayableFeedbackRect != null && unplayableFeedbackText != null && unplayableFeedbackCanvasGroup != null)
        {
            return;
        }

        if (unplayableFeedbackRect == null)
        {
            return;
        }

        if (unplayableFeedbackCanvasGroup == null)
        {
            unplayableFeedbackCanvasGroup = unplayableFeedbackRect.GetComponent<CanvasGroup>();
        }
        if (unplayableFeedbackCanvasGroup != null)
        {
            unplayableFeedbackCanvasGroup.interactable = false;
            unplayableFeedbackCanvasGroup.blocksRaycasts = false;
        }

        if (unplayableFeedbackText == null)
        {
            unplayableFeedbackText = unplayableFeedbackRect.GetComponentInChildren<TextMeshProUGUI>(true);
        }
        if (unplayableFeedbackText != null)
        {
            unplayableFeedbackText.raycastTarget = false;
        }
    }

    private static string GetDefaultFeedbackMessage(CardPlayFailReason reason)
    {
        switch (reason)
        {
            case CardPlayFailReason.NotPlayerTurn:
                return "현재 플레이어의 턴이 아닙니다.";
            case CardPlayFailReason.CharacterBusy:
                return "현재 행동 중입니다.";
            case CardPlayFailReason.InsufficientStamina:
                return "스태미나가 부족합니다.";
            case CardPlayFailReason.BlockedByEffect:
                return "상태이상 효과로 카드를 사용할 수 없습니다.";
            case CardPlayFailReason.ConditionNotMet:
                return "카드 사용 조건을 충족하지 못했습니다.";
            case CardPlayFailReason.NoValidTargets:
                return "사거리 내에 유효한 대상이 없습니다.";
            case CardPlayFailReason.Unknown:
                return "카드를 사용할 수 없습니다.";
            default:
                return string.Empty;
        }
    }

    private void CancelFeedbackMotions()
    {
        if (_feedbackMoveHandle.IsActive()) _feedbackMoveHandle.TryCancel();
        if (_feedbackFadeHandle.IsActive()) _feedbackFadeHandle.TryCancel();
        _feedbackMoveHandle = MotionHandle.None;
        _feedbackFadeHandle = MotionHandle.None;
    }

    private void HandleFeedbackFadeComplete()
    {
        _feedbackFadeHandle = MotionHandle.None;
        if (unplayableFeedbackRect != null)
        {
            unplayableFeedbackRect.gameObject.SetActive(false);
        }
    }

    private void RefreshDrawPileCount()
    {
        if (drawCountText != null && _boundDeck != null)
        {
            drawCountText.text = _boundDeck.drawPile.Count.ToString();
        }
    }

    private void RefreshDiscardPileCount()
    {
        if (usedCountText != null && _boundDeck != null)
        {
            usedCountText.text = _boundDeck.discardPile.Count.ToString();
        }
    }

    private void OnDrawPileClicked()
    {
        if (_boundDeck == null || UIManager.instance == null) return;
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        var deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, true);
        if (deckPanel != null)
        {
            deckPanel.OpenDrawPile(_boundDeck);
        }
    }

    private void OnUsedPileClicked()
    {
        if (_boundDeck == null || UIManager.instance == null) return;
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        var deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, true);
        if (deckPanel != null)
        {
            deckPanel.OpenDiscardPile(_boundDeck);
        }
    }

    private void HandleHandChanged()
    {
        if (_boundDeck != null)
        {
            RefreshHand(_boundDeck.hand);
        }
    }

    /// <summary>
    /// 플레이어의 손패 카드를 diff 기반으로 동기화하여 생성·배치·버리기 애니메이션을 수행합니다.
    /// </summary>
    public void RefreshHand(List<Card> handCards)
    {
        _newHandSet.Clear();
        _seenNewHandCards.Clear();
        _scratchOrderedEntries.Clear();
        _scratchRemovedEntries.Clear();
        _scratchNewlyDrawnSet.Clear();

        if (handCards != null)
        {
            for (int i = 0; i < handCards.Count; i++)
            {
                Card card = handCards[i];
                if (card != null)
                {
                    _newHandSet.Add(card);
                }
            }
        }

        // 기존 손패 중 새 손패에서 사라진 카드는 버리기/사용 애니메이션으로 전환
        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null) continue;

            if (entry.cardObj == null || entry.card == null)
            {
                CancelEntryHandles(entry);
                if (entry.card != null)
                {
                    _activeEntryMap.Remove(entry.card);
                }
                RecycleEntry(entry);
                continue;
            }

            if (!_newHandSet.Contains(entry.card))
            {
                _activeEntryMap.Remove(entry.card);
                _scratchRemovedEntries.Add(entry);
            }
        }

        int discardStaggerIndex = 0;
        for (int i = 0; i < _scratchRemovedEntries.Count; i++)
        {
            HandCardEntry removedEntry = _scratchRemovedEntries[i];
            if (_pendingCastAnimationCards.Remove(removedEntry.card))
            {
                StartCastAnimation(removedEntry);
            }
            else
            {
                StartDiscardAnimation(removedEntry, discardStaggerIndex);
                discardStaggerIndex++;
            }
        }
        _scratchRemovedEntries.Clear();
        _pendingCastAnimationCards.Clear();

        if (handCards == null || handCards.Count == 0)
        {
            activeCardUIs.Clear();
            _newHandSet.Clear();
            return;
        }

        bool hasPoolManager = CardUIFactoryOverrideForTest != null || (gameObject.scene.isLoaded && ObjectPoolManager.instance != null);
        bool loggedMissingPool = false;

        // 새 손패 순서대로 기존 카드는 유지하고 신규 드로우 카드는 풀에서 생성
        for (int i = 0; i < handCards.Count; i++)
        {
            Card card = handCards[i];
            if (card == null || !_seenNewHandCards.Add(card)) continue;

            if (_activeEntryMap.TryGetValue(card, out HandCardEntry existingEntry) &&
                existingEntry != null &&
                existingEntry.cardObj != null)
            {
                if (existingEntry.cardUI != null)
                {
                    existingEntry.cardUI.UpdateCardInstance(card);
                    ConfigureHandCardVisuals(existingEntry.cardUI);
                }
                _scratchOrderedEntries.Add(existingEntry);
            }
            else
            {
                if (!hasPoolManager)
                {
                    if (!loggedMissingPool)
                    {
                        Debug.LogError("[BattleHandPanel] ObjectPoolManager.instance is null!");
                        loggedMissingPool = true;
                    }
                    continue;
                }

                HandCardEntry drawnEntry = CreateDrawnCardEntry(card);
                if (drawnEntry != null)
                {
                    _activeEntryMap[card] = drawnEntry;
                    _scratchOrderedEntries.Add(drawnEntry);
                    _scratchNewlyDrawnSet.Add(drawnEntry);
                }
            }
        }

        activeCardUIs.Clear();
        for (int i = 0; i < _scratchOrderedEntries.Count; i++)
        {
            activeCardUIs.Add(_scratchOrderedEntries[i]);
        }

        _scratchOrderedEntries.Clear();
        _newHandSet.Clear();
        _seenNewHandCards.Clear();

        ApplyCardLayout(_scratchNewlyDrawnSet);
        _scratchNewlyDrawnSet.Clear();
        RefreshAllCardPlayability();
    }

    /// <summary>
    /// 카드 수량과 가로 제약 폭에 맞춰 카드 배치를 갱신합니다.
    /// </summary>
    public void UpdateCardLayout()
    {
        ApplyCardLayout(null);
    }

    private void ApplyCardLayout(HashSet<HandCardEntry> newlyDrawnSet)
    {
        int count = activeCardUIs.Count;
        if (count == 0) return;

        BattleHandLayoutConfig layoutConfig = CreateLayoutConfig();
        BattleHandRowMetrics rowMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(count, in layoutConfig);
        bool isTargetingMode = _targetingCard != null;

        int drawStaggerIndex = 0;
        HandCardEntry zoomedEntry = null;
        HandCardEntry draggingEntry = null;
        bool isPanelActive = gameObject.activeInHierarchy;
        bool shouldPlayDrawSfx = !_suppressDrawSfxForInitialSync && newlyDrawnSet != null && newlyDrawnSet.Count > 0;
        if (newlyDrawnSet != null && newlyDrawnSet.Count > 0)
        {
            LastScheduledDrawSfxCount = 0;
            LastScheduledMaxDrawSfxDelay = 0f;
        }

        for (int i = 0; i < count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.cardObj == null || entry.isDiscarding) continue;

            bool isSelectedTargetingCard = isTargetingMode && ReferenceEquals(entry.card, _targetingCard);
            BattleHandCardPose targetPose = BattleHandLayoutCalculator.ComputeSlotPose(
                in rowMetrics,
                i,
                in layoutConfig,
                isTargetingMode,
                isSelectedTargetingCard);
            RectTransform rect = entry.rectTransform;

            if (entry.cardUI != null)
            {
                entry.cardUI.SetHandSlot(targetPose.AnchoredPosition, targetPose.LocalScale, i);
                entry.cardUI.SetHotkeyHint(HotkeyHintSettings.ShowHotkeyHints && i < HotkeyLabels.Length ? HotkeyLabels[i] : null);
            }

            bool isDragging = entry.cardUI != null && entry.cardUI.IsDragging;
            if (isDragging)
            {
                draggingEntry = entry;
                CancelEntryHandles(entry);
                continue;
            }

            // SiblingIndex를 순서대로 맞춰 겹침 렌더링 순서 보장 (좌상단 코스트·단축키 가시성 확보)
            entry.cardObj.transform.SetSiblingIndex(i);

            bool isZoomed = entry.cardUI != null && entry.cardUI.IsZoomed;
            if (isZoomed)
            {
                zoomedEntry = entry;
            }

            bool isNewlyDrawn = newlyDrawnSet != null && newlyDrawnSet.Contains(entry);
            bool isEntering = entry.cardUI != null && entry.cardUI.IsEntering;

            if (rect == null)
            {
                if (isNewlyDrawn && entry.cardUI != null)
                {
                    entry.cardUI.SetEntering(false);
                }
                continue;
            }

            if (isNewlyDrawn)
            {
                CancelEntryHandles(entry);

                float delay = BattleHandLayoutCalculator.ComputeDrawStaggerDelay(drawStaggerIndex, drawStaggerInterval);
                drawStaggerIndex++;

                if (!Application.isPlaying || !isPanelActive || drawDuration <= 0f)
                {
                    if (shouldPlayDrawSfx)
                    {
                        LastScheduledDrawSfxCount++;
                        if (delay > LastScheduledMaxDrawSfxDelay)
                        {
                            LastScheduledMaxDrawSfxDelay = delay;
                        }
                        PlayStaggeredDrawSfx();
                    }

                    rect.anchoredPosition = targetPose.AnchoredPosition;
                    rect.localScale = targetPose.LocalScale;
                    rect.localRotation = targetPose.LocalRotation;
                    CompleteDrawEntry(entry);
                    continue;
                }

                if (shouldPlayDrawSfx)
                {
                    LastScheduledDrawSfxCount++;
                    if (delay > LastScheduledMaxDrawSfxDelay)
                    {
                        LastScheduledMaxDrawSfxDelay = delay;
                    }

                    if (delay <= 0f)
                    {
                        PlayStaggeredDrawSfx();
                    }
                    else
                    {
                        entry.sfxDelayHandle = LMotion.Create(0f, 1f, delay)
                            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                            .WithOnComplete(entry.onDrawSfxStart)
                            .RunWithoutBinding();
                    }
                }

                Vector2 fromPos = rect.anchoredPosition;
                Vector3 fromScale = rect.localScale;
                Quaternion fromRot = rect.localRotation;

                var posBuilder = LMotion.Create(fromPos, targetPose.AnchoredPosition, drawDuration)
                    .WithEase(Ease.OutCubic)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
                var scaleBuilder = LMotion.Create(fromScale, targetPose.LocalScale, drawDuration)
                    .WithEase(Ease.OutBack)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
                var rotBuilder = LMotion.Create(fromRot, targetPose.LocalRotation, drawDuration)
                    .WithEase(Ease.OutCubic)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

                if (delay > 0f)
                {
                    posBuilder = posBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
                    scaleBuilder = scaleBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
                    rotBuilder = rotBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
                }

                entry.posHandle = posBuilder
                    .WithOnComplete(entry.onDrawComplete)
                    .BindToAnchoredPosition(rect);
                entry.scaleHandle = scaleBuilder.BindToLocalScale(rect);
                entry.rotHandle = rotBuilder.BindToLocalRotation(rect);
            }
            else if (isZoomed)
            {
                // 현재 호버 확대 중인 카드는 CardUI가 수평 슬라이드 및 확대 상태를 유지하도록 간섭하지 않음
                // (진입 중 예약된 드로우 SFX 지연 핸들은 유지하여 오디오 누락 방지)
                CancelEntryHandles(entry, cancelSfxDelay: false);
            }
            else
            {
                CancelEntryHandles(entry, cancelSfxDelay: false);
                if (entry.cardUI != null)
                {
                    // OnPointerExit 복귀 트윈과 레이아웃 슬라이드 트윈이 동시에 위치를 덮어쓰지 않도록 차단
                    entry.cardUI.CancelHoverMotions();
                }

                BattleHandPoseDelta poseDelta = BattleHandLayoutCalculator.EvaluatePoseDelta(
                    rect.anchoredPosition,
                    rect.localScale,
                    rect.localRotation,
                    in targetPose);

                if (!poseDelta.NeedsAnyChange)
                {
                    rect.anchoredPosition = targetPose.AnchoredPosition;
                    rect.localScale = targetPose.LocalScale;
                    rect.localRotation = targetPose.LocalRotation;
                    if (isEntering)
                    {
                        CompleteDrawEntry(entry);
                    }
                    continue;
                }

                float moveDuration = BattleHandLayoutCalculator.ComputeLayoutMoveDuration(
                    isEntering,
                    isTargetingMode,
                    drawDuration,
                    targetingSlideDuration,
                    layoutDuration);
                if (!Application.isPlaying || !isPanelActive || moveDuration <= 0f)
                {
                    rect.anchoredPosition = targetPose.AnchoredPosition;
                    rect.localScale = targetPose.LocalScale;
                    rect.localRotation = targetPose.LocalRotation;
                    if (isEntering)
                    {
                        CompleteDrawEntry(entry);
                    }
                    continue;
                }

                if (poseDelta.NeedsMove || isEntering)
                {
                    var posBuilder = LMotion.Create(rect.anchoredPosition, targetPose.AnchoredPosition, moveDuration)
                        .WithEase(Ease.OutCubic)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

                    if (isEntering)
                    {
                        entry.posHandle = posBuilder
                            .WithOnComplete(entry.onDrawComplete)
                            .BindToAnchoredPosition(rect);
                    }
                    else
                    {
                        entry.posHandle = posBuilder.BindToAnchoredPosition(rect);
                    }
                }

                if (poseDelta.NeedsScale)
                {
                    entry.scaleHandle = LMotion.Create(rect.localScale, targetPose.LocalScale, moveDuration)
                        .WithEase(Ease.OutCubic)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                        .BindToLocalScale(rect);
                }

                if (poseDelta.NeedsRotation)
                {
                    entry.rotHandle = LMotion.Create(rect.localRotation, targetPose.LocalRotation, moveDuration)
                        .WithEase(Ease.OutCubic)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                        .BindToLocalRotation(rect);
                }
            }
        }

        // 호버 중인 카드가 있다면 배치 정렬 후 최상단 렌더링 순서 재보장
        if (zoomedEntry != null && zoomedEntry.cardObj != null)
        {
            zoomedEntry.cardObj.transform.SetAsLastSibling();
        }

        // 드래그 중인 카드가 있다면 최상위 렌더링 순서 유지
        if (draggingEntry != null && draggingEntry.cardObj != null)
        {
            draggingEntry.cardObj.transform.SetAsLastSibling();
        }
    }

    private HandCardEntry CreateDrawnCardEntry(Card card)
    {
        GameObject cardObj = CardUIFactoryOverrideForTest != null
            ? CardUIFactoryOverrideForTest(contentTransform)
            : ObjectPoolManager.instance.GetCardUI(contentTransform);
        if (cardObj == null) return null;

        HandCardEntry entry = RentEntry();
        entry.card = card;
        entry.cardObj = cardObj;
        entry.cardUI = cardObj.GetComponent<CardUI>();

        if (entry.cardUI != null)
        {
            entry.rectTransform = entry.cardUI.CachedRectTransform;
            entry.cardUI.UpdateCardInstance(card);
            ConfigureHandCardVisuals(entry.cardUI);
            entry.cardUI.SetInteractable(!IsTargetingMode);
            entry.cardUI.SetEntering(true);
            entry.cardUI.OnHoverZoomStarted -= HandleCardHoverZoomStarted;
            entry.cardUI.OnHoverZoomStarted += HandleCardHoverZoomStarted;
            entry.cardUI.OnHoverZoomEnded -= HandleCardHoverZoomEnded;
            entry.cardUI.OnHoverZoomEnded += HandleCardHoverZoomEnded;

            // 카드 클릭 시 플레이어 컨트롤러의 카드 시전 시도 연동 (풀 엔트리 캐시 델리게이트 재사용)
            entry.cardUI.OnCardClick.RemoveAllListeners();
            entry.cardUI.OnCardClick.AddListener(entry.onCardClick);
        }
        else
        {
            entry.rectTransform = cardObj.GetComponent<RectTransform>();
        }

        if (entry.rectTransform != null)
        {
            Vector2 centerAnchor = BattleHandLayoutCalculator.CenterAnchor;
            entry.rectTransform.anchorMin = centerAnchor;
            entry.rectTransform.anchorMax = centerAnchor;
            entry.rectTransform.pivot = centerAnchor;
            Vector2 pilePos = GetPileAnchoredPosition(drawPileButton, entry.rectTransform, fallbackDrawOffset);
            BattleHandCardPose drawStartPose = BattleHandLayoutCalculator.ComputeDrawStartPose(
                pilePos,
                drawStartScale,
                drawStartRotationZ);
            entry.rectTransform.anchoredPosition = drawStartPose.AnchoredPosition;
            entry.rectTransform.localScale = drawStartPose.LocalScale;
            entry.rectTransform.localRotation = drawStartPose.LocalRotation;
        }

        return entry;
    }

    private void ConfigureHandCardVisuals(CardUI cardUI)
    {
        cardUI.enableZoom = true;
        cardUI.zoomScale = hoverRevealScale;
        cardUI.zoomYOffset = hoverRevealYOffset;
        cardUI.playDragThresholdY = handPlayDragThresholdY;
        cardUI.bIsCardHighlight = true;
        cardUI.bShowEffectAreaUI = true;
        cardUI.usePlayGesture = true;
    }

    /// <summary>
    /// 손패 카드 시전 연출의 목표 위치(상향 튕김) 및 팝 스케일을 계산합니다.
    /// </summary>
    public void ComputeCastTargetPose(Vector2 startPos, out Vector2 targetPos, out Vector3 targetScale)
    {
        BattleHandCardPose castPose = BattleHandLayoutCalculator.ComputeCastTargetPose(startPos, castRiseOffsetY, castPopScale);
        targetPos = castPose.AnchoredPosition;
        targetScale = castPose.LocalScale;
    }

    private void StartCastAnimation(HandCardEntry entry)
    {
        if (entry == null) return;

        if (entry.cardObj == null)
        {
            RecycleEntry(entry);
            return;
        }

        CastAnimationStartedCount++;
        CancelEntryHandles(entry);
        entry.isDiscarding = true;
        entry.isCasting = true;
        entry.isReturnedToPool = false;
        _discardingEntries.Add(entry);

        if (entry.cardUI != null)
        {
            entry.cardUI.OnHoverZoomStarted -= HandleCardHoverZoomStarted;
            entry.cardUI.OnHoverZoomEnded -= HandleCardHoverZoomEnded;
            entry.cardUI.OnCardClick.RemoveAllListeners();
            // bShowEffectAreaUI 해제 전 SetCasting(true)를 먼저 호출해 전장 범위 타일 정리가 우회되지 않도록 보장
            entry.cardUI.SetCasting(true);
            entry.cardUI.OffSelectHighlight();
            entry.cardUI.bIsCardHighlight = false;
            entry.cardUI.bShowEffectAreaUI = false;
        }

        entry.cardObj.transform.SetAsLastSibling();

        RectTransform rect = entry.rectTransform;
        float duration = Mathf.Max(0f, castDuration);
        if (rect == null || !Application.isPlaying || !gameObject.activeInHierarchy || duration <= 0f)
        {
            CompleteDiscardEntry(entry);
            return;
        }

        BattleHandCardPose castPose = BattleHandLayoutCalculator.ComputeCastTargetPose(rect.anchoredPosition, castRiseOffsetY, castPopScale);
        CanvasGroup canvasGroup = entry.cardUI != null ? entry.cardUI.CachedCanvasGroup : entry.cardObj.GetComponent<CanvasGroup>();

        var posBuilder = LMotion.Create(rect.anchoredPosition, castPose.AnchoredPosition, duration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

        if (canvasGroup == null)
        {
            // CanvasGroup이 없는 폴백 카드 오브젝트는 위치 트윈 완료 시점에 안전 반환
            posBuilder = posBuilder.WithOnComplete(entry.onDiscardComplete);
        }

        entry.posHandle = posBuilder.BindToAnchoredPosition(rect);

        entry.scaleHandle = LMotion.Create(rect.localScale, castPose.LocalScale, duration)
            .WithEase(Ease.OutBack)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToLocalScale(rect);

        entry.rotHandle = LMotion.Create(rect.localRotation, castPose.LocalRotation, duration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToLocalRotation(rect);

        if (canvasGroup != null)
        {
            BattleHandLayoutCalculator.ComputeCastFadeTiming(duration, out float fadeDelay, out float fadeDuration);
            entry.alphaHandle = LMotion.Create(canvasGroup.alpha, 0f, fadeDuration)
                .WithDelay(fadeDelay, DelayType.FirstLoop, skipValuesDuringDelay: false)
                .WithEase(Ease.InQuad)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(entry.onDiscardComplete)
                .BindToAlpha(canvasGroup);
        }
    }

    private void StartDiscardAnimation(HandCardEntry entry, int discardIndex)
    {
        if (entry == null) return;

        if (entry.cardObj == null)
        {
            RecycleEntry(entry);
            return;
        }

        DiscardAnimationStartedCount++;
        CancelEntryHandles(entry);
        entry.isDiscarding = true;
        entry.isCasting = false;
        entry.isReturnedToPool = false;
        _discardingEntries.Add(entry);

        if (entry.cardUI != null)
        {
            entry.cardUI.OnHoverZoomStarted -= HandleCardHoverZoomStarted;
            entry.cardUI.OnHoverZoomEnded -= HandleCardHoverZoomEnded;
            entry.cardUI.OnCardClick.RemoveAllListeners();
            // bShowEffectAreaUI 해제 전 SetDiscarding(true)를 먼저 호출해 전장 범위 타일 정리가 우회되지 않도록 보장
            entry.cardUI.SetDiscarding(true);
            entry.cardUI.OffSelectHighlight();
            entry.cardUI.bIsCardHighlight = false;
            entry.cardUI.bShowEffectAreaUI = false;
        }

        entry.cardObj.transform.SetAsLastSibling();

        RectTransform rect = entry.rectTransform;
        if (rect == null || !Application.isPlaying || !gameObject.activeInHierarchy || discardDuration <= 0f)
        {
            CompleteDiscardEntry(entry);
            return;
        }

        Vector2 pilePos = GetPileAnchoredPosition(usedPileButton, rect, fallbackDiscardOffset);
        BattleHandCardPose discardEndPose = BattleHandLayoutCalculator.ComputeDiscardEndPose(
            pilePos,
            discardEndScale,
            discardEndRotationZ);
        float delay = BattleHandLayoutCalculator.ComputeDiscardStaggerDelay(
            discardIndex,
            discardStaggerInterval,
            maxDiscardStagger);

        var posBuilder = LMotion.Create(rect.anchoredPosition, discardEndPose.AnchoredPosition, discardDuration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
        var scaleBuilder = LMotion.Create(rect.localScale, discardEndPose.LocalScale, discardDuration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);
        var rotBuilder = LMotion.Create(rect.localRotation, discardEndPose.LocalRotation, discardDuration)
            .WithEase(Ease.OutCubic)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

        if (delay > 0f)
        {
            posBuilder = posBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
            scaleBuilder = scaleBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
            rotBuilder = rotBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
        }

        entry.posHandle = posBuilder
            .WithOnComplete(entry.onDiscardComplete)
            .BindToAnchoredPosition(rect);
        entry.scaleHandle = scaleBuilder.BindToLocalScale(rect);
        entry.rotHandle = rotBuilder.BindToLocalRotation(rect);
    }

    private void CompleteDrawEntry(HandCardEntry entry)
    {
        if (entry == null || entry.isDiscarding || entry.isReturnedToPool) return;

        entry.posHandle = MotionHandle.None;
        entry.scaleHandle = MotionHandle.None;
        entry.rotHandle = MotionHandle.None;

        if (entry.cardUI != null)
        {
            entry.cardUI.SetEntering(false);
        }
    }

    private void CompleteDiscardEntry(HandCardEntry entry)
    {
        if (entry == null) return;

        _discardingEntries.Remove(entry);
        entry.posHandle = MotionHandle.None;
        CancelEntryHandles(entry);

        if (!entry.isReturnedToPool && entry.cardObj != null)
        {
            entry.isReturnedToPool = true;
            ReturnCardObjectToPool(entry.cardObj, entry.cardUI);
        }

        RecycleEntry(entry);
    }

    private void HandleCardHoverZoomStarted(CardUI cardUI)
    {
        if (cardUI == null) return;

        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.isDiscarding || entry.cardUI == null)
            {
                continue;
            }

            if (entry.cardUI == cardUI)
            {
                CancelEntryHandles(entry);
                if (entry.rectTransform != null)
                {
                    entry.rectTransform.localRotation = Quaternion.identity;
                }
            }
            else if (entry.cardUI.IsZoomed)
            {
                entry.cardUI.ForceExitHoverZoom(immediate: false);
            }
        }

        NormalizeSiblingOrder(cardUI);
    }

    private void HandleCardHoverZoomEnded(CardUI cardUI)
    {
        NormalizeSiblingOrder(null);
    }

    private void NormalizeSiblingOrder(CardUI priorityTopCard)
    {
        CardUI topCard = priorityTopCard;

        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null || entry.cardObj == null || entry.isDiscarding)
            {
                continue;
            }

            entry.cardObj.transform.SetSiblingIndex(i);

            if (topCard == null && entry.cardUI != null && (entry.cardUI.IsZoomed || entry.cardUI.IsDragging))
            {
                topCard = entry.cardUI;
            }
        }

        if (topCard != null)
        {
            topCard.transform.SetAsLastSibling();
        }
    }

    private Vector2 GetPileAnchoredPosition(Button pileButton, RectTransform cardRect, Vector2 fallbackOffset)
    {
        if (contentTransform == null)
        {
            return fallbackOffset;
        }

        RectTransform contentRect = contentTransform as RectTransform;
        if (contentRect == null || pileButton == null)
        {
            return fallbackOffset;
        }

        RectTransform pileRect = pileButton.transform as RectTransform;
        if (pileRect == null)
        {
            return fallbackOffset;
        }

        Camera pileCamera = ResolveCanvasEventCamera(pileRect);
        Camera contentCamera = ResolveCanvasEventCamera(contentRect);

        Vector3 worldCenter = pileRect.TransformPoint(pileRect.rect.center);
        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(pileCamera, worldCenter);

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(contentRect, screenPoint, contentCamera, out Vector2 localPoint))
        {
            Vector3 invLocal = contentRect.InverseTransformPoint(worldCenter);
            localPoint = new Vector2(invLocal.x, invLocal.y);
        }

        // contentTransform의 pivot과 cardRect의 anchor 기준 좌표 차이를 보정
        if (cardRect != null)
        {
            localPoint = BattleHandLayoutCalculator.ConvertParentLocalToAnchoredPosition(
                localPoint,
                contentRect.rect,
                cardRect.anchorMin,
                cardRect.anchorMax);
        }

        return localPoint;
    }

    private Camera ResolveCanvasEventCamera(RectTransform targetRect)
    {
        if (targetRect == null) return null;

        if (!_canvasCache.TryGetValue(targetRect, out Canvas parentCanvas) || parentCanvas == null)
        {
            parentCanvas = targetRect.GetComponentInParent<Canvas>();
            if (parentCanvas != null)
            {
                _canvasCache[targetRect] = parentCanvas;
            }
        }
        if (parentCanvas == null) return null;

        Canvas rootCanvas = parentCanvas.rootCanvas;
        if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            return rootCanvas.worldCamera;
        }

        return null;
    }

    private void ClearHandUI(bool allowPoolReturn = true)
    {
        _targetingCard = null;

        // OnComplete를 통한 중복 풀 반환을 방지하기 위해 먼저 모든 핸들을 취소한 뒤 풀에 반환
        for (int i = 0; i < activeCardUIs.Count; i++)
        {
            HandCardEntry entry = activeCardUIs[i];
            if (entry == null) continue;

            CancelEntryHandles(entry);
            if (!entry.isReturnedToPool && entry.cardObj != null)
            {
                entry.isReturnedToPool = true;
                ReturnCardObjectToPool(entry.cardObj, entry.cardUI, allowPoolReturn);
            }
            RecycleEntry(entry);
        }
        activeCardUIs.Clear();
        _activeEntryMap.Clear();

        for (int i = 0; i < _discardingEntries.Count; i++)
        {
            HandCardEntry entry = _discardingEntries[i];
            if (entry == null) continue;

            CancelEntryHandles(entry);
            if (!entry.isReturnedToPool && entry.cardObj != null)
            {
                entry.isReturnedToPool = true;
                ReturnCardObjectToPool(entry.cardObj, entry.cardUI, allowPoolReturn);
            }
            RecycleEntry(entry);
        }
        _discardingEntries.Clear();

        _newHandSet.Clear();
        _seenNewHandCards.Clear();
        _scratchOrderedEntries.Clear();
        _scratchRemovedEntries.Clear();
        _scratchNewlyDrawnSet.Clear();
        _pendingCastAnimationCards.Clear();
    }

    private void ReturnCardObjectToPool(GameObject cardObj, CardUI cardUI, bool allowPoolReturn = true)
    {
        if (cardUI != null)
        {
            cardUI.OnHoverZoomStarted -= HandleCardHoverZoomStarted;
            cardUI.OnHoverZoomEnded -= HandleCardHoverZoomEnded;
            cardUI.OnCardClick.RemoveAllListeners();
        }

        if (allowPoolReturn && ObjectPoolManager.HasInstance && gameObject.scene.isLoaded)
        {
            // ObjectPoolManager.OnReturnCardUIToPool()이 ResetForPool()을 호출해 범위 타일·플래그·시각 상태를 일괄 초기화
            ObjectPoolManager.instance.ReturnCardUI(cardObj);
        }
        else if (cardObj != null)
        {
            if (cardUI != null)
            {
                cardUI.ResetForPool();
            }
            if (Application.isPlaying)
            {
                Destroy(cardObj);
            }
            else
            {
                DestroyImmediate(cardObj);
            }
        }
    }

    private static void PlayStaggeredDrawSfx()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_DRAW, 0.06f);
    }

    private void CompleteDrawSfxDelay(HandCardEntry entry)
    {
        if (entry == null || entry.isDiscarding || entry.isReturnedToPool)
        {
            return;
        }

        entry.sfxDelayHandle = MotionHandle.None;
        PlayStaggeredDrawSfx();
    }

    private void CancelEntryHandles(HandCardEntry entry, bool cancelSfxDelay = true)
    {
        if (entry == null) return;

        if (entry.posHandle.IsActive()) entry.posHandle.TryCancel();
        if (entry.scaleHandle.IsActive()) entry.scaleHandle.TryCancel();
        if (entry.rotHandle.IsActive()) entry.rotHandle.TryCancel();
        if (entry.alphaHandle.IsActive()) entry.alphaHandle.TryCancel();
        if (cancelSfxDelay && entry.sfxDelayHandle.IsActive()) entry.sfxDelayHandle.TryCancel();

        entry.posHandle = MotionHandle.None;
        entry.scaleHandle = MotionHandle.None;
        entry.rotHandle = MotionHandle.None;
        entry.alphaHandle = MotionHandle.None;
        if (cancelSfxDelay)
        {
            entry.sfxDelayHandle = MotionHandle.None;
        }
    }

    private HandCardEntry RentEntry()
    {
        HandCardEntry entry;
        if (_entryPool.Count > 0)
        {
            entry = _entryPool.Pop();
        }
        else
        {
            entry = new HandCardEntry();
            HandCardEntry captured = entry;
            entry.onDrawComplete = () => CompleteDrawEntry(captured);
            entry.onDrawSfxStart = () => CompleteDrawSfxDelay(captured);
            entry.onDiscardComplete = () => CompleteDiscardEntry(captured);
            entry.onCardClick = () =>
            {
                Card targetCard = captured.card;
                if (targetCard == null) return;
                PlayerBattleController controller = _boundController != null
                    ? _boundController
                    : (RunManager.instance != null ? RunManager.instance.playerBattleController : null);
                if (controller != null)
                {
                    controller.TryUseCard(targetCard);
                }
            };
        }
        entry.card = null;
        entry.cardObj = null;
        entry.cardUI = null;
        entry.rectTransform = null;
        entry.posHandle = MotionHandle.None;
        entry.scaleHandle = MotionHandle.None;
        entry.rotHandle = MotionHandle.None;
        entry.alphaHandle = MotionHandle.None;
        entry.sfxDelayHandle = MotionHandle.None;
        entry.isDiscarding = false;
        entry.isCasting = false;
        entry.isReturnedToPool = false;
        return entry;
    }

    private void RecycleEntry(HandCardEntry entry)
    {
        if (entry == null) return;

        entry.card = null;
        entry.cardObj = null;
        entry.cardUI = null;
        entry.rectTransform = null;
        entry.posHandle = MotionHandle.None;
        entry.scaleHandle = MotionHandle.None;
        entry.rotHandle = MotionHandle.None;
        entry.alphaHandle = MotionHandle.None;
        entry.sfxDelayHandle = MotionHandle.None;
        entry.isDiscarding = false;
        entry.isCasting = false;
        entry.isReturnedToPool = false;
        _entryPool.Push(entry);
    }

    private void OnDestroy()
    {
        HotkeyHintSettings.OnShowHotkeyHintsChanged -= HandleShowHotkeyHintsChanged;
        CancelFeedbackMotions();
        UnbindBattleController();
        UnbindBattleDeck();
        _targetingCard = null;
        ClearHandUI(allowPoolReturn: false);
    }
}
