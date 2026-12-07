using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// [108] 폐기 레거시 Clean Cut 및 정적 프리팹·Fail-Fast 전환 회귀 테스트입니다.
/// </summary>
public class ArchitectureCleanCutTests
{
    private readonly List<Object> _trackedObjects = new List<Object>();

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _trackedObjects.Add(obj);
        }
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _trackedObjects.Count - 1; i >= 0; i--)
        {
            if (_trackedObjects[i] != null)
            {
                Object.DestroyImmediate(_trackedObjects[i]);
            }
        }
        _trackedObjects.Clear();
    }

    [Test]
    public void InteractableObject_GetPrefabAddress_ReturnsTypeSpecificStaticPrefabAddress()
    {
        Assert.AreEqual("EventObject", InteractableObject.GetPrefabAddress(CardTypes.InteractableType.Normal));
        Assert.AreEqual("EventObject_Chest", InteractableObject.GetPrefabAddress(CardTypes.InteractableType.Chest));
        Assert.AreEqual("EventObject_Shop", InteractableObject.GetPrefabAddress(CardTypes.InteractableType.Shop));
        Assert.AreEqual("EventObject_RestoreBonfire", InteractableObject.GetPrefabAddress(CardTypes.InteractableType.RestoreBonfire));
    }

    [Test]
    public void InteractableObject_StaticPrefabs_ExistAndHaveExpectedComponents()
    {
        GameObject normalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/NPC/EventObject.prefab");
        GameObject chestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/NPC/EventObject_Chest.prefab");
        GameObject shopPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/NPC/EventObject_Shop.prefab");
        GameObject bonfirePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/NPC/EventObject_RestoreBonfire.prefab");

        Assert.IsNotNull(normalPrefab, "EventObject.prefab이 존재해야 합니다.");
        Assert.IsNotNull(chestPrefab, "EventObject_Chest.prefab이 존재해야 합니다.");
        Assert.IsNotNull(shopPrefab, "EventObject_Shop.prefab이 존재해야 합니다.");
        Assert.IsNotNull(bonfirePrefab, "EventObject_RestoreBonfire.prefab이 존재해야 합니다.");

        Assert.IsNotNull(normalPrefab.GetComponent<InteractableObject>());
        Assert.IsNotNull(chestPrefab.GetComponent<RewardChest>());
        Assert.IsNotNull(shopPrefab.GetComponent<ShopNPC>());
        Assert.IsNotNull(bonfirePrefab.GetComponent<RestoreBonfire>());
    }

    [Test]
    public void InteractableObject_InitializeSpawned_FailFastWhenComponentMissingOrMismatched()
    {
        GameObject plainGo = Track(new GameObject("PlainEventObject", typeof(InteractableObject)));
        InteractableData dummyData = new InteractableData
        {
            interactableID = "Test_Chest_Mismatch",
            interactableType = CardTypes.InteractableType.Chest,
            modelPrefabPath = string.Empty
        };

        LogAssert.Expect(LogType.Error, "[InteractableObject] 스폰된 프리팹 'PlainEventObject'에 기대 타입(Chest) 컴포넌트가 누락되었습니다! 프리팹 구성을 확인하세요.");
        InteractableObject result = InteractableObject.InitializeSpawned(plainGo, CardTypes.InteractableType.Chest, dummyData);

        Assert.IsNull(result);
        Assert.IsNull(plainGo.GetComponent<RewardChest>(), "런타임 AddComponent<RewardChest>() 땜질이 발생하면 안 됩니다.");
        Assert.IsNotNull(plainGo.GetComponent<InteractableObject>(), "런타임 DestroyImmediate로 기존 컴포넌트를 파괴하면 안 됩니다.");
    }

    [Test]
    public void StageManager_BindTrapToTile_FailFastWhenTrapObjectMissing()
    {
        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        GameObject tileGo = Track(new GameObject("Tile_0_0"));
        Tile tile = tileGo.AddComponent<Tile>();
        tile.SetCoord(0, 0);

        FieldInfo tileMapField = typeof(GameMap).GetField("tileMap", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(tileMapField);
        tileMapField.SetValue(gameMap, new List<List<Tile>> { new List<Tile> { tile } });
        typeof(GameMap).GetField("mapColumn", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(gameMap, 1);
        typeof(GameMap).GetField("mapRow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(gameMap, 1);

        StageManager stageManager = new StageManager();
        stageManager.currentGameMap = gameMap;

        GameObject traplessGo = Track(new GameObject("Trap_MissingComponent"));
        MethodInfo bindMethod = typeof(StageManager).GetMethod("BindTrapToTile", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(bindMethod);

        LogAssert.Expect(LogType.Error, "[StageManager] 함정 프리팹 'Trap_MissingComponent'에 TrapObject 컴포넌트가 누락되었습니다! 프리팹 구성을 확인하세요.");
        bindMethod.Invoke(stageManager, new object[] { traplessGo, new Vector2Int(0, 0) });

        Assert.IsNull(traplessGo.GetComponent<TrapObject>(), "런타임 AddComponent<TrapObject>() 땜질이 발생하면 안 됩니다.");
        Assert.IsNull(tile.occupyingTrap);
    }
}
