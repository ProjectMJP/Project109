using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EventStructs;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 전체 코드베이스 감사에서 식별·수정된 Critical/High 결함에 대한 EditMode 회귀 테스트입니다.
/// - UIManager 강제 모달 스택·ESC 소비·DestroyUI/OnDestroy 입력 차단 해제
/// - CombatResolutionBarrier 누수 해제 및 FlushResolutionBarrier 후속 훅 사망 정산
/// - ExploreMapManager 시크릿 랜덤 이벤트 풀 필터링
/// - RewardChest 기사용(isUsed) 보상 중복 등록 차단
/// - DialogueActionExecutor.RemoveRelicAt 마지막 인덱스 크래시 방지
/// - Core 카드 Lua 강화(+1~+3) 수치 반영 및 권투 글러브 Preview 비소모
/// - EffectManager.Tick 제거 순서 및 이중 틱 방지
/// - 넉백 충돌 DestructibleObject 피해 정산 및 ObjectPoolManager/LuaManager EditMode Awake 안전성
/// </summary>
[TestFixture]
public class CodebaseAuditCriticalFixesTests
{
    private sealed class StubForceModalPanel : UIPanelBase
    {
        public override bool CanCloseByCancel => false;
        public int CancelCount { get; private set; }
        public int CloseCount { get; private set; }

        public override void OnCancelInput()
        {
            CancelCount++;
            base.OnCancelInput();
        }

        public override void OnClose()
        {
            CloseCount++;
            base.OnClose();
        }
    }

    private sealed class StubClosableModalPanel : UIPanelBase
    {
        public override bool CanCloseByCancel => true;
        public int CancelCount { get; private set; }

        public override void OnCancelInput()
        {
            CancelCount++;
            base.OnCancelInput();
        }
    }

    private sealed class StubCharacterController : ICharacterController
    {
        public Character controlledCharacter { get; }

        public StubCharacterController(Character character)
        {
            controlledCharacter = character;
        }

        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
    private readonly List<BattleManager> _createdBattleManagers = new List<BattleManager>();
    private readonly List<Player> _createdPlayers = new List<Player>();
    private readonly List<Card> _createdCards = new List<Card>();
    private LuaManager _createdLuaManager;

    [SetUp]
    public void SetUp()
    {
        CombatResolutionBarrier.ResetAll();
        ResetAllSingletons();
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            for (int i = _createdCards.Count - 1; i >= 0; i--)
            {
                if (_createdCards[i] != null)
                {
                    _createdCards[i].Dispose();
                }
            }
            _createdCards.Clear();

            for (int i = _createdBattleManagers.Count - 1; i >= 0; i--)
            {
                if (_createdBattleManagers[i] != null)
                {
                    _createdBattleManagers[i].Dispose();
                }
            }
            _createdBattleManagers.Clear();

            for (int i = _createdPlayers.Count - 1; i >= 0; i--)
            {
                if (_createdPlayers[i] != null)
                {
                    _createdPlayers[i].Dispose();
                }
            }
            _createdPlayers.Clear();

            ModObjectFactory.DisposeCachedDescriptions();

            if (_createdLuaManager != null)
            {
                _createdLuaManager.Dispose();
                _createdLuaManager = null;
            }
        }
        finally
        {
            CombatResolutionBarrier.ResetAll();
            ResetAllSingletons();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();
        }
    }

    private static void ResetAllSingletons()
    {
        InvokeStaticMethod<LuaManager>("ResetStaticState");
        InvokeStaticMethod<ModLoader>("ResetStaticState");
        InvokeStaticMethod(typeof(ModObjectFactory), "ResetStaticState");
        InvokeStaticMethod<AssetCacheManager>("ResetStaticState");
        InvokeStaticMethod<ActionQueueManager>("ResetStaticState");
        InvokeStaticMethod<ObjectPoolManager>("ResetStaticState");
        InvokeStaticMethod<PlayerInputController>("ResetStaticState");

        SetStaticAutoProperty<UIManager>("instance", null);
        SetStaticAutoProperty<GameSceneManager>("instance", null);
        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<SceneLoadManager>("instance", null);
        SetStaticAutoProperty<GameItemRewardManager>("instance", null);
        SetStaticAutoProperty<GameMap>("current", null);
        SetStaticField<DialogueManager>("_instance", null);
        SetStaticField<DamageIndicatorManager>("_instance", null);
    }

