using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

[TestFixture]
public class CharacterHitFeedbackTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

    [SetUp]
    public void SetUp()
    {
        BattleManager.SetGlobalBattleSpeedIndex(0, savePrefs: false);
    }

    [TearDown]
    public void TearDown()
    {
        CharacterUIController.ClearAllTargetingHighlights();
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
    public void HealthDamage_TransitionsThroughBrightDarkRecoverPhases_AndClearsPropertyBlock()
    {
        (Character target, CharacterHitFeedback feedback, Transform visual, MeshRenderer renderer) = CreateUnitWithVisual("Target", Vector3.zero, maxHp: 100f);
        (Character attacker, _, _, _) = CreateUnitWithVisual("Attacker", new Vector3(0f, 0f, -2f), maxHp: 100f);
        Material originalSharedMat = renderer.sharedMaterial;

        target.TakeDamage(attacker, 20f);

        Assert.IsTrue(feedback.IsFlashActive, "HP 피격 직후 피격 플래시가 활성화되어야 합니다.");
        Assert.AreEqual(CharacterHitFeedback.HitFlashType.HealthDamage, feedback.ActiveFlashType);
        Assert.AreEqual(CharacterHitFeedback.HitFlashPhase.BrightFlash, feedback.CurrentFlashPhase);
        Assert.IsTrue(renderer.HasPropertyBlock(), "MaterialPropertyBlock이 렌더러에 적용되어야 합니다.");
        Assert.AreSame(originalSharedMat, renderer.sharedMaterial, "Material 인스턴스를 복제하지 않아야 합니다.");

        // DarkBlink 구간 진입 (약 45% 지점)
        feedback.AdvanceFeedbackForTest(0.12f);
        Assert.AreEqual(CharacterHitFeedback.HitFlashPhase.DarkBlink, feedback.CurrentFlashPhase);
        Assert.Greater(feedback.LastAppliedTint.r, feedback.LastAppliedTint.b, "HP 피격 플래시는 붉은 계열이어야 합니다.");

        // Recover 구간 진입 (약 80% 지점)
        feedback.AdvanceFeedbackForTest(0.09f);
        Assert.AreEqual(CharacterHitFeedback.HitFlashPhase.Recover, feedback.CurrentFlashPhase);

        // 종료 및 원복
        feedback.AdvanceFeedbackForTest(0.10f);
        Assert.IsFalse(feedback.IsFlashActive, "플래시 완료 후 비활성 상태여야 합니다.");
        Assert.IsFalse(feedback.HasAppliedFlashBlock);
        Assert.IsFalse(renderer.HasPropertyBlock(), "플래시 종료 후 MaterialPropertyBlock이 원복되어야 합니다.");
        Assert.IsNotNull(visual);
    }

    [Test]
    public void ShieldAbsorb_UsesBlueWhiteFlash_AndPreviewDamageIsIgnored()
    {
        (Character target, CharacterHitFeedback feedback, _, MeshRenderer renderer) = CreateUnitWithVisual("ShieldedTarget", Vector3.zero, maxHp: 100f);
        target.shield = 30f;

        // Preview 피해는 무시되어야 한다
        target.TakeDamage(new DamageInfo(null, target, 10f, DamageFlag.Preview));
        Assert.IsFalse(feedback.IsFlashActive, "Preview 피해에서는 피격 플래시가 발동하지 않아야 합니다.");
        Assert.IsFalse(feedback.IsStaggerActive, "Preview 피해에서는 휘청거림이 발동하지 않아야 합니다.");

        // 실드 완전 흡수 피해
        target.TakeDamage(new DamageInfo(null, target, 12f, DamageFlag.Normal));
        Assert.IsTrue(feedback.IsFlashActive, "실드 흡수 피해 시 청백색 플래시가 활성화되어야 합니다.");
        Assert.AreEqual(CharacterHitFeedback.HitFlashType.ShieldAbsorb, feedback.ActiveFlashType);
        Assert.Greater(feedback.LastAppliedTint.b, feedback.LastAppliedTint.r, "실드 흡수 플래시는 청백색 계열이어야 합니다.");
        Assert.IsTrue(renderer.HasPropertyBlock());
    }

    [Test]
    public void DirectionalStagger_PushesVisualChildAwayFromCaster_WithoutMovingRootTransform()
    {
        Vector3 targetRootPos = new Vector3(1f, 0f, 2f);
        (Character target, CharacterHitFeedback feedback, Transform visual, _) = CreateUnitWithVisual("Target", targetRootPos, maxHp: 100f);
        (Character attacker, _, _, _) = CreateUnitWithVisual("Attacker", new Vector3(1f, 0f, 0f), maxHp: 100f);

        Vector3 restLocalPos = visual.localPosition;
        Quaternion restLocalRot = visual.localRotation;
        Quaternion rootRotBefore = target.transform.rotation;

        target.TakeDamage(attacker, 15f);
        Assert.IsTrue(feedback.IsStaggerActive);
        Assert.AreEqual(CharacterHitFeedback.StaggerMode.DirectionalRecoil, feedback.ActiveStaggerMode);

        // 임팩트 피크 지점 (0.22 * 0.28s ≈ 0.0616s)
        feedback.AdvanceFeedbackForTest(0.06f);
        Assert.Greater(visual.localPosition.z, restLocalPos.z + 0.05f, "공격자(-Z) 반대 방향(+Z)으로 자식 모델이 뒤로 밀려야 합니다.");
        Assert.Greater(Quaternion.Angle(restLocalRot, visual.localRotation), 1f, "자식 모델에 뒤로 젖히는 기울임 회전이 적용되어야 합니다.");
        Assert.AreEqual(targetRootPos, target.transform.position, "루트 Transform 위치는 절대 변경되지 않아야 합니다.");
        Assert.AreEqual(rootRotBefore, target.transform.rotation, "루트 Transform 회전은 휘청거림에 의해 변경되지 않아야 합니다.");

        // 완료 후 원복
        feedback.AdvanceFeedbackForTest(0.30f);
        Assert.IsFalse(feedback.IsStaggerActive);
        Assert.Less(Vector3.Distance(restLocalPos, visual.localPosition), 0.0001f, "종료 후 자식 모델 로컬 좌표가 정확히 원복되어야 합니다.");
        Assert.Less(Quaternion.Angle(restLocalRot, visual.localRotation), 0.01f, "종료 후 자식 모델 로컬 회전이 정확히 원복되어야 합니다.");
    }

    [Test]
    public void UndirectedDamage_AppliesHorizontalShake_WithoutCaster()
    {
        (Character target, CharacterHitFeedback feedback, Transform visual, _) = CreateUnitWithVisual("DotTarget", Vector3.zero, maxHp: 100f);
        Vector3 restLocalPos = visual.localPosition;
        Quaternion restLocalRot = visual.localRotation;

        // 출혈/함정 등 caster == null 피격
        target.TakeDamage(new DamageInfo(null, target, 8f, DamageFlag.HPLoss));
        Assert.IsTrue(feedback.IsStaggerActive);
        Assert.AreEqual(CharacterHitFeedback.StaggerMode.UndirectedShake, feedback.ActiveStaggerMode);

        feedback.AdvanceFeedbackForTest(0.03f);
        Assert.Greater(Mathf.Abs(visual.localPosition.x - restLocalPos.x), 0.01f, "무방향 피격은 로컬 X축 좌우 진동을 적용해야 합니다.");

        feedback.AdvanceFeedbackForTest(0.30f);
        Assert.IsFalse(feedback.IsStaggerActive);
        Assert.Less(Vector3.Distance(restLocalPos, visual.localPosition), 0.0001f);
        Assert.Less(Quaternion.Angle(restLocalRot, visual.localRotation), 0.01f);
    }

    [Test]
    public void RepeatedHits_ResetFromRestPose_WithoutPositionOrRotationDrift()
    {
        (Character target, CharacterHitFeedback feedback, Transform visual, _) = CreateUnitWithVisual("MultiHitTarget", Vector3.zero, maxHp: 100f);
        (Character attacker, _, _, _) = CreateUnitWithVisual("Attacker", new Vector3(0f, 0f, -2f), maxHp: 100f);

        Vector3 initialRestPos = new Vector3(0f, 0.15f, 0f);
        Quaternion initialRestRot = Quaternion.Euler(0f, 15f, 0f);
        visual.localPosition = initialRestPos;
        visual.localRotation = initialRestRot;
        feedback.SetVisualTarget(visual);

        // 1차 피격 후 피크 지점(최대 변위 상태)에서 2차·3차 연타 발생
        target.TakeDamage(attacker, 10f);
        feedback.AdvanceFeedbackForTest(0.06f);
        Assert.Greater(Vector3.Distance(initialRestPos, visual.localPosition), 0.05f);

        target.TakeDamage(attacker, 10f);
        feedback.AdvanceFeedbackForTest(0.06f);

        target.TakeDamage(attacker, 10f);
        feedback.AdvanceFeedbackForTest(0.40f);

        Assert.IsFalse(feedback.IsStaggerActive);
        Assert.Less(Vector3.Distance(initialRestPos, visual.localPosition), 0.0001f, "연속 피격 종료 후 로컬 위치 드리프트가 없어야 합니다.");
        Assert.Less(Quaternion.Angle(initialRestRot, visual.localRotation), 0.01f, "연속 피격 종료 후 로컬 회전 드리프트가 없어야 합니다.");
        Assert.Less(Vector3.Distance(initialRestPos, feedback.RestLocalPosition), 0.0001f, "초기 기준 포즈가 연타 중 덮어씌워지지 않아야 합니다.");
    }

    [Test]
    public void ResetAndDisable_CancelsFeedbackAndRestoresLocalTransformAndPropertyBlock()
    {
        (Character target, CharacterHitFeedback feedback, Transform visual, MeshRenderer renderer) = CreateUnitWithVisual("DisableTarget", Vector3.zero, maxHp: 100f);
        (Character attacker, _, _, _) = CreateUnitWithVisual("Attacker", new Vector3(-2f, 0f, 0f), maxHp: 100f);

        Vector3 restPos = visual.localPosition;
        Quaternion restRot = visual.localRotation;

        target.TakeDamage(attacker, 10f);
        feedback.AdvanceFeedbackForTest(0.06f);
        Assert.IsTrue(feedback.IsFlashActive);
        Assert.IsTrue(feedback.IsStaggerActive);
        Assert.IsTrue(renderer.HasPropertyBlock());

        // OnDisable 시뮬레이션 (비활성화/사망 정리)
        InvokeNonPublicMethod(feedback, "OnDisable");

        Assert.IsFalse(feedback.IsFlashActive);
        Assert.IsFalse(feedback.IsStaggerActive);
        Assert.IsFalse(renderer.HasPropertyBlock(), "OnDisable 시 MaterialPropertyBlock이 정리되어야 합니다.");
        Assert.Less(Vector3.Distance(restPos, visual.localPosition), 0.0001f, "OnDisable 시 로컬 좌표가 원복되어야 합니다.");
        Assert.Less(Quaternion.Angle(restRot, visual.localRotation), 0.01f, "OnDisable 시 로컬 회전이 원복되어야 합니다.");
    }

    [Test]
    public void TargetingHighlight_PreservesAndRestoresAfterHitFlashEnds()
    {
        (Character target, CharacterHitFeedback feedback, _, MeshRenderer renderer) = CreateUnitWithVisual("HighlightedEnemy", Vector3.zero, maxHp: 100f);
        CharacterUIController uiController = target.gameObject.AddComponent<CharacterUIController>();
        InvokeNonPublicMethod(uiController, "Awake");

        // 1. 타깃팅 하이라이트가 켜진 상태에서 피격 발생
        uiController.SetTargetingHighlight(true);
        Assert.IsTrue(uiController.IsTargetingHighlighted);
        Assert.IsTrue(uiController.TargetingHighlighter.IsActive);
        Assert.IsTrue(renderer.HasPropertyBlock());

        Color highlightTintBeforeHit = uiController.TargetingHighlighter.LastAppliedTint;
        MaterialPropertyBlock readBlock = new MaterialPropertyBlock();

        target.TakeDamage(new DamageInfo(null, target, 10f, DamageFlag.Normal));
        Assert.IsTrue(feedback.IsFlashActive);

        // 피격 플래시 중 타깃팅 하이라이트 Tick 호출 시 피격 플래시를 덮어쓰지 않아야 한다
        Color flashTint = feedback.LastAppliedTint;
        uiController.TickTargetingHighlight(0.25f);
        renderer.GetPropertyBlock(readBlock);
        Assert.AreEqual(flashTint.r, readBlock.GetColor("_BaseColor").r, 0.001f, "피격 플래시 중에는 타깃팅 하이라이트가 PropertyBlock을 덮어쓰지 않아야 합니다.");
        Assert.AreEqual(flashTint.g, readBlock.GetColor("_BaseColor").g, 0.001f);

        // 피격 플래시 종료 시 타깃팅 하이라이트가 자동 복원되어야 한다
        feedback.AdvanceFeedbackForTest(0.40f);
        Assert.IsFalse(feedback.IsFlashActive);
        Assert.IsTrue(renderer.HasPropertyBlock(), "피격 플래시 종료 후 활성 타깃팅 하이라이트가 복원되어야 합니다.");
        renderer.GetPropertyBlock(readBlock);
        Assert.AreEqual(highlightTintBeforeHit.r, readBlock.GetColor("_BaseColor").r, 0.001f);
        Assert.AreEqual(highlightTintBeforeHit.g, readBlock.GetColor("_BaseColor").g, 0.001f);
        Assert.AreEqual(highlightTintBeforeHit.b, readBlock.GetColor("_BaseColor").b, 0.001f);

        // 2. 피격 플래시 진행 중 타깃팅 하이라이트가 꺼져도 피격 플래시가 유지되고 종료 시 깔끔하게 해제되어야 한다
        target.TakeDamage(new DamageInfo(null, target, 10f, DamageFlag.Normal));
        Assert.IsTrue(feedback.IsFlashActive);

        uiController.SetTargetingHighlight(false);
        Assert.IsFalse(uiController.IsTargetingHighlighted);
        Assert.IsTrue(renderer.HasPropertyBlock(), "플래시 중 하이라이트 해제 시 진행 중 피격 플래시 블록이 지워지지 않아야 합니다.");

        feedback.AdvanceFeedbackForTest(0.40f);
        Assert.IsFalse(feedback.IsFlashActive);
        Assert.IsFalse(renderer.HasPropertyBlock(), "하이라이트가 꺼진 상태에서 플래시 종료 시 PropertyBlock이 완전히 원복되어야 합니다.");
    }

    private (Character character, CharacterHitFeedback feedback, Transform visual, MeshRenderer renderer) CreateUnitWithVisual(
        string name,
        Vector3 position,
        float maxHp)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position;
        _createdObjects.Add(root);

        GameObject visualObj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        visualObj.name = "CharacterModel";
        visualObj.transform.SetParent(root.transform, false);
        visualObj.transform.localPosition = Vector3.zero;
        visualObj.transform.localRotation = Quaternion.identity;

        MeshRenderer meshRenderer = visualObj.GetComponent<MeshRenderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }
        Material mat = new Material(shader);
        _createdObjects.Add(mat);
        meshRenderer.sharedMaterial = mat;

        Character character = root.AddComponent<Character>();
        character.faction = CharacterFaction.Enemy;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = 100f,
            staminaRegenPerSecond = 20f,
            moveStaminaCost = 4
        });
        InvokeNonPublicMethod(character, "Awake");
        character.curHealth = maxHp;

        CharacterHitFeedback feedback = root.AddComponent<CharacterHitFeedback>();
        InvokeNonPublicMethod(feedback, "Awake");
        InvokeNonPublicMethod(feedback, "OnEnable");

        return (character, feedback, visualObj.transform, meshRenderer);
    }

    private static void InvokeNonPublicMethod(object target, string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, null);
    }
}
