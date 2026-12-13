using System;
using System.Collections.Generic;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 카드 [117] 게임 오버 후 은신처 복귀·재출전 시 탐험 맵 미초기화 버그 수정,
/// 공통 런 초기화 경로(패배·런 포기·보스 클리어), 골드 정책(은신처 0G / 던전 입장 100G),
/// GameOver 팝업 중 강제 종료 후 이어하기 원자성 회귀 테스트입니다.
/// </summary>
public class RunResetAndMapPersistenceTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private const int TestSaveSlot = 95;
    private int _previousSaveSlot = 1;

    [SetUp]
    public void SetUp()
    {
        _previousSaveSlot = GameSceneManager.selectedSaveSlot;
        GameSceneManager.selectedSaveSlot = TestSaveSlot;
        SaveSystem.DeleteSaveFile(TestSaveSlot);
    }

    [TearDown]
    public void TearDown()
    {
        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance != null)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: false);
        }

        GameSceneManager.selectedSaveSlot = _previousSaveSlot;
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticSingleton<GameSceneManager>("instance", null);
        SetStaticSingleton<RunManager>("instance", null);
        SetStaticSingleton<UIManager>("instance", null);
        SetStaticSingleton<ActionQueueManager>("_instance", null);
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private static void SetStaticSingleton<T>(string memberName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(memberName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value);
            return;
        }

        FieldInfo field = typeof(T).GetField($"<{memberName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            ?? typeof(T).GetField(memberName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"필드 '{fieldName}'를 {target.GetType().Name}에서 찾지 못했습니다.");
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"메서드 '{methodName}'를 {target.GetType().Name}에서 찾지 못했습니다.");
        method.Invoke(target, args);
    }

    private Player CreateTestSession(out GameSceneManager gsm, out RunManager runManager, out UIManager uiManager)
    {
        GameObject charGo = Track(new GameObject("TestPlayerChar_117"));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = CharacterFaction.Player;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 120f,
            staminaRegenPerSecond = 40f,
            moveRange = 3
        });

        Player player = new Player(character);

        GameObject gsmGo = Track(new GameObject("TestGSM_117"));
        gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        typeof(GameSceneManager).GetProperty("currentSaveSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(gsm, TestSaveSlot);
        gsm.player = player;

        GameObject uiGo = Track(new GameObject("TestUIManager_117", typeof(RectTransform), typeof(Canvas)));
        uiManager = uiGo.AddComponent<UIManager>();
        SetStaticSingleton<UIManager>("instance", uiManager);
        RegisterCachedMockGameOverPanel(uiManager);

        GameObject runGo = Track(new GameObject("TestRunManager_117"));
        runManager = runGo.AddComponent<RunManager>();
        SetStaticSingleton<RunManager>("instance", runManager);
        runManager.exploreMapManager = new ExploreMapManager();

        return player;
    }

    private GameOverPanel RegisterCachedMockGameOverPanel(UIManager uiManager)
    {
        GameObject panelGo = Track(new GameObject("MockGameOverPanel_117", typeof(RectTransform)));
        panelGo.transform.SetParent(uiManager.transform, false);
        panelGo.SetActive(false);

        GameObject statsTextGo = Track(new GameObject("ResultStatsText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        statsTextGo.transform.SetParent(panelGo.transform, false);

        GameOverPanel panel = panelGo.AddComponent<GameOverPanel>();
        SetPrivateField(panel, "resultStatsText", statsTextGo.GetComponent<TextMeshProUGUI>());

        FieldInfo cacheField = typeof(UIManager).GetField("_cachedPanels", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(cacheField);
        var cachedPanels = cacheField.GetValue(uiManager) as Dictionary<string, UIPanelBase>;
        Assert.IsNotNull(cachedPanels);
        cachedPanels[UIConstants.PANEL_GAME_OVER] = panel;
        return panel;
    }

    private ExploreMapUI CreateAndRegisterCachedExploreMapUI(UIManager uiManager, ExploreMapData initialMapData)
    {
        GameObject mapUiGo = Track(new GameObject("TestExploreMapUI_117", typeof(RectTransform)));
        mapUiGo.transform.SetParent(uiManager.transform, false);

        GameObject viewLayoutGo = Track(new GameObject("ViewLayout", typeof(RectTransform)));
        viewLayoutGo.transform.SetParent(mapUiGo.transform, false);

        GameObject verticalPrefab = Track(new GameObject("TestVerticalLayoutPrefab", typeof(RectTransform), typeof(VerticalLayoutGroup)));
        GameObject nodePrefab = Track(new GameObject("TestExploreNodePrefab", typeof(RectTransform), typeof(Image), typeof(ExploreNodeUI)));

        GameObject coverObj = new GameObject("Cover", typeof(RectTransform), typeof(Image));
        coverObj.transform.SetParent(nodePrefab.transform, false);
        GameObject hoverRingObj = new GameObject("HoverRing", typeof(RectTransform));
        hoverRingObj.transform.SetParent(nodePrefab.transform, false);
        GameObject visitedRingObj = new GameObject("VisitedRing", typeof(RectTransform));
        visitedRingObj.transform.SetParent(nodePrefab.transform, false);

        ExploreNodeUI prefabNodeUi = nodePrefab.GetComponent<ExploreNodeUI>();
        prefabNodeUi.ExploreNodeUICoverObject = coverObj;
        prefabNodeUi.ExploreNodeUIHighlightCircleObject = hoverRingObj;
        prefabNodeUi.ExploreNodeUICurrentHighlightCircleObject = visitedRingObj;

        ExploreMapUI mapUI = mapUiGo.AddComponent<ExploreMapUI>();
        SetPrivateField(mapUI, "ViewLayout", viewLayoutGo);
        SetPrivateField(mapUI, "ExploreMapVerticalLayoutPrefab", verticalPrefab);
        SetPrivateField(mapUI, "NodePrefab", nodePrefab);

        // UIManager의 _cachedPanels에 ExploreMap 캐시 등록 (GameScene 상주 캐시 재현)
        FieldInfo cacheField = typeof(UIManager).GetField("_cachedPanels", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(cacheField);
        var cachedPanels = cacheField.GetValue(uiManager) as Dictionary<string, UIPanelBase>;
        Assert.IsNotNull(cachedPanels);
        cachedPanels[UIConstants.PANEL_EXPLORE_MAP] = mapUI;

        if (initialMapData != null)
        {
            RunManager.instance.exploreMapManager.RestoreMapData(initialMapData);
            RunManager.instance.currentExploreNode = initialMapData.floors[0].nodes[0];
            RunManager.instance.currentExploreMapFloor = 0;
            mapUI.CreateExploreMap(initialMapData.floors.Count);
        }

        return mapUI;
    }

    private static ExploreMapData CreateSimpleExploreMap(int floorCount, int seedBase)
    {
        ExploreMapData mapData = new ExploreMapData();
        for (int f = 0; f < floorCount; f++)
        {
            ExploreFloorData floorData = new ExploreFloorData();
            ExploreNode node = new ExploreNode(f, 0)
            {
                isRevealed = f < 3,
                isVisited = f == 0,
                isCleared = false
            };
            node.encounterData.locationType = LocationType.Temple;
            node.encounterData.encountType = f == 0 ? EncountType.None : EncountType.Battle;
            node.encounterData.stageSeed = seedBase + f;
            if (f < floorCount - 1)
            {
                node.nextNodeIndices.Add(0);
            }
            floorData.nodes.Add(node);
            mapData.floors.Add(floorData);
        }
        return mapData;
    }

    [Test]
    public void GameOver_ReturnToHideout_And_ReenterDungeon_ResetsMapAndGoldAndPreservesMeta()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out RunManager runManager, out UIManager uiManager);
        gsm.SetInDungeonState(true);

        // 이전 런 진행 상태 구성 (3층까지 진행, 노드 방문/클리어, 골드 320, 기억의 조각 55, 미수령 보상, 전투 상태 오염)
        ExploreMapData oldMap = CreateSimpleExploreMap(5, seedBase: 1000);
        oldMap.floors[1].nodes[0].isVisited = true;
        oldMap.floors[1].nodes[0].isCleared = true;
        oldMap.floors[2].nodes[0].isVisited = true;
        oldMap.floors[2].nodes[0].isCleared = true;

        ExploreMapUI cachedMapUI = CreateAndRegisterCachedExploreMapUI(uiManager, oldMap);
        runManager.currentExploreUI = cachedMapUI;
        runManager.currentExploreNode = oldMap.floors[2].nodes[0];
        runManager.beforeExploreNode = oldMap.floors[1].nodes[0];
        runManager.currentExploreMapFloor = 2;
        runManager.pendingRewardSession.AddGoldReward(75);
        runManager.pendingRewardSession.AddMemoryShardReward(12);

        player.playerStat.InGameCurrencyGold = 320;
        player.playerStat.InGameCurrencyMemorySharp = 55;
        player.playerStat.ShopRerollCount = 3;
        player.playerStat.ShopCardRemovalCount = 2;
        player.UnlockStarterKit("shadow_blade_starter");
        player.UnlockLore("warrior_starter", 1);
        player.MarkWeaponClassCleared(WeaponClass.Sword);

        player.character.curHealth = 12f;
        player.character.shield = 25f;
        player.character.isDead = true;

        // 1. 전투 패배(HandleBattleLost) 실행 -> 은신처 상태 원자 초기화 검증
        InvokePrivateMethod(runManager, "HandleBattleLost");

        Assert.IsFalse(gsm.isInDungeon, "패배 즉시 isInDungeon은 false로 전환되어야 합니다.");
        Assert.IsNull(runManager.exploreMapManager.MapData, "패배 시 ExploreMapData는 파기되어야 합니다.");
        Assert.IsNull(runManager.currentExploreNode, "패배 시 currentExploreNode는 null이어야 합니다.");
        Assert.AreEqual(0, runManager.currentExploreMapFloor, "패배 시 층수는 0으로 초기화되어야 합니다.");
        Assert.IsFalse(runManager.HasPendingRewards, "패배 시 미수령 보상은 모두 정리되어야 합니다.");
        Assert.IsNull(uiManager.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP), "캐시된 ExploreMapUI는 파기되어야 합니다.");

        // 은신처 복귀 플레이어 상태: Gold=0, HP 최대치, 실드=0, 생존 상태, 영구 메타(정산 포함) 보존
        Assert.AreEqual(0, player.playerStat.InGameCurrencyGold, "은신처 복귀 시 골드는 0으로 초기화되어야 합니다.");
        Assert.AreEqual(67, player.playerStat.InGameCurrencyMemorySharp, "미수령 기억의 조각(+12)이 패배 정산에 합산 보존되어야 합니다.");
        Assert.AreEqual(0, player.playerStat.ShopRerollCount);
        Assert.AreEqual(0, player.playerStat.ShopCardRemovalCount);
        Assert.IsFalse(player.character.isDead);
        Assert.AreEqual(0f, player.character.shield, 0.001f);
        Assert.AreEqual(player.character.maxHealth, player.character.curHealth, 0.001f);
        Assert.IsTrue(player.unlockedStarterKitIds.Contains("shadow_blade_starter"));
        Assert.IsTrue(player.unlockedLoreKeys.Contains("warrior_starter#1"));
        Assert.IsTrue(player.HasClearedWeaponClass(WeaponClass.Sword));

        // 2. 은신처에서 던전 재출전 (새 런 시작 이중 안전망 + 시작 골드 100G)
        gsm.SetInDungeonState(true);
        gsm.PreparePlayerForNewDungeonRun();
        runManager.PrepareNewRun(15);

        Assert.AreEqual(StarterKitService.DefaultRunStartGold, player.playerStat.InGameCurrencyGold, "던전 재출전 시 시작 골드 100G가 지급되어야 합니다.");
        Assert.IsNotNull(runManager.exploreMapManager.MapData, "재출전 시 신규 ExploreMapData가 생성되어야 합니다.");
        Assert.AreNotSame(oldMap, runManager.exploreMapManager.MapData, "재출전 맵은 이전 런 맵 인스턴스와 달라야 합니다.");
        Assert.AreEqual(15, runManager.exploreMapManager.MapData.floors.Count);
        Assert.AreSame(runManager.exploreMapManager.MapData.floors[0].nodes[0], runManager.currentExploreNode);
        Assert.IsTrue(runManager.currentExploreNode.isVisited);

        // 1층 이후 노드는 방문·클리어 기록이 전혀 없어야 함
        for (int f = 1; f < runManager.exploreMapManager.MapData.floors.Count; f++)
        {
            foreach (ExploreNode node in runManager.exploreMapManager.MapData.floors[f].nodes)
            {
                Assert.IsFalse(node.isVisited, $"재출전 새 맵의 {f}층 노드가 방문 상태로 잔존하면 안 됩니다.");
                Assert.IsFalse(node.isCleared, $"재출전 새 맵의 {f}층 노드가 클리어 상태로 잔존하면 안 됩니다.");
            }
        }
    }

    [Test]
    public void ExploreMapUI_WhenCachedWithStaleMapData_RebuildsOnOpenOrShow()
    {
        CreateTestSession(out GameSceneManager gsm, out RunManager runManager, out UIManager uiManager);
        gsm.SetInDungeonState(true);

        ExploreMapData oldMap = CreateSimpleExploreMap(4, seedBase: 2000);
        oldMap.floors[1].nodes[0].isVisited = true;
        oldMap.floors[1].nodes[0].isCleared = true;

        ExploreMapUI cachedMapUI = CreateAndRegisterCachedExploreMapUI(uiManager, oldMap);
        Assert.IsTrue(cachedMapUI.IsSyncedWithMapData(oldMap));
        Assert.AreSame(oldMap.floors[1].nodes[0], cachedMapUI.MapNodes[1][0].NodeData);

        // 런 교체로 인해 ExploreMapManager가 새 맵 데이터를 가지게 된 상황 (캐시된 UI 인스턴스가 살아있더라도)
        ExploreMapData newMap = CreateSimpleExploreMap(5, seedBase: 9000);
        runManager.exploreMapManager.RestoreMapData(newMap);
        runManager.currentExploreNode = newMap.floors[0].nodes[0];
        runManager.currentExploreMapFloor = 0;

        Assert.IsFalse(cachedMapUI.IsSyncedWithMapData(newMap), "구 맵을 가리키는 캐시 UI는 동기화 불일치로 판정되어야 합니다.");

        // OpenOrShowExploreMap 호출 시 기존 노드 수 > 0이어도 새 맵 데이터 기준으로 완전 재구성되어야 함
        cachedMapUI.gameObject.SetActive(false);
        ExploreMapUI opened = runManager.OpenOrShowExploreMap(newMap.floors.Count);

        Assert.AreSame(cachedMapUI, opened);
        Assert.IsTrue(opened.IsSyncedWithMapData(newMap), "OpenOrShowExploreMap 이후 ExploreMapUI는 새 맵 데이터와 동기화되어야 합니다.");
        Assert.AreEqual(5, opened.MapNodes.Count);
        Assert.AreSame(newMap.floors[1].nodes[0], opened.MapNodes[1][0].NodeData);
        Assert.IsFalse(opened.MapNodes[1][0].NodeData.isVisited);
        Assert.IsFalse(opened.MapNodes[1][0].NodeData.isCleared);
    }

    [Test]
    public void GameOver_ForceQuitBeforeButtonClick_ReloadsCleanHideoutSaveAtomically()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out RunManager runManager, out UIManager uiManager);
        gsm.SetInDungeonState(true);

        ExploreMapData activeMap = CreateSimpleExploreMap(4, seedBase: 3000);
        runManager.exploreMapManager.RestoreMapData(activeMap);
        runManager.currentExploreNode = activeMap.floors[1].nodes[0];
        runManager.currentExploreMapFloor = 1;
        runManager.pendingRewardSession.AddMemoryShardReward(10);
        runManager.pendingRewardSession.AddGoldReward(80);

        player.playerStat.InGameCurrencyGold = 190;
        player.playerStat.InGameCurrencyMemorySharp = 30;
        player.UnlockStarterKit("shadow_blade_starter");
        player.MarkWeaponClassCleared(WeaponClass.Sword);

        // 패배 전 던전 세이브 기록
        SaveSystem.SaveGame(runManager, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData beforeDefeat, forceReload: true));
        Assert.IsTrue(beforeDefeat.isInDungeon);
        Assert.IsNotNull(beforeDefeat.exploreMapData);
        Assert.Greater(beforeDefeat.exploreMapData.floors.Count, 0);

        // 패배 확정 (GameOverPanel 버튼 클릭 전 강제 종료 시나리오 — HandleBattleLost만 실행)
        InvokePrivateMethod(runManager, "HandleBattleLost");

        // 앱 재실행 시뮬레이션: 캐시 무효화 후 디스크에서 강제 재로드
        SaveSystem.InvalidateAllCaches();
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData afterForceQuitReload, forceReload: true));

        Assert.IsFalse(afterForceQuitReload.isInDungeon, "강제 종료 후 이어하기 시 은신처 상태(isInDungeon=false)로 로드되어야 합니다.");
        Assert.IsTrue(
            afterForceQuitReload.exploreMapData == null ||
            afterForceQuitReload.exploreMapData.floors == null ||
            afterForceQuitReload.exploreMapData.floors.Count == 0,
            "강제 종료 후 세이브에 이전 탐험 맵 데이터가 남아 있으면 안 됩니다.");
        Assert.IsTrue(
            afterForceQuitReload.pendingRewards == null || afterForceQuitReload.pendingRewards.Count == 0,
            "강제 종료 후 세이브에 미수령 보상이 남아 있으면 안 됩니다.");
        Assert.AreEqual(0, afterForceQuitReload.playerGold, "패배 원자 저장 시 은신처 골드는 0이어야 합니다.");
        Assert.AreEqual(40, afterForceQuitReload.playerMemorySharp, "패배 전 보유(30) + 미수령 정산(10) 기억의 조각이 보존되어야 합니다.");
        CollectionAssert.Contains(afterForceQuitReload.unlockedStarterKitIds, "shadow_blade_starter");
        CollectionAssert.Contains(afterForceQuitReload.clearedWeaponClasses, "Sword");
    }

    [Test]
    public void GoldPolicy_StarterKitAndAbandonResetToZero_DungeonEntryGrants100()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out _, out _);

        StarterKitData kit = new StarterKitData
        {
            loadoutId = "test_kit_117",
            weaponClass = WeaponClass.Sword,
            startGold = 100,
            baseDrawCount = 5,
            isDefaultUnlocked = true,
            characterStat = new CharacterStat
            {
                maxHealth = 95f,
                maxStamina = 120f,
                staminaRegenPerSecond = 40f,
                moveRange = 3
            }
        };

        player.playerStat.InGameCurrencyGold = 450;
        player.playerStat.InGameCurrencyMemorySharp = 88;

        // 은신처에서 무장 적용 시 Gold=0, 기억의 조각 보존
        Assert.IsTrue(StarterKitService.ApplyStarterKit(player, kit, resetGold: true));
        Assert.AreEqual(0, player.playerStat.InGameCurrencyGold, "은신처 무장 적용 시 골드는 0이어야 합니다.");
        Assert.AreEqual(88, player.playerStat.InGameCurrencyMemorySharp, "기억의 조각은 보존되어야 합니다.");

        // 던전 입장 시 시작 골드 100 지급
        gsm.PreparePlayerForNewDungeonRun();
        Assert.AreEqual(100, player.playerStat.InGameCurrencyGold, "던전 입장 시 시작 골드 100G가 지급되어야 합니다.");

        // 고아 모드 런 포기 경로도 Gold=0 + 메타 보존
        var orphanSave = new RunSaveData
        {
            isInDungeon = true,
            playerGold = 250,
            playerMemorySharp = 99,
            selectedStarterKitId = "missing_kit"
        };
        var kitDb = new Dictionary<string, StarterKitData> { ["test_kit_117"] = kit };
        RunSaveData sanitized = SaveSystem.AbandonRunPreservingMeta(orphanSave, player, TestSaveSlot, kitDb);

        Assert.IsFalse(sanitized.isInDungeon);
        Assert.AreEqual(0, sanitized.playerGold);
        Assert.AreEqual(0, player.playerStat.InGameCurrencyGold);
        Assert.AreEqual(99, sanitized.playerMemorySharp);
    }
}
