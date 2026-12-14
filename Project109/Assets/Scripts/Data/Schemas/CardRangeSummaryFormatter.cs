using System;
using System.Collections.Generic;
using CardTypes;
using UnityEngine;

/// <summary>
/// 카드의 실제 타겟팅 타입(TargetType), 사거리(targetMinDistance~targetMaxDistance),
/// 효과 범위(EffectArea), 관통/장애물 무시 플래그를 단일 원본(SSOT)으로 읽어
/// 툴팁 최상단 전용 박스에 표시할 간결한 사거리·범위 요약 텍스트를 생성합니다.
/// </summary>
public static class CardRangeSummaryFormatter
{
    public const string DefaultTooltipHeader = "사거리 · 범위";

    /// <summary>
    /// 카드 데이터와 선택적 효과 범위 오버라이드(강화 분기 등)를 바탕으로 사거리·범위 툴팁 헤더와 본문을 생성합니다.
    /// 사용 불가(Unplayable) 카드이거나 데이터가 유효하지 않으면 false를 반환합니다.
    /// </summary>
    public static bool TryFormat(
        CardData cardData,
        out string header,
        out string body,
        IReadOnlyList<EffectArea> effectAreaOverride = null,
        bool? isUnplayableOverride = null,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null,
        int? targetCountOverride = null)
    {
        header = string.Empty;
        body = string.Empty;

        if (cardData == null)
        {
            return false;
        }

        bool isUnplayable = isUnplayableOverride.HasValue
            ? isUnplayableOverride.Value
            : HasUnplayableDefaultTag(cardData);
        if (isUnplayable)
        {
            return false;
        }

        string formattedBody = FormatBody(
            cardData,
            effectAreaOverride,
            minDistanceOverride,
            maxDistanceOverride,
            targetCountOverride);
        if (string.IsNullOrEmpty(formattedBody))
        {
            return false;
        }

        header = DefaultTooltipHeader;
        body = formattedBody;
        return true;
    }

    /// <summary>
    /// 카드의 사거리·범위 요약 본문 문자열을 생성합니다.
    /// </summary>
    public static string FormatBody(
        CardData cardData,
        IReadOnlyList<EffectArea> effectAreaOverride = null,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null,
        int? targetCountOverride = null)
    {
        if (cardData == null)
        {
            return string.Empty;
        }

        IReadOnlyList<EffectArea> areas = effectAreaOverride ?? cardData.additionalEffectAreaList;
        bool hasAreas = areas != null && areas.Count > 0;
        TargetType targetType = cardData.parsedTargetType;
        int effMinDist = minDistanceOverride ?? cardData.targetMinDistance;
        int effMaxDist = maxDistanceOverride ?? cardData.targetMaxDistance;
        int effTargetCount = targetCountOverride ?? cardData.targetCount;

        switch (targetType)
        {
            case TargetType.Self:
                return "자신";

            case TargetType.AllEnemies:
                return "전장 전체 · 모든 적";

            case TargetType.AllAllies:
                return "전장 전체 · 모든 아군";

            case TargetType.AreaSelf:
                return FormatAreaSelf(cardData, areas, hasAreas, effMinDist, effMaxDist);

            case TargetType.Directional:
                return FormatDirectional(cardData, areas, hasAreas, effMinDist, effMaxDist);

            case TargetType.AreaGround:
                return FormatAreaGround(cardData, areas, hasAreas, effMinDist, effMaxDist);

            case TargetType.MultiEnemy:
                return FormatMultiEnemy(cardData, effMinDist, effMaxDist, effTargetCount);

            case TargetType.RandomEnemy:
                return FormatRandomEnemy(cardData, effMinDist, effMaxDist, effTargetCount);

            case TargetType.SingleAlly:
                return FormatSingleTarget(cardData, areas, hasAreas, effMinDist, effMaxDist, isAlly: true);

            case TargetType.SingleEnemy:
            default:
                return FormatSingleTarget(cardData, areas, hasAreas, effMinDist, effMaxDist, isAlly: false);
        }
    }

