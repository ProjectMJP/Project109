using System;
using System.Collections.Generic;
using GameItem.Types;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 은신처 기록 보관소(CompendiumArchive)에서 카드 도감과 유물 도감을 통합 열람하는 패널입니다.
/// ItemObtainSource.TestOnly 항목을 기본 제외하고 WeaponClass(무기군) 단일 기준 필터링을 제공합니다.
/// </summary>
public class CompendiumArchivePanel : UIPanelBase
{
    public enum CompendiumTab
    {
        Cards = 0,
        Relics = 1
    }

    [Header("Header & Tabs")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private Button cardsTabButton;
    [SerializeField] private TextMeshProUGUI cardsTabText;
    [SerializeField] private Button relicsTabButton;
    [SerializeField] private TextMeshProUGUI relicsTabText;
    [SerializeField] private Button closeButton;

    [Header("Filter & Sort Controls")]
    [SerializeField] private Button classFilterButton;
    [SerializeField] private TextMeshProUGUI classFilterText;
    [SerializeField] private Button rarityFilterButton;
    [SerializeField] private TextMeshProUGUI rarityFilterText;
    [SerializeField] private Button obtainSourceFilterButton;
    [SerializeField] private TextMeshProUGUI obtainSourceFilterText;
    [SerializeField] private Button sortCriteriaButton;
    [SerializeField] private TextMeshProUGUI sortCriteriaText;
    [SerializeField] private Button sortDirectionButton;
    [SerializeField] private TextMeshProUGUI sortDirectionText;

    [Header("Content Containers")]
    [SerializeField] private GameObject cardScrollRoot;
    [SerializeField] private Transform cardContentTransform;
    [SerializeField] private GameObject relicScrollRoot;
    [SerializeField] private Transform relicContentTransform;
    [SerializeField] private TextMeshProUGUI countSummaryText;

    private static readonly Color ActiveTabColor = UIStyleTokens.PrimaryButtonBackground;
    private static readonly Color InactiveTabColor = UIStyleTokens.SurfaceElevated;

    private readonly List<Card> _sourceCards = new List<Card>();
    private readonly List<RelicData> _sourceRelics = new List<RelicData>();
    private readonly List<Card> _displayedCards = new List<Card>();
    private readonly List<RelicData> _displayedRelics = new List<RelicData>();
    private readonly List<GameObject> _activeCardUIs = new List<GameObject>();
    private readonly List<RelicCompendiumItemUI> _activeRelicUIs = new List<RelicCompendiumItemUI>();
    private readonly List<string> _classFilterOptions = new List<string>();

    private CompendiumTab _activeTab = CompendiumTab.Cards;
    private string _classFilter = CompendiumCatalogService.ClassFilterAll;
    private CompendiumCardRarityFilter _cardRarityFilter = CompendiumCardRarityFilter.All;
    private CompendiumCardObtainSourceFilter _cardObtainFilter = CompendiumCardObtainSourceFilter.All;
    private CompendiumCardSortCriteria _cardSortCriteria = CompendiumCardSortCriteria.Rarity;
    private CompendiumRelicRarityFilter _relicRarityFilter = CompendiumRelicRarityFilter.All;
    private CompendiumRelicObtainSourceFilter _relicObtainFilter = CompendiumRelicObtainSourceFilter.All;
    private CompendiumRelicSortCriteria _relicSortCriteria = CompendiumRelicSortCriteria.Rarity;
    private bool _isSortAscending = true;
    private bool _listenersBound;

    public CompendiumTab ActiveTab => _activeTab;
    public string CurrentClassFilter => _classFilter;
    public IReadOnlyList<string> ClassFilterOptions => _classFilterOptions;
    public IReadOnlyList<Card> CurrentDisplayedCards => _displayedCards;
    public IReadOnlyList<RelicData> CurrentDisplayedRelics => _displayedRelics;
    public int ActiveCardUICount => _activeCardUIs.Count;
    public override bool DestroyOnClose => false;

    public Func<Transform, GameObject> CardUIFactoryOverrideForTest { get; set; }
    public Action<GameObject> CardUIReturnOverrideForTest { get; set; }

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;
        BindListeners();
    }

    protected override void OnEnable()
    {
        blockWorldInput = true;
        BindListeners();
        base.OnEnable();
    }

    public override void OnClose()
    {
        ClearSpawnedCardUIs(allowPoolReturn: true);
        ClearSpawnedRelicUIs();
        base.OnClose();
    }

    protected override void OnDisable()
    {
        // OnDisable() 중 SetParent 풀 반환 금지: 비정상 비활성화 폴백 정리만 수행
        ClearSpawnedCardUIs(allowPoolReturn: false);
        ClearSpawnedRelicUIs();
        base.OnDisable();
    }

