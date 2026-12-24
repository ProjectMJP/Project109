using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[TestFixture]
public class BattleCameraFocusAndUIIntegrationTests
{
    private const string PREF_BATTLE_SPEED_INDEX = "Settings_BattleSpeedIndex";

    private sealed class StubEnemyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public int turnStartCount;

        public StubEnemyController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart()
        {
            turnStartCount++;
        }

        public void OnTurnEnd() { }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Camera> _disabledSceneMainCameras = new List<Camera>();
    private readonly List<CameraController> _createdCameraControllers = new List<CameraController>();
    private readonly List<PlayerInputController> _createdInputControllers = new List<PlayerInputController>();
    private readonly List<PlayerBattleController> _createdBattleControllers = new List<PlayerBattleController>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<Card> _createdCards = new List<Card>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<Character> _createdCharacters = new List<Character>();

    private bool _hadSpeedPrefBackup;
    private int _speedPrefBackupValue;
    private int _speedIndexBackup;

    [SetUp]
    public void SetUp()
    {
        UIDragInputGuard.ClearAll();
        TooltipManager.SetTooltipEnabled(true);
        _hadSpeedPrefBackup = PlayerPrefs.HasKey(PREF_BATTLE_SPEED_INDEX);
        _speedPrefBackupValue = PlayerPrefs.GetInt(PREF_BATTLE_SPEED_INDEX, 0);
        _speedIndexBackup = BattleManager.CurrentSpeedIndex;
        BattleManager.SetGlobalBattleSpeedIndex(0, savePrefs: false);

        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<CameraController>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticAutoProperty<BattleTimelinePanel>("Instance", null);
        SetStaticAutoProperty<BattleSideUnitHUDPanel>("Instance", null);
        SetStaticField<TooltipManager>("instance", null);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdBattleControllers.Count - 1; i >= 0; i--)
        {
            if (_createdBattleControllers[i] != null)
            {
                _createdBattleControllers[i].Dispose();
            }
        }
        _createdBattleControllers.Clear();

        for (int i = _createdBattleManagers.Count - 1; i >= 0; i--)
        {
            if (_createdBattleManagers[i] != null)
            {
                _createdBattleManagers[i].Dispose();
            }
        }
        _createdBattleManagers.Clear();

        for (int i = _createdCards.Count - 1; i >= 0; i--)
        {
            if (_createdCards[i] != null && !_createdCards[i].IsDisposed)
            {
                _createdCards[i].Dispose();
            }
        }
        _createdCards.Clear();

        for (int i = _createdPlayers.Count - 1; i >= 0; i--)
        {
            if (_createdPlayers[i] != null)
            {
                _createdPlayers[i].Dispose();
            }
        }
        _createdPlayers.Clear();

        for (int i = _createdCharacters.Count - 1; i >= 0; i--)
        {
            Character c = _createdCharacters[i];
            if (c != null)
            {
                if (c.characterMove != null)
                {
                    c.characterMove.StopMoving();
                }
                c.StopAllCoroutines();
            }
        }
        _createdCharacters.Clear();

        CharacterUIController.ClearAllTargetingHighlights();

        for (int i = _createdCameraControllers.Count - 1; i >= 0; i--)
        {
            CameraController camCtrl = _createdCameraControllers[i];
            if (camCtrl != null)
            {
                InvokePrivateMethod(camCtrl, "OnDisable");
                InvokePrivateMethod(camCtrl, "OnDestroy");
            }
        }
        _createdCameraControllers.Clear();

        for (int i = _createdInputControllers.Count - 1; i >= 0; i--)
        {
            PlayerInputController inputCtrl = _createdInputControllers[i];
            if (inputCtrl != null)
            {
                inputCtrl.PointerOverUIOverrideForTest = null;
                InvokePrivateMethod(inputCtrl, "OnDisable");
                InvokePrivateMethod(inputCtrl, "OnDestroy");
            }
        }
        _createdInputControllers.Clear();

