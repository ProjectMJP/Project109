using LitMotion;
using LitMotion.Extensions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 대화 UI의 좌/우 화자 초상화 슬롯(2슬롯 주고받기)의 포커싱, 명도 감쇠(50%),
/// 3인 이상 대화 시 우측 슬롯 교체(페이드+슬라이드) 연출을 담당하는 뷰 컴포넌트입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class DialoguePortraitSlotUI : MonoBehaviour
{
    public const float ActiveBrightness = 1.0f;
    public const float InactiveBrightness = 0.50f;
    public const float ActiveScale = 1.04f;
    public const float InactiveScale = 0.96f;
    public const float SwapSlideOffsetX = UIStyleTokens.SpaceMD; // 24px (8px x 3)

    [Header("Portrait Slot References")]
    [SerializeField] private CanvasGroup slotCanvasGroup;
    [SerializeField] private RectTransform visualRoot;
    [SerializeField] private Image frameBackground;
    [SerializeField] private Outline frameOutline;
    [SerializeField] private Image portraitImage;
    [SerializeField] private bool isRightSlot;

    private MotionHandle _alphaHandle;
    private MotionHandle _scaleHandle;
    private MotionHandle _colorHandle;
    private MotionHandle _slideHandle;

    private Color _basePortraitTint = Color.white;
    private Vector2 _baseVisualPosition;
    private bool _basePositionCaptured;

    public string CurrentSpeakerKey { get; private set; } = string.Empty;
    public bool IsShown { get; private set; }
    public bool IsFocused { get; private set; }
    public bool IsRightSlot => isRightSlot;
    public Image PortraitImage => portraitImage;
    public CanvasGroup SlotCanvasGroup => slotCanvasGroup;

    private void Awake()
    {
        EnsureBasePositionCaptured();
    }

    private void OnDisable()
    {
        CancelAllMotions();
    }

    private void OnDestroy()
    {
        CancelAllMotions();
    }

    /// <summary>
    /// 초상화 슬롯을 즉시 숨기고 화자 상태를 초기화합니다.
    /// </summary>
    public void HideImmediate()
    {
        CancelAllMotions();
        EnsureBasePositionCaptured();

        CurrentSpeakerKey = string.Empty;
        IsShown = false;
        IsFocused = false;
        _basePortraitTint = Color.white;

        if (slotCanvasGroup != null)
        {
            slotCanvasGroup.alpha = 0f;
        }

        if (visualRoot != null)
        {
            visualRoot.localScale = Vector3.one * InactiveScale;
            visualRoot.anchoredPosition = _baseVisualPosition;
        }

        gameObject.SetActive(false);
    }

    /// <summary>
    /// 지정 화자의 초상화를 표시하고 활성/비활성 포커싱 및 교체 연출을 수행합니다.
    /// </summary>
    public void ShowSpeaker(
        string speakerKey,
        Sprite sprite,
        Color portraitBaseTint,
        Color accentBorderColor,
        bool isFocused,
        bool animateSwap = true)
    {
        EnsureBasePositionCaptured();

        string normalizedKey = speakerKey ?? string.Empty;
        bool isSpeakerChanged = IsShown && !string.Equals(CurrentSpeakerKey, normalizedKey, System.StringComparison.Ordinal);
        bool isFirstAppearance = !IsShown;

        CurrentSpeakerKey = normalizedKey;
        IsShown = true;
        IsFocused = isFocused;
        _basePortraitTint = portraitBaseTint;

        gameObject.SetActive(true);

        if (portraitImage != null)
        {
            portraitImage.sprite = sprite;
            portraitImage.enabled = sprite != null;
            portraitImage.preserveAspect = true;
        }

        Color targetPortraitColor = ResolvePortraitColor(portraitBaseTint, isFocused);
        Vector3 targetScale = Vector3.one * (isFocused ? ActiveScale : InactiveScale);
        ApplyBorderVisual(isFocused, accentBorderColor);

        if (!Application.isPlaying)
        {
            ApplyImmediateVisuals(targetPortraitColor, targetScale, 1f);
            return;
        }

        CancelAllMotions();

        if ((isSpeakerChanged || isFirstAppearance) && animateSwap)
        {
            PlaySwapEnterMotion(targetPortraitColor, targetScale);
        }
        else
        {
            PlayFocusTransitionMotion(targetPortraitColor, targetScale);
        }
    }

    /// <summary>
    /// 현재 표시 중인 화자의 포커싱(발화자 100% / 청자 50%) 상태만 전환합니다.
    /// </summary>
    public void SetFocused(bool isFocused, Color accentBorderColor)
    {
        if (!IsShown)
        {
            return;
        }

        IsFocused = isFocused;
        Color targetPortraitColor = ResolvePortraitColor(_basePortraitTint, isFocused);
        Vector3 targetScale = Vector3.one * (isFocused ? ActiveScale : InactiveScale);
        ApplyBorderVisual(isFocused, accentBorderColor);

        if (!Application.isPlaying)
        {
            ApplyImmediateVisuals(targetPortraitColor, targetScale, 1f);
            return;
        }

        CancelAllMotions();
        PlayFocusTransitionMotion(targetPortraitColor, targetScale);
    }

    private void PlaySwapEnterMotion(Color targetPortraitColor, Vector3 targetScale)
    {
        float duration = UIStyleTokens.MotionPanelDuration;

        if (portraitImage != null)
        {
            portraitImage.color = targetPortraitColor;
        }

        if (slotCanvasGroup != null)
        {
            slotCanvasGroup.alpha = 0f;
            _alphaHandle = LMotion.Create(0f, 1f, duration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAlpha(slotCanvasGroup);
        }

        if (visualRoot != null)
        {
            float offsetSign = isRightSlot ? 1f : -1f;
            Vector2 startPos = new Vector2(_baseVisualPosition.x + SwapSlideOffsetX * offsetSign, _baseVisualPosition.y);
            visualRoot.anchoredPosition = startPos;
            _slideHandle = LMotion.Create(startPos, _baseVisualPosition, duration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAnchoredPosition(visualRoot);

            Vector3 startScale = Vector3.one * InactiveScale;
            visualRoot.localScale = startScale;
            _scaleHandle = LMotion.Create(startScale, targetScale, duration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToLocalScale(visualRoot);
        }
    }

    private void PlayFocusTransitionMotion(Color targetPortraitColor, Vector3 targetScale)
    {
        float duration = UIStyleTokens.MotionPanelDuration;

        if (slotCanvasGroup != null)
        {
            _alphaHandle = LMotion.Create(slotCanvasGroup.alpha, 1f, duration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAlpha(slotCanvasGroup);
        }

        if (portraitImage != null)
        {
            UIMotionUtility.PlayGraphicColor(portraitImage, targetPortraitColor, ref _colorHandle, duration, UIStyleTokens.MotionPanelOpenEase);
        }

        if (visualRoot != null)
        {
            visualRoot.anchoredPosition = _baseVisualPosition;
            UIMotionUtility.PlayScale(visualRoot, targetScale, ref _scaleHandle, duration, UIStyleTokens.MotionPanelOpenEase);
        }
    }

    private void ApplyImmediateVisuals(Color targetPortraitColor, Vector3 targetScale, float alpha)
    {
        if (slotCanvasGroup != null)
        {
            slotCanvasGroup.alpha = alpha;
        }

        if (portraitImage != null)
        {
            portraitImage.color = targetPortraitColor;
        }

        if (visualRoot != null)
        {
            visualRoot.anchoredPosition = _baseVisualPosition;
            visualRoot.localScale = targetScale;
        }
    }

    private void ApplyBorderVisual(bool isFocused, Color accentBorderColor)
    {
        if (frameBackground != null)
        {
            Color bg = UIStyleTokens.SurfaceElevated;
            frameBackground.color = isFocused
                ? bg
                : new Color(bg.r * InactiveBrightness, bg.g * InactiveBrightness, bg.b * InactiveBrightness, bg.a);
        }

        if (frameOutline != null)
        {
            frameOutline.effectColor = isFocused ? accentBorderColor : UIStyleTokens.Border;
            float thickness = isFocused ? UIStyleTokens.BorderThick : UIStyleTokens.BorderThin;
            frameOutline.effectDistance = new Vector2(thickness, -thickness);
        }
    }

    private static Color ResolvePortraitColor(Color baseTint, bool isFocused)
    {
        float brightness = isFocused ? ActiveBrightness : InactiveBrightness;
        return new Color(
            baseTint.r * brightness,
            baseTint.g * brightness,
            baseTint.b * brightness,
            baseTint.a);
    }

    private void EnsureBasePositionCaptured()
    {
        if (_basePositionCaptured || visualRoot == null)
        {
            return;
        }

        _baseVisualPosition = visualRoot.anchoredPosition;
        _basePositionCaptured = true;
    }

    private void CancelAllMotions()
    {
        UIMotionUtility.CancelIfActive(ref _alphaHandle);
        UIMotionUtility.CancelIfActive(ref _scaleHandle);
        UIMotionUtility.CancelIfActive(ref _colorHandle);
        UIMotionUtility.CancelIfActive(ref _slideHandle);
    }
}
