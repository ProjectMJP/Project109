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
}
