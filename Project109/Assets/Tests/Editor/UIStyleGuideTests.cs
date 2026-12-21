using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [122-1] UI 공통 스타일 가이드(다크 슬레이트 &amp; 골드) 토큰·컴포넌트 규격 검증 EditMode 테스트입니다.
/// </summary>
public class UIStyleGuideTests
{
    private readonly List<GameObject> _createdObjects = new List<GameObject>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }

        _createdObjects.Clear();
    }

    [Test]
    public void ColorPalette_MatchesDarkSlateAndGoldSpecification()
    {
        AssertColorHex(UIStyleTokens.PanelBackground, "#14151A", 0.92f);
        AssertColorHex(UIStyleTokens.Border, "#4A443B", 1.0f);
        AssertColorHex(UIStyleTokens.Divider, "#4A443B", 1.0f);
        AssertColorHex(UIStyleTokens.TextPrimary, "#F0ECE1", 1.0f);
        AssertColorHex(UIStyleTokens.TextSecondary, "#9E988C", 1.0f);
        AssertColorHex(UIStyleTokens.AccentGold, "#DFB456", 1.0f);
        AssertColorHex(UIStyleTokens.StatePositive, "#4ADE80", 1.0f);
        AssertColorHex(UIStyleTokens.StateNegative, "#F87171", 1.0f);

        Assert.AreEqual(0.40f, UIStyleTokens.StateDisabled.a, 0.005f);
        Assert.AreEqual(0.40f, UIStyleTokens.DisabledAlpha, 0.001f);
    }

    [Test]
    public void SpacingGridAndMotionTempo_MatchSpecification()
    {
        Assert.AreEqual(8f, UIStyleTokens.GridUnit, 0.001f);
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(UIStyleTokens.SpaceXS));
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(UIStyleTokens.SpaceSM));
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(UIStyleTokens.SpaceMD));
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(UIStyleTokens.SpaceLG));
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(UIStyleTokens.SpaceXL));
        Assert.AreEqual(24f, UIStyleTokens.SnapToGrid(22f), 0.001f);

        Assert.AreEqual(1f, UIStyleTokens.BorderThin, 0.001f);
        Assert.AreEqual(2f, UIStyleTokens.BorderThick, 0.001f);

        Assert.AreEqual(0.18f, UIStyleTokens.MotionPanelDuration, 0.001f);
        Assert.AreEqual(0.08f, UIStyleTokens.MotionButtonHoverDuration, 0.001f);
        Assert.AreEqual(0.05f, UIStyleTokens.MotionListStaggerInterval, 0.001f);
    }

    [Test]
    public void TypographyHierarchy_HasStrictThreeTierOrdering()
    {
        float header = UIStyleTokens.GetFontSize(UITypographyRole.Header);
        float body = UIStyleTokens.GetFontSize(UITypographyRole.Body);
        float caption = UIStyleTokens.GetFontSize(UITypographyRole.Caption);

        Assert.Greater(header, body);
        Assert.Greater(body, caption);
        Assert.AreEqual(FontStyles.Bold, UIStyleTokens.GetFontStyle(UITypographyRole.Header));
        Assert.AreEqual(FontStyles.Normal, UIStyleTokens.GetFontStyle(UITypographyRole.Body));
        Assert.AreEqual(FontStyles.Normal, UIStyleTokens.GetFontStyle(UITypographyRole.Caption));
    }

    [Test]
    public void UIStyledPanelSurface_AppliesPanelAndDividerTokens()
    {
        GameObject panelGo = CreateObject("TestPanel", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(UIStyledPanelSurface));
        Image bg = panelGo.GetComponent<Image>();
        Outline outline = panelGo.GetComponent<Outline>();
        UIStyledPanelSurface surface = panelGo.GetComponent<UIStyledPanelSurface>();

        surface.Configure(UISurfaceRole.Panel, enableBorder: true, accentBorder: false, thickness: 1f);
        Assert.AreEqual(UIStyleTokens.PanelBackground, bg.color);
        Assert.IsTrue(outline.enabled);
        Assert.AreEqual(UIStyleTokens.Border, outline.effectColor);

        surface.Configure(UISurfaceRole.Divider, enableBorder: false);
        Assert.AreEqual(UIStyleTokens.Divider, bg.color);
        Assert.IsFalse(outline.enabled);

        surface.Configure(UISurfaceRole.AccentBar, enableBorder: false);
        Assert.AreEqual(UIStyleTokens.AccentGold, bg.color);
    }

    [Test]
    public void UIStyledButton_AppliesVariantAndDisabledAlpha()
    {
        GameObject btnGo = CreateObject("TestButton", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Button), typeof(UIStyledButton));
        GameObject labelGo = CreateObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(btnGo.transform, false);

        Button button = btnGo.GetComponent<Button>();
        Image bg = btnGo.GetComponent<Image>();
        Outline outline = btnGo.GetComponent<Outline>();
        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        UIStyledButton styledBtn = btnGo.GetComponent<UIStyledButton>();

        styledBtn.SetVariant(UIButtonStyleVariant.Primary);
        Assert.AreEqual(UIStyleTokens.PrimaryButtonBackground, bg.color);
        Assert.AreEqual(UIStyleTokens.AccentGold, outline.effectColor);
        Assert.AreEqual(UIStyleTokens.MotionButtonHoverDuration, button.colors.fadeDuration, 0.001f);

        styledBtn.SetInteractableState(false);
        Assert.IsFalse(button.interactable);
        Assert.AreEqual(UIStyleTokens.StateDisabled, bg.color);
        Assert.AreEqual(UIStyleTokens.StateDisabled, label.color);
        Assert.AreEqual(0.40f, bg.color.a, 0.005f);
    }

    [Test]
    public void UIStyledText_AppliesThreeTierRoleAndSemanticColor()
    {
        GameObject textGo = CreateObject("TestText", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UIStyledText));
        TextMeshProUGUI tmp = textGo.GetComponent<TextMeshProUGUI>();
        UIStyledText styledText = textGo.GetComponent<UIStyledText>();

        styledText.Configure(UITypographyRole.Header, UISemanticColorRole.AccentGold);
        Assert.AreEqual(UIStyleTokens.HeaderFontSize, tmp.fontSize, 0.001f);
        Assert.AreEqual(FontStyles.Bold, tmp.fontStyle);
        Assert.AreEqual(UIStyleTokens.AccentGold, tmp.color);

        styledText.Configure(UITypographyRole.Caption, UISemanticColorRole.Positive);
        Assert.AreEqual(UIStyleTokens.CaptionFontSize, tmp.fontSize, 0.001f);
        Assert.AreEqual(UIStyleTokens.StatePositive, tmp.color);
    }

    [Test]
    public void CommonBottomSlotPrefabs_MatchLayoutAndStyleGuideContract()
    {
        Assert.AreEqual("CommonBottomActionButton", UIConstants.PREFAB_COMMON_BOTTOM_ACTION_BUTTON);
        Assert.AreEqual("CommonPromptFooterBox", UIConstants.PREFAB_COMMON_PROMPT_FOOTER_BOX);

        GameObject buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupUIStyleBasePrefabs.BottomActionButtonPrefabPath);
        Assert.IsNotNull(buttonPrefab, "CommonBottomActionButton.prefab이 존재해야 합니다.");
        Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(buttonPrefab));

        RectTransform buttonRect = buttonPrefab.GetComponent<RectTransform>();
        Assert.IsNotNull(buttonRect);
        Assert.AreEqual(new Vector2(1f, 0f), buttonRect.anchorMin);
        Assert.AreEqual(new Vector2(1f, 0f), buttonRect.anchorMax);
        Assert.AreEqual(new Vector2(1f, 0f), buttonRect.pivot);
        Assert.AreEqual(new Vector2(-36f, 28f), buttonRect.anchoredPosition);
        Assert.AreEqual(new Vector2(220f, 64f), buttonRect.sizeDelta);
        Assert.IsNotNull(buttonPrefab.GetComponent<Button>());
        Assert.IsNotNull(buttonPrefab.GetComponent<UIStyledButton>());

        GameObject footerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupUIStyleBasePrefabs.PromptFooterBoxPrefabPath);
        Assert.IsNotNull(footerPrefab, "CommonPromptFooterBox.prefab이 존재해야 합니다.");
        Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(footerPrefab));

        RectTransform footerRect = footerPrefab.GetComponent<RectTransform>();
        Assert.IsNotNull(footerRect);
        Assert.AreEqual(new Vector2(0.5f, 0f), footerRect.anchorMin);
        Assert.AreEqual(new Vector2(0.5f, 0f), footerRect.anchorMax);
        Assert.AreEqual(new Vector2(0.5f, 0f), footerRect.pivot);
        Assert.AreEqual(new Vector2(0f, 28f), footerRect.anchoredPosition);
        Assert.AreEqual(new Vector2(560f, 64f), footerRect.sizeDelta);
        Assert.IsNotNull(footerPrefab.GetComponent<UIStyledPanelSurface>());

        Image footerBg = footerPrefab.GetComponent<Image>();
        Assert.IsNotNull(footerBg);
        Assert.IsFalse(footerBg.raycastTarget, "CommonPromptFooterBox 배경 Image는 raycastTarget=false여야 합니다.");

        TextMeshProUGUI footerLabel = footerPrefab.GetComponentInChildren<TextMeshProUGUI>(true);
        Assert.IsNotNull(footerLabel);
        Assert.IsFalse(footerLabel.raycastTarget, "CommonPromptFooterBox 라벨은 raycastTarget=false여야 합니다.");

        GameObject upgradeDeckPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/UpgradeCardDeckCanvas.prefab");
        Assert.IsNotNull(upgradeDeckPrefab);
        Transform upgradeFooter = upgradeDeckPrefab.transform.Find("PromptFooterBox");
        Assert.IsNotNull(upgradeFooter);
        Image upgradeFooterImg = upgradeFooter.GetComponent<Image>();
        Assert.IsNotNull(upgradeFooterImg);
        Assert.IsFalse(upgradeFooterImg.raycastTarget, "UpgradeCardDeckCanvas의 PromptFooterBox도 raycastTarget=false여야 합니다.");
    }

    private GameObject CreateObject(string name, params System.Type[] components)
    {
        GameObject go = new GameObject(name, components);
        _createdObjects.Add(go);
        return go;
    }

    private static void AssertColorHex(Color actual, string expectedHex, float expectedAlpha)
    {
        Assert.IsTrue(ColorUtility.TryParseHtmlString(expectedHex, out Color expected), $"Hex 파싱 실패: {expectedHex}");
        Assert.AreEqual(expected.r, actual.r, 0.005f, $"R mismatch for {expectedHex}");
        Assert.AreEqual(expected.g, actual.g, 0.005f, $"G mismatch for {expectedHex}");
        Assert.AreEqual(expected.b, actual.b, 0.005f, $"B mismatch for {expectedHex}");
        Assert.AreEqual(expectedAlpha, actual.a, 0.005f, $"A mismatch for {expectedHex}");
    }
}
