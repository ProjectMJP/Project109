using GameItem.Types;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class MasteryChoiceItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    private Card selectedCard;
    private string selectedUpgradeId;
    private System.Action<Card, string> _onUpgradeSelected;

    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private GameObject highlightImage;

    public void SetUpgradeChoice(Card newCard, CardUpgradeOptionData option, System.Action<Card, string> onUpgradeSelected = null)
    {
        selectedCard = newCard;
        selectedUpgradeId = option != null ? option.upgradeId : string.Empty;
        _onUpgradeSelected = onUpgradeSelected;

        string tierPrefix = option != null
            ? option.tier switch
            {
                CardUpgradeTier.Special => "<color=#FFD166>[특수] ★</color> ",
                CardUpgradeTier.Rare => "<color=#72EFDD>[희귀] ★</color> ",
                _ => "[일반] "
            }
            : string.Empty;

        string rawName = option != null && !string.IsNullOrEmpty(option.displayName)
            ? option.displayName
            : selectedUpgradeId;

        string displayDesc = option != null
            ? option.BuildPreviewDescription(newCard != null ? newCard.cardData : null)
            : selectedUpgradeId;

        if (nameText != null) nameText.SetText($"{tierPrefix}{rawName}");
        if (descriptionText != null) descriptionText.SetText(displayDesc);
    }

    public void ConfirmUpgradeChoice()
    {
        if (_onUpgradeSelected != null)
        {
            _onUpgradeSelected.Invoke(selectedCard, selectedUpgradeId);
        }
        else if (GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.deck != null)
        {
            GameSceneManager.instance.player.deck.UpgradeCard(selectedCard, selectedUpgradeId);
        }

        CardMasteryUpgradePanel parentPanel = GetComponentInParent<CardMasteryUpgradePanel>();
        if (parentPanel != null)
        {
            parentPanel.Close();
        }
        else
        {
            UIPanelBase genericPanel = GetComponentInParent<UIPanelBase>();
            if (genericPanel != null)
            {
                genericPanel.Close();
            }
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (highlightImage != null) highlightImage.SetActive(true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (highlightImage != null) highlightImage.SetActive(false);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        ConfirmUpgradeChoice();
    }
}
