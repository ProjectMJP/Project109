using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

[TestFixture]
public class RewardSystemOverhaulTests
{
    private const int TestSaveSlot = 994;

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<StageManager> _createdStages = new List<StageManager>();

    private Dictionary<string, CardData> _backupCards;
    private Dictionary<string, RelicData> _backupRelics;
    private Dictionary<string, DropTableData> _backupDropTables;
    private Dictionary<string, BattleData> _backupBattles;
    private int _prevSelectedSaveSlot;
    private UnityEngine.Random.State _prevRandomState;

    [SetUp]
    public void SetUp()
    {
        _prevRandomState = UnityEngine.Random.state;
        _prevSelectedSaveSlot = GameSceneManager.selectedSaveSlot;

        _backupCards = new Dictionary<string, CardData>(ModLoader.Instance.CardDatabase);
        _backupRelics = new Dictionary<string, RelicData>(ModLoader.Instance.RelicDatabase);
        _backupDropTables = new Dictionary<string, DropTableData>(ModLoader.Instance.DropTableDatabase);
        _backupBattles = new Dictionary<string, BattleData>(ModLoader.Instance.BattleDatabase);

        SaveSystem.DeleteSaveFile(TestSaveSlot);
        SaveSystem.InvalidateAllCaches();
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdStages.Count - 1; i >= 0; i--)
        {
            if (_createdStages[i] != null)
            {
                _createdStages[i].Dispose();
            }
        }
        _createdStages.Clear();

