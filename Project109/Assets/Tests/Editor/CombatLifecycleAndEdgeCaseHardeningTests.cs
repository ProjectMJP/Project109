using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using EventStructs;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 카드 [104] 전투 초기화 순서·돌진 CC 차단 및 도메인 엣지 케이스 보강 회귀 테스트입니다.
/// </summary>
[TestFixture]
public class CombatLifecycleAndEdgeCaseHardeningTests
{
    private const int TestSaveSlot = 94;

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<Card> _createdCards = new List<Card>();
    private GameSceneManager _backupGsm;
    private RunManager _backupRunManager;
    private GameMap _backupGameMap;
    private GameItemRewardManager _backupRewardManager;

    [SetUp]
    public void SetUp()
    {
        _backupGsm = GameSceneManager.instance;
        _backupRunManager = RunManager.instance;
        _backupGameMap = GameMap.current;
        _backupRewardManager = GameItemRewardManager.instance;
        SaveSystem.DeleteSaveFile(TestSaveSlot);
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        for (int i = 0; i < _createdCards.Count; i++)
        {
            if (_createdCards[i] != null && !_createdCards[i].IsDisposed)
            {
                _createdCards[i].Dispose();
            }
        }
        _createdCards.Clear();

        for (int i = 0; i < _createdPlayers.Count; i++)
        {
            if (_createdPlayers[i] != null)
            {
                _createdPlayers[i].Dispose();
            }
        }
        _createdPlayers.Clear();

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticBackingField<GameSceneManager>("instance", _backupGsm);
        SetStaticBackingField<RunManager>("instance", _backupRunManager);
        SetStaticBackingField<GameMap>("current", _backupGameMap);
        SetStaticBackingField<GameItemRewardManager>("instance", _backupRewardManager);
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private static void SetStaticBackingField<TOwner>(string propertyName, object value)
    {
        FieldInfo field = typeof(TOwner).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{typeof(TOwner).Name}.{propertyName} 백킹 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private Character CreateCharacter(string name, CharacterFaction faction, float maxHp = 100f, float maxStamina = 100f)
    {
        GameObject go = Track(new GameObject(name));
        Character c = go.AddComponent<Character>();
        typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(c, null);
        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = maxStamina,
            staminaRegenPerSecond = 10f,
            moveRange = 3
        });
        return c;
    }

