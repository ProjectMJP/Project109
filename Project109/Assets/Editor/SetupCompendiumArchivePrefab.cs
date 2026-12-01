using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 은신처 기록 보관소 카드+유물 통합 도감 패널(CompendiumArchivePanel.prefab)을 생성·갱신하고
/// Addressables(UI_Prefabs) 그룹에 자동 등록하는 에디터 도구입니다.
/// </summary>
public static class SetupCompendiumArchivePrefab
{
    private const string PrefabDir = "Assets/Prefab/UI/Hideout";
    private const string PrefabPath = "Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab";

    [MenuItem("Tools/UI/Setup Compendium Archive Prefab")]
    public static string SetupAll()
    {
        if (!Directory.Exists(PrefabDir))
        {
            Directory.CreateDirectory(PrefabDir);
        }

        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        GameObject root = new GameObject("CompendiumArchivePanel", typeof(RectTransform), typeof(Image), typeof(CompendiumArchivePanel));
        try
        {
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;

            Image dimmer = root.GetComponent<Image>();
            dimmer.sprite = squareSprite;
            dimmer.color = new Color(0f, 0f, 0f, 0.78f);
            dimmer.raycastTarget = true;

            // 중앙 메인 윈도우 (1480 x 880)
            GameObject windowGo = new GameObject("Window", typeof(RectTransform), typeof(Image));
            windowGo.transform.SetParent(root.transform, false);
            RectTransform windowRect = windowGo.GetComponent<RectTransform>();
            windowRect.anchorMin = new Vector2(0.5f, 0.5f);
            windowRect.anchorMax = new Vector2(0.5f, 0.5f);
            windowRect.pivot = new Vector2(0.5f, 0.5f);
            windowRect.sizeDelta = new Vector2(1480f, 880f);
            Image windowImg = windowGo.GetComponent<Image>();
            windowImg.sprite = squareSprite;
            windowImg.color = new Color(0.09f, 0.11f, 0.15f, 0.98f);

            // 상단 헤더 (제목 + 카운트 + 닫기 버튼)
            TextMeshProUGUI titleTmp = CreateText(
                windowGo.transform,
                "TitleText",
                "기록 보관소 (통합 도감)",
                baseFont,
                30f,
                FontStyles.Bold,
                new Color(0.98f, 0.90f, 0.65f, 1f),
                TextAlignmentOptions.MidlineLeft,
                new Vector2(0f, 1f),
                new Vector2(0.6f, 1f),
                new Vector2(32f, -72f),
                new Vector2(0f, -16f));

            TextMeshProUGUI countTmp = CreateText(
                windowGo.transform,
                "CountSummaryText",
                "카드 0 / 0",
                baseFont,
                20f,
                FontStyles.Normal,
                new Color(0.75f, 0.82f, 0.92f, 1f),
                TextAlignmentOptions.MidlineRight,
                new Vector2(0.6f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, -72f),
                new Vector2(-150f, -16f));

            Button closeBtn = CreateButton(
                windowGo.transform,
                "CloseButton",
                "닫기",
                baseFont,
                squareSprite,
                new Color(0.58f, 0.22f, 0.22f, 1f),
                out _);
            RectTransform closeRect = closeBtn.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-24f, -20f);
            closeRect.sizeDelta = new Vector2(110f, 48f);

            // 탭 바 (카드 도감 / 유물 도감)
            GameObject tabBar = CreateHorizontalBar(windowGo.transform, "TabBar", -80f, -132f, 16f);
            Button cardsTabBtn = CreateButton(tabBar.transform, "CardsTabButton", "카드 도감", baseFont, squareSprite, new Color(0.28f, 0.42f, 0.62f, 1f), out TextMeshProUGUI cardsTabTmp);
            Button relicsTabBtn = CreateButton(tabBar.transform, "RelicsTabButton", "유물 도감", baseFont, squareSprite, new Color(0.16f, 0.19f, 0.25f, 1f), out TextMeshProUGUI relicsTabTmp);

            // 필터/정렬 바 (WeaponClass / 등급 / 획득처 / 정렬 / 오름차순)
            GameObject filterBar = CreateHorizontalBar(windowGo.transform, "FilterBar", -142f, -190f, 12f);
            Button classFilterBtn = CreateButton(filterBar.transform, "ClassFilterButton", "무기군: 전체", baseFont, squareSprite, new Color(0.20f, 0.25f, 0.34f, 1f), out TextMeshProUGUI classFilterTmp);
            Button rarityFilterBtn = CreateButton(filterBar.transform, "RarityFilterButton", "등급: 전체", baseFont, squareSprite, new Color(0.20f, 0.25f, 0.34f, 1f), out TextMeshProUGUI rarityFilterTmp);
            Button obtainFilterBtn = CreateButton(filterBar.transform, "ObtainSourceFilterButton", "획득처: 전체", baseFont, squareSprite, new Color(0.20f, 0.25f, 0.34f, 1f), out TextMeshProUGUI obtainFilterTmp);
            Button sortCriteriaBtn = CreateButton(filterBar.transform, "SortCriteriaButton", "정렬: 등급", baseFont, squareSprite, new Color(0.20f, 0.25f, 0.34f, 1f), out TextMeshProUGUI sortCriteriaTmp);
            Button sortDirBtn = CreateButton(filterBar.transform, "SortDirectionButton", "▲ 오름차순", baseFont, squareSprite, new Color(0.20f, 0.25f, 0.34f, 1f), out TextMeshProUGUI sortDirTmp);

            // 카드 스크롤 영역
            GameObject cardScrollRoot = CreateGridScrollView(
                windowGo.transform,
                "CardScrollView",
                squareSprite,
                new Vector2(220f, 320f),
                new Vector2(20f, 20f),
                5,
                out Transform cardContent);

            // 유물 스크롤 영역 (3열)
            GameObject relicScrollRoot = CreateGridScrollView(
                windowGo.transform,
                "RelicScrollView",
                squareSprite,
                new Vector2(440f, 140f),
                new Vector2(20f, 16f),
                3,
                out Transform relicContent);
            relicScrollRoot.SetActive(false);

            // CompendiumArchivePanel 직렬화 바인딩
            CompendiumArchivePanel panel = root.GetComponent<CompendiumArchivePanel>();
            SerializedObject so = new SerializedObject(panel);
            so.FindProperty("uiLayerType").enumValueIndex = (int)UILayerType.Popup;
            so.FindProperty("blockWorldInput").boolValue = true;
            so.FindProperty("titleText").objectReferenceValue = titleTmp;
            so.FindProperty("cardsTabButton").objectReferenceValue = cardsTabBtn;
            so.FindProperty("cardsTabText").objectReferenceValue = cardsTabTmp;
            so.FindProperty("relicsTabButton").objectReferenceValue = relicsTabBtn;
            so.FindProperty("relicsTabText").objectReferenceValue = relicsTabTmp;
            so.FindProperty("closeButton").objectReferenceValue = closeBtn;
            so.FindProperty("classFilterButton").objectReferenceValue = classFilterBtn;
            so.FindProperty("classFilterText").objectReferenceValue = classFilterTmp;
            so.FindProperty("rarityFilterButton").objectReferenceValue = rarityFilterBtn;
            so.FindProperty("rarityFilterText").objectReferenceValue = rarityFilterTmp;
            so.FindProperty("obtainSourceFilterButton").objectReferenceValue = obtainFilterBtn;
            so.FindProperty("obtainSourceFilterText").objectReferenceValue = obtainFilterTmp;
            so.FindProperty("sortCriteriaButton").objectReferenceValue = sortCriteriaBtn;
            so.FindProperty("sortCriteriaText").objectReferenceValue = sortCriteriaTmp;
            so.FindProperty("sortDirectionButton").objectReferenceValue = sortDirBtn;
            so.FindProperty("sortDirectionText").objectReferenceValue = sortDirTmp;
            so.FindProperty("cardScrollRoot").objectReferenceValue = cardScrollRoot;
            so.FindProperty("cardContentTransform").objectReferenceValue = cardContent;
            so.FindProperty("relicScrollRoot").objectReferenceValue = relicScrollRoot;
            so.FindProperty("relicContentTransform").objectReferenceValue = relicContent;
            so.FindProperty("countSummaryText").objectReferenceValue = countTmp;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        AddressableAutoRegister.RegisterAllUIPrefabs();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"[SetupCompendiumArchivePrefab] {PrefabPath} 생성 및 Addressables UI_Prefabs 등록 완료";
        Debug.Log(summary);
        return summary;
    }

