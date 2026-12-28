using System.Collections.Generic;

/// <summary>
/// 단일 스탯 대상(StatTarget) 정의 항목입니다. (YAML/Stats/*.yaml의 entries 항목)
/// </summary>
public class StatTargetEntryData
{
    public string statId { get; set; }
    public string displayName { get; set; }
    public float defaultValue { get; set; } = 0f;
    public float minValue { get; set; } = 0f;
    public float? maxValue { get; set; }
    public bool isInteger { get; set; } = false;
    public bool showInUI { get; set; } = false;
    public int sortOrder { get; set; } = int.MaxValue;
}

/// <summary>
/// 모드별 YAML/Stats/*.yaml 파일에서 커스텀 스탯 키 및 메타데이터를 선언하기 위한 스키마입니다.
/// 단일 키(statId), 단순 문자열 목록(stats), 또는 메타데이터 엔트리 목록(entries)을 모두 지원합니다.
/// </summary>
public class StatTargetData
{
    public string statId { get; set; }
    public string displayName { get; set; }
    public float defaultValue { get; set; } = 0f;
    public float minValue { get; set; } = 0f;
    public float? maxValue { get; set; }
    public bool isInteger { get; set; } = false;
    public bool showInUI { get; set; } = false;
    public int sortOrder { get; set; } = int.MaxValue;
    public List<string> stats { get; set; }
    public List<StatTargetEntryData> entries { get; set; }
}
