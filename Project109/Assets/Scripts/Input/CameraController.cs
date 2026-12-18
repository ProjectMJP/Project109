using System;
using UnityEngine;

/// <summary>
/// 카메라의 현재 제어 상태를 나타냅니다.
/// </summary>
public enum CameraControlMode
{
    Free,
    Focusing,
    Following,
    ManualPan
}

/// <summary>
/// 우클릭 드래그 팬, 부드러운 포커싱, 대상 추적, 맵 경계 클램핑,
/// 줌 오버라이드 및 전투 배속 연동 보간을 담당하는 L5 Input 계층 카메라 컨트롤러입니다.
/// </summary>
public class CameraController : MonoBehaviour
{
    public static CameraController instance { get; private set; }

    [Header("Focus & Follow")]
    [SerializeField, Min(0.05f)] private float defaultFocusDuration = 0.4f;
    [SerializeField, Min(0.5f)] private float followSmoothSpeed = 7f;
    [SerializeField, Min(5f)] private float minOrthoGroundDistance = 18f;

    [Header("Manual Pan & Bounds")]
    [SerializeField, Min(0f)] private float panDragThresholdPixels = 8f;
    [SerializeField, Min(0f)] private float defaultBoundsPadding = 2.5f;

    [Header("Zoom")]
    [SerializeField, Min(0.5f)] private float zoomSmoothSpeed = 8f;
    [SerializeField, Min(1f)] private float minZoomSize = 2.5f;
    [SerializeField, Min(2f)] private float maxZoomSize = 40f;

    [Header("Screen Shake & HitStop")]
    [SerializeField, Min(0.1f)] private float maxShakeIntensity = 0.6f;
    [SerializeField, Min(1f)] private float shakeFrequency = 38f;
    [SerializeField, Min(0.01f)] private float maxHitStopDuration = 0.14f;
    [SerializeField, Range(0.01f, 0.5f)] private float defaultHitStopTimeScale = 0.05f;

    // CameraDragGuardTests 등 테스트 리플렉션 호환을 위해 필드명 유지
    private Camera mainCamera;
    private Camera _boundCamera;
    private Camera[] _childCameras = Array.Empty<Camera>();

    private bool _hasCapturedBaseZoom;
    private float _baseZoomSize = 5f;
    private bool _hasZoomOverride;
    private float _zoomOverrideSize = 5f;

    private Transform _followTarget;
    private bool _hasBounds;
    private Bounds _worldBounds;
    private float _activeBoundsPadding;
    private float _boundsGroundY;

    private float _timeScale = 1f;

    private Vector3 _focusStartPos;
    private Vector3 _focusTargetPos;
    private float _focusElapsed;
    private float _focusDuration;

    private bool _isPanPressing;
    private bool _hasExceededPanThreshold;
    private Vector2 _panStartScreenPos;
    private Vector3 _dragOriginGroundPoint;
    private bool _hasDragOriginGround;
    private Vector3 _dragOriginWorld;

    // 스크린 셰이크 상태 (기본 카메라 위치에서 오프셋만 분리 적용하여 드리프트 방지)
    private float _shakeIntensity;
    private float _shakeDuration;
    private float _shakeElapsed;
    private float _shakeSeed;
    private Vector3 _appliedShakeOffset;

    // 히트스톱 상태 (unscaledDeltaTime 기반, PauseMenuPanel Time.timeScale == 0 충돌 방어)
    private bool _isHitStopActive;
    private float _hitStopRemaining;
    private float _hitStopPreTimeScale = 1f;
    private bool _restoreTimeScaleOnUnpause;

