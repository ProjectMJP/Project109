using System;
using System.Collections.Generic;
using System.Linq;
using GameItem.Types;
using XLua;

/// <summary>
/// 플레이어의 영속적인 마스터 덱(Master Deck)을 관리하는 클래스.
/// 런타임 카드 인스턴스 생성, 추가, 제거, 업그레이드 및 진화 로직을 담당합니다.
/// </summary>
public class PlayerDeck
{
    private readonly Player owner;
    private readonly List<Card> cards = new();
    private int nextRuntimeID = 0;

    public PlayerDeck(Player owner)
    {
        this.owner = owner;
    }

    /// <summary>
    /// 마스터 덱의 모든 카드를 제거하고 이벤트를 발행합니다.
    /// </summary>
    public void Clear()
    {
        for (int i = cards.Count - 1; i >= 0; i--)
        {
            RemoveCard(cards[i]);
        }
    }

    /// <summary>
    /// 세션/애플리케이션 종료 시 게임플레이 제거 이벤트를 발행하지 않고 모든 마스터 덱 카드의 Lua 리소스를 일괄 해제합니다.
    /// </summary>
    public void Dispose()
    {
        for (int i = cards.Count - 1; i >= 0; i--)
        {
            if (cards[i] != null)
            {
                cards[i].Dispose();
            }
        }
        cards.Clear();
    }

    /// <summary>
    /// 현재 덱에 보관된 카드 리스트를 반환합니다. (불필요한 복사 할당을 방지하기 위해 읽기 전용으로 노출)
    /// </summary>
    public IReadOnlyList<Card> GetCards()
    {
        return cards;
    }

    /// <summary>
    /// 현재 덱에 보관된 카드 개수
    /// </summary>
    public int CardCount => cards.Count;

    /// <summary>
    /// 다음에 발급될 카드 runtimeID 값입니다.
    /// </summary>
    public int NextRuntimeID => nextRuntimeID;

    /// <summary>
    /// 세이브 복원 등 외부 시점 기준으로 다음 발급 runtimeID 시퀀스를 동기화합니다.
    /// </summary>
    public void ResetNextRuntimeID(int nextId = 0)
    {
        nextRuntimeID = Math.Max(0, nextId);
    }

    /// <summary>
    /// 지정한 영속 runtimeID를 유지한 채 카드 데이터를 마스터 덱에 복원 추가합니다.
    /// 유효하지 않거나 중복된 ID가 전달되면 새 고유 ID를 자동 발급합니다.
    /// </summary>
    public Card AddCardWithRuntimeID(CardData cardData, int customRuntimeID)
    {
        bool canUseCustomId = customRuntimeID >= 0 && !cards.Any(c => c != null && c.runtimeID == customRuntimeID);
        Card newCard = CreateNewCard(cardData, canUseCustomId ? (int?)customRuntimeID : null);
        if (canUseCustomId && customRuntimeID >= nextRuntimeID)
        {
            nextRuntimeID = customRuntimeID + 1;
        }

        cards.Add(newCard);
        PlayerEventDispatcher.DispatchAddCard(owner.eventBus, newCard);
        return newCard;
    }

    /// <summary>
    /// 새로운 카드 데이터를 마스터 덱에 추가합니다.
    /// </summary>
    public Card AddCard(CardData cardData)
    {
        Card newCard = CreateNewCard(cardData);
        cards.Add(newCard);
        
        PlayerEventDispatcher.DispatchAddCard(owner.eventBus, newCard);
        return newCard;
    }

    /// <summary>
    /// 기존 카드 인스턴스를 마스터 덱에 추가합니다.
    /// </summary>
    public void AddCard(Card card)
    {
        if (card != null)
        {
            // 마스터 덱 인스턴스는 전투 중 BattleDeck 복제본과의 이중 바인딩을 막기 위해 이벤트 버스 구독을 해제
            card.UnbindCharacterEvents();

            // 외부 임시 복제본이거나(음수 ID), 기존 덱 내에 이미 동일한 ID를 가진 카드가 존재할 경우 ID를 고유 양수로 강제 갱신
            if (card.runtimeID < 0 || cards.Any(c => c.runtimeID == card.runtimeID))
            {
                card.UpdateRuntimeID(nextRuntimeID++);
            }
            else if (card.runtimeID >= nextRuntimeID)
            {
                nextRuntimeID = card.runtimeID + 1;
            }
        }

        cards.Add(card);
        PlayerEventDispatcher.DispatchAddCard(owner.eventBus, card);
    }

    /// <summary>
    /// 마스터 덱의 특정 카드를 제거합니다.
    /// </summary>
    public void RemoveCard(int runtimeID)
    {
        Card cardToRemove = cards.FirstOrDefault(c => c.runtimeID == runtimeID);
        if (cardToRemove != null)
        {
            if (cards.Remove(cardToRemove))
            {
                PlayerEventDispatcher.DispatchRemoveCard(owner.eventBus, cardToRemove);
                cardToRemove.Dispose();
            }
        }
    }

