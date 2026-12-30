using GameItem.Types;
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 다이얼로그 시스템에서 발생하는 게임플레이 액션(보상, 회복, 전투, 카드/유물 조작 등)을 전담 실행하는 컨트롤러입니다.
/// L4 UI 계층인 DialogueManager로부터 게임플레이 조작 책임을 분리합니다.
/// </summary>
public class DialogueActionExecutor
{
    private Player GetPlayer() => GameSceneManager.instance != null ? GameSceneManager.instance.player : null;

    #region Gold Control

    public int GetGold()
    {
        var p = GetPlayer();
        return (p != null && p.playerStat != null) ? p.playerStat.InGameCurrencyGold : 0;
    }

    public void ConsumeGold(int amount)
    {
        var p = GetPlayer();
        if (p != null && p.playerStat != null)
        {
            p.playerStat.InGameCurrencyGold = Mathf.Max(0, GetGold() - amount);
        }
    }

    public void AddGold(int amount)
    {
        var p = GetPlayer();
        if (p != null && p.playerStat != null)
        {
            p.playerStat.InGameCurrencyGold += amount;
        }
    }

    #endregion

    #region Card Control

    public int GetCardCount()
    {
        var p = GetPlayer();
        return (p != null && p.deck != null) ? p.deck.GetCards().Count : 0;
    }

    public string GetCardNameAt(int index)
    {
        var p = GetPlayer();
        if (p != null && p.deck != null)
        {
            var cards = p.deck.GetCards();
            if (index >= 0 && index < cards.Count)
            {
                return cards[index].cardName;
            }
        }
        return string.Empty;
    }

    public void AddCard(string cardName)
    {
        var p = GetPlayer();
        if (ModLoader.Instance != null && p != null && p.deck != null)
        {
            if (ModLoader.Instance.CardDatabase.TryGetValue(cardName, out CardData cardData))
            {
                p.deck.AddCard(cardData);
                Debug.Log($"[DialogueActionExecutor] 덱에 '{cardName}' 카드가 추가되었습니다.");
            }
            else
            {
                Debug.LogError($"[DialogueActionExecutor] 카드 데이터베이스에서 '{cardName}' 카드를 찾을 수 없습니다.");
            }
        }
    }

    public void RemoveCardAt(int index)
    {
        var p = GetPlayer();
        if (p != null && p.deck != null)
        {
            var cards = p.deck.GetCards();
            if (index >= 0 && index < cards.Count)
            {
                p.deck.RemoveCard(cards[index].runtimeID);
                Debug.Log($"[DialogueActionExecutor] index {index} 번의 카드가 제거되었습니다.");
            }
        }
    }

