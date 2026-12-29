using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

[TestFixture]
public class PriorityQueueTests
{
    private class TestNode : IComparable<TestNode>
    {
        public string Name { get; set; }
        public float Cost { get; set; }

        public TestNode(string name, float cost)
        {
            Name = name;
            Cost = cost;
        }

        public int CompareTo(TestNode other)
        {
            if (other == null) return 1;
            return Cost.CompareTo(other.Cost);
        }
    }

    [Test]
    public void PriorityQueue_EnqueueDequeue_ReturnsInAscendingOrder()
    {
        // Arrange
        var pq = new PriorityQueue<TestNode>(4);

        pq.Enqueue(new TestNode("NodeC", 30f));
        pq.Enqueue(new TestNode("NodeA", 10f));
        pq.Enqueue(new TestNode("NodeD", 40f));
        pq.Enqueue(new TestNode("NodeB", 20f));

        // Act & Assert
        Assert.AreEqual(4, pq.Count);
        Assert.AreEqual("NodeA", pq.Dequeue().Name);
        Assert.AreEqual("NodeB", pq.Dequeue().Name);
        Assert.AreEqual("NodeC", pq.Dequeue().Name);
        Assert.AreEqual("NodeD", pq.Dequeue().Name);
        Assert.AreEqual(0, pq.Count);
    }

    [Test]
    public void PriorityQueue_Peek_ReturnsMinWithoutRemoving()
    {
        // Arrange
        var pq = new PriorityQueue<TestNode>(4);
        pq.Enqueue(new TestNode("High", 100f));
        pq.Enqueue(new TestNode("Low", 5f));

        // Act
        var peeked = pq.Peek();

        // Assert
        Assert.AreEqual("Low", peeked.Name);
        Assert.AreEqual(2, pq.Count);
    }

    [Test]
    public void PriorityQueue_Clear_ResetsCount()
    {
        // Arrange
        var pq = new PriorityQueue<TestNode>(4);
        pq.Enqueue(new TestNode("A", 1f));
        pq.Enqueue(new TestNode("B", 2f));

        // Act
        pq.Clear();

        // Assert
        Assert.AreEqual(0, pq.Count);
    }

    private sealed class WeightedTestHazard : ITileHazard
    {
        public string HazardId { get; }
        public Tile OccupiedTile { get; private set; }
        public bool IsActive { get; private set; } = true;
        public Character Owner => null;
        public HazardTargetFaction TargetFaction => HazardTargetFaction.All;

        public WeightedTestHazard(string hazardId = "WeightedTestHazard")
        {
            HazardId = hazardId;
        }

        public bool CanAffect(Character unit) => unit != null;
        public void InitializeOnTile(Tile tile) => OccupiedTile = tile;
        public void OnUnitEnter(Character unit) { }
        public void OnUnitExit(Character unit) { }
        public bool TryRefresh(ITileHazard incoming) => false;
        public void Disarm() => IsActive = false;
        public void Rearm() => IsActive = true;
    }

    private static List<List<Tile>> CreateGrid(int cols, int rows, List<UnityEngine.Object> cleanup)
    {
        GameObject root = new GameObject("PathfindingTestGrid");
        cleanup.Add(root);

        List<List<Tile>> grid = new List<List<Tile>>(cols);
        for (int c = 0; c < cols; c++)
        {
            List<Tile> col = new List<Tile>(rows);
            for (int r = 0; r < rows; r++)
            {
                GameObject tileGo = new GameObject($"Tile_{c}_{r}");
                tileGo.transform.SetParent(root.transform);
                Tile tile = tileGo.AddComponent<Tile>();
                tile.SetCoord(c, r);
                tile.terrainType = TerrainType.Walkable;
                col.Add(tile);
            }
            grid.Add(col);
        }
        return grid;
    }

    private static Character CreateMover(string name, List<UnityEngine.Object> cleanup)
    {
        GameObject go = new GameObject(name);
        cleanup.Add(go);
        Character c = go.AddComponent<Character>();
        MethodInfo awake = typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        awake?.Invoke(c, null);
        c.faction = CharacterFaction.Enemy;
        return c;
    }

