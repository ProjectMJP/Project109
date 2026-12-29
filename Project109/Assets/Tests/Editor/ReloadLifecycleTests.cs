using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

[TestFixture]
public class ReloadLifecycleTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<string> _tempDirectories = new List<string>();
    private LuaManager _createdLuaManager;

    [TearDown]
    public void TearDown()
    {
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
            _createdLuaManager = null;
            EditorTestResetUtility.ResetLuaAndModStaticState();
        }
        else
        {
            ModAssetLoader.ReleaseRuntimeIcons();
        }

        EditorTestResetUtility.ResetTransientSingletons();

        for (int i = _tempDirectories.Count - 1; i >= 0; i--)
        {
            string dir = _tempDirectories[i];
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        _tempDirectories.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private PlayerInputController CreateMockInputController()
    {
        GameObject inputGo = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController inputCtrl = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", inputCtrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        return inputCtrl;
    }

    private (GameSceneManager gsm, Player player, Character character) CreateMockGameScenePlayer()
    {
        GameObject gsmGo = Track(new GameObject("TestGameSceneManager"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticAutoProperty<GameSceneManager>("instance", gsm);

        GameObject charGo = Track(new GameObject("TestPlayerCharacter"));
        Character character = charGo.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 10f,
            staminaRegenPerSecond = 1f,
            moveStaminaCost = 4
        });

        Player player = new Player(character);
        gsm.player = player;
        return (gsm, player, character);
    }

    private RunManager CreateMockRunManager(bool callAwake)
    {
        GameObject runGo = Track(new GameObject("TestRunManager"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        if (callAwake)
        {
            InvokePrivateMethod(runManager, "Awake");
        }
        else
        {
            SetStaticAutoProperty<RunManager>("instance", runManager);
            runManager.exploreMapManager = new ExploreMapManager();
            runManager.currentStage = new StageManager();
            BattleManager bm = new BattleManager();
            bm.Initialize();
            typeof(RunManager).GetProperty("battleManager", BindingFlags.Instance | BindingFlags.Public)?.SetValue(runManager, bm);
        }
        return runManager;
    }

    private static int GetTouchClickSubscriberCount(PlayerInputController inputCtrl)
    {
        FieldInfo field = typeof(PlayerInputController).GetField("OnTouchClickEvent", BindingFlags.Instance | BindingFlags.NonPublic);
        Delegate del = field != null ? field.GetValue(inputCtrl) as Delegate : null;
        return del != null ? del.GetInvocationList().Length : 0;
    }

    private static void InvokePrivateMethod(object target, string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"메서드 '{methodName}'를 {target.GetType().Name}에서 찾을 수 없습니다.");
        method.Invoke(target, null);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"필드 '{fieldName}'를 {target.GetType().Name}에서 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        field?.SetValue(null, value);
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        prop?.SetValue(null, value);
    }

    [Test]
    public void PlayerExploreController_Activate_IsIdempotent_AndDeactivateUnsubscribesCleanly()
    {
        PlayerInputController inputCtrl = CreateMockInputController();
        var (_, player, _) = CreateMockGameScenePlayer();
        PlayerExploreController exploreCtrl = new PlayerExploreController(player);

        Assert.AreEqual(0, GetTouchClickSubscriberCount(inputCtrl));

        exploreCtrl.Activate();
        exploreCtrl.Activate();
        Assert.AreEqual(1, GetTouchClickSubscriberCount(inputCtrl));

        exploreCtrl.Deactivate();
        Assert.AreEqual(0, GetTouchClickSubscriberCount(inputCtrl));
    }

    [Test]
    public void RunManager_PreStart_ExploreNodeResume_ActivatesExploreControllerAndSurvivesStart()
    {
        PlayerInputController inputCtrl = CreateMockInputController();
        CreateMockGameScenePlayer();
        RunManager runManager = CreateMockRunManager(callAwake: false);

        // 미클리어 탐색(상점) 노드가 복원된 직후 Start() 이전 시점 시뮬레이션
        ExploreMapData mapData = new ExploreMapData();
        ExploreFloorData floor0 = new ExploreFloorData();
        ExploreNode storeNode = new ExploreNode(0, 0)
        {
            isRevealed = true,
            isCleared = false
        };
        storeNode.encounterData.encountType = EncountType.Store;
        floor0.nodes.Add(storeNode);
        mapData.floors.Add(floor0);

        RunSaveData saveData = new RunSaveData
        {
            isInDungeon = true,
            currentMapName = "Temple",
            currentStageLevel = 1,
            currentExploreMapFloor = 0,
            currentExploreNodeFloor = 0,
            currentExploreNodeIndex = 0,
            exploreMapData = mapData
        };

        SaveSystem.RestoreRunData(saveData, runManager);
        Assert.AreSame(storeNode, runManager.currentExploreNode);

        // Start() 이전 OnMapStateChanged(None) 호출 시 선초기화 + 탐색 입력 활성화 보장
        runManager.OnMapStateChanged(MapState.None);

        Assert.IsNotNull(runManager.playerExploreController);
        Assert.IsNotNull(runManager.playerBattleController);
        Assert.AreSame(runManager.playerExploreController, runManager.activePlayerController);
        Assert.AreEqual(1, GetTouchClickSubscriberCount(inputCtrl));

        PlayerExploreController createdExplore = runManager.playerExploreController;
        PlayerBattleController createdBattle = runManager.playerBattleController;

        // 다음 프레임 Start()가 실행되더라도 컨트롤러를 재생성하거나 중복 구독하지 않음
        InvokePrivateMethod(runManager, "Start");

        Assert.AreSame(createdExplore, runManager.playerExploreController);
        Assert.AreSame(createdBattle, runManager.playerBattleController);
        Assert.AreSame(createdExplore, runManager.activePlayerController);
        Assert.AreEqual(1, GetTouchClickSubscriberCount(inputCtrl));
    }

    [Test]
    public void RunManager_PreStart_BattleStateTransition_DoesNotGetOverwrittenByStart()
    {
        PlayerInputController inputCtrl = CreateMockInputController();
        CreateMockGameScenePlayer();
        RunManager runManager = CreateMockRunManager(callAwake: false);
        runManager.currentStage.currentMapState = MapState.Battle;

        // Start() 이전 시점에 전투 상태로 진입
        runManager.OnMapStateChanged(MapState.Battle);

        Assert.IsNotNull(runManager.playerBattleController);
        Assert.IsNotNull(runManager.playerExploreController);
        Assert.AreSame(runManager.playerBattleController, runManager.activePlayerController);
        Assert.AreEqual(0, GetTouchClickSubscriberCount(inputCtrl));

        PlayerBattleController createdBattle = runManager.playerBattleController;

        // 다음 프레임 Start()가 실행되어도 Battle 활성 컨트롤러와 상태를 유지해야 함
        InvokePrivateMethod(runManager, "Start");

        Assert.AreSame(createdBattle, runManager.playerBattleController);
        Assert.AreSame(createdBattle, runManager.activePlayerController);
        Assert.AreEqual(0, GetTouchClickSubscriberCount(inputCtrl));
    }

    [Test]
    public void BattleManager_InitBattle_WithNullCombatants_FailsFastWithoutException()
    {
        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();

        LogAssert.Expect(LogType.Error, "[BattleManager] InitBattle: playerTeam에 null 컨트롤러 또는 controlledCharacter가 null인 요소가 전달되었습니다.");
        LogAssert.Expect(LogType.Error, "[BattleManager] InitBattle: enemyTeam에 null 컨트롤러 또는 controlledCharacter가 null인 요소가 전달되었습니다.");
        LogAssert.Expect(LogType.Error, "[BattleManager] InitBattle: 유효한 플레이어 전투원이 없어 전투 초기화를 중단합니다.");

        Assert.DoesNotThrow(() =>
        {
            battleManager.InitBattle(
                new List<ICharacterController> { null },
                new List<ICharacterController> { null });
        });
        Assert.AreEqual(BattleState.None, battleManager.battleState);

        var (_, player, _) = CreateMockGameScenePlayer();
        PlayerBattleController validPlayerCtrl = new PlayerBattleController(player);

        LogAssert.Expect(LogType.Error, "[BattleManager] InitBattle: enemyTeam에 null 컨트롤러 또는 controlledCharacter가 null인 요소가 전달되었습니다.");
        Assert.DoesNotThrow(() =>
        {
            battleManager.InitBattle(
                new List<ICharacterController> { validPlayerCtrl },
                new List<ICharacterController> { null });
        });
        Assert.AreEqual(BattleState.Combat, battleManager.battleState);

        battleManager.Dispose();
    }

    [Test]
    public void CharacterUIController_JoinedBattleBeforeStart_PreservesActiveStateAndSingleEventBusEntry()
    {
        GameObject enemyGo = Track(new GameObject("TestEnemyCharacter"));
        Character enemyChar = enemyGo.AddComponent<Character>();
        CharacterUIController uiCtrl = enemyGo.AddComponent<CharacterUIController>();

        InvokePrivateMethod(enemyChar, "Awake");
        InvokePrivateMethod(uiCtrl, "Awake");

        // 동적 스폰 프레임: Start() 실행 전 전투 합류 이벤트 발생
        enemyChar.NotifyJoinedBattle();
        Assert.IsTrue(GetPrivateField<bool>(uiCtrl, "_isBattleActive"));

        // 다음 프레임 Start() 실행 시 _isBattleActive가 HideUI()로 덮어써지지 않아야 함
        InvokePrivateMethod(uiCtrl, "Start");
        Assert.IsTrue(GetPrivateField<bool>(uiCtrl, "_isBattleActive"));
        Assert.IsTrue(GetPrivateField<bool>(uiCtrl, "_isEventBusRegistered"));

        // EventBus 중복 등록 없이 1회 DispatchBattleEnd로 정상 종료 처리 확인
        CombatEventDispatcher.DispatchBattleEnd(enemyChar.eventBus);
        Assert.IsFalse(GetPrivateField<bool>(uiCtrl, "_isBattleActive"));
    }

    [Test]
    public void ExploreMapManager_ConstructedBeforeBattleListLoaded_RefreshesPickerOnGenerateMap()
    {
        var battleDb = ModLoader.Instance.BattleDatabase;
        var backupBattles = new Dictionary<string, BattleData>(battleDb);

        try
        {
            battleDb.Clear();

            // 생성 시점에는 BattleDatabase가 아직 비어있음
            ExploreMapManager manager = new ExploreMapManager();

            BattleData testBattle = new BattleData
            {
                battleId = "Battle_Reload_Test_01",
                dataPath = "Battle_Reload_Test_01",
                battleDataName = "ReloadTestBattle"
            };
            battleDb[testBattle.ID] = testBattle;

            manager.GenerateMap(5, 0, LocationTypeRegistry.DefaultLocationKey);

            bool foundAssignedCombatId = false;
            foreach (ExploreFloorData floor in manager.MapData.floors)
            {
                foreach (ExploreNode node in floor.nodes)
                {
                    if (node.encounterData.encountType.IsCombat() && node.encounterData.battleDataId == "Battle_Reload_Test_01")
                    {
                        foundAssignedCombatId = true;
                        break;
                    }
                }
                if (foundAssignedCombatId) break;
            }

            Assert.IsTrue(foundAssignedCombatId, "초기화 지연 후 로드된 ModLoader.BattleDatabase가 전투 노드에 반영되어야 합니다.");
        }
        finally
        {
            battleDb.Clear();
            foreach (var kvp in backupBattles)
            {
                battleDb[kvp.Key] = kvp.Value;
            }
        }
    }

    [Test]
    public void ImageLoader_LoadCustomSprite_DestroysTemporaryTextureOnDecodeFailure_AndDestroysValidResourceCleanly()
    {
        string tempDir = CreateTempDirectory("ImageLoaderTest");
        string corruptName = $"corrupt_decode_{Guid.NewGuid():N}";
        string corruptPath = Path.Combine(tempDir, corruptName + ".png");
        File.WriteAllBytes(corruptPath, new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44 });

        // 디코딩 실패 시 null을 반환하고 임시 Texture2D가 메모리에 남지 않아야 함
        Sprite corruptSprite = ImageLoader.LoadCustomSprite(corruptPath);
        Assert.IsNull(corruptSprite);

        Texture2D[] allTextures = Resources.FindObjectsOfTypeAll<Texture2D>();
        bool foundLeakedTempTexture = false;
        for (int i = 0; i < allTextures.Length; i++)
        {
            if (allTextures[i] != null && string.Equals(allTextures[i].name, corruptName, StringComparison.Ordinal))
            {
                foundLeakedTempTexture = true;
                break;
            }
        }
        Assert.IsFalse(foundLeakedTempTexture, "ImageLoader.LoadCustomSprite 디코딩 실패 시 임시 Texture2D가 즉시 파괴되어야 합니다.");

        // 정상 PNG는 로드 후 HideAndDontSave를 유지하며 DestroySpriteAndTexture로 Sprite/Texture2D 모두 해제됨
        string validPath = Path.Combine(tempDir, "valid_icon.png");
        WriteValidPngFile(validPath);

        Sprite validSprite = ImageLoader.LoadCustomSprite(validPath);
        Assert.IsNotNull(validSprite);
        Assert.IsNotNull(validSprite.texture);
        Texture2D validTex = validSprite.texture;
        Assert.AreEqual(HideFlags.HideAndDontSave, validSprite.hideFlags);
        Assert.AreEqual(HideFlags.HideAndDontSave, validTex.hideFlags);

        ImageLoader.DestroySpriteAndTexture(validSprite, validTex);
        Assert.IsTrue(validSprite == null);
        Assert.IsTrue(validTex == null);
    }

    [Test]
    public void ModAssetLoader_SharesSamePathIcons_AndReleasesAllRuntimeSpritesAndTextures()
    {
        ModAssetLoader.ReleaseRuntimeIcons();
        Assert.AreEqual(0, ModAssetLoader.CachedRuntimeIconCount);

        string tempModDir = CreateTempDirectory("ModAssetIconCacheTest");
        string cardIconsDir = Path.Combine(tempModDir, "Icons", "Cards");
        string kitIconsDir = Path.Combine(tempModDir, "Icons", "StarterKits");
        Directory.CreateDirectory(cardIconsDir);
        Directory.CreateDirectory(kitIconsDir);

        WriteValidPngFile(Path.Combine(cardIconsDir, "Default.png"));
        WriteValidPngFile(Path.Combine(kitIconsDir, "TestKit.png"));

        // 서로 다른 카드가 Default.png로 폴백할 때 동일 Sprite/Texture2D를 공유해야 함
        Assert.IsTrue(ModAssetLoader.TryLoadIconWithFallback(tempModDir, "Cards", "CardMissingA", 256, out Sprite spriteA));
        Assert.IsTrue(ModAssetLoader.TryLoadIconWithFallback(tempModDir, "Cards", "CardMissingB", 256, out Sprite spriteB));
        Assert.IsNotNull(spriteA);
        Assert.AreSame(spriteA, spriteB, "동일 Default.png 폴백 아이콘은 중복 디코딩 없이 동일 Sprite를 공유해야 합니다.");
        Assert.AreSame(spriteA.texture, spriteB.texture);
        Assert.AreEqual(1, ModAssetLoader.CachedRuntimeIconCount);

        // StarterKitData도 ModAssetLoader를 경유하여 추적·공유되어야 함
        StarterKitData kit1 = new StarterKitData { loadoutId = "TestKit" };
        StarterKitData kit2 = new StarterKitData { loadoutId = "TestKit" };
        Assert.IsTrue(kit1.ResolveAndValidate(tempModDir));
        Assert.IsTrue(kit2.ResolveAndValidate(tempModDir));
        Assert.IsNotNull(kit1.weaponSprite);
        Assert.AreSame(kit1.weaponSprite, kit2.weaponSprite);
        Assert.AreEqual(2, ModAssetLoader.CachedRuntimeIconCount);

        Texture2D defaultTex = spriteA.texture;
        Sprite kitSprite = kit1.weaponSprite;
        Texture2D kitTex = kitSprite.texture;

        // SubsystemRegistration ResetStaticState 호출 시 모든 추적 Sprite/Texture2D가 파괴되고 캐시가 비워짐
        AssertHasSubsystemRegistrationAttribute(typeof(ModAssetLoader), "ResetStaticState");
        EditorTestResetUtility.InvokeStaticMethod(typeof(ModAssetLoader), "ResetStaticState");

        Assert.AreEqual(0, ModAssetLoader.CachedRuntimeIconCount);
        Assert.IsTrue(spriteA == null);
        Assert.IsTrue(defaultTex == null);
        Assert.IsTrue(kitSprite == null);
        Assert.IsTrue(kitTex == null);
    }

    [Test]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void ModLoader_ReloadAndReset_ReleasesRuntimeIcons_AndInvalidatesCompendiumCache()
    {
        EditorTestResetUtility.ResetLuaAndModStaticState();

        GameObject luaGo = Track(new GameObject("TestLuaManager_ModReload"));
        _createdLuaManager = luaGo.AddComponent<LuaManager>();
        InvokePrivateMethod(_createdLuaManager, "Awake");

        // 1회차 모드 로드 및 도감 캐시 구축
        ModLoader.Instance.LoadAllMods();
        Assert.Greater(ModLoader.Instance.RelicDatabase.Count, 1);
        Assert.Greater(ModAssetLoader.CachedRuntimeIconCount, 0);

        // Core 유물들이 Icons/Relics/Default.png를 단일 인스턴스로 공유하는지 확인
        Sprite sharedRelicSprite = null;
        int sharedCount = 0;
        foreach (RelicData relic in ModLoader.Instance.RelicDatabase.Values)
        {
            if (relic != null && relic.iconSprite != null)
            {
                if (sharedRelicSprite == null)
                {
                    sharedRelicSprite = relic.iconSprite;
                }
                if (ReferenceEquals(sharedRelicSprite, relic.iconSprite))
                {
                    sharedCount++;
                }
            }
        }
        Assert.IsNotNull(sharedRelicSprite, "Core 유물 기본 아이콘(Default.png)이 로드되어야 합니다.");
        Assert.Greater(sharedCount, 1, "동일 Default.png를 참조하는 Core 유물들이 동일 Sprite를 공유해야 합니다.");
        Texture2D firstLoadRelicTex = sharedRelicSprite.texture;
        Assert.IsNotNull(firstLoadRelicTex);

        IReadOnlyList<Card> firstCompendiumCards = CompendiumCatalogService.GetCards();
        IReadOnlyList<RelicData> firstCompendiumRelics = CompendiumCatalogService.GetRelics();
        Assert.Greater(firstCompendiumCards.Count, 0);
        Assert.Greater(firstCompendiumRelics.Count, 0);

        Card firstCachedCard = firstCompendiumCards[0];
        CardData firstCachedCardData = firstCachedCard.cardData;
        Assert.IsNotNull(firstCachedCardData.luaPrototype);

        // 2회차 ModLoader.LoadAllMods() 재호출: 도감 캐시 무효화 + 구 런타임 아이콘/Lua 해제 + 신규 재로드 보장
        ModLoader.Instance.LoadAllMods();

        Assert.AreEqual(0, CompendiumCatalogService.CachedCards.Count, "ModLoader.LoadAllMods() 재호출 시 도감 카드 캐시가 즉시 무효화되어야 합니다.");
        Assert.IsTrue(firstCachedCard.IsDisposed, "이전 도감 카드 인스턴스의 Lua 리소스가 해제되어야 합니다.");
        Assert.IsNull(firstCachedCardData.luaPrototype, "이전 CardData의 luaPrototype이 해제되어야 합니다.");
        Assert.IsTrue(sharedRelicSprite == null, "이전 모드의 런타임 로드 아이콘 Sprite가 파괴되어야 합니다.");
        Assert.IsTrue(firstLoadRelicTex == null, "이전 모드의 런타임 로드 아이콘 Texture2D가 파괴되어야 합니다.");

        // 재로드 후 도감 재구축 시 유효한 신규 CardData/luaPrototype/아이콘이 반환되어야 함
        IReadOnlyList<Card> secondCompendiumCards = CompendiumCatalogService.GetCards();
        IReadOnlyList<RelicData> secondCompendiumRelics = CompendiumCatalogService.GetRelics();
        Assert.Greater(secondCompendiumCards.Count, 0);
        Assert.Greater(secondCompendiumRelics.Count, 0);
        Assert.IsFalse(secondCompendiumCards[0].IsDisposed);
        Assert.IsNotNull(secondCompendiumCards[0].cardData.luaPrototype);

        Sprite secondRelicSprite = null;
        foreach (RelicData relic in secondCompendiumRelics)
        {
            if (relic != null && relic.iconSprite != null)
            {
                secondRelicSprite = relic.iconSprite;
                break;
            }
        }
        Assert.IsNotNull(secondRelicSprite);
        Texture2D secondRelicTex = secondRelicSprite.texture;
        Assert.IsNotNull(secondRelicTex);

        // ModLoader.ResetStaticState() 호출 시 도감 캐시 및 런타임 아이콘이 일괄 정리되어야 함
        AssertHasSubsystemRegistrationAttribute(typeof(ModLoader), "ResetStaticState");
        EditorTestResetUtility.InvokeStaticMethod<ModLoader>("ResetStaticState");

        Assert.AreEqual(0, CompendiumCatalogService.CachedCards.Count);
        Assert.AreEqual(0, ModAssetLoader.CachedRuntimeIconCount);
        Assert.IsTrue(secondRelicSprite == null);
        Assert.IsTrue(secondRelicTex == null);
    }

    [Test]
    public void IntentIconProvider_ReleaseAndSubsystemReset_DestroysFallbackSpritesAndTextures_AndRecreatesCleanly()
    {
        IntentIconProvider.ReleaseFallbackSprites();

        Sprite attackSprite = IntentIconProvider.GetIntentIcon(EnemyIntentType.Attack);
        Sprite defendSprite = IntentIconProvider.GetIntentIcon(EnemyIntentType.Defend);
        Assert.IsNotNull(attackSprite);
        Assert.IsNotNull(attackSprite.texture);
        Assert.IsNotNull(defendSprite);
        Assert.IsNotNull(defendSprite.texture);
        Assert.AreSame(attackSprite, IntentIconProvider.GetIntentIcon(EnemyIntentType.Attack));

        Texture2D attackTex = attackSprite.texture;
        Texture2D defendTex = defendSprite.texture;

        // 명시 해제 시 Sprite와 Texture2D 모두 파괴
        IntentIconProvider.ReleaseFallbackSprites();
        Assert.IsTrue(attackSprite == null);
        Assert.IsTrue(attackTex == null);
        Assert.IsTrue(defendSprite == null);
        Assert.IsTrue(defendTex == null);

        // 재요청 시 정상 재생성 후 SubsystemRegistration ResetStaticState로 재해제 및 quitting 훅 등록 확인
        Sprite recreated = IntentIconProvider.GetIntentIcon(EnemyIntentType.Attack);
        Assert.IsNotNull(recreated);
        Texture2D recreatedTex = recreated.texture;
        Assert.IsNotNull(recreatedTex);

        AssertHasSubsystemRegistrationAttribute(typeof(IntentIconProvider), "ResetStaticState");
        EditorTestResetUtility.InvokeStaticMethod(typeof(IntentIconProvider), "ResetStaticState");

        Assert.IsTrue(recreated == null);
        Assert.IsTrue(recreatedTex == null);
        FieldInfo quittingHookField = typeof(IntentIconProvider).GetField("_quittingHooked", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(quittingHookField);
        Assert.IsTrue((bool)quittingHookField.GetValue(null));
    }

    [Test]
    public void DomainReload_SubsystemRegistrationReset_ClearsUIDragGuard_Previewer_CharacterUI_AndCardUI()
    {
        // 1. UIDragInputGuard
        AssertHasSubsystemRegistrationAttribute(typeof(UIDragInputGuard), "ResetStaticState");
        object dragOwner = new object();
        UIDragInputGuard.BeginDrag(dragOwner);
        UIDragInputGuard.NotifyDragCanceled();
        Assert.IsTrue(UIDragInputGuard.IsAnyUIDragging);
        Assert.IsTrue(UIDragInputGuard.WasDragCanceledThisFrame);

        EditorTestResetUtility.InvokeStaticMethod(typeof(UIDragInputGuard), "ResetStaticState");
        Assert.IsFalse(UIDragInputGuard.IsAnyUIDragging);
        Assert.IsFalse(UIDragInputGuard.WasDragCanceledThisFrame);

        // 2. BattleTargetingPreviewer (타임라인 핸들러 + 정적 이벤트 2종)
        AssertHasSubsystemRegistrationAttribute(typeof(BattleTargetingPreviewer), "ResetStaticState");
        int externalTargetsCallCount = 0;
        int previewClearedCallCount = 0;
        Func<IReadOnlyList<Character>, Card, bool> timelineHandler = (_, __) => true;
        Action<IReadOnlyList<Character>> externalHandler = _ => externalTargetsCallCount++;
        Action clearedHandler = () => previewClearedCallCount++;

        BattleTargetingPreviewer.OnTimelineTargetingPreviewRequested += timelineHandler;
        BattleTargetingPreviewer.OnExternalTargetingTargetsChanged += externalHandler;
        BattleTargetingPreviewer.OnTargetingPreviewCleared += clearedHandler;
        Assert.IsTrue(BattleTargetingPreviewer.InvokeTimelineTargetingPreview(null, null));

        EditorTestResetUtility.InvokeStaticMethod<BattleTargetingPreviewer>("ResetStaticState");
        Assert.IsFalse(BattleTargetingPreviewer.InvokeTimelineTargetingPreview(null, null));

        BattleTargetingPreviewer previewer = new BattleTargetingPreviewer(null, null, null);
        previewer.ApplyTargetingHighlights(null, null);
        previewer.ClearTargetingHighlights();
        Assert.AreEqual(0, externalTargetsCallCount, "ResetStaticState 이후 OnExternalTargetingTargetsChanged 구독자가 초기화되어야 합니다.");
        Assert.AreEqual(0, previewClearedCallCount, "ResetStaticState 이후 OnTargetingPreviewCleared 구독자가 초기화되어야 합니다.");

        // 3. CharacterUIController._controllersByCharacter
        AssertHasSubsystemRegistrationAttribute(typeof(CharacterUIController), "ResetStaticState");
        GameObject charGo = Track(new GameObject("TestDomainReloadCharUI"));
        Character character = charGo.AddComponent<Character>();
        CharacterUIController uiCtrl = charGo.AddComponent<CharacterUIController>();
        InvokePrivateMethod(character, "Awake");
        InvokePrivateMethod(uiCtrl, "Awake");

        FieldInfo controllersDictField = typeof(CharacterUIController).GetField("_controllersByCharacter", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(controllersDictField);
        Dictionary<Character, CharacterUIController> controllersDict = (Dictionary<Character, CharacterUIController>)controllersDictField.GetValue(null);
        Assert.IsTrue(controllersDict.ContainsKey(character));

        EditorTestResetUtility.InvokeStaticMethod<CharacterUIController>("ResetStaticState");
        Assert.AreEqual(0, controllersDict.Count, "ResetStaticState 이후 _controllersByCharacter가 비워져야 합니다.");

        // 4. CardUI (_activeDraggingCards, _activeCardDragCount) 및 CardHoverPreviewBridge (4종 정적 소유자)
        AssertHasSubsystemRegistrationAttribute(typeof(CardUI), "ResetStaticState");
        AssertHasSubsystemRegistrationAttribute(typeof(CardHoverPreviewBridge), "ResetStaticState");
        GameObject cardGo = Track(new GameObject("TestDomainReloadCardUI", typeof(RectTransform)));
        CardUI cardUI = cardGo.AddComponent<CardUI>();
        FieldInfo draggingListField = typeof(CardUI).GetField("_activeDraggingCards", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo dragCountField = typeof(CardUI).GetField("_activeCardDragCount", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo effectAreaOwnerField = typeof(CardHoverPreviewBridge).GetField("_activeEffectAreaOwner", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo tooltipOwnerField = typeof(CardHoverPreviewBridge).GetField("_activeTooltipOwner", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo timelineOwnerField = typeof(CardHoverPreviewBridge).GetField("_activeTimelinePreviewOwner", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo immediateOwnerField = typeof(CardHoverPreviewBridge).GetField("_activeImmediateDamagePreviewOwner", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(draggingListField);
        Assert.IsNotNull(dragCountField);
        Assert.IsNotNull(effectAreaOwnerField);
        Assert.IsNotNull(tooltipOwnerField);
        Assert.IsNotNull(timelineOwnerField);
        Assert.IsNotNull(immediateOwnerField);

        CardHoverPreviewBridge previewBridge = new CardHoverPreviewBridge();
        List<CardUI> draggingList = (List<CardUI>)draggingListField.GetValue(null);
        draggingList.Add(cardUI);
        dragCountField.SetValue(null, 1);
        effectAreaOwnerField.SetValue(null, previewBridge);
        tooltipOwnerField.SetValue(null, previewBridge);
        timelineOwnerField.SetValue(null, previewBridge);
        immediateOwnerField.SetValue(null, previewBridge);
        Assert.IsTrue(CardUI.IsAnyCardDragging);
        Assert.IsTrue(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.IsTrue(CardHoverPreviewBridge.HasAnyStaticOwner);
        Assert.IsTrue(previewBridge.IsEffectAreaPreviewOwner);
        Assert.IsTrue(previewBridge.IsShowingTooltip);
        Assert.IsTrue(previewBridge.IsShowingTimelinePreview);
        Assert.IsTrue(previewBridge.IsShowingImmediateDamagePreview);

        EditorTestResetUtility.InvokeStaticMethod<CardUI>("ResetStaticState");
        Assert.IsFalse(CardUI.IsAnyCardDragging);
        Assert.AreEqual(0, draggingList.Count);
        Assert.AreEqual(0, (int)dragCountField.GetValue(null));
        Assert.IsNull(effectAreaOwnerField.GetValue(null));
        Assert.IsNull(tooltipOwnerField.GetValue(null));
        Assert.IsNull(timelineOwnerField.GetValue(null));
        Assert.IsNull(immediateOwnerField.GetValue(null));
        Assert.IsFalse(CardHoverPreviewBridge.HasActiveEffectAreaOwner);
        Assert.IsFalse(CardHoverPreviewBridge.HasAnyStaticOwner);

        effectAreaOwnerField.SetValue(null, previewBridge);
        tooltipOwnerField.SetValue(null, previewBridge);
        timelineOwnerField.SetValue(null, previewBridge);
        immediateOwnerField.SetValue(null, previewBridge);
        Assert.IsTrue(CardHoverPreviewBridge.HasAnyStaticOwner);
        EditorTestResetUtility.InvokeStaticMethod<CardHoverPreviewBridge>("ResetStaticState");
        Assert.IsNull(effectAreaOwnerField.GetValue(null));
        Assert.IsNull(tooltipOwnerField.GetValue(null));
        Assert.IsNull(timelineOwnerField.GetValue(null));
        Assert.IsNull(immediateOwnerField.GetValue(null));
        Assert.IsFalse(CardHoverPreviewBridge.HasAnyStaticOwner);
    }

    [Test]
    public void DomainReload_SubsystemRegistrationReset_ClearsCharacterStaticEventsAndDeferredState()
    {
        AssertHasSubsystemRegistrationAttribute(typeof(Character), "ResetStaticState");

        FieldInfo damagedField = typeof(Character).GetField("OnCharacterDamagedIndicator", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo healedField = typeof(Character).GetField("OnCharacterHealedIndicator", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo shieldField = typeof(Character).GetField("OnCharacterShieldGained", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo diedField = typeof(Character).GetField("OnCharacterAnyDied", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo deferDepthField = typeof(Character).GetField("_collisionFeedbackDeferDepth", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo forceDeferField = typeof(Character).GetField("_forceDeferCollisionFeedbackInEditMode", BindingFlags.Static | BindingFlags.NonPublic);

        Assert.IsNotNull(damagedField);
        Assert.IsNotNull(healedField);
        Assert.IsNotNull(shieldField);
        Assert.IsNotNull(diedField);
        Assert.IsNotNull(deferDepthField);
        Assert.IsNotNull(forceDeferField);

        int damagedCalls = 0;
        int healedCalls = 0;
        int shieldCalls = 0;
        int diedCalls = 0;

        Action<Character, DamageInfo> onDamaged = (_, __) => damagedCalls++;
        Action<Character, float> onHealed = (_, __) => healedCalls++;
        Action<Character, float> onShield = (_, __) => shieldCalls++;
        Action<Character> onDied = _ => diedCalls++;

        try
        {
            Character.OnCharacterDamagedIndicator += onDamaged;
            Character.OnCharacterHealedIndicator += onHealed;
            Character.OnCharacterShieldGained += onShield;
            Character.OnCharacterAnyDied += onDied;
            Character.EnableCombatDamageAuditLog = true;
            deferDepthField.SetValue(null, 2);
            forceDeferField.SetValue(null, true);

            Assert.IsNotNull(damagedField.GetValue(null));
            Assert.IsNotNull(healedField.GetValue(null));
            Assert.IsNotNull(shieldField.GetValue(null));
            Assert.IsNotNull(diedField.GetValue(null));

            // 1. SubsystemRegistration ResetStaticState 직접 호출 시 정적 이벤트 4종 및 지연 피드백 상태 일괄 초기화
            EditorTestResetUtility.InvokeStaticMethod<Character>("ResetStaticState");

            Assert.IsNull(damagedField.GetValue(null), "OnCharacterDamagedIndicator가 초기화되어야 합니다.");
            Assert.IsNull(healedField.GetValue(null), "OnCharacterHealedIndicator가 초기화되어야 합니다.");
            Assert.IsNull(shieldField.GetValue(null), "OnCharacterShieldGained가 초기화되어야 합니다.");
            Assert.IsNull(diedField.GetValue(null), "OnCharacterAnyDied가 초기화되어야 합니다.");
            Assert.IsFalse(Character.EnableCombatDamageAuditLog);
            Assert.AreEqual(0, (int)deferDepthField.GetValue(null));
            Assert.IsFalse((bool)forceDeferField.GetValue(null));

            // 2. EditorTestResetUtility.ResetTransientSingletons() 경로에서도 동일하게 정적 이벤트 4종이 정리됨
            Character.OnCharacterDamagedIndicator += onDamaged;
            Character.OnCharacterHealedIndicator += onHealed;
            Character.OnCharacterShieldGained += onShield;
            Character.OnCharacterAnyDied += onDied;

            EditorTestResetUtility.ResetTransientSingletons();

            Assert.IsNull(damagedField.GetValue(null));
            Assert.IsNull(healedField.GetValue(null));
            Assert.IsNull(shieldField.GetValue(null));
            Assert.IsNull(diedField.GetValue(null));

            // 초기화 후 실제 피해/사망 발생 시 잔여 구독자가 호출되지 않아야 함
            GameObject charGo = Track(new GameObject("TestStaticEventResetChar"));
            Character target = charGo.AddComponent<Character>();
            InvokePrivateMethod(target, "Awake");
            target.InitializeStat(new CharacterStat { maxHealth = 20f, maxStamina = 100f, staminaRegenPerSecond = 20f, moveStaminaCost = 4 });
            target.curHealth = 20f;
            target.TakeDamage(new DamageInfo(null, target, 30f, DamageFlag.Normal));

            Assert.AreEqual(0, damagedCalls);
            Assert.AreEqual(0, healedCalls);
            Assert.AreEqual(0, shieldCalls);
            Assert.AreEqual(0, diedCalls);
        }
        finally
        {
            Character.OnCharacterDamagedIndicator -= onDamaged;
            Character.OnCharacterHealedIndicator -= onHealed;
            Character.OnCharacterShieldGained -= onShield;
            Character.OnCharacterAnyDied -= onDied;
            EditorTestResetUtility.InvokeStaticMethod<Character>("ResetStaticState");
        }
    }

    private string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Project109_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        _tempDirectories.Add(path);
        return path;
    }

    private static void WriteValidPngFile(string path)
    {
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            tex.SetPixels(new[] { Color.white, Color.red, Color.green, Color.blue });
            tex.Apply(false, false);
            byte[] pngBytes = tex.EncodeToPNG();
            File.WriteAllBytes(path, pngBytes);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    private static void AssertHasSubsystemRegistrationAttribute(Type targetType, string methodName)
    {
        MethodInfo method = targetType.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{targetType.Name}.{methodName} 정적 메서드가 존재해야 합니다.");
        RuntimeInitializeOnLoadMethodAttribute attr = method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
        Assert.IsNotNull(attr, $"{targetType.Name}.{methodName}에 [RuntimeInitializeOnLoadMethod] 특성이 필요합니다.");
        Assert.AreEqual(RuntimeInitializeLoadType.SubsystemRegistration, attr.loadType);
    }
}
