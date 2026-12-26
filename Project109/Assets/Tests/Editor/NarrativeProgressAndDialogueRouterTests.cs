using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GameItem.Types;
using NUnit.Framework;
using Project109.ModContentEditor.Core.Dialogue;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.Core.Yaml;
using UnityEngine;

/// <summary>
/// [179] 하데스식 영구 서사 진행도 플래그, 동적 상태 조건(Live Query 8종),
/// 대화 라우터(우선순위/동률/luaPredicate/폴백), 세이브 영속화(v1->v2 마이그레이션,
/// AbandonRunPreservingMeta, 고아 서사 이력 팝업 제외), Lua Choice 풀 API 및
/// ModContentEditor 통합 검증·가상 Preview 시뮬레이터 단위 테스트입니다.
/// </summary>
[TestFixture]
public class NarrativeProgressAndDialogueRouterTests
{
    private const int TestSaveSlot = 95;
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<string> _tempDirs = new List<string>();
    private LuaManager _createdLuaManager;
    private int _previousSaveSlot = 1;

    [SetUp]
    public void SetUp()
    {
        _previousSaveSlot = GameSceneManager.selectedSaveSlot;
        EditorTestResetUtility.ResetTransientSingletons();
    }

    [TearDown]
    public void TearDown()
    {
        GameSceneManager.selectedSaveSlot = _previousSaveSlot;
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        // [TearDown] 순서 준수: GameObject 먼저 정리 후 LuaManager.Dispose()
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        if (_createdLuaManager != null)
        {
            _createdLuaManager.Dispose();
            UnityEngine.Object.DestroyImmediate(_createdLuaManager.gameObject);
            _createdLuaManager = null;
        }

        EditorTestResetUtility.ResetAllTestStaticState();

        for (int i = 0; i < _tempDirs.Count; i++)
        {
            if (Directory.Exists(_tempDirs[i]))
            {
                try { Directory.Delete(_tempDirs[i], true); } catch { }
            }
        }
        _tempDirs.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Project109_NarrativeTest_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        _tempDirs.Add(path);
        return path;
    }

    private LuaManager CreateLuaManager()
    {
        var go = new GameObject("TestLuaManager_179");
        _createdLuaManager = go.AddComponent<LuaManager>();
        MethodInfo awake = typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        awake?.Invoke(_createdLuaManager, null);
        return _createdLuaManager;
    }

