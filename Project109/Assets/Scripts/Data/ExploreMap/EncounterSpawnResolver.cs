using System;
using System.Collections.Generic;

/// <summary>
/// 탐험 맵 층수(0~14층 기준)에 따른 전투 조우 진행 구간입니다.
/// </summary>
public enum EncounterProgressionTier
{
    Early = 0, // 초반 (1~3층)
    Mid = 1,   // 중반 (4~7층)
    Late = 2   // 후반 (8~14층)
}

/// <summary>
/// 특정 조우에 적용되는 위협도 예산 및 마릿수 제약 프로파일입니다.
/// </summary>
public readonly struct EncounterSpawnProfile
{
    public readonly int ThreatBudget;
    public readonly int MinEnemyCount;
    public readonly int MaxEnemyCount;

    public EncounterSpawnProfile(int threatBudget, int minEnemyCount, int maxEnemyCount)
    {
        ThreatBudget = Math.Max(1, threatBudget);
        MaxEnemyCount = Math.Max(1, maxEnemyCount);
        MinEnemyCount = Math.Max(1, Math.Min(minEnemyCount, MaxEnemyCount));
    }
}

/// <summary>
/// 진행도(층수)·조우 타입·몬스터 위협도 코스트(threatCost)·시드(stageSeed)를 기반으로
/// BattleData의 후보 풀(monsterNames)에서 실제 스폰할 몬스터 조합을 결정론적으로 조립합니다.
/// </summary>
public static class EncounterSpawnResolver
{
    public const int EarlyMaxFloor = 3;
    public const int MidMaxFloor = 7;
    public const int DefaultThreatCost = 1;
    private const int EnemyCompositionSeedSalt = 4;

    /// <summary>
    /// 층수에 대응하는 진행 구간(Early/Mid/Late)을 반환합니다.
    /// </summary>
    public static EncounterProgressionTier GetProgressionTier(int floor)
    {
        if (floor <= EarlyMaxFloor) return EncounterProgressionTier.Early;
        if (floor <= MidMaxFloor) return EncounterProgressionTier.Mid;
        return EncounterProgressionTier.Late;
    }

    /// <summary>
    /// 조우 타입과 층수에 따른 기본 위협도 예산 및 마릿수 상한 프로파일을 반환합니다.
    /// </summary>
    public static EncounterSpawnProfile GetDefaultProfile(EncountType encountType, int floor)
    {
        switch (encountType)
        {
            case EncountType.Boss:
                return new EncounterSpawnProfile(threatBudget: 12, minEnemyCount: 1, maxEnemyCount: 5);

            case EncountType.Elite:
                if (floor <= 6)
                {
                    return new EncounterSpawnProfile(threatBudget: 6, minEnemyCount: 2, maxEnemyCount: 3);
                }
                return new EncounterSpawnProfile(threatBudget: 8, minEnemyCount: 3, maxEnemyCount: 4);

            case EncountType.Battle:
            default:
                if (floor <= 1)
                {
                    return new EncounterSpawnProfile(threatBudget: 3, minEnemyCount: 2, maxEnemyCount: 3);
                }
                if (floor <= EarlyMaxFloor)
                {
                    return new EncounterSpawnProfile(threatBudget: 4, minEnemyCount: 2, maxEnemyCount: 3);
                }
                if (floor <= MidMaxFloor)
                {
                    return new EncounterSpawnProfile(threatBudget: 6, minEnemyCount: 3, maxEnemyCount: 4);
                }
                return new EncounterSpawnProfile(threatBudget: 9, minEnemyCount: 4, maxEnemyCount: 5);
        }
    }

    /// <summary>
    /// 몬스터 ID의 위협도 코스트를 조회합니다. 미등록이거나 1 미만이면 기본값(1)을 반환합니다.
    /// </summary>
    public static int GetThreatCost(string monsterId, IReadOnlyDictionary<string, NPCUnitData> npcDatabase)
    {
        if (!string.IsNullOrEmpty(monsterId) &&
            npcDatabase != null &&
            npcDatabase.TryGetValue(monsterId, out NPCUnitData unit) &&
            unit != null &&
            unit.threatCost > 0)
        {
            return unit.threatCost;
        }
        return DefaultThreatCost;
    }