    public bool HasUpgradableCard()
    {
        var p = GetPlayer();
        if (p == null || p.deck == null) return false;
        var cards = p.deck.GetCards();
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i] != null && cards[i].CanUpgrade)
            {
                return true;
            }
        }
        return false;
    }

    #endregion

    #region Relic Control

    public int GetRelicCount()
    {
        var p = GetPlayer();
        return (p != null && p.relicManager != null) ? p.relicManager.GetRelics().Count : 0;
    }

    public string GetRelicNameAt(int index)
    {
        var p = GetPlayer();
        if (p != null && p.relicManager != null)
        {
            var relics = p.relicManager.GetRelics();
            if (index >= 0 && index < relics.Count)
            {
                return relics[index].Data.relicName;
            }
        }
        return string.Empty;
    }

    public void RemoveRelicAt(int index)
    {
        var p = GetPlayer();
        if (p != null && p.relicManager != null)
        {
            var relics = p.relicManager.GetRelics();
            if (index >= 0 && index < relics.Count)
            {
                string removedRelicName = relics[index].Data != null ? relics[index].Data.relicName : string.Empty;
                p.RemoveRelic(removedRelicName);
                Debug.Log($"[DialogueActionExecutor] index {index} 번의 유물('{removedRelicName}')이 제거되었습니다.");
            }
        }
    }

    public void RemoveRelicByName(string relicName)
    {
        var p = GetPlayer();
        if (p != null)
        {
            p.RemoveRelic(relicName);
            Debug.Log($"[DialogueActionExecutor] 유물 '{relicName}'이 제거되었습니다.");
        }
    }

    public bool HasRelic(string relicName)
    {
        var p = GetPlayer();
        if (p != null && p.relicManager != null)
        {
            foreach (var relic in p.relicManager.GetRelics())
            {
                if (relic != null && relic.Data != null && relic.Data.relicName == relicName)
                {
                    return true;
                }
            }
        }
        return false;
    }

    #endregion

    #region Health Control

    public int GetCurrentHealth()
    {
        var p = GetPlayer();
        return (p != null && p.character != null) ? (int)p.character.curHealth : 0;
    }

    public int GetMaxHealth()
    {
        var p = GetPlayer();
        return (p != null && p.character != null && p.character.curCharacterStat != null)
            ? (int)p.character.curCharacterStat.maxHealth
            : 0;
    }

    public void HealPlayer(int amount)
    {
        var p = GetPlayer();
        var character = p != null ? p.character : null;
        if (character != null)
        {
            character.TakeHeal(new EventStructs.HealInfo(null, character, amount, EventStructs.HealFlag.Normal));
        }
    }

    public void DamagePlayer(int amount)
    {
        var p = GetPlayer();
        var character = p != null ? p.character : null;
        if (character != null)
        {
            character.curHealth = Mathf.Max(1f, character.curHealth - amount);
        }
    }

    public void ModifyMaxHealth(int amount)
    {
        var p = GetPlayer();
        var character = p != null ? p.character : null;
        if (character != null && character.curCharacterStat != null)
        {
            character.ModifyBaseMaxHealth(amount);
        }
    }

    public void HealWithOverhealToMaxHealth(int healAmount, float overhealRatio)
    {
        var p = GetPlayer();
        var character = p != null ? p.character : null;
        if (character == null || character.curCharacterStat == null || healAmount <= 0) return;

        float curHp = character.curHealth;
        float maxHp = character.curCharacterStat.maxHealth;
        float missingHp = Mathf.Max(0f, maxHp - curHp);
        float actualHeal = Mathf.Min(healAmount, missingHp);
        float overheal = Mathf.Max(0f, healAmount - missingHp);

        if (actualHeal > 0f)
        {
            character.TakeHeal(new EventStructs.HealInfo(null, character, Mathf.RoundToInt(actualHeal), EventStructs.HealFlag.Normal));
        }

        int bonusMaxHp = Mathf.RoundToInt(overheal * Mathf.Clamp01(overhealRatio));
        if (bonusMaxHp > 0)
        {
            character.ModifyBaseMaxHealth(bonusMaxHp);
            character.curHealth = Mathf.Min(character.curCharacterStat.maxHealth, character.curHealth + bonusMaxHp);
        }
    }

    #endregion

    #region Battle & Map Progression

    public void StartBattle(string battleName)
    {
        if (!string.IsNullOrEmpty(battleName) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.BattleDatabase != null &&
            ModLoader.Instance.BattleDatabase.TryGetValue(battleName, out BattleData battleData))
        {
            if (RunManager.instance != null)
            {
                RunManager.instance.SpawnMonsterInBattleNodeData(battleData);
            }
        }
        else
        {
            Debug.LogError($"[DialogueActionExecutor] ModLoader.BattleDatabase에서 전투 데이터를 찾을 수 없습니다: {battleName}");
        }
    }

    public void RevealAllNodes()
    {
        if (RunManager.instance != null && RunManager.instance.exploreMapManager != null)
        {
            RunManager.instance.exploreMapManager.RevealAllNodes();
        }

        if (UIManager.instance != null)
        {
            ExploreMapUI mapUI = UIManager.instance.GetUI<ExploreMapUI>(UIConstants.PANEL_EXPLORE_MAP);
            if (mapUI != null && mapUI.gameObject.activeSelf)
            {
                mapUI.RefreshMapVisuals();
            }
        }
    }

    public void SpawnReward(string rewardTypeStr, string rarityStr, Vector3 spawnPos)
    {
        if (RunManager.instance == null)
        {
            Debug.LogError("[DialogueActionExecutor] RunManager.instance가 존재하지 않습니다.");
            return;
        }

        string safeType = rewardTypeStr ?? string.Empty;
        string safeRarity = rarityStr ?? string.Empty;

        RewardType rType = RewardType.CardChoice;
        if (safeType.Equals("relic", StringComparison.OrdinalIgnoreCase))
        {
            rType = RewardType.Relic;
        }
        else if (safeType.Equals("gold", StringComparison.OrdinalIgnoreCase))
        {
            rType = RewardType.Gold;
        }
        else if (safeType.Equals("memory", StringComparison.OrdinalIgnoreCase) ||
                 safeType.Equals("memorysharp", StringComparison.OrdinalIgnoreCase) ||
                 safeType.Equals("shard", StringComparison.OrdinalIgnoreCase))
        {
            rType = RewardType.MemorySharp;
        }

        if (rType == RewardType.Gold || rType == RewardType.MemorySharp)
        {
            int parsedAmount = int.TryParse(safeRarity, out int numericValue) && numericValue > 0 ? numericValue : 50;
            RunManager.instance.AddSingleRewardToSession(rType, string.Empty, parsedAmount);

            if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
            {
                RunManager.instance.SaveGame();
            }

            if (DialogueManager.Instance == null || !DialogueManager.Instance.IsDialogueActive)
            {
                RunManager.instance.OpenPendingRewardUI();
            }
            else
            {
                DialogueManager.Instance.MarkRewardSpawnedDuringDialogue();
            }
            return;
        }

        // 1. 전달받은 rarityStr 자체가 ModLoader의 DropTableDatabase에 등록된 테이블 ID라면 직접 우선 사용
        string dropTableID = null;
        if (!string.IsNullOrEmpty(safeRarity) && ModLoader.Instance != null && ModLoader.Instance.DropTableDatabase != null &&
            ModLoader.Instance.DropTableDatabase.ContainsKey(safeRarity))
        {
            dropTableID = safeRarity;
        }
        else
        {
            // 2. 기본 희귀도 매핑 (폴백)
            if (rType == RewardType.Relic)
            {
                dropTableID = "Default_Relic_Table";
                if (safeRarity.Equals("rare", StringComparison.OrdinalIgnoreCase))
                {
                    dropTableID = "Rare_Relic_Table";
                }
                else if (safeRarity.Equals("unique", StringComparison.OrdinalIgnoreCase))
                {
                    dropTableID = "Unique_Relic_Table";
                }
                else if (safeRarity.Equals("boss", StringComparison.OrdinalIgnoreCase))
                {
                    dropTableID = "Boss_Relic_Table";
                }
            }
            else
            {
                dropTableID = "Default_Card_Table";
                if (safeRarity.Equals("rare", StringComparison.OrdinalIgnoreCase))
                {
                    dropTableID = "Rare_Card_Table";
                }
                else if (safeRarity.Equals("unique", StringComparison.OrdinalIgnoreCase))
                {
                    dropTableID = "Unique_Card_Table";
                }
            }
        }

        RunManager.instance.AddSingleRewardToSession(rType, dropTableID, 1);

        if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            RunManager.instance.SaveGame();
        }

        if (DialogueManager.Instance == null || !DialogueManager.Instance.IsDialogueActive)
        {
            RunManager.instance.OpenPendingRewardUI();
        }
        else
        {
            DialogueManager.Instance.MarkRewardSpawnedDuringDialogue();
        }
    }

    #endregion

    #region Interactable Operations

    public void OpenShop(InteractableObject activeInteractable)
    {
        if (activeInteractable is ShopNPC shopNPC)
        {
            shopNPC.OpenShopDirectly();
        }
        else
        {
            Debug.LogWarning("[DialogueActionExecutor] ActiveInteractable이 ShopNPC가 아닙니다.");
        }
    }

    public void OpenRestore(InteractableObject activeInteractable)
    {
        if (activeInteractable is RestoreBonfire restoreBonfire)
        {
            restoreBonfire.OpenRestoreDirectly();
        }
        else
        {
            Debug.LogWarning("[DialogueActionExecutor] ActiveInteractable이 RestoreBonfire가 아닙니다.");
        }
    }

    public void MarkActiveInteractableUsed(InteractableObject activeInteractable)
    {
        if (activeInteractable != null)
        {
            activeInteractable.MarkAsUsed();
        }

        if (RunManager.instance != null)
        {
            ExploreNode currentNode = RunManager.instance.currentExploreNode;
            if (currentNode != null && currentNode.encounterData != null && currentNode.encounterData.extraEncountType != ExtraEncountType.None)
            {
                currentNode.isExtraInteractableUsed = true;
            }
            RunManager.instance.MarkCurrentNodeCompleted(saveIfInDungeon: true, notify: true);
        }
    }

    public void OpenChest(InteractableObject activeInteractable)
    {
        if (activeInteractable is RewardChest rewardChest)
        {
            rewardChest.OpenChestDirectly();
        }
        else
        {
            Debug.LogWarning("[DialogueActionExecutor] ActiveInteractable이 RewardChest가 아닙니다.");
        }
    }

    #endregion

    #region Narrative Progress Flags & Dynamic Conditions

    public bool GetFlag(string flagId)
    {
        bool defaultVal = false;
        if (!string.IsNullOrWhiteSpace(flagId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.NarrativeFlagDatabase != null &&
            ModLoader.Instance.NarrativeFlagDatabase.TryGetValue(flagId.Trim(), out NarrativeFlagData def) &&
            def != null)
        {
            defaultVal = def.defaultBoolValue;
        }

        var p = GetPlayer();
        return (p != null && p.narrativeProgress != null)
            ? p.narrativeProgress.GetBoolFlag(flagId, defaultVal)
            : defaultVal;
    }

    private static int GetFlagIntDefaultValue(string flagId)
    {
        if (!string.IsNullOrWhiteSpace(flagId) &&
            ModLoader.Instance != null &&
            ModLoader.Instance.NarrativeFlagDatabase != null &&
            ModLoader.Instance.NarrativeFlagDatabase.TryGetValue(flagId.Trim(), out NarrativeFlagData def) &&
            def != null)
        {
            return def.defaultIntValue;
        }
        return 0;
    }

    public bool SetFlag(string flagId, bool value = true)
    {
        if (string.IsNullOrWhiteSpace(flagId)) return false;
        var p = GetPlayer();
        if (p != null && p.narrativeProgress != null)
        {
            p.narrativeProgress.SetBoolFlag(flagId, value);
            return true;
        }
        return false;
    }

    public int GetFlagInt(string flagId)
    {
        int defaultVal = GetFlagIntDefaultValue(flagId);
        var p = GetPlayer();
        return (p != null && p.narrativeProgress != null)
            ? p.narrativeProgress.GetIntFlag(flagId, defaultVal)
            : defaultVal;
    }

    public bool SetFlagInt(string flagId, int value)
    {
        if (string.IsNullOrWhiteSpace(flagId)) return false;
        var p = GetPlayer();
        if (p != null && p.narrativeProgress != null)
        {
            p.narrativeProgress.SetIntFlag(flagId, value);
            return true;
        }
        return false;
    }

    public int AddFlagInt(string flagId, int delta = 1)
    {
        return TryAddFlagInt(flagId, delta, out int nextValue) ? nextValue : 0;
    }

    public bool TryAddFlagInt(string flagId, int delta, out int nextValue)
    {
        nextValue = 0;
        if (string.IsNullOrWhiteSpace(flagId)) return false;
        var p = GetPlayer();
        if (p != null && p.narrativeProgress != null)
        {
            int defaultVal = GetFlagIntDefaultValue(flagId);
            nextValue = p.narrativeProgress.AddIntFlag(flagId, delta, defaultVal);
            return true;
        }
        return false;
    }

    public bool HasSeenDialogue(string dialogueId)
    {
        var p = GetPlayer();
        return p != null && p.narrativeProgress != null && p.narrativeProgress.HasSeenDialogue(dialogueId);
    }

    public bool MarkDialogueSeen(string dialogueId)
    {
        var p = GetPlayer();
        if (p != null && p.narrativeProgress != null)
        {
            return p.narrativeProgress.MarkDialogueSeen(dialogueId);
        }
        return false;
    }

    public bool QueryCondition(
        string queryKey,
        string targetId = "",
        string op = "==",
        string compareValue = "",
        InteractableObject activeInteractable = null)
    {
        NarrativeRuntimeConditions.EnsureRegistered();
        var context = new NarrativeConditionContext
        {
            InteractableId = (activeInteractable != null && activeInteractable.InteractableData != null)
                ? activeInteractable.InteractableData.interactableID
                : string.Empty,
            IsInteractableUsed = activeInteractable != null && activeInteractable.IsUsed
        };
        return NarrativePredicateApi.EvaluateDynamicQueryString(queryKey, targetId, op, compareValue, context);
    }

    public bool ApplyRouteCompletionFlags(DialogueRouteData route)
    {
        if (route == null || route.onCompleteSetFlags == null || route.onCompleteSetFlags.Count == 0)
        {
            return false;
        }

        var p = GetPlayer();
        if (p == null || p.narrativeProgress == null)
        {
            return false;
        }

        IReadOnlyDictionary<string, NarrativeFlagData> flagDefs = ModLoader.Instance != null
            ? ModLoader.Instance.NarrativeFlagDatabase
            : null;
        return DialogueRouter.ApplyFlagMutations(route.onCompleteSetFlags, p.narrativeProgress, flagDefs);
    }

    #endregion
}