    [Test]
    public void RoutePathfinding_AStar_MatchesDijkstraCost_AcrossRandomWeightedHexGrids()
    {
        var cleanup = new List<UnityEngine.Object>();
        try
        {
            const int cols = 8;
            const int rows = 8;
            const int penalty = 35;
            var rng = new System.Random(161001);
            var pathfinder = new RoutePathfinding();
            var pathScratch = new List<Tile>(64);
            Character mover = CreateMover("GridMover", cleanup);

            int testedPairs = 0;
            for (int trial = 0; trial < 25; trial++)
            {
                List<List<Tile>> grid = CreateGrid(cols, rows, cleanup);
                for (int c = 0; c < cols; c++)
                {
                    for (int r = 0; r < rows; r++)
                    {
                        double roll = rng.NextDouble();
                        if (roll < 0.22)
                        {
                            grid[c][r].terrainType = TerrainType.Wall;
                        }
                        else if (roll < 0.42)
                        {
                            grid[c][r].SetTrap(new WeightedTestHazard());
                        }
                    }
                }

                Tile start = grid[0][0];
                start.terrainType = TerrainType.Walkable;
                start.ClearTrap();

                Assert.IsTrue(pathfinder.ComputeReachableCosts(start, grid, MoverCapability.None, mover, penalty));

                for (int p = 0; p < 6; p++)
                {
                    int tc = rng.Next(cols);
                    int tr = rng.Next(rows);
                    Tile target = grid[tc][tr];
                    if (target.terrainType != TerrainType.Walkable) continue;

                    bool dijkstraReachable = pathfinder.TryGetReachableNodeInfo(tc, tr, out int dijkstraCost, out int dijkstraSteps);
                    pathfinder.TilePathfindingNonAlloc(start, target, grid, pathScratch, MoverCapability.None, mover, penalty, out int aStarCost);

                    if (!dijkstraReachable)
                    {
                        Assert.AreEqual(int.MaxValue, aStarCost, $"trial={trial}, target=({tc},{tr})는 도달 불가여야 합니다.");
                        Assert.AreEqual(0, pathScratch.Count);
                    }
                    else
                    {
                        Assert.AreEqual(dijkstraCost, aStarCost, $"trial={trial}, target=({tc},{tr})에서 A*와 Dijkstra 비용이 일치해야 합니다.");
                        Assert.AreEqual(dijkstraSteps, pathScratch.Count);

                        // 실제 경로 유효성(연속 육각 인접, 벽 미통과, 비용 합 일치) 검증
                        int manualCost = 0;
                        Vector2Int prev = start.GetCoord();
                        for (int i = 0; i < pathScratch.Count; i++)
                        {
                            Tile stepTile = pathScratch[i];
                            Assert.AreEqual(TerrainType.Walkable, stepTile.terrainType);
                            Vector2Int cur = stepTile.GetCoord();
                            Assert.AreEqual(1, HexMath.Distance(prev.x, prev.y, cur.x, cur.y));
                            manualCost += RoutePathfinding.StepBaseCost + (stepTile.occupyingTrap != null ? penalty : 0);
                            prev = cur;
                        }
                        Assert.AreEqual(dijkstraCost, manualCost);
                        if (pathScratch.Count > 0)
                        {
                            Assert.AreSame(target, pathScratch[pathScratch.Count - 1]);
                        }
                    }

                    // ComputeReachableCosts 이후 TilePathfindingNonAlloc이 캐시를 덮어쓰므로 다음 쌍 전 재계산
                    Assert.IsTrue(pathfinder.ComputeReachableCosts(start, grid, MoverCapability.None, mover, penalty));
                    testedPairs++;
                }
            }

            Assert.Greater(testedPairs, 50);
        }
        finally
        {
            for (int i = cleanup.Count - 1; i >= 0; i--)
            {
                if (cleanup[i] != null) UnityEngine.Object.DestroyImmediate(cleanup[i]);
            }
        }
    }