    private GameMap CreateGridMap(int cols, int rows)
    {
        GameObject tilePrefab = Track(new GameObject("TilePrefab_104"));
        tilePrefab.AddComponent<Tile>();
        tilePrefab.AddComponent<BoxCollider>();

        MapDataSO mapData = Track(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = cols;
        mapData.height = rows;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.cells = new List<CellData>();
        for (int x = 0; x < cols; x++)
        {
            for (int y = 0; y < rows; y++)
            {
                mapData.cells.Add(new CellData(new Vector2Int(x, y))
                {
                    terrainID = "Ground",
                    objectID = "Empty",
                    eventID = "Empty"
                });
            }
        }

        GameObject mapGo = Track(new GameObject("GameMap_104"));
        GameMap map = mapGo.AddComponent<GameMap>();
        map.prefabTile = tilePrefab;
        map.TileCreateByMapData(mapData);
        SetStaticBackingField<GameMap>("current", map);
        return map;
    }

    private sealed class StubBattleStartListener : IOnBattleStart
    {
        public int DrawPileCountAtBattleStart = -1;
        private readonly Player _player;

        public StubBattleStartListener(Player player)
        {
            _player = player;
        }

        public void OnBattleStart()
        {
            DrawPileCountAtBattleStart = _player != null && _player.battleDeck != null
                ? _player.battleDeck.drawPile.Count
                : -1;
        }
    }

    private sealed class StubController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public StubController(Character c) { controlledCharacter = c; }
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private sealed class ReentrantTestZone : ITileHazard
    {
        public string HazardId { get; }
        public Tile OccupiedTile { get; private set; }
        public bool IsActive { get; private set; } = true;
        public Character Owner => null;
        public HazardTargetFaction TargetFaction => HazardTargetFaction.All;
        public int EnterCount { get; private set; }
        private readonly Action<Character> _onEnterCallback;

        public ReentrantTestZone(string id, Action<Character> onEnterCallback = null)
        {
            HazardId = id;
            _onEnterCallback = onEnterCallback;
        }

        public bool CanAffect(Character unit) => unit != null && !unit.isDead;
        public void InitializeOnTile(Tile tile) { OccupiedTile = tile; }
        public void OnUnitEnter(Character unit)
        {
            EnterCount++;
            _onEnterCallback?.Invoke(unit);
        }
        public void OnUnitExit(Character unit) { }
        public bool TryRefresh(ITileHazard incoming) => false;
        public void Disarm() { IsActive = false; }
        public void Rearm() { IsActive = true; }
    }

    private sealed class AfterUseCardInspectListener : IOnAfterUseCard
    {
        public bool WasDisposedAtAfterUseCard = true;
        public int CallCount = 0;

        public void OnAfterUseCard(CardInfo info)
        {
            CallCount++;
            WasDisposedAtAfterUseCard = info == null || info.card == null || info.card.IsDisposed;
        }
    }

    private sealed class CancelMoveListener : IOnBeforeMove
    {
        public void OnBeforeMove(ref MoveInfo info)
        {
            info.isCanceled = true;
        }
    }

    // 1. RunManager.OnMapStateChanged(MapState.Battle): OnBattleStart 선행 초기화 및 EvaluateNextIntent 중복 미호출
    [Test]
    public void RunManager_OnMapStateChanged_Battle_InitializesBattleDeckBeforeSyncStartCombat_AndAvoidsDuplicateEvaluate()
    {
        Character playerChar = CreateCharacter("Player_InitOrder", CharacterFaction.Player);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);

        CardData slash = new CardData { cardName = "테스트_타격", displayName = "타격", cardType = "Attack", stamina = 20 };
        player.deck.AddCard(slash);

        StubBattleStartListener listener = new StubBattleStartListener(player);
        playerChar.eventBus.Add<IOnBattleStart>(listener);

        GameObject gsmGo = Track(new GameObject("GSM_InitOrder"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticBackingField<GameSceneManager>("instance", gsm);

        GameObject runGo = Track(new GameObject("RunManager_InitOrder"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticBackingField<RunManager>("instance", runManager);
        typeof(RunManager).GetProperty("battleManager").SetValue(runManager, new BattleManager());
        runManager.currentStage = new StageManager();

        Character enemyChar = CreateCharacter("Enemy_InitOrder", CharacterFaction.Enemy);
        int evalCount = 0;
        NPCUnitController enemyCtrl = new NPCUnitController(enemyChar, null);
        enemyCtrl.SetPhaseCardSelector(_ =>
        {
            evalCount++;
            return "테스트_타격";
        });
        int countBeforeBattleState = evalCount;
        List<ICharacterController> enemyList = (List<ICharacterController>)typeof(StageManager)
            .GetField("_currentEnemyControllers", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(runManager.currentStage);
        enemyList.Add(enemyCtrl);

        // UIManager 없이 동기 StartCombat 경로 진입
        runManager.OnMapStateChanged(MapState.Battle);

        Assert.AreEqual(1, listener.DrawPileCountAtBattleStart, "동기 StartCombat 시점에도 BattleDeck이 이미 초기화되어 있어야 합니다.");
        Assert.AreEqual(countBeforeBattleState, evalCount, "RunManager.OnMapStateChanged(Battle)에서 EvaluateNextIntent()를 중복 호출하면 안 됩니다.");

        enemyCtrl.Dispose();
        runManager.battleManager.Dispose();
    }

    // 2. DashTo / DashToTile / StartMoveCoroutine: Root·Stun·인접 6칸 봉쇄·벽 투과 폴백 차단 (onHalfway 미실행)
    [Test]
    public void DashToAndDashToTile_BlockedByRootStunWallOrSurrounded_DoesNotInvokeOnHalfway()
    {
        GameMap map = CreateGridMap(5, 5);
        Character caster = CreateCharacter("DashCaster", CharacterFaction.Player);
        Character target = CreateCharacter("DashTarget", CharacterFaction.Enemy);

        caster.characterMove.SetCurrentTile(map.GetTile(0, 2));
        target.characterMove.SetCurrentTile(map.GetTile(3, 2));

        // 2-A. Root 상태에서 DashTo / DashToTile 차단 및 onHalfway 미실행
        EffectData rootData = new EffectData { effectName = "Root", displayName = "속박", effectType = EffectType.Debuff, clockType = EffectClockType.Turn };
        caster.effectManager.AddEffect(caster, new Effect(rootData, null), 1, 1f);
        Assert.IsTrue(caster.IsRooted());

        bool halfwayCalled = false;
        bool completeCalled = false;
        Assert.IsFalse(caster.DashTo(target, () => halfwayCalled = true, () => completeCalled = true));
        Assert.IsFalse(halfwayCalled, "Root 상태에서 DashTo onHalfway가 실행되면 안 됩니다.");
        Assert.IsTrue(completeCalled);

        halfwayCalled = false;
        completeCalled = false;
        Assert.AreEqual(0, caster.DashToTile(map.GetTile(1, 2), () => halfwayCalled = true, () => completeCalled = true));
        Assert.IsFalse(halfwayCalled, "Root 상태에서 DashToTile onHalfway가 실행되면 안 됩니다.");
        Assert.IsTrue(completeCalled);

        caster.effectManager.ClearAllEffects();

        // 2-B. 벽으로 완전 분리된 타일로 DashToTile 시 벽 투과 폴백 금지 및 onHalfway 미실행
        for (int y = 0; y < 5; y++)
        {
            map.GetTile(2, y).terrainType = TerrainType.Wall;
        }
        halfwayCalled = false;
        completeCalled = false;
        Assert.AreEqual(0, caster.DashToTile(map.GetTile(4, 2), () => halfwayCalled = true, () => completeCalled = true));
        Assert.IsFalse(halfwayCalled, "A* 경로가 없는 벽 너머 타일로 돌진 시 onHalfway가 실행되면 안 됩니다.");
        Assert.IsTrue(completeCalled);
        Assert.AreEqual(map.GetTile(0, 2), caster.characterMove.GetCurrentTile(), "벽 투과 이동이 발생하면 안 됩니다.");

        // 벽 해제 후 2-C. 대상 인접 6칸 전부 봉쇄 시 DashTo onHalfway 미실행
        for (int y = 0; y < 5; y++)
        {
            map.GetTile(2, y).terrainType = TerrainType.Walkable;
        }
        Vector2Int tCoord = target.characterMove.GetCurrentTile().GetCoord();
        for (int dir = 0; dir < HexMath.DirectionCount; dir++)
        {
            HexMath.GetOddRNeighbor(tCoord.x, tCoord.y, dir, out int nx, out int ny);
            Tile neighbor = map.GetTile(nx, ny);
            if (neighbor != null)
            {
                neighbor.terrainType = TerrainType.Wall;
            }
        }
        halfwayCalled = false;
        completeCalled = false;
        Assert.IsFalse(caster.DashTo(target, () => halfwayCalled = true, () => completeCalled = true));
        Assert.IsFalse(halfwayCalled, "대상 인접 6칸이 모두 봉쇄되었을 때 onHalfway가 실행되면 안 됩니다.");
        Assert.IsTrue(completeCalled);

        // 2-D. StartMoveCoroutine에서 BeforeMove 취소 시 onHalfway 미실행
        caster.eventBus.Add<IOnBeforeMove>(new CancelMoveListener());
        halfwayCalled = false;
        completeCalled = false;
        MethodInfo startMoveMethod = typeof(CharacterMove).GetMethod("StartMoveCoroutine", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(startMoveMethod);
        IEnumerator routine = (IEnumerator)startMoveMethod.Invoke(
            caster.characterMove,
            new object[] { new List<Tile> { map.GetTile(1, 2) }, map.GetTile(1, 2), (Action)(() => completeCalled = true), MoveFlag.Normal, 2.5f, (Action)(() => halfwayCalled = true), false, false });
        while (routine.MoveNext()) { }
        Assert.IsFalse(halfwayCalled, "BeforeMove 취소 시 StartMoveCoroutine onHalfway가 실행되면 안 됩니다.");
        Assert.IsTrue(completeCalled);
    }

    // 3. Tile 재진입 스냅샷 격리 및 BattleManager.GetAllCombatants() 독립 스냅샷 검증
    [Test]
    public void TileZoneDispatch_And_BattleManagerGetAllCombatants_AreReentrantSafe()
    {
        GameMap map = CreateGridMap(3, 3);
        Tile tile = map.GetTile(1, 1);
        Character unit = CreateCharacter("ZoneWalker", CharacterFaction.Player);

        ReentrantTestZone zone2 = new ReentrantTestZone("Zone_Second");
        ReentrantTestZone zone1 = new ReentrantTestZone("Zone_First", u =>
        {
            // 첫 장판 발동 도중 동일 타일에서 재진입 Exit 호출 -> 외부 스냅샷이 오염되지 않아야 함
            tile.NotifyUnitExited(u);
        });

        tile.AddOrRefreshZone(zone1);
        tile.AddOrRefreshZone(zone2);

        tile.NotifyUnitEntered(unit);

        Assert.AreEqual(1, zone1.EnterCount);
        Assert.AreEqual(1, zone2.EnterCount, "재진입 NotifyUnitExited 이후에도 두 번째 장판이 누락 없이 발동되어야 합니다.");

        // BattleManager.GetAllCombatants() 독립 스냅샷 검증
        BattleManager bm = new BattleManager();
        Character enemy = CreateCharacter("SnapEnemy", CharacterFaction.Enemy);
        bm.InitBattle(new List<ICharacterController> { new StubController(unit) }, new List<ICharacterController> { new StubController(enemy) });

        IReadOnlyList<ICharacterController> outerSnapshot = bm.GetAllCombatants();
        Assert.AreEqual(2, outerSnapshot.Count);

        // 내부에서 전투원 목록 변동 + GetAllCombatants 재호출 시에도 outerSnapshot이 오염되지 않음
        bm.ClearBattle();
        IReadOnlyList<ICharacterController> innerSnapshot = bm.GetAllCombatants();
        Assert.AreEqual(0, innerSnapshot.Count);
        Assert.AreEqual(2, outerSnapshot.Count, "GetAllCombatants() 반환 컬렉션은 후속 호출/ClearBattle에 의해 변조되면 안 됩니다.");
        bm.Dispose();
    }

    // 4. Destroy 카드 Dispose 지연, PlayerDeck 이중 바인딩 차단, evolveCardId appliedMasteryId 정합화, GetEffectiveEffectAreaList 연결
    [Test]
    public void CardLifecycle_DeferredDispose_MasterDeckUnbound_EvolveMastery_AndEffectiveAoE()
    {
        GameMap map = CreateGridMap(5, 5);
        Character playerChar = CreateCharacter("CardLifecyclePlayer", CharacterFaction.Player);
        playerChar.characterMove.SetCurrentTile(map.GetTile(2, 2));
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);

        // 4-A. PlayerDeck 마스터 카드는 이벤트 버스 미바인딩, BattleDeck 복제본은 바인딩
        CardData baseCardData = new CardData
        {
            cardName = "테스트_바인딩카드",
            displayName = "바인딩카드",
            cardType = "Attack",
            targetType = "AreaSelf",
            stamina = 10,
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "Single", distance = 0 } },
            masteryOptions = new List<CardMasteryOptionData>
            {
                new CardMasteryOptionData
                {
                    masteryId = "Opt_AoE",
                    displayName = "광역 개조",
                    overrideEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "HexFill", distance = 1 } }
                }
            }
        };

        Card masterCard = player.deck.AddCard(baseCardData);
        Assert.IsFalse(masterCard.IsEventBoundToCharacter, "PlayerDeck 마스터 카드는 character.eventBus에 바인딩되면 안 됩니다.");

        player.InitBattleDeck();
        Assert.AreEqual(1, player.battleDeck.drawPile.Count);
        Assert.IsTrue(player.battleDeck.drawPile[0].IsEventBoundToCharacter, "BattleDeck 복제 카드는 이벤트 버스에 정상 바인딩되어야 합니다.");

        // 4-B. Card.GetEffectiveEffectAreaList() -> GameMap.CalculateCardAoECoords 반영 검증
        Card masteryCard = new Card(baseCardData, playerChar, null, -501);
        _createdCards.Add(masteryCard);
        List<Vector2Int> baseCoords = map.CalculateCardAoECoords(new Vector2Int(2, 2), new Vector2Int(2, 2), masteryCard, LookDirection.East);
        Assert.AreEqual(1, baseCoords.Count);

        Assert.IsTrue(masteryCard.ApplyMasteryOption("Opt_AoE"));
        List<Vector2Int> masteryCoords = map.CalculateCardAoECoords(new Vector2Int(2, 2), new Vector2Int(2, 2), masteryCard, LookDirection.East);
        Assert.Greater(masteryCoords.Count, 1, "희귀 개조 overrideEffectAreaList가 GameMap.CalculateCardAoECoords에 반영되어야 합니다.");

        // 4-C. UpgradeCard evolveCardId 진화 시 진화 카드에 없는 기존 appliedMasteryId 제거 + ApplyMastery 진화 세이브 호환성 통과
        CardData evolvedUpgradeData = new CardData { cardName = "진화_검격_104", displayName = "진화 검격", cardType = "Attack", stamina = 20 };
        CardData evolvedMasteryData = new CardData { cardName = "개조진화_검격_104", displayName = "개조진화 검격", cardType = "Attack", stamina = 20 };
        CardData srcData = new CardData
        {
            cardName = "원본_검격_104",
            displayName = "원본 검격",
            cardType = "Attack",
            stamina = 30,
            upgradeSteps = new List<CardUpgradeStepData>
            {
                new CardUpgradeStepData { evolveCardId = evolvedUpgradeData.cardName }
            },
            masteryOptions = new List<CardMasteryOptionData>
            {
                new CardMasteryOptionData { masteryId = "Opt_PowerOnly", displayName = "힘" },
                new CardMasteryOptionData { masteryId = "Opt_ToEvolve", displayName = "진화", evolveCardId = evolvedMasteryData.cardName }
            }
        };

        var cardDb = ModLoader.Instance.CardDatabase;
        cardDb[evolvedUpgradeData.cardName] = evolvedUpgradeData;
        cardDb[evolvedMasteryData.cardName] = evolvedMasteryData;
        cardDb[srcData.cardName] = srcData;
        try
        {
            Card c1 = player.deck.AddCard(srcData);
            Assert.IsTrue(player.deck.ApplyMastery(c1, "Opt_PowerOnly"));
            Assert.IsTrue(player.deck.UpgradeCard(c1.runtimeID));
            Card evolvedC1 = player.deck.GetCardByID(evolvedUpgradeData.cardName);
            Assert.IsNotNull(evolvedC1);
            Assert.IsTrue(string.IsNullOrEmpty(evolvedC1.appliedMasteryId), "진화 대상 카드에 존재하지 않는 기존 appliedMasteryId는 승계되면 안 됩니다.");

            Card c2 = player.deck.AddCard(srcData);
            Assert.IsTrue(player.deck.ApplyMastery(c2, "Opt_ToEvolve"));
            Card evolvedC2 = player.deck.GetCardByID(evolvedMasteryData.cardName);
            Assert.IsNotNull(evolvedC2);
            Assert.AreEqual("Opt_ToEvolve", evolvedC2.appliedMasteryId);

            RunSaveData save = new RunSaveData
            {
                playerDeckCards = new List<CardSaveEntry>
                {
                    new CardSaveEntry { cardId = evolvedC2.cardName, upgradeLevel = 0, appliedMasteryId = evolvedC2.appliedMasteryId }
                }
            };
            SaveOrphanValidationResult orphanReport = SaveSystem.ValidateSaveOrphans(save, cardDb: cardDb);
            Assert.AreEqual(0, orphanReport.MissingMasteryIds.Count, "ApplyMastery evolveCardId 진화 카드의 appliedMasteryId가 고아 ID로 오탐되면 안 됩니다.");
        }
        finally
        {
            cardDb.Remove(evolvedUpgradeData.cardName);
            cardDb.Remove(evolvedMasteryData.cardName);
            cardDb.Remove(srcData.cardName);
        }

        // 4-D. Destroy 카드 ResolvePlayedCard(deferDispose: true) -> CardPlayAction AfterUseCard 시점 생존 후 종료 시 Dispose
        GameObject gsmGo = Track(new GameObject("GSM_DeferredDispose"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticBackingField<GameSceneManager>("instance", gsm);

        GameObject runGo = Track(new GameObject("RunManager_DeferredDispose"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticBackingField<RunManager>("instance", runManager);
        BattleManager bm = new BattleManager();
        typeof(RunManager).GetProperty("battleManager").SetValue(runManager, bm);
        Character dummyEnemy = CreateCharacter("DummyEnemy_104", CharacterFaction.Enemy);
        bm.InitBattle(new List<ICharacterController> { new StubController(playerChar) }, new List<ICharacterController> { new StubController(dummyEnemy) });

        CardData destroyData = new CardData
        {
            cardName = "테스트_파괴카드",
            displayName = "파괴카드",
            cardType = "Skill",
            targetType = "Self",
            stamina = 0,
            defaultTags = new List<string> { "Destroy" }
        };
        Card destroyCard = new Card(destroyData, playerChar, null, -601);
        _createdCards.Add(destroyCard);
        player.battleDeck.hand.Add(destroyCard);

        AfterUseCardInspectListener afterListener = new AfterUseCardInspectListener();
        playerChar.eventBus.Add<IOnAfterUseCard>(afterListener);

        CardPlayAction action = new CardPlayAction(playerChar, destroyCard, new List<Character>(), new Vector2Int(2, 2));
        IEnumerator playRoutine = action.ExecuteRoutine();
        while (playRoutine.MoveNext()) { }

        Assert.AreEqual(1, afterListener.CallCount, "AfterUseCard 이벤트가 호출되어야 합니다.");
        Assert.IsFalse(afterListener.WasDisposedAtAfterUseCard, "Destroy 카드는 AfterUseCard 시점에 아직 Dispose되지 않아야 합니다.");
        Assert.IsTrue(destroyCard.IsDisposed, "CardPlayAction 완료 후에는 Destroy 카드가 안전하게 Dispose되어야 합니다.");

        bm.Dispose();
    }

    // 5. Insight 신단 잠금, DialogueActionExecutor 재화 저장, specificItemIDs 보유 유물 필터, ExploreMapManager 중복 간선, TimelinePredictor 연속 턴 우선권
    [Test]
    public void DomainEdgeCases_Insight_DialogueGoldSave_SpecificRelicFilter_LinkNodes_AndTimelinePriority()
    {
        // 5-A. Insight 노드 isExtraInteractableUsed 분리 및 DialogueActionExecutor.MarkActiveInteractableUsed / SpawnReward 저장 검증
        Character playerChar = CreateCharacter("DomainPlayer", CharacterFaction.Player);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);

        GameObject gsmGo = Track(new GameObject("GSM_Domain"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticBackingField<GameSceneManager>("instance", gsm);
        typeof(GameSceneManager).GetProperty("currentSaveSlot").SetValue(gsm, TestSaveSlot);
        typeof(GameSceneManager).GetProperty("isInDungeon").SetValue(gsm, true);

        GameObject runGo = Track(new GameObject("RunManager_Domain"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticBackingField<RunManager>("instance", runManager);
        ExploreNode insightNode = new ExploreNode(2, 0)
        {
            isCleared = true,
            isExtraInteractableUsed = false,
            encounterData = new EncounterData
            {
                encountType = EncountType.Battle,
                extraEncountType = ExtraEncountType.Insight,
                interactableDataId = "Insight_Event_Data"
            }
        };
        runManager.currentExploreNode = insightNode;

        // 재화 보상(Gold) 추가 시 던전 세이브 자동 수행 확인
        DialogueActionExecutor executor = new DialogueActionExecutor();
        SaveSystem.DeleteSaveFile(TestSaveSlot);
        executor.SpawnReward("gold", "75", Vector3.zero);
        Assert.IsTrue(SaveSystem.HasSaveData(TestSaveSlot), "DialogueActionExecutor.SpawnReward(gold)는 던전 진행 중 자동 저장을 수행해야 합니다.");

        // Insight 신단 사용 전에는 isExtraInteractableUsed == false 유지, 사용 확정 시 true + 저장
        Assert.IsFalse(insightNode.isExtraInteractableUsed);
        executor.MarkActiveInteractableUsed(null);
        Assert.IsTrue(insightNode.isExtraInteractableUsed, "Insight 신단 상호작용 완료 시 isExtraInteractableUsed가 true로 기록되어야 합니다.");

        // 5-B. GameItemRewardManager specificItemIDs 보유 유물 중복 필터링
        GameObject rmGo = Track(new GameObject("RewardMgr_104"));
        GameItemRewardManager rewardManager = rmGo.AddComponent<GameItemRewardManager>();
        SetStaticBackingField<GameItemRewardManager>("instance", rewardManager);

        RelicData ownedRelic = new RelicData { relicName = "테스트_보유유물_104", displayName = "보유유물", rarity = RelicRarity.Common, obtainSource = ItemObtainSource.Standard };
        RelicData unownedRelic = new RelicData { relicName = "테스트_미보유유물_104", displayName = "미보유유물", rarity = RelicRarity.Common, obtainSource = ItemObtainSource.Standard };
        DropTableData specificTable = new DropTableData
        {
            dropTableID = "Specific_Relic_104",
            specificItemIDs = new List<string> { ownedRelic.relicName, unownedRelic.relicName }
        };
        rewardManager.InitializeDatabases(
            new Dictionary<string, CardData>(),
            new Dictionary<string, RelicData> { { ownedRelic.relicName, ownedRelic }, { unownedRelic.relicName, unownedRelic } },
            new Dictionary<string, DropTableData> { { specificTable.dropTableID, specificTable } });

        ModLoader.Instance.RelicDatabase[ownedRelic.relicName] = ownedRelic;
        try
        {
            player.relicManager.AddRelic(ownedRelic.relicName);

            for (int i = 0; i < 20; i++)
            {
                RelicData picked = rewardManager.GetRandomRelicDataByDropTable(specificTable.dropTableID);
                Assert.IsNotNull(picked);
                Assert.AreEqual(unownedRelic.relicName, picked.relicName, "specificItemIDs에서도 이미 보유한 유물은 제외되어야 합니다.");
            }
        }
        finally
        {
            ModLoader.Instance.RelicDatabase.Remove(ownedRelic.relicName);
        }

        // 5-C. ExploreMapManager.LinkNodes() 중복 간선 0건 검증
        ExploreMapManager mapManager = new ExploreMapManager();
        for (int seed = 0; seed < 10; seed++)
        {
            mapManager.GenerateMap(15, 1, LocationType.Temple, enableTruthKeysOverride: false);
            foreach (ExploreFloorData floor in mapManager.MapData.floors)
            {
                foreach (ExploreNode node in floor.nodes)
                {
                    HashSet<int> unique = new HashSet<int>(node.nextNodeIndices);
                    Assert.AreEqual(unique.Count, node.nextNodeIndices.Count,
                        $"층 {node.floor} 노드 {node.index}의 nextNodeIndices에 중복 간선이 존재합니다.");
                }
            }
        }

        // 5-D. TimelinePredictor 이월 연속 턴 우선권이 더 높은 overflowStamina 대기 적보다 우선 정렬됨
        Character highOverflowEnemy = CreateCharacter("HighOverflowEnemy", CharacterFaction.Enemy, 100f, 100f);
        highOverflowEnemy.curStamina = 100f;
        highOverflowEnemy.BattleTick(4.5f); // regen 10/s * 4.5s = overflow 45

        // 플레이어가 턴 종료 시 이월로 즉시 100 이상 달성(예: 잔여 200 * 0.5 = 100 -> 연속 턴 우선권)
        playerChar.curStamina = 200f;

        StubController playerCtrl = new StubController(playerChar);
        StubController enemyCtrl = new StubController(highOverflowEnemy);

        TimelinePredictor predictor = new TimelinePredictor();
        List<TimelineEntry> entries = new List<TimelineEntry>();
        predictor.Predict(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl },
            currentTurnController: playerCtrl,
            results: entries);

        Assert.AreEqual(3, entries.Count);
        Assert.IsTrue(entries[0].isCurrentTurn);
        Assert.IsTrue(entries[1].isPredictedNextTurn && entries[1].isConsecutivePriority,
            "이월 연속 턴 우선권을 획득한 플레이어 다음 차례가 더 높은 overflowStamina를 가진 적보다 우선 정렬되어야 합니다.");
        Assert.AreSame(highOverflowEnemy, entries[2].character);
    }
}
