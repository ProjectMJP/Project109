using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using CardTypes;
using EventStructs;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

[TestFixture]
public class CombatHotpathZeroAllocAndGuardrailTests
{
    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private int _savedVSyncCount;
    private int _savedTargetFrameRate;
    private bool _savedAuditLogFlag;

    [SetUp]
    public void SetUp()
    {
        _savedVSyncCount = QualitySettings.vSyncCount;
        _savedTargetFrameRate = Application.targetFrameRate;
        _savedAuditLogFlag = Character.EnableCombatDamageAuditLog;
        FrameRateGuardrail.SetProfilingUncapped(false, applyImmediately: false);
        Character.EnableCombatDamageAuditLog = false;
    }

    [TearDown]
    public void TearDown()
    {
        BattleTargetingPreviewer.OnTimelineTargetingPreviewRequested -= DummyTimelineHandler;
        Character.EnableCombatDamageAuditLog = _savedAuditLogFlag;
        FrameRateGuardrail.SetProfilingUncapped(false, applyImmediately: false);
        QualitySettings.vSyncCount = _savedVSyncCount;
        Application.targetFrameRate = _savedTargetFrameRate;

        FadeableObstacle.ReleaseSharedFadeMaterials();
        CharacterStatusBarUI.ReleaseSharedOutlineMaterials();
        CharacterEffectListUI.ReleaseFallbackSymbolSprites();
        BattleUnitPortraitProvider.ReleaseProceduralEmblems();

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
        _createdObjects.Add(obj);
        return obj;
    }

