using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 카테고리별 공용 경량 전투 VFX 프리셋 15종(및 미지정/비활성 None) 열거형입니다.
/// 시전/공격 측은 CardData YAML의 vfxPreset으로 지정하고,
/// 피격·이동·사망 결과 측은 전투 이벤트/액션에서 자동 분기합니다.
/// </summary>
public enum CombatVFXPreset
{
    None = 0,
    Slash = 1,
    Thrust = 2,
    Projectile = 3,
    AoEWave = 4,
    HitImpact = 5,
    ShieldGain = 6,
    ShieldBlock = 7,
    ShieldBreak = 8,
    Heal = 9,
    BuffAura = 10,
    DebuffMark = 11,
    StepDust = 12,
    DashDust = 13,
    DeathBurst = 14,
    PlayerDeath = 15
}

/// <summary>
/// CombatVFXPreset 문자열 파싱·유효성 검증·기본 색상(Hex/Color) 조회용 순수 유틸리티입니다.
/// </summary>
public static class CombatVFXPresetUtility
{
    public const int PresetEnumCount = 16; // None(0) + 15종 프리셋

    /// <summary>
    /// 문자열을 CombatVFXPreset으로 대소문자 구분 없이 파싱합니다.
    /// 빈 문자열이나 null은 false를 반환합니다.
    /// </summary>
    public static bool TryParsePreset(string raw, out CombatVFXPreset preset)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            preset = CombatVFXPreset.None;
            return false;
        }

        string trimmed = raw.Trim();
        if (Enum.TryParse(trimmed, ignoreCase: true, out CombatVFXPreset parsed) &&
            Enum.IsDefined(typeof(CombatVFXPreset), parsed))
        {
            preset = parsed;
            return true;
        }

        preset = CombatVFXPreset.None;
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
    public static Color GetDefaultColor(CombatVFXPreset preset)
    {
        switch (preset)
        {
            case CombatVFXPreset.Slash: return new Color(0.98f, 0.92f, 0.78f, 1f);
            case CombatVFXPreset.Thrust: return new Color(0.95f, 0.96f, 1.00f, 1f);
            case CombatVFXPreset.Projectile: return new Color(1.00f, 0.78f, 0.36f, 1f);
            case CombatVFXPreset.AoEWave: return new Color(1.00f, 0.56f, 0.24f, 1f);
            case CombatVFXPreset.HitImpact: return new Color(1.00f, 0.42f, 0.26f, 1f);
            case CombatVFXPreset.ShieldGain: return new Color(0.36f, 0.78f, 1.00f, 1f);
            case CombatVFXPreset.ShieldBlock: return new Color(0.58f, 0.90f, 1.00f, 1f);
            case CombatVFXPreset.ShieldBreak: return new Color(0.70f, 0.95f, 1.00f, 1f);
            case CombatVFXPreset.Heal: return new Color(0.32f, 0.90f, 0.56f, 1f);
            case CombatVFXPreset.BuffAura: return new Color(0.98f, 0.80f, 0.28f, 1f);
            case CombatVFXPreset.DebuffMark: return new Color(0.72f, 0.34f, 0.92f, 1f);
            case CombatVFXPreset.StepDust: return new Color(0.76f, 0.70f, 0.60f, 0.72f);
            case CombatVFXPreset.DashDust: return new Color(0.88f, 0.84f, 0.74f, 0.92f);
            case CombatVFXPreset.DeathBurst: return new Color(0.92f, 0.26f, 0.22f, 1f);
            case CombatVFXPreset.PlayerDeath: return new Color(0.98f, 0.22f, 0.26f, 1f);
            default: return Color.white;
        }
    }
}

/// <summary>
/// 전투 VFX 단발 재생 요청 페이로드입니다. 핫패스 힙 할당을 피하기 위해 값 타입(struct)으로 정의합니다.
/// </summary>
public struct CombatVFXRequest
{
    public CombatVFXPreset preset;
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
        CombatVFXPreset preset,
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
            preset = preset,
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
}

/// <summary>
/// L0 코어 계층에서 공용 전투 VFX 풀링 재생 기능을 추상화하는 서비스 계약입니다.
/// L2 World 계층이 L3 Managers(CombatVFXManager)를 직접 역참조하지 않도록 분리합니다.
/// </summary>
public interface ICombatVFXService
{
    int ActiveCount { get; }
    int PooledCount { get; }
    int PendingSpawnCount { get; }

    bool Play(in CombatVFXRequest request);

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
    /// 특정 프리셋에 커스텀 프리팹 오버라이드를 등록합니다.
    /// </summary>
    void RegisterPresetPrefab(CombatVFXPreset preset, GameObject prefab);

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
