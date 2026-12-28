using System.Collections.Generic;
using System;
using GameItem.Types;

/// <summary>
/// 플레이어의 영속 데이터를 관리하는 클래스.
/// 던전 진입부터 게임 오버까지 유지된다.
/// </summary>
public class Player : IDisposable
{
    public Character character;
    public PlayerStat playerStat;

    public EventBus<IPlayerEvent> eventBus = new EventBus<IPlayerEvent>();

    // 카드 덱 (런 전체에서 유지되는 전체 카드 풀)
    public PlayerDeck deck { get; private set; }
    public IReadOnlyList<Card> masterDeck => deck.GetCards();

    // 전투 전용 카드 덱 (드로우더미, 손패, 버림패, 소멸패)
    public BattleDeck battleDeck { get; private set; }

    // 전투 종료 직전 손패 스냅샷 기반 전투 승리 골드 보상 배율 (찬탈자의 탐욕 -20% 등)
    private float _lastBattleGoldRewardMultiplier = 1f;

    public void InitBattleDeck(int? battleSeed = null)
    {
        _lastBattleGoldRewardMultiplier = 1f;
        if (battleDeck == null)
        {
            battleDeck = new BattleDeck(character, deck);
        }
        battleDeck.InitDeck(masterDeck, battleSeed);
    }

    public void DisposeBattleDeck(bool suppressEvents = false)
    {
        if (battleDeck != null)
        {
            if (battleDeck.hand != null && battleDeck.hand.Count > 0)
            {
                _lastBattleGoldRewardMultiplier = ComputeCurrentHandGoldRewardMultiplier();
            }
            battleDeck.DisposeDeck(suppressEvents);
        }
    }

    /// <summary>
    /// 런 종료 및 은신처 복귀 시 전투 전용 덱, 버프/디버프, 실드, 스태미나, 사망 상태를 일괄 정리합니다.
    /// 영구 메타 데이터(기억의 조각, 해금 무장, 도감/로어, 무기군 클리어 기록)는 보존합니다.
    /// </summary>
    public void ResetTransientCombatState()
    {
        _lastBattleGoldRewardMultiplier = 1f;
        if (battleDeck != null)
        {
            battleDeck.DisposeDeck(suppressEvents: true);
        }

        if (character != null)
        {
            character.ResetCharacterForBattle(clearPermanentEffects: true);
        }
    }

    /// <summary>
    /// 현재 손패(또는 직전 전투 종료 스냅샷)의 저주 카드(찬탈자의 탐욕 등)를 반영한 전투 승리 골드 배율을 반환합니다.
    /// </summary>
    public float GetBattleGoldRewardMultiplier()
    {
        if (battleDeck != null && battleDeck.hand != null && battleDeck.hand.Count > 0)
        {
            return ComputeCurrentHandGoldRewardMultiplier();
        }
        return _lastBattleGoldRewardMultiplier;
    }

    private float ComputeCurrentHandGoldRewardMultiplier()
    {
        if (battleDeck == null || battleDeck.hand == null) return 1f;
        int greedCount = 0;
        for (int i = 0; i < battleDeck.hand.Count; i++)
        {
            Card c = battleDeck.hand[i];
            if (c != null && string.Equals(c.cardName, "찬탈자의 탐욕", StringComparison.Ordinal))
            {
                greedCount++;
            }
        }
        return greedCount > 0 ? UnityEngine.Mathf.Max(0f, 1f - 0.2f * greedCount) : 1f;
    }

    // 유물 관리자
    public RelicManager relicManager;

    // 선택된 시작 키트(무기/로드아웃) 및 대응하는 단일 무기군 키
    public string selectedStarterKitId { get; set; } = "warrior_starter";
    public string CurrentWeaponClass { get; set; } = WeaponClassRegistry.DefaultPlayableKey;

