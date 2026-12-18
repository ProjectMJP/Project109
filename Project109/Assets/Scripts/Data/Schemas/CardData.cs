using System;
using CardTypes;
using GameItem.Types;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

/// <summary>
/// 1회 분기 강화 옵션의 3등급 구분입니다.
/// Common: 일반 공용 강화 풀(동적 % 밸류 상승), Rare: 희귀 공용 강화 풀(효과 태그·사거리·타깃 수 확장),
/// Unique: 최상위 유니크 강화 풀(고성능 공용 태그·범위 진화 + 카드별 고유 분기 통합).
/// </summary>
public enum CardUpgradeTier
{
    Common = 0,
    Rare = 1,
    Unique = 2
}

/// <summary>
/// 결정론 추첨으로 등급·옵션과 함께 동적 퍼센트 배율(rolledRatio)이 확정된 단일 강화 선택지 결과입니다.
/// </summary>
public readonly struct RolledUpgradeChoice
{
    public readonly CardUpgradeOptionData option;
    public readonly float rolledRatio;

    public RolledUpgradeChoice(CardUpgradeOptionData option, float rolledRatio = 0f)
    {
        this.option = option;
        this.rolledRatio = rolledRatio;
    }

    public string UpgradeId => option != null ? option.upgradeId : string.Empty;
    public CardUpgradeTier Tier => option != null ? option.tier : CardUpgradeTier.Common;
    public bool IsValid => option != null && !string.IsNullOrEmpty(option.upgradeId);
}

/// <summary>
/// 1회 분기 강화(Single Branching Upgrade)의 단일 강화 옵션 데이터 스키마입니다.
/// 공용 강화 풀(StreamingAssets/Mods/Core/YAML/CardUpgrades/*.yaml)과
/// 카드별 고유 분기(CardData.specialUpgrades -> Unique 풀 합류)가 동일한 스키마를 공유합니다.
/// </summary>
public class CardUpgradeOptionData : IIdentifiable
{
    public string upgradeId { get; set; }
    public string ID => upgradeId;

    public string displayName { get; set; }
    public string description { get; set; }
    public CardUpgradeTier tier { get; set; } = CardUpgradeTier.Common;
    public float weight { get; set; } = 1f;

    [YamlIgnore]
    public bool IsCardSignature { get; set; } = false;

    // 다차원 등장 자격 필터 (고유 분기는 카드 전용이므로 매칭 조건 생략 가능)
    public List<string> allowedCardTypes { get; set; } = new();
    public List<WeaponClass> allowedWeaponClasses { get; set; } = new();
    public List<string> allowedTargetTypes { get; set; } = new();
    public List<string> excludeTargetTypes { get; set; } = new();
    public List<string> excludeCardIds { get; set; } = new();
    public int minCost { get; set; } = 0;
    public int maxCost { get; set; } = 0;
    public int minBaseMaxDistance { get; set; } = 0;
    public int maxBaseMaxDistance { get; set; } = -1;
    public int minBaseTargetCount { get; set; } = 0;
    public bool requireEmptyBaseEffectArea { get; set; } = false;
    public List<string> allowedBaseAreaTypes { get; set; } = new();
    public List<string> requiredValueKeys { get; set; } = new();
    public List<string> excludeValueKeys { get; set; } = new();
    public List<string> requiredTags { get; set; } = new();
    public List<string> excludeTags { get; set; } = new();
    public List<string> excludeDescriptionKeywords { get; set; } = new();

    // 코스트 증감 및 동적 % 코스트 할인 정의
    public int costDelta { get; set; } = 0;
    public float costDiscountPercentMin { get; set; } = 0f;
    public float costDiscountPercentMax { get; set; } = 0f;
    public float costDiscountPercentStep { get; set; } = 0.05f;
    public int costDiscountSnapUnit { get; set; } = 5;

    // 동적 % 수치 강화 및 고정 수치/오버라이드 정의
    public float dynamicPercentMin { get; set; } = 0f;
    public float dynamicPercentMax { get; set; } = 0f;
    public float dynamicPercentStep { get; set; } = 0.05f;
    public List<string> percentTargetKeys { get; set; } = new();
    public Dictionary<string, float> valueDeltas { get; set; } = new();
    public Dictionary<string, float> valuePercentBoosts { get; set; } = new();
    public List<string> targetValueKeys { get; set; } = new();
    public float targetKeyFlatDelta { get; set; } = 0f;
    public Dictionary<string, float> valueOverrides { get; set; } = new();

