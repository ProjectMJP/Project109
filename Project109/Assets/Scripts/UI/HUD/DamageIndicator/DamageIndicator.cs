using System;
using LitMotion;
using TMPro;
using UnityEngine;

public class DamageIndicator : MonoBehaviour
{
    public enum IndicatorPhase
    {
        Idle = 0,
        Hold = 1,
        RisingOpaque = 2,
        RisingFadeOut = 3
    }

    [SerializeField] private TextMeshPro _textMesh;

    [Header("연출 파라미터 (Hold → Rise)")]
    [Tooltip("생성 직후 제자리에서 완전 불투명으로 머무는 시간(초)")]
    [SerializeField] private float _holdDuration = 0.3f;

    [Tooltip("체류 종료 후 위로 상승하며 퇴장하는 시간(초)")]
    [SerializeField] private float _riseDuration = 0.55f;

    [Tooltip("상승 구간 동안 위로 이동하는 거리(월드 유닛)")]
    [SerializeField] private float _riseDistance = 1.15f;

    [Tooltip("상승 구간(0~1) 중 페이드아웃이 시작되는 시점 비율 (후반부 전용)")]
    [Range(0.1f, 0.95f)]
    [SerializeField] private float _fadeStartRatio = 0.55f;

    [Tooltip("생성 직후 숫자 강조를 위한 초기 펀치 스케일 배수")]
    [SerializeField] private float _punchScaleMultiplier = 1.25f;

    [Tooltip("초기 펀치 스케일이 기본 스케일로 복원되는 시간(초)")]
    [SerializeField] private float _punchDuration = 0.12f;

    private Vector3 _startPosition;
    private Vector3 _baseScale = Vector3.one;
    private Color _originalColor = Color.white;
    private FontStyles _defaultFontStyle = FontStyles.Normal;
    private bool _hasCapturedDefaultFontStyle;
    private float _activePunchScaleMultiplier = 1.25f;
    private bool _isEmphasized;
    private Action<DamageIndicator> _onComplete;

    private MotionHandle _motionHandle;
    private Action<float> _onMotionUpdate;
    private Action _onMotionComplete;

    private bool _isPlaying;
    private float _elapsed;
    private float _currentAlpha = 1f;
    private IndicatorPhase _currentPhase = IndicatorPhase.Idle;

    public bool IsPlaying => _isPlaying;
    public IndicatorPhase CurrentPhase => _currentPhase;
    public float CurrentAlpha => _currentAlpha;
    public float ElapsedTime => _elapsed;
    public bool IsEmphasized => _isEmphasized;
    public float ActivePunchScaleMultiplier => _activePunchScaleMultiplier;
    public float HoldDuration => Mathf.Max(0f, _holdDuration);
    public float RiseDuration => Mathf.Max(0.01f, _riseDuration);
    public float TotalDuration => HoldDuration + RiseDuration;
    public float RiseDistance => _riseDistance;
    public float FadeStartRatio => Mathf.Clamp(_fadeStartRatio, 0.1f, 0.95f);

    private void Awake()
    {
        EnsureDelegates();
    }

    private void OnDisable()
    {
        CancelMotion(clearCallback: true);
    }

    private void OnDestroy()
    {
        CancelMotion(clearCallback: true);
    }

    public void Setup(
        string text,
        Color color,
        float scaleMultiplier,
        Vector3 startPos,
        Action<DamageIndicator> onComplete,
        bool emphasized = false,
        float punchScaleOverride = 0f)
    {
        EnsureDelegates();
        CancelMotion(clearCallback: false);

        _startPosition = startPos;
        _baseScale = Vector3.one * scaleMultiplier;
        _originalColor = new Color(color.r, color.g, color.b, 1f);
        _onComplete = onComplete;
        _isEmphasized = emphasized;

        transform.position = _startPosition;

        float defaultPunch = Mathf.Max(1f, _punchScaleMultiplier);
        if (punchScaleOverride > 1f)
        {
            _activePunchScaleMultiplier = punchScaleOverride;
        }
        else if (emphasized)
        {
            _activePunchScaleMultiplier = Mathf.Max(defaultPunch, 1.42f);
        }
        else
        {
            _activePunchScaleMultiplier = defaultPunch;
        }

        transform.localScale = _punchDuration > 0.0001f ? _baseScale * _activePunchScaleMultiplier : _baseScale;

        if (_textMesh != null)
        {
            if (!_hasCapturedDefaultFontStyle)
            {
                _defaultFontStyle = _textMesh.fontStyle;
                _hasCapturedDefaultFontStyle = true;
            }
            _textMesh.fontStyle = emphasized ? (_defaultFontStyle | FontStyles.Bold) : _defaultFontStyle;
            _textMesh.text = text;
            _textMesh.color = _originalColor;
            _textMesh.alpha = 1f;
        }

        // 카메라 방향을 바라보도록 정방향 빌보드 정렬
        if (Camera.main != null)
        {
            transform.forward = Camera.main.transform.forward;
        }

        _elapsed = 0f;
        _currentAlpha = 1f;
        _isPlaying = true;
        _currentPhase = HoldDuration > 0f ? IndicatorPhase.Hold : IndicatorPhase.RisingOpaque;

        EvaluateAt(0f);

        float totalDuration = TotalDuration;
        if (Application.isPlaying)
        {
            _motionHandle = LMotion.Create(0f, totalDuration, totalDuration)
                .WithOnComplete(_onMotionComplete)
                .Bind(_onMotionUpdate);
        }
    }

