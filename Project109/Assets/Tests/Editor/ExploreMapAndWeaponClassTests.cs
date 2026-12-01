using System;
using System.Collections.Generic;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 카드 [100]([P1-01]) 탐험 맵 1층 고정 전투·대장간(Forge) 배치·진엔딩 열쇠 안개 관통 마커 및
/// WeaponClass 단일 기준 보상 풀·클리어 기록 정합성 단위 테스트입니다.
/// </summary>
public class ExploreMapAndWeaponClassTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private const int TestSaveSlot = 97;

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticSingleton<GameItemRewardManager>("instance", null);
        SetStaticSingleton<GameSceneManager>("instance", null);
    }

    private static void SetStaticSingleton<T>(string propertyName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value);
            return;
        }

        FieldInfo field = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            ?? typeof(T).GetField(propertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    [Test]
    public void ExploreMapManager_GenerateMap_GuaranteesFloor1NormalBattleAndPlacesForgeInBothSections()
    {
        ExploreMapManager manager = new ExploreMapManager();

        for (int trial = 0; trial < 10; trial++)
        {
            manager.GenerateMap(15, 1, LocationType.Temple, enableTruthKeysOverride: false);

            Assert.IsNotNull(manager.MapData);
            Assert.AreEqual(15, manager.MapData.floors.Count);

            // 0층: 축복 제단
            Assert.AreEqual(1, manager.MapData.floors[0].nodes.Count);
            Assert.AreEqual(EncountType.None, manager.MapData.floors[0].nodes[0].encounterData.encountType);

            // 1층: 모든 노드가 고정 일반 전투(Battle) 보장
            Assert.GreaterOrEqual(manager.MapData.floors[1].nodes.Count, 3);
            foreach (ExploreNode floor1Node in manager.MapData.floors[1].nodes)
            {
                Assert.AreEqual(EncountType.Battle, floor1Node.encounterData.encountType,
                    $"1층 노드(index={floor1Node.index})가 일반 전투가 아닌 {floor1Node.encounterData.encountType}으로 덮어쓰였습니다.");
            }

            // 7층·13층: 망각의 샘(Restore), 14층: 보스
            Assert.AreEqual(EncountType.Restore, manager.MapData.floors[7].nodes[0].encounterData.encountType);
            foreach (ExploreNode floor13Node in manager.MapData.floors[13].nodes)
            {
                Assert.AreEqual(EncountType.Restore, floor13Node.encounterData.encountType);
            }
            Assert.AreEqual(EncountType.Boss, manager.MapData.floors[14].nodes[0].encounterData.encountType);

            // 반구간(2~6층, 8~12층) 각각에 Forge(대장간) 노드가 1개 이상 배치되어야 함
            int section0ForgeCount = 0;
            for (int f = 2; f <= 6; f++)
            {
                foreach (ExploreNode node in manager.MapData.floors[f].nodes)
                {
                    if (node.encounterData.encountType == EncountType.Forge)
                    {
                        section0ForgeCount++;
                        Assert.AreEqual("Forge_Altar_Data", node.encounterData.interactableDataId);
                    }
                }
            }

            int section1ForgeCount = 0;
            for (int f = 8; f <= 12; f++)
            {
                foreach (ExploreNode node in manager.MapData.floors[f].nodes)
                {
                    if (node.encounterData.encountType == EncountType.Forge)
                    {
                        section1ForgeCount++;
                        Assert.AreEqual("Forge_Altar_Data", node.encounterData.interactableDataId);
                    }
                }
            }

            Assert.AreEqual(1, section0ForgeCount, "전반 구간(2~6층)에 대장간(Forge) 노드가 정확히 1개 배치되어야 합니다.");
            Assert.AreEqual(1, section1ForgeCount, "후반 구간(8~12층)에 대장간(Forge) 노드가 정확히 1개 배치되어야 합니다.");
        }
    }

    [Test]
    public void ExploreMapManager_TruthKeyNodes_PersistInJsonAndShowGlobalMarkerThroughFog()
    {
        ExploreMapManager manager = new ExploreMapManager();
        manager.GenerateMap(15, 1, LocationType.Temple, enableTruthKeysOverride: true);

        ExploreNode emeraldNode = null;
        ExploreNode sapphireNode = null;

        for (int f = 0; f < manager.MapData.floors.Count; f++)
        {
            foreach (ExploreNode node in manager.MapData.floors[f].nodes)
            {
                if (node.truthKeyType == TruthKeyType.Emerald) emeraldNode = node;
                if (node.truthKeyType == TruthKeyType.Sapphire) sapphireNode = node;
            }
        }

        Assert.IsNotNull(emeraldNode, "진엔딩 열쇠 활성화 시 에메랄드 열쇠(강화 엘리트) 노드가 지정되어야 합니다.");
        Assert.AreEqual(EncountType.Elite, emeraldNode.encounterData.encountType);
        Assert.IsTrue(emeraldNode.bypassFogOfWar);
        Assert.IsTrue(emeraldNode.ShouldShowGlobalMarker);

        Assert.IsNotNull(sapphireNode, "진엔딩 열쇠 활성화 시 사파이어 열쇠(보물 상자) 노드가 지정되어야 합니다.");
        Assert.AreEqual(EncountType.SecretBox, sapphireNode.encounterData.encountType);
        Assert.IsTrue(sapphireNode.bypassFogOfWar);
        Assert.IsTrue(sapphireNode.ShouldShowGlobalMarker);

        // JSON 직렬화 왕복 보존 검증
        string json = JsonUtility.ToJson(manager.MapData);
        ExploreMapData restored = JsonUtility.FromJson<ExploreMapData>(json);
        ExploreNode restoredEmerald = restored.floors[emeraldNode.floor].nodes[emeraldNode.index];
        Assert.AreEqual(TruthKeyType.Emerald, restoredEmerald.truthKeyType);
        Assert.IsTrue(restoredEmerald.bypassFogOfWar);

        // 안개(isRevealed == false) 상태에서도 ExploreNodeUI가 전역 열쇠 마커를 노출하는지 검증
        GameObject nodePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/ExploreMap/IncountNode.prefab");
        Assert.IsNotNull(nodePrefab, "IncountNode.prefab을 찾을 수 없습니다.");

        GameObject uiGo = Track(UnityEngine.Object.Instantiate(nodePrefab));
        ExploreNodeUI nodeUI = uiGo.GetComponent<ExploreNodeUI>();
        Assert.IsNotNull(nodeUI);

        restoredEmerald.isRevealed = false;
        nodeUI.InitExploreNodeUI(restoredEmerald);
        Assert.IsTrue(nodeUI.ExploreNodeUICoverObject.activeSelf, "미공개 열쇠 노드는 안개 커버가 유지되어야 합니다.");
        Assert.IsTrue(nodeUI.IsGlobalKeyMarkerVisible, "안개 너머 열쇠 노드는 전역 마커가 상시 노출되어야 합니다.");
    }

    [Test]
    public void GameItemRewardManager_WeaponClassIsolation_FiltersCardsAndNeverLeaksOtherClasses()
    {
        GameObject rewardGo = Track(new GameObject("TestRewardManager_WeaponClass"));
        GameItemRewardManager rewardManager = rewardGo.AddComponent<GameItemRewardManager>();

        var cardDb = new Dictionary<string, CardData>
        {
            ["sword_slash"] = new CardData
            {
                cardName = "sword_slash",
                rarity = CardRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<WeaponClass> { WeaponClass.Sword }
            },
            ["dagger_stab"] = new CardData
            {
                cardName = "dagger_stab",
                rarity = CardRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<WeaponClass> { WeaponClass.Dagger }
            },
            ["common_guard"] = new CardData
            {
                cardName = "common_guard",
                rarity = CardRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                weaponClasses = new List<WeaponClass> { WeaponClass.Common }
            }
        };

        var dropTableDb = new Dictionary<string, DropTableData>
        {
            ["Dynamic_Card_Table"] = new DropTableData
            {
                dropTableID = "Dynamic_Card_Table",
                commonWeight = 100,
                allowedWeaponClasses = new List<WeaponClass>()
            },
            ["Bow_Only_Table"] = new DropTableData
            {
                dropTableID = "Bow_Only_Table",
                commonWeight = 100,
                allowedWeaponClasses = new List<WeaponClass> { WeaponClass.Bow }
            }
        };

        rewardManager.InitializeDatabases(cardDb, new Dictionary<string, RelicData>(), dropTableDb);

        // Sword 무기군 추첨 시 Dagger 카드가 절대 등장하지 않아야 함
        for (int i = 0; i < 30; i++)
        {
            CardData picked = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", WeaponClass.Sword);
            Assert.IsNotNull(picked);
            Assert.AreNotEqual("dagger_stab", picked.cardName, "Sword 무기군 보상 풀에 Dagger 카드가 누수되었습니다.");
        }

        // Dagger 무기군 추첨 시 Sword 카드가 절대 등장하지 않아야 함
        for (int i = 0; i < 30; i++)
        {
            CardData picked = rewardManager.GetRandomCardDataByDropTable("Dynamic_Card_Table", WeaponClass.Dagger);
            Assert.IsNotNull(picked);
            Assert.AreNotEqual("sword_slash", picked.cardName, "Dagger 무기군 보상 풀에 Sword 카드가 누수되었습니다.");
        }

        // 해당 무기군(Bow) 전용 테이블에 카드가 없을 때 타 무기군 카드로 누수 폴백하지 않고 null 반환
        CardData bowPicked = rewardManager.GetRandomCardDataByDropTable("Bow_Only_Table", WeaponClass.Bow);
        Assert.IsNull(bowPicked, "매칭 카드가 없는 무기군 풀은 타 무기군 카드로 누수 폴백하지 않아야 합니다.");
    }

    [Test]
    public void Player_ClearedWeaponClasses_PersistsViaSaveSystemAndEvaluatesTruthKeyUnlock()
    {
        GameObject charGo = Track(new GameObject("TestPlayerChar_WeaponClear"));
        Character character = charGo.AddComponent<Character>();
        character.InitializeStat(new CharacterStat { maxHealth = 100, maxStamina = 120, staminaRegenPerSecond = 40, moveRange = 3 });
        Player player = new Player(character);

        Assert.IsFalse(player.MarkWeaponClassCleared(WeaponClass.Common));
        Assert.IsTrue(player.MarkWeaponClassCleared(WeaponClass.Sword));
        Assert.IsTrue(player.MarkWeaponClassCleared(WeaponClass.Dagger));
        Assert.IsTrue(player.HasClearedWeaponClass(WeaponClass.Sword));
        Assert.IsTrue(player.HasClearedWeaponClass(WeaponClass.Dagger));
        Assert.IsFalse(player.HasClearedWeaponClass(WeaponClass.Bow));

        // GameSceneManager에 바인딩해 세이브·로드 왕복 검증
        GameObject gsmGo = Track(new GameObject("TestGameSceneManager_WeaponClear"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        SetStaticSingleton<GameSceneManager>("instance", gsm);
        gsm.player = player;

        SaveSystem.SaveGame(null, TestSaveSlot);
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        CollectionAssert.Contains(loaded.clearedWeaponClasses, "Sword");
        CollectionAssert.Contains(loaded.clearedWeaponClasses, "Dagger");

        Player restoredPlayer = new Player(character);
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);
        Assert.IsTrue(restoredPlayer.HasClearedWeaponClass(WeaponClass.Sword));
        Assert.IsTrue(restoredPlayer.HasClearedWeaponClass(WeaponClass.Dagger));
    }
}
