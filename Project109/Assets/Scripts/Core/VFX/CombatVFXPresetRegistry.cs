using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 등록된 전투 VFX 프리셋 1종의 메타데이터(정수 ID, 정규 키, 기본 색상, 기본 지속 시간, 폴백 프로시저럴 ID, 언스케일드 타임 여부)입니다.
/// </summary>
public readonly struct CombatVFXPresetMetadata
{
    public int Id { get; }
    public string Key { get; }
    public Color DefaultColor { get; }
    public float DefaultDuration { get; }
    public int FallbackProceduralPresetId { get; }
    public bool UseUnscaledTime { get; }

    public CombatVFXPresetMetadata(
        int id,
        string key,
        Color defaultColor,
        float defaultDuration,
        int fallbackProceduralPresetId,
        bool useUnscaledTime)
    {
        Id = id;
        Key = key ?? string.Empty;
        DefaultColor = defaultColor;
        DefaultDuration = defaultDuration > 0f ? defaultDuration : CombatVFXPresetRegistry.DefaultCustomDuration;
        FallbackProceduralPresetId = fallbackProceduralPresetId;
        UseUnscaledTime = useUnscaledTime;
    }
}

/// <summary>
/// 전투 VFX 프리셋의 문자열 키와 정수 ID 간 양방향 매핑, 네임스페이스 정규화("modId:preset"),
/// 기본 색상·지속 시간·폴백 프로시저럴 프리셋 메타데이터를 관리하는 전역 레지스트리입니다.
/// - None(0) 및 공용 프로시저럴 프리셋 15종(1..15)을 불변 ID로 선등록하며,
///   유저 모드 및 Lua 스크립트는 동적 ID(16+)로 커스텀 VFX 프리셋을 확장 등록할 수 있습니다.
/// - 전투 핫패스(CombatVFXManager.Play/RentFromPool/ReturnToPool)는 정수 ID로 O(1) 인덱싱해
///   문자열 비교 및 딕셔너리 조회를 피합니다.
/// </summary>
public static class CombatVFXPresetRegistry
{
    public const int InvalidId = -1;
    public const string CoreModId = "Core";

    public const string NoneKey = "None";
    public const int NoneId = 0;

    public const string SlashKey = "Slash";
    public const int SlashId = 1;

    public const string ThrustKey = "Thrust";
    public const int ThrustId = 2;

    public const string ProjectileKey = "Projectile";
    public const int ProjectileId = 3;

    public const string AoEWaveKey = "AoEWave";
    public const int AoEWaveId = 4;

    public const string HitImpactKey = "HitImpact";
    public const int HitImpactId = 5;

    public const string ShieldGainKey = "ShieldGain";
    public const int ShieldGainId = 6;

    public const string ShieldBlockKey = "ShieldBlock";
    public const int ShieldBlockId = 7;

    public const string ShieldBreakKey = "ShieldBreak";
    public const int ShieldBreakId = 8;

    public const string HealKey = "Heal";
    public const int HealId = 9;

    public const string BuffAuraKey = "BuffAura";
    public const int BuffAuraId = 10;

    public const string DebuffMarkKey = "DebuffMark";
    public const int DebuffMarkId = 11;

    public const string StepDustKey = "StepDust";
    public const int StepDustId = 12;

    public const string DashDustKey = "DashDust";
    public const int DashDustId = 13;

    public const string DeathBurstKey = "DeathBurst";
    public const int DeathBurstId = 14;

    public const string PlayerDeathKey = "PlayerDeath";
    public const int PlayerDeathId = 15;

    /// <summary>None(0) + 기본 공용 프로시저럴 프리셋 15종 = 16개 불변 슬롯.</summary>
    public const int BuiltInPresetCount = 16;

    /// <summary>재생 가능한 기본 공용 프로시저럴 프리셋 수 (1..15).</summary>
    public const int BuiltInPlayablePresetCount = 15;

    public const float DefaultCustomDuration = 0.30f;

    private static readonly Dictionary<string, int> _keyToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> _idToKey = new List<string>(24);
    private static readonly List<CombatVFXPresetMetadata> _idToMetadata = new List<CombatVFXPresetMetadata>(24);

    /// <summary>
    /// 레지스트리 변경(Reset 또는 신규 프리셋 등록)마다 증가하는 세대 카운터입니다.
    /// CardData 등의 사전 파싱 캐시 무효화에 사용됩니다.
    /// </summary>
    public static int Version { get; private set; }

    /// <summary>
    /// Reset() 호출마다 증가하는 초기화 세대 카운터입니다.
    /// CombatVFXManager가 모드 재로드 시 구 커스텀 풀을 안전하게 비우는 데 사용합니다.
    /// </summary>
    public static int ResetGeneration { get; private set; }

