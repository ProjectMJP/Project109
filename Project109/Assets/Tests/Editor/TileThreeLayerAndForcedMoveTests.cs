using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

[TestFixture]
public class TileThreeLayerAndForcedMoveTests
{
    private sealed class StubHazard : ITileHazard
    {
        public string HazardId { get; }
        public Tile OccupiedTile { get; private set; }
        public bool IsActive { get; private set; } = true;
        public Character Owner { get; set; }
        public HazardTargetFaction TargetFaction { get; set; } = HazardTargetFaction.All;
        public int RefreshCount { get; private set; }
        public int EnterCount { get; private set; }
        public int ExitCount { get; private set; }
        public bool Disarmed { get; private set; }

        public bool CanAffect(Character unit)
        {
            if (unit == null || unit.isDead) return false;
            if (TargetFaction == HazardTargetFaction.All || Owner == null) return true;
            return Owner.IsHostileTo(unit);
        }

        private readonly Action<Character> _onEnter;
        private readonly bool _allowRefresh;

        public StubHazard(string hazardId, Action<Character> onEnter = null, bool allowRefresh = true)
        {
            HazardId = hazardId;
            _onEnter = onEnter;
            _allowRefresh = allowRefresh;
        }

        public void InitializeOnTile(Tile tile)
        {
            OccupiedTile = tile;
            IsActive = true;
            Disarmed = false;
        }

        public void OnUnitEnter(Character unit)
        {
            EnterCount++;
            _onEnter?.Invoke(unit);
        }

        public void OnUnitExit(Character unit)
        {
            ExitCount++;
        }

        public bool TryRefresh(ITileHazard incoming)
        {
            if (!_allowRefresh) return false;
            RefreshCount++;
            return true;
        }

        public void Disarm()
        {
            Disarmed = true;
            IsActive = false;
        }

        public void Rearm()
        {
            Disarmed = false;
            IsActive = true;
        }
    }

    private sealed class StubPlayerController : ICharacterController
    {
        public Character controlledCharacter { get; }

        public StubPlayerController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<LuaTable> _createdLuaTables = new List<LuaTable>();
    private readonly List<NPCUnitController> _createdNpcControllers = new List<NPCUnitController>();
    private readonly Dictionary<string, CardData> _cardDatabase = new Dictionary<string, CardData>();
    private LuaEnv _luaEnv;
    private IDeserializer _yamlDeserializer;
    private BattleManager _battleManager;

    [TearDown]
    public void TearDown()
    {
        CharacterMove.StopAllActiveForcedMoveVisuals();

        if (_battleManager != null)
        {
            _battleManager.Dispose();
            _battleManager = null;
        }

        for (int i = _createdNpcControllers.Count - 1; i >= 0; i--)
        {
            _createdNpcControllers[i]?.Dispose();
        }
        _createdNpcControllers.Clear();

        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        for (int i = _createdLuaTables.Count - 1; i >= 0; i--)
        {
            _createdLuaTables[i]?.Dispose();
        }
        _createdLuaTables.Clear();

        if (_luaEnv != null)
        {
            _luaEnv.FullGc();
            _luaEnv.Dispose();
            _luaEnv = null;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
        _cardDatabase.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private GameMap CreateTestGameMap(int width = 8, int height = 5)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        InvokePrivateMethod(gameMap, "Awake");

        GameObject tilePrefab = Track(new GameObject("TilePrefab", typeof(Tile)));
        gameMap.prefabTile = tilePrefab;

        MapDataSO mapData = Track(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = width;
        mapData.height = height;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.InitializeGrid();
        for (int i = 0; i < mapData.cells.Count; i++)
        {
            mapData.cells[i].terrainID = "Floor";
        }

        gameMap.TileCreateByMapData(mapData);
        return gameMap;
    }

    private Character CreateTestCharacter(string name, CharacterFaction faction, Tile startTile, float maxHp = 50f, int moveRange = 3)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        int moveCost = CharacterStat.DefaultMoveStaminaCost;
        float maxStam = Mathf.Max(12f, Mathf.Max(0, moveRange) * moveCost);
        character.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = maxStam,
            staminaRegenPerSecond = 4f,
            moveStaminaCost = moveCost
        });
        character.curStamina = Mathf.Max(0, moveRange) * moveCost;
        character.characterMove.SetCurrentTile(startTile, triggerTileHazards: false);
        go.transform.position = startTile.transform.position;
        return character;
    }

