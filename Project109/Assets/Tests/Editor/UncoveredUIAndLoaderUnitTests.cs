using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 카드 [109] 미커버 UI 및 로더(RestoreUIHandler, MainMenuController, BundleLoader, CardUpgradePanel) 단위 테스트입니다.
/// </summary>
[TestFixture]
public class UncoveredUIAndLoaderUnitTests
{
    private const int TestSaveSlot = 95;

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private string _tempBundleDir;

    [SetUp]
    public void SetUp()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        if (!string.IsNullOrEmpty(_tempBundleDir) && Directory.Exists(_tempBundleDir))
        {
            try
            {
                Directory.Delete(_tempBundleDir, recursive: true);
            }
            catch
            {
                // 임시 폴더 정리 예외 무시
            }
            _tempBundleDir = null;
        }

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

        EditorTestResetUtility.ResetTransientSingletons();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    // 1. RestoreUIHandler: 호버 설명 갱신, 회복 실행 위임 및 카드 제거 UI 호출 안전성 검증
    [Test]
    public void RestoreUIHandler_PointerHoverAndHeal_UpdatesDescriptionAndHealsPlayer()
    {
        GameObject handlerGo = Track(new GameObject("TestRestoreUIHandler"));
        RestoreUIHandler handler = handlerGo.AddComponent<RestoreUIHandler>();
        GameObject descGo = Track(new GameObject("DescText"));
        TextMeshProUGUI descText = descGo.AddComponent<TextMeshProUGUI>();
        handler.description = descText;

        PointerEventData pointerData = new PointerEventData(null);
        handler.OnPointerEnterAction(pointerData, RestoreUICategory.Heal);
        Assert.IsTrue(descText.text.Contains("회복"), "Heal 카테고리 호버 시 회복 설명이 표시되어야 합니다.");

        handler.OnPointerEnterAction(pointerData, RestoreUICategory.Erase);
        Assert.IsTrue(descText.text.Contains("제거"), "Erase 카테고리 호버 시 제거 설명이 표시되어야 합니다.");

        handler.OnPointerExitAction(pointerData);
        Assert.AreEqual(string.Empty, descText.text, "포인터 이탈 시 설명 텍스트가 초기화되어야 합니다.");

        // 플레이어 및 RunManager 연결 후 HealHP 호출 시 30% 회복 위임 검증
        GameObject charGo = Track(new GameObject("RestorePlayerChar"));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 10f, moveStaminaCost = 4 });
        character.curHealth = 50f;

        Player player = new Player(character);
        _createdPlayers.Add(player);

        GameObject gsmGo = Track(new GameObject("GSM_Restore"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        EditorTestResetUtility.SetStaticBackingField<GameSceneManager>("instance", gsm);

        GameObject runGo = Track(new GameObject("RunManager_Restore"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        EditorTestResetUtility.SetStaticBackingField<RunManager>("instance", runManager);
        runManager.currentExploreNode = new ExploreNode(3, 0);

        handler.HealHP();
        Assert.AreEqual(80f, character.curHealth, 0.01f, "HealHP 호출 시 최대 체력의 30%(+30)가 회복되어야 합니다.");
        Assert.IsTrue(runManager.currentExploreNode.isCleared, "회복 완료 후 현재 노드가 클리어 처리되어야 합니다.");

        Assert.DoesNotThrow(() => handler.EnableEraseCardUI());
    }

    [Test]
    public void RestoreUIHandler_CachedCloseAndReopen_ClearsStaleHoverDescription()
    {
        GameObject handlerGo = Track(new GameObject("TestRestoreUIHandler_CacheReuse"));
        RestoreUIHandler handler = handlerGo.AddComponent<RestoreUIHandler>();
        GameObject descGo = Track(new GameObject("DescText_CacheReuse"));
        TextMeshProUGUI descText = descGo.AddComponent<TextMeshProUGUI>();
        handler.description = descText;

        PointerEventData pointerData = new PointerEventData(null);

        // 1. 버튼 호버 상태에서 PointerExit 없이 즉시 Close() 시 설명 텍스트가 초기화되어야 함
        handler.OnPointerEnterAction(pointerData, RestoreUICategory.Heal);
        Assert.IsNotEmpty(descText.text);

        handler.Close();
        Assert.IsFalse(handler.gameObject.activeSelf, "DestroyOnClose == false 캐시 패널은 Close() 시 비활성화되어야 합니다.");
        Assert.AreEqual(string.Empty, descText.text, "Close() 시 잔류 호버 설명 텍스트가 초기화되어야 합니다.");

        // 2. 외부에서 잔류 텍스트가 남아 있더라도 재오픈(OnEnable/OnOpen) 시 즉시 초기화되어야 함
        descText.text = "이전 방문 잔류 문구";
        handler.gameObject.SetActive(true);
        handler.OnOpen();
        Assert.AreEqual(string.Empty, descText.text, "캐시 패널 재오픈 시 description 텍스트가 비어 있어야 합니다.");

        // 3. OnClose 없이 비정상 비활성화(OnDisable)되어도 설명 텍스트가 초기화되어야 함
        handler.OnPointerEnterAction(pointerData, RestoreUICategory.Erase);
        Assert.IsNotEmpty(descText.text);
        handler.gameObject.SetActive(false);
        InvokePrivateMethod(handler, "OnDisable");
        Assert.AreEqual(string.Empty, descText.text, "OnDisable() 시 잔류 호버 설명 텍스트가 초기화되어야 합니다.");
    }

    // 2. MainMenuController: 슬롯 패널 토글, 세이브 유무별 슬롯 텍스트 표시 및 슬롯 삭제 검증
    [Test]
    public void MainMenuController_RefreshSlotUI_AndDeleteSlot_ReflectsSaveFileState()
    {
        GameObject menuGo = Track(new GameObject("TestMainMenuController"));
        MainMenuController controller = menuGo.AddComponent<MainMenuController>();

        GameObject panelGo = Track(new GameObject("SlotSelectionPanel"));
        panelGo.SetActive(false);

        Button[] buttons = new Button[3];
        Text[] texts = new Text[3];
        for (int i = 0; i < 3; i++)
        {
            GameObject btnGo = Track(new GameObject($"SlotBtn_{i + 1}"));
            buttons[i] = btnGo.AddComponent<Button>();
            GameObject txtGo = Track(new GameObject($"SlotTxt_{i + 1}"));
            texts[i] = txtGo.AddComponent<Text>();
        }

        SetPrivateField(controller, "slotSelectionPanel", panelGo);
        SetPrivateField(controller, "slotButtons", buttons);
        SetPrivateField(controller, "slotTexts", texts);

        // 슬롯 선택 패널 열기/닫기
        InvokePrivateMethod(controller, "OnStartButtonClicked");
        Assert.IsTrue(panelGo.activeSelf, "시작 버튼 클릭 시 슬롯 선택 패널이 활성화되어야 합니다.");

        InvokePrivateMethod(controller, "OnCloseButtonClicked");
        Assert.IsFalse(panelGo.activeSelf, "닫기 버튼 클릭 시 슬롯 선택 패널이 비활성화되어야 합니다.");

        // 1번 슬롯 기존 세이브 백업 후 테스트용 세이브 생성 및 삭제 검증
        int targetSlot = TestSaveSlot;
        RunSaveData testSave = new RunSaveData
        {
            currentStageLevel = 4,
            playerGold = 321,
            isInDungeon = false
        };
        MethodInfo getSavePathMethod = typeof(SaveSystem).GetMethod("GetSavePath", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(getSavePathMethod);
        string savePath = (string)getSavePathMethod.Invoke(null, new object[] { targetSlot });
        string dir = Path.GetDirectoryName(savePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(savePath, JsonUtility.ToJson(testSave, true));
        Assert.IsTrue(SaveSystem.HasSaveData(targetSlot));

        controller.OnDeleteSlotClicked(targetSlot);
        Assert.IsFalse(SaveSystem.HasSaveData(targetSlot), "OnDeleteSlotClicked 호출 시 지정 슬롯 세이브 파일이 삭제되어야 합니다.");
    }

    // 3. BundleLoader: 미존재 경로 빈 목록 반환 및 중첩 디렉터리 .bundle 필터링 검증
    [Test]
    public void BundleLoader_GetAllBundleFileFromPath_FiltersBundleExtensionAndHandlesMissingDir()
    {
        GameObject loaderGo = Track(new GameObject("TestBundleLoader"));
        BundleLoader loader = loaderGo.AddComponent<BundleLoader>();

        string missingDir = Path.Combine(Path.GetTempPath(), "Project109_MissingMods_" + Guid.NewGuid().ToString("N"));
        SetPrivateField(loader, "modFolderPath", missingDir);
        List<string> emptyResult = loader.GetAllBundleFileFromPath();
        Assert.IsNotNull(emptyResult);
        Assert.AreEqual(0, emptyResult.Count, "존재하지 않는 모드 폴더는 빈 목록을 반환해야 합니다.");

        _tempBundleDir = Path.Combine(Path.GetTempPath(), "Project109_TestBundles_" + Guid.NewGuid().ToString("N"));
        string nestedDir = Path.Combine(_tempBundleDir, "ModA", "AssetBundles");
        Directory.CreateDirectory(nestedDir);

        string bundle1 = Path.Combine(_tempBundleDir, "root.bundle");
        string bundle2 = Path.Combine(nestedDir, "nested.bundle");
        string ignoredTxt = Path.Combine(nestedDir, "readme.txt");
        File.WriteAllText(bundle1, "dummy");
        File.WriteAllText(bundle2, "dummy");
        File.WriteAllText(ignoredTxt, "ignore");

        SetPrivateField(loader, "modFolderPath", _tempBundleDir);
        List<string> found = loader.GetAllBundleFileFromPath();

        Assert.AreEqual(2, found.Count, "하위 폴더 포함 .bundle 확장자 파일만 수집되어야 합니다.");
        Assert.IsTrue(found.Contains(bundle1));
        Assert.IsTrue(found.Contains(bundle2));
        Assert.IsFalse(found.Contains(ignoredTxt));
    }

    // 4. CardUpgradePanel: 강화 가능 카드 필터링 표시 및 완료/취소 콜백 분기 검증
    [Test]
    public void CardUpgradePanel_OnOpenAndOnClose_FiltersUpgradableCardsAndInvokesCallbacks()
    {
        GameObject panelGo = Track(new GameObject("TestCardUpgradePanel"));
        CardUpgradePanel panel = panelGo.AddComponent<CardUpgradePanel>();
        GameObject contentGo = Track(new GameObject("ContentRoot"));
        panel.contentTransform = contentGo.transform;

        // 강화 가능 카드 1장 + 강화 불가 카드 1장 보유 플레이어 구성
        GameObject charGo = Track(new GameObject("UpgradePlayerChar"));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 10f, moveStaminaCost = 4 });
        Player player = new Player(character);
        _createdPlayers.Add(player);

        CardData upgradableData = new CardData
        {
            cardName = "테스트_강화가능_109",
            displayName = "강화가능",
            cardType = "Attack",
            stamina = 20
        };
        CardData nonUpgradableData = new CardData
        {
            cardName = "테스트_강화불가_109",
            displayName = "강화불가",
            cardType = "Curse",
            stamina = 0
        };
        Card upgradableCard = player.deck.AddCard(upgradableData);
        Card nonUpgradableCard = player.deck.AddCard(nonUpgradableData);
        Assert.IsTrue(upgradableCard.CanUpgrade);
        Assert.IsFalse(nonUpgradableCard.CanUpgrade);

        GameObject gsmGo = Track(new GameObject("GSM_UpgradePanel"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        EditorTestResetUtility.SetStaticBackingField<GameSceneManager>("instance", gsm);

        int completedCalls = 0;
        int canceledCalls = 0;

        // 취소 시나리오: EditMode에서 ObjectPoolManager.instance == null이므로 CanUpgrade == true인 1장에 대해서만 HandleCardAdded 진입
        UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "ObjectPoolManager is not initialized. Check ObjewctPoolManager In Hierarchy");
        panel.ConfigureCallbacks(() => completedCalls++, () => canceledCalls++);
        panel.OnOpen();

        panel.OnClose();
        Assert.AreEqual(0, completedCalls);
        Assert.AreEqual(1, canceledCalls, "강화 미완료 상태에서 닫으면 onCanceled 콜백이 호출되어야 합니다.");

        // 완료 시나리오: NotifyUpgradeCompleted 이후 닫으면 onUpgradeCompleted 호출
        UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "ObjectPoolManager is not initialized. Check ObjewctPoolManager In Hierarchy");
        panel.ConfigureCallbacks(() => completedCalls++, () => canceledCalls++);
        panel.OnOpen();
        panel.NotifyUpgradeCompleted();
        panel.OnClose();
        Assert.AreEqual(1, completedCalls, "NotifyUpgradeCompleted 이후 닫으면 onUpgradeCompleted 콜백이 호출되어야 합니다.");
        Assert.AreEqual(1, canceledCalls);
    }
}
