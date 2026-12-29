using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 세이브 JSON(JsonUtility) 및 Unity 인스펙터 직렬화용 커스텀 스탯 항목입니다.
/// 정수 ID가 아닌 정규 문자열 키(예: "mymod:critRate")만 기록하여 모드 로드 순서 변동에도 안전합니다.
/// </summary>
[Serializable]
public class CustomStatEntry
{
    public string statId;
    public float value;
}

[Serializable]
public class CharacterStat
{
    /// <summary>기본 유닛 1칸 이동 시 소모되는 스태미나 비용 (플레이어 기준 4).</summary>
    public const int DefaultMoveStaminaCost = 4;

    /// <summary>이동 1칸당 스태미나 비용의 전역 최소 하한 (할인 중첩 시 최소 1).</summary>
    public const int MinMoveStaminaCost = 1;

    public float maxHealth;
    public float maxStamina;
    public float staminaRegenPerSecond;

    /// <summary>
    /// 1칸 자발적 이동 시 소모되는 기본 스태미나 비용 (플레이어 기본 4, 적 체급별 차등).
    /// </summary>
    public int moveStaminaCost = DefaultMoveStaminaCost;

    /// <summary>
    /// 세이브 JSON(JsonUtility) 및 인스펙터에 영속 저장되는 커스텀 스탯 목록(string 키 고정).
    /// </summary>
    public List<CustomStatEntry> customStatEntries = new List<CustomStatEntry>();

    /// <summary>
    /// YAML(StarterKits, Enemies 등) 역직렬화 편의용 맵 입력(예: customStats: { "mymod:critRate": 0.15 }).
    /// Unity JsonUtility는 Dictionary/프로퍼티를 직렬화하지 않으므로 세이브 JSON에는 customStatEntries만 기록됩니다.
    /// </summary>
    public Dictionary<string, float> customStats { get; set; }

    // 전투 핫패스 무할당 조회용 정수 ID 인덱스 캐시 (직렬화 제외)
    [NonSerialized] private float[] _indexedValues;
    [NonSerialized] private bool[] _indexedHasValue;
    [NonSerialized] private int _indexedRegistryVersion = -1;

    /// <summary>
    /// 직렬화된 커스텀 스탯 목록을 읽기 전용으로 반환합니다. (필요 시 YAML 입력을 먼저 동기화)
    /// </summary>
    public IReadOnlyList<CustomStatEntry> CustomStatEntries
    {
        get
        {
            if (customStats != null && customStats.Count > 0)
            {
                SyncFromYamlCustomStats(modId: null, registerMissing: false);
            }
            return customStatEntries;
        }
    }

