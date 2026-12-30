using System;
using System.Collections.Generic;
using UnityEngine;

public enum StatModifierOp
{
    Flat = 0,
    Percent = 1,
}

public enum StatModifierLifetime
{
    Permanent = 0,
    DurationSeconds = 1,
    UntilTurnEnd = 2,
    UntilNextTurnStart = 3,
}

/// <summary>
/// 캐릭터 스탯에 적용되는 수명형 보정치(Modifier) 데이터입니다.
/// 대상 스탯은 StatTargetRegistry의 정수 ID(targetStatId)로 저장하여 전투 핫패스의 GC 할당을 차단하고,
/// 시간 제한 버프/디버프와 1턴성 유물 효과가 만료 시점을 스스로 보유하여
/// 타임라인 예측기가 부작용 없이 미래 구간의 스탯을 계산할 수 있습니다.
/// </summary>
[Serializable]
public struct StatModifier
{
    public string sourceId;
    public int targetStatId;
    public StatModifierOp op;
    public float value;
    public StatModifierLifetime lifetime;
    public float remainingDuration;
    public bool isBattleScoped;

    public StatModifier(
        string sourceId,
        int targetStatId,
        StatModifierOp op,
        float value,
        StatModifierLifetime lifetime = StatModifierLifetime.Permanent,
        float duration = 0f,
        bool isBattleScoped = true)
    {
        this.sourceId = sourceId ?? string.Empty;
        this.targetStatId = targetStatId;
        this.op = op;
        this.value = value;
        this.lifetime = lifetime;
        this.remainingDuration = (lifetime == StatModifierLifetime.DurationSeconds) ? Mathf.Max(0f, duration) : 0f;
        this.isBattleScoped = isBattleScoped;
    }

    public bool IsActiveAtFutureTime(float futureTime, bool excludeUntilTurnEnd)
    {
        switch (lifetime)
        {
            case StatModifierLifetime.Permanent:
            case StatModifierLifetime.UntilNextTurnStart:
                return true;
            case StatModifierLifetime.UntilTurnEnd:
                return !excludeUntilTurnEnd;
            case StatModifierLifetime.DurationSeconds:
                return remainingDuration > futureTime + 0.0001f;
            default:
                return true;
        }
    }
}

/// <summary>
/// 스탯 모디파이어 평가 및 시간 기반 ATB 도달 시간 구간 적분 유틸리티입니다.
/// 실제 BattleTick과 TimelinePredictor가 동일한 계산 공식을 사용하도록 단일화합니다.
/// </summary>
public static class StatModifierEvaluator
{
    private const float TimeEpsilon = 0.0001f;

    public static float EvaluateStat(
        float baseValue,
        int targetStatId,
        IReadOnlyList<StatModifier> modifiers,
        float atFutureTime = -1f,
        bool excludeUntilTurnEnd = false,
        float extraFlat = 0f,
        float extraPercent = 0f,
        float minClamp = 0f,
        float maxClamp = float.PositiveInfinity)
    {
        double flatSum = extraFlat;
        double percentSum = extraPercent;

        if (modifiers != null)
        {
            bool filterFuture = atFutureTime >= 0f;
            for (int i = 0; i < modifiers.Count; i++)
            {
                StatModifier mod = modifiers[i];
                if (mod.targetStatId != targetStatId) continue;
                if (filterFuture && !mod.IsActiveAtFutureTime(atFutureTime, excludeUntilTurnEnd)) continue;

                if (mod.op == StatModifierOp.Flat)
                    flatSum += mod.value;
                else
                    percentSum += mod.value;
            }
        }

        double evaluated = ((double)baseValue + flatSum) * Math.Max(0.0, 1.0 + percentSum);
        double clamped = Math.Max((double)minClamp, evaluated);
        if (!float.IsPositiveInfinity(maxClamp))
        {
            clamped = Math.Min((double)maxClamp, clamped);
        }
        return (float)clamped;
    }

