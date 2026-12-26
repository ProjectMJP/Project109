using System;
using System.Collections.Generic;

namespace Project109.ModContentEditor.Core.Dialogue
{
    /// <summary>
    /// ModContentEditor 정적 Preview 및 EditMode 단위 테스트에서 실제 런타임/Lua를 실행하지 않고
    /// 저장형 플래그·동적 상태 조건(Live Query 8종)·luaPredicate 가상 토글을 조합해
    /// 대화 라우팅을 결정론적으로 시뮬레이션하는 부작용 0 가상 상태 모델입니다.
    /// </summary>
    public sealed class DialogueVirtualNarrativeState
    {
        public NarrativeProgressState Flags { get; } = new NarrativeProgressState();

        public bool IsInteractableUsed { get; set; }
        public int Gold { get; set; } = 100;
        public float HpRatio { get; set; } = 1f;
        public string WeaponClass { get; set; } = "Sword";
        public int Floor { get; set; } = -1;
        public bool IsInDungeon { get; set; }

        public HashSet<string> OwnedRelics { get; } = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> OwnedCards { get; } = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, bool> LuaPredicateResults { get; } =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            Flags.Clear();
            IsInteractableUsed = false;
            Gold = 100;
            HpRatio = 1f;
            WeaponClass = "Sword";
            Floor = -1;
            IsInDungeon = false;
            OwnedRelics.Clear();
            OwnedCards.Clear();
            LuaPredicateResults.Clear();
        }

        public bool GetLuaPredicateToggle(string predicateName)
        {
            string key = NormalizePredicateKey(predicateName);
            if (string.IsNullOrEmpty(key)) return false;
            return LuaPredicateResults.TryGetValue(key, out bool val) && val;
        }

        public void SetLuaPredicateToggle(string predicateName, bool value)
        {
            string key = NormalizePredicateKey(predicateName);
            if (string.IsNullOrEmpty(key)) return;
            LuaPredicateResults[key] = value;
        }

        private static string NormalizePredicateKey(string predicateName)
        {
            if (string.IsNullOrWhiteSpace(predicateName)) return string.Empty;
            string s = predicateName.Trim().Replace('\\', '/');
            int slash = s.LastIndexOf('/');
            if (slash >= 0) s = s.Substring(slash + 1);
            if (s.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim();
        }

        public NarrativeConditionContext BuildConditionContext(string targetKey)
        {
            return new NarrativeConditionContext
            {
                TargetKey = targetKey ?? string.Empty,
                IsInteractableUsed = IsInteractableUsed,
                OverrideDynamicEvaluator = EvaluateVirtualDynamicQuery,
                LuaPredicateEvaluator = (predName, _) => GetLuaPredicateToggle(predName)
            };
        }

        public DialogueRouteResolution SimulateRoute(
            string targetKey,
            IEnumerable<DialogueRouteData> routes,
            IReadOnlyDictionary<string, NarrativeFlagData> flagDefinitions = null,
            string fallbackDialogueId = null,
            List<DialogueRouteCandidateTrace> outTraces = null)
        {
            NarrativeConditionContext context = BuildConditionContext(targetKey);
            return DialogueRouter.Resolve(
                targetKey,
                routes,
                Flags,
                context,
                flagDefinitions,
                fallbackDialogueId: fallbackDialogueId,
                fallbackUsedStartNodeId: "USED",
                outTraces: outTraces);
        }

        private bool EvaluateVirtualDynamicQuery(string key, string targetId, out NarrativeQueryValue value)
        {
            string trimmedKey = (key ?? string.Empty).Trim();
            string trimmedTarget = (targetId ?? string.Empty).Trim();

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyIsUsed, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromBool(IsInteractableUsed);
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyHasRelic, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromBool(!string.IsNullOrEmpty(trimmedTarget) && OwnedRelics.Contains(trimmedTarget));
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyHasCard, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromBool(!string.IsNullOrEmpty(trimmedTarget) && OwnedCards.Contains(trimmedTarget));
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyGold, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromInt(Gold);
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyHpRatio, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromFloat(HpRatio);
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyWeaponClass, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromString(WeaponClass ?? string.Empty);
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyFloor, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromInt(Floor);
                return true;
            }

            if (string.Equals(trimmedKey, NarrativeConditionRegistry.KeyIsInDungeon, StringComparison.OrdinalIgnoreCase))
            {
                value = NarrativeQueryValue.FromBool(IsInDungeon);
                return true;
            }

            value = default;
            return false;
        }
    }
}
