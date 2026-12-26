using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.Validation;

namespace Project109.ModContentEditor.Core.Dialogue
{
    public readonly struct DialoguePreviewEdge : IEquatable<DialoguePreviewEdge>
    {
        public string FromNodeId { get; }
        public int ChoiceIndex { get; }
        public string ToNodeId { get; }

        public DialoguePreviewEdge(string fromNodeId, int choiceIndex, string toNodeId)
        {
            FromNodeId = fromNodeId ?? string.Empty;
            ChoiceIndex = choiceIndex;
            ToNodeId = toNodeId ?? string.Empty;
        }

        public bool Equals(DialoguePreviewEdge other)
        {
            return ChoiceIndex == other.ChoiceIndex &&
                   string.Equals(FromNodeId, other.FromNodeId, StringComparison.Ordinal) &&
                   string.Equals(ToNodeId, other.ToNodeId, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is DialoguePreviewEdge other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(FromNodeId);
                hash = (hash * 397) ^ ChoiceIndex;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(ToNodeId);
                return hash;
            }
        }
    }

    /// <summary>
    /// 런타임 상태나 Lua를 전혀 실행하지 않는 부작용 0 정적 다이얼로그 Preview 세션 모델입니다.
    /// 임의 노드 시작, 대사 순차 진행, Lua 선택지 가상 전이 안내,
    /// (nodeID, lineIndex) 및 경로 스냅샷 스택 기반 뒤로가기(선택지 전이 포함 롤백)를 지원합니다.
    /// </summary>
    public sealed class DialoguePreviewSession
    {
        private sealed class HistorySnapshot
        {
            public string NodeId;
            public int LineIndex;
            public bool IsChoiceMode;
            public bool IsEnded;
            public bool LastTransitionUsedLua;
            public string LastLuaScriptName;
            public HashSet<string> VisitedNodeIds;
            public HashSet<DialoguePreviewEdge> VisitedEdges;
        }

        private readonly Dictionary<string, DialogueNode> _nodeMap = new Dictionary<string, DialogueNode>(StringComparer.Ordinal);
        private readonly Stack<HistorySnapshot> _history = new Stack<HistorySnapshot>();
        private readonly HashSet<string> _visitedNodeIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<DialoguePreviewEdge> _visitedEdges = new HashSet<DialoguePreviewEdge>();

        private DialogueData _dialogue;
        private string _entryNodeId = string.Empty;

        public bool IsActive => _dialogue != null;
        public string EntryNodeId => _entryNodeId;
        public string CurrentNodeId { get; private set; } = string.Empty;
        public int CurrentLineIndex { get; private set; }
        public bool IsChoiceMode { get; private set; }
        public bool IsEnded { get; private set; }
        public bool LastTransitionUsedLua { get; private set; }
        public string LastLuaScriptName { get; private set; } = string.Empty;
        public bool CanStepBack => _history.Count > 0;
        public int HistoryDepth => _history.Count;

        public IReadOnlyCollection<string> VisitedNodeIds => _visitedNodeIds;
        public IReadOnlyCollection<DialoguePreviewEdge> VisitedEdges => _visitedEdges;

        public DialogueNode CurrentNode =>
            !string.IsNullOrEmpty(CurrentNodeId) && _nodeMap.TryGetValue(CurrentNodeId, out DialogueNode node)
                ? node
                : null;

        public string CurrentLineText
        {
            get
            {
                DialogueNode node = CurrentNode;
                if (node == null || node.lines == null || node.lines.Count == 0)
                {
                    return string.Empty;
                }

                int clamped = Math.Max(0, Math.Min(CurrentLineIndex, node.lines.Count - 1));
                return node.lines[clamped] ?? string.Empty;
            }
        }

        public int TotalLineCount => CurrentNode != null && CurrentNode.lines != null ? CurrentNode.lines.Count : 0;

        public void Start(DialogueData dialogue, string entryNodeId = null)
        {
            _dialogue = dialogue;
            _nodeMap.Clear();
            _history.Clear();
            _visitedNodeIds.Clear();
            _visitedEdges.Clear();
            LastTransitionUsedLua = false;
            LastLuaScriptName = string.Empty;
            IsEnded = false;
            IsChoiceMode = false;
            CurrentLineIndex = 0;
            CurrentNodeId = string.Empty;

            if (dialogue == null || dialogue.nodes == null)
            {
                _entryNodeId = string.Empty;
                IsEnded = true;
                return;
            }

            for (int i = 0; i < dialogue.nodes.Count; i++)
            {
                DialogueNode node = dialogue.nodes[i];
                if (node != null && !string.IsNullOrWhiteSpace(node.nodeID))
                {
                    // 런타임 DialogueManager와 동일하게 동일 ID가 있으면 마지막 노드가 덮어씀
                    _nodeMap[node.nodeID] = node;
                }
            }

            string resolvedEntry = !string.IsNullOrWhiteSpace(entryNodeId) && _nodeMap.ContainsKey(entryNodeId)
                ? entryNodeId
                : dialogue.startNodeID;

            _entryNodeId = resolvedEntry ?? string.Empty;
            EnterNodeInternal(_entryNodeId);
        }

        public void Restart()
        {
            if (_dialogue == null) return;
            Start(_dialogue, _entryNodeId);
        }

