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
    private bool _hasDismissedPendingRewardUI;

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

    public bool CanReopenPendingRewards => HasPendingRewards && _hasDismissedPendingRewardUI;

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
        _hasDismissedPendingRewardUI = false;
        if (notify)
        {
            _notifyNodeContextChanged?.Invoke();
        }
    }

    public void NotifyPendingRewardUIClosed()
    {
        _hasDismissedPendingRewardUI = HasPendingRewards;
        _notifyNodeContextChanged?.Invoke();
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
        _hasDismissedPendingRewardUI = false;
        _notifyNodeContextChanged?.Invoke();
    }

    public void PopulateBattleVictoryRewards(int bonusGold = 0, BattleData battleData = null)
    {
        PendingRewardSession session = _getOrCreateSession();
        ExploreNode currentExploreNode = _getCurrentNode();
        BattleData resolvedBattleData = battleData ?? ResolveBattleDataForNode(currentExploreNode);

        int totalGold = 0;
        int baseMemorySharp = 0;
        int defaultCardChoiceDraws = 0;
        int eliteCardChoiceDraws = 0;
        int bossCardChoiceDraws = 0;
        bool grantRareCardChoice = false;
        bool grantRelic = false;
        bool grantBossRelicChoice = false;

        // 비전투 노드(Secret 등)에서 이벤트 전투(dm:StartBattle)로 승리한 경우에도
        // BattleData.encountType(기본 Battle) 기준으로 현행 조우 기본 보상 공식을 유지한다.
        EncountType effectiveEncountType = EncountType.Battle;
        bool applyNodeExtraReward = false;
        if (currentExploreNode != null && currentExploreNode.encounterData != null)
        {
            if (currentExploreNode.encounterData.encountType.IsCombat())
            {
                effectiveEncountType = currentExploreNode.encounterData.encountType;
                applyNodeExtraReward = true;
            }
            else if (resolvedBattleData != null &&
                     !string.IsNullOrWhiteSpace(resolvedBattleData.encountType) &&
                     Enum.TryParse(resolvedBattleData.encountType, ignoreCase: true, out EncountType parsedBattleEncount) &&
                     parsedBattleEncount.IsCombat())
            {
                effectiveEncountType = parsedBattleEncount;
            }
        }

        switch (effectiveEncountType)
        {
            case EncountType.Battle:
                totalGold = 60;
                baseMemorySharp = 2;
                defaultCardChoiceDraws = 1;
                if (applyNodeExtraReward)
                {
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
                        totalGold += RollRewardRange(100, 151);
                    }
                }
                break;

            case EncountType.Elite:
                totalGold = 80;
                baseMemorySharp = 5;
                // 엘리트 전투: 엘리트 티어 카드 4택 2회 (각각 스킵 가능) + 희귀 이상 유물 확정 보장
                eliteCardChoiceDraws = 2;
                session.AddRelicReward("Rare_Relic_Table");
                break;

            case EncountType.Boss:
                totalGold = 150;
                baseMemorySharp = 10;
                // 보스 전투: 보스 최상위(Unique) 확정 카드 4택 1회 + 일반 카드 4택 1회 + 보스 유물 3택 혼합(보스 2 + 희귀 이상 1)
                bossCardChoiceDraws = 1;
                defaultCardChoiceDraws = 1;
                grantBossRelicChoice = true;
                break;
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
        for (int drawIndex = 0; drawIndex < bossCardChoiceDraws; drawIndex++)
        {
            session.AddCardChoiceReward("Boss_Card_Table", cardChoiceCount);
        }
        for (int drawIndex = 0; drawIndex < eliteCardChoiceDraws; drawIndex++)
        {
            session.AddCardChoiceReward("Elite_Card_Table", cardChoiceCount);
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

        // [64] BattleData.rewards는 기본 조우 보상 공식에 합산(Additive)되는 추가 보너스로 적용
        if (resolvedBattleData != null && resolvedBattleData.rewards != null && resolvedBattleData.rewards.Count > 0)
        {
            AppendRewardItemConfigs(session, resolvedBattleData.rewards, bonusGold: 0);
        }

        PreRollPendingEntries();
        _hasDismissedPendingRewardUI = false;
        _notifyNodeContextChanged?.Invoke();
    }

    public void PopulateRewardDataToSession(RewardData rewardData, int bonusGold = 0)
    {
        PendingRewardSession session = _getOrCreateSession();
        ExploreNode currentExploreNode = _getCurrentNode();

        if (rewardData != null && rewardData.rewards != null && rewardData.rewards.Count > 0)
        {
            AppendRewardItemConfigs(session, rewardData.rewards, bonusGold);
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
        _hasDismissedPendingRewardUI = false;
        _notifyNodeContextChanged?.Invoke();
    }

    private static BattleData ResolveBattleDataForNode(ExploreNode node)
    {
        if (node == null || node.encounterData == null || string.IsNullOrEmpty(node.encounterData.battleDataId))
        {
            return null;
        }

        if (ModLoader.Instance != null &&
            ModLoader.Instance.BattleDatabase != null &&
            ModLoader.Instance.BattleDatabase.TryGetValue(node.encounterData.battleDataId, out BattleData battleData))
        {
            return battleData;
        }

        return null;
    }

    private void AppendRewardItemConfigs(PendingRewardSession session, List<RewardItemConfig> rewardConfigs, int bonusGold)
    {
        if (session == null || rewardConfigs == null || rewardConfigs.Count == 0)
        {
            if (session != null && bonusGold > 0)
            {
                session.AddGoldReward(bonusGold);
            }
            return;
        }

        int remainingBonusGold = bonusGold;
        for (int i = 0; i < rewardConfigs.Count; i++)
        {
            RewardItemConfig rewardConfig = rewardConfigs[i];
            if (rewardConfig == null) continue;

            int value = 0;
            if (rewardConfig.minValue > 0 || rewardConfig.maxValue > 0)
            {
                int minVal = Mathf.Max(0, rewardConfig.minValue);
                int maxVal = Mathf.Max(minVal, rewardConfig.maxValue);
                value = RollRewardRange(minVal, maxVal + 1);
            }

            RewardType normalizedType = rewardConfig.rewardType == RewardType.Card
                ? RewardType.CardChoice
                : rewardConfig.rewardType;

            switch (normalizedType)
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

                case RewardType.RelicChoice:
                    session.AddRelicChoiceReward(
                        rewardConfig.referenceID,
                        value > 1 ? value : 3);
                    break;

                case RewardType.SpecificCard:
                    if (string.IsNullOrWhiteSpace(rewardConfig.referenceID))
                    {
                        Debug.LogWarning("[PendingRewardCoordinator] SpecificCard 보상 설정에 referenceID가 비어 있어 건너뜁니다.");
                        break;
                    }
                    session.AddEntry(RewardType.SpecificCard, rewardConfig.referenceID, 1);
                    break;

                case RewardType.SpecificRelic:
                    if (string.IsNullOrWhiteSpace(rewardConfig.referenceID))
                    {
                        Debug.LogWarning("[PendingRewardCoordinator] SpecificRelic 보상 설정에 referenceID가 비어 있어 건너뜁니다.");
                        break;
                    }
                    session.AddEntry(RewardType.SpecificRelic, rewardConfig.referenceID, 1);
                    break;
            }
        }

        if (remainingBonusGold > 0)
        {
            session.AddGoldReward(remainingBonusGold);
        }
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
        _hasDismissedPendingRewardUI = false;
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
            _hasDismissedPendingRewardUI = false;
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
        if (!session.HasPendingRewards)
        {
            _hasDismissedPendingRewardUI = false;
        }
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

    private int RollRewardRange(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;

        if (GameItemRewardManager.instance != null)
        {
            return GameItemRewardManager.instance.NextRewardRange(minInclusive, maxExclusive);
        }

        // GameItemRewardManager가 없는 단독 단위 테스트 환경에서도 전역 UnityEngine.Random 미오염 유지
        ExploreNode currentNode = _getCurrentNode();
        int fallbackSeed = currentNode != null && currentNode.encounterData != null && currentNode.encounterData.stageSeed != 0
            ? currentNode.encounterData.stageSeed
            : 1;
        System.Random fallbackRng = new System.Random(
            ExploreMapManager.DeriveSubSeed(fallbackSeed, unchecked(minInclusive ^ (maxExclusive << 8))));
        return fallbackRng.Next(minInclusive, maxExclusive);
    }
}