    // 공간·타깃·시전 보너스·효과 태그 확장 정의
    public int minDistanceDelta { get; set; } = 0;
    public int maxDistanceDelta { get; set; } = 0;
    public int targetCountDelta { get; set; } = 0;
    public int areaDistanceDelta { get; set; } = 0;
    public List<EffectArea> overrideEffectAreaList { get; set; }
    public int extraDraw { get; set; } = 0;
    public int extraShield { get; set; } = 0;
    public int extraStamina { get; set; } = 0;
    public List<string> addTags { get; set; } = new();
    public List<string> removeTags { get; set; } = new();

    [YamlIgnore]
    public bool IsRareOrUnique => tier == CardUpgradeTier.Rare || tier == CardUpgradeTier.Unique;

    [YamlIgnore]
    public bool UsesDynamicValuePercent =>
        dynamicPercentMax > 0f && percentTargetKeys != null && percentTargetKeys.Count > 0;

    [YamlIgnore]
    public bool UsesDynamicCostDiscount => costDiscountPercentMax > 0f;

    [YamlIgnore]
    public bool UsesAnyDynamicPercent => UsesDynamicValuePercent || UsesDynamicCostDiscount;

    /// <summary>
    /// 원래 정수였던 수치는 소수점 이하를 버리고(Floor), 원래 소수(float)였던 수치는 소수 첫째 자리(0.1) 단위로 버립니다.
    /// </summary>
    public static float ApplyPercentWithFloor(float baseVal, float pct)
    {
        if (baseVal <= 0f || Mathf.Approximately(pct, 0f)) return baseVal;

        bool isOriginallyInteger = Mathf.Abs(baseVal - Mathf.Round(baseVal)) < 0.0001f;
        float scaled = baseVal * (1f + pct);

        if (isOriginallyInteger)
        {
            int flooredInt = Mathf.FloorToInt(scaled + 0.0001f);
            return Mathf.Max(0, flooredInt);
        }

        float flooredTenths = Mathf.Floor(scaled * 10f + 0.0001f) / 10f;
        return Mathf.Max(0f, flooredTenths);
    }

    /// <summary>
    /// 동적 % 범위(min ~ max, step 간격)에서 시드 난수 기반으로 배율 1개를 결정론적으로 추첨합니다.
    /// </summary>
    public float RollDynamicRatio(System.Random rng)
    {
        if (!UsesAnyDynamicPercent) return 0f;

        float min = UsesDynamicValuePercent ? dynamicPercentMin : costDiscountPercentMin;
        float max = UsesDynamicValuePercent ? dynamicPercentMax : costDiscountPercentMax;
        float step = UsesDynamicValuePercent ? dynamicPercentStep : costDiscountPercentStep;

        if (min <= 0f) min = max;
        if (max <= min || step <= 0.0001f)
        {
            return Mathf.Round(Mathf.Max(min, max) * 1000f) / 1000f;
        }

        int stepCount = Mathf.Max(0, Mathf.RoundToInt((max - min) / step));
        int chosenStep = rng != null ? rng.Next(stepCount + 1) : 0;
        float raw = Mathf.Min(max, min + (chosenStep * step));
        return Mathf.Round(raw * 1000f) / 1000f;
    }

    /// <summary>
    /// 저장·전달된 배율이 0 이하(구버전 세이브 또는 직접 ID 적용)일 때 옵션의 기본 최소 배율로 안전하게 폴백합니다.
    /// </summary>
    public float ResolveEffectiveRatio(float appliedRatio)
    {
        if (!UsesAnyDynamicPercent) return 0f;
        if (appliedRatio > 0.0001f) return appliedRatio;

        if (UsesDynamicValuePercent)
        {
            return dynamicPercentMin > 0f ? dynamicPercentMin : dynamicPercentMax;
        }

        return costDiscountPercentMin > 0f ? costDiscountPercentMin : costDiscountPercentMax;
    }

