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
    /// 지정한 카드 인스턴스 1장을 다회 수치 강화(+1~+3) 또는 특수 진화(evolveCardId)로 영구 성장시킵니다.
    /// 동명 카드 간 상태를 공유하지 않으며 오직 해당 runtimeID 인스턴스만 갱신됩니다.
    /// </summary>
    public bool UpgradeCard(int runtimeID)
    {
        Card cardToUpgrade = cards.FirstOrDefault(c => c != null && c.runtimeID == runtimeID);
        if (cardToUpgrade == null || cardToUpgrade.cardData == null || !cardToUpgrade.CanUpgrade)
        {
            return false;
        }

        string evolveId = cardToUpgrade.GetPendingEvolveCardId();
        if (!string.IsNullOrEmpty(evolveId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.CardDatabase != null &&
            ModLoader.Instance.CardDatabase.TryGetValue(evolveId, out CardData evolvedCardData))
        {
            Card evolvedCard = CreateNewCard(evolvedCardData, runtimeID);
            if (!string.IsNullOrEmpty(cardToUpgrade.appliedMasteryId) &&
                evolvedCardData.GetMasteryOption(cardToUpgrade.appliedMasteryId) != null)
            {
                evolvedCard.RestoreGrowthState(0, cardToUpgrade.appliedMasteryId);
            }
            if (cardToUpgrade.tagNames != null)
            {
                foreach (var tag in cardToUpgrade.tagNames)
                {
                    evolvedCard.AddTag(tag);
                }
            }

            int index = cards.IndexOf(cardToUpgrade);
            if (index >= 0)
            {
                cards[index] = evolvedCard;
                cardToUpgrade.Dispose();
            }

            PlayerEventDispatcher.DispatchCardUpgrade(owner.eventBus, evolvedCard);
            RequestAllCardRefresh();
            return true;
        }

        if (cardToUpgrade.ApplyUpgradeStep())
        {
            PlayerEventDispatcher.DispatchCardUpgrade(owner.eventBus, cardToUpgrade);
            RequestAllCardRefresh();
            return true;
        }

        return false;
    }

    /// <summary>
    /// 지정한 카드 인스턴스 1장에 희귀 특수 개조 슬롯(카드당 1회)을 적용합니다.
    /// 동명 카드와 상태를 공유하지 않으며, 개조 옵션에 evolveCardId가 지정된 경우 특수 진화 카드로 교체합니다.
    /// </summary>
    public bool ApplyMastery(Card card, string masteryId)
    {
        if (card == null || card.cardData == null || !cards.Contains(card) || !card.CanApplyMastery)
        {
            return false;
        }

        CardMasteryOptionData option = card.cardData.GetMasteryOption(masteryId);
        if (option == null)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(option.evolveCardId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.CardDatabase != null &&
            ModLoader.Instance.CardDatabase.TryGetValue(option.evolveCardId, out CardData evolvedData))
        {
            int originalRuntimeId = card.runtimeID;
            Card evolvedCard = CreateNewCard(evolvedData, originalRuntimeId);
            evolvedCard.RestoreGrowthState(card.upgradeLevel, option.masteryId);
            if (card.tagNames != null)
            {
                foreach (var tag in card.tagNames)
                {
                    evolvedCard.AddTag(tag);
                }
            }
            if (option.addTags != null)
            {
                for (int i = 0; i < option.addTags.Count; i++)
                {
                    evolvedCard.AddTag(option.addTags[i]);
                }
            }

            int index = cards.IndexOf(card);
            if (index >= 0)
            {
                cards[index] = evolvedCard;
                card.Dispose();
            }

            PlayerEventDispatcher.DispatchCardMasteryUpgrade(owner.eventBus, evolvedCard, masteryId);
            RequestAllCardRefresh();
            return true;
        }

        if (!card.ApplyMasteryOption(masteryId))
        {
            return false;
        }

        PlayerEventDispatcher.DispatchCardMasteryUpgrade(owner.eventBus, card, masteryId);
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
