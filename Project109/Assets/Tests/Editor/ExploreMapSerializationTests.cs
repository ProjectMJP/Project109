using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[TestFixture]
public class ExploreMapSerializationTests
{
    [TearDown]
    public void TearDown()
    {
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private static ExploreMapData CreateSampleMapData()
    {
        ExploreMapData mapData = new ExploreMapData();

        ExploreFloorData floor0 = new ExploreFloorData();
        ExploreNode startNode = new ExploreNode(0, 0)
        {
            isRevealed = true,
            isCleared = false,
            isNodeChanged = false,
            isVisited = true
        };
        startNode.encounterData.locationType = LocationTypeRegistry.DefaultLocationKey;
        startNode.encounterData.encountType = EncountType.None;
        startNode.encounterData.interactableDataId = "Region_Start_Shrine_Data";
        startNode.nextNodeIndices.Add(0);
        startNode.nextNodeIndices.Add(1);
        floor0.nodes.Add(startNode);

        ExploreFloorData floor1 = new ExploreFloorData();
        ExploreNode battleNode = new ExploreNode(1, 0)
        {
            isRevealed = true,
            isCleared = true,
            isNodeChanged = true
        };
        battleNode.encounterData.locationType = LocationTypeRegistry.DefaultLocationKey;
        battleNode.encounterData.encountType = EncountType.Battle;
        battleNode.encounterData.extraEncountType = ExtraEncountType.Insight;
        battleNode.encounterData.battleExtraRewardType = BattleExtraRewardType.Relic;
        battleNode.encounterData.battleDataId = "Battle_Test_01";
        battleNode.encounterData.interactableDataId = "Insight_Event_Data";
        battleNode.nextNodeIndices.Add(0);

        ExploreNode storeNode = new ExploreNode(1, 1)
        {
            isRevealed = false,
            isCleared = false,
            isNodeChanged = true
        };
        storeNode.encounterData.locationType = LocationTypeRegistry.DefaultLocationKey;
        storeNode.encounterData.encountType = EncountType.Store;
        storeNode.encounterData.interactableDataId = "Shop_NPC_Data";
        storeNode.nextNodeIndices.Add(0);

        floor1.nodes.Add(battleNode);
        floor1.nodes.Add(storeNode);

        ExploreFloorData floor2 = new ExploreFloorData();
        ExploreNode bossNode = new ExploreNode(2, 0)
        {
            isRevealed = true,
            isCleared = false,
            isNodeChanged = false
        };
        bossNode.encounterData.locationType = LocationTypeRegistry.DefaultLocationKey;
        bossNode.encounterData.encountType = EncountType.Boss;
        bossNode.encounterData.battleDataId = "Battle_Boss_01";
        floor2.nodes.Add(bossNode);

        mapData.floors.Add(floor0);
        mapData.floors.Add(floor1);
        mapData.floors.Add(floor2);

        return mapData;
    }

    [Test]
    public void ExploreMapData_JsonUtilityRoundTrip_PreservesFloorsNodesAndFields()
    {
        RunSaveData source = new RunSaveData
        {
            isInDungeon = true,
            currentMapName = "Temple",
            currentStageLevel = 1,
            currentExploreMapFloor = 1,
            currentExploreNodeFloor = 1,
            currentExploreNodeIndex = 0,
            beforeExploreNodeFloor = 0,
            beforeExploreNodeIndex = 0,
            exploreMapData = CreateSampleMapData()
        };

        string json = JsonUtility.ToJson(source, true);
        Assert.IsFalse(string.IsNullOrEmpty(json));
        StringAssert.Contains("\"floors\"", json);
        StringAssert.Contains("\"nextNodeIndices\"", json);

        RunSaveData restored = JsonUtility.FromJson<RunSaveData>(json);
        Assert.IsNotNull(restored);
        Assert.IsNotNull(restored.exploreMapData);
        Assert.IsNotNull(restored.exploreMapData.floors);
        Assert.AreEqual(3, restored.exploreMapData.floors.Count);

        ExploreNode restoredStart = restored.exploreMapData.floors[0].nodes[0];
        Assert.IsTrue(restoredStart.isVisited);

        ExploreNode restoredBattle = restored.exploreMapData.floors[1].nodes[0];
        Assert.AreEqual(1, restoredBattle.floor);
        Assert.AreEqual(0, restoredBattle.index);
        Assert.IsTrue(restoredBattle.isRevealed);
        Assert.IsTrue(restoredBattle.isCleared);
        Assert.IsTrue(restoredBattle.isNodeChanged);
        CollectionAssert.AreEqual(new List<int> { 0 }, restoredBattle.nextNodeIndices);
        Assert.AreEqual(LocationTypeRegistry.DefaultLocationKey, restoredBattle.encounterData.locationType);
        Assert.AreEqual(EncountType.Battle, restoredBattle.encounterData.encountType);
        Assert.AreEqual(ExtraEncountType.Insight, restoredBattle.encounterData.extraEncountType);
        Assert.AreEqual(BattleExtraRewardType.Relic, restoredBattle.encounterData.battleExtraRewardType);
        Assert.AreEqual("Battle_Test_01", restoredBattle.encounterData.battleDataId);
        Assert.AreEqual("Insight_Event_Data", restoredBattle.encounterData.interactableDataId);

        ExploreNode restoredStore = restored.exploreMapData.floors[1].nodes[1];
        Assert.IsFalse(restoredStore.isRevealed);
        Assert.IsFalse(restoredStore.isCleared);
        Assert.AreEqual(EncountType.Store, restoredStore.encounterData.encountType);
    }

    [Test]
    public void ExploreMapManager_GenerateMap_And_JsonRoundTrip_PreserveGraphLinks()
    {
        ExploreMapManager manager = new ExploreMapManager();
        manager.GenerateMap(15, 0, LocationTypeRegistry.DefaultLocationKey);

        Assert.IsNotNull(manager.MapData);
        Assert.AreEqual(15, manager.MapData.floors.Count);
        Assert.AreEqual(1, manager.MapData.floors[0].nodes.Count);
        Assert.AreEqual(EncountType.Boss, manager.MapData.floors[14].nodes[0].encounterData.encountType);
        Assert.Greater(manager.MapData.floors[0].nodes[0].nextNodeIndices.Count, 0);

        string json = JsonUtility.ToJson(manager.MapData);
        ExploreMapData deserialized = JsonUtility.FromJson<ExploreMapData>(json);

        Assert.IsNotNull(deserialized);
        Assert.AreEqual(15, deserialized.floors.Count);
        CollectionAssert.AreEqual(
            manager.MapData.floors[0].nodes[0].nextNodeIndices,
            deserialized.floors[0].nodes[0].nextNodeIndices);
    }

    [Test]
    public void SaveSystem_RestoreRunData_BindsExactExploreNodeReferences()
    {
        RunSaveData source = new RunSaveData
        {
            isInDungeon = true,
            currentMapName = "Temple",
            currentStageLevel = 1,
            currentExploreMapFloor = 1,
            currentExploreNodeFloor = 1,
            currentExploreNodeIndex = 0,
            beforeExploreNodeFloor = 0,
            beforeExploreNodeIndex = 0,
            exploreMapData = CreateSampleMapData()
        };

        string json = JsonUtility.ToJson(source);
        RunSaveData restored = JsonUtility.FromJson<RunSaveData>(json);

        GameObject go = new GameObject("TestRunManager");
        try
        {
            RunManager runManager = go.AddComponent<RunManager>();
            runManager.exploreMapManager = new ExploreMapManager();

            SaveSystem.RestoreRunData(restored, runManager);

            Assert.IsNotNull(runManager.exploreMapManager.MapData);
            ExploreNode expectedCurrent = runManager.exploreMapManager.MapData.floors[1].nodes[0];
            ExploreNode expectedBefore = runManager.exploreMapManager.MapData.floors[0].nodes[0];

            Assert.AreSame(expectedCurrent, runManager.currentExploreNode);
            Assert.AreSame(expectedBefore, runManager.beforeExploreNode);
            Assert.IsTrue(runManager.currentExploreNode.isCleared);
            Assert.IsTrue(runManager.currentExploreNode.isVisited);
            Assert.IsTrue(runManager.beforeExploreNode.isVisited);
            CollectionAssert.AreEqual(new List<int> { 0 }, runManager.currentExploreNode.nextNodeIndices);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void ExploreMap_MoveToNode_And_RefreshMapVisuals_HighlightsVisitedNodesAndKeepsRevealedNodes()
    {
        List<Object> createdObjects = new List<Object>();
        GameObject rmGo = new GameObject("TestRunManager");
        createdObjects.Add(rmGo);
        GameObject mapUiGo = new GameObject("TestExploreMapUI");
        createdObjects.Add(mapUiGo);
        GameObject viewLayoutGo = new GameObject("ViewLayout");
        createdObjects.Add(viewLayoutGo);
        viewLayoutGo.transform.SetParent(mapUiGo.transform, false);

        GameObject verticalPrefab = new GameObject("TestVerticalLayoutPrefab", typeof(RectTransform), typeof(VerticalLayoutGroup));
        createdObjects.Add(verticalPrefab);
        GameObject nodePrefab = new GameObject("TestExploreNodePrefab", typeof(RectTransform), typeof(Image), typeof(ExploreNodeUI));
        createdObjects.Add(nodePrefab);

        GameObject coverObj = new GameObject("Cover", typeof(RectTransform));
        coverObj.transform.SetParent(nodePrefab.transform, false);
        GameObject hoverRingObj = new GameObject("HoverRing", typeof(RectTransform));
        hoverRingObj.transform.SetParent(nodePrefab.transform, false);
        GameObject visitedRingObj = new GameObject("VisitedRing", typeof(RectTransform));
        visitedRingObj.transform.SetParent(nodePrefab.transform, false);

        ExploreNodeUI prefabNodeUi = nodePrefab.GetComponent<ExploreNodeUI>();
        prefabNodeUi.ExploreNodeUICoverObject = coverObj;
        prefabNodeUi.ExploreNodeUIHighlightCircleObject = hoverRingObj;
        prefabNodeUi.ExploreNodeUICurrentHighlightCircleObject = visitedRingObj;

        try
        {
            RunManager runManager = rmGo.AddComponent<RunManager>();
            typeof(RunManager).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, runManager);
            runManager.exploreMapManager = new ExploreMapManager();
            runManager.exploreMapManager.GenerateMap(4, 0, LocationTypeRegistry.DefaultLocationKey);

            ExploreMapData mapData = runManager.exploreMapManager.MapData;
            Assert.IsTrue(mapData.floors[0].nodes[0].isVisited, "시작 노드(Floor 0, Index 0)는 생성 시 방문 처리되어야 합니다.");

            // 테스트 시나리오 구성: Floor 0(방문) -> Floor 1 Node 0(방문, 공개) vs Node 1(미선택, 공개) -> Floor 2 Node 0(현재 위치, 공개)
            ExploreMapData customMap = CreateSampleMapData();
            customMap.floors[0].nodes[0].isVisited = true;
            customMap.floors[0].nodes[0].isRevealed = true;
            customMap.floors[1].nodes[0].isVisited = false;
            customMap.floors[1].nodes[0].isRevealed = true;
            customMap.floors[1].nodes[1].isVisited = false;
            customMap.floors[1].nodes[1].isRevealed = true;
            customMap.floors[2].nodes[0].isVisited = false;
            customMap.floors[2].nodes[0].isRevealed = true;

            runManager.exploreMapManager.RestoreMapData(customMap);
            runManager.currentExploreNode = customMap.floors[0].nodes[0];
            runManager.currentExploreMapFloor = 0;

            ExploreMapUI mapUI = mapUiGo.AddComponent<ExploreMapUI>();
            SetPrivateField(mapUI, "ViewLayout", viewLayoutGo);
            SetPrivateField(mapUI, "ExploreMapVerticalLayoutPrefab", verticalPrefab);
            SetPrivateField(mapUI, "NodePrefab", nodePrefab);

            mapUI.CreateExploreMap(3);

            // Floor 0 -> Floor 1 Node 0 -> Floor 2 Node 0 순서로 이동 시뮬레이션
            LogAssert.Expect(LogType.Error, new Regex("GameSceneManager에 플레이어 정보가 없어"));
            runManager.MoveToNode(mapUI.MapNodes[1][0]);
            Assert.IsTrue(customMap.floors[0].nodes[0].isVisited);
            Assert.IsTrue(customMap.floors[1].nodes[0].isVisited);
            Assert.IsFalse(customMap.floors[1].nodes[1].isVisited);

            LogAssert.Expect(LogType.Error, new Regex("GameSceneManager에 플레이어 정보가 없어"));
            runManager.MoveToNode(mapUI.MapNodes[2][0]);
            Assert.IsTrue(customMap.floors[2].nodes[0].isVisited);
            Assert.AreSame(customMap.floors[2].nodes[0], runManager.currentExploreNode);

            // 호버 링이 잔류한 상태를 강제로 만든 후 RefreshMapVisuals() 호출
            mapUI.MapNodes[1][1].ExploreNodeUIHighlightCircleObject.SetActive(true);
            mapUI.RefreshMapVisuals();

            // 1. 모든 노드의 호버 링이 초기화되어야 함
            Assert.IsFalse(mapUI.MapNodes[1][1].ExploreNodeUIHighlightCircleObject.activeSelf);

            // 2. 지나온 노드들(0,0 / 1,0)과 현재 노드(2,0)의 방문/현재 하이라이트 링이 모두 켜지고, 미선택 노드(1,1)는 꺼져야 함
            Assert.IsTrue(mapUI.MapNodes[0][0].ExploreNodeUICurrentHighlightCircleObject.activeSelf);
            Assert.IsTrue(mapUI.MapNodes[1][0].ExploreNodeUICurrentHighlightCircleObject.activeSelf);
            Assert.IsTrue(mapUI.MapNodes[2][0].ExploreNodeUICurrentHighlightCircleObject.activeSelf);
            Assert.IsFalse(mapUI.MapNodes[1][1].ExploreNodeUICurrentHighlightCircleObject.activeSelf);

            // 3. 이미 공개된(isRevealed == true) 직전 층의 미선택 노드(1,1)가 안개로 다시 가려지지 않아야 함
            Assert.IsFalse(mapUI.MapNodes[1][1].ExploreNodeUICoverObject.activeSelf);
        }
        finally
        {
            typeof(RunManager).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, null);
            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                if (createdObjects[i] != null)
                {
                    Object.DestroyImmediate(createdObjects[i]);
                }
            }
        }
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    [Test]
    public void SaveSystem_RestoreRunData_WhenNodeIndicesUnset_ClearsStaleNodeReferences()
    {
        RunSaveData source = new RunSaveData
        {
            isInDungeon = true,
            currentMapName = "Temple",
            currentStageLevel = 1,
            currentExploreMapFloor = 0,
            currentExploreNodeFloor = -1,
            currentExploreNodeIndex = -1,
            beforeExploreNodeFloor = -1,
            beforeExploreNodeIndex = -1,
            exploreMapData = new ExploreMapData()
        };

        string json = JsonUtility.ToJson(source);
        RunSaveData restored = JsonUtility.FromJson<RunSaveData>(json);

        GameObject go = new GameObject("TestRunManager");
        try
        {
            RunManager runManager = go.AddComponent<RunManager>();
            runManager.exploreMapManager = new ExploreMapManager();
            runManager.currentExploreNode = new ExploreNode(9, 9);
            runManager.beforeExploreNode = new ExploreNode(8, 8);

            SaveSystem.RestoreRunData(restored, runManager);

            Assert.IsNull(runManager.currentExploreNode);
            Assert.IsNull(runManager.beforeExploreNode);
            Assert.IsNotNull(runManager.exploreMapManager.MapData);
            Assert.AreEqual(0, runManager.exploreMapManager.MapData.floors.Count);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void ReserializedAssets_IncountNodePrefabAndMapSOs_PreserveBindingsWithoutFormerlySerializedAs()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/ExploreMap/IncountNode.prefab");
        Assert.IsNotNull(prefab, "IncountNode.prefab을 로드할 수 없습니다.");

        ExploreNodeUI nodeUI = prefab.GetComponent<ExploreNodeUI>();
        Assert.IsNotNull(nodeUI, "IncountNode.prefab에 ExploreNodeUI 컴포넌트가 없습니다.");
        Assert.IsTrue(nodeUI.ExploreNodeUICoverObject != null, "ExploreNodeUICoverObject 직렬화 바인딩이 유실되었습니다.");
        Assert.IsTrue(nodeUI.ExploreNodeUIHighlightCircleObject != null, "ExploreNodeUIHighlightCircleObject 직렬화 바인딩이 유실되었습니다.");
        Assert.IsTrue(nodeUI.ExploreNodeUICurrentHighlightCircleObject != null, "ExploreNodeUICurrentHighlightCircleObject 직렬화 바인딩이 유실되었습니다.");
        Assert.IsTrue(nodeUI.ExploreNodeUIExtraRewardObject != null, "ExploreNodeUIExtraRewardObject 직렬화 바인딩이 유실되었습니다.");

        MapDataSO hideoutMap = AssetDatabase.LoadAssetAtPath<MapDataSO>("Assets/SO/Maps/Map_Hideout.asset");
        Assert.IsNotNull(hideoutMap, "Map_Hideout.asset을 로드할 수 없습니다.");
        Assert.AreEqual(EncountType.None, hideoutMap.EncountType);
        Assert.AreEqual("Hideout", hideoutMap.locationType);

        MapDataSO templeBattleMap = AssetDatabase.LoadAssetAtPath<MapDataSO>("Assets/SO/Maps/Map_Temple_Battle_1.asset");
        Assert.IsNotNull(templeBattleMap, "Map_Temple_Battle_1.asset을 로드할 수 없습니다.");
        Assert.AreEqual(LocationTypeRegistry.DefaultLocationKey, templeBattleMap.locationType);

        string[] mapGuids = AssetDatabase.FindAssets("t:MapDataSO", new[] { "Assets/SO/Maps" });
        Assert.GreaterOrEqual(mapGuids.Length, 9, "Assets/SO/Maps 하위에 최소 9개 이상의 MapDataSO 에셋이 존재해야 합니다.");
        foreach (string guid in mapGuids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            MapDataSO mapAsset = AssetDatabase.LoadAssetAtPath<MapDataSO>(assetPath);
            Assert.IsNotNull(mapAsset, $"MapDataSO 로드 실패: {assetPath}");
        }

        AssertNoFormerlySerializedAs(typeof(ExploreNodeUI));
        AssertNoFormerlySerializedAs(typeof(MapDataSO));
    }

    private static void AssertNoFormerlySerializedAs(System.Type type)
    {
        FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (FieldInfo field in fields)
        {
            object[] attrs = field.GetCustomAttributes(typeof(UnityEngine.Serialization.FormerlySerializedAsAttribute), inherit: true);
            Assert.AreEqual(0, attrs.Length, $"{type.Name}.{field.Name}에 FormerlySerializedAs 어트리뷰트가 남아 있습니다.");
        }
    }

    // =========================================================================
    // [175] LocationType 동적 string <-> int 레지스트리 · 유저 모드 지역 · 고아 폴백 테스트
    // =========================================================================
    [Test]
    public void LocationTypeRegistry_BidirectionalMapping_CoreToUserModOrder_NamespaceIsolation_AndLocalization()
    {
        string tempModsRoot = Path.Combine(Path.GetTempPath(), "P109_LocationsTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1. Reset 직후 엔진 불변식 Temple(0)만 예약되고 나머지 Core 지역은 YAML 적재 전 미등록 상태여야 함
            LocationTypeRegistry.Reset();
            LocationTypeRegistry.SetLocalizationResolver(LocalizationManager.GetOrDefault);
            Assert.AreEqual(LocationTypeRegistry.DefaultLocationId, LocationTypeRegistry.GetId("Temple"));
            Assert.AreEqual("Temple", LocationTypeRegistry.GetName(LocationTypeRegistry.DefaultLocationId));
            Assert.AreEqual(LocationTypeRegistry.InvalidId, LocationTypeRegistry.GetId("Dungeon"),
                "Core 보조 지역(Dungeon/Dock/Hideout)은 C# 하드코딩이 아닌 Core YAML/Locations에서 적재되어야 합니다.");
            Assert.AreEqual(string.Empty, LocationTypeRegistry.GetName(9999));

            string alphaLocDir = Path.Combine(tempModsRoot, "AlphaMod", "YAML", "Locations");
            string alphaTextDir = Path.Combine(tempModsRoot, "AlphaMod", "Localization");
            string betaLocDir = Path.Combine(tempModsRoot, "BetaMod", "YAML", "Locations");
            Directory.CreateDirectory(alphaLocDir);
            Directory.CreateDirectory(alphaTextDir);
            Directory.CreateDirectory(betaLocDir);

            File.WriteAllText(
                Path.Combine(alphaLocDir, "alpha_locations.yaml"),
                "entries:\n  - locationId: \"Volcano\"\n    displayName: \"화산\"\n    sortOrder: 10\n  - locationId: \"Glacier\"\n    displayName: \"빙하\"\n  - locationId: \"Core:Dock\"\n    displayName: \"오버라이드 항구\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(alphaTextDir, "ko.yaml"),
                "location.AlphaMod:Volcano.name: \"화산 지대(로컬)\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(alphaTextDir, "en.yaml"),
                "location.AlphaMod:Volcano.name: \"Volcano (EN)\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(betaLocDir, "beta_locations.yaml"),
                "locations:\n  - Volcano\n",
                Encoding.UTF8);

            // 2. Core -> 유저 모드 오름차순(AlphaMod -> BetaMod) 결정론 등록
            string coreRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
            ModLoader.LoadLocationsFromPath(Path.Combine(coreRoot, "YAML", "Locations"), LocationTypeRegistry.CoreModId);
            LocalizationManager.Clear();
            LocalizationManager.LoadFromModDirectory(coreRoot);

            int dockIdBeforeOverride = LocationTypeRegistry.GetId("Dock");
            Assert.Greater(dockIdBeforeOverride, LocationTypeRegistry.DefaultLocationId);

            string[] userModDirs = ModLoader.GetSortedUserModDirectories(tempModsRoot);
            for (int i = 0; i < userModDirs.Length; i++)
            {
                string modId = Path.GetFileName(userModDirs[i]);
                ModLoader.LoadLocationsFromPath(Path.Combine(userModDirs[i], "YAML", "Locations"), modId);
                LocalizationManager.LoadFromModDirectory(userModDirs[i]);
            }

            int templeId = LocationTypeRegistry.GetId("Temple");
            int dungeonId = LocationTypeRegistry.GetId("Dungeon");
            int dockId = LocationTypeRegistry.GetId("Dock");
            int hideoutId = LocationTypeRegistry.GetId("Hideout");
            int alphaVolcanoId = LocationTypeRegistry.GetId("AlphaMod:Volcano");
            int alphaGlacierId = LocationTypeRegistry.GetId("AlphaMod:Glacier");
            int betaVolcanoId = LocationTypeRegistry.GetId("BetaMod:Volcano");

            Assert.AreEqual(LocationTypeRegistry.DefaultLocationId, templeId);
            Assert.AreEqual(templeId, LocationTypeRegistry.GetId("Core:Temple"));
            Assert.AreEqual(dockIdBeforeOverride, dockId, "Core:Dock 오버라이드 시 기존 정수 ID는 불변 유지되어야 합니다.");
            Assert.Less(templeId, dungeonId);
            Assert.Less(dungeonId, dockId);
            Assert.Less(dockId, hideoutId);
            Assert.Less(hideoutId, alphaVolcanoId);
            Assert.Less(alphaVolcanoId, alphaGlacierId);
            Assert.Less(alphaGlacierId, betaVolcanoId);

            // 양방향 조회 및 다중 모드 동명("Volcano") 네임스페이스 충돌 격리
            Assert.AreEqual("Temple", LocationTypeRegistry.GetName(templeId));
            Assert.AreEqual("AlphaMod:Volcano", LocationTypeRegistry.GetName(alphaVolcanoId));
            Assert.AreEqual("BetaMod:Volcano", LocationTypeRegistry.GetName(betaVolcanoId));
            Assert.AreNotEqual(alphaVolcanoId, betaVolcanoId);

            // 모드 컨텍스트 해석: Core 키("Temple") vs 자기 모드 비네임스페이스 키("Volcano")
            Assert.AreEqual("Temple", LocationTypeRegistry.ResolveKeyForMod("AlphaMod", "Temple"));
            Assert.AreEqual("AlphaMod:Volcano", LocationTypeRegistry.ResolveKeyForMod("AlphaMod", "Volcano"));
            Assert.AreEqual("BetaMod:Volcano", LocationTypeRegistry.ResolveKeyForMod("BetaMod", "Volcano"));

            // 3. LocalizationManager.GetOrDefault("location.<key>.name", fallback) 경유 검증
            LocalizationManager.CurrentLanguage = "ko";
            Assert.AreEqual("사원 (Temple)", LocationTypeRegistry.GetDisplayName("Temple"));
            Assert.AreEqual("던전 (Dungeon)", LocationTypeRegistry.GetDisplayName("Dungeon"));
            Assert.AreEqual("화산 지대(로컬)", LocationTypeRegistry.GetDisplayName("AlphaMod:Volcano"));
            Assert.AreEqual("빙하", LocationTypeRegistry.GetDisplayName("AlphaMod:Glacier"));
            Assert.AreEqual("Volcano", LocationTypeRegistry.GetDisplayName("BetaMod:Volcano"));

            LocalizationManager.CurrentLanguage = "en";
            Assert.AreEqual("Temple", LocationTypeRegistry.GetDisplayName("Temple"));
            Assert.AreEqual("Volcano (EN)", LocationTypeRegistry.GetDisplayName("AlphaMod:Volcano"));
        }
        finally
        {
            LocationTypeRegistry.Reset();
            LocalizationManager.Clear();
            LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
            if (Directory.Exists(tempModsRoot))
            {
                Directory.Delete(tempModsRoot, true);
            }
        }
    }

    [Test]
    public void LocationTypeRegistry_UserModNewLocation_BattleFilterMapBundleAndStringKeySaveRoundTrip()
    {
        const int testSaveSlot = 975;
        string tempModsRoot = Path.Combine(Path.GetTempPath(), "P109_UserLocationE2E_" + Guid.NewGuid().ToString("N"));
        List<UnityEngine.Object> createdObjects = new List<UnityEngine.Object>();
        ModLoader loader = ModLoader.Instance;
        var backupBattles = new Dictionary<string, BattleData>(loader.BattleDatabase);

        try
        {
            SaveSystem.DeleteSaveFile(testSaveSlot);
            LocationTypeRegistry.Reset();
            LocationTypeRegistry.SetLocalizationResolver(LocalizationManager.GetOrDefault);

            // 1. 유저 모드("VolcanoMod")에 신규 지역 + 해당 지역 전용 전투 YAML 작성 후 ModLoader 로딩
            string modDir = Path.Combine(tempModsRoot, "VolcanoMod");
            Directory.CreateDirectory(Path.Combine(modDir, "YAML", "Locations"));
            Directory.CreateDirectory(Path.Combine(modDir, "YAML", "Battles"));
            Directory.CreateDirectory(Path.Combine(modDir, "Localization"));

            File.WriteAllText(
                Path.Combine(modDir, "YAML", "Locations", "volcano.yaml"),
                "locationId: \"Volcano\"\ndisplayName: \"용암 화산\"\nsortOrder: 20\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(modDir, "YAML", "Battles", "Volcano_Battle_01.yaml"),
                "battleId: \"Volcano_Battle_01\"\nbattleDataName: \"Volcano_Battle_01\"\nbattleLocation: \"Volcano\"\nencountType: \"Battle\"\nbattleAppearLevel: 1\nmonsterNames: []\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(modDir, "YAML", "Battles", "Volcano_Elite_01.yaml"),
                "battleId: \"Volcano_Elite_01\"\nbattleDataName: \"Volcano_Elite_01\"\nbattleLocation: \"Volcano\"\nencountType: \"Elite\"\nbattleAppearLevel: 2\nmonsterNames: []\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(modDir, "YAML", "Battles", "Volcano_Boss_01.yaml"),
                "battleId: \"Volcano_Boss_01\"\nbattleDataName: \"Volcano_Boss_01\"\nbattleLocation: \"Volcano\"\nencountType: \"Boss\"\nbattleAppearLevel: 3\nmonsterNames: []\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(modDir, "Localization", "ko.yaml"),
                "location.VolcanoMod:Volcano.name: \"불타는 화산\"\n",
                Encoding.UTF8);

            loader.BattleDatabase.Clear();
            loader.BattleDatabase["Temple_Battle_01"] = new BattleData
            {
                battleId = "Temple_Battle_01",
                battleLocation = "Temple",
                encountType = "Battle",
                battleAppearLevel = 1
            };

            loader.LoadUserModsFromRoot(tempModsRoot);

            const string expectedVolcanoKey = "VolcanoMod:Volcano";
            Assert.IsTrue(LocationTypeRegistry.IsRegistered(expectedVolcanoKey));
            Assert.AreEqual("불타는 화산", LocationTypeRegistry.GetDisplayName(expectedVolcanoKey));
            Assert.IsTrue(loader.BattleDatabase.TryGetValue("Volcano_Battle_01", out BattleData volcanoBattle));
            Assert.AreEqual(expectedVolcanoKey, volcanoBattle.battleLocation,
                "유저 모드의 비네임스페이스 battleLocation은 해당 모드의 네임스페이스 키로 정규화되어야 합니다.");

            // 2. AssetCacheManager에 유저 모드 지역 MapDataSO 등록 및 StageManager.ResolveMapData 번들 조회 검증
            GameObject cacheGo = new GameObject("TestAssetCache_Volcano");
            createdObjects.Add(cacheGo);
            AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
            typeof(AssetCacheManager).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, cache);

            MapDataSO templeMap = ScriptableObject.CreateInstance<MapDataSO>();
            createdObjects.Add(templeMap);
            templeMap.name = "Map_Temple_Battle_Fallback";
            templeMap.stageName = "Map_Temple_Battle_Fallback";
            templeMap.locationType = LocationTypeRegistry.DefaultLocationKey;
            templeMap.EncountType = EncountType.Battle;

            MapDataSO volcanoMap = ScriptableObject.CreateInstance<MapDataSO>();
            createdObjects.Add(volcanoMap);
            volcanoMap.name = "Map_Volcano_Battle_1";
            volcanoMap.stageName = "Map_Volcano_Battle_1";
            volcanoMap.locationType = expectedVolcanoKey;
            volcanoMap.EncountType = EncountType.Battle;

            cache.mapList = new List<MapDataSO> { templeMap, volcanoMap };
            SetPrivateField(cache, "mapDict", new Dictionary<string, MapDataSO>
            {
                { templeMap.ID, templeMap },
                { volcanoMap.ID, volcanoMap }
            });
            MethodInfo buildDictMethod = typeof(AssetCacheManager).GetMethod("BuildStageMapDataDict", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(buildDictMethod);
            buildDictMethod.Invoke(cache, new object[] { cache.mapList });

            MapDataSO resolvedVolcano = StageManager.ResolveMapData("volcanomod:volcano", EncountType.Battle, stageSeed: 1234);
            Assert.AreSame(volcanoMap, resolvedVolcano, "대소문자 무관 정규 키로 유저 모드 지역 맵 번들을 조회해야 합니다.");

            // 3. ExploreMapManager.GenerateMap으로 유저 모드 지역 탐험 맵 생성 및 전투 풀 격리 검증
            ExploreMapManager exploreMgr = new ExploreMapManager();
            exploreMgr.GenerateMap(6, 1, expectedVolcanoKey, enableTruthKeysOverride: false, runSeedOverride: 175001);

            bool sawBattleNode = false;
            for (int f = 0; f < exploreMgr.MapData.floors.Count; f++)
            {
                List<ExploreNode> nodes = exploreMgr.MapData.floors[f].nodes;
                for (int n = 0; n < nodes.Count; n++)
                {
                    EncounterData enc = nodes[n].encounterData;
                    Assert.AreEqual(expectedVolcanoKey, enc.locationType);
                    if (enc.encountType == EncountType.Battle)
                    {
                        sawBattleNode = true;
                        Assert.AreEqual("Volcano_Battle_01", enc.battleDataId,
                            "유저 모드 지역 전투 노드는 해당 지역 전투 풀만 선택해야 합니다.");
                        Assert.AreEqual(volcanoMap.ID, enc.mapDataId);
                    }
                    else if (enc.encountType == EncountType.Boss)
                    {
                        Assert.AreEqual("Volcano_Boss_01", enc.battleDataId);
                    }
                }
            }
            Assert.IsTrue(sawBattleNode, "생성된 탐험 맵에 최소 1개 이상의 Battle 노드가 존재해야 합니다.");

            // 4. 세이브 JSON에는 정수 ID가 아닌 문자열 키만 직렬화되는지 검증
            GameObject charGo = new GameObject("TestChar_VolcanoSave");
            createdObjects.Add(charGo);
            Character character = charGo.AddComponent<Character>();
            character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveStaminaCost = 4 });
            Player player = new Player(character);

            GameObject gsmGo = new GameObject("TestGSM_VolcanoSave");
            createdObjects.Add(gsmGo);
            GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
            typeof(GameSceneManager).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, gsm);
            gsm.player = player;
            gsm.SetInDungeonState(true);

            GameObject rmGo = new GameObject("TestRunManager_VolcanoSave");
            createdObjects.Add(rmGo);
            RunManager runManager = rmGo.AddComponent<RunManager>();
            runManager.exploreMapManager = exploreMgr;
            runManager.currentMapName = expectedVolcanoKey;
            runManager.currentExploreNode = exploreMgr.MapData.floors[0].nodes[0];

            Assert.IsTrue(SaveSystem.TrySaveGame(runManager, testSaveSlot));
            string savePath = Path.Combine(Application.persistentDataPath, $"save_{testSaveSlot}.json");
            string rawJson = File.ReadAllText(savePath, Encoding.UTF8);
            StringAssert.Contains("\"currentMapName\": \"VolcanoMod:Volcano\"", rawJson);
            StringAssert.Contains("\"locationType\": \"VolcanoMod:Volcano\"", rawJson);

            Assert.IsTrue(SaveSystem.TryLoadGameData(testSaveSlot, out RunSaveData loaded, forceReload: true));
            Assert.AreEqual(expectedVolcanoKey, loaded.currentMapName);
            Assert.AreEqual(expectedVolcanoKey, loaded.exploreMapData.floors[0].nodes[0].encounterData.locationType);

            // 5. 유저 모드 제거 시뮬레이션: 고아 지역 ID 감지(ValidateSaveOrphans) + 안전 폴백(RestoreRunData & StageManager.ResolveMapData)
            LocationTypeRegistry.Reset();
            SaveOrphanValidationResult orphanReport = SaveSystem.ValidateSaveOrphans(
                loaded,
                loadedModIds: new[] { "Core" },
                cardDb: new Dictionary<string, CardData>(),
                relicDb: new Dictionary<string, RelicData>(),
                starterKitDb: new Dictionary<string, StarterKitData>(),
                battleDb: new Dictionary<string, BattleData>(),
                interactableDb: new Dictionary<string, InteractableData>(),
                dropTableDb: new Dictionary<string, DropTableData>(),
                mapExistsChecker: _ => true);

            Assert.IsTrue(orphanReport.HasOrphans);
            CollectionAssert.Contains(orphanReport.MissingLocationIds, expectedVolcanoKey);
            StringAssert.Contains("지역 데이터", orphanReport.BuildWarningMessage());

            GameObject rmFallbackGo = new GameObject("TestRunManager_OrphanFallback");
            createdObjects.Add(rmFallbackGo);
            RunManager fallbackRunManager = rmFallbackGo.AddComponent<RunManager>();
            fallbackRunManager.exploreMapManager = new ExploreMapManager();

            LogAssert.Expect(LogType.Warning, new Regex("미등록 고아 지역 ID"));
            LogAssert.Expect(LogType.Warning, new Regex("미등록 고아 지역 ID"));
            SaveSystem.RestoreRunData(loaded, fallbackRunManager);

            Assert.AreEqual(LocationTypeRegistry.DefaultLocationKey, fallbackRunManager.currentMapName,
                "미등록 고아 지역 ID는 기본 지역('Temple')으로 안전 폴백되어야 합니다.");
            Assert.AreEqual(LocationTypeRegistry.DefaultLocationKey, fallbackRunManager.currentExploreNode.encounterData.locationType,
                "탐험 노드의 미등록 고아 지역 ID도 기본 지역('Temple')으로 안전 폴백되어야 합니다.");

            // 번들이 없는 미등록 지역 조회 시에도 기본 지역 번들(templeMap)로 안전 폴백
            LogAssert.Expect(LogType.Warning, new Regex("기본 지역\\('Temple'\\) 번들로 폴백"));
            MapDataSO orphanMapFallback = StageManager.ResolveMapData("RemovedMod:Abyss", EncountType.Battle, stageSeed: 42, logDiagnostics: true);
            Assert.AreSame(templeMap, orphanMapFallback);
        }
        finally
        {
            SaveSystem.DeleteSaveFile(testSaveSlot);
            loader.BattleDatabase.Clear();
            foreach (var kvp in backupBattles) loader.BattleDatabase[kvp.Key] = kvp.Value;
            LocationTypeRegistry.Reset();
            LocalizationManager.Clear();
            LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                if (createdObjects[i] != null) UnityEngine.Object.DestroyImmediate(createdObjects[i]);
            }
            if (Directory.Exists(tempModsRoot))
            {
                Directory.Delete(tempModsRoot, true);
            }
        }
    }
}
