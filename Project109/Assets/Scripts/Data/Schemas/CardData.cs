using System;
using CardTypes;
using GameItem.Types;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

/// <summary>
/// 1회 분기 강화 옵션의 등급 구분입니다.
/// Common: 일반 공용 강화 풀, Rare: 희귀 공용 강화 풀, Special: 카드별 전용 특수 분기.
/// </summary>
public enum CardUpgradeTier
{
    Common = 0,
    Rare = 1,
    Special = 2
}

/// <summary>
/// 1회 분기 강화(Single Branching Upgrade)의 단일 강화 옵션 데이터 스키마입니다.
/// 공용 강화 풀(StreamingAssets/Mods/Core/YAML/CardUpgrades/*.yaml)과
/// 카드별 특수 분기(CardData.specialUpgrades)가 동일한 스키마를 공유합니다.
/// </summary>
public class CardUpgradeOptionData : IIdentifiable
{
    public string upgradeId { get; set; }
    public string ID => upgradeId;

    public string displayName { get; set; }
    public string description { get; set; }
    public CardUpgradeTier tier { get; set; } = CardUpgradeTier.Common;

    // 공용 풀 매칭 조건 (Special 분기는 카드 전용이므로 매칭 조건 생략 가능)
    public List<string> allowedCardTypes { get; set; } = new();
    public int minCost { get; set; } = 0;
    public List<string> requiredValueKeys { get; set; } = new();
    public List<string> excludeTags { get; set; } = new();

    // 강화 효과 정의
    public int costDelta { get; set; } = 0;
    public Dictionary<string, float> valueDeltas { get; set; } = new();
    public Dictionary<string, float> valuePercentBoosts { get; set; } = new();
    public int minPercentBoostAmount { get; set; } = 3;
    public List<string> targetValueKeys { get; set; } = new();
    public float targetKeyFlatDelta { get; set; } = 0f;
    public Dictionary<string, float> valueOverrides { get; set; } = new();
    public int extraDraw { get; set; } = 0;
    public int extraShield { get; set; } = 0;
    public int extraStamina { get; set; } = 0;
    public List<string> addTags { get; set; } = new();
    public List<string> removeTags { get; set; } = new();
    public List<EffectArea> overrideEffectAreaList { get; set; }

    [YamlIgnore]
    public bool IsRareOrSpecial => tier == CardUpgradeTier.Rare || tier == CardUpgradeTier.Special;

