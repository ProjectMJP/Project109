using GameItem.Types;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class MasteryChoiceItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    private Card selectedCard;
    private RolledUpgradeChoice selectedChoice;
    private System.Action<Card, RolledUpgradeChoice> _onUpgradeSelected;

    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private GameObject highlightImage;

    public void SetUpgradeChoice(
        Card newCard,
        RolledUpgradeChoice choice,
        System.Action<Card, RolledUpgradeChoice> onUpgradeSelected = null)
    {
        selectedCard = newCard;
        selectedChoice = choice;
        _onUpgradeSelected = onUpgradeSelected;

        CardUpgradeOptionData option = choice.option;
        string tierPrefix = option != null
            ? option.tier switch
            {
                CardUpgradeTier.Unique => option.IsCardSignature
                    ? "<color=#FFD166>[유니크·고유] ★★</color> "
                    : "<color=#FFD166>[유니크] ★★</color> ",
                CardUpgradeTier.Rare => "<color=#72EFDD>[희귀] ★</color> ",
                _ => "[일반] "
            }
            : string.Empty;

        string rawName = option != null && !string.IsNullOrEmpty(option.displayName)
            ? option.displayName
            : choice.UpgradeId;

        if (option != null && option.UsesAnyDynamicPercent)
        {
            int pctDisplay = Mathf.RoundToInt(option.ResolveEffectiveRatio(choice.rolledRatio) * 100f);
            string sign = option.UsesDynamicCostDiscount ? "-" : "+";
            rawName = $"{rawName} ({sign}{pctDisplay}%)";
        }

        string displayDesc = option != null
            ? option.BuildPreviewDescription(newCard != null ? newCard.cardData : null, choice.rolledRatio)
            : choice.UpgradeId;

        if (nameText != null) nameText.SetText($"{tierPrefix}{rawName}");
        if (descriptionText != null) descriptionText.SetText(displayDesc);
    }

    public void ConfirmUpgradeChoice()
    {
        if (_onUpgradeSelected != null)
        {
            _onUpgradeSelected.Invoke(selectedCard, selectedChoice);
        }
        else if (GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.deck != null)
        {
            GameSceneManager.instance.player.deck.UpgradeCard(selectedCard, selectedChoice.UpgradeId, appliedRatio: selectedChoice.rolledRatio);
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
