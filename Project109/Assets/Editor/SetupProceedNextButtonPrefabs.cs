using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [181] TopHUDPanel.prefab 우하단 VerticalLayoutGroup(BottomRightActionGroup)에
/// '다음으로 진행'(상단) + NodeReopenButton(하단)을 배치하고,
/// ExploreMap.prefab의 CloseUI Button을 우하단 (-36, 28), (220, 64) 1:1 대칭 스왑 슬롯으로
/// Unity 공식 직렬화(PrefabUtility)를 통해 갱신하는 에디터 도구입니다.
/// </summary>
public static class SetupProceedNextButtonPrefabs
{
    public const string TopHudPrefabPath = "Assets/Prefab/UI/TopHUDPanel.prefab";
    public const string ExploreMapPrefabPath = "Assets/Prefab/UI/NPC/Map/ExploreMap.prefab";
    public const string BottomRightGroupName = "BottomRightActionGroup";
    public const string ProceedNextButtonName = "ProceedNextButton";
    public const string NodeReopenButtonName = "NodeReopenButton";

    private static readonly Vector2 BottomRightAnchor = new Vector2(1f, 0f);
    private static readonly Vector2 BottomRightPivot = new Vector2(1f, 0f);
    private static readonly Vector2 BottomRightAnchoredPos = new Vector2(-36f, 28f);
    private static readonly Vector2 StandardActionButtonSize = new Vector2(220f, 64f);
    private const float StackSpacing = UIStyleTokens.SpaceSM; // 16px (8px 그리드 배수)

    [MenuItem("Tools/UI/Setup Card 181 Proceed Next & ExploreMap Close Button")]
    public static void RunAll()
    {
        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        SetupTopHudPrefab(baseFont, squareSprite);
        SetupExploreMapPrefab(baseFont, squareSprite);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[SetupProceedNextButtonPrefabs] TopHUDPanel.prefab 및 ExploreMap.prefab 직렬화 완료!");
    }

