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
            moveStaminaCost = 4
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

        enemyChar.curStamina = enemyChar.curCharacterStat.maxStamina;
        Tile clamped = AIPositionPlanner.GetClampedMoveTarget(enemyChar, optimal, map, enemyChar.GetAffordableMoveTiles());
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

    [Test]
    public void GameMap_ProjectileLineOfSight_PassesThroughFriendlies_BlocksWallDestructibleAndHostiles()
    {
        GameMap map = CreateHexMap(7, 5);
        Character player = CreateCharacter("Player", CharacterFaction.Player);
        Character summon = CreateCharacter("AllySummon", CharacterFaction.Ally);
        Character enemyShooter = CreateCharacter("EnemyShooter", CharacterFaction.Enemy);
        Character enemyAlly = CreateCharacter("EnemyAlly", CharacterFaction.Enemy);
        Character enemyTarget = CreateCharacter("EnemyTarget", CharacterFaction.Enemy);

        // 일직선 배치 (even row=2): (1,2) -> (2,2) -> (3,2)
        PlaceOnTile(enemyShooter, map.GetTile(1, 2));
        PlaceOnTile(enemyAlly, map.GetTile(2, 2));
        PlaceOnTile(player, map.GetTile(3, 2));

        CardData directRangedData = new CardData
        {
            cardName = "TestDirectRanged",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 2,
            targetMaxDistance = 3,
            isPiercing = false,
            ignoreObstacles = false
        };
        Card enemyRangedCard = new Card(directRangedData, enemyShooter, null, -20);

        // 1. 적 시전자 -> 중간 적 아군 관통 -> 플레이어 명중 가능
        Assert.IsFalse(map.IsTileBlockingProjectile(map.GetTile(2, 2), CharacterFaction.Enemy), "시전자와 같은 진영(Enemy) 유닛은 사선을 차단하면 안 됩니다.");
        Assert.IsTrue(map.IsTileBlockingProjectile(map.GetTile(2, 2), CharacterFaction.Player), "적대 진영(Enemy vs Player) 유닛은 사선을 차단해야 합니다.");
        Assert.IsTrue(map.HasDirectLineOfSight(new Vector2Int(1, 2), new Vector2Int(3, 2), CharacterFaction.Enemy));
        Assert.IsTrue(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), enemyRangedCard, enemyShooter));

        // 2. 플레이어 시전자 -> 중간 아군 소환수 관통 -> 적 명중 및 TargetingStrategies 정합성 확인
        map.GetTile(1, 2).occupyingCharacter = null;
        map.GetTile(2, 2).occupyingCharacter = null;
        map.GetTile(3, 2).occupyingCharacter = null;
        PlaceOnTile(player, map.GetTile(1, 2));
        PlaceOnTile(summon, map.GetTile(2, 2));
        PlaceOnTile(enemyTarget, map.GetTile(3, 2));
        player.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        Card playerRangedCard = new Card(directRangedData, player, null, -21);
        Assert.IsFalse(map.IsTileBlockingProjectile(map.GetTile(2, 2), CharacterFaction.Player), "플레이어 시선에서 아군 소환수(Ally)는 관통되어야 합니다.");
        Assert.IsTrue(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player));

        using Player pModel = new Player(player);
        PlayerBattleController pbc = new PlayerBattleController(pModel);
        ITargetingStrategy singleStrategy = pbc.GetTargetingStrategy(CardTypes.TargetType.SingleEnemy);
        bool singleHit = singleStrategy.TryCollectTargetsOnTileClicked(pbc, playerRangedCard, map.GetTile(3, 2), out List<Character> singleTargets, out _);
        Assert.IsTrue(singleHit);
        CollectionAssert.Contains(singleTargets, enemyTarget, "SingleEnemy 타깃팅은 아군 소환수를 관통해 뒤쪽 적을 수집해야 합니다.");

        Card playerDirCard = new Card(new CardData
        {
            cardName = "TestDirectLine",
            cardType = "Attack",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 3,
            isPiercing = false,
            ignoreObstacles = false,
            additionalEffectAreaList = new List<EffectArea>
            {
                new EffectArea { areaType = "DirectionalLine", distance = 3, width = 1 }
            }
        }, player, null, -22);
        ITargetingStrategy dirStrategy = pbc.GetTargetingStrategy(CardTypes.TargetType.Directional);
        List<Character> dirTargets = dirStrategy.CollectImmediateTargets(pbc, playerDirCard, new Vector2Int(1, 2));
        CollectionAssert.Contains(dirTargets, enemyTarget, "Directional 비관통 직선도 아군 소환수를 관통해 뒤쪽 적을 수집해야 합니다.");

        // 3. 중간 적대 유닛 차단 확인 (Player -> EnemyAlly(2,2) -> EnemyTarget(3,2))
        map.GetTile(2, 2).occupyingCharacter = null;
        PlaceOnTile(enemyAlly, map.GetTile(2, 2));
        Assert.IsFalse(map.HasDirectLineOfSight(new Vector2Int(1, 2), new Vector2Int(3, 2), CharacterFaction.Player));
        Assert.IsFalse(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player));

        // 4. Wall / Obstacle / DestructibleObject 차단 및 곡사/관통 예외 검증
        map.GetTile(2, 2).occupyingCharacter = null;
        map.GetTile(2, 2).terrainType = TerrainType.Wall;
        Assert.IsFalse(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player));

        Card arcCard = new Card(new CardData
        {
            cardName = "TestArc",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 2,
            targetMaxDistance = 3,
            ignoreObstacles = true
        }, player, null, -23);
        Card pierceCard = new Card(new CardData
        {
            cardName = "TestPierce",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 2,
            targetMaxDistance = 3,
            isPiercing = true
        }, player, null, -24);
        Assert.IsTrue(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), arcCard, player), "곡사 카드는 벽 너머 사거리만으로 명중 가능해야 합니다.");
        Assert.IsTrue(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), pierceCard, player), "관통 카드는 벽 너머 사거리만으로 명중 가능해야 합니다.");

        map.GetTile(2, 2).terrainType = TerrainType.Obstacle;
        Assert.IsFalse(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player));

        map.GetTile(2, 2).terrainType = TerrainType.Walkable;
        GameObject destGo = Track(new GameObject("DestructibleBlocker"));
        DestructibleObject dest = destGo.AddComponent<DestructibleObject>();
        dest.Initialize(10f);
        dest.BindToTile(map.GetTile(2, 2));
        Assert.IsFalse(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player), "생존 파괴 가능 오브젝트는 직사 사선을 차단해야 합니다.");
        dest.TakeDamage(new DamageInfo(player, null, 999f, DamageFlag.Normal));
        Assert.IsTrue(dest.isDead);
        Assert.IsTrue(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), playerRangedCard, player), "파괴된 오브젝트 타일은 사선을 차단하지 않아야 합니다.");
    }

    [Test]
    public void AIPositionPlannerAndIntent_RangedDirectAttack_DetoursAroundObstacle_AndMatchesExecution()
    {
        GameMap map = CreateHexMap(7, 5);
        Character shooter = CreateCharacter("RangedShooter", CharacterFaction.Enemy, maxHp: 50f, maxStamina: 60f, regen: 20f);
        shooter.InitializeStat(new CharacterStat { maxHealth = 50f, maxStamina = 60f, staminaRegenPerSecond = 20f, moveStaminaCost = 7 });
        shooter.curStamina = 60f;
        Character player = CreateCharacter("PlayerTarget", CharacterFaction.Player, maxHp: 100f);

        PlaceOnTile(shooter, map.GetTile(1, 2));
        PlaceOnTile(player, map.GetTile(3, 2));
        // 직사 사선(1,2 -> 2,2 -> 3,2) 중앙을 장애물로 차단
        map.GetTile(2, 2).terrainType = TerrainType.Obstacle;

        CardData directCard = new CardData
        {
            cardName = "TestBoneJavelin",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 2,
            targetMaxDistance = 3,
            stamina = 45,
            baseValues = new Dictionary<string, float> { ["damage"] = 8f }
        };
        Card card = new Card(directCard, shooter, null, -30);

        // 1. 사거리(2) 안이라도 직사 사선이 막혀 있으면 정지하지 않고 사선 확보 타일로 우회 이동
        Assert.IsFalse(map.CanCardHitTargetFromTile(map.GetTile(1, 2), map.GetTile(3, 2), card, shooter));
        Tile optimal = AIPositionPlanner.PlanOptimalPosition(shooter, player, card, map);
        Assert.IsNotNull(optimal);
        Assert.AreNotEqual(map.GetTile(1, 2), optimal, "사거리 내라도 직사 사선이 막혀 있으면 우회 타일을 선택해야 합니다.");
        Assert.IsTrue(map.CanCardHitTargetFromTile(optimal, map.GetTile(3, 2), card, shooter), "선정된 우회 타일은 사거리와 사선을 모두 만족해야 합니다.");

        // 2. NPCUnitController Intent 일치 검증: 이동력 충분 시 AttackMove 예고
        GameObject runGo = Track(new GameObject("RunManagerLoS"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        BattleManager bm = new BattleManager();
        SetInstanceProperty(runManager, "battleManager", bm);
        SetStaticProperty(typeof(RunManager), "instance", runManager);

        NPCUnitController shooterCtrl = new NPCUnitController(
            shooter,
            new NPCUnitData { unitId = "RangedShooter", monsterType = "Minion", characterStat = shooter.curCharacterStat },
            id => id == directCard.cardName ? directCard : null);
        shooterCtrl.SetPhaseCardSelector(_ => directCard.cardName);

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(player) },
            new List<ICharacterController> { shooterCtrl });
        bm.StartCombat();
        shooterCtrl.EvaluateNextIntent();

        Assert.AreEqual(EnemyIntentType.AttackMove, shooter.CurrentIntent.intentType, "우회 이동으로 사선 확보가 가능하면 AttackMove를 예고해야 합니다.");
        Assert.IsTrue(shooter.CurrentIntent.requiresMove);
        Assert.IsTrue(shooter.CurrentIntent.canReachTarget);

        // 3. 이동 비용 과다(가용 이동 0칸)로 사선 확보 불가 시 Stunned 예고 및 0타깃 헛시전 차단
        shooter.curCharacterStat.moveStaminaCost = 100;
        shooterCtrl.RefreshIntentState();
        Assert.AreEqual(EnemyIntentType.Stunned, shooter.CurrentIntent.intentType, "이동 불가+사선 차단 시 Attack 예고 대신 Stunned여야 합니다.");
        Assert.IsFalse(shooter.CurrentIntent.canReachTarget);

        shooter.curStamina = shooter.curCharacterStat.maxStamina;
        bm.RequestTurnStart(shooter);
        Assert.IsFalse(ActionQueueManager.HasInstance && ActionQueueManager.Instance.IsBusy, "사선 차단 상태에서 CardPlayAction이 적재되면 안 됩니다.");
        Assert.AreEqual(100f, player.curHealth, 0.001f);

        // 4. 사거리·사선 타일이 모두 벽으로 봉쇄되면 접근 폴백(MoveOnly)
        shooter.curCharacterStat.moveStaminaCost = 7;
        for (int c = 0; c < map.mapColumn; c++)
        {
            for (int r = 0; r < map.mapRow; r++)
            {
                Tile t = map.GetTile(c, r);
                if (t == map.GetTile(1, 2) || t == map.GetTile(3, 2)) continue;
                int d = Tile.GetDistance(t, map.GetTile(3, 2));
                if (d >= 2 && d <= 3 && t != map.GetTile(0, 2))
                {
                    t.terrainType = TerrainType.Wall;
                }
            }
        }
        // (0,2)는 거리 3이지만 (1,2)가 열려 있고 (2,2)는 장애물 -> 모든 사거리·사선 타일 차단
        map.GetTile(0, 2).terrainType = TerrainType.Walkable;
        shooterCtrl.RefreshIntentState();
        Assert.IsFalse(shooter.CurrentIntent.canReachTarget, "모든 사선 타일이 막히면 canReachTarget은 false여야 합니다.");
        Assert.AreNotEqual(EnemyIntentType.Attack, shooter.CurrentIntent.intentType);
        Assert.AreNotEqual(EnemyIntentType.AttackMove, shooter.CurrentIntent.intentType);

        shooterCtrl.Dispose();
        bm.ClearBattle();
        if (ActionQueueManager.HasInstance)
        {
            UnityEngine.Object.DestroyImmediate(ActionQueueManager.Instance.gameObject);
        }
    }

    [Test]
    public void EnemyAI_MovePlusCastStaminaBudget_SeparatesMoveAndCastFromMoveOnly_AndEliminatesFreeChase()
    {
        GameMap map = CreateHexMap(8, 5);
        Character player = CreateCharacter("PlayerTarget", CharacterFaction.Player, maxHp: 100f, maxStamina: 12f, regen: 4f);
        PlaceOnTile(player, map.GetTile(5, 2));

        // 케이스 A: maxStam=6, moveCost=2, 카드 코스트 4(사거리 2~3) -> 1칸 이동(2) + 시전(4) = 6 가능 -> AttackMove
        Character thrower = CreateCharacter("Thrower", CharacterFaction.Enemy, maxHp: 30f, maxStamina: 6f, regen: 1.8f);
        thrower.InitializeStat(new CharacterStat { maxHealth = 30f, maxStamina = 6f, staminaRegenPerSecond = 1.8f, moveStaminaCost = 2 });
        PlaceOnTile(thrower, map.GetTile(1, 2)); // 거리 4 -> 사거리 3까지 1칸 필요

        CardData throwCard = new CardData
        {
            cardName = "TestBudgetJavelin",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 2,
            targetMaxDistance = 3,
            stamina = 4,
            baseValues = new Dictionary<string, float> { ["damage"] = 8f }
        };

        // 케이스 B: maxStam=6, moveCost=2, 카드 코스트 5(사거리 1) -> 잔여 이동 예산 floor((6-5)/2)=0 -> 거리 2에서도 MoveOnly!
        Character minion = CreateCharacter("Minion", CharacterFaction.Enemy, maxHp: 30f, maxStamina: 6f, regen: 1.8f);
        minion.InitializeStat(new CharacterStat { maxHealth = 30f, maxStamina = 6f, staminaRegenPerSecond = 1.8f, moveStaminaCost = 2 });
        PlaceOnTile(minion, map.GetTile(3, 2)); // 거리 2 -> 사거리 1까지 1칸 필요하지만 2+5=7 > 6

        CardData slashCard = new CardData
        {
            cardName = "TestBudgetSlash",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            stamina = 5,
            baseValues = new Dictionary<string, float> { ["damage"] = 8f }
        };

        GameObject runGo = Track(new GameObject("RunManagerBudget"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        BattleManager bm = new BattleManager();
        SetInstanceProperty(runManager, "battleManager", bm);
        SetStaticProperty(typeof(RunManager), "instance", runManager);

        System.Func<string, CardData> lookup = id =>
        {
            if (id == throwCard.cardName) return throwCard;
            if (id == slashCard.cardName) return slashCard;
            return null;
        };

        NPCUnitController throwerCtrl = new NPCUnitController(
            thrower,
            new NPCUnitData { unitId = "Thrower", monsterType = "Minion", characterStat = thrower.curCharacterStat },
            lookup);
        throwerCtrl.SetPhaseCardSelector(_ => throwCard.cardName);

        NPCUnitController minionCtrl = new NPCUnitController(
            minion,
            new NPCUnitData { unitId = "Minion", monsterType = "Minion", characterStat = minion.curCharacterStat },
            lookup);
        minionCtrl.SetPhaseCardSelector(_ => slashCard.cardName);

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(player) },
            new List<ICharacterController> { throwerCtrl, minionCtrl });
        bm.StartCombat();
        throwerCtrl.EvaluateNextIntent();
        minionCtrl.EvaluateNextIntent();

        // A 검증: 1칸(2) + 투창(4) = 6 이내이므로 AttackMove 예고
        Assert.AreEqual(EnemyIntentType.AttackMove, thrower.CurrentIntent.intentType, "이동(2)+시전(4)<=6이면 AttackMove여야 합니다.");
        Assert.IsTrue(thrower.CurrentIntent.requiresMove);
        Assert.IsTrue(thrower.CurrentIntent.canReachTarget);

        // B 검증: 1칸(2) + 검격(5) = 7 > 6이므로 MoveOnly로 폴백하고 (4,2)까지 1칸 접근 예고
        Assert.AreEqual(EnemyIntentType.MoveOnly, minion.CurrentIntent.intentType, "이동(2)+시전(5)>6이면 AttackMove 대신 MoveOnly여야 합니다.");
        Assert.IsTrue(minion.CurrentIntent.requiresMove);
        Assert.IsFalse(minion.CurrentIntent.canReachTarget);
        Assert.AreSame(map.GetTile(4, 2), minion.CurrentIntent.plannedMoveTile);

        // C 검증: 원거리(거리 5) MoveOnly 시 전체 예산 3칸 이동(스태미나 6 전량 소모) -> 이월 0으로 2배속 추격 차단
        PlaceOnTile(minion, map.GetTile(0, 2));
        minionCtrl.RefreshIntentState();
        Assert.AreEqual(EnemyIntentType.MoveOnly, minion.CurrentIntent.intentType);
        Assert.AreSame(map.GetTile(3, 2), minion.CurrentIntent.plannedMoveTile, "maxStamina=6, moveCost=2일 때 MoveOnly 최대 3칸(0,2 -> 3,2) 이동해야 합니다.");

        minion.curStamina = 6f;
        Assert.IsTrue(minion.characterMove.StepToTile(map.GetTile(1, 2), MoveFlag.Normal, triggerTileHazards: false, consumeMoveStamina: true));
        Assert.IsTrue(minion.characterMove.StepToTile(map.GetTile(2, 2), MoveFlag.Normal, triggerTileHazards: false, consumeMoveStamina: true));
        Assert.IsTrue(minion.characterMove.StepToTile(map.GetTile(3, 2), MoveFlag.Normal, triggerTileHazards: false, consumeMoveStamina: true));
        Assert.AreEqual(0, minion.CurStaminaInt, "3칸 이동 시 스태미나 6이 모두 소모되어 공짜 50% 이월 추격이 차단되어야 합니다.");

        throwerCtrl.Dispose();
        minionCtrl.Dispose();
        bm.ClearBattle();
        if (ActionQueueManager.HasInstance)
        {
            UnityEngine.Object.DestroyImmediate(ActionQueueManager.Instance.gameObject);
        }
    }
}
