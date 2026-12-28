using System;
using CardTypes;
using GameItem.Types;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

public class CardData : IModAssetResolver, IIdentifiable
{
    public const int DefaultCommonGoldValue = 50;
    public const int DefaultUncommonGoldValue = 75;
    public const int DefaultRareGoldValue = 120;
    public const int DefaultUniqueGoldValue = 150;
    public const float DefaultShopPriceVarianceRatio = 0.1f;

    private static readonly string[] _luaFallbackGlobals = { "card" };

    // cardName이 고유 식별자(ID) 역할을 겸합니다.
    public string cardName { get; set; }

    // 다국어 미사용 시 표시될 선택적 표시 이름 (미지정 시 cardName 사용)
    public string displayName { get; set; }

    public string ID => cardName;

    [YamlIgnore]
    public string LocalizedName => LocalizationManager.GetOrDefault($"{ID}.name", !string.IsNullOrEmpty(displayName) ? displayName : cardName);

    [YamlIgnore]
    public string LocalizedDescription => LocalizationManager.GetOrDefault($"{ID}.desc", description);

    // 카드가 속한 무기군 키 목록 (비어있거나 "Common" 포함 시 공용 카드, 유저 모드는 "modId:weaponClass" 허용)
    public List<string> weaponClasses { get; set; } = new List<string>();

    /// <summary>
    /// 지정한 무기군 키(및 공용 포함 여부)에 이 카드가 등장 가능한지 판정합니다.
    /// </summary>
    public bool CanAppearForWeaponClass(string targetWeaponClass, bool includeCommon = true)
    {
        return WeaponClassRegistry.MatchesWeaponClass(weaponClasses, targetWeaponClass, includeCommon);
    }

    public string cardType { get; set; }

    // 적 AI 행동 예고 아이콘 분류 선택적 오버라이드 (예: Attack, Defend, Buff, Debuff, Special)
    public string intentType { get; set; }

    private string _vfxPreset;
    private int _parsedVfxPresetVersion = -1;
    // 시전/공격 측 공용·커스텀 전투 VFX 프리셋 선택적 오버라이드 (예: Slash, Thrust, Projectile, AoEWave, ShieldGain, Heal, BuffAura, DebuffMark, None, modId:CustomVfx)
    public string vfxPreset
    {
        get => _vfxPreset;
        set
        {
            _vfxPreset = value;
            hasValidVfxPreset = CombatVFXPresetUtility.TryParsePreset(value, out int parsed);
            parsedVfxPresetId = hasValidVfxPreset ? parsed : CombatVFXPresetRegistry.NoneId;
            _parsedVfxPresetVersion = CombatVFXPresetRegistry.Version;
        }
    }

    private string _vfxColor;
    // 시전 VFX 색상 선택적 오버라이드 (HTML Hex, 예: "#FF5A36", "#38BDF8")
    public string vfxColor
    {
        get => _vfxColor;
        set
        {
            _vfxColor = value;
            hasParsedVfxColor = CombatVFXPresetUtility.TryParseColor(value, out Color parsed);
            parsedVfxColor = hasParsedVfxColor ? parsed : Color.white;
        }
    }

    [YamlIgnore]
    public int parsedVfxPresetId { get; set; } = CombatVFXPresetRegistry.NoneId;

    [YamlIgnore]
    public bool hasValidVfxPreset { get; set; } = false;

    [YamlIgnore]
    public bool hasParsedVfxColor { get; set; } = false;

    [YamlIgnore]
    public Color parsedVfxColor { get; set; } = Color.white;

    /// <summary>YAML에 vfxPreset이 명시적으로 기재되었는지 여부(None 명시 포함).</summary>
    [YamlIgnore]
    public bool HasExplicitVfxPreset => !string.IsNullOrWhiteSpace(_vfxPreset);

    private string _targetType;
    public string targetType
    {
        get => _targetType;
        set
        {
            _targetType = value;
            parsedTargetType = ParseTargetType(value);
        }
    }

    // YAML 로드 시 파싱되어 캐싱되는 타깃팅 타입 (런타임 문자열 파싱 제거)
    [YamlIgnore]
    public TargetType parsedTargetType { get; set; } = TargetType.SingleEnemy;
    public int targetMinDistance { get; set; }
    public int targetMaxDistance { get; set; }
    public int targetCount { get; set; } = 1;
    public int minTargetCount { get; set; } = 1;
    public bool allowDuplicateTarget { get; set; } = true;
    public bool isPiercing { get; set; } = false;
    public bool ignoreObstacles { get; set; } = false;
    public List<EffectArea> additionalEffectAreaList { get; set; } = new();

