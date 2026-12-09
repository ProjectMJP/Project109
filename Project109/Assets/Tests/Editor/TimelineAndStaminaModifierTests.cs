using System;
using System.Collections.Generic;
using System.IO;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;

[TestFixture]
public class TimelineAndStaminaModifierTests
{
    private sealed class StubCharacterController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public int TurnStartCount { get; private set; }
        public int TurnEndCount { get; private set; }

        public StubCharacterController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart()
        {
            TurnStartCount++;
            if (controlledCharacter != null && controlledCharacter.eventBus != null)
            {
                CombatEventDispatcher.DispatchTurnStart(controlledCharacter.eventBus);
            }
        }

        public void OnTurnEnd()
        {
            TurnEndCount++;
            if (controlledCharacter != null && controlledCharacter.eventBus != null)
            {
                CombatEventDispatcher.DispatchTurnEnd(controlledCharacter.eventBus);
            }
        }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<LuaTable> _createdLuaTables = new List<LuaTable>();
    private readonly List<Relic> _createdRelics = new List<Relic>();
    private LuaEnv _luaEnv;

    [SetUp]
    public void SetUp()
    {
        _luaEnv = new LuaEnv();
        _luaEnv.DoString(@"
            EventStructs = {
                DamageInfo = CS.EventStructs.DamageInfo,
                HealInfo = CS.EventStructs.HealInfo,
                StaminaInfo = CS.EventStructs.StaminaInfo,
                TurnEndStaminaInfo = CS.EventStructs.TurnEndStaminaInfo,
                ShieldInfo = CS.EventStructs.ShieldInfo,
                CardInfo = CS.EventStructs.CardInfo,
                MoveInfo = CS.EventStructs.MoveInfo,
                EffectInfo = CS.EventStructs.EffectInfo,
                DamageFlag = CS.EventStructs.DamageFlag,
                HealFlag = CS.EventStructs.HealFlag,
                StaminaFlag = CS.EventStructs.StaminaFlag,
                ShieldFlag = CS.EventStructs.ShieldFlag,
                CardFlag = CS.EventStructs.CardFlag,
                MoveFlag = CS.EventStructs.MoveFlag,
                EffectFlag = CS.EventStructs.EffectFlag,
                StatModifierTarget = CS.StatModifierTarget,
                StatModifierOp = CS.StatModifierOp,
                StatModifierLifetime = CS.StatModifierLifetime,
                DefaultDamageTypeID = CS.EventStructs.DefaultDamageTypeID,
            }
            UnityEngine = {
                Debug = CS.UnityEngine.Debug,
                Mathf = CS.UnityEngine.Mathf,
                Random = CS.UnityEngine.Random,
                Vector3 = CS.UnityEngine.Vector3,
                Vector2 = CS.UnityEngine.Vector2,
                Vector2Int = CS.UnityEngine.Vector2Int,
            }
            RunManager = CS.RunManager
            CS = nil
        ");
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdRelics.Count - 1; i >= 0; i--)
        {
            _createdRelics[i]?.Dispose();
        }
        _createdRelics.Clear();

        for (int i = _createdLuaTables.Count - 1; i >= 0; i--)
        {
            _createdLuaTables[i]?.Dispose();
        }
        _createdLuaTables.Clear();

        if (_luaEnv != null)
        {
            _luaEnv.FullGc();
            _luaEnv.Dispose();
            _luaEnv = null;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private Character CreateCharacter(string name, CharacterFaction faction, float maxStamina, float regenPerSec)
    {
        var go = new GameObject(name);
        _createdObjects.Add(go);
        Character c = go.AddComponent<Character>();
        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = maxStamina,
            staminaRegenPerSecond = regenPerSec,
            moveRange = 3,
        });
        c.effectManager = new EffectManager(c);
        return c;
    }

    private Effect AttachEffectFromCore(Character target, string effectId, int stack, float duration)
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Effects", effectId + ".yaml");
        string luaPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Effects", effectId + ".lua");
        IDeserializer deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
        EffectData data = deserializer.Deserialize<EffectData>(File.ReadAllText(yamlPath));

        object[] res = _luaEnv.DoString(File.ReadAllText(luaPath), effectId);
        LuaTable table = res[0] as LuaTable;
        _createdLuaTables.Add(table);

