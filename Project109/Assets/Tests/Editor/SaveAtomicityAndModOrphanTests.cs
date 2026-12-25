using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using UnityEngine.TestTools;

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

    // =========================================================================
    // [155] 세이브 크래시 안전성(.bak + Flush) · 손상 무음 초기화 차단 · 실패 전파
    // =========================================================================
    [Test]
    public void AtomicSave_RotatesBackupFileAcrossConsecutiveSaves()
    {
        Player player = CreateTestPlayer(out _);
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string backupPath = savePath + ".bak";

        player.playerStat.InGameCurrencyGold = 100;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot, out string err1), err1);
        Assert.IsTrue(File.Exists(savePath));
        Assert.IsFalse(File.Exists(backupPath), "첫 저장 직후에는 이전 파일이 없으므로 .bak이 생성되지 않아야 합니다.");

        player.playerStat.InGameCurrencyGold = 200;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot, out string err2), err2);
        Assert.IsTrue(File.Exists(backupPath), "두 번째 저장 시 이전 저장본이 .bak으로 회전되어야 합니다.");
        Assert.AreEqual(100, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(backupPath, System.Text.Encoding.UTF8)).playerGold);

        player.playerStat.InGameCurrencyGold = 300;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot, out string err3), err3);
        Assert.AreEqual(300, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(savePath, System.Text.Encoding.UTF8)).playerGold);
        Assert.AreEqual(200, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(backupPath, System.Text.Encoding.UTF8)).playerGold);
        Assert.IsFalse(File.Exists(savePath + ".tmp"), "원자 교체 완료 후 .tmp 잔여 파일이 남아서는 안 됩니다.");
    }

    [Test]
    public void LoadGameData_TruncatedOrEmptyJsonPrimary_RecoversFromBackup()
    {
        Player player = CreateTestPlayer(out _);
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");

        player.playerStat.InGameCurrencyGold = 111;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        player.playerStat.InGameCurrencyGold = 222;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));

        // 1. 트렁케이티드(쓰기 중단) 주 파일 -> .bak(111G)으로 복구
        File.WriteAllText(savePath, "{\"isInDungeon\": false, \"playerGo", System.Text.Encoding.UTF8);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData recovered1, out SaveLoadStatus status1, forceReload: true));
        Assert.AreEqual(SaveLoadStatus.RecoveredFromBackup, status1);
        Assert.AreEqual(111, recovered1.playerGold);

        // 2. 빈 '{}' 주 파일 -> .bak(111G)으로 복구
        File.WriteAllText(savePath, "{}", System.Text.Encoding.UTF8);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData recovered2, out SaveLoadStatus status2, forceReload: true));
        Assert.AreEqual(SaveLoadStatus.RecoveredFromBackup, status2);
        Assert.AreEqual(111, recovered2.playerGold);
    }

    [Test]
    public void CorruptedSave_BlocksSilentInitializationAndPreservesFileOnDisk()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        player.playerStat.InGameCurrencyGold = 777;
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        const string corruptedPayload = "{corrupted_payload_truncated";
        File.WriteAllText(savePath, corruptedPayload, System.Text.Encoding.UTF8);

        LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 슬롯 \d+ 세이브 파일 및 백업이 모두 손상되었습니다\."));
        SaveLoadStatus status = gsm.ApplyLoadedSlotStateToPlayer(TestSaveSlot);

        Assert.AreEqual(SaveLoadStatus.Corrupted, status);
        Assert.AreEqual(SaveLoadStatus.Corrupted, gsm.PendingSaveLoadFailureStatus);
        Assert.AreEqual(777, player.playerStat.InGameCurrencyGold, "손상 세이브 시 InitializeDefaultPlayer 무음 초기화가 차단되어야 합니다.");
        Assert.IsTrue(File.Exists(savePath), "손상 세이브 파일은 사용자 확인 전 디스크에 그대로 보존되어야 합니다.");
        Assert.AreEqual(corruptedPayload, File.ReadAllText(savePath, System.Text.Encoding.UTF8));
    }

    [Test]
    public void TrySaveGame_PropagatesFailureAndPreservesOriginalFileOnWriteError()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string tempPath = savePath + ".tmp";

        player.playerStat.InGameCurrencyGold = 450;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        string originalJson = File.ReadAllText(savePath, System.Text.Encoding.UTF8);

        int failedSlot = -1;
        string failedReason = null;
        Action<int, string> handler = (slot, reason) =>
        {
            failedSlot = slot;
            failedReason = reason;
        };

        SaveSystem.OnSaveFailed += handler;
        try
        {
            // 1. player == null 실패 전파
            gsm.player = null;
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] GameSceneManager에 플레이어 정보가 없어 저장할 수 없습니다\."));
            Assert.IsFalse(SaveSystem.TrySaveGame(null, TestSaveSlot, out string nullErr));
            Assert.IsFalse(string.IsNullOrEmpty(nullErr));
            Assert.AreEqual(TestSaveSlot, failedSlot);
            Assert.IsFalse(string.IsNullOrEmpty(failedReason));

            // 2. .tmp 파일 배타적 잠금으로 쓰기 예외 유도 -> 원본 savePath 보존 & 실패 반환
            gsm.player = player;
            failedSlot = -1;
            failedReason = null;
            player.playerStat.InGameCurrencyGold = 999;

            using (var lockStream = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 저장 중 예외 발생:"));
                Assert.IsFalse(SaveSystem.TrySaveGame(null, TestSaveSlot, out string ioErr));
                Assert.IsFalse(string.IsNullOrEmpty(ioErr));
                Assert.AreEqual(TestSaveSlot, failedSlot);
            }

            Assert.IsTrue(File.Exists(savePath), "저장 실패 시 원본 savePath는 절대 삭제되면 안 됩니다.");
            Assert.AreEqual(originalJson, File.ReadAllText(savePath, System.Text.Encoding.UTF8));
        }
        finally
        {
            SaveSystem.OnSaveFailed -= handler;
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Test]
    public void DeleteSaveFile_RemovesPrimaryBackupAndTempResiduals()
    {
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string backupPath = savePath + ".bak";
        string tempPath = savePath + ".tmp";

        File.WriteAllText(savePath, "{}", System.Text.Encoding.UTF8);
        File.WriteAllText(backupPath, "{}", System.Text.Encoding.UTF8);
        File.WriteAllText(tempPath, "{}", System.Text.Encoding.UTF8);

        Assert.IsTrue(SaveSystem.HasSaveData(TestSaveSlot));
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        Assert.IsFalse(File.Exists(savePath));
        Assert.IsFalse(File.Exists(backupPath));
        Assert.IsFalse(File.Exists(tempPath));
        Assert.IsFalse(SaveSystem.HasSaveData(TestSaveSlot));
    }

    [Test]
    public void AtomicSave_AfterPrimaryCorruption_PreservesValidBackupUntilNextValidRotation()
    {
        Player player = CreateTestPlayer(out _);
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string backupPath = savePath + ".bak";

        player.playerStat.InGameCurrencyGold = 111;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        player.playerStat.InGameCurrencyGold = 222;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));

        // 주 파일 손상 후 .bak(111G)으로 복구 가능 상태 재현
        File.WriteAllText(savePath, "{}", System.Text.Encoding.UTF8);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData recovered, out SaveLoadStatus status, forceReload: true));
        Assert.AreEqual(SaveLoadStatus.RecoveredFromBackup, status);
        Assert.AreEqual(111, recovered.playerGold);

        // 복구 직후 첫 저장(333G): 손상된 주 파일이 기존 정상 .bak(111G)을 덮어쓰지 않아야 함
        player.playerStat.InGameCurrencyGold = 333;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot, out string err1), err1);
        Assert.AreEqual(333, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(savePath, System.Text.Encoding.UTF8)).playerGold);
        Assert.AreEqual(111, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(backupPath, System.Text.Encoding.UTF8)).playerGold,
            "손상된 구 주 파일은 기존 정상 .bak 백업을 덮어쓰면 안 됩니다.");

        // 다음 정상 저장(444G): 이제 주 파일(333G)이 유효하므로 .bak이 333G로 정상 회전되어야 함
        player.playerStat.InGameCurrencyGold = 444;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot, out string err2), err2);
        Assert.AreEqual(444, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(savePath, System.Text.Encoding.UTF8)).playerGold);
        Assert.AreEqual(333, JsonUtility.FromJson<RunSaveData>(File.ReadAllText(backupPath, System.Text.Encoding.UTF8)).playerGold);
    }

    [Test]
    public void AbandonRunPreservingMeta_OnSaveFailure_ReturnsSanitizedHideoutWithoutReloadingStaleOrphan()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        gsm.SetInDungeonState(true);
        player.playerStat.InGameCurrencyGold = 250;
        player.playerStat.InGameCurrencyMemorySharp = 77;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));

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

        var orphanSource = new RunSaveData
        {
            isInDungeon = true,
            playerMemorySharp = 77,
            selectedStarterKitId = "deleted_mod_kit",
            unlockedStarterKitIds = new List<string> { "shadow_blade_starter" },
            unlockedLoreKeys = new List<string> { "warrior_starter#1" },
            clearedWeaponClasses = new List<string> { "Sword" }
        };

        string tempPath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json.tmp");
        try
        {
            using (var lockStream = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 저장 중 예외 발생:"));
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 런 포기 후 은신처 세이브 저장 실패\(슬롯 \d+\):"));

                RunSaveData sanitized = SaveSystem.AbandonRunPreservingMeta(orphanSource, player, TestSaveSlot, starterKitDb);
                Assert.IsNotNull(sanitized);
                Assert.IsFalse(sanitized.isInDungeon, "저장 실패 시에도 디스크의 구 고아 던전 세이브(isInDungeon=true)를 재로드하면 안 됩니다.");
                Assert.AreEqual("warrior_starter", sanitized.selectedStarterKitId);
                Assert.AreEqual(77, sanitized.playerMemorySharp);
                CollectionAssert.Contains(sanitized.unlockedStarterKitIds, "shadow_blade_starter");
            }
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Test]
    public void DeleteAllSaveFilesInDirectory_IsolatesLockedFileAndDeletesRemainingFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "Project109_DeleteAllTest_" + Guid.NewGuid().ToString("N"));
        _tempDirs.Add(tempDir);
        Directory.CreateDirectory(tempDir);

        string slot1Primary = Path.Combine(tempDir, "save_1.json");
        string slot1Backup = Path.Combine(tempDir, "save_1.json.bak");
        string slot1Temp = Path.Combine(tempDir, "save_1.json.tmp");
        string slot2Primary = Path.Combine(tempDir, "save_2.json");
        string slot2Backup = Path.Combine(tempDir, "save_2.json.bak");

        File.WriteAllText(slot1Backup, "{}", System.Text.Encoding.UTF8);
        File.WriteAllText(slot1Temp, "{}", System.Text.Encoding.UTF8);
        File.WriteAllText(slot2Primary, "{}", System.Text.Encoding.UTF8);
        File.WriteAllText(slot2Backup, "{}", System.Text.Encoding.UTF8);

        // 첫 패턴(save_*.json)의 save_1.json을 잠가도 동일 패턴 후속 파일 및 .bak/.tmp 패턴까지 모두 정리되어야 함
        using (var lockStream = new FileStream(slot1Primary, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 세이브 관련 파일 삭제 중 예외 발생:"));
            SaveSystem.DeleteAllSaveFilesInDirectory(tempDir);

            Assert.IsTrue(File.Exists(slot1Primary));
            Assert.IsFalse(File.Exists(slot1Backup), "잠긴 파일과 무관한 save_1.json.bak은 삭제되어야 합니다.");
            Assert.IsFalse(File.Exists(slot1Temp), "잠긴 파일과 무관한 save_1.json.tmp는 삭제되어야 합니다.");
            Assert.IsFalse(File.Exists(slot2Primary), "잠긴 파일과 무관한 save_2.json은 삭제되어야 합니다.");
            Assert.IsFalse(File.Exists(slot2Backup), "잠긴 파일과 무관한 save_2.json.bak은 삭제되어야 합니다.");
        }
    }

    [Test]
    public void LoadGameData_And_RestoreSession_BackupOnlyCorrupted_DoesNotLogNotFoundWarning()
    {
        string backupPath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json.bak");
        File.WriteAllText(backupPath, "{corrupted_backup_only", System.Text.Encoding.UTF8);
        SaveSystem.InvalidateCache(TestSaveSlot);

        var notFoundWarnings = new List<string>();
        Application.LogCallback handler = (condition, stackTrace, type) =>
        {
            if (type == LogType.Warning && condition.Contains("존재하지 않습니다"))
            {
                notFoundWarnings.Add(condition);
            }
        };

        Application.logMessageReceived += handler;
        try
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 슬롯 \d+ 세이브 파일 및 백업이 모두 손상되었습니다\."));
            Assert.IsNull(SaveSystem.LoadGameData(TestSaveSlot, forceReload: true));

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 슬롯 \d+ 세이브 파일 및 백업이 모두 손상되었습니다\."));
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveSystem\] 슬롯 \d+의 세이브 데이터 로드에 실패했습니다\. \(상태: Corrupted\)"));
            Assert.IsFalse(SaveSystem.RestoreSession(TestSaveSlot));

            Assert.AreEqual(0, notFoundWarnings.Count, ".bak만 존재하고 손상된 경우 미존재 경고가 출력되면 안 됩니다.");
        }
        finally
        {
            Application.logMessageReceived -= handler;
        }
    }

    // =========================================================================
    // [156] 세이브 스키마 version · 마이그레이션 체인 · 고아 검증 보완
    // =========================================================================
    [Test]
    public void LegacyV0Save_MigratesToVersion1AndRestoresRelicsAndRuntimeIds()
    {
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        // version·playerRelicStates·runtimeId 필드가 없는 구버전(v0) 세이브 픽스처
        const string legacyV0Json = @"{
            ""isInDungeon"": false,
            ""currentStageLevel"": 1,
            ""playerGold"": 150,
            ""playerMemorySharp"": 12,
            ""playerCurHealth"": 80,
            ""playerRelicNames"": [""가죽 장갑"", ""붉은 부적""],
            ""playerDeckCards"": [
                { ""cardId"": ""검격"", ""appliedUpgradeId"": """", ""appliedUpgradeRatio"": 0 },
                { ""cardId"": ""방패"", ""appliedUpgradeId"": """", ""appliedUpgradeRatio"": 0 }
            ]
        }";
        File.WriteAllText(savePath, legacyV0Json, System.Text.Encoding.UTF8);

        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData migrated, out SaveLoadStatus status, forceReload: true));
        Assert.AreEqual(SaveLoadStatus.Success, status);
        Assert.AreEqual(RunSaveData.CurrentVersion, migrated.version);
        Assert.AreEqual(2, migrated.playerRelicStates.Count);
        Assert.AreEqual("가죽 장갑", migrated.playerRelicStates[0].relicName);
        Assert.AreEqual(0, migrated.playerRelicStates[0].counter);
        Assert.AreEqual("붉은 부적", migrated.playerRelicStates[1].relicName);
        Assert.AreEqual(0, migrated.playerDeckCards[0].runtimeId);
        Assert.AreEqual(1, migrated.playerDeckCards[1].runtimeId);

        // 실제 RestorePlayerData 연동 시 v0 유물·덱이 누락 없이 복원되는지 확인
        var backupRelics = new Dictionary<string, RelicData>(ModLoader.Instance.RelicDatabase);
        var backupCards = new Dictionary<string, CardData>(ModLoader.Instance.CardDatabase);
        try
        {
            ModLoader.Instance.RelicDatabase["가죽 장갑"] = new RelicData { relicName = "가죽 장갑" };
            ModLoader.Instance.RelicDatabase["붉은 부적"] = new RelicData { relicName = "붉은 부적" };
            ModLoader.Instance.CardDatabase["검격"] = new CardData { cardName = "검격" };
            ModLoader.Instance.CardDatabase["방패"] = new CardData { cardName = "방패" };

            Player player = CreateTestPlayer(out _);
            SaveSystem.RestorePlayerData(migrated, player);

            Assert.AreEqual(2, player.relicManager.GetRelics().Count);
            Assert.AreEqual(2, player.deck.CardCount);
            Assert.AreEqual(0, player.deck.GetCards()[0].runtimeID);
            Assert.AreEqual(1, player.deck.GetCards()[1].runtimeID);
            Assert.AreEqual(2, player.deck.NextRuntimeID);
        }
        finally
        {
            ModLoader.Instance.RelicDatabase.Clear();
            foreach (var kvp in backupRelics) ModLoader.Instance.RelicDatabase[kvp.Key] = kvp.Value;
            ModLoader.Instance.CardDatabase.Clear();
            foreach (var kvp in backupCards) ModLoader.Instance.CardDatabase[kvp.Key] = kvp.Value;
        }
    }

    [Test]
    public void FutureVersionSave_IsRefusedWithoutFallbackOrSilentInit()
    {
        Player player = CreateTestPlayer(out GameSceneManager gsm);
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");

        // 정상 .bak 파일 선행 확보
        player.playerStat.InGameCurrencyGold = 100;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        player.playerStat.InGameCurrencyGold = 200;
        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));

        // 미래 버전(99) 세이브로 주 파일 교체
        const string futureJson = @"{
            ""version"": 99,
            ""isInDungeon"": false,
            ""currentStageLevel"": 1,
            ""playerGold"": 500
        }";
        File.WriteAllText(savePath, futureJson, System.Text.Encoding.UTF8);

        Assert.IsFalse(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, out SaveLoadStatus status, forceReload: true));
        Assert.IsNull(loaded);
        Assert.AreEqual(SaveLoadStatus.NewerVersion, status, "미래 버전 세이브는 .bak으로 임의 다운그레이드되지 않고 즉시 거부되어야 합니다.");

        player.playerStat.InGameCurrencyGold = 777;
        SaveLoadStatus gsmStatus = gsm.ApplyLoadedSlotStateToPlayer(TestSaveSlot);
        Assert.AreEqual(SaveLoadStatus.NewerVersion, gsmStatus);
        Assert.AreEqual(SaveLoadStatus.NewerVersion, gsm.PendingSaveLoadFailureStatus);
        Assert.AreEqual(777, player.playerStat.InGameCurrencyGold, "미래 버전 세이브 시 InitializeDefaultPlayer 무음 초기화가 차단되어야 합니다.");
        Assert.AreEqual(futureJson, File.ReadAllText(savePath, System.Text.Encoding.UTF8));
    }

    [Test]
    public void ValidateSaveOrphans_DetectsMissingIdsInRolledRelicNamesAndRelicChoiceTable()
    {
        var relicDb = new Dictionary<string, RelicData>
        {
            ["가죽 장갑"] = new RelicData { relicName = "가죽 장갑" }
        };
        var dropTableDb = new Dictionary<string, DropTableData>
        {
            ["Boss_Relic_Table"] = new DropTableData { dropTableID = "Boss_Relic_Table" }
        };

        var save = new RunSaveData
        {
            isInDungeon = true,
            pendingRewards = new List<PendingRewardEntry>
            {
                new PendingRewardEntry
                {
                    rewardType = RewardType.RelicChoice,
                    referenceID = "deleted_boss_relic_table",
                    rolledRelicNames = new List<string> { "가죽 장갑", "deleted_boss_relic_A", "deleted_boss_relic_B" }
                }
            }
        };

        SaveOrphanValidationResult report = SaveSystem.ValidateSaveOrphans(
            save,
            relicDb: relicDb,
            dropTableDb: dropTableDb);

        Assert.IsTrue(report.HasOrphans);
        CollectionAssert.Contains(report.MissingRelicIds, "deleted_boss_relic_A");
        CollectionAssert.Contains(report.MissingRelicIds, "deleted_boss_relic_B");
        CollectionAssert.DoesNotContain(report.MissingRelicIds, "가죽 장갑");
        CollectionAssert.Contains(report.MissingDropTableIds, "deleted_boss_relic_table");
    }
}
