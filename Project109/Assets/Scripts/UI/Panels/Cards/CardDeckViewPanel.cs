using System;
using System.Collections.Generic;
using GameItem.Types;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 단일 통합 카드 목록 및 그리드 선택 UI 패널 (슬레이 더 스파이어의 GridCardSelectScreen 모델).
/// 마스터 덱, 뽑을 덱, 버린 덱, 소멸 덱 열람(ViewOnly) 및 카드 제거/선택(Single/MultiSelect), 강화(UpgradeSelect), 카드 도감을 통합 처리합니다.
/// </summary>
public class CardDeckViewPanel : UIPanelBase, IOnAddCard, IOnRemoveCard, IOnCardUpgrade, IOnCardsRefreshed
{
    [Header("UI References")]
    public Transform contentTransform;
    public TextMeshProUGUI titleText;
    public Button confirmButton;
    public TextMeshProUGUI confirmButtonText;
    public Button closeButton;

    [Header("Filter & Sort Controls")]
    [SerializeField] private GameObject filterSortBarRoot;
    [SerializeField] private Button classFilterButton;
    [SerializeField] private TextMeshProUGUI classFilterText;
    [SerializeField] private Button rarityFilterButton;
    [SerializeField] private TextMeshProUGUI rarityFilterText;
    [SerializeField] private Button typeFilterButton;
    [SerializeField] private TextMeshProUGUI typeFilterText;
    [SerializeField] private Button obtainSourceFilterButton;
    [SerializeField] private TextMeshProUGUI obtainSourceFilterText;
    [SerializeField] private Button sortCriteriaButton;
    [SerializeField] private TextMeshProUGUI sortCriteriaText;
    [SerializeField] private Button sortDirectionButton;
    [SerializeField] private TextMeshProUGUI sortDirectionText;

    [Header("Selection State")]
    public CardViewMode currentMode { get; private set; } = CardViewMode.ViewOnly;
    public int targetSelectCount { get; private set; } = 1;
    public readonly List<Card> selectedCards = new List<Card>();

    private readonly struct ActiveCardUIEntry
    {
        public readonly Card card;
        public readonly GameObject uiObject;
        public readonly CardUI cardUI;

        public ActiveCardUIEntry(Card card, GameObject uiObject, CardUI cardUI)
        {
            this.card = card;
            this.uiObject = uiObject;
            this.cardUI = cardUI;
        }
    }

    private readonly List<ActiveCardUIEntry> _activeCardUIs = new List<ActiveCardUIEntry>();
    private readonly List<Card> _sourceCards = new List<Card>();
    private readonly List<Card> currentDisplayedCards = new List<Card>();
    private readonly List<string> _classFilterOptions = new List<string>();

    public Func<Transform, GameObject> CardUIFactoryOverrideForTest { get; set; }
    public Action<GameObject> CardUIReturnOverrideForTest { get; set; }
    public int ActiveCardUICount => _activeCardUIs.Count;

    private Action<List<Card>> _onConfirmCallback;
    private Action _onCancelCallback;
    private string _confirmButtonLabel = "확인";
    private bool _isMasterDeckMode = false;
    private bool _isCompendiumMode = false;
    private bool _filterSortListenersBound = false;
    private Player _registeredPlayer;
    private CardDetailPanel _cardDetailHandler;

    private string _classFilter = CompendiumCatalogService.ClassFilterAll;
    private CompendiumCardRarityFilter _rarityFilter = CompendiumCardRarityFilter.All;
    private CompendiumCardTypeFilter _typeFilter = CompendiumCardTypeFilter.All;
    private CompendiumCardObtainSourceFilter _obtainSourceFilter = CompendiumCardObtainSourceFilter.All;
    private CompendiumCardSortCriteria _sortCriteria = CompendiumCardSortCriteria.Rarity;
    private bool _isSortAscending = true;

