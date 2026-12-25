using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class TileNode : IComparable<TileNode>
{
    public bool isWalkable;
    public int gridX;
    public int gridY;
    public int extraEnterCost;

    public int gCost;
    public int hCost;
    public int stepCount;
    public bool isClosed;
    public TileNode parentNode;

    public TileNode(bool nisWalkable, int nGridX, int nGridY, int nExtraEnterCost = 0)
    {
        Reset(nisWalkable, nGridX, nGridY, nExtraEnterCost);
    }

    public void Reset(bool nisWalkable, int nGridX, int nGridY, int nExtraEnterCost = 0)
    {
        isWalkable = nisWalkable;
        gridX = nGridX;
        gridY = nGridY;
        extraEnterCost = Mathf.Max(0, nExtraEnterCost);
        gCost = int.MaxValue;
        hCost = 0;
        stepCount = int.MaxValue;
        isClosed = false;
        parentNode = null;
    }

    public int fCost => gCost + hCost;

    public int CompareTo(TileNode other)
    {
        if (other == null) return 1;
        return fCost.CompareTo(other.fCost);
    }
}

public class RoutePathfinding
{
    /// <summary>기본 육각 1칸 이동 비용 가중치입니다.</summary>
    public const int StepBaseCost = 10;

    /// <summary>적대 위험 타일(함정/장판) 1개당 부여되는 A* 회피 페널티 비용입니다 (우회 우선, 유일 경로 돌파).</summary>
    public const int DefaultHazardPenaltyCost = 100;

    /// <summary>
    /// 메인 스레드에서 반복 할당 없이 재사용할 수 있는 공유 길찾기 인스턴스입니다.
    /// </summary>
    public static readonly RoutePathfinding Shared = new RoutePathfinding();

    /// <summary>
    /// 큐 적재 시점의 비용 스냅샷을 보존해 in-place 힙 변조를 원천 차단하는 불변 우선순위 큐 엔트리입니다.
    /// </summary>
    private readonly struct PathQueueEntry : IComparable<PathQueueEntry>
    {
        public readonly TileNode Node;
        public readonly int FCost;
        public readonly int GCost;
        public readonly int HCost;
        public readonly int StepCount;

        public PathQueueEntry(TileNode node, int fCost, int gCost, int hCost, int stepCount)
        {
            Node = node;
            FCost = fCost;
            GCost = gCost;
            HCost = hCost;
            StepCount = stepCount;
        }

        public int CompareTo(PathQueueEntry other)
        {
            int cmp = FCost.CompareTo(other.FCost);
            if (cmp != 0) return cmp;
            cmp = HCost.CompareTo(other.HCost);
            if (cmp != 0) return cmp;
            return StepCount.CompareTo(other.StepCount);
        }
    }

    private readonly PriorityQueue<PathQueueEntry> _tileQueue = new PriorityQueue<PathQueueEntry>(64);

    private TileNode[,] _tileNodeMap;
    private int _allocatedCols = 0;
    private int _allocatedRows = 0;
    private int _lastComputedCols = 0;
    private int _lastComputedRows = 0;
    private TileNode _lastStartNode;
    private int _lastStartTileId = 0;
    private int _lastMoverId = 0;
    private MoverCapability _lastCapabilities = MoverCapability.None;
    private int _lastHazardPenaltyCost = 0;
    private bool _hasComputedCache = false;

    private void InvalidateComputedCache()
    {
        _lastComputedCols = 0;
        _lastComputedRows = 0;
        _lastStartNode = null;
        _lastStartTileId = 0;
        _lastMoverId = 0;
        _lastCapabilities = MoverCapability.None;
        _lastHazardPenaltyCost = 0;
        _hasComputedCache = false;
    }

    public List<Tile> TilePathfinding(Tile start, Tile target, List<List<Tile>> map, MoverCapability capabilities = MoverCapability.None)
    {
        return TilePathfinding(start, target, map, capabilities, null, 0);
    }

