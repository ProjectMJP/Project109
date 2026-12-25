using System;
using System.Collections.Generic;
using System.Reflection;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using XLua;

[TestFixture]
public class DamageCollisionIntentAlignmentTests
{
    private sealed class StubChargeBonusListener : IOnBeforeDealDamage
    {
        private readonly float _bonus;
        public bool SawPreviewFlag { get; private set; }
        public int TriggerCount { get; private set; }

        public StubChargeBonusListener(float bonus)
        {
            _bonus = bonus;
        }

        public void OnBeforeDealDamage(ref DamageInfo info)
        {
            TriggerCount++;
            SawPreviewFlag = (info.damageFlags & DamageFlag.Preview) != 0;
            if ((info.damageFlags & DamageFlag.Charge) != 0)
            {
                info.baseDamageAmount += _bonus;
            }
        }
    }

    private sealed class StubStrengthListener : IOnBeforeDealDamage
    {
        private readonly float _bonus;
        public int TriggerCount { get; private set; }

        public StubStrengthListener(float bonus)
        {
            _bonus = bonus;
        }

        public void OnBeforeDealDamage(ref DamageInfo info)
        {
            TriggerCount++;
            info.baseDamageAmount += _bonus;
        }
    }

    private sealed class StubVulnerableListener : IOnBeforeTakeDamage
    {
        private readonly float _mult;
        public int TriggerCount { get; private set; }

        public StubVulnerableListener(float mult)
        {
            _mult = mult;
        }

        public void OnBeforeTakeDamage(ref DamageInfo info)
        {
            TriggerCount++;
            info.damageMultiplier *= _mult;
        }
    }

    private sealed class StubThornsListener : IOnAfterTakeDamage
    {
        private readonly Character _owner;
        private readonly float _reflectDamage;
        public int TriggerCount { get; private set; }

        public StubThornsListener(Character owner, float reflectDamage)
        {
            _owner = owner;
            _reflectDamage = reflectDamage;
        }

        public void OnAfterTakeDamage(DamageInfo info)
        {
            if (info.caster != null && !info.damageFlags.HasFlag(DamageFlag.NoTargetEvents))
            {
                TriggerCount++;
                info.caster.TakeDamage(new DamageInfo(_owner, info.caster, _reflectDamage, DamageFlag.Reflected));
            }
        }
    }

    private sealed class StubShieldBreakListener : IOnBreakShield, IOnShieldBroken
    {
        public int BreakShieldCount { get; private set; }
        public int ShieldBrokenCount { get; private set; }

        public void OnBreakShield(DamageInfo info)
        {
            BreakShieldCount++;
        }

        public void OnShieldBroken(DamageInfo info)
        {
            ShieldBrokenCount++;
        }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<LuaTable> _createdLuaTables = new List<LuaTable>();
    private readonly List<NPCUnitController> _createdNpcControllers = new List<NPCUnitController>();
    private LuaEnv _luaEnv;

    [TearDown]
    public void TearDown()
    {
        CombatFacing.ClearActiveCastSession();
        CombatResolutionBarrier.ResetAll();
        CharacterMove.StopAllActiveForcedMoveVisuals();

        for (int i = _createdNpcControllers.Count - 1; i >= 0; i--)
        {
            _createdNpcControllers[i]?.Dispose();
        }
        _createdNpcControllers.Clear();

        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);

        for (int i = _createdLuaTables.Count - 1; i >= 0; i--)
        {
            _createdLuaTables[i]?.Dispose();
        }
        _createdLuaTables.Clear();

        if (_luaEnv != null)
        {
            _luaEnv.FullGc();
            _luaEnv.Dispose();
            _luaEnv = null;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null) _createdObjects.Add(obj);
        return obj;
    }

    private GameMap CreateTestGameMap(int width = 7, int height = 5)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
        InvokePrivateMethod(gameMap, "Awake");

