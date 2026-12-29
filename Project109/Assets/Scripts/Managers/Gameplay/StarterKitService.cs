using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 시작 무장(StarterKit)의 안전한 폴백 결정, 장착 적용, 기억의 조각 해금 경제 로직을 전담하는 도메인 서비스입니다.
/// </summary>
public static class StarterKitService
{
    /// <summary>
    /// 새 던전 런 입장 시 지급하는 기본 시작 골드입니다.
    /// </summary>
    public const int DefaultRunStartGold = 100;

    /// <summary>
    /// 현재 장착된 시작 무장을 기준으로 던전 입장 시 지급할 시작 골드를 계산합니다. (기본값 100G)
    /// </summary>
    public static int ResolveRunStartGold(Player player, IReadOnlyDictionary<string, StarterKitData> starterKitDb = null)
    {
        IReadOnlyDictionary<string, StarterKitData> effectiveDb =
            starterKitDb ?? (ModLoader.Instance != null ? ModLoader.Instance.StarterKitDatabase : null);

        string kitId = player != null && !string.IsNullOrEmpty(player.selectedStarterKitId)
            ? player.selectedStarterKitId
            : "warrior_starter";

        if (effectiveDb != null && effectiveDb.TryGetValue(kitId, out StarterKitData kitData) && kitData != null && kitData.startGold > 0)
        {
            return kitData.startGold;
        }

        return DefaultRunStartGold;
    }

    /// <summary>
    /// 저장된 키트 ID가 현재 로드된 데이터베이스에 없을 경우 기본 해금 키트로 안전하게 폴백합니다.
    /// </summary>
    public static string ResolveSafeStarterKitId(string savedKitId, IReadOnlyDictionary<string, StarterKitData> starterKitDb)
    {
        if (starterKitDb == null || starterKitDb.Count == 0)
        {
            return !string.IsNullOrEmpty(savedKitId) ? savedKitId : "warrior_starter";
        }

        if (!string.IsNullOrEmpty(savedKitId) && starterKitDb.ContainsKey(savedKitId))
        {
            return savedKitId;
        }

        StarterKitData bestDefault = null;
        StarterKitData firstAny = null;
        foreach (StarterKitData kit in starterKitDb.Values)
        {
            if (kit == null || string.IsNullOrEmpty(kit.loadoutId)) continue;
            if (firstAny == null || kit.sortOrder < firstAny.sortOrder)
            {
                firstAny = kit;
            }
            if ((kit.isDefaultUnlocked || kit.unlockShardCost <= 0) &&
                (bestDefault == null || kit.sortOrder < bestDefault.sortOrder))
            {
                bestDefault = kit;
            }
        }

        if (bestDefault != null) return bestDefault.loadoutId;
        if (firstAny != null) return firstAny.loadoutId;
        return "warrior_starter";
    }

    /// <summary>
    /// 지정된 시작 키트(무장)를 플레이어에게 적용합니다. 기억의 조각(MemorySharp)은 유지됩니다.
    /// </summary>
    public static bool ApplyStarterKit(Player player, StarterKitData kitData, bool resetGold = true)
    {
        if (player == null || player.character == null || kitData == null) return false;

        player.selectedStarterKitId = kitData.loadoutId;
        player.CurrentWeaponClass = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(kitData.weaponClass);

        CharacterStat initialStat = null;
        CharacterStat existingBaseStat = player.character.baseCharacterStat ?? player.character.curCharacterStat;
        if (kitData.characterStat != null)
        {
            initialStat = SaveSystem.CloneCharacterStat(kitData.characterStat);
        }
        else if (existingBaseStat != null && existingBaseStat.maxHealth > 0f)
        {
            initialStat = SaveSystem.CloneCharacterStat(existingBaseStat);
        }
        else
        {
            initialStat = new CharacterStat
            {
                maxHealth = 100,
                maxStamina = 12,
                staminaRegenPerSecond = 4,
                moveStaminaCost = CharacterStat.DefaultMoveStaminaCost,
            };
        }

        player.character.InitializeStat(initialStat);

        // 재화(은신처 기본 골드 0 초기화, 기억의 조각은 보존) 및 기본 드로우 수 반영
        // 던전 시작 골드(100G)는 던전 입장(새 런 시작) 시점에 별도 지급한다.
        if (player.playerStat != null)
        {
            player.playerStat.ResetSessionDefaults();
            if (resetGold)
            {
                player.playerStat.InGameCurrencyGold = 0;
            }

            player.playerStat.BaseDrawCount = kitData.baseDrawCount > 0 ? kitData.baseDrawCount : 5;
        }

        // 시작 카드 덱 초기화
        if (player.deck != null)
        {
            player.deck.Clear();
            if (kitData.startCards != null)
            {
                foreach (string cardId in kitData.startCards)
                {
                    if (ModLoader.Instance != null && ModLoader.Instance.CardDatabase != null &&
                        ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData cardData))
                    {
                        player.deck.AddCard(cardData);
                    }
                    else
                    {
                        Debug.LogWarning($"[StarterKitService] 시작 카드 '{cardId}'를 CardDatabase에서 찾을 수 없습니다.");
                    }
                }
            }
            player.deck.RequestAllCardRefresh();
        }

