using System;
using System.Collections.Generic;
using EventStructs;
using XLua;

public enum EffectType
{
    Buff,
    Debuff
}

public class Effect : IDescribable, ILuaOwnedResource
{
    // Lua 스크립트에서 접근할 수 있도록 getter를 public으로 개방
    public Character caster { get; protected set; }
    public Character target { get; protected set; }
    
    public const float tickInterval = 1f;
    public float elapsedSinceLastTick;
    public int currentStack;
    public float duration;
    public float currentDuration;

    public EffectData Data { get; private set; }
    private LuaTable luaTable;
    private List<object> activeProxies = new List<object>();
    private bool _isDisposed = false;

    // 데이터 기반(모딩) 이펙트용 단일 생성자
    public Effect(EffectData data, LuaTable luaLogic)
    {
        this.Data = data;
        this.luaTable = luaLogic;

        if (this.luaTable != null)
        {
            LuaManager.RegisterResource(this);
        }

        // 추가적인 Lua 자체 초기화 호출
        var luaOnInit = luaTable?.Get<Action<LuaTable, Effect>>("OnInit");
        luaOnInit?.Invoke(luaTable, this);
    }

    public void OnAdded(Character caster, Character target, int stack, float duration)
    {
        this.caster = caster;
        this.target = target;
        this.currentStack = stack;
        this.duration = duration;
        this.currentDuration = duration;

        if (luaTable != null)
        {
            // 1. Lua 측 OnAdded 실행 (Lua에서 초기값 덮어쓰기 가능)
            var luaOnAdded = luaTable.Get<Action<LuaTable, Effect, Character, Character, int, float>>("OnAdded");
            luaOnAdded?.Invoke(luaTable, this, caster, target, stack, duration);

            // 2. 캐릭터 이벤트 버스 자동 바인딩 (상태이상 기본 우선순위 티어: StatusEffect)
            if (target != null && target.eventBus != null)
            {
                LuaEventBinder.BindCharacterEvents(luaTable, target.eventBus, activeProxies, EventPriority.StatusEffect);
            }
        }
    }

    public void OnStacked(int stack, float duration, EffectFlag flags = EffectFlag.Normal)
    {
        float previousDuration = this.currentDuration;
        float previousMaxDuration = this.duration;
        float preservedTickElapsed = this.elapsedSinceLastTick;

        var luaOnStacked = luaTable?.Get<Action<LuaTable, Effect, int, float>>("OnStacked");
        if (luaOnStacked != null)
        {
            // Lua에서 스택 및 커스텀 재적용 로직 실행
            luaOnStacked.Invoke(luaTable, this, stack, duration);
        }
        else
        {
            // Lua에 정의되지 않은 경우 기본 동작 (스택 증가, 지속시간 갱신)
            int maxStack = Data != null ? Data.maxStack : int.MaxValue;
            currentStack = Math.Min(currentStack + stack, maxStack);
            this.currentDuration = duration;
        }

        // Time 상태이상 재부여 공통 규칙:
        // 1) elapsedSinceLastTick(틱 타이머)은 무조건 보존
        // 2) 지속시간은 기본 Max 갱신, EffectFlag.AddDuration 시 합산 (단, Stun은 항상 Max 고정)
        if (Data == null || Data.clockType == EffectClockType.Time)
        {
            this.elapsedSinceLastTick = preservedTickElapsed;

            bool isStun = Data != null && Data.effectName == "Stun";
            float normalizedIncoming = this.currentDuration;
            if (!isStun && flags.HasFlag(EffectFlag.AddDuration))
            {
                float addedDuration = (duration > 0f && duration < 999f) ? duration : normalizedIncoming;
                this.currentDuration = previousDuration + addedDuration;
                this.duration = Math.Max(previousMaxDuration, this.currentDuration);
            }
            else
            {
                this.currentDuration = Math.Max(previousDuration, normalizedIncoming);
                this.duration = Math.Max(previousMaxDuration, this.currentDuration);
            }
        }
    }

    public void OnTick() 
    { 
        var luaOnTick = luaTable?.Get<Action<LuaTable, Effect>>("OnTick");
        luaOnTick?.Invoke(luaTable, this);
    }

    /// <summary>
    /// 이동 중 타일 1칸 스텝 진입 시 기존 보유 상태이상(예: Bleeding)의 스텝 정산 콜백을 실행합니다.
    /// </summary>
    public void OnMoveStep()
    {
        var luaOnMoveStep = luaTable?.Get<Action<LuaTable, Effect>>("OnMoveStep");
        luaOnMoveStep?.Invoke(luaTable, this);
    }

    public void OnTimeOut()
    {
        var luaOnTimeOut = luaTable?.Get<Action<LuaTable, Effect>>("OnTimeOut");
        if (luaOnTimeOut != null)
        {
            // 타임아웃 처리를 Lua에 완전 위임
            luaOnTimeOut.Invoke(luaTable, this);
        }
        else
        {
            // 데이터 기반 만료 유형 분기: ExpireAll(일괄 만료) vs StackDecay(스택 1 감쇠 후 재충전)
            if (Data != null && Data.expirationType == EffectExpirationType.ExpireAll)
            {
                currentStack = 0;
                currentDuration = 0f;
            }
            else
            {
                currentStack--;
                if (currentStack > 0)
                {
                    currentDuration = duration;
                }
            }
        }
    }

    /// <summary>
    /// 게임플레이 OnRemoved Lua 콜백을 실행하지 않고 이벤트 바인딩과 네이티브 LuaTable 참조만 즉시 해제합니다.
    /// (적용 취소·스택 병합 폐기·애플리케이션 종료 정리에 사용)
    /// </summary>
    public void ReleaseLuaResources()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        if (target != null && target.eventBus != null)
        {
            LuaEventBinder.UnbindCharacterEvents(target.eventBus, activeProxies);
        }

        LuaEventBinder.DisposeProxies(activeProxies);
        if (luaTable != null)
        {
            if (LuaManager.IsLuaEnvAlive)
            {
                luaTable.Dispose();
            }
            luaTable = null;
        }

        caster = null;
        target = null;
    }

    public void OnRemoved()
    {
        if (_isDisposed) return;

        // 1. Lua 측 OnRemoved 실행 (일반 런타임 제거 시에만 실행)
        if (luaTable != null && LuaManager.IsLuaEnvValid)
        {
            var luaOnRemoved = luaTable.Get<Action<LuaTable, Effect>>("OnRemoved");
            luaOnRemoved?.Invoke(luaTable, this);
        }

        // 2. 이벤트 버스 구독 해제 및 네이티브 LuaTable/프록시 정리
        ReleaseLuaResources();
    }

    /// <summary>
    /// YAML description 템플릿을 Lua에 넘겨 토큰 치환을 위임합니다.
    /// Lua에 GetDescription이 없으면 템플릿 원문을 반환합니다.
    /// </summary>
    public string GetDescription()
    {
        string template = Data?.description ?? string.Empty;

        if (luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            var luaFunc = luaTable.Get<Func<LuaTable, Effect, string, string>>("GetDescription");
            if (luaFunc != null)
                return luaFunc(luaTable, this, template);
        }

        // Lua GetDescription이 없으면 템플릿 그대로 반환
        // (동적 값이 없는 단순 효과는 YAML에 토큰 없이 작성하면 됨)
        return template;
    }
}
