using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 격자 맵 상에서 적군 유닛이 시전하려는 카드의 사거리를 만족시키기 위해 
/// 이동해야 할 최적의 타일 위치를 계산하는 플래너 클래스입니다.
/// </summary>
public static class AIPositionPlanner
{
    /// <summary>적 AI 경로 탐색 시 적대 위험 타일(함정/장판)에 적용하는 기본 A* 페널티 비용입니다.</summary>
    public const int DefaultHazardPenaltyCost = RoutePathfinding.DefaultHazardPenaltyCost;

    private static readonly List<Tile> _pathScratch = new List<Tile>(32);

    /// <summary>
    /// 시전자가 특정 카드를 타겟에게 사용하기 위해 이동해야 할 최적의 타일을 계산합니다.
    /// </summary>
    public static Tile PlanOptimalPosition(Character caster, Character target, Card card, GameMap gameMap)
    {
        if (caster == null || target == null || card == null || gameMap == null) return null;

        Tile casterTile = (caster.characterMove != null) ? caster.characterMove.GetCurrentTile() : null;
        Tile targetTile = (target.characterMove != null) ? target.characterMove.GetCurrentTile() : null;
        if (casterTile == null || targetTile == null) return null;

        // 1. 이미 현재 위치에서 사거리 및 직사 사선(LoS)이 모두 만족되는지 확인
        int currentDist = Tile.GetDistance(casterTile, targetTile);
        if (gameMap.CanCardHitTargetFromTile(casterTile, targetTile, card, caster))
        {
            return casterTile; // 이동 필요 없음
        }

        // 2. 단일 다중 목표 탐색(Dijkstra)으로 시전자에서 도달 가능한 모든 타일의 비용·스텝 수를 1회 계산 (후보별 반복 A* 제거 및 0 B)
        List<List<Tile>> tileMap = gameMap.GetTileMap();
        if (tileMap == null || tileMap.Count == 0 || tileMap[0].Count == 0) return null;

        int cols = tileMap.Count;
        int rows = tileMap[0].Count;
        CharacterMove mover = caster.characterMove;
        RoutePathfinding pathfinder = RoutePathfinding.Shared;
        MoverCapability caps = mover != null ? mover.capabilities : MoverCapability.None;

        if (!pathfinder.ComputeReachableCosts(casterTile, tileMap, caps, caster, DefaultHazardPenaltyCost))
        {
            return null;
        }

        // 3. 도달 가능하며 정지 가능한 타일 중 (1순위) 사거리 충족 최저 비용 타일, (2순위) 최근접 육각 거리 접근 타일 선정
        Tile bestInRangeTile = null;
        int bestInRangeCost = int.MaxValue;
        int bestInRangeSteps = int.MaxValue;
        int bestInRangeDist = int.MaxValue;

        Tile bestApproachTile = casterTile;
        int bestApproachDist = currentDist;
        int bestApproachCost = 0;
        int bestApproachSteps = 0;

        for (int c = 0; c < cols; c++)
        {
            List<Tile> col = tileMap[c];
            if (col == null) continue;
            int colCount = Mathf.Min(rows, col.Count);
            for (int r = 0; r < colCount; r++)
            {
                Tile tile = col[r];
                if (tile == null) continue;

                // 자기 타일이거나 정지 진입 가능한 타일만 후보군
                if (tile != casterTile && !tile.CanEnter(mover))
                {
                    continue;
                }

                if (!pathfinder.TryGetReachableNodeInfo(c, r, out int pathCost, out int stepCount))
                {
                    continue;
                }

                int distToTarget = Tile.GetDistance(tile, targetTile);
                if (gameMap.CanCardHitTargetFromTile(tile, targetTile, card, caster))
                {
                    if (pathCost < bestInRangeCost ||
                        (pathCost == bestInRangeCost && stepCount < bestInRangeSteps) ||
                        (pathCost == bestInRangeCost && stepCount == bestInRangeSteps && distToTarget < bestInRangeDist))
                    {
                        bestInRangeCost = pathCost;
                        bestInRangeSteps = stepCount;
                        bestInRangeDist = distToTarget;
                        bestInRangeTile = tile;
                    }
                }
                else
                {
                    // 사거리 타일이 모두 가로막혀 도달 불가능할 때 실제 경로가 존재하는 타일 중 목표와의 육각 거리가 최소인 타일로 접근
                    if (distToTarget < bestApproachDist ||
                        (distToTarget == bestApproachDist && pathCost < bestApproachCost) ||
                        (distToTarget == bestApproachDist && pathCost == bestApproachCost && stepCount < bestApproachSteps))
                    {
                        bestApproachDist = distToTarget;
                        bestApproachCost = pathCost;
                        bestApproachSteps = stepCount;
                        bestApproachTile = tile;
                    }
                }
            }
        }

        return bestInRangeTile != null ? bestInRangeTile : bestApproachTile;
    }