    public CardRarity rarity { get; set; }
    public ItemObtainSource obtainSource { get; set; } = ItemObtainSource.Standard;
    public int stamina { get; set; }

    /// <summary>
    /// 카드 등급(Rarity)에 따른 기본 골드 가치입니다.
    /// </summary>
    [YamlIgnore]
    public int BaseGoldValue => GetBaseGoldValue(rarity);

    /// <summary>
    /// 카드 등급별 기준 골드 가치를 반환합니다.
    /// </summary>
    public static int GetBaseGoldValue(CardRarity rarity)
    {
        return rarity switch
        {
            CardRarity.Common => DefaultCommonGoldValue,
            CardRarity.Uncommon => DefaultUncommonGoldValue,
            CardRarity.Rare => DefaultRareGoldValue,
            CardRarity.Unique => DefaultUniqueGoldValue,
            _ => DefaultCommonGoldValue
        };
    }

    /// <summary>
    /// 카드 등급 기준가와 허용 변동폭 비율을 바탕으로 상점 진열 가격 최소/최대 범위를 계산합니다.
    /// </summary>
    public static void GetGoldPriceRange(CardRarity rarity, float varianceRatio, out int minPrice, out int maxPrice)
    {
        int baseValue = GetBaseGoldValue(rarity);
        float clampedVariance = Mathf.Clamp(varianceRatio, 0f, 0.5f);
        minPrice = Mathf.Max(1, Mathf.RoundToInt(baseValue * (1f - clampedVariance)));
        maxPrice = Mathf.Max(minPrice, Mathf.RoundToInt(baseValue * (1f + clampedVariance)));
    }

    /// <summary>
    /// 카드 등급 기준가와 변동폭 비율에 따라 상점 슬롯의 원가를 산출합니다.
    /// </summary>
    public static int RollShopBasePrice(
        CardRarity rarity,
        float varianceRatio = DefaultShopPriceVarianceRatio,
        Func<int, int, int> inclusiveRangeRoller = null)
    {
        GetGoldPriceRange(rarity, varianceRatio, out int minPrice, out int maxPrice);
        if (minPrice >= maxPrice)
        {
            return minPrice;
        }

        int rolled = inclusiveRangeRoller != null
            ? inclusiveRangeRoller(minPrice, maxPrice)
            : UnityEngine.Random.Range(minPrice, maxPrice + 1);
        return Mathf.Clamp(rolled, minPrice, maxPrice);
    }

    // 카드별 전용 특수 분기 강화 목록 (1회 분기 강화 시 슬롯 3에 최우선 출현)
    public List<CardUpgradeOptionData> specialUpgrades { get; set; } = new();

    // 카드 기본 부착 태그 목록 (예: "Exhaust", "Preserve")
    public List<string> defaultTags { get; set; } = new();

    // 원래 광분(Frenzy)을 소모하는 카드 여부 (광전사의 해방 × 끝없는 광기 서로소 판정 기준)
    public bool consumesFrenzy { get; set; } = false;

    // 카드 효과 템플릿 설명 (동적 토큰 지원 가능)
    public string description { get; set; }

    // 기본 수치 정의
    public Dictionary<string, float> baseValues { get; set; } = new();

