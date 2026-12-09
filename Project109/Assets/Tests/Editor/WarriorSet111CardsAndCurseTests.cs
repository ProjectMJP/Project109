using System.Collections.Generic;
using System.Reflection;
using EventStructs;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [111] 워리어 1차 세트(53장) · 시작 키트 · 시작 유물(전장의 기백) · 저주(3종) · 방해(3종)의
/// 전수 로드, 코스트 8단계, 핵심 기믹(서로소 광분, 충격 역류, 지각변동, 응징의 일격, 흡혈 강타, 전면 방진, 저주/방해)을 검증합니다.
/// </summary>
[TestFixture]
public class WarriorSet111CardsAndCurseTests
{
    private static readonly HashSet<int> AllowedWarriorCosts = new HashSet<int> { 20, 30, 40, 60, 80, 90, 100, 120 };

    private static readonly string[] Warrior53CardIds =
    {
        // 기본 키트 4종
        "검격", "방어", "밀어내기", "올려치기",
        // 아키타입 ① 충돌과 파쇄 12장
        "관통 분쇄", "균열 강타", "대검 휩쓸기", "충격 회수", "어깨 치기", "전장 정리",
        "현기증", "파쇄 강타", "약점 폭파", "폭주기관차", "지각변동", "충격 역류",
        // 아키타입 ② 광전사 / 사투 출혈 15장
        "피의 일격", "광란의 베기", "충동 수확", "상처 찢기", "피의 맹세", "피갑옷",
        "피의 가속", "분노의 각성", "과출혈", "피의 회오리", "흡혈 강타", "고통의 광기",
        "끝없는 광기", "광전사의 해방", "분노의 난타",
        // 아키타입 ③ 철벽 요새 / 반격 12장
        "가시 방패", "전면 방진", "방패 쳐내기", "전열 정비", "강철의 호흡", "철벽 태세",
        "방패 강타", "가시철조망", "응징의 일격", "요새화", "가시 폭발", "불굴의 반격",
        // 공용 브릿지 & 유틸 10장
        "상처 벌리기", "힘줄 끊기", "돌파", "호흡 가다듬기", "전사의 함성",
        "칼날 갈기", "연속 베기", "살의", "처형", "아드레날린"
    };

    private static readonly string[] CurseIds = { "망각의 족쇄", "배신의 낙인", "찬탈자의 탐욕" };
    private static readonly string[] StatusIds = { "화상", "부상", "혼란" };

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Card> _createdCards = new List<Card>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private LuaManager _luaManager;

