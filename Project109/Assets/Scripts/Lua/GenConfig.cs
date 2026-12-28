using UnityEngine;
using System;
using System.Collections.Generic;
using XLua;

public static class GenConfig
{
    // XLua가 Lua에서 C#을 호출할 때 필요한 바인딩 코드를 생성할 타입 목록
    [LuaCallCSharp]
    public static List<Type> LuaCallCSharp = new List<Type>()
    {
        // Core Game Types
        typeof(PlayerStat),
        typeof(CharacterStat),
        typeof(CustomStatEntry),
        typeof(CardData),
        typeof(CardUpgradeTier),
        typeof(CardUpgradeOptionData),
        typeof(Card),
        typeof(BattleDeck),
        typeof(PlayerBattleController),
        typeof(RelicData),
        typeof(Relic),
        typeof(Player),
        typeof(Character),
        typeof(RelicManager),
        typeof(DialogueManager),

        // Yaml / Data Types
        typeof(ChoiceData),
        typeof(DialogueData),
        typeof(DialogueRouteData),
        typeof(NarrativeFlagData),
        typeof(NarrativeConditionData),
        typeof(NarrativeConditionContext),
        typeof(NarrativePredicateApi),
        typeof(InteractableData),
        typeof(InteractableObject),
        typeof(ShopNPC),
        typeof(RestoreBonfire),
        typeof(RewardChest),
        typeof(RewardData),
        typeof(DropTableData),
        typeof(EffectClockType),
        typeof(EffectExpirationType),
        typeof(EffectData),
        typeof(Effect),
        typeof(EffectManager),
        typeof(RunManager),
        typeof(BattleManager),
        typeof(CharacterMove),
        typeof(Tile),
        typeof(GameMap),
        typeof(DestructibleObject),
        typeof(EnemyIntentInfo),
        typeof(EnemyIntentType),
        typeof(LookDirection),
        typeof(FacingZone),
        typeof(FacingHitRelation),
        typeof(FacingOriginMode),
        typeof(HexMath),
        typeof(CombatFacing),
        typeof(ExploreNode),
        typeof(EncounterData),
        typeof(EncountType),
        typeof(NPCUnitController),
        typeof(Vector2Int),

        // UnityEngine Whitelist (LuaManager.InitLuaEnv 노출 동기화)
        typeof(UnityEngine.Debug),
        typeof(UnityEngine.Mathf),
        typeof(UnityEngine.Random),
        typeof(UnityEngine.Vector3),
        typeof(UnityEngine.Vector2),

        // Event Payloads & Flags
        typeof(EventStructs.DamageInfo),
        typeof(EventStructs.DamagePreviewInfo),
        typeof(EventStructs.HealInfo),
        typeof(EventStructs.StaminaInfo),
        typeof(EventStructs.TurnEndStaminaInfo),
        typeof(EventStructs.ShieldInfo),
        typeof(EventStructs.CardInfo),
        typeof(EventStructs.MoveInfo),
        typeof(EventStructs.EffectInfo),
        typeof(CardTag),
        typeof(UnitTag),
        typeof(StatTargetRegistry),
        typeof(StatTargetMetadata),
        typeof(StatModifierOp),
        typeof(StatModifierLifetime),
        typeof(StatModifier),
        typeof(EventStructs.DamageFlag),
        typeof(EventStructs.HealFlag),
        typeof(EventStructs.StaminaFlag),
        typeof(EventStructs.ShieldFlag),
        typeof(EventStructs.CardFlag),
        typeof(EventStructs.MoveFlag),
        typeof(EventStructs.EffectFlag),
        typeof(CharacterFaction),
        typeof(HazardTargetFaction),
        typeof(EventStructs.DamageTypeRegistry),
        typeof(GameItem.Types.WeaponClassRegistry),
        typeof(LocationTypeRegistry),
        typeof(CombatVFXPresetRegistry),
        typeof(CombatVFXPresetMetadata),
        typeof(CombatVFXServiceLocator),
        typeof(CombatVFXRequest),
        typeof(ICombatVFXService),
        typeof(EventPriority),

        // Collections
        typeof(List<CardData>),
        typeof(List<Card>),
        typeof(List<RelicData>),
        typeof(List<Relic>),
        typeof(IReadOnlyList<Relic>),
        typeof(List<int>),
        typeof(List<float>),
        typeof(List<string>),
    };

    // XLua 값 타입(순수 struct 및 enum) 전달 시 박싱(GC Alloc)을 제거할 타입 목록
    // 주의: Vector2Int/Vector3Int는 내부 좌표가 private 필드(m_X/m_Y/m_Z)이므로 GCOptimize에 넣으면
    // PackUnpack.cs가 빈 0바이트 패커를 생성해 Lua로 전달되는 모든 좌표가 (0, 0)으로 깨집니다.
    [GCOptimize]
    public static List<Type> GCOptimize = new List<Type>()
    {
        typeof(LookDirection),
        typeof(FacingZone),
        typeof(FacingHitRelation),
        typeof(FacingOriginMode),
        typeof(EffectClockType),
        typeof(EffectExpirationType),
        typeof(EnemyIntentInfo),
        typeof(EnemyIntentType),
        typeof(StatModifierOp),
        typeof(StatModifierLifetime),
        typeof(EventStructs.DamageFlag),
        typeof(EventStructs.HealFlag),
        typeof(EventStructs.StaminaFlag),
        typeof(EventStructs.ShieldFlag),
        typeof(EventStructs.CardFlag),
        typeof(EventStructs.MoveFlag),
        typeof(EventStructs.EffectFlag),
        typeof(CharacterFaction),
        typeof(HazardTargetFaction),
        typeof(EventPriority),
        typeof(EncountType),
        typeof(CardUpgradeTier),
    };

