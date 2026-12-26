using System;
using System.Collections.Generic;
using System.Linq;
using Project109.ModContentEditor.Core.Preview;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.UI.Controls;
using UnityEditorInternal;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// Dialogue 탭 우측 '노드 편집' 인스펙터 컨트롤러입니다.
    /// nodeID 변경 시 대화 내부 참조 자동 동기화, speakerName 자동완성(Dialogues+Enemies),
    /// lines[]/choices[] 편집, Choice Lua 외부 열기 및 누락 스캐폴드 생성을 담당합니다.
    /// </summary>
    public sealed class DialogueNodeInspectorController
    {
        private const string EndChoiceOptionLabel = "(종료: \"\")";

        private readonly ModWorkspaceRepository _repo;
        private readonly ModLuaStaticLinter _luaLinter;
        private readonly ScrollView _root;

        private ModRecord<DialogueData> _record;
        private int _selectedNodeIndex = -1;
        private bool _isReadOnly;

        private readonly Dictionary<int, InlineLuaEditorElement> _choiceLuaEditors = new Dictionary<int, InlineLuaEditorElement>();
        private readonly Dictionary<int, VisualElement> _choiceLuaContainers = new Dictionary<int, VisualElement>();
        private readonly Dictionary<int, Button> _choiceLuaToggleButtons = new Dictionary<int, Button>();
        private readonly HashSet<int> _expandedChoiceLuaIndices = new HashSet<int>();

        public VisualElement Root => _root;

        public event Action<bool> OnNodeModified; // bool rebuildGraph
        public event Action OnLuaBufferChanged;
        public event Action<string, string> OnNodeIdRenamed; // oldId, newId
        public event Action<int> OnRequestPreviewFromNode;
        public event Action<int> OnRequestDuplicateNode;
        public event Action<int> OnRequestDeleteNode;
        public event Action<string> OnStatusNotification;

        public DialogueNodeInspectorController(ModWorkspaceRepository repo, ModLuaStaticLinter luaLinter = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _luaLinter = luaLinter ?? new ModLuaStaticLinter(_repo);
            _root = new ScrollView();
            _root.AddToClassList("mce-dg-inspector-scroll");
        }

        public bool HasUnsavedLuaChanges
        {
            get
            {
                foreach (var editor in _choiceLuaEditors.Values)
                {
                    if (editor != null && editor.HasUnsavedChanges) return true;
                }
                return false;
            }
        }

        public bool TryGetUnsavedLuaBuffer(string path, out string text)
        {
            text = null;
            foreach (var editor in _choiceLuaEditors.Values)
            {
                if (editor != null && editor.TryGetUnsavedBuffer(path, out text))
                {
                    return true;
                }
            }
            return false;
        }

        public bool TrySaveDirtyLua(out string errorMessage)
        {
            errorMessage = null;
            foreach (var editor in _choiceLuaEditors.Values)
            {
                if (editor != null && editor.HasUnsavedChanges)
                {
                    if (!editor.TrySave(out errorMessage))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        public bool CheckExternalLuaModification()
        {
            bool hasConflict = false;
            foreach (var editor in _choiceLuaEditors.Values)
            {
                if (editor != null && editor.CheckExternalModification())
                {
                    hasConflict = true;
                }
            }
            return hasConflict;
        }

        public void FocusChoiceLua(int choiceIndex, int? lineNumber)
        {
            _expandedChoiceLuaIndices.Add(choiceIndex);
            if (_choiceLuaContainers.TryGetValue(choiceIndex, out VisualElement host) && host != null)
            {
                host.style.display = DisplayStyle.Flex;
            }
            if (_choiceLuaToggleButtons.TryGetValue(choiceIndex, out Button toggleBtn) && toggleBtn != null)
            {
                toggleBtn.text = "인라인 ▲";
            }

            if (_choiceLuaEditors.TryGetValue(choiceIndex, out InlineLuaEditorElement editor) && editor != null)
            {
                editor.FocusLine(lineNumber ?? 1);
            }
        }

        public void Bind(ModRecord<DialogueData> record, int selectedNodeIndex)
        {
            bool changedTarget = !ReferenceEquals(_record, record) || _selectedNodeIndex != selectedNodeIndex;
            _record = record;
            _selectedNodeIndex = selectedNodeIndex;
            _isReadOnly = record == null || record.IsReadOnlyFromLowerLayer;
            if (changedTarget)
            {
                _expandedChoiceLuaIndices.Clear();
            }

            RebuildUI();
        }

        public void RenameSelectedNodeId(string rawNewId)
        {
            if (_isReadOnly || _record == null || _record.Data == null || _record.Data.nodes == null) return;
            if (_selectedNodeIndex < 0 || _selectedNodeIndex >= _record.Data.nodes.Count) return;

            DialogueData dialogue = _record.Data;
            DialogueNode node = dialogue.nodes[_selectedNodeIndex];
            if (node == null) return;

            string oldId = node.nodeID ?? string.Empty;
            string newId = (rawNewId ?? string.Empty).Trim();
            if (string.Equals(oldId, newId, StringComparison.Ordinal)) return;

            node.nodeID = newId;
            SyncInternalNodeIdReferences(dialogue, oldId, newId);
            OnNodeIdRenamed?.Invoke(oldId, newId);
            OnNodeModified?.Invoke(true);
            RebuildUI();
        }

        public void SetSelectedNodeAsStart()
        {
            if (_isReadOnly || _record == null || _record.Data == null || _record.Data.nodes == null) return;
            if (_selectedNodeIndex < 0 || _selectedNodeIndex >= _record.Data.nodes.Count) return;

            DialogueData dialogue = _record.Data;
            DialogueNode node = dialogue.nodes[_selectedNodeIndex];
            if (node == null || string.IsNullOrWhiteSpace(node.nodeID)) return;

            dialogue.startNodeID = node.nodeID;
            OnNodeModified?.Invoke(true);
            RebuildUI();
        }

        private void RebuildUI()
        {
            _root.Clear();
            _choiceLuaEditors.Clear();
            _choiceLuaContainers.Clear();
            _choiceLuaToggleButtons.Clear();

            if (_record == null || _record.Data == null)
            {
                var empty = new Label("편집할 다이얼로그를 선택하세요.");
                empty.AddToClassList("mce-empty-state");
                _root.Add(empty);
                return;
            }

            DialogueData dialogue = _record.Data;
            if (dialogue.nodes == null || _selectedNodeIndex < 0 || _selectedNodeIndex >= dialogue.nodes.Count)
            {
                var hint = new Label("중앙 그래프에서 노드를 클릭해 편집하거나\n'+ 노드 추가' 버튼으로 새 노드를 생성하세요.");
                hint.AddToClassList("mce-empty-state");
                hint.style.whiteSpace = WhiteSpace.Normal;
                _root.Add(hint);
                return;
            }

            DialogueNode node = dialogue.nodes[_selectedNodeIndex];
            if (node == null) return;

            BuildNodeBasicSection(dialogue, node);
            BuildLinesSection(node);
            BuildChoicesSection(dialogue, node);
        }

        private void BuildNodeBasicSection(DialogueData dialogue, DialogueNode node)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var header = new Label("노드 기본 정보");
            header.AddToClassList("mce-section-header");
            section.Add(header);

            // nodeID + 네이밍 권장 안내
            var nodeIdField = new TextField("nodeID") { value = node.nodeID ?? string.Empty, isDelayed = true };
            nodeIdField.SetEnabled(!_isReadOnly);
            nodeIdField.RegisterValueChangedCallback(evt => RenameSelectedNodeId(evt.newValue));
            section.Add(nodeIdField);

            var namingHint = new Label("권장 네이밍: UPPER_SNAKE_CASE (예: START, ACCEPT_END, USED — 강제 차단 없음)");
            namingHint.AddToClassList("mce-muted");
            namingHint.style.marginBottom = 6;
            namingHint.style.whiteSpace = WhiteSpace.Normal;
            section.Add(namingHint);

            // 빠른 액션 버튼 행
            var actionRow = new VisualElement();
            actionRow.AddToClassList("mce-row-wrap");

            bool isStart = !string.IsNullOrEmpty(node.nodeID) &&
                           string.Equals(dialogue.startNodeID, node.nodeID, StringComparison.Ordinal);

            var setStartBtn = new Button(SetSelectedNodeAsStart)
            {
                text = isStart ? "★ 현재 START 노드" : "START 노드로 지정"
            };
            setStartBtn.SetEnabled(!_isReadOnly && !isStart && !string.IsNullOrWhiteSpace(node.nodeID));
            setStartBtn.style.marginRight = 4;
            actionRow.Add(setStartBtn);

            var previewBtn = new Button(() => OnRequestPreviewFromNode?.Invoke(_selectedNodeIndex))
            {
                text = "이 노드에서 프리뷰"
            };
            previewBtn.AddToClassList("mce-primary-btn");
            previewBtn.style.marginRight = 4;
            actionRow.Add(previewBtn);

            var dupBtn = new Button(() => OnRequestDuplicateNode?.Invoke(_selectedNodeIndex)) { text = "노드 복제" };
            dupBtn.SetEnabled(!_isReadOnly);
            dupBtn.style.marginRight = 4;
            actionRow.Add(dupBtn);

            var delBtn = new Button(() => OnRequestDeleteNode?.Invoke(_selectedNodeIndex)) { text = "노드 삭제" };
            delBtn.AddToClassList("mce-danger-btn");
            delBtn.SetEnabled(!_isReadOnly);
            actionRow.Add(delBtn);

            section.Add(actionRow);

            // speakerName + 자동완성(Dialogues 화자 + Enemies)
            List<string> knownSpeakers = _repo.CollectKnownSpeakerNames();

            var speakerRow = new VisualElement();
            speakerRow.AddToClassList("mce-row");

            var speakerField = new TextField("speakerName") { value = node.speakerName ?? string.Empty };
            speakerField.style.flexGrow = 1;
            speakerField.SetEnabled(!_isReadOnly);
            speakerRow.Add(speakerField);

            var speakerSideBadge = new Label();
            speakerSideBadge.AddToClassList("mce-badge");
            UpdateSpeakerSideBadge(speakerSideBadge, node.speakerName);
            speakerRow.Add(speakerSideBadge);

            section.Add(speakerRow);

            // 화자 빠른 선택 드롭다운 + 입력 필터 자동완성 칩
            var suggestContainer = new VisualElement();
            suggestContainer.AddToClassList("mce-row-wrap");
            suggestContainer.style.marginTop = 2;

            var dropdownChoices = new List<string> { "(기존 화자에서 선택...)" };
            dropdownChoices.AddRange(knownSpeakers);

            var speakerPicker = new DropdownField("화자 선택", dropdownChoices, 0);
            speakerPicker.SetEnabled(!_isReadOnly);
            speakerPicker.RegisterValueChangedCallback(evt =>
            {
                if (speakerPicker.index <= 0) return;
                string picked = evt.newValue;
                speakerPicker.SetValueWithoutNotify(dropdownChoices[0]);
                node.speakerName = picked;
                speakerField.SetValueWithoutNotify(picked);
                UpdateSpeakerSideBadge(speakerSideBadge, picked);
                RefreshSpeakerChips(suggestContainer, knownSpeakers, picked, speakerField, speakerSideBadge, node);
                OnNodeModified?.Invoke(true);
            });
            section.Add(speakerPicker);
            section.Add(suggestContainer);

            speakerField.RegisterValueChangedCallback(evt =>
            {
                node.speakerName = evt.newValue ?? string.Empty;
                UpdateSpeakerSideBadge(speakerSideBadge, node.speakerName);
                RefreshSpeakerChips(suggestContainer, knownSpeakers, node.speakerName, speakerField, speakerSideBadge, node);
                OnNodeModified?.Invoke(true);
            });

            RefreshSpeakerChips(suggestContainer, knownSpeakers, node.speakerName, speakerField, speakerSideBadge, node);

            _root.Add(section);
        }

        private void RefreshSpeakerChips(
            VisualElement container,
            List<string> knownSpeakers,
            string currentText,
            TextField speakerField,
            Label sideBadge,
            DialogueNode node)
        {
            container.Clear();
            if (_isReadOnly) return;

            string filter = (currentText ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(filter)) return;

            var matches = knownSpeakers
                .Where(s => !string.Equals(s, filter, StringComparison.Ordinal) &&
                            s.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(6)
                .ToList();

            for (int i = 0; i < matches.Count; i++)
            {
                string suggestion = matches[i];
                var chip = new Button(() =>
                {
                    node.speakerName = suggestion;
                    speakerField.SetValueWithoutNotify(suggestion);
                    UpdateSpeakerSideBadge(sideBadge, suggestion);
                    container.Clear();
                    OnNodeModified?.Invoke(true);
                })
                { text = suggestion };
                chip.AddToClassList("mce-chip");
                container.Add(chip);
            }
        }

        private void BuildLinesSection(DialogueNode node)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-row");

            int count = node.lines != null ? node.lines.Count : 0;
            var header = new Label($"대사 지문 (lines: {count}줄)");
            header.AddToClassList("mce-section-header");
            header.style.flexGrow = 1;
            header.style.marginBottom = 0;
            headerRow.Add(header);

            var addLineBtn = new Button(() =>
            {
                if (node.lines == null) node.lines = new List<string>();
                node.lines.Add(string.Empty);
                OnNodeModified?.Invoke(true);
                RebuildUI();
            })
            { text = "+ 대사 추가" };
            addLineBtn.SetEnabled(!_isReadOnly);
            headerRow.Add(addLineBtn);
            section.Add(headerRow);

            if (node.lines == null || node.lines.Count == 0)
            {
                var warn = new Label("대사(lines[])가 비어 있습니다. 검증 경고가 발생합니다.");
                warn.AddToClassList("mce-notice-box");
                section.Add(warn);
            }
            else
            {
                for (int i = 0; i < node.lines.Count; i++)
                {
                    int lineIdx = i;
                    var card = new VisualElement();
                    card.AddToClassList("mce-subcard");

                    var topRow = new VisualElement();
                    topRow.AddToClassList("mce-row");

                    var idxLabel = new Label($"대사 #{lineIdx + 1}");
                    idxLabel.AddToClassList("mce-muted");
                    idxLabel.style.flexGrow = 1;
                    topRow.Add(idxLabel);

                    var upBtn = new Button(() => MoveItem(node.lines, lineIdx, -1)) { text = "▲" };
                    upBtn.AddToClassList("mce-compact-btn");
                    upBtn.SetEnabled(!_isReadOnly && lineIdx > 0);
                    topRow.Add(upBtn);

                    var downBtn = new Button(() => MoveItem(node.lines, lineIdx, 1)) { text = "▼" };
                    downBtn.AddToClassList("mce-compact-btn");
                    downBtn.style.marginLeft = 2;
                    downBtn.SetEnabled(!_isReadOnly && lineIdx < node.lines.Count - 1);
                    topRow.Add(downBtn);

                    var removeBtn = new Button(() =>
                    {
                        node.lines.RemoveAt(lineIdx);
                        OnNodeModified?.Invoke(true);
                        RebuildUI();
                    })
                    { text = "✕" };
                    removeBtn.AddToClassList("mce-compact-btn");
                    removeBtn.AddToClassList("mce-danger-btn");
                    removeBtn.style.marginLeft = 4;
                    removeBtn.SetEnabled(!_isReadOnly);
                    topRow.Add(removeBtn);

                    card.Add(topRow);

                    var lineField = new TextField
                    {
                        value = node.lines[lineIdx] ?? string.Empty,
                        multiline = true
                    };
                    lineField.AddToClassList("mce-dg-multiline-field");
                    lineField.SetEnabled(!_isReadOnly);
                    lineField.RegisterValueChangedCallback(evt =>
                    {
                        node.lines[lineIdx] = evt.newValue ?? string.Empty;
                        OnNodeModified?.Invoke(lineIdx == 0);
                    });
                    card.Add(lineField);

                    section.Add(card);
                }
            }

            _root.Add(section);
        }

        private void BuildChoicesSection(DialogueData dialogue, DialogueNode node)
        {
            var section = new VisualElement();
            section.AddToClassList("mce-section");

            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-row");

            int count = node.choices != null ? node.choices.Count : 0;
            var header = new Label($"선택지 (choices: {count}개)");
            header.AddToClassList("mce-section-header");
            header.style.flexGrow = 1;
            header.style.marginBottom = 0;
            headerRow.Add(header);

            var addChoiceBtn = new Button(() =>
            {
                if (node.choices == null) node.choices = new List<ChoiceData>();
                node.choices.Add(new ChoiceData
                {
                    description = "새 선택지",
                    nextNodeID = string.Empty,
                    luaScript = string.Empty
                });
                OnNodeModified?.Invoke(true);
                RebuildUI();
            })
            { text = "+ 선택지 추가" };
            addChoiceBtn.SetEnabled(!_isReadOnly);
            headerRow.Add(addChoiceBtn);
            section.Add(headerRow);

            List<string> allNodeIds = CollectAllNodeIds(dialogue);

            if (node.choices == null || node.choices.Count == 0)
            {
                var info = new Label("선택지가 0개인 유효 종료 노드입니다. 런타임에서는 \"대화를 끝마친다.\" 버튼이 자동 표시됩니다.");
                info.AddToClassList("mce-muted");
                info.style.whiteSpace = WhiteSpace.Normal;
                section.Add(info);
            }
            else
            {
                for (int i = 0; i < node.choices.Count; i++)
                {
                    int choiceIdx = i;
                    ChoiceData choice = node.choices[choiceIdx];
                    if (choice == null) continue;

                    var card = new VisualElement();
                    card.AddToClassList("mce-subcard");

                    var topRow = new VisualElement();
                    topRow.AddToClassList("mce-row");

                    var idxLabel = new Label($"선택지 #{choiceIdx + 1}");
                    idxLabel.AddToClassList("mce-muted");
                    idxLabel.style.flexGrow = 1;
                    topRow.Add(idxLabel);

                    var upBtn = new Button(() => MoveItem(node.choices, choiceIdx, -1)) { text = "▲" };
                    upBtn.AddToClassList("mce-compact-btn");
                    upBtn.SetEnabled(!_isReadOnly && choiceIdx > 0);
                    topRow.Add(upBtn);

                    var downBtn = new Button(() => MoveItem(node.choices, choiceIdx, 1)) { text = "▼" };
                    downBtn.AddToClassList("mce-compact-btn");
                    downBtn.style.marginLeft = 2;
                    downBtn.SetEnabled(!_isReadOnly && choiceIdx < node.choices.Count - 1);
                    topRow.Add(downBtn);

                    var removeBtn = new Button(() =>
                    {
                        node.choices.RemoveAt(choiceIdx);
                        OnNodeModified?.Invoke(true);
                        RebuildUI();
                    })
                    { text = "✕" };
                    removeBtn.AddToClassList("mce-compact-btn");
                    removeBtn.AddToClassList("mce-danger-btn");
                    removeBtn.style.marginLeft = 4;
                    removeBtn.SetEnabled(!_isReadOnly);
                    topRow.Add(removeBtn);

                    card.Add(topRow);

                    // description
                    var descField = new TextField("문구") { value = choice.description ?? string.Empty };
                    descField.SetEnabled(!_isReadOnly);
                    descField.RegisterValueChangedCallback(evt =>
                    {
                        choice.description = evt.newValue ?? string.Empty;
                        OnNodeModified?.Invoke(true);
                    });
                    card.Add(descField);

                    // nextNodeID: 빠른 드롭다운 + 직접 입력 필드
                    var nextOptions = new List<string> { EndChoiceOptionLabel };
                    nextOptions.AddRange(allNodeIds);

                    string currentNext = choice.nextNodeID ?? string.Empty;
                    int matchedIdx = string.IsNullOrEmpty(currentNext) ? 0 : nextOptions.IndexOf(currentNext);
                    if (matchedIdx < 0)
                    {
                        nextOptions.Add(currentNext);
                        matchedIdx = nextOptions.Count - 1;
                    }

                    var nextDropdown = new DropdownField("대상 노드", nextOptions, matchedIdx);
                    nextDropdown.SetEnabled(!_isReadOnly);

                    var nextTextField = new TextField("nextNodeID") { value = currentNext };
                    nextTextField.SetEnabled(!_isReadOnly);

                    nextDropdown.RegisterValueChangedCallback(evt =>
                    {
                        string mapped = string.Equals(evt.newValue, EndChoiceOptionLabel, StringComparison.Ordinal)
                            ? string.Empty
                            : evt.newValue;
                        choice.nextNodeID = mapped;
                        nextTextField.SetValueWithoutNotify(mapped);
                        OnNodeModified?.Invoke(true);
                    });

                    nextTextField.RegisterValueChangedCallback(evt =>
                    {
                        string val = (evt.newValue ?? string.Empty).Trim();
                        choice.nextNodeID = val;
                        string displayOpt = string.IsNullOrEmpty(val) ? EndChoiceOptionLabel : val;
                        if (nextOptions.Contains(displayOpt))
                        {
                            nextDropdown.SetValueWithoutNotify(displayOpt);
                        }
                        OnNodeModified?.Invoke(true);
                    });

                    card.Add(nextDropdown);
                    card.Add(nextTextField);

                    // luaScript + 인라인 편집 토글 + 외부 열기 / 누락 스캐폴드 생성 버튼
                    var luaRow = new VisualElement();
                    luaRow.AddToClassList("mce-row");

                    var luaField = new TextField("luaScript") { value = choice.luaScript ?? string.Empty };
                    luaField.style.flexGrow = 1;
                    luaField.SetEnabled(!_isReadOnly);
                    luaRow.Add(luaField);

                    var inlineToggleBtn = new Button { text = "인라인" };
                    inlineToggleBtn.AddToClassList("mce-compact-btn");
                    inlineToggleBtn.style.marginLeft = 4;
                    inlineToggleBtn.style.flexShrink = 0;
                    _choiceLuaToggleButtons[choiceIdx] = inlineToggleBtn;

                    var luaActionBtn = new Button();
                    luaActionBtn.style.marginLeft = 4;
                    luaActionBtn.style.flexShrink = 0;

                    var inlineHost = new VisualElement();
                    bool initiallyExpanded = _expandedChoiceLuaIndices.Contains(choiceIdx);
                    inlineHost.style.display = initiallyExpanded ? DisplayStyle.Flex : DisplayStyle.None;
                    _choiceLuaContainers[choiceIdx] = inlineHost;

                    var inlineEditor = new InlineLuaEditorElement(_repo, _luaLinter);
                    inlineEditor.OnBufferChanged += () => OnLuaBufferChanged?.Invoke();
                    inlineEditor.OnScriptSaved += _ =>
                    {
                        RefreshChoiceLuaControls();
                        OnLuaBufferChanged?.Invoke();
                    };
                    inlineEditor.OnStatusNotification += msg => OnStatusNotification?.Invoke(msg);
                    inlineHost.Add(inlineEditor);
                    _choiceLuaEditors[choiceIdx] = inlineEditor;

                    void BindInlineChoiceLua()
                    {
                        string raw = (choice.luaScript ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(raw))
                        {
                            inlineHost.style.display = DisplayStyle.None;
                            inlineEditor.Bind(string.Empty, false, _isReadOnly, new LuaLintContext { Kind = ModLuaScriptKind.Choice, ModId = _record.ModId, OwnerDialogue = dialogue }, null);
                            return;
                        }

                        string norm = ModContentValidator.NormalizeChoiceLuaScriptName(raw);
                        string luaPath = _repo.ResolveChoiceLuaPath(
                            _record.ModId,
                            norm,
                            out bool exists,
                            out bool isCaseMismatch,
                            out string actualBaseName,
                            out string resolvedModId);
                        bool isFromLowerLayer = exists &&
                                                !string.IsNullOrEmpty(resolvedModId) &&
                                                !string.Equals(resolvedModId, _record.ModId, StringComparison.OrdinalIgnoreCase);
                        bool effectiveReadOnly = _isReadOnly || isFromLowerLayer;
                        string nodeKey = !string.IsNullOrWhiteSpace(node.nodeID) ? $"node:{node.nodeID}" : $"nodes[{_selectedNodeIndex}]";
                        var lintCtx = new LuaLintContext
                        {
                            Kind = ModLuaScriptKind.Choice,
                            ModId = _record.ModId,
                            FieldKeyPrefix = $"{nodeKey}.choice[{choiceIdx}].luaScript",
                            ExpectedBaseName = norm,
                            ActualDiskBaseName = actualBaseName,
                            IsCaseMismatch = isCaseMismatch,
                            OwnerDialogue = dialogue
                        };

                        inlineEditor.Bind(
                            luaPath,
                            exists,
                            effectiveReadOnly,
                            lintCtx,
                            () => ModLuaScaffoldTemplates.BuildChoiceLuaTemplate(norm));
                    }

                    void RefreshChoiceLuaControls()
                    {
                        string raw = (choice.luaScript ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(raw))
                        {
                            luaActionBtn.text = "스캐폴드 생성";
                            luaActionBtn.SetEnabled(!_isReadOnly);
                            inlineToggleBtn.SetEnabled(false);
                            inlineHost.style.display = DisplayStyle.None;
                            return;
                        }

                        string norm = ModContentValidator.NormalizeChoiceLuaScriptName(raw);
                        _repo.ResolveChoiceLuaPath(_record.ModId, norm, out bool exists);
                        luaActionBtn.text = exists ? "외부 열기" : "생성 & 열기";
                        luaActionBtn.SetEnabled(exists || !_isReadOnly);
                        inlineToggleBtn.SetEnabled(true);
                        bool expanded = _expandedChoiceLuaIndices.Contains(choiceIdx);
                        inlineToggleBtn.text = expanded ? "인라인 ▲" : "인라인 ▼";
                        inlineHost.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;
                    }

                    inlineToggleBtn.clicked += () =>
                    {
                        if (_expandedChoiceLuaIndices.Contains(choiceIdx))
                        {
                            _expandedChoiceLuaIndices.Remove(choiceIdx);
                        }
                        else
                        {
                            _expandedChoiceLuaIndices.Add(choiceIdx);
                            if (string.IsNullOrEmpty(inlineEditor.FilePath))
                            {
                                BindInlineChoiceLua();
                            }
                        }
                        RefreshChoiceLuaControls();
                    };

                    luaActionBtn.clicked += () =>
                    {
                        string raw = (choice.luaScript ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(raw))
                        {
                            if (_isReadOnly) return;
                            string defaultName = $"{dialogue.dialogueID}_Choice{choiceIdx + 1}";
                            choice.luaScript = defaultName;
                            luaField.SetValueWithoutNotify(defaultName);
                            raw = defaultName;
                            OnNodeModified?.Invoke(true);
                        }

                        string norm = ModContentValidator.NormalizeChoiceLuaScriptName(raw);
                        if (string.IsNullOrEmpty(norm)) return;

                        string luaPath = _repo.ResolveChoiceLuaPath(_record.ModId, norm, out bool exists);
                        if (!exists)
                        {
                            if (_isReadOnly) return;
                            _repo.FileSystem.WriteAllText(luaPath, ModLuaScaffoldTemplates.BuildChoiceLuaTemplate(norm));
                            _repo.RefreshLuaScriptIndices();
                            OnStatusNotification?.Invoke($"Choice Lua 스캐폴드 생성: {norm}.lua");
                            OnNodeModified?.Invoke(false);
                        }

                        BindInlineChoiceLua();
                        RefreshChoiceLuaControls();
                        if (!string.IsNullOrEmpty(luaPath))
                        {
                            InternalEditorUtility.OpenFileAtLineExternal(luaPath, 1);
                        }
                    };

                    luaField.RegisterValueChangedCallback(evt =>
                    {
                        choice.luaScript = (evt.newValue ?? string.Empty).Trim();
                        BindInlineChoiceLua();
                        RefreshChoiceLuaControls();
                        OnNodeModified?.Invoke(true);
                    });

                    BindInlineChoiceLua();
                    RefreshChoiceLuaControls();
                    luaRow.Add(inlineToggleBtn);
                    luaRow.Add(luaActionBtn);
                    card.Add(luaRow);
                    card.Add(inlineHost);

                    section.Add(card);
                }
            }

            _root.Add(section);
        }

        private void MoveItem<T>(List<T> list, int index, int delta)
        {
            int target = index + delta;
            if (list == null || index < 0 || index >= list.Count || target < 0 || target >= list.Count) return;

            T item = list[index];
            list.RemoveAt(index);
            list.Insert(target, item);
            OnNodeModified?.Invoke(true);
            RebuildUI();
        }

        private static void SyncInternalNodeIdReferences(DialogueData dialogue, string oldId, string newId)
        {
            if (dialogue == null || string.IsNullOrWhiteSpace(oldId) || string.IsNullOrWhiteSpace(newId))
            {
                return;
            }

            if (string.Equals(dialogue.startNodeID, oldId, StringComparison.Ordinal))
            {
                dialogue.startNodeID = newId;
            }

            if (dialogue.nodes == null) return;
            for (int i = 0; i < dialogue.nodes.Count; i++)
            {
                DialogueNode n = dialogue.nodes[i];
                if (n == null || n.choices == null) continue;
                for (int c = 0; c < n.choices.Count; c++)
                {
                    ChoiceData ch = n.choices[c];
                    if (ch != null && string.Equals(ch.nextNodeID, oldId, StringComparison.Ordinal))
                    {
                        ch.nextNodeID = newId;
                    }
                }
            }
        }

        private static List<string> CollectAllNodeIds(DialogueData dialogue)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (dialogue == null || dialogue.nodes == null) return result;

            for (int i = 0; i < dialogue.nodes.Count; i++)
            {
                DialogueNode n = dialogue.nodes[i];
                if (n != null && !string.IsNullOrWhiteSpace(n.nodeID) && seen.Add(n.nodeID))
                {
                    result.Add(n.nodeID);
                }
            }

            return result;
        }

        private static void UpdateSpeakerSideBadge(Label badge, string speakerName)
        {
            if (badge == null) return;
            badge.RemoveFromClassList("mce-badge-info");
            badge.RemoveFromClassList("mce-badge-override");

            bool isPlayer = DialogueUI.IsPlayerSpeaker(speakerName);
            badge.text = isPlayer ? "좌측: 플레이어" : "우측: 상대 화자";
            badge.AddToClassList(isPlayer ? "mce-badge-info" : "mce-badge-override");
        }
    }
}
