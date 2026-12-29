using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using GameItem.Types;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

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
        EditorTestResetUtility.ResetTransientSingletons();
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

    [Test]
    public void ObjectPoolManager_GetCardUI_SkipsDestroyedFakeNullEntriesAndCreatesValidInstance()
    {
        GameObject poolGo = Track(new GameObject("TestObjectPoolManager_FakeNull"));
        ObjectPoolManager poolManager = poolGo.AddComponent<ObjectPoolManager>();

        GameObject dummyCardPrefab = Track(new GameObject("DummyCardUIPrefab"));
        dummyCardPrefab.AddComponent<CardUI>();
        SetPrivateField(poolManager, "cardUIPrefab", dummyCardPrefab);
        SetPrivateField(poolManager, "initialPoolSize", 3);
        SetPrivateField(poolManager, "maxPoolSize", 10);

        poolManager.EnsurePoolInitialized();
        Assert.AreEqual(3, poolGo.transform.childCount, "초기 풀 크기(3)만큼 사전 생성되어야 합니다.");

        // 풀 내부 대기 중인 3개 오브젝트를 외부에서 전부 파괴하여 Fake Null 상태로 오염시킴
        for (int i = poolGo.transform.childCount - 1; i >= 0; i--)
        {
            Object.DestroyImmediate(poolGo.transform.GetChild(i).gameObject);
        }
        Assert.AreEqual(0, poolGo.transform.childCount);

        GameObject parentGo = Track(new GameObject("CardParent"));
        GameObject acquired = poolManager.GetCardUI(parentGo.transform);

        Assert.IsNotNull(acquired, "풀 내 모든 엔트리가 Fake Null이어도 건너뛰고 유효한 신규 인스턴스를 반환해야 합니다.");
        Assert.IsTrue(acquired.activeSelf);
        Assert.AreSame(parentGo.transform, acquired.transform.parent);
        Track(acquired);
    }

    [Test]
    public void CardDeckViewPanel_DuplicateRuntimeIdCards_ReturnsAllOnCloseAndDestroysWithoutPoolOnDisable()
    {
        GameObject deckPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/CardDeckCanvas.prefab");
        Assert.IsNotNull(deckPrefab, "CardDeckCanvas.prefab을 찾을 수 없습니다.");
        GameObject panelGo = Track(Object.Instantiate(deckPrefab));
        CardDeckViewPanel panel = panelGo.GetComponentInChildren<CardDeckViewPanel>(true);
        Assert.IsNotNull(panel);
        Assert.IsNotNull(panel.contentTransform);

        List<GameObject> spawned = new List<GameObject>();
        List<GameObject> returnedToPool = new List<GameObject>();

        panel.CardUIFactoryOverrideForTest = parent =>
        {
            GameObject go = new GameObject($"MockCardUI_{spawned.Count}");
            go.transform.SetParent(parent, false);
            go.AddComponent<CardUI>();
            spawned.Add(go);
            Track(go);
            return go;
        };
        panel.CardUIReturnOverrideForTest = obj => returnedToPool.Add(obj);

        // runtimeID가 모두 -1로 동일한 임시 미리보기 카드 3장
        Card c1 = new Card(new CardData { cardName = "dup_1", displayName = "카드1", stamina = 10 }, null, null, -1);
        Card c2 = new Card(new CardData { cardName = "dup_2", displayName = "카드2", stamina = 20 }, null, null, -1);
        Card c3 = new Card(new CardData { cardName = "dup_3", displayName = "카드3", stamina = 30 }, null, null, -1);

        try
        {
            panel.Open("미리보기", new List<Card> { c1, c2, c3 }, CardViewMode.SingleSelect, 1);
            Assert.AreEqual(3, panel.ActiveCardUICount, "동일 runtimeID(-1) 카드 3장의 UI가 모두 누락 없이 추적되어야 합니다.");
            Assert.AreEqual(3, spawned.Count);

            // SingleSelect에서 서로 다른 카드 인스턴스 클릭 시 runtimeID가 같아도 정확히 선택 전환되어야 함
            CardUI ui0 = spawned[0].GetComponent<CardUI>();
            CardUI ui1 = spawned[1].GetComponent<CardUI>();
            ui0.OnCardClick.Invoke();
            Assert.AreEqual(1, panel.selectedCards.Count);
            Assert.AreSame(c1, panel.selectedCards[0]);

            ui1.OnCardClick.Invoke();
            Assert.AreEqual(1, panel.selectedCards.Count);
            Assert.AreSame(c2, panel.selectedCards[0]);

            // 정상 OnClose() 시 대여한 3장 전수 풀 반납
            panel.OnClose();
            Assert.AreEqual(0, panel.ActiveCardUICount);
            Assert.AreEqual(3, returnedToPool.Count, "정상 OnClose()에서는 동일 runtimeID 카드 3장이 모두 풀에 반납되어야 합니다.");

            // 비정상 OnDisable() 시에는 풀 반납 대신 직접 정리(allowPoolReturn: false)
            spawned.Clear();
            returnedToPool.Clear();
            panel.Open("비정상비활성", new List<Card> { c1, c2 }, CardViewMode.ViewOnly);
            Assert.AreEqual(2, panel.ActiveCardUICount);

            GameObject firstObj = spawned[0];
            GameObject secondObj = spawned[1];
            InvokePrivateMethod(panel, "OnDisable");

            Assert.AreEqual(0, panel.ActiveCardUICount);
            Assert.AreEqual(0, returnedToPool.Count, "OnDisable() 경로에서는 풀 반납 콜백이 호출되면 안 됩니다.");
            Assert.IsTrue(firstObj == null && secondObj == null, "OnDisable() 경로에서는 활성 CardUI가 직접 파괴 정리되어야 합니다.");
        }
        finally
        {
            c1.Dispose();
            c2.Dispose();
            c3.Dispose();
        }
    }

    [Test]
    public void CardUpgradePanel_And_CompendiumArchivePanel_SeparateOnClosePoolReturnFromOnDisableAndOnDestroy()
    {
        // 1. CardUpgradePanel: 중복 runtimeID + null GetCardUI 방어 + OnClose vs OnDisable/OnDestroy 분리
        GameObject upgradeGo = Track(new GameObject("TestCardUpgradePanel_Lifecycle"));
        CardUpgradePanel upgradePanel = upgradeGo.AddComponent<CardUpgradePanel>();
        GameObject upgradeContent = Track(new GameObject("UpgradeContent"));
        upgradePanel.contentTransform = upgradeContent.transform;

        List<GameObject> upgradeSpawned = new List<GameObject>();
        List<GameObject> upgradeReturned = new List<GameObject>();
        bool returnNullFromFactory = true;

        upgradePanel.CardUIFactoryOverrideForTest = parent =>
        {
            if (returnNullFromFactory) return null;
            GameObject go = new GameObject($"UpgradeMockCard_{upgradeSpawned.Count}");
            go.transform.SetParent(parent, false);
            go.AddComponent<CardUI>();
            upgradeSpawned.Add(go);
            Track(go);
            return go;
        };
        upgradePanel.CardUIReturnOverrideForTest = obj => upgradeReturned.Add(obj);

        Card dupA = new Card(new CardData { cardName = "upg_dup_a", displayName = "강화A", cardType = "Attack" }, null, null, -1);
        Card dupB = new Card(new CardData { cardName = "upg_dup_b", displayName = "강화B", cardType = "Attack" }, null, null, -1);

        try
        {
            // GetCardUI가 null을 반환해도 NullReferenceException이 발생하지 않아야 함
            Assert.DoesNotThrow(() => InvokePrivateMethod(upgradePanel, "HandleCardAdded", dupA));
            Assert.AreEqual(0, upgradePanel.ActiveCardUICount);

            // 동일 runtimeID(-1) 카드 2장 추가 시 키 충돌 없이 모두 추적 및 OnClose() 전수 풀 반납
            returnNullFromFactory = false;
            InvokePrivateMethod(upgradePanel, "HandleCardAdded", dupA);
            InvokePrivateMethod(upgradePanel, "HandleCardAdded", dupB);
            Assert.AreEqual(2, upgradePanel.ActiveCardUICount);

            upgradePanel.OnClose();
            Assert.AreEqual(0, upgradePanel.ActiveCardUICount);
            Assert.AreEqual(2, upgradeReturned.Count);

            // OnDisable()에서는 풀 반납 없이 직접 파괴
            upgradeSpawned.Clear();
            upgradeReturned.Clear();
            InvokePrivateMethod(upgradePanel, "HandleCardAdded", dupA);
            GameObject disableTarget = upgradeSpawned[0];
            InvokePrivateMethod(upgradePanel, "OnDisable");
            Assert.AreEqual(0, upgradeReturned.Count);
            Assert.IsTrue(disableTarget == null);

            // OnDestroy()에서도 풀 반납 없이 직접 파괴
            upgradeSpawned.Clear();
            InvokePrivateMethod(upgradePanel, "HandleCardAdded", dupB);
            GameObject destroyTarget = upgradeSpawned[0];
            InvokePrivateMethod(upgradePanel, "OnDestroy");
            Assert.AreEqual(0, upgradeReturned.Count);
            Assert.IsTrue(destroyTarget == null);

            // 2. CompendiumArchivePanel: OnClose 풀 반납 vs OnDisable/OnDestroy 직접 파괴 분리
            GameObject archivePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Hideout/CompendiumArchivePanel.prefab");
            Assert.IsNotNull(archivePrefab);
            GameObject archiveGo = Track(Object.Instantiate(archivePrefab));
            CompendiumArchivePanel archivePanel = archiveGo.GetComponent<CompendiumArchivePanel>();
            Assert.IsNotNull(archivePanel);

            List<GameObject> archiveSpawned = new List<GameObject>();
            List<GameObject> archiveReturned = new List<GameObject>();
            archivePanel.CardUIFactoryOverrideForTest = parent =>
            {
                GameObject go = new GameObject($"ArchiveMockCard_{archiveSpawned.Count}");
                go.transform.SetParent(parent, false);
                go.AddComponent<CardUI>();
                archiveSpawned.Add(go);
                Track(go);
                return go;
            };
            archivePanel.CardUIReturnOverrideForTest = obj => archiveReturned.Add(obj);

            var archiveCards = new List<Card> { dupA, dupB };
            archivePanel.OpenArchive(archiveCards, null, CompendiumArchivePanel.CompendiumTab.Cards);
            Assert.AreEqual(2, archivePanel.ActiveCardUICount);

            archivePanel.OnClose();
            Assert.AreEqual(0, archivePanel.ActiveCardUICount);
            Assert.AreEqual(2, archiveReturned.Count, "CompendiumArchivePanel.OnClose()는 대여한 CardUI를 풀에 반납해야 합니다.");

            archiveSpawned.Clear();
            archiveReturned.Clear();
            archivePanel.OpenArchive(archiveCards, null, CompendiumArchivePanel.CompendiumTab.Cards);
            GameObject archiveDisableObj0 = archiveSpawned[0];
            GameObject archiveDisableObj1 = archiveSpawned[1];
            InvokePrivateMethod(archivePanel, "OnDisable");
            Assert.AreEqual(0, archivePanel.ActiveCardUICount);
            Assert.AreEqual(0, archiveReturned.Count, "CompendiumArchivePanel.OnDisable()은 풀 반납을 수행하면 안 됩니다.");
            Assert.IsTrue(archiveDisableObj0 == null && archiveDisableObj1 == null);
        }
        finally
        {
            dupA.Dispose();
            dupB.Dispose();
        }
    }

    [Test]
    public void ShopPanel_OnClose_ClearsBoundShopReference()
    {
        GameObject panelGo = Track(new GameObject("TestShopPanel_Unbind"));
        ShopPanel panel = panelGo.AddComponent<ShopPanel>();
        GameObject npcGo = Track(new GameObject("TestShopNPC_Unbind"));
        ShopNPC shopNpc = npcGo.AddComponent<ShopNPC>();

        panel.BindShop(shopNpc);
        Assert.AreSame(shopNpc, panel.BoundShop);

        panel.OnClose();
        Assert.IsNull(panel.BoundShop, "ShopPanel.OnClose() 시 _boundShop 참조가 null로 해제되어야 합니다.");
    }

    [Test]
    public void CharacterEffectListUI_IconMode_RecursivelySyncsParentLayerOnCreateAndPoolReuse()
    {
        GameObject listPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterEffectListUI.prefab");
        Assert.IsNotNull(listPrefab);
        GameObject listGo = Track(Object.Instantiate(listPrefab));
        CharacterEffectListUI listUI = listGo.GetComponent<CharacterEffectListUI>();
        Assert.IsNotNull(listUI);

        SetPrivateField(listUI, "useDotMode", false);
        InvokePrivateMethod(listUI, "Awake");

        int depthLayer = LayerMask.NameToLayer(ObstacleDepthClearRenderPass.WorldDepthUILayerName);
        int overlayLayer = LayerMask.NameToLayer("WorldUI");
        if (depthLayer < 0) depthLayer = 13;
        if (overlayLayer < 0) overlayLayer = 11;

        WorldUIRenderController.SetLayerRecursively(listGo, depthLayer);

        EffectData data1 = new EffectData { effectName = "layer_eff_1", displayName = "버프1", effectType = EffectType.Buff, maxStack = 5 };
        Effect eff1 = new Effect(data1, null);
        eff1.OnAdded(null, null, 2, 0f);

        listUI.AddEffect(eff1);
        Assert.AreEqual(1, listUI.ActiveEffectCount);

        CharacterEffectItemUI itemUI = listGo.GetComponentInChildren<CharacterEffectItemUI>(false);
        Assert.IsNotNull(itemUI);
        AssertAllChildrenHaveLayer(itemUI.transform, depthLayer);

        // 풀 반납 후 부모 레이어를 WorldUI로 전환하고 재획득 시에도 모든 하위 계층 레이어가 동기화되어야 함
        listUI.RemoveEffect(eff1);
        WorldUIRenderController.SetLayerRecursively(listGo, overlayLayer);

        EffectData data2 = new EffectData { effectName = "layer_eff_2", displayName = "디버프2", effectType = EffectType.Debuff, maxStack = 5 };
        Effect eff2 = new Effect(data2, null);
        eff2.OnAdded(null, null, 1, 0f);

        listUI.AddEffect(eff2);
        CharacterEffectItemUI reusedItem = listGo.GetComponentInChildren<CharacterEffectItemUI>(false);
        Assert.AreSame(itemUI, reusedItem, "풀링된 CharacterEffectItemUI가 재사용되어야 합니다.");
        AssertAllChildrenHaveLayer(reusedItem.transform, overlayLayer);
    }

    [Test]
    public void CharacterStatusBarUI_And_GaugeUI_ResetForPool_ClearsDiffCachesAndRestoresInitialVisuals()
    {
        GameObject statusPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/CharacterStatusBarUI.prefab");
        Assert.IsNotNull(statusPrefab);
        GameObject statusGo = Track(Object.Instantiate(statusPrefab));
        CharacterStatusBarUI statusBar = statusGo.GetComponent<CharacterStatusBarUI>();
        Assert.IsNotNull(statusBar);

        InvokePrivateMethod(statusBar, "Awake");
        bool initialShowValueText = statusBar.ShowValueText;

        GaugeUI healthGauge = GetPrivateField<GaugeUI>(statusBar, "healthGaugeUI");
        GaugeUI staminaGauge = GetPrivateField<GaugeUI>(statusBar, "staminaGaugeUI");
        Color healthColor = GetPrivateField<Color>(statusBar, "healthColor");
        Color shieldColor = GetPrivateField<Color>(statusBar, "shieldColor");
        Color staminaColor = GetPrivateField<Color>(statusBar, "staminaColor");
        Assert.IsNotNull(healthGauge);
        Assert.IsNotNull(staminaGauge);

        Image healthFill = GetPrivateField<Image>(healthGauge, "gaugeImageFilled");
        Image staminaFill = GetPrivateField<Image>(staminaGauge, "gaugeImageFilled");
        Assert.IsNotNull(healthFill);
        Assert.IsNotNull(staminaFill);

        // 실드 보유 + 수치 텍스트 표시 + 피해 미리보기 활성화
        statusBar.SetShowValueText(true);
        statusBar.UpdateHealth(50f, 100f, shield: 20f);
        statusBar.UpdateStamina(40f, 100f);
        statusBar.SetDamagePreview(new DamagePreviewInfo { isValid = true, expectedDamage = 30 });

        Assert.AreEqual(shieldColor, healthFill.color);
        Assert.AreEqual("(20) 50 / 100", healthGauge.CurrentDisplayText);
        Assert.AreEqual("40 / 100", staminaGauge.CurrentDisplayText);
        Assert.IsTrue(statusBar.IsDamagePreviewVisible);
        int formatCountBeforeReset = healthGauge.NumericTextFormatCount;

        // ResetForPool 호출 시 색상·텍스트·차분 캐시·fillAmount·미리보기·showValueText 원복 검증
        statusBar.ResetForPool();

        Assert.IsNull(statusBar.TargetTransform);
        Assert.IsFalse(statusBar.IsDamagePreviewVisible);
        Assert.AreEqual(initialShowValueText, statusBar.ShowValueText);
        Assert.AreEqual(healthColor, healthFill.color, "ResetForPool() 후 체력 게이지 색상이 기본 healthColor로 복원되어야 합니다.");
        Assert.AreEqual(staminaColor, staminaFill.color);
        Assert.AreEqual(0f, healthFill.fillAmount, 0.0001f);
        Assert.AreEqual(0f, staminaFill.fillAmount, 0.0001f);
        Assert.AreEqual(string.Empty, healthGauge.CurrentDisplayText);
        Assert.AreEqual(string.Empty, staminaGauge.CurrentDisplayText);

        // _lastFillAmount 및 _hasCachedNumericText 차분 캐시가 초기화되어 동일 수치 재주입 시에도 즉시 반영되어야 함
        statusBar.SetShowValueText(true);
        statusBar.UpdateHealth(50f, 100f, shield: 20f);
        Assert.AreEqual(formatCountBeforeReset + 1, healthGauge.NumericTextFormatCount, "ResetForPool() 이후 동일 수치 재바인딩 시 숫자 텍스트 캐시가 무시되지 않고 재갱신되어야 합니다.");
        Assert.AreEqual("(20) 50 / 100", healthGauge.CurrentDisplayText);
        Assert.AreEqual(0.5f, healthFill.fillAmount, 0.0001f);
    }

    [Test]
    public void UIObjectCleanupUtility_DestroyOrImmediate_HandlesNullAndDoubleDestroySafely()
    {
        Assert.DoesNotThrow(() => UIObjectCleanupUtility.DestroyOrImmediate(null));

        GameObject target = Track(new GameObject("DestroyOrImmediate_Target"));
        Assert.IsTrue(target != null);

        UIObjectCleanupUtility.DestroyOrImmediate(target);
        Assert.IsTrue(target == null, "EditMode에서 DestroyOrImmediate 호출 시 즉시 파괴되어야 합니다.");

        // 이미 파괴된 Fake Null 객체에 대한 중복 파괴 호출도 예외 없이 무시되어야 함
        Assert.DoesNotThrow(() => UIObjectCleanupUtility.DestroyOrImmediate(target));
    }

    [Test]
    public void UIObjectCleanupUtility_ReturnOrDestroyCardUI_RespectsAllowPoolReturn_OwnerGuard_AndFallback()
    {
        GameObject ownerGo = Track(new GameObject("CleanupOwner"));
        int overrideCount = 0;

        // 1. null 대상 방어
        Assert.DoesNotThrow(() => UIObjectCleanupUtility.ReturnOrDestroyCardUI(
            null,
            allowPoolReturn: true,
            owner: ownerGo,
            returnOverrideForTest: _ => overrideCount++));
        Assert.AreEqual(0, overrideCount);

        // 2. allowPoolReturn: true + 테스트 반환 오버라이드 -> ResetForPool 후 파괴 대신 오버라이드 호출
        GameObject poolReturnObj = Track(new GameObject("CardUI_PoolReturn"));
        CardUI poolReturnCardUI = poolReturnObj.AddComponent<CardUI>();
        poolReturnCardUI.bIsCardHighlight = true;
        poolReturnCardUI.enableZoom = true;

        GameObject capturedObj = null;
        UIObjectCleanupUtility.ReturnOrDestroyCardUI(
            poolReturnObj,
            allowPoolReturn: true,
            owner: ownerGo,
            cachedCardUI: poolReturnCardUI,
            returnOverrideForTest: obj =>
            {
                overrideCount++;
                capturedObj = obj;
            });

        Assert.AreEqual(1, overrideCount, "allowPoolReturn: true 경로에서는 풀 반환 오버라이드가 1회 호출되어야 합니다.");
        Assert.AreSame(poolReturnObj, capturedObj);
        Assert.IsTrue(poolReturnObj != null, "풀 반환 경로에서는 오브젝트를 파괴하면 안 됩니다.");
        Assert.IsFalse(poolReturnCardUI.bIsCardHighlight, "풀 반환 전 ResetForPool()로 하이라이트 상태가 초기화되어야 합니다.");
        Assert.IsFalse(poolReturnCardUI.enableZoom, "풀 반환 전 ResetForPool()로 줌 상태가 초기화되어야 합니다.");

        // 3. allowPoolReturn: false -> 오버라이드가 있어도 풀 반환을 건너뛰고 ResetForPool + 즉시 파괴
        GameObject directDestroyObj = Track(new GameObject("CardUI_DirectDestroy"));
        directDestroyObj.AddComponent<CardUI>();

        UIObjectCleanupUtility.ReturnOrDestroyCardUI(
            directDestroyObj,
            allowPoolReturn: false,
            owner: ownerGo,
            returnOverrideForTest: _ => overrideCount++);

        Assert.AreEqual(1, overrideCount, "allowPoolReturn: false 경로에서는 풀 반환 콜백이 호출되면 안 됩니다.");
        Assert.IsTrue(directDestroyObj == null, "allowPoolReturn: false 경로에서는 즉시 파괴되어야 합니다.");

        // 중복 호출(이미 파괴된 Fake Null 대상)도 안전하게 무시
        Assert.DoesNotThrow(() => UIObjectCleanupUtility.ReturnOrDestroyCardUI(
            directDestroyObj,
            allowPoolReturn: false,
            owner: ownerGo));

        // 4. ObjectPoolManager 미존재 시 allowPoolReturn: true여도 파괴 폴백으로 안전 정리
        EditorTestResetUtility.ResetTransientSingletons();
        Assert.IsFalse(ObjectPoolManager.HasInstance);

        GameObject fallbackNoPoolObj = Track(new GameObject("CardUI_NoPoolFallback"));
        fallbackNoPoolObj.AddComponent<CardUI>();
        UIObjectCleanupUtility.ReturnOrDestroyCardUI(fallbackNoPoolObj, allowPoolReturn: true, owner: ownerGo);
        Assert.IsTrue(fallbackNoPoolObj == null, "ObjectPoolManager가 없으면 파괴 폴백으로 정리되어야 합니다.");

        // 5. 파괴된 Fake Null 오너 또는 isOwnerSceneLoaded: false 시 파괴 폴백으로 안전 정리
        GameObject destroyedOwner = Track(new GameObject("DestroyedOwner"));
        Object.DestroyImmediate(destroyedOwner);
        Assert.IsTrue(destroyedOwner == null);

        GameObject fakeNullOwnerCard = Track(new GameObject("CardUI_FakeNullOwner"));
        fakeNullOwnerCard.AddComponent<CardUI>();
        UIObjectCleanupUtility.ReturnOrDestroyCardUI(fakeNullOwnerCard, allowPoolReturn: true, owner: destroyedOwner);
        Assert.IsTrue(fakeNullOwnerCard == null, "오너가 파괴된(Fake Null) 경우 풀 반환 대신 직접 파괴되어야 합니다.");

        GameObject unloadedSceneCard = Track(new GameObject("CardUI_UnloadedScene"));
        unloadedSceneCard.AddComponent<CardUI>();
        UIObjectCleanupUtility.ReturnOrDestroyCardUI(unloadedSceneCard, allowPoolReturn: true, isOwnerSceneLoaded: false);
        Assert.IsTrue(unloadedSceneCard == null, "isOwnerSceneLoaded: false인 경우 풀 반환 대신 직접 파괴되어야 합니다.");
    }

    private static void AssertAllChildrenHaveLayer(Transform root, int expectedLayer)
    {
        Assert.AreEqual(expectedLayer, root.gameObject.layer, $"{root.name}의 레이어가 {expectedLayer}이어야 합니다.");
        for (int i = 0; i < root.childCount; i++)
        {
            AssertAllChildrenHaveLayer(root.GetChild(i), expectedLayer);
        }
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (T)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }
}