    /// <summary>
    /// YAML의 customStats 맵 및 customStatEntries 키를 모드 컨텍스트 기준으로 정규화·병합합니다.
    /// </summary>
    public void SyncFromYamlCustomStats(string modId = null, bool registerMissing = false)
    {
        if (customStatEntries == null)
        {
            customStatEntries = new List<CustomStatEntry>();
        }

        if (!string.IsNullOrEmpty(modId) && customStatEntries.Count > 0)
        {
            for (int i = 0; i < customStatEntries.Count; i++)
            {
                CustomStatEntry entry = customStatEntries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.statId)) continue;

                string resolved = ResolveAndOptionallyRegisterKey(modId, entry.statId, registerMissing);
                if (!string.IsNullOrEmpty(resolved))
                {
                    entry.statId = resolved;
                }
            }
        }

        if (customStats != null && customStats.Count > 0)
        {
            foreach (KeyValuePair<string, float> kvp in customStats)
            {
                if (string.IsNullOrWhiteSpace(kvp.Key)) continue;

                string resolved = ResolveAndOptionallyRegisterKey(modId, kvp.Key, registerMissing);
                if (string.IsNullOrEmpty(resolved)) continue;

                if (TryAssignBuiltInStat(resolved, kvp.Value))
                {
                    continue;
                }

                UpsertSerializedCustomStat(resolved, kvp.Value);
            }

            customStats = null;
        }

        _indexedRegistryVersion = -1;
    }

    /// <summary>
    /// 정수 스탯 ID로 현재 값을 O(1) 무할당 조회합니다. (전투 핫패스용)
    /// </summary>
    public float GetStatValue(int statId)
    {
        switch (statId)
        {
            case StatTargetRegistry.MaxStaminaId:
                return maxStamina;
            case StatTargetRegistry.StaminaRegenId:
                return staminaRegenPerSecond;
            case StatTargetRegistry.MaxHealthId:
                return maxHealth;
            case StatTargetRegistry.MoveStaminaCostId:
                return moveStaminaCost > 0 ? moveStaminaCost : DefaultMoveStaminaCost;
        }

        if (statId < 0)
        {
            return 0f;
        }

        EnsureIndexedCache();
        if (_indexedValues != null && statId < _indexedValues.Length && _indexedHasValue[statId])
        {
            return _indexedValues[statId];
        }

        return StatTargetRegistry.TryGetMetadata(statId, out StatTargetMetadata meta)
            ? meta.DefaultBaseValue
            : 0f;
    }

    /// <summary>
    /// 문자열 스탯 키로 값을 조회합니다. 레지스트리 미등록 고아 커스텀 스탯도 customStatEntries에서 조회합니다.
    /// </summary>
    public float GetStatValue(string statKey)
    {
        if (string.IsNullOrWhiteSpace(statKey))
        {
            return 0f;
        }

        if (StatTargetRegistry.TryGetId(statKey, out int statId))
        {
            return GetStatValue(statId);
        }

        if (TryGetCustomStatEntry(statKey, out float savedValue))
        {
            return savedValue;
        }

        return 0f;
    }

    /// <summary>
    /// 정수 스탯 ID에 값을 기록합니다.
    /// 전투 런타임 재계산에서는 syncSerializedEntries=false로 호출하여 GC 할당과 문자열 검색을 완전히 차단합니다.
    /// </summary>
    public void SetStatValue(int statId, float value, bool syncSerializedEntries = true)
    {
        switch (statId)
        {
            case StatTargetRegistry.MaxStaminaId:
                maxStamina = value;
                return;
            case StatTargetRegistry.StaminaRegenId:
                staminaRegenPerSecond = value;
                return;
            case StatTargetRegistry.MaxHealthId:
                maxHealth = value;
                return;
            case StatTargetRegistry.MoveStaminaCostId:
                moveStaminaCost = Mathf.Max(MinMoveStaminaCost, Mathf.RoundToInt(value));
                return;
        }

        if (statId < 0)
        {
            return;
        }

        EnsureIndexedCache(statId + 1);
        _indexedValues[statId] = value;
        _indexedHasValue[statId] = true;

        if (syncSerializedEntries)
        {
            string key = StatTargetRegistry.GetName(statId);
            if (!string.IsNullOrEmpty(key))
            {
                UpsertSerializedCustomStat(key, value);
            }
        }
    }

    /// <summary>
    /// 문자열 스탯 키에 값을 기록하고 직렬화 엔트리(string 키)와 정수 인덱스 캐시를 동기화합니다.
    /// </summary>
    public void SetStatValue(string statKey, float value)
    {
        if (string.IsNullOrWhiteSpace(statKey))
        {
            return;
        }

        if (customStats != null && customStats.Count > 0)
        {
            SyncFromYamlCustomStats(modId: null, registerMissing: false);
        }

        string canonical = StatTargetRegistry.GetCanonicalKey(statKey);
        if (string.IsNullOrEmpty(canonical))
        {
            return;
        }

        if (TryAssignBuiltInStat(canonical, value))
        {
            return;
        }

        UpsertSerializedCustomStat(canonical, value);
        if (StatTargetRegistry.TryGetId(canonical, out int statId) && statId >= StatTargetRegistry.BuiltInStatCount)
        {
            EnsureIndexedCache(statId + 1);
            _indexedValues[statId] = value;
            _indexedHasValue[statId] = true;
        }
    }

    /// <summary>
    /// 직렬화된 커스텀 스탯 엔트리에서 문자열 키 기준으로 값을 조회합니다.
    /// </summary>
    public bool TryGetCustomStatEntry(string statKey, out float value)
    {
        value = 0f;
        if (string.IsNullOrWhiteSpace(statKey))
        {
            return false;
        }

        if (customStats != null && customStats.Count > 0)
        {
            SyncFromYamlCustomStats(modId: null, registerMissing: false);
        }

        if (customStatEntries == null || customStatEntries.Count == 0)
        {
            return false;
        }

        string normalized = StatTargetRegistry.NormalizeKey(statKey);
        for (int i = 0; i < customStatEntries.Count; i++)
        {
            CustomStatEntry entry = customStatEntries[i];
            if (entry != null && StatTargetRegistry.AreEqual(entry.statId, normalized))
            {
                value = entry.value;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 기본 4종 스탯과 커스텀 스탯(string 키 기반)을 모두 깊은 복사합니다.
    /// </summary>
    public CharacterStat Clone()
    {
        if (customStats != null && customStats.Count > 0)
        {
            SyncFromYamlCustomStats(modId: null, registerMissing: false);
        }

        var copy = new CharacterStat
        {
            maxHealth = maxHealth,
            maxStamina = maxStamina,
            staminaRegenPerSecond = staminaRegenPerSecond,
            moveStaminaCost = moveStaminaCost > 0 ? moveStaminaCost : DefaultMoveStaminaCost,
            customStatEntries = new List<CustomStatEntry>(customStatEntries != null ? customStatEntries.Count : 0)
        };

        if (customStatEntries != null)
        {
            for (int i = 0; i < customStatEntries.Count; i++)
            {
                CustomStatEntry entry = customStatEntries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.statId)) continue;

                copy.customStatEntries.Add(new CustomStatEntry
                {
                    statId = StatTargetRegistry.GetCanonicalKey(entry.statId),
                    value = entry.value
                });
            }
        }

        return copy;
    }

    private void EnsureIndexedCache(int minCapacity = 0)
    {
        if (customStats != null && customStats.Count > 0)
        {
            SyncFromYamlCustomStats(modId: null, registerMissing: false);
        }

        int registryVersion = StatTargetRegistry.Version;
        int targetLength = Math.Max(StatTargetRegistry.Count, minCapacity);
        if (_indexedRegistryVersion == registryVersion &&
            _indexedValues != null &&
            _indexedHasValue != null &&
            _indexedValues.Length >= targetLength)
        {
            return;
        }

        if (_indexedRegistryVersion == registryVersion &&
            _indexedValues != null &&
            _indexedHasValue != null &&
            _indexedValues.Length < targetLength)
        {
            int oldLen = _indexedValues.Length;
            Array.Resize(ref _indexedValues, targetLength);
            Array.Resize(ref _indexedHasValue, targetLength);
            for (int i = oldLen; i < targetLength; i++)
            {
                _indexedHasValue[i] = false;
            }
            return;
        }

        _indexedValues = new float[targetLength];
        _indexedHasValue = new bool[targetLength];
        _indexedRegistryVersion = registryVersion;

        if (customStatEntries != null)
        {
            for (int i = 0; i < customStatEntries.Count; i++)
            {
                CustomStatEntry entry = customStatEntries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.statId)) continue;

                if (StatTargetRegistry.TryGetId(entry.statId, out int id) &&
                    id >= StatTargetRegistry.BuiltInStatCount &&
                    id < _indexedValues.Length)
                {
                    _indexedValues[id] = entry.value;
                    _indexedHasValue[id] = true;
                }
            }
        }
    }

    private bool TryAssignBuiltInStat(string canonicalKey, float value)
    {
        if (string.Equals(canonicalKey, StatTargetRegistry.MaxHealthKey, StringComparison.OrdinalIgnoreCase))
        {
            maxHealth = value;
            return true;
        }

        if (string.Equals(canonicalKey, StatTargetRegistry.MaxStaminaKey, StringComparison.OrdinalIgnoreCase))
        {
            maxStamina = value;
            return true;
        }

        if (string.Equals(canonicalKey, StatTargetRegistry.StaminaRegenKey, StringComparison.OrdinalIgnoreCase))
        {
            staminaRegenPerSecond = value;
            return true;
        }

        if (string.Equals(canonicalKey, StatTargetRegistry.MoveStaminaCostKey, StringComparison.OrdinalIgnoreCase))
        {
            moveStaminaCost = Mathf.Max(MinMoveStaminaCost, Mathf.RoundToInt(value));
            return true;
        }

        return false;
    }

    private void UpsertSerializedCustomStat(string canonicalKey, float value)
    {
        if (customStatEntries == null)
        {
            customStatEntries = new List<CustomStatEntry>();
        }

        for (int i = 0; i < customStatEntries.Count; i++)
        {
            CustomStatEntry entry = customStatEntries[i];
            if (entry != null && StatTargetRegistry.AreEqual(entry.statId, canonicalKey))
            {
                entry.statId = canonicalKey;
                entry.value = value;
                return;
            }
        }

        customStatEntries.Add(new CustomStatEntry
        {
            statId = canonicalKey,
            value = value
        });
    }

    private static string ResolveAndOptionallyRegisterKey(string modId, string rawKey, bool registerMissing)
    {
        string resolved = !string.IsNullOrEmpty(modId)
            ? StatTargetRegistry.ResolveKeyForMod(modId, rawKey)
            : StatTargetRegistry.GetCanonicalKey(rawKey);

        if (string.IsNullOrEmpty(resolved))
        {
            return string.Empty;
        }

        if (registerMissing && !StatTargetRegistry.IsRegistered(resolved))
        {
            int newId = StatTargetRegistry.RegisterForMod(modId, rawKey);
            if (newId >= 0)
            {
                return StatTargetRegistry.GetName(newId);
            }
        }

        return resolved;
    }
}
