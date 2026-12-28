using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 전투 VFX 프리셋 문자열 파싱·유효성 검증·기본 색상(Hex/Color) 조회용 순수 유틸리티입니다.
/// 동적 레지스트리(CombatVFXPresetRegistry)에 위임하여 기본 15종(및 None)과 유저 모드 커스텀 프리셋을 동일하게 처리합니다.
/// </summary>
public static class CombatVFXPresetUtility
{
    /// <summary>
    /// 문자열을 등록된 전투 VFX 프리셋 정수 ID로 대소문자 구분 없이 파싱합니다.
    /// 빈 문자열이나 미등록 키는 false와 CombatVFXPresetRegistry.NoneId를 반환합니다.
    /// </summary>
    public static bool TryParsePreset(string raw, out int presetId)
    {
        if (CombatVFXPresetRegistry.TryGetId(raw, out int parsedId))
        {
            presetId = parsedId;
            return true;
        }

        presetId = CombatVFXPresetRegistry.NoneId;
        return false;
    }

    /// <summary>
    /// HTML 색상 문자열(예: "#FF5A36", "#38BDF8CC")을 Unity Color로 파싱합니다.
    /// </summary>
    public static bool TryParseColor(string raw, out Color color)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            color = Color.white;
            return false;
        }

        string trimmed = raw.Trim();
        return ColorUtility.TryParseHtmlString(trimmed, out color);
    }

    /// <summary>
    /// YAML vfxColor 오버라이드가 없을 때 각 프리셋이 사용하는 기본 시맨틱 색상을 반환합니다.
    /// </summary>
    public static Color GetDefaultColor(int presetId)
    {
        return CombatVFXPresetRegistry.GetDefaultColor(presetId);
    }
}

/// <summary>
/// 전투 VFX 단발 재생 요청 페이로드입니다. 핫패스 힙 할당 및 문자열 조회를 피하기 위해
/// 값 타입(struct)과 동적 레지스트리 정수 ID(presetId)로 정의합니다.
/// </summary>
public struct CombatVFXRequest
{
    public int presetId;
    public Vector3 position;
    public Quaternion rotation;
    public Vector3 targetPosition;
    public bool hasTargetPosition;
    public Color color;
    public bool hasColorOverride;
    public float scale;
    public float durationOverride;
    public bool useUnscaledTime;
    public float speedScale;
    public float suppressDuplicateWindow;

    public static CombatVFXRequest Create(
        int presetId,
        Vector3 position,
        Quaternion? rotation = null,
        Color? colorOverride = null,
        float scale = 1f,
        bool useUnscaledTime = false,
        float speedScale = 1f,
        float suppressDuplicateWindow = 0f)
    {
        return new CombatVFXRequest
        {
            presetId = presetId,
            position = position,
            rotation = rotation.HasValue ? rotation.Value : Quaternion.identity,
            targetPosition = position,
            hasTargetPosition = false,
            color = colorOverride.HasValue ? colorOverride.Value : Color.white,
            hasColorOverride = colorOverride.HasValue,
            scale = scale > 0f ? scale : 1f,
            durationOverride = 0f,
            useUnscaledTime = useUnscaledTime,
            speedScale = speedScale > 0f ? speedScale : 1f,
            suppressDuplicateWindow = suppressDuplicateWindow > 0f ? suppressDuplicateWindow : 0f
        };
    }

    /// <summary>
    /// 문자열 프리셋 키를 레지스트리 ID로 해석해 요청 페이로드를 생성합니다.
    /// 미등록 키는 InvalidId(-1)로 설정되어 재생 시 에러 없이 안전하게 무시됩니다.
    /// </summary>
    public static CombatVFXRequest CreateByKey(
        string presetKey,
        Vector3 position,
        Quaternion? rotation = null,
        Color? colorOverride = null,
        float scale = 1f,
        bool useUnscaledTime = false,
        float speedScale = 1f,
        float suppressDuplicateWindow = 0f)
    {
        int resolvedId = CombatVFXPresetRegistry.GetId(presetKey);
        return Create(
            resolvedId,
            position,
            rotation,
            colorOverride,
            scale,
            useUnscaledTime,
            speedScale,
            suppressDuplicateWindow);
    }
}

/// <summary>
/// L0 코어 계층에서 공용·커스텀 전투 VFX 풀링 재생 기능을 추상화하는 서비스 계약입니다.
/// L2 World 계층이 L3 Managers(CombatVFXManager)를 직접 역참조하지 않도록 분리합니다.
/// </summary>
public interface ICombatVFXService
{
    int ActiveCount { get; }
    int PooledCount { get; }
    int PendingSpawnCount { get; }

