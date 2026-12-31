using System;
using System.Collections.Generic;
using System.Linq;
using CardTypes;
using GameItem.Types;
using XLua;
using EventStructs;

public class Card : IDescribable, ILuaOwnedResource
{
    // 임시·복제 카드 인스턴스들의 고유 ID 충돌 방지를 위한 단일 전역 시퀀스 카운터 (음수 영역)
    private static int nextTemporaryRuntimeID = -1;

    /// <summary>전투 임시 카드·복제 카드·미리보기 카드용 고유 음수 runtimeID를 단일 시퀀스에서 발급합니다.</summary>
    public static int AllocateTemporaryRuntimeId()
    {
        return System.Threading.Interlocked.Decrement(ref nextTemporaryRuntimeID);
    }

    // 정적 카드 데이터 템플릿
    public CardData cardData { get; private set; }

    // 이 카드를 소유한 캐릭터

    public Character owner { get; private set; }

    #region Runtime State Fields (런타임 상태 데이터)

    // 런타임 고유 식별 ID
    public int runtimeID { get; private set; }

    // 전투 중 실시간 변동이 반영되는 카드 비용 (기본값: Data.stamina + appliedUpgradeId)
    private int? _customCost;
    public int currentCost
    {
        get
        {
            if (_customCost.HasValue)
            {
                return _customCost.Value;
            }

            return GetEffectiveCost();
        }
        set
        {
            int expectedNormalCost = GetEffectiveCost();

            if (value == expectedNormalCost)
            {
                _customCost = null;
            }
            else
            {
                _customCost = value;
            }
        }
    }

    /// <summary>
    /// 카드 기본 스태미나에 1회 분기 강화(appliedUpgradeId + appliedUpgradeRatio) 코스트 보정을 합산한 기준 비용을 반환합니다.
    /// </summary>
    public int GetEffectiveCost()
    {
        if (cardData == null) return 0;

        int cost = cardData.stamina;
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null)
        {
            cost = upgrade.ComputeEffectiveBaseCost(cardData, appliedUpgradeRatio);
        }

        float costMod = GetEffectiveValue("cost");
        int baseCost = UnityEngine.Mathf.Max(0, cost + (int)costMod);

        // 광전사의 해방(BerserkerUnleash): 광분 1 이상 보유 시 광분 미소모 카드 코스트 -2 (최소 1, 원가 0이면 0 유지)
        if (owner != null && owner.isBerserkerUnleashed && !ConsumesFrenzy && owner.GetEffectStack("Frenzy") >= 1 && baseCost > 0)
        {
            int minCost = Math.Min(1, baseCost);
            return UnityEngine.Mathf.Max(minCost, baseCost - 2);
        }

