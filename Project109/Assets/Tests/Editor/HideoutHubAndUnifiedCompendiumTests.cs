using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// 카드 [102]([P1-05]) 은신처 6거점·NPC 매핑 정합화, 기록 보관소 카드+유물 통합 도감(WeaponClass 필터·TestOnly 제외) 및
/// 소모품(포션) Phase 2 보류 회귀 검증 단위 테스트입니다.
/// </summary>
public class HideoutHubAndUnifiedCompendiumTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Card> _createdCards = new List<Card>();

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < _createdCards.Count; i++)
        {
            _createdCards[i]?.Dispose();
        }
        _createdCards.Clear();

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

    private Card CreateTestCard(string id, CardRarity rarity, ItemObtainSource source, params WeaponClass[] classes)
    {
        var data = new CardData
        {
            cardName = id,
            displayName = id,
            rarity = rarity,
            stamina = 30,
            cardType = "Attack",
            obtainSource = source,
            weaponClasses = classes != null ? new List<WeaponClass>(classes) : new List<WeaponClass>()
        };
        var card = new Card(data, null, null, -(_createdCards.Count + 1));
        _createdCards.Add(card);
        return card;
    }

    private static RelicData CreateTestRelic(string id, RelicRarity rarity, ItemObtainSource source, params WeaponClass[] classes)
    {
        return new RelicData
        {
            relicName = id,
            displayName = id,
            rarity = rarity,
            obtainSource = source,
            description = $"{id} 설명",
            weaponClasses = classes != null ? new List<WeaponClass>(classes) : new List<WeaponClass>()
        };
    }

    [Test]
    public void HideoutMap_ContainsAllSixRequiredHubs_WithSeparateGuideAndDungeonGate()
    {
        MapDataSO hideoutMap = AssetDatabase.LoadAssetAtPath<MapDataSO>("Assets/SO/Maps/Map_Hideout.asset");
        Assert.IsNotNull(hideoutMap, "Map_Hideout.asset을 찾을 수 없습니다.");

        var placements = new Dictionary<string, Vector2Int>();
        foreach (CellData cell in hideoutMap.cells)
        {
            if (cell != null && !string.IsNullOrEmpty(cell.objectID) && cell.objectID != "Empty")
            {
                placements[cell.objectID] = cell.position;
            }
        }

        string[] requiredHubs =
        {
            "DungeonEnteranceObject",
            "Hideout_WeaponShowcase",
            "Hideout_Compendium",
            "Hideout_MemoryAltar",
            "Hideout_GuideNpc",
            "Hideout_AsceticNpc"
        };

        var settings = AddressableAssetSettingsDefaultObject.Settings;
        Assert.IsNotNull(settings);

        foreach (string hubId in requiredHubs)
        {
            Assert.IsTrue(placements.ContainsKey(hubId), $"Map_Hideout.asset에 필수 은신처 거점 '{hubId}'가 배치되어야 합니다.");

            string prefabPath = $"Assets/Prefab/Map/Object/{hubId}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, $"은신처 거점 프리팹을 찾을 수 없습니다: {prefabPath}");

            string guid = AssetDatabase.AssetPathToGUID(prefabPath);
            var entry = settings.FindAssetEntry(guid);
            Assert.IsNotNull(entry, $"은신처 거점 프리팹 '{hubId}'가 Addressables에 등록되어야 합니다.");
            Assert.AreEqual(hubId, entry.address);
        }

        // 인도자 NPC와 던전 출격 문은 독립 거점으로 서로 다른 셀에 분리 배치되어야 함
        Assert.AreNotEqual(placements["DungeonEnteranceObject"], placements["Hideout_GuideNpc"]);

        // 각 시설/NPC 프리팹 컴포넌트 타입 정합성 검증
        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/DungeonEnteranceObject.prefab").GetComponent<HideoutDungeonGate>());
        Assert.AreEqual(HideoutFacilityType.WeaponShowcase, AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/Hideout_WeaponShowcase.prefab").GetComponent<HideoutFacilityObject>().FacilityType);
        Assert.AreEqual(HideoutFacilityType.CompendiumArchive, AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/Hideout_Compendium.prefab").GetComponent<HideoutFacilityObject>().FacilityType);
        Assert.AreEqual(HideoutFacilityType.MemoryAltar, AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/Hideout_MemoryAltar.prefab").GetComponent<HideoutFacilityObject>().FacilityType);
        Assert.AreEqual(HideoutFacilityType.GuideNpc, AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/Hideout_GuideNpc.prefab").GetComponent<HideoutFacilityObject>().FacilityType);
        Assert.AreEqual(HideoutFacilityType.AsceticNpc, AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Map/Object/Hideout_AsceticNpc.prefab").GetComponent<HideoutFacilityObject>().FacilityType);
    }

    [Test]
    public void CompendiumArchivePanel_UnifiedCardAndRelicFiltering_ExcludesTestOnlyFiltersWeaponClassWithoutTimeFreeze()
    {
        const string prefabPath = "Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.IsNotNull(prefab, $"CompendiumArchivePanel.prefab이 존재해야 합니다: {prefabPath}");
        Assert.IsNull(prefab.GetComponentInChildren<Canvas>(true), "중첩 Canvas 금지");
        Assert.IsNull(prefab.GetComponentInChildren<UnityEngine.UI.CanvasScaler>(true), "중첩 CanvasScaler 금지");

        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var entry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(prefabPath));
        Assert.IsNotNull(entry, "CompendiumArchivePanel.prefab은 Addressables UI_Prefabs 그룹에 등록되어야 합니다.");
        Assert.AreEqual(UIConstants.PANEL_COMPENDIUM_ARCHIVE, entry.address);

        GameObject panelGo = Track(UnityEngine.Object.Instantiate(prefab));
        CompendiumArchivePanel panel = panelGo.GetComponent<CompendiumArchivePanel>();
        Assert.IsNotNull(panel);

        var cards = new List<Card>
        {
            CreateTestCard("sword_card", CardRarity.Common, ItemObtainSource.Standard, WeaponClass.Sword),
            CreateTestCard("dagger_card", CardRarity.Rare, ItemObtainSource.Standard, WeaponClass.Dagger),
            CreateTestCard("common_card", CardRarity.Common, ItemObtainSource.Standard, WeaponClass.Common),
            CreateTestCard("test_card", CardRarity.Common, ItemObtainSource.TestOnly, WeaponClass.Sword)
        };

        var relics = new List<RelicData>
        {
            CreateTestRelic("sword_relic", RelicRarity.Common, ItemObtainSource.Standard, WeaponClass.Sword),
            CreateTestRelic("common_relic", RelicRarity.Rare, ItemObtainSource.Standard, WeaponClass.Common),
            CreateTestRelic("test_relic", RelicRarity.Common, ItemObtainSource.TestOnly, WeaponClass.Sword)
        };

        Time.timeScale = 1f;
        panel.OpenArchive(cards, relics, CompendiumArchivePanel.CompendiumTab.Cards);

        // 은신처 통합 도감은 PauseMenuPanel과 달리 Time.timeScale을 정지시키지 않아야 함
        Assert.AreEqual(1f, Time.timeScale, 0.0001f);
        Assert.AreEqual(CompendiumArchivePanel.CompendiumTab.Cards, panel.ActiveTab);
        Assert.AreEqual(3, panel.CurrentDisplayedCards.Count, "TestOnly 카드는 통합 도감에서 제외되어야 합니다.");
        Assert.AreEqual(2, panel.CurrentDisplayedRelics.Count, "TestOnly 유물은 통합 도감에서 제외되어야 합니다.");

        // WeaponClass.Sword 필터 적용 시 카드와 유물 양쪽 모두 Sword 항목만 필터링
        panel.SetClassFilter(CompendiumClassFilter.Sword);
        Assert.AreEqual(1, panel.CurrentDisplayedCards.Count);
        Assert.AreEqual("sword_card", panel.CurrentDisplayedCards[0].cardData.cardName);
        Assert.AreEqual(1, panel.CurrentDisplayedRelics.Count);
        Assert.AreEqual("sword_relic", panel.CurrentDisplayedRelics[0].relicName);

        // 유물 탭 전환 + Common 필터 적용
        panel.SwitchTab(CompendiumArchivePanel.CompendiumTab.Relics);
        Assert.AreEqual(CompendiumArchivePanel.CompendiumTab.Relics, panel.ActiveTab);
        panel.SetClassFilter(CompendiumClassFilter.Common);
        Assert.AreEqual(1, panel.CurrentDisplayedRelics.Count);
        Assert.AreEqual("common_relic", panel.CurrentDisplayedRelics[0].relicName);
        Assert.AreEqual(1, panel.CurrentDisplayedCards.Count);
        Assert.AreEqual("common_card", panel.CurrentDisplayedCards[0].cardData.cardName);
    }

    [Test]
    public void CompendiumArchivePanel_CardGridPrefabBindingsAndLazyPoolInit_RegressionGuard()
    {
        const string panelPrefabPath = "Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab";
        GameObject panelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(panelPrefabPath);
        Assert.IsNotNull(panelPrefab, $"CompendiumArchivePanel.prefab이 존재해야 합니다: {panelPrefabPath}");

        CompendiumArchivePanel panel = panelPrefab.GetComponent<CompendiumArchivePanel>();
        Assert.IsNotNull(panel);

        SerializedObject so = new SerializedObject(panel);
        Assert.IsNotNull(so.FindProperty("cardScrollRoot").objectReferenceValue, "cardScrollRoot 직렬화 참조가 누락되었습니다.");
        Assert.IsNotNull(so.FindProperty("cardContentTransform").objectReferenceValue, "cardContentTransform 직렬화 참조가 누락되었습니다.");
        Assert.IsNotNull(so.FindProperty("relicScrollRoot").objectReferenceValue, "relicScrollRoot 직렬화 참조가 누락되었습니다.");
        Assert.IsNotNull(so.FindProperty("relicContentTransform").objectReferenceValue, "relicContentTransform 직렬화 참조가 누락되었습니다.");

        // 카드 도감에서 재사용하는 ActionCard 프리팹 및 CardUI 컴포넌트 존재 검증
        GameObject actionCardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/ActionCard.prefab");
        Assert.IsNotNull(actionCardPrefab, "ActionCard.prefab이 존재해야 합니다.");
        Assert.IsNotNull(actionCardPrefab.GetComponent<CardUI>(), "ActionCard.prefab에 CardUI 컴포넌트가 필요합니다.");

        // 행위 검증: 프리팹 인스턴스에서 카드/유물 탭 전환·필터·닫기가 예외 없이 동작해야 함
        // (실제 PlayMode 지연 ObjectPoolManager 초기화 및 childCount > 0 스모크는 PlayModeIntegrationSmokeTests에서 검증)
        GameObject instanceGo = Track(UnityEngine.Object.Instantiate(panelPrefab));
        CompendiumArchivePanel instance = instanceGo.GetComponent<CompendiumArchivePanel>();
        Assert.IsNotNull(instance);
        var sampleCards = new List<Card> { CreateTestCard("smoke_card_guard", CardRarity.Common, ItemObtainSource.Standard, WeaponClass.Sword) };
        var sampleRelics = new List<RelicData> { CreateTestRelic("smoke_relic_guard", RelicRarity.Common, ItemObtainSource.Standard, WeaponClass.Sword) };
        Assert.DoesNotThrow(() =>
        {
            instance.OpenArchive(sampleCards, sampleRelics, CompendiumArchivePanel.CompendiumTab.Cards);
            instance.SwitchTab(CompendiumArchivePanel.CompendiumTab.Relics);
            instance.SetClassFilter(CompendiumClassFilter.Sword);
            instance.OnClose();
        });
    }

    [Test]
    public void HideoutNpcDialogues_DeserializeStrictlyWithoutErrors()
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        string dialogueDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Dialogues");
        string[] expectedDialogues =
        {
            "Hideout_Witch_MemoryAltar_Dialogue",
            "Hideout_Guide_Dialogue",
            "Hideout_Ascetic_Dialogue"
        };

        foreach (string id in expectedDialogues)
        {
            string filePath = Path.Combine(dialogueDir, id + ".yaml");
            Assert.IsTrue(File.Exists(filePath), $"은신처 다이얼로그 YAML이 존재해야 합니다: {filePath}");
            DialogueData data = deserializer.Deserialize<DialogueData>(File.ReadAllText(filePath, System.Text.Encoding.UTF8));
            Assert.IsNotNull(data);
            Assert.AreEqual(id, data.dialogueID);
            Assert.Greater(data.nodes.Count, 0);
        }
    }

    [Test]
    public void BattleVictoryRewards_Phase2Hold_NeverEmitsPotionReward()
    {
        GameObject runGo = Track(new GameObject("TestRunManager_PotionHold"));
        RunManager runManager = runGo.AddComponent<RunManager>();

        EncountType[] combatTypes = { EncountType.Battle, EncountType.Elite, EncountType.Boss };
        foreach (EncountType type in combatTypes)
        {
            runManager.currentExploreNode = new ExploreNode(2, 0)
            {
                encounterData = new EncounterData { encountType = type }
            };
            runManager.PopulateBattleVictoryRewards(25);
            List<PendingRewardEntry> entries = runManager.ExportPendingRewardsForSave();
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.AreNotEqual(RewardType.Potion, entries[i].rewardType,
                    $"Phase 2 보류 대상인 Potion 보상이 {type} 전투 보상에 포함되어서는 안 됩니다.");
            }
        }
    }

    [Test]
    public void StarterKitShowcasePanel_OnClose_ClosesOpenedDeckPanelDisposesPreviewCardsAndCallsBaseOnClose()
    {
        const string prefabPath = "Assets/Prefab/UI/StarterKitShowcasePanel.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.IsNotNull(prefab, $"StarterKitShowcasePanel.prefab을 찾을 수 없습니다: {prefabPath}");

        GameObject showcaseGo = Track(UnityEngine.Object.Instantiate(prefab));
        StarterKitShowcasePanel showcase = showcaseGo.GetComponent<StarterKitShowcasePanel>();
        Assert.IsNotNull(showcase);
        Assert.IsFalse(showcase.DestroyOnClose, "StarterKitShowcasePanel은 캐시 재사용 패널(DestroyOnClose == false)이어야 합니다.");

        MethodInfo awakeMethod = typeof(StarterKitShowcasePanel).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(awakeMethod);
        awakeMethod.Invoke(showcase, null);

        // 1. 미리보기 임시 카드 및 열려 있는 CardDeckViewPanel, 상태 문구, 모션 비정상 중간 상태 세팅
        Card previewCard = CreateTestCard("starter_preview_card", CardRarity.Common, ItemObtainSource.Standard, WeaponClass.Sword);
        FieldInfo previewCardsField = typeof(StarterKitShowcasePanel).GetField("_previewCards", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(previewCardsField);
        List<Card> previewCards = (List<Card>)previewCardsField.GetValue(showcase);
        previewCards.Add(previewCard);

        GameObject deckPanelGo = Track(new GameObject("OpenedStartCardsDeckPanel", typeof(RectTransform)));
        CardDeckViewPanel openedDeckPanel = deckPanelGo.AddComponent<CardDeckViewPanel>();
        FieldInfo openedDeckField = typeof(StarterKitShowcasePanel).GetField("_openedDeckPanel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(openedDeckField);
        openedDeckField.SetValue(showcase, openedDeckPanel);
        Assert.IsTrue(deckPanelGo.activeSelf);

        FieldInfo statusTextField = typeof(StarterKitShowcasePanel).GetField("statusMessageText", BindingFlags.Instance | BindingFlags.NonPublic);
        TextMeshProUGUI statusText = statusTextField != null ? (TextMeshProUGUI)statusTextField.GetValue(showcase) : null;
        if (statusText != null)
        {
            statusText.text = "이전 상태 메시지";
        }

        if (showcase.PlayStandardOpenMotion)
        {
            if (showcase.MotionCanvasGroup != null) showcase.MotionCanvasGroup.alpha = 0.25f;
            if (showcase.MotionTargetRect != null) showcase.MotionTargetRect.localScale = new Vector3(0.5f, 0.5f, 1f);
        }

        // 2. OnClose() 호출 시 열려 있던 덱 패널 닫기 + 참조 정리 + 미리보기 카드 Dispose + base.OnClose() 모션 원복 검증
        showcase.OnClose();

        Assert.IsNull(openedDeckField.GetValue(showcase), "OnClose() 후 _openedDeckPanel 참조가 null로 정리되어야 합니다.");
        Assert.IsFalse(deckPanelGo.activeSelf, "열려 있던 시작 카드 보기용 CardDeckViewPanel이 OnClose() 시 함께 닫혀야 합니다.");
        Assert.AreEqual(0, previewCards.Count, "OnClose() 시 _previewCards 목록이 비워져야 합니다.");
        Assert.IsTrue(previewCard.IsDisposed, "OnClose() 시 임시 미리보기 Card 인스턴스가 Dispose()되어야 합니다.");

        if (statusText != null)
        {
            Assert.AreEqual(string.Empty, statusText.text, "OnClose() 시 상태 메시지가 초기화되어야 합니다.");
        }

        if (showcase.PlayStandardOpenMotion)
        {
            if (showcase.MotionCanvasGroup != null)
            {
                Assert.AreEqual(1f, showcase.MotionCanvasGroup.alpha, 0.001f, "base.OnClose() 호출로 MotionCanvasGroup.alpha가 1로 원복되어야 합니다.");
            }
            if (showcase.MotionTargetRect != null)
            {
                Assert.AreEqual(Vector3.one, showcase.MotionTargetRect.localScale, "base.OnClose() 호출로 MotionTargetRect.localScale이 Vector3.one으로 원복되어야 합니다.");
            }
        }
    }
}
