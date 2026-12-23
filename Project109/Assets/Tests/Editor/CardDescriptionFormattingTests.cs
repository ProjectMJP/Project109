using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [125] 카드 설명 텍스트 간결화, [effect.*]/[cardtag.*] 키워드 치환(숫자 보존) 및
/// Core 모드 전체 카드 설명 플레이스홀더·키워드 정합성을 검증하는 EditMode 테스트입니다.
/// </summary>
[TestFixture]
public class CardDescriptionFormattingTests
{
    private static readonly Regex UnresolvedCurlyRegex = new Regex(@"\{[a-zA-Z0-9_]+\}", RegexOptions.Compiled);
    private static readonly Regex UnresolvedKeywordRegex = new Regex(@"\[(effect|card|relic|cardtag|keyword)\.[a-zA-Z0-9_]+\]", RegexOptions.Compiled);

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private LuaManager _createdLuaManager;

    [SetUp]
    public void SetUp()
    {
        TooltipManager.SetTooltipEnabled(true);
    }

    [TearDown]
    public void TearDown()
    {
        TooltipManager.SetTooltipEnabled(true);

        try
        {
            ModObjectFactory.DisposeCachedDescriptions();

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
        }
    }

    private void EnsureLuaAndCoreModsLoaded()
    {
        if (LuaManager.Instance == null)
        {
            GameObject luaGo = new GameObject("TestLuaManager");
            _createdObjects.Add(luaGo);
            _createdLuaManager = luaGo.AddComponent<LuaManager>();
            InvokePrivateMethod(_createdLuaManager, "Awake");
        }

        if (ModLoader.Instance.CardDatabase == null || ModLoader.Instance.CardDatabase.Count == 0)
        {
            ModLoader.Instance.LoadAllMods();
        }
    }

