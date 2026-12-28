using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 캐릭터의 버프/디버프/중립(이펙트) 및 유닛 태그 요약을 월드 공간에 렌더링하고 위치를 추적하는 독립 View 컴포넌트입니다.
/// 컴팩트 모드(useDotMode = true)에서는 툴팁 없는 소형 사각 테두리 방향 기호(▲/▼/-) 아이콘만 풀링하여 표시합니다.
/// </summary>
public class CharacterEffectListUI : MonoBehaviour, IWorldFollowUI, IWorldUIPoolable
{
    public enum EffectSummarySymbolKind
    {
        Buff = 0,
        Debuff = 1,
        Neutral = 2
    }

    private sealed class DotEntry
    {
        public Effect effect;
        public UnitTag unitTag;
        public GameObject go;
        public RectTransform rect;
        public Image image;
    }

    private const int SymbolTextureSize = 32;
    private const float SymbolBorderThickness = 3f;
    private const int SymbolSupersampleCount = 4;
    private const int MaxPooledItems = 24;
    private const int MaxPooledDots = 24;
    private static readonly Color SymbolInteriorColor = new Color(0.14f, 0.14f, 0.16f, 0.94f);

    [Header("Target & Position Settings")]
    [SerializeField] private Transform targetTransform;
    [SerializeField] private Vector3 worldOffset = UIConstants.DEFAULT_EFFECT_LIST_OFFSET;
    [SerializeField] private bool useBillboard = true;

    [Header("Buff/Debuff Container")]
    [SerializeField] private Transform effectContainer;
    [SerializeField] private CharacterEffectItemUI effectItemPrefab;

    [Header("Compact Symbol Mode (사각 테두리 방향 기호)")]
    [SerializeField] private bool useDotMode = true;
    [SerializeField] private float dotSize = 7f;
    [SerializeField] private Color buffDotColor = new Color(0.24f, 0.78f, 1f, 1f);
    [SerializeField] private Color debuffDotColor = new Color(0.95f, 0.28f, 0.30f, 1f);
    [SerializeField] private Color neutralDotColor = new Color(0.80f, 0.84f, 0.88f, 1f);
    [SerializeField] private Sprite buffSymbolSprite;
    [SerializeField] private Sprite debuffSymbolSprite;
    [SerializeField] private Sprite neutralSymbolSprite;
    [SerializeField] private Sprite dotSprite;
    [SerializeField] private Image effectDotPrefab;