        Effect effect = new Effect(data, table);
        target.effectManager.AddEffect(target, effect, stack, duration);
        return effect;
    }

    private Relic AttachRelicFromCore(Player player, string relicId)
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Relics", relicId + ".yaml");
        string luaPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "Scripts", "Relics", relicId + ".lua");
        IDeserializer deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
        RelicData data = deserializer.Deserialize<RelicData>(File.ReadAllText(yamlPath));

        object[] res = _luaEnv.DoString(File.ReadAllText(luaPath), relicId);
        LuaTable table = res[0] as LuaTable;
        _createdLuaTables.Add(table);

        Relic relic = new Relic(data, player, table);
        _createdRelics.Add(relic);
        return relic;
    }

    [Test]
    public void Adrenaline_TimeLimitedModifier_PredictionMatchesActualBattleTick()
    {
        Character unit = CreateCharacter("Unit", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        AttachEffectFromCore(unit, "Adrenaline", 1, 1.0f);

        // Adrenaline +50% (Percent 통일): 20 * 1.5 = 30/s
        Assert.AreEqual(30f, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);

        var breakpoints = new List<float>(4);
        float predictedTime = StatModifierEvaluator.CalculateTimeUntilTurn(
            unit.baseCharacterStat,
            unit.StatModifiers,
            unit.curStamina,
            unit.overflowStamina,
            excludeUntilTurnEnd: false,
            breakpoints,
            out _,
            out _);

        // 1초 동안 30/s = 30 누적 후, 나머지 70을 20/s로 채워 총 4.5초 도달
        Assert.AreEqual(4.5f, predictedTime, 0.001f);

        // 실제 BattleTick으로 0.1초씩 시뮬레이션하여 동일 시점 도달 검증
        float elapsed = 0f;
        bool reached = false;
        for (int step = 0; step < 50; step++)
        {
            reached = unit.BattleTick(0.1f);
            elapsed += 0.1f;
            if (reached) break;
        }

        Assert.IsTrue(reached);
        Assert.AreEqual(predictedTime, elapsed, 0.11f);
        Assert.AreEqual(20f, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);
    }

    [Test]
    public void BaseCharacterStat_IsolatedFromTemporaryModifiers()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 120f, regenPerSec: 40f);
        playerChar.AddOrRefreshStatModifier(
            "TempBoost",
            StatModifierTarget.MaxStamina,
            StatModifierOp.Flat,
            30f,
            StatModifierLifetime.UntilTurnEnd,
            isBattleScoped: true);

        Assert.AreEqual(150f, playerChar.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(120f, playerChar.baseCharacterStat.maxStamina, 0.001f);

        playerChar.ExpireTurnEndModifiers();
        Assert.AreEqual(120f, playerChar.curCharacterStat.maxStamina, 0.001f);
    }

    [Test]
    public void TurnEnd_CalculateAndCommit_VigorAndSuspiciousDrug_MatchTimelinePrediction()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 120f, regenPerSec: 40f);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 25f);

        Player player = new Player(playerChar);
        // 구 수상한 약물 Clean Cut 이후에도 PreResetBonus + UntilTurnEnd MaxStamina 파이프라인을 동일 검증하기 위한 인메모리 Mock 유물
        LuaTable mockDrugTable = _luaEnv.DoString(@"
            local relic = {}
            function relic:OnInit(relicBase, owner)
                self.base = relicBase
                self.owner = owner
                self.used = false
            end
            function relic:OnBattleStart()
                self.used = true
                local c = self.owner.character
                c:AddOrRefreshStatModifier('MockDrug', EventStructs.StatModifierTarget.MaxStamina, EventStructs.StatModifierOp.Flat, 20, EventStructs.StatModifierLifetime.UntilTurnEnd, 0, true)
                c:TakeStamina(c, 20, EventStructs.StaminaFlag.Normal)
            end
            function relic:OnCalculateTurnEndStamina(info)
                if self.used then
                    info.preResetBonusStamina = info.preResetBonusStamina - 20
                end
                return info
            end
            function relic:OnTurnEnd()
                self.used = false
            end
            return relic
        ")[0] as LuaTable;
        _createdLuaTables.Add(mockDrugTable);
        var mockDrugData = new RelicData { relicName = "MockSuspiciousDrug", displayName = "MockSuspiciousDrug" };
        var mockDrug = new Relic(mockDrugData, player, mockDrugTable);
        _createdRelics.Add(mockDrug);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyCtrl = new StubCharacterController(enemyChar);
        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        battleManager.StartCombat();

        // 전투 시작 시 Mock 유물 발동 -> maxStamina 140, curStamina 20
        Assert.AreEqual(140f, playerChar.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(20f, playerChar.curStamina, 0.001f);

        // 플레이어가 턴을 획득하고 이동력 모두 소비(0), 스태미나 80 사용 -> 잔여 60, Vigor 2스택(+20 후속 회복) 보유
        playerChar.curStamina = 140f;
        battleManager.RequestTurnStart(playerChar);
        playerChar.curMoveRange = 0;
        playerChar.curStamina = 60f;
        AttachEffectFromCore(playerChar, "Vigor", 2, 1f);

        enemyChar.curStamina = 25f; // 도달까지 3.0초 ((100-25)/25)

        var timeline = new List<TimelineEntry>();
        battleManager.PredictTimeline(timeline);

        // 예측: 수상한 약물(-20 preReset) -> (60-20)*0.5 = 20 -> + Vigor 20 postReset = 40
        // 턴 종료 후 maxStamina는 120으로 복귀 -> 다음 차례까지 (120-40)/40 = 2.0초 (적 3.0초보다 앞!)
        TimelineEntry predictedEntry = default;
        bool foundPredicted = false;
        for (int i = 0; i < timeline.Count; i++)
        {
            if (timeline[i].isPredictedNextTurn)
            {
                predictedEntry = timeline[i];
                foundPredicted = true;
                break;
            }
        }

        Assert.IsTrue(foundPredicted);
        Assert.AreEqual(40f, predictedEntry.predictedStartStamina, 0.001f);
        Assert.AreEqual(2.0f, predictedEntry.timeUntilTurn, 0.001f);
        Assert.IsTrue(timeline[1].isPredictedNextTurn, "이월+활력으로 적(3.0초)보다 앞(1번 슬롯)에 예측되어야 함");

        // 실제 EndTurn 실행 후 예측과 100% 일치하는지 검증
        battleManager.EndTurn(playerCtrl);
        Assert.AreEqual(40f, playerChar.curStamina, 0.001f);
        Assert.AreEqual(120f, playerChar.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(0, playerChar.effectManager.GetEffects().Count);

        battleManager.Dispose();
        player.Dispose();
    }

    [Test]
    public void TimelinePredictor_PlayerTurnHoverPreview_AndEnemyTurnOmitsNextTurn()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 120f, regenPerSec: 40f);
        Character enemyA = CreateCharacter("EnemyA", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 40f);
        Character enemyB = CreateCharacter("EnemyB", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 25f);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyACtrl = new StubCharacterController(enemyA);
        var enemyBCtrl = new StubCharacterController(enemyB);

        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyACtrl, enemyBCtrl });
        battleManager.StartCombat();

        playerChar.curStamina = 120f;
        battleManager.RequestTurnStart(playerChar);
        playerChar.curMoveRange = 0;
        playerChar.curStamina = 80f; // 이월 시 40 -> (120-40)/40 = 2.0초
        enemyA.curStamina = 60f;     // (100-60)/40 = 1.0초
        enemyB.curStamina = 25f;     // (100-25)/25 = 3.0초

        var timeline = new List<TimelineEntry>();
        battleManager.PredictTimeline(timeline);

        // 순서: [나(현재)] - [EnemyA(1.0s)] - [내 다음 턴(2.0s)] - [EnemyB(3.0s)]
        Assert.AreEqual(4, timeline.Count);
        Assert.IsTrue(timeline[0].isCurrentTurn && timeline[0].character == playerChar);
        Assert.AreEqual(enemyA, timeline[1].character);
        Assert.IsTrue(timeline[2].isPredictedNextTurn && timeline[2].character == playerChar);
        Assert.AreEqual(enemyB, timeline[3].character);

        // 80코스트 카드 마우스 오버: 잔여 0 -> 이월 0 -> (120-0)/40 = 3.0s
        // EnemyB도 3.0s 동률일 경우 BattleManager.TickTeamCombatants와 동일하게 플레이어 팀이 우선 배치됨
        var cost80Preview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaSpent = 80f,
        };
        battleManager.PredictTimeline(timeline, in cost80Preview);
        Assert.AreEqual(0f, timeline[2].predictedStartStamina, 0.001f);
        Assert.IsTrue(timeline[2].isPredictedNextTurn, "도달 시간·오버플로우 동률 시 플레이어 팀이 우선 정렬되어야 함");

        // EnemyB가 2.8s로 더 빠를 때는 80코스트 사용 시 EnemyB 뒤로 밀려야 함
        enemyB.curStamina = 30f; // (100-30)/25 = 2.8초
        battleManager.PredictTimeline(timeline, in cost80Preview);
        Assert.AreEqual(enemyB, timeline[2].character);
        Assert.IsTrue(timeline[3].isPredictedNextTurn, "80코스트 사용 시 EnemyB(2.8s) 뒤로 밀려야 함");

        // 실제 플레이어 스태미나는 호버로 변경되지 않았어야 함
        Assert.AreEqual(80f, playerChar.curStamina, 0.001f);

        // 적 턴일 때는 적의 다음 턴 예측 슬롯이 추가되지 않아야 함
        battleManager.EndTurn(playerCtrl);
        enemyA.curStamina = 100f;
        battleManager.RequestTurnStart(enemyA);
        battleManager.PredictTimeline(timeline);

        Assert.AreEqual(3, timeline.Count);
        for (int i = 0; i < timeline.Count; i++)
        {
            Assert.IsFalse(timeline[i].isPredictedNextTurn);
        }

        battleManager.Dispose();
    }

    [Test]
    public void TimelinePredictor_MarksStunnedUnits_AndSupportsPreviewStun()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 120f, regenPerSec: 40f);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 25f);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyCtrl = new StubCharacterController(enemyChar);
        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        battleManager.StartCombat();

        playerChar.curStamina = 120f;
        battleManager.RequestTurnStart(playerChar);

        var timeline = new List<TimelineEntry>();

        // 1. 카드 호버로 적에게 기절을 걸 때 미리보기 확인
        var stunPreview = new TimelinePreviewRequest
        {
            hasPreview = true,
            casterStaminaSpent = 30f,
            targetCharacter = enemyChar,
            targetGrantsStun = true,
        };
        battleManager.PredictTimeline(timeline, in stunPreview);
        Assert.IsTrue(timeline[1].isStunned || timeline[2].isStunned);

        // 2. 실제로 기절 상태이상 부여 시 타임라인에서 Stun 감지 확인
        AttachEffectFromCore(enemyChar, "Stun", 1, 1f);
        battleManager.PredictTimeline(timeline);
        bool enemyMarkedStunned = false;
        for (int i = 0; i < timeline.Count; i++)
        {
            if (timeline[i].character == enemyChar && timeline[i].isStunned)
            {
                enemyMarkedStunned = true;
                break;
            }
        }
        Assert.IsTrue(enemyMarkedStunned);

        battleManager.Dispose();
    }

    [Test]
    public void StaminaLowerBounds_Max40AndRegen5_AndDebuffDecreaseClampsWithoutFreeOverflow()
    {
        Character unit = CreateCharacter("GuardedUnit", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        unit.curStamina = 90f;

        // Combat 중 디버프로 MaxStamina 감소 (100 -> 70): curStamina(90)는 70으로 클램프, 공짜 overflowStamina 미생성
        unit.AddOrRefreshStatModifier(
            "Debuff_MaxStam_Drop",
            StatModifierTarget.MaxStamina,
            StatModifierOp.Flat,
            -30f,
            StatModifierLifetime.Permanent);
        Assert.AreEqual(70f, unit.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(70f, unit.curStamina, 0.001f);
        Assert.AreEqual(0f, unit.overflowStamina, 0.001f);

        // 극단적 디버프에도 MaxStamina 하한 40f, StaminaRegen 하한 5f/s 유지
        unit.AddOrRefreshStatModifier(
            "Debuff_MaxStam_Extreme",
            StatModifierTarget.MaxStamina,
            StatModifierOp.Flat,
            -999f,
            StatModifierLifetime.Permanent);
        unit.AddOrRefreshStatModifier(
            "Debuff_Regen_Extreme",
            StatModifierTarget.StaminaRegen,
            StatModifierOp.Flat,
            -999f,
            StatModifierLifetime.Permanent);
        Assert.AreEqual(Character.MinMaxStamina, unit.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(40f, unit.curCharacterStat.maxStamina, 0.001f);
        Assert.AreEqual(40f, unit.curStamina, 0.001f);
        Assert.AreEqual(0f, unit.overflowStamina, 0.001f);
        Assert.AreEqual(Character.MinStaminaRegenPerSecond, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);
        Assert.AreEqual(5f, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);

        // 상한 없음 확인
        unit.RemoveStatModifier("Debuff_MaxStam_Drop");
        unit.RemoveStatModifier("Debuff_MaxStam_Extreme");
        unit.AddOrRefreshStatModifier(
            "Buff_MaxStam_Huge",
            StatModifierTarget.MaxStamina,
            StatModifierOp.Flat,
            250f,
            StatModifierLifetime.Permanent);
        Assert.AreEqual(350f, unit.curCharacterStat.maxStamina, 0.001f);
    }

    [Test]
    public void TurnEndCarryOver_DecaysOverflowByHalf_AndPreservesExcessInOverflow()
    {
        Character unit = CreateCharacter("CarryUnit", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        unit.curStamina = 100f;
        // 1초 틱으로 overflowStamina = 20f 누적
        unit.BattleTick(1.0f);
        Assert.AreEqual(20f, unit.overflowStamina, 0.001f);

        // 잔여 60 + overflow 20 = 80 -> * 0.5 = 40 + Vigor(1스택, +10) = 50 (순수 이월 검증: 이동력 0)
        unit.curMoveRange = 0;
        unit.curStamina = 60f;
        AttachEffectFromCore(unit, "Vigor", 1, 1f);

        TurnEndStaminaInfo info = unit.CalculateTurnEndStamina();
        float predicted = Character.ComputeCarriedStamina(unit.curStamina, unit.overflowStamina, in info);
        Assert.AreEqual(50f, predicted, 0.001f);

        unit.CommitTurnEndStamina(in info);
        Assert.AreEqual(50f, unit.curStamina, 0.001f);
        Assert.AreEqual(0f, unit.overflowStamina, 0.001f);

        // 이전 Vigor 1스택 정리 후 2차 검증
        unit.effectManager.ClearAllEffects(true);

        // 이월 결과가 maxStamina(100)를 초과하면 초과분은 overflowStamina에 보존
        unit.curStamina = 100f;
        unit.BattleTick(2.0f); // overflow = 40f
        AttachEffectFromCore(unit, "Vigor", 5, 1f); // +50 postResetBonus -> (100+40)*0.5 + 50 = 120
        TurnEndStaminaInfo overInfo = unit.CalculateTurnEndStamina();
        float overPredicted = Character.ComputeCarriedStamina(unit.curStamina, unit.overflowStamina, in overInfo);
        Assert.AreEqual(120f, overPredicted, 0.001f);

        unit.CommitTurnEndStamina(in overInfo);
        Assert.AreEqual(100f, unit.curStamina, 0.001f);
        Assert.AreEqual(20f, unit.overflowStamina, 0.001f);
    }

    [Test]
    public void Stun_TimeClock_FreezesATB_MaxRefreshOnly_AndMatchesTimelinePrediction()
    {
        Character unit = CreateCharacter("StunnedUnit", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 20f);
        unit.curStamina = 40f;

        // 기절 2.0초 부여
        Effect stun = AttachEffectFromCore(unit, "Stun", 1, 2.0f);
        Assert.AreEqual(EffectClockType.Time, stun.Data.clockType);
        Assert.AreEqual(1, stun.currentStack);
        Assert.AreEqual(2.0f, stun.currentDuration, 0.001f);

        // 재부여 시 합산 금지, 최댓값(Max) 갱신만 허용
        AttachEffectFromCore(unit, "Stun", 1, 1.0f); // 1.0 < 2.0 -> 2.0 유지
        Assert.AreEqual(1, stun.currentStack);
        Assert.AreEqual(2.0f, stun.currentDuration, 0.001f);

        AttachEffectFromCore(unit, "Stun", 1, 3.0f); // 3.0 > 2.0 -> 3.0 갱신
        Assert.AreEqual(1, stun.currentStack);
        Assert.AreEqual(3.0f, stun.currentDuration, 0.001f);

        // TimelinePredictor 예측: 기절 3.0s 충전 정지 + (100-40)/20 = 3.0s -> 총 6.0초
        var breakpoints = new List<float>(4);
        float predicted = StatModifierEvaluator.CalculateTimeUntilTurn(
            unit.baseCharacterStat,
            unit.StatModifiers,
            unit.curStamina,
            unit.overflowStamina,
            excludeUntilTurnEnd: false,
            breakpoints,
            out _,
            out _,
            stunFreezeDuration: unit.GetRemainingStunDuration());
        Assert.AreEqual(6.0f, predicted, 0.001f);

        // 기절 중 BattleTick(2.0f): EffectManager.Tick은 정상 진행(3.0 -> 1.0), 스태미나 충전은 완전 정지(40 유지)
        bool readyDuringStun = unit.BattleTick(2.0f);
        Assert.IsFalse(readyDuringStun);
        Assert.AreEqual(40f, unit.curStamina, 0.001f);
        Assert.AreEqual(1.0f, unit.GetRemainingStunDuration(), 0.001f);

        // 기절 잔여 1.0s를 넘는 BattleTick(1.5f): 1.0s 시점 기절 해제 + 잔여 0.5s * 20/s = 10 충전 -> 50f
        bool readyAfterUnlock = unit.BattleTick(1.5f);
        Assert.IsFalse(readyAfterUnlock);
        Assert.IsFalse(unit.IsIncapacitated());
        Assert.AreEqual(50f, unit.curStamina, 0.001f);
    }

    [Test]
    public void Stun_AppliedMidTurn_EndsCurrentTurnImmediately_InsideAndOutsideBarrier()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 20f);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyCtrl = new StubCharacterController(enemyChar);
        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        battleManager.StartCombat();

        // 1. 배리어 외부에서 턴 도중 기절 피격 -> 즉시 현재 턴 종료
        playerChar.curStamina = 100f;
        battleManager.RequestTurnStart(playerChar);
        Assert.AreEqual(BattleState.TurnInProgress, battleManager.battleState);
        Assert.AreSame(playerCtrl, battleManager.currentTurnController);

        AttachEffectFromCore(playerChar, "Stun", 1, 2.0f);
        Assert.AreEqual(BattleState.Combat, battleManager.battleState);
        Assert.IsNull(battleManager.currentTurnController);
        Assert.AreEqual(1, playerCtrl.TurnEndCount);

        // 2. 배리어 내부에서 턴 도중 기절 피격 -> 배리어 종료 시점에 턴 즉시 종료
        enemyChar.curStamina = 100f;
        battleManager.RequestTurnStart(enemyChar);
        Assert.AreEqual(BattleState.TurnInProgress, battleManager.battleState);

        battleManager.BeginResolutionScope();
        AttachEffectFromCore(enemyChar, "Stun", 1, 2.0f);
        Assert.AreEqual(BattleState.TurnInProgress, battleManager.battleState, "배리어 활성 중에는 동기 EndTurn 금지");
        battleManager.EndResolutionScope();

        Assert.AreEqual(BattleState.Combat, battleManager.battleState);
        Assert.IsNull(battleManager.currentTurnController);
        Assert.AreEqual(1, enemyCtrl.TurnEndCount);

        battleManager.Dispose();
    }

    [Test]
    public void TurnReadyQueue_HandsOffWithoutExtraWorldTick_AndRespectsOverflowAndPlayerTiebreak()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        Character enemyA = CreateCharacter("EnemyA", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 20f);
        Character enemyB = CreateCharacter("EnemyB", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 20f);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyACtrl = new StubCharacterController(enemyA);
        var enemyBCtrl = new StubCharacterController(enemyB);

        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyACtrl, enemyBCtrl });
        battleManager.StartCombat();

        // Player와 EnemyA가 동일 틱에 정확히 동률 overflow(10)로 도달, EnemyB는 아직 20
        playerChar.curStamina = 90f;
        enemyA.curStamina = 90f;
        enemyB.curStamina = 20f;

        battleManager.Update(1.0f); // +20 -> Player(100, ov 10), EnemyA(100, ov 10), EnemyB(40)
        Assert.AreEqual(BattleState.TurnInProgress, battleManager.battleState);
        Assert.AreSame(playerCtrl, battleManager.currentTurnController, "동률 overflow 시 플레이어 우선");
        Assert.AreEqual(1, battleManager.TurnReadyQueueCount, "EnemyA는 대기 큐에 보존되어야 함");
        Assert.AreEqual(40f, enemyB.curStamina, 0.001f);

        // 플레이어 턴 종료 (잔여 0으로 이월 0)
        playerChar.curStamina = 0f;
        battleManager.EndTurn(playerCtrl);
        Assert.AreEqual(BattleState.Combat, battleManager.battleState);

        // 다음 Update(1.0f): 대기 큐 선검사로 추가 월드 틱 없이 EnemyA 턴 즉시 승계!
        battleManager.Update(1.0f);
        Assert.AreEqual(BattleState.TurnInProgress, battleManager.battleState);
        Assert.AreSame(enemyACtrl, battleManager.currentTurnController);
        Assert.AreEqual(0, battleManager.TurnReadyQueueCount);
        Assert.AreEqual(40f, enemyB.curStamina, 0.001f, "대기 큐 승계 프레임에서는 추가 월드 틱이 진행되지 않아야 함");

        battleManager.Dispose();
    }

    [Test]
    public void TurnReadyQueue_ConsecutiveTurnFromCarryOver_NonRecursiveAndUnlimitedPriority()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, maxStamina: 100f, regenPerSec: 20f);
        Character enemyChar = CreateCharacter("Enemy", CharacterFaction.Enemy, maxStamina: 100f, regenPerSec: 20f);

        var playerCtrl = new StubCharacterController(playerChar);
        var enemyCtrl = new StubCharacterController(enemyChar);

        var battleManager = new BattleManager();
        battleManager.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        battleManager.StartCombat();

        // Player와 Enemy 모두 같은 틱에 도달하되, Player가 먼저 턴을 얻고 Enemy는 높은 overflow로 대기 큐에 존재
        playerChar.curStamina = 95f;
        enemyChar.curStamina = 90f;
        battleManager.Update(1.0f); // Player(ov 15) 턴 시작, Enemy(ov 10) 대기 큐
        Assert.AreSame(playerCtrl, battleManager.currentTurnController);
        Assert.AreEqual(1, battleManager.TurnReadyQueueCount);

        // 1차 연속 턴: Player가 잔여 100 + ov 15 + Vigor 5(+50) = 107.5 >= 100으로 EndTurn
        AttachEffectFromCore(playerChar, "Vigor", 5, 1f);
        battleManager.EndTurn(playerCtrl);

        // EndTurn 내 동기 재귀 StartTurn 금지: Combat 상태 유지 + 대기 큐 최상단 삽입
        Assert.AreEqual(BattleState.Combat, battleManager.battleState);
        Assert.IsNull(battleManager.currentTurnController);
        Assert.AreEqual(1, playerCtrl.TurnStartCount);
        Assert.AreEqual(2, battleManager.TurnReadyQueueCount);

        // 다음 Update: 대기 중인 Enemy보다 Player가 연속 턴 최상단 우선권으로 즉시 승계
        battleManager.Update(0.5f);
        Assert.AreSame(playerCtrl, battleManager.currentTurnController);
        Assert.AreEqual(2, playerCtrl.TurnStartCount);
        Assert.AreEqual(0, enemyCtrl.TurnStartCount);

        // 2차 연속 턴(무제한 우선권 검증): 다시 이월 >= 100 달성 시 재차 Player 우선
        AttachEffectFromCore(playerChar, "Vigor", 5, 1f);
        battleManager.EndTurn(playerCtrl);
        Assert.AreEqual(BattleState.Combat, battleManager.battleState);

        battleManager.Update(0.5f);
        Assert.AreSame(playerCtrl, battleManager.currentTurnController);
        Assert.AreEqual(3, playerCtrl.TurnStartCount);
        Assert.AreEqual(0, enemyCtrl.TurnStartCount);

        // 이제 스태미나를 소진하고 턴 종료하면 대기 중이던 Enemy로 승계
        playerChar.curStamina = 0f;
        battleManager.EndTurn(playerCtrl);
        battleManager.Update(0.5f);
        Assert.AreSame(enemyCtrl, battleManager.currentTurnController);
        Assert.AreEqual(1, enemyCtrl.TurnStartCount);

        battleManager.Dispose();
    }
}
