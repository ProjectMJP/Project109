using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [121-2] 공용 경량 전투 VFX 프리셋 15종, 풀링 재사용, 투사체/광역 파동 동기화,
/// CardData YAML 스키마 파싱/폴백, 피격·이동·사망 이벤트 분기를 검증하는 EditMode 테스트입니다.
/// </summary>
[TestFixture]
public class CombatVFXPipelineTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private float _savedTimeScale;
    private float _savedBattleSpeed;

    [SetUp]
    public void SetUp()
    {
        _savedTimeScale = Time.timeScale;
        _savedBattleSpeed = BattleManager.GlobalBattleSpeed;
        Time.timeScale = 1f;
        BattleManager.SetGlobalBattleSpeed(1f);
        ResetStaticManagers();
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            CombatVFXServiceLocator.ClearAllActive();
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();
        }
        finally
        {
            ResetStaticManagers();
            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            BattleManager.SetGlobalBattleSpeed(_savedBattleSpeed > 0f ? _savedBattleSpeed : 1f);
        }
    }

    private CombatVFXManager CreateManager()
    {
        GameObject go = new GameObject("Test_CombatVFXManager");
        _createdObjects.Add(go);
        CombatVFXManager manager = go.AddComponent<CombatVFXManager>();
        InvokeNonPublic(manager, "Awake");
        return manager;
    }

    private static void InvokeNonPublic(object target, string methodName)
    {
        MethodInfo mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        mi?.Invoke(target, null);
    }

    private static void ResetStaticManagers()
    {
        CombatVFXServiceLocator.Register(null);
        MethodInfo resetVfx = typeof(CombatVFXManager).GetMethod("ResetStaticState", BindingFlags.Static | BindingFlags.NonPublic);
        resetVfx?.Invoke(null, null);

        FieldInfo camInstance = typeof(CameraController).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
        camInstance?.SetValue(null, null);
    }

    [Test]
    public void All15Presets_ParsePlayAndReuseFromPool()
    {
        CombatVFXManager manager = CreateManager();
        Assert.AreSame(manager, CombatVFXServiceLocator.Current);

        int presetCount = 0;
        foreach (CombatVFXPreset preset in Enum.GetValues(typeof(CombatVFXPreset)))
        {
            if (preset == CombatVFXPreset.None) continue;
            presetCount++;

            Assert.IsTrue(CombatVFXPresetUtility.TryParsePreset(preset.ToString().ToLowerInvariant(), out CombatVFXPreset parsed));
            Assert.AreEqual(preset, parsed);

            Color defaultColor = CombatVFXPresetUtility.GetDefaultColor(preset);
            Assert.Greater(defaultColor.a, 0f, $"{preset} 기본 색상의 알파가 0보다 커야 합니다.");

            CombatVFXRequest req = CombatVFXRequest.Create(preset, Vector3.zero);
            Assert.IsTrue(manager.Play(in req), $"{preset} 재생이 성공해야 합니다.");
        }

        Assert.AreEqual(15, presetCount, "공용 VFX 프리셋은 정확히 15종이어야 합니다.");
        Assert.AreEqual(15, manager.ActiveCount);

        // 충분히 경과시켜 모두 풀에 반환
        manager.StepSimulation(2.0f, 2.0f);
        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(15, manager.PooledCount);

        int childCountBeforeReuse = manager.transform.childCount;

        // 동일 15종 재재생 시 새 GameObject 생성 없이 풀에서 재사용
        foreach (CombatVFXPreset preset in Enum.GetValues(typeof(CombatVFXPreset)))
        {
            if (preset == CombatVFXPreset.None) continue;
            CombatVFXRequest req = CombatVFXRequest.Create(preset, Vector3.one);
            Assert.IsTrue(manager.Play(in req));
        }

        Assert.AreEqual(0, manager.PooledCount, "모든 프리셋이 풀에서 대여되어야 합니다.");
        Assert.AreEqual(15, manager.ActiveCount);
        Assert.AreEqual(childCountBeforeReuse, manager.transform.childCount, "재사용 시 추가 GameObject가 생성되면 안 됩니다.");
    }

    [Test]
    public void CardData_VfxPresetAndColor_ParsingAndFallbackRules()
    {
        // 명시적 프리셋 및 색상 파싱
        CardData explicitCard = new CardData
        {
            cardName = "TestExplicit",
            cardType = "Attack",
            vfxPreset = "thrust",
            vfxColor = "#F59E0B"
        };
        Assert.IsTrue(explicitCard.HasExplicitVfxPreset);
        Assert.IsTrue(explicitCard.hasValidVfxPreset);
        Assert.AreEqual(CombatVFXPreset.Thrust, explicitCard.parsedVfxPreset);
        Assert.IsTrue(explicitCard.hasParsedVfxColor);
        Assert.AreEqual(CombatVFXPreset.Thrust, explicitCard.ResolveEffectiveVfxPreset());

        // 명시적 None opt-out
        CardData optOutCard = new CardData { cardType = "Attack", vfxPreset = "None" };
        Assert.AreEqual(CombatVFXPreset.None, optOutCard.ResolveEffectiveVfxPreset());

        // 잘못된 문자열은 안전 폴백
        CardData invalidCard = new CardData { cardType = "Attack", targetType = "SingleEnemy", targetMaxDistance = 1, vfxPreset = "UnknownFx", vfxColor = "not-a-color" };
        Assert.IsFalse(invalidCard.hasValidVfxPreset);
        Assert.IsFalse(invalidCard.hasParsedVfxColor);
        Assert.AreEqual(CombatVFXPreset.Slash, invalidCard.ResolveEffectiveVfxPreset());

        // 카드 타입·거리·범위 기반 자동 폴백
        Assert.AreEqual(CombatVFXPreset.Slash, new CardData { cardType = "Attack", targetType = "Directional", targetMaxDistance = 1 }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.Thrust, new CardData { cardType = "Attack", targetType = "Directional", targetMaxDistance = 2 }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.Projectile, new CardData { cardType = "Attack", targetType = "SingleEnemy", targetMaxDistance = 3 }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.AoEWave, new CardData { cardType = "Attack", targetType = "AreaGround", targetMaxDistance = 3 }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.Heal, new CardData { cardType = "Skill", targetType = "Self", baseValues = new Dictionary<string, float> { { "heal", 5 } } }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.ShieldGain, new CardData { cardType = "Skill", targetType = "Self", baseValues = new Dictionary<string, float> { { "shield", 8 } } }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.BuffAura, new CardData { cardType = "Power", targetType = "Self" }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.DebuffMark, new CardData { cardType = "Skill", targetType = "SingleEnemy", targetMaxDistance = 2 }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.None, new CardData { cardType = "Curse", targetType = "Self" }.ResolveEffectiveVfxPreset());
        Assert.AreEqual(CombatVFXPreset.None, new CardData { cardType = "Status", targetType = "Self" }.ResolveEffectiveVfxPreset());
    }

    [Test]
    public void PlayAoEWave_StaggersSpawnsByHexDistance()
    {
        CombatVFXManager manager = CreateManager();
        var positions = new List<Vector3> { Vector3.zero, Vector3.right, Vector3.right * 2f };
        var distances = new List<int> { 0, 1, 2 };

        manager.PlayAoEWave(Vector3.zero, positions, distances, delayPerDistance: 0.04f);

        Assert.AreEqual(1, manager.ActiveCount, "거리 0 타일은 즉시 발동되어야 합니다.");
        Assert.AreEqual(2, manager.PendingSpawnCount, "거리 1·2 타일은 지연 대기열에 있어야 합니다.");

        manager.StepSimulation(0.045f, 0.045f);
        Assert.AreEqual(2, manager.ActiveCount, "0.04s 경과 후 거리 1 타일이 발동되어야 합니다.");
        Assert.AreEqual(1, manager.PendingSpawnCount);

        manager.StepSimulation(0.045f, 0.045f);
        Assert.AreEqual(3, manager.ActiveCount, "0.08s 경과 후 거리 2 타일이 발동되어야 합니다.");
        Assert.AreEqual(0, manager.PendingSpawnCount);
    }

    [Test]
    public void PlayProjectile_AndAsyncAction_SynchronizeArrivalAndCancel()
    {
        CombatVFXManager manager = CreateManager();
        bool arrived = false;
        float duration = manager.PlayProjectile(Vector3.zero, new Vector3(0f, 0f, 7f), speed: 14f, onArrive: () => arrived = true);

        Assert.AreEqual(0.5f, duration, 0.02f);
        Assert.IsFalse(arrived);

        manager.StepSimulation(0.25f, 0.25f);
        Assert.IsFalse(arrived, "비행 도중에는 도착 콜백이 호출되면 안 됩니다.");

        manager.StepSimulation(0.30f, 0.30f);
        Assert.IsTrue(arrived, "비행 완료 시점에 도착 콜백이 호출되어야 합니다.");
        Assert.AreEqual(0, manager.ActiveCount);

        // UniTask 비동기 취소 검증
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            bool actionArrived = false;
            var action = new ProjectileSyncBattleAction(null, Vector3.zero, new Vector3(0f, 0f, 10f), () => actionArrived = true, speed: 10f);
            UniTask task = action.ExecuteAsync(cts.Token);
            Assert.AreEqual(UniTaskStatus.Pending, task.Status);

            cts.Cancel();
            Assert.IsTrue(cts.IsCancellationRequested);
            Assert.IsFalse(actionArrived);
        }
    }

    [Test]
    public void PlayProjectileAsync_ClearAllActiveDuringFlight_CancelsImmediatelyWithoutArrivalOrHang()
    {
        CombatVFXManager manager = CreateManager();

        // 1. CancellationToken.None 대기 중 ClearAllActive() 호출 시 영구 Pending 고착 없이 즉시 Canceled 종료
        UniTask projectileTask = manager.PlayProjectileAsync(Vector3.zero, new Vector3(0f, 0f, 10f), speed: 10f);
        Assert.AreEqual(UniTaskStatus.Pending, projectileTask.Status);
        Assert.AreEqual(1, manager.ActiveCount);

        manager.ClearAllActive();

        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPreset.Projectile));
        Assert.AreEqual(UniTaskStatus.Canceled, projectileTask.Status, "ClearAllActive 강제 회수 시 PlayProjectileAsync 대기자가 즉시 종료되어야 합니다.");
        Assert.Throws<OperationCanceledException>(() => projectileTask.GetAwaiter().GetResult());

        // 2. ProjectileSyncBattleAction 비행 중 ClearAllActive() 시 도착 콜백 미발동 및 즉시 취소 확인
        bool actionArrived = false;
        var action = new ProjectileSyncBattleAction(null, Vector3.zero, new Vector3(0f, 0f, 10f), () => actionArrived = true, speed: 10f);
        UniTask actionTask = action.ExecuteAsync(CancellationToken.None);
        Assert.AreEqual(UniTaskStatus.Pending, actionTask.Status);

        manager.ClearAllActive();

        Assert.AreEqual(UniTaskStatus.Canceled, actionTask.Status);
        Assert.IsFalse(actionArrived, "ClearAllActive로 강제 회수된 투사체는 도착 콜백을 실행하면 안 됩니다.");
        Assert.Throws<OperationCanceledException>(() => actionTask.GetAwaiter().GetResult());

        // 강제 회수 후 시뮬레이션을 추가 진행해도 예외나 중복 완료가 발생하지 않아야 함
        Assert.DoesNotThrow(() => manager.StepSimulation(2.0f, 2.0f));
        Assert.AreEqual(0, manager.ActiveCount);
    }

    [Test]
    public void PlayProjectileAsync_CancellationTokenCancel_DisposesRegistrationAndCompletesCleanly()
    {
        CombatVFXManager manager = CreateManager();

        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            UniTask task = manager.PlayProjectileAsync(Vector3.zero, new Vector3(0f, 0f, 10f), speed: 10f, cancellationToken: cts.Token);
            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, manager.ActiveCount);

            cts.Cancel();

            Assert.AreEqual(UniTaskStatus.Canceled, task.Status);
            Assert.Throws<OperationCanceledException>(() => task.GetAwaiter().GetResult());

            // 이미 취소된 투사체가 비행 시간을 다 채워 풀에 반환되어도 콜백·TCS 이중 호출 없이 안전해야 함
            Assert.DoesNotThrow(() => manager.StepSimulation(2.0f, 2.0f));
            Assert.AreEqual(0, manager.ActiveCount);
            Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPreset.Projectile));

            // 이미 취소된 토큰으로 재호출 시 투사체 인스턴스를 스폰하지 않고 즉시 취소 태스크를 반환해야 함
            UniTask alreadyCanceled = manager.PlayProjectileAsync(Vector3.zero, new Vector3(0f, 0f, 10f), speed: 10f, cancellationToken: cts.Token);
            Assert.AreEqual(UniTaskStatus.Canceled, alreadyCanceled.Status);
            Assert.AreEqual(0, manager.ActiveCount);
        }
    }

    [Test]
    public void DuplicateSuppressionWindow_PreventsSamePresetDoubleSpawnAtSameSpot()
    {
        CombatVFXManager manager = CreateManager();
        CombatVFXRequest first = CombatVFXRequest.Create(CombatVFXPreset.ShieldGain, Vector3.zero);
        Assert.IsTrue(manager.Play(in first));

        CombatVFXRequest dup = CombatVFXRequest.Create(CombatVFXPreset.ShieldGain, new Vector3(0.1f, 0f, 0f), suppressDuplicateWindow: 0.08f);
        Assert.IsFalse(manager.Play(in dup), "억제 윈도우 내 동일 위치·동일 프리셋 자동 이벤트는 생략되어야 합니다.");

        CombatVFXRequest differentPreset = CombatVFXRequest.Create(CombatVFXPreset.Heal, Vector3.zero, suppressDuplicateWindow: 0.08f);
        Assert.IsTrue(manager.Play(in differentPreset), "다른 프리셋은 억제되지 않아야 합니다.");

        manager.StepSimulation(0.10f, 0.10f);
        CombatVFXRequest afterWindow = CombatVFXRequest.Create(CombatVFXPreset.ShieldGain, Vector3.zero, suppressDuplicateWindow: 0.08f);
        Assert.IsTrue(manager.Play(in afterWindow), "억제 윈도우 만료 후에는 정상 재생되어야 합니다.");
    }

    [Test]
    public void EvaluateHitVfx_ClassifiesShieldStagesAndTacticalFlags()
    {
        // 1. 일반 HP 피격
        DamageInfo hpHit = new DamageInfo(null, null, 10f) { hpDamageAmount = 10f };
        BattleManager.EvaluateHitVfx(in hpHit, out var p1, out var s1, out bool b1, out bool c1);
        Assert.AreEqual(CombatVFXPreset.HitImpact, p1);
        Assert.AreEqual(CombatVFXPreset.None, s1);
        Assert.IsFalse(b1);
        Assert.IsFalse(c1);

        // 2. 실드 완전 방어 (파괴 전)
        DamageInfo blocked = new DamageInfo(null, null, 5f) { shieldDamageAmount = 5f, hpDamageAmount = 0f, isBlocked = true };
        BattleManager.EvaluateHitVfx(in blocked, out var p2, out var s2, out _, out _);
        Assert.AreEqual(CombatVFXPreset.ShieldBlock, p2);
        Assert.AreEqual(CombatVFXPreset.None, s2);

        // 3. 실드 파괴 + 초과 HP 피해
        DamageInfo broken = new DamageInfo(null, null, 12f) { shieldDamageAmount = 5f, hpDamageAmount = 7f, isShieldBroken = true };
        BattleManager.EvaluateHitVfx(in broken, out var p3, out var s3, out _, out _);
        Assert.AreEqual(CombatVFXPreset.ShieldBreak, p3);
        Assert.AreEqual(CombatVFXPreset.HitImpact, s3);

        // 4. 배후 공격 + 충돌 플래그
        DamageInfo tactical = new DamageInfo(null, null, 15f, DamageFlag.Collision) { hpDamageAmount = 15f, isBackstab = true };
        BattleManager.EvaluateHitVfx(in tactical, out _, out _, out bool b4, out bool c4);
        Assert.IsTrue(b4);
        Assert.IsTrue(c4);

        // 5. 프리뷰 피해는 무시
        DamageInfo preview = new DamageInfo(null, null, 10f, DamageFlag.Preview) { hpDamageAmount = 10f, isBackstab = true };
        BattleManager.EvaluateHitVfx(in preview, out var p5, out var s5, out bool b5, out bool c5);
        Assert.AreEqual(CombatVFXPreset.None, p5);
        Assert.AreEqual(CombatVFXPreset.None, s5);
        Assert.IsFalse(b5);
        Assert.IsFalse(c5);
    }

    [Test]
    public void CharacterMove_ResolveMoveDustPreset_DistinguishesStepDashAndTeleport()
    {
        Assert.AreEqual(CombatVFXPreset.StepDust, CharacterMove.ResolveMoveDustPreset(MoveFlag.Normal, 1.0f));
        Assert.AreEqual(CombatVFXPreset.DashDust, CharacterMove.ResolveMoveDustPreset(MoveFlag.Normal, 2.5f));
        Assert.AreEqual(CombatVFXPreset.DashDust, CharacterMove.ResolveMoveDustPreset(MoveFlag.Forced, 1.0f));
        Assert.AreEqual(CombatVFXPreset.None, CharacterMove.ResolveMoveDustPreset(MoveFlag.Teleport, 1.0f));
    }

    [Test]
    public void PlayerDeath_UsesUnscaledTime_AndSlowMotionRestoresSafely()
    {
        CombatVFXManager manager = CreateManager();
        CombatVFXRequest deathReq = CombatVFXRequest.Create(CombatVFXPreset.PlayerDeath, Vector3.zero);
        Assert.IsTrue(manager.Play(in deathReq));

        // scaledDeltaTime이 0이어도 unscaledDeltaTime으로 진행되어 반환됨
        manager.StepSimulation(0f, 1.0f);
        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPreset.PlayerDeath));

        // CameraController 슬로우모션 자동 복원 및 일시정지 가드
        GameObject camGo = new GameObject("Test_CameraController");
        _createdObjects.Add(camGo);
        camGo.AddComponent<Camera>();
        CameraController cam = camGo.AddComponent<CameraController>();

        Time.timeScale = 1f;
        cam.TriggerSlowMotion(0.30f, 0.2f);
        Assert.AreEqual(0.2f, Time.timeScale, 0.001f);

        cam.StepHitStop(0.35f);
        Assert.AreEqual(1f, Time.timeScale, 0.001f, "슬로우모션 종료 후 Time.timeScale이 원복되어야 합니다.");

        // 일시정지(Time.timeScale == 0) 중에는 개입 금지
        Time.timeScale = 0f;
        cam.TriggerSlowMotion(0.30f, 0.2f);
        Assert.AreEqual(0f, Time.timeScale, 0.001f);
    }

    [Test]
    public void RegisterPresetPrefab_ClearsOldPoolAndUsesCustomPrefab()
    {
        CombatVFXManager manager = CreateManager();
        CombatVFXRequest req = CombatVFXRequest.Create(CombatVFXPreset.Slash, Vector3.zero);
        manager.Play(in req);
        manager.StepSimulation(1.0f, 1.0f);
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPreset.Slash));

        GameObject customPrefab = new GameObject("CustomSlashPrefab");
        customPrefab.SetActive(false);
        _createdObjects.Add(customPrefab);

        manager.RegisterPresetPrefab(CombatVFXPreset.Slash, customPrefab);
        Assert.AreEqual(0, manager.GetPooledCount(CombatVFXPreset.Slash), "커스텀 프리팹 등록 시 기존 풀은 비워져야 합니다.");

        Assert.IsTrue(manager.Play(in req));
        Assert.AreEqual(1, manager.ActiveCount);
        Assert.IsTrue(manager.transform.GetChild(0).name.StartsWith("CustomSlashPrefab"));
    }
}