    [Test]
    public void RoutePathfinding_HeapInvariant_HandlesMultipleCostRelaxationsWithoutCorruption()
    {
        var cleanup = new List<UnityEngine.Object>();
        try
        {
            // (0,1) -> (3,1) 직진은 (1,1), (2,1)에 위험 타일 페널티(100씩)가 있는 고비용 경로.
            // (0,1) -> (0,2) -> (1,2) -> (2,2) -> (3,2) -> (3,1) 우회 경로는 더 저렴함(비용 50 < 230).
            List<List<Tile>> grid = CreateGrid(5, 4, cleanup);
            Character mover = CreateMover("RelaxMover", cleanup);
            grid[1][1].SetTrap(new WeightedTestHazard());
            grid[2][1].SetTrap(new WeightedTestHazard());

            // 1차 상단 행에는 더 높은 중첩 페널티(장판 포함)를 두어 다중 비용 갱신 유도
            grid[1][0].SetTrap(new WeightedTestHazard("TopTrap"));
            grid[1][0].AddOrRefreshZone(new WeightedTestHazard("TopZone"));

            var pathfinder = new RoutePathfinding();
            var aStarPath = new List<Tile>(16);
            var dijkstraPath = new List<Tile>(16);

            pathfinder.TilePathfindingNonAlloc(grid[0][1], grid[3][1], grid, aStarPath, MoverCapability.None, mover, 100, out int aStarCost);
            Assert.IsTrue(pathfinder.ComputeReachableCosts(grid[0][1], grid, MoverCapability.None, mover, 100));
            Assert.IsTrue(pathfinder.TryGetReachableNodeInfo(3, 1, out int dijkstraCost, out int dijkstraSteps));
            pathfinder.RetraceComputedPathNonAlloc(grid[3][1], grid, dijkstraPath);

            Assert.AreEqual(dijkstraCost, aStarCost);
            Assert.AreEqual(dijkstraSteps, aStarPath.Count);
            Assert.AreEqual(dijkstraSteps, dijkstraPath.Count);
            Assert.Less(aStarCost, 100, "다중 비용 갱신 이후에도 위험 타일을 회피하는 최적 경로가 선택되어야 합니다.");
        }
        finally
        {
            for (int i = cleanup.Count - 1; i >= 0; i--)
            {
                if (cleanup[i] != null) UnityEngine.Object.DestroyImmediate(cleanup[i]);
            }
        }
    }

    [Test]
    public void RoutePathfinding_EqualCostDifferentStepPaths_AStarMatchesOptimalCost_AndDijkstraRetraceMatchesMinSteps()
    {
        var cleanup = new List<UnityEngine.Object>();
        try
        {
            // 동비용(140)·상이 스텝(4칸 위험 경유 vs 14칸 무위험 우회) 육각 격자 구성
            const int cols = 8;
            const int rows = 6;
            const int penalty = AIPositionPlanner.DefaultHazardPenaltyCost;

            GameObject mapGo = new GameObject("EqualCostTestMap");
            cleanup.Add(mapGo);
            GameMap gameMap = mapGo.AddComponent<GameMap>();
            gameMap.mapColumn = cols;
            gameMap.mapRow = rows;

            List<List<Tile>> grid = CreateGrid(cols, rows, cleanup);
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    grid[c][r].ownerMap = gameMap;
                    grid[c][r].terrainType = TerrainType.Wall;
                }
            }

