using System;
using CardTypes;
using LitMotion;
using UnityEngine;

/// <summary>
/// 외부 3D 애니메이션 에셋 없이 LitMotion 기반으로 캐릭터의 전투 행동 모션
/// (근접 Lunge, 원거리/스킬 CastHop, 방어/버프 Brace, 사망 틸트·축소)을 프로시저럴 트윈으로 재생합니다.
/// 루트 Transform이 아닌 자식 비주얼 모델 Transform만 제어하여 이동/넉백/6방향 시선과 충돌하지 않습니다.
/// </summary>
[RequireComponent(typeof(Character))]
public class CharacterActionMotion : MonoBehaviour
{
    public enum ActionMotionType
    {
        None = 0,
        MeleeLunge = 1,
        CastHop = 2,
        Brace = 3,
        Death = 4
    }

    public enum ActionMotionPhase
    {
        None = 0,
        Anticipation = 1,
        Impact = 2,
        Recover = 3,
        Dying = 4
    }

    /// <summary>
    /// 모션 타입별 선딜(Anticipation) · 후딜(Recover) 기준 시간(1x 배속 기준)을 담는 불변 구조체입니다.
    /// </summary>
    public readonly struct MotionTiming
    {
        public readonly float anticipationSeconds;
        public readonly float recoverSeconds;
        public readonly float totalSeconds;

        public MotionTiming(float anticipationSeconds, float recoverSeconds)
        {
            this.anticipationSeconds = Mathf.Max(0.02f, anticipationSeconds);
            this.recoverSeconds = Mathf.Max(0.02f, recoverSeconds);
            this.totalSeconds = this.anticipationSeconds + this.recoverSeconds;
        }
    }

    [Header("Visual Target")]
    [Tooltip("비워두면 첫 번째 자식 Transform(모델 루트)을 자동 탐지합니다.")]
    [SerializeField] private Transform visualTarget;

    [Header("Melee Lunge")]
    [SerializeField, Min(0.05f)] private float lungeAnticipationDuration = 0.16f;
    [SerializeField, Min(0.05f)] private float lungeRecoverDuration = 0.22f;
    [SerializeField, Min(0f)] private float lungeWindupBackDistance = 0.16f;
    [SerializeField, Min(0f)] private float lungeForwardDistance = 0.42f;
    [SerializeField, Min(0f)] private float lungePitchAngle = 14f;

    [Header("Cast Hop")]
    [SerializeField, Min(0.05f)] private float castAnticipationDuration = 0.18f;
    [SerializeField, Min(0.05f)] private float castRecoverDuration = 0.20f;
    [SerializeField, Min(0f)] private float castHopHeight = 0.24f;
    [SerializeField, Min(0f)] private float castForwardSnap = 0.14f;
    [SerializeField, Min(0f)] private float castPitchAngle = 9f;

    [Header("Brace (Defend / Buff)")]
    [SerializeField, Min(0.05f)] private float braceAnticipationDuration = 0.14f;
    [SerializeField, Min(0.05f)] private float braceRecoverDuration = 0.20f;
    [SerializeField, Min(0f)] private float braceSquashY = 0.14f;
    [SerializeField, Min(0f)] private float braceExpandXZ = 0.10f;

    [Header("Death Motion")]
    [SerializeField, Min(0.05f)] private float deathDuration = 0.35f;
    [SerializeField, Min(0f)] private float deathTiltAngle = 72f;
    [SerializeField, Range(0.05f, 1f)] private float deathEndScaleRatio = 0.22f;
    [SerializeField, Min(0f)] private float deathSinkY = 0.18f;

    private Character _character;
    private CharacterHitFeedback _hitFeedback;

    private Transform _boundVisualTarget;
    private Vector3 _restLocalPosition;
    private Quaternion _restLocalRotation = Quaternion.identity;
    private Vector3 _restLocalScale = Vector3.one;
    private bool _hasCapturedRestPose;

    private MotionHandle _motionHandle;
    private Action<float> _onMotionUpdate;
    private Action _onMotionComplete;