    /// <summary>
    /// EditMode 단위 테스트에서 프레임 경과를 결정론적으로 진행하기 위한 헬퍼입니다.
    /// </summary>
    public void AdvanceMotionForTest(float deltaTime)
    {
        if (!_isPlaying || deltaTime <= 0f)
        {
            return;
        }

        _elapsed += deltaTime;
        float totalDuration = TotalDuration;
        if (_elapsed >= totalDuration)
        {
            EvaluateAt(totalDuration);
            CompleteMotion();
            return;
        }

        EvaluateAt(_elapsed);
    }

    private void EnsureDelegates()
    {
        if (_onMotionUpdate == null)
        {
            _onMotionUpdate = EvaluateAt;
        }

        if (_onMotionComplete == null)
        {
            _onMotionComplete = CompleteMotion;
        }
    }

    private void EvaluateAt(float elapsed)
    {
        if (!_isPlaying)
        {
            return;
        }

        _elapsed = Mathf.Max(0f, elapsed);

        float holdDuration = HoldDuration;
        float riseDuration = RiseDuration;
        float punchDuration = Mathf.Max(0f, _punchDuration);
        float punchMultiplier = Mathf.Max(1f, _activePunchScaleMultiplier);

        // 1. 초기 펀치 스케일 복원 (체류 초반부 내 부드럽게 기본 크기로 수렴)
        if (punchDuration > 0.0001f && _elapsed < punchDuration)
        {
            float punchT = Mathf.Clamp01(_elapsed / punchDuration);
            float easedPunchT = 1f - (1f - punchT) * (1f - punchT);
            transform.localScale = Vector3.Lerp(_baseScale * punchMultiplier, _baseScale, easedPunchT);
        }
        else
        {
            transform.localScale = _baseScale;
        }

        // 2. 제자리 체류 구간 (Hold): 위치 고정 + 완전 불투명(Alpha = 1.0)
        if (_elapsed < holdDuration)
        {
            _currentPhase = IndicatorPhase.Hold;
            transform.position = _startPosition;
            ApplyAlpha(1f);
            return;
        }

        // 3. 상승 구간 (Rise): 부드러운 Ease-Out 상승 + 후반부 페이드아웃
        float riseElapsed = _elapsed - holdDuration;
        float riseT = Mathf.Clamp01(riseElapsed / riseDuration);
        float easedRiseT = 1f - (1f - riseT) * (1f - riseT);
        transform.position = _startPosition + Vector3.up * (_riseDistance * easedRiseT);

        float fadeStartRatio = FadeStartRatio;
        if (riseT < fadeStartRatio)
        {
            _currentPhase = IndicatorPhase.RisingOpaque;
            ApplyAlpha(1f);
        }
        else
        {
            _currentPhase = IndicatorPhase.RisingFadeOut;
            float fadeT = Mathf.Clamp01((riseT - fadeStartRatio) / (1f - fadeStartRatio));
            ApplyAlpha(Mathf.Lerp(1f, 0f, fadeT));
        }
    }

    private void ApplyAlpha(float alpha)
    {
        _currentAlpha = Mathf.Clamp01(alpha);
        if (_textMesh != null)
        {
            Color color = _originalColor;
            color.a = _currentAlpha;
            _textMesh.color = color;
        }
    }

    private void CompleteMotion()
    {
        if (!_isPlaying)
        {
            return;
        }

        _isPlaying = false;
        _currentPhase = IndicatorPhase.Idle;
        _motionHandle = default;

        Action<DamageIndicator> callback = _onComplete;
        _onComplete = null;
        callback?.Invoke(this);
    }

    /// <summary>
    /// 풀 반납 전 진행 중인 트윈과 콜백을 중단하고 시각 상태(스케일·알파·강조 스타일·텍스트)를 기본값으로 복원합니다.
    /// </summary>
    public void ResetForPool()
    {
        CancelMotion(clearCallback: true);
        _elapsed = 0f;
        _currentAlpha = 1f;
        _isEmphasized = false;
        _baseScale = Vector3.one;
        _activePunchScaleMultiplier = Mathf.Max(1f, _punchScaleMultiplier);
        transform.localScale = Vector3.one;

        if (_textMesh != null)
        {
            if (_hasCapturedDefaultFontStyle)
            {
                _textMesh.fontStyle = _defaultFontStyle;
            }
            _textMesh.text = string.Empty;
            Color c = _originalColor;
            c.a = 1f;
            _textMesh.color = c;
            _textMesh.alpha = 1f;
        }
    }

    private void CancelMotion(bool clearCallback)
    {
        if (_motionHandle.IsActive())
        {
            _motionHandle.Cancel();
        }
        _motionHandle = default;

        _isPlaying = false;
        _currentPhase = IndicatorPhase.Idle;

        if (clearCallback)
        {
            _onComplete = null;
        }
    }
}
