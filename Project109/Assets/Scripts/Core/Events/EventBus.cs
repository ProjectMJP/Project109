using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// EventBus 리스너의 고정 4단계 우선순위 티어입니다.
/// 값이 낮을수록 먼저 실행되며, 동일 티어 내에서는 등록 순(FIFO)으로 실행됩니다.
/// </summary>
public enum EventPriority
{
    SystemImmunity = 0,
    StatusEffect = 100,
    PassiveRelic = 200,
    OneShotTrigger = 300
}

public class EventBus<TEventBase>
{
    private readonly Dictionary<Type, IList> _listeners = new();
    private readonly Dictionary<Type, List<int>> _priorities = new();

    public List<T> GetListeners<T>() where T : TEventBase
    {
        var type = typeof(T);
        if (!_listeners.TryGetValue(type, out var list))
        {
            list = new List<T>();
            _listeners[type] = list;
            _priorities[type] = new List<int>();
        }
        return (List<T>)list;
    }

    private List<int> GetPriorities(Type type)
    {
        if (!_priorities.TryGetValue(type, out var list))
        {
            list = new List<int>();
            _priorities[type] = list;
        }
        return list;
    }

    /// <summary>
    /// 등록된 리스너가 존재할 경우에만 리스트를 반환합니다. (새로운 List 힙 할당 방지)
    /// </summary>
    public bool TryGetListeners<T>(out List<T> listeners) where T : TEventBase
    {
        if (_listeners.TryGetValue(typeof(T), out var list))
        {
            listeners = (List<T>)list;
            return listeners.Count > 0;
        }
        listeners = null;
        return false;
    }

    /// <summary>
    /// 등록된 리스너와 각 리스너의 우선순위 배열을 함께 반환합니다. (힙 할당 없음)
    /// </summary>
    public bool TryGetListenersWithPriorities<T>(out List<T> listeners, out List<int> priorities) where T : TEventBase
    {
        var type = typeof(T);
        if (_listeners.TryGetValue(type, out var list) && _priorities.TryGetValue(type, out var prioList))
        {
            listeners = (List<T>)list;
            priorities = prioList;
            return listeners.Count > 0;
        }
        listeners = null;
        priorities = null;
        return false;
    }

    /// <summary>
    /// 지정한 우선순위 티어에 맞춰 리스너를 정렬 삽입합니다.
    /// 역순 디스패치(Count - 1 -> 0) 시 낮은 우선순위 값(상위 티어)이 먼저 실행되고,
    /// 동일 티어 내에서는 먼저 등록된 항목이 먼저 실행(FIFO)되도록 내림차순으로 유지합니다.
    /// </summary>
    public void Add<T>(T action, EventPriority priority = EventPriority.StatusEffect) where T : TEventBase
    {
        var listeners = GetListeners<T>();
        var priorities = GetPriorities(typeof(T));
        int p = (int)priority;

        int insertIndex = 0;
        while (insertIndex < priorities.Count && priorities[insertIndex] > p)
        {
            insertIndex++;
        }

        listeners.Insert(insertIndex, action);
        priorities.Insert(insertIndex, p);
    }

    public void Remove<T>(T action) where T : TEventBase
    {
        if (TryGetListeners<T>(out var listeners))
        {
            int index = listeners.IndexOf(action);
            if (index >= 0)
            {
                listeners.RemoveAt(index);
                if (_priorities.TryGetValue(typeof(T), out var priorities) && index < priorities.Count)
                {
                    priorities.RemoveAt(index);
                }
            }
        }
    }

    public void Invoke<T>(Action<T> invoker) where T : TEventBase
    {
        if (TryGetListeners<T>(out var listeners))
        {
            for (int i = listeners.Count - 1; i >= 0; i--)
            {
                invoker(listeners[i]);
            }
        }
    }

    public void Clear()
    {
        _listeners.Clear();
        _priorities.Clear();
    }
}
