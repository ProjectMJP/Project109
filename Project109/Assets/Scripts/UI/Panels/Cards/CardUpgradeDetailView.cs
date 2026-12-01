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

        string evolveId = card.GetPendingEvolveCardId();
        if (!string.IsNullOrEmpty(evolveId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.CardDatabase != null &&
            ModLoader.Instance.CardDatabase.TryGetValue(evolveId, out CardData evolvedData))
        {
            upgradeCard.UpdateCardData(evolvedData);
            upgradeCard.bIsCardHighlight = false;
        }
        else if (card.CanUpgrade)
        {
            _previewUpgradedCard = card.Clone(card.owner);
            _previewUpgradedCard.ApplyUpgradeStep();
            upgradeCard.UpdateCardInstance(_previewUpgradedCard);
            upgradeCard.bIsCardHighlight = false;
        }

        gameObject.SetActive(true);
    }

    public void StartUpgradeCards()
    {
        bool upgraded = false;
        if (currentCardInstance != null && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            upgraded = GameSceneManager.instance.player.deck.UpgradeCard(currentCardInstance.runtimeID);
        }

        CardUpgradePanel upgradePanel = GetComponentInParent<CardUpgradePanel>();
        if (upgraded && upgradePanel != null)
        {
            upgradePanel.NotifyUpgradeCompleted();
        }

        UIPanelBase parentPanel = upgradePanel != null ? (UIPanelBase)upgradePanel : GetComponentInParent<UIPanelBase>();
        if (parentPanel != null)
        {
            parentPanel.Close();
        }
        else if (transform.parent != null)
        {
            Destroy(transform.parent.gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }
}