    private readonly List<CharacterEffectItemUI> activeEffectItems = new List<CharacterEffectItemUI>();
    private readonly List<CharacterEffectItemUI> activeUnitTagItems = new List<CharacterEffectItemUI>();
    private readonly List<CharacterEffectItemUI> pooledEffectItems = new List<CharacterEffectItemUI>();
    private readonly List<DotEntry> activeDotEntries = new List<DotEntry>();
    private readonly List<DotEntry> activeUnitTagDotEntries = new List<DotEntry>();
    private readonly List<DotEntry> pooledDotEntries = new List<DotEntry>();
    private static readonly Sprite[] _fallbackSymbolSprites = new Sprite[3];
    private Camera cachedCamera;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        ReleaseFallbackSymbolSprites();
        Application.quitting -= ReleaseFallbackSymbolSprites;
        Application.quitting += ReleaseFallbackSymbolSprites;
    }

    /// <summary>
    /// 정적 캐싱된 사각 테두리 방향 기호 스프라이트 및 텍스처를 모두 해제합니다.
    /// </summary>
    public static void ReleaseFallbackSymbolSprites()
    {
        for (int i = 0; i < _fallbackSymbolSprites.Length; i++)
        {
            Sprite sprite = _fallbackSymbolSprites[i];
            if (sprite != null)
            {
                Texture2D tex = sprite.texture;
                if (Application.isPlaying)
                {
                    Destroy(sprite);
                    if (tex != null) Destroy(tex);
                }
                else
                {
                    DestroyImmediate(sprite);
                    if (tex != null) DestroyImmediate(tex);
                }
                _fallbackSymbolSprites[i] = null;
            }
        }
    }

    public Transform TargetTransform => targetTransform;
    public bool UseDotMode => useDotMode;
    public int ActiveEffectCount => useDotMode ? activeDotEntries.Count : activeEffectItems.Count;
    public int ActiveUnitTagCount => useDotMode ? activeUnitTagDotEntries.Count : activeUnitTagItems.Count;
    public IReadOnlyList<CharacterEffectItemUI> ActiveUnitTagItems => activeUnitTagItems;

    public Vector3 WorldOffset
    {
        get => worldOffset;
        set => worldOffset = value;
    }

    public Transform EffectContainer
    {
        get => effectContainer;
        set => effectContainer = value;
    }

    public CharacterEffectItemUI EffectItemPrefab
    {
        get => effectItemPrefab;
        set => effectItemPrefab = value;
    }

    private void Awake()
    {
        cachedCamera = Camera.main;
        if (effectContainer == null)
        {
            effectContainer = transform;
        }
    }

    /// <summary>
    /// 이펙트 목록 UI가 추적할 타깃 트랜스폼 및 오프셋을 설정합니다.
    /// </summary>
    public void SetTarget(Transform target, Vector3? offset = null)
    {
        targetTransform = target;
        if (offset.HasValue)
        {
            worldOffset = offset.Value;
        }

        UpdatePosition();
    }

    /// <summary>
    /// 새로운 이펙트 항목(점 또는 아이콘)을 컨테이너에 추가합니다.
    /// </summary>
    public void AddEffect(Effect effect)
    {
        if (effect == null) return;
        if (effectContainer == null)
        {
            effectContainer = transform;
        }

        if (useDotMode)
        {
            EffectSummarySymbolKind kind = ResolveSymbolKind(effect);
            Color color = ResolveDotColor(kind);

            DotEntry existingDot = FindDotEntry(effect);
            if (existingDot != null)
            {
                ApplyDotVisual(existingDot, kind, color);
                return;
            }

            DotEntry entry = AcquireDotEntry();
            if (entry == null) return;
            entry.effect = effect;
            ApplyDotVisual(entry, kind, color);
            activeDotEntries.Add(entry);
            return;
        }

        // 이미 존재하는 경우 리프레시
        CharacterEffectItemUI existing = FindLegacyItem(effect);
        if (existing != null)
        {
            existing.Refresh();
            return;
        }

        CharacterEffectItemUI itemUI = AcquireEffectItem();
        if (itemUI == null) return;

        itemUI.Setup(effect);
        activeEffectItems.Add(itemUI);
    }

    /// <summary>
    /// 스택이나 지속시간이 갱신된 이펙트의 UI를 업데이트합니다.
    /// </summary>
    public void UpdateEffect(Effect effect)
    {
        if (effect == null) return;

        if (useDotMode)
        {
            DotEntry dot = FindDotEntry(effect);
            if (dot != null)
            {
                EffectSummarySymbolKind kind = ResolveSymbolKind(effect);
                ApplyDotVisual(dot, kind, ResolveDotColor(kind));
            }
            else
            {
                AddEffect(effect);
            }
            return;
        }

        CharacterEffectItemUI item = FindLegacyItem(effect);
        if (item != null)
        {
            item.Refresh();
        }
        else
        {
            AddEffect(effect);
        }
    }

    /// <summary>
    /// 만료/제거된 이펙트의 UI를 제거합니다.
    /// </summary>
    public void RemoveEffect(Effect effect)
    {
        if (effect == null) return;

        if (useDotMode)
        {
            for (int i = activeDotEntries.Count - 1; i >= 0; i--)
            {
                DotEntry entry = activeDotEntries[i];
                if (entry != null && entry.effect == effect)
                {
                    activeDotEntries.RemoveAt(i);
                    ReleaseDotEntry(entry);
                    return;
                }
            }
            return;
        }

        for (int i = activeEffectItems.Count - 1; i >= 0; i--)
        {
            CharacterEffectItemUI item = activeEffectItems[i];
            if (item != null && item.TargetEffect == effect)
            {
                activeEffectItems.RemoveAt(i);
                ReleaseEffectItem(item);
                return;
            }
        }
    }

    /// <summary>
    /// 지속시간이 실제 변동된 특정 이펙트 아이콘의 쿨다운 링만 갱신합니다. (도트 모드에서는 즉시 반환하여 0 할당)
    /// </summary>
    public void RefreshEffectDuration(Effect effect)
    {
        if (useDotMode || effect == null) return;

        CharacterEffectItemUI item = FindLegacyItem(effect);
        if (item != null)
        {
            item.RefreshCooldownGauge();
        }
    }

    /// <summary>
    /// 캐릭터에 부착된 활성 유닛 태그(UnitTag) 목록을 현재 UI에 동기화합니다.
    /// 도트 모드에서는 UnitTag 시맨틱 컬러 비차단 도트로, 아이콘 모드에서는 TooltipTrigger가 포함된 항목으로 표시합니다.
    /// </summary>
    public void SyncUnitTags(IReadOnlyList<UnitTag> unitTags)
    {
        ClearUnitTags();
        if (unitTags == null) return;

        for (int i = 0; i < unitTags.Count; i++)
        {
            if (unitTags[i] != null)
            {
                AddUnitTag(unitTags[i]);
            }
        }
    }

    /// <summary>
    /// 유닛 태그(UnitTag) 항목(도트 또는 아이콘)을 컨테이너에 추가합니다.
    /// </summary>
    public void AddUnitTag(UnitTag unitTag)
    {
        if (unitTag == null) return;
        if (effectContainer == null)
        {
            effectContainer = transform;
        }

        Color tagColor = UIStyleTokens.GetTooltipCategoryColor(TooltipSemanticCategory.UnitTag);

        if (useDotMode)
        {
            for (int i = 0; i < activeUnitTagDotEntries.Count; i++)
            {
                DotEntry existing = activeUnitTagDotEntries[i];
                if (existing != null && existing.unitTag == unitTag)
                {
                    ApplyDotVisual(existing, EffectSummarySymbolKind.Neutral, tagColor);
                    return;
                }
            }

            DotEntry entry = AcquireDotEntry();
            if (entry == null) return;
            entry.unitTag = unitTag;
            ApplyDotVisual(entry, EffectSummarySymbolKind.Neutral, tagColor);
            activeUnitTagDotEntries.Add(entry);
            return;
        }

        for (int i = 0; i < activeUnitTagItems.Count; i++)
        {
            CharacterEffectItemUI existingItem = activeUnitTagItems[i];
            if (existingItem != null && existingItem.TargetUnitTag == unitTag)
            {
                existingItem.SetupUnitTag(unitTag);
                return;
            }
        }

        CharacterEffectItemUI itemUI = AcquireEffectItem();
        if (itemUI == null) return;

        itemUI.SetupUnitTag(unitTag);
        activeUnitTagItems.Add(itemUI);
    }

    /// <summary>
    /// 제거된 유닛 태그(UnitTag) UI 항목을 제거합니다.
    /// </summary>
    public void RemoveUnitTag(UnitTag unitTag)
    {
        if (unitTag == null) return;

        if (useDotMode)
        {
            for (int i = activeUnitTagDotEntries.Count - 1; i >= 0; i--)
            {
                DotEntry entry = activeUnitTagDotEntries[i];
                if (entry != null && entry.unitTag == unitTag)
                {
                    activeUnitTagDotEntries.RemoveAt(i);
                    ReleaseDotEntry(entry);
                    return;
                }
            }
            return;
        }

        for (int i = activeUnitTagItems.Count - 1; i >= 0; i--)
        {
            CharacterEffectItemUI item = activeUnitTagItems[i];
            if (item != null && item.TargetUnitTag == unitTag)
            {
                activeUnitTagItems.RemoveAt(i);
                ReleaseEffectItem(item);
                return;
            }
        }
    }

    /// <summary>
    /// 모든 유닛 태그 UI 항목을 즉시 제거합니다.
    /// </summary>
    public void ClearUnitTags()
    {
        for (int i = activeUnitTagDotEntries.Count - 1; i >= 0; i--)
        {
            ReleaseDotEntry(activeUnitTagDotEntries[i]);
        }
        activeUnitTagDotEntries.Clear();

        for (int i = activeUnitTagItems.Count - 1; i >= 0; i--)
        {
            ReleaseEffectItem(activeUnitTagItems[i]);
        }
        activeUnitTagItems.Clear();
    }

    private CharacterEffectItemUI AcquireEffectItem()
    {
        for (int i = pooledEffectItems.Count - 1; i >= 0; i--)
        {
            CharacterEffectItemUI pooled = pooledEffectItems[i];
            pooledEffectItems.RemoveAt(i);
            if (pooled != null && pooled.gameObject != null)
            {
                pooled.transform.SetParent(effectContainer, false);
                pooled.transform.SetAsLastSibling();
                WorldUIRenderController.SetLayerRecursively(pooled.gameObject, gameObject.layer);
                pooled.gameObject.SetActive(true);
                return pooled;
            }
        }

        CharacterEffectItemUI created = InstantiateEffectItem();
        if (created != null && created.gameObject != null)
        {
            WorldUIRenderController.SetLayerRecursively(created.gameObject, gameObject.layer);
        }
        return created;
    }

    private void ReleaseEffectItem(CharacterEffectItemUI item)
    {
        if (item == null) return;

        item.ResetForPool();

        GameObject go = item.gameObject;
        if (go == null) return;

        if (pooledEffectItems.Count >= MaxPooledItems)
        {
            if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
            return;
        }

        go.SetActive(false);
        pooledEffectItems.Add(item);
    }

    private CharacterEffectItemUI InstantiateEffectItem()
    {
        GameObject prefabToInstantiate = null;

        if (effectItemPrefab != null)
        {
            prefabToInstantiate = effectItemPrefab.gameObject;
        }
        else if (AssetCacheManager.instance != null && AssetCacheManager.instance.TryGetUI(UIConstants.PREFAB_CHARACTER_EFFECT_ITEM, out GameObject cachedPrefab))
        {
            prefabToInstantiate = cachedPrefab;
        }

        if (prefabToInstantiate == null)
        {
            Debug.LogError($"[CharacterEffectListUI] 필수 프리팹({UIConstants.PREFAB_CHARACTER_EFFECT_ITEM})을 찾을 수 없습니다.");
            return null;
        }

        GameObject uiGo = Instantiate(prefabToInstantiate, effectContainer);
        CharacterEffectItemUI itemUI = uiGo.GetComponent<CharacterEffectItemUI>();
        if (itemUI == null)
        {
            Debug.LogError($"[CharacterEffectListUI] 프리팹({prefabToInstantiate.name})에 필수 CharacterEffectItemUI 컴포넌트가 누락되었습니다.", uiGo);
            if (Application.isPlaying) Destroy(uiGo); else DestroyImmediate(uiGo);
            return null;
        }

        return itemUI;
    }

    /// <summary>
    /// 모든 이펙트 및 유닛 태그 UI를 즉시 제거하고 비웁니다.
    /// </summary>
    public void ClearAll()
    {
        for (int i = activeDotEntries.Count - 1; i >= 0; i--)
        {
            ReleaseDotEntry(activeDotEntries[i]);
        }
        activeDotEntries.Clear();

        for (int i = activeEffectItems.Count - 1; i >= 0; i--)
        {
            ReleaseEffectItem(activeEffectItems[i]);
        }
        activeEffectItems.Clear();

        ClearUnitTags();
    }

    private DotEntry FindDotEntry(Effect effect)
    {
        for (int i = 0; i < activeDotEntries.Count; i++)
        {
            DotEntry entry = activeDotEntries[i];
            if (entry != null && entry.effect == effect)
            {
                return entry;
            }
        }
        return null;
    }

    private CharacterEffectItemUI FindLegacyItem(Effect effect)
    {
        for (int i = 0; i < activeEffectItems.Count; i++)
        {
            CharacterEffectItemUI item = activeEffectItems[i];
            if (item != null && item.TargetEffect == effect)
            {
                return item;
            }
        }
        return null;
    }

    private DotEntry AcquireDotEntry()
    {
        for (int i = pooledDotEntries.Count - 1; i >= 0; i--)
        {
            DotEntry pooled = pooledDotEntries[i];
            pooledDotEntries.RemoveAt(i);
            if (pooled != null && pooled.go != null)
            {
                if (pooled.rect != null)
                {
                    pooled.rect.SetParent(effectContainer, false);
                    pooled.rect.SetAsLastSibling();
                    pooled.rect.sizeDelta = new Vector2(dotSize, dotSize);
                }
                if (pooled.go.layer != gameObject.layer)
                {
                    WorldUIRenderController.SetLayerRecursively(pooled.go, gameObject.layer);
                }
                pooled.go.SetActive(true);
                return pooled;
            }
        }

        if (effectDotPrefab == null)
        {
            Debug.LogError("[CharacterEffectListUI] effectDotPrefab이 할당되지 않았습니다. CharacterEffectListUI.prefab을 확인하세요.", this);
            return null;
        }

        Image img = Instantiate(effectDotPrefab, effectContainer, false);
        GameObject go = img.gameObject;
        WorldUIRenderController.SetLayerRecursively(go, gameObject.layer);

        RectTransform rect = img.rectTransform;
        rect.sizeDelta = new Vector2(dotSize, dotSize);

        img.preserveAspect = true;
        img.raycastTarget = false;

        return new DotEntry
        {
            go = go,
            rect = rect,
            image = img
        };
    }

    private void ReleaseDotEntry(DotEntry entry)
    {
        if (entry == null) return;
        entry.effect = null;
        entry.unitTag = null;
        if (entry.go != null)
        {
            if (pooledDotEntries.Count >= MaxPooledDots)
            {
                if (Application.isPlaying) Destroy(entry.go); else DestroyImmediate(entry.go);
                return;
            }

            entry.go.SetActive(false);
            pooledDotEntries.Add(entry);
        }
    }

    private void ApplyDotVisual(DotEntry entry, EffectSummarySymbolKind kind, Color color)
    {
        if (entry == null || entry.image == null)
        {
            return;
        }

        entry.image.sprite = ResolveSymbolSprite(kind);
        entry.image.color = color;
    }

    private static EffectSummarySymbolKind ResolveSymbolKind(Effect effect)
    {
        if (effect == null || effect.Data == null)
        {
            return EffectSummarySymbolKind.Neutral;
        }

        switch (effect.Data.effectType)
        {
            case EffectType.Buff:
                return EffectSummarySymbolKind.Buff;
            case EffectType.Debuff:
                return EffectSummarySymbolKind.Debuff;
            case EffectType.Neutral:
            default:
                return EffectSummarySymbolKind.Neutral;
        }
    }

    private Color ResolveDotColor(EffectSummarySymbolKind kind)
    {
        switch (kind)
        {
            case EffectSummarySymbolKind.Buff:
                return buffDotColor;
            case EffectSummarySymbolKind.Debuff:
                return debuffDotColor;
            case EffectSummarySymbolKind.Neutral:
            default:
                return neutralDotColor;
        }
    }

    /// <summary>
    /// 우선순위: 유형별 인스펙터 오버라이드 스프라이트 → 공용 dotSprite → 정적 캐싱된 사각 테두리 기호 스프라이트(▲/▼/-).
    /// </summary>
    private Sprite ResolveSymbolSprite(EffectSummarySymbolKind kind)
    {
        Sprite overrideSprite = kind switch
        {
            EffectSummarySymbolKind.Buff => buffSymbolSprite,
            EffectSummarySymbolKind.Debuff => debuffSymbolSprite,
            _ => neutralSymbolSprite
        };

        if (overrideSprite != null)
        {
            return overrideSprite;
        }

        if (dotSprite != null)
        {
            return dotSprite;
        }

        return GetOrCreateBoxedSymbolSprite(kind);
    }

    /// <summary>
    /// 사각 테두리 박스 내부에 버프(▲) / 디버프(▼) / 중립(-) 기호를 그린 32x32 정적 캐시 스프라이트를 반환합니다.
    /// 내부는 어두운 무채색으로 채워 Image.color 틴트 적용 시 배경은 짙게, 테두리·기호는 선명하게 유지됩니다.
    /// </summary>
    public static Sprite GetOrCreateBoxedSymbolSprite(EffectSummarySymbolKind kind)
    {
        int index = (int)kind;
        if (index < 0 || index >= _fallbackSymbolSprites.Length)
        {
            index = (int)EffectSummarySymbolKind.Neutral;
            kind = EffectSummarySymbolKind.Neutral;
        }

        if (_fallbackSymbolSprites[index] != null)
        {
            return _fallbackSymbolSprites[index];
        }

        Color[] pixels = new Color[SymbolTextureSize * SymbolTextureSize];
        float invSub = 1f / SymbolSupersampleCount;
        float invSampleCount = 1f / (SymbolSupersampleCount * SymbolSupersampleCount);
        float maxEdge = SymbolTextureSize - SymbolBorderThickness;

        for (int y = 0; y < SymbolTextureSize; y++)
        {
            for (int x = 0; x < SymbolTextureSize; x++)
            {
                int fgHits = 0;
                for (int syIdx = 0; syIdx < SymbolSupersampleCount; syIdx++)
                {
                    float sy = y + (syIdx + 0.5f) * invSub;
                    for (int sxIdx = 0; sxIdx < SymbolSupersampleCount; sxIdx++)
                    {
                        float sx = x + (sxIdx + 0.5f) * invSub;
                        bool isBorder = sx < SymbolBorderThickness || sx > maxEdge ||
                                        sy < SymbolBorderThickness || sy > maxEdge;
                        if (isBorder || IsInsideSummarySymbol(sx, sy, kind))
                        {
                            fgHits++;
                        }
                    }
                }

                float fgCoverage = fgHits * invSampleCount;
                pixels[y * SymbolTextureSize + x] = Color.Lerp(SymbolInteriorColor, Color.white, fgCoverage);
            }
        }

        string spriteName = kind switch
        {
            EffectSummarySymbolKind.Buff => "EffectBoxSymbol_Buff",
            EffectSummarySymbolKind.Debuff => "EffectBoxSymbol_Debuff",
            _ => "EffectBoxSymbol_Neutral"
        };

        Texture2D tex = new Texture2D(SymbolTextureSize, SymbolTextureSize, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
            name = spriteName
        };
        tex.SetPixels(pixels);
#if UNITY_EDITOR
        // 에디터 EditMode 픽셀 패턴 회귀 테스트(BattleSideHUDAndTooltipTests) 호환을 위해 읽기 가능 유지, 플레이어 빌드에서는 CPU 사본 즉시 해제
        tex.Apply(false, false);
#else
        tex.Apply(false, true);
#endif

        Sprite sprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, SymbolTextureSize, SymbolTextureSize),
            new Vector2(0.5f, 0.5f),
            100f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        sprite.name = spriteName;
        _fallbackSymbolSprites[index] = sprite;
        return sprite;
    }

    private static bool IsInsideSummarySymbol(float sx, float sy, EffectSummarySymbolKind kind)
    {
        switch (kind)
        {
            case EffectSummarySymbolKind.Buff:
            {
                // 상향 삼각형 (▲): 하단 밑변 y=7, 상단 꼭짓점 y=25
                if (sy < 7f || sy > 25f) return false;
                float t = (sy - 7f) / 18f;
                float halfWidth = (1f - t) * 9f;
                return Mathf.Abs(sx - 16f) <= halfWidth;
            }
            case EffectSummarySymbolKind.Debuff:
            {
                // 하향 삼각형 (▼): 상단 밑변 y=25, 하단 꼭짓점 y=7
                if (sy < 7f || sy > 25f) return false;
                float t = (25f - sy) / 18f;
                float halfWidth = (1f - t) * 9f;
                return Mathf.Abs(sx - 16f) <= halfWidth;
            }
            case EffectSummarySymbolKind.Neutral:
            default:
                // 가로선 (-): 삼각형 밑변과 동일한 가로 폭 [7, 25], 중앙 두께 4.5px
                return sx >= 7f && sx <= 25f && sy >= 13.75f && sy <= 18.25f;
        }
    }

    private void LateUpdate()
    {
        UpdatePosition();
    }

    /// <summary>
    /// Orthographic 카메라 환경에 맞추어 캐릭터 위치를 추적하고, 카메라의 반대 방향 벡터를 정면으로 바라보게 회전합니다.
    /// </summary>
    public void UpdatePosition()
    {
        if (targetTransform == null) return;

        if (cachedCamera == null)
        {
            cachedCamera = Camera.main;
            if (cachedCamera == null) return;
        }

        // 1. 타깃 월드 위치 + 오프셋 반영 (바닥·자기 발 클리핑 방지 및 앞쪽 캐릭터 깊이 테스트 보장)
        transform.position = CharacterStatusBarUI.ComputeDepthSafeWorldPosition(targetTransform.position, worldOffset, cachedCamera);

        // 2. 카메라의 회전과 완전히 일치시켜 UI가 컬링이나 반전 없이 정면을 바라보도록 유지
        if (useBillboard)
        {
            transform.rotation = cachedCamera.transform.rotation;
        }
    }

    public void Show()
    {
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    /// <summary>
    /// 풀 반납 전 모든 이펙트·유닛 태그 항목과 타깃 참조를 초기화합니다.
    /// </summary>
    public void ResetForPool()
    {
        ClearAll();
        targetTransform = null;
        transform.localScale = Vector3.one;
    }
}
