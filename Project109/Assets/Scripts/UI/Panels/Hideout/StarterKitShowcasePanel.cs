using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using XLua;

/// <summary>
/// 은신처 무장 진열대 전체화면 오버레이 팝업 패널입니다.
/// 코어 및 모드 시작 무장을 좌우 스크롤 목록으로 전시하고, 장착·해금·시작 카드 미리보기·무기 역사 열람을 제공합니다.
/// </summary>
public class StarterKitShowcasePanel : UIPanelBase
{
    [Header("Panel Controls")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI shardBalanceText;
    [SerializeField] private TextMeshProUGUI statusMessageText;
    [SerializeField] private Button closeButton;

    [Header("Horizontal Scroll Showcase")]
    [SerializeField] private ScrollRect showcaseScrollRect;
    [SerializeField] private RectTransform slotContainer;
    [SerializeField] private StarterKitSlotUI slotTemplate;

    private readonly List<StarterKitSlotUI> _spawnedSlots = new List<StarterKitSlotUI>();
    private readonly List<StarterKitData> _sortedKits = new List<StarterKitData>();
    private readonly List<Card> _previewCards = new List<Card>();
    private Player _subscribedPlayer;
    private CardDeckViewPanel _openedDeckPanel;

    public override bool DestroyOnClose => false;
    public override bool CanCloseByCancel => true;

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;

        ValidateRequiredReferences();

        if (slotTemplate != null)
        {
            slotTemplate.gameObject.SetActive(false);
        }

        RegisterPanelListeners();
        LuaManager.OnBeforeLuaEnvDispose -= DisposePreviewCards;
        LuaManager.OnBeforeLuaEnvDispose += DisposePreviewCards;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        RegisterPanelListeners();
        RefreshShowcase();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        UnsubscribePlayerEvents();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        ClearStatusMessage();
        RefreshShowcase();

        if (showcaseScrollRect != null)
        {
            showcaseScrollRect.horizontalNormalizedPosition = 0f;
        }
    }

    public override void OnClose()
    {
        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }

        ClearStatusMessage();

        for (int i = 0; i < _spawnedSlots.Count; i++)
        {
            if (_spawnedSlots[i] != null && _spawnedSlots[i].IsHistoryOpen)
            {
                _spawnedSlots[i].SetHistoryOpen(false, notifyLayout: false);
            }
        }

        // Start Cards 보기용으로 열어두었던 CardDeckViewPanel을 먼저 닫고 참조를 정리합니다.
        if (_openedDeckPanel != null)
        {
            CardDeckViewPanel openedDeckPanel = _openedDeckPanel;
            _openedDeckPanel = null;
            if (openedDeckPanel.gameObject.activeSelf)
            {
                openedDeckPanel.Close();
            }
        }

