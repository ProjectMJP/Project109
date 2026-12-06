using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// [20] UniTask 비동기 파이프라인 전환에 대한 EditMode 회귀 테스트입니다.
/// AssetCacheManager, UIManager(OpenUIAsync 입력 잠금 복구), ScreenFader, ActionQueueManager(병렬/직렬 AsyncBattleAction)의
/// 비동기 흐름 및 CancellationToken 안전 취소를 검증합니다.
/// </summary>
[TestFixture]
public class UniTaskAsyncPipelineTests
{
    private sealed class StubUIPanel : UIPanelBase
    {
        public int OpenCount { get; private set; }

        public override void OnOpen()
        {
            base.OnOpen();
            OpenCount++;
        }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

    [SetUp]
    public void SetUp()
    {
        InvokeStaticMethod<AssetCacheManager>("ResetStaticState");
        InvokeStaticMethod<ActionQueueManager>("ResetStaticState");
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<SceneLoadManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<HideoutManager>("instance", null);
    }

    [TearDown]
    public void TearDown()
    {
        if (ActionQueueManager.HasInstance)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: false);
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        InvokeStaticMethod<AssetCacheManager>("ResetStaticState");
        InvokeStaticMethod<ActionQueueManager>("ResetStaticState");
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<SceneLoadManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<HideoutManager>("instance", null);
        ModBootOrchestrator.RegisterBootHook();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    [Test]
    public void AssetCacheManager_RunPostLoadStepsAndCompleteAsync_CancelsCleanlyWithoutMarkingComplete()
    {
        AssetCacheManager.ClearPostLoadSteps();

        GameObject cacheGo = Track(new GameObject("TestAssetCacheCancel"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        InvokePrivateMethod(cache, "Awake");

        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            bool secondStepExecuted = false;
            bool completedEventFired = false;

            AssetCacheManager.RegisterPostLoadStep((cm, ct) =>
            {
                cts.Cancel();
                return UniTask.CompletedTask;
            });
            AssetCacheManager.RegisterPostLoadStep((cm, ct) =>
            {
                secondStepExecuted = true;
                return UniTask.CompletedTask;
            });

            void OnComplete(AssetCacheManager cm) => completedEventFired = true;
            AssetCacheManager.OnAllDataLoadComplete += OnComplete;

            try
            {
                Assert.Throws<OperationCanceledException>(() =>
                {
                    cache.RunPostLoadStepsAndCompleteAsync(cts.Token).GetAwaiter().GetResult();
                });

                Assert.IsFalse(secondStepExecuted, "취소 이후의 후속 부팅 단계는 실행되면 안 됩니다.");
                Assert.IsFalse(cache.isLoadComplete, "취소된 부팅은 isLoadComplete를 true로 전환하면 안 됩니다.");
                Assert.IsFalse(completedEventFired, "취소된 부팅은 완료 이벤트를 발행하면 안 됩니다.");
            }
            finally
            {
                AssetCacheManager.OnAllDataLoadComplete -= OnComplete;
            }
        }
    }

    [Test]
    public void AssetCacheManager_GetUIAsync_ReturnsCachedPrefabImmediatelyAndHonorsCancellation()
    {
        GameObject cacheGo = Track(new GameObject("TestAssetCacheGetUI"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        InvokePrivateMethod(cache, "Awake");

        GameObject prefab = Track(new GameObject("TestCachedUIPrefab"));
        Dictionary<string, GameObject> uiDict = GetPrivateField<Dictionary<string, GameObject>>(cache, "uiDict");
        uiDict["TestCachedUI"] = prefab;

        GameObject resolved = cache.GetUIAsync("TestCachedUI").GetAwaiter().GetResult();
        Assert.AreSame(prefab, resolved);

        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
            {
                cache.GetUIAsync("TestCachedUI", cts.Token).GetAwaiter().GetResult();
            });
        }
    }

    [Test]
    public void UIManager_OpenUIAsync_ReleasesAsyncLockCountOnFailureAndCancellation()
    {
        UIManager uiManager = CreateTestUIManager();

        // 1. AssetCacheManager가 없는 실패 경로에서도 _asyncLoadLockCount가 반드시 0으로 복구되어야 함
        LogAssert.Expect(LogType.Error, "[UIManager] AssetCacheManager is null while loading UI async: MissingPanel");
        StubUIPanel missingResult = uiManager.OpenUIAsync<StubUIPanel>("MissingPanel", UILayerType.Popup, blockWorldInput: true).GetAwaiter().GetResult();
        Assert.IsNull(missingResult);
        Assert.AreEqual(0, GetPrivateField<int>(uiManager, "_asyncLoadLockCount"), "로드 실패 후 _asyncLoadLockCount가 0으로 복구되어야 합니다.");
        Assert.IsFalse(uiManager.IsWorldInputBlocked);

        // 2. 사전 취소된 CancellationToken 전달 시에도 잠금이 누수되지 않아야 함
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
            {
                uiManager.OpenUIAsync<StubUIPanel>("CanceledPanel", UILayerType.Popup, blockWorldInput: true, cts.Token).GetAwaiter().GetResult();
            });
        }
        Assert.AreEqual(0, GetPrivateField<int>(uiManager, "_asyncLoadLockCount"), "취소 후 _asyncLoadLockCount가 0으로 복구되어야 합니다.");
        Assert.IsFalse(uiManager.IsWorldInputBlocked);
    }

