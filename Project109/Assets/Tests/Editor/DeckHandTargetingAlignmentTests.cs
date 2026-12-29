using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [97] [P1-02] 손패 상한 10장·IOnDrawCard 순서·임시 카드 예외·소멸 3종 분기·
/// CardPlayAction BeforeUseCard 취소 및 선커밋 코스트·SingleAlly/AllAllies 및 LookAtTile 선실행 검증 테스트입니다.
/// </summary>
[TestFixture]
public class DeckHandTargetingAlignmentTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private GameMap _prevCurrentMap;
    private RunManager _prevRunManager;
    private GameSceneManager _prevGameSceneManager;

    [SetUp]
    public void SetUp()
    {
        _prevCurrentMap = GameMap.current;
        _prevRunManager = RunManager.instance;
        _prevGameSceneManager = GameSceneManager.instance;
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
        SetStaticProperty(typeof(GameSceneManager), "instance", _prevGameSceneManager);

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

    private Character CreateCharacter(string name, CharacterFaction faction, float maxStamina = 100f)
    {
        GameObject go = Track(new GameObject(name));
        Character c = go.AddComponent<Character>();
        MethodInfo awake = typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        if (awake != null)
        {
            awake.Invoke(c, null);
        }
        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = maxStamina,
            staminaRegenPerSecond = 20f,
            moveStaminaCost = 4
        });
        c.curStamina = maxStamina;
        return c;
    }

    private GameMap CreateHexMap(int cols, int rows)
    {
        GameObject mapGo = Track(new GameObject("TestHexMap"));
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

    private static Card CreateTestCard(string name, int cost = 20, string targetType = "SingleEnemy", int minRange = 0, int maxRange = 3, int runtimeId = 1, params string[] tags)
    {
        CardData data = new CardData
        {
            cardName = name,
            stamina = cost,
            targetType = targetType,
            targetMinDistance = minRange,
            targetMaxDistance = maxRange
        };
        Card card = new Card(data, null, null, runtimeId);
        if (tags != null)
        {
            for (int i = 0; i < tags.Length; i++)
            {
                card.AddTag(tags[i]);
            }
        }
        return card;
    }

    private class DrawOrderListener : IOnDrawCard
    {
        private readonly BattleDeck _deck;
        public int CallCount;
        public bool CardWasAlreadyInHandOnEveryDraw = true;

        public DrawOrderListener(BattleDeck deck)
        {
            _deck = deck;
        }

        public void OnDrawCard(Card card)
        {
            CallCount++;
            if (!_deck.hand.Contains(card))
            {
                CardWasAlreadyInHandOnEveryDraw = false;
            }
        }
    }

    private class CancelBeforeUseCardListener : IOnBeforeUseCard
    {
        public int CallCount;

        public void OnBeforeUseCard(CardInfo info)
        {
            CallCount++;
            info.AddFlag(CardFlag.Cancel);
        }
    }

    private class DummyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public DummyController(Character c) => controlledCharacter = c;
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    [Test]
    public void BattleDeck_DrawCards_StopsAtHandLimit10_AndFiresOnDrawAfterHandAdd()
    {
        Character owner = CreateCharacter("Player", CharacterFaction.Player);
        BattleDeck deck = new BattleDeck(owner);
        var listener = new DrawOrderListener(deck);
        owner.eventBus.Add<IOnDrawCard>(listener);

        for (int i = 0; i < 15; i++)
        {
            deck.drawPile.Add(CreateTestCard($"Card_{i}", runtimeId: i + 1));
        }

        deck.DrawCards(12);

        Assert.AreEqual(BattleDeck.MaxHandSize, deck.hand.Count, "손패는 상한 10장에서 드로우가 즉시 중단되어야 합니다.");
        Assert.AreEqual(5, deck.drawPile.Count, "상한 초과분은 드로우 더미에 그대로 유지되어야 합니다.");
        Assert.AreEqual(0, deck.discardPile.Count, "일반 드로우 초과 시 버림패로 버려지면 안 됩니다.");
        Assert.AreEqual(10, listener.CallCount, "IOnDrawCard는 실제로 손패에 들어온 10장에 대해서만 발행되어야 합니다.");
        Assert.IsTrue(listener.CardWasAlreadyInHandOnEveryDraw, "IOnDrawCard는 반드시 hand.Add(card) 이후에 발행되어야 합니다.");
    }

    [Test]
    public void BattleDeck_AddTemporaryCard_RoutesOverflowToDiscard_UnlessIgnoreHandLimit()
    {
        Character owner = CreateCharacter("Player", CharacterFaction.Player);
        BattleDeck deck = new BattleDeck(owner);

        for (int i = 0; i < BattleDeck.MaxHandSize; i++)
        {
            deck.hand.Add(CreateTestCard($"Hand_{i}", runtimeId: i + 1));
        }

        Card normalTemp = CreateTestCard("NormalTemp", runtimeId: -10);
        bool normalAddedToHand = deck.AddTemporaryCard(normalTemp, ignoreHandLimit: false);

        Assert.IsFalse(normalAddedToHand);
        Assert.AreEqual(10, deck.hand.Count);
        Assert.AreEqual(1, deck.discardPile.Count);
        Assert.AreSame(normalTemp, deck.discardPile[0]);
        Assert.IsTrue(normalTemp.isTemporary);

        Card essentialTemp = CreateTestCard("SpearRecall", runtimeId: -11);
        bool essentialAddedToHand = deck.AddTemporaryCard(essentialTemp, ignoreHandLimit: true);

        Assert.IsTrue(essentialAddedToHand);
        Assert.AreEqual(11, deck.hand.Count, "필수 임시 카드는 ignoreHandLimit=true로 10장 상한 초과가 허용되어야 합니다.");
        Assert.AreSame(essentialTemp, deck.hand[10]);
    }

    [Test]
    public void BattleDeck_ResolvePlayedCard_SeparatesExhaustDestroyAndSingleUse()
    {
        Character owner = CreateCharacter("Player", CharacterFaction.Player);
        Player player = new Player(owner);

        Card masterExhaust = CreateTestCard("ExhaustCard", runtimeId: 100, tags: new[] { "Exhaust" });
        Card masterDestroy = CreateTestCard("DestroyCard", runtimeId: 101, tags: new[] { "Destroy" });
        Card masterSingleUse = CreateTestCard("SingleUseCard", runtimeId: 102, tags: new[] { "SingleUse" });

        player.deck.AddCard(masterExhaust);
        player.deck.AddCard(masterDestroy);
        player.deck.AddCard(masterSingleUse);
        int singleUseMasterId = masterSingleUse.runtimeID;

        BattleDeck battleDeck = new BattleDeck(owner, player.deck);
        Card battleExhaust = CreateTestCard("ExhaustCard", runtimeId: masterExhaust.runtimeID, tags: new[] { "Exhaust" });
        Card battleDestroy = CreateTestCard("DestroyCard", runtimeId: masterDestroy.runtimeID, tags: new[] { "Destroy" });
        Card battleSingleUse = CreateTestCard("SingleUseCard", runtimeId: singleUseMasterId, tags: new[] { "SingleUse" });

        battleDeck.hand.Add(battleExhaust);
        battleDeck.hand.Add(battleDestroy);
        battleDeck.hand.Add(battleSingleUse);

        // 1. Exhaust: exhaustPile 이동, 마스터 덱 유지
        battleDeck.ResolvePlayedCard(battleExhaust, new CardInfo(owner, battleExhaust, CardFlag.Normal));
        Assert.AreEqual(1, battleDeck.exhaustPile.Count);
        Assert.AreSame(battleExhaust, battleDeck.exhaustPile[0]);
        Assert.AreEqual(3, player.deck.CardCount);

        // 2. Destroy: exhaustPile 미포함, 전투 제외, 마스터 덱 유지
        battleDeck.ResolvePlayedCard(battleDestroy, new CardInfo(owner, battleDestroy, CardFlag.Normal));
        Assert.AreEqual(1, battleDeck.exhaustPile.Count, "Destroy 카드는 exhaustPile에 들어가면 안 됩니다.");
        Assert.IsTrue(battleDestroy.IsDisposed);
        Assert.AreEqual(3, player.deck.CardCount, "Destroy 카드는 마스터 덱에서 제거되면 안 됩니다.");

        // 3. SingleUse: exhaustPile 미포함, 전투 제외 + 마스터 덱 영구 제거
        battleDeck.ResolvePlayedCard(battleSingleUse, new CardInfo(owner, battleSingleUse, CardFlag.Normal));
        Assert.AreEqual(1, battleDeck.exhaustPile.Count, "SingleUse 카드는 exhaustPile에 들어가면 안 됩니다.");
        Assert.IsTrue(battleSingleUse.IsDisposed);
        Assert.AreEqual(2, player.deck.CardCount, "SingleUse 카드는 PlayerDeck 원본에서 영구 제거되어야 합니다.");
        Assert.IsNull(player.deck.GetSpecificCard("SingleUseCard"));

        player.Dispose();
    }

    [Test]
    public void CardPlayAction_BeforeUseCardCancel_DoesNotSpendCostsOrRemoveCard()
    {
        Character caster = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f);

        GameObject runGo = Track(new GameObject("RunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetInstanceProperty(runManager, "battleManager", new BattleManager());
        SetStaticProperty(typeof(RunManager), "instance", runManager);
        runManager.battleManager.InitBattle(
            new List<ICharacterController> { new DummyController(caster) },
            new List<ICharacterController> { new DummyController(enemy) });
        runManager.battleManager.StartCombat();
        caster.curStamina = 100f;

        var cancelListener = new CancelBeforeUseCardListener();
        caster.eventBus.Add<IOnBeforeUseCard>(cancelListener);

        Card card = CreateTestCard("Slash", cost: 30, targetType: "SingleEnemy");
        CardPlayAction action = new CardPlayAction(caster, card, new List<Character> { enemy }, Vector2Int.zero);

        IEnumerator routine = action.ExecuteRoutine();
        bool yielded = routine.MoveNext();

        Assert.IsFalse(yielded, "BeforeUseCard에서 Cancel되면 연출 대기 없이 즉시 종료되어야 합니다.");
        Assert.AreEqual(1, cancelListener.CallCount);
        Assert.AreEqual(100f, caster.curStamina, 0.001f, "취소된 카드는 스태미나를 소모하면 안 됩니다.");

        runManager.battleManager.ClearBattle();
    }

    [Test]
    public void CardPlayAction_CommitsSpendCostsImmediatelyBeforePlayDelay()
    {
        Character caster = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f);

        GameObject runGo = Track(new GameObject("RunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetInstanceProperty(runManager, "battleManager", new BattleManager());
        SetStaticProperty(typeof(RunManager), "instance", runManager);
        runManager.battleManager.InitBattle(
            new List<ICharacterController> { new DummyController(caster) },
            new List<ICharacterController> { new DummyController(enemy) });
        runManager.battleManager.StartCombat();
        caster.curStamina = 100f;

        Card card = CreateTestCard("Slash", cost: 35, targetType: "SingleEnemy");
        CardPlayAction action = new CardPlayAction(caster, card, new List<Character> { enemy }, Vector2Int.zero);

        IEnumerator routine = action.ExecuteRoutine();
        // 첫 yield(0.4초 연출 대기) 직전까지 1스텝 실행
        bool yieldedForDelay = routine.MoveNext();

        Assert.IsTrue(yieldedForDelay, "정상 시전 시 0.4초 연출 대기에 진입해야 합니다.");
        Assert.AreEqual(65f, caster.curStamina, 0.001f, "BeforeUseCard 통과 직후·0.4초 연출 대기 직전에 SpendCosts가 원자 커밋되어야 합니다.");

        action.OnCanceled();
        runManager.battleManager.ClearBattle();
    }

    [Test]
    public void TargetingStrategies_SingleAllyAndAllAllies_AreRegisteredAndCollectLivingAllies()
    {
        GameMap map = CreateHexMap(5, 5);
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player);
        Character allyChar = CreateCharacter("AllySummon", CharacterFaction.Ally);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy);

        PlaceOnTile(playerChar, map.GetTile(1, 2));
        PlaceOnTile(allyChar, map.GetTile(2, 2));
        PlaceOnTile(enemyChar, map.GetTile(0, 2));

        Player player = new Player(playerChar);
        PlayerBattleController controller = new PlayerBattleController(player);

        ITargetingStrategy singleAllyStrategy = controller.GetTargetingStrategy(TargetType.SingleAlly);
        ITargetingStrategy allAlliesStrategy = controller.GetTargetingStrategy(TargetType.AllAllies);

        Assert.IsInstanceOf<SingleAllyTargetingStrategy>(singleAllyStrategy);
        Assert.IsInstanceOf<AllAlliesTargetingStrategy>(allAlliesStrategy);
        Assert.IsTrue(singleAllyStrategy.IsManualSelectionRequired);
        Assert.IsFalse(allAlliesStrategy.IsManualSelectionRequired);

        Card singleAllyCard = CreateTestCard("HealAlly", targetType: "SingleAlly", minRange: 0, maxRange: 2);
        Assert.IsTrue(singleAllyStrategy.HasValidTargets(controller, singleAllyCard));

        bool clickedEnemyTile = singleAllyStrategy.TryCollectTargetsOnTileClicked(controller, singleAllyCard, map.GetTile(0, 2), out _, out _);
        Assert.IsFalse(clickedEnemyTile, "SingleAlly는 적 타일 클릭을 거부해야 합니다.");

        bool clickedAllyTile = singleAllyStrategy.TryCollectTargetsOnTileClicked(controller, singleAllyCard, map.GetTile(2, 2), out List<Character> singleTargets, out _);
        Assert.IsTrue(clickedAllyTile);
        Assert.AreEqual(1, singleTargets.Count);
        Assert.AreSame(allyChar, singleTargets[0]);

        Card allAlliesCard = CreateTestCard("RallyAllies", targetType: "AllAllies", minRange: 0, maxRange: 0);
        Assert.IsTrue(allAlliesStrategy.HasValidTargets(controller, allAlliesCard));
        List<Character> allAllies = allAlliesStrategy.CollectImmediateTargets(controller, allAlliesCard, new Vector2Int(1, 2));
        Assert.AreEqual(2, allAllies.Count);
        CollectionAssert.Contains(allAllies, playerChar);
        CollectionAssert.Contains(allAllies, allyChar);
        CollectionAssert.DoesNotContain(allAllies, enemyChar);

        controller.Dispose();
        player.Dispose();
    }

    [Test]
    public void TargetingStrategies_SingleEnemyAndAreaGround_LookAtTileBeforeCollectingDirectionalAoE()
    {
        GameMap map = CreateHexMap(7, 7);
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player);
        Character enemyWest1 = CreateCharacter("EnemyWest1", CharacterFaction.Enemy);
        Character enemyWest2 = CreateCharacter("EnemyWest2", CharacterFaction.Enemy);

        // 플레이어는 (3,2)에서 초기 시선 East, 적들은 서쪽 (2,2)와 (1,2)에 배치
        PlaceOnTile(playerChar, map.GetTile(3, 2));
        playerChar.characterMove.SetFacingDirection(LookDirection.East, true);
        PlaceOnTile(enemyWest1, map.GetTile(2, 2));
        PlaceOnTile(enemyWest2, map.GetTile(1, 2));

        Player player = new Player(playerChar);
        PlayerBattleController controller = new PlayerBattleController(player);

        // 시전자 시선 기준 2칸 관통 직선(DirectionalLine)을 포함하는 SingleEnemy 카드
        CardData directionalSplashData = new CardData
        {
            cardName = "PierceClick",
            stamina = 20,
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 2,
            isPiercing = true,
            additionalEffectAreaList = new List<EffectArea>
            {
                new EffectArea { areaType = "DirectionalLine", distance = 2, isPiercing = true }
            }
        };
        Card singleEnemyCard = new Card(directionalSplashData, playerChar, null, 1);

        ITargetingStrategy singleStrategy = controller.GetTargetingStrategy(TargetType.SingleEnemy);
        bool okSingle = singleStrategy.TryCollectTargetsOnTileClicked(controller, singleEnemyCard, map.GetTile(2, 2), out List<Character> hitSingle, out _);

        Assert.IsTrue(okSingle, "LookAtTile이 선실행되어야 West 방향 DirectionalLine에 적이 정상 수집됩니다.");
        Assert.AreEqual(LookDirection.West, playerChar.characterMove.facingDirection);
        Assert.AreEqual(2, hitSingle.Count, "회전된 시선(West) 기준 2칸 직선상의 두 적이 모두 수집되어야 합니다.");
        CollectionAssert.Contains(hitSingle, enemyWest1);
        CollectionAssert.Contains(hitSingle, enemyWest2);

        // 시선을 다시 East로 되돌린 뒤 AreaGround에서도 동일 순서 검증
        playerChar.characterMove.SetFacingDirection(LookDirection.East, true);
        CardData groundDirData = new CardData
        {
            cardName = "GroundLine",
            stamina = 20,
            targetType = "AreaGround",
            targetMinDistance = 1,
            targetMaxDistance = 2,
            isPiercing = true,
            additionalEffectAreaList = new List<EffectArea>
            {
                new EffectArea { areaType = "DirectionalLine", distance = 2, isPiercing = true }
            }
        };
        Card groundCard = new Card(groundDirData, playerChar, null, 2);

        ITargetingStrategy groundStrategy = controller.GetTargetingStrategy(TargetType.AreaGround);
        bool okGround = groundStrategy.TryCollectTargetsOnTileClicked(controller, groundCard, map.GetTile(2, 2), out List<Character> hitGround, out _);

        Assert.IsTrue(okGround);
        Assert.AreEqual(LookDirection.West, playerChar.characterMove.facingDirection);
        Assert.AreEqual(2, hitGround.Count);
        CollectionAssert.Contains(hitGround, enemyWest1);
        CollectionAssert.Contains(hitGround, enemyWest2);

        controller.Dispose();
        player.Dispose();
    }
}
