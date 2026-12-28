using System;
using System.Collections.Generic;

/// <summary>
/// 동적 상태 조건(Live Query)의 평가 결과 값 타입입니다.
/// </summary>
public enum NarrativeConditionValueType
{
    Bool = 0,
    Int = 1,
    Float = 2,
    String = 3
}

/// <summary>
/// 동적 상태 조건이 추가로 필요로 하는 대상 ID(targetId)의 종류입니다.
/// ModContentEditor의 조건 빌더 드롭다운 자동완성에 사용됩니다.
/// </summary>
public enum NarrativeConditionTargetKind
{
    None = 0,
    RelicId = 1,
    CardId = 2,
    WeaponClass = 3,
    FlagId = 4,
    DialogueId = 5
}

/// <summary>
/// 조건 비교 연산자입니다.
/// </summary>
public enum NarrativeComparisonOp
{
    Equal = 0,
    NotEqual = 1,
    Greater = 2,
    GreaterOrEqual = 3,
    Less = 4,
    LessOrEqual = 5
}

/// <summary>
/// 동적 상태 조건 평가 결과 값(박싱 방지용 경량 구조체)입니다.
/// </summary>
public readonly struct NarrativeQueryValue
{
    public NarrativeConditionValueType ValueType { get; }
    public bool BoolValue { get; }
    public int IntValue { get; }
    public float FloatValue { get; }
    public string StringValue { get; }

    private NarrativeQueryValue(
        NarrativeConditionValueType valueType,
        bool boolValue,
        int intValue,
        float floatValue,
        string stringValue)
    {
        ValueType = valueType;
        BoolValue = boolValue;
        IntValue = intValue;
        FloatValue = floatValue;
        StringValue = stringValue ?? string.Empty;
    }

    public static NarrativeQueryValue FromBool(bool value) =>
        new NarrativeQueryValue(NarrativeConditionValueType.Bool, value, value ? 1 : 0, value ? 1f : 0f, value ? "true" : "false");

    public static NarrativeQueryValue FromInt(int value) =>
        new NarrativeQueryValue(NarrativeConditionValueType.Int, value != 0, value, value, value.ToString());

    public static NarrativeQueryValue FromFloat(float value) =>
        new NarrativeQueryValue(NarrativeConditionValueType.Float, Math.Abs(value) > 0.0001f, (int)Math.Round(value), value, value.ToString("0.###"));

    public static NarrativeQueryValue FromString(string value) =>
        new NarrativeQueryValue(NarrativeConditionValueType.String, !string.IsNullOrEmpty(value), 0, 0f, value ?? string.Empty);

    public static NarrativeQueryValue DefaultFor(NarrativeConditionValueType valueType)
    {
        switch (valueType)
        {
            case NarrativeConditionValueType.Int:
                return FromInt(0);
            case NarrativeConditionValueType.Float:
                return FromFloat(0f);
            case NarrativeConditionValueType.String:
                return FromString(string.Empty);
            default:
                return FromBool(false);
        }
    }
}

/// <summary>
/// 동적 상태 조건(Live Query) 1종의 메타데이터 정의입니다.
/// [L0] Core에 계약을 두고, 실제 게임 상태 조회 Evaluator는 [L3] Managers에서 등록합니다.
/// </summary>
public sealed class NarrativeConditionDefinition
{
    public string Key { get; }
    public string DisplayName { get; }
    public string Description { get; }
    public NarrativeConditionValueType ValueType { get; }
    public NarrativeConditionTargetKind TargetKind { get; }
    public NarrativeConditionTargetKind ValueSuggestionKind { get; }
    public bool RequiresTargetId => TargetKind != NarrativeConditionTargetKind.None;

    public NarrativeConditionDefinition(
        string key,
        string displayName,
        NarrativeConditionValueType valueType,
        NarrativeConditionTargetKind targetKind = NarrativeConditionTargetKind.None,
        string description = "",
        NarrativeConditionTargetKind valueSuggestionKind = NarrativeConditionTargetKind.None)
    {
        Key = key ?? string.Empty;
        DisplayName = displayName ?? key ?? string.Empty;
        ValueType = valueType;
        TargetKind = targetKind;
        ValueSuggestionKind = valueSuggestionKind;
        Description = description ?? string.Empty;
    }
}

/// <summary>
/// 동적 상태 조건(Live Query) 메타데이터 및 읽기 전용 Evaluator 레지스트리입니다.
/// 2단 분리 구조:
/// - 메타데이터 계약(초기 8종): [L0] Core에서 즉시 조회 가능 (ModContentEditor/Core 공용 참조)
/// - 런타임 Evaluator 바인딩: [L3] Managers(NarrativeRuntimeConditions)에서 등록하여 P109003 역참조 0건 유지
/// </summary>
public static class NarrativeConditionRegistry
{
    public const string KeyIsUsed = "isUsed";
    public const string KeyHasRelic = "hasRelic";
    public const string KeyHasCard = "hasCard";
    public const string KeyGold = "gold";
    public const string KeyHpRatio = "hpRatio";
    public const string KeyWeaponClass = "weaponClass";
    public const string KeyFloor = "floor";
    public const string KeyIsInDungeon = "isInDungeon";

