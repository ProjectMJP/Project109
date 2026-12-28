using System.Collections.Generic;

/// <summary>
/// 단일 던전/탐험 지역 정의 항목입니다. (YAML/Locations/*.yaml의 entries 항목)
/// </summary>
public class LocationTypeEntryData
{
    public string locationId { get; set; }
    public string displayName { get; set; }
    public int sortOrder { get; set; } = int.MaxValue;
}

/// <summary>
/// 모드별 YAML/Locations/*.yaml 파일에서 던전 지역 키 및 메타데이터를 선언하기 위한 스키마입니다.
/// 단일 키(locationId), 단순 문자열 목록(locations), 또는 메타데이터 엔트리 목록(entries)을 모두 지원합니다.
/// </summary>
public class LocationTypeData
{
    public string locationId { get; set; }
    public string displayName { get; set; }
    public int sortOrder { get; set; } = int.MaxValue;
    public List<string> locations { get; set; }
    public List<LocationTypeEntryData> entries { get; set; }
}
