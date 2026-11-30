using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

[TestFixture]
public class MoveModeRoutePreviewTests
{
    private readonly List<Object> _createdObjects = new List<Object>();
    private readonly List<Character> _createdCharacters = new List<Character>();
    private readonly List<PlayerBattleController> _createdControllers = new List<PlayerBattleController>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private PlayerInputController _inputController;

    [TearDown]
    public void TearDown()
    {
        if (_inputController != null)
        {
            _inputController.PointerOverUIOverrideForTest = null;
            _inputController.IsWorldInputBlocked = false;
            Object.DestroyImmediate(_inputController.gameObject);
            _inputController = null;
        }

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

        ActionQueueManager queueManager = Object.FindFirstObjectByType<ActionQueueManager>();
        if (queueManager != null)
        {
            queueManager.ClearQueue(invokeCanceled: true);
            Object.DestroyImmediate(queueManager.gameObject);
        }
        SetStaticField<ActionQueueManager>("_instance", null);
        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private PlayerInputController CreateIsolatedInputController()
    {
        if (PlayerInputController.HasInstance)
        {
            Object.DestroyImmediate(PlayerInputController.instance.gameObject);
        }

        GameObject inputObj = new GameObject("[TestPlayerInputController]");
        _inputController = inputObj.AddComponent<PlayerInputController>();
        Assert.AreSame(_inputController, PlayerInputController.instance);
        return _inputController;
    }

    private GameMap CreateTestGameMap(int width = 5, int height = 5)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        InvokePrivateMethod(gameMap, "Awake");

        GameObject tilePrefab = Track(new GameObject("TilePrefab", typeof(Tile), typeof(BoxCollider)));
        GameObject indicatorPrefab = Track(new GameObject("IndicatorPrefab", typeof(MapMoveRangeIndicator)));
        gameMap.prefabTile = tilePrefab;
        gameMap.moveRangeIndicatorPrefab = indicatorPrefab;

        MapDataSO mapData = Track(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = width;
        mapData.height = height;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.InitializeGrid();

        for (int i = 0; i < mapData.cells.Count; i++)
        {
            mapData.cells[i].terrainID = "Floor";
            mapData.cells[i].objectID = "Empty";
            mapData.cells[i].eventID = "Empty";
        }

        gameMap.TileCreateByMapData(mapData);
        return gameMap;
    }

    private Character CreateTestCharacter(string name, CharacterFaction faction, Tile startTile, int moveRange = 4)
    {
        GameObject charGo = Track(new GameObject(name));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 10f,
            staminaRegenPerSecond = 0f,
            moveRange = moveRange
        });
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

    private (RunManager runManager, BattleManager battleManager) CreateTestBattleManager(
        ICharacterController activeTurnController,
        BattleState state = BattleState.TurnInProgress)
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

    [Test]
    public void ShowMovePathPreview_SetsGreenChannelIncrementallyAndPreservesOtherChannels()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        MapMoveRangeIndicator indicator = gameMap.GetMoveRangeIndicator();
        Assert.IsNotNull(indicator);

        Tile t1 = gameMap.GetTile(1, 0);
        Tile t2 = gameMap.GetTile(2, 0);
        Tile t3 = gameMap.GetTile(2, 1);

        indicator.ShowWalkableTiles(new List<Tile> { t1, t2, t3 }, gameMap.GetTileMap());
        indicator.SetHoveredTile(t2);

        // 1. 첫 경로 표시: 경로 타일만 G=1, 기존 R/B/A 채널 보존
        indicator.ShowMovePathPreview(new List<Tile> { t1, t2 });
        Assert.IsTrue(indicator.HasMovePathPreview);
        Assert.AreEqual(2, indicator.CurrentMovePathCoords.Count);

        Color px1 = indicator.GetMaskPixel(1, 0);
        Color px2 = indicator.GetMaskPixel(2, 0);
        Color px3 = indicator.GetMaskPixel(2, 1);
        Assert.AreEqual(1f, px1.r, 0.01f);
        Assert.AreEqual(1f, px1.g, 0.01f);
        Assert.AreEqual(1f, px1.b, 0.01f);
        Assert.AreEqual(0f, px1.a, 0.01f);

        Assert.AreEqual(1f, px2.r, 0.01f);
        Assert.AreEqual(1f, px2.g, 0.01f);
        Assert.AreEqual(1f, px2.b, 0.01f);
        Assert.AreEqual(1f, px2.a, 0.01f);