    /// <summary>
    /// BattleData의 후보 몬스터 목록(monsterNames)에서 예산 및 마릿수 상한을 만족하는 최종 스폰 목록을 반환합니다.
    /// floor가 0 미만이고 BattleData에도 별도 제약이 지정되지 않은 경우 monsterNames 전체를 그대로 반환합니다.
    /// </summary>
    public static List<string> ResolveSpawnList(
        BattleData battleData,
        EncountType encountType,
        int floor,
        int stageSeed,
        IReadOnlyDictionary<string, NPCUnitData> npcDatabase)
    {
        List<string> selected = new List<string>();
        if (battleData == null || battleData.monsterNames == null || battleData.monsterNames.Count == 0)
        {
            return selected;
        }

        // 유효한 후보 풀 수집
        List<string> remainingPool = new List<string>(battleData.monsterNames.Count);
        for (int i = 0; i < battleData.monsterNames.Count; i++)
        {
            string id = battleData.monsterNames[i];
            if (!string.IsNullOrEmpty(id))
            {
                remainingPool.Add(id);
            }
        }

        if (remainingPool.Count == 0)
        {
            return selected;
        }

        bool hasExplicitOverride = battleData.threatBudget > 0
            || battleData.minEnemyCount > 0
            || battleData.maxEnemyCount > 0
            || (battleData.requiredMonsters != null && battleData.requiredMonsters.Count > 0);

        if (floor < 0 && !hasExplicitOverride)
        {
            return remainingPool;
        }

        EncounterSpawnProfile baseProfile = floor >= 0
            ? GetDefaultProfile(encountType, floor)
            : new EncounterSpawnProfile(int.MaxValue / 4, 1, remainingPool.Count);

        int threatBudget = battleData.threatBudget > 0 ? battleData.threatBudget : baseProfile.ThreatBudget;
        int maxEnemyCount = battleData.maxEnemyCount > 0 ? battleData.maxEnemyCount : baseProfile.MaxEnemyCount;
        maxEnemyCount = Math.Max(1, Math.Min(maxEnemyCount, remainingPool.Count + (battleData.requiredMonsters != null ? battleData.requiredMonsters.Count : 0)));

        int requestedMin = battleData.minEnemyCount > 0 ? battleData.minEnemyCount : baseProfile.MinEnemyCount;
        int spentBudget = 0;

        // 1. 필수 몬스터(엘리트/보스 본체 등) 우선 배정
        if (battleData.requiredMonsters != null)
        {
            for (int i = 0; i < battleData.requiredMonsters.Count; i++)
            {
                if (selected.Count >= maxEnemyCount) break;
                string reqId = battleData.requiredMonsters[i];
                if (string.IsNullOrEmpty(reqId)) continue;

                selected.Add(reqId);
                spentBudget += GetThreatCost(reqId, npcDatabase);

                int poolIdx = remainingPool.IndexOf(reqId);
                if (poolIdx >= 0)
                {
                    remainingPool.RemoveAt(poolIdx);
                }
            }
        }

        int totalAvailable = selected.Count + remainingPool.Count;
        int minEnemyCount = Math.Max(1, Math.Min(requestedMin, Math.Min(maxEnemyCount, totalAvailable)));

        if (selected.Count >= maxEnemyCount || remainingPool.Count == 0)
        {
            return selected;
        }

        // 2. 결정론적 셔플 (stageSeed == 0이면 battleId/encountType/floor 기반 폴백 시드를 사용하여 전역 UnityEngine.Random 미오염)
        if (remainingPool.Count > 1)
        {
            int effectiveSeed = stageSeed != 0
                ? stageSeed
                : ComputeFallbackSeed(battleData.ID, encountType, floor);
            remainingPool.Shuffle(new Random(DeriveSubSeed(effectiveSeed, EnemyCompositionSeedSalt)));
        }

        // 각 후보의 코스트 캐싱
        int poolCount = remainingPool.Count;
        int[] costs = new int[poolCount];
        bool[] used = new bool[poolCount];
        for (int i = 0; i < poolCount; i++)
        {
            costs[i] = GetThreatCost(remainingPool[i], npcDatabase);
        }

        // 3. 1차 패스: 예산과 마릿수 상한 내에서 채우되, 최소 마릿수 달성을 위한 잔여 예산 예약
        for (int i = 0; i < poolCount; i++)
        {
            if (selected.Count >= maxEnemyCount) break;
            if (used[i]) continue;

            int candidateCost = costs[i];
            if (spentBudget + candidateCost > threatBudget) continue;

            if (selected.Count + 1 < minEnemyCount)
            {
                int neededAfterThis = minEnemyCount - (selected.Count + 1);
                int reservedMinCost = ComputeCheapestRemainingCost(costs, used, i, neededAfterThis);
                if (spentBudget + candidateCost + reservedMinCost > threatBudget)
                {
                    continue;
                }
            }

            selected.Add(remainingPool[i]);
            spentBudget += candidateCost;
            used[i] = true;
        }

        // 4. 2차 패스: 예산 제약으로 minEnemyCount에 미달한 경우 가장 저렴한 미사용 후보부터 채워 소프트락 방지
        while (selected.Count < minEnemyCount)
        {
            int cheapestIdx = -1;
            int cheapestCost = int.MaxValue;
            for (int i = 0; i < poolCount; i++)
            {
                if (used[i]) continue;
                if (costs[i] < cheapestCost)
                {
                    cheapestCost = costs[i];
                    cheapestIdx = i;
                }
            }

            if (cheapestIdx < 0) break;

            selected.Add(remainingPool[cheapestIdx]);
            used[cheapestIdx] = true;
        }

        return selected;
    }

    private static int ComputeCheapestRemainingCost(int[] costs, bool[] used, int excludeIndex, int count)
    {
        if (count <= 0) return 0;

        List<int> candidates = new List<int>(costs.Length);
        for (int i = 0; i < costs.Length; i++)
        {
            if (i == excludeIndex || used[i]) continue;
            candidates.Add(costs[i]);
        }

        if (candidates.Count < count) return int.MaxValue / 4;

        candidates.Sort();
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += candidates[i];
        }
        return sum;
    }

    /// <summary>
    /// stageSeed가 0(미지정)일 때 전역 RNG 대신 사용할 안정적인 결정론적 폴백 시드를 계산합니다.
    /// </summary>
    public static int ComputeFallbackSeed(string battleId, EncountType encountType, int floor)
    {
        unchecked
        {
            uint hash = 2166136261u;
            if (!string.IsNullOrEmpty(battleId))
            {
                for (int i = 0; i < battleId.Length; i++)
                {
                    hash ^= battleId[i];
                    hash *= 16777619u;
                }
            }
            hash = (hash ^ (uint)encountType) * 16777619u;
            hash = (hash ^ (uint)floor) * 16777619u;
            int masked = (int)(hash & 0x7FFFFFFFu);
            return masked == 0 ? 1 : masked;
        }
    }

    private static int DeriveSubSeed(int baseSeed, int salt)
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
}
