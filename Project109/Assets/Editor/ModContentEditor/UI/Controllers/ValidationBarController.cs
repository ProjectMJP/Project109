using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.Validation;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// 하단 검증 결과 요약 배너 및 펼침 이슈 목록(필드 포커스 점프 지원) 컨트롤러입니다.
    /// </summary>
    public sealed class ValidationBarController
    {
        private readonly VisualElement _container;
        private readonly Button _toggleBtn;
        private readonly Label _summaryLabel;
        private readonly ScrollView _listScroll;
        private bool _expanded;

        public event Action<string> OnFieldFocusRequested;

        public ValidationBarController(VisualElement container)
        {
            _container = container ?? throw new ArgumentNullException(nameof(container));
            _container.Clear();

            var header = new VisualElement();
            header.AddToClassList("mce-row");
            header.style.marginBottom = 0;

            _toggleBtn = new Button(() =>
            {
                _expanded = !_expanded;
                _listScroll.style.display = _expanded ? DisplayStyle.Flex : DisplayStyle.None;
                _toggleBtn.text = _expanded ? "▼ 검증 결과" : "▶ 검증 결과";
            })
            { text = "▶ 검증 결과" };
            _toggleBtn.style.marginRight = 8;

            _summaryLabel = new Label("검증 대기 중");
            _summaryLabel.AddToClassList("mce-muted");

            header.Add(_toggleBtn);
            header.Add(_summaryLabel);
            _container.Add(header);

            _listScroll = new ScrollView();
            _listScroll.AddToClassList("mce-validation-list");
            _listScroll.style.display = DisplayStyle.None;
            _container.Add(_listScroll);
        }

        public void SetIssues(IReadOnlyList<ValidationIssue> issues)
        {
            _listScroll.Clear();

            int errorCount = 0;
            int warnCount = 0;
            int infoCount = 0;

            if (issues != null)
            {
                for (int i = 0; i < issues.Count; i++)
                {
                    ValidationIssue issue = issues[i];
                    if (issue == null) continue;

                    switch (issue.Severity)
                    {
                        case ValidationSeverity.Error: errorCount++; break;
                        case ValidationSeverity.Warning: warnCount++; break;
                        default: infoCount++; break;
                    }

                    var row = new VisualElement();
                    row.AddToClassList("mce-validation-row");

                    var badge = new Label(issue.Severity.ToString().ToUpperInvariant());
                    badge.AddToClassList("mce-badge");
                    badge.AddToClassList(issue.Severity == ValidationSeverity.Error
                        ? "mce-badge-error"
                        : issue.Severity == ValidationSeverity.Warning
                            ? "mce-badge-warn"
                            : "mce-badge-info");
                    badge.style.minWidth = 60;
                    badge.style.marginRight = 6;

                    var msg = new Label($"[{issue.FieldKey}] {issue.Message}");
                    msg.style.flexGrow = 1;
                    msg.style.whiteSpace = WhiteSpace.Normal;

                    row.Add(badge);
                    row.Add(msg);

                    if (!string.IsNullOrEmpty(issue.FieldKey))
                    {
                        string targetKey = issue.FieldKey;
                        string jumpText = issue.LineNumber.HasValue ? $"L{issue.LineNumber.Value} 이동" : "이동";
                        var jumpBtn = new Button(() => OnFieldFocusRequested?.Invoke(targetKey)) { text = jumpText };
                        row.Add(jumpBtn);
                    }

                    _listScroll.Add(row);
                }
            }

            if (errorCount == 0 && warnCount == 0 && infoCount == 0)
            {
                _summaryLabel.text = "통과 — 오류 0 / 경고 0 / 안내 0";
            }
            else
            {
                _summaryLabel.text = $"오류 {errorCount}  |  경고 {warnCount}  |  안내 {infoCount}";
                if (errorCount > 0 && !_expanded)
                {
                    _expanded = true;
                    _listScroll.style.display = DisplayStyle.Flex;
                    _toggleBtn.text = "▼ 검증 결과";
                }
            }
        }
    }
}
