using System.Collections.Generic;
using System.IO;
using GameItem.Types;
using NUnit.Framework;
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
        Time.timeScale = 1f;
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

        // 회귀 방지: RebuildCardGrid가 !ObjectPoolManager.HasInstance로 조기 반환하면
        // 은신처 최초 진입 시 ObjectPoolManager 지연 생성이 차단되어 카드가 표시되지 않음
        string panelScriptPath = Path.Combine(Application.dataPath, "Scripts", "UI", "Panels", "Hideout", "CompendiumArchivePanel.cs");
        string source = File.ReadAllText(panelScriptPath, System.Text.Encoding.UTF8);
        int rebuildStart = source.IndexOf("private void RebuildCardGrid()", System.StringComparison.Ordinal);
        int rebuildEnd = source.IndexOf("private void RebuildRelicGrid()", System.StringComparison.Ordinal);
        Assert.Greater(rebuildStart, 0, "RebuildCardGrid 메서드를 찾을 수 없습니다.");
        Assert.Greater(rebuildEnd, rebuildStart, "RebuildRelicGrid 메서드를 찾을 수 없습니다.");

        string rebuildBody = source.Substring(rebuildStart, rebuildEnd - rebuildStart);
        Assert.IsFalse(rebuildBody.Contains("ObjectPoolManager.HasInstance"),
            "RebuildCardGrid()에서 ObjectPoolManager.HasInstance를 검사하면 지연 초기화가 차단되어 은신처 카드 도감이 비어 보입니다.");
        Assert.IsTrue(rebuildBody.Contains("ObjectPoolManager.instance"),
            "RebuildCardGrid()는 ObjectPoolManager.instance를 통해 PlayMode 지연 초기화를 수행해야 합니다.");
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
}