    /// <summary>
    /// 시간 제한 버프/디버프 및 기절(Stun) 충전 정지 구간의 만료 시점을 경계로 구간을 나누어 다음 턴 도달 예상 시간(초)을 계산합니다.
    /// 호출자가 전달한 breakpointBuffer를 재사용하여 GC 할당을 방지합니다.
    /// </summary>
    public static float CalculateTimeUntilTurn(
        CharacterStat baseStat,
        IReadOnlyList<StatModifier> modifiers,
        float currentStamina,
        float currentOverflow,
        bool excludeUntilTurnEnd,
        List<float> breakpointBuffer,
        out float effectiveOverflow,
        out float arrivalMaxStamina,
        float previewRegenFlat = 0f,
        float previewRegenPercent = 0f,
        float previewRegenDuration = 0f,
        float stunFreezeDuration = 0f,
        float previewMaxStaminaFlat = 0f,
        float previewMaxStaminaPercent = 0f,
        float previewMaxStaminaDuration = 0f)
    {
        if (baseStat == null || breakpointBuffer == null)
        {
            effectiveOverflow = 0f;
            arrivalMaxStamina = Character.MinMaxStamina;
            return float.PositiveInfinity;
        }

        float freezeDuration = Mathf.Max(0f, stunFreezeDuration);
        bool hasTimedPreviewMax = previewMaxStaminaDuration > TimeEpsilon &&
            (Mathf.Abs(previewMaxStaminaFlat) > TimeEpsilon || Mathf.Abs(previewMaxStaminaPercent) > TimeEpsilon);
        bool hasUntimedPreviewMax = !hasTimedPreviewMax && previewMaxStaminaDuration <= 0f &&
            (Mathf.Abs(previewMaxStaminaFlat) > TimeEpsilon || Mathf.Abs(previewMaxStaminaPercent) > TimeEpsilon);

        // 1. t = 0 기준 즉시 턴 획득 여부 점검 (기절 중이면 즉시 턴 획득 불가)
        bool applyPreviewMaxAtZero = hasUntimedPreviewMax || (hasTimedPreviewMax && previewMaxStaminaDuration > TimeEpsilon);
        double maxAtZero = Math.Round((double)EvaluateStat(
            baseStat.maxStamina,
            StatTargetRegistry.MaxStaminaId,
            modifiers,
            atFutureTime: 0f,
            excludeUntilTurnEnd: excludeUntilTurnEnd,
            extraFlat: applyPreviewMaxAtZero ? previewMaxStaminaFlat : 0f,
            extraPercent: applyPreviewMaxAtZero ? previewMaxStaminaPercent : 0f,
            minClamp: Character.MinMaxStamina));

        if (freezeDuration <= TimeEpsilon && (double)currentStamina + 1e-5 >= maxAtZero)
        {
            effectiveOverflow = currentOverflow + (float)Math.Max(0.0, (double)currentStamina - maxAtZero);
            arrivalMaxStamina = (float)maxAtZero;
            return 0f;
        }

        // 2. 시간 제한 모디파이어(MaxStamina, StaminaRegen), 기절 해제 시점 및 프리뷰 버프 만료 경계 수집
        breakpointBuffer.Clear();
        if (freezeDuration > TimeEpsilon)
        {
            AddUniqueBreakpoint(breakpointBuffer, freezeDuration);
        }

        if (modifiers != null)
        {
            for (int i = 0; i < modifiers.Count; i++)
            {
                StatModifier mod = modifiers[i];
                if (mod.lifetime != StatModifierLifetime.DurationSeconds) continue;
                if (mod.targetStatId != StatTargetRegistry.MaxStaminaId && mod.targetStatId != StatTargetRegistry.StaminaRegenId) continue;
                if (mod.remainingDuration > TimeEpsilon)
                {
                    AddUniqueBreakpoint(breakpointBuffer, mod.remainingDuration);
                }
            }
        }

        bool hasTimedPreviewRegen = previewRegenDuration > TimeEpsilon &&
            (Mathf.Abs(previewRegenFlat) > TimeEpsilon || Mathf.Abs(previewRegenPercent) > TimeEpsilon);
        bool hasUntimedPreviewRegen = !hasTimedPreviewRegen && previewRegenDuration <= 0f &&
            (Mathf.Abs(previewRegenFlat) > TimeEpsilon || Mathf.Abs(previewRegenPercent) > TimeEpsilon);

        if (hasTimedPreviewRegen)
        {
            AddUniqueBreakpoint(breakpointBuffer, previewRegenDuration);
        }

        if (hasTimedPreviewMax)
        {
            AddUniqueBreakpoint(breakpointBuffer, previewMaxStaminaDuration);
        }

        SortBreakpoints(breakpointBuffer);

        // 3. 각 시간 구간 [tStart, tEnd]에서 선형 충전 적분 (기절 구간 [0, freezeDuration)은 충전 정지)
        double tStart = 0.0;
        double staminaAcc = currentStamina;
        int bpCount = breakpointBuffer.Count;

        for (int idx = 0; idx <= bpCount; idx++)
        {
            double tEnd = (idx < bpCount) ? breakpointBuffer[idx] : double.PositiveInfinity;

            // 기절 정지 구간: 스태미나 충전 및 턴 획득 없이 시간 경계만 진행 (수명형 모디파이어 시간은 정상 경과)
            if (tStart < (double)freezeDuration - TimeEpsilon)
            {
                tStart = tEnd;
                continue;
            }

            bool applyPreviewMax = hasUntimedPreviewMax || (hasTimedPreviewMax && (double)previewMaxStaminaDuration > tStart + TimeEpsilon);
            double maxInInterval = Math.Round((double)EvaluateStat(
                baseStat.maxStamina,
                StatTargetRegistry.MaxStaminaId,
                modifiers,
                atFutureTime: (float)tStart,
                excludeUntilTurnEnd: excludeUntilTurnEnd,
                extraFlat: applyPreviewMax ? previewMaxStaminaFlat : 0f,
                extraPercent: applyPreviewMax ? previewMaxStaminaPercent : 0f,
                minClamp: Character.MinMaxStamina));

            if (staminaAcc + 1e-5 >= maxInInterval)
            {
                effectiveOverflow = currentOverflow + (float)Math.Max(0.0, staminaAcc - maxInInterval);
                arrivalMaxStamina = (float)maxInInterval;
                return (float)tStart;
            }

            bool applyPreview = hasUntimedPreviewRegen || (hasTimedPreviewRegen && (double)previewRegenDuration > tStart + TimeEpsilon);
            double regenInInterval = EvaluateStat(
                baseStat.staminaRegenPerSecond,
                StatTargetRegistry.StaminaRegenId,
                modifiers,
                atFutureTime: (float)tStart,
                excludeUntilTurnEnd: excludeUntilTurnEnd,
                extraFlat: applyPreview ? previewRegenFlat : 0f,
                extraPercent: applyPreview ? previewRegenPercent : 0f,
                minClamp: Character.MinStaminaRegenPerSecond);

            double needed = maxInInterval - staminaAcc;
            if (regenInInterval > TimeEpsilon)
            {
                double dtNeeded = needed / regenInInterval;
                double dtInterval = double.IsPositiveInfinity(tEnd) ? double.PositiveInfinity : (tEnd - tStart);

                if (dtNeeded <= dtInterval + TimeEpsilon)
                {
                    effectiveOverflow = 0f;
                    arrivalMaxStamina = (float)maxInInterval;
                    return (float)(tStart + dtNeeded);
                }

                staminaAcc += regenInInterval * dtInterval;
            }

            tStart = tEnd;
        }

        effectiveOverflow = 0f;
        arrivalMaxStamina = Mathf.Round(EvaluateStat(
            baseStat.maxStamina,
            StatTargetRegistry.MaxStaminaId,
            modifiers,
            atFutureTime: (float)tStart,
            excludeUntilTurnEnd: excludeUntilTurnEnd,
            minClamp: Character.MinMaxStamina));
        return float.PositiveInfinity;
    }

    private static void AddUniqueBreakpoint(List<float> buffer, float value)
    {
        for (int i = 0; i < buffer.Count; i++)
        {
            if (Mathf.Abs(buffer[i] - value) <= TimeEpsilon)
                return;
        }
        buffer.Add(value);
    }

    private static void SortBreakpoints(List<float> buffer)
    {
        for (int i = 1; i < buffer.Count; i++)
        {
            float key = buffer[i];
            int j = i - 1;
            while (j >= 0 && buffer[j] > key)
            {
                buffer[j + 1] = buffer[j];
                j--;
            }
            buffer[j + 1] = key;
        }
    }
}
