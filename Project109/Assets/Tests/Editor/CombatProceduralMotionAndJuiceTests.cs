using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

[TestFixture]
public class CombatProceduralMotionAndJuiceTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private float _originalTimeScale = 1f;

    [SetUp]
    public void SetUp()
    {
        _originalTimeScale = Time.timeScale;
        Time.timeScale = 1f;
        BattleManager.SetGlobalBattleSpeedIndex(0, savePrefs: false);
    }

    [TearDown]
    public void TearDown()
    {
        Time.timeScale = _originalTimeScale > 0f ? _originalTimeScale : 1f;
        BattleManager.SetGlobalBattleSpeedIndex(0, savePrefs: false);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    [Test]
    public void CharacterActionMotion_MeleeLunge_TransitionsPhasesAndRestoresPose_WithoutMovingRoot()
    {
        Vector3 rootPos = new Vector3(1f, 0f, 1f);
        (Character unit, CharacterActionMotion motion, _, Transform visual) = CreateUnit("LungeUnit", rootPos, maxHp: 100f);

        Vector3 restLocalPos = visual.localPosition;
        Quaternion restLocalRot = visual.localRotation;
        Vector3 restLocalScale = visual.localScale;
        Vector3 targetWorldPos = rootPos + Vector3.forward * 2f;

        CharacterActionMotion.MotionTiming timing = motion.PlayActionMotion(CharacterActionMotion.ActionMotionType.MeleeLunge, targetWorldPos);

        Assert.IsTrue(motion.IsMotionActive);
        Assert.AreEqual(CharacterActionMotion.ActionMotionType.MeleeLunge, motion.ActiveMotionType);
        Assert.AreEqual(CharacterActionMotion.ActionMotionPhase.Anticipation, motion.CurrentPhase);

        // 예비 동작 후반 → 타격 정점(Impact) 진입
        motion.AdvanceMotionForTest(timing.anticipationSeconds + 0.01f);
        Assert.AreEqual(CharacterActionMotion.ActionMotionPhase.Impact, motion.CurrentPhase);
        Assert.Greater(visual.localPosition.z, restLocalPos.z + 0.1f, "MeleeLunge 임팩트 정점에서는 타깃(+Z) 방향으로 전진해야 합니다.");
        Assert.AreEqual(rootPos, unit.transform.position, "프로시저럴 모션은 루트 Transform 위치를 변경하지 않아야 합니다.");

        // 복귀(Recover) 구간 진입
        motion.AdvanceMotionForTest(timing.recoverSeconds * 0.5f);
        Assert.AreEqual(CharacterActionMotion.ActionMotionPhase.Recover, motion.CurrentPhase);

        // 완료 후 기준 포즈 완전 원복
        motion.AdvanceMotionForTest(timing.recoverSeconds);
        Assert.IsFalse(motion.IsMotionActive);
        Assert.AreEqual(restLocalPos, visual.localPosition);
        Assert.AreEqual(restLocalRot, visual.localRotation);
        Assert.AreEqual(restLocalScale, visual.localScale);
    }

    [Test]
    public void CharacterActionMotion_CastHopAndBrace_AnimateVisualChildAndScaleWithBattleSpeed()
    {
        (_, CharacterActionMotion motion, _, Transform visual) = CreateUnit("CasterUnit", Vector3.zero, maxHp: 100f);
        Vector3 restLocalPos = visual.localPosition;
        Vector3 restLocalScale = visual.localScale;

        // 1x 배속 CastHop
        CharacterActionMotion.MotionTiming timing1x = motion.PlayActionMotion(CharacterActionMotion.ActionMotionType.CastHop, Vector3.forward * 3f);
        motion.AdvanceMotionForTest(timing1x.anticipationSeconds * 0.6f);
        Assert.Greater(visual.localPosition.y, restLocalPos.y + 0.05f, "CastHop 예비 동작 중 자식 모델이 위로 도약해야 합니다.");
        motion.AdvanceMotionForTest(timing1x.totalSeconds);
        Assert.IsFalse(motion.IsMotionActive);

        // 2x 배속 Brace: 지속 시간이 절반으로 단축되고 웅크림(Squash)이 적용되어야 한다
        BattleManager.SetGlobalBattleSpeed(2.0f, savePrefs: false);
        CharacterActionMotion.MotionTiming timing2x = motion.PlayActionMotion(CharacterActionMotion.ActionMotionType.Brace);
        Assert.Less(timing2x.totalSeconds, timing1x.totalSeconds * 0.6f, "2x 배속 시 모션 총 지속 시간이 배속에 연동해 단축되어야 합니다.");

        motion.AdvanceMotionForTest(timing2x.anticipationSeconds * 0.5f);
        Assert.Less(visual.localScale.y, restLocalScale.y, "Brace 예비 동작 중 Y 스케일이 웅크려야 합니다.");

        motion.AdvanceMotionForTest(timing2x.totalSeconds);
        Assert.IsFalse(motion.IsMotionActive);
        Assert.AreEqual(restLocalScale, visual.localScale);
    }

    [Test]
    public void CharacterActionMotion_DeathMotion_TiltsShrinksInvokesCallbackAndProtectsFromStagger()
    {
        (Character unit, CharacterActionMotion motion, CharacterHitFeedback hitFeedback, Transform visual) = CreateUnit("DyingUnit", Vector3.zero, maxHp: 50f);
        Vector3 restLocalScale = visual.localScale;

        int callbackCount = 0;
        bool started = motion.PlayDeathMotion(() => callbackCount++, attackerWorldPosition: Vector3.forward * 2f);
        Assert.IsTrue(started);
        Assert.IsTrue(motion.IsPlayingDeathMotion);
        Assert.AreEqual(CharacterActionMotion.ActionMotionPhase.Dying, motion.CurrentPhase);

        // 사망 모션 진행 중 절반 시점: 축소 및 틸트 확인
        motion.AdvanceMotionForTest(motion.CurrentDuration * 0.5f);
        Assert.Less(visual.localScale.x, restLocalScale.x, "사망 모션 중 자식 비주얼 스케일이 축소되어야 합니다.");
        Assert.Greater(Quaternion.Angle(Quaternion.identity, visual.localRotation), 10f, "사망 모션 중 틸트 회전이 적용되어야 합니다.");

        // 사망 모션 도중 추가 피격 이벤트가 들어와도 Stagger가 사망 모션을 덮어쓰지 않아야 한다
        hitFeedback.PlayHitFeedback(new DamageInfo(null, unit, 10f, DamageFlag.Normal));
        Assert.IsTrue(motion.IsPlayingDeathMotion, "사망 모션 중 피격으로 사망 모션이 취소되어서는 안 됩니다.");
        Assert.IsFalse(hitFeedback.IsStaggerActive, "사망 모션 중에는 Stagger가 시작되지 않아야 합니다.");

        // 사망 모션 완료 시 콜백 1회 호출
        motion.AdvanceMotionForTest(motion.CurrentDuration);
        Assert.IsFalse(motion.IsMotionActive);
        Assert.AreEqual(1, callbackCount, "사망 모션 완료 시 onComplete 콜백이 정확히 1회 호출되어야 합니다.");
    }

    [Test]
    public void CharacterActionMotion_ResolveMotionTypeForCard_ClassifiesMeleeRangedAndDefendCards()
    {
        Card meleeCard = CreateRuntimeCard("Attack", "SingleEnemy", maxDist: 1, damage: 10f, shield: 0f);
        Card rangedCard = CreateRuntimeCard("Attack", "SingleEnemy", maxDist: 4, damage: 10f, shield: 0f);
        Card aoeCard = CreateRuntimeCard("Attack", "AreaGround", maxDist: 3, damage: 8f, shield: 0f);
        Card defendCard = CreateRuntimeCard("Skill", "Self", maxDist: 0, damage: 0f, shield: 12f);

        Assert.AreEqual(
            CharacterActionMotion.ActionMotionType.MeleeLunge,
            CharacterActionMotion.ResolveMotionTypeForCard(meleeCard, null, Vector2Int.zero));
        Assert.AreEqual(
            CharacterActionMotion.ActionMotionType.CastHop,
            CharacterActionMotion.ResolveMotionTypeForCard(rangedCard, null, Vector2Int.zero));
        Assert.AreEqual(
            CharacterActionMotion.ActionMotionType.CastHop,
            CharacterActionMotion.ResolveMotionTypeForCard(aoeCard, null, Vector2Int.zero));
        Assert.AreEqual(
            CharacterActionMotion.ActionMotionType.Brace,
            CharacterActionMotion.ResolveMotionTypeForCard(defendCard, null, Vector2Int.zero));
    }

    [Test]
    public void CameraController_AddShake_OffsetsCameraAndRestoresWithoutDrift()
    {
        GameObject camGo = new GameObject("TestShakeCamera");
        _createdObjects.Add(camGo);
        Camera cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 8f;
        Vector3 initialPos = new Vector3(0f, 12f, -10f);
        camGo.transform.position = initialPos;
        camGo.transform.rotation = Quaternion.Euler(45f, 0f, 0f);

        CameraController controller = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(controller, "Awake");

        controller.AddShake(0.30f, 0.20f);
        Assert.IsTrue(controller.IsShaking);

        // 중간 진행: 오프셋이 적용되어 기준 위치에서 이동해야 한다
        controller.StepCamera(0.05f);
        Assert.IsTrue(controller.IsShaking);
        Assert.Greater(controller.CurrentShakeOffset.sqrMagnitude, 0f, "셰이크 진행 중 카메라 오프셋이 적용되어야 합니다.");

        // 종료 후: 기준 위치로 정확히 복원(드리프트 0)
        controller.StepCamera(0.25f);
        Assert.IsFalse(controller.IsShaking);
        Assert.AreEqual(Vector3.zero, controller.CurrentShakeOffset);
        Assert.Less(Vector3.Distance(initialPos, camGo.transform.position), 0.0001f, "셰이크 종료 후 카메라 위치 드리프트가 없어야 합니다.");
    }

    [Test]
    public void CameraController_TriggerHitStop_SlowsTimeScaleAndRespectsPauseGuard()
    {
        GameObject camGo = new GameObject("TestHitStopCamera");
        _createdObjects.Add(camGo);
        camGo.AddComponent<Camera>();
        CameraController controller = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(controller, "Awake");

        // 1. 정상 히트스톱 발동 및 자동 복원
        controller.TriggerHitStop(0.06f, 0.05f);
        Assert.IsTrue(controller.IsHitStopActive);
        Assert.AreEqual(0.05f, Time.timeScale, 0.0001f);

        controller.StepHitStop(0.03f);
        Assert.IsTrue(controller.IsHitStopActive);

        controller.StepHitStop(0.04f);
        Assert.IsFalse(controller.IsHitStopActive);
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);

        // 2. 이미 일시정지(Time.timeScale == 0) 상태에서는 히트스톱이 개입하지 않아야 한다
        Time.timeScale = 0f;
        controller.TriggerHitStop(0.06f, 0.05f);
        Assert.IsFalse(controller.IsHitStopActive);
        Assert.AreEqual(0f, Time.timeScale, 0.0001f);

        // 3. 히트스톱 도중 일시정지가 개입되면 양보하고, 일시정지 해제 시 원래 1.0으로 안전 복원되어야 한다
        Time.timeScale = 1f;
        controller.TriggerHitStop(0.08f, 0.05f);
        Assert.IsTrue(controller.IsHitStopActive);

        // 일시정지 개입 시뮬레이션 (PauseMenuPanel이 Time.timeScale = 0 설정)
        Time.timeScale = 0f;
        controller.StepHitStop(0.02f);
        Assert.IsFalse(controller.IsHitStopActive, "일시정지 개입 시 히트스톱이 즉시 양보해야 합니다.");
        Assert.AreEqual(0f, Time.timeScale, 0.0001f);

        // 일시정지 해제 시 PauseMenuPanel이 0.05f를 복구하더라도 다음 StepHitStop에서 1.0f로 교정 복원
        Time.timeScale = 0.05f;
        controller.StepHitStop(0.01f);
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);
    }

    [Test]
    public void Tile_PlayImpactFeedback_DepressesBouncesAndClearsPropertyBlock()
    {
        GameObject tileGo = new GameObject("TestTile");
        _createdObjects.Add(tileGo);
        Tile tile = tileGo.AddComponent<Tile>();

        GameObject floorVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floorVisual.name = "DungeonTileVisual";
        floorVisual.transform.position = new Vector3(2f, 0f, 3f);
        _createdObjects.Add(floorVisual);

        MeshRenderer renderer = floorVisual.GetComponent<MeshRenderer>();
        Material sharedMat = new Material(Shader.Find("Standard"));
        _createdObjects.Add(sharedMat);
        renderer.sharedMaterial = sharedMat;

        tile.BindTerrainVisual(floorVisual);
        Vector3 restPos = floorVisual.transform.localPosition;

        tile.PlayImpactFeedback(intensity: 1.2f);
        Assert.IsTrue(tile.IsImpactActive);
        Assert.IsTrue(renderer.HasPropertyBlock(), "타일 임팩트 시 MaterialPropertyBlock 섬광이 적용되어야 합니다.");
        Assert.AreSame(sharedMat, renderer.sharedMaterial, "타일 섬광이 Material 인스턴스를 복제해서는 안 됩니다.");

        // 눌림 정점 (약 20% 지점)
        tile.AdvanceImpactForTest(0.05f);
        Assert.Less(floorVisual.transform.localPosition.y, restPos.y - 0.02f, "타일 임팩트 초반에 바닥 메시가 아래로 눌려야 합니다.");

        // 완료 후 원위치 및 MaterialPropertyBlock 해제
        tile.AdvanceImpactForTest(0.30f);
        Assert.IsFalse(tile.IsImpactActive);
        Assert.IsFalse(tile.HasAppliedImpactBlock);
        Assert.IsFalse(renderer.HasPropertyBlock());
        Assert.AreEqual(restPos, floorVisual.transform.localPosition);
    }

    [Test]
    public void BattleManager_EvaluateHitJuice_ScalesFromNormalToBackstabCollisionHeavyAndFatal()
    {
        (Character target, _, _, _) = CreateUnit("JuiceTarget", Vector3.zero, maxHp: 100f);

        // Preview 피해는 모두 0
        DamageInfo previewInfo = new DamageInfo(null, target, 20f, DamageFlag.Preview) { hpDamageAmount = 20f, finalDamageAmount = 20 };
        BattleManager.EvaluateHitJuice(target, in previewInfo, out float pShake, out _, out float pStop, out float pTile, out _);
        Assert.AreEqual(0f, pShake);
        Assert.AreEqual(0f, pStop);
        Assert.AreEqual(0f, pTile);

        // 일반 경미 피격: 마이크로 셰이크, 히트스톱 0
        DamageInfo normalInfo = new DamageInfo(null, target, 8f, DamageFlag.Normal) { hpDamageAmount = 8f, finalDamageAmount = 8 };
        BattleManager.EvaluateHitJuice(target, in normalInfo, out float nShake, out _, out float nStop, out float nTile, out _);
        Assert.Greater(nShake, 0f);
        Assert.AreEqual(0f, nStop);
        Assert.Greater(nTile, 0f);

        // 배후 공격(1.5x): 셰이크·히트스톱 모두 증폭
        DamageInfo backstabInfo = new DamageInfo(null, target, 12f, DamageFlag.Normal)
        {
            hpDamageAmount = 12f,
            finalDamageAmount = 12,
            isBackstab = true
        };
        BattleManager.EvaluateHitJuice(target, in backstabInfo, out float bShake, out _, out float bStop, out float bTile, out _);
        Assert.Greater(bShake, nShake);
        Assert.Greater(bStop, 0f);
        Assert.Greater(bTile, nTile);

        // 처치(Fatal): 최강 셰이크·히트스톱
        DamageInfo fatalInfo = new DamageInfo(null, target, 10f, DamageFlag.Normal)
        {
            hpDamageAmount = 10f,
            finalDamageAmount = 10,
            isFatal = true
        };
        BattleManager.EvaluateHitJuice(target, in fatalInfo, out float fShake, out _, out float fStop, out float fTile, out _);
        Assert.Greater(fShake, bShake);
        Assert.Greater(fStop, bStop);
        Assert.Greater(fTile, bTile);
    }

    [Test]
    public void CardPlayAction_ComputeFallbackTiming_ScalesWithGlobalBattleSpeed()
    {
        BattleManager.SetGlobalBattleSpeed(1.0f, savePrefs: false);
        CharacterActionMotion.MotionTiming t1x = CardPlayAction.ComputeFallbackTiming(CharacterActionMotion.ActionMotionType.MeleeLunge);

        BattleManager.SetGlobalBattleSpeed(2.0f, savePrefs: false);
        CharacterActionMotion.MotionTiming t2x = CardPlayAction.ComputeFallbackTiming(CharacterActionMotion.ActionMotionType.MeleeLunge);

        Assert.AreEqual(t1x.anticipationSeconds * 0.5f, t2x.anticipationSeconds, 0.001f);
        Assert.AreEqual(t1x.recoverSeconds * 0.5f, t2x.recoverSeconds, 0.001f);
    }

    [Test]
    public void TimeScaleCoordinator_CombinesPauseHitStopAndSlowMotion_AndResetsCleanly()
    {
        TimeScaleCoordinator.ResetAll();
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);

        TimeScaleCoordinator.SetHitStop(0.05f);
        Assert.AreEqual(0.05f, Time.timeScale, 0.0001f);
        Assert.IsTrue(TimeScaleCoordinator.IsHitStopActive);

        // 히트스톱 중 일시정지 진입해도 기본 배율(1f)이 0.05f로 오염되지 않아야 함
        TimeScaleCoordinator.SetPaused(true);
        Assert.AreEqual(0f, Time.timeScale, 0.0001f);
        Assert.AreEqual(1f, TimeScaleCoordinator.BaseTimeScale, 0.0001f);

        TimeScaleCoordinator.ClearHitStop();
        Assert.AreEqual(0f, Time.timeScale, 0.0001f, "일시정지 채널 활성 중에는 HitStop 해제 후에도 0f 유지");

        TimeScaleCoordinator.SetPaused(false);
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);

        // SlowMotion + HitStop 중첩 시 최소값 합성
        TimeScaleCoordinator.SetSlowMotion(0.25f);
        Assert.AreEqual(0.25f, Time.timeScale, 0.0001f);
        TimeScaleCoordinator.SetHitStop(0.05f);
        Assert.AreEqual(0.05f, Time.timeScale, 0.0001f);
        TimeScaleCoordinator.ClearHitStop();
        Assert.AreEqual(0.25f, Time.timeScale, 0.0001f);

        TimeScaleCoordinator.ResetAll();
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);
        Assert.IsFalse(TimeScaleCoordinator.IsPaused);
        Assert.IsFalse(TimeScaleCoordinator.HasActiveTimeEffect);
    }

    [Test]
    public void CameraController_TraumaShake_PanDragHasZeroDrift_AndSeedWraps()
    {
        GameObject camGo = new GameObject("TestTraumaPanCamera");
        _createdObjects.Add(camGo);
        Camera cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 8f;
        Vector3 basePos = new Vector3(0f, 12f, -10f);
        camGo.transform.position = basePos;
        camGo.transform.rotation = Quaternion.Euler(45f, 0f, 0f);

        CameraController controller = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(controller, "Awake");

        // _shakeSeed 래핑 검증 (장시간 세션 정밀도 손실 방지)
        FieldInfo seedField = typeof(CameraController).GetField("_shakeSeed", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(seedField);
        seedField.SetValue(controller, 995f);
        controller.AddTrauma(0.6f);
        Assert.Less(controller.ShakeSeed, 1000f, "_shakeSeed는 1000 미만으로 래핑되어야 합니다.");
        Assert.GreaterOrEqual(controller.ShakeSeed, 0f);

        controller.StepCamera(0.01f, 0.01f);
        Assert.Greater(controller.CurrentShakeOffset.sqrMagnitude, 0f);

        // 셰이크 활성 상태에서 드래그 시작 → 임계치 이하 정지 드래그 → 종료 후 드리프트 0 검증
        MethodInfo panStart = typeof(CameraController).GetMethod("HandleCameraPanStart", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo panDrag = typeof(CameraController).GetMethod("HandleCameraPanDrag", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo panEnd = typeof(CameraController).GetMethod("HandleCameraPanEnd", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(panStart);
        Assert.IsNotNull(panDrag);
        Assert.IsNotNull(panEnd);

        Vector2 startScreen = new Vector2(400f, 300f);
        panStart.Invoke(controller, new object[] { startScreen });
        panDrag.Invoke(controller, new object[] { startScreen + new Vector2(20f, 0f) });
        panDrag.Invoke(controller, new object[] { startScreen });
        panEnd.Invoke(controller, null);

        controller.ClearShakeImmediate();
        Assert.Less(Vector3.Distance(basePos, camGo.transform.position), 0.01f,
            "셰이크 도중 왕복 팬 드래그 후 오프셋 누적 드리프트가 없어야 합니다.");
    }

    [Test]
    public void CameraController_HitStop_EnforcesRefractoryForSameOrLowerTier_AndAllowsHigherTierUpgrade()
    {
        GameObject camGo = new GameObject("TestHitStopTierCamera");
        _createdObjects.Add(camGo);
        camGo.AddComponent<Camera>();
        CameraController controller = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(controller, "Awake");

        // 티어 2(Collision) 발동
        controller.TriggerHitStop(0.05f, 0.05f, tier: 2);
        Assert.IsTrue(controller.IsHitStopActive);
        Assert.AreEqual(2, controller.ActiveHitStopTier);

        // 동일 티어(2) 및 하위 티어(1) 재발동 무시 (남은 시간 연장 불가)
        float remBefore = controller.HitStopRemaining;
        controller.TriggerHitStop(0.14f, 0.05f, tier: 2);
        controller.TriggerHitStop(0.14f, 0.05f, tier: 1);
        Assert.AreEqual(2, controller.ActiveHitStopTier);
        Assert.LessOrEqual(controller.HitStopRemaining, remBefore + 0.005f, "동급/하위 티어 재발동은 히트스톱을 연장해서는 안 됩니다.");

        // 상위 티어(4: Fatal)는 즉시 업그레이드 허용
        controller.TriggerHitStop(0.10f, 0.05f, tier: 4);
        Assert.AreEqual(4, controller.ActiveHitStopTier);

        // 종료 후에는 다시 정상 발동 가능해야 함
        controller.StepHitStop(0.12f);
        Assert.IsFalse(controller.IsHitStopActive);
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);

        controller.TriggerHitStop(0.06f, 0.05f, tier: 2);
        Assert.IsTrue(controller.IsHitStopActive, "히트스톱 종료 후에는 동급/하위 티어가 정상 재발동되어야 합니다.");

        controller.CancelHitStopImmediate();
    }

    [Test]
    public void BattleManager_EvaluateHitJuiceAndVfx_PrioritizesFullShieldAbsorb_AndAddsShieldBreakTier()
    {
        (Character target, _, _, _) = CreateUnit("ShieldJuiceTarget", Vector3.zero, maxHp: 100f);

        // 1. 실드 완전 흡수(isBlocked && !isShieldBroken) + 배후 + 충돌 플래그가 동시에 있어도 약한 방어 주스/VFX만 반환
        DamageInfo absorbedBackstabCollision = new DamageInfo(null, target, 20f, DamageFlag.Collision)
        {
            shieldDamageAmount = 20f,
            hpDamageAmount = 0f,
            finalDamageAmount = 20,
            isBlocked = true,
            isShieldBroken = false,
            isBackstab = true
        };
        BattleManager.EvaluateHitJuice(target, in absorbedBackstabCollision, out float aShake, out _, out float aStop, out float aTile, out _);
        Assert.AreEqual(0.06f, aShake, 0.0001f, "실드 완전 흡수는 배후/충돌보다 우선 평가되어야 합니다.");
        Assert.AreEqual(0f, aStop, 0.0001f);
        Assert.AreEqual(0.60f, aTile, 0.0001f);

        BattleManager.EvaluateHitVfx(in absorbedBackstabCollision, out var aPrimary, out var aSecondary, out bool aBackSpark, out bool aColRing);
        Assert.AreEqual(CombatVFXPreset.ShieldBlock, aPrimary);
        Assert.AreEqual(CombatVFXPreset.None, aSecondary);
        Assert.IsFalse(aBackSpark, "실드 완전 흡수 시 배후 스파크가 차단되어야 합니다.");
        Assert.IsFalse(aColRing, "실드 완전 흡수 시 충돌 링이 차단되어야 합니다.");

        // 2. 실드 파괴(isShieldBroken) + 정확히 0 HP 초과 피해여도 Medium~Large 티어 주스 부여
        DamageInfo exactBreak = new DamageInfo(null, target, 10f, DamageFlag.Normal)
        {
            shieldDamageAmount = 10f,
            hpDamageAmount = 0f,
            finalDamageAmount = 10,
            isBlocked = true,
            isShieldBroken = true
        };
        BattleManager.EvaluateHitJuice(target, in exactBreak, out float sbShake, out _, out float sbStop, out float sbTile, out _);
        Assert.GreaterOrEqual(sbShake, 0.22f, "실드 파괴는 일반 피격보다 강한 Medium~Large 티어 셰이크를 가져야 합니다.");
        Assert.Greater(sbStop, 0f, "실드 파괴 시 히트스톱이 발동되어야 합니다.");
        Assert.GreaterOrEqual(sbTile, 1.2f);
    }

    [Test]
    public void BattleManager_WinBattle_PreservesDeathFeedbackOnCamera()
    {
        GameObject camGo = new GameObject("TestWinCamera");
        _createdObjects.Add(camGo);
        camGo.AddComponent<Camera>();
        CameraController cam = camGo.AddComponent<CameraController>();
        InvokePrivateMethod(cam, "Awake");

        cam.AddShake(0.34f, 0.25f);
        cam.TriggerHitStop(0.07f, 0.05f, tier: 4);

        BattleManager bm = new BattleManager();
        bm.WinBattle();

        Assert.IsTrue(cam.IsShaking, "전투 승리 시 결정타 카메라 셰이크가 즉시 삭제되지 않아야 합니다.");
        Assert.IsTrue(cam.IsHitStopActive, "전투 승리 시 결정타 히트스톱이 즉시 취소되지 않아야 합니다.");

        cam.CancelHitStopImmediate();
        cam.ClearShakeImmediate();
    }

    [Test]
    public void UIStyledButton_And_CharacterUIController_And_Character_OnDisable_RestoreVisualState()
    {
        // 1. UIStyledButton: 호버/프레스 중 비활성화되면 그래픽 색상·스케일이 기본 상태로 복원
        GameObject btnGo = new GameObject("TestStyledButton", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button), typeof(UIStyledButton));
        _createdObjects.Add(btnGo);
        UnityEngine.UI.Image img = btnGo.GetComponent<UnityEngine.UI.Image>();
        UIStyledButton styled = btnGo.GetComponent<UIStyledButton>();
        styled.ApplyStyle();
        Color normalBg = img.color;

        img.color = Color.red;
        btnGo.transform.localScale = Vector3.one * 0.9f;
        InvokePrivateMethod(styled, "OnDisable");

        Assert.AreEqual(normalBg, img.color, "비활성화 시 UIStyledButton 배경색이 기본색으로 복원되어야 합니다.");
        Assert.AreEqual(Vector3.one, btnGo.transform.localScale);

        // 2. CharacterUIController: 비활성화 시 타임라인 하이라이트 해제
        (Character unit, _, _, _) = CreateUnit("DisableUnit", Vector3.zero, maxHp: 50f);
        GameObject hudGo = new GameObject("TestCharUI");
        _createdObjects.Add(hudGo);
        CharacterUIController uiCtrl = hudGo.AddComponent<CharacterUIController>();
        FieldInfo highlightedField = typeof(CharacterUIController).GetField("_isTimelineHighlighted", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(highlightedField);
        highlightedField.SetValue(uiCtrl, true);
        InvokePrivateMethod(uiCtrl, "OnDisable");
        Assert.IsFalse((bool)highlightedField.GetValue(uiCtrl), "CharacterUIController.OnDisable 시 타임라인 하이라이트가 해제되어야 합니다.");

        // 3. Character: 비활성화 시 DamagePreview 정리
        DamagePreviewInfo preview = new DamagePreviewInfo
        {
            isValid = true,
            expectedDamage = 12,
            facingRelation = FacingHitRelation.DirectBack,
            facingMultiplier = 1.5f
        };
        unit.UpdateDamagePreview(in preview);
        Assert.IsTrue(unit.CurrentDamagePreview.isValid);
        InvokePrivateMethod(unit, "OnDisable");
        Assert.IsFalse(unit.CurrentDamagePreview.isValid, "Character.OnDisable 시 DamagePreview가 정리되어야 합니다.");
    }

    private (Character unit, CharacterActionMotion motion, CharacterHitFeedback hitFeedback, Transform visual) CreateUnit(
        string name,
        Vector3 worldPos,
        float maxHp)
    {
        GameObject root = new GameObject(name);
        root.transform.position = worldPos;
        _createdObjects.Add(root);

        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        visual.name = "ModelVisual";
        visual.transform.SetParent(root.transform, false);
        visual.transform.localPosition = new Vector3(0f, 0.5f, 0f);
        _createdObjects.Add(visual);

        Character unit = root.AddComponent<Character>();
        unit.faction = CharacterFaction.Enemy;
        unit.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveRange = 3
        });
        InvokePrivateMethod(unit, "Awake");
        unit.curHealth = maxHp;

        CharacterHitFeedback hitFeedback = root.AddComponent<CharacterHitFeedback>();
        InvokePrivateMethod(hitFeedback, "Awake");
        InvokePrivateMethod(hitFeedback, "OnEnable");

        CharacterActionMotion motion = root.AddComponent<CharacterActionMotion>();
        InvokePrivateMethod(motion, "Awake");
        InvokePrivateMethod(motion, "OnEnable");

        return (unit, motion, hitFeedback, visual.transform);
    }

    private static Card CreateRuntimeCard(string cardType, string targetType, int maxDist, float damage, float shield)
    {
        CardData data = new CardData
        {
            cardName = $"Test_{cardType}_{targetType}",
            cardType = cardType,
            targetType = targetType,
            targetMaxDistance = maxDist,
            baseValues = new Dictionary<string, float>()
        };
        if (damage > 0f) data.baseValues["damage"] = damage;
        if (shield > 0f) data.baseValues["shield"] = shield;
        return new Card(data, null, null, 1);
    }

    private static void InvokePrivateMethod(object target, string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, null);
    }
}
