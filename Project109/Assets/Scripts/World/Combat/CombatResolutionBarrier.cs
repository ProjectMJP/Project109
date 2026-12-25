using System;
using System.Collections.Generic;
using EventStructs;
using UnityEngine;

/// <summary>
/// 전투 정산 배리어(중첩 스코프)와 배리어 내 FIFO 연쇄 반응 큐(상한 64회)를 관리하는 L2 코어 컨텍스트입니다.
/// BattleManager(L3)는 호스트 콜백을 등록하여 배리어 종료 시 승패 판정·지연 사망 정리·일괄 Dispose를 확정합니다.
/// </summary>
public static class CombatResolutionBarrier
{
    public const int MaxReactionsPerBarrier = 64;
    public const int MaxNonDamageRecursionDepth = 64;

    private struct PendingReaction
    {
        public bool isDamage;
        public Character damageTarget;
        public DamageInfo damageInfo;
        public Action customAction;
    }

    private static int _scopeDepth = 0;
    private static int _damageExecutionDepth = 0;
    private static int _reactionCountInScope = 0;
    private static bool _isDraining = false;
    private static bool _isFlushingHost = false;
    private static bool _isExecutingReaction = false;
    private static bool _reactionCapLogged = false;
    private static int _nonDamageRecursionDepth = 0;
    private static int _nonDamageChainCount = 0;
    private static bool _nonDamageCapLogged = false;

    private static readonly Queue<PendingReaction> _reactionQueue = new Queue<PendingReaction>(16);

