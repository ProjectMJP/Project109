using System;
using UnityEngine;
using UnityEngine.SceneManagement;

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
    [SerializeField, Range(0.25f, 1f)] private float minUserZoomMultiplier = 0.6f;
    [SerializeField, Range(1.1f, 4f)] private float maxUserZoomMultiplier = 2.0f;
    [SerializeField, Min(0.05f)] private float wheelZoomStepRatio = 0.12f;

    [Header("Screen Shake & HitStop")]
    [SerializeField, Min(0.1f)] private float maxShakeIntensity = 0.6f;
    [SerializeField, Min(1f)] private float shakeFrequency = 38f;
    [SerializeField, Min(0.1f)] private float defaultTraumaDecayPerSecond = 2.8f;
    [SerializeField, Min(0.01f)] private float maxHitStopDuration = 0.14f;
    [SerializeField, Range(0.01f, 0.5f)] private float defaultHitStopTimeScale = 0.05f;

    // CameraDragGuardTests 등 테스트 리플렉션 호환을 위해 필드명 유지
    private Camera mainCamera;
    private Camera _boundCamera;
    private Camera[] _childCameras = Array.Empty<Camera>();

    private bool _hasCapturedBaseZoom;
    private float _baseZoomSize = 5f;
    private float _userZoomSize = 5f;
    private bool _hasZoomOverride;
    private float _transientZoomOverride = 5f;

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

    // 스크린 셰이크 상태 (단일 스칼라 trauma^2 감쇠 모델, 기본 카메라 위치에서 오프셋만 분리 적용하여 드리프트 방지)
    private float _trauma;
    private float _activeTraumaDecayPerSecond = 2.8f;
    private float _shakeTime;
    private float _shakeSeed;
    private Vector3 _appliedShakeOffset;

    // 히트스톱 / 슬로우모션 독립 채널 상태 (Time.realtimeSinceStartupAsDouble 데드라인 + 채널별 티어 불응기 + TimeScaleCoordinator 단일 소유 위임)
    private bool _isHitStopActive;
    private double _hitStopEndRealtime;
    private int _activeHitStopTier;

    private bool _isSlowMotionActive;
    private double _slowMotionEndRealtime;
    private int _activeSlowMotionTier;

    private bool _restoreTimeScaleOnUnpause;

    public CameraControlMode CurrentMode { get; private set; } = CameraControlMode.Free;
    public Transform FollowTarget => _followTarget;
    public bool HasBounds => _hasBounds;
    public Bounds CurrentBounds => _worldBounds;
    public float TimeScale => _timeScale;
    public bool IsManualPanning => _isPanPressing && _hasExceededPanThreshold;
    public bool IsZoomOverridden => _hasZoomOverride;
    public float BaseZoomSize => _baseZoomSize;
    public float UserZoomSize => _userZoomSize;
    public float MinUserZoomSize => GetUserZoomMin();
    public float MaxUserZoomSize => GetUserZoomMax();
    public float TargetZoomSize => _hasZoomOverride ? _transientZoomOverride : _userZoomSize;
    public float CurrentTrauma => _trauma;
    public float ShakeSeed => _shakeSeed;
    public bool IsShaking => _trauma > 0.0001f;
    public Vector3 CurrentShakeOffset => _appliedShakeOffset;
    public bool IsHitStopActive => _isHitStopActive;
    public int ActiveHitStopTier => _isHitStopActive ? _activeHitStopTier : 0;
    public float HitStopRemaining => _isHitStopActive
        ? Mathf.Max(0f, (float)(_hitStopEndRealtime - Time.realtimeSinceStartupAsDouble))
        : 0f;
    public bool IsSlowMotionActive => _isSlowMotionActive;
    public int ActiveSlowMotionTier => _isSlowMotionActive ? _activeSlowMotionTier : 0;
    public float SlowMotionRemaining => _isSlowMotionActive
        ? Mathf.Max(0f, (float)(_slowMotionEndRealtime - Time.realtimeSinceStartupAsDouble))
        : 0f;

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
        SubscribeAccessibilityEvents();
        SubscribeSceneEvents();
    }

    private void OnDisable()
    {
        CancelPanState();
        ClearShakeImmediate();
        CancelHitStopImmediate();
        ClearTransientZoomOverride(applyImmediate: true);
        UnsubscribeInputEvents();
        UnsubscribeAccessibilityEvents();
        UnsubscribeSceneEvents();
    }

    private void OnDestroy()
    {
        CancelPanState();
        ClearShakeImmediate();
        CancelHitStopImmediate();
        ClearTransientZoomOverride(applyImmediate: true);
        UnsubscribeInputEvents();
        UnsubscribeAccessibilityEvents();
        UnsubscribeSceneEvents();
        OnManualPanStarted = null;

        if (instance == this)
        {
            instance = null;
        }
    }

    private void SubscribeSceneEvents()
    {
        SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
        SceneManager.activeSceneChanged += HandleActiveSceneChanged;
    }

    private void UnsubscribeSceneEvents()
    {
        SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
    }

    private void HandleActiveSceneChanged(Scene previousScene, Scene newScene)
    {
        if (!newScene.IsValid() || previousScene == newScene)
        {
            return;
        }

        // GameScene 상주 카메라(동일 인스턴스)는 기존 _baseZoomSize를 유지한 채 유저/임시 줌만 리셋하고,
        // 카메라 참조가 유실/교체된 경우에만 새 씬 카메라 기준 기본 줌을 재캡처합니다.
        bool cameraLost = mainCamera == null;
        ResetZoomForSceneTransition(recaptureBaseZoom: cameraLost, immediate: true);
    }

    private void SubscribeAccessibilityEvents()
    {
        GameFeelAccessibilitySettings.OnShakeStrengthChanged -= HandleShakeStrengthChanged;
        GameFeelAccessibilitySettings.OnShakeStrengthChanged += HandleShakeStrengthChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged -= HandleReduceCameraMotionChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged += HandleReduceCameraMotionChanged;
    }

    private void UnsubscribeAccessibilityEvents()
    {
        GameFeelAccessibilitySettings.OnShakeStrengthChanged -= HandleShakeStrengthChanged;
        GameFeelAccessibilitySettings.OnReduceCameraMotionChanged -= HandleReduceCameraMotionChanged;
    }

    private void HandleShakeStrengthChanged(float strength)
    {
        if (strength <= 0.0001f)
        {
            ClearShakeImmediate();
        }
    }

    private void HandleReduceCameraMotionChanged(bool reduceCameraMotion)
    {
        if (reduceCameraMotion)
        {
            if (CurrentMode == CameraControlMode.Focusing && EnsureCameraBound())
            {
                RemoveAppliedShakeOffset();
                mainCamera.transform.position = _focusTargetPos;
                CurrentMode = CameraControlMode.Free;
            }
            ResetZoom(immediate: true);
            StopFollow();
        }
    }

    private void LateUpdate()
    {
        float unscaledDt = Time.unscaledDeltaTime;
        EvaluateHitStopRealtime(Time.realtimeSinceStartupAsDouble);
        // 일시정지 중에는 셰이크도 정지하고, 히트스톱 중에는 미세 진동이 살아있도록 unscaledDt 사용
        float shakeDt = TimeScaleCoordinator.IsEffectivelyPaused ? 0f : unscaledDt;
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

            PlayerInputController.instance.OnCameraZoomScrollEvent -= HandleCameraZoomScroll;
            PlayerInputController.instance.OnCameraZoomScrollEvent += HandleCameraZoomScroll;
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
            PlayerInputController.instance.OnCameraZoomScrollEvent -= HandleCameraZoomScroll;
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
            bool shouldCaptureBaseZoom = _boundCamera != null || !_hasCapturedBaseZoom;
            _boundCamera = mainCamera;
            _childCameras = mainCamera.GetComponentsInChildren<Camera>(true);

            if (shouldCaptureBaseZoom)
            {
                _baseZoomSize = mainCamera.orthographic ? mainCamera.orthographicSize : mainCamera.fieldOfView;
                _userZoomSize = _baseZoomSize;
                _transientZoomOverride = _baseZoomSize;
                _hasZoomOverride = false;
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

    private void HandleCameraZoomScroll(float scrollNotches)
    {
        AdjustUserZoom(scrollNotches);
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

        // 셰이크 오프셋을 제거한 순수 카메라 위치 기준으로 목표 좌표 계산 및 클램핑을 수행합니다.
        Vector3 savedOffset = RemoveAppliedShakeOffset();
        Vector3 targetCamPos = ClampCameraPosition(CalculateCameraPositionForGroundTarget(worldPos));
        float effectiveDuration = duration > 0f ? duration : defaultFocusDuration;
        bool effectiveImmediate = immediate || GameFeelAccessibilitySettings.ReduceCameraMotion;

        if (effectiveImmediate || effectiveDuration <= 0f)
        {
            mainCamera.transform.position = targetCamPos;
            ReapplyShakeOffset(savedOffset);
            CurrentMode = CameraControlMode.Free;
            return;
        }

        _focusStartPos = mainCamera.transform.position;
        ReapplyShakeOffset(savedOffset);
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

        // 카메라 모션 감소 접근성 옵션 활성 시 연속 자동 추적을 억제합니다.
        if (GameFeelAccessibilitySettings.ReduceCameraMotion)
        {
            if (snapImmediately && EnsureCameraBound())
            {
                Vector3 savedOffset = RemoveAppliedShakeOffset();
                mainCamera.transform.position = ClampCameraPosition(CalculateCameraPositionForGroundTarget(target.position));
                ReapplyShakeOffset(savedOffset);
            }
            StopFollow();
            return;
        }

        _followTarget = target;
        CurrentMode = CameraControlMode.Following;

        if (snapImmediately && EnsureCameraBound())
        {
            Vector3 savedOffset = RemoveAppliedShakeOffset();
            mainCamera.transform.position = ClampCameraPosition(CalculateCameraPositionForGroundTarget(target.position));
            ReapplyShakeOffset(savedOffset);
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
    /// 유저 마우스 휠 입력(노치 단위, 양수=줌인/음수=줌아웃)으로 유저 줌 채널(_userZoomSize)을 조정합니다.
    /// ReduceCameraMotion 활성 시에도 수동 휠 줌은 허용되며 스무스 보간 대신 즉시 적용됩니다.
    /// 포커스·팔로우·우클릭 팬 이동 상태(CurrentMode)는 유지됩니다.
    /// </summary>
    public void AdjustUserZoom(float scrollNotches, bool immediate = false)
    {
        if (Mathf.Abs(scrollNotches) <= 0.0001f || !EnsureCameraBound())
        {
            return;
        }

        // 임시 자동 줌 오버라이드 중 유저가 직접 휠을 돌리면 오버라이드를 해제하고 현재 화면 줌 기준으로 이어서 조정합니다.
        float currentTarget = _hasZoomOverride ? _transientZoomOverride : _userZoomSize;
        float step = _baseZoomSize * Mathf.Max(0.05f, wheelZoomStepRatio);
        float nextUserZoom = ClampUserZoomSize(currentTarget - scrollNotches * step);

        _hasZoomOverride = false;
        _userZoomSize = nextUserZoom;
        _transientZoomOverride = nextUserZoom;

        if (immediate || GameFeelAccessibilitySettings.ReduceCameraMotion)
        {
            ApplyZoomToCameras(_userZoomSize);
        }
    }

    /// <summary>
    /// 타깃팅 시야 확보 등을 위해 임시 줌 오버라이드 채널(_transientZoomOverride)로 보간합니다.
    /// 유저 휠 줌 채널(_userZoomSize)은 보존되며 ResetZoom() 호출 시 _userZoomSize로 복귀합니다.
    /// </summary>
    public void SetZoomOverride(float targetSize, bool immediate = false)
    {
        if (!EnsureCameraBound())
        {
            return;
        }

        // 카메라 모션 감소 접근성 옵션 활성 시 자동 줌 오버라이드/줌 펀치만 억제하고 유저 줌은 유지합니다.
        if (GameFeelAccessibilitySettings.ReduceCameraMotion)
        {
            _hasZoomOverride = false;
            _transientZoomOverride = _userZoomSize;
            ApplyZoomToCameras(_userZoomSize);
            return;
        }

        float upperBound = Mathf.Max(maxZoomSize, _baseZoomSize * 2f);
        if (!mainCamera.orthographic)
        {
            upperBound = Mathf.Min(upperBound, 110f);
        }
        float clamped = Mathf.Clamp(targetSize, minZoomSize, upperBound);
        _hasZoomOverride = true;
        _transientZoomOverride = clamped;

        if (immediate)
        {
            ApplyZoomToCameras(_transientZoomOverride);
        }
    }

    /// <summary>
    /// 기본 줌 크기에 배율을 적용한 임시 줌 오버라이드를 설정합니다.
    /// 줌아웃 배율(&gt; 1x) 요청 시 유저가 이미 더 멀리 줌아웃한 상태라면 강제로 줌인시키지 않습니다.
    /// </summary>
    public void SetZoomMultiplier(float multiplier, bool immediate = false)
    {
        if (!EnsureCameraBound())
        {
            return;
        }

        float safeMultiplier = Mathf.Max(0.1f, multiplier);
        float desiredSize = _baseZoomSize * safeMultiplier;
        if (safeMultiplier > 1f)
        {
            desiredSize = Mathf.Max(_userZoomSize, desiredSize);
        }

        SetZoomOverride(desiredSize, immediate);
    }

    /// <summary>
    /// 임시 줌 오버라이드를 해제하고 유저 줌 크기(_userZoomSize)로 복귀합니다.
    /// </summary>
    public void ResetZoom(bool immediate = false)
    {
        _hasZoomOverride = false;
        _transientZoomOverride = _userZoomSize;
        if (immediate && EnsureCameraBound())
        {
            ApplyZoomToCameras(_userZoomSize);
        }
    }

    /// <summary>
    /// 씬 전환 시 유저 줌(_userZoomSize)과 임시 오버라이드(_transientZoomOverride)를 모두 기본 줌(_baseZoomSize)으로 리셋합니다.
    /// recaptureBaseZoom이 true이면 현재 바인딩된 카메라 크기를 기본 줌으로 재캡처합니다.
    /// </summary>
    public void ResetZoomForSceneTransition(bool recaptureBaseZoom = false, bool immediate = true)
    {
        if (recaptureBaseZoom)
        {
            _hasCapturedBaseZoom = false;
            _boundCamera = null;
        }

        if (EnsureCameraBound())
        {
            _userZoomSize = _baseZoomSize;
            _hasZoomOverride = false;
            _transientZoomOverride = _baseZoomSize;
            if (immediate)
            {
                ApplyZoomToCameras(_baseZoomSize);
            }
            return;
        }

        _userZoomSize = _baseZoomSize;
        _hasZoomOverride = false;
        _transientZoomOverride = _baseZoomSize;
    }

    private void ClearTransientZoomOverride(bool applyImmediate)
    {
        _hasZoomOverride = false;
        _transientZoomOverride = _userZoomSize;
        if (applyImmediate && mainCamera != null)
        {
            ApplyZoomToCameras(_userZoomSize);
        }
    }

    private float GetUserZoomMin()
    {
        float minByBase = _baseZoomSize * Mathf.Clamp(minUserZoomMultiplier, 0.2f, 1f);
        return Mathf.Max(minZoomSize, minByBase);
    }

    private float GetUserZoomMax()
    {
        float minBound = GetUserZoomMin();
        float maxByBase = _baseZoomSize * Mathf.Max(1f, maxUserZoomMultiplier);
        float upperCap = Mathf.Max(maxZoomSize, _baseZoomSize * 2f);
        if (mainCamera != null && !mainCamera.orthographic)
        {
            upperCap = Mathf.Min(upperCap, 110f);
        }
        return Mathf.Max(minBound, Mathf.Min(upperCap, maxByBase));
    }

    private float ClampUserZoomSize(float targetSize)
    {
        return Mathf.Clamp(targetSize, GetUserZoomMin(), GetUserZoomMax());
    }

    /// <summary>
    /// 전투 배속(1x / 1.5x / 2x)에 연동하여 자동 포커스·추적·줌 보간 배율을 설정합니다.
    /// </summary>
    public void SetTimeScale(float scale)
    {
        _timeScale = Mathf.Max(0.1f, scale);
    }

    /// <summary>
    /// 단일 스칼라 트라우마([0, 1])를 누적합니다. 실제 진폭은 trauma^2 곡선으로 감쇠됩니다.
    /// </summary>
    public void AddTrauma(float amount)
    {
        if (amount <= 0f || GameFeelAccessibilitySettings.ShakeStrength <= 0.0001f || !EnsureCameraBound())
        {
            return;
        }

        bool wasShaking = IsShaking;
        _trauma = Mathf.Clamp01(_trauma + amount);
        if (!wasShaking)
        {
            _activeTraumaDecayPerSecond = defaultTraumaDecayPerSecond;
            _shakeTime = 0f;
            _shakeSeed = Mathf.Repeat(_shakeSeed + 17.31f, 1000f);
        }
    }

    /// <summary>
    /// 카메라 스크린 셰이크를 추가합니다 (내부적으로 단일 스칼라 trauma^2 모델로 변환).
    /// 셰이크는 unscaledDeltaTime 기준으로 감쇠되며 _shakeSeed 래핑으로 장시간 세션 정밀도를 보존합니다.
    /// </summary>
    public void AddShake(float intensity, float duration)
    {
        if (intensity <= 0f || duration <= 0f || GameFeelAccessibilitySettings.ShakeStrength <= 0.0001f || !EnsureCameraBound())
        {
            return;
        }

        bool wasShaking = IsShaking;
        float maxAmp = Mathf.Max(0.1f, maxShakeIntensity);
        float traumaDelta = Mathf.Sqrt(Mathf.Clamp01(intensity / maxAmp));
        _trauma = Mathf.Clamp01(_trauma + traumaDelta);

        float safeDuration = Mathf.Max(0.03f, duration);
        float requestedDecay = _trauma / safeDuration;
        if (!wasShaking)
        {
            _activeTraumaDecayPerSecond = Mathf.Max(defaultTraumaDecayPerSecond, requestedDecay);
            _shakeTime = 0f;
            _shakeSeed = Mathf.Repeat(_shakeSeed + 17.31f, 1000f);
        }
        else
        {
            _activeTraumaDecayPerSecond = Mathf.Max(defaultTraumaDecayPerSecond, Mathf.Min(_activeTraumaDecayPerSecond, requestedDecay));
        }
    }

    /// <summary>
    /// 진행 중인 스크린 셰이크를 즉시 해제하고 카메라 위치를 기준 위치로 원복합니다.
    /// </summary>
    public void ClearShakeImmediate()
    {
        RemoveAppliedShakeOffset();
        _trauma = 0f;
        _activeTraumaDecayPerSecond = defaultTraumaDecayPerSecond;
        _shakeTime = 0f;
    }

    /// <summary>
    /// 강타·배후(1.5x)·충돌·처치 시 짧은 히트스톱을 발동합니다.
    /// Time.realtimeSinceStartupAsDouble 데드라인 기반이며 활성 중 동일·하위 티어 재발동을 무시합니다.
    /// </summary>
    public void TriggerHitStop(float unscaledDuration, float slowTimeScale = -1f, int tier = 1)
    {
        if (unscaledDuration <= 0f || TimeScaleCoordinator.IsEffectivelyPaused)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        int normalizedTier = Mathf.Max(1, tier);

        if (_isHitStopActive && now < _hitStopEndRealtime && normalizedTier <= _activeHitStopTier)
        {
            return;
        }

        float clampedDuration = Mathf.Min(unscaledDuration, maxHitStopDuration);
        float targetScale = slowTimeScale > 0f
            ? Mathf.Clamp(slowTimeScale, 0.01f, 0.5f)
            : defaultHitStopTimeScale;

        _isHitStopActive = true;
        _activeHitStopTier = normalizedTier;
        _hitStopEndRealtime = Math.Max(_hitStopEndRealtime, now + clampedDuration);
        _restoreTimeScaleOnUnpause = false;
        TimeScaleCoordinator.SetHitStop(targetScale);
    }

    /// <summary>
    /// 플레이어 사망 등 강조 연출용 짧은 슬로우모션(unscaledDuration 기준)을 발동합니다.
    /// HitStop과 독립된 데드라인·티어 채널을 사용하여 치명타 HitStop 직후에도 차단되지 않고 자연스럽게 이어집니다.
    /// </summary>
    public void TriggerSlowMotion(float unscaledDuration, float slowTimeScale = 0.2f, int tier = 3)
    {
        if (unscaledDuration <= 0f || TimeScaleCoordinator.IsEffectivelyPaused)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        int normalizedTier = Mathf.Max(1, tier);

        if (_isSlowMotionActive && now < _slowMotionEndRealtime && normalizedTier <= _activeSlowMotionTier)
        {
            return;
        }

        float clampedDuration = Mathf.Min(unscaledDuration, 0.5f);
        float targetScale = Mathf.Clamp(slowTimeScale, 0.05f, 0.75f);

        _isSlowMotionActive = true;
        _activeSlowMotionTier = normalizedTier;
        _slowMotionEndRealtime = Math.Max(_slowMotionEndRealtime, now + clampedDuration);
        _restoreTimeScaleOnUnpause = false;
        TimeScaleCoordinator.SetSlowMotion(targetScale);
    }

    /// <summary>
    /// 진행 중인 히트스톱/슬로우모션을 즉시 중단하고 TimeScaleCoordinator 채널을 해제합니다.
    /// </summary>
    public void CancelHitStopImmediate()
    {
        bool wasActive = _isHitStopActive || _isSlowMotionActive;
        _isHitStopActive = false;
        _hitStopEndRealtime = 0d;
        _activeHitStopTier = 0;
        _isSlowMotionActive = false;
        _slowMotionEndRealtime = 0d;
        _activeSlowMotionTier = 0;

        if (!wasActive)
        {
            _restoreTimeScaleOnUnpause = false;
            return;
        }

        if (TimeScaleCoordinator.IsPaused)
        {
            TimeScaleCoordinator.ClearHitStop();
            TimeScaleCoordinator.ClearSlowMotion();
            _restoreTimeScaleOnUnpause = false;
        }
        else if (Time.timeScale <= 0f)
        {
            TimeScaleCoordinator.YieldEffectsToExternalPause();
            _restoreTimeScaleOnUnpause = true;
        }
        else
        {
            TimeScaleCoordinator.ClearHitStop();
            TimeScaleCoordinator.ClearSlowMotion();
            _restoreTimeScaleOnUnpause = false;
        }
    }

    /// <summary>
    /// 히트스톱·슬로우모션 데드라인을 unscaledDeltaTime만큼 결정론적으로 전진시킵니다. (EditMode 테스트 및 수동 스텝용)
    /// 런타임 LateUpdate에서는 이중 차감을 막기 위해 EvaluateHitStopRealtime만 직접 호출합니다.
    /// </summary>
    public void StepHitStop(float unscaledDeltaTime)
    {
        float dt = Mathf.Max(0f, unscaledDeltaTime);
        if (_isHitStopActive)
        {
            _hitStopEndRealtime -= dt;
        }
        if (_isSlowMotionActive)
        {
            _slowMotionEndRealtime -= dt;
        }

        EvaluateHitStopRealtime(Time.realtimeSinceStartupAsDouble);
    }

    private void EvaluateHitStopRealtime(double now)
    {
        if (_restoreTimeScaleOnUnpause)
        {
            if (Time.timeScale > 0f && !TimeScaleCoordinator.IsPaused)
            {
                _restoreTimeScaleOnUnpause = false;
                TimeScaleCoordinator.ResetAll();
            }
            return;
        }

        if (!_isHitStopActive && !_isSlowMotionActive)
        {
            return;
        }

        // 히트스톱/슬로우모션 도중 일시정지가 개입되면 감속 채널을 즉시 양보합니다.
        if (TimeScaleCoordinator.IsPaused)
        {
            _isHitStopActive = false;
            _hitStopEndRealtime = 0d;
            _activeHitStopTier = 0;
            _isSlowMotionActive = false;
            _slowMotionEndRealtime = 0d;
            _activeSlowMotionTier = 0;
            TimeScaleCoordinator.ClearHitStop();
            TimeScaleCoordinator.ClearSlowMotion();
            return;
        }

        if (Time.timeScale <= 0f)
        {
            _isHitStopActive = false;
            _hitStopEndRealtime = 0d;
            _activeHitStopTier = 0;
            _isSlowMotionActive = false;
            _slowMotionEndRealtime = 0d;
            _activeSlowMotionTier = 0;
            _restoreTimeScaleOnUnpause = true;
            TimeScaleCoordinator.YieldEffectsToExternalPause();
            return;
        }

        if (_isHitStopActive && now >= _hitStopEndRealtime)
        {
            _isHitStopActive = false;
            _hitStopEndRealtime = 0d;
            _activeHitStopTier = 0;
            TimeScaleCoordinator.ClearHitStop();
        }

        if (_isSlowMotionActive && now >= _slowMotionEndRealtime)
        {
            _isSlowMotionActive = false;
            _slowMotionEndRealtime = 0d;
            _activeSlowMotionTier = 0;
            TimeScaleCoordinator.ClearSlowMotion();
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
        if (_trauma <= 0.0001f)
        {
            _trauma = 0f;
            _shakeTime = 0f;
            _appliedShakeOffset = Vector3.zero;
            return;
        }

        _shakeTime += Mathf.Max(0f, deltaTime);
        float decay = _activeTraumaDecayPerSecond > 0f ? _activeTraumaDecayPerSecond : defaultTraumaDecayPerSecond;
        _trauma = Mathf.Max(0f, _trauma - decay * Mathf.Max(0f, deltaTime));

        if (_trauma <= 0.0001f)
        {
            _trauma = 0f;
            _shakeTime = 0f;
            _appliedShakeOffset = Vector3.zero;
            return;
        }

        float shakeStrength = GameFeelAccessibilitySettings.ShakeStrength;
        if (shakeStrength <= 0.0001f)
        {
            _trauma = 0f;
            _shakeTime = 0f;
            _appliedShakeOffset = Vector3.zero;
            return;
        }

        float magnitude = _trauma * _trauma * maxShakeIntensity * shakeStrength;
        float phase = (_shakeTime * shakeFrequency) + _shakeSeed;

        float offsetX = (Mathf.PerlinNoise(phase, 0.37f) * 2f - 1f) * magnitude;
        float offsetY = (Mathf.PerlinNoise(0.73f, phase) * 2f - 1f) * magnitude;

        _appliedShakeOffset = mainCamera.transform.right * offsetX + mainCamera.transform.up * offsetY;
        mainCamera.transform.position += _appliedShakeOffset;
    }

    private Vector3 RemoveAppliedShakeOffset()
    {
        Vector3 savedOffset = _appliedShakeOffset;
        if (savedOffset != Vector3.zero && mainCamera != null)
        {
            mainCamera.transform.position -= savedOffset;
            _appliedShakeOffset = Vector3.zero;
        }
        return savedOffset;
    }

    private void ReapplyShakeOffset(Vector3 savedOffset)
    {
        if (savedOffset != Vector3.zero && mainCamera != null)
        {
            _appliedShakeOffset = savedOffset;
            mainCamera.transform.position += savedOffset;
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

        // 셰이크 오프셋을 먼저 제거한 순수 카메라 위치 기준으로 팬 원점을 기록하여 드리프트를 방지합니다.
        Vector3 savedOffset = RemoveAppliedShakeOffset();
        _hasDragOriginGround = TryScreenToGroundPoint(screenPos, out _dragOriginGroundPoint);
        _dragOriginWorld = mainCamera.ScreenToWorldPoint(screenPos);
        ReapplyShakeOffset(savedOffset);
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

        // 레이캐스트·델타 계산·기준점 갱신 전 구간에서 셰이크 오프셋을 제거하여 팬 드리프트를 원천 차단합니다.
        Vector3 savedOffset = RemoveAppliedShakeOffset();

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

        mainCamera.transform.position = ClampCameraPosition(mainCamera.transform.position + dragDelta);

        // 이동 후 동일 지점 기준으로 다음 프레임 팬 기준점을 갱신합니다.
        _hasDragOriginGround = TryScreenToGroundPoint(screenPos, out _dragOriginGroundPoint);
        _dragOriginWorld = mainCamera.ScreenToWorldPoint(screenPos);

        ReapplyShakeOffset(savedOffset);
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