    private TooltipManager CreateTestTooltipManager()
    {
        GameObject canvasGo = new GameObject("TestTooltipCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _createdObjects.Add(canvasGo);
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        GameObject ttGo = new GameObject("TooltipManager", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _createdObjects.Add(ttGo);
        ttGo.transform.SetParent(canvas.transform, false);

        GameObject templatePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/TooltipPanel.prefab");
        Assert.IsNotNull(templatePrefab, "TooltipPanel.prefab을 찾을 수 없습니다.");

        TooltipManager manager = ttGo.AddComponent<TooltipManager>();
        SetPrivateField(manager, "panelTemplatePrefab", templatePrefab.GetComponent<TooltipPanel>());
        InvokePrivateMethod(manager, "Awake");
        return manager;
    }

    [Test]
    public void ReplaceKeywordsForDisplay_PreservesTrailingNumbersAndFormatsKeywords()
    {
        EnsureLuaAndCoreModsLoaded();

        string raw = "[cardtag.Exhaust]. 3칸 [keyword.Charge]. 피해 6. [effect.Bleeding] 3, [effect.Thorns] 2.";
        string formatted = TooltipManager.ReplaceKeywordsForDisplay(raw);

        string expected =
            $"<color={UIStyleTokens.HEX_TOOLTIP_CARD_TAG}>소멸</color>. " +
            $"3칸 <color={UIStyleTokens.HEX_TOOLTIP_COMBAT_ACTION}>돌진</color>. " +
            $"피해 6. <color={UIStyleTokens.HEX_TOOLTIP_DEBUFF}>출혈</color> 3, " +
            $"<color={UIStyleTokens.HEX_TOOLTIP_BUFF}>가시</color> 2.";

        Assert.AreEqual(
            expected,
            formatted,
            "키워드 치환 시 카테고리별 시맨틱 컬러(카드태그/행동키워드/디버프/버프)가 분리 적용되고 뒤따르는 숫자와 공백이 보존되어야 합니다.");
        Assert.IsFalse(formatted.Contains("[돌진]"), "원본 대괄호 문자열([돌진])이 남아서는 안 됩니다.");
    }

    [Test]
    public void ShowKeywordTooltips_AssignsDistinctSemanticCategoriesAndSwitchesStyleModes()
    {
        EnsureLuaAndCoreModsLoaded();
        TooltipManager manager = CreateTestTooltipManager();

        string raw = "[cardtag.Exhaust]. [effect.Thorns] 2, [effect.Bleeding] 3, [keyword.Charge], [keyword.Knockback] 1.";
        manager.ShowKeywordTooltips(raw);

        var cached = GetPrivateField<List<TooltipData>>(manager, "_cachedTooltips");
        var activePanels = GetPrivateField<List<TooltipPanel>>(manager, "activePanels");
        Assert.AreEqual(5, cached.Count, "5개 키워드 서브 툴팁이 순서대로 생성되어야 합니다.");
        Assert.AreEqual(5, activePanels.Count);

        Assert.AreEqual(TooltipSemanticCategory.CardTag, cached[0].category);
        Assert.AreEqual(TooltipSemanticCategory.Buff, cached[1].category);
        Assert.AreEqual(TooltipSemanticCategory.Debuff, cached[2].category);
        Assert.AreEqual(TooltipSemanticCategory.CombatAction, cached[3].category);
        Assert.AreEqual(TooltipSemanticCategory.CombatAction, cached[4].category);

        // 기본 모드(TitleAndAccentOnly): 박스 배경/테두리는 기본값 유지, 헤더만 카테고리 색상
        Assert.AreEqual(TooltipCategoryStyleMode.TitleAndAccentOnly, manager.CategoryStyleMode);
        for (int i = 0; i < activePanels.Count; i++)
        {
            TooltipPanel panel = activePanels[i];
            TooltipSemanticCategory category = cached[i].category;
            Image bg = panel.GetComponent<Image>();
            Outline border = panel.GetComponent<Outline>();
            TMPro.TextMeshProUGUI headerText = GetPrivateField<TMPro.TextMeshProUGUI>(panel, "_headerText");

            Assert.AreEqual(UIStyleTokens.GetTooltipCategoryColor(category), headerText.color);
            Assert.AreEqual(UIStyleTokens.PanelBackground, bg.color);
            Assert.AreEqual(UIStyleTokens.AccentGold, border.effectColor);
        }

        // FullBox 모드 전환: 배경 틴트 + 테두리 + 헤더 모두 카테고리 색상 반영
        manager.SetCategoryStyleMode(TooltipCategoryStyleMode.FullBox);
        Assert.AreEqual(TooltipCategoryStyleMode.FullBox, manager.CategoryStyleMode);
        for (int i = 0; i < activePanels.Count; i++)
        {
            TooltipPanel panel = activePanels[i];
            TooltipSemanticCategory category = cached[i].category;
            Image bg = panel.GetComponent<Image>();
            Outline border = panel.GetComponent<Outline>();
            TMPro.TextMeshProUGUI headerText = GetPrivateField<TMPro.TextMeshProUGUI>(panel, "_headerText");

            Assert.AreEqual(UIStyleTokens.GetTooltipCategoryColor(category), headerText.color);
            Assert.AreEqual(UIStyleTokens.GetTooltipBoxBackgroundColor(category), bg.color);
            Assert.AreEqual(UIStyleTokens.GetTooltipCategoryColor(category), border.effectColor);
        }
    }

    [Test]
    public void CoreMod_ChargeCards_ResolveChargeKeywordAndSubTooltip()
    {
        EnsureLuaAndCoreModsLoaded();
        TooltipManager manager = CreateTestTooltipManager();

        string[] chargeCardIds = { "돌파", "어깨 치기" };
        for (int i = 0; i < chargeCardIds.Length; i++)
        {
            string cardId = chargeCardIds[i];
            Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData cardData), $"카드 '{cardId}'를 찾을 수 없습니다.");

            string rawDesc = ModObjectFactory.GetCardDescription(cardData);
            Assert.IsTrue(rawDesc.Contains("[keyword.Charge]"), $"[{cardId}] 설명에 [keyword.Charge] 토큰이 포함되어야 합니다: {rawDesc}");

            string formatted = TooltipManager.ReplaceKeywordsForDisplay(rawDesc);
            Assert.IsTrue(formatted.Contains($"<color={UIStyleTokens.HEX_TOOLTIP_COMBAT_ACTION}>돌진</color>"), $"[{cardId}] 돌진 키워드 색상 치환 실패: {formatted}");
            Assert.IsFalse(formatted.Contains("[돌진]"), $"[{cardId}] 날것의 [돌진] 문자열이 남아 있습니다: {formatted}");

            manager.ShowKeywordTooltips(rawDesc);
            var cached = GetPrivateField<List<TooltipData>>(manager, "_cachedTooltips");
            bool hasChargeTooltip = false;
            for (int j = 0; j < cached.Count; j++)
            {
                if (cached[j].header == "돌진" && cached[j].category == TooltipSemanticCategory.CombatAction && !string.IsNullOrEmpty(cached[j].body))
                {
                    hasChargeTooltip = true;
                    break;
                }
            }

            Assert.IsTrue(hasChargeTooltip, $"[{cardId}] 호버 시 '돌진' CombatAction 서브 툴팁이 생성되어야 합니다.");
        }
    }

