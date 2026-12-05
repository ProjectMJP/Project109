using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

/// <summary>
/// UniTask 기반의 비동기 전투 액션 추상 클래스입니다.
/// 기존 IEnumerator 기반 BattleAction(CardPlayAction, EnemyMoveAction 등)과 공존하면서
/// CancellationToken 기반 안전 취소와 UniTask.WhenAll 병렬/직렬 연출 시퀀스 확장을 제공합니다.
/// </summary>
public abstract class AsyncBattleAction : BattleAction
{
    protected AsyncBattleAction(Character caster) : base(caster) { }

    /// <summary>
    /// UniTask 기반의 비동기 액션 실행 진입점입니다.
    /// ActionQueueManager.ClearQueue 호출 시 전달된 cancellationToken이 즉시 취소됩니다.
    /// </summary>
    public abstract UniTask ExecuteAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 기존 코루틴 호출부와의 브릿지용 실행 루틴입니다.
    /// ActionQueueManager에서는 ExecuteAsync를 직접 실행합니다.
    /// </summary>
    public sealed override IEnumerator ExecuteRoutine()
    {
        UniTask.Awaiter awaiter = ExecuteAsync(CancellationToken.None).GetAwaiter();
        while (!awaiter.IsCompleted)
        {
            yield return null;
        }
        awaiter.GetResult();
    }
}

/// <summary>
/// 람다/델리게이트 기반의 경량 UniTask 비동기 전투 액션입니다.
/// </summary>
public sealed class DelegateAsyncBattleAction : AsyncBattleAction
{
    private readonly Func<CancellationToken, UniTask> _executeAsync;
    private readonly Action _onCanceled;

    public DelegateAsyncBattleAction(Character caster, Func<CancellationToken, UniTask> executeAsync, Action onCanceled = null)
        : base(caster)
    {
        _executeAsync = executeAsync;
        _onCanceled = onCanceled;
    }

    public override UniTask ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _executeAsync != null ? _executeAsync(cancellationToken) : UniTask.CompletedTask;
    }

    public override void OnCanceled()
    {
        _onCanceled?.Invoke();
    }
}

/// <summary>
/// 복수의 비동기 전투 연출/액션을 UniTask.WhenAll로 병렬 실행하는 합성 액션입니다.
/// </summary>
public sealed class ParallelBattleAction : AsyncBattleAction
{
    private readonly AsyncBattleAction[] _actions;

    public IReadOnlyList<AsyncBattleAction> Actions => _actions;

    public ParallelBattleAction(Character caster, params AsyncBattleAction[] actions) : base(caster)
    {
        _actions = actions ?? Array.Empty<AsyncBattleAction>();
    }

    public ParallelBattleAction(Character caster, IList<AsyncBattleAction> actions) : base(caster)
    {
        if (actions == null || actions.Count == 0)
        {
            _actions = Array.Empty<AsyncBattleAction>();
            return;
        }

        _actions = new AsyncBattleAction[actions.Count];
        for (int i = 0; i < actions.Count; i++)
        {
            _actions[i] = actions[i];
        }
    }

    public override UniTask ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_actions.Length == 0)
        {
            return UniTask.CompletedTask;
        }

        if (_actions.Length == 1)
        {
            return _actions[0] != null ? _actions[0].ExecuteAsync(cancellationToken) : UniTask.CompletedTask;
        }

        UniTask[] tasks = new UniTask[_actions.Length];
        for (int i = 0; i < _actions.Length; i++)
        {
            tasks[i] = _actions[i] != null ? _actions[i].ExecuteAsync(cancellationToken) : UniTask.CompletedTask;
        }

        return UniTask.WhenAll(tasks);
    }

    public override void OnCanceled()
    {
        for (int i = 0; i < _actions.Length; i++)
        {
            _actions[i]?.OnCanceled();
        }
    }
}

/// <summary>
/// 복수의 비동기 전투 연출/액션을 직렬 순서대로 await 실행하는 합성 액션입니다.
/// </summary>
public sealed class SequentialBattleAction : AsyncBattleAction
{
    private readonly AsyncBattleAction[] _actions;

    public IReadOnlyList<AsyncBattleAction> Actions => _actions;

    public SequentialBattleAction(Character caster, params AsyncBattleAction[] actions) : base(caster)
    {
        _actions = actions ?? Array.Empty<AsyncBattleAction>();
    }

    public SequentialBattleAction(Character caster, IList<AsyncBattleAction> actions) : base(caster)
    {
        if (actions == null || actions.Count == 0)
        {
            _actions = Array.Empty<AsyncBattleAction>();
            return;
        }

        _actions = new AsyncBattleAction[actions.Count];
        for (int i = 0; i < actions.Count; i++)
        {
            _actions[i] = actions[i];
        }
    }

    public override async UniTask ExecuteAsync(CancellationToken cancellationToken)
    {
        for (int i = 0; i < _actions.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AsyncBattleAction child = _actions[i];
            if (child != null)
            {
                await child.ExecuteAsync(cancellationToken);
            }
        }
    }

    public override void OnCanceled()
    {
        for (int i = 0; i < _actions.Length; i++)
        {
            _actions[i]?.OnCanceled();
        }
    }
}
