using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[TestFixture]
public class BattleHandPeekAndHoverTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Card> _createdCards = new List<Card>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdCards.Count - 1; i >= 0; i--)
        {
            if (_createdCards[i] != null && !_createdCards[i].IsDisposed)
            {
                _createdCards[i].Dispose();
            }
        }
        _createdCards.Clear();

        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        TooltipManager.SetTooltipEnabled(true);
        SetStaticField<TooltipManager>("instance", null);
        SetStaticAutoProperty<BattleTimelinePanel>("Instance", null);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private (Canvas canvas, EventSystem eventSystem) CreateTestCanvas(string name)
    {
        GameObject esGo = Track(new GameObject(name + "_ES", typeof(EventSystem)));
        EventSystem eventSystem = esGo.GetComponent<EventSystem>();

        GameObject canvasGo = Track(new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(1920f, 1080f);
        CreateTestTooltipManager(canvas);
        return (canvas, eventSystem);
    }

    private TooltipManager CreateTestTooltipManager(Canvas canvas)
    {
        GameObject ttGo = Track(new GameObject("TooltipManager", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)));
        ttGo.transform.SetParent(canvas.transform, false);

        ContentSizeFitter fitter = ttGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        GameObject templatePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TooltipPanel.prefab");
        Assert.IsNotNull(templatePrefab, "TooltipPanel.prefab을 찾을 수 없습니다.");

        TooltipManager manager = ttGo.AddComponent<TooltipManager>();
        SetPrivateField(manager, "panelTemplatePrefab", templatePrefab.GetComponent<TooltipPanel>());
        InvokePrivateMethod(manager, "Awake");
        return manager;
    }

    private BattleUIPanel InstantiateBattleUIPanel(Canvas canvas)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleUIPanel.prefab");
        Assert.IsNotNull(prefab, "BattleUIPanel.prefab을 찾을 수 없습니다.");

        GameObject panelGo = Track(UnityEngine.Object.Instantiate(prefab, canvas.transform, false));
        BattleUIPanel battleUI = panelGo.GetComponent<BattleUIPanel>();
        InvokePrivateMethod(battleUI.HandPanel, "Awake");
        InvokePrivateMethod(battleUI, "Awake");
        InvokePrivateMethod(battleUI, "OnEnable");
        InvokePrivateMethod(battleUI.HandPanel, "OnEnable");
        return battleUI;
    }

    private Card CreateTestCard(string name, int cost = 1)
    {
        CardData data = new CardData
        {
            cardName = name,
            displayName = name,
            stamina = cost,
            targetType = "Self",
            targetMinDistance = 0,
            targetMaxDistance = 0
        };
        Card card = new Card(data, null, null, -(_createdCards.Count + 1));
        _createdCards.Add(card);
        return card;
    }

    private CardUI InstantiateActionCardUI(Transform parent, string name)
    {
        GameObject actionCardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/ActionCard.prefab");
        Assert.IsNotNull(actionCardPrefab, "ActionCard.prefab을 찾을 수 없습니다.");

        GameObject cardGo = Track(UnityEngine.Object.Instantiate(actionCardPrefab, parent, false));
        cardGo.name = name;
        CardUI cardUI = cardGo.GetComponent<CardUI>();
        InvokePrivateMethod(cardUI, "Awake");
        return cardUI;
    }

    private static void RegisterCardsInHandPanel(BattleHandPanel handPanel, params (Card card, CardUI cardUI)[] entries)
    {
        IList activeList = GetPrivateField<IList>(handPanel, "activeCardUIs");
        IDictionary entryMap = GetPrivateField<IDictionary>(handPanel, "_activeEntryMap");
        Type entryType = typeof(BattleHandPanel).GetNestedType("HandCardEntry", BindingFlags.NonPublic);
        Assert.IsNotNull(entryType);

        List<Card> handCards = new List<Card>(entries.Length);
        MethodInfo startHandler = typeof(BattleHandPanel).GetMethod("HandleCardHoverZoomStarted", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo endHandler = typeof(BattleHandPanel).GetMethod("HandleCardHoverZoomEnded", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(startHandler);
        Assert.IsNotNull(endHandler);

        for (int i = 0; i < entries.Length; i++)
        {
            (Card card, CardUI cardUI) = entries[i];
            object entry = Activator.CreateInstance(entryType);
            entryType.GetField("card", BindingFlags.Instance | BindingFlags.Public).SetValue(entry, card);
            entryType.GetField("cardObj", BindingFlags.Instance | BindingFlags.Public).SetValue(entry, cardUI.gameObject);
            entryType.GetField("cardUI", BindingFlags.Instance | BindingFlags.Public).SetValue(entry, cardUI);
            entryType.GetField("rectTransform", BindingFlags.Instance | BindingFlags.Public).SetValue(entry, cardUI.CachedRectTransform);

            cardUI.UpdateCardInstance(card);
            cardUI.OnHoverZoomStarted += (Action<CardUI>)Delegate.CreateDelegate(typeof(Action<CardUI>), handPanel, startHandler);
            cardUI.OnHoverZoomEnded += (Action<CardUI>)Delegate.CreateDelegate(typeof(Action<CardUI>), handPanel, endHandler);

            activeList.Add(entry);
            entryMap[card] = entry;
            handCards.Add(card);
        }

        handPanel.RefreshHand(handCards);
    }

    private static Rect GetScreenSpaceRect(RectTransform rectTransform)
    {
        Vector3[] corners = new Vector3[4];
        rectTransform.GetWorldCorners(corners);
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            if (corners[i].x < minX) minX = corners[i].x;
            if (corners[i].y < minY) minY = corners[i].y;
            if (corners[i].x > maxX) maxX = corners[i].x;
            if (corners[i].y > maxY) maxY = corners[i].y;
        }
        return Rect.MinMaxRect(minX, minY, maxX, maxY);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"메서드 '{methodName}'를 {target.GetType().Name}에서 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"필드 '{fieldName}'을(를) {target.GetType().Name}에서 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"필드 '{fieldName}'을(를) {target.GetType().Name}에서 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null)
        {
            prop.SetValue(null, value);
        }
    }

    [Test]
    public void BattleHandPanel_RestingBottomPeekAndHoverReveal_UpdatesPositionScaleAndSiblingOrder()
    {
        var (canvas, eventSystem) = CreateTestCanvas("HandPeekHoverCanvas");
        BattleUIPanel battleUI = InstantiateBattleUIPanel(canvas);
        BattleHandPanel handPanel = battleUI.HandPanel;

        Card card1 = CreateTestCard("검격", 1);
        Card card2 = CreateTestCard("방어", 2);
        CardUI card1UI = InstantiateActionCardUI(handPanel.contentTransform, "Card1UI");
        CardUI card2UI = InstantiateActionCardUI(handPanel.contentTransform, "Card2UI");

        RegisterCardsInHandPanel(handPanel, (card1, card1UI), (card2, card2UI));

        // 1. 평상시 하단 걸침(Bottom Peek) 배치 및 상단 코스트/이름 노출 검증
        Assert.AreEqual(-105f, handPanel.RestingCardYOffset, 0.01f);
        Assert.AreEqual(140f, handPanel.HoverRevealYOffset, 0.01f);
        Assert.AreEqual(140f, card1UI.zoomYOffset, 0.01f);
        Assert.AreEqual(1.1f, card1UI.zoomScale, 0.001f);
        Assert.AreEqual(250f, card1UI.playDragThresholdY, 0.01f);

        Assert.AreEqual(handPanel.RestingCardYOffset, card1UI.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(handPanel.RestingCardYOffset, card2UI.CachedRectTransform.anchoredPosition.y, 0.01f);

        Canvas.ForceUpdateCanvases();
        Rect restingCardRect = GetScreenSpaceRect(card1UI.CachedRectTransform);
        Rect restingNameRect = GetScreenSpaceRect(card1UI.cardName.rectTransform);
        Rect restingCostRect = GetScreenSpaceRect(card1UI.useStamina.rectTransform);
        Assert.Less(restingCardRect.yMin, 0f, "평상시에는 카드 하단이 화면 아래로 살짝 내려가 전장 시야를 확보해야 합니다.");
        Assert.Greater(restingNameRect.yMin, 0f, "하단 걸침 상태에서도 카드 이름 영역은 화면 안에 온전히 노출되어야 합니다.");
        Assert.Greater(restingCostRect.yMin, 0f, "하단 걸침 상태에서도 스태미나 코스트 영역은 화면 안에 온전히 노출되어야 합니다.");

        // 2. 호버 시 화면 안쪽으로 전체 노출 및 최상단 렌더링 순서 전환 검증
        PointerEventData pointerData = new PointerEventData(eventSystem);
        card1UI.OnPointerEnter(pointerData);

        Assert.IsTrue(card1UI.IsZoomed);
        Assert.AreEqual(handPanel.RestingCardYOffset + handPanel.HoverRevealYOffset, card1UI.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(1.1f, card1UI.transform.localScale.x, 0.001f);
        Assert.AreEqual(handPanel.contentTransform.childCount - 1, card1UI.transform.GetSiblingIndex());

        Canvas.ForceUpdateCanvases();
        Rect hoveredCardRect = GetScreenSpaceRect(card1UI.CachedRectTransform);
        Assert.Greater(hoveredCardRect.yMin, 0f, "호버 시에는 카드 하단까지 화면 안쪽으로 올라와 전체가 노출되어야 합니다.");

        // 3. 포인터 이탈 시 원위치 및 형제 순서 복귀 검증
        card1UI.OnPointerExit(pointerData);

        Assert.IsFalse(card1UI.IsZoomed);
        Assert.AreEqual(handPanel.RestingCardYOffset, card1UI.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(1f, card1UI.transform.localScale.x, 0.001f);
        Assert.AreEqual(0, card1UI.transform.GetSiblingIndex());
    }

    [Test]
    public void CardUI_HoverRaycastBridge_ExtendsBottomPaddingDuringHover_AndRestoresOnAllExitPaths()
    {
        var (canvas, eventSystem) = CreateTestCanvas("HoverBridgeCanvas");
        CardUI cardUI = InstantiateActionCardUI(canvas.transform, "BridgeCardUI");
        cardUI.enableZoom = true;
        cardUI.zoomScale = 1.1f;
        cardUI.zoomYOffset = 140f;
        cardUI.playDragThresholdY = 250f;
        cardUI.usePlayGesture = true;
        cardUI.SetHandSlot(new Vector2(0f, -105f), Vector3.one, 0);
        cardUI.CachedRectTransform.anchoredPosition = new Vector2(0f, -105f);

        Graphic bridgeGraphic = GetPrivateField<Graphic>(cardUI, "_hoverRaycastGraphic");
        Assert.IsNotNull(bridgeGraphic, "ActionCard.prefab의 주 레이캐스트 그래픽(Background)이 해석되어야 합니다.");
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);

        PointerEventData pointerData = new PointerEventData(eventSystem) { button = PointerEventData.InputButton.Left };

        // 1. 호버 진입 시 하단 raycastPadding.y 음수 확장(Jitter 방지 브리지)
        cardUI.OnPointerEnter(pointerData);
        Assert.IsTrue(cardUI.IsZoomed);
        Assert.Less(bridgeGraphic.raycastPadding.y, -135f);

        // 2-a. OnPointerExit 시 원복
        cardUI.OnPointerExit(pointerData);
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);

        // 2-b. 호버 후 드래그 시작(OnBeginDrag) 시 원복
        cardUI.OnPointerEnter(pointerData);
        Assert.Less(bridgeGraphic.raycastPadding.y, -135f);
        cardUI.OnBeginDrag(pointerData);
        Assert.IsFalse(cardUI.IsZoomed);
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);
        cardUI.CancelDrag();

        // 2-c. 호버 중 SetInteractable(false) 시 원복 및 위치·스케일 복귀
        cardUI.OnPointerEnter(pointerData);
        Assert.IsTrue(cardUI.IsZoomed);
        cardUI.SetInteractable(false);
        Assert.IsFalse(cardUI.IsZoomed);
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);
        Assert.AreEqual(-105f, cardUI.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(1f, cardUI.transform.localScale.x, 0.001f);

        // 2-d. 호버 중 OnDisable() 호출 시 원복
        cardUI.SetInteractable(true);
        cardUI.OnPointerEnter(pointerData);
        Assert.Less(bridgeGraphic.raycastPadding.y, -135f);
        cardUI.gameObject.SetActive(false);
        InvokePrivateMethod(cardUI, "OnDisable");
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);
        Assert.IsFalse(cardUI.IsZoomed);
    }

    [Test]
    public void BattleHandPanel_CrossHoverAndTargetingTransition_KeepsSingleTopSiblingAndResetsCleanly()
    {
        var (canvas, eventSystem) = CreateTestCanvas("CrossHoverCanvas");
        BattleUIPanel battleUI = InstantiateBattleUIPanel(canvas);
        BattleHandPanel handPanel = battleUI.HandPanel;

        Card card0 = CreateTestCard("카드0", 1);
        Card card1 = CreateTestCard("카드1", 1);
        Card card2 = CreateTestCard("카드2", 1);
        CardUI ui0 = InstantiateActionCardUI(handPanel.contentTransform, "Card0");
        CardUI ui1 = InstantiateActionCardUI(handPanel.contentTransform, "Card1");
        CardUI ui2 = InstantiateActionCardUI(handPanel.contentTransform, "Card2");

        RegisterCardsInHandPanel(handPanel, (card0, ui0), (card1, ui1), (card2, ui2));

        PointerEventData pointerData = new PointerEventData(eventSystem);

        // 1. card0 호버 중 Exit 전에 card1 호버 진입 -> card0 자동 해제 및 card1 최상단
        ui0.OnPointerEnter(pointerData);
        Assert.IsTrue(ui0.IsZoomed);
        Assert.AreEqual(2, ui0.transform.GetSiblingIndex());

        ui1.OnPointerEnter(pointerData);
        Assert.IsFalse(ui0.IsZoomed);
        Assert.IsTrue(ui1.IsZoomed);
        Assert.AreEqual(2, ui1.transform.GetSiblingIndex());

        // 2. 뒤늦게 card0 OnPointerExit가 호출되어도 현재 호버 중인 card1이 최상단 형제를 유지해야 함
        ui0.OnPointerExit(pointerData);
        Assert.IsTrue(ui1.IsZoomed);
        Assert.AreEqual(0, ui0.transform.GetSiblingIndex());
        Assert.AreEqual(1, ui2.transform.GetSiblingIndex());
        Assert.AreEqual(2, ui1.transform.GetSiblingIndex());

        // 3. 호버 중 타깃팅 모드 진입 시 호버·브리지·형제순서 정리 후 슬라이드 다운, 해제 시 원위치 복귀
        Graphic ui1Bridge = GetPrivateField<Graphic>(ui1, "_hoverRaycastGraphic");
        Assert.Less(ui1Bridge.raycastPadding.y, -135f);

        handPanel.SetTargetingState(card1);
        Assert.IsFalse(ui1.IsZoomed);
        Assert.IsFalse(ui1.IsInteractable);
        Assert.AreEqual(Vector4.zero, ui1Bridge.raycastPadding);
        Assert.AreEqual(0, ui0.transform.GetSiblingIndex());
        Assert.AreEqual(1, ui1.transform.GetSiblingIndex());
        Assert.AreEqual(2, ui2.transform.GetSiblingIndex());
        Assert.Less(ui1.CachedRectTransform.anchoredPosition.y, ui0.CachedRectTransform.anchoredPosition.y);

        handPanel.SetTargetingState(null);
        Assert.IsTrue(ui0.IsInteractable);
        Assert.IsTrue(ui1.IsInteractable);
        Assert.IsTrue(ui2.IsInteractable);
        Assert.AreEqual(handPanel.RestingCardYOffset, ui0.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(handPanel.RestingCardYOffset, ui1.CachedRectTransform.anchoredPosition.y, 0.01f);
        Assert.AreEqual(handPanel.RestingCardYOffset, ui2.CachedRectTransform.anchoredPosition.y, 0.01f);
    }

    [Test]
    public void CardUI_ResetForPool_And_ObjectPoolManagerReturn_ClearsHoverBridgeTransformsAndFlags()
    {
        var (canvas, eventSystem) = CreateTestCanvas("PoolResetCanvas");
        CardUI cardUI = InstantiateActionCardUI(canvas.transform, "PooledCardUI");

        Card card = CreateTestCard("재사용카드", 2);
        cardUI.UpdateCardInstance(card);
        cardUI.enableZoom = true;
        cardUI.zoomScale = 1.25f;
        cardUI.zoomYOffset = 140f;
        cardUI.playDragThresholdY = 250f;
        cardUI.bIsCardHighlight = true;
        cardUI.bShowEffectAreaUI = true;
        cardUI.usePlayGesture = true;
        cardUI.SetHandSlot(new Vector2(40f, -105f), Vector3.one, 0);

        PointerEventData pointerData = new PointerEventData(eventSystem);
        cardUI.OnPointerEnter(pointerData);
        Graphic bridgeGraphic = GetPrivateField<Graphic>(cardUI, "_hoverRaycastGraphic");
        Assert.IsTrue(cardUI.IsZoomed);
        Assert.Less(bridgeGraphic.raycastPadding.y, -100f);

        // 1. ResetForPool() 직접 호출 검증
        cardUI.ResetForPool();
        Assert.IsFalse(cardUI.enableZoom);
        Assert.AreEqual(1.1f, cardUI.zoomScale, 0.001f);
        Assert.AreEqual(90f, cardUI.zoomYOffset, 0.01f);
        Assert.AreEqual(140f, cardUI.playDragThresholdY, 0.01f);
        Assert.IsFalse(cardUI.bIsCardHighlight);
        Assert.IsFalse(cardUI.bShowEffectAreaUI);
        Assert.IsFalse(cardUI.usePlayGesture);
        Assert.IsFalse(cardUI.IsZoomed);
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);
        Assert.AreEqual(Vector2.zero, cardUI.CachedRectTransform.anchoredPosition);
        Assert.AreEqual(Vector3.one, cardUI.transform.localScale);
        Assert.AreEqual(Quaternion.identity, cardUI.transform.localRotation);

        // 2. ObjectPoolManager.OnReturnCardUIToPool() 반환 경로에서도 동일하게 초기화되는지 검증
        GameObject poolGo = Track(new GameObject("TestObjectPoolManager"));
        ObjectPoolManager poolManager = poolGo.AddComponent<ObjectPoolManager>();

        cardUI.UpdateCardInstance(card);
        cardUI.enableZoom = true;
        cardUI.zoomYOffset = 140f;
        cardUI.usePlayGesture = true;
        cardUI.OnPointerEnter(pointerData);
        Assert.IsTrue(cardUI.IsZoomed);
        Assert.Less(bridgeGraphic.raycastPadding.y, -100f);

        InvokePrivateMethod(poolManager, "OnReturnCardUIToPool", cardUI.gameObject);
        Assert.IsFalse(cardUI.gameObject.activeSelf);
        Assert.AreSame(poolManager.transform, cardUI.transform.parent);
        Assert.IsFalse(cardUI.IsZoomed);
        Assert.IsFalse(cardUI.enableZoom);
        Assert.IsFalse(cardUI.usePlayGesture);
        Assert.AreEqual(90f, cardUI.zoomYOffset, 0.01f);
        Assert.AreEqual(Vector4.zero, bridgeGraphic.raycastPadding);
    }

    [Test]
    public void BattleHandPanel_PlayedCard_TriggersCastAnimationAndResetsAlphaOnPoolReturn()
    {
        var (canvas, _) = CreateTestCanvas("CastTweenCanvas");
        BattleUIPanel battleUI = InstantiateBattleUIPanel(canvas);
        BattleHandPanel handPanel = battleUI.HandPanel;

        Card card1 = CreateTestCard("시전카드", 1);
        Card card2 = CreateTestCard("버림카드", 1);
        CardUI card1UI = InstantiateActionCardUI(handPanel.contentTransform, "CastCardUI");
        CardUI card2UI = InstantiateActionCardUI(handPanel.contentTransform, "DiscardCardUI");

        // 1. 시전 포즈 계산 검증 (상향 튕김 + 팝 스케일)
        handPanel.ComputeCastTargetPose(new Vector2(20f, -105f), out Vector2 castTargetPos, out Vector3 castTargetScale);
        Assert.AreEqual(20f, castTargetPos.x, 0.01f);
        Assert.AreEqual(-105f + handPanel.CastRiseOffsetY, castTargetPos.y, 0.01f);
        Assert.AreEqual(handPanel.CastPopScale, castTargetScale.x, 0.001f);

        // 2. CardUI 시전 상태 진입 시 입력 차단 및 ResetForPool 시 알파/상태 초기화 검증
        card1UI.SetCanvasGroupAlpha(0.25f);
        card1UI.SetCasting(true);
        Assert.IsTrue(card1UI.IsCasting);
        Assert.IsTrue(card1UI.IsDiscarding);
        Assert.IsFalse(card1UI.IsInteractable);

        card1UI.ResetForPool();
        Assert.IsFalse(card1UI.IsCasting);
        Assert.IsFalse(card1UI.IsDiscarding);
        Assert.IsTrue(card1UI.IsInteractable);
        Assert.AreEqual(1f, card1UI.CurrentAlpha, 0.0001f);

        // 3. BattleDeck 이벤트 연동: ResolvePlayedCard → CastAnimation / DiscardCard → DiscardAnimation
        BattleDeck deck = new BattleDeck(null);
        deck.hand.Add(card1);
        deck.hand.Add(card2);

        RegisterCardsInHandPanel(handPanel, (card1, card1UI), (card2, card2UI));
        handPanel.BindBattleDeck(deck);

        EventStructs.CardInfo noDiscardInfo = new EventStructs.CardInfo(null, null, Vector2Int.zero, card1, EventStructs.CardFlag.NoDiscard);
        deck.ResolvePlayedCard(card1, noDiscardInfo);
        Assert.AreEqual(0, handPanel.CastAnimationStartedCount, "NoDiscard 카드는 시전 소멸 연출을 시작하지 않아야 합니다.");
        Assert.AreEqual(0, handPanel.DiscardAnimationStartedCount);

        deck.ResolvePlayedCard(card1);
        Assert.AreEqual(1, handPanel.CastAnimationStartedCount, "손패에서 시전된 카드는 시전 상향 튕김 연출 경로로 진입해야 합니다.");
        Assert.AreEqual(0, handPanel.DiscardAnimationStartedCount);
        Assert.IsTrue(card1UI == null || Mathf.Approximately(1f, card1UI.CurrentAlpha), "시전 완료 후 풀 반환 시 알파는 1.0으로 복원되거나(풀 활성) 즉시 정리되어야 합니다.");

        deck.DiscardCard(card2);
        Assert.AreEqual(1, handPanel.CastAnimationStartedCount);
        Assert.AreEqual(1, handPanel.DiscardAnimationStartedCount, "일반 버림 카드는 기존 버림 더미 이동 연출 경로를 유지해야 합니다.");

        handPanel.UnbindBattleDeck();
    }

    [Test]
    public void BattleUIPanel_OnClose_ClearsBattleHandPanelBeforeDeactivation_AndPrefabBindsFacingLockIndicator()
    {
        var (canvas, _) = CreateTestCanvas("HandCloseLifecycleCanvas");
        BattleUIPanel battleUI = InstantiateBattleUIPanel(canvas);
        BattleHandPanel handPanel = battleUI.HandPanel;

        // 1. 정적 배치된 BattleFacingLockIndicator 프리팹 바인딩 검증
        Assert.IsNotNull(battleUI.FacingLockIndicator, "BattleUIPanel.prefab에 BattleFacingLockIndicator가 정적 바인딩되어야 합니다.");
        Assert.AreEqual(0, battleUI.FacingLockIndicator.gameObject.layer, "BattleFacingLockIndicator는 월드 LineRenderer 렌더링을 위해 Default(0) 레이어여야 합니다.");
        Assert.IsNotNull(battleUI.FacingLockIndicator.GetComponent<LineRenderer>(), "BattleFacingLockIndicator에 LineRenderer가 정적 부착되어야 합니다.");

        // 2. BattleUIPanel.OnClose() 호출 시 SetActive(false) 이전에 BattleHandPanel 손패가 선행 정리되어야 함
        Card card1 = CreateTestCard("종료정리카드1", 1);
        Card card2 = CreateTestCard("종료정리카드2", 1);
        CardUI card1UI = InstantiateActionCardUI(handPanel.contentTransform, "CloseCard1");
        CardUI card2UI = InstantiateActionCardUI(handPanel.contentTransform, "CloseCard2");
        RegisterCardsInHandPanel(handPanel, (card1, card1UI), (card2, card2UI));

        IList activeList = GetPrivateField<IList>(handPanel, "activeCardUIs");
        IDictionary entryMap = GetPrivateField<IDictionary>(handPanel, "_activeEntryMap");
        Assert.AreEqual(2, activeList.Count);
        Assert.AreEqual(2, entryMap.Count);

        battleUI.OnClose();
        Assert.IsTrue(battleUI.gameObject.activeSelf, "OnClose() 시점에는 아직 부모가 활성 상태여야 합니다.");
        Assert.AreEqual(0, activeList.Count, "BattleUIPanel.OnClose()에서 BattleHandPanel 손패 풀 반환이 선행 완료되어야 합니다.");
        Assert.AreEqual(0, entryMap.Count);

        // 이후 SetActive(false) / OnDisable() 호출 시 추가 오류 없이 멱등 종료
        battleUI.gameObject.SetActive(false);
        InvokePrivateMethod(handPanel, "OnDisable");
        InvokePrivateMethod(battleUI, "OnDisable");
        Assert.AreEqual(0, activeList.Count);

        // 3. OnClose() 없이 비정상 OnDisable()만 호출되어도 안전 폴백(allowPoolReturn: false)으로 정리되어야 함
        battleUI.gameObject.SetActive(true);
        InvokePrivateMethod(battleUI, "OnEnable");
        InvokePrivateMethod(handPanel, "OnEnable");

        Card card3 = CreateTestCard("폴백카드", 1);
        CardUI card3UI = InstantiateActionCardUI(handPanel.contentTransform, "FallbackCard3");
        RegisterCardsInHandPanel(handPanel, (card3, card3UI));
        Assert.AreEqual(1, activeList.Count);

        handPanel.gameObject.SetActive(false);
        InvokePrivateMethod(handPanel, "OnDisable");
        Assert.AreEqual(0, activeList.Count);
        Assert.AreEqual(0, entryMap.Count);
    }

    [Test]
    public void CardUI_EscapeDuringDrag_CancelsDragViaInputEvent_AndBlocksPauseMenuOpen()
    {
        UIDragInputGuard.ClearAll();

        GameObject inputGo = Track(new GameObject("[TestInputForDragEsc]"));
        PlayerInputController inputCtrl = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", inputCtrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);

        GameObject gsmGo = Track(new GameObject("[TestGSMForDragEsc]"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticAutoProperty<GameSceneManager>("instance", gsm);

        GameObject uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        Assert.IsNotNull(uiPrefab);
        GameObject uiGo = Track(UnityEngine.Object.Instantiate(uiPrefab));
        UIManager uiManager = uiGo.GetComponent<UIManager>();
        InvokePrivateMethod(uiManager, "Awake");
        InvokePrivateMethod(uiManager, "OnEnable");

        GameObject pausePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/PauseMenuPanel.prefab");
        Assert.IsNotNull(pausePrefab);
        GameObject pauseGo = Track(UnityEngine.Object.Instantiate(pausePrefab, uiManager.popupUILayer.transform, false));
        PauseMenuPanel pausePanel = pauseGo.GetComponent<PauseMenuPanel>();
        InvokePrivateMethod(pausePanel, "Awake");
        pausePanel.gameObject.SetActive(false);

        var cachedPanels = GetPrivateField<Dictionary<string, UIPanelBase>>(uiManager, "_cachedPanels");
        cachedPanels[UIConstants.PANEL_PAUSE_MENU] = pausePanel;

        var (canvas, eventSystem) = CreateTestCanvas("DragEscCanvas");
        CardUI cardUI = InstantiateActionCardUI(canvas.transform, "DragEscCardUI");
        cardUI.usePlayGesture = true;
        cardUI.enableZoom = true;
        cardUI.SetHandSlot(new Vector2(0f, -105f), Vector3.one, 0);

        PointerEventData pointerData = new PointerEventData(eventSystem)
        {
            button = PointerEventData.InputButton.Left
        };

        // 1. 카드 드래그 시작 -> UIDragInputGuard 활성 및 OnCancelEvent 구독 확인
        cardUI.OnBeginDrag(pointerData);
        Assert.IsTrue(cardUI.IsDragging);
        Assert.IsTrue(UIDragInputGuard.IsAnyUIDragging);

        // 2. 드래그 중 ESC 발행 -> 드래그만 취소되고 ConsumeCancel 소비, PauseMenuPanel은 열리지 않아야 함
        bool consumed = inputCtrl.ProcessEscapeCancel();
        Assert.IsTrue(consumed, "카드 드래그 중 ESC 입력은 CardUI가 ConsumeCancel()로 소비해야 합니다.");
        Assert.IsFalse(cardUI.IsDragging, "ESC 입력으로 카드 드래그가 취소되어야 합니다.");
        Assert.IsFalse(UIDragInputGuard.IsAnyUIDragging);
        Assert.IsTrue(UIDragInputGuard.WasDragCanceledThisFrame);
        Assert.IsFalse(pausePanel.gameObject.activeSelf, "카드 드래그 취소 ESC와 동시에 PauseMenuPanel이 열리면 안 됩니다.");

        // 3. 동일 프레임의 추가 ESC 호출도 WasDragCanceledThisFrame 가드로 차단되어야 함
        inputCtrl.ProcessEscapeCancel();
        Assert.IsFalse(pausePanel.gameObject.activeSelf);

        UIDragInputGuard.ClearAll();
        SetStaticAutoProperty<GameSceneManager>("instance", null);
    }

    [Test]
    public void CardUI_ResetForPool_ClearsListenersHoverDelegatesAndRestoresInitialSprite()
    {
        var (canvas, eventSystem) = CreateTestCanvas("PoolResetFullCanvas");
        CardUI cardUI = InstantiateActionCardUI(canvas.transform, "FullResetCardUI");
        Assert.IsNotNull(cardUI.cardImage, "ActionCard.prefab에 cardImage가 바인딩되어 있어야 합니다.");

        Sprite initialSprite = cardUI.cardImage.sprite;

        Texture2D tex = Track(new Texture2D(4, 4));
        Sprite overrideSprite = Track(Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f)));

        CardData cardWithSprite = new CardData
        {
            cardName = "스프라이트카드",
            displayName = "스프라이트카드",
            stamina = 1,
            targetType = "Self",
            cardSprite = overrideSprite
        };
        cardUI.UpdateCardData(cardWithSprite);
        Assert.AreSame(overrideSprite, cardUI.cardImage.sprite, "카드 데이터 적용 시 cardImage.sprite가 교체되어야 합니다.");

        int clickCalls = 0;
        int hoverStartCalls = 0;
        int hoverEndCalls = 0;
        cardUI.OnCardClick.AddListener(() => clickCalls++);
        cardUI.OnHoverZoomStarted += _ => hoverStartCalls++;
        cardUI.OnHoverZoomEnded += _ => hoverEndCalls++;
        cardUI.enableZoom = true;

        // ResetForPool 단일 진입점으로 리스너·호버 델리게이트·초기 스프라이트 일괄 초기화 검증
        cardUI.ResetForPool();

        Assert.AreSame(initialSprite, cardUI.cardImage.sprite, "ResetForPool()은 초기 cardImage.sprite를 복원해야 합니다.");

        cardUI.OnCardClick.Invoke();
        Assert.AreEqual(0, clickCalls, "ResetForPool() 후 이전 OnCardClick 리스너가 남아 있으면 안 됩니다.");

        cardUI.enableZoom = true;
        PointerEventData pointerData = new PointerEventData(eventSystem);
        cardUI.OnPointerEnter(pointerData);
        cardUI.OnPointerExit(pointerData);
        Assert.AreEqual(0, hoverStartCalls, "ResetForPool() 후 이전 OnHoverZoomStarted 델리게이트가 남아 있으면 안 됩니다.");
        Assert.AreEqual(0, hoverEndCalls, "ResetForPool() 후 이전 OnHoverZoomEnded 델리게이트가 남아 있으면 안 됩니다.");

        // 풀 재사용 후 cardSprite == null 카드로 갱신해도 직전 overrideSprite가 잔류하지 않아야 함
        CardData cardWithoutSprite = new CardData
        {
            cardName = "무스프라이트카드",
            displayName = "무스프라이트카드",
            stamina = 1,
            targetType = "Self",
            cardSprite = null
        };
        cardUI.UpdateCardData(cardWithoutSprite);
        Assert.AreSame(initialSprite, cardUI.cardImage.sprite, "cardSprite가 null인 카드 재사용 시 기본 스프라이트가 유지되어야 합니다.");
    }

    [Test]
    public void BattleHandLayoutCalculator_RowMetricsAndSlotPoses_HandlesZeroSingleMultiAndClampedWidthBoundaries()
    {
        BattleHandLayoutConfig config = new BattleHandLayoutConfig(
            maxPanelWidth: 900f,
            defaultCardSpacing: 160f,
            restingCardYOffset: -105f,
            targetingSlideDownOffset: 175f,
            targetingSelectedCardExtraOffset: 90f);

        // 1. 0장 및 음수 장 경계: 예외 없이 빈 메트릭 반환 및 중앙 폴백 포즈
        BattleHandRowMetrics zeroMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(0, in config);
        Assert.IsFalse(zeroMetrics.HasCards);
        Assert.AreEqual(0, zeroMetrics.CardCount);
        Assert.AreEqual(0f, zeroMetrics.Spacing, 0.0001f);
        Assert.AreEqual(0f, zeroMetrics.StartX, 0.0001f);

        BattleHandRowMetrics negativeMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(-3, in config);
        Assert.IsFalse(negativeMetrics.HasCards);
        Assert.AreEqual(0, negativeMetrics.CardCount);

        BattleHandCardPose zeroPose = BattleHandLayoutCalculator.ComputeSlotPose(in zeroMetrics, 0, in config, false, false);
        Assert.AreEqual(0f, zeroPose.AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(-105f, zeroPose.AnchoredPosition.y, 0.0001f);
        Assert.AreEqual(Vector3.one, zeroPose.LocalScale);
        Assert.AreEqual(Quaternion.identity, zeroPose.LocalRotation);

        // 2. 1장 경계: 정중앙(X = 0) 배치
        BattleHandRowMetrics singleMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(1, in config);
        Assert.IsTrue(singleMetrics.HasCards);
        Assert.AreEqual(1, singleMetrics.CardCount);
        Assert.AreEqual(160f, singleMetrics.Spacing, 0.0001f);
        Assert.AreEqual(0f, singleMetrics.StartX, 0.0001f);
        BattleHandCardPose singlePose = BattleHandLayoutCalculator.ComputeSlotPose(in singleMetrics, 0, in config, false, false);
        Assert.AreEqual(0f, singlePose.AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(-105f, singlePose.AnchoredPosition.y, 0.0001f);

        // 3. 최대 폭 이내 다수 장(6장: 필요 폭 800 <= 900) -> 기본 간격 160 유지 및 대칭 배치
        BattleHandRowMetrics sixMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(6, in config);
        Assert.AreEqual(160f, sixMetrics.Spacing, 0.0001f);
        Assert.AreEqual(-400f, sixMetrics.StartX, 0.0001f);
        Assert.AreEqual(-400f, BattleHandLayoutCalculator.ComputeSlotPose(in sixMetrics, 0, in config, false, false).AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(400f, BattleHandLayoutCalculator.ComputeSlotPose(in sixMetrics, 5, in config, false, false).AnchoredPosition.x, 0.0001f);

        // 4. 최대 폭 초과 다수 장(7장: 960 > 900 / 10장: 1440 > 900) -> 최대 폭 900 내 압축 및 대칭 배치
        BattleHandRowMetrics sevenMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(7, in config);
        Assert.AreEqual(150f, sevenMetrics.Spacing, 0.0001f);
        Assert.AreEqual(-450f, sevenMetrics.StartX, 0.0001f);
        Assert.AreEqual(-450f, BattleHandLayoutCalculator.ComputeSlotPose(in sevenMetrics, 0, in config, false, false).AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeSlotPose(in sevenMetrics, 3, in config, false, false).AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(450f, BattleHandLayoutCalculator.ComputeSlotPose(in sevenMetrics, 6, in config, false, false).AnchoredPosition.x, 0.0001f);

        BattleHandRowMetrics tenMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(10, in config);
        Assert.AreEqual(100f, tenMetrics.Spacing, 0.0001f);
        Assert.AreEqual(-450f, tenMetrics.StartX, 0.0001f);
        Assert.AreEqual(450f, BattleHandLayoutCalculator.ComputeSlotPose(in tenMetrics, 9, in config, false, false).AnchoredPosition.x, 0.0001f);

        // 5. 범위 밖 슬롯 인덱스 및 음수/0 폭 방어 검증
        Assert.AreEqual(-450f, BattleHandLayoutCalculator.ComputeSlotPose(in tenMetrics, -5, in config, false, false).AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(450f, BattleHandLayoutCalculator.ComputeSlotPose(in tenMetrics, 99, in config, false, false).AnchoredPosition.x, 0.0001f);

        BattleHandRowMetrics zeroWidthMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(4, 160f, 0f);
        Assert.AreEqual(0f, zeroWidthMetrics.Spacing, 0.0001f);
        Assert.AreEqual(0f, zeroWidthMetrics.StartX, 0.0001f);

        BattleHandRowMetrics negativeWidthMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(4, -50f, -200f);
        Assert.AreEqual(0f, negativeWidthMetrics.Spacing, 0.0001f);
        Assert.AreEqual(0f, negativeWidthMetrics.StartX, 0.0001f);
    }

    [Test]
    public void BattleHandLayoutCalculator_TargetingYCastDrawDiscardAndDelta_MatchExpectedFormulas()
    {
        BattleHandLayoutConfig config = new BattleHandLayoutConfig(
            maxPanelWidth: 900f,
            defaultCardSpacing: 160f,
            restingCardYOffset: -105f,
            targetingSlideDownOffset: 175f,
            targetingSelectedCardExtraOffset: 90f);

        // 1. 타깃팅 Y 오프셋 경계 (비타깃팅 우선, 비선택, 선택)
        Assert.AreEqual(-105f, BattleHandLayoutCalculator.ComputeTargetCardY(in config, isTargetingMode: false, isSelectedTargetingCard: false), 0.0001f);
        Assert.AreEqual(-105f, BattleHandLayoutCalculator.ComputeTargetCardY(in config, isTargetingMode: false, isSelectedTargetingCard: true), 0.0001f);
        Assert.AreEqual(-280f, BattleHandLayoutCalculator.ComputeTargetCardY(in config, isTargetingMode: true, isSelectedTargetingCard: false), 0.0001f);
        Assert.AreEqual(-370f, BattleHandLayoutCalculator.ComputeTargetCardY(in config, isTargetingMode: true, isSelectedTargetingCard: true), 0.0001f);

        // 2. 시전 목표 포즈 및 팝 스케일 하한(1.0) 클램핑·페이드 타이밍
        BattleHandCardPose normalCast = BattleHandLayoutCalculator.ComputeCastTargetPose(new Vector2(35f, -105f), 185f, 1.16f);
        Assert.AreEqual(35f, normalCast.AnchoredPosition.x, 0.0001f);
        Assert.AreEqual(80f, normalCast.AnchoredPosition.y, 0.0001f);
        Assert.AreEqual(new Vector3(1.16f, 1.16f, 1f), normalCast.LocalScale);
        Assert.AreEqual(Quaternion.identity, normalCast.LocalRotation);

        BattleHandCardPose clampedCast = BattleHandLayoutCalculator.ComputeCastTargetPose(new Vector2(-10f, 0f), 100f, 0.4f);
        Assert.AreEqual(Vector3.one, clampedCast.LocalScale, "castPopScale이 1 미만이면 1.0으로 하한 클램핑되어야 합니다.");

        BattleHandCardPose nanCast = BattleHandLayoutCalculator.ComputeCastTargetPose(new Vector2(5f, 10f), float.NaN, float.NaN);
        Assert.AreEqual(new Vector2(5f, 10f), nanCast.AnchoredPosition);
        Assert.AreEqual(Vector3.one, nanCast.LocalScale, "비유한 castPopScale(NaN)은 1.0으로 안전 폴백되어야 합니다.");

        BattleHandCardPose infCast = BattleHandLayoutCalculator.ComputeCastTargetPose(new Vector2(5f, 10f), 10f, float.PositiveInfinity);
        Assert.AreEqual(Vector3.one, infCast.LocalScale, "비유한 castPopScale(Infinity)은 1.0으로 안전 폴백되어야 합니다.");

        BattleHandLayoutCalculator.ComputeCastFadeTiming(0.24f, out float fadeDelay, out float fadeDuration);
        Assert.AreEqual(0.06f, fadeDelay, 0.0001f);
        Assert.AreEqual(0.18f, fadeDuration, 0.0001f);

        BattleHandLayoutCalculator.ComputeCastFadeTiming(0.02f, out float tinyFadeDelay, out float tinyFadeDuration);
        Assert.AreEqual(0.005f, tinyFadeDelay, 0.0001f);
        Assert.AreEqual(0.04f, tinyFadeDuration, 0.0001f);

        BattleHandLayoutCalculator.ComputeCastFadeTiming(-1f, out float negFadeDelay, out float negFadeDuration);
        Assert.AreEqual(0f, negFadeDelay, 0.0001f);
        Assert.AreEqual(0.04f, negFadeDuration, 0.0001f);

        // 3. 드로우 시작/버림 종료 포즈 및 스태거 딜레이 상한·음수 방어
        BattleHandCardPose drawStart = BattleHandLayoutCalculator.ComputeDrawStartPose(new Vector2(-450f, -120f), 0.2f, 15f);
        Assert.AreEqual(new Vector2(-450f, -120f), drawStart.AnchoredPosition);
        Assert.AreEqual(new Vector3(0.2f, 0.2f, 1f), drawStart.LocalScale);
        Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(0f, 0f, 15f), drawStart.LocalRotation), 0.001f);

        BattleHandCardPose discardEnd = BattleHandLayoutCalculator.ComputeDiscardEndPose(new Vector2(450f, -120f), 0.2f, -15f);
        Assert.AreEqual(new Vector2(450f, -120f), discardEnd.AnchoredPosition);
        Assert.AreEqual(new Vector3(0.2f, 0.2f, 1f), discardEnd.LocalScale);
        Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(0f, 0f, -15f), discardEnd.LocalRotation), 0.001f);

        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeDrawStaggerDelay(0, 0.05f), 0.0001f);
        Assert.AreEqual(0.10f, BattleHandLayoutCalculator.ComputeDrawStaggerDelay(2, 0.05f), 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeDrawStaggerDelay(-1, 0.05f), 0.0001f);

        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeDiscardStaggerDelay(0, 0.03f, 0.15f), 0.0001f);
        Assert.AreEqual(0.09f, BattleHandLayoutCalculator.ComputeDiscardStaggerDelay(3, 0.03f, 0.15f), 0.0001f);
        Assert.AreEqual(0.15f, BattleHandLayoutCalculator.ComputeDiscardStaggerDelay(10, 0.03f, 0.15f), 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeDiscardStaggerDelay(-2, 0.03f, 0.15f), 0.0001f);

        // 4. 포즈 델타 임계값 및 이동 지속 시간 분기
        BattleHandCardPose target = BattleHandCardPose.IdentityAt(new Vector2(100f, -105f));
        BattleHandPoseDelta withinTolerance = BattleHandLayoutCalculator.EvaluatePoseDelta(
            new Vector2(100.4f, -105f),
            new Vector3(1.005f, 1f, 1f),
            Quaternion.Euler(0f, 0f, 0.05f),
            in target);
        Assert.IsFalse(withinTolerance.NeedsAnyChange);

        BattleHandPoseDelta overTolerance = BattleHandLayoutCalculator.EvaluatePoseDelta(
            new Vector2(101f, -105f),
            new Vector3(1.02f, 1f, 1f),
            Quaternion.Euler(0f, 0f, 1f),
            in target);
        Assert.IsTrue(overTolerance.NeedsMove);
        Assert.IsTrue(overTolerance.NeedsScale);
        Assert.IsTrue(overTolerance.NeedsRotation);
        Assert.IsTrue(overTolerance.NeedsAnyChange);

        Assert.AreEqual(0.28f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(true, true, 0.28f, 0.18f, 0.20f), 0.0001f);
        Assert.AreEqual(0.18f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(false, true, 0.28f, 0.18f, 0.20f), 0.0001f);
        Assert.AreEqual(0.20f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(false, false, 0.28f, 0.18f, 0.20f), 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(true, false, float.NaN, 0.18f, 0.20f), 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(false, true, 0.28f, float.PositiveInfinity, 0.20f), 0.0001f);
        Assert.AreEqual(0f, BattleHandLayoutCalculator.ComputeLayoutMoveDuration(false, false, 0.28f, 0.18f, -0.5f), 0.0001f);

        // 5. 부모 로컬 좌표 -> 자식 앵커 기준 좌표 보정 (pivot (0.5, 0) 부모 영역: x=[-500..500], y=[0..220])
        Rect parentBounds = new Rect(-500f, 0f, 1000f, 220f);
        Vector2 anchored = BattleHandLayoutCalculator.ConvertParentLocalToAnchoredPosition(
            new Vector2(50f, 150f),
            parentBounds,
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));
        Assert.AreEqual(50f, anchored.x, 0.0001f);
        Assert.AreEqual(40f, anchored.y, 0.0001f);
    }

    [Test]
    public void BattleHandPanel_LayoutIntegration_EmptySingleManyAndTargetingReentry_MatchesCalculatorExactPoses()
    {
        var (canvas, _) = CreateTestCanvas("HandLayoutIntegrationCanvas");
        BattleUIPanel battleUI = InstantiateBattleUIPanel(canvas);
        BattleHandPanel handPanel = battleUI.HandPanel;
        handPanel.CardUIFactoryOverrideForTest = parent => InstantiateActionCardUI(parent, "DynamicHandCard").gameObject;

        BattleHandLayoutConfig config = new BattleHandLayoutConfig(
            handPanel.maxPanelWidth,
            handPanel.defaultCardSpacing,
            handPanel.RestingCardYOffset,
            GetPrivateField<float>(handPanel, "targetingSlideDownOffset"),
            GetPrivateField<float>(handPanel, "targetingSelectedCardExtraOffset"));

        // 1. 0장 경계: 빈 손패 갱신·레이아웃 재호출·타깃팅 전환 및 해제 시 예외 없이 안전 동작
        Card dummyCard = CreateTestCard("더미", 1);
        Assert.DoesNotThrow(() =>
        {
            handPanel.RefreshHand(new List<Card>());
            handPanel.UpdateCardLayout();
            handPanel.SetTargetingState(dummyCard);
            handPanel.UpdateCardLayout();
            handPanel.SetTargetingState(null);
        });
        Assert.IsFalse(handPanel.IsTargetingMode);

        // 2. 1장 배치 검증
        Card card0 = CreateTestCard("단일카드", 1);
        handPanel.RefreshHand(new List<Card> { card0 });
        CardUI singleUI = handPanel.GetHandCardUI(0);
        Assert.IsNotNull(singleUI);
        BattleHandCardPose expectedSingle = BattleHandLayoutCalculator.ComputeSlotPose(1, 0, in config, false, false);
        Assert.AreEqual(expectedSingle.AnchoredPosition.x, singleUI.CachedRectTransform.anchoredPosition.x, 0.01f);
        Assert.AreEqual(expectedSingle.AnchoredPosition.y, singleUI.CachedRectTransform.anchoredPosition.y, 0.01f);

        // 3. 다수 장(7장: 최대 폭 900 초과 압축 구간) 배치 검증
        List<Card> sevenCards = new List<Card> { card0 };
        for (int i = 1; i < 7; i++)
        {
            sevenCards.Add(CreateTestCard($"카드{i}", 1));
        }
        handPanel.RefreshHand(sevenCards);

        BattleHandRowMetrics expectedSevenMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(7, in config);
        for (int i = 0; i < 7; i++)
        {
            CardUI ui = handPanel.GetHandCardUI(i);
            Assert.IsNotNull(ui);
            BattleHandCardPose expectedPose = BattleHandLayoutCalculator.ComputeSlotPose(in expectedSevenMetrics, i, in config, false, false);
            Assert.AreEqual(expectedPose.AnchoredPosition.x, ui.CachedRectTransform.anchoredPosition.x, 0.01f);
            Assert.AreEqual(expectedPose.AnchoredPosition.y, ui.CachedRectTransform.anchoredPosition.y, 0.01f);
        }

        // 4. 타깃팅 전환 및 선택 카드 재진입(card0 -> card3 -> null) 위치 정합성 검증
        handPanel.SetTargetingState(sevenCards[0]);
        Assert.AreEqual(
            BattleHandLayoutCalculator.ComputeTargetCardY(in config, true, true),
            handPanel.GetHandCardUI(0).CachedRectTransform.anchoredPosition.y,
            0.01f);
        Assert.AreEqual(
            BattleHandLayoutCalculator.ComputeTargetCardY(in config, true, false),
            handPanel.GetHandCardUI(3).CachedRectTransform.anchoredPosition.y,
            0.01f);

        handPanel.SetTargetingState(sevenCards[3]);
        Assert.AreEqual(
            BattleHandLayoutCalculator.ComputeTargetCardY(in config, true, false),
            handPanel.GetHandCardUI(0).CachedRectTransform.anchoredPosition.y,
            0.01f);
        Assert.AreEqual(
            BattleHandLayoutCalculator.ComputeTargetCardY(in config, true, true),
            handPanel.GetHandCardUI(3).CachedRectTransform.anchoredPosition.y,
            0.01f);

        handPanel.SetTargetingState(null);
        for (int i = 0; i < 7; i++)
        {
            Assert.AreEqual(handPanel.RestingCardYOffset, handPanel.GetHandCardUI(i).CachedRectTransform.anchoredPosition.y, 0.01f);
        }

        // 5. 0장 전환 후 재드로우(2장) 및 ComputeCastTargetPose 공개 API 일치 검증
        handPanel.RefreshHand(new List<Card>());
        Assert.IsNull(handPanel.GetHandCardUI(0));

        handPanel.RefreshHand(new List<Card> { sevenCards[0], sevenCards[1] });
        BattleHandRowMetrics expectedTwoMetrics = BattleHandLayoutCalculator.ComputeRowMetrics(2, in config);
        for (int i = 0; i < 2; i++)
        {
            BattleHandCardPose expectedPose = BattleHandLayoutCalculator.ComputeSlotPose(in expectedTwoMetrics, i, in config, false, false);
            Assert.AreEqual(expectedPose.AnchoredPosition.x, handPanel.GetHandCardUI(i).CachedRectTransform.anchoredPosition.x, 0.01f);
            Assert.AreEqual(expectedPose.AnchoredPosition.y, handPanel.GetHandCardUI(i).CachedRectTransform.anchoredPosition.y, 0.01f);
        }

        handPanel.ComputeCastTargetPose(new Vector2(15f, -105f), out Vector2 facadeCastPos, out Vector3 facadeCastScale);
        BattleHandCardPose calcCastPose = BattleHandLayoutCalculator.ComputeCastTargetPose(new Vector2(15f, -105f), handPanel.CastRiseOffsetY, handPanel.CastPopScale);
        Assert.AreEqual(calcCastPose.AnchoredPosition, facadeCastPos);
        Assert.AreEqual(calcCastPose.LocalScale, facadeCastScale);
    }
}
