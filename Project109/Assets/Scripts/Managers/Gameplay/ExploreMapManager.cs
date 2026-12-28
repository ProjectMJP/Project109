using System;
using System.Collections.Generic;
using UnityEngine;

public class ExploreMapManager
{
    public ExploreMapData MapData { get; private set; }
    public int CurrentRunSeed { get; private set; }

    private const int LayoutRngSalt = 1;
    private const int NodeTypeRngSalt = 2;
    private const int EventRngSalt = 3;
    private const int ExtraRewardRngSalt = 4;
    private const int TruthKeyRngSalt = 5;
    private const int BattlePoolRngSalt = 6;
    private const int StageSeedRngSalt = 7;
    private const int LinkRngSalt = 8;
    private const int RevealRngSalt = 9;
    private const int BattleFallbackRngSalt = 10;

    private RandomItemPicker<BattleData> battleItemPicker;
    private RandomItemPicker<InteractableData> eventItemPicker;
    private System.Random _revealRng;
    private int _cachedBattleListCount = 0;

    /// <summary>
    /// 전역 UnityEngine.Random을 오염시키지 않는 비영(Non-Zero) 런 시드를 생성합니다.
    /// </summary>
    public static int GenerateNonZeroRunSeed()
    {
        unchecked
        {
            int raw = Guid.NewGuid().GetHashCode() ^ Environment.TickCount;
            return DeriveSubSeed(raw, 0x517CC1B7);
        }
    }

    /// <summary>
    /// 런 시드와 도메인 Salt를 혼합해 독립 서브스트림용 비영 양의 정수 시드를 파생합니다.
    /// </summary>
    internal static int DeriveSubSeed(int baseSeed, int salt)
    {
        unchecked
        {
            uint x = (uint)baseSeed ^ ((uint)salt * 0x9E3779B9u);
            x ^= x >> 16;
            x *= 0x85EBCA6Bu;
            x ^= x >> 13;
            x *= 0xC2B2AE35u;
            x ^= x >> 16;
            int masked = (int)(x & 0x7FFFFFFFu);
            return masked == 0 ? 1 : masked;
        }
    }

    private static void SortBattlesByIdOrdinal(List<BattleData> list)
    {
        if (list == null || list.Count <= 1) return;
        list.Sort((a, b) => string.Compare(
            a != null ? a.ID : string.Empty,
            b != null ? b.ID : string.Empty,
            StringComparison.Ordinal));
    }

    private static void SortInteractablesByIdOrdinal(List<InteractableData> list)
    {
        if (list == null || list.Count <= 1) return;
        list.Sort((a, b) => string.Compare(
            a != null ? a.ID : string.Empty,
            b != null ? b.ID : string.Empty,
            StringComparison.Ordinal));
    }

    [Header("Map Setting")]
    public int StoreNumber = 1;
    public int RestoreNumber = 2;
    public int ForgeNumber = 1;
    public int SecretNumber = 5;
    public int BoxNumber = 1;
    public int EliteNumber = 2;

    public ExploreMapManager()
    {
    }

    private void EnsureBattleItemPicker(System.Random rng = null)
    {
        if (ModLoader.Instance != null && ModLoader.Instance.BattleDatabase != null)
        {
            int battleCount = ModLoader.Instance.BattleDatabase.Count;
            if (battleItemPicker == null || rng != null || (_cachedBattleListCount == 0 && battleCount > 0))
            {
                List<BattleData> sortedBattles = new List<BattleData>(ModLoader.Instance.BattleDatabase.Values);
                SortBattlesByIdOrdinal(sortedBattles);
                System.Random effectiveRng = rng ?? new System.Random(DeriveSubSeed(CurrentRunSeed != 0 ? CurrentRunSeed : 1, BattleFallbackRngSalt));
                battleItemPicker = new RandomItemPicker<BattleData>(sortedBattles, effectiveRng);
                _cachedBattleListCount = battleCount;
            }
        }
        else if (battleItemPicker == null || rng != null)
        {
            System.Random effectiveRng = rng ?? new System.Random(DeriveSubSeed(CurrentRunSeed != 0 ? CurrentRunSeed : 1, BattleFallbackRngSalt));
            battleItemPicker = new RandomItemPicker<BattleData>(new List<BattleData>(), effectiveRng);
            _cachedBattleListCount = 0;
        }
    }

