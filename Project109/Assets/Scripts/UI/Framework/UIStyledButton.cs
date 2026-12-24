using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 다크 슬레이트 &amp; 골드 공통 버튼 스타일과 0.08s LitMotion 호버/프레스 피드백,
/// 잠김/비활성(알파 40%) 표현을 제공하는 재사용 가능 UI 버튼 베이스 컴포넌트입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public class UIStyledButton : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler,
    IPointerDownHandler,
    IPointerUpHandler,
    ISelectHandler,
    IDeselectHandler
{
    [Header("Button Style")]
    [SerializeField] private UIButtonStyleVariant variant = UIButtonStyleVariant.Secondary;
    [SerializeField] private Button targetButton;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Outline borderOutline;
    [SerializeField] private Image borderImage;
    [SerializeField] private TMP_Text labelText;
    [SerializeField] private UITypographyRole labelTypography = UITypographyRole.Body;
    [SerializeField] private bool enableScaleFeedback = true;
    [SerializeField] private bool applyOnAwake = true;

    private MotionHandle _scaleHandle;
    private MotionHandle _bgColorHandle;
    private MotionHandle _borderColorHandle;

    private Color _normalBg;
    private Color _hoverBg;
    private Color _pressedBg;
    private Color _normalBorder;
    private Color _hoverBorder;
    private Color _normalLabel;

    private bool _isHovered;
    private bool _isSelected;
    private bool _isPressed;
    private bool _hasAppliedStyle;
    private Vector3 _baseScale = Vector3.one;

    public UIButtonStyleVariant Variant => variant;

    private void Awake()
    {
        _baseScale = transform.localScale;
        if (applyOnAwake)
        {
            ApplyStyle();
        }
    }

    private void OnEnable()
    {
        _isHovered = false;
        _isSelected = false;
        _isPressed = false;
        ApplyVisualStateImmediate();
    }

    private void OnDisable()
    {
        CancelAllMotions();
        _isHovered = false;
        _isSelected = false;
        _isPressed = false;
        if (_hasAppliedStyle)
        {
            ApplyVisualStateImmediate();
        }
        else
        {
            transform.localScale = _baseScale;
        }
    }

    private void OnDestroy()
    {
        CancelAllMotions();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (applyOnAwake)
        {
            ApplyStyle();
        }
    }
#endif

    /// <summary>
    /// 버튼 스타일 변형(Variant)을 변경하고 즉시 스타일을 반영합니다.
    /// </summary>
    public void SetVariant(UIButtonStyleVariant newVariant)
    {
        variant = newVariant;
        ApplyStyle();
    }

    /// <summary>
    /// 버튼 상호작용 가능 여부와 비활성 시각 상태(회색 + 알파 40%)를 함께 동기화합니다.
    /// </summary>
    public void SetInteractableState(bool interactable)
    {
        ResolveReferences();

        if (targetButton != null)
        {
            targetButton.interactable = interactable;
        }

        if (!interactable)
        {
            _isHovered = false;
            _isSelected = false;
            _isPressed = false;
        }

        ApplyVisualStateImmediate();
    }

    /// <summary>
    /// 현재 variant에 맞춰 ColorBlock, 배경색, 테두리색, 라벨 타이포그래피를 적용합니다.
    /// </summary>
    public void ApplyStyle()
    {
        ResolveReferences();

        UIStyleTokens.GetButtonColors(
            variant,
            out _normalBg,
            out _hoverBg,
            out _pressedBg,
            out _normalBorder,
            out _hoverBorder,
            out _normalLabel);

        if (targetButton != null)
        {
            // UIStyledButton이 LitMotion으로 backgroundImage.color를 직접 제어하므로
            // ColorTint의 이중 색상 곱셈(Graphic.color * ColorBlock)을 방지하기 위해 Transition.None을 사용합니다.
            targetButton.transition = Selectable.Transition.None;
            targetButton.colors = UIStyleTokens.CreateButtonColorBlock(variant);
        }

        if (borderOutline != null)
        {
            borderOutline.effectDistance = new Vector2(UIStyleTokens.BorderThin, -UIStyleTokens.BorderThin);
        }

        if (labelText != null)
        {
            UIStyleTokens.ApplyTypography(labelText, labelTypography);
        }

        _hasAppliedStyle = true;
        ApplyVisualStateImmediate();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!IsInteractable())
        {
            return;
        }

        _isHovered = true;
        AnimateToCurrentState();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;
        _isPressed = false;
        AnimateToCurrentState();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!IsInteractable())
        {
            return;
        }

        if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
        {
            return;
        }

        _isPressed = true;
        AnimateToCurrentState();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        _isPressed = false;
        AnimateToCurrentState();
    }

    public void OnSelect(BaseEventData eventData)
    {
        if (!IsInteractable())
        {
            return;
        }

        _isSelected = true;
        AnimateToCurrentState();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        _isSelected = false;
        _isPressed = false;
        AnimateToCurrentState();
    }

    private void ResolveReferences()
    {
        if (targetButton == null)
        {
            targetButton = GetComponent<Button>();
        }

        if (backgroundImage == null)
        {
            backgroundImage = GetComponent<Image>();
        }

        if (borderOutline == null)
        {
            borderOutline = GetComponent<Outline>();
        }

        if (labelText == null)
        {
            labelText = GetComponentInChildren<TMP_Text>(true);
        }
    }

    private bool IsInteractable()
    {
        ResolveReferences();
        return targetButton == null || targetButton.interactable;
    }

    private void ApplyVisualStateImmediate()
    {
        ResolveReferences();
        CancelAllMotions();

        bool interactable = IsInteractable();
        Color targetBg = interactable ? _normalBg : UIStyleTokens.StateDisabled;
        Color targetBorder = interactable ? _normalBorder : UIStyleTokens.StateDisabled;
        Color targetLabel = interactable ? _normalLabel : UIStyleTokens.StateDisabled;

        if (backgroundImage != null)
        {
            backgroundImage.color = targetBg;
        }

        if (borderOutline != null)
        {
            borderOutline.effectColor = targetBorder;
        }

        if (borderImage != null)
        {
            borderImage.color = targetBorder;
        }

        if (labelText != null)
        {
            labelText.color = targetLabel;
        }

        transform.localScale = _baseScale;
    }

    private void AnimateToCurrentState()
    {
        if (!Application.isPlaying)
        {
            ApplyVisualStateImmediate();
            return;
        }

        if (!IsInteractable())
        {
            ApplyVisualStateImmediate();
            return;
        }

        bool isHighlighted = _isHovered || _isSelected;
        Color targetBg = _isPressed ? _pressedBg : (isHighlighted ? _hoverBg : _normalBg);
        Color targetBorder = isHighlighted || _isPressed ? _hoverBorder : _normalBorder;

        if (backgroundImage != null)
        {
            UIMotionUtility.PlayGraphicColor(backgroundImage, targetBg, ref _bgColorHandle);
        }

        if (borderImage != null)
        {
            UIMotionUtility.PlayGraphicColor(borderImage, targetBorder, ref _borderColorHandle);
        }

        if (borderOutline != null)
        {
            borderOutline.effectColor = targetBorder;
        }

        if (labelText != null)
        {
            labelText.color = isHighlighted && variant == UIButtonStyleVariant.Ghost
                ? UIStyleTokens.TextPrimary
                : _normalLabel;
        }

        if (enableScaleFeedback)
        {
            float scaleMultiplier = _isPressed
                ? UIStyleTokens.MotionButtonPressedScale
                : (isHighlighted ? UIStyleTokens.MotionButtonHoverScale : 1f);

            UIMotionUtility.PlayScale(transform, _baseScale * scaleMultiplier, ref _scaleHandle);
        }
    }

    private void CancelAllMotions()
    {
        UIMotionUtility.CancelIfActive(ref _scaleHandle);
        UIMotionUtility.CancelIfActive(ref _bgColorHandle);
        UIMotionUtility.CancelIfActive(ref _borderColorHandle);
    }
}
