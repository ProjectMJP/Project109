using System;

/// <summary>
/// 서사 라우팅 조건의 데이터 출처입니다.
/// 저장형 플래그(FlagBool / FlagInt / SeenDialogue)와 실시간 동적 조회(DynamicQuery)를 명시적으로 분리합니다.
/// </summary>
public enum NarrativeConditionSource
{
    FlagBool = 0,
    FlagInt = 1,
    SeenDialogue = 2,
    DynamicQuery = 3
}

/// <summary>
/// 대화 종료 또는 라우트 완료 시 수행할 저장형 플래그 갱신 연산입니다.
/// </summary>
public enum NarrativeFlagMutationOp
{
    SetBool = 0,
    SetInt = 1,
    AddInt = 2,
    MarkSeen = 3
}

/// <summary>
/// 대화 라우터 조건 1건을 표현하는 선언형 YAML 스키마입니다.
/// </summary>
[Serializable]
public class NarrativeConditionData
{
    public NarrativeConditionSource source = NarrativeConditionSource.FlagBool;
    public string key;
    public string targetId;
    public NarrativeComparisonOp op = NarrativeComparisonOp.Equal;
    public bool boolValue = true;
    public int intValue;
    public float floatValue;
    public string stringValue;
    public bool negate;
}

/// <summary>
/// 대화 라우트 완료 시 자동으로 반영할 저장형 플래그 변이 스키마입니다.
/// </summary>
[Serializable]
public class NarrativeFlagMutationData
{
    public string flagId;
    public NarrativeFlagMutationOp operation = NarrativeFlagMutationOp.SetBool;
    public bool boolValue = true;
    public int intValue = 1;
}
