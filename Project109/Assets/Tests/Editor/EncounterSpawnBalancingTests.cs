using System.Collections.Generic;
using NUnit.Framework;

public class EncounterSpawnBalancingTests
{
    private Dictionary<string, NPCUnitData> _act1NpcDb;

    [SetUp]
    public void SetUp()
    {
        _act1NpcDb = new Dictionary<string, NPCUnitData>
        {
            ["OblivionMinion"] = new NPCUnitData { unitId = "OblivionMinion", threatCost = 1, appearLevel = 1 },
            ["OblivionThrower"] = new NPCUnitData { unitId = "OblivionThrower", threatCost = 1, appearLevel = 1 },
            ["OblivionSlime"] = new NPCUnitData { unitId = "OblivionSlime", threatCost = 2, appearLevel = 2 },
            ["AmnesiacShieldbearer"] = new NPCUnitData { unitId = "AmnesiacShieldbearer", threatCost = 2, appearLevel = 1 },
            ["FrenziedCharger"] = new NPCUnitData { unitId = "FrenziedCharger", threatCost = 2, appearLevel = 1 },
            ["DesertRaiderSpearman"] = new NPCUnitData { unitId = "DesertRaiderSpearman", threatCost = 2, appearLevel = 2 },
            ["OblivionWarden"] = new NPCUnitData { unitId = "OblivionWarden", threatCost = 4, appearLevel = 2 },
            ["ShadowStalker"] = new NPCUnitData { unitId = "ShadowStalker", threatCost = 4, appearLevel = 2 },
            ["GoldenCentaurGeneral"] = new NPCUnitData { unitId = "GoldenCentaurGeneral", threatCost = 8, appearLevel = 3 }
        };
    }

    private int SumThreat(List<string> monsters)
    {
        int total = 0;
        for (int i = 0; i < monsters.Count; i++)
        {
            total += EncounterSpawnResolver.GetThreatCost(monsters[i], _act1NpcDb);
        }
        return total;
    }

    [Test]
    public void EarlyFloors_NormalBattle_RespectsCapAndThreatBudget()
    {
        BattleData earlyB = new BattleData
        {
            battleId = "Act1_Battle_Early_B",
            encountType = "Battle",
            battleAppearLevel = 1,
            monsterNames = new List<string>
            {
                "OblivionMinion", "OblivionMinion",
                "OblivionThrower", "OblivionThrower",
                "FrenziedCharger"
            }
        };

        for (int seed = 1; seed <= 50; seed++)
        {
            // 1층: 예산 3, 2~3마리
            List<string> floor1 = EncounterSpawnResolver.ResolveSpawnList(earlyB, EncountType.Battle, floor: 1, stageSeed: seed * 997, _act1NpcDb);
            Assert.GreaterOrEqual(floor1.Count, 2, $"1층 스폰 수가 2 미만입니다 (seed={seed})");
            Assert.LessOrEqual(floor1.Count, 3, $"1층 스폰 수가 3을 초과했습니다 (seed={seed})");
            Assert.LessOrEqual(SumThreat(floor1), 3, $"1층 위협도 합이 3을 초과했습니다 (seed={seed})");

            // 2~3층: 예산 4, 2~3마리
            List<string> floor2 = EncounterSpawnResolver.ResolveSpawnList(earlyB, EncountType.Battle, floor: 2, stageSeed: seed * 997, _act1NpcDb);
            Assert.GreaterOrEqual(floor2.Count, 2, $"2층 스폰 수가 2 미만입니다 (seed={seed})");
            Assert.LessOrEqual(floor2.Count, 3, $"2층 스폰 수가 3을 초과했습니다 (seed={seed})");
            Assert.LessOrEqual(SumThreat(floor2), 4, $"2층 위협도 합이 4를 초과했습니다 (seed={seed})");
        }
    }