    public CameraControlMode CurrentMode { get; private set; } = CameraControlMode.Free;
    public Transform FollowTarget => _followTarget;
    public bool HasBounds => _hasBounds;
    public Bounds CurrentBounds => _worldBounds;
    public float TimeScale => _timeScale;
    public bool IsManualPanning => _isPanPressing && _hasExceededPanThreshold;
    public bool IsZoomOverridden => _hasZoomOverride;
    public float BaseZoomSize => _baseZoomSize;
    public float TargetZoomSize => _hasZoomOverride ? _zoomOverrideSize : _baseZoomSize;
    public bool IsShaking => _shakeDuration > 0f && _shakeElapsed < _shakeDuration && _shakeIntensity > 0f;
    public Vector3 CurrentShakeOffset => _appliedShakeOffset;
    public bool IsHitStopActive => _isHitStopActive;
    public float HitStopRemaining => _hitStopRemaining;

    /// <summary>
    /// 사용자가 실제로 우클릭 드래그 임계치를 넘어 수동 팬을 시작할 때 발행됩니다.
    /// </summary>
    public event Action OnManualPanStarted;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else if (instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _activeBoundsPadding = defaultBoundsPadding;
        EnsureCameraBound();
    }

    private void Start()
    {
        EnsureCameraBound();
        SubscribeInputEvents();
    }

    private void OnEnable()
    {
        EnsureCameraBound();
        SubscribeInputEvents();
    }

    private void OnDisable()
    {
        CancelPanState();
        ClearShakeImmediate();
        CancelHitStopImmediate();
        UnsubscribeInputEvents();
    }

    private void OnDestroy()
    {
        CancelPanState();
        ClearShakeImmediate();
        CancelHitStopImmediate();
        UnsubscribeInputEvents();
        OnManualPanStarted = null;

        if (instance == this)
        {
            instance = null;
        }
    }

    private void LateUpdate()
    {
        float unscaledDt = Time.unscaledDeltaTime;
        StepHitStop(unscaledDt);
        // 일시정지(Time.timeScale == 0) 중에는 셰이크도 정지하고, 히트스톱 중에는 미세 진동이 살아있도록 unscaledDt 사용
        float shakeDt = Time.timeScale > 0f ? unscaledDt : 0f;
        StepCamera(Time.deltaTime, shakeDt);
    }