    [Test]
    public void TileThreeLayers_TrapSingleSlotReplacementAndRefresh_CoexistsWithMultipleZones()
    {
        GameMap map = CreateTestGameMap(4, 4);
        Tile tile = map.GetTile(1, 1);

        Assert.AreEqual(TerrainType.Walkable, tile.terrainType);
        Assert.IsTrue(tile.isWalkable);

        // 1. 함정 1슬롯 설치 + 이종 장판 2개 공존
        StubHazard spike1 = new StubHazard("Trap_Spike");
        StubHazard fireZone1 = new StubHazard("Zone_Fire");
        StubHazard poisonZone = new StubHazard("Zone_Poison");

        tile.SetTrap(spike1);
        tile.AddOrRefreshZone(fireZone1);
        tile.AddOrRefreshZone(poisonZone);

        Assert.AreEqual(TerrainType.Walkable, tile.terrainType, "함정/장판 배치는 지형 레이어(Walkable)를 오염시키지 않아야 합니다.");
        Assert.AreSame(spike1, tile.occupyingTrap);
        Assert.AreEqual(2, tile.activeZones.Count);
        Assert.AreSame(fireZone1, tile.activeZones[0]);
        Assert.AreSame(poisonZone, tile.activeZones[1]);

        // 2. 동일 ID 함정 재설치 -> 갱신 유지
        StubHazard spikeDuplicate = new StubHazard("Trap_Spike");
        ITileHazard trapResult = tile.SetTrap(spikeDuplicate);
        Assert.AreSame(spike1, trapResult);
        Assert.AreEqual(1, spike1.RefreshCount);
        Assert.IsFalse(spike1.Disarmed);

        // 3. 이종 함정 설치 -> 기존 함정 Disarm 후 단일 슬롯 교체
        StubHazard bearTrap = new StubHazard("Trap_Bear");
        ITileHazard replacedTrap = tile.SetTrap(bearTrap);
        Assert.AreSame(bearTrap, replacedTrap);
        Assert.AreSame(bearTrap, tile.occupyingTrap);
        Assert.IsTrue(spike1.Disarmed);

        // 4. 동일 ID 장판 재설치 -> 개수 증가 없이 기존 인스턴스 갱신 및 FIFO 순서 유지
        StubHazard fireZoneDuplicate = new StubHazard("Zone_Fire");
        ITileHazard refreshedZone = tile.AddOrRefreshZone(fireZoneDuplicate);
        Assert.AreSame(fireZone1, refreshedZone);
        Assert.AreEqual(1, fireZone1.RefreshCount);
        Assert.AreEqual(2, tile.activeZones.Count);
        Assert.AreSame(fireZone1, tile.activeZones[0]);
        Assert.AreSame(poisonZone, tile.activeZones[1]);
    }

    [Test]
    public void TileThreeLayers_EnterOrder_TrapBeforeZonesFIFO_AndStopsOnTrapDeath()
    {
        GameMap map = CreateTestGameMap(4, 4);
        Tile tile = map.GetTile(1, 1);
        Tile startTile = map.GetTile(0, 1);
        Character unit = CreateTestCharacter("Runner", CharacterFaction.Enemy, startTile, maxHp: 30f);

        List<string> callOrder = new List<string>();
        StubHazard nonLethalTrap = new StubHazard("Trap_Spike", _ => callOrder.Add("Trap"));
        StubHazard zoneA = new StubHazard("Zone_A", _ => callOrder.Add("Zone_A"));
        StubHazard zoneB = new StubHazard("Zone_B", _ => callOrder.Add("Zone_B"));

        tile.SetTrap(nonLethalTrap);
        tile.AddOrRefreshZone(zoneA);
        tile.AddOrRefreshZone(zoneB);

        // 1. 생존 상태에서 진입 시 함정 -> 장판A -> 장판B (FIFO) 순서 검증
        unit.characterMove.SetCurrentTile(tile, triggerTileHazards: true);
        CollectionAssert.AreEqual(new[] { "Trap", "Zone_A", "Zone_B" }, callOrder);

        // 2. 치명적 함정으로 교체 후 진입 시 함정에서 사망하면 장판 발동 즉시 중단 검증
        callOrder.Clear();
        unit.characterMove.SetCurrentTile(startTile, triggerTileHazards: false);
        StubHazard lethalTrap = new StubHazard("Trap_Lethal", u =>
        {
            callOrder.Add("LethalTrap");
            u.TakeDamage(new DamageInfo(null, u, 999f, DamageFlag.IgnoreShield));
        });
        tile.SetTrap(lethalTrap);

        unit.characterMove.SetCurrentTile(tile, triggerTileHazards: true);
        Assert.IsTrue(unit.isDead);
        CollectionAssert.AreEqual(new[] { "LethalTrap" }, callOrder, "함정으로 사망 시 후속 장판이 발동되어서는 안 됩니다.");
    }

