using System.Collections.Generic;
using System.Reflection;
using GameItem.Types;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// [107] 핵심 God Class 책임 분할(PlayerBattleController/BattleTargetingPreviewer UI 역전,
/// SaveSystem -> StarterKitService/SaveDataSchemas, RunManager -> PendingRewardCoordinator,
/// UIManager -> WorldUIRenderController) 및 싱글턴 수명주기 가드 회귀 테스트입니다.
/// </summary>
public class GodClassDecompositionTests
{
    private readonly List<Object> _createdObjects = new List<Object>();

    private T Track<T>(T obj) where T : Object
    {
        if (obj != null)
        {
            _createdObjects.Add(obj);
        }
        return obj;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        SetStaticAutoProperty<RunManager>("instance", null);
        SetStaticAutoProperty<HideoutManager>("instance", null);
        SetStaticAutoProperty<UIManager>("instance", null);
    }

    private static void SetStaticAutoProperty<TTarget>(string propertyName, object value)
    {
        FieldInfo backing = typeof(TTarget).GetField($"<{propertyName}>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        if (backing != null)
        {
            backing.SetValue(null, value);
        }
    }

    [Test]
    public void PlayerBattleController_DoesNotDirectlyReferenceBattleUIPanels()
    {
        BindingFlags allFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo[] fields = typeof(PlayerBattleController).GetFields(allFlags);
        foreach (FieldInfo f in fields)
        {
            Assert.AreNotEqual(typeof(BattleUIPanel), f.FieldType, "PlayerBattleController는 BattleUIPanel을 직접 필드로 보유하면 안 됩니다.");
            Assert.AreNotEqual(typeof(BattleTimelinePanel), f.FieldType, "PlayerBattleController는 BattleTimelinePanel을 직접 필드로 보유하면 안 됩니다.");
            Assert.AreNotEqual(typeof(BattleSideUnitHUDPanel), f.FieldType, "PlayerBattleController는 BattleSideUnitHUDPanel을 직접 필드로 보유하면 안 됩니다.");
        }

        Assert.IsNull(typeof(PlayerBattleController).GetProperty("battleUI", allFlags));
        Assert.IsNull(typeof(PlayerBattleController).GetProperty("handUI", allFlags));

        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnTurnActiveChanged"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnHandModeRequested"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnMoveModeRequested"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnToggleModeRequested"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnMoveStatsRefreshRequested"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnActionInteractableRefreshRequested"));
        Assert.IsNotNull(typeof(PlayerBattleController).GetEvent("OnCardPlayabilityRefreshRequested"));
    }

    [Test]
    public void BattleTargetingPreviewer_DispatchesPreviewAndClearEventsWithoutDirectPanelReference()
    {
        GameObject casterGo = Track(new GameObject("PreviewCaster"));
        Character caster = casterGo.AddComponent<Character>();
        BattleTargetQuery query = new BattleTargetQuery(caster);
        List<Character> multi = new List<Character>();
        BattleTargetingPreviewer previewer = new BattleTargetingPreviewer(caster, query, multi);

        int timelineCalls = 0;
        int externalCalls = 0;
        int clearCalls = 0;
        bool timelineHandled = true;

        System.Func<IReadOnlyList<Character>, Card, bool> timelineHandler = (targets, card) =>
        {
            timelineCalls++;
            return timelineHandled;
        };
        System.Action<IReadOnlyList<Character>> externalHandler = targets => externalCalls++;
        System.Action clearHandler = () => clearCalls++;

        BattleTargetingPreviewer.OnTimelineTargetingPreviewRequested += timelineHandler;
        BattleTargetingPreviewer.OnExternalTargetingTargetsChanged += externalHandler;
        BattleTargetingPreviewer.OnTargetingPreviewCleared += clearHandler;

        try
        {
            List<Character> targets = new List<Character>();
            previewer.ApplyTargetingHighlights(targets, null);
            Assert.AreEqual(1, timelineCalls);
            Assert.AreEqual(0, externalCalls, "타임라인 핸들러가 true를 반환하면 외부 폴백 이벤트는 호출되지 않아야 합니다.");

            timelineHandled = false;
            previewer.ApplyTargetingHighlights(targets, null);
            Assert.AreEqual(2, timelineCalls);
            Assert.AreEqual(1, externalCalls, "타임라인 위임이 false면 외부 타깃팅 이벤트가 발행되어야 합니다.");

            previewer.ClearTargetingHighlights();
            Assert.AreEqual(1, clearCalls);
        }
        finally
        {
            BattleTargetingPreviewer.OnTimelineTargetingPreviewRequested -= timelineHandler;
            BattleTargetingPreviewer.OnExternalTargetingTargetsChanged -= externalHandler;
            BattleTargetingPreviewer.OnTargetingPreviewCleared -= clearHandler;
        }
    }

    [Test]
    public void StarterKitService_ResolvesFallbackKit_AndSaveSystemHasNoLegacyWrappers()
    {
        BindingFlags staticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.IsNull(typeof(SaveSystem).GetMethod("ApplyStarterKit", staticAll), "SaveSystem에 레거시 ApplyStarterKit 래퍼가 남아 있으면 안 됩니다.");
        Assert.IsNull(typeof(SaveSystem).GetMethod("TryEquipStarterKit", staticAll), "SaveSystem에 레거시 TryEquipStarterKit 래퍼가 남아 있으면 안 됩니다.");
        Assert.IsNull(typeof(SaveSystem).GetMethod("TryUnlockAndEquipStarterKit", staticAll), "SaveSystem에 레거시 TryUnlockAndEquipStarterKit 래퍼가 남아 있으면 안 됩니다.");

        Dictionary<string, StarterKitData> db = new Dictionary<string, StarterKitData>
        {
            ["locked_kit"] = new StarterKitData { loadoutId = "locked_kit", isDefaultUnlocked = false, unlockShardCost = 50, sortOrder = 0 },
            ["default_kit"] = new StarterKitData { loadoutId = "default_kit", isDefaultUnlocked = true, unlockShardCost = 0, sortOrder = 2 },
            ["second_default"] = new StarterKitData { loadoutId = "second_default", isDefaultUnlocked = true, unlockShardCost = 0, sortOrder = 1 }
        };

        Assert.AreEqual("locked_kit", StarterKitService.ResolveSafeStarterKitId("locked_kit", db));
        Assert.AreEqual("second_default", StarterKitService.ResolveSafeStarterKitId("missing_mod_kit", db));
    }

    [Test]
    public void RunManager_DuplicateInstanceOnDestroy_DoesNotClearActiveInstance()
    {
        GameObject primaryGo = Track(new GameObject("PrimaryRunManager"));
        RunManager primary = primaryGo.AddComponent<RunManager>();
        SetStaticAutoProperty<RunManager>("instance", primary);
        primary.pendingRewardSession.AddGoldReward(50);

        GameObject duplicateGo = Track(new GameObject("DuplicateRunManager"));
        RunManager duplicate = duplicateGo.AddComponent<RunManager>();

        // 중복 인스턴스를 즉시 파괴해도 primary.instance 및 보상 세션은 유지되어야 함
        Object.DestroyImmediate(duplicateGo);

        Assert.AreSame(primary, RunManager.instance);
        Assert.IsTrue(primary.HasPendingRewards);
        Assert.AreEqual(1, primary.PendingRewardCount);
        Assert.AreEqual(RewardType.MasterySlot, PendingRewardCoordinator.DetermineEliteGuaranteedRewardType(true, 0.75f));
        Assert.AreEqual(RewardType.Relic, PendingRewardCoordinator.DetermineEliteGuaranteedRewardType(false, 0.99f));
    }

    [Test]
    public void UIManager_ExposesWorldUIRenderController()
    {
        GameObject uiGo = Track(new GameObject("TestUIManagerForController"));
        UIManager uiManager = uiGo.AddComponent<UIManager>();

        Assert.IsNotNull(uiManager.WorldUIRender);
        Assert.AreEqual(0, uiManager.WorldUIRender.ActiveCount);
    }
}
