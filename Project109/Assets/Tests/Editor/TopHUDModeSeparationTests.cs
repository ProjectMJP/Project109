using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 은신처(HideoutScene)와 던전(DungeonScene) 전환 시 TopHUDPanel 표시 모드 분리 및 동기화 정합성을 검증하는 EditMode 테스트입니다.
/// </summary>
public class TopHUDModeSeparationTests
{
    private const int TestSaveSlot = 981;
    private readonly List<Object> _createdObjects = new List<Object>();
    private LuaManager _createdLuaManager;

    [SetUp]
    public void SetUp()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);
        EditorTestResetUtility.ResetTransientSingletons();
        LocalizationManager.Clear();
        LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        if (_createdLuaManager != null)
        {
            _createdLuaManager.Dispose();
            Object.DestroyImmediate(_createdLuaManager.gameObject);
            _createdLuaManager = null;
        }

        SaveSystem.DeleteSaveFile(TestSaveSlot);
        EditorTestResetUtility.ResetTransientSingletons();
        LocalizationManager.Clear();
        LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
    }

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backingField != null)
        {
            backingField.SetValue(null, value);
        }
    }

    private static void SetAutoProperty<T>(T target, string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        if (backingField != null)
        {
            backingField.SetValue(target, value);
        }
    }

    private static TField GetPrivateField<TField>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (TField)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private (UIManager uiManager, TopHUDPanel topHud) CreateUIManagerAndTopHUD()
    {
        GameObject uiManagerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        GameObject topHudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TopHUDPanel.prefab");
        Assert.IsNotNull(uiManagerPrefab, "UIManager.prefab을 찾을 수 없습니다.");
        Assert.IsNotNull(topHudPrefab, "TopHUDPanel.prefab을 찾을 수 없습니다.");

        GameObject cacheGo = Track(new GameObject("[TestAssetCacheManager]"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        SetStaticAutoProperty<AssetCacheManager>("instance", cache);
        SetPrivateField(cache, "uiDict", new Dictionary<string, GameObject>
        {
            { UIConstants.PANEL_TOP_HUD, topHudPrefab }
        });

        GameObject uiManagerGo = Track(Object.Instantiate(uiManagerPrefab));
        UIManager uiManager = uiManagerGo.GetComponent<UIManager>();
        InvokePrivateMethod(uiManager, "Awake");

        TopHUDPanel topHud = uiManager.OpenUI<TopHUDPanel>(UIConstants.PANEL_TOP_HUD, UILayerType.Top, true);
        Assert.IsNotNull(topHud, "TopHUDPanel을 생성하지 못했습니다.");
        InvokePrivateMethod(topHud, "Awake");
        InvokePrivateMethod(topHud, "OnEnable");

        return (uiManager, topHud);
    }

    [Test]
    public void TopHUDPanel_HideoutMode_HidesDungeonOnlyElements_ShowsHideoutElementsAndAlignsMemorySharp()
    {
        var (_, topHud) = CreateUIManagerAndTopHUD();

        Transform hudPanel = topHud.transform.Find("HUDPanel");
        Assert.IsNotNull(hudPanel, "TopHUDPanel 하위에 HUDPanel이 존재해야 합니다.");

        Transform goldTransform = hudPanel.Find("Gold");
        Transform memorySharpTransform = hudPanel.Find("MemorySharp");
        Transform speedButtonTransform = hudPanel.Find("SpeedToggleButton");
        Transform mapButtonTransform = hudPanel.Find("ExploreMapButton");
        Transform deckButtonTransform = hudPanel.Find("DeckCheckButton");
        Transform pauseButtonTransform = hudPanel.Find("PauseMenuButton");
        Transform nodeReopenTransform = topHud.transform.Find("BottomRightActionGroup/NodeReopenButton");
        Transform proceedNextTransform = topHud.transform.Find("BottomRightActionGroup/ProceedNextButton");
        Transform relicTransform = topHud.transform.Find("Relic");

        Assert.IsNotNull(goldTransform);
        Assert.IsNotNull(memorySharpTransform);
        Assert.IsNotNull(speedButtonTransform);
        Assert.IsNotNull(mapButtonTransform);
        Assert.IsNotNull(deckButtonTransform);
        Assert.IsNotNull(pauseButtonTransform);
        Assert.IsNotNull(nodeReopenTransform);
        Assert.IsNotNull(proceedNextTransform);
        Assert.IsNotNull(relicTransform);

        GameObject goldGroup = goldTransform.gameObject;
        GameObject memorySharpGroup = memorySharpTransform.gameObject;
        GameObject speedButtonGo = speedButtonTransform.gameObject;
        GameObject mapButtonGo = mapButtonTransform.gameObject;
        GameObject deckButtonGo = deckButtonTransform.gameObject;
        GameObject pauseButtonGo = pauseButtonTransform.gameObject;
        GameObject nodeReopenGo = nodeReopenTransform.gameObject;
        GameObject relicGo = relicTransform.gameObject;
        TextMeshProUGUI locationText = GetPrivateField<TextMeshProUGUI>(topHud, "locationFloorText");
        Button mapButton = GetPrivateField<Button>(topHud, "mapButton");

        Assert.IsNotNull(locationText);
        Assert.IsNotNull(mapButton);

        Vector2 expectedGoldAnchoredPos = ((RectTransform)goldGroup.transform).anchoredPosition;

        topHud.SetDisplayMode(TopHUDDisplayMode.Hideout);

        Assert.AreEqual(TopHUDDisplayMode.Hideout, topHud.CurrentDisplayMode);
        Assert.IsFalse(goldGroup.activeSelf, "은신처 모드에서는 골드 표시가 숨겨져야 합니다.");
        Assert.IsFalse(speedButtonGo.activeSelf, "은신처 모드에서는 배속 버튼이 숨겨져야 합니다.");
        Assert.IsFalse(mapButtonGo.activeSelf, "은신처 모드에서는 탐험 지도 버튼이 숨겨져야 합니다.");
        Assert.IsFalse(mapButton.interactable, "은신처 모드에서는 탐험 지도 버튼이 비활성화되어야 합니다.");
        Assert.IsFalse(nodeReopenGo.activeSelf, "은신처 모드에서는 노드 재입장/보상 확인 버튼이 숨겨져야 합니다.");
        Assert.IsFalse(proceedNextTransform.gameObject.activeSelf, "은신처 모드에서는 다음으로 진행 버튼이 숨겨져야 합니다.");

        Assert.IsTrue(memorySharpGroup.activeSelf, "은신처 모드에서는 기억의 조각이 표시되어야 합니다.");
        Assert.AreEqual(expectedGoldAnchoredPos, ((RectTransform)memorySharpGroup.transform).anchoredPosition,
            "은신처 모드에서 골드가 숨겨지면 기억의 조각이 좌측 골드 기준 위치로 정렬되어야 합니다.");
        Assert.AreEqual("은신처", locationText.text, "은신처 모드 중앙 위치명은 '은신처'여야 합니다.");
        Assert.IsTrue(relicGo.activeSelf, "은신처 모드에서는 유물 바가 표시되어야 합니다.");
        Assert.IsTrue(deckButtonGo.activeSelf, "은신처 모드에서는 덱 보기 버튼이 표시되어야 합니다.");
        Assert.IsTrue(pauseButtonGo.activeSelf, "은신처 모드에서는 메뉴 버튼이 표시되어야 합니다.");
    }

    [Test]
    public void TopHUDPanel_DungeonMode_ShowsAllElementsAndFloorText_RestoresMemorySharpPosition()
    {
        var (_, topHud) = CreateUIManagerAndTopHUD();

        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.currentMapName = "Temple";
        runManager.currentExploreMapFloor = 3;

        Transform hudPanel = topHud.transform.Find("HUDPanel");
        GameObject goldGroup = hudPanel.Find("Gold").gameObject;
        GameObject memorySharpGroup = hudPanel.Find("MemorySharp").gameObject;
        GameObject speedButtonGo = hudPanel.Find("SpeedToggleButton").gameObject;
        GameObject mapButtonGo = hudPanel.Find("ExploreMapButton").gameObject;
        GameObject deckButtonGo = hudPanel.Find("DeckCheckButton").gameObject;
        GameObject pauseButtonGo = hudPanel.Find("PauseMenuButton").gameObject;
        GameObject relicGo = topHud.transform.Find("Relic").gameObject;
        TextMeshProUGUI locationText = GetPrivateField<TextMeshProUGUI>(topHud, "locationFloorText");
        Button mapButton = GetPrivateField<Button>(topHud, "mapButton");

        Vector2 goldPos = ((RectTransform)goldGroup.transform).anchoredPosition;
        Vector2 dungeonMemorySharpPos = GetPrivateField<Vector2>(topHud, "_memorySharpDungeonAnchoredPos");
        Assert.AreNotEqual(goldPos, dungeonMemorySharpPos);

        // 은신처 모드로 전환 후 다시 던전 모드로 전환
        topHud.SetDisplayMode(TopHUDDisplayMode.Hideout);
        topHud.SetDisplayMode(TopHUDDisplayMode.Dungeon);

        Assert.AreEqual(TopHUDDisplayMode.Dungeon, topHud.CurrentDisplayMode);
        Assert.IsTrue(goldGroup.activeSelf, "던전 모드에서는 골드 표시가 활성화되어야 합니다.");
        Assert.IsTrue(memorySharpGroup.activeSelf, "던전 모드에서는 기억의 조각이 표시되어야 합니다.");
        Assert.AreEqual(dungeonMemorySharpPos, ((RectTransform)memorySharpGroup.transform).anchoredPosition,
            "던전 모드에서는 기억의 조각 위치가 원래 던전 위치로 복원되어야 합니다.");
        Assert.IsTrue(speedButtonGo.activeSelf, "던전 모드에서는 배속 버튼이 활성화되어야 합니다.");
        Assert.IsTrue(mapButtonGo.activeSelf, "던전 모드에서는 탐험 지도 버튼이 활성화되어야 합니다.");
        Assert.IsTrue(mapButton.interactable, "던전 모드에서는 탐험 지도 버튼이 클릭 가능해야 합니다.");
        Assert.IsTrue(deckButtonGo.activeSelf);
        Assert.IsTrue(pauseButtonGo.activeSelf);
        Assert.IsTrue(relicGo.activeSelf);
        Assert.AreEqual("사원 (Temple) - 4F", locationText.text);
    }

    [Test]
    public void TopHUDPanel_RoundTrip_DungeonToHideoutToNewRun_ClearsStaleFloorAndButtonsAndRestoresOnReentry()
    {
        var (_, topHud) = CreateUIManagerAndTopHUD();

        GameObject gsmGo = Track(new GameObject("[TestGameSceneManager]"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");
        SetAutoProperty(gsm, "currentSaveSlot", TestSaveSlot);
        SetAutoProperty(gsm, "topHUDPanel", topHud);

        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.currentMapName = "Temple";
        runManager.currentExploreMapFloor = 4;
        runManager.AddSingleRewardToSession(GameItem.Types.RewardType.Gold, string.Empty, 30);

        Transform hudPanel = topHud.transform.Find("HUDPanel");
        GameObject goldGroup = hudPanel.Find("Gold").gameObject;
        GameObject speedButtonGo = hudPanel.Find("SpeedToggleButton").gameObject;
        GameObject mapButtonGo = hudPanel.Find("ExploreMapButton").gameObject;
        GameObject nodeReopenGo = topHud.transform.Find("BottomRightActionGroup/NodeReopenButton").gameObject;
        TextMeshProUGUI locationText = GetPrivateField<TextMeshProUGUI>(topHud, "locationFloorText");

        // 1. 던전 5층 상태 진입 (최초 보상 화면 닫기 전에는 재확인 버튼 미노출, 닫은 뒤에만 노출)
        gsm.SetInDungeonState(true);
        Assert.AreEqual(TopHUDDisplayMode.Dungeon, topHud.CurrentDisplayMode);
        Assert.AreEqual("사원 (Temple) - 5F", locationText.text);
        Assert.IsTrue(goldGroup.activeSelf);
        Assert.IsTrue(speedButtonGo.activeSelf);
        Assert.IsTrue(mapButtonGo.activeSelf);
        Assert.IsFalse(nodeReopenGo.activeSelf, "보상 화면을 한 번 닫기 전에는 '보상 확인' 버튼이 노출되면 안 됩니다.");

        runManager.NotifyPendingRewardUIClosed();
        Assert.IsTrue(nodeReopenGo.activeSelf);

        // 2. 은신처 복귀(공통 런 초기화) -> 이전 던전 층수 및 던전 전용 버튼이 즉시 제거되어야 함
        gsm.FinalizeRunToHideoutState(saveImmediately: false);
        Assert.IsFalse(gsm.isInDungeon);
        Assert.AreEqual(TopHUDDisplayMode.Hideout, topHud.CurrentDisplayMode);
        Assert.AreEqual("은신처", locationText.text);
        Assert.IsFalse(goldGroup.activeSelf);
        Assert.IsFalse(speedButtonGo.activeSelf);
        Assert.IsFalse(mapButtonGo.activeSelf);
        Assert.IsFalse(nodeReopenGo.activeSelf);

        // 3. 재출격(던전 입장 + 신규 런 준비) -> 던전 HUD 1층으로 정상 복원
        gsm.SetInDungeonState(true);
        runManager.PrepareNewRun(15);
        Assert.AreEqual(TopHUDDisplayMode.Dungeon, topHud.CurrentDisplayMode);
        Assert.AreEqual("사원 (Temple) - 1F", locationText.text);
        Assert.IsTrue(goldGroup.activeSelf);
        Assert.IsTrue(speedButtonGo.activeSelf);
        Assert.IsTrue(mapButtonGo.activeSelf);
    }

    [Test]
    public void HideoutManagerAndRunManager_SyncTopHUDMode_ViaUIManagerFallback()
    {
        var (_, topHud) = CreateUIManagerAndTopHUD();

        // 1. RunManager.Start() 경계 -> GameSceneManager 부재 시에도 UIManager 경유 Dungeon 모드 동기화
        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.currentMapName = "Temple";
        runManager.currentExploreMapFloor = 1;
        InvokePrivateMethod(runManager, "Start");

        Assert.AreEqual(TopHUDDisplayMode.Dungeon, topHud.CurrentDisplayMode);
        Assert.AreEqual("사원 (Temple) - 2F", GetPrivateField<TextMeshProUGUI>(topHud, "locationFloorText").text);

        // 2. HideoutManager.Start() 경계 -> UIManager 경유 Hideout 모드 동기화
        Object.DestroyImmediate(runGo);
        SetStaticAutoProperty<RunManager>("instance", null);

        GameObject hideoutGo = Track(new GameObject("[TestHideoutManager]"));
        HideoutManager hideoutManager = hideoutGo.AddComponent<HideoutManager>();
        InvokePrivateMethod(hideoutManager, "Awake");
        InvokePrivateMethod(hideoutManager, "Start");

        Assert.AreEqual(TopHUDDisplayMode.Hideout, topHud.CurrentDisplayMode);
        Assert.AreEqual("은신처", GetPrivateField<TextMeshProUGUI>(topHud, "locationFloorText").text);
    }

    [Test]
    public void TopHUDPanel_BottomRightActionGroup_VerticalLayoutStacksWithoutOverlap_AndSwaps1To1WithExploreMapCloseButton()
    {
        var (uiManager, topHud) = CreateUIManagerAndTopHUD();

        // TopHUDPanel.prefab 우하단 VerticalLayoutGroup 규격 검증
        RectTransform groupRect = topHud.transform.Find("BottomRightActionGroup") as RectTransform;
        Assert.IsNotNull(groupRect, "TopHUDPanel 하위에 BottomRightActionGroup이 있어야 합니다.");
        Assert.AreEqual(new Vector2(1f, 0f), groupRect.anchorMin);
        Assert.AreEqual(new Vector2(1f, 0f), groupRect.anchorMax);
        Assert.AreEqual(new Vector2(1f, 0f), groupRect.pivot);
        Assert.AreEqual(-36f, groupRect.anchoredPosition.x, 0.01f);
        Assert.AreEqual(28f, groupRect.anchoredPosition.y, 0.01f);

        VerticalLayoutGroup vlg = groupRect.GetComponent<VerticalLayoutGroup>();
        Assert.IsNotNull(vlg);
        Assert.AreEqual(TextAnchor.LowerRight, vlg.childAlignment);
        Assert.IsTrue(Mathf.Approximately(vlg.spacing, 8f) || Mathf.Approximately(vlg.spacing, 16f),
            $"우하단 세로 적층 간격은 8px 또는 16px이어야 합니다. (현재: {vlg.spacing})");

        Button proceedBtn = GetPrivateField<Button>(topHud, "proceedNextButton");
        Button reopenBtn = GetPrivateField<Button>(topHud, "nodeReopenButton");
        Assert.IsNotNull(proceedBtn);
        Assert.IsNotNull(reopenBtn);
        Assert.AreSame(groupRect, proceedBtn.transform.parent);
        Assert.AreSame(groupRect, reopenBtn.transform.parent);
        Assert.Less(proceedBtn.transform.GetSiblingIndex(), reopenBtn.transform.GetSiblingIndex(),
            "ProceedNextButton(상단)이 NodeReopenButton(하단)보다 앞 sibling이어야 합니다.");

        RectTransform topLayerRect = uiManager.GetLayerContainer(UILayerType.Top);
        RectTransform popupLayerRect = uiManager.GetLayerContainer(UILayerType.Popup);
        topLayerRect.sizeDelta = new Vector2(1920f, 1080f);
        popupLayerRect.sizeDelta = new Vector2(1920f, 1080f);

        // 1. 양쪽 버튼 모두 활성 시: 비겹침 세로 적층 확인 (ProceedNextButton이 NodeReopenButton 위쪽)
        proceedBtn.gameObject.SetActive(true);
        reopenBtn.gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(groupRect);

        RectTransform proceedRect = proceedBtn.GetComponent<RectTransform>();
        RectTransform reopenRect = reopenBtn.GetComponent<RectTransform>();
        Vector3[] proceedCorners = new Vector3[4];
        Vector3[] reopenCorners = new Vector3[4];
        proceedRect.GetWorldCorners(proceedCorners);
        reopenRect.GetWorldCorners(reopenCorners);

        Vector2 stackedProceedMin = (Vector2)topLayerRect.InverseTransformPoint(proceedCorners[0]);
        Vector2 stackedReopenMax = (Vector2)topLayerRect.InverseTransformPoint(reopenCorners[2]);

        // bottom of proceed == top of reopen + spacing (zero overlap in canvas local coordinates)
        Assert.AreEqual(stackedReopenMax.y + vlg.spacing, stackedProceedMin.y, 0.5f,
            "두 버튼이 겹치지 않고 지정 간격만큼 세로 적층되어야 합니다.");
        Assert.AreEqual(220f, proceedRect.rect.width, 0.1f);
        Assert.AreEqual(64f, proceedRect.rect.height, 0.1f);
        Assert.AreEqual(220f, reopenRect.rect.width, 0.1f);
        Assert.AreEqual(64f, reopenRect.rect.height, 0.1f);

        // 2. 하단 NodeReopenButton 숨김 시: ProceedNextButton이 자동으로 (-36, 28) 자리로 내려와
        //    ExploreMap.prefab CloseUI Button과 1:1 대칭 스왑 위치에 정렬되는지 확인
        reopenBtn.gameObject.SetActive(false);
        LayoutRebuilder.ForceRebuildLayoutImmediate(groupRect);
        proceedRect.GetWorldCorners(proceedCorners);

        GameObject exploreMapPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/NPC/Map/ExploreMap.prefab");
        Assert.IsNotNull(exploreMapPrefab);
        GameObject exploreMapGo = Track(Object.Instantiate(exploreMapPrefab, popupLayerRect, false));
        ExploreMapUI exploreMapUI = exploreMapGo.GetComponent<ExploreMapUI>();
        Button closeBtn = GetPrivateField<Button>(exploreMapUI, "closeButton");
        Assert.IsNotNull(closeBtn);
        RectTransform closeRect = closeBtn.GetComponent<RectTransform>();
        LayoutRebuilder.ForceRebuildLayoutImmediate(exploreMapGo.GetComponent<RectTransform>());

        Vector3[] closeCorners = new Vector3[4];
        closeRect.GetWorldCorners(closeCorners);

        // 두 루트(TopSafeArea / PopupSafeArea) 기준 상대 좌표(오프셋)가 1:1 동일해야 함
        Vector2 proceedMinLocal = (Vector2)topLayerRect.InverseTransformPoint(proceedCorners[0]);
        Vector2 proceedMaxLocal = (Vector2)topLayerRect.InverseTransformPoint(proceedCorners[2]);
        Vector2 closeMinLocal = (Vector2)popupLayerRect.InverseTransformPoint(closeCorners[0]);
        Vector2 closeMaxLocal = (Vector2)popupLayerRect.InverseTransformPoint(closeCorners[2]);

        Assert.AreEqual(closeMinLocal.x, proceedMinLocal.x, 0.5f, "ProceedNextButton과 ExploreMap CloseUI Button의 좌측 좌표가 1:1 일치해야 합니다.");
        Assert.AreEqual(closeMinLocal.y, proceedMinLocal.y, 0.5f, "ProceedNextButton과 ExploreMap CloseUI Button의 하단 좌표가 1:1 일치해야 합니다.");
        Assert.AreEqual(closeMaxLocal.x, proceedMaxLocal.x, 0.5f, "ProceedNextButton과 ExploreMap CloseUI Button의 우측 좌표가 1:1 일치해야 합니다.");
        Assert.AreEqual(closeMaxLocal.y, proceedMaxLocal.y, 0.5f, "ProceedNextButton과 ExploreMap CloseUI Button의 상단 좌표가 1:1 일치해야 합니다.");
    }

    [Test]
    public void ProceedNextButton_AllNodeTypesCompletionHooks_BattleStoreRestoreChestForgeEvent()
    {
        var (uiManager, topHud) = CreateUIManagerAndTopHUD();
        RegisterExtraPrefabsInAssetCache();

        GameObject gsmGo = Track(new GameObject("[TestGameSceneManager]"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");
        SetAutoProperty(gsm, "currentSaveSlot", TestSaveSlot);
        SetAutoProperty(gsm, "topHUDPanel", topHud);

        GameObject playerCharGo = Track(new GameObject("[TestPlayerCharacter]"));
        Character playerChar = playerCharGo.AddComponent<Character>();
        InvokePrivateMethod(playerChar, "Awake");
        playerChar.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 20f, moveStaminaCost = 4 });
        playerChar.curHealth = 60f;
        gsm.player = new Player(playerChar);
        gsm.SetInDungeonState(true);

        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        topHud.SetDisplayMode(TopHUDDisplayMode.Dungeon);

        Button proceedBtn = GetPrivateField<Button>(topHud, "proceedNextButton");
        Button reopenBtn = GetPrivateField<Button>(topHud, "nodeReopenButton");
        TMP_Text proceedText = GetPrivateField<TMP_Text>(topHud, "proceedNextButtonText");
        TMP_Text reopenText = GetPrivateField<TMP_Text>(topHud, "nodeReopenButtonText");

        // 1. 전투 노드: 진행 중 미노출 -> 승리 후 미수령 보상 창 닫으면 '다음으로 진행' + '보상 확인(N)' 병존 노출
        ExploreNode battleNode = new ExploreNode(1, 0) { encounterData = new EncounterData { encountType = EncountType.Battle } };
        runManager.currentExploreNode = battleNode;
        runManager.currentStage.currentMapState = MapState.Battle;
        runManager.NotifyNodeContextChanged();
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "전투 진행 중에는 '다음으로 진행'이 숨겨져야 합니다.");

        InvokePrivateMethod(runManager, "HandleBattleWon");
        RewardListUIHandler rewardPanel = uiManager.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        Assert.IsNotNull(rewardPanel);
        Assert.IsTrue(rewardPanel.gameObject.activeSelf);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "보상 패널이 열려 있는 동안에는 '다음으로 진행'이 숨겨져야 합니다.");

        rewardPanel.Close();
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "전투 승리 후 보상 창을 닫으면 미수령 보상이 남아 있어도 '다음으로 진행'이 노출되어야 합니다.");
        Assert.IsTrue(reopenBtn.gameObject.activeSelf, "미수령 보상이 남아 있으면 '보상 확인(N)'도 함께 노출되어야 합니다.");
        Assert.AreEqual("다음으로 진행", proceedText.text);
        Assert.IsTrue(reopenText.text.StartsWith("보상 확인("));

        runManager.ClearPendingRewards();
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "모든 보상 수령 후에도 '다음으로 진행'은 유지되어야 합니다.");
        Assert.IsFalse(reopenBtn.gameObject.activeSelf);

        // 2. 상점 노드: 최초 입장 전(창 닫기 전) 미노출 기본값 -> 상점 열림 중 미노출 -> 상점 닫기 후 '다음으로 진행' + '재입장' 병존
        runManager.ResetRunProgress();
        ExploreNode storeNode = new ExploreNode(2, 0) { encounterData = new EncounterData { encountType = EncountType.Store } };
        runManager.currentExploreNode = storeNode;
        GameObject shopNpcGo = Track(new GameObject("[TestShopNPC]"));
        ShopNPC shopNpc = shopNpcGo.AddComponent<ShopNPC>();
        runManager.SetActiveNodeShop(shopNpc);
        Assert.IsFalse(runManager.CanProceedToNextNode, "상점 최초 입장 전(창 닫기 전)에는 기본값으로 미노출이어야 합니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        shopNpc.OpenShopDirectly();
        ShopPanel shopPanel = uiManager.GetUI<ShopPanel>(UIConstants.PANEL_SHOP_NPC);
        Assert.IsNotNull(shopPanel);
        Assert.IsTrue(shopPanel.IsPanelOpen);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "상점 모달 열림 중에는 '다음으로 진행'이 숨겨져야 합니다.");
        Assert.IsFalse(reopenBtn.gameObject.activeSelf, "상점 모달 열림 중에는 '재입장'이 숨겨져야 합니다.");

        shopPanel.Close();
        Assert.IsTrue(storeNode.isCleared, "상점 창을 닫으면 상점 노드가 완료 처리되어야 합니다.");
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "상점 창 닫기 이후 '다음으로 진행'이 노출되어야 합니다.");
        Assert.IsTrue(reopenBtn.gameObject.activeSelf, "상점 창 닫기 이후 '재입장'이 함께 노출되어야 합니다.");
        Assert.AreEqual("재입장", reopenText.text);

        // 3. 회복/망각의 샘 노드: ExecuteRestoreHeal 완료 시 즉시 노출
        runManager.ResetRunProgress();
        ExploreNode restoreNode = new ExploreNode(3, 0) { encounterData = new EncounterData { encountType = EncountType.Restore } };
        runManager.currentExploreNode = restoreNode;
        runManager.NotifyNodeContextChanged();
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        Assert.IsTrue(runManager.ExecuteRestoreHeal(0.3f));
        Assert.IsTrue(restoreNode.isCleared);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "회복/망각의 샘 완료 시 '다음으로 진행'이 즉시 노출되어야 합니다.");

        // 4. 보물상자 노드: RewardChest.OpenChestDirectly -> 보상창 닫기 후 '다음으로 진행' + '보상 확인(N)'
        runManager.ResetRunProgress();
        ExploreNode chestNode = new ExploreNode(4, 0) { encounterData = new EncounterData { encountType = EncountType.SecretBox } };
        runManager.currentExploreNode = chestNode;
        runManager.NotifyNodeContextChanged();
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        GameObject chestGo = Track(new GameObject("[TestRewardChest]"));
        RewardChest chest = chestGo.AddComponent<RewardChest>();
        chest.OpenChestDirectly();
        Assert.IsTrue(chestNode.isCleared);
        RewardListUIHandler chestRewardPanel = uiManager.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        Assert.IsNotNull(chestRewardPanel);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "보물상자 보상 패널 열림 중에는 숨겨져야 합니다.");

        chestRewardPanel.Close();
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "보물상자 보상 창 닫기 후 '다음으로 진행'이 노출되어야 합니다.");
        Assert.IsTrue(reopenBtn.gameObject.activeSelf);

        // 5. 대장간/제단 및 이벤트 대화 종료 (선택지 완료 및 '떠난다/지나간다' 종료 모두 포함)
        runManager.ResetRunProgress();
        ExploreNode forgeNode = new ExploreNode(5, 0) { encounterData = new EncounterData { encountType = EncountType.Forge } };
        runManager.currentExploreNode = forgeNode;
        runManager.NotifyNodeContextChanged();
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        GameObject dmGo = Track(new GameObject("[TestDialogueManager]"));
        DialogueManager dm = dmGo.AddComponent<DialogueManager>();
        InvokePrivateMethod(dm, "Awake");

        DialogueData simpleDialogue = new DialogueData
        {
            dialogueID = "Test_Forge_Pass_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode { nodeID = "START", speakerName = "대장간", lines = new List<string> { "불꽃이 타오릅니다." } }
            }
        };

        dm.StartDialogue(simpleDialogue);
        Assert.IsTrue(dm.IsDialogueActive);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "대화 진행 중에는 '다음으로 진행'이 숨겨져야 합니다.");

        dm.EndDialogue();
        Assert.IsFalse(dm.IsDialogueActive);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "비전투 노드 이벤트/대장간 대화 종료 시 '다음으로 진행'이 노출되어야 합니다.");

        // 6. 상점 대화 경유 OpenShop 핸드오프 시 창 닫기 전 오활성화 차단 검증
        runManager.ResetRunProgress();
        ExploreNode storeDialogueNode = new ExploreNode(6, 0) { encounterData = new EncounterData { encountType = EncountType.Store } };
        runManager.currentExploreNode = storeDialogueNode;
        runManager.SetActiveNodeShop(shopNpc);
        dm.StartDialogue(simpleDialogue, shopNpc);
        dm.OpenShop();
        Assert.IsFalse(dm.IsDialogueActive);
        Assert.IsFalse(storeDialogueNode.isCleared, "상점 대화에서 OpenShop 핸드오프 직후에는 아직 상점 완료가 아니어야 합니다.");
        Assert.IsFalse(runManager.CanProceedToNextNode, "상점 창을 닫기 전에는 '다음으로 진행'이 활성화되면 안 됩니다.");
        ShopPanel handedOffShop = uiManager.GetUI<ShopPanel>(UIConstants.PANEL_SHOP_NPC);
        if (handedOffShop != null && handedOffShop.gameObject.activeSelf)
        {
            handedOffShop.Close();
        }
        Assert.IsTrue(storeDialogueNode.isCleared);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf);

        // 7. 대화 중 전투 진입(MapState.Battle) 후 EndDialogue 호출 시 오활성화 차단 검증
        runManager.ResetRunProgress();
        ExploreNode eventBattleNode = new ExploreNode(7, 0) { encounterData = new EncounterData { encountType = EncountType.Secret } };
        runManager.currentExploreNode = eventBattleNode;
        dm.StartDialogue(simpleDialogue);
        runManager.currentStage.currentMapState = MapState.Battle;
        dm.EndDialogue();
        Assert.IsFalse(runManager.CanProceedToNextNode, "대화에서 전투가 시작된 직후에는 '다음으로 진행'이 활성화되면 안 됩니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);
    }

    [Test]
    public void ProceedNextButton_AndShopReopen_BlockedByModalsDialogueBattleBossClear_AndSwapsWithExploreMap()
    {
        var (uiManager, topHud) = CreateUIManagerAndTopHUD();
        RegisterExtraPrefabsInAssetCache();

        GameObject gsmGo = Track(new GameObject("[TestGameSceneManager]"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");
        SetAutoProperty(gsm, "currentSaveSlot", TestSaveSlot);
        SetAutoProperty(gsm, "topHUDPanel", topHud);
        gsm.SetInDungeonState(true);

        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.exploreMapManager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: false, runSeedOverride: 18101);
        runManager.currentExploreNode = runManager.exploreMapManager.MapData.floors[0].nodes[0];
        topHud.SetDisplayMode(TopHUDDisplayMode.Dungeon);

        Button proceedBtn = GetPrivateField<Button>(topHud, "proceedNextButton");
        Button reopenBtn = GetPrivateField<Button>(topHud, "nodeReopenButton");

        // 1. 상점 재입장 버튼 + 다음으로 진행 활성 상태에서 대화 시작 -> 양쪽 모두 숨김(!isDialogueActive 가드 검증)
        GameObject shopNpcGo = Track(new GameObject("[TestShopNpcDialogueGuard]"));
        ShopNPC shopNpc = shopNpcGo.AddComponent<ShopNPC>();
        runManager.SetActiveNodeShop(shopNpc);
        runManager.MarkCurrentNodeCompleted(saveIfInDungeon: false, notify: true);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf);
        Assert.IsTrue(reopenBtn.gameObject.activeSelf);

        GameObject dmGo = Track(new GameObject("[TestDialogueManagerGuard]"));
        DialogueManager dm = dmGo.AddComponent<DialogueManager>();
        InvokePrivateMethod(dm, "Awake");
        dm.StartDialogue(new DialogueData
        {
            dialogueID = "Guard_Check",
            startNodeID = "START",
            nodes = new List<DialogueNode> { new DialogueNode { nodeID = "START", speakerName = "상인", lines = new List<string> { "어서 오세요." } } }
        });
        Assert.IsFalse(reopenBtn.gameObject.activeSelf, "대화 중에는 상점 '재입장' 버튼도 !isDialogueActive 가드로 숨겨져야 합니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "대화 중에는 '다음으로 진행' 버튼이 숨겨져야 합니다.");
        dm.EndDialogue();
        Assert.IsTrue(reopenBtn.gameObject.activeSelf);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf);

        // 2. 일시정지 모달(PauseMenuPanel) 열림 시 오노출 차단 -> 닫으면 복원
        uiManager.OpenPauseMenu();
        PauseMenuPanel pausePanel = uiManager.GetUI<PauseMenuPanel>(UIConstants.PANEL_PAUSE_MENU);
        Assert.IsNotNull(pausePanel);
        Assert.IsTrue(pausePanel.gameObject.activeSelf);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "일시정지 메뉴 열림 중에는 '다음으로 진행'이 숨겨져야 합니다.");
        Assert.IsFalse(reopenBtn.gameObject.activeSelf);
        pausePanel.Close();
        Assert.IsTrue(proceedBtn.gameObject.activeSelf);

        // 3. '다음으로 진행' 클릭 -> ExploreMapUI 오픈 & 대칭 스왑(버튼 숨김) -> 맵 닫기 시 버튼 복원
        proceedBtn.onClick.Invoke();
        ExploreMapUI exploreMapUI = uiManager.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP);
        Assert.IsNotNull(exploreMapUI);
        Assert.IsTrue(exploreMapUI.gameObject.activeSelf);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "ExploreMapUI 열림 중에는 '다음으로 진행'이 닫기 버튼과 대칭 스왑되어 숨겨져야 합니다.");

        Button mapCloseBtn = GetPrivateField<Button>(exploreMapUI, "closeButton");
        mapCloseBtn.onClick.Invoke();
        Assert.IsFalse(exploreMapUI.gameObject.activeSelf);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "ExploreMapUI 닫기 후 '다음으로 진행'이 즉시 복원되어야 합니다.");

        // 4. 보스 노드 클리어 / 은신처 귀환 시 오노출 차단
        ExploreNode bossNode = runManager.exploreMapManager.MapData.floors[14].nodes[0];
        Assert.AreEqual(EncountType.Boss, bossNode.encounterData.encountType);
        runManager.currentExploreNode = bossNode;
        runManager.MarkCurrentNodeCompleted(saveIfInDungeon: false, notify: true);
        Assert.IsFalse(runManager.CanProceedToNextNode, "보스 노드 클리어 이후에는 '다음으로 진행'이 비활성화되어야 합니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "보스 노드 클리어 시 '다음으로 진행'이 노출되면 안 됩니다.");

        gsm.FinalizeRunToHideoutState(saveImmediately: false);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);
    }

    [Test]
    public void ProceedNextButton_MoveToNodeResetsState_AndSaveLoadReevaluatesCorrectly()
    {
        var (uiManager, topHud) = CreateUIManagerAndTopHUD();
        RegisterExtraPrefabsInAssetCache();

        GameObject gsmGo = Track(new GameObject("[TestGameSceneManager]"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");
        SetAutoProperty(gsm, "currentSaveSlot", TestSaveSlot);
        SetAutoProperty(gsm, "topHUDPanel", topHud);

        GameObject playerCharGo = Track(new GameObject("[TestPlayerCharacter]"));
        Character playerChar = playerCharGo.AddComponent<Character>();
        InvokePrivateMethod(playerChar, "Awake");
        playerChar.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 20f, moveStaminaCost = 4 });
        gsm.player = new Player(playerChar);
        gsm.SetInDungeonState(true);

        GameObject runGo = Track(new GameObject("[TestRunManager]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.exploreMapManager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: false, runSeedOverride: 18102);
        runManager.currentExploreNode = runManager.exploreMapManager.MapData.floors[0].nodes[0];
        runManager.currentExploreMapFloor = 0;
        topHud.SetDisplayMode(TopHUDDisplayMode.Dungeon);

        Button proceedBtn = GetPrivateField<Button>(topHud, "proceedNextButton");

        // 1. 완료 -> 저장 -> 초기화 -> 세이브 복원 시 CanProceedToNextNode 및 버튼 노출 복구
        runManager.MarkCurrentNodeCompleted(saveIfInDungeon: false, notify: true);
        Assert.IsTrue(proceedBtn.gameObject.activeSelf);
        Assert.IsTrue(SaveSystem.TrySaveGame(runManager, TestSaveSlot, out string saveError), saveError);

        runManager.ResetRunProgress();
        Assert.IsFalse(runManager.CanProceedToNextNode);
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        SaveSystem.RestoreRunData(loaded, runManager);
        Assert.IsTrue(runManager.currentExploreNode.isCleared);
        Assert.IsTrue(runManager.CanProceedToNextNode, "완료된 노드의 세이브 복원 시 진행 가능 상태가 재평가되어 true여야 합니다.");
        Assert.IsTrue(proceedBtn.gameObject.activeSelf, "완료된 노드 세이브 복귀 시 '다음으로 진행' 버튼이 노출되어야 합니다.");

        // 2. MoveToNode로 미완료 다음 노드 이동 시 상태 초기화 및 버튼 숨김
        //    (StageManager는 씬 GameMap/MapDataSO 없이도 MoveToNode 상태 초기화를 순수 검증하도록 분리)
        runManager.currentStage = null;
        ExploreNode nextNode = runManager.exploreMapManager.MapData.floors[1].nodes[0];
        nextNode.isCleared = false;
        GameObject nextNodeGo = Track(new GameObject("NextNodeUI", typeof(Image)));
        ExploreNodeUI nextNodeUI = nextNodeGo.AddComponent<ExploreNodeUI>();
        nextNodeUI.InitExploreNodeUI(nextNode);

        runManager.MoveToNode(nextNodeUI);
        Assert.AreSame(nextNode, runManager.currentExploreNode);
        Assert.IsFalse(runManager.CanProceedToNextNode, "다음 미완료 노드로 이동하면 진행 가능 상태가 초기화되어야 합니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf, "다음 미완료 노드로 이동하면 '다음으로 진행' 버튼이 숨겨져야 합니다.");

        // 3. 미완료 노드 저장 후 복원 시에는 오노출 없이 false 유지
        Assert.IsTrue(SaveSystem.TrySaveGame(runManager, TestSaveSlot, out string unclearedSaveErr), unclearedSaveErr);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loadedUncleared, forceReload: true));
        SaveSystem.RestoreRunData(loadedUncleared, runManager);
        Assert.IsFalse(runManager.CanProceedToNextNode, "미완료 노드 세이브 복원 시 진행 가능 상태는 false여야 합니다.");
        Assert.IsFalse(proceedBtn.gameObject.activeSelf);

        // 4. 상점 노드: 닫기 전 저장·복원(false) vs 닫기 후 저장·복원(true) 정합성 검증
        ExploreNode storeNode = runManager.exploreMapManager.MapData.floors[2].nodes[0];
        storeNode.encounterData.encountType = EncountType.Store;
        storeNode.isCleared = false;
        runManager.currentExploreNode = storeNode;
        runManager.ReevaluateCurrentNodeProceedState(notify: true);
        Assert.IsFalse(runManager.CanProceedToNextNode);
        Assert.IsTrue(SaveSystem.TrySaveGame(runManager, TestSaveSlot, out string storeBeforeErr), storeBeforeErr);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loadedStoreBefore, forceReload: true));
        SaveSystem.RestoreRunData(loadedStoreBefore, runManager);
        Assert.IsFalse(runManager.CanProceedToNextNode, "상점 닫기 전 세이브 복원 시 '다음으로 진행'은 false여야 합니다.");

        GameObject storeNpcGo = Track(new GameObject("[TestStoreSaveNpc]"));
        ShopNPC storeNpc = storeNpcGo.AddComponent<ShopNPC>();
        runManager.SetActiveNodeShop(storeNpc);
        runManager.NotifyCurrentNodeShopClosed();
        Assert.IsTrue(runManager.currentExploreNode.isCleared);
        Assert.IsTrue(runManager.CanProceedToNextNode);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loadedStoreAfter, forceReload: true));
        runManager.ResetRunProgress();
        SaveSystem.RestoreRunData(loadedStoreAfter, runManager);
        Assert.IsTrue(runManager.currentExploreNode.isCleared);
        Assert.IsTrue(runManager.CanProceedToNextNode, "상점 닫기 후 저장된 세이브 복원 시 '다음으로 진행'이 true로 복원되어야 합니다.");
    }

    [Test]
    public void ProceedNextButton_UsesLocalizationManagerGetOrDefault()
    {
        var (_, topHud) = CreateUIManagerAndTopHUD();

        GameObject runGo = Track(new GameObject("[TestRunManagerLoc]"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");
        runManager.currentExploreNode = new ExploreNode(1, 0) { isCleared = true, encounterData = new EncounterData { encountType = EncountType.Restore } };
        topHud.SetDisplayMode(TopHUDDisplayMode.Dungeon);

        TMP_Text proceedText = GetPrivateField<TMP_Text>(topHud, "proceedNextButtonText");
        Assert.IsNotNull(proceedText);

        // 1. 번역 테이블 미로드 시 기본값 폴백
        Assert.AreEqual("다음으로 진행", proceedText.text);

        // 2. Core Localization 로드 후 한국어/영어 전환 반영 확인
        string coreModDir = System.IO.Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
        LocalizationManager.LoadFromModDirectory(coreModDir);
        LocalizationManager.CurrentLanguage = "ko";
        Assert.AreEqual("다음으로 진행", proceedText.text);

        LocalizationManager.CurrentLanguage = "en";
        Assert.AreEqual("Proceed", proceedText.text);
    }

    private static void RegisterExtraPrefabsInAssetCache()
    {
        if (AssetCacheManager.instance == null) return;
        Dictionary<string, GameObject> uiDict = GetPrivateField<Dictionary<string, GameObject>>(AssetCacheManager.instance, "uiDict");

        void TryAdd(string key, string assetPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab != null)
            {
                uiDict[key] = prefab;
            }
        }

        TryAdd(UIConstants.PANEL_EXPLORE_MAP, "Assets/Prefab/UI/NPC/Map/ExploreMap.prefab");
        TryAdd(UIConstants.PANEL_REWARD_LIST, "Assets/Prefab/UI/Reward/RewardListCanvas.prefab");
        TryAdd(UIConstants.PANEL_SHOP_NPC, "Assets/Prefab/UI/NPC/ShopUI/ShopNPCUI.prefab");
        TryAdd(UIConstants.PANEL_PAUSE_MENU, "Assets/Prefab/UI/PauseMenuPanel.prefab");
        TryAdd(UIConstants.PANEL_DIALOGUE, SetupDialogueUIPrefab.DialoguePrefabPath);
    }
}
