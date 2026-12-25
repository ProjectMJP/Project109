using System;
using System.Collections.Generic;
using EventStructs;

public class EffectManager : IDisposable
{
    public event Action<Effect> OnEffectAdded;
    public event Action<Effect> OnEffectStacked;
    public event Action<Effect> OnEffectRemoved;
    public event Action<Effect> OnEffectDurationChanged;

    private readonly List<Effect> effects = new();
    private readonly Character target;

    public IReadOnlyList<Effect> GetEffects() => effects;

    /// <summary>
    /// 지정한 effectName을 가진 활성 효과가 있는지 무할당으로 검사합니다.
    /// </summary>
    public bool HasEffect(string effectName)
    {
        return GetEffect(effectName) != null;
    }

    /// <summary>
    /// 지정한 effectName을 가진 첫 번째 활성 효과를 무할당으로 반환합니다.
    /// </summary>
    public Effect GetEffect(string effectName)
    {
        if (string.IsNullOrEmpty(effectName)) return null;
        for (int i = 0; i < effects.Count; i++)
        {
            Effect effect = effects[i];
            if (effect != null && effect.Data != null && effect.Data.effectName == effectName)
            {
                return effect;
            }
        }
        return null;
    }

    /// <summary>
    /// 지정한 effectName을 가진 활성 효과 중 가장 긴 잔여 지속시간(초)을 무할당으로 반환합니다.
    /// 해당 효과가 없으면 0f를 반환합니다.
    /// </summary>
    public float GetMaxRemainingDuration(string effectName)
    {
        if (string.IsNullOrEmpty(effectName)) return 0f;
        float maxDuration = 0f;
        for (int i = 0; i < effects.Count; i++)
        {
            Effect effect = effects[i];
            if (effect != null && effect.Data != null && effect.Data.effectName == effectName)
            {
                if (effect.currentDuration > maxDuration)
                {
                    maxDuration = effect.currentDuration;
                }
            }
        }
        return maxDuration;
    }

    public EffectManager(Character character)
    {
        target = character;
    }

    public void AddEffect(Character caster, Effect effect, int stack = 1, float duration = 0f, EffectFlag flags = EffectFlag.Normal)
    {
        Effect existing = null;

        // 독립적인 버프(isIndependent)가 아닐 때만 기존 동일 이름의 버프를 찾아서 스택을 쌓음 (클로저 할당 방지)
        if (effect.Data != null && !effect.Data.isIndependent)
        {
            existing = GetEffect(effect.Data.effectName);
        }

        if (existing != null)
        {
            existing.OnStacked(stack, duration, flags);
            if (!ReferenceEquals(existing, effect))
            {
                // 스택 병합으로 채택되지 않은 임시 Effect의 LuaTable 누수 방지
                effect.ReleaseLuaResources();
            }
            OnEffectStacked?.Invoke(existing);
        }
        else
        {
            effects.Add(effect);
            effect.OnAdded(caster, target, stack, duration);
            OnEffectAdded?.Invoke(effect);
        }
    }

    public void RemoveEffect(Effect effect)
    {
        if (effects.Remove(effect))
        {
            effect.OnRemoved();
            OnEffectRemoved?.Invoke(effect);
        }
    }

    /// <summary>
    /// 전투 종료 시 남아있는 버프/디버프 이펙트들을 모두 제거합니다.
    /// </summary>
    public void ClearAllEffects(bool clearPermanent = true)
    {
        for (int i = effects.Count - 1; i >= 0; i--)
        {
            Effect effect = effects[i];
            if (effect != null)
            {
                if (!clearPermanent && effect.Data != null && effect.Data.isPermanent)
                    continue;

                effects.RemoveAt(i);
                effect.OnRemoved();
                OnEffectRemoved?.Invoke(effect);
            }
        }
    }

    public void Tick(float deltaTime)
    {
        if (deltaTime <= 0f) return;

        for (int i = effects.Count - 1; i >= 0; i--)
        {
            if (i >= effects.Count) continue;
            Effect current = effects[i];
            if (current == null) continue;
            if (current.Data != null && (current.Data.isPermanent || current.Data.clockType != EffectClockType.Time)) continue;

            float decaySpeed = target != null ? target.GetEffectDecaySpeedMultiplier(current.Data?.effectName) : 1f;
            float effectiveDt = deltaTime * decaySpeed;

            current.elapsedSinceLastTick += effectiveDt;
            if (current.elapsedSinceLastTick >= Effect.tickInterval)
            {
                current.OnTick();
                current.elapsedSinceLastTick -= Effect.tickInterval;
            }

            // OnTick 실행 중 대상이 사망했거나 이펙트 컬렉션이 초기화/수정된 경우 안전 탈출 및 인덱스 재동기화
            if (target != null && target.isDead) break;
            int currentIndex = effects.IndexOf(current);
            if (currentIndex < 0) continue;
            i = currentIndex;

            float previousDuration = current.currentDuration;
            current.currentDuration -= effectiveDt;
            if (current.currentDuration <= 0f)
            {
                current.OnTimeOut();
                int postTimeoutIndex = effects.IndexOf(current);
                if (postTimeoutIndex >= 0)
                {
                    i = postTimeoutIndex;
                    if (current.currentStack <= 0)
                    {
                        effects.RemoveAt(postTimeoutIndex);
                        current.OnRemoved();
                        OnEffectRemoved?.Invoke(current);
                    }
                    else
                    {
                        // 시간 경과로 스택만 감소하고 유지되는 경우 UI 배지 즉시 갱신
                        OnEffectStacked?.Invoke(current);
                    }
                }
            }
            else if (current.currentDuration != previousDuration)
            {
                OnEffectDurationChanged?.Invoke(current);
            }
        }
    }

    /// <summary>
    /// Lua 턴/시간/이벤트 훅에서 스택이나 지속시간을 직접 변경한 뒤 UI 갱신을 알립니다.
    /// </summary>
    public void NotifyEffectUpdated(Effect effect)
    {
        if (effect != null)
        {
            OnEffectStacked?.Invoke(effect);
        }
    }

    public void Dispose()
    {
        OnEffectAdded = null;
        OnEffectStacked = null;
        OnEffectRemoved = null;
        OnEffectDurationChanged = null;
        ClearAllEffects(true);
    }
}
