using UnityEngine;
using UnityEngine.UI;

public class CardMasteryUpgradeDetailView : MonoBehaviour
{
    private Card selectedCardInstance;

    [SerializeField] private MasteryPointUI currentMasteryPointUI;

    public Button upgradeCardButton;

    void Start()
    {
        upgradeCardButton.onClick.AddListener(StartUpgradeCards);
        gameObject.SetActive(false);
    }

    //클릭한 카드 데이터를 확인하고 화면 상에 보여줌
    public void OnCardCheckUI(Card card)
    {
        if (currentMasteryPointUI == null || card == null || card.cardData == null)
        {
            Debug.Log("[CardMasteryUpgradeDetailView] OnCardCheckUI() : 카드가 없거나 카드의 데이터가 없습니다.");
            return;
        }

        selectedCardInstance = card;
        currentMasteryPointUI.UpdateMasteryPointUI(selectedCardInstance);

        gameObject.SetActive(true);
    }

    public void StartUpgradeCards()
    {
        if (selectedCardInstance != null && UIManager.instance != null && selectedCardInstance.CanUpgrade)
        {
            int stageSeed = RunManager.instance != null && RunManager.instance.currentExploreNode != null && RunManager.instance.currentExploreNode.encounterData != null
                ? RunManager.instance.currentExploreNode.encounterData.stageSeed
                : 0;
            CardMasteryUpgradePanel masteryPanel = UIManager.instance.OpenUI<CardMasteryUpgradePanel>(
                UIConstants.PANEL_MASTERY_UPGRADE,
                UILayerType.Popup,
                true);
            if (masteryPanel != null)
            {
                masteryPanel.CreateUpgradeChoices(selectedCardInstance, stageSeed);
            }
        }

        UIPanelBase parentPanel = GetComponentInParent<UIPanelBase>();
        if (parentPanel != null)
        {
            parentPanel.Close();
        }
        else if (transform.parent != null)
        {
            transform.parent.gameObject.SetActive(false);
        }
    }
}
