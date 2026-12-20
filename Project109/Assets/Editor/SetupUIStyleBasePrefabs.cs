using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 다크 슬레이트 &amp; 골드 공통 UI 스타일 베이스 프리팹 3종
/// (UIStylePanelBase, UIStyleButtonBase, UIStyleDividerBase) 및
/// 공용 하단 슬롯 프리팹 2종 (CommonBottomActionButton, CommonPromptFooterBox)을
/// Assets/Prefab/UI/Common/에 생성·갱신하는 에디터 도구입니다.
/// </summary>
public static class SetupUIStyleBasePrefabs
{
    public const string CommonPrefabDir = "Assets/Prefab/UI/Common";
    public const string PanelBasePrefabPath = "Assets/Prefab/UI/Common/UIStylePanelBase.prefab";
    public const string ButtonBasePrefabPath = "Assets/Prefab/UI/Common/UIStyleButtonBase.prefab";
    public const string DividerBasePrefabPath = "Assets/Prefab/UI/Common/UIStyleDividerBase.prefab";
    public const string BottomActionButtonPrefabPath = "Assets/Prefab/UI/Common/CommonBottomActionButton.prefab";
    public const string PromptFooterBoxPrefabPath = "Assets/Prefab/UI/Common/CommonPromptFooterBox.prefab";

    // 기존 공용 하단 슬롯 기준값 (TopHUDPanel / RewardListCanvas / CardDeckCanvas / ShopNPCUI / UpgradeCardDeckCanvas SSOT)
    private static readonly Vector2 BottomActionAnchor = new Vector2(1f, 0f);
    private static readonly Vector2 BottomActionPivot = new Vector2(1f, 0f);
    private static readonly Vector2 BottomActionAnchoredPosition = new Vector2(-36f, 28f);
    private static readonly Vector2 BottomActionSize = new Vector2(220f, 64f);

    private static readonly Vector2 PromptFooterAnchor = new Vector2(0.5f, 0f);
    private static readonly Vector2 PromptFooterPivot = new Vector2(0.5f, 0f);
    private static readonly Vector2 PromptFooterAnchoredPosition = new Vector2(0f, 28f);
    private static readonly Vector2 PromptFooterSize = new Vector2(560f, 64f);

    [MenuItem("Tools/UI/Setup Common UI Style Base Prefabs")]
    public static string SetupAll()
    {
        if (!Directory.Exists(CommonPrefabDir))
        {
            Directory.CreateDirectory(CommonPrefabDir);
        }

        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        CreatePanelBasePrefab(squareSprite);
        CreateButtonBasePrefab(baseFont, squareSprite);
        CreateDividerBasePrefab(squareSprite);
        CreateBottomActionButtonPrefab(baseFont, squareSprite);
        CreatePromptFooterBoxPrefab(baseFont, squareSprite);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"Created/Updated UI style base prefabs: {PanelBasePrefabPath}, {ButtonBasePrefabPath}, {DividerBasePrefabPath}, {BottomActionButtonPrefabPath}, {PromptFooterBoxPrefabPath}";
        Debug.Log($"[SetupUIStyleBasePrefabs] {summary}");
        return summary;
    }

    [MenuItem("Tools/UI/Setup Common Bottom Slot Prefabs")]
    public static string SetupBottomSlotPrefabs()
    {
        if (!Directory.Exists(CommonPrefabDir))
        {
            Directory.CreateDirectory(CommonPrefabDir);
        }

        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        CreateBottomActionButtonPrefab(baseFont, squareSprite);
        CreatePromptFooterBoxPrefab(baseFont, squareSprite);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"Created/Updated bottom slot prefabs: {BottomActionButtonPrefabPath}, {PromptFooterBoxPrefabPath}";
        Debug.Log($"[SetupUIStyleBasePrefabs] {summary}");
        return summary;
    }

    private static void CreatePanelBasePrefab(Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "UIStylePanelBase",
            typeof(RectTransform),
            typeof(CanvasGroup),
            typeof(Image),
            typeof(Outline),
            typeof(UIStyledPanelSurface));

