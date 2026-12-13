using System;
using System.Collections.Generic;
using System.Linq;
using CardTypes;
using GameItem.Types;
using XLua;
using EventStructs;

public class Card : IDescribable, ILuaOwnedResource
{
    // 임시 복제 카드 인스턴스들의 고유 ID 충돌 방지를 위한 전역 시퀀스 카운터 (음수 영역)
    private static int nextTemporaryRuntimeID = -1;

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
    /// 카드 기본 스태미나에 1회 분기 강화(appliedUpgradeId) 코스트 보정을 합산한 기준 비용을 반환합니다.
    /// </summary>
    public int GetEffectiveCost()
    {
        if (cardData == null) return 0;

        int cost = cardData.stamina;
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null)
        {
            cost += upgrade.costDelta;
        }

        float costMod = GetEffectiveValue("cost");
        int baseCost = UnityEngine.Mathf.Max(0, cost + (int)costMod);

        // 광전사의 해방(BerserkerUnleash): 광분 1 이상 보유 시 광분 미소모 카드 코스트 -20 (최소 10, 원가 0이면 0 유지)
        if (owner != null && owner.isBerserkerUnleashed && !ConsumesFrenzy && owner.GetEffectStack("Frenzy") >= 1 && baseCost > 0)
        {
            int minCost = Math.Min(10, baseCost);
            return UnityEngine.Mathf.Max(minCost, baseCost - 20);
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
    private CardUpgradeOptionData _cachedAppliedUpgrade;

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

    /// <summary>1회 분기 강화 여부가 반영된 카드 표시 이름을 반환합니다 (일반: '카드명+', 희귀/특수: '★카드명+').</summary>
    public string GetDisplayName()
    {
        string baseName = cardData != null ? cardData.LocalizedName : string.Empty;
        if (!IsUpgraded) return baseName;

        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.IsRareOrSpecial)
        {
            return "\u2605" + baseName + "+";
        }

        return baseName + "+";
    }

    /// <summary>강화 분기의 AoE 오버라이드가 있으면 우선 반환하고, 없으면 기본 additionalEffectAreaList를 반환합니다.</summary>
    public IReadOnlyList<EffectArea> GetEffectiveEffectAreaList()
    {
        CardUpgradeOptionData upgrade = AppliedUpgradeOption;
        if (upgrade != null && upgrade.overrideEffectAreaList != null && upgrade.overrideEffectAreaList.Count > 0)
        {
            return upgrade.overrideEffectAreaList;
        }
        return cardData != null ? cardData.additionalEffectAreaList : null;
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
        int id = newRuntimeID ?? System.Threading.Interlocked.Decrement(ref nextTemporaryRuntimeID);
        Character resolvedOwner = newOwner != null ? newOwner : this.owner;
        Card clonedCard = ModObjectFactory.CreateCard(cardData, resolvedOwner, id, fallbackToPrototypeWithoutLuaManager: true, bindCharacterEvents: true);

        // 2. 개별 1회 분기 강화 상태 값 복사 (공유 참조 완전 차단)
        clonedCard.RestoreUpgradeState(this.appliedUpgradeId, _cachedAppliedUpgrade != null
            ? new Dictionary<string, CardUpgradeOptionData> { { _cachedAppliedUpgrade.upgradeId, _cachedAppliedUpgrade } }
            : null);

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
    /// 카드 인스턴스의 기본 수치(baseValues)에 1회 분기 강화(appliedUpgradeId) 보정을 반영한 최종 수치를 계산합니다.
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
            val = upgrade.ComputeEffectiveValue(cardData, valueKey, val);
        }