    private void OnDestroy()
    {
        ClearSpawnedCardUIs(allowPoolReturn: false);
        ClearSpawnedRelicUIs();
    }

    private void BindListeners()
    {
        if (_listenersBound) return;
        _listenersBound = true;

        if (cardsTabButton != null)
        {
            cardsTabButton.onClick.RemoveAllListeners();
            cardsTabButton.onClick.AddListener(() => SwitchTab(CompendiumTab.Cards));
        }
        if (relicsTabButton != null)
        {
            relicsTabButton.onClick.RemoveAllListeners();
            relicsTabButton.onClick.AddListener(() => SwitchTab(CompendiumTab.Relics));
        }
        if (closeButton != null)
        {
            closeButton.onClick.RemoveAllListeners();
            closeButton.onClick.AddListener(Close);
        }
        if (classFilterButton != null)
        {
            classFilterButton.onClick.RemoveAllListeners();
            classFilterButton.onClick.AddListener(CycleClassFilter);
        }
        if (rarityFilterButton != null)
        {
            rarityFilterButton.onClick.RemoveAllListeners();
            rarityFilterButton.onClick.AddListener(CycleRarityFilter);
        }
        if (obtainSourceFilterButton != null)
        {
            obtainSourceFilterButton.onClick.RemoveAllListeners();
            obtainSourceFilterButton.onClick.AddListener(CycleObtainSourceFilter);
        }
        if (sortCriteriaButton != null)
        {
            sortCriteriaButton.onClick.RemoveAllListeners();
            sortCriteriaButton.onClick.AddListener(CycleSortCriteria);
        }
        if (sortDirectionButton != null)
        {
            sortDirectionButton.onClick.RemoveAllListeners();
            sortDirectionButton.onClick.AddListener(ToggleSortDirection);
        }
    }

