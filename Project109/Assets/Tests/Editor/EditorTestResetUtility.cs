using System;
using System.Reflection;
using UnityEngine;

/// <summary>
/// EditMode 단위 테스트 종료([TearDown]) 시 정적 싱글턴 참조, _isShuttingDown 플래그,
/// 액션 큐, 도감 캐시, 배속 및 Time.timeScale을 일관되게 초기화하는 공용 유틸리티입니다.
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
        Time.timeScale = 1f;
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
