using System.Collections.Generic;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class TimelineMvcAndUiCleanupTests
{
    private readonly List<Object> _createdObjects = new List<Object>();
    private Dictionary<string, CardData> _backupCardDb;
    private Dictionary<string, RelicData> _backupRelicDb;

    [SetUp]
    public void SetUp()
    {
        _createdObjects.Clear();
        _backupCardDb = new Dictionary<string, CardData>(ModLoader.Instance.CardDatabase);
        _backupRelicDb = new Dictionary<string, RelicData>(ModLoader.Instance.RelicDatabase);
        CompendiumCatalogService.InvalidateCache();
    }

    [TearDown]
    public void TearDown()
    {
        CompendiumCatalogService.InvalidateCache();
        BattleUnitPortraitProvider.ReleaseProceduralEmblems();

        ModLoader.Instance.CardDatabase.Clear();
        foreach (var kv in _backupCardDb)
        {
            ModLoader.Instance.CardDatabase[kv.Key] = kv.Value;
        }

        ModLoader.Instance.RelicDatabase.Clear();
        foreach (var kv in _backupRelicDb)
        {
            ModLoader.Instance.RelicDatabase[kv.Key] = kv.Value;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private Character CreateDummyCharacter(string name, CharacterFaction faction)
    {
        GameObject go = Track(new GameObject(name));
        Character c = go.AddComponent<Character>();
        c.faction = faction;
        c.isDead = false;
        return c;
    }

    [Test]
    public void TimelinePreviewBuilder_UsesStructuredCardValues_WithoutDescriptionStringParsing()
    {
        Character player = CreateDummyCharacter("Player", CharacterFaction.Player);
        Character enemy = CreateDummyCharacter("Enemy", CharacterFaction.Enemy);
        var builder = new TimelinePreviewBuilder();

        // 1. 설명 문자열에만 "99초" 및 "[effect.stun]"이 있고 구조화된 baseValues가 없으면 파싱하지 않아야 함
        CardData proseOnlyData = new CardData
        {
            cardName = "ProseOnlyCard",
            targetType = "Self",
            stamina = 20,
            description = "99초 동안 [effect.stun] 효과를 부여합니다.",
            baseValues = new Dictionary<string, float>
            {
                { "bonusRegen", 15f }
            }
        };
        Card proseOnlyCard = new Card(proseOnlyData, null, null, 1);

        TimelinePreviewRequest selfReq = builder.BuildPreviewRequest(proseOnlyCard, player, null, null);
        Assert.IsTrue(selfReq.hasPreview);
        Assert.AreSame(player, selfReq.targetCharacter);
        Assert.AreEqual(15f, selfReq.targetRegenFlatDelta, 0.001f);
        Assert.AreEqual(TimelinePreviewBuilder.DefaultRegenDurationSeconds, selfReq.targetRegenDuration, 0.001f);
        Assert.IsFalse(selfReq.targetGrantsStun, "설명 문자열의 [effect.stun]만으로 기절 판정을 해서는 안 됩니다.");

        // 2. 구조화된 duration 및 stunDuration 수치 키가 있으면 정확히 반영해야 함
        CardData structuredSelfData = new CardData
        {
            cardName = "StructuredRegenCard",
            targetType = "Self",
            stamina = 10,
            baseValues = new Dictionary<string, float>
            {
                { "bonusRegen", 25f },
                { "duration", 6f }
            }
        };
        Card structuredSelfCard = new Card(structuredSelfData, null, null, 2);

        TimelinePreviewRequest structuredSelfReq = builder.BuildPreviewRequest(structuredSelfCard, player, null, null);
        Assert.AreEqual(6f, structuredSelfReq.targetRegenDuration, 0.001f);
        Assert.AreEqual(25f, structuredSelfReq.targetRegenFlatDelta, 0.001f);

        CardData structuredStunData = new CardData
        {
            cardName = "StructuredStunCard",
            targetType = "SingleEnemy",
            stamina = 30,
            baseValues = new Dictionary<string, float>
            {
                { "stunDuration", 3.5f },
                { "staminaLoss", 20f }
            }
        };
        Card structuredStunCard = new Card(structuredStunData, null, null, 3);

        TimelinePreviewRequest enemyReq = builder.BuildPreviewRequest(structuredStunCard, player, enemy, null);
        Assert.AreSame(enemy, enemyReq.targetCharacter);
        Assert.IsTrue(enemyReq.targetGrantsStun);
        Assert.AreEqual(3.5f, enemyReq.targetStunDuration, 0.001f);
        Assert.AreEqual(-20f, enemyReq.targetStaminaDelta, 0.001f);
    }

    [Test]
    public void BattleUnitPortraitProvider_CreatesAndReleasesProceduralEmblems_Cleanly()
    {
        Sprite playerEmblem = BattleUnitPortraitProvider.GetOrCreateFallbackEmblem(isPlayerTeam: true);
        Sprite enemyEmblem = BattleUnitPortraitProvider.GetOrCreateFallbackEmblem(isPlayerTeam: false);

        Assert.IsNotNull(playerEmblem);
        Assert.IsNotNull(playerEmblem.texture);
        Assert.IsNotNull(enemyEmblem);
        Assert.IsNotNull(enemyEmblem.texture);

        Texture2D playerTex = playerEmblem.texture;
        Texture2D enemyTex = enemyEmblem.texture;

        // 동일 호출은 캐시 재사용
        Assert.AreSame(playerEmblem, BattleUnitPortraitProvider.GetOrCreateFallbackEmblem(isPlayerTeam: true));

        // 명시적 해제 시 Sprite와 Texture2D 모두 파괴됨
        BattleUnitPortraitProvider.ReleaseProceduralEmblems();
        Assert.IsTrue(playerEmblem == null);
        Assert.IsTrue(playerTex == null);
        Assert.IsTrue(enemyEmblem == null);
        Assert.IsTrue(enemyTex == null);

        // 해제 후 재요청 시 정상 재생성
        Sprite recreated = BattleUnitPortraitProvider.GetOrCreateFallbackEmblem(isPlayerTeam: true);
        Assert.IsNotNull(recreated);
        Assert.IsNotNull(recreated.texture);
    }

    [Test]
    public void CompendiumCatalogService_ExcludesTestOnlyAndDisposesCache()
    {
        ModLoader.Instance.CardDatabase.Clear();
        ModLoader.Instance.RelicDatabase.Clear();

        ModLoader.Instance.CardDatabase["std"] = new CardData
        {
            cardName = "std",
            displayName = "일반",
            rarity = CardRarity.Common,
            obtainSource = ItemObtainSource.Standard
        };
        ModLoader.Instance.CardDatabase["test"] = new CardData
        {
            cardName = "test",
            displayName = "테스트",
            rarity = CardRarity.Common,
            obtainSource = ItemObtainSource.TestOnly
        };

        ModLoader.Instance.RelicDatabase["r_std"] = new RelicData
        {
            relicName = "r_std",
            displayName = "일반유물",
            rarity = RelicRarity.Common,
            obtainSource = ItemObtainSource.Standard
        };
        ModLoader.Instance.RelicDatabase["r_test"] = new RelicData
        {
            relicName = "r_test",
            displayName = "테스트유물",
            rarity = RelicRarity.Common,
            obtainSource = ItemObtainSource.TestOnly
        };

        IReadOnlyList<Card> cards = CompendiumCatalogService.GetCards();
        IReadOnlyList<RelicData> relics = CompendiumCatalogService.GetRelics();

        Assert.AreEqual(1, cards.Count);
        Assert.AreEqual("std", cards[0].cardData.cardName);
        Assert.AreEqual(1, relics.Count);
        Assert.AreEqual("r_std", relics[0].relicName);

        CompendiumCatalogService.DisposeCachedCards();
        Assert.AreEqual(0, CompendiumCatalogService.CachedCards.Count);
    }

    [Test]
    public void CardUpgradePanel_OnClose_InvokesExpectedCompletionOrCancelCallback()
    {
        GameObject go = Track(new GameObject("TestCardUpgradePanel"));
        CardUpgradePanel panel = go.AddComponent<CardUpgradePanel>();

        int completedCount = 0;
        int canceledCount = 0;

        panel.ConfigureCallbacks(() => completedCount++, () => canceledCount++);
        panel.Close();
        Assert.AreEqual(0, completedCount);
        Assert.AreEqual(1, canceledCount);

        go.SetActive(true);
        panel.ConfigureCallbacks(() => completedCount++, () => canceledCount++);
        panel.NotifyUpgradeCompleted();
        panel.Close();
        Assert.AreEqual(1, completedCount);
        Assert.AreEqual(1, canceledCount);
    }

    [Test]
    public void ShopPanel_WithoutBoundShop_FailsFastWithoutMutatingPlayer()
    {
        GameObject go = Track(new GameObject("TestShopPanel"));
        ShopPanel panel = go.AddComponent<ShopPanel>();

        MethodInfo purchaseCard = typeof(ShopPanel).GetMethod("PurchaseCard", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo purchaseRelic = typeof(ShopPanel).GetMethod("PurchaseRelic", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(purchaseCard);
        Assert.IsNotNull(purchaseRelic);

        LogAssert.Expect(LogType.Error, "[ShopPanel] 상점 정보가 연결되지 않았습니다. (PurchaseCard)");
        purchaseCard.Invoke(panel, new object[] { new CardData { cardName = "Dummy" }, 0 });

        LogAssert.Expect(LogType.Error, "[ShopPanel] 상점 정보가 연결되지 않았습니다. (PurchaseRelic)");
        purchaseRelic.Invoke(panel, new object[] { new RelicData { relicName = "DummyRelic" }, 0 });
    }

    [Test]
    public void BattleTimelinePanel_SubscribePointerHoverEvents_AllowsLazyInputInitialization()
    {
        EditorTestResetUtility.ResetTransientSingletons();
        PlayerInputController existing = Object.FindFirstObjectByType<PlayerInputController>();
        if (existing != null)
        {
            Object.DestroyImmediate(existing.gameObject);
        }
        Assert.IsFalse(PlayerInputController.HasInstance);

        GameObject timelinePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelinePanel.prefab");
        Assert.IsNotNull(timelinePrefab, "BattleTimelinePanel.prefab을 찾을 수 없습니다.");

        GameObject panelGo = Track(Object.Instantiate(timelinePrefab));
        BattleTimelinePanel panel = panelGo.GetComponent<BattleTimelinePanel>();
        Assert.IsNotNull(panel);

        try
        {
            MethodInfo awakeMethod = typeof(BattleTimelinePanel).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo onEnableMethod = typeof(BattleTimelinePanel).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo onDisableMethod = typeof(BattleTimelinePanel).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo subscribedField = typeof(BattleTimelinePanel).GetField("_isPointerHoverSubscribed", BindingFlags.Instance | BindingFlags.NonPublic);

            awakeMethod.Invoke(panel, null);
            onEnableMethod.Invoke(panel, null);

            Assert.IsTrue(PlayerInputController.HasInstance, "BattleTimelinePanel.OnEnable()은 !HasInstance로 조기 반환하지 않고 PlayerInputController 지연 초기화를 허용해야 합니다.");
            Assert.IsTrue((bool)subscribedField.GetValue(panel), "월드 포인터 호버 이벤트가 정상 구독되어야 합니다.");

            onDisableMethod.Invoke(panel, null);
            Assert.IsFalse((bool)subscribedField.GetValue(panel), "OnDisable()에서 월드 포인터 호버 이벤트가 구독 해제되어야 합니다.");
        }
        finally
        {
            if (PlayerInputController.HasInstance)
            {
                Object.DestroyImmediate(PlayerInputController.instance.gameObject);
            }
            EditorTestResetUtility.ResetTransientSingletons();
        }
    }
}