        try
        {
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(480f, 320f); // 8px 배수 (60x, 40x)

            Image bg = root.GetComponent<Image>();
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
            bg.raycastTarget = true;

            Outline outline = root.GetComponent<Outline>();
            outline.useGraphicAlpha = false;

            UIStyledPanelSurface surface = root.GetComponent<UIStyledPanelSurface>();
            SerializedObject so = new SerializedObject(surface);
            so.FindProperty("surfaceRole").enumValueIndex = (int)UISurfaceRole.Panel;
            so.FindProperty("targetImage").objectReferenceValue = bg;
            so.FindProperty("borderOutline").objectReferenceValue = outline;
            so.FindProperty("useBorder").boolValue = true;
            so.FindProperty("useAccentBorder").boolValue = false;
            so.FindProperty("borderThickness").floatValue = UIStyleTokens.BorderThin;
            so.FindProperty("applyOnAwake").boolValue = true;
            so.FindProperty("motionCanvasGroup").objectReferenceValue = root.GetComponent<CanvasGroup>();
            so.FindProperty("motionRectTransform").objectReferenceValue = rect;
            so.ApplyModifiedPropertiesWithoutUndo();

            surface.ApplyStyle();

            PrefabUtility.SaveAsPrefabAsset(root, PanelBasePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void CreateButtonBasePrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "UIStyleButtonBase",
            typeof(RectTransform),
            typeof(Image),
            typeof(Outline),
            typeof(Button),
            typeof(UIButtonSoundEmitter),
            typeof(UIStyledButton));

        try
        {
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(200f, 48f); // 8px 배수 (25x, 6x)

            Image bg = root.GetComponent<Image>();
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
            bg.raycastTarget = true;

            Outline outline = root.GetComponent<Outline>();
            outline.useGraphicAlpha = false;

            Button button = root.GetComponent<Button>();
            button.targetGraphic = bg;

            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            labelGo.transform.SetParent(root.transform, false);

            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceXS);
            labelRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceXS);

            TextMeshProUGUI labelTmp = labelGo.GetComponent<TextMeshProUGUI>();
            labelTmp.text = "버튼";
            labelTmp.alignment = TextAlignmentOptions.Center;
            labelTmp.raycastTarget = false;
            if (baseFont != null)
            {
                labelTmp.font = baseFont;
            }

            UIStyledText styledText = labelGo.GetComponent<UIStyledText>();
            SerializedObject textSo = new SerializedObject(styledText);
            textSo.FindProperty("typographyRole").enumValueIndex = (int)UITypographyRole.Body;
            textSo.FindProperty("overrideSemanticColor").boolValue = false;
            textSo.FindProperty("targetText").objectReferenceValue = labelTmp;
            textSo.FindProperty("applyOnAwake").boolValue = true;
            textSo.ApplyModifiedPropertiesWithoutUndo();
            styledText.ApplyStyle();

            UIStyledButton styledButton = root.GetComponent<UIStyledButton>();
            SerializedObject btnSo = new SerializedObject(styledButton);
            btnSo.FindProperty("variant").enumValueIndex = (int)UIButtonStyleVariant.Secondary;
            btnSo.FindProperty("targetButton").objectReferenceValue = button;
            btnSo.FindProperty("backgroundImage").objectReferenceValue = bg;
            btnSo.FindProperty("borderOutline").objectReferenceValue = outline;
            btnSo.FindProperty("labelText").objectReferenceValue = labelTmp;
            btnSo.FindProperty("labelTypography").enumValueIndex = (int)UITypographyRole.Body;
            btnSo.FindProperty("enableScaleFeedback").boolValue = true;
            btnSo.FindProperty("applyOnAwake").boolValue = true;
            btnSo.ApplyModifiedPropertiesWithoutUndo();
            styledButton.ApplyStyle();