    public void GenerateMap(
        int mapLength,
        int currentMapFloor,
        string locationType = LocationTypeRegistry.DefaultLocationKey,
        bool? enableTruthKeysOverride = null,
        int? runSeedOverride = null)
    {
        string resolvedLocation = LocationTypeRegistry.GetCanonicalKey(locationType);
        if (string.IsNullOrEmpty(resolvedLocation))
        {
            resolvedLocation = LocationTypeRegistry.DefaultLocationKey;
        }

        int resolvedRunSeed = (runSeedOverride.HasValue && runSeedOverride.Value != 0)
            ? runSeedOverride.Value
            : GenerateNonZeroRunSeed();
        CurrentRunSeed = resolvedRunSeed;

        System.Random layoutRng = new System.Random(DeriveSubSeed(resolvedRunSeed, LayoutRngSalt));
        System.Random nodeTypeRng = new System.Random(DeriveSubSeed(resolvedRunSeed, NodeTypeRngSalt));
        System.Random eventRng = new System.Random(DeriveSubSeed(resolvedRunSeed, EventRngSalt));
        System.Random extraRewardRng = new System.Random(DeriveSubSeed(resolvedRunSeed, ExtraRewardRngSalt));
        System.Random truthKeyRng = new System.Random(DeriveSubSeed(resolvedRunSeed, TruthKeyRngSalt));
        System.Random battlePoolRng = new System.Random(DeriveSubSeed(resolvedRunSeed, BattlePoolRngSalt));
        System.Random stageSeedRng = new System.Random(DeriveSubSeed(resolvedRunSeed, StageSeedRngSalt));
        System.Random linkRng = new System.Random(DeriveSubSeed(resolvedRunSeed, LinkRngSalt));
        _revealRng = new System.Random(DeriveSubSeed(resolvedRunSeed, RevealRngSalt));

        MapData = new ExploreMapData
        {
            runSeed = resolvedRunSeed
        };

        if (GameSceneManager.instance != null &&
            GameSceneManager.instance.player != null &&
            GameSceneManager.instance.player.playerStat != null)
        {
            GameSceneManager.instance.player.playerStat.ShopRerollCount = 0;
            if (currentMapFloor <= 0)
            {
                GameSceneManager.instance.player.playerStat.UpgradeRerollUsedCount = 0;
            }
        }

        if (ModLoader.Instance != null)
        {
            List<InteractableData> candidates = ModLoader.Instance.GetRandomInteractablesForFloor(currentMapFloor);
            List<InteractableData> secretPool = FilterSecretEventPool(candidates);
            List<InteractableData> finalEventPool = secretPool.Count > 0 ? secretPool : candidates;
            SortInteractablesByIdOrdinal(finalEventPool);
            eventItemPicker = new RandomItemPicker<InteractableData>(finalEventPool, eventRng);
        }
        else
        {
            eventItemPicker = new RandomItemPicker<InteractableData>(new List<InteractableData>(), eventRng);
        }

        List<List<ExploreNode>> exploreNodeListInSection = new List<List<ExploreNode>>();
        int sectionIndex = 0;
        exploreNodeListInSection.Add(new List<ExploreNode>());

        // 1. 노드 생성 레이아웃 배치
        for (int index = 0; index < mapLength; index++)
        {
            ExploreFloorData floorData = new ExploreFloorData();
            MapData.floors.Add(floorData);

            if (index == 0)
            {
                ExploreNode node = new ExploreNode(index, 0);
                node.isVisited = true;
                node.encounterData.locationType = resolvedLocation;
                node.encounterData.encountType = EncountType.None;
                node.encounterData.interactableDataId = "Region_Start_Shrine_Data";
                floorData.nodes.Add(node);
            }
            else if (index == mapLength - 1)
            {
                ExploreNode node = new ExploreNode(index, 0);
                node.encounterData.locationType = resolvedLocation;
                node.encounterData.encountType = EncountType.Boss;
                floorData.nodes.Add(node);
            }
            else if (index == mapLength / 2)
            {
                ExploreNode nodeRestore = new ExploreNode(index, 0);
                nodeRestore.encounterData.locationType = resolvedLocation;
                nodeRestore.encounterData.encountType = EncountType.Restore;
                nodeRestore.encounterData.interactableDataId = "Restore_Bonfire_Data";
                floorData.nodes.Add(nodeRestore);

                exploreNodeListInSection.Add(new List<ExploreNode>());
                sectionIndex++;
            }
            else
            {
                int createNodeCount = layoutRng.Next(3, 5);
                for (int nIdx = 0; nIdx < createNodeCount; nIdx++)
                {
                    ExploreNode node = new ExploreNode(index, nIdx);
                    node.encounterData.locationType = resolvedLocation;
                    node.encounterData.encountType = EncountType.Battle;
                    floorData.nodes.Add(node);
                    // 1층(고정 일반 전투) 및 보스 직전 층(고정 망각의 샘)은 반구간 특수 노드 덮어쓰기 대상에서 제외
                    if (index != 1 && index != mapLength - 2)
                    {
                        exploreNodeListInSection[sectionIndex].Add(node);
                    }
                }
            }
        }

        // 보스 전 무조건 휴식
        if (mapLength >= 2)
        {
            foreach (ExploreNode node in MapData.floors[mapLength - 2].nodes)
            {
                node.encounterData.encountType = EncountType.Restore;
                node.encounterData.interactableDataId = "Restore_Bonfire_Data";
                node.isNodeChanged = true;
            }
        }

        // 2. 노드 타입 무작위 변경 (엘리트, 상자 등)
        for (int sectionIdx = 0; sectionIdx < exploreNodeListInSection.Count; sectionIdx++)
        {
            ExploreNode currentNode;

            // 천리안 노드
            if (sectionIdx == 0 && exploreNodeListInSection[sectionIdx].Count > 0)
            {
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], exploreNodeListInSection[sectionIdx].Count / 3, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Battle;
                    currentNode.encounterData.extraEncountType = ExtraEncountType.Insight;
                    currentNode.isNodeChanged = true;

                    if (ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase.TryGetValue("Insight_Event_Data", out InteractableData data))
                    {
                        currentNode.encounterData.interactableDataId = data.ID;
                    }
                }
            }

