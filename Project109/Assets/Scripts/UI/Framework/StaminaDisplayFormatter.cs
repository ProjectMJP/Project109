using System.Globalization;

/// <summary>
/// 내부 스태미나 회복 속도(초당)를 유저 노출용 "초당 n 회복" 표기로 변환하는 공용 UI 포매터입니다.
/// LocalizationManager 키("stamina.regenRate.*")를 경유하여 다국어 및 모드 오버라이드를 지원합니다.
/// </summary>
public static class StaminaDisplayFormatter
{
    public const string RegenRateLabelKey = "stamina.regenRate.label";
    public const string RegenRateFormatKey = "stamina.regenRate.format";
    public const string RegenRateCompactFormatKey = "stamina.regenRate.compactFormat";
    public const string RegenRateStoppedKey = "stamina.regenRate.stopped";

    /// <summary>
    /// 초당 회복 속도를 최대 소수점 둘째 자리(불필요한 0 제거) 문자열로 포맷합니다.
    /// </summary>
    public static string FormatRegenRateNumber(float regenPerSecond)
    {
        if (regenPerSecond <= Character.StaminaBoundaryEpsilon || float.IsNaN(regenPerSecond) || float.IsInfinity(regenPerSecond))
        {
            return string.Empty;
        }

        return regenPerSecond.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 회복 속도 라벨("회복 속도" / "Regen Rate")을 LocalizationManager 경유로 반환합니다.
    /// </summary>
    public static string FormatRegenRateLabel()
    {
        return LocalizationManager.GetOrDefault(RegenRateLabelKey, "회복 속도");
    }

    /// <summary>
    /// 초당 회복 속도(regenPerSecond)를 "초당 n 회복"(또는 정지) 문자열로 변환합니다.
    /// </summary>
    public static string FormatRegenRateText(float regenPerSecond)
    {
        string rateText = FormatRegenRateNumber(regenPerSecond);
        if (string.IsNullOrEmpty(rateText))
        {
            return LocalizationManager.GetOrDefault(RegenRateStoppedKey, "정지");
        }

        string format = LocalizationManager.GetOrDefault(RegenRateFormatKey, "초당 {0} 회복");
        return string.Format(CultureInfo.InvariantCulture, format, rateText);
    }

    /// <summary>
    /// 초당 회복 속도(regenPerSecond)를 스태미나 바 우측 배지용 컴팩트 표기("+2.5/s", 정지 시 "정지")로 변환합니다.
    /// </summary>
    public static string FormatCompactRegenRateText(float regenPerSecond)
    {
        string rateText = FormatRegenRateNumber(regenPerSecond);
        if (string.IsNullOrEmpty(rateText))
        {
            return LocalizationManager.GetOrDefault(RegenRateStoppedKey, "정지");
        }

        string format = LocalizationManager.GetOrDefault(RegenRateCompactFormatKey, "+{0}/s");
        return string.Format(CultureInfo.InvariantCulture, format, rateText);
    }
}