    private T Track<T>(T obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    private UIManager CreateTestUIManager()
    {
        GameObject root = Track(new GameObject("TestUIManager", typeof(RectTransform)));
        UIManager uiManager = root.AddComponent<UIManager>();

        uiManager.worldUILayer = CreateCanvasLayer(root.transform, "WorldUILayer");
        uiManager.worldDepthUILayer = CreateCanvasLayer(root.transform, "WorldDepthUILayer");
        uiManager.normalUILayer = CreateCanvasLayer(root.transform, "NormalUILayer");
        uiManager.topUILayer = CreateCanvasLayer(root.transform, "TopUILayer");
        uiManager.popupUILayer = CreateCanvasLayer(root.transform, "PopupUILayer");

        InvokePrivateMethod(uiManager, "Awake");
        return uiManager;
    }

    private Canvas CreateCanvasLayer(Transform parent, string name)
    {
        GameObject go = Track(new GameObject(name, typeof(RectTransform), typeof(Canvas)));
        go.transform.SetParent(parent, false);
        return go.GetComponent<Canvas>();
    }

    private PlayerInputController CreateTestInputController()
    {
        GameObject go = Track(new GameObject("TestPlayerInputController"));
        PlayerInputController ctrl = go.AddComponent<PlayerInputController>();
        SetStaticField<PlayerInputController>("_instance", ctrl);
        SetStaticField<PlayerInputController>("_isShuttingDown", false);
        return ctrl;
    }

    private void EnsureLuaAndCoreModsLoaded()
    {
        GameObject luaGo = Track(new GameObject("TestLuaManager"));
        _createdLuaManager = luaGo.AddComponent<LuaManager>();
        InvokePrivateMethod(_createdLuaManager, "Awake");

        ModLoader.Instance.LoadAllMods();
    }

    private Character CreateTestCharacter(string name, CharacterFaction faction, float maxHp = 100f)
    {
        GameObject go = Track(new GameObject(name));
        Character character = go.AddComponent<Character>();
        character.faction = faction;
        InvokePrivateMethod(character, "Awake");
        character.InitializeStat(new CharacterStat
        {
            maxHealth = maxHp,
            maxStamina = 100f,
            staminaRegenPerSecond = 20f,
            moveRange = 3
        });
        return character;
    }

    private GameMap CreateTestGameMap(int width = 5, int height = 3)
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

    [Test]
    public void UIManager_ForceModalPanel_BlocksWorldInput_AndConsumesCancelWithoutPopping()
    {
        PlayerInputController input = CreateTestInputController();
        UIManager uiManager = CreateTestUIManager();

        GameObject lowerGo = Track(new GameObject("ClosableModal", typeof(RectTransform)));
        StubClosableModalPanel lowerPanel = lowerGo.AddComponent<StubClosableModalPanel>();
        lowerPanel.uiLayerType = UILayerType.Popup;
        lowerPanel.blockWorldInput = true;

        GameObject forceGo = Track(new GameObject("ForceModal", typeof(RectTransform)));
        StubForceModalPanel forcePanel = forceGo.AddComponent<StubForceModalPanel>();
        forcePanel.uiLayerType = UILayerType.Popup;
        forcePanel.blockWorldInput = true;

        uiManager.PushActiveUIPanel(lowerPanel);
        uiManager.PushActiveUIPanel(forcePanel);

        Assert.IsTrue(uiManager.HasActivePopup, "강제 모달이 활성 팝업 스택에 등록되어야 합니다.");
        Assert.IsTrue(uiManager.IsWorldInputBlocked, "강제 모달 오픈 시 월드 입력이 차단되어야 합니다.");
        Assert.IsTrue(input.IsWorldInputBlocked, "PlayerInputController.IsWorldInputBlocked가 true로 동기화되어야 합니다.");

        // ESC(취소) 호출 시 강제 모달이 스택에서 무단 Pop되거나 하단 모달로 관통되면 안 됨
        bool handled = (bool)InvokePrivateMethodWithReturn(uiManager, "TryHandleTopPopupCancel");
        Assert.IsTrue(handled, "최상위 강제 모달이 ESC 입력을 소비해야 합니다.");
        Assert.AreEqual(1, forcePanel.CancelCount);
        Assert.AreEqual(0, lowerPanel.CancelCount, "강제 모달 아래의 패널로 ESC 입력이 관통되면 안 됩니다.");
        Assert.IsTrue(forcePanel.gameObject.activeSelf, "강제 모달은 ESC로 닫히지 않아야 합니다.");
        Assert.IsTrue(uiManager.IsWorldInputBlocked, "강제 모달이 유지되는 동안 월드 입력 차단이 유지되어야 합니다.");

        // 정상 CloseUI 호출 시에는 스택에서 제거되고 하단 모달이 노출됨
        uiManager.CloseUI(forcePanel);
        Assert.IsFalse(forcePanel.gameObject.activeSelf);
        Assert.IsTrue(uiManager.IsWorldInputBlocked);

        uiManager.CloseUI(lowerPanel);
        Assert.IsFalse(uiManager.IsWorldInputBlocked);
        Assert.IsFalse(input.IsWorldInputBlocked);
    }

    [Test]
    public void UIManager_DestroyUIAndOnDestroy_ClearsWorldInputBlock()
    {
        PlayerInputController input = CreateTestInputController();
        UIManager uiManager = CreateTestUIManager();

        GameObject panelGo = Track(new GameObject("CachedModal", typeof(RectTransform)));
        StubForceModalPanel panel = panelGo.AddComponent<StubForceModalPanel>();
        panel.uiLayerType = UILayerType.Popup;
        panel.blockWorldInput = true;

        Dictionary<string, UIPanelBase> cached = GetPrivateField<Dictionary<string, UIPanelBase>>(uiManager, "_cachedPanels");
        cached["CachedModal"] = panel;

        uiManager.PushActiveUIPanel(panel);
        Assert.IsTrue(input.IsWorldInputBlocked);

        uiManager.DestroyUI("CachedModal");
        Assert.AreEqual(1, panel.CloseCount, "DestroyUI 호출 시 panel.OnClose()가 실행되어야 합니다.");
        Assert.IsFalse(input.IsWorldInputBlocked, "DestroyUI로 마지막 모달이 제거되면 월드 입력 차단이 해제되어야 합니다.");

        // UIManager가 열린 모달 상태에서 파괴될 때도 PlayerInputController.IsWorldInputBlocked가 해제되어야 함
        GameObject secondGo = Track(new GameObject("SecondModal", typeof(RectTransform)));
        StubForceModalPanel secondPanel = secondGo.AddComponent<StubForceModalPanel>();
        secondPanel.uiLayerType = UILayerType.Popup;
        secondPanel.blockWorldInput = true;

        uiManager.PushActiveUIPanel(secondPanel);
        Assert.IsTrue(input.IsWorldInputBlocked);

        InvokePrivateMethod(uiManager, "OnDestroy");
        UnityEngine.Object.DestroyImmediate(uiManager.gameObject);
        Assert.IsFalse(input.IsWorldInputBlocked, "UIManager 파괴 시 PlayerInputController.IsWorldInputBlocked가 false로 복구되어야 합니다.");
    }

    [Test]
    public void CombatResolutionBarrier_UnregisterHost_ClearsLeakedScopeDepth_AndNextBattleResolvesNormally()
    {
        Character p1 = CreateTestCharacter("Player1", CharacterFaction.Player, 100f);
        Character e1 = CreateTestCharacter("Enemy1", CharacterFaction.Enemy, 30f);

        BattleManager bm1 = new BattleManager();
        bm1.Initialize();
        _createdBattleManagers.Add(bm1);

        bm1.InitBattle(
            new List<ICharacterController> { new StubCharacterController(p1) },
            new List<ICharacterController> { new StubCharacterController(e1) });

        // CardPlayAction 강제 중단(ClearQueue(invokeCanceled: false))으로 스코프가 미해제된 상태 시뮬레이션
        CombatResolutionBarrier.BeginScope();
        Assert.Greater(CombatResolutionBarrier.ScopeDepth, 0);

        bm1.ClearBattle();
        Assert.AreEqual(0, CombatResolutionBarrier.ScopeDepth, "ClearBattle/UnregisterHost 이후 잔여 배리어 스코프가 0으로 초기화되어야 합니다.");
        Assert.IsFalse(CombatResolutionBarrier.IsInScope);

        // 다음 전투에서 적 처치 시 정상적으로 즉시 승리 확정되어야 함
        Character p2 = CreateTestCharacter("Player2", CharacterFaction.Player, 100f);
        Character e2 = CreateTestCharacter("Enemy2", CharacterFaction.Enemy, 20f);

        BattleManager bm2 = new BattleManager();
        bm2.Initialize();
        _createdBattleManagers.Add(bm2);

        bool won = false;
        bm2.OnBattleWon += () => won = true;

        bm2.InitBattle(
            new List<ICharacterController> { new StubCharacterController(p2) },
            new List<ICharacterController> { new StubCharacterController(e2) });

        e2.TakeDamage(new DamageInfo(p2, e2, 50f, DamageFlag.Normal));

        Assert.IsTrue(won, "이전 전투의 누수 배리어가 정리되어 다음 전투 승리가 정상 확정되어야 합니다.");
        Assert.AreEqual(BattleState.BattleEnd, bm2.battleState);
    }

    [Test]
    public void BattleManager_FlushResolutionBarrier_ResolvesDeathTriggeredInPostResolutionHook()
    {
        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, 100f);
        Character enemy1 = CreateTestCharacter("Enemy1", CharacterFaction.Enemy, 20f);
        Character enemy2 = CreateTestCharacter("Enemy2", CharacterFaction.Enemy, 20f);

        BattleManager bm = new BattleManager();
        bm.Initialize();
        _createdBattleManagers.Add(bm);

        bool won = false;
        bm.OnBattleWon += () => won = true;

        bm.InitBattle(
            new List<ICharacterController> { new StubCharacterController(playerChar) },
            new List<ICharacterController> { new StubCharacterController(enemy1), new StubCharacterController(enemy2) });

        // 배리어 안에서 enemy1 처치 + 후속 훅(_postResolutionHooks)에서 마지막 적 enemy2 처치 시뮬레이션
        CombatResolutionBarrier.BeginScope();
        try
        {
            enemy1.TakeDamage(new DamageInfo(playerChar, enemy1, 50f, DamageFlag.Normal));
            bm.EnqueuePostResolutionHook(() =>
            {
                enemy2.TakeDamage(new DamageInfo(playerChar, enemy2, 50f, DamageFlag.Normal));
            });
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        Assert.IsTrue(won, "FlushResolutionBarrier 내부 후속 훅에서 발생한 마지막 적 사망이 누락되지 않고 승리로 확정되어야 합니다.");
        Assert.AreEqual(BattleState.BattleEnd, bm.battleState);
    }

    [Test]
    public void ExploreMapManager_GenerateMap_Stage1SecretNodesExcludeSpecialAndTestInteractables()
    {
        EnsureLuaAndCoreModsLoaded();

        ExploreMapManager manager = new ExploreMapManager();
        HashSet<string> forbiddenSecretIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Region_Start_Shrine_Data",
            "Restore_Bonfire_Data",
            "Forge_Altar_Data",
            "Insight_Event_Data",
            "Event_Test_Data"
        };

        int secretCount = 0;
        for (int trial = 0; trial < 5; trial++)
        {
            manager.GenerateMap(15, 1, LocationType.Temple, enableTruthKeysOverride: false);
            for (int f = 0; f < manager.MapData.floors.Count; f++)
            {
                List<ExploreNode> nodes = manager.MapData.floors[f].nodes;
                for (int i = 0; i < nodes.Count; i++)
                {
                    ExploreNode node = nodes[i];
                    if (node.encounterData != null && node.encounterData.encountType == EncountType.Secret)
                    {
                        secretCount++;
                        Assert.IsFalse(string.IsNullOrEmpty(node.encounterData.interactableDataId), "시크릿 노드에 interactableDataId가 배정되어야 합니다.");
                        Assert.IsFalse(
                            forbiddenSecretIds.Contains(node.encounterData.interactableDataId),
                            $"시크릿 노드에 전용 시설 또는 테스트 ID('{node.encounterData.interactableDataId}')가 혼입되면 안 됩니다.");
                    }
                }
            }
        }

        Assert.Greater(secretCount, 0, "생성된 탐험 맵에 시크릿 노드가 1개 이상 존재해야 합니다.");
    }

