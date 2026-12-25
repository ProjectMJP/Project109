using System;
using EventStructs;
using LitMotion;
using UnityEngine;

/// <summary>
/// 전투 중 유닛 피격 시 ① MaterialPropertyBlock 기반 피격 플래시(붉은 점멸 / 실드 청백 섬광)와
/// ② 자식 비주얼 모델의 프로시저럴 휘청거림(방향성 리코일·틸트 / 무방향 진동) 연출을 수행합니다.
/// Material 인스턴스 복제 없이 무할당으로 동작하며, 루트 Transform을 건드리지 않아 이동/넉백/시선과 충돌하지 않습니다.
/// </summary>
[RequireComponent(typeof(Character))]
public class CharacterHitFeedback : MonoBehaviour
{
    public enum HitFlashType
    {
        None = 0,
        HealthDamage = 1,
        ShieldAbsorb = 2
    }

    public enum HitFlashPhase
    {
        None = 0,
        BrightFlash = 1,
        DarkBlink = 2,
        Recover = 3
    }

    public enum StaggerMode
    {
        None = 0,
        DirectionalRecoil = 1,
        UndirectedShake = 2
    }

    private static readonly int BaseColorShaderId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorShaderId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorShaderId = Shader.PropertyToID("_EmissionColor");

    // HP 피해 붉은 피격 플래시 팔레트 (단일 피크 섬광 → 어두운 적색 안착 → 원복, 다중 재점멸 금지)
    private static readonly Color HealthBrightTint = new Color(1.00f, 0.45f, 0.40f, 1f);
    private static readonly Color HealthBrightEmission = new Color(0.65f, 0.16f, 0.12f, 1f);
    private static readonly Color HealthDarkTint = new Color(0.55f, 0.14f, 0.14f, 1f);
    private static readonly Color HealthDarkEmission = new Color(0.08f, 0.01f, 0.01f, 1f);
    private static readonly Color HealthReducedTint = new Color(0.84f, 0.46f, 0.44f, 1f);

    // 실드 완전 흡수 청백색 플래시 팔레트
    private static readonly Color ShieldBrightTint = new Color(0.72f, 0.92f, 1.00f, 1f);
    private static readonly Color ShieldBrightEmission = new Color(0.24f, 0.48f, 0.72f, 1f);
    private static readonly Color ShieldReducedTint = new Color(0.70f, 0.84f, 0.94f, 1f);

    private static readonly Color NeutralTint = Color.white;
    private static readonly Color NeutralEmission = Color.black;

    [Header("Visual Target")]
    [Tooltip("비워두면 첫 번째 자식 Transform(모델 루트)을 자동 탐지합니다.")]
    [SerializeField] private Transform visualTarget;

    [Header("Flash Timing")]
    [SerializeField] private float healthFlashDuration = 0.26f;
    [SerializeField] private float shieldFlashDuration = 0.18f;

    [Header("Stagger Parameters")]
    [SerializeField] private float staggerDuration = 0.28f;
    [SerializeField] private float healthRecoilDistance = 0.22f;
    [SerializeField] private float shieldRecoilDistance = 0.10f;
    [SerializeField] private float healthTiltAngle = 14f;
    [SerializeField] private float shieldTiltAngle = 6f;
    [SerializeField] private float shakeAmplitude = 0.10f;
    [SerializeField] private float shakeTiltAngle = 5f;

    private Character _character;
    private Renderer[] _cachedRenderers;
    private GameObject _excludedRendererRoot;
    private MaterialPropertyBlock _propertyBlock;

    private Transform _boundVisualTarget;
    private Vector3 _restLocalPosition;
    private Quaternion _restLocalRotation = Quaternion.identity;
    private bool _hasCapturedRestPose;

    private MotionHandle _flashMotionHandle;
    private MotionHandle _staggerMotionHandle;

