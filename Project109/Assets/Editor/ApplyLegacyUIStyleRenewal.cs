using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [122-3] 프로젝트 내 구형 UI 패널 프리팹들에 다크 슬레이트 &amp; 골드 공통 스타일
/// (UIStyledPanelSurface, UIStyledButton, UIStyledText, 8px 여백 그리드, 0.18s 모달 열림 모션)을
/// 비파괴적으로 일괄 이식하는 에디터 도구입니다.
/// 기존 [SerializeField] 참조와 도메인 로직 바인딩을 100% 보존합니다.
/// </summary>
public static class ApplyLegacyUIStyleRenewal
{
    public static readonly string[] TargetPrefabPaths = new[]
    {
        // Tier 1: 공용 시스템·모달 팝업
        "Assets/Prefab/UI/ConfirmDialog.prefab",
        "Assets/Prefab/UI/PauseMenuPanel.prefab",
        "Assets/Prefab/UI/GameOverPanel.prefab",
        "Assets/Prefab/UI/TooltipPanel.prefab",

        // Tier 2: 던전 상호작용·상점·보상
        "Assets/Prefab/UI/NPC/RestoreUI/RestoreNPCUI.prefab",
        "Assets/Prefab/UI/NPC/ShopUI/ShopNPCUI.prefab",
        "Assets/Prefab/UI/Reward/RewardListCanvas.prefab",
        "Assets/Prefab/UI/Reward/RewardItem.prefab",
        "Assets/Prefab/UI/Card/CardRewardCanvas.prefab",
        "Assets/Prefab/UI/Relic/RelicRewardCanvas.prefab",
        "Assets/Prefab/UI/Relic/RelicCompendiumItem.prefab",

        // Tier 3: 카드 덱·강화·상세
        "Assets/Prefab/UI/Card/CardDeckCanvas.prefab",
        "Assets/Prefab/UI/Card/EraseCardDeckCanvas.prefab",
        "Assets/Prefab/UI/Card/UpgradeCardDeckCanvas.prefab",
        "Assets/Prefab/UI/Card/MasteryUpgradeCanvas.prefab",
        "Assets/Prefab/UI/Card/MasteryChoice.prefab",
        "Assets/Prefab/UI/Card/CardDetailUI.prefab",

        // Tier 4: 탐험 맵·은신처·상시 HUD
        "Assets/Prefab/UI/NPC/Map/ExploreMap.prefab",
        "Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab",
        "Assets/Prefab/UI/StarterKitShowcasePanel.prefab",
        "Assets/Prefab/UI/TopHUDPanel.prefab"
    };

