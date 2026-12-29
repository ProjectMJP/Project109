using EventStructs;
using System;
using System.Collections.Generic;
using UnityEngine;

public enum CharacterState
{
    Idle,
    Move,
    Attack,
    Skill,
    Hit,
    Die
}

public enum CharacterFaction
{
    Player,
    Ally,
    Enemy,
    Neutral
}

public class Character : MonoBehaviour, IDamageable
{
    // 캐릭터 진영 소속 정보
    public CharacterFaction faction = CharacterFaction.Enemy;
    CharacterFaction IDamageable.faction => faction;

    /// <summary>
    /// ATB 스태미나 충전 및 자동 행동 턴 보유 여부 (false인 소환수는 ATB 틱 및 타임라인 슬롯에서 제외됩니다).
    /// </summary>
    public bool hasATBTurn = true;

    /// <summary>
    /// 적 AI 최우선 타깃(도발 어그로) 여부입니다.
    /// </summary>
    public bool isTaunt = false;

    /// <summary>
    /// 이 캐릭터에 부착된 유닛 태그 이름 집합 (대소문자 무시, 중복 부착 방지 및 빠른 조회용)
    /// </summary>
    private readonly HashSet<string> _unitTagNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 이 캐릭터에 부착된 런타임 UnitTag 인스턴스 목록 (UI 툴팁 연동용 읽기 전용 뷰)
    /// </summary>
    private readonly List<UnitTag> _attachedUnitTags = new List<UnitTag>();
    public IReadOnlyList<UnitTag> AttachedUnitTags => _attachedUnitTags;

    /// <summary>
    /// 강제 이동(넉백) 면역 여부를 반환합니다. 상시 버프 "Immovable"(부동) 보유 여부로 단일 판정됩니다.
    /// </summary>
    public bool IsKnockbackImmune => effectManager != null && effectManager.HasEffect("Immovable");

    /// <summary>
    /// 지정한 유닛 태그의 보유 여부를 반환합니다.
    /// </summary>
    public bool HasUnitTag(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return false;
        return _unitTagNames.Contains(tagName);
    }

    /// <summary>
    /// 유닛 태그를 부착하고 Scripts/UnitTags/{tagName}.lua 프로토타입이 있으면 런타임 인스턴스를 초기화·바인딩합니다.
    /// </summary>
    public void AddUnitTag(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return;
        if (_unitTagNames.Contains(tagName)) return;

        _unitTagNames.Add(tagName);

        if (LuaManager.Instance == null || !LuaManager.IsLuaEnvValid) return;

        XLua.LuaTable proto = LuaManager.Instance.GetUnitTagPrototype(tagName);
        if (proto == null) return;

        XLua.LuaTable luaInstance = LuaManager.Instance.NewInstance(proto);
        if (luaInstance != null)
        {
            UnitTag unitTag = new UnitTag(tagName, luaInstance);
            _attachedUnitTags.Add(unitTag);
            unitTag.OnAttached(this);
        }
    }

    /// <summary>
    /// 지정한 이름의 유닛 태그를 제거하고 연결된 Lua 리소스 및 이벤트 구독을 해제합니다.
    /// </summary>
    public bool RemoveUnitTag(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return false;

        bool removed = _unitTagNames.Remove(tagName);
        for (int i = _attachedUnitTags.Count - 1; i >= 0; i--)
        {
            UnitTag ut = _attachedUnitTags[i];
            if (ut != null && string.Equals(ut.tagName, tagName, StringComparison.OrdinalIgnoreCase))
            {
                _attachedUnitTags.RemoveAt(i);
                ut.OnDetached();
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>
    /// 부착된 모든 유닛 태그를 해제하고 Lua 리소스를 정리합니다.
    /// </summary>
    public void ClearUnitTags()
    {
        _unitTagNames.Clear();
        for (int i = _attachedUnitTags.Count - 1; i >= 0; i--)
        {
            UnitTag ut = _attachedUnitTags[i];
            _attachedUnitTags.RemoveAt(i);
            ut?.OnDetached();
        }
    }

    /// <summary>이번 턴 동안 원래 광분을 소모하는 카드의 광분 소모를 0으로 만드는 플래그 (끝없는 광기).</summary>
    public bool isFreeFrenzyThisTurn = false;

    /// <summary>광전사의 해방 파워 활성화 여부 (광분 미소모 카드 코스트 -2, 광분 1 소모).</summary>
    public bool isBerserkerUnleashed = false;

    /// <summary>충격 역류 파워 활성화 여부 (밀치지 않고 모든 공격이 벽 충돌 강제 발동 + 충돌 피해 50% 자가 피해).</summary>
    public bool isShockwaveBacklashActive = false;

    /// <summary>폭주기관차(Juggernaut) 버프 활성화 여부 (단일 근접 공격 첫 타격에 Charge 부여 및 공격 후 밀치기·대시 전진).</summary>
    public bool isJuggernautActive = false;

    /// <summary>현재 카드의 첫 직접 공격 1회에 DamageFlag.Charge를 주입하기 위한 임시 플래그입니다 (Preview 시 미소비).</summary>
    public bool pendingJuggernautChargeInjection = false;

    /// <summary>현재 실행 중인 카드의 직접 공격 피해 합계를 집계 중인지 여부입니다.</summary>
    public bool isTrackingCardDamage = false;

    /// <summary>직전(또는 현재) 카드 실행에서 적에게 입힌 총 확정 피해 합계입니다 (폭주기관차 넉백 충돌 피해 기준).</summary>
    public float lastCardTotalDamage { get; set; } = 0f;

    /// <summary>이번 턴 MoveFlag.Dash로 실제 이동한 누적 칸수입니다 (턴 종료 시 0 초기화, 돌격수의 박차 등 참조).</summary>
    public int dashMoveStack { get; set; } = 0;

    /// <summary>이번 턴 대시 이동 스택을 지정한 칸수만큼 누적합니다.</summary>
    public void AddDashMoveStack(int tiles)
    {
        if (tiles > 0)
        {
            dashMoveStack += tiles;
        }
    }

    /// <summary>누적된 대시 이동 스택을 모두 소비하고 소비 전 스택 수를 반환합니다.</summary>
    public int ConsumeAllDashMoveStack()
    {
        int consumed = dashMoveStack;
        dashMoveStack = 0;
        return consumed;
    }

    /// <summary>카드 실행 중 적에게 입힌 총 피해 합계 집계를 시작합니다.</summary>
    public void BeginCardDamageTracking()
    {
        lastCardTotalDamage = 0f;
        isTrackingCardDamage = true;
    }

    /// <summary>카드 실행 중 총 피해 합계 집계를 종료합니다 (lastCardTotalDamage 값은 AfterUseCard 참조를 위해 유지).</summary>
    public void EndCardDamageTracking()
    {
        isTrackingCardDamage = false;
    }

    /// <summary>카드 데이터 설명에 [keyword.Charge] 키워드가 포함되어 있는지 확인합니다.</summary>
    public static bool HasChargeKeyword(CardData cardData)
    {
        return cardData != null &&
               !string.IsNullOrEmpty(cardData.description) &&
               cardData.description.IndexOf("[keyword.Charge]", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// 폭주기관차(Juggernaut)의 DamageFlag.Charge 1회 주입 대상(단일 근접 공격)인지 판별합니다.
    /// 조건: Attack + Directional + 사거리 1 + 추가 효과 범위 없음 + [keyword.Charge] 없음.
    /// </summary>
    public static bool IsJuggernautChargeEligible(Card card)
    {
        if (card == null || card.cardData == null) return false;

        CardData data = card.cardData;
        if (!string.Equals(data.cardType, "Attack", StringComparison.OrdinalIgnoreCase)) return false;
        if (data.parsedTargetType != CardTypes.TargetType.Directional) return false;
        if (card.GetEffectiveMaxDistance() != 1) return false;

        IReadOnlyList<EffectArea> areas = card.GetEffectiveEffectAreaList();
        if (areas != null)
        {
            for (int i = 0; i < areas.Count; i++)
            {
                if (areas[i] != null && !string.IsNullOrEmpty(areas[i].areaType))
                {
                    return false;
                }
            }
        }

        if (HasChargeKeyword(data)) return false;
        return true;
    }

    private readonly Dictionary<string, float> _collisionWallDamageRatioBonuses = new Dictionary<string, float>(StringComparer.Ordinal);
    private float _collisionWallDamageRatioBonusSum = 0f;
    private float _manualCollisionWallDamageRatioBonus = 0f;

    /// <summary>기본 벽 충돌 피해 배율(0.5f)에 가산되는 보너스입니다 (거인의 건틀릿 +0.25f, sourceId 집계).</summary>
    public float collisionWallDamageRatioBonus
    {
        get => Mathf.Max(0f, _manualCollisionWallDamageRatioBonus + _collisionWallDamageRatioBonusSum);
        set => _manualCollisionWallDamageRatioBonus = value;
    }

    public void SetCollisionWallDamageRatioBonus(string sourceId, float bonus)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _collisionWallDamageRatioBonuses[sourceId] = bonus;
        RecalculateCollisionWallDamageRatioBonusSum();
    }

    public bool RemoveCollisionWallDamageRatioBonus(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        if (_collisionWallDamageRatioBonuses.Remove(sourceId))
        {
            RecalculateCollisionWallDamageRatioBonusSum();
            return true;
        }
        return false;
    }

    private void RecalculateCollisionWallDamageRatioBonusSum()
    {
        float sum = 0f;
        foreach (float bonus in _collisionWallDamageRatioBonuses.Values)
        {
            sum += bonus;
        }
        _collisionWallDamageRatioBonusSum = sum;
    }

    private readonly HashSet<string> _fullUnitCollisionDamageSources = new HashSet<string>(StringComparer.Ordinal);
    private int _manualFullUnitCollisionDamageCount = 0;

    /// <summary>유닛 간 충돌 시 피해를 절반으로 나누지 않고 벽 충돌과 동일한 정량 피해를 양쪽에 적용하는 활성 카운트입니다 (도미노 쐐기, sourceId 집계).</summary>
    public int fullUnitCollisionDamageCount
    {
        get => Mathf.Max(0, _manualFullUnitCollisionDamageCount + _fullUnitCollisionDamageSources.Count);
        set => _manualFullUnitCollisionDamageCount = Mathf.Max(0, value);
    }

    public void AddFullUnitCollisionDamageSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _fullUnitCollisionDamageSources.Add(sourceId);
    }

    public bool RemoveFullUnitCollisionDamageSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        return _fullUnitCollisionDamageSources.Remove(sourceId);
    }

    private readonly HashSet<string> _reflectedShieldDoubleSources = new HashSet<string>(StringComparer.Ordinal);
    private int _manualReflectedShieldDoubleCount = 0;

    /// <summary>가시 등 반사 피해(DamageFlag.Reflected)가 적 방어도에 2배 피해를 적용하는 활성 카운트입니다 (가시 연마기, sourceId 집계).</summary>
    public int reflectedShieldDoubleCount
    {
        get => Mathf.Max(0, _manualReflectedShieldDoubleCount + _reflectedShieldDoubleSources.Count);
        set => _manualReflectedShieldDoubleCount = Mathf.Max(0, value);
    }

    public void AddReflectedShieldDoubleSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _reflectedShieldDoubleSources.Add(sourceId);
    }

    public bool RemoveReflectedShieldDoubleSource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        return _reflectedShieldDoubleSources.Remove(sourceId);
    }

    private readonly Dictionary<string, int> _frenzyConsumeNextAttackBonuses = new Dictionary<string, int>(StringComparer.Ordinal);
    private int _frenzyConsumeNextAttackBonusSum = 0;
    private int _manualFrenzyConsumeNextAttackBonus = 0;

    /// <summary>광분(Frenzy) 1스택 소모 시 이번 턴 다음 직접 공격에 가산되는 기본 피해량입니다 (피에 굶주린 검 +6, sourceId 집계).</summary>
    public int frenzyConsumeNextAttackBonus
    {
        get => Mathf.Max(0, _manualFrenzyConsumeNextAttackBonus + _frenzyConsumeNextAttackBonusSum);
        set => _manualFrenzyConsumeNextAttackBonus = Mathf.Max(0, value);
    }

