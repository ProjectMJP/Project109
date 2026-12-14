using UnityEngine;
using UnityEngine.UI;

public class CardUpgradeDetailView : MonoBehaviour
{
    private Card currentCardInstance;
    private Card _previewUpgradedCard;

    [SerializeField] private CardUI currentCard;
    [SerializeField] private CardUI upgradeCard;

    public Button upgradeCardButton;

    void Start()
    {
        upgradeCardButton.onClick.AddListener(StartUpgradeCards);
        gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        DisposePreviewCard();
    }

    private void OnDestroy()
    {
        DisposePreviewCard();
    }

    private void DisposePreviewCard()
    {
        if (_previewUpgradedCard != null)
        {
            _previewUpgradedCard.Dispose();
            _previewUpgradedCard = null;
        }
    }

    //클릭한 카드 데이터를 확인하고 화면 상에 보여줌
    public void OnCardCheckUI(Card card)
    {
        Debug.Log("OnCardCheckUI");
        if (currentCard == null || upgradeCard == null || card == null || card.cardData == null)
        {
            Debug.Log("[CardUpgradeDetailView] OnCardCheckUI() : 카드가 없거나 카드의 데이터가 없습니다.");
            return;
        }

        DisposePreviewCard();
        currentCardInstance = card;

        currentCard.UpdateCardInstance(card);
        currentCard.bIsCardHighlight = false;

        upgradeCard.UpdateCardInstance(card);
        upgradeCard.bIsCardHighlight = false;

        gameObject.SetActive(true);
    }

    public void StartUpgradeCards()
    {
        if (currentCardInstance != null && UIManager.instance != null && currentCardInstance.CanUpgrade)
        {
            int stageSeed = RunManager.instance != null && RunManager.instance.currentExploreNode != null && RunManager.instance.currentExploreNode.encounterData != null
                ? RunManager.instance.currentExploreNode.encounterData.stageSeed
                : 0;
            CardMasteryUpgradePanel branchPanel = UIManager.instance.OpenUI<CardMasteryUpgradePanel>(
                UIConstants.PANEL_MASTERY_UPGRADE,
                UILayerType.Popup,
                true);
            if (branchPanel != null)
            {
                CardUpgradePanel upgradePanel = GetComponentInParent<CardUpgradePanel>();
                branchPanel.CreateUpgradeChoices(currentCardInstance, stageSeed, false, (selectedCard, rolledChoice) =>
                {
                    if (GameSceneManager.instance != null && GameSceneManager.instance.player != null &&
                        GameSceneManager.instance.player.deck.UpgradeCard(
                            selectedCard,
                            rolledChoice.UpgradeId,
                            appliedRatio: rolledChoice.rolledRatio))
                    {
                        if (upgradePanel != null)
                        {
                            upgradePanel.NotifyUpgradeCompleted();
                            upgradePanel.Close();
                        }
                    }
                });
            }
        }
        gameObject.SetActive(false);
    }
}