        for (int i = _createdPlayers.Count - 1; i >= 0; i--)
        {
            if (_createdPlayers[i] != null)
            {
                _createdPlayers[i].Dispose();
            }
        }
        _createdPlayers.Clear();

        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticField<RunManager>("OnNodeContextChanged", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<AssetCacheManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameItemRewardManager>("instance", null);
        SetStaticAutoProperty<DialogueManager>("Instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);

        GameSceneManager.selectedSaveSlot = _prevSelectedSaveSlot;
        SaveSystem.DeleteSaveFile(TestSaveSlot);
        SaveSystem.InvalidateAllCaches();

        ModLoader.Instance.CardDatabase.Clear();
        foreach (KeyValuePair<string, CardData> kvp in _backupCards)
        {
            ModLoader.Instance.CardDatabase[kvp.Key] = kvp.Value;
        }

        ModLoader.Instance.RelicDatabase.Clear();
        foreach (KeyValuePair<string, RelicData> kvp in _backupRelics)
        {
            ModLoader.Instance.RelicDatabase[kvp.Key] = kvp.Value;
        }

        ModLoader.Instance.DropTableDatabase.Clear();
        foreach (KeyValuePair<string, DropTableData> kvp in _backupDropTables)
        {
            ModLoader.Instance.DropTableDatabase[kvp.Key] = kvp.Value;
        }

        ModLoader.Instance.BattleDatabase.Clear();
        foreach (KeyValuePair<string, BattleData> kvp in _backupBattles)
        {
            ModLoader.Instance.BattleDatabase[kvp.Key] = kvp.Value;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        UnityEngine.Random.state = _prevRandomState;
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private static void SetStaticAutoProperty<TTarget>(string propName, object value)
    {
        FieldInfo backing = typeof(TTarget).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backing, $"{typeof(TTarget).Name}.{propName} 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backing.SetValue(null, value);
    }

    private static void SetStaticField<TTarget>(string fieldName, object value)
    {
        FieldInfo field = typeof(TTarget).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{typeof(TTarget).Name}.{fieldName} 정적 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private void SeedRewardCatalog()
    {
        ModLoader.Instance.CardDatabase.Clear();
        for (int i = 1; i <= 5; i++)
        {
            string id = $"Test_Reward_Card_{i}";
            ModLoader.Instance.CardDatabase[id] = new CardData
            {
                cardName = id,
                displayName = $"테스트 카드 {i}",
                description = "테스트 효과",
                rarity = CardRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                stamina = 1
            };
        }

        ModLoader.Instance.RelicDatabase.Clear();
        ModLoader.Instance.RelicDatabase["Test_Reward_Relic_1"] = new RelicData
        {
            relicName = "Test_Reward_Relic_1",
            displayName = "테스트 유물",
            description = "유물 설명",
            rarity = RelicRarity.Common,
            obtainSource = ItemObtainSource.Standard
        };

        ModLoader.Instance.DropTableDatabase.Clear();
        ModLoader.Instance.DropTableDatabase["Default_Card_Table"] = new DropTableData
        {
            dropTableID = "Default_Card_Table",
            commonWeight = 100
        };
        ModLoader.Instance.DropTableDatabase["Default_Relic_Table"] = new DropTableData
        {
            dropTableID = "Default_Relic_Table",
            commonWeight = 100
        };
    }

    private (RunManager runManager, Player player, UIManager uiManager, TopHUDPanel topHud, GameItemRewardManager rewardManager) CreateFullRewardHarness(
        EncountType encountType = EncountType.Battle,
        BattleExtraRewardType extraRewardType = BattleExtraRewardType.None)
    {
        SeedRewardCatalog();

        GameObject inputGo = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController inputCtrl = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", inputCtrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);

        GameObject rewardListPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Reward/RewardListCanvas.prefab");
        GameObject cardRewardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/CardRewardCanvas.prefab");
        GameObject topHudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TopHUDPanel.prefab");
        GameObject uiManagerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");

        Assert.IsNotNull(rewardListPrefab);
        Assert.IsNotNull(cardRewardPrefab);
        Assert.IsNotNull(topHudPrefab);
        Assert.IsNotNull(uiManagerPrefab);

        GameObject cacheGo = Track(new GameObject("TestAssetCacheManager"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        SetStaticAutoProperty<AssetCacheManager>("instance", cache);

        MapDataSO testMap = Track(ScriptableObject.CreateInstance<MapDataSO>());
        testMap.name = "Temple_SecretBox_Test";
        testMap.stageName = "Temple";
        testMap.locationType = LocationTypeRegistry.DefaultLocationKey;
        testMap.EncountType = EncountType.SecretBox;
        testMap.width = 4;
        testMap.height = 4;
        testMap.cellSize = 1f;
        testMap.InitializeGrid();
        testMap.cells[0].eventID = "PlayerSpawn";

        SetPrivateField(cache, "mapDict", new Dictionary<string, MapDataSO> { { testMap.ID, testMap } });
        SetPrivateField(cache, "stageMapDataDict", new Dictionary<string, StageMapDataBundle>
        {
            {
                LocationTypeRegistry.DefaultLocationKey,
                new StageMapDataBundle
                {
                    stageName = "Temple",
                    secretMapDataList = new List<MapDataSO> { testMap },
                    battleMapDataList = new List<MapDataSO> { testMap },
                    eliteMapDataList = new List<MapDataSO> { testMap },
                    bossMapDataList = new List<MapDataSO> { testMap },
                    startMapDataList = new List<MapDataSO> { testMap },
                    storeMapDataList = new List<MapDataSO> { testMap },
                    restoreMapDataList = new List<MapDataSO> { testMap }
                }
            }
        });

        SetPrivateField(cache, "uiDict", new Dictionary<string, GameObject>
        {
            { UIConstants.PANEL_REWARD_LIST, rewardListPrefab },
            { UIConstants.PANEL_CARD_REWARD, cardRewardPrefab },
            { UIConstants.PANEL_TOP_HUD, topHudPrefab }
        });

        GameObject uiManagerGo = Track(UnityEngine.Object.Instantiate(uiManagerPrefab));
        UIManager uiManager = uiManagerGo.GetComponent<UIManager>();
        InvokePrivateMethod(uiManager, "Awake");

        DialogueManager dm = uiManagerGo.GetComponent<DialogueManager>();
        if (dm != null)
        {
            InvokePrivateMethod(dm, "Awake");
        }

        GameObject charGo = Track(new GameObject("TestPlayerChar"));
        Character playerChar = charGo.AddComponent<Character>();
        InvokePrivateMethod(playerChar, "Awake");
        playerChar.faction = CharacterFaction.Player;
        playerChar.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 20f, moveStaminaCost = 4 });
        Player player = new Player(playerChar);
        player.InitBattleDeck();
        _createdPlayers.Add(player);

        GameSceneManager.selectedSaveSlot = TestSaveSlot;
        GameObject gsmGo = Track(new GameObject("TestGameSceneManager"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticAutoProperty<GameSceneManager>("instance", gsm);
        typeof(GameSceneManager).GetProperty("isInDungeon", BindingFlags.Instance | BindingFlags.Public).SetValue(gsm, true);
        typeof(GameSceneManager).GetProperty("currentSaveSlot", BindingFlags.Instance | BindingFlags.Public).SetValue(gsm, TestSaveSlot);

        GameObject rewardMgrGo = Track(new GameObject("TestGameItemRewardManager"));
        GameItemRewardManager rewardManager = rewardMgrGo.AddComponent<GameItemRewardManager>();
        SetStaticAutoProperty<GameItemRewardManager>("instance", rewardManager);
        rewardManager.InitializeDatabases(
            ModLoader.Instance.CardDatabase,
            ModLoader.Instance.RelicDatabase,
            ModLoader.Instance.DropTableDatabase);

        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        InvokePrivateMethod(gameMap, "Awake");
        GameObject tilePrefab = Track(new GameObject("TilePrefab", typeof(Tile)));
        gameMap.prefabTile = tilePrefab;

        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");

        StageManager stageManager = new StageManager();
        stageManager.Initialize(gameMap);
        _createdStages.Add(stageManager);
        runManager.currentStage = stageManager;
        runManager.exploreMapManager = new ExploreMapManager();

        ExploreNode currentNode = new ExploreNode
        {
            floor = 0,
            index = 0,
            encounterData = new EncounterData
            {
                encountType = encountType,
                locationType = LocationTypeRegistry.DefaultLocationKey,
                battleExtraRewardType = extraRewardType,
                mapDataId = testMap.ID
            }
        };
        runManager.currentExploreNode = currentNode;

        TopHUDPanel topHud = uiManager.OpenUI<TopHUDPanel>(UIConstants.PANEL_TOP_HUD, UILayerType.Top);
        Assert.IsNotNull(topHud);
        topHud.BindPlayer(player);

        return (runManager, player, uiManager, topHud, rewardManager);
    }

    [Test]
    public void ReleaseSceneAndCleanCut_MeetArchitectureSpec()
    {
        Assembly csharpAssembly = typeof(RewardType).Assembly;
        Assert.IsNull(csharpAssembly.GetType("GameItem.Types.RewardItemType"), "레거시 RewardItemType enum은 제거되어야 합니다.");
        Assert.IsNull(csharpAssembly.GetType("GameItem.Types.ItemRewardUIType"), "레거시 ItemRewardUIType enum은 제거되어야 합니다.");

        BindingFlags allInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.IsNull(typeof(GameItemRewardManager).GetField("rewardObjectPrefab", allInstance));
        Assert.IsNull(typeof(GameItemRewardManager).GetField("rewardBoxPrefab", allInstance));
        Assert.IsNull(typeof(GameItemRewardManager).GetMethod("InstantiateItemReward", allInstance));
        Assert.IsNull(typeof(GameItemRewardManager).GetMethod("SpawnRewardBox", allInstance));
        Assert.IsNull(typeof(ShopNPC).GetField("shopUICanvasPrefab", allInstance));
        Assert.IsNull(typeof(RewardChest).GetField("rewardListUIPrefab", allInstance));

        const string releaseScenePath = "Assets/Scenes/Release/GameScene.unity";
        Scene loadedScene = SceneManager.GetSceneByPath(releaseScenePath);
        bool openedByTest = !loadedScene.isLoaded;
        if (openedByTest)
        {
            loadedScene = EditorSceneManager.OpenScene(releaseScenePath, OpenSceneMode.Additive);
        }

        try
        {
            Assert.IsTrue(loadedScene.isLoaded, "릴리스 GameScene을 로드할 수 있어야 합니다.");
            GameItemRewardManager foundManager = null;
            GameObject[] roots = loadedScene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == "[Managers]")
                {
                    foundManager = roots[i].GetComponentInChildren<GameItemRewardManager>(true);
                    break;
                }
            }
            Assert.IsNotNull(foundManager, "GameScene.unity의 [Managers] 하위에 GameItemRewardManager가 정적 배치되어 있어야 합니다.");
        }
        finally
        {
            if (openedByTest && loadedScene.isLoaded)
            {
                EditorSceneManager.CloseScene(loadedScene, true);
            }
        }

        GameObject rewardListPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Reward/RewardListCanvas.prefab");
        GameObject cardRewardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/CardRewardCanvas.prefab");
        GameObject topHudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TopHUDPanel.prefab");

        Assert.AreEqual(0, rewardListPrefab.transform.Find("CloseUI Button").GetComponent<Button>().onClick.GetPersistentEventCount());
        Assert.AreEqual(0, cardRewardPrefab.transform.Find("CloseUI Button").GetComponent<Button>().onClick.GetPersistentEventCount());
        Assert.IsNotNull(topHudPrefab.transform.Find("BottomRightActionGroup/NodeReopenButton"), "TopHUDPanel 프리팹의 BottomRightActionGroup 하위에 NodeReopenButton이 배치되어야 합니다.");
        Assert.IsNotNull(topHudPrefab.transform.Find("BottomRightActionGroup/ProceedNextButton"), "TopHUDPanel 프리팹의 BottomRightActionGroup 하위에 ProceedNextButton이 배치되어야 합니다.");
    }

    [Test]
    public void BattleVictory_PopulatesPendingSession_SupportsCloseReopenAndCardCancelPreservation()
    {
        var (runManager, player, uiManager, topHud, _) = CreateFullRewardHarness(EncountType.Battle, BattleExtraRewardType.Relic);
        int initialGold = player.playerStat.InGameCurrencyGold;
        int initialShard = player.playerStat.InGameCurrencyMemorySharp;
        runManager.battleManager.accumulativeGoldReward = 15;

        InvokePrivateMethod(runManager, "HandleBattleWon");

        Assert.IsTrue(runManager.currentExploreNode.isCleared);
        Assert.IsTrue(runManager.HasPendingRewards);
        Assert.AreEqual(4, runManager.PendingRewardCount);

        RewardListUIHandler rewardPanel = uiManager.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        Assert.IsNotNull(rewardPanel);
        Assert.IsTrue(rewardPanel.IsPanelOpen);
        Assert.IsTrue(rewardPanel.gameObject.activeSelf);

        Button reopenButton = GetPrivateField<Button>(topHud, "nodeReopenButton");
        TMP_Text reopenText = GetPrivateField<TMP_Text>(topHud, "nodeReopenButtonText");
        Assert.IsFalse(reopenButton.gameObject.activeSelf, "보상 패널이 열려 있는 동안에는 재확인 버튼이 숨겨져야 합니다.");

        // 1. 닫기 시 남은 미수령 보상 개수만큼 재확인 버튼 노출
        rewardPanel.Close();
        Assert.IsFalse(rewardPanel.gameObject.activeSelf);
        Assert.IsTrue(reopenButton.gameObject.activeSelf);
        Assert.AreEqual("보상 확인(4)", reopenText.text);

        // 2. 재확인 버튼 클릭 시 보상 UI 재오픈
        reopenButton.onClick.Invoke();
        Assert.IsTrue(rewardPanel.gameObject.activeSelf);
        Assert.IsTrue(rewardPanel.IsPanelOpen);
        Assert.IsFalse(reopenButton.gameObject.activeSelf);

        // 3. 골드만 수령 후 창 닫기 -> 미수령 3개만 남아 재확인 버튼에 3 표시
        List<ItemRewardUIHandler> items = GetPrivateField<List<ItemRewardUIHandler>>(rewardPanel, "_spawnedItems");
        Assert.AreEqual(4, items.Count);
        ItemRewardUIHandler goldItem = items.Find(i => i != null && i.BoundEntry != null && i.BoundEntry.rewardType == RewardType.Gold);
        Assert.IsNotNull(goldItem);
        goldItem.OnPointerClick(new PointerEventData(EventSystem.current));

        Assert.AreEqual(initialGold + 75, player.playerStat.InGameCurrencyGold);
        Assert.AreEqual(3, runManager.PendingRewardCount);

        // 4. 카드 선택지 열었다가 고르지 않고 닫으면 추첨 결과와 미수령 엔트리가 유지되어야 함
        items = GetPrivateField<List<ItemRewardUIHandler>>(rewardPanel, "_spawnedItems");
        ItemRewardUIHandler cardItem = items.Find(i => i != null && i.BoundEntry != null && i.BoundEntry.rewardType == RewardType.CardChoice);
        Assert.IsNotNull(cardItem);
        List<string> rolledBeforeCancel = new List<string>(cardItem.BoundEntry.rolledCardNames);
        Assert.AreEqual(4, rolledBeforeCancel.Count);

        cardItem.OnPointerClick(new PointerEventData(EventSystem.current));
        CardRewardPanel cardPanel = uiManager.GetUI<CardRewardPanel>(UIConstants.PANEL_CARD_REWARD);
        Assert.IsNotNull(cardPanel);
        Assert.IsTrue(cardPanel.gameObject.activeSelf);

        Button cardCloseBtn = GetPrivateField<Button>(cardPanel, "closeButton");
        cardCloseBtn.onClick.Invoke();
        Assert.IsFalse(cardPanel.gameObject.activeSelf);
        Assert.AreEqual(3, runManager.PendingRewardCount);
        CollectionAssert.AreEqual(rolledBeforeCancel, cardItem.BoundEntry.rolledCardNames);

        // 5. 기억의 파편, 카드 1장 선택, 유물 순차 수령 시 마지막 수령 후 보상 창 자동 종료 및 재확인 버튼 숨김
        items = GetPrivateField<List<ItemRewardUIHandler>>(rewardPanel, "_spawnedItems");
        ItemRewardUIHandler shardItem = items.Find(i => i != null && i.BoundEntry != null && i.BoundEntry.rewardType == RewardType.MemorySharp);
        Assert.IsNotNull(shardItem);
        shardItem.OnPointerClick(new PointerEventData(EventSystem.current));
        Assert.AreEqual(initialShard + 2, player.playerStat.InGameCurrencyMemorySharp);

        items = GetPrivateField<List<ItemRewardUIHandler>>(rewardPanel, "_spawnedItems");
        cardItem = items.Find(i => i != null && i.BoundEntry != null && i.BoundEntry.rewardType == RewardType.CardChoice);
        cardItem.OnPointerClick(new PointerEventData(EventSystem.current));
        List<CardUI> spawnedCards = GetPrivateField<List<CardUI>>(cardPanel, "cardList");
        Assert.AreEqual(4, spawnedCards.Count);
        spawnedCards[0].OnCardClick.Invoke();

        Assert.AreEqual(1, player.deck.GetCards().Count);
        Assert.AreEqual(1, runManager.PendingRewardCount);
        Assert.IsTrue(rewardPanel.gameObject.activeSelf);

        items = GetPrivateField<List<ItemRewardUIHandler>>(rewardPanel, "_spawnedItems");
        Assert.AreEqual(1, items.Count);
        items[0].OnPointerClick(new PointerEventData(EventSystem.current));

        Assert.AreEqual(1, player.relicManager.GetRelics().Count);
        Assert.IsFalse(runManager.HasPendingRewards);
        Assert.IsFalse(rewardPanel.gameObject.activeSelf, "마지막 보상을 수령하면 보상 UI가 자동으로 닫혀야 합니다.");
        Assert.IsFalse(reopenButton.gameObject.activeSelf, "보상을 모두 수령하면 재확인 버튼이 숨겨져야 합니다.");
    }

    [Test]
    public void DialogueActionExecutor_RewardChest_And_MoveToNode_LifecycleWorkCorrectly()
    {
        var (runManager, player, uiManager, topHud, _) = CreateFullRewardHarness(EncountType.SecretBox, BattleExtraRewardType.None);
        DialogueActionExecutor executor = new DialogueActionExecutor();

        executor.SpawnReward("card", "common", Vector3.zero);
        Assert.AreEqual(1, runManager.PendingRewardCount);

        RewardListUIHandler rewardPanel = uiManager.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        Assert.IsNotNull(rewardPanel);
        Assert.IsTrue(rewardPanel.gameObject.activeSelf);
        rewardPanel.Close();

        GameObject chestGo = Track(new GameObject("TestRewardChest"));
        RewardChest chest = chestGo.AddComponent<RewardChest>();
        chest.OpenChestDirectly();
        int afterChestFirstOpen = runManager.PendingRewardCount;
        Assert.Greater(afterChestFirstOpen, 1);

        chest.OpenChestDirectly();
        Assert.AreEqual(afterChestFirstOpen, runManager.PendingRewardCount, "같은 보물 상자를 다시 열어도 보상이 중복 추가되면 안 됩니다.");

        rewardPanel.Close();
        Button reopenButton = GetPrivateField<Button>(topHud, "nodeReopenButton");
        Assert.IsTrue(reopenButton.gameObject.activeSelf);

        // 다음 노드로 이동하면 잔여 보상과 재확인 버튼이 모두 정리되어야 함
        GameObject nextNodeGo = Track(new GameObject("NextExploreNode", typeof(Image)));
        ExploreNodeUI nextNodeUI = nextNodeGo.AddComponent<ExploreNodeUI>();
        nextNodeUI.InitExploreNodeUI(new ExploreNode
        {
            floor = 1,
            index = 0,
            encounterData = new EncounterData
            {
                encountType = EncountType.SecretBox,
                locationType = LocationTypeRegistry.DefaultLocationKey,
                mapDataId = "Temple_SecretBox_Test"
            }
        });

        runManager.MoveToNode(nextNodeUI);

        Assert.IsFalse(runManager.HasPendingRewards, "다음 노드로 이동하면 미수령 보상 세션이 초기화되어야 합니다.");
        Assert.IsFalse(reopenButton.gameObject.activeSelf, "다음 노드로 이동하면 재확인 버튼이 숨겨져야 합니다.");
    }

    [Test]
    public void SaveSystem_PreservesPendingRewardsAcrossSaveAndRestore()
    {
        var (runManager, _, _, _, _) = CreateFullRewardHarness(EncountType.Battle, BattleExtraRewardType.Relic);
        runManager.PopulateBattleVictoryRewards(bonusGold: 10);
        Assert.AreEqual(4, runManager.PendingRewardCount);

        PendingRewardEntry goldEntry = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.Gold);
        Assert.IsNotNull(goldEntry);
        Assert.IsTrue(runManager.TryClaimPendingReward(goldEntry.entryId));
        Assert.AreEqual(3, runManager.PendingRewardCount);

        PendingRewardEntry cardEntry = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.CardChoice);
        Assert.IsNotNull(cardEntry);
        List<string> savedRolledCards = new List<string>(cardEntry.rolledCardNames);

        SaveSystem.SaveGame(runManager, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.IsNotNull(loaded.pendingRewards);
        Assert.AreEqual(3, loaded.pendingRewards.Count);

        runManager.ClearPendingRewards();
        Assert.IsFalse(runManager.HasPendingRewards);

        SaveSystem.RestoreRunData(loaded, runManager);
        Assert.AreEqual(3, runManager.PendingRewardCount);
        PendingRewardEntry restoredCardEntry = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.CardChoice);
        Assert.IsNotNull(restoredCardEntry);
        CollectionAssert.AreEqual(savedRolledCards, restoredCardEntry.rolledCardNames);
    }

    [Test]
    public void DialogueReward_HidesReopenButtonUntilDismissed_AndAutoTransitionsPastTerminalExitChoice()
    {
        var (runManager, _, uiManager, topHud, _) = CreateFullRewardHarness(EncountType.SecretBox, BattleExtraRewardType.None);

        GameObject dialoguePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupDialogueUIPrefab.DialoguePrefabPath);
        Assert.IsNotNull(dialoguePrefab, "DialogueUI.prefab을 찾을 수 없습니다.");
        Dictionary<string, GameObject> uiDict = GetPrivateField<Dictionary<string, GameObject>>(AssetCacheManager.instance, "uiDict");
        uiDict[UIConstants.PANEL_DIALOGUE] = dialoguePrefab;

        DialogueManager dm = DialogueManager.Instance;
        if (dm == null)
        {
            GameObject dmGo = Track(new GameObject("TestDialogueManager"));
            dm = dmGo.AddComponent<DialogueManager>();
            InvokePrivateMethod(dm, "Awake");
        }

        Button reopenButton = GetPrivateField<Button>(topHud, "nodeReopenButton");
        TMP_Text reopenText = GetPrivateField<TMP_Text>(topHud, "nodeReopenButtonText");

        // 1. 보상이 생성되는 대화: 대사 중에는 '보상 확인' 버튼 미노출, 마지막 대사 진행 시 '지나간다.' 없이 즉시 보상 화면 전환
        DialogueData rewardDialogue = new DialogueData
        {
            dialogueID = "Test_Reward_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    nodeID = "START",
                    speakerName = "제단",
                    lines = new List<string> { "축복이 스며듭니다." },
                    choices = new List<ChoiceData>
                    {
                        new ChoiceData { description = "지나간다.", nextNodeID = string.Empty, luaScript = string.Empty }
                    }
                }
            }
        };

