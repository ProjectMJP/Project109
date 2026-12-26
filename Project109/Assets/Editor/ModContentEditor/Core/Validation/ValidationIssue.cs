namespace Project109.ModContentEditor.Core.Validation
{
    public enum ValidationSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    /// <summary>
    /// 단일 검증 이슈(심각도, 대상 필드 키, 규칙 코드, 메시지, 선택적 Lua 라인 번호) 모델입니다.
    /// </summary>
    public sealed class ValidationIssue
    {
        public ValidationSeverity Severity { get; }
        public string FieldKey { get; }
        public string Code { get; }
        public string Message { get; }
        public int? LineNumber { get; }

        public ValidationIssue(ValidationSeverity severity, string fieldKey, string code, string message, int? lineNumber = null)
        {
            Severity = severity;
            FieldKey = fieldKey ?? string.Empty;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
            LineNumber = lineNumber;
        }

        public override string ToString()
        {
            return LineNumber.HasValue
                ? $"[{Severity}] {Code} (L{LineNumber.Value}): {Message}"
                : $"[{Severity}] {Code}: {Message}";
        }
    }
}
