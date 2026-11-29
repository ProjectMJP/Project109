using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ShopPanel : UIPanelBase
{
    private static readonly Color NormalPriceColor = Color.white;
    private static readonly Color DiscountPriceColor = new Color(0.35f, 1f, 0.45f, 1f);
    private static readonly Color InsufficientGoldPriceColor = new Color(1f, 0.42f, 0.38f, 1f);
    private static readonly Color FeedbackErrorColor = new Color(1f, 0.45f, 0.40f, 1f);

    private const string OriginalPriceStrikeHex = "#A0A8B8";
    private const string DiscountPriceHex = "#59FF73";
    private const string InsufficientGoldPriceHex = "#FF6B61";

    public GameObject cardCollection;
    public GameObject relicCollection;
    public GameObject potionCollection;

    public List<CardUI> cardList = new List<CardUI>();
    public List<RelicUI> relicList = new List<RelicUI>();
    public List<GameObject> potionList = new List<GameObject>();

    public Button closeUIButton;

    [Header("Reroll & Feedback Controls")]
    public Button rerollButton;
    public TextMeshProUGUI rerollButtonText;
    public TextMeshProUGUI feedbackText;

    [Header("Slot Overlay Prefabs")]
    [SerializeField] private ShopSlotOverlayUI cardSlotOverlayPrefab;
    [SerializeField] private ShopSlotOverlayUI relicSlotOverlayPrefab;

    private ShopNPC _boundShop;
    private readonly Dictionary<Component, ShopSlotOverlayUI> _slotOverlays = new Dictionary<Component, ShopSlotOverlayUI>();
    private readonly Dictionary<Component, CanvasGroup> _slotCanvasGroups = new Dictionary<Component, CanvasGroup>();

    public ShopNPC BoundShop => _boundShop;
    public bool IsPanelOpen { get; private set; }

    private void Awake()
    {
        ValidateRequiredReferences();
        BindButtonListeners();
    }

    private void Start()
    {
        BindButtonListeners();
    }

    private void OnDestroy()
    {
        UnbindButtonListeners();
        _slotOverlays.Clear();
        _slotCanvasGroups.Clear();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        IsPanelOpen = true;
        BindButtonListeners();
        HideFeedback();
        RefreshShopDisplay();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyNodeContextChanged();
        }
    }

    public override void OnClose()
    {
        IsPanelOpen = false;
        base.OnClose();
        HideFeedback();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyNodeContextChanged();
        }
    }

    public void BindShop(ShopNPC ownerShop)
    {
        _boundShop = ownerShop;
        BindButtonListeners();
        RefreshRerollUI();
    }

    private void BindButtonListeners()
    {
        if (closeUIButton != null)
        {
            closeUIButton.onClick.RemoveListener(CloseUI);
            closeUIButton.onClick.AddListener(CloseUI);
        }

        if (rerollButton != null)
        {
            rerollButton.onClick.RemoveListener(OnRerollClicked);
            rerollButton.onClick.AddListener(OnRerollClicked);
        }
    }

    private void UnbindButtonListeners()
    {
        if (closeUIButton != null)
        {
            closeUIButton.onClick.RemoveListener(CloseUI);
        }

        if (rerollButton != null)
        {
            rerollButton.onClick.RemoveListener(OnRerollClicked);
        }
    }

    /// <summary>
    /// 상점에 생성될 카드, 유물, 포션의 슬롯을 동적으로 확보하고 기존 슬롯을 재사용합니다.
    /// 부족한 수량만 추가 인스턴스화하고 남는 슬롯은 비활성화하여 무한 증식을 방지합니다.
    /// </summary>
    public void CreateStoreItemCollections(int cardNumber, int relicNumber, int potionNumber)
    {
        if (cardList == null) cardList = new List<CardUI>();
        if (relicList == null) relicList = new List<RelicUI>();
        if (potionList == null) potionList = new List<GameObject>();

        cardNumber = Mathf.Max(0, cardNumber);
        relicNumber = Mathf.Max(0, relicNumber);
        potionNumber = Mathf.Max(0, potionNumber);

        EnsureComponentSlots(cardList, cardNumber, cardCollection, "ActionCard", "카드");
        EnsureComponentSlots(relicList, relicNumber, relicCollection, "Relic", "유물");

        if (potionNumber > 0 && potionCollection != null)
        {
            EnsureGameObjectSlots(potionList, potionNumber, potionCollection, "Potion", "포션");
        }
        else
        {
            for (int i = 0; i < potionList.Count; i++)
            {
                if (potionList[i] != null)
                {
                    potionList[i].SetActive(false);
                }
            }
        }
    }

    private void EnsureComponentSlots<T>(
        List<T> slotList,
        int targetCount,
        GameObject container,
        string assetKey,
        string slotLabel) where T : Component
    {
        for (int i = slotList.Count - 1; i >= 0; i--)
        {
            if (slotList[i] == null)
            {
                slotList.RemoveAt(i);
            }
        }

        if (slotList.Count < targetCount)
        {
            if (container == null)
            {
                Debug.LogError($"[ShopPanel] {slotLabel} 컬렉션 컨테이너가 연결되지 않았습니다.");
            }
            else if (AssetCacheManager.instance == null)
            {
                Debug.LogError("[ShopPanel] AssetCacheManager is null!");
            }
            else if (AssetCacheManager.instance.TryGetUI(assetKey, out GameObject prefabObj) && prefabObj != null)
            {
                int needed = targetCount - slotList.Count;
                for (int i = 0; i < needed; i++)
                {
                    GameObject instance = GameObject.Instantiate(prefabObj, container.transform);
                    T component = instance != null ? instance.GetComponent<T>() : null;
                    if (component != null)
                    {
                        slotList.Add(component);
                    }
                    else
                    {
                        Debug.LogError($"[ShopPanel] Failed to get {typeof(T).Name} component from {assetKey} prefab!");
                        if (instance != null)
                        {
                            DestroyOrImmediate(instance);
                        }
                        break;
                    }
                }
            }
            else
            {
                Debug.LogError($"[ShopPanel] Failed to load {assetKey} prefab from AssetCacheManager!");
            }
        }

        for (int i = 0; i < slotList.Count; i++)
        {
            if (slotList[i] != null)
            {
                slotList[i].gameObject.SetActive(i < targetCount);
            }
        }
    }

    private void EnsureGameObjectSlots(
        List<GameObject> slotList,
        int targetCount,
        GameObject container,
        string assetKey,
        string slotLabel)
    {
        for (int i = slotList.Count - 1; i >= 0; i--)
        {
            if (slotList[i] == null)
            {
                slotList.RemoveAt(i);
            }
        }

        if (slotList.Count < targetCount)
        {
            if (container == null)
            {
                Debug.LogError($"[ShopPanel] {slotLabel} 컬렉션 컨테이너가 연결되지 않았습니다.");
            }
            else if (AssetCacheManager.instance == null)
            {
                Debug.LogError("[ShopPanel] AssetCacheManager is null!");
            }
            else if (AssetCacheManager.instance.TryGetUI(assetKey, out GameObject prefabObj) && prefabObj != null)
            {
                int needed = targetCount - slotList.Count;
                for (int i = 0; i < needed; i++)
                {
                    GameObject instance = GameObject.Instantiate(prefabObj, container.transform);
                    if (instance != null)
                    {
                        slotList.Add(instance);
                    }
                }
            }
            else
            {
                Debug.LogError($"[ShopPanel] Failed to load {assetKey} prefab from AssetCacheManager!");
            }
        }

        for (int i = 0; i < slotList.Count; i++)
        {
            if (slotList[i] != null)
            {
                slotList[i].SetActive(i < targetCount);
            }
        }
    }

    public static int GetCardPrice(CardData card)
    {
        return ShopNPC.CalculateCardPrice(card, false);
    }

    public static int GetCardPrice(CardData card, Player player)
    {
        return ShopNPC.CalculateCardPrice(card, player);
    }

    public static int GetRelicPrice(RelicData relic)
    {
        return ShopNPC.CalculateRelicPrice(relic, false);
    }

    public static int GetRelicPrice(RelicData relic, Player player)
    {
        return ShopNPC.CalculateRelicPrice(relic, player);
    }

    public void RefreshShopDisplay()
    {

        if (_boundShop != null)
        {
            UpdateCardEntries(_boundShop.cardEntries);
            UpdateRelicEntries(_boundShop.relicEntries);
        }
        else
        {
            RefreshActiveSlotPrices();
        }

        RefreshRerollUI();
    }

    public static string FormatSlotPriceText(ShopPriceInfo priceInfo, bool canAfford)
    {
        if (!priceInfo.IsDiscounted)
        {
            return $"{priceInfo.FinalPrice}G";
        }

        string finalColorHex = canAfford ? DiscountPriceHex : InsufficientGoldPriceHex;
        return $"<color={OriginalPriceStrikeHex}><s>{priceInfo.OriginalPrice}G</s></color> <color={finalColorHex}>{priceInfo.FinalPrice}G</color>";
    }

    private int ResolveCurrentGold(Player fallbackPlayer)
    {
        if (_boundShop != null)
        {
            return _boundShop.GetPlayerGold();
        }

        return (fallbackPlayer != null && fallbackPlayer.playerStat != null)
            ? fallbackPlayer.playerStat.InGameCurrencyGold
            : 0;
    }

    public void UpdateCardEntries(List<ShopCardEntry> entries)
    {
        if (cardList == null) cardList = new List<CardUI>();

        int entryCount = entries != null ? entries.Count : 0;
        Player fallbackPlayer = ResolveFallbackPlayer();
        bool hasRelicDiscount = _boundShop == null && ShopNPC.HasDiscountRelic(fallbackPlayer);
        int currentGold = ResolveCurrentGold(fallbackPlayer);

        for (int i = 0; i < cardList.Count; i++)
        {
            CardUI slot = cardList[i];
            if (slot == null) continue;

            slot.OnCardClick.RemoveAllListeners();

            if (i < entryCount && entries[i] != null && entries[i].cardData != null)
            {
                ShopCardEntry entry = entries[i];
                CardData currentCardData = entry.cardData;
                slot.gameObject.SetActive(true);

                if (entry.isSold)
                {
                    ApplySlotSoldState(slot, isSold: true, isCardSlot: true);
                }
                else
                {
                    slot.UpdateCardData(currentCardData);
                    ApplySlotSoldState(slot, isSold: false, isCardSlot: true);

                    int index = i;
                    slot.OnCardClick.AddListener(() => PurchaseCard(currentCardData, index));

                    ShopPriceInfo priceInfo = _boundShop != null
                        ? _boundShop.GetCardSlotPriceInfo(index)
                        : new ShopPriceInfo(
                            currentCardData.BaseGoldValue,
                            GetCardPrice(currentCardData, fallbackPlayer),
                            false,
                            0f,
                            hasRelicDiscount);
                    UpdateSlotPriceLabel(slot, priceInfo, currentGold >= priceInfo.FinalPrice, isCardSlot: true);
                }
            }
            else
            {
                slot.gameObject.SetActive(false);
            }
        }
    }

    public void UpdateRelicEntries(List<ShopRelicEntry> entries)
    {
        if (relicList == null) relicList = new List<RelicUI>();

        int entryCount = entries != null ? entries.Count : 0;
        Player fallbackPlayer = ResolveFallbackPlayer();
        bool hasRelicDiscount = _boundShop == null && ShopNPC.HasDiscountRelic(fallbackPlayer);
        int currentGold = ResolveCurrentGold(fallbackPlayer);

        for (int i = 0; i < relicList.Count; i++)
        {
            RelicUI slot = relicList[i];
            if (slot == null) continue;

            slot.OnRelicClick.RemoveAllListeners();

            if (i < entryCount && entries[i] != null && entries[i].relicData != null)
            {
                ShopRelicEntry entry = entries[i];
                RelicData currentRelicData = entry.relicData;
                slot.gameObject.SetActive(true);

                if (entry.isSold)
                {
                    ApplySlotSoldState(slot, isSold: true, isCardSlot: false);
                }
                else
                {
                    slot.UpdateRelicData(currentRelicData);
                    ApplySlotSoldState(slot, isSold: false, isCardSlot: false);

                    int index = i;
                    slot.OnRelicClick.AddListener(() => PurchaseRelic(currentRelicData, index));

                    ShopPriceInfo priceInfo = _boundShop != null
                        ? _boundShop.GetRelicSlotPriceInfo(index)
                        : new ShopPriceInfo(
                            currentRelicData.BaseGoldValue,
                            GetRelicPrice(currentRelicData, fallbackPlayer),
                            false,
                            0f,
                            hasRelicDiscount);
                    UpdateSlotPriceLabel(slot, priceInfo, currentGold >= priceInfo.FinalPrice, isCardSlot: false);
                }
            }
            else
            {
                slot.gameObject.SetActive(false);
            }
        }
    }

    private void RefreshActiveSlotPrices()
    {
        Player fallbackPlayer = ResolveFallbackPlayer();
        bool hasRelicDiscount = _boundShop == null && ShopNPC.HasDiscountRelic(fallbackPlayer);
        int currentGold = ResolveCurrentGold(fallbackPlayer);

        if (cardList != null)
        {
            for (int i = 0; i < cardList.Count; i++)
            {
                CardUI cardUI = cardList[i];
                if (cardUI == null || !cardUI.gameObject.activeSelf) continue;
                if (_boundShop != null && _boundShop.IsCardSlotPurchased(i)) continue;

                CardData data = cardUI.GetCardData();
                if (data == null) continue;

                ShopPriceInfo priceInfo = _boundShop != null
                    ? _boundShop.GetCardSlotPriceInfo(i)
                    : new ShopPriceInfo(
                        data.BaseGoldValue,
                        GetCardPrice(data, fallbackPlayer),
                        false,
                        0f,
                        hasRelicDiscount);
                UpdateSlotPriceLabel(cardUI, priceInfo, currentGold >= priceInfo.FinalPrice, isCardSlot: true);
            }
        }

        if (relicList != null)
        {
            for (int i = 0; i < relicList.Count; i++)
            {
                RelicUI relicUI = relicList[i];
                if (relicUI == null || !relicUI.gameObject.activeSelf) continue;
                if (_boundShop != null && _boundShop.IsRelicSlotPurchased(i)) continue;

                RelicData data = relicUI.relicData;
                if (data == null) continue;

                ShopPriceInfo priceInfo = _boundShop != null
                    ? _boundShop.GetRelicSlotPriceInfo(i)
                    : new ShopPriceInfo(
                        data.BaseGoldValue,
                        GetRelicPrice(data, fallbackPlayer),
                        false,
                        0f,
                        hasRelicDiscount);
                UpdateSlotPriceLabel(relicUI, priceInfo, currentGold >= priceInfo.FinalPrice, isCardSlot: false);
            }
        }
    }

    private void RefreshRerollUI()
    {
        if (rerollButtonText == null) return;

        Player fallbackPlayer = ResolveFallbackPlayer();
        int currentGold = ResolveCurrentGold(fallbackPlayer);

        if (_boundShop != null)
        {
            int rerollCost = _boundShop.GetCurrentRerollCost();
            bool hasDiscount = _boundShop.IsDiscountActive();
            bool canAfford = currentGold >= rerollCost;
            rerollButtonText.text = $"리롤 ({rerollCost}G)";
            rerollButtonText.color = !canAfford
                ? InsufficientGoldPriceColor
                : (hasDiscount ? DiscountPriceColor : Color.white);
        }
        else
        {
            bool hasDiscount = ShopNPC.HasDiscountRelic(fallbackPlayer);
            int fallbackCost = hasDiscount ? Mathf.RoundToInt(50 * 0.7f) : 50;
            bool canAfford = currentGold >= fallbackCost;
            rerollButtonText.text = $"리롤 ({fallbackCost}G)";
            rerollButtonText.color = !canAfford
                ? InsufficientGoldPriceColor
                : (hasDiscount ? DiscountPriceColor : Color.white);
        }
    }

    private void PurchaseCard(CardData cardData, int slotIndex)
    {
        if (_boundShop != null)
        {
            if (_boundShop.TryPurchaseCard(slotIndex, out string failMessage))
            {
                HideFeedback();
                if (cardList != null && slotIndex >= 0 && slotIndex < cardList.Count && cardList[slotIndex] != null)
                {
                    cardList[slotIndex].OnCardClick.RemoveAllListeners();
                    ApplySlotSoldState(cardList[slotIndex], isSold: true, isCardSlot: true);
                }

                RefreshActiveSlotPrices();
                RefreshRerollUI();
            }
            else
            {
                ShowFeedback(failMessage);
                Debug.LogWarning($"[ShopPanel] {failMessage}");
            }
            return;
        }

        if (cardData == null) return;

        Player player = ResolveFallbackPlayer();
        if (player == null || player.playerStat == null || player.deck == null)
        {
            ShowFeedback("상점 또는 플레이어 정보가 연결되지 않았습니다.");
            return;
        }

        int price = GetCardPrice(cardData, player);
        if (player.playerStat.InGameCurrencyGold < price)
        {
            string msg = $"골드가 부족합니다! (필요: {price}G, 보유: {player.playerStat.InGameCurrencyGold}G)";
            ShowFeedback(msg);
            Debug.LogWarning($"[ShopPanel] {msg}");
            return;
        }

        HideFeedback();
        player.playerStat.InGameCurrencyGold -= price;
        player.deck.AddCard(cardData);
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_SHOP_PURCHASE, 0.04f);
        Debug.Log($"[ShopPanel] {cardData.cardName} 카드를 {price}골드에 구매했습니다.");

        if (cardList != null && slotIndex >= 0 && slotIndex < cardList.Count && cardList[slotIndex] != null)
        {
            cardList[slotIndex].OnCardClick.RemoveAllListeners();
            ApplySlotSoldState(cardList[slotIndex], isSold: true, isCardSlot: true);
        }

        RefreshActiveSlotPrices();
        RefreshRerollUI();
    }

    private void PurchaseRelic(RelicData relicData, int slotIndex)
    {
        if (_boundShop != null)
        {
            if (_boundShop.TryPurchaseRelic(slotIndex, out string failMessage))
            {
                HideFeedback();
                if (relicList != null && slotIndex >= 0 && slotIndex < relicList.Count && relicList[slotIndex] != null)
                {
                    relicList[slotIndex].OnRelicClick.RemoveAllListeners();
                    ApplySlotSoldState(relicList[slotIndex], isSold: true, isCardSlot: false);
                }

                RefreshActiveSlotPrices();
                RefreshRerollUI();
            }
            else
            {
                ShowFeedback(failMessage);
                Debug.LogWarning($"[ShopPanel] {failMessage}");
            }
            return;
        }

        if (relicData == null) return;

        Player player = ResolveFallbackPlayer();
        if (player == null || player.playerStat == null || player.relicManager == null)
        {
            ShowFeedback("상점 또는 플레이어 정보가 연결되지 않았습니다.");
            return;
        }

        int price = GetRelicPrice(relicData, player);
        if (player.playerStat.InGameCurrencyGold < price)
        {
            string msg = $"골드가 부족합니다! (필요: {price}G, 보유: {player.playerStat.InGameCurrencyGold}G)";
            ShowFeedback(msg);
            Debug.LogWarning($"[ShopPanel] {msg}");
            return;
        }

        HideFeedback();
        player.playerStat.InGameCurrencyGold -= price;
        player.AddRelic(relicData.relicName);
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_SHOP_PURCHASE, 0.04f);
        Debug.Log($"[ShopPanel] {relicData.relicName} 유물을 {price}골드에 구매했습니다.");

        if (relicList != null && slotIndex >= 0 && slotIndex < relicList.Count && relicList[slotIndex] != null)
        {
            relicList[slotIndex].OnRelicClick.RemoveAllListeners();
            ApplySlotSoldState(relicList[slotIndex], isSold: true, isCardSlot: false);
        }

        RefreshActiveSlotPrices();
        RefreshRerollUI();
    }

    public void OnRerollClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        if (_boundShop == null)
        {
            ShowFeedback("리롤할 상점 정보가 연결되지 않았습니다.");
            return;
        }

        if (_boundShop.TryReroll(out string failMessage))
        {
            HideFeedback();
            if (_boundShop.GetShopUI() != this)
            {
                int potionCount = potionList != null ? potionList.Count : 0;
                CreateStoreItemCollections(_boundShop.cardEntries.Count, _boundShop.relicEntries.Count, potionCount);
                RefreshShopDisplay();
            }
        }
        else
        {
            ShowFeedback(failMessage);
            Debug.LogWarning($"[ShopPanel] {failMessage}");
        }
    }

    public void ShowFeedback(string message)
    {
        if (feedbackText != null)
        {
            feedbackText.text = message != null ? message : string.Empty;
            feedbackText.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }
    }

    public void HideFeedback()
    {
        if (feedbackText != null)
        {
            feedbackText.text = string.Empty;
            feedbackText.gameObject.SetActive(false);
        }
    }

    public void CloseUI()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Close();
    }

    private void UpdateSlotPriceLabel(Component slotComponent, ShopPriceInfo priceInfo, bool canAfford, bool isCardSlot)
    {
        ShopSlotOverlayUI overlay = GetOrCreateSlotOverlay(slotComponent, isCardSlot);
        if (overlay == null) return;

        Color priceColor = !canAfford
            ? InsufficientGoldPriceColor
            : (priceInfo.IsDiscounted ? DiscountPriceColor : NormalPriceColor);
        overlay.SetPrice(FormatSlotPriceText(priceInfo, canAfford), priceColor, priceInfo.IsDiscounted);
    }

    private void ApplySlotSoldState(Component slotComponent, bool isSold, bool isCardSlot)
    {
        if (slotComponent == null) return;

        // 그리드 레이아웃 자리를 유지하기 위해 슬롯 오브젝트는 활성 상태를 유지
        slotComponent.gameObject.SetActive(true);

        CanvasGroup slotGroup = GetSlotCanvasGroup(slotComponent);
        if (slotGroup != null)
        {
            slotGroup.alpha = isSold ? 0f : 1f;
            slotGroup.interactable = !isSold;
            slotGroup.blocksRaycasts = !isSold;
        }

        if (slotComponent is CardUI cardUI)
        {
            cardUI.SetInteractable(!isSold);
        }
        else if (slotComponent is RelicUI relicUI)
        {
            relicUI.SetInteractable(!isSold);
        }

        ShopSlotOverlayUI overlay = GetOrCreateSlotOverlay(slotComponent, isCardSlot);
        if (overlay != null)
        {
            overlay.SetSold(isSold);
        }
    }

    private ShopSlotOverlayUI GetOrCreateSlotOverlay(Component slotComponent, bool isCardSlot)
    {
        if (slotComponent == null) return null;

        if (_slotOverlays.TryGetValue(slotComponent, out ShopSlotOverlayUI cached) && cached != null)
        {
            return cached;
        }

        ShopSlotOverlayUI existing = slotComponent.GetComponentInChildren<ShopSlotOverlayUI>(true);
        if (existing != null)
        {
            _slotOverlays[slotComponent] = existing;
            return existing;
        }

        ShopSlotOverlayUI prefab = isCardSlot ? cardSlotOverlayPrefab : relicSlotOverlayPrefab;
        if (prefab == null)
        {
            Debug.LogError($"[ShopPanel] {(isCardSlot ? "cardSlotOverlayPrefab" : "relicSlotOverlayPrefab")}이 할당되지 않았습니다. ShopNPCUI.prefab을 확인하세요.", this);
            return null;
        }

        ShopSlotOverlayUI instance = Instantiate(prefab, slotComponent.transform, false);
        _slotOverlays[slotComponent] = instance;
        return instance;
    }

    private CanvasGroup GetSlotCanvasGroup(Component slotComponent)
    {
        if (slotComponent == null) return null;

        if (_slotCanvasGroups.TryGetValue(slotComponent, out CanvasGroup cached) && cached != null)
        {
            return cached;
        }

        CanvasGroup group = slotComponent.GetComponent<CanvasGroup>();
        if (group == null)
        {
            Debug.LogError($"[ShopPanel] 슬롯 오브젝트({slotComponent.name})에 필수 CanvasGroup 컴포넌트가 누락되었습니다. 프리팹을 확인하세요.", slotComponent);
            return null;
        }

        _slotCanvasGroups[slotComponent] = group;
        return group;
    }

    private static Player ResolveFallbackPlayer()
    {
        return GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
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

    private void ValidateRequiredReferences()
    {
        if (rerollButton == null || rerollButtonText == null || feedbackText == null ||
            cardSlotOverlayPrefab == null || relicSlotOverlayPrefab == null)
        {
            Debug.LogError("[ShopPanel] 필수 직렬화 슬롯(리롤 버튼/피드백 텍스트/슬롯 오버레이 프리팹) 참조가 누락되었습니다. ShopNPCUI.prefab을 확인하세요.", this);
        }
    }
}
