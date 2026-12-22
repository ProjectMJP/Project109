using System;
using System.Collections.Generic;
using GameItem.Types;
using UnityEngine;

namespace Project109.ModContentEditor.Core.Preview
{
    public enum UpgradeEligibilityState
    {
        AlwaysEligible,
        PartialRangeEligible,
        IneffectiveAfterFloor,
        StructurallyExcluded
    }

    public sealed class UpgradeMatchDiagnosis
    {
        public CardUpgradeOptionData Option { get; set; }
        public bool IsSignature { get; set; }
        public UpgradeEligibilityState State { get; set; }
        public string StructuralFailureReason { get; set; } = string.Empty;

        public int ValidStepCount { get; set; }
        public int TotalStepCount { get; set; }
        public int DistinctOutcomeCount { get; set; }
        public List<float> DistinctOutcomeRatios { get; } = new List<float>();
        public float MinValidRatio { get; set; }
        public float MaxValidRatio { get; set; }

        public float ValidRatioFraction => TotalStepCount > 0 ? (float)ValidStepCount / TotalStepCount : 0f;

        public bool IsEligible =>
            State == UpgradeEligibilityState.AlwaysEligible ||
            State == UpgradeEligibilityState.PartialRangeEligible;

        public string GetStateBadgeText()
        {
            switch (State)
            {
                case UpgradeEligibilityState.AlwaysEligible:
                    return TotalStepCount > 1
                        ? $"전 구간 출현 (고유 {DistinctOutcomeCount}종)"
                        : "전 구간 출현";
                case UpgradeEligibilityState.PartialRangeEligible:
                    return $"부분 출현 ({Mathf.RoundToInt(MinValidRatio * 100f)}%~{Mathf.RoundToInt(MaxValidRatio * 100f)}%, {ValidStepCount}/{TotalStepCount} · 고유 {DistinctOutcomeCount}종)";
                case UpgradeEligibilityState.IneffectiveAfterFloor:
                    return "버림 후 무변화 (탈락)";
                default:
                    return string.IsNullOrEmpty(StructuralFailureReason) ? "조건 불일치" : $"탈락: {StructuralFailureReason}";
            }
        }
    }

    /// <summary>
    /// CardUpgrades 공용 풀과 카드 고유 specialUpgrades를 대상으로
    /// 동적 % 전 구간(min ~ max, step) 버림 후 유효 변화 여부까지 정밀 진단합니다.
    /// </summary>
    public static class CardUpgradePreviewService
    {
        public static List<UpgradeMatchDiagnosis> EvaluateAll(
            CardData cardData,
            IReadOnlyList<CardUpgradeOptionData> sharedPool)
        {
            var results = new List<UpgradeMatchDiagnosis>();
            if (cardData == null) return results;

            // 1. 공용 강화 풀 평가
            if (sharedPool != null)
            {
                for (int i = 0; i < sharedPool.Count; i++)
                {
                    CardUpgradeOptionData option = sharedPool[i];
                    if (option == null) continue;
                    results.Add(EvaluateOption(cardData, option, isSignature: false));
                }
            }

            // 2. 카드별 고유 분기(specialUpgrades -> Unique 풀) 평가
            if (cardData.specialUpgrades != null)
            {
                for (int i = 0; i < cardData.specialUpgrades.Count; i++)
                {
                    CardUpgradeOptionData sig = cardData.specialUpgrades[i];
                    if (sig == null) continue;
                    results.Add(EvaluateOption(cardData, sig, isSignature: true));
                }
            }

            return results;
        }

