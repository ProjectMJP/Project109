using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// 카드 [109] Project109 핵심 런타임 통합 PlayMode 스모크 테스트입니다.
/// - 부팅 완료 시그널("All Data Load is Complete.") 및 모드 DB 로드 검증
/// - 은신처(HideoutScene) 로드 -> 던전(DungeonScene) 출격 서브씬 전환 검증
/// - CompendiumArchivePanel PlayMode 지연 ObjectPoolManager 초기화 및 동적 그리드 childCount > 0 검증
/// - 전투 스텝 이동(CharacterMove.StepToTile) 및 타일/이동력/점유 상태 동기화 검증
/// </summary>
[TestFixture]
public class PlayModeIntegrationSmokeTests
{
    private const int TestSaveSlot = 96;
    private const float BootTimeoutSeconds = 30f;
    private const float TransitionTimeoutSeconds = 25f;

    private readonly List<string> _capturedErrors = new List<string>();
    private bool _bootSignalReceived;

    private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
    {
        if (condition != null && condition.Contains("All Data Load is Complete."))
        {
            _bootSignalReceived = true;
        }

        if (type == LogType.Error || type == LogType.Exception)
        {
            _capturedErrors.Add($"[{type}] {condition}");
        }
    }

    [SetUp]
    public void SetUp()
    {
        _capturedErrors.Clear();
        _bootSignalReceived = false;
        Application.logMessageReceived += OnLogMessageReceived;
        PlayModeRuntimeBridge.InvokeStatic("SaveSystem", "DeleteSaveFile", TestSaveSlot);
    }

    [TearDown]
    public void TearDown()
    {
        Application.logMessageReceived -= OnLogMessageReceived;
        PlayModeRuntimeBridge.InvokeStatic("SaveSystem", "DeleteSaveFile", TestSaveSlot);
    }

    private IEnumerator EnsureBootCompleted()
    {
        object cacheMgr = PlayModeRuntimeBridge.GetStaticMember("AssetCacheManager", "instance");
        bool alreadyLoaded = PlayModeRuntimeBridge.IsUnityAlive(cacheMgr) &&
                             (bool)PlayModeRuntimeBridge.GetMember(cacheMgr, "isLoadComplete");

        if (!alreadyLoaded)
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/Release/MainMenu.unity", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "MainMenu 씬 로드 요청에 실패했습니다.");
            float loadDeadline = Time.realtimeSinceStartup + BootTimeoutSeconds;
            while (!loadOp.isDone && Time.realtimeSinceStartup < loadDeadline)
            {
                yield return null;
            }
            Assert.IsTrue(loadOp.isDone, "MainMenu 씬 로드가 타임아웃 내에 완료되지 않았습니다.");

            float bootDeadline = Time.realtimeSinceStartup + BootTimeoutSeconds;
            while (Time.realtimeSinceStartup < bootDeadline)
            {
                cacheMgr = PlayModeRuntimeBridge.GetStaticMember("AssetCacheManager", "instance");
                if (PlayModeRuntimeBridge.IsUnityAlive(cacheMgr) &&
                    (bool)PlayModeRuntimeBridge.GetMember(cacheMgr, "isLoadComplete"))
                {
                    break;
                }
                yield return null;
            }
        }

        cacheMgr = PlayModeRuntimeBridge.GetStaticMember("AssetCacheManager", "instance");
        Assert.IsTrue(PlayModeRuntimeBridge.IsUnityAlive(cacheMgr), "AssetCacheManager.instance가 존재해야 합니다.");
        Assert.IsTrue((bool)PlayModeRuntimeBridge.GetMember(cacheMgr, "isLoadComplete"),
            "AssetCacheManager.isLoadComplete가 타임아웃 내에 true가 되어야 합니다.");