    private static void SetupTopHudPrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        EditPrefab(TopHudPrefabPath, root =>
        {
            TopHUDPanel topHud = root.GetComponent<TopHUDPanel>();
            if (topHud == null)
            {
                throw new InvalidOperationException("TopHUDPanel 컴포넌트를 찾을 수 없습니다.");
            }

            // 1. 우하단 세로 적층 컨테이너 (LowerRight, (-36, 28), spacing = 16px)
            Transform existingGroup = root.transform.Find(BottomRightGroupName);
            GameObject groupGo = existingGroup != null
                ? existingGroup.gameObject
                : new GameObject(BottomRightGroupName, typeof(RectTransform));
            groupGo.layer = 5; // UI
            groupGo.transform.SetParent(root.transform, false);
            groupGo.transform.SetAsLastSibling();

            RectTransform groupRt = groupGo.GetComponent<RectTransform>();
            groupRt.anchorMin = BottomRightAnchor;
            groupRt.anchorMax = BottomRightAnchor;
            groupRt.pivot = BottomRightPivot;
            groupRt.anchoredPosition = BottomRightAnchoredPos;
            groupRt.sizeDelta = StandardActionButtonSize;
            groupRt.localScale = Vector3.one;

            VerticalLayoutGroup vlg = groupGo.GetComponent<VerticalLayoutGroup>();
            if (vlg == null)
            {
                vlg = groupGo.AddComponent<VerticalLayoutGroup>();
            }
            vlg.childAlignment = TextAnchor.LowerRight;
            vlg.spacing = StackSpacing;
            vlg.padding = new RectOffset(0, 0, 0, 0);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;
            vlg.childScaleWidth = false;
            vlg.childScaleHeight = false;
            vlg.reverseArrangement = false;

            ContentSizeFitter fitter = groupGo.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = groupGo.AddComponent<ContentSizeFitter>();
            }
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 2. 상단 슬롯: ProceedNextButton ('다음으로 진행')
            Transform existingProceed = FindChildRecursive(root.transform, ProceedNextButtonName);
            GameObject proceedGo = existingProceed != null
                ? existingProceed.gameObject
                : new GameObject(
                    ProceedNextButtonName,
                    typeof(RectTransform),
                    typeof(Image),
                    typeof(Outline),
                    typeof(Button),
                    typeof(UIButtonSoundEmitter),
                    typeof(UIStyledButton),
                    typeof(LayoutElement));
            proceedGo.layer = 5;
            proceedGo.transform.SetParent(groupRt, false);

            ConfigureStackedActionButton(
                proceedGo,
                baseFont,
                squareSprite,
                UIButtonStyleVariant.Primary,
                defaultLabelText: "다음으로 진행");
            proceedGo.SetActive(false);

            // 3. 하단 슬롯: 기존 NodeReopenButton ('보상 확인(N)' / '재입장')을 컨테이너 하단으로 이동
            SerializedObject hudSo = new SerializedObject(topHud);
            Button existingReopenBtn = hudSo.FindProperty("nodeReopenButton").objectReferenceValue as Button;
            Transform reopenTr = existingReopenBtn != null
                ? existingReopenBtn.transform
                : FindChildRecursive(root.transform, NodeReopenButtonName);
            if (reopenTr == null)
            {
                throw new InvalidOperationException("TopHUDPanel.prefab에서 NodeReopenButton을 찾을 수 없습니다.");
            }

            GameObject reopenGo = reopenTr.gameObject;
            reopenGo.layer = 5;
            reopenGo.transform.SetParent(groupRt, false);

            RectTransform reopenRt = reopenGo.GetComponent<RectTransform>();
            reopenRt.anchorMin = new Vector2(0f, 1f);
            reopenRt.anchorMax = new Vector2(0f, 1f);
            reopenRt.pivot = new Vector2(0.5f, 0.5f);
            reopenRt.anchoredPosition = Vector2.zero;
            reopenRt.sizeDelta = StandardActionButtonSize;
            reopenRt.localScale = Vector3.one;

            Image reopenBg = reopenGo.GetComponent<Image>();
            if (reopenBg != null && squareSprite != null)
            {
                reopenBg.sprite = squareSprite;
                reopenBg.type = Image.Type.Simple;
                EditorUtility.SetDirty(reopenBg);
            }

            LayoutElement reopenLe = EnsureFixedButtonLayoutElement(reopenGo);
            EditorUtility.SetDirty(reopenLe);

            // 상단(0)=ProceedNextButton, 하단(1)=NodeReopenButton 순서 확정
            proceedGo.transform.SetSiblingIndex(0);
            reopenGo.transform.SetSiblingIndex(1);

            // 4. TopHUDPanel 직렬화 필드 바인딩 및 NodeReopenButton 라벨 레이어·패딩 표준화
            Button proceedBtn = proceedGo.GetComponent<Button>();
            TextMeshProUGUI proceedLabel = proceedGo.GetComponentInChildren<TextMeshProUGUI>(true);
            Button reopenBtn = reopenGo.GetComponent<Button>();
            TextMeshProUGUI reopenLabel = reopenGo.GetComponentInChildren<TextMeshProUGUI>(true);
            if (reopenLabel != null)
            {
                reopenLabel.gameObject.layer = 5;
                RectTransform reopenLabelRect = reopenLabel.GetComponent<RectTransform>();
                if (reopenLabelRect != null)
                {
                    reopenLabelRect.anchorMin = Vector2.zero;
                    reopenLabelRect.anchorMax = Vector2.one;
                    reopenLabelRect.pivot = new Vector2(0.5f, 0.5f);
                    reopenLabelRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceXS);
                    reopenLabelRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceXS);
                    EditorUtility.SetDirty(reopenLabelRect);
                }
                EditorUtility.SetDirty(reopenLabel.gameObject);
            }

            hudSo.FindProperty("bottomRightActionGroup").objectReferenceValue = groupRt;
            hudSo.FindProperty("proceedNextButton").objectReferenceValue = proceedBtn;
            hudSo.FindProperty("proceedNextButtonText").objectReferenceValue = proceedLabel;
            hudSo.FindProperty("nodeReopenButton").objectReferenceValue = reopenBtn;
            hudSo.FindProperty("nodeReopenButtonText").objectReferenceValue = reopenLabel;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(groupGo);
            EditorUtility.SetDirty(proceedGo);
            EditorUtility.SetDirty(reopenGo);
            EditorUtility.SetDirty(topHud);
        });
    }

    private static void SetupExploreMapPrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        EditPrefab(ExploreMapPrefabPath, root =>
        {
            ExploreMapUI mapUI = root.GetComponent<ExploreMapUI>();
            if (mapUI == null)
            {
                throw new InvalidOperationException("ExploreMapUI 컴포넌트를 찾을 수 없습니다.");
            }

            SerializedObject mapSo = new SerializedObject(mapUI);
            Button closeBtn = mapSo.FindProperty("closeButton").objectReferenceValue as Button;
            Transform closeTr = closeBtn != null
                ? closeBtn.transform
                : FindChildRecursive(root.transform, "CloseUI Button");
            if (closeTr == null)
            {
                throw new InvalidOperationException("ExploreMap.prefab에서 CloseUI Button을 찾을 수 없습니다.");
            }

            GameObject closeGo = closeTr.gameObject;
            closeGo.layer = 5;
            // TopHUDPanel과 동일한 전체 SafeArea 좌표계에서 1:1 대칭 스왑되도록 루트 직계 최상단으로 이동
            closeGo.transform.SetParent(root.transform, false);
            closeGo.transform.SetAsLastSibling();

            RectTransform closeRt = closeGo.GetComponent<RectTransform>();
            closeRt.anchorMin = BottomRightAnchor;
            closeRt.anchorMax = BottomRightAnchor;
            closeRt.pivot = BottomRightPivot;
            closeRt.anchoredPosition = BottomRightAnchoredPos;
            closeRt.sizeDelta = StandardActionButtonSize;
            closeRt.localScale = Vector3.one;

            ConfigureBottomActionButtonVisuals(
                closeGo,
                baseFont,
                squareSprite,
                UIButtonStyleVariant.Secondary,
                defaultLabelText: "닫기");

            mapSo.FindProperty("closeButton").objectReferenceValue = closeGo.GetComponent<Button>();
            mapSo.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(closeGo);
            EditorUtility.SetDirty(mapUI);
        });
    }

    private static void ConfigureStackedActionButton(
        GameObject buttonGo,
        TMP_FontAsset baseFont,
        Sprite squareSprite,
        UIButtonStyleVariant variant,
        string defaultLabelText)
    {
        RectTransform rt = buttonGo.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = StandardActionButtonSize;
        rt.localScale = Vector3.one;

        EnsureFixedButtonLayoutElement(buttonGo);
        ConfigureBottomActionButtonVisuals(buttonGo, baseFont, squareSprite, variant, defaultLabelText);
    }

    private static void ConfigureBottomActionButtonVisuals(
        GameObject buttonGo,
        TMP_FontAsset baseFont,
        Sprite squareSprite,
        UIButtonStyleVariant variant,
        string defaultLabelText)
    {
        Image bg = buttonGo.GetComponent<Image>();
        if (bg == null)
        {
            bg = buttonGo.AddComponent<Image>();
        }
        if (squareSprite != null)
        {
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
        }
        bg.raycastTarget = true;

        Outline outline = buttonGo.GetComponent<Outline>();
        if (outline == null)
        {
            outline = buttonGo.AddComponent<Outline>();
        }
        outline.useGraphicAlpha = false;

        Button button = buttonGo.GetComponent<Button>();
        if (button == null)
        {
            button = buttonGo.AddComponent<Button>();
        }
        button.targetGraphic = bg;

        if (buttonGo.GetComponent<UIButtonSoundEmitter>() == null)
        {
            buttonGo.AddComponent<UIButtonSoundEmitter>();
        }

        TextMeshProUGUI labelTmp = buttonGo.GetComponentInChildren<TextMeshProUGUI>(true);
        GameObject labelGo;
        if (labelTmp == null)
        {
            labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            labelGo.layer = buttonGo.layer;
            labelGo.transform.SetParent(buttonGo.transform, false);
            labelTmp = labelGo.GetComponent<TextMeshProUGUI>();
        }
        else
        {
            labelGo = labelTmp.gameObject;
            labelGo.layer = buttonGo.layer;
        }

        RectTransform labelRect = labelGo.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceXS);
        labelRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceXS);

        labelTmp.text = defaultLabelText;
        labelTmp.alignment = TextAlignmentOptions.Center;
        labelTmp.raycastTarget = false;
        labelTmp.margin = Vector4.zero;
        if (baseFont != null)
        {
            labelTmp.font = baseFont;
        }
        labelTmp.enableAutoSizing = false;
        labelTmp.fontSize = UIStyleTokens.BodyFontSize;
        SerializedObject tmpSo = new SerializedObject(labelTmp);
        SerializedProperty baseSizeProp = tmpSo.FindProperty("m_fontSizeBase");
        if (baseSizeProp != null)
        {
            baseSizeProp.floatValue = UIStyleTokens.BodyFontSize;
            tmpSo.ApplyModifiedPropertiesWithoutUndo();
        }

        UIStyledText styledText = labelGo.GetComponent<UIStyledText>();
        if (styledText == null)
        {
            styledText = labelGo.AddComponent<UIStyledText>();
        }
        SerializedObject textSo = new SerializedObject(styledText);
        textSo.FindProperty("typographyRole").enumValueIndex = (int)UITypographyRole.Body;
        textSo.FindProperty("overrideSemanticColor").boolValue = true;
        textSo.FindProperty("semanticColorRole").enumValueIndex = (int)UISemanticColorRole.Primary;
        textSo.FindProperty("targetText").objectReferenceValue = labelTmp;
        textSo.FindProperty("applyOnAwake").boolValue = true;
        textSo.ApplyModifiedPropertiesWithoutUndo();
        styledText.ApplyStyle();

        UIStyledButton styledButton = buttonGo.GetComponent<UIStyledButton>();
        if (styledButton == null)
        {
            styledButton = buttonGo.AddComponent<UIStyledButton>();
        }
        SerializedObject btnSo = new SerializedObject(styledButton);
        btnSo.FindProperty("variant").enumValueIndex = (int)variant;
        btnSo.FindProperty("targetButton").objectReferenceValue = button;
        btnSo.FindProperty("backgroundImage").objectReferenceValue = bg;
        btnSo.FindProperty("borderOutline").objectReferenceValue = outline;
        btnSo.FindProperty("labelText").objectReferenceValue = labelTmp;
        btnSo.FindProperty("labelTypography").enumValueIndex = (int)UITypographyRole.Body;
        btnSo.FindProperty("enableScaleFeedback").boolValue = true;
        btnSo.FindProperty("applyOnAwake").boolValue = true;
        btnSo.ApplyModifiedPropertiesWithoutUndo();
        styledButton.ApplyStyle();
    }

    private static LayoutElement EnsureFixedButtonLayoutElement(GameObject target)
    {
        LayoutElement le = target.GetComponent<LayoutElement>();
        if (le == null)
        {
            le = target.AddComponent<LayoutElement>();
        }
        le.minWidth = StandardActionButtonSize.x;
        le.preferredWidth = StandardActionButtonSize.x;
        le.minHeight = StandardActionButtonSize.y;
        le.preferredHeight = StandardActionButtonSize.y;
        le.flexibleWidth = 0f;
        le.flexibleHeight = 0f;
        return le;
    }

    private static void EditPrefab(string assetPath, Action<GameObject> editAction)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(assetPath);
        if (root == null)
        {
            throw new InvalidOperationException($"프리팹을 로드하지 못했습니다: {assetPath}");
        }

        try
        {
            editAction(root);
            PrefabUtility.SaveAsPrefabAsset(root, assetPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static Transform FindChildRecursive(Transform parent, string targetName)
    {
        if (parent == null) return null;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == targetName)
            {
                return child;
            }
            Transform found = FindChildRecursive(child, targetName);
            if (found != null)
            {
                return found;
            }
        }
        return null;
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
