using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// JSON 파일을 기반으로 게임 세션을 로컬 저장소에 저장하고 불러오는 시스템입니다.
/// </summary>
public static class SaveSystem
{
    // 저장 실패 시 호출자/UI가 감지할 수 있는 알림 이벤트 (slotIndex, errorMessage)
    public static event Action<int, string> OnSaveFailed;

    private static readonly System.Text.UTF8Encoding Utf8NoBom = new System.Text.UTF8Encoding(false);

    // 슬롯별 세이브 JSON 텍스트 메모리 캐시 (중복 디스크 I/O 제거 및 공유 객체 인메모리 오염 차단)
    private static readonly Dictionary<int, string> _saveJsonCache = new Dictionary<int, string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticCache()
    {
        _saveJsonCache.Clear();
        OnSaveFailed = null;
    }

    /// <summary>
    /// 특정 슬롯의 캐시된 세이브 데이터를 무효화합니다.
    /// </summary>
    public static void InvalidateCache(int slotIndex)
    {
        _saveJsonCache.Remove(slotIndex);
    }

    /// <summary>
    /// 모든 슬롯의 캐시된 세이브 데이터를 무효화합니다.
    /// </summary>
    public static void InvalidateAllCaches()
    {
        _saveJsonCache.Clear();
    }

    private static string GetSavePath(int slotIndex)
    {
        return Path.Combine(Application.persistentDataPath, $"save_{slotIndex}.json");
    }

    private static string GetBackupPath(int slotIndex)
    {
        return GetSavePath(slotIndex) + ".bak";
    }

    private static string GetTempPath(int slotIndex)
    {
        return GetSavePath(slotIndex) + ".tmp";
    }

    /// <summary>
    /// 특정 슬롯에 현재 세션 상태를 저장합니다. 실패 시 OnSaveFailed 이벤트를 발행합니다.
    /// </summary>
    public static void SaveGame(RunManager runManager, int slotIndex)
    {
        TrySaveGame(runManager, slotIndex, out _);
    }

    /// <summary>
    /// 특정 슬롯에 현재 세션 상태를 원자적으로 저장하고 성공 여부를 반환합니다.
    /// </summary>
    public static bool TrySaveGame(RunManager runManager, int slotIndex)
    {
        return TrySaveGame(runManager, slotIndex, out _);
    }

    /// <summary>
    /// 특정 슬롯에 현재 세션 상태를 원자적으로 저장하고 성공 여부 및 실패 사유를 반환합니다.
    /// </summary>
    public static bool TrySaveGame(RunManager runManager, int slotIndex, out string errorMessage)
    {
        errorMessage = null;
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null)
        {
            errorMessage = "GameSceneManager에 플레이어 정보가 없어 저장할 수 없습니다.";
            Debug.LogError($"[SaveSystem] {errorMessage}");
            OnSaveFailed?.Invoke(slotIndex, errorMessage);
            return false;
        }

