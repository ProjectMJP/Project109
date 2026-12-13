using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class TooltipPanel : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI _headerText;
    [SerializeField] private TextMeshProUGUI _bodyText;
    [SerializeField] private TextMeshProUGUI _hintCaptionText;
    [SerializeField] private LayoutElement _layoutElement;
    [SerializeField] private float _preferredWidthValue = 350f;

    [Header("Category Style Targets (Optional — 미지정 시 루트 Image/Outline 자동 참조)")]
    [SerializeField] private Image _backgroundImage;
    [SerializeField] private Outline _borderOutline;
    [SerializeField] private Image _accentBarImage;

    private TooltipSemanticCategory _currentCategory = TooltipSemanticCategory.Default;
    private TooltipCategoryStyleMode _currentStyleMode = TooltipCategoryStyleMode.TitleAndAccentOnly;

    public TooltipSemanticCategory CurrentCategory => _currentCategory;
    public TooltipCategoryStyleMode CurrentStyleMode => _currentStyleMode;

    private void Awake()
    {
        if (_headerText != null)
        {
            _headerText.textWrappingMode = TextWrappingModes.Normal;
        }
        else
        {
            Debug.LogError("[TooltipPanel] _headerText가 바인딩되지 않았습니다! TooltipPanel 프리팹을 확인하세요.", this);
        }

        if (_bodyText != null)
        {
            _bodyText.textWrappingMode = TextWrappingModes.Normal;
        }
        else
        {
            Debug.LogError("[TooltipPanel] _bodyText가 바인딩되지 않았습니다! TooltipPanel 프리팹을 확인하세요.", this);
        }

        if (_layoutElement == null)
        {
            _layoutElement = GetComponent<LayoutElement>();
            if (_layoutElement == null)
            {
                Debug.LogError("[TooltipPanel] LayoutElement가 바인딩되지 않았습니다! TooltipPanel 프리팹을 확인하세요.", this);
            }
        }

        ResolveStyleTargets();
    }

    private void ResolveStyleTargets()
    {
        if (_backgroundImage == null)
        {
            _backgroundImage = GetComponent<Image>();
        }

        if (_borderOutline == null)
        {
            _borderOutline = GetComponent<Outline>();
        }
    }

    public void Setup(
        string header,
        string body,
        TooltipSemanticCategory category = TooltipSemanticCategory.Default,
        TooltipCategoryStyleMode styleMode = TooltipCategoryStyleMode.TitleAndAccentOnly)
    {
        // 1. 헤더 세팅
        if (_headerText != null)
        {
            if (string.IsNullOrEmpty(header))
            {
                _headerText.gameObject.SetActive(false);
            }
            else
            {
                _headerText.gameObject.SetActive(true);
                _headerText.text = header;
            }
        }
        // 2. 본문 세팅
        if (_bodyText != null)
        {
            if (string.IsNullOrEmpty(body))
            {
                _bodyText.gameObject.SetActive(false);
            }
            else
            {
                _bodyText.gameObject.SetActive(true);
                _bodyText.text = body;
            }
        }
        if (_layoutElement == null)
        {
            _layoutElement = GetComponent<LayoutElement>();
        }

        // 3. 줄바꿈 처리 및 크기 고정
        if (_layoutElement != null)
        {
            _layoutElement.enabled = true;
            _layoutElement.preferredWidth = _preferredWidthValue;
        }

        // 4. 기본 상태에서는 힌트 캡션 우측 정렬 복원 및 숨김 (TooltipManager에서 최하단 패널에만 표시)
        if (_hintCaptionText != null)
        {
            _hintCaptionText.alignment = TextAlignmentOptions.Right;
            _hintCaptionText.gameObject.SetActive(false);
        }

        // 5. 카테고리 시맨틱 컬러 및 스타일 모드(TitleAndAccentOnly / FullBox) 적용
        ApplyCategoryStyle(category, styleMode);
    }

    /// <summary>
    /// 툴팁 카테고리와 스타일 적용 모드에 따라 헤더, 액센트 바, 배경 및 테두리 색상을 갱신합니다.
    /// 풀링 재사용 시 이전 카테고리 색상이 남지 않도록 매 호출마다 모든 대상을 명시적으로 설정합니다.
    /// </summary>
    public void ApplyCategoryStyle(TooltipSemanticCategory category, TooltipCategoryStyleMode styleMode)
    {
        ResolveStyleTargets();
        _currentCategory = category;
        _currentStyleMode = styleMode;

        Color categoryColor = UIStyleTokens.GetTooltipCategoryColor(category);

        if (_headerText != null)
        {
            _headerText.color = categoryColor;
        }

        if (_accentBarImage != null)
        {
            _accentBarImage.color = categoryColor;
        }

        if (styleMode == TooltipCategoryStyleMode.FullBox)
        {
            if (_backgroundImage != null)
            {
                _backgroundImage.color = UIStyleTokens.GetTooltipBoxBackgroundColor(category);
            }

            if (_borderOutline != null)
            {
                _borderOutline.effectColor = categoryColor;
            }
        }
        else
        {
            if (_backgroundImage != null)
            {
                _backgroundImage.color = UIStyleTokens.PanelBackground;
            }

            if (_borderOutline != null)
            {
                _borderOutline.effectColor = UIStyleTokens.AccentGold;
            }
        }
    }

    /// <summary>
    /// 전역 툴팁이 꺼져 있을 때 1줄 미니 힌트([T] 툴팁 보기)만 콘텐츠 크기에 맞게 표시합니다.
    /// </summary>
    public void SetupCompactHint(string caption = "[T] 툴팁 보기")
    {
        ApplyCategoryStyle(TooltipSemanticCategory.Default, TooltipCategoryStyleMode.TitleAndAccentOnly);
        if (_headerText != null)
        {
            _headerText.gameObject.SetActive(false);
        }

        if (_bodyText != null)
        {
            _bodyText.gameObject.SetActive(false);
        }

        if (_layoutElement == null)
        {
            _layoutElement = GetComponent<LayoutElement>();
        }

        if (_layoutElement != null)
        {
            _layoutElement.enabled = false;
        }

        if (_hintCaptionText != null)
        {
            _hintCaptionText.gameObject.SetActive(true);
            _hintCaptionText.alignment = TextAlignmentOptions.Center;
            _hintCaptionText.text = caption;
        }
    }

    /// <summary>
    /// 툴팁 하단 미니 안내 캡션([T] 툴팁 숨기기)의 표시 여부를 설정합니다.
    /// </summary>
    public void SetHintCaptionVisible(bool visible, string caption = "[T] 툴팁 숨기기")
    {
        if (_hintCaptionText == null) return;

        _hintCaptionText.gameObject.SetActive(visible);
        if (visible)
        {
            _hintCaptionText.alignment = TextAlignmentOptions.Right;
            _hintCaptionText.text = caption;
        }
    }
}
