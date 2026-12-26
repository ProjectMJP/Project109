using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.Validation;
using UnityEngine;

namespace Project109.ModContentEditor.Core.Dialogue
{
    /// <summary>
    /// DialogueData의 노드들을 좌→우 레이어드/트리 좌표로 자동 배치하는 순수 계산기입니다.
    /// 방문 체크(HashSet)를 통해 순환/루프 그래프에서도 무한 루프 없이 안정적으로 좌표를 산출합니다.
    /// 좌표는 세션 메모리에서만 사용되며 런타임 YAML에 기록되지 않습니다.
    /// </summary>
    public static class DialogueGraphLayoutCalculator
    {
        public const float StartX = 40f;
        public const float StartY = 40f;
        public const float ColumnSpacing = 360f;
        public const float RowSpacing = 230f;
        public const float GroupGapY = 90f;

        public static Dictionary<string, Vector2> ComputeLayout(DialogueData dialogue)
        {
            var positions = new Dictionary<string, Vector2>(StringComparer.Ordinal);
            if (dialogue == null || dialogue.nodes == null || dialogue.nodes.Count == 0)
            {
                return positions;
            }

            var nodeMap = new Dictionary<string, DialogueNode>(StringComparer.Ordinal);
            var orderedIds = new List<string>(dialogue.nodes.Count);
            for (int i = 0; i < dialogue.nodes.Count; i++)
            {
                DialogueNode node = dialogue.nodes[i];
                if (node == null || string.IsNullOrWhiteSpace(node.nodeID)) continue;
                if (!nodeMap.ContainsKey(node.nodeID))
                {
                    nodeMap[node.nodeID] = node;
                    orderedIds.Add(node.nodeID);
                }
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            float nextGroupTopY = StartY;

            // 1. startNodeID 기준 주 흐름 그룹
            if (!string.IsNullOrWhiteSpace(dialogue.startNodeID) && nodeMap.ContainsKey(dialogue.startNodeID))
            {
                nextGroupTopY = LayoutConnectedGroup(dialogue.startNodeID, nodeMap, visited, positions, nextGroupTopY);
            }

            // 2. 외부 진입 노드(예: USED) 그룹
            for (int i = 0; i < orderedIds.Count; i++)
            {
                string id = orderedIds[i];
                if (visited.Contains(id)) continue;
                if (ModContentValidator.ExternalEntryNodeIds.Contains(id))
                {
                    nextGroupTopY = LayoutConnectedGroup(id, nodeMap, visited, positions, nextGroupTopY);
                }
            }

            // 3. 나머지 고립/미방문 노드 그룹
            for (int i = 0; i < orderedIds.Count; i++)
            {
                string id = orderedIds[i];
                if (visited.Contains(id)) continue;
                nextGroupTopY = LayoutConnectedGroup(id, nodeMap, visited, positions, nextGroupTopY);
            }

            return positions;
        }

        private static float LayoutConnectedGroup(
            string rootId,
            Dictionary<string, DialogueNode> nodeMap,
            HashSet<string> visited,
            Dictionary<string, Vector2> positions,
            float topY)
        {
            var layers = new Dictionary<int, List<string>>();
            var queue = new Queue<(string id, int depth)>();

            if (visited.Add(rootId))
            {
                queue.Enqueue((rootId, 0));
            }

            int maxDepth = 0;
            int maxRowsInAnyColumn = 1;

            while (queue.Count > 0)
            {
                (string currentId, int depth) = queue.Dequeue();
                if (depth > maxDepth) maxDepth = depth;

                if (!layers.TryGetValue(depth, out List<string> column))
                {
                    column = new List<string>();
                    layers[depth] = column;
                }
                column.Add(currentId);
                if (column.Count > maxRowsInAnyColumn)
                {
                    maxRowsInAnyColumn = column.Count;
                }

                if (!nodeMap.TryGetValue(currentId, out DialogueNode node) || node.choices == null)
                {
                    continue;
                }

                for (int c = 0; c < node.choices.Count; c++)
                {
                    ChoiceData choice = node.choices[c];
                    if (choice == null || string.IsNullOrEmpty(choice.nextNodeID)) continue;
                    string nextId = choice.nextNodeID;
                    if (nodeMap.ContainsKey(nextId) && visited.Add(nextId))
                    {
                        queue.Enqueue((nextId, depth + 1));
                    }
                }
            }

            float groupHeight = maxRowsInAnyColumn * RowSpacing;
            for (int d = 0; d <= maxDepth; d++)
            {
                if (!layers.TryGetValue(d, out List<string> column)) continue;

                float colHeight = column.Count * RowSpacing;
                float offsetY = (groupHeight - colHeight) * 0.5f;
                for (int r = 0; r < column.Count; r++)
                {
                    float x = StartX + d * ColumnSpacing;
                    float y = topY + offsetY + r * RowSpacing;
                    positions[column[r]] = new Vector2(x, y);
                }
            }

            return topY + groupHeight + GroupGapY;
        }
    }
}
