using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 등록된 던전/탐험 지역(LocationType) 1종의 메타데이터(정수 ID, 정규 키, 기본 표시 이름, 정렬 순서)입니다.
/// </summary>
public readonly struct LocationTypeMetadata
{
    public int Id { get; }
    public string Key { get; }
    public string DefaultDisplayName { get; }
    public int SortOrder { get; }

    public LocationTypeMetadata(int id, string key, string defaultDisplayName, int sortOrder)
    {
        Id = id;
        Key = key ?? string.Empty;
        DefaultDisplayName = defaultDisplayName ?? string.Empty;
        SortOrder = sortOrder;
    }
}

/// <summary>
/// 던전 지역/바이옴(LocationType)의 문자열 키와 정수 ID 간 양방향 매핑, 네임스페이스 정규화("modId:location"),
/// 다국어 표시 이름 조회("location.&lt;key&gt;.name") 및 고아 지역 ID 안전 폴백을 관리하는 전역 레지스트리입니다.
/// - 엔진 불변식 0("Temple")만 예약하며, Core 모드 기본 지역과 유저 모드 커스텀 지역은 모두
///   YAML/Locations/*.yaml에서 Core -> 유저 모드(폴더명 오름차순) 순으로 결정론적 등록됩니다.
/// - 세이브 JSON에는 절대 정수 ID가 아닌 정규 문자열 키만 저장합니다.
/// </summary>
public static class LocationTypeRegistry
{
    public const int InvalidId = -1;
    public const string CoreModId = "Core";

    public const string DefaultLocationKey = "Temple";
    public const int DefaultLocationId = 0;
    public const string DefaultLocationDisplayName = "사원 (Temple)";

    private static readonly Dictionary<string, int> _keyToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> _idToKey = new List<string>(16);
    private static readonly List<LocationTypeMetadata> _idToMetadata = new List<LocationTypeMetadata>(16);

    // [L0] Core가 [L1] Data(LocalizationManager)를 역참조하지 않도록 의존성 역전 훅을 제공합니다.
    private static Func<string, string, string> _localizationResolver;

    static LocationTypeRegistry()
    {
        Reset();
    }

    public static int Count => _idToKey.Count;

    /// <summary>
    /// [L1] Data(LocalizationManager)에서 호출하여 "location.&lt;key&gt;.name" 다국어 조회 콜백을 바인딩합니다.
    /// </summary>
    public static void SetLocalizationResolver(Func<string, string, string> resolver)
    {
        _localizationResolver = resolver;
    }

    /// <summary>
    /// 레지스트리를 초기화하고 엔진 불변식(0 = "Temple")만 예약합니다.
    /// Core 및 유저 모드의 나머지 지역은 ModLoader가 YAML/Locations/*.yaml에서 순차 등록합니다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Reset()
    {
        _keyToId.Clear();
        _idToKey.Clear();
        _idToMetadata.Clear();

        Register(DefaultLocationKey, DefaultLocationDisplayName, sortOrder: 0);
    }

