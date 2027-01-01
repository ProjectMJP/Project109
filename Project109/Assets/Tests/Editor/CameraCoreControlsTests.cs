using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[TestFixture]
public class CameraCoreControlsTests
{
    private const string PREF_BATTLE_SPEED_INDEX = "Settings_BattleSpeedIndex";

    private sealed class StubEnemyController : ICharacterController
    {
        public Character controlledCharacter { get; }

        public StubEnemyController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private sealed class DummyModalPopup : UIPanelBase
    {
        public override bool CanCloseByCancel => true;
        public override bool DestroyOnClose => false;
    }

    private sealed class StubInteractable : MonoBehaviour, IInteractable
    {
        public bool requiresFocus = true;
        public int interactCount;

        public bool RequiresCameraFocus => requiresFocus;

        public void OnInteract()
        {
            interactCount++;
        }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Camera> _disabledSceneMainCameras = new List<Camera>();
    private readonly List<CameraController> _createdCameraControllers = new List<CameraController>();
    private readonly List<PlayerInputController> _createdInputControllers = new List<PlayerInputController>();
    private readonly List<PlayerBattleController> _createdBattleControllers = new List<PlayerBattleController>();
    private readonly List<PlayerExploreController> _createdExploreControllers = new List<PlayerExploreController>();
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
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdExploreControllers.Count - 1; i >= 0; i--)
        {
            if (_createdExploreControllers[i] != null)
            {
                _createdExploreControllers[i].Dispose();
            }
        }
        _createdExploreControllers.Clear();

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
            Character character = _createdCharacters[i];
            if (character != null)
            {
                if (character.characterMove != null)
                {
                    character.characterMove.StopMoving();
                }
                character.StopAllCoroutines();
            }
        }
        _createdCharacters.Clear();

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
        _ = CardUI.IsAnyCardDragging;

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

