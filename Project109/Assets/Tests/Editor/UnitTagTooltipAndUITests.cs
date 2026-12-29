using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [148] UnitTag 로컬라이징(ko/en/폴백), UIStyleTokens/TooltipManager 시맨틱 카테고리 렌더링,
/// 및 전투 유닛 UI(CharacterEffectItemUI, CharacterEffectListUI, CharacterUIController,
/// BattleSideUnitCardUI, BattleTimelineSlotUI) 바인딩을 검증하는 EditMode 테스트입니다.
/// </summary>
[TestFixture]
public class UnitTagTooltipAndUITests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Character> _createdCharacters = new List<Character>();
    private LuaManager _createdLuaManager;
    private string _originalLanguage;

    private sealed class StubCharacterController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public string DisplayName { get; }

        public StubCharacterController(Character character, string displayName = "TestUnit")
        {
            controlledCharacter = character;
            DisplayName = displayName;
        }

        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    [SetUp]
    public void SetUp()
    {
        _originalLanguage = LocalizationManager.CurrentLanguage;
        LocalizationManager.CurrentLanguage = "ko";
        TooltipManager.SetTooltipEnabled(true);
    }

    [TearDown]
    public void TearDown()
    {
        TooltipManager.SetTooltipEnabled(true);
        LocalizationManager.CurrentLanguage = _originalLanguage ?? LocalizationManager.DEFAULT_LANGUAGE;

        try
        {
            // unity-test-rule: Character/GameObject를 먼저 정리한 뒤 LuaManager.Dispose() 호출
            for (int i = _createdCharacters.Count - 1; i >= 0; i--)
            {
                if (_createdCharacters[i] != null)
                {
                    _createdCharacters[i].ClearUnitTags();
                }
            }
            _createdCharacters.Clear();

            GameObject luaGo = _createdLuaManager != null ? _createdLuaManager.gameObject : null;
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null && _createdObjects[i] != luaGo)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();

            if (_createdLuaManager != null)
            {
                _createdLuaManager.Dispose();
                _createdLuaManager = null;
            }
            if (luaGo != null)
            {
                UnityEngine.Object.DestroyImmediate(luaGo);
            }
        }
        finally
        {
            SetStaticField<TooltipManager>("instance", null);
            EditorTestResetUtility.ResetLuaAndModStaticState();
            EditorTestResetUtility.ResetTransientSingletons();
            LocalizationManager.CurrentLanguage = _originalLanguage ?? LocalizationManager.DEFAULT_LANGUAGE;
        }
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private void EnsureLuaAndCoreModsLoaded()
    {
        if (LuaManager.Instance == null)
        {
            GameObject luaGo = Track(new GameObject("TestLuaManager"));
            _createdLuaManager = luaGo.AddComponent<LuaManager>();
            InvokePrivateMethod(_createdLuaManager, "Awake");
        }

        if (ModLoader.Instance.EffectDatabase == null || ModLoader.Instance.EffectDatabase.Count == 0)
        {
            ModLoader.Instance.LoadAllMods();
        }
    }

    private Character CreateCharacter(string name, CharacterFaction faction = CharacterFaction.Enemy)
    {
        GameObject go = Track(new GameObject(name));
        Character c = go.AddComponent<Character>();
        InvokePrivateMethod(c, "Awake");
        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 100f,
            staminaRegenPerSecond = 20f,
            moveStaminaCost = 4
        });
        c.curStamina = 50f;
        _createdCharacters.Add(c);
        return c;
    }

    private Canvas CreateTestCanvas(string name)
    {
        GameObject canvasGo = Track(new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        return canvas;
    }

    private TooltipManager CreateTestTooltipManager(Canvas parentCanvas)
    {
        GameObject ttGo = Track(new GameObject("TooltipManager", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)));
        ttGo.transform.SetParent(parentCanvas.transform, false);

        GameObject templatePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TooltipPanel.prefab");
        Assert.IsNotNull(templatePrefab, "TooltipPanel.prefab을 찾을 수 없습니다.");

        TooltipManager manager = ttGo.AddComponent<TooltipManager>();
        SetPrivateField(manager, "panelTemplatePrefab", templatePrefab.GetComponent<TooltipPanel>());
        InvokePrivateMethod(manager, "Awake");
        return manager;
    }

    private Effect CreateTestEffect(string id, string displayName, EffectType effectType, int stack = 1, float duration = 0f)
    {
        EffectData data = new EffectData
        {
            effectName = id,
            displayName = displayName,
            description = "테스트 이펙트 설명",
            effectType = effectType,
            clockType = EffectClockType.Time,
            isPermanent = duration <= 0f,
            maxStack = 99
        };
        Effect effect = new Effect(data, null);
        effect.OnAdded(null, null, stack, duration);
        return effect;
    }

    [Test]
    public void LocalizationAndStyleTokens_UnitTagLarge_SupportsKoEnAndFallback()
    {
        EnsureLuaAndCoreModsLoaded();

        // 1. UIStyleTokens 시맨틱 카테고리 색상/Hex 확인
        Assert.AreEqual(UIStyleTokens.TooltipCategoryUnitTag, UIStyleTokens.GetTooltipCategoryColor(TooltipSemanticCategory.UnitTag));
        Assert.AreEqual(UIStyleTokens.HEX_TOOLTIP_UNIT_TAG, UIStyleTokens.GetTooltipCategoryHex(TooltipSemanticCategory.UnitTag));
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, TooltipManager.ResolveKeywordCategory("unittag", "Large"));

        // 2. ko.yaml 검증
        LocalizationManager.CurrentLanguage = "ko";
        TooltipData koData = TooltipManager.BuildUnitTagTooltipData("Large", "FallbackName", "FallbackDesc");
        Assert.AreEqual("대형", koData.header);
        Assert.IsTrue(koData.body.Contains("부동") || koData.body.Contains("강제 이동"), $"ko 설명이 기대와 다릅니다: {koData.body}");
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, koData.category);

        // 3. en.yaml 검증
        LocalizationManager.CurrentLanguage = "en";
        TooltipData enData = TooltipManager.BuildUnitTagTooltipData("Large", "FallbackName", "FallbackDesc");
        Assert.AreEqual("Large", enData.header);
        Assert.IsTrue(enData.body.Contains("knockback") || enData.body.Contains("Immovable"), $"en 설명이 기대와 다릅니다: {enData.body}");
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, enData.category);

        // 4. 미등록 태그 폴백 검증
        TooltipData fallbackData = TooltipManager.BuildUnitTagTooltipData("UnknownCustomTag", "커스텀태그", "커스텀 설명");
        Assert.AreEqual("커스텀태그", fallbackData.header);
        Assert.AreEqual("커스텀 설명", fallbackData.body);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, fallbackData.category);
    }

    [Test]
    public void TooltipManager_ReplacesUnitTagKeywordAndRendersUnitTagCategoryStyle()
    {
        EnsureLuaAndCoreModsLoaded();
        Canvas canvas = CreateTestCanvas("TooltipTestCanvas");
        TooltipManager manager = CreateTestTooltipManager(canvas);

        string formatted = TooltipManager.ReplaceKeywordsForDisplay("특성: [unittag.Large]");
        Assert.AreEqual($"특성: <color={UIStyleTokens.HEX_TOOLTIP_UNIT_TAG}>대형</color>", formatted);

        manager.ShowKeywordTooltips("[unittag.Large]");
        var activePanels = GetPrivateField<List<TooltipPanel>>(manager, "activePanels");
        Assert.AreEqual(1, activePanels.Count);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, activePanels[0].CurrentCategory);

        TMP_Text headerText = GetPrivateField<TextMeshProUGUI>(activePanels[0], "_headerText");
        Assert.AreEqual("대형", headerText.text);
        Assert.AreEqual(UIStyleTokens.TooltipCategoryUnitTag, headerText.color);
    }

    [Test]
    public void CharacterEffectItemUI_SetupUnitTagAndReuseForEffect_RestoresVisualsCleanly()
    {
        EnsureLuaAndCoreModsLoaded();
        GameObject itemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterEffectItemUI.prefab");
        Assert.IsNotNull(itemPrefab, "CharacterEffectItemUI.prefab을 찾을 수 없습니다.");

        Canvas canvas = CreateTestCanvas("ItemReuseCanvas");
        GameObject itemGo = Track(UnityEngine.Object.Instantiate(itemPrefab, canvas.transform, false));
        CharacterEffectItemUI itemUI = itemGo.GetComponent<CharacterEffectItemUI>();
        InvokePrivateMethod(itemUI, "Awake");

        Image iconImage = GetPrivateField<Image>(itemUI, "iconImage");
        Image borderImage = GetPrivateField<Image>(itemUI, "outlineBorderImage");
        Color initialIconColor = iconImage.color;

        Character enemy = CreateCharacter("OblivionWarden");
        enemy.AddUnitTag("Large");
        Assert.AreEqual(1, enemy.AttachedUnitTags.Count);
        UnitTag largeTag = enemy.AttachedUnitTags[0];

        // 1. UnitTag 바인딩 확인
        itemUI.SetupUnitTag(largeTag);
        Assert.AreSame(largeTag, itemUI.TargetUnitTag);
        Assert.IsNull(itemUI.TargetEffect);
        Assert.AreEqual(UIStyleTokens.TooltipCategoryUnitTag, borderImage.color);

        TooltipTrigger trigger = itemUI.GetComponent<TooltipTrigger>();
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, trigger.Category);
        Assert.AreEqual("대형", trigger.HeaderText);
        Assert.IsNotEmpty(trigger.BodyText);

        // 2. 풀 반환 후 Effect 재사용 시 잔여 상태 원복 확인
        itemUI.ResetForPool();
        Assert.IsNull(itemUI.TargetUnitTag);
        Assert.AreEqual(initialIconColor, iconImage.color);

        Effect buff = CreateTestEffect("Immovable", "부동", EffectType.Buff, stack: 1, duration: 0f);
        itemUI.Setup(buff);
        Assert.AreSame(buff, itemUI.TargetEffect);
        Assert.IsNull(itemUI.TargetUnitTag);
        Assert.AreEqual(initialIconColor, iconImage.color);
        Assert.AreEqual(TooltipSemanticCategory.Default, trigger.Category);
    }

    [Test]
    public void CharacterEffectListUI_And_CharacterUIController_SyncUnitTagsInDotAndIconModes()
    {
        EnsureLuaAndCoreModsLoaded();
        GameObject listPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterEffectListUI.prefab");
        Assert.IsNotNull(listPrefab, "CharacterEffectListUI.prefab을 찾을 수 없습니다.");

        Canvas canvas = CreateTestCanvas("WorldEffectListCanvas");
        Character enemy = CreateCharacter("OblivionWarden");
        enemy.AddUnitTag("Large");
        Assert.AreEqual(1, enemy.AttachedUnitTags.Count);

        // 1. 도트 모드 (기본 프리팹 설정 useDotMode = true)
        GameObject dotListGo = Track(UnityEngine.Object.Instantiate(listPrefab, canvas.transform, false));
        CharacterEffectListUI dotListUI = dotListGo.GetComponent<CharacterEffectListUI>();
        InvokePrivateMethod(dotListUI, "Awake");
        Assert.IsTrue(dotListUI.UseDotMode);

        CharacterUIController uiController = enemy.gameObject.AddComponent<CharacterUIController>();
        InvokePrivateMethod(uiController, "Awake");
        SetPrivateField(uiController, "effectListUI", dotListUI);

        uiController.RefreshAll();
        Assert.AreEqual(1, dotListUI.ActiveUnitTagCount, "RefreshAll 시 활성 UnitTag 도트가 동기화되어야 합니다.");
        Assert.AreEqual(1, dotListUI.ActiveEffectCount, "Large 태그가 부여한 Immovable 버프 1개가 별도 Effect 카운트로 유지되어야 합니다.");

        dotListUI.ClearAll();
        Assert.AreEqual(0, dotListUI.ActiveUnitTagCount);
        Assert.AreEqual(0, dotListUI.ActiveEffectCount);

        // 2. 아이콘 모드 (useDotMode = false) — TooltipTrigger 생성 확인
        GameObject iconListGo = Track(UnityEngine.Object.Instantiate(listPrefab, canvas.transform, false));
        CharacterEffectListUI iconListUI = iconListGo.GetComponent<CharacterEffectListUI>();
        SetPrivateField(iconListUI, "useDotMode", false);
        InvokePrivateMethod(iconListUI, "Awake");

        iconListUI.SyncUnitTags(enemy.AttachedUnitTags);
        Assert.AreEqual(1, iconListUI.ActiveUnitTagCount);
        Assert.AreEqual(1, iconListUI.ActiveUnitTagItems.Count);
        TooltipTrigger tagTrigger = iconListUI.ActiveUnitTagItems[0].GetComponent<TooltipTrigger>();
        Assert.IsNotNull(tagTrigger);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, tagTrigger.Category);
        Assert.AreEqual("대형", tagTrigger.HeaderText);
    }

    [Test]
    public void BattleSideUnitCardUI_ExposesUnitTagItemAndHoverTooltip_AndClearsOnUnbind()
    {
        EnsureLuaAndCoreModsLoaded();
        GameObject cardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleSideUnitCardUI.prefab");
        Assert.IsNotNull(cardPrefab, "BattleSideUnitCardUI.prefab을 찾을 수 없습니다.");

        Canvas canvas = CreateTestCanvas("SideCardTestCanvas");
        TooltipManager tooltipManager = CreateTestTooltipManager(canvas);

        GameObject cardGo = Track(UnityEngine.Object.Instantiate(cardPrefab, canvas.transform, false));
        BattleSideUnitCardUI cardUI = cardGo.GetComponent<BattleSideUnitCardUI>();
        InvokePrivateMethod(cardUI, "Awake");

        Character enemy = CreateCharacter("OblivionWarden");
        enemy.AddUnitTag("Large");
        var ctrl = new StubCharacterController(enemy, "망각의 거한");

        cardUI.Bind(ctrl, isPlayerSide: false);

        // Effect와 UnitTag 리스트 분리 확인
        Assert.AreEqual(1, cardUI.ActiveUnitTagItems.Count);
        Assert.AreEqual(1, cardUI.ActiveEffectItems.Count, "Immovable 상시 버프는 ActiveEffectItems에 별도로 유지되어야 합니다.");

        TooltipTrigger tagTrigger = cardUI.ActiveUnitTagItems[0].GetComponent<TooltipTrigger>();
        Assert.IsNotNull(tagTrigger);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, tagTrigger.Category);
        Assert.AreEqual("대형", tagTrigger.HeaderText);
        Assert.AreEqual(TooltipPlacementMode.HorizontalInward, GetPrivateField<TooltipPlacementMode>(tagTrigger, "placementMode"));

        // 카드 호버 시 UnitTag 스택 툴팁 노출 및 이탈 시 숨김 확인
        cardUI.OnPointerEnter(new PointerEventData(null));
        var activePanels = GetPrivateField<List<TooltipPanel>>(tooltipManager, "activePanels");
        Assert.IsTrue(tooltipManager.gameObject.activeSelf);
        Assert.AreEqual(1, activePanels.Count);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, activePanels[0].CurrentCategory);

        cardUI.OnPointerExit(new PointerEventData(null));
        Assert.IsFalse(tooltipManager.gameObject.activeSelf);

        // Unbind 시 UnitTag/Effect 아이템 모두 풀 반납 확인
        cardUI.Unbind();
        Assert.AreEqual(0, cardUI.ActiveUnitTagItems.Count);
        Assert.AreEqual(0, cardUI.ActiveEffectItems.Count);
    }

    [Test]
    public void BattleTimelineSlotUI_HoverIncludesUnitTagTooltipPanel()
    {
        EnsureLuaAndCoreModsLoaded();
        GameObject slotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelineSlotUI.prefab");
        Assert.IsNotNull(slotPrefab, "BattleTimelineSlotUI.prefab을 찾을 수 없습니다.");

        Canvas canvas = CreateTestCanvas("TimelineSlotTestCanvas");
        TooltipManager tooltipManager = CreateTestTooltipManager(canvas);

        GameObject slotGo = Track(UnityEngine.Object.Instantiate(slotPrefab, canvas.transform, false));
        BattleTimelineSlotUI slotUI = slotGo.GetComponent<BattleTimelineSlotUI>();
        InvokePrivateMethod(slotUI, "Awake");

        Character enemy = CreateCharacter("OblivionWarden");
        enemy.AddUnitTag("Large");
        var ctrl = new StubCharacterController(enemy, "망각의 거한");

        TimelineEntry entry = new TimelineEntry
        {
            controller = ctrl,
            character = enemy,
            isPlayerTeam = false,
            isCurrentTurn = false,
            isPredictedNextTurn = false,
            timeUntilTurn = 1.5f
        };

        slotUI.Bind(in entry, isGhost: false);
        slotUI.OnPointerEnter(new PointerEventData(null));

        var activePanels = GetPrivateField<List<TooltipPanel>>(tooltipManager, "activePanels");
        Assert.IsTrue(tooltipManager.gameObject.activeSelf);
        Assert.AreEqual(2, activePanels.Count, "기본 타임라인 슬롯 툴팁 + UnitTag(Large) 툴팁 박스 총 2개가 렌더링되어야 합니다.");
        Assert.AreEqual(TooltipSemanticCategory.Default, activePanels[0].CurrentCategory);
        Assert.AreEqual(TooltipSemanticCategory.UnitTag, activePanels[1].CurrentCategory);

        TMP_Text tagHeader = GetPrivateField<TextMeshProUGUI>(activePanels[1], "_headerText");
        Assert.AreEqual("대형", tagHeader.text);

        slotUI.OnPointerExit(new PointerEventData(null));
        Assert.IsFalse(tooltipManager.gameObject.activeSelf);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void InvokeStaticMethod<T>(string methodName)
    {
        MethodInfo method = typeof(T).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method != null)
        {
            method.Invoke(null, null);
        }
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }
}