    [Test]
    public void TrapObject_DirectionalShot_UsesHexLookDirectionAndStopsOnBlockedTerrain()
    {
        GameMap map = CreateTestGameMap(6, 5);
        Tile trapTile = map.GetTile(1, 2);
        Tile targetTile = map.GetTile(3, 2); // East로 2칸
        Tile startTile = map.GetTile(0, 2);

        Character triggerUnit = CreateTestCharacter("Trigger", CharacterFaction.Player, startTile, maxHp: 50f);
        Character victim = CreateTestCharacter("Victim", CharacterFaction.Enemy, targetTile, maxHp: 50f);

        GameObject trapGo = Track(new GameObject("DirectionalTrap"));
        TrapObject trap = trapGo.AddComponent<TrapObject>();
        trap.Configure(
            TrapTriggerType.DirectionalShot,
            newDamageAmount: 15f,
            newEffectId: string.Empty,
            newEffectStacks: 0,
            newRequiredSteps: 1,
            newRearmAfterTrigger: true,
            newFireDirection: LookDirection.East);
        trap.InitializeOnTile(trapTile);

        Assert.AreEqual(LookDirection.East, trap.FireDirection);
        Assert.AreSame(trap, trapTile.occupyingTrap);

        // 중간 경로가 열려 있으면 East 2칸 앞 Victim 피격
        triggerUnit.characterMove.SetCurrentTile(trapTile, triggerTileHazards: true);
        Assert.AreEqual(35f, victim.curHealth, 0.01f);

        // 중간 타일(2, 2)을 Wall로 막으면 재발동 시 투사체가 차단되어야 함
        map.SetTerrainType(new Vector2Int(2, 2), TerrainType.Wall);
        triggerUnit.characterMove.SetCurrentTile(startTile, triggerTileHazards: false);
        triggerUnit.characterMove.SetCurrentTile(trapTile, triggerTileHazards: true);
        Assert.AreEqual(35f, victim.curHealth, 0.01f, "중간 벽에 의해 DirectionalShot이 차단되어야 합니다.");
    }

    [Test]
    public void ForcedMoveBatch_EndFirstSorting_MovesLineTogetherWithoutFalseCollision()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Character enemyNear = CreateTestCharacter("EnemyNear", CharacterFaction.Enemy, map.GetTile(1, 1));
        Character enemyFar = CreateTestCharacter("EnemyFar", CharacterFaction.Enemy, map.GetTile(2, 1));

        // 입력 순서를 의도적으로 [근거리, 원거리]로 전달해도 East 밀기 시 끝단(원거리)부터 이동해야 함
        List<ForcedMoveResult> results = map.ExecuteForcedMoveBatch(
            new[] { enemyNear, enemyFar },
            LookDirection.East,
            distance: 1);

        Assert.AreEqual(2, results.Count);
        Assert.AreSame(enemyFar, results[0].target, "끝단 우선 정렬로 원거리 적이 먼저 처리되어야 합니다.");
        Assert.AreSame(enemyNear, results[1].target);

        Assert.IsFalse(results[0].isCollided);
        Assert.IsFalse(results[1].isCollided);