    /// <summary>
    /// 카드 데이터 기본 태그에 Unplayable이 포함되어 있는지 확인합니다.
    /// </summary>
    public static bool HasUnplayableDefaultTag(CardData cardData)
    {
        if (cardData == null || cardData.defaultTags == null)
        {
            return false;
        }

        for (int i = 0; i < cardData.defaultTags.Count; i++)
        {
            if (string.Equals(cardData.defaultTags[i], "Unplayable", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatAreaSelf(CardData cardData, IReadOnlyList<EffectArea> areas, bool hasAreas, int effMinDist, int effMaxDist)
    {
        if (hasAreas)
        {
            EffectArea primary = FindFirstValidArea(areas);
            if (primary != null)
            {
                string shapeText = FormatSelfCenteredShape(effMinDist, primary);
                return AppendModifierFlags(shapeText, cardData.isPiercing || primary.isPiercing, cardData.ignoreObstacles || primary.ignoreObstacles, includePiercing: false);
            }
        }

        if (effMaxDist > 0)
        {
            return $"자신 주변 {FormatDistanceRange(effMinDist, effMaxDist)}칸";
        }

        return "자신 주변";
    }

    private static string FormatDirectional(CardData cardData, IReadOnlyList<EffectArea> areas, bool hasAreas, int effMinDist, int effMaxDist)
    {
        if (hasAreas)
        {
            EffectArea primary = FindFirstValidArea(areas);
            if (primary != null)
            {
                string areaType = primary.areaType ?? string.Empty;
                bool isPiercing = cardData.isPiercing || primary.isPiercing;
                bool ignoreObstacles = cardData.ignoreObstacles || primary.ignoreObstacles;

                if (string.Equals(areaType, "DirectionalLine", StringComparison.OrdinalIgnoreCase))
                {
                    int minDist = effMinDist > 0 ? effMinDist : 1;
                    int maxDist = effMaxDist > 0
                        ? Mathf.Max(effMaxDist, primary.distance)
                        : Mathf.Max(1, primary.distance);
                    int width = primary.width > 0 ? primary.width : 1;

                    string lineDesc = isPiercing ? "전방 직선 관통" : "전방 직선";
                    if (width > 1)
                    {
                        lineDesc += $" (폭 {width})";
                    }

                    string result = $"사거리 {FormatDistanceRange(minDist, maxDist)} · {lineDesc}";
                    return AppendModifierFlags(result, isPiercing: false, ignoreObstacles: ignoreObstacles, includePiercing: false);
                }

                if (string.Equals(areaType, "HexCone", StringComparison.OrdinalIgnoreCase))
                {
                    int dist = Mathf.Max(1, primary.distance);
                    string result = $"전방 부채꼴 {dist}칸";
                    return AppendModifierFlags(result, isPiercing, ignoreObstacles, includePiercing: false);
                }

                if (string.Equals(areaType, "HexCross", StringComparison.OrdinalIgnoreCase))
                {
                    int dist = Mathf.Max(1, primary.distance);
                    return AppendModifierFlags($"전방 X자 {dist}칸", isPiercing, ignoreObstacles, includePiercing: false);
                }

                if (string.Equals(areaType, "HexTri", StringComparison.OrdinalIgnoreCase))
                {
                    int dist = Mathf.Max(1, primary.distance);
                    return AppendModifierFlags($"전방 Y자 {dist}칸", isPiercing, ignoreObstacles, includePiercing: false);
                }

                if (string.Equals(areaType, "HexFill", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(areaType, "HexRing", StringComparison.OrdinalIgnoreCase))
                {
                    int dist = Mathf.Max(1, primary.distance);
                    return AppendModifierFlags($"전방 반경 {dist}칸", isPiercing, ignoreObstacles, includePiercing: false);
                }

                if (string.Equals(areaType, "WholeMap", StringComparison.OrdinalIgnoreCase))
                {
                    return "전장 전체";
                }

                if (string.Equals(areaType, "Pattern", StringComparison.OrdinalIgnoreCase))
                {
                    string baseText = effMaxDist > 0
                        ? $"사거리 {FormatDistanceRange(Mathf.Max(1, effMinDist), effMaxDist)} · 전방 특수 범위"
                        : "전방 특수 범위";
                    return AppendModifierFlags(baseText, isPiercing, ignoreObstacles, includePiercing: true);
                }
            }
        }

        // additionalEffectAreaList가 없는 Directional 카드는 시전자 정면 minDist..maxDist 직선 판정
        int fallbackMin = effMinDist > 0 ? effMinDist : 1;
        int fallbackMax = effMaxDist > 0 ? effMaxDist : fallbackMin;
        string shape = fallbackMin == fallbackMax ? "전방 단일" : "전방 직선";
        string text = $"사거리 {FormatDistanceRange(fallbackMin, fallbackMax)} · {shape}";
        return AppendModifierFlags(text, cardData.isPiercing, cardData.ignoreObstacles, includePiercing: true);
    }

    private static string FormatAreaGround(CardData cardData, IReadOnlyList<EffectArea> areas, bool hasAreas, int effMinDist, int effMaxDist)
    {
        int minDist = Mathf.Max(0, effMinDist);
        int maxDist = Mathf.Max(minDist, effMaxDist);
        string rangePrefix = maxDist > 0
            ? $"사거리 {FormatDistanceRange(minDist > 0 ? minDist : 1, maxDist)}"
            : "지정 타일";

        EffectArea primary = hasAreas ? FindFirstValidArea(areas) : null;
        string areaDesc = primary != null ? FormatTargetCenteredShape(primary) : "지정 타일";
        bool isPiercing = cardData.isPiercing || (primary != null && primary.isPiercing);
        bool ignoreObstacles = cardData.ignoreObstacles || (primary != null && primary.ignoreObstacles);

        string combined = maxDist > 0 ? $"{rangePrefix} · {areaDesc}" : areaDesc;
        return AppendModifierFlags(combined, isPiercing, ignoreObstacles, includePiercing: true);
    }

    private static string FormatMultiEnemy(CardData cardData, int effMinDist, int effMaxDist, int effTargetCount)
    {
        int minDist = effMinDist > 0 ? effMinDist : 1;
        int maxDist = Mathf.Max(minDist, effMaxDist);
        int count = Mathf.Max(1, effTargetCount);
        string text = $"사거리 {FormatDistanceRange(minDist, maxDist)} · 적 {count}명 지정";
        return AppendModifierFlags(text, cardData.isPiercing, cardData.ignoreObstacles, includePiercing: true);
    }

    private static string FormatRandomEnemy(CardData cardData, int effMinDist, int effMaxDist, int effTargetCount)
    {
        int minDist = effMinDist > 0 ? effMinDist : 1;
        int maxDist = Mathf.Max(minDist, effMaxDist);
        int count = Mathf.Max(1, effTargetCount);
        string text = $"사거리 {FormatDistanceRange(minDist, maxDist)} · 무작위 적 {count}명";
        return AppendModifierFlags(text, cardData.isPiercing, cardData.ignoreObstacles, includePiercing: false);
    }

    private static string FormatSingleTarget(CardData cardData, IReadOnlyList<EffectArea> areas, bool hasAreas, int effMinDist, int effMaxDist, bool isAlly)
    {
        int minDist = effMinDist > 0 ? effMinDist : 1;
        int maxDist = Mathf.Max(minDist, effMaxDist);
        string targetLabel = isAlly ? "단일 아군" : "단일";

        EffectArea primary = hasAreas ? FindFirstValidArea(areas) : null;
        bool isPiercing = cardData.isPiercing || (primary != null && primary.isPiercing);
        bool ignoreObstacles = cardData.ignoreObstacles || (primary != null && primary.ignoreObstacles);

        string body;
        if (primary != null && !string.Equals(primary.areaType, "Single", StringComparison.OrdinalIgnoreCase))
        {
            string aoeDesc = FormatTargetCenteredShape(primary);
            body = $"사거리 {FormatDistanceRange(minDist, maxDist)} · {targetLabel} + {aoeDesc}";
        }
        else
        {
            body = $"사거리 {FormatDistanceRange(minDist, maxDist)} · {targetLabel}";
        }

        return AppendModifierFlags(body, isPiercing, ignoreObstacles, includePiercing: true);
    }

    private static string FormatSelfCenteredShape(int effMinDist, EffectArea area)
    {
        string areaType = area.areaType ?? string.Empty;
        int dist = Mathf.Max(1, area.distance);

        if (string.Equals(areaType, "WholeMap", StringComparison.OrdinalIgnoreCase))
        {
            return "전장 전체";
        }

        if (string.Equals(areaType, "HexRing", StringComparison.OrdinalIgnoreCase))
        {
            return dist <= 1 ? "자신 주변 1칸" : $"자신 주변 {dist}칸 (고리)";
        }

        if (string.Equals(areaType, "HexFill", StringComparison.OrdinalIgnoreCase))
        {
            return $"자신 주변 {dist}칸";
        }

        if (string.Equals(areaType, "HexCone", StringComparison.OrdinalIgnoreCase))
        {
            return $"전방 부채꼴 {dist}칸";
        }

        if (string.Equals(areaType, "HexCross", StringComparison.OrdinalIgnoreCase))
        {
            return $"자신 기준 X자 {dist}칸";
        }

        if (string.Equals(areaType, "HexTri", StringComparison.OrdinalIgnoreCase))
        {
            return $"자신 기준 Y자 {dist}칸";
        }

        if (string.Equals(areaType, "DirectionalLine", StringComparison.OrdinalIgnoreCase))
        {
            int minDist = effMinDist > 0 ? effMinDist : 1;
            int maxDist = Mathf.Max(minDist, dist);
            return $"전방 직선 {FormatDistanceRange(minDist, maxDist)}칸";
        }

        if (string.Equals(areaType, "Pattern", StringComparison.OrdinalIgnoreCase))
        {
            return "자신 기준 특수 범위";
        }

        return "자신 주변";
    }

    private static string FormatTargetCenteredShape(EffectArea area)
    {
        string areaType = area.areaType ?? string.Empty;
        int dist = Mathf.Max(1, area.distance);

        if (string.Equals(areaType, "WholeMap", StringComparison.OrdinalIgnoreCase))
        {
            return "전장 전체";
        }

        if (string.Equals(areaType, "HexFill", StringComparison.OrdinalIgnoreCase))
        {
            return $"반경 {dist}칸";
        }

        if (string.Equals(areaType, "HexRing", StringComparison.OrdinalIgnoreCase))
        {
            return dist <= 1 ? "주변 1칸" : $"반경 {dist}칸 (고리)";
        }

        if (string.Equals(areaType, "HexCross", StringComparison.OrdinalIgnoreCase))
        {
            return $"X자 {dist}칸";
        }

        if (string.Equals(areaType, "HexTri", StringComparison.OrdinalIgnoreCase))
        {
            return $"Y자 {dist}칸";
        }

        if (string.Equals(areaType, "HexCone", StringComparison.OrdinalIgnoreCase))
        {
            return $"부채꼴 {dist}칸";
        }

        if (string.Equals(areaType, "DirectionalLine", StringComparison.OrdinalIgnoreCase))
        {
            return $"직선 {dist}칸";
        }

        if (string.Equals(areaType, "Pattern", StringComparison.OrdinalIgnoreCase))
        {
            return "특수 범위";
        }

        return "단일 타일";
    }

    private static EffectArea FindFirstValidArea(IReadOnlyList<EffectArea> areas)
    {
        if (areas == null) return null;
        for (int i = 0; i < areas.Count; i++)
        {
            if (areas[i] != null && !string.IsNullOrEmpty(areas[i].areaType))
            {
                return areas[i];
            }
        }
        return null;
    }

    private static string FormatDistanceRange(int minDist, int maxDist)
    {
        int clampedMin = Mathf.Max(0, minDist);
        int clampedMax = Mathf.Max(clampedMin, maxDist);
        return clampedMin == clampedMax ? clampedMin.ToString() : $"{clampedMin}~{clampedMax}";
    }

    private static string AppendModifierFlags(string baseText, bool isPiercing, bool ignoreObstacles, bool includePiercing)
    {
        string result = baseText;
        if (includePiercing && isPiercing)
        {
            result += " · 관통";
        }

        if (ignoreObstacles)
        {
            result += " · 장애물 무시";
        }

        return result;
    }
}
