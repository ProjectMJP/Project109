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
    private static readonly Regex UnresolvedKeywordRegex = new Regex(@"\[(effect|card|relic|cardtag)\.[a-zA-Z0-9_]+\]", RegexOptions.Compiled);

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

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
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
        }
        finally
        {
            SetStaticField<TooltipManager>("instance", null);
            InvokeStaticMethod<LuaManager>("ResetStaticState");
            InvokeStaticMethod<ModLoader>("ResetStaticState");
            InvokeStaticMethod(typeof(ModObjectFactory), "ResetStaticState");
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

        string raw = "[cardtag.Exhaust]. 피해 6. [effect.Bleeding] 3, [effect.Thorns] 2.";
        string formatted = TooltipManager.ReplaceKeywordsForDisplay(raw);

        Assert.AreEqual(
            "<color=#FFCC00>소멸</color>. 피해 6. <color=#FF7F00>출혈</color> 3, <color=#FF7F00>가시</color> 2.",
            formatted,
            "키워드 치환 시 뒤따르는 숫자와 공백이 사라지지 않고 그대로 보존되어야 합니다.");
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
