using System;
using System.Collections.Generic;

/// <summary>
/// 단일 라우트 후보에 대한 평가 추적 결과입니다. (에디터 Preview 시뮬레이터 및 단위 테스트 디버깅용)
/// </summary>
public sealed class DialogueRouteCandidateTrace
{
    public DialogueRouteData Route { get; }
    public bool IsMatched { get; }
    public string Reason { get; }

    public DialogueRouteCandidateTrace(DialogueRouteData route, bool isMatched, string reason)
    {
        Route = route;
        IsMatched = isMatched;
        Reason = reason ?? string.Empty;
    }
}

/// <summary>
/// 대화 라우터 최종 해석 결과입니다.
/// </summary>
public readonly struct DialogueRouteResolution
{
    public bool Matched { get; }
    public bool IsFallback { get; }
    public string RouteId { get; }
    public string DialogueId { get; }
    public string OverrideStartNodeId { get; }
    public DialogueRouteData MatchedRoute { get; }

    public DialogueRouteResolution(
        bool matched,
        bool isFallback,
        string routeId,
        string dialogueId,
        string overrideStartNodeId,
        DialogueRouteData matchedRoute)
    {
        Matched = matched;
        IsFallback = isFallback;
        RouteId = routeId ?? string.Empty;
        DialogueId = dialogueId ?? string.Empty;
        OverrideStartNodeId = overrideStartNodeId ?? string.Empty;
        MatchedRoute = matchedRoute;
    }

    public static DialogueRouteResolution None =>
        new DialogueRouteResolution(false, false, string.Empty, string.Empty, string.Empty, null);
}

/// <summary>
/// [L1] 순수 C# 대화 라우터 평가 엔진입니다.
/// - 정렬 규칙(확정): priority 내림차순(높은 숫자 우선) -> modLoadOrder 내림차순(후순위 모드 우선) -> dialogueID 오름차순 -> routeId 오름차순
/// - 저장형 플래그(INarrativeFlagReader)와 동적 상태 조건(NarrativeConditionRegistry), luaPredicate를 분리 평가합니다.
/// - 매칭 라우트가 없으면 호출자의 fallbackDialogueId(및 isUsed 시 "USED" 관례)로 안전 폴백합니다.
/// </summary>
public static class DialogueRouter
{
    public static int CompareRoutePriority(DialogueRouteData left, DialogueRouteData right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return 1;
        if (right == null) return -1;

        // 1. 높은 priority 우선 (내림차순: 100 > 50 > 0)
        int priorityCmp = right.priority.CompareTo(left.priority);
        if (priorityCmp != 0) return priorityCmp;

        // 2. 동률 시 후순위 모드 우선 (modLoadOrder 내림차순)
        int modCmp = right.modLoadOrder.CompareTo(left.modLoadOrder);
        if (modCmp != 0) return modCmp;

        // 3. 동률 시 dialogueID 오름차순 (StringComparer.Ordinal)
        int dialogueCmp = StringComparer.Ordinal.Compare(left.dialogueID ?? string.Empty, right.dialogueID ?? string.Empty);
        if (dialogueCmp != 0) return dialogueCmp;

        // 4. 완전 동률 시 routeId 오름차순
        return StringComparer.Ordinal.Compare(left.routeId ?? string.Empty, right.routeId ?? string.Empty);
    }

    /// <summary>
    /// 대상 targetKey에 해당하는 라우트를 우선순위 순으로 평가해 최종 (dialogueID, overrideStartNodeID)를 반환합니다.
    /// </summary>
    public static DialogueRouteResolution Resolve(
        string targetKey,
        IEnumerable<DialogueRouteData> allRoutes,
        INarrativeFlagReader flagReader,
        NarrativeConditionContext context,
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions = null,
        string fallbackDialogueId = null,
        string fallbackUsedStartNodeId = "USED",
        List<DialogueRouteCandidateTrace> outTraces = null)
    {
        outTraces?.Clear();

        string normalizedTarget = (targetKey ?? string.Empty).Trim();
        var candidates = new List<DialogueRouteData>();

        if (!string.IsNullOrEmpty(normalizedTarget) && allRoutes != null)
        {
            foreach (DialogueRouteData route in allRoutes)
            {
                if (route == null || string.IsNullOrWhiteSpace(route.targetKey))
                {
                    continue;
                }

                if (string.Equals(route.targetKey.Trim(), normalizedTarget, StringComparison.Ordinal))
                {
                    candidates.Add(route);
                }
            }
        }

        candidates.Sort(CompareRoutePriority);

        DialogueRouteData selected = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            DialogueRouteData route = candidates[i];
            bool passed = EvaluateRoute(route, flagReader, context, flagDefinitions, out string reason);
            outTraces?.Add(new DialogueRouteCandidateTrace(route, passed, reason));

            if (passed && selected == null)
            {
                selected = route;
                if (outTraces == null)
                {
                    break;
                }
            }
        }