    private Player CreateTestSession(out GameSceneManager gsm, out RunManager runManager)
    {
        GameSceneManager.selectedSaveSlot = TestSaveSlot;

        GameObject charGo = Track(new GameObject("TestChar_179"));
        Character character = charGo.AddComponent<Character>();
        MethodInfo charAwake = typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        charAwake?.Invoke(character, null);
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 120f,
            staminaRegenPerSecond = 40f,
            moveRange = 3
        });

        Player player = new Player(character);

        GameObject gsmGo = Track(new GameObject("TestGSM_179"));
        gsm = gsmGo.AddComponent<GameSceneManager>();
        EditorTestResetUtility.SetStaticBackingField<GameSceneManager>("instance", gsm);
        typeof(GameSceneManager).GetProperty("currentSaveSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.SetValue(gsm, TestSaveSlot);
        gsm.player = player;

        GameObject runGo = Track(new GameObject("TestRunManager_179"));
        runManager = runGo.AddComponent<RunManager>();
        EditorTestResetUtility.SetStaticBackingField<RunManager>("instance", runManager);

        return player;
    }

    // =========================================================================
    // 1. 라우터 우선순위(높은 숫자 우선) 및 동률 규칙(후순위 모드 -> dialogueID 오름차순)
    // =========================================================================
    [Test]
    public void DialogueRouter_PriorityAndTieBreak_SortsDescendingPriorityThenLaterModThenDialogueIdAscending()
    {
        var state = new NarrativeProgressState();
        var ctx = new NarrativeConditionContext { TargetKey = "Hideout_Ascetic" };

        var routes = new List<DialogueRouteData>
        {
            new DialogueRouteData
            {
                routeId = "r_low",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Default",
                priority = 10,
                modLoadOrder = 0
            },
            new DialogueRouteData
            {
                routeId = "r_high_core_b",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Event_B",
                priority = 100,
                modLoadOrder = 0
            },
            new DialogueRouteData
            {
                routeId = "r_high_core_a",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Event_A",
                priority = 100,
                modLoadOrder = 0
            },
            new DialogueRouteData
            {
                routeId = "r_high_usermod",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Mod_Z",
                priority = 100,
                modLoadOrder = 2
            }
        };

        // 1) priority 100 동률 중 후순위 모드(modLoadOrder=2)가 최우선
        DialogueRouteResolution r1 = DialogueRouter.Resolve("Hideout_Ascetic", routes, state, ctx);
        Assert.IsTrue(r1.Matched);
        Assert.IsFalse(r1.IsFallback);
        Assert.AreEqual("r_high_usermod", r1.RouteId);
        Assert.AreEqual("Ascetic_Mod_Z", r1.DialogueId);

        // 2) 유저 모드 라우트 제외 시, Core 내 priority 100 동률은 dialogueID 오름차순(Ascetic_Event_A < Ascetic_Event_B)
        routes.RemoveAll(r => r.routeId == "r_high_usermod");
        DialogueRouteResolution r2 = DialogueRouter.Resolve("Hideout_Ascetic", routes, state, ctx);
        Assert.AreEqual("r_high_core_a", r2.RouteId);
        Assert.AreEqual("Ascetic_Event_A", r2.DialogueId);
    }

    // =========================================================================
    // 2. onceOnly / seenDialogueIds / onCompleteSetFlags / 폴백("USED") 동작
    // =========================================================================
    [Test]
    public void DialogueRouter_OnceOnlyAndMutations_SkipsSeenRouteAndSupportsUsedFallback()
    {
        var state = new NarrativeProgressState();
        var ctx = new NarrativeConditionContext { TargetKey = "Hideout_Ascetic" };

        var routes = new List<DialogueRouteData>
        {
            new DialogueRouteData
            {
                routeId = "r_intro",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Intro",
                priority = 50,
                onceOnly = true,
                onCompleteSetFlags = new List<NarrativeFlagMutationData>
                {
                    new NarrativeFlagMutationData { flagId = "met_ascetic", operation = NarrativeFlagMutationOp.SetBool, boolValue = true },
                    new NarrativeFlagMutationData { flagId = "ascetic_talk_count", operation = NarrativeFlagMutationOp.AddInt, intValue = 1 }
                }
            },
            new DialogueRouteData
            {
                routeId = "r_repeat",
                targetKey = "Hideout_Ascetic",
                dialogueID = "Ascetic_Repeat",
                overrideStartNodeID = "SECOND_VISIT",
                priority = 10,
                conditions = new List<NarrativeConditionData>
                {
                    new NarrativeConditionData { source = NarrativeConditionSource.FlagBool, key = "met_ascetic", boolValue = true },
                    new NarrativeConditionData { source = NarrativeConditionSource.FlagInt, key = "ascetic_talk_count", op = NarrativeComparisonOp.GreaterOrEqual, intValue = 1 }
                }
            }
        };

        // 첫 방문: r_intro 매칭
        DialogueRouteResolution first = DialogueRouter.Resolve("Hideout_Ascetic", routes, state, ctx);
        Assert.AreEqual("r_intro", first.RouteId);

        // 열람 및 완료 변이 반영
        state.MarkDialogueSeen(first.DialogueId);
        Assert.IsTrue(DialogueRouter.ApplyFlagMutations(first.MatchedRoute.onCompleteSetFlags, state));
        Assert.IsTrue(state.GetBoolFlag("met_ascetic"));
        Assert.AreEqual(1, state.GetIntFlag("ascetic_talk_count"));

        // 재방문: r_intro(onceOnly) 스킵 -> r_repeat(overrideStartNodeID="SECOND_VISIT") 매칭
        DialogueRouteResolution second = DialogueRouter.Resolve("Hideout_Ascetic", routes, state, ctx);
        Assert.AreEqual("r_repeat", second.RouteId);
        Assert.AreEqual("Ascetic_Repeat", second.DialogueId);
        Assert.AreEqual("SECOND_VISIT", second.OverrideStartNodeId);

        // 라우트 미등록 대상 + isUsed=true 시 fallbackDialogueId + "USED" 노드 자동 폴백
        var usedCtx = new NarrativeConditionContext { TargetKey = "Unknown_Bonfire", IsInteractableUsed = true };
        DialogueRouteResolution fallback = DialogueRouter.Resolve("Unknown_Bonfire", routes, state, usedCtx, fallbackDialogueId: "Restore_Bonfire_Dialogue");
        Assert.IsTrue(fallback.Matched);
        Assert.IsTrue(fallback.IsFallback);
        Assert.AreEqual("Restore_Bonfire_Dialogue", fallback.DialogueId);
        Assert.AreEqual("USED", fallback.OverrideStartNodeId);
    }

    // =========================================================================
    // 3. 동적 상태 조건(Live Query 8종) 실시간 평가 & 유물/카드 제거 시 즉시 싱크 반영
    // =========================================================================
    [Test]
    public void DynamicConditionQueries_ReflectLiveGameStateWithoutDesyncOnItemLoss()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out RunManager runManager);
        NarrativeRuntimeConditions.EnsureRegistered(force: true);

        // 카드·유물·골드·HP·무기군·층수·던전 여부 세팅
        var testCard = new CardData { cardName = "테스트_서사카드", cardType = "Attack" };
        var testRelic = new RelicData { relicName = "테스트_서사유물" };
        ModLoader.Instance.RelicDatabase[testRelic.relicName] = testRelic;

        Card addedCard = player.deck.AddCard(testCard);
        player.AddRelic(testRelic.relicName);
        player.playerStat.InGameCurrencyGold = 250;
        player.character.curHealth = 50f; // 50 / 100 = 0.5
        player.CurrentWeaponClass = WeaponClass.Dagger;
        gsm.SetInDungeonState(true);
        runManager.currentExploreMapFloor = 7;

        var ctx = new NarrativeConditionContext { IsInteractableUsed = false };

        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("isUsed", "", "==", "false", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("hasRelic", "테스트_서사유물", "==", "true", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("hasCard", "테스트_서사카드", "==", "true", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("gold", "", ">=", "200", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("hpRatio", "", "<=", "0.5", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("weaponClass", "", "==", "Dagger", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("floor", "", "==", "7", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("isInDungeon", "", "==", "true", ctx));

        // 유물·카드 제거(매각/손실) 시 별도 플래그 정리 없이도 즉시 false로 평가되어야 함 (싱크 불일치 원천 차단)
        player.RemoveRelic(testRelic.relicName);
        player.deck.RemoveCard(addedCard.runtimeID);
        player.playerStat.InGameCurrencyGold = 30;
        gsm.SetInDungeonState(false);

        Assert.IsFalse(NarrativePredicateApi.EvaluateDynamicQueryString("hasRelic", "테스트_서사유물", "==", "true", ctx));
        Assert.IsFalse(NarrativePredicateApi.EvaluateDynamicQueryString("hasCard", "테스트_서사카드", "==", "true", ctx));
        Assert.IsFalse(NarrativePredicateApi.EvaluateDynamicQueryString("gold", "", ">=", "200", ctx));
        Assert.IsFalse(NarrativePredicateApi.EvaluateDynamicQueryString("isInDungeon", "", "==", "true", ctx));
        Assert.IsTrue(NarrativePredicateApi.EvaluateDynamicQueryString("floor", "", "==", "-1", ctx));
    }

    // =========================================================================
    // 4. luaPredicate 탈출구 로드·평가 & Choice Lua 풀 플래그 API 동작 검증
    // =========================================================================
    [Test]
    public void LuaPredicateAndChoiceApi_EvaluateReadOnlyPredicateAndMutateFlags()
    {
        LuaManager luaManager = CreateLuaManager();
        Player player = CreateTestSession(out GameSceneManager gsm, out RunManager _);
        NarrativeRuntimeConditions.EnsureRegistered(force: true);

        string tempDir = CreateTempDirectory("LuaApi");
        string predPath = Path.Combine(tempDir, "CheckRichBossSlayer.lua");
        File.WriteAllText(predPath,
            "function Evaluate(ctx)\n" +
            "    return ctx:GetFlag('killed_boss_1') and ctx:GetFlagInt('talk_count') >= 2 and ctx:QueryCondition('gold', '', '>=', '100')\n" +
            "end\n",
            new UTF8Encoding(false));

        Assert.IsTrue(luaManager.LoadPredicateScript(predPath));

        ModLoader.Instance.DialogueRouteDatabase["r_pred"] = new DialogueRouteData
        {
            routeId = "r_pred",
            targetKey = "Hideout_Guide",
            dialogueID = "Guide_Secret",
            priority = 90,
            luaPredicate = "CheckRichBossSlayer"
        };

        // 조건 미충족 시 폴백
        player.playerStat.InGameCurrencyGold = 50;
        DialogueRouteResolution miss = NarrativeRuntimeConditions.ResolveRuntimeRoute(
            "Hideout_Guide", fallbackDialogueId: "Hideout_Guide_Dialogue");
        Assert.IsTrue(miss.IsFallback);
        Assert.AreEqual("Hideout_Guide_Dialogue", miss.DialogueId);

        // Choice Lua 스크립트로 풀 API(SetFlag / AddFlagInt / MarkDialogueSeen / QueryCondition) 실행
        string choicePath = Path.Combine(tempDir, "TestNarrativeChoice.lua");
        File.WriteAllText(choicePath,
            "function CanSelect(dm)\n" +
            "    return dm:QueryCondition('gold', '', '>=', '150')\n" +
            "end\n" +
            "function ExecuteChoice(dm)\n" +
            "    dm:SetFlag('killed_boss_1', true)\n" +
            "    dm:SetFlagInt('talk_count', 1)\n" +
            "    dm:AddFlagInt('talk_count', 1)\n" +
            "    dm:MarkDialogueSeen('Intro_Once')\n" +
            "end\n",
            new UTF8Encoding(false));

        Assert.IsTrue(luaManager.LoadChoiceScript(choicePath));
        Assert.IsTrue(luaManager.TryGetChoiceCallbacks("TestNarrativeChoice", out var canSelect, out _, out var execute, out _));

        GameObject dmGo = Track(new GameObject("TestDialogueManager_179"));
        DialogueManager dm = dmGo.AddComponent<DialogueManager>();

        player.playerStat.InGameCurrencyGold = 150;
        Assert.IsTrue(canSelect(dm));
        execute(dm);

        Assert.IsTrue(dm.GetFlag("killed_boss_1"));
        Assert.AreEqual(2, dm.GetFlagInt("talk_count"));
        Assert.IsTrue(dm.HasSeenDialogue("Intro_Once"));

        // 이제 luaPredicate가 true를 반환해 r_pred 라우트 선택
        DialogueRouteResolution hit = NarrativeRuntimeConditions.ResolveRuntimeRoute(
            "Hideout_Guide", fallbackDialogueId: "Hideout_Guide_Dialogue");
        Assert.IsTrue(hit.Matched);
        Assert.IsFalse(hit.IsFallback);
        Assert.AreEqual("r_pred", hit.RouteId);
        Assert.AreEqual("Guide_Secret", hit.DialogueId);
    }

    // =========================================================================
    // 5. 세이브 왕복, v1->v2 마이그레이션, AbandonRunPreservingMeta 및 고아 서사 이력 팝업 제외
    // =========================================================================
    [Test]
    public void SaveSystem_NarrativeFlagsRoundTrip_V1Migration_AbandonPreservation_AndOrphanExclusion()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out RunManager _);
        gsm.SetInDungeonState(true);

        player.UnlockLore("warrior_starter", 0);
        player.narrativeProgress.SetBoolFlag("killed_boss_1", true);
        player.narrativeProgress.SetIntFlag("ascetic_talk_count", 4);
        player.narrativeProgress.MarkDialogueSeen("Hideout_Ascetic_Dialogue");
        player.narrativeProgress.MarkDialogueSeen("DeletedMod_Secret_Dialogue");
        player.narrativeProgress.SetBoolFlag("deleted_mod_flag", true);

        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.AreEqual(RunSaveData.CurrentVersion, loaded.version);
        Assert.AreEqual(2, loaded.version);

        // 1) 왕복 복원 및 unlockedLoreKeys와 완전 분리 검증
        player.narrativeProgress.Clear();
        SaveSystem.RestorePlayerData(loaded, player);
        Assert.IsTrue(player.narrativeProgress.GetBoolFlag("killed_boss_1"));
        Assert.AreEqual(4, player.narrativeProgress.GetIntFlag("ascetic_talk_count"));
        Assert.IsTrue(player.narrativeProgress.HasSeenDialogue("Hideout_Ascetic_Dialogue"));
        Assert.IsTrue(player.narrativeProgress.HasSeenDialogue("DeletedMod_Secret_Dialogue"));
        CollectionAssert.Contains(player.unlockedLoreKeys, "warrior_starter#0");
        CollectionAssert.DoesNotContain(player.unlockedLoreKeys, "killed_boss_1");

        // 2) 삭제된 모드의 서사 플래그·열람 이력은 고아 경고 팝업 대상에서 제외(HasOrphans == false)
        SaveOrphanValidationResult orphanCheck = SaveSystem.ValidateSaveOrphans(
            loaded,
            loadedModIds: new List<string> { "Core" },
            cardDb: new Dictionary<string, CardData>(),
            relicDb: new Dictionary<string, RelicData>(),
            starterKitDb: new Dictionary<string, StarterKitData>(),
            battleDb: new Dictionary<string, BattleData>(),
            interactableDb: new Dictionary<string, InteractableData>(),
            dropTableDb: new Dictionary<string, DropTableData>());
        Assert.IsFalse(orphanCheck.HasOrphans, "삭제된 모드의 고아 서사 플래그/열람 이력은 런 포기 경고 팝업을 유발하지 않아야 합니다.");

        // 3) AbandonRunPreservingMeta 및 패배 종료 후에도 영구 서사 진행도 보존
        RunSaveData abandoned = SaveSystem.AbandonRunPreservingMeta(loaded, player, TestSaveSlot);
        Assert.IsFalse(abandoned.isInDungeon);
        Assert.IsTrue(player.narrativeProgress.GetBoolFlag("killed_boss_1"));
        Assert.AreEqual(4, player.narrativeProgress.GetIntFlag("ascetic_talk_count"));
        Assert.IsTrue(player.narrativeProgress.HasSeenDialogue("Hideout_Ascetic_Dialogue"));
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData reloadedAfterAbandon, forceReload: true));
        Assert.AreEqual(3, reloadedAfterAbandon.narrativeFlags.Count);
        Assert.AreEqual(2, reloadedAfterAbandon.seenDialogueIds.Count);

        // 4) 구버전 v1 세이브 JSON -> v2 순차 마이그레이션 무손상 로드
        string savePath = Path.Combine(Application.persistentDataPath, $"save_{TestSaveSlot}.json");
        string v1Json = "{\"version\":1,\"isInDungeon\":false,\"currentStageLevel\":1,\"playerGold\":77,\"unlockedLoreKeys\":[\"warrior_starter#0\"]}";
        File.WriteAllText(savePath, v1Json, new UTF8Encoding(false));
        SaveSystem.InvalidateCache(TestSaveSlot);

        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData migrated, forceReload: true));
        Assert.AreEqual(2, migrated.version);
        Assert.AreEqual(77, migrated.playerGold);
        Assert.NotNull(migrated.narrativeFlags);
        Assert.NotNull(migrated.seenDialogueIds);
        CollectionAssert.Contains(migrated.unlockedLoreKeys, "warrior_starter#0");
    }

    // =========================================================================
    // 6. ModContentEditor 저장소·검증기(ExternalEntryNodeIds 연동)·가상 시뮬레이터
    // =========================================================================
    [Test]
    public void ModContentEditor_RoutesFlagsValidationAndVirtualPreviewSimulator_WorkEndToEnd()
    {
        string rootDir = CreateTempDirectory("EditorWorkspace");
        string coreRoot = Path.Combine(rootDir, "Core");
        string userRoot = Path.Combine(rootDir, "UserMods");
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "NarrativeFlags"));
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "DialogueRoutes"));
        Directory.CreateDirectory(Path.Combine(coreRoot, "Scripts", "Predicates"));
        Directory.CreateDirectory(userRoot);

        var fs = new LocalModFileSystem();
        var store = new YamlDotNetDocumentStore();

        // 대화 YAML: START와 외부 진입 노드 SPECIAL_ENTRY(START에서 연결 안 됨)
        var dlg = new DialogueData
        {
            dialogueID = "Hideout_Ascetic_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode { nodeID = "START", speakerName = "고행자", lines = new List<string> { "기본 인사" }, choices = new List<ChoiceData>() },
                new DialogueNode { nodeID = "SPECIAL_ENTRY", speakerName = "고행자", lines = new List<string> { "보스 격파 축하" }, choices = new List<ChoiceData>() }
            }
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Hideout_Ascetic_Dialogue.yaml"), dlg);

        // 저장형 플래그 YAML
        var flag = new NarrativeFlagData
        {
            flagId = "killed_boss_1",
            displayName = "1막 보스 처치",
            valueType = NarrativeFlagValueType.Bool
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "NarrativeFlags", "killed_boss_1.yaml"), flag);

        // 라우트 YAML: SPECIAL_ENTRY를 overrideStartNodeID로 지정 + luaPredicate
        var route = new DialogueRouteData
        {
            routeId = "Route_Ascetic_BossClear",
            targetKey = "Hideout_Ascetic",
            dialogueID = "Hideout_Ascetic_Dialogue",
            overrideStartNodeID = "SPECIAL_ENTRY",
            priority = 80,
            conditions = new List<NarrativeConditionData>
            {
                new NarrativeConditionData { source = NarrativeConditionSource.FlagBool, key = "killed_boss_1", boolValue = true },
                new NarrativeConditionData { source = NarrativeConditionSource.DynamicQuery, key = "gold", op = NarrativeComparisonOp.GreaterOrEqual, intValue = 100 }
            },
            luaPredicate = "CustomAsceticCheck"
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "DialogueRoutes", "Route_Ascetic_BossClear.yaml"), route);
        File.WriteAllText(Path.Combine(coreRoot, "Scripts", "Predicates", "CustomAsceticCheck.lua"), "function Evaluate(ctx) return true end\n", new UTF8Encoding(false));

        var repo = new ModWorkspaceRepository(fs, store);
        repo.LoadAll(coreRoot, userRoot);
        var validator = new ModContentValidator(repo);

        // 1) DialogueRoutes의 overrideStartNodeID("SPECIAL_ENTRY")가 ExternalEntryNodeIds에 자동 합산되어 ORPHAN_NODE 경고가 없어야 함
        ModRecord<DialogueData> dlgRec = repo.GetDialoguesForActiveMod(true)[0];
        List<ValidationIssue> dlgIssues = validator.ValidateDialogue(dlgRec);
        Assert.IsFalse(dlgIssues.Exists(i => i.Code == "ORPHAN_NODE"),
            "DialogueRoute.overrideStartNodeID로 참조되는 노드는 ORPHAN_NODE로 경고되지 않아야 합니다.");

        // 2) 정상 라우트 검증 오류 0건
        ModRecord<DialogueRouteData> routeRec = repo.GetDialogueRoutesForActiveMod(true)[0];
        List<ValidationIssue> routeIssues = validator.ValidateDialogueRoute(routeRec);
        Assert.IsFalse(ModContentValidator.HasErrors(routeIssues), "정상 라우트 검증에 오류가 없어야 합니다.");

        // 3) 잘못된 동적 조건 키 및 미존재 overrideStartNodeID는 Error 차단
        var badRouteRec = repo.AddNewDialogueRoute(new DialogueRouteData
        {
            routeId = "Route_Broken",
            targetKey = "Hideout_Ascetic",
            dialogueID = "Hideout_Ascetic_Dialogue",
            overrideStartNodeID = "NON_EXISTENT_NODE",
            conditions = new List<NarrativeConditionData>
            {
                new NarrativeConditionData { source = NarrativeConditionSource.DynamicQuery, key = "unknown_query_key" }
            }
        });
        List<ValidationIssue> badIssues = validator.ValidateDialogueRoute(badRouteRec);
        Assert.IsTrue(badIssues.Exists(i => i.Code == "ROUTE_OVERRIDE_NODE_MISSING"));
        Assert.IsTrue(badIssues.Exists(i => i.Code == "DYNAMIC_QUERY_UNKNOWN"));

        // 4) 가상 Preview 시뮬레이터(부작용 0, Lua 미실행 토글 우회) 검증
        var virtualState = new DialogueVirtualNarrativeState
        {
            Gold = 150
        };
        virtualState.Flags.SetBoolFlag("killed_boss_1", true);
        virtualState.SetLuaPredicateToggle("CustomAsceticCheck", false);

        var traces = new List<DialogueRouteCandidateTrace>();
        DialogueRouteResolution simFail = virtualState.SimulateRoute(
            "Hideout_Ascetic",
            new[] { route },
            new Dictionary<string, NarrativeFlagData> { { flag.flagId, flag } },
            fallbackDialogueId: "Hideout_Ascetic_Dialogue",
            outTraces: traces);
        Assert.IsTrue(simFail.IsFallback, "가상 luaPredicate가 false이면 폴백이어야 합니다.");
        Assert.AreEqual(1, traces.Count);
        Assert.IsFalse(traces[0].IsMatched);

        virtualState.SetLuaPredicateToggle("CustomAsceticCheck", true);
        DialogueRouteResolution simPass = virtualState.SimulateRoute(
            "Hideout_Ascetic",
            new[] { route },
            new Dictionary<string, NarrativeFlagData> { { flag.flagId, flag } },
            fallbackDialogueId: "Hideout_Ascetic_Dialogue",
            outTraces: traces);
        Assert.IsTrue(simPass.Matched);
        Assert.IsFalse(simPass.IsFallback);
        Assert.AreEqual("Route_Ascetic_BossClear", simPass.RouteId);
        Assert.AreEqual("SPECIAL_ENTRY", simPass.OverrideStartNodeId);
    }

    [Test]
    public void WeaponClassCondition_And_OnCompleteSetFlags_ValidateWithoutFalseErrors()
    {
        // 1) weaponClass는 targetId가 불필요하며 ValueSuggestionKind == WeaponClass여야 함
        Assert.IsTrue(NarrativeConditionRegistry.TryGetDefinition(NarrativeConditionRegistry.KeyWeaponClass, out NarrativeConditionDefinition wcDef));
        Assert.IsFalse(wcDef.RequiresTargetId, "weaponClass 동적 조건은 targetId를 요구하지 않아야 합니다.");
        Assert.AreEqual(NarrativeConditionTargetKind.WeaponClass, wcDef.ValueSuggestionKind);

        string root = CreateTempDirectory("WeaponClassRouteVal");
        string coreRoot = Path.Combine(root, "Core");
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "Dialogues"));
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "NarrativeFlags"));
        Directory.CreateDirectory(Path.Combine(coreRoot, "YAML", "DialogueRoutes"));

        var fs = new LocalModFileSystem();
        var store = new YamlDotNetDocumentStore();

        var dlg = new DialogueData
        {
            dialogueID = "Weapon_Check_Dialogue",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode { nodeID = "START", speakerName = "대장장이", lines = new List<string> { "검을 들고 있군." }, choices = new List<ChoiceData>() }
            }
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "Dialogues", "Weapon_Check_Dialogue.yaml"), dlg);

        var boolFlag = new NarrativeFlagData
        {
            flagId = "met_smith",
            displayName = "대장장이 조우",
            valueType = NarrativeFlagValueType.Bool
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "NarrativeFlags", "met_smith.yaml"), boolFlag);

        var validRoute = new DialogueRouteData
        {
            routeId = "Route_Weapon_Sword",
            targetKey = "Hideout_Smith",
            dialogueID = "Weapon_Check_Dialogue",
            priority = 20,
            conditions = new List<NarrativeConditionData>
            {
                new NarrativeConditionData
                {
                    source = NarrativeConditionSource.DynamicQuery,
                    key = NarrativeConditionRegistry.KeyWeaponClass,
                    op = NarrativeComparisonOp.Equal,
                    targetId = string.Empty,
                    stringValue = "Sword"
                }
            }
        };
        store.Save(fs, Path.Combine(coreRoot, "YAML", "DialogueRoutes", "Route_Weapon_Sword.yaml"), validRoute);

        var repo = new ModWorkspaceRepository(fs, store);
        repo.LoadAll(coreRoot, null);
        var validator = new ModContentValidator(repo);

        // 유효한 weaponClass(targetId="", stringValue="Sword") 라우트는 Error 0건
        ModRecord<DialogueRouteData> validRec = repo.GetDialogueRoutesForActiveMod(true)[0];
        List<ValidationIssue> validIssues = validator.ValidateDialogueRoute(validRec);
        Assert.IsFalse(ModContentValidator.HasErrors(validIssues), "유효한 weaponClass 라우트는 오류가 없어야 합니다.");

        // stringValue 빈값 Error + 미정의 WeaponClass Warning + onCompleteSetFlags MarkSeen 누락/타입 불일치 Warning 검증
        var invalidRec = repo.AddNewDialogueRoute(new DialogueRouteData
        {
            routeId = "Route_Weapon_Invalid",
            targetKey = "Hideout_Smith",
            dialogueID = "Weapon_Check_Dialogue",
            conditions = new List<NarrativeConditionData>
            {
                new NarrativeConditionData { source = NarrativeConditionSource.DynamicQuery, key = "weaponClass", stringValue = "" },
                new NarrativeConditionData { source = NarrativeConditionSource.DynamicQuery, key = "weaponClass", stringValue = "UnknownBlade" }
            },
            onCompleteSetFlags = new List<NarrativeFlagMutationData>
            {
                new NarrativeFlagMutationData { operation = NarrativeFlagMutationOp.MarkSeen, flagId = "Missing_Dialogue_Id" },
                new NarrativeFlagMutationData { operation = NarrativeFlagMutationOp.AddInt, flagId = "met_smith", intValue = 1 }
            }
        });

        List<ValidationIssue> invalidIssues = validator.ValidateDialogueRoute(invalidRec);
        Assert.IsTrue(invalidIssues.Exists(i => i.Code == "DYNAMIC_QUERY_VALUE_EMPTY" && i.Severity == ValidationSeverity.Error));
        Assert.IsTrue(invalidIssues.Exists(i => i.Code == "DYNAMIC_QUERY_WEAPON_CLASS_INVALID" && i.Severity == ValidationSeverity.Warning));
        Assert.IsTrue(invalidIssues.Exists(i => i.Code == "MUTATION_SEEN_DIALOGUE_MISSING" && i.Severity == ValidationSeverity.Warning));
        Assert.IsTrue(invalidIssues.Exists(i => i.Code == "MUTATION_FLAG_TYPE_MISMATCH" && i.Severity == ValidationSeverity.Warning));
    }

    [Test]
    public void AddIntMutation_RespectsDefaultIntValue_AndVirtualStateNormalizesPredicateKey()
    {
        var state = new NarrativeProgressState();
        var flagDefs = new Dictionary<string, NarrativeFlagData>(StringComparer.Ordinal)
        {
            ["npc_affinity"] = new NarrativeFlagData
            {
                flagId = "npc_affinity",
                valueType = NarrativeFlagValueType.Int,
                defaultIntValue = 50
            }
        };

        var mutations = new List<NarrativeFlagMutationData>
        {
            new NarrativeFlagMutationData
            {
                flagId = "npc_affinity",
                operation = NarrativeFlagMutationOp.AddInt,
                intValue = 10
            }
        };

        Assert.IsTrue(DialogueRouter.ApplyFlagMutations(mutations, state, flagDefs));
        Assert.AreEqual(60, state.GetIntFlag("npc_affinity", 50), "미설정 정수 플래그 AddInt는 defaultIntValue(50) 기준으로 가산되어야 합니다.");

        // DialogueVirtualNarrativeState luaPredicate 키 정규화 확인 (.lua/경로 포함 여부 무관하게 일치)
        var virtualState = new DialogueVirtualNarrativeState();
        virtualState.SetLuaPredicateToggle("CheckBoss", true);
        Assert.IsTrue(virtualState.GetLuaPredicateToggle("CheckBoss.lua"));
        Assert.IsTrue(virtualState.GetLuaPredicateToggle("Scripts/Predicates/CheckBoss.lua"));

        var routeWithExt = new DialogueRouteData
        {
            routeId = "Route_PredExt",
            targetKey = "Hideout_Guide",
            dialogueID = "Guide_Special",
            luaPredicate = "CheckBoss.lua"
        };
        DialogueRouteResolution res = virtualState.SimulateRoute("Hideout_Guide", new[] { routeWithExt });
        Assert.IsTrue(res.Matched && !res.IsFallback, "확장자가 포함된 luaPredicate도 가상 토글 키 정규화로 매칭되어야 합니다.");
    }

    [Test]
    public void DialogueManager_HideoutChoiceFlagAndOnceOnlySeen_PersistsToDiskOnEndDialogue()
    {
        Player player = CreateTestSession(out GameSceneManager gsm, out _);
        gsm.SetInDungeonState(false);

        GameObject dmGo = Track(new GameObject("TestDialogueManager_179"));
        DialogueManager dm = dmGo.AddComponent<DialogueManager>();
        MethodInfo dmAwake = typeof(DialogueManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        dmAwake?.Invoke(dm, null);

        // 1) 은신처(비던전)에서 Choice Lua가 SetFlag 호출 후 EndDialogue -> 디스크 영속화 확인
        dm.SetFlag("hideout_secret_unlocked", true);
        dm.AddFlagInt("hideout_talk_count", 2);
        dm.EndDialogue();

        Assert.IsTrue(SaveSystem.HasSaveData(TestSaveSlot), "은신처에서 서사 플래그 변경 후 EndDialogue 시 세이브 파일이 저장되어야 합니다.");
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded1, forceReload: true));
        Assert.IsNotNull(loaded1);
        var restored1 = new NarrativeProgressState();
        restored1.RestoreFromSave(loaded1.narrativeFlags, loaded1.seenDialogueIds);
        Assert.IsTrue(restored1.GetBoolFlag("hideout_secret_unlocked"));
        Assert.AreEqual(2, restored1.GetIntFlag("hideout_talk_count"));

        // 2) 은신처에서 onCompleteSetFlags 없는 onceOnly 대화 열람(MarkDialogueSeen) 후 EndDialogue -> 디스크 영속화 확인
        SaveSystem.DeleteSaveFile(TestSaveSlot);
        dm.MarkDialogueSeen("Hideout_Ascetic_OnceOnly");
        dm.EndDialogue();

        Assert.IsTrue(SaveSystem.HasSaveData(TestSaveSlot), "은신처에서 신규 seenDialogueIds 기록 후 EndDialogue 시 세이브 파일이 저장되어야 합니다.");
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded2, forceReload: true));
        Assert.IsNotNull(loaded2);
        Assert.IsTrue(loaded2.seenDialogueIds != null && loaded2.seenDialogueIds.Contains("Hideout_Ascetic_OnceOnly"),
            "열람한 onceOnly 대화 ID가 디스크 세이브에 영속화되어야 합니다.");
    }
}