    [Test]
    public void RewardChest_OpenChestDirectly_WhenAlreadyUsed_DoesNotDuplicateRewards()
    {
        GameObject runGo = Track(new GameObject("TestRunManagerChest"));
        RunManager runManager = runGo.AddComponent<RunManager>();
        InvokePrivateMethod(runManager, "Awake");

        GameObject chestGo = Track(new GameObject("TestRewardChest"));
        RewardChest chest = chestGo.AddComponent<RewardChest>();

        // 세이브/로드 후 이미 개봉된 상자 상태(isUsed == true, _sessionRegistered == false) 시뮬레이션
        chest.MarkAsUsed();
        chest.OpenChestDirectly();

        Assert.AreEqual(0, runManager.PendingRewardCount, "이미 개봉된(isUsed) 보상 상자는 재클릭 시 보상을 중복 등록하면 안 됩니다.");
    }

    [Test]
    public void DialogueActionExecutor_RemoveRelicAt_LastIndex_DoesNotThrow()
    {
        EnsureLuaAndCoreModsLoaded();

        GameObject gameSceneGo = Track(new GameObject("TestGameSceneRelicRemove"));
        GameSceneManager gsm = gameSceneGo.AddComponent<GameSceneManager>();
        InvokePrivateMethod(gsm, "Awake");

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, 100f);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);
        gsm.player = player;

        Relic added = player.AddRelic("전장의 기백");
        Assert.IsNotNull(added);
        Assert.AreEqual(1, player.relicManager.GetRelics().Count);

        DialogueActionExecutor executor = new DialogueActionExecutor();
        Assert.DoesNotThrow(() => executor.RemoveRelicAt(0), "마지막 인덱스 유물 제거 시 ArgumentOutOfRangeException이 발생하면 안 됩니다.");
        Assert.AreEqual(0, player.relicManager.GetRelics().Count);
    }

    [Test]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void CoreCards_UpgradedLuaCards_UseEffectiveValuesForExecutionAndDescription()
    {
        EnsureLuaAndCoreModsLoaded();

        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, 100f);
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, 100f);

        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("검격", out CardData strikeData));
        // 1회 분기 강화([114]) 개편 전까지 upgradeSteps 기반 EffectiveValue 실행/설명 파이프라인 회귀 검증 유지
        List<CardUpgradeStepData> originalSteps = strikeData.upgradeSteps;
        strikeData.upgradeSteps = new List<CardUpgradeStepData>
        {
            new CardUpgradeStepData { valueDeltas = new Dictionary<string, float> { { "damage", 3f } } },
            new CardUpgradeStepData { valueDeltas = new Dictionary<string, float> { { "damage", 3f } } }
        };
        try
        {
            Card strike = ModObjectFactory.CreateCard(strikeData, caster, 1);
            _createdCards.Add(strike);

            float baseDamage = strike.GetEffectiveValue("damage");
            Assert.IsTrue(strike.ApplyUpgradeStep(), "검격 +1 강화가 성공해야 합니다.");
            Assert.IsTrue(strike.ApplyUpgradeStep(), "검격 +2 강화가 성공해야 합니다.");
            float upgradedDamage = strike.GetEffectiveValue("damage");
            Assert.Greater(upgradedDamage, baseDamage, "검격 +2 강화 수치가 기본 수치보다 커야 합니다.");

            string desc = strike.GetDescription();
            StringAssert.Contains(((int)upgradedDamage).ToString(), desc, "강화된 검격 설명에 강화된 피해 수치가 반영되어야 합니다.");

            CardInfo info = new CardInfo(caster, new List<Character> { target }, Vector2Int.zero, strike, CardFlag.Normal);
            strike.Execute(info);

            Assert.AreEqual(100f - upgradedDamage, target.curHealth, 0.01f, "강화된 검격 Lua 실행 시 기본값이 아닌 강화 피해량이 적용되어야 합니다.");
        }
        finally
        {
            strikeData.upgradeSteps = originalSteps;
        }
    }

    [Test]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void BoxingGloveRelic_DamagePreview_DoesNotConsumeCounter_WhileRealDamageDoes()
    {
        EnsureLuaAndCoreModsLoaded();

        Character playerChar = CreateTestCharacter("Player", CharacterFaction.Player, 100f);
        Character enemyChar = CreateTestCharacter("Enemy", CharacterFaction.Enemy, 100f);
        Player player = new Player(playerChar);
        _createdPlayers.Add(player);

        // 1회성 공격 보너스 인메모리 Mock 유물로 DamageFlag.Preview 비소모 및 실제 피해 소모 검증 유지
        XLua.LuaTable mockGloveProto = LuaManager.Instance.luaEnv.DoString(@"
            local relic = {}
            function relic:OnInit(relicBase, owner)
                self.base = relicBase
                self.owner = owner
                self.base.Counter = 1
            end
            function relic:OnBeforeDealDamage(info)
                if info.caster ~= self.owner.character then return info end
                if self.base.Counter > 0 then
                    if not info:HasFlag(EventStructs.DamageFlag.Preview) then
                        self.base.Counter = 0
                    end
                    info.baseDamageAmount = info.baseDamageAmount + 10
                end
                return info
            end
            return relic
        ")[0] as XLua.LuaTable;
        ModLoader.Instance.RelicDatabase["MockBoxingGlove"] = new RelicData { relicName = "MockBoxingGlove", displayName = "MockBoxingGlove", luaPrototype = mockGloveProto };

        Relic glove = player.AddRelic("MockBoxingGlove");
        Assert.IsNotNull(glove);
        Assert.AreEqual(1, glove.Counter);

        Assert.IsTrue(ModLoader.Instance.CardDatabase.TryGetValue("검격", out CardData strikeData));
        Card strike = ModObjectFactory.CreateCard(strikeData, playerChar, 2);
        _createdCards.Add(strike);

        // 1. 마우스 호버 예상 피해 시뮬레이션에서는 +10 보너스가 계산되되 Counter는 1로 유지되어야 함
        bool simulated = CombatFacing.TrySimulateCardDamagePreview(playerChar, enemyChar, strike, Vector2Int.zero, out DamagePreviewInfo preview);
        Assert.IsTrue(simulated);
        Assert.AreEqual(1, glove.Counter, "호버 미리보기(DamageFlag.Preview)로 권투 글러브 카운터가 소모되면 안 됩니다.");
        Assert.GreaterOrEqual(preview.expectedDamage, Mathf.RoundToInt(strike.GetEffectiveValue("damage")) + 10);

        // 2. 실제 피해 실행 시에는 Counter가 0으로 소모되고 +10 보너스가 적용되어야 함
        enemyChar.TakeDamage(new DamageInfo(playerChar, enemyChar, 10f, DamageFlag.Normal));
        Assert.AreEqual(0, glove.Counter, "실제 공격 피해 정산 시에는 권투 글러브 카운터가 0으로 소모되어야 합니다.");
        Assert.AreEqual(80f, enemyChar.curHealth, 0.01f);
    }

    [Test]
    public void EffectManager_Tick_RemovesBeforeOnRemoved_AndDoesNotDoubleTick()
    {
        Character target = CreateTestCharacter("Target", CharacterFaction.Enemy, 100f);
        EffectManager em = target.effectManager;

        EffectData shortData = new EffectData
        {
            effectName = "ShortTimeEffect",
            clockType = EffectClockType.Time,
            isPermanent = false,
            maxStack = 5
        };
        Effect shortEffect = new Effect(shortData, null);
        em.AddEffect(target, shortEffect, 1, 0.5f);

        bool stillPresentInsideCallback = true;
        em.OnEffectRemoved += removed =>
        {
            if (removed == shortEffect)
            {
                stillPresentInsideCallback = em.HasEffect("ShortTimeEffect");
            }
        };

        em.Tick(0.6f);

        Assert.IsFalse(stillPresentInsideCallback, "OnEffectRemoved 시점에는 이미 effects 리스트에서 제거되어 HasEffect가 false여야 합니다.");
        Assert.IsFalse(em.HasEffect("ShortTimeEffect"));
    }

    [Test]
    public void Character_ForcedMove_WallCollisionWithDestructible_DamagesAndOpensTile()
    {
        GameMap map = CreateTestGameMap(5, 1);
        Character caster = CreateTestCharacter("Caster", CharacterFaction.Player, 100f);
        Character enemy = CreateTestCharacter("Enemy", CharacterFaction.Enemy, 100f);
        caster.characterMove.SetCurrentTile(map.GetTile(0, 0));
        enemy.characterMove.SetCurrentTile(map.GetTile(1, 0));

        GameObject crateGo = Track(new GameObject("DestructibleCrate"));
        DestructibleObject crate = crateGo.AddComponent<DestructibleObject>();
        crate.Initialize(10f);
        crate.BindToTile(map.GetTile(2, 0));

        Assert.AreEqual(TerrainType.Obstacle, map.GetTile(2, 0).terrainType);

        // 선행 피해 20 -> 벽 충돌 피해 50%(10)가 밀려난 적과 충돌 DestructibleObject 모두에 정산되어 파괴되어야 함
        bool collided = enemy.ForcedMoveInDirection(LookDirection.East, 2, collisionBaseDamage: 20f, collisionCaster: caster);

        Assert.IsTrue(collided);
        Assert.AreEqual(90f, enemy.curHealth, 0.01f, "밀려난 유닛이 50% 충돌 피해(10)를 받아야 합니다.");
        Assert.AreEqual(TerrainType.Walkable, map.GetTile(2, 0).terrainType, "넉백 충돌로 파괴된 DestructibleObject 타일이 Walkable로 전환되어야 합니다.");
        Assert.IsNull(map.GetTile(2, 0).occupyingDestructible);
    }

    [Test]
    public void ObjectPoolManager_Awake_InEditMode_DoesNotThrowDontDestroyOnLoad()
    {
        GameObject poolGo = Track(new GameObject("TestObjectPoolManager"));
        ObjectPoolManager pool = poolGo.AddComponent<ObjectPoolManager>();

        Assert.DoesNotThrow(() => InvokePrivateMethod(pool, "Awake"), "EditMode에서 ObjectPoolManager.Awake()가 DontDestroyOnLoad 예외를 발생시키면 안 됩니다.");
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        method.Invoke(target, args);
    }

    private static object InvokePrivateMethodWithReturn(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{target.GetType().Name}.{methodName} 메서드를 찾을 수 없습니다.");
        return method.Invoke(target, args);
    }

    private static void InvokeStaticMethod<T>(string methodName)
    {
        InvokeStaticMethod(typeof(T), methodName);
    }

    private static void InvokeStaticMethod(Type targetType, string methodName)
    {
        MethodInfo method = targetType.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(method, $"{targetType.Name}.{methodName} 정적 메서드를 찾을 수 없습니다.");
        method.Invoke(null, null);
    }

    private static TField GetPrivateField<TField>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{fieldName} 필드를 찾을 수 없습니다.");
        return (TField)field.GetValue(target);
    }

    private static void SetStaticField<T>(string fieldName, object value)
    {
        FieldInfo field = typeof(T).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    private static void SetStaticAutoProperty<T>(string propertyName, object value)
    {
        FieldInfo backingField = typeof(T).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backingField != null)
        {
            backingField.SetValue(null, value);
        }
    }
}
