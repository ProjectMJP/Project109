using System;
using UnityEngine;

/// <summary>
/// 타격감 접근성 3종 옵션(화면 흔들림 강도 0~100%, 플래시 감소, 카메라 모션 감소)과
/// WCAG 2.2 SC 2.3.1(초당 3회 이하 플래시, 최소 간격 0.34초) 기준 상수를 관리하는 L0 Core 설정 저장소입니다.
/// PlayerPrefs 영속화 및 변경 이벤트를 제공하며, 모든 계층(L2~L5)에서 역참조 없이 조회할 수 있습니다.
/// </summary>
public static class GameFeelAccessibilitySettings
{
    public const string PREF_SHAKE_STRENGTH = "Settings_ShakeStrength";
    public const string PREF_REDUCE_FLASHING = "Settings_ReduceFlashing";
    public const string PREF_REDUCE_CAMERA_MOTION = "Settings_ReduceCameraMotion";

    /// <summary>WCAG 2.2 SC 2.3.1(≤ 3Hz) 준수를 위한 고휘도 플래시 최소 간격(초)입니다.</summary>
    public const float MinFlashIntervalSeconds = 0.34f;

    public const float DefaultShakeStrength = 1f;
    public const bool DefaultReduceFlashing = false;
    public const bool DefaultReduceCameraMotion = false;

    private static float _shakeStrength = DefaultShakeStrength;
    private static bool _reduceFlashing = DefaultReduceFlashing;
    private static bool _reduceCameraMotion = DefaultReduceCameraMotion;
    private static bool _isInitialized = false;

    public static event Action<float> OnShakeStrengthChanged;
    public static event Action<bool> OnReduceFlashingChanged;
    public static event Action<bool> OnReduceCameraMotionChanged;
    public static event Action OnSettingsChanged;

    /// <summary>카메라 스크린 셰이크 강도 배율(0.0 ~ 1.0, UI 표시 0% ~ 100%).</summary>
    public static float ShakeStrength
    {
        get
        {
            EnsureLoaded();
            return _shakeStrength;
        }
    }

    /// <summary>플래시 감소 옵션(활성 시 고휘도 점멸 대신 저대비 지속 틴트로 대체).</summary>
    public static bool ReduceFlashing
    {
        get
        {
            EnsureLoaded();
            return _reduceFlashing;
        }
    }

    /// <summary>카메라 모션 감소 옵션(활성 시 자동 줌 펀치·연속 자동 추적·스무스 스윕 억제).</summary>
    public static bool ReduceCameraMotion
    {
        get
        {
            EnsureLoaded();
            return _reduceCameraMotion;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _shakeStrength = DefaultShakeStrength;
        _reduceFlashing = DefaultReduceFlashing;
        _reduceCameraMotion = DefaultReduceCameraMotion;
        _isInitialized = false;
        OnShakeStrengthChanged = null;
        OnReduceFlashingChanged = null;
        OnReduceCameraMotionChanged = null;
        OnSettingsChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void ReloadFromPrefs()
    {
        bool hadInit = _isInitialized;
        float prevShake = _shakeStrength;
        bool prevFlashing = _reduceFlashing;
        bool prevCameraMotion = _reduceCameraMotion;

        _shakeStrength = PlayerPrefs.HasKey(PREF_SHAKE_STRENGTH)
            ? Mathf.Clamp01(PlayerPrefs.GetFloat(PREF_SHAKE_STRENGTH, DefaultShakeStrength))
            : DefaultShakeStrength;
        _reduceFlashing = PlayerPrefs.GetInt(PREF_REDUCE_FLASHING, DefaultReduceFlashing ? 1 : 0) == 1;
        _reduceCameraMotion = PlayerPrefs.GetInt(PREF_REDUCE_CAMERA_MOTION, DefaultReduceCameraMotion ? 1 : 0) == 1;
        _isInitialized = true;

        if (!hadInit)
        {
            return;
        }

        bool anyChanged = false;
        if (!Mathf.Approximately(prevShake, _shakeStrength))
        {
            anyChanged = true;
            OnShakeStrengthChanged?.Invoke(_shakeStrength);
        }

        if (prevFlashing != _reduceFlashing)
        {
            anyChanged = true;
            OnReduceFlashingChanged?.Invoke(_reduceFlashing);
        }

        if (prevCameraMotion != _reduceCameraMotion)
        {
            anyChanged = true;
            OnReduceCameraMotionChanged?.Invoke(_reduceCameraMotion);
        }

        if (anyChanged)
        {
            OnSettingsChanged?.Invoke();
        }
    }

    public static void SetShakeStrength(float strength, bool savePrefs = true)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp01(strength);

        if (savePrefs)
        {
            PlayerPrefs.SetFloat(PREF_SHAKE_STRENGTH, clamped);
            PlayerPrefs.Save();
        }

        if (Mathf.Approximately(_shakeStrength, clamped))
        {
            return;
        }

        _shakeStrength = clamped;
        OnShakeStrengthChanged?.Invoke(_shakeStrength);
        OnSettingsChanged?.Invoke();
    }

    public static void SetReduceFlashing(bool enabled, bool savePrefs = true)
    {
        EnsureLoaded();

        if (savePrefs)
        {
            PlayerPrefs.SetInt(PREF_REDUCE_FLASHING, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        if (_reduceFlashing == enabled)
        {
            return;
        }

        _reduceFlashing = enabled;
        OnReduceFlashingChanged?.Invoke(_reduceFlashing);
        OnSettingsChanged?.Invoke();
    }

    public static void SetReduceCameraMotion(bool enabled, bool savePrefs = true)
    {
        EnsureLoaded();

        if (savePrefs)
        {
            PlayerPrefs.SetInt(PREF_REDUCE_CAMERA_MOTION, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        if (_reduceCameraMotion == enabled)
        {
            return;
        }

        _reduceCameraMotion = enabled;
        OnReduceCameraMotionChanged?.Invoke(_reduceCameraMotion);
        OnSettingsChanged?.Invoke();
    }

    /// <summary>
    /// 모든 접근성 옵션을 기본값(Shake 100%, ReduceFlashing OFF, ReduceCameraMotion OFF)으로 초기화합니다.
    /// 테스트 격리 시 savePrefs: false로 호출하여 로컬 PlayerPrefs 오염을 방지하세요.
    /// </summary>
    public static void ResetToDefaults(bool savePrefs = false)
    {
        SetShakeStrength(DefaultShakeStrength, savePrefs);
        SetReduceFlashing(DefaultReduceFlashing, savePrefs);
        SetReduceCameraMotion(DefaultReduceCameraMotion, savePrefs);
    }

    private static void EnsureLoaded()
    {
        if (!_isInitialized)
        {
            _shakeStrength = PlayerPrefs.HasKey(PREF_SHAKE_STRENGTH)
                ? Mathf.Clamp01(PlayerPrefs.GetFloat(PREF_SHAKE_STRENGTH, DefaultShakeStrength))
                : DefaultShakeStrength;
            _reduceFlashing = PlayerPrefs.GetInt(PREF_REDUCE_FLASHING, DefaultReduceFlashing ? 1 : 0) == 1;
            _reduceCameraMotion = PlayerPrefs.GetInt(PREF_REDUCE_CAMERA_MOTION, DefaultReduceCameraMotion ? 1 : 0) == 1;
            _isInitialized = true;
        }
    }
}