    /// <summary>
    /// 이 강화 옵션이 지정한 카드 데이터에 구조적으로 출현 가능한지(수치 적용 전 필터) 판정합니다.
    /// </summary>
    public bool MatchesCardStructural(CardData cardData)
    {
        if (cardData == null || !cardData.CanEverBeUpgraded) return false;

        if (excludeCardIds != null && excludeCardIds.Count > 0)
        {
            for (int i = 0; i < excludeCardIds.Count; i++)
            {
                if (string.Equals(cardData.cardName, excludeCardIds[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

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

        if (allowedWeaponClasses != null && allowedWeaponClasses.Count > 0)
        {
            bool weaponMatched = false;
            for (int i = 0; i < allowedWeaponClasses.Count; i++)
            {
                if (cardData.CanAppearForWeaponClass(allowedWeaponClasses[i], includeCommon: false))
                {
                    weaponMatched = true;
                    break;
                }
            }
            if (!weaponMatched) return false;
        }

        if (allowedTargetTypes != null && allowedTargetTypes.Count > 0)
        {
            bool targetMatched = false;
            for (int i = 0; i < allowedTargetTypes.Count; i++)
            {
                if (!string.IsNullOrEmpty(allowedTargetTypes[i]) &&
                    cardData.parsedTargetType == CardData.ParseTargetType(allowedTargetTypes[i]))
                {
                    targetMatched = true;
                    break;
                }
            }
            if (!targetMatched) return false;
        }

        if (excludeTargetTypes != null && excludeTargetTypes.Count > 0)
        {
            for (int i = 0; i < excludeTargetTypes.Count; i++)
            {
                if (!string.IsNullOrEmpty(excludeTargetTypes[i]) &&
                    cardData.parsedTargetType == CardData.ParseTargetType(excludeTargetTypes[i]))
                {
                    return false;
                }
            }
        }

        if (minCost > 0 && cardData.stamina < minCost) return false;
        if (maxCost > 0 && cardData.stamina > maxCost) return false;

        if (minBaseMaxDistance > 0 && cardData.targetMaxDistance < minBaseMaxDistance) return false;
        if (maxBaseMaxDistance >= 0 && cardData.targetMaxDistance > maxBaseMaxDistance) return false;
        if (minBaseTargetCount > 0 && cardData.targetCount < minBaseTargetCount) return false;

        bool hasBaseAreas = HasAnyValidEffectArea(cardData.additionalEffectAreaList);
        if (requireEmptyBaseEffectArea && hasBaseAreas)
        {
            return false;
        }

        if (allowedBaseAreaTypes != null && allowedBaseAreaTypes.Count > 0)
        {
            if (!hasBaseAreas) return false;

            bool areaMatched = false;
            for (int i = 0; i < cardData.additionalEffectAreaList.Count; i++)
            {
                EffectArea area = cardData.additionalEffectAreaList[i];
                if (area == null || string.IsNullOrEmpty(area.areaType)) continue;

                for (int j = 0; j < allowedBaseAreaTypes.Count; j++)
                {
                    if (string.Equals(area.areaType, allowedBaseAreaTypes[j], StringComparison.OrdinalIgnoreCase))
                    {
                        areaMatched = true;
                        break;
                    }
                }
                if (areaMatched) break;
            }
            if (!areaMatched) return false;
        }

        if (requiredValueKeys != null && requiredValueKeys.Count > 0)
        {
            if (cardData.baseValues == null || cardData.baseValues.Count == 0) return false;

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

        if (excludeValueKeys != null && excludeValueKeys.Count > 0 && cardData.baseValues != null)
        {
            for (int i = 0; i < excludeValueKeys.Count; i++)
            {
                string exKey = excludeValueKeys[i];
                if (!string.IsNullOrEmpty(exKey) &&
                    cardData.baseValues.TryGetValue(exKey, out float exVal) &&
                    exVal > 0f)
                {
                    return false;
                }
            }
        }

        if (requiredTags != null && requiredTags.Count > 0)
        {
            if (cardData.defaultTags == null || cardData.defaultTags.Count == 0) return false;
            for (int i = 0; i < requiredTags.Count; i++)
            {
                if (!ContainsTagIgnoreCase(cardData.defaultTags, requiredTags[i]))
                {
                    return false;
                }
            }
        }

        if (excludeTags != null && excludeTags.Count > 0 && cardData.defaultTags != null)
        {
            for (int i = 0; i < excludeTags.Count; i++)
            {
                if (ContainsTagIgnoreCase(cardData.defaultTags, excludeTags[i]))
                {
                    return false;
                }
            }
        }

        if (excludeDescriptionKeywords != null && excludeDescriptionKeywords.Count > 0 && !string.IsNullOrEmpty(cardData.description))
        {
            for (int i = 0; i < excludeDescriptionKeywords.Count; i++)
            {
                string kw = excludeDescriptionKeywords[i];
                if (!string.IsNullOrEmpty(kw) &&
                    cardData.description.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 다차원 필터 및 동적 배율 적용·버림 후 실제 수치/속성 변화가 발생하는지까지 통합 판정합니다.
    /// 버림 후 원래 값과 동일해지는 무변화 옵션은 자동으로 후보에서 제외됩니다.
    /// </summary>
    public bool MatchesCard(CardData cardData, float appliedRatio = 0f)
    {
        if (!MatchesCardStructural(cardData)) return false;
        return HasEffectiveChange(cardData, appliedRatio);
    }

    /// <summary>
    /// 지정한 배율로 이 옵션을 카드에 적용했을 때 실제 유효 변화가 최소 1개 이상 발생하는지 검사합니다.
    /// </summary>
    public bool HasEffectiveChange(CardData cardData, float appliedRatio = 0f)
    {
        if (cardData == null) return false;

        // 1. 퍼센트 수치 강화 옵션인 경우, 겨냥한 키 중 최소 1개는 버림 후에도 실제 수치가 달라져야 함
        bool specifiesValuePercent = UsesDynamicValuePercent || (valuePercentBoosts != null && valuePercentBoosts.Count > 0);
        bool anyPercentValueChanged = false;
        if (specifiesValuePercent && cardData.baseValues != null)
        {
            if (UsesDynamicValuePercent)
            {
                for (int i = 0; i < percentTargetKeys.Count; i++)
                {
                    string key = percentTargetKeys[i];
                    if (!string.IsNullOrEmpty(key) && cardData.baseValues.TryGetValue(key, out float beforeVal) && beforeVal > 0f)
                    {
                        float afterVal = ComputeEffectiveValue(cardData, key, beforeVal, appliedRatio);
                        if (Mathf.Abs(afterVal - beforeVal) > 0.0001f)
                        {
                            anyPercentValueChanged = true;
                            break;
                        }
                    }
                }
            }

            if (!anyPercentValueChanged && valuePercentBoosts != null)
            {
                foreach (var kvp in valuePercentBoosts)
                {
                    if (cardData.baseValues.TryGetValue(kvp.Key, out float beforeVal) && beforeVal > 0f)
                    {
                        float afterVal = ComputeEffectiveValue(cardData, kvp.Key, beforeVal, appliedRatio);
                        if (Mathf.Abs(afterVal - beforeVal) > 0.0001f)
                        {
                            anyPercentValueChanged = true;
                            break;
                        }
                    }
                }
            }

            if (!anyPercentValueChanged)
            {
                return false;
            }
        }

        // 2. 코스트 변동/할인 옵션인 경우, 버림·스냅 후 실제 코스트가 달라져야 함
        bool specifiesCostChange = UsesDynamicCostDiscount || costDelta != 0;
        bool costChanged = false;
        if (specifiesCostChange)
        {
            int afterCost = ComputeEffectiveBaseCost(cardData, appliedRatio);
            costChanged = afterCost != cardData.stamina;
            if (!costChanged)
            {
                return false;
            }
        }

        if (anyPercentValueChanged || costChanged) return true;

        // 3. 고정 수치 델타·오버라이드·타깃 키 델타 변화 확인
        if (valueDeltas != null && valueDeltas.Count > 0)
        {
            foreach (var kvp in valueDeltas)
            {
                if (Mathf.Abs(kvp.Value) > 0.0001f) return true;
            }
        }

        if (valueOverrides != null && valueOverrides.Count > 0)
        {
            foreach (var kvp in valueOverrides)
            {
                float beforeVal = (cardData.baseValues != null && cardData.baseValues.TryGetValue(kvp.Key, out float bv)) ? bv : 0f;
                if (Mathf.Abs(kvp.Value - beforeVal) > 0.0001f) return true;
            }
        }

        if (Mathf.Abs(targetKeyFlatDelta) > 0.0001f && targetValueKeys != null && cardData.baseValues != null)
        {
            for (int i = 0; i < targetValueKeys.Count; i++)
            {
                if (cardData.baseValues.ContainsKey(targetValueKeys[i])) return true;
            }
        }

        // 4. 공간·타깃·시전 보너스·태그 변화 확인
        if (minDistanceDelta != 0 || maxDistanceDelta != 0 || targetCountDelta != 0 || areaDistanceDelta != 0) return true;
        if (overrideEffectAreaList != null && overrideEffectAreaList.Count > 0) return true;
        if (extraDraw > 0 || extraShield > 0 || extraStamina > 0) return true;

        if (addTags != null)
        {
            for (int i = 0; i < addTags.Count; i++)
            {
                if (!string.IsNullOrEmpty(addTags[i]) && !ContainsTagIgnoreCase(cardData.defaultTags, addTags[i]))
                {
                    return true;
                }
            }
        }

        if (removeTags != null && cardData.defaultTags != null)
        {
            for (int i = 0; i < removeTags.Count; i++)
            {
                if (!string.IsNullOrEmpty(removeTags[i]) && ContainsTagIgnoreCase(cardData.defaultTags, removeTags[i]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 이 강화 옵션이 적용된 기준 코스트(스태미나)를 계산합니다.
    /// </summary>
    public int ComputeEffectiveBaseCost(CardData cardData, float appliedRatio = 0f)
    {
        if (cardData == null) return 0;

        int baseStamina = cardData.stamina;
        int cost = baseStamina + costDelta;

        if (UsesDynamicCostDiscount && baseStamina > 0)
        {
            float pct = ResolveEffectiveRatio(appliedRatio);
            int snap = Mathf.Max(1, costDiscountSnapUnit);
            int discount = Mathf.FloorToInt(((baseStamina * pct) + 0.0001f) / snap) * snap;
            cost -= Mathf.Max(0, discount);
        }

        return Mathf.Max(0, cost);
    }

    /// <summary>
    /// 지정한 카드 데이터와 valueKey에 대해 이 강화 옵션이 적용하는 최종 수치를 계산합니다.
    /// </summary>
    public float ComputeEffectiveValue(CardData cardData, string valueKey, float baseVal, float appliedRatio = 0f)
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

        if (UsesDynamicValuePercent && result > 0f)
        {
            for (int i = 0; i < percentTargetKeys.Count; i++)
            {
                if (string.Equals(percentTargetKeys[i], valueKey, StringComparison.Ordinal))
                {
                    float pct = ResolveEffectiveRatio(appliedRatio);
                    result = ApplyPercentWithFloor(result, pct);
                    break;
                }
            }
        }

        if (valuePercentBoosts != null && valuePercentBoosts.TryGetValue(valueKey, out float fixedPct) && result > 0f)
        {
            result = ApplyPercentWithFloor(result, fixedPct);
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
    /// 강화 옵션의 범위 도형 교체(overrideEffectAreaList) 또는 반경 확장(areaDistanceDelta)이 반영된 범위 리스트를 생성합니다.
    /// 런타임 핫패스 무할당을 위해 강화 적용/복원 시점에만 호출해 캐싱합니다.
    /// </summary>
    public List<EffectArea> BuildEffectiveEffectAreas(IReadOnlyList<EffectArea> baseAreas)
    {
        if (overrideEffectAreaList != null && overrideEffectAreaList.Count > 0)
        {
            List<EffectArea> copied = new List<EffectArea>(overrideEffectAreaList.Count);
            for (int i = 0; i < overrideEffectAreaList.Count; i++)
            {
                EffectArea src = overrideEffectAreaList[i];
                if (src == null) continue;
                copied.Add(CloneEffectArea(src, 0));
            }
            return copied;
        }

        if (areaDistanceDelta != 0 && baseAreas != null && baseAreas.Count > 0)
        {
            List<EffectArea> expanded = new List<EffectArea>(baseAreas.Count);
            for (int i = 0; i < baseAreas.Count; i++)
            {
                EffectArea src = baseAreas[i];
                if (src == null) continue;
                expanded.Add(CloneEffectArea(src, areaDistanceDelta));
            }
            return expanded;
        }

        return null;
    }

    /// <summary>
    /// 카드별 구체 수치·공간 변화가 반영된 강화 설명 요약 문자열을 생성합니다.
    /// </summary>
    public string BuildPreviewDescription(CardData cardData, float appliedRatio = 0f)
    {
        string baseDesc = !string.IsNullOrEmpty(description) ? description : (displayName ?? upgradeId ?? string.Empty);
        if (!string.IsNullOrEmpty(baseDesc) && UsesAnyDynamicPercent)
        {
            int pctDisplay = Mathf.RoundToInt(ResolveEffectiveRatio(appliedRatio) * 100f);
            baseDesc = baseDesc.Replace("{percent}", pctDisplay.ToString());
        }

        if (cardData == null) return baseDesc;

        List<string> details = new List<string>();

        int afterCost = ComputeEffectiveBaseCost(cardData, appliedRatio);
        if (afterCost != cardData.stamina)
        {
            details.Add($"코스트 {cardData.stamina} → {afterCost}");
        }

        HashSet<string> inspectedKeys = new HashSet<string>(StringComparer.Ordinal);
        if (cardData.baseValues != null)
        {
            foreach (var kvp in cardData.baseValues)
            {
                string key = kvp.Key;
                float beforeVal = kvp.Value;
                float afterVal = ComputeEffectiveValue(cardData, key, beforeVal, appliedRatio);
                if (Mathf.Abs(afterVal - beforeVal) > 0.0001f && inspectedKeys.Add(key))
                {
                    details.Add($"{GetLocalizedStatLabel(key)} {FormatNum(beforeVal)} → {FormatNum(afterVal)}");
                }
            }
        }

        if (valueDeltas != null)
        {
            foreach (var kvp in valueDeltas)
            {
                if (!inspectedKeys.Add(kvp.Key)) continue;
                float afterVal = ComputeEffectiveValue(cardData, kvp.Key, 0f, appliedRatio);
                if (Mathf.Abs(afterVal) > 0.0001f)
                {
                    string sign = afterVal > 0f ? "+" : string.Empty;
                    details.Add($"{GetLocalizedStatLabel(kvp.Key)} {sign}{FormatNum(afterVal)}");
                }
            }
        }

        if (maxDistanceDelta != 0)
        {
            int beforeDist = cardData.targetMaxDistance;
            int afterDist = Mathf.Max(0, beforeDist + maxDistanceDelta);
            details.Add($"사거리 {beforeDist} → {afterDist}");
        }

        if (targetCountDelta != 0)
        {
            int beforeTargets = Mathf.Max(1, cardData.targetCount);
            int afterTargets = Mathf.Max(1, beforeTargets + targetCountDelta);
            details.Add($"대상 수 {beforeTargets} → {afterTargets}");
        }

        List<EffectArea> previewAreas = BuildEffectiveEffectAreas(cardData.additionalEffectAreaList);
        if (previewAreas != null && previewAreas.Count > 0)
        {
            int effMin = Mathf.Max(0, cardData.targetMinDistance + minDistanceDelta);
            int effMax = Mathf.Max(effMin, cardData.targetMaxDistance + maxDistanceDelta);
            int effCnt = Mathf.Max(1, cardData.targetCount + targetCountDelta);
            string rangeBody = CardRangeSummaryFormatter.FormatBody(cardData, previewAreas, effMin, effMax, effCnt);
            if (!string.IsNullOrEmpty(rangeBody))
            {
                details.Add($"범위: {rangeBody}");
            }
        }

        if (details.Count > 0)
        {
            return $"{baseDesc}\n({string.Join(", ", details)})";
        }

        return baseDesc;
    }

    private static EffectArea CloneEffectArea(EffectArea src, int distDelta)
    {
        return new EffectArea
        {
            areaType = src.areaType,
            distance = src.distance > 0 || distDelta > 0 ? Mathf.Max(1, src.distance + distDelta) : src.distance,
            width = src.width,
            isPiercing = src.isPiercing,
            ignoreObstacles = src.ignoreObstacles,
            pattern = src.pattern != null ? new List<string>(src.pattern) : null
        };
    }

    private static bool HasAnyValidEffectArea(IReadOnlyList<EffectArea> areas)
    {
        if (areas == null) return false;
        for (int i = 0; i < areas.Count; i++)
        {
            if (areas[i] != null && !string.IsNullOrEmpty(areas[i].areaType))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContainsTagIgnoreCase(IReadOnlyList<string> list, string tag)
    {
        if (list == null || string.IsNullOrEmpty(tag)) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], tag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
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
            "vigor" => "활력",
            "strength" => "힘",
            "fortress" => "철벽",
            "heal" => "회복",
            "knockback" => "넉백",
            "duration" => "지속시간",
            "stunDuration" => "기절 시간",
            "hits" => "타격 수",
            "selfDamage" => "자가 피해",
            "hpLoss" => "체력 소모",
            "shieldRatio" => "방어도 계수(%)",
            "bonusPerDebuff" => "디버프당 피해",
            "maxBonus" => "최대 추가 피해",
            "pillarCount" => "기둥 수",
            "thornsMult" => "가시 배율",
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

    private string _vfxPreset;
    // 시전/공격 측 공용 전투 VFX 프리셋 선택적 오버라이드 (예: Slash, Thrust, Projectile, AoEWave, ShieldGain, Heal, BuffAura, DebuffMark, None)
    public string vfxPreset
    {
        get => _vfxPreset;
        set
        {
            _vfxPreset = value;
            hasValidVfxPreset = CombatVFXPresetUtility.TryParsePreset(value, out CombatVFXPreset parsed);
            parsedVfxPreset = hasValidVfxPreset ? parsed : CombatVFXPreset.None;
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
    public CombatVFXPreset parsedVfxPreset { get; set; } = CombatVFXPreset.None;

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
    /// YAML에 vfxPreset이 명시되어 있으면 해당 프리셋(명시적 None 포함)을 반환하고,
    /// 미지정 시 카드 타입·타깃팅·범위·기본 수치를 기반으로 기본 VFX 프리셋을 자동 추론합니다.
    /// </summary>
    public CombatVFXPreset ResolveEffectiveVfxPreset(IReadOnlyList<EffectArea> effectiveAreasOverride = null, int? effectiveMaxDistanceOverride = null)
    {
        if (HasExplicitVfxPreset)
        {
            if (hasValidVfxPreset)
            {
                return parsedVfxPreset;
            }
            if (CombatVFXPresetUtility.TryParsePreset(_vfxPreset, out CombatVFXPreset reparsed))
            {
                hasValidVfxPreset = true;
                parsedVfxPreset = reparsed;
                return reparsed;
            }
        }

        if (string.Equals(cardType, "Curse", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cardType, "Status", StringComparison.OrdinalIgnoreCase))
        {
            return CombatVFXPreset.None;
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
                return CombatVFXPreset.AoEWave;
            }

            if (maxDist >= 2 && parsedTargetType != TargetType.Directional)
            {
                return CombatVFXPreset.Projectile;
            }

            if (maxDist >= 2 && parsedTargetType == TargetType.Directional)
            {
                return CombatVFXPreset.Thrust;
            }

            return CombatVFXPreset.Slash;
        }

        if (baseValues != null && baseValues.TryGetValue("heal", out float healVal) && healVal > 0f)
        {
            return CombatVFXPreset.Heal;
        }

        if (baseValues != null && baseValues.TryGetValue("shield", out float shieldVal) && shieldVal > 0f)
        {
            return CombatVFXPreset.ShieldGain;
        }

        if (string.Equals(cardType, "Power", StringComparison.OrdinalIgnoreCase) ||
            parsedTargetType == TargetType.Self ||
            parsedTargetType == TargetType.AreaSelf ||
            parsedTargetType == TargetType.SingleAlly ||
            parsedTargetType == TargetType.AllAllies)
        {
            return CombatVFXPreset.BuffAura;
        }

        if (string.Equals(cardType, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            return CombatVFXPreset.DebuffMark;
        }

        return CombatVFXPreset.None;
    }

    public bool ResolveAndValidate(string modDirectory, LuaEnv luaEnv = null)
    {
        // 0. 타깃팅 타입 및 VFX 메타 문자열 사전 파싱·캐싱
        this.parsedTargetType = ParseTargetType(this.targetType);
        if (!string.IsNullOrWhiteSpace(this._vfxPreset))
        {
            this.hasValidVfxPreset = CombatVFXPresetUtility.TryParsePreset(this._vfxPreset, out CombatVFXPreset parsedPreset);
            this.parsedVfxPreset = this.hasValidVfxPreset ? parsedPreset : CombatVFXPreset.None;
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
