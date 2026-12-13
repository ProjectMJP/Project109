using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [122-2] Dialogue UI 비주얼 및 구조 전면 리뉴얼 검증 EditMode 테스트입니다.
/// 패턴 A 레이아웃, 좌/우 2슬롯 화자 초상화 포커싱·3인 교체, 내부 좌측 고정 이름표,
/// 선택지 딤드·대기 인디케이터 숨김·시맨틱 태그 컬러를 검증합니다.
/// </summary>
[TestFixture]
public class DialogueUIRenewalTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

    [TearDown]
    public void TearDown()
    {
        SetStaticField<PlayerInputController>("_instance", null);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        SetStaticAutoProperty<DialogueManager>("Instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<AssetCacheManager>("instance", null);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    [Test]
    public void DialogueUIPrefab_HasNoNestedCanvasAndUsesDarkSlateGoldStyle()
    {
        GameObject dialoguePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupDialogueUIPrefab.DialoguePrefabPath);
        GameObject choicePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupDialogueUIPrefab.ChoiceButtonPrefabPath);
        Assert.IsNotNull(dialoguePrefab, "DialogueUI.prefab을 찾을 수 없습니다.");
        Assert.IsNotNull(choicePrefab, "EventChoiceButton.prefab을 찾을 수 없습니다.");

        // 1. 중첩 Canvas / CanvasScaler 금지 확인
        Assert.IsNull(dialoguePrefab.GetComponentInChildren<Canvas>(true), "DialogueUI 프리팹에는 중첩 Canvas가 없어야 합니다.");
        Assert.IsNull(dialoguePrefab.GetComponentInChildren<CanvasScaler>(true), "DialogueUI 프리팹에는 CanvasScaler가 없어야 합니다.");

        DialogueUI ui = dialoguePrefab.GetComponent<DialogueUI>();
        Assert.IsNotNull(ui);
        Assert.IsTrue(ui.blockWorldInput, "DialogueUI는 월드 입력을 차단해야 합니다.");
        Assert.IsNotNull(ui.description);
        Assert.IsNotNull(ui.eventButtonSpawnPoint);
        Assert.IsNotNull(ui.eventButtonPrefab);
        Assert.IsNotNull(ui.SpeakerNameText);
        Assert.IsNotNull(ui.SpeakerAccentBar);
        Assert.IsNotNull(ui.HeaderDivider);
        Assert.IsNotNull(ui.ChoiceDimOverlay);
        Assert.IsNotNull(ui.ChoiceContainerRoot);
        Assert.IsNotNull(ui.AdvanceIndicatorButton);
        Assert.IsNotNull(ui.LeftPortraitSlot);
        Assert.IsNotNull(ui.RightPortraitSlot);

        // 2. 타이포그래피 & 좌측 상단 이름표 고정 정렬 확인
        Assert.AreEqual(TextAlignmentOptions.MidlineLeft, ui.SpeakerNameText.alignment);
        Assert.AreEqual(UIStyleTokens.HeaderFontSize, ui.SpeakerNameText.fontSize, 0.01f);
        Assert.AreEqual(FontStyles.Bold, ui.SpeakerNameText.fontStyle);
        Assert.AreEqual(UIStyleTokens.BodyFontSize, ui.description.fontSize, 0.01f);

        // 3. 선택지 프리팹 스타일 컴포넌트 검증
        UIStyledButton styledBtn = choicePrefab.GetComponent<UIStyledButton>();
        DialogueChoiceButtonUI choiceView = choicePrefab.GetComponent<DialogueChoiceButtonUI>();
        Assert.IsNotNull(styledBtn, "EventChoiceButton.prefab에 UIStyledButton이 부착되어 있어야 합니다.");
        Assert.IsNotNull(choiceView, "EventChoiceButton.prefab에 DialogueChoiceButtonUI가 부착되어 있어야 합니다.");
        Assert.IsNotNull(choiceView.TitleText);
        Assert.IsNotNull(choiceView.TagText);
        Assert.AreEqual(UIStyleTokens.BodyFontSize, choiceView.TitleText.fontSize, 0.01f);
        Assert.AreEqual(UIStyleTokens.CaptionFontSize, choiceView.TagText.fontSize, 0.01f);
    }

    [Test]
    public void SpeakerAndPortraits_PlayerLeftOpponentRight_FocusesSpeakerDimsListenerAndSwapsThirdSpeaker()
    {
        DialogueManager dm = CreateTestDialogueRuntime(out DialogueUI ui);

        DialogueData multiSpeakerDialogue = new DialogueData
        {
            dialogueID = "Test_MultiSpeaker",
            startNodeID = "NODE_NPC_A",
            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    nodeID = "NODE_NPC_A",
                    speakerName = "인도자",
                    lines = new List<string> { "어서 오게, 여행자여." },
                    choices = new List<ChoiceData>()
                },
                new DialogueNode
                {
                    nodeID = "NODE_PLAYER",
                    speakerName = "플레이어",
                    lines = new List<string> { "이곳은 어디인가요?" },
                    choices = new List<ChoiceData>()
                },
                new DialogueNode
                {
                    nodeID = "NODE_NPC_B",
                    speakerName = "고행자",
                    lines = new List<string> { "내 차례군. 시험을 시작하지." },
                    choices = new List<ChoiceData>()
                }
            }
        };

        dm.StartDialogue(multiSpeakerDialogue);
        ui = GetPrivateField<DialogueUI>(dm, "dialogueUI");
        Assert.IsNotNull(ui);

        // 1. 첫 번째 화자(인도자 → 우측 슬롯 활성, 좌측 미노출, 이름표 좌측 고정)
        Assert.AreEqual("인도자", ui.SpeakerNameText.text);
        Assert.AreEqual(TextAlignmentOptions.MidlineLeft, ui.SpeakerNameText.alignment);
        Assert.IsFalse(ui.LeftPortraitSlot.IsShown, "플레이어가 아직 말하지 않았으므로 좌측 슬롯은 숨김 상태여야 합니다.");
        Assert.IsTrue(ui.RightPortraitSlot.IsShown);
        Assert.IsTrue(ui.RightPortraitSlot.IsFocused);
        Assert.AreEqual("인도자", ui.RightPortraitSlot.CurrentSpeakerKey);
        Color npcAccent = ui.SpeakerAccentBar.color;

        // 2. 두 번째 화자(플레이어 → 좌측 슬롯 활성, 우측 슬롯 50% 명도로 감쇠)
        dm.GoToNode("NODE_PLAYER");
        Assert.AreEqual("플레이어", ui.SpeakerNameText.text);
        Assert.AreEqual(TextAlignmentOptions.MidlineLeft, ui.SpeakerNameText.alignment);
        Assert.IsTrue(ui.LeftPortraitSlot.IsShown);
        Assert.IsTrue(ui.LeftPortraitSlot.IsFocused);
        Assert.AreEqual("플레이어", ui.LeftPortraitSlot.CurrentSpeakerKey);
        Assert.IsTrue(ui.RightPortraitSlot.IsShown);
        Assert.IsFalse(ui.RightPortraitSlot.IsFocused, "플레이어 발화 중 상대 초상화는 청자(비활성) 상태여야 합니다.");
        Assert.AreNotEqual(npcAccent, ui.SpeakerAccentBar.color, "플레이어와 상대 화자는 세로 바 포인트 컬러로 구분되어야 합니다.");

        // 3. 세 번째 화자(고행자 → 슬롯 증설 없이 우측 슬롯을 교체, 플레이어는 좌측 50% 감쇠)
        dm.GoToNode("NODE_NPC_B");
        Assert.AreEqual("고행자", ui.SpeakerNameText.text);
        Assert.AreEqual(TextAlignmentOptions.MidlineLeft, ui.SpeakerNameText.alignment);
        Assert.IsTrue(ui.RightPortraitSlot.IsShown);
        Assert.IsTrue(ui.RightPortraitSlot.IsFocused);
        Assert.AreEqual("고행자", ui.RightPortraitSlot.CurrentSpeakerKey, "2인 초과 대화 시 우측 슬롯이 신규 상대 화자로 교체되어야 합니다.");
        Assert.IsTrue(ui.LeftPortraitSlot.IsShown);
        Assert.IsFalse(ui.LeftPortraitSlot.IsFocused);
    }

    [Test]
    public void ChoiceMode_DimsBackgroundAndHidesAdvanceIndicator_AndAppliesSemanticTags()
    {
        DialogueManager dm = CreateTestDialogueRuntime(out DialogueUI _);

        DialogueData choiceDialogue = new DialogueData
        {
            dialogueID = "Test_ChoiceMode",
            startNodeID = "START",
            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    nodeID = "START",
                    speakerName = "고대의 축복 제단",
                    lines = new List<string> { "축복을 선택하십시오." },
                    choices = new List<ChoiceData>
                    {
                        new ChoiceData { description = "생명의 축복", nextNodeID = "", luaScript = "" },
                        new ChoiceData { description = "지나간다", nextNodeID = "", luaScript = "" }
                    }
                }
            }
        };

        dm.StartDialogue(choiceDialogue);
        DialogueUI ui = GetPrivateField<DialogueUI>(dm, "dialogueUI");
        Assert.IsNotNull(ui);

        // 대사 출력 중: 선택지 컨테이너·딤드 비활성, 다음(▼) 인디케이터 활성
        Assert.IsFalse(ui.IsChoiceMode);
        Assert.IsFalse(ui.ChoiceContainerRoot.activeSelf);
        Assert.IsFalse(ui.ChoiceDimOverlay.enabled);
        Assert.IsTrue(ui.AdvanceIndicatorButton.gameObject.activeSelf);

        // 스킵 후 다음 진행 → 선택지 모드 전환
        ui.AdvanceIndicatorButton.onClick.Invoke();
        ui.AdvanceIndicatorButton.onClick.Invoke();

        Assert.IsTrue(dm.IsWaitingForChoice);
        Assert.IsTrue(ui.IsChoiceMode);
        Assert.IsTrue(ui.ChoiceContainerRoot.activeSelf, "선택지 대기 중에는 중앙 선택지 컨테이너가 활성화되어야 합니다.");
        Assert.IsTrue(ui.ChoiceDimOverlay.enabled, "선택지 대기 중에는 배경/대화창 딤드 오버레이가 활성화되어야 합니다.");
        Assert.AreEqual(UIStyleTokens.DimFocusOverlay.a, ui.ChoiceDimOverlay.color.a, 0.01f);
        Assert.IsFalse(ui.AdvanceIndicatorButton.gameObject.activeSelf, "선택지 대기 중에는 '다음(▼)' 인디케이터를 숨겨야 합니다.");

        // 직접 잠김/시맨틱 태그 버튼 생성 검증
        Button lockedBtn = ui.CreateChoiceButton("잠긴 선택지", "강화 가능한 카드가 없습니다.", isSelectable: false, staggerIndex: 2);
        Assert.IsNotNull(lockedBtn);
        Assert.IsFalse(lockedBtn.interactable);
        DialogueChoiceButtonUI lockedView = lockedBtn.GetComponent<DialogueChoiceButtonUI>();
        Assert.IsNotNull(lockedView);
        Assert.IsTrue(lockedView.TagText.gameObject.activeSelf);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_DISABLED, lockedView.TagText.text);
        Assert.AreEqual(UIStyleTokens.DisabledAlpha, lockedBtn.GetComponent<Image>().color.a, 0.01f);
    }

    [Test]
    public void FormatSemanticTagText_NormalizesLegacyRedAndSemanticKeywords()
    {
        string legacyMixed = DialogueChoiceButtonUI.FormatSemanticTagText("<color=red>50 소모</color>, 관통 분쇄를 획득합니다.", isSelectable: true);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_NEGATIVE, legacyMixed);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_POSITIVE, legacyMixed);

        string positiveOnly = DialogueChoiceButtonUI.FormatSemanticTagText("체력을 25 회복합니다.", isSelectable: true);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_POSITIVE, positiveOnly);

        string negativeOnly = DialogueChoiceButtonUI.FormatSemanticTagText("전투를 진행합니다.", isSelectable: true);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_NEGATIVE, negativeOnly);

        string locked = DialogueChoiceButtonUI.FormatSemanticTagText("<color=red>50 소모</color>", isSelectable: false);
        StringAssert.Contains(UIStyleTokens.HEX_STATE_DISABLED, locked);
        StringAssert.DoesNotContain("<color=red>", locked);
    }

    private DialogueManager CreateTestDialogueRuntime(out DialogueUI dialogueUI)
    {
        dialogueUI = null;

        GameObject inputGo = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController inputCtrl = inputGo.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", inputCtrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);

        GameObject cacheGo = Track(new GameObject("TestAssetCacheManager"));
        AssetCacheManager cache = cacheGo.AddComponent<AssetCacheManager>();
        SetStaticAutoProperty<AssetCacheManager>("instance", cache);

        GameObject dialoguePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SetupDialogueUIPrefab.DialoguePrefabPath);
        GameObject uiManagerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/UIManager.prefab");
        Assert.IsNotNull(dialoguePrefab);
        Assert.IsNotNull(uiManagerPrefab);

        SetPrivateField(cache, "uiDict", new Dictionary<string, GameObject>
        {
            { UIConstants.PANEL_DIALOGUE, dialoguePrefab }
        });

        GameObject uiManagerGo = Track(UnityEngine.Object.Instantiate(uiManagerPrefab));
        UIManager uiManager = uiManagerGo.GetComponent<UIManager>();
        DialogueManager dm = uiManagerGo.GetComponent<DialogueManager>();
        Assert.IsNotNull(uiManager);
        Assert.IsNotNull(dm);
        InvokePrivateMethod(uiManager, "Awake");
        InvokePrivateMethod(dm, "Awake");
        return dm;
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        Type type = target.GetType();
        FieldInfo field = null;
        while (type != null && field == null)
        {
            field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            type = type.BaseType;
        }
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{typeof(T).Name}.{fieldName} 정적 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(backingField, $"{typeof(T).Name}.{propertyName} 정적 자동 프로퍼티 백킹 필드를 찾을 수 없습니다.");
        backingField.SetValue(null, value);
    }
}
