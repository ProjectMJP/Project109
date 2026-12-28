using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(TooltipTrigger))]
public class CharacterEffectItemUI : MonoBehaviour
{
    [Header("UI Component References")]
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI stackText;
    [SerializeField] private Image durationFillImage;
    [SerializeField] private Image outlineBorderImage;

    [Header("Color Settings")]
    [SerializeField] private Color buffBorderColor = new Color(0.2f, 0.8f, 1.0f, 1.0f);
    [SerializeField] private Color debuffBorderColor = new Color(0.9f, 0.2f, 0.3f, 1.0f);
    [SerializeField] private Color neutralBorderColor = new Color(0.80f, 0.84f, 0.88f, 1.0f);

    private Effect targetEffect;
    private UnitTag targetUnitTag;
    private TooltipTrigger tooltipTrigger;
    private Sprite _defaultIconSprite;
    private bool _defaultIconEnabled = true;
    private Color _defaultIconColor = Color.white;
    private Color _defaultStackColor = Color.white;
    private bool _iconDefaultsCaptured;
    private bool _stackDefaultsCaptured;

    private void Awake()
    {
        if (durationFillImage != null)
        {
            durationFillImage.fillClockwise = false;
        }

        tooltipTrigger = GetComponent<TooltipTrigger>();
        if (tooltipTrigger == null)
        {
            Debug.LogError("[CharacterEffectItemUI] TooltipTrigger가 누락되었습니다! CharacterEffectItemUI 프리팹을 확인하세요.", this);
        }

        CacheDefaultVisuals();
    }

    private void CacheDefaultVisuals()
    {
        if (!_iconDefaultsCaptured && iconImage != null)
        {
            _defaultIconSprite = iconImage.sprite;
            _defaultIconEnabled = iconImage.enabled;
            _defaultIconColor = iconImage.color;
            _iconDefaultsCaptured = true;
        }
        if (!_stackDefaultsCaptured && stackText != null)
        {
            _defaultStackColor = stackText.color;
            _stackDefaultsCaptured = true;
        }
    }

    private void RestoreDefaultIconAndStackVisuals()
    {
        CacheDefaultVisuals();
        if (iconImage != null)
        {
            iconImage.color = _defaultIconColor;
            iconImage.sprite = _defaultIconSprite;
            iconImage.enabled = _defaultIconEnabled;
        }
        if (stackText != null)
        {
            stackText.color = _defaultStackColor;
        }
    }

    public Effect TargetEffect => targetEffect;
    public UnitTag TargetUnitTag => targetUnitTag;

    /// <summary>
    /// 버프/디버프 이펙트 정보와 UI를 바인딩하고 갱신합니다.
    /// </summary>
    public void Setup(Effect effect)
    {
        CacheDefaultVisuals();
        targetUnitTag = null;
        targetEffect = effect;

        if (tooltipTrigger == null)
        {
            tooltipTrigger = GetComponent<TooltipTrigger>();
        }

        RestoreDefaultIconAndStackVisuals();

        if (targetEffect == null || targetEffect.Data == null)
        {
            if (durationFillImage != null)
            {
                durationFillImage.gameObject.SetActive(false);
            }
            if (stackText != null)
            {
                stackText.gameObject.SetActive(false);
            }
            if (tooltipTrigger != null)
            {
                tooltipTrigger.HideOwnedTooltip();
                tooltipTrigger.SetStaticContent(string.Empty, string.Empty, TooltipSemanticCategory.Default);
            }
            return;
        }

        Refresh();
    }

    /// <summary>
    /// 유닛 태그(UnitTag) 정보와 시맨틱 컬러/툴팁 UI를 바인딩합니다.
    /// 풀에서 재사용되는 경우 이전에 설정된 Effect 상태를 덮어써 잔여 표시가 남지 않도록 보장합니다.
    /// </summary>
    public void SetupUnitTag(UnitTag unitTag)
    {
        CacheDefaultVisuals();
        targetEffect = null;
        targetUnitTag = unitTag;

        if (tooltipTrigger == null)
        {
            tooltipTrigger = GetComponent<TooltipTrigger>();
        }

        if (unitTag == null)
        {
            RestoreDefaultIconAndStackVisuals();
            if (stackText != null)
            {
                stackText.gameObject.SetActive(false);
            }
            if (durationFillImage != null)
            {
                durationFillImage.gameObject.SetActive(false);
            }
            if (tooltipTrigger != null)
            {
                tooltipTrigger.HideOwnedTooltip();
                tooltipTrigger.SetStaticContent(string.Empty, string.Empty, TooltipSemanticCategory.UnitTag);
            }
            return;
        }

        TooltipData tooltipData = TooltipManager.BuildUnitTagTooltipData(unitTag);
        Color tagColor = UIStyleTokens.GetTooltipCategoryColor(TooltipSemanticCategory.UnitTag);

        // 1. 전용 아이콘이 없으므로 시맨틱 틴트 배경 + UnitTag 테두리로 구분
        if (iconImage != null)
        {
            iconImage.sprite = null;
            iconImage.color = UIStyleTokens.GetTooltipBoxBackgroundColor(TooltipSemanticCategory.UnitTag);
            iconImage.enabled = true;
        }

        // 2. 태그 표시명을 라벨로 노출 (LocalizationManager 경유)
        if (stackText != null)
        {
            stackText.text = !string.IsNullOrEmpty(tooltipData.header) ? tooltipData.header : unitTag.tagName;
            stackText.color = tagColor;
            stackText.gameObject.SetActive(true);
        }

        // 3. 상시 태그이므로 지속시간 게이지 숨김
        if (durationFillImage != null)
        {
            durationFillImage.gameObject.SetActive(false);
        }

        // 4. 테두리 색상 적용
        if (outlineBorderImage != null)
        {
            outlineBorderImage.color = tagColor;
        }

        // 5. UnitTag 시맨틱 카테고리 툴팁 연동
        if (tooltipTrigger != null)
        {
            tooltipTrigger.SetStaticContent(tooltipData.header, tooltipData.body, TooltipSemanticCategory.UnitTag);
        }
    }