        return val;
    }

    /// <summary>
    /// YAML description 템플릿을 Lua에 넘겨 토큰 치환을 위임하고, 공용 강화 추가 효과(드로우/방어도/스태미나/태그)를 자동 병기합니다.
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
            List<string> appended = null;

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
                        appended ??= new List<string>();
                        appended.Add(tagKeyword);
                    }
                }
            }

            if (upgrade.extraShield > 0)
            {
                appended ??= new List<string>();
                appended.Add($"방어도 +{upgrade.extraShield}");
            }
            if (upgrade.extraStamina > 0)
            {
                appended ??= new List<string>();
                appended.Add($"스태미나 +{upgrade.extraStamina}");
            }
            if (upgrade.extraDraw > 0)
            {
                appended ??= new List<string>();
                appended.Add($"카드 {upgrade.extraDraw}장 드로우");
            }

            if (appended != null && appended.Count > 0)
            {
                resolved = string.IsNullOrEmpty(resolved)
                    ? string.Join(", ", appended)
                    : $"{resolved}\n<color=#8BE9FD>+{string.Join(" · ", appended)}</color>";
            }
        }

        return resolved;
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
    /// 이 카드 인스턴스에 1회 분기 강화(appliedUpgradeId)를 영구 적용합니다.
    /// 이미 강화된 카드(IsUpgraded == true)이거나 강화 불가 카드(저주/방해)면 false를 반환합니다.
    /// </summary>
    public bool ApplyBranchUpgrade(string upgradeId, IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null)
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
        _cachedAppliedUpgrade = option;
        _customCost = null;

        ApplyUpgradeTagModifications(option);
        return true;
    }

    /// <summary>
    /// 세이브 파일 또는 Clone()으로부터 개별 카드 인스턴스의 1회 분기 강화 상태를 복원합니다.
    /// </summary>
    public void RestoreUpgradeState(string savedUpgradeId, IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null)
    {
        appliedUpgradeId = string.Empty;
        _cachedAppliedUpgrade = null;
        _customCost = null;

        if (string.IsNullOrEmpty(savedUpgradeId))
        {
            return;
        }

        CardUpgradeOptionData option = ResolveUpgradeOption(cardData, savedUpgradeId, genericPoolOverride);
        if (option != null)
        {
            appliedUpgradeId = option.upgradeId;
            _cachedAppliedUpgrade = option;
            ApplyUpgradeTagModifications(option);
        }
        else
        {
            appliedUpgradeId = savedUpgradeId;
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

    /// <summary>
    /// stageSeed 기반으로 이 카드 인스턴스에 대한 1회 분기 강화 3택 후보를 결정론적으로 추첨합니다.
    /// 슬롯 1~2는 일반 공용 강화 풀에서 매칭 추첨하며, 슬롯 3은 rareSlotChance(기본 40%, 제단 확정 시 100%) 확률로
    /// 카드별 특수 분기(최우선) 또는 희귀 공용 풀에서 추첨하고 미당첨 시 일반 공용 3번째 옵션으로 채웁니다.
    /// </summary>
    public static List<CardUpgradeOptionData> RollBranchUpgradeChoices(
        Card card,
        int stageSeed,
        bool guaranteeSpecialSlot = false,
        int choiceCount = 3,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float rareSlotChance = 0.4f)
    {
        List<CardUpgradeOptionData> result = new List<CardUpgradeOptionData>();
        if (card == null || card.cardData == null || !card.CanUpgrade || choiceCount <= 0)
        {
            return result;
        }

        IReadOnlyDictionary<string, CardUpgradeOptionData> pool = genericPoolOverride;
        if (pool == null && ModLoader.Instance != null)
        {
            pool = ModLoader.Instance.CardUpgradeDatabase;
        }

        List<CardUpgradeOptionData> commonCandidates = new List<CardUpgradeOptionData>();
        List<CardUpgradeOptionData> rareCandidates = new List<CardUpgradeOptionData>();
        List<CardUpgradeOptionData> specialCandidates = new List<CardUpgradeOptionData>();

        if (pool != null)
        {
            foreach (CardUpgradeOptionData opt in pool.Values)
            {
                if (opt == null || string.IsNullOrEmpty(opt.upgradeId)) continue;
                if (!opt.MatchesCard(card.cardData)) continue;

                if (opt.tier == CardUpgradeTier.Rare)
                {
                    rareCandidates.Add(opt);
                }
                else if (opt.tier == CardUpgradeTier.Common)
                {
                    commonCandidates.Add(opt);
                }
            }
        }

        if (card.cardData.specialUpgrades != null)
        {
            for (int i = 0; i < card.cardData.specialUpgrades.Count; i++)
            {
                CardUpgradeOptionData spec = card.cardData.specialUpgrades[i];
                if (spec != null && !string.IsNullOrEmpty(spec.upgradeId))
                {
                    specialCandidates.Add(spec);
                }
            }
        }

        // 결정론 보장을 위해 항상 upgradeId 사전순 정렬 후 시드 기반 셔플
        commonCandidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.upgradeId, b.upgradeId));
        rareCandidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.upgradeId, b.upgradeId));
        specialCandidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.upgradeId, b.upgradeId));

        int deterministicSeed = ComputeDeterministicUpgradeSeed(stageSeed, card.cardName, card.runtimeID);
        System.Random rng = new System.Random(deterministicSeed);

        ShuffleDeterministic(commonCandidates, rng);
        ShuffleDeterministic(rareCandidates, rng);
        ShuffleDeterministic(specialCandidates, rng);

        HashSet<string> usedIds = new HashSet<string>(StringComparer.Ordinal);
        int commonSlotTarget = Math.Max(0, choiceCount - 1);

        // 슬롯 1 ~ (choiceCount - 1): 일반 공용 강화 풀
        for (int i = 0; i < commonCandidates.Count && result.Count < commonSlotTarget; i++)
        {
            CardUpgradeOptionData opt = commonCandidates[i];
            if (usedIds.Add(opt.upgradeId))
            {
                result.Add(opt);
            }
        }

        // 슬롯 3 (마지막 슬롯): 희귀/특수 분기 (제단 확정 또는 40% 확률) vs 일반 공용 3번째 옵션
        bool shouldUseRareOrSpecial = guaranteeSpecialSlot || (rng.NextDouble() < rareSlotChance);
        if (shouldUseRareOrSpecial)
        {
            TryAddFirstUnused(result, usedIds, specialCandidates);
            if (result.Count < choiceCount)
            {
                TryAddFirstUnused(result, usedIds, rareCandidates);
            }
        }
        else
        {
            TryAddFirstUnused(result, usedIds, commonCandidates);
        }

        // 부족분 폴백: 목표 choiceCount를 채울 수 있으면 남은 풀(Common → Special → Rare)에서 보충
        if (result.Count < choiceCount)
        {
            FillRemainingUnused(result, usedIds, commonCandidates, choiceCount);
        }
        if (result.Count < choiceCount)
        {
            FillRemainingUnused(result, usedIds, specialCandidates, choiceCount);
        }
        if (result.Count < choiceCount)
        {
            FillRemainingUnused(result, usedIds, rareCandidates, choiceCount);
        }

        return result;
    }

    private static void TryAddFirstUnused(
        List<CardUpgradeOptionData> target,
        HashSet<string> usedIds,
        List<CardUpgradeOptionData> source)
    {
        for (int i = 0; i < source.Count; i++)
        {
            CardUpgradeOptionData opt = source[i];
            if (opt != null && usedIds.Add(opt.upgradeId))
            {
                target.Add(opt);
                return;
            }
        }
    }

    private static void FillRemainingUnused(
        List<CardUpgradeOptionData> target,
        HashSet<string> usedIds,
        List<CardUpgradeOptionData> source,
        int limit)
    {
        for (int i = 0; i < source.Count && target.Count < limit; i++)
        {
            CardUpgradeOptionData opt = source[i];
            if (opt != null && usedIds.Add(opt.upgradeId))
            {
                target.Add(opt);
            }
        }
    }

    private static void ShuffleDeterministic<T>(List<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    /// <summary>
    /// 프로세스 간에도 동일한 FNV-1a 기반 결정론 시드를 생성합니다.
    /// </summary>
    private static int ComputeDeterministicUpgradeSeed(int stageSeed, string cardName, int runtimeId)
    {
        unchecked
        {
            uint hash = 2166136261u;
            hash = (hash ^ (uint)stageSeed) * 16777619u;
            hash = (hash ^ (uint)runtimeId) * 16777619u;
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
