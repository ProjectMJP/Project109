using System;

/// <summary>
/// YAML/NarrativeFlags/*.yaml에 정의되는 저장형 서사 플래그 메타데이터 스키마입니다.
/// 코드·에디터·모더가 동일한 플래그 ID와 값 타입(Bool / Int 카운터)을 참조하기 위한 SSOT 정의입니다.
/// </summary>
[Serializable]
public class NarrativeFlagData : IIdentifiable
{
    public string flagId;
    public string displayName;
    public string category;
    public string description;
    public NarrativeFlagValueType valueType = NarrativeFlagValueType.Bool;
    public bool defaultBoolValue;
    public int defaultIntValue;

    public string ID => flagId;
}