    /// <summary>
    /// 이 공용 강화 옵션이 지정한 카드 데이터에 출현 가능한지 조건을 판정합니다.
    /// </summary>
    public bool MatchesCard(CardData cardData)
    {
        if (cardData == null || !cardData.CanEverBeUpgraded) return false;

        if (allowedCardTypes != null && allowedCardTypes.Count > 0)
        {
            bool typeMatched = false;
            for (int i = 0; i < allowedCardTypes.Count; i++)
            {
                if (string.Equals(cardData.cardType, allowedCardTypes[i], StringComparison.OrdinalIgnoreCase))
                {
                    typeMatched = true;
                    break;
                }
            }
            if (!typeMatched) return false;
        }

        if (minCost > 0 && cardData.stamina < minCost)
        {
            return false;
        }

        if (requiredValueKeys != null && requiredValueKeys.Count > 0)
        {
            if (cardData.baseValues == null || cardData.baseValues.Count == 0)
            {
                return false;
            }

            bool keyMatched = false;
            for (int i = 0; i < requiredValueKeys.Count; i++)
            {
                string reqKey = requiredValueKeys[i];
                if (!string.IsNullOrEmpty(reqKey) &&
                    cardData.baseValues.TryGetValue(reqKey, out float baseVal) &&
                    baseVal > 0f)
                {
                    keyMatched = true;
                    break;
                }
            }
            if (!keyMatched) return false;
        }

        if (excludeTags != null && excludeTags.Count > 0 && cardData.defaultTags != null)
        {
            for (int i = 0; i < excludeTags.Count; i++)
            {
                string exTag = excludeTags[i];
                for (int j = 0; j < cardData.defaultTags.Count; j++)
                {
                    if (string.Equals(cardData.defaultTags[j], exTag, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 지정한 카드 데이터와 valueKey에 대해 이 강화 옵션이 적용하는 최종 수치를 계산합니다.
    /// </summary>
    public float ComputeEffectiveValue(CardData cardData, string valueKey, float baseVal)
    {
        if (string.IsNullOrEmpty(valueKey)) return baseVal;

        if (valueOverrides != null && valueOverrides.TryGetValue(valueKey, out float overrideVal))
        {
            return overrideVal;
        }

        float result = baseVal;

        if (valueDeltas != null && valueDeltas.TryGetValue(valueKey, out float flatDelta))
        {
            result += flatDelta;
        }

        if (valuePercentBoosts != null && valuePercentBoosts.TryGetValue(valueKey, out float pct) && baseVal > 0f)
        {
            int boost = Mathf.Max(minPercentBoostAmount, Mathf.RoundToInt(baseVal * pct));
            result += boost;
        }

        if (targetKeyFlatDelta != 0f && targetValueKeys != null && cardData != null && cardData.baseValues != null &&
            cardData.baseValues.ContainsKey(valueKey))
        {
            for (int i = 0; i < targetValueKeys.Count; i++)
            {
                if (string.Equals(targetValueKeys[i], valueKey, StringComparison.Ordinal))
                {
                    result += targetKeyFlatDelta;
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 카드별 구체 수치 변화가 반영된 강화 설명 요약 문자열을 생성합니다.
    /// </summary>
    public string BuildPreviewDescription(CardData cardData)
    {
        string baseDesc = !string.IsNullOrEmpty(description) ? description : (displayName ?? upgradeId ?? string.Empty);
        if (cardData == null) return baseDesc;

        List<string> details = new List<string>();

        if (costDelta != 0)
        {
            int afterCost = Mathf.Max(0, cardData.stamina + costDelta);
            details.Add($"코스트 {cardData.stamina} → {afterCost}");
        }

        if (valuePercentBoosts != null && cardData.baseValues != null)
        {
            foreach (var kvp in valuePercentBoosts)
            {
                if (cardData.baseValues.TryGetValue(kvp.Key, out float beforeVal) && beforeVal > 0f)
                {
                    float afterVal = ComputeEffectiveValue(cardData, kvp.Key, beforeVal);
                    details.Add($"{GetLocalizedStatLabel(kvp.Key)} {FormatNum(beforeVal)} → {FormatNum(afterVal)}");
                }
            }
        }

        if (targetKeyFlatDelta != 0f && targetValueKeys != null && cardData.baseValues != null)
        {
            for (int i = 0; i < targetValueKeys.Count; i++)
            {
                string key = targetValueKeys[i];
                if (cardData.baseValues.TryGetValue(key, out float beforeVal) && beforeVal > 0f)
                {
                    float afterVal = ComputeEffectiveValue(cardData, key, beforeVal);
                    details.Add($"{GetLocalizedStatLabel(key)} {FormatNum(beforeVal)} → {FormatNum(afterVal)}");
                }
            }
        }

        if (details.Count > 0)
        {
            return $"{baseDesc}\n({string.Join(", ", details)})";
        }

        return baseDesc;
    }

    private static string FormatNum(float value)
    {
        return Math.Round((double)value, 2).ToString("0.##");
    }

    private static string GetLocalizedStatLabel(string key)
    {
        return key switch
        {
            "damage" => "피해",
            "shield" => "방어도",
            "bleed" => "출혈",
            "vulnerable" => "취약",
            "weak" => "약화",
            "slow" => "둔화",
            "shatter" => "분쇄",
            "burn" => "화상",
            "thorns" => "가시",
            "frenzy" => "광분",
            "strength" => "힘",
            "heal" => "회복",
            "knockback" => "넉백",
            _ => key
        };
    }
}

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

    public bool ResolveAndValidate(string modDirectory, LuaEnv luaEnv = null)
    {
        // 0. 타깃팅 타입 문자열 사전 파싱 및 캐싱
        this.parsedTargetType = ParseTargetType(this.targetType);

        // 0-1. 카드별 특수 분기 등급 정규화
        if (this.specialUpgrades != null)
        {
            for (int i = 0; i < this.specialUpgrades.Count; i++)
            {
                if (this.specialUpgrades[i] != null)
                {
                    this.specialUpgrades[i].tier = CardUpgradeTier.Special;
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
