using System;
using System.Collections.Generic;
using XLua;

/// <summary>
/// 유닛(Character)에 부착되어 상시 버프 부여나 이벤트 버스 리스너 바인딩을 수행하는 런타임 태그 인스턴스입니다.
/// CardTag와 대칭 구조를 가지며 Scripts/UnitTags/{tagName}.lua 프로토타입으로부터 생성됩니다.
/// </summary>
public class UnitTag : ILuaOwnedResource
{
    // 이 태그가 부착된 대상 캐릭터
    public Character targetCharacter { get; private set; }

    // 태그 고유 명칭 (예: "Large")
    public string tagName { get; private set; }

    private LuaTable luaTable;
    private readonly List<object> activeProxies = new List<object>();
    private bool _isDisposed = false;

    public UnitTag(string tagName, LuaTable luaLogic)
    {
        this.tagName = tagName;
        this.luaTable = luaLogic;
        if (this.luaTable != null)
        {
            LuaManager.RegisterResource(this);
        }
    }

    public void ReleaseLuaResources()
    {
        OnDetached();
    }

    /// <summary>
    /// 캐릭터에 태그가 부착될 때 호출됩니다.
    /// Lua 측의 OnInit을 실행하고 캐릭터 이벤트 버스에 바인딩합니다.
    /// </summary>
    public void OnAttached(Character character)
    {
        this.targetCharacter = character;

        if (luaTable != null)
        {
            // 1. Lua 측 OnInit 실행 (상시 버프 부여 등 태그 자체 초기화)
            var luaOnInit = luaTable.Get<Action<LuaTable, UnitTag, Character>>("OnInit");
            luaOnInit?.Invoke(luaTable, this, character);

            // 2. 캐릭터 이벤트 버스 자동 바인딩
            if (character != null && character.eventBus != null)
            {
                LuaEventBinder.BindCharacterEvents(luaTable, character.eventBus, activeProxies);
            }
        }
    }

    /// <summary>
    /// 캐릭터에서 태그가 해제되거나 캐릭터/컨트롤러가 정리될 때 호출됩니다.
    /// 캐릭터 이벤트 버스 구독을 완전히 해제하고 네이티브 Lua 리소스를 정리합니다.
    /// </summary>
    public void OnDetached()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        bool canInvokeLuaCallback = LuaManager.IsLuaEnvValid;
        bool canDisposeLuaNative = LuaManager.IsLuaEnvAlive;

        if (luaTable != null)
        {
            // 1. Lua 측 OnRemoved 실행 (일반 런타임 해제 시에만 호출)
            if (canInvokeLuaCallback)
            {
                var luaOnRemoved = luaTable.Get<Action<LuaTable, UnitTag>>("OnRemoved");
                luaOnRemoved?.Invoke(luaTable, this);
            }

            // 2. 캐릭터 이벤트 버스 구독 해제
            if (targetCharacter != null && targetCharacter.eventBus != null)
            {
                LuaEventBinder.UnbindCharacterEvents(targetCharacter.eventBus, activeProxies);
            }
        }

        // 3. 리소스 정리 (InterfaceBridge 프록시 및 LuaTable 네이티브 참조 해제)
        LuaEventBinder.DisposeProxies(activeProxies);
        if (luaTable != null)
        {
            if (canDisposeLuaNative)
            {
                luaTable.Dispose();
            }
            luaTable = null;
        }

        targetCharacter = null;
    }

    /// <summary>
    /// 유닛 태그의 화면 표시용 이름을 반환합니다. Lua에 구현되어 있지 않으면 tagName을 폴백으로 씁니다.
    /// </summary>
    public string GetDisplayName()
    {
        if (luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            var luaFunc = luaTable.Get<Func<LuaTable, string>>("GetDisplayName");
            string result = luaFunc?.Invoke(luaTable);
            if (!string.IsNullOrEmpty(result))
            {
                return result;
            }
        }
        return tagName;
    }

    /// <summary>
    /// 유닛 태그의 상세 설명을 반환합니다. Lua에 구현되어 있지 않으면 빈 값을 반환합니다.
    /// </summary>
    public string GetDescription()
    {
        if (luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            var luaFunc = luaTable.Get<Func<LuaTable, string>>("GetDescription");
            string result = luaFunc?.Invoke(luaTable);
            if (!string.IsNullOrEmpty(result))
            {
                return result;
            }
        }
        return string.Empty;
    }
}
