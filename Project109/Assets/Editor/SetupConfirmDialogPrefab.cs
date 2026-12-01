using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 공용 2버튼 확인/경고 팝업(ConfirmDialog.prefab)을 생성·갱신하고
/// Addressables(UI_Prefabs) 그룹에 자동 등록하는 에디터 도구입니다.
/// </summary>
public static class SetupConfirmDialogPrefab
{
    private const string PrefabDir = "Assets/Prefab/UI";
    private const string PrefabPath = "Assets/Prefab/UI/ConfirmDialog.prefab";

    [MenuItem("Tools/UI/Setup ConfirmDialog Prefab")]
    public static string SetupAll()
    {
        if (!Directory.Exists(PrefabDir))
        {
            Directory.CreateDirectory(PrefabDir);
        }

        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        GameObject root = new GameObject("ConfirmDialog", typeof(RectTransform), typeof(Image), typeof(UIDialogPanel));
        try
        {
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;

            Image dimmer = root.GetComponent<Image>();
            dimmer.sprite = squareSprite;
            dimmer.color = new Color(0f, 0f, 0f, 0.72f);
            dimmer.raycastTarget = true;

            // 중앙 모달 창 (780 x 440)
            GameObject windowGo = new GameObject("Window", typeof(RectTransform), typeof(Image));
            windowGo.transform.SetParent(root.transform, false);
            RectTransform windowRect = windowGo.GetComponent<RectTransform>();
            windowRect.anchorMin = new Vector2(0.5f, 0.5f);
            windowRect.anchorMax = new Vector2(0.5f, 0.5f);
            windowRect.pivot = new Vector2(0.5f, 0.5f);
            windowRect.sizeDelta = new Vector2(780f, 440f);
            Image windowImg = windowGo.GetComponent<Image>();
            windowImg.sprite = squareSprite;
            windowImg.color = new Color(0.11f, 0.13f, 0.17f, 0.98f);

            // 제목 텍스트
            TextMeshProUGUI titleTmp = CreateText(
                windowGo.transform,
                "TitleText",
                "알림",
                baseFont,
                28f,
                FontStyles.Bold,
                new Color(0.98f, 0.88f, 0.60f, 1f),
                TextAlignmentOptions.Center,
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(32f, -76f),
                new Vector2(-32f, -20f));

            // 본문 메시지 텍스트
            TextMeshProUGUI messageTmp = CreateText(
                windowGo.transform,
                "MessageText",
                "내용이 표시됩니다.",
                baseFont,
                20f,
                FontStyles.Normal,
                new Color(0.92f, 0.94f, 0.97f, 1f),
                TextAlignmentOptions.TopLeft,
                new Vector2(0f, 0f),
                new Vector2(1f, 1f),
                new Vector2(36f, 108f),
                new Vector2(-36f, -92f));
            messageTmp.enableWordWrapping = true;

            // 하단 버튼 컨테이너
            GameObject buttonRow = new GameObject("ButtonRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            buttonRow.transform.SetParent(windowGo.transform, false);
            RectTransform rowRect = buttonRow.GetComponent<RectTransform>();
            rowRect.anchorMin = new Vector2(0f, 0f);
            rowRect.anchorMax = new Vector2(1f, 0f);
            rowRect.offsetMin = new Vector2(36f, 26f);
            rowRect.offsetMax = new Vector2(-36f, 86f);
            HorizontalLayoutGroup hlg = buttonRow.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            Button cancelButton = CreateButton(buttonRow.transform, "CancelButton", "취소", baseFont, squareSprite, new Color(0.28f, 0.32f, 0.40f, 1f), out TextMeshProUGUI cancelTmp);
            Button confirmButton = CreateButton(buttonRow.transform, "ConfirmButton", "확인", baseFont, squareSprite, new Color(0.68f, 0.24f, 0.24f, 1f), out TextMeshProUGUI confirmTmp);

            // UIDialogPanel 직렬화 필드 바인딩
            UIDialogPanel dialogPanel = root.GetComponent<UIDialogPanel>();
            SerializedObject so = new SerializedObject(dialogPanel);
            so.FindProperty("uiLayerType").enumValueIndex = (int)UILayerType.Popup;
            so.FindProperty("blockWorldInput").boolValue = true;
            so.FindProperty("titleText").objectReferenceValue = titleTmp;
            so.FindProperty("messageText").objectReferenceValue = messageTmp;
            so.FindProperty("confirmButton").objectReferenceValue = confirmButton;
            so.FindProperty("cancelButton").objectReferenceValue = cancelButton;
            so.FindProperty("confirmButtonText").objectReferenceValue = confirmTmp;
            so.FindProperty("cancelButtonText").objectReferenceValue = cancelTmp;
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

        string summary = $"[SetupConfirmDialogPrefab] {PrefabPath} 생성 및 Addressables UI_Prefabs 등록 완료";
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
            20f,
            FontStyles.Bold,
            Color.white,
            TextAlignmentOptions.Center,
            Vector2.zero,
            Vector2.one,
            new Vector2(8f, 4f),
            new Vector2(-8f, -4f));
        return btn;
    }
}
