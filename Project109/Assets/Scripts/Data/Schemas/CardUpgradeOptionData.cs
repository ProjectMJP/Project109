using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameItem.Types;
using UnityEngine;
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
/// 카드 강화 시전 시 시전자에게 추가로 부여할 상태이상(Effect) 정의 스키마입니다.
/// L1 Data 계층 순수성 유지를 위해 기본 타입(string/int/float)만 사용합니다.
/// </summary>
[Serializable]
public class CardUpgradeExtraEffectData
{
    public string effectId { get; set; }
    public int stack { get; set; } = 1;
    public float duration { get; set; } = 0f;
}

/// <summary>
/// 카드 강화 시전 시 시전자에게 추가로 부여할 수명형 StatModifier 정의 스키마입니다.
/// L1 Data 계층이 L2 World(StatModifierOp/StatModifierLifetime)를 역참조하지 않도록 문자열 키로 정의합니다.
/// </summary>
[Serializable]
public class CardUpgradeStatModifierData
{
    public string statKey { get; set; }
    public string op { get; set; } = "Flat";
    public float value { get; set; } = 0f;
    public string lifetime { get; set; } = "DurationSeconds";
    public float duration { get; set; } = 0f;
    public bool isBattleScoped { get; set; } = true;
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
    public bool isCombo { get; set; } = false;
    public float weight { get; set; } = 1f;

    [YamlIgnore]
    public bool IsCardSignature { get; set; } = false;

    // 다차원 등장 자격 필터 (고유 분기는 카드 전용이므로 매칭 조건 생략 가능)
    public List<string> allowedCardTypes { get; set; } = new();
    public List<string> allowedWeaponClasses { get; set; } = new();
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
    public int costDiscountSnapUnit { get; set; } = 1;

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
    public CardUpgradeExtraEffectData extraEffect { get; set; }
    public List<CardUpgradeStatModifierData> extraStatModifiers { get; set; } = new();
    public bool duplicateCard { get; set; } = false;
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
    /// 동적 % 범위(min ~ max, step 간격)의 모든 후보 배율을 오름차순으로 열거합니다.
    /// 런타임 추첨(Card.RollBranchUpgradeChoices)과 모드 에디터 미리보기(CardUpgradePreviewService)가 동일한 공식을 공유합니다.
    /// </summary>
    public List<float> EnumerateDynamicRatios(List<float> buffer = null)
    {
        List<float> ratios = buffer ?? new List<float>();
        ratios.Clear();

        if (!UsesAnyDynamicPercent)
        {
            ratios.Add(0f);
            return ratios;
        }

        float min = UsesDynamicValuePercent ? dynamicPercentMin : costDiscountPercentMin;
        float max = UsesDynamicValuePercent ? dynamicPercentMax : costDiscountPercentMax;
        float step = UsesDynamicValuePercent ? dynamicPercentStep : costDiscountPercentStep;

        if (min <= 0f) min = max;
        if (max <= min || step <= 0.0001f)
        {
            ratios.Add(Mathf.Round(Mathf.Max(min, max) * 1000f) / 1000f);
            return ratios;
        }

        int stepCount = Mathf.Max(0, Mathf.RoundToInt((max - min) / step));
        for (int s = 0; s <= stepCount; s++)
        {
            float raw = Mathf.Min(max, min + (s * step));
            ratios.Add(Mathf.Round(raw * 1000f) / 1000f);
        }

        return ratios;
    }

    /// <summary>
    /// 동적 % 범위(min ~ max, step 간격)에서 시드 난수 기반으로 배율 1개를 결정론적으로 추첨합니다.
    /// </summary>
    public float RollDynamicRatio(System.Random rng)
    {
        if (!UsesAnyDynamicPercent) return 0f;

        List<float> ratios = EnumerateDynamicRatios();
        if (ratios.Count == 0) return 0f;
        int chosenIndex = rng != null ? rng.Next(ratios.Count) : 0;
        return ratios[chosenIndex];
    }