        public void Clear()
        {
            _dialogue = null;
            _entryNodeId = string.Empty;
            _nodeMap.Clear();
            _history.Clear();
            _visitedNodeIds.Clear();
            _visitedEdges.Clear();
            CurrentNodeId = string.Empty;
            CurrentLineIndex = 0;
            IsChoiceMode = false;
            IsEnded = false;
            LastTransitionUsedLua = false;
            LastLuaScriptName = string.Empty;
        }

        /// <summary>
        /// 현재 노드의 다음 대사 줄로 진행합니다. 마지막 대사 이후에는 선택지 모드로 전환합니다.
        /// </summary>
        public bool AdvanceLine()
        {
            if (!IsActive || IsEnded || IsChoiceMode) return false;

            DialogueNode node = CurrentNode;
            if (node == null) return false;

            PushHistorySnapshot();

            int lineCount = node.lines != null ? node.lines.Count : 0;
            if (CurrentLineIndex + 1 < lineCount)
            {
                CurrentLineIndex++;
            }
            else
            {
                IsChoiceMode = true;
            }

            return true;
        }

        /// <summary>
        /// 선택지를 선택해 가상 전이합니다. Lua 스크립트가 지정된 경우 실제 실행하지 않고
        /// nextNodeID로 전이하면서 LastTransitionUsedLua 플래그를 설정합니다.
        /// </summary>
        public bool SelectChoice(int choiceIndex)
        {
            if (!IsActive || IsEnded) return false;

            DialogueNode node = CurrentNode;
            if (node == null) return false;

            PushHistorySnapshot();

            List<ChoiceData> choices = node.choices;
            if (choices == null || choices.Count == 0)
            {
                // 런타임 DialogueManager와 동일하게 선택지 0개 노드는 "대화를 끝마친다." 종료 처리
                LastTransitionUsedLua = false;
                LastLuaScriptName = string.Empty;
                IsEnded = true;
                IsChoiceMode = false;
                return true;
            }

            if (choiceIndex < 0 || choiceIndex >= choices.Count)
            {
                _history.Pop();
                return false;
            }

            ChoiceData choice = choices[choiceIndex];
            string luaName = choice != null ? (choice.luaScript ?? string.Empty).Trim() : string.Empty;
            LastTransitionUsedLua = !string.IsNullOrEmpty(luaName);
            LastLuaScriptName = luaName;

            string nextId = choice != null ? (choice.nextNodeID ?? string.Empty) : string.Empty;
            if (string.IsNullOrEmpty(nextId) ||
                string.Equals(nextId, ModContentValidator.LegacyEndDialogueToken, StringComparison.Ordinal) ||
                !_nodeMap.ContainsKey(nextId))
            {
                IsEnded = true;
                IsChoiceMode = false;
                return true;
            }

            _visitedEdges.Add(new DialoguePreviewEdge(CurrentNodeId, choiceIndex, nextId));
            EnterNodeInternal(nextId);
            return true;
        }

        /// <summary>
        /// 에디터 Preview 전용 (nodeID, lineIndex) 히스토리 스택에서 직전 상태로 롤백합니다.
        /// 선택지 전이 이후에도 이전 노드/선택지 화면 및 그래프 경로 하이라이트를 정확히 복원합니다.
        /// </summary>
        public bool StepBack()
        {
            if (_history.Count == 0) return false;

            HistorySnapshot snap = _history.Pop();
            CurrentNodeId = snap.NodeId;
            CurrentLineIndex = snap.LineIndex;
            IsChoiceMode = snap.IsChoiceMode;
            IsEnded = snap.IsEnded;
            LastTransitionUsedLua = snap.LastTransitionUsedLua;
            LastLuaScriptName = snap.LastLuaScriptName;

            _visitedNodeIds.Clear();
            foreach (string id in snap.VisitedNodeIds)
            {
                _visitedNodeIds.Add(id);
            }

            _visitedEdges.Clear();
            foreach (DialoguePreviewEdge edge in snap.VisitedEdges)
            {
                _visitedEdges.Add(edge);
            }

            return true;
        }

        public bool IsVisitedNode(string nodeId)
        {
            return !string.IsNullOrEmpty(nodeId) && _visitedNodeIds.Contains(nodeId);
        }

        public bool IsVisitedEdge(string fromNodeId, int choiceIndex, string toNodeId)
        {
            return _visitedEdges.Contains(new DialoguePreviewEdge(fromNodeId, choiceIndex, toNodeId));
        }

        private void EnterNodeInternal(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || !_nodeMap.TryGetValue(nodeId, out DialogueNode node))
            {
                CurrentNodeId = string.Empty;
                CurrentLineIndex = 0;
                IsChoiceMode = false;
                IsEnded = true;
                return;
            }

            CurrentNodeId = node.nodeID;
            CurrentLineIndex = 0;
            IsEnded = false;
            _visitedNodeIds.Add(node.nodeID);

            int lineCount = node.lines != null ? node.lines.Count : 0;
            IsChoiceMode = lineCount == 0;
        }

        private void PushHistorySnapshot()
        {
            _history.Push(new HistorySnapshot
            {
                NodeId = CurrentNodeId,
                LineIndex = CurrentLineIndex,
                IsChoiceMode = IsChoiceMode,
                IsEnded = IsEnded,
                LastTransitionUsedLua = LastTransitionUsedLua,
                LastLuaScriptName = LastLuaScriptName,
                VisitedNodeIds = new HashSet<string>(_visitedNodeIds, StringComparer.Ordinal),
                VisitedEdges = new HashSet<DialoguePreviewEdge>(_visitedEdges)
            });
        }
    }
}
