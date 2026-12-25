using XLua;
using System.Collections.Generic;

public static partial class LuaEventBinder
{
    // =========================================================
    // 1. Character Events (전투 및 캐릭터 상태 관련)
    // =========================================================
    public static partial void BindCharacterEvents(LuaTable luaTable, EventBus<ICharacterEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.StatusEffect);
    public static partial void UnbindCharacterEvents(EventBus<ICharacterEvent> eventBus, List<object> activeProxies);

    // =========================================================
    // 2. Player Events (게임 진행, 덱, 재화 관련)
    // =========================================================
    public static partial void BindPlayerEvents(LuaTable luaTable, EventBus<IPlayerEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.PassiveRelic);
    public static partial void UnbindPlayerEvents(EventBus<IPlayerEvent> eventBus, List<object> activeProxies);

    /// <summary>
    /// EventBus 구독 해제 후 활성 프록시 리스트에 남아 있던 XLua InterfaceBridge(LuaBase) 네이티브 참조를 즉시 해제합니다.
    /// </summary>
    public static void DisposeProxies(List<object> activeProxies)
    {
        if (activeProxies == null || activeProxies.Count == 0)
        {
            return;
        }

        bool canDisposeLua = LuaManager.IsLuaEnvAlive;
        for (int i = 0; i < activeProxies.Count; i++)
        {
            if (canDisposeLua && activeProxies[i] is LuaBase luaProxy)
            {
                try
                {
                    luaProxy.Dispose();
                }
                catch (System.ObjectDisposedException)
                {
                }
                catch (System.InvalidOperationException)
                {
                }
            }
        }

        activeProxies.Clear();
    }


    // =========================================================
    // 3. Helper Methods (내부 동작용 — 컴파일 타임 상수 문자열 주입으로 GC 무할당)
    // =========================================================

    private static EventPriority ResolvePriority(LuaTable luaTable, EventPriority defaultPriority)
    {
        if (luaTable == null || !luaTable.ContainsKey("eventPriority"))
        {
            return defaultPriority;
        }

        // XLua에서 EventStructs.EventPriority.* 값은 LUA_TUSERDATA(C# enum)로 저장되므로
        // Get<int> 대신 Get<object>로 enum userdata와 Lua 숫자(long/double/int)를 모두 해석한다.
        object raw = luaTable.Get<object>("eventPriority");
        if (raw is EventPriority enumPriority)
        {
            return enumPriority;
        }
        if (raw is int intVal)
        {
            return (EventPriority)intVal;
        }
        if (raw is long longVal)
        {
            return (EventPriority)(int)longVal;
        }
        if (raw is double doubleVal)
        {
            return (EventPriority)(int)doubleVal;
        }
        if (raw is float floatVal)
        {
            return (EventPriority)(int)floatVal;
        }

        return defaultPriority;
    }

    private static void BindCharacter<T>(LuaTable luaTable, string methodName, EventBus<ICharacterEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.StatusEffect) where T : class, ICharacterEvent
    {
        if (luaTable.ContainsKey(methodName))
        {
            var proxy = luaTable.Cast<T>();
            eventBus.Add<T>(proxy, priority);
            activeProxies.Add(proxy);
        }
    }

    private static void BindCharacter<T>(LuaTable luaTable, EventBus<ICharacterEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.StatusEffect) where T : class, ICharacterEvent
    {
        BindCharacter<T>(luaTable, typeof(T).Name.Substring(1), eventBus, activeProxies, priority);
    }

    private static void BindPlayer<T>(LuaTable luaTable, string methodName, EventBus<IPlayerEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.PassiveRelic) where T : class, IPlayerEvent
    {
        if (luaTable.ContainsKey(methodName))
        {
            var proxy = luaTable.Cast<T>();
            eventBus.Add<T>(proxy, priority);
            activeProxies.Add(proxy);
        }
    }

    private static void BindPlayer<T>(LuaTable luaTable, EventBus<IPlayerEvent> eventBus, List<object> activeProxies, EventPriority priority = EventPriority.PassiveRelic) where T : class, IPlayerEvent
    {
        BindPlayer<T>(luaTable, typeof(T).Name.Substring(1), eventBus, activeProxies, priority);
    }
}