    // 해금된 시작 키트 ID, 무기 역사 스토리 키 및 일반 클리어 달성 무기군 키 집합
    public HashSet<string> unlockedStarterKitIds { get; private set; } = new HashSet<string>();
    public HashSet<string> unlockedLoreKeys { get; private set; } = new HashSet<string>();
    public HashSet<string> clearedWeaponClasses { get; private set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // 슬롯별 영구 서사 진행도 (저장형 불리언/정수 플래그 + 대화 열람 이력; unlockedLoreKeys와 역할 분리)
    public NarrativeProgressState narrativeProgress { get; private set; } = new NarrativeProgressState();

    /// <summary>
    /// 지정한 무기군 키의 1회 이상 일반 클리어 기록을 등록합니다. (Common 제외)
    /// </summary>
    public bool MarkWeaponClassCleared(string weaponClass)
    {
        string canonical = WeaponClassRegistry.GetCanonicalKey(weaponClass);
        if (string.IsNullOrEmpty(canonical) || WeaponClassRegistry.IsCommon(canonical))
        {
            return false;
        }

        return clearedWeaponClasses.Add(canonical);
    }

    public bool HasClearedWeaponClass(string weaponClass)
    {
        string canonical = WeaponClassRegistry.GetCanonicalKey(weaponClass);
        return !string.IsNullOrEmpty(canonical) &&
               !WeaponClassRegistry.IsCommon(canonical) &&
               clearedWeaponClasses.Contains(canonical);
    }

    public void RestoreClearedWeaponClasses(IEnumerable<string> rawValues)
    {
        clearedWeaponClasses.Clear();
        if (rawValues == null) return;

        foreach (string raw in rawValues)
        {
            if (WeaponClassRegistry.TryParse(raw, out string parsed) && !WeaponClassRegistry.IsCommon(parsed))
            {
                clearedWeaponClasses.Add(parsed);
            }
        }
    }

    /// <summary>
    /// 진엔딩 1단계 선행 조건(해금된 플레이 가능 무기군별 1회 이상 일반 클리어)을 충족했는지 판정합니다.
    /// </summary>
    public bool AreTruthKeysUnlocked()
    {
        HashSet<string> requiredClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ModLoader.Instance != null && ModLoader.Instance.StarterKitDatabase != null)
        {
            foreach (StarterKitData kit in ModLoader.Instance.StarterKitDatabase.Values)
            {
                if (kit != null && !WeaponClassRegistry.IsCommon(kit.weaponClass) && IsStarterKitUnlocked(kit))
                {
                    string canonical = WeaponClassRegistry.GetCanonicalKey(kit.weaponClass);
                    if (!string.IsNullOrEmpty(canonical))
                    {
                        requiredClasses.Add(canonical);
                    }
                }
            }
        }

        if (requiredClasses.Count == 0)
        {
            List<string> playableClasses = WeaponClassRegistry.GetPlayableClassKeys();
            for (int i = 0; i < playableClasses.Count; i++)
            {
                requiredClasses.Add(playableClasses[i]);
            }
        }

        if (requiredClasses.Count == 0)
        {
            return false;
        }

        foreach (string required in requiredClasses)
        {
            if (!clearedWeaponClasses.Contains(required))
            {
                return false;
            }
        }

        return true;
    }

    public bool IsStarterKitUnlocked(StarterKitData kit)
    {
        if (kit == null) return false;
        if (kit.isDefaultUnlocked || kit.unlockShardCost <= 0) return true;
        return unlockedStarterKitIds.Contains(kit.loadoutId);
    }

    public void UnlockStarterKit(string loadoutId)
    {
        if (!string.IsNullOrEmpty(loadoutId))
        {
            unlockedStarterKitIds.Add(loadoutId);
        }
    }

    public static string GetLoreUnlockKey(string loadoutId, int loreIndex)
    {
        return $"{loadoutId}#{loreIndex}";
    }

    public bool IsLoreUnlocked(string loadoutId, int loreIndex, WeaponLoreEntry lore)
    {
        if (lore == null) return false;
        if (lore.isUnlockedByDefault) return true;
        return unlockedLoreKeys.Contains(GetLoreUnlockKey(loadoutId, loreIndex));
    }

    public void UnlockLore(string loadoutId, int loreIndex)
    {
        if (!string.IsNullOrEmpty(loadoutId) && loreIndex >= 0)
        {
            unlockedLoreKeys.Add(GetLoreUnlockKey(loadoutId, loreIndex));
        }
    }

    public Player(Character character)
    {
        this.character = character;
        this.playerStat = new PlayerStat();
        this.playerStat.player = this;
        this.deck = new PlayerDeck(this);

        // 초기 스탯 세팅
        this.playerStat.ResetSessionDefaults();
        this.playerStat.InGameCurrencyGold = 0;

        this.relicManager = new RelicManager(this);
    }

    public void AddCardToDeck(Card card)
    {
        deck.AddCard(card);
    }

    public void RemoveCardFromDeck(Card card)
    {
        deck.RemoveCard(card);
    }

    // 유물 관련 기능들은 RelicManager로 위임
    public Relic AddRelic(string relicId, bool isRestoredFromSave = false, int restoredCounter = 0)
    {
        return relicManager.AddRelic(relicId, isRestoredFromSave, restoredCounter);
    }

    public void RemoveRelic(string relicId)
    {
        relicManager.RemoveRelic(relicId);
    }

    public Relic GetRandomRelic()
    {
        return relicManager.GetRandomRelic();
    }

    public Relic GetSpecificRelic(string relicId)
    {
        return relicManager.GetSpecificRelic(relicId);
    }

    public void Dispose()
    {
        battleDeck?.DisposeDeck(suppressEvents: true);
        deck?.Dispose();
        relicManager?.Dispose();
        eventBus?.Clear();
    }
}
