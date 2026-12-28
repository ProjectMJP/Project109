using UnityEngine;
using System.Collections.Generic;
using GameItem.Types;

public class GameItemRewardManager : MonoBehaviour
{
    public static GameItemRewardManager instance { get; private set; }

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(this.gameObject);
            }
        }
        else if (instance != this)
        {
            Destroy(this.gameObject);
        }
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
        }
    }

    private const int RewardStreamSalt = 17;

    /// <summary>현재 보상 추첨 RNG에 바인딩된 런 시드입니다.</summary>
    public int CurrentRewardSeed { get; private set; }

    /// <summary>
    /// 현재 런에서 누적 수행된 상위 보상 추첨 시퀀스 카운터입니다.
    /// 중간 세이브·로드 시 복원하여 이전 층 보상 시퀀스가 반복되지 않도록 연속성을 보장합니다.
    /// </summary>
    public int RewardRollCount { get; private set; }

    /// <summary>
    /// 현재 런 시드와 누적 추첨 시퀀스 카운터를 바인딩합니다.
    /// </summary>
    public void SetRunSeed(int runSeed, int rewardRollCount = 0)
    {
        int effectiveSeed = runSeed != 0 ? runSeed : ExploreMapManager.GenerateNonZeroRunSeed();
        CurrentRewardSeed = effectiveSeed;
        RewardRollCount = Mathf.Max(0, rewardRollCount);
    }

    private System.Random ResolveRng(System.Random rngOverride)
    {
        if (rngOverride != null) return rngOverride;
        if (CurrentRewardSeed == 0)
        {
            SetRunSeed(ExploreMapManager.GenerateNonZeroRunSeed());
        }

        int rollIndex = ++RewardRollCount;
        int subSeed = ExploreMapManager.DeriveSubSeed(CurrentRewardSeed, unchecked(RewardStreamSalt + rollIndex));
        return new System.Random(subSeed);
    }

    /// <summary>
    /// 보상 골드·수치 범위 추첨을 위해 런 시드 파생 스트림에서 [minInclusive, maxExclusive) 범위의 정수를 반환합니다.
    /// </summary>
    public int NextRewardRange(int minInclusive, int maxExclusive, System.Random rngOverride = null)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        System.Random rng = ResolveRng(rngOverride);
        return rng.Next(minInclusive, maxExclusive);
    }

    // 초기화 시점 외부 주입 정적 데이터베이스 참조
    private IReadOnlyDictionary<string, CardData> _cardDatabase;
    private IReadOnlyDictionary<string, RelicData> _relicDatabase;
    private IReadOnlyDictionary<string, DropTableData> _dropTableDatabase;

    // Dictionary 비결정적 순회 순서를 제거하기 위해 ID 오름차순(Ordinal)으로 정렬 캐싱한 마스터 목록
    private readonly List<CardData> _sortedCardList = new List<CardData>();
    private readonly List<RelicData> _sortedRelicList = new List<RelicData>();

    /// <summary>
    /// 외부 오케스트레이터로부터 데이터베이스가 주입되었는지 여부입니다.
    /// </summary>
    public bool IsDatabasesInitialized => _cardDatabase != null && _relicDatabase != null;

    // Cards
    private List<CardData> commonCardList = new List<CardData>();
    private List<CardData> uncommonCardList = new List<CardData>();
    private List<CardData> rareCardList = new List<CardData>();
    private List<CardData> uniqueCardList = new List<CardData>();

    // Relics
    private List<RelicData> commonRelicList = new List<RelicData>();
    private List<RelicData> rareRelicList = new List<RelicData>();
    private List<RelicData> legendaryRelicList = new List<RelicData>();
    private List<RelicData> bossRelicList = new List<RelicData>();

    // 드롭 테이블 필터링 시 힙 할당 제거용 재사용 버퍼 및 소유 유물 조회 캐시
    private readonly List<CardData> _filteredCommonCards = new List<CardData>();
    private readonly List<CardData> _filteredUncommonCards = new List<CardData>();
    private readonly List<CardData> _filteredRareCards = new List<CardData>();
    private readonly List<CardData> _filteredUniqueCards = new List<CardData>();

    private readonly List<RelicData> _filteredCommonRelics = new List<RelicData>();
    private readonly List<RelicData> _filteredRareRelics = new List<RelicData>();
    private readonly List<RelicData> _filteredLegendaryRelics = new List<RelicData>();
    private readonly List<RelicData> _filteredBossRelics = new List<RelicData>();

    private readonly HashSet<string> _ownedRelicNameSet = new HashSet<string>();

    /// <summary>
    /// 일반 드롭 및 상점 가중치 추첨 풀에 등장 가능한 카드인지 판별합니다.
    /// Starter/EventOnly/BossOnly/TestOnly 카드를 제외하고 Standard 카드만 허용합니다.
    /// </summary>
    public static bool IsCardObtainableInRandomPool(CardData card)
    {
        return card != null && card.obtainSource == ItemObtainSource.Standard;
    }

    /// <summary>
    /// 일반 드롭 및 상점 가중치 추첨 풀에 등장 가능한 유물인지 판별합니다.
    /// Standard(Common/Rare/Legendary) 유물과 Boss 등급의 BossOnly 유물만 허용하고 Starter/Event/EventOnly/TestOnly 유물을 제외합니다.
    /// </summary>
    public static bool IsRelicObtainableInRandomPool(RelicData relic)
    {
        if (relic == null) return false;

        if (relic.obtainSource == ItemObtainSource.Standard)
        {
            return relic.rarity == RelicRarity.Common ||
                   relic.rarity == RelicRarity.Rare ||
                   relic.rarity == RelicRarity.Legendary;
        }

        return relic.obtainSource == ItemObtainSource.BossOnly && relic.rarity == RelicRarity.Boss;
    }

    /// <summary>
    /// 카드·유물·드롭테이블 정적 데이터베이스 참조를 외부에서 주입하고 등급별 추첨 풀을 동기화합니다.
    /// </summary>
    public void InitializeDatabases(
        IReadOnlyDictionary<string, CardData> cardDatabase,
        IReadOnlyDictionary<string, RelicData> relicDatabase,
        IReadOnlyDictionary<string, DropTableData> dropTableDatabase = null)
    {
        _cardDatabase = cardDatabase;
        _relicDatabase = relicDatabase;
        _dropTableDatabase = dropTableDatabase;
        UpdateItemList();
    }

    public void UpdateItemList()
    {
        // 이전 목록 비우기 (누적 증식 방지)
        commonCardList.Clear();
        uncommonCardList.Clear();
        rareCardList.Clear();
        uniqueCardList.Clear();

        commonRelicList.Clear();
        rareRelicList.Clear();
        legendaryRelicList.Clear();
        bossRelicList.Clear();

        _sortedCardList.Clear();
        _sortedRelicList.Clear();

        if (_cardDatabase != null)
        {
            foreach (CardData data in _cardDatabase.Values)
            {
                if (data != null)
                {
                    _sortedCardList.Add(data);
                }
            }
            _sortedCardList.Sort((a, b) => string.Compare(
                a != null ? a.cardName : string.Empty,
                b != null ? b.cardName : string.Empty,
                System.StringComparison.Ordinal));

            for (int i = 0; i < _sortedCardList.Count; i++)
            {
                CardData data = _sortedCardList[i];
                if (!IsCardObtainableInRandomPool(data))
                {
                    continue; // 업그레이드 카드 및 일반 풀 제외 획득처 카드 배제
                }

                switch (data.rarity)
                {
                    case CardRarity.Common:
                        commonCardList.Add(data);
                        break;
                    case CardRarity.Uncommon:
                        uncommonCardList.Add(data);
                        break;
                    case CardRarity.Rare:
                        rareCardList.Add(data);
                        break;
                    case CardRarity.Unique:
                        uniqueCardList.Add(data);
                        break;
                }
            }
        }

        if (_relicDatabase != null)
        {
            foreach (RelicData data in _relicDatabase.Values)
            {
                if (data != null)
                {
                    _sortedRelicList.Add(data);
                }
            }
            _sortedRelicList.Sort((a, b) => string.Compare(
                a != null ? a.relicName : string.Empty,
                b != null ? b.relicName : string.Empty,
                System.StringComparison.Ordinal));

            for (int i = 0; i < _sortedRelicList.Count; i++)
            {
                RelicData data = _sortedRelicList[i];
                if (!IsRelicObtainableInRandomPool(data))
                {
                    continue; // Starter/EventOnly/TestOnly 등 일반 풀 제외 획득처 유물 배제
                }

                switch (data.rarity)
                {
                    case GameItem.Types.RelicRarity.Common:
                        commonRelicList.Add(data);
                        break;
                    case GameItem.Types.RelicRarity.Rare:
                        rareRelicList.Add(data);
                        break;
                    case GameItem.Types.RelicRarity.Legendary:
                        legendaryRelicList.Add(data);
                        break;
                    case GameItem.Types.RelicRarity.Boss:
                        bossRelicList.Add(data);
                        break;
                }
            }
        }
    }

    public CardData GetRandomCardDataByDropTable(
        string dropTableID,
        string weaponClassOverride = null,
        System.Random rngOverride = null)
    {
        System.Random rng = ResolveRng(rngOverride);
        if (TryResolveDropTableAndSpecific(dropTableID, _cardDatabase, rng, out DropTableData dropTable, out CardData specificCard))
        {
            return specificCard;
        }

        string activeWeaponClass = ResolveActiveWeaponClass(weaponClassOverride);

        _filteredCommonCards.Clear();
        _filteredUncommonCards.Clear();
        _filteredRareCards.Clear();
        _filteredUniqueCards.Clear();

        for (int i = 0; i < _sortedCardList.Count; i++)
        {
            CardData card = _sortedCardList[i];
            if (!IsCardObtainableInRandomPool(card)) continue;
            if (!PassesWeaponAndDropTableFilter(card.cardName, card.weaponClasses, dropTable, activeWeaponClass)) continue;

            // 카드 타입 필터
            if (dropTable != null && dropTable.allowedCardTypes != null && dropTable.allowedCardTypes.Count > 0)
            {
                if (string.IsNullOrEmpty(card.cardType) || !dropTable.allowedCardTypes.Contains(card.cardType))
                {
                    continue;
                }
            }

            switch (card.rarity)
            {
                case CardRarity.Common:
                    _filteredCommonCards.Add(card);
                    break;
                case CardRarity.Uncommon:
                    _filteredUncommonCards.Add(card);
                    break;
                case CardRarity.Rare:
                    _filteredRareCards.Add(card);
                    break;
                case CardRarity.Unique:
                    _filteredUniqueCards.Add(card);
                    break;
            }
        }

        int commonRate = dropTable != null ? dropTable.commonWeight : 60;
        int uncommonRate = dropTable != null ? dropTable.uncommonWeight : 40;
        int rareRate = dropTable != null ? dropTable.rareWeight : 0;
        int uniqueRate = dropTable != null ? dropTable.uniqueWeight : 0;

        bool allowUnfilteredFallback = dropTable == null && string.IsNullOrEmpty(activeWeaponClass);
        return PickWeightedByRarity(
            commonRate, uncommonRate, rareRate, uniqueRate,
            _filteredCommonCards, _filteredUncommonCards, _filteredRareCards, _filteredUniqueCards,
            commonCardList, uncommonCardList, rareCardList, uniqueCardList,
            rng,
            allowUnfilteredFallback);
    }

    public RelicData GetRandomRelicDataByDropTable(
        string dropTableID,
        string weaponClassOverride = null,
        System.Random rngOverride = null)
    {
        RefreshOwnedRelicCache();
        System.Random rng = ResolveRng(rngOverride);

        if (TryResolveDropTableAndSpecific(dropTableID, _relicDatabase, rng, out DropTableData dropTable, out RelicData specificRelic, _ownedRelicNameSet))
        {
            return specificRelic;
        }

        string activeWeaponClass = ResolveActiveWeaponClass(weaponClassOverride);

        _filteredCommonRelics.Clear();
        _filteredRareRelics.Clear();
        _filteredLegendaryRelics.Clear();
        _filteredBossRelics.Clear();

        for (int i = 0; i < _sortedRelicList.Count; i++)
        {
            RelicData relic = _sortedRelicList[i];
            if (!IsRelicObtainableInRandomPool(relic)) continue;
            if (_ownedRelicNameSet.Contains(relic.relicName)) continue;
            if (!PassesWeaponAndDropTableFilter(relic.relicName, relic.weaponClasses, dropTable, activeWeaponClass)) continue;

            switch (relic.rarity)
            {
                case RelicRarity.Common:
                    _filteredCommonRelics.Add(relic);
                    break;
                case RelicRarity.Rare:
                    _filteredRareRelics.Add(relic);
                    break;
                case RelicRarity.Legendary:
                    _filteredLegendaryRelics.Add(relic);
                    break;
                case RelicRarity.Boss:
                    _filteredBossRelics.Add(relic);
                    break;
            }
        }

        int commonRate = dropTable != null ? dropTable.commonWeight : 70;
        int rareRate = dropTable != null ? dropTable.rareWeight : 30;
        int legendaryRate = dropTable != null ? (dropTable.legendaryWeight > 0 ? dropTable.legendaryWeight : dropTable.uniqueWeight) : 0;
        int bossRate = dropTable != null ? (dropTable.bossWeight > 0 ? dropTable.bossWeight : dropTable.uncommonWeight) : 0;

        bool allowUnfilteredFallback = dropTable == null && string.IsNullOrEmpty(activeWeaponClass) && _ownedRelicNameSet.Count == 0;
        return PickWeightedByRarity(
            commonRate, rareRate, legendaryRate, bossRate,
            _filteredCommonRelics, _filteredRareRelics, _filteredLegendaryRelics, _filteredBossRelics,
            commonRelicList, rareRelicList, legendaryRelicList, bossRelicList,
            rng,
            allowUnfilteredFallback);
    }

    private void RefreshOwnedRelicCache()
    {
        _ownedRelicNameSet.Clear();
        if (GameSceneManager.instance == null || GameSceneManager.instance.player == null || GameSceneManager.instance.player.relicManager == null)
        {
            return;
        }

        var ownedRelics = GameSceneManager.instance.player.relicManager.GetRelics();
        for (int i = 0; i < ownedRelics.Count; i++)
        {
            var owned = ownedRelics[i];
            if (owned != null && owned.Data != null && !string.IsNullOrEmpty(owned.Data.relicName))
            {
                _ownedRelicNameSet.Add(owned.Data.relicName);
            }
        }
    }

    private bool TryResolveDropTableAndSpecific<T>(
        string dropTableID,
        IReadOnlyDictionary<string, T> database,
        System.Random rng,
        out DropTableData dropTable,
        out T specificItem,
        HashSet<string> excludedItemNames = null) where T : class
    {
        dropTable = null;
        specificItem = null;

        if (_dropTableDatabase != null && !string.IsNullOrEmpty(dropTableID))
        {
            _dropTableDatabase.TryGetValue(dropTableID, out dropTable);
        }

        if (dropTable != null && dropTable.specificItemIDs != null && dropTable.specificItemIDs.Count > 0 && database != null)
        {
            List<T> validCandidates = new List<T>();
            for (int i = 0; i < dropTable.specificItemIDs.Count; i++)
            {
                string candidateId = dropTable.specificItemIDs[i];
                if (string.IsNullOrEmpty(candidateId)) continue;
                if (excludedItemNames != null && excludedItemNames.Contains(candidateId)) continue;
                if (database.TryGetValue(candidateId, out T candidateItem) && candidateItem != null)
                {
                    validCandidates.Add(candidateItem);
                }
            }

            if (validCandidates.Count > 0)
            {
                specificItem = validCandidates[rng.Next(0, validCandidates.Count)];
                return true;
            }
        }

        return false;
    }

    private static string ResolveActiveWeaponClass(string weaponClassOverride)
    {
        if (!string.IsNullOrWhiteSpace(weaponClassOverride))
        {
            return WeaponClassRegistry.GetCanonicalKey(weaponClassOverride);
        }

        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            return WeaponClassRegistry.GetCanonicalKey(GameSceneManager.instance.player.CurrentWeaponClass);
        }

        return null;
    }

    private static bool PassesWeaponAndDropTableFilter(
        string itemID,
        List<string> itemWeaponClasses,
        DropTableData dropTable,
        string activeWeaponClass)
    {
        if (dropTable != null)
        {
            // 1. 제외 아이템 필터
            if (dropTable.excludedItemIDs != null && dropTable.excludedItemIDs.Contains(itemID))
            {
                return false;
            }

            // 2. 드롭 테이블 명시적 무기군 필터 (설정 시 우선 적용)
            if (dropTable.allowedWeaponClasses != null && dropTable.allowedWeaponClasses.Count > 0)
            {
                bool matchedAllowed = false;
                for (int i = 0; i < dropTable.allowedWeaponClasses.Count; i++)
                {
                    string allowed = dropTable.allowedWeaponClasses[i];
                    if (WeaponClassRegistry.MatchesWeaponClass(
                            itemWeaponClasses,
                            allowed,
                            includeCommon: WeaponClassRegistry.IsCommon(allowed)))
                    {
                        matchedAllowed = true;
                        break;
                    }
                }
                return matchedAllowed;
            }
        }

        // 3. 활성 플레이어 무기군 + 공용 단일 기준 필터링
        if (!string.IsNullOrEmpty(activeWeaponClass))
        {
            return WeaponClassRegistry.MatchesWeaponClass(itemWeaponClasses, activeWeaponClass, includeCommon: true);
        }

        return true;
    }

    /// <summary>
    /// 4단계 희귀도 가중치에 따라 아이템을 추첨하고, 해당 풀과 폴백 풀에서 순차적으로 대체 아이템을 선택합니다.
    /// </summary>
    private T PickWeightedByRarity<T>(
        int tier1Rate,
        int tier2Rate,
        int tier3Rate,
        int tier4Rate,
        List<T> tier1List,
        List<T> tier2List,
        List<T> tier3List,
        List<T> tier4List,
        List<T> fallback1List,
        List<T> fallback2List,
        List<T> fallback3List,
        List<T> fallback4List,
        System.Random rng,
        bool allowUnfilteredFallback = true) where T : class
    {
        int totalWeight = tier1Rate + tier2Rate + tier3Rate + tier4Rate;
        if (totalWeight <= 0) totalWeight = 100;

        int pickNumber = rng.Next(1, totalWeight + 1);
        T picked = null;

        if (pickNumber <= tier4Rate)
        {
            picked = PickRandomFromList(tier4List, rng)
                ?? PickRandomFromList(tier3List, rng)
                ?? PickRandomFromList(tier2List, rng)
                ?? PickRandomFromList(tier1List, rng);
        }
        else if (pickNumber <= tier4Rate + tier3Rate)
        {
            picked = PickRandomFromList(tier3List, rng)
                ?? PickRandomFromList(tier4List, rng)
                ?? PickRandomFromList(tier2List, rng)
                ?? PickRandomFromList(tier1List, rng);
        }
        else if (pickNumber <= tier4Rate + tier3Rate + tier2Rate)
        {
            picked = PickRandomFromList(tier2List, rng)
                ?? PickRandomFromList(tier1List, rng)
                ?? PickRandomFromList(tier3List, rng)
                ?? PickRandomFromList(tier4List, rng);
        }
        else
        {
            picked = PickRandomFromList(tier1List, rng)
                ?? PickRandomFromList(tier2List, rng)
                ?? PickRandomFromList(tier3List, rng)
                ?? PickRandomFromList(tier4List, rng);
        }

        // 필터링 조건이 없을 때만 전체 풀에서 폴백 (WeaponClass·제외 필터 격리 유지)
        if (picked == null && allowUnfilteredFallback)
        {
            picked = PickRandomFromList(fallback1List, rng)
                ?? PickRandomFromList(fallback2List, rng)
                ?? PickRandomFromList(fallback3List, rng)
                ?? PickRandomFromList(fallback4List, rng);
        }

        return picked;
    }

    private T PickRandomFromList<T>(List<T> list, System.Random rng) where T : class
    {
        if (list == null || list.Count == 0) return null;
        return list[rng.Next(0, list.Count)];
    }

    /// <summary>
    /// 카드 ID(cardName)로 주입된 CardDatabase에서 CardData를 조회합니다.
    /// </summary>
    public CardData GetCardDataByName(string cardName)
    {
        if (string.IsNullOrEmpty(cardName) || _cardDatabase == null)
        {
            return null;
        }

        _cardDatabase.TryGetValue(cardName, out CardData cardData);
        return cardData;
    }

    /// <summary>
    /// 유물 ID(relicName)로 주입된 RelicDatabase에서 RelicData를 조회합니다.
    /// </summary>
    public RelicData GetRelicDataByName(string relicName)
    {
        if (string.IsNullOrEmpty(relicName) || _relicDatabase == null)
        {
            return null;
        }

        _relicDatabase.TryGetValue(relicName, out RelicData relicData);
        return relicData;
    }

    /// <summary>
    /// 미수령 카드 보상 엔트리에 대해 기추첨 결과를 재사용하거나, 최초 추첨 후 엔트리에 고정 기록합니다.
    /// </summary>
    public List<CardData> ResolveOrRollCardsForEntry(PendingRewardEntry entry, int fallbackCount = 4, System.Random rngOverride = null)
    {
        List<CardData> result = new List<CardData>();
        if (entry == null)
        {
            return GetUniqueRandomCards("Default_Card_Table", Mathf.Max(1, fallbackCount), rngOverride);
        }

        if (entry.rewardType == RewardType.SpecificCard && !string.IsNullOrEmpty(entry.referenceID))
        {
            CardData specificCard = GetCardDataByName(entry.referenceID);
            if (specificCard != null)
            {
                if (entry.rolledCardNames == null)
                {
                    entry.rolledCardNames = new List<string>();
                }
                entry.rolledCardNames.Clear();
                entry.rolledCardNames.Add(specificCard.cardName);
                result.Add(specificCard);
                return result;
            }
        }

        if (entry.rolledCardNames != null && entry.rolledCardNames.Count > 0)
        {
            for (int i = 0; i < entry.rolledCardNames.Count; i++)
            {
                CardData cachedCard = GetCardDataByName(entry.rolledCardNames[i]);
                if (cachedCard != null)
                {
                    result.Add(cachedCard);
                }
            }

            if (result.Count > 0)
            {
                return result;
            }
        }

        int targetCount = entry.amount > 0 ? entry.amount : Mathf.Max(1, fallbackCount);
        string dropTableID = string.IsNullOrEmpty(entry.referenceID) ? "Default_Card_Table" : entry.referenceID;
        List<CardData> rolledCards = GetUniqueRandomCards(dropTableID, targetCount, rngOverride);

        if (entry.rolledCardNames == null)
        {
            entry.rolledCardNames = new List<string>();
        }
        entry.rolledCardNames.Clear();

        for (int i = 0; i < rolledCards.Count; i++)
        {
            if (rolledCards[i] != null && !string.IsNullOrEmpty(rolledCards[i].cardName))
            {
                entry.rolledCardNames.Add(rolledCards[i].cardName);
            }
        }

        return rolledCards;
    }

    /// <summary>
    /// 미수령 유물 보상 엔트리에 대해 기추첨 유물을 재사용하거나, 최초 추첨 후 엔트리에 고정 기록합니다.
    /// </summary>
    public RelicData ResolveOrRollRelicForEntry(PendingRewardEntry entry, System.Random rngOverride = null)
    {
        if (entry == null)
        {
            return GetRandomRelicDataByDropTable("Default_Relic_Table", rngOverride: rngOverride);
        }

        if (entry.rewardType == RewardType.SpecificRelic && !string.IsNullOrEmpty(entry.referenceID))
        {
            RelicData specificRelic = GetRelicDataByName(entry.referenceID);
            if (specificRelic != null)
            {
                entry.rolledRelicName = specificRelic.relicName;
                return specificRelic;
            }
        }

        if (!string.IsNullOrEmpty(entry.rolledRelicName))
        {
            RelicData cachedRelic = GetRelicDataByName(entry.rolledRelicName);
            if (cachedRelic != null)
            {
                return cachedRelic;
            }
        }

        string dropTableID = string.IsNullOrEmpty(entry.referenceID) ? "Default_Relic_Table" : entry.referenceID;
        RelicData rolledRelic = GetRandomRelicDataByDropTable(dropTableID, rngOverride: rngOverride);
        if (rolledRelic != null && !string.IsNullOrEmpty(rolledRelic.relicName))
        {
            entry.rolledRelicName = rolledRelic.relicName;
        }
        return rolledRelic;
    }

    /// <summary>
    /// 드롭 테이블을 기반으로 중복 없는 무작위 카드 목록을 지정한 개수만큼 추첨합니다.
    /// </summary>
    public List<CardData> GetUniqueRandomCards(string dropTableID, int count, System.Random rngOverride = null)
    {
        System.Random rng = ResolveRng(rngOverride);
        List<CardData> result = new List<CardData>();
        HashSet<string> pickedNames = new HashSet<string>();
        int attempts = 0;
        int maxAttempts = Mathf.Max(50, count * 20);

        while (result.Count < count && attempts < maxAttempts)
        {
            attempts++;
            var card = GetRandomCardDataByDropTable(dropTableID, rngOverride: rng);
            if (card == null) break;
            if (pickedNames.Add(card.cardName))
            {
                result.Add(card);
            }
        }
        return result;
    }

    /// <summary>
    /// 드롭 테이블을 기반으로 중복 없는 무작위 유물 목록을 지정한 개수만큼 추첨합니다.
    /// </summary>
    public List<RelicData> GetUniqueRandomRelics(string dropTableID, int count, System.Random rngOverride = null)
    {
        System.Random rng = ResolveRng(rngOverride);
        List<RelicData> result = new List<RelicData>();
        HashSet<string> pickedNames = new HashSet<string>();
        int attempts = 0;
        int maxAttempts = Mathf.Max(50, count * 20);

        while (result.Count < count && attempts < maxAttempts)
        {
            attempts++;
            var relic = GetRandomRelicDataByDropTable(dropTableID, rngOverride: rng);
            if (relic == null) break;
            if (pickedNames.Add(relic.relicName))
            {
                result.Add(relic);
            }
        }
        return result;
    }

    /// <summary>
    /// 보스 유물 3택 혼합 규칙(보스 등급 2개 + 희귀 이상 등급 1개 확정 포함)으로 중복·보유 유물을 제외해 추첨합니다.
    /// 잔여 풀이 부족한 경우 남은 희귀/전설 → 일반 유물 순으로 안전 보충합니다.
    /// </summary>
    public List<RelicData> GetBossMixedRelicChoices(
        int bossCount = 2,
        int rareOrHigherCount = 1,
        string weaponClassOverride = null,
        System.Random rngOverride = null)
    {
        RefreshOwnedRelicCache();
        System.Random rng = ResolveRng(rngOverride);
        string activeWeaponClass = ResolveActiveWeaponClass(weaponClassOverride);

        List<RelicData> bossCandidates = new List<RelicData>();
        List<RelicData> rareCandidates = new List<RelicData>();
        List<RelicData> legendaryCandidates = new List<RelicData>();
        List<RelicData> commonCandidates = new List<RelicData>();

        for (int i = 0; i < _sortedRelicList.Count; i++)
        {
            RelicData relic = _sortedRelicList[i];
            if (!IsRelicObtainableInRandomPool(relic)) continue;
            if (_ownedRelicNameSet.Contains(relic.relicName)) continue;
            if (!PassesWeaponAndDropTableFilter(relic.relicName, relic.weaponClasses, null, activeWeaponClass)) continue;

            switch (relic.rarity)
            {
                case RelicRarity.Boss:
                    bossCandidates.Add(relic);
                    break;
                case RelicRarity.Rare:
                    rareCandidates.Add(relic);
                    break;
                case RelicRarity.Legendary:
                    legendaryCandidates.Add(relic);
                    break;
                case RelicRarity.Common:
                    commonCandidates.Add(relic);
                    break;
            }
        }

        List<RelicData> result = new List<RelicData>();
        HashSet<string> pickedNames = new HashSet<string>();

        // 1. 보스 등급 유물 bossCount개(기본 2개) 추첨
        int targetBoss = Mathf.Max(0, bossCount);
        for (int i = 0; i < targetBoss && bossCandidates.Count > 0; i++)
        {
            int idx = rng.Next(0, bossCandidates.Count);
            RelicData picked = bossCandidates[idx];
            bossCandidates.RemoveAt(idx);
            if (picked != null && pickedNames.Add(picked.relicName))
            {
                result.Add(picked);
            }
        }

        // 2. 희귀 이상(Rare 80% / Legendary 20%) 유물 rareOrHigherCount개(기본 1개) 확정 추첨
        int targetRareOrHigher = Mathf.Max(0, rareOrHigherCount);
        for (int i = 0; i < targetRareOrHigher; i++)
        {
            RelicData picked = PickRareOrLegendaryCandidate(rareCandidates, legendaryCandidates, pickedNames, rng);
            if (picked == null) break;
            result.Add(picked);
        }

        // 3. 보스 풀 부족 등으로 목표 슬롯에 미달 시 희귀/전설 → 일반 순 안전 보충
        int totalTarget = targetBoss + targetRareOrHigher;
        while (result.Count < totalTarget)
        {
            RelicData fallback = PickRareOrLegendaryCandidate(rareCandidates, legendaryCandidates, pickedNames, rng);
            if (fallback == null && commonCandidates.Count > 0)
            {
                int idx = rng.Next(0, commonCandidates.Count);
                RelicData candidate = commonCandidates[idx];
                commonCandidates.RemoveAt(idx);
                if (candidate != null && pickedNames.Add(candidate.relicName))
                {
                    fallback = candidate;
                }
            }

            if (fallback == null) break;
            result.Add(fallback);
        }

        return result;
    }

    private static RelicData PickRareOrLegendaryCandidate(
        List<RelicData> rareCandidates,
        List<RelicData> legendaryCandidates,
        HashSet<string> pickedNames,
        System.Random rng)
    {
        bool hasRare = rareCandidates.Count > 0;
        bool hasLegendary = legendaryCandidates.Count > 0;
        if (!hasRare && !hasLegendary) return null;

        bool chooseLegendary;
        if (hasRare && hasLegendary)
        {
            chooseLegendary = rng.Next(0, 100) < 20;
        }
        else
        {
            chooseLegendary = hasLegendary;
        }

        List<RelicData> primary = chooseLegendary ? legendaryCandidates : rareCandidates;
        List<RelicData> secondary = chooseLegendary ? rareCandidates : legendaryCandidates;

        while (primary.Count > 0)
        {
            int idx = rng.Next(0, primary.Count);
            RelicData picked = primary[idx];
            primary.RemoveAt(idx);
            if (picked != null && pickedNames.Add(picked.relicName))
            {
                return picked;
            }
        }

        while (secondary.Count > 0)
        {
            int idx = rng.Next(0, secondary.Count);
            RelicData picked = secondary[idx];
            secondary.RemoveAt(idx);
            if (picked != null && pickedNames.Add(picked.relicName))
            {
                return picked;
            }
        }

        return null;
    }

    /// <summary>
    /// 미수령 유물 선택지 보상(보스 3택 혼합 등) 엔트리에 대해 기추첨 목록을 재사용하거나, 최초 추첨 후 고정 기록합니다.
    /// </summary>
    public List<RelicData> ResolveOrRollRelicChoicesForEntry(PendingRewardEntry entry, int fallbackCount = 3, System.Random rngOverride = null)
    {
        List<RelicData> result = new List<RelicData>();
        if (entry == null)
        {
            return GetBossMixedRelicChoices(2, 1, rngOverride: rngOverride);
        }

        if (entry.rolledRelicNames != null && entry.rolledRelicNames.Count > 0)
        {
            for (int i = 0; i < entry.rolledRelicNames.Count; i++)
            {
                RelicData cached = GetRelicDataByName(entry.rolledRelicNames[i]);
                if (cached != null)
                {
                    result.Add(cached);
                }
            }

            if (result.Count > 0)
            {
                return result;
            }
        }

        int targetCount = entry.amount > 0 ? entry.amount : Mathf.Max(1, fallbackCount);
        string tableId = string.IsNullOrEmpty(entry.referenceID) ? "Boss_Relic_Table" : entry.referenceID;

        List<RelicData> rolledRelics;
        if (string.Equals(tableId, "Boss_Relic_Table", System.StringComparison.OrdinalIgnoreCase))
        {
            int bossSlots = Mathf.Max(1, targetCount - 1);
            int safeSlots = Mathf.Max(1, targetCount - bossSlots);
            rolledRelics = GetBossMixedRelicChoices(bossSlots, safeSlots, rngOverride: rngOverride);
        }
        else
        {
            rolledRelics = GetUniqueRandomRelics(tableId, targetCount, rngOverride);
        }

        if (entry.rolledRelicNames == null)
        {
            entry.rolledRelicNames = new List<string>();
        }
        entry.rolledRelicNames.Clear();

        for (int i = 0; i < rolledRelics.Count; i++)
        {
            if (rolledRelics[i] != null && !string.IsNullOrEmpty(rolledRelics[i].relicName))
            {
                entry.rolledRelicNames.Add(rolledRelics[i].relicName);
            }
        }

        return rolledRelics;
    }
}
