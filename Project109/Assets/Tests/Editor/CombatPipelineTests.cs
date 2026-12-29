using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CardTypes;
using NUnit.Framework;
using UnityEngine;
using EventStructs;

[TestFixture]
public class CombatPipelineTests
{
    private GameObject _testGo;
    private Character _character;

    [SetUp]
    public void SetUp()
    {
        _testGo = new GameObject("TestCombatant");
        _character = _testGo.AddComponent<Character>();
        typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_character, null);
        _character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveStaminaCost = 4,
        });
    }

    [TearDown]
    public void TearDown()
    {
        if (_testGo != null)
        {
            UnityEngine.Object.DestroyImmediate(_testGo);
        }
        DamageTypeRegistry.Reset();
    }

    [Test]
    public void DamageCalculation_WithMultiplier_ReducesHpByCalculatedAmount()
    {
        // Arrange: 20 기본 데미지에 1.5x 배율 (총 30 데미지)
        var info = new DamageInfo(null, _character, 20f, DamageFlag.Normal);
        info.damageMultiplier = 1.5f;

        // Act: 실제 Character.TakeDamage 호출!
        _character.TakeDamage(info);

        // Assert
        Assert.AreEqual(70f, _character.curHealth);
        Assert.AreEqual(0f, _character.shield);
        Assert.IsFalse(_character.isDead);
    }

    [Test]
    public void ShieldAbsorption_PartialAbsorption_BreaksShieldAndPassesRemainderToHp()
    {
        // Arrange: 20 쉴드 부여 후 35 데미지 (실드 20 흡수 파괴 + HP 15 차감)
        _character.TakeShield(new ShieldInfo(null, _character, 20f, 2));
        Assert.AreEqual(20f, _character.shield);

        var info = new DamageInfo(null, _character, 35f, DamageFlag.Normal);

        // Act: 실제 Character.TakeDamage 호출!
        _character.TakeDamage(info);

        // Assert
        Assert.AreEqual(0f, _character.shield);
        Assert.AreEqual(85f, _character.curHealth); // 100 - 15 = 85
        Assert.IsFalse(_character.isDead);
    }

    [Test]
    public void ShieldAbsorption_FullAbsorption_PreservesHpAndRetainsRemainingShield()
    {
        // Arrange: 50 쉴드 부여 후 20 데미지 (실드 20 차감, 잔여 실드 30, HP 무피해)
        _character.TakeShield(new ShieldInfo(null, _character, 50f, 2));

        var info = new DamageInfo(null, _character, 20f, DamageFlag.Normal);

        // Act: 실제 Character.TakeDamage 호출!
        _character.TakeDamage(info);

        // Assert
        Assert.AreEqual(30f, _character.shield);
        Assert.AreEqual(100f, _character.curHealth);
        Assert.IsFalse(_character.isDead);
    }

    [Test]
    public void DamageFlag_IgnoreShield_BypassesShieldCompletely()
    {
        // Arrange: 100 쉴드 부여 후 40 관통 데미지
        _character.TakeShield(new ShieldInfo(null, _character, 100f, 2));

        var info = new DamageInfo(null, _character, 40f, DamageFlag.IgnoreShield);

        // Act: 실제 Character.TakeDamage 호출!
        _character.TakeDamage(info);

        // Assert: 쉴드는 100 그대로 유지되고 HP만 40 차감
        Assert.AreEqual(100f, _character.shield);
        Assert.AreEqual(60f, _character.curHealth);
    }

    [Test]
    public void FatalDamage_ReducesHpToZero_TransitionsToDieState()
    {
        // Arrange: HP 100인 상태에서 120 치사 데미지
        var info = new DamageInfo(null, _character, 120f, DamageFlag.Normal);

        bool diedEventFired = false;
        _character.OnCharacterDied += (c) => diedEventFired = true;

        // Act: 실제 Character.TakeDamage 호출!
        _character.TakeDamage(info);

        // Assert: 체력 0, 사망 상태 및 Die 전이, 사망 이벤트 발행
        Assert.AreEqual(0f, _character.curHealth);
        Assert.IsTrue(_character.isDead);
        Assert.AreEqual(CharacterState.Die, _character.currentState);
        Assert.IsTrue(diedEventFired);
    }

    [Test]
    public void TakeHeal_Normal_RecoversHpUpToMaxHealth()
    {
        // Arrange: 50 데미지 입혀 50 HP 상태로 만든 후 30 힐 (-> 80 HP)
        _character.TakeDamage(new DamageInfo(null, _character, 50f, DamageFlag.Normal));
        Assert.AreEqual(50f, _character.curHealth);

        // Act: 실제 Character.TakeHeal 호출!
        _character.TakeHeal(new HealInfo(null, _character, 30f));

        // Assert
        Assert.AreEqual(80f, _character.curHealth);

        // 50 추가 힐 시 maxHealth(100)를 초과하지 않음
        _character.TakeHeal(new HealInfo(null, _character, 50f));
        Assert.AreEqual(100f, _character.curHealth);
    }

    [Test]
    public void TakeHeal_OverHealFlag_AllowsHpExceedingMaxHealth()
    {
        // Arrange: 이미 100 풀피 상태에서 OverHeal 30 힐
        _character.TakeHeal(new HealInfo(null, _character, 30f, HealFlag.OverHeal));

        // Assert: 130까지 초과 회복 허용
        Assert.AreEqual(130f, _character.curHealth);
    }

    [Test]
    public void UpdateShieldDuration_ExpiresWhenDurationReachesZero()
    {
        // Arrange: 단일 실드 풀에 실드 30 부여
        _character.TakeShield(new ShieldInfo(null, _character, 30f, 1));
        Assert.AreEqual(30f, _character.shield);
        Assert.IsFalse(_character.retainShieldNextTurn);

        // Act: 다음 자신의 턴 시작 시 만료 정산 호출
        _character.UpdateShieldDuration();

        // Assert: 소멸 억제 플래그가 없으므로 단일 실드 풀 전량 소멸
        Assert.AreEqual(0f, _character.shield);
    }

    [Test]
    public void UpdateShieldDuration_RetainShieldNextTurn_PreservesOnceThenExpires()
    {
        // Arrange: 단일 실드 풀에 실드 40 부여 + 소멸 억제 플래그 활성화(Fortress/유물)
        _character.TakeShield(new ShieldInfo(null, _character, 40f, 2));
        _character.retainShieldNextTurn = true;

        // Act 1: 첫 번째 턴 시작 정산 (소멸 억제 1회 소비, 실드 40 유지)
        _character.UpdateShieldDuration();
        Assert.AreEqual(40f, _character.shield);
        Assert.IsFalse(_character.retainShieldNextTurn);

        // Act 2: 두 번째 턴 시작 정산 (억제 플래그 없음 -> 전량 소멸)
        _character.UpdateShieldDuration();
        Assert.AreEqual(0f, _character.shield);
    }

    private sealed class PriorityOrderTakeEffectListener : IOnBeforeTakeEffect
    {
        private readonly string _tag;
        private readonly List<string> _log;
        private readonly bool _cancelEffect;
        private readonly bool _isOneShot;
        public bool Consumed { get; private set; }

        public PriorityOrderTakeEffectListener(string tag, List<string> log, bool cancelEffect = false, bool isOneShot = false)
        {
            _tag = tag;
            _log = log;
            _cancelEffect = cancelEffect;
            _isOneShot = isOneShot;
        }

        public void OnBeforeTakeEffect(ref EffectInfo info)
        {
            if (_isOneShot && info.effectFlags.HasFlag(EffectFlag.Cancel))
            {
                return;
            }

            _log.Add(_tag);
            if (_isOneShot)
            {
                Consumed = true;
            }
            if (_cancelEffect)
            {
                info.effectFlags |= EffectFlag.Cancel;
            }
        }
    }

    [Test]
    public void EventBus_FourPriorityTiersAndFifoWithinTier_ExecuteInDeterministicOrder()
    {
        var log = new List<string>();
        var oneShot = new PriorityOrderTakeEffectListener("OneShot", log, isOneShot: true);
        var relic1 = new PriorityOrderTakeEffectListener("Relic1", log);
        var relic2 = new PriorityOrderTakeEffectListener("Relic2", log);
        var status1 = new PriorityOrderTakeEffectListener("Status1", log);
        var status2 = new PriorityOrderTakeEffectListener("Status2", log);
        var immunity = new PriorityOrderTakeEffectListener("Immunity", log, cancelEffect: true);

        // 의도적으로 뒤섞인 순서로 등록
        _character.eventBus.Add<IOnBeforeTakeEffect>(oneShot, EventPriority.OneShotTrigger);
        _character.eventBus.Add<IOnBeforeTakeEffect>(relic1, EventPriority.PassiveRelic);
        _character.eventBus.Add<IOnBeforeTakeEffect>(status1, EventPriority.StatusEffect);
        _character.eventBus.Add<IOnBeforeTakeEffect>(relic2, EventPriority.PassiveRelic);
        _character.eventBus.Add<IOnBeforeTakeEffect>(status2, EventPriority.StatusEffect);
        _character.eventBus.Add<IOnBeforeTakeEffect>(immunity, EventPriority.SystemImmunity);

        var dummyData = new EffectData { effectName = "DummyDebuff", clockType = EffectClockType.Time };
        var dummyEffect = new Effect(dummyData, null);
        _character.TakeEffect(new EffectInfo(_character, _character, dummyEffect, 1, 3f));

        // SystemImmunity(0) -> StatusEffect(100 FIFO: Status1, Status2) -> PassiveRelic(200 FIFO: Relic1, Relic2)
        // 상위 Immunity에서 Cancel 설정되어 하위 OneShotTrigger는 소모되지 않음
        CollectionAssert.AreEqual(
            new[] { "Immunity", "Status1", "Status2", "Relic1", "Relic2" },
            log,
            "EventBus는 4단계 우선순위 티어 및 동일 티어 내 FIFO 순서로 실행되어야 합니다.");
        Assert.IsFalse(oneShot.Consumed, "상위 티어에서 무효화된 경우 하위 1회성 트리거는 소모되지 않아야 합니다.");
        Assert.IsFalse(_character.effectManager.HasEffect("DummyDebuff"));
    }

    [Test]
    public void TimeEffect_Restack_PreservesTickTimer_AndAppliesMaxOrAddDuration_StunAlwaysMax()
    {
        // 1. 기본 Max 갱신 + 틱 타이머(elapsedSinceLastTick) 보존 + StackDecay
        var decayData = new EffectData
        {
            effectName = "TestPoison",
            clockType = EffectClockType.Time,
            expirationType = EffectExpirationType.StackDecay
        };
        var e1 = new Effect(decayData, null);
        _character.effectManager.AddEffect(_character, e1, stack: 2, duration: 5f);
        e1.elapsedSinceLastTick = 0.75f;

        // 더 짧은 지속시간(2f) 재부여 -> 기본 Max 유지(5f), 틱 타이머 0.75f 보존
        _character.effectManager.AddEffect(_character, new Effect(decayData, null), stack: 1, duration: 2f, flags: EffectFlag.Normal);
        Assert.AreEqual(3, e1.currentStack);
        Assert.AreEqual(5f, e1.currentDuration, 0.001f, "기본 재부여는 Max 규칙으로 기존 잔여 시간을 보존해야 합니다.");
        Assert.AreEqual(0.75f, e1.elapsedSinceLastTick, 0.001f, "재부여 시 틱 타이머는 무조건 보존되어야 합니다.");

        // 2. EffectFlag.AddDuration -> 지속시간 합산(5f + 2f = 7f), 틱 타이머 0.75f 보존
        _character.effectManager.AddEffect(_character, new Effect(decayData, null), stack: 1, duration: 2f, flags: EffectFlag.AddDuration);
        Assert.AreEqual(4, e1.currentStack);
        Assert.AreEqual(7f, e1.currentDuration, 0.001f, "AddDuration 플래그 시 지속시간이 합산되어야 합니다.");
        Assert.AreEqual(0.75f, e1.elapsedSinceLastTick, 0.001f);

        // StackDecay 만료 테스트: 1스택만 감소하고 지속시간 재충전
        e1.OnTimeOut();
        Assert.AreEqual(3, e1.currentStack);
        Assert.Greater(e1.currentDuration, 0f);

        // 3. ExpireAll 만료 테스트: 잔여 스택 전체 일괄 만료
        var expireAllData = new EffectData
        {
            effectName = "TestExpireAll",
            clockType = EffectClockType.Time,
            expirationType = EffectExpirationType.ExpireAll
        };
        var eAll = new Effect(expireAllData, null);
        _character.effectManager.AddEffect(_character, eAll, stack: 3, duration: 4f);
        eAll.OnTimeOut();
        Assert.AreEqual(0, eAll.currentStack, "ExpireAll 유형은 만료 시 모든 스택이 일괄 소멸해야 합니다.");

        // 4. Stun은 AddDuration 플래그가 들어와도 항상 Max 고정
        var stunData = new EffectData
        {
            effectName = "Stun",
            clockType = EffectClockType.Time,
            expirationType = EffectExpirationType.ExpireAll
        };
        var stun = new Effect(stunData, null);
        _character.effectManager.AddEffect(_character, stun, stack: 1, duration: 2.5f);
        _character.effectManager.AddEffect(_character, new Effect(stunData, null), stack: 1, duration: 1.5f, flags: EffectFlag.AddDuration);
        Assert.AreEqual(2.5f, stun.currentDuration, 0.001f, "Stun은 AddDuration 플래그와 무관하게 항상 Max 갱신으로 고정되어야 합니다.");
    }

    [Test]
    public void MoveStaminaCost_ComputesAffordableTilesAndRespectsMinClamp()
    {
        // Arrange: maxStamina=12, moveStaminaCost=4 기준
        _character.curStamina = 12f;
        Assert.AreEqual(4, _character.CurrentMoveStaminaCost);
        Assert.AreEqual(3, _character.GetAffordableMoveTiles());

        // Act: 이동 비용 할인 모디파이어 중첩 시 최소 하한 1로 클램프
        _character.AddOrRefreshStatModifier("TestDiscount", StatTargetRegistry.MoveStaminaCostId, StatModifierOp.Flat, -10f, StatModifierLifetime.UntilTurnEnd, 0f, true);
        Assert.AreEqual(Character.MinMoveStaminaCost, _character.CurrentMoveStaminaCost);
        Assert.AreEqual(12, _character.GetAffordableMoveTiles());

        // 턴 종료 만료 후 기본 이동 비용 4로 복원
        _character.ExpireTurnEndModifiers();
        Assert.AreEqual(4, _character.CurrentMoveStaminaCost);
        Assert.AreEqual(3, _character.GetAffordableMoveTiles());
    }

    private sealed class FixedMultiplierTakeDamageListener : IOnBeforeTakeDamage
    {
        private readonly float _mult;
        public int TriggerCount { get; private set; }

        public FixedMultiplierTakeDamageListener(float mult)
        {
            _mult = mult;
        }

        public void OnBeforeTakeDamage(ref DamageInfo info)
        {
            TriggerCount++;
            info.damageMultiplier *= _mult;
        }
    }

    private sealed class CancelByDamageTypeTakeDamageListener : IOnBeforeTakeDamage
    {
        private readonly int _targetDamageTypeId;
        public int TriggerCount { get; private set; }

        public CancelByDamageTypeTakeDamageListener(int targetDamageTypeId)
        {
            _targetDamageTypeId = targetDamageTypeId;
        }

        public void OnBeforeTakeDamage(ref DamageInfo info)
        {
            TriggerCount++;
            if (_targetDamageTypeId < 0 || info.damageTypeID == _targetDamageTypeId)
            {
                info.damageFlags |= DamageFlag.Cancel;
            }
        }
    }

    private sealed class OneShotDamageListener : IOnBeforeTakeDamage
    {
        public bool Consumed { get; private set; }
        public int TriggerCount { get; private set; }

        public void OnBeforeTakeDamage(ref DamageInfo info)
        {
            TriggerCount++;
            Consumed = true;
            info.damageMultiplier *= 0.5f;
        }
    }

    [Test]
    public void DamageTypeRegistry_BidirectionalMapping_UserModNamespaceOrder_AndLuaHelper()
    {
        // 1. Reset 직후에는 엔진 최소 기본값("Normal" = 0)만 예약되고 Core 유형은 C#에 하드코딩되지 않아야 함
        DamageTypeRegistry.Reset();
        Assert.AreEqual(DamageTypeRegistry.NormalId, DamageTypeRegistry.GetId("Normal"));
        Assert.AreEqual(DamageTypeRegistry.InvalidId, DamageTypeRegistry.GetId("Bleeding"), "Core 피해 유형은 C# 하드코딩이 아닌 Core 모드 YAML 적재로 등록되어야 합니다.");
        Assert.AreEqual(DamageTypeRegistry.InvalidId, DamageTypeRegistry.GetId("UnregisteredType"));
        Assert.AreEqual(string.Empty, DamageTypeRegistry.GetName(9999));

        // 2. Core 모드 YAML/DamageTypes 적재 + 다중 유저 모드 오름차순 적재 및 "modId:type" 네임스페이스 충돌 방지 검증
        string tempModsRoot = Path.Combine(Path.GetTempPath(), "P109_DamageTypesTest_" + Guid.NewGuid().ToString("N"));
        GameObject luaGo = null;
        LuaManager luaMgr = null;
        try
        {
            string modADir = Path.Combine(tempModsRoot, "AlphaMod", "YAML", "DamageTypes");
            string modBDir = Path.Combine(tempModsRoot, "BetaMod", "YAML", "DamageTypes");
            Directory.CreateDirectory(modADir);
            Directory.CreateDirectory(modBDir);

            File.WriteAllText(Path.Combine(modADir, "types.yaml"), "damageTypes:\n  - Frost\n  - Lightning\n");
            File.WriteAllText(Path.Combine(modBDir, "types.yaml"), "damageTypeId: Frost\n");

            EditorTestResetUtility.ResetLuaAndModStaticState();
            luaGo = new GameObject("TestLuaManager_DamageTypes");
            luaMgr = luaGo.AddComponent<LuaManager>();
            typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(luaMgr, null);

            ModLoader.Instance.LoadAllMods();
            ModLoader.Instance.LoadUserModsFromRoot(tempModsRoot);

            int normalId = DamageTypeRegistry.GetId("Normal");
            int magicId = DamageTypeRegistry.GetId("Magic");
            int bleedingId = DamageTypeRegistry.GetId("Bleeding");
            int poisonId = DamageTypeRegistry.GetId("Poison");
            int burnId = DamageTypeRegistry.GetId("Burn");
            int collisionId = DamageTypeRegistry.GetId("Collision");
            int reflectedId = DamageTypeRegistry.GetId("Reflected");

            Assert.AreEqual(DamageTypeRegistry.NormalId, normalId);
            Assert.Greater(magicId, normalId);
            Assert.AreEqual(bleedingId, DamageTypeRegistry.GetId("Core:Bleeding"));
            Assert.Greater(bleedingId, 0);
            Assert.Greater(poisonId, 0);
            Assert.Greater(burnId, 0);
            Assert.Greater(collisionId, 0);
            Assert.Greater(reflectedId, 0);
            Assert.AreEqual("Bleeding", DamageTypeRegistry.GetName(bleedingId));

            int alphaFrostId = DamageTypeRegistry.GetId("AlphaMod:Frost");
            int alphaLightningId = DamageTypeRegistry.GetId("AlphaMod:Lightning");
            int betaFrostId = DamageTypeRegistry.GetId("BetaMod:Frost");

            Assert.Greater(alphaFrostId, reflectedId);
            Assert.AreEqual(alphaFrostId + 1, alphaLightningId, "동일 모드 YAML 내 선언 순서를 보존해야 합니다.");
            Assert.AreEqual(alphaLightningId + 1, betaFrostId, "AlphaMod -> BetaMod 오름차순으로 결정론적 ID가 부여되어야 합니다.");
            Assert.AreNotEqual(alphaFrostId, betaFrostId, "다중 모드 동명 유형은 modId:type 네임스페이스로 충돌이 방지되어야 합니다.");
            Assert.AreEqual("AlphaMod:Frost", DamageTypeRegistry.GetName(alphaFrostId));
            Assert.AreEqual("BetaMod:Frost", DamageTypeRegistry.GetName(betaFrostId));

            // 3. Lua 샌드박스 DamageTypes 헬퍼 노출 검증
            object[] luaResult = luaMgr.luaEnv.DoString(@"
                return DamageTypes.GetId('Bleeding'), DamageTypes.GetName(DamageTypes.GetId('AlphaMod:Frost')), DamageTypes.GetId('BetaMod:Frost')
            ");
            Assert.AreEqual(bleedingId, Convert.ToInt32(luaResult[0]));
            Assert.AreEqual("AlphaMod:Frost", Convert.ToString(luaResult[1]));
            Assert.AreEqual(betaFrostId, Convert.ToInt32(luaResult[2]));
        }
        finally
        {
            if (luaMgr != null) luaMgr.Dispose();
            if (luaGo != null) UnityEngine.Object.DestroyImmediate(luaGo);
            EditorTestResetUtility.ResetLuaAndModStaticState();
            if (Directory.Exists(tempModsRoot))
            {
                Directory.Delete(tempModsRoot, true);
            }
        }
    }

    [Test]
    public void DamageMultiplier_EnforcesMinimumFloor_DisallowsZeroImmunity_AndKeepsUpperCapOpen()
    {
        // 1. damageMultiplier = 0f / 음수 / 극소값 -> MinDamageMultiplier 하한 적용 (0배 완전 면역 비허용)
        var zeroMultInfo = new DamageInfo(null, _character, 20f, DamageFlag.Normal);
        zeroMultInfo.damageMultiplier = 0f;
        DamageInfo zeroResult = _character.TakeDamage(zeroMultInfo);
        int expectedMinDmg = Mathf.RoundToInt(20f * Character.MinDamageMultiplier);
        Assert.AreEqual(Character.MinDamageMultiplier, zeroResult.damageMultiplier, 0.0001f);
        Assert.AreEqual(expectedMinDmg, zeroResult.finalDamageAmount, 0.001f, "배율 0은 MinDamageMultiplier로 클램핑되어야 합니다.");
        Assert.AreEqual(100f - expectedMinDmg, _character.curHealth, 0.001f);

        // 2. 다중 감쇠 리스너 중첩 (0.1 * 0.1 = 0.01 < MinDamageMultiplier)도 동일 하한 적용
        _character.curHealth = 100f;
        var heavyMitigation = new FixedMultiplierTakeDamageListener(0.05f);
        _character.eventBus.Add<IOnBeforeTakeDamage>(heavyMitigation, EventPriority.StatusEffect);

        DamageInfo stackedResult = _character.TakeDamage(new DamageInfo(null, _character, 40f, DamageFlag.Normal));
        int expectedStacked = Mathf.RoundToInt(40f * Character.MinDamageMultiplier);
        Assert.AreEqual(expectedStacked, stackedResult.finalDamageAmount, 0.001f);

        // 3. 프리뷰(TrySimulateCardDamagePreview)도 동일한 MinDamageMultiplier 하한을 공유해야 함
        GameObject casterGo = new GameObject("TestCaster_CapPreview");
        try
        {
            Character caster = casterGo.AddComponent<Character>();
            typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(caster, null);
            caster.faction = CharacterFaction.Player;
            caster.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 120f, staminaRegenPerSecond = 40f, moveStaminaCost = 4 });

            var cardData = new CardData
            {
                cardName = "PreviewCapStrike",
                cardType = "Attack",
                targetType = "Directional",
                parsedTargetType = TargetType.Directional,
                baseValues = new Dictionary<string, float> { { "damage", 40f } }
            };
            var card = new Card(cardData, caster, null, 1, false);

            bool ok = CombatFacing.TrySimulateCardDamagePreview(caster, _character, card, Vector2Int.zero, out DamagePreviewInfo preview);
            Assert.IsTrue(ok);
            Assert.AreEqual(expectedStacked, preview.expectedDamage, "프리뷰 예상 피해도 실제 파이프라인과 동일한 MinDamageMultiplier 하한을 적용해야 합니다.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(casterGo);
            _character.eventBus.Remove<IOnBeforeTakeDamage>(heavyMitigation);
        }

        // 4. 상한 오픈 검증: 10배 배율 정상 적용
        _character.curHealth = 500f;
        _character.InitializeStat(new CharacterStat { maxHealth = 500f, maxStamina = 100f, staminaRegenPerSecond = 10f, moveStaminaCost = 4 });
        var highMultInfo = new DamageInfo(null, _character, 20f, DamageFlag.Normal);
        highMultInfo.damageMultiplier = 10f;
        DamageInfo highResult = _character.TakeDamage(highMultInfo);
        Assert.AreEqual(200f, highResult.finalDamageAmount, 0.001f, "damageMultiplier 상한은 오픈되어야 합니다.");
        Assert.AreEqual(300f, _character.curHealth, 0.001f);
    }

    [Test]
    public void DamageFlagCancel_AndPersistentImmunity_BlockHPLossBleedingAndPreserveOneShotTriggers()
    {
        DamageTypeRegistry.Reset();
        ModLoader.LoadDamageTypesFromPath(
            Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "DamageTypes"),
            DamageTypeRegistry.CoreModId);
        int bleedingId = DamageTypeRegistry.GetId("Bleeding");
        int poisonId = DamageTypeRegistry.GetId("Poison");
        Assert.Greater(bleedingId, 0);
        Assert.Greater(poisonId, 0);

        bool hitVisualFired = false;
        _character.OnCharacterHitVisual += (_, __) => hitVisualFired = true;

        // 1. 상시 면역 세트: sourceId 기반 중복 등록/부분 해제 및 HPLoss(Bleeding) 차단 검증
        _character.AddDamageTypeImmunity("Source_A", "Bleeding");
        _character.AddDamageTypeImmunity("Source_B", bleedingId);
        Assert.IsTrue(_character.IsImmuneToDamageType("Bleeding"));

        DamageInfo bleedBlocked = _character.TakeDamage(new DamageInfo(null, _character, 15f, DamageFlag.HPLoss, bleedingId));
        Assert.IsTrue(bleedBlocked.HasFlag(DamageFlag.Cancel), "출혈 상시 면역 시 HPLoss 출혈 피해가 DamageFlag.Cancel로 차단되어야 합니다.");
        Assert.AreEqual(0f, bleedBlocked.finalDamageAmount);
        Assert.AreEqual(100f, _character.curHealth);
        Assert.IsFalse(hitVisualFired, "Cancel된 피해는 피격 비주얼 이벤트를 발행하면 안 됩니다.");

        // 다른 피해 유형(Poison)은 정상 적용
        DamageInfo poisonHit = _character.TakeDamage(new DamageInfo(null, _character, 10f, DamageFlag.HPLoss, poisonId));
        Assert.IsFalse(poisonHit.HasFlag(DamageFlag.Cancel));
        Assert.AreEqual(10f, poisonHit.hpDamageAmount);
        Assert.AreEqual(90f, _character.curHealth);

        // Source_A만 제거해도 Source_B가 남아 출혈 면역 유지
        Assert.IsTrue(_character.RemoveDamageTypeImmunity("Source_A"));
        Assert.IsTrue(_character.IsImmuneToDamageType(bleedingId));
        DamageInfo stillBlocked = _character.TakeDamage(new DamageInfo(null, _character, 12f, DamageFlag.HPLoss, bleedingId));
        Assert.IsTrue(stillBlocked.HasFlag(DamageFlag.Cancel));
        Assert.AreEqual(90f, _character.curHealth);

        // Source_B까지 제거하면 출혈 피해 정상 적용
        Assert.IsTrue(_character.RemoveDamageTypeImmunity("Source_B", "Bleeding"));
        Assert.IsFalse(_character.IsImmuneToDamageType("Bleeding"));
        DamageInfo bleedApplied = _character.TakeDamage(new DamageInfo(null, _character, 12f, DamageFlag.HPLoss, bleedingId));
        Assert.IsFalse(bleedApplied.HasFlag(DamageFlag.Cancel));
        Assert.AreEqual(78f, _character.curHealth);

        // 2. HPLoss(NoTargetEvents) 피해가 SystemImmunity 티어는 통과하고 하위 티어는 우회하는지 검증
        var statusListener = new FixedMultiplierTakeDamageListener(1.5f);
        var oneShotListener = new OneShotDamageListener();
        var sysPoisonImmunity = new CancelByDamageTypeTakeDamageListener(poisonId);

        _character.eventBus.Add<IOnBeforeTakeDamage>(statusListener, EventPriority.StatusEffect);
        _character.eventBus.Add<IOnBeforeTakeDamage>(oneShotListener, EventPriority.OneShotTrigger);
        _character.eventBus.Add<IOnBeforeTakeDamage>(sysPoisonImmunity, EventPriority.SystemImmunity);

        // HPLoss Poison -> SystemImmunity가 Cancel, Status/OneShot 미호출
        DamageInfo hpLossPoison = _character.TakeDamage(new DamageInfo(null, _character, 20f, DamageFlag.HPLoss, poisonId));
        Assert.IsTrue(hpLossPoison.HasFlag(DamageFlag.Cancel));
        Assert.AreEqual(1, sysPoisonImmunity.TriggerCount);
        Assert.AreEqual(0, statusListener.TriggerCount, "HPLoss(NoTargetEvents) 피해는 StatusEffect 티어를 실행하면 안 됩니다.");
        Assert.IsFalse(oneShotListener.Consumed, "HPLoss(NoTargetEvents) 피해는 OneShotTrigger를 소모하면 안 됩니다.");
        Assert.AreEqual(78f, _character.curHealth);

        // 3. 일반 피해에서도 상위 SystemImmunity가 Cancel 설정 시 하위 StatusEffect/OneShotTrigger 미호출·미소모 검증
        var sysNormalImmunity = new CancelByDamageTypeTakeDamageListener(DamageTypeRegistry.NormalId);
        _character.eventBus.Add<IOnBeforeTakeDamage>(sysNormalImmunity, EventPriority.SystemImmunity);

        DamageInfo normalCanceled = _character.TakeDamage(new DamageInfo(null, _character, 30f, DamageFlag.Normal, DamageTypeRegistry.NormalId));
        Assert.IsTrue(normalCanceled.HasFlag(DamageFlag.Cancel));
        Assert.AreEqual(0f, normalCanceled.finalDamageAmount);
        Assert.AreEqual(0, statusListener.TriggerCount, "상위 티어에서 Cancel되면 하위 StatusEffect 리스너는 실행되지 않아야 합니다.");
        Assert.IsFalse(oneShotListener.Consumed, "상위 티어에서 Cancel되면 하위 1회성 트리거는 소모되지 않아야 합니다.");
        Assert.AreEqual(78f, _character.curHealth);
    }

    [Test]
    public void BleedingLuaEffect_RespectsPersistentDamageTypeImmunity()
    {
        GameObject luaGo = null;
        LuaManager luaMgr = null;
        try
        {
            EditorTestResetUtility.ResetLuaAndModStaticState();
            luaGo = new GameObject("TestLuaManager_BleedImmunity");
            luaMgr = luaGo.AddComponent<LuaManager>();
            typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(luaMgr, null);
            ModLoader.Instance.LoadAllMods();

            _character.TakeEffect(_character, "Bleeding", 6, 3f);
            Assert.AreEqual(6, _character.GetEffectStack("Bleeding"));

            // 출혈 상시 면역 부여 후 Bleeding.lua의 OnMoveStep 및 OnAfterUseCard 경로가 모두 차단되는지 확인
            _character.AddDamageTypeImmunity("UnitTag_Undead", "Bleeding");
            Effect bleed = _character.effectManager.GetEffect("Bleeding");
            Assert.IsNotNull(bleed);

            bleed.OnMoveStep();
            Assert.AreEqual(100f, _character.curHealth, "출혈 상시 면역 상태에서 Bleeding.lua OnMoveStep 피해가 차단되어야 합니다.");

            CombatEventDispatcher.DispatchAfterUseCard(_character.eventBus, new CardInfo(_character, null));
            Assert.AreEqual(100f, _character.curHealth, "출혈 상시 면역 상태에서 Bleeding.lua OnAfterUseCard 피해가 차단되어야 합니다.");

            // 면역 해제 후에는 정상적으로 출혈 6 피해가 적용되어야 함
            _character.RemoveDamageTypeImmunity("UnitTag_Undead");
            bleed.OnMoveStep();
            Assert.AreEqual(94f, _character.curHealth, "면역 해제 후 Bleeding.lua 출혈 6 피해가 정상 적용되어야 합니다.");
        }
        finally
        {
            _character.effectManager?.ClearAllEffects(true);
            _character.eventBus?.Clear();
            if (luaMgr != null) luaMgr.Dispose();
            if (luaGo != null) UnityEngine.Object.DestroyImmediate(luaGo);
            EditorTestResetUtility.ResetLuaAndModStaticState();
        }
    }

    [Test]
    public void LuaEventBinder_ResolvesEventStructsEventPriorityEnum_AndPreservesTierSeparation()
    {
        GameObject luaGo = null;
        LuaManager luaMgr = null;
        var proxiesA = new List<object>();
        var proxiesB = new List<object>();
        var proxiesC = new List<object>();
        XLua.LuaTable sysTable = null;
        XLua.LuaTable oneShotTable = null;
        XLua.LuaTable numericTable = null;
        try
        {
            EditorTestResetUtility.ResetLuaAndModStaticState();
            luaGo = new GameObject("TestLuaManager_EventPriority");
            luaMgr = luaGo.AddComponent<LuaManager>();
            typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(luaMgr, null);

            object[] tables = luaMgr.luaEnv.DoString(@"
                local log = {}
                local oneShot = {
                    eventPriority = EventStructs.EventPriority.OneShotTrigger,
                    triggered = 0,
                    OnBeforeTakeDamage = function(self, info)
                        self.triggered = self.triggered + 1
                        log[#log + 1] = 'OneShot'
                        return info
                    end
                }
                local numericStatus = {
                    eventPriority = 100,
                    triggered = 0,
                    OnBeforeTakeDamage = function(self, info)
                        self.triggered = self.triggered + 1
                        log[#log + 1] = 'Status'
                        return info
                    end
                }
                local sysImmunity = {
                    eventPriority = EventStructs.EventPriority.SystemImmunity,
                    triggered = 0,
                    shouldCancel = false,
                    OnBeforeTakeDamage = function(self, info)
                        self.triggered = self.triggered + 1
                        log[#log + 1] = 'SystemImmunity'
                        if self.shouldCancel then
                            info.damageFlags = EventStructs.DamageFlag.Cancel
                        end
                        return info
                    end
                }
                return oneShot, numericStatus, sysImmunity, log
            ");

            oneShotTable = (XLua.LuaTable)tables[0];
            numericTable = (XLua.LuaTable)tables[1];
            sysTable = (XLua.LuaTable)tables[2];
            var logTable = (XLua.LuaTable)tables[3];

            // 역순으로 바인딩해도 EventPriority enum(SystemImmunity < StatusEffect < OneShotTrigger) 순서로 실행되어야 함
            LuaEventBinder.BindCharacterEvents(oneShotTable, _character.eventBus, proxiesA, EventPriority.StatusEffect);
            LuaEventBinder.BindCharacterEvents(numericTable, _character.eventBus, proxiesB, EventPriority.PassiveRelic);
            LuaEventBinder.BindCharacterEvents(sysTable, _character.eventBus, proxiesC, EventPriority.OneShotTrigger);

            // 1. HPLoss(NoTargetEvents) 피해: SystemImmunity만 실행되고 Status(100)·OneShotTrigger(300)는 절대 실행되면 안 됨
            _character.TakeDamage(new DamageInfo(null, _character, 10f, DamageFlag.HPLoss));
            Assert.AreEqual(1, sysTable.Get<int>("triggered"), "EventStructs.EventPriority.SystemImmunity는 HPLoss에도 실행되어야 합니다.");
            Assert.AreEqual(0, numericTable.Get<int>("triggered"), "숫자 리터럴 100(StatusEffect)은 HPLoss에서 실행되면 안 됩니다.");
            Assert.AreEqual(0, oneShotTable.Get<int>("triggered"), "EventStructs.EventPriority.OneShotTrigger가 0(SystemImmunity)으로 오분류되어 HPLoss에 실행되면 안 됩니다.");

            // 2. 일반 피해: SystemImmunity -> Status(100) -> OneShotTrigger(300) 순서 확인
            _character.TakeDamage(new DamageInfo(null, _character, 10f, DamageFlag.Normal));
            Assert.AreEqual(2, sysTable.Get<int>("triggered"));
            Assert.AreEqual(1, numericTable.Get<int>("triggered"));
            Assert.AreEqual(1, oneShotTable.Get<int>("triggered"));
            Assert.AreEqual("SystemImmunity", logTable.Get<int, string>(2));
            Assert.AreEqual("Status", logTable.Get<int, string>(3));
            Assert.AreEqual("OneShot", logTable.Get<int, string>(4));

            // 3. SystemImmunity에서 Cancel 시 하위 티어(Status, OneShotTrigger)는 실행되지 않아야 함
            sysTable.Set("shouldCancel", true);
            DamageInfo canceled = _character.TakeDamage(new DamageInfo(null, _character, 20f, DamageFlag.Normal));
            Assert.IsTrue(canceled.HasFlag(DamageFlag.Cancel));
            Assert.AreEqual(3, sysTable.Get<int>("triggered"));
            Assert.AreEqual(1, numericTable.Get<int>("triggered"));
            Assert.AreEqual(1, oneShotTable.Get<int>("triggered"));
            logTable.Dispose();
        }
        finally
        {
            LuaEventBinder.UnbindCharacterEvents(_character.eventBus, proxiesA);
            LuaEventBinder.UnbindCharacterEvents(_character.eventBus, proxiesB);
            LuaEventBinder.UnbindCharacterEvents(_character.eventBus, proxiesC);
            LuaEventBinder.DisposeProxies(proxiesA);
            LuaEventBinder.DisposeProxies(proxiesB);
            LuaEventBinder.DisposeProxies(proxiesC);
            oneShotTable?.Dispose();
            numericTable?.Dispose();
            sysTable?.Dispose();
            _character.eventBus?.Clear();
            if (luaMgr != null) luaMgr.Dispose();
            if (luaGo != null) UnityEngine.Object.DestroyImmediate(luaGo);
            EditorTestResetUtility.ResetLuaAndModStaticState();
        }
    }

    [Test]
    public void TakeDamage_PreCanceledPayload_DoesNotConsumeCasterOneShotBonus()
    {
        GameObject casterGo = new GameObject("PreCancelCaster");
        Character caster = casterGo.AddComponent<Character>();
        try
        {
            caster.InitializeStat(new CharacterStat { maxHealth = 100f, maxStamina = 100f, staminaRegenPerSecond = 10f, moveStaminaCost = 4 });
            caster.nextAttackFlatDamageBonusThisTurn = 12;

            DamageInfo preCanceled = new DamageInfo(caster, _character, 15f, DamageFlag.Cancel);
            DamageInfo result = _character.TakeDamage(preCanceled);

            Assert.IsTrue(result.HasFlag(DamageFlag.Cancel));
            Assert.AreEqual(0f, result.finalDamageAmount);
            Assert.AreEqual(100f, _character.curHealth);
            Assert.AreEqual(12, caster.nextAttackFlatDamageBonusThisTurn, "진입 시 이미 Cancel된 피해는 시전자의 1회성 공격 보너스를 소모하면 안 됩니다.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(casterGo);
        }
    }
}