    /// <summary>
    /// 카드 + 유물 통합 도감을 엽니다. TestOnly 항목은 방어적으로 제외합니다.
    /// </summary>
    public void OpenArchive(
        IReadOnlyList<Card> cards,
        IReadOnlyList<RelicData> relics,
        CompendiumTab initialTab = CompendiumTab.Cards)
    {
        BindListeners();

        _sourceCards.Clear();
        if (cards != null)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                Card card = cards[i];
                if (card != null && card.cardData != null && card.cardData.obtainSource != ItemObtainSource.TestOnly)
                {
                    _sourceCards.Add(card);
                }
            }
        }

        _sourceRelics.Clear();
        if (relics != null)
        {
            for (int i = 0; i < relics.Count; i++)
            {
                RelicData relic = relics[i];
                if (relic != null && relic.obtainSource != ItemObtainSource.TestOnly)
                {
                    _sourceRelics.Add(relic);
                }
            }
        }

        _activeTab = initialTab;
        CompendiumCatalogService.BuildClassFilterOptionsInto(_classFilterOptions, _sourceCards, _sourceRelics);
        _classFilter = CompendiumCatalogService.ClassFilterAll;
        _cardRarityFilter = CompendiumCardRarityFilter.All;
        _cardObtainFilter = CompendiumCardObtainSourceFilter.All;
        _cardSortCriteria = CompendiumCardSortCriteria.Rarity;
        _relicRarityFilter = CompendiumRelicRarityFilter.All;
        _relicObtainFilter = CompendiumRelicObtainSourceFilter.All;
        _relicSortCriteria = CompendiumRelicSortCriteria.Rarity;
        _isSortAscending = true;

        if (titleText != null)
        {
            titleText.text = "기록 보관소 (통합 도감)";
        }

        RefreshCurrentTabView();
    }

    public void SwitchTab(CompendiumTab tab)
    {
        _activeTab = tab;
        RefreshCurrentTabView();
    }

    public void CycleClassFilter()
    {
        if (_classFilterOptions.Count == 0)
        {
            CompendiumCatalogService.BuildClassFilterOptionsInto(_classFilterOptions, _sourceCards, _sourceRelics);
        }

        _classFilter = CompendiumCatalogService.GetNextClassFilter(_classFilter, _classFilterOptions);
        RefreshCurrentTabView();
    }

    public void SetClassFilter(string filter)
    {
        _classFilter = CompendiumCatalogService.NormalizeClassFilter(filter);
        RefreshCurrentTabView();
    }

    public void CycleRarityFilter()
    {
        if (_activeTab == CompendiumTab.Cards)
        {
            _cardRarityFilter = (CompendiumCardRarityFilter)(((int)_cardRarityFilter + 1) % 5);
        }
        else
        {
            _relicRarityFilter = (CompendiumRelicRarityFilter)(((int)_relicRarityFilter + 1) % 7);
        }
        RefreshCurrentTabView();
    }

    public void CycleObtainSourceFilter()
    {
        if (_activeTab == CompendiumTab.Cards)
        {
            _cardObtainFilter = (CompendiumCardObtainSourceFilter)(((int)_cardObtainFilter + 1) % 4);
        }
        else
        {
            _relicObtainFilter = (CompendiumRelicObtainSourceFilter)(((int)_relicObtainFilter + 1) % 5);
        }
        RefreshCurrentTabView();
    }

    public void CycleSortCriteria()
    {
        if (_activeTab == CompendiumTab.Cards)
        {
            _cardSortCriteria = (CompendiumCardSortCriteria)(((int)_cardSortCriteria + 1) % 3);
        }
        else
        {
            _relicSortCriteria = (CompendiumRelicSortCriteria)(((int)_relicSortCriteria + 1) % 2);
        }
        RefreshCurrentTabView();
    }

    public void ToggleSortDirection()
    {
        _isSortAscending = !_isSortAscending;
        RefreshCurrentTabView();
    }

    private void RefreshCurrentTabView()
    {
        UpdateTabVisuals();
        UpdateFilterBarLabels();

        bool isCards = _activeTab == CompendiumTab.Cards;
        if (cardScrollRoot != null) cardScrollRoot.SetActive(isCards);
        if (relicScrollRoot != null) relicScrollRoot.SetActive(!isCards);

        // 카드·유물 필터 결과 리스트는 탭과 무관하게 항상 동기화
        CompendiumCatalogService.FilterAndSortCardsInto(
            _sourceCards,
            _displayedCards,
            applyCompendiumFilters: true,
            _classFilter,
            _cardRarityFilter,
            CompendiumCardTypeFilter.All,
            _cardObtainFilter,
            _cardSortCriteria,
            _isSortAscending);

        CompendiumCatalogService.FilterAndSortRelicsInto(
            _sourceRelics,
            _displayedRelics,
            _relicRarityFilter,
            _relicObtainFilter,
            _relicSortCriteria,
            _isSortAscending,
            _classFilter);

        if (isCards)
        {
            ClearSpawnedRelicUIs();
            RebuildCardGrid();
            if (countSummaryText != null)
            {
                countSummaryText.text = $"카드 {_displayedCards.Count} / {_sourceCards.Count}";
            }
        }
        else
        {
            ClearSpawnedCardUIs();
            RebuildRelicGrid();
            if (countSummaryText != null)
            {
                countSummaryText.text = $"유물 {_displayedRelics.Count} / {_sourceRelics.Count}";
            }
        }
    }

    private void UpdateTabVisuals()
    {
        if (cardsTabButton != null)
        {
            Image img = cardsTabButton.GetComponent<Image>();
            if (img != null) img.color = _activeTab == CompendiumTab.Cards ? ActiveTabColor : InactiveTabColor;
        }
        if (relicsTabButton != null)
        {
            Image img = relicsTabButton.GetComponent<Image>();
            if (img != null) img.color = _activeTab == CompendiumTab.Relics ? ActiveTabColor : InactiveTabColor;
        }
        if (cardsTabText != null) cardsTabText.text = $"카드 도감 ({_sourceCards.Count})";
        if (relicsTabText != null) relicsTabText.text = $"유물 도감 ({_sourceRelics.Count})";
    }

    private void UpdateFilterBarLabels()
    {
        if (classFilterText != null)
        {
            classFilterText.text = CompendiumCatalogService.GetClassFilterLabel(_classFilter);
        }

        if (_activeTab == CompendiumTab.Cards)
        {
            if (rarityFilterText != null)
            {
                rarityFilterText.text = _cardRarityFilter == CompendiumCardRarityFilter.All
                    ? "등급: 전체"
                    : $"등급: {_cardRarityFilter}";
            }
            if (obtainSourceFilterText != null)
            {
                obtainSourceFilterText.text = _cardObtainFilter == CompendiumCardObtainSourceFilter.All
                    ? "획득처: 전체"
                    : $"획득처: {_cardObtainFilter}";
            }
            if (sortCriteriaText != null)
            {
                sortCriteriaText.text = _cardSortCriteria switch
                {
                    CompendiumCardSortCriteria.Cost => "정렬: 코스트",
                    CompendiumCardSortCriteria.Name => "정렬: 이름",
                    _ => "정렬: 등급"
                };
            }
        }
        else
        {
            if (rarityFilterText != null)
            {
                rarityFilterText.text = _relicRarityFilter == CompendiumRelicRarityFilter.All
                    ? "등급: 전체"
                    : $"등급: {_relicRarityFilter}";
            }
            if (obtainSourceFilterText != null)
            {
                obtainSourceFilterText.text = _relicObtainFilter == CompendiumRelicObtainSourceFilter.All
                    ? "획득처: 전체"
                    : $"획득처: {_relicObtainFilter}";
            }
            if (sortCriteriaText != null)
            {
                sortCriteriaText.text = _relicSortCriteria == CompendiumRelicSortCriteria.Name
                    ? "정렬: 이름"
                    : "정렬: 등급";
            }
        }

        if (sortDirectionText != null)
        {
            sortDirectionText.text = _isSortAscending ? "▲ 오름차순" : "▼ 내림차순";
        }
    }

    private void RebuildCardGrid()
    {
        ClearSpawnedCardUIs(allowPoolReturn: true);
        if (cardContentTransform == null)
        {
            return;
        }

        // 은신처 등 최초 진입 시점에는 ObjectPoolManager가 아직 지연 생성되지 않았을 수 있으므로
        // HasInstance 대신 instance 프로퍼티를 직접 조회해 PlayMode 지연 초기화를 허용합니다.
        ObjectPoolManager poolManager = CardUIFactoryOverrideForTest == null ? ObjectPoolManager.instance : null;
        if (CardUIFactoryOverrideForTest == null && poolManager == null)
        {
            return;
        }

        for (int i = 0; i < _displayedCards.Count; i++)
        {
            Card card = _displayedCards[i];
            if (card == null) continue;

            GameObject cardObj = CardUIFactoryOverrideForTest != null
                ? CardUIFactoryOverrideForTest(cardContentTransform)
                : poolManager.GetCardUI(cardContentTransform);
            if (cardObj == null) continue;

            CardUI cardUI = cardObj.GetComponent<CardUI>();
            if (cardUI != null)
            {
                cardUI.UpdateCardInstance(card);
                cardUI.OnCardClick.RemoveAllListeners();
                _activeCardUIs.Add(cardObj);
            }
            else
            {
                ReturnOrDestroyCardUI(cardObj, allowPoolReturn: true);
            }
        }
    }

    private void RebuildRelicGrid()
    {
        ClearSpawnedRelicUIs();
        if (relicContentTransform == null || AssetCacheManager.instance == null)
        {
            return;
        }

        if (!AssetCacheManager.instance.TryGetUI("RelicCompendiumItem", out GameObject itemPrefab) || itemPrefab == null)
        {
            return;
        }

        for (int i = 0; i < _displayedRelics.Count; i++)
        {
            RelicData relic = _displayedRelics[i];
            if (relic == null) continue;

            GameObject itemObj = Instantiate(itemPrefab, relicContentTransform, false);
            RelicCompendiumItemUI itemUI = itemObj.GetComponent<RelicCompendiumItemUI>();
            if (itemUI != null)
            {
                itemUI.Setup(relic);
                _activeRelicUIs.Add(itemUI);
            }
            else
            {
                Destroy(itemObj);
            }
        }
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

    private void ReturnOrDestroyCardUI(GameObject cardObj, bool allowPoolReturn)
    {
        if (cardObj == null) return;

        if (allowPoolReturn)
        {
            if (CardUIReturnOverrideForTest != null)
            {
                if (cardObj.TryGetComponent<CardUI>(out CardUI testCardUI))
                {
                    testCardUI.ResetForPool();
                }
                CardUIReturnOverrideForTest(cardObj);
                return;
            }

            if (ObjectPoolManager.HasInstance && ObjectPoolManager.instance != null && gameObject.scene.isLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(cardObj);
                return;
            }
        }

        if (cardObj.TryGetComponent<CardUI>(out CardUI cardUI))
        {
            cardUI.ResetForPool();
        }
        DestroyOrImmediate(cardObj);
    }

    private void ClearSpawnedCardUIs(bool allowPoolReturn = true)
    {
        for (int i = 0; i < _activeCardUIs.Count; i++)
        {
            ReturnOrDestroyCardUI(_activeCardUIs[i], allowPoolReturn);
        }
        _activeCardUIs.Clear();
    }

    private void ClearSpawnedRelicUIs()
    {
        for (int i = 0; i < _activeRelicUIs.Count; i++)
        {
            RelicCompendiumItemUI item = _activeRelicUIs[i];
            if (item != null && item.gameObject != null)
            {
                DestroyOrImmediate(item.gameObject);
            }
        }
        _activeRelicUIs.Clear();
    }
}
