using System;
using System.Collections.Generic;
using System.IO;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// Card / Unit / Choice / Predicate Lua 스크립트를 ModContentEditor 내부에서
    /// 빠르게 편집·저장하고 실시간 정적 린트(샌드박스/콜백/대소문자/ID 참조)를 표시하는 공용 UI Toolkit 컨트롤입니다.
    /// 복잡한 스크립트 편집을 위한 외부 에디터 열기 버튼은 항상 병행 제공합니다.
    /// </summary>
    public sealed class InlineLuaEditorElement : VisualElement
    {
        private readonly ModWorkspaceRepository _repo;
        private readonly ModLuaStaticLinter _linter;

        private string _filePath = string.Empty;
        private bool _fileExists;
        private bool _isReadOnly;
        private LuaLintContext _lintContext;
        private Func<string> _scaffoldTemplateBuilder;

        private string _savedText = string.Empty;
        private string _currentText = string.Empty;
        private bool _isDirty;
        private bool _hasExternalConflict;
        private DateTime _lastLoadedWriteTimeUtc = DateTime.MinValue;
        private int _lastFocusedLine = 1;
        private List<ValidationIssue> _currentIssues = new List<ValidationIssue>();

        private Label _pathLabel;
        private Label _dirtyBadge;
        private Label _lintBadge;
        private Label _externalBadge;
        private Button _saveBtn;
        private Button _revertBtn;
        private Button _openExternalBtn;
        private VisualElement _externalBanner;
        private VisualElement _missingContainer;
        private VisualElement _editorContainer;
        private TextField _codeField;
        private Label _metaFooterLabel;
        private VisualElement _inlineIssuesContainer;

        public string FilePath => _filePath;
        public bool FileExists => _fileExists;
        public bool HasUnsavedChanges => _isDirty;
        public string CurrentText => _currentText;
        public IReadOnlyList<ValidationIssue> CurrentLintIssues => _currentIssues;
        public bool HasLintErrors => ModContentValidator.HasErrors(_currentIssues);

        public event Action OnBufferChanged;
        public event Action<string> OnScriptSaved;
        public event Action<string> OnStatusNotification;

        public InlineLuaEditorElement(ModWorkspaceRepository repo, ModLuaStaticLinter linter)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _linter = linter ?? new ModLuaStaticLinter(repo);

            AddToClassList("mce-lua-panel");
            BuildShell();
        }

        public void Bind(
            string filePath,
            bool fileExists,
            bool isReadOnly,
            LuaLintContext lintContext,
            Func<string> scaffoldTemplateBuilder)
        {
            _filePath = filePath ?? string.Empty;
            _fileExists = fileExists && !string.IsNullOrEmpty(_filePath) && _repo.FileSystem.FileExists(_filePath);
            _isReadOnly = isReadOnly;
            _lintContext = lintContext ?? new LuaLintContext();
            _scaffoldTemplateBuilder = scaffoldTemplateBuilder;
            _hasExternalConflict = false;
            _lastFocusedLine = 1;

            if (_fileExists)
            {
                _savedText = NormalizeLineEndings(_repo.FileSystem.ReadAllText(_filePath));
                _lastLoadedWriteTimeUtc = _repo.FileSystem.GetLastWriteTimeUtc(_filePath);
            }
            else
            {
                _savedText = string.Empty;
                _lastLoadedWriteTimeUtc = DateTime.MinValue;
            }

            _currentText = _savedText;
            _isDirty = false;

            if (!_isReadOnly && !string.IsNullOrEmpty(_filePath) &&
                _repo.LuaDrafts.TryGetEntry(_filePath, out ModLuaDraftEntry draft) && draft != null)
            {
                if (string.Equals(draft.Text, _savedText, StringComparison.Ordinal))
                {
                    _repo.LuaDrafts.RemoveDraft(_filePath);
                }
                else
                {
                    _currentText = draft.Text;
                    _isDirty = true;
                    draft.LintContext = _lintContext;
                    if (_fileExists && _lastLoadedWriteTimeUtc > draft.LoadedWriteTimeUtc.AddSeconds(1))
                    {
                        _hasExternalConflict = true;
                    }
                }
            }

            RefreshAllUI();
        }

        /// <summary>
        /// 인라인 Lua 버퍼 텍스트를 갱신하고 즉시 정적 린트·미저장 상태·UI를 반영합니다.
        /// </summary>
        public void SetBufferText(string newText)
        {
            string normalized = NormalizeLineEndings(newText);
            if (_codeField != null)
            {
                _codeField.SetValueWithoutNotify(normalized);
            }
            ApplyBufferText(normalized);
        }

        private void ApplyBufferText(string normalized)
        {
            if (string.Equals(normalized, _currentText, StringComparison.Ordinal)) return;

            _currentText = normalized;
            _isDirty = !string.Equals(_currentText, _savedText, StringComparison.Ordinal);
            if (_isDirty && !_isReadOnly && !string.IsNullOrEmpty(_filePath))
            {
                _repo.LuaDrafts.SetDraft(_filePath, _currentText, _lastLoadedWriteTimeUtc, _lintContext);
            }
            else if (!string.IsNullOrEmpty(_filePath))
            {
                _repo.LuaDrafts.RemoveDraft(_filePath);
            }
            RunLint();
            RefreshHeaderState();
            RefreshFooterAndIssues();
            OnBufferChanged?.Invoke();
        }

        /// <summary>
        /// 경로가 일치하고 미저장 인라인 버퍼가 있을 때 최신 편집 문자열을 반환합니다.
        /// </summary>
        public bool TryGetUnsavedBuffer(string candidatePath, out string text)
        {
            text = null;
            if (!_isDirty || string.IsNullOrEmpty(_filePath) || string.IsNullOrEmpty(candidatePath))
            {
                return false;
            }

            if (PathsEqual(_filePath, candidatePath))
            {
                text = _currentText;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 인라인 Lua 버퍼를 검증 후 디스크에 저장합니다.
        /// Error 심각도 린트 이슈가 있으면 저장을 차단하고 errorMessage를 반환합니다.
        /// </summary>
        public bool TrySave(out string errorMessage, bool skipExternalConfirm = false)
        {
            errorMessage = null;
            if (_isReadOnly)
            {
                errorMessage = "하위 레이어(읽기 전용) Lua 파일은 인라인으로 저장할 수 없습니다.";
                return false;
            }

            if (string.IsNullOrEmpty(_filePath))
            {
                errorMessage = "저장할 Lua 파일 경로가 지정되지 않았습니다.";
                return false;
            }

            RunLint();
            if (HasLintErrors)
            {
                var errMsgs = new List<string>();
                for (int i = 0; i < _currentIssues.Count; i++)
                {
                    if (_currentIssues[i].Severity == ValidationSeverity.Error)
                    {
                        errMsgs.Add(_currentIssues[i].Message);
                    }
                }
                errorMessage = "Lua 정적 린트 오류를 수정해야 저장할 수 있습니다:\n\n" + string.Join("\n", errMsgs);
                RefreshAllUI();
                return false;
            }

            if (!skipExternalConfirm && HasExternalModificationOnDisk())
            {
                if (!EditorUtility.DisplayDialog(
                    "외부 파일 수정 감지 (Lua)",
                    $"'{Path.GetFileName(_filePath)}' 파일이 외부에서 수정되었습니다.\n현재 인라인 편집 내용으로 덮어쓰시겠습니까?",
                    "덮어쓰기",
                    "취소"))
                {
                    _hasExternalConflict = true;
                    RefreshHeaderState();
                    return false;
                }
            }

            string normalized = NormalizeLineEndings(_currentText);
            _repo.FileSystem.WriteAllText(_filePath, normalized);
            _fileExists = true;
            _savedText = normalized;
            _currentText = normalized;
            _isDirty = false;
            _hasExternalConflict = false;
            _lastLoadedWriteTimeUtc = _repo.FileSystem.GetLastWriteTimeUtc(_filePath);
            _repo.LuaDrafts.RemoveDraft(_filePath);

            _repo.RefreshLuaScriptIndices();
            RefreshAllUI();
            OnScriptSaved?.Invoke(_filePath);
            OnStatusNotification?.Invoke($"Lua 저장 완료: {Path.GetFileName(_filePath)}");
            return true;
        }

        /// <summary>
        /// 디스크에서 최신 Lua 내용을 다시 읽어와 인라인 버퍼를 초기화합니다.
        /// </summary>
        public void ReloadFromDisk()
        {
            _hasExternalConflict = false;
            _fileExists = !string.IsNullOrEmpty(_filePath) && _repo.FileSystem.FileExists(_filePath);
            if (_fileExists)
            {
                _savedText = NormalizeLineEndings(_repo.FileSystem.ReadAllText(_filePath));
                _lastLoadedWriteTimeUtc = _repo.FileSystem.GetLastWriteTimeUtc(_filePath);
            }
            else
            {
                _savedText = string.Empty;
                _lastLoadedWriteTimeUtc = DateTime.MinValue;
            }

            _currentText = _savedText;
            _isDirty = false;
            if (!string.IsNullOrEmpty(_filePath))
            {
                _repo.LuaDrafts.RemoveDraft(_filePath);
            }
            RefreshAllUI();
            OnBufferChanged?.Invoke();
        }

        /// <summary>
        /// 에디터 창 포커스 복귀 시 외부 수정·생성·삭제 여부를 감지합니다.
        /// 미수정(clean) 상태면 자동으로 최신 디스크 내용을 반영하고, 미저장 편집 중이면 충돌 배너를 표시하고 true를 반환합니다.
        /// </summary>
        public bool CheckExternalModification()
        {
            if (string.IsNullOrEmpty(_filePath))
            {
                return false;
            }

            bool diskExists = _repo.FileSystem.FileExists(_filePath);

            // 1. 외부에서 파일이 신규 생성되거나 삭제된 경우 감지
            if (diskExists != _fileExists)
            {
                if (!_isDirty)
                {
                    ReloadFromDisk();
                    return false;
                }

                _hasExternalConflict = true;
                RefreshHeaderState();
                return true;
            }

            if (!_fileExists)
            {
                return false;
            }

            if (!HasExternalModificationOnDisk())
            {
                return false;
            }

            if (!_isDirty)
            {
                ReloadFromDisk();
                return false;
            }

            _hasExternalConflict = true;
            RefreshHeaderState();
            return true;
        }

        /// <summary>
        /// 지정한 1-based 라인으로 포커스를 이동하고 해당 줄을 선택 강조합니다.
        /// </summary>
        public void FocusLine(int lineNumber)
        {
            if (!_fileExists || _codeField == null) return;

            int targetLine = Math.Max(1, lineNumber);
            _lastFocusedLine = targetLine;
            string text = _codeField.value ?? string.Empty;

            int currentLine = 1;
            int lineStart = 0;
            for (int i = 0; i < text.Length && currentLine < targetLine; i++)
            {
                if (text[i] == '\n')
                {
                    currentLine++;
                    lineStart = i + 1;
                }
            }

            int lineEnd = lineStart;
            while (lineEnd < text.Length && text[lineEnd] != '\n')
            {
                lineEnd++;
            }

            _codeField.Focus();
            _codeField.SelectRange(lineStart, lineEnd);
        }

        public static int? TryExtractLineNumber(string fieldKey)
        {
            if (string.IsNullOrEmpty(fieldKey)) return null;
            int marker = fieldKey.LastIndexOf(":L", StringComparison.Ordinal);
            if (marker < 0 || marker + 2 >= fieldKey.Length) return null;
            if (int.TryParse(fieldKey.Substring(marker + 2), out int line) && line > 0)
            {
                return line;
            }
            return null;
        }

        public static string StripLineSuffix(string fieldKey)
        {
            if (string.IsNullOrEmpty(fieldKey)) return string.Empty;
            int marker = fieldKey.LastIndexOf(":L", StringComparison.Ordinal);
            if (marker >= 0 && marker + 2 < fieldKey.Length && int.TryParse(fieldKey.Substring(marker + 2), out _))
            {
                return fieldKey.Substring(0, marker);
            }
            return fieldKey;
        }

        private void BuildShell()
        {
            // 상단 툴바
            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-lua-header");

            _pathLabel = new Label("Lua 미연결");
            _pathLabel.AddToClassList("mce-lua-path");
            headerRow.Add(_pathLabel);

            _dirtyBadge = new Label("* 미저장");
            _dirtyBadge.AddToClassList("mce-badge");
            _dirtyBadge.AddToClassList("mce-badge-dirty");
            headerRow.Add(_dirtyBadge);

            _lintBadge = new Label("린트 통과");
            _lintBadge.AddToClassList("mce-badge");
            _lintBadge.AddToClassList("mce-badge-modonly");
            headerRow.Add(_lintBadge);

            _externalBadge = new Label("외부 변경됨");
            _externalBadge.AddToClassList("mce-badge");
            _externalBadge.AddToClassList("mce-badge-shadowed");
            headerRow.Add(_externalBadge);

            var spacer = new VisualElement { style = { flexGrow = 1 } };
            headerRow.Add(spacer);

            _saveBtn = new Button(HandleSaveClicked) { text = "Lua 저장" };
            _saveBtn.AddToClassList("mce-primary-btn");
            _saveBtn.AddToClassList("mce-compact-btn");
            headerRow.Add(_saveBtn);

            _revertBtn = new Button(HandleRevertClicked) { text = "되돌리기" };
            _revertBtn.AddToClassList("mce-compact-btn");
            _revertBtn.style.marginLeft = 4;
            headerRow.Add(_revertBtn);

            _openExternalBtn = new Button(HandleOpenExternalClicked) { text = "외부 열기" };
            _openExternalBtn.AddToClassList("mce-compact-btn");
            _openExternalBtn.style.marginLeft = 4;
            headerRow.Add(_openExternalBtn);

            Add(headerRow);

            // 외부 수정 충돌 배너
            _externalBanner = new VisualElement();
            _externalBanner.AddToClassList("mce-notice-box");
            _externalBanner.style.flexDirection = FlexDirection.Row;
            _externalBanner.style.alignItems = Align.Center;
            _externalBanner.Add(new Label("외부 에디터에서 이 Lua 파일이 수정되었습니다.") { style = { flexGrow = 1 } });
            var reloadExtBtn = new Button(ReloadFromDisk) { text = "디스크 다시 불러오기" };
            reloadExtBtn.AddToClassList("mce-compact-btn");
            _externalBanner.Add(reloadExtBtn);
            Add(_externalBanner);

            // 파일 없음 플레이스홀더
            _missingContainer = new VisualElement();
            _missingContainer.AddToClassList("mce-lua-missing-box");
            var missingRow = new VisualElement();
            missingRow.AddToClassList("mce-row");
            missingRow.style.marginBottom = 0;
            missingRow.Add(new Label("대응 Lua 파일이 디스크에 아직 없습니다.") { style = { flexGrow = 1 } });
            var createScaffoldBtn = new Button(HandleCreateScaffoldClicked) { name = "btn-create-lua-scaffold", text = "최소 템플릿 생성" };
            createScaffoldBtn.AddToClassList("mce-primary-btn");
            missingRow.Add(createScaffoldBtn);
            _missingContainer.Add(missingRow);
            Add(_missingContainer);

            // 본문 편집 영역
            _editorContainer = new VisualElement();
            _codeField = new TextField
            {
                multiline = true,
                name = "lua-inline-code-field"
            };
            _codeField.AddToClassList("mce-lua-code-field");
            _codeField.RegisterValueChangedCallback(evt =>
            {
                ApplyBufferText(NormalizeLineEndings(evt.newValue ?? string.Empty));
            });
            _editorContainer.Add(_codeField);

            _metaFooterLabel = new Label();
            _metaFooterLabel.AddToClassList("mce-muted");
            _metaFooterLabel.style.marginTop = 3;
            _editorContainer.Add(_metaFooterLabel);

            _inlineIssuesContainer = new VisualElement();
            _inlineIssuesContainer.AddToClassList("mce-lua-issues-box");
            _editorContainer.Add(_inlineIssuesContainer);

            Add(_editorContainer);
        }

        private void RefreshAllUI()
        {
            RunLint();

            string displayName = string.IsNullOrEmpty(_filePath) ? "(경로 미지정)" : Path.GetFileName(_filePath);
            _pathLabel.text = _isReadOnly ? $"{displayName} (읽기 전용)" : displayName;
            _pathLabel.tooltip = _filePath;

            _missingContainer.style.display = _fileExists ? DisplayStyle.None : DisplayStyle.Flex;
            _editorContainer.style.display = _fileExists ? DisplayStyle.Flex : DisplayStyle.None;

            Button createBtn = _missingContainer.Q<Button>("btn-create-lua-scaffold");
            if (createBtn != null)
            {
                createBtn.SetEnabled(!_isReadOnly && _scaffoldTemplateBuilder != null && !string.IsNullOrEmpty(_filePath));
            }

            if (_fileExists)
            {
                _codeField.isReadOnly = _isReadOnly;
                _codeField.SetValueWithoutNotify(_currentText);
            }

            RefreshHeaderState();
            RefreshFooterAndIssues();
        }

        private void RefreshHeaderState()
        {
            _dirtyBadge.style.display = _isDirty ? DisplayStyle.Flex : DisplayStyle.None;
            _externalBadge.style.display = _hasExternalConflict ? DisplayStyle.Flex : DisplayStyle.None;
            _externalBanner.style.display = _hasExternalConflict ? DisplayStyle.Flex : DisplayStyle.None;

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < _currentIssues.Count; i++)
            {
                if (_currentIssues[i].Severity == ValidationSeverity.Error) errCount++;
                else if (_currentIssues[i].Severity == ValidationSeverity.Warning) warnCount++;
            }

            _lintBadge.RemoveFromClassList("mce-badge-modonly");
            _lintBadge.RemoveFromClassList("mce-badge-warn");
            _lintBadge.RemoveFromClassList("mce-badge-error");
            _lintBadge.RemoveFromClassList("mce-badge-info");

            if (!_fileExists)
            {
                _lintBadge.text = "Lua 없음";
                _lintBadge.AddToClassList("mce-badge-info");
            }
            else if (errCount > 0)
            {
                _lintBadge.text = $"오류 {errCount}" + (warnCount > 0 ? $" / 경고 {warnCount}" : string.Empty);
                _lintBadge.AddToClassList("mce-badge-error");
            }
            else if (warnCount > 0)
            {
                _lintBadge.text = $"경고 {warnCount}";
                _lintBadge.AddToClassList("mce-badge-warn");
            }
            else
            {
                _lintBadge.text = "린트 통과";
                _lintBadge.AddToClassList("mce-badge-modonly");
            }

            _saveBtn.SetEnabled(!_isReadOnly && _fileExists && _isDirty);
            _revertBtn.SetEnabled(_fileExists && (_isDirty || _hasExternalConflict));
            _openExternalBtn.SetEnabled(_fileExists);
        }

        private void RefreshFooterAndIssues()
        {
            if (!_fileExists) return;

            int lineCount = string.IsNullOrEmpty(_currentText) ? 0 : _currentText.Split('\n').Length;
            _metaFooterLabel.text = $"{lineCount}줄  |  정적 린트(실행 없음): Error=저장 차단 · Warning=경고 표시  |  복잡한 편집은 '외부 열기' 사용";

            _inlineIssuesContainer.Clear();
            if (_currentIssues.Count == 0)
            {
                _inlineIssuesContainer.style.display = DisplayStyle.None;
                return;
            }

            _inlineIssuesContainer.style.display = DisplayStyle.Flex;
            for (int i = 0; i < _currentIssues.Count; i++)
            {
                ValidationIssue issue = _currentIssues[i];
                var row = new VisualElement();
                row.AddToClassList("mce-validation-row");

                var badge = new Label(issue.Severity == ValidationSeverity.Error ? "ERR" : "WARN");
                badge.AddToClassList("mce-badge");
                badge.AddToClassList(issue.Severity == ValidationSeverity.Error ? "mce-badge-error" : "mce-badge-warn");
                badge.style.minWidth = 42;
                badge.style.marginRight = 6;
                row.Add(badge);

                var msg = new Label(issue.Message);
                msg.style.flexGrow = 1;
                msg.style.whiteSpace = WhiteSpace.Normal;
                msg.style.fontSize = 11;
                row.Add(msg);

                if (issue.LineNumber.HasValue)
                {
                    int targetLine = issue.LineNumber.Value;
                    var jumpBtn = new Button(() => FocusLine(targetLine)) { text = $"L{targetLine}" };
                    jumpBtn.AddToClassList("mce-compact-btn");
                    jumpBtn.style.marginLeft = 4;
                    row.Add(jumpBtn);
                }

                _inlineIssuesContainer.Add(row);
            }
        }

        private void RunLint()
        {
            if (!_fileExists && !_isDirty)
            {
                _currentIssues = new List<ValidationIssue>();
                return;
            }

            _currentIssues = _linter.Lint(_currentText, _lintContext);
        }

        private void HandleSaveClicked()
        {
            if (!TrySave(out string errorMsg))
            {
                if (!string.IsNullOrEmpty(errorMsg))
                {
                    EditorUtility.DisplayDialog("Lua 저장 차단", errorMsg, "확인");
                }
            }
        }

        private void HandleRevertClicked()
        {
            if (_isDirty && !EditorUtility.DisplayDialog("Lua 변경 되돌리기", "저장하지 않은 인라인 Lua 수정 사항을 버리고 디스크 내용으로 되돌리시겠습니까?", "되돌리기", "취소"))
            {
                return;
            }

            ReloadFromDisk();
        }

        private void HandleOpenExternalClicked()
        {
            if (!_fileExists || string.IsNullOrEmpty(_filePath)) return;
            InternalEditorUtility.OpenFileAtLineExternal(_filePath, Math.Max(1, _lastFocusedLine));
        }

        private void HandleCreateScaffoldClicked()
        {
            if (_isReadOnly || _scaffoldTemplateBuilder == null || string.IsNullOrEmpty(_filePath)) return;

            string template = NormalizeLineEndings(_scaffoldTemplateBuilder());
            _repo.FileSystem.WriteAllText(_filePath, template);
            _fileExists = true;
            _savedText = template;
            _currentText = template;
            _isDirty = false;
            _hasExternalConflict = false;
            _lastLoadedWriteTimeUtc = _repo.FileSystem.GetLastWriteTimeUtc(_filePath);
            _repo.LuaDrafts.RemoveDraft(_filePath);

            _repo.RefreshLuaScriptIndices();
            RefreshAllUI();
            OnScriptSaved?.Invoke(_filePath);
            OnStatusNotification?.Invoke($"최소 Lua 템플릿 생성 완료: {Path.GetFileName(_filePath)}");
        }

        private bool HasExternalModificationOnDisk()
        {
            if (!_fileExists || string.IsNullOrEmpty(_filePath) || !_repo.FileSystem.FileExists(_filePath))
            {
                return false;
            }

            DateTime diskTime = _repo.FileSystem.GetLastWriteTimeUtc(_filePath);
            return diskTime > _lastLoadedWriteTimeUtc.AddSeconds(1);
        }

        private static string NormalizeLineEndings(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n");
        }

        private static bool PathsEqual(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