    bool Play(in CombatVFXRequest request);

    /// <summary>
    /// 등록된 프리셋 키로 VFX를 재생합니다. 미등록 키나 "None"이면 예외 없이 false를 반환합니다.
    /// </summary>
    bool PlayByKey(string presetKey, Vector3 position, float scale = 1f, string colorHex = null);

    /// <summary>
    /// 동적 레지스트리 정수 ID로 VFX를 재생합니다. 미등록 ID나 NoneId(0)이면 예외 없이 false를 반환합니다.
    /// </summary>
    bool PlayById(int presetId, Vector3 position, float scale = 1f, string colorHex = null);

    /// <summary>
    /// 시전자에서 목표 지점으로 투사체 VFX를 발사하고 예상 비행 시간(초)을 반환합니다.
    /// 도착 시 onArrive 콜백을 호출합니다.
    /// </summary>
    float PlayProjectile(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        Action onArrive = null);

    /// <summary>
    /// 시전자에서 목표 지점으로 투사체 VFX를 발사하고 도착(또는 취소) 시점까지 대기하는 UniTask를 반환합니다.
    /// </summary>
    UniTask PlayProjectileAsync(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 기존 Hex AoE 좌표 리스트를 중심 타일로부터 거리별 시차(delayPerDistance)로 순차 발동합니다.
    /// </summary>
    void PlayAoEWave(
        Vector3 originWorld,
        IReadOnlyList<Vector3> tileWorldPositions,
        IReadOnlyList<int> hexDistances,
        Color? colorOverride = null,
        float delayPerDistance = 0.04f,
        float scale = 1f);

    /// <summary>
    /// 지정한 정수 프리셋 ID에 커스텀 프리팹 오버라이드를 등록합니다.
    /// </summary>
    void RegisterPresetPrefab(int presetId, GameObject prefab);

    /// <summary>
    /// 지정한 프리셋 키에 커스텀 프리팹 오버라이드를 등록합니다. 미등록 커스텀 키는 자동 등록됩니다.
    /// </summary>
    bool RegisterPresetPrefabByKey(string presetKey, GameObject prefab);

    /// <summary>
    /// 재생 중인 모든 VFX와 예약된 지연 파동을 즉시 풀에 반환/취소합니다.
    /// </summary>
    void ClearAllActive();
}

/// <summary>
/// L0 코어 전투 VFX 서비스 로케이터입니다.
/// CombatVFXManager가 등록되지 않은 단위 테스트/헤드리스 환경에서도 부작용 없이 안전하게 무시됩니다.
/// </summary>
public static class CombatVFXServiceLocator
{
    private static ICombatVFXService _current;

    public static ICombatVFXService Current => _current;

    public static void Register(ICombatVFXService service)
    {
        _current = service;
    }

    public static void Unregister(ICombatVFXService service)
    {
        if (ReferenceEquals(_current, service))
        {
            _current = null;
        }
    }

    public static bool Play(in CombatVFXRequest request)
    {
        return _current != null && _current.Play(in request);
    }

    public static bool PlayByKey(string presetKey, Vector3 position, float scale = 1f, string colorHex = null)
    {
        return _current != null && _current.PlayByKey(presetKey, position, scale, colorHex);
    }

    public static bool PlayById(int presetId, Vector3 position, float scale = 1f, string colorHex = null)
    {
        return _current != null && _current.PlayById(presetId, position, scale, colorHex);
    }

    public static bool RegisterPresetPrefabByKey(string presetKey, GameObject prefab)
    {
        return _current != null && _current.RegisterPresetPrefabByKey(presetKey, prefab);
    }

    public static float PlayProjectile(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        Action onArrive = null)
    {
        if (_current == null)
        {
            onArrive?.Invoke();
            return 0f;
        }

        return _current.PlayProjectile(from, to, colorOverride, speed, scale, onArrive);
    }

    public static UniTask PlayProjectileAsync(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        CancellationToken cancellationToken = default)
    {
        if (_current == null)
        {
            return UniTask.CompletedTask;
        }

        return _current.PlayProjectileAsync(from, to, colorOverride, speed, scale, cancellationToken);
    }

    public static void PlayAoEWave(
        Vector3 originWorld,
        IReadOnlyList<Vector3> tileWorldPositions,
        IReadOnlyList<int> hexDistances,
        Color? colorOverride = null,
        float delayPerDistance = 0.04f,
        float scale = 1f)
    {
        _current?.PlayAoEWave(originWorld, tileWorldPositions, hexDistances, colorOverride, delayPerDistance, scale);
    }

    public static void ClearAllActive()
    {
        _current?.ClearAllActive();
    }
}