        GameObject tilePrefab = Track(new GameObject("TilePrefab", typeof(Tile)));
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
        return gameMap;
    }

    private Character CreateTestCharacter(string name, CharacterFaction faction, Tile startTile = null, float maxHp = 100f, int moveRange = 3)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        InvokePrivateMethod(character, "Awake");
        character.faction = faction;
        character.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveRange = moveRange
        });

        if (startTile != null)
        {
            character.characterMove.SetCurrentTile(startTile, triggerTileHazards: false);
            go.transform.position = startTile.transform.position;
        }

        return character;
    }

    private LuaEnv EnsureLuaEnv()
    {
        if (_luaEnv == null)
        {
            _luaEnv = new LuaEnv();
        }
        return _luaEnv;
    }

    private static void InvokePrivateMethod(object instance, string methodName)
    {
        MethodInfo method = instance.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{instance.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(instance, null);
    }

    private static void SetStaticAutoProperty<T>(string propName, object value)
    {
        PropertyInfo prop = typeof(T).GetProperty(propName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null && prop.SetMethod != null)
        {
            prop.SetMethod.Invoke(null, new[] { value });
            return;
        }

        FieldInfo backingField = typeof(T).GetField($"<{propName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backingField != null)
        {
            backingField.SetValue(null, value);
        }
    }

    [Test]
    public void DamageFlag_CollisionAndReflected_AreIndependentBits()
    {
        Assert.AreNotEqual(0, (int)DamageFlag.Reflected);
        Assert.AreNotEqual(0, (int)DamageFlag.Collision);
        Assert.AreEqual(0, (int)(DamageFlag.Reflected & DamageFlag.Collision));
        Assert.AreEqual(0, (int)(DamageFlag.Reflected & DamageFlag.NoCasterEvents));
        Assert.AreEqual(0, (int)(DamageFlag.Reflected & DamageFlag.NoTargetEvents));
        Assert.AreEqual(0, (int)(DamageFlag.Collision & DamageFlag.NoCasterEvents));
        Assert.AreEqual(0, (int)(DamageFlag.Collision & DamageFlag.NoTargetEvents));
        Assert.IsFalse(DamageFlag.NoEvents.HasFlag(DamageFlag.IgnoreShield));
        Assert.IsTrue(DamageFlag.HPLoss.HasFlag(DamageFlag.IgnoreShield));
    }

    [Test]
    public void TakeDamage_Stage3_RoundsToIntAndClampsNegativeToZero()
    {
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, maxHp: 100f);

        // 7 * 1.25 = 8.75 -> RoundToInt = 9
        DamageInfo roundUpInfo = new DamageInfo(null, target, 7f, DamageFlag.Normal);
        roundUpInfo.damageMultiplier = 1.25f;
        roundUpInfo = target.TakeDamage(roundUpInfo);
        Assert.AreEqual(9f, roundUpInfo.finalDamageAmount);
        Assert.AreEqual(91f, target.curHealth);

        // 10 * 1.24 = 12.4 -> RoundToInt = 12
        DamageInfo roundDownInfo = new DamageInfo(null, target, 10f, DamageFlag.Normal);
        roundDownInfo.damageMultiplier = 1.24f;
        roundDownInfo = target.TakeDamage(roundDownInfo);
        Assert.AreEqual(12f, roundDownInfo.finalDamageAmount);
        Assert.AreEqual(79f, target.curHealth);

        // 음수 base / 음수 배율 -> 0 클램프 (체력 회복/증가 금지)
        DamageInfo negBaseInfo = new DamageInfo(null, target, -15f, DamageFlag.Normal);
        negBaseInfo = target.TakeDamage(negBaseInfo);
        Assert.AreEqual(0f, negBaseInfo.finalDamageAmount);
        Assert.AreEqual(79f, target.curHealth);

        // [163] 음수 배율은 체력 회복/증가 및 0배 완전 면역을 금지하고 Character.MinDamageMultiplier 하한을 적용
        DamageInfo negMultInfo = new DamageInfo(null, target, 20f, DamageFlag.Normal);
        negMultInfo.damageMultiplier = -2f;
        negMultInfo = target.TakeDamage(negMultInfo);
        int expectedMinDamage = Mathf.RoundToInt(20f * Character.MinDamageMultiplier);
        Assert.AreEqual(Character.MinDamageMultiplier, negMultInfo.damageMultiplier, 0.0001f);
        Assert.AreEqual(expectedMinDamage, negMultInfo.finalDamageAmount);
        Assert.AreEqual(79f - expectedMinDamage, target.curHealth);
    }

    [Test]
    public void TakeDamage_ShieldPierceRatio_SplitsShieldAndHpDamage()
    {
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, maxHp: 100f);
        target.TakeShield(new ShieldInfo(target, target, 15f, 1));

        // 20 피해, 50% 실드 관통: 10은 HP 직격 + 10은 실드 상쇄(실드 15 -> 5)
        DamageInfo info = new DamageInfo(null, target, 20f, DamageFlag.Normal);
        info.shieldPierceRatio = 0.5f;
        info = target.TakeDamage(info);

        Assert.AreEqual(20f, info.finalDamageAmount);
        Assert.AreEqual(10f, info.shieldDamageAmount);
        Assert.AreEqual(10f, info.hpDamageAmount);
        Assert.IsFalse(info.isBlocked);
        Assert.IsFalse(info.isShieldBroken);
        Assert.AreEqual(5f, target.shield);
        Assert.AreEqual(90f, target.curHealth);
    }

    [Test]
    public void TakeDamage_ShieldMultiplier_BreaksShieldWithoutInflatingHpOverflow()
    {
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, maxHp: 100f);
        target.TakeShield(new ShieldInfo(target, target, 20f, 1));

        // 20 피해, shieldMultiplier = 2.0:
        // 실드 20 파괴에 기본 피해 10만 소모 -> 남은 기본 피해 10만 체력에 적용 (20이 아님!)
        DamageInfo breakInfo = new DamageInfo(null, target, 20f, DamageFlag.Normal);
        breakInfo.shieldMultiplier = 2.0f;
        breakInfo = target.TakeDamage(breakInfo);

        Assert.IsTrue(breakInfo.isShieldBroken);
        Assert.AreEqual(20f, breakInfo.shieldDamageAmount);
        Assert.AreEqual(10f, breakInfo.hpDamageAmount);
        Assert.AreEqual(0f, target.shield);
        Assert.AreEqual(90f, target.curHealth);

        // 실드가 더 큰 경우: 10 피해 * 2.0 = 20 실드 차감 (30 -> 10), HP 피해 0
        target.TakeShield(new ShieldInfo(target, target, 30f, 1));
        DamageInfo absorbInfo = new DamageInfo(null, target, 10f, DamageFlag.Normal);
        absorbInfo.shieldMultiplier = 2.0f;
        absorbInfo = target.TakeDamage(absorbInfo);

        Assert.IsFalse(absorbInfo.isShieldBroken);
        Assert.IsTrue(absorbInfo.isBlocked);
        Assert.AreEqual(20f, absorbInfo.shieldDamageAmount);
        Assert.AreEqual(0f, absorbInfo.hpDamageAmount);
        Assert.AreEqual(10f, target.shield);
        Assert.AreEqual(90f, target.curHealth);
    }

    [Test]
    public void TakeDamage_HealthMultiplier_ScalesOnlyPostShieldHpDamage()
    {
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, maxHp: 100f);
        target.TakeShield(new ShieldInfo(target, target, 10f, 1));

        // 20 피해 -> 실드 10 파괴 후 잔여 10에 healthMultiplier 1.5 적용 -> 15 HP 피해
        DamageInfo info = new DamageInfo(null, target, 20f, DamageFlag.Normal);
        info.healthMultiplier = 1.5f;
        info = target.TakeDamage(info);

        Assert.IsTrue(info.isShieldBroken);
        Assert.AreEqual(10f, info.shieldDamageAmount);
        Assert.AreEqual(15f, info.hpDamageAmount);
        Assert.AreEqual(0f, target.shield);
        Assert.AreEqual(85f, target.curHealth);
    }

    [Test]
    public void KnockbackCollision_WallDeals50Percent_BlocksDoubleScalingThornsAndRotation()
    {
        GameMap map = CreateTestGameMap(5, 3);
        // (1,1) 시전자 -> (2,1) 대상 -> (3,1) 벽
        map.GetTile(3, 1).terrainType = TerrainType.Wall;

        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, map.GetTile(1, 1), maxHp: 100f);
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, map.GetTile(2, 1), maxHp: 100f);

        // 대상이 동쪽(East)을 바라보고 있어 서쪽(1,1) 공격은 정후면 1.5x
        target.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        var strength = new StubStrengthListener(2f);
        var vulnerable = new StubVulnerableListener(1.5f);
        var thorns = new StubThornsListener(target, 5f);
        caster.eventBus.Add<IOnBeforeDealDamage>(strength);
        target.eventBus.Add<IOnBeforeTakeDamage>(vulnerable);
        target.eventBus.Add<IOnAfterTakeDamage>(thorns);

        // 1. 선행 공격: (10 + 2) * 1.5(정후면) * 1.5(취약) = 27
        DamageInfo hitInfo = target.TakeDamage(new DamageInfo(caster, target, 10f, DamageFlag.Normal));
        Assert.AreEqual(27f, hitInfo.finalDamageAmount);
        Assert.AreEqual(73f, target.curHealth);
        Assert.AreEqual(1, thorns.TriggerCount);
        Assert.AreEqual(95f, caster.curHealth); // 선행 공격에만 가시 반사 5 발동

        // 충돌 시 피격 회전 여부를 검증하기 위해 시선을 다시 East로 세팅하고 실드 4 부여
        target.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);
        target.TakeShield(new ShieldInfo(target, target, 4f, 1));

        // 2. 넉백 벽 충돌: 선행 finalDamageAmount(27)의 50% = RoundToInt(13.5) = 14
        // 힘(+2), 취약(1.5x), 정후면(1.5x), 가시, 피격 회전 모두 전면 제외 + 실드 4 상쇄 -> HP 10 차감(73 -> 63)
        bool collided = target.KnockbackFrom(caster, 1, hitInfo.finalDamageAmount);
        Assert.IsTrue(collided);
        Assert.AreEqual(0f, target.shield);
        Assert.AreEqual(63f, target.curHealth, "벽 충돌 50%(14)에서 실드 4 상쇄 후 HP 10만 차감되어야 합니다 (이중 배율 금지).");
        Assert.AreEqual(1, strength.TriggerCount, "충돌 피해에는 공격자 힘 이벤트가 재발동하면 안 됩니다.");
        Assert.AreEqual(1, vulnerable.TriggerCount, "충돌 피해에는 피격자 취약 이벤트가 재발동하면 안 됩니다.");
        Assert.AreEqual(1, thorns.TriggerCount, "충돌 피해에는 가시 반사가 재발동하면 안 됩니다.");
        Assert.AreEqual(95f, caster.curHealth, "충돌 피해로 시전자가 추가 반사 피해를 입으면 안 됩니다.");
        Assert.AreEqual(LookDirection.East, target.characterMove.facingDirection, "충돌 피해로는 피격 회전이 발생하면 안 됩니다.");
        Assert.IsFalse(target.effectManager.HasEffect("Stun"), "벽 충돌 기본 기절은 부여되지 않아야 합니다.");
    }

    [Test]
    public void KnockbackCollision_UnitDeals25PercentToBothUnits_WithShieldAbsorptionAndNoDoubleScaling()
    {
        GameMap map = CreateTestGameMap(6, 3);
        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, map.GetTile(1, 1), maxHp: 100f);
        Character pushedUnit = CreateTestCharacter("Pushed", CharacterFaction.Enemy, map.GetTile(2, 1), maxHp: 100f);
        Character backUnit = CreateTestCharacter("BackUnit", CharacterFaction.Enemy, map.GetTile(3, 1), maxHp: 100f);

        pushedUnit.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);
        backUnit.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        var vulnPushed = new StubVulnerableListener(1.5f);
        var vulnBack = new StubVulnerableListener(1.5f);
        pushedUnit.eventBus.Add<IOnBeforeTakeDamage>(vulnPushed);
        backUnit.eventBus.Add<IOnBeforeTakeDamage>(vulnBack);

        backUnit.TakeShield(new ShieldInfo(backUnit, backUnit, 2f, 1));

        // 선행 공격 최종 피해 20 기준 -> 유닛 충돌 양쪽 각 25% = 5
        bool collided = pushedUnit.KnockbackFrom(caster, 1, collisionBaseDamage: 20f);
        Assert.IsTrue(collided);

        // pushedUnit: HP 100 - 5 = 95 (취약/정후면 이중 배율 없음)
        Assert.AreEqual(95f, pushedUnit.curHealth);
        // backUnit: 실드 2 상쇄 + HP 3 차감 -> HP 97
        Assert.AreEqual(0f, backUnit.shield);
        Assert.AreEqual(97f, backUnit.curHealth);
        Assert.AreEqual(0, vulnPushed.TriggerCount);
        Assert.AreEqual(0, vulnBack.TriggerCount);
        Assert.AreEqual(LookDirection.East, pushedUnit.characterMove.facingDirection);
        Assert.AreEqual(LookDirection.East, backUnit.characterMove.facingDirection);
    }

    [Test]
    public void EnemyIntent_RefreshIntentState_AppliesCombatFacing15xFromPlannedMoveTile()
    {
        GameMap map = CreateTestGameMap(7, 3);
        // 플레이어는 (4,1)에서 East를 바라봄 -> 서쪽(3,1)에서 공격받으면 정후면(DirectBack, 1.5x)
        Character player = CreateTestCharacter("Player", CharacterFaction.Player, map.GetTile(4, 1), maxHp: 100f);
        player.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        // 적은 (2,1)에 위치, 이동력 2 -> 근접 공격(사거리 1, 피해 10)을 위해 (3,1)로 이동 예정(plannedMoveTile = (3,1))
        Character enemy = CreateTestCharacter("Enemy", CharacterFaction.Enemy, map.GetTile(2, 1), maxHp: 50f, moveRange: 2);
        enemy.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        CardData meleeCard = new CardData
        {
            cardName = "test_enemy_melee",
            displayName = "테스트 근접 공격",
            cardType = "Attack",
            targetType = "SingleEnemy",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            baseValues = new Dictionary<string, float> { { "damage", 10f } }
        };

        LuaEnv lua = EnsureLuaEnv();
        object[] res = lua.DoString("return { ChooseCard = function(self, c) return 'test_enemy_melee' end }");
        LuaTable aiProto = (LuaTable)res[0];
        _createdLuaTables.Add(aiProto);

        NPCUnitData unitData = new NPCUnitData
        {
            unitId = "test_enemy",
            displayName = "테스트 적",
            luaPrototype = aiProto
        };

        NPCUnitController controller = new NPCUnitController(enemy, unitData, id => id == meleeCard.ID ? meleeCard : null);
        _createdNpcControllers.Add(controller);

        // 1. 이동 예정 타일 (3,1) 기준 플레이어(4,1, East) 정후면 공격 -> 10 * 1.5 = 15
        Assert.IsTrue(controller.CurrentIntent.isValid);
        Assert.AreEqual(EnemyIntentType.AttackMove, controller.CurrentIntent.intentType);
        Assert.IsNotNull(controller.CurrentIntent.plannedMoveTile);
        Assert.AreEqual(new Vector2Int(3, 1), controller.CurrentIntent.plannedMoveTile.GetCoord());
        Assert.AreEqual(15, controller.CurrentIntent.estimatedValue, "plannedMoveTile 기준 정후면 1.5x 보정(15)이 Intent에 반영되어야 합니다.");

        // 2. 플레이어가 West(적 방향)를 바라보도록 회전 -> 정면(DirectFront, 1.0x) -> 10으로 갱신
        player.characterMove.SetFacingDirection(LookDirection.West, updateRotation: false);
        controller.RefreshIntentState(isTurnStart: false);
        Assert.AreEqual(10, controller.CurrentIntent.estimatedValue, "정면 대치 시 Intent 예상 피해는 1.0x(10)여야 합니다.");
    }

    [Test]
    public void DamagePreviewAndIntent_MatchActualDamage_WithFlatBonusAndJuggernautChargeWithoutConsuming()
    {
        GameMap map = CreateTestGameMap(7, 3);
        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, map.GetTile(2, 1), maxHp: 100f, moveRange: 2);
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, map.GetTile(3, 1), maxHp: 200f, moveRange: 2);

        caster.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);
        target.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        var chargeListener = new StubChargeBonusListener(4f);
        var vulnListener = new StubVulnerableListener(1.5f);
        caster.eventBus.Add<IOnBeforeDealDamage>(chargeListener);
        target.eventBus.Add<IOnBeforeTakeDamage>(vulnListener);

        caster.nextAttackFlatDamageBonusThisTurn = 6;
        caster.pendingJuggernautChargeInjection = true;

        CardData meleeData = new CardData
        {
            cardName = "test_preview_sync_strike",
            displayName = "테스트 동기화 타격",
            cardType = "Attack",
            targetType = "Directional",
            targetMinDistance = 1,
            targetMaxDistance = 1,
            baseValues = new Dictionary<string, float> { { "damage", 10f } }
        };
        Card card = new Card(meleeData, caster, null, -1);

        // 1. TrySimulateCardDamagePreview: (10 + 6 + 4) * 1.5(정후면) * 1.5(취약) = 45, 플래그 미소비
        bool simulated = CombatFacing.TrySimulateCardDamagePreview(caster, target, card, target.GetGridPosition(), out DamagePreviewInfo preview);
        Assert.IsTrue(simulated);
        Assert.IsTrue(preview.isValid);
        Assert.AreEqual(45, preview.expectedDamage);
        Assert.IsTrue(chargeListener.SawPreviewFlag, "프리뷰 시뮬레이션은 DamageFlag.Preview를 전달해야 합니다.");
        Assert.AreEqual(6, caster.nextAttackFlatDamageBonusThisTurn, "프리뷰가 nextAttackFlatDamageBonusThisTurn을 소비하면 안 됩니다.");
        Assert.IsTrue(caster.pendingJuggernautChargeInjection, "프리뷰가 pendingJuggernautChargeInjection을 소비하면 안 됩니다.");

        // 2. 실제 TakeDamage와 완전 일치 및 소비 확인
        DamageInfo actual = target.TakeDamage(new DamageInfo(caster, target, 10f, DamageFlag.Normal));
        Assert.AreEqual(preview.expectedDamage, actual.finalDamageAmount, "프리뷰 예상 피해와 실제 확정 피해가 100% 일치해야 합니다.");
        Assert.AreEqual(0, caster.nextAttackFlatDamageBonusThisTurn, "실제 공격 후 nextAttackFlatDamageBonusThisTurn이 소비되어야 합니다.");
        Assert.IsFalse(caster.pendingJuggernautChargeInjection, "실제 공격 후 pendingJuggernautChargeInjection이 소비되어야 합니다.");

        // 3. NPCUnitController.RefreshIntentState도 Preview 플래그와 사전 보정을 부작용 없이 동일 적용 (별도 맵에서 타깃 모호성 차단)
        GameMap intentMap = CreateTestGameMap(5, 3);
        Character enemy = CreateTestCharacter("IntentEnemy", CharacterFaction.Enemy, intentMap.GetTile(1, 1), maxHp: 100f, moveRange: 2);
        Character hero = CreateTestCharacter("IntentHero", CharacterFaction.Player, intentMap.GetTile(2, 1), maxHp: 200f, moveRange: 2);
        enemy.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);
        hero.characterMove.SetFacingDirection(LookDirection.East, updateRotation: false);

        var enemyChargeListener = new StubChargeBonusListener(4f);
        var heroVulnListener = new StubVulnerableListener(1.5f);
        enemy.eventBus.Add<IOnBeforeDealDamage>(enemyChargeListener);
        hero.eventBus.Add<IOnBeforeTakeDamage>(heroVulnListener);
        enemy.nextAttackFlatDamageBonusThisTurn = 6;
        enemy.pendingJuggernautChargeInjection = true;

        LuaEnv lua = EnsureLuaEnv();
        object[] res = lua.DoString("return { ChooseCard = function(self, c) return 'test_preview_sync_strike' end }");
        LuaTable aiProto = (LuaTable)res[0];
        _createdLuaTables.Add(aiProto);

        NPCUnitData unitData = new NPCUnitData
        {
            unitId = "test_intent_sync_enemy",
            displayName = "인텐트 동기화 적",
            luaPrototype = aiProto
        };
        NPCUnitController controller = new NPCUnitController(enemy, unitData, id => id == meleeData.ID ? meleeData : null);
        _createdNpcControllers.Add(controller);

        Assert.IsTrue(controller.CurrentIntent.isValid);
        Assert.AreEqual(45, controller.CurrentIntent.estimatedValue);
        Assert.IsTrue(enemyChargeListener.SawPreviewFlag, "RefreshIntentState는 DamageFlag.Preview를 전달해야 합니다.");
        Assert.AreEqual(6, enemy.nextAttackFlatDamageBonusThisTurn, "RefreshIntentState가 보너스 피해를 소비하면 안 됩니다.");
        Assert.IsTrue(enemy.pendingJuggernautChargeInjection, "RefreshIntentState가 돌진 주입 플래그를 소비하면 안 됩니다.");

        DamageInfo enemyActual = hero.TakeDamage(new DamageInfo(enemy, hero, 10f, DamageFlag.Normal));
        Assert.AreEqual(controller.CurrentIntent.estimatedValue, enemyActual.finalDamageAmount, "Intent 예고 피해와 실제 적 공격 피해가 일치해야 합니다.");
    }

    [Test]
    public void TakeDamage_FractionalShieldPierceRatio_PreservesTotalDamageAndEliminatesDoubleRounding()
    {
        float[] pierceRatios = { 0.1f, 0.25f, 0.33f, 0.35f, 0.5f, 0.67f, 0.75f, 0.9f };
        float[] shields = { 0f, 3f, 5f, 6f, 10f, 50f };

        // 1. 배율 1.0 기준: shieldDamage + hpDamage == totalDamage 불변식 전수 스윕
        for (int totalDmg = 1; totalDmg <= 30; totalDmg++)
        {
            for (int p = 0; p < pierceRatios.Length; p++)
            {
                for (int s = 0; s < shields.Length; s++)
                {
                    Character.ResolveDamageDistribution(
                        totalDmg,
                        shields[s],
                        pierceRatios[p],
                        shieldMult: 1f,
                        healthMult: 1f,
                        out float shieldDmg,
                        out float hpDmg,
                        out bool broken);

                    Assert.AreEqual(
                        totalDmg,
                        shieldDmg + hpDmg,
                        $"totalDmg={totalDmg}, pierce={pierceRatios[p]}, shield={shields[s]}에서 분배 합이 어긋났습니다.");
                    if (shields[s] <= 0f)
                    {
                        Assert.IsFalse(broken);
                        Assert.AreEqual(0f, shieldDmg);
                    }
                }
            }
        }

        // 2. 비단위 배율: totalDamage=10, pierce=0.35, shield=10, shieldMult=1.5, healthMult=1.0
        // 단일 반올림 RoundToInt(6.5 * 1.5) = 10 >= 10 -> 실드 파괴 + 관통 피해 4 보존
        Character.ResolveDamageDistribution(
            totalDamage: 10,
            currentShield: 10f,
            pierceRatio: 0.35f,
            shieldMult: 1.5f,
            healthMult: 1.0f,
            out float nonUnitShieldDmg,
            out float nonUnitHpDmg,
            out bool nonUnitBroken);
        Assert.IsTrue(nonUnitBroken, "단일 반올림 기준 effectiveShieldAttack(10)으로 실드가 파괴되어야 합니다.");
        Assert.AreEqual(10f, nonUnitShieldDmg);
        Assert.AreEqual(4f, nonUnitHpDmg, "실드 파괴 시 관통 피해 3.5 -> 반올림 4가 보존되어야 합니다.");

        // 3. 경계 조건: totalDamage = 0
        Character.ResolveDamageDistribution(0, 10f, 0.5f, 1f, 1f, out float zeroS, out float zeroH, out bool zeroBroken);
        Assert.AreEqual(0f, zeroS);
        Assert.AreEqual(0f, zeroH);
        Assert.IsFalse(zeroBroken);

        // 4. 경계 조건: shieldMult = 0 -> 실드 영역 피해 차단, 관통 피해만 적용
        Character.ResolveDamageDistribution(10, 10f, 0.35f, 0f, 1f, out float smZeroS, out float smZeroH, out bool smZeroBroken);
        Assert.AreEqual(0f, smZeroS);
        Assert.AreEqual(4f, smZeroH);
        Assert.IsFalse(smZeroBroken);

        // 5. 경계 조건: totalDamage = 1, pierceRatio = 0.9 -> nominalPierce=1, effectiveShieldAttack=0 -> 실드 미파괴
        Character.ResolveDamageDistribution(1, 5f, 0.9f, 1f, 1f, out float edgeS, out float edgeH, out bool edgeBroken);
        Assert.AreEqual(0f, edgeS);
        Assert.AreEqual(1f, edgeH);
        Assert.IsFalse(edgeBroken);
    }

    [Test]
    public void TakeDamage_FractionalShieldPierceRatio_IntegratesShieldBreakAndHpDamage()
    {
        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, maxHp: 100f);
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, maxHp: 100f);

        var shieldBreakListener = new StubShieldBreakListener();
        caster.eventBus.Add<IOnBreakShield>(shieldBreakListener);
        target.eventBus.Add<IOnShieldBroken>(shieldBreakListener);

        // 1. 비단위 실드 배율 + 소수점 관통 통합 경로: totalDamage=10, shield=10, pierce=0.35, shieldMult=1.5
        // 단일 반올림 RoundToInt(6.5 * 1.5) = 10 >= 10 -> 실드 파괴 이벤트 발행 + 관통 피해 4 HP 반영
        target.TakeShield(new ShieldInfo(target, target, 10f, 1));
        DamageInfo breakHit = new DamageInfo(caster, target, 10f, DamageFlag.Normal)
        {
            shieldPierceRatio = 0.35f,
            shieldMultiplier = 1.5f,
            healthMultiplier = 1.0f
        };
        breakHit.SetIgnoreFacing();
        breakHit = target.TakeDamage(breakHit);

        Assert.AreEqual(10f, breakHit.finalDamageAmount);
        Assert.AreEqual(10f, breakHit.shieldDamageAmount);
        Assert.AreEqual(4f, breakHit.hpDamageAmount);
        Assert.IsTrue(breakHit.isShieldBroken, "TakeDamage 통합 경로에서 단일 반올림 기준으로 실드가 파괴되어야 합니다.");
        Assert.IsFalse(breakHit.isBlocked);
        Assert.AreEqual(0f, target.shield);
        Assert.AreEqual(96f, target.curHealth);
        Assert.AreEqual(1, shieldBreakListener.BreakShieldCount, "공격자 BreakShield 이벤트가 1회 발행되어야 합니다.");
        Assert.AreEqual(1, shieldBreakListener.ShieldBrokenCount, "피격자 ShieldBroken 이벤트가 1회 발행되어야 합니다.");

        // 2. 단위 배율(1.0/1.0) + 소수점 관통 미파괴 통합 경로: totalDamage=10, shield=10, pierce=0.35
        // nominalPierce=4, effectiveShieldAttack=6 -> shieldDamage(6) + hpDamage(4) == totalDamage(10)
        target.TakeShield(new ShieldInfo(target, target, 10f, 1));
        DamageInfo unitHit = new DamageInfo(caster, target, 10f, DamageFlag.Normal)
        {
            shieldPierceRatio = 0.35f,
            shieldMultiplier = 1.0f,
            healthMultiplier = 1.0f
        };
        unitHit.SetIgnoreFacing();
        unitHit = target.TakeDamage(unitHit);

        Assert.AreEqual(10f, unitHit.finalDamageAmount);
        Assert.AreEqual(6f, unitHit.shieldDamageAmount);
        Assert.AreEqual(4f, unitHit.hpDamageAmount);
        Assert.AreEqual(unitHit.finalDamageAmount, unitHit.shieldDamageAmount + unitHit.hpDamageAmount);
        Assert.IsFalse(unitHit.isShieldBroken);
        Assert.IsFalse(unitHit.isBlocked);
        Assert.AreEqual(4f, target.shield);
        Assert.AreEqual(92f, target.curHealth);
        Assert.AreEqual(1, shieldBreakListener.BreakShieldCount);
        Assert.AreEqual(1, shieldBreakListener.ShieldBrokenCount);
    }
}
