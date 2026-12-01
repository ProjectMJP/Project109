using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;

/// <summary>
/// 카드 [101]([P1-08]) 세이브 노드 경계 원자 저장, ModLoader 알파벳 오름차순(StringComparer.Ordinal) 로드,
/// RunSaveData.activeModIds 기록 및 고아 ID 감지·복구(타이틀 복귀 / 런 포기·은신처 귀환) 단위 테스트입니다.
/// </summary>
public class SaveAtomicityAndModOrphanTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<string> _tempDirs = new List<string>();
    private const int TestSaveSlot = 96;
    private int _previousSaveSlot = 1;

    [SetUp]
    public void SetUp()
    {
        _previousSaveSlot = GameSceneManager.selectedSaveSlot;
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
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

        for (int i = 0; i < _tempDirs.Count; i++)
        {
            if (Directory.Exists(_tempDirs[i]))
            {
                try { Directory.Delete(_tempDirs[i], true); } catch { }
            }
        }
        _tempDirs.Clear();

        SetStaticSingleton<GameSceneManager>("instance", null);
        SetStaticSingleton<RunManager>("instance", null);
        SetStaticSingleton<GameItemRewardManager>("instance", null);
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

    private Player CreateTestPlayer(out GameSceneManager gsm)
    {
        GameSceneManager.selectedSaveSlot = TestSaveSlot;

        GameObject charGo = Track(new GameObject("TestChar_101"));
        Character character = charGo.AddComponent<Character>();
        character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveRange = 3 });
        Player player = new Player(character);

        GameObject gsmGo = Track(new GameObject("TestGSM_101"));
        gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        typeof(GameSceneManager).GetProperty("currentSaveSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(gsm, TestSaveSlot);
        gsm.player = player;
        return player;
    }

    [Test]
    public void DefeatImmediateAtomicSave_CommitsIsInDungeonFalseAndPreservesMeta()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        gsm.SetInDungeonState(true);
        player.playerStat.InGameCurrencyGold = 250;
        player.playerStat.InGameCurrencyMemorySharp += 42;
        player.UnlockStarterKit("shadow_blade_starter");
        player.UnlockLore("warrior_starter", 1);
        player.MarkWeaponClassCleared(WeaponClass.Sword);

        // 던전 진행 중 세이브 선기록
        SaveSystem.SaveGame(null, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData beforeDefeat, forceReload: true));
        Assert.IsTrue(beforeDefeat.isInDungeon);

        // 패배 직후 FinalizeDefeatedRunState 호출 시 즉시 isInDungeon=false + 메타 보존 원자 저장
        gsm.FinalizeDefeatedRunState(saveImmediately: true);

        Assert.IsFalse(gsm.isInDungeon);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData afterDefeat, forceReload: true));
        Assert.IsFalse(afterDefeat.isInDungeon, "패배 확정 직후 세이브의 isInDungeon은 false여야 합니다.");
        Assert.AreEqual(42, afterDefeat.playerMemorySharp, "패배 후에도 기억의 조각(MemorySharp)이 보존되어야 합니다.");
        CollectionAssert.Contains(afterDefeat.unlockedStarterKitIds, "shadow_blade_starter");
        CollectionAssert.Contains(afterDefeat.unlockedLoreKeys, "warrior_starter#1");
        CollectionAssert.Contains(afterDefeat.clearedWeaponClasses, "Sword");
    }

    [Test]
    public void PartialRewardClaim_And_RewardChestOpen_AutoSaveToDiskImmediately()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        gsm.SetInDungeonState(true);

        GameObject runGo = Track(new GameObject("TestRunManager_101"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticSingleton<RunManager>("instance", runManager);
        runManager.currentExploreNode = new ExploreNode(2, 0)
        {
            isVisited = true,
            isCleared = false,
            encounterData = new EncounterData { encountType = EncountType.SecretBox, stageSeed = 12345 }
        };

        // 1. RewardChest.OpenChestDirectly() 즉시 사용 완료 + isCleared=true + 디스크 원자 저장 검증
        GameObject chestGo = Track(new GameObject("TestRewardChest_101"));
        RewardChest chest = chestGo.AddComponent<RewardChest>();
        chest.SetRewardData(new RewardData
        {
            rewards = new List<RewardItemConfig>
            {
                new RewardItemConfig { rewardType = RewardType.Gold, minValue = 50, maxValue = 50 },
                new RewardItemConfig { rewardType = RewardType.MemorySharp, minValue = 5, maxValue = 5 }
            }
        });

        chest.OpenChestDirectly();

        Assert.IsTrue(chest.IsUsed, "보상 상자 개봉 직후 IsUsed가 true여야 합니다.");
        Assert.IsTrue(runManager.currentExploreNode.isCleared, "보상 상자 개봉 직후 현재 노드가 isCleared=true여야 합니다.");
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData afterChestOpen, forceReload: true));
        Assert.AreEqual(2, afterChestOpen.pendingRewards.Count, "상자 개봉 직후 미수령 보상 2건이 디스크에 즉시 저장되어야 합니다.");

        // 2. 부분 수령 1건 후 수동 SaveGame 없이도 디스크 JSON에 잔여 보상 1건만 남아야 함
        string firstRewardId = afterChestOpen.pendingRewards[0].entryId;
        Assert.IsTrue(runManager.TryClaimPendingReward(firstRewardId));

        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData afterPartialClaim, forceReload: true));
        Assert.AreEqual(1, afterPartialClaim.pendingRewards.Count, "부분 수령 직후 잔여 보상 1건만 디스크에 남아야 합니다.");
        Assert.AreEqual(50, afterPartialClaim.playerGold);
    }

    [Test]
    public void ModLoader_UserModDirectories_SortByStringComparerOrdinalAscendingAndOverrideLastWins()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "Project109_ModOrderTest_" + Guid.NewGuid().ToString("N"));
        _tempDirs.Add(tempRoot);
        Directory.CreateDirectory(tempRoot);

        // ASCII/Ordinal 순서: "Mod_Z" (77) < "mod_a" (109) < "mod_b" (109, b > a)
        string modZ = Path.Combine(tempRoot, "Mod_Z");
        string modA = Path.Combine(tempRoot, "mod_a");
        string modB = Path.Combine(tempRoot, "mod_b");
        Directory.CreateDirectory(modB);
        Directory.CreateDirectory(modA);
        Directory.CreateDirectory(modZ);

        string[] sorted = ModLoader.GetSortedUserModDirectories(tempRoot);
        Assert.AreEqual(3, sorted.Length);
        Assert.AreEqual("Mod_Z", Path.GetFileName(sorted[0]));
        Assert.AreEqual("mod_a", Path.GetFileName(sorted[1]));
        Assert.AreEqual("mod_b", Path.GetFileName(sorted[2]));

        // 동일 DropTable ID를 3개 유저 모드에 다른 commonWeight로 배치해 후순위(mod_b) 덮어쓰기 검증
        WriteDropTableYaml(modZ, "Test_Order_Table", 10);
        WriteDropTableYaml(modA, "Test_Order_Table", 20);
        WriteDropTableYaml(modB, "Test_Order_Table", 99);

        var loader = ModLoader.Instance;
        bool hadPrev = loader.DropTableDatabase.TryGetValue("Test_Order_Table", out DropTableData prev);
        try
        {
            loader.LoadUserModsFromRoot(tempRoot);
            Assert.IsTrue(loader.DropTableDatabase.TryGetValue("Test_Order_Table", out DropTableData finalTable));
            Assert.AreEqual(99, finalTable.commonWeight, "StringComparer.Ordinal 마지막 순서인 mod_b가 최종 덮어쓰기되어야 합니다.");
        }
        finally
        {
            if (hadPrev) loader.DropTableDatabase["Test_Order_Table"] = prev;
            else loader.DropTableDatabase.Remove("Test_Order_Table");
        }
    }

    private static void WriteDropTableYaml(string modRoot, string id, int commonWeight)
    {
        string dir = Path.Combine(modRoot, "YAML", "DropTables");
        Directory.CreateDirectory(dir);
        string yaml = $"dropTableID: {id}\ncommonWeight: {commonWeight}\nuncommonWeight: 0\nrareWeight: 0\nuniqueWeight: 0\nallowedWeaponClasses: []\n";
        File.WriteAllText(Path.Combine(dir, id + ".yaml"), yaml, System.Text.Encoding.UTF8);
    }

    [Test]
    public void SaveSystem_ValidateSaveOrphans_DetectsMissingIdsAndAbandonPreservesMeta()
    {
        var cardDb = new Dictionary<string, CardData>
        {
            ["검격"] = new CardData { cardName = "검격" }
        };
        var relicDb = new Dictionary<string, RelicData>
        {
            ["가죽 장갑"] = new RelicData { relicName = "가죽 장갑" }
        };
        var starterKitDb = new Dictionary<string, StarterKitData>
        {
            ["warrior_starter"] = new StarterKitData
            {
                loadoutId = "warrior_starter",
                weaponClass = WeaponClass.Sword,
                isDefaultUnlocked = true,
                sortOrder = 0
            }
        };
        var battleDb = new Dictionary<string, BattleData>
        {
            ["Temple_Battle_01"] = new BattleData { battleId = "Temple_Battle_01" }
        };
        var interactableDb = new Dictionary<string, InteractableData>
        {
            ["Restore_Bonfire_Data"] = new InteractableData { interactableID = "Restore_Bonfire_Data" }
        };
        var dropTableDb = new Dictionary<string, DropTableData>
        {
            ["Default_Card_Table"] = new DropTableData { dropTableID = "Default_Card_Table" }
        };

        var orphanSave = new RunSaveData
        {
            isInDungeon = true,
            playerMemorySharp = 77,
            selectedStarterKitId = "deleted_mod_kit",
            unlockedStarterKitIds = new List<string> { "shadow_blade_starter" },
            unlockedLoreKeys = new List<string> { "warrior_starter#1" },
            clearedWeaponClasses = new List<string> { "Sword" },
            activeModIds = new List<string> { "Core", "deleted_cool_mod" },
            playerDeckCards = new List<CardSaveEntry>
            {
                new CardSaveEntry { cardId = "검격" },
                new CardSaveEntry { cardId = "deleted_mod_card" }
            },
            playerRelicStates = new List<RelicSaveEntry>
            {
                new RelicSaveEntry { relicName = "deleted_mod_relic", counter = 1 }
            },
            pendingRewards = new List<PendingRewardEntry>
            {
                new PendingRewardEntry
                {
                    rewardType = RewardType.CardChoice,
                    referenceID = "deleted_drop_table",
                    rolledCardNames = new List<string> { "deleted_rolled_card" }
                }
            }
        };

        SaveOrphanValidationResult report = SaveSystem.ValidateSaveOrphans(
            orphanSave,
            loadedModIds: new[] { "Core" },
            cardDb: cardDb,
            relicDb: relicDb,
            starterKitDb: starterKitDb,
            battleDb: battleDb,
            interactableDb: interactableDb,
            dropTableDb: dropTableDb,
            mapExistsChecker: _ => true);

        Assert.IsTrue(report.HasOrphans);
        CollectionAssert.Contains(report.MissingModIds, "deleted_cool_mod");
        Assert.AreEqual("deleted_mod_kit", report.MissingStarterKitId);
        CollectionAssert.Contains(report.MissingCardIds, "deleted_mod_card");
        CollectionAssert.Contains(report.MissingCardIds, "deleted_rolled_card");
        CollectionAssert.Contains(report.MissingRelicIds, "deleted_mod_relic");
        CollectionAssert.Contains(report.MissingDropTableIds, "deleted_drop_table");
        Assert.IsFalse(string.IsNullOrEmpty(report.BuildWarningMessage()));

        // 선택지 ②: 진행 중 런 포기 + 영구 메타 보존 + 기본 해금 무기 키트 폴백 검증
        Player player = CreateTestPlayer(out _);
        RunSaveData sanitized = SaveSystem.AbandonRunPreservingMeta(orphanSave, player, TestSaveSlot, starterKitDb);

        Assert.IsNotNull(sanitized);
        Assert.IsFalse(sanitized.isInDungeon);
        Assert.AreEqual("warrior_starter", sanitized.selectedStarterKitId, "고아 무기 키트는 기본 해금 무기 키트로 안전 폴백되어야 합니다.");
        Assert.AreEqual(77, sanitized.playerMemorySharp, "런 포기 후에도 기억의 조각이 보존되어야 합니다.");
        CollectionAssert.Contains(sanitized.unlockedStarterKitIds, "shadow_blade_starter");
        CollectionAssert.Contains(sanitized.unlockedLoreKeys, "warrior_starter#1");
        CollectionAssert.Contains(sanitized.clearedWeaponClasses, "Sword");
    }

    [Test]
    public void ConfirmDialogPrefab_ExistsHasWiredUIDialogPanelNoNestedCanvasAndIsAddressable()
    {
        const string prefabPath = "Assets/Prefab/UI/ConfirmDialog.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.IsNotNull(prefab, $"ConfirmDialog 프리팹이 존재해야 합니다: {prefabPath}");

        Assert.IsNull(prefab.GetComponentInChildren<Canvas>(true), "ConfirmDialog.prefab에는 중첩 Canvas가 없어야 합니다.");
        Assert.IsNull(prefab.GetComponentInChildren<UnityEngine.UI.CanvasScaler>(true), "ConfirmDialog.prefab에는 중첩 CanvasScaler가 없어야 합니다.");

        UIDialogPanel panel = prefab.GetComponent<UIDialogPanel>();
        Assert.IsNotNull(panel, "ConfirmDialog.prefab 루트에 UIDialogPanel이 부착되어야 합니다.");

        SerializedObject so = new SerializedObject(panel);
        Assert.IsNotNull(so.FindProperty("titleText").objectReferenceValue);
        Assert.IsNotNull(so.FindProperty("messageText").objectReferenceValue);
        Assert.IsNotNull(so.FindProperty("confirmButton").objectReferenceValue);
        Assert.IsNotNull(so.FindProperty("cancelButton").objectReferenceValue);
        Assert.IsNotNull(so.FindProperty("confirmButtonText").objectReferenceValue);
        Assert.IsNotNull(so.FindProperty("cancelButtonText").objectReferenceValue);

        var settings = AddressableAssetSettingsDefaultObject.Settings;
        Assert.IsNotNull(settings);
        string guid = AssetDatabase.AssetPathToGUID(prefabPath);
        var entry = settings.FindAssetEntry(guid);
        Assert.IsNotNull(entry, "ConfirmDialog.prefab은 Addressables UI_Prefabs 그룹에 등록되어야 합니다.");
        Assert.AreEqual(UIConstants.PANEL_CONFIRM_DIALOG, entry.address);
    }
}