        object modLoader = PlayModeRuntimeBridge.GetStaticMember("ModLoader", "Instance");
        Assert.IsNotNull(modLoader, "ModLoader.Instance가 존재해야 합니다.");
        Assert.Greater(PlayModeRuntimeBridge.GetCollectionCount(PlayModeRuntimeBridge.GetMember(modLoader, "CardDatabase")), 0,
            "부팅 완료 후 CardDatabase가 비어 있으면 안 됩니다.");
        Assert.Greater(PlayModeRuntimeBridge.GetCollectionCount(PlayModeRuntimeBridge.GetMember(modLoader, "RelicDatabase")), 0,
            "부팅 완료 후 RelicDatabase가 비어 있으면 안 됩니다.");
    }

    // 1. 앱 부팅 시퀀스: MainMenu 로드 -> AssetCacheManager & ModLoader 완료 시그널("All Data Load is Complete.") 확인
    [UnityTest, Order(1)]
    public IEnumerator BootSequence_MainMenuLoadsAndCompletesAllDataLoad()
    {
        yield return EnsureBootCompleted();

        // 최초 부팅 시 콘솔 시그널 수신 또는 이미 부팅 완료 상태 확인
        object cacheMgr = PlayModeRuntimeBridge.GetStaticMember("AssetCacheManager", "instance");
        bool isComplete = (bool)PlayModeRuntimeBridge.GetMember(cacheMgr, "isLoadComplete");
        Assert.IsTrue(isComplete || _bootSignalReceived, "\"All Data Load is Complete.\" 부팅 완료가 보장되어야 합니다.");
        Assert.AreEqual(0, _capturedErrors.Count, "부팅 시퀀스 중 콘솔 에러가 0건이어야 합니다:\n" + string.Join("\n", _capturedErrors));
    }

    // 2. 은신처(HideoutScene) 진입 -> 던전 출격(DungeonScene) 가산 서브씬 전환 통합 스모크
    [UnityTest, Order(2)]
    public IEnumerator HideoutToDungeon_SubSceneTransition_LoadsHideoutThenTransitionsToDungeon()
    {
        yield return EnsureBootCompleted();
        _capturedErrors.Clear();

        PlayModeRuntimeBridge.SetStaticMember("GameSceneManager", "selectedSaveSlot", TestSaveSlot);

        AsyncOperation loadGame = SceneManager.LoadSceneAsync("Assets/Scenes/Release/GameScene.unity", LoadSceneMode.Single);
        Assert.IsNotNull(loadGame, "GameScene 로드 요청에 실패했습니다.");
        float deadline = Time.realtimeSinceStartup + TransitionTimeoutSeconds;
        while (!loadGame.isDone && Time.realtimeSinceStartup < deadline)
        {
            yield return null;
        }
        Assert.IsTrue(loadGame.isDone, "GameScene 로드가 타임아웃 내에 완료되어야 합니다.");

        // GameScene 초기화 및 HideoutScene 가산 로드 대기
        deadline = Time.realtimeSinceStartup + TransitionTimeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            object gsm = PlayModeRuntimeBridge.GetStaticMember("GameSceneManager", "instance");
            object hideout = PlayModeRuntimeBridge.GetStaticMember("HideoutManager", "instance");
            if (PlayModeRuntimeBridge.IsUnityAlive(gsm) &&
                PlayModeRuntimeBridge.IsUnityAlive(hideout) &&
                PlayModeRuntimeBridge.GetMember(gsm, "player") != null)
            {
                break;
            }
            yield return null;
        }

        object gsmInstance = PlayModeRuntimeBridge.GetStaticMember("GameSceneManager", "instance");
        object hideoutInstance = PlayModeRuntimeBridge.GetStaticMember("HideoutManager", "instance");
        Assert.IsTrue(PlayModeRuntimeBridge.IsUnityAlive(gsmInstance), "GameSceneManager.instance가 초기화되어야 합니다.");
        Assert.IsTrue(PlayModeRuntimeBridge.IsUnityAlive(hideoutInstance), "신규 세이브 진입 시 HideoutManager가 로드되어야 합니다.");
        Assert.IsFalse((bool)PlayModeRuntimeBridge.GetMember(gsmInstance, "isInDungeon"), "은신처 초기 상태에서는 isInDungeon == false여야 합니다.");

        // 은신처 -> 던전 출격 전환 호출 (TransitionToDungeonAsync)
        PlayModeRuntimeBridge.Invoke(gsmInstance, "TransitionToDungeonAsync", CancellationToken.None);

        deadline = Time.realtimeSinceStartup + TransitionTimeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            bool inDungeon = (bool)PlayModeRuntimeBridge.GetMember(gsmInstance, "isInDungeon");
            object runMgr = PlayModeRuntimeBridge.GetStaticMember("RunManager", "instance");
            if (inDungeon && PlayModeRuntimeBridge.IsUnityAlive(runMgr))
            {
                object currentStage = PlayModeRuntimeBridge.GetMember(runMgr, "currentStage");
                object currentMapData = currentStage != null ? PlayModeRuntimeBridge.GetMember(currentStage, "currentMapData") : null;
                if (currentMapData != null)
                {
                    break;
                }
            }
            yield return null;
        }

        object finalRunMgr = PlayModeRuntimeBridge.GetStaticMember("RunManager", "instance");
        Assert.IsTrue((bool)PlayModeRuntimeBridge.GetMember(gsmInstance, "isInDungeon"), "던전 출격 후 isInDungeon == true여야 합니다.");
        Assert.IsTrue(PlayModeRuntimeBridge.IsUnityAlive(finalRunMgr),
            "던전 출격 후 RunManager.instance가 활성화되어야 합니다.");

        object finalStage = PlayModeRuntimeBridge.GetMember(finalRunMgr, "currentStage");
        Assert.IsNotNull(finalStage, "던전 출격 후 RunManager.currentStage가 초기화되어야 합니다.");
        Assert.IsNotNull(PlayModeRuntimeBridge.GetMember(finalStage, "currentMapData"),
            "신규 던전 런 최초 진입 시 빈 공간이 아니라 0층 시작 방 MapData가 즉시 로드되어야 합니다.");
        object spawnedNpcs = PlayModeRuntimeBridge.GetMember(finalStage, "currentSpawnNPCList");
        Assert.Greater(PlayModeRuntimeBridge.GetCollectionCount(spawnedNpcs), 0,
            "신규 던전 런 최초 진입 시 0층 축복 제단(NPC)이 즉시 스폰되어야 합니다.");
        Assert.AreEqual(0, _capturedErrors.Count, "은신처->던전 전환 중 콘솔 에러가 0건이어야 합니다:\n" + string.Join("\n", _capturedErrors));
    }

    // 3. CompendiumArchivePanel PlayMode 동적 그리드 스모크: 지연 ObjectPoolManager 초기화 + 카드/유물 childCount > 0
    [UnityTest, Order(3)]
    public IEnumerator CompendiumArchivePanel_PlayModeLazyPoolInit_SpawnsCardAndRelicGridChildren()
    {
        yield return EnsureBootCompleted();
        _capturedErrors.Clear();

        // GameScene의 UIManager가 활성 상태인지 확인 (미존재 시 GameScene 로드)
        object uiMgr = PlayModeRuntimeBridge.GetStaticMember("UIManager", "instance");
        if (!PlayModeRuntimeBridge.IsUnityAlive(uiMgr))
        {
            PlayModeRuntimeBridge.SetStaticMember("GameSceneManager", "selectedSaveSlot", TestSaveSlot);
            AsyncOperation loadGame = SceneManager.LoadSceneAsync("Assets/Scenes/Release/GameScene.unity", LoadSceneMode.Single);
            float deadline = Time.realtimeSinceStartup + TransitionTimeoutSeconds;
            while (!loadGame.isDone && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            deadline = Time.realtimeSinceStartup + TransitionTimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                uiMgr = PlayModeRuntimeBridge.GetStaticMember("UIManager", "instance");
                if (PlayModeRuntimeBridge.IsUnityAlive(uiMgr)) break;
                yield return null;
            }
        }

        Assert.IsTrue(PlayModeRuntimeBridge.IsUnityAlive(uiMgr), "UIManager.instance가 존재해야 합니다.");

        string compendiumAddress = (string)PlayModeRuntimeBridge.GetStaticMember("UIConstants", "PANEL_COMPENDIUM_ARCHIVE");
        Type uiLayerType = PlayModeRuntimeBridge.GetTypeOrThrow("UILayerType");
        object popupLayer = Enum.Parse(uiLayerType, "Popup");

        // UIManager.OpenUI(string uiAddress, UILayerType layerType, bool activeImmediately)
        GameObject panelObj = (GameObject)PlayModeRuntimeBridge.Invoke(uiMgr, "OpenUI", compendiumAddress, popupLayer, true);
        Assert.IsNotNull(panelObj, "CompendiumArchivePanel UI 프리팹이 정상 오픈되어야 합니다.");

        Type panelType = PlayModeRuntimeBridge.GetTypeOrThrow("CompendiumArchivePanel");
        Component panel = panelObj.GetComponent(panelType);
        Assert.IsNotNull(panel, "CompendiumArchivePanel 컴포넌트를 찾을 수 없습니다.");

        object cards = PlayModeRuntimeBridge.InvokeStatic("CompendiumCatalogService", "GetCards");
        object relics = PlayModeRuntimeBridge.InvokeStatic("CompendiumCatalogService", "GetRelics");
        Assert.Greater(PlayModeRuntimeBridge.GetCollectionCount(cards), 0, "도감 카드 카탈로그가 비어 있으면 안 됩니다.");
        Assert.Greater(PlayModeRuntimeBridge.GetCollectionCount(relics), 0, "도감 유물 카탈로그가 비어 있으면 안 됩니다.");

        Type tabEnum = panelType.GetNestedType("CompendiumTab", BindingFlags.Public);
        object cardsTab = Enum.Parse(tabEnum, "Cards");
        object relicsTab = Enum.Parse(tabEnum, "Relics");

        PlayModeRuntimeBridge.Invoke(panel, "OpenArchive", cards, relics, cardsTab);
        yield return null;

        Transform cardContent = (Transform)PlayModeRuntimeBridge.GetMember(panel, "cardContentTransform");
        Assert.IsNotNull(cardContent);
        Assert.Greater(cardContent.childCount, 0, "PlayMode에서 CompendiumArchivePanel 카드 탭 오픈 시 CardUI 자식이 1개 이상 스폰되어야 합니다.");

        PlayModeRuntimeBridge.Invoke(panel, "SwitchTab", relicsTab);
        yield return null;

        Transform relicContent = (Transform)PlayModeRuntimeBridge.GetMember(panel, "relicContentTransform");
        Assert.IsNotNull(relicContent);
        Assert.Greater(relicContent.childCount, 0, "PlayMode에서 CompendiumArchivePanel 유물 탭 전환 시 유물 자식이 1개 이상 스폰되어야 합니다.");

        PlayModeRuntimeBridge.Invoke(panel, "Close");
        yield return null;

        Assert.AreEqual(0, _capturedErrors.Count, "CompendiumArchivePanel 스모크 중 콘솔 에러가 0건이어야 합니다:\n" + string.Join("\n", _capturedErrors));
    }

    // 4. 전투 스텝 이동 및 타일 점유·이동력 동기화 PlayMode 스모크
    [UnityTest, Order(4)]
    public IEnumerator BattleStepMovement_UpdatesTileOccupancyAndMoveRangeWithoutErrors()
    {
        yield return EnsureBootCompleted();
        _capturedErrors.Clear();

        GameObject root = new GameObject("PlayModeStepMoveSmokeRoot");
        try
        {
            Type tileType = PlayModeRuntimeBridge.GetTypeOrThrow("Tile");
            Type terrainEnum = PlayModeRuntimeBridge.GetTypeOrThrow("TerrainType");
            object walkable = Enum.Parse(terrainEnum, "Walkable");

            GameObject tileGo0 = new GameObject("Tile_0_0");
            tileGo0.transform.SetParent(root.transform);
            tileGo0.transform.position = Vector3.zero;
            Component tile0 = tileGo0.AddComponent(tileType);
            PlayModeRuntimeBridge.Invoke(tile0, "SetCoord", 0, 0);
            PlayModeRuntimeBridge.SetMember(tile0, "terrainType", walkable);

            GameObject tileGo1 = new GameObject("Tile_1_0");
            tileGo1.transform.SetParent(root.transform);
            tileGo1.transform.position = new Vector3(1f, 0f, 0f);
            Component tile1 = tileGo1.AddComponent(tileType);
            PlayModeRuntimeBridge.Invoke(tile1, "SetCoord", 1, 0);
            PlayModeRuntimeBridge.SetMember(tile1, "terrainType", walkable);

            Type charType = PlayModeRuntimeBridge.GetTypeOrThrow("Character");
            Type statType = PlayModeRuntimeBridge.GetTypeOrThrow("CharacterStat");
            GameObject charGo = new GameObject("PlayModeMover");
            charGo.transform.SetParent(root.transform);
            Component character = charGo.AddComponent(charType);

            object stat = Activator.CreateInstance(statType);
            PlayModeRuntimeBridge.SetMember(stat, "maxHealth", 100f);
            PlayModeRuntimeBridge.SetMember(stat, "maxStamina", 12f);
            PlayModeRuntimeBridge.SetMember(stat, "staminaRegenPerSecond", 4f);
            PlayModeRuntimeBridge.SetMember(stat, "moveStaminaCost", 4);
            PlayModeRuntimeBridge.Invoke(character, "InitializeStat", stat);
            PlayModeRuntimeBridge.SetMember(character, "curStamina", 12f);

            object charMove = PlayModeRuntimeBridge.GetMember(character, "characterMove");
            Assert.IsNotNull(charMove, "PlayMode에서 Character.Awake 이후 characterMove가 초기화되어야 합니다.");

            PlayModeRuntimeBridge.Invoke(charMove, "SetCurrentTile", tile0, false);
            Assert.AreSame(tile0, PlayModeRuntimeBridge.Invoke(charMove, "GetCurrentTile"));
            Assert.AreSame(character, PlayModeRuntimeBridge.GetMember(tile0, "occupyingCharacter"));

            // MoveAlongPath 코루틴 실행 및 완료 대기 (타임아웃 가드 포함)
            Type tileListType = typeof(List<>).MakeGenericType(tileType);
            IList path = (IList)Activator.CreateInstance(tileListType);
            path.Add(tile1);

            Type moveFlagEnum = PlayModeRuntimeBridge.GetTypeOrThrow("EventStructs.MoveFlag");
            object normalFlag = Enum.Parse(moveFlagEnum, "Normal");

            bool moveCompleted = false;
            Action onComplete = () => moveCompleted = true;
            PlayModeRuntimeBridge.Invoke(charMove, "MoveAlongPath", path, tile1, onComplete, normalFlag, 5.0f, null, false, true);

            float moveDeadline = Time.realtimeSinceStartup + 5f;
            while (!moveCompleted && Time.realtimeSinceStartup < moveDeadline)
            {
                yield return null;
            }

            Assert.IsTrue(moveCompleted, "MoveAlongPath 코루틴이 타임아웃 내에 완료되어야 합니다.");
            Assert.AreSame(tile1, PlayModeRuntimeBridge.Invoke(charMove, "GetCurrentTile"), "이동 완료 후 현재 타일이 도착 타일로 갱신되어야 합니다.");
            Assert.IsNull(PlayModeRuntimeBridge.GetMember(tile0, "occupyingCharacter"), "이전 타일 점유자가 해제되어야 합니다.");
            Assert.AreSame(character, PlayModeRuntimeBridge.GetMember(tile1, "occupyingCharacter"), "도착 타일 점유자가 갱신되어야 합니다.");
            Assert.AreEqual(8, (int)PlayModeRuntimeBridge.GetMember(character, "CurStaminaInt"), "1칸 스텝 이동 시 이동 비용 4가 스태미나에서 차감(12 -> 8)되어야 합니다.");
            Assert.AreEqual(0, _capturedErrors.Count, "전투 스텝 이동 스모크 중 콘솔 에러가 0건이어야 합니다:\n" + string.Join("\n", _capturedErrors));
        }
        finally
        {
            UnityEngine.Object.Destroy(root);
        }
    }
}
