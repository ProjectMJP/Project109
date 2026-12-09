using System;
using CardTypes;
using GameItem.Types;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

/// <summary>
/// 단일 카드 데이터 내 다회 수치 강화(+1 ~ +3) 단계별 증분 및 선택적 특수 진화 정의입니다.
/// </summary>
public class CardUpgradeStepData
{
    public int costDelta { get; set; } = 0;
    public Dictionary<string, float> valueDeltas { get; set; } = new();
    public string evolveCardId { get; set; }
}

/// <summary>
/// 카드당 1회만 장착 가능한 희귀 특수 개조(Mastery Slot) 분기 정의입니다.
/// 수치 증분뿐 아니라 태그 부여, AoE 도형 오버라이드, 특수 진화 카드 교체를 지원합니다.
/// </summary>
public class CardMasteryOptionData
{
    public string masteryId { get; set; }
    public string displayName { get; set; }
    public string description { get; set; }
    public int costDelta { get; set; } = 0;
    public Dictionary<string, float> valueDeltas { get; set; } = new();
    public List<string> addTags { get; set; } = new();
    public List<EffectArea> overrideEffectAreaList { get; set; }
    public string evolveCardId { get; set; }
}

public class CardData : IModAssetResolver, IIdentifiable
{
    public const int MaxUpgradeLevel = 3;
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

    // 카드가 속한 무기군 목록 (비어있거나 Common 포함 시 공용 카드)
    public List<WeaponClass> weaponClasses { get; set; } = new List<WeaponClass>();

    /// <summary>
    /// 지정한 무기군(및 공용 포함 여부)에 이 카드가 등장 가능한지 판정합니다.
    /// </summary>
    public bool CanAppearForWeaponClass(WeaponClass targetWeaponClass, bool includeCommon = true)
    {
        return WeaponClassUtility.MatchesWeaponClass(weaponClasses, targetWeaponClass, includeCommon);
    }

    public string cardType { get; set; }

    // 적 AI 행동 예고 아이콘 분류 선택적 오버라이드 (예: Attack, Defend, Buff, Debuff, Special)
    public string intentType { get; set; }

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

    // 다회 수치 강화(+1 ~ +3) 단계별 증분 테이블 (인덱스 0 = +1, 1 = +2, 2 = +3)
    public List<CardUpgradeStepData> upgradeSteps { get; set; } = new();

    // 희귀 특수 개조 슬롯(카드당 1회) 선택지 목록
    public List<CardMasteryOptionData> masteryOptions { get; set; } = new();

    // 특수 진화 전용 대상 카드 ID (선택적 — 단순 수치 강화용이 아닌 정체성 변형 카드 전용)
    public string evolveCardId { get; set; }

    // 카드 기본 부착 태그 목록 (예: "Exhaust", "Preserve")
    public List<string> defaultTags { get; set; } = new();

    // 원래 광분(Frenzy)을 소모하는 카드 여부 (광전사의 해방 × 끝없는 광기 서로소 판정 기준)
    public bool consumesFrenzy { get; set; } = false;

    // 카드 효과 템플릿 설명 (동적 토큰 지원 가능)
    public string description { get; set; }

    // 기본 수치 정의
    public Dictionary<string, float> baseValues { get; set; } = new();

    [YamlIgnore]
    public int MaxSupportedUpgradeLevel => upgradeSteps != null ? Mathf.Min(MaxUpgradeLevel, upgradeSteps.Count) : 0;

    [YamlIgnore]
    public bool HasUpgradePath => MaxSupportedUpgradeLevel > 0 || !string.IsNullOrEmpty(evolveCardId);

    [YamlIgnore]
    public bool HasMasteryOptions => masteryOptions != null && masteryOptions.Count > 0;

    /// <summary>
    /// masteryOptions에서 지정한 masteryId에 대응하는 개조 분기 데이터를 조회합니다.
    /// </summary>
    public CardMasteryOptionData GetMasteryOption(string masteryId)
    {
        if (string.IsNullOrEmpty(masteryId) || masteryOptions == null) return null;
        for (int i = 0; i < masteryOptions.Count; i++)
        {
            CardMasteryOptionData opt = masteryOptions[i];
            if (opt != null && string.Equals(opt.masteryId, masteryId, StringComparison.Ordinal))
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

    public bool ResolveAndValidate(string modDirectory, LuaEnv luaEnv = null)
    {
        // 0. 타깃팅 타입 문자열 사전 파싱 및 캐싱
        this.parsedTargetType = ParseTargetType(this.targetType);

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