            PrefabUtility.SaveAsPrefabAsset(root, ButtonBasePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void CreateDividerBasePrefab(Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "UIStyleDividerBase",
            typeof(RectTransform),
            typeof(Image),
            typeof(LayoutElement),
            typeof(UIStyledPanelSurface));

        try
        {
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(0f, UIStyleTokens.BorderThin);

            Image lineImage = root.GetComponent<Image>();
            lineImage.sprite = squareSprite;
            lineImage.type = Image.Type.Simple;
            lineImage.raycastTarget = false;

            LayoutElement layout = root.GetComponent<LayoutElement>();
            layout.minHeight = UIStyleTokens.BorderThin;
            layout.preferredHeight = UIStyleTokens.BorderThin;
            layout.flexibleWidth = 1f;

            UIStyledPanelSurface surface = root.GetComponent<UIStyledPanelSurface>();
            SerializedObject so = new SerializedObject(surface);
            so.FindProperty("surfaceRole").enumValueIndex = (int)UISurfaceRole.Divider;
            so.FindProperty("targetImage").objectReferenceValue = lineImage;
            so.FindProperty("useBorder").boolValue = false;
            so.FindProperty("useAccentBorder").boolValue = false;
            so.FindProperty("borderThickness").floatValue = UIStyleTokens.BorderThin;
            so.FindProperty("applyOnAwake").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            surface.ApplyStyle();

            PrefabUtility.SaveAsPrefabAsset(root, DividerBasePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void CreateBottomActionButtonPrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "CommonBottomActionButton",
            typeof(RectTransform),
            typeof(Image),
            typeof(Outline),
            typeof(Button),
            typeof(UIButtonSoundEmitter),
            typeof(UIStyledButton));

        try
        {
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.anchorMin = BottomActionAnchor;
            rect.anchorMax = BottomActionAnchor;
            rect.pivot = BottomActionPivot;
            rect.anchoredPosition = BottomActionAnchoredPosition;
            rect.sizeDelta = BottomActionSize;

            Image bg = root.GetComponent<Image>();
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
            bg.raycastTarget = true;

            Outline outline = root.GetComponent<Outline>();
            outline.useGraphicAlpha = false;

            Button button = root.GetComponent<Button>();
            button.targetGraphic = bg;

            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            labelGo.transform.SetParent(root.transform, false);

            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceXS);
            labelRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceXS);

            TextMeshProUGUI labelTmp = labelGo.GetComponent<TextMeshProUGUI>();
            labelTmp.text = "닫기";
            labelTmp.alignment = TextAlignmentOptions.Center;
            labelTmp.raycastTarget = false;
            if (baseFont != null)
            {
                labelTmp.font = baseFont;
            }

            UIStyledText styledText = labelGo.GetComponent<UIStyledText>();
            SerializedObject textSo = new SerializedObject(styledText);
            textSo.FindProperty("typographyRole").enumValueIndex = (int)UITypographyRole.Body;
            textSo.FindProperty("overrideSemanticColor").boolValue = false;
            textSo.FindProperty("targetText").objectReferenceValue = labelTmp;
            textSo.FindProperty("applyOnAwake").boolValue = true;
            textSo.ApplyModifiedPropertiesWithoutUndo();
            styledText.ApplyStyle();

            UIStyledButton styledButton = root.GetComponent<UIStyledButton>();
            SerializedObject btnSo = new SerializedObject(styledButton);
            btnSo.FindProperty("variant").enumValueIndex = (int)UIButtonStyleVariant.Secondary;
            btnSo.FindProperty("targetButton").objectReferenceValue = button;
            btnSo.FindProperty("backgroundImage").objectReferenceValue = bg;
            btnSo.FindProperty("borderOutline").objectReferenceValue = outline;
            btnSo.FindProperty("labelText").objectReferenceValue = labelTmp;
            btnSo.FindProperty("labelTypography").enumValueIndex = (int)UITypographyRole.Body;
            btnSo.FindProperty("enableScaleFeedback").boolValue = true;
            btnSo.FindProperty("applyOnAwake").boolValue = true;
            btnSo.ApplyModifiedPropertiesWithoutUndo();
            styledButton.ApplyStyle();

            PrefabUtility.SaveAsPrefabAsset(root, BottomActionButtonPrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void CreatePromptFooterBoxPrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "CommonPromptFooterBox",
            typeof(RectTransform),
            typeof(Image),
            typeof(Outline),
            typeof(UIStyledPanelSurface));

        try
        {
            RectTransform rect = root.GetComponent<RectTransform>();
            rect.anchorMin = PromptFooterAnchor;
            rect.anchorMax = PromptFooterAnchor;
            rect.pivot = PromptFooterPivot;
            rect.anchoredPosition = PromptFooterAnchoredPosition;
            rect.sizeDelta = PromptFooterSize;

            Image bg = root.GetComponent<Image>();
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
            bg.raycastTarget = false;

            Outline outline = root.GetComponent<Outline>();
            outline.useGraphicAlpha = false;

            UIStyledPanelSurface surface = root.GetComponent<UIStyledPanelSurface>();
            SerializedObject so = new SerializedObject(surface);
            so.FindProperty("surfaceRole").enumValueIndex = (int)UISurfaceRole.Panel;
            so.FindProperty("targetImage").objectReferenceValue = bg;
            so.FindProperty("borderOutline").objectReferenceValue = outline;
            so.FindProperty("useBorder").boolValue = true;
            so.FindProperty("useAccentBorder").boolValue = false;
            so.FindProperty("borderThickness").floatValue = UIStyleTokens.BorderThin;
            so.FindProperty("applyOnAwake").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            surface.ApplyStyle();

            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            labelGo.transform.SetParent(root.transform, false);

            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceXS);
            labelRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceXS);

            TextMeshProUGUI labelTmp = labelGo.GetComponent<TextMeshProUGUI>();
            labelTmp.text = "항목을 선택해주세요";
            labelTmp.alignment = TextAlignmentOptions.Center;
            labelTmp.raycastTarget = false;
            if (baseFont != null)
            {
                labelTmp.font = baseFont;
            }

            UIStyledText styledText = labelGo.GetComponent<UIStyledText>();
            SerializedObject textSo = new SerializedObject(styledText);
            textSo.FindProperty("typographyRole").enumValueIndex = (int)UITypographyRole.Body;
            textSo.FindProperty("overrideSemanticColor").boolValue = false;
            textSo.FindProperty("targetText").objectReferenceValue = labelTmp;
            textSo.FindProperty("applyOnAwake").boolValue = true;
            textSo.ApplyModifiedPropertiesWithoutUndo();
            styledText.ApplyStyle();

            PrefabUtility.SaveAsPrefabAsset(root, PromptFooterBoxPrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static TMP_FontAsset ResolveBaseFont()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Font/NEXON Lv2 Gothic OTF SDF.asset");
        if (font != null)
        {
            return font;
        }

        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Font/LINESeedKR-Rg SDF.asset");
        if (font != null)
        {
            return font;
        }

        return TMPFontUtility.ResolveDefaultFont();
    }
}
