using System;
using System.Collections.Generic;
using CardTypes;
using Project109.ModContentEditor.Core.Validation;
using UnityEngine;

namespace Project109.ModContentEditor.Core.Preview
{
    public sealed class HexAoEPreviewResult
    {
        public Vector2Int GridSize { get; set; }
        public Vector2Int CasterCoord { get; set; }
        public Vector2Int TargetCoord { get; set; }
        public LookDirection EffectiveFacing { get; set; }

        public HashSet<Vector2Int> RangeTiles { get; } = new HashSet<Vector2Int>();
        public HashSet<Vector2Int> AoETiles { get; } = new HashSet<Vector2Int>();
        public HashSet<Vector2Int> LoSTiles { get; } = new HashSet<Vector2Int>();
        public List<string> InvalidPatternEntries { get; } = new List<string>();
    }

    /// <summary>
    /// GameMap MonoBehaviour 없이 HexMath와 EffectAreaShapeGenerator를 직접 호출하여
    /// 런타임 GameMap.CalculateCardAoECoords / TargetingStrategies와 동일한 AoE 및 LoS 좌표를 계산합니다.
    /// - 실제 적중 타일(AoETiles)과 투사체 사선 경로(LoSTiles) 분리
    /// - AreaSelf 빈 리스트 폴백 일치
    /// - 잘못된 Pattern/areaType 선검증으로 콘솔 Debug.LogWarning 스팸 원천 차단
    /// </summary>
    public static class HexAoEPreviewCalculator
    {
        public static HexAoEPreviewResult Calculate(
            CardData cardData,
            Vector2Int gridSize,
            Vector2Int casterCoord,
            Vector2Int targetCoord,
            LookDirection facing,
            IReadOnlyList<EffectArea> effectAreaOverride = null,
            int? minDistanceOverride = null,
            int? maxDistanceOverride = null)
        {
            var result = new HexAoEPreviewResult
            {
                GridSize = gridSize,
                CasterCoord = casterCoord,
                TargetCoord = targetCoord,
                EffectiveFacing = EffectAreaShapeGenerator.GetDirectionFromCoords(casterCoord, targetCoord, facing)
            };

            if (cardData == null) return result;

            int effMinDist = minDistanceOverride ?? cardData.targetMinDistance;
            int effMaxDist = maxDistanceOverride ?? cardData.targetMaxDistance;
            TargetType targetType = cardData.parsedTargetType;

            // 1. 사거리(RangeTiles) 계산
            ComputeRangeTiles(gridSize, casterCoord, targetType, effMinDist, effMaxDist, result.RangeTiles);

            // 2. 효과 범위(AoETiles) 및 투사체 사선 경로(LoSTiles) 분리 계산
            IReadOnlyList<EffectArea> areas = effectAreaOverride ?? cardData.additionalEffectAreaList;
            if (areas != null && areas.Count > 0)
            {
                for (int i = 0; i < areas.Count; i++)
                {
                    EffectArea area = areas[i];
                    if (area == null || string.IsNullOrWhiteSpace(area.areaType)) continue;

                    string areaType = area.areaType.Trim();
                    if (!ModContentValidator.ValidAreaTypes.Contains(areaType))
                    {
                        result.InvalidPatternEntries.Add($"[미지원 areaType] '{areaType}'");
                        continue;
                    }

                    if (string.Equals(areaType, "WholeMap", StringComparison.Ordinal))
                    {
                        AddAllInBounds(EffectAreaShapeGenerator.GetWholeMap(gridSize), gridSize, result.AoETiles);
                    }
                    else if (string.Equals(areaType, "DirectionalLine", StringComparison.Ordinal))
                    {
                        int minDist = effMinDist > 0 ? effMinDist : 1;
                        int maxDist = effMaxDist > 0
                            ? Mathf.Max(effMaxDist, area.distance)
                            : Mathf.Max(1, area.distance);
                        int width = area.width > 0 ? area.width : 1;
                        var line = EffectAreaShapeGenerator.GetDirectionalLine(gridSize, casterCoord, result.EffectiveFacing, minDist, maxDist, width);
                        AddAllInBounds(line, gridSize, result.AoETiles);
                    }
                    else if (string.Equals(areaType, "Pattern", StringComparison.Ordinal))
                    {
                        Vector2Int anchor = targetType == TargetType.AreaGround ? targetCoord : casterCoord;
                        List<string> validPattern = FilterValidPatternEntries(area.pattern, result.InvalidPatternEntries);
                        if (validPattern.Count > 0)
                        {
                            var patternTiles = EffectAreaShapeGenerator.GetPatternWithRotation(gridSize, anchor, validPattern, result.EffectiveFacing);
                            AddAllInBounds(patternTiles, gridSize, result.AoETiles);
                        }
                    }
                    else
                    {
                        Vector2Int center = (targetType == TargetType.AreaSelf ||
                                             targetType == TargetType.Directional ||
                                             targetType == TargetType.Self)
                            ? casterCoord
                            : targetCoord;
                        int shapeLen = Mathf.Max(1, Mathf.Abs(effMaxDist - effMinDist));
                        var shapeTiles = EffectAreaShapeGenerator.GetShapePositions(
                            areaType,
                            gridSize,
                            shapeLen,
                            center.x,
                            center.y,
                            area.distance,
                            result.EffectiveFacing);
                        AddAllInBounds(shapeTiles, gridSize, result.AoETiles);
                    }
                }
            }
            else
            {
                if (targetType == TargetType.AreaSelf)
                {
                    // AreaSelfTargetingStrategy 계약: additionalEffectAreaList 미지정 시 minDist..maxDist 사거리 내 타일 전체
                    int minD = Mathf.Max(0, effMinDist);
                    int maxD = Mathf.Max(minD, effMaxDist);
                    for (int x = 0; x < gridSize.x; x++)
                    {
                        for (int y = 0; y < gridSize.y; y++)
                        {
                            int d = HexMath.Distance(casterCoord.x, casterCoord.y, x, y);
                            if (d >= minD && d <= maxD)
                            {
                                result.AoETiles.Add(new Vector2Int(x, y));
                            }
                        }
                    }
                }
                else if (targetType == TargetType.Directional)
                {
                    int minDist = effMinDist > 0 ? effMinDist : 1;
                    int maxDist = effMaxDist > 0 ? effMaxDist : minDist;
                    for (int step = minDist; step <= maxDist; step++)
                    {
                        Vector2Int coord = HexMath.Step(casterCoord, result.EffectiveFacing, step);
                        if (IsInside(coord, gridSize))
                        {
                            result.AoETiles.Add(coord);
                        }
                    }
                }
                else if (targetType == TargetType.AllEnemies || targetType == TargetType.AllAllies)
                {
                    AddAllInBounds(EffectAreaShapeGenerator.GetWholeMap(gridSize), gridSize, result.AoETiles);
                }
                else if (targetType == TargetType.Self)
                {
                    if (IsInside(casterCoord, gridSize))
                    {
                        result.AoETiles.Add(casterCoord);
                    }
                }
                else
                {
                    // 단일/지정형 원거리 카드: 사선 경로는 LoSTiles로 분리하고 실제 적중 타일은 TargetCoord만 표시
                    if (IsInside(targetCoord, gridSize))
                    {
                        result.AoETiles.Add(targetCoord);
                    }

                    if (casterCoord != targetCoord && !cardData.ignoreObstacles)
                    {
                        List<Vector2Int> ray = HexMath.GetLine(casterCoord, targetCoord, includeOrigin: false);
                        for (int i = 0; i < ray.Count; i++)
                        {
                            Vector2Int coord = ray[i];
                            if (coord != targetCoord && IsInside(coord, gridSize))
                            {
                                result.LoSTiles.Add(coord);
                            }
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 시전자(caster)를 중심으로 타깃 좌표를 60° CCW 스텝만큼 함께 회전합니다.
        /// 지정형(origin != target) 카드의 6방향 패턴/부채꼴 회전 검증에 사용합니다.
        /// </summary>
        public static Vector2Int RotateTargetAroundCaster(
            Vector2Int casterCoord,
            Vector2Int targetCoord,
            int steps60CCW,
            Vector2Int gridSize)
        {
            if (casterCoord == targetCoord) return targetCoord;

            HexMath.OddRToAxial(casterCoord.x, casterCoord.y, out int cq, out int cr);
            HexMath.OddRToAxial(targetCoord.x, targetCoord.y, out int tq, out int tr);
            HexMath.RotateAxial(tq - cq, tr - cr, steps60CCW, out int rq, out int rr);
            Vector2Int rotated = HexMath.AxialToOddR(cq + rq, cr + rr);
            return new Vector2Int(
                Mathf.Clamp(rotated.x, 0, Mathf.Max(0, gridSize.x - 1)),
                Mathf.Clamp(rotated.y, 0, Mathf.Max(0, gridSize.y - 1)));
        }

        /// <summary>
        /// 클릭한 월드 타일을 현재 시선(facing) 기준 East(0°) 역회전 Axial 오프셋("dq, dr")으로 변환해
        /// Pattern 리스트에 토글(추가/제거)합니다.
        /// </summary>
        public static bool TogglePatternOffset(EffectArea area, Vector2Int anchorCoord, Vector2Int clickedCoord, LookDirection facing)
        {
            if (area == null) return false;
            if (area.pattern == null) area.pattern = new List<string>();

            HexMath.OddRToAxial(anchorCoord.x, anchorCoord.y, out int aq, out int ar);
            HexMath.OddRToAxial(clickedCoord.x, clickedCoord.y, out int cq, out int cr);
            int relQ = cq - aq;
            int relR = cr - ar;

            // 역회전: (6 - facing) 스텝 CCW
            int inverseSteps = (HexMath.DirectionCount - ((int)facing % HexMath.DirectionCount)) % HexMath.DirectionCount;
            HexMath.RotateAxial(relQ, relR, inverseSteps, out int eastQ, out int eastR);

            for (int i = area.pattern.Count - 1; i >= 0; i--)
            {
                if (ModContentValidator.TryParseAxialPatternOffset(area.pattern[i], out int pq, out int pr) &&
                    pq == eastQ && pr == eastR)
                {
                    area.pattern.RemoveAt(i);
                    return false; // 제거됨
                }
            }

            area.pattern.Add($"{eastQ}, {eastR}");
            return true; // 추가됨
        }

        private static void ComputeRangeTiles(
            Vector2Int gridSize,
            Vector2Int casterCoord,
            TargetType targetType,
            int minDist,
            int maxDist,
            HashSet<Vector2Int> outRange)
        {
            if (targetType == TargetType.Self)
            {
                if (IsInside(casterCoord, gridSize)) outRange.Add(casterCoord);
                return;
            }

            if (targetType == TargetType.AllEnemies || targetType == TargetType.AllAllies)
            {
                for (int x = 0; x < gridSize.x; x++)
                {
                    for (int y = 0; y < gridSize.y; y++)
                    {
                        outRange.Add(new Vector2Int(x, y));
                    }
                }
                return;
            }

            int clampedMin = Mathf.Max(0, minDist);
            int clampedMax = Mathf.Max(clampedMin, maxDist);
            for (int x = 0; x < gridSize.x; x++)
            {
                for (int y = 0; y < gridSize.y; y++)
                {
                    int dist = HexMath.Distance(casterCoord.x, casterCoord.y, x, y);
                    if (dist >= clampedMin && dist <= clampedMax)
                    {
                        outRange.Add(new Vector2Int(x, y));
                    }
                }
            }
        }

        private static List<string> FilterValidPatternEntries(List<string> pattern, List<string> invalidOut)
        {
            var valid = new List<string>();
            if (pattern == null) return valid;

            for (int i = 0; i < pattern.Count; i++)
            {
                string entry = pattern[i];
                if (string.IsNullOrWhiteSpace(entry)) continue;

                if (ModContentValidator.TryParseAxialPatternOffset(entry, out _, out _))
                {
                    valid.Add(entry);
                }
                else
                {
                    invalidOut.Add(entry);
                }
            }

            return valid;
        }

        private static bool IsInside(Vector2Int coord, Vector2Int gridSize)
        {
            return coord.x >= 0 && coord.x < gridSize.x && coord.y >= 0 && coord.y < gridSize.y;
        }

        private static void AddAllInBounds(List<Vector2Int> coords, Vector2Int gridSize, HashSet<Vector2Int> target)
        {
            if (coords == null) return;
            for (int i = 0; i < coords.Count; i++)
            {
                if (IsInside(coords[i], gridSize))
                {
                    target.Add(coords[i]);
                }
            }
        }
    }
}
