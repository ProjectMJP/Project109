using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 등록된 스탯 대상(StatTarget) 1종의 메타데이터(정수 ID, 정규 키, 기본 표시 이름, 기본값, 클램프 범위, 정수 여부, UI 표시 여부, 정렬 순서)입니다.
/// </summary>
public readonly struct StatTargetMetadata
{
    public int Id { get; }
    public string Key { get; }
    public string DefaultDisplayName { get; }
    public float DefaultBaseValue { get; }
    public float MinClamp { get; }
    public bool HasMaxClamp { get; }
    public float MaxClamp { get; }
    public bool IsInteger { get; }
    public bool ShowInUI { get; }
    public int SortOrder { get; }

    public StatTargetMetadata(
        int id,
        string key,
        string defaultDisplayName,
        float defaultBaseValue,
        float minClamp,
        bool hasMaxClamp,
        float maxClamp,
        bool isInteger,
        bool showInUI,
        int sortOrder)
    {
        Id = id;
        Key = key ?? string.Empty;
        DefaultDisplayName = defaultDisplayName ?? string.Empty;
        DefaultBaseValue = defaultBaseValue;
        MinClamp = minClamp;
        HasMaxClamp = hasMaxClamp;
        MaxClamp = maxClamp;
        IsInteger = isInteger;
        ShowInUI = showInUI;
        SortOrder = sortOrder;
    }
}

/// <summary>
/// 캐릭터 스탯 대상(StatTarget)의 문자열 키와 정수 ID 간 양방향 매핑, 네임스페이스 정규화("modId:stat"),
/// 다국어 표시 이름 조회("stat.&lt;key&gt;.name")를 관리하는 전역 레지스트리입니다.
/// - 엔진 기본 4종 스탯(0=MaxStamina, 1=StaminaRegen, 2=MaxHealth, 3=MoveStaminaCost)을 불변 ID로 예약하며,
///   Core 및 유저 모드 커스텀 스탯은 YAML/Stats/*.yaml에서 Core -> 유저 모드(폴더명 오름차순) 순으로 결정론적 등록됩니다.
/// - 전투 핫패스(BattleTick, EvaluateStat)는 정수 ID로 무할당 인덱싱하며,
///   세이브 JSON 및 YAML 데이터에는 정수 ID가 아닌 정규 문자열 키만 기록합니다.
/// </summary>
public static class StatTargetRegistry
{
    public const int InvalidId = -1;
    public const string CoreModId = "Core";

    public const string MaxStaminaKey = "MaxStamina";
    public const int MaxStaminaId = 0;

    public const string StaminaRegenKey = "StaminaRegen";
    public const int StaminaRegenId = 1;

    public const string MaxHealthKey = "MaxHealth";
    public const int MaxHealthId = 2;

    public const string MoveStaminaCostKey = "MoveStaminaCost";
    public const int MoveStaminaCostId = 3;

    public const int BuiltInStatCount = 4;

    private static readonly Dictionary<string, int> _keyToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> _idToKey = new List<string>(16);
    private static readonly List<StatTargetMetadata> _idToMetadata = new List<StatTargetMetadata>(16);

    // [L0] Core가 [L1] Data(LocalizationManager)를 역참조하지 않도록 의존성 역전 훅을 제공합니다.
    private static Func<string, string, string> _localizationResolver;

    /// <summary>
    /// 레지스트리 변경(Reset, 신규 스탯 등록, 기존 스탯 메타데이터 갱신)마다 증가하는 세대 카운터입니다.
    /// 런타임 CharacterStat의 정수 인덱스 배열 캐시 무효화에 사용됩니다.
    /// </summary>
    public static int Version { get; private set; }

    static StatTargetRegistry()
    {
        Reset();
    }

    public static int Count => _idToKey.Count;

    /// <summary>
    /// [L1] Data(LocalizationManager)에서 호출하여 "stat.&lt;key&gt;.name" 다국어 조회 콜백을 바인딩합니다.
    /// </summary>
    public static void SetLocalizationResolver(Func<string, string, string> resolver)
    {
        _localizationResolver = resolver;
    }

