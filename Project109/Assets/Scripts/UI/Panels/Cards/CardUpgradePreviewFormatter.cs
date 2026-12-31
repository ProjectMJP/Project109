using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 1회 분기 강화 옵션(CardUpgradeOptionData)의 카드별 구체 수치·공간 변화 미리보기 문구를 조립하는 UI 계층 포매터입니다.
/// 스탯 및 항목 라벨은 LocalizationManager 키 조회를 경유하여 모드·다국어 테이블에서 코드 수정 없이 오버라이드할 수 있습니다.
/// </summary>
public static class CardUpgradePreviewFormatter
{
    /// <summary>
    /// 카드별 구체 수치·공간 변화가 반영된 강화 설명 요약 문자열을 생성합니다.
    /// </summary>
    public static string BuildPreviewDescription(CardUpgradeOptionData option, CardData cardData, float appliedRatio = 0f)
    {
        if (option == null) return string.Empty;

        string baseDesc = !string.IsNullOrEmpty(option.description)
            ? option.description
            : (option.displayName ?? option.upgradeId ?? string.Empty);

        if (!string.IsNullOrEmpty(baseDesc) && option.UsesAnyDynamicPercent)
        {
            int pctDisplay = Mathf.RoundToInt(option.ResolveEffectiveRatio(appliedRatio) * 100f);
            baseDesc = baseDesc.Replace("{percent}", pctDisplay.ToString());
        }

        string duplicateSummary = option.duplicateCard
            ? LocalizationManager.GetOrDefault("upgrade.preview.duplicate", "×2 (복제·강화 불가)")
            : string.Empty;

        if (cardData == null)
        {
            return !string.IsNullOrEmpty(duplicateSummary)
                ? $"{duplicateSummary}\n{baseDesc}"
                : baseDesc;
        }

        List<string> details = new List<string>();

        int afterCost = option.ComputeEffectiveBaseCost(cardData, appliedRatio);
        if (afterCost != cardData.stamina)
        {
            string costLabel = LocalizationManager.GetOrDefault("upgrade.preview.cost", "코스트");
            details.Add($"{costLabel} {cardData.stamina} → {afterCost}");
        }

        HashSet<string> inspectedKeys = new HashSet<string>(StringComparer.Ordinal);
        if (cardData.baseValues != null)
        {
            foreach (var kvp in cardData.baseValues)
            {
                string key = kvp.Key;
                float beforeVal = kvp.Value;
                float afterVal = option.ComputeEffectiveValue(cardData, key, beforeVal, appliedRatio);
                if (Mathf.Abs(afterVal - beforeVal) > 0.0001f && inspectedKeys.Add(key))
                {
                    details.Add($"{GetLocalizedStatLabel(key)} {FormatNum(beforeVal)} → {FormatNum(afterVal)}");
                }
            }
        }

        if (option.valueDeltas != null)
        {
            foreach (var kvp in option.valueDeltas)
            {
                if (!inspectedKeys.Add(kvp.Key)) continue;
                float afterVal = option.ComputeEffectiveValue(cardData, kvp.Key, 0f, appliedRatio);
                if (Mathf.Abs(afterVal) > 0.0001f)
                {
                    string sign = afterVal > 0f ? "+" : string.Empty;
                    details.Add($"{GetLocalizedStatLabel(kvp.Key)} {sign}{FormatNum(afterVal)}");
                }
            }
        }

        if (option.maxDistanceDelta != 0)
        {
            int beforeDist = cardData.targetMaxDistance;
            int afterDist = Mathf.Max(0, beforeDist + option.maxDistanceDelta);
            string rangeLabel = LocalizationManager.GetOrDefault("upgrade.preview.range", "사거리");
            details.Add($"{rangeLabel} {beforeDist} → {afterDist}");
        }

        if (option.targetCountDelta != 0)
        {
            int beforeTargets = Mathf.Max(1, cardData.targetCount);
            int afterTargets = Mathf.Max(1, beforeTargets + option.targetCountDelta);
            string targetCountLabel = LocalizationManager.GetOrDefault("upgrade.preview.targetCount", "대상 수");
            details.Add($"{targetCountLabel} {beforeTargets} → {afterTargets}");
        }

        List<EffectArea> previewAreas = option.BuildEffectiveEffectAreas(cardData.additionalEffectAreaList);
        if (previewAreas != null && previewAreas.Count > 0)
        {
            int effMin = Mathf.Max(0, cardData.targetMinDistance + option.minDistanceDelta);
            int effMax = Mathf.Max(effMin, cardData.targetMaxDistance + option.maxDistanceDelta);
            int effCnt = Mathf.Max(1, cardData.targetCount + option.targetCountDelta);
            string rangeBody = CardRangeSummaryFormatter.FormatBody(cardData, previewAreas, effMin, effMax, effCnt);
            if (!string.IsNullOrEmpty(rangeBody))
            {
                string areaLabel = LocalizationManager.GetOrDefault("upgrade.preview.area", "범위");
                details.Add($"{areaLabel}: {rangeBody}");
            }
        }

        if (option.extraShield > 0)
        {
            string format = LocalizationManager.GetOrDefault("upgrade.preview.extraShield", "방어도 +{0}");
            details.Add(string.Format(format, option.extraShield));
        }

        if (option.extraStamina > 0)
        {
            string format = LocalizationManager.GetOrDefault("upgrade.preview.extraStamina", "스태미나 +{0}");
            details.Add(string.Format(format, option.extraStamina));
        }

        if (option.extraDraw > 0)
        {
            string format = LocalizationManager.GetOrDefault("upgrade.preview.extraDraw", "카드 {0}장 드로우");
            details.Add(string.Format(format, option.extraDraw));
        }

        if (option.addTags != null && option.addTags.Count > 0)
        {
            string tagFormat = LocalizationManager.GetOrDefault("upgrade.preview.addTag", "[{0}]");
            for (int i = 0; i < option.addTags.Count; i++)
            {
                string tagId = option.addTags[i];
                if (string.IsNullOrEmpty(tagId) || ContainsTagIgnoreCase(cardData.defaultTags, tagId)) continue;
                string tagLabel = GetLocalizedTagLabel(tagId);
                details.Add(string.Format(tagFormat, tagLabel));
            }
        }

        if (option.extraEffect != null && !string.IsNullOrEmpty(option.extraEffect.effectId))
        {
            string effectName = option.extraEffect.effectId;
            if (ModLoader.Instance != null &&
                ModLoader.Instance.EffectDatabase != null &&
                ModLoader.Instance.EffectDatabase.TryGetValue(option.extraEffect.effectId, out EffectData effData) &&
                effData != null && !string.IsNullOrEmpty(effData.LocalizedName))
            {
                effectName = effData.LocalizedName;
            }
            string effectSummary = option.extraEffect.duration > 0f
                ? $"{effectName} ({FormatSeconds(option.extraEffect.duration)})"
                : effectName;
            details.Add(effectSummary);
        }

        if (option.extraStatModifiers != null && option.extraStatModifiers.Count > 0)
        {
            for (int i = 0; i < option.extraStatModifiers.Count; i++)
            {
                CardUpgradeStatModifierData mod = option.extraStatModifiers[i];
                if (mod == null || string.IsNullOrEmpty(mod.statKey) || Math.Abs(mod.value) <= 0.0001f) continue;

                string statLabel = LocalizationManager.GetOrDefault(
                    $"upgrade.preview.stat.{mod.statKey}",
                    StatTargetRegistry.GetDisplayName(mod.statKey));
                bool isPercent = string.Equals(mod.op, "Percent", StringComparison.OrdinalIgnoreCase);
                string deltaText = isPercent
                    ? $"{(mod.value >= 0f ? "+" : string.Empty)}{FormatNum(mod.value * 100f)}%"
                    : $"{(mod.value >= 0f ? "+" : string.Empty)}{FormatNum(mod.value)}";
                bool isDuration = string.Equals(mod.lifetime, "DurationSeconds", StringComparison.OrdinalIgnoreCase) && mod.duration > 0f;
                details.Add(isDuration
                    ? $"{statLabel} {deltaText} ({FormatSeconds(mod.duration)})"
                    : $"{statLabel} {deltaText}");
            }
        }

        string body = details.Count > 0
            ? $"{baseDesc}\n({string.Join(", ", details)})"
            : baseDesc;

        return !string.IsNullOrEmpty(duplicateSummary)
            ? $"{duplicateSummary}\n{body}"
            : body;
    }