    public delegate NarrativeQueryValue DynamicConditionEvaluator(string targetId, NarrativeConditionContext context);

    private static readonly List<NarrativeConditionDefinition> _definitions = new List<NarrativeConditionDefinition>();
    private static readonly Dictionary<string, NarrativeConditionDefinition> _definitionMap =
        new Dictionary<string, NarrativeConditionDefinition>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, DynamicConditionEvaluator> _evaluators =
        new Dictionary<string, DynamicConditionEvaluator>(StringComparer.OrdinalIgnoreCase);

    static NarrativeConditionRegistry()
    {
        RegisterBuiltInDefinitions();
    }

    /// <summary>
    /// 초기 내장 동적 상태 조건 8종의 메타데이터를 등록합니다.
    /// </summary>
    public static void RegisterBuiltInDefinitions()
    {
        RegisterDefinition(new NarrativeConditionDefinition(
            KeyIsUsed,
            "상호작용 소모 여부 (isUsed)",
            NarrativeConditionValueType.Bool,
            NarrativeConditionTargetKind.None,
            "현재 상호작용 오브젝트가 이미 사용 완료되었는지 확인합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyHasRelic,
            "유물 보유 여부 (hasRelic)",
            NarrativeConditionValueType.Bool,
            NarrativeConditionTargetKind.RelicId,
            "플레이어가 지정한 유물을 현재 보유 중인지 실시간 조회합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyHasCard,
            "카드 보유 여부 (hasCard)",
            NarrativeConditionValueType.Bool,
            NarrativeConditionTargetKind.CardId,
            "플레이어 마스터 덱에 지정한 카드가 포함되어 있는지 실시간 조회합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyGold,
            "보유 골드 (gold)",
            NarrativeConditionValueType.Int,
            NarrativeConditionTargetKind.None,
            "플레이어의 현재 보유 골드 수치를 실시간 조회합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyHpRatio,
            "체력 비율 (hpRatio)",
            NarrativeConditionValueType.Float,
            NarrativeConditionTargetKind.None,
            "플레이어의 현재 체력 비율(0.0 ~ 1.0)을 실시간 조회합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyWeaponClass,
            "장착 무기군 (weaponClass)",
            NarrativeConditionValueType.String,
            NarrativeConditionTargetKind.None,
            "플레이어의 현재 무기군 키(예: Sword, Dagger, modId:customClass)를 실시간 조회합니다.",
            NarrativeConditionTargetKind.WeaponClass));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyFloor,
            "현재 던전 층수 (floor)",
            NarrativeConditionValueType.Int,
            NarrativeConditionTargetKind.None,
            "현재 던전 탐험 층수(0~14, 은신처/비던전 시 -1)를 실시간 조회합니다."));

        RegisterDefinition(new NarrativeConditionDefinition(
            KeyIsInDungeon,
            "던전 진행 여부 (isInDungeon)",
            NarrativeConditionValueType.Bool,
            NarrativeConditionTargetKind.None,
            "플레이어가 현재 던전 탐험 중인지 여부를 실시간 조회합니다."));
    }

    public static void RegisterDefinition(NarrativeConditionDefinition definition)
    {
        if (definition == null || string.IsNullOrWhiteSpace(definition.Key))
        {
            return;
        }

        if (_definitionMap.TryGetValue(definition.Key, out NarrativeConditionDefinition existing))
        {
            int idx = _definitions.IndexOf(existing);
            if (idx >= 0)
            {
                _definitions[idx] = definition;
            }
            else
            {
                _definitions.Add(definition);
            }
        }
        else
        {
            _definitions.Add(definition);
        }

        _definitionMap[definition.Key] = definition;
    }

    /// <summary>
    /// [L3] Managers에서 호출해 지정 키의 읽기 전용 런타임 Evaluator를 등록합니다.
    /// </summary>
    public static void RegisterEvaluator(string key, DynamicConditionEvaluator evaluator)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (evaluator == null)
        {
            _evaluators.Remove(key);
            return;
        }

        _evaluators[key] = evaluator;
    }

    /// <summary>
    /// 테스트 정리 시 런타임 Evaluator 바인딩만 초기화합니다. (내장 메타데이터 계약은 유지)
    /// </summary>
    public static void ClearEvaluators()
    {
        _evaluators.Clear();
    }

    /// <summary>
    /// 전체 레지스트리를 내장 8종 기본 상태로 초기화합니다.
    /// </summary>
    public static void ResetToBuiltInDefaults()
    {
        _definitions.Clear();
        _definitionMap.Clear();
        _evaluators.Clear();
        RegisterBuiltInDefinitions();
    }

    public static IReadOnlyList<NarrativeConditionDefinition> GetAllDefinitions() => _definitions;

    public static bool TryGetDefinition(string key, out NarrativeConditionDefinition definition)
    {
        definition = null;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        return _definitionMap.TryGetValue(key.Trim(), out definition);
    }

    public static bool HasDefinition(string key)
    {
        return !string.IsNullOrWhiteSpace(key) && _definitionMap.ContainsKey(key.Trim());
    }

    public static bool HasEvaluator(string key)
    {
        return !string.IsNullOrWhiteSpace(key) && _evaluators.ContainsKey(key.Trim());
    }

    /// <summary>
    /// 지정한 동적 상태 조건 키를 평가합니다.
    /// 호출 컨텍스트에 OverrideDynamicEvaluator가 지정된 경우(예: 에디터 Preview 가상 토글) 우선 적용됩니다.
    /// </summary>
    public static bool TryEvaluate(
        string key,
        string targetId,
        NarrativeConditionContext context,
        out NarrativeQueryValue value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        string trimmedKey = key.Trim();

        if (context != null && context.OverrideDynamicEvaluator != null)
        {
            if (context.OverrideDynamicEvaluator(trimmedKey, targetId ?? string.Empty, out value))
            {
                return true;
            }
        }

        if (_evaluators.TryGetValue(trimmedKey, out DynamicConditionEvaluator evaluator) && evaluator != null)
        {
            value = evaluator(targetId ?? string.Empty, context);
            return true;
        }

        // 내장 isUsed는 컨텍스트 자체에 값이 있으므로 런타임 Evaluator 미등록 상태(단위 테스트 등)에서도 기본 평가 가능
        if (string.Equals(trimmedKey, KeyIsUsed, StringComparison.OrdinalIgnoreCase))
        {
            value = NarrativeQueryValue.FromBool(context != null && context.IsInteractableUsed);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 두 값을 지정한 연산자로 비교합니다.
    /// </summary>
    public static bool CompareValues(
        NarrativeQueryValue actual,
        NarrativeComparisonOp op,
        bool expectedBool,
        int expectedInt,
        float expectedFloat,
        string expectedString)
    {
        switch (actual.ValueType)
        {
            case NarrativeConditionValueType.Bool:
                return op == NarrativeComparisonOp.NotEqual
                    ? actual.BoolValue != expectedBool
                    : actual.BoolValue == expectedBool;

            case NarrativeConditionValueType.Int:
                return CompareNumbers(actual.IntValue, expectedInt, op);

            case NarrativeConditionValueType.Float:
                return CompareFloats(actual.FloatValue, expectedFloat, op);

            case NarrativeConditionValueType.String:
                bool eq = string.Equals(actual.StringValue ?? string.Empty, expectedString ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                return op == NarrativeComparisonOp.NotEqual ? !eq : eq;

            default:
                return false;
        }
    }

    public static bool CompareNumbers(int actual, int expected, NarrativeComparisonOp op)
    {
        switch (op)
        {
            case NarrativeComparisonOp.Equal: return actual == expected;
            case NarrativeComparisonOp.NotEqual: return actual != expected;
            case NarrativeComparisonOp.Greater: return actual > expected;
            case NarrativeComparisonOp.GreaterOrEqual: return actual >= expected;
            case NarrativeComparisonOp.Less: return actual < expected;
            case NarrativeComparisonOp.LessOrEqual: return actual <= expected;
            default: return actual == expected;
        }
    }

    public static bool CompareFloats(float actual, float expected, NarrativeComparisonOp op)
    {
        const float epsilon = 0.0001f;
        switch (op)
        {
            case NarrativeComparisonOp.Equal: return Math.Abs(actual - expected) <= epsilon;
            case NarrativeComparisonOp.NotEqual: return Math.Abs(actual - expected) > epsilon;
            case NarrativeComparisonOp.Greater: return actual > expected + epsilon;
            case NarrativeComparisonOp.GreaterOrEqual: return actual >= expected - epsilon;
            case NarrativeComparisonOp.Less: return actual < expected - epsilon;
            case NarrativeComparisonOp.LessOrEqual: return actual <= expected + epsilon;
            default: return Math.Abs(actual - expected) <= epsilon;
        }
    }

    public static bool TryParseComparisonOp(string rawOp, out NarrativeComparisonOp op)
    {
        op = NarrativeComparisonOp.Equal;
        if (string.IsNullOrWhiteSpace(rawOp))
        {
            return true;
        }

        switch (rawOp.Trim())
        {
            case "==":
            case "=":
            case "Equal":
            case "equal":
                op = NarrativeComparisonOp.Equal;
                return true;
            case "!=":
            case "NotEqual":
            case "notEqual":
                op = NarrativeComparisonOp.NotEqual;
                return true;
            case ">":
            case "Greater":
            case "greater":
                op = NarrativeComparisonOp.Greater;
                return true;
            case ">=":
            case "GreaterOrEqual":
            case "greaterOrEqual":
                op = NarrativeComparisonOp.GreaterOrEqual;
                return true;
            case "<":
            case "Less":
            case "less":
                op = NarrativeComparisonOp.Less;
                return true;
            case "<=":
            case "LessOrEqual":
            case "lessOrEqual":
                op = NarrativeComparisonOp.LessOrEqual;
                return true;
            default:
                return Enum.TryParse(rawOp.Trim(), ignoreCase: true, out op);
        }
    }
}