        try
        {
            RunSaveData data = new RunSaveData
            {
                version = RunSaveData.CurrentVersion
            };
            data.isInDungeon = GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon;

            if (data.isInDungeon && runManager != null)
            {
                string resolvedMapName = LocationTypeRegistry.GetCanonicalKey(runManager.currentMapName);
                if (string.IsNullOrEmpty(resolvedMapName))
                {
                    if (runManager.currentStage != null && runManager.currentStage.currentMapData != null)
                    {
                        resolvedMapName = LocationTypeRegistry.GetCanonicalKey(runManager.currentStage.currentMapData.locationType);
                    }
                    else if (runManager.currentExploreNode != null && runManager.currentExploreNode.encounterData != null)
                    {
                        resolvedMapName = LocationTypeRegistry.GetCanonicalKey(runManager.currentExploreNode.encounterData.locationType);
                    }

                    if (string.IsNullOrEmpty(resolvedMapName))
                    {
                        resolvedMapName = LocationTypeRegistry.DefaultLocationKey;
                    }
                }

                data.currentMapName = resolvedMapName;
                data.currentStageLevel = runManager.currentStageLevel > 0 ? runManager.currentStageLevel : 1;
                data.currentExploreMapFloor = runManager.currentExploreMapFloor;

                if (runManager.exploreMapManager != null)
                {
                    data.exploreMapData = runManager.exploreMapManager.MapData;
                    data.runSeed = runManager.CurrentRunSeed != 0
                        ? runManager.CurrentRunSeed
                        : (data.exploreMapData != null ? data.exploreMapData.runSeed : 0);

                    if (runManager.currentExploreNode != null)
                    {
                        data.currentExploreNodeFloor = runManager.currentExploreNode.floor;
                        data.currentExploreNodeIndex = runManager.currentExploreNode.index;
                    }

                    if (runManager.beforeExploreNode != null)
                    {
                        data.beforeExploreNodeFloor = runManager.beforeExploreNode.floor;
                        data.beforeExploreNodeIndex = runManager.beforeExploreNode.index;
                    }
                }
                else
                {
                    data.runSeed = runManager.CurrentRunSeed;
                }

                data.rewardRollCount = GameItemRewardManager.instance != null
                    ? Mathf.Max(0, GameItemRewardManager.instance.RewardRollCount)
                    : 0;

                data.pendingRewards = runManager.ExportPendingRewardsForSave();
                data.activeShopState = runManager.ExportActiveShopStateForSave();
            }
            else
            {
                // 은신처(비던전) 상태인 경우 런 진행도 데이터 초기화 저장
                data.currentMapName = LocationTypeRegistry.DefaultLocationKey;
                data.currentStageLevel = 1;
                data.currentExploreMapFloor = 0;
                data.exploreMapData = null;
                data.runSeed = 0;
                data.rewardRollCount = 0;
                data.currentExploreNodeFloor = -1;
                data.currentExploreNodeIndex = -1;
                data.beforeExploreNodeFloor = -1;
                data.beforeExploreNodeIndex = -1;
                data.pendingRewards = new List<PendingRewardEntry>();
                data.activeShopState = null;
            }


            data.playerGold = player.playerStat != null ? player.playerStat.InGameCurrencyGold : 0;
            data.playerMemorySharp = player.playerStat != null ? player.playerStat.InGameCurrencyMemorySharp : 0;
            data.playerShopRerollCount = (data.isInDungeon && player.playerStat != null)
                ? Mathf.Max(0, player.playerStat.ShopRerollCount)
                : 0;
            data.playerShopCardRemovalCount = (data.isInDungeon && player.playerStat != null)
                ? Mathf.Max(0, player.playerStat.ShopCardRemovalCount)
                : 0;
            data.playerUpgradeRerollUsedCount = (data.isInDungeon && player.playerStat != null)
                ? Mathf.Max(0, player.playerStat.UpgradeRerollUsedCount)
                : 0;

            if (player.character != null)
            {
                CharacterStat permanentStat = player.character.baseCharacterStat ?? player.character.curCharacterStat;
                data.playerCurHealth = player.character.curHealth;
                data.playerCharacterStat = permanentStat;
            }

            // 플레이어 덱 저장 (인스턴스별 영속 runtimeId + cardId + appliedUpgradeId + 확정 동적 배율 appliedUpgradeRatio)
            if (player.deck != null)
            {
                foreach (var card in player.deck.GetCards())
                {
                    if (card == null || card.cardData == null) continue;

                    data.playerDeckCards.Add(new CardSaveEntry
                    {
                        runtimeId = card.runtimeID,
                        cardId = card.cardData.cardName,
                        appliedUpgradeId = card.appliedUpgradeId ?? string.Empty,
                        appliedUpgradeRatio = card.appliedUpgradeRatio
                    });
                }
            }

            // 플레이어 유물 및 카운터 상태 저장
            if (player.relicManager != null)
            {
                foreach (var relic in player.relicManager.GetRelics())
                {
                    if (relic == null || relic.Data == null) continue;
                    data.playerRelicStates.Add(new RelicSaveEntry
                    {
                        relicName = relic.Data.relicName,
                        counter = relic.Counter
                    });
                }
            }

            data.selectedStarterKitId = player.selectedStarterKitId;
            data.currentWeaponClass = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(player.CurrentWeaponClass);
            data.unlockedStarterKitIds = new List<string>(player.unlockedStarterKitIds);
            data.unlockedLoreKeys = new List<string>(player.unlockedLoreKeys);
            data.clearedWeaponClasses = new List<string>();
            foreach (string clearedClass in player.clearedWeaponClasses)
            {
                string canonical = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(clearedClass);
                if (!string.IsNullOrEmpty(canonical) && !GameItem.Types.WeaponClassRegistry.IsCommon(canonical))
                {
                    data.clearedWeaponClasses.Add(canonical);
                }
            }
            data.clearedWeaponClasses.Sort(StringComparer.Ordinal);

            if (player.narrativeProgress != null)
            {
                data.narrativeFlags = player.narrativeProgress.ExportFlagEntries();
                data.seenDialogueIds = player.narrativeProgress.ExportSeenDialogueIds();
            }
            else
            {
                data.narrativeFlags = new List<FlagSaveEntry>();
                data.seenDialogueIds = new List<string>();
            }

            data.activeModIds = new List<string>();
            if (ModLoader.Instance != null && ModLoader.Instance.LoadedModIds != null && ModLoader.Instance.LoadedModIds.Count > 0)
            {
                for (int i = 0; i < ModLoader.Instance.LoadedModIds.Count; i++)
                {
                    string modId = ModLoader.Instance.LoadedModIds[i];
                    if (!string.IsNullOrEmpty(modId))
                    {
                        data.activeModIds.Add(modId);
                    }
                }
            }
            else
            {
                data.activeModIds.Add("Core");
            }

            string json = JsonUtility.ToJson(data, true);
            string savePath = GetSavePath(slotIndex);
            WriteSaveFileAtomically(savePath, json);
            _saveJsonCache[slotIndex] = json;
            Debug.Log($"[SaveSystem] 게임 상태가 '{savePath}'에 원자적으로 저장되었습니다.");
            return true;
        }
        catch (Exception e)
        {
            errorMessage = e.Message;
            Debug.LogError($"[SaveSystem] 저장 중 예외 발생: {e.Message}");
            OnSaveFailed?.Invoke(slotIndex, errorMessage);
            return false;
        }
    }

    /// <summary>
    /// 임시 파일(.tmp)에 UTF-8로 기록 후 디스크 플러시(Flush(true))를 수행하고,
    /// 기존 파일이 유효하면 .bak 백업을 남기며 File.Replace로 원자적 교체합니다.
    /// 기존 주 파일이 손상된 경우 정상 .bak 백업을 손상 파일로 덮어쓰지 않으며,
    /// 예외 발생 시에도 원본 savePath를 절대 선삭제하지 않습니다.
    /// </summary>
    private static void WriteSaveFileAtomically(string savePath, string json)
    {
        string directory = Path.GetDirectoryName(savePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = savePath + ".tmp";
        string backupPath = savePath + ".bak";
        byte[] bytes = Utf8NoBom.GetBytes(json);

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(savePath))
            {
                // 손상된 구 주 파일이 정상 .bak 백업을 덮어쓰지 않도록 유효한 주 파일만 .bak으로 회전합니다.
                string destinationBackupPath = ShouldRotatePrimaryToBackup(savePath) ? backupPath : null;
                File.Replace(tempPath, savePath, destinationBackupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, savePath);
            }
        }
        catch
        {
            // 원본 savePath는 보존하고 잔여 임시 파일만 정리한 뒤 호출자에게 예외를 전파합니다.
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // 임시 파일 정리 실패는 원래 저장 예외를 덮지 않도록 무시
            }
            throw;
        }
    }

    private static bool ShouldRotatePrimaryToBackup(string savePath)
    {
        try
        {
            string existingJson = File.ReadAllText(savePath, Utf8NoBom);
            if (TryParseAndValidateSaveJson(existingJson, out _, out SaveLoadStatus status))
            {
                return true;
            }
            return status == SaveLoadStatus.NewerVersion;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 세이브 데이터에 기록된 모드·무기 키트·카드·유물·전투·이벤트·드롭테이블·맵 ID가
    /// 현재 로드된 모드 데이터베이스에 존재하는지 전수 검증합니다.
    /// </summary>
    public static SaveOrphanValidationResult ValidateSaveOrphans(
        RunSaveData data,
        IReadOnlyList<string> loadedModIds = null,
        IReadOnlyDictionary<string, CardData> cardDb = null,
        IReadOnlyDictionary<string, RelicData> relicDb = null,
        IReadOnlyDictionary<string, StarterKitData> starterKitDb = null,
        IReadOnlyDictionary<string, BattleData> battleDb = null,
        IReadOnlyDictionary<string, InteractableData> interactableDb = null,
        IReadOnlyDictionary<string, DropTableData> dropTableDb = null,
        Func<string, bool> mapExistsChecker = null)
    {
        var result = new SaveOrphanValidationResult();
        if (data == null) return result;

        IReadOnlyList<string> effectiveModIds = loadedModIds ?? (ModLoader.Instance != null ? ModLoader.Instance.LoadedModIds : null);
        IReadOnlyDictionary<string, CardData> effectiveCardDb = cardDb ?? (ModLoader.Instance != null ? ModLoader.Instance.CardDatabase : null);
        IReadOnlyDictionary<string, RelicData> effectiveRelicDb = relicDb ?? (ModLoader.Instance != null ? ModLoader.Instance.RelicDatabase : null);
        IReadOnlyDictionary<string, StarterKitData> effectiveStarterKitDb = starterKitDb ?? (ModLoader.Instance != null ? ModLoader.Instance.StarterKitDatabase : null);
        IReadOnlyDictionary<string, BattleData> effectiveBattleDb = battleDb ?? (ModLoader.Instance != null ? ModLoader.Instance.BattleDatabase : null);
        IReadOnlyDictionary<string, InteractableData> effectiveInteractableDb = interactableDb ?? (ModLoader.Instance != null ? ModLoader.Instance.InteractableDatabase : null);
        IReadOnlyDictionary<string, DropTableData> effectiveDropTableDb = dropTableDb ?? (ModLoader.Instance != null ? ModLoader.Instance.DropTableDatabase : null);

        if (mapExistsChecker == null && AssetCacheManager.instance != null && AssetCacheManager.instance.isLoadComplete)
        {
            mapExistsChecker = mapId => AssetCacheManager.instance.TryGetMap(mapId, out _);
        }

        // 1. 누락된 활성 모드 ID 수집
        if (data.activeModIds != null && effectiveModIds != null && effectiveModIds.Count > 0)
        {
            var loadedSet = new HashSet<string>(effectiveModIds, StringComparer.Ordinal);
            for (int i = 0; i < data.activeModIds.Count; i++)
            {
                string savedModId = data.activeModIds[i];
                if (!string.IsNullOrEmpty(savedModId) && !loadedSet.Contains(savedModId))
                {
                    AddUnique(result.MissingModIds, savedModId);
                }
            }
        }

        // 2. 선택된 시작 키트 및 현재 무기군(string 키) 검증
        if (!string.IsNullOrEmpty(data.selectedStarterKitId) &&
            effectiveStarterKitDb != null && effectiveStarterKitDb.Count > 0 &&
            !effectiveStarterKitDb.ContainsKey(data.selectedStarterKitId))
        {
            result.MissingStarterKitId = data.selectedStarterKitId;
        }

        if (!string.IsNullOrEmpty(data.currentWeaponClass) &&
            !GameItem.Types.WeaponClassRegistry.IsCommon(data.currentWeaponClass) &&
            GameItem.Types.WeaponClassRegistry.Count > 1 &&
            !GameItem.Types.WeaponClassRegistry.IsRegistered(data.currentWeaponClass))
        {
            result.MissingWeaponClass = data.currentWeaponClass;
        }

        // 3. 플레이어 덱 카드 및 1회 분기 강화 검증
        if (data.playerDeckCards != null && effectiveCardDb != null && effectiveCardDb.Count > 0)
        {
            for (int i = 0; i < data.playerDeckCards.Count; i++)
            {
                CardSaveEntry entry = data.playerDeckCards[i];
                if (entry == null || string.IsNullOrEmpty(entry.cardId)) continue;

                if (!effectiveCardDb.TryGetValue(entry.cardId, out CardData cardData) || cardData == null)
                {
                    AddUnique(result.MissingCardIds, entry.cardId);
                }
                else if (!string.IsNullOrEmpty(entry.appliedUpgradeId) &&
                         !IsValidAppliedUpgradeForCard(cardData, entry.appliedUpgradeId))
                {
                    AddUnique(result.MissingUpgradeIds, $"{entry.cardId}:{entry.appliedUpgradeId}");
                }
            }
        }

        // 4. 플레이어 보유 유물 검증
        if (effectiveRelicDb != null && effectiveRelicDb.Count > 0 && data.playerRelicStates != null)
        {
            for (int i = 0; i < data.playerRelicStates.Count; i++)
            {
                RelicSaveEntry relicEntry = data.playerRelicStates[i];
                if (relicEntry != null && !string.IsNullOrEmpty(relicEntry.relicName) && !effectiveRelicDb.ContainsKey(relicEntry.relicName))
                {
                    AddUnique(result.MissingRelicIds, relicEntry.relicName);
                }
            }
        }

        // 5. 던전 진행 중 데이터(탐험 맵, 미수령 보상, 활성 상점) 검증
        if (data.isInDungeon)
        {
            if (!string.IsNullOrWhiteSpace(data.currentMapName) &&
                !LocationTypeRegistry.IsRegistered(data.currentMapName))
            {
                AddUnique(result.MissingLocationIds, LocationTypeRegistry.GetCanonicalKey(data.currentMapName));
            }

            if (data.exploreMapData != null && data.exploreMapData.floors != null)
            {
                for (int f = 0; f < data.exploreMapData.floors.Count; f++)
                {
                    ExploreFloorData floorData = data.exploreMapData.floors[f];
                    if (floorData == null || floorData.nodes == null) continue;

                    for (int n = 0; n < floorData.nodes.Count; n++)
                    {
                        ExploreNode node = floorData.nodes[n];
                        if (node == null || node.encounterData == null) continue;

                        string nodeLocation = node.encounterData.locationType;
                        if (!string.IsNullOrWhiteSpace(nodeLocation) &&
                            !LocationTypeRegistry.IsRegistered(nodeLocation))
                        {
                            AddUnique(result.MissingLocationIds, LocationTypeRegistry.GetCanonicalKey(nodeLocation));
                        }

                        string battleId = node.encounterData.battleDataId;
                        if (!string.IsNullOrEmpty(battleId) &&
                            effectiveBattleDb != null && effectiveBattleDb.Count > 0 &&
                            !effectiveBattleDb.ContainsKey(battleId))
                        {
                            AddUnique(result.MissingBattleIds, battleId);
                        }

                        string interactableId = node.encounterData.interactableDataId;
                        if (!string.IsNullOrEmpty(interactableId) &&
                            !string.Equals(interactableId, "Reward_Chest_Data", StringComparison.Ordinal) &&
                            !string.Equals(interactableId, "Shop_NPC_Data", StringComparison.Ordinal) &&
                            effectiveInteractableDb != null && effectiveInteractableDb.Count > 0 &&
                            !effectiveInteractableDb.ContainsKey(interactableId))
                        {
                            AddUnique(result.MissingInteractableIds, interactableId);
                        }

                        string mapId = node.encounterData.mapDataId;
                        if (!string.IsNullOrEmpty(mapId) && mapExistsChecker != null && !mapExistsChecker(mapId))
                        {
                            AddUnique(result.MissingMapIds, mapId);
                        }
                    }
                }
            }

            if (data.pendingRewards != null)
            {
                for (int i = 0; i < data.pendingRewards.Count; i++)
                {
                    PendingRewardEntry reward = data.pendingRewards[i];
                    if (reward == null) continue;

                    if (reward.rolledCardNames != null && effectiveCardDb != null && effectiveCardDb.Count > 0)
                    {
                        for (int c = 0; c < reward.rolledCardNames.Count; c++)
                        {
                            string cardName = reward.rolledCardNames[c];
                            if (!string.IsNullOrEmpty(cardName) && !effectiveCardDb.ContainsKey(cardName))
                            {
                                AddUnique(result.MissingCardIds, cardName);
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(reward.rolledRelicName) &&
                        effectiveRelicDb != null && effectiveRelicDb.Count > 0 &&
                        !effectiveRelicDb.ContainsKey(reward.rolledRelicName))
                    {
                        AddUnique(result.MissingRelicIds, reward.rolledRelicName);
                    }

                    if (reward.rolledRelicNames != null && effectiveRelicDb != null && effectiveRelicDb.Count > 0)
                    {
                        for (int r = 0; r < reward.rolledRelicNames.Count; r++)
                        {
                            string relicName = reward.rolledRelicNames[r];
                            if (!string.IsNullOrEmpty(relicName) && !effectiveRelicDb.ContainsKey(relicName))
                            {
                                AddUnique(result.MissingRelicIds, relicName);
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(reward.referenceID))
                    {
                        if (reward.rewardType == GameItem.Types.RewardType.SpecificCard &&
                            effectiveCardDb != null && effectiveCardDb.Count > 0 &&
                            !effectiveCardDb.ContainsKey(reward.referenceID))
                        {
                            AddUnique(result.MissingCardIds, reward.referenceID);
                        }
                        else if (reward.rewardType == GameItem.Types.RewardType.SpecificRelic &&
                                 effectiveRelicDb != null && effectiveRelicDb.Count > 0 &&
                                 !effectiveRelicDb.ContainsKey(reward.referenceID))
                        {
                            AddUnique(result.MissingRelicIds, reward.referenceID);
                        }
                        else if ((reward.rewardType == GameItem.Types.RewardType.CardChoice ||
                                  reward.rewardType == GameItem.Types.RewardType.Relic ||
                                  reward.rewardType == GameItem.Types.RewardType.RelicChoice) &&
                                 effectiveDropTableDb != null && effectiveDropTableDb.Count > 0 &&
                                 !effectiveDropTableDb.ContainsKey(reward.referenceID))
                        {
                            AddUnique(result.MissingDropTableIds, reward.referenceID);
                        }
                    }
                }
            }

            if (data.activeShopState != null && data.activeShopState.isValid)
            {
                if (data.activeShopState.cards != null && effectiveCardDb != null && effectiveCardDb.Count > 0)
                {
                    for (int i = 0; i < data.activeShopState.cards.Count; i++)
                    {
                        var item = data.activeShopState.cards[i];
                        if (item != null && !string.IsNullOrEmpty(item.itemId) && !effectiveCardDb.ContainsKey(item.itemId))
                        {
                            AddUnique(result.MissingCardIds, item.itemId);
                        }
                    }
                }

                if (data.activeShopState.relics != null && effectiveRelicDb != null && effectiveRelicDb.Count > 0)
                {
                    for (int i = 0; i < data.activeShopState.relics.Count; i++)
                    {
                        var item = data.activeShopState.relics[i];
                        if (item != null && !string.IsNullOrEmpty(item.itemId) && !effectiveRelicDb.ContainsKey(item.itemId))
                        {
                            AddUnique(result.MissingRelicIds, item.itemId);
                        }
                    }
                }
            }
        }

        return result;
    }

    private static bool IsValidAppliedUpgradeForCard(CardData cardData, string upgradeId)
    {
        if (cardData == null || string.IsNullOrEmpty(upgradeId))
        {
            return false;
        }

        return Card.ResolveUpgradeOption(cardData, upgradeId) != null;
    }

    private static void AddUnique(List<string> list, string value)
    {
        if (list != null && !string.IsNullOrEmpty(value) && !list.Contains(value))
        {
            list.Add(value);
        }
    }

    /// <summary>
    /// 고아 ID가 포함된 진행 중 런을 안전하게 포기하고, 영구 메타(기억의 조각·해금 키트·로어·무기군 클리어 기록)는
    /// 보존한 채 기본 해금 무기로 폴백하여 은신처 상태(isInDungeon = false)를 원자적으로 저장합니다.
    /// </summary>
    public static RunSaveData AbandonRunPreservingMeta(
        RunSaveData sourceData,
        Player player,
        int slotIndex,
        IReadOnlyDictionary<string, StarterKitData> starterKitDb = null)
    {
        IReadOnlyDictionary<string, StarterKitData> effectiveStarterKitDb =
            starterKitDb ?? (ModLoader.Instance != null ? ModLoader.Instance.StarterKitDatabase : null);

        string fallbackKitId = StarterKitService.ResolveSafeStarterKitId(
            sourceData != null ? sourceData.selectedStarterKitId : null,
            effectiveStarterKitDb);

        if (player != null)
        {
            player.ResetTransientCombatState();

            if (player.playerStat != null && sourceData != null)
            {
                player.playerStat.InGameCurrencyMemorySharp = sourceData.playerMemorySharp;
                player.playerStat.ShopRerollCount = 0;
                player.playerStat.ShopCardRemovalCount = 0;
                player.playerStat.UpgradeRerollUsedCount = 0;
            }

            player.unlockedStarterKitIds.Clear();
            if (sourceData != null && sourceData.unlockedStarterKitIds != null)
            {
                for (int i = 0; i < sourceData.unlockedStarterKitIds.Count; i++)
                {
                    player.UnlockStarterKit(sourceData.unlockedStarterKitIds[i]);
                }
            }

            player.unlockedLoreKeys.Clear();
            if (sourceData != null && sourceData.unlockedLoreKeys != null)
            {
                for (int i = 0; i < sourceData.unlockedLoreKeys.Count; i++)
                {
                    string loreKey = sourceData.unlockedLoreKeys[i];
                    if (!string.IsNullOrEmpty(loreKey))
                    {
                        player.unlockedLoreKeys.Add(loreKey);
                    }
                }
            }

            player.RestoreClearedWeaponClasses(sourceData != null ? sourceData.clearedWeaponClasses : null);
            if (player.narrativeProgress != null)
            {
                player.narrativeProgress.RestoreFromSave(
                    sourceData != null ? sourceData.narrativeFlags : null,
                    sourceData != null ? sourceData.seenDialogueIds : null);
            }
            player.selectedStarterKitId = fallbackKitId;

            if (effectiveStarterKitDb != null && effectiveStarterKitDb.TryGetValue(fallbackKitId, out StarterKitData fallbackKit) && fallbackKit != null)
            {
                StarterKitService.ApplyStarterKit(player, fallbackKit, resetGold: true);
            }
            else
            {
                InitializeDefaultPlayer(player);
            }
        }

        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.SetInDungeonState(false);
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.DestroyExploreMap();
        }

        if (player != null && GameSceneManager.instance != null && GameSceneManager.instance.player == player)
        {
            if (TrySaveGame(null, slotIndex, out string saveError))
            {
                if (TryLoadGameData(slotIndex, out RunSaveData savedData, forceReload: true) && savedData != null)
                {
                    return savedData;
                }
            }
            else
            {
                Debug.LogError($"[SaveSystem] 런 포기 후 은신처 세이브 저장 실패(슬롯 {slotIndex}): {saveError}");
            }

            // 저장에 실패한 경우 디스크의 구 고아 던전 세이브를 재로드하지 않고 정리된 은신처 상태를 안전 폴백으로 반환합니다.
            return BuildSanitizedHideoutSaveData(sourceData, fallbackKitId, effectiveStarterKitDb);
        }

        // GameSceneManager 없이 단독 호출(예: 단위 테스트)된 경우에도 정리된 은신처 세이브를 디스크에 기록
        RunSaveData sanitized = BuildSanitizedHideoutSaveData(sourceData, fallbackKitId, effectiveStarterKitDb);

        string json = JsonUtility.ToJson(sanitized, true);
        string savePath = GetSavePath(slotIndex);
        try
        {
            WriteSaveFileAtomically(savePath, json);
            _saveJsonCache[slotIndex] = json;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveSystem] 런 포기 후 은신처 세이브 저장 실패: {e.Message}");
            OnSaveFailed?.Invoke(slotIndex, e.Message);
        }
        return sanitized;
    }

    private static RunSaveData BuildSanitizedHideoutSaveData(
        RunSaveData sourceData,
        string fallbackKitId,
        IReadOnlyDictionary<string, StarterKitData> starterKitDb = null)
    {
        string fallbackWeaponClass = GameItem.Types.WeaponClassRegistry.DefaultPlayableKey;
        if (starterKitDb != null && !string.IsNullOrEmpty(fallbackKitId) &&
            starterKitDb.TryGetValue(fallbackKitId, out StarterKitData kit) && kit != null &&
            !string.IsNullOrWhiteSpace(kit.weaponClass))
        {
            fallbackWeaponClass = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(kit.weaponClass);
        }

        return new RunSaveData
        {
            version = RunSaveData.CurrentVersion,
            isInDungeon = false,
            currentMapName = LocationTypeRegistry.DefaultLocationKey,
            currentStageLevel = 1,
            currentExploreMapFloor = 0,
            playerGold = 0,
            playerMemorySharp = sourceData != null ? sourceData.playerMemorySharp : 0,
            selectedStarterKitId = fallbackKitId,
            currentWeaponClass = fallbackWeaponClass,
            unlockedStarterKitIds = sourceData != null && sourceData.unlockedStarterKitIds != null
                ? new List<string>(sourceData.unlockedStarterKitIds)
                : new List<string>(),
            unlockedLoreKeys = sourceData != null && sourceData.unlockedLoreKeys != null
                ? new List<string>(sourceData.unlockedLoreKeys)
                : new List<string>(),
            clearedWeaponClasses = sourceData != null && sourceData.clearedWeaponClasses != null
                ? new List<string>(sourceData.clearedWeaponClasses)
                : new List<string>(),
            narrativeFlags = NarrativeProgressState.CloneSaveEntries(sourceData != null ? sourceData.narrativeFlags : null),
            seenDialogueIds = sourceData != null && sourceData.seenDialogueIds != null
                ? new List<string>(sourceData.seenDialogueIds)
                : new List<string>(),
            activeModIds = ModLoader.Instance != null && ModLoader.Instance.LoadedModIds != null && ModLoader.Instance.LoadedModIds.Count > 0
                ? new List<string>(ModLoader.Instance.LoadedModIds)
                : new List<string> { "Core" }
        };
    }

    /// <summary>
    /// 특정 슬롯에 세이브 파일(주 파일 또는 .bak 백업)이 존재하는지 검사합니다.
    /// </summary>
    public static bool HasSaveData(int slotIndex)
    {
        bool exists = File.Exists(GetSavePath(slotIndex)) || File.Exists(GetBackupPath(slotIndex));
        if (!exists)
        {
            _saveJsonCache.Remove(slotIndex);
        }
        return exists;
    }

    /// <summary>
    /// 특정 슬롯 저장소로부터 데이터를 조회합니다.
    /// 캐시된 JSON 텍스트로부터 매번 독립된 인스턴스를 역직렬화하여 공유 참조 인메모리 오염을 방지합니다.
    /// </summary>
    public static bool TryLoadGameData(int slotIndex, out RunSaveData data, bool forceReload = false)
    {
        return TryLoadGameData(slotIndex, out data, out _, forceReload);
    }

    /// <summary>
    /// 특정 슬롯 저장소로부터 데이터를 조회하고 상세 상태(정상/백업 복구/미존재/손상/상위 버전)를 함께 반환합니다.
    /// 주 파일이 손상되었을 경우 .bak 백업 파일로 순차 복구를 시도합니다.
    /// </summary>
    public static bool TryLoadGameData(int slotIndex, out RunSaveData data, out SaveLoadStatus status, bool forceReload = false)
    {
        data = null;
        if (!forceReload && _saveJsonCache.TryGetValue(slotIndex, out string cachedJson) && !string.IsNullOrEmpty(cachedJson))
        {
            if (TryParseAndValidateSaveJson(cachedJson, out RunSaveData cachedData, out SaveLoadStatus cachedStatus))
            {
                data = cachedData;
                status = SaveLoadStatus.Success;
                return true;
            }

            _saveJsonCache.Remove(slotIndex);
            if (cachedStatus == SaveLoadStatus.NewerVersion)
            {
                status = SaveLoadStatus.NewerVersion;
                return false;
            }
        }

        string savePath = GetSavePath(slotIndex);
        string backupPath = GetBackupPath(slotIndex);
        bool primaryExists = File.Exists(savePath);
        bool backupExists = File.Exists(backupPath);

        if (!primaryExists && !backupExists)
        {
            _saveJsonCache.Remove(slotIndex);
            status = SaveLoadStatus.NotFound;
            return false;
        }

        if (primaryExists)
        {
            try
            {
                string primaryJson = File.ReadAllText(savePath, Utf8NoBom);
                if (TryParseAndValidateSaveJson(primaryJson, out RunSaveData primaryData, out SaveLoadStatus primaryStatus))
                {
                    _saveJsonCache[slotIndex] = primaryJson;
                    data = primaryData;
                    status = SaveLoadStatus.Success;
                    return true;
                }

                if (primaryStatus == SaveLoadStatus.NewerVersion)
                {
                    _saveJsonCache.Remove(slotIndex);
                    status = SaveLoadStatus.NewerVersion;
                    return false;
                }

                Debug.LogWarning($"[SaveSystem] 슬롯 {slotIndex} 주 세이브 파일이 손상되었거나 필수 필드가 누락되었습니다. 백업(.bak) 복구를 시도합니다.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SaveSystem] 슬롯 {slotIndex} 주 세이브 읽기 실패({e.Message}). 백업(.bak) 복구를 시도합니다.");
            }
        }

        if (backupExists)
        {
            try
            {
                string backupJson = File.ReadAllText(backupPath, Utf8NoBom);
                if (TryParseAndValidateSaveJson(backupJson, out RunSaveData backupData, out SaveLoadStatus backupStatus))
                {
                    // 주 파일 손상 상태에서 백업으로 복구된 것이므로 정상 캐시로 위장하지 않고 상태를 구분 반환합니다.
                    _saveJsonCache.Remove(slotIndex);
                    data = backupData;
                    status = SaveLoadStatus.RecoveredFromBackup;
                    Debug.LogWarning($"[SaveSystem] 슬롯 {slotIndex} 세이브를 백업 파일(.bak)에서 복구했습니다.");
                    return true;
                }

                if (backupStatus == SaveLoadStatus.NewerVersion)
                {
                    _saveJsonCache.Remove(slotIndex);
                    status = SaveLoadStatus.NewerVersion;
                    return false;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 슬롯 {slotIndex} 백업 파일(.bak) 읽기 실패: {e.Message}");
            }
        }

        _saveJsonCache.Remove(slotIndex);
        status = SaveLoadStatus.Corrupted;
        Debug.LogError($"[SaveSystem] 슬롯 {slotIndex} 세이브 파일 및 백업이 모두 손상되었습니다.");
        return false;
    }

    [Serializable]
    private sealed class LegacyRelicNamesV0Envelope
    {
        public List<string> playerRelicNames;
    }

    private static bool TryParseAndValidateSaveJson(string rawJson, out RunSaveData parsed, out SaveLoadStatus status)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        string trimmed = rawJson.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        // 빈 '{}' 또는 잘린 JSON, 타 스키마 문서를 걸러내기 위한 필수 키 봉투 검사
        if (trimmed.IndexOf("\"isInDungeon\"", StringComparison.Ordinal) < 0 ||
            trimmed.IndexOf("\"currentStageLevel\"", StringComparison.Ordinal) < 0 ||
            trimmed.IndexOf("\"playerGold\"", StringComparison.Ordinal) < 0)
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        RunSaveData candidate;
        try
        {
            candidate = JsonUtility.FromJson<RunSaveData>(trimmed);
        }
        catch
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        if (candidate == null || candidate.version < 0)
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        if (candidate.version > RunSaveData.CurrentVersion)
        {
            Debug.LogWarning($"[SaveSystem] 지원하지 않는 상위 버전 세이브 감지: version={candidate.version} > CurrentVersion={RunSaveData.CurrentVersion}");
            status = SaveLoadStatus.NewerVersion;
            return false;
        }

        if (!TryMigrateSaveData(candidate, trimmed))
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        if (!ValidateLoadedSaveData(candidate))
        {
            status = SaveLoadStatus.Corrupted;
            return false;
        }

        parsed = candidate;
        status = SaveLoadStatus.Success;
        return true;
    }

    /// <summary>
    /// 구버전 세이브 데이터를 CurrentVersion까지 순차적으로 마이그레이션합니다.
    /// </summary>
    private static bool TryMigrateSaveData(RunSaveData data, string rawJson)
    {
        while (data.version < RunSaveData.CurrentVersion)
        {
            switch (data.version)
            {
                case 0:
                    MigrateV0ToV1(data, rawJson);
                    break;
                case 1:
                    MigrateV1ToV2(data);
                    break;
                default:
                    Debug.LogError($"[SaveSystem] 알 수 없는 세이브 마이그레이션 버전: {data.version}");
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// v0(버전 미기재 구세이브) -> v1: 구 playerRelicNames를 playerRelicStates로 이전하고,
    /// 모든 카드의 runtimeId가 미기재(-1)인 경우 순차 ID를 부여합니다.
    /// </summary>
    private static void MigrateV0ToV1(RunSaveData data, string rawJson)
    {
        if (data.playerRelicStates == null)
        {
            data.playerRelicStates = new List<RelicSaveEntry>();
        }

        if (data.playerRelicStates.Count == 0 && !string.IsNullOrEmpty(rawJson) &&
            rawJson.IndexOf("\"playerRelicNames\"", StringComparison.Ordinal) >= 0)
        {
            try
            {
                LegacyRelicNamesV0Envelope legacy = JsonUtility.FromJson<LegacyRelicNamesV0Envelope>(rawJson);
                if (legacy != null && legacy.playerRelicNames != null)
                {
                    for (int i = 0; i < legacy.playerRelicNames.Count; i++)
                    {
                        string relicName = legacy.playerRelicNames[i];
                        if (!string.IsNullOrEmpty(relicName))
                        {
                            data.playerRelicStates.Add(new RelicSaveEntry
                            {
                                relicName = relicName,
                                counter = 0
                            });
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SaveSystem] v0 playerRelicNames 마이그레이션 파싱 경고: {e.Message}");
            }
        }

        if (data.playerDeckCards != null && data.playerDeckCards.Count > 0)
        {
            bool allMissingRuntimeId = true;
            for (int i = 0; i < data.playerDeckCards.Count; i++)
            {
                CardSaveEntry entry = data.playerDeckCards[i];
                if (entry != null && entry.runtimeId >= 0)
                {
                    allMissingRuntimeId = false;
                    break;
                }
            }

            if (allMissingRuntimeId)
            {
                for (int i = 0; i < data.playerDeckCards.Count; i++)
                {
                    if (data.playerDeckCards[i] != null)
                    {
                        data.playerDeckCards[i].runtimeId = i;
                    }
                }
            }
        }

        data.version = 1;
    }

    /// <summary>
    /// v1 -> v2: 영구 서사 진행도 필드(narrativeFlags, seenDialogueIds)를 기본 빈 컬렉션으로 초기화합니다.
    /// 기존 unlockedLoreKeys(도감/로어 해금)는 그대로 유지합니다.
    /// </summary>
    private static void MigrateV1ToV2(RunSaveData data)
    {
        if (data.narrativeFlags == null)
        {
            data.narrativeFlags = new List<FlagSaveEntry>();
        }

        if (data.seenDialogueIds == null)
        {
            data.seenDialogueIds = new List<string>();
        }

        data.version = 2;
    }

    private static bool ValidateLoadedSaveData(RunSaveData data)
    {
        if (data == null) return false;
        if (data.version < 0 || data.version > RunSaveData.CurrentVersion) return false;
        if (data.currentStageLevel < 0) return false;
        if (data.rewardRollCount < 0) return false;
        if (data.playerGold < 0) return false;
        if (data.playerMemorySharp < 0) return false;
        if (float.IsNaN(data.playerCurHealth) || float.IsInfinity(data.playerCurHealth) || data.playerCurHealth < 0f) return false;
        if (data.playerShopRerollCount < 0 || data.playerShopCardRemovalCount < 0 || data.playerUpgradeRerollUsedCount < 0) return false;

        // 누락된 컬렉션은 빈 리스트로 정규화하여 후속 복원 경로의 NullReferenceException 방지
        if (data.playerDeckCards == null) data.playerDeckCards = new List<CardSaveEntry>();
        if (data.playerRelicStates == null) data.playerRelicStates = new List<RelicSaveEntry>();
        if (data.pendingRewards == null) data.pendingRewards = new List<PendingRewardEntry>();
        if (data.unlockedStarterKitIds == null) data.unlockedStarterKitIds = new List<string>();
        if (data.unlockedLoreKeys == null) data.unlockedLoreKeys = new List<string>();
        if (data.clearedWeaponClasses == null) data.clearedWeaponClasses = new List<string>();
        if (data.narrativeFlags == null) data.narrativeFlags = new List<FlagSaveEntry>();
        if (data.seenDialogueIds == null) data.seenDialogueIds = new List<string>();
        if (data.activeModIds == null) data.activeModIds = new List<string>();
        return true;
    }

    /// <summary>
    /// 특정 슬롯 저장소로부터 데이터를 읽어 RunSaveData 객체로 역직렬화합니다.
    /// </summary>
    public static RunSaveData LoadGameData(int slotIndex, bool forceReload = false)
    {
        if (TryLoadGameData(slotIndex, out RunSaveData data, out SaveLoadStatus status, forceReload))
        {
            return data;
        }

        if (status == SaveLoadStatus.NotFound)
        {
            Debug.LogWarning($"[SaveSystem] 슬롯 {slotIndex}에 로드할 세이브 파일이 존재하지 않습니다.");
        }
        return null;
    }

    /// <summary>
    /// 세이브 파일의 데이터를 읽어 현재 게임 세션(Player, RunManager 등)에 직접 주입 및 복원합니다.
    /// </summary>
    public static bool RestoreSession(int slotIndex)
    {
        if (!TryLoadGameData(slotIndex, out RunSaveData data, out SaveLoadStatus status))
        {
            if (status == SaveLoadStatus.NotFound)
            {
                Debug.LogWarning($"[SaveSystem] 슬롯 {slotIndex}에 로드할 세이브 데이터가 존재하지 않습니다.");
            }
            else
            {
                Debug.LogError($"[SaveSystem] 슬롯 {slotIndex}의 세이브 데이터 로드에 실패했습니다. (상태: {status})");
            }
            return false;
        }

        RestoreSession(data);
        Debug.Log($"[SaveSystem] 슬롯 {slotIndex}로부터 게임 세션 복원을 성공적으로 완료했습니다.");
        return true;
    }

    /// <summary>
    /// 이미 로드된 RunSaveData 객체를 재사용하여 현재 게임 세션(Player, RunManager 등)에 주입 및 복원합니다.
    /// </summary>
    public static bool RestoreSession(RunSaveData data)
    {
        if (data == null)
        {
            return false;
        }

        // 1. 플레이어 데이터 복원
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player != null)
        {
            RestorePlayerData(data, player);
        }

        // 2. 런 진행 데이터 복원 (현재 던전 매니저가 활성화되어 있는 경우)
        RunManager runManager = GameSceneManager.instance != null ? GameSceneManager.instance.currentDungeonManager : null;
        if (runManager != null)
        {
            RestoreRunData(data, runManager);
        }

        return true;
    }

    /// <summary>
    /// 신규 플레이어에 대해 기본 스탯(또는 선택된 시작 키트)을 안전하게 초기화합니다.
    /// </summary>
    public static void InitializeDefaultPlayer(Player player)
    {
        if (player == null || player.character == null) return;

        StarterKitData kitData = null;
        string kitId = !string.IsNullOrEmpty(player.selectedStarterKitId) ? player.selectedStarterKitId : "warrior_starter";

        if (ModLoader.Instance != null && ModLoader.Instance.StarterKitDatabase != null)
        {
            if (!ModLoader.Instance.StarterKitDatabase.TryGetValue(kitId, out kitData))
            {
                // 지정된 키트가 없을 경우 첫 번째 등록된 시작 키트를 fallback으로 사용
                foreach (var kvp in ModLoader.Instance.StarterKitDatabase)
                {
                    kitData = kvp.Value;
                    kitId = kvp.Key;
                    break;
                }
            }
        }

        if (kitData != null)
        {
            StarterKitService.ApplyStarterKit(player, kitData, resetGold: true);
            return;
        }

        CharacterStat existingBaseStat = player.character.baseCharacterStat ?? player.character.curCharacterStat;
        CharacterStat fallbackStat = (existingBaseStat != null && existingBaseStat.maxHealth > 0f)
            ? CloneCharacterStat(existingBaseStat)
            : new CharacterStat
            {
                maxHealth = 100,
                maxStamina = 120,
                staminaRegenPerSecond = 40,
                moveRange = 3,
            };

        player.character.InitializeStat(fallbackStat);
        if (player.playerStat != null)
        {
            player.playerStat.ResetSessionDefaults();
            player.playerStat.InGameCurrencyGold = 0;
        }
        if (player.deck != null)
        {
            player.deck.Clear();
        }
        if (player.relicManager != null)
        {
            player.relicManager.ClearRelics();
        }
        Debug.Log($"[SaveSystem] 시작 키트('{kitId}') 미발견으로 기본 폴백 스탯 및 은신처 초기 상태(Gold=0)를 적용했습니다.");
    }

    /// <summary>
    /// 세이브 데이터로부터 플레이어의 스탯, 재화, 덱, 유물(카운터 포함)을 순서 부수효과 없이 정확히 복원합니다.
    /// </summary>
    public static void RestorePlayerData(RunSaveData data, Player player)
    {
        if (data == null || player == null || player.character == null) return;

        // 1. 플레이어 세션 스탯 기본값 리셋 (유물 OnInit 패시브 증감이 누적 오염되지 않도록 선초기화)
        if (player.playerStat == null) player.playerStat = new PlayerStat();
        player.playerStat.player = player;
        player.playerStat.ResetSessionDefaults();

        // 시작 무장 선택 및 기본 드로우 수·무기군(string 키) 선반영
        bool weaponClassRestoredFromKit = false;
        if (!string.IsNullOrEmpty(data.selectedStarterKitId))
        {
            player.selectedStarterKitId = data.selectedStarterKitId;
            if (ModLoader.Instance != null && ModLoader.Instance.StarterKitDatabase != null &&
                ModLoader.Instance.StarterKitDatabase.TryGetValue(data.selectedStarterKitId, out StarterKitData savedKit) &&
                savedKit != null)
            {
                player.CurrentWeaponClass = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(savedKit.weaponClass);
                weaponClassRestoredFromKit = true;
                if (savedKit.baseDrawCount > 0)
                {
                    player.playerStat.BaseDrawCount = savedKit.baseDrawCount;
                }
            }
        }

        if (!weaponClassRestoredFromKit && !string.IsNullOrWhiteSpace(data.currentWeaponClass))
        {
            string savedClass = GameItem.Types.WeaponClassRegistry.GetCanonicalKey(data.currentWeaponClass);
            if (GameItem.Types.WeaponClassRegistry.Count <= 1 || GameItem.Types.WeaponClassRegistry.IsRegistered(savedClass))
            {
                player.CurrentWeaponClass = savedClass;
            }
            else
            {
                Debug.LogWarning($"[SaveSystem] 미등록 고아 무기군 '{data.currentWeaponClass}'을(를) 감지해 기본 무기군('{GameItem.Types.WeaponClassRegistry.DefaultPlayableKey}')으로 안전 폴백합니다.");
                player.CurrentWeaponClass = GameItem.Types.WeaponClassRegistry.DefaultPlayableKey;
            }
        }

        // 2. 캐릭터 영구 기본 스탯 복원
        if (data.playerCharacterStat != null)
        {
            player.character.InitializeStat(CloneCharacterStat(data.playerCharacterStat));
        }

        // 3. 덱 및 개별 카드 영속 runtimeId / 1회 분기 강화 상태 복원 (인스턴스별 독립 appliedUpgradeId)
        if (player.deck != null && data.playerDeckCards != null)
        {
            player.deck.Clear();

            int maxSavedRuntimeId = -1;
            for (int i = 0; i < data.playerDeckCards.Count; i++)
            {
                CardSaveEntry entry = data.playerDeckCards[i];
                if (entry != null && entry.runtimeId > maxSavedRuntimeId)
                {
                    maxSavedRuntimeId = entry.runtimeId;
                }
            }
            player.deck.ResetNextRuntimeID(maxSavedRuntimeId + 1);

            foreach (var cardEntry in data.playerDeckCards)
            {
                if (cardEntry == null || string.IsNullOrEmpty(cardEntry.cardId)) continue;
                if (ModLoader.Instance != null && ModLoader.Instance.CardDatabase != null &&
                    ModLoader.Instance.CardDatabase.TryGetValue(cardEntry.cardId, out CardData cardData))
                {
                    Card newCard = player.deck.AddCardWithRuntimeID(cardData, cardEntry.runtimeId);
                    if (newCard != null)
                    {
                        newCard.RestoreUpgradeState(cardEntry.appliedUpgradeId, savedRatio: cardEntry.appliedUpgradeRatio);
                    }
                }
            }
            player.deck.RequestAllCardRefresh();
        }

        // 4. 유물 및 카운터 상태 복원 (isRestoredFromSave=true로 1회성 획득 골드/힐 중복 발동 차단)
        if (player.relicManager != null)
        {
            player.relicManager.ClearRelics();
            player.playerStat.BattleMapLockBypassCount = 0;

            if (data.playerRelicStates != null)
            {
                for (int i = 0; i < data.playerRelicStates.Count; i++)
                {
                    RelicSaveEntry relicEntry = data.playerRelicStates[i];
                    if (relicEntry == null || string.IsNullOrEmpty(relicEntry.relicName)) continue;
                    player.AddRelic(relicEntry.relicName, isRestoredFromSave: true, restoredCounter: relicEntry.counter);
                }
            }
        }
        else
        {
            player.playerStat.BattleMapLockBypassCount = 0;
        }

        // 5. 유물의 최대 체력 보너스 등이 반영된 이후 최종 저장된 현재 체력·재화·리롤 횟수를 정확히 확정
        if (data.playerCurHealth > 0f && player.character.curCharacterStat != null)
        {
            player.character.curHealth = Mathf.Clamp(data.playerCurHealth, 1f, player.character.curCharacterStat.maxHealth);
        }

        player.playerStat.InGameCurrencyGold = data.playerGold;
        player.playerStat.InGameCurrencyMemorySharp = data.playerMemorySharp;
        player.playerStat.ShopRerollCount = Mathf.Max(0, data.playerShopRerollCount);
        player.playerStat.ShopCardRemovalCount = Mathf.Max(0, data.playerShopCardRemovalCount);
        player.playerStat.UpgradeRerollUsedCount = Mathf.Max(0, data.playerUpgradeRerollUsedCount);

        // 6. 해금 기록 복원
        player.unlockedStarterKitIds.Clear();
        if (data.unlockedStarterKitIds != null)
        {
            foreach (string unlockedId in data.unlockedStarterKitIds)
            {
                player.UnlockStarterKit(unlockedId);
            }
        }

        player.unlockedLoreKeys.Clear();
        if (data.unlockedLoreKeys != null)
        {
            foreach (string loreKey in data.unlockedLoreKeys)
            {
                if (!string.IsNullOrEmpty(loreKey))
                {
                    player.unlockedLoreKeys.Add(loreKey);
                }
            }
        }

        player.RestoreClearedWeaponClasses(data.clearedWeaponClasses);

        if (player.narrativeProgress != null)
        {
            player.narrativeProgress.RestoreFromSave(data.narrativeFlags, data.seenDialogueIds);
        }

        Debug.Log("[SaveSystem] 플레이어 스탯/재화/덱/유물 복원 완료.");
    }

    /// <summary>
    /// 세이브 데이터로부터 던전 런 진행 상태(맵, 스테이지, 층수 등)를 복원합니다.
    /// </summary>
    public static void RestoreRunData(RunSaveData data, RunManager runManager)
    {
        if (data == null || runManager == null) return;

        if (!data.isInDungeon || data.exploreMapData == null)
        {
            runManager.ResetRunProgress();
            Debug.Log("[SaveSystem] 은신처 또는 빈 데이터 상태이므로 던전 런 진행도를 초기화했습니다.");
            return;
        }

        runManager.currentExploreMapFloor = data.currentExploreMapFloor;

        int restoredSeed = data.runSeed != 0
            ? data.runSeed
            : (data.exploreMapData != null ? data.exploreMapData.runSeed : 0);
        runManager.CurrentRunSeed = restoredSeed;
        if (restoredSeed != 0 && GameItemRewardManager.instance != null)
        {
            GameItemRewardManager.instance.SetRunSeed(restoredSeed, Mathf.Max(0, data.rewardRollCount));
        }

        if (data.exploreMapData != null && data.exploreMapData.floors != null)
        {
            SanitizeExploreMapLocations(data.exploreMapData);
        }

        if (runManager.exploreMapManager != null)
        {
            runManager.exploreMapManager.RestoreMapData(data.exploreMapData);

            runManager.currentExploreNode = FindExploreNode(
                data.exploreMapData,
                data.currentExploreNodeFloor,
                data.currentExploreNodeIndex);

            runManager.beforeExploreNode = FindExploreNode(
                data.exploreMapData,
                data.beforeExploreNodeFloor,
                data.beforeExploreNodeIndex);

            if (runManager.currentExploreNode != null)
            {
                runManager.currentExploreNode.isVisited = true;
            }

            if (runManager.beforeExploreNode != null)
            {
                runManager.beforeExploreNode.isVisited = true;
            }
        }
        else
        {
            runManager.currentExploreNode = null;
            runManager.beforeExploreNode = null;
        }

        string resolvedMapName = LocationTypeRegistry.GetCanonicalKey(data.currentMapName);
        if (!string.IsNullOrEmpty(resolvedMapName) && !LocationTypeRegistry.IsRegistered(resolvedMapName))
        {
            Debug.LogWarning($"[SaveSystem] 미등록 고아 지역 ID '{data.currentMapName}'을(를) 감지해 기본 지역('{LocationTypeRegistry.DefaultLocationKey}')으로 안전 폴백합니다.");
            resolvedMapName = LocationTypeRegistry.DefaultLocationKey;
        }

        if (string.IsNullOrEmpty(resolvedMapName))
        {
            if (runManager.currentExploreNode != null && runManager.currentExploreNode.encounterData != null)
            {
                resolvedMapName = LocationTypeRegistry.ResolveSafeKey(runManager.currentExploreNode.encounterData.locationType);
            }
            else
            {
                resolvedMapName = LocationTypeRegistry.DefaultLocationKey;
            }
        }

        runManager.currentMapName = resolvedMapName;
        runManager.currentStageLevel = data.currentStageLevel > 0 ? data.currentStageLevel : 1;

        runManager.RestorePendingRewardsFromSave(data.pendingRewards);
        runManager.RestoreActiveShopStateFromSave(data.activeShopState);
        runManager.ReevaluateCurrentNodeProceedState(notify: true);

        Debug.Log($"[SaveSystem] 던전 런 진행도 복원 완료: Map={runManager.currentMapName}, Stage={runManager.currentStageLevel}, Floor={data.currentExploreMapFloor}");
    }

    /// <summary>
    /// 탐험 맵 노드의 지역 키를 정규화하고, 삭제된 모드 등으로 미등록(고아) 지역 ID가 남아 있으면 기본 지역("Temple")으로 안전 폴백합니다.
    /// </summary>
    private static void SanitizeExploreMapLocations(ExploreMapData mapData)
    {
        if (mapData == null || mapData.floors == null)
        {
            return;
        }

        HashSet<string> warnedOrphans = null;
        for (int f = 0; f < mapData.floors.Count; f++)
        {
            ExploreFloorData floorData = mapData.floors[f];
            if (floorData == null || floorData.nodes == null) continue;

            for (int n = 0; n < floorData.nodes.Count; n++)
            {
                ExploreNode node = floorData.nodes[n];
                if (node == null || node.encounterData == null) continue;

                string rawLocation = node.encounterData.locationType;
                if (string.IsNullOrWhiteSpace(rawLocation))
                {
                    node.encounterData.locationType = LocationTypeRegistry.DefaultLocationKey;
                    continue;
                }

                string safeLocation = LocationTypeRegistry.ResolveSafeKey(rawLocation, out bool fellBack);
                if (fellBack)
                {
                    if (warnedOrphans == null)
                    {
                        warnedOrphans = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }
                    if (warnedOrphans.Add(rawLocation))
                    {
                        Debug.LogWarning($"[SaveSystem] 탐험 노드의 미등록 고아 지역 ID '{rawLocation}'을(를) 감지해 기본 지역('{LocationTypeRegistry.DefaultLocationKey}')으로 안전 폴백합니다.");
                    }
                }
                node.encounterData.locationType = safeLocation;
            }
        }
    }

    /// <summary>
    /// 직렬화된 탐험 맵 데이터에서 층(floor)과 순번(index)에 일치하는 실제 ExploreNode 인스턴스를 찾아 반환합니다.
    /// </summary>
    private static ExploreNode FindExploreNode(ExploreMapData mapData, int floor, int index)
    {
        if (mapData == null || mapData.floors == null) return null;
        if (floor < 0 || index < 0) return null;

        if (floor < mapData.floors.Count)
        {
            ExploreFloorData floorData = mapData.floors[floor];
            if (floorData != null && floorData.nodes != null)
            {
                if (index < floorData.nodes.Count)
                {
                    ExploreNode directMatch = floorData.nodes[index];
                    if (directMatch != null && directMatch.floor == floor && directMatch.index == index)
                    {
                        return directMatch;
                    }
                }

                for (int i = 0; i < floorData.nodes.Count; i++)
                {
                    ExploreNode candidate = floorData.nodes[i];
                    if (candidate != null && candidate.floor == floor && candidate.index == index)
                    {
                        return candidate;
                    }
                }
            }
        }

        // 희소 또는 재구성된 ExploreMapData에서도 (floor, index) 정확 일치 노드를 복원할 수 있도록 전체 층 폴백 탐색
        for (int f = 0; f < mapData.floors.Count; f++)
        {
            ExploreFloorData candidateFloor = mapData.floors[f];
            if (candidateFloor == null || candidateFloor.nodes == null) continue;

            for (int i = 0; i < candidateFloor.nodes.Count; i++)
            {
                ExploreNode candidate = candidateFloor.nodes[i];
                if (candidate != null && candidate.floor == floor && candidate.index == index)
                {
                    return candidate;
                }
            }
        }

        if (floor < mapData.floors.Count)
        {
            ExploreFloorData floorData = mapData.floors[floor];
            if (floorData != null && floorData.nodes != null && index < floorData.nodes.Count)
            {
                return floorData.nodes[index];
            }
        }

        return null;
    }

    public static CharacterStat CloneCharacterStat(CharacterStat source)
    {
        if (source == null)
        {
            return new CharacterStat
            {
                maxHealth = 100f,
                maxStamina = 100f,
                staminaRegenPerSecond = 10f,
                moveRange = 3,
            };
        }

        return new CharacterStat
        {
            maxHealth = source.maxHealth,
            maxStamina = source.maxStamina,
            staminaRegenPerSecond = source.staminaRegenPerSecond,
            moveRange = source.moveRange
        };
    }

    /// <summary>
    /// 특정 슬롯의 세이브 파일과 백업(.bak)·임시(.tmp) 잔여 파일을 영구적으로 삭제합니다.
    /// </summary>
    public static void DeleteSaveFile(int slotIndex)
    {
        InvalidateCache(slotIndex);
        TryDeleteFile(GetSavePath(slotIndex), $"슬롯 {slotIndex} 세이브");
        TryDeleteFile(GetBackupPath(slotIndex), $"슬롯 {slotIndex} 백업(.bak)");
        TryDeleteFile(GetTempPath(slotIndex), $"슬롯 {slotIndex} 임시(.tmp)");
    }

    private static bool TryDeleteFile(string path, string label)
    {
        if (!File.Exists(path)) return true;
        try
        {
            File.Delete(path);
            Debug.Log($"[SaveSystem] {label} 파일이 성공적으로 삭제되었습니다: {path}");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveSystem] {label} 파일 삭제 중 예외 발생: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 저장소의 모든 세이브 슬롯 파일 및 백업(.bak)·임시(.tmp) 잔여 파일을 일괄 삭제합니다.
    /// </summary>
    public static void DeleteAllSaveFiles()
    {
        InvalidateAllCaches();
        DeleteAllSaveFilesInDirectory(Application.persistentDataPath);
    }

    /// <summary>
    /// 지정 디렉터리의 모든 세이브 슬롯 파일 및 백업(.bak)·임시(.tmp) 잔여 파일을 파일별 예외 격리 방식으로 일괄 삭제합니다.
    /// </summary>
    public static void DeleteAllSaveFilesInDirectory(string saveDir)
    {
        if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
        {
            return;
        }

        try
        {
            string[] patterns = { "save_*.json", "save_*.json.bak", "save_*.json.tmp" };
            bool allDeleted = true;
            for (int p = 0; p < patterns.Length; p++)
            {
                string[] files = Directory.GetFiles(saveDir, patterns[p]);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!TryDeleteFile(files[i], "세이브 관련"))
                    {
                        allDeleted = false;
                    }
                }
            }

            if (allDeleted)
            {
                Debug.Log("[SaveSystem] 모든 세이브 데이터가 성공적으로 초기화되었습니다.");
            }
            else
            {
                Debug.LogWarning("[SaveSystem] 일부 세이브 관련 파일 삭제에 실패했습니다. 나머지 파일 정리는 완료되었습니다.");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveSystem] 전체 세이브 파일 삭제 중 예외 발생: {e.Message}");
        }
    }

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Save Data/Clear All Save Data", priority = 100)]
    public static void EditorClearAllSaveData()
    {
        if (UnityEditor.EditorUtility.DisplayDialog("세이브 데이터 전체 삭제", "모든 세이브 슬롯의 데이터를 영구적으로 삭제하시겠습니까?", "삭제", "취소"))
        {
            DeleteAllSaveFiles();
        }
    }

    [UnityEditor.MenuItem("Tools/Save Data/Delete Slot 1", priority = 101)]
    public static void EditorDeleteSlot1() => DeleteSaveFile(1);

    [UnityEditor.MenuItem("Tools/Save Data/Delete Slot 2", priority = 102)]
    public static void EditorDeleteSlot2() => DeleteSaveFile(2);

    [UnityEditor.MenuItem("Tools/Save Data/Delete Slot 3", priority = 103)]
    public static void EditorDeleteSlot3() => DeleteSaveFile(3);

    [UnityEditor.MenuItem("Tools/Save Data/Open Save Folder in Explorer", priority = 120)]
    public static void EditorOpenSaveFolder()
    {
        UnityEditor.EditorUtility.RevealInFinder(Application.persistentDataPath);
    }

    [UnityEditor.MenuItem("Tools/Save Data/Test/Inject Corrupted Save (Slot 1)", priority = 140)]
    public static void EditorInjectCorruptedSaveSlot1()
    {
        if (!UnityEditor.EditorUtility.DisplayDialog(
                "테스트용 손상 세이브 주입 (슬롯 1)",
                "슬롯 1의 기존 세이브·백업(.bak)·임시(.tmp) 파일을 덮어쓰고 손상된 JSON을 기록합니다. 계속하시겠습니까?",
                "주입",
                "취소"))
        {
            return;
        }

        const int slot = 1;
        string savePath = GetSavePath(slot);
        EnsureDirectoryForSavePath(savePath);
        TryDeleteFile(GetBackupPath(slot), $"슬롯 {slot} 백업(.bak)");
        TryDeleteFile(GetTempPath(slot), $"슬롯 {slot} 임시(.tmp)");
        File.WriteAllText(savePath, "{corrupted_test_payload", Utf8NoBom);
        InvalidateCache(slot);
        Debug.Log($"[SaveSystem] [TEST] 슬롯 {slot}에 완전 손상 세이브를 주입했습니다: {savePath}");
    }

    [UnityEditor.MenuItem("Tools/Save Data/Test/Inject Primary Corrupt + Valid Backup (Slot 1)", priority = 141)]
    public static void EditorInjectPrimaryCorruptWithValidBackupSlot1()
    {
        if (!UnityEditor.EditorUtility.DisplayDialog(
                "테스트용 백업 복구 시나리오 주입 (슬롯 1)",
                "슬롯 1에 유효한 백업(.bak)과 빈 '{}' 주 세이브 파일을 생성합니다. 기존 슬롯 1 데이터가 덮어써집니다. 계속하시겠습니까?",
                "주입",
                "취소"))
        {
            return;
        }

        const int slot = 1;
        string savePath = GetSavePath(slot);
        string backupPath = GetBackupPath(slot);
        EnsureDirectoryForSavePath(savePath);
        TryDeleteFile(GetTempPath(slot), $"슬롯 {slot} 임시(.tmp)");

        var validBackup = new RunSaveData
        {
            version = RunSaveData.CurrentVersion,
            isInDungeon = false,
            currentMapName = LocationTypeRegistry.DefaultLocationKey,
            currentStageLevel = 1,
            playerGold = 123,
            playerCurHealth = 100f,
            activeModIds = new List<string> { "Core" }
        };
        File.WriteAllText(backupPath, JsonUtility.ToJson(validBackup, true), Utf8NoBom);
        File.WriteAllText(savePath, "{}", Utf8NoBom);
        InvalidateCache(slot);
        Debug.Log($"[SaveSystem] [TEST] 슬롯 {slot}에 손상 주 파일('{{}}') + 유효 백업(.bak, Gold=123)을 주입했습니다.");
    }

    [UnityEditor.MenuItem("Tools/Save Data/Test/Inject Newer Version Save (Slot 1)", priority = 142)]
    public static void EditorInjectNewerVersionSaveSlot1()
    {
        if (!UnityEditor.EditorUtility.DisplayDialog(
                "테스트용 상위 버전 세이브 주입 (슬롯 1)",
                "슬롯 1의 기존 세이브·백업(.bak)·임시(.tmp) 파일을 덮어쓰고 version=99 JSON을 기록합니다. 계속하시겠습니까?",
                "주입",
                "취소"))
        {
            return;
        }

        const int slot = 1;
        string savePath = GetSavePath(slot);
        EnsureDirectoryForSavePath(savePath);
        TryDeleteFile(GetBackupPath(slot), $"슬롯 {slot} 백업(.bak)");
        TryDeleteFile(GetTempPath(slot), $"슬롯 {slot} 임시(.tmp)");
        File.WriteAllText(savePath, "{\"version\": 99, \"isInDungeon\": false, \"currentStageLevel\": 1, \"playerGold\": 0}", Utf8NoBom);
        InvalidateCache(slot);
        Debug.Log($"[SaveSystem] [TEST] 슬롯 {slot}에 상위 버전(version=99) 세이브를 주입했습니다: {savePath}");
    }

    private static void EnsureDirectoryForSavePath(string savePath)
    {
        string directory = Path.GetDirectoryName(savePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
#endif
}