    private Character CreateCharacter(string name, CharacterFaction faction, float maxStamina = 10f, float curStamina = 10f)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = maxStamina,
            staminaRegenPerSecond = 0f,
            moveStaminaCost = 4
        });
        character.curStamina = curStamina;
        character.currentState = CharacterState.Idle;
        _createdCharacters.Add(character);
        return character;
    }

    private GameMap CreateHexGameMap(int width, int height, float cellSize = 1f)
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

    private Card CreateCard(string name, int staminaCost, string targetType, Character owner)
    {
        CardData data = new CardData
        {
            cardName = name,
            displayName = name,
            stamina = staminaCost,
            targetType = targetType,
            targetMinDistance = 1,
            targetMaxDistance = 4
        };
        Card card = new Card(data, owner, null, -(_createdCards.Count + 1));
        _createdCards.Add(card);
        return card;
    }

    private (RunManager runManager, BattleManager battleManager) CreateRunWithBattle(ICharacterController currentTurnCtrl, Character enemyChar)
    {
        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", runManager);

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        _createdBattleManagers.Add(battleManager);

        PropertyInfo bmProp = typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public);
        Assert.IsNotNull(bmProp);
        bmProp.SetValue(runManager, battleManager);

        List<ICharacterController> players = new List<ICharacterController>();
        if (currentTurnCtrl != null && currentTurnCtrl.controlledCharacter != null && currentTurnCtrl.controlledCharacter.faction == CharacterFaction.Player)
        {
            players.Add(currentTurnCtrl);
        }

        List<ICharacterController> enemies = new List<ICharacterController>();
        if (enemyChar != null)
        {
            enemies.Add(currentTurnCtrl != null && currentTurnCtrl.controlledCharacter == enemyChar
                ? currentTurnCtrl
                : new StubEnemyController(enemyChar));
        }

        SetPrivateField(battleManager, "playerTeam", players);
        SetPrivateField(battleManager, "enemyTeam", enemies);
        SetPrivateAutoProperty(battleManager, "battleState", BattleState.TurnInProgress);
        SetPrivateAutoProperty(battleManager, "currentTurnController", currentTurnCtrl);

        return (runManager, battleManager);
    }

    [Test]
    public void RightClick_CancelPriority_BlocksCameraPanDuringTargetingMoveAndSameFrameCardCancel()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap(width: 4, height: 4, cellSize: 1.5f);
        Character playerChar = CreateCharacter("CancelPriorityPlayer", CharacterFaction.Player, maxStamina: 10f, curStamina: 10f);
        Character enemyChar = CreateCharacter("CancelPriorityEnemy", CharacterFaction.Enemy, maxStamina: 10f, curStamina: 10f);
        Tile playerTile = map.GetTile(0, 0);
        Tile enemyTile = map.GetTile(1, 0);
        Assert.IsNotNull(playerTile);
        Assert.IsNotNull(enemyTile);
        playerChar.transform.position = playerTile.transform.position;
        playerChar.characterMove.SetCurrentTile(playerTile);
        enemyChar.transform.position = enemyTile.transform.position;
        enemyChar.characterMove.SetCurrentTile(enemyTile);

        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        PlayerBattleController battleController = new PlayerBattleController(player);
        _createdBattleControllers.Add(battleController);
        CreateRunWithBattle(battleController, enemyChar);
        battleController.OnTurnStart();

        Vector3 initialCamPos = mainCam.transform.position;
        Vector2 startScreen = mainCam.WorldToScreenPoint(initialCamPos);
        Vector2 dragScreen = mainCam.WorldToScreenPoint(initialCamPos + mainCam.transform.right * 4f);

        // 1. 타깃팅 모드 중 단발 우클릭(< 8px): 타깃팅 취소만 소비되고 카메라는 이동하지 않아야 함
        Card targetingCard = CreateCard("TargetedStrike", staminaCost: 1, targetType: "SingleEnemy", owner: playerChar);
        player.battleDeck.hand.Add(targetingCard);
        battleController.TryUseCard(targetingCard);
        Assert.AreEqual(PlayerControlState.TargetSelection, battleController.controlState);

        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        Assert.IsTrue(input.ProcessRightClickRelease(startScreen));
        Assert.IsFalse(input.IsCameraPanActive);
        Assert.AreEqual(PlayerControlState.Normal, battleController.controlState);
        Assert.AreEqual(initialCamPos, mainCam.transform.position);

        // 2. 적 유닛 록온 상태에서 우클릭 드래그(>= 8px): 카메라 팬만 동작하고 록온은 유지되어야 함
        Assert.IsTrue(battleController.LockFacingOnCharacter(enemyChar));
        Assert.IsTrue(battleController.IsFacingLocked);
        camCtrl.FocusOnPosition(initialCamPos, immediate: true);
        mainCam.transform.position = initialCamPos;

        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        Assert.IsTrue(input.IsCameraPanActive);
        input.ProcessCameraPanDrag(dragScreen);
        Assert.Greater(Vector3.Distance(initialCamPos, mainCam.transform.position), 0.1f);
        Assert.IsFalse(input.ProcessRightClickRelease(dragScreen));
        Assert.IsTrue(battleController.IsFacingLocked, "우클릭 드래그(화면 패닝) 중에는 록온이 유지되어야 합니다.");

        // 2-B. 카드 미선택 + 내 턴 단발 우클릭(< 8px): 제자리 회전 확정 시 기존 록온이 자동 해제되어야 함
        Vector2 rotateTileScreen = mainCam.WorldToScreenPoint(map.GetTile(1, 2).transform.position);
        Assert.IsTrue(input.ProcessRightClickPress(rotateTileScreen));
        Assert.IsTrue(input.ProcessRightClickRelease(rotateTileScreen));
        Assert.IsFalse(battleController.IsFacingLocked, "단발 우클릭 제자리 회전 확정 시 기존 록온은 자동 해제되어야 합니다.");

        camCtrl.FocusOnPosition(initialCamPos, immediate: true);
        mainCam.transform.position = initialCamPos;

        // 3. 동일 프레임 내 카드 드래그 우클릭 취소(NotifyDragCanceled): 카메라 팬 차단
        GameObject esGo = Track(new GameObject("CardCancelES", typeof(EventSystem)));
        GameObject canvasGo = Track(new GameObject("CardCancelCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        GameObject cardGo = Track(new GameObject("DragCard", typeof(RectTransform), typeof(CanvasGroup), typeof(Image)));
        cardGo.transform.SetParent(canvasGo.transform, false);
        GameObject highlightGo = Track(new GameObject("SelectHighlight", typeof(RectTransform), typeof(Image)));
        highlightGo.transform.SetParent(cardGo.transform, false);
        CardUI cardUI = cardGo.AddComponent<CardUI>();
        cardUI.selectHighlightObject = highlightGo;
        InvokePrivateMethod(cardUI, "Awake");
        cardUI.usePlayGesture = true;

        PointerEventData dragData = new PointerEventData(esGo.GetComponent<EventSystem>())
        {
            button = PointerEventData.InputButton.Left,
            position = Vector2.zero
        };
        cardUI.OnBeginDrag(dragData);
        cardUI.CancelDrag();
        Assert.IsTrue(UIDragInputGuard.WasDragCanceledThisFrame);

        Assert.IsFalse(input.ProcessRightClickPress(startScreen));
        Assert.IsFalse(input.IsCameraPanActive);
        Assert.AreEqual(initialCamPos, mainCam.transform.position);

        // 4. 취소 대상이 없는 Normal 상태에서 우클릭 드래그는 정상적으로 카메라 팬 수행
        UIDragInputGuard.ClearAll();
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        Assert.IsTrue(input.IsCameraPanActive);
        input.ProcessCameraPanDrag(dragScreen);
        Assert.Greater(Vector3.Distance(initialCamPos, mainCam.transform.position), 0.1f);
        Assert.AreEqual(CameraControlMode.ManualPan, camCtrl.CurrentMode);
        input.ProcessCameraPanEnd();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
    }

    [Test]
    public void GameMap_TryGetWorldBounds_AndCameraController_SetBounds_ClampsPanAndSlidesAlongEdge()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(2f, 12f, -10f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap(width: 4, height: 4, cellSize: 2f);
        Assert.IsTrue(map.TryGetWorldBounds(out Bounds mapBounds));
        Assert.Greater(mapBounds.size.x, 4f);
        Assert.Greater(mapBounds.size.z, 4f);

        camCtrl.SetBounds(mapBounds, padding: 1.5f);
        Assert.IsTrue(camCtrl.HasBounds);

        camCtrl.FocusOnPosition(mapBounds.center, immediate: true);
        Vector3 centeredCamPos = mainCam.transform.position;

        // 대각선(우상단)으로 맵 경계를 크게 벗어나는 우클릭 드래그 시도
        Vector2 startScreen = mainCam.WorldToScreenPoint(centeredCamPos);
        Vector2 farDiagonalDragScreen = new Vector2(startScreen.x - 900f, startScreen.y - 900f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(farDiagonalDragScreen);
        input.ProcessCameraPanEnd();

        // 카메라의 화면 중앙 지면 교차점이 경계(+패딩) 내부에 클램핑되어야 하며 Y 높이는 유지되어야 함
        Ray centerRay = new Ray(mainCam.transform.position, mainCam.transform.forward);
        Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, mapBounds.center.y, 0f));
        Assert.IsTrue(groundPlane.Raycast(centerRay, out float enter));
        Vector3 clampedLookPoint = centerRay.GetPoint(enter);

        Assert.LessOrEqual(clampedLookPoint.x, mapBounds.max.x + 1.501f);
        Assert.GreaterOrEqual(clampedLookPoint.x, mapBounds.min.x - 1.501f);
        Assert.LessOrEqual(clampedLookPoint.z, mapBounds.max.z + 1.501f);
        Assert.GreaterOrEqual(clampedLookPoint.z, mapBounds.min.z - 1.501f);
        Assert.AreEqual(centeredCamPos.y, mainCam.transform.position.y, 0.001f);

        // 한 축(X)이 경계에 닿은 상태에서 Z축 대각 이동 시 Z축 슬라이딩은 허용되어야 함
        float beforeSlideZ = mainCam.transform.position.z;
        Vector2 slideScreen = new Vector2(startScreen.x - 200f, startScreen.y + 120f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(slideScreen);
        input.ProcessCameraPanEnd();
        Assert.Less(mainCam.transform.position.z, beforeSlideZ - 0.05f, "경계 모서리에서도 반대 축 슬라이딩 이동은 허용되어야 합니다.");

        camCtrl.ClearBounds();
        Assert.IsFalse(camCtrl.HasBounds);
    }

    [Test]
    public void CameraController_FocusFollowTimeScale_AndManualPanDetach_WorkCorrectly()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        // 1. TimeScale(1x vs 2x)에 따른 FocusOnPosition 보간 속도 차이 검증
        Vector3 focusTarget = new Vector3(10f, 0f, 10f);
        camCtrl.SetTimeScale(1f);
        camCtrl.FocusOnPosition(focusTarget, duration: 1.0f);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(0.25f);
        Vector3 posAt1x = mainCam.transform.position;

        // 동일 시작 위치로 되돌린 뒤 2x 배속으로 0.25초 진행 시 더 멀리 이동해야 함
        mainCam.transform.position = new Vector3(0f, 12f, -12f);
        camCtrl.SetTimeScale(2f);
        camCtrl.FocusOnPosition(focusTarget, duration: 1.0f);
        camCtrl.StepCamera(0.25f);
        Vector3 posAt2x = mainCam.transform.position;

        Assert.Greater(Vector3.Distance(new Vector3(0f, 12f, -12f), posAt2x),
            Vector3.Distance(new Vector3(0f, 12f, -12f), posAt1x) + 0.1f,
            "2x 배속에서는 동일 델타 타임 동안 포커스 이동량이 더 커야 합니다.");

        camCtrl.StepCamera(0.5f);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        // 2. StartFollow 추적 및 우클릭 드래그 시 추적 해제(OnManualPanStarted)
        GameObject targetGo = Track(new GameObject("FollowTarget"));
        targetGo.transform.position = new Vector3(15f, 0f, 6f);

        int manualPanCount = 0;
        camCtrl.OnManualPanStarted += () => manualPanCount++;

        camCtrl.StartFollow(targetGo.transform);
        Assert.IsTrue(camCtrl.IsFollowingTarget(targetGo.transform));
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);

        Vector3 beforeFollowStep = mainCam.transform.position;
        camCtrl.StepCamera(0.1f);
        Assert.Greater(Vector3.Distance(beforeFollowStep, mainCam.transform.position), 0.1f);

        Vector2 startScreen = mainCam.WorldToScreenPoint(mainCam.transform.position);
        Vector2 dragScreen = mainCam.WorldToScreenPoint(mainCam.transform.position + mainCam.transform.right * 3f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(dragScreen);

        Assert.AreEqual(1, manualPanCount);
        Assert.IsFalse(camCtrl.IsFollowingTarget(targetGo.transform));
        Assert.IsNull(camCtrl.FollowTarget);
        Assert.AreEqual(CameraControlMode.ManualPan, camCtrl.CurrentMode);

        input.ProcessCameraPanEnd();
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
    }

    [Test]
    public void CameraController_SetZoomOverrideAndResetZoom_SyncsChildWorldUICameraAndRespectsTimeScale()
    {
        var (mainCam, worldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 5f);
        CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        Assert.AreEqual(5f, camCtrl.BaseZoomSize, 0.001f);
        Assert.IsFalse(camCtrl.IsZoomOverridden);

        // 타깃팅 줌아웃(5 -> 8) 보간 및 자식 WorldUICamera 동기화 검증
        camCtrl.SetTimeScale(2f);
        camCtrl.SetZoomOverride(8f);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(8f, camCtrl.TargetZoomSize, 0.001f);

        camCtrl.StepCamera(0.05f);
        Assert.Greater(mainCam.orthographicSize, 5f);
        Assert.Less(mainCam.orthographicSize, 8f);
        Assert.AreEqual(mainCam.orthographicSize, worldUiCam.orthographicSize, 0.0001f,
            "WorldUICamera는 Main Camera의 orthographicSize와 항상 동기화되어야 합니다.");

        for (int i = 0; i < 20; i++)
        {
            camCtrl.StepCamera(0.1f);
        }
        Assert.AreEqual(8f, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(8f, worldUiCam.orthographicSize, 0.005f);

        // ResetZoom 즉시 복귀 검증
        camCtrl.ResetZoom(immediate: true);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(5f, mainCam.orthographicSize, 0.001f);
        Assert.AreEqual(5f, worldUiCam.orthographicSize, 0.001f);
    }

    [Test]
    public void SpaceRecenterHotkey_FocusesOrReattachesExploreAndBattleTurnUnit_AndRespectsModalAndInputFieldGuards()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameObject gsmGo = Track(new GameObject("TestGameSceneManager"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");
        InvokePrivateMethod(gsm, "OnEnable");

        Character playerChar = CreateCharacter("ExploreHero", CharacterFaction.Player);
        playerChar.transform.position = new Vector3(12f, 0f, 4f);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);
        gsm.player = player;

        // 1. 비전투 정지 상태(Idle): Space 시 플레이어 위치로 포커싱
        Assert.IsTrue(input.ProcessCameraRecenterHotkey());
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        // 2. 비전투 이동 중(Move) 자유 시점 이탈 후 Space: 플레이어 추적 재결합
        playerChar.currentState = CharacterState.Move;
        Assert.IsTrue(input.ProcessCameraRecenterHotkey());
        Assert.IsTrue(camCtrl.IsFollowingTarget(playerChar.transform));

        // 3. 전투 중 현재 턴 유닛(적)으로 포커싱 전환 검증
        playerChar.currentState = CharacterState.Idle;
        Character enemyChar = CreateCharacter("TurnEnemy", CharacterFaction.Enemy);
        enemyChar.transform.position = new Vector3(-8f, 0f, 14f);
        StubEnemyController enemyCtrl = new StubEnemyController(enemyChar);
        CreateRunWithBattle(enemyCtrl, enemyChar);

        Vector3 beforeEnemyFocus = mainCam.transform.position;
        Assert.IsTrue(input.ProcessCameraRecenterHotkey());
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(1f);
        Assert.Greater(Vector3.Distance(beforeEnemyFocus, mainCam.transform.position), 5f);

        // 4. BattleManager 배속 변경 이벤트가 CameraController.SetTimeScale에 반영되는지 검증
        BattleManager.SetGlobalBattleSpeedIndex(2, savePrefs: false); // 2.0x
        Assert.AreEqual(2.0f, camCtrl.TimeScale, 0.001f);

        // 5. UIManager 모달 팝업 오픈 시 Space 차단 검증
        GameObject uiManagerGo = Track(new GameObject("TestUIManager"));
        UIManager uiManager = uiManagerGo.AddComponent<UIManager>();
        SetStaticAutoProperty<UIManager>("instance", uiManager);

        GameObject popupGo = Track(new GameObject("DummyModal", typeof(RectTransform)));
        popupGo.transform.SetParent(uiManagerGo.transform, false);
        DummyModalPopup modal = popupGo.AddComponent<DummyModalPopup>();
        modal.uiLayerType = UILayerType.Popup;
        modal.blockWorldInput = true;
        uiManager.PushActiveUIPanel(modal);

        Assert.IsFalse(gsm.HandleCameraRecenterHotkey());

        // 모달 닫은 후 TMP_InputField 포커스 상태에서는 Input 단계에서 Space 차단 검증
        uiManager.CloseUI(modal);
        Assert.IsFalse(uiManager.IsWorldInputBlocked);

        EventSystem prevEventSystem = EventSystem.current;
        GameObject esGo = Track(new GameObject("InputFieldES", typeof(EventSystem)));
        EventSystem eventSystem = esGo.GetComponent<EventSystem>();
        InvokePrivateMethod(eventSystem, "OnEnable");
        GameObject inputFieldGo = Track(new GameObject("SearchInput", typeof(RectTransform), typeof(TMP_InputField)));

        if (EventSystem.current != eventSystem)
        {
            EventSystem.current = eventSystem;
        }
        try
        {
            eventSystem.SetSelectedGameObject(inputFieldGo);
            Assert.IsNotNull(EventSystem.current);
            Assert.AreSame(inputFieldGo, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(input.ProcessCameraRecenterHotkey(), "텍스트 입력 필드 포커스 중에는 Space 복귀 단축키가 차단되어야 합니다.");
        }
        finally
        {
            InvokePrivateMethod(eventSystem, "OnDisable");
            if (prevEventSystem != null)
            {
                EventSystem.current = prevEventSystem;
            }
        }
    }

    [Test]
    public void PlayerExploreController_FollowsDuringMove_RespectsManualPanDetach_AndFocusesInteractable()
    {
        var (mainCam, _) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f));
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        GameMap map = CreateHexGameMap(width: 6, height: 6, cellSize: 1.5f);
        Character playerChar = CreateCharacter("ExplorePlayer", CharacterFaction.Player);
        Tile startTile = map.GetTile(0, 0);
        Tile destTile = map.GetTile(3, 0);
        Tile npcTile = map.GetTile(1, 0);
        Assert.IsNotNull(startTile);
        Assert.IsNotNull(destTile);
        Assert.IsNotNull(npcTile);

        playerChar.transform.position = startTile.transform.position;
        playerChar.characterMove.SetCurrentTile(startTile);

        Player player = new Player(playerChar);
        _createdPlayers.Add(player);
        PlayerExploreController explore = new PlayerExploreController(player);
        _createdExploreControllers.Add(explore);
        explore.Activate();

        // 1. 일반 타일 이동 시작 -> 추적(Following) 활성화 확인
        Assert.IsTrue(destTile.CanEnter(playerChar.characterMove), "destTile.CanEnter가 true여야 합니다.");
        List<Tile> checkPath = map.FindPath(startTile, destTile, playerChar.characterMove.capabilities);
        Assert.IsNotNull(checkPath);
        Assert.Greater(checkPath.Count, 0, "유효한 탐색 경로가 계산되어야 합니다.");
        InvokePrivateMethod(explore, "HandleTileMovementClick", destTile);
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode, $"Expected Following but was {camCtrl.CurrentMode}, followTarget={(camCtrl.FollowTarget != null ? camCtrl.FollowTarget.name : "null")}");
        Assert.IsTrue(camCtrl.IsFollowingTarget(playerChar.transform));

        // 2. 이동 완료 콜백 시 아직 추적 중이면 도착 위치로 부드럽게 정착(Focusing)
        playerChar.characterMove.StopMoving();
        InvokePrivateMethod(explore, "HandleExploreMoveCompleted");
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        camCtrl.StepCamera(0.5f);
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        // 3. 이동 도중 우클릭 드래그로 추적을 끊은 뒤 이동이 완료되면 자유 시점을 강제로 되돌리지 않아야 함
        playerChar.transform.position = startTile.transform.position;
        playerChar.characterMove.SetCurrentTile(startTile);
        InvokePrivateMethod(explore, "HandleTileMovementClick", destTile);
        Assert.IsTrue(camCtrl.IsFollowingTarget(playerChar.transform));

        Vector2 startScreen = mainCam.WorldToScreenPoint(mainCam.transform.position);
        Vector2 dragScreen = mainCam.WorldToScreenPoint(mainCam.transform.position + mainCam.transform.right * 4f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(dragScreen);
        input.ProcessCameraPanEnd();
        Vector3 userPannedCamPos = mainCam.transform.position;
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);

        playerChar.characterMove.StopMoving();
        InvokePrivateMethod(explore, "HandleExploreMoveCompleted");
        Assert.AreEqual(CameraControlMode.Free, camCtrl.CurrentMode);
        Assert.AreEqual(userPannedCamPos, mainCam.transform.position, "사용자가 우클릭으로 추적을 해제한 후에는 이동 완료 시 카메라를 강제로 되돌리지 않아야 합니다.");

        // 4. 인접한 상호작용 오브젝트 클릭 시 대상 위치로 카메라 포커싱 및 상호작용 실행
        GameObject npcGo = Track(new GameObject("StubInteractableObj"));
        npcGo.transform.position = npcTile.transform.position;
        StubInteractable stubNpc = npcGo.AddComponent<StubInteractable>();
        stubNpc.requiresFocus = true;

        InvokePrivateMethod(explore, "HandleInteractionClick", (IInteractable)stubNpc);
        Assert.AreEqual(1, stubNpc.interactCount);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
    }

    [Test]
    public void CameraWheelZoom_ChannelSplit_PreservesUserZoomAcrossOverrideResetAndCameraMovement_AndSyncsWorldUI()
    {
        var (mainCam, worldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 5f);
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        Assert.AreEqual(5f, camCtrl.BaseZoomSize, 0.001f);
        Assert.AreEqual(5f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsFalse(camCtrl.IsZoomOverridden);

        // 1. Windows 원시 델타(+120 = +1노치 줌인) 정규화 및 WorldUICamera 동기화
        Assert.IsTrue(input.ProcessCameraZoomScroll(120f));
        Assert.AreEqual(4.4f, camCtrl.UserZoomSize, 0.001f);
        Assert.AreEqual(4.4f, camCtrl.TargetZoomSize, 0.001f);
        Assert.IsFalse(camCtrl.IsZoomOverridden);

        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(4.4f, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(mainCam.orthographicSize, worldUiCam.orthographicSize, 0.0001f);

        // 2. 정규화 델타(-2노치 줌아웃 -> 5.6, +3노치 줌인 -> 3.8)
        Assert.IsTrue(input.ProcessCameraZoomScroll(-2f));
        Assert.AreEqual(5.6f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsTrue(input.ProcessCameraZoomScroll(3f));
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);
        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(3.8f, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(3.8f, worldUiCam.orthographicSize, 0.005f);

        // 3. 확정 스펙 A: 포커스·팔로우·우클릭 팬 이동 중 유저 휠 줌 유지 및 휠 입력 시 모드 유지
        camCtrl.FocusOnPosition(new Vector3(6f, 0f, 4f), duration: 1.0f);
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsTrue(input.ProcessCameraZoomScroll(-1f)); // 4.4
        Assert.AreEqual(CameraControlMode.Focusing, camCtrl.CurrentMode);
        Assert.AreEqual(4.4f, camCtrl.UserZoomSize, 0.001f);
        camCtrl.StepCamera(1.5f);

        GameObject followTarget = Track(new GameObject("ZoomFollowTarget"));
        followTarget.transform.position = new Vector3(-4f, 0f, 5f);
        camCtrl.StartFollow(followTarget.transform);
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        Assert.AreEqual(4.4f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsTrue(input.ProcessCameraZoomScroll(1f)); // 3.8
        Assert.AreEqual(CameraControlMode.Following, camCtrl.CurrentMode);
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);

        Vector2 startScreen = mainCam.WorldToScreenPoint(mainCam.transform.position);
        Vector2 dragScreen = mainCam.WorldToScreenPoint(mainCam.transform.position + mainCam.transform.right * 3f);
        Assert.IsTrue(input.ProcessRightClickPress(startScreen));
        input.ProcessCameraPanDrag(dragScreen);
        Assert.AreEqual(CameraControlMode.ManualPan, camCtrl.CurrentMode);
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);
        input.ProcessCameraPanEnd();
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);

        // 4. 확정 스펙 B: SetZoomOverride -> ResetZoom 시 _baseZoomSize(5)가 아닌 _userZoomSize(3.8)로 복귀
        camCtrl.SetZoomOverride(8f, immediate: true);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(8f, camCtrl.TargetZoomSize, 0.001f);
        Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);
        Assert.AreEqual(8f, mainCam.orthographicSize, 0.001f);
        Assert.AreEqual(8f, worldUiCam.orthographicSize, 0.001f);

        camCtrl.ResetZoom(immediate: false);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(3.8f, camCtrl.TargetZoomSize, 0.001f);
        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(3.8f, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(3.8f, worldUiCam.orthographicSize, 0.005f);

        // 5. 유저가 더 멀리 줌아웃한 상태(최대 7.5)에서 1.28x(6.4) 배율 요청 시 강제로 줌인되지 않음
        for (int i = 0; i < 7; i++) input.ProcessCameraZoomScroll(-1f); // 3.8 + 4.2 -> max 7.5 클램핑
        Assert.AreEqual(7.5f, camCtrl.UserZoomSize, 0.001f);
        camCtrl.SetZoomMultiplier(1.28f, immediate: true);
        Assert.AreEqual(7.5f, camCtrl.TargetZoomSize, 0.001f);
        camCtrl.ResetZoom(immediate: true);
        Assert.AreEqual(7.5f, camCtrl.TargetZoomSize, 0.001f);

        // 6. 임시 오버라이드 중 유저가 직접 휠을 돌리면 오버라이드 해제 후 현재 화면 줌 기준으로 이어서 조정
        camCtrl.SetZoomOverride(7.4f, immediate: true);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.IsTrue(input.ProcessCameraZoomScroll(1f)); // 7.4 - 0.6 = 6.8
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(6.8f, camCtrl.UserZoomSize, 0.001f);
        camCtrl.ResetZoom(immediate: true);
        Assert.AreEqual(6.8f, mainCam.orthographicSize, 0.001f);

        // 7. 최소/최대 줌 클램핑 및 WorldUICamera 동기화
        for (int i = 0; i < 10; i++) input.ProcessCameraZoomScroll(5f);
        Assert.AreEqual(camCtrl.MinUserZoomSize, camCtrl.UserZoomSize, 0.001f);
        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(camCtrl.MinUserZoomSize, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(mainCam.orthographicSize, worldUiCam.orthographicSize, 0.0001f);

        for (int i = 0; i < 10; i++) input.ProcessCameraZoomScroll(-5f);
        Assert.AreEqual(camCtrl.MaxUserZoomSize, camCtrl.UserZoomSize, 0.001f);
        for (int i = 0; i < 20; i++) camCtrl.StepCamera(0.1f);
        Assert.AreEqual(camCtrl.MaxUserZoomSize, mainCam.orthographicSize, 0.005f);
        Assert.AreEqual(mainCam.orthographicSize, worldUiCam.orthographicSize, 0.0001f);
    }

    [Test]
    public void CameraWheelZoom_GuardsBlockScrollOverUIWorldBlockAndDragGuard_AndReduceCameraMotionAllowsManualOnly()
    {
        var (mainCam, worldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 5f);
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        bool prevReduceMotion = GameFeelAccessibilitySettings.ReduceCameraMotion;
        try
        {
            GameFeelAccessibilitySettings.SetReduceCameraMotion(false, savePrefs: false);

            // 1. 입력 가드: 0 델타, UI/스크롤뷰 호버, 월드 입력 차단, UI 드래그 가드
            Assert.IsFalse(input.ProcessCameraZoomScroll(0f));

            input.PointerOverUIOverrideForTest = () => true;
            Assert.IsFalse(input.ProcessCameraZoomScroll(120f), "UI/스크롤뷰 위 호버 시 휠 줌이 차단되어야 합니다.");
            Assert.AreEqual(5f, camCtrl.UserZoomSize, 0.001f);
            input.PointerOverUIOverrideForTest = () => false;

            input.IsWorldInputBlocked = true;
            Assert.IsFalse(input.ProcessCameraZoomScroll(-120f), "IsWorldInputBlocked 상태에서는 휠 줌이 차단되어야 합니다.");
            Assert.AreEqual(5f, camCtrl.UserZoomSize, 0.001f);
            input.IsWorldInputBlocked = false;

            object dragOwner = new object();
            UIDragInputGuard.BeginDrag(dragOwner);
            Assert.IsFalse(input.ProcessCameraZoomScroll(120f), "UIDragInputGuard 활성 중에는 휠 줌이 차단되어야 합니다.");
            Assert.AreEqual(5f, camCtrl.UserZoomSize, 0.001f);
            UIDragInputGuard.EndDrag(dragOwner);

            // 2. 확정 스펙 C: ReduceCameraMotion ON 시 자동 줌만 억제하고 유저 수동 휠 줌은 즉시 허용
            Assert.IsTrue(input.ProcessCameraZoomScroll(2f)); // 5.0 - 1.2 = 3.8
            camCtrl.SetZoomOverride(8f, immediate: true);
            Assert.IsTrue(camCtrl.IsZoomOverridden);

            GameFeelAccessibilitySettings.SetReduceCameraMotion(true, savePrefs: false);
            Assert.IsFalse(camCtrl.IsZoomOverridden, "모션 감소 활성 시 임시 자동 줌 오버라이드는 즉시 해제되어야 합니다.");
            Assert.AreEqual(3.8f, camCtrl.UserZoomSize, 0.001f);
            Assert.AreEqual(3.8f, mainCam.orthographicSize, 0.001f, "모션 감소 전환 시 _baseZoomSize가 아닌 _userZoomSize로 복귀해야 합니다.");
            Assert.AreEqual(3.8f, worldUiCam.orthographicSize, 0.001f);

            camCtrl.SetZoomMultiplier(1.5f, immediate: true);
            Assert.IsFalse(camCtrl.IsZoomOverridden, "모션 감소 활성 시 자동 줌 배율 요청은 억제되어야 합니다.");
            Assert.AreEqual(3.8f, mainCam.orthographicSize, 0.001f);

            Assert.IsTrue(input.ProcessCameraZoomScroll(-1f), "모션 감소 활성 시에도 유저 수동 마우스 휠 줌은 허용되어야 합니다.");
            Assert.AreEqual(4.4f, camCtrl.UserZoomSize, 0.001f);
            Assert.AreEqual(4.4f, mainCam.orthographicSize, 0.001f, "모션 감소 활성 시 수동 휠 줌은 보간 없이 즉시 적용되어야 합니다.");
            Assert.AreEqual(4.4f, worldUiCam.orthographicSize, 0.001f);

            // 3. OnDisable 시 임시 오버라이드 정리 및 유저 줌 유지
            GameFeelAccessibilitySettings.SetReduceCameraMotion(false, savePrefs: false);
            camCtrl.SetZoomOverride(8.5f, immediate: true);
            Assert.IsTrue(camCtrl.IsZoomOverridden);
            InvokePrivateMethod(camCtrl, "OnDisable");
            Assert.IsFalse(camCtrl.IsZoomOverridden);
            Assert.AreEqual(4.4f, camCtrl.UserZoomSize, 0.001f);
            Assert.AreEqual(4.4f, mainCam.orthographicSize, 0.001f);
            Assert.AreEqual(4.4f, worldUiCam.orthographicSize, 0.001f);
        }
        finally
        {
            UIDragInputGuard.ClearAll();
            GameFeelAccessibilitySettings.SetReduceCameraMotion(prevReduceMotion, savePrefs: false);
        }
    }

    [Test]
    public void CameraWheelZoom_SceneTransition_ResetsUserZoomAndOverrideToBaseZoom_AndRecapturesReplacedCamera()
    {
        var (mainCam, worldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 5f);
        PlayerInputController input = CreateTestInputController();
        CameraController camCtrl = CreateTestCameraController(mainCam);

        // 1. 은신처 등에서 유저가 휠 줌아웃(최대 7.5) 후 임시 오버라이드(9.2)를 적용한 상태에서 씬 전환(상주 카메라 유지)
        Assert.IsTrue(input.ProcessCameraZoomScroll(-5f)); // 5.0 + 3.0 -> max 7.5 클램핑
        camCtrl.SetZoomOverride(9.2f, immediate: true);
        Assert.AreEqual(7.5f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsTrue(camCtrl.IsZoomOverridden);
        Assert.AreEqual(9.2f, mainCam.orthographicSize, 0.001f);

        // 확정 스펙 D: 씬 전환 시 상주 카메라의 유저 줌(7.5)을 기본 줌으로 오캡처하지 않고 _baseZoomSize(5.0)로 모두 리셋
        camCtrl.ResetZoomForSceneTransition(recaptureBaseZoom: false, immediate: true);
        Assert.AreEqual(5f, camCtrl.BaseZoomSize, 0.001f);
        Assert.AreEqual(5f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(5f, camCtrl.TargetZoomSize, 0.001f);
        Assert.AreEqual(5f, mainCam.orthographicSize, 0.001f);
        Assert.AreEqual(5f, worldUiCam.orthographicSize, 0.001f);

        // 2. 새 씬에서 카메라 자체가 교체된 경우 새 카메라의 기본 줌을 재캡처하고 자식 카메라와 동기화
        var (newMainCam, newWorldUiCam) = CreateTestCameras(new Vector3(0f, 12f, -12f), Quaternion.Euler(45f, 0f, 0f), orthoSize: 7f);
        newWorldUiCam.orthographicSize = 5f;
        SetPrivateField(camCtrl, "mainCamera", newMainCam);

        camCtrl.ResetZoomForSceneTransition(recaptureBaseZoom: false, immediate: true);
        Assert.AreEqual(7f, camCtrl.BaseZoomSize, 0.001f);
        Assert.AreEqual(7f, camCtrl.UserZoomSize, 0.001f);
        Assert.IsFalse(camCtrl.IsZoomOverridden);
        Assert.AreEqual(7f, newMainCam.orthographicSize, 0.001f);
        Assert.AreEqual(7f, newWorldUiCam.orthographicSize, 0.001f);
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

    private static void SetPrivateAutoProperty(object target, string propName, object value)
    {
        FieldInfo backing = target.GetType().GetField($"<{propName}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(backing, $"{target.GetType().Name}.{propName} 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backing.SetValue(target, value);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{typeof(T).Name}.{fieldName} 정적 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        FieldInfo backing = typeof(T).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backing, $"{typeof(T).Name}.{propName} 정적 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backing.SetValue(null, value);
    }
}
