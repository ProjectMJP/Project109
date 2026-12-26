using System;

/// <summary>
/// 대화 라우팅 및 동적 상태 조건 평가 시 전달되는 읽기 전용 컨텍스트입니다.
/// 런타임 상호작용 정보 또는 에디터 Preview 가상 토글 오버라이드를 함께 수용합니다.
/// </summary>
public sealed class NarrativeConditionContext
{
    public delegate bool DynamicOverrideDelegate(string key, string targetId, out NarrativeQueryValue value);

    public string TargetKey { get; set; } = string.Empty;
    public string InteractableId { get; set; } = string.Empty;
    public bool IsInteractableUsed { get; set; }

    /// <summary>
    /// 에디터 Preview 또는 단위 테스트에서 실제 게임 상태 대신 가상 동적 조건 값을 주입할 때 사용합니다.
    /// </summary>
    public DynamicOverrideDelegate OverrideDynamicEvaluator { get; set; }

    /// <summary>
    /// 에디터 Preview 또는 단위 테스트에서 luaPredicate를 실행하지 않고 가상 True/False로 평가할 때 사용합니다.
    /// </summary>
    public Func<string, NarrativeConditionContext, bool> LuaPredicateEvaluator { get; set; }
}
