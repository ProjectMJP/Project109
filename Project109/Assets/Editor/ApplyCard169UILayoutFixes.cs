using System;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// [169] UI 해상도 스케일링(1920x1080, Match=0.5) 통합, UIManager SafeAreaContainer 연동,
/// 7종 프리팹 하단 안전 영역(offsetMin.y >= 120, Clamped, padding.bottom >= 24, 공용 하단 슬롯 정렬),
/// 전투 핵심 HUD 및 상점 오버레이 극소 폰트(8~13px -> >= 14px) 정비를 Unity 공식 직렬화로 적용하는 에디터 도구입니다.
/// </summary>
public static class ApplyCard169UILayoutFixes
{
    [MenuItem("Tools/UI/Apply Card 169 UI Scaling & Layout Fixes")]
    public static void RunAll()
    {
        FixCanvasScalersAndSafeArea();
        FixCardDeckCanvas();
        FixEraseCardDeckCanvas();
        FixRewardCardListCanvas();
        FixExploreMapPrefabs();
        FixCompendiumArchivePanel();
        FixPauseMenuPanel();
        FixStarterKitShowcasePanel();
        FixCombatHudAndShopTinyFonts();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[ApplyCard169UILayoutFixes] 모든 프리팹 및 씬 직렬화 완료!");
    }