    /// <summary>
    /// 풀 반납 전 바인딩 참조와 시맨틱 임시 색상을 초기 상태로 복원합니다.
    /// </summary>
    public void ResetForPool()
    {
        CacheDefaultVisuals();
        targetEffect = null;
        targetUnitTag = null;

        RestoreDefaultIconAndStackVisuals();

        if (durationFillImage != null)
        {
            durationFillImage.gameObject.SetActive(false);
        }

        if (stackText != null)
        {
            stackText.gameObject.SetActive(false);
        }

        if (tooltipTrigger == null)
        {
            tooltipTrigger = GetComponent<TooltipTrigger>();
        }
        if (tooltipTrigger != null)
        {
            tooltipTrigger.HideOwnedTooltip();
            tooltipTrigger.SetStaticContent(string.Empty, string.Empty, TooltipSemanticCategory.Default);
        }
    }

    /// <summary>
    /// 이펙트 수치 및 연동 UI를 최신 상태로 업데이트합니다.
    /// </summary>
    public void Refresh()
    {
        if (targetEffect == null || targetEffect.Data == null) return;
        CacheDefaultVisuals();

        // 1. 아이콘 스프라이트 갱신 (스프라이트 미보유 시 직전 항목 잔류를 막고 프리팹 기본 상태로 복원)
        if (iconImage != null)
        {
            iconImage.color = _defaultIconColor;
            if (targetEffect.Data.iconSprite != null)
            {
                iconImage.sprite = targetEffect.Data.iconSprite;
                iconImage.enabled = true;
            }
            else
            {
                iconImage.sprite = _defaultIconSprite;
                iconImage.enabled = _defaultIconEnabled;
            }
        }
        // 2. 중첩(Stack) 및 시계 유형(EffectClockType) 표시 분기
        EffectClockType clockType = targetEffect.Data.clockType;
        if (stackText != null)
        {
            stackText.color = _defaultStackColor;
            if (clockType == EffectClockType.Turn)
            {
                if (targetEffect.currentStack >= 1)
                {
                    stackText.text = $"{targetEffect.currentStack}T";
                    stackText.gameObject.SetActive(true);
                }
                else
                {
                    stackText.gameObject.SetActive(false);
                }
            }
            else if (targetEffect.currentStack > 1)
            {
                stackText.text = targetEffect.currentStack.ToString();
                stackText.gameObject.SetActive(true);
            }
            else
            {
                stackText.gameObject.SetActive(false);
            }
        }
        // 3. 지속시간 게이지 갱신 (Time 시계이면서 비영구 이펙트일 때만 표시)
        if (durationFillImage != null)
        {
            if (clockType == EffectClockType.Time && !targetEffect.Data.isPermanent && targetEffect.duration > 0f)
            {
                float fillRatio = Mathf.Clamp01(targetEffect.currentDuration / targetEffect.duration);
                durationFillImage.fillAmount = fillRatio;
                durationFillImage.gameObject.SetActive(true);
            }
            else
            {
                durationFillImage.gameObject.SetActive(false);
            }
        }
        // 4. 버프/디버프/중립 테두리 색상 설정
        if (outlineBorderImage != null)
        {
            outlineBorderImage.color = targetEffect.Data.effectType switch
            {
                EffectType.Buff => buffBorderColor,
                EffectType.Debuff => debuffBorderColor,
                _ => neutralBorderColor
            };
        }
        // 5. 툴팁 연동 갱신
        if (tooltipTrigger == null)
        {
            tooltipTrigger = GetComponent<TooltipTrigger>();
        }
        if (tooltipTrigger != null)
        {
            string header = string.IsNullOrEmpty(targetEffect.Data.displayName) ? targetEffect.Data.effectName : targetEffect.Data.displayName;
            tooltipTrigger.SetDynamicContent(header, targetEffect);
        }
    }

    /// <summary>
    /// 매 프레임 호출되는 가벼운 지속시간 게이지 링 전용 갱신 메서드 (GC 무할당)
    /// </summary>
    public void RefreshCooldownGauge()
    {
        if (targetEffect == null || targetEffect.Data == null) return;

        if (durationFillImage != null)
        {
            if (targetEffect.Data.clockType == EffectClockType.Time
                && !targetEffect.Data.isPermanent
                && targetEffect.duration > 0f)
            {
                float fillRatio = Mathf.Clamp01(targetEffect.currentDuration / targetEffect.duration);
                durationFillImage.fillAmount = fillRatio;
                if (!durationFillImage.gameObject.activeSelf)
                {
                    durationFillImage.gameObject.SetActive(true);
                }
            }
            else if (durationFillImage.gameObject.activeSelf)
            {
                durationFillImage.gameObject.SetActive(false);
            }
        }
    }
}

