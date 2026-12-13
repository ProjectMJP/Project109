using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [122-3] 구형 UI 패널 공통 스타일(다크 슬레이트 &amp; 골드, 8px 여백 그리드, 0.18s 모달 열림 모션)
/// 일괄 리뉴얼 정합성을 검증하는 EditMode 테스트입니다.
/// </summary>
public class LegacyUIPanelsRenewalTests
{
    private readonly List<GameObject> _createdObjects = new List<GameObject>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }

        _createdObjects.Clear();
    }

    [Test]
    public void AllLegacyUIPrefabs_ExistHaveNoMissingScriptsAndNoNestedCanvas()
    {
        string[] paths = ApplyLegacyUIStyleRenewal.TargetPrefabPaths;
        Assert.GreaterOrEqual(paths.Length, 18, "전수 조사 대상 구형 UI 프리팹 수가 예상보다 적습니다.");

        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, $"프리팹을 로드할 수 없습니다: {path}");

            int missingCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(prefab);
            Assert.AreEqual(0, missingCount, $"루트에 Missing Script가 존재합니다: {path}");

            Transform[] allTransforms = prefab.GetComponentsInChildren<Transform>(true);
            for (int t = 0; t < allTransforms.Length; t++)
            {
                int childMissing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(allTransforms[t].gameObject);
                Assert.AreEqual(0, childMissing, $"자식({allTransforms[t].name})에 Missing Script가 존재합니다: {path}");
            }

            Canvas rootCanvas = prefab.GetComponent<Canvas>();
            Assert.IsNull(rootCanvas, $"UI 프리팹 루트에 중첩 Canvas가 부착되어 있습니다: {path}");
        }
    }

    [Test]
    public void AllLegacyUIPrefabs_ApplyCommonStyleComponentsAnd8pxLayoutGrid()
    {
        string[] paths = ApplyLegacyUIStyleRenewal.TargetPrefabPaths;

        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, $"프리팹 로드 실패: {path}");

            bool hasStyledAny =
                prefab.GetComponentsInChildren<UIStyledPanelSurface>(true).Length > 0 ||
                prefab.GetComponentsInChildren<UIStyledButton>(true).Length > 0 ||
                prefab.GetComponentsInChildren<UIStyledText>(true).Length > 0;

            Assert.IsTrue(hasStyledAny, $"공통 스타일 컴포넌트(UIStyled*)가 하나도 적용되지 않았습니다: {path}");

            HorizontalOrVerticalLayoutGroup[] hvLayouts = prefab.GetComponentsInChildren<HorizontalOrVerticalLayoutGroup>(true);
            for (int l = 0; l < hvLayouts.Length; l++)
            {
                HorizontalOrVerticalLayoutGroup layout = hvLayouts[l];
                if (IsInsideExcludedSubWidget(layout.transform, prefab.transform))
                {
                    continue;
                }

                AssertPaddingMultipleOf8(layout.padding, path, layout.name);
                Assert.IsTrue(
                    UIStyleTokens.IsGridMultiple(layout.spacing),
                    $"[{path}] {layout.name}.spacing={layout.spacing}이(가) 8px 배수가 아닙니다.");
            }

            GridLayoutGroup[] gridLayouts = prefab.GetComponentsInChildren<GridLayoutGroup>(true);
            for (int g = 0; g < gridLayouts.Length; g++)
            {
                GridLayoutGroup grid = gridLayouts[g];
                if (IsInsideExcludedSubWidget(grid.transform, prefab.transform))
                {
                    continue;
                }

                AssertPaddingMultipleOf8(grid.padding, path, grid.name);
                Assert.IsTrue(
                    UIStyleTokens.IsGridMultiple(grid.spacing.x) && UIStyleTokens.IsGridMultiple(grid.spacing.y),
                    $"[{path}] {grid.name}.spacing={grid.spacing}이(가) 8px 배수가 아닙니다.");
            }
        }
    }

    [Test]
    public void ModalLegacyPanels_EnableStandardOpenMotionWithValidTargets()
    {
        string[] paths = ApplyLegacyUIStyleRenewal.TargetPrefabPaths;

        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, $"프리팹 로드 실패: {path}");

            UIPanelBase panel = prefab.GetComponent<UIPanelBase>();
            if (panel == null || prefab.GetComponent<TopHUDPanel>() != null)
            {
                continue;
            }

            Assert.IsTrue(panel.PlayStandardOpenMotion, $"모달 패널에 공통 열림 모션(0.18s)이 활성화되지 않았습니다: {path}");
            Assert.IsNotNull(panel.MotionCanvasGroup, $"모달 패널에 motionCanvasGroup이 바인딩되지 않았습니다: {path}");
            Assert.IsNotNull(panel.MotionTargetRect, $"모달 패널에 motionTargetRect가 바인딩되지 않았습니다: {path}");
        }
    }

    [Test]
    public void UIPanelBase_StandardOpenAndClose_RestoresAlphaAndScaleSafely()
    {
        GameObject confirmPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/ConfirmDialog.prefab");
        Assert.IsNotNull(confirmPrefab, "ConfirmDialog.prefab을 찾을 수 없습니다.");

        GameObject instance = Object.Instantiate(confirmPrefab);
        _createdObjects.Add(instance);

        UIDialogPanel dialog = instance.GetComponent<UIDialogPanel>();
        Assert.IsNotNull(dialog);
        Assert.IsTrue(dialog.PlayStandardOpenMotion);

        dialog.OnOpen();
        Assert.AreEqual(1f, dialog.MotionCanvasGroup.alpha, 0.001f);
        Assert.AreEqual(Vector3.one, dialog.MotionTargetRect.localScale);

        dialog.OnClose();
        Assert.AreEqual(1f, dialog.MotionCanvasGroup.alpha, 0.001f);
        Assert.AreEqual(Vector3.one, dialog.MotionTargetRect.localScale);
    }

    [Test]
    public void StaggerItemPrefabs_HaveStaticCanvasGroup()
    {
        string[] staggerPaths = new[]
        {
            "Assets/Prefab/UI/Reward/RewardItem.prefab",
            "Assets/Prefab/UI/Relic/RelicCompendiumItem.prefab",
            "Assets/Prefab/UI/Card/MasteryChoice.prefab"
        };

        for (int i = 0; i < staggerPaths.Length; i++)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(staggerPaths[i]);
            Assert.IsNotNull(prefab, $"프리팹 로드 실패: {staggerPaths[i]}");
            Assert.IsNotNull(prefab.GetComponent<CanvasGroup>(), $"순차 등장(0.05s) 대상 프리팹에 정적 CanvasGroup이 누락되었습니다: {staggerPaths[i]}");
        }
    }

    private static void AssertPaddingMultipleOf8(RectOffset padding, string path, string layoutName)
    {
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(padding.left), $"[{path}] {layoutName}.padding.left={padding.left}이(가) 8px 배수가 아닙니다.");
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(padding.right), $"[{path}] {layoutName}.padding.right={padding.right}이(가) 8px 배수가 아닙니다.");
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(padding.top), $"[{path}] {layoutName}.padding.top={padding.top}이(가) 8px 배수가 아닙니다.");
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(padding.bottom), $"[{path}] {layoutName}.padding.bottom={padding.bottom}이(가) 8px 배수가 아닙니다.");
    }

    private static bool IsInsideExcludedSubWidget(Transform tf, Transform root)
    {
        Transform cur = tf;
        while (cur != null && cur != root)
        {
            if (cur.GetComponent<CardUI>() != null ||
                cur.GetComponent<RelicUI>() != null ||
                cur.GetComponent<ExploreNodeUI>() != null ||
                cur.GetComponent<ShopSlotOverlayUI>() != null)
            {
                return true;
            }

            cur = cur.parent;
        }

        return false;
    }
}
