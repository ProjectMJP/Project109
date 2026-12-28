using System.Collections.Generic;

/// <summary>
/// 단일 전투 VFX 프리셋 정의 항목입니다. (YAML/VFXPresets/*.yaml의 entries 항목)
/// </summary>
public class CombatVFXPresetEntryData
{
    public string presetId { get; set; }
    public string defaultColor { get; set; }
    public float defaultDuration { get; set; } = 0f;
    public string fallbackPreset { get; set; }
    public bool useUnscaledTime { get; set; } = false;
}

/// <summary>
/// 모드별 YAML/VFXPresets/*.yaml 파일에서 커스텀 전투 VFX 프리셋 키 및 메타데이터를 선언하기 위한 스키마입니다.
/// 단일 키(presetId), 단순 문자열 목록(presets), 또는 메타데이터 엔트리 목록(entries)을 모두 지원합니다.
/// </summary>
public class CombatVFXPresetData
{
    public string presetId { get; set; }
    public string defaultColor { get; set; }
    public float defaultDuration { get; set; } = 0f;
    public string fallbackPreset { get; set; }
    public bool useUnscaledTime { get; set; } = false;
    public List<string> presets { get; set; }
    public List<CombatVFXPresetEntryData> entries { get; set; }
}