    static CombatVFXPresetRegistry()
    {
        Reset();
    }

    public static int Count => _idToKey.Count;

    /// <summary>
    /// 레지스트리를 초기화하고 None(0) 및 기본 15종 공용 프로시저럴 VFX 프리셋(1..15)을 불변 ID 순서로 선등록합니다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Reset()
    {
        _keyToId.Clear();
        _idToKey.Clear();
        _idToMetadata.Clear();

        RegisterBuiltIn(NoneKey, Color.white, DefaultCustomDuration, NoneId, useUnscaledTime: false);
        RegisterBuiltIn(SlashKey, new Color(0.98f, 0.92f, 0.78f, 1f), 0.24f, SlashId, useUnscaledTime: false);
        RegisterBuiltIn(ThrustKey, new Color(0.95f, 0.96f, 1.00f, 1f), 0.22f, ThrustId, useUnscaledTime: false);
        RegisterBuiltIn(ProjectileKey, new Color(1.00f, 0.78f, 0.36f, 1f), 0.30f, ProjectileId, useUnscaledTime: false);
        RegisterBuiltIn(AoEWaveKey, new Color(1.00f, 0.56f, 0.24f, 1f), 0.36f, AoEWaveId, useUnscaledTime: false);
        RegisterBuiltIn(HitImpactKey, new Color(1.00f, 0.42f, 0.26f, 1f), 0.26f, HitImpactId, useUnscaledTime: false);
        RegisterBuiltIn(ShieldGainKey, new Color(0.36f, 0.78f, 1.00f, 1f), 0.42f, ShieldGainId, useUnscaledTime: false);
        RegisterBuiltIn(ShieldBlockKey, new Color(0.58f, 0.90f, 1.00f, 1f), 0.24f, ShieldBlockId, useUnscaledTime: false);
        RegisterBuiltIn(ShieldBreakKey, new Color(0.70f, 0.95f, 1.00f, 1f), 0.44f, ShieldBreakId, useUnscaledTime: false);
        RegisterBuiltIn(HealKey, new Color(0.32f, 0.90f, 0.56f, 1f), 0.50f, HealId, useUnscaledTime: false);
        RegisterBuiltIn(BuffAuraKey, new Color(0.98f, 0.80f, 0.28f, 1f), 0.52f, BuffAuraId, useUnscaledTime: false);
        RegisterBuiltIn(DebuffMarkKey, new Color(0.72f, 0.34f, 0.92f, 1f), 0.48f, DebuffMarkId, useUnscaledTime: false);
        RegisterBuiltIn(StepDustKey, new Color(0.76f, 0.70f, 0.60f, 0.72f), 0.26f, StepDustId, useUnscaledTime: false);
        RegisterBuiltIn(DashDustKey, new Color(0.88f, 0.84f, 0.74f, 0.92f), 0.40f, DashDustId, useUnscaledTime: false);
        RegisterBuiltIn(DeathBurstKey, new Color(0.92f, 0.26f, 0.22f, 1f), 0.55f, DeathBurstId, useUnscaledTime: false);
        RegisterBuiltIn(PlayerDeathKey, new Color(0.98f, 0.22f, 0.26f, 1f), 0.85f, PlayerDeathId, useUnscaledTime: true);

        unchecked
        {
            ResetGeneration++;
            Version++;
        }
    }

    private static void RegisterBuiltIn(
        string key,
        Color defaultColor,
        float defaultDuration,
        int fallbackProceduralPresetId,
        bool useUnscaledTime)
    {
        int id = _idToKey.Count;
        _idToKey.Add(key);
        _keyToId[key] = id;
        _idToMetadata.Add(new CombatVFXPresetMetadata(
            id,
            key,
            defaultColor,
            defaultDuration,
            fallbackProceduralPresetId,
            useUnscaledTime));
    }