    public void SetFrenzyConsumeNextAttackBonus(string sourceId, int bonus)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        _frenzyConsumeNextAttackBonuses[sourceId] = bonus;
        RecalculateFrenzyConsumeNextAttackBonusSum();
    }

    public bool RemoveFrenzyConsumeNextAttackBonus(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;
        if (_frenzyConsumeNextAttackBonuses.Remove(sourceId))
        {
            RecalculateFrenzyConsumeNextAttackBonusSum();
            return true;
        }
        return false;
    }

    private void RecalculateFrenzyConsumeNextAttackBonusSum()
    {
        int sum = 0;
        foreach (int bonus in _frenzyConsumeNextAttackBonuses.Values)
        {
            sum += bonus;
        }
        _frenzyConsumeNextAttackBonusSum = sum;
    }

    /// <summary>
    /// sourceId 기반 상시 피해 유형 면역 엔트리입니다.
    /// </summary>
    public struct DamageTypeImmunityEntry
    {
        public string sourceId;
        public int damageTypeID;
        public bool isBattleScoped;
    }

    private readonly List<DamageTypeImmunityEntry> _damageTypeImmunities = new List<DamageTypeImmunityEntry>();
    public IReadOnlyList<DamageTypeImmunityEntry> DamageTypeImmunities => _damageTypeImmunities;

    /// <summary>
    /// 지정한 sourceId로 특정 피해 유형 ID(DamageTypeRegistry)에 대한 상시 면역을 등록합니다.
    /// HPLoss(NoTargetEvents) 피해에도 동일하게 적용됩니다.
    /// </summary>
    public void AddDamageTypeImmunity(string sourceId, int damageTypeID, bool isBattleScoped = false)
    {
        if (string.IsNullOrEmpty(sourceId) || damageTypeID < 0) return;

        for (int i = 0; i < _damageTypeImmunities.Count; i++)
        {
            DamageTypeImmunityEntry existing = _damageTypeImmunities[i];
            if (existing.sourceId == sourceId && existing.damageTypeID == damageTypeID)
            {
                existing.isBattleScoped = isBattleScoped;
                _damageTypeImmunities[i] = existing;
                return;
            }
        }

        _damageTypeImmunities.Add(new DamageTypeImmunityEntry
        {
            sourceId = sourceId,
            damageTypeID = damageTypeID,
            isBattleScoped = isBattleScoped
        });
    }

    /// <summary>
    /// 지정한 sourceId로 피해 유형 이름(DamageTypeRegistry 키)에 대한 상시 면역을 등록합니다.
    /// </summary>
    public void AddDamageTypeImmunity(string sourceId, string damageTypeName, bool isBattleScoped = false)
    {
        int id = DamageTypeRegistry.GetId(damageTypeName);
        if (id >= 0)
        {
            AddDamageTypeImmunity(sourceId, id, isBattleScoped);
        }
    }

    /// <summary>
    /// 지정한 sourceId로 등록된 모든 피해 유형 면역을 제거합니다.
    /// </summary>
    public bool RemoveDamageTypeImmunity(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return false;

        bool removed = false;
        for (int i = _damageTypeImmunities.Count - 1; i >= 0; i--)
        {
            if (_damageTypeImmunities[i].sourceId == sourceId)
            {
                _damageTypeImmunities.RemoveAt(i);
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>
    /// 지정한 sourceId와 특정 피해 유형 ID에 해당하는 면역만 제거합니다.
    /// </summary>
    public bool RemoveDamageTypeImmunity(string sourceId, int damageTypeID)
    {
        if (string.IsNullOrEmpty(sourceId) || damageTypeID < 0) return false;

        bool removed = false;
        for (int i = _damageTypeImmunities.Count - 1; i >= 0; i--)
        {
            if (_damageTypeImmunities[i].sourceId == sourceId && _damageTypeImmunities[i].damageTypeID == damageTypeID)
            {
                _damageTypeImmunities.RemoveAt(i);
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>
    /// 지정한 sourceId와 피해 유형 이름에 해당하는 면역만 제거합니다.
    /// </summary>
    public bool RemoveDamageTypeImmunity(string sourceId, string damageTypeName)
    {
        int id = DamageTypeRegistry.GetId(damageTypeName);
        if (id < 0) return false;
        return RemoveDamageTypeImmunity(sourceId, id);
    }

    /// <summary>
    /// 현재 캐릭터가 지정한 피해 유형 ID에 면역인지 여부를 무할당으로 판정합니다.
    /// </summary>
    public bool IsImmuneToDamageType(int damageTypeID)
    {
        if (damageTypeID < 0 || _damageTypeImmunities.Count == 0) return false;

        for (int i = 0; i < _damageTypeImmunities.Count; i++)
        {
            if (_damageTypeImmunities[i].damageTypeID == damageTypeID)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 현재 캐릭터가 지정한 피해 유형 이름(DamageTypeRegistry 키)에 면역인지 여부를 판정합니다.
    /// </summary>
    public bool IsImmuneToDamageType(string damageTypeName)
    {
        int id = DamageTypeRegistry.GetId(damageTypeName);
        return id >= 0 && IsImmuneToDamageType(id);
    }

    /// <summary>
    /// 전투 한정(isBattleScoped = true)으로 등록된 피해 유형 면역을 일괄 정리합니다.
    /// </summary>
    public void ClearBattleDamageTypeImmunities()
    {
        for (int i = _damageTypeImmunities.Count - 1; i >= 0; i--)
        {
            if (_damageTypeImmunities[i].isBattleScoped)
            {
                _damageTypeImmunities.RemoveAt(i);
            }
        }
    }

    /// <summary>이번 턴 다음 직접 공격 1회에 가산 후 소비되는 누적 보너스 피해량입니다.</summary>
    public int nextAttackFlatDamageBonusThisTurn = 0;

    /// <summary>NPCUnitData의 몬스터 등급 문자열(Minion/Normal/Elite/Boss)입니다 (전사의 뿔잔 등 참조).</summary>
    public string unitMonsterType = string.Empty;

    /// <summary>보스 유닛 여부입니다.</summary>
    public bool isBossUnit = false;

    /// <summary>엘리트 또는 보스 몬스터인지 여부를 반환합니다.</summary>
    public bool IsEliteOrBoss =>
        isBossUnit ||
        string.Equals(unitMonsterType, "Elite", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(unitMonsterType, "Boss", StringComparison.OrdinalIgnoreCase);

    /// <summary>지난 내 턴 종료 이후 실드(보호막)로 막아낸 누적 피해량입니다 (응징의 일격 등 참조).</summary>
    public float shieldBlockedDamageSinceLastTurnEnd { get; private set; }

    public void ResetShieldBlockedDamage()
    {
        shieldBlockedDamageSinceLastTurnEnd = 0f;
    }

    /// <summary>
    /// 상대 캐릭터가 나와 적대적인 관계인지 판별합니다.
    /// </summary>
    public bool IsHostileTo(Character other)
    {
        if (other == null || other.isDead) return false;

        // 중립(Neutral) 진영은 누구와도 서로 적대하지 않음
        if (this.faction == CharacterFaction.Neutral || other.faction == CharacterFaction.Neutral)
            return false;

        // 플레이어(Player)와 아군 소환수(Ally)는 아군 진영이므로 서로 적대하지 않음
        if ((this.faction == CharacterFaction.Player || this.faction == CharacterFaction.Ally) &&
            (other.faction == CharacterFaction.Player || other.faction == CharacterFaction.Ally))
        {
            return false;
        }

        // 그 외 진영이 다를 경우 적대 관계로 판별
        return this.faction != other.faction;
    }

    /// <summary>
    /// 상대 캐릭터가 나와 동맹 관계인지 판별합니다.
    /// </summary>
    public bool IsFriendlyTo(Character other)
    {
        if (other == null) return false;
        return !IsHostileTo(other) && (this.faction != CharacterFaction.Neutral && other.faction != CharacterFaction.Neutral);
    }

    #region CharacterStat

    /// <summary>기본 플레이어 최대 스태미나 (12칸 정수 스케일).</summary>
    public const float DefaultMaxStamina = 12f;

    /// <summary>기본 플레이어 초당 스태미나 회복 속도 (초당 4 회복).</summary>
    public const float DefaultStaminaRegenPerSecond = 4f;

    /// <summary>기본 플레이어 1칸 이동 스태미나 비용 (12칸 정수 스케일 기준 4).</summary>
    public const int DefaultMoveStaminaCost = CharacterStat.DefaultMoveStaminaCost;

    /// <summary>이동 1칸당 스태미나 비용의 전역 최소 하한 (할인 중첩 시 최소 1).</summary>
    public const int MinMoveStaminaCost = CharacterStat.MinMoveStaminaCost;

    /// <summary>전투 중 MaxStamina의 전역 최소 하한 (상한 없음).</summary>
    public const float MinMaxStamina = 4f;

    /// <summary>전투 중 StaminaRegenPerSecond의 전역 최소 하한 (초당 0.5 회복, 상한 없음).</summary>
    public const float MinStaminaRegenPerSecond = 0.5f;

    /// <summary>정수 스태미나 FloorToInt 경계 보정용 Epsilon.</summary>
    public const float StaminaBoundaryEpsilon = 1e-4f;

    private const double StaminaChargeDoubleEpsilon = 1e-5;

    /// <summary>
    /// 시간 기반 상태이상 감쇠 주기 비율(%) 변조 항목입니다.
    /// cycleExtensionPercent가 +0.5f이면 감쇠 주기가 1.5배로 연장(감쇠 속도 1/1.5배)됩니다.
    /// </summary>
    public struct EffectDurationRateModifier
    {
        public string sourceId;
        public string effectName;
        public float cycleExtensionPercent;
        public bool isBattleScoped;
    }

    private readonly List<EffectDurationRateModifier> _effectDurationRateModifiers = new List<EffectDurationRateModifier>();

    /// <summary>
    /// 시간 기반 상태이상의 자연 감쇠 주기를 비율(%)로 변조합니다.
    /// effectName이 비어 있으면 모든 Time 상태이상에 적용됩니다.
    /// </summary>
    public void AddOrRefreshEffectDurationRateModifier(
        string sourceId,
        string effectName,
        float cycleExtensionPercent,
        bool isBattleScoped = true)
    {
        string key = sourceId ?? string.Empty;
        string targetEffect = effectName ?? string.Empty;

        if (!string.IsNullOrEmpty(key))
        {
            for (int i = 0; i < _effectDurationRateModifiers.Count; i++)
            {
                EffectDurationRateModifier existing = _effectDurationRateModifiers[i];
                if (existing.sourceId == key && existing.effectName == targetEffect)
                {
                    existing.cycleExtensionPercent = cycleExtensionPercent;
                    existing.isBattleScoped = isBattleScoped;
                    _effectDurationRateModifiers[i] = existing;
                    return;
                }
            }
        }

        _effectDurationRateModifiers.Add(new EffectDurationRateModifier
        {
            sourceId = key,
            effectName = targetEffect,
            cycleExtensionPercent = cycleExtensionPercent,
            isBattleScoped = isBattleScoped
        });
    }

    public void RemoveEffectDurationRateModifier(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return;
        for (int i = _effectDurationRateModifiers.Count - 1; i >= 0; i--)
        {
            if (_effectDurationRateModifiers[i].sourceId == sourceId)
            {
                _effectDurationRateModifiers.RemoveAt(i);
            }
        }
    }

    public void ClearBattleEffectDurationModifiers()
    {
        for (int i = _effectDurationRateModifiers.Count - 1; i >= 0; i--)
        {
            if (_effectDurationRateModifiers[i].isBattleScoped)
            {
                _effectDurationRateModifiers.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// 지정한 시간 기반 상태이상의 감쇠 속도 배율을 반환합니다.
    /// cycleExtensionPercent = +0.5f이면 1 / 1.5배 속도로 감쇠하여 주기가 50% 연장됩니다.
    /// </summary>
    public float GetEffectDecaySpeedMultiplier(string effectName)
    {
        if (_effectDurationRateModifiers.Count == 0) return 1f;

        float totalExtension = 0f;
        for (int i = 0; i < _effectDurationRateModifiers.Count; i++)
        {
            EffectDurationRateModifier mod = _effectDurationRateModifiers[i];
            if (string.IsNullOrEmpty(mod.effectName) ||
                (!string.IsNullOrEmpty(effectName) && string.Equals(mod.effectName, effectName, StringComparison.Ordinal)))
            {
                totalExtension += mod.cycleExtensionPercent;
            }
        }

        float cycleMultiplier = Mathf.Max(0.2f, 1f + totalExtension);
        return 1f / cycleMultiplier;
    }

    [SerializeField]
    private CharacterStat _characterStat;

    private CharacterStat _baseCharacterStat;
    private readonly List<StatModifier> _statModifiers = new List<StatModifier>();

    // 외부에 노출되는 기본 영구 스탯 (세이브/영구 성장용)
    public CharacterStat baseCharacterStat
    {
        get
        {
            EnsureBaseStatInitialized();
            return _baseCharacterStat;
        }
    }

    // 외부에 노출되는 런타임 현재 스탯 (기본 스탯 + 활성 StatModifier 반영)
    public CharacterStat curCharacterStat => _characterStat;
    public IReadOnlyList<StatModifier> StatModifiers => _statModifiers;

    public EffectManager effectManager;
    public CharacterMove characterMove { get; private set; }
    public BattleDeck activeBattleDeck;

    private void Awake()
    {
        effectManager = new EffectManager(this);
        characterMove = new CharacterMove(this);
        EnsureBaseStatInitialized();
        if (Application.isPlaying && GetComponent<CharacterHitFeedback>() == null)
        {
            gameObject.AddComponent<CharacterHitFeedback>();
        }
        if (Application.isPlaying && GetComponent<CharacterActionMotion>() == null)
        {
            gameObject.AddComponent<CharacterActionMotion>();
        }
        LuaManager.OnBeforeLuaEnvDispose -= CleanupLuaResources;
        LuaManager.OnBeforeLuaEnvDispose += CleanupLuaResources;
    }

    private struct DeferredCollisionFeedback
    {
        public Character target;
        public DamageInfo info;
        public bool emitHitVisual;
    }

    /// <summary>전투 피해 파이프라인 상세 감사 로그 출력 여부 (기본 비활성화, 핫패스 할당 방지).</summary>
    public static bool EnableCombatDamageAuditLog = false;

    private static int _collisionFeedbackDeferDepth;
    private static bool _forceDeferCollisionFeedbackInEditMode;
    private static readonly List<DeferredCollisionFeedback> _pendingDeferredCollisionFeedbacks = new List<DeferredCollisionFeedback>(4);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        EnableCombatDamageAuditLog = false;
        _collisionFeedbackDeferDepth = 0;
        _forceDeferCollisionFeedbackInEditMode = false;
        _pendingDeferredCollisionFeedbacks.Clear();
        OnCharacterDamagedIndicator = null;
        OnCharacterHealedIndicator = null;
        OnCharacterShieldGained = null;
        OnCharacterAnyDied = null;
    }

    private void OnDisable()
    {
        characterMove?.StopMoving(flushPendingForcedMoveCallback: true);
        ClearDamagePreview();
        NotifyActionTelegraphCanceled();
    }

    private void OnDestroy()
    {
        LuaManager.OnBeforeLuaEnvDispose -= CleanupLuaResources;
        CleanupLuaResources();
    }

    /// <summary>
    /// LuaEnv 해제 직전 또는 오브젝트 파괴 시 코루틴(돌진 Lua 콜백 등), 상태이상, EventBus의 Lua 참조를 모두 해제합니다.
    /// </summary>
    private void CleanupLuaResources()
    {
        if (this != null)
        {
            StopAllCoroutines();
        }
        characterMove?.StopMoving(flushPendingForcedMoveCallback: false);
        ClearUnitTags();
        effectManager?.Dispose();
        eventBus?.Clear();
    }

    private void EnsureBaseStatInitialized()
    {
        if (_baseCharacterStat == null && _characterStat != null)
        {
            _baseCharacterStat = CloneStat(_characterStat);
        }
    }

    private static CharacterStat CloneStat(CharacterStat source)
    {
        return source != null ? source.Clone() : null;
    }

    public void InitializeStat(CharacterStat characterStat)
    {
        if (characterStat != null)
        {
            _baseCharacterStat = CloneStat(characterStat);
            if (_baseCharacterStat.moveStaminaCost <= 0)
            {
                _baseCharacterStat.moveStaminaCost = DefaultMoveStaminaCost;
            }
            _characterStat = CloneStat(_baseCharacterStat);
            _statModifiers.Clear();
            _damageTypeImmunities.Clear();
            _manualCollisionWallDamageRatioBonus = 0f;
            _manualFullUnitCollisionDamageCount = 0;
            _manualReflectedShieldDoubleCount = 0;
            _manualFrenzyConsumeNextAttackBonus = 0;

            curHealth = _characterStat.maxHealth;
            curStamina = 0f;
            overflowStamina = 0f;
            _staminaChargeProgress = 0f;
        }
    }

    /// <summary>
    /// 영구 기본 최대 체력을 변경하고 현재 스탯을 재계산합니다. (보상/이벤트 성장용)
    /// </summary>
    public void ModifyBaseMaxHealth(float delta)
    {
        EnsureBaseStatInitialized();
        if (_baseCharacterStat == null) return;

        _baseCharacterStat.maxHealth = Mathf.Max(1f, _baseCharacterStat.maxHealth + delta);
        RecalculateStatTarget(StatTargetRegistry.MaxHealthId, notifyListeners: false);
        if (curHealth > _characterStat.maxHealth)
        {
            curHealth = _characterStat.maxHealth;
        }
    }

    /// <summary>
    /// 정수 스탯 ID(StatTargetRegistry)로 현재 런타임 스탯 값(기본값 + 활성 StatModifier)을 무할당 조회합니다.
    /// </summary>
    public float GetStat(int statId)
    {
        EnsureBaseStatInitialized();
        return _characterStat != null ? _characterStat.GetStatValue(statId) : 0f;
    }

    /// <summary>
    /// 문자열 스탯 키로 현재 런타임 스탯 값을 조회합니다.
    /// </summary>
    public float GetStat(string statKey)
    {
        EnsureBaseStatInitialized();
        return _characterStat != null ? _characterStat.GetStatValue(statKey) : 0f;
    }

    /// <summary>
    /// 정수 스탯 ID로 영구 기본 스탯 값을 무할당 조회합니다.
    /// </summary>
    public float GetBaseStat(int statId)
    {
        EnsureBaseStatInitialized();
        return _baseCharacterStat != null ? _baseCharacterStat.GetStatValue(statId) : 0f;
    }

    /// <summary>
    /// 문자열 스탯 키로 영구 기본 스탯 값을 조회합니다.
    /// </summary>
    public float GetBaseStat(string statKey)
    {
        EnsureBaseStatInitialized();
        return _baseCharacterStat != null ? _baseCharacterStat.GetStatValue(statKey) : 0f;
    }

    /// <summary>
    /// 정수 스탯 ID의 영구 기본 값을 설정하고 현재 스탯을 재계산합니다.
    /// </summary>
    public void SetBaseStat(int statId, float value)
    {
        EnsureBaseStatInitialized();
        if (_baseCharacterStat == null || !StatTargetRegistry.IsRegistered(statId)) return;

        if (statId == StatTargetRegistry.MaxHealthId)
        {
            _baseCharacterStat.maxHealth = Mathf.Max(1f, value);
        }
        else
        {
            _baseCharacterStat.SetStatValue(statId, value, syncSerializedEntries: true);
        }

        RecalculateStatTarget(statId, notifyListeners: true);
    }

    /// <summary>
    /// 문자열 스탯 키의 영구 기본 값을 설정하고 현재 스탯을 재계산합니다.
    /// </summary>
    public void SetBaseStat(string statKey, float value)
    {
        int statId = StatTargetRegistry.GetId(statKey);
        if (statId >= 0)
        {
            SetBaseStat(statId, value);
        }
    }

    /// <summary>
    /// 정수 스탯 ID의 영구 기본 값을 delta만큼 증감하고 현재 스탯을 재계산합니다.
    /// </summary>
    public void ModifyBaseStat(int statId, float delta)
    {
        EnsureBaseStatInitialized();
        if (_baseCharacterStat == null || !StatTargetRegistry.IsRegistered(statId)) return;

        if (statId == StatTargetRegistry.MaxHealthId)
        {
            ModifyBaseMaxHealth(delta);
            return;
        }

        float currentBase = _baseCharacterStat.GetStatValue(statId);
        _baseCharacterStat.SetStatValue(statId, currentBase + delta, syncSerializedEntries: true);
        RecalculateStatTarget(statId, notifyListeners: true);
    }

    /// <summary>
    /// 문자열 스탯 키의 영구 기본 값을 delta만큼 증감하고 현재 스탯을 재계산합니다.
    /// </summary>
    public void ModifyBaseStat(string statKey, float delta)
    {
        int statId = StatTargetRegistry.GetId(statKey);
        if (statId >= 0)
        {
            ModifyBaseStat(statId, delta);
        }
    }

    /// <summary>
    /// 수명형 스탯 모디파이어를 정수 스탯 ID(StatTargetRegistry) 기준으로 추가하거나,
    /// 동일한 sourceId+targetStatId+op 모디파이어를 갱신합니다.
    /// </summary>
    public void AddOrRefreshStatModifier(
        string sourceId,
        int targetStatId,
        StatModifierOp op,
        float value,
        StatModifierLifetime lifetime = StatModifierLifetime.Permanent,
        float duration = 0f,
        bool isBattleScoped = true)
    {
        if (!StatTargetRegistry.IsRegistered(targetStatId))
        {
            Debug.LogWarning($"[Character] 미등록 스탯 ID({targetStatId})에 대한 StatModifier '{sourceId}' 적용이 무시되었습니다.");
            return;
        }

        EnsureBaseStatInitialized();
        string key = sourceId ?? string.Empty;

        if (!string.IsNullOrEmpty(key))
        {
            for (int i = 0; i < _statModifiers.Count; i++)
            {
                StatModifier existing = _statModifiers[i];
                if (existing.sourceId == key && existing.targetStatId == targetStatId && existing.op == op)
                {
                    existing.value = value;
                    existing.lifetime = lifetime;
                    existing.isBattleScoped = isBattleScoped;
                    if (lifetime == StatModifierLifetime.DurationSeconds)
                    {
                        existing.remainingDuration = Mathf.Max(existing.remainingDuration, Mathf.Max(0f, duration));
                    }
                    else
                    {
                        existing.remainingDuration = 0f;
                    }
                    _statModifiers[i] = existing;
                    RecalculateStatTarget(targetStatId, notifyListeners: true);
                    return;
                }
            }
        }

        _statModifiers.Add(new StatModifier(key, targetStatId, op, value, lifetime, duration, isBattleScoped));
        RecalculateStatTarget(targetStatId, notifyListeners: true);
    }

    /// <summary>
    /// 수명형 스탯 모디파이어를 문자열 스탯 키(StatTargetRegistry) 기준으로 추가하거나 갱신합니다.
    /// </summary>
    public void AddOrRefreshStatModifier(
        string sourceId,
        string targetStatKey,
        StatModifierOp op,
        float value,
        StatModifierLifetime lifetime = StatModifierLifetime.Permanent,
        float duration = 0f,
        bool isBattleScoped = true)
    {
        int statId = StatTargetRegistry.GetId(targetStatKey);
        if (statId < 0)
        {
            Debug.LogWarning($"[Character] 미등록 스탯 키('{targetStatKey}')에 대한 StatModifier '{sourceId}' 적용이 무시되었습니다.");
            return;
        }

        AddOrRefreshStatModifier(sourceId, statId, op, value, lifetime, duration, isBattleScoped);
    }

    /// <summary>
    /// 지정한 sourceId를 가진 모든 스탯 모디파이어를 제거합니다.
    /// </summary>
    public void RemoveStatModifier(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return;

        ulong dirtyLowMask = 0UL;
        List<int> dirtyHighIds = null;
        for (int i = _statModifiers.Count - 1; i >= 0; i--)
        {
            if (_statModifiers[i].sourceId == sourceId)
            {
                MarkDirtyStatId(_statModifiers[i].targetStatId, ref dirtyLowMask, ref dirtyHighIds);
                _statModifiers.RemoveAt(i);
            }
        }

        if (dirtyLowMask != 0UL || dirtyHighIds != null)
        {
            RecalculateDirtyTargets(dirtyLowMask, dirtyHighIds, notifyListeners: true);
        }
    }

    /// <summary>
    /// 시간 수명(DurationSeconds) 스탯 모디파이어들의 남은 시간을 감소시키고 만료된 항목을 정리합니다.
    /// </summary>
    public void TickStatModifiers(float dt)
    {
        if (_statModifiers.Count == 0 || dt <= 0f) return;

        ulong dirtyLowMask = 0UL;
        List<int> dirtyHighIds = null;
        for (int i = _statModifiers.Count - 1; i >= 0; i--)
        {
            StatModifier mod = _statModifiers[i];
            if (mod.lifetime != StatModifierLifetime.DurationSeconds) continue;

            mod.remainingDuration -= dt;
            if (mod.remainingDuration <= 0f)
            {
                MarkDirtyStatId(mod.targetStatId, ref dirtyLowMask, ref dirtyHighIds);
                _statModifiers.RemoveAt(i);
            }
            else
            {
                _statModifiers[i] = mod;
            }
        }

        if (dirtyLowMask != 0UL || dirtyHighIds != null)
        {
            RecalculateDirtyTargets(dirtyLowMask, dirtyHighIds, notifyListeners: true);
        }
    }

    public void ExpireTurnEndModifiers()
    {
        RemoveModifiersByLifetime(StatModifierLifetime.UntilTurnEnd);
    }

    public void ExpireTurnStartModifiers()
    {
        RemoveModifiersByLifetime(StatModifierLifetime.UntilNextTurnStart);
    }

    public void ClearBattleStatModifiers()
    {
        if (_statModifiers.Count == 0) return;

        ulong dirtyLowMask = 0UL;
        List<int> dirtyHighIds = null;
        for (int i = _statModifiers.Count - 1; i >= 0; i--)
        {
            if (_statModifiers[i].isBattleScoped)
            {
                MarkDirtyStatId(_statModifiers[i].targetStatId, ref dirtyLowMask, ref dirtyHighIds);
                _statModifiers.RemoveAt(i);
            }
        }

        if (dirtyLowMask != 0UL || dirtyHighIds != null)
        {
            RecalculateDirtyTargets(dirtyLowMask, dirtyHighIds, notifyListeners: false);
        }
    }

    private void RemoveModifiersByLifetime(StatModifierLifetime lifetime)
    {
        if (_statModifiers.Count == 0) return;

        ulong dirtyLowMask = 0UL;
        List<int> dirtyHighIds = null;
        for (int i = _statModifiers.Count - 1; i >= 0; i--)
        {
            if (_statModifiers[i].lifetime == lifetime)
            {
                MarkDirtyStatId(_statModifiers[i].targetStatId, ref dirtyLowMask, ref dirtyHighIds);
                _statModifiers.RemoveAt(i);
            }
        }

        if (dirtyLowMask != 0UL || dirtyHighIds != null)
        {
            RecalculateDirtyTargets(dirtyLowMask, dirtyHighIds, notifyListeners: true);
        }
    }

    private static void MarkDirtyStatId(int statId, ref ulong dirtyLowMask, ref List<int> dirtyHighIds)
    {
        if (statId < 0) return;

        if (statId < 64)
        {
            dirtyLowMask |= (1UL << statId);
            return;
        }

        if (dirtyHighIds == null)
        {
            dirtyHighIds = new List<int>(4);
        }
        if (!dirtyHighIds.Contains(statId))
        {
            dirtyHighIds.Add(statId);
        }
    }

    private void RecalculateDirtyTargets(ulong dirtyLowMask, List<int> dirtyHighIds, bool notifyListeners)
    {
        if (dirtyLowMask != 0UL)
        {
            ulong remaining = dirtyLowMask;
            int bitIndex = 0;
            while (remaining != 0UL)
            {
                if ((remaining & 1UL) != 0UL)
                {
                    RecalculateStatTarget(bitIndex, notifyListeners);
                }
                remaining >>= 1;
                bitIndex++;
            }
        }

        if (dirtyHighIds != null)
        {
            for (int i = 0; i < dirtyHighIds.Count; i++)
            {
                RecalculateStatTarget(dirtyHighIds[i], notifyListeners);
            }
        }
    }

    private void RecalculateStatTarget(int targetStatId, bool notifyListeners)
    {
        EnsureBaseStatInitialized();
        if (_baseCharacterStat == null || _characterStat == null || !StatTargetRegistry.IsRegistered(targetStatId)) return;

        switch (targetStatId)
        {
            case StatTargetRegistry.MaxStaminaId:
                float prevMaxStam = _characterStat.maxStamina;
                float newMaxStam = Mathf.Round(StatModifierEvaluator.EvaluateStat(
                    _baseCharacterStat.maxStamina, StatTargetRegistry.MaxStaminaId, _statModifiers, minClamp: MinMaxStamina));
                _characterStat.maxStamina = newMaxStam;
                // Combat 중 디버프 등으로 MaxStamina가 감소한 경우 curStamina = newMaxStamina 클램프(공짜 overflowStamina 미생성)
                bool clampedCurStamina = false;
                if (newMaxStam < prevMaxStam)
                {
                    if (_curStamina > newMaxStam)
                    {
                        _curStamina = newMaxStam;
                        _staminaChargeProgress = 0f;
                        clampedCurStamina = true;
                    }
                    else if (_curStamina >= newMaxStam && _staminaChargeProgress > 0f)
                    {
                        _staminaChargeProgress = 0f;
                        clampedCurStamina = true;
                    }
                }
                if (notifyListeners && (!Mathf.Approximately(prevMaxStam, newMaxStam) || clampedCurStamina))
                {
                    OnCharacterStaminaChanged?.Invoke(this);
                    if (!Mathf.Approximately(prevMaxStam, newMaxStam))
                    {
                        OnCharacterStatChanged?.Invoke(this, targetStatId);
                    }
                }
                break;

            case StatTargetRegistry.StaminaRegenId:
                float prevRegen = _characterStat.staminaRegenPerSecond;
                _characterStat.staminaRegenPerSecond = StatModifierEvaluator.EvaluateStat(
                    _baseCharacterStat.staminaRegenPerSecond, StatTargetRegistry.StaminaRegenId, _statModifiers, minClamp: MinStaminaRegenPerSecond);
                if (notifyListeners && !Mathf.Approximately(prevRegen, _characterStat.staminaRegenPerSecond))
                {
                    OnCharacterStatChanged?.Invoke(this, targetStatId);
                }
                break;

            case StatTargetRegistry.MaxHealthId:
                float prevMaxHp = _characterStat.maxHealth;
                _characterStat.maxHealth = StatModifierEvaluator.EvaluateStat(
                    _baseCharacterStat.maxHealth, StatTargetRegistry.MaxHealthId, _statModifiers, minClamp: 1f);
                if (_curHealth > _characterStat.maxHealth)
                {
                    curHealth = _characterStat.maxHealth;
                    if (notifyListeners && !Mathf.Approximately(prevMaxHp, _characterStat.maxHealth))
                    {
                        OnCharacterStatChanged?.Invoke(this, targetStatId);
                    }
                }
                else if (notifyListeners && !Mathf.Approximately(prevMaxHp, _characterStat.maxHealth))
                {
                    OnCharacterHealthChanged?.Invoke(this);
                    OnCharacterStatChanged?.Invoke(this, targetStatId);
                }
                break;

            case StatTargetRegistry.MoveStaminaCostId:
                int prevMoveCost = _characterStat.moveStaminaCost;
                int baseMoveCost = _baseCharacterStat.moveStaminaCost > 0
                    ? _baseCharacterStat.moveStaminaCost
                    : DefaultMoveStaminaCost;
                _characterStat.moveStaminaCost = Mathf.RoundToInt(StatModifierEvaluator.EvaluateStat(
                    baseMoveCost, StatTargetRegistry.MoveStaminaCostId, _statModifiers, minClamp: MinMoveStaminaCost));
                if (notifyListeners && prevMoveCost != _characterStat.moveStaminaCost)
                {
                    OnCharacterStatChanged?.Invoke(this, targetStatId);
                }
                break;

            default:
                float prevCustom = _characterStat.GetStatValue(targetStatId);
                float baseCustom = _baseCharacterStat.GetStatValue(targetStatId);
                StatTargetMetadata meta = StatTargetRegistry.GetMetadataOrDefault(targetStatId);
                float evaluatedCustom = StatModifierEvaluator.EvaluateStat(
                    baseCustom,
                    targetStatId,
                    _statModifiers,
                    minClamp: meta.MinClamp,
                    maxClamp: meta.HasMaxClamp ? meta.MaxClamp : float.PositiveInfinity);
                if (meta.IsInteger)
                {
                    evaluatedCustom = Mathf.Round(evaluatedCustom);
                }
                _characterStat.SetStatValue(targetStatId, evaluatedCustom, syncSerializedEntries: false);
                if (notifyListeners && !Mathf.Approximately(prevCustom, evaluatedCustom))
                {
                    OnCharacterStatChanged?.Invoke(this, targetStatId);
                }
                break;
        }
    }

    #endregion

    #region CharacterEvents

    public EventBus<ICharacterEvent> eventBus = new EventBus<ICharacterEvent>();

    public event Action<Character> OnCharacterHealthChanged;
    public event Action<Character> OnCharacterStaminaChanged;
    public event Action<Character> OnCharacterShieldChanged;
    public event Action<Character, int> OnCharacterStatChanged;
    public event Action<Character> OnCharacterDied;
    public event Action<Character> OnCharacterJoinedBattle;
    public event Action<Character> OnCharacterLeftBattle;
    public event Action<EnemyIntentInfo> OnIntentChanged;
    public event Action<DamagePreviewInfo> OnDamagePreviewChanged;
    public event Action<Character, DamageInfo> OnCharacterHitVisual;

    public EnemyIntentInfo CurrentIntent { get; private set; }
    public DamagePreviewInfo CurrentDamagePreview { get; private set; }

    /// <summary>
    /// 캐릭터(적)의 현재 행동 예고 상태를 갱신하고 구독자들에게 알립니다.
    /// </summary>
    public void UpdateIntent(in EnemyIntentInfo intent)
    {
        CurrentIntent = intent;
        OnIntentChanged?.Invoke(CurrentIntent);
    }

    /// <summary>
    /// 카드 타깃팅·호버 시 캐릭터 월드 UI에 표시할 예상 피해 미리보기 상태를 갱신합니다.
    /// </summary>
    public void UpdateDamagePreview(in DamagePreviewInfo preview)
    {
        if (!CurrentDamagePreview.isValid && !preview.isValid)
        {
            return;
        }

        if (CurrentDamagePreview.isValid == preview.isValid
            && CurrentDamagePreview.expectedDamage == preview.expectedDamage
            && CurrentDamagePreview.facingRelation == preview.facingRelation
            && Mathf.Approximately(CurrentDamagePreview.facingMultiplier, preview.facingMultiplier))
        {
            return;
        }

        CurrentDamagePreview = preview;
        OnDamagePreviewChanged?.Invoke(CurrentDamagePreview);
    }

    /// <summary>
    /// 캐릭터 월드 UI의 예상 피해 미리보기 상태를 초기화합니다.
    /// </summary>
    public void ClearDamagePreview()
    {
        if (!CurrentDamagePreview.isValid)
        {
            return;
        }

        CurrentDamagePreview = default;
        OnDamagePreviewChanged?.Invoke(CurrentDamagePreview);
    }

    public void NotifyJoinedBattle() => OnCharacterJoinedBattle?.Invoke(this);
    public void NotifyLeftBattle() => OnCharacterLeftBattle?.Invoke(this);

    public event Action<Character, CharacterState> OnCharacterStateChanged;

    // 적 AI 행동 실행 직전 인텐트 예고(Telegraphing) 연동 이벤트
    public event Action<Character, float> OnActionTelegraphStarted;
    public event Action<Character> OnActionTelegraphCanceled;

    public void NotifyActionTelegraphStarted(float durationSeconds = 0f) => OnActionTelegraphStarted?.Invoke(this, durationSeconds);
    public void NotifyActionTelegraphCanceled() => OnActionTelegraphCanceled?.Invoke(this);

    // UI 및 오디오 계층과의 결합도를 낮추기 위한 정적 이벤트
    public static event Action<Character, DamageInfo> OnCharacterDamagedIndicator;
    public static event Action<Character, float> OnCharacterHealedIndicator;
    public static event Action<Character, float> OnCharacterShieldGained;
    public static event Action<Character> OnCharacterAnyDied;

    #endregion

    #region CurrentStatValues

    /// <summary>
    /// 현재 1칸 자발적 이동 시 소모되는 정수 스태미나 비용입니다 (최소 MinMoveStaminaCost=1).
    /// </summary>
    public int CurrentMoveStaminaCost
    {
        get
        {
            if (curCharacterStat == null || curCharacterStat.moveStaminaCost <= 0)
            {
                return DefaultMoveStaminaCost;
            }
            return Mathf.Max(MinMoveStaminaCost, curCharacterStat.moveStaminaCost);
        }
    }

    /// <summary>
    /// 지정한 칸수만큼 자발적 이동 시 필요한 총 스태미나 비용을 반환합니다.
    /// </summary>
    public int CalculateMoveStaminaCost(int tileSteps)
    {
        if (tileSteps <= 0) return 0;
        return tileSteps * CurrentMoveStaminaCost;
    }

    /// <summary>
    /// 현재 보유 스태미나로 자발적 이동 가능한 최대 타일 칸수를 반환합니다.
    /// 속박(Root)·고정(Anchored)·폭주기관차(Juggernaut)·기절(Stun)·사망 상태에서는 0을 반환합니다.
    /// </summary>
    public int GetAffordableMoveTiles()
    {
        return GetAffordableMoveTilesForStamina(CurStaminaInt);
    }

    /// <summary>
    /// 지정한 가용 스태미나 예산으로 자발적 이동 가능한 최대 타일 칸수를 반환합니다.
    /// </summary>
    public int GetAffordableMoveTilesForStamina(float availableStamina)
    {
        if (IsVoluntaryMoveBlocked())
        {
            return 0;
        }

        int staminaInt = Mathf.Max(0, Mathf.FloorToInt(availableStamina + StaminaBoundaryEpsilon));
        int costPerTile = CurrentMoveStaminaCost;
        return costPerTile > 0 ? (staminaInt / costPerTile) : 0;
    }

    /// <summary>
    /// 현재 상태 및 보유 스태미나로 지정한 칸수만큼 자발적 이동이 가능한지 판정합니다.
    /// </summary>
    public bool CanAffordMoveSteps(int tileSteps)
    {
        if (tileSteps <= 0) return true;
        if (IsVoluntaryMoveBlocked()) return false;
        return CurStaminaInt >= CalculateMoveStaminaCost(tileSteps);
    }

    [SerializeField]
    private CharacterState _currentState = CharacterState.Idle;
    public CharacterState currentState
    {
        get => _currentState;
        set
        {
            if (_currentState != value)
            {
                _currentState = value;
                OnCharacterStateChanged?.Invoke(this, _currentState);
            }
        }
    }

    public bool isDead = false;
    bool IDamageable.isDead => isDead;

    public float maxHealth => curCharacterStat != null ? curCharacterStat.maxHealth : 0f;

    [SerializeField]
    private float _curHealth;
    public float curHealth { get { return _curHealth; } set { _curHealth = value; OnCharacterHealthChanged?.Invoke(this); } }
    public float curHealthRate { get { return (_curHealth == 0) ? 0 : _curHealth / curCharacterStat.maxHealth; } }

    [SerializeField]
    private float _curStamina;

    [NonSerialized]
    private float _staminaChargeProgress;

    /// <summary>다음 정수 스태미나 +1 회복까지의 소수 진행률 [0, 1) 입니다.</summary>
    public float staminaChargeProgress => _staminaChargeProgress;

    /// <summary>현재 정수 스태미나 슬롯 수(내림 보정)입니다.</summary>
    public int CurStaminaInt => Mathf.Max(0, Mathf.FloorToInt(_curStamina + StaminaBoundaryEpsilon));

    /// <summary>현재 최대 정수 스태미나 슬롯 수입니다.</summary>
    public int MaxStaminaInt => curCharacterStat != null ? Mathf.Max(0, Mathf.RoundToInt(curCharacterStat.maxStamina)) : 0;

    /// <summary>타임라인 예측 및 연속 게이지 표시용 누적 스태미나(정수 잔량 + 충전 진행률)입니다.</summary>
    public float EffectiveChargedStamina => Mathf.Max(0f, _curStamina + _staminaChargeProgress);

    public float curStamina
    {
        get { return _curStamina; }
        set
        {
            _curStamina = Mathf.Max(0, Mathf.FloorToInt(value + StaminaBoundaryEpsilon));
            _staminaChargeProgress = 0f;
            OnCharacterStaminaChanged?.Invoke(this);
        }
    }

    public float curStaminaRate
    {
        get
        {
            if (curCharacterStat == null || curCharacterStat.maxStamina <= 0f) return 0f;
            float charged = EffectiveChargedStamina;
            return charged <= 0f ? 0f : charged / curCharacterStat.maxStamina;
        }
    }

    /// <summary>
    /// 턴 도달 시 maxStamina를 초과했던 잉여 스태미나 (프레임 틱 오버플로우 보존용).
    /// 턴 중에는 maxStamina로 플레이하고, 턴 종료 시 다음 턴 충전으로 환원됩니다.
    /// </summary>
    public float overflowStamina { get; private set; } = 0f;

    [SerializeField]
    private float _shield = 0f;
    public float shield
    {
        get => _shield;
        set
        {
            _shield = value;
            OnCharacterShieldChanged?.Invoke(this);
        }
    }

    /// <summary>
    /// 다음 내 턴 시작 시 단일 실드 풀의 전량 소멸을 1회 억제하는 플래그입니다. (Fortress/유물 전용)
    /// </summary>
    [SerializeField]
    public bool retainShieldNextTurn = false;

    [SerializeField]
    public int currentTurn;

    #endregion

    #region BattleTick

    /// <summary>
    /// BattleManager에서 매 프레임 호출. 배속을 적용해 dt를 받는다.
    /// </summary>
    public bool BattleTick(float dt)
    {
        float regenPerSec = curCharacterStat != null ? curCharacterStat.staminaRegenPerSecond : 0f;
        float stunRemainingBeforeTick = GetRemainingStunDuration();

        // 이펙트 및 수명형 스탯 모디파이어 틱 (기절 중에도 정상 진행)
        if (effectManager != null)
        {
            effectManager.Tick(dt);
        }
        TickStatModifiers(dt);

        if (isDead || curCharacterStat == null) return false;
        if (!hasATBTurn) return false;
        if (IsIncapacitated()) return false;

        // 기절 잔여 시간 동안은 ATB 스태미나 충전을 완전 정지하고, 기절 해제 이후 잔여 dt만 충전한다.
        double chargeDt = Math.Max(0.0, (double)dt - (double)stunRemainingBeforeTick);
        if (chargeDt <= 0.0 || regenPerSec <= 0f) return false;

        double regen = (double)regenPerSec * chargeDt;
        double maxStam = Math.Max(0.0, Math.Round((double)curCharacterStat.maxStamina));
        double curInt = Math.Max(0.0, Math.Floor((double)_curStamina + StaminaChargeDoubleEpsilon));

        if (curInt >= maxStam)
        {
            // 이미 완충되어 턴 대기 중인 상태: 잉여 스태미나 누적
            _curStamina = (float)maxStam;
            _staminaChargeProgress = 0f;
            overflowStamina += (float)regen;
            return true;
        }

        double prevProgress = Math.Max(0.0, (double)_staminaChargeProgress);
        double total = curInt + prevProgress + regen;
        if (total + StaminaChargeDoubleEpsilon >= maxStam)
        {
            // 이번 프레임에 maxStamina에 도달하여 초과한 잉여분을 overflowStamina에 누적하고 curStamina는 max로 고정
            overflowStamina += (float)Math.Max(0.0, total - maxStam);
            _curStamina = (float)maxStam;
            _staminaChargeProgress = 0f;
            OnCharacterStaminaChanged?.Invoke(this);
            return true;
        }

        double nextInt = Math.Floor(total + StaminaChargeDoubleEpsilon);
        double nextProgress = Math.Max(0.0, total - nextInt);
        if (nextProgress >= 1.0 - StaminaChargeDoubleEpsilon)
        {
            nextInt += 1.0;
            nextProgress = 0.0;
        }

        bool changed = Math.Abs(nextInt - (double)_curStamina) > 0.5 || Math.Abs(nextProgress - prevProgress) > 1e-6;
        _curStamina = (float)nextInt;
        _staminaChargeProgress = (float)nextProgress;
        if (changed)
        {
            OnCharacterStaminaChanged?.Invoke(this);
        }

        return false;
    }

    /// <summary>
    /// 현재 스태미나 또는 가상 잔여 스태미나를 기준으로 턴 종료 시 스태미나 변동량을 부작용 없이 선계산합니다.
    /// </summary>
    public TurnEndStaminaInfo CalculateTurnEndStamina(float carryOverRatio = 0.5f)
    {
        return CalculateTurnEndStaminaForRemaining(curStamina, carryOverRatio);
    }

    /// <summary>
    /// 지정된 잔여 스태미나 값을 기준으로 턴 종료 시 스태미나 변동량을 부작용 없이 선계산합니다.
    /// (카드 호버 미리보기 등에서 가상 소비 후 이월량을 예측할 때 사용)
    /// </summary>
    public TurnEndStaminaInfo CalculateTurnEndStaminaForRemaining(float remainingStamina, float carryOverRatio = 0.5f)
    {
        int remainingInt = Mathf.Max(0, Mathf.FloorToInt(remainingStamina + StaminaBoundaryEpsilon));
        float maxStam = curCharacterStat != null ? Mathf.Round(curCharacterStat.maxStamina) : 0f;
        TurnEndStaminaInfo info = new TurnEndStaminaInfo(
            this,
            remainingInt,
            overflowStamina,
            maxStam,
            carryOverRatio);

        if (eventBus != null)
        {
            CombatEventDispatcher.DispatchCalculateTurnEndStamina(eventBus, ref info);
        }

        return info;
    }

    /// <summary>
    /// 턴 종료 시 이월 비율이 적용되는 기본 정수 스태미나(floor((remaining + overflow + preReset) * ratio))를 계산합니다.
    /// </summary>
    public static int ComputeTurnEndBaseCarryInt(float currentRemainingStamina, float currentOverflow, in TurnEndStaminaInfo info)
    {
        double remaining = Math.Max(0.0, Math.Floor((double)currentRemainingStamina + StaminaChargeDoubleEpsilon));
        double preCarry = Math.Max(0.0, remaining + Math.Max(0.0, (double)currentOverflow) + (double)info.preResetBonusStamina);
        double ratio = Math.Max(0.0, (double)info.carryOverRatio);
        return Math.Max(0, (int)Math.Floor((preCarry * ratio) + StaminaChargeDoubleEpsilon));
    }

    /// <summary>
    /// 턴 종료 시 이월 이후 적용되는 PostResetBonus 정수 변동량을 계산합니다.
    /// </summary>
    public static int ComputeTurnEndPostResetDeltaInt(in TurnEndStaminaInfo info)
    {
        double post = (double)info.postResetBonusStamina;
        if (post >= 0.0)
        {
            return (int)Math.Floor(post + StaminaChargeDoubleEpsilon);
        }
        return -(int)Math.Floor((-post) + StaminaChargeDoubleEpsilon);
    }

    /// <summary>
    /// 선계산 결과(TurnEndStaminaInfo)로부터 다음 턴 시작 정수 스태미나를 계산하는 단일 공식 헬퍼입니다.
    /// NextStamina = Max(0, floor((RemainingInt + Overflow + PreResetBonus) * carryOverRatio) + PostResetBonusInt)
    /// </summary>
    public static float ComputeCarriedStamina(float currentRemainingStamina, float currentOverflow, in TurnEndStaminaInfo info)
    {
        int baseCarry = ComputeTurnEndBaseCarryInt(currentRemainingStamina, currentOverflow, in info);
        int postDelta = ComputeTurnEndPostResetDeltaInt(in info);
        return Mathf.Max(0, baseCarry + postDelta);
    }

    /// <summary>
    /// 선계산된 턴 종료 스태미나 정보와 UntilTurnEnd 모디파이어 만료를 실제 캐릭터 상태에 커밋합니다.
    /// </summary>
    public void CommitTurnEndStamina(in TurnEndStaminaInfo info)
    {
        float remainingBeforeExpire = CurStaminaInt;
        float overflowBeforeExpire = overflowStamina;

        ExpireTurnEndModifiers();

        int baseCarry = ComputeTurnEndBaseCarryInt(remainingBeforeExpire, overflowBeforeExpire, in info);
        overflowStamina = 0f;
        _staminaChargeProgress = 0f;
        _curStamina = baseCarry;
        OnCharacterStaminaChanged?.Invoke(this);

        if (info.postResetBonusStamina > 0f)
        {
            TakeStamina(this, info.postResetBonusStamina, StaminaFlag.OverStamina);
        }
        else if (info.postResetBonusStamina < 0f)
        {
            int penalty = Mathf.FloorToInt((-info.postResetBonusStamina) + StaminaBoundaryEpsilon);
            _curStamina = Mathf.Max(0, CurStaminaInt - penalty);
            OnCharacterStaminaChanged?.Invoke(this);
        }

        if (curCharacterStat != null)
        {
            float maxStam = Mathf.Round(curCharacterStat.maxStamina);
            if (_curStamina > maxStam)
            {
                overflowStamina += (_curStamina - maxStam);
                _curStamina = maxStam;
                _staminaChargeProgress = 0f;
                OnCharacterStaminaChanged?.Invoke(this);
            }
        }
    }

    /// <summary>
    /// 턴 종료 시 호출하여 스태미나 이월(절반 감축) 처리 및 보존된 오버플로우 스태미나 환원
    /// </summary>
    public void ResetStamina()
    {
        TurnEndStaminaInfo info = CalculateTurnEndStamina();
        CommitTurnEndStamina(in info);
    }

    /// <summary>
    /// 전투 개시 시 호출하여 스태미나를 0(또는 지정값)으로 명시적 초기화합니다.
    /// </summary>
    public void ResetStaminaForBattle(float initialStamina = 0f)
    {
        curStamina = initialStamina;
        overflowStamina = 0f;
        _staminaChargeProgress = 0f;
    }

    /// <summary>
    /// 전투 개시 또는 종료 시 캐릭터의 방어막, 스태미나, 버프/디버프 등을 완전히 초기화합니다.
    /// </summary>
    public void ResetCharacterForBattle(bool clearPermanentEffects = true)
    {
        curStamina = 0f;
        overflowStamina = 0f;
        _staminaChargeProgress = 0f;
        shield = 0f;
        retainShieldNextTurn = false;
        isFreeFrenzyThisTurn = false;
        isBerserkerUnleashed = false;
        isShockwaveBacklashActive = false;
        isJuggernautActive = false;
        pendingJuggernautChargeInjection = false;
        isTrackingCardDamage = false;
        lastCardTotalDamage = 0f;
        dashMoveStack = 0;
        nextAttackFlatDamageBonusThisTurn = 0;
        shieldBlockedDamageSinceLastTurnEnd = 0f;
        currentTurn = 0;
        CurrentIntent = default;
        OnIntentChanged?.Invoke(CurrentIntent);
        CurrentDamagePreview = default;
        OnDamagePreviewChanged?.Invoke(CurrentDamagePreview);

        if (effectManager != null)
        {
            effectManager.ClearAllEffects(clearPermanentEffects);
        }

        ClearBattleStatModifiers();
        ClearBattleEffectDurationModifiers();
        ClearBattleDamageTypeImmunities();

        characterMove?.StopMoving();

        currentState = CharacterState.Idle;
        isDead = false;
    }

    #endregion

    #region Damage and Heal Pipeline

    public const float WallCollisionDamageRatio = 0.5f;
    public const float UnitCollisionDamageRatio = 0.25f;

    /// <summary>
    /// 곱연산 피해 배율(damageMultiplier)의 전역 최소 하한입니다.
    /// 완전 면역(0배)은 배율 중첩으로 허용하지 않고 DamageFlag.Cancel 또는 상시 면역 세트로만 처리하며, 상한은 오픈합니다.
    /// </summary>
    public const float MinDamageMultiplier = 0.25f;

    /// <summary>
    /// Cancel 플래그 및 damageMultiplier 최소 하한(MinDamageMultiplier, 상한 오픈)을 적용해 최종 정수 피해를 산출합니다.
    /// 실제 피해 적용·플레이어 호버 프리뷰·적 인텐트 예측이 모두 이 단일 공식을 공유합니다.
    /// </summary>
    public static int ComputeFinalDamage(in DamageInfo info)
    {
        if ((info.damageFlags & DamageFlag.Cancel) != 0)
        {
            return 0;
        }

        float effectiveMultiplier = Mathf.Max(MinDamageMultiplier, info.damageMultiplier);
        return Mathf.Max(0, Mathf.RoundToInt(info.baseDamageAmount * effectiveMultiplier));
    }

    /// <summary>
    /// 피격자의 상시 면역 세트 및 EventPriority.SystemImmunity 티어(HPLoss/NoTargetEvents 포함)를 먼저 평가한 뒤,
    /// 취소되지 않았고 suppressTargetEvents가 꺼져 있을 때만 나머지 방어 직전 훅을 실행합니다.
    /// 피해가 Cancel되어 무효화되었으면 true를 반환합니다.
    /// </summary>
    internal bool EvaluateDamageImmunityAndBeforeTakeDamage(ref DamageInfo info, bool suppressTargetEvents)
    {
        if ((info.damageFlags & DamageFlag.Cancel) != 0)
        {
            return true;
        }

        if (IsImmuneToDamageType(info.damageTypeID))
        {
            info.damageFlags |= DamageFlag.Cancel;
            return true;
        }

        // Stage 2a: HPLoss/NoTargetEvents 피해도 SystemImmunity 티어는 반드시 통과한다.
        CombatEventDispatcher.DispatchBeforeTakeDamageUpToPriority(this.eventBus, ref info, EventPriority.SystemImmunity);
        if ((info.damageFlags & DamageFlag.Cancel) != 0)
        {
            return true;
        }

        // Stage 2b: 일반 피격 이벤트 (StatusEffect -> PassiveRelic -> OneShotTrigger, 도중 Cancel 시 즉시 중단)
        if (!suppressTargetEvents)
        {
            CombatEventDispatcher.DispatchBeforeTakeDamageAfterPriority(this.eventBus, ref info, EventPriority.SystemImmunity);
            if ((info.damageFlags & DamageFlag.Cancel) != 0)
            {
                return true;
            }
        }

        return false;
    }

    void IDamageable.TakeDamage(DamageInfo info)
    {
        TakeDamage(info);
    }

    public DamageInfo TakeDamage(DamageInfo info)
    {
        if (isDead) return info;

        if ((info.damageFlags & DamageFlag.Cancel) != 0)
        {
            info.finalDamageAmount = 0f;
            info.shieldDamageAmount = 0f;
            info.hpDamageAmount = 0f;
            info.isBlocked = false;
            info.isShieldBroken = false;
            info.isFatal = false;
            return info;
        }

        // 이미 다른 피해 정산이 실행 중이라면 동기 재귀 대신 배리어 FIFO 반응 큐에 적재한다.
        if (CombatResolutionBarrier.IsExecutingDamage)
        {
            CombatResolutionBarrier.EnqueueDamageReaction(this, info);
            return info;
        }

        info = ExecuteDamageImmediate(info, isReaction: CombatResolutionBarrier.IsExecutingReaction);

        // 현재 타격에서 발생한 반사·사망 폭발 등 연쇄 반응을 FIFO 순서(상한 64회)로 평탄화 정산한다.
        CombatResolutionBarrier.DrainReactions();
        return info;
    }

    /// <summary>
    /// 공격 직전(BeforeDealDamage) 시전자 일회성 사전 보정(폭주기관차 돌진 주입, 이번 턴 다음 공격 고정 피해 보너스)을
    /// 실제 피해 계산 및 프리뷰/인텐트 시뮬레이션에 동일 규칙으로 적용합니다.
    /// </summary>
    internal static void ApplyCasterAttackPreModifiers(
        Character caster,
        Character target,
        ref DamageInfo info,
        bool isReaction,
        bool consumeFlags)
    {
        if (caster == null) return;
        bool isHpLoss = (info.damageFlags & DamageFlag.HPLoss) != 0;
        if (isHpLoss) return;

        bool isPreview = (info.damageFlags & DamageFlag.Preview) != 0;
        if (!isReaction && !ReferenceEquals(caster, target) && caster.pendingJuggernautChargeInjection)
        {
            info.damageFlags |= DamageFlag.Charge;
            if (consumeFlags && !isPreview)
            {
                caster.pendingJuggernautChargeInjection = false;
            }
        }

        if (caster.nextAttackFlatDamageBonusThisTurn > 0)
        {
            info.baseDamageAmount += caster.nextAttackFlatDamageBonusThisTurn;
            if (consumeFlags && !isPreview)
            {
                caster.nextAttackFlatDamageBonusThisTurn = 0;
            }
        }
    }

    /// <summary>
    /// 확정된 총 정수 피해(totalDamage)를 실드 관통 비율·실드 배율·체력 배율에 따라 단일 지점에서 정수 분배합니다.
    /// 배율이 모두 1.0이면 항상 shieldDamage + hpDamage == totalDamage 불변식을 보장합니다.
    /// </summary>
    public static void ResolveDamageDistribution(
        int totalDamage,
        float currentShield,
        float pierceRatio,
        float shieldMult,
        float healthMult,
        out float shieldDamage,
        out float hpDamage,
        out bool isShieldBroken)
    {
        shieldDamage = 0f;
        hpDamage = 0f;
        isShieldBroken = false;

        if (totalDamage <= 0)
        {
            return;
        }

        pierceRatio = Mathf.Clamp01(pierceRatio);
        shieldMult = Mathf.Max(0f, shieldMult);
        healthMult = Mathf.Max(0f, healthMult);

        if (pierceRatio >= 1f)
        {
            hpDamage = Mathf.Max(0, Mathf.RoundToInt(totalDamage * healthMult));
            return;
        }

        float rawPierce = totalDamage * pierceRatio;
        float rawShieldable = totalDamage - rawPierce;

        if (currentShield <= 0f || rawShieldable <= 0f)
        {
            hpDamage = Mathf.Max(0, Mathf.RoundToInt(totalDamage * healthMult));
            return;
        }

        if (shieldMult <= 0f)
        {
            hpDamage = Mathf.Max(0, Mathf.RoundToInt(rawPierce * healthMult));
            return;
        }

        bool isUnitMultiplier = Mathf.Approximately(shieldMult, 1f) && Mathf.Approximately(healthMult, 1f);
        if (isUnitMultiplier)
        {
            int nominalPierce = Mathf.Clamp(Mathf.RoundToInt(rawPierce), 0, totalDamage);
            int effectiveShieldAttack = totalDamage - nominalPierce;

            if (effectiveShieldAttack <= 0)
            {
                shieldDamage = 0f;
                hpDamage = nominalPierce;
            }
            else if (effectiveShieldAttack < currentShield)
            {
                shieldDamage = effectiveShieldAttack;
                hpDamage = nominalPierce;
            }
            else
            {
                isShieldBroken = true;
                shieldDamage = currentShield;
                hpDamage = Mathf.Max(0, Mathf.RoundToInt(totalDamage - currentShield));
            }
            return;
        }

        int scaledShieldAttack = Mathf.Max(0, Mathf.RoundToInt(rawShieldable * shieldMult));
        if (scaledShieldAttack <= 0)
        {
            shieldDamage = 0f;
            hpDamage = Mathf.Max(0, Mathf.RoundToInt(rawPierce * healthMult));
        }
        else if (scaledShieldAttack < currentShield)
        {
            shieldDamage = scaledShieldAttack;
            hpDamage = Mathf.Max(0, Mathf.RoundToInt(rawPierce * healthMult));
        }
        else
        {
            isShieldBroken = true;
            shieldDamage = currentShield;
            float consumedRaw = currentShield / shieldMult;
            float overflowRaw = Mathf.Max(0f, rawShieldable - consumedRaw);
            hpDamage = Mathf.Max(0, Mathf.RoundToInt((rawPierce + overflowRaw) * healthMult));
        }
    }

    /// <summary>
    /// 실제 피해 파이프라인을 1회 실행합니다. (CombatResolutionBarrier FIFO 반응 큐 드레인에서도 호출)
    /// </summary>
    internal DamageInfo ExecuteDamageImmediate(DamageInfo info, bool isReaction)
    {
        if (isDead) return info;

        if ((info.damageFlags & DamageFlag.Cancel) != 0)
        {
            info.finalDamageAmount = 0f;
            info.shieldDamageAmount = 0f;
            info.hpDamageAmount = 0f;
            info.isBlocked = false;
            info.isShieldBroken = false;
            info.isFatal = false;
            return info;
        }

        bool isReflected = (info.damageFlags & DamageFlag.Reflected) != 0;
        bool isCollision = (info.damageFlags & DamageFlag.Collision) != 0;
        bool isHpLoss = (info.damageFlags & DamageFlag.HPLoss) != 0;
        bool suppressCasterEvents = (info.damageFlags & DamageFlag.NoCasterEvents) != 0 || isReflected || isCollision;
        bool suppressTargetEvents = (info.damageFlags & DamageFlag.NoTargetEvents) != 0 || isReflected || isCollision;

        // 시전자 본인이 시전 도중 사망하거나 행동 불가(Stun)가 된 경우 잔여 다단히트·후속 타격을 자동 차단한다.
        // (반사·충돌·OnDeath 폭발·DoT/자해 등 반응/비공격성 피해는 정상 적용)
        if (!isReaction && !isReflected && !isCollision && !isHpLoss && !suppressCasterEvents &&
            info.caster != null && !ReferenceEquals(info.caster, this))
        {
            if (info.caster.isDead || info.caster.IsIncapacitated())
            {
                return info;
            }
        }

        CombatResolutionBarrier.EnterDamageExecution();
        try
        {
            // 0. 방향(Facing) 판정 및 정후면(1방향) 1.5배 보정 적용 (이벤트 버스에서 참조 가능하도록 선계산)
            CombatFacing.ApplyFacingToDamageInfo(this, ref info, out LookDirection hitTurnDir, out bool hasHitTurnDir);

            // 1. 공격자의 "공격 직전" 발동 (ex. 힘(Strength) 버프를 통해 baseDamageAmount 증가)
            if (!suppressCasterEvents && info.caster != null)
            {
                ApplyCasterAttackPreModifiers(info.caster, this, ref info, isReaction, consumeFlags: true);
                CombatEventDispatcher.DispatchBeforeDealDamage(info.caster.eventBus, ref info);
            }

            // 1-1. 반사 피해(Reflected)의 방어도 배율 유물 보정 (가시 연마기: 방어도 대상 2배 피해)
            if (isReflected && info.caster != null && info.caster.reflectedShieldDoubleCount > 0)
            {
                info.shieldMultiplier *= 2f;
            }

            // 2. 피격자의 면역 판정(상시 면역 세트 + SystemImmunity 티어: HPLoss 포함) 및 방어 직전 효과 발동
            if (EvaluateDamageImmunityAndBeforeTakeDamage(ref info, suppressTargetEvents))
            {
                info.finalDamageAmount = 0f;
                info.shieldDamageAmount = 0f;
                info.hpDamageAmount = 0f;
                info.isBlocked = false;
                info.isShieldBroken = false;
                info.isFatal = false;
                return info;
            }

            float initialShield = shield;
            float initialHealth = curHealth;

            // 3. 배율 최소 하한(완전 면역 0배 비허용·상한 오픈) 반영 후 최종 피해 정수 확정 및 분배 적용
            info.damageMultiplier = Mathf.Max(MinDamageMultiplier, info.damageMultiplier);
            int totalDamage = ComputeFinalDamage(in info);
            info.finalDamageAmount = totalDamage;

            if (!isReaction && !isReflected && !isCollision && !isHpLoss && !suppressCasterEvents &&
                (info.damageFlags & DamageFlag.Preview) == 0 &&
                info.caster != null && !ReferenceEquals(info.caster, this) &&
                info.caster.isTrackingCardDamage && totalDamage > 0)
            {
                info.caster.lastCardTotalDamage += totalDamage;
            }

            info.shieldDamageAmount = 0f;
            info.hpDamageAmount = 0f;

            float pierceRatio = (info.damageFlags & DamageFlag.IgnoreShield) != 0
                ? 1f
                : Mathf.Clamp01(info.shieldPierceRatio);

            ResolveDamageDistribution(
                totalDamage,
                shield,
                pierceRatio,
                info.shieldMultiplier,
                info.healthMultiplier,
                out float shieldDamage,
                out float hpDamage,
                out bool isShieldBroken);

            info.shieldDamageAmount = shieldDamage;
            info.hpDamageAmount = hpDamage;

            if (isShieldBroken)
            {
                shield = 0f;
                info.isShieldBroken = true;
                OnCharacterShieldChanged?.Invoke(this);

                // 실드 파괴 즉시 이벤트 발생
                if (!suppressCasterEvents && info.caster != null)
                    CombatEventDispatcher.DispatchBreakShield(info.caster.eventBus, info);

                if (!suppressTargetEvents)
                    CombatEventDispatcher.DispatchShieldBroken(this.eventBus, info);
            }
            else if (shieldDamage > 0f)
            {
                shield = Mathf.Max(0f, shield - shieldDamage);
            }

            info.isBlocked = (info.shieldDamageAmount > 0f && info.hpDamageAmount <= 0f);

            // 실드로 막아낸 실제 피해량 누적 (응징의 일격 등 참조, Preview 제외)
            if (info.shieldDamageAmount > 0f && (info.damageFlags & DamageFlag.Preview) == 0)
            {
                shieldBlockedDamageSinceLastTurnEnd += info.shieldDamageAmount;
            }

            // 남은 데미지를 체력에 적용
            if (info.hpDamageAmount > 0f)
            {
                curHealth -= info.hpDamageAmount;
            }

            // 4. 결과 기록 및 즉시 사망 플래그 선반영 (후속 이벤트에서 죽은 유닛 재피격 방어)
            if (curHealth <= 0f)
            {
                curHealth = 0f;
                info.isFatal = true;
                isDead = true;
                currentState = CharacterState.Die;
                ClearDamagePreview();
                if (characterMove != null)
                {
                    Tile tile = characterMove.GetCurrentTile();
                    if (tile != null && tile.occupyingCharacter == this)
                    {
                        tile.occupyingCharacter = null;
                    }
                }
            }

            // 데미지 표시기 및 상황별 피격 SFX / 비주얼 연출 이벤트 트리거 (isFatal 확정 후 발행, 프리뷰 피해 제외)
            if ((info.damageFlags & DamageFlag.Preview) == 0)
            {
                bool shouldEmitHitVisual = info.hpDamageAmount > 0f || info.shieldDamageAmount > 0f;
                // 치명타 충돌(isFatal)은 배리어 종료 시 사망 정리·구독 해제 전에 즉시 발행해 결정타 주스를 보존합니다.
                bool shouldDefer = _collisionFeedbackDeferDepth > 0 &&
                                   (info.damageFlags & DamageFlag.Collision) != 0 &&
                                   !info.isFatal;
                if (shouldDefer)
                {
                    _pendingDeferredCollisionFeedbacks.Add(new DeferredCollisionFeedback
                    {
                        target = this,
                        info = info,
                        emitHitVisual = shouldEmitHitVisual
                    });
                }
                else
                {
                    OnCharacterDamagedIndicator?.Invoke(this, info);
                    if (shouldEmitHitVisual)
                    {
                        OnCharacterHitVisual?.Invoke(this, info);
                    }
                }
            }

            // 전투 파이프라인 디버그 감사 로그 (디버그 플래그 활성 시에만 문자열 할당/출력)
            if (EnableCombatDamageAuditLog)
            {
                LogCombatDamageAudit(info, initialShield, initialHealth, shield, curHealth);
            }

            // 5. 공격자의 "공격 직후" 발동 (ex. 흡혈, 대상 처치 시 추가 효과 등)
            if (!suppressCasterEvents && info.caster != null)
            {
                CombatEventDispatcher.DispatchAfterDealDamage(info.caster.eventBus, info);
                if (info.isFatal)
                    CombatEventDispatcher.DispatchKill(info.caster.eventBus, info);
            }

            // 6. 피격자의 "방어 직후" 발동 (ex. 가시 데미지 반사 등 — Reflected 피해에서는 재반사 차단)
            if (!suppressTargetEvents)
            {
                CombatEventDispatcher.DispatchAfterTakeDamage(this.eventBus, info);
            }

            // 6-0. 충돌 피해 사후 트리거 (현기증, 전장 정리, 충돌 유물 공용 훅)
            if (isCollision && info.caster != null)
            {
                CombatEventDispatcher.DispatchAfterCollision(info.caster.eventBus, info);
            }

            // 6-0b. 충격 역류(ShockwaveBacklash) 활성 시: 일반 공격 적중마다 벽 충돌 강제 발동 + 충돌 피해 50% 자가 피해(실드 상쇄)
            if (!isReaction && !isReflected && !isCollision && !isHpLoss && !suppressCasterEvents &&
                (info.damageFlags & DamageFlag.Preview) == 0 &&
                info.finalDamageAmount > 0 &&
                info.caster != null && !ReferenceEquals(info.caster, this) &&
                info.caster.isShockwaveBacklashActive)
            {
                int wallCollisionDmg = ComputeWallCollisionDamage(info.finalDamageAmount, -1f, info.caster);
                if (wallCollisionDmg > 0)
                {
                    if (!isDead)
                    {
                        CombatResolutionBarrier.EnqueueDamageReaction(
                            this,
                            new DamageInfo(info.caster, this, wallCollisionDmg, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
                    }

                    int selfBacklashDmg = Mathf.RoundToInt(wallCollisionDmg * 0.5f);
                    if (selfBacklashDmg > 0 && !info.caster.isDead)
                    {
                        DamageInfo selfInfo = new DamageInfo(info.caster, info.caster, selfBacklashDmg, DamageFlag.NoCasterEvents);
                        selfInfo.SetIgnoreFacing();
                        CombatResolutionBarrier.EnqueueDamageReaction(info.caster, selfInfo);
                    }
                }
            }

            // 6-1. 피격 시 돌아보기 (활성 시전 세션 중에는 시전 종료 시 일괄 회전, 단독 피격은 즉시 회전)
            if (!isDead && hasHitTurnDir)
            {
                if (CombatFacing.HasActiveCastSession)
                {
                    CombatFacing.RecordPendingHitRotation(this, hitTurnDir);
                }
                else
                {
                    TryRotateOnHit(hitTurnDir);
                }
            }

            // 7. 게임 내 사망 이벤트 발송 및 후처리 (배리어 활성 중 BattleManager는 지연 사망 대기열에 적재)
            if (info.isFatal)
            {
                CombatEventDispatcher.DispatchDeath(this.eventBus, info);
                OnCharacterDied?.Invoke(this);
                OnCharacterAnyDied?.Invoke(this);
            }
        }
        finally
        {
            CombatResolutionBarrier.ExitDamageExecution();
        }

        return info;
    }

    [System.Diagnostics.Conditional("DEVELOPMENT_BUILD"), System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogCombatDamageAudit(DamageInfo info, float initShield, float initHp, float finalShield, float finalHp)
    {
        if (!EnableCombatDamageAuditLog)
        {
            return;
        }
        string casterName = info.caster != null ? info.caster.name : "Environment/System";
        Debug.Log($"[CombatAudit] {casterName} -> {name} | Base: {info.baseDamageAmount} x {info.damageMultiplier} = {info.finalDamageAmount:F1} | Shield: {initShield:F1}->{finalShield:F1} (-{info.shieldDamageAmount:F1}) | HP: {initHp:F1}->{finalHp:F1} (-{info.hpDamageAmount:F1}) | Blocked: {info.isBlocked} | Fatal: {info.isFatal}");
    }

    public void TakeHeal(HealInfo info)
    {
        if (isDead) return;
        if (!CombatResolutionBarrier.TryEnterNonDamagePipeline(nameof(TakeHeal), this)) return;

        try
        {
            // 힐량 증가/감소 등의 처리
            if (info.caster != null)
                CombatEventDispatcher.DispatchBeforeGiveHeal(info.caster.eventBus, ref info);
            CombatEventDispatcher.DispatchBeforeTakeHeal(this.eventBus, ref info);

            float healAmount = info.baseHealAmount; // 향후 healMultiplier 등 추가 가능

            if ((info.healFlags & HealFlag.OverHeal) != 0)
            {
                curHealth += healAmount;
            }
            else
            {
                curHealth = Mathf.Min(curCharacterStat.maxHealth, curHealth + healAmount);
            }

            // 힐 표시기 이벤트 트리거 (UI 계층 직접 의존 탈피)
            OnCharacterHealedIndicator?.Invoke(this, healAmount);

            // 회복 직후 처리
            if (info.caster != null)
                CombatEventDispatcher.DispatchAfterGiveHeal(info.caster.eventBus, info);
            CombatEventDispatcher.DispatchAfterTakeHeal(this.eventBus, info);
        }
        finally
        {
            CombatResolutionBarrier.ExitNonDamagePipeline();
        }
    }

    public void TakeStamina(StaminaInfo info)
    {
        if (isDead) return;
        if (!CombatResolutionBarrier.TryEnterNonDamagePipeline(nameof(TakeStamina), this)) return;

        try
        {
            if (info.caster != null)
                CombatEventDispatcher.DispatchBeforeGiveStamina(info.caster.eventBus, ref info);
            CombatEventDispatcher.DispatchBeforeTakeStamina(this.eventBus, ref info);

            int gainInt = Mathf.Max(0, Mathf.FloorToInt((info.baseStaminaAmount * info.staminaMultiplier) + StaminaBoundaryEpsilon));
            info.finalStaminaAmount = gainInt;
            int curInt = CurStaminaInt;
            int maxInt = MaxStaminaInt;

            if ((info.staminaFlags & StaminaFlag.OverStamina) != 0)
            {
                _curStamina = curInt + gainInt;
                if (maxInt > 0 && _curStamina >= maxInt)
                {
                    _staminaChargeProgress = 0f;
                }
            }
            else
            {
                int nextInt = Mathf.Min(maxInt, curInt + gainInt);
                _curStamina = nextInt;
                if (nextInt >= maxInt)
                {
                    _staminaChargeProgress = 0f;
                }
            }
            OnCharacterStaminaChanged?.Invoke(this);

            if (info.caster != null)
                CombatEventDispatcher.DispatchAfterGiveStamina(info.caster.eventBus, info);
            CombatEventDispatcher.DispatchAfterTakeStamina(this.eventBus, info);
        }
        finally
        {
            CombatResolutionBarrier.ExitNonDamagePipeline();
        }
    }

    public void SpendStamina(StaminaInfo info)
    {
        if (isDead) return;
        if (!CombatResolutionBarrier.TryEnterNonDamagePipeline(nameof(SpendStamina), this)) return;

        try
        {
            CombatEventDispatcher.DispatchBeforeSpendStamina(this.eventBus, ref info);

            int spendInt = Mathf.Max(0, Mathf.FloorToInt((info.baseStaminaAmount * info.staminaMultiplier) + StaminaBoundaryEpsilon));
            info.finalStaminaAmount = spendInt;
            int curInt = CurStaminaInt;
            int nextInt = Mathf.Max(0, curInt - spendInt);
            _curStamina = nextInt;
            if (nextInt == 0)
            {
                _staminaChargeProgress = 0f;
            }
            OnCharacterStaminaChanged?.Invoke(this);

            CombatEventDispatcher.DispatchAfterSpendStamina(this.eventBus, info);
        }
        finally
        {
            CombatResolutionBarrier.ExitNonDamagePipeline();
        }
    }

    public void TakeShield(ShieldInfo info)
    {
        if (isDead) return;
        if (!CombatResolutionBarrier.TryEnterNonDamagePipeline(nameof(TakeShield), this)) return;

        try
        {
            if (info.caster != null)
                CombatEventDispatcher.DispatchBeforeGiveShield(info.caster.eventBus, ref info);
            CombatEventDispatcher.DispatchBeforeTakeShield(this.eventBus, ref info);

            float shieldAmount = info.baseShieldAmount * info.shieldMultiplier;
            info.finalShieldAmount = shieldAmount;
            shield += shieldAmount;

            OnCharacterShieldChanged?.Invoke(this);
            if (shieldAmount > 0f)
            {
                OnCharacterShieldGained?.Invoke(this, shieldAmount);
            }

            if (info.caster != null)
                CombatEventDispatcher.DispatchAfterGiveShield(info.caster.eventBus, info);
            CombatEventDispatcher.DispatchAfterTakeShield(this.eventBus, info);
        }
        finally
        {
            CombatResolutionBarrier.ExitNonDamagePipeline();
        }
    }

    #region Combat Pipeline Convenience Overloads

    /// <summary>
    /// 대상에게 간단하게 데미지를 적용합니다. (편의성 오버로드)
    /// </summary>
    public DamageInfo TakeDamage(Character caster, float baseDamageAmount, DamageFlag flags = DamageFlag.Normal)
    {
        return TakeDamage(new DamageInfo(caster, this, baseDamageAmount, flags));
    }

    /// <summary>
    /// 대상에게 간단하게 회복을 적용합니다. (편의성 오버로드)
    /// </summary>
    public void TakeHeal(Character caster, float baseHealAmount, HealFlag flags = HealFlag.Normal)
    {
        TakeHeal(new HealInfo(caster, this, baseHealAmount, flags));
    }

    /// <summary>
    /// 대상에게 간단하게 보호막을 적용합니다. (편의성 오버로드)
    /// </summary>
    public void TakeShield(Character caster, float baseShieldAmount, int durationTurns = 1, ShieldFlag flags = ShieldFlag.Normal)
    {
        TakeShield(new ShieldInfo(caster, this, baseShieldAmount, durationTurns, flags));
    }

    /// <summary>
    /// 대상에게 간단하게 스태미나를 부여합니다. (편의성 오버로드)
    /// </summary>
    public void TakeStamina(Character caster, float baseStaminaAmount, StaminaFlag flags = StaminaFlag.Normal)
    {
        TakeStamina(new StaminaInfo(caster, this, baseStaminaAmount, flags));
    }

    /// <summary>
    /// 타겟에 의해 스태미나가 소모되거나 삭감됩니다. (편의성 오버로드)
    /// </summary>
    public void SpendStamina(Character caster, float baseStaminaAmount, StaminaFlag flags = StaminaFlag.Normal)
    {
        SpendStamina(new StaminaInfo(caster, this, baseStaminaAmount, flags));
    }

    #endregion

    /// <summary>
    /// 턴 시작 시 호출하여 단일 실드 풀의 만료를 정산합니다.
    /// 기본 규칙은 다음 내 턴 시작 시 전량 소멸이며, 소멸 억제 플래그(retainShieldNextTurn: Fortress/유물)가 켜져 있으면 1회 유예 후 플래그를 소비합니다.
    /// </summary>
    public void UpdateShieldDuration()
    {
        if (retainShieldNextTurn)
        {
            retainShieldNextTurn = false;
            return;
        }

        if (shield > 0f)
        {
            shield = 0f;
        }
    }

    public void TakeEffect(EffectInfo info)
    {
        if (isDead) return;
        if (!CombatResolutionBarrier.TryEnterNonDamagePipeline(nameof(TakeEffect), this))
        {
            info.effect?.ReleaseLuaResources();
            return;
        }

        try
        {
            // 1. 시전자(Caster)의 "내가 부여하기 직전" 유물/버프 발동 (ex. 독 부여 시 +1스택)
            if (info.caster != null && info.caster.eventBus != null)
                CombatEventDispatcher.DispatchBeforeGiveEffect(info.caster.eventBus, ref info);

            // 2. 피격자(Target)의 "내가 받기 직전" 유물/버프 발동 (ex. 인공물: 디버프 무효화)
            if (this.eventBus != null)
                CombatEventDispatcher.DispatchBeforeTakeEffect(this.eventBus, ref info);

            // 3. 무효화(Cancel) 판정 검사
            if ((info.effectFlags & EffectFlag.Cancel) != 0)
            {
                // 무효화되어 EffectManager에 등록되지 않은 Effect의 LuaTable 누수 방지
                info.effect?.ReleaseLuaResources();
                return; // 인공물 등에 의해 막혔으므로 종료
            }

            // 4. 무사히 통과했으므로 진짜로 버프 추가 (이때 Added, Stacked 등의 UI 이벤트가 터짐)
            this.effectManager.AddEffect(info.caster, info.effect, info.FinalStack, info.FinalDuration, info.effectFlags);

            // 5. 부여 직후 파이프라인 (ex. 취약 부여 성공 시 약화도 부여)
            if (info.caster != null && info.caster.eventBus != null)
                CombatEventDispatcher.DispatchAfterGiveEffect(info.caster.eventBus, info);

            if (this.eventBus != null)
                CombatEventDispatcher.DispatchAfterTakeEffect(this.eventBus, info);
        }
        finally
        {
            CombatResolutionBarrier.ExitNonDamagePipeline();
        }
    }

    /// <summary>
    /// 이펙트 ID와 스택, 지속 시간을 기반으로 이펙트를 대상에게 부여합니다.
    /// </summary>
    public void TakeEffect(Character caster, string effectId, int stack, float duration)
    {
        Effect effect = ModObjectFactory.CreateEffect(effectId);
        if (effect != null)
        {
            TakeEffect(new EffectInfo(caster, this, effect, stack, duration));
        }
        else
        {
            Debug.LogError($"[Character] Failed to take effect: Effect ID '{effectId}' not found in ModObjectFactory. Target: {gameObject.name}");
        }
    }

    #endregion

    #region Spatial & Forced Movement (Knockback, Dash)

    /// <summary>
    /// 현재 캐릭터가 서 있는 타일의 격자 좌표를 반환합니다.
    /// </summary>
    public Vector2Int GetGridPosition()
    {
        if (characterMove != null)
        {
            Tile tile = characterMove.GetCurrentTile();
            if (tile != null) return tile.GetCoord();
        }
        return Vector2Int.zero;
    }

    /// <summary>
    /// 기절 등 행동 불가 상태인지 확인합니다. (피격 시 시선 회전 예외 판정 및 ATB 충전 정지 판정용)
    /// </summary>
    public bool IsIncapacitated()
    {
        return effectManager != null && effectManager.HasEffect("Stun");
    }

    /// <summary>
    /// 속박(Root) 상태인지 확인합니다. 자발적 이동을 차단하되 강제 이동(MoveFlag.Forced)은 허용합니다.
    /// </summary>
    public bool IsRooted()
    {
        return effectManager != null && effectManager.HasEffect("Root");
    }

    /// <summary>
    /// 고정(Anchored) 상태인지 확인합니다. 자발적 이동·수동 회전·피격 회전을 차단하며 지정 공격 자동 회전만 허용합니다.
    /// </summary>
    public bool IsAnchored()
    {
        return effectManager != null && effectManager.HasEffect("Anchored");
    }

    /// <summary>
    /// 일반 자발적 이동(걷기)이 봉쇄된 상태인지 판정합니다.
    /// 사망·기절(Stun)·속박(Root)·고정(Anchored)·폭주기관차(Juggernaut) 활성 시 true를 반환합니다.
    /// (강제 이동·카드 돌진/순간이동과는 별도 경계로 유지됩니다.)
    /// </summary>
    public bool IsVoluntaryMoveBlocked()
    {
        return isDead || IsIncapacitated() || IsRooted() || IsAnchored() || isJuggernautActive;
    }

    /// <summary>
    /// 지정한 상태이상의 현재 스택 수를 반환합니다. 보유하지 않으면 0을 반환합니다.
    /// </summary>
    public int GetEffectStack(string effectName)
    {
        if (effectManager == null || string.IsNullOrEmpty(effectName)) return 0;
        Effect eff = effectManager.GetEffect(effectName);
        return eff != null ? Mathf.Max(0, eff.currentStack) : 0;
    }

    /// <summary>
    /// 지정한 상태이상의 스택을 최대 amount만큼 소모하고 실제 소모된 스택 수를 반환합니다.
    /// 잔여 스택이 0 이하가 되면 효과를 즉시 제거합니다.
    /// </summary>
    public int ConsumeEffectStack(string effectName, int amount)
    {
        if (effectManager == null || string.IsNullOrEmpty(effectName) || amount <= 0) return 0;
        Effect eff = effectManager.GetEffect(effectName);
        if (eff == null || eff.currentStack <= 0) return 0;

        int consumed = Mathf.Min(eff.currentStack, amount);
        eff.currentStack -= consumed;
        if (eff.currentStack <= 0)
        {
            effectManager.RemoveEffect(eff);
        }
        else
        {
            effectManager.NotifyEffectUpdated(eff);
        }

        if (consumed > 0 && frenzyConsumeNextAttackBonus > 0 &&
            string.Equals(effectName, "Frenzy", StringComparison.Ordinal))
        {
            nextAttackFlatDamageBonusThisTurn += frenzyConsumeNextAttackBonus * consumed;
        }
        return consumed;
    }

    /// <summary>
    /// 지정한 상태이상의 모든 스택을 소모하고 소모된 총 스택 수를 반환합니다.
    /// </summary>
    public int ConsumeAllEffectStacks(string effectName)
    {
        int current = GetEffectStack(effectName);
        if (current <= 0) return 0;
        return ConsumeEffectStack(effectName, current);
    }

    /// <summary>
    /// 현재 대상에게 걸려 있는 서로 다른 디버프(EffectType.Debuff) 종류 수를 반환합니다.
    /// </summary>
    public int GetDebuffKindCount()
    {
        if (effectManager == null) return 0;
        IReadOnlyList<Effect> list = effectManager.GetEffects();
        if (list == null || list.Count == 0) return 0;

        int count = 0;
        for (int i = 0; i < list.Count; i++)
        {
            Effect eff = list[i];
            if (eff == null || eff.Data == null || eff.currentStack <= 0) continue;
            if (eff.Data.effectType != EffectType.Debuff) continue;

            bool duplicate = false;
            for (int j = 0; j < i; j++)
            {
                Effect prev = list[j];
                if (prev != null && prev.Data != null && prev.currentStack > 0 &&
                    prev.Data.effectType == EffectType.Debuff &&
                    string.Equals(prev.Data.effectName, eff.Data.effectName, StringComparison.Ordinal))
                {
                    duplicate = true;
                    break;
                }
            }
            if (!duplicate) count++;
        }
        return count;
    }

    /// <summary>
    /// 적 AI의 현재 행동 예고가 공격(Attack 또는 AttackMove)인지 여부를 반환합니다.
    /// </summary>
    public bool IsIntendingAttack()
    {
        return CurrentIntent.isValid &&
               (CurrentIntent.intentType == EnemyIntentType.Attack ||
                CurrentIntent.intentType == EnemyIntentType.AttackMove);
    }

    /// <summary>
    /// 대상에게 출혈(Bleeding)이 있으면 현재 스택만큼 즉시 1회 출혈 피해(HPLoss)를 강제 발동합니다.
    /// </summary>
    public bool TriggerBleedingTickNow()
    {
        if (isDead || effectManager == null) return false;
        Effect bleed = effectManager.GetEffect("Bleeding");
        if (bleed == null || bleed.currentStack <= 0) return false;

        TakeDamage(new DamageInfo(bleed.caster, this, bleed.currentStack, DamageFlag.HPLoss, DamageTypeRegistry.GetOrRegister("Bleeding")));
        return true;
    }

    /// <summary>
    /// 대상의 분쇄(Shatter) 스택을 반영한 받는 충돌 피해 배율을 반환합니다 (스택당 +25%).
    /// </summary>
    public float GetCollisionDamageTakenMultiplier()
    {
        int shatterStack = GetEffectStack("Shatter");
        return shatterStack > 0 ? 1f + (0.25f * shatterStack) : 1f;
    }

    /// <summary>
    /// 대상의 현재 방어도를 최대 amount만큼 직접 파괴(감소)하고 실제 파괴된 수치를 반환합니다 (파괴의 쇠못 등).
    /// </summary>
    public float ReduceShield(float amount)
    {
        if (isDead || amount <= 0f || shield <= 0f) return 0f;
        float removed = Mathf.Min(shield, amount);
        shield -= removed;
        return removed;
    }

    /// <summary>
    /// 충돌 가해자(collisionCaster)의 유물 보너스를 반영한 최종 벽 충돌 피해 배율을 반환합니다.
    /// </summary>
    public static float GetEffectiveWallCollisionRatio(Character collisionCaster, float collisionDamageRatioOverride = -1f)
    {
        float baseRatio = collisionDamageRatioOverride > 0f ? collisionDamageRatioOverride : WallCollisionDamageRatio;
        float bonus = collisionCaster != null ? collisionCaster.collisionWallDamageRatioBonus : 0f;
        return Mathf.Max(0f, baseRatio + bonus);
    }

    /// <summary>
    /// 벽 충돌 피해량을 선행 피해·배율 오버라이드·가해자 유물·대상 분쇄(Shatter) 스택 기준으로 산출합니다.
    /// </summary>
    public int ComputeWallCollisionDamage(float collisionBaseDamage, float collisionDamageRatioOverride = -1f, Character collisionCaster = null)
    {
        if (collisionBaseDamage <= 0f) return 0;
        float ratio = GetEffectiveWallCollisionRatio(collisionCaster, collisionDamageRatioOverride);
        return Mathf.Max(0, Mathf.RoundToInt(collisionBaseDamage * ratio * GetCollisionDamageTakenMultiplier()));
    }

    /// <summary>
    /// 대상에게 벽 충돌 피해를 즉시 정산하고 결과 DamageInfo를 반환합니다.
    /// </summary>
    public DamageInfo TriggerWallCollision(Character collisionCaster, float collisionBaseDamage, float collisionDamageRatioOverride = -1f)
    {
        int wallDmg = ComputeWallCollisionDamage(collisionBaseDamage, collisionDamageRatioOverride, collisionCaster);
        if (wallDmg <= 0 || isDead)
        {
            return new DamageInfo(collisionCaster, this, 0, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision"));
        }

        return TakeDamage(new DamageInfo(collisionCaster, this, wallDmg, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
    }

    /// <summary>
    /// 현재 활성 기절(Stun)의 잔여 지속시간(초)을 반환합니다. 기절 중이 아니면 0f를 반환합니다.
    /// </summary>
    public float GetRemainingStunDuration()
    {
        return effectManager != null ? effectManager.GetMaxRemainingDuration("Stun") : 0f;
    }

    /// <summary>
    /// 행동 불가 상태가 아닐 때 공격 원점 방향으로 시선을 즉시 회전시킵니다.
    /// </summary>
    public bool TryRotateOnHit(LookDirection sourceDirection)
    {
        if (!CombatFacing.CanRotateOnHit(this))
        {
            return false;
        }

        characterMove.SetFacingDirection(sourceDirection, true);
        return true;
    }

    /// <summary>
    /// 대상을 시전자 반대 방향(또는 지정 방향)으로 distance칸만큼 강제로 밀쳐냅니다(넉백).
    /// collisionBaseDamage가 양수일 경우 벽 충돌 시 50%, 유닛 충돌 시 양쪽 각 25%의 Collision 피해를 C#에서 중앙 정산합니다.
    /// 벽이나 다른 유닛에 가로막혀 충돌했는지 여부(bool)를 반환합니다.
    /// </summary>
    public bool KnockbackFrom(Character caster, int distance, float collisionBaseDamage = 0f, float moveSpeedMultiplier = 2.5f, float collisionDamageRatioOverride = -1f)
    {
        if (isDead || characterMove == null || GameMap.current == null) return false;

        Vector2Int myCoord = GetGridPosition();
        Vector2Int casterCoord = caster != null ? caster.GetGridPosition() : myCoord;
        LookDirection fallbackDir = (caster != null && caster.characterMove != null)
            ? caster.characterMove.facingDirection
            : LookDirection.East;

        LookDirection dir = HexMath.DirectionFromCoords(casterCoord, myCoord, fallbackDir);
        return ForcedMoveInDirection(dir, distance, collisionBaseDamage, caster, moveSpeedMultiplier, out _, collisionDamageRatioOverride);
    }

    /// <summary>
    /// 지정된 6방향으로 distance칸만큼 강제 이동(밀치기/당기기)을 수행합니다.
    /// 배리어 내부에서 논리 스텝을 동기 시뮬레이션하여 타일 점유와 함정/장판 발동을 즉시 확정한 뒤,
    /// collisionBaseDamage가 양수이면 벽(50%)/유닛(양쪽 각 25%) Collision 피해를 중앙 정산하고
    /// 확정 경로에 대한 3D 시각 연출 코루틴을 분리 실행합니다.
    /// 벽이나 다른 생존 유닛과 충돌했는지 여부(bool)를 반환합니다.
    /// </summary>
    public bool ForcedMoveInDirection(LookDirection direction, int distance, float collisionBaseDamage = 0f, Character collisionCaster = null, float moveSpeedMultiplier = 2.5f, float collisionDamageRatioOverride = -1f)
    {
        return ForcedMoveInDirection(direction, distance, collisionBaseDamage, collisionCaster, moveSpeedMultiplier, out _, collisionDamageRatioOverride);
    }

    /// <summary>
    /// 지정된 6방향으로 distance칸만큼 강제 이동을 동기 논리 스텝으로 확정하고,
    /// collisionBaseDamage가 양수일 경우 벽(50%)/유닛(양쪽 각 25%) Collision 피해를 중앙 정산한 뒤 충돌한 유닛을 함께 반환합니다.
    /// </summary>
    public bool ForcedMoveInDirection(LookDirection direction, int distance, float collisionBaseDamage, Character collisionCaster, float moveSpeedMultiplier, out Character collidedUnit, float collisionDamageRatioOverride = -1f)
    {
        collidedUnit = null;
        if (isDead || characterMove == null || GameMap.current == null) return false;

        // 충격 역류(ShockwaveBacklash) 활성 시: 적을 밀치지 않고 일반 공격 적중 시점에 벽 충돌이 강제 발동됨 (충돌 트리거 true 반환)
        if (collisionCaster != null && collisionCaster.isShockwaveBacklashActive)
        {
            return true;
        }

        Tile startTile = characterMove.GetCurrentTile();
        if (startTile == null) return false;

        Vector2Int startCoord = startTile.GetCoord();
        bool isCollided = false;
        List<Tile> confirmedPath = new List<Tile>(Mathf.Max(0, distance));
        // 넉백 면역(대형/고정) 유닛은 이동 경로가 없으므로 충돌 피드백을 지연하지 않고 즉시 발행합니다.
        bool shouldDeferCollisionFeedback = (Application.isPlaying || _forceDeferCollisionFeedbackInEditMode) &&
                                            gameObject.activeInHierarchy &&
                                            distance > 0 &&
                                            !IsKnockbackImmune;
        List<DeferredCollisionFeedback> capturedCollisionFeedbacks = null;
        int deferredStartIndex = _pendingDeferredCollisionFeedbacks.Count;

        if (shouldDeferCollisionFeedback)
        {
            _collisionFeedbackDeferDepth++;
        }

        CombatResolutionBarrier.BeginScope();
        try
        {
            // 0. 대형/고정 태그(넉백 면역) 적: 밀려나지 않는 대신 제자리 벽 충돌 피해 및 충돌 트리거 즉시 발동
            if (IsKnockbackImmune)
            {
                isCollided = true;
                if (collisionBaseDamage > 0f && !isDead)
                {
                    TriggerWallCollision(collisionCaster, collisionBaseDamage, collisionDamageRatioOverride);
                }
            }
            else
            {
                // 1. 강제 이동 직전 이벤트 (BeforeForcedMove) — 취소 여부 판단
                GameMap.current.CalculateKnockbackPosition(startCoord, direction, distance, out Vector2Int plannedFinalCoord, out _);
                MoveInfo beforeInfo = new MoveInfo(this, startCoord, plannedFinalCoord, MoveFlag.Forced);
                beforeInfo.moveMultiplier = moveSpeedMultiplier;
                CombatEventDispatcher.DispatchBeforeForcedMove(this.eventBus, ref beforeInfo);

                if (!beforeInfo.isCanceled && !isDead)
                {
                    // 2. 동기 논리 스텝 시뮬레이션: 1칸씩 전진하며 점유 즉시 확정 및 타일 위험 요소(함정 → 장판 FIFO) 발동
                    DestructibleObject collidedDestructible = null;
                    Vector2Int currentCoord = startCoord;
                    for (int step = 1; step <= distance; step++)
                    {
                        Vector2Int nextCoord = HexMath.Step(currentCoord, direction, 1);

                        // 벽, 장애물, 맵 바깥 충돌 검사
                        if (GameMap.current.IsWallOrOutside(nextCoord.x, nextCoord.y))
                        {
                            Tile blockedTile = GameMap.current.GetTile(nextCoord);
                            if (blockedTile != null && blockedTile.occupyingDestructible != null && !blockedTile.occupyingDestructible.isDead)
                            {
                                collidedDestructible = blockedTile.occupyingDestructible;
                            }
                            isCollided = true;
                            break;
                        }

                        Tile nextTile = GameMap.current.GetTile(nextCoord);
                        if (nextTile == null)
                        {
                            isCollided = true;
                            break;
                        }

                        // 다른 생존 유닛 점유 충돌 검사
                        if (nextTile.occupyingCharacter != null && !nextTile.occupyingCharacter.isDead && nextTile.occupyingCharacter != this)
                        {
                            collidedUnit = nextTile.occupyingCharacter;
                            isCollided = true;
                            break;
                        }

                        confirmedPath.Add(nextTile);
                        bool canContinue = characterMove.StepToTile(nextTile, MoveFlag.Forced, triggerTileHazards: true, consumeMoveStamina: false);
                        currentCoord = nextCoord;

                        // 출혈·함정·장판 피격으로 이동 도중 사망한 경우 잔여 스텝 즉시 중단 (강제 이동은 Root에서도 계속 진행)
                        if (!canContinue || isDead)
                        {
                            break;
                        }
                    }

                    // 3. 강제 이동 완료 이벤트 (AfterForcedMove) 동기 발행
                    Tile finalTile = characterMove.GetCurrentTile();
                    Vector2Int finalCoord = finalTile != null ? finalTile.GetCoord() : currentCoord;
                    MoveInfo afterInfo = new MoveInfo(this, startCoord, finalCoord, MoveFlag.Forced);
                    afterInfo.moveMultiplier = moveSpeedMultiplier;
                    CombatEventDispatcher.DispatchAfterForcedMove(this.eventBus, afterInfo);

                    // 3-1. 넉백 충돌 피해 중앙 정산 (선행 공격 finalDamageAmount 기준: 벽 50% / 유닛 양쪽 각 25%, Shatter 반영)
                    if (isCollided && collisionBaseDamage > 0f)
                    {
                        if (collidedUnit != null)
                        {
                            float wallRatio = GetEffectiveWallCollisionRatio(collisionCaster, collisionDamageRatioOverride);
                            bool useFullUnitDamage = collisionCaster != null && collisionCaster.fullUnitCollisionDamageCount > 0;
                            float unitRatio = useFullUnitDamage ? wallRatio : (wallRatio * 0.5f);
                            int selfUnitDmg = Mathf.Max(0, Mathf.RoundToInt(collisionBaseDamage * unitRatio * GetCollisionDamageTakenMultiplier()));
                            int otherUnitDmg = Mathf.Max(0, Mathf.RoundToInt(collisionBaseDamage * unitRatio * collidedUnit.GetCollisionDamageTakenMultiplier()));

                            if (selfUnitDmg > 0 && !isDead)
                            {
                                TakeDamage(new DamageInfo(collisionCaster, this, selfUnitDmg, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
                            }
                            if (otherUnitDmg > 0 && !collidedUnit.isDead)
                            {
                                collidedUnit.TakeDamage(new DamageInfo(collisionCaster, collidedUnit, otherUnitDmg, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
                            }
                        }
                        else
                        {
                            int wallCollisionDamage = ComputeWallCollisionDamage(collisionBaseDamage, collisionDamageRatioOverride, collisionCaster);
                            if (wallCollisionDamage > 0)
                            {
                                if (!isDead)
                                {
                                    TakeDamage(new DamageInfo(collisionCaster, this, wallCollisionDamage, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
                                }
                                if (collidedDestructible != null && !collidedDestructible.isDead)
                                {
                                    collidedDestructible.TakeDamage(new DamageInfo(collisionCaster, null, wallCollisionDamage, DamageFlag.Collision, DamageTypeRegistry.GetOrRegister("Collision")));
                                }
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            if (shouldDeferCollisionFeedback)
            {
                _collisionFeedbackDeferDepth = Mathf.Max(0, _collisionFeedbackDeferDepth - 1);
                int count = _pendingDeferredCollisionFeedbacks.Count - deferredStartIndex;
                if (count > 0)
                {
                    capturedCollisionFeedbacks = new List<DeferredCollisionFeedback>(count);
                    for (int i = deferredStartIndex; i < _pendingDeferredCollisionFeedbacks.Count; i++)
                    {
                        capturedCollisionFeedbacks.Add(_pendingDeferredCollisionFeedbacks[i]);
                    }
                    _pendingDeferredCollisionFeedbacks.RemoveRange(deferredStartIndex, count);
                }
            }
            CombatResolutionBarrier.EndScope();
        }

        // 4. 확정된 경로에 대한 3D 시각 연출 코루틴 분리 실행 (논리 상태는 이미 확정 완료, 충돌 시각/청각 주스는 도착 시점에 발행)
        if (confirmedPath.Count > 0)
        {
            if (capturedCollisionFeedbacks != null && capturedCollisionFeedbacks.Count > 0)
            {
                List<DeferredCollisionFeedback> pending = capturedCollisionFeedbacks;
                characterMove.PlayForcedMoveVisual(confirmedPath, moveSpeedMultiplier, () => EmitDeferredCollisionFeedback(pending));
            }
            else
            {
                characterMove.PlayForcedMoveVisual(confirmedPath, moveSpeedMultiplier);
            }
        }
        else if (capturedCollisionFeedbacks != null && capturedCollisionFeedbacks.Count > 0)
        {
            EmitDeferredCollisionFeedback(capturedCollisionFeedbacks);
        }

        return isCollided;
    }

    private static void EmitDeferredCollisionFeedback(List<DeferredCollisionFeedback> feedbacks)
    {
        if (feedbacks == null) return;
        for (int i = 0; i < feedbacks.Count; i++)
        {
            DeferredCollisionFeedback entry = feedbacks[i];
            if (entry.target == null) continue;
            OnCharacterDamagedIndicator?.Invoke(entry.target, entry.info);
            if (entry.emitHitVisual && entry.target.gameObject.activeInHierarchy)
            {
                entry.target.OnCharacterHitVisual?.Invoke(entry.target, entry.info);
            }
        }
    }

    /// <summary>
    /// 목표 타일로 신속하게 돌진 이동하고 실제 이동한 타일 칸수(movedTiles)를 반환합니다.
    /// 사망·행동불가(Stun)·속박(Root)·고정(Anchored)·진입 불가 타일·A* 경로 부재 시 onHalfway를 실행하지 않고 0을 반환합니다.
    /// </summary>
    public int DashToTile(Tile targetTile, Action onHalfway = null, Action onComplete = null)
    {
        if (isDead || IsIncapacitated() || IsRooted() || IsAnchored() || characterMove == null || targetTile == null || GameMap.current == null)
        {
            onComplete?.Invoke();
            return 0;
        }

        Tile currentTile = characterMove.GetCurrentTile();
        if (currentTile == null || currentTile == targetTile)
        {
            onComplete?.Invoke();
            return 0;
        }

        // 벽·장애물·다른 생존 유닛 점유 등 진입 불가 타일로는 돌진 불가
        if (!targetTile.CanEnter(characterMove))
        {
            onComplete?.Invoke();
            return 0;
        }

        List<Tile> path = GameMap.current.FindPath(currentTile, targetTile, characterMove.capabilities);
        if (path == null || path.Count == 0)
        {
            // A* 경로 탐색 실패 시 벽 투과 직선 폴백을 차단
            onComplete?.Invoke();
            return 0;
        }

        int movedTiles = path.Count;
        AddDashMoveStack(movedTiles);
        characterMove.MoveAlongPath(path, targetTile, onComplete, MoveFlag.Dash, 2.5f, onHalfway, trackCamera: true);
        return movedTiles;
    }

    /// <summary>
    /// 지정한 6방향 축으로 최대 maxDistance칸까지 비지정 직선 전진 돌진합니다 (벽·장애물·유닛 직전 정지).
    /// 실제 이동한 타일 칸수(movedTiles)를 반환합니다.
    /// </summary>
    public int DashInDirection(LookDirection direction, int maxDistance, Action onHalfway = null, Action onComplete = null)
    {
        if (isDead || IsIncapacitated() || IsRooted() || IsAnchored() || characterMove == null || GameMap.current == null || maxDistance <= 0)
        {
            onComplete?.Invoke();
            return 0;
        }

        Tile currentTile = characterMove.GetCurrentTile();
        if (currentTile == null)
        {
            onComplete?.Invoke();
            return 0;
        }

        Vector2Int currentCoord = currentTile.GetCoord();
        Tile bestTile = null;
        for (int step = 1; step <= maxDistance; step++)
        {
            Vector2Int nextCoord = HexMath.Step(currentCoord, direction, step);
            Tile nextTile = GameMap.current.GetTile(nextCoord);
            if (nextTile == null || !nextTile.CanEnter(characterMove))
            {
                break;
            }
            bestTile = nextTile;
        }

        if (bestTile == null)
        {
            onComplete?.Invoke();
            return 0;
        }

        return DashToTile(bestTile, onHalfway, onComplete);
    }

    /// <summary>
    /// 대상 캐릭터와 인접한 빈 타일로 돌진하여 이동합니다.
    /// 이미 인접해 있는 경우 대상 방향으로 짧게 파고들었다가 복귀하며 반쯤 이동한 시점에 콜백을 실행합니다.
    /// CC(Stun/Root) 상태이거나 대상 인접 6칸이 모두 봉쇄/도달 불가한 경우 onHalfway를 실행하지 않습니다.
    /// </summary>
    public bool DashTo(Character target, Action onHalfway = null, Action onComplete = null)
    {
        if (isDead || IsIncapacitated() || IsRooted() || characterMove == null || target == null || target.characterMove == null || GameMap.current == null)
        {
            onComplete?.Invoke();
            return false;
        }

        Tile targetTile = target.characterMove.GetCurrentTile();
        Tile currentTile = characterMove.GetCurrentTile();
        if (targetTile == null || currentTile == null)
        {
            onComplete?.Invoke();
            return false;
        }

        List<List<Tile>> tileMap = GameMap.current.GetTileMap();
        if (tileMap == null)
        {
            onComplete?.Invoke();
            return false;
        }

        Vector2Int tCoord = targetTile.GetCoord();
        Tile bestTile = null;
        List<Tile> bestPath = null;
        int bestPathLength = int.MaxValue;
        int minDistance = int.MaxValue;

        for (int i = 0; i < HexMath.DirectionCount; i++)
        {
            HexMath.GetOddRNeighbor(tCoord.x, tCoord.y, i, out int nx, out int ny);
            if (nx >= 0 && nx < tileMap.Count && ny >= 0 && ny < tileMap[0].Count)
            {
                Tile tile = tileMap[nx][ny];
                if (tile == null) continue;

                if (tile == currentTile)
                {
                    // 이미 적과 인접(거리 1)한 경우 대상 방향으로 반 칸 돌격 후 복귀하면서 중간 시점 콜백 실행
                    characterMove.LungeTowardsTile(targetTile, onHalfway, onComplete, 2.5f);
                    return true;
                }

                if (tile.CanEnter(characterMove))
                {
                    List<Tile> candidatePath = GameMap.current.FindPath(currentTile, tile, characterMove.capabilities);
                    if (candidatePath == null || candidatePath.Count == 0)
                    {
                        continue;
                    }

                    int pathLen = candidatePath.Count;
                    int d = Tile.GetDistance(currentTile, tile);
                    if (pathLen < bestPathLength || (pathLen == bestPathLength && d < minDistance))
                    {
                        bestPathLength = pathLen;
                        minDistance = d;
                        bestTile = tile;
                        bestPath = candidatePath;
                    }
                }
            }
        }

        if (bestTile != null && bestPath != null)
        {
            AddDashMoveStack(bestPath.Count);
            characterMove.MoveAlongPath(bestPath, bestTile, onComplete, MoveFlag.Dash, 2.5f, onHalfway, trackCamera: true);
            return true;
        }

        // 대상 인접 6칸이 모두 봉쇄되었거나 도달 불가능한 경우 onHalfway 타격 콜백을 실행하지 않음
        onComplete?.Invoke();
        return false;
    }

    private static List<Tile> BuildStepTilePath(GameMap map, Vector2Int startCoord, Vector2Int finalCoord)
    {
        List<Tile> path = new List<Tile>();
        if (map == null || startCoord == finalCoord) return path;

        List<Vector2Int> lineCoords = GameMap.GetLineCoords(startCoord, finalCoord, includeOrigin: false);
        for (int i = 0; i < lineCoords.Count; i++)
        {
            Tile stepTile = map.GetTile(lineCoords[i]);
            if (stepTile != null)
            {
                path.Add(stepTile);
            }
        }

        return path;
    }

    /// <summary>
    /// 대상 캐릭터의 활성 전투 덱 버림 더미에 임시 방해/상태 카드(화상/부상/혼란 등)를 count장 투입합니다.
    /// </summary>
    public int AddTemporaryCardToDiscardPile(string cardId, int count = 1)
    {
        if (activeBattleDeck == null || string.IsNullOrEmpty(cardId) || count <= 0) return 0;
        if (ModLoader.Instance == null || ModLoader.Instance.CardDatabase == null) return 0;
        if (!ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData cardData) || cardData == null) return 0;

        int added = 0;
        for (int i = 0; i < count; i++)
        {
            if (activeBattleDeck.CreateTemporaryCardToDiscardPile(cardData) != null)
            {
                added++;
            }
        }
        return added;
    }

    /// <summary>
    /// 적대 유닛 반대 방향으로 최대 distance칸 안전 후퇴합니다 (원거리 적 인접 시 1칸 후퇴용).
    /// 행동불가/속박/고정 상태이거나 후퇴 가능한 빈 타일이 없으면 false를 반환합니다.
    /// </summary>
    public bool RetreatFrom(Character hostile, int distance = 1)
    {
        if (isDead || IsIncapacitated() || IsRooted() || IsAnchored() ||
            characterMove == null || hostile == null || GameMap.current == null || distance <= 0)
        {
            return false;
        }

        Tile startTile = characterMove.GetCurrentTile();
        if (startTile == null) return false;

        Vector2Int currentCoord = startTile.GetCoord();
        Vector2Int hostileCoord = hostile.GetGridPosition();
        bool movedAny = false;

        for (int step = 0; step < distance; step++)
        {
            if (isDead || IsIncapacitated() || IsRooted() || IsAnchored()) break;

            LookDirection awayDir = HexMath.DirectionFromCoords(hostileCoord, currentCoord, characterMove.facingDirection);
            Vector2Int preferredCoord = HexMath.Step(currentCoord, awayDir, 1);
            Tile nextTile = GameMap.current.GetTile(preferredCoord);

            if (nextTile == null || !nextTile.CanEnter(characterMove))
            {
                // 직선 후퇴가 막힌 경우 적과의 거리가 증가하는 인접 빈 타일을 폴백 탐색
                int curDist = HexMath.Distance(currentCoord, hostileCoord);
                int bestDist = curDist;
                nextTile = null;
                for (int d = 0; d < HexMath.DirectionCount; d++)
                {
                    Vector2Int nCoord = HexMath.Step(currentCoord, (LookDirection)d, 1);
                    Tile candidate = GameMap.current.GetTile(nCoord);
                    if (candidate == null || !candidate.CanEnter(characterMove)) continue;
                    int candDist = HexMath.Distance(nCoord, hostileCoord);
                    if (candDist > bestDist)
                    {
                        bestDist = candDist;
                        nextTile = candidate;
                    }
                }
            }

            if (nextTile == null) break;

            bool canContinue = characterMove.StepToTile(nextTile, MoveFlag.Normal, triggerTileHazards: true, consumeMoveStamina: false);
            transform.position = nextTile.transform.position;
            currentCoord = nextTile.GetCoord();
            movedAny = true;
            if (!canContinue || isDead) break;
        }

        return movedAny;
    }

    #endregion
}
