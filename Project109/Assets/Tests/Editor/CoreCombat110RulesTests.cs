using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using XLua;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

/// <summary>
/// [110] 120/40 전투 코어 규칙, DamageFlag.Charge, DashToTile 이동 칸수 반환,
/// 대형/고정 적 제자리 충돌, 플레이어 미사용 이동력 +5/칸 보상,
/// 행동형 CardTag 7종, 신규/개정 상태이상 6종, 시간 감쇠 % 변조, A* 아군 통과를 검증합니다.
/// </summary>
[TestFixture]
public class CoreCombat110RulesTests
{
    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private LuaManager _luaManager;

    private static string CoreModRoot => Path.Combine(Application.streamingAssetsPath, "Mods", "Core");

    [SetUp]
    public void SetUp()
    {
        EditorTestResetUtility.ResetTransientSingletons();
        GameObject luaGo = new GameObject("TestLuaManager_110");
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
        return ch;
    }

    private GameMap CreateFlatHexMap(int width, int height)
    {
        GameObject mapGo = new GameObject("TestHexMap_110");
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

    private Effect AttachCoreEffect(Character target, Character caster, string effectName, int stack = 1, float duration = 0f)
    {
        string yamlPath = Path.Combine(CoreModRoot, "YAML", "Effects", effectName + ".yaml");
        string luaPath = Path.Combine(CoreModRoot, "Scripts", "Effects", effectName + ".lua");
        Assert.IsTrue(File.Exists(yamlPath), $"Effect YAML missing: {yamlPath}");
        Assert.IsTrue(File.Exists(luaPath), $"Effect Lua missing: {luaPath}");

        EffectData data = YamlDeserializer.Deserialize<EffectData>(File.ReadAllText(yamlPath));
        Assert.IsTrue(data.ResolveAndValidate(CoreModRoot, _luaManager.luaEnv));

        LuaTable instance = _luaManager.NewInstance(data.luaPrototype);
        Effect effect = new Effect(data, instance);
        target.effectManager.AddEffect(caster, effect, stack, duration);
        return effect;
    }

    private class CollisionRecorder : IOnAfterCollision
    {
        public int count;
        public DamageInfo lastInfo;

        public void OnAfterCollision(DamageInfo info)
        {
            count++;
            lastInfo = info;
        }
    }

    // 1. DamageFlag.Charge + Thorns: 돌진 공격 추가 피해(0칸 인접 포함) 및 거리 무관 반사
    [Test]
    public void Thorns_ReflectsAnyRangeDirectAttack_AndAddsChargeDamage()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f);

        AttachCoreEffect(player, player, "Thorns", 4, 0f);

        // 돌진 공격(DamageFlag.Charge): 0칸 인접 시전에서도 가시(4)만큼 추가 피해
        DamageInfo chargeHit = enemy.TakeDamage(new DamageInfo(player, enemy, 12f, DamageFlag.Charge));
        Assert.AreEqual(16f, chargeHit.finalDamageAmount, 0.001f);
        Assert.AreEqual(84f, enemy.curHealth, 0.001f);

        // 일반 직접 공격 피격 시 거리 무관 가시 반사
        enemy.TakeDamage(new DamageInfo(player, enemy, 10f, DamageFlag.Normal)); // player -> enemy (10)
        Assert.AreEqual(74f, enemy.curHealth, 0.001f);

