using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 월드 UI의 회전 Y-Order 정렬, 직교 시선 깊이 오프셋, 바닥 그리드 렌더 큐 및 장애물 깊이 초기화 패스를 검증하는 EditMode 테스트입니다.
/// </summary>
public class WorldUIDepthAndRotatedYOrderTests
{
    private readonly List<Object> _createdObjects = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    [Test]
    public void ComputeDepthSafeWorldPosition_PullsAlongCameraBackwardWithoutShiftingOrthoProjection()
    {
        GameObject camGo = Track(new GameObject("TestOrthoCamera", typeof(Camera)));
        camGo.transform.position = new Vector3(-10f, 15f, -10f);
        camGo.transform.rotation = Quaternion.Euler(30f, 30f, 0f);

        Camera cam = camGo.GetComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 10f;

        Vector3 targetPos = new Vector3(3f, 0f, 4f);
        Vector3 offset = UIConstants.DEFAULT_STATUS_BAR_OFFSET;

        Vector3 rawPos = targetPos + offset;
        Vector3 safePos = CharacterStatusBarUI.ComputeDepthSafeWorldPosition(targetPos, offset, cam);

        // 1. 바닥 타일(y=0)보다 최소 0.16 이상 위에 위치해야 함
        Assert.GreaterOrEqual(safePos.y, targetPos.y + 0.159f);

        // 2. 카메라 쪽으로 최소 0.45 이상 당겨져 자기 발보다 앞에 위치해야 함
        float pullDistance = Vector3.Dot(rawPos - safePos, cam.transform.forward);
        Assert.GreaterOrEqual(pullDistance, 0.449f);

        // 3. 직교 투영 화면상 위치(Screen/Viewport X, Y)는 변하지 않아야 함
        Vector3 rawViewport = cam.WorldToViewportPoint(rawPos);
        Vector3 safeViewport = cam.WorldToViewportPoint(safePos);
        Assert.AreEqual(rawViewport.x, safeViewport.x, 0.001f);
        Assert.AreEqual(rawViewport.y, safeViewport.y, 0.001f);
    }

    [Test]
    public void SortWorldUILayersByRotatedDepth_SortsFarToNearAndKeepsHighlightedOnTop()
    {
        GameObject camGo = Track(new GameObject("TestOrthoCamera", typeof(Camera)));
        camGo.transform.rotation = Quaternion.Euler(30f, 30f, 0f);
        Camera cam = camGo.GetComponent<Camera>();
        cam.orthographic = true;

        GameObject uiManagerGo = Track(new GameObject("TestUIManager"));
        UIManager uiManager = uiManagerGo.AddComponent<UIManager>();

        GameObject worldLayerGo = Track(new GameObject("WorldUILayer", typeof(RectTransform), typeof(Canvas)));
        worldLayerGo.transform.SetParent(uiManagerGo.transform, false);
        Canvas worldCanvas = worldLayerGo.GetComponent<Canvas>();
        worldCanvas.renderMode = RenderMode.WorldSpace;
        uiManager.worldUILayer = worldCanvas;

        GameObject depthLayerGo = Track(new GameObject("WorldDepthUILayer", typeof(RectTransform), typeof(Canvas)));
        depthLayerGo.transform.SetParent(uiManagerGo.transform, false);
        Canvas depthCanvas = depthLayerGo.GetComponent<Canvas>();
        depthCanvas.renderMode = RenderMode.WorldSpace;
        uiManager.worldDepthUILayer = depthCanvas;

        // 3개의 타깃 (카메라 회전 yaw=30° 기준: +X, +Z 방향이 멀리/화면 위쪽)
        Transform farTarget = Track(new GameObject("FarTarget")).transform;
        farTarget.position = new Vector3(5f, 0f, 5f);

        Transform midTarget = Track(new GameObject("MidTarget")).transform;
        midTarget.position = new Vector3(2f, 0f, 2f);

        Transform nearTarget = Track(new GameObject("NearTarget")).transform;
        nearTarget.position = new Vector3(0f, 0f, 0f);

        // 의도적으로 역순(near -> mid -> far)으로 자식 추가
        CharacterStatusBarUI nearStatus = CreateStubStatusBar(worldLayerGo.transform, "NearStatus", nearTarget);
        CharacterStatusBarUI midStatus = CreateStubStatusBar(worldLayerGo.transform, "MidStatus", midTarget);
        CharacterStatusBarUI farStatus = CreateStubStatusBar(worldLayerGo.transform, "FarStatus", farTarget);
        CharacterEffectListUI midEffects = CreateStubEffectList(worldLayerGo.transform, "MidEffects", midTarget);

        RegisterMeta(uiManager, nearStatus, 1);
        RegisterMeta(uiManager, midStatus, 1);
        RegisterMeta(uiManager, farStatus, 1);
        RegisterMeta(uiManager, midEffects, 0);

        uiManager.SortWorldUILayersByRotatedDepth(cam);

        // 먼 유닛(far) -> 중간 유닛(midEffects -> midStatus) -> 가까운 유닛(near) 순으로 SiblingIndex 배치
        Assert.Less(farStatus.transform.GetSiblingIndex(), midEffects.transform.GetSiblingIndex());
        Assert.Less(midEffects.transform.GetSiblingIndex(), midStatus.transform.GetSiblingIndex());
        Assert.Less(midStatus.transform.GetSiblingIndex(), nearStatus.transform.GetSiblingIndex());

        // 먼 유닛을 강조하면 최상단(가장 큰 SiblingIndex)으로 승격되어야 함
        uiManager.SetWorldUIHighlighted(farStatus, true);
        uiManager.SortWorldUILayersByRotatedDepth(cam);

        Assert.AreEqual(worldLayerGo.transform.childCount - 1, farStatus.transform.GetSiblingIndex());
    }