        ActionQueueManager queueManager = UnityEngine.Object.FindFirstObjectByType<ActionQueueManager>();
        if (queueManager != null)
        {
            queueManager.ClearQueue(invokeCanceled: true);
            UnityEngine.Object.DestroyImmediate(queueManager.gameObject);
        }
        SetStaticField<ActionQueueManager>("_instance", null);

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

        UIDragInputGuard.ClearAll();

        if (_hadSpeedPrefBackup)
        {
            PlayerPrefs.SetInt(PREF_BATTLE_SPEED_INDEX, _speedPrefBackupValue);
        }
        else
        {
            PlayerPrefs.DeleteKey(PREF_BATTLE_SPEED_INDEX);
        }
        PlayerPrefs.Save();
        BattleManager.SetGlobalBattleSpeedIndex(_speedIndexBackup, savePrefs: false);

        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<CameraController>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticAutoProperty<BattleTimelinePanel>("Instance", null);
        SetStaticAutoProperty<BattleSideUnitHUDPanel>("Instance", null);
        SetStaticField<TooltipManager>("instance", null);
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private (Camera mainCam, Camera worldUiCam) CreateTestCameras(Vector3 position, Quaternion rotation, float orthoSize = 5f)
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

        GameObject mainCamGo = Track(new GameObject("TestMainCamera", typeof(Camera)));
        mainCamGo.tag = "MainCamera";
        mainCamGo.transform.position = position;
        mainCamGo.transform.rotation = rotation;
        Camera mainCam = mainCamGo.GetComponent<Camera>();
        mainCam.orthographic = true;
        mainCam.orthographicSize = orthoSize;

        GameObject worldUiGo = Track(new GameObject("WorldUICamera", typeof(Camera)));
        worldUiGo.transform.SetParent(mainCamGo.transform, false);
        Camera worldUiCam = worldUiGo.GetComponent<Camera>();
        worldUiCam.orthographic = true;
        worldUiCam.orthographicSize = orthoSize;

