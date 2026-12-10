using System;
using System.Collections.Generic;
using GameItem.Types;
using UnityEngine;

/// <summary>
/// 던전 노드별 미수령 보상 세션(전투 승리 보상, 상자 보상, 수령/개조 슬롯 적용, 보상 패널 제어)을
/// 전담 오케스트레이션하는 코디네이터입니다.
/// </summary>
public sealed class PendingRewardCoordinator
{
    private readonly Func<PendingRewardSession> _getOrCreateSession;
    private readonly Func<PendingRewardSession> _getSession;
    private readonly Func<ExploreNode> _getCurrentNode;
    private readonly Action _notifyNodeContextChanged;
    private readonly Action _saveGame;

    public PendingRewardCoordinator(
        Func<PendingRewardSession> getOrCreateSession,
        Func<PendingRewardSession> getSession,
        Func<ExploreNode> getCurrentNode,
        Action notifyNodeContextChanged,
        Action saveGame)
    {
        _getOrCreateSession = getOrCreateSession;
        _getSession = getSession;
        _getCurrentNode = getCurrentNode;
        _notifyNodeContextChanged = notifyNodeContextChanged;
        _saveGame = saveGame;
    }

    public bool HasPendingRewards
    {
        get
        {
            PendingRewardSession session = _getSession();
            return session != null && session.HasPendingRewards;
        }
    }

    public int PendingRewardCount
    {
        get
        {
            PendingRewardSession session = _getSession();
            return session != null ? session.Count : 0;
        }
    }

