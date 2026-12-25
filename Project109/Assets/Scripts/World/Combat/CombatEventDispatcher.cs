using EventStructs;

/// <summary>
/// 전투 이벤트 버스(EventBus&lt;ICharacterEvent&gt;) 및 플레이어 이벤트 버스(EventBus&lt;IPlayerEvent&gt;)에
/// 등록된 리스너들에게 무할당(Zero-Alloc) 역순 루프로 이벤트를 디스패치하는 정적 유틸리티 클래스입니다.
/// 실제 Dispatch 메서드들은 EventBinderSourceGenerator(Roslyn Source Generator)에 의해
/// 컴파일 타임에 자동 생성됩니다 (CombatEventDispatcher.g.cs, PlayerEventDispatcher.g.cs).
/// </summary>
public static partial class CombatEventDispatcher
{
    /// <summary>
    /// 지정한 최대 우선순위(maxPriority 이하, 기본 EventPriority.SystemImmunity) 티어의
    /// IOnBeforeTakeDamage 리스너만 무할당 역순 루프로 디스패치합니다.
    /// HPLoss/NoTargetEvents 피해의 시스템 면역 판정 및 Cancel 조기 중단에 사용됩니다.
    /// </summary>
    public static void DispatchBeforeTakeDamageUpToPriority(
        EventBus<ICharacterEvent> bus,
        ref DamageInfo info,
        EventPriority maxPriority = EventPriority.SystemImmunity)
    {
        if (bus == null || (info.damageFlags & DamageFlag.Cancel) != 0)
        {
            return;
        }

        if (bus.TryGetListenersWithPriorities<IOnBeforeTakeDamage>(out var listeners, out var priorities))
        {
            int limit = (int)maxPriority;
            for (int i = listeners.Count - 1; i >= 0; i--)
            {
                if (i >= listeners.Count)
                {
                    continue;
                }
                if (i < priorities.Count && priorities[i] > limit)
                {
                    // EventBus는 우선순위 내림차순으로 유지하므로 역순 순회 중 limit 초과 시 이후 항목은 모두 하위 티어입니다.
                    break;
                }

                listeners[i].OnBeforeTakeDamage(ref info);
                if ((info.damageFlags & DamageFlag.Cancel) != 0)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// 지정한 우선순위보다 낮은 하위 티어(priority &gt; minExclusivePriority)의
    /// IOnBeforeTakeDamage 리스너를 무할당 역순 루프로 디스패치합니다.
    /// 도중 DamageFlag.Cancel이 설정되면 즉시 중단해 하위 1회성 트리거 소모를 방지합니다.
    /// </summary>
    public static void DispatchBeforeTakeDamageAfterPriority(
        EventBus<ICharacterEvent> bus,
        ref DamageInfo info,
        EventPriority minExclusivePriority = EventPriority.SystemImmunity)
    {
        if (bus == null || (info.damageFlags & DamageFlag.Cancel) != 0)
        {
            return;
        }

        if (bus.TryGetListenersWithPriorities<IOnBeforeTakeDamage>(out var listeners, out var priorities))
        {
            int minLimit = (int)minExclusivePriority;
            for (int i = listeners.Count - 1; i >= 0; i--)
            {
                if (i >= listeners.Count)
                {
                    continue;
                }
                if (i < priorities.Count && priorities[i] <= minLimit)
                {
                    continue;
                }

                listeners[i].OnBeforeTakeDamage(ref info);
                if ((info.damageFlags & DamageFlag.Cancel) != 0)
                {
                    break;
                }
            }
        }
    }
}

public static partial class PlayerEventDispatcher
{
}