    private static bool DummyTimelineHandler(IReadOnlyList<Character> targets, Card card) => false;

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private GameMap CreateTestGameMap(int width, int height)
    {
        GameObject mapGo = Track(new GameObject("TestGameMap_Card170"));
        GameMap gameMap = mapGo.AddComponent<GameMap>();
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

    private Character CreateTestCharacter(string name, float maxHp = 100f, float maxStamina = 100f, float staminaRegen = 10f)
    {
        GameObject go = Track(new GameObject(name));
        Character ch = go.AddComponent<Character>();
        ch.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = maxStamina,
            staminaRegenPerSecond = staminaRegen,
            moveRange = 3
        });
        ch.curHealth = maxHp;
        ch.curStamina = 0f;
        ch.shield = 0f;
        ch.isDead = false;
        ch.hasATBTurn = false;
        if (ch.effectManager == null)
        {
            ch.effectManager = new EffectManager(ch);
        }
        return ch;
    }

    private sealed class DummyController : ICharacterController
    {
        public Character controlledCharacter { get; set; }
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    [Test]
    public void BattleManager_Update_BattleTick_AllocatesZeroBytesAfterWarmup()
    {
        BattleManager bm = new BattleManager();
        try
        {
            Character p = CreateTestCharacter("Player_Alloc", maxHp: 100f, maxStamina: 100f, staminaRegen: 1f);
            Character e = CreateTestCharacter("Enemy_Alloc", maxHp: 100f, maxStamina: 100f, staminaRegen: 1f);
            var players = new List<ICharacterController> { new DummyController { controlledCharacter = p } };
            var enemies = new List<ICharacterController> { new DummyController { controlledCharacter = e } };

            bm.InitBattle(players, enemies);
            if (bm.battleState == BattleState.Intro)
            {
                bm.StartCombat();
            }
            p.curStamina = 10f;
            e.curStamina = 10f;

            // Warmup
            bm.Update(0.01f);
            bm.Update(0.01f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                bm.Update(0.001f);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0L, after - before, "전투 정상 상태 BattleManager.Update/BattleTick 루프는 0 B 할당이어야 합니다.");
        }
        finally
        {
            bm.Dispose();
        }
    }

    [Test]
    public void BattleWorldPicker_PickMethods_AllocateZeroBytesAfterWarmup()
    {
        CreateTestGameMap(5, 5);
        GameObject camGo = Track(new GameObject("MainCam_Picker"));
        camGo.tag = "MainCamera";
        camGo.transform.position = new Vector3(2f, 10f, -6f);
        camGo.transform.LookAt(new Vector3(2f, 0f, 2f));
        camGo.AddComponent<Camera>();

        BattleWorldPicker picker = new BattleWorldPicker(null);
        Vector2 screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        // Warmup (camera & layer mask cache initialized)
        picker.GetTileFromScreenPosition(screenCenter);
        picker.TryGetCharacterFromScreenPosition(screenCenter, null, null);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            picker.GetTileFromScreenPosition(screenCenter);
            picker.TryGetCharacterFromScreenPosition(screenCenter, null, null);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.AreEqual(0L, after - before, "BattleWorldPicker 피킹 메서드는 워밍업 후 0 B 할당이어야 합니다.");
    }

    [Test]
    public void BattleTimelinePanel_SameTenthsBucket_SkipsRebindAndAllocatesZeroBytes()
    {
        GameObject panelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UI/Battle/BattleTimelinePanel.prefab");
        Assert.IsNotNull(panelPrefab, "BattleTimelinePanel 프리팹을 찾을 수 없습니다.");

        GameObject panelGo = Track(UnityEngine.Object.Instantiate(panelPrefab));
        BattleTimelinePanel panel = panelGo.GetComponent<BattleTimelinePanel>();
        Assert.IsNotNull(panel);

        BattleManager bm = new BattleManager();
        try
        {
            Character p = CreateTestCharacter("Player_TL", maxHp: 100f, maxStamina: 100f, staminaRegen: 10f);
            Character e = CreateTestCharacter("Enemy_TL", maxHp: 100f, maxStamina: 100f, staminaRegen: 10f);
            bm.InitBattle(
                new List<ICharacterController> { new DummyController { controlledCharacter = p } },
                new List<ICharacterController> { new DummyController { controlledCharacter = e } });

            p.curStamina = 50f;
            e.curStamina = 30f;

            panel.BindBattle(bm);

            // Warmup: initial build populates slots and snapshot caches
            InvokePrivateMethod(panel, "RebuildTimeline");
            InvokePrivateMethod(panel, "RebuildTimeline");

            // Same 0.1s tenths bucket jitter (5.00s -> 4.99s => 50 tenths, 7.00s -> 6.99s => 70 tenths)
            p.curStamina = 50.1f;
            e.curStamina = 30.1f;

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 5; i++)
            {
                InvokePrivateMethod(panel, "RebuildTimeline");
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0L, after - before, "동일 0.1초 버킷 내 BattleTimelinePanel.RebuildTimeline은 0 B 할당이어야 합니다.");
        }
        finally
        {
            bm.Dispose();
        }
    }

    [Test]
    public void GameMap_CalculateCardAoECoordsNonAlloc_And_FillAllCombatantsNonAlloc_AllocateZeroBytesAfterWarmup()
    {
        GameMap gameMap = CreateTestGameMap(7, 7);
        CardData cardData = new CardData
        {
            cardName = "test_aoe",
            targetType = "Area",
            targetMinDistance = 0,
            targetMaxDistance = 3,
            additionalEffectAreaList = new List<EffectArea>
            {
                new EffectArea
                {
                    areaType = "HexCross",
                    distance = 2,
                    width = 1
                }
            }
        };
        List<Vector2Int> aoeResults = new List<Vector2Int>(32);
        Vector2Int origin = new Vector2Int(3, 3);
        Vector2Int target = new Vector2Int(3, 3);

        BattleManager bm = new BattleManager();
        try
        {
            Character p = CreateTestCharacter("Player_NonAlloc");
            Character e = CreateTestCharacter("Enemy_NonAlloc");
            bm.InitBattle(
                new List<ICharacterController> { new DummyController { controlledCharacter = p } },
                new List<ICharacterController> { new DummyController { controlledCharacter = e } });
            List<ICharacterController> combatants = new List<ICharacterController>(8);

            // Warmup
            gameMap.CalculateCardAoECoordsNonAlloc(origin, target, cardData, LookDirection.East, aoeResults);
            bm.FillAllCombatantsNonAlloc(combatants);

            int expectedAoeCount = aoeResults.Count;
            Assert.Greater(expectedAoeCount, 0);
            Assert.AreEqual(2, combatants.Count);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                gameMap.CalculateCardAoECoordsNonAlloc(origin, target, cardData, LookDirection.East, aoeResults);
                bm.FillAllCombatantsNonAlloc(combatants);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(expectedAoeCount, aoeResults.Count);
            Assert.AreEqual(2, combatants.Count);
            Assert.AreEqual(0L, after - before, "NonAlloc AoE 및 전투원 수집 헬퍼는 워밍업 후 0 B 할당이어야 합니다.");
        }
        finally
        {
            bm.Dispose();
        }
    }

    [Test]
    public void EffectManager_AddEffect_And_BattleTargetingPreviewer_AllocateZeroBytesAfterWarmup()
    {
        Character owner = CreateTestCharacter("Owner_Effect");
        EffectData effData = new EffectData
        {
            effectName = "TestStackBuff",
            isIndependent = false,
            effectType = EffectType.Buff,
            maxStack = 99
        };
        Effect initialEffect = new Effect(effData, null);
        Effect duplicateEffect = new Effect(effData, null);
        owner.effectManager.AddEffect(owner, initialEffect, 1, 5f);

        // Warmup stack path
        owner.effectManager.AddEffect(owner, duplicateEffect, 1, 5f);

        BattleTargetingPreviewer.OnTimelineTargetingPreviewRequested += DummyTimelineHandler;
        MethodInfo invokeMethod = typeof(BattleTargetingPreviewer).GetMethod(
            "InvokeTimelineTargetingPreview",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(invokeMethod);

        List<Character> targets = new List<Character> { owner };
        object[] args = { targets, null };
        invokeMethod.Invoke(null, args);

        long beforeDispatch = GC.GetAllocatedBytesForCurrentThread();
        bool handled = (bool)invokeMethod.Invoke(null, args);
        long afterDispatch = GC.GetAllocatedBytesForCurrentThread();

        long beforeEffectOnly = GC.GetAllocatedBytesForCurrentThread();
        owner.effectManager.AddEffect(owner, duplicateEffect, 1, 5f);
        long afterEffectOnly = GC.GetAllocatedBytesForCurrentThread();

        Assert.IsFalse(handled);
        Assert.AreEqual(0L, afterEffectOnly - beforeEffectOnly, "EffectManager.AddEffect 중첩 스택 갱신은 0 B 할당이어야 합니다.");
        Assert.LessOrEqual(afterDispatch - beforeDispatch, 64L, "BattleTargetingPreviewer 이벤트 디스패치는 GetInvocationList 배열 할당 없이 동작해야 합니다.");
    }

    [Test]
    public void PoolingPrewarmAndMaterialLifecycle_CombatVFX_DamageIndicator_FadeableObstacle_StatusBar_EffectList()
    {
        // 1. CombatVFXManager Prewarm & maxPoolPerPreset cap
        GameObject vfxGo = Track(new GameObject("CombatVFX_PrewarmTest"));
        CombatVFXManager vfx = vfxGo.AddComponent<CombatVFXManager>();
        vfx.Prewarm(CombatVFXPreset.Slash, 3);
        Assert.AreEqual(3, vfx.GetPooledCount(CombatVFXPreset.Slash));
        vfx.Prewarm(CombatVFXPreset.Slash, 999);
        Assert.LessOrEqual(vfx.GetPooledCount(CombatVFXPreset.Slash), 24);

        // 2. DamageIndicatorManager Prewarm
        GameObject dmgMgrGo = Track(new GameObject("DamageIndicatorMgr_PrewarmTest"));
        DamageIndicatorManager dmgMgr = dmgMgrGo.AddComponent<DamageIndicatorManager>();
        GameObject indGo = Track(new GameObject("TempIndicator"));
        DamageIndicator indPrefab = indGo.AddComponent<DamageIndicator>();
        SetPrivateField(dmgMgr, "_indicatorPrefab", indPrefab);
        SetPrivateField(dmgMgr, "_defaultPoolSize", 5);
        SetPrivateField(dmgMgr, "_maxPoolSize", 10);
        InvokePrivateMethod(dmgMgr, "InitPool");
        Assert.GreaterOrEqual(dmgMgrGo.transform.childCount, 5);

        // 3. FadeableObstacle shared material cache & explicit release
        Shader fadeShader = Shader.Find("Custom/ObstacleSeeThroughFade");
        if (fadeShader == null)
        {
            fadeShader = Shader.Find("Universal Render Pipeline/Unlit");
        }
        Assert.IsNotNull(fadeShader);
        Material srcMat = Track(new Material(fadeShader) { name = "SharedSrc_Card170" });

        GameObject obsA = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        obsA.GetComponent<Renderer>().sharedMaterial = srcMat;
        FadeableObstacle foA = obsA.AddComponent<FadeableObstacle>();
        SetPrivateField(foA, "fadeShader", fadeShader);

        GameObject obsB = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        obsB.GetComponent<Renderer>().sharedMaterial = srcMat;
        FadeableObstacle foB = obsB.AddComponent<FadeableObstacle>();
        SetPrivateField(foB, "fadeShader", fadeShader);

        foA.SetOccluding(true);
        foB.SetOccluding(true);
        foA.TickFade(0.1f);
        foB.TickFade(0.1f);
        Assert.AreEqual(1, FadeableObstacle.SharedFadeMaterialCacheCount);
        Assert.AreSame(
            obsA.GetComponent<Renderer>().sharedMaterial,
            obsB.GetComponent<Renderer>().sharedMaterial);

        FadeableObstacle.ReleaseSharedFadeMaterials();
        Assert.AreEqual(0, FadeableObstacle.SharedFadeMaterialCacheCount);

        // 4. CharacterStatusBarUI shared outline material release
        CharacterStatusBarUI.ReleaseSharedOutlineMaterials();
        Assert.AreEqual(0, CharacterStatusBarUI.SharedOutlineMaterialCacheCount);

        // 5. CharacterEffectListUI fallback symbol sprite & release (플레이어 빌드에서는 Apply(false, true)로 읽기 비활성화)
        Sprite buffSprite = CharacterEffectListUI.GetOrCreateBoxedSymbolSprite(CharacterEffectListUI.EffectSummarySymbolKind.Buff);
        Assert.IsNotNull(buffSprite);
        Assert.IsNotNull(buffSprite.texture);
#if !UNITY_EDITOR
        Assert.IsFalse(buffSprite.texture.isReadable, "플레이어 빌드에서 fallback 기호 텍스처는 Apply(false, true)로 읽기 비활성화되어야 합니다.");
#endif
        CharacterEffectListUI.ReleaseFallbackSymbolSprites();
    }

    [Test]
    public void FrameRateGuardrail_And_CombatDamageAuditLogFlag_WorkAsSpecified()
    {
        FrameRateGuardrail.SetProfilingUncapped(false, applyImmediately: false);

        FrameRateGuardrail.ApplyPolicy(isMobilePlatform: false);
        Assert.AreEqual(FrameRateGuardrail.DefaultPcVSyncCount, QualitySettings.vSyncCount);
        Assert.AreEqual(FrameRateGuardrail.DefaultPcTargetFrameRate, Application.targetFrameRate);

        FrameRateGuardrail.ApplyPolicy(isMobilePlatform: true);
        Assert.AreEqual(FrameRateGuardrail.DefaultMobileVSyncCount, QualitySettings.vSyncCount);
        Assert.AreEqual(FrameRateGuardrail.DefaultMobileTargetFrameRate, Application.targetFrameRate);

        FrameRateGuardrail.SetProfilingUncapped(true, applyImmediately: true);
        Assert.IsTrue(FrameRateGuardrail.IsProfilingUncapped);
        Assert.AreEqual(0, QualitySettings.vSyncCount);
        Assert.AreEqual(-1, Application.targetFrameRate);

        FrameRateGuardrail.SetProfilingUncapped(false, applyImmediately: true);
        Assert.IsFalse(FrameRateGuardrail.IsProfilingUncapped);

        // Audit log flag defaults to false and suppresses [CombatAudit] Debug.Log
        Character attacker = CreateTestCharacter("AuditAttacker");
        Character defender = CreateTestCharacter("AuditDefender");
        Character.EnableCombatDamageAuditLog = false;
        defender.TakeDamage(new DamageInfo(attacker, defender, 5f, DamageFlag.Normal));
        LogAssert.NoUnexpectedReceived();

        Character.EnableCombatDamageAuditLog = true;
        LogAssert.Expect(LogType.Log, new Regex(@"\[CombatAudit\]"));
        defender.TakeDamage(new DamageInfo(attacker, defender, 5f, DamageFlag.Normal));
    }
}
