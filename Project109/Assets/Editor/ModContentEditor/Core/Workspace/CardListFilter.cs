using System;
using System.Collections.Generic;
using GameItem.Types;

namespace Project109.ModContentEditor.Core.Workspace
{
    /// <summary>
    /// 모드 에디터 좌측 목록의 검색어 및 카드 다중 필터 상태를 보관하는 순수 C# 모델입니다.
    /// </summary>
    public sealed class CardListFilterState
    {
        public string SearchQuery { get; set; } = string.Empty;
        public bool ShowTestOnly { get; set; }
        public bool DirtyOnly { get; set; }
        public WeaponClass? WeaponClassFilter { get; set; }
        public CardRarity? RarityFilter { get; set; }
        public string CardTypeFilter { get; set; }

        public bool HasAnyFilter(bool includePlayerCardFilters)
        {
            if (!string.IsNullOrWhiteSpace(SearchQuery) || DirtyOnly)
            {
                return true;
            }

            if (!includePlayerCardFilters)
            {
                return false;
            }

            return ShowTestOnly ||
                   WeaponClassFilter.HasValue ||
                   RarityFilter.HasValue ||
                   !string.IsNullOrWhiteSpace(CardTypeFilter);
        }

        public void Reset()
        {
            SearchQuery = string.Empty;
            ShowTestOnly = false;
            DirtyOnly = false;
            WeaponClassFilter = null;
            RarityFilter = null;
            CardTypeFilter = null;
        }
    }

    /// <summary>
    /// UnityEditor 및 상위 계층에 의존하지 않는 모드 에디터 목록 필터링 유틸리티입니다.
    /// </summary>
    public static class CardListFilter
    {
        public static readonly string[] CardTypeChoices = { "Attack", "Skill", "Power", "Curse", "Status" };

        public static bool MatchesSearch(string id, string displayName, string query)
        {
            string trimmed = query != null ? query.Trim() : string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(id) && id.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(displayName) && displayName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        public static bool MatchesWeaponClass(IReadOnlyList<WeaponClass> weaponClasses, WeaponClass? filter)
        {
            if (!filter.HasValue)
            {
                return true;
            }

            WeaponClass target = filter.Value;
            if (target == WeaponClass.Common)
            {
                return WeaponClassUtility.IsCommonOnly(weaponClasses);
            }

            if (weaponClasses == null)
            {
                return false;
            }

            for (int i = 0; i < weaponClasses.Count; i++)
            {
                if (weaponClasses[i] == target)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool MatchesCard(
            ModRecord<CardData> record,
            CardEditorTabKind targetTab,
            ISet<string> enemyReferencedCardIds,
            CardListFilterState state)
        {
            if (record == null)
            {
                return false;
            }

            CardEditorTabKind kind = CardTabClassifier.Classify(record.Data, enemyReferencedCardIds);
            if (kind != targetTab)
            {
                return false;
            }

            if (state == null)
            {
                return true;
            }

            if (state.DirtyOnly && !record.IsDirty)
            {
                return false;
            }

            if (targetTab == CardEditorTabKind.PlayerCard)
            {
                CardData data = record.Data;
                if (!state.ShowTestOnly && data != null && data.obtainSource == ItemObtainSource.TestOnly)
                {
                    return false;
                }

                if (!MatchesWeaponClass(data != null ? data.weaponClasses : null, state.WeaponClassFilter))
                {
                    return false;
                }

                if (state.RarityFilter.HasValue && (data == null || data.rarity != state.RarityFilter.Value))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(state.CardTypeFilter) &&
                    (data == null || !string.Equals(data.cardType, state.CardTypeFilter, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }
            }

            return MatchesSearch(record.Id, record.Data != null ? record.Data.displayName : null, state.SearchQuery);
        }

        public static bool MatchesUnit(ModRecord<NPCUnitData> record, CardListFilterState state)
        {
            if (record == null)
            {
                return false;
            }

            if (state != null && state.DirtyOnly && !record.IsDirty)
            {
                return false;
            }

            string query = state != null ? state.SearchQuery : string.Empty;
            return MatchesSearch(record.Id, record.Data != null ? record.Data.displayName : null, query);
        }

        public static bool MatchesDialogue(ModRecord<DialogueData> record, CardListFilterState state)
        {
            if (record == null)
            {
                return false;
            }

            if (state != null && state.DirtyOnly && !record.IsDirty)
            {
                return false;
            }

            string query = state != null ? state.SearchQuery : string.Empty;
            string trimmed = query != null ? query.Trim() : string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }

            if (MatchesSearch(record.Id, record.Data != null ? record.Data.startNodeID : null, trimmed))
            {
                return true;
            }

            if (record.Data != null && record.Data.nodes != null)
            {
                for (int i = 0; i < record.Data.nodes.Count; i++)
                {
                    DialogueNode node = record.Data.nodes[i];
                    if (node == null) continue;

                    if (!string.IsNullOrEmpty(node.speakerName) &&
                        node.speakerName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }

                    if (!string.IsNullOrEmpty(node.nodeID) &&
                        node.nodeID.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool MatchesNarrativeFlag(ModRecord<NarrativeFlagData> record, CardListFilterState state)
        {
            if (record == null)
            {
                return false;
            }

            if (state != null && state.DirtyOnly && !record.IsDirty)
            {
                return false;
            }

            string query = state != null ? state.SearchQuery : string.Empty;
            string trimmed = query != null ? query.Trim() : string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }

            if (MatchesSearch(record.Id, record.Data != null ? record.Data.displayName : null, trimmed))
            {
                return true;
            }

            if (record.Data != null && !string.IsNullOrEmpty(record.Data.category) &&
                record.Data.category.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        public static bool MatchesDialogueRoute(ModRecord<DialogueRouteData> record, CardListFilterState state)
        {
            if (record == null)
            {
                return false;
            }

            if (state != null && state.DirtyOnly && !record.IsDirty)
            {
                return false;
            }

            string query = state != null ? state.SearchQuery : string.Empty;
            string trimmed = query != null ? query.Trim() : string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }

            if (MatchesSearch(record.Id, record.Data != null ? record.Data.targetKey : null, trimmed))
            {
                return true;
            }

            if (record.Data != null && !string.IsNullOrEmpty(record.Data.dialogueID) &&
                record.Data.dialogueID.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }
    }
}