    public List<Tile> TilePathfinding(
        Tile start,
        Tile target,
        List<List<Tile>> map,
        MoverCapability capabilities,
        Character moverCharacter,
        int hazardPenaltyCost)
    {
        List<Tile> resultPath = new List<Tile>();
        TilePathfindingNonAlloc(start, target, map, resultPath, capabilities, moverCharacter, hazardPenaltyCost, out _);
        return resultPath;
    }

    /// <summary>
    /// 지정된 시작 타일에서 목표 타일까지의 최단 경로를 A* 알고리즘으로 탐색하여 전달받은 리스트에 힙 할당 없이 채웁니다.
    /// </summary>
    public void TilePathfindingNonAlloc(Tile start, Tile target, List<List<Tile>> map, List<Tile> results, MoverCapability capabilities = MoverCapability.None)
    {
        TilePathfindingNonAlloc(start, target, map, results, capabilities, null, 0, out _);
    }

    /// <summary>
    /// 피아 식별 위험 타일 회피 페널티를 반영하여 A* 최적 경로와 총 비용(totalPathCost)을 힙 할당 없이 계산합니다.
    /// </summary>
    public void TilePathfindingNonAlloc(
        Tile start,
        Tile target,
        List<List<Tile>> map,
        List<Tile> results,
        MoverCapability capabilities,
        Character moverCharacter,
        int hazardPenaltyCost,
        out int totalPathCost)
    {
        totalPathCost = int.MaxValue;
        if (results == null)
        {
            return;
        }
        results.Clear();

        if (start == null || target == null || map == null || map.Count == 0 || map[0].Count == 0)
        {
            return;
        }

        _tileQueue.Clear();
        InvalidateComputedCache();

        // 노드 맵 캐시 갱신 (무할당 재활용, 다른 유닛 점유 타일 차단 + 위험 타일 회피 페널티 적용)
        MakeTileNodeMap(map, capabilities, start, target, moverCharacter, hazardPenaltyCost);

        var startCoord = start.GetCoord();
        var targetCoord = target.GetCoord();

        if (startCoord.x < 0 || startCoord.x >= map.Count || startCoord.y < 0 || startCoord.y >= map[0].Count ||
            targetCoord.x < 0 || targetCoord.x >= map.Count || targetCoord.y < 0 || targetCoord.y >= map[0].Count)
        {
            return;
        }

        TileNode startNode = _tileNodeMap[startCoord.x, startCoord.y];
        TileNode targetNode = _tileNodeMap[targetCoord.x, targetCoord.y];

        startNode.gCost = 0;
        startNode.hCost = GetDistanceToTileNode(startNode, targetNode);
        startNode.stepCount = 0;
        _tileQueue.Enqueue(new PathQueueEntry(startNode, startNode.hCost, 0, startNode.hCost, 0));

        while (_tileQueue.Count > 0)
        {
            PathQueueEntry entry = _tileQueue.Dequeue();
            TileNode currentTile = entry.Node;
            if (currentTile.isClosed || entry.GCost > currentTile.gCost)
            {
                continue;
            }

            currentTile.isClosed = true;

            if (currentTile == targetNode)
            {
                totalPathCost = currentTile.gCost;
                // 현재까지 탐색한 방향 반대로 트래킹 시작
                RetracePathNonAlloc(startNode, targetNode, map, results);
                return;
            }

            // 현재 타일의 6방향 육각 이웃 탐색
            for (int i = 0; i < HexMath.DirectionCount; i++)
            {
                HexMath.GetOddRNeighbor(currentTile.gridX, currentTile.gridY, i, out int x, out int y);

                // 맵을 넘어가거나 통과 불가능하거나 닫힌 목록에 있으면 제외
                if (x >= map.Count || y >= map[0].Count || x < 0 || y < 0)
                    continue;

                TileNode neighbor = _tileNodeMap[x, y];
                if (neighbor == null || !neighbor.isWalkable || neighbor.isClosed)
                    continue;

                // 인접 육각 타일 간 기본 비용은 StepBaseCost(10) + 진입 페널티(>= 0)
                int newGCost = currentTile.gCost + StepBaseCost + neighbor.extraEnterCost;
                int newStepCount = currentTile.stepCount + 1;
                if (newGCost < neighbor.gCost || (newGCost == neighbor.gCost && newStepCount < neighbor.stepCount))
                {
                    neighbor.gCost = newGCost;
                    neighbor.hCost = GetDistanceToTileNode(neighbor, targetNode);
                    neighbor.stepCount = newStepCount;
                    neighbor.parentNode = currentTile;

                    _tileQueue.Enqueue(new PathQueueEntry(neighbor, newGCost + neighbor.hCost, newGCost, neighbor.hCost, newStepCount));
                }
            }
        }
    }