    public int GetDefaultCardChoiceCount()
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player != null && player.playerStat != null && player.playerStat.RewardCardCount > 0)
        {
            return player.playerStat.RewardCardCount;
        }
        return 4;
    }

    public void ClearPendingRewards(bool notify = true)
    {
        _getSession()?.Clear();
        if (notify)
        {
            _notifyNodeContextChanged?.Invoke();
        }
    }

    public List<PendingRewardEntry> ExportPendingRewardsForSave()
    {
        PendingRewardSession session = _getSession();
        return session != null
            ? session.ExportEntriesCopy()
            : new List<PendingRewardEntry>();
    }

    public void RestorePendingRewardsFromSave(List<PendingRewardEntry> savedEntries)
    {
        PendingRewardSession session = _getOrCreateSession();
        session.ReplaceEntries(savedEntries);
        _notifyNodeContextChanged?.Invoke();
    }

    /// <summary>
    /// 엘리트 몬스터 격파 시 확정 보장 보상을 결정합니다 (희귀 유물 또는 희귀 특수 개조 슬롯 개방).
    /// 덱에 개조 가능한 카드가 없으면 희귀 유물을 확정 지급합니다.
    /// </summary>
    public static RewardType DetermineEliteGuaranteedRewardType(bool hasEligibleMasteryCard, float roll01)
    {
        if (hasEligibleMasteryCard && roll01 >= 0.5f)
        {
            return RewardType.MasterySlot;
        }
        return RewardType.Relic;
    }

    private static bool HasAnyMasteryEligibleCardInDeck()
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.deck == null) return false;

        IReadOnlyList<Card> cards = player.deck.GetCards();
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i] != null && cards[i].CanApplyMastery)
            {
                return true;
            }
        }
        return false;
    }

    public void PopulateBattleVictoryRewards(int bonusGold = 0)
    {
        PendingRewardSession session = _getOrCreateSession();
        ExploreNode currentExploreNode = _getCurrentNode();

        int totalGold = 0;
        int baseMemorySharp = 0;
        int defaultCardChoiceDraws = 0;
        bool grantRareCardChoice = false;
        bool grantRelic = false;
        bool grantBossRelicChoice = false;

        if (currentExploreNode != null && currentExploreNode.encounterData != null)
        {
            switch (currentExploreNode.encounterData.encountType)
            {
                case EncountType.Battle:
                    totalGold = 60;
                    baseMemorySharp = 2;
                    defaultCardChoiceDraws = 1;
                    if (currentExploreNode.encounterData.battleExtraRewardType == BattleExtraRewardType.Card)
                    {
                        grantRareCardChoice = true;
                    }
                    else if (currentExploreNode.encounterData.battleExtraRewardType == BattleExtraRewardType.Relic)
                    {
                        grantRelic = true;
                    }
                    else if (currentExploreNode.encounterData.battleExtraRewardType == BattleExtraRewardType.Gold)
                    {
                        totalGold += UnityEngine.Random.Range(100, 151);
                    }
                    break;

                case EncountType.Elite:
                    totalGold = 80;
                    baseMemorySharp = 5;
                    // 엘리트 전투: 카드 4택 2회 (각각 스킵 가능)
                    defaultCardChoiceDraws = 2;
                    // 엘리트 확정 보장: 희귀 이상 유물(Rare_Relic_Table) 또는 희귀 특수 개조 슬롯 개방(MasterySlot)
                    RewardType eliteGuaranteed = DetermineEliteGuaranteedRewardType(HasAnyMasteryEligibleCardInDeck(), UnityEngine.Random.value);
                    if (eliteGuaranteed == RewardType.MasterySlot)
                    {
                        session.AddMasterySlotReward();
                    }
                    else
                    {
                        session.AddRelicReward("Rare_Relic_Table");
                    }
                    break;

                case EncountType.Boss:
                    totalGold = 150;
                    baseMemorySharp = 10;
                    // 보스 전투: 카드 4택 2회 + 보스 유물 3택 혼합(보스 2 + 희귀 이상 1)
                    defaultCardChoiceDraws = 2;
                    grantBossRelicChoice = true;
                    break;
            }
        }
        else
        {
            totalGold = 60;
            baseMemorySharp = 2;
            defaultCardChoiceDraws = 1;
        }

        totalGold += bonusGold;

        int cardChoiceCount = GetDefaultCardChoiceCount();
        if (totalGold > 0)
        {
            session.AddGoldReward(totalGold);
        }
        if (baseMemorySharp > 0)
        {
            session.AddMemoryShardReward(baseMemorySharp);
        }
        for (int drawIndex = 0; drawIndex < defaultCardChoiceDraws; drawIndex++)
        {
            session.AddCardChoiceReward("Default_Card_Table", cardChoiceCount);
        }
        if (grantRareCardChoice)
        {
            session.AddCardChoiceReward("Rare_Card_Table", cardChoiceCount);
        }
        if (grantRelic)
        {
            session.AddRelicReward("Default_Relic_Table");
        }
        if (grantBossRelicChoice)
        {
            session.AddRelicChoiceReward("Boss_Relic_Table", 3);
        }

        PreRollPendingEntries();
        _notifyNodeContextChanged?.Invoke();
    }

    public void PopulateRewardDataToSession(RewardData rewardData, int bonusGold = 0)
    {
        PendingRewardSession session = _getOrCreateSession();
        ExploreNode currentExploreNode = _getCurrentNode();

        if (rewardData != null && rewardData.rewards != null && rewardData.rewards.Count > 0)
        {
            int remainingBonusGold = bonusGold;
            for (int i = 0; i < rewardData.rewards.Count; i++)
            {
                RewardItemConfig rewardConfig = rewardData.rewards[i];
                if (rewardConfig == null) continue;

                int value = 0;
                if (rewardConfig.minValue > 0 || rewardConfig.maxValue > 0)
                {
                    int minVal = rewardConfig.minValue;
                    int maxVal = Mathf.Max(minVal, rewardConfig.maxValue);
                    value = UnityEngine.Random.Range(minVal, maxVal + 1);
                }

                switch (rewardConfig.rewardType)
                {
                    case RewardType.Gold:
                        int goldAmount = value + remainingBonusGold;
                        remainingBonusGold = 0;
                        if (goldAmount > 0)
                        {
                            session.AddGoldReward(goldAmount);
                        }
                        break;

                    case RewardType.MemorySharp:
                        if (value > 0)
                        {
                            session.AddMemoryShardReward(value);
                        }
                        break;

                    case RewardType.CardChoice:
                        session.AddCardChoiceReward(
                            rewardConfig.referenceID,
                            value > 1 ? value : GetDefaultCardChoiceCount());
                        break;

                    case RewardType.Relic:
                        int relicCount = value > 0 ? value : 1;
                        for (int r = 0; r < relicCount; r++)
                        {
                            session.AddRelicReward(rewardConfig.referenceID);
                        }
                        break;

                    case RewardType.SpecificCard:
                        session.AddEntry(RewardType.SpecificCard, rewardConfig.referenceID, 1);
                        break;

                    case RewardType.SpecificRelic:
                        session.AddEntry(RewardType.SpecificRelic, rewardConfig.referenceID, 1);
                        break;
                }
            }

            if (remainingBonusGold > 0)
            {
                session.AddGoldReward(remainingBonusGold);
            }
        }
        else if (currentExploreNode != null && currentExploreNode.encounterData != null &&
                 currentExploreNode.encounterData.encountType != EncountType.SecretBox)
        {
            PopulateBattleVictoryRewards(bonusGold);
            return;
        }
        else
        {
            session.AddGoldReward(60 + bonusGold);
            session.AddMemoryShardReward(3);
            session.AddCardChoiceReward("Default_Card_Table", GetDefaultCardChoiceCount());
            session.AddRelicReward("Default_Relic_Table");
        }

        PreRollPendingEntries();
        _notifyNodeContextChanged?.Invoke();
    }

    public PendingRewardEntry AddSingleRewardToSession(RewardType rewardType, string referenceID, int amount = 1)
    {
        PendingRewardSession session = _getOrCreateSession();

        RewardType normalizedType = rewardType == RewardType.Card ? RewardType.CardChoice : rewardType;
        PendingRewardEntry createdEntry = null;

        switch (normalizedType)
        {
            case RewardType.Gold:
                session.AddGoldReward(amount);
                break;

            case RewardType.MemorySharp:
                session.AddMemoryShardReward(amount);
                break;

            case RewardType.CardChoice:
                int choiceCount = amount > 1 ? amount : GetDefaultCardChoiceCount();
                createdEntry = session.AddCardChoiceReward(referenceID, choiceCount);
                break;

            case RewardType.Relic:
                createdEntry = session.AddRelicReward(referenceID);
                break;

            case RewardType.RelicChoice:
                createdEntry = session.AddRelicChoiceReward(referenceID, amount > 1 ? amount : 3);
                break;

            default:
                createdEntry = session.AddEntry(normalizedType, referenceID, amount);
                break;
        }

        PreRollPendingEntries();
        _notifyNodeContextChanged?.Invoke();
        return createdEntry;
    }

    public RewardListUIHandler OpenPendingRewardUI()
    {
        if (!HasPendingRewards || UIManager.instance == null)
        {
            return null;
        }

        RewardListUIHandler panel = UIManager.instance.OpenUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST, UILayerType.Normal);
        if (panel != null)
        {
            panel.RefreshFromSession();
        }
        _notifyNodeContextChanged?.Invoke();
        return panel;
    }

    public bool TryClaimPendingReward(string entryId, CardData selectedCard = null, RelicData resolvedRelic = null)
    {
        PendingRewardSession session = _getSession();
        PendingRewardEntry entry = session != null ? session.FindEntry(entryId) : null;
        if (entry == null)
        {
            return false;
        }

        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        RewardType normalizedType = entry.rewardType == RewardType.Card ? RewardType.CardChoice : entry.rewardType;

        switch (normalizedType)
        {
            case RewardType.Gold:
                if (player == null || player.playerStat == null) return false;
                player.playerStat.InGameCurrencyGold += entry.amount;
                break;

            case RewardType.MemorySharp:
                if (player == null || player.playerStat == null) return false;
                player.playerStat.InGameCurrencyMemorySharp += entry.amount;
                break;

            case RewardType.CardChoice:
            case RewardType.SpecificCard:
                if (selectedCard == null || player == null || player.deck == null) return false;
                player.deck.AddCard(selectedCard);
                break;

            case RewardType.RelicChoice:
                if (player == null || resolvedRelic == null) return false;
                player.AddRelic(resolvedRelic.relicName);
                break;

            case RewardType.Relic:
            case RewardType.SpecificRelic:
                if (player == null) return false;
                RelicData relicToGrant = resolvedRelic;
                if (relicToGrant == null && GameItemRewardManager.instance != null)
                {
                    relicToGrant = GameItemRewardManager.instance.ResolveOrRollRelicForEntry(entry);
                }
                if (relicToGrant == null && !string.IsNullOrEmpty(entry.rolledRelicName) && GameItemRewardManager.instance != null)
                {
                    relicToGrant = GameItemRewardManager.instance.GetRelicDataByName(entry.rolledRelicName);
                }
                if (relicToGrant == null) return false;
                player.AddRelic(relicToGrant.relicName);
                break;

            default:
                return false;
        }

        session.RemoveEntry(entryId);
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_REWARD_CLAIM, 0.04f);

        if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            _saveGame?.Invoke();
        }

        _notifyNodeContextChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 미수령 희귀 특수 개조 슬롯 보상을 지정한 카드와 개조 분기로 수령 확정합니다.
    /// </summary>
    public bool TryClaimMasterySlotReward(string entryId, Card targetCard, string masteryId)
    {
        PendingRewardSession session = _getSession();
        PendingRewardEntry entry = session != null ? session.FindEntry(entryId) : null;
        if (entry == null || entry.rewardType != RewardType.MasterySlot)
        {
            return false;
        }

        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.deck == null || targetCard == null)
        {
            return false;
        }

        if (!player.deck.ApplyMastery(targetCard, masteryId))
        {
            return false;
        }

        session.RemoveEntry(entryId);
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_REWARD_CLAIM, 0.04f);

        if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            _saveGame?.Invoke();
        }

        _notifyNodeContextChanged?.Invoke();
        return true;
    }

    public void CloseNodeRewardAndShopPanels()
    {
        if (UIManager.instance == null)
        {
            return;
        }

        CardRewardPanel cardRewardPanel = UIManager.instance.GetUI<CardRewardPanel>(UIConstants.PANEL_CARD_REWARD);
        if (cardRewardPanel != null && cardRewardPanel.gameObject.activeSelf)
        {
            UIManager.instance.CloseUI(cardRewardPanel);
        }

        RelicRewardPanel relicRewardPanel = UIManager.instance.GetUI<RelicRewardPanel>(UIConstants.PANEL_RELIC_REWARD);
        if (relicRewardPanel != null && relicRewardPanel.gameObject.activeSelf)
        {
            UIManager.instance.CloseUI(relicRewardPanel);
        }

        RewardListUIHandler rewardListPanel = UIManager.instance.GetUI<RewardListUIHandler>(UIConstants.PANEL_REWARD_LIST);
        if (rewardListPanel != null && rewardListPanel.gameObject.activeSelf)
        {
            UIManager.instance.CloseUI(rewardListPanel);
        }

        ShopPanel shopPanel = UIManager.instance.GetUI<ShopPanel>(UIConstants.PANEL_SHOP_NPC);
        if (shopPanel != null && shopPanel.gameObject.activeSelf)
        {
            UIManager.instance.CloseUI(shopPanel);
        }
    }

    private void PreRollPendingEntries()
    {
        PendingRewardSession session = _getSession();
        if (session == null || session.entries == null || GameItemRewardManager.instance == null)
        {
            return;
        }

        int defaultChoiceCount = GetDefaultCardChoiceCount();
        for (int i = 0; i < session.entries.Count; i++)
        {
            PendingRewardEntry entry = session.entries[i];
            if (entry == null) continue;

            if (entry.rewardType == RewardType.CardChoice || entry.rewardType == RewardType.Card || entry.rewardType == RewardType.SpecificCard)
            {
                GameItemRewardManager.instance.ResolveOrRollCardsForEntry(entry, defaultChoiceCount);
            }
            else if (entry.rewardType == RewardType.Relic || entry.rewardType == RewardType.SpecificRelic)
            {
                GameItemRewardManager.instance.ResolveOrRollRelicForEntry(entry);
            }
            else if (entry.rewardType == RewardType.RelicChoice)
            {
                GameItemRewardManager.instance.ResolveOrRollRelicChoicesForEntry(entry, entry.amount > 0 ? entry.amount : 3);
            }
        }
    }
}
