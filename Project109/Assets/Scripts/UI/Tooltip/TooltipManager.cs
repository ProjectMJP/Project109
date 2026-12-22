using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using XLua;

public enum TooltipPlacementMode
{
    AutoQuadrant,
    HorizontalInward
}

public struct TooltipData
{
    public string header;
    public string body;
    public TooltipSemanticCategory category;

    public TooltipData(string header, string body, TooltipSemanticCategory category = TooltipSemanticCategory.Default)
    {
        this.header = header;
        this.body = body;
        this.category = category;
    }
}

[RequireComponent(typeof(RectTransform))]
public class TooltipManager : MonoBehaviour
{
    private static bool _isTooltipEnabled = true;
    public static bool IsTooltipEnabled => _isTooltipEnabled;
    public static event System.Action<bool> OnTooltipEnabledChanged;

    private static TooltipManager instance;
    public static bool HasInstance => instance != null;

    private bool _isRenderingTooltip;
    private bool _pendingStateRefresh;

    public static void SetTooltipEnabled(bool enabled)
    {
        if (_isTooltipEnabled == enabled)
        {
            return;
        }

        _isTooltipEnabled = enabled;
        if (instance != null)
        {
            if (instance._isRenderingTooltip ||
                CanvasUpdateRegistry.IsRebuildingLayout() ||
                CanvasUpdateRegistry.IsRebuildingGraphics())
            {
                instance._pendingStateRefresh = true;
            }
            else if (instance._hasActiveTooltipRequest)
            {
                instance.RenderCurrentTooltipState();
            }
            else if (!enabled && instance.gameObject.activeSelf)
            {
                instance.HideTooltip();
            }
        }
        OnTooltipEnabledChanged?.Invoke(_isTooltipEnabled);
    }

    public static bool ToggleGlobalTooltipEnabled()
    {
        SetTooltipEnabled(!_isTooltipEnabled);
        return _isTooltipEnabled;
    }