            // 상자 생성
            for (int i = 0; i < BoxNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], exploreNodeListInSection[sectionIdx].Count / 2, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.SecretBox;
                    currentNode.encounterData.interactableDataId = "Reward_Chest_Data";
                    currentNode.isNodeChanged = true;
                }
            }

            // 엘리트 적 생성
            for (int i = 0; i < EliteNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                int startIdx = (sectionIdx == 0) ? (exploreNodeListInSection[sectionIdx].Count / 3) : 0;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], startIdx, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Elite;
                    currentNode.isNodeChanged = true;
                }
            }

            // 대장간/제단(강화 전담) 생성
            for (int i = 0; i < ForgeNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], exploreNodeListInSection[sectionIdx].Count / 3, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Forge;
                    currentNode.encounterData.interactableDataId = "Forge_Altar_Data";
                    currentNode.isNodeChanged = true;
                }
            }

            // 휴식 생성
            for (int i = 0; i < RestoreNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], exploreNodeListInSection[sectionIdx].Count / 3, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Restore;
                    currentNode.encounterData.interactableDataId = "Restore_Bonfire_Data";
                    currentNode.isNodeChanged = true;
                }
            }

            // 상점 생성
            for (int i = 0; i < StoreNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], 0, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Store;
                    currentNode.encounterData.interactableDataId = "Shop_NPC_Data";
                    currentNode.isNodeChanged = true;
                }
            }

            // 시크릿 생성
            for (int i = 0; i < SecretNumber; i++)
            {
                if (exploreNodeListInSection[sectionIdx].Count == 0) continue;
                currentNode = PickAvailableBattleNode(exploreNodeListInSection[sectionIdx], 0, nodeTypeRng);
                if (currentNode != null)
                {
                    currentNode.encounterData.encountType = EncountType.Secret;
                    currentNode.isNodeChanged = true;

                    if (eventItemPicker.TryGetNext(out InteractableData data))
                    {
                        currentNode.encounterData.interactableDataId = data.ID;
                    }
                    else
                    {
                        eventItemPicker.Reset();
                        if (eventItemPicker.TryGetNext(out InteractableData newData))
                        {
                            currentNode.encounterData.interactableDataId = newData.ID;
                        }
                    }
                }
            }
        }

        // 일반 전투 노드 추가 보상 배정
        if (MapData != null && MapData.floors != null)
        {
            for (int i = 0; i < MapData.floors.Count; i++)
            {
                ExploreFloorData floorData = MapData.floors[i];
                if (floorData == null || floorData.nodes == null) continue;

                for (int j = 0; j < floorData.nodes.Count; j++)
                {
                    ExploreNode node = floorData.nodes[j];
                    if (node != null && node.encounterData.encountType == EncountType.Battle && !node.isNodeChanged)
                    {
                        int randomVal = extraRewardRng.Next(0, 3);
                        BattleExtraRewardType rewardType = BattleExtraRewardType.Card;
                        if (randomVal == 1) rewardType = BattleExtraRewardType.Relic;
                        else if (randomVal == 2) rewardType = BattleExtraRewardType.Gold;

                        node.encounterData.battleExtraRewardType = rewardType;
                    }
                }
            }
        }

        bool enableTruthKeys = enableTruthKeysOverride.HasValue
            ? enableTruthKeysOverride.Value
            : (GameSceneManager.instance != null &&
               GameSceneManager.instance.player != null &&
               GameSceneManager.instance.player.AreTruthKeysUnlocked());
        if (enableTruthKeys)
        {
            AssignTruthKeyNodes(mapLength, truthKeyRng);
        }

        SetBattleNodeData(battlePoolRng);
        SetStageVariationData(stageSeedRng);
        LinkNodes(linkRng);
        InitializeNodeVisibility(mapLength);
    }

    /// <summary>
    /// 진엔딩 열쇠 기믹이 활성화된 런에서 에메랄드(강화 엘리트) 및 사파이어(보물 상자) 열쇠 노드를 지정하고
    /// 안개 시야를 관통하는 전역 마커 플래그(bypassFogOfWar)를 설정합니다.
    /// </summary>
    public void AssignTruthKeyNodes(int mapLength, System.Random rng = null)
    {
        if (MapData == null || MapData.floors == null || MapData.floors.Count == 0)
        {
            return;
        }

        int midFloor = mapLength / 2;
        List<ExploreNode> upperElites = new List<ExploreNode>();
        List<ExploreNode> allElites = new List<ExploreNode>();
        List<ExploreNode> allSecretBoxes = new List<ExploreNode>();

        for (int f = 0; f < MapData.floors.Count; f++)
        {
            ExploreFloorData floorData = MapData.floors[f];
            if (floorData == null || floorData.nodes == null) continue;

            for (int n = 0; n < floorData.nodes.Count; n++)
            {
                ExploreNode node = floorData.nodes[n];
                if (node == null || node.encounterData == null) continue;

                if (node.encounterData.encountType == EncountType.Elite)
                {
                    allElites.Add(node);
                    if (node.floor > midFloor && node.floor < mapLength - 2)
                    {
                        upperElites.Add(node);
                    }
                }
                else if (node.encounterData.encountType == EncountType.SecretBox)
                {
                    allSecretBoxes.Add(node);
                }
            }
        }

        System.Random effectiveRng = rng ?? new System.Random(DeriveSubSeed(CurrentRunSeed != 0 ? CurrentRunSeed : 1, TruthKeyRngSalt));

        // 1. 에메랄드 열쇠: 후반 구간(8~12층) 강화 엘리트 우선, 없으면 전체 엘리트 중 선택
        List<ExploreNode> emeraldCandidates = upperElites.Count > 0 ? upperElites : allElites;
        if (emeraldCandidates.Count > 0)
        {
            ExploreNode emeraldNode = emeraldCandidates[effectiveRng.Next(0, emeraldCandidates.Count)];
            emeraldNode.truthKeyType = TruthKeyType.Emerald;
            emeraldNode.bypassFogOfWar = true;
        }

        // 2. 사파이어 열쇠: 보물 상자 노드 중 선택
        if (allSecretBoxes.Count > 0)
        {
            ExploreNode sapphireNode = allSecretBoxes[effectiveRng.Next(0, allSecretBoxes.Count)];
            sapphireNode.truthKeyType = TruthKeyType.Sapphire;
            sapphireNode.bypassFogOfWar = true;
        }
    }

    /// <summary>
    /// 섹션 내에서 아직 변경되지 않은 일반 전투 노드를 안전하게 탐색하여 반환합니다.
    /// 층별 전투/비전투 편중을 방지해 15층 기준 경로 평균 전투 비중이 6~7회에 수렴하도록 분산 배치합니다.
    /// </summary>
    private ExploreNode PickAvailableBattleNode(List<ExploreNode> sectionNodes, int startIndex, System.Random rng)
    {
        if (sectionNodes == null || sectionNodes.Count == 0) return null;
        startIndex = Mathf.Clamp(startIndex, 0, sectionNodes.Count - 1);

        // startIndex 이후 사용 가능한 후보를 수집하고, 현재 미변경(Battle) 비율이 가장 높은 층을 우선 선택
        List<ExploreNode> candidates = new List<ExploreNode>();
        for (int i = startIndex; i < sectionNodes.Count; i++)
        {
            ExploreNode node = sectionNodes[i];
            if (node != null && node.encounterData != null &&
                node.encounterData.encountType == EncountType.Battle && !node.isNodeChanged)
            {
                candidates.Add(node);
            }
        }

        if (candidates.Count == 0)
        {
            for (int i = 0; i < sectionNodes.Count; i++)
            {
                ExploreNode node = sectionNodes[i];
                if (node != null && node.encounterData != null &&
                    node.encounterData.encountType == EncountType.Battle && !node.isNodeChanged)
                {
                    candidates.Add(node);
                }
            }
        }

        if (candidates.Count == 0)
        {
            Debug.LogWarning("[ExploreMapManager] 해당 섹션 내에 변경 가능한 Battle 노드가 부족하여 특수 노드 배정을 건너뜁니다.");
            return null;
        }

        // 층별 미변경 Battle 잔여 수가 가장 많은 층의 후보들 중에서 무작위 선택(층 균등 분산)
        Dictionary<int, int> floorRemainingBattles = new Dictionary<int, int>();
        int maxRemainingInFloor = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            int fl = candidates[i].floor;
            int nextCount = floorRemainingBattles.TryGetValue(fl, out int existing) ? existing + 1 : 1;
            floorRemainingBattles[fl] = nextCount;
            if (nextCount > maxRemainingInFloor)
            {
                maxRemainingInFloor = nextCount;
            }
        }

        List<ExploreNode> topFloorCandidates = new List<ExploreNode>();
        for (int i = 0; i < candidates.Count; i++)
        {
            if (floorRemainingBattles[candidates[i].floor] == maxRemainingInFloor)
            {
                topFloorCandidates.Add(candidates[i]);
            }
        }

        return topFloorCandidates[rng.Next(0, topFloorCandidates.Count)];
    }

    private void SetBattleNodeData(System.Random rng)
    {
        if (MapData == null || MapData.floors == null) return;
        EnsureBattleItemPicker(rng);

        List<BattleData> allBattles = (ModLoader.Instance != null && ModLoader.Instance.BattleDatabase != null)
            ? new List<BattleData>(ModLoader.Instance.BattleDatabase.Values)
            : new List<BattleData>();
        SortBattlesByIdOrdinal(allBattles);

        Dictionary<string, RandomItemPicker<BattleData>> poolPickers = new Dictionary<string, RandomItemPicker<BattleData>>(StringComparer.Ordinal);

        for (int i = 0; i < MapData.floors.Count; i++)
        {
            List<ExploreNode> floorNodes = MapData.floors[i] != null ? MapData.floors[i].nodes : null;
            if (floorNodes == null) continue;

            for (int j = 0; j < floorNodes.Count; j++)
            {
                ExploreNode node = floorNodes[j];
                if (node == null || node.encounterData == null) continue;
                var enc = node.encounterData;
                if (!enc.encountType.IsCombat()) continue;

                string locationKey = LocationTypeRegistry.GetCanonicalKey(enc.locationType);
                if (string.IsNullOrEmpty(locationKey))
                {
                    locationKey = LocationTypeRegistry.DefaultLocationKey;
                }
                bool isEarlyNormal = enc.encountType == EncountType.Battle && node.floor <= 5;
                EncounterProgressionTier tier = EncounterSpawnResolver.GetProgressionTier(node.floor);
                string tierKey = enc.encountType == EncountType.Battle
                    ? $"{tier}_{(isEarlyNormal ? "L1" : "L2")}"
                    : tier.ToString();
                string poolKey = $"{locationKey}|{enc.encountType}|{tierKey}";

                if (!poolPickers.TryGetValue(poolKey, out RandomItemPicker<BattleData> picker))
                {
                    List<BattleData> filtered = FilterBattlePool(allBattles, locationKey, enc.encountType, node.floor);
                    SortBattlesByIdOrdinal(filtered);
                    picker = new RandomItemPicker<BattleData>(filtered, rng);
                    poolPickers[poolKey] = picker;
                }

                if (picker.TryGetNext(out BattleData data))
                {
                    enc.battleDataId = data.ID;
                }
                else
                {
                    picker.Reset();
                    if (picker.TryGetNext(out BattleData newData))
                    {
                        enc.battleDataId = newData.ID;
                    }
                    else if (battleItemPicker != null && battleItemPicker.TryGetNext(out BattleData fallbackData))
                    {
                        enc.battleDataId = fallbackData.ID;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 노드의 지역(battleLocation), 인카운터 타입(Battle/Elite/Boss), 층수(초반 1~5층 vs 중후반 6~14층)에 따라
    /// BattleData 조우 풀을 엄격하게 분리 필터링합니다.
    /// </summary>
    private static List<BattleData> FilterBattlePool(
        List<BattleData> allBattles,
        string locationKey,
        EncountType targetType,
        int floor)
    {
        List<BattleData> result = new List<BattleData>();
        if (allBattles == null || allBattles.Count == 0) return result;

        string expectedTypeStr = targetType.ToString();
        bool wantEarly = targetType == EncountType.Battle && floor <= 5;
        EncounterProgressionTier tier = EncounterSpawnResolver.GetProgressionTier(floor);

        // 0순위 (후반 전용 풀이 존재할 때): 지역 + encountType + Late 구간(8층 이상)에서 level >= 3 우선
        if (targetType == EncountType.Battle && tier == EncounterProgressionTier.Late)
        {
            for (int i = 0; i < allBattles.Count; i++)
            {
                BattleData b = allBattles[i];
                if (b == null) continue;
                if (!MatchesBattleLocation(b, locationKey)) continue;
                if (!MatchesBattleEncountType(b, expectedTypeStr)) continue;
                if (b.battleAppearLevel < 3) continue;
                result.Add(b);
            }
            if (result.Count > 0) return result;
        }

        // 1순위: 지역 + encountType + 층 티어(초반 1~5층: level <= 1, 중후반 6~14층: level >= 2) 모두 일치
        for (int i = 0; i < allBattles.Count; i++)
        {
            BattleData b = allBattles[i];
            if (b == null) continue;
            if (!MatchesBattleLocation(b, locationKey)) continue;
            if (!MatchesBattleEncountType(b, expectedTypeStr)) continue;
            if (targetType == EncountType.Battle && !MatchesNormalTier(b, wantEarly)) continue;
            result.Add(b);
        }
        if (result.Count > 0) return result;

        // 2순위: 지역 + encountType 일치 (층 티어 완화)
        for (int i = 0; i < allBattles.Count; i++)
        {
            BattleData b = allBattles[i];
            if (b == null) continue;
            if (!MatchesBattleLocation(b, locationKey)) continue;
            if (!MatchesBattleEncountType(b, expectedTypeStr)) continue;
            result.Add(b);
        }
        if (result.Count > 0) return result;

        // 3순위: 지역 무관 동일 encountType 일치 (테스트 DB 및 향후 2~3막 폴백)
        for (int i = 0; i < allBattles.Count; i++)
        {
            BattleData b = allBattles[i];
            if (b == null) continue;
            if (!MatchesBattleEncountType(b, expectedTypeStr)) continue;
            result.Add(b);
        }
        return result;
    }

    private static bool MatchesBattleLocation(BattleData battle, string locationKey)
    {
        if (string.IsNullOrEmpty(battle.battleLocation) || string.IsNullOrEmpty(locationKey)) return true;
        return LocationTypeRegistry.AreEqual(battle.battleLocation, locationKey);
    }

    private static bool MatchesBattleEncountType(BattleData battle, string expectedTypeStr)
    {
        string actual = string.IsNullOrWhiteSpace(battle.encountType) ? "Battle" : battle.encountType.Trim();
        return string.Equals(actual, expectedTypeStr, System.StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesNormalTier(BattleData battle, bool wantEarly)
    {
        return wantEarly ? battle.battleAppearLevel <= 1 : battle.battleAppearLevel >= 2;
    }

    /// <summary>
    /// 탐험 맵 내 모든 노드에 스테이지 스폰 시드(stageSeed)와 맵 에셋 ID(mapDataId)를 사전 배정하여
    /// 세이브·로드 시 맵 구성 및 유닛 초기 배치가 일관되게 유지되도록 합니다.
    /// </summary>
    private void SetStageVariationData(System.Random stageSeedRng)
    {
        if (MapData == null || MapData.floors == null) return;

        for (int i = 0; i < MapData.floors.Count; i++)
        {
            List<ExploreNode> floorNodes = MapData.floors[i] != null ? MapData.floors[i].nodes : null;
            if (floorNodes == null) continue;

            for (int j = 0; j < floorNodes.Count; j++)
            {
                ExploreNode node = floorNodes[j];
                if (node == null || node.encounterData == null) continue;

                EncounterData enc = node.encounterData;
                if (enc.stageSeed == 0)
                {
                    enc.stageSeed = stageSeedRng.Next(1, int.MaxValue);
                }

                if (string.IsNullOrEmpty(enc.mapDataId))
                {
                    string canonicalLocation = LocationTypeRegistry.GetCanonicalKey(enc.locationType);
                    if (string.IsNullOrEmpty(canonicalLocation))
                    {
                        canonicalLocation = LocationTypeRegistry.DefaultLocationKey;
                    }

                    MapDataSO resolved = StageManager.ResolveMapData(
                        canonicalLocation,
                        enc.encountType,
                        preferredMapDataId: null,
                        stageSeed: enc.stageSeed,
                        logDiagnostics: false);

                    if (resolved != null)
                    {
                        enc.mapDataId = resolved.ID;
                    }
                }
            }
        }
    }

    private static void AddUniqueNextNodeIndex(ExploreNode node, int nextIndex)
    {
        if (node == null || node.nextNodeIndices == null) return;
        if (!node.nextNodeIndices.Contains(nextIndex))
        {
            node.nextNodeIndices.Add(nextIndex);
        }
    }

    private void LinkNodes(System.Random linkRng)
    {
        if (MapData == null || MapData.floors == null) return;

        for (int i = 0; i < MapData.floors.Count - 1; i++)
        {
            ExploreFloorData currentFloorData = MapData.floors[i];
            ExploreFloorData nextFloorData = MapData.floors[i + 1];
            List<ExploreNode> currentFloorNodes = currentFloorData != null ? currentFloorData.nodes : null;
            List<ExploreNode> nextFloorNodes = nextFloorData != null ? nextFloorData.nodes : null;
            if (currentFloorNodes == null || nextFloorNodes == null || currentFloorNodes.Count == 0 || nextFloorNodes.Count == 0)
            {
                continue;
            }

            if (currentFloorNodes.Count == 1)
            {
                int currentNodeCount = 0;
                int nextNodeCount = 0;
                while (nextNodeCount < nextFloorNodes.Count)
                {
                    AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                    nextNodeCount++;
                }
            }
            else if (nextFloorNodes.Count == 1)
            {
                int currentNodeCount = 0;
                int nextNodeCount = 0;
                while (currentNodeCount < currentFloorNodes.Count)
                {
                    AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                    currentNodeCount++;
                }
            }
            else if (currentFloorNodes.Count < nextFloorNodes.Count)
            {
                int currentNodeCount = 0;
                int nextNodeCount = 0;
                int randomNodeNumber = linkRng.Next(0, currentFloorNodes.Count);

                while (currentNodeCount < currentFloorNodes.Count && nextNodeCount < nextFloorNodes.Count)
                {
                    if (currentNodeCount == randomNodeNumber)
                    {
                        while (currentFloorNodes.Count - currentNodeCount + 1 < nextFloorNodes.Count - nextNodeCount)
                        {
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                            nextNodeCount++;
                        }
                    }

                    AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                    
                    if (nextNodeCount + 1 < nextFloorNodes.Count)
                    {
                        if (linkRng.Next(0, 10) % 2 == 0 || currentNodeCount == 0 || currentNodeCount == currentFloorNodes.Count - 1)
                        {
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount + 1);
                            nextNodeCount++;
                        }
                        else
                        {
                            nextNodeCount++;
                        }
                    }

                    if (currentNodeCount == currentFloorNodes.Count - 1 && nextNodeCount < nextFloorNodes.Count - 1)
                    {
                        while (nextNodeCount < nextFloorNodes.Count)
                        {
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                            nextNodeCount++;
                        }
                    }

                    currentNodeCount++;
                }
            }
            else
            {
                int currentNodeCount = 0;
                int nextNodeCount = 0;
                bool recentlyIgnoreNode = false;
                int randomNodeNumber = linkRng.Next(0, nextFloorNodes.Count);

                while (currentNodeCount < currentFloorNodes.Count && nextNodeCount < nextFloorNodes.Count)
                {
                    AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                    
                    if (nextNodeCount == randomNodeNumber)
                    {
                        while (currentFloorNodes.Count - currentNodeCount > nextFloorNodes.Count - nextNodeCount)
                        {
                            if (currentNodeCount + 1 < currentFloorNodes.Count)
                            {
                                currentNodeCount++;
                                AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                            }
                            else
                            {
                                break;
                            }
                        }
                        if (currentNodeCount + 1 < currentFloorNodes.Count)
                        {
                            currentNodeCount++;
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                        }
                    }

                    if (nextNodeCount + 1 < nextFloorNodes.Count)
                    {
                        if (linkRng.Next(0, 10) % 2 == 0 || recentlyIgnoreNode || currentNodeCount == 0 || currentNodeCount == currentFloorNodes.Count - 1)
                        {
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount + 1);
                            nextNodeCount++;
                            recentlyIgnoreNode = false;
                        }
                        else
                        {
                            recentlyIgnoreNode = true;
                        }
                    }

                    if (currentNodeCount == currentFloorNodes.Count - 1 && nextNodeCount < nextFloorNodes.Count - 1)
                    {
                        while (nextNodeCount < nextFloorNodes.Count)
                        {
                            AddUniqueNextNodeIndex(currentFloorNodes[currentNodeCount], nextNodeCount);
                            nextNodeCount++;
                        }
                    }

                    currentNodeCount++;
                }
            }
        }

        EnsureAllFloorNodesLinked();
        if (!ValidateGraphReachability(MapData, out string diagnosticError))
        {
            Debug.LogError($"[ExploreMapManager] 탐험 맵 그래프 도달성 검증 실패 (runSeed={CurrentRunSeed}): {diagnosticError}");
        }
    }

    /// <summary>
    /// 인접 층 사이에서 out-degree=0 또는 in-degree=0 고립 노드가 남지 않도록 비례 인덱스로 최소 간선을 보정합니다.
    /// </summary>
    private void EnsureAllFloorNodesLinked()
    {
        if (MapData == null || MapData.floors == null) return;

        for (int f = 0; f < MapData.floors.Count - 1; f++)
        {
            List<ExploreNode> curNodes = MapData.floors[f] != null ? MapData.floors[f].nodes : null;
            List<ExploreNode> nextNodes = MapData.floors[f + 1] != null ? MapData.floors[f + 1].nodes : null;
            if (curNodes == null || nextNodes == null || curNodes.Count == 0 || nextNodes.Count == 0)
            {
                continue;
            }

            bool[] hasIncoming = new bool[nextNodes.Count];
            for (int i = 0; i < curNodes.Count; i++)
            {
                ExploreNode node = curNodes[i];
                if (node == null) continue;
                if (node.nextNodeIndices == null)
                {
                    node.nextNodeIndices = new List<int>();
                }

                if (node.nextNodeIndices.Count == 0)
                {
                    int mappedNext = Mathf.Clamp(
                        Mathf.RoundToInt(((float)i / Mathf.Max(1, curNodes.Count - 1)) * (nextNodes.Count - 1)),
                        0,
                        nextNodes.Count - 1);
                    AddUniqueNextNodeIndex(node, mappedNext);
                }

                for (int k = 0; k < node.nextNodeIndices.Count; k++)
                {
                    int nextIdx = node.nextNodeIndices[k];
                    if (nextIdx >= 0 && nextIdx < nextNodes.Count)
                    {
                        hasIncoming[nextIdx] = true;
                    }
                }
            }

            for (int m = 0; m < nextNodes.Count; m++)
            {
                if (!hasIncoming[m])
                {
                    int mappedPrev = Mathf.Clamp(
                        Mathf.RoundToInt(((float)m / Mathf.Max(1, nextNodes.Count - 1)) * (curNodes.Count - 1)),
                        0,
                        curNodes.Count - 1);
                    AddUniqueNextNodeIndex(curNodes[mappedPrev], m);
                }
            }
        }
    }

    /// <summary>
    /// 탐험 맵 DAG의 in-degree/out-degree 무결성 및 0층→전 노드 정방향 BFS·최상층→전 노드 역방향 BFS 도달성을 검증합니다.
    /// </summary>
    public static bool ValidateGraphReachability(ExploreMapData mapData, out string diagnosticError)
    {
        diagnosticError = null;
        if (mapData == null || mapData.floors == null || mapData.floors.Count == 0)
        {
            diagnosticError = "맵 데이터가 비어 있습니다.";
            return false;
        }

        int floorCount = mapData.floors.Count;
        int totalNodes = 0;
        var inDegrees = new int[floorCount][];
        var reverseAdjacency = new List<int>[floorCount][];

        for (int f = 0; f < floorCount; f++)
        {
            List<ExploreNode> nodes = mapData.floors[f] != null ? mapData.floors[f].nodes : null;
            if (nodes == null || nodes.Count == 0)
            {
                diagnosticError = $"{f}층에 노드가 없습니다.";
                return false;
            }

            inDegrees[f] = new int[nodes.Count];
            reverseAdjacency[f] = new List<int>[nodes.Count];
            for (int n = 0; n < nodes.Count; n++)
            {
                ExploreNode node = nodes[n];
                if (node == null || node.floor != f || node.index != n)
                {
                    string actualCoord = node != null ? $"{node.floor},{node.index}" : "null";
                    diagnosticError = $"({f},{n}) 위치의 노드가 null이거나 좌표({actualCoord})가 불일치합니다.";
                    return false;
                }
                reverseAdjacency[f][n] = new List<int>();
            }
            totalNodes += nodes.Count;
        }

        for (int f = 0; f < floorCount - 1; f++)
        {
            List<ExploreNode> curNodes = mapData.floors[f].nodes;
            int nextCount = mapData.floors[f + 1].nodes.Count;
            for (int i = 0; i < curNodes.Count; i++)
            {
                ExploreNode node = curNodes[i];
                if (node == null || node.nextNodeIndices == null || node.nextNodeIndices.Count == 0)
                {
                    diagnosticError = $"({f},{i}) 노드의 out-degree가 0입니다.";
                    return false;
                }

                for (int k = 0; k < node.nextNodeIndices.Count; k++)
                {
                    int nextIdx = node.nextNodeIndices[k];
                    if (nextIdx < 0 || nextIdx >= nextCount)
                    {
                        diagnosticError = $"({f},{i}) 노드가 유효하지 않은 다음 노드 인덱스({nextIdx})를 가리킵니다.";
                        return false;
                    }

                    inDegrees[f + 1][nextIdx]++;
                    reverseAdjacency[f + 1][nextIdx].Add(i);
                }
            }
        }

        for (int f = 1; f < floorCount; f++)
        {
            for (int n = 0; n < inDegrees[f].Length; n++)
            {
                if (inDegrees[f][n] <= 0)
                {
                    diagnosticError = $"({f},{n}) 노드의 in-degree가 0입니다.";
                    return false;
                }
            }
        }

        ExploreNode startNode = mapData.floors[0].nodes[0];
        if (startNode == null)
        {
            diagnosticError = "0층 시작 노드(0,0)가 null입니다.";
            return false;
        }

        var forwardReachable = new HashSet<ExploreNode>();
        CollectReachableNodes(mapData, startNode, forwardReachable);
        if (forwardReachable.Count != totalNodes)
        {
            diagnosticError = $"정방향 BFS 도달 노드 수({forwardReachable.Count})가 전체 노드 수({totalNodes})와 일치하지 않습니다.";
            return false;
        }

        var backwardReachable = new HashSet<ExploreNode>();
        var queue = new Queue<ExploreNode>();
        List<ExploreNode> topNodes = mapData.floors[floorCount - 1].nodes;
        for (int n = 0; n < topNodes.Count; n++)
        {
            if (topNodes[n] != null && backwardReachable.Add(topNodes[n]))
            {
                queue.Enqueue(topNodes[n]);
            }
        }

        while (queue.Count > 0)
        {
            ExploreNode node = queue.Dequeue();
            if (node.floor <= 0) continue;

            List<int> prevIndices = reverseAdjacency[node.floor][node.index];
            for (int i = 0; i < prevIndices.Count; i++)
            {
                ExploreNode prevNode = mapData.floors[node.floor - 1].nodes[prevIndices[i]];
                if (prevNode != null && backwardReachable.Add(prevNode))
                {
                    queue.Enqueue(prevNode);
                }
            }
        }

        if (backwardReachable.Count != totalNodes)
        {
            diagnosticError = $"역방향 BFS(최상층 도달 가능) 노드 수({backwardReachable.Count})가 전체 노드 수({totalNodes})와 일치하지 않습니다.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 맵 생성 직후 플레이어 시야 범위(기본 3층) 및 중간 거점 노드의 공개 상태를 초기화합니다.
    /// </summary>
    public void InitializeNodeVisibility(int mapLength)
    {
        if (MapData == null || MapData.floors == null) return;

        int checkLength = GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null
            ? Mathf.Max(0, GameSceneManager.instance.player.playerStat.MapFloorCheckLength)
            : 3;

        int midFloor = mapLength / 2;

        for (int floor = 0; floor < MapData.floors.Count; floor++)
        {
            ExploreFloorData floorData = MapData.floors[floor];
            if (floorData == null || floorData.nodes == null) continue;

            // 0층 기준 현재 층(0층) + 앞 checkLength층(기본 1~3층) 및 중간 거점(7층) 공개
            bool shouldReveal = (floor <= checkLength) || (floor == midFloor);
            foreach (var node in floorData.nodes)
            {
                if (node != null)
                {
                    node.isRevealed = shouldReveal;
                }
            }
        }
    }

    /// <summary>
    /// 맵의 모든 노드를 공개(Reveal)합니다.
    /// </summary>
    public void RevealAllNodes()
    {
        if (MapData == null || MapData.floors == null) return;

        foreach (var floorData in MapData.floors)
        {
            if (floorData == null || floorData.nodes == null) continue;

            foreach (var node in floorData.nodes)
            {
                if (node != null)
                {
                    node.isRevealed = true;
                }
            }
        }
    }

    /// <summary>
    /// 특정 인카운터 타입의 모든 노드를 공개(Reveal)합니다.
    /// </summary>
    public void RevealNodesByType(EncountType type)
    {
        if (MapData == null || MapData.floors == null) return;

        foreach (var floorData in MapData.floors)
        {
            if (floorData == null || floorData.nodes == null) continue;

            foreach (var node in floorData.nodes)
            {
                if (node != null && node.encounterData != null && node.encounterData.encountType == type)
                {
                    node.isRevealed = true;
                }
            }
        }
    }

    /// <summary>
    /// 현재 층을 기준으로 플레이어의 시야(checkLength) 내에 있는 노드들을 공개(Reveal)합니다.
    /// </summary>
    public void RevealNodesByFloor(int currentFloor, int checkLength)
    {
        if (MapData == null || MapData.floors == null) return;

        int clampedCheckLength = Mathf.Max(0, checkLength);
        int startFloor = Mathf.Max(0, currentFloor);
        int endFloorInclusive = Mathf.Min(MapData.floors.Count - 1, currentFloor + clampedCheckLength);
        for (int floor = startFloor; floor <= endFloorInclusive; floor++)
        {
            ExploreFloorData floorData = MapData.floors[floor];
            if (floorData == null || floorData.nodes == null) continue;

            foreach (var node in floorData.nodes)
            {
                if (node != null)
                {
                    node.isRevealed = true;
                }
            }
        }
    }

    /// <summary>
    /// 아직 공개되지 않은 노드 중 하나를 무작위로 공개(Reveal)합니다.
    /// </summary>
    public void RevealRandomNode()
    {
        if (MapData == null || MapData.floors == null) return;

        List<ExploreNode> hiddenNodes = new List<ExploreNode>();
        foreach (var floorData in MapData.floors)
        {
            if (floorData == null || floorData.nodes == null) continue;

            foreach (var node in floorData.nodes)
            {
                if (node != null && !node.isRevealed)
                {
                    hiddenNodes.Add(node);
                }
            }
        }

        if (hiddenNodes.Count > 0)
        {
            if (_revealRng == null)
            {
                _revealRng = new System.Random(DeriveSubSeed(CurrentRunSeed != 0 ? CurrentRunSeed : GenerateNonZeroRunSeed(), RevealRngSalt));
            }
            int randIdx = _revealRng.Next(0, hiddenNodes.Count);
            hiddenNodes[randIdx].isRevealed = true;
        }
    }

    /// <summary>
    /// 현재 노드(currentNode)에서 앞으로 진행 가능한 모든 도달 가능 노드(현재 노드 포함)를 BFS로 수집합니다.
    /// </summary>
    public static void CollectReachableNodes(
        ExploreMapData mapData,
        ExploreNode currentNode,
        HashSet<ExploreNode> outputReachable,
        Queue<ExploreNode> scratchQueue = null)
    {
        if (outputReachable == null)
        {
            return;
        }

        outputReachable.Clear();
        if (mapData == null || mapData.floors == null || currentNode == null)
        {
            return;
        }

        Queue<ExploreNode> queue = scratchQueue ?? new Queue<ExploreNode>();
        queue.Clear();

        outputReachable.Add(currentNode);
        queue.Enqueue(currentNode);

        while (queue.Count > 0)
        {
            ExploreNode node = queue.Dequeue();
            if (node == null || node.nextNodeIndices == null)
            {
                continue;
            }

            int nextFloor = node.floor + 1;
            if (nextFloor < 0 || nextFloor >= mapData.floors.Count)
            {
                continue;
            }

            ExploreFloorData nextFloorData = mapData.floors[nextFloor];
            List<ExploreNode> nextFloorNodes = nextFloorData != null ? nextFloorData.nodes : null;
            if (nextFloorNodes == null || nextFloorNodes.Count == 0)
            {
                continue;
            }

            for (int i = 0; i < node.nextNodeIndices.Count; i++)
            {
                int nextIdx = node.nextNodeIndices[i];
                if (nextIdx < 0 || nextIdx >= nextFloorNodes.Count)
                {
                    continue;
                }

                ExploreNode nextNode = nextFloorNodes[nextIdx];
                if (nextNode != null && outputReachable.Add(nextNode))
                {
                    queue.Enqueue(nextNode);
                }
            }
        }
    }

    /// <summary>
    /// 세이브 파일이나 외부 데이터로부터 탐험 맵 데이터를 직접 복원 주입합니다.
    /// </summary>
    public void RestoreMapData(ExploreMapData data)
    {
        MapData = data;
        CurrentRunSeed = data != null ? data.runSeed : 0;
        _revealRng = CurrentRunSeed != 0
            ? new System.Random(DeriveSubSeed(CurrentRunSeed, RevealRngSalt))
            : null;
    }

    private static readonly HashSet<string> NonRandomSecretInteractableIds = new HashSet<string>(System.StringComparer.Ordinal)
    {
        "Region_Start_Shrine_Data",
        "Restore_Bonfire_Data",
        "Forge_Altar_Data",
        "Insight_Event_Data",
        "Event_Test_Data"
    };

    private static List<InteractableData> FilterSecretEventPool(List<InteractableData> candidates)
    {
        List<InteractableData> filtered = new List<InteractableData>();
        if (candidates == null) return filtered;

        for (int i = 0; i < candidates.Count; i++)
        {
            InteractableData data = candidates[i];
            if (data == null || string.IsNullOrEmpty(data.ID)) continue;
            if (NonRandomSecretInteractableIds.Contains(data.ID)) continue;
            filtered.Add(data);
        }

        return filtered;
    }

    /// <summary>
    /// 현재 보관 중인 맵 데이터를 완전히 비워 초기화합니다.
    /// </summary>
    public void ClearMap()
    {
        MapData = null;
        CurrentRunSeed = 0;
        _revealRng = null;
    }
}

