using System;
using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 카드 [112]/[203] 유물 27종(Starter 1 / Standard Common 8 · Rare 13 · Unique 2 / BossOnly 3) 및
/// 공용 3단계 희귀도·보스 유물 3택 혼합·전투 카드 4택 보상 파이프라인 검증 테스트입니다.
/// </summary>
[TestFixture]
public class RelicCatalog27AndRewardPipelineTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private LuaManager _createdLuaManager;

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [SetUp]
    public void SetUp()
    {
        EnsureLuaAndCoreModLoaded();
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdPlayers.Count - 1; i >= 0; i--)
        {
            _createdPlayers[i]?.Dispose();
        }
        _createdPlayers.Clear();

        SetStaticAutoProperty<GameItemRewardManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        GameObject luaGo = _createdLuaManager != null ? _createdLuaManager.gameObject : null;
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null && _createdObjects[i] != luaGo)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        if (_createdLuaManager != null)
        {
            _createdLuaManager.Dispose();
            _createdLuaManager = null;
        }
        if (luaGo != null)
        {
            UnityEngine.Object.DestroyImmediate(luaGo);
        }

        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private void EnsureLuaAndCoreModLoaded()
    {
        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();

        GameObject luaGo = Track(new GameObject("TestLuaManager_Relic27"));
        _createdLuaManager = luaGo.AddComponent<LuaManager>();
        SetStaticField<LuaManager>("_instance", _createdLuaManager);
        InvokePrivateMethod(_createdLuaManager, "InitLuaEnv");

        ModLoader.Instance.LoadAllMods();
    }

    private Player CreateTestPlayer(float hp = 100f, float maxStam = 120f, float regen = 40f, int moveCost = 4)
    {
        GameObject playerGo = Track(new GameObject("TestPlayer_Relic27"));
        Character ch = playerGo.AddComponent<Character>();
        InvokePrivateMethod(ch, "Awake");
        ch.faction = CharacterFaction.Player;
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = hp,
            maxStamina = maxStam,
            staminaRegenPerSecond = regen,
            moveStaminaCost = moveCost
        });

        Player player = new Player(ch);
        _createdPlayers.Add(player);
        return player;
    }

    private Character CreateTestEnemy(string name = "TestEnemy", float hp = 100f, string monsterType = "Normal", bool isBoss = false)
    {
        GameObject enemyGo = Track(new GameObject(name));
        Character ch = enemyGo.AddComponent<Character>();
        InvokePrivateMethod(ch, "Awake");
        ch.faction = CharacterFaction.Enemy;
        ch.unitMonsterType = monsterType;
        ch.isBossUnit = isBoss;
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = hp,
            maxStamina = 120f,
            staminaRegenPerSecond = 30f,
            moveStaminaCost = 2
        });
        return ch;
    }

    private static void SetStaticAutoProperty<TTarget>(string propName, object value)
    {
        FieldInfo backing = typeof(TTarget).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backing != null) backing.SetValue(null, value);
    }

    private static void SetStaticField<TTarget>(string fieldName, object value)
    {
        FieldInfo field = typeof(TTarget).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null) field.SetValue(null, value);
    }

    private static void InvokeStaticMethod<TTarget>(string methodName)
    {
        InvokeStaticMethod(typeof(TTarget), methodName);
    }

    private static void InvokeStaticMethod(Type type, string methodName)
    {
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        method?.Invoke(null, null);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        method?.Invoke(target, args);
    }

    // =========================================================================
    // 1. 유물 27종 카탈로그 & 3단계 희귀도 + 획득처 분류 전수 검증
    // =========================================================================
    [Test]
    public void CoreMod_RelicCatalog27_LoadsAllWithExactRarityCounts()
    {
        int starter = 0, stdCommon = 0, stdRare = 0, stdUnique = 0, bossOnly = 0;

        foreach (RelicData relic in ModLoader.Instance.RelicDatabase.Values)
        {
            if (relic == null || relic.obtainSource == ItemObtainSource.TestOnly) continue;

            Assert.IsNotNull(relic.luaPrototype, $"유물 '{relic.relicName}'의 Lua 프로토타입이 로드되어야 합니다.");
            if (relic.obtainSource == ItemObtainSource.Starter)
            {
                Assert.AreEqual(ItemRarity.Common, relic.rarity, $"Starter 유물 '{relic.relicName}'은 Common 등급이어야 합니다.");
                starter++;
            }
            else if (relic.obtainSource == ItemObtainSource.BossOnly)
            {
                Assert.AreEqual(ItemRarity.Unique, relic.rarity, $"BossOnly 유물 '{relic.relicName}'은 Unique 등급이어야 합니다.");
                bossOnly++;
            }
            else if (relic.obtainSource == ItemObtainSource.Standard)
            {
                switch (relic.rarity)
                {
                    case ItemRarity.Common: stdCommon++; break;
                    case ItemRarity.Rare: stdRare++; break;
                    case ItemRarity.Unique: stdUnique++; break;
                }
            }
        }

        Assert.AreEqual(1, starter, "Starter 유물은 정확히 1종(전장의 기백)이어야 합니다.");
        Assert.AreEqual(8, stdCommon, "Standard Common 유물은 정확히 8종이어야 합니다.");
        Assert.AreEqual(13, stdRare, "Standard Rare 유물은 정확히 13종이어야 합니다.");
        Assert.AreEqual(2, stdUnique, "Standard Unique 유물은 정확히 2종이어야 합니다.");
        Assert.AreEqual(3, bossOnly, "BossOnly 유물은 정확히 3종이어야 합니다.");
    }

    // =========================================================================
    // 2. 보상 파이프라인: 카드 4택, 엘리트/보스 4택 2회, 보스 유물 3택 혼합 검증
    // =========================================================================
    [Test]
    public void RewardPipeline_Normal4Choice_Elite2x4Choice_Boss2x4ChoiceAndMixed3Relic()
    {
        GameObject rewardGo = Track(new GameObject("TestRewardMgr_112"));
        GameItemRewardManager rewardManager = rewardGo.AddComponent<GameItemRewardManager>();
        SetStaticAutoProperty<GameItemRewardManager>("instance", rewardManager);
        rewardManager.InitializeDatabases(
            ModLoader.Instance.CardDatabase,
            ModLoader.Instance.RelicDatabase,
            ModLoader.Instance.DropTableDatabase);

        Player player = CreateTestPlayer();
        Assert.AreEqual(4, player.playerStat.RewardCardCount, "기본 카드 보상 선택지 수는 4택이어야 합니다.");

        // 보스 3택 혼합 추첨 검증 (10회 반복): 항상 Boss 2개 + Rare 이상 1개, 중복 없음
        for (int trial = 0; trial < 10; trial++)
        {
            List<RelicData> mixed = rewardManager.GetBossMixedRelicChoices(2, 1, "Sword");
            Assert.AreEqual(3, mixed.Count, "보스 유물 혼합 보상은 3개여야 합니다.");

            int bossCount = 0;
            int rareOrHigherCount = 0;
            HashSet<string> ids = new HashSet<string>();
            foreach (RelicData r in mixed)
            {
                Assert.IsTrue(ids.Add(r.relicName), $"보스 유물 3택에 중복 유물 '{r.relicName}'이 포함되었습니다.");
                if (r.obtainSource == ItemObtainSource.BossOnly) bossCount++;
                else if (r.obtainSource == ItemObtainSource.Standard && (r.rarity == ItemRarity.Rare || r.rarity == ItemRarity.Unique)) rareOrHigherCount++;
            }

            Assert.AreEqual(2, bossCount, "보스 3택 혼합 보상에는 BossOnly 유물이 정확히 2개 포함되어야 합니다.");
            Assert.AreEqual(1, rareOrHigherCount, "보스 3택 혼합 보상에는 Standard Rare/Unique 안전 플랜 B가 정확히 1개 포함되어야 합니다.");
        }

        // PendingRewardCoordinator: 일반 / 엘리트 / 보스 엔트리 구성 검증
        PendingRewardSession session = new PendingRewardSession();
        ExploreNode currentNode = new ExploreNode(1, 0);
        var coordinator = new PendingRewardCoordinator(
            () => session,
            () => session,
            () => currentNode,
            () => { },
            () => { });

        // 일반 전투: Default_Card_Table 4택 1회
        currentNode.encounterData.encountType = EncountType.Battle;
        currentNode.encounterData.battleExtraRewardType = BattleExtraRewardType.None;
        session.Clear();
        coordinator.PopulateBattleVictoryRewards();
        List<PendingRewardEntry> battleCards = session.entries.FindAll(e => e.rewardType == RewardType.CardChoice);
        Assert.AreEqual(1, battleCards.Count);
        Assert.AreEqual("Default_Card_Table", battleCards[0].referenceID, "일반 전투 카드 보상은 Default_Card_Table이어야 합니다.");
        Assert.AreEqual(4, battleCards[0].amount);
        Assert.AreEqual(4, battleCards[0].rolledCardNames.Count);

        // 엘리트 전투: Elite_Card_Table 4택 2회
        currentNode.encounterData.encountType = EncountType.Elite;
        session.Clear();
        coordinator.PopulateBattleVictoryRewards();
        List<PendingRewardEntry> eliteCards = session.entries.FindAll(e => e.rewardType == RewardType.CardChoice);
        Assert.AreEqual(2, eliteCards.Count, "엘리트 전투는 카드 4택 2회를 제공해야 합니다.");
        Assert.AreEqual("Elite_Card_Table", eliteCards[0].referenceID, "엘리트 전투 1회차 카드 보상은 Elite_Card_Table이어야 합니다.");
        Assert.AreEqual("Elite_Card_Table", eliteCards[1].referenceID, "엘리트 전투 2회차 카드 보상은 Elite_Card_Table이어야 합니다.");
        Assert.AreEqual(4, eliteCards[0].rolledCardNames.Count);
        Assert.AreEqual(4, eliteCards[1].rolledCardNames.Count);

        // 보스 전투: Boss_Card_Table 4택 1회 + Default_Card_Table 4택 1회 + 보스 유물 3택 혼합 1회
        currentNode.encounterData.encountType = EncountType.Boss;
        session.Clear();
        coordinator.PopulateBattleVictoryRewards();
        List<PendingRewardEntry> bossCards = session.entries.FindAll(e => e.rewardType == RewardType.CardChoice);
        List<PendingRewardEntry> bossRelicChoices = session.entries.FindAll(e => e.rewardType == RewardType.RelicChoice);
        Assert.AreEqual(2, bossCards.Count, "보스 전투는 카드 4택 2회를 제공해야 합니다.");
        Assert.AreEqual("Boss_Card_Table", bossCards[0].referenceID, "보스 전투 1회차 카드 보상은 Boss_Card_Table이어야 합니다.");
        Assert.AreEqual("Default_Card_Table", bossCards[1].referenceID, "보스 전투 2회차 카드 보상은 Default_Card_Table이어야 합니다.");
        Assert.AreEqual(1, bossRelicChoices.Count, "보스 전투는 보스 유물 3택 혼합 엔트리 1개를 제공해야 합니다.");
        Assert.AreEqual(3, bossRelicChoices[0].rolledRelicNames.Count, "보스 유물 3택은 사전 추첨되어 3개가 고정되어야 합니다.");
    }

    // =========================================================================
    // 3. 핵심 유물 트리거 동작 검증 (시작/일반/희귀/전설/보스 대표 기믹 전수)
    // =========================================================================
    [Test]
    public void Relics_CoreCombatTriggers_WorkAsSpecified()
    {
        Player player = CreateTestPlayer(hp: 100f, maxStam: 12f, regen: 4f, moveCost: 3);
        Character pChar = player.character;

        // R-04 광기의 뿔피리 + R-06 가시 덩굴 망토: 전투 시작 시 광분 1, 가시 3
        player.AddRelic("광기의 뿔피리");
        player.AddRelic("가시 덩굴 망토");
        CombatEventDispatcher.DispatchBattleStart(pChar.eventBus);
        Assert.AreEqual(1, pChar.GetEffectStack("Frenzy"));
        Assert.AreEqual(3, pChar.GetEffectStack("Thorns"));

        // R-07 선제 방벽 + R-09 응징의 방패: 첫 방어도 획득 시 추가 방어도 +6 및 역류 3스택
        player.AddRelic("선제 방벽");
        player.AddRelic("응징의 방패");
        CombatEventDispatcher.DispatchBattleStart(pChar.eventBus);
        pChar.shield = 0f;
        pChar.TakeShield(pChar, 10f);
        Assert.AreEqual(16f, pChar.shield, 0.01f, "선제 방벽으로 첫 방어도 획득 시 +6 추가되어야 합니다.");
        Assert.AreEqual(3, pChar.GetEffectStack("Rebound"), "응징의 방패로 역류 3스택을 얻어야 합니다.");

        // R-17 요새의 주춧돌: Anchored 상태 시 받는 피해 곱연산 *= 0.8
        player.AddRelic("요새의 주춧돌");
        pChar.shield = 0f;
        pChar.curHealth = 100f;
        pChar.TakeEffect(pChar, "Anchored", 1, 1f);
        Character attacker = CreateTestEnemy("Attacker", 100f);
        DamageInfo anchoredHit = pChar.TakeDamage(new DamageInfo(attacker, pChar, 20f, DamageFlag.Normal));
        Assert.AreEqual(16f, anchoredHit.finalDamageAmount, 0.01f, "요새의 주춧돌은 Anchored 상태에서 피해 20% 경감(20 -> 16)이어야 합니다.");

        // R-10 돌격수의 박차 + R-18 철갑 돌격창: 돌진 2칸 이동 + 가시 4 => 기본 10 + 12(박차) + 6(가시1.5배) = 28
        Player chargePlayer = CreateTestPlayer();
        Character cChar = chargePlayer.character;
        chargePlayer.AddRelic("돌격수의 박차");
        chargePlayer.AddRelic("철갑 돌격창");
        cChar.TakeEffect(cChar, "Thorns", 4, 999f);
        cChar.AddDashMoveStack(2);
        Character dummy = CreateTestEnemy("ChargeDummy", 100f);
        DamageInfo chargeHit = dummy.TakeDamage(new DamageInfo(cChar, dummy, 10f, DamageFlag.Charge));
        Assert.AreEqual(28f, chargeHit.finalDamageAmount, 0.01f, "돌격수의 박차(+12)와 철갑 돌격창(가시 4*1.5=+6)이 모두 반영되어야 합니다.");
        Assert.AreEqual(0, cChar.dashMoveStack, "돌격수의 박차는 Charge 공격 시 누적된 대시 스택을 모두 소비해야 합니다.");

        // R-15 톱니 칼날: 적 출혈 감쇠 주기 +50% 연장 (decaySpeed = 1 / 1.5)
        Player bleedPlayer = CreateTestPlayer();
        bleedPlayer.AddRelic("톱니 칼날");
        Character bleedTarget = CreateTestEnemy("BleedDummy", 100f);
        bleedTarget.TakeEffect(bleedPlayer.character, "Bleeding", 2, 3f);
        Assert.AreEqual(1f / 1.5f, bleedTarget.GetEffectDecaySpeedMultiplier("Bleeding"), 0.001f);

        // R-16 피에 굶주린 검: 광분 1 소모 시 다음 공격 +6
        Player frenzyPlayer = CreateTestPlayer();
        frenzyPlayer.AddRelic("피에 굶주린 검");
        frenzyPlayer.character.TakeEffect(frenzyPlayer.character, "Frenzy", 1, 999f);
        Assert.AreEqual(1, frenzyPlayer.character.ConsumeEffectStack("Frenzy", 1));
        Character frenzyDummy = CreateTestEnemy("FrenzyDummy", 100f);
        DamageInfo boostedHit = frenzyDummy.TakeDamage(new DamageInfo(frenzyPlayer.character, frenzyDummy, 10f, DamageFlag.Normal));
        Assert.AreEqual(16f, boostedHit.finalDamageAmount, 0.01f);
        DamageInfo normalHit = frenzyDummy.TakeDamage(new DamageInfo(frenzyPlayer.character, frenzyDummy, 10f, DamageFlag.Normal));
        Assert.AreEqual(10f, normalHit.finalDamageAmount, 0.01f, "피에 굶주린 검 보너스는 다음 공격 1회에만 소비되어야 합니다.");

        // R-19 가시 연마기: 가시 반사 피해가 적 방어도에 2배 피해
        Player thornsPlayer = CreateTestPlayer();
        thornsPlayer.AddRelic("가시 연마기");
        thornsPlayer.character.TakeEffect(thornsPlayer.character, "Thorns", 5, 999f);
        Character shieldedEnemy = CreateTestEnemy("ShieldedEnemy", 100f);
        shieldedEnemy.shield = 20f;
        thornsPlayer.character.TakeDamage(new DamageInfo(shieldedEnemy, thornsPlayer.character, 5f, DamageFlag.Normal));
        Assert.AreEqual(10f, shieldedEnemy.shield, 0.01f, "가시 5 반사 피해가 방어도에 2배(10) 피해를 입혀 20 -> 10이 되어야 합니다.");

        // R-11 도미노 쐐기 + R-23 거인의 건틀릿: 기본 충돌 배율 50% -> 75%
        Player colPlayer = CreateTestPlayer();
        colPlayer.AddRelic("거인의 건틀릿");
        Assert.AreEqual(0.75f, Character.GetEffectiveWallCollisionRatio(colPlayer.character), 0.001f);
        colPlayer.AddRelic("도미노 쐐기");
        Assert.AreEqual(1, colPlayer.character.fullUnitCollisionDamageCount);

        // R-08 전사의 뿔잔: 엘리트 처치 시 HP +15 회복
        Player healPlayer = CreateTestPlayer(hp: 100f);
        healPlayer.AddRelic("전사의 뿔잔");
        healPlayer.character.curHealth = 60f;
        Character eliteTarget = CreateTestEnemy("EliteTarget", hp: 10f, monsterType: "Elite");
        eliteTarget.TakeDamage(new DamageInfo(healPlayer.character, eliteTarget, 20f, DamageFlag.Normal));
        Assert.AreEqual(75f, healPlayer.character.curHealth, 0.01f);

        // R-25/26/27 보스 유물 3종 스탯 증감 및 제거 복구
        Player bossRelicPlayer = CreateTestPlayer(hp: 100f, maxStam: 12f, regen: 4f, moveCost: 4);
        bossRelicPlayer.AddRelic("무거운 갑옷");
        Assert.AreEqual(14f, bossRelicPlayer.character.curCharacterStat.maxStamina, 0.01f);
        Assert.AreEqual(4.6f, bossRelicPlayer.character.curCharacterStat.staminaRegenPerSecond, 0.01f);
        Assert.AreEqual(5, bossRelicPlayer.character.CurrentMoveStaminaCost);
        bossRelicPlayer.relicManager.RemoveRelic("무거운 갑옷");
        Assert.AreEqual(12f, bossRelicPlayer.character.curCharacterStat.maxStamina, 0.01f);
        Assert.AreEqual(4f, bossRelicPlayer.character.curCharacterStat.staminaRegenPerSecond, 0.01f);
        Assert.AreEqual(4, bossRelicPlayer.character.CurrentMoveStaminaCost);

        bossRelicPlayer.AddRelic("가벼운 발걸음");
        Assert.AreEqual(10f, bossRelicPlayer.character.curCharacterStat.maxStamina, 0.01f);
        Assert.AreEqual(3, bossRelicPlayer.character.CurrentMoveStaminaCost);
        bossRelicPlayer.relicManager.RemoveRelic("가벼운 발걸음");
        Assert.AreEqual(4, bossRelicPlayer.character.CurrentMoveStaminaCost);

        bossRelicPlayer.AddRelic("무거운 왕관");
        Assert.AreEqual(16f, bossRelicPlayer.character.curCharacterStat.maxStamina, 0.01f);
        Assert.AreEqual(3.4f, bossRelicPlayer.character.curCharacterStat.staminaRegenPerSecond, 0.01f);
        Assert.AreEqual(6, bossRelicPlayer.playerStat.BaseDrawCount);
        bossRelicPlayer.relicManager.RemoveRelic("무거운 왕관");
        Assert.AreEqual(5, bossRelicPlayer.playerStat.BaseDrawCount);
    }

    // =========================================================================
    // 4. RelicRewardCanvas.prefab 직렬화 바인딩 검증
    // =========================================================================
    [Test]
    public void RelicRewardCanvasPrefab_HasRelicRewardPanelAndSerializedBindings()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Relic/RelicRewardCanvas.prefab");
        Assert.IsNotNull(prefab, "RelicRewardCanvas.prefab을 찾을 수 없습니다.");

        RelicRewardPanel panel = prefab.GetComponent<RelicRewardPanel>();
        Assert.IsNotNull(panel, "RelicRewardCanvas.prefab 루트에 RelicRewardPanel 컴포넌트가 부착되어야 합니다.");

        SerializedObject so = new SerializedObject(panel);
        Assert.IsNotNull(so.FindProperty("relicSpawnTransform").objectReferenceValue, "relicSpawnTransform 슬롯이 바인딩되어야 합니다.");
        Assert.IsNotNull(so.FindProperty("closeButton").objectReferenceValue, "closeButton 슬롯이 바인딩되어야 합니다.");
    }

    // =========================================================================
    // 5. [163] 전 유물 장착 -> 해제 스탯·플래그 원복 불변식 및 직접 변이 6종 회귀 검증
    // =========================================================================
    private struct RelicRoundtripSnapshot
    {
        public float maxHealth;
        public float maxStamina;
        public float staminaRegen;
        public int moveStaminaCost;
        public int statModifierCount;
        public int immunityCount;
        public float collisionWallBonus;
        public int fullUnitCollisionCount;
        public int reflectedShieldDoubleCount;
        public int frenzyConsumeBonus;
        public int baseDrawCount;
        public int battleMapLockBypassCount;
        public bool canBypassBattleMapLock;
        public int rewardCardCount;
        public int rewardRelicCount;
        public int upgradeChoiceCountBonus;
        public int bonusUpgradeRerollCount;
        public int mapFloorCheckLength;

        public static RelicRoundtripSnapshot Capture(Player player)
        {
            Character ch = player.character;
            PlayerStat ps = player.playerStat;
            return new RelicRoundtripSnapshot
            {
                maxHealth = ch.curCharacterStat.maxHealth,
                maxStamina = ch.curCharacterStat.maxStamina,
                staminaRegen = ch.curCharacterStat.staminaRegenPerSecond,
                moveStaminaCost = ch.curCharacterStat.moveStaminaCost,
                statModifierCount = ch.StatModifiers.Count,
                immunityCount = ch.DamageTypeImmunities.Count,
                collisionWallBonus = ch.collisionWallDamageRatioBonus,
                fullUnitCollisionCount = ch.fullUnitCollisionDamageCount,
                reflectedShieldDoubleCount = ch.reflectedShieldDoubleCount,
                frenzyConsumeBonus = ch.frenzyConsumeNextAttackBonus,
                baseDrawCount = ps.BaseDrawCount,
                battleMapLockBypassCount = ps.BattleMapLockBypassCount,
                canBypassBattleMapLock = ps.CanBypassBattleMapLock,
                rewardCardCount = ps.RewardCardCount,
                rewardRelicCount = ps.RewardRelicCount,
                upgradeChoiceCountBonus = ps.UpgradeChoiceCountBonus,
                bonusUpgradeRerollCount = ps.BonusUpgradeRerollCount,
                mapFloorCheckLength = ps.MapFloorCheckLength
            };
        }

        public void AssertMatches(RelicRoundtripSnapshot actual, string context)
        {
            Assert.AreEqual(maxHealth, actual.maxHealth, 0.001f, $"{context}: maxHealth 원복 불일치");
            Assert.AreEqual(maxStamina, actual.maxStamina, 0.001f, $"{context}: maxStamina 원복 불일치");
            Assert.AreEqual(staminaRegen, actual.staminaRegen, 0.001f, $"{context}: staminaRegen 원복 불일치");
            Assert.AreEqual(moveStaminaCost, actual.moveStaminaCost, $"{context}: moveStaminaCost 원복 불일치");
            Assert.AreEqual(statModifierCount, actual.statModifierCount, $"{context}: StatModifiers 잔존 누수");
            Assert.AreEqual(immunityCount, actual.immunityCount, $"{context}: DamageTypeImmunities 잔존 누수");
            Assert.AreEqual(collisionWallBonus, actual.collisionWallBonus, 0.0001f, $"{context}: collisionWallDamageRatioBonus 원복 불일치");
            Assert.AreEqual(fullUnitCollisionCount, actual.fullUnitCollisionCount, $"{context}: fullUnitCollisionDamageCount 원복 불일치");
            Assert.AreEqual(reflectedShieldDoubleCount, actual.reflectedShieldDoubleCount, $"{context}: reflectedShieldDoubleCount 원복 불일치");
            Assert.AreEqual(frenzyConsumeBonus, actual.frenzyConsumeBonus, $"{context}: frenzyConsumeNextAttackBonus 원복 불일치");
            Assert.AreEqual(baseDrawCount, actual.baseDrawCount, $"{context}: BaseDrawCount 원복 불일치");
            Assert.AreEqual(battleMapLockBypassCount, actual.battleMapLockBypassCount, $"{context}: BattleMapLockBypassCount 원복 불일치");
            Assert.AreEqual(canBypassBattleMapLock, actual.canBypassBattleMapLock, $"{context}: CanBypassBattleMapLock 원복 불일치");
            Assert.AreEqual(rewardCardCount, actual.rewardCardCount, $"{context}: RewardCardCount 원복 불일치");
            Assert.AreEqual(rewardRelicCount, actual.rewardRelicCount, $"{context}: RewardRelicCount 원복 불일치");
            Assert.AreEqual(upgradeChoiceCountBonus, actual.upgradeChoiceCountBonus, $"{context}: UpgradeChoiceCountBonus 원복 불일치");
            Assert.AreEqual(bonusUpgradeRerollCount, actual.bonusUpgradeRerollCount, $"{context}: BonusUpgradeRerollCount 원복 불일치");
            Assert.AreEqual(mapFloorCheckLength, actual.mapFloorCheckLength, $"{context}: MapFloorCheckLength 원복 불일치");
        }
    }

    [Test]
    public void AllCoreRelics_EquipAndUnequipRoundtrip_RestoresAllStatsAndFlagsExactly()
    {
        List<string> allRelicIds = new List<string>(ModLoader.Instance.RelicDatabase.Keys);
        allRelicIds.Sort(StringComparer.Ordinal);
        Assert.GreaterOrEqual(allRelicIds.Count, 27, "Core 모드의 모든 유물이 로드되어야 합니다.");

        Player player = CreateTestPlayer(hp: 100f, maxStam: 12f, regen: 4f, moveCost: 3);
        RelicRoundtripSnapshot baseline = RelicRoundtripSnapshot.Capture(player);

        // 1. 개별 유물 1종씩 장착 -> 해제 원복 불변식 전수 검증
        for (int i = 0; i < allRelicIds.Count; i++)
        {
            string relicId = allRelicIds[i];
            Relic added = player.AddRelic(relicId);
            Assert.IsNotNull(added, $"유물 '{relicId}' 장착 실패");

            player.relicManager.RemoveRelic(relicId);
            RelicRoundtripSnapshot afterSingle = RelicRoundtripSnapshot.Capture(player);
            baseline.AssertMatches(afterSingle, $"단독 장착/해제 [{relicId}]");
        }

        // 2. 전 유물 동시 장착 -> 역순 일괄 해제 원복 불변식 검증
        for (int i = 0; i < allRelicIds.Count; i++)
        {
            Assert.IsNotNull(player.AddRelic(allRelicIds[i]), $"동시 장착 실패 [{allRelicIds[i]}]");
        }

        for (int i = allRelicIds.Count - 1; i >= 0; i--)
        {
            player.relicManager.RemoveRelic(allRelicIds[i]);
        }

        Assert.AreEqual(0, player.relicManager.GetRelics().Count);
        RelicRoundtripSnapshot afterBatch = RelicRoundtripSnapshot.Capture(player);
        baseline.AssertMatches(afterBatch, "전 유물 동시 장착 후 역순 해제");
    }

    [Test]
    public void DirectMutationSixRelics_AsymmetricRemoveAndClampingAccumulation_HaveZeroDrift()
    {
        Player player = CreateTestPlayer(hp: 100f, maxStam: 12f, regen: 4f, moveCost: 3);
        Character ch = player.character;
        PlayerStat ps = player.playerStat;
        RelicRoundtripSnapshot baseline = RelicRoundtripSnapshot.Capture(player);

        // 1. 유물 6종 중복 장착 -> 1개씩 순차 해제 및 중복 Dispose(비대칭 제거) 검증
        string[] sixRelics =
        {
            "무거운 왕관",
            "가시 연마기",
            "거인의 건틀릿",
            "도미노 쐐기",
            "피에 굶주린 검",
            "테스트 통행증"
        };

        List<Relic> firstInstances = new List<Relic>();
        for (int i = 0; i < sixRelics.Length; i++)
        {
            firstInstances.Add(player.AddRelic(sixRelics[i]));
            Assert.IsNotNull(player.AddRelic(sixRelics[i]), $"중복 장착 실패 [{sixRelics[i]}]");
        }

        Assert.AreEqual(7, ps.BaseDrawCount, "무거운 왕관 2개 장착 시 BaseDrawCount는 5 + 2 = 7이어야 합니다.");
        Assert.AreEqual(2, ch.reflectedShieldDoubleCount);
        Assert.AreEqual(0.5f, ch.collisionWallDamageRatioBonus, 0.0001f);
        Assert.AreEqual(2, ch.fullUnitCollisionDamageCount);
        Assert.AreEqual(12, ch.frenzyConsumeNextAttackBonus);
        Assert.AreEqual(2, ps.BattleMapLockBypassCount);

        // 첫 번째 사본만 제거 -> 두 번째 사본 효과 정확히 유지
        for (int i = 0; i < sixRelics.Length; i++)
        {
            player.relicManager.RemoveRelic(sixRelics[i]);
            // 이미 해제된 인스턴스 중복 Dispose 호출 시에도 추가 차감(드리프트)이 없어야 함
            firstInstances[i].Dispose();
        }

        Assert.AreEqual(6, ps.BaseDrawCount);
        Assert.AreEqual(1, ch.reflectedShieldDoubleCount);
        Assert.AreEqual(0.25f, ch.collisionWallDamageRatioBonus, 0.0001f);
        Assert.AreEqual(1, ch.fullUnitCollisionDamageCount);
        Assert.AreEqual(6, ch.frenzyConsumeNextAttackBonus);
        Assert.AreEqual(1, ps.BattleMapLockBypassCount);

        // 두 번째 사본 제거 -> 기준선 정확 복구
        for (int i = 0; i < sixRelics.Length; i++)
        {
            player.relicManager.RemoveRelic(sixRelics[i]);
        }
        baseline.AssertMatches(RelicRoundtripSnapshot.Capture(player), "유물 6종 중복 장착 후 단계별 해제");

        // 2. 하한 클램핑 누적 시나리오 (BaseDrawCount 하한 1 클램핑 + 무거운 왕관 +1)
        player.AddRelic("무거운 왕관");
        ps.SetBaseDrawCountModifier("Test_DrawPenalty", -10);
        Assert.AreEqual(1, ps.BaseDrawCount, "큰 패널티 적용 시 BaseDrawCount는 하한 1로 클램핑되어야 합니다.");
        ps.RemoveBaseDrawCountModifier("Test_DrawPenalty");
        Assert.AreEqual(6, ps.BaseDrawCount, "패널티 제거 시 하한 클램핑 오차 없이 무거운 왕관 보너스(6)가 복원되어야 합니다.");
        player.relicManager.RemoveRelic("무거운 왕관");
        Assert.AreEqual(5, ps.BaseDrawCount, "무거운 왕관 해제 시 기본값(5)으로 정확히 원복되어야 합니다.");

        // 3. ResetSessionDefaults() 후 ClearRelics() 비대칭 순서 (StarterKitService.ApplyStarterKit 경로)
        player.AddRelic("무거운 왕관");
        player.AddRelic("테스트 통행증");
        ps.ResetSessionDefaults();
        player.relicManager.ClearRelics();
        Assert.AreEqual(5, ps.BaseDrawCount, "ResetSessionDefaults 이후 ClearRelics가 BaseDrawCount를 4로 깎아서는 안 됩니다.");
        Assert.AreEqual(0, ps.BattleMapLockBypassCount);
        baseline.AssertMatches(RelicRoundtripSnapshot.Capture(player), "ResetSessionDefaults 후 ClearRelics 비대칭 경로");
    }
}
