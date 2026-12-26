using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// 대화 라우터의 luaPredicate(Scripts/Predicates/*.lua) 평가 시 Lua에 전달되는 읽기 전용 API 래퍼입니다.
/// 라우팅 중 부수 효과(상태 변조)를 차단하고, 저장형 플래그 및 동적 상태 조건 조회만 허용합니다.
/// </summary>
public sealed class NarrativePredicateApi
{
    private readonly INarrativeFlagReader _flagReader;
    private readonly NarrativeConditionContext _context;
    private readonly IReadOnlyDictionary<string, NarrativeFlagData> _flagDefinitions;

    public string TargetKey => _context != null ? (_context.TargetKey ?? string.Empty) : string.Empty;
    public string InteractableId => _context != null ? (_context.InteractableId ?? string.Empty) : string.Empty;
    public bool IsUsed => _context != null && _context.IsInteractableUsed;

    public NarrativePredicateApi(
        INarrativeFlagReader flagReader,
        NarrativeConditionContext context,
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions = null)
    {
        _flagReader = flagReader;
        _context = context;
        _flagDefinitions = flagDefinitions;
    }

    public bool GetFlag(string flagId)
    {
        bool defaultVal = false;
        if (_flagDefinitions != null && !string.IsNullOrWhiteSpace(flagId) &&
            _flagDefinitions.TryGetValue(flagId.Trim(), out NarrativeFlagData def) && def != null)
        {
            defaultVal = def.defaultBoolValue;
        }
        return _flagReader != null ? _flagReader.GetBoolFlag(flagId, defaultVal) : defaultVal;
    }

    public int GetFlagInt(string flagId)
    {
        int defaultVal = 0;
        if (_flagDefinitions != null && !string.IsNullOrWhiteSpace(flagId) &&
            _flagDefinitions.TryGetValue(flagId.Trim(), out NarrativeFlagData def) && def != null)
        {
            defaultVal = def.defaultIntValue;
        }
        return _flagReader != null ? _flagReader.GetIntFlag(flagId, defaultVal) : defaultVal;
    }

    public bool HasSeenDialogue(string dialogueId)
    {
        return _flagReader != null && _flagReader.HasSeenDialogue(dialogueId);
    }

    /// <summary>
    /// 등록된 동적 상태 조건(Live Query)을 Lua에서 직접 비교 평가합니다.
    /// 예: ctx:QueryCondition("hasRelic", "할인 카드"), ctx:QueryCondition("gold", "", ">=", "100")
    /// </summary>
    public bool QueryCondition(string queryKey, string targetId = "", string op = "==", string compareValue = "")
    {
        return EvaluateDynamicQueryString(queryKey, targetId, op, compareValue, _context);
    }

    /// <summary>
    /// 문자열 기반 동적 조건 질의 공용 헬퍼입니다. (Lua Predicate 및 DialogueActionExecutor 공용)
    /// </summary>
    public static bool EvaluateDynamicQueryString(
        string queryKey,
        string targetId,
        string opStr,
        string compareValue,
        NarrativeConditionContext context)
    {
        if (!NarrativeConditionRegistry.TryEvaluate(queryKey, targetId ?? string.Empty, context, out NarrativeQueryValue actual))
        {
            return false;
        }

        if (!NarrativeConditionRegistry.TryParseComparisonOp(opStr, out NarrativeComparisonOp op))
        {
            op = NarrativeComparisonOp.Equal;
        }

        string safeVal = compareValue ?? string.Empty;

        switch (actual.ValueType)
        {
            case NarrativeConditionValueType.Bool:
            {
                bool expected = string.IsNullOrWhiteSpace(safeVal) ||
                                (bool.TryParse(safeVal.Trim(), out bool parsedBool) ? parsedBool : safeVal.Trim() != "0");
                return NarrativeConditionRegistry.CompareValues(actual, op, expected, 0, 0f, string.Empty);
            }
            case NarrativeConditionValueType.Int:
            {
                int expected = int.TryParse(safeVal.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInt)
                    ? parsedInt
                    : 0;
                return NarrativeConditionRegistry.CompareValues(actual, op, false, expected, 0f, string.Empty);
            }
            case NarrativeConditionValueType.Float:
            {
                float expected = float.TryParse(safeVal.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedFloat)
                    ? parsedFloat
                    : 0f;
                return NarrativeConditionRegistry.CompareValues(actual, op, false, 0, expected, string.Empty);
            }
            case NarrativeConditionValueType.String:
            default:
                return NarrativeConditionRegistry.CompareValues(actual, op, false, 0, 0f, safeVal.Trim());
        }
    }
}
