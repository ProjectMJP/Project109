using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.Dialogue;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// DialogueData를 노선/노드 그래프로 시각화하고 양방향으로 편집하는 Unity GraphView 컨트롤입니다.
    /// 좌표는 세션 메모리에만 유지하며 런타임 YAML에 기록하지 않습니다.
    /// </summary>
    public sealed class DialogueGraphView : GraphView
    {
        private sealed class EdgeBindingInfo
        {
            public DialogueNode SourceNode;
            public int ChoiceIndex;
            public string TargetNodeId;
        }

        public sealed class DialogueGraphNodeView : Node
        {
            public int NodeIndex { get; }
            public DialogueNode DataNode { get; }
            public Port InputPort { get; }
            public List<Port> OutputPorts { get; } = new List<Port>();

            private readonly Action<int> _onSelected;
            private readonly Action<DialogueGraphNodeView, Vector2> _onMoved;
            private readonly Action<int> _onSetStartNode;
            private readonly Action<int> _onPreviewFromNode;
            private readonly Action<int> _onDuplicateNode;
            private readonly Action<int> _onDeleteNode;
            private readonly Action<int> _onAddChoice;
            private readonly bool _isReadOnly;

            public DialogueGraphNodeView(
                int nodeIndex,
                DialogueNode dataNode,
                bool isStartNode,
                bool isExternalEntry,
                bool isEndNode,
                bool hasLuaChoice,
                bool isReadOnly,
                Action<int> onSelected,
                Action<DialogueGraphNodeView, Vector2> onMoved,
                Action<int> onSetStartNode,
                Action<int> onPreviewFromNode,
                Action<int> onDuplicateNode,
                Action<int> onDeleteNode,
                Action<int> onAddChoice)
            {
                NodeIndex = nodeIndex;
                DataNode = dataNode;
                _isReadOnly = isReadOnly;
                _onSelected = onSelected;
                _onMoved = onMoved;
                _onSetStartNode = onSetStartNode;
                _onPreviewFromNode = onPreviewFromNode;
                _onDuplicateNode = onDuplicateNode;
                _onDeleteNode = onDeleteNode;
                _onAddChoice = onAddChoice;

                string displayId = string.IsNullOrWhiteSpace(dataNode.nodeID) ? $"(빈 ID #{nodeIndex})" : dataNode.nodeID;
                title = displayId;
                AddToClassList("mce-dg-node");

                if (isStartNode) AddToClassList("mce-dg-node--start");
                if (isExternalEntry) AddToClassList("mce-dg-node--ext");

                // 입력 포트 (다중 연결 허용)
                InputPort = InstantiatePort(Orientation.Horizontal, Direction.Input, Port.Capacity.Multi, typeof(bool));
                InputPort.portName = "In";
                InputPort.portColor = new Color(0.56f, 0.72f, 0.94f, 1f);
                inputContainer.Add(InputPort);

                // 상단 배지 및 요약 본문
                var body = new VisualElement();
                body.AddToClassList("mce-dg-node-body");

                var badgeRow = new VisualElement();
                badgeRow.AddToClassList("mce-dg-badge-row");
                if (isStartNode) badgeRow.Add(CreateBadge("START", "mce-dg-badge-start"));
                if (isExternalEntry) badgeRow.Add(CreateBadge("EXT", "mce-dg-badge-ext"));
                if (isEndNode) badgeRow.Add(CreateBadge("END", "mce-dg-badge-end"));
                if (hasLuaChoice) badgeRow.Add(CreateBadge("Lua", "mce-dg-badge-lua"));
                if (badgeRow.childCount > 0)
                {
                    body.Add(badgeRow);
                }

                string speaker = string.IsNullOrWhiteSpace(dataNode.speakerName) ? "(화자 미지정)" : dataNode.speakerName.Trim();
                int lineCount = dataNode.lines != null ? dataNode.lines.Count : 0;
                var speakerLabel = new Label($"{speaker}  ({lineCount}줄)");
                speakerLabel.AddToClassList("mce-dg-node-speaker");
                body.Add(speakerLabel);

                string firstLine = lineCount > 0 && !string.IsNullOrEmpty(dataNode.lines[0])
                    ? dataNode.lines[0].Replace("\r", " ").Replace("\n", " ").Trim()
                    : "(대사 없음)";
                if (firstLine.Length > 48)
                {
                    firstLine = firstLine.Substring(0, 48) + "...";
                }
                var previewLabel = new Label(firstLine);
                previewLabel.AddToClassList("mce-dg-node-preview");
                body.Add(previewLabel);

                extensionContainer.Add(body);

                // 선택지 출력 포트
                List<ChoiceData> choices = dataNode.choices;
                if (choices != null && choices.Count > 0)
                {
                    for (int c = 0; c < choices.Count; c++)
                    {
                        ChoiceData choice = choices[c];
                        Port outPort = InstantiatePort(Orientation.Horizontal, Direction.Output, Port.Capacity.Single, typeof(bool));
                        outPort.userData = c;

                        string desc = choice != null && !string.IsNullOrWhiteSpace(choice.description)
                            ? choice.description.Trim()
                            : $"선택지 {c + 1}";
                        if (desc.Length > 22) desc = desc.Substring(0, 22) + "…";

                        bool choiceHasLua = choice != null && !string.IsNullOrWhiteSpace(choice.luaScript);
                        bool choiceIsEnd = choice == null || string.IsNullOrEmpty(choice.nextNodeID) ||
                                           string.Equals(choice.nextNodeID, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal);

                        string suffix = string.Empty;
                        if (choiceHasLua) suffix += " [Lua]";
                        if (choiceIsEnd) suffix += " [END]";

                        outPort.portName = $"{c + 1}. {desc}{suffix}";
                        outPort.portColor = choiceHasLua
                            ? new Color(0.75f, 0.56f, 0.96f, 1f)
                            : choiceIsEnd
                                ? new Color(0.62f, 0.66f, 0.74f, 1f)
                                : new Color(0.90f, 0.72f, 0.36f, 1f);

                        outputContainer.Add(outPort);
                        OutputPorts.Add(outPort);
                    }
                }
                else
                {
                    var noChoiceHint = new Label("선택지 없음 → 자동 종료");
                    noChoiceHint.AddToClassList("mce-dg-node-end-hint");
                    outputContainer.Add(noChoiceHint);
                }

                RefreshExpandedState();
                RefreshPorts();
            }

            public override void OnSelected()
            {
                base.OnSelected();
                _onSelected?.Invoke(NodeIndex);
            }

            public override void SetPosition(Rect newPos)
            {
                base.SetPosition(newPos);
                _onMoved?.Invoke(this, newPos.position);
            }

            public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
            {
                evt.menu.AppendAction("이 노드에서 프리뷰 시작", _ => _onPreviewFromNode?.Invoke(NodeIndex));
                evt.menu.AppendSeparator();

                DropdownMenuAction.Status editStatus = _isReadOnly
                    ? DropdownMenuAction.Status.Disabled
                    : DropdownMenuAction.Status.Normal;

                evt.menu.AppendAction("시작 노드(START)로 지정", _ => _onSetStartNode?.Invoke(NodeIndex), editStatus);
                evt.menu.AppendAction("선택지 추가", _ => _onAddChoice?.Invoke(NodeIndex), editStatus);
                evt.menu.AppendAction("노드 복제", _ => _onDuplicateNode?.Invoke(NodeIndex), editStatus);
                evt.menu.AppendSeparator();
                evt.menu.AppendAction("노드 삭제", _ => _onDeleteNode?.Invoke(NodeIndex), editStatus);
            }

            private static Label CreateBadge(string text, string cssClass)
            {
                var label = new Label(text);
                label.AddToClassList("mce-dg-badge");
                label.AddToClassList(cssClass);
                return label;
            }
        }

        private static readonly Color DefaultEdgeColor = new Color(0.78f, 0.68f, 0.44f, 0.9f);
        private static readonly Color VisitedEdgeColor = new Color(0.32f, 0.85f, 0.96f, 1f);
        private static readonly Color ActiveEdgeColor = new Color(0.96f, 0.80f, 0.35f, 1f);

        private ModRecord<DialogueData> _record;
        private bool _isReadOnly;
        private bool _isRebuilding;

        private readonly Dictionary<string, Vector2> _sessionPositions = new Dictionary<string, Vector2>(StringComparer.Ordinal);
        private readonly List<DialogueGraphNodeView> _nodeViews = new List<DialogueGraphNodeView>();
        private readonly Dictionary<string, DialogueGraphNodeView> _nodeViewById = new Dictionary<string, DialogueGraphNodeView>(StringComparer.Ordinal);
        private readonly List<Edge> _edges = new List<Edge>();

        public event Action<int> OnNodeSelected;
        public event Action OnGraphDataModified;
        public event Action<int> OnRequestPreviewFromNode;
        public event Action<int> OnRequestDuplicateNode;
        public event Action<int> OnRequestDeleteNode;
        public event Action<int> OnRequestAddChoice;
        public event Action<int> OnRequestSetStartNode;
        public event Action<Vector2> OnRequestCreateNodeAtPosition;

        public DialogueGraphView()
        {
            AddToClassList("mce-dg-graphview");
            style.flexGrow = 1;

            SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());

            var grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();

            graphViewChanged = HandleGraphViewChanged;
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            base.BuildContextualMenu(evt);
            if (_record == null || _record.Data == null) return;

            DropdownMenuAction.Status editStatus = _isReadOnly
                ? DropdownMenuAction.Status.Disabled
                : DropdownMenuAction.Status.Normal;

            Vector2 localPos = contentViewContainer.WorldToLocal(evt.mousePosition);
            evt.menu.AppendAction("+ 새 노드 추가", _ => OnRequestCreateNodeAtPosition?.Invoke(localPos), editStatus);
            evt.menu.AppendAction("자동 정렬 (좌→우)", _ => AutoLayoutAndFrame());
            evt.menu.AppendAction("전체 보기 (Frame All)", _ => FrameAll());
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            var compatible = new List<Port>();
            ports.ForEach(port =>
            {
                if (startPort == port) return;
                if (startPort.direction == port.direction) return;
                compatible.Add(port);
            });
            return compatible;
        }

        public void Bind(ModRecord<DialogueData> record, bool resetSessionPositions, int selectedNodeIndex = -1)
        {
            _record = record;
            _isReadOnly = record == null || record.IsReadOnlyFromLowerLayer;

            if (resetSessionPositions)
            {
                _sessionPositions.Clear();
            }

            RebuildGraph(selectedNodeIndex);

            if (resetSessionPositions)
            {
                schedule.Execute(() => FrameAll()).ExecuteLater(20);
            }
        }

        public void RebuildGraph(int selectedNodeIndex = -1)
        {
            _isRebuilding = true;
            try
            {
                DeleteElements(graphElements.ToList());
                _nodeViews.Clear();
                _nodeViewById.Clear();
                _edges.Clear();

                if (_record == null || _record.Data == null)
                {
                    return;
                }

                DialogueData dialogue = _record.Data;
                List<DialogueNode> nodes = dialogue.nodes ?? new List<DialogueNode>();
                Dictionary<string, Vector2> autoPositions = DialogueGraphLayoutCalculator.ComputeLayout(dialogue);

                for (int i = 0; i < nodes.Count; i++)
                {
                    DialogueNode node = nodes[i];
                    if (node == null) continue;

                    string nodeId = node.nodeID ?? string.Empty;
                    bool isStart = !string.IsNullOrEmpty(nodeId) && string.Equals(dialogue.startNodeID, nodeId, StringComparison.Ordinal);
                    bool isExt = !string.IsNullOrEmpty(nodeId) && ModContentValidator.ExternalEntryNodeIds.Contains(nodeId);
                    bool isEnd = IsTerminalDialogueNode(node);
                    bool hasLua = HasAnyLuaChoice(node);

                    var nodeView = new DialogueGraphNodeView(
                        i,
                        node,
                        isStart,
                        isExt,
                        isEnd,
                        hasLua,
                        _isReadOnly,
                        idx => { if (!_isRebuilding) OnNodeSelected?.Invoke(idx); },
                        HandleNodeMoved,
                        idx => OnRequestSetStartNode?.Invoke(idx),
                        idx => OnRequestPreviewFromNode?.Invoke(idx),
                        idx => OnRequestDuplicateNode?.Invoke(idx),
                        idx => OnRequestDeleteNode?.Invoke(idx),
                        idx => OnRequestAddChoice?.Invoke(idx));

                    Vector2 pos;
                    if (!string.IsNullOrEmpty(nodeId) && _sessionPositions.TryGetValue(nodeId, out Vector2 cachedPos))
                    {
                        pos = cachedPos;
                    }
                    else if (!string.IsNullOrEmpty(nodeId) && autoPositions.TryGetValue(nodeId, out Vector2 autoPos))
                    {
                        pos = autoPos;
                        _sessionPositions[nodeId] = pos;
                    }
                    else
                    {
                        pos = new Vector2(DialogueGraphLayoutCalculator.StartX, DialogueGraphLayoutCalculator.StartY + i * 210f);
                    }

                    nodeView.SetPosition(new Rect(pos, new Vector2(270f, 160f)));
                    AddElement(nodeView);
                    _nodeViews.Add(nodeView);

                    if (!string.IsNullOrEmpty(nodeId))
                    {
                        _nodeViewById[nodeId] = nodeView;
                    }
                }

                // 엣지 생성
                for (int i = 0; i < _nodeViews.Count; i++)
                {
                    DialogueGraphNodeView srcView = _nodeViews[i];
                    List<ChoiceData> choices = srcView.DataNode.choices;
                    if (choices == null) continue;

                    for (int c = 0; c < choices.Count && c < srcView.OutputPorts.Count; c++)
                    {
                        ChoiceData choice = choices[c];
                        if (choice == null || string.IsNullOrEmpty(choice.nextNodeID)) continue;
                        if (string.Equals(choice.nextNodeID, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal)) continue;

                        if (_nodeViewById.TryGetValue(choice.nextNodeID, out DialogueGraphNodeView dstView))
                        {
                            Edge edge = srcView.OutputPorts[c].ConnectTo(dstView.InputPort);
                            edge.userData = new EdgeBindingInfo
                            {
                                SourceNode = srcView.DataNode,
                                ChoiceIndex = c,
                                TargetNodeId = choice.nextNodeID
                            };
                            if (edge.edgeControl != null)
                            {
                                edge.edgeControl.inputColor = DefaultEdgeColor;
                                edge.edgeControl.outputColor = DefaultEdgeColor;
                            }
                            AddElement(edge);
                            _edges.Add(edge);
                        }
                    }
                }

                if (selectedNodeIndex >= 0 && selectedNodeIndex < _nodeViews.Count)
                {
                    ClearSelection();
                    AddToSelection(_nodeViews[selectedNodeIndex]);
                }
            }
            finally
            {
                _isRebuilding = false;
            }
        }

        public void SetSessionPosition(string nodeId, Vector2 pos)
        {
            if (!string.IsNullOrEmpty(nodeId))
            {
                _sessionPositions[nodeId] = pos;
            }
        }

        public void RenameSessionPositionKey(string oldNodeId, string newNodeId)
        {
            if (string.IsNullOrEmpty(oldNodeId) || string.IsNullOrEmpty(newNodeId)) return;
            if (string.Equals(oldNodeId, newNodeId, StringComparison.Ordinal)) return;

            if (_sessionPositions.TryGetValue(oldNodeId, out Vector2 pos))
            {
                _sessionPositions.Remove(oldNodeId);
                _sessionPositions[newNodeId] = pos;
            }
        }

        public void RemoveSessionPositionKey(string nodeId)
        {
            if (!string.IsNullOrEmpty(nodeId))
            {
                _sessionPositions.Remove(nodeId);
            }
        }

        public void AutoLayoutAndFrame()
        {
            _sessionPositions.Clear();
            int selectedIdx = GetFirstSelectedNodeIndex();
            RebuildGraph(selectedIdx);
            schedule.Execute(() => FrameAll()).ExecuteLater(20);
        }

        public void SelectAndFrameNodeById(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return;
            if (!_nodeViewById.TryGetValue(nodeId, out DialogueGraphNodeView target)) return;

            ClearSelection();
            AddToSelection(target);
            FrameSelection();
            OnNodeSelected?.Invoke(target.NodeIndex);
        }

        public void SetPreviewHighlight(DialoguePreviewSession session)
        {
            bool active = session != null && session.IsActive;
            string currentNodeId = active && !session.IsEnded ? session.CurrentNodeId : string.Empty;

            for (int i = 0; i < _nodeViews.Count; i++)
            {
                DialogueGraphNodeView nv = _nodeViews[i];
                string id = nv.DataNode != null ? nv.DataNode.nodeID : string.Empty;

                bool isCurrent = active && !string.IsNullOrEmpty(currentNodeId) &&
                                 string.Equals(id, currentNodeId, StringComparison.Ordinal);
                bool isVisited = active && !isCurrent && session.IsVisitedNode(id);

                nv.EnableInClassList("mce-dg-node--preview-active", isCurrent);
                nv.EnableInClassList("mce-dg-node--preview-visited", isVisited);
            }

            for (int i = 0; i < _edges.Count; i++)
            {
                Edge edge = _edges[i];
                EdgeBindingInfo info = edge.userData as EdgeBindingInfo;
                bool isVisitedEdge = active && info != null && info.SourceNode != null &&
                                     session.IsVisitedEdge(info.SourceNode.nodeID, info.ChoiceIndex, info.TargetNodeId);
                bool isLeadingToCurrent = isVisitedEdge && !string.IsNullOrEmpty(currentNodeId) &&
                                          string.Equals(info.TargetNodeId, currentNodeId, StringComparison.Ordinal);

                edge.EnableInClassList("mce-dg-edge--visited", isVisitedEdge);
                if (edge.edgeControl != null)
                {
                    Color col = isLeadingToCurrent
                        ? ActiveEdgeColor
                        : isVisitedEdge
                            ? VisitedEdgeColor
                            : DefaultEdgeColor;
                    edge.edgeControl.inputColor = col;
                    edge.edgeControl.outputColor = col;
                }
            }
        }

        private GraphViewChange HandleGraphViewChanged(GraphViewChange change)
        {
            if (_isRebuilding || _record == null || _record.Data == null)
            {
                return change;
            }

            if (_isReadOnly)
            {
                if (change.edgesToCreate != null) change.edgesToCreate.Clear();
                if (change.elementsToRemove != null) change.elementsToRemove.Clear();
                return change;
            }

            bool modified = false;

            if (change.elementsToRemove != null && change.elementsToRemove.Count > 0)
            {
                var nodesToDelete = new List<DialogueNode>();
                for (int i = 0; i < change.elementsToRemove.Count; i++)
                {
                    GraphElement elem = change.elementsToRemove[i];
                    if (elem is Edge edge && edge.userData is EdgeBindingInfo info)
                    {
                        if (info.SourceNode != null &&
                            info.SourceNode.choices != null &&
                            info.ChoiceIndex >= 0 &&
                            info.ChoiceIndex < info.SourceNode.choices.Count)
                        {
                            ChoiceData ch = info.SourceNode.choices[info.ChoiceIndex];
                            if (ch != null && string.Equals(ch.nextNodeID, info.TargetNodeId, StringComparison.Ordinal))
                            {
                                ch.nextNodeID = string.Empty;
                                modified = true;
                            }
                        }
                    }
                    else if (elem is DialogueGraphNodeView nodeView && nodeView.DataNode != null)
                    {
                        nodesToDelete.Add(nodeView.DataNode);
                    }
                }

                if (nodesToDelete.Count > 0 && _record.Data.nodes != null)
                {
                    for (int i = 0; i < nodesToDelete.Count; i++)
                    {
                        _record.Data.nodes.Remove(nodesToDelete[i]);
                        if (!string.IsNullOrEmpty(nodesToDelete[i].nodeID))
                        {
                            _sessionPositions.Remove(nodesToDelete[i].nodeID);
                        }
                        modified = true;
                    }
                }
            }

            if (change.edgesToCreate != null && change.edgesToCreate.Count > 0)
            {
                for (int i = 0; i < change.edgesToCreate.Count; i++)
                {
                    Edge edge = change.edgesToCreate[i];
                    if (edge == null || edge.output == null || edge.input == null) continue;

                    var srcView = edge.output.node as DialogueGraphNodeView;
                    var dstView = edge.input.node as DialogueGraphNodeView;
                    if (srcView == null || dstView == null || srcView.DataNode == null || dstView.DataNode == null) continue;

                    if (edge.output.userData is int choiceIdx &&
                        srcView.DataNode.choices != null &&
                        choiceIdx >= 0 &&
                        choiceIdx < srcView.DataNode.choices.Count)
                    {
                        ChoiceData choice = srcView.DataNode.choices[choiceIdx];
                        if (choice != null)
                        {
                            choice.nextNodeID = dstView.DataNode.nodeID ?? string.Empty;
                            edge.userData = new EdgeBindingInfo
                            {
                                SourceNode = srcView.DataNode,
                                ChoiceIndex = choiceIdx,
                                TargetNodeId = choice.nextNodeID
                            };
                            modified = true;
                        }
                    }
                }
            }

            if (modified)
            {
                // GraphView 내부 변경 반영 직후 다음 프레임에 모델/뷰를 깔끔히 동기화
                schedule.Execute(() => OnGraphDataModified?.Invoke());
            }

            return change;
        }

        private void HandleNodeMoved(DialogueGraphNodeView nodeView, Vector2 newPos)
        {
            if (_isRebuilding || nodeView == null || nodeView.DataNode == null) return;
            if (!string.IsNullOrEmpty(nodeView.DataNode.nodeID))
            {
                _sessionPositions[nodeView.DataNode.nodeID] = newPos;
            }
        }

        private int GetFirstSelectedNodeIndex()
        {
            if (selection == null) return -1;
            for (int i = 0; i < selection.Count; i++)
            {
                if (selection[i] is DialogueGraphNodeView nv)
                {
                    return nv.NodeIndex;
                }
            }
            return -1;
        }

        private static bool IsTerminalDialogueNode(DialogueNode node)
        {
            if (node == null || node.choices == null || node.choices.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < node.choices.Count; i++)
            {
                ChoiceData ch = node.choices[i];
                if (ch == null) continue;
                if (!string.IsNullOrEmpty(ch.nextNodeID) &&
                    !string.Equals(ch.nextNodeID, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool HasAnyLuaChoice(DialogueNode node)
        {
            if (node == null || node.choices == null) return false;
            for (int i = 0; i < node.choices.Count; i++)
            {
                if (node.choices[i] != null && !string.IsNullOrWhiteSpace(node.choices[i].luaScript))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
