using GameItem.Types;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ItemRewardUIHandler : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private PendingRewardEntry _boundEntry;
    private RewardListUIHandler _ownerPanel;
    private RelicData _resolvedRelicData;
    private CardData _resolvedSpecificCard;
    private RewardType _rewardType;
    private int _rewardValue;

    [SerializeField] private Image itemTexture;
    [SerializeField] private TextMeshProUGUI itemText;

    [Header("ItemTextures")]
    [SerializeField] private Sprite goldTexture;
    [SerializeField] private Sprite memorySharpTexture;

    public PendingRewardEntry BoundEntry => _boundEntry;

    public void BindPendingEntry(PendingRewardEntry entry, RewardListUIHandler ownerPanel)
    {
        _boundEntry = entry;
        _ownerPanel = ownerPanel;
        _resolvedRelicData = null;
        _resolvedSpecificCard = null;

        if (entry == null)
        {
            return;
        }

        _rewardType = entry.rewardType == RewardType.Card ? RewardType.CardChoice : entry.rewardType;
        _rewardValue = entry.amount;

        switch (_rewardType)
        {
            case RewardType.Gold:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(true);
                    if (goldTexture != null) itemTexture.sprite = goldTexture;
                }
                if (itemText != null)
                {
                    itemText.text = $"{entry.amount} 골드";
                }
                break;

            case RewardType.MemorySharp:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(true);
                    if (memorySharpTexture != null) itemTexture.sprite = memorySharpTexture;
                }
                if (itemText != null)
                {
                    itemText.text = $"기억의 파편 x{entry.amount}";
                }
                break;

            case RewardType.CardChoice:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(false);
                }
                if (itemText != null)
                {
                    itemText.text = "새로운 기억 보상!";
                }
                break;

            case RewardType.SpecificCard:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(false);
                }
                if (GameItemRewardManager.instance != null)
                {
                    _resolvedSpecificCard = GameItemRewardManager.instance.GetCardDataByName(entry.referenceID);
                }
                if (itemText != null)
                {
                    itemText.text = _resolvedSpecificCard != null ? _resolvedSpecificCard.LocalizedName : "새로운 기억 보상!";
                }
                break;

            case RewardType.Relic:
            case RewardType.SpecificRelic:
                if (GameItemRewardManager.instance != null)
                {
                    _resolvedRelicData = GameItemRewardManager.instance.ResolveOrRollRelicForEntry(entry);
                }

                if (itemTexture != null)
                {
                    if (_resolvedRelicData != null && _resolvedRelicData.iconSprite != null)
                    {
                        itemTexture.sprite = _resolvedRelicData.iconSprite;
                        itemTexture.gameObject.SetActive(true);
                    }
                    else
                    {
                        itemTexture.gameObject.SetActive(false);
                    }
                }

                if (itemText != null)
                {
                    itemText.text = _resolvedRelicData != null ? _resolvedRelicData.LocalizedName : "유물 보상";
                }
                break;

            case RewardType.RelicChoice:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(false);
                }
                if (itemText != null)
                {
                    itemText.text = "보스 유물 보상 (3택 1)";
                }
                break;

            case RewardType.MasterySlot:
                if (itemTexture != null)
                {
                    itemTexture.gameObject.SetActive(false);
                }
                if (itemText != null)
                {
                    itemText.text = "희귀 개조 슬롯 개방!";
                }
                break;
        }
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (_boundEntry == null)
        {
            return;
        }

        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }

        if (_rewardType == RewardType.CardChoice || _rewardType == RewardType.SpecificCard)
        {
            if (UIManager.instance != null)
            {
                CardRewardPanel cardPanel = UIManager.instance.OpenUI<CardRewardPanel>(UIConstants.PANEL_CARD_REWARD, UILayerType.Popup);
                if (cardPanel != null)
                {
                    cardPanel.BindPendingEntry(_boundEntry, _ownerPanel);
                }
            }
            return;
        }

        if (_rewardType == RewardType.RelicChoice)
        {
            if (UIManager.instance != null)
            {
                RelicRewardPanel relicPanel = UIManager.instance.OpenUI<RelicRewardPanel>(UIConstants.PANEL_RELIC_REWARD, UILayerType.Popup);
                if (relicPanel != null)
                {
                    relicPanel.BindPendingEntry(_boundEntry, _ownerPanel);
                }
            }
            return;
        }

        if (_rewardType == RewardType.MasterySlot)
        {
            OpenMasterySlotSelection();
            return;
        }

        if (RunManager.instance != null && RunManager.instance.TryClaimPendingReward(_boundEntry.entryId, _resolvedSpecificCard, _resolvedRelicData))
        {
            if (_ownerPanel != null)
            {
                _ownerPanel.NotifyRewardClaimed();
            }
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (TooltipManager.Instance == null || _boundEntry == null)
        {
            return;
        }

        RectTransform targetRect = transform as RectTransform;
        if ((_rewardType == RewardType.Relic || _rewardType == RewardType.SpecificRelic) && _resolvedRelicData != null)
        {
            TooltipManager.Instance.ShowTooltip(_resolvedRelicData.LocalizedName, _resolvedRelicData.LocalizedDescription, targetRect);
        }
        else if (_rewardType == RewardType.CardChoice)
        {
            int count = _boundEntry.amount > 0 ? _boundEntry.amount : 4;
            TooltipManager.Instance.ShowTooltip("카드 보상", $"제시된 {count}장의 카드 중 1장을 선택해 덱에 추가합니다.", targetRect);
        }
        else if (_rewardType == RewardType.RelicChoice)
        {
            int count = _boundEntry.amount > 0 ? _boundEntry.amount : 3;
            TooltipManager.Instance.ShowTooltip("보스 유물 보상", $"제시된 {count}개의 유물 중 1개를 선택해 획득합니다.", targetRect);
        }
        else if (_rewardType == RewardType.Gold)
        {
            TooltipManager.Instance.ShowTooltip("골드", $"{_rewardValue} 골드를 획득합니다.", targetRect);
        }
        else if (_rewardType == RewardType.MemorySharp)
        {
            TooltipManager.Instance.ShowTooltip("기억의 파편", $"기억의 파편 {_rewardValue}개를 획득합니다.", targetRect);
        }
        else if (_rewardType == RewardType.MasterySlot)
        {
            TooltipManager.Instance.ShowTooltip("희귀 특수 개조 슬롯", "개조 가능한 카드 1장을 선택해 고유 특성 분기를 영구 장착합니다.", targetRect);
        }
    }

    private void OpenMasterySlotSelection()
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.deck == null || UIManager.instance == null || _boundEntry == null)
        {
            return;
        }

        var eligibleCards = new System.Collections.Generic.List<Card>();
        var allCards = player.deck.GetCards();
        for (int i = 0; i < allCards.Count; i++)
        {
            if (allCards[i] != null && allCards[i].CanApplyMastery)
            {
                eligibleCards.Add(allCards[i]);
            }
        }

        if (eligibleCards.Count == 0)
        {
            return;
        }

        string entryId = _boundEntry.entryId;
        CardDeckViewPanel deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, true);
        if (deckPanel != null)
        {
            deckPanel.Open(
                "희귀 개조할 카드 선택",
                eligibleCards,
                CardViewMode.SingleSelect,
                targetSelectCount: 1,
                onConfirm: selected =>
                {
                    if (selected == null || selected.Count == 0 || selected[0] == null) return;
                    Card chosenCard = selected[0];
                    if (UIManager.instance != null && chosenCard.CanApplyMastery)
                    {
                        CardMasteryUpgradePanel masteryPanel = UIManager.instance.OpenUI<CardMasteryUpgradePanel>(
                            UIConstants.PANEL_MASTERY_UPGRADE,
                            UILayerType.Popup,
                            true);
                        if (masteryPanel != null)
                        {
                            masteryPanel.CreateMasteryChoices(chosenCard, (card, masteryId) =>
                            {
                                if (RunManager.instance != null && RunManager.instance.TryClaimMasterySlotReward(entryId, card, masteryId))
                                {
                                    if (_ownerPanel != null)
                                    {
                                        _ownerPanel.NotifyRewardClaimed();
                                    }
                                }
                            });
                        }
                    }
                },
                confirmLabel: "개조 선택");
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
    }
}