        public static UpgradeMatchDiagnosis EvaluateOption(
            CardData cardData,
            CardUpgradeOptionData option,
            bool isSignature)
        {
            var diagnosis = new UpgradeMatchDiagnosis
            {
                Option = option,
                IsSignature = isSignature || option.IsCardSignature
            };

            if (cardData == null || option == null)
            {
                diagnosis.State = UpgradeEligibilityState.StructurallyExcluded;
                diagnosis.StructuralFailureReason = "데이터 없음";
                return diagnosis;
            }

            if (!cardData.CanEverBeUpgraded)
            {
                diagnosis.State = UpgradeEligibilityState.StructurallyExcluded;
                diagnosis.StructuralFailureReason = $"강화 불가 카드 타입({cardData.cardType})";
                return diagnosis;
            }

            // 고유 분기는 카드 전용이므로 구조 필터를 건너뜀
            if (!diagnosis.IsSignature && !option.MatchesCardStructural(cardData))
            {
                diagnosis.State = UpgradeEligibilityState.StructurallyExcluded;
                diagnosis.StructuralFailureReason = DiagnoseStructuralFailure(cardData, option);
                return diagnosis;
            }

            if (!option.UsesAnyDynamicPercent)
            {
                diagnosis.TotalStepCount = 1;
                if (option.HasEffectiveChange(cardData, 0f))
                {
                    diagnosis.ValidStepCount = 1;
                    diagnosis.DistinctOutcomeCount = 1;
                    diagnosis.DistinctOutcomeRatios.Add(0f);
                    diagnosis.State = UpgradeEligibilityState.AlwaysEligible;
                }
                else
                {
                    diagnosis.ValidStepCount = 0;
                    diagnosis.DistinctOutcomeCount = 0;
                    diagnosis.State = UpgradeEligibilityState.IneffectiveAfterFloor;
                }
                return diagnosis;
            }

            // 동적 % 전 구간 스텝 순회 및 고유 결과 집계 (CardUpgradeOptionData 공통 공식 공유)
            List<float> ratios = option.EnumerateDynamicRatios();
            HashSet<string> seenOutcomeKeys = new HashSet<string>(StringComparer.Ordinal);

            diagnosis.TotalStepCount = ratios.Count;
            int validCount = 0;
            float minValid = float.MaxValue;
            float maxValid = float.MinValue;
            bool firstStepValid = false;

            for (int i = 0; i < ratios.Count; i++)
            {
                float ratio = ratios[i];
                if (option.HasEffectiveChange(cardData, ratio))
                {
                    validCount++;
                    if (i == 0) firstStepValid = true;
                    if (ratio < minValid) minValid = ratio;
                    if (ratio > maxValid) maxValid = ratio;

                    string dedupKey = option.BuildDeduplicationKey(cardData, ratio);
                    if (seenOutcomeKeys.Add(dedupKey))
                    {
                        diagnosis.DistinctOutcomeRatios.Add(ratio);
                    }
                }
            }

            diagnosis.ValidStepCount = validCount;
            diagnosis.DistinctOutcomeCount = diagnosis.DistinctOutcomeRatios.Count;
            if (validCount == 0)
            {
                diagnosis.State = UpgradeEligibilityState.IneffectiveAfterFloor;
            }
            else if (firstStepValid && validCount == ratios.Count)
            {
                diagnosis.MinValidRatio = minValid;
                diagnosis.MaxValidRatio = maxValid;
                diagnosis.State = UpgradeEligibilityState.AlwaysEligible;
            }
            else
            {
                diagnosis.MinValidRatio = minValid;
                diagnosis.MaxValidRatio = maxValid;
                diagnosis.State = UpgradeEligibilityState.PartialRangeEligible;
            }

            return diagnosis;
        }