    /// <summary>
    /// Self/AllAllies 버프·방어 카드의 전진 후 시전(advanceBeforeCast)을 위해
    /// 목표와 최소 desiredMinDistance를 유지하면서 도달 가능한 최근접 타일을 계산합니다.
    /// </summary>
    public static Tile PlanApproachPosition(Character caster, Character target, GameMap gameMap, int desiredMinDistance = 1)
    {
        if (caster == null || target == null || gameMap == null) return null;

        Tile casterTile = (caster.characterMove != null) ? caster.characterMove.GetCurrentTile() : null;
        Tile targetTile = (target.characterMove != null) ? target.characterMove.GetCurrentTile() : null;
        if (casterTile == null || targetTile == null) return null;

        int minDist = Mathf.Max(1, desiredMinDistance);
        int currentDist = Tile.GetDistance(casterTile, targetTile);
        if (currentDist <= minDist)
        {
            return casterTile;
        }

        List<List<Tile>> tileMap = gameMap.GetTileMap();
        if (tileMap == null || tileMap.Count == 0 || tileMap[0].Count == 0) return casterTile;

        int cols = tileMap.Count;
        int rows = tileMap[0].Count;
        CharacterMove mover = caster.characterMove;
        RoutePathfinding pathfinder = RoutePathfinding.Shared;
        MoverCapability caps = mover != null ? mover.capabilities : MoverCapability.None;

        if (!pathfinder.ComputeReachableCosts(casterTile, tileMap, caps, caster, DefaultHazardPenaltyCost))
        {
            return casterTile;
        }

        Tile bestTile = casterTile;
        int bestDist = currentDist;
        int bestCost = 0;
        int bestSteps = 0;

        for (int c = 0; c < cols; c++)
        {
            List<Tile> col = tileMap[c];
            if (col == null) continue;
            int colCount = Mathf.Min(rows, col.Count);
            for (int r = 0; r < colCount; r++)
            {
                Tile tile = col[r];
                if (tile == null) continue;

                if (tile != casterTile && !tile.CanEnter(mover))
                {
                    continue;
                }

                if (!pathfinder.TryGetReachableNodeInfo(c, r, out int pathCost, out int stepCount))
                {
                    continue;
                }

                int distToTarget = Tile.GetDistance(tile, targetTile);
                if (distToTarget < minDist)
                {
                    continue;
                }

                if (distToTarget < bestDist ||
                    (distToTarget == bestDist && pathCost < bestCost) ||
                    (distToTarget == bestDist && pathCost == bestCost && stepCount < bestSteps))
                {
                    bestDist = distToTarget;
                    bestCost = pathCost;
                    bestSteps = stepCount;
                    bestTile = tile;
                }
            }
        }

        return bestTile;
    }

    /// <summary>
    /// 가용 이동 스태미나 예산(또는 지정 스텝 예산)에 맞춰 실제 이동할 수 있는 타일을 중간 지점으로 축소/선정합니다.
    /// moveStepBudgetOverride가 지정되면 현재 스태미나 기준 이동 가능 칸수 대신 해당 칸수 예산을 기준으로 계산합니다.
    /// </summary>
    public static Tile GetClampedMoveTarget(
        Character caster,
        Tile finalDestination,
        GameMap gameMap,
        int? moveStepBudgetOverride = null,
        bool consumeCache = true)
    {
        if (caster == null || finalDestination == null || gameMap == null) return null;

        Tile currentTile = (caster.characterMove != null) ? caster.characterMove.GetCurrentTile() : null;
        if (currentTile == null || currentTile == finalDestination) return currentTile;

        // 가용 스태미나 기준 이동 가능 칸수 또는 지정 스텝 예산 확인 (0 이하이면 이동 불가)
        int maxMoveSteps = Mathf.Max(0, moveStepBudgetOverride ?? caster.GetAffordableMoveTiles());
        if (maxMoveSteps <= 0) return currentTile;

        List<List<Tile>> tileMap = gameMap.GetTileMap();
        RoutePathfinding pathfinder = RoutePathfinding.Shared;
        
        MoverCapability caps = (caster != null && caster.characterMove != null) ? caster.characterMove.capabilities : MoverCapability.None;
        // 직전 PlanOptimalPosition의 동일 조건 Dijkstra 캐시가 유효하면 재탐색 없이 최소 비용·최소 스텝 경로를 그대로 역추적
        if (!pathfinder.TryRetraceComputedPathNonAlloc(
            currentTile,
            finalDestination,
            tileMap,
            _pathScratch,
            caps,
            caster,
            DefaultHazardPenaltyCost,
            consumeCache: consumeCache))
        {
            pathfinder.TilePathfindingNonAlloc(currentTile, finalDestination, tileMap, _pathScratch, caps, caster, DefaultHazardPenaltyCost, out _);
        }
        if (_pathScratch.Count == 0) return currentTile;

        // 가용 이동 칸수 한도로 경로 자르기
        int targetIndex = Mathf.Min(_pathScratch.Count - 1, maxMoveSteps - 1);

        // 잘린 도착 지점이 다른 살아있는 유닛에 의해 점유되어 있다면, 역순으로 거슬러 올라가며 비어있는 타일 선택
        while (targetIndex >= 0)
        {
            Tile candidate = _pathScratch[targetIndex];
            if (candidate == currentTile || candidate.occupyingCharacter == null || candidate.occupyingCharacter.isDead || candidate.occupyingCharacter == caster)
            {
                return candidate;
            }
            targetIndex--;
        }

        return currentTile;
    }
}