        dm.StartDialogue(rewardDialogue);
        dm.SpawnReward("gold", "50");

        Assert.IsTrue(dm.IsDialogueActive);
        Assert.IsTrue(runManager.HasPendingRewards);
        Assert.IsFalse(runManager.CanReopenPendingRewards, "보상 화면을 닫기 전에는 재확인 가능 상태가 아니어야 합니다.");
        Assert.IsFalse(reopenButton.gameObject.activeSelf, "대화 진행 중 보상 생성 시 '보상 확인' 버튼이 노출되면 안 됩니다.");

        DialogueUI dialogueUI = uiManager.GetUI<DialogueUI>(UIConstants.PANEL_DIALOGUE);
        Assert.IsNotNull(dialogueUI);
        if (dialogueUI.IsTyping)
        {
            dialogueUI.SkipTyping();
        }

        InvokePrivateMethod(dm, "HandleAdvanceRequested");

        Assert.IsFalse(dm.IsDialogueActive, "보상이 생성된 대화는 순수 종료 선택지를 건너뛰고 즉시 종료되어야 합니다.");
        RewardListUIHandler rewardPanel = uiManager.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        Assert.IsNotNull(rewardPanel);
        Assert.IsTrue(rewardPanel.gameObject.activeSelf && rewardPanel.IsPanelOpen, "대화 종료와 동시에 보상 화면이 열려야 합니다.");
        Assert.IsFalse(reopenButton.gameObject.activeSelf, "보상 화면이 열려 있는 동안에는 재확인 버튼이 숨겨져야 합니다.");