    // XLua가 C#에서 Lua(인터페이스/델리게이트 프록시)를 호출할 때 필요한 코드를 생성할 타입 목록
    [CSharpCallLua]
    public static List<Type> CSharpCallLua = new List<Type>()
    {
        // Delegates
        typeof(Action),
        typeof(CanSelectDialogueChoice),
        typeof(ExecuteDialogueChoice),
        typeof(GetDialogueChoiceDescription),
        typeof(IsDialogueChoiceVisible),
        typeof(Func<LuaTable, LuaTable>),
        typeof(Action<LuaTable, Card, Character>),
        typeof(Action<LuaTable, Card, Character, BattleDeck>),
        typeof(Action<LuaTable, EventStructs.CardInfo>),
        typeof(Func<LuaTable, Card, Character, bool>),
        typeof(Func<LuaTable, Card, string, string>),
        typeof(Action<LuaTable, Effect>),
        typeof(Action<LuaTable, Effect, Character, Character, int, float>),
        typeof(Action<LuaTable, Effect, int, float>),
        typeof(Func<LuaTable, Effect, string, string>),
        typeof(Action<LuaTable, Relic, Player>),
        typeof(Func<LuaTable, Relic, string, string>),
        typeof(Action<LuaTable, CardTag, Card>),
        typeof(Action<LuaTable, CardTag>),
        typeof(Action<LuaTable, UnitTag, Character>),
        typeof(Action<LuaTable, UnitTag>),
        typeof(Action<LuaTable, Character, NPCUnitController>),
        typeof(Action<LuaTable, Character, int>),
        typeof(Func<LuaTable, Character, LuaTable>),
        typeof(Func<LuaTable, Character, string>),
        typeof(Func<LuaTable, string>),

        // Character Event Interfaces (Damage)
        typeof(IOnBeforeDealDamage),
        typeof(IOnBeforeTakeDamage),
        typeof(IOnAfterDealDamage),
        typeof(IOnAfterTakeDamage),
        typeof(IOnBreakShield),
        typeof(IOnShieldBroken),
        typeof(IOnKill),
        typeof(IOnAfterCollision),

        // Character Event Interfaces (Heal)
        typeof(IOnBeforeGiveHeal),
        typeof(IOnBeforeTakeHeal),
        typeof(IOnAfterGiveHeal),
        typeof(IOnAfterTakeHeal),

        // Character Event Interfaces (Shield)
        typeof(IOnBeforeGiveShield),
        typeof(IOnBeforeTakeShield),
        typeof(IOnAfterGiveShield),
        typeof(IOnAfterTakeShield),

        // Character Event Interfaces (Stamina)
        typeof(IOnBeforeSpendStamina),
        typeof(IOnAfterSpendStamina),
        typeof(IOnBeforeTakeStamina),
        typeof(IOnAfterTakeStamina),
        typeof(IOnBeforeGiveStamina),
        typeof(IOnAfterGiveStamina),
        typeof(IOnCalculateTurnEndStamina),

        // Character Event Interfaces (Move)
        typeof(IOnBeforeMove),
        typeof(IOnAfterMove),
        typeof(IOnBeforeForcedMove),
        typeof(IOnAfterForcedMove),

        // Character Event Interfaces (Battle/Turn)
        typeof(IOnBattleStart),
        typeof(IOnBattleEnd),
        typeof(IOnTurnStart),
        typeof(IOnTurnEnd),
        typeof(IOnDeath),

        // Character Event Interfaces (Card)
        typeof(IOnBeforeUseCard),
        typeof(IOnAfterUseCard),
        typeof(IOnTryUseCard),
        typeof(IOnDiscardCard),
        typeof(IOnDrawCard),
        typeof(IOnExhaustCard),
        typeof(IOnShuffleDeck),
        typeof(IOnEraseCard),

        // Character Event Interfaces (Effect)
        typeof(IOnBeforeGiveEffect),
        typeof(IOnBeforeTakeEffect),
        typeof(IOnAfterGiveEffect),
        typeof(IOnAfterTakeEffect),
        typeof(IOnBeforeRemoveEffect),
        typeof(IOnAfterRemoveEffect),

        // Player Event Interfaces
        typeof(IOnAddRelic),
        typeof(IOnRemoveRelic),
        typeof(IOnAddCard),
        typeof(IOnRemoveCard),
        typeof(IOnCardUpgrade),
        typeof(IOnCardsRefreshed),
        typeof(IOnAddGold),
        typeof(IOnRemoveGold),
        typeof(IOnAddMemorySharp),
        typeof(IOnRemoveMemorySharp),
    };
}