    private static readonly HashSet<string> GenericSpriteNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Square",
        "Background",
        "UISprite",
        "InputFieldBackground",
        "UIMask",
        "WhiteSquare"
    };

    [MenuItem("Tools/UI/Apply Legacy UI Panels Style Renewal (122-3)")]
    public static string ApplyAll()
    {
        int updatedCount = 0;
        int totalSurfaces = 0;
        int totalButtons = 0;
        int totalTexts = 0;
        int totalLayouts = 0;

        for (int i = 0; i < TargetPrefabPaths.Length; i++)
        {
            string path = TargetPrefabPaths[i];
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogWarning($"[ApplyLegacyUIStyleRenewal] 프리팹을 찾을 수 없어 건너뜁니다: {path}");
                continue;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            if (root == null)
            {
                Debug.LogWarning($"[ApplyLegacyUIStyleRenewal] PrefabContents 로드 실패: {path}");
                continue;
            }

            try
            {
                int surfaces = 0;
                int buttons = 0;
                int texts = 0;
                int layouts = 0;

                RenewPrefabRoot(root, path, ref surfaces, ref buttons, ref texts, ref layouts);

                PrefabUtility.SaveAsPrefabAsset(root, path);
                updatedCount++;
                totalSurfaces += surfaces;
                totalButtons += buttons;
                totalTexts += texts;
                totalLayouts += layouts;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary =
            $"Renewed {updatedCount}/{TargetPrefabPaths.Length} legacy UI prefabs " +
            $"(Surfaces={totalSurfaces}, Buttons={totalButtons}, Texts={totalTexts}, Layouts={totalLayouts}).";
        Debug.Log($"[ApplyLegacyUIStyleRenewal] {summary}");
        return summary;
    }

    private static void RenewPrefabRoot(
        GameObject root,
        string path,
        ref int surfaceCount,
        ref int buttonCount,
        ref int textCount,
        ref int layoutCount)
    {
        bool isTopHud = root.GetComponent<TopHUDPanel>() != null;
        bool isTooltip = root.GetComponent<TooltipPanel>() != null;
        bool isStaggerItem =
            path.EndsWith("RewardItem.prefab", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("RelicCompendiumItem.prefab", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("MasteryChoice.prefab", StringComparison.OrdinalIgnoreCase);

        // 1. 모달 패널 공통 열림 모션(0.18s) 및 리스트 항목 스태거용 CanvasGroup 보장
        UIPanelBase panelBase = root.GetComponent<UIPanelBase>();
        if (panelBase != null && !isTopHud)
        {
            CanvasGroup cg = root.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = root.AddComponent<CanvasGroup>();
            }
            cg.alpha = 1f;

            RectTransform foundWindow = FindPrimaryWindowRect(root);
            RectTransform motionTarget = foundWindow != null ? foundWindow : (root.transform as RectTransform);
            SerializedObject panelSo = new SerializedObject(panelBase);
            SerializedProperty playProp = panelSo.FindProperty("playStandardOpenMotion");
            SerializedProperty cgProp = panelSo.FindProperty("motionCanvasGroup");
            SerializedProperty rectProp = panelSo.FindProperty("motionTargetRect");
            if (playProp != null) playProp.boolValue = true;
            if (cgProp != null) cgProp.objectReferenceValue = cg;
            if (rectProp != null) rectProp.objectReferenceValue = motionTarget;
            panelSo.ApplyModifiedPropertiesWithoutUndo();
        }
        else if (isStaggerItem)
        {
            CanvasGroup cg = root.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = root.AddComponent<CanvasGroup>();
            }
            cg.alpha = 1f;
        }

        // 2. LayoutGroup 8px 여백 그리드 정렬
        HorizontalOrVerticalLayoutGroup[] hvLayouts = root.GetComponentsInChildren<HorizontalOrVerticalLayoutGroup>(true);
        for (int i = 0; i < hvLayouts.Length; i++)
        {
            HorizontalOrVerticalLayoutGroup layout = hvLayouts[i];
            if (layout == null || IsInsideExcludedSubWidget(layout.transform, root.transform))
            {
                continue;
            }

            SnapPaddingToGrid(layout.padding);
            layout.spacing = SnapSpacingToGrid(layout.spacing);
            layoutCount++;
        }

        GridLayoutGroup[] gridLayouts = root.GetComponentsInChildren<GridLayoutGroup>(true);
        for (int i = 0; i < gridLayouts.Length; i++)
        {
            GridLayoutGroup grid = gridLayouts[i];
            if (grid == null || IsInsideExcludedSubWidget(grid.transform, root.transform))
            {
                continue;
            }

            SnapPaddingToGrid(grid.padding);
            grid.spacing = new Vector2(
                SnapSpacingToGrid(grid.spacing.x),
                SnapSpacingToGrid(grid.spacing.y));
            layoutCount++;
        }

        // 3. 버튼 공통 스타일 (UIStyledButton + 0.08s 호버/프레스 + 40% 비활성 알파)
        Button[] buttons = root.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            Button btn = buttons[i];
            if (btn == null)
            {
                continue;
            }

            if (ShouldSkipButtonStyling(btn, root))
            {
                CleanupSkippedIconButton(btn, root);
                continue;
            }

            ApplyButtonStyle(btn);
            buttonCount++;
        }

        // 4. 패널·카드·구분선 표면 스타일 (UIStyledPanelSurface)
        Image[] images = root.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
        {
            Image img = images[i];
            if (img == null)
            {
                continue;
            }

            if (ShouldSkipSurfaceStyling(img, root, isTooltip, isStaggerItem))
            {
                CleanupSkippedIconSurface(img, root);
                continue;
            }

            ApplySurfaceStyle(img, root, isTooltip, isStaggerItem);
            surfaceCount++;
        }

        // 5. 3단계 타이포그래피 (UIStyledText + NEXON Lv2 Gothic OTF SDF)
        TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            TMP_Text txt = texts[i];
            if (txt == null || ShouldSkipTextStyling(txt, root))
            {
                continue;
            }

            ApplyTextStyle(txt, isTooltip);
            textCount++;
        }

        // 6. PauseMenuPanel 창 크기 기존 프리팹 규격 유지 (회귀 테스트 호환)
        PauseMenuPanel pausePanel = root.GetComponent<PauseMenuPanel>();
        if (pausePanel != null)
        {
            SerializedObject pauseSo = new SerializedObject(pausePanel);
            SetVector2IfPresent(pauseSo, "defaultWindowSize", new Vector2(460f, 520f));
            SetVector2IfPresent(pauseSo, "inDungeonWindowSize", new Vector2(460f, 588f));
            SetVector2IfPresent(pauseSo, "settingsWindowSize", new Vector2(460f, 640f));
            SetVector2IfPresent(pauseSo, "relicCompendiumWindowSize", new Vector2(1420f, 840f));
            pauseSo.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void SetVector2IfPresent(SerializedObject so, string propName, Vector2 value)
    {
        SerializedProperty prop = so.FindProperty(propName);
        if (prop != null)
        {
            prop.vector2Value = value;
        }
    }

    private static RectTransform FindPrimaryWindowRect(GameObject root)
    {
        Transform rootTf = root.transform;
        for (int i = 0; i < rootTf.childCount; i++)
        {
            Transform child = rootTf.GetChild(i);
            if (child == null) continue;

            string n = child.name;
            if (ContainsAny(n, "WindowFrame", "Window", "DialogBox", "DialogPanel", "PopupPanel", "ContentPanel", "MainPanel", "PanelFrame", "Container", "Frame", "Panel"))
            {
                if (!ContainsAny(n, "Dim", "Backdrop", "Blocker", "CloseBackground"))
                {
                    return child as RectTransform;
                }
            }
        }

        return rootTf as RectTransform;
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

    private static bool ShouldSkipButtonStyling(Button btn, GameObject root)
    {
        Transform tf = btn.transform;
        if (IsInsideExcludedSubWidget(tf, root.transform))
        {
            return true;
        }

        string name = btn.gameObject.name;

        // 동적 색상을 코드에서 직접 제어하는 특수 버튼 제외 (기존 테스트/시각 규격 보호)
        if (name.Equals("SpeedToggleButton", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (root.GetComponent<CompendiumArchivePanel>() != null &&
            ContainsAny(name, "CardsTab", "RelicsTab"))
        {
            return true;
        }

        // 전체 화면 투명 백드롭 닫기 버튼 제외
        if (ContainsAny(name, "CloseBackground", "Backdrop", "DimOverlay"))
        {
            return true;
        }

        Image targetImg = btn.targetGraphic as Image;
        Image img = targetImg != null ? targetImg : btn.GetComponent<Image>();
        if (img == null)
        {
            return true;
        }

        // 투명 배경이면서 라벨 텍스트가 없는 히트박스 버튼 제외
        TMP_Text label = btn.GetComponentInChildren<TMP_Text>(true);
        if (label == null && img.color.a <= 0.05f)
        {
            return true;
        }

        // 런타임 동적 아이콘 버튼은 라벨 유무와 무관하게 아이콘 색상 보존을 위해 제외
        if (IsDynamicIconButton(btn, root))
        {
            return true;
        }

        // 커스텀 아이콘 스프라이트 전용 버튼(라벨 없음) 제외
        if (label == null && HasCustomArtSprite(img))
        {
            return true;
        }

        return false;
    }

    private static bool IsDynamicIconButton(Button btn, GameObject root)
    {
        if (btn == null)
        {
            return false;
        }

        string name = btn.gameObject.name;
        if (ContainsAny(name, "ExploreMapButton", "DeckCheckButton", "WeaponImageButton", "IconButton"))
        {
            return true;
        }

        TopHUDPanel topHud = root.GetComponent<TopHUDPanel>();
        if (topHud != null)
        {
            SerializedObject hudSo = new SerializedObject(topHud);
            UnityEngine.Object mapBtn = hudSo.FindProperty("mapButton")?.objectReferenceValue;
            UnityEngine.Object deckBtn = hudSo.FindProperty("deckButton")?.objectReferenceValue;
            if (btn == mapBtn || btn == deckBtn)
            {
                return true;
            }
        }

        return false;
    }

    private static void CleanupSkippedIconButton(Button btn, GameObject root)
    {
        if (btn == null)
        {
            return;
        }

        // SpeedToggleButton에는 다크 슬레이트 테두리(1px)를 보장해 1x 상태에서도 버튼 윤곽이 보이도록 유지
        if (btn.gameObject.name.Equals("SpeedToggleButton", StringComparison.OrdinalIgnoreCase))
        {
            Outline speedOutline = btn.GetComponent<Outline>();
            if (speedOutline == null)
            {
                speedOutline = btn.gameObject.AddComponent<Outline>();
            }
            speedOutline.effectColor = UIStyleTokens.Border;
            speedOutline.effectDistance = new Vector2(UIStyleTokens.BorderThin, -UIStyleTokens.BorderThin);
            speedOutline.useGraphicAlpha = false;
            return;
        }

        if (!IsDynamicIconButton(btn, root))
        {
            return;
        }

        UIStyledButton styled = btn.GetComponent<UIStyledButton>();
        if (styled != null)
        {
            UnityEngine.Object.DestroyImmediate(styled, true);
        }

        Outline outline = btn.GetComponent<Outline>();
        if (outline != null)
        {
            UnityEngine.Object.DestroyImmediate(outline, true);
        }

        Image targetImg = btn.targetGraphic as Image;
        Image img = targetImg != null ? targetImg : btn.GetComponent<Image>();
        if (img != null)
        {
            img.color = Color.white;
        }

        btn.transition = Selectable.Transition.ColorTint;
        btn.colors = ColorBlock.defaultColorBlock;
    }

    private static void ApplyButtonStyle(Button btn)
    {
        GameObject go = btn.gameObject;
        Image targetImg = btn.targetGraphic as Image;
        Image img = targetImg != null ? targetImg : go.GetComponent<Image>();
        TMP_Text label = go.GetComponentInChildren<TMP_Text>(true);

        if (go.GetComponent<UIButtonSoundEmitter>() == null)
        {
            go.AddComponent<UIButtonSoundEmitter>();
        }

        Outline outline = go.GetComponent<Outline>();
        if (outline == null)
        {
            outline = go.AddComponent<Outline>();
        }
        outline.useGraphicAlpha = false;

        UIStyledButton styled = go.GetComponent<UIStyledButton>();
        if (styled == null)
        {
            styled = go.AddComponent<UIStyledButton>();
        }

        UIButtonStyleVariant variant = ResolveButtonVariant(go.name, label != null ? label.text : string.Empty);

        SerializedObject so = new SerializedObject(styled);
        so.FindProperty("variant").enumValueIndex = (int)variant;
        so.FindProperty("targetButton").objectReferenceValue = btn;
        so.FindProperty("backgroundImage").objectReferenceValue = img;
        so.FindProperty("borderOutline").objectReferenceValue = outline;
        so.FindProperty("labelText").objectReferenceValue = label;
        so.FindProperty("labelTypography").enumValueIndex = (int)UITypographyRole.Body;
        so.FindProperty("enableScaleFeedback").boolValue = true;
        so.FindProperty("applyOnAwake").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        styled.ApplyStyle();
    }

    private static UIButtonStyleVariant ResolveButtonVariant(string objName, string labelText)
    {
        string combined = $"{objName} {labelText}";

        if (ContainsAny(combined, "Abandon", "Erase", "Delete", "Remove", "ReturnToTitle", "Quit", "포기", "제거", "망각", "타이틀"))
        {
            return UIButtonStyleVariant.Danger;
        }

        if (ContainsAny(combined, "Confirm", "Accept", "Resume", "Heal", "Restore", "Equip", "Unlock", "Upgrade", "Hideout", "확인", "계속", "복귀", "회복", "씻기", "은신처", "강화", "장착", "해금"))
        {
            return UIButtonStyleVariant.Primary;
        }

        return UIButtonStyleVariant.Secondary;
    }

    private static bool ShouldSkipSurfaceStyling(Image img, GameObject root, bool isTooltip, bool isStaggerItem)
    {
        Transform tf = img.transform;
        if (IsInsideExcludedSubWidget(tf, root.transform))
        {
            return true;
        }

        // 버튼·슬라이더·토글·스크롤바 내부 그래픽은 각 컨트롤이 관리
        if (img.GetComponent<Button>() != null || img.GetComponent<UIStyledButton>() != null)
        {
            return true;
        }

        if (img.GetComponentInParent<Slider>() != null ||
            img.GetComponentInParent<Toggle>() != null ||
            img.GetComponentInParent<Scrollbar>() != null)
        {
            return true;
        }

        // 마스크 전용 이미지 제외
        if (img.GetComponent<Mask>() != null)
        {
            return true;
        }

        // 아이콘·초상화·런타임 동적 스프라이트 아트는 손상 방지
        string name = img.gameObject.name;
        if (ContainsAny(name, "Icon", "Portrait", "Avatar", "Art", "Sprite", "Thumbnail", "Checkmark", "Handle", "Fill", "Arrow", "Badge", "RarityAccent") ||
            IsDynamicIconImage(img, root))
        {
            return true;
        }

        if (HasCustomArtSprite(img))
        {
            return true;
        }

        // 완전 투명 레이캐스트 차단/컨테이너 이미지 제외 (단, Dim/Backdrop은 스타일 적용)
        if (img.color.a <= 0.02f && !ContainsAny(name, "Dim", "Backdrop", "Overlay"))
        {
            return true;
        }

        // 버튼의 자식 장식 이미지 제외
        if (tf.parent != null && tf.parent.GetComponent<Button>() != null)
        {
            return true;
        }

        return false;
    }

    private static bool IsDynamicIconImage(Image img, GameObject root)
    {
        if (img == null)
        {
            return false;
        }

        string name = img.gameObject.name;
        if (ContainsAny(name, "GoldImage", "MemorySharpImage", "ItemImage", "WeaponImage", "RelicImage", "RewardImage"))
        {
            return true;
        }

        TopHUDPanel topHud = root.GetComponent<TopHUDPanel>();
        if (topHud != null)
        {
            SerializedObject hudSo = new SerializedObject(topHud);
            UnityEngine.Object currencyImg = hudSo.FindProperty("currencyImage")?.objectReferenceValue;
            UnityEngine.Object specialImg = hudSo.FindProperty("specialResourceImage")?.objectReferenceValue;
            UnityEngine.Object mapImg = hudSo.FindProperty("mapButtonImage")?.objectReferenceValue;
            UnityEngine.Object deckImg = hudSo.FindProperty("deckButtonImage")?.objectReferenceValue;
            if (img == currencyImg || img == specialImg || img == mapImg || img == deckImg)
            {
                return true;
            }
        }

        return false;
    }

    private static void CleanupSkippedIconSurface(Image img, GameObject root)
    {
        if (img == null)
        {
            return;
        }

        bool isDynamicIcon = IsDynamicIconImage(img, root);
        bool isRarityAccent = ContainsAny(img.gameObject.name, "RarityAccent");
        if (!isDynamicIcon && !isRarityAccent)
        {
            return;
        }

        UIStyledPanelSurface surface = img.GetComponent<UIStyledPanelSurface>();
        if (surface != null)
        {
            UnityEngine.Object.DestroyImmediate(surface, true);
        }

        Outline outline = img.GetComponent<Outline>();
        if (outline != null)
        {
            UnityEngine.Object.DestroyImmediate(outline, true);
        }

        if (isDynamicIcon)
        {
            img.color = Color.white;
        }
        else if (isRarityAccent)
        {
            img.color = new Color(0.55f, 0.62f, 0.72f, 1f);
        }
    }

    private static void ApplySurfaceStyle(Image img, GameObject root, bool isTooltip, bool isStaggerItem)
    {
        GameObject go = img.gameObject;
        RectTransform rect = go.transform as RectTransform;
        string name = go.name;

        UISurfaceRole role = ResolveSurfaceRole(img, rect, root, isTooltip, isStaggerItem);
        bool useBorder = role == UISurfaceRole.Panel || role == UISurfaceRole.ElevatedCard;
        bool useAccentBorder = isTooltip && go == root;

        Outline outline = go.GetComponent<Outline>();
        if (useBorder && outline == null)
        {
            outline = go.AddComponent<Outline>();
        }
        if (outline != null)
        {
            outline.useGraphicAlpha = false;
        }

        UIStyledPanelSurface surface = go.GetComponent<UIStyledPanelSurface>();
        if (surface == null)
        {
            surface = go.AddComponent<UIStyledPanelSurface>();
        }

        SerializedObject so = new SerializedObject(surface);
        so.FindProperty("surfaceRole").enumValueIndex = (int)role;
        so.FindProperty("targetImage").objectReferenceValue = img;
        so.FindProperty("borderOutline").objectReferenceValue = outline;
        so.FindProperty("useBorder").boolValue = useBorder;
        so.FindProperty("useAccentBorder").boolValue = useAccentBorder;
        so.FindProperty("borderThickness").floatValue = UIStyleTokens.BorderThin;
        so.FindProperty("applyOnAwake").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        surface.ApplyStyle();
    }

    private static UISurfaceRole ResolveSurfaceRole(Image img, RectTransform rect, GameObject root, bool isTooltip, bool isStaggerItem)
    {
        string name = img.gameObject.name;

        if (ContainsAny(name, "AccentBar"))
        {
            return UISurfaceRole.AccentBar;
        }

        if (ContainsAny(name, "Divider", "Separator", "Line") ||
            (rect != null && ((rect.sizeDelta.y > 0f && rect.sizeDelta.y <= 3f) || (rect.sizeDelta.x > 0f && rect.sizeDelta.x <= 3f))))
        {
            return UISurfaceRole.Divider;
        }

        if (isStaggerItem && img.gameObject == root)
        {
            return UISurfaceRole.ElevatedCard;
        }

        if (isTooltip && img.gameObject == root)
        {
            return UISurfaceRole.Panel;
        }

        if (ContainsAny(name, "Dim", "Backdrop", "Blocker"))
        {
            return UISurfaceRole.DimOverlay;
        }

        bool isFullStretch = rect != null &&
                             Mathf.Approximately(rect.anchorMin.x, 0f) &&
                             Mathf.Approximately(rect.anchorMin.y, 0f) &&
                             Mathf.Approximately(rect.anchorMax.x, 1f) &&
                             Mathf.Approximately(rect.anchorMax.y, 1f);

        // 루트가 전체 화면 스트레치이고 내부에 별도 윈도우 패널이 있는 모달이면 루트는 DimOverlay
        if (img.gameObject == root && isFullStretch && root.GetComponent<TopHUDPanel>() == null)
        {
            RectTransform childWindow = FindPrimaryWindowRect(root);
            if (childWindow != null && childWindow.gameObject != root)
            {
                return UISurfaceRole.DimOverlay;
            }
        }

        if (ContainsAny(name, "Card", "Slot", "Item", "Row", "Box", "Entry", "Viewport", "Section", "Group", "Info"))
        {
            return UISurfaceRole.ElevatedCard;
        }

        return UISurfaceRole.Panel;
    }

    private static bool ShouldSkipTextStyling(TMP_Text txt, GameObject root)
    {
        Transform tf = txt.transform;
        if (IsInsideExcludedSubWidget(tf, root.transform))
        {
            return true;
        }

        string name = txt.gameObject.name;
        if (name.Equals("SpeedToggleText", StringComparison.OrdinalIgnoreCase) ||
            (tf.parent != null && tf.parent.name.Equals("SpeedToggleButton", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static void ApplyTextStyle(TMP_Text txt, bool isTooltip)
    {
        GameObject go = txt.gameObject;
        UIStyledText styled = go.GetComponent<UIStyledText>();
        if (styled == null)
        {
            styled = go.AddComponent<UIStyledText>();
        }

        UITypographyRole role = ResolveTypographyRole(txt, isTooltip);
        UISemanticColorRole colorRole = ResolveSemanticColorRole(txt, role, isTooltip);

        SerializedObject so = new SerializedObject(styled);
        so.FindProperty("typographyRole").enumValueIndex = (int)role;
        so.FindProperty("overrideSemanticColor").boolValue = true;
        so.FindProperty("semanticColorRole").enumValueIndex = (int)colorRole;
        so.FindProperty("targetText").objectReferenceValue = txt;
        so.FindProperty("applyOnAwake").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        styled.ApplyStyle();
    }

    private static UITypographyRole ResolveTypographyRole(TMP_Text txt, bool isTooltip)
    {
        string name = txt.gameObject.name;

        if (isTooltip)
        {
            if (ContainsAny(name, "Header", "Title"))
            {
                return UITypographyRole.Body;
            }

            if (ContainsAny(name, "Hint", "Caption"))
            {
                return UITypographyRole.Caption;
            }

            return UITypographyRole.Caption;
        }

        if (ContainsAny(name, "Title", "Header", "Heading") && !ContainsAny(name, "Button", "Btn", "Sub"))
        {
            return UITypographyRole.Header;
        }

        if (ContainsAny(name, "Caption", "Hint", "Sub", "Count", "Status", "Tag", "Footer", "Badge", "Rarity", "Source", "Summary", "Feedback", "Notice", "Lore", "History"))
        {
            return UITypographyRole.Caption;
        }

        if (txt.fontSize <= 15f)
        {
            return UITypographyRole.Caption;
        }

        if (txt.fontSize >= 26f && txt.GetComponentInParent<Button>() == null)
        {
            return UITypographyRole.Header;
        }

        return UITypographyRole.Body;
    }

    private static UISemanticColorRole ResolveSemanticColorRole(TMP_Text txt, UITypographyRole role, bool isTooltip)
    {
        string name = txt.gameObject.name;

        if (isTooltip && ContainsAny(name, "Header", "Title"))
        {
            return UISemanticColorRole.AccentGold;
        }

        if (role == UITypographyRole.Header && ContainsAny(name, "Title", "Header"))
        {
            return UISemanticColorRole.AccentGold;
        }

        if (ContainsAny(name, "Gold", "Shard", "Currency", "Location", "Floor"))
        {
            return UISemanticColorRole.AccentGold;
        }

        if (ContainsAny(name, "Error", "Warning", "Danger"))
        {
            return UISemanticColorRole.Negative;
        }

        if (role == UITypographyRole.Caption)
        {
            return UISemanticColorRole.Secondary;
        }

        return UISemanticColorRole.Primary;
    }

    private static bool HasCustomArtSprite(Image img)
    {
        if (img == null || img.sprite == null)
        {
            return false;
        }

        string spriteName = img.sprite.name;
        if (string.IsNullOrEmpty(spriteName))
        {
            return false;
        }

        return !GenericSpriteNames.Contains(spriteName);
    }

    private static void SnapPaddingToGrid(RectOffset padding)
    {
        if (padding == null)
        {
            return;
        }

        padding.left = (int)UIStyleTokens.SnapToGrid(padding.left);
        padding.right = (int)UIStyleTokens.SnapToGrid(padding.right);
        padding.top = (int)UIStyleTokens.SnapToGrid(padding.top);
        padding.bottom = (int)UIStyleTokens.SnapToGrid(padding.bottom);
    }

    private static float SnapSpacingToGrid(float value)
    {
        if (Mathf.Approximately(value, 0f))
        {
            return 0f;
        }

        float snapped = UIStyleTokens.SnapToGrid(value);
        if (Mathf.Approximately(snapped, 0f) && value > 0f)
        {
            return UIStyleTokens.SpaceXS;
        }

        return snapped;
    }

    private static bool ContainsAny(string source, params string[] keywords)
    {
        if (string.IsNullOrEmpty(source) || keywords == null)
        {
            return false;
        }

        for (int i = 0; i < keywords.Length; i++)
        {
            if (source.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