        Assert.AreEqual(1f, px3.r, 0.01f);
        Assert.AreEqual(0f, px3.g, 0.01f);

        // 2. 다른 경로로 교체: 이전 경로에만 있던 t2의 G=0 복원, 새 경로 t1/t3만 G=1
        indicator.ShowMovePathPreview(new List<Tile> { t1, t3 });
        Assert.AreEqual(1f, indicator.GetMaskPixel(1, 0).g, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 0).g, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 0).r, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 0).a, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 1).g, 0.01f);

        // 3. 경로 해제: G=0 복원, R/B/A 채널 유지
        indicator.ClearMovePathPreview();
        Assert.IsFalse(indicator.HasMovePathPreview);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 0).g, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 1).g, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 0).r, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 0).a, 0.01f);
    }

    [Test]
    public void UpdateMoveRoutePreview_ReachableTileWithObstacleDetour_MatchesFindPathExactly()
    {
        GameMap gameMap = CreateTestGameMap(5, 5);
        MapMoveRangeIndicator indicator = gameMap.GetMoveRangeIndicator();

        // (0,0) -> (2,0) 직선 경로의 중간 (1,0)을 벽으로 막아 우회 경로를 강제
        gameMap.SetTerrainType(new Vector2Int(1, 0), TerrainType.Wall);

        Tile startTile = gameMap.GetTile(0, 0);
        Tile targetTile = gameMap.GetTile(2, 0);
        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 4);
        var playerMove = new PlayerBattleMove(playerChar.characterMove);

        playerMove.CheckCanMoveTiles();
        Assert.IsTrue(playerMove.canMoveTiles.Contains(targetTile), "우회 경로로 도달 가능한 타일이어야 합니다.");

        List<Tile> expectedPath = gameMap.FindPath(startTile, targetTile, playerChar.characterMove.capabilities);
        Assert.IsNotNull(expectedPath);
        Assert.Greater(expectedPath.Count, 2, "벽을 우회해야 하므로 2칸보다 긴 경로여야 합니다.");

        playerMove.UpdateMoveRoutePreview(targetTile);

        Assert.AreEqual(targetTile, playerMove.CurrentPreviewTargetTile);
        Assert.AreEqual(expectedPath.Count, playerMove.CurrentPreviewPath.Count);
        for (int i = 0; i < expectedPath.Count; i++)
        {
            Assert.AreSame(expectedPath[i], playerMove.CurrentPreviewPath[i], $"경로 인덱스 {i}가 실제 A* 경로와 일치해야 합니다.");
            Vector2Int coord = expectedPath[i].GetCoord();
            Assert.AreEqual(1f, indicator.GetMaskPixel(coord.x, coord.y).g, 0.01f, $"경로 타일 {coord}의 G 채널이 활성화되어야 합니다.");
        }

        // 시작 타일 및 벽 타일은 G 채널이 0이어야 함
        Assert.AreEqual(0f, indicator.GetMaskPixel(0, 0).g, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 0).g, 0.01f);
    }

    [Test]
    public void UpdateMoveRoutePreview_InvalidOutOfRangeOrNullTile_ClearsPreviewImmediately()
    {
        GameMap gameMap = CreateTestGameMap(6, 6);
        MapMoveRangeIndicator indicator = gameMap.GetMoveRangeIndicator();

        Tile startTile = gameMap.GetTile(0, 0);
        Tile validTile = gameMap.GetTile(2, 0);
        Tile outOfRangeTile = gameMap.GetTile(5, 5);
        Tile wallTile = gameMap.GetTile(1, 1);
        gameMap.SetTerrainType(new Vector2Int(1, 1), TerrainType.Wall);

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 2);
        var playerMove = new PlayerBattleMove(playerChar.characterMove);
        playerMove.CheckCanMoveTiles();

        // 유효 타일 호버 -> 미리보기 활성
        playerMove.UpdateMoveRoutePreview(validTile);
        Assert.IsTrue(indicator.HasMovePathPreview);
        Assert.AreEqual(2, playerMove.CurrentPreviewPath.Count);

        // 사거리 밖 타일 호버 -> 즉시 해제
        playerMove.UpdateMoveRoutePreview(outOfRangeTile);
        Assert.IsFalse(indicator.HasMovePathPreview);
        Assert.AreEqual(0, playerMove.CurrentPreviewPath.Count);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 0).g, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 0).g, 0.01f);

        // 다시 유효 타일 호버 -> 재활성
        playerMove.UpdateMoveRoutePreview(validTile);
        Assert.IsTrue(indicator.HasMovePathPreview);

        // 벽 타일 호버 -> 즉시 해제
        playerMove.UpdateMoveRoutePreview(wallTile);
        Assert.IsFalse(indicator.HasMovePathPreview);
        Assert.AreEqual(0, playerMove.CurrentPreviewPath.Count);

        // 다시 유효 타일 호버 후 맵 외부(null) 호버 -> 즉시 해제
        playerMove.UpdateMoveRoutePreview(validTile);
        Assert.IsTrue(indicator.HasMovePathPreview);
        playerMove.UpdateMoveRoutePreview(null);
        Assert.IsFalse(indicator.HasMovePathPreview);
        Assert.AreEqual(0, playerMove.CurrentPreviewPath.Count);
    }

    [Test]
    public void PlayerBattleController_HoverExitCancelAndMoveStart_ClearsRoutePreview()
    {
        CreateIsolatedInputController();
        bool pointerOverUI = false;
        _inputController.PointerOverUIOverrideForTest = () => pointerOverUI;

        GameMap gameMap = CreateTestGameMap(5, 5);
        MapMoveRangeIndicator indicator = gameMap.GetMoveRangeIndicator();

        Tile startTile = gameMap.GetTile(0, 0);
        Tile targetTile = gameMap.GetTile(2, 0);
        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, startTile, moveRange: 3);
        var (_, controller) = CreateTestPlayerController(playerChar);
        CreateTestBattleManager(controller, BattleState.TurnInProgress);

        // OnTurnStart로 입력 이벤트 구독 (OnPointerHoverEvent, OnPointerHoverExitEvent 포함)
        controller.OnTurnStart();

        // 이동 모드 진입
        Assert.IsTrue(controller.EnablePlayerMove());
        Assert.AreEqual(PlayerControlState.Move, controller.controlState);

        // 1. 이동 가능 타일 호버 -> 경로 미리보기 표시
        controller.HandleMoveModeHoverTile(targetTile);
        Assert.IsTrue(indicator.HasMovePathPreview);
        Assert.AreEqual(2, controller.PlayerMove.CurrentPreviewPath.Count);

        // 2. UI 위로 진입 -> OnPointerHoverExitEvent 발행으로 경로 미리보기 즉시 정리
        _inputController.ProcessPointerHover(new Vector2(100f, 100f));
        controller.HandleMoveModeHoverTile(targetTile);
        Assert.IsTrue(indicator.HasMovePathPreview);

        pointerOverUI = true;
        _inputController.ProcessPointerHover(new Vector2(100f, 100f));
        Assert.IsFalse(indicator.HasMovePathPreview, "커서가 UI 위로 벗어나면 이동 루트 미리보기가 즉시 해제되어야 합니다.");
        Assert.AreEqual(0, controller.PlayerMove.CurrentPreviewPath.Count);

        // 3. 이동 모드 취소(CancelCurrentState) -> 미리보기 즉시 정리 및 Normal 상태에서 호버 무시
        pointerOverUI = false;
        controller.HandleMoveModeHoverTile(targetTile);
        Assert.IsTrue(indicator.HasMovePathPreview);

        controller.CancelCurrentState();
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState);
        Assert.IsFalse(indicator.HasMovePathPreview);
        Assert.AreEqual(0, controller.PlayerMove.CurrentPreviewPath.Count);

        controller.HandleMoveModeHoverTile(targetTile);
        Assert.IsFalse(indicator.HasMovePathPreview, "이동 모드가 아닐 때는 경로 미리보기가 표시되지 않아야 합니다.");

        // 4. 이동 시작 시 미리보기 즉시 정리
        Assert.IsTrue(controller.EnablePlayerMove());
        controller.HandleMoveModeHoverTile(targetTile);
        Assert.IsTrue(indicator.HasMovePathPreview);

        Assert.IsTrue(controller.PlayerMove.ExecuteMoveToTile(targetTile));
        controller.PlayerMove.ClearCanMoveTiles();
        Assert.IsFalse(indicator.HasMovePathPreview, "이동 시작 직후 이동 루트 미리보기가 즉시 해제되어야 합니다.");
        Assert.AreEqual(0, controller.PlayerMove.CurrentPreviewPath.Count);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backingField != null)
        {
            backingField.SetValue(null, value);
        }
    }
}