        public static string DiagnoseStructuralFailure(CardData cardData, CardUpgradeOptionData opt)
        {
            if (cardData == null || opt == null) return "데이터 없음";

            if (opt.excludeCardIds != null && opt.excludeCardIds.Contains(cardData.cardName))
            {
                return $"제외 카드 지정(excludeCardIds: {cardData.cardName})";
            }

            if (opt.allowedCardTypes != null && opt.allowedCardTypes.Count > 0)
            {
                bool matched = false;
                for (int i = 0; i < opt.allowedCardTypes.Count; i++)
                {
                    if (string.Equals(cardData.cardType, opt.allowedCardTypes[i], StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched) return $"카드 타입 불일치(허용: {string.Join("/", opt.allowedCardTypes)})";
            }

            if (opt.allowedWeaponClasses != null && opt.allowedWeaponClasses.Count > 0)
            {
                bool matched = false;
                for (int i = 0; i < opt.allowedWeaponClasses.Count; i++)
                {
                    if (cardData.CanAppearForWeaponClass(opt.allowedWeaponClasses[i], includeCommon: false))
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched) return $"무기군 불일치(허용: {string.Join("/", opt.allowedWeaponClasses)})";
            }

            if (opt.allowedTargetTypes != null && opt.allowedTargetTypes.Count > 0)
            {
                bool matched = false;
                for (int i = 0; i < opt.allowedTargetTypes.Count; i++)
                {
                    if (!string.IsNullOrEmpty(opt.allowedTargetTypes[i]) &&
                        cardData.parsedTargetType == CardData.ParseTargetType(opt.allowedTargetTypes[i]))
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched) return $"타깃 타입 불일치(허용: {string.Join("/", opt.allowedTargetTypes)})";
            }

            if (opt.excludeTargetTypes != null && opt.excludeTargetTypes.Count > 0)
            {
                for (int i = 0; i < opt.excludeTargetTypes.Count; i++)
                {
                    if (!string.IsNullOrEmpty(opt.excludeTargetTypes[i]) &&
                        cardData.parsedTargetType == CardData.ParseTargetType(opt.excludeTargetTypes[i]))
                    {
                        return $"제외 타깃 타입({cardData.parsedTargetType})";
                    }
                }
            }

            if (opt.minCost > 0 && cardData.stamina < opt.minCost)
                return $"최소 코스트 미달({cardData.stamina} < {opt.minCost})";
            if (opt.maxCost > 0 && cardData.stamina > opt.maxCost)
                return $"최대 코스트 초과({cardData.stamina} > {opt.maxCost})";

            if (opt.minBaseMaxDistance > 0 && cardData.targetMaxDistance < opt.minBaseMaxDistance)
                return $"최소 기본 사거리 미달({cardData.targetMaxDistance} < {opt.minBaseMaxDistance})";
            if (opt.maxBaseMaxDistance >= 0 && cardData.targetMaxDistance > opt.maxBaseMaxDistance)
                return $"최대 기본 사거리 초과({cardData.targetMaxDistance} > {opt.maxBaseMaxDistance})";
            if (opt.minBaseTargetCount > 0 && cardData.targetCount < opt.minBaseTargetCount)
                return $"최소 기본 타깃 수 미달({cardData.targetCount} < {opt.minBaseTargetCount})";

            bool hasBaseAreas = HasAnyValidArea(cardData.additionalEffectAreaList);
            if (opt.requireEmptyBaseEffectArea && hasBaseAreas)
                return "기존 광역 범위 존재(requireEmptyBaseEffectArea)";

            if (opt.allowedBaseAreaTypes != null && opt.allowedBaseAreaTypes.Count > 0)
            {
                if (!hasBaseAreas) return $"기본 범위 도형 없음(허용: {string.Join("/", opt.allowedBaseAreaTypes)})";
                bool matched = false;
                for (int i = 0; i < cardData.additionalEffectAreaList.Count; i++)
                {
                    EffectArea a = cardData.additionalEffectAreaList[i];
                    if (a == null || string.IsNullOrEmpty(a.areaType)) continue;
                    for (int j = 0; j < opt.allowedBaseAreaTypes.Count; j++)
                    {
                        if (string.Equals(a.areaType, opt.allowedBaseAreaTypes[j], StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                            break;
                        }
                    }
                    if (matched) break;
                }
                if (!matched) return $"기본 범위 도형 불일치(허용: {string.Join("/", opt.allowedBaseAreaTypes)})";
            }

            if (opt.requiredValueKeys != null && opt.requiredValueKeys.Count > 0)
                return $"필수 수치 키 없음({string.Join("/", opt.requiredValueKeys)})";

            if (opt.excludeValueKeys != null && opt.excludeValueKeys.Count > 0)
                return $"제외 수치 키 포함({string.Join("/", opt.excludeValueKeys)})";

            if (opt.requiredTags != null && opt.requiredTags.Count > 0)
                return $"필수 태그 없음({string.Join("/", opt.requiredTags)})";

            if (opt.excludeTags != null && opt.excludeTags.Count > 0)
                return $"제외 태그 포함({string.Join("/", opt.excludeTags)})";

            if (opt.excludeDescriptionKeywords != null && opt.excludeDescriptionKeywords.Count > 0)
                return $"제외 설명 키워드 포함({string.Join("/", opt.excludeDescriptionKeywords)})";

            return "구조 조건 불일치";
        }

        private static bool HasAnyValidArea(IReadOnlyList<EffectArea> areas)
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
    }
}
