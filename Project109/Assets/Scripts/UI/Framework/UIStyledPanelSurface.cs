using LitMotion;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 다크 슬레이트 &amp; 골드 공통 스타일을 패널 배경, 카드, 1~2px 구분선, 좌측 강조 바에 일관 적용하는
/// 재사용 가능 표면 스타일 컴포넌트입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class UIStyledPanelSurface : MonoBehaviour
{
    [Header("Surface Style")]
    [SerializeField] private UISurfaceRole surfaceRole = UISurfaceRole.Panel;
    [SerializeField] private Image targetImage;
    [SerializeField] private Outline borderOutline;
    [SerializeField] private Image borderImage;
    [SerializeField] private bool useBorder = true;
    [SerializeField] private bool useAccentBorder = false;
    [SerializeField, Range(UIStyleTokens.BorderThin, UIStyleTokens.BorderThick)]
    private float borderThickness = UIStyleTokens.BorderThin;
    [SerializeField] private bool applyOnAwake = true;

    [Header("Optional Panel Motion Targets")]
    [SerializeField] private CanvasGroup motionCanvasGroup;
    [SerializeField] private RectTransform motionRectTransform;

    private MotionHandle _fadeHandle;
    private MotionHandle _scaleHandle;

    public UISurfaceRole SurfaceRole => surfaceRole;

    private void Awake()
    {
        if (applyOnAwake)
        {
            ApplyStyle();
        }
    }

    private void OnDisable()
    {
        CancelMotion();
    }

    private void OnDestroy()
    {
        CancelMotion();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        borderThickness = Mathf.Clamp(borderThickness, UIStyleTokens.BorderThin, UIStyleTokens.BorderThick);
        if (applyOnAwake)
        {
            ApplyStyle();
        }
    }
#endif

    /// <summary>
    /// 표면 역할(Role)과 테두리 옵션을 런타임에서 변경하고 즉시 스타일을 반영합니다.
    /// </summary>
    public void Configure(UISurfaceRole role, bool enableBorder = true, bool accentBorder = false, float thickness = UIStyleTokens.BorderThin)
    {
        surfaceRole = role;
        useBorder = enableBorder;
        useAccentBorder = accentBorder;
        borderThickness = Mathf.Clamp(thickness, UIStyleTokens.BorderThin, UIStyleTokens.BorderThick);
        ApplyStyle();
    }

    /// <summary>
    /// 현재 설정된 UISurfaceRole에 맞춰 배경색과 1~2px 테두리 색상을 적용합니다.
    /// </summary>
    public void ApplyStyle()
    {
        if (targetImage == null)
        {
            targetImage = GetComponent<Image>();
        }

        if (targetImage != null)
        {
            targetImage.color = UIStyleTokens.GetSurfaceColor(surfaceRole);
        }

        bool shouldShowBorder = useBorder && (surfaceRole == UISurfaceRole.Panel || surfaceRole == UISurfaceRole.ElevatedCard);
        Color resolvedBorderColor = useAccentBorder ? UIStyleTokens.AccentGold : UIStyleTokens.Border;
        float clampedThickness = Mathf.Clamp(borderThickness, UIStyleTokens.BorderThin, UIStyleTokens.BorderThick);

        if (borderOutline == null && shouldShowBorder)
        {
            borderOutline = GetComponent<Outline>();
        }

        if (borderOutline != null)
        {
            borderOutline.enabled = shouldShowBorder;
            borderOutline.effectColor = resolvedBorderColor;
            borderOutline.effectDistance = new Vector2(clampedThickness, -clampedThickness);
        }

        if (borderImage != null)
        {
            borderImage.enabled = shouldShowBorder;
            borderImage.color = resolvedBorderColor;
        }
    }

    /// <summary>
    /// 패널 열림 표준 모션(0.18s)을 재생합니다.
    /// </summary>
    public void PlayOpenMotion()
    {
        CanvasGroup cg = motionCanvasGroup != null ? motionCanvasGroup : GetComponent<CanvasGroup>();
        RectTransform rect = motionRectTransform != null ? motionRectTransform : transform as RectTransform;
        UIMotionUtility.PlayPanelOpen(cg, rect, ref _fadeHandle, ref _scaleHandle);
    }

    /// <summary>
    /// 패널 닫힘 표준 모션(0.18s)을 재생합니다.
    /// </summary>
    public void PlayCloseMotion(System.Action onComplete = null)
    {
        CanvasGroup cg = motionCanvasGroup != null ? motionCanvasGroup : GetComponent<CanvasGroup>();
        RectTransform rect = motionRectTransform != null ? motionRectTransform : transform as RectTransform;
        UIMotionUtility.PlayPanelClose(cg, rect, ref _fadeHandle, ref _scaleHandle, onComplete);
    }

    /// <summary>
    /// 재생 중인 표면 모션을 안전하게 취소합니다.
    /// </summary>
    public void CancelMotion()
    {
        UIMotionUtility.CancelIfActive(ref _fadeHandle);
        UIMotionUtility.CancelIfActive(ref _scaleHandle);
    }
}
