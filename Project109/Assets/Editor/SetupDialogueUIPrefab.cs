using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [122-2] 다크 슬레이트 &amp; 골드 공통 스타일 기반으로
/// DialogueUI.prefab 및 EventChoiceButton.prefab을 Unity 직렬화 파이프라인으로 재구축하는 에디터 도구입니다.
/// </summary>
public static class SetupDialogueUIPrefab
{
    public const string DialoguePrefabPath = "Assets/Prefab/UI/NPC/DialogueUI.prefab";
    public const string ChoiceButtonPrefabPath = "Assets/Prefab/UI/NPC/EventUI/EventChoiceButton.prefab";

    [MenuItem("Tools/UI/Setup Renewed Dialogue UI Prefabs")]
    public static string SetupAll()
    {
        EnsureDirectory(Path.GetDirectoryName(ChoiceButtonPrefabPath));
        EnsureDirectory(Path.GetDirectoryName(DialoguePrefabPath));

        TMP_FontAsset baseFont = ResolveBaseFont();
        Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resource/Square.png");

        GameObject choiceButtonPrefab = BuildChoiceButtonPrefab(baseFont, squareSprite);
        BuildDialogueUIPrefab(baseFont, squareSprite, choiceButtonPrefab);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"Rebuilt renewed Dialogue UI prefabs: {ChoiceButtonPrefabPath}, {DialoguePrefabPath}";
        Debug.Log($"[SetupDialogueUIPrefab] {summary}");
        return summary;
    }