    [Test]
    public void ShowKeywordTooltips_GeneratesSubTooltipsWithoutUnresolvedPlaceholders()
    {
        EnsureLuaAndCoreModsLoaded();
        TooltipManager manager = CreateTestTooltipManager();

        string raw = "[cardtag.Exhaust]. 피해 6. [effect.Bleeding] 2, [effect.Stun] 1.5초, [effect.Frenzy] 1.";
        manager.ShowKeywordTooltips(raw);

        var cached = GetPrivateField<List<TooltipData>>(manager, "_cachedTooltips");
        Assert.IsNotNull(cached);
        Assert.AreEqual(4, cached.Count, "Exhaust, Bleeding, Stun, Frenzy 4개 키워드 툴팁이 모두 생성되어야 합니다.");

        for (int i = 0; i < cached.Count; i++)
        {
            Assert.IsFalse(string.IsNullOrEmpty(cached[i].header), $"툴팁[{i}] 헤더가 비어 있습니다.");
            Assert.IsFalse(string.IsNullOrEmpty(cached[i].body), $"툴팁[{i}] 본문이 비어 있습니다.");
            Assert.IsFalse(
                UnresolvedCurlyRegex.IsMatch(cached[i].body),
                $"툴팁[{cached[i].header}] 본문에 미치환 플레이스홀더가 남아 있습니다: {cached[i].body}");
        }
    }

    [Test]
    public void CoreMod_AllCards_DescriptionPlaceholdersAndKeywordsResolveCleanly()
    {
        EnsureLuaAndCoreModsLoaded();

        var errors = new List<string>();
        foreach (KeyValuePair<string, CardData> kv in ModLoader.Instance.CardDatabase)
        {
            CardData cardData = kv.Value;
            string rawDesc = ModObjectFactory.GetCardDescription(cardData);
            if (string.IsNullOrWhiteSpace(rawDesc))
            {
                errors.Add($"[{kv.Key}] GetCardDescription 결과가 비어 있습니다.");
                continue;
            }

            if (UnresolvedCurlyRegex.IsMatch(rawDesc))
            {
                errors.Add($"[{kv.Key}] 미치환 중괄호 플레이스홀더 잔존: {rawDesc}");
            }

            string formatted = TooltipManager.ReplaceKeywordsForDisplay(rawDesc);
            if (UnresolvedKeywordRegex.IsMatch(formatted))
            {
                errors.Add($"[{kv.Key}] 미치환 키워드 태그 잔존: {formatted}");
            }
        }

        Assert.IsEmpty(errors, "Core 카드 설명 정합성 검증 실패:\n" + string.Join("\n", errors));
    }

