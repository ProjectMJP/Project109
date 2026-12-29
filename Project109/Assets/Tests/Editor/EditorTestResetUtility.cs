using System;
using System.Reflection;
using UnityEngine;

/// <summary>
/// EditMode 단위 테스트 초기화([SetUp]) 및 종료([TearDown]) 시 정적 싱글턴 참조, _isShuttingDown 플래그,
/// LuaEnv/ModLoader/ModObjectFactory/CompendiumCatalogService/LocalizationManager 정적 캐시,
/// 액션 큐, 전투 배리어/시선 세션, 배속 및 Time.timeScale을 일관되게 초기화하는 공용 유틸리티입니다.
/// </summary>
public static class EditorTestResetUtility
{
    /// <summary>
    /// 테스트 간 오염을 유발할 수 있는 일시적 MonoBehaviour 싱글턴 및 정적 상태를 일괄 초기화합니다.
    /// (ModLoader / LuaManager는 공유 모드 DB 테스트 안정성을 위해 기본 유지합니다.)
    /// </summary>
    public static void ResetTransientSingletons()
    {
        if (ActionQueueManager.HasInstance && ActionQueueManager.Instance != null)
        {
            ActionQueueManager.Instance.ClearQueue(invokeCanceled: true);
        }

        CharacterMove.StopAllActiveForcedMoveVisuals();
        CombatFacing.ClearActiveCastSession();
        CombatResolutionBarrier.ResetAll();
        CompendiumCatalogService.InvalidateCache();

        ResetSingletonBacking<PlayerInputController>("_instance", "_isShuttingDown");
        ResetSingletonBacking<AudioManager>("_instance", "_isShuttingDown");
        ResetSingletonBacking<ObjectPoolManager>("_instance", "_isShuttingDown");
        ResetSingletonBacking<ActionQueueManager>("_instance", "_isShuttingDown");
        ResetSingletonBacking<DamageIndicatorManager>("_instance", null);

        ResetAutoPropertyBacking<GameMap>("current");
        ResetAutoPropertyBacking<RunManager>("instance");
        ResetAutoPropertyBacking<GameSceneManager>("instance");
        ResetAutoPropertyBacking<HideoutManager>("instance");
        ResetAutoPropertyBacking<UIManager>("instance");
        ResetAutoPropertyBacking<CameraController>("instance");
        ResetAutoPropertyBacking<GameItemRewardManager>("instance");
        ResetAutoPropertyBacking<SceneLoadManager>("instance");
        ResetAutoPropertyBacking<AssetCacheManager>("instance");
        ResetAutoPropertyBacking<DialogueManager>("Instance");
        ResetAutoPropertyBacking<BattleSideUnitHUDPanel>("Instance");
        ResetAutoPropertyBacking<BattleTimelinePanel>("Instance");

        BattleManager.SetGlobalBattleSpeedIndex(0, savePrefs: false);
        GameFeelAccessibilitySettings.ResetToDefaults(savePrefs: false);
        UIDragInputGuard.ClearAll();
        IntentIconProvider.ReleaseFallbackSprites();
        InvokeStaticMethod<BattleTargetingPreviewer>("ResetStaticState");
        InvokeStaticMethod<CharacterUIController>("ResetStaticState");
        InvokeStaticMethod<CardUI>("ResetStaticState");
        CardHoverPreviewBridge.ResetStaticState();
        InvokeStaticMethod<CombatVFXManager>("ResetStaticState");
        InvokeStaticMethod<Character>("ResetStaticState");
        TimeScaleCoordinator.ResetAll();
    }

    /// <summary>
    /// LuaEnv 소유 캐시(도감·미리보기·모드 DB·LuaManager)와 다국어 정적 상태를 의존성 역순으로 일괄 초기화합니다.
    /// 테스트가 직접 생성한 Character/GameObject는 이 메서드 호출 전에 먼저 DestroyImmediate로 정리하세요.
    /// </summary>
    public static void ResetLuaAndModStaticState(bool resetLocalization = true)
    {
        // LuaEnv가 아직 살아 있는 상태에서 하위 정적 캐시의 LuaTable/Card 참조를 먼저 해제합니다.
        InvokeStaticMethod(typeof(CompendiumCatalogService), "ResetStaticState");
        InvokeStaticMethod(typeof(ModObjectFactory), "ResetStaticState");
        InvokeStaticMethod<ModLoader>("ResetStaticState");
        ModAssetLoader.ReleaseRuntimeIcons();
        InvokeStaticMethod<LuaManager>("ResetStaticState");
        InvokeStaticMethod(typeof(NarrativeRuntimeConditions), "ResetStaticState");
        NarrativeConditionRegistry.ResetToBuiltInDefaults();
        EventStructs.DamageTypeRegistry.Reset();
        GameItem.Types.WeaponClassRegistry.Reset();
        LocationTypeRegistry.Reset();
        StatTargetRegistry.Reset();
        CombatVFXPresetRegistry.Reset();

        if (resetLocalization)
        {
            LocalizationManager.Clear();
            LocalizationManager.CurrentLanguage = LocalizationManager.DEFAULT_LANGUAGE;
        }
    }

    /// <summary>
    /// 일시적 싱글턴과 Lua/모드 정적 상태를 모두 초기화합니다.
    /// </summary>
    public static void ResetAllTestStaticState(bool resetLocalization = true)
    {
        ResetLuaAndModStaticState(resetLocalization);
        ResetTransientSingletons();
    }

    /// <summary>
    /// 지정한 타입의 비공개/공개 정적 메서드를 호출합니다.
    /// </summary>
    public static void InvokeStaticMethod<TOwner>(string methodName)
    {
        InvokeStaticMethod(typeof(TOwner), methodName);
    }

    /// <summary>
    /// 지정한 타입의 비공개/공개 정적 메서드를 호출합니다.
    /// </summary>
    public static void InvokeStaticMethod(Type ownerType, string methodName)
    {
        if (ownerType == null || string.IsNullOrEmpty(methodName))
        {
            return;
        }

        MethodInfo method = ownerType.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method != null)
        {
            method.Invoke(null, null);
        }
    }

    /// <summary>
    /// 지정한 타입의 비공개 정적 필드에 값을 설정합니다.
    /// </summary>
    public static void SetStaticField<TOwner>(string fieldName, object value)
    {
        FieldInfo field = typeof(TOwner).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field != null)
        {
            field.SetValue(null, value);
        }
    }

    /// <summary>
    /// 지정한 타입의 자동 구현 정적 프로퍼티 백킹 필드(&lt;PropertyName&gt;k__BackingField)에 값을 설정합니다.
    /// </summary>
    public static void SetStaticBackingField<TOwner>(string propertyName, object value)
    {
        SetStaticField<TOwner>($"<{propertyName}>k__BackingField", value);
    }

    private static void ResetSingletonBacking<TOwner>(string instanceFieldName, string shuttingDownFieldName)
    {
        if (!string.IsNullOrEmpty(instanceFieldName))
        {
            SetStaticField<TOwner>(instanceFieldName, null);
        }
        if (!string.IsNullOrEmpty(shuttingDownFieldName))
        {
            SetStaticField<TOwner>(shuttingDownFieldName, false);
        }
    }

    private static void ResetAutoPropertyBacking<TOwner>(string propertyName)
    {
        SetStaticBackingField<TOwner>(propertyName, null);
    }
}
