using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// [114] 1회 분기 강화 시스템(공용 풀 + 카드별 특수 분기 혼합) 회귀 테스트:
/// - 카드당 평생 1회 강화 제한 및 동명 카드 인스턴스별 분기 독립 소유
/// - stageSeed 기반 3택 결정론 추첨 (일반 공용 2 + 희귀/특수 분기 1, 제단 확정 vs 대장간 40%)
/// - Card.Clone() 깊은 격리 및 일반('카드명+') vs 희귀/특수('★카드명+') 표시명 구분
/// - SaveSystem CardSaveEntry(cardId + appliedUpgradeId) 직렬화/복원 라운드트립 및 고아 ID 검증
/// - ShopNPC 유료 카드 제거(가격 누적·할인 유물·방문당 1회·ActiveShopSaveData 저장/복원)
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
    private Dictionary<string, CardUpgradeOptionData> _backupUpgrades;
    private Dictionary<string, CardUpgradeRateProfileData> _backupRateProfiles;
    private GameSceneManager _backupGameSceneManager;
    private RunManager _backupRunManager;

    [SetUp]
    public void SetUp()
    {
        _backupGameSceneManager = GameSceneManager.instance;
        _backupRunManager = RunManager.instance;
        _backupCards = new Dictionary<string, CardData>(ModLoader.Instance.CardDatabase);
        _backupRelics = new Dictionary<string, RelicData>(ModLoader.Instance.RelicDatabase);
        _backupUpgrades = new Dictionary<string, CardUpgradeOptionData>(ModLoader.Instance.CardUpgradeDatabase);
        _backupRateProfiles = new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase);
        if (ModLoader.Instance.CardUpgradeRateTable != null && ModLoader.Instance.CardUpgradeRateTable.profiles != null)
        {
            foreach (var kvp in ModLoader.Instance.CardUpgradeRateTable.profiles)
            {
                if (kvp.Value != null)
                {
                    _backupRateProfiles[kvp.Key] = kvp.Value.Clone();
                }
            }
        }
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

        ModLoader.Instance.CardUpgradeDatabase.Clear();
        foreach (var kvp in _backupUpgrades)
        {
            ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;
        }

        if (ModLoader.Instance.CardUpgradeRateTable != null)
        {
            ModLoader.Instance.CardUpgradeRateTable.profiles = new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase);
            if (_backupRateProfiles != null)
            {
                foreach (var kvp in _backupRateProfiles)
                {
                    ModLoader.Instance.CardUpgradeRateTable.profiles[kvp.Key] = kvp.Value.Clone();
                }
            }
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
            maxStamina = 12f,
            staminaRegenPerSecond = 4f,
            moveStaminaCost = 4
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

    private static Dictionary<string, CardUpgradeOptionData> CreateTestGenericPool()
    {
        return new Dictionary<string, CardUpgradeOptionData>
        {
            ["generic_damage_boost"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_damage_boost",
                displayName = "위력 연마",
                description = "피해 +{percent}%",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack" },
                requiredValueKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.40f,
                dynamicPercentStep = 0.05f,
                percentTargetKeys = new List<string> { "damage" }
            },
            ["generic_cost_minus_10"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_cost_minus_10",
                displayName = "경량화",
                description = "코스트 -1",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack", "Skill", "Power" },
                minCost = 3,
                costDelta = -1
            },
            ["generic_tactical_guard"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_tactical_guard",
                displayName = "전술적 방비",
                description = "시전 시 방어도 +4",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack", "Skill", "Power" },
                extraShield = 4
            },
            ["rare_preserve"] = new CardUpgradeOptionData
            {
                upgradeId = "rare_preserve",
                displayName = "보존 각인",
                description = "보존 태그 부여",
                tier = CardUpgradeTier.Rare,
                allowedCardTypes = new List<string> { "Attack", "Skill", "Power" },
                excludeTags = new List<string> { "Preserve", "Ethereal" },
                addTags = new List<string> { "Preserve" }
            },
            ["rare_extra_draw"] = new CardUpgradeOptionData
            {
                upgradeId = "rare_extra_draw",
                displayName = "예리한 순환",
                description = "시전 시 드로우 +1",
                tier = CardUpgradeTier.Rare,
                allowedCardTypes = new List<string> { "Attack", "Skill", "Power" },
                extraDraw = 1
            },
            ["unique_echo"] = new CardUpgradeOptionData
            {
                upgradeId = "unique_echo",
                displayName = "메아리 각인",
                description = "메아리 태그 부여",
                tier = CardUpgradeTier.Unique,
                allowedCardTypes = new List<string> { "Attack", "Skill" },
                excludeTags = new List<string> { "Echo", "SingleUse", "Unplayable" },
                addTags = new List<string> { "Echo" }
            }
        };
    }

    private static CardData CreateTestBranchCardData(string id, bool withSpecialBranch = true, int stamina = 60)
    {
        CardData data = new CardData
        {
            cardName = id,
            displayName = id,
            cardType = "Attack",
            targetType = "Directional",
            rarity = ItemRarity.Rare,
            obtainSource = ItemObtainSource.Standard,
            stamina = stamina,
            description = "피해 {damage}",
            baseValues = new Dictionary<string, float> { { "damage", 16f } }
        };

        if (withSpecialBranch)
        {
            data.specialUpgrades = new List<CardUpgradeOptionData>
            {
                new CardUpgradeOptionData
                {
                    upgradeId = "spec_power_burst",
                    displayName = "특수 폭쇄",
                    description = "피해 +8",
                    tier = CardUpgradeTier.Unique,
                    weight = 1.5f,
                    valueDeltas = new Dictionary<string, float> { { "damage", 8f } }
                }
            };
        }

        return data;
    }

    // 1. 카드당 평생 1회 강화 제한 및 동명 카드 인스턴스 독립 분기 소유 검증
    [Test]
    public void PlayerDeck_SameNamedCards_EnforceSingleLifetimeUpgradeAndIndependentBranches()
    {
        Player player = CreateTestPlayer();
        var pool = CreateTestGenericPool();
        foreach (var kvp in pool) ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;

        CardData slashData = CreateTestBranchCardData("테스트_베기");
        ModLoader.Instance.CardDatabase[slashData.cardName] = slashData;

        Card cardA = player.deck.AddCard(slashData);
        Card cardB = player.deck.AddCard(slashData);
        Assert.AreNotEqual(cardA.runtimeID, cardB.runtimeID);

        // cardA에 일반 공용 동적 강화(+40% 확정 배율) 적용 -> '테스트_베기+', 피해 Floor(16 * 1.40) = 22, 재강화 불가
        Assert.IsTrue(cardA.CanUpgrade);
        Assert.IsTrue(player.deck.UpgradeCard(cardA.runtimeID, "generic_damage_boost", appliedRatio: 0.40f));
        Assert.IsTrue(cardA.IsUpgraded);
        Assert.IsFalse(cardA.CanUpgrade, "1회 강화 완료 후 재강화는 불가해야 합니다.");
        Assert.IsFalse(player.deck.UpgradeCard(cardA.runtimeID, "spec_power_burst"), "이미 강화된 카드의 재강화는 거부되어야 합니다.");
        Assert.AreEqual(0.40f, cardA.appliedUpgradeRatio, 0.001f);
        Assert.AreEqual(22f, cardA.GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual("테스트_베기+", cardA.GetDisplayName());

        // 동명 카드 B는 독립 유지 -> 특수 분기 적용 시 '★테스트_베기+', 피해 16 -> 24
        Assert.IsFalse(cardB.IsUpgraded, "동명 카드 B는 카드 A의 강화 영향을 받지 않아야 합니다.");
        Assert.AreEqual(16f, cardB.GetEffectiveValue("damage"), 0.001f);
        Assert.IsTrue(player.deck.UpgradeCard(cardB, "spec_power_burst"));
        Assert.AreEqual(24f, cardB.GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual("\u2605테스트_베기+", cardB.GetDisplayName());

        // 저주 카드는 강화 불가
        CardData curseData = new CardData { cardName = "테스트_저주", cardType = "Curse", stamina = 0 };
        Card curseCard = player.deck.AddCard(curseData);
        Assert.IsFalse(curseCard.CanUpgrade, "저주 카드는 강화할 수 없어야 합니다.");
    }

    // 2. stageSeed 및 rerollSalt 기반 전 슬롯 개별 확률 추첨 결정론 검증
    [Test]
    public void Card_RollBranchUpgradeChoices_IsDeterministicByStageSeedAndPrioritizesSpecial()
    {
        var pool = CreateTestGenericPool();
        CardData specialCardData = CreateTestBranchCardData("테스트_시그니처", withSpecialBranch: true, stamina: 60);
        CardData normalCardData = CreateTestBranchCardData("테스트_일반카드", withSpecialBranch: false, stamina: 60);

        Card specialCard = new Card(specialCardData, null, null, 77);
        Card normalCard = new Card(normalCardData, null, null, 78);
        _createdCards.Add(specialCard);
        _createdCards.Add(normalCard);

        // 동일 stageSeed + rerollSalt로 반복 호출 시 완전히 동일한 선택지 ID 및 동적 배율 보장
        List<RolledUpgradeChoice> roll1 = Card.RollBranchUpgradeChoices(
            specialCard,
            stageSeed: 12345,
            isHighTierAltar: true,
            choiceCount: 3,
            rerollSalt: 0,
            genericPoolOverride: pool);
        List<RolledUpgradeChoice> roll2 = Card.RollBranchUpgradeChoices(
            specialCard,
            stageSeed: 12345,
            isHighTierAltar: true,
            choiceCount: 3,
            rerollSalt: 0,
            genericPoolOverride: pool);

        Assert.AreEqual(3, roll1.Count);
        Assert.AreEqual(3, roll2.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.AreEqual(roll1[i].UpgradeId, roll2[i].UpgradeId, "동일 stageSeed·rerollSalt에서는 항상 동일한 선택지가 추첨되어야 합니다.");
            Assert.AreEqual(roll1[i].rolledRatio, roll2[i].rolledRatio, 0.0001f, "동일 시드에서는 동적 % 배율도 동일해야 합니다.");
        }

        // 모든 슬롯에 Unique 100% 확률 부여 시 공용 Unique + 카드 고유 Unique(spec_power_burst)가 중복 없이 먼저 추첨되고 부족분은 하위 티어로 폴백
        List<RolledUpgradeChoice> uniqueGuaranteed = Card.RollBranchUpgradeChoices(
            specialCard,
            stageSeed: 12345,
            choiceCount: 3,
            genericPoolOverride: pool,
            customRareChance: 0f,
            customUniqueChance: 1f);
        Assert.AreEqual(3, uniqueGuaranteed.Count);
        Assert.AreEqual(CardUpgradeTier.Unique, uniqueGuaranteed[0].Tier);
        Assert.AreEqual(CardUpgradeTier.Unique, uniqueGuaranteed[1].Tier);
        Assert.IsTrue(uniqueGuaranteed.Exists(c => c.UpgradeId == "spec_power_burst"));
        Assert.IsTrue(uniqueGuaranteed.Exists(c => c.UpgradeId == "unique_echo"));

        // 고유 분기가 없는 일반 카드도 공용 Unique 풀에서 Unique 등급을 획득 가능해야 함
        List<RolledUpgradeChoice> normalUniqueRoll = Card.RollBranchUpgradeChoices(
            normalCard,
            stageSeed: 12345,
            choiceCount: 3,
            genericPoolOverride: pool,
            customRareChance: 0f,
            customUniqueChance: 1f);
        Assert.AreEqual(3, normalUniqueRoll.Count);
        Assert.AreEqual("unique_echo", normalUniqueRoll[0].UpgradeId);
        Assert.AreEqual(CardUpgradeTier.Unique, normalUniqueRoll[0].Tier);

        // 상위 등급 확률 0%일 때는 3개 슬롯 모두 Common으로 채워짐
        List<RolledUpgradeChoice> commonOnlyRoll = Card.RollBranchUpgradeChoices(
            specialCard,
            stageSeed: 12345,
            choiceCount: 3,
            genericPoolOverride: pool,
            customRareChance: 0f,
            customUniqueChance: 0f);
        Assert.AreEqual(3, commonOnlyRoll.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.AreEqual(CardUpgradeTier.Common, commonOnlyRoll[i].Tier);
        }
    }

    // 3. Card.Clone() 깊은 격리 검증
    [Test]
    public void Card_Clone_DeepIsolatesBranchUpgradeAndTagsFromSource()
    {
        var pool = CreateTestGenericPool();
        CardData data = CreateTestBranchCardData("테스트_복제");
        Card original = new Card(data, null, null, 101);
        _createdCards.Add(original);

        Card clone = original.Clone();
        _createdCards.Add(clone);

        // 클론에만 희귀 보존 강화 적용
        Assert.IsTrue(clone.ApplyBranchUpgrade("rare_preserve", pool));
        Assert.IsTrue(clone.IsUpgraded);
        Assert.IsTrue(clone.HasTag("Preserve"));

        Assert.IsFalse(original.IsUpgraded, "클론 강화가 원본에 영향을 주면 안 됩니다.");
        Assert.IsFalse(original.HasTag("Preserve"), "클론 태그가 원본에 영향을 주면 안 됩니다.");
    }

    // 4. SaveSystem 라운드트립: 동명 카드 2장의 서로 다른 appliedUpgradeId 보존 및 고아 ID 검출
    [Test]
    public void SaveSystem_RoundTrip_PreservesPerInstanceBranchUpgradeAndDetectsOrphans()
    {
        var pool = CreateTestGenericPool();
        foreach (var kvp in pool) ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;

        CardData data = CreateTestBranchCardData("테스트_세이브베기");
        ModLoader.Instance.CardDatabase[data.cardName] = data;

        Player sourcePlayer = CreateTestPlayer(initialGold: 250);
        AttachTestGameSceneManager(sourcePlayer);
        sourcePlayer.playerStat.ShopCardRemovalCount = 2;
        Assert.AreEqual(2, sourcePlayer.playerStat.RemainingUpgradeRerolls, "기본 강화 리롤 횟수는 2회여야 합니다.");
        Assert.IsTrue(sourcePlayer.playerStat.TryConsumeUpgradeReroll());
        Assert.AreEqual(1, sourcePlayer.playerStat.UpgradeRerollUsedCount);
        Assert.AreEqual(1, sourcePlayer.playerStat.RemainingUpgradeRerolls);

        Card cardA = sourcePlayer.deck.AddCard(data);
        Card cardB = sourcePlayer.deck.AddCard(data);
        Card cardC = sourcePlayer.deck.AddCard(data);
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardA.runtimeID, "rare_preserve"));
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardB.runtimeID, "spec_power_burst"));
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(cardC.runtimeID, "generic_damage_boost", appliedRatio: 0.40f));

        SaveSystem.SaveGame(null, TestSaveSlot);
        SaveSystem.InvalidateCache(TestSaveSlot);
        RunSaveData loaded = SaveSystem.LoadGameData(TestSaveSlot, forceReload: true);

        Assert.IsNotNull(loaded);
        Assert.AreEqual(2, loaded.playerShopCardRemovalCount);
        Assert.AreEqual(1, loaded.playerUpgradeRerollUsedCount);
        Assert.AreEqual(3, loaded.playerDeckCards.Count);
        Assert.AreEqual("rare_preserve", loaded.playerDeckCards[0].appliedUpgradeId);
        Assert.AreEqual("spec_power_burst", loaded.playerDeckCards[1].appliedUpgradeId);
        Assert.AreEqual("generic_damage_boost", loaded.playerDeckCards[2].appliedUpgradeId);
        Assert.AreEqual(0.40f, loaded.playerDeckCards[2].appliedUpgradeRatio, 0.0001f);

        SaveOrphanValidationResult validReport = SaveSystem.ValidateSaveOrphans(loaded, cardDb: ModLoader.Instance.CardDatabase);
        Assert.AreEqual(0, validReport.MissingUpgradeIds.Count);

        Player restoredPlayer = CreateTestPlayer(initialGold: 0);
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);
        restoredPlayer.playerStat.BonusUpgradeRerollCount = 2; // 유물 장착 보너스 +2 시뮬레이션 (Base 2 + Bonus 2 - Used 1 = 3)

        Assert.AreEqual(2, restoredPlayer.playerStat.ShopCardRemovalCount);
        Assert.AreEqual(1, restoredPlayer.playerStat.UpgradeRerollUsedCount);
        Assert.AreEqual(3, restoredPlayer.playerStat.RemainingUpgradeRerolls);
        IReadOnlyList<Card> restoredCards = restoredPlayer.deck.GetCards();
        Assert.AreEqual(3, restoredCards.Count);
        Assert.AreEqual("rare_preserve", restoredCards[0].appliedUpgradeId);
        Assert.IsTrue(restoredCards[0].HasTag("Preserve"), "세이브 복원 시 강화 분기 태그(Preserve)가 복구되어야 합니다.");
        Assert.AreEqual("spec_power_burst", restoredCards[1].appliedUpgradeId);
        Assert.AreEqual(24f, restoredCards[1].GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual("generic_damage_boost", restoredCards[2].appliedUpgradeId);
        Assert.AreEqual(0.40f, restoredCards[2].appliedUpgradeRatio, 0.0001f);
        Assert.AreEqual(22f, restoredCards[2].GetEffectiveValue("damage"), 0.001f, "동적 40% 배율(Floor(16*1.4)=22)이 세이브 로드 후에도 정확히 유지되어야 합니다.");

        // 구버전 세이브(appliedUpgradeRatio == 0f) 복원 시 최소 배율(25% -> Floor(16*1.25)=20) 폴백 호환 검증
        loaded.playerDeckCards[2].appliedUpgradeRatio = 0f;
        Player legacyRestoredPlayer = CreateTestPlayer(initialGold: 0);
        SaveSystem.RestorePlayerData(loaded, legacyRestoredPlayer);
        Assert.AreEqual(20f, legacyRestoredPlayer.deck.GetCards()[2].GetEffectiveValue("damage"), 0.001f);

        // 존재하지 않는 강화 ID는 고아 ID로 검출되어야 함
        loaded.playerDeckCards[0].appliedUpgradeId = "deleted_mod_upgrade_xyz";
        SaveOrphanValidationResult orphanReport = SaveSystem.ValidateSaveOrphans(loaded, cardDb: ModLoader.Instance.CardDatabase);
        Assert.AreEqual(1, orphanReport.MissingUpgradeIds.Count);
    }

    // 5. ShopNPC 유료 카드 제거(가격 누적·할인 유물·방문당 1회·ActiveShopSaveData 저장/복원)
    [Test]
    public void ShopNPC_PaidCardRemoval_EnforcesEscalatingPriceDiscountLimitAndSaveRestore()
    {
        Player player = CreateTestPlayer(initialGold: 500);
        AttachTestGameSceneManager(player);

        CardData cardData = CreateTestBranchCardData("테스트_상점제거");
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

        RelicData discountRelic = new RelicData { relicName = "할인 카드", rarity = ItemRarity.Rare, obtainSource = ItemObtainSource.Standard };
        ModLoader.Instance.RelicDatabase[discountRelic.relicName] = discountRelic;
        player.relicManager.AddRelic(discountRelic.relicName);
        Assert.AreEqual(70, nextShop.GetCardRemovalCost(player));
    }

    // 6. Core 공용 강화 풀 및 워리어 시그니처 12종 특수 분기 YAML 로드·적용 정합성
    [Test]
    public void CoreCardUpgrades_GenericPoolAndWarriorSignatureSpecialBranches_LoadAndApplyCorrectly()
    {
        GameObject luaGo = null;
        LuaManager tempLuaManager = null;
        bool createdTempLua = false;
        if (LuaManager.Instance == null || !LuaManager.IsLuaEnvValid)
        {
            luaGo = new GameObject("TempLuaManager_CardGrowth");
            tempLuaManager = luaGo.AddComponent<LuaManager>();
            MethodInfo awakeMethod = typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            awakeMethod?.Invoke(tempLuaManager, null);
            createdTempLua = true;
        }

        Card bloodWhirlwind = null;
        try
        {
            ModLoader.Instance.LoadAllMods();

            Assert.GreaterOrEqual(ModLoader.Instance.CardUpgradeDatabase.Count, 12, "일반·희귀 공용 강화 풀 YAML이 최소 12종 로드되어야 합니다.");

            string[] signatureCards =
            {
                "피의 회오리", "방패 강타", "어깨 치기", "약점 폭파",
                "분노의 난타", "연속 베기", "가시 폭발", "응징의 일격",
                "피갑옷", "처형", "철벽 태세", "지각변동"
            };

            for (int i = 0; i < signatureCards.Length; i++)
            {
                string cardName = signatureCards[i];
                Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(cardName, out CardData data), $"워리어 시그니처 카드 '{cardName}'가 로드되어야 합니다.");
                Assert.IsTrue(data.HasSpecialUpgrades, $"워리어 시그니처 카드 '{cardName}'에 특수 분기가 정의되어야 합니다.");
            }

            // 대표 시그니처 검증: 피의 회오리 특수 분기(자가 피해 0 + 출혈 +1)
            bloodWhirlwind = new Card(ModLoader.Instance.CardDatabase["피의 회오리"], null, null, 901);
            Assert.IsTrue(bloodWhirlwind.ApplyBranchUpgrade("spec_blood_whirlwind_no_self_dmg"));
            Assert.AreEqual(0f, bloodWhirlwind.GetEffectiveValue("selfDamage"), 0.001f);
            Assert.AreEqual(3f, bloodWhirlwind.GetEffectiveValue("bleed"), 0.001f);
            Assert.AreEqual("\u2605피의 회오리+", bloodWhirlwind.GetDisplayName());
        }
        finally
        {
            if (bloodWhirlwind != null && !bloodWhirlwind.IsDisposed)
            {
                bloodWhirlwind.Dispose();
            }
            if (createdTempLua)
            {
                if (tempLuaManager != null)
                {
                    tempLuaManager.Dispose();
                    tempLuaManager = null;
                }
                if (luaGo != null)
                {
                    UnityEngine.Object.DestroyImmediate(luaGo);
                }
                EditorTestResetUtility.ResetLuaAndModStaticState();
                EditorTestResetUtility.ResetTransientSingletons();
            }
        }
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

    // 8. 동적 % 소수점 버림(정수 Floor / 소수 0.1 Floor / 코스트 5단위 버림) 및 변화량 0 자동 필터링 검증
    [Test]
    public void CardUpgradeOptionData_DynamicPercentFloorAndZeroDeltaFilter_ExcludesNoOpUpgrades()
    {
        CardUpgradeOptionData bleedBoost = new CardUpgradeOptionData
        {
            upgradeId = "test_effect_pct",
            tier = CardUpgradeTier.Common,
            allowedCardTypes = new List<string> { "Attack", "Skill" },
            requiredValueKeys = new List<string> { "bleed", "stunDuration" },
            dynamicPercentMin = 0.35f,
            dynamicPercentMax = 0.35f,
            percentTargetKeys = new List<string> { "bleed", "stunDuration" }
        };

        // 정수 출혈 2에 +35% 적용 시 2 * 1.35 = 2.7 -> 버림 2 (변화량 0) -> 자동 등장 제외!
        CardData smallIntCard = new CardData
        {
            cardName = "테스트_소량출혈",
            cardType = "Attack",
            stamina = 40,
            baseValues = new Dictionary<string, float> { { "bleed", 2f } }
        };
        Assert.IsFalse(bleedBoost.MatchesCard(smallIntCard, 0.35f), "버림 후 값이 원래 값(2)과 같으면 후보에서 제외되어야 합니다.");

        // 정수 출혈 3에 +35% 적용 시 3 * 1.35 = 4.05 -> 버림 4 (변화량 +1) -> 등장 통과!
        CardData mediumIntCard = new CardData
        {
            cardName = "테스트_중량출혈",
            cardType = "Attack",
            stamina = 40,
            baseValues = new Dictionary<string, float> { { "bleed", 3f } }
        };
        Assert.IsTrue(bleedBoost.MatchesCard(mediumIntCard, 0.35f));
        Assert.AreEqual(4f, bleedBoost.ComputeEffectiveValue(mediumIntCard, "bleed", 3f, 0.35f), 0.001f);

        // 원래 float 수치(1.5초 기절)에 +30% 적용 시 소수 첫째 자리 버림(1.95 -> 1.9) 유지!
        CardData floatStunCard = new CardData
        {
            cardName = "테스트_기절소수",
            cardType = "Attack",
            stamina = 60,
            baseValues = new Dictionary<string, float> { { "stunDuration", 1.5f } }
        };
        Assert.IsTrue(bleedBoost.MatchesCard(floatStunCard, 0.30f));
        Assert.AreEqual(1.9f, bleedBoost.ComputeEffectiveValue(floatStunCard, "stunDuration", 1.5f, 0.30f), 0.001f);

        // 코스트 5단위 버림 할인: 20코에 -20%(할인 4 -> 5단위 버림 0)는 탈락, 40코에 -25%(할인 10 -> 30코)는 통과
        CardUpgradeOptionData costPct = new CardUpgradeOptionData
        {
            upgradeId = "test_cost_pct",
            tier = CardUpgradeTier.Common,
            costDiscountPercentMin = 0.20f,
            costDiscountPercentMax = 0.25f,
            costDiscountSnapUnit = 5
        };
        CardData lowCostCard = new CardData { cardName = "저코카드", cardType = "Skill", stamina = 20 };
        CardData midCostCard = new CardData { cardName = "중코카드", cardType = "Skill", stamina = 40 };
        Assert.IsFalse(costPct.MatchesCard(lowCostCard, 0.20f));
        Assert.IsTrue(costPct.MatchesCard(midCostCard, 0.25f));
        Assert.AreEqual(30, costPct.ComputeEffectiveBaseCost(midCostCard, 0.25f));
    }

    // 9. 스킬 유형별 다차원 필터(TargetType·EffectArea·행동 키워드 배제) 및 사거리·타깃 수·범위 확장 런타임 반영 검증
    [Test]
    public void CardUpgradeOptionData_SkillTypeFilters_AndSpatialTargetGetters_WorkEndToEnd()
    {
        CardUpgradeOptionData multiTargetPlusOne = new CardUpgradeOptionData
        {
            upgradeId = "rare_target_plus_1",
            tier = CardUpgradeTier.Rare,
            allowedTargetTypes = new List<string> { "MultiEnemy", "RandomEnemy" },
            minBaseTargetCount = 1,
            targetCountDelta = 1
        };

        CardUpgradeOptionData rangePlusOne = new CardUpgradeOptionData
        {
            upgradeId = "rare_range_plus_1",
            tier = CardUpgradeTier.Rare,
            allowedTargetTypes = new List<string> { "SingleEnemy", "MultiEnemy", "RandomEnemy", "AreaGround" },
            minBaseMaxDistance = 1,
            excludeDescriptionKeywords = new List<string> { "[keyword.Charge]" },
            maxDistanceDelta = 1
        };

        CardData multiCardData = new CardData
        {
            cardName = "테스트_다중저격",
            cardType = "Attack",
            targetType = "MultiEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 3,
            targetCount = 2,
            stamina = 60,
            description = "피해 {damage}"
        };
        CardData chargeSingleData = new CardData
        {
            cardName = "테스트_돌진단일",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 3,
            stamina = 60,
            description = "[keyword.Charge]. 피해 {damage}"
        };

        Assert.IsTrue(multiTargetPlusOne.MatchesCard(multiCardData), "다중 지정 카드는 타깃 수 +1 강화에 매칭되어야 합니다.");
        Assert.IsFalse(multiTargetPlusOne.MatchesCard(chargeSingleData), "단일 지정 카드는 타깃 수 +1 강화에 매칭되면 안 됩니다.");

        Assert.IsTrue(rangePlusOne.MatchesCard(multiCardData), "일반 지정형 카드는 사거리 +1 강화에 매칭되어야 합니다.");
        Assert.IsFalse(rangePlusOne.MatchesCard(chargeSingleData), "[keyword.Charge] 행동 키워드 카드는 공용 사거리 변형에서 배제되어야 합니다.");

        var pool = new Dictionary<string, CardUpgradeOptionData>
        {
            [multiTargetPlusOne.upgradeId] = multiTargetPlusOne,
            [rangePlusOne.upgradeId] = rangePlusOne
        };

        Card multiCard = new Card(multiCardData, null, null, 501);
        _createdCards.Add(multiCard);
        Assert.IsTrue(multiCard.ApplyBranchUpgrade("rare_target_plus_1", pool));
        Assert.AreEqual(3, multiCard.GetEffectiveTargetCount());

        Card clonedMulti = multiCard.Clone();
        _createdCards.Add(clonedMulti);
        Assert.AreEqual(3, clonedMulti.GetEffectiveTargetCount(), "Clone() 복제본에도 강화된 타깃 수가 유지되어야 합니다.");

        string formattedRange = CardRangeSummaryFormatter.FormatBody(
            multiCard.cardData,
            multiCard.GetEffectiveEffectAreaList(),
            multiCard.GetEffectiveMinDistance(),
            multiCard.GetEffectiveMaxDistance(),
            multiCard.GetEffectiveTargetCount());
        Assert.AreEqual("사거리 1~3 · 적 3명 지정", formattedRange);
    }

    // 10. 런 단위 한정 강화 리롤 스탯 차감(리필 없음) 및 CardMasteryUpgradePanel 리롤 재추첨 검증
    [Test]
    public void CardMasteryUpgradePanel_TryRerollChoices_ConsumesLimitedRunRerollsAndChangesChoices()
    {
        Player player = CreateTestPlayer();
        AttachTestGameSceneManager(player);

        var pool = CreateTestGenericPool();
        foreach (var kvp in pool) ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;

        CardData cardData = CreateTestBranchCardData("테스트_리롤카드");
        Card card = player.deck.AddCard(cardData);

        GameObject panelGo = Track(new GameObject("TestMasteryUpgradePanel"));
        CardMasteryUpgradePanel panel = panelGo.AddComponent<CardMasteryUpgradePanel>();
        panel.CreateUpgradeChoices(card, stageSeed: 777, guaranteeSpecialSlot: false);

        Assert.AreEqual(2, player.playerStat.RemainingUpgradeRerolls);
        Assert.IsTrue(panel.TryRerollChoices(), "1회차 리롤이 성공해야 합니다.");
        Assert.AreEqual(1, player.playerStat.RemainingUpgradeRerolls);
        Assert.IsTrue(panel.TryRerollChoices(), "2회차 리롤이 성공해야 합니다.");
        Assert.AreEqual(0, player.playerStat.RemainingUpgradeRerolls);
        Assert.IsFalse(panel.TryRerollChoices(), "기본 2회 소진 후에는 추가 보너스 없이 리롤할 수 없어야 합니다.");

        // 유물 보너스 +1 획득 시 1회 추가 리롤 가능
        player.playerStat.BonusUpgradeRerollCount += 1;
        Assert.AreEqual(1, player.playerStat.RemainingUpgradeRerolls);
        Assert.IsTrue(panel.TryRerollChoices());
        Assert.AreEqual(0, player.playerStat.RemainingUpgradeRerolls);
    }

    // 11. [139] 비파괴 미리보기 카드 생성 및 원본 무오염 검증
    [Test]
    public void CreateUpgradePreview_AppliesUpgradeNonDestructivelyAndUnbound()
    {
        CardData cardData = CreateTestBranchCardData("테스트_미리보기카드");
        cardData.stamina = 40;
        cardData.targetMinDistance = 1;
        cardData.targetMaxDistance = 2;
        cardData.targetCount = 1;
        cardData.defaultTags = new List<string> { "Exhaust" };
        cardData.description = "[cardtag.Exhaust]. 피해를 준다.";

        Card original = new Card(cardData, null, null, runtimeID: 123, bindCharacterEvents: false);
        _createdCards.Add(original);

        CardUpgradeOptionData option = new CardUpgradeOptionData
        {
            upgradeId = "preview_rare_test",
            displayName = "정밀 개량",
            tier = CardUpgradeTier.Rare,
            costDelta = -10,
            maxDistanceDelta = 1,
            targetCountDelta = 1,
            extraDraw = 1,
            removeTags = new List<string> { "Exhaust" },
            addTags = new List<string> { "Preserve" },
            valueDeltas = new Dictionary<string, float> { { "damage", 5f } }
        };

        float baseDamage = original.GetEffectiveValue("damage");
        string baseName = original.GetDisplayName();
        int baseCost = original.currentCost;

        Card preview = original.CreateUpgradePreview(new RolledUpgradeChoice(option));
        Assert.IsNotNull(preview);
        _createdCards.Add(preview);

        // 미리보기 카드에는 강화 결과(등급 별표, 코스트, 수치, 사거리/타깃 수, 태그, 설명)가 반영됨
        Assert.IsFalse(preview.IsEventBoundToCharacter, "미리보기 카드는 캐릭터 이벤트 버스에 바인딩되면 안 됩니다.");
        Assert.AreNotEqual(original.runtimeID, preview.runtimeID);
        Assert.Less(preview.runtimeID, 0);
        Assert.IsTrue(preview.IsUpgraded);
        Assert.AreEqual("★" + baseName + "+", preview.GetDisplayName());
        Assert.AreEqual(baseCost - 10, preview.currentCost);
        Assert.AreEqual(baseDamage + 5f, preview.GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual(3, preview.GetEffectiveMaxDistance());
        Assert.AreEqual(2, preview.GetEffectiveTargetCount());
        Assert.IsFalse(preview.HasTag("Exhaust"));
        Assert.IsTrue(preview.HasTag("Preserve"));
        StringAssert.DoesNotContain("[cardtag.Exhaust]", preview.GetDescription());
        StringAssert.Contains("[cardtag.Preserve]", preview.GetDescription());
        StringAssert.Contains("드로우", preview.GetDescription());

        // 원본 카드는 전혀 오염되지 않음
        Assert.IsFalse(original.IsUpgraded);
        Assert.IsTrue(original.CanUpgrade);
        Assert.AreEqual(string.Empty, original.appliedUpgradeId);
        Assert.AreEqual(baseName, original.GetDisplayName());
        Assert.AreEqual(baseCost, original.currentCost);
        Assert.AreEqual(baseDamage, original.GetEffectiveValue("damage"), 0.001f);
        Assert.AreEqual(2, original.GetEffectiveMaxDistance());
        Assert.AreEqual(1, original.GetEffectiveTargetCount());
        Assert.IsTrue(original.HasTag("Exhaust"));
        Assert.IsFalse(original.HasTag("Preserve"));

        // 미리보기 Dispose 후에도 원본 카드 정상 유지
        preview.Dispose();
        Assert.IsTrue(preview.IsDisposed);
        Assert.IsFalse(original.IsDisposed);
    }

    // 12. [139] MasteryChoice / MasteryUpgradeCanvas 수직 컬럼 배치 및 1920x1080 비겹침 검증
    [Test]
    public void MasteryUpgradePrefabs_HaveVerticalPreviewLayoutWithoutOverlap()
    {
        GameObject choicePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/MasteryChoice.prefab");
        Assert.IsNotNull(choicePrefab);
        Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(choicePrefab));

        MasteryChoiceItem item = choicePrefab.GetComponent<MasteryChoiceItem>();
        Assert.IsNotNull(item);
        Assert.IsNotNull(choicePrefab.GetComponent<CanvasGroup>());
        Assert.IsNotNull(item.CardPreviewContainer, "CardPreviewContainer 직렬화 참조가 필요합니다.");

        RectTransform choiceRoot = choicePrefab.GetComponent<RectTransform>();
        RectTransform previewRect = item.CardPreviewContainer;
        RectTransform optionBoxRect = choicePrefab.transform.Find("OptionBox") as RectTransform;
        Assert.IsNotNull(optionBoxRect);

        // 상단 미리보기 카드 영역 하단(624 - 424 = 200) > 하단 설명 박스 상단(184)
        float previewBottom = choiceRoot.rect.height - previewRect.sizeDelta.y;
        float optionBoxTop = optionBoxRect.sizeDelta.y;
        Assert.Greater(previewBottom, optionBoxTop, "카드 미리보기 영역과 하단 설명 박스가 겹칩니다.");
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(previewBottom - optionBoxTop), "카드 미리보기와 설명 박스 간격은 8px 배수여야 합니다.");

        Image rootImg = choicePrefab.GetComponent<Image>();
        Assert.IsNotNull(rootImg);
        Assert.IsTrue(rootImg.raycastTarget);
        Image boxImg = optionBoxRect.GetComponent<Image>();
        Assert.IsNotNull(boxImg);
        Assert.IsFalse(boxImg.raycastTarget);

        GameObject canvasPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Card/MasteryUpgradeCanvas.prefab");
        Assert.IsNotNull(canvasPrefab);
        Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(canvasPrefab));

        RectTransform layoutRect = canvasPrefab.transform.Find("CheckSelectCard/Layout") as RectTransform;
        RectTransform rerollRect = canvasPrefab.transform.Find("RerollButton") as RectTransform;
        RectTransform descRect = canvasPrefab.transform.Find("Description") as RectTransform;
        Assert.IsNotNull(layoutRect);
        Assert.IsNotNull(rerollRect);
        Assert.IsNotNull(descRect);

        HorizontalLayoutGroup hlg = layoutRect.GetComponent<HorizontalLayoutGroup>();
        Assert.IsNotNull(hlg);
        Assert.IsTrue(UIStyleTokens.IsGridMultiple(hlg.spacing), "Layout spacing은 8px 배수여야 합니다.");

        float totalWidth3Choices = choiceRoot.sizeDelta.x * 3f + hlg.spacing * 2f;
        Assert.Less(totalWidth3Choices, 1920f, "3열 강화 선택지가 1920 너비 안에 배치되어야 합니다.");

        float choiceCenterY = 540f + layoutRect.anchoredPosition.y;
        float choiceTopY = choiceCenterY + choiceRoot.sizeDelta.y * 0.5f;
        float choiceBottomY = choiceCenterY - choiceRoot.sizeDelta.y * 0.5f;
        float rerollTopY = rerollRect.anchoredPosition.y + rerollRect.sizeDelta.y * (1f - rerollRect.pivot.y);
        float descTopY = descRect.anchoredPosition.y + descRect.sizeDelta.y * (1f - descRect.pivot.y);

        Assert.Greater(choiceBottomY, rerollTopY, "선택지 컬럼이 하단 리롤 버튼과 겹칩니다.");
        Assert.Greater(rerollRect.anchoredPosition.y - rerollRect.sizeDelta.y * rerollRect.pivot.y, descTopY, "리롤 버튼이 하단 안내 문구와 겹칩니다.");
        Assert.Less(choiceTopY, 968f, "선택지 컬럼 상단이 TopHUD(유물 바 포함) 영역과 겹칩니다.");
    }

    // 13. [142] CardUpgradePreviewFormatter 포매팅 및 LocalizationManager 키 오버라이드 검증
    [Test]
    public void CardUpgradePreviewFormatter_FormatsDetailsAndRespectsLocalizationOverrides()
    {
        CardData cardData = CreateTestBranchCardData("테스트_포매터카드");
        cardData.stamina = 40;
        cardData.targetMinDistance = 1;
        cardData.targetMaxDistance = 2;
        cardData.targetCount = 1;
        cardData.baseValues = new Dictionary<string, float> { { "damage", 10f } };

        CardUpgradeOptionData option = new CardUpgradeOptionData
        {
            upgradeId = "fmt_test",
            displayName = "테스트 강화",
            description = "피해 +{percent}%",
            tier = CardUpgradeTier.Common,
            dynamicPercentMin = 0.2f,
            dynamicPercentMax = 0.4f,
            dynamicPercentStep = 0.1f,
            percentTargetKeys = new List<string> { "damage" },
            costDelta = -5,
            maxDistanceDelta = 1,
            targetCountDelta = 1,
            valueDeltas = new Dictionary<string, float> { { "bleed", 2f } }
        };

        Assert.AreEqual(string.Empty, CardUpgradePreviewFormatter.BuildPreviewDescription(null, cardData));
        Assert.AreEqual("피해 +30%", CardUpgradePreviewFormatter.BuildPreviewDescription(option, null, 0.3f));

        string defaultResult = CardUpgradePreviewFormatter.BuildPreviewDescription(option, cardData, 0.3f);
        StringAssert.Contains("피해 +30%", defaultResult);
        StringAssert.Contains("코스트 40 → 35", defaultResult);
        StringAssert.Contains("피해 10 → 13", defaultResult);
        StringAssert.Contains("출혈 +2", defaultResult);
        StringAssert.Contains("사거리 2 → 3", defaultResult);
        StringAssert.Contains("대상 수 1 → 2", defaultResult);
        Assert.AreEqual("피해", CardUpgradePreviewFormatter.GetLocalizedStatLabel("damage"));

        string tempModDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "p109_loc_test_" + System.Guid.NewGuid().ToString("N"));
        string locDir = System.IO.Path.Combine(tempModDir, "YAML", "Localization");
        string previousLang = LocalizationManager.CurrentLanguage;
        try
        {
            System.IO.Directory.CreateDirectory(locDir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(locDir, "en.yaml"),
                "stat.damage: DMG\nstat.bleed: BLD\nupgrade.preview.cost: Cost\nupgrade.preview.range: Range\nupgrade.preview.targetCount: Targets\n",
                new System.Text.UTF8Encoding(false));

            LocalizationManager.LoadFromModDirectory(tempModDir);
            LocalizationManager.CurrentLanguage = "en";

            Assert.AreEqual("DMG", CardUpgradePreviewFormatter.GetLocalizedStatLabel("damage"));
            string localizedResult = CardUpgradePreviewFormatter.BuildPreviewDescription(option, cardData, 0.3f);
            StringAssert.Contains("Cost 40 → 35", localizedResult);
            StringAssert.Contains("DMG 10 → 13", localizedResult);
            StringAssert.Contains("BLD +2", localizedResult);
            StringAssert.Contains("Range 2 → 3", localizedResult);
            StringAssert.Contains("Targets 1 → 2", localizedResult);
        }
        finally
        {
            LocalizationManager.CurrentLanguage = previousLang;
            LocalizationManager.Clear();
            if (System.IO.Directory.Exists(tempModDir))
            {
                System.IO.Directory.Delete(tempModDir, recursive: true);
            }
        }
    }

    // 14. [146] 동일 upgradeId라도 버림(floor) 후 최종 표시 수치가 다르면 상시 중복 허용, 동일하면 차단 및 결정론 일관성 검증
    [Test]
    public void Card_RollBranchUpgradeChoices_AllowsSameModuleWithDistinctFlooredValues_AndBlocksSameFlooredValues()
    {
        CardData dmg9Data = new CardData
        {
            cardName = "테스트_피해9",
            displayName = "테스트_피해9",
            cardType = "Attack",
            targetType = "Directional",
            stamina = 40,
            description = "피해 {damage}",
            baseValues = new Dictionary<string, float> { { "damage", 9f } }
        };
        Card dmg9Card = new Card(dmg9Data, null, null, 601);
        _createdCards.Add(dmg9Card);

        // Case 1: 9 * {1.25, 1.30, 1.35, 1.40, 1.45} -> 버림 후 {11, 11, 12, 12, 13} -> 고유 3종(11, 12, 13) 동시 출현 허용
        var multiOutcomePool = new Dictionary<string, CardUpgradeOptionData>
        {
            ["generic_damage_boost"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_damage_boost",
                displayName = "위력 연마",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack" },
                requiredValueKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.45f,
                dynamicPercentStep = 0.05f,
                percentTargetKeys = new List<string> { "damage" }
            }
        };

        List<RolledUpgradeChoice> rollA = Card.RollBranchUpgradeChoices(
            dmg9Card, stageSeed: 2026, choiceCount: 3, rerollSalt: 1, genericPoolOverride: multiOutcomePool);
        List<RolledUpgradeChoice> rollB = Card.RollBranchUpgradeChoices(
            dmg9Card, stageSeed: 2026, choiceCount: 3, rerollSalt: 1, genericPoolOverride: multiOutcomePool);

        Assert.AreEqual(3, rollA.Count, "동일 upgradeId라도 최종 표시 정수가 다르면 3택에 함께 등장해야 합니다.");
        Assert.AreEqual(3, rollB.Count);

        HashSet<int> finalDamages = new HashSet<int>();
        for (int i = 0; i < 3; i++)
        {
            Assert.AreEqual("generic_damage_boost", rollA[i].UpgradeId);
            Assert.AreEqual(rollA[i].UpgradeId, rollB[i].UpgradeId, "동일 stageSeed·rerollSalt에서 선택지 ID 순서가 동일해야 합니다.");
            Assert.AreEqual(rollA[i].rolledRatio, rollB[i].rolledRatio, 0.0001f, "동일 stageSeed·rerollSalt에서 배율 순서가 동일해야 합니다.");
            int effDmg = Mathf.RoundToInt(rollA[i].option.ComputeEffectiveValue(dmg9Data, "damage", 9f, rollA[i].rolledRatio));
            finalDamages.Add(effDmg);
        }
        CollectionAssert.AreEquivalent(new[] { 11, 12, 13 }, finalDamages);

        // 대표 배율은 동일 정수 그룹의 최저 배율(0.25, 0.35, 0.45)로 정규화됨
        List<float> ratios = rollA.ConvertAll(c => c.rolledRatio);
        ratios.Sort();
        Assert.AreEqual(0.25f, ratios[0], 0.0001f);
        Assert.AreEqual(0.35f, ratios[1], 0.0001f);
        Assert.AreEqual(0.45f, ratios[2], 0.0001f);

        // Case 2: 9 * 1.25 = 11, 9 * 1.30 = 11 -> 버림 후 동일 정수 11이므로 중복 차단(1개만 출현)
        var sameFloorPool = new Dictionary<string, CardUpgradeOptionData>
        {
            ["generic_damage_boost"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_damage_boost",
                displayName = "위력 연마",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack" },
                requiredValueKeys = new List<string> { "damage" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.30f,
                dynamicPercentStep = 0.05f,
                percentTargetKeys = new List<string> { "damage" }
            }
        };

        List<RolledUpgradeChoice> sameFloorRoll = Card.RollBranchUpgradeChoices(
            dmg9Card, stageSeed: 2026, choiceCount: 3, rerollSalt: 0, genericPoolOverride: sameFloorPool);
        Assert.AreEqual(1, sameFloorRoll.Count, "버림 후 최종 표시 정수가 동일하면 중복 등장하면 안 됩니다.");
        Assert.AreEqual(0.25f, sameFloorRoll[0].rolledRatio, 0.0001f);

        // Case 3: 동적 코스트 할인(40코스트, 15/20/25%, 5단위 버림 -> 35/35/30) -> 고유 2종(35, 30)만 출현
        var costDiscountPool = new Dictionary<string, CardUpgradeOptionData>
        {
            ["generic_cost_minus_10"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_cost_minus_10",
                displayName = "경량화",
                tier = CardUpgradeTier.Common,
                allowedCardTypes = new List<string> { "Attack" },
                costDiscountPercentMin = 0.15f,
                costDiscountPercentMax = 0.25f,
                costDiscountSnapUnit = 5,
                costDiscountPercentStep = 0.05f
            }
        };

        List<RolledUpgradeChoice> costRoll = Card.RollBranchUpgradeChoices(
            dmg9Card, stageSeed: 2026, choiceCount: 3, rerollSalt: 0, genericPoolOverride: costDiscountPool);
        Assert.AreEqual(2, costRoll.Count, "코스트 5단위 버림 후 35(15%/20%)는 1개로 병합되고 30(25%)과 함께 2개 출현해야 합니다.");
        HashSet<int> finalCosts = new HashSet<int>();
        for (int i = 0; i < costRoll.Count; i++)
        {
            finalCosts.Add(costRoll[i].option.ComputeEffectiveBaseCost(dmg9Data, costRoll[i].rolledRatio));
        }
        CollectionAssert.AreEquivalent(new[] { 30, 35 }, finalCosts);

        // Case 4: 원래 소수(float) 수치(stunDuration = 1.5 -> 25%: 1.8, 30%: 1.9)는 0.1 버림 후 서로 다른 값으로 공존 허용
        CardData stunData = new CardData
        {
            cardName = "테스트_기절15",
            displayName = "테스트_기절15",
            cardType = "Attack",
            stamina = 40,
            baseValues = new Dictionary<string, float> { { "stunDuration", 1.5f } }
        };
        Card stunCard = new Card(stunData, null, null, 602);
        _createdCards.Add(stunCard);
        var floatPool = new Dictionary<string, CardUpgradeOptionData>
        {
            ["generic_debuff_boost"] = new CardUpgradeOptionData
            {
                upgradeId = "generic_debuff_boost",
                tier = CardUpgradeTier.Common,
                requiredValueKeys = new List<string> { "stunDuration" },
                dynamicPercentMin = 0.25f,
                dynamicPercentMax = 0.30f,
                dynamicPercentStep = 0.05f,
                percentTargetKeys = new List<string> { "stunDuration" }
            }
        };
        List<RolledUpgradeChoice> floatRoll = Card.RollBranchUpgradeChoices(
            stunCard, stageSeed: 2026, choiceCount: 3, rerollSalt: 0, genericPoolOverride: floatPool);
        Assert.AreEqual(2, floatRoll.Count, "원래 float 수치의 0.1 버림 결과가 다르면 함께 등장할 수 있어야 합니다.");
    }

    [Test]
    public void SaveAndRestore_PreservesCardRuntimeIdAndUpgradeSeedAfterCardRemoval()
    {
        ModLoader.Instance.CardUpgradeDatabase.Clear();
        var pool = CreateTestGenericPool();
        foreach (var kvp in pool) ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;

        CardData data = CreateTestBranchCardData("테스트_시드불변베기");
        ModLoader.Instance.CardDatabase[data.cardName] = data;

        Player sourcePlayer = CreateTestPlayer(initialGold: 100);
        AttachTestGameSceneManager(sourcePlayer);

        Card card0 = sourcePlayer.deck.AddCard(data); // runtimeID 0
        Card card1 = sourcePlayer.deck.AddCard(data); // runtimeID 1
        Card card2 = sourcePlayer.deck.AddCard(data); // runtimeID 2
        Assert.AreEqual(0, card0.runtimeID);
        Assert.AreEqual(1, card1.runtimeID);
        Assert.AreEqual(2, card2.runtimeID);

        // 첫 번째 카드 제거 후 저장 -> 남은 카드(runtimeID 1, 2)의 강화 시드가 밀리지 않아야 함
        sourcePlayer.deck.RemoveCard(card0.runtimeID);
        Assert.AreEqual(2, sourcePlayer.deck.CardCount);

        const int stageSeed = 424242;
        List<RolledUpgradeChoice> beforeChoices = Card.RollBranchUpgradeChoices(card1, stageSeed, choiceCount: 3, rerollSalt: 0);
        Assert.IsNotEmpty(beforeChoices);

        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.AreEqual(RunSaveData.CurrentVersion, loaded.version);
        Assert.AreEqual(1, loaded.playerDeckCards[0].runtimeId);
        Assert.AreEqual(2, loaded.playerDeckCards[1].runtimeId);

        Player restoredPlayer = CreateTestPlayer(initialGold: 0);
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);

        Assert.AreEqual(2, restoredPlayer.deck.CardCount);
        Card restoredCard1 = restoredPlayer.deck.GetCards()[0];
        Card restoredCard2 = restoredPlayer.deck.GetCards()[1];
        Assert.AreEqual(1, restoredCard1.runtimeID);
        Assert.AreEqual(2, restoredCard2.runtimeID);
        Assert.GreaterOrEqual(restoredPlayer.deck.NextRuntimeID, 3);

        // 복원 후 새로 추가한 카드는 기존 ID와 충돌하지 않고 3번을 부여받아야 함
        Card newlyAdded = restoredPlayer.deck.AddCard(data);
        Assert.AreEqual(3, newlyAdded.runtimeID);

        List<RolledUpgradeChoice> afterChoices = Card.RollBranchUpgradeChoices(restoredCard1, stageSeed, choiceCount: 3, rerollSalt: 0);
        Assert.AreEqual(beforeChoices.Count, afterChoices.Count);
        for (int i = 0; i < beforeChoices.Count; i++)
        {
            Assert.AreEqual(beforeChoices[i].option.upgradeId, afterChoices[i].option.upgradeId);
            Assert.AreEqual(beforeChoices[i].rolledRatio, afterChoices[i].rolledRatio, 0.0001f);
        }
    }

    [Test]
    public void CoreCardUpgrades_CostReductionAndLowCostFlowRecovery_MatchTwelveScaleRules()
    {
        string upgradeDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "CardUpgrades");
        IDeserializer deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();

        CardUpgradeOptionData light = deserializer.Deserialize<CardUpgradeOptionData>(
            File.ReadAllText(Path.Combine(upgradeDir, "generic_cost_minus_10.yaml")));
        CardUpgradeOptionData extremeLight = deserializer.Deserialize<CardUpgradeOptionData>(
            File.ReadAllText(Path.Combine(upgradeDir, "rare_cost_minus_20.yaml")));
        CardUpgradeOptionData flowRecovery = deserializer.Deserialize<CardUpgradeOptionData>(
            File.ReadAllText(Path.Combine(upgradeDir, "generic_flow_recovery.yaml")));

        Assert.IsNotNull(light);
        Assert.IsNotNull(extremeLight);
        Assert.IsNotNull(flowRecovery);

        Assert.AreEqual(-1, light.costDelta);
        Assert.AreEqual(3, light.minCost);
        Assert.IsFalse(light.UsesDynamicCostDiscount);

        Assert.AreEqual(-2, extremeLight.costDelta);
        Assert.AreEqual(4, extremeLight.minCost);
        Assert.AreEqual(CardUpgradeTier.Unique, extremeLight.tier);
        Assert.IsFalse(extremeLight.UsesDynamicCostDiscount);

        Assert.AreEqual(2, flowRecovery.maxCost);
        Assert.AreEqual(1, flowRecovery.extraStamina);

        CardData cost2Card = new CardData { cardName = "TestCost2", cardType = "Attack", stamina = 2 };
        CardData cost3Card = new CardData { cardName = "TestCost3", cardType = "Attack", stamina = 3 };
        CardData cost4Card = new CardData { cardName = "TestCost4", cardType = "Attack", stamina = 4 };

        Assert.IsFalse(light.MatchesCard(cost2Card));
        Assert.IsTrue(light.MatchesCard(cost3Card));
        Assert.AreEqual(2, light.ComputeEffectiveBaseCost(cost3Card));

        Assert.IsFalse(extremeLight.MatchesCard(cost3Card));
        Assert.IsTrue(extremeLight.MatchesCard(cost4Card));
        Assert.AreEqual(2, extremeLight.ComputeEffectiveBaseCost(cost4Card));

        Assert.IsTrue(flowRecovery.MatchesCard(cost2Card));
        Assert.IsFalse(flowRecovery.MatchesCard(cost3Card));
    }

    // [190] card_upgrade_rates.yaml Core 로드, 유저 모드 부분 프로필 오버라이드, UpgradeChoiceCountBonus 합산, 격리 폴백 검증
    [Test]
    public void CardUpgradeRatesYaml_CoreLoad_UserPartialOverride_ChoiceBonus_AndFallback()
    {
        // 1. Core YAML 로드 확인 (forge 78/8/11/3, altar 30/15/35/20, choiceCount 3)
        string coreBalanceDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Balance");
        ModLoader.Instance.CardUpgradeRateTable.profiles.Clear();
        ModLoader.Instance.LoadCardUpgradeRatesFromPath(coreBalanceDir);

        Assert.IsTrue(ModLoader.Instance.CardUpgradeRateTable.TryGetProfile("forge", out var forge));
        Assert.AreEqual(3, forge.choiceCount);
        Assert.IsTrue(forge.TryResolveProbabilities(out float fCom, out float fCombo, out float fRare, out float fUniq));
        Assert.AreEqual(0.78f, fCom, 0.0001f);
        Assert.AreEqual(0.08f, fCombo, 0.0001f);
        Assert.AreEqual(0.11f, fRare, 0.0001f);
        Assert.AreEqual(0.03f, fUniq, 0.0001f);

        Assert.IsTrue(ModLoader.Instance.CardUpgradeRateTable.TryGetProfile("altar", out var altar));
        Assert.AreEqual(3, altar.choiceCount);
        Assert.IsTrue(altar.TryResolveProbabilities(out float aCom, out float aCombo, out float aRare, out float aUniq));
        Assert.AreEqual(0.30f, aCom, 0.0001f);
        Assert.AreEqual(0.15f, aCombo, 0.0001f);
        Assert.AreEqual(0.35f, aRare, 0.0001f);
        Assert.AreEqual(0.20f, aUniq, 0.0001f);

        // 2. 유저 모드에서 forge만 오버라이드 시 altar 보존 및 추첨 확률/선택지 수 반영 검증
        string tempModDir = Path.Combine(Path.GetTempPath(), "p109_rates_test_" + Guid.NewGuid().ToString("N"));
        string tempBalanceDir = Path.Combine(tempModDir, "YAML", "Balance");
        try
        {
            Directory.CreateDirectory(tempBalanceDir);
            File.WriteAllText(
                Path.Combine(tempBalanceDir, "card_upgrade_rates.yaml"),
                "profiles:\n  forge:\n    choiceCount: 4\n    commonWeight: 0\n    rareWeight: 0\n    uniqueWeight: 100\n",
                new System.Text.UTF8Encoding(false));

            ModLoader.Instance.LoadCardUpgradeRatesFromPath(tempBalanceDir);

            Assert.AreEqual(4, Card.ResolveUpgradeChoiceCount(isHighTierAltar: false), "유저 모드 forge choiceCount가 반영되어야 합니다.");
            Assert.AreEqual(3, Card.ResolveUpgradeChoiceCount(isHighTierAltar: true), "오버라이드되지 않은 altar 프로필은 유지되어야 합니다.");

            var pool = CreateTestGenericPool();
            CardData cardData = CreateTestBranchCardData("테스트_확률오버라이드", withSpecialBranch: true, stamina: 60);
            Card card = new Card(cardData, null, null, 901);
            _createdCards.Add(card);

            List<RolledUpgradeChoice> forgeRoll = Card.RollBranchUpgradeChoices(
                card, stageSeed: 12345, isHighTierAltar: false, choiceCount: 2, genericPoolOverride: pool);
            Assert.AreEqual(2, forgeRoll.Count);
            Assert.AreEqual(CardUpgradeTier.Unique, forgeRoll[0].Tier, "forge uniqueWeight 100% 오버라이드가 반영되어야 합니다.");
            Assert.AreEqual(CardUpgradeTier.Unique, forgeRoll[1].Tier, "forge uniqueWeight 100% 오버라이드가 반영되어야 합니다.");

            // 3. PlayerStat.UpgradeChoiceCountBonus 기본 0, ResetSessionDefaults 시 0 초기화, CardMasteryUpgradePanel 합산 확인
            Player player = CreateTestPlayer();
            AttachTestGameSceneManager(player);
            Assert.AreEqual(0, player.playerStat.UpgradeChoiceCountBonus);
            player.playerStat.UpgradeChoiceCountBonus = 2;
            Assert.AreEqual(6, Card.ResolveUpgradeChoiceCount(isHighTierAltar: false) + player.playerStat.UpgradeChoiceCountBonus);
            player.playerStat.ResetSessionDefaults();
            Assert.AreEqual(0, player.playerStat.UpgradeChoiceCountBonus);

            // 4. 빈 프로필 시 단위 테스트 격리 폴백(3개) 동작
            ModLoader.Instance.CardUpgradeRateTable.profiles.Clear();
            Assert.AreEqual(3, Card.ResolveUpgradeChoiceCount(isHighTierAltar: false));
            Assert.AreEqual(3, Card.ResolveUpgradeChoiceCount(isHighTierAltar: true));
            List<RolledUpgradeChoice> fallbackRoll = Card.RollBranchUpgradeChoices(
                card, stageSeed: 12345, isHighTierAltar: false, choiceCount: 3, genericPoolOverride: pool);
            Assert.AreEqual(3, fallbackRoll.Count);
        }
        finally
        {
            if (Directory.Exists(tempModDir))
            {
                Directory.Delete(tempModDir, recursive: true);
            }
        }
    }

    // [191] unique_duplicate.yaml 필터(Starter/Power/Echo/Exhaust 허용, Unplayable/Curse/Status 차단) 및 복제 적용·이중 강화 차단
    [Test]
    public void UniqueDuplicate_YamlFilterAndDeckApplication_CreatesIndependentNonUpgradableCopy()
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "CardUpgrades", "unique_duplicate.yaml");
        Assert.IsTrue(File.Exists(yamlPath), "unique_duplicate.yaml이 존재해야 합니다.");

        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        CardUpgradeOptionData dupOption = strictDeserializer.Deserialize<CardUpgradeOptionData>(File.ReadAllText(yamlPath));

        Assert.IsNotNull(dupOption);
        Assert.AreEqual("unique_duplicate", dupOption.upgradeId);
        Assert.AreEqual("복제", dupOption.displayName);
        Assert.AreEqual(CardUpgradeTier.Unique, dupOption.tier);
        Assert.AreEqual(1.0f, dupOption.weight, 0.0001f);
        Assert.IsTrue(dupOption.duplicateCard);

        // 필터 검증: Starter/Power/Echo/Exhaust 허용, Unplayable/Curse/Status 제외
        CardData starterCard = new CardData { cardName = "T_Starter", cardType = "Attack", obtainSource = ItemObtainSource.Starter, stamina = 2 };
        CardData powerCard = new CardData { cardName = "T_Power", cardType = "Power", stamina = 4 };
        CardData echoCard = new CardData { cardName = "T_Echo", cardType = "Skill", stamina = 3, defaultTags = new List<string> { "Echo" } };
        CardData exhaustCard = new CardData { cardName = "T_Exhaust", cardType = "Skill", stamina = 2, defaultTags = new List<string> { "Exhaust" } };
        CardData unplayableCard = new CardData { cardName = "T_Unplayable", cardType = "Skill", stamina = 0, defaultTags = new List<string> { "Unplayable" } };
        CardData curseCard = new CardData { cardName = "T_Curse", cardType = "Curse", stamina = 0 };
        CardData statusCard = new CardData { cardName = "T_Status", cardType = "Status", stamina = 2 };

        Assert.IsTrue(dupOption.MatchesCard(starterCard), "Starter 카드는 복제 허용되어야 합니다.");
        Assert.IsTrue(dupOption.MatchesCard(powerCard), "Power 카드는 복제 허용되어야 합니다.");
        Assert.IsTrue(dupOption.MatchesCard(echoCard), "Echo 카드는 복제 허용되어야 합니다.");
        Assert.IsTrue(dupOption.MatchesCard(exhaustCard), "Exhaust 카드는 복제 허용되어야 합니다.");
        Assert.IsFalse(dupOption.MatchesCard(unplayableCard), "Unplayable 카드는 복제 대상에서 제외되어야 합니다.");
        Assert.IsFalse(dupOption.MatchesCard(curseCard), "Curse 카드는 복제 대상에서 제외되어야 합니다.");
        Assert.IsFalse(dupOption.MatchesCard(statusCard), "Status 카드는 복제 대상에서 제외되어야 합니다.");

        // 덱 복제 적용: 원본 + 양수 순차 runtimeID 복제본 생성, 양쪽 모두 재강화 불가
        ModLoader.Instance.CardUpgradeDatabase[dupOption.upgradeId] = dupOption;
        ModLoader.Instance.CardDatabase[exhaustCard.cardName] = exhaustCard;

        Player player = CreateTestPlayer();
        Card original = player.deck.AddCard(exhaustCard);
        int origId = original.runtimeID;
        Assert.GreaterOrEqual(origId, 0);

        // 비파괴 미리보기는 마스터 덱을 변경하지 않아야 함
        Card preview = original.CreateUpgradePreview(new RolledUpgradeChoice(dupOption));
        Assert.IsNotNull(preview);
        _createdCards.Add(preview);
        Assert.AreEqual(1, player.deck.CardCount, "CreateUpgradePreview는 덱에 복제본을 추가하면 안 됩니다.");

        Assert.IsTrue(player.deck.UpgradeCard(original, "unique_duplicate"));
        Assert.AreEqual(2, player.deck.CardCount, "복제 강화 적용 후 덱 카드 수는 2장이어야 합니다.");

        Card copy = player.deck.GetCards()[1];
        Assert.AreNotEqual(origId, copy.runtimeID);
        Assert.GreaterOrEqual(copy.runtimeID, 0, "복제본 runtimeID는 PlayerDeck 양수 순차 ID로 발급되어야 합니다.");
        Assert.Greater(player.deck.NextRuntimeID, Mathf.Max(origId, copy.runtimeID));

        Assert.IsTrue(original.IsUpgraded);
        Assert.IsFalse(original.CanUpgrade);
        Assert.AreEqual("unique_duplicate", original.appliedUpgradeId);
        Assert.IsTrue(copy.IsUpgraded);
        Assert.IsFalse(copy.CanUpgrade);
        Assert.AreEqual("unique_duplicate", copy.appliedUpgradeId);
        Assert.AreEqual(original.currentCost, copy.currentCost);
        Assert.IsTrue(copy.HasTag("Exhaust"), "원본의 기본 태그가 복제본에도 동일하게 유지되어야 합니다.");

        // 양쪽 모두 재강화 거부
        Assert.IsFalse(player.deck.UpgradeCard(original, "unique_duplicate"));
        Assert.IsFalse(player.deck.UpgradeCard(copy, "unique_duplicate"));
        Assert.AreEqual(2, player.deck.CardCount);
    }

    // [191] 세이브/로드 왕복 후에도 원본과 복제본이 상이한 양수 runtimeID 및 강화 불가 상태를 유지
    [Test]
    public void UniqueDuplicate_SaveAndLoadRoundtrip_PreservesDistinctRuntimeIdsWithoutReDuplicating()
    {
        string yamlPath = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "CardUpgrades", "unique_duplicate.yaml");
        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        CardUpgradeOptionData dupOption = strictDeserializer.Deserialize<CardUpgradeOptionData>(File.ReadAllText(yamlPath));
        ModLoader.Instance.CardUpgradeDatabase[dupOption.upgradeId] = dupOption;

        CardData cardData = CreateTestBranchCardData("테스트_복제세이브카드", withSpecialBranch: false, stamina: 3);
        ModLoader.Instance.CardDatabase[cardData.cardName] = cardData;

        Player sourcePlayer = CreateTestPlayer();
        AttachTestGameSceneManager(sourcePlayer);
        Card original = sourcePlayer.deck.AddCard(cardData);
        Assert.IsTrue(sourcePlayer.deck.UpgradeCard(original, "unique_duplicate"));
        Assert.AreEqual(2, sourcePlayer.deck.CardCount);

        int id0 = sourcePlayer.deck.GetCards()[0].runtimeID;
        int id1 = sourcePlayer.deck.GetCards()[1].runtimeID;
        Assert.AreNotEqual(id0, id1);

        Assert.IsTrue(SaveSystem.TrySaveGame(null, TestSaveSlot));
        Assert.IsTrue(SaveSystem.TryLoadGameData(TestSaveSlot, out RunSaveData loaded, forceReload: true));
        Assert.AreEqual(2, loaded.playerDeckCards.Count);

        Player restoredPlayer = CreateTestPlayer();
        SaveSystem.RestorePlayerData(loaded, restoredPlayer);
        Assert.AreEqual(2, restoredPlayer.deck.CardCount);

        Card r0 = restoredPlayer.deck.GetCards()[0];
        Card r1 = restoredPlayer.deck.GetCards()[1];
        Assert.AreEqual(id0, r0.runtimeID);
        Assert.AreEqual(id1, r1.runtimeID);
        Assert.Greater(restoredPlayer.deck.NextRuntimeID, Mathf.Max(id0, id1));
        Assert.IsTrue(r0.IsUpgraded && !r0.CanUpgrade && r0.appliedUpgradeId == "unique_duplicate");
        Assert.IsTrue(r1.IsUpgraded && !r1.CanUpgrade && r1.appliedUpgradeId == "unique_duplicate");
    }

    // [191] CardUpgradePreviewFormatter 및 MasteryChoiceItem에서 '×2 (복제·강화 불가)' 문구 및 배지 표시 검증
    [Test]
    public void UniqueDuplicate_PreviewFormatterAndMasteryChoiceItem_ShowDuplicateSummaryAndBadge()
    {
        CardUpgradeOptionData dupOption = new CardUpgradeOptionData
        {
            upgradeId = "unique_duplicate",
            displayName = "복제",
            description = "이 카드를 1장 복제하여 덱에 추가합니다.",
            tier = CardUpgradeTier.Unique,
            weight = 1.0f,
            excludeTags = new List<string> { "Unplayable" },
            duplicateCard = true
        };
        CardData cardData = CreateTestBranchCardData("테스트_복제미리보기", withSpecialBranch: false, stamina: 2);

        string previewWithCard = CardUpgradePreviewFormatter.BuildPreviewDescription(dupOption, cardData);
        StringAssert.Contains("×2 (복제·강화 불가)", previewWithCard);
        string previewWithoutCard = CardUpgradePreviewFormatter.BuildPreviewDescription(dupOption, null);
        StringAssert.Contains("×2 (복제·강화 불가)", previewWithoutCard);

        GameObject itemGo = Track(new GameObject("TestMasteryChoiceItem_Dup"));
        MasteryChoiceItem item = itemGo.AddComponent<MasteryChoiceItem>();

        GameObject nameGo = Track(new GameObject("NameText"));
        nameGo.transform.SetParent(itemGo.transform, false);
        TextMeshProUGUI nameTmp = nameGo.AddComponent<TextMeshProUGUI>();

        GameObject descGo = Track(new GameObject("DescText"));
        descGo.transform.SetParent(itemGo.transform, false);
        TextMeshProUGUI descTmp = descGo.AddComponent<TextMeshProUGUI>();

        typeof(MasteryChoiceItem).GetField("nameText", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(item, nameTmp);
        typeof(MasteryChoiceItem).GetField("descriptionText", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(item, descTmp);

        Card card = new Card(cardData, null, null, 950, bindCharacterEvents: false);
        _createdCards.Add(card);

        item.SetUpgradeChoice(card, new RolledUpgradeChoice(dupOption));
        StringAssert.Contains("×2", nameTmp.text);
        StringAssert.Contains("×2 (복제·강화 불가)", descTmp.text);
    }

    // [200] 스태미나 가속/템포형 강화 2종(가속 각인·과충전) 필터 및 미리보기 포매팅('초마다 1 회복' 미사용) 검증
    [Test]
    public void CoreCardUpgrades_StaminaTempoOptions_FilterAndPreviewFormatting()
    {
        string upgradeDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "CardUpgrades");
        string cardsDir = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Cards");
        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        CardUpgradeOptionData steelBreathOpt = strictDeserializer.Deserialize<CardUpgradeOptionData>(
            File.ReadAllText(Path.Combine(upgradeDir, "common_tempo_steel_breath.yaml")));
        CardUpgradeOptionData overchargeOpt = strictDeserializer.Deserialize<CardUpgradeOptionData>(
            File.ReadAllText(Path.Combine(upgradeDir, "rare_stamina_overcharge.yaml")));

        Assert.IsNotNull(steelBreathOpt);
        Assert.AreEqual("common_tempo_steel_breath", steelBreathOpt.upgradeId);
        Assert.AreEqual(CardUpgradeTier.Common, steelBreathOpt.tier);
        Assert.IsNotNull(steelBreathOpt.extraEffect);
        Assert.AreEqual("SteelBreath", steelBreathOpt.extraEffect.effectId);
        Assert.AreEqual(2.0f, steelBreathOpt.extraEffect.duration, 0.001f);

        Assert.IsNotNull(overchargeOpt);
        Assert.AreEqual("rare_stamina_overcharge", overchargeOpt.upgradeId);
        Assert.AreEqual(CardUpgradeTier.Rare, overchargeOpt.tier);
        Assert.IsNotNull(overchargeOpt.extraStatModifiers);
        Assert.AreEqual(2, overchargeOpt.extraStatModifiers.Count);
        Assert.AreEqual("UntilNextTurnStart", overchargeOpt.extraStatModifiers[0].lifetime);
        Assert.AreEqual(0f, overchargeOpt.extraStatModifiers[0].duration, 0.0001f);
        Assert.AreEqual(2f, overchargeOpt.extraStatModifiers[0].value, 0.0001f);
        Assert.AreEqual("UntilNextTurnStart", overchargeOpt.extraStatModifiers[1].lifetime);
        Assert.AreEqual(0f, overchargeOpt.extraStatModifiers[1].duration, 0.0001f);
        Assert.AreEqual(0.25f, overchargeOpt.extraStatModifiers[1].value, 0.0001f);

        // 필터 검증: Attack/Skill/Power(minCost 1) 허용, 기동 카드 3종 허용, 0코·Echo·Unplayable·Curse·Status 차단
        CardData attack1 = new CardData { cardName = "T_Atk1", cardType = "Attack", stamina = 1 };
        CardData skill2 = new CardData { cardName = "T_Skl2", cardType = "Skill", stamina = 2 };
        CardData power3 = new CardData { cardName = "T_Pwr3", cardType = "Power", stamina = 3 };
        CardData zeroCost = new CardData { cardName = "T_Zero", cardType = "Skill", stamina = 0 };
        CardData echoCard = new CardData { cardName = "T_Echo", cardType = "Attack", stamina = 2, defaultTags = new List<string> { "Echo" } };
        CardData unplayableCard = new CardData { cardName = "T_Unplay", cardType = "Skill", stamina = 1, defaultTags = new List<string> { "Unplayable" } };
        CardData curseCard = new CardData { cardName = "T_Curse", cardType = "Curse", stamina = 1 };
        CardData statusCard = new CardData { cardName = "T_Status", cardType = "Status", stamina = 1 };

        CardUpgradeOptionData[] options = { steelBreathOpt, overchargeOpt };
        for (int i = 0; i < options.Length; i++)
        {
            CardUpgradeOptionData opt = options[i];
            Assert.IsTrue(opt.MatchesCard(attack1), $"{opt.upgradeId}: Attack(1코) 허용");
            Assert.IsTrue(opt.MatchesCard(skill2), $"{opt.upgradeId}: Skill(2코) 허용");
            Assert.IsTrue(opt.MatchesCard(power3), $"{opt.upgradeId}: Power(3코) 허용");
            Assert.IsFalse(opt.MatchesCard(zeroCost), $"{opt.upgradeId}: 0코 제외");
            Assert.IsFalse(opt.MatchesCard(echoCard), $"{opt.upgradeId}: Echo 제외");
            Assert.IsFalse(opt.MatchesCard(unplayableCard), $"{opt.upgradeId}: Unplayable 제외");
            Assert.IsFalse(opt.MatchesCard(curseCard), $"{opt.upgradeId}: Curse 제외");
            Assert.IsFalse(opt.MatchesCard(statusCard), $"{opt.upgradeId}: Status 제외");

            // [199] 기동 카드 3종은 이동 단가 할인 축으로 역할이 다르며 minCost 1+ 조건 충족
            string[] mobilityFiles = { "전술 스텝.yaml", "측면 기동.yaml", "경보.yaml" };
            for (int m = 0; m < mobilityFiles.Length; m++)
            {
                CardData mobData = strictDeserializer.Deserialize<CardData>(
                    File.ReadAllText(Path.Combine(cardsDir, mobilityFiles[m])));
                Assert.IsTrue(opt.MatchesCard(mobData), $"{opt.upgradeId}: 기동 카드 '{mobData.cardName}' 매칭 허용");
            }
        }

        // 미리보기 및 카드 설명 포매팅 검증 ('초마다 1 회복' 표기 금지 준수)
        var backupEffects = new Dictionary<string, EffectData>(ModLoader.Instance.EffectDatabase);
        string prevLang = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.LoadFromModDirectory(Path.Combine(Application.streamingAssetsPath, "Mods", "Core"));
            LocalizationManager.CurrentLanguage = "ko";
            EffectData steelBreathData = strictDeserializer.Deserialize<EffectData>(
                File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML", "Effects", "SteelBreath.yaml")));
            ModLoader.Instance.EffectDatabase[steelBreathData.effectName] = steelBreathData;

            string sbPreview = CardUpgradePreviewFormatter.BuildPreviewDescription(steelBreathOpt, attack1);
            string ocPreview = CardUpgradePreviewFormatter.BuildPreviewDescription(overchargeOpt, attack1);
            StringAssert.Contains("강철의 호흡", sbPreview);
            StringAssert.Contains("2초", sbPreview);
            StringAssert.DoesNotContain("초마다 1 회복", sbPreview);

            StringAssert.Contains("최대 스태미나 +2", ocPreview);
            StringAssert.Contains("스태미나 회복 속도 +25%", ocPreview);
            StringAssert.DoesNotContain("4초", ocPreview);
            StringAssert.DoesNotContain("초마다 1 회복", ocPreview);

            var pool = new Dictionary<string, CardUpgradeOptionData>
            {
                [steelBreathOpt.upgradeId] = steelBreathOpt,
                [overchargeOpt.upgradeId] = overchargeOpt
            };

            Card cardSb = new Card(attack1, null, null, 960, bindCharacterEvents: false);
            _createdCards.Add(cardSb);
            Assert.IsTrue(cardSb.ApplyBranchUpgrade(steelBreathOpt.upgradeId, pool));
            string sbCardDesc = cardSb.GetDescription();
            StringAssert.Contains("강철의 호흡", sbCardDesc);
            StringAssert.DoesNotContain("초마다 1 회복", sbCardDesc);

            Card cardOc = new Card(attack1, null, null, 961, bindCharacterEvents: false);
            _createdCards.Add(cardOc);
            Assert.IsTrue(cardOc.ApplyBranchUpgrade(overchargeOpt.upgradeId, pool));
            string ocCardDesc = cardOc.GetDescription();
            StringAssert.Contains("최대 스태미나 +2", ocCardDesc);
            StringAssert.Contains("스태미나 회복 속도 +25%", ocCardDesc);
            StringAssert.DoesNotContain("초마다 1 회복", ocCardDesc);
        }
        finally
        {
            ModLoader.Instance.EffectDatabase.Clear();
            foreach (var kvp in backupEffects)
            {
                ModLoader.Instance.EffectDatabase[kvp.Key] = kvp.Value;
            }
            LocalizationManager.CurrentLanguage = prevLang;
        }
    }

    // [192]/[202] 드롭 테이블(Default/Elite/Boss/Shop/Rare/Unique) 수만 회 결정론 추첨 감사: 폴백 실효 확률, 비-Standard 차단, 등급 내 균등 분포 및 1막 분리 조우율 리포트
    [Test]
    public void CardBalanceAuditor_DropTables_DeterministicMonteCarlo_VerifiesDistributionAndDetectsZeroOrSkewedCards()
    {
        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        string coreYamlRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML");
        WeaponClassData wcBundle = strictDeserializer.Deserialize<WeaponClassData>(
            File.ReadAllText(Path.Combine(coreYamlRoot, "WeaponClasses", "core_weapon_classes.yaml")));
        if (wcBundle != null && wcBundle.entries != null)
        {
            for (int i = 0; i < wcBundle.entries.Count; i++)
            {
                WeaponClassEntryData entry = wcBundle.entries[i];
                if (entry != null && !string.IsNullOrEmpty(entry.weaponClassId))
                {
                    WeaponClassRegistry.Register(entry.weaponClassId, entry.displayName, entry.isPlayable, entry.sortOrder);
                }
            }
        }

        Dictionary<string, CardData> cardsDict = new Dictionary<string, CardData>(StringComparer.Ordinal);
        string[] cardFiles = Directory.GetFiles(Path.Combine(coreYamlRoot, "Cards"), "*.yaml");
        Array.Sort(cardFiles, StringComparer.Ordinal);
        for (int i = 0; i < cardFiles.Length; i++)
        {
            CardData cd = strictDeserializer.Deserialize<CardData>(File.ReadAllText(cardFiles[i]));
            Assert.IsNotNull(cd);
            cd.parsedTargetType = CardData.ParseTargetType(cd.targetType);
            cardsDict[cd.cardName] = cd;
        }

        Dictionary<string, RelicData> relicsDict = new Dictionary<string, RelicData>(StringComparer.Ordinal);
        string[] relicFiles = Directory.GetFiles(Path.Combine(coreYamlRoot, "Relics"), "*.yaml");
        Array.Sort(relicFiles, StringComparer.Ordinal);
        for (int i = 0; i < relicFiles.Length; i++)
        {
            RelicData rd = strictDeserializer.Deserialize<RelicData>(File.ReadAllText(relicFiles[i]));
            if (rd != null && !string.IsNullOrEmpty(rd.relicName))
            {
                relicsDict[rd.relicName] = rd;
            }
        }

        Dictionary<string, DropTableData> dropTablesDict = new Dictionary<string, DropTableData>(StringComparer.Ordinal);
        string[] dtFiles = Directory.GetFiles(Path.Combine(coreYamlRoot, "DropTables"), "*.yaml");
        Array.Sort(dtFiles, StringComparer.Ordinal);
        for (int i = 0; i < dtFiles.Length; i++)
        {
            DropTableData dt = strictDeserializer.Deserialize<DropTableData>(File.ReadAllText(dtFiles[i]));
            if (dt != null && !string.IsNullOrEmpty(dt.dropTableID))
            {
                dropTablesDict[dt.dropTableID] = dt;
            }
        }

        Dictionary<string, DropTableData> backupDropTables = new Dictionary<string, DropTableData>(ModLoader.Instance.DropTableDatabase);
        GameItemRewardManager prevRewardMgr = GameItemRewardManager.instance;
        try
        {
            ModLoader.Instance.DropTableDatabase.Clear();
            foreach (KeyValuePair<string, DropTableData> kvp in dropTablesDict)
            {
                ModLoader.Instance.DropTableDatabase[kvp.Key] = kvp.Value;
            }

            Player testPlayer = CreateTestPlayer();
            testPlayer.CurrentWeaponClass = "Sword";
            AttachTestGameSceneManager(testPlayer);

            GameObject rewardGo = Track(new GameObject("TestRewardMgr_CardBalanceAuditor"));
            GameItemRewardManager rewardMgr = rewardGo.AddComponent<GameItemRewardManager>();
            SetStaticBackingField<GameItemRewardManager>("instance", rewardMgr);
            rewardMgr.InitializeDatabases(cardsDict, relicsDict, dropTablesDict);

            List<CardData> activeStandard = new List<CardData>();
            List<string> commonIds = new List<string>();
            List<string> rareIds = new List<string>();
            List<string> uniqueIds = new List<string>();
            foreach (CardData cd in cardsDict.Values)
            {
                if (cd.obtainSource != ItemObtainSource.Standard) continue;
                if (!cd.CanAppearForWeaponClass("Sword", includeCommon: true)) continue;
                activeStandard.Add(cd);
                switch (cd.rarity)
                {
                    case ItemRarity.Common: commonIds.Add(cd.cardName); break;
                    case ItemRarity.Rare: rareIds.Add(cd.cardName); break;
                    case ItemRarity.Unique: uniqueIds.Add(cd.cardName); break;
                }
            }

            Assert.AreEqual(20, commonIds.Count, "활성 Sword+Common Standard Common 풀은 20장이어야 합니다.");
            Assert.AreEqual(23, rareIds.Count, "활성 Sword+Common Standard Rare 풀은 23장이어야 합니다.");
            Assert.AreEqual(9, uniqueIds.Count, "활성 Sword+Common Standard Unique 풀은 9장이어야 합니다.");

            System.Random rng = new System.Random(20261230);

            // 1. Default_Card_Table: 단발 20,000회 + 4택 5,000회 (62/35/3)
            const int singleTrials = 20000;
            Dictionary<string, int> defSingleCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<ItemRarity, int> defSingleRarity = new Dictionary<ItemRarity, int>
            {
                [ItemRarity.Common] = 0, [ItemRarity.Rare] = 0, [ItemRarity.Unique] = 0
            };
            int nonStandardDef = 0;
            for (int i = 0; i < singleTrials; i++)
            {
                CardData picked = rewardMgr.GetRandomCardDataByDropTable("Default_Card_Table", "Sword", rng);
                Assert.IsNotNull(picked);
                if (picked.obtainSource != ItemObtainSource.Standard) nonStandardDef++;
                defSingleRarity[picked.rarity]++;
                defSingleCounts.TryGetValue(picked.cardName, out int c);
                defSingleCounts[picked.cardName] = c + 1;
            }
            Assert.AreEqual(0, nonStandardDef, "Default_Card_Table에서 비-Standard 카드가 등장했습니다.");

            double defCommonRate = (double)defSingleRarity[ItemRarity.Common] / singleTrials;
            double defRareRate = (double)defSingleRarity[ItemRarity.Rare] / singleTrials;
            double defUniqueRate = (double)defSingleRarity[ItemRarity.Unique] / singleTrials;
            Assert.AreEqual(0.62, defCommonRate, 0.015, $"Default Common 비율 이탈: {defCommonRate:P2}");
            Assert.AreEqual(0.35, defRareRate, 0.015, $"Default Rare 비율 이탈: {defRareRate:P2}");
            Assert.AreEqual(0.03, defUniqueRate, 0.008, $"Default Unique 비율 이탈: {defUniqueRate:P2}");

            AssertUniformWithinRarity(defSingleCounts, commonIds, defSingleRarity[ItemRarity.Common], 0.75, 1.25, "Default:Common", out double defCMinRatio, out double defCMaxRatio);
            AssertUniformWithinRarity(defSingleCounts, rareIds, defSingleRarity[ItemRarity.Rare], 0.75, 1.25, "Default:Rare", out double defRMinRatio, out double defRMaxRatio);
            AssertUniformWithinRarity(defSingleCounts, uniqueIds, defSingleRarity[ItemRarity.Unique], 0.55, 1.45, "Default:Unique", out double defUMinRatio, out double defUMaxRatio);
            Assert.AreEqual(activeStandard.Count, defSingleCounts.Count, "Default_Card_Table 단발 추첨에서 활성 Standard 카드 전수가 최소 1회 이상 등장해야 합니다.");

            Dictionary<string, int> defOfferCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            const int defOfferTrials = 5000;
            for (int i = 0; i < defOfferTrials; i++)
            {
                List<CardData> offer = rewardMgr.GetUniqueRandomCards("Default_Card_Table", 4, rng);
                Assert.AreEqual(4, offer.Count);
                for (int j = 0; j < offer.Count; j++)
                {
                    if (offer[j].obtainSource != ItemObtainSource.Standard) nonStandardDef++;
                    defOfferCounts.TryGetValue(offer[j].cardName, out int c);
                    defOfferCounts[offer[j].cardName] = c + 1;
                }
            }
            Assert.AreEqual(0, nonStandardDef);

            // 1-2. Elite_Card_Table: 단발 20,000회 + 4택 5,000회 (45/40/15)
            Dictionary<string, int> eliteSingleCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<ItemRarity, int> eliteSingleRarity = new Dictionary<ItemRarity, int>
            {
                [ItemRarity.Common] = 0, [ItemRarity.Rare] = 0, [ItemRarity.Unique] = 0
            };
            int nonStandardElite = 0;
            for (int i = 0; i < singleTrials; i++)
            {
                CardData picked = rewardMgr.GetRandomCardDataByDropTable("Elite_Card_Table", "Sword", rng);
                Assert.IsNotNull(picked);
                if (picked.obtainSource != ItemObtainSource.Standard) nonStandardElite++;
                eliteSingleRarity[picked.rarity]++;
                eliteSingleCounts.TryGetValue(picked.cardName, out int c);
                eliteSingleCounts[picked.cardName] = c + 1;
            }
            Assert.AreEqual(0, nonStandardElite, "Elite_Card_Table에서 비-Standard 카드가 등장했습니다.");

            double eliteCommonRate = (double)eliteSingleRarity[ItemRarity.Common] / singleTrials;
            double eliteRareRate = (double)eliteSingleRarity[ItemRarity.Rare] / singleTrials;
            double eliteUniqueRate = (double)eliteSingleRarity[ItemRarity.Unique] / singleTrials;
            Assert.AreEqual(0.45, eliteCommonRate, 0.015, $"Elite Common 비율 이탈: {eliteCommonRate:P2}");
            Assert.AreEqual(0.40, eliteRareRate, 0.015, $"Elite Rare 비율 이탈: {eliteRareRate:P2}");
            Assert.AreEqual(0.15, eliteUniqueRate, 0.012, $"Elite Unique 비율 이탈: {eliteUniqueRate:P2}");

            AssertUniformWithinRarity(eliteSingleCounts, commonIds, eliteSingleRarity[ItemRarity.Common], 0.75, 1.25, "Elite:Common", out double eliteCMinRatio, out double eliteCMaxRatio);
            AssertUniformWithinRarity(eliteSingleCounts, rareIds, eliteSingleRarity[ItemRarity.Rare], 0.75, 1.25, "Elite:Rare", out double eliteRMinRatio, out double eliteRMaxRatio);
            AssertUniformWithinRarity(eliteSingleCounts, uniqueIds, eliteSingleRarity[ItemRarity.Unique], 0.75, 1.25, "Elite:Unique", out double eliteUMinRatio, out double eliteUMaxRatio);
            Assert.AreEqual(activeStandard.Count, eliteSingleCounts.Count, "Elite_Card_Table 단발 추첨에서 활성 Standard 카드 전수가 최소 1회 이상 등장해야 합니다.");

            int eliteOffersWithUnique = 0;
            for (int i = 0; i < defOfferTrials; i++)
            {
                List<CardData> eliteOffer = rewardMgr.GetUniqueRandomCards("Elite_Card_Table", 4, rng);
                Assert.AreEqual(4, eliteOffer.Count);
                bool hasUnique = false;
                for (int j = 0; j < eliteOffer.Count; j++)
                {
                    if (eliteOffer[j].obtainSource != ItemObtainSource.Standard) nonStandardElite++;
                    if (eliteOffer[j].rarity == ItemRarity.Unique) hasUnique = true;
                }
                if (hasUnique) eliteOffersWithUnique++;
            }
            Assert.AreEqual(0, nonStandardElite);
            double eliteOfferUniqueHitRate = (double)eliteOffersWithUnique / defOfferTrials;
            Assert.AreEqual(0.4780, eliteOfferUniqueHitRate, 0.030, $"Elite 4택 1회 Unique>=1 체감 비율 이탈: {eliteOfferUniqueHitRate:P2}");

            // 2. Shop_Card_Table: 단발 20,000회 + 8장 상점 2,500회 (3단계 50/30/20 폴백 없음 검증)
            Dictionary<string, int> shopSingleCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<ItemRarity, int> shopSingleRarity = new Dictionary<ItemRarity, int>
            {
                [ItemRarity.Common] = 0, [ItemRarity.Rare] = 0, [ItemRarity.Unique] = 0
            };
            int nonStandardShop = 0;
            for (int i = 0; i < singleTrials; i++)
            {
                CardData picked = rewardMgr.GetRandomCardDataByDropTable("Shop_Card_Table", "Sword", rng);
                Assert.IsNotNull(picked);
                if (picked.obtainSource != ItemObtainSource.Standard) nonStandardShop++;
                shopSingleRarity[picked.rarity]++;
                shopSingleCounts.TryGetValue(picked.cardName, out int c);
                shopSingleCounts[picked.cardName] = c + 1;
            }
            Assert.AreEqual(0, nonStandardShop, "Shop_Card_Table에서 비-Standard 카드가 등장했습니다.");

            double shopCommonRate = (double)shopSingleRarity[ItemRarity.Common] / singleTrials;
            double shopRareRate = (double)shopSingleRarity[ItemRarity.Rare] / singleTrials;
            double shopUniqueRate = (double)shopSingleRarity[ItemRarity.Unique] / singleTrials;
            Assert.AreEqual(0.50, shopCommonRate, 0.015, $"Shop Common 실효 비율 이탈: {shopCommonRate:P2}");
            Assert.AreEqual(0.30, shopRareRate, 0.015, $"Shop Rare 실효 비율 이탈: {shopRareRate:P2}");
            Assert.AreEqual(0.20, shopUniqueRate, 0.015, $"Shop Unique 실효 비율 이탈: {shopUniqueRate:P2}");

            AssertUniformWithinRarity(shopSingleCounts, commonIds, shopSingleRarity[ItemRarity.Common], 0.75, 1.25, "Shop:Common", out double shopCMinRatio, out double shopCMaxRatio);
            AssertUniformWithinRarity(shopSingleCounts, rareIds, shopSingleRarity[ItemRarity.Rare], 0.75, 1.25, "Shop:Rare", out double shopRMinRatio, out double shopRMaxRatio);
            AssertUniformWithinRarity(shopSingleCounts, uniqueIds, shopSingleRarity[ItemRarity.Unique], 0.75, 1.25, "Shop:Unique", out double shopUMinRatio, out double shopUMaxRatio);
            Assert.AreEqual(activeStandard.Count, shopSingleCounts.Count, "Shop_Card_Table 단발 추첨에서 활성 Standard 카드 전수가 최소 1회 이상 등장해야 합니다.");

            const int shopOfferTrials = 2500;
            for (int i = 0; i < shopOfferTrials; i++)
            {
                List<CardData> shopOffer = rewardMgr.GetUniqueRandomCards("Shop_Card_Table", 8, rng);
                Assert.AreEqual(8, shopOffer.Count);
            }

            // 3. Boss_Card_Table, Rare_Card_Table & Unique_Card_Table: 각 4택 2,500회
            const int rareOfferTrials = 2500;
            Dictionary<string, int> bossOfferCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int nonStandardBoss = 0;
            for (int i = 0; i < rareOfferTrials; i++)
            {
                List<CardData> bossOffer = rewardMgr.GetUniqueRandomCards("Boss_Card_Table", 4, rng);
                Assert.AreEqual(4, bossOffer.Count);
                for (int j = 0; j < bossOffer.Count; j++)
                {
                    if (bossOffer[j].obtainSource != ItemObtainSource.Standard) nonStandardBoss++;
                    Assert.AreEqual(ItemRarity.Unique, bossOffer[j].rarity, "Boss_Card_Table에는 Unique 카드만 등장해야 합니다.");
                    bossOfferCounts.TryGetValue(bossOffer[j].cardName, out int c);
                    bossOfferCounts[bossOffer[j].cardName] = c + 1;
                }
            }
            Assert.AreEqual(0, nonStandardBoss, "Boss_Card_Table에서 비-Standard 카드가 등장했습니다.");
            Assert.AreEqual(uniqueIds.Count, bossOfferCounts.Count, "Boss_Card_Table에서 모든 Unique 카드가 최소 1회 이상 등장해야 합니다.");
            AssertUniformWithinRarity(bossOfferCounts, uniqueIds, rareOfferTrials * 4, 0.80, 1.20, "Boss:Unique", out double bossUMinRatio, out double bossUMaxRatio);

            Dictionary<string, int> rareOfferCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < rareOfferTrials; i++)
            {
                List<CardData> rareOffer = rewardMgr.GetUniqueRandomCards("Rare_Card_Table", 4, rng);
                Assert.AreEqual(4, rareOffer.Count);
                for (int j = 0; j < rareOffer.Count; j++)
                {
                    Assert.AreEqual(ItemRarity.Rare, rareOffer[j].rarity, "Rare_Card_Table에는 Rare 카드만 등장해야 합니다.");
                    rareOfferCounts.TryGetValue(rareOffer[j].cardName, out int c);
                    rareOfferCounts[rareOffer[j].cardName] = c + 1;
                }
            }
            Assert.AreEqual(rareIds.Count, rareOfferCounts.Count, "Rare_Card_Table에서 모든 Rare 카드가 최소 1회 이상 등장해야 합니다.");

            Dictionary<string, int> uniqueOfferCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < rareOfferTrials; i++)
            {
                List<CardData> uniqueOffer = rewardMgr.GetUniqueRandomCards("Unique_Card_Table", 4, rng);
                Assert.AreEqual(4, uniqueOffer.Count);
                for (int j = 0; j < uniqueOffer.Count; j++)
                {
                    Assert.AreEqual(ItemRarity.Unique, uniqueOffer[j].rarity, "Unique_Card_Table에는 Unique 카드만 등장해야 합니다.");
                    uniqueOfferCounts.TryGetValue(uniqueOffer[j].cardName, out int c);
                    uniqueOfferCounts[uniqueOffer[j].cardName] = c + 1;
                }
            }
            Assert.AreEqual(uniqueIds.Count, uniqueOfferCounts.Count, "Unique_Card_Table에서 모든 Unique 카드가 최소 1회 이상 등장해야 합니다.");

            // 4. 1 Act 시뮬레이션 (3,000런: Default 4택 6회 [일반 5+보스보조 1] + Elite 4택 4회 [엘리트 2×2] + Boss 4택 1회 + Shop 8장 1회)
            const int actRuns = 3000;
            Dictionary<string, int> seenInRuns = new Dictionary<string, int>(StringComparer.Ordinal);
            HashSet<string> seenThisRun = new HashSet<string>(StringComparer.Ordinal);
            for (int run = 0; run < actRuns; run++)
            {
                seenThisRun.Clear();
                for (int rIdx = 0; rIdx < 6; rIdx++)
                {
                    List<CardData> offer = rewardMgr.GetUniqueRandomCards("Default_Card_Table", 4, rng);
                    for (int j = 0; j < offer.Count; j++) seenThisRun.Add(offer[j].cardName);
                }
                for (int eIdx = 0; eIdx < 4; eIdx++)
                {
                    List<CardData> eliteOffer = rewardMgr.GetUniqueRandomCards("Elite_Card_Table", 4, rng);
                    for (int j = 0; j < eliteOffer.Count; j++) seenThisRun.Add(eliteOffer[j].cardName);
                }
                List<CardData> bossOffer = rewardMgr.GetUniqueRandomCards("Boss_Card_Table", 4, rng);
                for (int j = 0; j < bossOffer.Count; j++) seenThisRun.Add(bossOffer[j].cardName);
                List<CardData> shop = rewardMgr.GetUniqueRandomCards("Shop_Card_Table", 8, rng);
                for (int j = 0; j < shop.Count; j++) seenThisRun.Add(shop[j].cardName);

                foreach (string seenName in seenThisRun)
                {
                    seenInRuns.TryGetValue(seenName, out int rc);
                    seenInRuns[seenName] = rc + 1;
                }
            }

            double avgActCommonSeen = ComputeAverageSeenRate(seenInRuns, commonIds, actRuns);
            double avgActRareSeen = ComputeAverageSeenRate(seenInRuns, rareIds, actRuns);
            double avgActUniqueSeen = ComputeAverageSeenRate(seenInRuns, uniqueIds, actRuns);

            Debug.Log(
                $"[CardBalanceAuditor:DropTables] ActiveStandard={activeStandard.Count} (C={commonIds.Count}/R={rareIds.Count}/U={uniqueIds.Count}) | " +
                $"Default20k={defCommonRate:P2}/{defRareRate:P2}/{defUniqueRate:P2} (편차 C:{defCMinRatio:F2}~{defCMaxRatio:F2}, R:{defRMinRatio:F2}~{defRMaxRatio:F2}, U:{defUMinRatio:F2}~{defUMaxRatio:F2}) | " +
                $"Elite20k={eliteCommonRate:P2}/{eliteRareRate:P2}/{eliteUniqueRate:P2} (편차 C:{eliteCMinRatio:F2}~{eliteCMaxRatio:F2}, R:{eliteRMinRatio:F2}~{eliteRMaxRatio:F2}, U:{eliteUMinRatio:F2}~{eliteUMaxRatio:F2}, 4택U>=1:{eliteOfferUniqueHitRate:P2}) | " +
                $"Boss10k=U100% (편차 U:{bossUMinRatio:F2}~{bossUMaxRatio:F2}) | " +
                $"Shop20k(실효)={shopCommonRate:P2}/{shopRareRate:P2}/{shopUniqueRate:P2} (편차 C:{shopCMinRatio:F2}~{shopCMaxRatio:F2}, R:{shopRMinRatio:F2}~{shopRMaxRatio:F2}, U:{shopUMinRatio:F2}~{shopUMaxRatio:F2}) | " +
                $"1Act평균조우(3000런) C={avgActCommonSeen:P1} R={avgActRareSeen:P1} U={avgActUniqueSeen:P1}");
        }
        finally
        {
            SetStaticBackingField<GameItemRewardManager>("instance", prevRewardMgr);
            ModLoader.Instance.DropTableDatabase.Clear();
            foreach (KeyValuePair<string, DropTableData> kvp in backupDropTables)
            {
                ModLoader.Instance.DropTableDatabase[kvp.Key] = kvp.Value;
            }
        }
    }

    // [192] 대장간/제단 1회 분기 강화 결정론 추첨 감사: 전 플레이어 카드(56장 × 1,000회 = 168,000슬롯) 체감 확률 및 공용/시그니처 옵션 커버리지
    [Test]
    public void CardBalanceAuditor_BranchUpgrades_DeterministicMonteCarlo_VerifiesThreeSlotRatesAndOptionCoverage()
    {
        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        string coreYamlRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core", "YAML");
        Dictionary<string, CardUpgradeOptionData> loadedUpgrades = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);
        string[] upgFiles = Directory.GetFiles(Path.Combine(coreYamlRoot, "CardUpgrades"), "*.yaml");
        Array.Sort(upgFiles, StringComparer.Ordinal);
        for (int i = 0; i < upgFiles.Length; i++)
        {
            CardUpgradeOptionData opt = strictDeserializer.Deserialize<CardUpgradeOptionData>(File.ReadAllText(upgFiles[i]));
            Assert.IsNotNull(opt);
            loadedUpgrades[opt.upgradeId] = opt;
        }

        CardUpgradeRateTableData rateTable = strictDeserializer.Deserialize<CardUpgradeRateTableData>(
            File.ReadAllText(Path.Combine(coreYamlRoot, "Balance", "card_upgrade_rates.yaml")));
        Assert.IsNotNull(rateTable);

        ModLoader.Instance.CardUpgradeDatabase.Clear();
        foreach (KeyValuePair<string, CardUpgradeOptionData> kvp in loadedUpgrades)
        {
            ModLoader.Instance.CardUpgradeDatabase[kvp.Key] = kvp.Value;
        }
        ModLoader.Instance.CardUpgradeRateTable.profiles = new Dictionary<string, CardUpgradeRateProfileData>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, CardUpgradeRateProfileData> kvp in rateTable.profiles)
        {
            if (kvp.Value != null)
            {
                ModLoader.Instance.CardUpgradeRateTable.profiles[kvp.Key] = kvp.Value.Clone();
            }
        }

        List<CardData> upgradablePlayerCards = new List<CardData>();
        List<CardData> unupgradableEventCards = new List<CardData>();
        Dictionary<string, CardUpgradeOptionData> signatureOptions = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);
        string[] cardFiles = Directory.GetFiles(Path.Combine(coreYamlRoot, "Cards"), "*.yaml");
        Array.Sort(cardFiles, StringComparer.Ordinal);
        for (int i = 0; i < cardFiles.Length; i++)
        {
            CardData cd = strictDeserializer.Deserialize<CardData>(File.ReadAllText(cardFiles[i]));
            Assert.IsNotNull(cd);
            cd.parsedTargetType = CardData.ParseTargetType(cd.targetType);
            if (cd.specialUpgrades != null)
            {
                for (int s = 0; s < cd.specialUpgrades.Count; s++)
                {
                    if (cd.specialUpgrades[s] != null)
                    {
                        cd.specialUpgrades[s].tier = CardUpgradeTier.Unique;
                        cd.specialUpgrades[s].IsCardSignature = true;
                        if (cd.obtainSource == ItemObtainSource.Standard || cd.obtainSource == ItemObtainSource.Starter)
                        {
                            signatureOptions[cd.specialUpgrades[s].upgradeId] = cd.specialUpgrades[s];
                        }
                    }
                }
            }

            if (cd.obtainSource == ItemObtainSource.Standard || cd.obtainSource == ItemObtainSource.Starter)
            {
                Assert.IsTrue(cd.CanEverBeUpgraded);
                upgradablePlayerCards.Add(cd);
            }
            else if (cd.obtainSource == ItemObtainSource.EventOnly)
            {
                unupgradableEventCards.Add(cd);
            }
        }

        // 저주/방해 카드 강화 추첨 0건 검증
        for (int i = 0; i < unupgradableEventCards.Count; i++)
        {
            Card evCard = new Card(unupgradableEventCards[i], null, null, 2000 + i, bindCharacterEvents: false);
            _createdCards.Add(evCard);
            Assert.AreEqual(0, Card.RollBranchUpgradeChoices(evCard, 12345, false, 3).Count, $"{evCard.cardName}은 강화 불가여야 합니다.");
        }

        Dictionary<string, int> eligibleCountByOption = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int> forgeRollByOption = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int> altarRollByOption = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string id in loadedUpgrades.Keys)
        {
            eligibleCountByOption[id] = 0;
            forgeRollByOption[id] = 0;
            altarRollByOption[id] = 0;
        }
        foreach (string sigId in signatureOptions.Keys)
        {
            forgeRollByOption[sigId] = 0;
            altarRollByOption[sigId] = 0;
        }

        const int trialsPerMode = 500;
        int fullPoolCardCount = 0;
        int fullPoolTrials = 0;
        int forgeHasCombo = 0;
        int forgeHasPureRare = 0;
        int forgeHasUnique = 0;
        int forgeHasRarePlus = 0;
        int altarHasCombo = 0;
        int altarHasPureRare = 0;
        int altarHasUnique = 0;
        int altarHasRarePlus = 0;
        HashSet<string> dedupCheck = new HashSet<string>(StringComparer.Ordinal);
        List<float> ratioBuf = new List<float>();

        Assert.AreEqual(43, loadedUpgrades.Count, "확충된 공용 CardUpgrades 풀은 정확히 43종이어야 합니다.");

        for (int ci = 0; ci < upgradablePlayerCards.Count; ci++)
        {
            CardData cd = upgradablePlayerCards[ci];
            int cCount = 0, mCount = 0, rCount = 0, uCount = cd.specialUpgrades != null ? cd.specialUpgrades.Count : 0;
            foreach (KeyValuePair<string, CardUpgradeOptionData> kvp in loadedUpgrades)
            {
                if (kvp.Value.MatchesCardStructural(cd) && kvp.Value.CollectDistinctValidRatios(cd, ratioBuf).Count > 0)
                {
                    eligibleCountByOption[kvp.Key]++;
                    if (kvp.Value.isCombo) mCount += ratioBuf.Count;
                    else if (kvp.Value.tier == CardUpgradeTier.Common) cCount += ratioBuf.Count;
                    else if (kvp.Value.tier == CardUpgradeTier.Rare) rCount += ratioBuf.Count;
                    else uCount += ratioBuf.Count;
                }
            }

            bool isFullPool = (cCount >= 3 && mCount >= 3 && rCount >= 3 && uCount >= 3);
            if (isFullPool)
            {
                fullPoolCardCount++;
                fullPoolTrials += trialsPerMode;
            }

            Card card = new Card(cd, null, null, 3000 + ci, bindCharacterEvents: false);
            _createdCards.Add(card);

            for (int t = 0; t < trialsPerMode; t++)
            {
                int seed = 10000 + t * 7919;

                List<RolledUpgradeChoice> forgeChoices = Card.RollBranchUpgradeChoices(card, seed, isHighTierAltar: false, choiceCount: 3, rerollSalt: 0, genericPoolOverride: loadedUpgrades);
                Assert.AreEqual(3, forgeChoices.Count, $"forge 선택지 수 불일치: {cd.cardName}");
                dedupCheck.Clear();
                bool fCombo = false, fPureRare = false, fUniq = false, fRarePlus = false;
                for (int s = 0; s < forgeChoices.Count; s++)
                {
                    RolledUpgradeChoice ch = forgeChoices[s];
                    Assert.IsTrue(ch.IsValid);
                    Assert.IsTrue(ch.option.MatchesCard(cd, ch.rolledRatio));
                    Assert.IsTrue(dedupCheck.Add(ch.option.BuildDeduplicationKey(cd, ch.rolledRatio)), $"forge 중복 최종 수치: {cd.cardName}/{ch.UpgradeId}");
                    forgeRollByOption.TryGetValue(ch.UpgradeId, out int fc);
                    forgeRollByOption[ch.UpgradeId] = fc + 1;
                    if (ch.option.isCombo) fCombo = true;
                    else if (ch.Tier == CardUpgradeTier.Unique) fUniq = true;
                    else if (ch.Tier == CardUpgradeTier.Rare) fPureRare = true;
                    if (!ch.option.isCombo && (ch.Tier == CardUpgradeTier.Rare || ch.Tier == CardUpgradeTier.Unique)) fRarePlus = true;
                }
                if (isFullPool)
                {
                    if (fCombo) forgeHasCombo++;
                    if (fPureRare) forgeHasPureRare++;
                    if (fUniq) forgeHasUnique++;
                    if (fRarePlus) forgeHasRarePlus++;
                }

                List<RolledUpgradeChoice> altarChoices = Card.RollBranchUpgradeChoices(card, seed, isHighTierAltar: true, choiceCount: 3, rerollSalt: 0, genericPoolOverride: loadedUpgrades);
                Assert.AreEqual(3, altarChoices.Count, $"altar 선택지 수 불일치: {cd.cardName}");
                dedupCheck.Clear();
                bool aCombo = false, aPureRare = false, aUniq = false, aRarePlus = false;
                for (int s = 0; s < altarChoices.Count; s++)
                {
                    RolledUpgradeChoice ch = altarChoices[s];
                    Assert.IsTrue(ch.IsValid);
                    Assert.IsTrue(ch.option.MatchesCard(cd, ch.rolledRatio));
                    Assert.IsTrue(dedupCheck.Add(ch.option.BuildDeduplicationKey(cd, ch.rolledRatio)), $"altar 중복 최종 수치: {cd.cardName}/{ch.UpgradeId}");
                    altarRollByOption.TryGetValue(ch.UpgradeId, out int ac);
                    altarRollByOption[ch.UpgradeId] = ac + 1;
                    if (ch.option.isCombo) aCombo = true;
                    else if (ch.Tier == CardUpgradeTier.Unique) aUniq = true;
                    else if (ch.Tier == CardUpgradeTier.Rare) aPureRare = true;
                    if (!ch.option.isCombo && (ch.Tier == CardUpgradeTier.Rare || ch.Tier == CardUpgradeTier.Unique)) aRarePlus = true;
                }
                if (isFullPool)
                {
                    if (aCombo) altarHasCombo++;
                    if (aPureRare) altarHasPureRare++;
                    if (aUniq) altarHasUnique++;
                    if (aRarePlus) altarHasRarePlus++;
                }
            }
        }

        Assert.Greater(fullPoolCardCount, 0);
        double fComboRate = (double)forgeHasCombo / fullPoolTrials;
        double fPureRareRate = (double)forgeHasPureRare / fullPoolTrials;
        double fUniqRate = (double)forgeHasUnique / fullPoolTrials;
        double fRarePlusRate = (double)forgeHasRarePlus / fullPoolTrials;
        double aComboRate = (double)altarHasCombo / fullPoolTrials;
        double aPureRareRate = (double)altarHasPureRare / fullPoolTrials;
        double aUniqRate = (double)altarHasUnique / fullPoolTrials;
        double aRarePlusRate = (double)altarHasRarePlus / fullPoolTrials;

        Assert.AreEqual(0.2213, fComboRate, 0.025, $"Forge Combo 최소1개 등장률 이탈: {fComboRate:P2}");
        Assert.AreEqual(0.2950, fPureRareRate, 0.025, $"Forge 순수 Rare 최소1개 등장률 이탈: {fPureRareRate:P2}");
        Assert.AreEqual(0.0873, fUniqRate, 0.020, $"Forge Unique 최소1개 등장률 이탈: {fUniqRate:P2}");
        Assert.AreEqual(0.3639, fRarePlusRate, 0.025, $"Forge Rare+ 최소1개 등장률 이탈: {fRarePlusRate:P2}");
        Assert.AreEqual(0.3859, aComboRate, 0.025, $"Altar Combo 최소1개 등장률 이탈: {aComboRate:P2}");
        Assert.AreEqual(0.7254, aPureRareRate, 0.025, $"Altar 순수 Rare 최소1개 등장률 이탈: {aPureRareRate:P2}");
        Assert.AreEqual(0.4880, aUniqRate, 0.025, $"Altar Unique 최소1개 등장률 이탈: {aUniqRate:P2}");
        Assert.AreEqual(0.9089, aRarePlusRate, 0.020, $"Altar Rare+ 최소1개 등장률 이탈: {aRarePlusRate:P2}");

        List<string> deadOptions = new List<string>();
        foreach (KeyValuePair<string, int> kvp in eligibleCountByOption)
        {
            if (kvp.Value == 0)
            {
                deadOptions.Add(kvp.Key);
            }
            else
            {
                Assert.Greater(forgeRollByOption[kvp.Key] + altarRollByOption[kvp.Key], 0,
                    $"유효 카드가 있는 공용 강화 옵션 '{kvp.Key}'(eligible={kvp.Value})가 실제 추첨에서 0회 등장했습니다.");
            }
        }
        CollectionAssert.AreEquivalent(new[] { "rare_target_plus_1" }, deadOptions,
            "신규 DEAD_OPTION은 0건이어야 하며, 기존 rare_target_plus_1만 유지되어야 합니다.");

        foreach (string sigId in signatureOptions.Keys)
        {
            Assert.Greater(forgeRollByOption[sigId], 0, $"시그니처 분기 '{sigId}' forge 미등장");
            Assert.Greater(altarRollByOption[sigId], 0, $"시그니처 분기 '{sigId}' altar 미등장");
            Assert.Greater(altarRollByOption[sigId], forgeRollByOption[sigId], $"시그니처 분기 '{sigId}'는 제단에서 대장간보다 자주 등장해야 합니다.");
        }

        Debug.Log(
            $"[CardBalanceAuditor:Upgrades] PlayerCards={upgradablePlayerCards.Count} FullPool={fullPoolCardCount} Trials={upgradablePlayerCards.Count * trialsPerMode * 2} | " +
            $"Forge(3슬롯 최소1개): M={fComboRate:P2}(이론 22.13%) R={fPureRareRate:P2}(이론 29.50%) R+={fRarePlusRate:P2}(이론 36.39%) U={fUniqRate:P2}(이론 8.73%) | " +
            $"Altar(3슬롯 최소1개): M={aComboRate:P2}(이론 38.59%) R={aPureRareRate:P2}(이론 72.54%) R+={aRarePlusRate:P2}(이론 90.89%) U={aUniqRate:P2}(이론 48.80%) | " +
            $"공용옵션={loadedUpgrades.Count}종(미매칭: {(deadOptions.Count > 0 ? string.Join(",", deadOptions) : "없음")}) | 시그니처={signatureOptions.Count}종 전수검증OK");
    }

    // [193-1] 4버킷(Common/Combo/Rare/Unique) 기본값·독립 라우팅·빈 버킷 폴백 순서 전수 검증
    [Test]
    public void Card_RollBranchUpgradeChoices_FourBuckets_RoutesComboSeparatelyAndAppliesExactFallbacks()
    {
        CardUpgradeRateTableData defaults = CardUpgradeRateTableData.CreateDefault();
        Assert.IsTrue(defaults.TryGetProfile("forge", out var defForge));
        Assert.IsTrue(defForge.TryResolveProbabilities(out float dfC, out float dfM, out float dfR, out float dfU));
        Assert.AreEqual(0.78f, dfC, 0.0001f);
        Assert.AreEqual(0.08f, dfM, 0.0001f);
        Assert.AreEqual(0.11f, dfR, 0.0001f);
        Assert.AreEqual(0.03f, dfU, 0.0001f);

        Assert.IsTrue(defaults.TryGetProfile("altar", out var defAltar));
        Assert.IsTrue(defAltar.TryResolveProbabilities(out float daC, out float daM, out float daR, out float daU));
        Assert.AreEqual(0.30f, daC, 0.0001f);
        Assert.AreEqual(0.15f, daM, 0.0001f);
        Assert.AreEqual(0.35f, daR, 0.0001f);
        Assert.AreEqual(0.20f, daU, 0.0001f);

        CardData data = CreateTestBranchCardData("테스트_4버킷", withSpecialBranch: false, stamina: 4);
        Card card = new Card(data, null, null, 710, bindCharacterEvents: false);
        _createdCards.Add(card);

        CardUpgradeOptionData cOpt = new CardUpgradeOptionData { upgradeId = "c_1", displayName = "일반", tier = CardUpgradeTier.Common, extraShield = 2 };
        CardUpgradeOptionData mOpt = new CardUpgradeOptionData { upgradeId = "m_1", displayName = "합성", tier = CardUpgradeTier.Rare, isCombo = true, extraDraw = 1 };
        CardUpgradeOptionData rOpt = new CardUpgradeOptionData { upgradeId = "r_1", displayName = "희귀", tier = CardUpgradeTier.Rare, extraStamina = 1 };
        CardUpgradeOptionData uOpt = new CardUpgradeOptionData { upgradeId = "u_1", displayName = "유니크", tier = CardUpgradeTier.Unique, duplicateCard = true };

        // 1. Combo는 tier:Rare지만 Combo 100% 지정 시 최우선 선택되며 ★ 배지(IsRareOrUnique) 체계 유지
        var fullPool = new Dictionary<string, CardUpgradeOptionData> { ["c_1"] = cOpt, ["m_1"] = mOpt, ["r_1"] = rOpt, ["u_1"] = uOpt };
        var comboPick = Card.RollBranchUpgradeChoices(card, 42, choiceCount: 1, genericPoolOverride: fullPool, customRareChance: 0f, customUniqueChance: 0f, customComboChance: 1f);
        Assert.AreEqual(1, comboPick.Count);
        Assert.AreEqual("m_1", comboPick[0].UpgradeId);
        Assert.AreEqual(CardUpgradeTier.Rare, comboPick[0].Tier);
        Assert.IsTrue(comboPick[0].option.IsRareOrUnique);

        // 2. Combo 빈 버킷 → Rare → Common (Unique 승격 없음)
        var noComboPool = new Dictionary<string, CardUpgradeOptionData> { ["c_1"] = cOpt, ["r_1"] = rOpt, ["u_1"] = uOpt };
        var comboFallback = Card.RollBranchUpgradeChoices(card, 42, choiceCount: 3, genericPoolOverride: noComboPool, customRareChance: 0f, customUniqueChance: 0f, customComboChance: 1f);
        Assert.AreEqual(2, comboFallback.Count, "Combo 폴백은 Rare → Common 순서이며 Unique로 상향 승격되지 않아야 합니다.");
        Assert.AreEqual("r_1", comboFallback[0].UpgradeId);
        Assert.AreEqual("c_1", comboFallback[1].UpgradeId);

        // 3. Rare 빈 버킷 → Combo → Common (Unique 승격 없음)
        var noRarePool = new Dictionary<string, CardUpgradeOptionData> { ["c_1"] = cOpt, ["m_1"] = mOpt, ["u_1"] = uOpt };
        var rareFallback = Card.RollBranchUpgradeChoices(card, 42, choiceCount: 3, genericPoolOverride: noRarePool, customRareChance: 1f, customUniqueChance: 0f, customComboChance: 0f);
        Assert.AreEqual(2, rareFallback.Count, "Rare 폴백은 Combo → Common 순서이며 Unique로 상향 승격되지 않아야 합니다.");
        Assert.AreEqual("m_1", rareFallback[0].UpgradeId);
        Assert.AreEqual("c_1", rareFallback[1].UpgradeId);

        // 4. Unique 빈 버킷 → Rare → Combo → Common
        var noUniquePool = new Dictionary<string, CardUpgradeOptionData> { ["c_1"] = cOpt, ["m_1"] = mOpt, ["r_1"] = rOpt };
        var uniqueFallback = Card.RollBranchUpgradeChoices(card, 42, choiceCount: 3, genericPoolOverride: noUniquePool, customRareChance: 0f, customUniqueChance: 1f, customComboChance: 0f);
        Assert.AreEqual(3, uniqueFallback.Count);
        Assert.AreEqual("r_1", uniqueFallback[0].UpgradeId);
        Assert.AreEqual("m_1", uniqueFallback[1].UpgradeId);
        Assert.AreEqual("c_1", uniqueFallback[2].UpgradeId);

        // 5. Common 빈 버킷 → Combo → Rare → Unique
        var noCommonPool = new Dictionary<string, CardUpgradeOptionData> { ["m_1"] = mOpt, ["r_1"] = rOpt, ["u_1"] = uOpt };
        var commonFallback = Card.RollBranchUpgradeChoices(card, 42, choiceCount: 3, genericPoolOverride: noCommonPool, customRareChance: 0f, customUniqueChance: 0f, customComboChance: 0f);
        Assert.AreEqual(3, commonFallback.Count);
        Assert.AreEqual("m_1", commonFallback[0].UpgradeId);
        Assert.AreEqual("r_1", commonFallback[1].UpgradeId);
        Assert.AreEqual("u_1", commonFallback[2].UpgradeId);
    }

    // [193-1] valueDeltas 0 하한 클램핑 및 클램핑 후 무변화(0→0) 제외 검증
    [Test]
    public void CardUpgradeOptionData_ValueDeltas_ClampsFloorAtZeroAndFiltersZeroDelta()
    {
        CardUpgradeOptionData negativeDeltaOpt = new CardUpgradeOptionData
        {
            upgradeId = "test_neg_delta",
            tier = CardUpgradeTier.Common,
            valueDeltas = new Dictionary<string, float> { { "damage", -5f } }
        };

        CardData lowDmg = new CardData { cardName = "저피해", cardType = "Attack", stamina = 3, baseValues = new Dictionary<string, float> { { "damage", 2f } } };
        CardData zeroDmg = new CardData { cardName = "무피해", cardType = "Skill", stamina = 3, baseValues = new Dictionary<string, float>() };
        CardData highDmg = new CardData { cardName = "고피해", cardType = "Attack", stamina = 3, baseValues = new Dictionary<string, float> { { "damage", 10f } } };

        Assert.AreEqual(0f, negativeDeltaOpt.ComputeEffectiveValue(lowDmg, "damage", 2f), 0.0001f);
        Assert.IsTrue(negativeDeltaOpt.HasEffectiveChange(lowDmg));

        Assert.AreEqual(0f, negativeDeltaOpt.ComputeEffectiveValue(zeroDmg, "damage", 0f), 0.0001f);
        Assert.IsFalse(negativeDeltaOpt.HasEffectiveChange(zeroDmg), "클램핑 후 0→0 무변화 옵션은 후보에서 제외되어야 합니다.");

        Assert.AreEqual(5f, negativeDeltaOpt.ComputeEffectiveValue(highDmg, "damage", 10f), 0.0001f);
        Assert.IsTrue(negativeDeltaOpt.HasEffectiveChange(highDmg));
    }

    // [193-1] Card.GetDescription() 하단 강화 줄 일괄 '+' 제거 및 긍정/패널티 부호·색상·태그 문맥 분기 검증
    [Test]
    public void Card_GetDescription_FormatsPositivePenaltySignsAndTagsWithoutLeadingPlus()
    {
        var backupEffects = new Dictionary<string, EffectData>(ModLoader.Instance.EffectDatabase);
        string prevLang = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.LoadFromModDirectory(Path.Combine(Application.streamingAssetsPath, "Mods", "Core"));
            LocalizationManager.CurrentLanguage = "ko";
            ModLoader.Instance.EffectDatabase["Vulnerable"] = new EffectData
            {
                effectName = "Vulnerable",
                displayName = "취약",
                effectType = EffectType.Debuff
            };

            CardData cardData = new CardData
            {
                cardName = "테스트_부호분기",
                displayName = "테스트_부호분기",
                cardType = "Attack",
                stamina = 4,
                description = "피해 10"
            };

            CardUpgradeOptionData penaltyOpt = new CardUpgradeOptionData
            {
                upgradeId = "penalty_combo_test",
                tier = CardUpgradeTier.Rare,
                isCombo = true,
                addTags = new List<string> { "Exhaust" },
                extraEffect = new CardUpgradeExtraEffectData { effectId = "Vulnerable", stack = 1, duration = 2f },
                extraStatModifiers = new List<CardUpgradeStatModifierData>
                {
                    new CardUpgradeStatModifierData { statKey = "StaminaRegen", op = "Percent", value = -0.10f, lifetime = "DurationSeconds", duration = 3f },
                    new CardUpgradeStatModifierData { statKey = "MoveStaminaCost", op = "Flat", value = 1f, lifetime = "DurationSeconds", duration = 2f }
                }
            };
            CardUpgradeOptionData bonusOpt = new CardUpgradeOptionData
            {
                upgradeId = "bonus_combo_test",
                tier = CardUpgradeTier.Rare,
                isCombo = true,
                addTags = new List<string> { "Preserve" },
                extraShield = 4,
                extraStamina = 1,
                extraDraw = 1,
                extraStatModifiers = new List<CardUpgradeStatModifierData>
                {
                    new CardUpgradeStatModifierData { statKey = "MoveStaminaCost", op = "Flat", value = -1f, lifetime = "UntilNextTurnStart" }
                }
            };

            var pool = new Dictionary<string, CardUpgradeOptionData>
            {
                [penaltyOpt.upgradeId] = penaltyOpt,
                [bonusOpt.upgradeId] = bonusOpt
            };

            Card penaltyCard = new Card(cardData, null, null, 720, bindCharacterEvents: false);
            _createdCards.Add(penaltyCard);
            Assert.IsTrue(penaltyCard.ApplyBranchUpgrade(penaltyOpt.upgradeId, pool));
            string penaltyDesc = penaltyCard.GetDescription();
            StringAssert.DoesNotContain("+[cardtag.Exhaust]", penaltyDesc);
            StringAssert.DoesNotContain("+[소멸]", penaltyDesc);
            StringAssert.DoesNotContain("+스태미나 회복 속도 -10%", penaltyDesc);
            StringAssert.DoesNotContain("+취약", penaltyDesc);
            StringAssert.Contains("[cardtag.Exhaust]", penaltyDesc);
            StringAssert.Contains("스태미나 회복 속도 -10% (3초)", penaltyDesc);
            StringAssert.Contains("취약 (2초)", penaltyDesc);
            StringAssert.Contains("이동 비용 +1 (2초)", penaltyDesc);
            StringAssert.Contains("#FF8A80", penaltyDesc);

            Card bonusCard = new Card(cardData, null, null, 721, bindCharacterEvents: false);
            _createdCards.Add(bonusCard);
            Assert.IsTrue(bonusCard.ApplyBranchUpgrade(bonusOpt.upgradeId, pool));
            string bonusDesc = bonusCard.GetDescription();
            StringAssert.DoesNotContain("+방어도 +4", bonusDesc);
            StringAssert.Contains("+[cardtag.Preserve]", bonusDesc);
            StringAssert.Contains("방어도 +4", bonusDesc);
            StringAssert.Contains("스태미나 +1", bonusDesc);
            StringAssert.Contains("카드 1장 드로우", bonusDesc);
            StringAssert.Contains("이동 비용 -1", bonusDesc);
            StringAssert.Contains("#8BE9FD", bonusDesc);
            StringAssert.DoesNotContain("#FF8A80", bonusDesc);
        }
        finally
        {
            ModLoader.Instance.EffectDatabase.Clear();
            foreach (var kvp in backupEffects)
            {
                ModLoader.Instance.EffectDatabase[kvp.Key] = kvp.Value;
            }
            LocalizationManager.CurrentLanguage = prevLang;
        }
    }

    // [193-1] CardUpgradePreviewFormatter 누락 항목(addTags, extraDraw, extraShield, extraStamina) 출력 및 기본 태그 중복 생략 검증
    [Test]
    public void CardUpgradePreviewFormatter_FormatsAddTagsExtraDrawShieldAndStamina()
    {
        CardData cardData = new CardData
        {
            cardName = "테스트_미리보기보강",
            cardType = "Skill",
            stamina = 3,
            defaultTags = new List<string> { "Preserve" }
        };
        CardUpgradeOptionData option = new CardUpgradeOptionData
        {
            upgradeId = "fmt_extra_fields",
            displayName = "복합 보강",
            description = "테스트 복합 강화",
            tier = CardUpgradeTier.Rare,
            isCombo = true,
            extraShield = 6,
            extraStamina = 1,
            extraDraw = 2,
            addTags = new List<string> { "Preserve", "Exhaust" }
        };

        string result = CardUpgradePreviewFormatter.BuildPreviewDescription(option, cardData);
        StringAssert.Contains("방어도 +6", result);
        StringAssert.Contains("스태미나 +1", result);
        StringAssert.Contains("카드 2장 드로우", result);
        StringAssert.Contains("[소멸]", result);
        StringAssert.DoesNotContain("+[소멸]", result);
        StringAssert.DoesNotContain("[보존]", result, "카드 기본 태그에 이미 포함된 태그는 중복 출력하지 않아야 합니다.");
    }

    // [193-1] 4필드(comboWeight 포함) YAML 역직렬화 및 Combo 버킷 실추첨 반영 검증
    [Test]
    public void CardUpgradeRatesYaml_FourBucketComboWeight_LoadsAndOverridesCorrectly()
    {
        string tempModDir = Path.Combine(Path.GetTempPath(), "p109_rates4_test_" + Guid.NewGuid().ToString("N"));
        string tempBalanceDir = Path.Combine(tempModDir, "YAML", "Balance");
        try
        {
            Directory.CreateDirectory(tempBalanceDir);
            File.WriteAllText(
                Path.Combine(tempBalanceDir, "card_upgrade_rates.yaml"),
                "profiles:\n  forge:\n    choiceCount: 3\n    commonWeight: 0\n    comboWeight: 100\n    rareWeight: 0\n    uniqueWeight: 0\n  altar:\n    choiceCount: 3\n    commonWeight: 30\n    comboWeight: 15\n    rareWeight: 35\n    uniqueWeight: 20\n",
                new System.Text.UTF8Encoding(false));

            ModLoader.Instance.LoadCardUpgradeRatesFromPath(tempBalanceDir);

            Assert.IsTrue(ModLoader.Instance.CardUpgradeRateTable.TryGetProfile("altar", out var altar));
            Assert.IsTrue(altar.TryResolveProbabilities(out float aC, out float aM, out float aR, out float aU));
            Assert.AreEqual(0.30f, aC, 0.0001f);
            Assert.AreEqual(0.15f, aM, 0.0001f);
            Assert.AreEqual(0.35f, aR, 0.0001f);
            Assert.AreEqual(0.20f, aU, 0.0001f);

            var pool = CreateTestGenericPool();
            pool["combo_test"] = new CardUpgradeOptionData
            {
                upgradeId = "combo_test",
                displayName = "테스트 합성",
                tier = CardUpgradeTier.Rare,
                isCombo = true,
                extraDraw = 1
            };
            CardData cardData = CreateTestBranchCardData("테스트_콤보YAML", withSpecialBranch: false, stamina: 4);
            Card card = new Card(cardData, null, null, 730, bindCharacterEvents: false);
            _createdCards.Add(card);

            var rolled = Card.RollBranchUpgradeChoices(card, stageSeed: 123, isHighTierAltar: false, choiceCount: 1, genericPoolOverride: pool);
            Assert.AreEqual(1, rolled.Count);
            Assert.AreEqual("combo_test", rolled[0].UpgradeId);
            Assert.IsTrue(rolled[0].option.isCombo);
        }
        finally
        {
            if (Directory.Exists(tempModDir))
            {
                Directory.Delete(tempModDir, recursive: true);
            }
        }
    }

    // [193-2] 확충된 공용 강화 풀 43종(Common 14 / Combo 10 / Rare 9 / Unique 10) 무결성·다타 제외·돌진 배제·R-L1 음수 %·다국어 키 검증
    [Test]
    public void CoreCardUpgrades_Expanded43Pool_EnforcesMultiHitChargeAndFloorIntegrity()
    {
        IDeserializer strictDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        string coreRoot = Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
        string upgradeDir = Path.Combine(coreRoot, "YAML", "CardUpgrades");
        string[] files = Directory.GetFiles(upgradeDir, "*.yaml");
        Array.Sort(files, StringComparer.Ordinal);

        Dictionary<string, CardUpgradeOptionData> pool = new Dictionary<string, CardUpgradeOptionData>(StringComparer.Ordinal);
        int commonCount = 0, comboCount = 0, rareCount = 0, uniqueCount = 0;
        for (int i = 0; i < files.Length; i++)
        {
            CardUpgradeOptionData opt = strictDeserializer.Deserialize<CardUpgradeOptionData>(File.ReadAllText(files[i]));
            Assert.IsNotNull(opt);
            pool[opt.upgradeId] = opt;
            if (opt.isCombo)
            {
                Assert.AreEqual(CardUpgradeTier.Rare, opt.tier, $"{opt.upgradeId}: Combo 옵션은 tier=Rare를 유지해야 합니다.");
                comboCount++;
            }
            else if (opt.tier == CardUpgradeTier.Common) commonCount++;
            else if (opt.tier == CardUpgradeTier.Rare) rareCount++;
            else if (opt.tier == CardUpgradeTier.Unique) uniqueCount++;
        }

        Assert.AreEqual(43, pool.Count);
        Assert.AreEqual(14, commonCount);
        Assert.AreEqual(10, comboCount);
        Assert.AreEqual(9, rareCount);
        Assert.AreEqual(10, uniqueCount);

        // 다타(hits) 제외 옵션 검증
        CardData multiHitCard = new CardData
        {
            cardName = "T_MultiHit",
            cardType = "Attack",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            stamina = 6,
            baseValues = new Dictionary<string, float> { { "damage", 7f }, { "hits", 3f }, { "knockback", 1f }, { "bleed", 3f } }
        };
        string[] multiHitExcludedIds =
        {
            "common_heavy_strike", "common_crushing_strike", "common_reckless_assault",
            "rare_carved_lightweight",
            "combo_light_power", "combo_power_guard", "combo_power_tempo", "combo_power_knockback", "combo_power_debuff"
        };
        for (int i = 0; i < multiHitExcludedIds.Length; i++)
        {
            Assert.IsFalse(pool[multiHitExcludedIds[i]].MatchesCard(multiHitCard), $"{multiHitExcludedIds[i]}는 hits 다타 카드를 제외해야 합니다.");
        }

        // R-L1 음수 valuePercentBoosts 유효 변화 및 적용 수치 검증
        CardUpgradeOptionData carved = pool["rare_carved_lightweight"];
        CardData dmg4 = new CardData { cardName = "T_Dmg4", cardType = "Attack", stamina = 4, baseValues = new Dictionary<string, float> { { "damage", 12f } } };
        CardData shd4 = new CardData { cardName = "T_Shd4", cardType = "Skill", stamina = 4, baseValues = new Dictionary<string, float> { { "shield", 10f } } };
        CardData util4 = new CardData { cardName = "T_Util4", cardType = "Power", stamina = 4, baseValues = new Dictionary<string, float> { { "fortress", 1f } } };
        Assert.IsTrue(carved.HasEffectiveChange(dmg4));
        Assert.IsTrue(carved.MatchesCard(dmg4));
        Assert.AreEqual(2, carved.ComputeEffectiveBaseCost(dmg4));
        Assert.AreEqual(8f, carved.ComputeEffectiveValue(dmg4, "damage", 12f), 0.0001f);
        Assert.IsTrue(carved.MatchesCard(shd4));
        Assert.AreEqual(7f, carved.ComputeEffectiveValue(shd4, "shield", 10f), 0.0001f);
        Assert.IsFalse(carved.HasEffectiveChange(util4));
        Assert.IsFalse(carved.MatchesCard(util4));

        // U1/U2 공간 변형 돌진 키워드 배제 및 범위 오버라이드 검증
        CardData chargeDir = new CardData
        {
            cardName = "T_ChargeDir",
            cardType = "Attack",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            stamina = 4,
            description = "[keyword.Charge]. 피해 {damage}.",
            baseValues = new Dictionary<string, float> { { "damage", 10f } }
        };
        CardData normalDir = new CardData
        {
            cardName = "T_NormalDir",
            cardType = "Attack",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            stamina = 4,
            description = "피해 {damage}.",
            baseValues = new Dictionary<string, float> { { "damage", 10f } }
        };
        Assert.IsFalse(pool["unique_piercing_line"].MatchesCard(chargeDir));
        Assert.IsFalse(pool["unique_shockwave_ring"].MatchesCard(chargeDir));
        Assert.IsTrue(pool["unique_piercing_line"].MatchesCard(normalDir));
        Assert.IsTrue(pool["unique_shockwave_ring"].MatchesCard(normalDir));
        Assert.AreEqual("DirectionalLine", pool["unique_piercing_line"].overrideEffectAreaList[0].areaType);
        Assert.AreEqual(2, pool["unique_piercing_line"].overrideEffectAreaList[0].distance);
        Assert.IsTrue(pool["unique_piercing_line"].overrideEffectAreaList[0].isPiercing);
        Assert.AreEqual("HexRing", pool["unique_shockwave_ring"].overrideEffectAreaList[0].areaType);
        Assert.AreEqual(1, pool["unique_shockwave_ring"].overrideEffectAreaList[0].distance);

        // U3 극한의 과충전 검증
        CardUpgradeOptionData extOc = pool["unique_extreme_overcharge"];
        Assert.AreEqual(CardUpgradeTier.Unique, extOc.tier);
        Assert.AreEqual(0.8f, extOc.weight, 0.0001f);
        Assert.AreEqual(3, extOc.extraStatModifiers.Count);
        Assert.AreEqual("UntilNextTurnStart", extOc.extraStatModifiers[0].lifetime);
        Assert.AreEqual("UntilNextTurnStart", extOc.extraStatModifiers[1].lifetime);
        Assert.AreEqual("UntilNextTurnStart", extOc.extraStatModifiers[2].lifetime);

        // 다국어 미리보기 키 5종(ko/en) 등록 확인
        string prevLang = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.Clear();
            LocalizationManager.LoadFromModDirectory(coreRoot);
            string[] requiredKeys =
            {
                "upgrade.preview.extraShield", "upgrade.preview.extraStamina", "upgrade.preview.extraDraw",
                "upgrade.preview.addTag", "upgrade.preview.stat.MoveStaminaCost",
                "upgrade.preview.tag.Preserve", "upgrade.preview.tag.Echo", "upgrade.preview.tag.Exhaust",
                "upgrade.preview.tag.Ethereal", "upgrade.preview.tag.SingleUse", "upgrade.preview.tag.Finale",
                "upgrade.preview.tag.Unplayable"
            };
            string[] langs = { "ko", "en" };
            for (int l = 0; l < langs.Length; l++)
            {
                LocalizationManager.CurrentLanguage = langs[l];
                for (int k = 0; k < requiredKeys.Length; k++)
                {
                    Assert.IsTrue(LocalizationManager.TryGet(requiredKeys[k], out string val) && !string.IsNullOrEmpty(val),
                        $"[{langs[l]}] 다국어 키 누락: {requiredKeys[k]}");
                }
            }
        }
        finally
        {
            LocalizationManager.CurrentLanguage = prevLang;
        }
    }

    private static void AssertUniformWithinRarity(
        Dictionary<string, int> counts,
        List<string> ids,
        int rarityTotal,
        double minRatio,
        double maxRatio,
        string label,
        out double observedMinRatio,
        out double observedMaxRatio)
    {
        Assert.Greater(ids.Count, 0, $"{label}: 등급 풀이 비어 있습니다.");
        double expected = (double)rarityTotal / ids.Count;
        observedMinRatio = double.MaxValue;
        observedMaxRatio = double.MinValue;
        for (int i = 0; i < ids.Count; i++)
        {
            counts.TryGetValue(ids[i], out int c);
            Assert.Greater(c, 0, $"{label}: '{ids[i]}' 카드가 0회 등장했습니다.");
            double ratio = c / expected;
            if (ratio < observedMinRatio) observedMinRatio = ratio;
            if (ratio > observedMaxRatio) observedMaxRatio = ratio;
            Assert.IsTrue(ratio >= minRatio && ratio <= maxRatio,
                $"{label}: '{ids[i]}' 편중 이탈 (count={c}, expected={expected:F1}, ratio={ratio:F2})");
        }
    }

    private static double ComputeAverageSeenRate(Dictionary<string, int> seenInRuns, List<string> ids, int totalRuns)
    {
        if (ids.Count == 0 || totalRuns <= 0) return 0.0;
        double sum = 0.0;
        for (int i = 0; i < ids.Count; i++)
        {
            seenInRuns.TryGetValue(ids[i], out int c);
            sum += (double)c / totalRuns;
        }
        return sum / ids.Count;
    }
}