    public bool ToggleTooltipEnabled()
    {
        return ToggleGlobalTooltipEnabled();
    }
    public static TooltipManager Instance
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<TooltipManager>(FindObjectsInactive.Include);
                if (instance == null)
                {
                    Debug.LogError("[TooltipManager] TooltipManager가 씬에 존재하지 않습니다! UIManager.prefab 구성을 확인하세요.");
                }
                else
                {
                    instance.EnsureInitialized();
                }
            }
            return instance;
        }
    }

    // 네임스페이스 키워드 정규식: [타입.ID] (예: [effect.Bleeding] 3, [cardtag.Exhaust], [unittag.Large], [keyword.Charge])
    // 뒤따르는 숫자는 Lookahead로만 캡처하여 ReplaceKeywordsForDisplay 치환 시 본문 숫자가 사라지지 않도록 보존
    private static readonly Regex KeywordRegex = new Regex(@"\[(effect|card|relic|cardtag|unittag|keyword)\.([a-zA-Z0-9_]+)\](?=\s*(\d+))?", RegexOptions.Compiled);
    private static readonly Regex UnresolvedParenPlaceholderRegex = new Regex(@"\s*\([^)]*\{[^}]+\}[^)]*\)", RegexOptions.Compiled);
    private static readonly Regex UnresolvedCurrentStackSentenceRegex = new Regex(@"\s*현재\s*\{stacks?\}스택\s*보유\s*중\.?", RegexOptions.Compiled);
    private static readonly Regex UnresolvedPlaceholderRegex = new Regex(@"\{[a-zA-Z0-9_]+\}", RegexOptions.Compiled);

    [Header("Layout Settings")]
    [SerializeField] private Vector2 mouseOffset = new Vector2(15, -15);
    [SerializeField] private Vector2 targetOffset = new Vector2(12f, 0f);
    [SerializeField] private float padding = 15f;

    [Header("Category Style")]
    [SerializeField] private TooltipCategoryStyleMode categoryStyleMode = TooltipCategoryStyleMode.TitleAndAccentOnly;
    [SerializeField] private TooltipCategoryStyleMode rangeAreaStyleMode = TooltipCategoryStyleMode.FullBox;

    public TooltipCategoryStyleMode CategoryStyleMode => categoryStyleMode;
    public TooltipCategoryStyleMode RangeAreaStyleMode => rangeAreaStyleMode;

    /// <summary>
    /// 카테고리에 따라 적용할 스타일 모드를 결정합니다.
    /// 사거리·범위 전용 박스(RangeArea)는 독립 설정(기본 FullBox)을 사용해 일반 서브 툴팁과 시각적으로 구분합니다.
    /// </summary>
    private TooltipCategoryStyleMode ResolveStyleModeForCategory(TooltipSemanticCategory category)
    {
        return category == TooltipSemanticCategory.RangeArea ? rangeAreaStyleMode : categoryStyleMode;
    }

    private void RefreshActivePanelStyles()
    {
        if (!_hasActiveTooltipRequest || !_isTooltipEnabled)
        {
            return;
        }

        for (int i = 0; i < activePanels.Count && i < _cachedTooltips.Count; i++)
        {
            if (activePanels[i] != null)
            {
                TooltipSemanticCategory category = _cachedTooltips[i].category;
                activePanels[i].ApplyCategoryStyle(category, ResolveStyleModeForCategory(category));
            }
        }
    }

    /// <summary>
    /// 툴팁 카테고리 색상 적용 방식(TitleAndAccentOnly vs FullBox)을 단일 설정으로 전환합니다.
    /// 현재 툴팁이 표시 중이면 즉시 스타일을 재반영합니다.
    /// </summary>
    public void SetCategoryStyleMode(TooltipCategoryStyleMode mode)
    {
        if (categoryStyleMode == mode)
        {
            return;
        }

        categoryStyleMode = mode;
        RefreshActivePanelStyles();
    }

    /// <summary>
    /// 최상단 사거리·범위 전용 툴팁 박스의 색상 적용 방식(FullBox vs TitleAndAccentOnly)을 전환합니다.
    /// </summary>
    public void SetRangeAreaStyleMode(TooltipCategoryStyleMode mode)
    {
        if (rangeAreaStyleMode == mode)
        {
            return;
        }

        rangeAreaStyleMode = mode;
        RefreshActivePanelStyles();
    }

    private RectTransform rectTransform;
    private Canvas parentCanvas;
    private RectTransform parentCanvasRect;
    private VerticalLayoutGroup layoutGroup;
    private ContentSizeFitter sizeFitter;

    [Header("Prefabs")]
    [SerializeField] private TooltipPanel panelTemplatePrefab;
    private List<TooltipPanel> activePanels = new List<TooltipPanel>();
    private List<TooltipPanel> panelPool = new List<TooltipPanel>();

    // 고정 배치 타겟 임시 보관 및 진입 사분면 잠금 상태
    private RectTransform currentTargetRect;
    private RectTransform _cachedTargetCanvasSource;
    private Canvas _cachedTargetCanvas;
    private Camera _cachedMainCamera;
    private TooltipPlacementMode _currentPlacementMode = TooltipPlacementMode.AutoQuadrant;
    private readonly List<TooltipData> _cachedTooltips = new List<TooltipData>(4);
    private bool _hasActiveTooltipRequest = false;
    private readonly Vector3[] cornersCache = new Vector3[4];
    private float _lockedPivotX = 0f;
    private float _lockedPivotY = 1f;
    private bool _hasLockedQuadrant = false;
    private bool isInitialized;

    /// <summary>
    /// [type.id] 키워드 텍스트를 유저 화면용 카테고리별 시맨틱 컬러/이름으로 치환해줍니다.
    /// 예: [keyword.Charge] ➡ <color=#38BDF8>돌진</color>, [effect.Bleeding] ➡ <color=#F87171>출혈</color>
    /// </summary>
    public static string ReplaceKeywordsForDisplay(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        return KeywordRegex.Replace(text, match =>
        {
            string type = match.Groups[1].Value;
            string id = match.Groups[2].Value;

            string displayName = GetDisplayName(type, id);
            if (string.IsNullOrEmpty(displayName))
            {
                return match.Value; // 찾지 못한 경우 원본 복원
            }

            TooltipSemanticCategory category = ResolveKeywordCategory(type, id);
            string colorHex = UIStyleTokens.GetTooltipCategoryHex(category);
            return $"<color={colorHex}>{displayName}</color>";
        });
    }

    private static string GetDisplayName(string type, string id)
    {
        switch (type.ToLower())
        {
            case "effect":
                if (ModLoader.Instance != null && ModLoader.Instance.EffectDatabase != null)
                {
                    if (ModLoader.Instance.EffectDatabase.TryGetValue(id, out EffectData effectData))
                    {
                        return effectData.displayName;
                    }
                }
                break;
            case "card":
                if (ModLoader.Instance != null && ModLoader.Instance.CardDatabase != null)
                {
                    if (ModLoader.Instance.CardDatabase.TryGetValue(id, out CardData cardData))
                    {
                        return cardData.cardName;
                    }
                }
                break;
            case "relic":
                if (ModLoader.Instance != null && ModLoader.Instance.RelicDatabase != null)
                {
                    if (ModLoader.Instance.RelicDatabase.TryGetValue(id, out RelicData relicData))
                    {
                        return relicData.relicName;
                    }
                }
                break;
            case "cardtag":
                if (LuaManager.Instance != null)
                {
                    LuaTable proto = LuaManager.Instance.GetCardTagPrototype(id);
                    if (proto != null)
                    {
                        var getDisplayName = proto.Get<System.Func<LuaTable, string>>("GetDisplayName");
                        string str = getDisplayName?.Invoke(proto);
                        if (!string.IsNullOrEmpty(str))
                        {
                            return str;
                        }
                    }
                }
                break;
            case "unittag":
                {
                    string fallbackName = id;
                    if (LuaManager.Instance != null && LuaManager.IsLuaEnvValid)
                    {
                        LuaTable proto = LuaManager.Instance.GetUnitTagPrototype(id);
                        if (proto != null)
                        {
                            var getDisplayName = proto.Get<System.Func<LuaTable, string>>("GetDisplayName");
                            string str = getDisplayName?.Invoke(proto);
                            if (!string.IsNullOrEmpty(str))
                            {
                                fallbackName = str;
                            }
                        }
                    }
                    return LocalizationManager.GetOrDefault($"unitTag.{id}.name", fallbackName);
                }
            case "keyword":
                if (ModLoader.Instance != null && ModLoader.Instance.KeywordDatabase != null)
                {
                    if (ModLoader.Instance.KeywordDatabase.TryGetValue(id, out KeywordData keywordData))
                    {
                        return keywordData.LocalizedName;
                    }
                }
                break;
        }
        return null;
    }

    /// <summary>
    /// 키워드 네임스페이스(type)와 식별자(id)를 시맨틱 툴팁 카테고리로 판별합니다.
    /// </summary>
    public static TooltipSemanticCategory ResolveKeywordCategory(string type, string id)
    {
        if (string.IsNullOrEmpty(type))
        {
            return TooltipSemanticCategory.Default;
        }

        switch (type.ToLower())
        {
            case "effect":
                if (ModLoader.Instance != null &&
                    ModLoader.Instance.EffectDatabase != null &&
                    ModLoader.Instance.EffectDatabase.TryGetValue(id, out EffectData effectData))
                {
                    return effectData.effectType == EffectType.Debuff
                        ? TooltipSemanticCategory.Debuff
                        : TooltipSemanticCategory.Buff;
                }
                return TooltipSemanticCategory.Buff;

            case "cardtag":
                return TooltipSemanticCategory.CardTag;

            case "unittag":
                return TooltipSemanticCategory.UnitTag;

            case "keyword":
                if (ModLoader.Instance != null &&
                    ModLoader.Instance.KeywordDatabase != null &&
                    ModLoader.Instance.KeywordDatabase.TryGetValue(id, out KeywordData keywordData) &&
                    !string.IsNullOrEmpty(keywordData.category) &&
                    System.Enum.TryParse(keywordData.category, true, out TooltipSemanticCategory parsedCategory))
                {
                    return parsedCategory;
                }
                return TooltipSemanticCategory.CombatAction;

            case "card":
                return TooltipSemanticCategory.Card;

            case "relic":
                return TooltipSemanticCategory.Relic;

            default:
                return TooltipSemanticCategory.Default;
        }
    }

    private void Awake()
    {
        // 비활성 상태로 시작해 TooltipManager.Instance가 먼저 호출된 경우에도 초기화가 누락되지 않도록 보장
        if (instance == null || instance == this)
        {
            instance = this;
            EnsureInitialized();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void EnsureInitialized()
    {
        if (isInitialized) return;
        isInitialized = true;
        InitializeComponents();
    }

    private void InitializeComponents()
    {
        rectTransform = GetComponent<RectTransform>();
        parentCanvas = GetComponentInParent<Canvas>();
        parentCanvasRect = parentCanvas != null ? parentCanvas.GetComponent<RectTransform>() : null;

        layoutGroup = GetComponent<VerticalLayoutGroup>();
        if (layoutGroup == null)
        {
            Debug.LogError("[TooltipManager] VerticalLayoutGroup이 누락되었습니다! TooltipContainer 설정을 확인하세요.", this);
        }

        sizeFitter = GetComponent<ContentSizeFitter>();
        if (sizeFitter == null)
        {
            Debug.LogError("[TooltipManager] ContentSizeFitter가 누락되었습니다! TooltipContainer 설정을 확인하세요.", this);
        }

        // 캐시 매니저를 통한 백업 로드 (프리팹에 미할당된 경우)
        if (panelTemplatePrefab == null && AssetCacheManager.instance != null)
        {
            if (AssetCacheManager.instance.TryGetUI("TooltipPanel", out GameObject panelPrefab))
            {
                panelTemplatePrefab = panelPrefab.GetComponent<TooltipPanel>();
            }
        }

        if (panelTemplatePrefab == null)
        {
            Debug.LogError("[TooltipManager] panelTemplatePrefab이 바인딩되지 않았습니다! TooltipManager 인스펙터를 확인하세요.", this);
        }
    }

    /// <summary>
    /// 런타임 UnitTag 인스턴스를 LocalizationManager 기반 TooltipData로 변환합니다.
    /// </summary>
    public static TooltipData BuildUnitTagTooltipData(UnitTag unitTag)
    {
        if (unitTag == null || string.IsNullOrEmpty(unitTag.tagName))
        {
            return default;
        }

        string fallbackName = unitTag.GetDisplayName();
        string fallbackDesc = unitTag.GetDescription();
        return BuildUnitTagTooltipData(unitTag.tagName, fallbackName, fallbackDesc);
    }

    /// <summary>
    /// 유닛 태그 식별자와 폴백 문자열을 LocalizationManager 기반 TooltipData로 변환합니다.
    /// </summary>
    public static TooltipData BuildUnitTagTooltipData(string tagName, string fallbackName = null, string fallbackDesc = null)
    {
        if (string.IsNullOrEmpty(tagName))
        {
            return default;
        }

        string defaultName = !string.IsNullOrEmpty(fallbackName) ? fallbackName : tagName;
        string displayName = LocalizationManager.GetOrDefault($"unitTag.{tagName}.name", defaultName);
        string description = LocalizationManager.GetOrDefault($"unitTag.{tagName}.desc", fallbackDesc ?? string.Empty);

        return new TooltipData(
            ReplaceKeywordsForDisplay(displayName),
            ReplaceKeywordsForDisplay(description),
            TooltipSemanticCategory.UnitTag);
    }

    /// <summary>
    /// 캐릭터에 부착된 모든 활성 UnitTag의 툴팁 데이터를 지정 리스트에 순서대로 추가합니다.
    /// </summary>
    public static void AppendUnitTagTooltips(Character character, List<TooltipData> tooltips)
    {
        if (character == null || tooltips == null)
        {
            return;
        }

        IReadOnlyList<UnitTag> tags = character.AttachedUnitTags;
        if (tags == null || tags.Count == 0)
        {
            return;
        }

        for (int i = 0; i < tags.Count; i++)
        {
            TooltipData data = BuildUnitTagTooltipData(tags[i]);
            if (!string.IsNullOrEmpty(data.header) || !string.IsNullOrEmpty(data.body))
            {
                tooltips.Add(data);
            }
        }
    }

    public void ShowTooltip(
        string title,
        string content,
        RectTransform targetRect = null,
        TooltipPlacementMode placementMode = TooltipPlacementMode.AutoQuadrant,
        TooltipSemanticCategory primaryCategory = TooltipSemanticCategory.Default,
        IReadOnlyList<TooltipData> extraTooltips = null)
    {
        // 1. 본문의 [type.id] 키워드를 유저용 강조 텍스트로 치환
        string displayTitle = ReplaceKeywordsForDisplay(title);
        string displayContent = ReplaceKeywordsForDisplay(content);

        List<TooltipData> tooltips = new List<TooltipData> { new TooltipData(displayTitle, displayContent, primaryCategory) };
        
        // 2. 원본 본문(content) 스캔 후 추가 키워드 검출
        AppendKeywordTooltips(content, tooltips);

        // 3. 유닛 태그 등 호출부가 전달한 추가 툴팁 스택 병합
        if (extraTooltips != null)
        {
            for (int i = 0; i < extraTooltips.Count; i++)
            {
                tooltips.Add(extraTooltips[i]);
            }
        }

        ShowTooltips(tooltips, targetRect, placementMode);
    }

    /// <summary>
    /// 카드 UI 등 이미 제목과 본문이 표시된 대상에서 키워드([cardtag.*], [effect.*] 등) 서브 툴팁만 추출해 표시합니다.
    /// </summary>
    public void ShowKeywordTooltips(
        string content,
        RectTransform targetRect = null,
        TooltipPlacementMode placementMode = TooltipPlacementMode.AutoQuadrant)
    {
        if (string.IsNullOrEmpty(content))
        {
            HideTooltip();
            return;
        }

        List<TooltipData> tooltips = new List<TooltipData>();
        AppendKeywordTooltips(content, tooltips);
        if (tooltips.Count == 0)
        {
            HideTooltip();
            return;
        }

        ShowTooltips(tooltips, targetRect, placementMode);
    }

    /// <summary>
    /// 카드 호버 전용 툴팁 스택을 표시합니다.
    /// 카드의 사거리·범위 전용 박스(TooltipSemanticCategory.RangeArea)를 항상 최상단에 배치하고,
    /// 그 아래로 설명 본문에서 추출한 키워드·상태이상 서브 툴팁을 순서대로 표시합니다.
    /// </summary>
    public void ShowCardTooltips(
        CardData cardData,
        string rawDescription,
        IReadOnlyList<EffectArea> effectAreaOverride = null,
        bool? isUnplayableOverride = null,
        RectTransform targetRect = null,
        TooltipPlacementMode placementMode = TooltipPlacementMode.AutoQuadrant,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null,
        int? targetCountOverride = null)
    {
        List<TooltipData> tooltips = new List<TooltipData>();

        if (CardRangeSummaryFormatter.TryFormat(
            cardData,
            out string rangeHeader,
            out string rangeBody,
            effectAreaOverride,
            isUnplayableOverride,
            minDistanceOverride,
            maxDistanceOverride,
            targetCountOverride))
        {
            tooltips.Add(new TooltipData(rangeHeader, rangeBody, TooltipSemanticCategory.RangeArea));
        }

        if (!string.IsNullOrEmpty(rawDescription))
        {
            AppendKeywordTooltips(rawDescription, tooltips);
        }

        if (tooltips.Count == 0)
        {
            HideTooltip();
            return;
        }

        ShowTooltips(tooltips, targetRect, placementMode);
    }

    private void AppendKeywordTooltips(string content, List<TooltipData> tooltips)
    {
        if (string.IsNullOrEmpty(content) || tooltips == null) return;

        MatchCollection matches = KeywordRegex.Matches(content);
        HashSet<string> scannedKeywords = new HashSet<string>();

        foreach (Match match in matches)
        {
            string type = match.Groups[1].Value;
            string id = match.Groups[2].Value;
            string valueStr = match.Groups[3].Success ? match.Groups[3].Value : string.Empty;

            string uniqueKey = $"{type}.{id}".ToLower();
            if (!scannedKeywords.Add(uniqueKey)) continue; // 중복 추가 방지

            string subTitle = string.Empty;
            string subDescription = string.Empty;

            switch (type.ToLower())
            {
                case "effect":
                    if (ModLoader.Instance != null && ModLoader.Instance.EffectDatabase != null)
                    {
                        if (ModLoader.Instance.EffectDatabase.TryGetValue(id, out EffectData effectData))
                        {
                            subTitle = effectData.displayName;
                            subDescription = FormatEffectTooltipDescription(effectData.description, valueStr);
                        }
                    }
                    break;

                case "card":
                    if (ModLoader.Instance != null && ModLoader.Instance.CardDatabase != null)
                    {
                        if (ModLoader.Instance.CardDatabase.TryGetValue(id, out CardData cardData))
                        {
                            subTitle = cardData.cardName;
                            subDescription = ModObjectFactory.GetCardDescription(cardData);
                        }
                    }
                    break;

                case "relic":
                    if (ModLoader.Instance != null && ModLoader.Instance.RelicDatabase != null)
                    {
                        if (ModLoader.Instance.RelicDatabase.TryGetValue(id, out RelicData relicData))
                        {
                            subTitle = relicData.relicName;
                            subDescription = relicData.description ?? string.Empty;
                        }
                    }
                    break;

                case "cardtag":
                    if (LuaManager.Instance != null)
                    {
                        LuaTable proto = LuaManager.Instance.GetCardTagPrototype(id);
                        if (proto != null)
                        {
                            var getDisplayName = proto.Get<System.Func<LuaTable, string>>("GetDisplayName");
                            var getDescription = proto.Get<System.Func<LuaTable, string>>("GetDescription");

                            string dispName = getDisplayName?.Invoke(proto);
                            string descText = getDescription?.Invoke(proto);

                            subTitle = !string.IsNullOrEmpty(dispName) ? dispName : id;
                            subDescription = descText ?? string.Empty;
                        }
                    }
                    break;

                case "unittag":
                    {
                        string fallbackName = id;
                        string fallbackDesc = string.Empty;
                        if (LuaManager.Instance != null && LuaManager.IsLuaEnvValid)
                        {
                            LuaTable proto = LuaManager.Instance.GetUnitTagPrototype(id);
                            if (proto != null)
                            {
                                var getDisplayName = proto.Get<System.Func<LuaTable, string>>("GetDisplayName");
                                var getDescription = proto.Get<System.Func<LuaTable, string>>("GetDescription");

                                string dispName = getDisplayName?.Invoke(proto);
                                string descText = getDescription?.Invoke(proto);

                                if (!string.IsNullOrEmpty(dispName))
                                {
                                    fallbackName = dispName;
                                }
                                if (!string.IsNullOrEmpty(descText))
                                {
                                    fallbackDesc = descText;
                                }
                            }
                        }

                        subTitle = LocalizationManager.GetOrDefault($"unitTag.{id}.name", fallbackName);
                        subDescription = LocalizationManager.GetOrDefault($"unitTag.{id}.desc", fallbackDesc);
                    }
                    break;

                case "keyword":
                    if (ModLoader.Instance != null && ModLoader.Instance.KeywordDatabase != null)
                    {
                        if (ModLoader.Instance.KeywordDatabase.TryGetValue(id, out KeywordData keywordData))
                        {
                            subTitle = keywordData.LocalizedName;
                            subDescription = keywordData.LocalizedDescription;
                        }
                    }
                    break;
            }

            if (!string.IsNullOrEmpty(subTitle))
            {
                // 서브 툴팁 본문에 포함된 키워드도 렌더링 치환 적용
                string finalSubTitle = ReplaceKeywordsForDisplay(subTitle);
                string finalSubDescription = ReplaceKeywordsForDisplay(subDescription);
                TooltipSemanticCategory subCategory = ResolveKeywordCategory(type, id);
                tooltips.Add(new TooltipData(finalSubTitle, finalSubDescription, subCategory));
            }
        }
    }

    private static string FormatEffectTooltipDescription(string rawDescription, string valueStr)
    {
        if (string.IsNullOrEmpty(rawDescription))
        {
            return string.Empty;
        }

        string result = rawDescription;
        if (!string.IsNullOrEmpty(valueStr))
        {
            result = Regex.Replace(result, @"\{stacks?\}", valueStr, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\{values?\}", valueStr, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\{amt\}", valueStr, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\{damage\}", valueStr, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\{duration\}", valueStr, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\{bonus\}", valueStr, RegexOptions.IgnoreCase);
        }

        if (result.IndexOf('{') >= 0)
        {
            result = UnresolvedParenPlaceholderRegex.Replace(result, string.Empty);
            result = UnresolvedCurrentStackSentenceRegex.Replace(result, string.Empty);
            result = UnresolvedPlaceholderRegex.Replace(result, "중첩 수");
        }

        return result.Trim();
    }

    public void ShowTooltips(
        List<TooltipData> tooltips,
        RectTransform targetRect = null,
        TooltipPlacementMode placementMode = TooltipPlacementMode.AutoQuadrant)
    {
        _cachedTooltips.Clear();
        if (tooltips != null)
        {
            for (int i = 0; i < tooltips.Count; i++)
            {
                TooltipData data = tooltips[i];
                if (!string.IsNullOrEmpty(data.header) || !string.IsNullOrEmpty(data.body))
                {
                    _cachedTooltips.Add(data);
                }
            }
        }

        if (_cachedTooltips.Count == 0)
        {
            HideTooltip();
            return;
        }

        currentTargetRect = targetRect;
        _currentPlacementMode = placementMode;
        _hasLockedQuadrant = false;
        _hasActiveTooltipRequest = true;

        RenderCurrentTooltipState();
    }

    private void RenderCurrentTooltipState()
    {
        if (!_hasActiveTooltipRequest || _cachedTooltips.Count == 0)
        {
            HideTooltip();
            return;
        }

        gameObject.SetActive(true);
        // 팝업 UI가 SetAsLastSibling()으로 최상단에 올라와도 툴팁 컨테이너가 항상 맨 앞에 렌더링되도록 보장
        transform.SetAsLastSibling();
        EnsureInitialized();
        ClearCurrentPanels();

        if (_isTooltipEnabled)
        {
            for (int i = 0; i < _cachedTooltips.Count; i++)
            {
                TooltipData data = _cachedTooltips[i];
                TooltipPanel panel = GetOrCreatePanel();
                if (panel != null)
                {
                    panel.Setup(data.header, data.body, data.category, ResolveStyleModeForCategory(data.category));
                    panel.transform.SetAsLastSibling();
                    panel.gameObject.SetActive(true);
                    activePanels.Add(panel);
                }
            }

            // 가장 아래쪽 툴팁 박스에만 [T] 툴팁 숨기기 안내 캡션 표시
            for (int i = 0; i < activePanels.Count; i++)
            {
                activePanels[i].SetHintCaptionVisible(i == activePanels.Count - 1, "[T] 툴팁 숨기기");
            }
        }
        else
        {
            TooltipPanel compactPanel = GetOrCreatePanel();
            if (compactPanel != null)
            {
                compactPanel.SetupCompactHint("[T] 툴팁 보기");
                compactPanel.transform.SetAsLastSibling();
                compactPanel.gameObject.SetActive(true);
                activePanels.Add(compactPanel);
            }
        }

        _pendingStateRefresh = false;
        _isRenderingTooltip = true;
        try
        {
            // 레이아웃 즉시 계산 및 위치 지정 (중첩 리빌드 루프 중에는 ForceUpdateCanvases 생략)
            if (!CanvasUpdateRegistry.IsRebuildingLayout() && !CanvasUpdateRegistry.IsRebuildingGraphics())
            {
                Canvas.ForceUpdateCanvases();
            }
            for (int i = 0; i < activePanels.Count; i++)
            {
                if (activePanels[i] != null)
                {
                    RectTransform panelRect = activePanels[i].transform as RectTransform;
                    if (panelRect != null)
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
                    }
                }
            }
            if (rectTransform != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
            }
            if (!_hasLockedQuadrant)
            {
                LockQuadrantDirection();
            }
            UpdatePosition();
        }
        finally
        {
            _isRenderingTooltip = false;
        }

        if (_pendingStateRefresh && !CanvasUpdateRegistry.IsRebuildingLayout() && !CanvasUpdateRegistry.IsRebuildingGraphics())
        {
            _pendingStateRefresh = false;
            if (_hasActiveTooltipRequest)
            {
                RenderCurrentTooltipState();
            }
            else if (!_isTooltipEnabled && gameObject.activeSelf)
            {
                HideTooltip();
            }
        }
    }

    public void HideTooltip()
    {
        _cachedTooltips.Clear();
        _hasActiveTooltipRequest = false;
        ClearCurrentPanels();
        currentTargetRect = null;
        _cachedTargetCanvasSource = null;
        _cachedTargetCanvas = null;
        _currentPlacementMode = TooltipPlacementMode.AutoQuadrant;
        _hasLockedQuadrant = false;
        gameObject.SetActive(false);
    }

    private void ClearCurrentPanels()
    {
        foreach (var panel in activePanels)
        {
            panel.gameObject.SetActive(false);
            panelPool.Add(panel);
        }
        activePanels.Clear();
    }

    private TooltipPanel GetOrCreatePanel()
    {
        if (panelTemplatePrefab == null) return null;

        if (panelPool.Count > 0)
        {
            TooltipPanel panel = panelPool[panelPool.Count - 1];
            panelPool.RemoveAt(panelPool.Count - 1);
            return panel;
        }

        TooltipPanel inst = Instantiate(panelTemplatePrefab, transform, false);
        return inst;
    }

    private void LateUpdate()
    {
        // 타깃 RectTransform 트윈(LitMotion 등) 갱신 이후 같은 프레임의 최종 코너 경계를 추적하기 위해 LateUpdate에서 위치 갱신
        if (gameObject.activeSelf)
        {
            UpdatePosition();
        }
    }

    /// <summary>
    /// 대상 RectTransform이 속한 루트 캔버스의 이벤트 카메라를 반환합니다.
    /// </summary>
    private Camera ResolveCanvasEventCamera(RectTransform target)
    {
        if (target == null) return null;

        if (_cachedTargetCanvasSource != target || _cachedTargetCanvas == null)
        {
            _cachedTargetCanvasSource = target;
            _cachedTargetCanvas = target.GetComponentInParent<Canvas>();
        }

        return ResolveCanvasEventCamera(_cachedTargetCanvas);
    }

    /// <summary>
    /// 캔버스 컴포넌트 자체에서 루트 캔버스 이벤트 카메라를 반환합니다.
    /// </summary>
    private Camera ResolveCanvasEventCamera(Canvas targetCanvas)
    {
        if (targetCanvas == null) return null;

        Canvas rootCanvas = targetCanvas.rootCanvas != null ? targetCanvas.rootCanvas : targetCanvas;
        if (rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay) return null;

        if (rootCanvas.worldCamera != null)
        {
            return rootCanvas.worldCamera;
        }

        if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
        {
            _cachedMainCamera = Camera.main;
        }
        return _cachedMainCamera;
    }

    private bool TryGetParentCanvasRect(out RectTransform canvasRect)
    {
        canvasRect = null;
        if (parentCanvas == null) return false;

        if (parentCanvasRect == null)
        {
            parentCanvasRect = parentCanvas.GetComponent<RectTransform>();
        }

        canvasRect = parentCanvasRect;
        return canvasRect != null;
    }

    private static float ClampWithGuard(float value, float min, float max)
    {
        return Mathf.Clamp(value, min, Mathf.Max(min, max));
    }

    /// <summary>
    /// currentTargetRect의 월드 4개 코너를 툴팁 부모 캔버스 로컬 좌표계의 바운딩 박스로 변환합니다.
    /// </summary>
    private bool TryGetTargetCanvasBounds(
        RectTransform canvasRect,
        Camera parentEventCamera,
        out float minX,
        out float maxX,
        out float minY,
        out float maxY,
        out Vector2 center)
    {
        minX = 0f;
        maxX = 0f;
        minY = 0f;
        maxY = 0f;
        center = Vector2.zero;

        if (currentTargetRect == null || canvasRect == null)
        {
            return false;
        }

        currentTargetRect.GetWorldCorners(cornersCache);
        Camera targetCam = ResolveCanvasEventCamera(currentTargetRect);

        float localMinX = float.MaxValue;
        float localMaxX = float.MinValue;
        float localMinY = float.MaxValue;
        float localMaxY = float.MinValue;
        bool hasValidCorner = false;

        for (int i = 0; i < 4; i++)
        {
            Vector2 screenPt = RectTransformUtility.WorldToScreenPoint(targetCam, cornersCache[i]);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPt, parentEventCamera, out Vector2 localPt))
            {
                if (localPt.x < localMinX) localMinX = localPt.x;
                if (localPt.x > localMaxX) localMaxX = localPt.x;
                if (localPt.y < localMinY) localMinY = localPt.y;
                if (localPt.y > localMaxY) localMaxY = localPt.y;
                hasValidCorner = true;
            }
        }

        if (!hasValidCorner)
        {
            return false;
        }

        minX = localMinX;
        maxX = localMaxX;
        minY = localMinY;
        maxY = localMaxY;
        center = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
        return true;
    }

    private Vector2 GetMouseCanvasLocalPosition(RectTransform canvasRect, Camera parentEventCamera)
    {
        Vector2 mousePos = Vector2.zero;
        if (Mouse.current != null)
        {
            mousePos = Mouse.current.position.ReadValue();
        }
#if ENABLE_LEGACY_INPUT_MANAGER
        else
        {
            mousePos = Input.mousePosition;
        }
#endif

        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, mousePos, parentEventCamera, out Vector2 canvasMousePos);
        return canvasMousePos;
    }

    /// <summary>
    /// 툴팁 표시 시점의 타깃(또는 마우스) 위치와 화면 중심을 비교해 화면 가운데 방향으로 펼쳐지는 사분면 피벗을 잠급니다.
    /// </summary>
    private void LockQuadrantDirection()
    {
        if (!TryGetParentCanvasRect(out RectTransform canvasRect)) return;

        Camera parentEventCamera = ResolveCanvasEventCamera(parentCanvas);
        Vector2 canvasCenter = canvasRect.rect.center;

        Vector2 refPos;
        if (currentTargetRect != null &&
            TryGetTargetCanvasBounds(canvasRect, parentEventCamera, out _, out _, out _, out _, out Vector2 targetCenter))
        {
            refPos = targetCenter;
        }
        else
        {
            refPos = GetMouseCanvasLocalPosition(canvasRect, parentEventCamera);
        }

        _lockedPivotX = refPos.x <= canvasCenter.x ? 0f : 1f;
        if (_currentPlacementMode == TooltipPlacementMode.HorizontalInward)
        {
            _lockedPivotY = 1f;
        }
        else
        {
            _lockedPivotY = refPos.y >= canvasCenter.y ? 1f : 0f;
        }
        _hasLockedQuadrant = true;
    }

    private void UpdatePosition()
    {
        if (currentTargetRect != null && !currentTargetRect.gameObject.activeInHierarchy)
        {
            HideTooltip();
            return;
        }

        if (rectTransform == null || !TryGetParentCanvasRect(out RectTransform canvasRect)) return;

        if (!_hasLockedQuadrant)
        {
            LockQuadrantDirection();
        }

        // 1. 캔버스 로컬 좌표계 기준 화면 경계 획득
        float minScreenX = canvasRect.rect.xMin;
        float maxScreenX = canvasRect.rect.xMax;
        float minScreenY = canvasRect.rect.yMin;
        float maxScreenY = canvasRect.rect.yMax;
        float screenHeight = canvasRect.rect.height;

        // 2. 전체 툴팁 뭉치의 스케일 보정 및 크기 획득
        float H = rectTransform.rect.height;
        float W = rectTransform.rect.width;

        float maxAvailableHeight = screenHeight - (padding * 2f);
        if (maxAvailableHeight > 0f && H > maxAvailableHeight)
        {
            float scaleFactor = maxAvailableHeight / H;
            transform.localScale = Vector3.one * scaleFactor;
            H = maxAvailableHeight;
            W *= scaleFactor;
        }
        else
        {
            transform.localScale = Vector3.one;
        }

        Camera parentEventCamera = ResolveCanvasEventCamera(parentCanvas);
        float pivotX = _lockedPivotX;
        float pivotY = _lockedPivotY;
        float finalX;
        float finalY;

        if (currentTargetRect != null &&
            TryGetTargetCanvasBounds(canvasRect, parentEventCamera, out float targetMinX, out float targetMaxX, out float targetMinY, out float targetMaxY, out _))
        {
            float offsetX = Mathf.Max(8f, Mathf.Abs(targetOffset.x));
            float offsetY = targetOffset.y;

            if (_currentPlacementMode == TooltipPlacementMode.HorizontalInward)
            {
                // 좌측 패널은 오른쪽으로(pivotX=0), 우측 패널은 왼쪽으로(pivotX=1) 화면 중앙 방향을 유지하고 상단 정렬
                finalX = pivotX == 0f ? targetMaxX + offsetX : targetMinX - offsetX;
                pivotY = 1f;
                finalY = targetMaxY;
            }
            else
            {
                // 분기 A: currentTargetRect 모서리 고정 배치 (화면 중앙 방향 우선, 경계 초과 시 공간 확인 후 반전)
                if (pivotX == 0f)
                {
                    finalX = targetMaxX + offsetX;
                    if (finalX + W > maxScreenX - padding && targetMinX - offsetX - W >= minScreenX + padding)
                    {
                        pivotX = 1f;
                        finalX = targetMinX - offsetX;
                    }
                }
                else
                {
                    finalX = targetMinX - offsetX;
                    if (finalX - W < minScreenX + padding && targetMaxX + offsetX + W <= maxScreenX - padding)
                    {
                        pivotX = 0f;
                        finalX = targetMaxX + offsetX;
                    }
                }

                if (pivotY == 1f)
                {
                    finalY = targetMaxY - offsetY;
                    if (finalY - H < minScreenY + padding)
                    {
                        pivotY = 0f;
                        finalY = targetMinY + offsetY;
                    }
                }
                else
                {
                    finalY = targetMinY + offsetY;
                    if (finalY + H > maxScreenY - padding)
                    {
                        pivotY = 1f;
                        finalY = targetMaxY - offsetY;
                    }
                }
            }
        }
        else
        {
            // 분기 B: 마우스 커서 폴백 배치 (잠긴 사분면 우선 배치 후 경계 초과 시 반전)
            Vector2 canvasMousePos = GetMouseCanvasLocalPosition(canvasRect, parentEventCamera);
            float mx = Mathf.Abs(mouseOffset.x);
            float my = Mathf.Abs(mouseOffset.y);

            if (pivotX == 0f)
            {
                finalX = canvasMousePos.x + mx;
                if (finalX + W > maxScreenX - padding)
                {
                    pivotX = 1f;
                    finalX = canvasMousePos.x - mx;
                }
            }
            else
            {
                finalX = canvasMousePos.x - mx;
                if (finalX - W < minScreenX + padding)
                {
                    pivotX = 0f;
                    finalX = canvasMousePos.x + mx;
                }
            }

            if (pivotY == 1f)
            {
                finalY = canvasMousePos.y - my;
                if (finalY - H < minScreenY + padding)
                {
                    pivotY = 0f;
                    finalY = canvasMousePos.y + my;
                }
            }
            else
            {
                finalY = canvasMousePos.y + my;
                if (finalY + H > maxScreenY - padding)
                {
                    pivotY = 1f;
                    finalY = canvasMousePos.y - my;
                }
            }
        }

        // 3. X/Y축 최종 화면 밖 이탈 Clamping 방어 (min > max 역전 방어 가드 포함)
        finalX = pivotX == 0f
            ? ClampWithGuard(finalX, minScreenX + padding, maxScreenX - padding - W)
            : ClampWithGuard(finalX, minScreenX + padding + W, maxScreenX - padding);

        finalY = pivotY == 1f
            ? ClampWithGuard(finalY, minScreenY + padding + H, maxScreenY - padding)
            : ClampWithGuard(finalY, minScreenY + padding, maxScreenY - padding - H);

        // 4. 위치 및 피벗 적용
        rectTransform.pivot = new Vector2(pivotX, pivotY);
        rectTransform.anchoredPosition = new Vector2(finalX, finalY);
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
        }
    }
}