    /// <summary>
    /// 지역 키를 정규화합니다. ("Core:Temple"은 Core 표준 키 "Temple"로 정규화)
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
    /// 모드 ID와 지역 이름을 결합해 네임스페이스 키("modId:location")를 생성합니다.
    /// Core 모드이거나 이미 ':' 네임스페이스가 포함된 경우 중복 접두사를 붙이지 않습니다.
    /// </summary>
    public static string QualifyKey(string modId, string locationName)
    {
        if (string.IsNullOrWhiteSpace(locationName))
        {
            return string.Empty;
        }

        string trimmed = locationName.Trim();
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
    /// 특정 모드(modId) 내부의 전투·맵·인카운터 YAML에 기재된 지역 참조 문자열을 정규화합니다.
    /// - 이미 ':' 네임스페이스가 있으면 그대로 정규화합니다.
    /// - 이미 등록된 키(예: Core의 "Temple")와 일치하면 기존 등록 키를 사용합니다.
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
    /// 지역 키를 등록하고 할당된 정수 ID를 반환합니다. 이미 등록된 키면 기존 ID를 유지하고 메타데이터만 갱신합니다.
    /// </summary>
    public static int Register(
        string locationKey,
        string displayName = null,
        int sortOrder = int.MaxValue)
    {
        string normalized = NormalizeKey(locationKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        if (_keyToId.TryGetValue(normalized, out int existingId))
        {
            LocationTypeMetadata current = _idToMetadata[existingId];
            string updatedDisplay = !string.IsNullOrWhiteSpace(displayName)
                ? displayName.Trim()
                : current.DefaultDisplayName;
            int updatedSortOrder = sortOrder != int.MaxValue ? sortOrder : current.SortOrder;
            _idToMetadata[existingId] = new LocationTypeMetadata(existingId, current.Key, updatedDisplay, updatedSortOrder);
            return existingId;
        }

        int newId = _idToKey.Count;
        string effectiveDisplay = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : ExtractShortName(normalized);
        int effectiveSortOrder = sortOrder != int.MaxValue ? sortOrder : (1000 + newId);

        _idToKey.Add(normalized);
        _keyToId[normalized] = newId;
        _idToMetadata.Add(new LocationTypeMetadata(newId, normalized, effectiveDisplay, effectiveSortOrder));
        return newId;
    }

    /// <summary>
    /// 특정 모드 컨텍스트("Core" 또는 유저 모드 폴더명)로 지역을 등록합니다.
    /// 유저 모드의 비네임스페이스 키는 자동으로 "modId:location"으로 정규화됩니다.
    /// </summary>
    public static int RegisterForMod(
        string modId,
        string locationName,
        string displayName = null,
        int sortOrder = int.MaxValue)
    {
        string qualified = QualifyKey(modId, locationName);
        return Register(qualified, displayName, sortOrder);
    }

    /// <summary>
    /// 등록된 지역 키의 정수 ID를 반환합니다. 미등록 키면 InvalidId(-1)를 반환합니다.
    /// </summary>
    public static int GetId(string locationKey)
    {
        string normalized = NormalizeKey(locationKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        return _keyToId.TryGetValue(normalized, out int id) ? id : InvalidId;
    }

    /// <summary>
    /// 키가 등록되어 있으면 기존 ID를 반환하고, 미등록이면 즉시 등록한 뒤 신규 ID를 반환합니다.
    /// </summary>
    public static int GetOrRegister(string locationKey)
    {
        return Register(locationKey);
    }

    /// <summary>
    /// 등록된 지역 키의 정수 ID 조회를 시도합니다.
    /// </summary>
    public static bool TryGetId(string locationKey, out int id)
    {
        string normalized = NormalizeKey(locationKey);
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
    /// 정수 지역 ID에 대응하는 정규 키 문자열을 반환합니다. 범위 밖이면 빈 문자열을 반환합니다.
    /// </summary>
    public static string GetName(int locationId)
    {
        if (locationId < 0 || locationId >= _idToKey.Count)
        {
            return string.Empty;
        }

        return _idToKey[locationId];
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

    /// <summary>
    /// 입력 키가 등록된 지역이면 정규 키를 반환하고, 비어 있거나 미등록(고아) 지역이면
    /// 기본 지역("Temple")으로 안전 폴백합니다.
    /// </summary>
    public static string ResolveSafeKey(string rawKey, out bool fellBackToDefault)
    {
        string normalized = NormalizeKey(rawKey);
        if (string.IsNullOrEmpty(normalized))
        {
            fellBackToDefault = true;
            return DefaultLocationKey;
        }

        if (_keyToId.TryGetValue(normalized, out int id))
        {
            fellBackToDefault = false;
            return _idToKey[id];
        }

        fellBackToDefault = true;
        return DefaultLocationKey;
    }

    /// <summary>
    /// 입력 키가 등록된 지역이면 정규 키를, 미등록이면 기본 지역("Temple")을 반환합니다.
    /// </summary>
    public static string ResolveSafeKey(string rawKey)
    {
        return ResolveSafeKey(rawKey, out _);
    }

    public static bool IsRegistered(string locationKey)
    {
        return GetId(locationKey) >= 0;
    }

    public static bool IsRegistered(int locationId)
    {
        return locationId >= 0 && locationId < _idToKey.Count;
    }

    public static bool AreEqual(string left, string right)
    {
        return string.Equals(NormalizeKey(left), NormalizeKey(right), StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetMetadata(string locationKey, out LocationTypeMetadata metadata)
    {
        if (TryGetId(locationKey, out int id))
        {
            metadata = _idToMetadata[id];
            return true;
        }

        metadata = default;
        return false;
    }

    public static bool TryGetMetadata(int locationId, out LocationTypeMetadata metadata)
    {
        if (locationId >= 0 && locationId < _idToMetadata.Count)
        {
            metadata = _idToMetadata[locationId];
            return true;
        }

        metadata = default;
        return false;
    }

    /// <summary>
    /// 등록된 모든 지역 키를 등록 순서대로 반환합니다. (인덱스 0은 항상 "Temple")
    /// </summary>
    public static IReadOnlyList<string> GetAllNames()
    {
        return _idToKey;
    }

    /// <summary>
    /// 등록된 모든 지역 키를 sortOrder -> 등록 ID 오름차순으로 정렬해 반환합니다.
    /// </summary>
    public static List<string> GetOrderedKeys()
    {
        var sorted = new List<LocationTypeMetadata>(_idToMetadata);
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
    /// 지역 표시 이름을 LocalizationManager("location.&lt;key&gt;.name")를 경유해 반환합니다.
    /// 번역 키가 없으면 YAML displayName -> 네임스페이스 제거 단축명 순으로 폴백합니다.
    /// </summary>
    public static string GetDisplayName(string locationKey)
    {
        string canonical = GetCanonicalKey(locationKey);
        if (string.IsNullOrEmpty(canonical))
        {
            string defaultFallback = "던전";
            return _localizationResolver != null
                ? _localizationResolver("location.default.name", defaultFallback)
                : defaultFallback;
        }

        string fallback = ResolveFallbackDisplayName(canonical);
        string locKey = $"location.{canonical}.name";
        return _localizationResolver != null ? _localizationResolver(locKey, fallback) : fallback;
    }

    /// <summary>
    /// 정수 지역 ID의 다국어 표시 이름을 반환합니다.
    /// </summary>
    public static string GetDisplayName(int locationId)
    {
        string key = GetName(locationId);
        return GetDisplayName(string.IsNullOrEmpty(key) ? DefaultLocationKey : key);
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

        if (string.Equals(canonicalKey, DefaultLocationKey, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultLocationDisplayName;
        }

        return ExtractShortName(canonicalKey);
    }

    private static string ExtractShortName(string canonicalKey)
    {
        if (string.IsNullOrEmpty(canonicalKey))
        {
            return DefaultLocationDisplayName;
        }

        int colonIdx = canonicalKey.LastIndexOf(':');
        if (colonIdx >= 0 && colonIdx + 1 < canonicalKey.Length)
        {
            return canonicalKey.Substring(colonIdx + 1);
        }

        return canonicalKey;
    }
}
