using System.Collections.Generic;
using System.Reflection;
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
            moveRange = 2,
        });
    }

    [TearDown]
    public void TearDown()
    {
        if (_testGo != null)
        {
            Object.DestroyImmediate(_testGo);
        }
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
    public void ResetMoveStat_RestoresCurMoveRangeToStatMoveRange()
    {
        // Arrange: 초기 moveRange(2)에서 이동으로 소모된 상태 시뮬레이션
        Assert.AreEqual(2, _character.curMoveRange);
        _character.curMoveRange = 0;

        // Act: 턴 시작 시 이동력 리셋
        _character.ResetMoveStat();

        // Assert: 기본 moveRange(2)로 복원
        Assert.AreEqual(2, _character.curMoveRange);
    }
}
