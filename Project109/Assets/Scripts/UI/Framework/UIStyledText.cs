using TMPro;
using UnityEngine;

/// <summary>
/// 3단계 타이포그래피 위계(Header / Body / Caption)와 의미론적 색상을 TMP_Text에 일관 적용하는
/// 재사용 가능 텍스트 스타일 컴포넌트입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
public class UIStyledText : MonoBehaviour
{
    [Header("Typography Style")]
    [SerializeField] private UITypographyRole typographyRole = UITypographyRole.Body;
    [SerializeField] private bool overrideSemanticColor = false;
    [SerializeField] private UISemanticColorRole semanticColorRole = UISemanticColorRole.Primary;
    [SerializeField] private TMP_Text targetText;
    [SerializeField] private bool applyOnAwake = true;

    public UITypographyRole TypographyRole => typographyRole;

    private void Awake()
    {
        if (applyOnAwake)
        {
            ApplyStyle();
        }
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
    /// 타이포그래피 역할 및 의미론적 색상 오버라이드를 설정하고 즉시 적용합니다.
    /// </summary>
    public void Configure(UITypographyRole role, UISemanticColorRole? colorOverride = null)
    {
        typographyRole = role;
        overrideSemanticColor = colorOverride.HasValue;
        if (colorOverride.HasValue)
        {
            semanticColorRole = colorOverride.Value;
        }

        ApplyStyle();
    }

    /// <summary>
    /// 현재 설정된 타이포그래피 규칙을 TMP_Text에 반영합니다.
    /// </summary>
    public void ApplyStyle()
    {
        if (targetText == null)
        {
            targetText = GetComponent<TMP_Text>();
        }

        if (targetText == null)
        {
            return;
        }

        UISemanticColorRole? colorOverride = overrideSemanticColor ? semanticColorRole : (UISemanticColorRole?)null;
        UIStyleTokens.ApplyTypography(targetText, typographyRole, colorOverride);
    }
}
