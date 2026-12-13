using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class SetupBattleUIPanelPrefab
{
    [MenuItem("Tools/UI/Setup BattleUIPanel Prefab References")]
    public static void SetupReferences()
    {
        string prefabPath = "Assets/Prefab/UI/Battle/BattleUIPanel.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null)
        {
            Debug.LogError($"[SetupBattleUIPanel] 프리팹을 불러오지 못했습니다: {prefabPath}");
            return;
        }

        // 0. TMP 기본 폰트 에셋 로드 (기존 텍스트에서 폰트 에셋 추출)
        TMP_FontAsset baseFont = null;
        TextMeshProUGUI existingTmp = root.GetComponentInChildren<TextMeshProUGUI>();
        if (existingTmp != null)
        {
            baseFont = existingTmp.font;
        }
        if (baseFont == null)
        {
            baseFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/Default.asset");
        }

        // 1. 루트 BattleUIPanel 컴포넌트 구성
        BattleHandPanel oldRootHand = root.GetComponent<BattleHandPanel>();
        BattleUIPanel battleUIPanel = root.GetComponent<BattleUIPanel>();
        if (battleUIPanel == null)
        {
            battleUIPanel = root.AddComponent<BattleUIPanel>();
        }

        RectTransform rootRect = root.GetComponent<RectTransform>();
        if (rootRect != null)
        {
            rootRect.anchorMin = new Vector2(0f, 0f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
        }

        // 2. BattleHandPanel 자식 오브젝트 구성
        Transform handPanelTrans = root.transform.Find("BattleHandPanel");
        GameObject handPanelObj;
        if (handPanelTrans == null)
        {
            handPanelObj = new GameObject("BattleHandPanel");
            handPanelObj.transform.SetParent(root.transform, false);
        }
        else
        {
            handPanelObj = handPanelTrans.gameObject;
        }

        RectTransform handRect = handPanelObj.GetComponent<RectTransform>();
        if (handRect == null) handRect = handPanelObj.AddComponent<RectTransform>();
        handRect.anchorMin = new Vector2(0f, 0f);
        handRect.anchorMax = new Vector2(1f, 1f);
        handRect.pivot = new Vector2(0.5f, 0f);
        handRect.offsetMin = Vector2.zero;
        handRect.offsetMax = Vector2.zero;

        BattleHandPanel handPanel = handPanelObj.GetComponent<BattleHandPanel>();
        if (handPanel == null) handPanel = handPanelObj.AddComponent<BattleHandPanel>();

        // 기존 DrawPileButton, UsedPileButton이 루트에 있다면 BattleHandPanel 하위로 이동
        Transform drawPileTransform = root.transform.Find("DrawPileButton");
        if (drawPileTransform == null) drawPileTransform = handPanelObj.transform.Find("DrawPileButton");
        if (drawPileTransform != null) drawPileTransform.SetParent(handPanelObj.transform, true);

        Transform usedPileTransform = root.transform.Find("UsedPileButton");
        if (usedPileTransform == null) usedPileTransform = handPanelObj.transform.Find("UsedPileButton");
        if (usedPileTransform != null) usedPileTransform.SetParent(handPanelObj.transform, true);

        Button drawBtn = drawPileTransform != null ? drawPileTransform.GetComponent<Button>() : null;
        TextMeshProUGUI drawTmp = drawPileTransform != null ? drawPileTransform.GetComponentInChildren<TextMeshProUGUI>() : null;
        Button usedBtn = usedPileTransform != null ? usedPileTransform.GetComponent<Button>() : null;
        TextMeshProUGUI usedTmp = usedPileTransform != null ? usedPileTransform.GetComponentInChildren<TextMeshProUGUI>() : null;

        if (drawTmp != null) drawTmp.text = "0";
        if (usedTmp != null) usedTmp.text = "0";

        // 손패 카드 컨테이너(HandContent) 확인 및 생성
        Transform handContentTrans = handPanelObj.transform.Find("HandContent");
        if (handContentTrans == null)
        {
            GameObject handContentObj = new GameObject("HandContent");
            handContentObj.transform.SetParent(handPanelObj.transform, false);
            handContentTrans = handContentObj.transform;
            RectTransform hcRect = handContentObj.AddComponent<RectTransform>();
            hcRect.anchorMin = new Vector2(0.5f, 0f);
            hcRect.anchorMax = new Vector2(0.5f, 0f);
            hcRect.pivot = new Vector2(0.5f, 0f);
            hcRect.anchoredPosition = new Vector2(0f, 60f);
            hcRect.sizeDelta = new Vector2(1000f, 220f);
        }

        // 레거시 이동 모드 전환 버튼(SwitchToMoveButton)이 남아있으면 비활성화 (Modeless UX 개편)
        Transform moveBtnTrans = handPanelObj.transform.Find("SwitchToMoveButton");
        if (moveBtnTrans != null)
        {
            moveBtnTrans.gameObject.SetActive(false);
        }

        // BattleHandPanel 직렬화 바인딩
        SerializedObject serializedHand = new SerializedObject(handPanel);
        serializedHand.FindProperty("contentTransform").objectReferenceValue = handContentTrans;
        serializedHand.FindProperty("drawPileButton").objectReferenceValue = drawBtn;
        serializedHand.FindProperty("drawCountText").objectReferenceValue = drawTmp;
        serializedHand.FindProperty("usedPileButton").objectReferenceValue = usedBtn;
        serializedHand.FindProperty("usedCountText").objectReferenceValue = usedTmp;
        serializedHand.FindProperty("restingCardYOffset").floatValue = -105f;
        serializedHand.FindProperty("hoverRevealScale").floatValue = 1.1f;
        serializedHand.FindProperty("hoverRevealYOffset").floatValue = 140f;
        serializedHand.FindProperty("handPlayDragThresholdY").floatValue = 250f;
        serializedHand.FindProperty("targetingSlideDownOffset").floatValue = 175f;
        serializedHand.ApplyModifiedPropertiesWithoutUndo();

        // 3. 레거시 BattleMovePanel 자식 오브젝트가 남아있으면 비활성화 (Modeless UX 개편)
        Transform movePanelTrans = root.transform.Find("BattleMovePanel");
        if (movePanelTrans != null)
        {
            movePanelTrans.gameObject.SetActive(false);
        }

        // 3-1. 타일 호버 조작 힌트 UI(TileHoverHint) 정적 구성
        BattleTileHoverHintUI tileHoverHintUI = SetupTileHoverHintUI(root.transform, baseFont);

        // 4. 루트 BattleUIPanel 직하위에 EndTurnButton(턴 종료 버튼) 구성
        Transform endTurnTrans = root.transform.Find("EndTurnButton");
        GameObject endTurnObj;
        if (endTurnTrans == null)
        {
            endTurnObj = new GameObject("EndTurnButton");
            endTurnObj.transform.SetParent(root.transform, false);
        }
        else
        {
            endTurnObj = endTurnTrans.gameObject;
        }

        RectTransform etRect = endTurnObj.GetComponent<RectTransform>();
        if (etRect == null) etRect = endTurnObj.AddComponent<RectTransform>();
        etRect.anchorMin = new Vector2(1f, 0f);
        etRect.anchorMax = new Vector2(1f, 0f);
        etRect.pivot = new Vector2(0.5f, 0.5f);
        etRect.anchoredPosition = new Vector2(-75f, 155f);
        etRect.sizeDelta = new Vector2(110f, 45f);

        Image etImage = endTurnObj.GetComponent<Image>();
        if (etImage == null) etImage = endTurnObj.AddComponent<Image>();
        etImage.color = new Color(0.85f, 0.35f, 0.15f, 0.95f);

        Button etButton = endTurnObj.GetComponent<Button>();
        if (etButton == null) etButton = endTurnObj.AddComponent<Button>();
        etButton.interactable = false;

        Transform etTextTrans = endTurnObj.transform.Find("Text (TMP)");
        GameObject etTextObj;
        if (etTextTrans == null)
        {
            etTextObj = new GameObject("Text (TMP)");
            etTextObj.transform.SetParent(endTurnObj.transform, false);
        }
        else
        {
            etTextObj = etTextTrans.gameObject;
        }

        RectTransform ettRect = etTextObj.GetComponent<RectTransform>();
        if (ettRect == null) ettRect = etTextObj.AddComponent<RectTransform>();
        ettRect.anchorMin = Vector2.zero;
        ettRect.anchorMax = Vector2.one;
        ettRect.offsetMin = Vector2.zero;
        ettRect.offsetMax = Vector2.zero;

        TextMeshProUGUI etTmp = etTextObj.GetComponent<TextMeshProUGUI>();
        if (etTmp == null) etTmp = etTextObj.AddComponent<TextMeshProUGUI>();
        if (baseFont != null) etTmp.font = baseFont;
        etTmp.text = "턴 종료";
        etTmp.fontSize = 22;
        etTmp.fontStyle = FontStyles.Bold;
        etTmp.alignment = TextAlignmentOptions.Center;
        etTmp.color = Color.white;

        // 4-1. 루트 BattleUIPanel 직하위에 TargetingPreviewContainer (타깃팅 선택 카드 프리뷰 및 사용 취소 버튼) 구성
        GameObject targetingContainerObj = GetOrCreateChild(root.transform, "TargetingPreviewContainer");
        RectTransform tcRect = GetOrAddComponent<RectTransform>(targetingContainerObj);
        tcRect.anchorMin = new Vector2(1f, 0f);
        tcRect.anchorMax = new Vector2(1f, 0f);
        tcRect.pivot = new Vector2(1f, 0f);
        tcRect.anchoredPosition = new Vector2(-146f, 192f);
        tcRect.sizeDelta = new Vector2(180f, 330f);

        Image tcBg = GetOrAddComponent<Image>(targetingContainerObj);
        tcBg.color = new Color(0.08f, 0.10f, 0.14f, 0.84f);
        tcBg.raycastTarget = false;

        // 상단 안내 라벨
        GameObject headerObj = GetOrCreateChild(targetingContainerObj.transform, "HeaderLabel");
        RectTransform headerRect = GetOrAddComponent<RectTransform>(headerObj);
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.anchoredPosition = new Vector2(0f, -6f);
        headerRect.sizeDelta = new Vector2(-12f, 24f);

        TextMeshProUGUI headerTmp = GetOrAddComponent<TextMeshProUGUI>(headerObj);
        if (baseFont != null) headerTmp.font = baseFont;
        headerTmp.text = "대상 선택 중";
        headerTmp.fontSize = 16f;
        headerTmp.fontStyle = FontStyles.Bold;
        headerTmp.alignment = TextAlignmentOptions.Center;
        headerTmp.color = new Color(1f, 0.85f, 0.4f, 1f);
        headerTmp.raycastTarget = false;

        // 선택 카드 프리뷰 슬롯 (비대화형)
        GameObject cardSlotObj = GetOrCreateChild(targetingContainerObj.transform, "TargetingCardSlot");
        RectTransform cardSlotRect = GetOrAddComponent<RectTransform>(cardSlotObj);
        cardSlotRect.anchorMin = new Vector2(0.5f, 0f);
        cardSlotRect.anchorMax = new Vector2(0.5f, 0f);
        cardSlotRect.pivot = new Vector2(0.5f, 0.5f);
        cardSlotRect.anchoredPosition = new Vector2(0f, 178f);
        cardSlotRect.sizeDelta = new Vector2(148f, 252f);

        CanvasGroup cardSlotGroup = GetOrAddComponent<CanvasGroup>(cardSlotObj);
        cardSlotGroup.interactable = false;
        cardSlotGroup.blocksRaycasts = false;

        Transform previewCardTrans = cardSlotObj.transform.Find("TargetingPreviewCard");
        GameObject previewCardObj = previewCardTrans != null ? previewCardTrans.gameObject : null;
        if (previewCardObj == null)
        {
            GameObject actionCardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/ActionCard.prefab");
            if (actionCardPrefab != null)
            {
                previewCardObj = PrefabUtility.InstantiatePrefab(actionCardPrefab, cardSlotObj.transform) as GameObject;
                if (previewCardObj != null)
                {
                    previewCardObj.name = "TargetingPreviewCard";
                }
            }
            else
            {
                Debug.LogError("[SetupBattleUIPanel] ActionCard.prefab을 찾을 수 없어 TargetingPreviewCard를 생성하지 못했습니다.");
            }
        }

        CardUI previewCardUI = null;
        if (previewCardObj != null)
        {
            RectTransform previewCardRect = GetOrAddComponent<RectTransform>(previewCardObj);
            previewCardRect.anchorMin = new Vector2(0.5f, 0.5f);
            previewCardRect.anchorMax = new Vector2(0.5f, 0.5f);
            previewCardRect.pivot = new Vector2(0.5f, 0.5f);
            previewCardRect.anchoredPosition = Vector2.zero;
            previewCardRect.localScale = new Vector3(0.76f, 0.76f, 1f);

            previewCardUI = previewCardObj.GetComponent<CardUI>();
            if (previewCardUI != null)
            {
                SerializedObject serializedPreviewCard = new SerializedObject(previewCardUI);
                serializedPreviewCard.FindProperty("enableZoom").boolValue = false;
                serializedPreviewCard.FindProperty("usePlayGesture").boolValue = false;
                serializedPreviewCard.FindProperty("bIsCardHighlight").boolValue = false;
                serializedPreviewCard.FindProperty("bShowEffectAreaUI").boolValue = false;
                serializedPreviewCard.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // 하단 사용 취소 버튼
        GameObject cancelBtnObj = GetOrCreateChild(targetingContainerObj.transform, "CancelTargetingButton");
        RectTransform cancelBtnRect = GetOrAddComponent<RectTransform>(cancelBtnObj);
        cancelBtnRect.anchorMin = new Vector2(0.5f, 0f);
        cancelBtnRect.anchorMax = new Vector2(0.5f, 0f);
        cancelBtnRect.pivot = new Vector2(0.5f, 0f);
        cancelBtnRect.anchoredPosition = new Vector2(0f, 8f);
        cancelBtnRect.sizeDelta = new Vector2(160f, 40f);

        Image cancelBtnImg = GetOrAddComponent<Image>(cancelBtnObj);
        cancelBtnImg.color = new Color(0.76f, 0.22f, 0.22f, 0.96f);

        Button cancelBtn = GetOrAddComponent<Button>(cancelBtnObj);

        GameObject cancelBtnTextObj = GetOrCreateChild(cancelBtnObj.transform, "Text (TMP)");
        RectTransform cancelBtnTextRect = GetOrAddComponent<RectTransform>(cancelBtnTextObj);
        cancelBtnTextRect.anchorMin = Vector2.zero;
        cancelBtnTextRect.anchorMax = Vector2.one;
        cancelBtnTextRect.offsetMin = Vector2.zero;
        cancelBtnTextRect.offsetMax = Vector2.zero;

        TextMeshProUGUI cancelBtnTmp = GetOrAddComponent<TextMeshProUGUI>(cancelBtnTextObj);
        if (baseFont != null) cancelBtnTmp.font = baseFont;
        cancelBtnTmp.text = "사용 취소";
        cancelBtnTmp.fontSize = 18f;
        cancelBtnTmp.fontStyle = FontStyles.Bold;
        cancelBtnTmp.alignment = TextAlignmentOptions.Center;
        cancelBtnTmp.color = Color.white;

        targetingContainerObj.SetActive(false);

        // 5. 루트 BattleUIPanel 직렬화 바인딩 및 상시 Top 레이어 속성 동기화
        battleUIPanel.uiLayerType = UILayerType.Top;
        battleUIPanel.blockWorldInput = false;

        SerializedObject serializedRoot = new SerializedObject(battleUIPanel);
        serializedRoot.FindProperty("uiLayerType").enumValueIndex = (int)UILayerType.Top;
        serializedRoot.FindProperty("blockWorldInput").boolValue = false;
        serializedRoot.FindProperty("battleHandPanel").objectReferenceValue = handPanel;
        serializedRoot.FindProperty("endTurnButton").objectReferenceValue = etButton;
        serializedRoot.FindProperty("targetingPreviewContainer").objectReferenceValue = targetingContainerObj;
        serializedRoot.FindProperty("targetingPreviewCardUI").objectReferenceValue = previewCardUI;
        serializedRoot.FindProperty("cancelTargetingButton").objectReferenceValue = cancelBtn;
        serializedRoot.FindProperty("tileHoverHintUI").objectReferenceValue = tileHoverHintUI;
        serializedRoot.ApplyModifiedPropertiesWithoutUndo();

        // 루트에 남아있던 구버전 BattleHandPanel 컴포넌트 제거 (자식으로 이전 완료)
        if (oldRootHand != null)
        {
            Object.DestroyImmediate(oldRootHand, true);
        }

        // 초기 상태: HandPanel 켜짐
        handPanelObj.SetActive(true);

        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("<color=green>[BattleUIPanel] 계층 구조(Modeless BattleHandPanel + TileHoverHintUI) 및 필드 바인딩 완료!</color>");
    }

    private static BattleTileHoverHintUI SetupTileHoverHintUI(Transform root, TMP_FontAsset baseFont)
    {
        GameObject hintObj = GetOrCreateChild(root, "TileHoverHint");
        RectTransform hintRect = GetOrAddComponent<RectTransform>(hintObj);
        hintRect.anchorMin = new Vector2(0.5f, 0.5f);
        hintRect.anchorMax = new Vector2(0.5f, 0.5f);
        hintRect.pivot = new Vector2(0f, 1f);
        hintRect.anchoredPosition = Vector2.zero;
        hintRect.sizeDelta = new Vector2(180f, 32f);

        CanvasGroup cg = GetOrAddComponent<CanvasGroup>(hintObj);
        cg.blocksRaycasts = false;
        cg.interactable = false;

        Image bg = GetOrAddComponent<Image>(hintObj);
        bg.color = UIStyleTokens.PanelBackground;
        bg.raycastTarget = false;

        HorizontalLayoutGroup layout = GetOrAddComponent<HorizontalLayoutGroup>(hintObj);
        layout.padding = new RectOffset(8, 8, 4, 4);
        layout.spacing = 6f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = GetOrAddComponent<ContentSizeFitter>(hintObj);
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        BattleTileHoverHintUI hintUI = GetOrAddComponent<BattleTileHoverHintUI>(hintObj);

        // 좌클릭 힌트 그룹 ([L] 이동 / [L] 록온)
        var (leftGroup, leftIcon, leftBadgeTmp, leftLabelTmp) = BuildActionHintGroup(hintObj.transform, "LeftActionGroup", "L", "이동", baseFont);

        // 구분점 (·)
        GameObject sepObj = GetOrCreateChild(hintObj.transform, "Separator");
        GetOrAddComponent<RectTransform>(sepObj);
        TextMeshProUGUI sepTmp = GetOrAddComponent<TextMeshProUGUI>(sepObj);
        if (baseFont != null) sepTmp.font = baseFont;
        sepTmp.text = "·";
        sepTmp.fontSize = 14f;
        sepTmp.alignment = TextAlignmentOptions.Center;
        sepTmp.color = UIStyleTokens.TextSecondary;
        sepTmp.raycastTarget = false;

        // 우클릭 힌트 그룹 ([R] 회전)
        var (rightGroup, rightIcon, rightBadgeTmp, rightLabelTmp) = BuildActionHintGroup(hintObj.transform, "RightActionGroup", "R", "회전", baseFont);

        SerializedObject serializedHint = new SerializedObject(hintUI);
        serializedHint.FindProperty("hintRect").objectReferenceValue = hintRect;
        serializedHint.FindProperty("canvasGroup").objectReferenceValue = cg;
        serializedHint.FindProperty("backgroundImage").objectReferenceValue = bg;
        serializedHint.FindProperty("leftActionGroup").objectReferenceValue = leftGroup;
        serializedHint.FindProperty("leftBadgeIconImage").objectReferenceValue = leftIcon;
        serializedHint.FindProperty("leftBadgeText").objectReferenceValue = leftBadgeTmp;
        serializedHint.FindProperty("leftActionLabel").objectReferenceValue = leftLabelTmp;
        serializedHint.FindProperty("separatorObject").objectReferenceValue = sepObj;
        serializedHint.FindProperty("rightActionGroup").objectReferenceValue = rightGroup;
        serializedHint.FindProperty("rightBadgeIconImage").objectReferenceValue = rightIcon;
        serializedHint.FindProperty("rightBadgeText").objectReferenceValue = rightBadgeTmp;
        serializedHint.FindProperty("rightActionLabel").objectReferenceValue = rightLabelTmp;
        serializedHint.ApplyModifiedPropertiesWithoutUndo();

        hintObj.SetActive(false);
        return hintUI;
    }

    private static (GameObject group, Image iconImage, TextMeshProUGUI badgeText, TextMeshProUGUI actionLabel)
        BuildActionHintGroup(Transform parent, string groupName, string keyText, string defaultActionText, TMP_FontAsset baseFont)
    {
        GameObject groupObj = GetOrCreateChild(parent, groupName);
        GetOrAddComponent<RectTransform>(groupObj);
        HorizontalLayoutGroup groupLayout = GetOrAddComponent<HorizontalLayoutGroup>(groupObj);
        groupLayout.spacing = 4f;
        groupLayout.childAlignment = TextAnchor.MiddleCenter;
        groupLayout.childControlWidth = true;
        groupLayout.childControlHeight = true;
        groupLayout.childForceExpandWidth = false;
        groupLayout.childForceExpandHeight = false;

        // 미니 키 배지 ([L] / [R])
        GameObject badgeObj = GetOrCreateChild(groupObj.transform, "KeyBadge");
        RectTransform badgeRect = GetOrAddComponent<RectTransform>(badgeObj);
        badgeRect.sizeDelta = new Vector2(20f, 20f);
        LayoutElement badgeLayout = GetOrAddComponent<LayoutElement>(badgeObj);
        badgeLayout.minWidth = 20f;
        badgeLayout.minHeight = 20f;
        badgeLayout.preferredWidth = 20f;
        badgeLayout.preferredHeight = 20f;

        Image badgeBg = GetOrAddComponent<Image>(badgeObj);
        badgeBg.color = UIStyleTokens.SurfaceElevated;
        badgeBg.raycastTarget = false;

        GameObject iconObj = GetOrCreateChild(badgeObj.transform, "Icon");
        RectTransform iconRect = GetOrAddComponent<RectTransform>(iconObj);
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.one;
        iconRect.offsetMin = new Vector2(2f, 2f);
        iconRect.offsetMax = new Vector2(-2f, -2f);
        Image iconImg = GetOrAddComponent<Image>(iconObj);
        iconImg.preserveAspect = true;
        iconImg.raycastTarget = false;
        iconImg.enabled = false;

        GameObject badgeTextObj = GetOrCreateChild(badgeObj.transform, "KeyText");
        RectTransform badgeTextRect = GetOrAddComponent<RectTransform>(badgeTextObj);
        badgeTextRect.anchorMin = Vector2.zero;
        badgeTextRect.anchorMax = Vector2.one;
        badgeTextRect.offsetMin = Vector2.zero;
        badgeTextRect.offsetMax = Vector2.zero;
        TextMeshProUGUI badgeTmp = GetOrAddComponent<TextMeshProUGUI>(badgeTextObj);
        if (baseFont != null) badgeTmp.font = baseFont;
        badgeTmp.text = keyText;
        badgeTmp.fontSize = 12f;
        badgeTmp.fontStyle = FontStyles.Bold;
        badgeTmp.alignment = TextAlignmentOptions.Center;
        badgeTmp.color = UIStyleTokens.AccentGold;
        badgeTmp.raycastTarget = false;

        // 액션 단어 (이동 / 록온 / 회전)
        GameObject labelObj = GetOrCreateChild(groupObj.transform, "ActionLabel");
        GetOrAddComponent<RectTransform>(labelObj);
        TextMeshProUGUI labelTmp = GetOrAddComponent<TextMeshProUGUI>(labelObj);
        if (baseFont != null) labelTmp.font = baseFont;
        labelTmp.text = defaultActionText;
        labelTmp.fontSize = 14f;
        labelTmp.alignment = TextAlignmentOptions.MidlineLeft;
        labelTmp.color = UIStyleTokens.TextPrimary;
        labelTmp.raycastTarget = false;

        return (groupObj, iconImg, badgeTmp, labelTmp);
    }

    private static GameObject GetOrCreateChild(Transform parent, string childName)
    {
        Transform existing = parent.Find(childName);
        if (existing != null)
        {
            return existing.gameObject;
        }

        GameObject child = new GameObject(childName);
        child.transform.SetParent(parent, false);
        return child;
    }

    private static T GetOrAddComponent<T>(GameObject target) where T : Component
    {
        T component = target.GetComponent<T>();
        if (component == null)
        {
            component = target.AddComponent<T>();
        }
        return component;
    }
}
