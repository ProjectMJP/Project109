using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 카드 [100]([P1-01]) 탐험 맵 1층 고정 전투·대장간(Forge) 배치·진엔딩 열쇠 안개 관통 마커 및
/// WeaponClass 단일 기준 보상 풀·클리어 기록 정합성 단위 테스트입니다.
/// </summary>
public class ExploreMapAndWeaponClassTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private const int TestSaveSlot = 97;

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticSingleton<GameItemRewardManager>("instance", null);
        SetStaticSingleton<GameSceneManager>("instance", null);
        SetStaticSingleton<RunManager>("instance", null);
        WeaponClassRegistry.Reset();
        LocalizationManager.Clear();
        LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
    }

    private static void SetStaticSingleton<T>(string propertyName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value);
            return;
        }

        FieldInfo field = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            ?? typeof(T).GetField(propertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    [Test]
    public void ExploreMapManager_GenerateMap_GuaranteesFloor1NormalBattleAndPlacesForgeInBothSections()
    {
        ExploreMapManager manager = new ExploreMapManager();

        for (int trial = 0; trial < 10; trial++)
        {
            manager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: false);

            Assert.IsNotNull(manager.MapData);
            Assert.AreEqual(15, manager.MapData.floors.Count);

            // 0층: 축복 제단
            Assert.AreEqual(1, manager.MapData.floors[0].nodes.Count);
            Assert.AreEqual(EncountType.None, manager.MapData.floors[0].nodes[0].encounterData.encountType);

            // 1층: 모든 노드가 고정 일반 전투(Battle) 보장
            Assert.GreaterOrEqual(manager.MapData.floors[1].nodes.Count, 3);
            foreach (ExploreNode floor1Node in manager.MapData.floors[1].nodes)
            {
                Assert.AreEqual(EncountType.Battle, floor1Node.encounterData.encountType,
                    $"1층 노드(index={floor1Node.index})가 일반 전투가 아닌 {floor1Node.encounterData.encountType}으로 덮어쓰였습니다.");
            }

            // 7층·13층: 망각의 샘(Restore), 14층: 보스
            Assert.AreEqual(EncountType.Restore, manager.MapData.floors[7].nodes[0].encounterData.encountType);
            foreach (ExploreNode floor13Node in manager.MapData.floors[13].nodes)
            {
                Assert.AreEqual(EncountType.Restore, floor13Node.encounterData.encountType);
            }
            Assert.AreEqual(EncountType.Boss, manager.MapData.floors[14].nodes[0].encounterData.encountType);

            // 반구간(2~6층, 8~12층) 각각에 Forge(대장간) 노드가 1개 이상 배치되어야 함
            int section0ForgeCount = 0;
            for (int f = 2; f <= 6; f++)
            {
                foreach (ExploreNode node in manager.MapData.floors[f].nodes)
                {
                    if (node.encounterData.encountType == EncountType.Forge)
                    {
                        section0ForgeCount++;
                        Assert.AreEqual("Forge_Altar_Data", node.encounterData.interactableDataId);
                    }
                }
            }

            int section1ForgeCount = 0;
            for (int f = 8; f <= 12; f++)
            {
                foreach (ExploreNode node in manager.MapData.floors[f].nodes)
                {
                    if (node.encounterData.encountType == EncountType.Forge)
                    {
                        section1ForgeCount++;
                        Assert.AreEqual("Forge_Altar_Data", node.encounterData.interactableDataId);
                    }
                }
            }

            Assert.AreEqual(1, section0ForgeCount, "전반 구간(2~6층)에 대장간(Forge) 노드가 정확히 1개 배치되어야 합니다.");
            Assert.AreEqual(1, section1ForgeCount, "후반 구간(8~12층)에 대장간(Forge) 노드가 정확히 1개 배치되어야 합니다.");
        }
    }

    [Test]
    public void ExploreMapManager_TruthKeyNodes_PersistInJsonAndShowGlobalMarkerThroughFog()
    {
        ExploreMapManager manager = new ExploreMapManager();
        manager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true);

        ExploreNode emeraldNode = null;
        ExploreNode sapphireNode = null;

        for (int f = 0; f < manager.MapData.floors.Count; f++)
        {
            foreach (ExploreNode node in manager.MapData.floors[f].nodes)
            {
                if (node.truthKeyType == TruthKeyType.Emerald) emeraldNode = node;
                if (node.truthKeyType == TruthKeyType.Sapphire) sapphireNode = node;
            }
        }

        Assert.IsNotNull(emeraldNode, "진엔딩 열쇠 활성화 시 에메랄드 열쇠(강화 엘리트) 노드가 지정되어야 합니다.");
        Assert.AreEqual(EncountType.Elite, emeraldNode.encounterData.encountType);
        Assert.IsTrue(emeraldNode.bypassFogOfWar);
        Assert.IsTrue(emeraldNode.ShouldShowGlobalMarker);

        Assert.IsNotNull(sapphireNode, "진엔딩 열쇠 활성화 시 사파이어 열쇠(보물 상자) 노드가 지정되어야 합니다.");
        Assert.AreEqual(EncountType.SecretBox, sapphireNode.encounterData.encountType);
        Assert.IsTrue(sapphireNode.bypassFogOfWar);
        Assert.IsTrue(sapphireNode.ShouldShowGlobalMarker);

        // JSON 직렬화 왕복 보존 검증
        string json = JsonUtility.ToJson(manager.MapData);
        ExploreMapData restored = JsonUtility.FromJson<ExploreMapData>(json);
        ExploreNode restoredEmerald = restored.floors[emeraldNode.floor].nodes[emeraldNode.index];
        Assert.AreEqual(TruthKeyType.Emerald, restoredEmerald.truthKeyType);
        Assert.IsTrue(restoredEmerald.bypassFogOfWar);

        // 안개(isRevealed == false) 상태에서도 ExploreNodeUI가 전역 열쇠 마커를 노출하는지 검증
        GameObject nodePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/ExploreMap/IncountNode.prefab");
        Assert.IsNotNull(nodePrefab, "IncountNode.prefab을 찾을 수 없습니다.");

        GameObject uiGo = Track(UnityEngine.Object.Instantiate(nodePrefab));
        ExploreNodeUI nodeUI = uiGo.GetComponent<ExploreNodeUI>();
        Assert.IsNotNull(nodeUI);

        restoredEmerald.isRevealed = false;
        nodeUI.InitExploreNodeUI(restoredEmerald);
        Assert.IsTrue(nodeUI.ExploreNodeUICoverObject.activeSelf, "미공개 열쇠 노드는 안개 커버가 유지되어야 합니다.");
        Assert.IsTrue(nodeUI.IsGlobalKeyMarkerVisible, "안개 너머 열쇠 노드는 전역 마커가 상시 노출되어야 합니다.");
    }

    [Test]
    public void GameItemRewardManager_WeaponClassIsolation_FiltersCardsAndNeverLeaksOtherClasses()
    {
        GameObject rewardGo = Track(new GameObject("TestRewardManager_WeaponClass"));
        GameItemRewardManager rewardManager = rewardGo.AddComponent<GameItemRewardManager>();

        var cardDb = new Dictionary<string, CardData>
        {
            ["sword_slash"] = new CardData
            {
                cardName = "sword_slash",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { "Sword" }
            },
            ["dagger_stab"] = new CardData
            {
                cardName = "dagger_stab",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { "Dagger" }
            },
            ["common_guard"] = new CardData
            {
                cardName = "common_guard",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            }
        };

        var dropTableDb = new Dictionary<string, DropTableData>
        {
            ["Dynamic_Card_Table"] = new DropTableData
            {
                dropTableID = "Dynamic_Card_Table",
                commonWeight = 100,
                allowedWeaponClasses = new List<string>()
            },
            ["Bow_Only_Table"] = new DropTableData
            {
                dropTableID = "Bow_Only_Table",
                commonWeight = 100,
                allowedWeaponClasses = new List<string> { "Bow" }
            }
        };

        rewardManager.InitializeDatabases(cardDb, new Dictionary<string, RelicData>(), dropTableDb);

        // Sword 무기군 추첨 시 Dagger 카드가 절대 등장하지 않아야 함
        for (int i = 0; i < 30; i++)
        {
            CardData picked = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", "Sword");
            Assert.IsNotNull(picked);
            Assert.AreNotEqual("dagger_stab", picked.cardName, "Sword 무기군 보상 풀에 Dagger 카드가 누수되었습니다.");
        }

        // Dagger 무기군 추첨 시 Sword 카드가 절대 등장하지 않아야 함
        for (int i = 0; i < 30; i++)
        {
            CardData picked = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", "Dagger");
            Assert.IsNotNull(picked);
            Assert.AreNotEqual("sword_slash", picked.cardName, "Dagger 무기군 보상 풀에 Sword 카드가 누수되었습니다.");
        }

        // 해당 무기군(Bow) 전용 테이블에 카드가 없을 때 타 무기군 카드로 누수 폴백하지 않고 null 반환
        CardData bowPicked = rewardManager.GetRandomCardDataByDropTable("Bow_Only_Table", "Bow");
        Assert.IsNull(bowPicked, "매칭 카드가 없는 무기군 풀은 타 무기군 카드로 누수 폴백하지 않아야 합니다.");
    }

    [Test]
    public void Player_ClearedWeaponClasses_PersistsViaSaveSystemAndEvaluatesTruthKeyUnlock()
    {
        GameObject charGo = Track(new GameObject("TestPlayerChar_WeaponClear"));
        Character character = charGo.AddComponent<Character>();
        character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveStaminaCost = 4 });
        Player player = new Player(character);

        Assert.IsFalse(player.MarkWeaponClassCleared(WeaponClassRegistry.CommonKey));
        Assert.IsTrue(player.MarkWeaponClassCleared("Sword"));
        Assert.IsTrue(player.MarkWeaponClassCleared("Dagger"));
        Assert.IsTrue(player.HasClearedWeaponClass("Sword"));
        Assert.IsTrue(player.HasClearedWeaponClass("Dagger"));
        Assert.IsFalse(player.HasClearedWeaponClass("Bow"));

        // GameSceneManager에 바인딩해 세이브·로드 왕복 검증
        GameObject gsmGo = Track(new GameObject("TestGameSceneManager_WeaponClear"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        gsm.player = player;

        SaveSystem.SaveGame(null, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        CollectionAssert.Contains(loaded.clearedWeaponClasses, "Sword");
        CollectionAssert.Contains(loaded.clearedWeaponClasses, "Dagger");

        Player restoredPlayer = new Player(character);
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);
        Assert.IsTrue(restoredPlayer.HasClearedWeaponClass("Sword"));
        Assert.IsTrue(restoredPlayer.HasClearedWeaponClass("Dagger"));
    }

    [Test]
    public void ExploreMapManager_FogOfWar_RevealsCurrentFloorPlusThreeFloorsAhead_AndMidFloor()
    {
        ExploreMapManager manager = new ExploreMapManager();
        manager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: false);

        // 0층 기준 현재 층(0층) + 앞 3층(1, 2, 3층) 및 중간 거점(7층)만 공개되어야 함
        for (int f = 0; f < manager.MapData.floors.Count; f++)
        {
            bool expectedInitialReveal = (f <= 3) || (f == 7);
            foreach (ExploreNode node in manager.MapData.floors[f].nodes)
            {
                Assert.AreEqual(expectedInitialReveal, node.isRevealed,
                    $"초기 시야(0층, 앞 3층) 불일치: Floor {f}, Index {node.index}");
            }
        }

        // 1층 이동 시 앞 3층(2, 3, 4층)까지 공개되고 5층은 여전히 안개 상태여야 함
        manager.RevealNodesByFloor(1, 3);
        foreach (ExploreNode node in manager.MapData.floors[4].nodes)
        {
            Assert.IsTrue(node.isRevealed, "1층 이동 후 앞 3층에 해당하는 4층 노드가 공개되어야 합니다.");
        }
        foreach (ExploreNode node in manager.MapData.floors[5].nodes)
        {
            Assert.IsFalse(node.isRevealed, "1층 이동 후 시야 밖인 5층 노드는 미공개 상태를 유지해야 합니다.");
        }
    }

    [Test]
    public void ExploreMapUI_FoggedNodesHideBaseIcon_DimFoggedFutureEdges_AndDebugToggleRestoresWithoutMutation()
    {
        // 테스트용 RunManager + ExploreMapData 구성
        GameObject runGo = Track(new GameObject("TestRunManager_128"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticSingleton<RunManager>("instance", runManager);
        runManager.exploreMapManager = new ExploreMapManager();
        runManager.currentStage = new StageManager();
        runManager.currentStage.currentMapState = MapState.None;

        ExploreMapData mapData = new ExploreMapData();

        ExploreFloorData f0 = new ExploreFloorData();
        ExploreNode n00 = new ExploreNode(0, 0) { isRevealed = true, isVisited = true };
        n00.nextNodeIndices.Add(0);
        n00.nextNodeIndices.Add(1);
        f0.nodes.Add(n00);

        ExploreFloorData f1 = new ExploreFloorData();
        ExploreNode n10 = new ExploreNode(1, 0) { isRevealed = true, isVisited = true };
        n10.nextNodeIndices.Add(0);
        ExploreNode n11 = new ExploreNode(1, 1) { isRevealed = true, isVisited = false };
        n11.nextNodeIndices.Add(1);
        f1.nodes.Add(n10);
        f1.nodes.Add(n11);

        ExploreFloorData f2 = new ExploreFloorData();
        ExploreNode n20 = new ExploreNode(2, 0) { isRevealed = true, isVisited = false };
        n20.nextNodeIndices.Add(0);
        ExploreNode n21 = new ExploreNode(2, 1) { isRevealed = false, isVisited = false };
        n21.encounterData.encountType = EncountType.Forge;
        f2.nodes.Add(n20);
        f2.nodes.Add(n21);

        ExploreFloorData f3 = new ExploreFloorData();
        ExploreNode n30 = new ExploreNode(3, 0) { isRevealed = false, isVisited = false };
        n30.nextNodeIndices.Add(0);
        f3.nodes.Add(n30);

        ExploreFloorData f4 = new ExploreFloorData();
        ExploreNode n40 = new ExploreNode(4, 0) { isRevealed = false, isVisited = false };
        f4.nodes.Add(n40);

        mapData.floors.Add(f0);
        mapData.floors.Add(f1);
        mapData.floors.Add(f2);
        mapData.floors.Add(f3);
        mapData.floors.Add(f4);

        runManager.exploreMapManager.RestoreMapData(mapData);
        runManager.currentExploreNode = n10;
        runManager.currentExploreMapFloor = 1;

        // UI 계층 구성
        GameObject canvasGo = Track(new GameObject("TestCanvas_128", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        GameObject mapUiGo = Track(new GameObject("TestExploreMapUI_128", typeof(RectTransform)));
        mapUiGo.transform.SetParent(canvasGo.transform, false);
        ExploreMapUI mapUI = mapUiGo.AddComponent<ExploreMapUI>();

        GameObject viewLayout = Track(new GameObject("ViewLayout", typeof(RectTransform), typeof(HorizontalLayoutGroup)));
        viewLayout.transform.SetParent(mapUiGo.transform, false);
        GameObject arrowObjects = Track(new GameObject("ArrowObjects", typeof(RectTransform)));
        arrowObjects.transform.SetParent(mapUiGo.transform, false);
        GameObject vlgPrefab = Track(new GameObject("VlgPrefab", typeof(RectTransform), typeof(VerticalLayoutGroup)));
        GameObject arrowLinePrefab = Track(new GameObject("ArrowLinePrefab", typeof(RectTransform), typeof(Image)));

        GameObject nodePrefab = Track(new GameObject("NodePrefab", typeof(RectTransform), typeof(Image), typeof(ExploreNodeUI)));
        ExploreNodeUI prefabNodeUI = nodePrefab.GetComponent<ExploreNodeUI>();
        GameObject coverObj = new GameObject("Cover", typeof(RectTransform), typeof(Image));
        coverObj.transform.SetParent(nodePrefab.transform, false);
        GameObject hoverObj = new GameObject("Hover", typeof(RectTransform), typeof(Image));
        hoverObj.transform.SetParent(nodePrefab.transform, false);
        GameObject curRingObj = new GameObject("CurrentRing", typeof(RectTransform), typeof(Image));
        curRingObj.transform.SetParent(nodePrefab.transform, false);
        prefabNodeUI.ExploreNodeUICoverObject = coverObj;
        prefabNodeUI.ExploreNodeUIHighlightCircleObject = hoverObj;
        prefabNodeUI.ExploreNodeUICurrentHighlightCircleObject = curRingObj;

        GameObject debugTextGo = Track(new GameObject("DebugBtnText", typeof(RectTransform), typeof(TextMeshProUGUI)));
        debugTextGo.transform.SetParent(mapUiGo.transform, false);
        TextMeshProUGUI debugBtnText = debugTextGo.GetComponent<TextMeshProUGUI>();

        SetPrivateField(mapUI, "ViewLayout", viewLayout);
        SetPrivateField(mapUI, "ArrowObjects", arrowObjects);
        SetPrivateField(mapUI, "ExploreMapVerticalLayoutPrefab", vlgPrefab);
        SetPrivateField(mapUI, "ArrowLinePrefab", arrowLinePrefab);
        SetPrivateField(mapUI, "NodePrefab", nodePrefab);
        SetPrivateField(mapUI, "debugRevealAllButtonText", debugBtnText);

        mapUI.CreateExploreMap(mapData.floors.Count);

        ExploreNodeUI ui20 = mapUI.MapNodes[2][0];
        ExploreNodeUI ui21 = mapUI.MapNodes[2][1];
        ExploreNodeUI ui30 = mapUI.MapNodes[3][0];
        ExploreNodeUI ui40 = mapUI.MapNodes[4][0];

        // 1. 정상 표시 규칙: 미공개 노드(ui21, ui30, ui40)는 본체 이미지가 비활성화되어 반투명 커버 뒤로 아이콘/대장간 틴트가 비치지 않아야 함
        Assert.IsTrue(ui20.IsVisualRevealed);
        Assert.IsTrue(ui20.GetComponent<Image>().enabled);
        Assert.IsFalse(ui20.ExploreNodeUICoverObject.activeSelf);

        Assert.IsFalse(ui21.IsVisualRevealed);
        Assert.IsFalse(ui21.GetComponent<Image>().enabled, "미공개 도달불가 노드는 반투명 커버 뒤 아이콘 누수를 막기 위해 본체 Image가 비활성화되어야 합니다.");
        Assert.IsTrue(ui21.ExploreNodeUICoverObject.activeSelf);

        Assert.IsFalse(ui30.IsVisualRevealed);
        Assert.IsFalse(ui30.GetComponent<Image>().enabled);
        Assert.IsTrue(ui30.ExploreNodeUICoverObject.activeSelf);
        ui30.OnPointerEnter(null);
        Assert.IsFalse(ui30.ExploreNodeUIHighlightCircleObject.activeSelf, "안개에 가려진 미래 노드는 호버 링이 활성화되지 않아야 합니다.");

        // 미공개 노드로 향하는 미래 경로 선(n20->n30, n30->n40)은 밝은 흰색(0.85)이 아닌 안개 감쇠 색상이어야 함
        Image[] edges = arrowObjects.GetComponentsInChildren<Image>(true);
        Assert.AreEqual(6, edges.Length);
        Color foggedEdgeColor = new Color(0.45f, 0.45f, 0.50f, 0.35f);
        Color futureEdgeColor = new Color(0.85f, 0.85f, 0.85f, 0.85f);
        Assert.AreEqual(foggedEdgeColor, edges[4].color, "미공개 노드로 연결된 미래 경로 선(n20->n30)은 밝은 흰색으로 강조되지 않아야 합니다.");
        Assert.AreEqual(foggedEdgeColor, edges[5].color, "미공개 노드 간 경로 선(n30->n40)은 밝은 흰색으로 강조되지 않아야 합니다.");

        // 2. 디버그 전체 맵 표시 ON: 모든 노드와 경로가 공개되되 원본 NodeData.isRevealed는 오염되지 않아야 함
        mapUI.ToggleDebugRevealAll();
        Assert.IsTrue(mapUI.IsDebugRevealAllEnabled);
        Assert.AreEqual("디버그: 시야 규칙 복구", debugBtnText.text);

        Assert.IsTrue(ui21.IsVisualRevealed);
        Assert.IsTrue(ui21.GetComponent<Image>().enabled);
        Assert.IsFalse(ui21.ExploreNodeUICoverObject.activeSelf);
        Assert.IsTrue(ui30.IsVisualRevealed);
        Assert.IsTrue(ui30.GetComponent<Image>().enabled);
        Assert.IsFalse(ui30.ExploreNodeUICoverObject.activeSelf);
        Assert.IsTrue(ui40.IsVisualRevealed);
        Assert.IsFalse(ui40.ExploreNodeUICoverObject.activeSelf);
        Assert.AreEqual(futureEdgeColor, edges[4].color);
        Assert.AreEqual(futureEdgeColor, edges[5].color);

        Assert.IsFalse(n21.isRevealed, "디버그 전체 맵 표시가 원본 ExploreNode.isRevealed 데이터를 오염시키면 안 됩니다.");
        Assert.IsFalse(n30.isRevealed, "디버그 전체 맵 표시가 원본 ExploreNode.isRevealed 데이터를 오염시키면 안 됩니다.");
        Assert.IsFalse(n40.isRevealed, "디버그 전체 맵 표시가 원본 ExploreNode.isRevealed 데이터를 오염시키면 안 됩니다.");

        // 3. 디버그 전체 맵 표시 OFF: 현재 표시 규칙으로 즉시 복구되어야 함
        mapUI.ToggleDebugRevealAll();
        Assert.IsFalse(mapUI.IsDebugRevealAllEnabled);
        Assert.AreEqual("디버그: 전체 맵 보기", debugBtnText.text);

        Assert.IsFalse(ui21.IsVisualRevealed);
        Assert.IsFalse(ui21.GetComponent<Image>().enabled);
        Assert.IsTrue(ui21.ExploreNodeUICoverObject.activeSelf);
        Assert.IsFalse(ui30.IsVisualRevealed);
        Assert.IsFalse(ui30.GetComponent<Image>().enabled);
        Assert.IsTrue(ui30.ExploreNodeUICoverObject.activeSelf);
        Assert.IsFalse(ui40.IsVisualRevealed);
        Assert.IsTrue(ui40.ExploreNodeUICoverObject.activeSelf);
        Assert.AreEqual(foggedEdgeColor, edges[4].color);
        Assert.AreEqual(foggedEdgeColor, edges[5].color);
    }

    [Test]
    public void ExploreMapPrefab_HasBottomRightSymmetricCloseButton_AndDebugRevealToggleBinding()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/NPC/Map/ExploreMap.prefab");
        Assert.IsNotNull(prefab, "ExploreMap.prefab을 찾을 수 없습니다.");

        ExploreMapUI mapUI = prefab.GetComponent<ExploreMapUI>();
        Assert.IsNotNull(mapUI);

        Button closeBtn = GetPrivateField<Button>(mapUI, "closeButton");
        Button debugBtn = GetPrivateField<Button>(mapUI, "debugRevealAllButton");
        TMP_Text debugBtnText = GetPrivateField<TMP_Text>(mapUI, "debugRevealAllButtonText");

        Assert.IsNotNull(closeBtn, "ExploreMapUI.closeButton 직렬화 바인딩이 누락되었습니다.");
        Assert.IsNotNull(debugBtn, "ExploreMapUI.debugRevealAllButton 직렬화 바인딩이 누락되었습니다.");
        Assert.IsNotNull(debugBtnText, "ExploreMapUI.debugRevealAllButtonText 직렬화 바인딩이 누락되었습니다.");

        // 닫기 버튼: 아이콘(RawImage) 제거, "닫기" 텍스트 버튼, 루트 우하단 (-36, 28), (220, 64) 1:1 대칭 스왑 슬롯 배치 확인
        Assert.IsNull(closeBtn.GetComponentInChildren<RawImage>(true), "닫기 버튼의 기존 아이콘(RawImage)은 제거되어야 합니다.");
        TMP_Text closeLabel = closeBtn.GetComponentInChildren<TMP_Text>(true);
        Assert.IsNotNull(closeLabel, "닫기 버튼에 TMP_Text 라벨이 존재해야 합니다.");
        Assert.AreEqual("닫기", closeLabel.text);
        Assert.AreSame(prefab.transform, closeBtn.transform.parent,
            "ExploreMap CloseUI Button은 TopHUDPanel과 동일한 SafeArea 좌표계에서 1:1 대칭 스왑되도록 루트 직계에 배치되어야 합니다.");

        RectTransform closeRect = closeBtn.GetComponent<RectTransform>();
        Assert.AreEqual(new Vector2(1f, 0f), closeRect.anchorMin);
        Assert.AreEqual(new Vector2(1f, 0f), closeRect.anchorMax);
        Assert.AreEqual(new Vector2(1f, 0f), closeRect.pivot);
        Assert.AreEqual(-36f, closeRect.anchoredPosition.x, 0.01f);
        Assert.AreEqual(28f, closeRect.anchoredPosition.y, 0.01f);
        Assert.AreEqual(220f, closeRect.sizeDelta.x, 0.01f);
        Assert.AreEqual(64f, closeRect.sizeDelta.y, 0.01f);

        UIStyledButton styledClose = closeBtn.GetComponent<UIStyledButton>();
        Assert.IsNotNull(styledClose, "ExploreMap CloseUI Button에 UIStyledButton이 부착되어야 합니다.");
        Assert.AreEqual(UIButtonStyleVariant.Secondary, styledClose.Variant);
        Assert.IsNotNull(closeBtn.GetComponent<Outline>(), "ExploreMap CloseUI Button에 Outline이 부착되어야 합니다.");

        // 디버그 토글 버튼 활성 및 초기 라벨 확인
        Assert.IsTrue(debugBtn.gameObject.activeSelf);
        Assert.AreEqual("디버그: 전체 맵 보기", debugBtnText.text);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"필드 '{fieldName}'를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string fieldName) where T : class
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"필드 '{fieldName}'를 찾을 수 없습니다.");
        return field.GetValue(target) as T;
    }

    [Test]
    public void ExploreMapManager_200SeedSweep_AllNodesReachableAndValidGraph()
    {
        ExploreMapManager manager = new ExploreMapManager();
        for (int seed = 1; seed <= 250; seed++)
        {
            manager.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true, runSeedOverride: seed);
            Assert.AreEqual(seed, manager.CurrentRunSeed);
            Assert.AreEqual(seed, manager.MapData.runSeed);
            Assert.IsTrue(
                ExploreMapManager.ValidateGraphReachability(manager.MapData, out string diagnosticError),
                $"runSeed={seed} 그래프 도달성 검증 실패: {diagnosticError}");

            for (int f = 0; f < manager.MapData.floors.Count; f++)
            {
                List<ExploreNode> nodes = manager.MapData.floors[f].nodes;
                for (int n = 0; n < nodes.Count; n++)
                {
                    Assert.AreNotEqual(0, nodes[n].encounterData.stageSeed, $"runSeed={seed}, ({f},{n}) stageSeed가 0입니다.");
                }
            }
        }
    }

    [Test]
    public void ExploreMapManager_SameRunSeed_ReproducesIdenticalMapAndDoesNotPolluteUnityRandom()
    {
        const int testRunSeed = 16202026;
        UnityEngine.Random.InitState(98765);
        int expectedUnityNext = UnityEngine.Random.Range(0, 100000);

        UnityEngine.Random.InitState(98765);
        ExploreMapManager managerA = new ExploreMapManager();
        managerA.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true, runSeedOverride: testRunSeed);
        int actualUnityNext = UnityEngine.Random.Range(0, 100000);

        Assert.AreEqual(expectedUnityNext, actualUnityNext, "ExploreMapManager.GenerateMap이 전역 UnityEngine.Random 상태를 오염시키면 안 됩니다.");

        ExploreMapManager managerB = new ExploreMapManager();
        managerB.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true, runSeedOverride: testRunSeed);

        Assert.AreEqual(managerA.MapData.floors.Count, managerB.MapData.floors.Count);
        for (int f = 0; f < managerA.MapData.floors.Count; f++)
        {
            List<ExploreNode> nodesA = managerA.MapData.floors[f].nodes;
            List<ExploreNode> nodesB = managerB.MapData.floors[f].nodes;
            Assert.AreEqual(nodesA.Count, nodesB.Count, $"{f}층 노드 수가 동일해야 합니다.");

            for (int n = 0; n < nodesA.Count; n++)
            {
                ExploreNode a = nodesA[n];
                ExploreNode b = nodesB[n];
                Assert.AreEqual(a.encounterData.encountType, b.encounterData.encountType);
                Assert.AreEqual(a.encounterData.extraEncountType, b.encounterData.extraEncountType);
                Assert.AreEqual(a.encounterData.battleExtraRewardType, b.encounterData.battleExtraRewardType);
                Assert.AreEqual(a.encounterData.battleDataId, b.encounterData.battleDataId);
                Assert.AreEqual(a.encounterData.interactableDataId, b.encounterData.interactableDataId);
                Assert.AreEqual(a.encounterData.stageSeed, b.encounterData.stageSeed);
                Assert.AreEqual(a.truthKeyType, b.truthKeyType);
                CollectionAssert.AreEqual(a.nextNodeIndices, b.nextNodeIndices);
            }
        }
    }

    [Test]
    public void GameItemRewardManager_SameRunSeed_ReproducesCardRelicAndBossRewardsWithoutUnityRandomPollution()
    {
        var cardDb = new Dictionary<string, CardData>();
        for (int i = 0; i < 12; i++)
        {
            string id = $"TestCard_{i:D2}";
            cardDb[id] = new CardData
            {
                cardName = id,
                displayName = id,
                rarity = i % 3 == 0 ? ItemRarity.Rare : ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            };
        }

        var relicDb = new Dictionary<string, RelicData>();
        for (int i = 0; i < 12; i++)
        {
            string id = $"TestRelic_{i:D2}";
            bool isBossRelic = i < 4;
            ItemRarity rarity = isBossRelic ? ItemRarity.Unique : (i < 7 ? ItemRarity.Unique : (i < 10 ? ItemRarity.Rare : ItemRarity.Common));
            relicDb[id] = new RelicData
            {
                relicName = id,
                displayName = id,
                rarity = rarity,
                obtainSource = isBossRelic ? ItemObtainSource.BossOnly : ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            };
        }

        GameObject go = Track(new GameObject("RewardManagerDeterminism"));
        GameItemRewardManager rewardManager = go.AddComponent<GameItemRewardManager>();
        rewardManager.InitializeDatabases(cardDb, relicDb, new Dictionary<string, DropTableData>());

        UnityEngine.Random.InitState(54321);
        int expectedUnityNext = UnityEngine.Random.Range(0, 100000);

        UnityEngine.Random.InitState(54321);
        rewardManager.SetRunSeed(777888999);
        List<CardData> cardsA = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        List<RelicData> relicsA = rewardManager.GetUniqueRandomRelics("Default_Relic_Table", 3);
        List<RelicData> bossA = rewardManager.GetBossMixedRelicChoices(2, 1, WeaponClassRegistry.CommonKey);
        int actualUnityNext = UnityEngine.Random.Range(0, 100000);
        Assert.AreEqual(expectedUnityNext, actualUnityNext, "보상 추첨이 전역 UnityEngine.Random을 오염시키면 안 됩니다.");

        rewardManager.SetRunSeed(777888999);
        List<CardData> cardsB = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        List<RelicData> relicsB = rewardManager.GetUniqueRandomRelics("Default_Relic_Table", 3);
        List<RelicData> bossB = rewardManager.GetBossMixedRelicChoices(2, 1, WeaponClassRegistry.CommonKey);

        Assert.AreEqual(cardsA.Count, cardsB.Count);
        for (int i = 0; i < cardsA.Count; i++) Assert.AreEqual(cardsA[i].cardName, cardsB[i].cardName);
        Assert.AreEqual(relicsA.Count, relicsB.Count);
        for (int i = 0; i < relicsA.Count; i++) Assert.AreEqual(relicsA[i].relicName, relicsB[i].relicName);
        Assert.AreEqual(bossA.Count, bossB.Count);
        for (int i = 0; i < bossA.Count; i++) Assert.AreEqual(bossA[i].relicName, bossB[i].relicName);
    }

    [Test]
    public void RandomItemPicker_SeededRngOverload_IsDeterministicAcrossReset()
    {
        var items = new List<string> { "A", "B", "C", "D", "E", "F", "G" };
        var pickerA = new RandomItemPicker<string>(items, new System.Random(162001));
        var pickerB = new RandomItemPicker<string>(items, new System.Random(162001));

        var seqA1 = new List<string>();
        var seqB1 = new List<string>();
        while (pickerA.TryGetNext(out string a)) seqA1.Add(a);
        while (pickerB.TryGetNext(out string b)) seqB1.Add(b);
        CollectionAssert.AreEqual(seqA1, seqB1);

        pickerA.Reset();
        pickerB.Reset();
        var seqA2 = new List<string>();
        var seqB2 = new List<string>();
        while (pickerA.TryGetNext(out string a)) seqA2.Add(a);
        while (pickerB.TryGetNext(out string b)) seqB2.Add(b);
        CollectionAssert.AreEqual(seqA2, seqB2);
    }

    [Test]
    public void SaveSystem_RunSeedAndRewardRollCount_RoundTripContinuesRewardSequenceWithoutRepeatingFloor1()
    {
        const int testRunSeed = 162998877;

        var cardDb = new Dictionary<string, CardData>();
        for (int i = 0; i < 20; i++)
        {
            string id = $"RoundTripCard_{i:D2}";
            cardDb[id] = new CardData
            {
                cardName = id,
                displayName = id,
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            };
        }

        GameObject rewardGo = Track(new GameObject("RewardManager_SaveRoundTrip"));
        GameItemRewardManager rewardManager = rewardGo.AddComponent<GameItemRewardManager>();
        SetStaticSingleton<GameItemRewardManager>("instance", rewardManager);
        rewardManager.InitializeDatabases(cardDb, new Dictionary<string, RelicData>(), new Dictionary<string, DropTableData>());

        // 1. 세이브·로드 없이 연속 진행한 기준 시퀀스 계산 (1층 보상 + 2층 보상)
        rewardManager.SetRunSeed(testRunSeed, 0);
        List<CardData> refFloor1Cards = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        int refFloor1Gold = rewardManager.NextRewardRange(100, 151);
        List<CardData> refFloor2Cards = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        int refFloor2Gold = rewardManager.NextRewardRange(100, 151);
        Assert.AreEqual(4, rewardManager.RewardRollCount);

        // 2. 실제 런 세션 구성 (GameSceneManager + Player + RunManager)
        GameObject charGo = Track(new GameObject("TestPlayerChar_SaveSeed"));
        Character character = charGo.AddComponent<Character>();
        character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveStaminaCost = 4 });
        Player player = new Player(character);

        GameObject gsmGo = Track(new GameObject("TestGameSceneManager_SaveSeed"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        gsm.player = player;
        gsm.SetInDungeonState(true);

        GameObject runGo = Track(new GameObject("TestRunManager_SaveSeed"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticSingleton<RunManager>("instance", runManager);
        runManager.PrepareNewRun(15, runSeedOverride: testRunSeed);

        Assert.AreEqual(testRunSeed, runManager.CurrentRunSeed);
        Assert.AreEqual(testRunSeed, rewardManager.CurrentRewardSeed);
        Assert.AreEqual(0, rewardManager.RewardRollCount);

        // 1층 보상 추첨
        List<CardData> actualFloor1Cards = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        int actualFloor1Gold = rewardManager.NextRewardRange(100, 151);
        Assert.AreEqual(2, rewardManager.RewardRollCount);
        Assert.AreEqual(refFloor1Gold, actualFloor1Gold);
        for (int i = 0; i < refFloor1Cards.Count; i++)
        {
            Assert.AreEqual(refFloor1Cards[i].cardName, actualFloor1Cards[i].cardName);
        }

        // 중간 세이브 저장 및 역직렬화 확인
        Assert.IsTrue(SaveSystem.TrySaveGame(runManager, TestSaveSlot));
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.AreEqual(testRunSeed, loaded.runSeed);
        Assert.AreEqual(2, loaded.rewardRollCount);

        // 시드/카운터를 임의 값으로 오염시킨 뒤 세이브 복원
        rewardManager.SetRunSeed(123456, 0);
        runManager.CurrentRunSeed = 0;
        SaveSystem.RestoreRunData(loaded, runManager);

        Assert.AreEqual(testRunSeed, runManager.CurrentRunSeed);
        Assert.AreEqual(testRunSeed, rewardManager.CurrentRewardSeed);
        Assert.AreEqual(2, rewardManager.RewardRollCount);

        // 2층 보상 추첨: 세이브·로드 후에도 연속 기준 시퀀스(refFloor2)와 정확히 일치하고 1층 보상을 반복하지 않아야 함
        List<CardData> actualFloor2Cards = rewardManager.GetUniqueRandomCards("Default_Card_Table", 4);
        int actualFloor2Gold = rewardManager.NextRewardRange(100, 151);
        Assert.AreEqual(4, rewardManager.RewardRollCount);
        Assert.AreEqual(refFloor2Gold, actualFloor2Gold);
        for (int i = 0; i < refFloor2Cards.Count; i++)
        {
            Assert.AreEqual(refFloor2Cards[i].cardName, actualFloor2Cards[i].cardName);
        }

        bool identicalToFloor1 = actualFloor1Cards.Count == actualFloor2Cards.Count;
        for (int i = 0; identicalToFloor1 && i < actualFloor1Cards.Count; i++)
        {
            if (actualFloor1Cards[i].cardName != actualFloor2Cards[i].cardName)
            {
                identicalToFloor1 = false;
            }
        }
        Assert.IsFalse(identicalToFloor1, "중간 세이브·로드 후 보상 RNG가 0번 스텝으로 초기화되어 1층 카드 보상을 반복하면 안 됩니다.");

        // PendingRewardCoordinator 골드 범위 추첨의 결정론 및 전역 UnityEngine.Random 비오염 검증
        ExploreNode goldBattleNode = new ExploreNode(2, 0);
        goldBattleNode.encounterData.encountType = EncountType.Battle;
        goldBattleNode.encounterData.battleExtraRewardType = BattleExtraRewardType.Gold;
        goldBattleNode.encounterData.stageSeed = 777111;

        var sessionA = new PendingRewardSession();
        var coordA = new PendingRewardCoordinator(() => sessionA, () => sessionA, () => goldBattleNode, null, null);
        var sessionB = new PendingRewardSession();
        var coordB = new PendingRewardCoordinator(() => sessionB, () => sessionB, () => goldBattleNode, null, null);

        UnityEngine.Random.InitState(314159);
        int expectedUnityNext = UnityEngine.Random.Range(0, 100000);

        UnityEngine.Random.InitState(314159);
        rewardManager.SetRunSeed(testRunSeed, 10);
        coordA.PopulateBattleVictoryRewards();
        int actualUnityNext = UnityEngine.Random.Range(0, 100000);
        Assert.AreEqual(expectedUnityNext, actualUnityNext, "PendingRewardCoordinator 골드 추첨이 전역 UnityEngine.Random을 오염시키면 안 됩니다.");

        rewardManager.SetRunSeed(testRunSeed, 10);
        coordB.PopulateBattleVictoryRewards();
        Assert.AreEqual(sessionA.entries[0].amount, sessionB.entries[0].amount, "동일 runSeed+rollCount에서 전투 추가 골드 보상이 동일하게 재현되어야 합니다.");
    }

    [Test]
    public void DictionaryInsertionOrder_GameItemRewardManagerAndExploreMapManager_ProduceIdenticalResults()
    {
        const int testRunSeed = 162445566;

        // 1. GameItemRewardManager: 정순 vs 역순 삽입 Dictionary 비교
        var cardForward = new Dictionary<string, CardData>();
        var cardReverse = new Dictionary<string, CardData>();
        var relicForward = new Dictionary<string, RelicData>();
        var relicReverse = new Dictionary<string, RelicData>();

        for (int i = 0; i < 16; i++)
        {
            string cid = $"OrderCard_{i:D2}";
            cardForward[cid] = new CardData
            {
                cardName = cid,
                rarity = i % 2 == 0 ? ItemRarity.Common : ItemRarity.Rare,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            };

            string rid = $"OrderRelic_{i:D2}";
            bool isBossRelic = i < 4;
            ItemRarity rRarity = isBossRelic ? ItemRarity.Unique : (i < 8 ? ItemRarity.Unique : (i < 12 ? ItemRarity.Rare : ItemRarity.Common));
            relicForward[rid] = new RelicData
            {
                relicName = rid,
                rarity = rRarity,
                obtainSource = isBossRelic ? ItemObtainSource.BossOnly : ItemObtainSource.Standard,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey }
            };
        }

        for (int i = 15; i >= 0; i--)
        {
            string cid = $"OrderCard_{i:D2}";
            cardReverse[cid] = cardForward[cid];
            string rid = $"OrderRelic_{i:D2}";
            relicReverse[rid] = relicForward[rid];
        }

        GameObject goFwd = Track(new GameObject("RewardMgr_OrderFwd"));
        GameItemRewardManager mgrFwd = goFwd.AddComponent<GameItemRewardManager>();
        mgrFwd.InitializeDatabases(cardForward, relicForward, new Dictionary<string, DropTableData>());
        mgrFwd.SetRunSeed(testRunSeed, 0);

        GameObject goRev = Track(new GameObject("RewardMgr_OrderRev"));
        GameItemRewardManager mgrRev = goRev.AddComponent<GameItemRewardManager>();
        mgrRev.InitializeDatabases(cardReverse, relicReverse, new Dictionary<string, DropTableData>());
        mgrRev.SetRunSeed(testRunSeed, 0);

        List<CardData> cardsFwd = mgrFwd.GetUniqueRandomCards("Default_Card_Table", 4);
        List<CardData> cardsRev = mgrRev.GetUniqueRandomCards("Default_Card_Table", 4);
        Assert.AreEqual(cardsFwd.Count, cardsRev.Count);
        for (int i = 0; i < cardsFwd.Count; i++) Assert.AreEqual(cardsFwd[i].cardName, cardsRev[i].cardName);

        List<RelicData> relicsFwd = mgrFwd.GetUniqueRandomRelics("Default_Relic_Table", 3);
        List<RelicData> relicsRev = mgrRev.GetUniqueRandomRelics("Default_Relic_Table", 3);
        Assert.AreEqual(relicsFwd.Count, relicsRev.Count);
        for (int i = 0; i < relicsFwd.Count; i++) Assert.AreEqual(relicsFwd[i].relicName, relicsRev[i].relicName);

        List<RelicData> bossFwd = mgrFwd.GetBossMixedRelicChoices(2, 1, WeaponClassRegistry.CommonKey);
        List<RelicData> bossRev = mgrRev.GetBossMixedRelicChoices(2, 1, WeaponClassRegistry.CommonKey);
        Assert.AreEqual(bossFwd.Count, bossRev.Count);
        for (int i = 0; i < bossFwd.Count; i++) Assert.AreEqual(bossFwd[i].relicName, bossRev[i].relicName);

        // 2. ExploreMapManager: ModLoader BattleDatabase/InteractableDatabase 정순 vs 역순 삽입 비교
        ModLoader loader = ModLoader.Instance;
        var backupBattles = new Dictionary<string, BattleData>(loader.BattleDatabase);
        var backupInteractables = new Dictionary<string, InteractableData>(loader.InteractableDatabase);
        try
        {
            var sampleBattles = new List<BattleData>();
            for (int i = 0; i < 8; i++)
            {
                sampleBattles.Add(new BattleData
                {
                    battleId = $"OrderBattle_{i:D2}",
                    battleLocation = "Temple",
                    encountType = i < 6 ? "Battle" : (i == 6 ? "Elite" : "Boss"),
                    battleAppearLevel = i < 3 ? 1 : (i < 6 ? 2 : 3)
                });
            }

            var sampleEvents = new List<InteractableData>();
            for (int i = 0; i < 6; i++)
            {
                sampleEvents.Add(new InteractableData
                {
                    interactableID = $"OrderEvent_{i:D2}",
                    eventAppearLevels = new List<int> { 1 }
                });
            }

            // 정순 삽입
            loader.BattleDatabase.Clear();
            loader.InteractableDatabase.Clear();
            for (int i = 0; i < sampleBattles.Count; i++) loader.BattleDatabase[sampleBattles[i].ID] = sampleBattles[i];
            for (int i = 0; i < sampleEvents.Count; i++) loader.InteractableDatabase[sampleEvents[i].ID] = sampleEvents[i];

            ExploreMapManager mapFwd = new ExploreMapManager();
            mapFwd.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true, runSeedOverride: testRunSeed);

            // 역순 삽입
            loader.BattleDatabase.Clear();
            loader.InteractableDatabase.Clear();
            for (int i = sampleBattles.Count - 1; i >= 0; i--) loader.BattleDatabase[sampleBattles[i].ID] = sampleBattles[i];
            for (int i = sampleEvents.Count - 1; i >= 0; i--) loader.InteractableDatabase[sampleEvents[i].ID] = sampleEvents[i];

            ExploreMapManager mapRev = new ExploreMapManager();
            mapRev.GenerateMap(15, 1, LocationTypeRegistry.DefaultLocationKey, enableTruthKeysOverride: true, runSeedOverride: testRunSeed);

            Assert.AreEqual(mapFwd.MapData.floors.Count, mapRev.MapData.floors.Count);
            for (int f = 0; f < mapFwd.MapData.floors.Count; f++)
            {
                List<ExploreNode> nodesFwd = mapFwd.MapData.floors[f].nodes;
                List<ExploreNode> nodesRev = mapRev.MapData.floors[f].nodes;
                Assert.AreEqual(nodesFwd.Count, nodesRev.Count);
                for (int n = 0; n < nodesFwd.Count; n++)
                {
                    Assert.AreEqual(nodesFwd[n].encounterData.battleDataId, nodesRev[n].encounterData.battleDataId);
                    Assert.AreEqual(nodesFwd[n].encounterData.interactableDataId, nodesRev[n].encounterData.interactableDataId);
                    Assert.AreEqual(nodesFwd[n].encounterData.stageSeed, nodesRev[n].encounterData.stageSeed);
                }
            }
        }
        finally
        {
            loader.BattleDatabase.Clear();
            foreach (var kvp in backupBattles) loader.BattleDatabase[kvp.Key] = kvp.Value;
            loader.InteractableDatabase.Clear();
            foreach (var kvp in backupInteractables) loader.InteractableDatabase[kvp.Key] = kvp.Value;
        }
    }

    [Test]
    public void ExploreMapManager_ValidateGraphReachability_RejectsCorruptedOrDisconnectedGraphs()
    {
        ExploreMapData BuildValid3FloorMap()
        {
            var data = new ExploreMapData { runSeed = 1 };
            var f0 = new ExploreFloorData();
            var n00 = new ExploreNode(0, 0);
            n00.nextNodeIndices.Add(0);
            n00.nextNodeIndices.Add(1);
            f0.nodes.Add(n00);

            var f1 = new ExploreFloorData();
            var n10 = new ExploreNode(1, 0);
            n10.nextNodeIndices.Add(0);
            var n11 = new ExploreNode(1, 1);
            n11.nextNodeIndices.Add(0);
            f1.nodes.Add(n10);
            f1.nodes.Add(n11);

            var f2 = new ExploreFloorData();
            var n20 = new ExploreNode(2, 0);
            f2.nodes.Add(n20);

            data.floors.Add(f0);
            data.floors.Add(f1);
            data.floors.Add(f2);
            return data;
        }

        // 정상 그래프 통과 확인
        Assert.IsTrue(ExploreMapManager.ValidateGraphReachability(BuildValid3FloorMap(), out string okErr), okErr);

        // 1. out-degree == 0 고립 노드 거부
        ExploreMapData zeroOut = BuildValid3FloorMap();
        zeroOut.floors[1].nodes[0].nextNodeIndices.Clear();
        Assert.IsFalse(ExploreMapManager.ValidateGraphReachability(zeroOut, out string zeroOutErr));
        Assert.IsFalse(string.IsNullOrEmpty(zeroOutErr));

        // 2. in-degree == 0 고립 노드 거부
        ExploreMapData zeroIn = BuildValid3FloorMap();
        zeroIn.floors[0].nodes[0].nextNodeIndices.Remove(1);
        Assert.IsFalse(ExploreMapManager.ValidateGraphReachability(zeroIn, out string zeroInErr));
        Assert.IsFalse(string.IsNullOrEmpty(zeroInErr));

        // 3. 잘못된 다음 노드 인덱스 거부
        ExploreMapData badEdge = BuildValid3FloorMap();
        badEdge.floors[0].nodes[0].nextNodeIndices.Add(99);
        Assert.IsFalse(ExploreMapManager.ValidateGraphReachability(badEdge, out string badEdgeErr));
        Assert.IsFalse(string.IsNullOrEmpty(badEdgeErr));

        // 4. 잘못된 node.floor / node.index 좌표가 있어도 예외 대신 false 반환
        ExploreMapData badCoord = BuildValid3FloorMap();
        badCoord.floors[2].nodes[0].floor = 99;
        badCoord.floors[2].nodes[0].index = 99;
        Assert.IsFalse(ExploreMapManager.ValidateGraphReachability(badCoord, out string badCoordErr));
        Assert.IsFalse(string.IsNullOrEmpty(badCoordErr));

        // 5. 최상층 null 노드 포함 시 예외 대신 false 반환
        ExploreMapData nullTop = BuildValid3FloorMap();
        nullTop.floors[2].nodes[0] = null;
        Assert.IsFalse(ExploreMapManager.ValidateGraphReachability(nullTop, out string nullTopErr));
        Assert.IsFalse(string.IsNullOrEmpty(nullTopErr));
    }

    [Test]
    public void WeaponClassRegistry_BidirectionalMapping_CoreToUserModOrder_NamespaceIsolation_AndLocalization()
    {
        // 1. Reset 직후에는 엔진 불변식 Common(0)만 예약되고 Core 5무기군은 YAML 적재 전 미등록 상태여야 함
        WeaponClassRegistry.Reset();
        Assert.AreEqual(WeaponClassRegistry.CommonId, WeaponClassRegistry.GetId("Common"));
        Assert.AreEqual(WeaponClassRegistry.InvalidId, WeaponClassRegistry.GetId("Sword"),
            "Core 무기군은 C# 하드코딩이 아닌 Core 모드 YAML 적재로 등록되어야 합니다.");
        Assert.AreEqual(string.Empty, WeaponClassRegistry.GetName(9999));

        string tempModsRoot = Path.Combine(Path.GetTempPath(), "P109_WeaponClassesTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            string alphaClassesDir = Path.Combine(tempModsRoot, "AlphaMod", "YAML", "WeaponClasses");
            string alphaLocDir = Path.Combine(tempModsRoot, "AlphaMod", "Localization");
            string betaClassesDir = Path.Combine(tempModsRoot, "BetaMod", "YAML", "WeaponClasses");
            Directory.CreateDirectory(alphaClassesDir);
            Directory.CreateDirectory(alphaLocDir);
            Directory.CreateDirectory(betaClassesDir);

            File.WriteAllText(
                Path.Combine(alphaClassesDir, "alpha_classes.yaml"),
                "entries:\n  - weaponClassId: \"Reaper\"\n    displayName: \"사신\"\n    isPlayable: true\n    sortOrder: 10\n  - weaponClassId: \"Alchemist\"\n    displayName: \"연금술사\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(alphaLocDir, "ko.yaml"),
                "weaponClass.AlphaMod:Reaper.name: \"사신(로컬)\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(alphaLocDir, "en.yaml"),
                "weaponClass.AlphaMod:Reaper.name: \"Reaper (EN)\"\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(betaClassesDir, "beta_classes.yaml"),
                "weaponClasses:\n  - Reaper\n",
                Encoding.UTF8);

            // 2. Core -> 유저 모드 오름차순(AlphaMod -> BetaMod) 결정론 등록
            string coreRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
            ModLoader.LoadWeaponClassesFromPath(Path.Combine(coreRoot, "YAML", "WeaponClasses"), WeaponClassRegistry.CoreModId);
            LocalizationManager.Clear();
            LocalizationManager.LoadFromModDirectory(coreRoot);

            string[] userModDirs = ModLoader.GetSortedUserModDirectories(tempModsRoot);
            for (int i = 0; i < userModDirs.Length; i++)
            {
                string modId = Path.GetFileName(userModDirs[i]);
                ModLoader.LoadWeaponClassesFromPath(Path.Combine(userModDirs[i], "YAML", "WeaponClasses"), modId);
                LocalizationManager.LoadFromModDirectory(userModDirs[i]);
            }

            int commonId = WeaponClassRegistry.GetId("Common");
            int swordId = WeaponClassRegistry.GetId("Sword");
            int daggerId = WeaponClassRegistry.GetId("Dagger");
            int spearId = WeaponClassRegistry.GetId("Spear");
            int gauntletId = WeaponClassRegistry.GetId("Gauntlet");
            int bowId = WeaponClassRegistry.GetId("Bow");
            int alphaReaperId = WeaponClassRegistry.GetId("AlphaMod:Reaper");
            int alphaAlchemistId = WeaponClassRegistry.GetId("AlphaMod:Alchemist");
            int betaReaperId = WeaponClassRegistry.GetId("BetaMod:Reaper");

            Assert.AreEqual(WeaponClassRegistry.CommonId, commonId);
            Assert.AreEqual(swordId, WeaponClassRegistry.GetId("Core:Sword"));
            Assert.Less(commonId, swordId);
            Assert.Less(swordId, daggerId);
            Assert.Less(daggerId, spearId);
            Assert.Less(spearId, gauntletId);
            Assert.Less(gauntletId, bowId);
            Assert.Less(bowId, alphaReaperId);
            Assert.Less(alphaReaperId, alphaAlchemistId);
            Assert.Less(alphaAlchemistId, betaReaperId);

            // 양방향 조회 및 다중 모드 동명("Reaper") 네임스페이스 충돌 격리
            Assert.AreEqual("Sword", WeaponClassRegistry.GetName(swordId));
            Assert.AreEqual("AlphaMod:Reaper", WeaponClassRegistry.GetName(alphaReaperId));
            Assert.AreEqual("BetaMod:Reaper", WeaponClassRegistry.GetName(betaReaperId));
            Assert.AreNotEqual(alphaReaperId, betaReaperId);

            // 모드 컨텍스트 해석: Core 키("Sword") vs 자기 모드 비네임스페이스 키("Reaper")
            Assert.AreEqual("Sword", WeaponClassRegistry.ResolveKeyForMod("AlphaMod", "Sword"));
            Assert.AreEqual("AlphaMod:Reaper", WeaponClassRegistry.ResolveKeyForMod("AlphaMod", "Reaper"));
            Assert.AreEqual("BetaMod:Reaper", WeaponClassRegistry.ResolveKeyForMod("BetaMod", "Reaper"));

            // 3. LocalizationManager.GetOrDefault("weaponClass.<key>.name", fallback) 경유 검증
            LocalizationManager.CurrentLanguage = "ko";
            Assert.AreEqual("검", WeaponClassRegistry.GetDisplayName("Sword"));
            Assert.AreEqual("공용", WeaponClassRegistry.GetDisplayName("Common"));
            Assert.AreEqual("사신(로컬)", WeaponClassRegistry.GetDisplayName("AlphaMod:Reaper"));
            Assert.AreEqual("연금술사", WeaponClassRegistry.GetDisplayName("AlphaMod:Alchemist"));
            Assert.AreEqual("Reaper", WeaponClassRegistry.GetDisplayName("BetaMod:Reaper"));

            LocalizationManager.CurrentLanguage = "en";
            Assert.AreEqual("Sword", WeaponClassRegistry.GetDisplayName("Sword"));
            Assert.AreEqual("Reaper (EN)", WeaponClassRegistry.GetDisplayName("AlphaMod:Reaper"));
        }
        finally
        {
            if (Directory.Exists(tempModsRoot))
            {
                Directory.Delete(tempModsRoot, true);
            }
        }
    }

    [Test]
    public void WeaponClassRegistry_UserModNewClass_RewardPoolCompendiumFilterAndSaveRoundTrip()
    {
        // 1. Core + 유저 모드("ReaperMod") 무기군 등록
        string coreRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
        WeaponClassRegistry.Reset();
        ModLoader.LoadWeaponClassesFromPath(Path.Combine(coreRoot, "YAML", "WeaponClasses"), WeaponClassRegistry.CoreModId);
        LocalizationManager.Clear();
        LocalizationManager.LoadFromModDirectory(coreRoot);

        int reaperId = WeaponClassRegistry.RegisterForMod("ReaperMod", "Reaper", displayName: "사신", isPlayable: true, sortOrder: 10);
        string reaperKey = WeaponClassRegistry.GetName(reaperId);
        Assert.AreEqual("ReaperMod:Reaper", reaperKey);

        // 2. 유저 모드 신규 무기군 보상 풀 격리 및 노출 검증 (GameItemRewardManager)
        var cardDb = new Dictionary<string, CardData>
        {
            ["sword_strike"] = new CardData
            {
                cardName = "sword_strike",
                displayName = "검격",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { "Sword" }
            },
            ["reaper_harvest"] = new CardData
            {
                cardName = "reaper_harvest",
                displayName = "영혼 수확",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { reaperKey }
            }
        };
        var relicDb = new Dictionary<string, RelicData>
        {
            ["reaper_lantern"] = new RelicData
            {
                relicName = "reaper_lantern",
                displayName = "사신의 등불",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { reaperKey }
            },
            ["sword_emblem"] = new RelicData
            {
                relicName = "sword_emblem",
                displayName = "검사의 문장",
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<string> { "Sword" }
            }
        };
        var dropTableDb = new Dictionary<string, DropTableData>
        {
            ["Dynamic_Card_Table"] = new DropTableData { dropTableID = "Dynamic_Card_Table", commonWeight = 100 },
            ["Dynamic_Relic_Table"] = new DropTableData { dropTableID = "Dynamic_Relic_Table", commonWeight = 100 }
        };

        GameObject rewardGo = Track(new GameObject("TestRewardMgr_ModWeaponClass"));
        GameItemRewardManager rewardManager = rewardGo.AddComponent<GameItemRewardManager>();
        rewardManager.InitializeDatabases(cardDb, relicDb, dropTableDb);

        for (int i = 0; i < 20; i++)
        {
            CardData pickedCard = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", reaperKey);
            Assert.IsNotNull(pickedCard);
            Assert.AreEqual("reaper_harvest", pickedCard.cardName);

            RelicData pickedRelic = rewardManager.GetRandomRelicDataByDropTable("Dynamic_Relic_Table", reaperKey);
            Assert.IsNotNull(pickedRelic);
            Assert.AreEqual("reaper_lantern", pickedRelic.relicName);

            CardData swordCard = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", "Sword");
            Assert.AreEqual("sword_strike", swordCard.cardName, "Core 무기군 추첨에 유저 모드 전용 카드가 누수되면 안 됩니다.");
        }

        // 3. 도감 동적 필터 목록 및 CompendiumArchivePanel 노출 검증
        var cardInstances = new List<Card>();
        try
        {
            cardInstances.Add(new Card(cardDb["sword_strike"], null, null, -1));
            cardInstances.Add(new Card(cardDb["reaper_harvest"], null, null, -2));
            var relicList = new List<RelicData> { relicDb["reaper_lantern"], relicDb["sword_emblem"] };

            List<string> filterOptions = CompendiumCatalogService.BuildClassFilterOptions(cardInstances, relicList);
            CollectionAssert.Contains(filterOptions, reaperKey);
            Assert.AreEqual(CompendiumCatalogService.ClassFilterAll, filterOptions[0]);
            Assert.AreEqual(WeaponClassRegistry.CommonKey, filterOptions[filterOptions.Count - 1]);
            Assert.AreEqual("무기군: 사신", CompendiumCatalogService.GetClassFilterLabel(reaperKey));

            GameObject archivePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab");
            Assert.IsNotNull(archivePrefab);
            GameObject archiveGo = Track(UnityEngine.Object.Instantiate(archivePrefab));
            CompendiumArchivePanel archivePanel = archiveGo.GetComponent<CompendiumArchivePanel>();
            Assert.IsNotNull(archivePanel);

            archivePanel.OpenArchive(cardInstances, relicList, CompendiumArchivePanel.CompendiumTab.Cards);
            CollectionAssert.Contains(archivePanel.ClassFilterOptions, reaperKey);

            // 필터 순환으로 유저 모드 무기군에 도달 가능한지 검증
            bool reachedReaper = false;
            for (int step = 0; step < archivePanel.ClassFilterOptions.Count; step++)
            {
                archivePanel.CycleClassFilter();
                if (string.Equals(archivePanel.CurrentClassFilter, reaperKey, StringComparison.OrdinalIgnoreCase))
                {
                    reachedReaper = true;
                    break;
                }
            }
            Assert.IsTrue(reachedReaper, "도감 무기군 필터 순환으로 유저 모드 신규 무기군에 도달할 수 있어야 합니다.");
            Assert.AreEqual(1, archivePanel.CurrentDisplayedCards.Count);
            Assert.AreEqual("reaper_harvest", archivePanel.CurrentDisplayedCards[0].cardData.cardName);
            Assert.AreEqual(1, archivePanel.CurrentDisplayedRelics.Count);
            Assert.AreEqual("reaper_lantern", archivePanel.CurrentDisplayedRelics[0].relicName);
        }
        finally
        {
            for (int i = 0; i < cardInstances.Count; i++) cardInstances[i]?.Dispose();
        }

        // 4. 세이브 왕복(string 키 고정 직렬화) 및 유저 모드 제거 시 고아 ID 방어 검증
        GameObject charGo = Track(new GameObject("TestChar_ModWeaponSave"));
        Character character = charGo.AddComponent<Character>();
        character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveStaminaCost = 4 });
        Player player = new Player(character);
        player.selectedStarterKitId = "reaper_starter";
        player.CurrentWeaponClass = reaperKey;
        Assert.IsTrue(player.MarkWeaponClassCleared(reaperKey));

        GameObject gsmGo = Track(new GameObject("TestGSM_ModWeaponSave"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        gsm.player = player;

        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string rawJson = File.ReadAllText(savePath, Encoding.UTF8);
        StringAssert.Contains("\"currentWeaponClass\": \"ReaperMod:Reaper\"", rawJson, "세이브 JSON에는 int가 아닌 string 무기군 키만 저장되어야 합니다.");
        StringAssert.Contains("\"ReaperMod:Reaper\"", rawJson);

        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.AreEqual(reaperKey, loaded.currentWeaponClass);
        CollectionAssert.Contains(loaded.clearedWeaponClasses, reaperKey);

        // 유저 모드가 살아있는 상태에서 복원 시 정상 유지
        Player restoredWithMod = new Player(character);
        SaveSystem.RestorePlayerData(loaded, restoredWithMod);
        Assert.AreEqual(reaperKey, restoredWithMod.CurrentWeaponClass);
        Assert.IsTrue(restoredWithMod.HasClearedWeaponClass(reaperKey));

        // 유저 모드 제거 시뮬레이션 (Core 무기군만 등록된 상태): 고아 무기군 감지 + 기본 무기군("Sword") 안전 폴백 + 클리어 문자열 무해 보존
        WeaponClassRegistry.Reset();
        ModLoader.LoadWeaponClassesFromPath(Path.Combine(coreRoot, "YAML", "WeaponClasses"), WeaponClassRegistry.CoreModId);

        SaveOrphanValidationResult orphanReport = SaveSystem.ValidateSaveOrphans(
            loaded,
            loadedModIds: new[] { "Core" },
            cardDb: new Dictionary<string, CardData>(),
            relicDb: new Dictionary<string, RelicData>(),
            starterKitDb: new Dictionary<string, StarterKitData>
            {
                ["warrior_starter"] = new StarterKitData { loadoutId = "warrior_starter", weaponClass = "Sword", isDefaultUnlocked = true }
            },
            battleDb: new Dictionary<string, BattleData>(),
            interactableDb: new Dictionary<string, InteractableData>(),
            dropTableDb: new Dictionary<string, DropTableData>(),
            mapExistsChecker: _ => true);

        Assert.IsTrue(orphanReport.HasOrphans);
        Assert.AreEqual("reaper_starter", orphanReport.MissingStarterKitId);
        Assert.AreEqual(reaperKey, orphanReport.MissingWeaponClass);

        Player restoredWithoutMod = new Player(character);
        UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("미등록 고아 무기군"));
        SaveSystem.RestorePlayerData(loaded, restoredWithoutMod);
        Assert.AreEqual(WeaponClassRegistry.DefaultPlayableKey, restoredWithoutMod.CurrentWeaponClass,
            "삭제된 모드의 무기군은 기본 무기군으로 안전 폴백되어야 합니다.");
        Assert.IsTrue(restoredWithoutMod.HasClearedWeaponClass(reaperKey),
            "삭제된 모드의 영구 클리어 기록 문자열은 손실 없이 무해 보존되어야 합니다.");
    }

    [Test]
    public void WeaponClassRegistry_ReRegistration_AllowsExplicitPlayableOverrideTrueToFalse_AndPreservesCommonInvariant()
    {
        WeaponClassRegistry.Reset();

        // 1. 일반/유저 모드 무기군은 재등록 시 isPlayable: true -> false -> true 명시 전환이 가능해야 함
        int reaperId = WeaponClassRegistry.RegisterForMod("OverrideMod", "Reaper", displayName: "사신", isPlayable: true, sortOrder: 10);
        Assert.IsTrue(WeaponClassRegistry.TryGetMetadata(reaperId, out WeaponClassMetadata initialMeta));
        Assert.IsTrue(initialMeta.IsPlayable);
        CollectionAssert.Contains(WeaponClassRegistry.GetPlayableClassKeys(), "OverrideMod:Reaper");

        int overriddenId = WeaponClassRegistry.RegisterForMod("OverrideMod", "Reaper", displayName: "사신(비활성)", isPlayable: false, sortOrder: 10);
        Assert.AreEqual(reaperId, overriddenId);
        Assert.IsTrue(WeaponClassRegistry.TryGetMetadata(reaperId, out WeaponClassMetadata disabledMeta));
        Assert.IsFalse(disabledMeta.IsPlayable, "명시 재등록으로 IsPlayable을 true -> false로 덮어쓸 수 있어야 합니다.");
        Assert.AreEqual("사신(비활성)", disabledMeta.DefaultDisplayName);
        CollectionAssert.DoesNotContain(WeaponClassRegistry.GetPlayableClassKeys(), "OverrideMod:Reaper");

        // 2. GetOrRegister는 이미 등록된 무기군의 IsPlayable(false) 메타데이터를 덮어쓰지 않고 기존 ID만 반환해야 함
        Assert.AreEqual(reaperId, WeaponClassRegistry.GetOrRegister("OverrideMod:Reaper"));
        Assert.IsTrue(WeaponClassRegistry.TryGetMetadata(reaperId, out WeaponClassMetadata preservedMeta));
        Assert.IsFalse(preservedMeta.IsPlayable, "GetOrRegister는 이미 등록된 무기군의 IsPlayable을 true로 되돌리면 안 됩니다.");

        // 3. 다시 true로 복원 가능
        WeaponClassRegistry.RegisterForMod("OverrideMod", "Reaper", isPlayable: true);
        Assert.IsTrue(WeaponClassRegistry.TryGetMetadata(reaperId, out WeaponClassMetadata restoredMeta));
        Assert.IsTrue(restoredMeta.IsPlayable);

        // 4. 엔진 불변식 Common(0)은 isPlayable: true로 재등록해도 항상 false 유지
        int commonId = WeaponClassRegistry.Register(WeaponClassRegistry.CommonKey, displayName: "공용", isPlayable: true, sortOrder: 0);
        Assert.AreEqual(WeaponClassRegistry.CommonId, commonId);
        Assert.IsTrue(WeaponClassRegistry.TryGetMetadata(WeaponClassRegistry.CommonId, out WeaponClassMetadata commonMeta));
        Assert.IsFalse(commonMeta.IsPlayable, "Common(0) 무기군은 항상 IsPlayable == false 불변식을 유지해야 합니다.");
    }
}
