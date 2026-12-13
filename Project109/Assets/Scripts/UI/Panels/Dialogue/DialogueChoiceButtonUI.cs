using System;
using System.Text;
using System.Text.RegularExpressions;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 리뉴얼된 Dialogue UI의 선택지 버튼 뷰 컴포넌트입니다.
/// UIStyledButton(0.08s 호버/프레스)과 연동되며, 선택지 제목(Body)과
/// 조건/결과 태그(Caption 시맨틱 컬러), 0.05s 순차 등장 모션을 담당합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public class DialogueChoiceButtonUI : MonoBehaviour
{
    private static readonly Regex RichColorOpenTagRegex = new Regex("<color=[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RichColorCloseTagRegex = new Regex("</color>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] NegativeKeywords =
    {
        "소모", "감소", "제거", "저주", "피해", "전투", "포기", "잃", "없습니다", "부족", "미구현"
    };

    private static readonly string[] PositiveKeywords =
    {
        "획득", "회복", "증가", "강화", "축복", "보상", "개방", "밝혀"
    };

    [Header("Choice Button References")]
    [SerializeField] private Button button;
    [SerializeField] private UIStyledButton styledButton;
    [SerializeField] private CanvasGroup contentCanvasGroup;
    [SerializeField] private RectTransform contentRoot;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI tagText;

    private MotionHandle _enterFadeHandle;
    private MotionHandle _enterMoveHandle;
    private Vector2 _baseContentPosition;
    private bool _basePositionCaptured;

    public Button Button => button != null ? button : GetComponent<Button>();
    public UIStyledButton StyledButton => styledButton != null ? styledButton : GetComponent<UIStyledButton>();
    public TextMeshProUGUI TitleText => titleText;
    public TextMeshProUGUI TagText => tagText;

    private void Awake()
    {
        EnsureBasePositionCaptured();
    }

    private void OnDisable()
    {
        CancelEnterMotion();
        ResetContentTransform();
    }

    private void OnDestroy()
    {
        CancelEnterMotion();
    }

    /// <summary>
    /// 선택지 제목, 조건/결과 태그, 상호작용 가능 상태 및 순차 등장 인덱스를 바인딩합니다.
    /// </summary>
    public void Bind(string title, string rawTagText, bool isSelectable, int staggerIndex)
    {
        EnsureBasePositionCaptured();
        CancelEnterMotion();
        ResetContentTransform();

        if (titleText != null)
        {
            titleText.text = title ?? string.Empty;
            titleText.textWrappingMode = TextWrappingModes.Normal;
        }

        bool hasTag = !string.IsNullOrWhiteSpace(rawTagText);
        if (tagText != null)
        {
            tagText.gameObject.SetActive(hasTag);
            if (hasTag)
            {
                tagText.text = FormatSemanticTagText(rawTagText, isSelectable);
                tagText.color = isSelectable ? UIStyleTokens.TextSecondary : UIStyleTokens.StateDisabled;
                tagText.textWrappingMode = TextWrappingModes.Normal;
            }
            else
            {
                tagText.text = string.Empty;
            }
        }

        UIStyledButton styled = StyledButton;
        if (styled != null)
        {
            styled.SetInteractableState(isSelectable);
        }
        else if (Button != null)
        {
            Button.interactable = isSelectable;
        }

        if (Application.isPlaying && staggerIndex >= 0)
        {
            PlayStaggerEnter(staggerIndex);
        }
        else if (contentCanvasGroup != null)
        {
            contentCanvasGroup.alpha = 1f;
        }
    }

    /// <summary>
    /// 선택지 버튼의 상호작용 가능 여부와 태그 비활성 색상을 일괄 갱신합니다.
    /// </summary>
    public void SetInteractable(bool interactable)
    {
        UIStyledButton styled = StyledButton;
        if (styled != null)
        {
            styled.SetInteractableState(interactable);
        }
        else if (Button != null)
        {
            Button.interactable = interactable;
        }

        if (tagText != null && tagText.gameObject.activeSelf)
        {
            tagText.color = interactable ? UIStyleTokens.TextSecondary : UIStyleTokens.StateDisabled;
        }
    }

    /// <summary>
    /// 선택지 결과/조건 설명 문자열을 다크 슬레이트 &amp; 골드 시맨틱 상태색 Rich Text로 정규화합니다.
    /// </summary>
    public static string FormatSemanticTagText(string rawTagText, bool isSelectable)
    {
        if (string.IsNullOrWhiteSpace(rawTagText))
        {
            return string.Empty;
        }

        string trimmed = rawTagText.Trim();
        if (!isSelectable)
        {
            string stripped = StripColorTags(trimmed);
            return UIStyleTokens.FormatSemanticRichText(stripped, UISemanticColorRole.Disabled);
        }

        // 기존 Lua 스크립트의 구형 <color=red> 등을 표준 상태색 Hex로 정규화
        string normalized = ReplaceLegacyColorTag(trimmed, "red", UIStyleTokens.HEX_STATE_NEGATIVE);
        normalized = ReplaceLegacyColorTag(normalized, "green", UIStyleTokens.HEX_STATE_POSITIVE);
        normalized = ReplaceLegacyColorTag(normalized, "yellow", UIStyleTokens.HEX_ACCENT_GOLD);
        normalized = ReplaceLegacyColorTag(normalized, "gold", UIStyleTokens.HEX_ACCENT_GOLD);

        if (normalized.IndexOf("<color=", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return HighlightUncoloredClauses(normalized);
        }

        // 태그가 없는 순수 문자열은 절(문장/쉼표) 단위로 긍정/비용 상태색을 자동 판별
        bool hasNegative = ContainsAnyKeyword(normalized, NegativeKeywords);
        bool hasPositive = ContainsAnyKeyword(normalized, PositiveKeywords);

        if (hasNegative && hasPositive)
        {
            return FormatMixedClauses(normalized);
        }

        if (hasNegative)
        {
            return UIStyleTokens.FormatSemanticRichText(normalized, UISemanticColorRole.Negative);
        }

        if (hasPositive)
        {
            return UIStyleTokens.FormatSemanticRichText(normalized, UISemanticColorRole.Positive);
        }

        return UIStyleTokens.FormatSemanticRichText(normalized, UISemanticColorRole.Secondary);
    }

    private void PlayStaggerEnter(int staggerIndex)
    {
        UIMotionUtility.PlayListItemEnter(
            contentCanvasGroup,
            contentRoot,
            staggerIndex,
            ref _enterFadeHandle,
            ref _enterMoveHandle,
            slideOffsetY: -UIStyleTokens.SpaceXS,
            duration: UIStyleTokens.MotionPanelDuration,
            staggerInterval: UIStyleTokens.MotionListStaggerInterval);
    }

    private void EnsureBasePositionCaptured()
    {
        if (_basePositionCaptured || contentRoot == null)
        {
            return;
        }

        _baseContentPosition = contentRoot.anchoredPosition;
        _basePositionCaptured = true;
    }

    private void ResetContentTransform()
    {
        if (contentCanvasGroup != null)
        {
            contentCanvasGroup.alpha = 1f;
        }

        if (_basePositionCaptured && contentRoot != null)
        {
            contentRoot.anchoredPosition = _baseContentPosition;
        }
    }

    private void CancelEnterMotion()
    {
        UIMotionUtility.CancelIfActive(ref _enterFadeHandle);
        UIMotionUtility.CancelIfActive(ref _enterMoveHandle);
    }

    private static string StripColorTags(string text)
    {
        string noOpen = RichColorOpenTagRegex.Replace(text, string.Empty);
        return RichColorCloseTagRegex.Replace(noOpen, string.Empty);
    }

    private static string ReplaceLegacyColorTag(string text, string legacyColorName, string targetHex)
    {
        return Regex.Replace(
            text,
            $"<color\\s*=\\s*{Regex.Escape(legacyColorName)}\\s*>",
            $"<color={targetHex}>",
            RegexOptions.IgnoreCase);
    }

    private static string HighlightUncoloredClauses(string text)
    {
        int closeIndex = text.LastIndexOf("</color>", StringComparison.OrdinalIgnoreCase);
        if (closeIndex < 0)
        {
            return text;
        }

        int tailStart = closeIndex + "</color>".Length;
        if (tailStart >= text.Length)
        {
            return text;
        }

        string head = text.Substring(0, tailStart);
        string tail = text.Substring(tailStart);

        if (tail.IndexOf("<color=", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return text;
        }

        string leadingSep = string.Empty;
        string body = tail;
        int firstNonSep = 0;
        while (firstNonSep < tail.Length && (tail[firstNonSep] == ',' || tail[firstNonSep] == ' '))
        {
            firstNonSep++;
        }

        if (firstNonSep > 0)
        {
            leadingSep = tail.Substring(0, firstNonSep);
            body = tail.Substring(firstNonSep);
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return text;
        }

        if (ContainsAnyKeyword(body, PositiveKeywords))
        {
            return head + leadingSep + UIStyleTokens.FormatSemanticRichText(body, UISemanticColorRole.Positive);
        }

        if (ContainsAnyKeyword(body, NegativeKeywords))
        {
            return head + leadingSep + UIStyleTokens.FormatSemanticRichText(body, UISemanticColorRole.Negative);
        }

        return text;
    }

    private static string FormatMixedClauses(string text)
    {
        string[] parts = text.Split(new[] { ". " }, StringSplitOptions.None);
        if (parts.Length <= 1)
        {
            return UIStyleTokens.FormatSemanticRichText(text, UISemanticColorRole.Negative);
        }

        StringBuilder sb = new StringBuilder(text.Length + 32);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            string part = parts[i];
            if (i < parts.Length - 1 && !part.EndsWith(".", StringComparison.Ordinal))
            {
                part += ".";
            }

            UISemanticColorRole role = ContainsAnyKeyword(part, NegativeKeywords)
                ? UISemanticColorRole.Negative
                : (ContainsAnyKeyword(part, PositiveKeywords) ? UISemanticColorRole.Positive : UISemanticColorRole.Secondary);
            sb.Append(UIStyleTokens.FormatSemanticRichText(part, role));
        }

        return sb.ToString();
    }

    private static bool ContainsAnyKeyword(string text, string[] keywords)
    {
        for (int i = 0; i < keywords.Length; i++)
        {
            if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }
        return false;
    }
}