        return baseCost;
    }

    // 하위 호환성 및 Lua 모딩용 프록시 프로퍼티
    public string cardName => cardData != null ? cardData.cardName : string.Empty;

    /// <summary>원래 광분(Frenzy)을 소모하는 카드인지 여부 (광전사의 해방 × 끝없는 광기 서로소 판정용).</summary>
    public bool ConsumesFrenzy => cardData != null && cardData.consumesFrenzy;

    /// <summary>저주(Curse) 카드 여부 (마스터 덱 영구 오염).</summary>
    public bool IsCurse => cardData != null && string.Equals(cardData.cardType, "Curse", StringComparison.OrdinalIgnoreCase);

    /// <summary>방해(Status) 카드 여부 (전투 한정 임시 오염, 전투 종료 시 자동 제거).</summary>
    public bool IsStatus => cardData != null && string.Equals(cardData.cardType, "Status", StringComparison.OrdinalIgnoreCase);

    /// <summary>파워(Power) 카드 여부 (시전 후 전투 지속 효과 부여 및 이번 전투 덱에서 제외).</summary>
    public bool IsPower => cardData != null && string.Equals(cardData.cardType, "Power", StringComparison.OrdinalIgnoreCase);

    /// <summary>직접 시전 불가(Unplayable) 태그 보유 여부입니다.</summary>
    public bool IsUnplayable => HasTag("Unplayable");

    /// <summary>휘발(Ethereal) 태그 보유 여부입니다 (턴 종료 시 미사용 자동 소멸).</summary>
    public bool IsEthereal => HasTag("Ethereal");

    /// <summary>메아리(Echo) 태그 보유 여부입니다 (시전 시 이번 턴 휘발 복사본 1장 생성).</summary>
    public bool IsEcho => HasTag("Echo");

    /// <summary>피날레(Finale) 태그 보유 여부입니다 (시전 완료 직후 즉시 턴 종료).</summary>
    public bool IsFinale => HasTag("Finale");

    /// <summary>
    /// 카드가 시전 후 전투 제외 + 마스터 덱 영구 제거(SingleUse) 태그를 보유하는지 여부입니다.
    /// </summary>
    public bool IsSingleUse => HasTag("SingleUse") || HasTag("Single_use");

    /// <summary>
    /// 카드가 시전 후 소멸 더미에 포함되지 않고 이번 전투에서 완전 제외(Destroy)되는 태그를 보유하는지 여부입니다.
    /// </summary>
    public bool IsDestroyOnPlay => HasTag("Destroy");

    /// <summary>
    /// 카드가 시전 후 소멸 더미(exhaustPile)로 이동(Exhaust)되는 태그를 보유하는지 여부입니다.
    /// </summary>
    public bool IsExhaustOnPlay => HasTag("Exhaust");

    /// <summary>
    /// 카드가 사용 시 무덤 대신 소멸 계열(Exhaust/Destroy/SingleUse)로 처리되는 태그를 보유하고 있는지 여부를 반환합니다.
    /// </summary>
    public bool isExhaustOnPlay => IsExhaustOnPlay || IsDestroyOnPlay || IsSingleUse;

    // 전투 중 임시로 생성된 카드인지 여부
    public bool isTemporary { get; set; }

    // 개별 카드 인스턴스 독립 소유 1회 분기 강화 상태 (동명 카드 공유 금지, 평생 1회 제한)
    public string appliedUpgradeId { get; private set; } = string.Empty;
    public float appliedUpgradeRatio { get; private set; } = 0f;
    private CardUpgradeOptionData _cachedAppliedUpgrade;
    private List<EffectArea> _cachedEffectiveAreas;
    private bool _effectiveAreasResolved = false;

    public bool IsUpgraded => !string.IsNullOrEmpty(appliedUpgradeId);
    public bool CanUpgrade => cardData != null && cardData.CanEverBeUpgraded && !IsUpgraded;

    public CardUpgradeOptionData AppliedUpgradeOption
    {
        get
        {
            if (!IsUpgraded) return null;
            if (_cachedAppliedUpgrade != null &&
                string.Equals(_cachedAppliedUpgrade.upgradeId, appliedUpgradeId, StringComparison.Ordinal))
            {
                return _cachedAppliedUpgrade;
            }

            _cachedAppliedUpgrade = ResolveUpgradeOption(cardData, appliedUpgradeId);
            return _cachedAppliedUpgrade;
        }
    }

    public int ExtraDrawOnPlay => AppliedUpgradeOption != null ? Math.Max(0, AppliedUpgradeOption.extraDraw) : 0;
    public int ExtraShieldOnPlay => AppliedUpgradeOption != null ? Math.Max(0, AppliedUpgradeOption.extraShield) : 0;
    public int ExtraStaminaOnPlay => AppliedUpgradeOption != null ? Math.Max(0, AppliedUpgradeOption.extraStamina) : 0;
    public CardUpgradeExtraEffectData ExtraEffectOnPlay => AppliedUpgradeOption != null ? AppliedUpgradeOption.extraEffect : null;
    public IReadOnlyList<CardUpgradeStatModifierData> ExtraStatModifiersOnPlay =>
        AppliedUpgradeOption != null ? AppliedUpgradeOption.extraStatModifiers : null;

    /// <summary>
    /// 강화 옵션으로 부여되는 수명형 StatModifier의 카드 인스턴스 고유 sourceId를 반환합니다.
    /// 동일 카드 재시전 시 Refresh, 서로 다른 카드 시전 시 중첩을 보장합니다.
    /// </summary>
    public string BuildUpgradeStatModifierSourceId()
    {
        string idPart = !string.IsNullOrEmpty(appliedUpgradeId) ? appliedUpgradeId : "Unknown";
        return $"Upgrade_{idPart}_{runtimeID}";
    }

    /// <summary>이 카드 인스턴스가 지정한 분기 강화(upgradeId)를 보유 중인지 조회합니다. (Lua 호출 지원)</summary>
    public bool HasUpgrade(string upgradeId)
    {
        return !string.IsNullOrEmpty(upgradeId) && string.Equals(appliedUpgradeId, upgradeId, StringComparison.Ordinal);
    }

    /// <summary>
    /// 카드별 특수 분기 또는 공용 강화 풀(ModLoader.CardUpgradeDatabase)에서 upgradeId에 대응하는 옵션을 조회합니다.
    /// </summary>
    public static CardUpgradeOptionData ResolveUpgradeOption(
        CardData data,
        string upgradeId,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null)
    {
        if (string.IsNullOrEmpty(upgradeId)) return null;

        if (data != null)
        {
            CardUpgradeOptionData special = data.GetSpecialUpgrade(upgradeId);
            if (special != null) return special;
        }

        if (genericPoolOverride != null && genericPoolOverride.TryGetValue(upgradeId, out CardUpgradeOptionData overrideOpt))
        {
            return overrideOpt;
        }

        if (ModLoader.Instance != null &&
            ModLoader.Instance.CardUpgradeDatabase != null &&
            ModLoader.Instance.CardUpgradeDatabase.TryGetValue(upgradeId, out CardUpgradeOptionData dbOpt))
        {
            return dbOpt;
        }

        return null;
    }

    /// <summary>1회 분기 강화 여부가 반영된 카드 표시 이름을 반환합니다 (일반: '카드명+', 희귀/유니크: '★카드명+').</summary>
    public string GetDisplayName()
    {
        string baseName = cardData != null ? cardData.LocalizedName : string.Empty;
        if (!IsUpgraded) return baseName;

        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.IsRareOrUnique)
        {
            return "\u2605" + baseName + "+";
        }

        return baseName + "+";
    }

    /// <summary>강화 분기 보정이 반영된 최소 사거리를 반환합니다.</summary>
    public int GetEffectiveMinDistance()
    {
        if (cardData == null) return 0;
        int minDist = cardData.targetMinDistance;
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.minDistanceDelta != 0)
        {
            minDist = UnityEngine.Mathf.Max(0, minDist + upgrade.minDistanceDelta);
        }
        return minDist;
    }

    /// <summary>강화 분기 보정이 반영된 최대 사거리를 반환합니다.</summary>
    public int GetEffectiveMaxDistance()
    {
        if (cardData == null) return 0;
        int minDist = GetEffectiveMinDistance();
        int maxDist = cardData.targetMaxDistance;
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.maxDistanceDelta != 0)
        {
            maxDist = UnityEngine.Mathf.Max(minDist, maxDist + upgrade.maxDistanceDelta);
        }
        return maxDist;
    }

    /// <summary>강화 분기 보정이 반영된 지정/무작위 타깃 수를 반환합니다.</summary>
    public int GetEffectiveTargetCount()
    {
        if (cardData == null) return 1;
        int count = UnityEngine.Mathf.Max(1, cardData.targetCount);
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.targetCountDelta != 0)
        {
            count = UnityEngine.Mathf.Max(1, count + upgrade.targetCountDelta);
        }
        return count;
    }

    /// <summary>강화 분기의 범위 교체(overrideEffectAreaList) 또는 반경 확장(areaDistanceDelta)이 반영된 범위 목록을 반환합니다.</summary>
    public IReadOnlyList<EffectArea> GetEffectiveEffectAreaList()
    {
        if (cardData == null) return null;
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade == null) return cardData.additionalEffectAreaList;

        if (!_effectiveAreasResolved)
        {
            _cachedEffectiveAreas = upgrade.BuildEffectiveEffectAreas(cardData.additionalEffectAreaList);
            _effectiveAreasResolved = true;
        }

        if (_cachedEffectiveAreas != null && _cachedEffectiveAreas.Count > 0)
        {
            return _cachedEffectiveAreas;
        }
        return cardData.additionalEffectAreaList;
    }

    // 이 인스턴스에 붙은 태그 이름 목록 (예: "Preserve", "Vanguard")
    public HashSet<string> tagNames { get; private set; } = new HashSet<string>();

    // 이 카드 인스턴스에 장착된 태그(동작 포함) 목록
    public List<CardTag> attachedTags { get; private set; } = new List<CardTag>();

    #endregion

    public LuaTable luaTable { get; private set; }
    private readonly List<object> activeProxies = new List<object>();
    private Func<LuaTable, Card, Character, bool> _luaCanPlay;
    private Action<LuaTable, Card, Character> _luaSpendCosts;
    private bool _isDisposed = false;
    public bool IsDisposed => _isDisposed;
    public bool IsEventBoundToCharacter { get; private set; }

    public Card(CardData data, Character owner, LuaTable luaLogic, int runtimeID, bool bindCharacterEvents = true)
    {
        this.cardData = data;
        this.owner = owner;
        this.luaTable = luaLogic;
        this.runtimeID = runtimeID;
        this.IsEventBoundToCharacter = bindCharacterEvents;

        // 초기 런타임 비용 설정 (기본값은 GetEffectiveCost에 위임)
        this._customCost = null;

        // 0. CardData 기본 태그 부착
        if (data != null && data.defaultTags != null)
        {
            for (int i = 0; i < data.defaultTags.Count; i++)
            {
                AddTag(data.defaultTags[i]);
            }
        }

        // 1. Lua 측 OnInit 함수 호출 (초기화)
        if (luaTable != null)
        {
            LuaManager.RegisterResource(this);
        }

        var luaOnInit = luaTable?.Get<Action<LuaTable, Card, Character>>("OnInit");
        luaOnInit?.Invoke(luaTable, this, owner);

        // 2. 고빈도 호출 Lua 델리게이트 사전 캐싱
        if (luaTable != null)
        {
            _luaCanPlay = luaTable.Get<Func<LuaTable, Card, Character, bool>>("CanPlay");
            _luaSpendCosts = luaTable.Get<Action<LuaTable, Card, Character>>("SpendCosts");
        }

        // 3. 캐릭터 이벤트 자동 바인딩 (마스터 덱 등 비전투 인스턴스는 bindCharacterEvents=false로 이중 바인딩 차단)
        if (bindCharacterEvents && owner != null && owner.eventBus != null)
        {
            LuaEventBinder.BindCharacterEvents(luaTable, owner.eventBus, activeProxies);
        }
    }

    /// <summary>
    /// 이 카드와 부착된 모든 태그의 캐릭터 이벤트 버스 구독을 해제합니다.
    /// 마스터 덱(PlayerDeck)에 외부 카드가 편입될 때 전투 덱 복제본과의 이중 바인딩을 차단하는 데 사용됩니다.
    /// </summary>
    public void UnbindCharacterEvents()
    {
        if (owner != null && owner.eventBus != null && activeProxies.Count > 0)
        {
            LuaEventBinder.UnbindCharacterEvents(owner.eventBus, activeProxies);
        }
        LuaEventBinder.DisposeProxies(activeProxies);

        if (attachedTags != null)
        {
            for (int i = 0; i < attachedTags.Count; i++)
            {
                if (attachedTags[i] != null)
                {
                    attachedTags[i].UnbindCharacterEvents();
                }
            }
        }

        IsEventBoundToCharacter = false;
    }

    public void ReleaseLuaResources()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        // 1. 장착된 모든 카드 태그 정리
        if (attachedTags != null)
        {
            foreach (var tag in attachedTags)
            {
                tag.OnDetached();
            }
            attachedTags.Clear();
        }

        bool canInvokeLuaCallback = LuaManager.IsLuaEnvValid;
        bool canDisposeLuaNative = LuaManager.IsLuaEnvAlive;

        // 2. Lua 측 OnRemoved 함수 호출 (일반 런타임 제거 시에만 실행, 앱 종료/LuaEnv 해제 중에는 부작용 및 신규 델리게이트 생성 방지)
        if (luaTable != null && canInvokeLuaCallback)
        {
            var luaOnRemoved = luaTable.Get<Action<LuaTable, Card, Character>>("OnRemoved");
            luaOnRemoved?.Invoke(luaTable, this, owner);
        }

        // 3. 캐릭터 이벤트 버스 구독 해제
        if (owner != null && owner.eventBus != null)
        {
            LuaEventBinder.UnbindCharacterEvents(owner.eventBus, activeProxies);
        }

        // 4. 리소스 정리 (InterfaceBridge 프록시, 캐싱 델리게이트, LuaTable 네이티브 참조 일괄 해제)
        LuaEventBinder.DisposeProxies(activeProxies);
        _luaCanPlay = null;
        _luaSpendCosts = null;
        if (luaTable != null)
        {
            if (canDisposeLuaNative)
            {
                luaTable.Dispose();
            }
            luaTable = null;
        }
    }

    /// <summary>
    /// 카드 인스턴스를 강화 단계(upgradeLevel), 개조 슬롯(appliedMasteryId) 및 태그 상태를 포함하여 값 복사 격리(Deep Copy)합니다.
    /// 복제본의 상태 변조는 마스터 덱 원본 인스턴스에 절대 영향을 주지 않습니다.
    /// </summary>
    public Card Clone(Character newOwner = null, int? newRuntimeID = null)
    {
        // 1. Card 및 새로운 Lua 인스턴스 생성 (식별자 충돌 방지를 위해 newRuntimeID가 지정되지 않으면 음수 전역 고유 시퀀스 ID 자동 순차 발급)
        int id = newRuntimeID ?? AllocateTemporaryRuntimeId();
        Character resolvedOwner = newOwner != null ? newOwner : this.owner;
        Card clonedCard = ModObjectFactory.CreateCard(cardData, resolvedOwner, id, fallbackToPrototypeWithoutLuaManager: true, bindCharacterEvents: true);

        // 2. 개별 1회 분기 강화 상태 및 확정 동적 배율 값 복사 (공유 참조 완전 차단)
        clonedCard.RestoreUpgradeState(
            this.appliedUpgradeId,
            _cachedAppliedUpgrade != null
                ? new Dictionary<string, CardUpgradeOptionData> { { _cachedAppliedUpgrade.upgradeId, _cachedAppliedUpgrade } }
                : null,
            this.appliedUpgradeRatio);

        // 3. 붙어 있던 추가 동적 태그 복사 (AddTag를 통해 C# 및 Lua 로직 바인딩)
        if (this.tagNames != null)
        {
            foreach (var tagName in this.tagNames)
            {
                clonedCard.AddTag(tagName);
            }
        }

        // 4. 커스텀 비용(전투 중 코스트 변조 등) 및 임시 플래그 복사
        clonedCard._customCost = this._customCost;
        clonedCard.isTemporary = this.isTemporary;

        return clonedCard;
    }

    /// <summary>
    /// 원본 카드 인스턴스를 변경하지 않고 지정한 분기 강화 선택지가 가상 적용된 미리보기용 Card 복제본을 생성합니다.
    /// 캐릭터 이벤트 버스에 바인딩하지 않으므로(bindCharacterEvents = false), 사용 종료 시 호출부가 반드시 Dispose()해야 합니다.
    /// </summary>
    public Card CreateUpgradePreview(
        RolledUpgradeChoice choice,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null)
    {
        if (cardData == null || !CanUpgrade || !choice.IsValid)
        {
            return null;
        }

        int previewRuntimeId = AllocateTemporaryRuntimeId();
        Card previewCard = ModObjectFactory.CreateCard(
            cardData,
            owner: this.owner,
            runtimeId: previewRuntimeId,
            fallbackToPrototypeWithoutLuaManager: true,
            bindCharacterEvents: false);

        if (previewCard == null)
        {
            return null;
        }

        if (this.tagNames != null)
        {
            foreach (string tagName in this.tagNames)
            {
                previewCard.AddTag(tagName);
            }
        }

        previewCard._customCost = this._customCost;
        previewCard.isTemporary = this.isTemporary;

        IReadOnlyDictionary<string, CardUpgradeOptionData> lookupPool = genericPoolOverride;
        if (choice.option != null)
        {
            Dictionary<string, CardUpgradeOptionData> mergedPool = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);
            if (genericPoolOverride != null)
            {
                foreach (var kvp in genericPoolOverride)
                {
                    mergedPool[kvp.Key] = kvp.Value;
                }
            }
            mergedPool[choice.option.upgradeId] = choice.option;
            lookupPool = mergedPool;
        }

        if (!previewCard.ApplyBranchUpgrade(choice.UpgradeId, lookupPool, choice.rolledRatio))
        {
            previewCard.Dispose();
            return null;
        }

        return previewCard;
    }

    /// <summary>
    /// 마스터 덱에 안전하게 안착시킬 때 runtimeID를 고유 번호로 갱신하기 위한 메서드입니다.
    /// </summary>
    public void UpdateRuntimeID(int newID)
    {
        this.runtimeID = newID;
    }

    /// <summary>
    /// 카드의 기본 수치(Base Value)를 반환합니다.
    /// </summary>
    public float GetBaseValue(string valueKey)
    {
        if (cardData != null && cardData.baseValues != null && cardData.baseValues.TryGetValue(valueKey, out float val))
        {
            return val;
        }
        return 0f;
    }

    /// <summary>
    /// 카드의 실시간 최종 수치(Effective Value)를 소수점 이하 불필요한 0을 제거하여 포맷팅된 문자열로 반환합니다.
    /// 예: 2.0 -> "2", 2.5304 -> "2.5304"
    /// </summary>
    public string GetFormattedValue(string valueKey)
    {
        float val = GetEffectiveValue(valueKey);
        double rounded = Math.Round((double)val, 5);
        return rounded.ToString("0.#####");
    }

    /// <summary>
    /// 카드의 기본 수치(Base Value)를 소수점 이하 불필요한 0을 제거하여 포맷팅된 문자열로 반환합니다.
    /// 예: 2.0 -> "2", 2.5304 -> "2.5304"
    /// </summary>
    public string GetBaseFormattedValue(string valueKey)
    {
        float val = GetBaseValue(valueKey);
        double rounded = Math.Round((double)val, 5);
        return rounded.ToString("0.#####");
    }

    /// <summary>
    /// 카드 인스턴스의 기본 수치(baseValues)에 1회 분기 강화(appliedUpgradeId + appliedUpgradeRatio) 보정을 반영한 최종 수치를 계산합니다.
    /// </summary>
    public float GetEffectiveValue(string valueKey)
    {
        if (cardData == null || string.IsNullOrEmpty(valueKey)) return 0f;

        float val = 0f;
        if (cardData.baseValues != null && cardData.baseValues.TryGetValue(valueKey, out float baseVal))
        {
            val = baseVal;
        }

        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null)
        {
            val = upgrade.ComputeEffectiveValue(cardData, valueKey, val, appliedUpgradeRatio);
        }

        return val;
    }

    /// <summary>
    /// YAML description 템플릿을 Lua에 넘겨 토큰 치환을 위임하고, 공용 강화 추가·제거 효과를 자동 반영합니다.
    /// </summary>
    public string GetDescription()
    {
        string template = cardData?.LocalizedDescription ?? string.Empty;
        string resolved = template;

        if (luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            var luaFunc = luaTable.Get<Func<LuaTable, Card, string, string>>("GetDescription");
            if (luaFunc != null)
            {
                resolved = luaFunc(luaTable, this, template);
            }
        }

        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null)
        {
            // 강화로 제거된 기본 태그 토큰(예: [cardtag.Exhaust].)이 본문에 남아있으면 정리
            if (upgrade.removeTags != null && !string.IsNullOrEmpty(resolved))
            {
                for (int i = 0; i < upgrade.removeTags.Count; i++)
                {
                    string removedTag = upgrade.removeTags[i];
                    if (string.IsNullOrEmpty(removedTag) || HasTag(removedTag)) continue;
                    string tokenWithDotSpace = $"[cardtag.{removedTag}]. ";
                    string tokenWithDot = $"[cardtag.{removedTag}].";
                    string tokenPlain = $"[cardtag.{removedTag}]";
                    resolved = resolved.Replace(tokenWithDotSpace, string.Empty)
                                       .Replace(tokenWithDot, string.Empty)
                                       .Replace(tokenPlain, string.Empty)
                                       .Trim();
                }
            }

            List<string> bonusItems = null;
            List<string> penaltyItems = null;

            if (upgrade.addTags != null)
            {
                for (int i = 0; i < upgrade.addTags.Count; i++)
                {
                    string tagId = upgrade.addTags[i];
                    string tagLabel = GetKoreanTagLabel(tagId);
                    string tagKeyword = $"[cardtag.{tagId}]";
                    bool alreadyMentioned = !string.IsNullOrEmpty(resolved) &&
                        (resolved.IndexOf(tagKeyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                         (!string.IsNullOrEmpty(tagLabel) && resolved.IndexOf(tagLabel, StringComparison.Ordinal) >= 0));
                    if (!string.IsNullOrEmpty(tagLabel) && !alreadyMentioned)
                    {
                        if (IsPenaltyCardTag(tagId))
                        {
                            penaltyItems ??= new List<string>();
                            penaltyItems.Add(tagKeyword);
                        }
                        else
                        {
                            bonusItems ??= new List<string>();
                            bonusItems.Add($"+{tagKeyword}");
                        }
                    }
                }
            }

            if (upgrade.extraShield > 0)
            {
                bonusItems ??= new List<string>();
                bonusItems.Add($"방어도 +{upgrade.extraShield}");
            }
            if (upgrade.extraStamina > 0)
            {
                bonusItems ??= new List<string>();
                bonusItems.Add($"스태미나 +{upgrade.extraStamina}");
            }
            if (upgrade.extraDraw > 0)
            {
                bonusItems ??= new List<string>();
                bonusItems.Add($"카드 {upgrade.extraDraw}장 드로우");
            }
            if (upgrade.extraEffect != null && !string.IsNullOrEmpty(upgrade.extraEffect.effectId))
            {
                string effectName = upgrade.extraEffect.effectId;
                bool isDebuff = false;
                if (ModLoader.Instance != null &&
                    ModLoader.Instance.EffectDatabase != null &&
                    ModLoader.Instance.EffectDatabase.TryGetValue(upgrade.extraEffect.effectId, out EffectData effData) &&
                    effData != null)
                {
                    if (!string.IsNullOrEmpty(effData.LocalizedName))
                    {
                        effectName = effData.LocalizedName;
                    }
                    isDebuff = effData.effectType == EffectType.Debuff;
                }
                string effectSummary = upgrade.extraEffect.duration > 0f
                    ? $"{effectName} ({FormatUpgradeSeconds(upgrade.extraEffect.duration)})"
                    : effectName;
                if (isDebuff)
                {
                    penaltyItems ??= new List<string>();
                    penaltyItems.Add(effectSummary);
                }
                else
                {
                    bonusItems ??= new List<string>();
                    bonusItems.Add(effectSummary);
                }
            }
            if (upgrade.extraStatModifiers != null && upgrade.extraStatModifiers.Count > 0)
            {
                for (int i = 0; i < upgrade.extraStatModifiers.Count; i++)
                {
                    CardUpgradeStatModifierData mod = upgrade.extraStatModifiers[i];
                    if (mod == null || string.IsNullOrEmpty(mod.statKey) || Math.Abs(mod.value) <= 0.0001f) continue;

                    string statLabel = LocalizationManager.GetOrDefault(
                        $"upgrade.preview.stat.{mod.statKey}",
                        StatTargetRegistry.GetDisplayName(mod.statKey));
                    bool isPercent = string.Equals(mod.op, "Percent", StringComparison.OrdinalIgnoreCase);
                    string deltaText = isPercent
                        ? $"{(mod.value >= 0f ? "+" : string.Empty)}{Math.Round((double)(mod.value * 100f), 1):0.#}%"
                        : $"{(mod.value >= 0f ? "+" : string.Empty)}{Math.Round((double)mod.value, 2):0.##}";
                    bool isDuration = string.Equals(mod.lifetime, "DurationSeconds", StringComparison.OrdinalIgnoreCase) && mod.duration > 0f;
                    string modSummary = isDuration
                        ? $"{statLabel} {deltaText} ({FormatUpgradeSeconds(mod.duration)})"
                        : $"{statLabel} {deltaText}";
                    // 이동 비용(MoveStaminaCost)은 증가가 패널티, 감소가 이득입니다.
                    bool isPenaltyMod = string.Equals(mod.statKey, "MoveStaminaCost", StringComparison.OrdinalIgnoreCase)
                        ? mod.value > 0f
                        : mod.value < 0f;
                    if (isPenaltyMod)
                    {
                        penaltyItems ??= new List<string>();
                        penaltyItems.Add(modSummary);
                    }
                    else
                    {
                        bonusItems ??= new List<string>();
                        bonusItems.Add(modSummary);
                    }
                }
            }

            List<string> segments = null;
            if (bonusItems != null && bonusItems.Count > 0)
            {
                segments ??= new List<string>(2);
                segments.Add($"<color=#8BE9FD>{string.Join(" · ", bonusItems)}</color>");
            }
            if (penaltyItems != null && penaltyItems.Count > 0)
            {
                segments ??= new List<string>(2);
                segments.Add($"<color=#FF8A80>{string.Join(" · ", penaltyItems)}</color>");
            }

            if (segments != null && segments.Count > 0)
            {
                string suffix = string.Join(" · ", segments);
                resolved = string.IsNullOrEmpty(resolved)
                    ? suffix
                    : $"{resolved}\n{suffix}";
            }
        }

        return resolved;
    }

    private static string FormatUpgradeSeconds(float seconds)
    {
        string format = LocalizationManager.GetOrDefault("upgrade.preview.seconds", "{0}초");
        string numText = Math.Round((double)seconds, 1).ToString("0.#");
        return string.Format(format, numText);
    }

    private static bool IsPenaltyCardTag(string tagName)
    {
        return tagName switch
        {
            "Exhaust" => true,
            "Ethereal" => true,
            "SingleUse" => true,
            "Single_use" => true,
            "Destroy" => true,
            "Unplayable" => true,
            _ => false
        };
    }

    private static string GetKoreanTagLabel(string tagName)
    {
        return tagName switch
        {
            "Preserve" => "보존",
            "Echo" => "메아리",
            "Exhaust" => "소멸",
            "Ethereal" => "휘발",
            "SingleUse" => "일회성",
            "Single_use" => "일회성",
            "Destroy" => "파괴",
            "Finale" => "피날레",
            "Unplayable" => "사용 불가",
            _ => tagName
        };
    }

    /// <summary>
    /// 카드의 루아 실행 함수를 호출합니다.
    /// </summary>
    public void Execute(CardInfo info)
    {
        if (luaTable != null && !LuaManager.IsShuttingDown && !LuaManager.IsDisposing)
        {
            var luaFunc = luaTable.Get<Action<LuaTable, CardInfo>>("Execute");
            luaFunc?.Invoke(luaTable, info);
        }
    }

    /// <summary>
    /// 이 카드를 현재 시점에서 시전할 수 있는지 실시간으로 검사합니다.
    /// C#의 Stamina 비용 검사와 Lua의 CanPlay 재정의 함수를 평가합니다.
    /// </summary>
    public bool CanPlay(Character caster)
    {
        return TryCheckPlayable(caster, out _, out _);
    }

    /// <summary>
    /// 지정한 가용 스태미나 기준으로 이 카드를 시전할 수 있는지 검사합니다.
    /// (적 행동 예고 평가 시 턴 시작 전 예상 최대 스태미나 기준 검증 등에 사용됩니다.)
    /// </summary>
    public bool CanPlayWithStamina(Character caster, float availableStamina)
    {
        return TryCheckPlayableWithStamina(caster, availableStamina, out _, out _);
    }

    /// <summary>
    /// 현재 시전자 스태미나 기준으로 카드 시전 가능 여부와 실패 사유·메시지를 검사합니다.
    /// </summary>
    public bool TryCheckPlayable(Character caster, out CardPlayFailReason failReason, out string customMessage)
    {
        float availableStamina = caster != null ? caster.curStamina : 0f;
        return TryCheckPlayableWithStamina(caster, availableStamina, out failReason, out customMessage);
    }

    /// <summary>
    /// 지정한 가용 스태미나 기준으로 카드 시전 가능 여부와 실패 사유·메시지를 검사합니다.
    /// </summary>
    public bool TryCheckPlayableWithStamina(Character caster, float availableStamina, out CardPlayFailReason failReason, out string customMessage)
    {
        // 1. 카드/시전자 유효성 검증
        if (_isDisposed || caster == null)
        {
            failReason = CardPlayFailReason.Unknown;
            customMessage = "카드를 사용할 수 없습니다.";
            return false;
        }

        // 1-1. 사용 불가(Unplayable) 태그 차단
        if (IsUnplayable)
        {
            failReason = CardPlayFailReason.ConditionNotMet;
            customMessage = "사용할 수 없는 카드입니다.";
            return false;
        }

        // 2. 스태미나 기본 비용 유효성 검증
        if (availableStamina < currentCost)
        {
            failReason = CardPlayFailReason.InsufficientStamina;
            customMessage = "스태미나가 부족합니다.";
            return false;
        }

        // 3. 카드 사용 시도 이벤트(IOnTryUseCard) 평가 (예: 무장해제)
        if (caster.eventBus != null)
        {
            CardInfo tryInfo = new CardInfo(caster, this, CardFlag.Normal);
            CombatEventDispatcher.DispatchTryUseCard(caster.eventBus, tryInfo);
            if (tryInfo.HasFlag(CardFlag.Cancel))
            {
                failReason = CardPlayFailReason.BlockedByEffect;
                customMessage = "상태이상 효과로 카드를 사용할 수 없습니다.";
                return false;
            }
        }

        // 4. 캐싱된 Lua CanPlay 델리게이트가 있다면 호출하여 최종 검증 진행
        if (luaTable != null && _luaCanPlay != null)
        {
            try
            {
                if (!_luaCanPlay.Invoke(luaTable, this, caster))
                {
                    failReason = CardPlayFailReason.ConditionNotMet;
                    customMessage = "카드 사용 조건을 충족하지 못했습니다.";
                    return false;
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"[Card.CanPlay] '{cardName}' Lua CanPlay 실행 실패:\n{e.Message}");
            }
        }

        failReason = CardPlayFailReason.None;
        customMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// 카드 시전에 소요되는 기본 비용(Stamina) 및 Lua의 커스텀 비용(HP, Gold 등)을 차감합니다.
    /// </summary>
    public void SpendCosts(Character caster)
    {
        if (_isDisposed || caster == null) return;

        // 1. 기본 스태미나 소모 차감 및 광전사의 해방 광분 1 소모 처리
        bool consumeBerserkerFrenzy = caster.isBerserkerUnleashed && !ConsumesFrenzy && caster.GetEffectStack("Frenzy") >= 1 && cardData != null && cardData.stamina > 0;
        if (currentCost > 0)
        {
            caster.SpendStamina(new StaminaInfo(caster, caster, currentCost, StaminaFlag.Normal));
        }
        if (consumeBerserkerFrenzy)
        {
            caster.ConsumeEffectStack("Frenzy", 1);
        }

        // 2. 캐싱된 Lua SpendCosts 델리게이트가 있다면 호출하여 커스텀 비용 소모 진행
        if (luaTable != null && _luaSpendCosts != null)
        {
            try
            {
                _luaSpendCosts.Invoke(luaTable, this, caster);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"[Card.SpendCosts] '{cardName}' Lua SpendCosts 실행 실패:\n{e.Message}");
            }
        }
    }

    /// <summary>
    /// 이 카드 인스턴스에 1회 분기 강화(appliedUpgradeId + appliedUpgradeRatio)를 영구 적용합니다.
    /// 이미 강화된 카드(IsUpgraded == true)이거나 강화 불가 카드(저주/방해)면 false를 반환합니다.
    /// </summary>
    public bool ApplyBranchUpgrade(
        string upgradeId,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float appliedRatio = 0f)
    {
        if (!CanUpgrade || string.IsNullOrEmpty(upgradeId))
        {
            return false;
        }

        CardUpgradeOptionData option = ResolveUpgradeOption(cardData, upgradeId, genericPoolOverride);
        if (option == null)
        {
            return false;
        }

        appliedUpgradeId = option.upgradeId;
        appliedUpgradeRatio = option.UsesAnyDynamicPercent ? option.ResolveEffectiveRatio(appliedRatio) : 0f;
        _cachedAppliedUpgrade = option;
        _cachedEffectiveAreas = option.BuildEffectiveEffectAreas(cardData != null ? cardData.additionalEffectAreaList : null);
        _effectiveAreasResolved = true;
        _customCost = null;

        ApplyUpgradeTagModifications(option);
        return true;
    }

    /// <summary>
    /// 세이브 파일 또는 Clone()으로부터 개별 카드 인스턴스의 1회 분기 강화 상태와 동적 배율을 복원합니다.
    /// </summary>
    public void RestoreUpgradeState(
        string savedUpgradeId,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float savedRatio = 0f)
    {
        appliedUpgradeId = string.Empty;
        appliedUpgradeRatio = 0f;
        _cachedAppliedUpgrade = null;
        _cachedEffectiveAreas = null;
        _effectiveAreasResolved = false;
        _customCost = null;

        if (string.IsNullOrEmpty(savedUpgradeId))
        {
            return;
        }

        CardUpgradeOptionData option = ResolveUpgradeOption(cardData, savedUpgradeId, genericPoolOverride);
        if (option != null)
        {
            appliedUpgradeId = option.upgradeId;
            appliedUpgradeRatio = option.UsesAnyDynamicPercent ? option.ResolveEffectiveRatio(savedRatio) : 0f;
            _cachedAppliedUpgrade = option;
            _cachedEffectiveAreas = option.BuildEffectiveEffectAreas(cardData != null ? cardData.additionalEffectAreaList : null);
            _effectiveAreasResolved = true;
            ApplyUpgradeTagModifications(option);
        }
        else
        {
            appliedUpgradeId = savedUpgradeId;
            appliedUpgradeRatio = savedRatio;
        }
    }

    private void ApplyUpgradeTagModifications(CardUpgradeOptionData option)
    {
        if (option == null) return;

        if (option.removeTags != null)
        {
            for (int i = 0; i < option.removeTags.Count; i++)
            {
                RemoveTag(option.removeTags[i]);
            }
        }

        if (option.addTags != null)
        {
            for (int i = 0; i < option.addTags.Count; i++)
            {
                AddTag(option.addTags[i]);
            }
        }
    }

    /// <summary>
    /// 이 카드 인스턴스에 특정 태그가 부착되어 있는지 조회합니다.
    /// Lua에서도 card:HasTag("Preserve") 형태로 호출 가능합니다.
    /// </summary>
    public bool HasTag(string tagName)
    {
        return tagNames != null && tagNames.Contains(tagName);
    }

    /// <summary>
    /// 카드 인스턴스에 새로운 태그를 부착합니다.
    /// Lua 스크립트가 없는 마커 태그(Exhaust, Destroy, SingleUse, Preserve 등)도 tagNames에 항상 등록합니다.
    /// </summary>
    public void AddTag(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return;
        if (HasTag(tagName)) return;

        // 빠른 조회를 위해 마커 태그도 포함하여 tagNames 해시셋에 먼저 저장
        tagNames.Add(tagName);

        if (LuaManager.Instance == null) return;

        // LuaManager를 통해 온디맨드로 프로토타입 획득 (전용 Lua 스크립트가 있는 태그만 인스턴스 부착)
        var proto = LuaManager.Instance.GetCardTagPrototype(tagName);
        if (proto == null) return;

        // NewInstance 헬퍼를 통해 인스턴스화
        LuaTable luaInstance = LuaManager.Instance.NewInstance(proto);

        if (luaInstance != null)
        {
            CardTag cardTag = new CardTag(tagName, luaInstance);
            attachedTags.Add(cardTag);
            cardTag.OnAttached(this);
        }
    }

    /// <summary>
    /// 카드 인스턴스에서 태그를 제거합니다.
    /// </summary>
    public void RemoveTag(CardTag cardTag)
    {
        if (cardTag == null) return;

        if (attachedTags.Remove(cardTag))
        {
            tagNames.Remove(cardTag.tagName);
            cardTag.OnDetached();
        }
    }

    /// <summary>
    /// 태그 이름으로 카드 인스턴스에서 태그를 제거합니다. (메아리 복사본의 Echo 태그 제거 등)
    /// </summary>
    public bool RemoveTag(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return false;

        bool removed = tagNames.Remove(tagName);
        for (int i = attachedTags.Count - 1; i >= 0; i--)
        {
            CardTag ct = attachedTags[i];
            if (ct != null && string.Equals(ct.tagName, tagName, StringComparison.Ordinal))
            {
                attachedTags.RemoveAt(i);
                ct.OnDetached();
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>
    /// 턴 종료 시 손패에 남아있는 카드의 선택적 Lua 콜백(OnTurnEndInHand)을 실행합니다.
    /// (저주/방해 카드의 턴 종료 손패 잔류 페널티용)
    /// </summary>
    public void InvokeOnTurnEndInHand(Character caster, BattleDeck battleDeck)
    {
        if (_isDisposed || luaTable == null || !LuaManager.IsLuaEnvValid) return;

        var luaFunc = luaTable.Get<Action<LuaTable, Card, Character, BattleDeck>>("OnTurnEndInHand");
        if (luaFunc == null) return;

        try
        {
            luaFunc.Invoke(luaTable, this, caster, battleDeck);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogError($"[Card.OnTurnEndInHand] '{cardName}' Lua OnTurnEndInHand 실행 실패:\n{e.Message}");
        }
    }

    public const float DefaultForgeCommonChance = 0.78f;
    public const float DefaultForgeComboChance = 0.08f;
    public const float DefaultForgeRareChance = 0.11f;
    public const float DefaultForgeUniqueChance = 0.03f;

    public const float DefaultAltarCommonChance = 0.30f;
    public const float DefaultAltarComboChance = 0.15f;
    public const float DefaultAltarRareChance = 0.35f;
    public const float DefaultAltarUniqueChance = 0.20f;

    private enum UpgradeRollBucket
    {
        Common = 0,
        Combo = 1,
        Rare = 2,
        Unique = 3
    }

    private readonly struct UpgradeCandidate
    {
        public readonly RolledUpgradeChoice choice;
        public readonly string deduplicationKey;
        public readonly double weight;

        public UpgradeCandidate(RolledUpgradeChoice choice, string deduplicationKey, double weight)
        {
            this.choice = choice;
            this.deduplicationKey = deduplicationKey;
            this.weight = weight;
        }
    }

    /// <summary>
    /// stageSeed 및 rerollSalt 기반으로 이 카드 인스턴스에 대한 1회 분기 강화 선택지(기본 3개)를 결정론적으로 추첨합니다.
    /// 모든 슬롯이 개별 버킷 확률(Common / Combo / Rare / Unique)을 독립적으로 굴리며,
    /// 동적 퍼센트 배율 확정 및 버림 후 무변화(0 변화) 옵션은 자동으로 후보에서 제외됩니다.
    /// 동일 upgradeId라도 버림(floor) 적용 후 최종 표시 수치가 다르면 함께 등장할 수 있으며, 최종 수치가 동일하면 중복 차단됩니다.
    /// </summary>
    public static List<RolledUpgradeChoice> RollBranchUpgradeChoices(
        Card card,
        int stageSeed,
        bool isHighTierAltar = false,
        int choiceCount = 3,
        int rerollSalt = 0,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float? customRareChance = null,
        float? customUniqueChance = null,
        float? customComboChance = null)
    {
        List<RolledUpgradeChoice> result = new List<RolledUpgradeChoice>();
        if (card == null || card.cardData == null || !card.CanUpgrade || choiceCount <= 0)
        {
            return result;
        }

        IReadOnlyDictionary<string, CardUpgradeOptionData> pool = genericPoolOverride;
        if (pool == null && ModLoader.Instance != null)
        {
            pool = ModLoader.Instance.CardUpgradeDatabase;
        }

        List<CardUpgradeOptionData> rawPoolOptions = new List<CardUpgradeOptionData>();
        if (pool != null)
        {
            foreach (CardUpgradeOptionData opt in pool.Values)
            {
                if (opt != null && !string.IsNullOrEmpty(opt.upgradeId))
                {
                    rawPoolOptions.Add(opt);
                }
            }
        }

        List<CardUpgradeOptionData> rawSpecialOptions = new List<CardUpgradeOptionData>();
        if (card.cardData.specialUpgrades != null)
        {
            for (int i = 0; i < card.cardData.specialUpgrades.Count; i++)
            {
                CardUpgradeOptionData spec = card.cardData.specialUpgrades[i];
                if (spec != null && !string.IsNullOrEmpty(spec.upgradeId))
                {
                    spec.tier = CardUpgradeTier.Unique;
                    spec.IsCardSignature = true;
                    rawSpecialOptions.Add(spec);
                }
            }
        }

        // 프로세스·플랫폼 간 완벽한 결정론 보장을 위해 항상 upgradeId 사전순 정렬 후 고유 수치 후보 전개 및 버킷 분배
        rawPoolOptions.Sort((a, b) => StringComparer.Ordinal.Compare(a.upgradeId, b.upgradeId));
        rawSpecialOptions.Sort((a, b) => StringComparer.Ordinal.Compare(a.upgradeId, b.upgradeId));

        int deterministicSeed = ComputeDeterministicUpgradeSeed(stageSeed, card.cardName, card.runtimeID, rerollSalt);
        System.Random rng = new System.Random(deterministicSeed);

        List<UpgradeCandidate> commonCandidates = new List<UpgradeCandidate>();
        List<UpgradeCandidate> comboCandidates = new List<UpgradeCandidate>();
        List<UpgradeCandidate> rareCandidates = new List<UpgradeCandidate>();
        List<UpgradeCandidate> uniqueCandidates = new List<UpgradeCandidate>();

        CollectEligibleCandidates(card.cardData, rawPoolOptions, commonCandidates, comboCandidates, rareCandidates, uniqueCandidates);
        CollectEligibleCandidates(card.cardData, rawSpecialOptions, commonCandidates, comboCandidates, rareCandidates, uniqueCandidates);

        OrderByWeightedDeterministic(commonCandidates, rng);
        OrderByWeightedDeterministic(comboCandidates, rng);
        OrderByWeightedDeterministic(rareCandidates, rng);
        OrderByWeightedDeterministic(uniqueCandidates, rng);

        ResolveSlotBucketProbabilities(isHighTierAltar, customRareChance, customUniqueChance, customComboChance, out float pCombo, out float pRare, out float pUnique);

        HashSet<string> usedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int slot = 0; slot < choiceCount; slot++)
        {
            double roll = rng.NextDouble();
            UpgradeRollBucket targetBucket;
            if (roll < pUnique)
            {
                targetBucket = UpgradeRollBucket.Unique;
            }
            else if (roll < pUnique + pRare)
            {
                targetBucket = UpgradeRollBucket.Rare;
            }
            else if (roll < pUnique + pRare + pCombo)
            {
                targetBucket = UpgradeRollBucket.Combo;
            }
            else
            {
                targetBucket = UpgradeRollBucket.Common;
            }

            if (!TryPickFromBucketWithFallback(targetBucket, result, usedKeys, commonCandidates, comboCandidates, rareCandidates, uniqueCandidates))
            {
                break;
            }
        }

        return result;
    }

    private static void CollectEligibleCandidates(
        CardData cardData,
        List<CardUpgradeOptionData> sourceOptions,
        List<UpgradeCandidate> commonBucket,
        List<UpgradeCandidate> comboBucket,
        List<UpgradeCandidate> rareBucket,
        List<UpgradeCandidate> uniqueBucket)
    {
        List<float> distinctRatios = new List<float>();

        for (int i = 0; i < sourceOptions.Count; i++)
        {
            CardUpgradeOptionData opt = sourceOptions[i];
            if (opt == null || !opt.MatchesCardStructural(cardData))
            {
                continue;
            }

            opt.CollectDistinctValidRatios(cardData, distinctRatios);
            if (distinctRatios.Count == 0)
            {
                continue;
            }

            // 동일 upgradeId에서 파생된 고유 수치 후보 수만큼 가중치를 균등 분할하여
            // Efraimidis-Spirakis 순서상 원래 모듈의 1순위 선정 확률을 보존하면서 상이 수치 중복 등장을 상시 허용
            double baseWeight = Math.Max(0.05, opt.weight);
            double splitWeight = baseWeight / distinctRatios.Count;
            // isCombo 옵션은 tier(예: Rare)와 ★ 배지 체계를 유지한 채 추첨 버킷만 Combo로 독립 분리합니다.
            List<UpgradeCandidate> targetBucket;
            if (opt.isCombo)
            {
                targetBucket = comboBucket;
            }
            else
            {
                targetBucket = opt.tier switch
                {
                    CardUpgradeTier.Unique => uniqueBucket,
                    CardUpgradeTier.Rare => rareBucket,
                    _ => commonBucket
                };
            }

            for (int r = 0; r < distinctRatios.Count; r++)
            {
                float ratio = distinctRatios[r];
                string dedupKey = opt.BuildDeduplicationKey(cardData, ratio);
                targetBucket.Add(new UpgradeCandidate(new RolledUpgradeChoice(opt, ratio), dedupKey, splitWeight));
            }
        }
    }

    /// <summary>
    /// YAML/Balance/card_upgrade_rates.yaml 프로필 기준 기본 선택지 수를 반환합니다.
    /// </summary>
    public static int ResolveUpgradeChoiceCount(bool isHighTierAltar)
    {
        if (ModLoader.Instance != null && ModLoader.Instance.CardUpgradeRateTable != null)
        {
            string profileKey = isHighTierAltar
                ? CardUpgradeRateTableData.AltarProfileKey
                : CardUpgradeRateTableData.ForgeProfileKey;
            if (ModLoader.Instance.CardUpgradeRateTable.TryGetProfile(profileKey, out CardUpgradeRateProfileData profile))
            {
                return profile.GetEffectiveChoiceCount(3);
            }
        }

        return 3;
    }

    private static void ResolveSlotBucketProbabilities(
        bool isHighTierAltar,
        float? customRareChance,
        float? customUniqueChance,
        float? customComboChance,
        out float pCombo,
        out float pRare,
        out float pUnique)
    {
        float baseCombo = isHighTierAltar ? DefaultAltarComboChance : DefaultForgeComboChance;
        float baseRare = isHighTierAltar ? DefaultAltarRareChance : DefaultForgeRareChance;
        float baseUnique = isHighTierAltar ? DefaultAltarUniqueChance : DefaultForgeUniqueChance;

        if (ModLoader.Instance != null && ModLoader.Instance.CardUpgradeRateTable != null)
        {
            string profileKey = isHighTierAltar
                ? CardUpgradeRateTableData.AltarProfileKey
                : CardUpgradeRateTableData.ForgeProfileKey;
            if (ModLoader.Instance.CardUpgradeRateTable.TryGetProfile(profileKey, out CardUpgradeRateProfileData profile) &&
                profile.TryResolveProbabilities(out _, out float yamlCombo, out float yamlRare, out float yamlUnique))
            {
                baseCombo = yamlCombo;
                baseRare = yamlRare;
                baseUnique = yamlUnique;
            }
        }

        bool hasCustomLegacyTier = customRareChance.HasValue || customUniqueChance.HasValue;
        pRare = UnityEngine.Mathf.Clamp01(customRareChance ?? baseRare);
        pUnique = UnityEngine.Mathf.Clamp01(customUniqueChance ?? baseUnique);
        pCombo = UnityEngine.Mathf.Clamp01(customComboChance ?? (hasCustomLegacyTier ? 0f : baseCombo));

        float sumUpper = pUnique + pRare + pCombo;
        if (sumUpper > 1f)
        {
            pUnique /= sumUpper;
            pRare /= sumUpper;
            pCombo /= sumUpper;
        }
    }

    private static bool TryPickFromBucketWithFallback(
        UpgradeRollBucket targetBucket,
        List<RolledUpgradeChoice> result,
        HashSet<string> usedKeys,
        List<UpgradeCandidate> commonCandidates,
        List<UpgradeCandidate> comboCandidates,
        List<UpgradeCandidate> rareCandidates,
        List<UpgradeCandidate> uniqueCandidates)
    {
        switch (targetBucket)
        {
            case UpgradeRollBucket.Unique:
                return TryAddFirstUnused(result, usedKeys, uniqueCandidates)
                    || TryAddFirstUnused(result, usedKeys, rareCandidates)
                    || TryAddFirstUnused(result, usedKeys, comboCandidates)
                    || TryAddFirstUnused(result, usedKeys, commonCandidates);

            case UpgradeRollBucket.Rare:
                return TryAddFirstUnused(result, usedKeys, rareCandidates)
                    || TryAddFirstUnused(result, usedKeys, comboCandidates)
                    || TryAddFirstUnused(result, usedKeys, commonCandidates);

            case UpgradeRollBucket.Combo:
                return TryAddFirstUnused(result, usedKeys, comboCandidates)
                    || TryAddFirstUnused(result, usedKeys, rareCandidates)
                    || TryAddFirstUnused(result, usedKeys, commonCandidates);

            default:
                return TryAddFirstUnused(result, usedKeys, commonCandidates)
                    || TryAddFirstUnused(result, usedKeys, comboCandidates)
                    || TryAddFirstUnused(result, usedKeys, rareCandidates)
                    || TryAddFirstUnused(result, usedKeys, uniqueCandidates);
        }
    }

    private static bool TryAddFirstUnused(
        List<RolledUpgradeChoice> target,
        HashSet<string> usedKeys,
        List<UpgradeCandidate> source)
    {
        for (int i = 0; i < source.Count; i++)
        {
            UpgradeCandidate candidate = source[i];
            if (candidate.choice.IsValid && usedKeys.Add(candidate.deduplicationKey))
            {
                target.Add(candidate.choice);
                return true;
            }
        }
        return false;
    }

    private static void OrderByWeightedDeterministic(List<UpgradeCandidate> list, System.Random rng)
    {
        if (list == null || list.Count <= 1) return;

        List<(UpgradeCandidate candidate, double score)> scored = new List<(UpgradeCandidate, double)>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            UpgradeCandidate item = list[i];
            double weight = Math.Max(1e-6, item.weight);
            double u = Math.Max(1e-9, rng.NextDouble());
            double key = Math.Pow(u, 1.0 / weight);
            scored.Add((item, key));
        }

        scored.Sort((a, b) => b.score.CompareTo(a.score));
        for (int i = 0; i < scored.Count; i++)
        {
            list[i] = scored[i].candidate;
        }
    }

    /// <summary>
    /// 프로세스 간에도 동일한 FNV-1a 기반 결정론 시드를 생성합니다 (리롤 솔트 포함).
    /// </summary>
    private static int ComputeDeterministicUpgradeSeed(int stageSeed, string cardName, int runtimeId, int rerollSalt = 0)
    {
        unchecked
        {
            uint hash = 2166136261u;
            hash = (hash ^ (uint)stageSeed) * 16777619u;
            hash = (hash ^ (uint)runtimeId) * 16777619u;
            hash = (hash ^ (uint)(rerollSalt * 7919)) * 16777619u;
            if (!string.IsNullOrEmpty(cardName))
            {
                for (int i = 0; i < cardName.Length; i++)
                {
                    hash = (hash ^ cardName[i]) * 16777619u;
                }
            }
            return (int)hash;
        }
    }
}
