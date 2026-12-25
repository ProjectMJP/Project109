using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// [169] UI 해상도 스케일링(1920x1080, Match=0.5), SafeAreaFitter,
/// 7종 프리팹 하단 안전 영역·공용 슬롯 규격, PauseMenuPanel 해상도별 클램핑(720p/1080p/21:9),
/// CardUI 드래그 폴백 스케일 보정 및 전투 HUD 극소 폰트 상향을 검증하는 EditMode 테스트입니다.
/// </summary>
[TestFixture]
public class UIScalingSafeAreaAndLayoutTests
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
    public void ScreenCanvases_UseUnifiedScaleWithScreenSize1920x1080_MatchHalf()
    {
        GameObject uiManagerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        Assert.IsNotNull(uiManagerPrefab);
        UIManager uiManager = uiManagerPrefab.GetComponent<UIManager>();
        Assert.IsNotNull(uiManager);

        AssertCanvasScaler(uiManager.normalUILayer, "UIManager/NormalUILayer");
        AssertCanvasScaler(uiManager.topUILayer, "UIManager/TopUILayer");
        AssertCanvasScaler(uiManager.popupUILayer, "UIManager/PopupUILayer");

        GameObject fadePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/FadeCanvas.prefab");
        Assert.IsNotNull(fadePrefab);
        AssertCanvasScaler(fadePrefab.GetComponent<Canvas>(), "FadeCanvas");

        Scene prevScene = SceneManager.GetActiveScene();
        Scene menuScene = EditorSceneManager.OpenScene("Assets/Scenes/Release/MainMenu.unity", OpenSceneMode.Additive);
        try
        {
            bool foundCanvas = false;
            GameObject[] roots = menuScene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                Canvas[] canvases = roots[i].GetComponentsInChildren<Canvas>(true);
                for (int c = 0; c < canvases.Length; c++)
                {
                    if (canvases[c].renderMode != RenderMode.WorldSpace)
                    {
                        AssertCanvasScaler(canvases[c], $"Release/MainMenu/{canvases[c].name}");
                        foundCanvas = true;
                    }
                }
            }
            Assert.IsTrue(foundCanvas, "Release/MainMenu.unity에 스크린 Canvas가 존재해야 합니다.");
        }
        finally
        {
            if (menuScene.IsValid() && menuScene.isLoaded)
            {
                EditorSceneManager.CloseScene(menuScene, true);
            }
            if (prevScene.IsValid() && prevScene.isLoaded)
            {
                SceneManager.SetActiveScene(prevScene);
            }
        }
    }

    [Test]
    public void SafeAreaFitter_AppliesNormalizedAnchors_GuardsZeroScreen_AndWiredInUIManager()
    {
        GameObject go = new GameObject("TestSafeArea", typeof(RectTransform), typeof(SafeAreaFitter));
        _createdObjects.Add(go);
        RectTransform rt = go.GetComponent<RectTransform>();
        SafeAreaFitter fitter = go.GetComponent<SafeAreaFitter>();

        fitter.ApplySafeArea(new Rect(100f, 50f, 1720f, 980f), 1920, 1080);
        Assert.AreEqual(100f / 1920f, rt.anchorMin.x, 0.0001f);
        Assert.AreEqual(50f / 1080f, rt.anchorMin.y, 0.0001f);
        Assert.AreEqual(1820f / 1920f, rt.anchorMax.x, 0.0001f);
        Assert.AreEqual(1030f / 1080f, rt.anchorMax.y, 0.0001f);
        Assert.AreEqual(Vector2.zero, rt.offsetMin);
        Assert.AreEqual(Vector2.zero, rt.offsetMax);

        // 0 해상도 가드 (이전 유효 앵커 유지)
        Vector2 prevMin = rt.anchorMin;
        fitter.ApplySafeArea(new Rect(0f, 0f, 0f, 0f), 0, 0);
        Assert.AreEqual(prevMin, rt.anchorMin);

        // UIManager.prefab 3개 SafeAreaContainer 바인딩 및 TooltipContainer 최상단 sibling 검증
        GameObject uiManagerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        UIManager uiManager = uiManagerPrefab.GetComponent<UIManager>();
        Assert.IsNotNull(uiManager.normalSafeAreaRoot);
        Assert.IsNotNull(uiManager.topSafeAreaRoot);
        Assert.IsNotNull(uiManager.popupSafeAreaRoot);
        Assert.IsNotNull(uiManager.normalSafeAreaRoot.GetComponent<SafeAreaFitter>());
        Assert.IsNotNull(uiManager.topSafeAreaRoot.GetComponent<SafeAreaFitter>());
        Assert.IsNotNull(uiManager.popupSafeAreaRoot.GetComponent<SafeAreaFitter>());

        Transform tooltip = uiManager.popupUILayer.transform.Find("TooltipContainer");
        Assert.IsNotNull(tooltip);
        Assert.Greater(tooltip.GetSiblingIndex(), uiManager.popupSafeAreaRoot.GetSiblingIndex());

        // InitializeLayers 호출 전 폴백 경로에서도 SafeAreaRoot를 우선 반환하는지 검증
        GameObject uiMgrInstanceGo = Object.Instantiate(uiManagerPrefab);
        _createdObjects.Add(uiMgrInstanceGo);
        UIManager uiMgrInstance = uiMgrInstanceGo.GetComponent<UIManager>();
        Assert.AreSame(uiMgrInstance.normalSafeAreaRoot, uiMgrInstance.GetLayerContainer(UILayerType.Normal));
        Assert.AreSame(uiMgrInstance.topSafeAreaRoot, uiMgrInstance.GetLayerContainer(UILayerType.Top));
        Assert.AreSame(uiMgrInstance.popupSafeAreaRoot, uiMgrInstance.GetLayerContainer(UILayerType.Popup));
    }

    [Test]
    public void SafeAreaFitter_UnderLiveCanvas_DoesNotClobberCustomSafeAreaOnDimensionChange()
    {
        GameObject canvasGo = new GameObject("TestLiveSafeAreaCanvas", typeof(RectTransform), typeof(Canvas));
        _createdObjects.Add(canvasGo);
        RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
        canvasRt.sizeDelta = new Vector2(1920f, 1080f);

        GameObject fitterGo = new GameObject("SafeAreaChild", typeof(RectTransform), typeof(SafeAreaFitter));
        _createdObjects.Add(fitterGo);
        fitterGo.transform.SetParent(canvasGo.transform, false);

        RectTransform rt = fitterGo.GetComponent<RectTransform>();
        SafeAreaFitter fitter = fitterGo.GetComponent<SafeAreaFitter>();

        Rect customSafeArea = new Rect(120f, 44f, 1680f, 992f);
        fitter.ApplySafeArea(customSafeArea, 1920, 1080);

        Assert.AreEqual(120f / 1920f, rt.anchorMin.x, 0.0001f);
        Assert.AreEqual(44f / 1080f, rt.anchorMin.y, 0.0001f);
        Assert.AreEqual(1800f / 1920f, rt.anchorMax.x, 0.0001f);
        Assert.AreEqual(1036f / 1080f, rt.anchorMax.y, 0.0001f);
        Assert.AreEqual(customSafeArea, fitter.LastAppliedSafeArea);
    }

    [Test]
    public void TargetPrefabs_SatisfyBottomSafeArea_ClampedScroll_AndContentBottomPadding()
    {
        string[] bottomSlotPrefabs =
        {
            "Assets/Prefab/UI/Card/CardDeckCanvas.prefab",
            "Assets/Prefab/UI/Card/EraseCardDeckCanvas.prefab",
            "Assets/Prefab/UI/Reward/RewardCardListCanvas.prefab"
        };

        foreach (string path in bottomSlotPrefabs)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            Transform cardList = FindChildRecursive(prefab.transform, "CardList");
            Assert.IsNotNull(cardList, $"{path}/CardList");
            RectTransform listRt = cardList.GetComponent<RectTransform>();
            Assert.GreaterOrEqual(listRt.offsetMin.y, UIStyleTokens.BottomSafeAreaMinOffset, $"{path} CardList.offsetMin.y");

            ScrollRect sr = cardList.GetComponent<ScrollRect>();
            Assert.IsNotNull(sr, $"{path} ScrollRect");
            Assert.AreEqual(ScrollRect.MovementType.Clamped, sr.movementType, $"{path} must use Clamped");
            Assert.IsNotNull(sr.content);
            LayoutGroup lg = sr.content.GetComponent<LayoutGroup>();
            Assert.IsNotNull(lg);
            Assert.GreaterOrEqual(lg.padding.bottom, UIStyleTokens.ScrollContentMinBottomPadding, $"{path} Content.padding.bottom");

            if (path.Contains("EraseCardDeckCanvas") || path.Contains("RewardCardListCanvas"))
            {
                Assert.AreEqual(new Vector2(0.5f, 1f), sr.content.anchorMin, $"{path} Content.anchorMin must be top-center");
                Assert.AreEqual(new Vector2(0.5f, 1f), sr.content.anchorMax, $"{path} Content.anchorMax must be top-center");

                Transform footerBox = prefab.transform.Find("PromptFooterBox");
                Assert.IsNotNull(footerBox, $"{path}/PromptFooterBox missing");
                Assert.AreEqual(prefab.layer, footerBox.gameObject.layer, $"{path}/PromptFooterBox layer mismatch");
                Assert.IsNotNull(footerBox.GetComponent<Outline>(), $"{path}/PromptFooterBox Outline missing");
                UIStyledPanelSurface footerSurface = footerBox.GetComponent<UIStyledPanelSurface>();
                Assert.IsNotNull(footerSurface, $"{path}/PromptFooterBox UIStyledPanelSurface missing");
                SerializedObject footerSo = new SerializedObject(footerSurface);
                Assert.IsNotNull(footerSo.FindProperty("borderOutline").objectReferenceValue, $"{path}/PromptFooterBox borderOutline not bound");

                Transform cancelBtn = FindChildRecursive(prefab.transform, "CancelButton");
                Assert.IsNotNull(cancelBtn, $"{path}/CancelButton missing");
                Assert.IsNotNull(cancelBtn.GetComponent<Outline>(), $"{path}/CancelButton Outline missing");
                Assert.IsNotNull(cancelBtn.GetComponent<UIButtonSoundEmitter>(), $"{path}/CancelButton UIButtonSoundEmitter missing");
                UIStyledButton styledBtn = cancelBtn.GetComponent<UIStyledButton>();
                Assert.IsNotNull(styledBtn, $"{path}/CancelButton UIStyledButton missing");
                SerializedObject btnSo = new SerializedObject(styledBtn);
                Assert.IsNotNull(btnSo.FindProperty("borderOutline").objectReferenceValue, $"{path}/CancelButton borderOutline not bound");
            }
        }

        string[] scrollOnlyPrefabs =
        {
            "Assets/Prefab/UI/NPC/Map/ExploreMap.prefab",
            "Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab",
            "Assets/Prefab/UI/PauseMenuPanel.prefab",
            "Assets/Prefab/UI/StarterKitShowcasePanel.prefab"
        };

        foreach (string path in scrollOnlyPrefabs)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            ScrollRect[] scrolls = prefab.GetComponentsInChildren<ScrollRect>(true);
            Assert.Greater(scrolls.Length, 0, path);
            foreach (ScrollRect sr in scrolls)
            {
                Assert.AreEqual(ScrollRect.MovementType.Clamped, sr.movementType, $"{path}/{sr.name} must use Clamped");
                if (sr.content != null)
                {
                    LayoutGroup lg = sr.content.GetComponent<LayoutGroup>();
                    if (lg != null)
                    {
                        Assert.GreaterOrEqual(lg.padding.bottom, UIStyleTokens.ScrollContentMinBottomPadding, $"{path}/{sr.name} Content.padding.bottom");
                    }
                }
            }
        }
    }

    [Test]
    public void PauseMenuPanel_ClampsWindowSize_Across720p_1080p_And21x9()
    {
        GameObject parentGo = new GameObject("TestParent", typeof(RectTransform));
        _createdObjects.Add(parentGo);
        RectTransform parentRt = parentGo.GetComponent<RectTransform>();

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/PauseMenuPanel.prefab");
        Assert.IsNotNull(prefab);
        GameObject pauseGo = Object.Instantiate(prefab, parentGo.transform, false);
        _createdObjects.Add(pauseGo);
        PauseMenuPanel panel = pauseGo.GetComponent<PauseMenuPanel>();
        RectTransform frame = typeof(PauseMenuPanel).GetField("windowFrameRect", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel) as RectTransform;
        Assert.IsNotNull(frame);

        MethodInfo applyClamped = typeof(PauseMenuPanel).GetMethod("ApplyClampedWindowSize", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(applyClamped);

        Vector2[] testCanvasSizes =
        {
            new Vector2(1280f, 720f),
            new Vector2(1920f, 1080f),
            new Vector2(2560f, 1080f)
        };

        foreach (Vector2 size in testCanvasSizes)
        {
            parentRt.sizeDelta = size;
            applyClamped.Invoke(panel, new object[] { new Vector2(1420f, 840f) });
            Assert.LessOrEqual(frame.sizeDelta.x, size.x - 48f + 0.01f, $"Canvas {size} width clipped");
            Assert.LessOrEqual(frame.sizeDelta.y, size.y - 48f + 0.01f, $"Canvas {size} height clipped");
        }
    }

    [Test]
    public void CardUI_DragFallback_DividesScreenPositionByRootCanvasScaleFactor()
    {
        GameObject canvasGo = new GameObject("TestScaleCanvas", typeof(RectTransform), typeof(Canvas));
        _createdObjects.Add(canvasGo);
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.scaleFactor = 2f;

        GameObject cardGo = new GameObject("TestCard", typeof(RectTransform), typeof(CardUI));
        _createdObjects.Add(cardGo);
        RectTransform rt = cardGo.GetComponent<RectTransform>();
        CardUI cardUI = cardGo.GetComponent<CardUI>();

        typeof(CardUI).GetField("_isDragging", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cardUI, true);
        typeof(CardUI).GetField("_dragCanceled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cardUI, false);
        typeof(CardUI).GetField("_cachedRootCanvas", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cardUI, canvas);
        typeof(CardUI).GetField("_rectTransform", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cardUI, rt);

        PointerEventData data = new PointerEventData(null)
        {
            position = new Vector2(600f, 400f)
        };

        cardUI.OnDrag(data);
        Assert.AreEqual(300f, rt.anchoredPosition.x, 0.01f);
        Assert.AreEqual(200f, rt.anchoredPosition.y, 0.01f);
    }

    [Test]
    public void CombatHudAndShopOverlays_HaveMinimumReadableFontSize()
    {
        string[] targetPrefabs =
        {
            "Assets/Prefab/UI/Battle/BattleTimelineSlotUI.prefab",
            "Assets/Prefab/UI/Battle/BattleSideUnitCardUI.prefab",
            "Assets/Prefab/UI/Battle/BattleUIPanel.prefab",
            "Assets/Prefab/UI/TopHUDPanel.prefab",
            "Assets/Prefab/UI/NPC/ShopUI/ShopCardSlotOverlay.prefab",
            "Assets/Prefab/UI/NPC/ShopUI/ShopRelicSlotOverlay.prefab"
        };

        foreach (string path in targetPrefabs)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            TMP_Text[] texts = prefab.GetComponentsInChildren<TMP_Text>(true);
            foreach (TMP_Text tmp in texts)
            {
                if (path.Contains("BattleUIPanel") && !tmp.name.Equals("KeyText")) continue;
                if (path.Contains("TopHUDPanel") && !tmp.transform.parent.name.Equals("SpeedToggleButton")) continue;
                Assert.GreaterOrEqual(tmp.fontSize, UIStyleTokens.MinReadableFontSize, $"{path}/{tmp.name} fontSize too small");
                SerializedObject tmpSo = new SerializedObject(tmp);
                SerializedProperty baseProp = tmpSo.FindProperty("m_fontSizeBase");
                if (baseProp != null)
                {
                    Assert.GreaterOrEqual(baseProp.floatValue, UIStyleTokens.MinReadableFontSize, $"{path}/{tmp.name} m_fontSizeBase too small");
                }
                if (tmp.enableAutoSizing)
                {
                    Assert.GreaterOrEqual(tmp.fontSizeMin, 12f, $"{path}/{tmp.name} fontSizeMin too small");
                }
            }
        }
    }

    [Test]
    public void CombatHudPrefabs_ContainerAndLayoutElementDimensions_FitEnlargedChildren()
    {
        // 1. BattleSideUnitCardUI & BattleSideUnitHUDPanel 치수 불변식
        GameObject sideCardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleSideUnitCardUI.prefab");
        Assert.IsNotNull(sideCardPrefab);
        RectTransform sideCardRt = sideCardPrefab.GetComponent<RectTransform>();
        LayoutElement sideCardLe = sideCardPrefab.GetComponent<LayoutElement>();
        Assert.IsNotNull(sideCardRt);
        Assert.IsNotNull(sideCardLe);
        Assert.GreaterOrEqual(sideCardRt.sizeDelta.x, 280f);
        Assert.GreaterOrEqual(sideCardRt.sizeDelta.y, 108f);
        Assert.GreaterOrEqual(sideCardLe.preferredWidth, 280f);
        Assert.GreaterOrEqual(sideCardLe.minHeight, 108f);
        Assert.GreaterOrEqual(sideCardLe.preferredHeight, 108f);

        Transform topBox = FindChildRecursive(sideCardPrefab.transform, "TopBox");
        Assert.IsNotNull(topBox);
        RectTransform topBoxRt = topBox.GetComponent<RectTransform>();
        LayoutElement topBoxLe = topBox.GetComponent<LayoutElement>();
        Assert.GreaterOrEqual(topBoxRt.sizeDelta.y, 66f);
        Assert.GreaterOrEqual(topBoxLe.minHeight, 66f);
        Assert.GreaterOrEqual(topBoxLe.preferredHeight, 66f);

        Transform infoCol = FindChildRecursive(sideCardPrefab.transform, "InfoColumn");
        Transform nameRow = FindChildRecursive(sideCardPrefab.transform, "NameRow");
        Transform hpGauge = FindChildRecursive(sideCardPrefab.transform, "HealthGauge");
        Transform spGauge = FindChildRecursive(sideCardPrefab.transform, "StaminaGauge");
        Assert.IsNotNull(infoCol);
        Assert.IsNotNull(nameRow);
        Assert.IsNotNull(hpGauge);
        Assert.IsNotNull(spGauge);
        VerticalLayoutGroup infoVlg = infoCol.GetComponent<VerticalLayoutGroup>();
        float infoRequiredHeight = nameRow.GetComponent<RectTransform>().sizeDelta.y
            + hpGauge.GetComponent<RectTransform>().sizeDelta.y
            + spGauge.GetComponent<RectTransform>().sizeDelta.y
            + (infoVlg != null ? infoVlg.spacing * 2f : 0f);
        Assert.LessOrEqual(infoRequiredHeight, topBoxLe.preferredHeight + 0.01f, "InfoColumn이 TopBox 높이를 초과합니다.");

        GameObject sideHudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleSideUnitHUDPanel.prefab");
        Assert.IsNotNull(sideHudPrefab);
        Transform leftContainerTr = sideHudPrefab.transform.Find("LeftPlayerContainer");
        Transform rightContainerTr = sideHudPrefab.transform.Find("RightEnemyContainer");
        Assert.IsNotNull(leftContainerTr);
        Assert.IsNotNull(rightContainerTr);
        RectTransform leftContainer = leftContainerTr.GetComponent<RectTransform>();
        RectTransform rightContainer = rightContainerTr.GetComponent<RectTransform>();
        Assert.IsNotNull(leftContainer);
        Assert.IsNotNull(rightContainer);
        Assert.GreaterOrEqual(leftContainer.sizeDelta.x, sideCardLe.preferredWidth);
        Assert.GreaterOrEqual(rightContainer.sizeDelta.x, sideCardLe.preferredWidth);

        // 2. BattleTimelineSlotUI & BattleTimelinePanel 치수 불변식
        GameObject slotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelineSlotUI.prefab");
        GameObject timelinePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelinePanel.prefab");
        Assert.IsNotNull(slotPrefab);
        Assert.IsNotNull(timelinePrefab);

        RectTransform slotRt = slotPrefab.GetComponent<RectTransform>();
        RectTransform timelineRt = timelinePrefab.GetComponent<RectTransform>();
        Transform slotContainerTr = timelinePrefab.transform.Find("SlotContainer");
        Assert.IsNotNull(slotContainerTr);
        RectTransform slotContainerRt = slotContainerTr.GetComponent<RectTransform>();

        float slotContainerHeight = timelineRt.sizeDelta.y + slotContainerRt.sizeDelta.y;
        Assert.GreaterOrEqual(timelineRt.sizeDelta.y, 96f, "BattleTimelinePanel 높이가 96px 이상이어야 합니다.");
        Assert.GreaterOrEqual(slotContainerHeight, slotRt.sizeDelta.y, "SlotContainer 높이가 슬롯 높이 이상이어야 합니다.");

        BattleTimelinePanel timelinePanel = timelinePrefab.GetComponent<BattleTimelinePanel>();
        Assert.IsNotNull(timelinePanel);
        SerializedObject timelineSo = new SerializedObject(timelinePanel);
        float slotSpacing = timelineSo.FindProperty("slotSpacing").floatValue;
        Assert.GreaterOrEqual(slotSpacing, 84f, "BattleTimelinePanel.slotSpacing은 84px 이상이어야 합니다.");
        Assert.Greater(slotSpacing, slotRt.sizeDelta.x, "BattleTimelinePanel.slotSpacing은 슬롯 폭보다 커야 수평 겹침을 방지합니다.");
    }

    private static void AssertCanvasScaler(Canvas canvas, string label)
    {
        Assert.IsNotNull(canvas, $"{label} Canvas missing");
        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        Assert.IsNotNull(scaler, $"{label} CanvasScaler missing");
        Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode, label);
        Assert.AreEqual(UIStyleTokens.ReferenceResolution, scaler.referenceResolution, label);
        Assert.AreEqual(CanvasScaler.ScreenMatchMode.MatchWidthOrHeight, scaler.screenMatchMode, label);
        Assert.AreEqual(UIStyleTokens.DefaultMatchWidthOrHeight, scaler.matchWidthOrHeight, 0.001f, label);
    }

    private static Transform FindChildRecursive(Transform parent, string name)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == name) return child;
            Transform found = FindChildRecursive(child, name);
            if (found != null) return found;
        }
        return null;
    }
}
