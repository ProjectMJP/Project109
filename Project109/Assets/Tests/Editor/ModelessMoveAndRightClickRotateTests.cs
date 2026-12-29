using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [127] Modeless 좌클릭 즉시 이동, 내 턴 한정 단발 우클릭 제자리 회전(드래그 패닝 보존·카드 취소 최우선),
/// 적 타일 한정 록온 + 플레이어-적 중간 지점 카메라 포커스 및 자동 줌아웃/복귀,
/// 타일 호버 조작 힌트 UI 회귀 테스트입니다.
/// </summary>
public class ModelessMoveAndRightClickRotateTests
{
    private readonly List<GameObject> _createdObjects = new List<GameObject>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<PlayerBattleController> _createdControllers = new List<PlayerBattleController>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<Card> _createdCards = new List<Card>();
    private readonly List<Camera> _disabledSceneMainCameras = new List<Camera>();

    private sealed class StubEnemyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public StubEnemyController(Character character) => controlledCharacter = character;
        public void OnBattleStart() { }
        public void OnBattleEnd() { }
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    [TearDown]
    public void TearDown()
    {
        UIDragInputGuard.ClearAll();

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

        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: false);
        }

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
            if (_disabledSceneMainCameras[i] != null)
            {
                _disabledSceneMainCameras[i].enabled = true;
            }
        }
        _disabledSceneMainCameras.Clear();

        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<CameraController>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
    }

    private GameObject Track(GameObject go)
    {
        _createdObjects.Add(go);
        return go;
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

    private GameMap CreateHexMap(int width, int height, float cellSize = 1f)
    {
        GameObject mapGo = Track(new GameObject("ModelessTestMap"));
        GameMap map = mapGo.AddComponent<GameMap>();
        map.mapColumn = width;
        map.mapRow = height;

        List<List<Tile>> tileMap = new List<List<Tile>>(width);
        int tileLayer = LayerMask.NameToLayer("Tile");

        for (int x = 0; x < width; x++)
        {
            List<Tile> colList = new List<Tile>(height);
            for (int y = 0; y < height; y++)
            {
                GameObject tileGo = Track(new GameObject($"Tile_{x}_{y}"));
                tileGo.transform.SetParent(mapGo.transform, false);
                if (tileLayer >= 0) tileGo.gameObject.layer = tileLayer;

                float xPos = (x + (y % 2 == 1 ? 0.5f : 0f)) * cellSize;
                float zPos = y * cellSize * 0.866f;
                tileGo.transform.position = new Vector3(xPos, 0f, zPos);

                BoxCollider col = tileGo.AddComponent<BoxCollider>();
                col.size = new Vector3(cellSize * 0.95f, 0.1f, cellSize * 0.95f);

                Tile tile = tileGo.AddComponent<Tile>();
                tile.ownerMap = map;
                tile.SetCoord(x, y);
                tile.terrainType = TerrainType.Walkable;
                colList.Add(tile);
            }
            tileMap.Add(colList);
        }

        SetPrivateField(map, "tileMap", tileMap);
        SetStaticAutoProperty<GameMap>("current", map);
        Physics.SyncTransforms();
        return map;
    }

    private Character CreateCharacter(string name, CharacterFaction faction, Tile tile, int moveRange = 2)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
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

    private (PlayerInputController input, Camera cam, CameraController camCtrl) CreateInputAndCamera(Vector3 camPos, Vector3 lookTarget)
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

        GameObject inputGo = Track(new GameObject("TestInputController"));
        PlayerInputController input = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", input);
        input.PointerOverUIOverrideForTest = () => false;

        GameObject camGo = Track(new GameObject("TestMainCamera"));
        camGo.tag = "MainCamera";
        camGo.transform.position = camPos;
        camGo.transform.LookAt(lookTarget);

        Camera cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 6f;
        cam.pixelRect = new Rect(0f, 0f, 1920f, 1080f);

        CameraController camCtrl = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(camCtrl, "Awake");
        InvokePrivateMethod(camCtrl, "OnEnable");

        return (input, cam, camCtrl);
    }

    private (RunManager runManager, BattleManager battleManager) CreateBattleContext(PlayerBattleController playerController, Character enemyChar)
    {
        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);
        runManager.playerBattleController = playerController;

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);
        typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public).SetValue(runManager, battleManager);

        List<ICharacterController> enemies = new List<ICharacterController>();
        if (enemyChar != null)
        {
            enemies.Add(new StubEnemyController(enemyChar));
        }

        battleManager.InitBattle(new List<ICharacterController> { playerController }, enemies);
        battleManager.StartCombat();
        typeof(BattleManager).GetProperty("battleState", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, BattleState.TurnInProgress);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public).SetValue(battleManager, playerController);

        return (runManager, battleManager);
    }

    private Card CreateCard(string name, string targetType, Character owner, int minDist = 1, int maxDist = 4)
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

    [Test]
    public void RightClick_SingleClickRotatesAndUnlocks_DragPansAndKeepsLock_CardCancelHasTopPriority_AndBlockedOutOfTurn()
    {
        GameMap map = CreateHexMap(7, 7, cellSize: 1.5f);
        var (input, cam, camCtrl) = CreateInputAndCamera(new Vector3(4.5f, 12f, -4f), new Vector3(4.5f, 0f, 3.5f));

        Tile playerTile = map.GetTile(3, 3);
        Tile enemyTile = map.GetTile(5, 3);
        Tile westTile = map.GetTile(1, 3);

        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, playerTile, moveRange: 2);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, enemyTile, moveRange: 2);
        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdControllers.Add(controller);
        var (_, battleManager) = CreateBattleContext(controller, enemyChar);
        controller.OnTurnStart();
        playerChar.curStamina = 10f;

        // 1. 적 타일 록온 -> 동쪽(East) 방향 회전
        Assert.IsTrue(controller.LockFacingOnCharacter(enemyChar));
        Assert.IsTrue(controller.IsFacingLocked);
        Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection);

        // 2. 우클릭 드래그(>= 8px) -> 화면 패닝만 수행, 록온 유지 & 회전 억제
        Vector3 camPosBeforeDrag = cam.transform.position;
        Vector2 westScreen = cam.WorldToScreenPoint(westTile.transform.position);
        Vector2 dragEndScreen = westScreen + new Vector2(80f, 0f);

        Assert.IsTrue(input.ProcessRightClickPress(westScreen));
        input.ProcessCameraPanDrag(dragEndScreen);
        Assert.IsTrue(input.HasRightClickExceededDragThreshold);
        Assert.IsFalse(input.ProcessRightClickRelease(dragEndScreen));
        Assert.Greater(Vector3.Distance(camPosBeforeDrag, cam.transform.position), 0.05f, "우클릭 드래그는 카메라 패닝을 수행해야 합니다.");
        Assert.IsTrue(controller.IsFacingLocked, "우클릭 드래그 중에는 기존 록온이 유지되어야 합니다.");
        Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection, "우클릭 드래그 릴리즈 시 제자리 회전이 억제되어야 합니다.");

        // 카메라 위치 복원
        camCtrl.FocusOnPosition(new Vector3(4.5f, 0f, 3.5f), immediate: true);
        westScreen = cam.WorldToScreenPoint(westTile.transform.position);

        // 3. 카드 타깃팅 중 단발 우클릭(< 8px) -> 카드 선택 취소 최우선, 회전 및 록온 해제 없음
        Card targetCard = CreateCard("TargetedShot", "SingleEnemy", playerChar, minDist: 1, maxDist: 4);
        player.battleDeck.hand.Add(targetCard);
        controller.TryUseCard(targetCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, controller.controlState);

        Assert.IsTrue(input.ProcessRightClickPress(westScreen));
        Assert.IsTrue(input.ProcessRightClickRelease(westScreen));
        Assert.AreEqual(PlayerControlState.Normal, controller.controlState, "카드 타깃팅 중 단발 우클릭은 카드 선택 취소로 최우선 처리되어야 합니다.");
        Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection, "카드 취소로 소비된 단발 우클릭은 제자리 회전을 실행하면 안 됩니다.");
        Assert.IsTrue(controller.IsFacingLocked, "카드 선택 취소 시 기존 록온이 유지되어야 합니다.");

        // 4. 카드 미선택 + 내 턴 단발 우클릭(< 8px) -> 서쪽(West) 제자리 회전 + 기존 록온 자동 해제
        Assert.IsTrue(input.ProcessRightClickPress(westScreen));
        Assert.IsTrue(input.ProcessRightClickRelease(westScreen));
        Assert.AreEqual(LookDirection.West, playerChar.characterMove.facingDirection, "내 턴 단발 우클릭으로 커서/타일 방향 제자리 회전해야 합니다.");
        Assert.IsFalse(controller.IsFacingLocked, "단발 우클릭 제자리 회전 확정 시 기존 록온은 자동 해제되어야 합니다.");

        // 5. 적 턴 중 단발 우클릭 -> 입력 무시 (회전 금지)
        Vector2 enemyScreen = cam.WorldToScreenPoint(enemyTile.transform.position);
        typeof(BattleManager).GetProperty("currentTurnController", BindingFlags.Instance | BindingFlags.Public)
            .SetValue(battleManager, new StubEnemyController(enemyChar));

        Assert.IsTrue(input.ProcessRightClickPress(enemyScreen));
        Assert.IsTrue(input.ProcessRightClickRelease(enemyScreen));
        Assert.AreEqual(LookDirection.West, playerChar.characterMove.facingDirection, "적 턴 중에는 우클릭 제자리 회전이 무시되어야 합니다.");
    }

    [Test]
    public void LockOn_EnemyOnly_FocusesMidpoint_AndAutoZoomsBeyondDeadzoneWithinCapAndResetsOnUnlock()
    {
        GameMap map = CreateHexMap(12, 7, cellSize: 1.5f);
        var (_, cam, camCtrl) = CreateInputAndCamera(new Vector3(5f, 14f, -6f), new Vector3(5f, 0f, 3f));

        Tile playerTile = map.GetTile(1, 3);
        Tile nearEnemyTile = map.GetTile(3, 3); // 거리 3.0m <= Deadzone(5.0m)
        Tile farEnemyTile = map.GetTile(10, 3); // 거리 13.5m > Deadzone(5.0m) -> Cap(1.35x) 적용
        Tile wallTile = map.GetTile(2, 4);
        wallTile.terrainType = TerrainType.Wall;

        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, playerTile, moveRange: 1);
        Character nearEnemy = CreateCharacter("NearEnemy", CharacterFaction.Enemy, nearEnemyTile);
        Character farEnemy = CreateCharacter("FarEnemy", CharacterFaction.Enemy, farEnemyTile);

        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdControllers.Add(controller);
        CreateBattleContext(controller, nearEnemy);
        controller.OnTurnStart();

        float baseZoom = camCtrl.BaseZoomSize;

        // 1. 벽 타일 좌클릭 -> 록온 금지
        Vector2 wallScreen = cam.WorldToScreenPoint(wallTile.transform.position);
        InvokePrivateMethod(controller, "HandleGlobalClick", wallScreen);
        Assert.IsFalse(controller.IsFacingLocked, "벽/빈 이동 불가 타일 좌클릭은 록온을 허용하면 안 됩니다.");

        // 2. 가까운 적(Deadzone 이내) 록온 -> 중간 지점 포커스, 줌아웃 없음
        Assert.IsTrue(controller.LockFacingOnCharacter(nearEnemy));
        Assert.IsFalse(camCtrl.IsZoomOverridden, "Deadzone 이내 거리에서는 자동 줌아웃이 발동하지 않아야 합니다.");

        Vector3 expectedNearMidpoint = PlayerBattleController.ComputeLockOnCameraFocusPosition(
            playerChar.transform.position, nearEnemy.transform.position);
        camCtrl.StepCamera(2f);
        Ray centerRay = new Ray(cam.transform.position, cam.transform.forward);
        Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
        Assert.IsTrue(groundPlane.Raycast(centerRay, out float nearEnter));
        Vector3 nearLookPoint = centerRay.GetPoint(nearEnter);
        Assert.AreEqual(expectedNearMidpoint.x, nearLookPoint.x, 0.05f, "록온 시 카메라는 플레이어와 록온 유닛의 중간 지점을 비춰야 합니다.");
        Assert.AreEqual(expectedNearMidpoint.z, nearLookPoint.z, 0.05f, "록온 시 카메라는 플레이어와 록온 유닛의 중간 지점을 비춰야 합니다.");

        // 3. 먼 적(Deadzone 초과) 록온 -> 중간 지점 포커스 + Cap 이내 자동 줌아웃
        Assert.IsTrue(controller.LockFacingOnCharacter(farEnemy));
        Assert.IsTrue(camCtrl.IsZoomOverridden, "Deadzone 초과 거리에서는 자동 줌아웃이 활성화되어야 합니다.");
        Assert.Greater(camCtrl.TargetZoomSize, baseZoom);
        Assert.LessOrEqual(camCtrl.TargetZoomSize, baseZoom * PlayerBattleController.LockOnZoomMaxMultiplier + 0.001f, "자동 줌아웃은 최대 상한(Cap)을 초과하면 안 됩니다.");

        // 4. 록온 해제 -> 원래 줌으로 복귀
        controller.ClearFacingLock();
        Assert.IsFalse(camCtrl.IsZoomOverridden, "록온 해제 시 원래 줌으로 복귀해야 합니다.");
        Assert.AreEqual(baseZoom, camCtrl.TargetZoomSize, 0.001f);
    }

    [Test]
    public void TileHoverHint_DisplaysCompactHintsPerTileCategory_AndHidesOnSelfTileOrExit()
    {
        GameMap map = CreateHexMap(6, 6, cellSize: 1.5f);
        CreateInputAndCamera(new Vector3(4f, 12f, -4f), new Vector3(4f, 0f, 3f));

        Tile playerTile = map.GetTile(2, 2);
        Tile movableTile = map.GetTile(3, 2);
        Tile enemyTile = map.GetTile(4, 2);
        Tile wallTile = map.GetTile(2, 4);
        wallTile.terrainType = TerrainType.Wall;

        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, playerTile, moveRange: 1);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, enemyTile);

        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdControllers.Add(controller);
        CreateBattleContext(controller, enemyChar);
        playerChar.curStamina = 4f;
        controller.OnTurnStart();

        GameObject canvasGo = Track(new GameObject("HintTestCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        GameObject hintGo = Track(new GameObject("TileHoverHint", typeof(RectTransform), typeof(CanvasGroup)));
        hintGo.transform.SetParent(canvasGo.transform, false);
        BattleTileHoverHintUI hintUI = hintGo.AddComponent<BattleTileHoverHintUI>();
        InvokePrivateMethod(hintUI, "Awake");
        controller.OnTileHoverHintChanged += hintUI.ApplyState;

        // 1. 이동 가능 타일 -> [L] 이동 · [R] 회전 (잔여/이월 없이 컴팩트 조작 안내 유지)
        controller.HandleModelessHoverTile(movableTile, new Vector2(400f, 400f));
        Assert.IsTrue(hintUI.IsVisible);
        Assert.AreEqual(TileHoverHintType.MovableTile, hintUI.CurrentHintType);
        Assert.AreEqual(4, controller.CurrentTileHoverHintState.MoveStaminaCost);
        Assert.AreEqual("[L] 이동 · [R] 회전", hintUI.CurrentHintText);

        // 2. 적 타일 -> [L] 록온 · [R] 회전
        controller.HandleModelessHoverTile(enemyTile, new Vector2(500f, 400f));
        Assert.IsTrue(hintUI.IsVisible);
        Assert.AreEqual(TileHoverHintType.EnemyTile, hintUI.CurrentHintType);
        Assert.AreEqual("[L] 록온 · [R] 회전", hintUI.CurrentHintText);

        // 3. 그 외 이동 불가 타일(벽) -> [R] 회전
        controller.HandleModelessHoverTile(wallTile, new Vector2(450f, 500f));
        Assert.IsTrue(hintUI.IsVisible);
        Assert.AreEqual(TileHoverHintType.UnmovableTile, hintUI.CurrentHintType);
        Assert.AreEqual("[R] 회전", hintUI.CurrentHintText);

        // 4. 본인 타일 호버 -> 숨김
        controller.HandleModelessHoverTile(playerTile, new Vector2(350f, 400f));
        Assert.IsFalse(hintUI.IsVisible);

        // 5. 다시 표시 후 턴 종료 -> 숨김
        controller.HandleModelessHoverTile(movableTile, new Vector2(400f, 400f));
        Assert.IsTrue(hintUI.IsVisible);
        controller.OnTurnEnd();
        Assert.IsFalse(hintUI.IsVisible);
    }
}
