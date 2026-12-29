using System.Globalization;

/// <summary>
/// 내부 스태미나 회복 속도(초당)를 유저 노출용 "X초마다 1 회복" 표기로 변환하는 공용 UI 포매터입니다.
/// LocalizationManager 키("stamina.regenInterval.*")를 경유하여 다국어 및 모드 오버라이드를 지원합니다.
/// </summary>
public static class StaminaDisplayFormatter
{
    public const string RegenIntervalLabelKey = "stamina.regenInterval.label";
    public const string RegenIntervalFormatKey = "stamina.regenInterval.format";
    public const string RegenIntervalStoppedKey = "stamina.regenInterval.stopped";

    /// <summary>
    /// 초 단위 회복 주기를 최대 소수점 둘째 자리(불필요한 0 제거) 문자열로 포맷합니다.
    /// </summary>
    public static string FormatIntervalSecondsNumber(float intervalSeconds)
    {
        if (intervalSeconds <= 0f || float.IsNaN(intervalSeconds) || float.IsInfinity(intervalSeconds))
        {
            return string.Empty;
        }

        return intervalSeconds.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 회복 주기 라벨("회복 주기" / "Regen Interval")을 LocalizationManager 경유로 반환합니다.
    /// </summary>
    public static string FormatRegenIntervalLabel()
    {
        return LocalizationManager.GetOrDefault(RegenIntervalLabelKey, "회복 주기");
    }

    /// <summary>
    /// 초당 회복 속도(regenPerSecond)를 "X초마다 1 회복"(또는 정지) 문자열로 변환합니다.
    /// </summary>
    public static string FormatRegenIntervalText(float regenPerSecond)
    {
        float interval = Character.ComputeRegenIntervalSeconds(regenPerSecond);
        if (float.IsInfinity(interval) || float.IsNaN(interval))
        {
            return LocalizationManager.GetOrDefault(RegenIntervalStoppedKey, "정지");
        }

        string secondsText = FormatIntervalSecondsNumber(interval);
        string format = LocalizationManager.GetOrDefault(RegenIntervalFormatKey, "{0}초마다 1 회복");
        return string.Format(CultureInfo.InvariantCulture, format, secondsText);
    }
}
