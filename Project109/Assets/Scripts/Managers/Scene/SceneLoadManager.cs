using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public class SceneLoadManager : MonoBehaviour
{
    public static SceneLoadManager instance { get; private set; }

    [Header("Screen Fader")]
    [SerializeField] private ScreenFader _screenFaderPrefab;
    public ScreenFader screenFader { get; private set; }

    private string currentLoadedSubScene = "";
    private CancellationTokenSource _transitionCts;

    /// <summary>현재 서브씬 전환(TransitionToSubSceneAsync / LoadInitialSubSceneAsync)이 진행 중인지 여부입니다.</summary>
    public bool IsTransitionActive => _transitionCts != null;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(this.gameObject);
            }
            InitializeScreenFader();
        }
        else if (instance != this)
        {
            Destroy(this.gameObject);
        }
    }

    private void InitializeScreenFader()
    {
        if (screenFader != null) return;

        if (_screenFaderPrefab != null)
        {
            screenFader = Instantiate(_screenFaderPrefab, transform);
        }
        else
        {
            screenFader = GetComponentInChildren<ScreenFader>();
        }
    }

    private void CancelActiveTransition()
    {
        if (_transitionCts != null)
        {
            _transitionCts.Cancel();
            _transitionCts.Dispose();
            _transitionCts = null;
        }
    }

    private CancellationTokenSource BeginTransitionScope(CancellationToken externalToken)
    {
        CancelActiveTransition();
        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource localCts = externalToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(destroyToken, externalToken)
            : CancellationTokenSource.CreateLinkedTokenSource(destroyToken);
        _transitionCts = localCts;
        return localCts;
    }

    private void EndTransitionScope(CancellationTokenSource localCts)
    {
        if (ReferenceEquals(_transitionCts, localCts))
        {
            _transitionCts = null;
        }
        localCts.Dispose();
    }

    /// <summary>
    /// 외부 시스템에서 화면 암전이 필요할 때 호출합니다.
    /// </summary>
    public UniTask FadeInAsync(float duration = 0.35f, CancellationToken cancellationToken = default)
    {
        InitializeScreenFader();
        if (screenFader == null)
        {
            return UniTask.CompletedTask;
        }
        return screenFader.FadeInAsync(duration, cancellationToken);
    }

    /// <summary>
    /// 외부 시스템에서 화면 밝아짐이 필요할 때 호출합니다.
    /// </summary>
    public UniTask FadeOutAsync(float duration = 0.35f, CancellationToken cancellationToken = default)
    {
        InitializeScreenFader();
        if (screenFader == null)
        {
            return UniTask.CompletedTask;
        }
        return screenFader.FadeOutAsync(duration, cancellationToken);
    }

    public void LoadScene(string sceneName)
    {
        CancelActiveTransition();
        TimeScaleCoordinator.ResetAll();
        if (screenFader != null)
        {
            screenFader.HideImmediate();
        }
        currentLoadedSubScene = string.Empty;
        SceneManager.LoadScene(sceneName);
    }

    /// <summary>
    /// 서브씬 전환 통합 비동기 인터페이스입니다. (암전 -> 이전 서브씬 언로드 -> 신규 서브씬 가산 로드 -> Start 보장 대기 -> 선택적 밝아짐)
    /// </summary>
    public async UniTask TransitionToSubSceneAsync(string newSubSceneName, CancellationToken cancellationToken = default, bool autoFadeOut = true)
    {
        CancellationTokenSource localCts = BeginTransitionScope(cancellationToken);
        CancellationToken ct = localCts.Token;
        bool fadeInStarted = false;
        TimeScaleCoordinator.ResetAll();

        try
        {
            // 1. ScreenFader를 통한 화면 암전 (FadeIn)
            fadeInStarted = true;
            await FadeInAsync(0.5f, ct);

            // 2. 기존 로드된 서브씬이 있다면 비동기 언로드
            if (!string.IsNullOrEmpty(currentLoadedSubScene))
            {
                Scene prevScene = SceneManager.GetSceneByPath(currentLoadedSubScene);
                if (prevScene.IsValid() && prevScene.isLoaded)
                {
                    AsyncOperation unloadOp = SceneManager.UnloadSceneAsync(prevScene);
                    if (unloadOp != null)
                    {
                        await unloadOp.ToUniTask(cancellationToken: ct);
                    }
                }
                currentLoadedSubScene = string.Empty;
            }

            // 3. 신규 서브씬을 Additive(가산) 모드로 비동기 로드
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(newSubSceneName, LoadSceneMode.Additive);
            if (loadOp != null)
            {
                await loadOp.ToUniTask(cancellationToken: ct);
            }

            // 4. 로드 완료 후, 해당 씬을 Active Scene으로 변경
            Scene loadedScene = SceneManager.GetSceneByPath(newSubSceneName);
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                SceneManager.SetActiveScene(loadedScene);
            }

            currentLoadedSubScene = newSubSceneName;

            // 5. 새로 활성화된 서브씬 내 모든 MonoBehaviour의 Start() 실행을 보장하기 위해 1프레임 대기
            await UniTask.Yield(PlayerLoopTiming.Update, ct);

            // 6. 화면 밝아짐 (FadeOut — 호출자가 후속 스테이지 로드를 마친 뒤 직접 FadeOut하는 경우 생략 가능)
            if (autoFadeOut)
            {
                FadeOutAsync(0.5f, this.GetCancellationTokenOnDestroy()).Forget();
            }
        }
        catch
        {
            // 새 전환이 현재 스코프를 대체하지 않았고 매니저가 살아있는 상태에서 중단되었다면 암전 고착을 즉시 해제
            if (fadeInStarted && ReferenceEquals(_transitionCts, localCts) && this != null && screenFader != null)
            {
                screenFader.HideImmediate();
            }
            throw;
        }
        finally
        {
            EndTransitionScope(localCts);
        }
    }

    /// <summary>
    /// 초기 서브씬 설정용 비동기 인터페이스입니다. (최초 GameScene 진입 시 은신처 또는 던전 씬을 가산 로드)
    /// </summary>
    public async UniTask LoadInitialSubSceneAsync(string subSceneName, CancellationToken cancellationToken = default)
    {
        CancellationTokenSource localCts = BeginTransitionScope(cancellationToken);
        CancellationToken ct = localCts.Token;
        TimeScaleCoordinator.ResetAll();

        try
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(subSceneName, LoadSceneMode.Additive);
            if (loadOp != null)
            {
                await loadOp.ToUniTask(cancellationToken: ct);
            }

            Scene loadedScene = SceneManager.GetSceneByPath(subSceneName);
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                SceneManager.SetActiveScene(loadedScene);
                currentLoadedSubScene = subSceneName;
            }

            // 새로 활성화된 서브씬 내 모든 MonoBehaviour의 Start() 실행을 보장하기 위해 1프레임 대기
            await UniTask.Yield(PlayerLoopTiming.Update, ct);
        }
        finally
        {
            EndTransitionScope(localCts);
        }
    }

    private void OnDestroy()
    {
        CancelActiveTransition();
        if (instance == this)
        {
            TimeScaleCoordinator.ResetAll();
            instance = null;
        }
    }
}
