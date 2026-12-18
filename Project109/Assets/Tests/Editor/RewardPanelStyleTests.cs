using System.Collections.Generic;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// [137] 보상 화면 UI 다크 슬레이트 &amp; 골드 스타일 리뉴얼 정합성 검증 EditMode 테스트입니다.
/// </summary>
public class RewardPanelStyleTests
{
    private const string RewardListPrefabPath = "Assets/Prefab/UI/Reward/RewardListCanvas.prefab";
    private const string RewardItemPrefabPath = "Assets/Prefab/UI/Reward/RewardItem.prefab";

    private readonly List<GameObject> _created = new List<GameObject>();

    [TearDown]
    public void TearDown()
    {
        for (int i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i] != null)
            {
                Object.DestroyImmediate(_created[i]);
            }
        }
        _created.Clear();
    }

    [Test]
    public void RewardListPrefab_MatchesDarkSlateAndGoldSpecification()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RewardListPrefabPath);
        Assert.IsNotNull(prefab, "RewardListCanvas.prefab을 찾을 수 없습니다.");

        RewardListUIHandler handler = prefab.GetComponent<RewardListUIHandler>();
        Assert.IsNotNull(handler);
        Assert.IsTrue(handler.PlayStandardOpenMotion);
        Assert.IsNotNull(handler.MotionCanvasGroup);
        Assert.IsNotNull(handler.MotionTargetRect);
        Assert.AreEqual("WindowFrame", handler.MotionTargetRect.name, "열림/닫힘 스케일 모션은 전체 딤이 아닌 WindowFrame을 대상으로 해야 합니다.");
        Assert.IsNotNull(handler.rewardItemPrefab);
        Assert.IsNotNull(handler.rewardItemSpawnTransform);

        // DimOverlay
        Transform dimTf = prefab.transform.Find("DimOverlay");
        Assert.IsNotNull(dimTf);
        UIStyledPanelSurface dimSurface = dimTf.GetComponent<UIStyledPanelSurface>();
        Assert.IsNotNull(dimSurface);
        Assert.AreEqual(UISurfaceRole.DimOverlay, dimSurface.SurfaceRole);
        Assert.IsNull(dimTf.GetComponent<Outline>(), "DimOverlay에는 외곽선(Outline)이 없어야 합니다.");

        // WindowFrame
        Transform frameTf = prefab.transform.Find("WindowFrame");
        Assert.IsNotNull(frameTf);
        UIStyledPanelSurface frameSurface = frameTf.GetComponent<UIStyledPanelSurface>();
        Assert.IsNotNull(frameSurface);
        Assert.AreEqual(UISurfaceRole.Panel, frameSurface.SurfaceRole);
        Assert.AreEqual(UIStyleTokens.PanelBackground, frameTf.GetComponent<Image>().color);
        Outline frameOutline = frameTf.GetComponent<Outline>();
        Assert.IsNotNull(frameOutline);
        Assert.AreEqual(UIStyleTokens.Border, frameOutline.effectColor);

        VerticalLayoutGroup frameVlg = frameTf.GetComponent<VerticalLayoutGroup>();
        Assert.IsNotNull(frameVlg);
        Assert.AreEqual(24, frameVlg.padding.left);
        Assert.AreEqual(24, frameVlg.padding.right);
        Assert.AreEqual(24, frameVlg.padding.top);
        Assert.AreEqual(24, frameVlg.padding.bottom);

        // Header & AccentBar & Divider
        Transform headerTf = frameTf.Find("Header");
        Assert.IsNotNull(headerTf);
        Transform accentTf = headerTf.Find("AccentBar");
        Assert.IsNotNull(accentTf);
        Assert.AreEqual(UISurfaceRole.AccentBar, accentTf.GetComponent<UIStyledPanelSurface>().SurfaceRole);
        Assert.AreEqual(UIStyleTokens.AccentGold, accentTf.GetComponent<Image>().color);

        Transform titleTf = headerTf.Find("TitleText");
        Assert.IsNotNull(titleTf);
        Assert.AreEqual(UITypographyRole.Header, titleTf.GetComponent<UIStyledText>().TypographyRole);
        Assert.AreEqual("보상", titleTf.GetComponent<TMP_Text>().text);

        Transform divTf = frameTf.Find("HeaderDivider");
        Assert.IsNotNull(divTf);
        Assert.AreEqual(UISurfaceRole.Divider, divTf.GetComponent<UIStyledPanelSurface>().SurfaceRole);
        Assert.AreEqual(1f, divTf.GetComponent<LayoutElement>().preferredHeight, 0.01f);

        // CloseUI Button (ShopNPCUI / CardDeckCanvas 공용 규격)
        Transform closeTf = prefab.transform.Find("CloseUI Button");
        Assert.IsNotNull(closeTf);
        RectTransform closeRect = closeTf as RectTransform;
        Assert.AreEqual(new Vector2(1f, 0f), closeRect.anchorMin);
        Assert.AreEqual(new Vector2(1f, 0f), closeRect.anchorMax);
        Assert.AreEqual(new Vector2(-36f, 28f), closeRect.anchoredPosition);
        Assert.AreEqual(new Vector2(220f, 64f), closeRect.sizeDelta);
        Assert.AreEqual(UIButtonStyleVariant.Secondary, closeTf.GetComponent<UIStyledButton>().Variant);
        Assert.AreEqual("보상 나가기", closeTf.GetComponentInChildren<TMP_Text>(true).text);
        Assert.AreEqual(0, closeTf.GetComponent<Button>().onClick.GetPersistentEventCount());

        // 구형 스프라이트 잔존 금지
        Image[] images = prefab.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
        {
            if (images[i].sprite != null)
            {
                Assert.AreNotEqual("ExploreMapTexture_0", images[i].sprite.name);
            }
        }
    }

    [Test]
    public void RewardItemPrefab_MatchesSlotStructureAndTokens()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RewardItemPrefabPath);
        Assert.IsNotNull(prefab, "RewardItem.prefab을 찾을 수 없습니다.");

        Assert.IsNotNull(prefab.GetComponent<CanvasGroup>());
        Assert.IsNotNull(prefab.GetComponent<ItemRewardUIHandler>());

        UIStyledPanelSurface surface = prefab.GetComponent<UIStyledPanelSurface>();
        Assert.IsNotNull(surface);
        Assert.AreEqual(UISurfaceRole.ElevatedCard, surface.SurfaceRole);
        Assert.AreEqual(UIStyleTokens.SurfaceElevated, prefab.GetComponent<Image>().color);
        Assert.AreEqual(UIStyleTokens.Border, prefab.GetComponent<Outline>().effectColor);
        Assert.AreEqual(80f, prefab.GetComponent<LayoutElement>().preferredHeight, 0.01f);

        Image[] images = prefab.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
        {
            if (images[i].sprite != null)
            {
                Assert.AreNotEqual("ExploreMapTexture_0", images[i].sprite.name);
            }
        }
    }

    [Test]
    public void RewardListUIHandler_DynamicHeight_AdaptsToItemCountAndEnablesScroll()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RewardListPrefabPath);
        GameObject instance = Object.Instantiate(prefab);
        _created.Add(instance);

        RewardListUIHandler handler = instance.GetComponent<RewardListUIHandler>();
        RectTransform frameRect = GetPrivateField<RectTransform>(handler, "windowFrameRect");
        ScrollRect scrollRect = GetPrivateField<ScrollRect>(handler, "rewardScrollRect");
        TextMeshProUGUI countText = GetPrivateField<TextMeshProUGUI>(handler, "countText");
        TextMeshProUGUI emptyHint = GetPrivateField<TextMeshProUGUI>(handler, "emptyHintText");

        handler.UpdateHeaderAndContainerLayout(1);
        float heightFor1 = frameRect.sizeDelta.y;
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(heightFor1));
        Assert.IsFalse(scrollRect.vertical);
        Assert.AreEqual("1개 남음", countText.text);
        Assert.IsFalse(emptyHint.gameObject.activeSelf);

        handler.UpdateHeaderAndContainerLayout(3);
        float heightFor3 = frameRect.sizeDelta.y;
        Assert.Greater(heightFor3, heightFor1);
        Assert.IsFalse(scrollRect.vertical);

        handler.UpdateHeaderAndContainerLayout(8);
        float heightFor8 = frameRect.sizeDelta.y;
        Assert.Greater(heightFor8, heightFor3);
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(heightFor8));
        Assert.IsTrue(scrollRect.vertical, "보상이 많을 때는 스크롤이 활성화되어야 합니다.");

        handler.UpdateHeaderAndContainerLayout(0);
        Assert.IsTrue(emptyHint.gameObject.activeSelf);
        Assert.IsFalse(countText.gameObject.activeSelf);
    }

    [Test]
    public void ItemRewardUIHandler_BindsTypesAndAppliesHoverAndDisabledFeedback()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RewardItemPrefabPath);
        GameObject instance = Object.Instantiate(prefab);
        _created.Add(instance);

        ItemRewardUIHandler item = instance.GetComponent<ItemRewardUIHandler>();
        TextMeshProUGUI titleText = GetPrivateField<TextMeshProUGUI>(item, "itemText");
        TextMeshProUGUI subtitleText = GetPrivateField<TextMeshProUGUI>(item, "subtitleText");
        TextMeshProUGUI indicatorText = GetPrivateField<TextMeshProUGUI>(item, "indicatorText");
        Image bg = GetPrivateField<Image>(item, "backgroundImage");
        Outline outline = GetPrivateField<Outline>(item, "borderOutline");
        CanvasGroup cg = item.GetComponent<CanvasGroup>();

        // Gold (즉시 획득)
        item.BindPendingEntry(new PendingRewardEntry { entryId = "g1", rewardType = RewardType.Gold, amount = 50 }, null);
        Assert.AreEqual("50 골드", titleText.text);
        Assert.AreEqual("즉시 획득", subtitleText.text);
        Assert.AreEqual("획득", indicatorText.text);
        Assert.AreEqual(UIStyleTokens.StatePositive, indicatorText.color);

        // CardChoice (선택형)
        item.BindPendingEntry(new PendingRewardEntry { entryId = "c1", rewardType = RewardType.CardChoice, amount = 4 }, null);
        Assert.AreEqual("새로운 기억 보상", titleText.text);
        Assert.AreEqual("4장 중 1장 선택", subtitleText.text);
        Assert.AreEqual(">", indicatorText.text);

        // Hover / Exit (격리 단위 테스트이므로 씬에 TooltipManager가 없는 로그 1건을 명시적으로 기대)
        PointerEventData pointer = new PointerEventData(EventSystem.current);
        LogAssert.Expect(LogType.Error, "[TooltipManager] TooltipManager가 씬에 존재하지 않습니다! UIManager.prefab 구성을 확인하세요.");
        item.OnPointerEnter(pointer);
        Assert.AreEqual(UIStyleTokens.SurfaceHover, bg.color);
        Assert.AreEqual(UIStyleTokens.AccentGold, outline.effectColor);
        Assert.AreEqual(UIStyleTokens.AccentGold, indicatorText.color);

        item.OnPointerExit(pointer);
        Assert.AreEqual(UIStyleTokens.SurfaceElevated, bg.color);
        Assert.AreEqual(UIStyleTokens.Border, outline.effectColor);

        // Disabled / Re-enabled
        item.SetInteractable(false);
        Assert.IsFalse(item.IsInteractable);
        Assert.AreEqual(UIStyleTokens.StateDisabled, bg.color);
        Assert.AreEqual(UIStyleTokens.DisabledAlpha, cg.alpha, 0.005f);

        item.SetInteractable(true);
        Assert.IsTrue(item.IsInteractable);
        Assert.AreEqual(1f, cg.alpha, 0.005f);
        Assert.AreEqual(UIStyleTokens.SurfaceElevated, bg.color);
    }

    private static T GetPrivateField<T>(object target, string fieldName) where T : class
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"필드를 찾을 수 없습니다: {target.GetType().Name}.{fieldName}");
        return field.GetValue(target) as T;
    }
}
