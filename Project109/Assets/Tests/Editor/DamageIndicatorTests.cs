using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

[TestFixture]
public class DamageIndicatorTests
{
    private const string DamageIndicatorPrefabPath = "Assets/Prefab/UI/DamageIndicator.prefab";

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    [Test]
    public void Setup_HoldsOpaqueForPointThreeSeconds_ThenRisesAndFadesInLatePhase()
    {
        (DamageIndicator indicator, TextMeshPro textMesh) = CreateIndicator();
        Vector3 startPos = new Vector3(1.5f, 2.0f, -0.5f);
        int completeCount = 0;

        // 반투명 입력 색상이 들어와도 생성·체류 구간은 완전 불투명(1.0)으로 보정되어야 한다.
        Color translucentInput = new Color(1.0f, 0.3f, 0.2f, 0.35f);
        indicator.Setup("24", translucentInput, 1.0f, startPos, _ => completeCount++);

        Assert.IsTrue(indicator.IsPlaying, "Setup 직후 연출이 활성 상태여야 합니다.");
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Hold, indicator.CurrentPhase);
        Assert.AreEqual(1.0f, indicator.CurrentAlpha, 0.0001f);
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f);
        Assert.AreEqual(startPos, indicator.transform.position);
        Assert.AreEqual("24", textMesh.text);

        // 0.15초 경과 (체류 중간): 제자리 고정, 완전 불투명 유지, 펀치 스케일은 기본 스케일로 수렴
        indicator.AdvanceMotionForTest(0.15f);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Hold, indicator.CurrentPhase);
        Assert.AreEqual(startPos, indicator.transform.position, "0.3초 체류 구간에서는 제자리에 머물러야 합니다.");
        Assert.AreEqual(1.0f, indicator.CurrentAlpha, 0.0001f);
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f);
        Assert.AreEqual(1.0f, indicator.transform.localScale.x, 0.001f);

        // 0.29초 경과 (체류 종료 직전): 여전히 제자리 + 완전 불투명
        indicator.AdvanceMotionForTest(0.14f);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Hold, indicator.CurrentPhase);
        Assert.AreEqual(startPos, indicator.transform.position);
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f);

        // 0.45초 경과 (체류 종료 후 상승 초반): 위로 상승 시작, 아직 페이드아웃 전이므로 알파 1.0 유지
        indicator.AdvanceMotionForTest(0.16f);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.RisingOpaque, indicator.CurrentPhase);
        Assert.Greater(indicator.transform.position.y, startPos.y, "0.3초 체류 이후에는 위로 상승해야 합니다.");
        Assert.AreEqual(startPos.x, indicator.transform.position.x, 0.0001f);
        Assert.AreEqual(startPos.z, indicator.transform.position.z, 0.0001f);
        Assert.AreEqual(1.0f, indicator.CurrentAlpha, 0.0001f, "상승 전반부까지는 완전 불투명을 유지해야 합니다.");
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f);
        float risingEarlyY = indicator.transform.position.y;

        // 0.72초 경과 (상승 후반부): 더 높이 상승하며 페이드아웃 진행
        indicator.AdvanceMotionForTest(0.27f);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.RisingFadeOut, indicator.CurrentPhase);
        Assert.Greater(indicator.transform.position.y, risingEarlyY, "상승 후반부에는 계속 위로 이동해야 합니다.");
        Assert.Less(indicator.CurrentAlpha, 1.0f, "상승 후반부에서 페이드아웃이 진행되어야 합니다.");
        Assert.Greater(indicator.CurrentAlpha, 0.0f);
        Assert.AreEqual(indicator.CurrentAlpha, textMesh.color.a, 0.0001f);
        Assert.AreEqual(0, completeCount);

        // 종료 시점 초과: 완료 콜백 1회 호출 및 비활성화 상태 전환
        indicator.AdvanceMotionForTest(0.25f);
        Assert.IsFalse(indicator.IsPlaying);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Idle, indicator.CurrentPhase);
        Assert.AreEqual(0.0f, indicator.CurrentAlpha, 0.0001f);
        Assert.AreEqual(0.0f, textMesh.color.a, 0.0001f);
        Assert.AreEqual(startPos.y + indicator.RiseDistance, indicator.transform.position.y, 0.001f);
        Assert.AreEqual(1, completeCount, "연출 종료 시 반환 콜백이 정확히 1회 호출되어야 합니다.");
    }

    [Test]
    public void PoolReuse_ResetsAlphaPositionScaleAndCancelsOnDisable()
    {
        (DamageIndicator indicator, TextMeshPro textMesh) = CreateIndicator();
        int firstComplete = 0;
        int secondComplete = 0;

        // 1회차 재생 완료 → 알파 0 및 상승 종료 상태
        indicator.Setup("15", Color.red, 1.0f, Vector3.zero, _ => firstComplete++);
        indicator.AdvanceMotionForTest(indicator.TotalDuration + 0.1f);
        Assert.AreEqual(1, firstComplete);
        Assert.AreEqual(0.0f, textMesh.color.a, 0.0001f);
        Assert.Greater(indicator.transform.position.y, 0.5f);

        // 풀 반환 시뮬레이션(비활성 → 재활성) 후 2회차 재사용
        indicator.gameObject.SetActive(false);
        InvokePrivateLifecycle(indicator, "OnDisable");
        indicator.gameObject.SetActive(true);

        Vector3 secondStart = new Vector3(-2.0f, 1.0f, 3.0f);
        indicator.Setup("+12", Color.green, 0.8f, secondStart, _ => secondComplete++);

        Assert.IsTrue(indicator.IsPlaying);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Hold, indicator.CurrentPhase);
        Assert.AreEqual("+12", textMesh.text);
        Assert.AreEqual(1.0f, indicator.CurrentAlpha, 0.0001f, "풀 재사용 시 알파가 1.0으로 초기화되어야 합니다.");
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f);
        Assert.AreEqual(secondStart, indicator.transform.position, "풀 재사용 시 시작 위치가 초기화되어야 합니다.");
        Assert.GreaterOrEqual(indicator.transform.localScale.x, 0.8f - 0.001f);

        // 진행 도중 비활성화(OnDisable) 시 트윈/콜백이 정리되어 오발화하지 않아야 한다
        indicator.gameObject.SetActive(false);
        InvokePrivateLifecycle(indicator, "OnDisable");
        Assert.IsFalse(indicator.IsPlaying);
        Assert.AreEqual(DamageIndicator.IndicatorPhase.Idle, indicator.CurrentPhase);

        indicator.AdvanceMotionForTest(indicator.TotalDuration + 0.5f);
        Assert.AreEqual(0, secondComplete, "OnDisable로 정리된 인디케이터의 이전 콜백은 호출되지 않아야 합니다.");
    }

    [Test]
    public void DamageIndicatorPrefab_HasOpaqueTextColorAndExpectedHoldDuration()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DamageIndicatorPrefabPath);
        Assert.IsNotNull(prefab, $"프리팹을 찾을 수 없습니다: {DamageIndicatorPrefabPath}");

        DamageIndicator indicator = prefab.GetComponent<DamageIndicator>();
        TextMeshPro textMesh = prefab.GetComponent<TextMeshPro>();

        Assert.IsNotNull(indicator, "DamageIndicator 컴포넌트가 프리팹에 존재해야 합니다.");
        Assert.IsNotNull(textMesh, "TextMeshPro 컴포넌트가 프리팹에 존재해야 합니다.");
        Assert.AreEqual(1.0f, textMesh.color.a, 0.0001f, "프리팹 기본 텍스트 알파는 완전 불투명(1.0)이어야 합니다.");
        Assert.AreEqual(0.3f, indicator.HoldDuration, 0.001f, "기본 제자리 체류 시간은 0.3초여야 합니다.");
    }

    [Test]
    public void ResolveDamageStyle_AppliesEmphasisForBackstabShieldBreakCollisionAndResetsOnReuse()
    {
        EventStructs.DamageInfo backstab = new EventStructs.DamageInfo { hpDamageAmount = 18f, isBackstab = true };
        DamageIndicatorManager.ResolveDamageStyle(in backstab, out string bsText, out Color bsColor, out float bsScale, out bool bsEmp, out float bsPunch);
        Assert.AreEqual("배후! 18", bsText);
        Assert.Greater(bsScale, 1.3f);
        Assert.IsTrue(bsEmp);
        Assert.Greater(bsPunch, 1.4f);
        Assert.Greater(bsColor.g, 0.7f);

        EventStructs.DamageInfo shieldBreak = new EventStructs.DamageInfo { shieldDamageAmount = 5f, hpDamageAmount = 7f, isShieldBroken = true };
        DamageIndicatorManager.ResolveDamageStyle(in shieldBreak, out string brText, out Color brColor, out float brScale, out bool brEmp, out _);
        Assert.AreEqual("파괴! 7", brText);
        Assert.Greater(brScale, 1.2f);
        Assert.IsTrue(brEmp);
        Assert.Greater(brColor.b, 0.9f);

        EventStructs.DamageInfo collision = new EventStructs.DamageInfo { hpDamageAmount = 10f, damageFlags = EventStructs.DamageFlag.Collision };
        DamageIndicatorManager.ResolveDamageStyle(in collision, out string colText, out _, out float colScale, out bool colEmp, out _);
        Assert.AreEqual("충돌! 10", colText);
        Assert.Greater(colScale, 1.15f);
        Assert.IsTrue(colEmp);

        EventStructs.DamageInfo combined = new EventStructs.DamageInfo { hpDamageAmount = 22f, isBackstab = true, isShieldBroken = true };
        DamageIndicatorManager.ResolveDamageStyle(in combined, out string cmbText, out _, out float cmbScale, out bool cmbEmp, out _);
        Assert.AreEqual("배후·파괴! 22", cmbText);
        Assert.Greater(cmbScale, bsScale);
        Assert.IsTrue(cmbEmp);

        EventStructs.DamageInfo blocked = new EventStructs.DamageInfo { shieldDamageAmount = 6f, hpDamageAmount = 0f, isBlocked = true };
        DamageIndicatorManager.ResolveDamageStyle(in blocked, out string blkText, out _, out float blkScale, out bool blkEmp, out _);
        Assert.AreEqual("막음 6", blkText);
        Assert.Less(blkScale, 1.0f);
        Assert.IsFalse(blkEmp);

        // 실드 완전 흡수(HP 피해 0)는 배후·충돌 플래그가 함께 있어도 강조 표기("배후! 0") 대신 막음 처리 우선
        EventStructs.DamageInfo blockedBackstab = new EventStructs.DamageInfo { shieldDamageAmount = 12f, hpDamageAmount = 0f, isBlocked = true, isBackstab = true, damageFlags = EventStructs.DamageFlag.Collision };
        DamageIndicatorManager.ResolveDamageStyle(in blockedBackstab, out string blkBsText, out _, out float blkBsScale, out bool blkBsEmp, out _);
        Assert.AreEqual("막음 12", blkBsText);
        Assert.Less(blkBsScale, 1.0f);
        Assert.IsFalse(blkBsEmp);

        // 풀 재사용 시 강조(Bold/펀치 배수)가 일반 타격으로 깔끔하게 초기화되는지 검증
        (DamageIndicator indicator, TextMeshPro textMesh) = CreateIndicator();
        FontStyles defaultStyle = textMesh.fontStyle;
        indicator.Setup(bsText, bsColor, bsScale, Vector3.zero, null, emphasized: bsEmp, punchScaleOverride: bsPunch);
        Assert.IsTrue(indicator.IsEmphasized);
        Assert.IsTrue((textMesh.fontStyle & FontStyles.Bold) == FontStyles.Bold);
        Assert.AreEqual(bsPunch, indicator.ActivePunchScaleMultiplier, 0.001f);

        indicator.Setup("9", Color.red, 1.0f, Vector3.zero, null);
        Assert.IsFalse(indicator.IsEmphasized);
        Assert.AreEqual(defaultStyle, textMesh.fontStyle);
        Assert.AreEqual(1.25f, indicator.ActivePunchScaleMultiplier, 0.001f);
    }

    [Test]
    public void DamageIndicatorManager_OnDisable_RecallsActiveIndicatorsAndSkipsDestroyedPoolEntries()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DamageIndicatorPrefabPath);
        Assert.IsNotNull(prefab, $"프리팹을 찾을 수 없습니다: {DamageIndicatorPrefabPath}");
        DamageIndicator indicatorPrefab = prefab.GetComponent<DamageIndicator>();
        Assert.IsNotNull(indicatorPrefab);

        GameObject managerGo = new GameObject("TestDamageIndicatorManager");
        _createdObjects.Add(managerGo);
        DamageIndicatorManager manager = managerGo.AddComponent<DamageIndicatorManager>();

        FieldInfo prefabField = typeof(DamageIndicatorManager).GetField("_indicatorPrefab", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo defaultSizeField = typeof(DamageIndicatorManager).GetField("_defaultPoolSize", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(prefabField);
        Assert.IsNotNull(defaultSizeField);
        prefabField.SetValue(manager, indicatorPrefab);
        defaultSizeField.SetValue(manager, 2);

        InvokeManagerLifecycle(manager, "Awake");
        Assert.AreEqual(0, manager.ActiveIndicatorCount);

        // 1. 데미지 + 힐 인디케이터 2개 활성 상태에서 매니저 비활성화(OnDisable) 시 즉시 풀 일괄 회수
        EventStructs.DamageInfo dmgInfo = new EventStructs.DamageInfo { hpDamageAmount = 14f };
        manager.ShowIndicator(Vector3.zero, in dmgInfo);
        manager.ShowHealIndicator(Vector3.one, 8f);
        Assert.AreEqual(2, manager.ActiveIndicatorCount);

        DamageIndicator[] spawned = managerGo.GetComponentsInChildren<DamageIndicator>(true);
        int activeBeforeDisable = 0;
        for (int i = 0; i < spawned.Length; i++)
        {
            if (spawned[i].gameObject.activeSelf) activeBeforeDisable++;
        }
        Assert.AreEqual(2, activeBeforeDisable, "표시 중인 2개의 인디케이터가 활성 상태여야 합니다.");

        managerGo.SetActive(false);
        InvokeManagerLifecycle(manager, "OnDisable");

        Assert.AreEqual(0, manager.ActiveIndicatorCount, "OnDisable() 시 모든 활성 인디케이터가 추적 목록에서 비워지고 풀로 회수되어야 합니다.");
        for (int i = 0; i < spawned.Length; i++)
        {
            Assert.IsFalse(spawned[i].gameObject.activeSelf, "OnDisable() 이후 모든 자식 인디케이터는 비활성화되어야 합니다.");
            Assert.IsFalse(spawned[i].IsPlaying);
            Assert.AreEqual(DamageIndicator.IndicatorPhase.Idle, spawned[i].CurrentPhase);
        }

        // 2. 재활성화 후에도 이전 인디케이터가 공중에 고착되어 재노출되지 않아야 함
        managerGo.SetActive(true);
        for (int i = 0; i < spawned.Length; i++)
        {
            Assert.IsFalse(spawned[i].gameObject.activeSelf, "재활성화 직후 이전에 회수된 인디케이터가 공중에 다시 나타나면 안 됩니다.");
        }

        // 3. 풀 내부 엔트리가 외부 파괴되어 Fake Null이 되어도 건너뛰고 정상 인스턴스를 생성/반환해야 함
        for (int i = 0; i < spawned.Length; i++)
        {
            UnityEngine.Object.DestroyImmediate(spawned[i].gameObject);
        }

        manager.ShowIndicator(Vector3.zero, in dmgInfo);
        Assert.AreEqual(1, manager.ActiveIndicatorCount, "파괴된 Fake Null 풀 엔트리를 건너뛰고 신규 인디케이터를 정상 표시해야 합니다.");

        DamageIndicator recovered = managerGo.GetComponentInChildren<DamageIndicator>(false);
        Assert.IsNotNull(recovered);
        Assert.IsTrue(recovered.IsPlaying);

        // 4. 정상 완료 및 중복 완료 콜백 호출 시에도 예외 없이 안전하게 1회만 반환되어야 함
        recovered.AdvanceMotionForTest(recovered.TotalDuration + 0.1f);
        Assert.AreEqual(0, manager.ActiveIndicatorCount);
        Assert.IsFalse(recovered.gameObject.activeSelf);
        Assert.DoesNotThrow(() => manager.RecallAllActiveIndicators());
    }

    private (DamageIndicator indicator, TextMeshPro textMesh) CreateIndicator()
    {
        GameObject go = new GameObject("TestDamageIndicator");
        _createdObjects.Add(go);

        TextMeshPro textMesh = go.AddComponent<TextMeshPro>();
        DamageIndicator indicator = go.AddComponent<DamageIndicator>();

        FieldInfo textField = typeof(DamageIndicator).GetField("_textMesh", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(textField, "_textMesh 직렬화 필드를 찾을 수 없습니다.");
        textField.SetValue(indicator, textMesh);

        InvokePrivateLifecycle(indicator, "Awake");

        return (indicator, textMesh);
    }

    private static void InvokePrivateLifecycle(DamageIndicator indicator, string methodName)
    {
        MethodInfo method = typeof(DamageIndicator).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(indicator, null);
    }

    private static void InvokeManagerLifecycle(DamageIndicatorManager manager, string methodName)
    {
        MethodInfo method = typeof(DamageIndicatorManager).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(manager, null);
    }
}