    /// <summary>
    /// 레지스트리를 초기화하고 엔진 기본 4종 스탯(0..3)을 고정 ID 순서로 예약합니다.
    /// Core 및 유저 모드의 커스텀 스탯은 ModLoader가 YAML/Stats/*.yaml에서 순차 등록합니다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Reset()
    {
        _keyToId.Clear();
        _idToKey.Clear();
        _idToMetadata.Clear();

        RegisterInternal(
            MaxStaminaKey,
            displayName: "스태미나",
            defaultBaseValue: 0f,
            minClamp: 4f,
            hasMaxClamp: false,
            maxClamp: float.PositiveInfinity,
            isInteger: true,
            showInUI: true,
            sortOrder: 0,
            allowOverrideBuiltInFormula: true);

        RegisterInternal(
            StaminaRegenKey,
            displayName: "스태미나 재생",
            defaultBaseValue: 0f,
            minClamp: 0.5f,
            hasMaxClamp: false,
            maxClamp: float.PositiveInfinity,
            isInteger: false,
            showInUI: false,
            sortOrder: 1,
            allowOverrideBuiltInFormula: true);

        RegisterInternal(
            MaxHealthKey,
            displayName: "체력",
            defaultBaseValue: 0f,
            minClamp: 1f,
            hasMaxClamp: false,
            maxClamp: float.PositiveInfinity,
            isInteger: false,
            showInUI: true,
            sortOrder: 2,
            allowOverrideBuiltInFormula: true);

        RegisterInternal(
            MoveStaminaCostKey,
            displayName: "이동 비용",
            defaultBaseValue: 4f,
            minClamp: 1f,
            hasMaxClamp: false,
            maxClamp: float.PositiveInfinity,
            isInteger: true,
            showInUI: true,
            sortOrder: 3,
            allowOverrideBuiltInFormula: true);

        unchecked
        {
            Version++;
        }
    }

    /// <summary>
    /// 스탯 키를 정규화합니다. ("Core:MaxStamina"는 Core 표준 키 "MaxStamina"로 정규화)
    /// </summary>
    public static string NormalizeKey(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return string.Empty;
        }

        string trimmed = rawKey.Trim();
        if (trimmed.StartsWith("Core:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(5).Trim();
        }

        return trimmed;
    }

    /// <summary>
    /// 모드 ID와 스탯 이름을 결합해 네임스페이스 키("modId:stat")를 생성합니다.
    /// Core 모드이거나 이미 ':' 네임스페이스가 포함된 경우 중복 접두사를 붙이지 않습니다.
    /// </summary>
    public static string QualifyKey(string modId, string statName)
    {
        if (string.IsNullOrWhiteSpace(statName))
        {
            return string.Empty;
        }

        string trimmed = statName.Trim();
        if (trimmed.IndexOf(':') >= 0)
        {
            return NormalizeKey(trimmed);
        }

        string normalized = NormalizeKey(trimmed);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(modId) ||
            string.Equals(modId.Trim(), CoreModId, StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        return $"{modId.Trim()}:{normalized}";
    }

    /// <summary>
    /// 특정 모드(modId) 내부의 YAML에 기재된 스탯 참조 문자열을 정규화합니다.
    /// - 이미 ':' 네임스페이스가 있으면 그대로 정규화합니다.
    /// - 이미 등록된 키(예: Core 기본 4종)와 일치하면 기존 등록 키를 사용합니다.
    /// - 유저 모드에서 비네임스페이스 키가 "{modId}:{key}"로 등록되어 있으면 네임스페이스 키로 해석합니다.
    /// </summary>
    public static string ResolveKeyForMod(string modId, string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return string.Empty;
        }

        string trimmed = rawKey.Trim();
        if (trimmed.IndexOf(':') >= 0)
        {
            return GetCanonicalKey(trimmed);
        }

        string normalized = NormalizeKey(trimmed);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        if (_keyToId.TryGetValue(normalized, out int existingId))
        {
            return _idToKey[existingId];
        }

        if (!string.IsNullOrWhiteSpace(modId) &&
            !string.Equals(modId.Trim(), CoreModId, StringComparison.OrdinalIgnoreCase))
        {
            string qualified = $"{modId.Trim()}:{normalized}";
            if (_keyToId.TryGetValue(qualified, out int qualifiedId))
            {
                return _idToKey[qualifiedId];
            }
        }

        return normalized;
    }

    /// <summary>
    /// 스탯 키를 등록하고 할당된 정수 ID를 반환합니다. 이미 등록된 키면 기존 ID를 유지합니다.
    /// 엔진 기본 4종 스탯(ID 0..3)은 공식·하한 불변식을 보호하며 표시명/정렬 메타데이터만 갱신할 수 있습니다.
    /// </summary>
    public static int Register(
        string statKey,
        string displayName = null,
        float defaultBaseValue = 0f,
        float minClamp = 0f,
        bool hasMaxClamp = false,
        float maxClamp = float.PositiveInfinity,
        bool isInteger = false,
        bool showInUI = false,
        int sortOrder = int.MaxValue)
    {
        return RegisterInternal(
            statKey,
            displayName,
            defaultBaseValue,
            minClamp,
            hasMaxClamp,
            maxClamp,
            isInteger,
            showInUI,
            sortOrder,
            allowOverrideBuiltInFormula: false);
    }

