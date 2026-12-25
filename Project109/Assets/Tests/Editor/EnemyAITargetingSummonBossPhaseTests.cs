using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [98] [P1-04] 적 AI 공용 AoE/방향/아군 타깃 수집, 도발 우선 타깃팅, 위험 타일 A* 회피/돌파,
/// 소환수 hasATBTurn/isTaunt 및 플레이어 본체 사망 즉시 패배, 보스 50% 페이즈 전환(폭딜 스킵·Intent 재설정) 검증 테스트입니다.
/// </summary>
[TestFixture]
public class EnemyAITargetingSummonBossPhaseTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private GameMap _prevCurrentMap;
    private RunManager _prevRunManager;

    [SetUp]
    public void SetUp()
    {
        _prevCurrentMap = GameMap.current;
        _prevRunManager = RunManager.instance;
    }

    [TearDown]
    public void TearDown()
    {
        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: true);
        }

        SetStaticProperty(typeof(GameMap), "current", _prevCurrentMap);
        SetStaticProperty(typeof(RunManager), "instance", _prevRunManager);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private static void SetStaticProperty(System.Type type, string propName, object value)
    {
        PropertyInfo prop = type.GetProperty(propName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value);
            return;
        }

        FieldInfo backing = type.GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backing != null)
        {
            backing.SetValue(null, value);
        }
    }

    private static void SetInstanceProperty(object target, string propName, object value)
    {
        System.Type type = target.GetType();
        PropertyInfo prop = type.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(target, value);
            return;
        }

        FieldInfo backing = type.GetField($"<{propName}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        if (backing != null)
        {
            backing.SetValue(target, value);
        }
    }

    private Character CreateCharacter(string name, CharacterFaction faction, float maxHp = 100f, float maxStamina = 100f, float regen = 25f)
    {
        GameObject go = Track(new GameObject(name));
        Character c = go.AddComponent<Character>();
        MethodInfo awake = typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        if (awake != null) awake.Invoke(c, null);

        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = maxStamina,
            staminaRegenPerSecond = regen,
            moveRange = 4
        });
        return c;
    }

    private GameMap CreateHexMap(int cols, int rows)
    {
        GameObject mapGo = Track(new GameObject("TestHexMap98"));
        GameMap map = mapGo.AddComponent<GameMap>();
        map.mapColumn = cols;
        map.mapRow = rows;

        List<List<Tile>> tileMap = new List<List<Tile>>(cols);
        for (int c = 0; c < cols; c++)
        {
            List<Tile> colList = new List<Tile>(rows);
            for (int r = 0; r < rows; r++)
            {
                GameObject tileGo = Track(new GameObject($"Tile_{c}_{r}"));
                tileGo.transform.SetParent(mapGo.transform);
                tileGo.transform.position = HexMath.CellToWorld(c, r, Vector3.zero, 1f);
                Tile tile = tileGo.AddComponent<Tile>();
                tile.ownerMap = map;
                tile.SetCoord(c, r);
                tile.terrainType = TerrainType.Walkable;
                colList.Add(tile);
            }
            tileMap.Add(colList);
        }

        FieldInfo tileMapField = typeof(GameMap).GetField("tileMap", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(tileMapField);
        tileMapField.SetValue(map, tileMap);
        SetStaticProperty(typeof(GameMap), "current", map);
        return map;
    }

    private static void PlaceOnTile(Character character, Tile tile)
    {
        character.transform.position = tile.transform.position;
        character.characterMove.SetCurrentTile(tile);
        tile.occupyingCharacter = character;
    }

    private class DummyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public int TurnCount { get; private set; }
        public DummyController(Character c) => controlledCharacter = c;
        public void OnTurnStart() => TurnCount++;
        public void OnTurnEnd() { }
    }

    private class TestHazard : ITileHazard
    {
        public string HazardId { get; }
        public Tile OccupiedTile { get; private set; }
        public bool IsActive { get; private set; } = true;
        public Character Owner { get; }
        public HazardTargetFaction TargetFaction { get; }

        public TestHazard(string id, Character owner, HazardTargetFaction targetFaction)
        {
            HazardId = id;
            Owner = owner;
            TargetFaction = targetFaction;
        }

        public bool CanAffect(Character unit)
        {
            if (!IsActive || unit == null || unit.isDead) return false;
            if (TargetFaction == HazardTargetFaction.All) return true;
            return Owner == null || Owner.IsHostileTo(unit);
        }

        public void InitializeOnTile(Tile tile) => OccupiedTile = tile;
        public void OnUnitEnter(Character unit) { }
        public void OnUnitExit(Character unit) { }
        public bool TryRefresh(ITileHazard incoming) => false;
        public void Disarm() => IsActive = false;
        public void Rearm() => IsActive = true;
    }

    [Test]
    public void BattleManager_PlayerBodyDeath_ImmediatelyLosesBattle_EvenIfAllySummonSurvives()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxHp: 50f);
        Character summonChar = CreateCharacter("SandDecoy", CharacterFaction.Ally, maxHp: 40f);
        summonChar.hasATBTurn = false;
        summonChar.isTaunt = true;
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxHp: 50f);

        BattleManager bm = new BattleManager();
        bool lostCalled = false;
        bm.OnBattleLost += () => lostCalled = true;

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(playerChar), new DummyController(summonChar) },
            new List<ICharacterController> { new DummyController(enemyChar) });
        bm.StartCombat();

        // 플레이어 본체 사망 (아군 소환수는 생존 상태)
        playerChar.TakeDamage(new DamageInfo(enemyChar, playerChar, 999f, DamageFlag.HPLoss));

        Assert.IsTrue(playerChar.isDead);
        Assert.IsFalse(summonChar.isDead, "아군 소환수는 아직 살아있어야 합니다.");
        Assert.IsTrue(lostCalled, "아군 소환수가 살아있더라도 플레이어 본체 사망 시 즉시 패배해야 합니다.");
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);

        bm.ClearBattle();
    }

    [Test]
    public void BattleManagerAndTimeline_ExcludesSummonWithHasATBTurnFalse()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f, regen: 10f);
        Character decoySummon = CreateCharacter("DecoyNoATB", CharacterFaction.Ally, maxStamina: 100f, regen: 50f);
        decoySummon.hasATBTurn = false;
        Character allyWithATB = CreateCharacter("AllyWithATB", CharacterFaction.Ally, maxStamina: 100f, regen: 20f);
        allyWithATB.hasATBTurn = true;
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f, regen: 15f);

        var decoyCtrl = new DummyController(decoySummon);
        var allyCtrl = new DummyController(allyWithATB);
        var playerCtrl = new DummyController(playerChar);
        var enemyCtrl = new DummyController(enemyChar);

        BattleManager bm = new BattleManager();
        bm.InitBattle(
            new List<ICharacterController> { playerCtrl, decoyCtrl, allyCtrl },
            new List<ICharacterController> { enemyCtrl });
        bm.StartCombat();

        // 타임라인 예측에서 hasATBTurn == false 소환수는 제외되고, hasATBTurn == true 소환수는 포함되어야 함
        List<TimelineEntry> entries = new List<TimelineEntry>();
        bm.PredictTimeline(entries);
        Assert.AreEqual(3, entries.Count, "hasATBTurn=false 소환수는 타임라인 슬롯을 점유하면 안 됩니다.");
        Assert.IsFalse(entries.Exists(e => ReferenceEquals(e.character, decoySummon)));
        Assert.IsTrue(entries.Exists(e => ReferenceEquals(e.character, allyWithATB)));

        // 3초 틱 진행: decoySummon은 스태미나 0 유지, allyWithATB(regen 20)는 충전 진행
        bm.Update(3.0f);
        Assert.AreEqual(0f, decoySummon.curStamina, 0.001f, "hasATBTurn=false 소환수는 ATB 스태미나를 충전하면 안 됩니다.");
        Assert.Greater(allyWithATB.curStamina, 0f);
        Assert.AreEqual(0, decoyCtrl.TurnCount);

        bm.ClearBattle();
    }

    [Test]
    public void NPCUnitController_PrioritizesTauntTarget_AndUsesCommonAoEAndAllyCollectors()
    {
        GameMap map = CreateHexMap(7, 7);
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player);
        Character tauntSummon = CreateCharacter("TauntDecoy", CharacterFaction.Ally);
        tauntSummon.isTaunt = true;
        Character enemyChar = CreateCharacter("EnemyBoss", CharacterFaction.Enemy);
        Character enemyAlly = CreateCharacter("EnemyMinion", CharacterFaction.Enemy);

        // enemyChar(3,2) 기준: playerChar(2,2)는 거리 1, tauntSummon(1,2)는 거리 2
        PlaceOnTile(enemyChar, map.GetTile(3, 2));
        enemyChar.characterMove.SetFacingDirection(LookDirection.East, true);
        PlaceOnTile(playerChar, map.GetTile(2, 2));
        PlaceOnTile(tauntSummon, map.GetTile(1, 2));
        PlaceOnTile(enemyAlly, map.GetTile(4, 2));

        NPCUnitController npc = new NPCUnitController(enemyChar, new NPCUnitData { unitId = "EnemyBoss" });

        // 1. 도발 우선 타깃팅 검증 (더 먼 tauntSummon을 최우선 선택)
        Character priorityHostile = npc.FindPriorityHostile();
        Assert.AreSame(tauntSummon, priorityHostile, "도발(isTaunt) 보유 적대 유닛이 더 멀어도 최우선 타깃으로 선택되어야 합니다.");

        // 2. Directional 관통 직선 공용 수집 (초기 East 시선이지만 West 타깃 방향으로 선회전 후 두 적대 유닛 모두 수집)
        Card directionalCard = new Card(new CardData
        {
            cardName = "EnemyLine",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 2,
            isPiercing = true,
            additionalEffectAreaList = new List<EffectArea>
            {
                new EffectArea { areaType = "DirectionalLine", distance = 2, isPiercing = true }
            }
        }, enemyChar, null, -1);

        List<Character> dirTargets = npc.CollectTargetsForCard(directionalCard, priorityHostile, map.GetTile(3, 2), map, out _);
        Assert.AreEqual(LookDirection.West, enemyChar.characterMove.facingDirection);
        Assert.AreEqual(2, dirTargets.Count);
        CollectionAssert.Contains(dirTargets, playerChar);
        CollectionAssert.Contains(dirTargets, tauntSummon);

        // 3. AllAllies 공용 수집 (적 팀 전체 = enemyChar + enemyAlly)
        Card rallyCard = new Card(new CardData { cardName = "EnemyRally", targetType = "AllAllies" }, enemyChar, null, -2);
        List<Character> allyTargets = npc.CollectTargetsForCard(rallyCard, priorityHostile, map.GetTile(3, 2), map, out _);
        Assert.AreEqual(2, allyTargets.Count);
        CollectionAssert.Contains(allyTargets, enemyChar);
        CollectionAssert.Contains(allyTargets, enemyAlly);
        CollectionAssert.DoesNotContain(allyTargets, playerChar);

        npc.Dispose();
    }

    [Test]
    public void AIPositionPlannerAndPathfinding_AvoidsHarmfulHazards_AndCrossesWhenOnlyPath()
    {
        GameMap map = CreateHexMap(5, 3);
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy);

        // Enemy(0,1) -> Player(3,1). 직진 경로(1,1),(2,1) 중 (1,1)에 플레이어 소속 적대 함정 설치
        PlaceOnTile(enemyChar, map.GetTile(0, 1));
        PlaceOnTile(playerChar, map.GetTile(3, 1));

        Tile trapTile = map.GetTile(1, 1);
        trapTile.SetTrap(new TestHazard("PlayerTrap", playerChar, HazardTargetFaction.HostileOnly));

        List<Tile> detourPath = RoutePathfinding.Shared.TilePathfinding(
            map.GetTile(0, 1),
            map.GetTile(2, 1),
            map.GetTileMap(),
            MoverCapability.None,
            enemyChar,
            AIPositionPlanner.DefaultHazardPenaltyCost);

        Assert.Greater(detourPath.Count, 0);
        CollectionAssert.DoesNotContain(detourPath, trapTile, "우회 가능한 안전 경로가 있으면 적대 함정 타일을 회피해야 합니다.");

        // 반대로 적 자신이 설치한 HostileOnly 함정은 적에게 무해하므로 페널티 없이 직진 통과해야 함
        trapTile.ClearTrap();
        trapTile.SetTrap(new TestHazard("EnemyOwnTrap", enemyChar, HazardTargetFaction.HostileOnly));

        List<Tile> ownTrapPath = RoutePathfinding.Shared.TilePathfinding(
            map.GetTile(0, 1),
            map.GetTile(2, 1),
            map.GetTileMap(),
            MoverCapability.None,
            enemyChar,
            AIPositionPlanner.DefaultHazardPenaltyCost);

        Assert.AreEqual(2, ownTrapPath.Count);
        CollectionAssert.Contains(ownTrapPath, trapTile, "자신에게 발동하지 않는 아군 함정은 우회 없이 통과해야 합니다.");

        // 유일 경로 돌파 검증: 1행 맵(row=1)에서 (1,1)을 벽으로 막지 않고 모든 우회 행(0, 2)을 벽으로 차단하면 함정을 돌파해야 함
        trapTile.ClearTrap();
        trapTile.SetTrap(new TestHazard("EnvTrap", null, HazardTargetFaction.All));
        for (int c = 0; c < 5; c++)
        {
            map.GetTile(c, 0).terrainType = TerrainType.Wall;
            map.GetTile(c, 2).terrainType = TerrainType.Wall;
        }

        List<Tile> forcedPath = RoutePathfinding.Shared.TilePathfinding(
            map.GetTile(0, 1),
            map.GetTile(2, 1),
            map.GetTileMap(),
            MoverCapability.None,
            enemyChar,
            AIPositionPlanner.DefaultHazardPenaltyCost);

        Assert.AreEqual(2, forcedPath.Count, "유일 경로일 때는 위험 타일을 돌파해서라도 경로를 찾아야 합니다.");
        CollectionAssert.Contains(forcedPath, trapTile);
    }

    [Test]
    public void NPCUnitController_BossPhaseTransition_RunsPostBarrierAndResetsIntent_OrSkipsOnBurstKill()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxHp: 100f);
        Character bossChar = CreateCharacter("GoldenGeneral", CharacterFaction.Enemy, maxHp: 100f);

        GameObject runGo = Track(new GameObject("RunManagerBoss"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        BattleManager bm = new BattleManager();
        SetInstanceProperty(runManager, "battleManager", bm);
        SetStaticProperty(typeof(RunManager), "instance", runManager);

        Dictionary<string, CardData> cardDb = new Dictionary<string, CardData>
        {
            ["Phase1_Charge"] = new CardData { cardName = "Phase1_Charge", cardType = "Attack", targetType = "Self", baseValues = new Dictionary<string, float> { ["damage"] = 18f } },
            ["Phase2_Storm"] = new CardData { cardName = "Phase2_Storm", cardType = "Attack", targetType = "Self", baseValues = new Dictionary<string, float> { ["damage"] = 25f } }
        };

        NPCUnitController bossCtrl = new NPCUnitController(
            bossChar,
            new NPCUnitData { unitId = "GoldenGeneral", isBoss = true, phase2HealthRatioThreshold = 0.5f },
            id => cardDb.TryGetValue(id, out CardData d) ? d : null);
        bossCtrl.SetPhaseCardSelector(phase => phase >= 2 ? "Phase2_Storm" : "Phase1_Charge");

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(playerChar) },
            new List<ICharacterController> { bossCtrl });
        bm.StartCombat();

        Assert.AreEqual(1, bossCtrl.CurrentPhase);
        Assert.AreEqual("Phase1_Charge", bossCtrl.CurrentIntent.cardId);

        // 1. 정산 배리어 내부에서 HP 40(40%)까지 피해 -> 배리어 안에서는 대기, 배리어 종료 직후 2페이즈 전환 + Intent 즉시 재설정
        bm.BeginResolutionScope();
        bossChar.TakeDamage(new DamageInfo(playerChar, bossChar, 60f, DamageFlag.HPLoss));
        Assert.AreEqual(40f, bossChar.curHealth, 0.001f, "HP 50% 강제 컷 없이 실제 피해가 그대로 적용되어야 합니다.");
        Assert.AreEqual(1, bossCtrl.CurrentPhase, "정산 배리어 활성 중에는 페이즈 전환이 지연되어야 합니다.");
        bm.EndResolutionScope();

        Assert.AreEqual(2, bossCtrl.CurrentPhase, "정산 배리어 종료 직후 2페이즈로 전환되어야 합니다.");
        Assert.AreEqual("Phase2_Storm", bossCtrl.CurrentIntent.cardId, "2페이즈 전환 직후 고정 Intent가 2페이즈 패턴으로 즉시 재설정되어야 합니다.");

        bm.ClearBattle();

        // 2. 폭딜 스킵 처치 검증: HP 100% -> 1회 폭딜 120 피해로 즉시 처치 시 2페이즈를 스킵하고 승리
        Character player2 = CreateCharacter("Player2", CharacterFaction.Player, maxHp: 100f);
        Character boss2 = CreateCharacter("GoldenGeneral2", CharacterFaction.Enemy, maxHp: 100f);
        NPCUnitController bossCtrl2 = new NPCUnitController(
            boss2,
            new NPCUnitData { unitId = "GoldenGeneral2", isBoss = true, phase2HealthRatioThreshold = 0.5f },
            id => cardDb.TryGetValue(id, out CardData d) ? d : null);
        bossCtrl2.SetPhaseCardSelector(phase => phase >= 2 ? "Phase2_Storm" : "Phase1_Charge");

        bool won = false;
        bm.OnBattleWon += () => won = true;
        bm.InitBattle(
            new List<ICharacterController> { new DummyController(player2) },
            new List<ICharacterController> { bossCtrl2 });
        bm.StartCombat();

        bm.BeginResolutionScope();
        boss2.TakeDamage(new DamageInfo(player2, boss2, 120f, DamageFlag.HPLoss));
        bm.EndResolutionScope();

        Assert.IsTrue(boss2.isDead);
        Assert.IsTrue(won, "폭딜 처치 시 50% 컷 없이 즉시 전투 승리해야 합니다.");
        Assert.AreEqual(1, bossCtrl2.CurrentPhase, "폭딜 처치 시 2페이즈 전환을 스킵해야 합니다.");

        bm.ClearBattle();
    }

    [Test]
    public void AIPositionPlanner_WhenAllInRangeTilesBlocked_ApproachesClosestReachableTileInsteadOfStuck()
    {
        GameMap map = CreateHexMap(7, 5);
        Character enemyChar = CreateCharacter("EnemyStuck", CharacterFaction.Enemy);
        Character playerChar = CreateCharacter("PlayerWalled", CharacterFaction.Player);

        PlaceOnTile(enemyChar, map.GetTile(0, 2));
        PlaceOnTile(playerChar, map.GetTile(5, 2));

        // 플레이어 (5,2) 주변 사거리 1인 모든 육각 인접 타일을 벽으로 봉쇄 -> 사거리 1 타일 도달 불가
        for (int i = 0; i < HexMath.DirectionCount; i++)
        {
            HexMath.GetOddRNeighbor(5, 2, i, out int nx, out int ny);
            Tile neighbor = map.GetTile(nx, ny);
            if (neighbor != null)
            {
                neighbor.terrainType = TerrainType.Wall;
            }
        }

        Card meleeCard = new Card(new CardData
        {
            cardName = "TestMelee1",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 1
        }, enemyChar, null, -10);

        Tile optimal = AIPositionPlanner.PlanOptimalPosition(enemyChar, playerChar, meleeCard, map);
        Assert.IsNotNull(optimal);
        Assert.AreNotEqual(map.GetTile(0, 2), optimal, "사거리 타일이 막혀 있어도 제자리에 굳지 않고 도달 가능한 최근접 타일로 접근해야 합니다.");

        int startDist = Tile.GetDistance(map.GetTile(0, 2), map.GetTile(5, 2));
        int destDist = Tile.GetDistance(optimal, map.GetTile(5, 2));
        Assert.Less(destDist, startDist, "접근 폴백 타일은 시작 타일보다 목표에 더 가까워야 합니다.");
        Assert.AreEqual(2, destDist, "사거리 1이 모두 벽이면 도달 가능한 최근접 거리는 2여야 합니다.");

        Tile clamped = AIPositionPlanner.GetClampedMoveTarget(enemyChar, optimal, map, enemyChar.curMoveRange);
        Assert.IsNotNull(clamped);
        Assert.AreNotEqual(map.GetTile(0, 2), clamped, "이동력 예산 내에서 실제로 전진해야 합니다.");
        Assert.Less(Tile.GetDistance(clamped, map.GetTile(5, 2)), startDist);
    }

    [Test]
    public void AIPositionPlanner_SingleDijkstra_ChoosesDetourAroundHazardOverShorterHazardousPath()
    {
        GameMap map = CreateHexMap(5, 3);
        Character enemyChar = CreateCharacter("EnemyDetour", CharacterFaction.Enemy);
        Character playerChar = CreateCharacter("PlayerTarget", CharacterFaction.Player);

        PlaceOnTile(enemyChar, map.GetTile(0, 1));
        PlaceOnTile(playerChar, map.GetTile(4, 1));

        // Enemy(0,1) -> Player(4,1), 사거리 1.
        // 직선 (1,1), (2,1)에 함정 설치: (3,1)은 함정을 2번 밟는 경로가 최단이지만, 우회 경로(0,0->1,0->2,0->3,0->3,1 등)가 비용상 더 저렴함
        map.GetTile(1, 1).SetTrap(new TestHazard("HazardA", playerChar, HazardTargetFaction.HostileOnly));
        map.GetTile(2, 1).SetTrap(new TestHazard("HazardB", playerChar, HazardTargetFaction.HostileOnly));
        map.GetTile(3, 1).SetTrap(new TestHazard("HazardC", playerChar, HazardTargetFaction.HostileOnly));

        Card meleeCard = new Card(new CardData
        {
            cardName = "TestMeleeDetour",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 1
        }, enemyChar, null, -11);

        Tile optimal = AIPositionPlanner.PlanOptimalPosition(enemyChar, playerChar, meleeCard, map);
        Assert.IsNotNull(optimal);
        Assert.AreEqual(1, Tile.GetDistance(optimal, map.GetTile(4, 1)), "사거리 1을 만족하는 타일이어야 합니다.");
        Assert.IsNull(optimal.occupyingTrap, "단일 Dijkstra는 위험 타일(3,1) 대신 안전한 사거리 1 타일을 우선 선택해야 합니다.");
    }
}