    [Test]
    public void UIManager_OpenUIAsync_InstantiatesCachedPrefab_ReusesPanel_AndResetsLock()
    {
        UIManager uiManager = CreateTestUIManager();

        GameObject cacheGo = Track(new GameObject("TestAssetCacheForUI"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        InvokePrivateMethod(cache, "Awake");

        GameObject prefab = Track(new GameObject("TestAsyncPanelPrefab", typeof(RectTransform)));
        StubUIPanel prefabPanel = prefab.AddComponent<StubUIPanel>();
        prefabPanel.uiLayerType = UILayerType.Popup;
        prefabPanel.blockWorldInput = true;

        Dictionary<string, GameObject> uiDict = GetPrivateField<Dictionary<string, GameObject>>(cache, "uiDict");
        uiDict["TestAsyncPanel"] = prefab;

        StubUIPanel first = uiManager.OpenUIAsync<StubUIPanel>("TestAsyncPanel", UILayerType.Popup, blockWorldInput: true).GetAwaiter().GetResult();
        Assert.IsNotNull(first);
        Track(first.gameObject);
        Assert.AreEqual(0, GetPrivateField<int>(uiManager, "_asyncLoadLockCount"), "정상 오픈 완료 후 _asyncLoadLockCount는 0이어야 합니다.");
        Assert.IsTrue(uiManager.IsWorldInputBlocked, "Popup 패널이 열려 있으므로 모달 스택에 의해 월드 입력이 차단되어야 합니다.");
        Assert.AreEqual(1, first.OpenCount);

        StubUIPanel second = uiManager.OpenUIAsync<StubUIPanel>("TestAsyncPanel", UILayerType.Popup, blockWorldInput: true).GetAwaiter().GetResult();
        Assert.AreSame(first, second, "동일 UI 재호출 시 캐시 풀 인스턴스를 무할당 재사용해야 합니다.");
        Assert.AreEqual(2, first.OpenCount);
    }

    [Test]
    public void ScreenFader_ZeroDurationFadeInAndFadeOut_CompletesViaUniTask()
    {
        GameObject root = Track(new GameObject("TestScreenFader"));
        ScreenFader fader = root.AddComponent<ScreenFader>();

        GameObject imgGo = Track(new GameObject("FadeImage", typeof(RectTransform)));
        imgGo.transform.SetParent(root.transform, false);
        Image fadeImage = imgGo.AddComponent<Image>();
        fadeImage.color = new Color(0f, 0f, 0f, 0f);
        SetPrivateField(fader, "fadeImage", fadeImage);
        InvokePrivateMethod(fader, "Awake");

        Assert.IsFalse(fadeImage.gameObject.activeSelf);

        fader.FadeInAsync(0f).GetAwaiter().GetResult();
        Assert.IsTrue(fadeImage.gameObject.activeSelf);
        Assert.IsTrue(fadeImage.raycastTarget);
        Assert.AreEqual(1f, fadeImage.color.a, 0.001f);

        fader.FadeOutAsync(0f).GetAwaiter().GetResult();
        Assert.IsFalse(fadeImage.gameObject.activeSelf);
        Assert.IsFalse(fadeImage.raycastTarget);
        Assert.AreEqual(0f, fadeImage.color.a, 0.001f);

        // 사전 취소된 토큰으로 FadeInAsync 호출 시 오버레이를 켜지 않고 즉시 취소되어야 함
        using (CancellationTokenSource canceledCts = new CancellationTokenSource())
        {
            canceledCts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
            {
                fader.FadeInAsync(0.5f, canceledCts.Token).GetAwaiter().GetResult();
            });
        }
        Assert.IsFalse(fadeImage.gameObject.activeSelf);
        Assert.IsFalse(fadeImage.raycastTarget);

        // HideImmediate 호출 시 암전 상태가 즉시 해제되어야 함
        fader.FadeInAsync(0f).GetAwaiter().GetResult();
        Assert.IsTrue(fadeImage.gameObject.activeSelf);
        fader.HideImmediate();
        Assert.IsFalse(fadeImage.gameObject.activeSelf);
        Assert.IsFalse(fadeImage.raycastTarget);
        Assert.AreEqual(0f, fadeImage.color.a, 0.001f);
    }

    [Test]
    public void HideoutManager_EnterDungeon_DoesNotCancelSubSceneTransitionWhenHideoutManagerDestroyed()
    {
        SceneLoadManager sceneLoadManager = CreateTestSceneLoadManager(out Image fadeImage);

        GameObject gameSceneGo = Track(new GameObject("TestGameSceneManager"));
        GameSceneManager gameSceneManager = gameSceneGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gameSceneManager, "Awake");

        GameObject hideoutGo = Track(new GameObject("TestHideoutManager"));
        HideoutManager hideoutManager = hideoutGo.AddComponent<HideoutManager>();
        InvokePrivateMethod(hideoutManager, "Awake");

        hideoutManager.EnterDungeon();

        CancellationTokenSource activeTransitionCts = GetPrivateField<CancellationTokenSource>(sceneLoadManager, "_transitionCts");
        Assert.IsNotNull(activeTransitionCts, "던전 전환 시작 시 SceneLoadManager의 전환 스코프가 활성화되어야 합니다.");
        Assert.IsFalse(activeTransitionCts.IsCancellationRequested, "전환 시작 직후에는 취소 상태가 아니어야 합니다.");
        Assert.IsTrue(fadeImage.gameObject.activeSelf, "서브씬 전환 시작 시 FadeIn 암전이 개시되어야 합니다.");

        // HideoutScene 언로드로 HideoutManager가 파괴되어도 상주 매니저의 던전 전환 스코프가 자가 취소되면 안 됨
        UnityEngine.Object.DestroyImmediate(hideoutGo);

        CancellationTokenSource ctsAfterHideoutDestroy = GetPrivateField<CancellationTokenSource>(sceneLoadManager, "_transitionCts");
        Assert.AreSame(activeTransitionCts, ctsAfterHideoutDestroy, "HideoutManager 파괴로 인해 진행 중인 서브씬 전환 스코프가 종료되면 안 됩니다.");
        Assert.IsFalse(ctsAfterHideoutDestroy.IsCancellationRequested, "HideoutManager 파괴 시 던전 서브씬 전환 토큰이 취소되면 DungeonScene 로딩이 중단됩니다.");
        Assert.IsTrue(gameSceneManager.isInDungeon, "전환 진행 중에는 isInDungeon 상태가 유지되어야 합니다.");

        // 테스트 종료 전 진행 중인 전환 스코프 정리
        InvokePrivateMethod(sceneLoadManager, "CancelActiveTransition");
        sceneLoadManager.screenFader.HideImmediate();
    }