    private static object _activeHost;
    private static Action _onHostBarrierFlush;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        ResetAll();
    }

    /// <summary>현재 정산 배리어 스코프가 열려 있는지 여부입니다.</summary>
    public static bool IsInScope => _scopeDepth > 0 || _isFlushingHost;

    /// <summary>현재 중첩된 정산 배리어 스코프 깊이입니다.</summary>
    public static int ScopeDepth => _scopeDepth;

    /// <summary>현재 Character.TakeDamage 본문이 실행 중인지 여부입니다.</summary>
    public static bool IsExecutingDamage => _damageExecutionDepth > 0;

    /// <summary>현재 FIFO 반응 큐에서 꺼낸 연쇄 반응을 실행 중인지 여부입니다.</summary>
    public static bool IsExecutingReaction => _isExecutingReaction;

    /// <summary>현재 FIFO 반응 큐에 대기 중인 연쇄 반응이 있는지 여부입니다.</summary>
    public static bool HasPendingReactions => _reactionQueue.Count > 0;

    /// <summary>현재 배리어에서 누적 실행된 연쇄 반응 횟수입니다.</summary>
    public static int ExecutedReactionCountInScope => _reactionCountInScope;

    /// <summary>
    /// BattleManager 등 상위 오케스트레이터를 현재 배리어 호스트로 등록합니다.
    /// 최외곽 스코프가 닫힐 때 onBarrierFlush가 호출되어 FIFO 정산 → 승패 판정 → 지연 Dispose를 확정합니다.
    /// </summary>
    public static void RegisterHost(object host, Action onBarrierFlush)
    {
        _activeHost = host;
        _onHostBarrierFlush = onBarrierFlush;
    }

    /// <summary>지정된 호스트가 현재 등록된 호스트와 일치할 때만 등록을 해제합니다.</summary>
    public static void UnregisterHost(object host)
    {
        if (ReferenceEquals(_activeHost, host))
        {
            _activeHost = null;
            _onHostBarrierFlush = null;

            // 전투 강제 중단(ClearQueue(invokeCanceled: false) 등)으로 미해제된 배리어 깊이가 다음 전투로 누수되지 않도록 초기화
            if (!_isFlushingHost)
            {
                _scopeDepth = 0;
                _damageExecutionDepth = 0;
                _reactionCountInScope = 0;
                _isDraining = false;
                _isExecutingReaction = false;
                _reactionCapLogged = false;
                _nonDamageRecursionDepth = 0;
                _nonDamageChainCount = 0;
                _nonDamageCapLogged = false;
                _reactionQueue.Clear();
            }
        }
    }

    /// <summary>테스트 정리 및 전투 완전 초기화용 정적 상태 리셋입니다.</summary>
    public static void ResetAll()
    {
        _scopeDepth = 0;
        _damageExecutionDepth = 0;
        _reactionCountInScope = 0;
        _isDraining = false;
        _isFlushingHost = false;
        _isExecutingReaction = false;
        _reactionCapLogged = false;
        _nonDamageRecursionDepth = 0;
        _nonDamageChainCount = 0;
        _nonDamageCapLogged = false;
        _reactionQueue.Clear();
        _activeHost = null;
        _onHostBarrierFlush = null;
    }

    /// <summary>현재 비-피해 전투 파이프라인(힐/실드/스태미나/이펙트) 동기 재귀 깊이입니다.</summary>
    public static int NonDamageRecursionDepth => _nonDamageRecursionDepth;

    /// <summary>현재 최외곽 비-피해 전투 파이프라인 진입 내에서 누적 실행된 연쇄 횟수입니다.</summary>
    public static int NonDamageChainCount => _nonDamageChainCount;

    /// <summary>
    /// 비-피해 전투 파이프라인(TakeHeal/TakeShield/TakeStamina/SpendStamina/TakeEffect) 진입을 기록하고
    /// 최대 재귀 깊이 또는 누적 연쇄 상한(MaxNonDamageRecursionDepth)을 초과하면 false를 반환해 StackOverflowException 및 분기형 무한 루프를 차단합니다.
    /// </summary>
    public static bool TryEnterNonDamagePipeline(string pipelineName, UnityEngine.Object target)
    {
        if (_nonDamageRecursionDepth >= MaxNonDamageRecursionDepth ||
            _nonDamageChainCount >= MaxNonDamageRecursionDepth)
        {
            if (!_nonDamageCapLogged)
            {
                _nonDamageCapLogged = true;
                string targetLabel = target != null ? target.name : "Unknown";
                Debug.LogError($"[CombatResolutionBarrier] 비-피해 전투 파이프라인({pipelineName}) 재귀 최대 상한({MaxNonDamageRecursionDepth}회)을 초과하여 잔여 연쇄를 강제 차단합니다! (Target: {targetLabel})");
            }
            return false;
        }

        _nonDamageRecursionDepth++;
        _nonDamageChainCount++;
        return true;
    }

    /// <summary>비-피해 전투 파이프라인 종료를 기록합니다.</summary>
    public static void ExitNonDamagePipeline()
    {
        if (_nonDamageRecursionDepth > 0)
        {
            _nonDamageRecursionDepth--;
            if (_nonDamageRecursionDepth == 0)
            {
                _nonDamageChainCount = 0;
                _nonDamageCapLogged = false;
            }
        }
    }

    /// <summary>중첩 가능한 정산 배리어 스코프에 진입합니다.</summary>
    public static void BeginScope()
    {
        if (_scopeDepth == 0 && !_isFlushingHost)
        {
            _reactionCountInScope = 0;
            _reactionCapLogged = false;
        }

        _scopeDepth++;
    }

    /// <summary>
    /// 정산 배리어 스코프를 종료합니다.
    /// 최외곽 스코프(_scopeDepth == 0)에 도달하면 FIFO 반응 큐 정산 및 호스트 배리어 확정을 수행합니다.
    /// </summary>
    public static void EndScope()
    {
        if (_scopeDepth <= 0)
        {
            return;
        }

        _scopeDepth--;
        if (_scopeDepth > 0 || _isFlushingHost)
        {
            return;
        }

        _isFlushingHost = true;
        try
        {
            if (_onHostBarrierFlush != null)
            {
                _onHostBarrierFlush.Invoke();
            }
            else
            {
                DrainReactions();
            }
        }
        finally
        {
            _isFlushingHost = false;
            if (_scopeDepth == 0)
            {
                _reactionQueue.Clear();
                _reactionCountInScope = 0;
                _reactionCapLogged = false;
            }
        }
    }

    /// <summary>Character.TakeDamage 본문 진입을 기록합니다.</summary>
    public static void EnterDamageExecution()
    {
        if (_damageExecutionDepth == 0 && _scopeDepth == 0 && !_isFlushingHost && !_isDraining)
        {
            _reactionCountInScope = 0;
            _reactionCapLogged = false;
        }

        _damageExecutionDepth++;
    }

    /// <summary>Character.TakeDamage 본문 종료를 기록합니다.</summary>
    public static void ExitDamageExecution()
    {
        if (_damageExecutionDepth > 0)
        {
            _damageExecutionDepth--;
        }
    }

    /// <summary>
    /// 피해 연쇄 반응(반사, 사망 폭발 등)을 FIFO 큐에 적재합니다.
    /// 상한(64회)에 이미 도달한 경우 적재를 차단합니다.
    /// </summary>
    public static bool EnqueueDamageReaction(Character target, DamageInfo info)
    {
        if (target == null)
        {
            return false;
        }

        if (_reactionCountInScope >= MaxReactionsPerBarrier)
        {
            LogReactionCapExceeded(target.name);
            return false;
        }

        _reactionQueue.Enqueue(new PendingReaction
        {
            isDamage = true,
            damageTarget = target,
            damageInfo = info,
            customAction = null
        });
        return true;
    }

    /// <summary>일반 연쇄 반응 콜백을 FIFO 큐에 적재합니다.</summary>
    public static bool EnqueueReaction(Action reaction)
    {
        if (reaction == null)
        {
            return false;
        }

        if (_reactionCountInScope >= MaxReactionsPerBarrier)
        {
            LogReactionCapExceeded("CustomReaction");
            return false;
        }

        _reactionQueue.Enqueue(new PendingReaction
        {
            isDamage = false,
            damageTarget = null,
            damageInfo = default,
            customAction = reaction
        });
        return true;
    }

    /// <summary>
    /// 적재된 FIFO 반응 큐를 순차 실행합니다.
    /// 배리어 전체 누적 실행 횟수가 MaxReactionsPerBarrier(64회)에 도달하면 잔여 큐를 비우고 강제 중단합니다.
    /// </summary>
    public static void DrainReactions()
    {
        if (_isDraining)
        {
            return;
        }

        _isDraining = true;
        bool prevExecutingReaction = _isExecutingReaction;
        try
        {
            while (_reactionQueue.Count > 0)
            {
                if (_reactionCountInScope >= MaxReactionsPerBarrier)
                {
                    PendingReaction dropped = _reactionQueue.Peek();
                    string label = dropped.isDamage && dropped.damageTarget != null
                        ? dropped.damageTarget.name
                        : "CustomReaction";
                    LogReactionCapExceeded(label);
                    _reactionQueue.Clear();
                    break;
                }

                PendingReaction next = _reactionQueue.Dequeue();
                _reactionCountInScope++;
                _isExecutingReaction = true;

                try
                {
                    if (next.isDamage)
                    {
                        if (next.damageTarget != null && !next.damageTarget.isDead)
                        {
                            next.damageTarget.ExecuteDamageImmediate(next.damageInfo, isReaction: true);
                        }
                    }
                    else
                    {
                        next.customAction?.Invoke();
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[CombatResolutionBarrier] 연쇄 반응 실행 중 예외 발생:\n{ex}");
                }
            }
        }
        finally
        {
            _isExecutingReaction = prevExecutingReaction;
            _isDraining = false;
        }
    }

    private static void LogReactionCapExceeded(string targetLabel)
    {
        if (_reactionCapLogged)
        {
            return;
        }

        _reactionCapLogged = true;
        Debug.LogError($"[CombatResolutionBarrier] 배리어 내 연쇄 반응 최대 상한({MaxReactionsPerBarrier}회)을 초과하여 잔여 연쇄를 강제 차단합니다! (Target: {targetLabel})");
    }
}