        // 미리보기용 임시 Lua Card 인스턴스 정리 후 베이스 닫기 모션 종료 수행
        DisposePreviewCards();
        base.OnClose();
    }

    private void OnDestroy()
    {
        LuaManager.OnBeforeLuaEnvDispose -= DisposePreviewCards;
        UnsubscribePlayerEvents();
        DisposePreviewCards();
        ClearSpawnedSlots();
    }

    /// <summary>
    /// ModLoader의 시작 키트 데이터베이스를 코어 -> 모드 순으로 정렬하여 슬롯 목록을 갱신합니다.
    /// </summary>
    public void RefreshShowcase()
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        BindPlayerEvents(player);
        UpdateShardBalanceText(player);

        if (titleText != null)
        {
            titleText.text = "무장 진열대";
        }

        CollectSortedStarterKits();
        RebuildSlots(player);
    }

    private void CollectSortedStarterKits()
    {
        _sortedKits.Clear();

        if (ModLoader.Instance == null || ModLoader.Instance.StarterKitDatabase == null)
        {
            return;
        }

        foreach (StarterKitData kit in ModLoader.Instance.StarterKitDatabase.Values)
        {
            if (kit != null)
            {
                _sortedKits.Add(kit);
            }
        }

        _sortedKits.Sort(CompareStarterKits);
    }

    private static int CompareStarterKits(StarterKitData a, StarterKitData b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a == null) return 1;
        if (b == null) return -1;

        // 1. 바닐라(Core) 우선, 유저 모드 후순위 배치
        int coreCompare = b.isCoreMod.CompareTo(a.isCoreMod);
        if (coreCompare != 0) return coreCompare;

        // 2. 명시적 정렬 순서
        int orderCompare = a.sortOrder.CompareTo(b.sortOrder);
        if (orderCompare != 0) return orderCompare;

        // 3. 모드 로더 로딩 순서
        int loadCompare = a.loadOrder.CompareTo(b.loadOrder);
        if (loadCompare != 0) return loadCompare;

        return string.Compare(a.loadoutId, b.loadoutId, StringComparison.Ordinal);
    }

    private void RebuildSlots(Player player)
    {
        ClearSpawnedSlots();
        if (slotContainer == null || slotTemplate == null) return;

        TMP_FontAsset sharedFont = TMPFontUtility.ResolveDefaultFont(titleText, shardBalanceText, statusMessageText);

        for (int i = 0; i < _sortedKits.Count; i++)
        {
            StarterKitData kit = _sortedKits[i];
            StarterKitSlotUI slotInstance = Instantiate(slotTemplate, slotContainer, false);
            slotInstance.name = $"StarterKitSlot_{kit.loadoutId}";
            slotInstance.gameObject.SetActive(true);
            slotInstance.Bind(
                kit,
                player,
                sharedFont,
                HandleWeaponClicked,
                HandleViewStartCardsClicked,
                HandleSlotLayoutChanged);

            _spawnedSlots.Add(slotInstance);
        }

        RebuildScrollContainerLayout();
    }

    private void RefreshSlotStatesOnly(Player player)
    {
        for (int i = 0; i < _spawnedSlots.Count; i++)
        {
            if (_spawnedSlots[i] != null)
            {
                _spawnedSlots[i].RefreshState(player);
            }
        }
    }

    private void ClearSpawnedSlots()
    {
        for (int i = 0; i < _spawnedSlots.Count; i++)
        {
            if (_spawnedSlots[i] != null)
            {
                _spawnedSlots[i].Clear();
                Destroy(_spawnedSlots[i].gameObject);
            }
        }
        _spawnedSlots.Clear();
    }

    private void HandleWeaponClicked(StarterKitData kitData)
    {
        if (kitData == null) return;

        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null)
        {
            ShowStatusMessage("플레이어 데이터를 찾을 수 없습니다.", isError: true);
            return;
        }

        if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            ShowStatusMessage("던전 탐색 중에는 시작 무장을 변경할 수 없습니다.", isError: true);
            return;
        }

        if (player.IsStarterKitUnlocked(kitData))
        {
            if (string.Equals(player.selectedStarterKitId, kitData.loadoutId, StringComparison.Ordinal))
            {
                ShowStatusMessage($"'{kitData.LocalizedDisplayName}' 무장이 이미 장착되어 있습니다.", isError: false);
                return;
            }

            if (StarterKitService.TryEquipStarterKit(player, kitData))
            {
                RefreshSlotStatesOnly(player);
                ShowStatusMessage($"'{kitData.LocalizedDisplayName}' 무장을 장착했습니다.", isError: false);
            }
            return;
        }

        if (StarterKitService.TryUnlockAndEquipStarterKit(player, kitData, out string failReason))
        {
            UpdateShardBalanceText(player);
            RefreshSlotStatesOnly(player);
            ShowStatusMessage($"'{kitData.LocalizedDisplayName}' 무장을 해금하고 장착했습니다!", isError: false);
        }
        else
        {
            ShowStatusMessage(failReason, isError: true);
        }
    }

    private void HandleViewStartCardsClicked(StarterKitData kitData)
    {
        if (kitData == null || UIManager.instance == null) return;

        BuildPreviewCards(kitData);

        CardDeckViewPanel deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, false);
        if (deckPanel == null)
        {
            DisposePreviewCards();
            ShowStatusMessage("시작 카드 보기 패널을 열 수 없습니다.", isError: true);
            return;
        }

        _openedDeckPanel = deckPanel;
        deckPanel.uiLayerType = UILayerType.Popup;
        UIManager.instance.PushActiveUIPanel(deckPanel);

        string panelTitle = $"{kitData.LocalizedDisplayName} 시작 카드";
        deckPanel.Open(panelTitle, _previewCards, CardViewMode.ViewOnly);
    }

    private void BuildPreviewCards(StarterKitData kitData)
    {
        DisposePreviewCards();

        if (kitData == null || kitData.startCards == null ||
            ModLoader.Instance == null || ModLoader.Instance.CardDatabase == null)
        {
            return;
        }

        for (int i = 0; i < kitData.startCards.Count; i++)
        {
            string cardId = kitData.startCards[i];
            if (string.IsNullOrEmpty(cardId)) continue;

            if (!ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData cardData) || cardData == null)
            {
                Debug.LogWarning($"[StarterKitShowcasePanel] 시작 카드 '{cardId}'를 CardDatabase에서 찾을 수 없습니다.");
                continue;
            }

            // 미리보기 전용 임시 카드이므로 owner는 null, 음수 runtimeID를 부여해 실제 덱 카드와 ID 충돌 방지
            Card previewCard = ModObjectFactory.CreateCard(cardData, null, -30000 - i);
            if (previewCard != null)
            {
                _previewCards.Add(previewCard);
            }
        }
    }

    private void DisposePreviewCards()
    {
        for (int i = 0; i < _previewCards.Count; i++)
        {
            if (_previewCards[i] != null)
            {
                _previewCards[i].Dispose();
            }
        }
        _previewCards.Clear();
    }

    private void HandleSlotLayoutChanged(StarterKitSlotUI changedSlot)
    {
        RebuildScrollContainerLayout();
    }

    private void RebuildScrollContainerLayout()
    {
        if (slotContainer != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(slotContainer);
        }
    }

    private void BindPlayerEvents(Player player)
    {
        if (ReferenceEquals(_subscribedPlayer, player)) return;

        UnsubscribePlayerEvents();
        _subscribedPlayer = player;

        if (_subscribedPlayer != null && _subscribedPlayer.playerStat != null)
        {
            _subscribedPlayer.playerStat.OnMemorySharpChanged += HandleMemorySharpChanged;
        }
    }

    private void UnsubscribePlayerEvents()
    {
        if (_subscribedPlayer != null && _subscribedPlayer.playerStat != null)
        {
            _subscribedPlayer.playerStat.OnMemorySharpChanged -= HandleMemorySharpChanged;
        }
        _subscribedPlayer = null;
    }

    private void HandleMemorySharpChanged(int currentShards)
    {
        UpdateShardBalanceText(_subscribedPlayer);
        RefreshSlotStatesOnly(_subscribedPlayer);
    }

    private void UpdateShardBalanceText(Player player)
    {
        if (shardBalanceText == null) return;

        int shards = (player != null && player.playerStat != null)
            ? player.playerStat.InGameCurrencyMemorySharp
            : 0;
        shardBalanceText.text = $"보유 기억의 조각: <color=#FFE066>{shards}</color>";
    }

    private void ShowStatusMessage(string message, bool isError)
    {
        if (statusMessageText == null) return;

        statusMessageText.text = message;
        statusMessageText.color = isError
            ? new Color(1f, 0.56f, 0.52f, 1f)
            : new Color(0.62f, 0.90f, 1f, 1f);
    }

    private void ClearStatusMessage()
    {
        if (statusMessageText != null)
        {
            statusMessageText.text = string.Empty;
        }
    }

    private void RegisterPanelListeners()
    {
        if (closeButton != null)
        {
            closeButton.onClick.RemoveAllListeners();
            closeButton.onClick.AddListener(HandleCloseClicked);
        }
    }

    private void HandleCloseClicked()
    {
        Close();
    }

    private void ValidateRequiredReferences()
    {
        if (titleText == null || closeButton == null || showcaseScrollRect == null ||
            slotContainer == null || slotTemplate == null)
        {
            Debug.LogError("[StarterKitShowcasePanel] 필수 직렬화 슬롯 참조가 누락되었습니다. StarterKitShowcasePanel.prefab을 확인하세요.", this);
        }
    }
}