    /// <summary>
    /// VFX 프리셋 키를 정규화합니다. ("Core:Slash"는 Core 표준 키 "Slash"로 정규화)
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
    /// 모드 ID와 프리셋 이름을 결합해 네임스페이스 키("modId:preset")를 생성합니다.
    /// Core 모드이거나 이미 ':' 네임스페이스가 포함된 경우 중복 접두사를 붙이지 않습니다.
    /// </summary>
    public static string QualifyKey(string modId, string presetName)
    {
        if (string.IsNullOrWhiteSpace(presetName))
        {
            return string.Empty;
        }

        string trimmed = presetName.Trim();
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
    /// 특정 모드(modId) 내부의 카드 YAML 등에 기재된 VFX 프리셋 참조 문자열을 정규화합니다.
    /// - 이미 ':' 네임스페이스가 있으면 그대로 정규화합니다.
    /// - 이미 등록된 키(예: Core 기본 15종 또는 "None")와 일치하면 기존 등록 키를 사용합니다.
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
    /// 등록된 키라면 등록 시점의 정규 대소문자 표기를, 미등록이면 정규화 키를 반환합니다.
    /// </summary>
    public static string GetCanonicalKey(string rawKey)
    {
        string normalized = NormalizeKey(rawKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        return _keyToId.TryGetValue(normalized, out int id) ? _idToKey[id] : normalized;
    }

    /// <summary>
    /// VFX 프리셋 키를 동적 레지스트리에 등록하고 할당된 정수 ID를 반환합니다.
    /// - 이미 등록된 기본 프리셋(0..15)은 기존 공용 모양·색상·타이밍 불변성을 유지하며 기존 ID를 반환합니다.
    /// - 커스텀 프리셋(16+)이 이미 등록되어 있으면 기존 ID를 유지하고 지정된 메타데이터만 갱신합니다.
    /// </summary>
    public static int Register(
        string presetKey,
        string defaultColorHex = null,
        float defaultDuration = 0f,
        string fallbackPresetKey = null,
        bool useUnscaledTime = false)
    {
        string normalized = NormalizeKey(presetKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        bool hasParsedColor = CombatVFXPresetUtility.TryParseColor(defaultColorHex, out Color parsedColor);
        int resolvedFallbackId = ResolveFallbackProceduralId(fallbackPresetKey);

        if (_keyToId.TryGetValue(normalized, out int existingId))
        {
            // 기본 16종(None + 공용 15종)의 모양·색상·타이밍은 불변으로 보호합니다.
            if (existingId < BuiltInPresetCount)
            {
                return existingId;
            }

            CombatVFXPresetMetadata current = _idToMetadata[existingId];
            Color updatedColor = hasParsedColor ? parsedColor : current.DefaultColor;
            float updatedDuration = defaultDuration > 0f ? defaultDuration : current.DefaultDuration;
            int updatedFallback = !string.IsNullOrWhiteSpace(fallbackPresetKey)
                ? resolvedFallbackId
                : current.FallbackProceduralPresetId;
            bool updatedUnscaled = useUnscaledTime;

            _idToMetadata[existingId] = new CombatVFXPresetMetadata(
                existingId,
                current.Key,
                updatedColor,
                updatedDuration,
                updatedFallback,
                updatedUnscaled);
            return existingId;
        }

        int newId = _idToKey.Count;
        Color effectiveColor = hasParsedColor ? parsedColor : Color.white;
        float effectiveDuration = defaultDuration > 0f ? defaultDuration : DefaultCustomDuration;

        _idToKey.Add(normalized);
        _keyToId[normalized] = newId;
        _idToMetadata.Add(new CombatVFXPresetMetadata(
            newId,
            normalized,
            effectiveColor,
            effectiveDuration,
            resolvedFallbackId,
            useUnscaledTime));

        unchecked
        {
            Version++;
        }

        return newId;
    }

    /// <summary>
    /// 특정 모드 컨텍스트("Core" 또는 유저 모드 폴더명)로 VFX 프리셋을 등록합니다.
    /// 유저 모드의 비네임스페이스 프리셋명은 자동으로 "modId:presetName"으로 정규화됩니다.
    /// </summary>
    public static int RegisterForMod(
        string modId,
        string presetName,
        string defaultColorHex = null,
        float defaultDuration = 0f,
        string fallbackPresetKey = null,
        bool useUnscaledTime = false)
    {
        string qualified = QualifyKey(modId, presetName);
        return Register(qualified, defaultColorHex, defaultDuration, fallbackPresetKey, useUnscaledTime);
    }

    /// <summary>
    /// 키가 등록되어 있으면 기존 ID를 반환하고, 미등록이면 즉시 등록한 뒤 신규 ID를 반환합니다.
    /// </summary>
    public static int GetOrRegister(string presetKey)
    {
        return TryGetId(presetKey, out int existingId) ? existingId : Register(presetKey);
    }

    /// <summary>
    /// 등록된 VFX 프리셋 키의 정수 ID를 반환합니다. 미등록 키면 InvalidId(-1)를 반환합니다.
    /// </summary>
    public static int GetId(string presetKey)
    {
        string normalized = NormalizeKey(presetKey);
        if (string.IsNullOrEmpty(normalized))
        {
            return InvalidId;
        }

        return _keyToId.TryGetValue(normalized, out int id) ? id : InvalidId;
    }

    /// <summary>
    /// 등록된 VFX 프리셋 키의 정수 ID 조회를 시도합니다.
    /// </summary>
    public static bool TryGetId(string presetKey, out int id)
    {
        string normalized = NormalizeKey(presetKey);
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
    /// 정수 프리셋 ID에 대응하는 정규 키 문자열을 반환합니다. 범위 밖이면 빈 문자열을 반환합니다.
    /// </summary>
    public static string GetName(int presetId)
    {
        if (presetId < 0 || presetId >= _idToKey.Count)
        {
            return string.Empty;
        }

        return _idToKey[presetId];
    }

    /// <summary>
    /// 정수 프리셋 ID의 메타데이터를 O(1) 조회합니다.
    /// </summary>
    public static bool TryGetMetadata(int presetId, out CombatVFXPresetMetadata metadata)
    {
        if (presetId < 0 || presetId >= _idToMetadata.Count)
        {
            metadata = default;
            return false;
        }

        metadata = _idToMetadata[presetId];
        return true;
    }

    /// <summary>
    /// 정수 프리셋 ID의 기본 시맨틱 색상을 O(1) 조회합니다. 범위 밖이면 Color.white를 반환합니다.
    /// </summary>
    public static Color GetDefaultColor(int presetId)
    {
        if (presetId < 0 || presetId >= _idToMetadata.Count)
        {
            return Color.white;
        }

        return _idToMetadata[presetId].DefaultColor;
    }

    /// <summary>
    /// 프리셋 키의 기본 시맨틱 색상을 조회합니다. 미등록이면 Color.white를 반환합니다.
    /// </summary>
    public static Color GetDefaultColor(string presetKey)
    {
        int id = GetId(presetKey);
        return id >= 0 ? GetDefaultColor(id) : Color.white;
    }

    /// <summary>
    /// 정수 프리셋 ID의 기본 지속 시간(초)을 O(1) 조회합니다.
    /// </summary>
    public static float GetDefaultDuration(int presetId)
    {
        if (presetId < 0 || presetId >= _idToMetadata.Count)
        {
            return DefaultCustomDuration;
        }

        return _idToMetadata[presetId].DefaultDuration;
    }

    /// <summary>
    /// 커스텀 프리팹이 없을 때 사용할 기본 프로시저럴 프리셋 ID(1..15)를 O(1) 조회합니다.
    /// </summary>
    public static int GetFallbackProceduralPresetId(int presetId)
    {
        if (presetId < 0 || presetId >= _idToMetadata.Count)
        {
            return HitImpactId;
        }

        return _idToMetadata[presetId].FallbackProceduralPresetId;
    }

    /// <summary>
    /// 정수 프리셋 ID의 기본 언스케일드 타임 사용 여부를 O(1) 조회합니다.
    /// </summary>
    public static bool GetUseUnscaledTime(int presetId)
    {
        if (presetId < 0 || presetId >= _idToMetadata.Count)
        {
            return false;
        }

        return _idToMetadata[presetId].UseUnscaledTime;
    }

    public static bool IsRegistered(string presetKey)
    {
        return GetId(presetKey) >= 0;
    }

    public static bool IsRegistered(int presetId)
    {
        return presetId >= 0 && presetId < _idToKey.Count;
    }

    /// <summary>
    /// None(0)을 제외한 실제 재생 가능한 등록 프리셋 ID인지 판정합니다.
    /// </summary>
    public static bool IsPlayableId(int presetId)
    {
        return presetId > NoneId && presetId < _idToKey.Count;
    }

    /// <summary>
    /// 기본 공용 프로시저럴 프리셋 15종(1..15) 범위인지 판정합니다.
    /// </summary>
    public static bool IsBuiltInPlayableId(int presetId)
    {
        return presetId >= SlashId && presetId <= PlayerDeathId;
    }

    public static IReadOnlyList<string> GetAllNames()
    {
        return _idToKey;
    }

    private static int ResolveFallbackProceduralId(string fallbackPresetKey)
    {
        if (string.IsNullOrWhiteSpace(fallbackPresetKey))
        {
            return HitImpactId;
        }

        int candidateId = GetId(fallbackPresetKey);
        if (IsBuiltInPlayableId(candidateId))
        {
            return candidateId;
        }

        if (candidateId >= BuiltInPresetCount && candidateId < _idToMetadata.Count)
        {
            int chained = _idToMetadata[candidateId].FallbackProceduralPresetId;
            if (IsBuiltInPlayableId(chained))
            {
                return chained;
            }
        }

        return HitImpactId;
    }
}
