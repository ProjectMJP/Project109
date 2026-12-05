using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

public class ActionQueueManager : MonoBehaviour
{
    private static ActionQueueManager _instance;
    private static bool _isShuttingDown = false;

    /// <summary>
    /// 전역 액션 큐의 Busy 상태가 바뀔 때 발행되는 이벤트입니다.
    /// </summary>
    public static event System.Action<bool> OnGlobalBusyStateChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _instance = null;
        _isShuttingDown = false;
        OnGlobalBusyStateChanged = null;
    }

    /// <summary>
    /// 지연 생성(Lazy Instantiation)을 유발하지 않고 현재 활성 인스턴스가 존재하는지 확인합니다.
    /// </summary>
    public static bool HasInstance => _instance != null && !_isShuttingDown;

    public static ActionQueueManager Instance
    {
        get
        {
            if (_isShuttingDown) return null;

            if (_instance == null)
            {
                _instance = FindFirstObjectByType<ActionQueueManager>();
                if (_instance == null)
                {
                    GameObject go = new GameObject("ActionQueueManager");
                    _instance = go.AddComponent<ActionQueueManager>();
                }
            }
            return _instance;
        }
    }

    private Queue<BattleAction> _actionQueue = new Queue<BattleAction>();
    private BattleAction _currentAction;
    private bool _isProcessing = false;
    private bool _lastNotifiedBusy = false;
    private CancellationTokenSource _queueCts;

    // 선입력 최대 저장 수 제한 (너무 많은 큐가 쌓여 오조작되는 현상 예방)
    [SerializeField] private int _maxQueueSize = 4;

    private void NotifyBusyStateIfChanged()
    {
        bool currentBusy = IsBusy;
        if (_lastNotifiedBusy == currentBusy)
        {
            return;
        }

        _lastNotifiedBusy = currentBusy;
        OnGlobalBusyStateChanged?.Invoke(currentBusy);
    }

    private void Awake()
    {
        if (_instance == null)
        {
            _instance = this;
            LuaManager.OnBeforeLuaEnvDispose -= HandleBeforeLuaEnvDispose;
            LuaManager.OnBeforeLuaEnvDispose += HandleBeforeLuaEnvDispose;
        }
        else if (_instance != this)
        {
            Destroy(gameObject);
        }
    }

    private void OnApplicationQuit()
    {
        _isShuttingDown = true;
    }

    private void OnDestroy()
    {
        LuaManager.OnBeforeLuaEnvDispose -= HandleBeforeLuaEnvDispose;
        ClearQueue(invokeCanceled: false);
        if (_instance == this)
        {
            _instance = null;
        }
    }

    private void HandleBeforeLuaEnvDispose()
    {
        // LuaEnv 종료 직전 대기 중이던 CardPlayAction/코루틴이 Lua 참조를 붙잡지 않도록 콜백 없이 즉시 비웁니다.
        ClearQueue(invokeCanceled: false);
    }

    public bool IsBusy => _isProcessing || _actionQueue.Count > 0;

    /// <summary>
    /// 현재 대기 중인 모든 액션 처리가 끝나 큐가 유휴 상태(IsBusy == false)가 될 때까지 비동기로 대기합니다.
    /// </summary>
    public async UniTask WaitUntilIdleAsync(CancellationToken cancellationToken = default)
    {
        if (!IsBusy)
        {
            return;
        }

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        try
        {
            await UniTask.WaitUntil(() => this == null || !IsBusy, PlayerLoopTiming.Update, effectiveToken);
        }
        finally
        {
            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }
    }

    private CancellationToken GetOrCreateQueueToken()
    {
        if (_queueCts == null || _queueCts.IsCancellationRequested)
        {
            if (_queueCts != null)
            {
                _queueCts.Dispose();
            }
            _queueCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        }
        return _queueCts.Token;
    }

    private void CancelAndDisposeQueueCts()
    {
        if (_queueCts != null)
        {
            _queueCts.Cancel();
            _queueCts.Dispose();
            _queueCts = null;
        }
    }

    /// <summary>
    /// 새로운 액션을 큐에 추가합니다. forceEnqueue가 true인 경우 큐 크기 제한을 무시합니다 (몬스터 AI 및 시스템 전용).
    /// </summary>
    public bool EnqueueAction(BattleAction action, bool forceEnqueue = false)
    {
        if (!forceEnqueue && _actionQueue.Count >= _maxQueueSize)
        {
            Debug.LogWarning("[ActionQueue] 선입력 큐가 가득 차 입력을 무시합니다.");
            return false; // 선입력 초과로 거부
        }

        _actionQueue.Enqueue(action);

        if (!_isProcessing)
        {
            StartCoroutine(ProcessQueueRoutine());
        }

        NotifyBusyStateIfChanged();
        return true;
    }

    private IEnumerator ProcessQueueRoutine()
    {
        _isProcessing = true;
        NotifyBusyStateIfChanged();
        try
        {
            while (_actionQueue.Count > 0)
            {
                _currentAction = _actionQueue.Dequeue();
                if (_currentAction == null) continue;

                // 안전 래퍼를 통해 액션 코루틴 실행 및 예외 격리
                yield return StartCoroutine(SafeExecuteAction(_currentAction));
                _currentAction = null;
            }
        }
        finally
        {
            // 어떤 예외나 중단이 발생해도 _isProcessing 잠금 해제 보장
            _currentAction = null;
            _isProcessing = false;
            NotifyBusyStateIfChanged();
        }
    }

    private IEnumerator SafeExecuteAction(BattleAction action)
    {
        if (action is AsyncBattleAction asyncAction)
        {
            return SafeExecuteAsyncAction(asyncAction);
        }

        return SafeExecuteCoroutineAction(action);
    }

    private IEnumerator SafeExecuteAsyncAction(AsyncBattleAction action)
    {
        CancellationToken queueToken = GetOrCreateQueueToken();
        UniTask task;
        try
        {
            task = action.ExecuteAsync(queueToken);
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[ActionQueue] 비동기 액션 초기화 중 예외 발생 ({action.GetType().Name}):\n{ex}");
            if (action.caster != null && !action.caster.isDead && action.caster.currentState != CharacterState.Idle)
            {
                action.caster.currentState = CharacterState.Idle;
            }
            action.OnCanceled();
            yield break;
        }

        UniTask.Awaiter awaiter = task.GetAwaiter();
        while (!awaiter.IsCompleted)
        {
            yield return null;
        }

        try
        {
            awaiter.GetResult();
        }
        catch (OperationCanceledException)
        {
            // ClearQueue 또는 파괴에 의한 정상 취소
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[ActionQueue] 비동기 액션 실행 중 예외 발생 ({action.GetType().Name}):\n{ex}");
            if (action.caster != null && !action.caster.isDead && action.caster.currentState != CharacterState.Idle)
            {
                action.caster.currentState = CharacterState.Idle;
            }
            action.OnCanceled();
        }
    }

    private IEnumerator SafeExecuteCoroutineAction(BattleAction action)
    {
        IEnumerator routine = null;
        try
        {
            routine = action.ExecuteRoutine();
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[ActionQueue] 액션 초기화 중 예외 발생 ({action.GetType().Name}):\n{ex}");
            action.OnCanceled();
            yield break;
        }

        while (true)
        {
            object currentYield = null;
            try
            {
                if (!routine.MoveNext())
                    break;
                currentYield = routine.Current;
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[ActionQueue] 액션 실행 중 예외 발생 ({action.GetType().Name}):\n{ex}");
                // 비정상 종료 시 캐릭터 상태 강제 복구 및 리소스 정리
                if (action.caster != null && !action.caster.isDead && action.caster.currentState != CharacterState.Idle)
                {
                    action.caster.currentState = CharacterState.Idle;
                }
                action.OnCanceled();
                yield break;
            }

            yield return currentYield;
        }
    }

    /// <summary>
    /// 전투 종료 시 큐 강제 클리어 및 대기 중 액션 리소스 정리
    /// </summary>
    public void ClearQueue(bool invokeCanceled = true)
    {
        CancelAndDisposeQueueCts();
        if (this != null)
        {
            StopAllCoroutines();
        }
        if (_currentAction != null)
        {
            if (invokeCanceled)
            {
                _currentAction.OnCanceled();
            }
            _currentAction = null;
        }
        while (_actionQueue.Count > 0)
        {
            var action = _actionQueue.Dequeue();
            if (invokeCanceled)
            {
                action?.OnCanceled();
            }
        }
        _isProcessing = false;
        NotifyBusyStateIfChanged();
    }

}
