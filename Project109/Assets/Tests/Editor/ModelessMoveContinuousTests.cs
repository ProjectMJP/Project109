using System;
using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[TestFixture]
public class ModelessMoveContinuousTests
{
    private sealed class SyncMoveCanceler : IOnBeforeMove
    {
        public bool ShouldCancel { get; set; }
        public Action OnBeforeMoveAction { get; set; }
        public int CallCount { get; private set; }

        public void OnBeforeMove(ref MoveInfo info)
        {
            CallCount++;
            OnBeforeMoveAction?.Invoke();
            if (ShouldCancel)
            {
                info.isCanceled = true;
            }
        }
    }

    private sealed class StubTurnController : ICharacterController
    {
        public Character controlledCharacter { get; }

        public StubTurnController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Character> _createdCharacters = new List<Character>();
    private readonly List<PlayerBattleController> _createdControllers = new List<PlayerBattleController>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<Camera> _disabledSceneMainCameras = new List<Camera>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < _createdCharacters.Count; i++)
        {
            Character c = _createdCharacters[i];
            if (c != null && c.characterMove != null)
            {
                c.characterMove.StopMoving();
            }
        }
        _createdCharacters.Clear();

        for (int i = _createdBattleManagers.Count - 1; i >= 0; i--)
        {
            if (_createdBattleManagers[i] != null)
            {
                _createdBattleManagers[i].Dispose();
            }
        }
        _createdBattleManagers.Clear();

        for (int i = _createdControllers.Count - 1; i >= 0; i--)
        {
            if (_createdControllers[i] != null)
            {
                _createdControllers[i].Dispose();
            }
        }
        _createdControllers.Clear();

        for (int i = _createdPlayers.Count - 1; i >= 0; i--)
        {
            if (_createdPlayers[i] != null)
            {
                _createdPlayers[i].Dispose();
            }
        }
        _createdPlayers.Clear();

