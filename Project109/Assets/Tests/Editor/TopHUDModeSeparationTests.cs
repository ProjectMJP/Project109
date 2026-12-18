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
    private readonly List<Object> _createdObjects = new List<Object>();
    private LuaManager _createdLuaManager;

    [SetUp]
    public void SetUp()
    {
        ResetStaticSingletons();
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

        ResetStaticSingletons();
    }

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private static void ResetStaticSingletons()
    {
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<HideoutManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<AssetCacheManager>("instance", null);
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
        Transform nodeReopenTransform = topHud.transform.Find("NodeReopenButton");
        Transform relicTransform = topHud.transform.Find("Relic");

        Assert.IsNotNull(goldTransform);
        Assert.IsNotNull(memorySharpTransform);
        Assert.IsNotNull(speedButtonTransform);
        Assert.IsNotNull(mapButtonTransform);
        Assert.IsNotNull(deckButtonTransform);
        Assert.IsNotNull(pauseButtonTransform);
        Assert.IsNotNull(nodeReopenTransform);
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
        GameObject nodeReopenGo = topHud.transform.Find("NodeReopenButton").gameObject;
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
}