    private static TMP_FontAsset ResolveBaseFont()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Font/NEXON Lv2 Gothic OTF SDF.asset");
        if (font != null) return font;

        GameObject pausePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/PauseMenuPanel.prefab");
        if (pausePrefab != null)
        {
            TextMeshProUGUI tmp = pausePrefab.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null && tmp.font != null) return tmp.font;
        }
        return null;
    }

    private static GameObject CreateHorizontalBar(Transform parent, string name, float topOffset, float bottomOffset, float spacing)
    {
        GameObject bar = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        bar.transform.SetParent(parent, false);
        RectTransform rect = bar.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.offsetMin = new Vector2(28f, bottomOffset);
        rect.offsetMax = new Vector2(-28f, topOffset);

        HorizontalLayoutGroup hlg = bar.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = spacing;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true;
        hlg.childForceExpandHeight = true;
        return bar;
    }

    private static GameObject CreateGridScrollView(
        Transform parent,
        string name,
        Sprite sprite,
        Vector2 cellSize,
        Vector2 spacing,
        int constraintCount,
        out Transform contentTransform)
    {
        GameObject scrollGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(parent, false);
        RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
        scrollRectTransform.anchorMin = Vector2.zero;
        scrollRectTransform.anchorMax = Vector2.one;
        scrollRectTransform.offsetMin = new Vector2(28f, 24f);
        scrollRectTransform.offsetMax = new Vector2(-28f, -204f);

        Image scrollBg = scrollGo.GetComponent<Image>();
        scrollBg.sprite = sprite;
        scrollBg.color = new Color(0.06f, 0.07f, 0.10f, 0.85f);

        GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        RectTransform viewportRect = viewportGo.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;
        Image vpImg = viewportGo.GetComponent<Image>();
        vpImg.color = new Color(1f, 1f, 1f, 0.01f);

        GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);
        RectTransform contentRect = contentGo.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;

        GridLayoutGroup grid = contentGo.GetComponent<GridLayoutGroup>();
        grid.cellSize = cellSize;
        grid.spacing = spacing;
        grid.padding = new RectOffset(20, 20, 20, 20);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = constraintCount;
        grid.childAlignment = TextAnchor.UpperCenter;

        ContentSizeFitter fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.scrollSensitivity = 35f;

        contentTransform = contentGo.transform;
        return scrollGo;
    }

    private static TextMeshProUGUI CreateText(
        Transform parent,
        string name,
        string content,
        TMP_FontAsset font,
        float fontSize,
        FontStyles style,
        Color color,
        TextAlignmentOptions alignment,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 offsetMin,
        Vector2 offsetMax)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;

        TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.text = content;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Button CreateButton(
        Transform parent,
        string name,
        string label,
        TMP_FontAsset font,
        Sprite sprite,
        Color bgColor,
        out TextMeshProUGUI labelTmp)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Image img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = bgColor;

        Button btn = go.GetComponent<Button>();
        btn.targetGraphic = img;

        labelTmp = CreateText(
            go.transform,
            "Label",
            label,
            font,
            18f,
            FontStyles.Bold,
            Color.white,
            TextAlignmentOptions.Center,
            Vector2.zero,
            Vector2.one,
            new Vector2(6f, 4f),
            new Vector2(-6f, -4f));
        return btn;
    }
}