    /// <summary>저주/방해 카드가 아닌 1회 분기 강화 가능 카드인지 여부입니다.</summary>
    [YamlIgnore]
    public bool CanEverBeUpgraded =>
        !string.Equals(cardType, "Curse", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(cardType, "Status", StringComparison.OrdinalIgnoreCase);

    [YamlIgnore]
    public bool HasSpecialUpgrades => specialUpgrades != null && specialUpgrades.Count > 0;

    /// <summary>
    /// specialUpgrades에서 지정한 upgradeId에 대응하는 카드별 특수 분기 데이터를 조회합니다.
    /// </summary>
    public CardUpgradeOptionData GetSpecialUpgrade(string upgradeId)
    {
        if (string.IsNullOrEmpty(upgradeId) || specialUpgrades == null) return null;
        for (int i = 0; i < specialUpgrades.Count; i++)
        {
            CardUpgradeOptionData opt = specialUpgrades[i];
            if (opt != null && string.Equals(opt.upgradeId, upgradeId, StringComparison.Ordinal))
            {
                return opt;
            }
        }
        return null;
    }

    // 런타임에 cardName을 통해 자동으로 로드되는 리소스들 (YAML 파싱에서 제외)
    [YamlIgnore]
    public Sprite cardSprite { get; set; }

    [YamlIgnore]
    public LuaTable luaPrototype { get; set; }

    /// <summary>
    /// 프로토타입 LuaTable 참조를 안전하게 해제합니다.
    /// </summary>
    public void DisposeLuaResources(bool canDisposeLuaNative = true)
    {
        if (luaPrototype != null)
        {
            if (canDisposeLuaNative)
            {
                luaPrototype.Dispose();
            }
            luaPrototype = null;
        }
    }

    /// <summary>
    /// 카드 데이터의 문자열 형태 targetType을 TargetType 열거형으로 안전하게 변환합니다.
    /// YAML 내 레거시 표기("Enemy", "Single", "Target", "Area" 등)도 표준 열거형으로 정규화합니다.
    /// </summary>
    public static TargetType ParseTargetType(string targetTypeStr)
    {
        if (string.IsNullOrEmpty(targetTypeStr)) return TargetType.SingleEnemy;
        string lower = targetTypeStr.Trim().ToLowerInvariant();
        switch (lower)
        {
            case "self": return TargetType.Self;
            case "areaself": case "area": case "pbaoe": return TargetType.AreaSelf;
            case "areaground": case "ground": case "tile": return TargetType.AreaGround;
            case "randomenemy": case "random": return TargetType.RandomEnemy;
            case "multienemy": case "multi": return TargetType.MultiEnemy;
            case "allenemies": case "all": return TargetType.AllEnemies;
            case "singleally": case "ally": return TargetType.SingleAlly;
            case "allallies": return TargetType.AllAllies;
            case "directional": case "areadirectional": case "direction": case "front": return TargetType.Directional;
            case "singleenemy": case "enemy": case "single": case "target": default: return TargetType.SingleEnemy;
        }
    }

    /// <summary>
    /// YAML에 vfxPreset이 명시되어 있으면 해당 프리셋 ID(명시적 None=0 포함)를 반환하고,
    /// 미지정 시 카드 타입·타깃팅·범위·기본 수치를 기반으로 기본 VFX 프리셋 ID를 자동 추론합니다.
    /// </summary>
    public int ResolveEffectiveVfxPresetId(IReadOnlyList<EffectArea> effectiveAreasOverride = null, int? effectiveMaxDistanceOverride = null)
    {
        if (HasExplicitVfxPreset)
        {
            if (hasValidVfxPreset &&
                _parsedVfxPresetVersion == CombatVFXPresetRegistry.Version &&
                CombatVFXPresetRegistry.IsRegistered(parsedVfxPresetId))
            {
                return parsedVfxPresetId;
            }
            if (CombatVFXPresetUtility.TryParsePreset(_vfxPreset, out int reparsed))
            {
                hasValidVfxPreset = true;
                parsedVfxPresetId = reparsed;
                _parsedVfxPresetVersion = CombatVFXPresetRegistry.Version;
                return reparsed;
            }
        }

        if (string.Equals(cardType, "Curse", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cardType, "Status", StringComparison.OrdinalIgnoreCase))
        {
            return CombatVFXPresetRegistry.NoneId;
        }

        bool hasDamage = baseValues != null && baseValues.TryGetValue("damage", out float dmgVal) && dmgVal > 0f;
        bool isAttack = string.Equals(cardType, "Attack", StringComparison.OrdinalIgnoreCase) || hasDamage;
        IReadOnlyList<EffectArea> areas = effectiveAreasOverride ?? additionalEffectAreaList;
        int maxDist = effectiveMaxDistanceOverride.HasValue ? effectiveMaxDistanceOverride.Value : targetMaxDistance;

        if (isAttack)
        {
            bool hasAoE = (areas != null && areas.Count > 0) ||
                          parsedTargetType == TargetType.AreaGround ||
                          parsedTargetType == TargetType.AreaSelf ||
                          parsedTargetType == TargetType.AllEnemies;
            if (hasAoE)
            {
                return CombatVFXPresetRegistry.AoEWaveId;
            }

            if (maxDist >= 2 && parsedTargetType != TargetType.Directional)
            {
                return CombatVFXPresetRegistry.ProjectileId;
            }

            if (maxDist >= 2 && parsedTargetType == TargetType.Directional)
            {
                return CombatVFXPresetRegistry.ThrustId;
            }

            return CombatVFXPresetRegistry.SlashId;
        }

        if (baseValues != null && baseValues.TryGetValue("heal", out float healVal) && healVal > 0f)
        {
            return CombatVFXPresetRegistry.HealId;
        }

        if (baseValues != null && baseValues.TryGetValue("shield", out float shieldVal) && shieldVal > 0f)
        {
            return CombatVFXPresetRegistry.ShieldGainId;
        }

        if (string.Equals(cardType, "Power", StringComparison.OrdinalIgnoreCase) ||
            parsedTargetType == TargetType.Self ||
            parsedTargetType == TargetType.AreaSelf ||
            parsedTargetType == TargetType.SingleAlly ||
            parsedTargetType == TargetType.AllAllies)
        {
            return CombatVFXPresetRegistry.BuffAuraId;
        }

        if (string.Equals(cardType, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            return CombatVFXPresetRegistry.DebuffMarkId;
        }

        return CombatVFXPresetRegistry.NoneId;
    }

    public bool ResolveAndValidate(string modDirectory, LuaEnv luaEnv = null)
    {
        // 0. 타깃팅 타입 및 VFX 메타 문자열 사전 파싱·캐싱
        this.parsedTargetType = ParseTargetType(this.targetType);
        if (!string.IsNullOrWhiteSpace(this._vfxPreset))
        {
            string modId = !string.IsNullOrWhiteSpace(modDirectory) ? Path.GetFileName(modDirectory.TrimEnd('/', '\\')) : CombatVFXPresetRegistry.CoreModId;
            string resolvedPresetKey = CombatVFXPresetRegistry.ResolveKeyForMod(modId, this._vfxPreset);
            this._vfxPreset = resolvedPresetKey;
            this.hasValidVfxPreset = CombatVFXPresetUtility.TryParsePreset(this._vfxPreset, out int parsedPreset);
            this.parsedVfxPresetId = this.hasValidVfxPreset ? parsedPreset : CombatVFXPresetRegistry.NoneId;
            this._parsedVfxPresetVersion = CombatVFXPresetRegistry.Version;
            if (!this.hasValidVfxPreset)
            {
                Debug.LogWarning($"[CardData] '{cardName}'의 vfxPreset('{this._vfxPreset}')이 유효하지 않아 기본 폴백으로 처리됩니다.");
            }
        }
        if (!string.IsNullOrWhiteSpace(this._vfxColor))
        {
            this.hasParsedVfxColor = CombatVFXPresetUtility.TryParseColor(this._vfxColor, out Color parsedColor);
            this.parsedVfxColor = this.hasParsedVfxColor ? parsedColor : Color.white;
            if (!this.hasParsedVfxColor)
            {
                Debug.LogWarning($"[CardData] '{cardName}'의 vfxColor('{this._vfxColor}')가 유효한 HTML 색상이 아닙니다.");
            }
        }

        // 0-1. 카드별 고유 분기를 Unique 등급으로 정규화 및 고유 플래그 마킹
        if (this.specialUpgrades != null)
        {
            for (int i = 0; i < this.specialUpgrades.Count; i++)
            {
                if (this.specialUpgrades[i] != null)
                {
                    this.specialUpgrades[i].tier = CardUpgradeTier.Unique;
                    this.specialUpgrades[i].IsCardSignature = true;
                }
            }
        }

        // 1. 카드 일러스트/아이콘 로드 (Default.png 폴백 지원)
        ModAssetLoader.TryLoadIconWithFallback(modDirectory, "Cards", cardName, 256, out Sprite sprite);
        this.cardSprite = sprite;

        // 2. Lua 스크립트 검증 및 사전 로딩 (cardName으로 경로 자동 추론)
        string expectedScriptPath = Path.Combine(modDirectory, "Scripts", "Cards", cardName + ".lua");
        if (ModAssetLoader.TryLoadLuaPrototype(expectedScriptPath, cardName, "CardData", _luaFallbackGlobals, null, luaEnv, out LuaTable proto))
        {
            this.luaPrototype = proto;
            return true;
        }

        return false;
    }
}