    /// <summary>
    /// 기존 카드 인스턴스를 마스터 덱에서 제거합니다.
    /// </summary>
    public void RemoveCard(Card card)
    {
        if (cards.Remove(card))
        {
            PlayerEventDispatcher.DispatchRemoveCard(owner.eventBus, card);
            card.Dispose();
        }
    }

    /// <summary>
    /// 지정한 카드 인스턴스 1장에 1회 분기 강화(upgradeId)를 영구 적용합니다.
    /// 동명 카드 간 상태를 공유하지 않으며 이미 강화된 카드는 재강화할 수 없습니다.
    /// </summary>
    public bool UpgradeCard(
        int runtimeID,
        string upgradeId,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float appliedRatio = 0f)
    {
        Card cardToUpgrade = cards.FirstOrDefault(c => c != null && c.runtimeID == runtimeID);
        return UpgradeCard(cardToUpgrade, upgradeId, genericPoolOverride, appliedRatio);
    }

    /// <summary>
    /// 지정한 카드 인스턴스 1장에 1회 분기 강화(upgradeId + appliedRatio)를 영구 적용합니다.
    /// </summary>
    public bool UpgradeCard(
        Card card,
        string upgradeId,
        IReadOnlyDictionary<string, CardUpgradeOptionData> genericPoolOverride = null,
        float appliedRatio = 0f)
    {
        if (card == null || card.cardData == null || !cards.Contains(card) || !card.CanUpgrade)
        {
            return false;
        }

        if (!card.ApplyBranchUpgrade(upgradeId, genericPoolOverride, appliedRatio))
        {
            return false;
        }

        CardUpgradeOptionData appliedOption = card.AppliedUpgradeOption;
        if (appliedOption != null && appliedOption.duplicateCard)
        {
            Card duplicatedCard = CreateNewCard(card.cardData);
            if (duplicatedCard != null)
            {
                if (card.tagNames != null)
                {
                    foreach (string tagName in card.tagNames)
                    {
                        duplicatedCard.AddTag(tagName);
                    }
                }

                IReadOnlyDictionary<string, CardUpgradeOptionData> lookupPool = genericPoolOverride;
                if (appliedOption != null && !string.IsNullOrEmpty(appliedOption.upgradeId))
                {
                    Dictionary<string, CardUpgradeOptionData> mergedPool = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);
                    if (genericPoolOverride != null)
                    {
                        foreach (KeyValuePair<string, CardUpgradeOptionData> kvp in genericPoolOverride)
                        {
                            mergedPool[kvp.Key] = kvp.Value;
                        }
                    }
                    mergedPool[appliedOption.upgradeId] = appliedOption;
                    lookupPool = mergedPool;
                }

                duplicatedCard.RestoreUpgradeState(card.appliedUpgradeId, lookupPool, card.appliedUpgradeRatio);
                cards.Add(duplicatedCard);
                PlayerEventDispatcher.DispatchAddCard(owner.eventBus, duplicatedCard);
            }
        }

        PlayerEventDispatcher.DispatchCardUpgrade(owner.eventBus, card);
        RequestAllCardRefresh();
        return true;
    }

    /// <summary>
    /// 덱에서 랜덤하게 한 장의 카드를 가져옵니다.
    /// </summary>
    public Card GetRandomCard()
    {
        if (cards.Count == 0) return null;
        return cards[UnityEngine.Random.Range(0, cards.Count)];
    }

    /// <summary>
    /// 지정된 이름(식별자)의 카드를 가져옵니다.
    /// </summary>
    public Card GetSpecificCard(string name)
    {
        return cards.FirstOrDefault(c => c.cardData != null && c.cardData.cardName == name);
    }

    /// <summary>
    /// 지정된 ID(경로)의 카드를 가져옵니다.
    /// </summary>
    public Card GetCardByID(string id)
    {
        return cards.FirstOrDefault(c => c.cardData != null && c.cardData.cardName == id);
    }

    /// <summary>
    /// 모든 카드 변경 이벤트(새고고침)를 강제 호출합니다.
    /// </summary>
    public void RequestAllCardRefresh()
    {
        PlayerEventDispatcher.DispatchCardsRefreshed(owner.eventBus);
    }

    private Card CreateNewCard(CardData cardData, int? customRuntimeID = null)
    {
        int id = customRuntimeID ?? nextRuntimeID++;
        return ModObjectFactory.CreateCard(cardData, owner.character, id, fallbackToPrototypeWithoutLuaManager: true, bindCharacterEvents: false);
    }
}
