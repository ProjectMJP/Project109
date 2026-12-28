using System;
using System.Collections.Generic;
using GameItem.Types;
using UnityEngine;

public enum CompendiumCardRarityFilter
{
    All = 0,
    Common = 1,
    Uncommon = 2,
    Rare = 3,
    Unique = 4
}

public enum CompendiumCardTypeFilter
{
    All = 0,
    Attack = 1,
    Skill = 2
}

public enum CompendiumCardObtainSourceFilter
{
    All = 0,
    Standard = 1,
    Starter = 2,
    EventOnly = 3
}

public enum CompendiumCardSortCriteria
{
    Rarity = 0,
    Cost = 1,
    Name = 2
}

public enum CompendiumRelicRarityFilter
{
    All = 0,
    Starter = 1,
    Common = 2,
    Rare = 3,
    Legendary = 4,
    Boss = 5,
    Event = 6
}

public enum CompendiumRelicObtainSourceFilter
{
    All = 0,
    Standard = 1,
    Starter = 2,
    BossOnly = 3,
    EventOnly = 4
}

public enum CompendiumRelicSortCriteria
{
    Rarity = 0,
    Name = 1
}

/// <summary>
/// 카드·유물 도감 카탈로그 구축, Lua 도감 카드 수명주기(OnBeforeLuaEnvDispose 연동),
/// 및 공통 필터·정렬 로직을 단일 SSOT로 제공하는 서비스입니다.
/// </summary>
public static class CompendiumCatalogService
{
    /// <summary>
    /// 도감 무기군 필터의 "전체" 선택 값 상수입니다.
    /// 개별 무기군 키는 WeaponClassRegistry의 정규 문자열 키("Sword", "Common", "modId:weaponClass" 등)를 사용합니다.
    /// </summary>
    public const string ClassFilterAll = "All";