    /// <summary>
    /// 스탯 키(baseValues)의 표시 라벨을 LocalizationManager("stat.{key}")로 조회하고, 미등록 시 기본 한글 라벨로 폴백합니다.
    /// </summary>
    public static string GetLocalizedStatLabel(string key)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;

        string fallback = key switch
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

        return LocalizationManager.GetOrDefault($"stat.{key}", fallback);
    }

    private static string GetLocalizedTagLabel(string tagId)
    {
        if (string.IsNullOrEmpty(tagId)) return string.Empty;

        string fallback = tagId switch
        {
            "Preserve" => "보존",
            "Echo" => "메아리",
            "Exhaust" => "소멸",
            "Ethereal" => "휘발",
            "SingleUse" => "일회성",
            "Single_use" => "일회성",
            "Destroy" => "파괴",
            "Finale" => "피날레",
            "Unplayable" => "사용 불가",
            _ => tagId
        };

        return LocalizationManager.GetOrDefault($"upgrade.preview.tag.{tagId}", fallback);
    }

    private static bool ContainsTagIgnoreCase(IReadOnlyList<string> tags, string tagId)
    {
        if (tags == null || string.IsNullOrEmpty(tagId)) return false;
        for (int i = 0; i < tags.Count; i++)
        {
            if (string.Equals(tags[i], tagId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatSeconds(float seconds)
    {
        string format = LocalizationManager.GetOrDefault("upgrade.preview.seconds", "{0}초");
        return string.Format(format, FormatNum(seconds));
    }

    private static string FormatNum(float value)
    {
        return Math.Round((double)value, 2).ToString("0.##");
    }
}