    private static void FixCanvasScalersAndSafeArea()
    {
        // 1. UIManager.prefab: Normal/Top/Popup 3개 스크린 캔버스 스케일러 통일 + SafeAreaContainer 부착
        EditPrefab("Assets/Prefab/UI/UIManager.prefab", root =>
        {
            UIManager uiManager = root.GetComponent<UIManager>();
            if (uiManager == null) throw new InvalidOperationException("UIManager component missing.");

            ConfigureScreenScaler(uiManager.normalUILayer);
            ConfigureScreenScaler(uiManager.topUILayer);
            ConfigureScreenScaler(uiManager.popupUILayer);

            uiManager.normalSafeAreaRoot = EnsureSafeAreaContainer(uiManager.normalUILayer);
            uiManager.topSafeAreaRoot = EnsureSafeAreaContainer(uiManager.topUILayer);
            uiManager.popupSafeAreaRoot = EnsureSafeAreaContainer(uiManager.popupUILayer);

            // TooltipContainer는 PopupUILayer 직계 자식이자 SafeAreaContainer보다 뒤(상위 sibling)에 유지
            if (uiManager.popupUILayer != null)
            {
                Transform tooltipContainer = uiManager.popupUILayer.transform.Find("TooltipContainer");
                if (tooltipContainer != null)
                {
                    tooltipContainer.SetAsLastSibling();
                }
            }

            EditorUtility.SetDirty(uiManager);
        });

        // 2. FadeCanvas.prefab
        EditPrefab("Assets/Prefab/UI/FadeCanvas.prefab", root =>
        {
            Canvas canvas = root.GetComponent<Canvas>();
            ConfigureScreenScaler(canvas);
        });

        // 3. Assets/Scenes/Release/MainMenu.unity
        const string mainMenuScenePath = "Assets/Scenes/Release/MainMenu.unity";
        Scene scene = EditorSceneManager.OpenScene(mainMenuScenePath, OpenSceneMode.Single);
        bool updated = false;
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            Canvas[] canvases = roots[i].GetComponentsInChildren<Canvas>(true);
            for (int c = 0; c < canvases.Length; c++)
            {
                if (canvases[c].renderMode != RenderMode.WorldSpace)
                {
                    ConfigureScreenScaler(canvases[c]);
                    updated = true;
                }
            }
        }
        if (updated)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }

    private static void ConfigureScreenScaler(Canvas canvas)
    {
        if (canvas == null) return;
        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null)
        {
            scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        }

        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = UIStyleTokens.ReferenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = UIStyleTokens.DefaultMatchWidthOrHeight;
        EditorUtility.SetDirty(scaler);
    }

    private static RectTransform EnsureSafeAreaContainer(Canvas layerCanvas)
    {
        if (layerCanvas == null) return null;
        Transform existing = layerCanvas.transform.Find("SafeAreaContainer");
        GameObject containerGo;
        if (existing != null)
        {
            containerGo = existing.gameObject;
        }
        else
        {
            containerGo = new GameObject("SafeAreaContainer", typeof(RectTransform));
            containerGo.transform.SetParent(layerCanvas.transform, false);
            containerGo.transform.SetAsFirstSibling();
        }

        RectTransform rt = containerGo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;

        if (containerGo.GetComponent<SafeAreaFitter>() == null)
        {
            containerGo.AddComponent<SafeAreaFitter>();
        }

        EditorUtility.SetDirty(containerGo);
        return rt;
    }

    private static void FixCardDeckCanvas()
    {
        EditPrefab("Assets/Prefab/UI/Card/CardDeckCanvas.prefab", root =>
        {
            Transform cardList = FindChildRecursive(root.transform, "CardList");
            if (cardList != null)
            {
                RectTransform rt = cardList.GetComponent<RectTransform>();
                rt.offsetMin = new Vector2(rt.offsetMin.x, UIStyleTokens.BottomSafeAreaMinOffset);
                SetScrollClamped(cardList);

                Transform viewport = cardList.Find("Viewport");
                if (viewport != null)
                {
                    RectTransform vrt = viewport.GetComponent<RectTransform>();
                    vrt.offsetMin = Vector2.zero;
                    vrt.offsetMax = Vector2.zero;
                }

                Transform content = FindChildRecursive(cardList, "Content");
                if (content != null)
                {
                    GridLayoutGroup grid = content.GetComponent<GridLayoutGroup>();
                    if (grid != null)
                    {
                        grid.padding.top = 16;
                        grid.padding.bottom = 24;
                        EditorUtility.SetDirty(grid);
                    }
                }
            }
        });
    }

    private static void FixEraseCardDeckCanvas()
    {
        EditPrefab("Assets/Prefab/UI/Card/EraseCardDeckCanvas.prefab", root =>
        {
            Transform cardList = FindChildRecursive(root.transform, "CardList");
            if (cardList != null)
            {
                RectTransform rt = cardList.GetComponent<RectTransform>();
                rt.offsetMin = new Vector2(rt.offsetMin.x, UIStyleTokens.BottomSafeAreaMinOffset);
                SetScrollClamped(cardList);

                Transform viewport = cardList.Find("Viewport");
                if (viewport != null)
                {
                    RectTransform vrt = viewport.GetComponent<RectTransform>();
                    vrt.sizeDelta = Vector2.zero;
                    vrt.offsetMin = Vector2.zero;
                    vrt.offsetMax = Vector2.zero;
                }

                Transform content = FindChildRecursive(cardList, "Content");
                if (content != null)
                {
                    RectTransform crt = content.GetComponent<RectTransform>();
                    crt.anchorMin = new Vector2(0.5f, 1f);
                    crt.anchorMax = new Vector2(0.5f, 1f);
                    GridLayoutGroup grid = content.GetComponent<GridLayoutGroup>();
                    if (grid != null)
                    {
                        grid.padding.top = 16;
                        grid.padding.bottom = 24;
                        EditorUtility.SetDirty(grid);
                    }
                }
            }

            Transform cancelBtn = FindChildRecursive(root.transform, "CancelButton");
            if (cancelBtn != null)
            {
                AlignBottomActionButton(cancelBtn, new Vector2(-36f, 28f), UIButtonStyleVariant.Secondary);
            }

            Transform acceptBtn = FindChildRecursive(root.transform, "AcceptButton");
            if (acceptBtn != null)
            {
                AlignBottomActionButton(acceptBtn, new Vector2(-272f, 28f), UIButtonStyleVariant.Primary);
            }

            Transform desc = FindChildRecursive(root.transform, "EraseDescription");
            if (desc != null)
            {
                StylePromptFooter(root.transform, desc, "PromptFooterBox");
            }
        });
    }

    private static void FixRewardCardListCanvas()
    {
        EditPrefab("Assets/Prefab/UI/Reward/RewardCardListCanvas.prefab", root =>
        {
            Transform cardList = FindChildRecursive(root.transform, "CardList");
            if (cardList != null)
            {
                RectTransform rt = cardList.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0.6f);
                rt.offsetMin = new Vector2(rt.offsetMin.x, UIStyleTokens.BottomSafeAreaMinOffset);
                SetScrollClamped(cardList);

                Transform viewport = cardList.Find("Viewport");
                if (viewport != null)
                {
                    RectTransform vrt = viewport.GetComponent<RectTransform>();
                    vrt.sizeDelta = Vector2.zero;
                    vrt.offsetMin = Vector2.zero;
                    vrt.offsetMax = Vector2.zero;
                }

                Transform content = FindChildRecursive(cardList, "Content");
                if (content != null)
                {
                    RectTransform crt = content.GetComponent<RectTransform>();
                    if (crt != null)
                    {
                        crt.anchorMin = new Vector2(0.5f, 1f);
                        crt.anchorMax = new Vector2(0.5f, 1f);
                        EditorUtility.SetDirty(crt);
                    }
                    GridLayoutGroup grid = content.GetComponent<GridLayoutGroup>();
                    if (grid != null)
                    {
                        grid.padding.top = 16;
                        grid.padding.bottom = 24;
                        grid.spacing = new Vector2(72f, 48f);
                        EditorUtility.SetDirty(grid);
                    }
                }
            }

            Transform cancelBtn = FindChildRecursive(root.transform, "CancelButton");
            if (cancelBtn != null)
            {
                AlignBottomActionButton(cancelBtn, new Vector2(-36f, 28f), UIButtonStyleVariant.Secondary);
            }

            Transform desc = FindChildRecursive(root.transform, "Description");
            if (desc != null)
            {
                StylePromptFooter(root.transform, desc, "PromptFooterBox");
            }
        });
    }

    private static void FixExploreMapPrefabs()
    {
        // ExploreMap/Map/CloseUI Button은 ExploreMapAndWeaponClassTests가 우상단 스트래들 앵커를 검증하므로 절대 건드리지 않음!
        EditPrefab("Assets/Prefab/UI/NPC/Map/ExploreMap.prefab", root =>
        {
            ScrollRect[] scrolls = root.GetComponentsInChildren<ScrollRect>(true);
            for (int i = 0; i < scrolls.Length; i++)
            {
                scrolls[i].movementType = ScrollRect.MovementType.Clamped;
                EditorUtility.SetDirty(scrolls[i]);

                RectTransform content = scrolls[i].content;
                if (content != null)
                {
                    content.anchorMin = new Vector2(0f, 0f);
                    content.anchorMax = new Vector2(0f, 1f);
                    content.offsetMin = new Vector2(content.offsetMin.x, 0f);
                    content.offsetMax = new Vector2(content.offsetMax.x, 0f);

                    ContentSizeFitter fitter = content.GetComponent<ContentSizeFitter>();
                    if (fitter != null)
                    {
                        fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                        EditorUtility.SetDirty(fitter);
                    }

                    HorizontalLayoutGroup hlg = content.GetComponent<HorizontalLayoutGroup>();
                    if (hlg != null)
                    {
                        hlg.childAlignment = TextAnchor.MiddleLeft;
                        hlg.childControlHeight = true;
                        hlg.childForceExpandHeight = true;
                        hlg.padding.left = 24;
                        hlg.padding.right = 24;
                        hlg.padding.top = 24;
                        hlg.padding.bottom = 24;
                        EditorUtility.SetDirty(hlg);
                    }
                }
            }
        });

        EditPrefab("Assets/Prefab/ExploreMap/ExploreMap Vertial Layout.prefab", root =>
        {
            VerticalLayoutGroup vlg = root.GetComponent<VerticalLayoutGroup>();
            if (vlg != null)
            {
                vlg.childAlignment = TextAnchor.MiddleCenter;
                vlg.childForceExpandHeight = false;
                vlg.padding.top = 0;
                vlg.padding.bottom = 0;
                EditorUtility.SetDirty(vlg);
            }
        });
    }

    private static void FixCompendiumArchivePanel()
    {
        EditPrefab("Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab", root =>
        {
            FixAllScrollRectsClampedAndBottomPadding(root, 24);
        });
    }

    private static void FixPauseMenuPanel()
    {
        EditPrefab("Assets/Prefab/UI/PauseMenuPanel.prefab", root =>
        {
            FixAllScrollRectsClampedAndBottomPadding(root, 24);
        });
    }

    private static void FixStarterKitShowcasePanel()
    {
        EditPrefab("Assets/Prefab/UI/StarterKitShowcasePanel.prefab", root =>
        {
            FixAllScrollRectsClampedAndBottomPadding(root, 24);
        });
    }

    private static void FixCombatHudAndShopTinyFonts()
    {
        // 1. BattleTimelineSlotUI.prefab & BattleTimelinePanel.prefab
        EditPrefab("Assets/Prefab/UI/Battle/BattleTimelineSlotUI.prefab", root =>
        {
            RectTransform rootRt = root.GetComponent<RectTransform>();
            if (rootRt != null)
            {
                rootRt.sizeDelta = new Vector2(Mathf.Max(rootRt.sizeDelta.x, 76f), Mathf.Max(rootRt.sizeDelta.y, 84f));
            }

            RaiseFont(root.transform, "Background/NameLabel", 14f, enableAutoSize: true, minSize: 12f, maxSize: 14f, minHeight: 18f);
            RaiseFont(root.transform, "Background/TimeBand/TimeText", 14f, enableAutoSize: true, minSize: 12f, maxSize: 14f, minHeight: 18f);
            EnsureMinHeight(root.transform, "Background/TimeBand", 20f);
            RaiseFont(root.transform, "IntentBadge/IntentValueText", 14f, enableAutoSize: true, minSize: 12f, maxSize: 14f, minHeight: 18f);
            EnsureMinSize(root.transform, "IntentBadge", 38f, 22f);
            RaiseFont(root.transform, "StunBadge/Text", 14f, enableAutoSize: true, minSize: 12f, maxSize: 14f, minHeight: 18f);
            EnsureMinSize(root.transform, "StunBadge", 34f, 20f);
            RaiseFont(root.transform, "GhostBadge/Text", 14f, enableAutoSize: true, minSize: 12f, maxSize: 14f, minHeight: 18f);
            EnsureMinSize(root.transform, "GhostBadge", 44f, 20f);
        });

        EditPrefab("Assets/Prefab/UI/Battle/BattleTimelinePanel.prefab", root =>
        {
            RectTransform rootRt = root.GetComponent<RectTransform>();
            if (rootRt != null)
            {
                rootRt.sizeDelta = new Vector2(Mathf.Max(rootRt.sizeDelta.x, 760f), Mathf.Max(rootRt.sizeDelta.y, 96f));
                EditorUtility.SetDirty(rootRt);
            }

            BattleTimelinePanel panel = root.GetComponent<BattleTimelinePanel>();
            if (panel != null)
            {
                SerializedObject so = new SerializedObject(panel);
                SerializedProperty spacingProp = so.FindProperty("slotSpacing");
                if (spacingProp != null && spacingProp.floatValue < 86f)
                {
                    spacingProp.floatValue = 86f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(panel);
                }
            }
        });

        // 2. BattleSideUnitCardUI.prefab & BattleSideUnitHUDPanel.prefab
        EditPrefab("Assets/Prefab/UI/Battle/BattleSideUnitCardUI.prefab", root =>
        {
            RectTransform rootRt = root.GetComponent<RectTransform>();
            if (rootRt != null)
            {
                rootRt.sizeDelta = new Vector2(Mathf.Max(rootRt.sizeDelta.x, 280f), Mathf.Max(rootRt.sizeDelta.y, 112f));
                EditorUtility.SetDirty(rootRt);
            }

            LayoutElement rootLe = root.GetComponent<LayoutElement>();
            if (rootLe != null)
            {
                rootLe.minHeight = Mathf.Max(rootLe.minHeight, 112f);
                rootLe.preferredHeight = Mathf.Max(rootLe.preferredHeight, 112f);
                rootLe.preferredWidth = Mathf.Max(rootLe.preferredWidth, 280f);
                EditorUtility.SetDirty(rootLe);
            }

            EnsureMinHeightBySuffix(root.transform, "Background/TopBox", 68f);
            RaiseFontBySuffix(root.transform, "IntentBadge/IntentValueText", 14f, true, 12f, 14f);
            EnsureMinSizeBySuffix(root.transform, "PortraitBox/IntentBadge", 36f, 22f);
            RaiseFontBySuffix(root.transform, "HealthGauge/Text", 14f, true, 12f, 14f);
            EnsureMinHeightBySuffix(root.transform, "InfoColumn/HealthGauge", 20f);
            RaiseFontBySuffix(root.transform, "StaminaGauge/Text", 14f, true, 12f, 14f);
            EnsureMinHeightBySuffix(root.transform, "InfoColumn/StaminaGauge", 18f);
            RaiseFontBySuffix(root.transform, "BackAttackTag/BackAttackTagText", 14f, true, 12f, 14f);
            EnsureMinHeightBySuffix(root.transform, "InfoColumn/NameRow", 22f);
        });

        EditPrefab("Assets/Prefab/UI/Battle/BattleSideUnitHUDPanel.prefab", root =>
        {
            Transform leftContainer = root.transform.Find("LeftPlayerContainer");
            if (leftContainer != null)
            {
                RectTransform leftRt = leftContainer.GetComponent<RectTransform>();
                if (leftRt != null && leftRt.sizeDelta.x < 280f)
                {
                    leftRt.sizeDelta = new Vector2(280f, leftRt.sizeDelta.y);
                    EditorUtility.SetDirty(leftRt);
                }
            }

            Transform rightContainer = root.transform.Find("RightEnemyContainer");
            if (rightContainer != null)
            {
                RectTransform rightRt = rightContainer.GetComponent<RectTransform>();
                if (rightRt != null && rightRt.sizeDelta.x < 280f)
                {
                    rightRt.sizeDelta = new Vector2(280f, rightRt.sizeDelta.y);
                    EditorUtility.SetDirty(rightRt);
                }
            }
        });

        // 3. BattleUIPanel.prefab
        EditPrefab("Assets/Prefab/UI/Battle/BattleUIPanel.prefab", root =>
        {
            RaiseFontBySuffix(root.transform, "KeyBadge/KeyText", 14f, false, 14f, 14f);
            EnsureMinSizeBySuffix(root.transform, "KeyBadge", 24f, 24f);
        });

        // 4. TopHUDPanel.prefab
        EditPrefab("Assets/Prefab/UI/TopHUDPanel.prefab", root =>
        {
            RaiseFont(root.transform, "HUDPanel/SpeedToggleButton/Label", 14f, false, 14f, 14f, 20f);
        });

        // 5. ShopCardSlotOverlay.prefab
        EditPrefab("Assets/Prefab/UI/NPC/ShopUI/ShopCardSlotOverlay.prefab", root =>
        {
            RaiseFont(root.transform, "SaleBadge/SaleBadgeText", 14f, true, 12f, 14f, 18f);
            EnsureMinSize(root.transform, "SaleBadge", 64f, 24f);
            Transform priceText = root.transform.Find("PriceBadge/PriceText");
            if (priceText != null)
            {
                TMP_Text tmp = priceText.GetComponent<TMP_Text>();
                if (tmp != null)
                {
                    if (tmp.enableAutoSizing && tmp.fontSizeMin < 14f) tmp.fontSizeMin = 14f;
                    if (tmp.fontSize < 14f) tmp.fontSize = 14f;
                    EditorUtility.SetDirty(tmp);
                }
            }
        });

        // 6. ShopRelicSlotOverlay.prefab
        EditPrefab("Assets/Prefab/UI/NPC/ShopUI/ShopRelicSlotOverlay.prefab", root =>
        {
            RaiseFont(root.transform, "SaleBadge/SaleBadgeText", 14f, true, 12f, 14f, 18f);
            EnsureMinSize(root.transform, "SaleBadge", 56f, 22f);
            Transform priceText = root.transform.Find("PriceBadge/PriceText");
            if (priceText != null)
            {
                TMP_Text tmp = priceText.GetComponent<TMP_Text>();
                if (tmp != null)
                {
                    if (tmp.enableAutoSizing && tmp.fontSizeMin < 14f) tmp.fontSizeMin = 14f;
                    if (tmp.fontSize < 14f) tmp.fontSize = 14f;
                    EditorUtility.SetDirty(tmp);
                }
            }
        });
    }

    private static void FixAllScrollRectsClampedAndBottomPadding(GameObject root, int minBottomPad)
    {
        ScrollRect[] scrolls = root.GetComponentsInChildren<ScrollRect>(true);
        for (int i = 0; i < scrolls.Length; i++)
        {
            scrolls[i].movementType = ScrollRect.MovementType.Clamped;
            EditorUtility.SetDirty(scrolls[i]);

            RectTransform content = scrolls[i].content;
            if (content == null) continue;

            LayoutGroup lg = content.GetComponent<LayoutGroup>();
            if (lg != null && lg.padding.bottom < minBottomPad)
            {
                lg.padding.bottom = minBottomPad;
                EditorUtility.SetDirty(lg);
            }
        }
    }

    private static void SetScrollClamped(Transform target)
    {
        ScrollRect sr = target.GetComponent<ScrollRect>();
        if (sr != null)
        {
            sr.movementType = ScrollRect.MovementType.Clamped;
            EditorUtility.SetDirty(sr);
        }
    }

    private static void AlignBottomActionButton(Transform btnTransform, Vector2 anchoredPos, UIButtonStyleVariant variant)
    {
        RectTransform rt = btnTransform.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(220f, 64f);
            EditorUtility.SetDirty(rt);
        }

        Outline btnOutline = btnTransform.GetComponent<Outline>();
        if (btnOutline == null)
        {
            btnOutline = btnTransform.gameObject.AddComponent<Outline>();
        }
        btnOutline.useGraphicAlpha = false;
        EditorUtility.SetDirty(btnOutline);

        if (btnTransform.GetComponent<UIButtonSoundEmitter>() == null)
        {
            btnTransform.gameObject.AddComponent<UIButtonSoundEmitter>();
        }

        UIStyledButton styledBtn = btnTransform.GetComponent<UIStyledButton>();
        if (styledBtn == null)
        {
            styledBtn = btnTransform.gameObject.AddComponent<UIStyledButton>();
        }
        styledBtn.SetVariant(variant);
        EditorUtility.SetDirty(styledBtn);

        TMP_Text label = btnTransform.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.fontSize = UIStyleTokens.BodyFontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.margin = new Vector4(16f, 8f, 16f, 8f);
            EditorUtility.SetDirty(label);
        }
    }

    private static void StylePromptFooter(Transform root, Transform descTransform, string boxName)
    {
        RectTransform boxRt;
        Transform existingBox = root.Find(boxName);
        if (existingBox != null)
        {
            boxRt = existingBox.GetComponent<RectTransform>();
        }
        else if (descTransform.parent != null && descTransform.parent != root && descTransform.parent.name == boxName)
        {
            boxRt = descTransform.parent.GetComponent<RectTransform>();
        }
        else
        {
            GameObject boxGo = new GameObject(boxName, typeof(RectTransform), typeof(Image), typeof(Outline), typeof(UIStyledPanelSurface));
            boxGo.layer = root.gameObject.layer;
            boxGo.transform.SetParent(root, false);
            boxRt = boxGo.GetComponent<RectTransform>();
            descTransform.SetParent(boxGo.transform, false);
        }

        boxRt.gameObject.layer = root.gameObject.layer;
        boxRt.anchorMin = new Vector2(0.5f, 0f);
        boxRt.anchorMax = new Vector2(0.5f, 0f);
        boxRt.pivot = new Vector2(0.5f, 0f);
        boxRt.anchoredPosition = new Vector2(0f, 28f);
        boxRt.sizeDelta = new Vector2(560f, 64f);

        Image boxImg = boxRt.GetComponent<Image>();
        if (boxImg != null)
        {
            boxImg.raycastTarget = false;
            EditorUtility.SetDirty(boxImg);
        }

        Outline boxOutline = boxRt.GetComponent<Outline>();
        if (boxOutline == null)
        {
            boxOutline = boxRt.gameObject.AddComponent<Outline>();
        }
        boxOutline.useGraphicAlpha = false;
        EditorUtility.SetDirty(boxOutline);

        UIStyledPanelSurface surface = boxRt.GetComponent<UIStyledPanelSurface>();
        if (surface == null)
        {
            surface = boxRt.gameObject.AddComponent<UIStyledPanelSurface>();
        }
        surface.ApplyStyle();
        EditorUtility.SetDirty(surface);

        RectTransform descRt = descTransform.GetComponent<RectTransform>();
        if (descRt != null)
        {
            descRt.anchorMin = Vector2.zero;
            descRt.anchorMax = Vector2.one;
            descRt.pivot = new Vector2(0.5f, 0.5f);
            descRt.offsetMin = Vector2.zero;
            descRt.offsetMax = Vector2.zero;
            EditorUtility.SetDirty(descRt);
        }

        TMP_Text tmp = descTransform.GetComponent<TMP_Text>();
        if (tmp != null)
        {
            tmp.fontSize = UIStyleTokens.BodyFontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            tmp.margin = new Vector4(16f, 8f, 16f, 8f);
            tmp.color = UIStyleTokens.TextPrimary;
            EditorUtility.SetDirty(tmp);
        }
    }

    private static void RaiseFont(Transform root, string relPath, float targetSize, bool enableAutoSize, float minSize, float maxSize, float minHeight)
    {
        Transform t = root.Find(relPath);
        if (t == null)
        {
            Debug.LogWarning($"[ApplyCard169UILayoutFixes] 경로를 찾을 수 없음: {root.name}/{relPath}");
            return;
        }
        ApplyFont(t, targetSize, enableAutoSize, minSize, maxSize, minHeight);
    }

    private static void RaiseFontBySuffix(Transform root, string suffix, float targetSize, bool enableAutoSize, float minSize, float maxSize)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        int matched = 0;
        for (int i = 0; i < all.Length; i++)
        {
            string path = GetRelativePath(root, all[i]);
            if (path.EndsWith(suffix, StringComparison.Ordinal))
            {
                ApplyFont(all[i], targetSize, enableAutoSize, minSize, maxSize, 0f);
                matched++;
            }
        }
        if (matched == 0)
        {
            Debug.LogWarning($"[ApplyCard169UILayoutFixes] 접미 경로를 찾을 수 없음: {root.name}/*/{suffix}");
        }
    }

    private static void ApplyFont(Transform t, float targetSize, bool enableAutoSize, float minSize, float maxSize, float minHeight)
    {
        TMP_Text tmp = t.GetComponent<TMP_Text>();
        if (tmp != null)
        {
            // m_fontSizeBase를 목표 크기로 먼저 동기화한 뒤 auto-sizing을 설정하여
            // 추후 auto-sizing 해제 시 과거 극소 폰트로 되돌아가는 회귀를 방지합니다.
            tmp.enableAutoSizing = false;
            tmp.fontSize = targetSize;
            SerializedObject tmpSo = new SerializedObject(tmp);
            SerializedProperty baseProp = tmpSo.FindProperty("m_fontSizeBase");
            if (baseProp != null && baseProp.floatValue < targetSize)
            {
                baseProp.floatValue = targetSize;
                tmpSo.ApplyModifiedPropertiesWithoutUndo();
            }
            tmp.enableAutoSizing = enableAutoSize;
            if (enableAutoSize)
            {
                tmp.fontSizeMin = minSize;
                tmp.fontSizeMax = maxSize;
            }
            EditorUtility.SetDirty(tmp);
        }

        if (minHeight > 0f)
        {
            RectTransform rt = t.GetComponent<RectTransform>();
            if (rt != null && rt.anchorMin.y == rt.anchorMax.y && rt.sizeDelta.y < minHeight)
            {
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, minHeight);
                EditorUtility.SetDirty(rt);
            }
        }
    }

    private static void EnsureMinHeight(Transform root, string relPath, float minHeight)
    {
        Transform t = root.Find(relPath);
        if (t == null) return;
        RectTransform rt = t.GetComponent<RectTransform>();
        if (rt != null && rt.sizeDelta.y < minHeight)
        {
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, minHeight);
            EditorUtility.SetDirty(rt);
        }
    }

    private static void EnsureMinSize(Transform root, string relPath, float minWidth, float minHeight)
    {
        Transform t = root.Find(relPath);
        if (t == null) return;
        RectTransform rt = t.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x, minWidth), Mathf.Max(rt.sizeDelta.y, minHeight));
            EditorUtility.SetDirty(rt);
        }
    }

    private static void EnsureMinHeightBySuffix(Transform root, string suffix, float minHeight)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (GetRelativePath(root, all[i]).EndsWith(suffix, StringComparison.Ordinal))
            {
                RectTransform rt = all[i].GetComponent<RectTransform>();
                if (rt != null && rt.sizeDelta.y < minHeight)
                {
                    rt.sizeDelta = new Vector2(rt.sizeDelta.x, minHeight);
                    EditorUtility.SetDirty(rt);
                }
                LayoutElement le = all[i].GetComponent<LayoutElement>();
                if (le != null)
                {
                    bool changed = false;
                    if (le.minHeight > 0f && le.minHeight < minHeight)
                    {
                        le.minHeight = minHeight;
                        changed = true;
                    }
                    if (le.preferredHeight > 0f && le.preferredHeight < minHeight)
                    {
                        le.preferredHeight = minHeight;
                        changed = true;
                    }
                    if (changed)
                    {
                        EditorUtility.SetDirty(le);
                    }
                }
                return;
            }
        }
    }

    private static void EnsureMinSizeBySuffix(Transform root, string suffix, float minWidth, float minHeight)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (GetRelativePath(root, all[i]).EndsWith(suffix, StringComparison.Ordinal))
            {
                RectTransform rt = all[i].GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x, minWidth), Mathf.Max(rt.sizeDelta.y, minHeight));
                    EditorUtility.SetDirty(rt);
                }
            }
        }
    }

    private static Transform FindChildRecursive(Transform parent, string name)
    {
        if (parent == null) return null;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == name) return child;
            Transform found = FindChildRecursive(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static string GetRelativePath(Transform root, Transform target)
    {
        if (target == root) return string.Empty;
        string path = target.name;
        Transform curr = target.parent;
        while (curr != null && curr != root)
        {
            path = curr.name + "/" + path;
            curr = curr.parent;
        }
        return path;
    }

    private static void EditPrefab(string path, Action<GameObject> editAction)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        if (root == null)
        {
            throw new InvalidOperationException($"[ApplyCard169UILayoutFixes] 프리팹 로드 실패: {path}");
        }

        try
        {
            editAction(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