    private static readonly List<Card> _cachedCards = new List<Card>();
    private static readonly List<RelicData> _cachedRelics = new List<RelicData>();
    private static bool _relicsBuilt;
    private static int _hookedLuaResetGeneration = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        LuaManager.OnBeforeLuaEnvDispose -= DisposeCachedCards;
        InvalidateCache();
        _hookedLuaResetGeneration = -1;
    }

    public static IReadOnlyList<Card> CachedCards => _cachedCards;

    /// <summary>
    /// TestOnly를 제외한 전체 도감 카드 목록을 지연 구축하여 반환합니다.
    /// </summary>
    public static IReadOnlyList<Card> GetCards()
    {
        EnsureLuaDisposeHooked();

        if (_cachedCards.Count > 0)
        {
            return _cachedCards;
        }

        if (ModLoader.Instance == null || ModLoader.Instance.CardDatabase == null)
        {
            Debug.LogWarning("[CompendiumCatalogService] ModLoader.CardDatabase가 로드되지 않아 카드 도감을 구성할 수 없습니다.");
            return _cachedCards;
        }

        List<CardData> sortedCards = new List<CardData>(ModLoader.Instance.CardDatabase.Count);
        foreach (CardData cardData in ModLoader.Instance.CardDatabase.Values)
        {
            if (cardData != null && cardData.obtainSource != ItemObtainSource.TestOnly)
            {
                sortedCards.Add(cardData);
            }
        }

        sortedCards.Sort(CompareCardDataForCatalog);

        for (int i = 0; i < sortedCards.Count; i++)
        {
            // 도감 전용 임시 카드이므로 owner는 null로 두고 음수 runtimeID를 부여해 덱 카드와 충돌 방지
            Card compendiumCard = ModObjectFactory.CreateCard(sortedCards[i], null, -(i + 1));
            if (compendiumCard != null)
            {
                _cachedCards.Add(compendiumCard);
            }
        }

        return _cachedCards;
    }

    /// <summary>
    /// TestOnly를 제외한 전체 도감 유물 목록을 지연 구축하여 반환합니다.
    /// </summary>
    public static IReadOnlyList<RelicData> GetRelics()
    {
        if (!_relicsBuilt)
        {
            _cachedRelics.Clear();

            if (ModLoader.Instance != null && ModLoader.Instance.RelicDatabase != null)
            {
                foreach (RelicData relicData in ModLoader.Instance.RelicDatabase.Values)
                {
                    if (relicData != null && relicData.obtainSource != ItemObtainSource.TestOnly)
                    {
                        _cachedRelics.Add(relicData);
                    }
                }
            }

            _relicsBuilt = true;
        }

        return _cachedRelics;
    }

    /// <summary>
    /// 도감용 임시 카드의 Lua 리소스를 해제하고 카드 캐시를 비웁니다.
    /// </summary>
    public static void DisposeCachedCards()
    {
        for (int i = 0; i < _cachedCards.Count; i++)
        {
            Card card = _cachedCards[i];
            if (card != null)
            {
                card.Dispose();
            }
        }
        _cachedCards.Clear();
    }

    /// <summary>
    /// 카드 및 유물 도감 캐시를 모두 초기화합니다. (모드 재로드·테스트 정리용)
    /// </summary>
    public static void InvalidateCache()
    {
        DisposeCachedCards();
        _cachedRelics.Clear();
        _relicsBuilt = false;
    }

    private static void EnsureLuaDisposeHooked()
    {
        int currentGeneration = LuaManager.StaticResetGeneration;
        if (_hookedLuaResetGeneration == currentGeneration) return;
        LuaManager.OnBeforeLuaEnvDispose -= DisposeCachedCards;
        LuaManager.OnBeforeLuaEnvDispose += DisposeCachedCards;
        _hookedLuaResetGeneration = currentGeneration;
    }

    #region Dynamic WeaponClass Filter Options

    public static bool IsAllClassFilter(string classFilter)
    {
        return string.IsNullOrWhiteSpace(classFilter) ||
               string.Equals(classFilter.Trim(), ClassFilterAll, StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeClassFilter(string classFilter)
    {
        if (IsAllClassFilter(classFilter))
        {
            return ClassFilterAll;
        }

        string canonical = WeaponClassRegistry.GetCanonicalKey(classFilter);
        return string.IsNullOrEmpty(canonical) ? ClassFilterAll : canonical;
    }

    /// <summary>
    /// 현재 WeaponClassRegistry에 등록된 플레이 가능 무기군(Core -> 유저 모드 순)과
    /// 도감 원본 항목에 등장한 추가 무기군을 합산해 [All, ...PlayableClasses, Common] 순의 동적 필터 목록을 생성합니다.
    /// </summary>
    public static List<string> BuildClassFilterOptions(
        IReadOnlyList<Card> sourceCards = null,
        IReadOnlyList<RelicData> sourceRelics = null)
    {
        var result = new List<string>();
        BuildClassFilterOptionsInto(result, sourceCards, sourceRelics);
        return result;
    }

    public static void BuildClassFilterOptionsInto(
        List<string> outputOptions,
        IReadOnlyList<Card> sourceCards = null,
        IReadOnlyList<RelicData> sourceRelics = null)
    {
        if (outputOptions == null) return;
        outputOptions.Clear();

        outputOptions.Add(ClassFilterAll);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ClassFilterAll,
            WeaponClassRegistry.CommonKey
        };

        List<string> registeredPlayable = WeaponClassRegistry.GetPlayableClassKeys();
        for (int i = 0; i < registeredPlayable.Count; i++)
        {
            string key = registeredPlayable[i];
            if (!string.IsNullOrEmpty(key) && seen.Add(key))
            {
                outputOptions.Add(key);
            }
        }

        List<string> extraItemClasses = null;
        CollectExtraClassesFromCards(sourceCards, seen, ref extraItemClasses);
        CollectExtraClassesFromRelics(sourceRelics, seen, ref extraItemClasses);

        if (extraItemClasses != null && extraItemClasses.Count > 0)
        {
            extraItemClasses.Sort(StringComparer.Ordinal);
            for (int i = 0; i < extraItemClasses.Count; i++)
            {
                outputOptions.Add(extraItemClasses[i]);
            }
        }

        outputOptions.Add(WeaponClassRegistry.CommonKey);
    }

    public static string GetNextClassFilter(string currentFilter, IReadOnlyList<string> options)
    {
        if (options == null || options.Count == 0)
        {
            return ClassFilterAll;
        }

        string normalized = NormalizeClassFilter(currentFilter);
        int currentIndex = -1;
        for (int i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i], normalized, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }

        int nextIndex = (currentIndex + 1) % options.Count;
        return options[nextIndex];
    }

    private static void CollectExtraClassesFromCards(
        IReadOnlyList<Card> sourceCards,
        HashSet<string> seen,
        ref List<string> extraClasses)
    {
        if (sourceCards == null) return;
        for (int i = 0; i < sourceCards.Count; i++)
        {
            CardData data = sourceCards[i]?.cardData;
            if (data == null || data.weaponClasses == null) continue;
            CollectExtraClassesFromList(data.weaponClasses, seen, ref extraClasses);
        }
    }

    private static void CollectExtraClassesFromRelics(
        IReadOnlyList<RelicData> sourceRelics,
        HashSet<string> seen,
        ref List<string> extraClasses)
    {
        if (sourceRelics == null) return;
        for (int i = 0; i < sourceRelics.Count; i++)
        {
            RelicData data = sourceRelics[i];
            if (data == null || data.weaponClasses == null) continue;
            CollectExtraClassesFromList(data.weaponClasses, seen, ref extraClasses);
        }
    }

    private static void CollectExtraClassesFromList(
        IReadOnlyList<string> weaponClasses,
        HashSet<string> seen,
        ref List<string> extraClasses)
    {
        for (int i = 0; i < weaponClasses.Count; i++)
        {
            string canonical = WeaponClassRegistry.GetCanonicalKey(weaponClasses[i]);
            if (string.IsNullOrEmpty(canonical) || WeaponClassRegistry.IsCommon(canonical)) continue;
            if (seen.Add(canonical))
            {
                if (extraClasses == null) extraClasses = new List<string>();
                extraClasses.Add(canonical);
            }
        }
    }

    #endregion

    #region Card Filtering & Sorting

    public static List<Card> FilterAndSortCards(
        IReadOnlyList<Card> sourceCards,
        bool applyCompendiumFilters,
        string classFilter,
        CompendiumCardRarityFilter rarityFilter,
        CompendiumCardTypeFilter typeFilter,
        CompendiumCardObtainSourceFilter obtainSourceFilter,
        CompendiumCardSortCriteria sortCriteria,
        bool isAscending)
    {
        List<Card> result = new List<Card>();
        FilterAndSortCardsInto(
            sourceCards,
            result,
            applyCompendiumFilters,
            classFilter,
            rarityFilter,
            typeFilter,
            obtainSourceFilter,
            sortCriteria,
            isAscending);
        return result;
    }

    public static void FilterAndSortCardsInto(
        IReadOnlyList<Card> sourceCards,
        List<Card> outputCards,
        bool applyCompendiumFilters,
        string classFilter,
        CompendiumCardRarityFilter rarityFilter,
        CompendiumCardTypeFilter typeFilter,
        CompendiumCardObtainSourceFilter obtainSourceFilter,
        CompendiumCardSortCriteria sortCriteria,
        bool isAscending)
    {
        if (outputCards == null) return;
        outputCards.Clear();

        if (sourceCards == null) return;

        for (int i = 0; i < sourceCards.Count; i++)
        {
            Card card = sourceCards[i];
            if (card == null) continue;

            if (applyCompendiumFilters &&
                !MatchesCardFilters(card.cardData, classFilter, rarityFilter, typeFilter, obtainSourceFilter))
            {
                continue;
            }

            outputCards.Add(card);
        }

        outputCards.Sort((left, right) => CompareCards(left, right, sortCriteria, isAscending));
    }

    public static bool MatchesCardFilters(
        CardData cardData,
        string classFilter,
        CompendiumCardRarityFilter rarityFilter,
        CompendiumCardTypeFilter typeFilter,
        CompendiumCardObtainSourceFilter obtainSourceFilter)
    {
        if (cardData == null) return false;

        if (!MatchesWeaponClassFilter(cardData.weaponClasses, classFilter))
        {
            return false;
        }

        switch (rarityFilter)
        {
            case CompendiumCardRarityFilter.Common:
                if (cardData.rarity != CardRarity.Common) return false;
                break;
            case CompendiumCardRarityFilter.Uncommon:
                if (cardData.rarity != CardRarity.Uncommon) return false;
                break;
            case CompendiumCardRarityFilter.Rare:
                if (cardData.rarity != CardRarity.Rare) return false;
                break;
            case CompendiumCardRarityFilter.Unique:
                if (cardData.rarity != CardRarity.Unique) return false;
                break;
        }

        switch (typeFilter)
        {
            case CompendiumCardTypeFilter.Attack:
                if (!string.Equals(cardData.cardType, "Attack", StringComparison.OrdinalIgnoreCase)) return false;
                break;
            case CompendiumCardTypeFilter.Skill:
                if (!string.Equals(cardData.cardType, "Skill", StringComparison.OrdinalIgnoreCase)) return false;
                break;
        }

        switch (obtainSourceFilter)
        {
            case CompendiumCardObtainSourceFilter.Standard:
                if (cardData.obtainSource != ItemObtainSource.Standard) return false;
                break;
            case CompendiumCardObtainSourceFilter.Starter:
                if (cardData.obtainSource != ItemObtainSource.Starter) return false;
                break;
            case CompendiumCardObtainSourceFilter.EventOnly:
                if (cardData.obtainSource != ItemObtainSource.EventOnly) return false;
                break;
        }

        return true;
    }

    public static bool MatchesWeaponClassFilter(IReadOnlyList<string> weaponClasses, string classFilter)
    {
        if (IsAllClassFilter(classFilter))
        {
            return true;
        }

        if (WeaponClassRegistry.IsCommon(classFilter))
        {
            return WeaponClassRegistry.IsCommonOnly(weaponClasses);
        }

        return WeaponClassRegistry.ContainsWeaponClass(weaponClasses, classFilter);
    }

    public static int CompareCards(Card left, Card right, CompendiumCardSortCriteria sortCriteria, bool isAscending)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;

        CardData leftData = left.cardData;
        CardData rightData = right.cardData;

        CardRarity leftRarity = leftData != null ? leftData.rarity : CardRarity.Common;
        CardRarity rightRarity = rightData != null ? rightData.rarity : CardRarity.Common;

        int leftCost = left.currentCost;
        int rightCost = right.currentCost;

        string leftName = leftData != null && !string.IsNullOrEmpty(leftData.LocalizedName) ? leftData.LocalizedName : left.cardName;
        string rightName = rightData != null && !string.IsNullOrEmpty(rightData.LocalizedName) ? rightData.LocalizedName : right.cardName;

        int primaryCompare;
        switch (sortCriteria)
        {
            case CompendiumCardSortCriteria.Cost:
                primaryCompare = leftCost.CompareTo(rightCost);
                break;
            case CompendiumCardSortCriteria.Name:
                primaryCompare = string.Compare(leftName, rightName, StringComparison.Ordinal);
                break;
            default:
                primaryCompare = leftRarity.CompareTo(rightRarity);
                break;
        }

        if (primaryCompare != 0)
        {
            return isAscending ? primaryCompare : -primaryCompare;
        }

        int rarityTie = leftRarity.CompareTo(rightRarity);
        if (rarityTie != 0) return rarityTie;

        int costTie = leftCost.CompareTo(rightCost);
        if (costTie != 0) return costTie;

        int nameTie = string.Compare(leftName, rightName, StringComparison.Ordinal);
        if (nameTie != 0) return nameTie;

        int idTie = string.Compare(left.cardName, right.cardName, StringComparison.Ordinal);
        if (idTie != 0) return idTie;

        return left.runtimeID.CompareTo(right.runtimeID);
    }

    #endregion

    #region Relic Filtering & Sorting

    public static List<RelicData> FilterAndSortRelics(
        IEnumerable<RelicData> sourceRelics,
        CompendiumRelicRarityFilter rarityFilter,
        CompendiumRelicObtainSourceFilter obtainSourceFilter,
        CompendiumRelicSortCriteria sortCriteria,
        bool isAscending,
        string classFilter = ClassFilterAll)
    {
        List<RelicData> result = new List<RelicData>();
        FilterAndSortRelicsInto(sourceRelics, result, rarityFilter, obtainSourceFilter, sortCriteria, isAscending, classFilter);
        return result;
    }

    public static void FilterAndSortRelicsInto(
        IEnumerable<RelicData> sourceRelics,
        List<RelicData> outputRelics,
        CompendiumRelicRarityFilter rarityFilter,
        CompendiumRelicObtainSourceFilter obtainSourceFilter,
        CompendiumRelicSortCriteria sortCriteria,
        bool isAscending,
        string classFilter = ClassFilterAll)
    {
        if (outputRelics == null) return;
        outputRelics.Clear();

        if (sourceRelics == null) return;

        foreach (RelicData relic in sourceRelics)
        {
            if (MatchesRelicFilters(relic, rarityFilter, obtainSourceFilter, classFilter))
            {
                outputRelics.Add(relic);
            }
        }

        outputRelics.Sort((left, right) => CompareRelics(left, right, sortCriteria, isAscending));
    }

    public static bool MatchesRelicFilters(
        RelicData relicData,
        CompendiumRelicRarityFilter rarityFilter,
        CompendiumRelicObtainSourceFilter obtainSourceFilter,
        string classFilter = ClassFilterAll)
    {
        if (relicData == null) return false;
        if (relicData.obtainSource == ItemObtainSource.TestOnly) return false;

        if (!MatchesWeaponClassFilter(relicData.weaponClasses, classFilter))
        {
            return false;
        }

        switch (rarityFilter)
        {
            case CompendiumRelicRarityFilter.Starter:
                if (relicData.rarity != RelicRarity.Starter) return false;
                break;
            case CompendiumRelicRarityFilter.Common:
                if (relicData.rarity != RelicRarity.Common) return false;
                break;
            case CompendiumRelicRarityFilter.Rare:
                if (relicData.rarity != RelicRarity.Rare) return false;
                break;
            case CompendiumRelicRarityFilter.Legendary:
                if (relicData.rarity != RelicRarity.Legendary) return false;
                break;
            case CompendiumRelicRarityFilter.Boss:
                if (relicData.rarity != RelicRarity.Boss) return false;
                break;
            case CompendiumRelicRarityFilter.Event:
                if (relicData.rarity != RelicRarity.Event) return false;
                break;
        }

        switch (obtainSourceFilter)
        {
            case CompendiumRelicObtainSourceFilter.Standard:
                if (relicData.obtainSource != ItemObtainSource.Standard) return false;
                break;
            case CompendiumRelicObtainSourceFilter.Starter:
                if (relicData.obtainSource != ItemObtainSource.Starter) return false;
                break;
            case CompendiumRelicObtainSourceFilter.BossOnly:
                if (relicData.obtainSource != ItemObtainSource.BossOnly) return false;
                break;
            case CompendiumRelicObtainSourceFilter.EventOnly:
                if (relicData.obtainSource != ItemObtainSource.EventOnly) return false;
                break;
        }

        return true;
    }

    public static int CompareRelics(RelicData left, RelicData right, CompendiumRelicSortCriteria sortCriteria, bool isAscending)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;

        string leftName = !string.IsNullOrEmpty(left.LocalizedName) ? left.LocalizedName : left.relicName;
        string rightName = !string.IsNullOrEmpty(right.LocalizedName) ? right.LocalizedName : right.relicName;

        int primaryCompare;
        if (sortCriteria == CompendiumRelicSortCriteria.Name)
        {
            primaryCompare = string.Compare(leftName, rightName, StringComparison.Ordinal);
        }
        else
        {
            primaryCompare = left.rarity.CompareTo(right.rarity);
        }

        if (primaryCompare != 0)
        {
            return isAscending ? primaryCompare : -primaryCompare;
        }

        int rarityTie = left.rarity.CompareTo(right.rarity);
        if (rarityTie != 0) return rarityTie;

        int nameTie = string.Compare(leftName, rightName, StringComparison.Ordinal);
        if (nameTie != 0) return nameTie;

        return string.Compare(left.relicName, right.relicName, StringComparison.Ordinal);
    }

    #endregion

    #region Display Labels

    public static string GetClassFilterLabel(string classFilter)
    {
        if (IsAllClassFilter(classFilter))
        {
            return LocalizationManager.GetOrDefault("compendium.classFilter.all", "무기군: 전체");
        }

        string displayName = WeaponClassRegistry.GetDisplayName(classFilter);
        return $"무기군: {displayName}";
    }

    public static string GetCardRarityFilterLabel(CompendiumCardRarityFilter filter)
    {
        switch (filter)
        {
            case CompendiumCardRarityFilter.Common: return "등급: Common";
            case CompendiumCardRarityFilter.Uncommon: return "등급: Uncommon";
            case CompendiumCardRarityFilter.Rare: return "등급: Rare";
            case CompendiumCardRarityFilter.Unique: return "등급: Unique";
            default: return "등급: 전체";
        }
    }

    public static string GetCardTypeFilterLabel(CompendiumCardTypeFilter filter)
    {
        switch (filter)
        {
            case CompendiumCardTypeFilter.Attack: return "타입: 공격(Attack)";
            case CompendiumCardTypeFilter.Skill: return "타입: 스킬(Skill)";
            default: return "타입: 전체";
        }
    }

    public static string GetCardObtainSourceFilterLabel(CompendiumCardObtainSourceFilter filter)
    {
        switch (filter)
        {
            case CompendiumCardObtainSourceFilter.Standard: return "획득처: 일반(Standard)";
            case CompendiumCardObtainSourceFilter.Starter: return "획득처: 기본(Starter)";
            case CompendiumCardObtainSourceFilter.EventOnly: return "획득처: 이벤트(EventOnly)";
            default: return "획득처: 전체";
        }
    }

    public static string GetCardSortCriteriaLabel(CompendiumCardSortCriteria criteria)
    {
        switch (criteria)
        {
            case CompendiumCardSortCriteria.Cost: return "정렬: 코스트순";
            case CompendiumCardSortCriteria.Name: return "정렬: 이름순";
            default: return "정렬: 등급순";
        }
    }

    public static string GetRelicRarityFilterLabel(CompendiumRelicRarityFilter filter)
    {
        switch (filter)
        {
            case CompendiumRelicRarityFilter.Starter: return "등급: Starter";
            case CompendiumRelicRarityFilter.Common: return "등급: Common";
            case CompendiumRelicRarityFilter.Rare: return "등급: Rare";
            case CompendiumRelicRarityFilter.Legendary: return "등급: Legendary";
            case CompendiumRelicRarityFilter.Boss: return "등급: Boss";
            case CompendiumRelicRarityFilter.Event: return "등급: Event";
            default: return "등급: 전체";
        }
    }

    public static string GetRelicObtainSourceFilterLabel(CompendiumRelicObtainSourceFilter filter)
    {
        switch (filter)
        {
            case CompendiumRelicObtainSourceFilter.Standard: return "획득처: 일반(Standard)";
            case CompendiumRelicObtainSourceFilter.Starter: return "획득처: 시작(Starter)";
            case CompendiumRelicObtainSourceFilter.BossOnly: return "획득처: 보스(BossOnly)";
            case CompendiumRelicObtainSourceFilter.EventOnly: return "획득처: 이벤트(EventOnly)";
            default: return "획득처: 전체";
        }
    }

    public static string GetRelicSortCriteriaLabel(CompendiumRelicSortCriteria criteria)
    {
        return criteria == CompendiumRelicSortCriteria.Name ? "정렬: 이름순" : "정렬: 등급순";
    }

    #endregion

    private static int CompareCardDataForCatalog(CardData left, CardData right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;

        int rarityCompare = left.rarity.CompareTo(right.rarity);
        if (rarityCompare != 0) return rarityCompare;

        int costCompare = left.stamina.CompareTo(right.stamina);
        if (costCompare != 0) return costCompare;

        int nameCompare = string.Compare(left.LocalizedName, right.LocalizedName, StringComparison.Ordinal);
        if (nameCompare != 0) return nameCompare;

        return string.Compare(left.cardName, right.cardName, StringComparison.Ordinal);
    }
}