    private Action<float> _onFlashUpdate;
    private Action _onFlashComplete;
    private Action<float> _onStaggerUpdate;
    private Action _onStaggerComplete;

    private bool _isFlashActive;
    private bool _hasAppliedFlashBlock;
    private bool _useReducedFlash;
    private float _lastBrightFlashTime = float.NegativeInfinity;
    private float _editModeClock;
    private HitFlashType _activeFlashType = HitFlashType.None;
    private HitFlashPhase _currentFlashPhase = HitFlashPhase.None;
    private float _flashDurationCurrent;
    private float _flashElapsedForTest;
    private Color _lastAppliedTint;
    private Color _lastAppliedEmission;

    /// <summary>EditMode 단위 테스트에서 플래시 스로틀(0.34s) 시간을 결정론적으로 제어하기 위한 시계 공급자입니다.</summary>
    public Func<float> ClockProviderForTest { get; set; }

    private bool _isStaggerActive;
    private StaggerMode _activeStaggerMode = StaggerMode.None;
    private float _staggerDurationCurrent;
    private float _staggerElapsedForTest;
    private Vector3 _staggerLocalDir = Vector3.back;
    private Vector3 _staggerTiltAxis = Vector3.right;
    private float _activeRecoilDistance;
    private float _activeTiltAngle;
    private float _activeShakeAmplitude;
    private float _activeShakeTiltAngle;

    /// <summary>피격 플래시 시작 시 발행됩니다 (하이라이트 등 외부 MaterialPropertyBlock 경합 조율용).</summary>
    public event Action<CharacterHitFeedback> OnHitFlashStarted;

    /// <summary>피격 플래시 종료 또는 강제 정리 시 발행됩니다.</summary>
    public event Action<CharacterHitFeedback> OnHitFlashEnded;

    public bool IsFlashActive => _isFlashActive;
    public bool HasAppliedFlashBlock => _hasAppliedFlashBlock;
    public bool IsFlashReducedOrThrottled => _useReducedFlash;
    public HitFlashType ActiveFlashType => _activeFlashType;
    public HitFlashPhase CurrentFlashPhase => _currentFlashPhase;
    public Color LastAppliedTint => _lastAppliedTint;
    public Color LastAppliedEmission => _lastAppliedEmission;

    public bool IsStaggerActive => _isStaggerActive;
    public StaggerMode ActiveStaggerMode => _activeStaggerMode;
    public Transform VisualTarget => ResolveVisualTarget();
    public Vector3 RestLocalPosition => _restLocalPosition;
    public Quaternion RestLocalRotation => _restLocalRotation;

    private void Awake()
    {
        EnsureInitialized();
    }

    private void OnEnable()
    {
        EnsureInitialized();
        SubscribeCharacterEvents();
    }

    private void OnDisable()
    {
        ResetFeedbackImmediate();
        UnsubscribeCharacterEvents();
    }

    private void OnDestroy()
    {
        ResetFeedbackImmediate();
        UnsubscribeCharacterEvents();
    }

    /// <summary>
    /// 바닥 타깃팅 링 등 피격 플래시에서 제외할 오브젝트 루트를 등록합니다.
    /// </summary>
    public void SetExcludedRendererRoot(GameObject excludedRoot)
    {
        if (_excludedRendererRoot == excludedRoot)
        {
            return;
        }

        _excludedRendererRoot = excludedRoot;
        _cachedRenderers = null;
    }

    /// <summary>
    /// 외부(또는 테스트)에서 비주얼 타깃 Transform을 명시적으로 지정하고 기준 포즈를 갱신합니다.
    /// </summary>
    public void SetVisualTarget(Transform target)
    {
        if (_isStaggerActive)
        {
            CancelStaggerMotion(restoreTransform: true);
        }

        visualTarget = target;
        _boundVisualTarget = null;
        _hasCapturedRestPose = false;
        ResolveVisualTarget();
    }

