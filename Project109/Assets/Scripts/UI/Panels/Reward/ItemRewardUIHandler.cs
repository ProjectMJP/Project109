using GameItem.Types;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ItemRewardUIHandler : MonoBehaviour,
    IPointerClickHandler,
    IPointerEnterHandler,
    IPointerExitHandler,
    IPointerDownHandler,
    IPointerUpHandler
{
    private PendingRewardEntry _boundEntry;
    private RewardListUIHandler _ownerPanel;
    private RelicData _resolvedRelicData;
    private CardData _resolvedSpecificCard;
    private RewardType _rewardType;
    private int _rewardValue;
    private bool _isInteractable = true;
    private bool _isHovered;
    private bool _isPressed;
    private bool _isShowingTooltip;
    private bool _isChoiceIndicator;
    private Color _normalIndicatorColor = UIStyleTokens.TextSecondary;
    private Color _hoverIndicatorColor = UIStyleTokens.AccentGold;

    private MotionHandle _bgColorHandle;
    private MotionHandle _indicatorColorHandle;

    [Header("Core UI References")]
    [SerializeField] private Image itemTexture;
    [SerializeField] private TextMeshProUGUI itemText;
    [SerializeField] private TextMeshProUGUI subtitleText;
    [SerializeField] private TextMeshProUGUI indicatorText;

    [Header("Style References")]
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Outline borderOutline;
    [SerializeField] private UIStyledPanelSurface iconFrameSurface;
    [SerializeField] private CanvasGroup slotCanvasGroup;

    [Header("ItemTextures")]
    [SerializeField] private Sprite goldTexture;
    [SerializeField] private Sprite memorySharpTexture;
    [SerializeField] private Sprite cardChoiceTexture;
    [SerializeField] private Sprite relicFallbackTexture;

    public PendingRewardEntry BoundEntry => _boundEntry;
    public bool IsInteractable => _isInteractable;
    public bool IsShowingTooltip => _isShowingTooltip;

    private void Awake()
    {
        ResolveStyleReferences();
        ApplyVisualStateImmediate();
    }

    private void OnEnable()
    {
        _isHovered = false;
        _isPressed = false;
        ApplyVisualStateImmediate();
    }

    private void OnDisable()
    {
        CancelAllMotions();
        HideOwnedTooltip();
        _isHovered = false;
        _isPressed = false;
        ApplyVisualStateImmediate();
    }

    private void OnDestroy()
    {
        CancelAllMotions();
    }

    /// <summary>
    /// 이 보상 슬롯이 직접 표시해 소유 중인 툴팁이 있을 때만 닫습니다.
    /// </summary>
    public void HideOwnedTooltip()
    {
        if (!_isShowingTooltip) return;

        _isShowingTooltip = false;
        if (TooltipManager.HasInstance && TooltipManager.Instance.gameObject.activeSelf)
        {
            TooltipManager.Instance.HideTooltip();
        }
    }

    public void SetInteractable(bool interactable)
    {
        ResolveStyleReferences();
        bool wasDisabled = !_isInteractable;
        _isInteractable = interactable;
        if (!interactable)
        {
            _isHovered = false;
            _isPressed = false;
            HideOwnedTooltip();
        }
        else if (wasDisabled && slotCanvasGroup != null)
        {
            slotCanvasGroup.alpha = 1f;
        }
        ApplyVisualStateImmediate();
    }

    public void BindPendingEntry(PendingRewardEntry entry, RewardListUIHandler ownerPanel)
    {
        ResolveStyleReferences();
        HideOwnedTooltip();
        _boundEntry = entry;
        _ownerPanel = ownerPanel;
        _resolvedRelicData = null;
        _resolvedSpecificCard = null;
        _isInteractable = true;
        _isHovered = false;
        _isPressed = false;

        if (entry == null)
        {
            ApplyVisualStateImmediate();
            return;
        }

        _rewardType = entry.rewardType == RewardType.Card ? RewardType.CardChoice : entry.rewardType;
        _rewardValue = entry.amount;

        Sprite resolvedSprite = null;
        string title = string.Empty;
        string subtitle = string.Empty;
        bool useGoldIconBorder = false;
        bool isChoice = false;

        switch (_rewardType)
        {
            case RewardType.Gold:
                resolvedSprite = goldTexture;
                title = $"{entry.amount} 골드";
                subtitle = "즉시 획득";
                useGoldIconBorder = true;
                isChoice = false;
                break;

            case RewardType.MemorySharp:
                resolvedSprite = memorySharpTexture;
                title = $"기억의 파편 x{entry.amount}";
                subtitle = "즉시 획득 · 영구 재화";
                useGoldIconBorder = false;
                isChoice = false;
                break;

            case RewardType.CardChoice:
                resolvedSprite = cardChoiceTexture;
                int cardCount = entry.amount > 0 ? entry.amount : 4;
                title = "새로운 기억 보상";
                subtitle = $"{cardCount}장 중 1장 선택";
                useGoldIconBorder = false;
                isChoice = true;
                break;

            case RewardType.SpecificCard:
                resolvedSprite = cardChoiceTexture;
                if (GameItemRewardManager.instance != null)
                {
                    _resolvedSpecificCard = GameItemRewardManager.instance.GetCardDataByName(entry.referenceID);
                }
                title = _resolvedSpecificCard != null ? _resolvedSpecificCard.LocalizedName : "새로운 기억 보상";
                subtitle = "카드 1장 확인";
                useGoldIconBorder = false;
                isChoice = true;
                break;

            case RewardType.Relic:
            case RewardType.SpecificRelic:
                if (GameItemRewardManager.instance != null)
                {
                    _resolvedRelicData = GameItemRewardManager.instance.ResolveOrRollRelicForEntry(entry);
                }
                resolvedSprite = _resolvedRelicData != null && _resolvedRelicData.iconSprite != null
                    ? _resolvedRelicData.iconSprite
                    : relicFallbackTexture;
                title = _resolvedRelicData != null ? _resolvedRelicData.LocalizedName : "유물 보상";
                subtitle = "유물 · 즉시 획득";
                useGoldIconBorder = true;
                isChoice = false;
                break;

            case RewardType.RelicChoice:
                resolvedSprite = relicFallbackTexture;
                int relicCount = entry.amount > 0 ? entry.amount : 3;
                title = "보스 유물 보상";
                subtitle = $"{relicCount}개 중 1개 선택";
                useGoldIconBorder = true;
                isChoice = true;
                break;
        }

        if (itemTexture != null)
        {
            if (resolvedSprite != null)
            {
                itemTexture.sprite = resolvedSprite;
                itemTexture.color = Color.white;
                itemTexture.gameObject.SetActive(true);
            }
            else
            {
                itemTexture.gameObject.SetActive(false);
            }
        }

        if (itemText != null)
        {
            itemText.text = title;
        }

        if (subtitleText != null)
        {
            subtitleText.text = subtitle;
            subtitleText.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
        }

        if (iconFrameSurface != null)
        {
            iconFrameSurface.Configure(UISurfaceRole.Panel, enableBorder: true, accentBorder: useGoldIconBorder, thickness: UIStyleTokens.BorderThin);
        }

        _isChoiceIndicator = isChoice;
        if (indicatorText != null)
        {
            if (isChoice)
            {
                indicatorText.text = ">";
                indicatorText.fontSize = UIStyleTokens.HeaderFontSize;
                indicatorText.fontStyle = FontStyles.Normal;
                _normalIndicatorColor = UIStyleTokens.TextSecondary;
                _hoverIndicatorColor = UIStyleTokens.AccentGold;
            }
            else
            {
                indicatorText.text = "획득";
                indicatorText.fontSize = UIStyleTokens.CaptionFontSize;
                indicatorText.fontStyle = FontStyles.Bold;
                _normalIndicatorColor = UIStyleTokens.StatePositive;
                _hoverIndicatorColor = UIStyleTokens.StatePositive;
            }
        }

        ApplyVisualStateImmediate();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!_isInteractable || _boundEntry == null)
        {
            return;
        }

        HideOwnedTooltip();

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
        if (_isInteractable)
        {
            _isHovered = true;
            AnimateVisualState();
        }

        if (TooltipManager.Instance == null || _boundEntry == null)
        {
            return;
        }

        RectTransform targetRect = transform as RectTransform;
        if ((_rewardType == RewardType.Relic || _rewardType == RewardType.SpecificRelic) && _resolvedRelicData != null)
        {
            TooltipManager.Instance.ShowTooltip(_resolvedRelicData.LocalizedName, _resolvedRelicData.LocalizedDescription, targetRect);
            _isShowingTooltip = true;
        }
        else if (_rewardType == RewardType.CardChoice)
        {
            int count = _boundEntry.amount > 0 ? _boundEntry.amount : 4;
            TooltipManager.Instance.ShowTooltip("카드 보상", $"제시된 {count}장의 카드 중 1장을 선택해 덱에 추가합니다.", targetRect);
            _isShowingTooltip = true;
        }
        else if (_rewardType == RewardType.RelicChoice)
        {
            int count = _boundEntry.amount > 0 ? _boundEntry.amount : 3;
            TooltipManager.Instance.ShowTooltip("보스 유물 보상", $"제시된 {count}개의 유물 중 1개를 선택해 획득합니다.", targetRect);
            _isShowingTooltip = true;
        }
        else if (_rewardType == RewardType.Gold)
        {
            TooltipManager.Instance.ShowTooltip("골드", $"{_rewardValue} 골드를 획득합니다.", targetRect);
            _isShowingTooltip = true;
        }
        else if (_rewardType == RewardType.MemorySharp)
        {
            TooltipManager.Instance.ShowTooltip("기억의 파편", $"기억의 파편 {_rewardValue}개를 획득합니다.", targetRect);
            _isShowingTooltip = true;
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;
        _isPressed = false;
        AnimateVisualState();

        HideOwnedTooltip();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!_isInteractable)
        {
            return;
        }

        if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
        {
            return;
        }

        _isPressed = true;
        AnimateVisualState();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        _isPressed = false;
        AnimateVisualState();
    }

    private void ResolveStyleReferences()
    {
        if (backgroundImage == null)
        {
            backgroundImage = GetComponent<Image>();
        }

        if (borderOutline == null)
        {
            borderOutline = GetComponent<Outline>();
        }

        if (slotCanvasGroup == null)
        {
            slotCanvasGroup = GetComponent<CanvasGroup>();
        }
    }

    private void ApplyVisualStateImmediate()
    {
        CancelAllMotions();

        if (!_isInteractable)
        {
            if (backgroundImage != null) backgroundImage.color = UIStyleTokens.StateDisabled;
            if (borderOutline != null) borderOutline.effectColor = UIStyleTokens.StateDisabled;
            if (indicatorText != null) indicatorText.color = UIStyleTokens.StateDisabled;
            if (slotCanvasGroup != null)
            {
                slotCanvasGroup.interactable = false;
                slotCanvasGroup.alpha = UIStyleTokens.DisabledAlpha;
            }
            return;
        }

        Color targetBg = _isPressed
            ? UIStyleTokens.SurfacePressed
            : (_isHovered ? UIStyleTokens.SurfaceHover : UIStyleTokens.SurfaceElevated);
        Color targetBorder = _isHovered || _isPressed ? UIStyleTokens.AccentGold : UIStyleTokens.Border;
        Color targetIndicator = _isHovered && _isChoiceIndicator ? _hoverIndicatorColor : _normalIndicatorColor;

        if (backgroundImage != null) backgroundImage.color = targetBg;
        if (borderOutline != null) borderOutline.effectColor = targetBorder;
        if (indicatorText != null) indicatorText.color = targetIndicator;
        if (slotCanvasGroup != null)
        {
            slotCanvasGroup.interactable = true;
        }
    }

    private void AnimateVisualState()
    {
        if (!Application.isPlaying || !_isInteractable)
        {
            ApplyVisualStateImmediate();
            return;
        }

        Color targetBg = _isPressed
            ? UIStyleTokens.SurfacePressed
            : (_isHovered ? UIStyleTokens.SurfaceHover : UIStyleTokens.SurfaceElevated);
        Color targetBorder = _isHovered || _isPressed ? UIStyleTokens.AccentGold : UIStyleTokens.Border;
        Color targetIndicator = _isHovered && _isChoiceIndicator ? _hoverIndicatorColor : _normalIndicatorColor;

        if (backgroundImage != null)
        {
            UIMotionUtility.PlayGraphicColor(backgroundImage, targetBg, ref _bgColorHandle, UIStyleTokens.MotionButtonHoverDuration);
        }

        if (borderOutline != null)
        {
            borderOutline.effectColor = targetBorder;
        }

        if (indicatorText != null)
        {
            UIMotionUtility.PlayGraphicColor(indicatorText, targetIndicator, ref _indicatorColorHandle, UIStyleTokens.MotionButtonHoverDuration);
        }
    }

    private void CancelAllMotions()
    {
        UIMotionUtility.CancelIfActive(ref _bgColorHandle);
        UIMotionUtility.CancelIfActive(ref _indicatorColorHandle);
    }
}