        if (selected != null)
        {
            return new DialogueRouteResolution(
                matched: true,
                isFallback: false,
                routeId: selected.routeId,
                dialogueId: selected.dialogueID,
                overrideStartNodeId: selected.overrideStartNodeID,
                matchedRoute: selected);
        }

        if (!string.IsNullOrWhiteSpace(fallbackDialogueId))
        {
            string usedOverride = (context != null && context.IsInteractableUsed && !string.IsNullOrEmpty(fallbackUsedStartNodeId))
                ? fallbackUsedStartNodeId
                : string.Empty;

            return new DialogueRouteResolution(
                matched: true,
                isFallback: true,
                routeId: string.Empty,
                dialogueId: fallbackDialogueId.Trim(),
                overrideStartNodeId: usedOverride,
                matchedRoute: null);
        }

        return DialogueRouteResolution.None;
    }

    public static bool EvaluateRoute(
        DialogueRouteData route,
        INarrativeFlagReader flagReader,
        NarrativeConditionContext context,
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions,
        out string failOrPassReason)
    {
        if (route == null)
        {
            failOrPassReason = "라우트가 null입니다.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(route.dialogueID))
        {
            failOrPassReason = "dialogueID가 비어 있습니다.";
            return false;
        }

        if (route.onceOnly && flagReader != null && flagReader.HasSeenDialogue(route.dialogueID))
        {
            failOrPassReason = $"onceOnly 제외: 이미 열람한 대화('{route.dialogueID}')입니다.";
            return false;
        }

        if (route.conditions != null)
        {
            for (int i = 0; i < route.conditions.Count; i++)
            {
                NarrativeConditionData cond = route.conditions[i];
                if (cond == null) continue;

                if (!EvaluateCondition(cond, flagReader, context, flagDefinitions, out string condReason))
                {
                    failOrPassReason = $"조건[{i}] 미충족: {condReason}";
                    return false;
                }
            }
        }

        string trimmedPredicate = (route.luaPredicate ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmedPredicate))
        {
            if (context == null || context.LuaPredicateEvaluator == null)
            {
                failOrPassReason = $"luaPredicate('{trimmedPredicate}') 평가기가 연결되지 않았습니다.";
                return false;
            }

            bool predPassed = context.LuaPredicateEvaluator(trimmedPredicate, context);
            if (!predPassed)
            {
                failOrPassReason = $"luaPredicate('{trimmedPredicate}') 결과가 false입니다.";
                return false;
            }
        }

        failOrPassReason = "모든 조건 충족";
        return true;
    }

    public static bool EvaluateCondition(
        NarrativeConditionData condition,
        INarrativeFlagReader flagReader,
        NarrativeConditionContext context,
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions,
        out string reason)
    {
        if (condition == null)
        {
            reason = "조건 null";
            return true;
        }

        bool rawResult;
        switch (condition.source)
        {
            case NarrativeConditionSource.FlagBool:
            {
                bool defaultVal = false;
                if (flagDefinitions != null && !string.IsNullOrWhiteSpace(condition.key) &&
                    flagDefinitions.TryGetValue(condition.key.Trim(), out NarrativeFlagData def) && def != null)
                {
                    defaultVal = def.defaultBoolValue;
                }

                bool actual = flagReader != null ? flagReader.GetBoolFlag(condition.key, defaultVal) : defaultVal;
                rawResult = condition.op == NarrativeComparisonOp.NotEqual
                    ? actual != condition.boolValue
                    : actual == condition.boolValue;
                reason = $"FlagBool('{condition.key}')={actual} {condition.op} {condition.boolValue}";
                break;
            }

            case NarrativeConditionSource.FlagInt:
            {
                int defaultVal = 0;
                if (flagDefinitions != null && !string.IsNullOrWhiteSpace(condition.key) &&
                    flagDefinitions.TryGetValue(condition.key.Trim(), out NarrativeFlagData def) && def != null)
                {
                    defaultVal = def.defaultIntValue;
                }

                int actual = flagReader != null ? flagReader.GetIntFlag(condition.key, defaultVal) : defaultVal;
                rawResult = NarrativeConditionRegistry.CompareNumbers(actual, condition.intValue, condition.op);
                reason = $"FlagInt('{condition.key}')={actual} {condition.op} {condition.intValue}";
                break;
            }

            case NarrativeConditionSource.SeenDialogue:
            {
                string dlgKey = !string.IsNullOrWhiteSpace(condition.targetId) ? condition.targetId : condition.key;
                bool actual = flagReader != null && flagReader.HasSeenDialogue(dlgKey);
                rawResult = condition.op == NarrativeComparisonOp.NotEqual
                    ? actual != condition.boolValue
                    : actual == condition.boolValue;
                reason = $"SeenDialogue('{dlgKey}')={actual} {condition.op} {condition.boolValue}";
                break;
            }

            case NarrativeConditionSource.DynamicQuery:
            {
                if (!NarrativeConditionRegistry.TryEvaluate(condition.key, condition.targetId, context, out NarrativeQueryValue actual))
                {
                    rawResult = false;
                    reason = $"DynamicQuery('{condition.key}') 평가기 미등록";
                }
                else
                {
                    rawResult = NarrativeConditionRegistry.CompareValues(
                        actual,
                        condition.op,
                        condition.boolValue,
                        condition.intValue,
                        condition.floatValue,
                        condition.stringValue);
                    reason = $"DynamicQuery('{condition.key}', '{condition.targetId}') {condition.op}";
                }
                break;
            }

            default:
                rawResult = false;
                reason = $"알 수 없는 조건 소스: {condition.source}";
                break;
        }

        bool finalResult = condition.negate ? !rawResult : rawResult;
        if (condition.negate)
        {
            reason = $"NOT({reason})";
        }
        return finalResult;
    }

    /// <summary>
    /// 라우트 완료 시 지정된 저장형 플래그 변이 목록(onCompleteSetFlags)을 순차 적용합니다.
    /// </summary>
    public static bool ApplyFlagMutations(
        IReadOnlyList<NarrativeFlagMutationData> mutations,
        INarrativeFlagStore flagStore,
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions = null)
    {
        if (mutations == null || mutations.Count == 0 || flagStore == null)
        {
            return false;
        }

        bool changed = false;
        for (int i = 0; i < mutations.Count; i++)
        {
            NarrativeFlagMutationData mutation = mutations[i];
            if (mutation == null || string.IsNullOrWhiteSpace(mutation.flagId))
            {
                continue;
            }

            switch (mutation.operation)
            {
                case NarrativeFlagMutationOp.SetBool:
                    flagStore.SetBoolFlag(mutation.flagId, mutation.boolValue);
                    changed = true;
                    break;
                case NarrativeFlagMutationOp.SetInt:
                    flagStore.SetIntFlag(mutation.flagId, mutation.intValue);
                    changed = true;
                    break;
                case NarrativeFlagMutationOp.AddInt:
                {
                    int defaultVal = 0;
                    if (flagDefinitions != null &&
                        flagDefinitions.TryGetValue(mutation.flagId.Trim(), out NarrativeFlagData def) &&
                        def != null)
                    {
                        defaultVal = def.defaultIntValue;
                    }
                    flagStore.AddIntFlag(mutation.flagId, mutation.intValue, defaultVal);
                    changed = true;
                    break;
                }
                case NarrativeFlagMutationOp.MarkSeen:
                    flagStore.MarkDialogueSeen(mutation.flagId);
                    changed = true;
                    break;
            }
        }

        return changed;
    }
}