        // 동기 호출 직후 즉시 논리 좌표 및 타일 점유가 확정되어야 함
        Assert.AreEqual(new Vector2Int(3, 1), enemyFar.GetGridPosition());
        Assert.AreEqual(new Vector2Int(2, 1), enemyNear.GetGridPosition());
        Assert.IsNull(map.GetTile(1, 1).occupyingCharacter);
        Assert.AreSame(enemyNear, map.GetTile(2, 1).occupyingCharacter);
        Assert.AreSame(enemyFar, map.GetTile(3, 1).occupyingCharacter);
    }

    [Test]
    public void ForcedMoveBatch_WallBlocksEndUnit_CausesChainCollisionInSinglePass()
    {
        GameMap map = CreateTestGameMap(6, 3);
        map.SetTerrainType(new Vector2Int(3, 1), TerrainType.Wall);

        Character enemyNear = CreateTestCharacter("EnemyNear", CharacterFaction.Enemy, map.GetTile(1, 1));
        Character enemyFar = CreateTestCharacter("EnemyFar", CharacterFaction.Enemy, map.GetTile(2, 1));

        List<ForcedMoveResult> results = map.ExecuteForcedMoveBatch(
            new[] { enemyNear, enemyFar },
            LookDirection.East,
            distance: 1);

        Assert.AreEqual(2, results.Count);

        // 끝단 enemyFar는 벽(3,1)에 충돌해 제자리 정지
        Assert.AreSame(enemyFar, results[0].target);
        Assert.IsTrue(results[0].isCollided);
        Assert.IsNull(results[0].collidedUnit);
        Assert.AreEqual(new Vector2Int(2, 1), enemyFar.GetGridPosition());

        // 뒤따르던 enemyNear는 제자리에 멈춘 enemyFar에 연쇄 충돌
        Assert.AreSame(enemyNear, results[1].target);
        Assert.IsTrue(results[1].isCollided);
        Assert.AreSame(enemyFar, results[1].collidedUnit);
        Assert.AreEqual(new Vector2Int(1, 1), enemyNear.GetGridPosition());
    }

    [Test]
    public void ForcedMoveBatch_PullDirection_MovesNearestUnitFirst()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Character enemyNear = CreateTestCharacter("EnemyNear", CharacterFaction.Enemy, map.GetTile(1, 1));
        Character enemyFar = CreateTestCharacter("EnemyFar", CharacterFaction.Enemy, map.GetTile(2, 1));

        // West 방향 당기기: 입력을 [원거리, 근거리]로 주어도 West 끝단인 근거리(1,1)가 먼저 (0,1)로 이동해야 함
        List<ForcedMoveResult> results = map.ExecuteForcedMoveBatch(
            new[] { enemyFar, enemyNear },
            LookDirection.West,
            distance: 1);

        Assert.AreEqual(2, results.Count);
        Assert.AreSame(enemyNear, results[0].target);
        Assert.AreSame(enemyFar, results[1].target);
        Assert.IsFalse(results[0].isCollided);
        Assert.IsFalse(results[1].isCollided);
        Assert.AreEqual(new Vector2Int(0, 1), enemyNear.GetGridPosition());
        Assert.AreEqual(new Vector2Int(1, 1), enemyFar.GetGridPosition());
    }

    [Test]
    public void ForcedMove_StopsRemainingStepsImmediately_WhenIntermediateTrapKillsUnit()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Character victim = CreateTestCharacter("Victim", CharacterFaction.Enemy, map.GetTile(1, 1), maxHp: 20f);

        StubHazard lethalTrap = new StubHazard("Trap_Lethal", u =>
        {
            u.TakeDamage(new DamageInfo(null, u, 50f, DamageFlag.IgnoreShield));
        });
        StubHazard farTrap = new StubHazard("Trap_Far");

        map.GetTile(2, 1).SetTrap(lethalTrap);
        map.GetTile(3, 1).SetTrap(farTrap);

        bool collided = victim.ForcedMoveInDirection(LookDirection.East, distance: 2);

        Assert.IsFalse(collided);
        Assert.IsTrue(victim.isDead);
        Assert.AreEqual(1, lethalTrap.EnterCount);
        Assert.AreEqual(0, farTrap.EnterCount, "중간 타일 함정으로 사망 시 잔여 강제 이동 스텝은 중단되어야 합니다.");
        Assert.AreEqual(new Vector2Int(2, 1), victim.GetGridPosition());
    }

    [Test]
    public void DestructibleObjectDestroyed_OpensTerrainToWalkable_AndRefreshesEnemyIntentImmediately()
    {
        // 최소 Lua/YAML 환경으로 실제 NPCUnitController Intent 갱신 검증
        _yamlDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        _luaEnv = new LuaEnv();
        _luaEnv.DoString(@"
            EventStructs = {
                DamageInfo = CS.EventStructs.DamageInfo,
                HealInfo = CS.EventStructs.HealInfo,
                StaminaInfo = CS.EventStructs.StaminaInfo,
                TurnEndStaminaInfo = CS.EventStructs.TurnEndStaminaInfo,
                ShieldInfo = CS.EventStructs.ShieldInfo,
                CardInfo = CS.EventStructs.CardInfo,
                MoveInfo = CS.EventStructs.MoveInfo,
                EffectInfo = CS.EventStructs.EffectInfo,
                DamageFlag = CS.EventStructs.DamageFlag,
                HealFlag = CS.EventStructs.HealFlag,
                StaminaFlag = CS.EventStructs.StaminaFlag,
                ShieldFlag = CS.EventStructs.ShieldFlag,
                CardFlag = CS.EventStructs.CardFlag,
                MoveFlag = CS.EventStructs.MoveFlag,
                EffectFlag = CS.EventStructs.EffectFlag,
                StatTargetRegistry = CS.StatTargetRegistry,
                StatModifierOp = CS.StatModifierOp,
                StatModifierLifetime = CS.StatModifierLifetime,
            }
            StatTargets = CS.StatTargetRegistry
            UnityEngine = {
                Debug = CS.UnityEngine.Debug,
                Mathf = CS.UnityEngine.Mathf,
                Random = CS.UnityEngine.Random,
                Vector3 = CS.UnityEngine.Vector3,
                Vector2 = CS.UnityEngine.Vector2,
                Vector2Int = CS.UnityEngine.Vector2Int,
            }
            RunManager = CS.RunManager
            CS = nil
        ");

        LoadCardIntoLookup("몬스터 강타");
        LoadCardIntoLookup("방어");
        NPCUnitData enemyData = LoadEnemyData("SkeletonWarrior");

        // 5x1 좁은 외길 구성: Player(0,0) - Destructible(1,0) - Enemy(2,0)
        // 장애물이 가로막고 있어 Enemy는 Player에게 도달/공격할 수 없음 -> 장애물 파괴 시 즉시 이동/공격 Intent로 갱신되어야 함
        GameMap map = CreateTestGameMap(5, 1);

        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);
        _battleManager = new BattleManager();
        _battleManager.Initialize();
        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public)?.SetValue(runManager, _battleManager);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, map.GetTile(0, 0), maxHp: 60f, moveRange: 3);
        Character enemyChar = CreateTestCharacter("SkeletonWarrior", CharacterFaction.Enemy, map.GetTile(2, 0), maxHp: 40f, moveRange: 2);

        // (1,0)에 파괴 오브젝트 배치
        GameObject crateGo = Track(new GameObject("DestructibleCrate"));
        DestructibleObject crate = crateGo.AddComponent<DestructibleObject>();
        crate.Initialize(10f);
        crate.BindToTile(map.GetTile(1, 0));
        Assert.AreEqual(TerrainType.Obstacle, map.GetTile(1, 0).terrainType);

        StubPlayerController playerCtrl = new StubPlayerController(playerChar);
        NPCUnitController enemyCtrl = new NPCUnitController(enemyChar, enemyData, cardId =>
            _cardDatabase.TryGetValue(cardId, out CardData cd) ? cd : null);
        _createdNpcControllers.Add(enemyCtrl);

        _battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        _battleManager.StartCombat();
        enemyCtrl.EvaluateNextIntent();

        // 장애물이 길을 막고 있을 때는 (1,0)으로 이동 불가하므로 plannedMoveTile이 (1,0)이 될 수 없음
        Assert.AreNotEqual(map.GetTile(1, 0), enemyCtrl.CurrentIntent.plannedMoveTile, "장애물이 가로막는 동안 (1,0)으로 이동 예고할 수 없어야 합니다.");

        int intentChangedCount = 0;
        enemyCtrl.OnIntentChanged += _ => intentChangedCount++;

        // 파괴 오브젝트에 치명 피해 -> 파괴 -> (1,0) Walkable 전환 -> GameMap 지형 변경 이벤트 -> BattleManager.RefreshAllEnemyIntents() 즉시 호출
        crate.TakeDamage(new DamageInfo(playerChar, null, 20f, DamageFlag.Normal));

        Assert.AreEqual(TerrainType.Walkable, map.GetTile(1, 0).terrainType);
        Assert.IsNull(map.GetTile(1, 0).occupyingDestructible);
        Assert.GreaterOrEqual(intentChangedCount, 1, "파괴 오브젝트 제거로 지형이 개방되면 적 Intent가 즉시 재계산되어야 합니다.");
        Assert.AreSame(map.GetTile(1, 0), enemyCtrl.CurrentIntent.plannedMoveTile, "지형 개방 직후 적이 플레이어 인접 타일(1,0)로 접근 Intent를 갱신해야 합니다.");
    }

    private CardData LoadCardIntoLookup(string cardId)
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Cards", cardId + ".yaml");
        string luaPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Cards", cardId + ".lua");

        CardData cardData = _yamlDeserializer.Deserialize<CardData>(File.ReadAllText(yamlPath));
        cardData.parsedTargetType = CardData.ParseTargetType(cardData.targetType);

        object[] res = _luaEnv.DoString(File.ReadAllText(luaPath), cardId);
        LuaTable table = res[0] as LuaTable;
        _createdLuaTables.Add(table);
        cardData.luaPrototype = table;

        _cardDatabase[cardId] = cardData;
        return cardData;
    }

    private NPCUnitData LoadEnemyData(string unitId)
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Enemies", unitId + ".yaml");
        string luaPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Enemies", unitId + ".lua");

        if (File.Exists(yamlPath) && File.Exists(luaPath))
        {
            NPCUnitData unitData = _yamlDeserializer.Deserialize<NPCUnitData>(File.ReadAllText(yamlPath));
            object[] res = _luaEnv.DoString(File.ReadAllText(luaPath), unitId);
            LuaTable table = res[0] as LuaTable;
            _createdLuaTables.Add(table);
            unitData.luaPrototype = table;
            return unitData;
        }

        NPCUnitData fixture = new NPCUnitData
        {
            unitId = unitId,
            displayName = unitId,
            monsterType = "Normal",
            characterStat = new CharacterStat
            {
                maxHealth = 45f,
                maxStamina = 100f,
                staminaRegenPerSecond = 30f,
                moveStaminaCost = 4
            }
        };
        const string warriorLua = @"
            local enemy = {}
            function enemy:OnInit(character, controller)
                self.character = character
                self.controller = controller
            end
            function enemy:ChooseCard(character)
                return '몬스터 강타'
            end
            function enemy:Evaluate(character)
                return { cardId = self:ChooseCard(character) }
            end
            return enemy
        ";
        object[] fixtureRes = _luaEnv.DoString(warriorLua, unitId);
        LuaTable fixtureTable = fixtureRes[0] as LuaTable;
        _createdLuaTables.Add(fixtureTable);
        fixture.luaPrototype = fixtureTable;
        return fixture;
    }

    private Effect AttachBleedingEffect(Character target, Character caster, int stacks)
    {
        EnsureLuaTestEnv();
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Effects", "Bleeding.yaml");
        string luaPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Effects", "Bleeding.lua");
        EffectData data = _yamlDeserializer.Deserialize<EffectData>(File.ReadAllText(yamlPath));
        LuaTable table = _luaEnv.DoString(File.ReadAllText(luaPath), "Bleeding")[0] as LuaTable;
        _createdLuaTables.Add(table);
        Effect effect = new Effect(data, table);
        target.effectManager.AddEffect(caster, effect, stacks, 3f);
        return effect;
    }

    private void EnsureLuaTestEnv()
    {
        if (_yamlDeserializer == null)
        {
            _yamlDeserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();
        }
        if (_luaEnv == null)
        {
            _luaEnv = new LuaEnv();
            _luaEnv.DoString(@"
                EventStructs = {
                    DamageInfo = CS.EventStructs.DamageInfo,
                    DamageFlag = CS.EventStructs.DamageFlag,
                }
                HexMath = CS.HexMath
                CS = nil
            ");
        }
    }

    [Test]
    public void MoveStep_ResolvesPreExistingBleedingBeforeTrapAndZones_AndPreventsRetroactiveBleed()
    {
        GameMap map = CreateTestGameMap(5, 3);
        Tile t0 = map.GetTile(0, 1);
        Tile t1 = map.GetTile(1, 1);
        Tile t2 = map.GetTile(2, 1);

        Character unit = CreateTestCharacter("StepRunner", CharacterFaction.Player, t0, maxHp: 50f, moveRange: 3);

        // t1 함정: 출혈 3스택 부여 (진입 전에는 출혈 미보유 -> 이번 스텝에는 출혈 피해 소급 적용 금지)
        var order = new List<string>();
        StubHazard bleedInflictTrap = new StubHazard("Trap_InflictBleed", u =>
        {
            order.Add("T1_Trap");
            AttachBleedingEffect(u, null, 3);
        });
        t1.SetTrap(bleedInflictTrap);

        // t2 함정 및 장판: 진입 전 이미 출혈 3스택 보유 -> 출혈(3) 선 정산 후 함정 -> 장판 순 발동
        StubHazard t2Trap = new StubHazard("Trap_T2", u => order.Add($"T2_Trap(hp={u.curHealth})"));
        StubHazard t2Zone = new StubHazard("Zone_T2", u => order.Add($"T2_Zone(hp={u.curHealth})"));
        t2.SetTrap(t2Trap);
        t2.AddOrRefreshZone(t2Zone);

        // Step 1 (t0 -> t1): 출혈 미보유 상태에서 함정으로 출혈 획득 -> HP 50 유지 (소급 피해 없음), 이동 스태미나 4 차감(12 -> 8)
        Assert.IsTrue(unit.characterMove.StepToTile(t1, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true));
        Assert.AreEqual(50f, unit.curHealth, 0.001f, "함정에서 새로 얻은 출혈은 해당 스텝에 소급 적용되면 안 됩니다.");
        Assert.AreEqual(8, unit.CurStaminaInt);
        Assert.AreEqual(2, unit.GetAffordableMoveTiles());

        // Step 2 (t1 -> t2): 진입 전 기존 출혈 3 먼저 적용(50 -> 47) 후 함정 -> 장판 순 발동, 이동 스태미나 4 차감(8 -> 4)
        Assert.IsTrue(unit.characterMove.StepToTile(t2, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true));
        Assert.AreEqual(47f, unit.curHealth, 0.001f);
        Assert.AreEqual(4, unit.CurStaminaInt);
        Assert.AreEqual(1, unit.GetAffordableMoveTiles());
        CollectionAssert.AreEqual(new[] { "T1_Trap", "T2_Trap(hp=47)", "T2_Zone(hp=47)" }, order);
    }

    [Test]
    public void MoveStep_RootInterruptsVoluntaryMoveAndConsumesOnlyActualSteps_WhileForcedMoveStillAllowed()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Tile t0 = map.GetTile(0, 1);
        Tile t1 = map.GetTile(1, 1);
        Tile t2 = map.GetTile(2, 1);
        Tile t3 = map.GetTile(3, 1);

        Character unit = CreateTestCharacter("RootTarget", CharacterFaction.Player, t0, maxHp: 50f, moveRange: 3);

        // t1 함정: 속박(Root) 부여
        StubHazard rootTrap = new StubHazard("Trap_Root", u =>
        {
            var rootData = new EffectData { effectName = "Root", clockType = EffectClockType.Turn };
            u.effectManager.AddEffect(null, new Effect(rootData, null), 1, 1f);
        });
        t1.SetTrap(rootTrap);

        // 3칸 이동 중 1칸째(t1)에서 Root 획득 -> StepToTile이 false를 반환하여 즉시 중단, 스태미나는 실제 이동한 1칸분(4)만 차감 (12 -> 8)
        bool canContinue = unit.characterMove.StepToTile(t1, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true);
        Assert.IsFalse(canContinue, "자발 이동 중 Root 획득 시 즉시 이동이 중단되어야 합니다.");
        Assert.IsTrue(unit.IsRooted());
        Assert.AreEqual(8, unit.CurStaminaInt, "실제 이동한 1칸분(4)만 스태미나에서 차감되어야 합니다.");
        Assert.AreSame(t1, unit.characterMove.GetCurrentTile());

        // Root 상태에서도 강제 이동(MoveFlag.Forced: 넉백 2칸)은 정상 허용되며 피격자 스태미나를 차감하지 않아야 함 (t1 -> t3)
        unit.ForcedMoveInDirection(LookDirection.East, 2, 0f, null, 2.5f, out _);
        Assert.AreSame(t3, unit.characterMove.GetCurrentTile(), "Root 상태에서도 강제 이동(MoveFlag.Forced)은 정상 허용되어야 합니다.");
        Assert.AreEqual(8, unit.CurStaminaInt, "강제 이동은 피격자의 스태미나를 차감하지 않아야 합니다.");
    }

    [Test]
    public void Teleport_SkipsIntermediateTilesAndBleed_TriggersDestinationHazardsOnly()
    {
        GameMap map = CreateTestGameMap(5, 3);
        Tile t0 = map.GetTile(0, 1);
        Tile t1 = map.GetTile(1, 1);
        Tile t2 = map.GetTile(2, 1);

        Character unit = CreateTestCharacter("Teleporter", CharacterFaction.Player, t0, maxHp: 50f, moveRange: 3);
        unit.characterMove.SetFacingDirection(LookDirection.NorthWest, true);
        AttachBleedingEffect(unit, null, 4);

        StubHazard midTrap = new StubHazard("Trap_Mid");
        StubHazard destTrap = new StubHazard("Trap_Dest");
        StubHazard destZone = new StubHazard("Zone_Dest");
        t1.SetTrap(midTrap);
        t2.SetTrap(destTrap);
        t2.AddOrRefreshZone(destZone);

        // t0 -> t2 순간이동 (시선 미지정 -> 기존 NorthWest 유지)
        Assert.IsTrue(unit.characterMove.TeleportToTile(t2));
        Assert.AreSame(t2, unit.characterMove.GetCurrentTile());
        Assert.AreEqual(0, midTrap.EnterCount, "순간이동은 중간 타일 함정을 건너뛰어야 합니다.");
        Assert.AreEqual(1, destTrap.EnterCount, "순간이동 도착 타일 함정은 발동되어야 합니다.");
        Assert.AreEqual(1, destZone.EnterCount, "순간이동 도착 타일 장판은 발동되어야 합니다.");
        Assert.AreEqual(50f, unit.curHealth, 0.001f, "순간이동은 출혈 이동 피해를 면제해야 합니다.");
        Assert.AreEqual(LookDirection.NorthWest, unit.characterMove.facingDirection, "시선 미지정 순간이동은 기존 시선을 유지해야 합니다.");
    }

    [Test]
    public void TrapObject_FactionIdentification_EnvAll_UnitHostileOnly_AndAllOverride()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Tile tPlayer = map.GetTile(0, 1);
        Tile tAlly = map.GetTile(0, 2);
        Tile tEnemy = map.GetTile(3, 1);
        Tile tTrap1 = map.GetTile(1, 1);
        Tile tTrap2 = map.GetTile(2, 1);

        Character player = CreateTestCharacter("Player", CharacterFaction.Player, tPlayer, maxHp: 50f);
        Character ally = CreateTestCharacter("Ally", CharacterFaction.Ally, tAlly, maxHp: 50f);
        Character enemy = CreateTestCharacter("Enemy", CharacterFaction.Enemy, tEnemy, maxHp: 50f);

        // 1. 맵 환경 함정 (owner == null) -> 기본 All: 플레이어와 적 모두 발동
        GameObject envGo = Track(new GameObject("EnvTrap"));
        TrapObject envTrap = envGo.AddComponent<TrapObject>();
        envTrap.Configure(TrapTriggerType.ImmediateOnEnter, 10f, newEffectId: "", newEffectStacks: 0);
        envTrap.InitializeOnTile(tTrap1);
        Assert.IsNull(envTrap.Owner);
        Assert.AreEqual(HazardTargetFaction.All, envTrap.TargetFaction);
        Assert.IsTrue(envTrap.CanAffect(player));
        Assert.IsTrue(envTrap.CanAffect(enemy));

        // 2. 플레이어가 설치한 함정 (owner != null) -> 기본 HostileOnly: 플레이어/아군 면역, 적에게만 발동
        GameObject playerTrapGo = Track(new GameObject("PlayerTrap"));
        TrapObject playerTrap = playerTrapGo.AddComponent<TrapObject>();
        playerTrap.Configure(TrapTriggerType.ImmediateOnEnter, 10f, newEffectId: "", newEffectStacks: 0, newOwner: player);
        playerTrap.InitializeOnTile(tTrap2);
        Assert.AreSame(player, playerTrap.Owner);
        Assert.AreEqual(HazardTargetFaction.HostileOnly, playerTrap.TargetFaction);
        Assert.IsFalse(playerTrap.CanAffect(player), "설치자 본인은 HostileOnly 함정에 면역이어야 합니다.");
        Assert.IsFalse(playerTrap.CanAffect(ally), "아군은 HostileOnly 함정에 면역이어야 합니다.");
        Assert.IsTrue(playerTrap.CanAffect(enemy), "적대 유닛은 HostileOnly 함정에 피격되어야 합니다.");

        playerTrap.OnUnitEnter(player);
        Assert.AreEqual(50f, player.curHealth, 0.001f);
        playerTrap.OnUnitEnter(enemy);
        Assert.AreEqual(40f, enemy.curHealth, 0.001f);

        // 3. 유닛 설치 + All 오버라이드 허용
        playerTrap.SetOwner(player, HazardTargetFaction.All);
        Assert.AreEqual(HazardTargetFaction.All, playerTrap.TargetFaction);
        Assert.IsTrue(playerTrap.CanAffect(player), "All 오버라이드 시 설치자도 대상이 되어야 합니다.");
    }

    private static void InvokePrivateMethod(object target, string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        method?.Invoke(target, null);
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        FieldInfo backing = typeof(T).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        backing?.SetValue(null, value);
    }
}