    [Test]
    public void MidAndLateFloors_NormalBattle_ScalesAndCapsOversizedPool()
    {
        BattleData lateD = new BattleData
        {
            battleId = "Act1_Battle_Late_D",
            encountType = "Battle",
            battleAppearLevel = 2,
            monsterNames = new List<string>
            {
                "OblivionSlime", "OblivionSlime",
                "OblivionMinion", "OblivionMinion",
                "FrenziedCharger", "FrenziedCharger"
            }
        };

        for (int seed = 1; seed <= 40; seed++)
        {
            // 중반(6층): 예산 6, 3~4마리
            List<string> mid = EncounterSpawnResolver.ResolveSpawnList(lateD, EncountType.Battle, floor: 6, stageSeed: seed * 733, _act1NpcDb);
            Assert.GreaterOrEqual(mid.Count, 3);
            Assert.LessOrEqual(mid.Count, 4);
            Assert.LessOrEqual(SumThreat(mid), 6);

            // 후반(10층): 6마리 풀이어도 최대 5마리 상한, 예산 9
            List<string> late = EncounterSpawnResolver.ResolveSpawnList(lateD, EncountType.Battle, floor: 10, stageSeed: seed * 733, _act1NpcDb);
            Assert.GreaterOrEqual(late.Count, 4);
            Assert.LessOrEqual(late.Count, 5);
            Assert.LessOrEqual(SumThreat(late), 9);
        }
    }

    [Test]
    public void EliteAndBoss_AlwaysIncludeRequiredMonstersWithinBudget()
    {
        BattleData eliteB = new BattleData
        {
            battleId = "Act1_Elite_B",
            encountType = "Elite",
            battleAppearLevel = 2,
            requiredMonsters = new List<string> { "ShadowStalker" },
            monsterNames = new List<string> { "ShadowStalker", "OblivionMinion", "OblivionMinion", "OblivionSlime" }
        };

        for (int seed = 1; seed <= 30; seed++)
        {
            List<string> earlyElite = EncounterSpawnResolver.ResolveSpawnList(eliteB, EncountType.Elite, floor: 4, stageSeed: seed * 401, _act1NpcDb);
            Assert.Contains("ShadowStalker", earlyElite);
            Assert.GreaterOrEqual(earlyElite.Count, 2);
            Assert.LessOrEqual(earlyElite.Count, 3);
            Assert.LessOrEqual(SumThreat(earlyElite), 6);

            List<string> lateElite = EncounterSpawnResolver.ResolveSpawnList(eliteB, EncountType.Elite, floor: 10, stageSeed: seed * 401, _act1NpcDb);
            Assert.Contains("ShadowStalker", lateElite);
            Assert.GreaterOrEqual(lateElite.Count, 3);
            Assert.LessOrEqual(lateElite.Count, 4);
            Assert.LessOrEqual(SumThreat(lateElite), 8);
        }

        BattleData boss = new BattleData
        {
            battleId = "Act1_Boss_Centaur",
            encountType = "Boss",
            battleAppearLevel = 3,
            requiredMonsters = new List<string> { "GoldenCentaurGeneral" },
            monsterNames = new List<string> { "GoldenCentaurGeneral", "OblivionMinion", "OblivionMinion" }
        };

        List<string> bossSpawn = EncounterSpawnResolver.ResolveSpawnList(boss, EncountType.Boss, floor: 14, stageSeed: 12345, _act1NpcDb);
        Assert.AreEqual(3, bossSpawn.Count);
        Assert.AreEqual("GoldenCentaurGeneral", bossSpawn[0]);
    }

    [Test]
    public void SameSeed_ProducesDeterministicSpawnList()
    {
        BattleData lateC = new BattleData
        {
            battleId = "Act1_Battle_Late_C",
            encountType = "Battle",
            monsterNames = new List<string>
            {
                "OblivionMinion", "OblivionMinion", "OblivionThrower",
                "AmnesiacShieldbearer", "DesertRaiderSpearman"
            }
        };

        List<string> first = EncounterSpawnResolver.ResolveSpawnList(lateC, EncountType.Battle, floor: 6, stageSeed: 24681357, _act1NpcDb);
        List<string> second = EncounterSpawnResolver.ResolveSpawnList(lateC, EncountType.Battle, floor: 6, stageSeed: 24681357, _act1NpcDb);

        CollectionAssert.AreEqual(first, second);
    }

