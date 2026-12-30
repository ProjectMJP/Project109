using GameItem.Types;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class MasteryChoiceItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    private Card selectedCard;
    private RolledUpgradeChoice selectedChoice;
    private System.Action<Card, RolledUpgradeChoice> _onUpgradeSelected;

    private Card _previewCard;
    private GameObject _previewCardUIObject;
    private CardUI _previewCardUI;
    private bool _previewCardFromPool;
    private GameObject _duplicateBadgeObject;

    [Header("Option Box")]
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private GameObject highlightImage;

    [Header("Card Preview")]
    [SerializeField] private RectTransform cardPreviewContainer;
    [SerializeField] private float cardPreviewScale = 1.28f;

    public Card PreviewCard => _previewCard;
    public CardUI PreviewCardUI => _previewCardUI;
    public RectTransform CardPreviewContainer => cardPreviewContainer;

    private void OnDestroy()
    {
        ClearPreview(allowPoolReturn: false);
    }

    public void SetUpgradeChoice(
        Card newCard,
        RolledUpgradeChoice choice,
        System.Action<Card, RolledUpgradeChoice> onUpgradeSelected = null)
    {
        ClearPreview();

        selectedCard = newCard;
        selectedChoice = choice;
        _onUpgradeSelected = onUpgradeSelected;

        CardUpgradeOptionData option = choice.option;
        string tierPrefix = option != null
            ? option.tier switch
            {
                CardUpgradeTier.Unique => option.IsCardSignature
                    ? $"<color=#FFD166>[{ItemRarityUtility.GetDisplayName(ItemRarity.Unique)}·고유] ★★</color> "
                    : $"<color=#FFD166>[{ItemRarityUtility.GetDisplayName(ItemRarity.Unique)}] ★★</color> ",
                CardUpgradeTier.Rare => $"<color=#72EFDD>[{ItemRarityUtility.GetDisplayName(ItemRarity.Rare)}] ★</color> ",
                _ => $"[{ItemRarityUtility.GetDisplayName(ItemRarity.Common)}] "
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

        if (option != null && option.duplicateCard)
        {
            string badge = LocalizationManager.GetOrDefault("upgrade.badge.duplicate", "×2");
            rawName = $"{rawName} <color=#FFD166>[{badge}]</color>";
        }

        string displayDesc = option != null
            ? CardUpgradePreviewFormatter.BuildPreviewDescription(option, newCard != null ? newCard.cardData : null, choice.rolledRatio)
            : choice.UpgradeId;

        if (nameText != null) nameText.SetText($"{tierPrefix}{rawName}");
        if (descriptionText != null) descriptionText.SetText(displayDesc);

        BindPreviewCard(newCard, choice);
    }

    private void BindPreviewCard(Card sourceCard, RolledUpgradeChoice choice)
    {
        if (sourceCard == null || cardPreviewContainer == null)
        {
            return;
        }

        _previewCard = sourceCard.CreateUpgradePreview(choice);
        if (_previewCard == null)
        {
            return;
        }

        if (ObjectPoolManager.instance == null)
        {
            if (Application.isPlaying)
            {
                Debug.LogError("[MasteryChoiceItem] ObjectPoolManager is not initialized. Preview CardUI cannot be spawned.");
            }
            DisposePreviewCardOnly();
            return;
        }

        GameObject cardObj = ObjectPoolManager.instance.GetCardUI(cardPreviewContainer);
        if (cardObj == null)
        {
            DisposePreviewCardOnly();
            return;
        }

        _previewCardUIObject = cardObj;
        _previewCardFromPool = true;
        _previewCardUI = cardObj.GetComponent<CardUI>();

        if (_previewCardUI != null)
        {
            _previewCardUI.UpdateCardInstance(_previewCard);
            _previewCardUI.enableZoom = false;
            _previewCardUI.usePlayGesture = false;
            _previewCardUI.bShowEffectAreaUI = false;
            _previewCardUI.bIsCardHighlight = false;
            _previewCardUI.OnCardClick.RemoveAllListeners();
            _previewCardUI.OffSelectHighlight();
            _previewCardUI.SetInteractable(false);

            RectTransform cardRect = _previewCardUI.CachedRectTransform;
            if (cardRect != null)
            {
                cardRect.anchorMin = new Vector2(0.5f, 0.5f);
                cardRect.anchorMax = new Vector2(0.5f, 0.5f);
                cardRect.pivot = new Vector2(0.5f, 0.5f);
                cardRect.anchoredPosition = Vector2.zero;
            }
        }

        float clampedScale = cardPreviewScale > 0.01f ? cardPreviewScale : 1f;
        cardObj.transform.localScale = Vector3.one * clampedScale;
        cardObj.transform.localRotation = Quaternion.identity;

        if (choice.option != null && choice.option.duplicateCard)
        {
            CreateDuplicateBadgeOverlay();
        }
    }

    private void CreateDuplicateBadgeOverlay()
    {
        if (cardPreviewContainer == null) return;

        GameObject badgeObj = new GameObject("DuplicateBadge", typeof(RectTransform), typeof(Image));
        badgeObj.transform.SetParent(cardPreviewContainer, worldPositionStays: false);

        RectTransform badgeRect = badgeObj.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(1f, 1f);
        badgeRect.anchorMax = new Vector2(1f, 1f);
        badgeRect.pivot = new Vector2(1f, 1f);
        badgeRect.anchoredPosition = new Vector2(-8f, -8f);
        badgeRect.sizeDelta = new Vector2(56f, 32f);

        Image badgeBg = badgeObj.GetComponent<Image>();
        badgeBg.color = new Color(0.85f, 0.58f, 0.12f, 0.95f);
        badgeBg.raycastTarget = false;

        GameObject textObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObj.transform.SetParent(badgeObj.transform, worldPositionStays: false);

        RectTransform textRect = textObj.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        TextMeshProUGUI badgeLabel = textObj.GetComponent<TextMeshProUGUI>();
        if (nameText != null && nameText.font != null)
        {
            badgeLabel.font = nameText.font;
        }
        else if (TMP_Settings.defaultFontAsset != null)
        {
            badgeLabel.font = TMP_Settings.defaultFontAsset;
        }
        badgeLabel.SetText(LocalizationManager.GetOrDefault("upgrade.badge.duplicate", "×2"));
        badgeLabel.fontSize = 20f;
        badgeLabel.fontStyle = FontStyles.Bold;
        badgeLabel.alignment = TextAlignmentOptions.Center;
        badgeLabel.color = new Color(0.10f, 0.08f, 0.04f, 1f);
        badgeLabel.raycastTarget = false;

        _duplicateBadgeObject = badgeObj;
    }

    /// <summary>
    /// 미리보기용 CardUI를 풀에 반환(또는 비활성화/파괴 폴백 정리)하고 임시 복제 Card의 Lua 리소스를 해제합니다.
    /// </summary>
    public void ClearPreview(bool allowPoolReturn = true)
    {
        CardUI cachedCardUI = _previewCardUI;
        if (_previewCardUI != null)
        {
            _previewCardUI.OnCardClick.RemoveAllListeners();
            _previewCardUI.OffSelectHighlight();
            _previewCardUI = null;
        }

        if (_previewCardUIObject != null)
        {
            GameObject toRelease = _previewCardUIObject;
            bool returnToPool = allowPoolReturn && _previewCardFromPool;
            _previewCardUIObject = null;
            _previewCardFromPool = false;

            if (returnToPool && ObjectPoolManager.HasInstance && gameObject.scene.isLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(toRelease);
            }
            else
            {
                if (cachedCardUI != null)
                {
                    cachedCardUI.ResetForPool();
                }

                if (Application.isPlaying)
                {
                    Destroy(toRelease);
                }
                else
                {
                    DestroyImmediate(toRelease);
                }
            }
        }

        DisposePreviewCardOnly();

        if (_duplicateBadgeObject != null)
        {
            GameObject toDestroyBadge = _duplicateBadgeObject;
            _duplicateBadgeObject = null;
            if (Application.isPlaying)
            {
                Destroy(toDestroyBadge);
            }
            else
            {
                DestroyImmediate(toDestroyBadge);
            }
        }
    }

    private void DisposePreviewCardOnly()
    {
        if (_previewCard != null)
        {
            Card toDispose = _previewCard;
            _previewCard = null;
            if (!toDispose.IsDisposed)
            {
                toDispose.Dispose();
            }
        }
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
        if (_previewCardUI != null) _previewCardUI.OnSelectHighlight();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (highlightImage != null) highlightImage.SetActive(false);
        if (_previewCardUI != null) _previewCardUI.OffSelectHighlight();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        ConfirmUpgradeChoice();
    }
}