    /// <summary>
    /// 동일 upgradeId라도 버림(floor) 적용 후 최종 표시 수치가 다르면 함께 등장할 수 있고,
    /// 최종 표시 수치가 완전히 동일하면 중복 차단하기 위한 정규화 중복 판정 키를 생성합니다.
    /// 런타임 강화 추첨과 모드 에디터 미리보기가 동일한 키를 공유합니다.
    /// </summary>
    public string BuildDeduplicationKey(CardData cardData, float appliedRatio = 0f)
    {
        string id = upgradeId ?? string.Empty;
        if (cardData == null) return id;

        StringBuilder sb = new StringBuilder(64);
        sb.Append(id);
        sb.Append("|c=");
        sb.Append(ComputeEffectiveBaseCost(cardData, appliedRatio).ToString(CultureInfo.InvariantCulture));
        if (duplicateCard)
        {
            sb.Append("|dup=1");
        }

        List<string> keys = new List<string>();
        if (cardData.baseValues != null)
        {
            foreach (string key in cardData.baseValues.Keys)
            {
                if (!string.IsNullOrEmpty(key) && !keys.Contains(key))
                {
                    keys.Add(key);
                }
            }
        }

        if (valueDeltas != null)
        {
            foreach (string key in valueDeltas.Keys)
            {
                if (!string.IsNullOrEmpty(key) && !keys.Contains(key))
                {
                    keys.Add(key);
                }
            }
        }

        if (valueOverrides != null)
        {
            foreach (string key in valueOverrides.Keys)
            {
                if (!string.IsNullOrEmpty(key) && !keys.Contains(key))
                {
                    keys.Add(key);
                }
            }
        }

        if (keys.Count > 0)
        {
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                float baseVal = 0f;
                if (cardData.baseValues != null && cardData.baseValues.TryGetValue(key, out float bv))
                {
                    baseVal = bv;
                }

                float effVal = ComputeEffectiveValue(cardData, key, baseVal, appliedRatio);
                double rounded = Math.Round((double)effVal, 4);
                sb.Append('|');
                sb.Append(key);
                sb.Append('=');
                sb.Append(rounded.ToString("0.####", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 카드에 유효 변화(HasEffectiveChange)를 만드는 배율 중,
    /// 버림(floor) 적용 후 최종 수치 결과(BuildDeduplicationKey)가 서로 다른 대표 배율 목록을 오름차순으로 반환합니다.
    /// 동일 최종 수치로 수렴하는 복수 배율(예: 9×1.25=11, 9×1.30=11)은 가장 낮은 대표 배율 1개만 유지합니다.
    /// </summary>
    public List<float> CollectDistinctValidRatios(CardData cardData, List<float> buffer = null)
    {
        List<float> result = buffer ?? new List<float>();
        result.Clear();

        if (cardData == null) return result;

        if (!UsesAnyDynamicPercent)
        {
            if (HasEffectiveChange(cardData, 0f))
            {
                result.Add(0f);
            }
            return result;
        }

        List<float> candidates = EnumerateDynamicRatios();
        HashSet<string> seenKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < candidates.Count; i++)
        {
            float ratio = candidates[i];
            if (!HasEffectiveChange(cardData, ratio))
            {
                continue;
            }

            string dedupKey = BuildDeduplicationKey(cardData, ratio);
            if (seenKeys.Add(dedupKey))
            {
                result.Add(ratio);
            }
        }

        return result;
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

        // 3. 고정 수치 델타·오버라이드·타깃 키 델타 변화 확인 (0 하한 클램핑 후 실제 변화량 검증)
        if (valueDeltas != null && valueDeltas.Count > 0)
        {
            foreach (var kvp in valueDeltas)
            {
                if (Mathf.Abs(kvp.Value) <= 0.0001f) continue;
                float beforeVal = (cardData.baseValues != null && cardData.baseValues.TryGetValue(kvp.Key, out float bv)) ? bv : 0f;
                float afterVal = Mathf.Max(0f, beforeVal + kvp.Value);
                if (Mathf.Abs(afterVal - beforeVal) > 0.0001f) return true;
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

        // 4. 공간·타깃·시전 보너스·복제·태그 변화 확인
        if (duplicateCard) return true;
        if (minDistanceDelta != 0 || maxDistanceDelta != 0 || targetCountDelta != 0 || areaDistanceDelta != 0) return true;
        if (overrideEffectAreaList != null && overrideEffectAreaList.Count > 0) return true;
        if (extraDraw > 0 || extraShield > 0 || extraStamina > 0) return true;
        if (extraEffect != null && !string.IsNullOrEmpty(extraEffect.effectId)) return true;
        if (extraStatModifiers != null)
        {
            for (int i = 0; i < extraStatModifiers.Count; i++)
            {
                CardUpgradeStatModifierData mod = extraStatModifiers[i];
                if (mod != null && !string.IsNullOrEmpty(mod.statKey) && Mathf.Abs(mod.value) > 0.0001f)
                {
                    return true;
                }
            }
        }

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
            result = Mathf.Max(0f, result + flatDelta);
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
}