    [Test]
    public void MapMoveRangeMaterial_RendersBeforeWorldDepthUI()
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Shader/EffectArea/MapMoveRange.mat");
        Assert.IsNotNull(mat, "MapMoveRange.mat을 찾을 수 없습니다.");
        Assert.Less(mat.renderQueue, (int)UnityEngine.Rendering.RenderQueue.Transparent,
            "바닥 그리드 머티리얼은 월드 UI(3000)보다 먼저 렌더링되어야 합니다.");
        Assert.AreEqual(2490, mat.renderQueue);
    }

    [Test]
    public void ObstacleDepthClearAssets_ExistAndBindValidShader()
    {
        Material mat = Resources.Load<Material>(ObstacleDepthClearRenderPass.ResourceMaterialPath);
        Assert.IsNotNull(mat, "Resources/Rendering/ObstacleDepthClear.mat을 찾을 수 없습니다.");
        Assert.IsNotNull(mat.shader, "ObstacleDepthClear.mat의 셰이더가 누락되었습니다.");
        Assert.AreEqual(ObstacleDepthClearRenderPass.ShaderName, mat.shader.name);
        Assert.AreEqual(2, mat.passCount, "ObstacleDepthClear 셰이더는 Stencil 마킹(Pass 0) + 깊이 초기화(Pass 1) 2패스여야 합니다.");
    }

    [Test]
    public void TestFloorMaterial_IsOpaqueAndWritesDepth()
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/TestFloor.mat");
        Assert.IsNotNull(mat, "Assets/Materials/TestFloor.mat을 찾을 수 없습니다.");
        Assert.AreEqual(0f, mat.GetFloat("_Surface"), "바닥 머티리얼 TestFloor는 Opaque(_Surface=0)여야 합니다.");
        Assert.AreEqual(1f, mat.GetFloat("_ZWrite"), "바닥 머티리얼 TestFloor는 ZWrite가 활성화되어야 합니다.");
        Assert.Less(mat.renderQueue, (int)UnityEngine.Rendering.RenderQueue.AlphaTest,
            "바닥 머티리얼 TestFloor는 Opaque(2000) 큐에서 바닥 그리드(2490)보다 먼저 렌더링되어야 합니다.");
        Assert.IsTrue(mat.GetShaderPassEnabled("DepthOnly"), "바닥 머티리얼은 DepthOnly 패스가 활성화되어야 합니다.");
    }

    [Test]
    public void WorldDepthUI_LayerAndRenderPass_RunAfterTransparentsWithoutDuplicateMainTransparentDraw()
    {
        int worldDepthUiLayer = LayerMask.NameToLayer(ObstacleDepthClearRenderPass.WorldDepthUILayerName);
        Assert.GreaterOrEqual(worldDepthUiLayer, 0, "TagManager에 WorldDepthUI 레이어가 등록되어 있어야 합니다.");

        int worldDepthUiBit = 1 << worldDepthUiLayer;
        UniversalRendererData pcRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
        Assert.IsNotNull(pcRenderer, "PC_Renderer.asset을 찾을 수 없습니다.");
        Assert.AreEqual(0, pcRenderer.transparentLayerMask.value & worldDepthUiBit,
            "PC_Renderer의 TransparentLayerMask에서 WorldDepthUI 레이어를 제외해야 AfterRenderingTransparents 패스에서만 1회 렌더링됩니다.");

        UniversalRendererData mobileRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/Mobile_Renderer.asset");
        Assert.IsNotNull(mobileRenderer, "Mobile_Renderer.asset을 찾을 수 없습니다.");
        Assert.AreEqual(0, mobileRenderer.transparentLayerMask.value & worldDepthUiBit,
            "Mobile_Renderer의 TransparentLayerMask에서 WorldDepthUI 레이어를 제외해야 합니다.");

        using (ObstacleDepthClearRenderPass pass = new ObstacleDepthClearRenderPass())
        {
            Assert.IsTrue(pass.IsReady, "ObstacleDepthClearRenderPass가 준비 상태여야 합니다.");
            Assert.AreEqual(RenderPassEvent.AfterRenderingTransparents, pass.renderPassEvent,
                "기둥·함정·Skybox·반투명 기둥 손상을 막기 위해 반드시 AfterRenderingTransparents에서 실행되어야 합니다.");
            Assert.AreEqual(worldDepthUiBit, pass.WorldDepthUILayerMask,
                "ObstacleDepthClearRenderPass가 WorldDepthUI 레이어 마스크를 정상 바인딩해야 합니다.");
        }
    }

    [Test]
    public void ClearWorldUILayer_DetachesPlayerViews_SoRepeatedBattlesKeepIndependentWorldUIsAndTargets()
    {
        (UIManager uiManager, _) = SetupWorldUIPoolEnvironment();

        // 씬 간 유지되는 영속 플레이어 캐릭터
        (Character player, CharacterUIController playerUi) = CreateTestCombatant("PersistentPlayer", CharacterFaction.Player, 80f, 100f);
        InvokePrivateMethod(playerUi, "Start");

        // 1층 전투 시작
        (Character enemyF1, CharacterUIController enemyF1Ui) = CreateTestCombatant("Enemy_F1", CharacterFaction.Enemy, 30f, 30f);
        InvokePrivateMethod(enemyF1Ui, "Start");

        playerUi.ShowUI();
        enemyF1Ui.ShowUI();

        Assert.IsNotNull(playerUi.StatusBarUI);
        Assert.IsNotNull(playerUi.EffectListUI);
        Assert.AreSame(player.transform, playerUi.StatusBarUI.TargetTransform);
        Assert.AreSame(enemyF1.transform, enemyF1Ui.StatusBarUI.TargetTransform);
        Assert.AreNotSame(playerUi.StatusBarUI, enemyF1Ui.StatusBarUI);
        Assert.AreNotSame(playerUi.EffectListUI, enemyF1Ui.EffectListUI);

        List<GameObject> previousFloorEnemies = new List<GameObject> { enemyF1.gameObject };

        // 2층 → 6층 반복 전투 전환 시뮬레이션
        for (int floor = 2; floor <= 6; floor++)
        {
            playerUi.HideUI();
            uiManager.ClearWorldUILayer();

            // ClearWorldUILayer 직후 영속 플레이어의 캐싱 참조와 재시도 상태가 즉시 분리되어야 함
            Assert.IsNull(playerUi.StatusBarUI, $"{floor}F 진입 전 ClearWorldUILayer 직후 플레이어 StatusBarUI 참조가 해제되어야 합니다.");
            Assert.IsNull(playerUi.EffectListUI, $"{floor}F 진입 전 ClearWorldUILayer 직후 플레이어 EffectListUI 참조가 해제되어야 합니다.");
            Assert.IsNull(playerUi.IntentUI);
            Assert.AreEqual(0, playerUi.ViewRequestRetryCount);
            Assert.IsFalse(playerUi.IsViewRequestExhausted);

            // 3층에서는 탐색 중 LateUpdate가 먼저 실행된 뒤 전투로 진입하는 경로도 함께 검증
            if (floor == 3)
            {
                InvokePrivateMethod(playerUi, "LateUpdate");
                Assert.IsNotNull(playerUi.StatusBarUI);
                Assert.AreSame(player.transform, playerUi.StatusBarUI.TargetTransform);
                Assert.IsFalse(playerUi.StatusBarUI.gameObject.activeSelf, "비전투 LateUpdate 재요청 뷰는 Hide 상태를 유지해야 합니다.");
            }

            // 2층에서는 이전 층 적의 지연 파괴(OnDestroy)가 새 층 뷰 할당 이후에 실행되는 경계도 함께 검증
            bool delayDestroyPreviousEnemies = (floor == 2);
            if (!delayDestroyPreviousEnemies)
            {
                DestroyAndClear(previousFloorEnemies);
            }

            // 새 층 적 2마리를 먼저 스폰(풀에서 기존 플레이어 뷰를 먼저 꺼내가는 버그 재현 순서)
            (Character enemyA, CharacterUIController enemyAUi) = CreateTestCombatant($"EnemyA_F{floor}", CharacterFaction.Enemy, 40f, 40f);
            (Character enemyB, CharacterUIController enemyBUi) = CreateTestCombatant($"EnemyB_F{floor}", CharacterFaction.Enemy, 50f, 50f);
            InvokePrivateMethod(enemyAUi, "Start");
            InvokePrivateMethod(enemyBUi, "Start");

            enemyAUi.ShowUI();
            enemyBUi.ShowUI();
            playerUi.ShowUI();

            if (delayDestroyPreviousEnemies)
            {
                DestroyAndClear(previousFloorEnemies);
            }

            // 플레이어·적 각자의 독립된 뷰와 TargetTransform 보유 검증
            Assert.IsNotNull(playerUi.StatusBarUI, $"{floor}F에서 플레이어가 새 StatusBarUI를 할당받아야 합니다.");
            Assert.IsNotNull(playerUi.EffectListUI, $"{floor}F에서 플레이어가 새 EffectListUI를 할당받아야 합니다.");
            Assert.IsTrue(playerUi.StatusBarUI.gameObject.activeSelf, $"{floor}F 전투 중 플레이어 StatusBarUI는 활성화되어야 합니다.");
            Assert.AreSame(player.transform, playerUi.StatusBarUI.TargetTransform, $"{floor}F 플레이어 StatusBarUI는 플레이어 Transform을 추적해야 합니다.");
            Assert.AreSame(player.transform, playerUi.EffectListUI.TargetTransform, $"{floor}F 플레이어 EffectListUI는 플레이어 Transform을 추적해야 합니다.");

            Assert.IsNotNull(enemyAUi.StatusBarUI);
            Assert.IsNotNull(enemyAUi.EffectListUI);
            Assert.IsNotNull(enemyAUi.IntentUI);
            Assert.AreSame(enemyA.transform, enemyAUi.StatusBarUI.TargetTransform);
            Assert.AreSame(enemyA.transform, enemyAUi.EffectListUI.TargetTransform);
            Assert.AreSame(enemyA.transform, enemyAUi.IntentUI.TargetTransform);

            Assert.IsNotNull(enemyBUi.StatusBarUI);
            Assert.IsNotNull(enemyBUi.EffectListUI);
            Assert.IsNotNull(enemyBUi.IntentUI);
            Assert.AreSame(enemyB.transform, enemyBUi.StatusBarUI.TargetTransform);
            Assert.AreSame(enemyB.transform, enemyBUi.EffectListUI.TargetTransform);
            Assert.AreSame(enemyB.transform, enemyBUi.IntentUI.TargetTransform);

            // 동일 인스턴스 공유 금지 검증 (3개 캐릭터 모두 서로 다른 StatusBar/EffectList, 2마리 적 서로 다른 Intent)
            HashSet<Object> statusBars = new HashSet<Object> { playerUi.StatusBarUI, enemyAUi.StatusBarUI, enemyBUi.StatusBarUI };
            HashSet<Object> effectLists = new HashSet<Object> { playerUi.EffectListUI, enemyAUi.EffectListUI, enemyBUi.EffectListUI };
            HashSet<Object> intents = new HashSet<Object> { enemyAUi.IntentUI, enemyBUi.IntentUI };
            Assert.AreEqual(3, statusBars.Count, $"{floor}F에서 캐릭터별 StatusBarUI 인스턴스가 중복 공유되었습니다.");
            Assert.AreEqual(3, effectLists.Count, $"{floor}F에서 캐릭터별 EffectListUI 인스턴스가 중복 공유되었습니다.");
            Assert.AreEqual(2, intents.Count, $"{floor}F에서 적별 IntentUI 인스턴스가 중복 공유되었습니다.");

            previousFloorEnemies.Add(enemyA.gameObject);
            previousFloorEnemies.Add(enemyB.gameObject);
        }

        DestroyAndClear(previousFloorEnemies);
    }

    [Test]
    public void ClearWorldUILayer_AndReleaseWorldUI_ResetRetryAndHighlights_AndStaySafeOnDuplicateCalls()
    {
        (UIManager uiManager, _) = SetupWorldUIPoolEnvironment();

        (Character player, CharacterUIController playerUi) = CreateTestCombatant("HighlightAndRetryPlayer", CharacterFaction.Player, 70f, 100f);
        GameObject ringGo = Track(new GameObject("TargetingRing"));
        ringGo.transform.SetParent(player.transform, false);
        SetPrivateField(playerUi, "targetingHighlightRingObj", ringGo);

        InvokePrivateMethod(playerUi, "Start");
        playerUi.ShowUI();

        // 하이라이트·피해 미리보기·재시도 소진 상태를 임의로 활성화
        playerUi.SetTimelineHighlight(true);
        playerUi.SetTargetingHighlight(true);
        Assert.IsTrue(playerUi.IsTargetingHighlighted);
        Assert.IsTrue(ringGo.activeSelf);

        DamagePreviewInfo preview = new DamagePreviewInfo
        {
            isValid = true,
            expectedDamage = 12,
            facingRelation = FacingHitRelation.DirectBack,
            facingMultiplier = 1.5f
        };
        InvokePrivateMethod(playerUi, "OnDamagePreviewChanged", preview);
        Assert.IsTrue(playerUi.StatusBarUI.IsDamagePreviewVisible);

        SetPrivateField(playerUi, "_viewRequestRetryCount", CharacterUIController.MaxViewRequestRetries);
        SetPrivateField(playerUi, "_viewRequestExhausted", true);

        // 1. ClearWorldUILayer 2회 연속 호출(중복 반납 안전성 + 상태 초기화 검증)
        uiManager.ClearWorldUILayer();
        int pooledAfterFirstClear = uiManager.WorldUIRender.PooledCount;
        Assert.GreaterOrEqual(pooledAfterFirstClear, 2);

        uiManager.ClearWorldUILayer();
        Assert.AreEqual(pooledAfterFirstClear, uiManager.WorldUIRender.PooledCount, "ClearWorldUILayer 중복 호출이 풀 스택을 중복 오염시키면 안 됩니다.");
        Assert.IsNull(playerUi.StatusBarUI);
        Assert.IsNull(playerUi.EffectListUI);
        Assert.AreEqual(0, playerUi.ViewRequestRetryCount);
        Assert.IsFalse(playerUi.IsViewRequestExhausted);
        Assert.IsFalse(playerUi.IsTargetingHighlighted);
        Assert.IsFalse(ringGo.activeSelf);
        Assert.IsFalse((bool)GetPrivateField(playerUi, "_isTimelineHighlighted"));
        Assert.IsFalse((bool)GetPrivateField(playerUi, "_hasDamagePreview"));

        // 2. 재시도 카운터 초기화 후 ShowUI()에서 새 뷰를 정상 재요청해야 함
        playerUi.ShowUI();
        Assert.IsNotNull(playerUi.StatusBarUI);
        Assert.IsNotNull(playerUi.EffectListUI);
        Assert.AreSame(player.transform, playerUi.StatusBarUI.TargetTransform);

        // 3. 단건 ReleaseWorldUI는 해당 뷰만 분리하고 다른 뷰는 유지해야 함
        CharacterStatusBarUI oldStatus = playerUi.StatusBarUI;
        CharacterEffectListUI keptEffect = playerUi.EffectListUI;
        uiManager.ReleaseWorldUI(oldStatus);
        Assert.IsNull(playerUi.StatusBarUI);
        Assert.AreSame(keptEffect, playerUi.EffectListUI);

        playerUi.ShowUI();
        Assert.IsNotNull(playerUi.StatusBarUI);
        Assert.AreSame(player.transform, playerUi.StatusBarUI.TargetTransform);
        Assert.AreSame(keptEffect, playerUi.EffectListUI);

        // 4. 비활성 상태의 컨트롤러도 ClearWorldUILayer 시 참조가 안전하게 분리되어야 함
        player.gameObject.SetActive(false);
        uiManager.ClearWorldUILayer();
        Assert.IsNull(playerUi.StatusBarUI);
        Assert.IsNull(playerUi.EffectListUI);
    }

    private (UIManager uiManager, AssetCacheManager cacheManager) SetupWorldUIPoolEnvironment()
    {
        GameObject uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        Assert.IsNotNull(uiPrefab, "UIManager.prefab을 찾을 수 없습니다.");

        GameObject uiGo = Track(Object.Instantiate(uiPrefab));
        UIManager uiManager = uiGo.GetComponent<UIManager>();
        InvokePrivateMethod(uiManager, "Awake");
        Assert.AreSame(uiManager, UIManager.instance);

        GameObject cacheGo = Track(new GameObject("TestAssetCacheManager"));
        AssetCacheManager cacheManager = cacheGo.AddComponent<AssetCacheManager>();
        InvokePrivateMethod(cacheManager, "Awake");
        Assert.AreSame(cacheManager, AssetCacheManager.instance);

        GameObject statusPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterStatusBarUI.prefab");
        GameObject effectPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterEffectListUI.prefab");
        GameObject intentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterIntentUI.prefab");
        Assert.IsNotNull(statusPrefab);
        Assert.IsNotNull(effectPrefab);
        Assert.IsNotNull(intentPrefab);

        var uiDict = new Dictionary<string, GameObject>
        {
            [UIConstants.PREFAB_CHARACTER_STATUS_BAR] = statusPrefab,
            [UIConstants.PREFAB_CHARACTER_EFFECT_LIST] = effectPrefab,
            [UIConstants.PREFAB_CHARACTER_INTENT] = intentPrefab
        };
        SetPrivateField(cacheManager, "uiDict", uiDict);
        SetPrivateField(cacheManager, "<isLoadComplete>k__BackingField", true);

        return (uiManager, cacheManager);
    }

    private (Character character, CharacterUIController uiController) CreateTestCombatant(
        string name,
        CharacterFaction faction,
        float curHealth,
        float maxHealth)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = maxHealth,
            maxStamina = 10f
        });
        character.curHealth = curHealth;

        CharacterUIController uiCtrl = go.AddComponent<CharacterUIController>();
        InvokePrivateMethod(uiCtrl, "Awake");
        return (character, uiCtrl);
    }

    private static void DestroyAndClear(List<GameObject> objects)
    {
        for (int i = objects.Count - 1; i >= 0; i--)
        {
            if (objects[i] != null)
            {
                Object.DestroyImmediate(objects[i]);
            }
        }
        objects.Clear();
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"Method '{methodName}' not found on {target.GetType().Name}");
        method.Invoke(target, args);
    }

    private static object GetPrivateField(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        return field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}");
        field.SetValue(target, value);
    }

    private CharacterStatusBarUI CreateStubStatusBar(Transform parent, string name, Transform target)
    {
        GameObject go = Track(new GameObject(name, typeof(RectTransform)));
        go.transform.SetParent(parent, false);
        CharacterStatusBarUI ui = go.AddComponent<CharacterStatusBarUI>();
        ui.SetTarget(target, Vector3.zero);
        return ui;
    }

    private CharacterEffectListUI CreateStubEffectList(Transform parent, string name, Transform target)
    {
        GameObject go = Track(new GameObject(name, typeof(RectTransform)));
        go.transform.SetParent(parent, false);
        CharacterEffectListUI ui = go.AddComponent<CharacterEffectListUI>();
        ui.SetTarget(target, Vector3.zero);
        return ui;
    }

    private static void RegisterMeta(UIManager uiManager, Component comp, int typeOrder)
    {
        Assert.IsNotNull(uiManager.WorldUIRender);
        uiManager.WorldUIRender.RegisterWorldUIMeta(comp, typeOrder);
    }
}
