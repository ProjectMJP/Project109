using System.Collections.Generic;

/// <summary>
/// 모드별 YAML/DamageTypes/*.yaml 파일에서 커스텀 피해 유형 키를 선언하기 위한 스키마입니다.
/// 단일 키(damageTypeId) 또는 복수 키 목록(damageTypes)을 모두 지원합니다.
/// </summary>
public class DamageTypeData
{
    public string damageTypeId { get; set; }
    public List<string> damageTypes { get; set; }
}
