using System.Collections.Generic;

/// <summary>
/// 단일 무기군 정의 항목입니다. (YAML/WeaponClasses/*.yaml의 entries 항목)
/// </summary>
public class WeaponClassEntryData
{
    public string weaponClassId { get; set; }
    public string displayName { get; set; }
    public bool isPlayable { get; set; } = true;
    public int sortOrder { get; set; } = int.MaxValue;
}

/// <summary>
/// 모드별 YAML/WeaponClasses/*.yaml 파일에서 무기군 키 및 메타데이터를 선언하기 위한 스키마입니다.
/// 단일 키(weaponClassId), 단순 문자열 목록(weaponClasses), 또는 메타데이터 엔트리 목록(entries)을 모두 지원합니다.
/// </summary>
public class WeaponClassData
{
    public string weaponClassId { get; set; }
    public string displayName { get; set; }
    public bool isPlayable { get; set; } = true;
    public int sortOrder { get; set; } = int.MaxValue;
    public List<string> weaponClasses { get; set; }
    public List<WeaponClassEntryData> entries { get; set; }
}