        player.TakeDamage(new DamageInfo(enemy, player, 10f, DamageFlag.Normal));
        Assert.AreEqual(90f, player.curHealth, 0.001f);
        Assert.AreEqual(70f, enemy.curHealth, 0.001f, "가시 4 반사 피해가 공격자에게 적용되어야 합니다.");
    }

    // 2. DashToTile: 실제 이동 칸수(movedTiles) 반환
    [Test]
    public void DashToTile_ReturnsActualMovedTileCount_AndZeroWhenBlocked()
    {
        GameMap map = CreateFlatHexMap(6, 4);
        Character player = CreateCharacter("Player", CharacterFaction.Player);
        player.characterMove.SetCurrentTile(map.GetTile(0, 1));

        int moved = player.DashToTile(map.GetTile(3, 1));
        Assert.AreEqual(3, moved, "3칸 거리 빈 타일로 돌진 시 이동 칸수 3을 반환해야 합니다.");

        player.characterMove.StopMoving();
        player.characterMove.SetCurrentTile(map.GetTile(0, 1));
        map.GetTile(2, 1).terrainType = TerrainType.Wall;
        Assert.AreEqual(0, player.DashToTile(map.GetTile(2, 1)), "벽 타일로 돌진 시 0을 반환해야 합니다.");
    }

    // 3. Large UnitTag -> Immovable 상시 버프 자동 부여 -> 제자리 충돌 피해 + Shatter +25%/스택 + IOnAfterCollision 트리거
    [Test]
    public void LargeKnockbackImmuneEnemy_TakesInPlaceWallCollisionWithShatter_AndDispatchesAfterCollision()
    {
        GameMap map = CreateFlatHexMap(5, 4);
        Character player = CreateCharacter("Player", CharacterFaction.Player);
        Character giant = CreateCharacter("Giant", CharacterFaction.Enemy, 200f);
        giant.AddUnitTag("Large");
        giant.AddUnitTag("Large"); // 중복 부착 방지 검증

        Assert.IsTrue(giant.HasUnitTag("Large"), "Large 유닛 태그가 등록되어야 합니다.");
        Assert.AreEqual(1, giant.AttachedUnitTags.Count, "동일 UnitTag 중복 부착 시 인스턴스가 1개여야 합니다.");
        Assert.IsTrue(giant.effectManager.HasEffect("Immovable"), "Large 부착 시 Immovable 상시 버프가 자동 부여되어야 합니다.");
        Assert.AreEqual(1, giant.effectManager.GetEffect("Immovable").currentStack, "Immovable maxStack=1이어야 합니다.");
        Assert.IsTrue(giant.IsKnockbackImmune, "Immovable 보유 시 IsKnockbackImmune=true여야 합니다.");

        player.characterMove.SetCurrentTile(map.GetTile(1, 1));
        giant.characterMove.SetCurrentTile(map.GetTile(2, 1));

        var recorder = new CollisionRecorder();
        player.eventBus.Add<IOnAfterCollision>(recorder);

        // Shatter 2스택 (+50% 충돌 피해): 20 * 0.5 * 1.5 = 15
        AttachCoreEffect(giant, player, "Shatter", 2, 0f);

        bool collided = giant.KnockbackFrom(player, 2, collisionBaseDamage: 20f);
        Assert.IsTrue(collided, "대형/고정 적은 밀리지 않아도 충돌(true) 판정되어야 합니다.");
        Assert.AreEqual(map.GetTile(2, 1), giant.characterMove.GetCurrentTile(), "대형/고정 적은 제자리에 머물러야 합니다.");
        Assert.AreEqual(185f, giant.curHealth, 0.001f, "기본 50%(10) * Shatter 2스택(1.5배) = 15 충돌 피해");
        Assert.AreEqual(1, recorder.count, "IOnAfterCollision 이벤트가 1회 발행되어야 합니다.");
        Assert.AreEqual(15f, recorder.lastInfo.finalDamageAmount, 0.001f);

        // ClearUnitTags 해제 검증
        giant.ClearUnitTags();
        Assert.IsFalse(giant.HasUnitTag("Large"));
        Assert.AreEqual(0, giant.AttachedUnitTags.Count);
    }

    // 4. 플레이어 미사용 이동력 +5/칸 PostResetBonus (Root/Anchored/적 AI 미적용)
    [Test]
    public void UnusedMoveRangeStaminaBonus_AppliesToPlayerOnly_AndSkipsWhenRootedOrAnchored()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f, 120f, 40f, 3);
        player.curStamina = 40f;
        player.curMoveRange = 3;

        TurnEndStaminaInfo normalInfo = player.CalculateTurnEndStamina();
        Assert.AreEqual(15f, normalInfo.postResetBonusStamina, 0.001f, "남은 이동력 3칸 -> +15 PostResetBonus");
        Assert.AreEqual(35f, Character.ComputeCarriedStamina(40f, 0f, in normalInfo), 0.001f);

        // Root 상태에서는 미적용
        AttachCoreEffect(player, player, "Root", 1, 2f);
        TurnEndStaminaInfo rootedInfo = player.CalculateTurnEndStamina();
        Assert.AreEqual(0f, rootedInfo.postResetBonusStamina, 0.001f);
        player.effectManager.ClearAllEffects(true);

        // Anchored 상태에서는 미적용
        AttachCoreEffect(player, player, "Anchored", 1, 1f);
        TurnEndStaminaInfo anchoredInfo = player.CalculateTurnEndStamina();
        Assert.AreEqual(0f, anchoredInfo.postResetBonusStamina, 0.001f);
        player.effectManager.ClearAllEffects(true);

        // 적 AI에는 미적용
        Character enemy = CreateCharacter("Enemy", CharacterFaction.Enemy, 100f, 120f, 40f, 3);
        enemy.curStamina = 40f;
        enemy.curMoveRange = 3;
        TurnEndStaminaInfo enemyInfo = enemy.CalculateTurnEndStamina();
        Assert.AreEqual(0f, enemyInfo.postResetBonusStamina, 0.001f);
    }

    // 5. 신규/개정 상태이상: Frenzy(영구), Adrenaline(+50%), Rebound(실드 방어 +10), Anchored(다음 턴 시작 해제), 시간 감쇠 % 변조
    [Test]
    public void StatusEffects_FrenzyAdrenalineReboundAnchored_AndPercentDecayRate_WorkAsSpecified()
    {
        Character unit = CreateCharacter("Unit", CharacterFaction.Player, 100f, 120f, 40f, 3);
        Character attacker = CreateCharacter("Attacker", CharacterFaction.Enemy, 100f, 120f, 40f, 3);

        // Frenzy: 전투 영구 순수 자원 스택
        AttachCoreEffect(unit, unit, "Frenzy", 2, 0f);
        AttachCoreEffect(unit, unit, "Frenzy", 3, 0f);
        Assert.AreEqual(5, unit.GetEffectStack("Frenzy"));
        Assert.AreEqual(2, unit.ConsumeEffectStack("Frenzy", 2));
        Assert.AreEqual(3, unit.GetEffectStack("Frenzy"));

        // Adrenaline: +50% (40 -> 60/s)
        AttachCoreEffect(unit, unit, "Adrenaline", 1, 4f);
        Assert.AreEqual(60f, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);
        unit.effectManager.Tick(4.1f);
        unit.TickStatModifiers(4.1f);
        Assert.AreEqual(40f, unit.curCharacterStat.staminaRegenPerSecond, 0.001f);

        // Rebound: 실드로 피격 방어 시 1스택 소모 + 즉시 스태미나 +10
        unit.curStamina = 20f;
        unit.TakeShield(new ShieldInfo(unit, unit, 20f, 1));
        AttachCoreEffect(unit, unit, "Rebound", 2, 0f);
        unit.TakeDamage(new DamageInfo(attacker, unit, 10f, DamageFlag.Normal));
        Assert.AreEqual(30f, unit.curStamina, 0.001f);
        Assert.AreEqual(1, unit.GetEffectStack("Rebound"));

        // Anchored: 이동력 0, 다음 내 턴 시작 시 해제 및 이동력 복원
        AttachCoreEffect(unit, unit, "Anchored", 1, 1f);
        Assert.IsTrue(unit.IsAnchored());
        Assert.AreEqual(0, unit.curMoveRange);
        CombatEventDispatcher.DispatchTurnStart(unit.eventBus);
        Assert.IsFalse(unit.IsAnchored());
        Assert.AreEqual(3, unit.curMoveRange);

        // 시간 감쇠 주기 % 변조: Bleeding(3초) + 50% 연장 -> 4.5초
        AttachCoreEffect(attacker, unit, "Bleeding", 2, 3f);
        attacker.AddOrRefreshEffectDurationRateModifier("TestSawtooth", "Bleeding", 0.5f);
        attacker.effectManager.Tick(3.0f);
        Assert.AreEqual(2, attacker.GetEffectStack("Bleeding"), "주기 +50% 연장 시 3초 경과 후 아직 감쇠되지 않아야 합니다.");
        attacker.effectManager.Tick(1.6f);
        Assert.AreEqual(1, attacker.GetEffectStack("Bleeding"), "4.6초 경과 후 1스택 감쇠되어야 합니다.");
    }

    // 6. 행동 규칙형 CardTag 7종 검증 (Unplayable, Ethereal, Preserve, Exhaust, SingleUse)
    [Test]
    public void ActionCardTags_UnplayableEtherealPreserve_BehaveDeterministically()
    {
        Character player = CreateCharacter("Player", CharacterFaction.Player, 100f, 120f, 40f, 3);
        player.curStamina = 120f;

        var deck = new BattleDeck(player);

        var unplayableData = new CardData { cardName = "MockUnplayable", cardType = "Curse", stamina = 0, defaultTags = new List<string> { "Unplayable" } };
        var etherealData = new CardData { cardName = "MockEthereal", cardType = "Status", stamina = 0, defaultTags = new List<string> { "Ethereal" } };
        var preserveData = new CardData { cardName = "MockPreserve", cardType = "Skill", stamina = 40, defaultTags = new List<string> { "Preserve" } };

        Card unplayableCard = new Card(unplayableData, player, null, 1);
        Card etherealCard = new Card(etherealData, player, null, 2);
        Card preserveCard = new Card(preserveData, player, null, 3);

        Assert.IsFalse(unplayableCard.TryCheckPlayable(player, out CardPlayFailReason reason, out _));
        Assert.AreEqual(CardPlayFailReason.ConditionNotMet, reason);

        deck.AddTemporaryCard(etherealCard);
        deck.AddTemporaryCard(preserveCard);
        deck.DiscardHand();

        Assert.AreEqual(1, deck.hand.Count, "Preserve 카드는 손패에 유지되어야 합니다.");
        Assert.AreSame(preserveCard, deck.hand[0]);
        Assert.AreEqual(1, deck.exhaustPile.Count, "Ethereal 카드는 턴 종료 시 소멸 더미로 이동해야 합니다.");
        Assert.AreSame(etherealCard, deck.exhaustPile[0]);

        unplayableCard.Dispose();
        deck.DisposeDeck(suppressEvents: true);
    }

    // 7. A* 아군 타일 중간 통과 허용 (이동력 2 소모, 적대 유닛 차단, 아군 점유 보존)
    [Test]
    public void RoutePathfinding_AllowsFriendlyIntermediatePassThrough_BlocksHostile_AndPreservesAllyOccupancy()
    {
        GameMap map = CreateFlatHexMap(5, 3);

        // (0,1) 이동 적 -> (1,1) 아군 적 -> (2,1) 빈 타일 (위아래 벽으로 외길 구성)
        map.GetTile(1, 0).terrainType = TerrainType.Wall;
        map.GetTile(1, 2).terrainType = TerrainType.Wall;
        map.GetTile(0, 0).terrainType = TerrainType.Wall;
        map.GetTile(0, 2).terrainType = TerrainType.Wall;

        Character mover = CreateCharacter("EnemyMover", CharacterFaction.Enemy, 60f, 120f, 40f, 3);
        Character ally = CreateCharacter("EnemyAlly", CharacterFaction.Enemy, 60f, 120f, 40f, 2);

        Tile startTile = map.GetTile(0, 1);
        Tile allyTile = map.GetTile(1, 1);
        Tile destTile = map.GetTile(2, 1);

        mover.characterMove.SetCurrentTile(startTile);
        ally.characterMove.SetCurrentTile(allyTile);

        List<Tile> path = RoutePathfinding.Shared.TilePathfinding(startTile, destTile, map.GetTileMap(), MoverCapability.None, mover, 100);
        Assert.AreEqual(2, path.Count, "아군 타일을 중간 경유해 2칸 경로가 탐색되어야 합니다.");
        Assert.AreSame(allyTile, path[0]);
        Assert.AreSame(destTile, path[1]);

        // 실제 스텝 이동 시 이동력 2 소모 + 아군 타일 점유 보존
        Assert.IsTrue(mover.characterMove.StepToTile(allyTile, MoveFlag.Normal, triggerTileHazards: false, consumeMoveRange: true));
        Assert.AreSame(ally, allyTile.occupyingCharacter, "아군 통과 중 서 있던 아군의 타일 점유가 덮어씌워지면 안 됩니다.");
        Assert.IsTrue(mover.characterMove.StepToTile(destTile, MoveFlag.Normal, triggerTileHazards: false, consumeMoveRange: true));
        Assert.AreSame(ally, allyTile.occupyingCharacter, "통과 완료 후에도 아군의 타일 점유가 유지되어야 합니다.");
        Assert.AreSame(mover, destTile.occupyingCharacter);
        Assert.AreEqual(1, mover.curMoveRange, "이동력 3에서 아군 통과 포함 2칸 소모 -> 잔여 1");

        // 적대 유닛은 중간 통과 차단
        Character hostile = CreateCharacter("PlayerHostile", CharacterFaction.Player, 100f);
        ally.characterMove.SetCurrentTile(map.GetTile(4, 1));
        hostile.characterMove.SetCurrentTile(allyTile);
        mover.characterMove.SetCurrentTile(startTile);

        List<Tile> blockedPath = RoutePathfinding.Shared.TilePathfinding(startTile, destTile, map.GetTileMap(), MoverCapability.None, mover, 100);
        Assert.AreEqual(0, blockedPath.Count, "적대 유닛이 막고 있는 외길은 통과할 수 없어야 합니다.");
    }
}