    [SetUp]
    public void SetUp()
    {
        EditorTestResetUtility.ResetTransientSingletons();
        GameObject luaGo = new GameObject("TestLuaManager_111");
        _createdObjects.Add(luaGo);
        _luaManager = luaGo.AddComponent<LuaManager>();
        typeof(LuaManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_luaManager, null);
        ModLoader.Instance.LoadAllMods();
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            for (int i = 0; i < _createdCards.Count; i++)
            {
                _createdCards[i]?.Dispose();
            }
            _createdCards.Clear();

            for (int i = 0; i < _createdPlayers.Count; i++)
            {
                _createdPlayers[i]?.Dispose();
            }
            _createdPlayers.Clear();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null && (_luaManager == null || _createdObjects[i] != _luaManager.gameObject))
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            if (_luaManager != null)
            {
                _luaManager.Dispose();
                UnityEngine.Object.DestroyImmediate(_luaManager.gameObject);
                _luaManager = null;
            }
        }
        finally
        {
            _createdObjects.Clear();
            typeof(LuaManager).GetMethod("ResetStaticState", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(null, null);
            typeof(ModLoader).GetMethod("ResetStaticState", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(null, null);
            EditorTestResetUtility.ResetTransientSingletons();
        }
    }

    private Character CreateCharacter(string name, CharacterFaction faction, float maxHp = 100f, float maxStamina = 120f, float regen = 40f, int moveRange = 3)
    {
        GameObject go = new GameObject(name);
        _createdObjects.Add(go);
        Character ch = go.AddComponent<Character>();
        typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ch, null);
        ch.faction = faction;
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = maxStamina,
            staminaRegenPerSecond = regen,
            moveRange = moveRange
        });
        ch.curStamina = maxStamina;
        return ch;
    }

    private GameMap CreateFlatHexMap(int width, int height)
    {
        GameObject mapGo = new GameObject("TestHexMap_111");
        _createdObjects.Add(mapGo);
        GameMap map = mapGo.AddComponent<GameMap>();
        map.mapColumn = width;
        map.mapRow = height;
        var tileGrid = new List<List<Tile>>(width);

        for (int x = 0; x < width; x++)
        {
            var col = new List<Tile>(height);
            for (int y = 0; y < height; y++)
            {
                GameObject tileGo = new GameObject($"Tile_{x}_{y}");
                tileGo.transform.SetParent(mapGo.transform, false);
                tileGo.transform.position = new Vector3(x * 2f, 0f, y * 2f);
                Tile tile = tileGo.AddComponent<Tile>();
                tile.SetCoord(x, y);
                tile.ownerMap = map;
                tile.terrainType = TerrainType.Walkable;
                col.Add(tile);
            }
            tileGrid.Add(col);
        }

        typeof(GameMap).GetField("tileMap", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.SetValue(map, tileGrid);
        EditorTestResetUtility.SetStaticBackingField<GameMap>("current", map);
        return map;
    }

    private Card CreateCoreCard(string cardId, Character owner, int runtimeId = 1)
    {
        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData data), $"Card missing: {cardId}");
        Card card = ModObjectFactory.CreateCard(data, owner, runtimeId);
        Assert.IsNotNull(card, $"Card creation failed: {cardId}");
        _createdCards.Add(card);
        return card;
    }

    // 1. 워리어 53장 + 저주 3종 + 방해 3종 + warrior_starter + 전장의 기백 전수 검증 및 8단계 코스트 계단 준수
    [Test]
    public void Warrior53Cards_Curses_Statuses_AndStarterKit_LoadWithValidCostTiers()
    {
        Assert.AreEqual(53, Warrior53CardIds.Length);

        foreach (string id in Warrior53CardIds)
        {
            Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(id, out CardData data), $"워리어 카드 누락: {id}");
            Assert.IsTrue(AllowedWarriorCosts.Contains(data.stamina), $"카드 '{id}'의 코스트({data.stamina})가 8단계(20/30/40/60/80/90/100/120)에 속하지 않습니다.");
            Assert.IsNotNull(data.luaPrototype, $"카드 '{id}'의 Lua 프로토타입 누락");
        }

        foreach (string id in CurseIds)
        {
            Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(id, out CardData data), $"저주 카드 누락: {id}");
            Assert.AreEqual("Curse", data.cardType);
            Assert.AreEqual(ItemObtainSource.EventOnly, data.obtainSource);
        }

        foreach (string id in StatusIds)
        {
            Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(id, out CardData data), $"방해 카드 누락: {id}");
            Assert.AreEqual("Status", data.cardType);
            Assert.AreEqual(ItemObtainSource.EventOnly, data.obtainSource);
        }

        Assert.IsTrue(ModLoader.Instance.StarterKitDatabase.TryGetValue("warrior_starter", out StarterKitData kit));
        Assert.AreEqual(10, kit.startCards.Count);
        CollectionAssert.Contains(kit.startRelics, "전장의 기백");
        Assert.IsTrue(ModLoader.Instance.RelicDatabase.ContainsKey("전장의 기백"));
    }

    // 2. 광전사의 해방 × 끝없는 광기 서로소(Disjoint) 규칙 검증
    [Test]
    public void BerserkerUnleash_And_EndlessMadness_ApplyDisjointly()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f, 120f, 40f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 200f, 120f, 40f);

        Card unleash = CreateCoreCard("광전사의 해방", player, 1);
        Card endless = CreateCoreCard("끝없는 광기", player, 2);
        Card strike = CreateCoreCard("검격", player, 3);           // 광분 미소모 (40코)
        Card frenzySlash = CreateCoreCard("광란의 베기", player, 4); // 광분 소모 (40코, consumesFrenzy=true)

        // 파워 및 스킬 활성화 + 광분 2 부여
        unleash.Execute(new CardInfo(player, null, Vector2Int.zero, unleash, CardFlag.Normal));
        endless.Execute(new CardInfo(player, null, Vector2Int.zero, endless, CardFlag.Normal));
        player.TakeEffect(player, "Frenzy", 2, 0f);

        Assert.IsTrue(player.isBerserkerUnleashed);
        Assert.IsTrue(player.isFreeFrenzyThisTurn);

        // 광분 미소모 카드(검격): 해방 적용 -> 코스트 40 -> 20, 시전 비용 차감 시 광분 1 소모 (2 -> 1)
        Assert.AreEqual(20, strike.currentCost);
        strike.SpendCosts(player);
        Assert.AreEqual(100f, player.curStamina, 0.001f);
        Assert.AreEqual(1, player.GetEffectStack("Frenzy"));

        // 광분 소모 카드(광란의 베기): 해방 미적용(코스트 40 유지), 끝없는 광기 적용(광분 소모 0, 추가 타격 2회 정상 발동)
        Assert.AreEqual(40, frenzySlash.currentCost);
        frenzySlash.SpendCosts(player);
        frenzySlash.Execute(new CardInfo(player, new List<Character> { enemy }, Vector2Int.zero, frenzySlash, CardFlag.Normal));
        Assert.AreEqual(60f, player.curStamina, 0.001f);
        Assert.AreEqual(1, player.GetEffectStack("Frenzy"), "끝없는 광기 활성 시 광란의 베기는 광분을 소모하지 않아야 합니다.");
        Assert.AreEqual(174f, enemy.curHealth, 0.001f, "13 * 2회 = 26 피해가 정상 적용되어야 합니다.");
    }

    // 3. 충격 역류: 강제 벽 충돌 + 충돌 피해 50% 자가 피해(실드 상쇄 & 고통의 광기 연계)
    [Test]
    public void ShockwaveBacklash_ForcesWallCollisionWithoutPush_AndTriggersPainFrenzy()
    {
        GameMap map = CreateFlatHexMap(5, 3);
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f);

        player.characterMove.SetCurrentTile(map.GetTile(1, 1));
        enemy.characterMove.SetCurrentTile(map.GetTile(2, 1));
        enemy.characterMove.SetFacingDirection(LookDirection.West, updateRotation: false);

        Card backlash = CreateCoreCard("충격 역류", player, 1);
        Card painFrenzy = CreateCoreCard("고통의 광기", player, 2);
        Card push = CreateCoreCard("밀어내기", player, 3); // 8딜 + 1넉백

        backlash.Execute(new CardInfo(player, null, Vector2Int.zero, backlash, CardFlag.Normal));
        painFrenzy.Execute(new CardInfo(player, null, Vector2Int.zero, painFrenzy, CardFlag.Normal));

        // 밀어내기(8딜) -> 벽 충돌 4딜(적 총 12딜, 밀려나지 않음) + 플레이어 자가 피해 2딜(실제 HP 2 감소 -> 고통의 광기 광분 +1)
        push.Execute(new CardInfo(player, new List<Character> { enemy }, Vector2Int.zero, push, CardFlag.Normal));

        Assert.AreEqual(map.GetTile(2, 1), enemy.characterMove.GetCurrentTile(), "충격 역류 활성 시 적을 밀치지 않아야 합니다.");
        Assert.AreEqual(88f, enemy.curHealth, 0.001f, "8 공격 + 4 벽 충돌 = 12 피해");
        Assert.AreEqual(98f, player.curHealth, 0.001f, "벽 충돌(4)의 50% = 2 자가 피해");
        Assert.AreEqual(1, player.GetEffectStack("Frenzy"), "자가 피해로 HP 감소 시 고통의 광기로 광분 1을 얻어야 합니다.");
    }

    // 4. 지각변동: 외곽 빈 타일 바위 기둥(HP 20) 생성 & 파괴 시 Walkable 복구
    [Test]
    public void TectonicShift_SpawnsDestructibleRockPillars_AndRestoresWalkableOnDestroy()
    {
        GameMap map = CreateFlatHexMap(7, 7);
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Tile origin = map.GetTile(2, 3);
        player.characterMove.SetCurrentTile(origin);
        player.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        Card tectonic = CreateCoreCard("지각변동", player, 1);
        tectonic.Execute(new CardInfo(player, new List<Character>(), origin.GetCoord(), tectonic, CardFlag.Normal));

        List<DestructibleObject> spawnedPillars = new List<DestructibleObject>();
        for (int x = 0; x < 7; x++)
        {
            for (int y = 0; y < 7; y++)
            {
                Tile t = map.GetTile(x, y);
                if (t != null && t.occupyingDestructible != null)
                {
                    spawnedPillars.Add(t.occupyingDestructible);
                    Assert.AreEqual(TerrainType.Obstacle, t.terrainType);
                    Assert.AreEqual(20f, t.occupyingDestructible.maxHealth, 0.001f);
                }
            }
        }

        Assert.AreEqual(3, spawnedPillars.Count, "외곽 빈 타일에 바위 기둥이 최대 3개 생성되어야 합니다.");

        Tile firstPillarTile = spawnedPillars[0].occupiedTile;
        spawnedPillars[0].TakeDamage(new DamageInfo(player, null, 20f, DamageFlag.Normal));
        Assert.AreEqual(TerrainType.Walkable, firstPillarTile.terrainType, "바위 기둥 파괴 시 타일이 Walkable로 복구되어야 합니다.");
    }

    // 5. 응징의 일격: 지난 턴 종료 이후 실드 방어 누적(+40 상한) 반영
    [Test]
    public void RetributionStrike_AddsShieldBlockedDamageCappedAt40()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 200f);

        player.TakeShield(new ShieldInfo(player, player, 60f, 1));
        player.TakeDamage(new DamageInfo(enemy, player, 55f, DamageFlag.Normal)); // 55 실드 방어 -> 상한 40

        Card retribution = CreateCoreCard("응징의 일격", player, 1);
        retribution.Execute(new CardInfo(player, new List<Character> { enemy }, Vector2Int.zero, retribution, CardFlag.Normal));

        Assert.AreEqual(148f, enemy.curHealth, 0.001f, "기본 12 + 상한 40 = 52 피해");
    }

    // 6. 흡혈 강타: 출혈 전부 소모 추가 피해 & 처치 시 회복 2배
    [Test]
    public void SanguineStrike_ConsumesAllBleed_AndDoublesHealOnKill()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        player.curHealth = 50f;
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 30f);
        enemy.TakeEffect(player, "Bleeding", 4, 3f); // 18 + 4*3 = 30 -> 처치, 회복 4*2*2 = 16

        Card sanguine = CreateCoreCard("흡혈 강타", player, 1);
        Assert.IsTrue(sanguine.IsExhaustOnPlay);
        sanguine.Execute(new CardInfo(player, new List<Character> { enemy }, Vector2Int.zero, sanguine, CardFlag.Normal));

        Assert.IsTrue(enemy.isDead);
        Assert.AreEqual(66f, player.curHealth, 0.001f, "출혈 4 소모 * 2 * 처치 2배 = 16 회복");
    }

    // 7. 전면 방진: FrontArc -30% + Anchored 다음 턴 시작 해제
    [Test]
    public void FrontlinePhalanx_ReducesFrontArcDamageBy30Percent_AndClearsOnNextTurnStart()
    {
        GameMap map = CreateFlatHexMap(5, 3);
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f);

        player.characterMove.SetCurrentTile(map.GetTile(1, 1));
        player.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);
        enemy.characterMove.SetCurrentTile(map.GetTile(2, 1)); // 플레이어 정전면

        Card phalanx = CreateCoreCard("전면 방진", player, 1);
        phalanx.Execute(new CardInfo(player, null, Vector2Int.zero, phalanx, CardFlag.Normal));

        Assert.AreEqual(14f, player.shield, 0.001f);
        Assert.IsTrue(player.IsAnchored());

        // 전방 20 피해 -> -30% = 14 피해 -> 실드 14로 전량 흡수
        DamageInfo frontHit = player.TakeDamage(new DamageInfo(enemy, player, 20f, DamageFlag.Normal));
        Assert.AreEqual(14f, frontHit.finalDamageAmount, 0.001f);
        Assert.AreEqual(100f, player.curHealth, 0.001f);

        // 다음 내 턴 시작 시 전면 방진 및 고정 모두 해제
        CombatEventDispatcher.DispatchTurnStart(player.eventBus);
        Assert.IsFalse(player.IsAnchored());
        Assert.IsFalse(player.effectManager.HasEffect("FrontlinePhalanx"));
    }

    // 8. 저주 3종 & 방해 3종 & 시작 유물 전장의 기백 검증
    [Test]
    public void Curses_Statuses_AndBattleSpiritRelic_WorkAsSpecified()
    {
        Character playerChar = CreateCharacter("Player", CharacterFaction.Player, 100f, 120f, 40f, 3);
        Character enemy1 = CreateCharacter("Enemy1", CharacterFaction.Enemy, 10f);
        Character enemy2 = CreateCharacter("Enemy2", CharacterFaction.Enemy, 10f);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);

        // 시작 유물 전장의 기백: 매 전투 첫 처치 시 스태미나 +30 (2회째 미발동)
        Relic spirit = player.AddRelic("전장의 기백");
        Assert.IsNotNull(spirit);
        CombatEventDispatcher.DispatchBattleStart(playerChar.eventBus);
        playerChar.curStamina = 50f;
        enemy1.TakeDamage(new DamageInfo(playerChar, enemy1, 20f, DamageFlag.Normal));
        Assert.AreEqual(80f, playerChar.curStamina, 0.001f);
        enemy2.TakeDamage(new DamageInfo(playerChar, enemy2, 20f, DamageFlag.Normal));
        Assert.AreEqual(80f, playerChar.curStamina, 0.001f, "첫 처치 1회만 발동해야 합니다.");

        // 저주 3종 + 방해 3종 손패 테스트
        player.InitBattleDeck();
        BattleDeck deck = player.battleDeck;

        Card shackle = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["망각의 족쇄"]);
        Card brand = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["배신의 낙인"]);
        Card greed = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["찬탈자의 탐욕"]);
        Card burned = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["화상"]);
        Card wound = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["부상"]);
        Card dazed = deck.CreateTemporaryCard(ModLoader.Instance.CardDatabase["혼란"]);

        // 찬탈자의 탐욕 손패 보유 -> 골드 배율 0.8
        Assert.AreEqual(0.8f, player.GetBattleGoldRewardMultiplier(), 0.001f);

        // 망각의 족쇄 손패 보유 -> 스태미나 이월 비율 0
        playerChar.curStamina = 60f;
        playerChar.curMoveRange = 0;
        TurnEndStaminaInfo turnEndInfo = playerChar.CalculateTurnEndStamina();
        Assert.AreEqual(0f, turnEndInfo.carryOverRatio, 0.001f);

        // 사용 불가 확인 (부상/혼란/저주 3종)
        Assert.IsFalse(wound.TryCheckPlayable(playerChar, out _, out _));
        Assert.IsFalse(dazed.TryCheckPlayable(playerChar, out _, out _));
        Assert.IsFalse(shackle.TryCheckPlayable(playerChar, out _, out _));

        // 턴 종료 손패 처리: 배신의 낙인(-3 HPLoss), 화상(-6 피해 + 소멸), 혼란(휘발 소멸), 찬탈자의 탐욕(보존)
        deck.DiscardHand();
        Assert.AreEqual(91f, playerChar.curHealth, 0.001f, "배신의 낙인 3 + 화상 6 = 총 9 피해");
        Assert.IsTrue(deck.hand.Contains(greed), "찬탈자의 탐욕은 Preserve로 손패에 유지되어야 합니다.");
        Assert.IsTrue(deck.exhaustPile.Contains(burned), "화상은 턴 종료 피해 후 소멸해야 합니다.");
        Assert.IsTrue(deck.exhaustPile.Contains(dazed), "혼란은 Ethereal로 턴 종료 시 소멸해야 합니다.");

        // 전투 종료 시 방해 카드 자동 제거 (BattleDeck Dispose) + 골드 배율 스냅샷 유지
        player.DisposeBattleDeck(suppressEvents: true);
        Assert.AreEqual(0, deck.hand.Count);
        Assert.AreEqual(0.8f, player.GetBattleGoldRewardMultiplier(), 0.001f);
    }
}