    [Test]
    public void GameSceneManager_TransitionToDungeonAsync_PreCanceledTokenRollsBackStateAndHidesFader()
    {
        SceneLoadManager sceneLoadManager = CreateTestSceneLoadManager(out Image fadeImage);
        sceneLoadManager.screenFader.FadeInAsync(0f).GetAwaiter().GetResult();
        Assert.IsTrue(fadeImage.gameObject.activeSelf);

        GameObject gameSceneGo = Track(new GameObject("TestGameSceneManagerCancel"));
        GameSceneManager gameSceneManager = gameSceneGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gameSceneManager, "Awake");

        using (CancellationTokenSource canceledCts = new CancellationTokenSource())
        {
            canceledCts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
            {
                gameSceneManager.TransitionToDungeonAsync(canceledCts.Token).GetAwaiter().GetResult();
            });
        }

        Assert.IsFalse(gameSceneManager.isInDungeon, "서브씬 전환이 취소되면 isInDungeon 플래그가 이전 상태로 복구되어야 합니다.");
        Assert.IsFalse(fadeImage.gameObject.activeSelf, "서브씬 전환이 취소되면 화면 암전 오버레이가 고착되지 않고 해제되어야 합니다.");
        Assert.IsFalse(fadeImage.raycastTarget);
        Assert.AreEqual(0f, fadeImage.color.a, 0.001f);
    }

    [Test]
    public void GameSceneManager_TransitionToDungeonAsync_MissingSceneLoadManagerDoesNotFlipInDungeon()
    {
        GameObject gameSceneGo = Track(new GameObject("TestGameSceneManagerNoLoader"));
        GameSceneManager gameSceneManager = gameSceneGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gameSceneManager, "Awake");

        LogAssert.Expect(LogType.Error, "[GameSceneManager] SceneLoadManager 인스턴스가 없습니다.");
        gameSceneManager.TransitionToDungeonAsync().GetAwaiter().GetResult();

        Assert.IsFalse(gameSceneManager.isInDungeon, "SceneLoadManager가 없는 실패 경로에서는 isInDungeon이 true로 고정되면 안 됩니다.");
    }

    [Test]
    public void ParallelAndSequentialBattleActions_RunConcurrentlyAndSequentiallyWithCancellation()
    {
        List<string> log = new List<string>();
        UniTaskCompletionSource gateA = new UniTaskCompletionSource();
        UniTaskCompletionSource gateB = new UniTaskCompletionSource();

        DelegateAsyncBattleAction actionA = new DelegateAsyncBattleAction(null, async ct =>
        {
            log.Add("A_start");
            await gateA.Task;
            log.Add("A_end");
        });
        DelegateAsyncBattleAction actionB = new DelegateAsyncBattleAction(null, async ct =>
        {
            log.Add("B_start");
            await gateB.Task;
            log.Add("B_end");
        });

        ParallelBattleAction parallel = new ParallelBattleAction(null, actionA, actionB);
        UniTask parallelTask = parallel.ExecuteAsync(CancellationToken.None);

        // UniTask.WhenAll 병렬 실행으로 두 액션 모두 즉시 시작되어야 함
        CollectionAssert.AreEqual(new[] { "A_start", "B_start" }, log);
        Assert.AreEqual(UniTaskStatus.Pending, parallelTask.Status);

        gateB.TrySetResult();
        Assert.AreEqual(UniTaskStatus.Pending, parallelTask.Status);

        gateA.TrySetResult();
        parallelTask.GetAwaiter().GetResult();
        CollectionAssert.AreEqual(new[] { "A_start", "B_start", "B_end", "A_end" }, log);

        // SequentialBattleAction 직렬 실행 + 중간 취소 시 후속 스텝 미실행 검증
        List<string> seqLog = new List<string>();
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            SequentialBattleAction sequential = new SequentialBattleAction(
                null,
                new DelegateAsyncBattleAction(null, ct =>
                {
                    seqLog.Add("seq1");
                    cts.Cancel();
                    return UniTask.CompletedTask;
                }),
                new DelegateAsyncBattleAction(null, ct =>
                {
                    seqLog.Add("seq2");
                    return UniTask.CompletedTask;
                }));

            Assert.Throws<OperationCanceledException>(() =>
            {
                sequential.ExecuteAsync(cts.Token).GetAwaiter().GetResult();
            });
            CollectionAssert.AreEqual(new[] { "seq1" }, seqLog);
        }
    }

    [Test]
    public void ActionQueueManager_ClearQueue_CancelsRunningAsyncBattleActionTokenAndCallsOnCanceled()
    {
        GameObject aqGo = Track(new GameObject("TestActionQueueUniTask"));
        ActionQueueManager aq = aqGo.AddComponent<ActionQueueManager>();
        InvokePrivateMethod(aq, "Awake");

        CancellationToken capturedToken = default;
        bool caughtCancelException = false;
        bool onCanceledInvoked = false;
        UniTaskCompletionSource neverComplete = new UniTaskCompletionSource();

        DelegateAsyncBattleAction pendingAction = new DelegateAsyncBattleAction(
            null,
            async ct =>
            {
                capturedToken = ct;
                try
                {
                    await neverComplete.Task.AttachExternalCancellation(ct);
                }
                catch (OperationCanceledException)
                {
                    caughtCancelException = true;
                    throw;
                }
            },
            onCanceled: () => onCanceledInvoked = true);

        Assert.IsTrue(aq.EnqueueAction(pendingAction));
        Assert.IsTrue(aq.IsBusy);
        Assert.IsTrue(capturedToken.CanBeCanceled);
        Assert.IsFalse(capturedToken.IsCancellationRequested);

        aq.ClearQueue(invokeCanceled: true);

        Assert.IsTrue(capturedToken.IsCancellationRequested, "ClearQueue 호출 시 실행 중인 AsyncBattleAction의 CancellationToken이 즉시 취소되어야 합니다.");
        Assert.IsTrue(caughtCancelException, "실행 중이던 AsyncBattleAction이 OperationCanceledException으로 즉시 중단되어야 합니다.");
        Assert.IsTrue(onCanceledInvoked, "ClearQueue(invokeCanceled: true) 호출 시 OnCanceled 콜백이 실행되어야 합니다.");
        Assert.IsFalse(aq.IsBusy);
    }

    private SceneLoadManager CreateTestSceneLoadManager(out Image fadeImage)
    {
        GameObject loaderGo = Track(new GameObject("TestSceneLoadManager"));
        SceneLoadManager loader = loaderGo.AddComponent<SceneLoadManager>();

        GameObject faderGo = Track(new GameObject("TestScreenFader"));
        faderGo.transform.SetParent(loaderGo.transform, false);
        ScreenFader fader = faderGo.AddComponent<ScreenFader>();

        GameObject imgGo = Track(new GameObject("FadeImage", typeof(RectTransform)));
        imgGo.transform.SetParent(faderGo.transform, false);
        fadeImage = imgGo.AddComponent<Image>();
        fadeImage.color = new Color(0f, 0f, 0f, 0f);
        SetPrivateField(fader, "fadeImage", fadeImage);
        InvokePrivateMethod(fader, "Awake");

        InvokePrivateMethod(loader, "Awake");
        return loader;
    }

    private UIManager CreateTestUIManager()
    {
        GameObject root = Track(new GameObject("TestUIManager", typeof(RectTransform)));
        UIManager uiManager = root.AddComponent<UIManager>();

        uiManager.worldUILayer = CreateCanvasLayer(root.transform, "WorldUILayer");
        uiManager.worldDepthUILayer = CreateCanvasLayer(root.transform, "WorldDepthUILayer");
        uiManager.normalUILayer = CreateCanvasLayer(root.transform, "NormalUILayer");
        uiManager.topUILayer = CreateCanvasLayer(root.transform, "TopUILayer");
        uiManager.popupUILayer = CreateCanvasLayer(root.transform, "PopupUILayer");

        InvokePrivateMethod(uiManager, "Awake");
        return uiManager;
    }

    private Canvas CreateCanvasLayer(Transform parent, string name)
    {
        GameObject go = Track(new GameObject(name, typeof(RectTransform), typeof(Canvas)));
        go.transform.SetParent(parent, false);
        return go.GetComponent<Canvas>();
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void InvokeStaticMethod<T>(string methodName)
    {
        MethodInfo method = typeof(T).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{typeof(T).Name}.{methodName} 정적 메서드를 찾을 수 없습니다.");
        method.Invoke(null, null);
    }

    private static TField GetPrivateField<TField>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (TField)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backingField, $"{typeof(T).Name}.{propertyName} 정적 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backingField.SetValue(null, value);
    }
}
