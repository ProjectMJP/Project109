using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [L3] Managers 계층에서 초기 동적 상태 조건(Live Query) 8종의 읽기 전용 Evaluator를
/// [L0] Core NarrativeConditionRegistry에 등록하고 런타임 대화 라우팅 해석을 중계하는 브릿지입니다.
/// (P109003 계층 규칙: L0/L1이 L3에 역참조하지 않고 L3가 L0 레지스트리에 콜백을 주입합니다.)
/// </summary>
public static class NarrativeRuntimeConditions
{
    private static bool _isRegistered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _isRegistered = false;
        NarrativeConditionRegistry.ClearEvaluators();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void RegisterRuntimeEvaluators()
    {
        EnsureRegistered();
    }

    /// <summary>
    /// 8종 내장 동적 상태 조건의 런타임 읽기 전용 Evaluator가 등록되어 있음을 보장합니다.
    /// </summary>
    public static void EnsureRegistered(bool force = false)
    {
        if (_isRegistered && !force)
        {
            return;
        }

        NarrativeConditionRegistry.RegisterBuiltInDefinitions();

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyIsUsed,
            (_, ctx) => NarrativeQueryValue.FromBool(ctx != null && ctx.IsInteractableUsed));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyHasRelic,
            (targetId, _) => NarrativeQueryValue.FromBool(EvaluateHasRelic(targetId)));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyHasCard,
            (targetId, _) => NarrativeQueryValue.FromBool(EvaluateHasCard(targetId)));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyGold,
            (_, __) => NarrativeQueryValue.FromInt(EvaluateGold()));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyHpRatio,
            (_, __) => NarrativeQueryValue.FromFloat(EvaluateHpRatio()));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyWeaponClass,
            (_, __) => NarrativeQueryValue.FromString(EvaluateWeaponClass()));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyFloor,
            (_, __) => NarrativeQueryValue.FromInt(EvaluateFloor()));

        NarrativeConditionRegistry.RegisterEvaluator(
            NarrativeConditionRegistry.KeyIsInDungeon,
            (_, __) => NarrativeQueryValue.FromBool(EvaluateIsInDungeon()));

        _isRegistered = true;
    }

    /// <summary>
    /// 현재 런타임 상태(ModLoader.DialogueRouteDatabase + Player.narrativeProgress + Live Query + Lua Predicate)로
    /// 대상 targetKey의 최적 대화를 해석합니다.
    /// </summary>
    public static DialogueRouteResolution ResolveRuntimeRoute(
        string targetKey,
        NarrativeConditionContext context = null,
        string fallbackDialogueId = null,
        List<DialogueRouteCandidateTrace> outTraces = null)
    {
        EnsureRegistered();

        Player player = ResolvePlayer();
        INarrativeFlagReader flagReader = player != null ? player.narrativeProgress : null;
        IReadOnlyDictionary<string, NarrativeFlagData> flagDefs =
            ModLoader.Instance != null ? ModLoader.Instance.NarrativeFlagDatabase : null;
        IEnumerable<DialogueRouteData> routes =
            ModLoader.Instance != null && ModLoader.Instance.DialogueRouteDatabase != null
                ? (IEnumerable<DialogueRouteData>)ModLoader.Instance.DialogueRouteDatabase.Values
                : Array.Empty<DialogueRouteData>();

        NarrativeConditionContext effectiveContext = context ?? new NarrativeConditionContext();
        if (string.IsNullOrEmpty(effectiveContext.TargetKey))
        {
            effectiveContext.TargetKey = targetKey ?? string.Empty;
        }

        if (effectiveContext.LuaPredicateEvaluator == null)
        {
            effectiveContext.LuaPredicateEvaluator = (predicateName, ctx) =>
            {
                if (LuaManager.Instance == null || !LuaManager.IsLuaEnvValid)
                {
                    return false;
                }

                var api = new NarrativePredicateApi(flagReader, ctx, flagDefs);
                return LuaManager.Instance.EvaluatePredicate(predicateName, api);
            };
        }

        return DialogueRouter.Resolve(
            targetKey,
            routes,
            flagReader,
            effectiveContext,
            flagDefs,
            fallbackDialogueId: fallbackDialogueId,
            fallbackUsedStartNodeId: "USED",
            outTraces: outTraces);
    }

    private static Player ResolvePlayer()
    {
        return GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
    }

    private static bool EvaluateHasRelic(string relicId)
    {
        if (string.IsNullOrWhiteSpace(relicId)) return false;
        Player player = ResolvePlayer();
        if (player == null || player.relicManager == null) return false;

        string key = relicId.Trim();
        var relics = player.relicManager.GetRelics();
        if (relics == null) return false;

        for (int i = 0; i < relics.Count; i++)
        {
            Relic r = relics[i];
            if (r != null && r.Data != null && string.Equals(r.Data.relicName, key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool EvaluateHasCard(string cardId)
    {
        if (string.IsNullOrWhiteSpace(cardId)) return false;
        Player player = ResolvePlayer();
        if (player == null || player.deck == null) return false;

        string key = cardId.Trim();
        var cards = player.deck.GetCards();
        if (cards == null) return false;

        for (int i = 0; i < cards.Count; i++)
        {
            Card c = cards[i];
            if (c != null && string.Equals(c.cardName, key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static int EvaluateGold()
    {
        Player player = ResolvePlayer();
        return (player != null && player.playerStat != null) ? player.playerStat.InGameCurrencyGold : 0;
    }

    private static float EvaluateHpRatio()
    {
        Player player = ResolvePlayer();
        if (player == null || player.character == null) return 0f;

        float maxHp = player.character.curCharacterStat != null
            ? player.character.curCharacterStat.maxHealth
            : player.character.maxHealth;
        if (maxHp <= 0.0001f) return 0f;

        return Mathf.Clamp01(player.character.curHealth / maxHp);
    }

    private static string EvaluateWeaponClass()
    {
        Player player = ResolvePlayer();
        return player != null ? GameItem.Types.WeaponClassRegistry.GetCanonicalKey(player.CurrentWeaponClass) : string.Empty;
    }

    private static int EvaluateFloor()
    {
        if (!EvaluateIsInDungeon() || RunManager.instance == null)
        {
            return -1;
        }

        return RunManager.instance.currentExploreMapFloor;
    }

    private static bool EvaluateIsInDungeon()
    {
        return GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon;
    }
}
