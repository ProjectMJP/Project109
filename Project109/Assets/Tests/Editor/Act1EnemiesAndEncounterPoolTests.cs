using System;
using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 카드 [113] 1막 적 9종(약한 3 / 일반 3 / 엘리트 2 / 보스 1), 5기+ 조우 풀 7종,
/// ExploreMapManager 조우 풀 분리 및 15층 내 전투 비중(6~7회) 검증 테스트입니다.
/// </summary>
[TestFixture]
public class Act1EnemiesAndEncounterPoolTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<IDisposable> _disposables = new List<IDisposable>();
    private LuaManager _createdLuaManager;

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [SetUp]
    public void SetUp()
    {
        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();

        GameObject luaGo = Track(new GameObject("TestLuaManager_Act1"));
        _createdLuaManager = luaGo.AddComponent<LuaManager>();
        SetStaticField<LuaManager>("_instance", _createdLuaManager);
        InvokePrivateMethod(_createdLuaManager, "InitLuaEnv");

        ModLoader.Instance.LoadAllMods();
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _disposables.Count - 1; i >= 0; i--)
        {
            _disposables[i]?.Dispose();
        }
        _disposables.Clear();

        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);

        GameObject luaGo = _createdLuaManager != null ? _createdLuaManager.gameObject : null;
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null && _createdObjects[i] != luaGo)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        if (_createdLuaManager != null)
        {
            _createdLuaManager.Dispose();
            _createdLuaManager = null;
        }
        if (luaGo != null)
        {
            UnityEngine.Object.DestroyImmediate(luaGo);
        }

        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private GameMap CreateGridMap(int cols, int rows)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap_Act1"));
        GameMap map = mapGo.AddComponent<GameMap>();
        map.mapColumn = cols;
        map.mapRow = rows;

        List<List<Tile>> grid = new List<List<Tile>>(cols);
        for (int x = 0; x < cols; x++)
        {
            List<Tile> col = new List<Tile>(rows);
            for (int y = 0; y < rows; y++)
            {
                GameObject tileGo = Track(new GameObject($"Tile_{x}_{y}"));
                tileGo.transform.SetParent(mapGo.transform, false);
                tileGo.transform.position = new Vector3(x * 1.5f, 0f, y * 1.5f);
                Tile tile = tileGo.AddComponent<Tile>();
                tile.ownerMap = map;
                tile.SetCoord(x, y);
                tile.terrainType = TerrainType.Walkable;
                col.Add(tile);
            }
            grid.Add(col);
        }

        SetPrivateField(map, "tileMap", grid);
        SetStaticAutoProperty<GameMap>("current", map);
        return map;
    }

    private Character CreateUnit(string name, CharacterFaction faction, Tile startTile, CharacterStat stat = null)
    {
        GameObject go = Track(new GameObject(name));
        Character ch = go.AddComponent<Character>();
        InvokePrivateMethod(ch, "Awake");
        ch.faction = faction;
        ch.InitializeStat(stat ?? new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 120f,
            staminaRegenPerSecond = 40f,
            moveRange = 3
        });

        if (startTile != null)
        {
            ch.characterMove.SetCurrentTile(startTile);
            go.transform.position = startTile.transform.position;
        }
        return ch;
    }

    private static void SetStaticAutoProperty<TTarget>(string propName, object value)
    {
        FieldInfo backing = typeof(TTarget).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backing != null) backing.SetValue(null, value);
    }

    private static void SetStaticField<TTarget>(string fieldName, object value)
    {
        FieldInfo field = typeof(TTarget).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null) field.SetValue(null, value);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void InvokeStaticMethod<TTarget>(string methodName) => InvokeStaticMethod(typeof(TTarget), methodName);

    private static void InvokeStaticMethod(Type type, string methodName)
    {
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        method?.Invoke(null, null);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        method?.Invoke(target, args);
    }

    // =========================================================================
    // 1. 1막 적 9종 & 조우 풀 7종 카탈로그 로드 및 레거시 해골 제거 검증
    // =========================================================================
    [Test]
    public void CoreMod_Act1_NineEnemiesAndSevenEncounters_LoadedAndLegacyRemoved()
    {
        Assert.IsFalse(ModLoader.Instance.NPCUnitDatabase.ContainsKey("SkeletonWarrior"), "레거시 SkeletonWarrior가 제거되어야 합니다.");
        Assert.IsFalse(ModLoader.Instance.NPCUnitDatabase.ContainsKey("SkeletonGuard"), "레거시 SkeletonGuard가 제거되어야 합니다.");

        string[] expectedEnemies =
        {
            "OblivionMinion", "OblivionThrower", "OblivionSlime",
            "AmnesiacShieldbearer", "DesertRaiderSpearman", "FrenziedCharger",
            "OblivionWarden", "ShadowStalker", "GoldenCentaurGeneral"
        };

        Assert.AreEqual(9, ModLoader.Instance.NPCUnitDatabase.Count, "1막 적 유닛은 정확히 9종이어야 합니다.");
        foreach (string id in expectedEnemies)
        {
            Assert.IsTrue(ModLoader.Instance.NPCUnitDatabase.TryGetValue(id, out NPCUnitData unit), $"적 '{id}'가 로드되어야 합니다.");
            Assert.IsNotNull(unit.luaPrototype, $"적 '{id}'의 Lua AI 스크립트가 로드되어야 합니다.");
            Assert.IsNotNull(unit.characterStat);
        }

        Assert.AreEqual(240f, ModLoader.Instance.NPCUnitDatabase["GoldenCentaurGeneral"].characterStat.maxHealth, 0.01f);
        Assert.IsTrue(ModLoader.Instance.NPCUnitDatabase["GoldenCentaurGeneral"].isBoss);
        Assert.IsTrue(ModLoader.Instance.NPCUnitDatabase["OblivionWarden"].unitTags.Contains("Large"), "OblivionWarden은 Large 유닛 태그를 보유해야 합니다.");
        Assert.IsFalse(ModLoader.Instance.NPCUnitDatabase["OblivionWarden"].unitTags.Contains("Immovable"), "레거시 문자열 Immovable 태그는 제거되어야 합니다.");

        string[] expectedBattles =
        {
            "Act1_Battle_Early_A", "Act1_Battle_Early_B",
            "Act1_Battle_Late_C", "Act1_Battle_Late_D",
            "Act1_Elite_A", "Act1_Elite_B",
            "Act1_Boss_Centaur"
        };

        Assert.AreEqual(7, ModLoader.Instance.BattleDatabase.Count, "1막 조우 풀은 정확히 7종이어야 합니다.");
        foreach (string battleId in expectedBattles)
        {
            Assert.IsTrue(ModLoader.Instance.BattleDatabase.TryGetValue(battleId, out BattleData battle), $"전투 '{battleId}'가 로드되어야 합니다.");
            Assert.GreaterOrEqual(battle.monsterNames.Count, 3);
        }
    }

    // =========================================================================
    // 2. 적 고유 패시브 및 기믹 검증 (방패병 전면 -30%, 점액 산성 장판, 거한 제자리 충돌, 처형귀 순간이동)
    // =========================================================================
    [Test]
    public void Act1Enemies_PassivesAndMechanics_WorkCorrectly()
    {
        GameMap map = CreateGridMap(7, 7);

        // 2-1. 기억을 잃은 방패병: 전면 3방향 피격 -30%, 배후 1.5배
        Character player = CreateUnit("Player", CharacterFaction.Player, map.GetTile(new Vector2Int(2, 3)));
        player.characterMove.SetFacingDirection(LookDirection.East, true);

        NPCUnitData shieldData = ModLoader.Instance.NPCUnitDatabase["AmnesiacShieldbearer"];
        Character shieldEnemy = CreateUnit("ShieldEnemy", CharacterFaction.Enemy, map.GetTile(new Vector2Int(3, 3)), shieldData.characterStat);
        shieldEnemy.characterMove.SetFacingDirection(LookDirection.West, true); // 플레이어 정면 응시
        NPCUnitController shieldCtrl = new NPCUnitController(shieldEnemy, shieldData);
        _disposables.Add(shieldCtrl);

        DamageInfo frontHit = shieldEnemy.TakeDamage(new DamageInfo(player, shieldEnemy, 20f, DamageFlag.Normal));
        Assert.AreEqual(14f, frontHit.finalDamageAmount, 0.01f, "기억을 잃은 방패병은 정면 피격 시 -30%(20 -> 14)가 적용되어야 합니다.");

        // 2-2. 망각의 점액: 사망 시 6초 산성 장판(피해 4 + 이동력 -1 감속) 생성 및 6초 후 만료
        NPCUnitData slimeData = ModLoader.Instance.NPCUnitDatabase["OblivionSlime"];
        Tile slimeTile = map.GetTile(new Vector2Int(4, 3));
        Character slime = CreateUnit("Slime", CharacterFaction.Enemy, slimeTile, slimeData.characterStat);
        NPCUnitController slimeCtrl = new NPCUnitController(slime, slimeData);
        _disposables.Add(slimeCtrl);

        slime.TakeDamage(new DamageInfo(player, slime, 50f, DamageFlag.Normal));
        Assert.IsTrue(slime.isDead);
        Assert.AreEqual(1, slimeTile.activeZones.Count, "망각의 점액 사망 시 산성 장판이 생성되어야 합니다.");

        float hpBeforeZone = player.curHealth;
        int moveBeforeZone = player.curMoveRange;
        slimeTile.NotifyUnitEntered(player);
        Assert.AreEqual(hpBeforeZone - 4f, player.curHealth, 0.01f, "산성 장판 진입 시 피해 4를 입어야 합니다.");
        Assert.AreEqual(moveBeforeZone - 1, player.curMoveRange, "산성 장판 진입 시 이동력이 1 감소해야 합니다.");

        map.TickTimedZones(6.1f);
        Assert.AreEqual(0, slimeTile.activeZones.Count, "산성 장판은 6초 경과 후 만료 제거되어야 합니다.");

        // 2-3. 망각의 거한: Large UnitTag -> Immovable 상시 버프 자동 부여 -> 밀려나지 않고 제자리 벽 충돌 피해 발동
        NPCUnitData wardenData = ModLoader.Instance.NPCUnitDatabase["OblivionWarden"];
        Tile wardenTile = map.GetTile(new Vector2Int(5, 3));
        Character warden = CreateUnit("Warden", CharacterFaction.Enemy, wardenTile, wardenData.characterStat);
        NPCUnitController wardenCtrl = new NPCUnitController(warden, wardenData);
        _disposables.Add(wardenCtrl);

        Assert.IsTrue(warden.HasUnitTag("Large"), "망각의 거한은 Large UnitTag가 부착되어야 합니다.");
        Assert.AreEqual(1, warden.AttachedUnitTags.Count, "망각의 거한의 런타임 UnitTag 인스턴스는 Large 1개여야 합니다.");
        Assert.IsTrue(warden.effectManager.HasEffect("Immovable"), "Large UnitTag 초기화 시 Immovable 상시 버프가 자동 부여되어야 합니다.");
        Assert.IsTrue(warden.IsKnockbackImmune, "Immovable 상시 버프 보유 시 IsKnockbackImmune이 true여야 합니다.");
        Effect immovable = warden.effectManager.GetEffect("Immovable");
        Assert.IsTrue(immovable.Data.isPermanent, "Immovable 버프는 isPermanent=true여야 합니다.");
        Assert.AreEqual(EffectClockType.Event, immovable.Data.clockType, "Immovable 버프는 clockType=Event여야 합니다.");
        Assert.AreEqual(EffectType.Buff, immovable.Data.effectType, "Immovable 버프는 effectType=Buff여야 합니다.");
        Assert.AreEqual("부동", immovable.Data.LocalizedName);

        float wardenHpBefore = warden.curHealth;
        bool collided = warden.KnockbackFrom(player, 2, 20f);
        Assert.IsTrue(collided);
        Assert.AreSame(wardenTile, warden.characterMove.GetCurrentTile(), "망각의 거한은 넉백에 밀려나지 않아야 합니다.");
        Assert.AreEqual(wardenHpBefore - 10f, warden.curHealth, 0.01f, "망각의 거한은 제자리 벽 충돌 피해(50% = 10)를 받아야 합니다.");

        // 2-4. 그림자 처형귀: 턴 시작 시 플레이어 정후면 1칸 빈 타일로 순간이동
        NPCUnitData stalkerData = ModLoader.Instance.NPCUnitDatabase["ShadowStalker"];
        Character stalker = CreateUnit("Stalker", CharacterFaction.Enemy, map.GetTile(new Vector2Int(5, 5)), stalkerData.characterStat);
        NPCUnitController stalkerCtrl = new NPCUnitController(stalker, stalkerData);
        _disposables.Add(stalkerCtrl);

        Tile expectedBackTile = map.GetDirectBackTile(player, stalker);
        Assert.IsNotNull(expectedBackTile);
        CombatEventDispatcher.DispatchTurnStart(stalker.eventBus);
        Assert.AreSame(expectedBackTile, stalker.characterMove.GetCurrentTile(), "그림자 처형귀는 턴 시작 시 플레이어 정후면으로 순간이동해야 합니다.");
    }

    // =========================================================================
    // 3. 1막 보스(황금빛 켄타우로스 장군): 2페이즈 전환(강제 컷 없음, 장애물 파괴, 외곽 화염 장판, Intent 재설정)
    // =========================================================================
    [Test]
    public void Act1Boss_CentaurGeneral_Phase2TransitionAndOneShotSkip()
    {
        GameMap map = CreateGridMap(5, 5);
        Tile interiorObstacleTile = map.GetTile(new Vector2Int(2, 2));
        interiorObstacleTile.terrainType = TerrainType.Obstacle;

        Character player = CreateUnit("Player", CharacterFaction.Player, map.GetTile(new Vector2Int(1, 2)));
        NPCUnitData bossData = ModLoader.Instance.NPCUnitDatabase["GoldenCentaurGeneral"];
        Character boss = CreateUnit("Boss", CharacterFaction.Enemy, map.GetTile(new Vector2Int(3, 2)), bossData.characterStat);
        NPCUnitController bossCtrl = new NPCUnitController(boss, bossData);
        _disposables.Add(bossCtrl);

        Assert.AreEqual(1, bossCtrl.CurrentPhase);

        // HP 50% 이하(120 이하)로 감소시키되 생존 -> 2페이즈 전환 + 내부 장애물 파괴 + 외곽 장판 생성 + 2페이즈 Intent 즉시 재설정
        boss.TakeDamage(new DamageInfo(player, boss, 130f, DamageFlag.Normal));
        Assert.IsFalse(boss.isDead);
        Assert.AreEqual(2, bossCtrl.CurrentPhase, "HP 50% 이하 생존 시 2페이즈로 전환되어야 합니다.");
        Assert.AreEqual(TerrainType.Walkable, interiorObstacleTile.terrainType, "2페이즈 전환 시 내부 장애물이 파괴되어야 합니다.");
        Assert.Greater(map.GetTile(new Vector2Int(0, 0)).activeZones.Count, 0, "2페이즈 전환 시 외곽 테두리에 지속 화염 장판이 생성되어야 합니다.");
        Assert.AreEqual("적_유성창 투척", bossCtrl.CurrentIntent.cardId, "2페이즈 전환 직후 Intent가 2페이즈 패턴으로 즉시 재설정되어야 합니다.");

        // HP 50% 강제 컷 없음: 단발 300딜로 즉사 시 2페이즈 스킵하고 그대로 처치
        Character boss2 = CreateUnit("Boss2", CharacterFaction.Enemy, map.GetTile(new Vector2Int(3, 3)), bossData.characterStat);
        NPCUnitController bossCtrl2 = new NPCUnitController(boss2, bossData);
        _disposables.Add(bossCtrl2);
        boss2.TakeDamage(new DamageInfo(player, boss2, 300f, DamageFlag.Normal));
        Assert.IsTrue(boss2.isDead);
        Assert.AreEqual(1, bossCtrl2.CurrentPhase, "단발 폭딜 처치 시 HP 50% 강제 컷 없이 2페이즈를 스킵해야 합니다.");
    }

    // =========================================================================
    // 4. ExploreMapManager 조우 풀 엄격 분리 및 15층 내 전투 6~7회 비중 검증
    // =========================================================================
    [Test]
    public void ExploreMapManager_SeparatesEncounterPoolsAndCompressesCombatRatio()
    {
        ExploreMapManager manager = new ExploreMapManager();

        float totalAvgCombatsAcrossTrials = 0f;
        const int trials = 20;

        for (int t = 0; t < trials; t++)
        {
            manager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: false);

            // 1. 모든 전투 노드의 조우 풀 엄격 분리 검증
            for (int f = 0; f < manager.MapData.floors.Count; f++)
            {
                foreach (ExploreNode node in manager.MapData.floors[f].nodes)
                {
                    EncounterData enc = node.encounterData;
                    if (!enc.encountType.IsCombat()) continue;

                    Assert.IsTrue(ModLoader.Instance.BattleDatabase.TryGetValue(enc.battleDataId, out BattleData battle),
                        $"전투 노드(floor={f}, type={enc.encountType})의 battleDataId '{enc.battleDataId}'가 유효해야 합니다.");

                    if (enc.encountType == EncountType.Battle)
                    {
                        Assert.AreEqual("Battle", battle.encountType);
                        if (f <= 5)
                            Assert.LessOrEqual(battle.battleAppearLevel, 1, $"초반(1~5층) 일반 전투에 초반 풀만 배정되어야 합니다: {battle.battleId}");
                        else
                            Assert.GreaterOrEqual(battle.battleAppearLevel, 2, $"중후반(6~14층) 일반 전투에 중후반 풀만 배정되어야 합니다: {battle.battleId}");
                    }
                    else if (enc.encountType == EncountType.Elite)
                    {
                        Assert.AreEqual("Elite", battle.encountType, $"엘리트 노드에 엘리트 풀만 배정되어야 합니다: {battle.battleId}");
                    }
                    else if (enc.encountType == EncountType.Boss)
                    {
                        Assert.AreEqual("Boss", battle.encountType, $"보스 노드에 보스 풀만 배정되어야 합니다: {battle.battleId}");
                    }
                }
            }

            // 2. 층별 기대 전투 수 합산 (0~14층 경로 평균 전투 수)
            float expectedCombats = 0f;
            for (int f = 0; f < manager.MapData.floors.Count; f++)
            {
                List<ExploreNode> nodes = manager.MapData.floors[f].nodes;
                int combatNodes = 0;
                for (int n = 0; n < nodes.Count; n++)
                {
                    if (nodes[n].encounterData.encountType.IsCombat()) combatNodes++;
                }
                expectedCombats += (float)combatNodes / Mathf.Max(1, nodes.Count);
            }
            totalAvgCombatsAcrossTrials += expectedCombats;
        }

        float avgCombats = totalAvgCombatsAcrossTrials / trials;
        Assert.GreaterOrEqual(avgCombats, 5.5f, $"15층 경로 평균 전투 수가 너무 낮습니다: {avgCombats:F2}");
        Assert.LessOrEqual(avgCombats, 7.5f, $"15층 경로 평균 전투 수가 목표(6~7회)를 초과했습니다: {avgCombats:F2}");
    }

    // =========================================================================
    // 5. 적_전투 포효: Strength +2, 방어도, MoveBoost(시전 턴 유지 -> 다음 턴 +1 -> 만료) 검증
    // =========================================================================
    [Test]
    public void EnemyBattleRoar_AppliesStrengthShieldAndNextTurnMoveBoostWithoutException()
    {
        GameMap map = CreateGridMap(5, 5);
        NPCUnitData chargerData = ModLoader.Instance.NPCUnitDatabase["FrenziedCharger"];
        Character charger = CreateUnit("FrenziedCharger", CharacterFaction.Enemy, map.GetTile(new Vector2Int(2, 2)), chargerData.characterStat);
        int baseMoveRange = charger.curCharacterStat.moveRange;

        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("적_전투 포효", out CardData roarData));
        Assert.IsTrue(ModLoader.Instance.EffectDatabase.TryGetValue("MoveBoost", out EffectData moveBoostData));
        Assert.AreEqual(EffectType.Buff, moveBoostData.effectType);
        Assert.AreEqual(EffectClockType.Turn, moveBoostData.clockType);
        Assert.IsFalse(moveBoostData.isPermanent);

        Card roarCard = ModObjectFactory.CreateCard(roarData, charger);
        Assert.IsNotNull(roarCard);
        try
        {
            int updatedNotifications = 0;
            charger.effectManager.OnEffectStacked += (eff) =>
            {
                if (eff != null && eff.Data != null && eff.Data.effectName == "MoveBoost")
                {
                    updatedNotifications++;
                }
            };

            int expectedShield = Mathf.RoundToInt(roarCard.GetEffectiveValue("shield"));
            Assert.DoesNotThrow(() => roarCard.Execute(new CardInfo(charger, roarCard)));

            // 시전 직후: Strength +2, 방어도 {shield}, MoveBoost 2스택 부여 및 시전 턴 curMoveRange 즉시 미증가
            Effect strength = charger.effectManager.GetEffect("Strength");
            Assert.IsNotNull(strength, "적_전투 포효 시전 후 Strength가 부여되어야 합니다.");
            Assert.AreEqual(2, strength.currentStack);
            Assert.AreEqual(expectedShield, charger.shield, 0.01f, "적_전투 포효 시전 후 방어도가 부여되어야 합니다.");

            Effect moveBoost = charger.effectManager.GetEffect("MoveBoost");
            Assert.IsNotNull(moveBoost, "적_전투 포효 시전 후 MoveBoost가 부여되어야 합니다.");
            Assert.AreEqual(2, moveBoost.currentStack, "시전 직후 MoveBoost는 2스택이어야 합니다.");
            Assert.AreEqual(baseMoveRange, charger.curMoveRange, "시전한 현재 턴 잔여 이동력(curMoveRange)은 즉시 증가하지 않아야 합니다.");
            Assert.AreEqual(baseMoveRange + 1, charger.curCharacterStat.moveRange, "MoveBoost의 Permanent 모디파이어로 기본 이동력이 +1 반영되어야 합니다.");
            Assert.AreEqual("이동력이 1 증가합니다. (2턴 지속)", moveBoost.GetDescription());

            // 시전 턴 종료: 2 -> 1 유지 및 UI 갱신 알림 발생
            CombatEventDispatcher.DispatchTurnEnd(charger.eventBus);
            Assert.AreSame(moveBoost, charger.effectManager.GetEffect("MoveBoost"), "시전 턴 종료 시 MoveBoost가 유지되어야 합니다.");
            Assert.AreEqual(1, moveBoost.currentStack, "시전 턴 종료 시 MoveBoost 스택이 2 -> 1로 감소해야 합니다.");
            Assert.AreEqual(1, updatedNotifications, "시전 턴 종료 시 NotifyEffectUpdated 알림이 발생해야 합니다.");
            Assert.AreEqual(baseMoveRange + 1, charger.curCharacterStat.moveRange);

            // 다음 자기 턴 시작: ResetMoveStat()로 이동력 +1 실제 적용
            charger.ResetMoveStat();
            Assert.AreEqual(baseMoveRange + 1, charger.curMoveRange, "다음 자기 턴 시작 시 이동력 +1이 실제 적용되어야 합니다.");

            // 다음 자기 턴 종료: 1 -> 0 만료·제거 및 모디파이어 해제
            CombatEventDispatcher.DispatchTurnEnd(charger.eventBus);
            Assert.IsNull(charger.effectManager.GetEffect("MoveBoost"), "다음 턴 종료 시 MoveBoost가 제거되어야 합니다.");
            Assert.AreEqual(baseMoveRange, charger.curCharacterStat.moveRange, "MoveBoost 만료 후 기본 이동력이 원래대로 복원되어야 합니다.");

            // 그 다음 턴 시작: 기본 이동력 복원 확인
            charger.ResetMoveStat();
            Assert.AreEqual(baseMoveRange, charger.curMoveRange, "만료 이후 다음 턴 시작 시 기본 이동력으로 복원되어야 합니다.");
        }
        finally
        {
            roarCard.Dispose();
        }
    }

    // =========================================================================
    // 6. [197-2] 위협 거리 기반 방어/버프 플랜 개편 및 결정론 RNG 검증
    // =========================================================================
    private sealed class StubUnitController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public StubUnitController(Character character) => controlledCharacter = character;
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    [Test]
    public void OutOfThreatRange_DefendAndBuffPlans_AdvanceOrAttackInsteadOfStationaryShield()
    {
        GameMap map = CreateGridMap(10, 5);
        Character player = CreateUnit("Player", CharacterFaction.Player, map.GetTile(new Vector2Int(8, 2)));
        StubUnitController playerCtrl = new StubUnitController(player);

        GameObject runGo = Track(new GameObject("RunManager_197_2"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        BattleManager bm = new BattleManager();
        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public)?.SetValue(runManager, bm);
        SetStaticAutoProperty<RunManager>("instance", runManager);

        try
        {
            // 6-1. OblivionMinion: 원거리(dist > 3)에서 시드 100회 모두 "적_녹슨 검격", 근접(dist <= 3)에서 시드 결정론적 방어 발동
            NPCUnitData minionData = ModLoader.Instance.NPCUnitDatabase["OblivionMinion"];
            Tile minionStart = map.GetTile(new Vector2Int(0, 2));
            Character minion = CreateUnit("Minion", CharacterFaction.Enemy, minionStart, minionData.characterStat);
            NPCUnitController minionCtrl = new NPCUnitController(minion, minionData);
            _disposables.Add(minionCtrl);

            bm.InitBattle(new List<ICharacterController> { playerCtrl }, new List<ICharacterController> { minionCtrl });
            bm.StartCombat();

            minionCtrl.SetRandomSeed(42);
            for (int i = 0; i < 100; i++)
            {
                minionCtrl.EvaluateNextIntent();
                Assert.AreEqual("적_녹슨 검격", minionCtrl.CurrentIntent.cardId, "교전 거리 밖에서는 적_허술한 방어를 선택하면 안 됩니다.");
            }

            minion.characterMove.SetCurrentTile(map.GetTile(new Vector2Int(6, 2))); // dist = 2 <= 3
            minionCtrl.SetRandomSeed(12345);
            List<string> seq1 = new List<string>();
            bool sawDefend = false;
            for (int i = 0; i < 40; i++)
            {
                minionCtrl.EvaluateNextIntent();
                seq1.Add(minionCtrl.CurrentIntent.cardId);
                if (minionCtrl.CurrentIntent.cardId == "적_허술한 방어") sawDefend = true;
            }
            Assert.IsTrue(sawDefend, "근접 교전 거리(dist <= 3)에서는 결정론 시드 RNG로 적_허술한 방어가 발동해야 합니다.");

            minionCtrl.SetRandomSeed(12345);
            for (int i = 0; i < 40; i++)
            {
                minionCtrl.EvaluateNextIntent();
                Assert.AreEqual(seq1[i], minionCtrl.CurrentIntent.cardId, "동일 시드 재실행 시 OblivionMinion 행동 결정이 동일해야 합니다.");
            }

            bm.ClearBattle();
            Tile minionCurTile = minion.characterMove.GetCurrentTile();
            if (minionCurTile != null && ReferenceEquals(minionCurTile.occupyingCharacter, minion))
            {
                minionCurTile.occupyingCharacter = null;
            }

            // 6-2. OblivionWarden: 1턴에 적_위압의 태세가 아닌 적_거인의 휩쓸기, 태세 차례 중거리 전진 시전 / 초원거리 유예
            NPCUnitData wardenData = ModLoader.Instance.NPCUnitDatabase["OblivionWarden"];
            Character warden = CreateUnit("Warden", CharacterFaction.Enemy, map.GetTile(new Vector2Int(0, 2)), wardenData.characterStat);
            NPCUnitController wardenCtrl = new NPCUnitController(warden, wardenData);
            _disposables.Add(wardenCtrl);

            bm.InitBattle(new List<ICharacterController> { playerCtrl }, new List<ICharacterController> { wardenCtrl });
            bm.StartCombat();

            wardenCtrl.EvaluateNextIntent();
            Assert.AreEqual("적_거인의 휩쓸기", wardenCtrl.CurrentIntent.cardId, "OblivionWarden 1턴은 적_위압의 태세가 아니라 적_거인의 휩쓸기여야 합니다.");

            InvokePrivateMethod(wardenCtrl, "InvokeLuaLifecycleCallback", "OnCardExecuted", "적_거인의 휩쓸기");
            // dist = 8 > 5 -> 초원거리에서는 방어 유예 후 접근 공격
            wardenCtrl.EvaluateNextIntent();
            Assert.AreEqual("적_거인의 휩쓸기", wardenCtrl.CurrentIntent.cardId, "초원거리(dist > 5)에서는 적_위압의 태세를 유예하고 접근해야 합니다.");

            // dist = 4 (4~5) -> 전진 이동 후 시전(advanceBeforeCast = true)
            warden.characterMove.SetCurrentTile(map.GetTile(new Vector2Int(4, 2)));
            wardenCtrl.EvaluateNextIntent();
            Assert.AreEqual("적_위압의 태세", wardenCtrl.CurrentIntent.cardId);
            Assert.IsTrue(wardenCtrl.CurrentIntent.requiresMove, "중거리(dist=4~5)의 적_위압의 태세는 전진 후 시전이어야 합니다.");
            Assert.AreNotEqual(map.GetTile(new Vector2Int(4, 2)), wardenCtrl.CurrentIntent.plannedMoveTile);

            bm.ClearBattle();
            Tile wardenCurTile = warden.characterMove.GetCurrentTile();
            if (wardenCurTile != null && ReferenceEquals(wardenCurTile.occupyingCharacter, warden))
            {
                wardenCurTile.occupyingCharacter = null;
            }

            // 6-3. FrenziedCharger: 적_전투 포효 원거리 시 전진 이동(EnemyMoveAction) 선적재 후 시전
            NPCUnitData chargerData = ModLoader.Instance.NPCUnitDatabase["FrenziedCharger"];
            Character charger = CreateUnit("Charger", CharacterFaction.Enemy, map.GetTile(new Vector2Int(2, 2)), chargerData.characterStat);
            NPCUnitController chargerCtrl = new NPCUnitController(charger, chargerData);
            _disposables.Add(chargerCtrl);

            bm.InitBattle(new List<ICharacterController> { playerCtrl }, new List<ICharacterController> { chargerCtrl });
            bm.StartCombat();

            InvokePrivateMethod(chargerCtrl, "InvokeLuaLifecycleCallback", "OnCardExecuted", "적_무모한 돌진");
            InvokePrivateMethod(chargerCtrl, "InvokeLuaLifecycleCallback", "OnCardExecuted", "적_무모한 돌진");
            chargerCtrl.EvaluateNextIntent();
            Assert.AreEqual("적_전투 포효", chargerCtrl.CurrentIntent.cardId);
            Assert.IsTrue(chargerCtrl.CurrentIntent.requiresMove, "원거리(dist > 3)의 적_전투 포효는 전진 이동을 동반해야 합니다.");

            charger.curStamina = charger.curCharacterStat.maxStamina;
            bm.RequestTurnStart(charger);
            ActionQueueManager aqm = ActionQueueManager.Instance;
            BattleAction currentAct = typeof(ActionQueueManager).GetField("_currentAction", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(aqm) as BattleAction;
            Assert.IsInstanceOf<EnemyMoveAction>(currentAct, "원거리 적_전투 포효 시 EnemyMoveAction이 선적재되어야 합니다.");
            aqm.ClearQueue(invokeCanceled: true);

            bm.ClearBattle();
            Tile chargerCurTile = charger.characterMove.GetCurrentTile();
            if (chargerCurTile != null && ReferenceEquals(chargerCurTile.occupyingCharacter, charger))
            {
                chargerCurTile.occupyingCharacter = null;
            }

            // 6-4. GoldenCentaurGeneral: 1페이즈 적_황금 진영 원거리 전진, 2페이즈 적_유성창 투척 무이동 유지
            NPCUnitData bossData = ModLoader.Instance.NPCUnitDatabase["GoldenCentaurGeneral"];
            Character boss = CreateUnit("Centaur", CharacterFaction.Enemy, map.GetTile(new Vector2Int(1, 2)), bossData.characterStat);
            NPCUnitController bossCtrl = new NPCUnitController(boss, bossData);
            _disposables.Add(bossCtrl);

            bm.InitBattle(new List<ICharacterController> { playerCtrl }, new List<ICharacterController> { bossCtrl });
            bm.StartCombat();

            InvokePrivateMethod(bossCtrl, "InvokeLuaLifecycleCallback", "OnCardExecuted", "적_기마 돌진");
            InvokePrivateMethod(bossCtrl, "InvokeLuaLifecycleCallback", "OnCardExecuted", "적_황금 창 찌르기");
            bossCtrl.EvaluateNextIntent();
            Assert.AreEqual("적_황금 진영", bossCtrl.CurrentIntent.cardId);
            Assert.IsTrue(bossCtrl.CurrentIntent.requiresMove, "1페이즈 원거리(dist > 4)의 적_황금 진영은 전진 후 시전이어야 합니다.");

            // 2페이즈 전환 -> 적_유성창 투척은 원거리에서도 무이동 유지
            boss.TakeDamage(new DamageInfo(player, boss, 130f, DamageFlag.HPLoss));
            Assert.AreEqual(2, bossCtrl.CurrentPhase);
            Assert.AreEqual("적_유성창 투척", bossCtrl.CurrentIntent.cardId);
            Assert.IsFalse(bossCtrl.CurrentIntent.requiresMove, "보스 2페이즈 적_유성창 투척은 원거리 무이동 폭격 의도를 유지해야 합니다.");

            bm.ClearBattle();
            Tile bossCurTile = boss.characterMove.GetCurrentTile();
            if (bossCurTile != null && ReferenceEquals(bossCurTile.occupyingCharacter, boss))
            {
                bossCurTile.occupyingCharacter = null;
            }
        }
        finally
        {
            bm.Dispose();
            if (ActionQueueManager.HasInstance)
            {
                UnityEngine.Object.DestroyImmediate(ActionQueueManager.Instance.gameObject);
            }
        }
    }

    // =========================================================================
    // 7. [197-3 / 198] 적 체급별 정수 maxStamina(6/8/10/12)·regen 차등 밸런싱 및 카드 코스트 정합성 검증
    // =========================================================================
    [Test]
    public void Act1Enemies_TieredStaminaAndCardCosts_PreventExcessiveCarryoverAndMatchTimeline()
    {
        var expectedEnemies = new Dictionary<string, (float maxStam, float regen, string[] cards)>
        {
            ["OblivionMinion"]       = (6f,  1.8f, new[] { "적_녹슨 검격", "적_허술한 방어" }),
            ["OblivionThrower"]      = (6f,  1.8f, new[] { "적_뼈 투창", "적_출혈 뼈 투창", "적_후퇴 투척" }),
            ["OblivionSlime"]        = (6f,  1.5f, new[] { "적_점액 뿌리기" }),
            ["AmnesiacShieldbearer"] = (8f,  2.5f, new[] { "적_방패 밀어내기", "적_진형 수호" }),
            ["DesertRaiderSpearman"] = (8f,  2.6f, new[] { "적_관통 투창", "적_창대 후퇴격" }),
            ["FrenziedCharger"]      = (8f,  2.6f, new[] { "적_무모한 돌진", "적_전투 포효" }),
            ["OblivionWarden"]       = (10f, 3f,   new[] { "적_위압의 태세", "적_거인의 휩쓸기", "적_대지 분쇄" }),
            ["ShadowStalker"]        = (10f, 4f,   new[] { "적_배후 일섬", "적_연속 베기" }),
            ["GoldenCentaurGeneral"] = (12f, 3.8f, new[] { "적_황금 진영", "적_황금 창 찌르기", "적_기마 돌진", "적_유성창 투척", "적_폭주 회전 베기", "적_강화 기마 돌진" })
        };

        Character player = CreateUnit("Player_Balance", CharacterFaction.Player, null, new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 12f,
            staminaRegenPerSecond = 4f,
            moveRange = 3
        });
        StubUnitController playerCtrl = new StubUnitController(player);
        TimelinePredictor predictor = new TimelinePredictor();
        List<TimelineEntry> entries = new List<TimelineEntry>();

        int verifiedCardCount = 0;
        foreach (var kvp in expectedEnemies)
        {
            string unitId = kvp.Key;
            float expMax = kvp.Value.maxStam;
            float expRegen = kvp.Value.regen;

            Assert.IsTrue(ModLoader.Instance.NPCUnitDatabase.TryGetValue(unitId, out NPCUnitData unitData));
            Assert.AreEqual(expMax, unitData.characterStat.maxStamina, 0.001f, $"{unitId} maxStamina 불일치");
            Assert.AreEqual(expRegen, unitData.characterStat.staminaRegenPerSecond, 0.001f, $"{unitId} staminaRegenPerSecond 불일치");
            Assert.GreaterOrEqual(unitData.characterStat.maxStamina, Character.MinMaxStamina);
            Assert.GreaterOrEqual(unitData.characterStat.staminaRegenPerSecond, Character.MinStaminaRegenPerSecond);

            Character enemy = CreateUnit($"Enemy_{unitId}", CharacterFaction.Enemy, null, unitData.characterStat);
            StubUnitController enemyCtrl = new StubUnitController(enemy);

            // 1. 첫 턴(0 -> Max) 도달 시간 검증: 풀턴 플레이어(3.00s) 대비 ShadowStalker 제외 >= 3.00s
            player.curStamina = 0f;
            enemy.curStamina = 0f;
            predictor.Predict(
                new List<ICharacterController> { playerCtrl },
                new List<ICharacterController> { enemyCtrl },
                currentTurnController: null,
                entries);

            TimelineEntry playerEntry = entries.Find(e => ReferenceEquals(e.character, player));
            TimelineEntry enemyEntry = entries.Find(e => ReferenceEquals(e.character, enemy));
            Assert.AreEqual(3.0f, playerEntry.timeUntilTurn, 0.001f);

            if (unitId == "ShadowStalker")
            {
                Assert.Less(enemyEntry.timeUntilTurn, playerEntry.timeUntilTurn, "ShadowStalker는 고기동 특화로 플레이어보다 먼저 도달해야 합니다.");
            }
            else
            {
                Assert.GreaterOrEqual(enemyEntry.timeUntilTurn, playerEntry.timeUntilTurn - 0.001f,
                    $"{unitId} 첫 턴 도달 시간({enemyEntry.timeUntilTurn:F2}s)이 풀턴 플레이어(3.00s)보다 빨라서는 안 됩니다.");
            }

            // 2. 소속 적 카드 코스트(65%~90%, <= maxStamina) 및 50% 이월 다음 턴 회전 시간 검증
            foreach (string cardId in kvp.Value.cards)
            {
                Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData cardData), $"카드 '{cardId}' 누락");
                float cost = cardData.stamina;
                float ratio = cost / expMax;
                Assert.LessOrEqual(cost, expMax, $"{unitId} 카드 '{cardId}' 코스트({cost})가 maxStamina({expMax})를 초과했습니다.");
                Assert.GreaterOrEqual(ratio, 0.65f, $"{unitId} 카드 '{cardId}' 코스트 비율({ratio:P1})이 65% 미만입니다.");
                Assert.LessOrEqual(ratio, 0.90f, $"{unitId} 카드 '{cardId}' 코스트 비율({ratio:P1})이 90% 초과입니다.");

                enemy.curStamina = Mathf.FloorToInt((expMax - cost) * 0.5f);
                predictor.Predict(
                    new List<ICharacterController> { playerCtrl },
                    new List<ICharacterController> { enemyCtrl },
                    currentTurnController: null,
                    entries);
                TimelineEntry afterCarry = entries.Find(e => ReferenceEquals(e.character, enemy));
                if (unitId == "ShadowStalker")
                {
                    Assert.Less(afterCarry.timeUntilTurn, 2.50f, "ShadowStalker는 1장 시전 후에도 고기동 회전을 유지해야 합니다.");
                }
                else
                {
                    Assert.GreaterOrEqual(afterCarry.timeUntilTurn, 2.60f,
                        $"{unitId} 카드 '{cardId}' 시전+50% 이월 후 회전 시간({afterCarry.timeUntilTurn:F2}s)이 지나치게 빠릅니다.");
                }

                verifiedCardCount++;
            }
        }

        Assert.AreEqual(23, verifiedCardCount, "적 카드 23종 전수가 검증되어야 합니다.");
    }
}