        return (mainCam, worldUiCam);
    }

    private CameraController CreateTestCameraController(Camera mainCam)
    {
        GameObject ctrlGo = Track(new GameObject("TestCameraController"));
        CameraController camCtrl = ctrlGo.AddComponent<CameraController>();
        SetPrivateField(camCtrl, "mainCamera", mainCam);
        InvokePrivateMethod(camCtrl, "Awake");
        InvokePrivateMethod(camCtrl, "Start");
        InvokePrivateMethod(camCtrl, "OnEnable");
        _createdCameraControllers.Add(camCtrl);
        return camCtrl;
    }

    private PlayerInputController CreateTestInputController()
    {
        GameObject inputGo = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController input = inputGo.AddComponent<PlayerInputController>();
        InvokePrivateMethod(input, "Awake");
        InvokePrivateMethod(input, "OnEnable");
        input.PointerOverUIOverrideForTest = () => false;
        _createdInputControllers.Add(input);
        return input;
    }

    private GameMap CreateHexGameMap(int width = 8, int height = 8, float cellSize = 1.5f)
    {
        GameObject tilePrefab = Track(new GameObject("TilePrefab", typeof(Tile), typeof(BoxCollider)));

        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap map = mapGo.AddComponent<GameMap>();
        map.prefabTile = tilePrefab;
        InvokePrivateMethod(map, "Awake");

        MapDataSO mapData = ScriptableObject.CreateInstance<MapDataSO>();
        Track(mapData);
        mapData.width = width;
        mapData.height = height;
        mapData.cellSize = cellSize;
        mapData.gridOffset = Vector3.zero;
        mapData.InitializeGrid();
        for (int i = 0; i < mapData.cells.Count; i++)
        {
            mapData.cells[i].terrainID = "Floor";
            mapData.cells[i].objectID = "Empty";
            mapData.cells[i].eventID = "None";
        }

        map.TileCreateByMapData(mapData);
        return map;
    }

    private Character CreateCharacter(string name, CharacterFaction faction, Tile startTile = null)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 10f,
            staminaRegenPerSecond = 0f,
            moveRange = 5
        });
        character.curStamina = 10f;
        character.curMoveRange = 5;
        character.currentState = CharacterState.Idle;

        if (startTile != null)
        {
            character.characterMove.SetCurrentTile(startTile);
            go.transform.position = startTile.transform.position;
        }

        _createdCharacters.Add(character);
        return character;
    }

    private (Player player, PlayerBattleController controller) CreatePlayerBattleController(Character playerChar)
    {
        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController controller = new PlayerBattleController(player);
        _createdBattleControllers.Add(controller);
        return (player, controller);
    }

    private (RunManager runManager, BattleManager battleManager) CreateRunAndBattleManager(
        PlayerBattleController playerController,
        IReadOnlyList<ICharacterController> enemies,
        bool startCombat = true)
    {
        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);
        runManager.playerBattleController = playerController;

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);

        PropertyInfo bmProp = typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public);
        Assert.IsNotNull(bmProp);
        bmProp.SetValue(runManager, battleManager);

        var players = new List<ICharacterController> { playerController };
        var enemyList = new List<ICharacterController>();
        if (enemies != null)
        {
            for (int i = 0; i < enemies.Count; i++)
            {
                enemyList.Add(enemies[i]);
            }
        }

        battleManager.InitBattle(players, enemyList);
        if (startCombat)
        {
            battleManager.StartCombat();
        }

        return (runManager, battleManager);
    }

    private Card CreateCard(
        string name,
        string targetType,
        int minDistance = 1,
        int maxDistance = 3,
        int targetCount = 1,
        List<EffectArea> additionalAreas = null)
    {
        CardData data = new CardData
        {
            cardName = name,
            displayName = name,
            stamina = 1,
            targetType = targetType,
            targetMinDistance = minDistance,
            targetMaxDistance = maxDistance,
            targetCount = targetCount,
            allowDuplicateTarget = false,
            additionalEffectAreaList = additionalAreas ?? new List<EffectArea>()
        };
        Card card = new Card(data, null, null, -(_createdCards.Count + 1));
        _createdCards.Add(card);
        return card;
    }

    private Canvas CreateTestCanvas(string name)
    {
        GameObject canvasGo = Track(new GameObject(name, typeof(RectTransform), typeof(Canvas)));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        RectTransform rt = canvasGo.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1920f, 1080f);
        return canvas;
    }

    private EventSystem CreateTestEventSystem(string name)
    {
        GameObject esGo = Track(new GameObject(name, typeof(EventSystem)));
        return esGo.GetComponent<EventSystem>();
    }

    private TooltipManager CreateTestTooltipManager(Canvas canvas)
    {
        GameObject ttGo = Track(new GameObject("TooltipManager", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)));
        ttGo.transform.SetParent(canvas.transform, false);

        ContentSizeFitter fitter = ttGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        GameObject templatePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TooltipPanel.prefab");
        Assert.IsNotNull(templatePrefab, "TooltipPanel.prefab을 찾을 수 없습니다.");

        TooltipManager manager = ttGo.AddComponent<TooltipManager>();
        SetPrivateField(manager, "panelTemplatePrefab", templatePrefab.GetComponent<TooltipPanel>());
        InvokePrivateMethod(manager, "Awake");
        return manager;
    }

    private static void AssertViewportCentered(Camera cam, Vector3 worldPos, float tolerance = 0.03f)
    {
        Vector3 viewport = cam.WorldToViewportPoint(worldPos);
        Assert.AreEqual(0.5f, viewport.x, tolerance, $"대상 좌표 {worldPos}가 화면 X 중앙에 오지 않았습니다 (viewport={viewport}).");
        Assert.AreEqual(0.5f, viewport.y, tolerance, $"대상 좌표 {worldPos}가 화면 Y 중앙에 오지 않았습니다 (viewport={viewport}).");
    }

    [Test]
    public void BattleManager_StartTurn_FocusesTurnUnitRegardlessOfFaction_SyncsSpeed_AndResetsOnBattleEnd()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap();
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, map.GetTile(1, 1));
        Character enemyA = CreateCharacter("EnemyA", CharacterFaction.Enemy, map.GetTile(5, 6));
        Character enemyB = CreateCharacter("EnemyB", CharacterFaction.Enemy, map.GetTile(7, 4));

        var (_, playerCtrl) = CreatePlayerBattleController(playerChar);
        var enemyCtrlA = new StubEnemyController(enemyA);
        var enemyCtrlB = new StubEnemyController(enemyB);
        var (_, battleManager) = CreateRunAndBattleManager(playerCtrl, new ICharacterController[] { enemyCtrlA, enemyCtrlB });

        List<ICharacterController> startedTurns = new List<ICharacterController>();
        battleManager.OnTurnStarted += startedTurns.Add;

        // 1. 플레이어 턴 시작 시 (생존 적 무게중심 + 플레이어 위치) / 2 포커싱
        Vector3 enemiesCentroid = (enemyA.transform.position + enemyB.transform.position) * 0.5f;
        Vector3 expectedPlayerTurnFocus = (playerChar.transform.position + enemiesCentroid) * 0.5f;
        Assert.Less(Vector3.Distance(expectedPlayerTurnFocus, battleManager.ResolveTurnStartFocusPosition(playerCtrl)), 0.001f);

        battleManager.RequestTurnStart(playerChar);
        Assert.AreEqual(1, startedTurns.Count);
        Assert.AreSame(playerCtrl, startedTurns[0]);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        AssertViewportCentered(mainCam, expectedPlayerTurnFocus);
        battleManager.EndTurn(playerCtrl);

        // 2. 적 턴 시작 시 적 정중앙 포커싱 + 2배속 연동 확인
        BattleManager.SetGlobalBattleSpeedIndex(2, savePrefs: false); // 2.0x
        Assert.AreEqual(2.0f, camCtrl.TimeScale, 0.001f);

        battleManager.RequestTurnStart(enemyA);
        Assert.AreEqual(2, startedTurns.Count);
        Assert.AreSame(enemyCtrlA, startedTurns[1]);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);

        // defaultFocusDuration(0.4s)가 2배속에서는 0.2s 만에 완료됨
        camCtrl.StepCamera(0.21f);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        AssertViewportCentered(mainCam, enemyA.transform.position);

        // 3. 전투 종료 시 카메라 추적 및 줌 오버라이드 정리 확인 (생존 적 0명이면 플레이어 위치 폴백)
        camCtrl.SetZoomMultiplier(1.28f);
        camCtrl.StartFollow(enemyA.transform);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);

        battleManager.WinBattle();
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Assert.AreEqual(playerChar.transform.position, battleManager.ResolveTurnStartFocusPosition(playerCtrl));
    }

    [Test]
    public void BattleMovement_PlayerMove_EnemyMoveAction_AndDash_FollowAndRelease_WhileForcedMoveDoesNotHijack()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap();
        Tile pStart = map.GetTile(1, 1);
        Tile pDest = map.GetTile(3, 1);
        Tile eStart = map.GetTile(5, 1);
        Tile eDest = map.GetTile(5, 3);
        Tile dashDest = map.GetTile(4, 2);

        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, pStart);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, eStart);

        // 1. 플레이어 전투 이동 추적 및 종료 해제
        PlayerBattleMove battleMove = new PlayerBattleMove(playerChar.characterMove);
        battleMove.CheckCanMoveTiles();
        Assert.IsTrue(battleMove.ExecuteMoveToTile(pDest));
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        Assert.IsTrue(camCtrl.IsFollowingTarget(playerChar.transform));

        playerChar.characterMove.StopMoving();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Assert.IsNull(camCtrl.FollowTarget);

        // 2. 적 이동 액션(EnemyMoveAction) 추적 및 취소/정지 시 해제
        EnemyMoveAction enemyMove = new EnemyMoveAction(enemyChar, eDest);
        IEnumerator enemyRoutine = enemyMove.ExecuteRoutine();
        Assert.IsTrue(enemyRoutine.MoveNext());
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        Assert.IsTrue(camCtrl.IsFollowingTarget(enemyChar.transform));

        enemyMove.OnCanceled();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Assert.IsNull(camCtrl.FollowTarget);

        // 3. 돌진(DashToTile) 이동 추적 및 정지 해제
        Assert.Greater(playerChar.DashToTile(dashDest), 0);
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        Assert.IsTrue(camCtrl.IsFollowingTarget(playerChar.transform));

        // 이동 도중 사용자가 우클릭 드래그 팬으로 시점을 이탈하면 자유 시점 유지
        Vector2 startScreen = mainCam.WorldToScreenPoint(mainCam.transform.position);
        Vector2 dragScreen = mainCam.WorldToScreenPoint(mainCam.transform.position + mainCam.transform.right * 4f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(dragScreen);
        input.ProcessCameraPanEnd();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Vector3 manualCamPos = mainCam.transform.position;

        playerChar.characterMove.StopMoving();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Assert.AreEqual(manualCamPos, mainCam.transform.position);

        // 4. 강제 이동(넉백 MoveFlag.Forced)은 카메라 추적을 가로채지 않음
        enemyChar.characterMove.SetCurrentTile(eStart);
        enemyChar.transform.position = eStart.transform.position;
        enemyChar.ForcedMoveInDirection(LookDirection.West, 1);
        Assert.AreNotEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        enemyChar.characterMove.StopMoving();
    }

    [Test]
    public void CardPlayAction_FocusesSingleTarget_AoECenter_MultiTargetCentroid_AndSelf()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap();
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, map.GetTile(1, 1));
        Character enemyA = CreateCharacter("EnemyA", CharacterFaction.Enemy, map.GetTile(4, 2));
        Character enemyB = CreateCharacter("EnemyB", CharacterFaction.Enemy, map.GetTile(6, 4));

        var (_, playerCtrl) = CreatePlayerBattleController(playerChar);
        var (_, battleManager) = CreateRunAndBattleManager(
            playerCtrl,
            new ICharacterController[] { new StubEnemyController(enemyA), new StubEnemyController(enemyB) });
        battleManager.RequestTurnStart(playerChar);
        playerChar.curStamina = 10f;

        // 1. 단일 대상 카드 -> 적 위치 포커싱
        Card singleCard = CreateCard("Snipe", "SingleEnemy", 1, 5);
        CardPlayAction singleAction = new CardPlayAction(playerChar, singleCard, new List<Character> { enemyA }, enemyA.GetGridPosition());
        Assert.IsTrue(singleAction.TryResolveActionFocusPosition(out Vector3 singleFocus));
        Assert.AreEqual(enemyA.transform.position, singleFocus);

        IEnumerator singleRoutine = singleAction.ExecuteRoutine();
        Assert.IsTrue(singleRoutine.MoveNext());
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        AssertViewportCentered(mainCam, enemyA.transform.position);
        singleAction.OnCanceled();

        // 2. 광역 지점 지정(AreaGround + HexFill) -> AoE 중심 포커싱
        Card aoeCard = CreateCard(
            "Meteor",
            "AreaGround",
            1,
            5,
            additionalAreas: new List<EffectArea> { new EffectArea { areaType = "HexFill", distance = 1 } });
        Vector2Int aoeTargetCoord = new Vector2Int(5, 3);
        CardPlayAction aoeAction = new CardPlayAction(playerChar, aoeCard, new List<Character> { enemyA, enemyB }, aoeTargetCoord);
        Assert.IsTrue(aoeAction.TryResolveActionFocusPosition(out Vector3 aoeFocus));

        List<Vector2Int> aoeCoords = map.CalculateCardAoECoords(playerChar.GetGridPosition(), aoeTargetCoord, aoeCard.cardData, playerChar.characterMove.facingDirection);
        Vector3 expectedAoeCenter = Vector3.zero;
        int aoeCount = 0;
        for (int i = 0; i < aoeCoords.Count; i++)
        {
            Tile t = map.GetTile(aoeCoords[i]);
            if (t != null)
            {
                expectedAoeCenter += t.transform.position;
                aoeCount++;
            }
        }
        expectedAoeCenter /= aoeCount;
        Assert.Less(Vector3.Distance(expectedAoeCenter, aoeFocus), 0.001f);

        // 3. 다중 대상(MultiEnemy) -> 선택 대상 무게중심 포커싱
        Card multiCard = CreateCard("TwinShot", "MultiEnemy", 1, 5, targetCount: 2);
        CardPlayAction multiAction = new CardPlayAction(playerChar, multiCard, new List<Character> { enemyA, enemyB }, enemyB.GetGridPosition());
        Assert.IsTrue(multiAction.TryResolveActionFocusPosition(out Vector3 multiFocus));
        Vector3 expectedCentroid = (enemyA.transform.position + enemyB.transform.position) * 0.5f;
        Assert.Less(Vector3.Distance(expectedCentroid, multiFocus), 0.001f);

        // 4. 자기 대상(Self) -> 시전자 위치 포커싱
        Card selfCard = CreateCard("Guard", "Self", 0, 0);
        CardPlayAction selfAction = new CardPlayAction(playerChar, selfCard, new List<Character>(), playerChar.GetGridPosition());
        Assert.IsTrue(selfAction.TryResolveActionFocusPosition(out Vector3 selfFocus));
        Assert.AreEqual(playerChar.transform.position, selfFocus);
    }

    [Test]
    public void ClickFocusing_WorldUnit_TimelineSlot_SideHudCard_AndIntentBadge_FocusesWithoutBreakingRotateHoverOrTargeting()
    {
        GameObject timelinePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelinePanel.prefab");
        GameObject slotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelineSlotUI.prefab");
        GameObject sideHudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleSideUnitHUDPanel.prefab");
        GameObject intentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterIntentUI.prefab");
        Assert.IsNotNull(timelinePrefab);
        Assert.IsNotNull(slotPrefab);
        Assert.IsNotNull(sideHudPrefab);
        Assert.IsNotNull(intentPrefab);

        var (mainCam, _) = CreateTestCameras(new Vector3(2f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap();
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        Tile playerTile = map.GetTile(1, 2);
        Tile enemyTile = map.GetTile(6, 2);
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, playerTile);
        playerChar.characterMove.SetFacingDirection(LookDirection.West, true);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, enemyTile);
        if (enemyLayer >= 0) enemyChar.gameObject.layer = enemyLayer;
        BoxCollider enemyCol = enemyChar.gameObject.AddComponent<BoxCollider>();
        enemyCol.center = new Vector3(0f, 1f, 0f);
        enemyCol.size = new Vector3(1f, 2f, 1f);
        Physics.SyncTransforms();

        var (_, playerCtrl) = CreatePlayerBattleController(playerChar);
        var (_, battleManager) = CreateRunAndBattleManager(playerCtrl, new ICharacterController[] { new StubEnemyController(enemyChar) });
        playerChar.curStamina = 10f;
        battleManager.RequestTurnStart(playerChar);

        // 1. 월드 유닛 타일 클릭 록온 포커싱(플레이어-적 중간 지점) + 플레이어 회전 (Normal 모드 — 순수 타일 기준)
        Vector2 enemyScreenPos = mainCam.WorldToScreenPoint(enemyTile.transform.position);
        InvokePrivateMethod(playerCtrl, "HandleGlobalClick", enemyScreenPos);
        Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        Vector3 expectedLockOnMidpoint = PlayerBattleController.ComputeLockOnCameraFocusPosition(playerChar.transform.position, enemyChar.transform.position);
        AssertViewportCentered(mainCam, expectedLockOnMidpoint);

        // 2. 타깃팅 모드 중 월드 적 타일 클릭 -> 카드 시전 진행 (일반 모드 클릭과 비충돌)
        Card snipeCard = CreateCard("Snipe", "SingleEnemy", 1, 6);
        playerCtrl.TryUseCard(snipeCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, playerCtrl.controlState);
        Vector2 enemyScreenAfterFocus = mainCam.WorldToScreenPoint(enemyTile.transform.position);
        InvokePrivateMethod(playerCtrl, "HandleGlobalClick", enemyScreenAfterFocus);
        Assert.AreEqual(PlayerControlState.Normal, playerCtrl.controlState);

        ActionQueueManager queue = UnityEngine.Object.FindFirstObjectByType<ActionQueueManager>();
        if (queue != null)
        {
            queue.ClearQueue(invokeCanceled: true);
        }

        // 카메라 원점으로 되돌린 뒤 UI 클릭 테스트
        camCtrl.FocusOnPosition(playerChar.transform.position, immediate: true);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        Canvas canvas = CreateTestCanvas("FocusUICanvas");
        EventSystem es = CreateTestEventSystem("FocusUIES");
        CreateTestTooltipManager(canvas);

        // 3. BattleTimelinePanel 슬롯 호버(포커싱 미발생 + 하이라이트 유지) & 클릭(포커싱)
        BattleTimelinePanel timelinePanel = Track(UnityEngine.Object.Instantiate(timelinePrefab, canvas.transform, false)).GetComponent<BattleTimelinePanel>();
        InvokePrivateMethod(timelinePanel, "Awake");
        timelinePanel.BindBattle(battleManager);
        InvokePrivateMethod(timelinePanel, "LateUpdate");

        BattleSideUnitHUDPanel sidePanel = Track(UnityEngine.Object.Instantiate(sideHudPrefab, canvas.transform, false)).GetComponent<BattleSideUnitHUDPanel>();
        InvokePrivateMethod(sidePanel, "Awake");
        sidePanel.BindBattle(battleManager);

        BattleTimelineSlotUI enemySlot = FindTimelineSlot(timelinePanel, enemyChar);
        Assert.IsNotNull(enemySlot);

        PointerEventData leftEvent = new PointerEventData(es) { button = PointerEventData.InputButton.Left };
        PointerEventData rightEvent = new PointerEventData(es) { button = PointerEventData.InputButton.Right };

        // 호버 시 3방향 하이라이트는 켜지지만 카메라는 이동하지 않아야 함
        enemySlot.OnPointerEnter(leftEvent);
        Assert.IsTrue(sidePanel.ActiveRightCards[0].IsHighlighted);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        enemySlot.OnPointerExit(leftEvent);

        // 우클릭 및 고스트 클릭 무시
        enemySlot.OnPointerClick(rightEvent);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        BattleTimelineSlotUI ghostSlot = Track(UnityEngine.Object.Instantiate(slotPrefab, canvas.transform, false)).GetComponent<BattleTimelineSlotUI>();
        InvokePrivateMethod(ghostSlot, "Awake");
        TimelineEntry ghostEntry = enemySlot.BoundEntry;
        ghostSlot.Bind(in ghostEntry, isGhost: true);
        ghostSlot.OnPointerClick(leftEvent);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        // 타임라인 슬롯 좌클릭 -> 적 포커싱
        playerChar.characterMove.SetFacingDirection(LookDirection.West, true);
        enemySlot.OnPointerClick(leftEvent);
        Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        AssertViewportCentered(mainCam, enemyChar.transform.position);

        // 4. BattleSideUnitCardUI 좌클릭 -> 플레이어 포커싱
        BattleSideUnitCardUI playerCard = sidePanel.ActiveLeftCards[0];
        playerCard.OnPointerClick(leftEvent);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        AssertViewportCentered(mainCam, playerChar.transform.position);

        // 5. CharacterIntentUI 좌클릭 -> 적 포커싱
        CharacterIntentUI intentUI = Track(UnityEngine.Object.Instantiate(intentPrefab, canvas.transform, false)).GetComponent<CharacterIntentUI>();
        InvokePrivateMethod(intentUI, "Awake");
        intentUI.SetTarget(enemyChar.transform);
        intentUI.OnPointerClick(leftEvent);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        AssertViewportCentered(mainCam, enemyChar.transform.position);
    }

    [Test]
    public void TargetingAutoZoomOut_AppliesForLongRangeAndAoE_AndRestoresOnCancelCastTurnEndAndBattleEnd()
    {
        var (mainCam, worldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 5f);
        CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap();
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, map.GetTile(1, 1));
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, map.GetTile(2, 1));

        var (_, playerCtrl) = CreatePlayerBattleController(playerChar);
        var (_, battleManager) = CreateRunAndBattleManager(playerCtrl, new ICharacterController[] { new StubEnemyController(enemyChar) });
        playerChar.curStamina = 10f;
        battleManager.RequestTurnStart(playerChar);

        // 1. 근접 단일 대상(사거리 1, AoE 없음)은 줌아웃 미발동
        Card meleeSingle = CreateCard("MeleePoke", "SingleEnemy", minDistance: 1, maxDistance: 1);
        playerCtrl.TryUseCard(meleeSingle);
        Assert.AreEqual(PlayerControlState.TargetSelection, playerCtrl.controlState);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        playerCtrl.CancelCurrentState();

        // 2. 장거리 광역(AreaGround, 사거리 5, HexFill) -> 1.28x 줌아웃 + WorldUICamera 동기화 -> 취소 시 원복
        Card longAoeCard = CreateCard(
            "Artillery",
            "AreaGround",
            minDistance: 1,
            maxDistance: 5,
            additionalAreas: new List<EffectArea> { new EffectArea { areaType = "HexFill", distance = 1 } });
        playerCtrl.TryUseCard(longAoeCard);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(5f * PlayerBattleController.TargetingZoomMultiplierWideOrLongArea, camCtrl.TargetZoomSize, 0.001f);

        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(camCtrl.TargetZoomSize, mainCam.orthographicSize, 0.01f);
        Assert.AreEqual(mainCam.orthographicSize, worldUiCam.orthographicSize, 0.0001f);

        playerCtrl.CancelCurrentState();
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(5f, mainCam.orthographicSize, 0.01f);
        Assert.AreEqual(5f, worldUiCam.orthographicSize, 0.0001f);

        // 3. 장거리 단일(사거리 3) -> 1.16x 줌아웃 -> 턴 종료 시 원복
        Card midSingle = CreateCard("MidShot", "SingleEnemy", minDistance: 1, maxDistance: 3);
        playerCtrl.TryUseCard(midSingle);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(5f * PlayerBattleController.TargetingZoomMultiplierMidSingle, camCtrl.TargetZoomSize, 0.001f);

        battleManager.EndTurn(playerCtrl);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
    }

    private static BattleTimelineSlotUI FindTimelineSlot(BattleTimelinePanel panel, Character target)
    {
        FieldInfo field = typeof(BattleTimelinePanel).GetField("_activeSlots", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field);
        IList activeSlots = field.GetValue(panel) as IList;
        Assert.IsNotNull(activeSlots);

        for (int i = 0; i < activeSlots.Count; i++)
        {
            object slotObj = activeSlots[i];
            FieldInfo uiField = slotObj.GetType().GetField("ui", BindingFlags.Instance | BindingFlags.Public);
            BattleTimelineSlotUI slotUI = uiField != null ? uiField.GetValue(slotObj) as BattleTimelineSlotUI : null;
            if (slotUI != null && slotUI.BoundCharacter == target)
            {
                return slotUI;
            }
        }
        return null;
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{typeof(T).Name}.{fieldName} 정적 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backingField, $"{typeof(T).Name}.{propertyName} 정적 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backingField.SetValue(null, value);
    }
}