    /// <summary>
    /// 시작 타일에서 도달 가능한 모든 타일까지의 최소 경로 비용 및 스텝 수를 단일 다중 목표 탐색(Dijkstra)으로 계산합니다.
    /// 결과는 TryGetReachableNodeInfo 및 RetraceComputedPathNonAlloc으로 조회합니다.
    /// </summary>
    public bool ComputeReachableCosts(
        Tile start,
        List<List<Tile>> map,
        MoverCapability capabilities = MoverCapability.None,
        Character moverCharacter = null,
        int hazardPenaltyCost = 0)
    {
        InvalidateComputedCache();

        if (start == null || map == null || map.Count == 0 || map[0] == null || map[0].Count == 0)
        {
            return false;
        }

        Vector2Int startCoord = start.GetCoord();
        int cols = map.Count;
        int rows = map[0].Count;
        if (startCoord.x < 0 || startCoord.x >= cols || startCoord.y < 0 || startCoord.y >= rows)
        {
            return false;
        }

        _tileQueue.Clear();
        MakeTileNodeMap(map, capabilities, start, target: null, moverCharacter, hazardPenaltyCost);

        TileNode startNode = _tileNodeMap[startCoord.x, startCoord.y];
        startNode.gCost = 0;
        startNode.hCost = 0;
        startNode.stepCount = 0;
        _tileQueue.Enqueue(new PathQueueEntry(startNode, 0, 0, 0, 0));

        while (_tileQueue.Count > 0)
        {
            PathQueueEntry entry = _tileQueue.Dequeue();
            TileNode currentTile = entry.Node;
            if (currentTile.isClosed || entry.GCost > currentTile.gCost)
            {
                continue;
            }

            currentTile.isClosed = true;

            for (int i = 0; i < HexMath.DirectionCount; i++)
            {
                HexMath.GetOddRNeighbor(currentTile.gridX, currentTile.gridY, i, out int x, out int y);
                if (x >= cols || y >= rows || x < 0 || y < 0)
                    continue;

                TileNode neighbor = _tileNodeMap[x, y];
                if (neighbor == null || !neighbor.isWalkable || neighbor.isClosed)
                    continue;

                int newGCost = currentTile.gCost + StepBaseCost + neighbor.extraEnterCost;
                int newStepCount = currentTile.stepCount + 1;
                if (newGCost < neighbor.gCost || (newGCost == neighbor.gCost && newStepCount < neighbor.stepCount))
                {
                    neighbor.gCost = newGCost;
                    neighbor.hCost = 0;
                    neighbor.stepCount = newStepCount;
                    neighbor.parentNode = currentTile;
                    _tileQueue.Enqueue(new PathQueueEntry(neighbor, newGCost, newGCost, 0, newStepCount));
                }
            }
        }

        _lastComputedCols = cols;
        _lastComputedRows = rows;
        _lastStartNode = startNode;
        _lastStartTileId = start.GetInstanceID();
        _lastMoverId = moverCharacter != null ? moverCharacter.GetInstanceID() : 0;
        _lastCapabilities = capabilities;
        _lastHazardPenaltyCost = hazardPenaltyCost;
        _hasComputedCache = true;
        return true;
    }

    /// <summary>
    /// 직전 ComputeReachableCosts 호출 결과에서 지정 좌표의 도달 가능 여부, 총 비용 및 스텝 수를 반환합니다.
    /// </summary>
    public bool TryGetReachableNodeInfo(int col, int row, out int pathCost, out int stepCount)
    {
        pathCost = int.MaxValue;
        stepCount = int.MaxValue;

        if (_lastStartNode == null || _tileNodeMap == null ||
            col < 0 || col >= _lastComputedCols || row < 0 || row >= _lastComputedRows)
        {
            return false;
        }

        TileNode node = _tileNodeMap[col, row];
        if (node == null || !node.isClosed || node.gCost >= int.MaxValue)
        {
            return false;
        }

        pathCost = node.gCost;
        stepCount = node.stepCount;
        return true;
    }

