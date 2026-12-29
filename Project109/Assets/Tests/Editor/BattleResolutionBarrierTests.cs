using System.Collections.Generic;
using System.Text.RegularExpressions;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

[TestFixture]
public class BattleResolutionBarrierTests
{
    private readonly List<GameObject> _createdObjects = new List<GameObject>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<NPCUnitController> _createdNpcControllers = new List<NPCUnitController>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < _createdBattleManagers.Count; i++)
        {
            _createdBattleManagers[i]?.Dispose();
        }
        _createdBattleManagers.Clear();

        for (int i = 0; i < _createdNpcControllers.Count; i++)
        {
            _createdNpcControllers[i]?.Dispose();
        }
        _createdNpcControllers.Clear();

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        CombatFacing.ClearActiveCastSession();
        CombatResolutionBarrier.ResetAll();
    }

    private Character CreateCharacter(string name, CharacterFaction faction, float maxHp = 100f)
    {
        GameObject go = new GameObject(name);
        _createdObjects.Add(go);
        Character c = go.AddComponent<Character>();
        // EditMode에서는 [ExecuteAlways]가 없는 MonoBehaviour의 Awake()가 자동 호출되지 않으므로 명시 호출한다.
        var awakeMethod = typeof(Character).GetMethod(
            "Awake",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        awakeMethod?.Invoke(c, null);

        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveStaminaCost = 4
        });
        return c;
    }

    private Tile CreateTile(string name, int col, int row)
    {
        GameObject go = new GameObject(name);
        _createdObjects.Add(go);
        Tile tile = go.AddComponent<Tile>();
        tile.SetCoord(col, row);
        return tile;
    }

    private BattleManager CreateBattleManager()
    {
        BattleManager bm = new BattleManager();
        bm.Initialize();
        _createdBattleManagers.Add(bm);
        return bm;
    }

    private NPCUnitController CreateNpcWithCachedCard(Character enemy, string cardId = "test_enemy_strike")
    {
        CardData cardData = new CardData
        {
            cardName = cardId,
            cardType = "Attack",
            stamina = 10,
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            baseValues = new Dictionary<string, float> { { "damage", 10f } }
        };

        NPCUnitData unitData = new NPCUnitData
        {
            unitId = "test_enemy_unit",
            displayName = "TestEnemy",
            minDropGoldAmount = 5,
            maxDropGoldAmount = 5
        };

        NPCUnitController ctrl = new NPCUnitController(enemy, unitData, id => id == cardId ? cardData : null);
        _createdNpcControllers.Add(ctrl);

        // _cardPool에 카드 1장을 캐싱시켜 Dispose 전/후 상태를 검증한다.
        var getOrLoadMethod = typeof(NPCUnitController).GetMethod(
            "GetOrLoadCard",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.IsNotNull(getOrLoadMethod);
        Card cached = getOrLoadMethod.Invoke(ctrl, new object[] { cardId }) as Card;
        Assert.IsNotNull(cached);
        Assert.IsFalse(cached.IsDisposed);
        return ctrl;
    }

    private class DummyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public int TurnStartCount { get; private set; }
        public int TurnEndCount { get; private set; }

        public DummyController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart() => TurnStartCount++;
        public void OnTurnEnd() => TurnEndCount++;
    }

    private class ThornsReactionListener : IOnAfterTakeDamage
    {
        private readonly Character _owner;
        private readonly float _reflectDamage;
        public int TriggerCount { get; private set; }

        public ThornsReactionListener(Character owner, float reflectDamage)
        {
            _owner = owner;
            _reflectDamage = reflectDamage;
        }

        public void OnAfterTakeDamage(DamageInfo info)
        {
            TriggerCount++;
            if (info.caster != null && !info.caster.isDead)
            {
                info.caster.TakeDamage(new DamageInfo(_owner, info.caster, _reflectDamage, DamageFlag.Reflected));
            }
        }
    }

    private class PingPongChainListener : IOnAfterTakeDamage
    {
        private readonly Character _owner;
        private readonly string _tag;
        private readonly List<string> _log;

        public PingPongChainListener(Character owner, string tag, List<string> log)
        {
            _owner = owner;
            _tag = tag;
            _log = log;
        }

        public void OnAfterTakeDamage(DamageInfo info)
        {
            _log.Add(_tag);
            if (info.caster != null && !info.caster.isDead)
            {
                info.caster.TakeDamage(new DamageInfo(_owner, info.caster, 1f, DamageFlag.Normal));
            }
        }
    }

    private class CounterStunListener : IOnAfterTakeDamage
    {
        private readonly Character _owner;

        public CounterStunListener(Character owner)
        {
            _owner = owner;
        }

        public void OnAfterTakeDamage(DamageInfo info)
        {
            if (info.caster != null && !info.caster.isDead)
            {
                EffectData stunData = new EffectData
                {
                    effectName = "Stun",
                    effectType = EffectType.Debuff,
                    maxStack = 1
                };
                Effect stunEffect = new Effect(stunData, null);
                info.caster.effectManager.AddEffect(_owner, stunEffect, 1, 2f);
            }
        }
    }

    private class DeathExplosionListener : IOnDeath
    {
        private readonly Character _owner;
        private readonly Character _target;
        private readonly float _damage;

        public DeathExplosionListener(Character owner, Character target, float damage)
        {
            _owner = owner;
            _target = target;
            _damage = damage;
        }

        public void OnDeath(DamageInfo info)
        {
            if (_target != null && !_target.isDead)
            {
                _target.TakeDamage(new DamageInfo(_owner, _target, _damage, DamageFlag.Normal));
            }
        }
    }

    [Test]
    public void ResolutionBarrier_DefersDeathAndNpcCardPoolDispose_UntilOuterScopeEnds()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy1 = CreateCharacter("Enemy1", CharacterFaction.Enemy, 20f);
        Character enemy2 = CreateCharacter("Enemy2", CharacterFaction.Enemy, 50f);
        Tile enemy1Tile = CreateTile("Enemy1Tile", 1, 0);
        enemy1.characterMove.SetCurrentTile(enemy1Tile);

        DummyController playerCtrl = new DummyController(player);
        NPCUnitController enemy1Ctrl = CreateNpcWithCachedCard(enemy1);
        NPCUnitController enemy2Ctrl = CreateNpcWithCachedCard(enemy2);

        BattleManager bm = CreateBattleManager();
        bm.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemy1Ctrl, enemy2Ctrl });
        bm.StartCombat();

        bm.BeginResolutionScope();
        bm.BeginResolutionScope(); // 중첩 배리어 (Depth = 2)

        enemy1.TakeDamage(player, 30f, DamageFlag.Normal);

        // 배리어 내부에서는 isDead 마킹 및 타일 점유 해제까지만 선반영되고,
        // 적 비활성화 및 NPCUnitController(_cardPool) Dispose는 지연되어야 한다.
        Assert.IsTrue(enemy1.isDead);
        Assert.AreEqual(CharacterState.Die, enemy1.currentState);
        Assert.IsNull(enemy1Tile.occupyingCharacter);
        Assert.IsTrue(enemy1.gameObject.activeSelf);
        Assert.IsFalse(enemy1Ctrl.IsDisposed);
        Assert.AreEqual(1, enemy1Ctrl.CachedCardPoolCount);
        Assert.AreEqual(2, bm.EnemyTeam.Count);

        // 내부 중첩 스코프 1회 종료: 아직 최외곽이 아니므로 확정되지 않음
        bm.EndResolutionScope();
        Assert.AreEqual(1, bm.ResolutionScopeDepth);
        Assert.IsTrue(enemy1.gameObject.activeSelf);
        Assert.IsFalse(enemy1Ctrl.IsDisposed);

        // 최외곽 배리어 종료: 지연 사망 적 정리 + _cardPool Dispose 확정
        bm.EndResolutionScope();
        Assert.AreEqual(0, bm.ResolutionScopeDepth);
        Assert.IsFalse(enemy1.gameObject.activeSelf);
        Assert.IsTrue(enemy1Ctrl.IsDisposed);
        Assert.AreEqual(0, enemy1Ctrl.CachedCardPoolCount);
        Assert.AreEqual(1, bm.EnemyTeam.Count);
        Assert.AreEqual(BattleState.Combat, bm.battleState);
        Assert.AreEqual(5, bm.accumulativeGoldReward);
        Assert.IsFalse(enemy2Ctrl.IsDisposed);
    }

    [Test]
    public void ResolutionBarrier_SimultaneousMutualKill_PrioritizesDefeatOverVictory()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 10f);
        Character lastEnemy = CreateCharacter("LastEnemy", CharacterFaction.Enemy, 10f);

        // 마지막 적에게 치명타 가시 반사(15) 등록: 적이 먼저 사망한 직후 반사로 플레이어도 동시 사망
        lastEnemy.eventBus.Add<IOnAfterTakeDamage>(new ThornsReactionListener(lastEnemy, 15f));

        DummyController playerCtrl = new DummyController(player);
        NPCUnitController enemyCtrl = CreateNpcWithCachedCard(lastEnemy);

        BattleManager bm = CreateBattleManager();
        int wonCount = 0;
        int lostCount = 0;
        BattleResultType? lastResult = null;
        bm.OnBattleWon += () => wonCount++;
        bm.OnBattleLost += () => lostCount++;
        bm.OnBattleEnded += r => lastResult = r;

        bm.InitBattle(
            new List<ICharacterController> { playerCtrl },
            new List<ICharacterController> { enemyCtrl });
        bm.StartCombat();

        bm.BeginResolutionScope();
        lastEnemy.TakeDamage(player, 20f, DamageFlag.Normal);

        // 배리어 내부에서는 양측 모두 isDead지만 아직 승패 확정/Dispose 전
        Assert.IsTrue(lastEnemy.isDead);
        Assert.IsTrue(player.isDead);
        Assert.AreEqual(BattleState.Combat, bm.battleState);
        Assert.AreEqual(0, wonCount);
        Assert.AreEqual(0, lostCount);
        Assert.IsFalse(enemyCtrl.IsDisposed);

        bm.EndResolutionScope();

        // 배리어 종료 시: 플레이어 본체 사망 = 패배 최우선 확정 + 일괄 Dispose
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);
        Assert.AreEqual(0, wonCount);
        Assert.AreEqual(1, lostCount);
        Assert.AreEqual(BattleResultType.Defeat, lastResult);
        Assert.IsTrue(enemyCtrl.IsDisposed);
    }

    [Test]
    public void ResolutionBarrier_PlayerMainDiesWithSurvivingAlly_StillPrioritizesDefeat()
    {
        Character playerMain = CreateCharacter("PlayerMain", CharacterFaction.Player, 10f);
        Character allySummon = CreateCharacter("AllySummon", CharacterFaction.Ally, 100f);
        Character lastEnemy = CreateCharacter("LastEnemy", CharacterFaction.Enemy, 10f);

        BattleManager bm = CreateBattleManager();
        int wonCount = 0;
        int lostCount = 0;
        bm.OnBattleWon += () => wonCount++;
        bm.OnBattleLost += () => lostCount++;

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(playerMain), new DummyController(allySummon) },
            new List<ICharacterController> { new DummyController(lastEnemy) });
        bm.StartCombat();

        bm.BeginResolutionScope();
        lastEnemy.TakeDamage(playerMain, 20f, DamageFlag.Normal);
        playerMain.TakeDamage(lastEnemy, 20f, DamageFlag.Reflected);
        bm.EndResolutionScope();

        Assert.IsFalse(allySummon.isDead);
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);
        Assert.AreEqual(0, wonCount);
        Assert.AreEqual(1, lostCount);
    }

    [Test]
    public void ResolutionBarrier_BattleManagerUpdateTick_SimultaneousDoTDeath_PrioritizesDefeat()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 5f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 5f);

        // 1초 주기로 HPLoss 피해를 주는 EffectData 대신, Update 1틱 동안 양쪽에 치사 피해를 가하는
        // EffectManager.Tick 동작과 동일한 1프레임 배리어 정산을 검증한다.
        BattleManager bm = CreateBattleManager();
        int wonCount = 0;
        int lostCount = 0;
        bm.OnBattleWon += () => wonCount++;
        bm.OnBattleLost += () => lostCount++;

        bm.InitBattle(
            new List<ICharacterController> { new DummyController(player) },
            new List<ICharacterController> { new DummyController(enemy) });
        bm.StartCombat();

        // Update(dt) 진입 전 양쪽 스태미나가 거의 가득 찬 상태에서 1프레임 틱과 동시에 치사 피해 발생
        player.curStamina = 99f;
        enemy.curStamina = 99f;

        // 플레이어가 스태미나 변경 이벤트에서 양측 동시 DoT 사망 상황을 시뮬레이션
        bool triggered = false;
        player.OnCharacterStaminaChanged += _ =>
        {
            if (triggered) return;
            triggered = true;
            Assert.IsTrue(bm.IsInResolutionScope, "BattleManager.Update 1프레임 틱은 정산 배리어 내부여야 합니다.");
            enemy.TakeDamage(player, 10f, DamageFlag.HPLoss);
            player.TakeDamage(enemy, 10f, DamageFlag.HPLoss);
        };

        bm.Update(0.5f);

        Assert.IsTrue(triggered);
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);
        Assert.AreEqual(0, wonCount);
        Assert.AreEqual(1, lostCount);
        Assert.IsNull(bm.currentTurnController);
    }

    [Test]
    public void TakeDamage_CasterDiesMidMultiHit_BlocksRemainingHits()
    {
        Character caster = CreateCharacter("Caster", CharacterFaction.Player, 10f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f);

        // 1타 피격 시 가시 반사(15)로 시전자를 즉시 사망시킴
        enemy.eventBus.Add<IOnAfterTakeDamage>(new ThornsReactionListener(enemy, 15f));

        // 3타 다단히트 시뮬레이션
        enemy.TakeDamage(caster, 10f, DamageFlag.Normal); // 1타 -> 반사로 caster 사망
        enemy.TakeDamage(caster, 10f, DamageFlag.Normal); // 2타 -> 자동 차단
        enemy.TakeDamage(caster, 10f, DamageFlag.Normal); // 3타 -> 자동 차단

        Assert.IsTrue(caster.isDead);
        Assert.AreEqual(90f, enemy.curHealth, "시전자 사망 이후 2~3타는 자동 차단되어야 합니다.");
    }

    [Test]
    public void TakeDamage_CasterStunnedMidMultiHit_BlocksRemainingHitsAndDash()
    {
        Character caster = CreateCharacter("Caster", CharacterFaction.Player, 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f);
        Tile destTile = CreateTile("DestTile", 2, 0);

        // 1타 피격 시 반격 기절(Stun) 부여
        enemy.eventBus.Add<IOnAfterTakeDamage>(new CounterStunListener(enemy));

        enemy.TakeDamage(caster, 10f, DamageFlag.Normal); // 1타 -> caster 기절
        Assert.IsTrue(caster.IsIncapacitated());

        enemy.TakeDamage(caster, 10f, DamageFlag.Normal); // 2타 -> 자동 차단
        int dashedTiles = caster.DashToTile(destTile);     // 후속 돌진 -> 자동 차단

        Assert.AreEqual(90f, enemy.curHealth, "시전자 기절 이후 후속 타격은 자동 차단되어야 합니다.");
        Assert.AreEqual(0, dashedTiles, "시전자 기절 이후 후속 돌진 이동은 차단되어야 합니다.");
    }

    [Test]
    public void TakeDamage_ReflectedFlag_PreventsReReflection()
    {
        Character unitA = CreateCharacter("UnitA", CharacterFaction.Player, 100f);
        Character unitB = CreateCharacter("UnitB", CharacterFaction.Enemy, 100f);

        ThornsReactionListener thornsA = new ThornsReactionListener(unitA, 7f);
        ThornsReactionListener thornsB = new ThornsReactionListener(unitB, 5f);
        unitA.eventBus.Add<IOnAfterTakeDamage>(thornsA);
        unitB.eventBus.Add<IOnAfterTakeDamage>(thornsB);

        unitB.TakeDamage(unitA, 10f, DamageFlag.Normal);

        Assert.AreEqual(90f, unitB.curHealth);
        Assert.AreEqual(95f, unitA.curHealth);
        Assert.AreEqual(1, thornsB.TriggerCount, "일반 공격에는 반사가 1회 발동해야 합니다.");
        Assert.AreEqual(0, thornsA.TriggerCount, "Reflected 반사 피해에는 재반사가 발동하면 안 됩니다.");
    }

    [Test]
    public void TakeDamage_InfiniteChainReaction_ExecutesInFifoOrderAndStopsAt64Cap()
    {
        Character unitA = CreateCharacter("UnitA", CharacterFaction.Player, 1000f);
        Character unitB = CreateCharacter("UnitB", CharacterFaction.Enemy, 1000f);

        List<string> executionLog = new List<string>();
        unitA.eventBus.Add<IOnAfterTakeDamage>(new PingPongChainListener(unitA, "A", executionLog));
        unitB.eventBus.Add<IOnAfterTakeDamage>(new PingPongChainListener(unitB, "B", executionLog));

        LogAssert.Expect(LogType.Error, new Regex("최대 상한\\(64회\\)을 초과"));

        unitB.TakeDamage(unitA, 1f, DamageFlag.Normal);

        // 초기 타격 1회(B) + 연쇄 반응 64회(A, B, A, B, ...) = 총 65회 피격
        Assert.AreEqual(1 + CombatResolutionBarrier.MaxReactionsPerBarrier, executionLog.Count);
        Assert.AreEqual("B", executionLog[0]);
        Assert.AreEqual("A", executionLog[1]);
        Assert.AreEqual("B", executionLog[2]);
        Assert.AreEqual("A", executionLog[3]);
        Assert.AreEqual(1000f - 32f, unitA.curHealth);
        Assert.AreEqual(1000f - 33f, unitB.curHealth);
    }

    [Test]
    public void ResolutionBarrier_OnDeathExplosion_StillDamagesTargetFromDeadCaster()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character bomber = CreateCharacter("Bomber", CharacterFaction.Enemy, 10f);

        bomber.eventBus.Add<IOnDeath>(new DeathExplosionListener(bomber, player, 15f));

        bomber.TakeDamage(player, 20f, DamageFlag.Normal);

        Assert.IsTrue(bomber.isDead);
        Assert.AreEqual(85f, player.curHealth, "사망한 적의 OnDeath 자폭 반응 피해는 정상 적용되어야 합니다.");
    }

    [Test]
    public void ResolutionBarrier_PostResolutionHook_RunsOnContinue_SkippedOnBattleEnd()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character boss = CreateCharacter("Boss", CharacterFaction.Enemy, 100f);
        Character minion = CreateCharacter("Minion", CharacterFaction.Enemy, 10f);

        BattleManager bm = CreateBattleManager();
        bm.InitBattle(
            new List<ICharacterController> { new DummyController(player) },
            new List<ICharacterController> { new DummyController(boss), new DummyController(minion) });
        bm.StartCombat();

        int hookCount = 0;

        // 1. 전투 속행 시: 후속 훅(보스 페이즈 전환 등) 실행
        bm.BeginResolutionScope();
        minion.TakeDamage(player, 20f, DamageFlag.Normal);
        bm.EnqueuePostResolutionHook(() => hookCount++);
        bm.EndResolutionScope();

        Assert.AreEqual(1, hookCount);
        Assert.AreEqual(BattleState.Combat, bm.battleState);

        // 2. 전투 종료(승리) 시: 후속 훅 생략
        bm.BeginResolutionScope();
        boss.TakeDamage(player, 150f, DamageFlag.Normal);
        bm.EnqueuePostResolutionHook(() => hookCount++);
        bm.EndResolutionScope();

        Assert.AreEqual(1, hookCount, "전투 종료 시에는 보스 페이즈 전환 등 후속 훅이 생략되어야 합니다.");
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);
    }

    private class MutualShieldListener : IOnAfterTakeShield
    {
        private readonly Character _self;
        private readonly Character _other;
        public int CallCount { get; private set; }

        public MutualShieldListener(Character self, Character other)
        {
            _self = self;
            _other = other;
        }

        public void OnAfterTakeShield(ShieldInfo info)
        {
            CallCount++;
            if (_other != null && !_other.isDead)
            {
                _other.TakeShield(_self, 1f);
            }
        }
    }

    private class StaminaDrainBeforeUseCardListener : IOnBeforeUseCard
    {
        private readonly float _drainTo;
        private readonly bool _grantFreeToPlay;

        public StaminaDrainBeforeUseCardListener(float drainTo, bool grantFreeToPlay)
        {
            _drainTo = drainTo;
            _grantFreeToPlay = grantFreeToPlay;
        }

        public void OnBeforeUseCard(CardInfo info)
        {
            if (info.caster != null)
            {
                info.caster.curStamina = _drainTo;
            }
            if (_grantFreeToPlay)
            {
                info.cardFlags |= CardFlag.FreeToPlay;
            }
        }
    }

    [Test]
    public void TakeShield_MutualInfiniteTrigger_StopsAt64CapWithoutStackOverflow()
    {
        Character unitA = CreateCharacter("ShieldA", CharacterFaction.Player, 100f);
        Character unitB = CreateCharacter("ShieldB", CharacterFaction.Enemy, 100f);

        MutualShieldListener listenerA = new MutualShieldListener(unitA, unitB);
        MutualShieldListener listenerB = new MutualShieldListener(unitB, unitA);
        unitA.eventBus.Add<IOnAfterTakeShield>(listenerA);
        unitB.eventBus.Add<IOnAfterTakeShield>(listenerB);

        LogAssert.Expect(LogType.Error, new Regex("비-피해 전투 파이프라인\\(TakeShield\\) 재귀 최대 상한\\(64회\\)을 초과"));

        unitA.TakeShield(unitA, 1f);

        Assert.AreEqual(CombatResolutionBarrier.MaxNonDamageRecursionDepth, listenerA.CallCount + listenerB.CallCount);
        Assert.AreEqual(0, CombatResolutionBarrier.NonDamageRecursionDepth);
    }

    [Test]
    public void CardPlayAction_BeforeUseCardDrainsStamina_AbortsAndRestoresFacing_UnlessFreeToPlay()
    {
        GameObject gsmGo = new GameObject("GSM_CardPlay157");
        _createdObjects.Add(gsmGo);
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        var prevGsm = GameSceneManager.instance;
        typeof(GameSceneManager).GetProperty("instance").SetValue(null, gsm);

        GameObject runGo = new GameObject("Run_CardPlay157");
        _createdObjects.Add(runGo);
        RunManager runManager = runGo.AddComponent<RunManager>();
        var prevRun = RunManager.instance;
        typeof(RunManager).GetProperty("instance").SetValue(null, runManager);

        BattleManager bm = CreateBattleManager();
        typeof(RunManager).GetProperty("battleManager").SetValue(runManager, bm);

        Player player = null;
        try
        {
            Character playerChar = CreateCharacter("Player157", CharacterFaction.Player, 100f);
            Character enemyChar = CreateCharacter("Enemy157", CharacterFaction.Enemy, 100f);
            playerChar.curStamina = 50f;
            playerChar.characterMove.SetFacingDirection(LookDirection.West, true);

            player = new Player(playerChar);
            player.InitBattleDeck();
            gsm.player = player;

            bm.InitBattle(
                new List<ICharacterController> { new DummyController(playerChar) },
                new List<ICharacterController> { new DummyController(enemyChar) });
            bm.StartCombat();

            CardData data = new CardData { cardName = "test_cost_card", stamina = 30, cardType = "Skill", targetType = "Self" };
            Card card = new Card(data, playerChar, null, -900);
            player.battleDeck.hand.Add(card);

            // 1. BeforeUseCard에서 스태미나를 10으로 깎아 CanPlay 실패 유도 -> 중단 + 손패 유지 + 시선 원복
            playerChar.eventBus.Add<IOnBeforeUseCard>(new StaminaDrainBeforeUseCardListener(10f, grantFreeToPlay: false));
            CardPlayAction abortedAction = new CardPlayAction(
                playerChar,
                card,
                new List<Character>(),
                Vector2Int.zero,
                restoreFacingOnCancel: LookDirection.East);

            var routine1 = abortedAction.ExecuteRoutine();
            while (routine1.MoveNext()) { }

            Assert.AreEqual(10f, playerChar.curStamina, "CanPlay 재검증 실패 시 코스트가 추가로 차감되면 안 됩니다.");
            Assert.IsTrue(player.battleDeck.hand.Contains(card), "취소된 카드는 손패에 남아야 합니다.");
            Assert.AreEqual(0, player.battleDeck.resolvingZone.Count);
            Assert.AreEqual(LookDirection.East, playerChar.characterMove.facingDirection, "시전 취소 시 선회전된 시선이 원복되어야 합니다.");

            // 2. FreeToPlay 플래그가 부여된 경우 스태미나 부족이어도 정상 시전 및 버림패 이동
            playerChar.eventBus.Clear();
            playerChar.curStamina = 50f;
            playerChar.eventBus.Add<IOnBeforeUseCard>(new StaminaDrainBeforeUseCardListener(10f, grantFreeToPlay: true));

            CardPlayAction freeAction = new CardPlayAction(
                playerChar,
                card,
                new List<Character>(),
                Vector2Int.zero,
                restoreFacingOnCancel: LookDirection.SouthEast);

            var routine2 = freeAction.ExecuteRoutine();
            while (routine2.MoveNext()) { }

            Assert.AreEqual(10f, playerChar.curStamina, "FreeToPlay 시전 시 코스트가 소모되지 않아야 합니다.");
            Assert.IsFalse(player.battleDeck.hand.Contains(card));
            Assert.AreEqual(0, player.battleDeck.resolvingZone.Count);
            Assert.AreEqual(1, player.battleDeck.discardPile.Count);
        }
        finally
        {
            player?.Dispose();
            typeof(RunManager).GetProperty("instance").SetValue(null, prevRun);
            typeof(GameSceneManager).GetProperty("instance").SetValue(null, prevGsm);
        }
    }
}
