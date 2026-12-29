using System;
using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 카드 [134] 폭주기관차 Charge 판정·충돌 피해 및 돌격수의 박차 Dash 스택 전환 검증 EditMode 테스트입니다.
/// </summary>
[TestFixture]
public class JuggernautChargeAndSpurDashTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<Card> _createdCards = new List<Card>();
    private LuaManager _createdLuaManager;

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    [SetUp]
    public void SetUp()
    {
        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();

        GameObject luaGo = Track(new GameObject("TestLuaManager_Card134"));
        _createdLuaManager = luaGo.AddComponent<LuaManager>();
        SetStaticField<LuaManager>("_instance", _createdLuaManager);
        InvokePrivateMethod(_createdLuaManager, "InitLuaEnv");

        ModLoader.Instance.LoadAllMods();
    }

    [TearDown]
    public void TearDown()
    {
        CharacterMove.StopAllActiveForcedMoveVisuals();
        CombatFacing.ClearActiveCastSession();

        for (int i = _createdCards.Count - 1; i >= 0; i--)
        {
            if (_createdCards[i] != null && !_createdCards[i].IsDisposed)
            {
                _createdCards[i].Dispose();
            }
        }
        _createdCards.Clear();

        for (int i = _createdPlayers.Count - 1; i >= 0; i--)
        {
            _createdPlayers[i]?.Dispose();
        }
        _createdPlayers.Clear();

        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        GameObject luaGo = _createdLuaManager != null ? _createdLuaManager.gameObject : null;
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null && _createdObjects[i] != luaGo)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        if (_createdLuaManager != null)
        {
            _createdLuaManager.Dispose();
            _createdLuaManager = null;
        }
        if (luaGo != null)
        {
            UnityEngine.Object.DestroyImmediate(luaGo);
        }

        EditorTestResetUtility.ResetLuaAndModStaticState();
        EditorTestResetUtility.ResetTransientSingletons();
    }

    private GameMap CreateTestGameMap(int width = 8, int height = 3)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap_Card134"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        InvokePrivateMethod(gameMap, "Awake");

        GameObject tilePrefab = Track(new GameObject("TilePrefab_Card134", typeof(Tile)));
        gameMap.prefabTile = tilePrefab;

        MapDataSO mapData = Track(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = width;
        mapData.height = height;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.InitializeGrid();
        for (int i = 0; i < mapData.cells.Count; i++)
        {
            mapData.cells[i].terrainID = "Floor";
        }

        gameMap.TileCreateByMapData(mapData);
        SetStaticAutoProperty<GameMap>("current", gameMap);
        return gameMap;
    }

    private Player CreateTestPlayer(Tile startTile = null, float hp = 100f)
    {
        GameObject playerGo = Track(new GameObject("TestPlayer_Card134"));
        Character ch = playerGo.AddComponent<Character>();
        InvokePrivateMethod(ch, "Awake");
        ch.faction = CharacterFaction.Player;
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = hp,
            maxStamina = 120f,
            staminaRegenPerSecond = 40f,
            moveStaminaCost = 4
        });

        if (startTile != null)
        {
            ch.characterMove.SetCurrentTile(startTile, triggerTileHazards: false, moveFlags: MoveFlag.Normal);
            ch.transform.position = startTile.transform.position;
        }

        Player player = new Player(ch);
        _createdPlayers.Add(player);
        return player;
    }

    private Character CreateTestEnemy(string name = "TestEnemy", Tile startTile = null, float hp = 100f)
    {
        GameObject enemyGo = Track(new GameObject(name));
        Character ch = enemyGo.AddComponent<Character>();
        InvokePrivateMethod(ch, "Awake");
        ch.faction = CharacterFaction.Enemy;
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = hp,
            maxStamina = 120f,
            staminaRegenPerSecond = 30f,
            moveStaminaCost = 4
        });

        if (startTile != null)
        {
            ch.characterMove.SetCurrentTile(startTile, triggerTileHazards: false, moveFlags: MoveFlag.Normal);
            ch.transform.position = startTile.transform.position;
        }

        return ch;
    }

    private Card CreateCoreCard(string cardId, Character owner)
    {
        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue(cardId, out CardData data), $"카드 '{cardId}'를 찾을 수 없습니다.");
        Card card = ModObjectFactory.CreateCard(data, owner);
        _createdCards.Add(card);
        return card;
    }

    [Test]
    public void MoveFlagDash_OnlyDashAccumulatesStack_NormalTeleportForcedExcluded()
    {
        Assert.AreEqual((MoveFlag)(1 << 3), MoveFlag.Dash, "MoveFlag.Dash는 1 << 3 비트여야 합니다.");
        Assert.AreEqual(CombatVFXPresetRegistry.DashDustId, CharacterMove.ResolveMoveDustPreset(MoveFlag.Dash, 1.0f));

        GameMap map = CreateTestGameMap(8, 3);
        Player player = CreateTestPlayer(map.GetTile(1, 1));
        Character ch = player.character;

        // 일반 이동 / 순간이동 / 강제 이동은 dashMoveStack을 증가시키지 않아야 함
        Assert.IsTrue(ch.characterMove.StepToTile(map.GetTile(2, 1), MoveFlag.Normal, triggerTileHazards: false));
        Assert.AreEqual(0, ch.dashMoveStack);

        ch.characterMove.SetCurrentTile(map.GetTile(3, 1), triggerTileHazards: false, moveFlags: MoveFlag.Teleport);
        Assert.AreEqual(0, ch.dashMoveStack);

        ch.ForcedMoveInDirection(LookDirection.East, 1);
        Assert.AreEqual(0, ch.dashMoveStack);

        // DashInDirection -> DashToTile(MoveFlag.Dash) 2칸 이동 시 2 누적
        ch.characterMove.SetCurrentTile(map.GetTile(1, 1), triggerTileHazards: false);
        int moved = ch.DashInDirection(LookDirection.East, 2);
        Assert.AreEqual(2, moved);
        Assert.AreEqual(2, ch.dashMoveStack, "DashInDirection 2칸 시 dashMoveStack이 2여야 합니다.");

        // 1칸 추가 대시 시 3으로 누적 (초기화되지 않음)
        ch.characterMove.StopMoving();
        ch.characterMove.SetCurrentTile(map.GetTile(3, 1), triggerTileHazards: false);
        int moved2 = ch.DashToTile(map.GetTile(4, 1));
        Assert.AreEqual(1, moved2);
        Assert.AreEqual(3, ch.dashMoveStack, "턴 내 다중 대시는 스택이 누적되어야 합니다.");

        // ResetCharacterForBattle 시 0 초기화
        ch.ResetCharacterForBattle();
        Assert.AreEqual(0, ch.dashMoveStack);
    }

    [Test]
    public void Juggernaut_EligibilityAndFirstHitChargeInjection()
    {
        Player player = CreateTestPlayer();
        Character ch = player.character;
        Character enemy = CreateTestEnemy("Enemy", hp: 200f);

        Card strike = CreateCoreCard("검격", ch);
        Card breakthrough = CreateCoreCard("돌파", ch);
        Card cleave = CreateCoreCard("대검 휩쓸기", ch);
        Card juggernautCard = CreateCoreCard("폭주기관차", ch);

        Assert.IsTrue(Character.IsJuggernautChargeEligible(strike), "단일 근접 공격(검격)은 Charge 주입 대상이어야 합니다.");
        Assert.IsFalse(Character.IsJuggernautChargeEligible(breakthrough), "기존 [keyword.Charge] 카드(돌파)는 제외되어야 합니다.");
        Assert.IsFalse(Character.IsJuggernautChargeEligible(cleave), "광역기(대검 휩쓸기)는 제외되어야 합니다.");
        Assert.IsFalse(Character.IsJuggernautChargeEligible(juggernautCard), "스킬 카드는 제외되어야 합니다.");

        // Preview 시에는 pendingJuggernautChargeInjection이 소비되지 않아야 함
        ch.pendingJuggernautChargeInjection = true;
        ch.BeginCardDamageTracking();

        DamageInfo previewInfo = enemy.TakeDamage(new DamageInfo(ch, enemy, 10f, DamageFlag.Preview));
        Assert.IsTrue(previewInfo.damageFlags.HasFlag(DamageFlag.Charge), "Preview 타격에도 Charge 플래그가 반영되어야 합니다.");
        Assert.IsTrue(ch.pendingJuggernautChargeInjection, "Preview 시에는 pendingJuggernautChargeInjection이 소비되지 않아야 합니다.");
        Assert.AreEqual(0f, ch.lastCardTotalDamage, 0.01f, "Preview 피해는 lastCardTotalDamage에 합산되지 않아야 합니다.");

        // 자해(HPLoss/caster==target)에는 미주입·미합산
        ch.TakeDamage(new DamageInfo(ch, ch, 5f, DamageFlag.HPLoss));
        Assert.IsTrue(ch.pendingJuggernautChargeInjection);
        Assert.AreEqual(0f, ch.lastCardTotalDamage, 0.01f);

        // 다단히트: 1타에만 Charge 주입 + 소비, 2타는 Normal 유지
        DamageInfo hit1 = enemy.TakeDamage(new DamageInfo(ch, enemy, 10f, DamageFlag.Normal));
        Assert.IsTrue(hit1.damageFlags.HasFlag(DamageFlag.Charge), "첫 타격에는 Charge가 주입되어야 합니다.");
        Assert.IsFalse(ch.pendingJuggernautChargeInjection, "첫 타격 후 플래그가 소비되어야 합니다.");

        DamageInfo hit2 = enemy.TakeDamage(new DamageInfo(ch, enemy, 8f, DamageFlag.Normal));
        Assert.IsFalse(hit2.damageFlags.HasFlag(DamageFlag.Charge), "두 번째 타격에는 Charge가 주입되지 않아야 합니다.");

        // 충돌/반사 피해는 합산 제외
        enemy.TakeDamage(new DamageInfo(ch, enemy, 7f, DamageFlag.Collision));
        ch.EndCardDamageTracking();

        Assert.AreEqual(18f, ch.lastCardTotalDamage, 0.01f, "직접 타격 10+8=18만 lastCardTotalDamage에 합산되어야 합니다.");
    }

    [Test]
    public void Juggernaut_AfterUseCard_UsesTotalDamageForCollisionAndDashesForward()
    {
        GameMap map = CreateTestGameMap(5, 3);
        // (1,1) 플레이어 -> East -> (2,1) 적 -> East -> (3,1) 벽
        Tile playerTile = map.GetTile(1, 1);
        Tile enemyTile = map.GetTile(2, 1);
        Tile wallTile = map.GetTile(3, 1);
        wallTile.terrainType = TerrainType.Wall;

        Player player = CreateTestPlayer(playerTile);
        Character ch = player.character;
        ch.characterMove.SetFacingDirection(LookDirection.East, true);
        Character enemy = CreateTestEnemy("WallEnemy", enemyTile, hp: 100f);

        ch.curStamina = 12f;
        ch.TakeEffect(ch, "Juggernaut", 1, 1f);
        Assert.IsTrue(ch.isJuggernautActive, "Juggernaut 부여 시 isJuggernautActive가 true여야 합니다.");
        Assert.AreEqual(0, ch.GetAffordableMoveTiles(), "Juggernaut 부여 시 자발적 이동 가능 칸수가 0이어야 합니다.");

        // 벽 충돌 검증: 직전 카드 총 피해 20 -> 벽 충돌 50% = 10
        Card strike = CreateCoreCard("검격", ch);
        ch.lastCardTotalDamage = 20f;
        CardInfo afterInfo = new CardInfo(ch, new List<Character> { enemy }, enemyTile.GetCoord(), strike, CardFlag.Normal);
        CombatEventDispatcher.DispatchAfterUseCard(ch.eventBus, afterInfo);

        Assert.AreEqual(90f, enemy.curHealth, 0.01f, "직전 카드 총 피해 20의 50%인 10의 벽 충돌 피해가 적용되어야 합니다.");

        // 열린 공간에서 재검증: 앞 적이 1칸 밀려나고 시전자가 1칸 Dash 전진해 dashMoveStack +1
        wallTile.terrainType = TerrainType.Walkable;
        ch.dashMoveStack = 0;
        ch.lastCardTotalDamage = 10f;
        CombatEventDispatcher.DispatchAfterUseCard(ch.eventBus, afterInfo);

        Assert.AreSame(wallTile, enemy.characterMove.GetCurrentTile(), "앞 적이 1칸 밀려나야 합니다.");
        Assert.AreEqual(1, ch.dashMoveStack, "폭주기관차 후속 1칸 전진이 Dash로 분류되어 dashMoveStack이 1 증가해야 합니다.");

        // Juggernaut 제거 시 isJuggernautActive false
        Effect juggernautEffect = ch.effectManager.GetEffect("Juggernaut");
        Assert.IsNotNull(juggernautEffect);
        ch.effectManager.RemoveEffect(juggernautEffect);
        Assert.IsFalse(ch.isJuggernautActive, "Juggernaut 제거 시 isJuggernautActive가 false여야 합니다.");
    }

    [Test]
    public void ChargerSpur_AccumulatesConsumesOnCharge_PreservesOnPreviewAndNormal()
    {
        GameMap map = CreateTestGameMap(5, 3);
        Player player = CreateTestPlayer(map.GetTile(1, 1));
        Character ch = player.character;
        ch.characterMove.SetFacingDirection(LookDirection.East, true);
        // 적이 East를 바라보게 하면 플레이어(West쪽)가 정후면(1.5x)이 되므로, West를 바라보게 해서 정면(1.0x) 유지
        Character enemy = CreateTestEnemy("SpurEnemy", map.GetTile(2, 1), hp: 200f);
        enemy.characterMove.SetFacingDirection(LookDirection.West, true);

        player.AddRelic("돌격수의 박차");
        ch.AddDashMoveStack(1);
        ch.AddDashMoveStack(2);
        Assert.AreEqual(3, ch.dashMoveStack);

        // 일반 공격에는 미적용·미소비
        DamageInfo normalHit = enemy.TakeDamage(new DamageInfo(ch, enemy, 10f, DamageFlag.Normal));
        Assert.AreEqual(10f, normalHit.finalDamageAmount, 0.01f);
        Assert.AreEqual(3, ch.dashMoveStack);

        // 폭주기관차 + 단일 근접 공격 프리뷰: Charge 판정 + 박차(3*6=+18) 반영, 스택 미소비
        ch.TakeEffect(ch, "Juggernaut", 1, 1f);
        ch.TakeEffect(ch, "Thorns", 2, 999f);
        Card strike = CreateCoreCard("검격", ch);
        float baseStrikeDmg = strike.GetEffectiveValue("damage");

        bool ok = CombatFacing.TrySimulateCardDamagePreview(ch, enemy, strike, enemy.GetGridPosition(), out DamagePreviewInfo preview);
        Assert.IsTrue(ok);
        Assert.AreEqual(Mathf.RoundToInt(baseStrikeDmg + 18f + 2f), preview.expectedDamage, "프리뷰에 Charge 판정(박차 +18, 가시 +2)이 반영되어야 합니다.");
        Assert.AreEqual(3, ch.dashMoveStack, "프리뷰 시 dashMoveStack이 소비되지 않아야 합니다.");

        // 실제 Charge 공격: +18(박차) + 2(가시) 반영 및 스택 전량 소비
        DamageInfo chargeHit = enemy.TakeDamage(new DamageInfo(ch, enemy, 10f, DamageFlag.Charge));
        Assert.AreEqual(30f, chargeHit.finalDamageAmount, 0.01f);
        Assert.AreEqual(0, ch.dashMoveStack);

        // 다음 Charge 공격: 스택 0이므로 가시(+2)만 적용
        DamageInfo chargeHit2 = enemy.TakeDamage(new DamageInfo(ch, enemy, 10f, DamageFlag.Charge));
        Assert.AreEqual(12f, chargeHit2.finalDamageAmount, 0.01f);
    }

    private static void SetStaticAutoProperty<TTarget>(string propName, object value)
    {
        FieldInfo backing = typeof(TTarget).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backing != null) backing.SetValue(null, value);
    }

    private static void SetStaticField<TTarget>(string fieldName, object value)
    {
        FieldInfo field = typeof(TTarget).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null) field.SetValue(null, value);
    }

    private static void InvokeStaticMethod<TTarget>(string methodName)
    {
        InvokeStaticMethod(typeof(TTarget), methodName);
    }

    private static void InvokeStaticMethod(Type type, string methodName)
    {
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        method?.Invoke(null, null);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        method?.Invoke(target, args);
    }
}