    /// <summary>
    /// 직전 ComputeReachableCosts 호출 결과로부터 목표 타일까지의 최단 경로를 힙 할당 없이 역추적합니다.
    /// </summary>
    public void RetraceComputedPathNonAlloc(Tile target, List<List<Tile>> map, List<Tile> results)
    {
        if (results == null) return;
        results.Clear();

        if (_lastStartNode == null || target == null || map == null || map.Count == 0 || map[0].Count == 0)
        {
            return;
        }

        Vector2Int coord = target.GetCoord();
        if (coord.x < 0 || coord.x >= _lastComputedCols || coord.y < 0 || coord.y >= _lastComputedRows ||
            coord.x >= map.Count || coord.y >= map[0].Count)
        {
            return;
        }

        TileNode targetNode = _tileNodeMap[coord.x, coord.y];
        if (targetNode == null || !targetNode.isClosed || targetNode.gCost >= int.MaxValue)
        {
            return;
        }

        RetracePathNonAlloc(_lastStartNode, targetNode, map, results);
    }

    /// <summary>
    /// 직전 ComputeReachableCosts 호출이 동일한 탐색 조건(시작 타일·맵 크기·이동 능력·이동자·위험 페널티)으로 계산되었고
    /// 목표 타일이 도달 가능한 경우, 재탐색 없이 Dijkstra 최단(최소 비용·최소 스텝) 경로를 힙 할당 없이 역추적합니다.
    /// </summary>
    public bool TryRetraceComputedPathNonAlloc(
        Tile start,
        Tile target,
        List<List<Tile>> map,
        List<Tile> results,
        MoverCapability capabilities,
        Character moverCharacter,
        int hazardPenaltyCost,
        bool consumeCache = false)
    {
        if (results == null) return false;
        results.Clear();

        if (!_hasComputedCache || _lastStartNode == null || _tileNodeMap == null ||
            start == null || target == null ||
            map == null || map.Count == 0 || map[0] == null || map[0].Count == 0)
        {
            return false;
        }

        if (map.Count != _lastComputedCols || map[0].Count != _lastComputedRows)
        {
            return false;
        }

        if (start.GetInstanceID() != _lastStartTileId ||
            capabilities != _lastCapabilities ||
            hazardPenaltyCost != _lastHazardPenaltyCost)
        {
            return false;
        }

        int moverId = moverCharacter != null ? moverCharacter.GetInstanceID() : 0;
        if (moverId != _lastMoverId)
        {
            return false;
        }

        Vector2Int startCoord = start.GetCoord();
        if (startCoord.x != _lastStartNode.gridX || startCoord.y != _lastStartNode.gridY)
        {
            return false;
        }

        Vector2Int targetCoord = target.GetCoord();
        if (targetCoord.x < 0 || targetCoord.x >= _lastComputedCols ||
            targetCoord.y < 0 || targetCoord.y >= _lastComputedRows)
        {
            return false;
        }

        List<Tile> targetCol = map[targetCoord.x];
        if (targetCol == null || targetCoord.y >= targetCol.Count || targetCol[targetCoord.y] != target)
        {
            return false;
        }

        TileNode targetNode = _tileNodeMap[targetCoord.x, targetCoord.y];
        if (targetNode == null || !targetNode.isClosed || targetNode.gCost >= int.MaxValue)
        {
            return false;
        }

        RetracePathNonAlloc(_lastStartNode, targetNode, map, results);
        if (consumeCache)
        {
            InvalidateComputedCache();
        }
        return true;
    }