    /// <summary>
    /// 피격 정보(DamageInfo)에 따라 피격 플래시와 프로시저럴 휘청거림을 시작합니다.
    /// 연속 피격 시 이전 트윈을 취소하고 초기 로컬 기준값에서 재시작하여 드리프트를 방지합니다.
    /// </summary>
    public void PlayHitFeedback(in DamageInfo info)
    {
        if (info.damageFlags.HasFlag(DamageFlag.Preview))
        {
            return;
        }

        HitFlashType flashType = ResolveFlashType(info);
        if (flashType == HitFlashType.None)
        {
            return;
        }

        EnsureInitialized();

        // 아군 통과 비켜서기 오프셋과 자식 모델 Transform이 경합하지 않도록 먼저 정리
        if (_character != null && _character.characterMove != null)
        {
            _character.characterMove.CancelSidestepOffset();
        }

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);

        StartFlash(flashType, battleSpeed);
        StartStagger(info, flashType, battleSpeed);
    }

    /// <summary>
    /// EditMode 단위 테스트에서 프레임 독립적으로 플래시/휘청거림 진행을 수동 검증하기 위한 시간 진행 API입니다.
    /// </summary>
    public void AdvanceFeedbackForTest(float deltaTime)
    {
        float dt = Mathf.Max(0f, deltaTime);
        _editModeClock += dt;

        if (_isFlashActive)
        {
            _flashElapsedForTest += dt;
            float t = _flashDurationCurrent > 0.0001f
                ? Mathf.Clamp01(_flashElapsedForTest / _flashDurationCurrent)
                : 1f;

            if (t >= 1f)
            {
                CompleteFlash();
            }
            else
            {
                EvaluateFlashAt(t);
            }
        }

        if (_isStaggerActive)
        {
            _staggerElapsedForTest += dt;
            float t = _staggerDurationCurrent > 0.0001f
                ? Mathf.Clamp01(_staggerElapsedForTest / _staggerDurationCurrent)
                : 1f;

            if (t >= 1f)
            {
                CompleteStagger();
            }
            else
            {
                EvaluateStaggerAt(t);
            }
        }
    }

    /// <summary>
    /// 외부 비주얼 모션(CharacterActionMotion 등)과 자식 Transform이 경합하지 않도록 진행 중인 휘청거림만 취소하고 원복합니다.
    /// </summary>
    public void CancelStaggerForExternalMotion()
    {
        if (_isStaggerActive)
        {
            CancelStaggerMotion(restoreTransform: true);
        }
    }

    /// <summary>
    /// 진행 중인 모든 피격 플래시 및 휘청거림을 즉시 중단하고 MaterialPropertyBlock과 로컬 Transform을 원복합니다.
    /// </summary>
    public void ResetFeedbackImmediate()
    {
        bool wasFlashActive = _isFlashActive;

        CancelFlashMotion(clearPropertyBlock: true);
        CancelStaggerMotion(restoreTransform: true);

        if (wasFlashActive)
        {
            OnHitFlashEnded?.Invoke(this);
        }
    }

    private void EnsureInitialized()
    {
        if (_character == null)
        {
            _character = GetComponent<Character>();
        }

        if (_onFlashUpdate == null)
        {
            _onFlashUpdate = EvaluateFlashAt;
        }
        if (_onFlashComplete == null)
        {
            _onFlashComplete = CompleteFlash;
        }
        if (_onStaggerUpdate == null)
        {
            _onStaggerUpdate = EvaluateStaggerAt;
        }
        if (_onStaggerComplete == null)
        {
            _onStaggerComplete = CompleteStagger;
        }

        ResolveVisualTarget();
    }

    private void SubscribeCharacterEvents()
    {
        if (_character == null)
        {
            return;
        }

        _character.OnCharacterHitVisual -= HandleCharacterHitVisual;
        _character.OnCharacterHitVisual += HandleCharacterHitVisual;
    }

    private void UnsubscribeCharacterEvents()
    {
        if (_character == null)
        {
            return;
        }

        _character.OnCharacterHitVisual -= HandleCharacterHitVisual;
    }

    private void HandleCharacterHitVisual(Character target, DamageInfo info)
    {
        PlayHitFeedback(in info);
    }

    private static HitFlashType ResolveFlashType(in DamageInfo info)
    {
        if (info.hpDamageAmount > 0f)
        {
            return HitFlashType.HealthDamage;
        }

        if (info.shieldDamageAmount > 0f)
        {
            return HitFlashType.ShieldAbsorb;
        }

        return HitFlashType.None;
    }

    private float GetFlashClockNow()
    {
        if (ClockProviderForTest != null)
        {
            return ClockProviderForTest();
        }

        return Application.isPlaying ? Time.unscaledTime : _editModeClock;
    }

    private void StartFlash(HitFlashType flashType, float battleSpeed)
    {
        // 연타 시 기존 트윈을 취소하되, 재시작할 것이므로 블록 클리어 없이 바로 새 플래시로 덮어쓴다.
        CancelFlashMotion(clearPropertyBlock: false);

        EnsureRendererCache();

        bool reduceFlashing = GameFeelAccessibilitySettings.ReduceFlashing;
        float now = GetFlashClockNow();
        bool throttled = !reduceFlashing &&
                         (now - _lastBrightFlashTime) < GameFeelAccessibilitySettings.MinFlashIntervalSeconds;

        _useReducedFlash = reduceFlashing || throttled;
        if (!_useReducedFlash)
        {
            _lastBrightFlashTime = now;
        }

        float baseDuration = flashType == HitFlashType.HealthDamage ? healthFlashDuration : shieldFlashDuration;
        _flashDurationCurrent = Mathf.Max(0.05f, baseDuration / battleSpeed);
        _flashElapsedForTest = 0f;
        _activeFlashType = flashType;
        _isFlashActive = true;

        OnHitFlashStarted?.Invoke(this);

        // 첫 프레임 즉각 반응성 보장
        EvaluateFlashAt(0f);

        if (Application.isPlaying)
        {
            _flashMotionHandle = LMotion.Create(0f, 1f, _flashDurationCurrent)
                .WithOnComplete(_onFlashComplete)
                .Bind(_onFlashUpdate);
        }
    }

    private void EvaluateFlashAt(float normalizedTime)
    {
        if (!_isFlashActive)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);
        Color tint;
        Color emission;

        if (_activeFlashType == HitFlashType.HealthDamage)
        {
            if (_useReducedFlash)
            {
                // 플래시 감소 또는 0.34s(≤3Hz) 스로틀 활성 시: 발광 없는 저대비 지속 틴트 → 부드러운 원복
                emission = NeutralEmission;
                if (t < 0.30f)
                {
                    _currentFlashPhase = HitFlashPhase.BrightFlash;
                    tint = HealthReducedTint;
                }
                else if (t < 0.68f)
                {
                    _currentFlashPhase = HitFlashPhase.DarkBlink;
                    tint = HealthReducedTint;
                }
                else
                {
                    _currentFlashPhase = HitFlashPhase.Recover;
                    float phaseT = (t - 0.68f) / 0.32f;
                    tint = Color.Lerp(HealthReducedTint, NeutralTint, phaseT);
                }
            }
            else
            {
                // WCAG 2.2 SC 2.3.1 준수: 단일 피크 단조 감쇠 (다중 재점멸 Sin 펄스 제거)
                // Phase 1 (0.00 ~ 0.30): 단일 피크 붉은 섬광 → 어두운 적색 안착 시작
                // Phase 2 (0.30 ~ 0.68): 재점멸 없이 어두운 적색으로 단조 감쇠
                // Phase 3 (0.68 ~ 1.00): 기본 톤으로 부드러운 원복
                if (t < 0.30f)
                {
                    _currentFlashPhase = HitFlashPhase.BrightFlash;
                    float phaseT = t / 0.30f;
                    tint = Color.Lerp(HealthBrightTint, HealthDarkTint, phaseT * 0.45f);
                    emission = Color.Lerp(HealthBrightEmission, HealthDarkEmission, phaseT * 0.65f);
                }
                else if (t < 0.68f)
                {
                    _currentFlashPhase = HitFlashPhase.DarkBlink;
                    float phaseT = (t - 0.30f) / 0.38f;
                    Color phase2StartTint = Color.Lerp(HealthBrightTint, HealthDarkTint, 0.45f);
                    Color phase2StartEmission = Color.Lerp(HealthBrightEmission, HealthDarkEmission, 0.65f);
                    tint = Color.Lerp(phase2StartTint, HealthDarkTint, phaseT);
                    emission = Color.Lerp(phase2StartEmission, HealthDarkEmission, phaseT);
                }
                else
                {
                    _currentFlashPhase = HitFlashPhase.Recover;
                    float phaseT = (t - 0.68f) / 0.32f;
                    tint = Color.Lerp(HealthDarkTint, NeutralTint, phaseT);
                    emission = Color.Lerp(HealthDarkEmission, NeutralEmission, phaseT);
                }
            }
        }
        else
        {
            if (_useReducedFlash)
            {
                // 실드 흡수 저대비 지속 틴트 (발광 없음)
                emission = NeutralEmission;
                if (t < 0.35f)
                {
                    _currentFlashPhase = HitFlashPhase.BrightFlash;
                    tint = ShieldReducedTint;
                }
                else
                {
                    _currentFlashPhase = HitFlashPhase.Recover;
                    float phaseT = (t - 0.35f) / 0.65f;
                    tint = Color.Lerp(ShieldReducedTint, NeutralTint, phaseT);
                }
            }
            else
            {
                // 실드 완전 흡수: 단일 피크 청백색 섬광 → 단조 원복
                if (t < 0.35f)
                {
                    _currentFlashPhase = HitFlashPhase.BrightFlash;
                    tint = ShieldBrightTint;
                    emission = ShieldBrightEmission;
                }
                else
                {
                    _currentFlashPhase = HitFlashPhase.Recover;
                    float phaseT = (t - 0.35f) / 0.65f;
                    tint = Color.Lerp(ShieldBrightTint, NeutralTint, phaseT);
                    emission = Color.Lerp(ShieldBrightEmission, NeutralEmission, phaseT);
                }
            }
        }

        ApplyFlashColors(tint, emission);
    }

    private void CompleteFlash()
    {
        if (!_isFlashActive)
        {
            return;
        }

        CancelFlashMotion(clearPropertyBlock: true);
        OnHitFlashEnded?.Invoke(this);
    }

    private void CancelFlashMotion(bool clearPropertyBlock)
    {
        if (_flashMotionHandle.IsActive())
        {
            _flashMotionHandle.Cancel();
        }

        _isFlashActive = false;
        _activeFlashType = HitFlashType.None;
        _currentFlashPhase = HitFlashPhase.None;
        _flashElapsedForTest = 0f;

        if (clearPropertyBlock)
        {
            ClearFlashPropertyBlock();
        }
    }

    private void ApplyFlashColors(Color tint, Color emission)
    {
        _lastAppliedTint = tint;
        _lastAppliedEmission = emission;

        if (_propertyBlock == null)
        {
            _propertyBlock = new MaterialPropertyBlock();
        }

        _propertyBlock.Clear();
        _propertyBlock.SetColor(BaseColorShaderId, tint);
        _propertyBlock.SetColor(ColorShaderId, tint);
        _propertyBlock.SetColor(EmissionColorShaderId, emission);

        if (_cachedRenderers == null)
        {
            return;
        }

        for (int i = 0; i < _cachedRenderers.Length; i++)
        {
            Renderer r = _cachedRenderers[i];
            if (r != null)
            {
                r.SetPropertyBlock(_propertyBlock);
                _hasAppliedFlashBlock = true;
            }
        }
    }

    private void ClearFlashPropertyBlock()
    {
        if (_hasAppliedFlashBlock && _cachedRenderers != null)
        {
            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer r = _cachedRenderers[i];
                if (r != null)
                {
                    r.SetPropertyBlock(null);
                }
            }
        }

        _hasAppliedFlashBlock = false;
        _lastAppliedTint = default;
        _lastAppliedEmission = default;
    }

    private void StartStagger(in DamageInfo info, HitFlashType flashType, float battleSpeed)
    {
        Transform target = ResolveVisualTarget();
        if (target == null)
        {
            return;
        }

        // 사망 모션이 진행 중이면 휘청거림으로 덮어쓰지 않고, 일반 시전 모션은 안전하게 취소합니다.
        CharacterActionMotion actionMotion = GetComponent<CharacterActionMotion>();
        if (actionMotion != null)
        {
            if (actionMotion.IsPlayingDeathMotion)
            {
                return;
            }
            actionMotion.CancelActionMotionIfNotDeath(restoreTransform: true);
        }

        // 연속 피격 시 이전 휘청거림을 취소하고 반드시 초기 기준 포즈로 복원 후 재시작 (드리프트 방지)
        CancelStaggerMotion(restoreTransform: true);

        bool isShieldOnly = flashType == HitFlashType.ShieldAbsorb;
        _staggerDurationCurrent = Mathf.Max(0.06f, staggerDuration / battleSpeed);
        _staggerElapsedForTest = 0f;

        if (info.caster != null && !ReferenceEquals(info.caster, _character))
        {
            _activeStaggerMode = StaggerMode.DirectionalRecoil;

            Vector3 worldDelta = transform.position - info.caster.transform.position;
            worldDelta.y = 0f;

            Vector3 localKnockDir;
            if (worldDelta.sqrMagnitude > 0.0001f)
            {
                localKnockDir = transform.InverseTransformDirection(worldDelta.normalized);
                localKnockDir.y = 0f;
                localKnockDir = localKnockDir.sqrMagnitude > 0.0001f ? localKnockDir.normalized : Vector3.back;
            }
            else
            {
                localKnockDir = Vector3.back;
            }

            _staggerLocalDir = localKnockDir;
            Vector3 tiltAxis = Vector3.Cross(Vector3.up, localKnockDir);
            _staggerTiltAxis = tiltAxis.sqrMagnitude > 0.0001f ? tiltAxis.normalized : Vector3.right;
            _activeRecoilDistance = isShieldOnly ? shieldRecoilDistance : healthRecoilDistance;
            _activeTiltAngle = isShieldOnly ? shieldTiltAngle : healthTiltAngle;
        }
        else
        {
            _activeStaggerMode = StaggerMode.UndirectedShake;
            _activeShakeAmplitude = isShieldOnly ? shakeAmplitude * 0.55f : shakeAmplitude;
            _activeShakeTiltAngle = isShieldOnly ? shakeTiltAngle * 0.55f : shakeTiltAngle;
        }

        _isStaggerActive = true;

        // 첫 프레임 즉각 반응성 보장
        EvaluateStaggerAt(0f);

        if (Application.isPlaying)
        {
            _staggerMotionHandle = LMotion.Create(0f, 1f, _staggerDurationCurrent)
                .WithOnComplete(_onStaggerComplete)
                .Bind(_onStaggerUpdate);
        }
    }

    private void EvaluateStaggerAt(float normalizedTime)
    {
        if (!_isStaggerActive || _boundVisualTarget == null || !_hasCapturedRestPose)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);

        if (_activeStaggerMode == StaggerMode.DirectionalRecoil)
        {
            float envelope;
            if (t < 0.22f)
            {
                // 빠른 임팩트(EaseOutQuad)로 피크 도달
                float u = t / 0.22f;
                envelope = 1f - (1f - u) * (1f - u);
            }
            else
            {
                // 탄성 복원 (감쇠 코사인 오버슈트 후 0으로 수렴)
                float u = (t - 0.22f) / 0.78f;
                float damping = (1f - u) * (1f - u);
                envelope = damping * Mathf.Cos(u * Mathf.PI * 1.5f);
            }

            Vector3 posOffset = _staggerLocalDir * (_activeRecoilDistance * envelope);
            Quaternion tiltRot = Quaternion.AngleAxis(_activeTiltAngle * envelope, _staggerTiltAxis);

            _boundVisualTarget.localPosition = _restLocalPosition + posOffset;
            _boundVisualTarget.localRotation = _restLocalRotation * tiltRot;
        }
        else if (_activeStaggerMode == StaggerMode.UndirectedShake)
        {
            // 출혈/함정 등 무방향 피격: 제자리 짧은 좌우 감쇠 진동
            float decay = 1f - t;
            float wave = Mathf.Sin(t * Mathf.PI * 5f) * decay;

            Vector3 posOffset = new Vector3(_activeShakeAmplitude * wave, 0f, 0f);
            Quaternion tiltRot = Quaternion.AngleAxis(-_activeShakeTiltAngle * wave, Vector3.forward);

            _boundVisualTarget.localPosition = _restLocalPosition + posOffset;
            _boundVisualTarget.localRotation = _restLocalRotation * tiltRot;
        }
    }

    private void CompleteStagger()
    {
        CancelStaggerMotion(restoreTransform: true);
    }

    private void CancelStaggerMotion(bool restoreTransform)
    {
        if (_staggerMotionHandle.IsActive())
        {
            _staggerMotionHandle.Cancel();
        }

        _isStaggerActive = false;
        _activeStaggerMode = StaggerMode.None;
        _staggerElapsedForTest = 0f;

        if (restoreTransform && _hasCapturedRestPose && _boundVisualTarget != null)
        {
            _boundVisualTarget.localPosition = _restLocalPosition;
            _boundVisualTarget.localRotation = _restLocalRotation;
        }
    }

    private Transform ResolveVisualTarget()
    {
        Transform resolved = visualTarget;
        if (resolved == null && transform.childCount > 0)
        {
            resolved = transform.GetChild(0);
        }

        if (resolved != null && (!_hasCapturedRestPose || _boundVisualTarget != resolved))
        {
            _boundVisualTarget = resolved;
            _restLocalPosition = resolved.localPosition;
            _restLocalRotation = resolved.localRotation;
            _hasCapturedRestPose = true;
        }

        return _boundVisualTarget;
    }

    private void EnsureRendererCache()
    {
        if (_cachedRenderers != null)
        {
            return;
        }

        int worldUiLayer = LayerMask.NameToLayer("WorldUI");
        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
        int validCount = 0;
        for (int i = 0; i < allRenderers.Length; i++)
        {
            if (IsFlashTargetRenderer(allRenderers[i], worldUiLayer))
            {
                validCount++;
            }
        }

        _cachedRenderers = new Renderer[validCount];
        int writeIdx = 0;
        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (IsFlashTargetRenderer(r, worldUiLayer))
            {
                _cachedRenderers[writeIdx++] = r;
            }
        }
    }

    private bool IsFlashTargetRenderer(Renderer r, int worldUiLayer)
    {
        if (r == null) return false;
        if (worldUiLayer >= 0 && r.gameObject.layer == worldUiLayer) return false;
        if (_excludedRendererRoot != null &&
            (r.gameObject == _excludedRendererRoot || r.transform.IsChildOf(_excludedRendererRoot.transform)))
        {
            return false;
        }
        return true;
    }
}