    [Test]
    public void CardRangeSummaryFormatter_FormatsAllTargetTypesAndEffectAreasAccurately()
    {
        // 1. Self
        var selfCard = new CardData { cardName = "SelfTest", targetType = "Self" };
        Assert.IsTrue(CardRangeSummaryFormatter.TryFormat(selfCard, out string header, out string body));
        Assert.AreEqual(CardRangeSummaryFormatter.DefaultTooltipHeader, header);
        Assert.AreEqual("자신", body);

        // 2. SingleEnemy (사거리 1~3)
        var singleCard = new CardData { cardName = "SingleTest", targetType = "SingleEnemy", targetMinDistance = 1, targetMaxDistance = 3 };
        Assert.AreEqual("사거리 1~3 · 단일", CardRangeSummaryFormatter.FormatBody(singleCard));

        // 3. Directional (area 없음, 근접 1칸)
        var meleeDirCard = new CardData { cardName = "MeleeDir", targetType = "Directional", targetMinDistance = 1, targetMaxDistance = 1 };
        Assert.AreEqual("사거리 1 · 전방 단일", CardRangeSummaryFormatter.FormatBody(meleeDirCard));

        // 4. Directional + HexCone
        var coneCard = new CardData
        {
            cardName = "ConeTest",
            targetType = "Directional",
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "HexCone", distance = 2 } }
        };
        Assert.AreEqual("전방 부채꼴 2칸", CardRangeSummaryFormatter.FormatBody(coneCard));

        // 5. Directional + DirectionalLine (관통 + 폭 3)
        var pierceLineCard = new CardData
        {
            cardName = "PierceLine",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 4,
            isPiercing = true,
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "DirectionalLine", distance = 4, width = 3 } }
        };
        Assert.AreEqual("사거리 1~4 · 전방 직선 관통 (폭 3)", CardRangeSummaryFormatter.FormatBody(pierceLineCard));

        // 6. AreaSelf + HexRing / WholeMap
        var ringCard = new CardData
        {
            cardName = "RingTest",
            targetType = "AreaSelf",
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "HexRing", distance = 1 } }
        };
        Assert.AreEqual("자신 주변 1칸", CardRangeSummaryFormatter.FormatBody(ringCard));

        var wholeMapCard = new CardData
        {
            cardName = "WholeMapTest",
            targetType = "AreaSelf",
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "WholeMap", distance = 0 } }
        };
        Assert.AreEqual("전장 전체", CardRangeSummaryFormatter.FormatBody(wholeMapCard));

        // 7. AreaGround + HexCross + 장애물 무시
        var groundCard = new CardData
        {
            cardName = "GroundTest",
            targetType = "AreaGround",
            targetMinDistance = 1,
            targetMaxDistance = 5,
            ignoreObstacles = true,
            additionalEffectAreaList = new List<EffectArea> { new EffectArea { areaType = "HexCross", distance = 1 } }
        };
        Assert.AreEqual("사거리 1~5 · X자 1칸 · 장애물 무시", CardRangeSummaryFormatter.FormatBody(groundCard));

        // 8. MultiEnemy / RandomEnemy / AllEnemies / AllAllies
        var multiCard = new CardData { cardName = "MultiTest", targetType = "MultiEnemy", targetMinDistance = 1, targetMaxDistance = 5, targetCount = 2 };
        Assert.AreEqual("사거리 1~5 · 적 2명 지정", CardRangeSummaryFormatter.FormatBody(multiCard));

        var randomCard = new CardData { cardName = "RandomTest", targetType = "RandomEnemy", targetMinDistance = 1, targetMaxDistance = 5, targetCount = 2 };
        Assert.AreEqual("사거리 1~5 · 무작위 적 2명", CardRangeSummaryFormatter.FormatBody(randomCard));

        Assert.AreEqual("전장 전체 · 모든 적", CardRangeSummaryFormatter.FormatBody(new CardData { targetType = "AllEnemies" }));
        Assert.AreEqual("전장 전체 · 모든 아군", CardRangeSummaryFormatter.FormatBody(new CardData { targetType = "AllAllies" }));

        // 9. Unplayable 카드는 범위 박스 생략
        var unplayableCard = new CardData
        {
            cardName = "CurseTest",
            targetType = "Self",
            defaultTags = new List<string> { "Unplayable" }
        };
        Assert.IsFalse(CardRangeSummaryFormatter.TryFormat(unplayableCard, out _, out _));

        // 10. 강화 분기 effectAreaOverride 우선 적용 검증
        var overrideAreas = new List<EffectArea> { new EffectArea { areaType = "HexCone", distance = 2 } };
        Assert.IsTrue(CardRangeSummaryFormatter.TryFormat(meleeDirCard, out _, out string upgradedBody, overrideAreas));
        Assert.AreEqual("전방 부채꼴 2칸", upgradedBody);
    }

    [Test]
    public void ShowCardTooltips_PlacesRangeAreaBoxAtTopWithDedicatedStyleAndToggle()
    {
        EnsureLuaAndCoreModsLoaded();
        TooltipManager manager = CreateTestTooltipManager();

        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("돌파", out CardData chargeCard));
        string rawDesc = ModObjectFactory.GetCardDescription(chargeCard);

        manager.ShowCardTooltips(chargeCard, rawDesc, chargeCard.additionalEffectAreaList);

        var cached = GetPrivateField<List<TooltipData>>(manager, "_cachedTooltips");
        var activePanels = GetPrivateField<List<TooltipPanel>>(manager, "activePanels");

        Assert.GreaterOrEqual(cached.Count, 2, "최상단 사거리·범위 박스와 키워드 서브 툴팁이 함께 표시되어야 합니다.");
        Assert.AreEqual(cached.Count, activePanels.Count);

        // 0번 인덱스는 항상 사거리·범위 전용 박스
        Assert.AreEqual(TooltipSemanticCategory.RangeArea, cached[0].category);
        Assert.AreEqual(CardRangeSummaryFormatter.DefaultTooltipHeader, cached[0].header);
        Assert.AreEqual("사거리 1~3 · 전방 직선", cached[0].body);

        // 기본 모드: 최상단 RangeArea는 FullBox(틸 틴트+테두리), 하위 키워드 박스는 TitleAndAccentOnly(기본 슬레이트+골드)
        Assert.AreEqual(TooltipCategoryStyleMode.FullBox, manager.RangeAreaStyleMode);
        Assert.AreEqual(TooltipCategoryStyleMode.TitleAndAccentOnly, manager.CategoryStyleMode);

        TooltipPanel topPanel = activePanels[0];
        Assert.AreEqual(TooltipSemanticCategory.RangeArea, topPanel.CurrentCategory);
        Assert.AreEqual(TooltipCategoryStyleMode.FullBox, topPanel.CurrentStyleMode);
        Assert.AreEqual(UIStyleTokens.TooltipCategoryRangeArea, GetPrivateField<TMPro.TextMeshProUGUI>(topPanel, "_headerText").color);
        Assert.AreEqual(UIStyleTokens.GetTooltipBoxBackgroundColor(TooltipSemanticCategory.RangeArea), topPanel.GetComponent<Image>().color);
        Assert.AreEqual(UIStyleTokens.TooltipCategoryRangeArea, topPanel.GetComponent<Outline>().effectColor);

        TooltipPanel subPanel = activePanels[1];
        Assert.AreNotEqual(TooltipSemanticCategory.RangeArea, subPanel.CurrentCategory);
        Assert.AreEqual(TooltipCategoryStyleMode.TitleAndAccentOnly, subPanel.CurrentStyleMode);
        Assert.AreEqual(UIStyleTokens.PanelBackground, subPanel.GetComponent<Image>().color);
        Assert.AreEqual(UIStyleTokens.AccentGold, subPanel.GetComponent<Outline>().effectColor);

        // SetRangeAreaStyleMode로 TitleAndAccentOnly 전환 시 최상단 박스 스타일 즉시 반영
        manager.SetRangeAreaStyleMode(TooltipCategoryStyleMode.TitleAndAccentOnly);
        Assert.AreEqual(TooltipCategoryStyleMode.TitleAndAccentOnly, topPanel.CurrentStyleMode);
        Assert.AreEqual(UIStyleTokens.PanelBackground, topPanel.GetComponent<Image>().color);
        Assert.AreEqual(UIStyleTokens.AccentGold, topPanel.GetComponent<Outline>().effectColor);

        // 키워드가 없는 단순 카드도 사거리·범위 박스 1개가 정상 표시되어야 함
        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("검격", out CardData strikeCard));
        manager.ShowCardTooltips(strikeCard, ModObjectFactory.GetCardDescription(strikeCard), strikeCard.additionalEffectAreaList);
        Assert.IsTrue(manager.gameObject.activeSelf);
        Assert.AreEqual(1, cached.Count);
        Assert.AreEqual(TooltipSemanticCategory.RangeArea, cached[0].category);
        Assert.AreEqual("사거리 1 · 전방 단일", cached[0].body);
    }

    [Test]
    public void CoreMod_AllPlayableCards_GenerateValidRangeAreaSummaries()
    {
        EnsureLuaAndCoreModsLoaded();

        var errors = new List<string>();
        foreach (KeyValuePair<string, CardData> kv in ModLoader.Instance.CardDatabase)
        {
            CardData cardData = kv.Value;
            bool isUnplayable = CardRangeSummaryFormatter.HasUnplayableDefaultTag(cardData);
            bool formatted = CardRangeSummaryFormatter.TryFormat(cardData, out string header, out string body);

            if (isUnplayable)
            {
                if (formatted)
                {
                    errors.Add($"[{kv.Key}] Unplayable 카드는 사거리·범위 박스를 생략해야 합니다. (출력: {body})");
                }
            }
            else
            {
                if (!formatted || string.IsNullOrWhiteSpace(header) || string.IsNullOrWhiteSpace(body))
                {
                    errors.Add($"[{kv.Key}] 사거리·범위 요약 생성 실패 (targetType={cardData.targetType})");
                }
            }
        }

        Assert.IsEmpty(errors, "Core 전체 카드 사거리·범위 요약 검증 실패:\n" + string.Join("\n", errors));
    }

    [Test]
    public void CardUI_HoverTooltip_DisplaysRangeAreaBoxForBothCardDataAndCardInstance()
    {
        EnsureLuaAndCoreModsLoaded();
        TooltipManager manager = CreateTestTooltipManager();

        GameObject cardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/ActionCard.prefab");
        Assert.IsNotNull(cardPrefab, "ActionCard.prefab을 찾을 수 없습니다.");

        GameObject cardGo = UnityEngine.Object.Instantiate(cardPrefab);
        _createdObjects.Add(cardGo);
        CardUI cardUI = cardGo.GetComponent<CardUI>();
        Assert.IsNotNull(cardUI);

        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("어깨 치기", out CardData shoulderCardData));

        // 1. CardData 바인딩 경로 (보상 선택, 상점 등)
        cardUI.UpdateCardData(shoulderCardData);
        InvokePrivateMethod(cardUI, "ShowCardKeywordTooltips");

        var cached = GetPrivateField<List<TooltipData>>(manager, "_cachedTooltips");
        Assert.IsTrue(manager.gameObject.activeSelf);
        Assert.GreaterOrEqual(cached.Count, 2);
        Assert.AreEqual(TooltipSemanticCategory.RangeArea, cached[0].category);
        Assert.AreEqual("사거리 1~3 · 단일", cached[0].body);

        // 2. Card 인스턴스 바인딩 경로 (손패, 덱 뷰, 도감 등)
        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("대검 휩쓸기", out CardData sweepCardData));
        Card cardInstance = ModObjectFactory.CreateCard(sweepCardData, null, bindCharacterEvents: false);
        Assert.IsNotNull(cardInstance);
        try
        {
            cardUI.UpdateCardInstance(cardInstance);
            InvokePrivateMethod(cardUI, "ShowCardKeywordTooltips");

            Assert.IsTrue(manager.gameObject.activeSelf);
            Assert.GreaterOrEqual(cached.Count, 1);
            Assert.AreEqual(TooltipSemanticCategory.RangeArea, cached[0].category);
            Assert.AreEqual("전방 부채꼴 1칸", cached[0].body);
        }
        finally
        {
            cardInstance.Dispose();
        }
    }

    private static void InvokePrivateMethod(object target, string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, null);
    }

    private static void InvokeStaticMethod<T>(string methodName)
    {
        InvokeStaticMethod(typeof(T), methodName);
    }

    private static void InvokeStaticMethod(Type type, string methodName)
    {
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method != null)
        {
            method.Invoke(null, null);
        }
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }
}
