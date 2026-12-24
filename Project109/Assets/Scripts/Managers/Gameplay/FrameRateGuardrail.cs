using System;
using UnityEngine;

/// <summary>
/// 플랫폼별 기본 VSync / Application.targetFrameRate 정책과
/// 에디터·Development Build 전용 프로파일링 언캡(Uncapped) 진단 모드를 단일 관리하는 가드레일입니다.
/// </summary>
public static class FrameRateGuardrail
{
    public const int DefaultPcVSyncCount = 1;
    public const int DefaultPcTargetFrameRate = -1;
    public const int DefaultMobileVSyncCount = 0;
    public const int DefaultMobileTargetFrameRate = 60;
    public const string UncapCommandLineArg = "-p109-uncap-fps";

    private static bool _isProfilingUncapped;

    /// <summary>프로파일링 전용 프레임 상한 해제(Uncapped) 진단 모드 활성 여부.</summary>
    public static bool IsProfilingUncapped => _isProfilingUncapped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _isProfilingUncapped = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ApplyDefaultPolicyOnBoot()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (HasCommandLineFlag(UncapCommandLineArg))
        {
            _isProfilingUncapped = true;
        }
#endif
        ApplyPolicy(Application.isMobilePlatform);
    }

    /// <summary>
    /// 프로파일링 전용 언캡 진단 플래그를 전환합니다. (Release 플레이어에서는 무시)
    /// </summary>
    public static void SetProfilingUncapped(bool uncapped, bool applyImmediately = true)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        _isProfilingUncapped = uncapped;
#else
        _isProfilingUncapped = false;
#endif
        if (applyImmediately)
        {
            ApplyPolicy(Application.isMobilePlatform);
        }
    }

    /// <summary>
    /// 지정한 플랫폼 구분(PC / Mobile)에 따라 VSync 및 targetFrameRate 정책을 적용합니다.
    /// </summary>
    public static void ApplyPolicy(bool isMobilePlatform)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (_isProfilingUncapped)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            return;
        }
#endif
        if (isMobilePlatform)
        {
            QualitySettings.vSyncCount = DefaultMobileVSyncCount;
            Application.targetFrameRate = DefaultMobileTargetFrameRate;
        }
        else
        {
            QualitySettings.vSyncCount = DefaultPcVSyncCount;
            Application.targetFrameRate = DefaultPcTargetFrameRate;
        }
    }

    private static bool HasCommandLineFlag(string flag)
    {
        if (string.IsNullOrEmpty(flag))
        {
            return false;
        }

        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
