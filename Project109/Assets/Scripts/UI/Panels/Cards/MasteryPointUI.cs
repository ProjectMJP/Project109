using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MasteryPointUI : MonoBehaviour
{
    [SerializeField] private Image masteryPointBar;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI valueText;
    [SerializeField] private TextMeshProUGUI descriptionText;

    public void SetMasteryDescription(CardData cardData)
    {
        if (cardData == null) return;
        if (valueText != null) valueText.SetText(cardData.CanEverBeUpgraded ? "0 / 1" : "-");
        if (descriptionText != null) descriptionText.SetText(cardData.CanEverBeUpgraded ? "1회 분기 강화 가능" : "강화 불가");
        if (masteryPointBar != null) masteryPointBar.fillAmount = 0f;
    }

    public void UpdateMasteryPointUI(Card card)
    {
        if (card == null || card.cardData == null) return;

        if (valueText != null)
        {
            valueText.SetText(card.IsUpgraded ? "강화 완료 (1 / 1)" : "미강화 (0 / 1)");
        }
        if (masteryPointBar != null)
        {
            masteryPointBar.fillAmount = card.IsUpgraded ? 1f : 0f;
        }
        if (descriptionText != null)
        {
            CardUpgradeOptionData applied = card.AppliedUpgradeOption;
            descriptionText.SetText(applied != null ? (applied.displayName ?? applied.upgradeId) : "1회 분기 강화 가능");
        }
    }
}