    private bool _isMotionActive;
    private ActionMotionType _activeMotionType = ActionMotionType.None;
    private ActionMotionPhase _currentPhase = ActionMotionPhase.None;
    private float _currentDuration;
    private float _currentAnticipationRatio;
    private float _elapsedForTest;
    private Vector3 _motionLocalDir = Vector3.forward;
    private Vector3 _motionTiltAxis = Vector3.right;
    private Action _pendingDeathCompleteCallback;

    public bool IsMotionActive => _isMotionActive;
    public bool IsPlayingDeathMotion => _isMotionActive && _activeMotionType == ActionMotionType.Death;
    public ActionMotionType ActiveMotionType => _activeMotionType;
    public ActionMotionPhase CurrentPhase => _currentPhase;
    public float CurrentDuration => _currentDuration;
    public Transform VisualTarget => ResolveVisualTarget();
    public Vector3 RestLocalPosition => _restLocalPosition;
    public Quaternion RestLocalRotation => _restLocalRotation;
    public Vector3 RestLocalScale => _restLocalScale;

    private void Awake()
    {
        EnsureInitialized();
    }

    private void OnEnable()
    {
        EnsureInitialized();
    }

    private void OnDisable()
    {
        CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);
    }

    private void OnDestroy()
    {
        CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);
    }

    /// <summary>
    /// 외부(또는 테스트)에서 비주얼 타깃 Transform을 명시적으로 지정하고 기준 포즈를 갱신합니다.
    /// </summary>
    public void SetVisualTarget(Transform target)
    {
        if (_isMotionActive)
        {
            CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);
        }

        visualTarget = target;
        _boundVisualTarget = null;
        _hasCapturedRestPose = false;
        ResolveVisualTarget();
    }

    /// <summary>
    /// 카드 메타데이터와 시전자·타깃 간 격자 거리를 바탕으로 프로시저럴 모션 종류를 추론합니다.
    /// </summary>
    public static ActionMotionType ResolveMotionTypeForCard(Card card, Character caster, Vector2Int targetPosition)
    {
        if (card == null || card.cardData == null)
        {
            return ActionMotionType.CastHop;
        }

        CardData data = card.cardData;
        TargetType targetType = data.parsedTargetType;
        float damage = card.GetEffectiveValue("damage");
        float shield = card.GetEffectiveValue("shield");

        bool isAttackCard = string.Equals(data.cardType, "Attack", StringComparison.OrdinalIgnoreCase) || damage > 0f;

        if (!isAttackCard)
        {
            if (targetType == TargetType.Self ||
                targetType == TargetType.AreaSelf ||
                targetType == TargetType.SingleAlly ||
                targetType == TargetType.AllAllies ||
                shield > 0f)
            {
                return ActionMotionType.Brace;
            }

            return ActionMotionType.CastHop;
        }

        // 광역·전맵·방향 지정 공격이 아닌 근접 사거리(1칸 이하) 공격은 Lunge 적용
        bool isWideTarget = targetType == TargetType.AreaGround ||
                            targetType == TargetType.AllEnemies ||
                            targetType == TargetType.AreaSelf;

        if (!isWideTarget)
        {
            if (data.targetMaxDistance <= 1 && data.targetMaxDistance >= 0)
            {
                return ActionMotionType.MeleeLunge;
            }

            if (caster != null)
            {
                int hexDist = HexMath.Distance(caster.GetGridPosition(), targetPosition);
                if (hexDist <= 1)
                {
                    return ActionMotionType.MeleeLunge;
                }
            }
        }

        return ActionMotionType.CastHop;
    }

    /// <summary>
    /// 지정한 모션 타입의 현재 배속(`BattleManager.GlobalBattleSpeed`)이 반영된 선딜·후딜 시간을 반환합니다.
    /// </summary>
    public MotionTiming GetScaledTiming(ActionMotionType motionType)
    {
        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);

        float baseAnt;
        float baseRec;
        switch (motionType)
        {
            case ActionMotionType.MeleeLunge:
                baseAnt = lungeAnticipationDuration;
                baseRec = lungeRecoverDuration;
                break;
            case ActionMotionType.Brace:
                baseAnt = braceAnticipationDuration;
                baseRec = braceRecoverDuration;
                break;
            case ActionMotionType.Death:
                return new MotionTiming(deathDuration / battleSpeed, 0.02f);
            case ActionMotionType.CastHop:
            default:
                baseAnt = castAnticipationDuration;
                baseRec = castRecoverDuration;
                break;
        }

        return new MotionTiming(baseAnt / battleSpeed, baseRec / battleSpeed);
    }

    /// <summary>
    /// 카드 시전(근접 Lunge / 원거리 CastHop / 방어·버프 Brace) 프로시저럴 모션을 시작합니다.
    /// 반환된 MotionTiming의 anticipationSeconds 시점이 타격 정점(Impact)에 해당합니다.
    /// </summary>
    public MotionTiming PlayActionMotion(ActionMotionType motionType, Vector3? targetWorldPosition = null)
    {
        if (motionType == ActionMotionType.None)
        {
            return new MotionTiming(0.05f, 0.05f);
        }

        if (motionType == ActionMotionType.Death)
        {
            PlayDeathMotion(null, targetWorldPosition);
            return GetScaledTiming(ActionMotionType.Death);
        }

        EnsureInitialized();
        MotionTiming timing = GetScaledTiming(motionType);

        Transform target = ResolveVisualTarget();
        if (target == null)
        {
            return timing;
        }

        // 기존 피격 휘청거림/비켜서기/이전 행동 모션과 Transform 경합을 방지합니다.
        CancelConflictingVisualMotions();
        CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);

        ResolveLocalDirection(targetWorldPosition, defaultLocalDir: Vector3.forward);

        _activeMotionType = motionType;
        _currentDuration = timing.totalSeconds;
        _currentAnticipationRatio = Mathf.Clamp(timing.anticipationSeconds / timing.totalSeconds, 0.15f, 0.85f);
        _elapsedForTest = 0f;
        _isMotionActive = true;
        _currentPhase = ActionMotionPhase.Anticipation;

        EvaluateMotionAt(0f);

        if (Application.isPlaying)
        {
            _motionHandle = LMotion.Create(0f, 1f, _currentDuration)
                .WithOnComplete(_onMotionComplete)
                .Bind(_onMotionUpdate);
        }

        return timing;
    }

    /// <summary>
    /// 사망 틸트·축소 프로시저럴 트윈을 재생하고, 완료 시 onComplete(예: SetActive(false))를 호출합니다.
    /// 비주얼 타깃이 없거나 오브젝트가 이미 비활성 상태이면 콜백을 즉시 실행합니다.
    /// </summary>
    public bool PlayDeathMotion(Action onComplete = null, Vector3? attackerWorldPosition = null)
    {
        EnsureInitialized();

        Transform target = ResolveVisualTarget();
        if (target == null || !gameObject.activeInHierarchy)
        {
            onComplete?.Invoke();
            return false;
        }

        CancelConflictingVisualMotions();
        CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: false);

        // 공격자가 있으면 반대 방향으로 쓰러지고, 없으면 뒤로 틸트
        if (attackerWorldPosition.HasValue)
        {
            Vector3 awayDelta = transform.position - attackerWorldPosition.Value;
            awayDelta.y = 0f;
            if (awayDelta.sqrMagnitude > 0.0001f)
            {
                Vector3 localAway = transform.InverseTransformDirection(awayDelta.normalized);
                localAway.y = 0f;
                _motionLocalDir = localAway.sqrMagnitude > 0.0001f ? localAway.normalized : Vector3.back;
            }
            else
            {
                _motionLocalDir = Vector3.back;
            }
        }
        else
        {
            _motionLocalDir = Vector3.back;
        }

        Vector3 tiltAxis = Vector3.Cross(Vector3.up, _motionLocalDir);
        _motionTiltAxis = tiltAxis.sqrMagnitude > 0.0001f ? tiltAxis.normalized : Vector3.right;

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        _activeMotionType = ActionMotionType.Death;
        _currentPhase = ActionMotionPhase.Dying;
        _currentDuration = Mathf.Max(0.06f, deathDuration / battleSpeed);
        _currentAnticipationRatio = 1f;
        _elapsedForTest = 0f;
        _pendingDeathCompleteCallback = onComplete;
        _isMotionActive = true;

        EvaluateMotionAt(0f);

        if (Application.isPlaying)
        {
            _motionHandle = LMotion.Create(0f, 1f, _currentDuration)
                .WithOnComplete(_onMotionComplete)
                .Bind(_onMotionUpdate);
        }

        return true;
    }

    /// <summary>
    /// 진행 중인 일반 시전 모션(Lunge/CastHop/Brace)만 취소하고 기준 포즈를 복원합니다.
    /// 사망 모션은 보호합니다.
    /// </summary>
    public void CancelActionMotionIfNotDeath(bool restoreTransform = true)
    {
        if (!_isMotionActive || _activeMotionType == ActionMotionType.Death)
        {
            return;
        }

        CancelMotionImmediate(restoreTransform, invokeDeathCallback: false);
    }

    /// <summary>
    /// 진행 중인 모든 모션(사망 포함)을 즉시 중단하고 기준 포즈를 원복합니다.
    /// </summary>
    public void CancelMotionImmediate(bool restoreTransform = true, bool invokeDeathCallback = false)
    {
        if (_motionHandle.IsActive())
        {
            _motionHandle.Cancel();
        }

        Action deathCallback = _pendingDeathCompleteCallback;
        _pendingDeathCompleteCallback = null;

        _isMotionActive = false;
        _activeMotionType = ActionMotionType.None;
        _currentPhase = ActionMotionPhase.None;
        _elapsedForTest = 0f;

        if (restoreTransform && _hasCapturedRestPose && _boundVisualTarget != null)
        {
            _boundVisualTarget.localPosition = _restLocalPosition;
            _boundVisualTarget.localRotation = _restLocalRotation;
            _boundVisualTarget.localScale = _restLocalScale;
        }

        if (invokeDeathCallback)
        {
            deathCallback?.Invoke();
        }
    }

    /// <summary>
    /// EditMode 단위 테스트에서 프레임 독립적으로 모션 진행을 검증하기 위한 수동 시간 진행 API입니다.
    /// </summary>
    public void AdvanceMotionForTest(float deltaTime)
    {
        if (!_isMotionActive)
        {
            return;
        }

        float dt = Mathf.Max(0f, deltaTime);
        _elapsedForTest += dt;
        float t = _currentDuration > 0.0001f ? Mathf.Clamp01(_elapsedForTest / _currentDuration) : 1f;

        if (t >= 1f)
        {
            CompleteMotion();
        }
        else
        {
            EvaluateMotionAt(t);
        }
    }

    private void EnsureInitialized()
    {
        if (_character == null)
        {
            _character = GetComponent<Character>();
        }

        if (_hitFeedback == null)
        {
            _hitFeedback = GetComponent<CharacterHitFeedback>();
        }

        if (_onMotionUpdate == null)
        {
            _onMotionUpdate = EvaluateMotionAt;
        }

        if (_onMotionComplete == null)
        {
            _onMotionComplete = CompleteMotion;
        }

        ResolveVisualTarget();
    }

    private void CancelConflictingVisualMotions()
    {
        if (_character != null && _character.characterMove != null)
        {
            _character.characterMove.CancelSidestepOffset();
        }

        if (_hitFeedback == null)
        {
            _hitFeedback = GetComponent<CharacterHitFeedback>();
        }

        if (_hitFeedback != null && _hitFeedback.IsStaggerActive)
        {
            _hitFeedback.CancelStaggerForExternalMotion();
        }
    }

    private void ResolveLocalDirection(Vector3? targetWorldPosition, Vector3 defaultLocalDir)
    {
        Vector3 localDir = defaultLocalDir;
        if (targetWorldPosition.HasValue)
        {
            Vector3 worldDelta = targetWorldPosition.Value - transform.position;
            worldDelta.y = 0f;
            if (worldDelta.sqrMagnitude > 0.0001f)
            {
                Vector3 converted = transform.InverseTransformDirection(worldDelta.normalized);
                converted.y = 0f;
                if (converted.sqrMagnitude > 0.0001f)
                {
                    localDir = converted.normalized;
                }
            }
        }

        _motionLocalDir = localDir;
        Vector3 tiltAxis = Vector3.Cross(Vector3.up, localDir);
        _motionTiltAxis = tiltAxis.sqrMagnitude > 0.0001f ? tiltAxis.normalized : Vector3.right;
    }

    private void EvaluateMotionAt(float normalizedTime)
    {
        if (!_isMotionActive || _boundVisualTarget == null || !_hasCapturedRestPose)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);

        switch (_activeMotionType)
        {
            case ActionMotionType.MeleeLunge:
                EvaluateMeleeLunge(t);
                break;
            case ActionMotionType.CastHop:
                EvaluateCastHop(t);
                break;
            case ActionMotionType.Brace:
                EvaluateBrace(t);
                break;
            case ActionMotionType.Death:
                EvaluateDeath(t);
                break;
        }
    }

    private void EvaluateMeleeLunge(float t)
    {
        float antRatio = _currentAnticipationRatio;
        float impactWindowEnd = Mathf.Min(0.95f, antRatio + 0.14f);

        Vector3 posOffset;
        float pitchAngle;

        if (t < antRatio)
        {
            // 예비 동작(Anticipation): 뒤로 살짝 당겼다가(0~0.55) 타격 정점으로 급가속 돌진(0.55~1.0)
            _currentPhase = ActionMotionPhase.Anticipation;
            float u = t / antRatio;
            if (u < 0.55f)
            {
                float w = Mathf.Sin((u / 0.55f) * Mathf.PI * 0.5f);
                posOffset = -_motionLocalDir * (lungeWindupBackDistance * w);
                pitchAngle = -lungePitchAngle * 0.45f * w;
            }
            else
            {
                float s = (u - 0.55f) / 0.45f;
                float easeInOut = s * s * (3f - 2f * s);
                float dist = Mathf.Lerp(-lungeWindupBackDistance, lungeForwardDistance, easeInOut);
                posOffset = _motionLocalDir * dist;
                pitchAngle = Mathf.Lerp(-lungePitchAngle * 0.45f, lungePitchAngle, easeInOut);
            }
        }
        else if (t < impactWindowEnd)
        {
            // 타격 정점(Impact): 최대 전진 포즈 순간 유지
            _currentPhase = ActionMotionPhase.Impact;
            posOffset = _motionLocalDir * lungeForwardDistance;
            pitchAngle = lungePitchAngle;
        }
        else
        {
            // 복귀(Recover): 부드럽게 원위치 복귀
            _currentPhase = ActionMotionPhase.Recover;
            float u = (t - impactWindowEnd) / Mathf.Max(0.0001f, 1f - impactWindowEnd);
            float easeOut = 1f - (1f - u) * (1f - u);
            float dist = Mathf.Lerp(lungeForwardDistance, 0f, easeOut);
            posOffset = _motionLocalDir * dist;
            pitchAngle = Mathf.Lerp(lungePitchAngle, 0f, easeOut);
        }

        _boundVisualTarget.localPosition = _restLocalPosition + posOffset;
        _boundVisualTarget.localRotation = _restLocalRotation * Quaternion.AngleAxis(pitchAngle, _motionTiltAxis);
        _boundVisualTarget.localScale = _restLocalScale;
    }

    private void EvaluateCastHop(float t)
    {
        float antRatio = _currentAnticipationRatio;
        float impactWindowEnd = Mathf.Min(0.95f, antRatio + 0.12f);

        Vector3 posOffset;
        float pitchAngle;
        Vector3 scale = _restLocalScale;

        if (t < antRatio)
        {
            // 예비 동작: 위로 살짝 도약(Hop)하며 시전 기운 축적
            _currentPhase = ActionMotionPhase.Anticipation;
            float u = t / antRatio;
            float lift = Mathf.Sin(u * Mathf.PI * 0.5f);
            posOffset = Vector3.up * (castHopHeight * lift) + _motionLocalDir * (castForwardSnap * u * 0.4f);
            pitchAngle = -castPitchAngle * 0.5f * lift;
            scale = new Vector3(_restLocalScale.x * (1f - 0.05f * lift), _restLocalScale.y * (1f + 0.08f * lift), _restLocalScale.z * (1f - 0.05f * lift));
        }
        else if (t < impactWindowEnd)
        {
            // 임팩트 정점: 전방 스냅
            _currentPhase = ActionMotionPhase.Impact;
            float u = (t - antRatio) / Mathf.Max(0.0001f, impactWindowEnd - antRatio);
            posOffset = Vector3.up * (castHopHeight * (1f - u * 0.35f)) + _motionLocalDir * castForwardSnap;
            pitchAngle = castPitchAngle;
        }
        else
        {
            // 복귀: 착지 및 원위치 복원
            _currentPhase = ActionMotionPhase.Recover;
            float u = (t - impactWindowEnd) / Mathf.Max(0.0001f, 1f - impactWindowEnd);
            float easeOut = 1f - (1f - u) * (1f - u);
            posOffset = Vector3.Lerp(
                Vector3.up * (castHopHeight * 0.65f) + _motionLocalDir * castForwardSnap,
                Vector3.zero,
                easeOut);
            pitchAngle = Mathf.Lerp(castPitchAngle, 0f, easeOut);
        }

        _boundVisualTarget.localPosition = _restLocalPosition + posOffset;
        _boundVisualTarget.localRotation = _restLocalRotation * Quaternion.AngleAxis(pitchAngle, _motionTiltAxis);
        _boundVisualTarget.localScale = scale;
    }

    private void EvaluateBrace(float t)
    {
        float antRatio = _currentAnticipationRatio;
        float impactWindowEnd = Mathf.Min(0.95f, antRatio + 0.16f);

        float scaleYFactor;
        float scaleXZFactor;
        float yOffset;

        if (t < antRatio)
        {
            // 예비 동작: 웅크림(Squash)
            _currentPhase = ActionMotionPhase.Anticipation;
            float u = Mathf.Sin((t / antRatio) * Mathf.PI * 0.5f);
            scaleYFactor = 1f - braceSquashY * u;
            scaleXZFactor = 1f + braceExpandXZ * u;
            yOffset = -braceSquashY * 0.35f * u;
        }
        else if (t < impactWindowEnd)
        {
            // 임팩트 정점: 방어/버프 발산 팽창(Stretch)
            _currentPhase = ActionMotionPhase.Impact;
            scaleYFactor = 1f + braceSquashY * 0.6f;
            scaleXZFactor = 1f + braceExpandXZ * 0.5f;
            yOffset = braceSquashY * 0.25f;
        }
        else
        {
            // 복귀
            _currentPhase = ActionMotionPhase.Recover;
            float u = (t - impactWindowEnd) / Mathf.Max(0.0001f, 1f - impactWindowEnd);
            float easeOut = 1f - (1f - u) * (1f - u);
            scaleYFactor = Mathf.Lerp(1f + braceSquashY * 0.6f, 1f, easeOut);
            scaleXZFactor = Mathf.Lerp(1f + braceExpandXZ * 0.5f, 1f, easeOut);
            yOffset = Mathf.Lerp(braceSquashY * 0.25f, 0f, easeOut);
        }

        _boundVisualTarget.localPosition = _restLocalPosition + new Vector3(0f, yOffset, 0f);
        _boundVisualTarget.localRotation = _restLocalRotation;
        _boundVisualTarget.localScale = new Vector3(
            _restLocalScale.x * scaleXZFactor,
            _restLocalScale.y * scaleYFactor,
            _restLocalScale.z * scaleXZFactor);
    }

    private void EvaluateDeath(float t)
    {
        _currentPhase = ActionMotionPhase.Dying;
        float easeIn = t * t;
        float easeOut = 1f - (1f - t) * (1f - t);

        float angle = deathTiltAngle * easeOut;
        float scaleRatio = Mathf.Lerp(1f, deathEndScaleRatio, easeIn);
        Vector3 posOffset = _motionLocalDir * (0.18f * easeOut) + Vector3.down * (deathSinkY * easeIn);

        _boundVisualTarget.localPosition = _restLocalPosition + posOffset;
        _boundVisualTarget.localRotation = _restLocalRotation * Quaternion.AngleAxis(angle, _motionTiltAxis);
        _boundVisualTarget.localScale = _restLocalScale * scaleRatio;
    }

    private void CompleteMotion()
    {
        bool wasDeath = _activeMotionType == ActionMotionType.Death;
        CancelMotionImmediate(restoreTransform: true, invokeDeathCallback: wasDeath);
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
            _restLocalScale = resolved.localScale;
            _hasCapturedRestPose = true;
        }

        return _boundVisualTarget;
    }
}