    private void SubscribeInputEvents()
    {
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.OnCameraPanStartEvent -= HandleCameraPanStart;
            PlayerInputController.instance.OnCameraPanStartEvent += HandleCameraPanStart;

            PlayerInputController.instance.OnCameraPanDragEvent -= HandleCameraPanDrag;
            PlayerInputController.instance.OnCameraPanDragEvent += HandleCameraPanDrag;

            PlayerInputController.instance.OnCameraPanEndEvent -= HandleCameraPanEnd;
            PlayerInputController.instance.OnCameraPanEndEvent += HandleCameraPanEnd;

            PlayerInputController.instance.OnCameraFocusRequested -= HandleFocusRequested;
            PlayerInputController.instance.OnCameraFocusRequested += HandleFocusRequested;

            PlayerInputController.instance.OnCameraFollowRequested -= HandleFollowRequested;
            PlayerInputController.instance.OnCameraFollowRequested += HandleFollowRequested;

            PlayerInputController.instance.OnCameraStopFollowRequested -= HandleStopFollowRequested;
            PlayerInputController.instance.OnCameraStopFollowRequested += HandleStopFollowRequested;

            PlayerInputController.instance.OnCameraZoomMultiplierRequested -= HandleZoomMultiplierRequested;
            PlayerInputController.instance.OnCameraZoomMultiplierRequested += HandleZoomMultiplierRequested;

            PlayerInputController.instance.OnCameraZoomResetRequested -= HandleZoomResetRequested;
            PlayerInputController.instance.OnCameraZoomResetRequested += HandleZoomResetRequested;
        }
    }

    private void UnsubscribeInputEvents()
    {
        // 종료/해제 시점에는 HasInstance를 먼저 확인하여 불필요한 싱글턴 지연 생성을 방지합니다.
        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnCameraPanStartEvent -= HandleCameraPanStart;
            PlayerInputController.instance.OnCameraPanDragEvent -= HandleCameraPanDrag;
            PlayerInputController.instance.OnCameraPanEndEvent -= HandleCameraPanEnd;
            PlayerInputController.instance.OnCameraFocusRequested -= HandleFocusRequested;
            PlayerInputController.instance.OnCameraFollowRequested -= HandleFollowRequested;
            PlayerInputController.instance.OnCameraStopFollowRequested -= HandleStopFollowRequested;
            PlayerInputController.instance.OnCameraZoomMultiplierRequested -= HandleZoomMultiplierRequested;
            PlayerInputController.instance.OnCameraZoomResetRequested -= HandleZoomResetRequested;
        }
    }

    private bool EnsureCameraBound()
    {
        if (mainCamera == null)
        {
            mainCamera = GetComponent<Camera>();
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
            }
        }

        if (mainCamera == null)
        {
            return false;
        }

        if (_boundCamera != mainCamera)
        {
            _boundCamera = mainCamera;
            _childCameras = mainCamera.GetComponentsInChildren<Camera>(true);

            if (!_hasCapturedBaseZoom)
            {
                _baseZoomSize = mainCamera.orthographic ? mainCamera.orthographicSize : mainCamera.fieldOfView;
                _hasCapturedBaseZoom = true;
            }
        }

        return true;
    }

    private void HandleFocusRequested(Vector3 targetPos)
    {
        FocusOnPosition(targetPos);
    }

    private void HandleFollowRequested(Transform target)
    {
        StartFollow(target);
    }

    private void HandleStopFollowRequested(Transform target)
    {
        StopFollow(target);
    }

    private void HandleZoomMultiplierRequested(float multiplier)
    {
        SetZoomMultiplier(multiplier);
    }

    private void HandleZoomResetRequested()
    {
        ResetZoom();
    }

    /// <summary>
    /// 지정한 월드 좌표가 화면 중앙에 오도록 카메라를 부드럽게(또는 즉시) 이동시킵니다.
    /// </summary>
    public void FocusOnPosition(Vector3 worldPos, float duration = -1f, bool immediate = false)
    {
        if (!EnsureCameraBound())
        {
            return;
        }

        _followTarget = null;
        _isPanPressing = false;
        _hasExceededPanThreshold = false;

        Vector3 targetCamPos = ClampCameraPosition(CalculateCameraPositionForGroundTarget(worldPos));
        float effectiveDuration = duration > 0f ? duration : defaultFocusDuration;

        if (immediate || effectiveDuration <= 0f)
        {
            RemoveAppliedShakeOffset();
            mainCamera.transform.position = targetCamPos;
            ReapplyShakeOffset();
            CurrentMode = CameraControlMode.Free;
            return;
        }

        RemoveAppliedShakeOffset();
        _focusStartPos = mainCamera.transform.position;
        ReapplyShakeOffset();
        _focusTargetPos = targetCamPos;
        _focusElapsed = 0f;
        _focusDuration = effectiveDuration;
        CurrentMode = CameraControlMode.Focusing;
    }

    /// <summary>
    /// 지정한 대상 트랜스폼을 부드럽게 추적합니다.
    /// 수동 드래그 중에는 추적을 강제로 덮어쓰지 않습니다.
    /// </summary>
    public void StartFollow(Transform target, bool snapImmediately = false)
    {
        if (target == null)
        {
            StopFollow();
            return;
        }

        if (_isPanPressing && _hasExceededPanThreshold)
        {
            return;
        }

        _followTarget = target;
        CurrentMode = CameraControlMode.Following;

        if (snapImmediately && EnsureCameraBound())
        {
            RemoveAppliedShakeOffset();
            mainCamera.transform.position = ClampCameraPosition(CalculateCameraPositionForGroundTarget(target.position));
            ReapplyShakeOffset();
        }
    }

    /// <summary>
    /// 현재 대상 추적을 중단하고 자유 시점(Free)으로 전환합니다.
    /// </summary>
    public void StopFollow(Transform target = null)
    {
        if (target != null && _followTarget != target)
        {
            return;
        }

        _followTarget = null;
        if (CurrentMode == CameraControlMode.Following)
        {
            CurrentMode = CameraControlMode.Free;
        }
    }

    /// <summary>
    /// 현재 지정한 대상을 추적 중인지 반환합니다.
    /// </summary>
    public bool IsFollowingTarget(Transform target)
    {
        return CurrentMode == CameraControlMode.Following && target != null && _followTarget == target;
    }

    /// <summary>
    /// 카메라 팬·포커스 이동을 제한할 월드 경계를 설정합니다.
    /// </summary>
    public void SetBounds(Bounds worldBounds, float padding = -1f)
    {
        _worldBounds = worldBounds;
        _hasBounds = true;
        _boundsGroundY = worldBounds.center.y;
        _activeBoundsPadding = padding >= 0f ? padding : defaultBoundsPadding;
    }

    /// <summary>
    /// 설정된 월드 경계를 해제합니다.
    /// </summary>
    public void ClearBounds()
    {
        _hasBounds = false;
        _worldBounds = default;
        _boundsGroundY = 0f;
        _activeBoundsPadding = defaultBoundsPadding;
    }

    /// <summary>
    /// 타깃팅 시야 확보 등을 위해 기본 줌에서 임시 줌 크기(OrthographicSize / FOV)로 보간합니다.
    /// </summary>
    public void SetZoomOverride(float targetSize, bool immediate = false)
    {
        if (!EnsureCameraBound())
        {
            return;
        }

        float upperBound = Mathf.Max(maxZoomSize, _baseZoomSize * 2f);
        float clamped = Mathf.Clamp(targetSize, minZoomSize, upperBound);
        _hasZoomOverride = true;
        _zoomOverrideSize = clamped;

        if (immediate)
        {
            ApplyZoomToCameras(_zoomOverrideSize);
        }
    }

    /// <summary>
    /// 기본 줌 크기에 배율을 적용한 임시 줌 오버라이드를 설정합니다.
    /// </summary>
    public void SetZoomMultiplier(float multiplier, bool immediate = false)
    {
        if (!EnsureCameraBound())
        {
            return;
        }

        SetZoomOverride(_baseZoomSize * Mathf.Max(0.1f, multiplier), immediate);
    }

    /// <summary>
    /// 임시 줌 오버라이드를 해제하고 기본 줌 크기로 복귀합니다.
    /// </summary>
    public void ResetZoom(bool immediate = false)
    {
        _hasZoomOverride = false;
        if (immediate && EnsureCameraBound())
        {
            ApplyZoomToCameras(_baseZoomSize);
        }
    }

    /// <summary>
    /// 전투 배속(1x / 1.5x / 2x)에 연동하여 자동 포커스·추적·줌 보간 배율을 설정합니다.
    /// </summary>
    public void SetTimeScale(float scale)
    {
        _timeScale = Mathf.Max(0.1f, scale);
    }

    /// <summary>
    /// 카메라 스크린 셰이크를 추가합니다.
    /// 연속 피격 시 더 강한 셰이크 강도를 우선 채택하고 지속 시간을 갱신하며, 기본 카메라 위치 드리프트를 방지합니다.
    /// </summary>
    public void AddShake(float intensity, float duration)
    {
        if (intensity <= 0f || duration <= 0f || !EnsureCameraBound())
        {
            return;
        }

        float clampedIntensity = Mathf.Min(intensity, maxShakeIntensity);
        float scaledDuration = Mathf.Max(0.03f, duration / Mathf.Max(0.1f, _timeScale));

        if (IsShaking)
        {
            _shakeIntensity = Mathf.Min(maxShakeIntensity, Mathf.Max(_shakeIntensity, clampedIntensity));
            float remaining = Mathf.Max(0f, _shakeDuration - _shakeElapsed);
            _shakeDuration = Mathf.Max(remaining, scaledDuration);
            _shakeElapsed = 0f;
        }
        else
        {
            _shakeIntensity = clampedIntensity;
            _shakeDuration = scaledDuration;
            _shakeElapsed = 0f;
            _shakeSeed += 17.31f;
        }
    }

    /// <summary>
    /// 진행 중인 스크린 셰이크를 즉시 해제하고 카메라 위치를 기준 위치로 원복합니다.
    /// </summary>
    public void ClearShakeImmediate()
    {
        RemoveAppliedShakeOffset();
        _shakeIntensity = 0f;
        _shakeDuration = 0f;
        _shakeElapsed = 0f;
    }

    /// <summary>
    /// 강타·배후(1.5x)·충돌·처치 시 짧은 히트스톱(Time.timeScale 순간 감속)을 발동합니다.
    /// 이미 일시정지(Time.timeScale <= 0) 상태이면 개입하지 않아 PauseMenuPanel과 충돌하지 않습니다.
    /// </summary>
    public void TriggerHitStop(float unscaledDuration, float slowTimeScale = -1f)
    {
        if (unscaledDuration <= 0f)
        {
            return;
        }

        // 일시정지 중에는 Time.timeScale을 건드리지 않습니다.
        if (Time.timeScale <= 0f)
        {
            return;
        }

        float clampedDuration = Mathf.Min(unscaledDuration, maxHitStopDuration);
        float targetScale = slowTimeScale > 0f
            ? Mathf.Clamp(slowTimeScale, 0.01f, 0.5f)
            : defaultHitStopTimeScale;

        if (!_isHitStopActive)
        {
            _hitStopPreTimeScale = Time.timeScale;
            _isHitStopActive = true;
            _hitStopRemaining = clampedDuration;
            _restoreTimeScaleOnUnpause = false;
            Time.timeScale = Mathf.Min(Time.timeScale, targetScale);
        }
        else
        {
            _hitStopRemaining = Mathf.Max(_hitStopRemaining, clampedDuration);
            Time.timeScale = Mathf.Min(Time.timeScale, targetScale);
        }
    }

    /// <summary>
    /// 플레이어 사망 등 강조 연출용 짧은 슬로우모션(unscaledDuration 기준)을 발동합니다.
    /// 일반 히트스톱과 동일한 PauseMenuPanel 충돌 가드 및 자동 Time.timeScale 복원 경로를 공유합니다.
    /// </summary>
    public void TriggerSlowMotion(float unscaledDuration, float slowTimeScale = 0.2f)
    {
        if (unscaledDuration <= 0f || Time.timeScale <= 0f)
        {
            return;
        }

        float clampedDuration = Mathf.Min(unscaledDuration, 0.5f);
        float targetScale = Mathf.Clamp(slowTimeScale, 0.05f, 0.75f);

        if (!_isHitStopActive)
        {
            _hitStopPreTimeScale = Time.timeScale;
            _isHitStopActive = true;
            _hitStopRemaining = clampedDuration;
            _restoreTimeScaleOnUnpause = false;
            Time.timeScale = Mathf.Min(Time.timeScale, targetScale);
        }
        else
        {
            _hitStopRemaining = Mathf.Max(_hitStopRemaining, clampedDuration);
            Time.timeScale = Mathf.Min(Time.timeScale, targetScale);
        }
    }

    /// <summary>
    /// 진행 중인 히트스톱을 즉시 중단하고 이전 Time.timeScale로 원복합니다.
    /// (현재 일시정지 상태라면 Time.timeScale == 0을 유지하고 일시정지 해제 시 복원합니다.)
    /// </summary>
    public void CancelHitStopImmediate()
    {
        if (!_isHitStopActive)
        {
            _restoreTimeScaleOnUnpause = false;
            return;
        }

        _isHitStopActive = false;
        _hitStopRemaining = 0f;

        if (Time.timeScale > 0f)
        {
            Time.timeScale = _hitStopPreTimeScale > 0f ? _hitStopPreTimeScale : 1f;
            _restoreTimeScaleOnUnpause = false;
        }
        else
        {
            _restoreTimeScaleOnUnpause = true;
        }
    }

    /// <summary>
    /// 히트스톱 타이머를 unscaledDeltaTime만큼 진행합니다. LateUpdate에서 자동 호출되며 EditMode 테스트에서도 직접 호출할 수 있습니다.
    /// </summary>
    public void StepHitStop(float unscaledDeltaTime)
    {
        if (_restoreTimeScaleOnUnpause)
        {
            if (Time.timeScale > 0f)
            {
                Time.timeScale = _hitStopPreTimeScale > 0f ? _hitStopPreTimeScale : 1f;
                _restoreTimeScaleOnUnpause = false;
            }
            return;
        }

        if (!_isHitStopActive)
        {
            return;
        }

        // 히트스톱 도중 PauseMenuPanel 등으로 일시정지(Time.timeScale == 0)가 개입되면 즉시 양보하고 해제 시 복원을 예약합니다.
        if (Time.timeScale <= 0f)
        {
            _isHitStopActive = false;
            _hitStopRemaining = 0f;
            _restoreTimeScaleOnUnpause = true;
            return;
        }

        float dt = Mathf.Max(0f, unscaledDeltaTime);
        _hitStopRemaining -= dt;
        if (_hitStopRemaining <= 0f)
        {
            _isHitStopActive = false;
            _hitStopRemaining = 0f;
            Time.timeScale = _hitStopPreTimeScale > 0f ? _hitStopPreTimeScale : 1f;
        }
    }

    /// <summary>
    /// 지정한 델타 타임만큼 카메라 포커싱·추적·줌 보간 및 스크린 셰이크를 진행합니다.
    /// LateUpdate에서 자동 호출되며 EditMode 테스트에서도 직접 호출할 수 있습니다.
    /// </summary>
    public void StepCamera(float deltaTime, float shakeDeltaTime = -1f)
    {
        float effectiveShakeDt = shakeDeltaTime >= 0f ? shakeDeltaTime : deltaTime;
        if ((deltaTime <= 0f && effectiveShakeDt <= 0f) || !EnsureCameraBound())
        {
            return;
        }

        // 이전 프레임 셰이크 오프셋을 제거한 순수 기준 위치에서 포커스/추적 보간을 수행하여 드리프트를 방지합니다.
        RemoveAppliedShakeOffset();

        if (deltaTime > 0f)
        {
            float scaledDt = deltaTime * _timeScale;
            UpdateZoom(scaledDt);

            if (CurrentMode == CameraControlMode.Focusing)
            {
                _focusElapsed += scaledDt;
                float t = _focusDuration > 0f ? Mathf.Clamp01(_focusElapsed / _focusDuration) : 1f;
                float easeOut = 1f - Mathf.Pow(1f - t, 3f);
                mainCamera.transform.position = Vector3.Lerp(_focusStartPos, _focusTargetPos, easeOut);

                if (t >= 1f)
                {
                    mainCamera.transform.position = _focusTargetPos;
                    CurrentMode = CameraControlMode.Free;
                }
            }
            else if (CurrentMode == CameraControlMode.Following)
            {
                if (_followTarget == null)
                {
                    CurrentMode = CameraControlMode.Free;
                }
                else
                {
                    Vector3 desiredCamPos = ClampCameraPosition(CalculateCameraPositionForGroundTarget(_followTarget.position));
                    float alpha = 1f - Mathf.Exp(-followSmoothSpeed * scaledDt);
                    mainCamera.transform.position = Vector3.Lerp(mainCamera.transform.position, desiredCamPos, alpha);
                }
            }
        }

        UpdateShake(effectiveShakeDt);
    }

    private void UpdateShake(float deltaTime)
    {
        if (_shakeDuration <= 0f || _shakeIntensity <= 0f)
        {
            _appliedShakeOffset = Vector3.zero;
            return;
        }

        _shakeElapsed += deltaTime;
        if (_shakeElapsed >= _shakeDuration)
        {
            _shakeIntensity = 0f;
            _shakeDuration = 0f;
            _shakeElapsed = 0f;
            _appliedShakeOffset = Vector3.zero;
            return;
        }

        float normalized = Mathf.Clamp01(_shakeElapsed / _shakeDuration);
        float damping = (1f - normalized) * (1f - normalized);
        float phase = (_shakeElapsed * shakeFrequency) + _shakeSeed;

        float offsetX = (Mathf.PerlinNoise(phase, 0.37f) * 2f - 1f) * _shakeIntensity * damping;
        float offsetY = (Mathf.PerlinNoise(0.73f, phase) * 2f - 1f) * _shakeIntensity * damping;

        _appliedShakeOffset = mainCamera.transform.right * offsetX + mainCamera.transform.up * offsetY;
        mainCamera.transform.position += _appliedShakeOffset;
    }

    private void RemoveAppliedShakeOffset()
    {
        if (_appliedShakeOffset != Vector3.zero && mainCamera != null)
        {
            mainCamera.transform.position -= _appliedShakeOffset;
            _appliedShakeOffset = Vector3.zero;
        }
    }

    private void ReapplyShakeOffset()
    {
        if (_appliedShakeOffset != Vector3.zero && mainCamera != null)
        {
            mainCamera.transform.position += _appliedShakeOffset;
        }
    }

    private void UpdateZoom(float scaledDt)
    {
        float targetSize = TargetZoomSize;
        float currentSize = mainCamera.orthographic ? mainCamera.orthographicSize : mainCamera.fieldOfView;
        if (Mathf.Abs(currentSize - targetSize) <= 0.001f)
        {
            ApplyZoomToCameras(targetSize);
            return;
        }

        float alpha = 1f - Mathf.Exp(-zoomSmoothSpeed * scaledDt);
        float nextSize = Mathf.Lerp(currentSize, targetSize, alpha);
        ApplyZoomToCameras(nextSize);
    }

    private void ApplyZoomToCameras(float size)
    {
        if (mainCamera == null)
        {
            return;
        }

        if (mainCamera.orthographic)
        {
            mainCamera.orthographicSize = size;
            for (int i = 0; i < _childCameras.Length; i++)
            {
                Camera child = _childCameras[i];
                if (child != null && child != mainCamera && child.orthographic)
                {
                    child.orthographicSize = size;
                }
            }
        }
        else
        {
            mainCamera.fieldOfView = size;
            for (int i = 0; i < _childCameras.Length; i++)
            {
                Camera child = _childCameras[i];
                if (child != null && child != mainCamera && !child.orthographic)
                {
                    child.fieldOfView = size;
                }
            }
        }
    }

    private void HandleCameraPanStart(Vector2 screenPos)
    {
        if (!EnsureCameraBound() ||
            UIDragInputGuard.IsAnyUIDragging ||
            (PlayerInputController.HasInstance && PlayerInputController.instance.IsWorldInputBlocked))
        {
            CancelPanState();
            return;
        }

        _isPanPressing = true;
        _hasExceededPanThreshold = false;
        _panStartScreenPos = screenPos;
        _hasDragOriginGround = TryScreenToGroundPoint(screenPos, out _dragOriginGroundPoint);
        _dragOriginWorld = mainCamera.ScreenToWorldPoint(screenPos);
    }

    private void HandleCameraPanDrag(Vector2 screenPos)
    {
        if (!_isPanPressing || !EnsureCameraBound())
        {
            return;
        }

        if (UIDragInputGuard.IsAnyUIDragging ||
            (PlayerInputController.HasInstance && PlayerInputController.instance.IsWorldInputBlocked))
        {
            HandleCameraPanEnd();
            return;
        }

        if (!_hasExceededPanThreshold)
        {
            float thresholdSqr = panDragThresholdPixels * panDragThresholdPixels;
            if ((screenPos - _panStartScreenPos).sqrMagnitude < thresholdSqr)
            {
                return;
            }

            _hasExceededPanThreshold = true;
            _followTarget = null;
            CurrentMode = CameraControlMode.ManualPan;
            OnManualPanStarted?.Invoke();
        }

        Vector3 dragDelta;
        if (_hasDragOriginGround && TryScreenToGroundPoint(screenPos, out Vector3 currentGround))
        {
            dragDelta = _dragOriginGroundPoint - currentGround;
            dragDelta.y = 0f;
        }
        else
        {
            dragDelta = _dragOriginWorld - mainCamera.ScreenToWorldPoint(screenPos);
            dragDelta.y = 0f;
        }

        RemoveAppliedShakeOffset();
        mainCamera.transform.position = ClampCameraPosition(mainCamera.transform.position + dragDelta);
        ReapplyShakeOffset();

        // 이동 후 동일 지점 기준으로 다음 프레임 팬 기준점을 갱신합니다.
        _hasDragOriginGround = TryScreenToGroundPoint(screenPos, out _dragOriginGroundPoint);
        _dragOriginWorld = mainCamera.ScreenToWorldPoint(screenPos);
    }

    private void HandleCameraPanEnd()
    {
        CancelPanState();
    }

    private void CancelPanState()
    {
        _isPanPressing = false;
        _hasExceededPanThreshold = false;
        _hasDragOriginGround = false;

        if (CurrentMode == CameraControlMode.ManualPan)
        {
            CurrentMode = CameraControlMode.Free;
        }
    }

    private bool TryScreenToGroundPoint(Vector2 screenPos, out Vector3 groundPoint)
    {
        Ray ray = mainCamera.ScreenPointToRay(screenPos);
        float groundY = _hasBounds ? _boundsGroundY : 0f;
        Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, groundY, 0f));
        if (groundPlane.Raycast(ray, out float enter) && enter >= 0f)
        {
            groundPoint = ray.GetPoint(enter);
            return true;
        }

        groundPoint = default;
        return false;
    }

    private Vector3 CalculateCameraPositionForGroundTarget(Vector3 targetWorldPos)
    {
        Vector3 camPos = mainCamera.transform.position;
        Vector3 forward = mainCamera.transform.forward;

        if (forward.y < -0.001f)
        {
            float currentEnter = (targetWorldPos.y - camPos.y) / forward.y;
            float targetDist = mainCamera.orthographic
                ? Mathf.Max(currentEnter, minOrthoGroundDistance)
                : (currentEnter > 1f ? currentEnter : minOrthoGroundDistance);
            return targetWorldPos - forward * targetDist;
        }

        Vector3 worldToTarget = targetWorldPos - camPos;
        Vector3 planeOffset = mainCamera.transform.right * Vector3.Dot(worldToTarget, mainCamera.transform.right) +
                              mainCamera.transform.up * Vector3.Dot(worldToTarget, mainCamera.transform.up);
        return camPos + planeOffset;
    }

    private Vector3 ClampCameraPosition(Vector3 candidateCamPos)
    {
        Ray centerRay = new Ray(candidateCamPos, mainCamera.transform.forward);

        if (_hasBounds)
        {
            Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, _boundsGroundY, 0f));
            if (groundPlane.Raycast(centerRay, out float enter) && enter >= 0f)
            {
                Vector3 lookPoint = centerRay.GetPoint(enter);
                float minX = _worldBounds.min.x - _activeBoundsPadding;
                float maxX = _worldBounds.max.x + _activeBoundsPadding;
                float minZ = _worldBounds.min.z - _activeBoundsPadding;
                float maxZ = _worldBounds.max.z + _activeBoundsPadding;

                float clampedX = Mathf.Clamp(lookPoint.x, minX, maxX);
                float clampedZ = Mathf.Clamp(lookPoint.z, minZ, maxZ);
                Vector3 clampedLookPoint = new Vector3(clampedX, _boundsGroundY, clampedZ);
                return clampedLookPoint - mainCamera.transform.forward * enter;
            }

            return mainCamera.transform.position;
        }

        // 명시적 Bounds가 없는 경우 Input 허브에 등록된 팬 경계 검증기를 사용합니다.
        bool isWithinClampArea;
        if (PlayerInputController.HasInstance)
        {
            isWithinClampArea = PlayerInputController.instance.ValidateCameraPanRay(centerRay);
        }
        else
        {
            Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
            isWithinClampArea = groundPlane.Raycast(centerRay, out float enter) && enter >= 0f;
        }

        return isWithinClampArea ? candidateCamPos : mainCamera.transform.position;
    }
}
