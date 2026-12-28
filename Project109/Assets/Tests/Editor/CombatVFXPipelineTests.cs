using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [121-2]/[177] 공용 경량 전투 VFX 프리셋 15종, 동적 string↔int 레지스트리(CombatVFXPresetRegistry),
/// 풀링 재사용, 투사체/광역 파동 동기화, CardData YAML 스키마 파싱/폴백, 피격·이동·사망 이벤트 분기,
/// 모드 YAML 및 Lua 커스텀 VFX 등록·재생·미등록 키 안전 처리를 검증하는 EditMode 테스트입니다.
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
        CombatVFXPresetRegistry.Reset();

        FieldInfo camInstance = typeof(CameraController).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
        camInstance?.SetValue(null, null);
    }

    [Test]
    public void All15Presets_ParsePlayAndReuseFromPool()
    {
        CombatVFXManager manager = CreateManager();
        Assert.AreSame(manager, CombatVFXServiceLocator.Current);

        int presetCount = 0;
        for (int presetId = CombatVFXPresetRegistry.SlashId; presetId <= CombatVFXPresetRegistry.PlayerDeathId; presetId++)
        {
            presetCount++;
            string presetName = CombatVFXPresetRegistry.GetName(presetId);
            Assert.IsFalse(string.IsNullOrEmpty(presetName));

            Assert.IsTrue(CombatVFXPresetUtility.TryParsePreset(presetName.ToLowerInvariant(), out int parsed));
            Assert.AreEqual(presetId, parsed);

            Color defaultColor = CombatVFXPresetUtility.GetDefaultColor(presetId);
            Assert.Greater(defaultColor.a, 0f, $"{presetName} 기본 색상의 알파가 0보다 커야 합니다.");

            CombatVFXRequest req = CombatVFXRequest.Create(presetId, Vector3.zero);
            Assert.IsTrue(manager.Play(in req), $"{presetName} 재생이 성공해야 합니다.");
        }

        Assert.AreEqual(15, presetCount, "공용 VFX 프리셋은 정확히 15종이어야 합니다.");
        Assert.AreEqual(15, manager.ActiveCount);

        // 충분히 경과시켜 모두 풀에 반환
        manager.StepSimulation(2.0f, 2.0f);
        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(15, manager.PooledCount);

        int childCountBeforeReuse = manager.transform.childCount;

        // 동일 15종 재재생 시 새 GameObject 생성 없이 풀에서 재사용
        for (int presetId = CombatVFXPresetRegistry.SlashId; presetId <= CombatVFXPresetRegistry.PlayerDeathId; presetId++)
        {
            CombatVFXRequest req = CombatVFXRequest.Create(presetId, Vector3.one);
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
        Assert.AreEqual(CombatVFXPresetRegistry.ThrustId, explicitCard.parsedVfxPresetId);
        Assert.IsTrue(explicitCard.hasParsedVfxColor);
        Assert.AreEqual(CombatVFXPresetRegistry.ThrustId, explicitCard.ResolveEffectiveVfxPresetId());

        // 명시적 None opt-out
        CardData optOutCard = new CardData { cardType = "Attack", vfxPreset = "None" };
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, optOutCard.ResolveEffectiveVfxPresetId());

        // 잘못된 문자열은 안전 폴백
        CardData invalidCard = new CardData { cardType = "Attack", targetType = "SingleEnemy", targetMaxDistance = 1, vfxPreset = "UnknownFx", vfxColor = "not-a-color" };
        Assert.IsFalse(invalidCard.hasValidVfxPreset);
        Assert.IsFalse(invalidCard.hasParsedVfxColor);
        Assert.AreEqual(CombatVFXPresetRegistry.SlashId, invalidCard.ResolveEffectiveVfxPresetId());

        // 카드 타입·거리·범위 기반 자동 폴백
        Assert.AreEqual(CombatVFXPresetRegistry.SlashId, new CardData { cardType = "Attack", targetType = "Directional", targetMaxDistance = 1 }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.ThrustId, new CardData { cardType = "Attack", targetType = "Directional", targetMaxDistance = 2 }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.ProjectileId, new CardData { cardType = "Attack", targetType = "SingleEnemy", targetMaxDistance = 3 }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.AoEWaveId, new CardData { cardType = "Attack", targetType = "AreaGround", targetMaxDistance = 3 }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.HealId, new CardData { cardType = "Skill", targetType = "Self", baseValues = new Dictionary<string, float> { { "heal", 5 } } }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.ShieldGainId, new CardData { cardType = "Skill", targetType = "Self", baseValues = new Dictionary<string, float> { { "shield", 8 } } }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.BuffAuraId, new CardData { cardType = "Power", targetType = "Self" }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.DebuffMarkId, new CardData { cardType = "Skill", targetType = "SingleEnemy", targetMaxDistance = 2 }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, new CardData { cardType = "Curse", targetType = "Self" }.ResolveEffectiveVfxPresetId());
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, new CardData { cardType = "Status", targetType = "Self" }.ResolveEffectiveVfxPresetId());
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
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPresetRegistry.ProjectileId));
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
            Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPresetRegistry.ProjectileId));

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
        CombatVFXRequest first = CombatVFXRequest.Create(CombatVFXPresetRegistry.ShieldGainId, Vector3.zero);
        Assert.IsTrue(manager.Play(in first));

        CombatVFXRequest dup = CombatVFXRequest.Create(CombatVFXPresetRegistry.ShieldGainId, new Vector3(0.1f, 0f, 0f), suppressDuplicateWindow: 0.08f);
        Assert.IsFalse(manager.Play(in dup), "억제 윈도우 내 동일 위치·동일 프리셋 자동 이벤트는 생략되어야 합니다.");

        CombatVFXRequest differentPreset = CombatVFXRequest.Create(CombatVFXPresetRegistry.HealId, Vector3.zero, suppressDuplicateWindow: 0.08f);
        Assert.IsTrue(manager.Play(in differentPreset), "다른 프리셋은 억제되지 않아야 합니다.");

        manager.StepSimulation(0.10f, 0.10f);
        CombatVFXRequest afterWindow = CombatVFXRequest.Create(CombatVFXPresetRegistry.ShieldGainId, Vector3.zero, suppressDuplicateWindow: 0.08f);
        Assert.IsTrue(manager.Play(in afterWindow), "억제 윈도우 만료 후에는 정상 재생되어야 합니다.");
    }

    [Test]
    public void EvaluateHitVfx_ClassifiesShieldStagesAndTacticalFlags()
    {
        // 1. 일반 HP 피격
        DamageInfo hpHit = new DamageInfo(null, null, 10f) { hpDamageAmount = 10f };
        BattleManager.EvaluateHitVfx(in hpHit, out var p1, out var s1, out bool b1, out bool c1);
        Assert.AreEqual(CombatVFXPresetRegistry.HitImpactId, p1);
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, s1);
        Assert.IsFalse(b1);
        Assert.IsFalse(c1);

        // 2. 실드 완전 방어 (파괴 전)
        DamageInfo blocked = new DamageInfo(null, null, 5f) { shieldDamageAmount = 5f, hpDamageAmount = 0f, isBlocked = true };
        BattleManager.EvaluateHitVfx(in blocked, out var p2, out var s2, out _, out _);
        Assert.AreEqual(CombatVFXPresetRegistry.ShieldBlockId, p2);
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, s2);

        // 3. 실드 파괴 + 초과 HP 피해
        DamageInfo broken = new DamageInfo(null, null, 12f) { shieldDamageAmount = 5f, hpDamageAmount = 7f, isShieldBroken = true };
        BattleManager.EvaluateHitVfx(in broken, out var p3, out var s3, out _, out _);
        Assert.AreEqual(CombatVFXPresetRegistry.ShieldBreakId, p3);
        Assert.AreEqual(CombatVFXPresetRegistry.HitImpactId, s3);

        // 4. 배후 공격 + 충돌 플래그
        DamageInfo tactical = new DamageInfo(null, null, 15f, DamageFlag.Collision) { hpDamageAmount = 15f, isBackstab = true };
        BattleManager.EvaluateHitVfx(in tactical, out _, out _, out bool b4, out bool c4);
        Assert.IsTrue(b4);
        Assert.IsTrue(c4);

        // 5. 프리뷰 피해는 무시
        DamageInfo preview = new DamageInfo(null, null, 10f, DamageFlag.Preview) { hpDamageAmount = 10f, isBackstab = true };
        BattleManager.EvaluateHitVfx(in preview, out var p5, out var s5, out bool b5, out bool c5);
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, p5);
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, s5);
        Assert.IsFalse(b5);
        Assert.IsFalse(c5);
    }

    [Test]
    public void CharacterMove_ResolveMoveDustPreset_DistinguishesStepDashAndTeleport()
    {
        Assert.AreEqual(CombatVFXPresetRegistry.StepDustId, CharacterMove.ResolveMoveDustPreset(MoveFlag.Normal, 1.0f));
        Assert.AreEqual(CombatVFXPresetRegistry.DashDustId, CharacterMove.ResolveMoveDustPreset(MoveFlag.Normal, 2.5f));
        Assert.AreEqual(CombatVFXPresetRegistry.DashDustId, CharacterMove.ResolveMoveDustPreset(MoveFlag.Forced, 1.0f));
        Assert.AreEqual(CombatVFXPresetRegistry.NoneId, CharacterMove.ResolveMoveDustPreset(MoveFlag.Teleport, 1.0f));
    }

    [Test]
    public void PlayerDeath_UsesUnscaledTime_AndSlowMotionRestoresSafely()
    {
        CombatVFXManager manager = CreateManager();
        CombatVFXRequest deathReq = CombatVFXRequest.Create(CombatVFXPresetRegistry.PlayerDeathId, Vector3.zero);
        Assert.IsTrue(manager.Play(in deathReq));

        // scaledDeltaTime이 0이어도 unscaledDeltaTime으로 진행되어 반환됨
        manager.StepSimulation(0f, 1.0f);
        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPresetRegistry.PlayerDeathId));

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
        CombatVFXRequest req = CombatVFXRequest.Create(CombatVFXPresetRegistry.SlashId, Vector3.zero);
        manager.Play(in req);
        manager.StepSimulation(1.0f, 1.0f);
        Assert.AreEqual(1, manager.GetPooledCount(CombatVFXPresetRegistry.SlashId));

        GameObject customPrefab = new GameObject("CustomSlashPrefab");
        customPrefab.SetActive(false);
        _createdObjects.Add(customPrefab);

        manager.RegisterPresetPrefab(CombatVFXPresetRegistry.SlashId, customPrefab);
        Assert.AreEqual(0, manager.GetPooledCount(CombatVFXPresetRegistry.SlashId), "커스텀 프리팹 등록 시 기존 풀은 비워져야 합니다.");

        Assert.IsTrue(manager.Play(in req));
        Assert.AreEqual(1, manager.ActiveCount);
        Assert.IsTrue(manager.transform.GetChild(0).name.StartsWith("CustomSlashPrefab"));
    }

    [Test]
    public void DynamicRegistry_CustomPresetWithPrefabAndProceduralFallback_PoolsReusesAndFlushesOnReset()
    {
        CombatVFXManager manager = CreateManager();

        // 1. 기본 16개 슬롯(None + 15종) 불변성 및 Core: 정규화 검증
        Assert.AreEqual(CombatVFXPresetRegistry.BuiltInPresetCount, CombatVFXPresetRegistry.Count);
        Assert.AreEqual(CombatVFXPresetRegistry.SlashId, CombatVFXPresetRegistry.GetId("Core:Slash"));
        Color originalSlashColor = CombatVFXPresetRegistry.GetDefaultColor(CombatVFXPresetRegistry.SlashId);
        float originalSlashDuration = CombatVFXPresetRegistry.GetDefaultDuration(CombatVFXPresetRegistry.SlashId);
        Assert.AreEqual(CombatVFXPresetRegistry.SlashId, CombatVFXPresetRegistry.Register("Slash", "#000000", 9.9f, "Heal", true));
        Assert.AreEqual(originalSlashColor, CombatVFXPresetRegistry.GetDefaultColor(CombatVFXPresetRegistry.SlashId), "기본 15종 색상은 불변이어야 합니다.");
        Assert.AreEqual(originalSlashDuration, CombatVFXPresetRegistry.GetDefaultDuration(CombatVFXPresetRegistry.SlashId), 0.0001f, "기본 15종 지속 시간은 불변이어야 합니다.");

        // 2. 커스텀 프리셋 등록 (폴백 프로시저럴 + 커스텀 프리팹)
        int novaId = CombatVFXPresetRegistry.RegisterForMod("myMod", "VoidNova", "#A855F7", 0.45f, "AoEWave");
        Assert.GreaterOrEqual(novaId, CombatVFXPresetRegistry.BuiltInPresetCount);
        Assert.AreEqual("myMod:VoidNova", CombatVFXPresetRegistry.GetName(novaId));
        Assert.AreEqual(novaId, CombatVFXPresetRegistry.GetId("MYMOD:VOIDNOVA"));
        Assert.AreEqual(CombatVFXPresetRegistry.AoEWaveId, CombatVFXPresetRegistry.GetFallbackProceduralPresetId(novaId));
        Assert.AreEqual(0.45f, CombatVFXPresetRegistry.GetDefaultDuration(novaId), 0.0001f);

        // 커스텀 프리팹 없이도 폴백 프로시저럴로 재생 및 풀링 재사용 가능
        CombatVFXRequest novaReq = CombatVFXRequest.Create(novaId, new Vector3(1f, 0f, 1f));
        Assert.IsTrue(manager.Play(in novaReq));
        Assert.AreEqual(1, manager.ActiveCount);
        manager.StepSimulation(0.50f, 0.50f);
        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(1, manager.GetPooledCount(novaId));

        int childrenBeforeReuse = manager.transform.childCount;
        Assert.IsTrue(manager.Play(in novaReq));
        Assert.AreEqual(0, manager.GetPooledCount(novaId));
        Assert.AreEqual(childrenBeforeReuse, manager.transform.childCount, "커스텀 프리셋 재재생 시 풀에서 재사용되어야 합니다.");
        manager.StepSimulation(0.50f, 0.50f);

        // 3. 문자열 키 기반 커스텀 프리팹 등록(미등록 키 자동 등록 포함) 및 풀링 재사용
        GameObject plasmaPrefab = new GameObject("CustomPlasmaPrefab");
        plasmaPrefab.SetActive(false);
        _createdObjects.Add(plasmaPrefab);

        Assert.IsTrue(manager.RegisterPresetPrefabByKey("myMod:PlasmaBeam", plasmaPrefab));
        int plasmaId = CombatVFXPresetRegistry.GetId("myMod:PlasmaBeam");
        Assert.Greater(plasmaId, novaId);

        Assert.IsTrue(manager.PlayByKey("myMod:PlasmaBeam", Vector3.zero));
        Assert.AreEqual(1, manager.ActiveCount);
        manager.StepSimulation(0.50f, 0.50f);
        Assert.AreEqual(1, manager.GetPooledCount("myMod:PlasmaBeam"));

        int childrenWithPlasma = manager.transform.childCount;
        Assert.IsTrue(manager.PlayById(plasmaId, Vector3.one));
        Assert.AreEqual(childrenWithPlasma, manager.transform.childCount, "커스텀 프리팹 프리셋도 풀에서 재사용되어야 합니다.");
        manager.StepSimulation(0.50f, 0.50f);

        // 4. 레지스트리 Reset(모드 재로드) 시 커스텀 슬롯(16+) 풀이 안전하게 비워져 구 프리팹 누수가 없어야 함
        CombatVFXPresetRegistry.Reset();
        Assert.AreEqual(CombatVFXPresetRegistry.BuiltInPresetCount, CombatVFXPresetRegistry.Count);
        Assert.AreEqual(0, manager.GetPooledCount(novaId));
        Assert.AreEqual(0, manager.GetPooledCount(plasmaId));
        Assert.AreEqual(0, manager.PooledCount);

        int reRegisteredId = CombatVFXPresetRegistry.Register("otherMod:FrostRing", "#38BDF8", 0.30f, "HitImpact");
        Assert.AreEqual(novaId, reRegisteredId);
        Assert.IsTrue(manager.PlayById(reRegisteredId, Vector3.zero));
        Assert.AreEqual(1, manager.ActiveCount);
    }

    [Test]
    public void UnregisteredVfxKeyOrInvalidId_SafelyIgnoredWithoutCrash()
    {
        CombatVFXManager manager = CreateManager();

        Assert.IsFalse(CombatVFXPresetRegistry.IsRegistered("noSuchMod:GhostFx"));
        Assert.AreEqual(CombatVFXPresetRegistry.InvalidId, CombatVFXPresetRegistry.GetId("noSuchMod:GhostFx"));

        Assert.IsFalse(manager.PlayByKey(null, Vector3.zero));
        Assert.IsFalse(manager.PlayByKey("", Vector3.zero));
        Assert.IsFalse(manager.PlayByKey("None", Vector3.zero));
        Assert.IsFalse(manager.PlayByKey("noSuchMod:GhostFx", Vector3.zero));
        Assert.IsFalse(CombatVFXServiceLocator.PlayByKey("noSuchMod:GhostFx", Vector3.zero));

        CombatVFXRequest invalidKeyReq = CombatVFXRequest.CreateByKey("noSuchMod:GhostFx", Vector3.zero);
        Assert.AreEqual(CombatVFXPresetRegistry.InvalidId, invalidKeyReq.presetId);
        Assert.IsFalse(manager.Play(in invalidKeyReq));

        CombatVFXRequest negativeReq = CombatVFXRequest.Create(-5, Vector3.zero);
        CombatVFXRequest noneReq = CombatVFXRequest.Create(CombatVFXPresetRegistry.NoneId, Vector3.zero);
        CombatVFXRequest outOfRangeReq = CombatVFXRequest.Create(9999, Vector3.zero);
        Assert.IsFalse(manager.Play(in negativeReq));
        Assert.IsFalse(manager.Play(in noneReq));
        Assert.IsFalse(manager.Play(in outOfRangeReq));
        Assert.IsFalse(manager.PlayById(9999, Vector3.zero));
        Assert.IsFalse(manager.RegisterPresetPrefabByKey("None", null));
        Assert.IsFalse(manager.RegisterPresetPrefabByKey("   ", null));

        Assert.AreEqual(0, manager.ActiveCount);
        Assert.AreEqual(0, manager.PooledCount);
        Assert.AreEqual(0, manager.transform.childCount);
    }

    [Test]
    public void ModLoader_LoadVFXPresetsFromPath_RegistersYamlPresetsAndResolvesCardVfxPreset()
    {
        string tempModRoot = Path.Combine(Path.GetTempPath(), "P109_VfxModTest_" + Guid.NewGuid().ToString("N"));
        string vfxDir = Path.Combine(tempModRoot, "YAML", "VFXPresets");
        Directory.CreateDirectory(vfxDir);

        try
        {
            File.WriteAllText(Path.Combine(vfxDir, "custom_vfx.yaml"),
@"entries:
  - presetId: ""ArcaneNova""
    defaultColor: ""#9333EA""
    defaultDuration: 0.42
    fallbackPreset: ""AoEWave""
  - presetId: ""ShadowSlash""
    defaultColor: ""#1E1B4B""
    defaultDuration: 0.25
    fallbackPreset: ""Slash""
presets:
  - ""SimpleSpark""
");

            ModLoader.LoadVFXPresetsFromPath(vfxDir, "ArcaneMod");

            int arcaneId = CombatVFXPresetRegistry.GetId("ArcaneMod:ArcaneNova");
            int shadowId = CombatVFXPresetRegistry.GetId("ArcaneMod:ShadowSlash");
            int sparkId = CombatVFXPresetRegistry.GetId("ArcaneMod:SimpleSpark");

            // ModLoader.LoadVFXPresetsFromPath는 presetId -> presets -> entries 순으로 결정론적 등록합니다.
            Assert.GreaterOrEqual(sparkId, CombatVFXPresetRegistry.BuiltInPresetCount);
            Assert.Greater(arcaneId, sparkId);
            Assert.Greater(shadowId, arcaneId);
            Assert.AreEqual(CombatVFXPresetRegistry.AoEWaveId, CombatVFXPresetRegistry.GetFallbackProceduralPresetId(arcaneId));
            Assert.AreEqual(0.42f, CombatVFXPresetRegistry.GetDefaultDuration(arcaneId), 0.0001f);
            Assert.AreEqual(CombatVFXPresetRegistry.SlashId, CombatVFXPresetRegistry.GetFallbackProceduralPresetId(shadowId));
            Assert.AreEqual(CombatVFXPresetRegistry.HitImpactId, CombatVFXPresetRegistry.GetFallbackProceduralPresetId(sparkId));

            // 동일 모드 카드에서 비네임스페이스 vfxPreset 참조 시 자동으로 "ArcaneMod:ArcaneNova" 해석
            string resolvedForMod = CombatVFXPresetRegistry.ResolveKeyForMod("ArcaneMod", "ArcaneNova");
            Assert.AreEqual("ArcaneMod:ArcaneNova", resolvedForMod);

            CardData customCard = new CardData
            {
                cardName = "ArcaneBlast",
                cardType = "Attack",
                vfxPreset = resolvedForMod
            };
            Assert.IsTrue(customCard.hasValidVfxPreset);
            Assert.AreEqual(arcaneId, customCard.ResolveEffectiveVfxPresetId());
        }
        finally
        {
            if (Directory.Exists(tempModRoot))
            {
                Directory.Delete(tempModRoot, recursive: true);
            }
        }
    }

    [Test]
    public void LuaSandbox_RegistersPlaysPoolsCustomVfx_AndSafelyIgnoresUnregisteredKeys()
    {
        CombatVFXManager manager = CreateManager();
        GameObject luaGo = new GameObject("Test_LuaManager_VFX");
        LuaManager luaManager = luaGo.AddComponent<LuaManager>();
        InvokeNonPublic(luaManager, "Awake");

        try
        {
            object[] results = luaManager.luaEnv.DoString(@"
                local id = CombatVFXPresets.Register('luaMod:SolarFlare', '#FFAA00', 0.35, 'AoEWave')
                local resolvedId = CombatVFXPresets.GetId('luaMod:SolarFlare')
                local resolvedName = CombatVFXPresets.GetName(id)
                local playedById = CombatVFX.PlayById(id, UnityEngine.Vector3(1, 0, 2), 1.2, '#FFCC33')
                local playedByKey = CombatVFX.PlayByKey('luaMod:SolarFlare', UnityEngine.Vector3(2, 0, 1))
                local playedMissing = CombatVFX.PlayByKey('luaMod:DoesNotExist', UnityEngine.Vector3(0, 0, 0))
                local playedNone = CombatVFX.PlayByKey('None', UnityEngine.Vector3(0, 0, 0))
                return id, resolvedId, resolvedName, playedById, playedByKey, playedMissing, playedNone
            ");

            Assert.IsNotNull(results);
            Assert.AreEqual(7, results.Length);

            int registeredId = Convert.ToInt32(results[0]);
            int resolvedId = Convert.ToInt32(results[1]);
            string resolvedName = results[2] as string;
            bool playedById = Convert.ToBoolean(results[3]);
            bool playedByKey = Convert.ToBoolean(results[4]);
            bool playedMissing = Convert.ToBoolean(results[5]);
            bool playedNone = Convert.ToBoolean(results[6]);

            Assert.GreaterOrEqual(registeredId, CombatVFXPresetRegistry.BuiltInPresetCount);
            Assert.AreEqual(registeredId, resolvedId);
            Assert.AreEqual("luaMod:SolarFlare", resolvedName);
            Assert.IsTrue(playedById, "Lua에서 등록한 커스텀 VFX ID 재생이 성공해야 합니다.");
            Assert.IsTrue(playedByKey, "Lua에서 등록한 커스텀 VFX 키 재생이 성공해야 합니다.");
            Assert.IsFalse(playedMissing, "Lua에서 미등록 VFX 키 재생은 예외 없이 false를 반환해야 합니다.");
            Assert.IsFalse(playedNone, "Lua에서 None 키 재생은 false를 반환해야 합니다.");
            Assert.AreEqual(2, manager.ActiveCount);

            // 만료 후 풀 반환 및 재사용 검증
            manager.StepSimulation(0.50f, 0.50f);
            Assert.AreEqual(0, manager.ActiveCount);
            Assert.AreEqual(2, manager.GetPooledCount(registeredId));

            int childCountBeforeReuse = manager.transform.childCount;
            object[] reuseResult = luaManager.luaEnv.DoString(@"
                local id = CombatVFXPresets.GetId('luaMod:SolarFlare')
                return CombatVFX.PlayById(id, UnityEngine.Vector3(0, 0, 0))
            ");
            Assert.IsTrue(Convert.ToBoolean(reuseResult[0]));
            Assert.AreEqual(1, manager.ActiveCount);
            Assert.AreEqual(1, manager.GetPooledCount(registeredId));
            Assert.AreEqual(childCountBeforeReuse, manager.transform.childCount, "Lua 재재생 시 추가 GameObject 생성 없이 풀에서 재사용되어야 합니다.");
        }
        finally
        {
            CombatVFXServiceLocator.ClearAllActive();
            if (manager != null && manager.gameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(manager.gameObject);
            }
            if (luaGo != null)
            {
                UnityEngine.Object.DestroyImmediate(luaGo);
            }
            EditorTestResetUtility.ResetLuaAndModStaticState();
        }
    }

    [Test]
    public void CombatVFXPresetRegistry_ReRegistration_OverridesUseUnscaledTimeTrueToFalse_AndGetOrRegisterPreservesMetadata()
    {
        CombatVFXManager manager = CreateManager();

        // 1. 커스텀 프리셋은 재등록 시 useUnscaledTime: true -> false -> true 명시 전환이 가능해야 함
        int customId = CombatVFXPresetRegistry.RegisterForMod("vfxMod", "ChronoBurst", "#38BDF8", 0.40f, "AoEWave", useUnscaledTime: true);
        Assert.IsTrue(CombatVFXPresetRegistry.GetUseUnscaledTime(customId));

        int sameId = CombatVFXPresetRegistry.RegisterForMod("vfxMod", "ChronoBurst", "#38BDF8", 0.40f, "AoEWave", useUnscaledTime: false);
        Assert.AreEqual(customId, sameId);
        Assert.IsFalse(CombatVFXPresetRegistry.GetUseUnscaledTime(customId),
            "커스텀 VFX 프리셋 재등록 시 useUnscaledTime을 true -> false로 덮어쓸 수 있어야 합니다.");

        CombatVFXPresetRegistry.RegisterForMod("vfxMod", "ChronoBurst", useUnscaledTime: true);
        Assert.IsTrue(CombatVFXPresetRegistry.GetUseUnscaledTime(customId));

        // 2. GetOrRegister 및 RegisterPresetPrefabByKey는 기존 커스텀 프리셋의 useUnscaledTime(true)을 덮어쓰지 않아야 함
        GameObject prefab = new GameObject("ChronoBurstPrefab");
        prefab.SetActive(false);
        _createdObjects.Add(prefab);

        Assert.AreEqual(customId, CombatVFXPresetRegistry.GetOrRegister("vfxMod:ChronoBurst"));
        Assert.IsTrue(CombatVFXPresetRegistry.GetUseUnscaledTime(customId),
            "GetOrRegister는 이미 등록된 커스텀 프리셋의 useUnscaledTime을 초기화하면 안 됩니다.");

        Assert.IsTrue(manager.RegisterPresetPrefabByKey("vfxMod:ChronoBurst", prefab));
        Assert.IsTrue(CombatVFXPresetRegistry.GetUseUnscaledTime(customId),
            "RegisterPresetPrefabByKey는 이미 등록된 커스텀 프리셋의 useUnscaledTime 메타데이터를 보존해야 합니다.");

        // 3. 기본 16종 중 PlayerDeath(15)는 useUnscaledTime == true 불변식을 유지해야 함
        Assert.AreEqual(CombatVFXPresetRegistry.PlayerDeathId,
            CombatVFXPresetRegistry.Register(CombatVFXPresetRegistry.PlayerDeathKey, "#000000", 0.1f, "Slash", useUnscaledTime: false));
        Assert.IsTrue(CombatVFXPresetRegistry.GetUseUnscaledTime(CombatVFXPresetRegistry.PlayerDeathId),
            "기본 16종 VFX 프리셋의 useUnscaledTime은 불변으로 보호되어야 합니다.");
    }
}