        // 2. 보상 화면을 닫고 나오면 미수령 보상 개수만큼 재확인 버튼 노출, 수령 완료 시 즉시 숨김
        rewardPanel.Close();
        Assert.IsTrue(runManager.CanReopenPendingRewards);
        Assert.IsTrue(reopenButton.gameObject.activeSelf);
        Assert.AreEqual("보상 확인(1)", reopenText.text);

        PendingRewardEntry goldEntry = runManager.pendingRewardSession.entries[0];
        Assert.IsTrue(runManager.TryClaimPendingReward(goldEntry.entryId));
        Assert.IsFalse(runManager.CanReopenPendingRewards);
        Assert.IsFalse(reopenButton.gameObject.activeSelf);

        // 3. 보상이 없는 일반 대화는 기존처럼 '지나간다.' 선택지를 정상 표시
        DialogueData normalDialogue = new DialogueData
        {
            dialogueID = "Test_Normal_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    nodeID = "START",
                    speakerName = "제단",
                    lines = new List<string> { "아무 일도 일어나지 않았습니다." },
                    choices = new List<ChoiceData>
                    {
                        new ChoiceData { description = "지나간다.", nextNodeID = string.Empty, luaScript = string.Empty }
                    }
                }
            }
        };

        dm.StartDialogue(normalDialogue);
        if (dialogueUI.IsTyping)
        {
            dialogueUI.SkipTyping();
        }
        InvokePrivateMethod(dm, "HandleAdvanceRequested");

        Assert.IsTrue(dm.IsDialogueActive, "보상이 없는 일반 대화는 자동 종료되면 안 됩니다.");
        Assert.IsTrue(dialogueUI.IsChoiceMode, "보상이 없는 일반 대화는 선택지 모드로 진입해야 합니다.");
        dm.EndDialogue();

        // 4. 보상이 생성되었더라도 후속 분기 선택지가 남아 있으면 조기 종료하지 않음
        DialogueData branchedRewardDialogue = new DialogueData
        {
            dialogueID = "Test_Branched_Reward_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    nodeID = "START",
                    speakerName = "제단",
                    lines = new List<string> { "보상을 얻었습니다. 더 살펴보시겠습니까?" },
                    choices = new List<ChoiceData>
                    {
                        new ChoiceData { description = "계속 살펴본다.", nextNodeID = "NEXT", luaScript = string.Empty },
                        new ChoiceData { description = "지나간다.", nextNodeID = string.Empty, luaScript = string.Empty }
                    }
                },
                new DialogueNode
                {
                    nodeID = "NEXT",
                    speakerName = "제단",
                    lines = new List<string> { "끝입니다." },
                    choices = new List<ChoiceData>
                    {
                        new ChoiceData { description = "지나간다.", nextNodeID = string.Empty, luaScript = string.Empty }
                    }
                }
            }
        };

        dm.StartDialogue(branchedRewardDialogue);
        dm.SpawnReward("gold", "25");
        if (dialogueUI.IsTyping)
        {
            dialogueUI.SkipTyping();
        }
        InvokePrivateMethod(dm, "HandleAdvanceRequested");

        Assert.IsTrue(dm.IsDialogueActive, "분기 선택지가 남아 있는 대화는 조기 종료되면 안 됩니다.");
        Assert.IsTrue(dialogueUI.IsChoiceMode);
        Assert.IsFalse(reopenButton.gameObject.activeSelf);
        dm.EndDialogue();
    }

    [Test]
    public void BattleDataRewards_AreAddedToDefaultVictoryRewards_AndPersistAcrossNodeSaveLoad()
    {
        var (runManager, _, _, _, rewardManager) = CreateFullRewardHarness(EncountType.Battle, BattleExtraRewardType.None);

        ModLoader.Instance.RelicDatabase["Test_Boss_Relic_1"] = new RelicData
        {
            relicName = "Test_Boss_Relic_1",
            displayName = "테스트 보스 유물 1",
            description = "보스 유물",
            rarity = RelicRarity.Boss,
            obtainSource = ItemObtainSource.BossOnly
        };
        ModLoader.Instance.RelicDatabase["Test_Boss_Relic_2"] = new RelicData
        {
            relicName = "Test_Boss_Relic_2",
            displayName = "테스트 보스 유물 2",
            description = "보스 유물",
            rarity = RelicRarity.Boss,
            obtainSource = ItemObtainSource.BossOnly
        };
        ModLoader.Instance.RelicDatabase["Test_Rare_Relic_1"] = new RelicData
        {
            relicName = "Test_Rare_Relic_1",
            displayName = "테스트 희귀 유물 1",
            description = "희귀 유물",
            rarity = RelicRarity.Rare,
            obtainSource = ItemObtainSource.Standard
        };
        ModLoader.Instance.RelicDatabase["Test_Specific_Relic_1"] = new RelicData
        {
            relicName = "Test_Specific_Relic_1",
            displayName = "테스트 지정 유물",
            description = "이벤트 전용 유물",
            rarity = RelicRarity.Legendary,
            obtainSource = ItemObtainSource.EventOnly
        };
        ModLoader.Instance.DropTableDatabase["Boss_Relic_Table"] = new DropTableData
        {
            dropTableID = "Boss_Relic_Table",
            rareWeight = 100
        };
        // DB 갱신 후 정렬 풀 캐시 동기화 (보스 유물 2 + 희귀 유물 1 혼합 3택 실제 검증)
        rewardManager.UpdateItemList();

        const string battleId = "Test_Additive_Battle";
        ModLoader.Instance.BattleDatabase[battleId] = new BattleData
        {
            battleId = battleId,
            battleDataName = "추가 보상 테스트 전투",
            encountType = "Battle",
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = 35, maxValue = 35 },
                new RewardItemConfig { rewardType = RewardType.MemorySharp, minValue = 3, maxValue = 3 },
                new RewardItemConfig { rewardType = RewardType.SpecificCard, referenceID = "Test_Reward_Card_1" },
                new RewardItemConfig { rewardType = RewardType.SpecificRelic, referenceID = "Test_Specific_Relic_1" },
                new RewardItemConfig { rewardType = RewardType.RelicChoice, referenceID = "Boss_Relic_Table", minValue = 3, maxValue = 3 }
            }
        };

        runManager.currentExploreNode.encounterData.battleDataId = battleId;
        runManager.PopulateBattleVictoryRewards(bonusGold: 15);

        List<PendingRewardEntry> entries = runManager.pendingRewardSession.entries;
        Assert.IsNotNull(entries);

        PendingRewardEntry goldEntry = entries.Find(e => e.rewardType == RewardType.Gold);
        PendingRewardEntry shardEntry = entries.Find(e => e.rewardType == RewardType.MemorySharp);
        PendingRewardEntry cardChoiceEntry = entries.Find(e => e.rewardType == RewardType.CardChoice);
        PendingRewardEntry specificCardEntry = entries.Find(e => e.rewardType == RewardType.SpecificCard);
        PendingRewardEntry specificRelicEntry = entries.Find(e => e.rewardType == RewardType.SpecificRelic);
        PendingRewardEntry relicChoiceEntry = entries.Find(e => e.rewardType == RewardType.RelicChoice);

        Assert.IsNotNull(goldEntry);
        Assert.AreEqual(1, entries.FindAll(e => e.rewardType == RewardType.Gold).Count, "골드 보상은 단일 엔트리로 병합되어야 합니다.");
        Assert.AreEqual(60 + 15 + 35, goldEntry.amount, "기본 60G + 처치 보너스 15G + BattleData 추가 35G가 합산되어야 합니다.");

        Assert.IsNotNull(shardEntry);
        Assert.AreEqual(1, entries.FindAll(e => e.rewardType == RewardType.MemorySharp).Count, "기억의 파편은 단일 엔트리로 병합되어야 합니다.");
        Assert.AreEqual(2 + 3, shardEntry.amount, "기본 파편 2 + BattleData 추가 3이 합산되어야 합니다.");

        Assert.IsNotNull(cardChoiceEntry);
        Assert.AreEqual("Default_Card_Table", cardChoiceEntry.referenceID);
        Assert.AreEqual(4, cardChoiceEntry.rolledCardNames.Count, "기본 카드 선택지 4택 PreRoll이 정확히 4장이어야 합니다.");

        Assert.IsNotNull(specificCardEntry);
        Assert.AreEqual("Test_Reward_Card_1", specificCardEntry.referenceID);
        Assert.AreEqual(1, specificCardEntry.rolledCardNames.Count);
        Assert.AreEqual("Test_Reward_Card_1", specificCardEntry.rolledCardNames[0]);

        Assert.IsNotNull(specificRelicEntry);
        Assert.AreEqual("Test_Specific_Relic_1", specificRelicEntry.referenceID);
        Assert.AreEqual("Test_Specific_Relic_1", specificRelicEntry.rolledRelicName);

        Assert.IsNotNull(relicChoiceEntry);
        Assert.AreEqual("Boss_Relic_Table", relicChoiceEntry.referenceID);
        Assert.AreEqual(3, relicChoiceEntry.rolledRelicNames.Count, "보스 혼합 유물 선택지 PreRoll은 정확히 3택이어야 합니다.");
        CollectionAssert.Contains(relicChoiceEntry.rolledRelicNames, "Test_Boss_Relic_1");
        CollectionAssert.Contains(relicChoiceEntry.rolledRelicNames, "Test_Boss_Relic_2");
        CollectionAssert.Contains(relicChoiceEntry.rolledRelicNames, "Test_Rare_Relic_1");

        // SaveSystem 실제 디스크/JSON 원자 저장 및 복원 정합성 검증
        int expectedCount = entries.Count;
        List<string> expectedCardChoices = new List<string>(cardChoiceEntry.rolledCardNames);
        List<string> expectedRelicChoices = new List<string>(relicChoiceEntry.rolledRelicNames);

        SaveSystem.SaveGame(runManager, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.IsNotNull(loaded.pendingRewards);
        Assert.AreEqual(expectedCount, loaded.pendingRewards.Count);

        runManager.ClearPendingRewards(notify: false);
        Assert.IsFalse(runManager.HasPendingRewards);

        SaveSystem.RestoreRunData(loaded, runManager);
        Assert.AreEqual(expectedCount, runManager.pendingRewardSession.Count);

        PendingRewardEntry restoredGold = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.Gold);
        PendingRewardEntry restoredCardChoice = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.CardChoice);
        PendingRewardEntry restoredSpecificCard = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.SpecificCard);
        PendingRewardEntry restoredSpecificRelic = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.SpecificRelic);
        PendingRewardEntry restoredRelicChoice = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.RelicChoice);

        Assert.IsNotNull(restoredGold);
        Assert.AreEqual(110, restoredGold.amount);
        Assert.IsNotNull(restoredCardChoice);
        CollectionAssert.AreEqual(expectedCardChoices, restoredCardChoice.rolledCardNames);
        Assert.IsNotNull(restoredSpecificCard);
        Assert.AreEqual("Test_Reward_Card_1", restoredSpecificCard.referenceID);
        CollectionAssert.AreEqual(new[] { "Test_Reward_Card_1" }, restoredSpecificCard.rolledCardNames);
        Assert.IsNotNull(restoredSpecificRelic);
        Assert.AreEqual("Test_Specific_Relic_1", restoredSpecificRelic.referenceID);
        Assert.AreEqual("Test_Specific_Relic_1", restoredSpecificRelic.rolledRelicName);
        Assert.IsNotNull(restoredRelicChoice);
        CollectionAssert.AreEqual(expectedRelicChoices, restoredRelicChoice.rolledRelicNames);
    }

    [Test]
    public void HandleBattleWon_KeepsBattleDataGoldFixedUnderMultiplier_AndClearsActiveEventBattleOnExit()
    {
        var (runManager, player, _, _, rewardManager) = CreateFullRewardHarness(EncountType.Battle, BattleExtraRewardType.None);

        ModLoader.Instance.RelicDatabase["Test_Event_Relic"] = new RelicData
        {
            relicName = "Test_Event_Relic",
            displayName = "이벤트 유물",
            description = "이벤트 보상 유물",
            rarity = RelicRarity.Legendary,
            obtainSource = ItemObtainSource.EventOnly
        };
        rewardManager.UpdateItemList();

        // 1. 손패에 '찬탈자의 탐욕' 1장(처치 골드 -20%, 배율 0.8)이 있을 때 BattleData.rewards 골드는 배율 미적용 고정 지급 검증
        Card greedCurse = new Card(
            new CardData { cardName = "찬탈자의 탐욕", displayName = "찬탈자의 탐욕", stamina = 0 },
            player.character,
            null,
            0,
            bindCharacterEvents: false);
        player.battleDeck.hand.Add(greedCurse);
        Assert.AreEqual(0.8f, player.GetBattleGoldRewardMultiplier(), 0.0001f);

        const string fixedGoldBattleId = "Test_Fixed_Gold_Battle";
        ModLoader.Instance.BattleDatabase[fixedGoldBattleId] = new BattleData
        {
            battleId = fixedGoldBattleId,
            battleDataName = "고정 골드 검증 전투",
            encountType = "Battle",
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = 35, maxValue = 35 }
            }
        };
        runManager.currentExploreNode.encounterData.battleDataId = fixedGoldBattleId;
        runManager.battleManager.accumulativeGoldReward = 100;

        InvokePrivateMethod(runManager, "HandleBattleWon");

        PendingRewardEntry goldEntry = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.Gold);
        Assert.IsNotNull(goldEntry);
        // 기본 조우 60G + (처치 골드 100G * 0.8 = 80G) + BattleData 고정 추가 35G = 175G
        Assert.AreEqual(60 + 80 + 35, goldEntry.amount, "BattleData.rewards 골드에는 처치 골드 배율이 적용되면 안 됩니다.");

        // 2. 비전투 노드(Secret)에서 이벤트 전투(_activeBattleData) 승리 시 기본 조우 공식 + 이벤트 추가 보상이 합산되고 _activeBattleData가 해제되어야 함
        runManager.ClearPendingRewards(notify: false);
        player.battleDeck.hand.Clear();
        runManager.currentExploreNode.encounterData.encountType = EncountType.Secret;
        runManager.currentExploreNode.encounterData.battleDataId = string.Empty;

        BattleData eventBattle = new BattleData
        {
            battleId = "Test_Secret_Event_Battle",
            battleDataName = "시크릿 이벤트 전투",
            encountType = "Battle",
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = 40, maxValue = 40 },
                new RewardItemConfig { rewardType = RewardType.SpecificRelic, referenceID = "Test_Event_Relic" }
            }
        };
        SetPrivateField(runManager, "_activeBattleData", eventBattle);
        runManager.battleManager.accumulativeGoldReward = 0;

        InvokePrivateMethod(runManager, "HandleBattleWon");

        Assert.IsNull(GetPrivateField<BattleData>(runManager, "_activeBattleData"), "전투 승리 후 _activeBattleData는 null로 정리되어야 합니다.");
        PendingRewardEntry eventGold = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.Gold);
        PendingRewardEntry eventCardChoice = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.CardChoice);
        PendingRewardEntry eventSpecificRelic = runManager.pendingRewardSession.entries.Find(e => e.rewardType == RewardType.SpecificRelic);
        Assert.IsNotNull(eventGold);
        Assert.AreEqual(60 + 40, eventGold.amount, "비전투 노드 이벤트 전투에서도 기본 Battle 60G + 추가 40G가 합산되어야 합니다.");
        Assert.IsNotNull(eventCardChoice);
        Assert.AreEqual(4, eventCardChoice.rolledCardNames.Count);
        Assert.IsNotNull(eventSpecificRelic);
        Assert.AreEqual("Test_Event_Relic", eventSpecificRelic.rolledRelicName);

        // 3. 비승리 이탈 경로(강제 노드 이동 정리, 노드 로드, 런 리셋, 적 0명 소프트락 가드)에서 _activeBattleData가 누수되지 않아야 함
        SetPrivateField(runManager, "_activeBattleData", eventBattle);
        runManager.CleanupActiveBattleForForcedMove();
        Assert.IsNull(GetPrivateField<BattleData>(runManager, "_activeBattleData"), "CleanupActiveBattleForForcedMove에서 _activeBattleData가 정리되어야 합니다.");

        SetPrivateField(runManager, "_activeBattleData", eventBattle);
        InvokePrivateMethod(runManager, "LoadCurrentNodeDataInMap");
        Assert.IsNull(GetPrivateField<BattleData>(runManager, "_activeBattleData"), "LoadCurrentNodeDataInMap에서 _activeBattleData가 정리되어야 합니다.");

        BattleData emptyEnemyBattle = new BattleData
        {
            battleId = "Test_Empty_Enemy_Event_Battle",
            battleDataName = "적 없음 이벤트 전투",
            encountType = "Battle",
            monsterNames = new List<string>(),
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = 999, maxValue = 999 }
            }
        };
        LogAssert.Expect(LogType.Error, new Regex("스폰된 적이 0명"));
        runManager.SpawnMonsterInBattleNodeData(emptyEnemyBattle);
        Assert.AreNotEqual(MapState.Battle, runManager.currentStage.currentMapState);
        Assert.IsNull(GetPrivateField<BattleData>(runManager, "_activeBattleData"), "스폰 적 0명 소프트락 가드 시 _activeBattleData가 즉시 정리되어야 합니다.");

        SetPrivateField(runManager, "_activeBattleData", eventBattle);
        runManager.ResetRunProgress();
        Assert.IsNull(GetPrivateField<BattleData>(runManager, "_activeBattleData"), "ResetRunProgress에서 _activeBattleData가 정리되어야 합니다.");
    }

    [Test]
    public void AppendRewardItemConfigs_SkipsBlankSpecificIds_AndClampsNegativeMinValue()
    {
        var (runManager, _, _, _, _) = CreateFullRewardHarness(EncountType.Battle, BattleExtraRewardType.None);

        BattleData malformedBattle = new BattleData
        {
            battleId = "Test_Malformed_Rewards_Battle",
            battleDataName = "불량 보상 방어 전투",
            encountType = "Battle",
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = -50, maxValue = 10 },
                new RewardItemConfig { rewardType = RewardType.SpecificCard, referenceID = "   " },
                new RewardItemConfig { rewardType = RewardType.SpecificRelic, referenceID = string.Empty }
            }
        };

        LogAssert.Expect(LogType.Warning, new Regex("SpecificCard 보상 설정에 referenceID가 비어 있어"));
        LogAssert.Expect(LogType.Warning, new Regex("SpecificRelic 보상 설정에 referenceID가 비어 있어"));

        runManager.PopulateBattleVictoryRewards(bonusGold: 0, battleData: malformedBattle);

        List<PendingRewardEntry> entries = runManager.pendingRewardSession.entries;
        Assert.IsNull(entries.Find(e => e.rewardType == RewardType.SpecificCard), "빈 referenceID의 SpecificCard는 스킵되어야 합니다.");
        Assert.IsNull(entries.Find(e => e.rewardType == RewardType.SpecificRelic), "빈 referenceID의 SpecificRelic은 스킵되어야 합니다.");

        PendingRewardEntry goldEntry = entries.Find(e => e.rewardType == RewardType.Gold);
        Assert.IsNotNull(goldEntry);
        Assert.GreaterOrEqual(goldEntry.amount, 60, "음수 minValue는 0으로 클램프되어 기본 골드(60G)를 깎지 않아야 합니다.");
        Assert.LessOrEqual(goldEntry.amount, 70, "클램프된 범위 [0, 10] 내 추가 골드만 합산되어야 합니다.");
    }
}