    [Test]
    public void ReservesBudgetForMinEnemyCount_AndPreservesUnconstrainedNegativeFloor()
    {
        var db = new Dictionary<string, NPCUnitData>
        {
            ["Heavy"] = new NPCUnitData { unitId = "Heavy", threatCost = 3 },
            ["LightA"] = new NPCUnitData { unitId = "LightA", threatCost = 1 },
            ["LightB"] = new NPCUnitData { unitId = "LightB", threatCost = 1 }
        };

        BattleData battle = new BattleData
        {
            battleId = "ReserveTest",
            threatBudget = 3,
            minEnemyCount = 2,
            maxEnemyCount = 2,
            monsterNames = new List<string> { "Heavy", "LightA", "LightB" }
        };

        // stageSeed = 0 -> Heavy(3)가 맨 앞이지만, minEnemyCount=2 유지를 위해 건너뛰고 LightA+LightB 선택
        List<string> resolved = EncounterSpawnResolver.ResolveSpawnList(battle, EncountType.Battle, floor: 1, stageSeed: 0, db);
        Assert.AreEqual(2, resolved.Count);
        Assert.IsFalse(resolved.Contains("Heavy"));

        // floor < 0 + 명시적 오버라이드 없음 -> 전체 반환
        BattleData unconstrained = new BattleData
        {
            battleId = "Unconstrained",
            monsterNames = new List<string> { "Heavy", "LightA", "LightB" }
        };
        List<string> all = EncounterSpawnResolver.ResolveSpawnList(unconstrained, EncountType.Battle, floor: -1, stageSeed: 0, db);
        CollectionAssert.AreEqual(unconstrained.monsterNames, all);
    }

    [Test]
    public void StageSeedZero_UsesDeterministicFallbackSeedWithoutUnityRandomPollution()
    {
        BattleData pool = new BattleData
        {
            battleId = "Act1_FallbackSeed_Check",
            encountType = "Battle",
            monsterNames = new List<string>
            {
                "OblivionMinion", "OblivionThrower", "OblivionSlime",
                "AmnesiacShieldbearer", "FrenziedCharger", "DesertRaiderSpearman"
            }
        };

        UnityEngine.Random.InitState(111222);
        int expectedUnityNext = UnityEngine.Random.Range(0, 100000);

        UnityEngine.Random.InitState(111222);
        List<string> runA = EncounterSpawnResolver.ResolveSpawnList(pool, EncountType.Battle, floor: 5, stageSeed: 0, _act1NpcDb);
        int actualUnityNext = UnityEngine.Random.Range(0, 100000);
        Assert.AreEqual(expectedUnityNext, actualUnityNext, "stageSeed=0 폴백도 전역 UnityEngine.Random을 오염시키면 안 됩니다.");

        List<string> runB = EncounterSpawnResolver.ResolveSpawnList(pool, EncountType.Battle, floor: 5, stageSeed: 0, _act1NpcDb);
        CollectionAssert.AreEqual(runA, runB, "stageSeed=0에서도 동일 (battleId, encountType, floor)는 항상 같은 결과를 내야 합니다.");

        int seedFloor5 = EncounterSpawnResolver.ComputeFallbackSeed(pool.ID, EncountType.Battle, 5);
        int seedFloor6 = EncounterSpawnResolver.ComputeFallbackSeed(pool.ID, EncountType.Battle, 6);
        Assert.AreNotEqual(0, seedFloor5);
        Assert.AreNotEqual(seedFloor5, seedFloor6);
    }
}