        ActionQueueManager queueManager = UnityEngine.Object.FindFirstObjectByType<ActionQueueManager>();
        if (queueManager != null)
        {
            queueManager.ClearQueue();
            UnityEngine.Object.DestroyImmediate(queueManager.gameObject);
        }
        SetStaticField<ActionQueueManager>("_instance", null);

        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<BattleSideUnitHUDPanel>("Instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        for (int i = 0; i < _disabledSceneMainCameras.Count; i++)
        {
            Camera cam = _disabledSceneMainCameras[i];
            if (cam != null)
            {
                cam.enabled = true;
            }
        }
        _disabledSceneMainCameras.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private GameMap CreateTestGameMap(int width = 5, int height = 5)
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

    private Camera CreateTestMainCamera(Vector3 lookCenter)
    {
        Camera[] existingCameras = Camera.allCameras;
        for (int i = 0; i < existingCameras.Length; i++)
        {
            Camera existing = existingCameras[i];
            if (existing != null && existing.enabled && existing.CompareTag("MainCamera"))
            {
                existing.enabled = false;
                _disabledSceneMainCameras.Add(existing);
            }
        }

        GameObject camGo = Track(new GameObject("TestMainCamera", typeof(Camera)));
        camGo.tag = "MainCamera";
        camGo.transform.position = lookCenter + new Vector3(0f, 10f, 0f);
        camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        Camera cam = camGo.GetComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 6f;
        return cam;
    }

    private Character CreateTestCharacter(string name, CharacterFaction faction, Tile startTile, int moveRange = 3)
    {
        GameObject charGo = Track(new GameObject(name));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        int moveCost = CharacterStat.DefaultMoveStaminaCost;
        float maxStam = Mathf.Max(12f, Mathf.Max(0, moveRange) * moveCost);
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = maxStam,
            staminaRegenPerSecond = 0f,
            moveStaminaCost = moveCost
        });
        character.curStamina = Mathf.Max(0, moveRange) * moveCost;
        character.characterMove.moveSpeed = 0.001f;
        character.currentState = CharacterState.Idle;
        if (startTile != null)
        {
            character.characterMove.SetCurrentTile(startTile);
            charGo.transform.position = startTile.transform.position;
        }
        _createdCharacters.Add(character);
        return character;
    }

    private (Player player, PlayerBattleController controller) CreateTestPlayerController(Character character)
    {
        Player player = new Player(character);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdControllers.Add(controller);
        return (player, controller);
    }

    private (BattleUIPanel battleUI, BattleHandPanel handPanel, TextMeshProUGUI drawCountText)
        CreateAndBindBattleUI(Player player, PlayerBattleController controller)
    {
        GameObject canvasGo = Track(new GameObject("TestBattleUICanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        GameObject battleUIGo = Track(new GameObject("BattleUIPanel", typeof(RectTransform)));
        battleUIGo.transform.SetParent(canvasGo.transform, false);
        battleUIGo.SetActive(false);

        BattleUIPanel battleUI = battleUIGo.AddComponent<BattleUIPanel>();

        GameObject handGo = Track(new GameObject("BattleHandPanel", typeof(RectTransform)));
        handGo.transform.SetParent(battleUIGo.transform, false);
        BattleHandPanel handPanel = handGo.AddComponent<BattleHandPanel>();

        GameObject handContentGo = Track(new GameObject("HandContent", typeof(RectTransform)));
        handContentGo.transform.SetParent(handGo.transform, false);
        handPanel.contentTransform = handContentGo.transform;

        GameObject drawCountGo = Track(new GameObject("DrawCountText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        drawCountGo.transform.SetParent(handGo.transform, false);
        TextMeshProUGUI drawCountText = drawCountGo.GetComponent<TextMeshProUGUI>();
        SetPrivateField(handPanel, "drawCountText", drawCountText);

        GameObject endTurnGo = Track(new GameObject("EndTurnButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(BattlePointerHoverForwarder)));
        endTurnGo.transform.SetParent(battleUIGo.transform, false);
        Button endTurnButton = endTurnGo.GetComponent<Button>();

        SetPrivateField(battleUI, "battleHandPanel", handPanel);
        SetPrivateField(battleUI, "endTurnButton", endTurnButton);

        battleUIGo.SetActive(true);
        InvokePrivateMethod(handPanel, "Awake");
        InvokePrivateMethod(battleUI, "Awake");
        InvokePrivateMethod(battleUI, "OnEnable");
        InvokePrivateMethod(handPanel, "OnEnable");

        battleUI.BindPlayer(player, controller);

        return (battleUI, handPanel, drawCountText);
    }

    private (RunManager runManager, BattleManager battleManager) CreateTestBattleManager(ICharacterController activeTurnController, BattleState state = BattleState.TurnInProgress)
    {
        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);

        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public).SetValue(runManager, battleManager);
        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, state);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, activeTurnController);

        return (runManager, battleManager);
    }

    private PlayerInputController CreateMockInputController()
    {
        GameObject inputGo = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController inputCtrl = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", inputCtrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        return inputCtrl;
    }

    private static void ClickTile(PlayerBattleController controller, Camera cam, Tile tile)
    {
        Vector2 screenPos = cam.WorldToScreenPoint(tile.transform.position);
        InvokePrivateMethod(controller, "HandleGlobalClick", screenPos);
    }

    private static void CompleteSimulatedMove(Character character, params Tile[] stepTiles)
    {
        character.characterMove.StopMoving();
        Tile lastTile = null;
        if (stepTiles != null)
        {
            for (int i = 0; i < stepTiles.Length; i++)
            {
                Tile step = stepTiles[i];
                if (step == null) continue;
                character.characterMove.StepToTile(step, MoveFlag.Normal, triggerTileHazards: false, consumeMoveStamina: true);
                lastTile = step;
            }
        }
        if (lastTile != null)
        {
            character.transform.position = lastTile.transform.position;
        }
        character.currentState = CharacterState.Idle;
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"메서드 '{methodName}'를 {target.GetType().Name}에서 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"필드 '{fieldName}'을(를) {target.GetType().Name}에서 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"필드 '{fieldName}'을(를) {target.GetType().Name}에서 찾을 수 없습니다.");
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

    [Test]
    public void ModelessMove_WithRemainingMoveRange_RecomputesReachableTilesAndKeepsHandVisible()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile firstDest = gameMap.GetTile(2, 1);
        Tile secondDest = gameMap.GetTile(3, 1);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        var (battleUI, handPanel, _) = CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        controller.RefreshModelessMoveTiles();
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.IsTrue(handPanel.contentTransform.gameObject.activeSelf);
        Assert.IsTrue(playerMove.canMoveTiles.Contains(firstDest));
        Assert.IsTrue(playerMove.canMoveTiles.Contains(gameMap.GetTile(0, 0)), "초기 위치 (1,1)에서 거리 2인 (0,0)은 이동 가능해야 합니다.");
        Assert.IsFalse(playerMove.canMoveTiles.Contains(startTile));

        // 1칸 이동 (1,1) -> (2,1), 스텝 도착 전에는 curMoveRange가 사전 일괄 차감되지 않고 하이라이트만 정리됨
        ClickTile(controller, cam, firstDest);
        int tokenAfterFirstMove = GetPrivateField<int>(controller, "_moveRequestToken");

        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles(), "스텝 단위 이동 스태미나 차감 규약에 따라 첫 스텝 도착 전에는 가용 이동 칸수가 유지되어야 합니다.");
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);

        // (2,1) 도착 및 이동 완료 콜백 실행 (스텝 도착 시 1칸 차감 -> 남은 이동력 2)
        CompleteSimulatedMove(playerChar, firstDest);
        controller.HandleBattleMoveCompleted(tokenAfterFirstMove);

        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.IsTrue(handPanel.contentTransform.gameObject.activeSelf, "Modeless 상태에서는 손패가 항상 표시되어야 합니다.");
        Assert.AreEqual(2, playerChar.GetAffordableMoveTiles());

        // 새 타일 (2,1) 기준으로 거리 2 이내 타일이 재계산되어야 함
        Assert.IsTrue(playerMove.canMoveTiles.Contains(startTile), "새 위치 (2,1)에서 (1,1)은 거리 1로 이동 가능해야 합니다.");
        Assert.IsTrue(playerMove.canMoveTiles.Contains(gameMap.GetTile(4, 1)), "새 위치 (2,1)에서 (4,1)은 거리 2로 이동 가능해야 합니다.");
        Assert.IsFalse(playerMove.canMoveTiles.Contains(firstDest), "현재 서 있는 (2,1)은 이동 가능 목록에서 제외되어야 합니다.");
        Assert.IsFalse(playerMove.canMoveTiles.Contains(gameMap.GetTile(0, 0)), "새 위치 (2,1)에서 (0,0)은 거리 3이므로 범위 2로는 도달 불가여야 합니다.");

        // 연속으로 두 번째 이동 (2,1) -> (3,1), 남은 이동력 1
        ClickTile(controller, cam, secondDest);
        int tokenAfterSecondMove = GetPrivateField<int>(controller, "_moveRequestToken");
        CompleteSimulatedMove(playerChar, secondDest);
        controller.HandleBattleMoveCompleted(tokenAfterSecondMove);

        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(1, playerChar.GetAffordableMoveTiles());
        Assert.IsTrue(playerMove.canMoveTiles.Contains(gameMap.GetTile(4, 1)));
        Assert.IsFalse(playerMove.canMoveTiles.Contains(startTile));
    }

    [Test]
    public void ModelessMove_WhenMoveExhaustsRange_ClearsMoveTiles()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile destTile = gameMap.GetTile(4, 1);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        var (_, handPanel, _) = CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        controller.RefreshModelessMoveTiles();
        Assert.IsTrue(playerMove.canMoveTiles.Contains(destTile));

        // 3칸 전부 소모하는 이동 시작 (1,1) -> (2,1) -> (3,1) -> (4,1)
        ClickTile(controller, cam, destTile);
        int moveToken = GetPrivateField<int>(controller, "_moveRequestToken");
        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles(), "스텝 도착 전에는 이동 스태미나가 사전 차감되지 않아야 합니다.");
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);

        // 3스텝 도착 완료 후 잔여 스태미나 0 -> 이동 가능 타일 자동 정리
        CompleteSimulatedMove(playerChar, gameMap.GetTile(2, 1), gameMap.GetTile(3, 1), destTile);
        controller.HandleBattleMoveCompleted(moveToken);

        Assert.AreEqual(0, playerChar.GetAffordableMoveTiles());
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);
        Assert.IsTrue(handPanel.contentTransform.gameObject.activeSelf);
    }

    [Test]
    public void ModelessMove_WhenRemainingRangePositiveButNoReachableTiles_ClearsMoveTiles()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(1f, 0f, 1f));
        Tile startTile = gameMap.GetTile(1, 0);
        Tile cornerDest = gameMap.GetTile(0, 0);
        gameMap.GetTile(0, 1).terrainType = TerrainType.Wall;

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        var (_, handPanel, _) = CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        controller.RefreshModelessMoveTiles();
        Assert.IsTrue(playerMove.canMoveTiles.Contains(cornerDest));

        // 모서리 (0,0)으로 1칸 이동 (스텝 도착 시 잔여 이동력 2)
        ClickTile(controller, cam, cornerDest);
        int moveToken = GetPrivateField<int>(controller, "_moveRequestToken");
        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles());

        // 도착 시점 직전 (1,0) 타일도 벽/유닛으로 막혀 (0,0)이 완전히 고립된 상황 구성
        CompleteSimulatedMove(playerChar, cornerDest);
        startTile.terrainType = TerrainType.Wall;

        controller.HandleBattleMoveCompleted(moveToken);

        Assert.AreEqual(2, playerChar.GetAffordableMoveTiles(), "이동 스태미나는 남아 있어야 합니다.");
        Assert.AreEqual(0, playerMove.canMoveTiles.Count, "도달 가능한 타일이 0개여야 합니다.");
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.IsTrue(handPanel.contentTransform.gameObject.activeSelf);
    }

    [Test]
    public void ModelessMove_WhenCanceledMidMove_IgnoresStaleCompletionCallback()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile destTile = gameMap.GetTile(2, 1);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        controller.RefreshModelessMoveTiles();
        ClickTile(controller, cam, destTile);
        int staleToken = GetPrivateField<int>(controller, "_moveRequestToken");

        // 이동 도중 취소
        controller.CancelCurrentState();
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);

        // 지연된 이전 이동 완료 콜백 도착 시 무시되어야 함
        CompleteSimulatedMove(playerChar, destTile);
        controller.HandleBattleMoveCompleted(staleToken);

        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);
    }

    [Test]
    public void ModelessMove_WhenTurnOrBattleInterruptedMidMove_IgnoresStaleCompletionCallback()
    {
        CreateMockInputController();
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile destTile = gameMap.GetTile(2, 1);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        CreateAndBindBattleUI(player, controller);
        var (_, battleManager) = CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        // 1. OnTurnEnd() 중단 시 stale 콜백 무시
        controller.OnTurnStart();
        ClickTile(controller, cam, destTile);
        int turnEndStaleToken = GetPrivateField<int>(controller, "_moveRequestToken");

        controller.OnTurnEnd();
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);

        CompleteSimulatedMove(playerChar, destTile);
        controller.HandleBattleMoveCompleted(turnEndStaleToken);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);

        // 2. RequestEndTurn() 중단 시 stale 콜백 무시 (Idle 상태에서 턴 종료 요청)
        playerChar.curStamina = 12f;
        controller.OnTurnStart();
        int requestEndTurnStaleToken = GetPrivateField<int>(controller, "_moveRequestToken");
        controller.RequestEndTurn();
        controller.HandleBattleMoveCompleted(requestEndTurnStaleToken);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);

        // 3. OnBattleEnd() 중단 시 stale 콜백 무시
        playerChar.curStamina = 12f;
        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, BattleState.TurnInProgress);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, controller);
        controller.OnTurnStart();
        ClickTile(controller, cam, startTile);
        int battleEndStaleToken = GetPrivateField<int>(controller, "_moveRequestToken");

        controller.OnBattleEnd();
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        CompleteSimulatedMove(playerChar, startTile);
        controller.HandleBattleMoveCompleted(battleEndStaleToken);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);

        // 4. 토큰이 유효해도 턴 소유자가 타 컨트롤러로 바뀐 경우 이동 가능 타일을 정리해야 함
        Character enemyChar = CreateTestCharacter("Enemy", CharacterFaction.Enemy, gameMap.GetTile(4, 4), moveRange: 2);
        StubTurnController enemyTurnController = new StubTurnController(enemyChar);
        Character isolatedChar = CreateTestCharacter("TurnCheckPlayer", CharacterFaction.Player, gameMap.GetTile(0, 4), moveRange: 3);
        var (isolatedPlayer, isolatedCtrl) = CreateTestPlayerController(isolatedChar);
        CreateAndBindBattleUI(isolatedPlayer, isolatedCtrl);

        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, BattleState.TurnInProgress);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, isolatedCtrl);
        isolatedCtrl.RefreshModelessMoveTiles();
        int turnCheckToken = GetPrivateField<int>(isolatedCtrl, "_moveRequestToken");

        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, enemyTurnController);
        isolatedCtrl.HandleBattleMoveCompleted(turnCheckToken);
        Assert.AreEqual(PlayerControlState.Normal, isolatedCtrl.controlState);
        Assert.AreEqual(0, isolatedCtrl.PlayerMove.canMoveTiles.Count);
    }

    [Test]
    public void ModelessMove_WhenPlayerDiesMidMove_NeverRestoresMoveTiles()
    {
        CreateMockInputController();
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile destTile = gameMap.GetTile(2, 1);
        Tile enemyTile = gameMap.GetTile(4, 4);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        Character enemyChar = CreateTestCharacter("Enemy", CharacterFaction.Enemy, enemyTile, moveRange: 2);
        var (player, controller) = CreateTestPlayerController(playerChar);
        CreateAndBindBattleUI(player, controller);

        GameObject runGo = Track(new GameObject("DeathTestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);
        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);
        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public).SetValue(runManager, battleManager);

        StubTurnController enemyController = new StubTurnController(enemyChar);
        battleManager.InitBattle(
            new List<ICharacterController> { controller },
            new List<ICharacterController> { enemyController });
        battleManager.RequestTurnStart(playerChar);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");

        ClickTile(controller, cam, destTile);
        int staleToken = GetPrivateField<int>(controller, "_moveRequestToken");

        // 1. 전투 중 피격 사망 -> BattleManager가 턴/전투 종료 및 토큰 무효화 -> 지연 콜백 무시 검증
        playerChar.TakeDamage(enemyChar, 999f);
        Assert.IsTrue(playerChar.isDead);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);

        controller.HandleBattleMoveCompleted(staleToken);
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.AreEqual(0, playerMove.canMoveTiles.Count);

        // 2. 외부 전투 이벤트 없이 isDead만 true인 상태에서 HandleBattleMoveCompleted가 호출되어도 이동 가능 타일을 정리해야 함
        Character isolatedChar = CreateTestCharacter("IsolatedDeadPlayer", CharacterFaction.Player, gameMap.GetTile(0, 4), moveRange: 3);
        var (isolatedPlayer, isolatedCtrl) = CreateTestPlayerController(isolatedChar);
        var (isolatedUI, _, _) = CreateAndBindBattleUI(isolatedPlayer, isolatedCtrl);
        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, BattleState.TurnInProgress);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, isolatedCtrl);
        isolatedUI.SetTurnActive(true);
        isolatedCtrl.RefreshModelessMoveTiles();
        int currentToken = GetPrivateField<int>(isolatedCtrl, "_moveRequestToken");
        isolatedChar.isDead = true;

        isolatedCtrl.HandleBattleMoveCompleted(currentToken);
        Assert.AreEqual(PlayerControlState.Normal, isolatedCtrl.controlState);
        Assert.AreEqual(0, isolatedCtrl.PlayerMove.canMoveTiles.Count);
    }

    [Test]
    public void ExecuteMoveToTile_ForwardsOnMoveCompleted_AndHandlesSynchronousCompletionSafely()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 1);
        Tile destTile = gameMap.GetTile(2, 1);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        PlayerBattleMove playerMove = GetPrivateField<PlayerBattleMove>(controller, "playerMove");
        SyncMoveCanceler syncCanceler = new SyncMoveCanceler { ShouldCancel = true };
        playerChar.eventBus.Add<IOnBeforeMove>(syncCanceler);

        try
        {
            // 1. PlayerBattleMove.ExecuteMoveToTile이 onMoveCompleted를 CharacterMove.MoveAlongPath에 직접 전달하는지 검증
            playerMove.CheckCanMoveTiles();
            bool directCallbackInvoked = false;
            bool startedDirect = playerMove.ExecuteMoveToTile(destTile, () => directCallbackInvoked = true);

            Assert.IsTrue(startedDirect);
            Assert.AreEqual(1, syncCanceler.CallCount);
            Assert.IsTrue(directCallbackInvoked, "ExecuteMoveToTile의 onMoveCompleted가 동기 완료 시에도 전달되어야 합니다.");

            // 2. HandleGlobalClick 경로에서 동기 완료 발생 시 pendingSyncCompletion이 ClearCanMoveTiles 이후에 처리되어야 함
            playerChar.curStamina = 12f;
            playerChar.currentState = CharacterState.Idle;
            controller.RefreshModelessMoveTiles();

            ClickTile(controller, cam, destTile);

            // BeforeMove 취소로 0칸 이동 동기 완료되었으므로 스태미나(3칸)는 그대로 보존되고,
            // 동기 완료 후 CheckCanMoveTiles가 ClearCanMoveTiles 이후 실행되므로 타일이 살아 있어야 함
            Assert.AreEqual(3, playerChar.GetAffordableMoveTiles(), "BeforeMove로 이동이 취소(0칸 이동)되면 이동 스태미나가 차감되지 않아야 합니다.");
            Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
            Assert.IsTrue(playerMove.canMoveTiles.Count > 0, "동기 완료 콜백이 ClearCanMoveTiles() 이후 실행되어 새 이동 가능 타일이 유지되어야 합니다.");

            // 3. 남은 스태미나가 이동 불가(0)가 되는 동기 완료 시에는 이동 가능 타일이 정리되어야 함
            playerChar.curStamina = 4f;
            syncCanceler.OnBeforeMoveAction = () => playerChar.curStamina = 0f;
            ClickTile(controller, cam, destTile);
            syncCanceler.OnBeforeMoveAction = null;

            Assert.AreEqual(0, playerChar.GetAffordableMoveTiles());
            Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
            Assert.AreEqual(0, playerMove.canMoveTiles.Count);
        }
        finally
        {
            playerChar.eventBus.Remove<IOnBeforeMove>(syncCanceler);
        }
    }

    [Test]
    public void GetReachableTiles_BlockedByLivingEnemy_ExcludesDetourExceedingRangeAndIncludesWithinRange()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Tile startTile = gameMap.GetTile(0, 2);
        Tile enemyTile = gameMap.GetTile(1, 2);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        Character enemyChar = CreateTestCharacter("Enemy", CharacterFaction.Enemy, enemyTile, moveRange: 2);

        List<Tile> reachableTiles = new List<Tile>(32);
        gameMap.GetReachableTiles(startTile, 3, playerChar.characterMove, reachableTiles);

        Assert.IsFalse(reachableTiles.Contains(enemyTile), "살아있는 적이 점유한 타일은 이동 가능 범위에 포함되면 안 됩니다.");
        Assert.IsTrue(reachableTiles.Contains(gameMap.GetTile(2, 2)), "육각 우회 거리 3인 (2,2)는 이동 가능해야 합니다.");
        Assert.IsFalse(reachableTiles.Contains(gameMap.GetTile(3, 2)), "육각 우회 거리 4인 (3,2)는 이동력 3으로 도달 불가여야 합니다.");
        Assert.IsTrue(reachableTiles.Contains(gameMap.GetTile(2, 3)), "우회 거리 3인 (2,3)은 이동 가능해야 합니다.");
        Assert.IsTrue(reachableTiles.Contains(gameMap.GetTile(2, 1)), "우회 거리 3인 (2,1)은 이동 가능해야 합니다.");

        enemyChar.isDead = true;
        gameMap.GetReachableTiles(startTile, 3, playerChar.characterMove, reachableTiles);

        Assert.IsTrue(reachableTiles.Contains(gameMap.GetTile(2, 2)), "사망한 적 타일은 통과 가능하므로 (2,2)에 도달 가능해야 합니다.");
        Assert.IsTrue(reachableTiles.Contains(gameMap.GetTile(3, 2)), "사망한 적 타일은 통과 가능하므로 (3,2)에 도달 가능해야 합니다.");
    }

    [Test]
    public void ExecuteMoveToTile_WhenDetourExceedsMoveRangeOrTargetBlocked_RejectsMoveAndPreservesState()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Tile startTile = gameMap.GetTile(0, 2);
        Tile blockerTile = gameMap.GetTile(1, 2);
        Tile detourTargetTile = gameMap.GetTile(3, 2);
        Tile occupiedTargetTile = gameMap.GetTile(0, 3);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        PlayerBattleMove playerMove = new PlayerBattleMove(playerChar.characterMove);

        // 장애물/적이 없는 상태에서 이동 가능 타일 목록을 먼저 캐시 (detourTargetTile, occupiedTargetTile 포함)
        playerMove.CheckCanMoveTiles();
        Assert.IsTrue(playerMove.canMoveTiles.Contains(detourTargetTile));
        Assert.IsTrue(playerMove.canMoveTiles.Contains(occupiedTargetTile));

        // 직선 경로를 막는 적 배치 -> 실제 육각 우회 경로 길이는 4로 curMoveRange(3) 초과
        CreateTestCharacter("BlockerEnemy", CharacterFaction.Enemy, blockerTile, moveRange: 2);
        bool detourStarted = playerMove.ExecuteMoveToTile(detourTargetTile);

        Assert.IsFalse(detourStarted, "실제 우회 경로 길이가 curMoveRange를 초과하면 이동이 거부되어야 합니다.");
        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles());
        Assert.AreEqual(CharacterState.Idle, playerChar.currentState);
        Assert.AreSame(startTile, playerChar.characterMove.GetCurrentTile());

        // 캐시된 목표 타일에 다른 생존 유닛이 들어온 경우에도 진입 거부 검증
        CreateTestCharacter("TargetOccupantEnemy", CharacterFaction.Enemy, occupiedTargetTile, moveRange: 2);
        bool occupiedStarted = playerMove.ExecuteMoveToTile(occupiedTargetTile);

        Assert.IsFalse(occupiedStarted, "목표 타일이 생존 유닛에 의해 점유된 경우 이동이 거부되어야 합니다.");
        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles());
        Assert.AreEqual(CharacterState.Idle, playerChar.currentState);
        Assert.AreSame(startTile, playerChar.characterMove.GetCurrentTile());
    }

    [Test]
    public void ModelessMove_WhenMoveUnavailable_ClearsTiles_AndAutoRecovers()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        Tile startTile = gameMap.GetTile(2, 2);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 2);
        var (player, controller) = CreateTestPlayerController(playerChar);
        var (battleUI, _, _) = CreateAndBindBattleUI(player, controller);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        controller.OnBattleStart();
        battleUI.SetTurnActive(true);
        controller.RefreshModelessMoveTiles();
        Assert.IsTrue(controller.CanMoveNow());
        Assert.Greater(controller.PlayerMove.canMoveTiles.Count, 0);

        // 1. 턴 도중 스태미나가 0이 되면 이동 가능 타일 자동 정리
        playerChar.curStamina = 0f;
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.IsFalse(controller.CanMoveNow());
        Assert.AreEqual(0, controller.PlayerMove.canMoveTiles.Count);

        // 2. 턴 도중 스태미나 회복 시 즉시 이동 가능 타일 자동 복구
        playerChar.curStamina = 8f;
        Assert.IsTrue(controller.CanMoveNow());
        Assert.Greater(controller.PlayerMove.canMoveTiles.Count, 0);

        // 3. 속박(Root) 효과 부여 시 이동 가능 타일 자동 정리 -> 해제 시 자동 복구
        EffectData rootData = new EffectData
        {
            effectName = "Root",
            displayName = "속박",
            effectType = EffectType.Debuff,
            clockType = EffectClockType.Turn,
            maxStack = 1
        };
        Effect rootEffect = new Effect(rootData, null);
        playerChar.effectManager.AddEffect(playerChar, rootEffect, 1, 1f);

        Assert.IsFalse(controller.CanMoveNow());
        Assert.AreEqual(0, controller.PlayerMove.canMoveTiles.Count);

        playerChar.effectManager.RemoveEffect(rootEffect);
        Assert.IsTrue(controller.CanMoveNow());
        Assert.Greater(controller.PlayerMove.canMoveTiles.Count, 0);

        // 4. 사방 인접 6타일이 모두 벽으로 막히면 이동력이 남아 있어도 이동 불가
        Vector2Int origin = startTile.GetCoord();
        for (int dir = 0; dir < 6; dir++)
        {
            Vector2Int neighborCoord = HexMath.Step(origin, (LookDirection)dir, 1);
            Tile neighbor = gameMap.GetTile(neighborCoord);
            if (neighbor != null)
            {
                neighbor.terrainType = TerrainType.Wall;
            }
        }

        controller.RefreshModelessMoveTiles();
        Assert.IsFalse(controller.CanMoveNow());
        Assert.AreEqual(0, controller.PlayerMove.canMoveTiles.Count);
    }

    [Test]
    public void MoveStaminaCost_DeductsPerStep_DiscountAndMinClamp_BlocksWhenInsufficient_AndForcedDashDoNotSpend()
    {
        GameMap gameMap = CreateTestGameMap(6, 5);
        Tile t0 = gameMap.GetTile(1, 2);
        Tile t1 = gameMap.GetTile(2, 2);
        Tile t2 = gameMap.GetTile(3, 2);
        Tile t3 = gameMap.GetTile(4, 2);
        Tile t4 = gameMap.GetTile(5, 2);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, t0, moveRange: 3);
        Assert.AreEqual(4, playerChar.CurrentMoveStaminaCost);
        Assert.AreEqual(12, playerChar.CurStaminaInt);
        Assert.AreEqual(3, playerChar.GetAffordableMoveTiles());

        // 1. 스텝당 4 스태미나 차감 (12 -> 8 -> 4 -> 0) 및 부족 시 차단
        Assert.IsTrue(playerChar.characterMove.StepToTile(t1, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true));
        Assert.AreEqual(8, playerChar.CurStaminaInt);

        // 2. 모디파이어 할인 (-1 -> 단가 3) 및 최소 하한 클램프 (-10 -> 최소 1)
        playerChar.AddOrRefreshStatModifier("RelicDiscount", StatTargetRegistry.MoveStaminaCostId, StatModifierOp.Flat, -1f, StatModifierLifetime.Permanent, 0f, false);
        Assert.AreEqual(3, playerChar.CurrentMoveStaminaCost);
        Assert.IsTrue(playerChar.characterMove.StepToTile(t2, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true));
        Assert.AreEqual(5, playerChar.CurStaminaInt, "할인 단가 3 적용 시 8 -> 5로 차감되어야 합니다.");

        playerChar.AddOrRefreshStatModifier("HeavyDiscount", StatTargetRegistry.MoveStaminaCostId, StatModifierOp.Flat, -10f, StatModifierLifetime.UntilTurnEnd, 0f, true);
        Assert.AreEqual(Character.MinMoveStaminaCost, playerChar.CurrentMoveStaminaCost, "이동 비용 할인 중첩 시 최소 하한 1로 클램프되어야 합니다.");
        playerChar.RemoveStatModifier("HeavyDiscount");
        playerChar.RemoveStatModifier("RelicDiscount");
        Assert.AreEqual(4, playerChar.CurrentMoveStaminaCost);

        // 3. AcidZone(+1 이동 비용) 진입 후 잔여 스태미나(1)가 부족하면 다음 스텝 차단
        playerChar.curStamina = 3f;
        Assert.AreEqual(0, playerChar.GetAffordableMoveTiles(), "잔여 스태미나 3 < 단가 4이면 이동 가능 칸수는 0이어야 합니다.");
        Assert.IsFalse(playerChar.characterMove.StepToTile(t3, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: true),
            "스태미나 부족 시 자발적 이동이 차단되어야 합니다.");
        Assert.AreSame(t2, playerChar.characterMove.GetCurrentTile());
        Assert.AreEqual(3, playerChar.CurStaminaInt);

        // 4. 강제 이동(Forced)·순간이동(Teleport)·돌진(Dash)은 이동 스태미나를 차감하지 않음
        playerChar.curStamina = 6f;
        playerChar.ForcedMoveInDirection(LookDirection.East, 1, 0f, null, 2.5f, out _);
        Assert.AreSame(t3, playerChar.characterMove.GetCurrentTile());
        Assert.AreEqual(6, playerChar.CurStaminaInt, "강제 이동(ForcedMove)은 피격자 스태미나를 차감하면 안 됩니다.");

        Assert.IsTrue(playerChar.characterMove.TeleportToTile(t4));
        Assert.AreSame(t4, playerChar.characterMove.GetCurrentTile());
        Assert.AreEqual(6, playerChar.CurStaminaInt, "순간이동(Teleport)은 걷기 스태미나를 차감하면 안 됩니다.");

        int dashed = playerChar.DashToTile(t2);
        Assert.AreEqual(2, dashed);
        Assert.AreEqual(6, playerChar.CurStaminaInt, "카드 돌진(Dash)은 걷기 스태미나를 중복 차감하면 안 됩니다.");
    }

    [Test]
    public void TileHoverMoveCostPreview_E2E_UpdatesHoverHintPathBadgesAndStaminaHUDs_AndClearsOnExitOrTurnEnd()
    {
        GameMap gameMap = CreateTestGameMap(6, 5);
        Camera cam = CreateTestMainCamera(new Vector3(2.5f, 0f, 2f));
        Tile startTile = gameMap.GetTile(1, 2);
        Tile step1Tile = gameMap.GetTile(2, 2);
        Tile step2Tile = gameMap.GetTile(3, 2);
        Tile altStep1Tile = gameMap.GetTile(0, 2);
        Tile wallTile = gameMap.GetTile(1, 4);
        wallTile.terrainType = TerrainType.Wall;

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (player, controller) = CreateTestPlayerController(playerChar);
        var (battleUI, _, _) = CreateAndBindBattleUI(player, controller);
        var (_, battleManager) = CreateTestBattleManager(controller, BattleState.TurnInProgress);
        GetPrivateField<List<ICharacterController>>(battleManager, "playerTeam").Add(controller);

        // 1. 우측 하단 스태미나 배지 & 단축키 툴팁 연결
        GameObject staminaTextGo = Track(new GameObject("StaminaValueText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        staminaTextGo.transform.SetParent(battleUI.transform, false);
        TextMeshProUGUI staminaText = staminaTextGo.GetComponent<TextMeshProUGUI>();
        SetPrivateField(battleUI, "staminaValueText", staminaText);

        GameObject hintGo = Track(new GameObject("TileHoverHint", typeof(RectTransform), typeof(CanvasGroup)));
        hintGo.transform.SetParent(battleUI.transform, false);
        BattleTileHoverHintUI hintUI = hintGo.AddComponent<BattleTileHoverHintUI>();
        GameObject leftLabelGo = Track(new GameObject("LeftActionLabel", typeof(RectTransform), typeof(TextMeshProUGUI)));
        leftLabelGo.transform.SetParent(hintGo.transform, false);
        SetPrivateField(hintUI, "leftActionLabel", leftLabelGo.GetComponent<TextMeshProUGUI>());
        InvokePrivateMethod(hintUI, "Awake");
        SetPrivateField(battleUI, "tileHoverHintUI", hintUI);

        // 2. 타일 위 누적 비용 배지 오버레이 연결
        GameObject overlayGo = Track(new GameObject("MovePathCostOverlay", typeof(RectTransform), typeof(CanvasGroup)));
        overlayGo.transform.SetParent(battleUI.transform, false);
        BattleMovePathCostOverlayUI pathCostOverlay = overlayGo.AddComponent<BattleMovePathCostOverlayUI>();
        GameObject badgeTemplateGo = Track(new GameObject("BadgeTemplate", typeof(RectTransform), typeof(Image)));
        badgeTemplateGo.transform.SetParent(overlayGo.transform, false);
        GameObject badgeLabelGo = Track(new GameObject("CostLabel", typeof(RectTransform), typeof(TextMeshProUGUI)));
        badgeLabelGo.transform.SetParent(badgeTemplateGo.transform, false);
        badgeTemplateGo.SetActive(false);
        SetPrivateField(pathCostOverlay, "badgeContainer", overlayGo.GetComponent<RectTransform>());
        SetPrivateField(pathCostOverlay, "badgeTemplate", badgeTemplateGo.GetComponent<RectTransform>());
        SetPrivateField(pathCostOverlay, "canvasGroup", overlayGo.GetComponent<CanvasGroup>());
        InvokePrivateMethod(pathCostOverlay, "Awake");
        SetPrivateField(battleUI, "movePathCostOverlayUI", pathCostOverlay);

        // 3. 좌측 사이드 유닛 카드 HUD + 스태미나 게이지/깎임 바 연결
        GameObject sideHudGo = Track(new GameObject("SideUnitHUD", typeof(RectTransform)));
        sideHudGo.transform.SetParent(battleUI.transform.parent, false);
        BattleSideUnitHUDPanel sideHud = sideHudGo.AddComponent<BattleSideUnitHUDPanel>();
        GameObject leftContainerGo = Track(new GameObject("LeftContainer", typeof(RectTransform)));
        leftContainerGo.transform.SetParent(sideHudGo.transform, false);
        GameObject rightContainerGo = Track(new GameObject("RightContainer", typeof(RectTransform)));
        rightContainerGo.transform.SetParent(sideHudGo.transform, false);

        GameObject cardPrefabGo = Track(new GameObject("SideCardTemplate", typeof(RectTransform)));
        BattleSideUnitCardUI cardTemplate = cardPrefabGo.AddComponent<BattleSideUnitCardUI>();
        GameObject stamFillGo = Track(new GameObject("StaminaFill", typeof(RectTransform), typeof(Image), typeof(GaugeUI)));
        stamFillGo.transform.SetParent(cardPrefabGo.transform, false);
        GaugeUI stamGauge = stamFillGo.GetComponent<GaugeUI>();
        GameObject stamOverlayGo = Track(new GameObject("StaminaPreviewOverlay", typeof(RectTransform), typeof(Image)));
        stamOverlayGo.transform.SetParent(stamFillGo.transform, false);
        Image stamOverlayImg = stamOverlayGo.GetComponent<Image>();
        GameObject stamGaugeTextGo = Track(new GameObject("StaminaGaugeText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        stamGaugeTextGo.transform.SetParent(cardPrefabGo.transform, false);
        TextMeshProUGUI stamGaugeText = stamGaugeTextGo.GetComponent<TextMeshProUGUI>();
        stamGaugeText.color = Color.white;
        GameObject stamRegenTextGo = Track(new GameObject("StaminaRegenText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        stamRegenTextGo.transform.SetParent(cardPrefabGo.transform, false);
        TextMeshProUGUI stamRegenText = stamRegenTextGo.GetComponent<TextMeshProUGUI>();
        stamRegenText.color = Color.white;
        SetPrivateField(stamGauge, "gaugeImageFilled", stamFillGo.GetComponent<Image>());
        SetPrivateField(stamGauge, "gaugeText", stamGaugeText);
        SetPrivateField(stamGauge, "damagePreviewOverlayImage", stamOverlayImg);
        SetPrivateField(cardTemplate, "staminaGaugeUI", stamGauge);
        SetPrivateField(cardTemplate, "staminaRegenText", stamRegenText);
        cardPrefabGo.SetActive(false);

        SetPrivateField(sideHud, "leftPlayerContainer", leftContainerGo.GetComponent<RectTransform>());
        SetPrivateField(sideHud, "rightEnemyContainer", rightContainerGo.GetComponent<RectTransform>());
        SetPrivateField(sideHud, "unitCardPrefab", cardTemplate);
        InvokePrivateMethod(sideHud, "Awake");
        sideHud.BindBattle(battleManager);

        Assert.AreEqual(1, sideHud.ActiveLeftCards.Count);
        BattleSideUnitCardUI playerSideCard = sideHud.ActiveLeftCards[0];
        Assert.AreEqual("12 / 12", playerSideCard.StaminaDisplayText);
        Assert.AreEqual(Color.white, playerSideCard.StaminaDisplayTextColor);
        Assert.IsFalse(playerSideCard.IsStaminaPreviewActive);
        Assert.IsFalse(playerSideCard.IsStaminaRegenPreviewActive);

        battleUI.SetTurnActive(true);
        controller.RefreshModelessMoveTiles();
        Assert.AreEqual("12", staminaText.text);
        Assert.AreEqual(Color.white, staminaText.color);
        Assert.IsFalse(pathCostOverlay.IsVisible);

        // 1. 1칸 타일 호버: 단축키 툴팁은 컴팩트 유지, 타일 위 -4, 좌측·우하단 단일 예정 수치("8 / 12", "8") + 경고색 + 좌측 깎임 바 활성화
        controller.HandleModelessHoverTile(step1Tile, cam.WorldToScreenPoint(step1Tile.transform.position));
        Assert.IsTrue(hintUI.IsVisible);
        Assert.AreEqual("[L] 이동 · [R] 회전", hintUI.CurrentHintText, "단축키 툴팁에는 잔여/이월 없이 컴팩트 조작 안내만 표시되어야 합니다.");
        Assert.IsTrue(pathCostOverlay.IsVisible);
        Assert.AreEqual(1, pathCostOverlay.ActiveBadgeCount);
        Assert.AreEqual("-4", pathCostOverlay.GetBadgeText(0));
        Assert.AreSame(step1Tile, pathCostOverlay.GetBadgeTile(0));
        Assert.AreEqual("8", staminaText.text, "우측 하단 스태미나 배지에는 단일 예정 수치만 표시되어야 합니다.");
        Assert.AreEqual(UIStyleTokens.StateNegative, staminaText.color, "스태미나 감소 미리보기는 경고색(StateNegative)이어야 합니다.");
        Assert.AreEqual("8 / 12", playerSideCard.StaminaDisplayText, "좌측 스태미나 창에도 단일 예정 수치만 표시되어야 합니다.");
        Assert.AreEqual(UIStyleTokens.StateNegative, playerSideCard.StaminaDisplayTextColor);
        Assert.IsTrue(playerSideCard.IsStaminaPreviewActive, "좌측 스태미나 게이지의 깎임 오버레이 바가 활성화되어야 합니다.");
        Assert.IsFalse(playerSideCard.IsStaminaRegenPreviewActive, "회복 속도 변화가 없는 이동 호버에서는 회복 속도 배지가 기본 상태여야 합니다.");

        // 2. 2칸 타일 호버: 경로 각 칸 위에 누적 비용 -4, -8 표시, 좌측·우하단 "4 / 12", "4" + 경고색
        controller.HandleModelessHoverTile(step2Tile, cam.WorldToScreenPoint(step2Tile.transform.position));
        Assert.AreEqual("[L] 이동 · [R] 회전", hintUI.CurrentHintText);
        Assert.AreEqual(2, pathCostOverlay.ActiveBadgeCount);
        Assert.AreEqual("-4", pathCostOverlay.GetBadgeText(0));
        Assert.AreEqual("-8", pathCostOverlay.GetBadgeText(1));
        Assert.AreSame(step1Tile, pathCostOverlay.GetBadgeTile(0));
        Assert.AreSame(step2Tile, pathCostOverlay.GetBadgeTile(1));
        Assert.AreEqual("4", staminaText.text);
        Assert.AreEqual(UIStyleTokens.StateNegative, staminaText.color);
        Assert.AreEqual("4 / 12", playerSideCard.StaminaDisplayText);
        Assert.AreEqual(UIStyleTokens.StateNegative, playerSideCard.StaminaDisplayTextColor);
        Assert.IsTrue(playerSideCard.IsStaminaPreviewActive);

        // 3. 동일 1칸 비용의 다른 타일(altStep1Tile)로 이동 호버 시 배지 대상 타일이 즉시 갱신되어야 함
        controller.HandleModelessHoverTile(altStep1Tile, cam.WorldToScreenPoint(altStep1Tile.transform.position));
        Assert.AreEqual(1, pathCostOverlay.ActiveBadgeCount);
        Assert.AreEqual("-4", pathCostOverlay.GetBadgeText(0));
        Assert.AreSame(altStep1Tile, pathCostOverlay.GetBadgeTile(0));
        Assert.AreEqual("8", staminaText.text);
        Assert.AreEqual(UIStyleTokens.StateNegative, staminaText.color);

        // 4. 이동 비용 할인 모디파이어(-1 -> 칸당 3) 적용 시 2칸 호버가 -3, -6 및 "6" / "6 / 12"로 반영
        playerChar.AddOrRefreshStatModifier("HoverDiscount", StatTargetRegistry.MoveStaminaCostId, StatModifierOp.Flat, -1f, StatModifierLifetime.UntilTurnEnd, 0f, true);
        controller.HandleModelessHoverTile(step2Tile, cam.WorldToScreenPoint(step2Tile.transform.position));
        Assert.AreEqual(2, pathCostOverlay.ActiveBadgeCount);
        Assert.AreEqual("-3", pathCostOverlay.GetBadgeText(0));
        Assert.AreEqual("-6", pathCostOverlay.GetBadgeText(1));
        Assert.AreEqual("6", staminaText.text);
        Assert.AreEqual(UIStyleTokens.StateNegative, staminaText.color);
        Assert.AreEqual("6 / 12", playerSideCard.StaminaDisplayText);
        Assert.AreEqual(UIStyleTokens.StateNegative, playerSideCard.StaminaDisplayTextColor);
        playerChar.RemoveStatModifier("HoverDiscount");

        // 5. 벽 타일 호버: 칸 위 배지 숨김, 좌측·우하단 스태미나 수치·기본 색상 원복
        controller.HandleModelessHoverTile(wallTile, cam.WorldToScreenPoint(wallTile.transform.position));
        Assert.IsTrue(hintUI.IsVisible);
        Assert.AreEqual(TileHoverHintType.UnmovableTile, hintUI.CurrentHintType);
        Assert.IsFalse(pathCostOverlay.IsVisible);
        Assert.AreEqual(0, pathCostOverlay.ActiveBadgeCount);
        Assert.AreEqual("12", staminaText.text);
        Assert.AreEqual(Color.white, staminaText.color);
        Assert.AreEqual("12 / 12", playerSideCard.StaminaDisplayText);
        Assert.AreEqual(Color.white, playerSideCard.StaminaDisplayTextColor);
        Assert.IsFalse(playerSideCard.IsStaminaPreviewActive);

        // 6. 다시 이동 타일 호버 후 턴 종료 -> 힌트·배지·양쪽 스태미나 수치 및 기본 색상 일괄 해제
        controller.HandleModelessHoverTile(step1Tile, cam.WorldToScreenPoint(step1Tile.transform.position));
        Assert.IsTrue(pathCostOverlay.IsVisible);
        Assert.AreEqual("8", staminaText.text);
        Assert.AreEqual(UIStyleTokens.StateNegative, staminaText.color);
        Assert.IsTrue(playerSideCard.IsStaminaPreviewActive);
        controller.OnTurnEnd();
        Assert.IsFalse(hintUI.IsVisible);
        Assert.IsFalse(pathCostOverlay.IsVisible);
        Assert.AreEqual("12", staminaText.text);
        Assert.AreEqual(Color.white, staminaText.color);
        Assert.AreEqual("12 / 12", playerSideCard.StaminaDisplayText);
        Assert.AreEqual(Color.white, playerSideCard.StaminaDisplayTextColor);
        Assert.IsFalse(playerSideCard.IsStaminaPreviewActive);

        // 7. 좌측 카드 Unbind 풀 반환 시 스태미나 프리뷰 상태·색상도 깨끗이 초기화
        playerSideCard.SetStaminaCostPreview(4);
        Assert.IsTrue(playerSideCard.IsStaminaPreviewActive);
        Assert.AreEqual(UIStyleTokens.StateNegative, playerSideCard.StaminaDisplayTextColor);
        playerSideCard.Unbind();
        Assert.IsFalse(playerSideCard.IsStaminaPreviewActive);
        Assert.IsFalse(playerSideCard.IsStaminaRegenPreviewActive);
        Assert.AreEqual(Color.white, playerSideCard.StaminaDisplayTextColor);
        Assert.AreEqual(string.Empty, playerSideCard.StaminaRegenDisplayText);
        Assert.AreEqual(Color.white, playerSideCard.StaminaRegenDisplayTextColor);
    }

    [Test]
    public void BattleSideUnitCardUI_RegenBadgeAndCompactHoverPreview_ShowsOnlyChangedValues_AndRestoresOnClearUnbindAndPoolReset()
    {
        LocalizationManager.Clear();
        LocalizationManager.LoadFromModDirectory(System.IO.Path.Combine(Application.streamingAssetsPath, "Mods", "Core"));
        LocalizationManager.CurrentLanguage = "ko";

        GameMap gameMap = CreateTestGameMap(4, 4);
        Character playerChar = CreateTestCharacter("RegenPlayer", CharacterFaction.Player, gameMap.GetTile(0, 0), moveRange: 2);
        playerChar.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 12f,
            staminaRegenPerSecond = 2.5f,
            moveStaminaCost = 4,
        });
        playerChar.curStamina = 8f;
        var (_, controller) = CreateTestPlayerController(playerChar);

        GameObject canvasGo = Track(new GameObject("RegenPreviewCanvas", typeof(RectTransform), typeof(Canvas)));
        GameObject cardGo = Track(new GameObject("RegenCard", typeof(RectTransform)));
        cardGo.transform.SetParent(canvasGo.transform, false);
        BattleSideUnitCardUI card = cardGo.AddComponent<BattleSideUnitCardUI>();

        GameObject stamFillGo = Track(new GameObject("StaminaFill", typeof(RectTransform), typeof(Image), typeof(GaugeUI)));
        stamFillGo.transform.SetParent(cardGo.transform, false);
        GaugeUI stamGauge = stamFillGo.GetComponent<GaugeUI>();
        GameObject stamOverlayGo = Track(new GameObject("StaminaPreviewOverlay", typeof(RectTransform), typeof(Image)));
        stamOverlayGo.transform.SetParent(stamFillGo.transform, false);
        GameObject stamTextGo = Track(new GameObject("StaminaText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        stamTextGo.transform.SetParent(cardGo.transform, false);
        TextMeshProUGUI stamText = stamTextGo.GetComponent<TextMeshProUGUI>();
        stamText.color = Color.white;
        GameObject regenTextGo = Track(new GameObject("StaminaRegenText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        regenTextGo.transform.SetParent(cardGo.transform, false);
        TextMeshProUGUI regenText = regenTextGo.GetComponent<TextMeshProUGUI>();
        Color defaultRegenColor = new Color(0.8f, 0.9f, 1f, 1f);
        regenText.color = defaultRegenColor;

        SetPrivateField(stamGauge, "gaugeImageFilled", stamFillGo.GetComponent<Image>());
        SetPrivateField(stamGauge, "gaugeText", stamText);
        SetPrivateField(stamGauge, "damagePreviewOverlayImage", stamOverlayGo.GetComponent<Image>());
        SetPrivateField(card, "staminaGaugeUI", stamGauge);
        SetPrivateField(card, "staminaRegenText", regenText);
        InvokePrivateMethod(card, "Awake");
        card.Bind(controller, isPlayerSide: true);

        // 1. 기본 상시 회복 속도 배지 (+2.5/s) 및 기본 스태미나 (8 / 12)
        Assert.AreEqual("8 / 12", card.StaminaDisplayText);
        Assert.AreEqual(Color.white, card.StaminaDisplayTextColor);
        Assert.AreEqual("+2.5/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);

        // 2. 비용만 감소(회복 속도 변화 없음) -> 스태미나 단일 수치 경고색, 회복 배지는 기본 상태 유지
        TimelinePreviewRequest costOnlyPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaSpent = 3f,
        };
        card.SetStaminaPreview(in costOnlyPreview, isCaster: true);
        Assert.AreEqual("5 / 12", card.StaminaDisplayText);
        Assert.AreEqual(UIStyleTokens.StateNegative, card.StaminaDisplayTextColor);
        Assert.IsTrue(card.IsStaminaPreviewActive);
        Assert.AreEqual("+2.5/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);

        // 3. 스태미나 증가 + 회복 속도 증가 -> 양쪽 긍정색(StatePositive), 비용 고스트 바 비활성
        TimelinePreviewRequest boostPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaGain = 2f,
            casterRegenFlatDelta = 1.5f,
        };
        card.SetStaminaPreview(in boostPreview, isCaster: true);
        Assert.AreEqual("10 / 12", card.StaminaDisplayText);
        Assert.AreEqual(UIStyleTokens.StatePositive, card.StaminaDisplayTextColor);
        Assert.IsFalse(card.IsStaminaPreviewActive);
        Assert.AreEqual("+4/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(UIStyleTokens.StatePositive, card.StaminaRegenDisplayTextColor);
        Assert.IsTrue(card.IsStaminaRegenPreviewActive);

        // 4. 기절 부여 호버 -> 회복 배지 "정지" + 경고색(StateNegative)
        TimelinePreviewRequest stunPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            targetCharacter = playerChar,
            targetGrantsStun = true,
            targetStunDuration = 2f,
        };
        card.SetStaminaPreview(in stunPreview, isCaster: false);
        Assert.AreEqual("8 / 12", card.StaminaDisplayText);
        Assert.AreEqual(Color.white, card.StaminaDisplayTextColor);
        Assert.AreEqual("정지", card.StaminaRegenDisplayText);
        Assert.AreEqual(UIStyleTokens.StateNegative, card.StaminaRegenDisplayTextColor);
        Assert.IsTrue(card.IsStaminaRegenPreviewActive);

        // 5. 호버 해제 -> 기본 수치·기본 색상 복원
        card.ClearStaminaCostPreview();
        Assert.AreEqual("8 / 12", card.StaminaDisplayText);
        Assert.AreEqual(Color.white, card.StaminaDisplayTextColor);
        Assert.AreEqual("+2.5/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);

        // 6. 실제 Stun 상태이상 부여/제거 이벤트 연동 -> "정지" 즉시 전환 및 기절 중 동일 기절 호버는 무변화 기본색 유지
        Effect stunEffect = new Effect(new EffectData { effectName = "Stun", clockType = EffectClockType.Time }, luaLogic: null);
        playerChar.effectManager.AddEffect(playerChar, stunEffect, 1, 2f);
        Assert.AreEqual("정지", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        card.SetStaminaPreview(in stunPreview, isCaster: false);
        Assert.AreEqual("정지", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);
        playerChar.effectManager.RemoveEffect(stunEffect);
        Assert.AreEqual("정지", card.StaminaRegenDisplayText);
        Assert.AreEqual(UIStyleTokens.StateNegative, card.StaminaRegenDisplayTextColor);
        Assert.IsTrue(card.IsStaminaRegenPreviewActive);
        card.ClearStaminaCostPreview();
        Assert.AreEqual("+2.5/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);

        // 6-1. 실제 회복 속도 스탯 모디파이어 변경/제거 이벤트 연동 -> "+4/s" -> "+2.5/s"
        playerChar.AddOrRefreshStatModifier("TestRegenMod", StatTargetRegistry.StaminaRegenId, StatModifierOp.Flat, 1.5f, StatModifierLifetime.DurationSeconds, 5f, true);
        Assert.AreEqual("+4/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        playerChar.RemoveStatModifier("TestRegenMod");
        Assert.AreEqual("+2.5/s", card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);

        // 6-2. 최대치만 증가하는 카드 호버 -> "8 / 14" 단일 수치, 현재 스태미나 동일하므로 기본 색상 유지
        TimelinePreviewRequest maxOnlyPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterMaxStaminaFlatDelta = 2f,
        };
        card.SetStaminaPreview(in maxOnlyPreview, isCaster: true);
        Assert.AreEqual("8 / 14", card.StaminaDisplayText);
        Assert.AreEqual(Color.white, card.StaminaDisplayTextColor);
        Assert.IsFalse(card.IsStaminaPreviewActive);

        // 6-3. 비용·회복 순변화 0(spent=2, gain=2) -> 기본 수치·기본 색상 유지
        TimelinePreviewRequest zeroNetPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaSpent = 2f,
            casterStaminaGain = 2f,
        };
        card.SetStaminaPreview(in zeroNetPreview, isCaster: true);
        Assert.AreEqual("8 / 12", card.StaminaDisplayText);
        Assert.AreEqual(Color.white, card.StaminaDisplayTextColor);
        Assert.IsFalse(card.IsStaminaPreviewActive);

        // 7. GaugeUI.ResetForPool 및 카드 Unbind 시 미리보기 색상 잔류 차단
        card.SetStaminaPreview(in boostPreview, isCaster: true);
        Assert.AreEqual(UIStyleTokens.StatePositive, card.StaminaDisplayTextColor);
        stamGauge.ResetForPool();
        Assert.AreEqual(Color.white, stamGauge.CurrentDisplayTextColor);
        Assert.AreEqual(string.Empty, stamGauge.CurrentDisplayText);
        card.Unbind();
        Assert.AreEqual(string.Empty, card.StaminaRegenDisplayText);
        Assert.AreEqual(defaultRegenColor, card.StaminaRegenDisplayTextColor);
        Assert.IsFalse(card.IsStaminaRegenPreviewActive);
    }
}