    private void RetracePathNonAlloc(TileNode startNode, TileNode endNode, List<List<Tile>> map, List<Tile> results)
    {
        TileNode currentTileNode = endNode;

        while (currentTileNode != null && currentTileNode != startNode)
        {
            results.Add(map[currentTileNode.gridX][currentTileNode.gridY]);
            currentTileNode = currentTileNode.parentNode;
        }
        results.Reverse();
    }

    private static int GetDistanceToTileNode(TileNode startNode, TileNode endNode)
    {
        // 육각 격자 거리 기반 휴리스틱 및 스텝 가중치 (각 칸 가중치 10)
        return 10 * HexMath.Distance(startNode.gridX, startNode.gridY, endNode.gridX, endNode.gridY);
    }

    // 탐색을 위한 타일 맵 생성 및 캐시 재활용
    private void MakeTileNodeMap(
        List<List<Tile>> map,
        MoverCapability capabilities,
        Tile start = null,
        Tile target = null,
        Character moverCharacter = null,
        int hazardPenaltyCost = 0)
    {
        int column = map.Count;
        int row = map[0].Count;

        // 크기가 커졌을 때만 신규 배열 할당
        if (_tileNodeMap == null || column > _allocatedCols || row > _allocatedRows)
        {
            _allocatedCols = Mathf.Max(column, _allocatedCols);
            _allocatedRows = Mathf.Max(row, _allocatedRows);
            _tileNodeMap = new TileNode[_allocatedCols, _allocatedRows];

            for (int c = 0; c < _allocatedCols; c++)
            {
                for (int r = 0; r < _allocatedRows; r++)
                {
                    _tileNodeMap[c, r] = new TileNode(false, c, r);
                }
            }
        }

        // 기존 인스턴스에 값만 재설정 (GC Alloc 없음)
        for (int columnIndex = 0; columnIndex < column; columnIndex++)
        {
            for (int rowIndex = 0; rowIndex < row; rowIndex++)
            {
                Tile tile = map[columnIndex][rowIndex];
                TerrainType terrain = tile != null ? tile.terrainType : TerrainType.Wall;
                bool isWalkable;

                if (terrain == TerrainType.Wall)
                {
                    isWalkable = (capabilities & MoverCapability.PassWalls) != 0;
                }
                else if (terrain == TerrainType.Obstacle)
                {
                    isWalkable = (capabilities & MoverCapability.PassObstacles) != 0;
                }
                else
                {
                    isWalkable = true;
                }

                // 시작 타일과 목표 타일을 제외한, 다른 살아있는 유닛이 점유 중인 타일 검사:
                // - 적대 유닛 또는 moverCharacter 미지정: 통과 불가
                // - 아군 유닛: 중간 경유 통과 허용 (최종 정지는 Tile.CanEnter / AIPositionPlanner에서 차단, 이동력 1 소모)
                if (isWalkable && tile != null && tile != start && tile != target)
                {
                    Character occupant = tile.occupyingCharacter;
                    if (occupant != null && !occupant.isDead && occupant != moverCharacter)
                    {
                        bool isFriendlyPassThrough = moverCharacter != null && moverCharacter.IsFriendlyTo(occupant);
                        if (!isFriendlyPassThrough)
                        {
                            isWalkable = false;
                        }
                    }
                }

                int extraCost = 0;
                if (isWalkable && moverCharacter != null && hazardPenaltyCost > 0 && tile != null && tile != start)
                {
                    int harmfulCount = 0;
                    ITileHazard trap = tile.occupyingTrap;
                    if (trap != null && trap.IsActive && trap.CanAffect(moverCharacter))
                    {
                        harmfulCount++;
                    }

                    IReadOnlyList<ITileHazard> zones = tile.activeZones;
                    if (zones != null)
                    {
                        for (int z = 0; z < zones.Count; z++)
                        {
                            ITileHazard zone = zones[z];
                            if (zone != null && zone.IsActive && zone.CanAffect(moverCharacter))
                            {
                                harmfulCount++;
                            }
                        }
                    }

                    if (harmfulCount > 0)
                    {
                        extraCost = harmfulCount * hazardPenaltyCost;
                    }
                }

                _tileNodeMap[columnIndex, rowIndex].Reset(isWalkable, columnIndex, rowIndex, extraCost);
            }
        }
    }
}
