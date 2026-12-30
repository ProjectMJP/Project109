using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [132] 카드 호버 해제 시 이동 가능 칸 표시 복원 및 상태 전이 엣지 케이스(연속 호버, 타깃팅, 키보드 선택,
/// 드래그, 액션 큐 바쁨, 적 턴, 이동력 0) 회귀 테스트입니다.
/// </summary>
[TestFixture]
public class CardHoverExitMoveRangeRestoreTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<PlayerBattleController> _createdControllers = new List<PlayerBattleController>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<Card> _createdCards = new List<Card>();

    private sealed class StubEnemyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public StubEnemyController(Character character) => controlledCharacter = character;
        public void OnBattleStart() { }
        public void OnBattleEnd() { }
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private sealed class BlockingDummyAction : BattleAction
    {
        public bool IsDone;
        public BlockingDummyAction(Character caster) : base(caster) { }
        public override IEnumerator ExecuteRoutine()
        {
            while (!IsDone)
            {
                yield return null;
            }
        }
    }

    [TearDown]
    public void TearDown()
    {
        UIDragInputGuard.ClearAll();
        CardHoverPreviewBridge.ResetStaticState();

        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: false);
        }

        for (int i = 0; i < _createdControllers.Count; i++)
        {
            _createdControllers[i]?.Dispose();
        }
        _createdControllers.Clear();

        for (int i = 0; i < _createdBattleManagers.Count; i++)
        {
            _createdBattleManagers[i]?.Dispose();
        }
        _createdBattleManagers.Clear();

        for (int i = 0; i < _createdPlayers.Count; i++)
        {
            _createdPlayers[i]?.DisposeBattleDeck(suppressEvents: true);
        }
        _createdPlayers.Clear();

        for (int i = 0; i < _createdCards.Count; i++)
        {
            _createdCards[i]?.Dispose();
        }
        _createdCards.Clear();

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticAutoProperty<BattleTimelinePanel>("Instance", null);
        SetStaticField<TooltipManager>("instance", null);
        TooltipManager.SetTooltipEnabled(true);
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null)
        {
            prop.SetValue(null, value);
        }
    }

    private struct BattleHoverFixture
    {
        public GameMap Map;
        public MapMoveRangeIndicator Indicator;
        public Character PlayerChar;
        public Character EnemyChar;
        public Player Player;
        public PlayerBattleController Controller;
        public StubEnemyController EnemyController;
        public BattleManager BattleManager;
        public UIManager UIManager;
        public BattleHandPanel HandPanel;
    }

    private BattleHoverFixture CreateFixture(int playerMoveRange = 1)
    {
        GameObject mapGo = Track(new GameObject("HoverTestMap"));
        GameMap map = mapGo.AddComponent<GameMap>();
        const int width = 7;
        const int height = 7;
        map.mapColumn = width;
        map.mapRow = height;

        List<List<Tile>> tileMap = new List<List<Tile>>(width);
        for (int x = 0; x < width; x++)
        {
            List<Tile> colList = new List<Tile>(height);
            for (int y = 0; y < height; y++)
            {
                GameObject tileGo = Track(new GameObject($"Tile_{x}_{y}"));
                tileGo.transform.SetParent(mapGo.transform, false);
                float xPos = x + (y % 2 == 1 ? 0.5f : 0f);
                float zPos = y * 0.866f;
                tileGo.transform.position = new Vector3(xPos, 0f, zPos);

                Tile tile = tileGo.AddComponent<Tile>();
                tile.ownerMap = map;
                tile.SetCoord(x, y);
                tile.terrainType = TerrainType.Walkable;
                colList.Add(tile);
            }
            tileMap.Add(colList);
        }
        SetPrivateField(map, "tileMap", tileMap);

        GameObject indicatorGo = Track(new GameObject("MoveRangeIndicator"));
        indicatorGo.transform.SetParent(mapGo.transform, false);
        MapMoveRangeIndicator indicator = indicatorGo.AddComponent<MapMoveRangeIndicator>();
        indicator.Initialize(width, height, 1f, Vector3.zero, tileMap);
        SetPrivateField(map, "moveRangeIndicator", indicator);
        SetStaticAutoProperty<GameMap>("current", map);

        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, map.GetTile(3, 3), playerMoveRange);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, map.GetTile(5, 3), 2);

        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        GameObject gsmGo = Track(new GameObject("TestGameSceneManager"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticAutoProperty<GameSceneManager>("instance", gsm);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdControllers.Add(controller);

        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);
        runManager.playerBattleController = controller;

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);
        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public).SetValue(runManager, battleManager);

        StubEnemyController enemyController = new StubEnemyController(enemyChar);
        battleManager.InitBattle(new List<ICharacterController> { controller }, new List<ICharacterController> { enemyController });
        battleManager.StartCombat();
        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, BattleState.TurnInProgress);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, controller);

        int moveCost = CharacterStat.DefaultMoveStaminaCost;
        float staminaForRange = Mathf.Max(0, playerMoveRange) * moveCost;
        playerChar.curStamina = staminaForRange;

        GameObject ttGo = Track(new GameObject("TestTooltipManager", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)));
        GameObject tooltipTemplatePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TooltipPanel.prefab");
        TooltipManager tooltipManager = ttGo.AddComponent<TooltipManager>();
        if (tooltipTemplatePrefab != null)
        {
            SetPrivateField(tooltipManager, "panelTemplatePrefab", tooltipTemplatePrefab.GetComponent<TooltipPanel>());
        }
        InvokePrivateMethod(tooltipManager, "Awake");
        TooltipManager.SetTooltipEnabled(false);
        GameObject uiGo = Track(new GameObject("TestUIManager"));
        UIManager uiManager = uiGo.AddComponent<UIManager>();
        SetStaticAutoProperty<UIManager>("instance", uiManager);

        GameObject handGo = Track(new GameObject("TestBattleHandPanel", typeof(RectTransform)));
        BattleHandPanel handPanel = handGo.AddComponent<BattleHandPanel>();
        handPanel.BindBattleController(controller);

        controller.RefreshModelessMoveTiles();

        return new BattleHoverFixture
        {
            Map = map,
            Indicator = indicator,
            PlayerChar = playerChar,
            EnemyChar = enemyChar,
            Player = player,
            Controller = controller,
            EnemyController = enemyController,
            BattleManager = battleManager,
            UIManager = uiManager,
            HandPanel = handPanel
        };
    }

    private Character CreateCharacter(string name, CharacterFaction faction, Tile tile, int moveRange)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        int moveCost = CharacterStat.DefaultMoveStaminaCost;
        float staminaBudget = Mathf.Max(12f, Mathf.Max(0, moveRange) * moveCost);
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = staminaBudget,
            staminaRegenPerSecond = 0f,
            moveStaminaCost = moveCost
        });
        character.curHealth = 100f;
        character.curStamina = Mathf.Max(0, moveRange) * moveCost;
        character.isDead = false;
        character.currentState = CharacterState.Idle;

        if (tile != null)
        {
            character.characterMove.SetCurrentTile(tile);
            go.transform.position = tile.transform.position;
        }

        return character;
    }

    private Card CreateCard(string name, string targetType, Character owner, int minDist = 0, int maxDist = 0)
    {
        CardData data = new CardData
        {
            cardName = name,
            displayName = name,
            stamina = 1,
            targetType = targetType,
            targetMinDistance = minDist,
            targetMaxDistance = maxDist
        };
        Card card = new Card(data, owner, null, -(_createdCards.Count + 1));
        _createdCards.Add(card);
        return card;
    }

    private CardUI CreateHandCardUI(Card card, string name = "TestCardUI")
    {
        GameObject go = Track(new GameObject(name, typeof(RectTransform)));
        CardUI cardUI = go.AddComponent<CardUI>();
        InvokePrivateMethod(cardUI, "Awake");
        cardUI.UpdateCardInstance(card);
        cardUI.enableZoom = true;
        cardUI.bIsCardHighlight = true;
        cardUI.bShowEffectAreaUI = true;
        cardUI.usePlayGesture = true;
        cardUI.SetHandSlot(Vector2.zero, Vector3.one, 0);
        return cardUI;
    }

    [Test]
    public void CardHoverEnterThenExit_DuringPlayerTurn_RestoresMoveRangeIndicator()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);

        // 1. 내 턴 진입 시 인접 이동 가능 타일 (4, 3)의 R 채널이 활성화되어 있어야 함
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "초기 이동 가능 칸이 표시되어야 합니다.");

        // 2. 카드 호버 진입 시 Self 카드 사거리(0)로 덮어써져 인접 이동 타일 R 채널이 0이 됨
        cardUI.OnPointerEnter(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "카드 호버 중에는 카드 사거리 표시로 전환되어야 합니다.");

        // 3. 카드 호버 해제 시 이동 가능 칸 표시가 즉시 복원되어야 함
        cardUI.OnPointerExit(null);
        Assert.IsTrue(fx.Indicator.gameObject.activeSelf, "호버 해제 후 인디케이터가 활성 상태여야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "호버 해제 시 이동 가능 칸(R 채널)이 복원되어야 합니다.");
    }

    [Test]
    public void CardHoverMoveBetweenTwoCards_OutOfOrderExit_PreservesSecondCardPreview_ThenRestoresMoveRangeOnFinalExit()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card cardA = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        Card cardB = CreateCard("Snipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        CardUI cardUIA = CreateHandCardUI(cardA, "CardA");
        CardUI cardUIB = CreateHandCardUI(cardB, "CardB");

        // 1. 카드 A 호버 -> 카드 B로 연속 호버 이동 (B 진입이 A 이탈보다 먼저 도착하는 엣지 케이스)
        cardUIA.OnPointerEnter(null);
        cardUIB.OnPointerEnter(null);

        // 카드 B의 사거리(거리 2: (5, 3))가 표시되고, 거리 1 이동 타일 (4, 3)은 꺼져 있어야 함
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        // 2. 뒤늦게 도착한 카드 A의 OnPointerExit는 카드 B의 프리뷰를 덮어쓰지 않아야 함
        cardUIA.OnPointerExit(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "다른 카드가 호버 중이면 이전 카드 이탈로 프리뷰가 지워지면 안 됩니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        // 3. 마지막 카드 B 호버 해제 시 이동 가능 칸(거리 1: (4, 3))이 복원되어야 함
        cardUIB.OnPointerExit(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "최종 호버 해제 시 이동 가능 칸이 복원되어야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "이동 범위 밖 타일은 표시되지 않아야 합니다.");
    }

    [Test]
    public void CardHoverExit_WhileTargetSelectionActive_DoesNotRestoreMoveRange_AndCancelRestores()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card attackCard = CreateCard("Strike", "SingleEnemy", fx.PlayerChar, minDist: 1, maxDist: 2);
        Card otherCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI otherCardUI = CreateHandCardUI(otherCard);

        // 타깃팅 진입 (적이 (5, 3) 거리 2에 있으므로 유효)
        fx.Controller.TryUseCard(attackCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        // 타깃팅 중 다른 카드 호버 해제 시 이동 가능 칸이 오표시되지 않아야 함
        otherCardUI.OnPointerExit(null);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        // 타깃팅 취소 시 이동 가능 칸이 정상 복원되어야 함
        fx.Controller.CancelCurrentState();
        Assert.AreEqual(PlayerControlState.Normal, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);
    }

    [Test]
    public void CardHoverExit_WhileKeyboardCardSelected_DoesNotRestoreMoveRange_AndCancelRestores()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card immediateCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        Card otherCard = CreateCard("OtherGuard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        fx.Player.battleDeck.hand.Add(immediateCard);
        CardUI otherCardUI = CreateHandCardUI(otherCard);

        // 단축키 1로 즉시 시전형 카드 1차 선택
        fx.Controller.HandleCardHotkey(0);
        Assert.AreSame(immediateCard, fx.Controller.KeyboardSelectedCard);

        // 다른 카드 호버 후 해제해도 키보드 선택 상태이므로 이동 가능 칸이 복원되지 않아야 함
        otherCardUI.OnPointerEnter(null);
        otherCardUI.OnPointerExit(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "키보드 선택 중에는 이동 가능 칸이 오표시되지 않아야 합니다.");

        // 키보드 선택 취소 시 이동 가능 칸이 복원되어야 함
        fx.Controller.CancelCurrentState();
        Assert.IsNull(fx.Controller.KeyboardSelectedCard);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "키보드 선택 취소 시 이동 가능 칸이 복원되어야 합니다.");
    }

    [Test]
    public void CardHoverExit_WhileActionQueueBusy_DoesNotRestoreMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);

        BlockingDummyAction blockingAction = new BlockingDummyAction(fx.PlayerChar);
        ActionQueueManager.Instance.EnqueueAction(blockingAction);
        Assert.IsTrue(ActionQueueManager.Instance.IsBusy);

        cardUI.OnPointerEnter(null);
        cardUI.OnPointerExit(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "액션 큐 실행 중에는 이동 가능 칸이 오표시되지 않아야 합니다.");

        blockingAction.IsDone = true;
        ActionQueueManager.Instance.ClearQueue(invokeCanceled: false);
    }

    [Test]
    public void CardHoverExit_WhenNotPlayerTurn_DoesNotRestoreMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);

        // 적 턴으로 전환
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public)
            .SetValue(fx.BattleManager, fx.EnemyController);
        fx.Controller.PlayerMove.ClearCanMoveTiles();

        cardUI.OnPointerEnter(null);
        cardUI.OnPointerExit(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "적 턴에는 호버 해제로 이동 가능 칸이 오표시되지 않아야 합니다.");
    }

    [Test]
    public void CardHoverExit_WhenNoRemainingMoveRange_DoesNotRestoreMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 0);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);

        cardUI.OnPointerEnter(null);
        cardUI.OnPointerExit(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "잔여 이동력이 0이면 이동 가능 칸이 표시되지 않아야 합니다.");
    }

    [Test]
    public void CardDragCancel_DuringPlayerTurn_RestoresMoveRangeIndicator()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);

        cardUI.OnBeginDrag(null);
        Assert.IsTrue(cardUI.IsDragging);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        cardUI.CancelDrag();
        Assert.IsFalse(cardUI.IsDragging);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "드래그 취소 시 이동 가능 칸이 복원되어야 합니다.");
    }

    [Test]
    public void CardHoverExit_WhileAnotherCardDragging_DoesNotRestoreMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        Card selfCard = CreateCard("Guard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI cardUI = CreateHandCardUI(selfCard);
        object externalDragOwner = new object();

        cardUI.OnPointerEnter(null);
        UIDragInputGuard.BeginDrag(externalDragOwner);
        try
        {
            cardUI.OnPointerExit(null);
            Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "다른 카드가 드래그 중일 때는 이동 가능 칸이 오표시되지 않아야 합니다.");
        }
        finally
        {
            UIDragInputGuard.EndDrag(externalDragOwner);
        }
    }

    [Test]
    public void CardUI_ResetForPool_And_BattleHandPanel_CastDiscardPoolReturn_ClearsEffectAreaAndRestoresMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        fx.HandPanel.contentTransform = fx.HandPanel.transform;
        fx.HandPanel.CardUIFactoryOverrideForTest = parent =>
        {
            GameObject go = Track(new GameObject("PooledHandCard", typeof(RectTransform)));
            go.transform.SetParent(parent, false);
            CardUI ui = go.AddComponent<CardUI>();
            InvokePrivateMethod(ui, "Awake");
            return go;
        };

        // 1. CardUI.ResetForPool() 직접 호출 시 bShowEffectAreaUI 해제 전 범위 타일 정리 및 이동 범위 복원 검증
        Card directSnipe = CreateCard("DirectSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        CardUI directCardUI = CreateHandCardUI(directSnipe, "DirectResetCard");
        directCardUI.OnPointerEnter(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        directCardUI.ResetForPool();
        Assert.IsFalse(directCardUI.bShowEffectAreaUI);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "ResetForPool() 시 전장 카드 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "ResetForPool() 시 비타깃팅 이동 가능 칸이 복원되어야 합니다.");

        // 2. SetCasting(true) / SetDiscarding(true) 단독 진입 시 범위 타일 정리 및 이동 범위 복원 검증
        Card castDirectCard = CreateCard("CastDirect", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        CardUI castDirectUI = CreateHandCardUI(castDirectCard, "CastDirectCard");
        castDirectUI.OnPointerEnter(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        castDirectUI.SetCasting(true);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "SetCasting(true) 진입 시 전장 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "SetCasting(true) 진입 시 이동 가능 칸이 복원되어야 합니다.");

        // 3. BattleHandPanel 연동: 시전(ResolvePlayedCard) · 버림(DiscardCard) · 패널 닫기(OnClose -> ReturnCardObjectToPool)
        Card castCard = CreateCard("HandCastSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        Card discardCard = CreateCard("HandDiscardSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        Card closeCard = CreateCard("HandCloseSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        fx.Player.battleDeck.hand.Add(castCard);
        fx.Player.battleDeck.hand.Add(discardCard);
        fx.Player.battleDeck.hand.Add(closeCard);
        fx.HandPanel.BindBattleDeck(fx.Player.battleDeck);

        CardUI handCastUI = fx.HandPanel.GetHandCardUI(0);
        Assert.IsNotNull(handCastUI);
        handCastUI.OnPointerEnter(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        fx.Player.battleDeck.ResolvePlayedCard(castCard);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "시전 애니메이션 진입 시 범위 타일이 잔류하면 안 됩니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "시전 완료 후 이동 가능 칸이 복원되어야 합니다.");

        CardUI handDiscardUI = fx.HandPanel.GetHandCardUI(0);
        Assert.IsNotNull(handDiscardUI);
        handDiscardUI.OnPointerEnter(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        fx.Player.battleDeck.DiscardCard(discardCard);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "버림 애니메이션 진입 시 범위 타일이 잔류하면 안 됩니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "버림 완료 후 이동 가능 칸이 복원되어야 합니다.");

        CardUI handCloseUI = fx.HandPanel.GetHandCardUI(0);
        Assert.IsNotNull(handCloseUI);
        handCloseUI.OnPointerEnter(null);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        fx.HandPanel.OnClose();
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "BattleHandPanel.OnClose() 반납 시 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "BattleHandPanel.OnClose() 반납 시 이동 가능 칸이 복원되어야 합니다.");

        // 4. 경계 케이스: 플레이어 TargetSelection 진행 중에는 ResetForPool/SetDiscarding이 타깃팅 타일을 유지해야 함
        Card targetingAttack = CreateCard("TargetAttack", "SingleEnemy", fx.PlayerChar, minDist: 1, maxDist: 2);
        Card otherCard = CreateCard("OtherResetCard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);
        CardUI otherCardUI = CreateHandCardUI(otherCard, "OtherResetCardUI");

        fx.Controller.TryUseCard(targetingAttack);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        otherCardUI.SetDiscarding(true);
        otherCardUI.ResetForPool();
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "TargetSelection 진행 중에는 타깃팅 범위 타일이 보존되어야 합니다.");
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count, "TargetSelection 진행 중에는 이동 타일이 오복원되면 안 됩니다.");
    }

    [Test]
    public void CardDetailPanel_OnOpenCloseAndOnDisable_PreservesBattlefieldEffectAreaAndMoveRange()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);

        GameObject detailGo = Track(new GameObject("TestCardDetailPanel", typeof(RectTransform)));
        CardDetailPanel detailPanel = detailGo.AddComponent<CardDetailPanel>();

        GameObject cardUiGo = Track(new GameObject("DetailCardUI", typeof(RectTransform)));
        cardUiGo.transform.SetParent(detailGo.transform, false);
        CardUI detailCardUI = cardUiGo.AddComponent<CardUI>();
        InvokePrivateMethod(detailCardUI, "Awake");
        detailPanel.cardUI = detailCardUI;

        GameObject descRootGo = Track(new GameObject("DetailDescRoot", typeof(RectTransform)));
        descRootGo.transform.SetParent(detailGo.transform, false);
        SetPrivateField(detailPanel, "detailDescriptionUITransform", descRootGo.transform);

        Card snipeCard = CreateCard("DetailSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        Card wideCard = CreateCard("DetailWide", "SingleEnemy", fx.PlayerChar, minDist: 3, maxDist: 3);

        // 1. 비타깃팅 상태에서 Card 오버로드 오픈(방어적 bShowEffectAreaUI=false 초기화 포함) -> 전장 타일 무변경 보존
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        detailCardUI.bShowEffectAreaUI = true;
        detailPanel.OnCardCheckUI(snipeCard);
        Assert.IsTrue(detailPanel.gameObject.activeSelf);
        Assert.IsFalse(detailCardUI.bShowEffectAreaUI, "CardDetailPanel 내부 CardUI는 항상 bShowEffectAreaUI=false여야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "CardDetailPanel 오픈 시 전장 범위 타일을 덮어쓰면 안 됩니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "CardDetailPanel 오픈 시 이동 가능 칸이 유지되어야 합니다.");

        detailCardUI.OnPointerEnter(null);
        detailCardUI.OnPointerExit(null);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "CardDetailPanel 내부 카드 호버 시에도 전장 범위 타일을 변경하면 안 됩니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "CardDetailPanel 내부 카드 호버 해제 시에도 이동 가능 칸이 유지되어야 합니다.");

        detailPanel.Close();
        Assert.IsFalse(detailPanel.gameObject.activeSelf, "DestroyOnClose == false 캐시 패널은 Close() 시 비활성화되어야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "CardDetailPanel 닫기 시 전장 범위 타일이 무변경이어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "CardDetailPanel 닫기 시 이동 가능 칸이 그대로 유지되어야 합니다.");

        // 2. CardData 오버로드 재오픈(이전 상세 설명 자식 정리 포함) + OnDisable 비정상 비활성화 -> 전장 타일 무변경 보존
        GameObject staleDescChild = new GameObject("StaleDescChild", typeof(RectTransform));
        staleDescChild.transform.SetParent(descRootGo.transform, false);
        Assert.AreEqual(1, descRootGo.transform.childCount);

        detailCardUI.bShowEffectAreaUI = true;
        detailPanel.OnCardCheckUI(snipeCard.cardData);
        Assert.AreEqual(0, descRootGo.transform.childCount, "CardDetailPanel 재오픈 시 기존 상세 설명 자식이 정리되어야 합니다.");
        Assert.IsFalse(detailCardUI.bShowEffectAreaUI, "CardData 오버로드에서도 bShowEffectAreaUI=false가 보장되어야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        detailPanel.gameObject.SetActive(false);
        InvokePrivateMethod(detailPanel, "OnDisable");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "CardDetailPanel.OnDisable() 시 전장 범위 타일이 무변경이어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "CardDetailPanel.OnDisable() 시 이동 가능 칸이 유지되어야 합니다.");

        // 3. TargetSelection 진행 중 다른 사거리 카드의 상세 팝업을 열고 닫아도(Close/OnDisable) 기존 타깃팅 타일이 보존되어야 함
        Card attackCard = CreateCard("DetailTargetAttack", "SingleEnemy", fx.PlayerChar, minDist: 1, maxDist: 2);
        fx.Controller.TryUseCard(attackCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(6, 3).r, 0.01f);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        detailPanel.OnCardCheckUI(wideCard);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "타깃팅 중 CardDetailPanel 오픈 시 기존 타깃팅 타일이 소실되면 안 됩니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(6, 3).r, 0.01f, "타깃팅 중 CardDetailPanel 오픈 시 상세 카드 사거리로 덮어쓰면 안 됩니다.");
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count, "타깃팅 중 CardDetailPanel 오픈 시 이동 가능 칸이 오복원되면 안 됩니다.");

        detailPanel.Close();
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "타깃팅 중 CardDetailPanel 닫기 시 기존 타깃팅 타일이 보존되어야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(6, 3).r, 0.01f);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count, "타깃팅 중 CardDetailPanel 닫기 시 이동 가능 칸이 오복원되면 안 됩니다.");

        detailPanel.OnCardCheckUI(wideCard.cardData);
        detailPanel.gameObject.SetActive(false);
        InvokePrivateMethod(detailPanel, "OnDisable");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "타깃팅 중 CardDetailPanel.OnDisable() 시에도 기존 타깃팅 타일이 보존되어야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(6, 3).r, 0.01f);
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);
    }

    [Test]
    public void CardHoverPreviewBridge_ClearAll_TooltipOwnership_TimelineAndEffectAreaGuard_WorksStandalone()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        TooltipManager.SetTooltipEnabled(true);

        GameObject canvasGo = Track(new GameObject("BridgeTooltipCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        TooltipManager.Instance.transform.SetParent(canvasGo.transform, false);

        GameObject timelineGo = Track(new GameObject("BridgeTimelinePanel", typeof(RectTransform)));
        timelineGo.transform.SetParent(canvasGo.transform, false);
        GameObject slotContainerGo = Track(new GameObject("SlotContainer", typeof(RectTransform)));
        slotContainerGo.transform.SetParent(timelineGo.transform, false);
        GameObject slotPrefabGo = Track(new GameObject("SlotPrefabStub", typeof(RectTransform), typeof(BattleTimelineSlotUI)));
        slotPrefabGo.SetActive(false);

        BattleTimelinePanel timelinePanel = timelineGo.AddComponent<BattleTimelinePanel>();
        SetPrivateField(timelinePanel, "slotContainer", slotContainerGo.GetComponent<RectTransform>());
        SetPrivateField(timelinePanel, "slotPrefab", slotPrefabGo.GetComponent<BattleTimelineSlotUI>());
        InvokePrivateMethod(timelinePanel, "Awake");
        FieldInfo hoveredCardField = typeof(BattleTimelinePanel).GetField("_hoveredCard", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(hoveredCardField);

        Card snipeCard = CreateCard("BridgeSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        Card selfCard = CreateCard("BridgeGuard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);

        CardHoverPreviewBridge bridgeA = new CardHoverPreviewBridge();
        CardHoverPreviewBridge bridgeB = new CardHoverPreviewBridge();

        // 1. 비소유 브리지의 Hide/ClearAll은 외부 활성 툴팁을 가로채지 않아야 함
        TooltipManager.Instance.ShowTooltip("외부 툴팁", "타 UI가 표시 중인 툴팁");
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf);
        Assert.IsFalse(bridgeA.IsShowingTooltip);

        bridgeA.HideKeywordTooltips();
        bridgeA.ClearAll(includeEffectArea: false);
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 브리지는 타 UI의 활성 툴팁을 닫으면 안 됩니다.");

        // 2. 브리지 A 표시(툴팁 + 타임라인 + 즉시 피해 + 전장 효과 범위) 후 브리지 B로 소유권 이전 시,
        //    브리지 A의 뒤늦은 ClearAll은 브리지 B의 4종 프리뷰를 모두 보존해야 함
        CardHoverPreviewContext ctxA = new CardHoverPreviewContext(selfCard, selfCard.cardData, null, true);
        CardHoverPreviewContext ctxB = new CardHoverPreviewContext(snipeCard, snipeCard.cardData, null, true);

        bridgeA.ShowEffectArea(in ctxA);
        bridgeA.ShowKeywordTooltips(in ctxA);
        bridgeA.ShowTimelinePreview(in ctxA);
        Assert.IsTrue(bridgeA.IsEffectAreaPreviewOwner);
        Assert.IsTrue(bridgeA.IsShowingTooltip);
        Assert.IsTrue(bridgeA.IsShowingTimelinePreview);
        Assert.IsTrue(bridgeA.IsShowingImmediateDamagePreview);
        Assert.AreSame(selfCard, hoveredCardField.GetValue(timelinePanel));
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        bridgeB.ShowEffectArea(in ctxB);
        bridgeB.ShowKeywordTooltips(in ctxB);
        bridgeB.ShowTimelinePreview(in ctxB);
        Assert.IsFalse(bridgeA.HasAnyActivePreview, "소유권이 브리지 B로 이전되면 브리지 A의 4종 소유권이 모두 무효화되어야 합니다.");
        Assert.IsTrue(bridgeB.IsEffectAreaPreviewOwner);
        Assert.IsTrue(bridgeB.IsShowingTooltip);
        Assert.IsTrue(bridgeB.IsShowingTimelinePreview);
        Assert.IsTrue(bridgeB.IsShowingImmediateDamagePreview);
        Assert.AreSame(snipeCard, hoveredCardField.GetValue(timelinePanel));
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        bridgeA.ClearAll(includeEffectArea: true);
        Assert.IsFalse(bridgeA.HasAnyActivePreview);
        Assert.IsTrue(bridgeB.IsEffectAreaPreviewOwner, "비소유 브리지 A의 ClearAll이 브리지 B의 전장 범위 소유권을 해제하면 안 됩니다.");
        Assert.IsTrue(bridgeB.IsShowingTooltip, "비소유 브리지 A의 ClearAll이 브리지 B의 툴팁 소유권을 해제하면 안 됩니다.");
        Assert.IsTrue(bridgeB.IsShowingTimelinePreview, "비소유 브리지 A의 ClearAll이 브리지 B의 타임라인 소유권을 해제하면 안 됩니다.");
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 브리지 A의 ClearAll이 브리지 B의 활성 툴팁을 닫으면 안 됩니다.");
        Assert.AreSame(snipeCard, hoveredCardField.GetValue(timelinePanel), "비소유 브리지 A의 ClearAll이 브리지 B의 타임라인 호버 카드를 지우면 안 됩니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "비소유 브리지 A의 ClearAll이 브리지 B의 전장 범위를 지우면 안 됩니다.");

        // 2-1. 빈 툴팁 결과(사용 불가 + 설명 없음 -> ShowCardTooltips가 HideTooltip 호출해 activeSelf == false) 시
        //      기존 툴팁 소유자(bridgeB)도 무효화되어 이후 외부 툴팁을 건드리지 않아야 함
        CardData emptyTooltipData = new CardData
        {
            cardName = "EmptyCard",
            displayName = "EmptyCard",
            description = string.Empty,
            defaultTags = new List<string> { "Unplayable" }
        };
        CardHoverPreviewContext emptyCtx = new CardHoverPreviewContext(null, emptyTooltipData, null, false);
        bridgeA.ShowKeywordTooltips(in emptyCtx);
        Assert.IsFalse(bridgeA.IsShowingTooltip);
        Assert.IsFalse(bridgeB.IsShowingTooltip, "빈 툴팁으로 HideTooltip이 수행되면 이전 소유자 B의 툴팁 소유권도 무효화되어야 합니다.");
        TooltipManager.Instance.ShowTooltip("외부 UI 툴팁", "빈 툴팁 이후 표시된 외부 툴팁");
        bridgeB.HideKeywordTooltips();
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "무효화된 이전 소유자 B가 외부 UI 툴팁을 닫으면 안 됩니다.");
        TooltipManager.Instance.HideTooltip();

        // 3. includeEffectArea == false라도 현재 소유자(bridgeB)이면 소유권 정리 및 범위 타일 해제·이동 복원이 수행되어야 함
        bridgeB.ClearAll(includeEffectArea: false);
        Assert.IsFalse(bridgeB.HasAnyActivePreview);
        Assert.IsFalse(CardHoverPreviewBridge.HasAnyStaticOwner);
        Assert.IsNull(hoveredCardField.GetValue(timelinePanel));
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        // 4. 비소유 상태에서 includeEffectArea == false 호출 시 외부 타일 상태에 간섭하지 않음
        bridgeB.ShowEffectArea(in ctxB);
        bridgeA.ClearAll(includeEffectArea: false);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        // 5. ReleaseAllOwnership은 타일·툴팁·타임라인 싱글턴을 건드리지 않고 본인 소유권만 해제함
        bridgeB.ShowKeywordTooltips(in ctxB);
        bridgeB.ShowTimelinePreview(in ctxB);
        bridgeA.ReleaseAllOwnership();
        Assert.IsTrue(bridgeB.IsEffectAreaPreviewOwner);
        Assert.IsTrue(bridgeB.IsShowingTooltip);
        Assert.IsTrue(bridgeB.IsShowingTimelinePreview);
        bridgeB.ReleaseAllOwnership();
        Assert.IsFalse(bridgeB.HasAnyActivePreview);
        Assert.IsFalse(CardHoverPreviewBridge.HasAnyStaticOwner);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        TooltipManager.Instance.HideTooltip();
        timelinePanel.ClearCardHoverPreview();

        // 6. TargetSelection 진행 중에는 ClearAll이 소유권과 툴팁·타임라인만 해제하고 타깃팅 타일은 보존함
        fx.Controller.TryUseCard(snipeCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.IsTrue(CardHoverPreviewBridge.IsPlayerTargetSelectionActive());

        // 타깃팅 중 skipIfTargetSelectionActive=true(기본)는 전장 범위를 덮어쓰지 않아야 함
        bridgeA.ShowEffectArea(in ctxA, skipIfTargetSelectionActive: true);
        Assert.IsFalse(bridgeA.IsEffectAreaPreviewOwner);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        bridgeA.ShowKeywordTooltips(in ctxA);
        bridgeA.ShowTimelinePreview(in ctxA);
        Assert.IsTrue(bridgeA.IsShowingTooltip);
        Assert.IsTrue(bridgeA.IsShowingTimelinePreview);
        Assert.IsFalse(bridgeA.IsShowingImmediateDamagePreview, "타깃팅 모드에서는 즉시 피해 미리보기가 활성화되면 안 됩니다.");

        bridgeA.ClearAll(includeEffectArea: true);
        Assert.IsFalse(bridgeA.HasAnyActivePreview);
        Assert.IsNull(hoveredCardField.GetValue(timelinePanel));
        Assert.IsFalse(TooltipManager.Instance.gameObject.activeSelf);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "타깃팅 중 ClearAll이 타깃팅 범위 타일을 지우면 안 됩니다.");
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count, "타깃팅 중 ClearAll이 이동 가능 칸을 오복원하면 안 됩니다.");
    }

    [Test]
    public void CardUI_OnDisable_TargetSelection_PoolReturn_OnDestroy_And_TooltipOwnership_PreserveInvariants()
    {
        BattleHoverFixture fx = CreateFixture(playerMoveRange: 1);
        TooltipManager.SetTooltipEnabled(true);

        GameObject canvasGo = Track(new GameObject("CardUIBridgeCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        TooltipManager.Instance.transform.SetParent(canvasGo.transform, false);

        Card snipeCard = CreateCard("FacadeSnipe", "SingleEnemy", fx.PlayerChar, minDist: 2, maxDist: 2);
        Card otherCard = CreateCard("FacadeGuard", "Self", fx.PlayerChar, minDist: 0, maxDist: 0);

        // 1. 비소유 CardUI의 Exit / SetInteractable(false) / OnDisable / ResetForPool은 외부 툴팁을 닫지 않아야 함
        CardUI nonOwnerCardUI = CreateHandCardUI(otherCard, "NonOwnerCardUI");
        nonOwnerCardUI.transform.SetParent(canvasGo.transform, false);
        TooltipManager.Instance.ShowTooltip("외부 UI 툴팁", "보존되어야 하는 툴팁");
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf);

        nonOwnerCardUI.OnPointerExit(null);
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 CardUI.OnPointerExit가 외부 툴팁을 닫으면 안 됩니다.");
        nonOwnerCardUI.SetInteractable(false);
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 CardUI.SetInteractable(false)가 외부 툴팁을 닫으면 안 됩니다.");
        nonOwnerCardUI.gameObject.SetActive(false);
        InvokePrivateMethod(nonOwnerCardUI, "OnDisable");
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 CardUI.OnDisable이 외부 툴팁을 닫으면 안 됩니다.");
        nonOwnerCardUI.ResetForPool();
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf, "비소유 CardUI.ResetForPool이 외부 툴팁을 닫으면 안 됩니다.");
        TooltipManager.Instance.HideTooltip();

        // 2. 호버로 전장 범위 + 툴팁을 소유한 상태에서 bShowEffectAreaUI=false 선행 대입 후 비정상 OnDisable 발생 시에도
        //    소유권과 전장 범위 타일·이동 가능 칸·툴팁이 모두 누수 없이 정리되어야 함
        CardUI ownerCardUI = CreateHandCardUI(snipeCard, "OwnerDisableCardUI");
        ownerCardUI.transform.SetParent(canvasGo.transform, false);
        ownerCardUI.OnPointerEnter(null);
        Assert.IsTrue(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.IsTrue(TooltipManager.Instance.gameObject.activeSelf);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        ownerCardUI.bShowEffectAreaUI = false;
        ownerCardUI.gameObject.SetActive(false);
        InvokePrivateMethod(ownerCardUI, "OnDisable");
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner, "비정상 OnDisable 시 소유권이 해제되어야 합니다.");
        Assert.IsFalse(TooltipManager.Instance.gameObject.activeSelf, "본인 소유 툴팁은 OnDisable 시 닫혀야 합니다.");
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "bShowEffectAreaUI=false 선행 후 OnDisable되어도 소유 중이던 전장 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "비타깃팅 비정상 OnDisable 후 이동 가능 칸이 복원되어야 합니다.");

        // 3. 호버 소유 상태에서 TargetSelection 진입 후 OnDisable 및 ResetForPool이 호출되어도 타깃팅 타일은 보존되고,
        //    소유권은 누수 없이 정리되며, 타깃팅 취소 시 이동 가능 칸이 정상 복원되어야 함
        ownerCardUI.gameObject.SetActive(true);
        InvokePrivateMethod(ownerCardUI, "OnEnable");
        ownerCardUI.bShowEffectAreaUI = true;
        ownerCardUI.OnPointerEnter(null);
        Assert.IsTrue(CardHoverPreviewBridge.HasActiveEffectAreaOwner);

        fx.Controller.TryUseCard(snipeCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        ownerCardUI.gameObject.SetActive(false);
        InvokePrivateMethod(ownerCardUI, "OnDisable");
        ownerCardUI.ResetForPool();
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "타깃팅 중 OnDisable/ResetForPool이 타깃팅 타일을 지우면 안 됩니다.");
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        fx.Controller.CancelCurrentState();
        Assert.AreEqual(PlayerControlState.Normal, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        // 4. 호버 소유 중인 CardUI가 OnDestroy()될 때 정적 소유권 참조가 누수되지 않고, 이후 새 카드 호버/이탈이 정상 동작해야 함
        CardUI destroyedCardUI = CreateHandCardUI(snipeCard, "DestroyedOwnerCardUI");
        destroyedCardUI.transform.SetParent(canvasGo.transform, false);
        destroyedCardUI.OnPointerEnter(null);
        Assert.IsTrue(CardHoverPreviewBridge.HasActiveEffectAreaOwner);

        InvokePrivateMethod(destroyedCardUI, "OnDestroy");
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner, "OnDestroy 시 정적 전장 범위 소유권이 해제되어야 합니다.");

        CardUI reentryCardUI = CreateHandCardUI(otherCard, "ReentryCardUI");
        reentryCardUI.transform.SetParent(canvasGo.transform, false);
        reentryCardUI.OnPointerEnter(null);
        Assert.IsTrue(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        reentryCardUI.OnPointerExit(null);
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "파괴 후 재진입 카드 호버 이탈 시 이동 가능 칸이 정상 복원되어야 합니다.");

        // 5. OnEndDrag 임계치 초과 시 OnCardClick이 TargetSelection 진입을 유발하면 직후 ClearEffectArea가 타깃팅 타일을 보존해야 함
        CardUI dragCardUI = CreateHandCardUI(snipeCard, "DragTargetingCardUI");
        dragCardUI.transform.SetParent(canvasGo.transform, false);
        dragCardUI.playDragThresholdY = 140f;
        dragCardUI.SetHandSlot(Vector2.zero, Vector3.one, 0);
        dragCardUI.OnCardClick.AddListener(() => fx.Controller.TryUseCard(snipeCard));

        dragCardUI.OnBeginDrag(null);
        Assert.IsTrue(dragCardUI.IsDragging);
        dragCardUI.CachedRectTransform.anchoredPosition = new Vector2(0f, 180f);
        dragCardUI.OnEndDrag(null);

        Assert.IsFalse(dragCardUI.IsDragging);
        Assert.AreEqual(PlayerControlState.TargetSelection, fx.Controller.controlState);
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "OnEndDrag 시전 직후 진입한 TargetSelection 범위 타일이 유지되어야 합니다.");
        Assert.AreEqual(0, fx.Controller.PlayerMove.canMoveTiles.Count);

        fx.Controller.CancelCurrentState();
        Assert.AreEqual(PlayerControlState.Normal, fx.Controller.controlState);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        // 6. 드래그 중(UIDragInputGuard 활성 상태) SetDiscarding(true) / ResetForPool() 호출 시
        //    드래그 가드가 선행 해제되어 이동 가능 칸 표시가 누락 없이 즉시 복원되어야 함
        CardUI dragDiscardUI = CreateHandCardUI(snipeCard, "DragDiscardCardUI");
        dragDiscardUI.transform.SetParent(canvasGo.transform, false);
        dragDiscardUI.OnBeginDrag(null);
        Assert.IsTrue(dragDiscardUI.IsDragging);
        Assert.IsTrue(UIDragInputGuard.IsAnyUIDragging);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f);

        dragDiscardUI.SetDiscarding(true);
        Assert.IsFalse(dragDiscardUI.IsDragging);
        Assert.IsFalse(UIDragInputGuard.IsAnyUIDragging);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "드래그 중 SetDiscarding(true) 시 전장 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "드래그 중 SetDiscarding(true) 시 드래그 가드 선행 해제로 이동 가능 칸이 복원되어야 합니다.");

        CardUI dragResetUI = CreateHandCardUI(snipeCard, "DragResetCardUI");
        dragResetUI.transform.SetParent(canvasGo.transform, false);
        dragResetUI.OnBeginDrag(null);
        Assert.IsTrue(dragResetUI.IsDragging);
        Assert.IsTrue(UIDragInputGuard.IsAnyUIDragging);
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f);

        dragResetUI.ResetForPool();
        Assert.IsFalse(dragResetUI.IsDragging);
        Assert.IsFalse(UIDragInputGuard.IsAnyUIDragging);
        Assert.AreEqual(0f, fx.Indicator.GetMaskPixel(5, 3).r, 0.01f, "드래그 중 ResetForPool() 시 전장 범위 타일이 해제되어야 합니다.");
        Assert.AreEqual(1f, fx.Indicator.GetMaskPixel(4, 3).r, 0.01f, "드래그 중 ResetForPool() 시 드래그 가드 선행 해제로 이동 가능 칸이 복원되어야 합니다.");
    }
}