    private static GameObject BuildChoiceButtonPrefab(TMP_FontAsset baseFont, Sprite squareSprite)
    {
        GameObject root = new GameObject(
            "EventChoiceButton",
            typeof(RectTransform),
            typeof(Image),
            typeof(Outline),
            typeof(Button),
            typeof(UIButtonSoundEmitter),
            typeof(UIStyledButton),
            typeof(DialogueChoiceButtonUI),
            typeof(LayoutElement),
            typeof(VerticalLayoutGroup));

        try
        {
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.sizeDelta = new Vector2(680f, 64f); // 8px 배수 (85x, 8x)

            Image bg = root.GetComponent<Image>();
            bg.sprite = squareSprite;
            bg.type = Image.Type.Simple;
            bg.raycastTarget = true;

            Outline outline = root.GetComponent<Outline>();
            outline.useGraphicAlpha = false;

            Button button = root.GetComponent<Button>();
            button.targetGraphic = bg;

            LayoutElement layoutElement = root.GetComponent<LayoutElement>();
            layoutElement.minHeight = 64f; // 8px x 8
            layoutElement.flexibleWidth = 1f;

            VerticalLayoutGroup rootLayout = root.GetComponent<VerticalLayoutGroup>();
            rootLayout.padding = new RectOffset(0, 0, 0, 0);
            rootLayout.spacing = 0f;
            rootLayout.childAlignment = TextAnchor.MiddleLeft;
            rootLayout.childControlWidth = true;
            rootLayout.childControlHeight = true;
            rootLayout.childForceExpandWidth = true;
            rootLayout.childForceExpandHeight = true;

            // 순차 등장 슬라이드/페이드 전용 내부 컨테이너 (VerticalLayoutGroup 충돌 방지)
            GameObject contentRootGo = new GameObject(
                "ContentRoot",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(VerticalLayoutGroup));
            contentRootGo.transform.SetParent(root.transform, false);

            RectTransform contentRect = contentRootGo.GetComponent<RectTransform>();
            contentRect.anchorMin = Vector2.zero;
            contentRect.anchorMax = Vector2.one;
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;

            CanvasGroup contentCanvasGroup = contentRootGo.GetComponent<CanvasGroup>();
            contentCanvasGroup.alpha = 1f;

            VerticalLayoutGroup contentLayout = contentRootGo.GetComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(
                (int)UIStyleTokens.SpaceMD,
                (int)UIStyleTokens.SpaceMD,
                (int)UIStyleTokens.SpaceSM,
                (int)UIStyleTokens.SpaceSM); // 24 / 24 / 16 / 16 (8px 배수)
            contentLayout.spacing = UIStyleTokens.SpaceXS; // 8px
            contentLayout.childAlignment = TextAnchor.MiddleLeft;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;

            // 선택지 제목 (Body 18pt, 첫 번째 TextMeshProUGUI 유지)
            GameObject titleGo = new GameObject("TitleText", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            titleGo.transform.SetParent(contentRootGo.transform, false);

            TextMeshProUGUI titleTmp = titleGo.GetComponent<TextMeshProUGUI>();
            titleTmp.text = "선택지";
            titleTmp.alignment = TextAlignmentOptions.MidlineLeft;
            titleTmp.textWrappingMode = TextWrappingModes.Normal;
            titleTmp.raycastTarget = false;
            if (baseFont != null)
            {
                titleTmp.font = baseFont;
            }

            ConfigureStyledText(titleGo.GetComponent<UIStyledText>(), titleTmp, UITypographyRole.Body, overrideColor: false, UISemanticColorRole.Primary);

            // 선택지 조건/결과 태그 (Caption 14pt)
            GameObject tagGo = new GameObject("TagText", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            tagGo.transform.SetParent(contentRootGo.transform, false);

            TextMeshProUGUI tagTmp = tagGo.GetComponent<TextMeshProUGUI>();
            tagTmp.text = string.Empty;
            tagTmp.alignment = TextAlignmentOptions.MidlineLeft;
            tagTmp.textWrappingMode = TextWrappingModes.Normal;
            tagTmp.raycastTarget = false;
            if (baseFont != null)
            {
                tagTmp.font = baseFont;
            }

            ConfigureStyledText(tagGo.GetComponent<UIStyledText>(), tagTmp, UITypographyRole.Caption, overrideColor: false, UISemanticColorRole.Secondary);
            tagGo.SetActive(false);

            // UIStyledButton 바인딩
            UIStyledButton styledButton = root.GetComponent<UIStyledButton>();
            SerializedObject styledBtnSo = new SerializedObject(styledButton);
            styledBtnSo.FindProperty("variant").enumValueIndex = (int)UIButtonStyleVariant.Secondary;
            styledBtnSo.FindProperty("targetButton").objectReferenceValue = button;
            styledBtnSo.FindProperty("backgroundImage").objectReferenceValue = bg;
            styledBtnSo.FindProperty("borderOutline").objectReferenceValue = outline;
            styledBtnSo.FindProperty("labelText").objectReferenceValue = titleTmp;
            styledBtnSo.FindProperty("labelTypography").enumValueIndex = (int)UITypographyRole.Body;
            styledBtnSo.FindProperty("enableScaleFeedback").boolValue = true;
            styledBtnSo.FindProperty("applyOnAwake").boolValue = true;
            styledBtnSo.ApplyModifiedPropertiesWithoutUndo();
            styledButton.ApplyStyle();

            // DialogueChoiceButtonUI 바인딩
            DialogueChoiceButtonUI choiceView = root.GetComponent<DialogueChoiceButtonUI>();
            SerializedObject choiceSo = new SerializedObject(choiceView);
            choiceSo.FindProperty("button").objectReferenceValue = button;
            choiceSo.FindProperty("styledButton").objectReferenceValue = styledButton;
            choiceSo.FindProperty("contentCanvasGroup").objectReferenceValue = contentCanvasGroup;
            choiceSo.FindProperty("contentRoot").objectReferenceValue = contentRect;
            choiceSo.FindProperty("titleText").objectReferenceValue = titleTmp;
            choiceSo.FindProperty("tagText").objectReferenceValue = tagTmp;
            choiceSo.ApplyModifiedPropertiesWithoutUndo();

            return PrefabUtility.SaveAsPrefabAsset(root, ChoiceButtonPrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void BuildDialogueUIPrefab(TMP_FontAsset baseFont, Sprite squareSprite, GameObject choiceButtonPrefab)
    {
        GameObject root = new GameObject(
            "DialogueUI",
            typeof(RectTransform),
            typeof(CanvasGroup),
            typeof(DialogueUI));

        try
        {
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;

            CanvasGroup rootCanvasGroup = root.GetComponent<CanvasGroup>();
            rootCanvasGroup.alpha = 1f;

            // 1. 전체 화면 투명 클릭 캐처 (어디를 클릭해도 대사 진행/스킵)
            GameObject clickCatcherGo = new GameObject("ClickCatcherBackdrop", typeof(RectTransform), typeof(Image));
            clickCatcherGo.transform.SetParent(root.transform, false);
            StretchFull(clickCatcherGo.GetComponent<RectTransform>());
            Image clickCatcherImage = clickCatcherGo.GetComponent<Image>();
            clickCatcherImage.color = new Color(0f, 0f, 0f, 0f);
            clickCatcherImage.raycastTarget = true;

            // 2. 좌/우 2슬롯 화자 초상화 레이어 (하단 대화창 바로 위)
            GameObject portraitLayerGo = new GameObject("PortraitLayer", typeof(RectTransform));
            portraitLayerGo.transform.SetParent(root.transform, false);
            RectTransform portraitLayerRect = portraitLayerGo.GetComponent<RectTransform>();
            portraitLayerRect.anchorMin = new Vector2(0.5f, 0f);
            portraitLayerRect.anchorMax = new Vector2(0.5f, 0f);
            portraitLayerRect.pivot = new Vector2(0.5f, 0f);
            portraitLayerRect.anchoredPosition = new Vector2(0f, 264f); // 24(여백) + 240(대화창) = 264 (8px x 33)
            portraitLayerRect.sizeDelta = new Vector2(1280f, 224f); // 8px 배수 (160x, 28x)

            DialoguePortraitSlotUI leftSlot = BuildPortraitSlot("LeftPortraitSlot", portraitLayerGo.transform, isRightSlot: false, squareSprite);
            DialoguePortraitSlotUI rightSlot = BuildPortraitSlot("RightPortraitSlot", portraitLayerGo.transform, isRightSlot: true, squareSprite);

            // 3. 하단 대화창 (다크 슬레이트 & 골드 패널, 8px 배수 치수)
            GameObject dialogueBoxGo = new GameObject(
                "DialogueBox",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(Image),
                typeof(Outline),
                typeof(UIStyledPanelSurface));
            dialogueBoxGo.transform.SetParent(root.transform, false);

            RectTransform dialogueBoxRect = dialogueBoxGo.GetComponent<RectTransform>();
            dialogueBoxRect.anchorMin = new Vector2(0.5f, 0f);
            dialogueBoxRect.anchorMax = new Vector2(0.5f, 0f);
            dialogueBoxRect.pivot = new Vector2(0.5f, 0f);
            dialogueBoxRect.anchoredPosition = new Vector2(0f, UIStyleTokens.SpaceMD); // 24px
            dialogueBoxRect.sizeDelta = new Vector2(1280f, 240f); // 8px 배수 (160x, 30x)

            CanvasGroup dialogueBoxCanvasGroup = dialogueBoxGo.GetComponent<CanvasGroup>();
            dialogueBoxCanvasGroup.alpha = 1f;

            Image dialogueBoxBg = dialogueBoxGo.GetComponent<Image>();
            dialogueBoxBg.sprite = squareSprite;
            dialogueBoxBg.type = Image.Type.Simple;
            dialogueBoxBg.raycastTarget = true;

            Outline dialogueBoxOutline = dialogueBoxGo.GetComponent<Outline>();
            dialogueBoxOutline.useGraphicAlpha = false;

            UIStyledPanelSurface dialogueBoxSurface = dialogueBoxGo.GetComponent<UIStyledPanelSurface>();
            ConfigurePanelSurface(dialogueBoxSurface, UISurfaceRole.Panel, dialogueBoxBg, dialogueBoxOutline, useBorder: true, useAccentBorder: false, UIStyleTokens.BorderThin);

            // 3-1. 대화창 내부 좌측 상단 고정 이름표 (세로 강조 바 4px + 굵은 화자명 26pt)
            GameObject speakerHeaderGo = new GameObject("SpeakerHeader", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            speakerHeaderGo.transform.SetParent(dialogueBoxGo.transform, false);

            RectTransform speakerHeaderRect = speakerHeaderGo.GetComponent<RectTransform>();
            speakerHeaderRect.anchorMin = new Vector2(0f, 1f);
            speakerHeaderRect.anchorMax = new Vector2(1f, 1f);
            speakerHeaderRect.pivot = new Vector2(0f, 1f);
            speakerHeaderRect.offsetMin = new Vector2(UIStyleTokens.SpaceMD, -56f); // top 24, height 32
            speakerHeaderRect.offsetMax = new Vector2(-UIStyleTokens.SpaceMD, -UIStyleTokens.SpaceMD);

            HorizontalLayoutGroup speakerHeaderLayout = speakerHeaderGo.GetComponent<HorizontalLayoutGroup>();
            speakerHeaderLayout.spacing = UIStyleTokens.SpaceXS; // 8px
            speakerHeaderLayout.childAlignment = TextAnchor.MiddleLeft;
            speakerHeaderLayout.childControlWidth = false;
            speakerHeaderLayout.childControlHeight = false;
            speakerHeaderLayout.childForceExpandWidth = false;
            speakerHeaderLayout.childForceExpandHeight = false;

            GameObject accentBarGo = new GameObject("SpeakerAccentBar", typeof(RectTransform), typeof(Image), typeof(UIStyledPanelSurface));
            accentBarGo.transform.SetParent(speakerHeaderGo.transform, false);
            RectTransform accentBarRect = accentBarGo.GetComponent<RectTransform>();
            accentBarRect.sizeDelta = new Vector2(UIStyleTokens.AccentBarWidth, UIStyleTokens.SpaceMD); // 4px x 24px
            Image accentBarImage = accentBarGo.GetComponent<Image>();
            accentBarImage.sprite = squareSprite;
            accentBarImage.type = Image.Type.Simple;
            accentBarImage.raycastTarget = false;
            ConfigurePanelSurface(accentBarGo.GetComponent<UIStyledPanelSurface>(), UISurfaceRole.AccentBar, accentBarImage, null, useBorder: false, useAccentBorder: false, UIStyleTokens.BorderThin);

            GameObject speakerNameGo = new GameObject("SpeakerNameText", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            speakerNameGo.transform.SetParent(speakerHeaderGo.transform, false);
            RectTransform speakerNameRect = speakerNameGo.GetComponent<RectTransform>();
            speakerNameRect.sizeDelta = new Vector2(960f, UIStyleTokens.SpaceLG); // 960 x 32 (8px 배수)

            TextMeshProUGUI speakerNameTmp = speakerNameGo.GetComponent<TextMeshProUGUI>();
            speakerNameTmp.text = "화자";
            speakerNameTmp.alignment = TextAlignmentOptions.MidlineLeft; // 항상 좌측 정렬 고정
            speakerNameTmp.raycastTarget = false;
            if (baseFont != null)
            {
                speakerNameTmp.font = baseFont;
            }
            ConfigureStyledText(speakerNameGo.GetComponent<UIStyledText>(), speakerNameTmp, UITypographyRole.Header, overrideColor: false, UISemanticColorRole.Primary);

            // 3-2. 1px 얇은 구분선 (이름표 아래 8px)
            GameObject dividerGo = new GameObject("HeaderDivider", typeof(RectTransform), typeof(Image), typeof(UIStyledPanelSurface));
            dividerGo.transform.SetParent(dialogueBoxGo.transform, false);
            RectTransform dividerRect = dividerGo.GetComponent<RectTransform>();
            dividerRect.anchorMin = new Vector2(0f, 1f);
            dividerRect.anchorMax = new Vector2(1f, 1f);
            dividerRect.pivot = new Vector2(0.5f, 1f);
            dividerRect.offsetMin = new Vector2(UIStyleTokens.SpaceMD, -65f); // top 64px, height 1px
            dividerRect.offsetMax = new Vector2(-UIStyleTokens.SpaceMD, -64f);

            Image dividerImage = dividerGo.GetComponent<Image>();
            dividerImage.sprite = squareSprite;
            dividerImage.type = Image.Type.Simple;
            dividerImage.raycastTarget = false;
            ConfigurePanelSurface(dividerGo.GetComponent<UIStyledPanelSurface>(), UISurfaceRole.Divider, dividerImage, null, useBorder: false, useAccentBorder: false, UIStyleTokens.BorderThin);

            // 3-3. 본문 텍스트 (구분선 아래 16px, 좌/하단 24px, 우측 64px 여백)
            GameObject descGo = new GameObject("DescriptionText", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
            descGo.transform.SetParent(dialogueBoxGo.transform, false);
            RectTransform descRect = descGo.GetComponent<RectTransform>();
            descRect.anchorMin = Vector2.zero;
            descRect.anchorMax = Vector2.one;
            descRect.offsetMin = new Vector2(UIStyleTokens.SpaceMD, UIStyleTokens.SpaceMD); // 24, 24
            descRect.offsetMax = new Vector2(-64f, -80f); // 8px 배수 (-8x, -10x)

            TextMeshProUGUI descTmp = descGo.GetComponent<TextMeshProUGUI>();
            descTmp.text = string.Empty;
            descTmp.alignment = TextAlignmentOptions.TopLeft;
            descTmp.textWrappingMode = TextWrappingModes.Normal;
            descTmp.raycastTarget = false;
            if (baseFont != null)
            {
                descTmp.font = baseFont;
            }
            ConfigureStyledText(descGo.GetComponent<UIStyledText>(), descTmp, UITypographyRole.Body, overrideColor: false, UISemanticColorRole.Primary);

            // 3-4. 하단 우측 '다음(▼)' 대기 인디케이터 버튼
            GameObject indicatorGo = new GameObject(
                "AdvanceIndicatorButton",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(Image),
                typeof(Button),
                typeof(UIButtonSoundEmitter));
            indicatorGo.transform.SetParent(dialogueBoxGo.transform, false);

            RectTransform indicatorRect = indicatorGo.GetComponent<RectTransform>();
            indicatorRect.anchorMin = new Vector2(1f, 0f);
            indicatorRect.anchorMax = new Vector2(1f, 0f);
            indicatorRect.pivot = new Vector2(1f, 0f);
            indicatorRect.anchoredPosition = new Vector2(-UIStyleTokens.SpaceMD, UIStyleTokens.SpaceSM); // -24, 16 (8px 배수)
            indicatorRect.sizeDelta = new Vector2(40f, 32f); // 8px 배수 (5x, 4x)

            CanvasGroup indicatorCanvasGroup = indicatorGo.GetComponent<CanvasGroup>();
            indicatorCanvasGroup.alpha = 1f;

            Image indicatorHitImage = indicatorGo.GetComponent<Image>();
            indicatorHitImage.color = new Color(0f, 0f, 0f, 0f);
            indicatorHitImage.raycastTarget = true;

            Button indicatorButton = indicatorGo.GetComponent<Button>();
            indicatorButton.targetGraphic = indicatorHitImage;
            indicatorButton.transition = Selectable.Transition.None;

            GameObject indicatorLabelGo = new GameObject("IndicatorLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
            indicatorLabelGo.transform.SetParent(indicatorGo.transform, false);
            StretchFull(indicatorLabelGo.GetComponent<RectTransform>());
            TextMeshProUGUI indicatorLabelTmp = indicatorLabelGo.GetComponent<TextMeshProUGUI>();
            indicatorLabelTmp.text = "▼";
            indicatorLabelTmp.alignment = TextAlignmentOptions.Center;
            indicatorLabelTmp.fontSize = UIStyleTokens.BodyFontSize;
            indicatorLabelTmp.fontStyle = FontStyles.Bold;
            indicatorLabelTmp.color = UIStyleTokens.AccentGold;
            indicatorLabelTmp.raycastTarget = false;
            if (baseFont != null)
            {
                indicatorLabelTmp.font = baseFont;
            }

            // 4. 선택지 대기 시 배경 + 하단 대화창 소프트 딤드 오버레이 (ChoiceContainer 바로 아래 배치)
            GameObject dimOverlayGo = new GameObject("ChoiceDimOverlay", typeof(RectTransform), typeof(Image));
            dimOverlayGo.transform.SetParent(root.transform, false);
            StretchFull(dimOverlayGo.GetComponent<RectTransform>());
            Image dimOverlayImage = dimOverlayGo.GetComponent<Image>();
            dimOverlayImage.sprite = squareSprite;
            dimOverlayImage.type = Image.Type.Simple;
            dimOverlayImage.color = new Color(UIStyleTokens.DimFocusOverlay.r, UIStyleTokens.DimFocusOverlay.g, UIStyleTokens.DimFocusOverlay.b, 0f);
            dimOverlayImage.raycastTarget = false;
            dimOverlayImage.enabled = false;

            // 5. 화면 중앙 선택지 컨테이너 (하단 대화창 위쪽 중앙에 세로 리스트)
            GameObject choiceContainerGo = new GameObject(
                "ChoiceContainer",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter));
            choiceContainerGo.transform.SetParent(root.transform, false);

            RectTransform choiceContainerRect = choiceContainerGo.GetComponent<RectTransform>();
            choiceContainerRect.anchorMin = new Vector2(0.5f, 0.5f);
            choiceContainerRect.anchorMax = new Vector2(0.5f, 0.5f);
            choiceContainerRect.pivot = new Vector2(0.5f, 0.5f);
            choiceContainerRect.anchoredPosition = new Vector2(0f, 80f); // 8px x 10 (하단 대화창 위 중앙)
            choiceContainerRect.sizeDelta = new Vector2(680f, 0f); // 8px x 85

            CanvasGroup choiceContainerCanvasGroup = choiceContainerGo.GetComponent<CanvasGroup>();
            choiceContainerCanvasGroup.alpha = 1f;

            VerticalLayoutGroup choiceLayout = choiceContainerGo.GetComponent<VerticalLayoutGroup>();
            choiceLayout.padding = new RectOffset(0, 0, 0, 0);
            choiceLayout.spacing = UIStyleTokens.SpaceSM; // 16px
            choiceLayout.childAlignment = TextAnchor.MiddleCenter;
            choiceLayout.childControlWidth = true;
            choiceLayout.childControlHeight = true;
            choiceLayout.childForceExpandWidth = true;
            choiceLayout.childForceExpandHeight = false;

            ContentSizeFitter choiceFitter = choiceContainerGo.GetComponent<ContentSizeFitter>();
            choiceFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            choiceFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            choiceContainerGo.SetActive(false);

            // DialogueUI 직렬화 참조 바인딩
            DialogueUI dialogueUI = root.GetComponent<DialogueUI>();
            SerializedObject uiSo = new SerializedObject(dialogueUI);
            uiSo.FindProperty("uiLayerType").enumValueIndex = (int)UILayerType.Normal;
            uiSo.FindProperty("blockWorldInput").boolValue = true;
            uiSo.FindProperty("description").objectReferenceValue = descTmp;
            uiSo.FindProperty("eventButtonSpawnPoint").objectReferenceValue = choiceContainerGo.transform;
            uiSo.FindProperty("eventButtonPrefab").objectReferenceValue = choiceButtonPrefab;
            uiSo.FindProperty("rootCanvasGroup").objectReferenceValue = rootCanvasGroup;
            uiSo.FindProperty("dialogueBoxRect").objectReferenceValue = dialogueBoxRect;
            uiSo.FindProperty("dialogueBoxCanvasGroup").objectReferenceValue = dialogueBoxCanvasGroup;
            uiSo.FindProperty("choiceDimOverlay").objectReferenceValue = dimOverlayImage;
            uiSo.FindProperty("choiceContainerRoot").objectReferenceValue = choiceContainerGo;
            uiSo.FindProperty("choiceContainerCanvasGroup").objectReferenceValue = choiceContainerCanvasGroup;
            uiSo.FindProperty("speakerHeaderRoot").objectReferenceValue = speakerHeaderGo;
            uiSo.FindProperty("speakerAccentBar").objectReferenceValue = accentBarImage;
            uiSo.FindProperty("speakerNameText").objectReferenceValue = speakerNameTmp;
            uiSo.FindProperty("headerDivider").objectReferenceValue = dividerImage;
            uiSo.FindProperty("advanceIndicatorButton").objectReferenceValue = indicatorButton;
            uiSo.FindProperty("advanceIndicatorCanvasGroup").objectReferenceValue = indicatorCanvasGroup;
            uiSo.FindProperty("advanceIndicatorRect").objectReferenceValue = indicatorRect;
            uiSo.FindProperty("advanceIndicatorLabel").objectReferenceValue = indicatorLabelTmp;
            uiSo.FindProperty("leftPortraitSlot").objectReferenceValue = leftSlot;
            uiSo.FindProperty("rightPortraitSlot").objectReferenceValue = rightSlot;
            uiSo.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, DialoguePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static DialoguePortraitSlotUI BuildPortraitSlot(string name, Transform parent, bool isRightSlot, Sprite squareSprite)
    {
        GameObject slotGo = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup), typeof(DialoguePortraitSlotUI));
        slotGo.transform.SetParent(parent, false);

        RectTransform slotRect = slotGo.GetComponent<RectTransform>();
        float anchorX = isRightSlot ? 1f : 0f;
        slotRect.anchorMin = new Vector2(anchorX, 0f);
        slotRect.anchorMax = new Vector2(anchorX, 0f);
        slotRect.pivot = new Vector2(anchorX, 0f);
        slotRect.anchoredPosition = Vector2.zero;
        slotRect.sizeDelta = new Vector2(192f, 224f); // 8px 배수 (24x, 28x)

        CanvasGroup slotCg = slotGo.GetComponent<CanvasGroup>();
        slotCg.alpha = 0f;

        GameObject visualRootGo = new GameObject("VisualRoot", typeof(RectTransform), typeof(Image), typeof(Outline));
        visualRootGo.transform.SetParent(slotGo.transform, false);
        RectTransform visualRect = visualRootGo.GetComponent<RectTransform>();
        StretchFull(visualRect);

        Image frameBg = visualRootGo.GetComponent<Image>();
        frameBg.sprite = squareSprite;
        frameBg.type = Image.Type.Simple;
        frameBg.color = UIStyleTokens.SurfaceElevated;
        frameBg.raycastTarget = false;

        Outline frameOutline = visualRootGo.GetComponent<Outline>();
        frameOutline.useGraphicAlpha = false;
        frameOutline.effectColor = UIStyleTokens.Border;
        frameOutline.effectDistance = new Vector2(UIStyleTokens.BorderThin, -UIStyleTokens.BorderThin);

        GameObject portraitImgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
        portraitImgGo.transform.SetParent(visualRootGo.transform, false);
        RectTransform portraitRect = portraitImgGo.GetComponent<RectTransform>();
        portraitRect.anchorMin = Vector2.zero;
        portraitRect.anchorMax = Vector2.one;
        portraitRect.offsetMin = new Vector2(UIStyleTokens.SpaceSM, UIStyleTokens.SpaceSM); // 16px
        portraitRect.offsetMax = new Vector2(-UIStyleTokens.SpaceSM, -UIStyleTokens.SpaceSM); // -16px

        Image portraitImage = portraitImgGo.GetComponent<Image>();
        portraitImage.preserveAspect = true;
        portraitImage.raycastTarget = false;

        DialoguePortraitSlotUI slot = slotGo.GetComponent<DialoguePortraitSlotUI>();
        SerializedObject slotSo = new SerializedObject(slot);
        slotSo.FindProperty("slotCanvasGroup").objectReferenceValue = slotCg;
        slotSo.FindProperty("visualRoot").objectReferenceValue = visualRect;
        slotSo.FindProperty("frameBackground").objectReferenceValue = frameBg;
        slotSo.FindProperty("frameOutline").objectReferenceValue = frameOutline;
        slotSo.FindProperty("portraitImage").objectReferenceValue = portraitImage;
        slotSo.FindProperty("isRightSlot").boolValue = isRightSlot;
        slotSo.ApplyModifiedPropertiesWithoutUndo();

        slotGo.SetActive(false);
        return slot;
    }

    private static void ConfigurePanelSurface(
        UIStyledPanelSurface surface,
        UISurfaceRole role,
        Image targetImage,
        Outline borderOutline,
        bool useBorder,
        bool useAccentBorder,
        float borderThickness)
    {
        SerializedObject so = new SerializedObject(surface);
        so.FindProperty("surfaceRole").enumValueIndex = (int)role;
        so.FindProperty("targetImage").objectReferenceValue = targetImage;
        so.FindProperty("borderOutline").objectReferenceValue = borderOutline;
        so.FindProperty("useBorder").boolValue = useBorder;
        so.FindProperty("useAccentBorder").boolValue = useAccentBorder;
        so.FindProperty("borderThickness").floatValue = borderThickness;
        so.FindProperty("applyOnAwake").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();
        surface.ApplyStyle();
    }

    private static void ConfigureStyledText(
        UIStyledText styledText,
        TextMeshProUGUI targetText,
        UITypographyRole role,
        bool overrideColor,
        UISemanticColorRole colorRole)
    {
        SerializedObject so = new SerializedObject(styledText);
        so.FindProperty("typographyRole").enumValueIndex = (int)role;
        so.FindProperty("overrideSemanticColor").boolValue = overrideColor;
        so.FindProperty("semanticColorRole").enumValueIndex = (int)colorRole;
        so.FindProperty("targetText").objectReferenceValue = targetText;
        so.FindProperty("applyOnAwake").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();
        styledText.ApplyStyle();
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void EnsureDirectory(string dirPath)
    {
        if (!string.IsNullOrEmpty(dirPath) && !Directory.Exists(dirPath))
        {
            Directory.CreateDirectory(dirPath);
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
