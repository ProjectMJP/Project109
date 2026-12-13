using YamlDotNet.Serialization;

/// <summary>
/// 전투 행동 키워드(돌진, 밀치기, 충돌 등)의 표시 명칭과 툴팁 설명을 정의하는 정적 모드 데이터 스키마입니다.
/// StreamingAssets/Mods/{Mod}/YAML/Keywords/*.yaml 파일에서 로드됩니다.
/// </summary>
public class KeywordData : IIdentifiable
{
    public string keywordId { get; set; }

    public string ID => keywordId;

    public string displayName { get; set; }

    public string description { get; set; }

    /// <summary>
    /// 툴팁 시맨틱 카테고리 식별자 (기본값: "CombatAction").
    /// UI 계층(TooltipManager)에서 TooltipSemanticCategory로 매핑됩니다.
    /// </summary>
    public string category { get; set; } = "CombatAction";

    [YamlIgnore]
    public string LocalizedName => LocalizationManager.GetOrDefault(
        $"keyword.{ID}.name",
        !string.IsNullOrEmpty(displayName) ? displayName : keywordId);

    [YamlIgnore]
    public string LocalizedDescription => LocalizationManager.GetOrDefault(
        $"keyword.{ID}.desc",
        description ?? string.Empty);
}
