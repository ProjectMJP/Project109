using System;
using System.Collections.Generic;
using YamlDotNet.Serialization;

/// <summary>
/// YAML/DialogueRoutes/*.yaml에 정의되는 하데스식 대화 라우팅 엔트리 스키마입니다.
/// 호출부는 targetKey만 전달하고, 라우터가 우선순위(높은 숫자 우선)와 조건을 평가해 (dialogueID, overrideStartNodeID) 쌍을 선택합니다.
/// </summary>
[Serializable]
public class DialogueRouteData : IIdentifiable
{
    public string routeId;
    public string targetKey;
    public string dialogueID;
    public string overrideStartNodeID;
    public int priority;
    public bool onceOnly;
    public bool markDialogueSeenOnStart = true;
    public List<NarrativeConditionData> conditions = new List<NarrativeConditionData>();
    public string luaPredicate;
    public List<NarrativeFlagMutationData> onCompleteSetFlags = new List<NarrativeFlagMutationData>();
    public string description;

    // 런타임 적재 출처 메타데이터 (동률 시 후순위 모드 우선 판정용, YAML 직렬화 제외)
    [YamlIgnore]
    public int modLoadOrder;

    [YamlIgnore]
    public string sourceModId;

    public string ID => routeId;
}
