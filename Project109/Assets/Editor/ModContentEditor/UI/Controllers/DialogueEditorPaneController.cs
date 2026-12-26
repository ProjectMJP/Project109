using System;
using System.Collections.Generic;
using System.Linq;
using Project109.ModContentEditor.Core.Dialogue;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using Project109.ModContentEditor.UI.Controls;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// Dialogue 탭의 중앙 GraphView + 우측 '노드 편집 | 프리뷰' 2분할 작업 공간을 총괄하는 컨트롤러입니다.
    /// 좌측 YAML 목록과 합쳐 3단 레이아웃을 구성하며, 프리뷰 진행 중에도 중앙 그래프를 동시에 표시합니다.
    /// </summary>
    public sealed class DialogueEditorPaneController : IDisposable
    {
        private enum RightSubTab
        {
            NodeInspector,
            Preview
        }

        private readonly ModWorkspaceRepository _repo;
        private readonly VisualElement _root;
        private readonly VisualElement _headerBar;
        private readonly DialogueGraphView _graphView;
        private readonly DialogueNodeInspectorController _nodeInspector;
        private readonly DialoguePreviewPlayerController _previewPlayer;

        private readonly Button _subTabInspectorBtn;
        private readonly Button _subTabPreviewBtn;
        private readonly VisualElement _rightContentHost;

        private ModRecord<DialogueData> _record;
        private int _selectedNodeIndex = -1;
        private RightSubTab _rightTab = RightSubTab.NodeInspector;

        public VisualElement Root => _root;

        public event Action OnDataModified;
        public event Action OnLuaBufferChanged;
        public event Action OnRequestCreateOverride;
        public event Action OnRequestRevertOverride;
        public event Action<string> OnStatusNotification;
        public event Action<string, string> OnRequestJumpToDialogueAndPreview;

        public DialogueEditorPaneController(ModWorkspaceRepository repo, ModLuaStaticLinter luaLinter = null)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));

            _root = new VisualElement();
            _root.AddToClassList("mce-dg-workspace");

            _headerBar = new VisualElement();
            _headerBar.AddToClassList("mce-dg-header-bar");
            _root.Add(_headerBar);

            // 중앙 GraphView | 우측 (노드 편집 / 프리뷰) 수평 분할
            var split = new TwoPaneSplitView(1, 390f, TwoPaneSplitViewOrientation.Horizontal);
            split.AddToClassList("mce-dg-inner-split");

            var centerContainer = new VisualElement();
            centerContainer.AddToClassList("mce-dg-center-pane");

            _graphView = new DialogueGraphView();
            _graphView.OnNodeSelected += HandleGraphNodeSelected;
            _graphView.OnGraphDataModified += HandleGraphDataModified;
            _graphView.OnRequestSetStartNode += HandleSetStartNode;
            _graphView.OnRequestPreviewFromNode += HandlePreviewFromNode;
            _graphView.OnRequestDuplicateNode += HandleDuplicateNode;
            _graphView.OnRequestDeleteNode += HandleDeleteNode;
            _graphView.OnRequestAddChoice += HandleAddChoiceToNode;
            _graphView.OnRequestCreateNodeAtPosition += pos => HandleCreateNodeAtPosition(pos);
            centerContainer.Add(_graphView);

            var rightContainer = new VisualElement();
            rightContainer.AddToClassList("mce-dg-right-pane");

            var subTabBar = new VisualElement();
            subTabBar.AddToClassList("mce-dg-subtab-bar");

            _subTabInspectorBtn = new Button(() => SwitchRightTab(RightSubTab.NodeInspector)) { text = "노드 편집" };
            _subTabInspectorBtn.AddToClassList("mce-tab-button");
            _subTabPreviewBtn = new Button(() => SwitchRightTab(RightSubTab.Preview)) { text = "프리뷰 (정적 테스트)" };
            _subTabPreviewBtn.AddToClassList("mce-tab-button");

            subTabBar.Add(_subTabInspectorBtn);
            subTabBar.Add(_subTabPreviewBtn);
            rightContainer.Add(subTabBar);

            _rightContentHost = new VisualElement();
            _rightContentHost.style.flexGrow = 1;
            _rightContentHost.style.minHeight = 0;
            rightContainer.Add(_rightContentHost);

            _nodeInspector = new DialogueNodeInspectorController(_repo, luaLinter);
            _nodeInspector.OnNodeModified += HandleInspectorNodeModified;
            _nodeInspector.OnLuaBufferChanged += () => OnLuaBufferChanged?.Invoke();
            _nodeInspector.OnNodeIdRenamed += (oldId, newId) => _graphView.RenameSessionPositionKey(oldId, newId);
            _nodeInspector.OnRequestPreviewFromNode += HandlePreviewFromNode;
            _nodeInspector.OnRequestDuplicateNode += HandleDuplicateNode;
            _nodeInspector.OnRequestDeleteNode += HandleDeleteNode;
            _nodeInspector.OnStatusNotification += msg => OnStatusNotification?.Invoke(msg);

            _previewPlayer = new DialoguePreviewPlayerController(_repo);
            _previewPlayer.OnPreviewStateChanged += session => _graphView.SetPreviewHighlight(session);
            _previewPlayer.OnRequestJumpToDialogueAndPreview += (dlgId, startNodeId) =>
                OnRequestJumpToDialogueAndPreview?.Invoke(dlgId, startNodeId);

            split.Add(centerContainer);
            split.Add(rightContainer);
            _root.Add(split);

            SwitchRightTab(RightSubTab.NodeInspector);
        }

        public void Bind(ModRecord<DialogueData> record, bool resetSessionPositions = true)
        {
            string prevSelectedNodeId = null;
            int prevSelectedIndex = _selectedNodeIndex;
            bool isSameRecord = ReferenceEquals(_record, record);
            if (!resetSessionPositions && isSameRecord &&
                _record?.Data?.nodes != null &&
                _selectedNodeIndex >= 0 && _selectedNodeIndex < _record.Data.nodes.Count)
            {
                prevSelectedNodeId = _record.Data.nodes[_selectedNodeIndex]?.nodeID;
            }

            _record = record;
            _selectedNodeIndex = -1;

            if (record != null && record.Data != null && record.Data.nodes != null && record.Data.nodes.Count > 0)
            {
                int preservedIdx = -1;
                if (!resetSessionPositions && isSameRecord)
                {
                    if (!string.IsNullOrEmpty(prevSelectedNodeId))
                    {
                        preservedIdx = record.Data.nodes.FindIndex(n =>
                            n != null && string.Equals(n.nodeID, prevSelectedNodeId, StringComparison.Ordinal));
                    }
                    if (preservedIdx < 0 && prevSelectedIndex >= 0 && prevSelectedIndex < record.Data.nodes.Count)
                    {
                        preservedIdx = prevSelectedIndex;
                    }
                }

                if (preservedIdx >= 0)
                {
                    _selectedNodeIndex = preservedIdx;
                }
                else
                {
                    int startIdx = record.Data.nodes.FindIndex(n =>
                        n != null && string.Equals(n.nodeID, record.Data.startNodeID, StringComparison.Ordinal));
                    _selectedNodeIndex = startIdx >= 0 ? startIdx : 0;
                }
            }

            BuildHeaderBar();
            _graphView.Bind(record, resetSessionPositions, _selectedNodeIndex);
            _nodeInspector.Bind(record, _selectedNodeIndex);

            if (_rightTab == RightSubTab.Preview)
            {
                _previewPlayer.Bind(record, GetSelectedNodeIdOrDefault(), autoStart: true);
            }
            else
            {
                _previewPlayer.ClearHighlightAndPause();
                _graphView.SetPreviewHighlight(null);
            }
        }

        public void PausePreview()
        {
            _previewPlayer?.ClearHighlightAndPause();
            _graphView?.SetPreviewHighlight(null);
        }

        public void OpenPreviewAtNode(string entryNodeId)
        {
            SwitchRightTab(RightSubTab.Preview);
            _previewPlayer.StartFromNode(string.IsNullOrWhiteSpace(entryNodeId) ? GetSelectedNodeIdOrDefault() : entryNodeId);
        }

        public bool HasUnsavedLuaChanges => _nodeInspector != null && _nodeInspector.HasUnsavedLuaChanges;

        public bool TryGetUnsavedLuaBuffer(string path, out string text)
        {
            text = null;
            return _nodeInspector != null && _nodeInspector.TryGetUnsavedLuaBuffer(path, out text);
        }

        public bool TrySaveDirtyLua(out string errorMessage)
        {
            errorMessage = null;
            return _nodeInspector == null || _nodeInspector.TrySaveDirtyLua(out errorMessage);
        }

        public bool CheckExternalLuaModification()
        {
            return _nodeInspector != null && _nodeInspector.CheckExternalLuaModification();
        }

        public void FocusField(string fieldKey)
        {
            if (string.IsNullOrEmpty(fieldKey) || _record == null || _record.Data == null) return;

            int? targetLine = InlineLuaEditorElement.TryExtractLineNumber(fieldKey);
            string baseKey = InlineLuaEditorElement.StripLineSuffix(fieldKey);

            int? targetChoiceIdx = TryExtractChoiceIndex(baseKey);
            bool focusLua = baseKey.EndsWith(".luaScript", StringComparison.OrdinalIgnoreCase) || targetLine.HasValue;

            if (baseKey.StartsWith("node:", StringComparison.Ordinal))
            {
                string rest = baseKey.Substring("node:".Length);
                int dotIdx = rest.IndexOf('.');
                string nodeId = dotIdx >= 0 ? rest.Substring(0, dotIdx) : rest;
                if (_rightTab != RightSubTab.NodeInspector)
                {
                    SwitchRightTab(RightSubTab.NodeInspector);
                }

                string curNodeId = (_record.Data.nodes != null &&
                                    _selectedNodeIndex >= 0 &&
                                    _selectedNodeIndex < _record.Data.nodes.Count)
                    ? _record.Data.nodes[_selectedNodeIndex]?.nodeID
                    : null;
                if (!string.Equals(curNodeId, nodeId, StringComparison.Ordinal))
                {
                    _graphView.SelectAndFrameNodeById(nodeId);
                }

                if (focusLua && targetChoiceIdx.HasValue)
                {
                    _nodeInspector.FocusChoiceLua(targetChoiceIdx.Value, targetLine);
                }
            }
            else if (baseKey.StartsWith("nodes[", StringComparison.Ordinal))
            {
                int closeBracket = baseKey.IndexOf(']');
                if (closeBracket > 6 && int.TryParse(baseKey.Substring(6, closeBracket - 6), out int idx))
                {
                    if (_record.Data.nodes != null && idx >= 0 && idx < _record.Data.nodes.Count)
                    {
                        bool needRebind = _selectedNodeIndex != idx || _rightTab != RightSubTab.NodeInspector;
                        _selectedNodeIndex = idx;
                        if (_rightTab != RightSubTab.NodeInspector)
                        {
                            SwitchRightTab(RightSubTab.NodeInspector);
                        }
                        if (needRebind)
                        {
                            _graphView.RebuildGraph(_selectedNodeIndex);
                            _nodeInspector.Bind(_record, _selectedNodeIndex);
                        }
                        if (focusLua && targetChoiceIdx.HasValue)
                        {
                            _nodeInspector.FocusChoiceLua(targetChoiceIdx.Value, targetLine);
                        }
                    }
                }
            }
        }

        private static int? TryExtractChoiceIndex(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            int marker = key.IndexOf(".choice[", StringComparison.Ordinal);
            if (marker < 0) return null;
            int start = marker + ".choice[".Length;
            int end = key.IndexOf(']', start);
            if (end > start && int.TryParse(key.Substring(start, end - start), out int idx) && idx >= 0)
            {
                return idx;
            }
            return null;
        }

        public void Dispose()
        {
            _previewPlayer.Dispose();
        }

        private void SwitchRightTab(RightSubTab tab)
        {
            _rightTab = tab;
            _subTabInspectorBtn.EnableInClassList("mce-tab-button--active", _rightTab == RightSubTab.NodeInspector);
            _subTabPreviewBtn.EnableInClassList("mce-tab-button--active", _rightTab == RightSubTab.Preview);

            _rightContentHost.Clear();
            if (_rightTab == RightSubTab.NodeInspector)
            {
                _previewPlayer.ClearHighlightAndPause();
                _graphView.SetPreviewHighlight(null);
                _rightContentHost.Add(_nodeInspector.Root);
                _nodeInspector.Bind(_record, _selectedNodeIndex);
            }
            else
            {
                _rightContentHost.Add(_previewPlayer.Root);
                _previewPlayer.Bind(_record, GetSelectedNodeIdOrDefault(), autoStart: true);
            }
        }

        private void BuildHeaderBar()
        {
            _headerBar.Clear();

            if (_record == null || _record.Data == null)
            {
                var empty = new Label("좌측 목록에서 다이얼로그 YAML을 선택하거나 '+ 신규'로 생성하세요.");
                empty.AddToClassList("mce-muted");
                _headerBar.Add(empty);
                return;
            }

            DialogueData dialogue = _record.Data;
            bool isReadOnly = _record.IsReadOnlyFromLowerLayer;

            var topRow = new VisualElement();
            topRow.AddToClassList("mce-row-wrap");
            topRow.style.marginBottom = 2;

            var idLabel = new Label(dialogue.dialogueID ?? string.Empty);
            idLabel.AddToClassList("mce-toolbar-title");
            topRow.Add(idLabel);

            var sourceBadge = new Label(_record.OverrideMetadata.GetBadgeText());
            sourceBadge.AddToClassList("mce-badge");
            sourceBadge.AddToClassList(GetSourceBadgeClass(_record.OverrideMetadata.State));
            topRow.Add(sourceBadge);

            if (isReadOnly)
            {
                var roBadge = new Label("읽기 전용 (하위 레이어)");
                roBadge.AddToClassList("mce-badge");
                roBadge.AddToClassList("mce-badge-info");
                topRow.Add(roBadge);

                var overrideBtn = new Button(() => OnRequestCreateOverride?.Invoke()) { text = "이 모드에서 오버라이드 생성" };
                overrideBtn.AddToClassList("mce-primary-btn");
                overrideBtn.style.marginLeft = 6;
                topRow.Add(overrideBtn);
            }
            else if (_record.OverrideMetadata.State == ModOverrideState.Override)
            {
                var revertBtn = new Button(() => OnRequestRevertOverride?.Invoke()) { text = "오버라이드 원복" };
                revertBtn.AddToClassList("mce-danger-btn");
                revertBtn.style.marginLeft = 6;
                topRow.Add(revertBtn);
            }

            var spacer = new VisualElement { style = { flexGrow = 1 } };
            topRow.Add(spacer);

            // startNodeID 빠른 드롭다운
            var nodeIds = (dialogue.nodes ?? new List<DialogueNode>())
                .Where(n => n != null && !string.IsNullOrWhiteSpace(n.nodeID))
                .Select(n => n.nodeID)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            string currentStart = dialogue.startNodeID ?? string.Empty;
            if (!string.IsNullOrEmpty(currentStart) && !nodeIds.Contains(currentStart))
            {
                nodeIds.Insert(0, currentStart);
            }
            if (nodeIds.Count == 0) nodeIds.Add(string.Empty);

            int startChoiceIdx = Math.Max(0, nodeIds.IndexOf(currentStart));
            var startDropdown = new DropdownField("START", nodeIds, startChoiceIdx);
            startDropdown.style.minWidth = 170;
            startDropdown.SetEnabled(!isReadOnly);
            startDropdown.RegisterValueChangedCallback(evt =>
            {
                dialogue.startNodeID = evt.newValue ?? string.Empty;
                RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
            });
            topRow.Add(startDropdown);

            var addNodeBtn = new Button(() => HandleCreateNodeAtPosition(null)) { text = "+ 노드 추가" };
            addNodeBtn.AddToClassList("mce-primary-btn");
            addNodeBtn.style.marginLeft = 6;
            addNodeBtn.SetEnabled(!isReadOnly);
            topRow.Add(addNodeBtn);

            var autoLayoutBtn = new Button(() => _graphView.AutoLayoutAndFrame()) { text = "자동 정렬" };
            autoLayoutBtn.style.marginLeft = 4;
            topRow.Add(autoLayoutBtn);

            var frameAllBtn = new Button(() => _graphView.FrameAll()) { text = "전체 보기" };
            frameAllBtn.style.marginLeft = 4;
            topRow.Add(frameAllBtn);

            _headerBar.Add(topRow);

            var guideLabel = new Label("권장 파일명: <Area>_<Npc>_Dialogue  |  노드 ID: UPPER_SNAKE_CASE  |  포트 드래그 연결/Del 삭제 양방향 동기화");
            guideLabel.AddToClassList("mce-muted");
            _headerBar.Add(guideLabel);
        }

        private void HandleGraphNodeSelected(int nodeIndex)
        {
            _selectedNodeIndex = nodeIndex;
            if (_rightTab == RightSubTab.NodeInspector)
            {
                _nodeInspector.Bind(_record, _selectedNodeIndex);
            }
        }

        private void HandleGraphDataModified()
        {
            ClampSelectedNodeIndex();
            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void HandleInspectorNodeModified(bool rebuildGraph)
        {
            RefreshAfterModelMutation(rebuildGraph: rebuildGraph, rebuildInspector: false);
        }

        private void HandleSetStartNode(int nodeIndex)
        {
            if (_record == null || _record.Data == null || _record.IsReadOnlyFromLowerLayer) return;
            if (_record.Data.nodes == null || nodeIndex < 0 || nodeIndex >= _record.Data.nodes.Count) return;

            DialogueNode node = _record.Data.nodes[nodeIndex];
            if (node == null || string.IsNullOrWhiteSpace(node.nodeID)) return;

            _record.Data.startNodeID = node.nodeID;
            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void HandlePreviewFromNode(int nodeIndex)
        {
            if (_record == null || _record.Data == null) return;
            if (_record.Data.nodes != null && nodeIndex >= 0 && nodeIndex < _record.Data.nodes.Count)
            {
                _selectedNodeIndex = nodeIndex;
            }

            string entryId = GetSelectedNodeIdOrDefault();
            SwitchRightTab(RightSubTab.Preview);
            _previewPlayer.StartFromNode(entryId);
        }

        private void HandleCreateNodeAtPosition(Vector2? position)
        {
            if (_record == null || _record.Data == null || _record.IsReadOnlyFromLowerLayer) return;

            DialogueData dialogue = _record.Data;
            if (dialogue.nodes == null) dialogue.nodes = new List<DialogueNode>();

            string newNodeId = GenerateUniqueNodeId(dialogue, "NODE");
            string defaultSpeaker = string.Empty;
            if (_selectedNodeIndex >= 0 && _selectedNodeIndex < dialogue.nodes.Count && dialogue.nodes[_selectedNodeIndex] != null)
            {
                defaultSpeaker = dialogue.nodes[_selectedNodeIndex].speakerName ?? string.Empty;
            }

            var newNode = new DialogueNode
            {
                nodeID = newNodeId,
                speakerName = defaultSpeaker,
                lines = new List<string> { "새 대사를 입력하세요." },
                choices = new List<ChoiceData>()
            };

            dialogue.nodes.Add(newNode);
            _selectedNodeIndex = dialogue.nodes.Count - 1;

            if (string.IsNullOrWhiteSpace(dialogue.startNodeID))
            {
                dialogue.startNodeID = newNodeId;
            }

            if (position.HasValue)
            {
                _graphView.SetSessionPosition(newNodeId, position.Value);
            }

            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void HandleDuplicateNode(int nodeIndex)
        {
            if (_record == null || _record.Data == null || _record.IsReadOnlyFromLowerLayer) return;
            DialogueData dialogue = _record.Data;
            if (dialogue.nodes == null || nodeIndex < 0 || nodeIndex >= dialogue.nodes.Count) return;

            DialogueNode src = dialogue.nodes[nodeIndex];
            if (src == null) return;

            string basePrefix = string.IsNullOrWhiteSpace(src.nodeID) ? "NODE" : src.nodeID + "_COPY";
            string newNodeId = GenerateUniqueNodeId(dialogue, basePrefix);

            var copy = new DialogueNode
            {
                nodeID = newNodeId,
                speakerName = src.speakerName ?? string.Empty,
                lines = src.lines != null ? new List<string>(src.lines) : new List<string>(),
                choices = new List<ChoiceData>()
            };

            if (src.choices != null)
            {
                for (int i = 0; i < src.choices.Count; i++)
                {
                    ChoiceData ch = src.choices[i];
                    if (ch == null) continue;
                    copy.choices.Add(new ChoiceData
                    {
                        description = ch.description ?? string.Empty,
                        nextNodeID = ch.nextNodeID ?? string.Empty,
                        luaScript = ch.luaScript ?? string.Empty
                    });
                }
            }

            dialogue.nodes.Add(copy);
            _selectedNodeIndex = dialogue.nodes.Count - 1;
            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void HandleDeleteNode(int nodeIndex)
        {
            if (_record == null || _record.Data == null || _record.IsReadOnlyFromLowerLayer) return;
            DialogueData dialogue = _record.Data;
            if (dialogue.nodes == null || nodeIndex < 0 || nodeIndex >= dialogue.nodes.Count) return;

            DialogueNode target = dialogue.nodes[nodeIndex];
            string label = target != null && !string.IsNullOrWhiteSpace(target.nodeID) ? target.nodeID : $"#{nodeIndex}";
            if (!EditorUtility.DisplayDialog("노드 삭제 확인", $"노드 '{label}'을(를) 삭제하시겠습니까?", "삭제", "취소"))
            {
                return;
            }

            string deletedNodeId = target != null ? target.nodeID : null;
            dialogue.nodes.RemoveAt(nodeIndex);
            if (!string.IsNullOrEmpty(deletedNodeId))
            {
                _graphView.RemoveSessionPositionKey(deletedNodeId);
                for (int i = 0; i < dialogue.nodes.Count; i++)
                {
                    DialogueNode n = dialogue.nodes[i];
                    if (n == null || n.choices == null) continue;
                    for (int c = 0; c < n.choices.Count; c++)
                    {
                        ChoiceData ch = n.choices[c];
                        if (ch != null && string.Equals(ch.nextNodeID, deletedNodeId, StringComparison.Ordinal))
                        {
                            ch.nextNodeID = string.Empty;
                        }
                    }
                }
            }
            ClampSelectedNodeIndex();
            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void HandleAddChoiceToNode(int nodeIndex)
        {
            if (_record == null || _record.Data == null || _record.IsReadOnlyFromLowerLayer) return;
            DialogueData dialogue = _record.Data;
            if (dialogue.nodes == null || nodeIndex < 0 || nodeIndex >= dialogue.nodes.Count) return;

            DialogueNode node = dialogue.nodes[nodeIndex];
            if (node == null) return;
            if (node.choices == null) node.choices = new List<ChoiceData>();

            node.choices.Add(new ChoiceData
            {
                description = "새 선택지",
                nextNodeID = string.Empty,
                luaScript = string.Empty
            });

            _selectedNodeIndex = nodeIndex;
            RefreshAfterModelMutation(rebuildGraph: true, rebuildInspector: true);
        }

        private void RefreshAfterModelMutation(bool rebuildGraph, bool rebuildInspector)
        {
            BuildHeaderBar();
            if (rebuildGraph)
            {
                _graphView.RebuildGraph(_selectedNodeIndex);
            }

            if (rebuildInspector && _rightTab == RightSubTab.NodeInspector)
            {
                _nodeInspector.Bind(_record, _selectedNodeIndex);
            }

            if (_rightTab == RightSubTab.Preview)
            {
                _previewPlayer.Bind(_record, GetSelectedNodeIdOrDefault(), autoStart: true);
            }

            OnDataModified?.Invoke();
        }

        private void ClampSelectedNodeIndex()
        {
            if (_record == null || _record.Data == null || _record.Data.nodes == null || _record.Data.nodes.Count == 0)
            {
                _selectedNodeIndex = -1;
                return;
            }

            if (_selectedNodeIndex >= _record.Data.nodes.Count)
            {
                _selectedNodeIndex = _record.Data.nodes.Count - 1;
            }
        }

        private string GetSelectedNodeIdOrDefault()
        {
            if (_record == null || _record.Data == null) return string.Empty;
            if (_record.Data.nodes != null && _selectedNodeIndex >= 0 && _selectedNodeIndex < _record.Data.nodes.Count)
            {
                DialogueNode selected = _record.Data.nodes[_selectedNodeIndex];
                if (selected != null && !string.IsNullOrWhiteSpace(selected.nodeID))
                {
                    return selected.nodeID;
                }
            }
            return _record.Data.startNodeID ?? string.Empty;
        }

        private static string GenerateUniqueNodeId(DialogueData dialogue, string prefix)
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            if (dialogue != null && dialogue.nodes != null)
            {
                for (int i = 0; i < dialogue.nodes.Count; i++)
                {
                    if (dialogue.nodes[i] != null && !string.IsNullOrWhiteSpace(dialogue.nodes[i].nodeID))
                    {
                        existing.Add(dialogue.nodes[i].nodeID);
                    }
                }
            }

            if (!existing.Contains(prefix)) return prefix;

            int num = 1;
            while (existing.Contains($"{prefix}_{num}"))
            {
                num++;
            }
            return $"{prefix}_{num}";
        }

        private static string GetSourceBadgeClass(ModOverrideState state)
        {
            switch (state)
            {
                case ModOverrideState.Override: return "mce-badge-override";
                case ModOverrideState.ModOnly: return "mce-badge-modonly";
                case ModOverrideState.Shadowed: return "mce-badge-shadowed";
                default: return "mce-badge-core";
            }
        }
    }
}
