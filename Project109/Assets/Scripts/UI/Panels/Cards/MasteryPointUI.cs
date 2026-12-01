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
        if (valueText != null) valueText.SetText($"0 / {cardData.MaxSupportedUpgradeLevel}");
        if (descriptionText != null) descriptionText.SetText(cardData.HasMasteryOptions ? "희귀 개조 슬롯 1회 적용 가능" : string.Empty);
        if (masteryPointBar != null) masteryPointBar.fillAmount = 0f;
    }

    public void UpdateMasteryPointUI(Card card)
    {
        if (card == null || card.cardData == null) return;

        int maxLevel = Mathf.Max(1, card.cardData.MaxSupportedUpgradeLevel);
        if (valueText != null)
        {
            string masteryStatus = card.HasAppliedMastery ? " (개조 완료)" : string.Empty;
            valueText.SetText($"+{card.upgradeLevel} / +{maxLevel}{masteryStatus}");
        }
        if (masteryPointBar != null)
        {
            masteryPointBar.fillAmount = Mathf.Clamp01((float)card.upgradeLevel / maxLevel);
        }
        if (descriptionText != null)
        {
            CardMasteryOptionData applied = card.AppliedMasteryOption;
            descriptionText.SetText(applied != null ? (applied.displayName ?? applied.masteryId) : "희귀 개조 슬롯 미장착");
        }
    }
}