    /// <summary>
    /// 특정 모드 컨텍스트("Core" 또는 유저 모드 폴더명)로 스탯을 등록합니다.
    /// 유저 모드의 비네임스페이스 키는 자동으로 "modId:statName"으로 정규화됩니다.
    /// </summary>
    public static int RegisterForMod(
        string modId,
        string statName,
        string displayName = null,
        float defaultBaseValue = 0f,
        float minClamp = 0f,
        bool hasMaxClamp = false,
        float maxClamp = float.PositiveInfinity,
        bool isInteger = false,
        bool showInUI = false,
        int sortOrder = int.MaxValue)
    {
        string qualified = QualifyKey(modId, statName);
        return Register(
            qualified,
            displayName,
            defaultBaseValue,
            minClamp,
            hasMaxClamp,
            maxClamp,
            isInteger,
            showInUI,
            sortOrder);
    }

    private static int RegisterInternal(
        string statKey,
        string displayName,
        float defaultBaseValue,
        float minClamp,
        bool hasMaxClamp,
        float maxClamp,
        bool isInteger,
        bool showInUI,
        int sortOrder,
        bool allowOverrideBuiltInFormula)
    {
        string normalized = NormalizeKey(statKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        if (_keyToId.TryGetValue(normalized, out int existingId))
        {
            StatTargetMetadata current = _idToMetadata[existingId];
            string updatedDisplay = !string.IsNullOrWhiteSpace(displayName)
                ? displayName.Trim()
                : current.DefaultDisplayName;
            int updatedSortOrder = sortOrder != int.MaxValue ? sortOrder : current.SortOrder;

            if (existingId < BuiltInStatCount && !allowOverrideBuiltInFormula)
            {
                _idToMetadata[existingId] = new StatTargetMetadata(
                    existingId,
                    current.Key,
                    updatedDisplay,
                    current.DefaultBaseValue,
                    current.MinClamp,
                    current.HasMaxClamp,
                    current.MaxClamp,
                    current.IsInteger,
                    showInUI,
                    updatedSortOrder);
            }
            else
            {
                bool effectiveHasMax = hasMaxClamp && !float.IsPositiveInfinity(maxClamp) && !float.IsNaN(maxClamp);
                float effectiveMax = effectiveHasMax ? Mathf.Max(minClamp, maxClamp) : float.PositiveInfinity;
                _idToMetadata[existingId] = new StatTargetMetadata(
                    existingId,
                    current.Key,
                    updatedDisplay,
                    defaultBaseValue,
                    minClamp,
                    effectiveHasMax,
                    effectiveMax,
                    isInteger,
                    showInUI,
                    updatedSortOrder);
            }

            unchecked
            {
                Version++;
            }

            return existingId;
        }

        int newId = _idToKey.Count;
        string effectiveDisplay = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : ExtractShortName(normalized);
        int effectiveSortOrder = sortOrder != int.MaxValue ? sortOrder : (1000 + newId);
        bool resolvedHasMax = hasMaxClamp && !float.IsPositiveInfinity(maxClamp) && !float.IsNaN(maxClamp);
        float resolvedMax = resolvedHasMax ? Mathf.Max(minClamp, maxClamp) : float.PositiveInfinity;

        _idToKey.Add(normalized);
        _keyToId[normalized] = newId;
        _idToMetadata.Add(new StatTargetMetadata(
            newId,
            normalized,
            effectiveDisplay,
            defaultBaseValue,
            minClamp,
            resolvedHasMax,
            resolvedMax,
            isInteger,
            showInUI,
            effectiveSortOrder));

        unchecked
        {
            Version++;
        }

        return newId;
    }

    /// <summary>
    /// 등록된 스탯 키의 정수 ID를 반환합니다. 미등록 키면 InvalidId(-1)를 반환합니다.
    /// </summary>
    public static int GetId(string statKey)
    {
        string normalized = NormalizeKey(statKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        return _keyToId.TryGetValue(normalized, out int id) ? id : InvalidId;
    }

    /// <summary>
    /// 키가 등록되어 있으면 기존 ID를 반환하고, 미등록이면 즉시 등록한 뒤 신규 ID를 반환합니다.
    /// </summary>
    public static int GetOrRegister(string statKey)
    {
        return TryGetId(statKey, out int existingId) ? existingId : Register(statKey);
    }

    /// <summary>
    /// 등록된 스탯 키의 정수 ID 조회를 시도합니다.
    /// </summary>
    public static bool TryGetId(string statKey, out int id)
    {
        string normalized = NormalizeKey(statKey);
        if (string.IsNullOrEmpty(normalized))
        {
            id = InvalidId;
            return false;
        }

        if (_keyToId.TryGetValue(normalized, out id))
        {
            return true;
        }

        id = InvalidId;
        return false;
    }

    /// <summary>
    /// 정수 스탯 ID에 대응하는 정규 키 문자열을 반환합니다. 범위 밖이면 빈 문자열을 반환합니다.
    /// </summary>
    public static string GetName(int statId)
    {
        if (statId < 0 || statId >= _idToKey.Count)
        {
            return string.Empty;
        }

        return _idToKey[statId];
    }

    /// <summary>
    /// 입력 키를 정규화하고, 이미 등록된 키라면 등록 시점의 표준 대소문자 키를 반환합니다.
    /// </summary>
    public static string GetCanonicalKey(string rawKey)
    {
        string normalized = NormalizeKey(rawKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        if (_keyToId.TryGetValue(normalized, out int id))
        {
            return _idToKey[id];
        }

        return normalized;
    }

    public static bool IsRegistered(string statKey)
    {
        return GetId(statKey) >= 0;
    }

    public static bool IsRegistered(int statId)
    {
        return statId >= 0 && statId < _idToKey.Count;
    }

    public static bool IsBuiltIn(int statId)
    {
        return statId >= 0 && statId < BuiltInStatCount;
    }

    public static bool AreEqual(string left, string right)
    {
        return string.Equals(NormalizeKey(left), NormalizeKey(right), StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetMetadata(string statKey, out StatTargetMetadata metadata)
    {
        if (TryGetId(statKey, out int id))
        {
            metadata = _idToMetadata[id];
            return true;
        }

        metadata = default;
        return false;
    }

    public static bool TryGetMetadata(int statId, out StatTargetMetadata metadata)
    {
        if (statId >= 0 && statId < _idToMetadata.Count)
        {
            metadata = _idToMetadata[statId];
            return true;
        }

        metadata = default;
        return false;
    }

    /// <summary>
    /// 전투 핫패스용 무할당 메타데이터 직접 조회입니다. 범위 밖 ID에는 기본 메타데이터를 반환합니다.
    /// </summary>
    public static StatTargetMetadata GetMetadataOrDefault(int statId)
    {
        if (statId >= 0 && statId < _idToMetadata.Count)
        {
            return _idToMetadata[statId];
        }

        return new StatTargetMetadata(InvalidId, string.Empty, string.Empty, 0f, 0f, false, float.PositiveInfinity, false, false, int.MaxValue);
    }

    /// <summary>
    /// 등록된 모든 스탯 키를 등록 순서대로 반환합니다. (인덱스 0..3은 기본 4종)
    /// </summary>
    public static IReadOnlyList<string> GetAllNames()
    {
        return _idToKey;
    }

    /// <summary>
    /// 등록된 모든 스탯 키를 sortOrder -> 등록 ID 오름차순으로 정렬해 반환합니다.
    /// </summary>
    public static List<string> GetOrderedKeys()
    {
        var sorted = new List<StatTargetMetadata>(_idToMetadata);
        sorted.Sort((left, right) =>
        {
            int sortCompare = left.SortOrder.CompareTo(right.SortOrder);
            return sortCompare != 0 ? sortCompare : left.Id.CompareTo(right.Id);
        });

        var result = new List<string>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            result.Add(sorted[i].Key);
        }

        return result;
    }

    /// <summary>
    /// 스탯 표시 이름을 LocalizationManager("stat.&lt;key&gt;.name")를 경유해 반환합니다.
    /// 번역 키가 없으면 YAML displayName -> 네임스페이스 제거 단축명 순으로 폴백합니다.
    /// </summary>
    public static string GetDisplayName(string statKey)
    {
        string canonical = GetCanonicalKey(statKey);
        if (string.IsNullOrEmpty(canonical))
        {
            return string.Empty;
        }

        string fallback = ResolveFallbackDisplayName(canonical);
        string locKey = $"stat.{canonical}.name";
        return _localizationResolver != null ? _localizationResolver(locKey, fallback) : fallback;
    }

    /// <summary>
    /// 정수 스탯 ID의 다국어 표시 이름을 반환합니다.
    /// </summary>
    public static string GetDisplayName(int statId)
    {
        string key = GetName(statId);
        return string.IsNullOrEmpty(key) ? string.Empty : GetDisplayName(key);
    }

    private static string ResolveFallbackDisplayName(string canonicalKey)
    {
        if (_keyToId.TryGetValue(canonicalKey, out int id))
        {
            string registeredDisplay = _idToMetadata[id].DefaultDisplayName;
            if (!string.IsNullOrWhiteSpace(registeredDisplay))
            {
                return registeredDisplay;
            }
        }

        return ExtractShortName(canonicalKey);
    }

    private static string ExtractShortName(string canonicalKey)
    {
        if (string.IsNullOrEmpty(canonicalKey))
        {
            return string.Empty;
        }

        int colonIdx = canonicalKey.LastIndexOf(':');
        if (colonIdx >= 0 && colonIdx + 1 < canonicalKey.Length)
        {
            return canonicalKey.Substring(colonIdx + 1);
        }

        return canonicalKey;
    }
}
