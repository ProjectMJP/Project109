using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// [P0-02] 카드 성장 체계 전면 개편 회귀 테스트:
/// - 동명 카드 인스턴스 독립 강화(+1~+3) 및 희귀 개조 슬롯(카드당 1회)
/// - 특수 진화(evolveCardId) 교체 및 Card.Clone() 깊은 격리
/// - SaveSystem CardSaveEntry(cardId + upgradeLevel + appliedMasteryId) 직렬화/복원 라운드트립
/// - ShopNPC 유료 카드 제거(가격 누적·할인 유물·방문당 1회·ActiveShopSaveData 저장/복원)
/// - RunManager 엘리트 확정 보상 분기(Rare_Relic_Table vs RewardType.MasterySlot) 및 TryClaimMasterySlotReward
/// - 망각의 샘(Restore_Bonfire_Dialogue.yaml) 2지선다(씻기/마시기) 정합성
/// </summary>
[TestFixture]
public class CardGrowthSystemTests
{
    private const int TestSaveSlot = 97;

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<Card> _createdCards = new List<Card>();
    private Dictionary<string, CardData> _backupCards;
    private Dictionary<string, RelicData> _backupRelics;
    private GameSceneManager _backupGameSceneManager;
    private RunManager _backupRunManager;

    [SetUp]
    public void SetUp()
    {
        _backupGameSceneManager = GameSceneManager.instance;
        _backupRunManager = RunManager.instance;
        _backupCards = new Dictionary<string, CardData>(ModLoader.Instance.CardDatabase);
        _backupRelics = new Dictionary<string, RelicData>(ModLoader.Instance.RelicDatabase);
        SaveSystem.DeleteSaveFile(TestSaveSlot);
    }

    [TearDown]
    public void TearDown()
    {
        SaveSystem.DeleteSaveFile(TestSaveSlot);

        for (int i = 0; i < _createdCards.Count; i++)
        {
            if (_createdCards[i] != null && !_createdCards[i].IsDisposed)
            {
                _createdCards[i].Dispose();
            }
        }
        _createdCards.Clear();

        for (int i = 0; i < _createdPlayers.Count; i++)
        {
            if (_createdPlayers[i] != null)
            {
                _createdPlayers[i].Dispose();
            }
        }
        _createdPlayers.Clear();

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticBackingField<GameSceneManager>("instance", _backupGameSceneManager);
        SetStaticBackingField<RunManager>("instance", _backupRunManager);

        ModLoader.Instance.CardDatabase.Clear();
        foreach (var kvp in _backupCards)
        {
            ModLoader.Instance.CardDatabase[kvp.Key] = kvp.Value;
        }

        ModLoader.Instance.RelicDatabase.Clear();
        foreach (var kvp in _backupRelics)
        {
            ModLoader.Instance.RelicDatabase[kvp.Key] = kvp.Value;
        }
    }

    private static void SetStaticBackingField<TOwner>(string propertyName, object value)
    {
        FieldInfo field = typeof(TOwner).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{typeof(TOwner).Name}.{propertyName} 백킹 필드를 찾을 수 없습니다.");
        field.SetValue(null, value);
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private Player CreateTestPlayer(int initialGold = 300)
    {
        GameObject charGo = Track(new GameObject("TestPlayer_CardGrowth"));
        Character character = charGo.AddComponent<Character>();
        character.faction = CharacterFaction.Player;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveRange = 3
        });

