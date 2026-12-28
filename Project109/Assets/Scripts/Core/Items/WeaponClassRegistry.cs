using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameItem.Types
{
    /// <summary>
    /// 등록된 무기군 1종의 메타데이터(정수 ID, 정규 키, 기본 표시 이름, 플레이 가능 여부, 정렬 순서)입니다.
    /// </summary>
    public readonly struct WeaponClassMetadata
    {
        public int Id { get; }
        public string Key { get; }
        public string DefaultDisplayName { get; }
        public bool IsPlayable { get; }
        public int SortOrder { get; }

        public WeaponClassMetadata(int id, string key, string defaultDisplayName, bool isPlayable, int sortOrder)
        {
            Id = id;
            Key = key ?? string.Empty;
            DefaultDisplayName = defaultDisplayName ?? string.Empty;
            IsPlayable = isPlayable;
            SortOrder = sortOrder;
        }
    }

    /// <summary>
    /// 무기군(WeaponClass)의 문자열 키와 정수 ID 간 양방향 매핑, 네임스페이스 정규화("modId:weaponClass"),
    /// 다국어 표시 이름 조회 및 아이템 무기군 매칭 판정을 관리하는 전역 레지스트리입니다.
    /// - 엔진 불변식 0("Common")만 예약하며, Core 모드 기본 무기군과 유저 모드 커스텀 무기군은 모두
    ///   YAML/WeaponClasses/*.yaml(및 StarterKit 참조)에서 Core -> 유저 모드(폴더명 오름차순) 순으로 결정론적 등록됩니다.
    /// - 세이브 JSON에는 절대 정수 ID가 아닌 정규 문자열 키만 저장합니다.
    /// </summary>
    public static class WeaponClassRegistry
    {
        public const int InvalidId = -1;
        public const string CoreModId = "Core";

        public const string CommonKey = "Common";
        public const int CommonId = 0;
        public const string DefaultPlayableKey = "Sword";
        public const string DefaultCommonDisplayName = "공용";

        private static readonly Dictionary<string, int> _keyToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _idToKey = new List<string>(16);
        private static readonly List<WeaponClassMetadata> _idToMetadata = new List<WeaponClassMetadata>(16);

        // [L0] Core가 [L1] Data(LocalizationManager)를 역참조하지 않도록 의존성 역전 훅을 제공합니다.
        private static Func<string, string, string> _localizationResolver;

        static WeaponClassRegistry()
        {
            Reset();
        }

        public static int Count => _idToKey.Count;

        /// <summary>
        /// [L1] Data(LocalizationManager)에서 호출하여 "weaponClass.&lt;key&gt;.name" 다국어 조회 콜백을 바인딩합니다.
        /// </summary>
        public static void SetLocalizationResolver(Func<string, string, string> resolver)
        {
            _localizationResolver = resolver;
        }

        /// <summary>
        /// 레지스트리를 초기화하고 엔진 불변식(0 = "Common")만 예약합니다.
        /// Core 및 유저 모드의 나머지 무기군은 ModLoader가 YAML/WeaponClasses/*.yaml에서 순차 등록합니다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            _keyToId.Clear();
            _idToKey.Clear();
            _idToMetadata.Clear();

            Register(CommonKey, DefaultCommonDisplayName, isPlayable: false, sortOrder: 0);
        }

        /// <summary>
        /// 무기군 키를 정규화합니다. ("Core:Sword"는 "Sword"로, "None"/"Common"은 "Common"으로 정규화)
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

            if (string.Equals(trimmed, CommonKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                return CommonKey;
            }

            return trimmed;
        }

        /// <summary>
        /// 모드 ID와 무기군 이름을 결합해 네임스페이스 키("modId:weaponClass")를 생성합니다.
        /// Core 모드이거나 "Common", 또는 이미 ':' 네임스페이스가 포함된 경우 중복 접두사를 붙이지 않습니다.
        /// </summary>
        public static string QualifyKey(string modId, string className)
        {
            if (string.IsNullOrWhiteSpace(className))
            {
                return string.Empty;
            }

            string trimmed = className.Trim();
            if (trimmed.IndexOf(':') >= 0)
            {
                return NormalizeKey(trimmed);
            }

            string normalized = NormalizeKey(trimmed);
            if (string.Equals(normalized, CommonKey, StringComparison.OrdinalIgnoreCase))
            {
                return CommonKey;
            }

            if (string.IsNullOrWhiteSpace(modId) ||
                string.Equals(modId.Trim(), CoreModId, StringComparison.OrdinalIgnoreCase))
            {
                return normalized;
            }

            return $"{modId.Trim()}:{normalized}";
        }

        /// <summary>
        /// 특정 모드(modId) 내부의 카드·유물·키트·드롭테이블 YAML에 기재된 무기군 참조 문자열을 정규화합니다.
        /// - 이미 ':' 네임스페이스가 있으면 그대로 정규화합니다.
        /// - 이미 등록된 키(예: Core의 "Sword")와 일치하면 기존 등록 키를 사용합니다.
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

            if (IsCommon(normalized))
            {
                return CommonKey;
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
        /// 무기군 키를 등록하고 할당된 정수 ID를 반환합니다. 이미 등록된 키면 기존 ID를 유지하고 메타데이터만 갱신합니다.
        /// </summary>
        public static int Register(
            string weaponClassKey,
            string displayName = null,
            bool isPlayable = true,
            int sortOrder = int.MaxValue)
        {
            string normalized = NormalizeKey(weaponClassKey);
            if (string.IsNullOrEmpty(normalized))
            {
                return InvalidId;
            }

            bool isCommonKey = string.Equals(normalized, CommonKey, StringComparison.OrdinalIgnoreCase);
            bool effectivePlayable = !isCommonKey && isPlayable;

            if (_keyToId.TryGetValue(normalized, out int existingId))
            {
                WeaponClassMetadata current = _idToMetadata[existingId];
                string updatedDisplay = !string.IsNullOrWhiteSpace(displayName)
                    ? displayName.Trim()
                    : current.DefaultDisplayName;
                int updatedSortOrder = sortOrder != int.MaxValue ? sortOrder : current.SortOrder;
                bool updatedPlayable = isCommonKey ? false : effectivePlayable;
                _idToMetadata[existingId] = new WeaponClassMetadata(existingId, current.Key, updatedDisplay, updatedPlayable, updatedSortOrder);
                return existingId;
            }

            int newId = _idToKey.Count;
            string effectiveDisplay = !string.IsNullOrWhiteSpace(displayName)
                ? displayName.Trim()
                : ExtractShortName(normalized);
            int effectiveSortOrder = sortOrder != int.MaxValue ? sortOrder : (1000 + newId);

            _idToKey.Add(normalized);
            _keyToId[normalized] = newId;
            _idToMetadata.Add(new WeaponClassMetadata(newId, normalized, effectiveDisplay, effectivePlayable, effectiveSortOrder));
            return newId;
        }

        /// <summary>
        /// 특정 모드 컨텍스트("Core" 또는 유저 모드 폴더명)로 무기군을 등록합니다.
        /// 유저 모드의 비네임스페이스 키는 자동으로 "modId:weaponClass"로 정규화됩니다.
        /// </summary>
        public static int RegisterForMod(
            string modId,
            string className,
            string displayName = null,
            bool isPlayable = true,
            int sortOrder = int.MaxValue)
        {
            string qualified = QualifyKey(modId, className);
            return Register(qualified, displayName, isPlayable, sortOrder);
        }

        /// <summary>
        /// 등록된 무기군 키의 정수 ID를 반환합니다. 미등록 키면 InvalidId(-1)를 반환합니다.
        /// </summary>
        public static int GetId(string weaponClassKey)
        {
            string normalized = NormalizeKey(weaponClassKey);
            if (string.IsNullOrEmpty(normalized))
            {
                return InvalidId;
            }

            return _keyToId.TryGetValue(normalized, out int id) ? id : InvalidId;
        }

        /// <summary>
        /// 키가 등록되어 있으면 기존 ID를 반환하고, 미등록이면 즉시 등록한 뒤 신규 ID를 반환합니다.
        /// </summary>
        public static int GetOrRegister(string weaponClassKey)
        {
            return TryGetId(weaponClassKey, out int existingId) ? existingId : Register(weaponClassKey);
        }

        /// <summary>
        /// 등록된 무기군 키의 정수 ID 조회를 시도합니다.
        /// </summary>
        public static bool TryGetId(string weaponClassKey, out int id)
        {
            string normalized = NormalizeKey(weaponClassKey);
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
        /// 정수 무기군 ID에 대응하는 정규 키 문자열을 반환합니다. 범위 밖이면 빈 문자열을 반환합니다.
        /// </summary>
        public static string GetName(int weaponClassId)
        {
            if (weaponClassId < 0 || weaponClassId >= _idToKey.Count)
            {
                return string.Empty;
            }

            return _idToKey[weaponClassId];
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

        public static bool TryParse(string raw, out string weaponClassKey)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                weaponClassKey = CommonKey;
                return false;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "All", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, CommonKey, StringComparison.OrdinalIgnoreCase))
            {
                weaponClassKey = CommonKey;
                return true;
            }

            weaponClassKey = GetCanonicalKey(trimmed);
            return !string.IsNullOrEmpty(weaponClassKey);
        }

        public static bool IsRegistered(string weaponClassKey)
        {
            return GetId(weaponClassKey) >= 0;
        }

        public static bool IsRegistered(int weaponClassId)
        {
            return weaponClassId >= 0 && weaponClassId < _idToKey.Count;
        }

        public static bool IsCommon(string weaponClassKey)
        {
            string normalized = NormalizeKey(weaponClassKey);
            return string.IsNullOrEmpty(normalized) ||
                   string.Equals(normalized, CommonKey, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsCommon(int weaponClassId)
        {
            return weaponClassId == CommonId;
        }

        public static bool AreEqual(string left, string right)
        {
            return string.Equals(NormalizeKey(left), NormalizeKey(right), StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryGetMetadata(string weaponClassKey, out WeaponClassMetadata metadata)
        {
            if (TryGetId(weaponClassKey, out int id))
            {
                metadata = _idToMetadata[id];
                return true;
            }

            metadata = default;
            return false;
        }

        public static bool TryGetMetadata(int weaponClassId, out WeaponClassMetadata metadata)
        {
            if (weaponClassId >= 0 && weaponClassId < _idToMetadata.Count)
            {
                metadata = _idToMetadata[weaponClassId];
                return true;
            }

            metadata = default;
            return false;
        }

        /// <summary>
        /// 등록된 모든 무기군 키를 등록 순서대로 반환합니다. (인덱스 0은 항상 "Common")
        /// </summary>
        public static IReadOnlyList<string> GetAllNames()
        {
            return _idToKey;
        }

        /// <summary>
        /// Common을 제외한 플레이 가능 무기군 키 목록을 sortOrder -> 등록 ID 오름차순으로 반환합니다.
        /// </summary>
        public static List<string> GetPlayableClassKeys()
        {
            var playable = new List<WeaponClassMetadata>(_idToMetadata.Count);
            for (int i = 0; i < _idToMetadata.Count; i++)
            {
                WeaponClassMetadata meta = _idToMetadata[i];
                if (meta.IsPlayable && !IsCommon(meta.Key))
                {
                    playable.Add(meta);
                }
            }

            playable.Sort((left, right) =>
            {
                int sortCompare = left.SortOrder.CompareTo(right.SortOrder);
                return sortCompare != 0 ? sortCompare : left.Id.CompareTo(right.Id);
            });

            var result = new List<string>(playable.Count);
            for (int i = 0; i < playable.Count; i++)
            {
                result.Add(playable[i].Key);
            }

            return result;
        }

        /// <summary>
        /// 무기군 표시 이름을 LocalizationManager("weaponClass.&lt;key&gt;.name")를 경유해 반환합니다.
        /// 번역 키가 없으면 YAML displayName -> 네임스페이스 제거 단축명 순으로 폴백합니다.
        /// </summary>
        public static string GetDisplayName(string weaponClassKey)
        {
            string canonical = GetCanonicalKey(weaponClassKey);
            if (string.IsNullOrEmpty(canonical))
            {
                canonical = CommonKey;
            }

            string fallback = ResolveFallbackDisplayName(canonical);
            string locKey = $"weaponClass.{canonical}.name";
            return _localizationResolver != null ? _localizationResolver(locKey, fallback) : fallback;
        }

        /// <summary>
        /// 정수 무기군 ID의 다국어 표시 이름을 반환합니다.
        /// </summary>
        public static string GetDisplayName(int weaponClassId)
        {
            string key = GetName(weaponClassId);
            return GetDisplayName(string.IsNullOrEmpty(key) ? CommonKey : key);
        }

        public static bool IsCommonOnly(IReadOnlyList<string> itemClasses)
        {
            if (itemClasses == null || itemClasses.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < itemClasses.Count; i++)
            {
                if (IsCommon(itemClasses[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool ContainsWeaponClass(IReadOnlyList<string> itemClasses, string targetWeaponClass)
        {
            if (itemClasses == null || itemClasses.Count == 0)
            {
                return false;
            }

            string normalizedTarget = NormalizeKey(targetWeaponClass);
            if (string.IsNullOrEmpty(normalizedTarget))
            {
                return false;
            }

            for (int i = 0; i < itemClasses.Count; i++)
            {
                if (string.Equals(NormalizeKey(itemClasses[i]), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool MatchesWeaponClass(
            IReadOnlyList<string> itemClasses,
            string targetWeaponClass,
            bool includeCommon = true)
        {
            string normalizedTarget = NormalizeKey(targetWeaponClass);
            bool targetIsCommon = string.IsNullOrEmpty(normalizedTarget) ||
                                  string.Equals(normalizedTarget, CommonKey, StringComparison.OrdinalIgnoreCase);

            if (itemClasses == null || itemClasses.Count == 0)
            {
                return includeCommon || targetIsCommon;
            }

            for (int i = 0; i < itemClasses.Count; i++)
            {
                string entry = NormalizeKey(itemClasses[i]);
                if (string.IsNullOrEmpty(entry) || string.Equals(entry, CommonKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (includeCommon || targetIsCommon)
                    {
                        return true;
                    }
                }
                else if (!targetIsCommon && string.Equals(entry, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool MatchesWeaponClass(
            IReadOnlyList<string> itemClasses,
            int targetWeaponClassId,
            bool includeCommon = true)
        {
            string key = GetName(targetWeaponClassId);
            if (string.IsNullOrEmpty(key) && targetWeaponClassId != CommonId)
            {
                return false;
            }

            return MatchesWeaponClass(itemClasses, string.IsNullOrEmpty(key) ? CommonKey : key, includeCommon);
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

            if (string.Equals(canonicalKey, CommonKey, StringComparison.OrdinalIgnoreCase))
            {
                return DefaultCommonDisplayName;
            }

            return ExtractShortName(canonicalKey);
        }

        private static string ExtractShortName(string canonicalKey)
        {
            if (string.IsNullOrEmpty(canonicalKey))
            {
                return DefaultCommonDisplayName;
            }

            int colonIdx = canonicalKey.LastIndexOf(':');
            if (colonIdx >= 0 && colonIdx + 1 < canonicalKey.Length)
            {
                return canonicalKey.Substring(colonIdx + 1);
            }

            return canonicalKey;
        }
    }
}