            FieldInfo tileMapField = typeof(GameMap).GetField("tileMap", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(tileMapField);
            tileMapField.SetValue(gameMap, grid);

            Tile OpenAxial(int q, int r)
            {
                Vector2Int oddR = HexMath.AxialToOddR(q, r);
                Tile tile = grid[oddR.x][oddR.y];
                tile.terrainType = TerrainType.Walkable;
                return tile;
            }

            // Start(0,4) -> Target(3,4)
            Tile start = OpenAxial(0, 4);
            Tile target = OpenAxial(3, 4);
            Tile playerTile = OpenAxial(4, 4);

            // Path A (4스텝, A1에 페널티 100 -> 총 비용 40 + 100 = 140)
            Tile a1 = OpenAxial(0, 5);
            OpenAxial(1, 5);
            OpenAxial(2, 5);
            a1.SetTrap(new WeightedTestHazard("EqualCostHazard"));

            // Path B (14스텝 무위험 우회 -> 총 비용 14 * 10 = 140)
            OpenAxial(0, 3);
            OpenAxial(0, 2);
            OpenAxial(0, 1);
            OpenAxial(1, 0);
            OpenAxial(2, 0);
            OpenAxial(3, 0);
            OpenAxial(4, 0);
            OpenAxial(5, 0);
            OpenAxial(6, 0);
            OpenAxial(6, 1);
            OpenAxial(5, 2);
            OpenAxial(4, 2);
            OpenAxial(3, 3);

            Character enemy = CreateMover("EqualCostEnemy", cleanup);
            enemy.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, moveStaminaCost = 4 });
            enemy.characterMove.SetCurrentTile(start);
            start.occupyingCharacter = enemy;

            Character player = CreateMover("EqualCostPlayer", cleanup);
            player.faction = CharacterFaction.Player;
            player.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, moveStaminaCost = 4 });
            player.characterMove.SetCurrentTile(playerTile);
            playerTile.occupyingCharacter = player;

            var pathfinder = new RoutePathfinding();
            var aStarPath = new List<Tile>(16);
            var dijkstraPath = new List<Tile>(16);

            // 1. A* 최소 비용(gCost == 140) 일치 검증
            pathfinder.TilePathfindingNonAlloc(start, target, grid, aStarPath, MoverCapability.None, enemy, penalty, out int aStarCost);
            Assert.AreEqual(140, aStarCost, "동비용·상이 스텝 경로에서도 A*는 최적 총 비용(140)을 보장해야 합니다.");
            Assert.AreEqual(14, aStarPath.Count, "HCost 타이브레이크로 A*가 14스텝 동비용 경로를 선택하는 경계 조건이어야 합니다.");

            // 2. Dijkstra + RetraceComputedPathNonAlloc 최소 스텝(4스텝) 일치 검증
            Assert.IsTrue(pathfinder.ComputeReachableCosts(start, grid, MoverCapability.None, enemy, penalty));
            Vector2Int targetCoord = target.GetCoord();
            Assert.IsTrue(pathfinder.TryGetReachableNodeInfo(targetCoord.x, targetCoord.y, out int dijkstraCost, out int dijkstraSteps));
            Assert.AreEqual(aStarCost, dijkstraCost, "A*와 Dijkstra의 최적 비용이 일치해야 합니다.");
            Assert.AreEqual(4, dijkstraSteps, "Dijkstra는 동비용 경로 중 최소 스텝(4스텝)을 선택해야 합니다.");

            pathfinder.RetraceComputedPathNonAlloc(target, grid, dijkstraPath);
            Assert.AreEqual(dijkstraSteps, dijkstraPath.Count, "RetraceComputedPathNonAlloc은 최소 스텝 경로를 그대로 복원해야 합니다.");
            Assert.AreSame(a1, dijkstraPath[0]);
            Assert.AreSame(target, dijkstraPath[dijkstraPath.Count - 1]);

            // 3. TryRetraceComputedPathNonAlloc 1회 소비(consumeCache: true) 검증
            var cachedPath = new List<Tile>(16);
            Assert.IsTrue(pathfinder.TryRetraceComputedPathNonAlloc(start, target, grid, cachedPath, MoverCapability.None, enemy, penalty, consumeCache: true));
            Assert.AreEqual(4, cachedPath.Count);
            Assert.IsFalse(pathfinder.TryRetraceComputedPathNonAlloc(start, target, grid, cachedPath, MoverCapability.None, enemy, penalty, consumeCache: false));

            // 4. AIPositionPlanner.PlanOptimalPosition 직후 GetClampedMoveTarget이 Dijkstra 캐시를 재사용해 4스텝 내 목적지 도달
            Card meleeCard = new Card(new CardData
            {
                cardName = "EqualCostMelee",
                cardType = "Attack",
                targetType = "SingleEnemy",
                targetMinDistance = 1,
                targetMaxDistance = 1
            }, enemy, null, -21);

            Tile optimal = AIPositionPlanner.PlanOptimalPosition(enemy, player, meleeCard, gameMap);
            Assert.AreSame(target, optimal);

            Tile clamped = AIPositionPlanner.GetClampedMoveTarget(enemy, optimal, gameMap, moveStepBudgetOverride: 4);
            Assert.AreSame(target, clamped, "PlanOptimalPosition 직후 GetClampedMoveTarget은 Dijkstra 최소 스텝(4칸) 캐시를 활용해 목적지에 도달해야 합니다.");
        }
        finally
        {
            for (int i = cleanup.Count - 1; i >= 0; i--)
            {
                if (cleanup[i] != null) UnityEngine.Object.DestroyImmediate(cleanup[i]);
            }
        }
    }
}