    public bool IsCompendiumMode => _isCompendiumMode;
    public string CurrentClassFilter => _classFilter;
    public IReadOnlyList<string> ClassFilterOptions => _classFilterOptions;
    public CompendiumCardRarityFilter CurrentRarityFilter => _rarityFilter;
    public CompendiumCardTypeFilter CurrentTypeFilter => _typeFilter;
    public CompendiumCardObtainSourceFilter CurrentObtainSourceFilter => _obtainSourceFilter;
    public CompendiumCardSortCriteria CurrentSortCriteria => _sortCriteria;
    public bool IsSortAscending => _isSortAscending;
    public IReadOnlyList<Card> CurrentDisplayedCards => currentDisplayedCards;

    private Player GetPlayer() => GameSceneManager.instance != null ? GameSceneManager.instance.player : null;

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;

        // 인스펙터 미할당 시 자식 오브젝트 자동 탐색 (Graceful Fallback)
        ResolveComponentReferences();
        ValidateRequiredReferences();
        BindFilterSortListeners();

        if (confirmButton != null)
        {
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(OnConfirmClicked);
        }

        if (closeButton != null)
        {
            closeButton.onClick.RemoveAllListeners();
            closeButton.onClick.AddListener(OnCloseClicked);
        }

        UpdateConfirmButtonUI();
    }

    private void ResolveComponentReferences()
    {
        if (confirmButton != null && confirmButtonText == null)
        {
            confirmButtonText = confirmButton.GetComponentInChildren<TextMeshProUGUI>();
        }
    }

    private void RegisterPlayerEvents()
    {
        var p = GetPlayer();
        if (ReferenceEquals(_registeredPlayer, p) && _registeredPlayer != null)
        {
            return;
        }

        UnregisterPlayerEvents();

        if (p != null && p.eventBus != null)
        {
            p.eventBus.Add<IOnAddCard>(this);
            p.eventBus.Add<IOnRemoveCard>(this);
            p.eventBus.Add<IOnCardUpgrade>(this);
            p.eventBus.Add<IOnCardsRefreshed>(this);
            _registeredPlayer = p;
        }
    }

    private void UnregisterPlayerEvents()
    {
        var targetPlayer = _registeredPlayer != null ? _registeredPlayer : GetPlayer();
        _registeredPlayer = null;

        if (targetPlayer != null && targetPlayer.eventBus != null)
        {
            targetPlayer.eventBus.Remove<IOnAddCard>(this);
            targetPlayer.eventBus.Remove<IOnRemoveCard>(this);
            targetPlayer.eventBus.Remove<IOnCardUpgrade>(this);
            targetPlayer.eventBus.Remove<IOnCardsRefreshed>(this);
        }
    }

    public override void OnOpen()
    {
        base.OnOpen();
        RegisterPlayerEvents();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
    }

    protected override void OnDisable()
    {
        UnregisterPlayerEvents();
        // OnDisable() 중 SetParent 풀 반환 금지: 비정상 비활성화 폴백 정리만 수행
        ClearAllCardUIs(allowPoolReturn: false);
        base.OnDisable();
    }

    private void OnDestroy()
    {
        UnbindFilterSortListeners();
        UnregisterPlayerEvents();
        ClearAllCardUIs(allowPoolReturn: false);
    }

    #region Public Open APIs

    /// <summary>
    /// 임의의 카드 목록을 전달받아 통합 카드 목록/선택 UI를 엽니다.
    /// </summary>
    /// <param name="title">상단 제목 문구 (예: "뽑을 카드 더미", "제거할 카드 선택")</param>
    /// <param name="cards">표시할 카드 목록</param>
    /// <param name="mode">열람/선택 모드</param>
    /// <param name="targetSelectCount">선택해야 하는 목표 카드 수량 (SingleSelect는 1)</param>
    /// <param name="onConfirm">확인 시 호출될 콜백</param>
    /// <param name="onCancel">취소 시 호출될 콜백</param>
    public void Open(
        string title,
        IReadOnlyList<Card> cards,
        CardViewMode mode = CardViewMode.ViewOnly,
        int targetSelectCount = 1,
        Action<List<Card>> onConfirm = null,
        Action onCancel = null,
        string confirmLabel = null)
    {
        OpenInternal(title, cards, mode, targetSelectCount, onConfirm, onCancel, isMasterDeck: false, isCompendium: false, confirmLabel: confirmLabel);
    }

    /// <summary>
    /// 카드 도감 전용 모드로 패널을 엽니다.
    /// 클래스·등급·타입·획득처 필터와 공용 정렬 컨트롤을 모두 노출하며 상태를 초기화합니다.
    /// </summary>
    public void OpenCompendium(
        string title,
        IReadOnlyList<Card> cards,
        Action onCancel = null)
    {
        OpenInternal(title, cards, CardViewMode.ViewOnly, 1, null, onCancel, isMasterDeck: false, isCompendium: true);
    }

    private void OpenInternal(
        string title,
        IReadOnlyList<Card> cards,
        CardViewMode mode,
        int targetSelectCount,
        Action<List<Card>> onConfirm,
        Action onCancel,
        bool isMasterDeck,
        bool isCompendium,
        string confirmLabel = null)
    {
        _isMasterDeckMode = isMasterDeck;
        _isCompendiumMode = isCompendium;
        currentMode = mode;
        this.targetSelectCount = Mathf.Max(1, targetSelectCount);
        _onConfirmCallback = onConfirm;
        _onCancelCallback = onCancel;
        _confirmButtonLabel = string.IsNullOrWhiteSpace(confirmLabel) ? "확인" : confirmLabel;

        selectedCards.Clear();

        if (titleText != null)
        {
            titleText.text = title;
        }

        UpdateConfirmButtonUI();

        _sourceCards.Clear();
        if (cards != null)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] != null)
                {
                    _sourceCards.Add(cards[i]);
                }
            }
        }

        ValidateRequiredReferences();
        BindFilterSortListeners();
        RegisterPlayerEvents();
        CompendiumCatalogService.BuildClassFilterOptionsInto(_classFilterOptions, _sourceCards);
        ResetFilterAndSortState();
        UpdateFilterSortControlBarUI();

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        ApplyFilterSortAndRefreshUI();
    }

    /// <summary>
    /// 플레이어의 마스터 덱을 기본 ViewOnly 모드로 엽니다.
    /// 마스터 덱 카드 추가/제거/강화 이벤트를 실시간 반영합니다.
    /// </summary>
    public void OpenMasterDeck()
    {
        var p = GetPlayer();
        var cards = (p != null && p.deck != null) ? p.deck.GetCards() : new List<Card>();
        OpenInternal("전체 덱", cards, CardViewMode.ViewOnly, 1, null, null, isMasterDeck: true, isCompendium: false);
    }

    /// <summary>
    /// 전투 중 뽑을 카드 더미(Draw Pile)를 열람합니다.
    /// </summary>
    public void OpenDrawPile(BattleDeck battleDeck)
    {
        if (battleDeck == null) return;
        Open($"뽑을 카드 ({battleDeck.drawPileList.Count})", battleDeck.drawPileList, CardViewMode.ViewOnly);
    }

    /// <summary>
    /// 전투 중 버린 카드 더미(Discard Pile)를 열람합니다.
    /// </summary>
    public void OpenDiscardPile(BattleDeck battleDeck)
    {
        if (battleDeck == null) return;
        Open($"버린 카드 ({battleDeck.discardPileList.Count})", battleDeck.discardPileList, CardViewMode.ViewOnly);
    }

    /// <summary>
    /// 전투 중 소멸된 카드 더미(Exhaust Pile)를 열람합니다.
    /// </summary>
    public void OpenExhaustPile(BattleDeck battleDeck)
    {
        if (battleDeck == null) return;
        Open($"소멸된 카드 ({battleDeck.exhaustPileList.Count})", battleDeck.exhaustPileList, CardViewMode.ViewOnly);
    }

    #endregion

    #region Filter & Sort Logic and Controls

    public void CycleClassFilter()
    {
        if (_classFilterOptions.Count == 0)
        {
            CompendiumCatalogService.BuildClassFilterOptionsInto(_classFilterOptions, _sourceCards);
        }

        _classFilter = CompendiumCatalogService.GetNextClassFilter(_classFilter, _classFilterOptions);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void SetClassFilter(string filter)
    {
        _classFilter = CompendiumCatalogService.NormalizeClassFilter(filter);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void CycleRarityFilter()
    {
        _rarityFilter = (CompendiumCardRarityFilter)(((int)_rarityFilter + 1) % 5);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void CycleTypeFilter()
    {
        _typeFilter = (CompendiumCardTypeFilter)(((int)_typeFilter + 1) % 3);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void CycleObtainSourceFilter()
    {
        _obtainSourceFilter = (CompendiumCardObtainSourceFilter)(((int)_obtainSourceFilter + 1) % 4);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void CycleSortCriteria()
    {
        _sortCriteria = (CompendiumCardSortCriteria)(((int)_sortCriteria + 1) % 3);
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    public void ToggleSortDirection()
    {
        _isSortAscending = !_isSortAscending;
        UpdateFilterSortControlBarUI();
        ApplyFilterSortAndRefreshUI();
    }

    private void ResetFilterAndSortState()
    {
        _classFilter = CompendiumCatalogService.ClassFilterAll;
        _rarityFilter = CompendiumCardRarityFilter.All;
        _typeFilter = CompendiumCardTypeFilter.All;
        _obtainSourceFilter = CompendiumCardObtainSourceFilter.All;
        _sortCriteria = CompendiumCardSortCriteria.Rarity;
        _isSortAscending = true;
    }

    private void ApplyFilterSortAndRefreshUI()
    {
        CompendiumCatalogService.FilterAndSortCardsInto(
            _sourceCards,
            currentDisplayedCards,
            _isCompendiumMode,
            _classFilter,
            _rarityFilter,
            _typeFilter,
            _obtainSourceFilter,
            _sortCriteria,
            _isSortAscending);

        RefreshAllCardUIs();
    }

    private void ValidateRequiredReferences()
    {
        if (filterSortBarRoot == null || classFilterButton == null || rarityFilterButton == null ||
            typeFilterButton == null || obtainSourceFilterButton == null ||
            sortCriteriaButton == null || sortDirectionButton == null)
        {
            Debug.LogError("[CardDeckViewPanel] 필수 필터/정렬 바 참조가 누락되었습니다. CardDeckCanvas.prefab을 확인하세요.", this);
        }
    }

    private void BindFilterSortListeners()
    {
        if (_filterSortListenersBound) return;

        if (classFilterButton != null) classFilterButton.onClick.AddListener(CycleClassFilter);
        if (rarityFilterButton != null) rarityFilterButton.onClick.AddListener(CycleRarityFilter);
        if (typeFilterButton != null) typeFilterButton.onClick.AddListener(CycleTypeFilter);
        if (obtainSourceFilterButton != null) obtainSourceFilterButton.onClick.AddListener(CycleObtainSourceFilter);
        if (sortCriteriaButton != null) sortCriteriaButton.onClick.AddListener(CycleSortCriteria);
        if (sortDirectionButton != null) sortDirectionButton.onClick.AddListener(ToggleSortDirection);

        _filterSortListenersBound = true;
    }

    private void UnbindFilterSortListeners()
    {
        if (!_filterSortListenersBound) return;

        if (classFilterButton != null) classFilterButton.onClick.RemoveListener(CycleClassFilter);
        if (rarityFilterButton != null) rarityFilterButton.onClick.RemoveListener(CycleRarityFilter);
        if (typeFilterButton != null) typeFilterButton.onClick.RemoveListener(CycleTypeFilter);
        if (obtainSourceFilterButton != null) obtainSourceFilterButton.onClick.RemoveListener(CycleObtainSourceFilter);
        if (sortCriteriaButton != null) sortCriteriaButton.onClick.RemoveListener(CycleSortCriteria);
        if (sortDirectionButton != null) sortDirectionButton.onClick.RemoveListener(ToggleSortDirection);

        _filterSortListenersBound = false;
    }

    private void UpdateFilterSortControlBarUI()
    {
        if (filterSortBarRoot != null)
        {
            filterSortBarRoot.SetActive(true);
        }

        // 도감 전용 필터 버튼은 도감 모드에서만 노출
        if (classFilterButton != null) classFilterButton.gameObject.SetActive(_isCompendiumMode);
        if (rarityFilterButton != null) rarityFilterButton.gameObject.SetActive(_isCompendiumMode);
        if (typeFilterButton != null) typeFilterButton.gameObject.SetActive(_isCompendiumMode);
        if (obtainSourceFilterButton != null) obtainSourceFilterButton.gameObject.SetActive(_isCompendiumMode);

        // 공용 정렬 버튼은 도감 및 일반 덱 보기 모두 노출
        if (sortCriteriaButton != null) sortCriteriaButton.gameObject.SetActive(true);
        if (sortDirectionButton != null) sortDirectionButton.gameObject.SetActive(true);

        if (classFilterText != null) classFilterText.text = CompendiumCatalogService.GetClassFilterLabel(_classFilter);
        if (rarityFilterText != null) rarityFilterText.text = CompendiumCatalogService.GetCardRarityFilterLabel(_rarityFilter);
        if (typeFilterText != null) typeFilterText.text = CompendiumCatalogService.GetCardTypeFilterLabel(_typeFilter);
        if (obtainSourceFilterText != null) obtainSourceFilterText.text = CompendiumCatalogService.GetCardObtainSourceFilterLabel(_obtainSourceFilter);
        if (sortCriteriaText != null) sortCriteriaText.text = CompendiumCatalogService.GetCardSortCriteriaLabel(_sortCriteria);
        if (sortDirectionText != null) sortDirectionText.text = _isSortAscending ? "▲ 오름차순" : "▼ 내림차순";
    }

    private static void DestroyOrImmediate(GameObject target)
    {
        if (target == null) return;
        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }

    #endregion

    #region Card UI Lifecycle & Pooling

    private int FindActiveCardUIIndex(Card card)
    {
        if (card == null) return -1;

        for (int i = 0; i < _activeCardUIs.Count; i++)
        {
            if (ReferenceEquals(_activeCardUIs[i].card, card))
            {
                return i;
            }
        }

        if (card.runtimeID >= 0)
        {
            for (int i = 0; i < _activeCardUIs.Count; i++)
            {
                Card entryCard = _activeCardUIs[i].card;
                if (entryCard != null && entryCard.runtimeID == card.runtimeID)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private void ReturnOrDestroyCardUI(GameObject cardUIObject, CardUI cardUI, bool allowPoolReturn)
    {
        if (cardUIObject == null) return;

        if (cardUI == null)
        {
            cardUI = cardUIObject.GetComponent<CardUI>();
        }

        if (cardUI != null)
        {
            cardUI.OffSelectHighlight();
            cardUI.bIsCardHighlight = false;
        }

        if (allowPoolReturn)
        {
            if (CardUIReturnOverrideForTest != null)
            {
                if (cardUI != null)
                {
                    cardUI.ResetForPool();
                }
                CardUIReturnOverrideForTest(cardUIObject);
                return;
            }

            if (ObjectPoolManager.HasInstance && ObjectPoolManager.instance != null && gameObject.scene.isLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(cardUIObject);
                return;
            }
        }

        if (cardUI != null)
        {
            cardUI.ResetForPool();
        }
        DestroyOrImmediate(cardUIObject);
    }

    private void ClearAllCardUIs(bool allowPoolReturn = true)
    {
        for (int i = 0; i < _activeCardUIs.Count; i++)
        {
            ActiveCardUIEntry entry = _activeCardUIs[i];
            ReturnOrDestroyCardUI(entry.uiObject, entry.cardUI, allowPoolReturn);
        }
        _activeCardUIs.Clear();
    }

    private void RefreshAllCardUIs()
    {
        ClearAllCardUIs();

        if (contentTransform == null)
        {
            Debug.LogError("[CardDeckViewPanel] contentTransform is null!");
            return;
        }

        if (currentDisplayedCards.Count > 0 && CardUIFactoryOverrideForTest == null && ObjectPoolManager.instance == null)
        {
            Debug.LogError("[CardDeckViewPanel] ObjectPoolManager is not initialized.");
            return;
        }

        for (int i = 0; i < currentDisplayedCards.Count; i++)
        {
            CreateCardUI(currentDisplayedCards[i]);
        }
    }

    private void CreateCardUI(Card card)
    {
        if (card == null) return;

        GameObject cardUIObject;
        if (CardUIFactoryOverrideForTest != null)
        {
            cardUIObject = CardUIFactoryOverrideForTest(contentTransform);
        }
        else
        {
            if (ObjectPoolManager.instance == null)
            {
                Debug.LogError("[CardDeckViewPanel] ObjectPoolManager is not initialized.");
                return;
            }
            cardUIObject = ObjectPoolManager.instance.GetCardUI(contentTransform);
        }

        if (cardUIObject == null) return;

        CardUI cardUI = cardUIObject.GetComponent<CardUI>();
        if (cardUI != null)
        {
            cardUI.UpdateCardInstance(card);
            cardUI.bIsCardHighlight = (currentMode == CardViewMode.ViewOnly);
            cardUI.enableZoom = false;

            // 이미 선택 목록에 있는 카드면 하이라이트 복원
            if (selectedCards.Contains(card))
            {
                cardUI.OnSelectHighlight();
            }
            else
            {
                cardUI.OffSelectHighlight();
            }

            // 클릭 이벤트 바인딩
            cardUI.OnCardClick.RemoveAllListeners();
            cardUI.OnCardClick.AddListener(() => OnCardClicked(cardUI, card));

            _activeCardUIs.Add(new ActiveCardUIEntry(card, cardUIObject, cardUI));
        }
        else
        {
            ReturnOrDestroyCardUI(cardUIObject, null, allowPoolReturn: true);
        }
    }

    #endregion

    #region Card Click & Selection Logic

    private void OnCardClicked(CardUI cardUI, Card card)
    {
        if (card == null || cardUI == null) return;

        switch (currentMode)
        {
            case CardViewMode.ViewOnly:
                HandleViewOnlyClick(card);
                break;

            case CardViewMode.SingleSelect:
                HandleSingleSelectClick(cardUI, card);
                break;

            case CardViewMode.MultiSelect:
                HandleMultiSelectClick(cardUI, card);
                break;

            case CardViewMode.UpgradeSelect:
                HandleUpgradeSelectClick(cardUI, card);
                break;
        }
    }

    private void HandleViewOnlyClick(Card card)
    {
        ShowCardDetail(card);
    }

    private void HandleSingleSelectClick(CardUI cardUI, Card card)
    {
        if (selectedCards.Contains(card))
        {
            // 이미 선택된 카드를 다시 누르면 선택 해제
            selectedCards.Remove(card);
            cardUI.OffSelectHighlight();
        }
        else
        {
            // 다른 카드가 이미 선택되어 있으면 기존 선택 해제
            if (selectedCards.Count > 0)
            {
                Card prevCard = selectedCards[0];
                int prevIdx = FindActiveCardUIIndex(prevCard);
                if (prevIdx >= 0)
                {
                    CardUI prevUI = _activeCardUIs[prevIdx].cardUI;
                    if (prevUI != null)
                    {
                        prevUI.OffSelectHighlight();
                    }
                }
                selectedCards.Clear();
            }

            selectedCards.Add(card);
            cardUI.OnSelectHighlight();
        }

        UpdateConfirmButtonUI();
    }

    private void HandleMultiSelectClick(CardUI cardUI, Card card)
    {
        if (selectedCards.Contains(card))
        {
            selectedCards.Remove(card);
            cardUI.OffSelectHighlight();
        }
        else
        {
            if (selectedCards.Count < targetSelectCount)
            {
                selectedCards.Add(card);
                cardUI.OnSelectHighlight();
            }
            else
            {
                Debug.LogWarning($"[CardDeckViewPanel] 최대 {targetSelectCount}장까지만 선택할 수 있습니다.");
            }
        }

        UpdateConfirmButtonUI();
    }

    private void HandleUpgradeSelectClick(CardUI cardUI, Card card)
    {
        // 1장 단일 선택 처리 후 상세 정보 또는 강화 프리뷰 열기
        HandleSingleSelectClick(cardUI, card);
    }

    private void ShowCardDetail(Card card)
    {
        if (_cardDetailHandler == null && UIManager.instance != null)
        {
            GameObject uiObj = UIManager.instance.OpenUI(UIConstants.PANEL_CARD_DETAIL, this.uiLayerType, false);
            if (uiObj != null)
            {
                _cardDetailHandler = uiObj.GetComponent<CardDetailPanel>();
            }
        }

        if (_cardDetailHandler != null)
        {
            _cardDetailHandler.uiLayerType = this.uiLayerType;
            _cardDetailHandler.OnCardCheckUI(card);
        }
        else
        {
            Debug.LogError("[CardDeckViewPanel] CardDetailPanel could not be resolved via UIManager.");
        }
    }

    #endregion

    #region Confirm & Close Handling

    private void UpdateConfirmButtonUI()
    {
        if (confirmButton == null) return;

        if (currentMode == CardViewMode.ViewOnly)
        {
            confirmButton.interactable = false;
            confirmButton.gameObject.SetActive(false);
            return;
        }

        confirmButton.gameObject.SetActive(true);

        bool isReady = selectedCards.Count == targetSelectCount;
        confirmButton.interactable = isReady;

        if (confirmButtonText != null)
        {
            confirmButtonText.text = isReady
                ? _confirmButtonLabel
                : $"선택 ({selectedCards.Count}/{targetSelectCount})";
        }
    }

    public void OnConfirmClicked()
    {
        if (currentMode == CardViewMode.ViewOnly || selectedCards.Count != targetSelectCount)
        {
            Debug.LogWarning($"[CardDeckViewPanel] {targetSelectCount}장을 선택해야 합니다. (현재: {selectedCards.Count})");
            return;
        }

        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        var result = new List<Card>(selectedCards);
        var confirmCallback = _onConfirmCallback;
        _onConfirmCallback = null;
        _onCancelCallback = null;

        Close();
        confirmCallback?.Invoke(result);
    }

    public void OnCloseClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Close();
    }

    public override void OnClose()
    {
        var cancelCallback = _onCancelCallback;
        _onConfirmCallback = null;
        _onCancelCallback = null;
        selectedCards.Clear();
        _sourceCards.Clear();
        currentDisplayedCards.Clear();
        currentMode = CardViewMode.ViewOnly;
        _confirmButtonLabel = "확인";
        _isMasterDeckMode = false;
        _isCompendiumMode = false;

        UpdateConfirmButtonUI();
        UnregisterPlayerEvents();
        ClearAllCardUIs(allowPoolReturn: true);

        base.OnClose();
        cancelCallback?.Invoke();
    }

    #endregion

    #region Master Deck Event Handlers (IOnAddCard, IOnRemoveCard, etc.)

    public void OnAddCard(Card card)
    {
        if (!_isMasterDeckMode) return;
        if (card == null) return;

        _sourceCards.Add(card);
        ApplyFilterSortAndRefreshUI();
    }

    public void OnRemoveCard(Card card)
    {
        if (!_isMasterDeckMode) return;
        if (card == null) return;

        _sourceCards.Remove(card);
        currentDisplayedCards.Remove(card);
        int idx = FindActiveCardUIIndex(card);
        if (idx >= 0)
        {
            ActiveCardUIEntry entry = _activeCardUIs[idx];
            _activeCardUIs.RemoveAt(idx);
            ReturnOrDestroyCardUI(entry.uiObject, entry.cardUI, allowPoolReturn: true);
        }
    }

    public void OnCardUpgrade(Card card)
    {
        if (!_isMasterDeckMode) return;
        if (card == null) return;

        int idx = FindActiveCardUIIndex(card);
        if (idx >= 0)
        {
            CardUI cardUI = _activeCardUIs[idx].cardUI;
            if (cardUI != null)
            {
                cardUI.UpdateCardInstance(card);
            }
        }
    }

    public void OnCardsRefreshed()
    {
        if (!_isMasterDeckMode) return;

        var p = GetPlayer();
        if (p != null && p.deck != null)
        {
            _sourceCards.Clear();
            var deckCards = p.deck.GetCards();
            if (deckCards != null)
            {
                for (int i = 0; i < deckCards.Count; i++)
                {
                    if (deckCards[i] != null)
                    {
                        _sourceCards.Add(deckCards[i]);
                    }
                }
            }
            ApplyFilterSortAndRefreshUI();
        }
    }

    #endregion
}
