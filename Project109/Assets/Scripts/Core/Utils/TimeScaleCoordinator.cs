using System;
using UnityEngine;

/// <summary>
/// 프로젝트 전체의 Time.timeScale 쓰기 권한을 단독 소유하는 L0 Core 코디네이터입니다.
/// 일시정지(Pause)·히트스톱(HitStop)·슬로우모션(SlowMotion) 채널을 독립 합성하여,
/// 히트스톱 도중 일시정지 진입 후 씬 전환/런 포기 시 0.05f로 영구 고착되는 문제를 원천 차단합니다.
/// </summary>
public static class TimeScaleCoordinator
{
    private static bool _isPaused;
    private static bool _isHitStopActive;
    private static float _hitStopScale = 1f;
    private static bool _isSlowMotionActive;
    private static float _slowMotionScale = 1f;
    private static float _baseTimeScale = 1f;
    private static float _lastAppliedScale = 1f;

    public static bool IsPaused => _isPaused;
    public static bool IsHitStopActive => _isHitStopActive;
    public static bool IsSlowMotionActive => _isSlowMotionActive;
    public static bool HasActiveTimeEffect => _isHitStopActive || _isSlowMotionActive;
    public static float BaseTimeScale => _baseTimeScale;
    public static float LastAppliedScale => _lastAppliedScale;

    /// <summary>
    /// 코디네이터 Pause 채널 활성 여부 또는 외부 테스트가 직접 설정한 Time.timeScale <= 0 상태를 반환합니다.
    /// </summary>
    public static bool IsEffectivelyPaused => _isPaused || Time.timeScale <= 0f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        ResetAll();
    }

    /// <summary>
    /// 일시정지(0f) 채널을 설정합니다.
    /// 히트스톱·슬로우모션 활성 중 진입해도 기본 배율(_baseTimeScale)을 0.05f 등으로 오염시키지 않습니다.
    /// </summary>
    public static void SetPaused(bool paused)
    {
        if (paused)
        {
            if (!_isPaused && !HasActiveTimeEffect)
            {
                // 외부(또는 EditMode 테스트)가 Time.timeScale을 직접 양수 배율(예: 1.5f)로 지정한 경우에만 기본 배율로 보존
                float current = Time.timeScale;
                if (current > 0f && !Mathf.Approximately(current, _lastAppliedScale))
                {
                    _baseTimeScale = current;
                }
            }
            _isPaused = true;
        }
        else
        {
            _isPaused = false;
        }

        ApplyEffectiveScale();
    }

    /// <summary>
    /// 기본 타임스케일 배율(일반적으로 1f)을 명시적으로 설정합니다.
    /// </summary>
    public static void SetBaseTimeScale(float scale)
    {
        _baseTimeScale = scale > 0f ? scale : 1f;
        ApplyEffectiveScale();
    }

    /// <summary>
    /// 히트스톱 감속 채널을 설정합니다. 일시정지 중에는 내부 상태만 기록하지 않고 Time.timeScale을 0으로 유지합니다.
    /// </summary>
    public static void SetHitStop(float scale)
    {
        CaptureExternalBaseIfIdle();
        _isHitStopActive = true;
        _hitStopScale = Mathf.Clamp(scale, 0.01f, 1f);
        ApplyEffectiveScale();
    }

    /// <summary>
    /// 히트스톱 채널을 해제합니다.
    /// </summary>
    public static void ClearHitStop()
    {
        if (!_isHitStopActive)
        {
            return;
        }

        _isHitStopActive = false;
        _hitStopScale = 1f;
        ApplyEffectiveScale();
    }

    /// <summary>
    /// 슬로우모션 감속 채널을 설정합니다.
    /// </summary>
    public static void SetSlowMotion(float scale)
    {
        CaptureExternalBaseIfIdle();
        _isSlowMotionActive = true;
        _slowMotionScale = Mathf.Clamp(scale, 0.01f, 1f);
        ApplyEffectiveScale();
    }

    /// <summary>
    /// 슬로우모션 채널을 해제합니다.
    /// </summary>
    public static void ClearSlowMotion()
    {
        if (!_isSlowMotionActive)
        {
            return;
        }

        _isSlowMotionActive = false;
        _slowMotionScale = 1f;
        ApplyEffectiveScale();
    }

    /// <summary>
    /// 외부(레거시 테스트 등)에서 Time.timeScale을 직접 0 이하로 내린 경우,
    /// 외부 0f 값을 덮어쓰지 않고 내부 감속 효과 채널만 안전하게 양보/해제합니다.
    /// </summary>
    public static void YieldEffectsToExternalPause()
    {
        _isHitStopActive = false;
        _hitStopScale = 1f;
        _isSlowMotionActive = false;
        _slowMotionScale = 1f;
        _lastAppliedScale = Time.timeScale;
    }

    /// <summary>
    /// 씬 전환·런 포기·테스트 정리 시 모든 채널을 초기화하고 Time.timeScale을 1f로 강제 복원합니다.
    /// </summary>
    public static void ResetAll()
    {
        _isPaused = false;
        _isHitStopActive = false;
        _hitStopScale = 1f;
        _isSlowMotionActive = false;
        _slowMotionScale = 1f;
        _baseTimeScale = 1f;
        _lastAppliedScale = 1f;
        Time.timeScale = 1f;
    }

    /// <summary>
    /// 현재 합성된 유효 타임스케일을 계산하여 Time.timeScale에 재적용합니다.
    /// </summary>
    public static float ComputeEffectiveScale()
    {
        if (_isPaused)
        {
            return 0f;
        }

        float result = _baseTimeScale > 0f ? _baseTimeScale : 1f;
        if (_isHitStopActive)
        {
            result = Mathf.Min(result, _hitStopScale);
        }
        if (_isSlowMotionActive)
        {
            result = Mathf.Min(result, _slowMotionScale);
        }
        return result;
    }

    private static void CaptureExternalBaseIfIdle()
    {
        if (_isPaused || HasActiveTimeEffect)
        {
            return;
        }

        float current = Time.timeScale;
        if (current > 0f && !Mathf.Approximately(current, _lastAppliedScale))
        {
            _baseTimeScale = current;
        }
    }

    private static void ApplyEffectiveScale()
    {
        float effective = ComputeEffectiveScale();
        _lastAppliedScale = effective;
        Time.timeScale = effective;
    }
}