        // 시작 유물 초기화
        if (player.relicManager != null)
        {
            player.relicManager.ClearRelics();
            if (player.playerStat != null)
            {
                player.playerStat.BattleMapLockBypassCount = 0;
            }
            if (kitData.startRelics != null)
            {
                foreach (string relicId in kitData.startRelics)
                {
                    player.AddRelic(relicId);
                }
            }
        }
        else if (player.playerStat != null)
        {
            player.playerStat.BattleMapLockBypassCount = 0;
        }

        // 시작 유물의 최대 체력 보너스가 적용된 최종 maxHealth 기준으로 체력을 최대치 회복
        player.character.curHealth = player.character.maxHealth;

        Debug.Log($"[StarterKitService] 시작 키트 적용 완료 (키트: '{kitData.loadoutId}', 체력: {initialStat.maxHealth}, 스태미나: {initialStat.maxStamina}, 이동 비용: {initialStat.moveStaminaCost}).");
        return true;
    }

    /// <summary>
    /// 이미 해금된 시작 키트를 은신처 등에서 장착합니다.
    /// </summary>
    public static bool TryEquipStarterKit(Player player, StarterKitData kitData)
    {
        if (player == null || kitData == null) return false;
        if (!player.IsStarterKitUnlocked(kitData)) return false;

        bool applied = ApplyStarterKit(player, kitData, resetGold: true);
        if (applied && GameSceneManager.instance != null && !GameSceneManager.instance.isInDungeon)
        {
            int slot = GameSceneManager.instance.currentSaveSlot;
            if (SaveSystem.HasSaveData(slot))
            {
                SaveSystem.SaveGame(null, slot);
            }
        }

        return applied;
    }

    /// <summary>
    /// 잠긴 시작 키트를 기억의 조각으로 해금한 뒤 즉시 장착합니다.
    /// </summary>
    public static bool TryUnlockAndEquipStarterKit(Player player, StarterKitData kitData, out string failReason)
    {
        failReason = string.Empty;
        if (player == null || kitData == null)
        {
            failReason = "플레이어 또는 무장 데이터가 유효하지 않습니다.";
            return false;
        }

        if (player.IsStarterKitUnlocked(kitData))
        {
            return TryEquipStarterKit(player, kitData);
        }

        int cost = Mathf.Max(0, kitData.unlockShardCost);
        int currentShards = player.playerStat != null ? player.playerStat.InGameCurrencyMemorySharp : 0;
        if (player.playerStat == null || currentShards < cost)
        {
            failReason = $"기억의 조각이 부족합니다. (필요: {cost}, 보유: {currentShards})";
            return false;
        }

        player.playerStat.InGameCurrencyMemorySharp -= cost;
        player.UnlockStarterKit(kitData.loadoutId);

        bool applied = ApplyStarterKit(player, kitData, resetGold: true);
        if (applied && GameSceneManager.instance != null && !GameSceneManager.instance.isInDungeon)
        {
            SaveSystem.SaveGame(null, GameSceneManager.instance.currentSaveSlot);
        }

        return applied;
    }
}