        Player player = new Player(character);
        player.playerStat.InGameCurrencyGold = initialGold;
        _createdPlayers.Add(player);
        return player;
    }

    private GameSceneManager AttachTestGameSceneManager(Player player)
    {
        GameObject gsmGo = Track(new GameObject("TestGameSceneManager_CardGrowth"));
        GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
        gsm.player = player;
        SetStaticBackingField<GameSceneManager>("instance", gsm);

        PropertyInfo isInDungeonProp = typeof(GameSceneManager).GetProperty("isInDungeon", BindingFlags.Instance | BindingFlags.Public);
        Assert.IsNotNull(isInDungeonProp);
        isInDungeonProp.SetValue(gsm, true);
        return gsm;
    }

    private static CardData CreateGrowableCardData(string id, string evolveOnStep2 = null, string evolveOnMastery = null)
    {
        CardData data = new CardData
        {
            cardName = id,
            displayName = id,
            cardType = "Attack",
            targetType = "Directional",
            rarity = CardRarity.Common,
            obtainSource = ItemObtainSource.Standard,
            stamina = 50,
            description = "피해 {damage}",
            baseValues = new Dictionary<string, float> { { "damage", 8f } },
            upgradeSteps = new List<CardUpgradeStepData>
            {
                new CardUpgradeStepData
                {
                    costDelta = 0,
                    valueDeltas = new Dictionary<string, float> { { "damage", 4f } }
                },
                new CardUpgradeStepData
                {
                    costDelta = -10,
                    valueDeltas = new Dictionary<string, float> { { "damage", 3f } },
                    evolveCardId = evolveOnStep2
                },
                new CardUpgradeStepData
                {
                    costDelta = 0,
                    valueDeltas = new Dictionary<string, float> { { "damage", 5f } }
                }
            },
            masteryOptions = new List<CardMasteryOptionData>
            {
                new CardMasteryOptionData
                {
                    masteryId = "Opt_Power",
                    displayName = "위력 개조",
                    description = "피해 +6",
                    valueDeltas = new Dictionary<string, float> { { "damage", 6f } },
                    addTags = new List<string> { "Vanguard" }
                },
                new CardMasteryOptionData
                {
                    masteryId = "Opt_Evolve",
                    displayName = "특수 진화",
                    description = "진화 카드로 교체",
                    costDelta = -10,
                    evolveCardId = evolveOnMastery
                }
            }
        };
        return data;
    }

    // 1. 동명 카드 2장의 독립 수치 강화(+1~+3) 및 희귀 개조 슬롯(카드당 1회) 격리 검증
    [Test]
    public void PlayerDeck_SameNamedCards_MaintainIndependentUpgradeLevelAndSingleMasterySlot()
    {
        Player player = CreateTestPlayer();
        CardData slashData = CreateGrowableCardData("테스트_베기");
        ModLoader.Instance.CardDatabase[slashData.cardName] = slashData;

        Card cardA = player.deck.AddCard(slashData);
        Card cardB = player.deck.AddCard(slashData);
        Assert.AreNotEqual(cardA.runtimeID, cardB.runtimeID);

        // cardA만 +1 -> +2 -> +3 강화
        Assert.IsTrue(player.deck.UpgradeCard(cardA.runtimeID));
        Assert.AreEqual(1, cardA.upgradeLevel);
        Assert.AreEqual(12f, cardA.GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual(0, cardB.upgradeLevel, "동명 카드 B는 카드 A의 강화 영향을 받지 않아야 합니다.");
        Assert.AreEqual(8f, cardB.GetEffectiveValue("damage"), 0.001f);

        Assert.IsTrue(player.deck.UpgradeCard(cardA.runtimeID));
        Assert.AreEqual(2, cardA.upgradeLevel);
        Assert.AreEqual(40, cardA.GetEffectiveCost(), "+2 단계의 costDelta(-10)가 반영되어야 합니다.");
        Assert.AreEqual(15f, cardA.GetEffectiveValue("damage"), 0.001f);

        Assert.IsTrue(player.deck.UpgradeCard(cardA.runtimeID));
        Assert.AreEqual(3, cardA.upgradeLevel);
        Assert.AreEqual(20f, cardA.GetEffectiveValue("damage"), 0.001f);
        Assert.IsFalse(cardA.CanUpgrade, "+3 도달 후 추가 강화는 불가해야 합니다.");
        Assert.IsFalse(player.deck.UpgradeCard(cardA.runtimeID));

        // cardA에 희귀 개조 슬롯 1회 적용 -> cardB는 미적용 유지
        Assert.IsTrue(cardA.CanApplyMastery);
        Assert.IsTrue(player.deck.ApplyMastery(cardA, "Opt_Power"));
        Assert.IsTrue(cardA.HasMastery("Opt_Power"));
        Assert.IsFalse(cardA.CanApplyMastery, "카드당 개조 슬롯은 1회만 적용 가능합니다.");
        Assert.IsFalse(player.deck.ApplyMastery(cardA, "Opt_Evolve"), "이미 개조된 카드에 재개조는 거부되어야 합니다.");
        Assert.AreEqual(26f, cardA.GetEffectiveValue("damage"), 0.001f);
        Assert.IsTrue(cardA.HasTag("Vanguard"));

        Assert.IsFalse(cardB.HasMastery("Opt_Power"), "동명 카드 B는 카드 A의 개조 슬롯을 공유하지 않아야 합니다.");
        Assert.IsTrue(cardB.CanApplyMastery);
        Assert.AreEqual(50, cardB.GetEffectiveCost());
        Assert.AreEqual(8f, cardB.GetEffectiveValue("damage"), 0.001f);
    }

    // 2. 특수 진화(evolveCardId) 교체: UpgradeCard 경로 및 ApplyMastery 경로 모두 검증
    [Test]
    public void PlayerDeck_EvolveCardId_ReplacesCardOnUpgradeAndOnMasteryOption()
    {
        Player player = CreateTestPlayer();
        CardData evolvedByUpgrade = new CardData
        {
            cardName = "진화_대검격",
            displayName = "진화 대검격",
            cardType = "Attack",
            rarity = CardRarity.Rare,
            stamina = 40,
            baseValues = new Dictionary<string, float> { { "damage", 24f } }
        };
        CardData evolvedByMastery = new CardData
        {
            cardName = "개조_혈검격",
            displayName = "개조 혈검격",
            cardType = "Attack",
            rarity = CardRarity.Rare,
            stamina = 30,
            baseValues = new Dictionary<string, float> { { "damage", 18f } }
        };
        CardData baseData = CreateGrowableCardData("테스트_원본검격", evolveOnStep2: evolvedByUpgrade.cardName, evolveOnMastery: evolvedByMastery.cardName);

        ModLoader.Instance.CardDatabase[evolvedByUpgrade.cardName] = evolvedByUpgrade;
        ModLoader.Instance.CardDatabase[evolvedByMastery.cardName] = evolvedByMastery;
        ModLoader.Instance.CardDatabase[baseData.cardName] = baseData;

        Card card1 = player.deck.AddCard(baseData);
        Card card2 = player.deck.AddCard(baseData);
        int id1 = card1.runtimeID;
        int id2 = card2.runtimeID;

        // card1: +1 수치 강화 -> +2 단계의 evolveCardId로 특수 진화 교체
        Assert.IsTrue(player.deck.UpgradeCard(id1));
        Assert.AreEqual("테스트_원본검격", player.deck.GetCards()[0].cardName);
        Assert.IsTrue(player.deck.UpgradeCard(id1));
        Assert.AreEqual("진화_대검격", player.deck.GetCards()[0].cardName);
        Assert.AreEqual(id1, player.deck.GetCards()[0].runtimeID);

        // card2: 개조 옵션의 evolveCardId로 특수 진화 교체
        Assert.IsTrue(player.deck.ApplyMastery(card2, "Opt_Evolve"));
        Assert.AreEqual("개조_혈검격", player.deck.GetCards()[1].cardName);
        Assert.AreEqual(id2, player.deck.GetCards()[1].runtimeID);
        Assert.AreEqual("Opt_Evolve", player.deck.GetCards()[1].appliedMasteryId);
    }

    // 3. Card.Clone() 깊은 격리 검증
    [Test]
    public void Card_Clone_DeepIsolatesGrowthAndTagsFromSource()
    {
        CardData data = CreateGrowableCardData("테스트_복제");
        Card original = new Card(data, null, null, 101);
        _createdCards.Add(original);
        Assert.IsTrue(original.ApplyUpgradeStep());

        Card clone = original.Clone();
        _createdCards.Add(clone);

        Assert.AreEqual(original.upgradeLevel, clone.upgradeLevel);
        Assert.AreEqual(original.GetEffectiveValue("damage"), clone.GetEffectiveValue("damage"), 0.001f);

        // 클론만 추가 강화 및 개조 적용
        Assert.IsTrue(clone.ApplyUpgradeStep());
        Assert.IsTrue(clone.ApplyMasteryOption("Opt_Power"));
        clone.AddTag("Echo");

        Assert.AreEqual(1, original.upgradeLevel, "클론 강화가 원본에 영향을 주면 안 됩니다.");
        Assert.IsFalse(original.HasMastery("Opt_Power"), "클론 개조가 원본에 영향을 주면 안 됩니다.");
        Assert.IsFalse(original.HasTag("Echo"), "클론 태그가 원본에 영향을 주면 안 됩니다.");
    }

    // 4. SaveSystem 라운드트립: 동명 카드 2장의 서로 다른 upgradeLevel / appliedMasteryId + ShopCardRemovalCount 보존
    [Test]
    public void SaveSystem_RoundTrip_PreservesPerInstanceCardGrowthAndRemovalCount()
    {
        CardData data = CreateGrowableCardData("테스트_세이브베기");
        ModLoader.Instance.CardDatabase[data.cardName] = data;

        Player sourcePlayer = CreateTestPlayer(initialGold: 250);
        AttachTestGameSceneManager(sourcePlayer);
        sourcePlayer.playerStat.ShopCardRemovalCount = 2;

        Card cardA = sourcePlayer.deck.AddCard(data);
        Card cardB = sourcePlayer.deck.AddCard(data);
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardA.runtimeID));
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardA.runtimeID));
        Assert.IsTrue(sourcePlayer.deck.ApplyMastery(cardA, "Opt_Power"));
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardB.runtimeID));

        SaveSystem.SaveGame(null, TestSaveSlot);
        SaveSystem.InvalidateCache(TestSaveSlot);
        RunSaveData loaded = SaveSystem.LoadGameData(TestSaveSlot, forceReload: true);

        Assert.IsNotNull(loaded);
        Assert.AreEqual(2, loaded.playerShopCardRemovalCount);
        Assert.AreEqual(2, loaded.playerDeckCards.Count);
        Assert.AreEqual(2, loaded.playerDeckCards[0].upgradeLevel);
        Assert.AreEqual("Opt_Power", loaded.playerDeckCards[0].appliedMasteryId);
        Assert.AreEqual(1, loaded.playerDeckCards[1].upgradeLevel);
        Assert.IsTrue(string.IsNullOrEmpty(loaded.playerDeckCards[1].appliedMasteryId));

        Player restoredPlayer = CreateTestPlayer(initialGold: 0);
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);

        Assert.AreEqual(2, restoredPlayer.playerStat.ShopCardRemovalCount);
        IReadOnlyList<Card> restoredCards = restoredPlayer.deck.GetCards();
        Assert.AreEqual(2, restoredCards.Count);
        Assert.AreEqual(2, restoredCards[0].upgradeLevel);
        Assert.AreEqual("Opt_Power", restoredCards[0].appliedMasteryId);
        Assert.AreEqual(21f, restoredCards[0].GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual(1, restoredCards[1].upgradeLevel);
        Assert.IsTrue(string.IsNullOrEmpty(restoredCards[1].appliedMasteryId));
        Assert.AreEqual(12f, restoredCards[1].GetEffectiveValue("damage"), 0.001f);
    }

    // 5. ShopNPC 유료 카드 제거(가격 누적·할인 유물·방문당 1회·ActiveShopSaveData 저장/복원)
    [Test]
    public void ShopNPC_PaidCardRemoval_EnforcesEscalatingPriceDiscountLimitAndSaveRestore()
    {
        Player player = CreateTestPlayer(initialGold: 500);
        AttachTestGameSceneManager(player);

        CardData cardData = CreateGrowableCardData("테스트_상점제거");
        ModLoader.Instance.CardDatabase[cardData.cardName] = cardData;
        Card c1 = player.deck.AddCard(cardData);
        Card c2 = player.deck.AddCard(cardData);

        GameObject shopGo = Track(new GameObject("TestShopNPC_CardRemoval"));
        ShopNPC shop = shopGo.AddComponent<ShopNPC>();

        // 1차 방문 기본 비용: 75G
        Assert.AreEqual(75, shop.GetCardRemovalCost(player));
        Assert.IsTrue(shop.CanRemoveCard(player));
        Assert.IsTrue(shop.TryRemoveCardFromDeck(c1.runtimeID, out string failMsg), failMsg);
        Assert.AreEqual(425, player.playerStat.InGameCurrencyGold);
        Assert.AreEqual(1, player.deck.CardCount);
        Assert.AreEqual(1, player.playerStat.ShopCardRemovalCount);
        Assert.IsTrue(shop.HasUsedCardRemovalThisVisit);

        // 동일 방문 내 2회차 제거는 차단되어야 함
        Assert.IsFalse(shop.CanRemoveCard(player));
        Assert.IsFalse(shop.TryRemoveCardFromDeck(c2.runtimeID, out _));

        // ActiveShopSaveData 저장 및 새 ShopNPC로 복원 시 방문당 1회 사용 여부 유지
        ActiveShopSaveData exported = shop.ExportSaveState(1, 0);
        Assert.IsTrue(exported.hasUsedCardRemoval);
        GameObject restoredShopGo = Track(new GameObject("TestShopNPC_Restored"));
        ShopNPC restoredShop = restoredShopGo.AddComponent<ShopNPC>();
        Assert.IsTrue(restoredShop.TryRestoreFromSaveState(exported));
        Assert.IsTrue(restoredShop.HasUsedCardRemovalThisVisit);
        Assert.IsFalse(restoredShop.CanRemoveCard(player));

        // 다음 상점 방문: 누적 1회 제거 -> 원가 100G, '할인 카드' 유물 보유 시 30% 할인(70G)
        GameObject nextShopGo = Track(new GameObject("TestShopNPC_NextVisit"));
        ShopNPC nextShop = nextShopGo.AddComponent<ShopNPC>();
        Assert.AreEqual(100, nextShop.GetCardRemovalCost(player));

        RelicData discountRelic = new RelicData { relicName = "할인 카드", rarity = RelicRarity.Rare, obtainSource = ItemObtainSource.Standard };
        ModLoader.Instance.RelicDatabase[discountRelic.relicName] = discountRelic;
        player.relicManager.AddRelic(discountRelic.relicName);
        Assert.AreEqual(70, nextShop.GetCardRemovalCost(player));
    }

    // 6. RunManager 엘리트 확정 보상 분기(Rare_Relic_Table vs MasterySlot) 및 TryClaimMasterySlotReward
    [Test]
    public void RunManager_EliteGuaranteedReward_SplitsMasterySlotAndRareRelicAndClaimsMastery()
    {
        // 개조 가능 카드가 없으면 roll 값과 무관하게 항상 Relic
        Assert.AreEqual(RewardType.Relic, RunManager.DetermineEliteGuaranteedRewardType(false, 0.0f));
        Assert.AreEqual(RewardType.Relic, RunManager.DetermineEliteGuaranteedRewardType(false, 0.99f));

        // 개조 가능 카드가 있으면 0.5 미만 Relic, 0.5 이상 MasterySlot
        Assert.AreEqual(RewardType.Relic, RunManager.DetermineEliteGuaranteedRewardType(true, 0.25f));
        Assert.AreEqual(RewardType.MasterySlot, RunManager.DetermineEliteGuaranteedRewardType(true, 0.75f));

        // TryClaimMasterySlotReward 실제 적용 및 보상 소진 검증
        Player player = CreateTestPlayer();
        AttachTestGameSceneManager(player);
        CardData cardData = CreateGrowableCardData("테스트_엘리트개조");
        ModLoader.Instance.CardDatabase[cardData.cardName] = cardData;
        Card card = player.deck.AddCard(cardData);

        GameObject runGo = Track(new GameObject("TestRunManager_MasteryReward"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        SetStaticBackingField<RunManager>("instance", runManager);

        var pendingEntry = new PendingRewardEntry
        {
            entryId = "elite_mastery_1",
            rewardType = RewardType.MasterySlot,
            amount = 1
        };
        runManager.RestorePendingRewardsFromSave(new List<PendingRewardEntry> { pendingEntry });
        Assert.IsTrue(runManager.HasPendingRewards);

        Assert.IsTrue(runManager.TryClaimMasterySlotReward("elite_mastery_1", card, "Opt_Power"));
        Assert.IsTrue(card.HasMastery("Opt_Power"));
        Assert.IsFalse(runManager.HasPendingRewards, "개조 슬롯 보상 수령 후 대기 보상은 완료 처리되어야 합니다.");
    }

    // 7. 망각의 샘(Restore_Bonfire_Dialogue.yaml) 2지선다(씻기/마시기) 및 업그레이드 제거 정합성
    [Test]
    public void RestoreBonfireDialogue_IsLetheSpringWithTwoChoicesWashAndDrink()
    {
        string path = Path.Combine(
            Application.streamingAssetsPath,
            "Mods", "Core", "YAML", "Dialogues", "Restore_Bonfire_Dialogue.yaml");
        Assert.IsTrue(File.Exists(path), "Restore_Bonfire_Dialogue.yaml 파일이 존재해야 합니다.");

        IDeserializer deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        DialogueData dialogue = deserializer.Deserialize<DialogueData>(File.ReadAllText(path));

        Assert.IsNotNull(dialogue);
        DialogueNode startNode = dialogue.nodes.Find(n => n != null && n.nodeID == dialogue.startNodeID);
        Assert.IsNotNull(startNode);
        Assert.AreEqual("망각의 샘", startNode.speakerName);
        Assert.AreEqual(2, startNode.choices.Count, "망각의 샘 시작 선택지는 정확히 2개(씻기/마시기)여야 합니다.");
        Assert.AreEqual("씻기", startNode.choices[0].description);
        Assert.AreEqual("Bonfire_Rest", startNode.choices[0].luaScript);
        Assert.AreEqual("마시기", startNode.choices[1].description);
        Assert.AreEqual("Bonfire_Erase", startNode.choices[1].luaScript);
    }
}
