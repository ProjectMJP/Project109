using System;
using System.Text;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 적 유닛의 머리 위에 다음 턴 행동 예고(Intent) 아이콘과 예상 수치를 표시하고,
/// 마우스 오버 시 L2 상세 툴팁과 예상 공격 범위 하이라이트, 일반 모드 좌클릭 시 해당 유닛 방향 회전을 제공하는 월드 UI View 컴포넌트입니다.
/// </summary>
public class CharacterIntentUI : MonoBehaviour, IWorldFollowUI, IWorldUIPoolable, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    [Header("Target & Position Settings")]
    [SerializeField] private Transform targetTransform;
    [SerializeField] private Vector3 worldOffset = UIConstants.DEFAULT_INTENT_OFFSET;
    [SerializeField] private bool useBillboard = true;

    [Header("UI Component References")]
    [SerializeField] private Image backgroundBadgeImage;
    [SerializeField] private Image iconImage;
    [SerializeField] private TMP_Text valueText;

    [Header("Telegraphing Settings")]
    [SerializeField, Min(0.05f)] private float telegraphBaseDuration = 0.28f;
    [SerializeField, Min(1.0f)] private float telegraphPunchScale = 1.38f;
    [SerializeField, Range(1, 1)] private int telegraphBlinkCycles = 1;
    [SerializeField] private Color telegraphFlashColor = Color.white;
    [SerializeField, Range(0.1f, 1f)] private float telegraphMinIconAlpha = 0.45f;

    private Camera cachedCamera;
    private Character _targetCharacter;
    private EnemyIntentInfo _currentIntent;
    private bool _isPointerHovering;
    private bool _hasShownTooltip;
    private bool _hasHighlightedAoE;

    private Vector3 _restScale = Vector3.one;
    private bool _hasCapturedRestScale;
    private Color _restBackgroundColor = new Color(0.14f, 0.16f, 0.22f, 0.92f);
    private bool _hasCapturedRestBackgroundColor;
    private Color _restIconColor = Color.white;
    private bool _hasCapturedRestIconColor;

    private MotionHandle _telegraphHandle;
    private Action<float> _onTelegraphUpdate;
    private Action _onTelegraphComplete;
    private bool _isTelegraphing;
    private bool _useReducedTelegraphFlash;
    private float _lastBrightTelegraphFlashTime = float.NegativeInfinity;
    private float _editModeTelegraphClock;
    private float _telegraphDuration;
    private float _telegraphElapsedForTest;
    private float _telegraphNormalizedTime;

    /// <summary>EditMode 단위 테스트에서 예고 플래시 스로틀(0.34s) 시간을 결정론적으로 제어하기 위한 시계 공급자입니다.</summary>
    public Func<float> ClockProviderForTest { get; set; }

    public bool IsTelegraphing => _isTelegraphing;
    public bool IsTelegraphFlashReducedOrThrottled => _useReducedTelegraphFlash;
    public float TelegraphDuration => _telegraphDuration;
    public float TelegraphNormalizedTime => _telegraphNormalizedTime;
    public float TelegraphBaseDuration => Mathf.Max(0.05f, telegraphBaseDuration);
    public float TelegraphPunchScale => Mathf.Max(1.0f, telegraphPunchScale);

    public Transform TargetTransform => targetTransform;
    public EnemyIntentInfo CurrentIntent => _currentIntent;
    public Vector3 WorldOffset
    {
        get => worldOffset;
        set => worldOffset = value;
    }

    private void Awake()
    {
        cachedCamera = Camera.main;
        EnsureTelegraphInitialized();

        if (iconImage == null)
        {
            Debug.LogError("[CharacterIntentUI] iconImage가 바인딩되지 않았습니다! CharacterIntentUI 프리팹 설정을 확인하세요.", this);
        }
    }

    private void OnDisable()
    {
        StopTelegraph(restoreVisuals: true);
        ClearHoverVisuals();
    }

    private void OnDestroy()
    {
        StopTelegraph(restoreVisuals: true);
    }

    /// <summary>
    /// 예고 UI가 추적할 타깃 트랜스폼 및 월드 오프셋을 설정합니다.
    /// </summary>
    public void SetTarget(Transform target, Vector3? offset = null)
    {
        targetTransform = target;
        _targetCharacter = targetTransform != null ? targetTransform.GetComponent<Character>() : null;
        if (offset.HasValue)
        {
            worldOffset = offset.Value;
        }

        UpdatePosition();
    }

    /// <summary>
    /// 적 행동 예고 스냅샷 데이터를 L1 상시 UI(아이콘, 배경색, 수치)에 반영합니다.
    /// </summary>
    public void SetIntent(in EnemyIntentInfo intent)
    {
        _currentIntent = intent;

        if (!_currentIntent.isValid || _currentIntent.intentType == EnemyIntentType.None)
        {
            StopTelegraph(restoreVisuals: true);
            ClearHoverVisuals();
            if (valueText != null)
            {
                valueText.gameObject.SetActive(false);
            }
            return;
        }

        Color intentColor = IntentIconProvider.GetIntentColor(_currentIntent.intentType);
        Sprite intentSprite = IntentIconProvider.GetIntentIcon(_currentIntent.intentType);

        if (backgroundBadgeImage != null)
        {
            _restBackgroundColor = new Color(
                intentColor.r * 0.72f,
                intentColor.g * 0.72f,
                intentColor.b * 0.72f,
                0.92f);
            _hasCapturedRestBackgroundColor = true;
            if (!_isTelegraphing)
            {
                backgroundBadgeImage.color = _restBackgroundColor;
            }
        }

        if (iconImage != null)
        {
            iconImage.sprite = intentSprite;
            _restIconColor = Color.white;
            _hasCapturedRestIconColor = true;
            if (!_isTelegraphing)
            {
                iconImage.color = _restIconColor;
            }
            iconImage.enabled = (intentSprite != null);
        }

        if (valueText != null)
        {
            if (_currentIntent.estimatedValue > 0)
            {
                valueText.text = _currentIntent.estimatedValue.ToString();
                valueText.gameObject.SetActive(true);
            }
            else
            {
                // Stunned, MoveOnly, Buff, Debuff 등 수치 없는 의도는 텍스트를 숨겨 아이콘을 중앙 정렬 표시
                valueText.gameObject.SetActive(false);
            }
        }

        if (_isPointerHovering)
        {
            RefreshHoverPresentation();
        }
    }

    public void Show()
    {
        gameObject.SetActive(true);
        UpdatePosition();
    }

    public void Hide()
    {
        StopTelegraph(restoreVisuals: true);
        ClearHoverVisuals();
        gameObject.SetActive(false);
    }

    /// <summary>
    /// 풀 반납 전 예고 연출, 호버 상태, 인텐트 스냅샷 및 타깃 참조를 초기화합니다.
    /// </summary>
    public void ResetForPool()
    {
        StopTelegraph(restoreVisuals: true);
        ClearHoverVisuals();
        _lastBrightTelegraphFlashTime = float.NegativeInfinity;
        _currentIntent = default;
        _targetCharacter = null;
        targetTransform = null;
        if (valueText != null)
        {
            valueText.gameObject.SetActive(false);
        }
        transform.localScale = _hasCapturedRestScale ? _restScale : Vector3.one;
    }

    /// <summary>
    /// 적 AI 행동 실행 직전 인텐트 배지의 짧은 스케일 펀치·점멸 예고 연출을 재생합니다.
    /// 지속 시간은 BattleManager.GlobalBattleSpeed 배속에 연동됩니다.
    /// </summary>
    private float GetTelegraphClockNow()
    {
        if (ClockProviderForTest != null)
        {
            return ClockProviderForTest();
        }

        return Application.isPlaying ? Time.unscaledTime : _editModeTelegraphClock;
    }

    public bool PlayTelegraph(float durationOverride = 0f)
    {
        if (!_currentIntent.isValid ||
            _currentIntent.intentType == EnemyIntentType.None ||
            _currentIntent.intentType == EnemyIntentType.Stunned ||
            !gameObject.activeInHierarchy)
        {
            return false;
        }

        EnsureTelegraphInitialized();
        StopTelegraph(restoreVisuals: true);

        bool reduceFlashing = GameFeelAccessibilitySettings.ReduceFlashing;
        float now = GetTelegraphClockNow();
        bool throttled = !reduceFlashing &&
                         (now - _lastBrightTelegraphFlashTime) < GameFeelAccessibilitySettings.MinFlashIntervalSeconds;
        _useReducedTelegraphFlash = reduceFlashing || throttled;
        if (!_useReducedTelegraphFlash)
        {
            _lastBrightTelegraphFlashTime = now;
        }

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        float baseDur = durationOverride > 0f
            ? durationOverride
            : (Mathf.Max(0.05f, telegraphBaseDuration) / battleSpeed);

        _telegraphDuration = Mathf.Max(0.05f, baseDur);
        _telegraphElapsedForTest = 0f;
        _telegraphNormalizedTime = 0f;
        _isTelegraphing = true;

        EvaluateTelegraphAt(0f);

        if (Application.isPlaying)
        {
            _telegraphHandle = LMotion.Create(0f, 1f, _telegraphDuration)
                .WithOnComplete(_onTelegraphComplete)
                .Bind(_onTelegraphUpdate);
        }

        return true;
    }

    /// <summary>
    /// 진행 중인 예고 점멸/스케일 펀치 연출을 즉시 중단하고 기준 스케일·색상을 원복합니다.
    /// </summary>
    public void StopTelegraph(bool restoreVisuals = true)
    {
        if (_telegraphHandle.IsActive())
        {
            _telegraphHandle.Cancel();
        }
        _telegraphHandle = default;

        _isTelegraphing = false;
        _telegraphElapsedForTest = 0f;
        _telegraphNormalizedTime = 0f;

        if (restoreVisuals)
        {
            RestoreTelegraphVisuals();
        }
    }

    /// <summary>
    /// EditMode 단위 테스트에서 예고 연출 진행을 결정론적으로 검증하기 위한 수동 시간 진행 헬퍼입니다.
    /// </summary>
    public void AdvanceTelegraphForTest(float deltaTime)
    {
        if (deltaTime <= 0f)
        {
            return;
        }

        _editModeTelegraphClock += deltaTime;

        if (!_isTelegraphing)
        {
            return;
        }

        _telegraphElapsedForTest += deltaTime;
        float t = _telegraphDuration > 0.0001f ? Mathf.Clamp01(_telegraphElapsedForTest / _telegraphDuration) : 1f;
        if (t >= 1f)
        {
            CompleteTelegraph();
            return;
        }

        EvaluateTelegraphAt(t);
    }

    private void EnsureTelegraphInitialized()
    {
        if (!_hasCapturedRestScale)
        {
            _restScale = transform.localScale;
            _hasCapturedRestScale = true;
        }

        if (!_hasCapturedRestBackgroundColor && backgroundBadgeImage != null)
        {
            _restBackgroundColor = backgroundBadgeImage.color;
            _hasCapturedRestBackgroundColor = true;
        }

        if (!_hasCapturedRestIconColor && iconImage != null)
        {
            _restIconColor = iconImage.color;
            _hasCapturedRestIconColor = true;
        }

        if (_onTelegraphUpdate == null)
        {
            _onTelegraphUpdate = EvaluateTelegraphAt;
        }

        if (_onTelegraphComplete == null)
        {
            _onTelegraphComplete = CompleteTelegraph;
        }
    }

    private void EvaluateTelegraphAt(float normalizedTime)
    {
        if (!_isTelegraphing)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);
        _telegraphNormalizedTime = t;

        // 스케일 펀치: 초반 30% 급팽창 후 나머지 70% 부드럽게 원복
        float punchPeak = Mathf.Max(1.0f, telegraphPunchScale);
        float scaleFactor;
        if (t < 0.30f)
        {
            float u = t / 0.30f;
            float inv = 1f - u;
            float easeOutCubic = 1f - (inv * inv * inv);
            scaleFactor = Mathf.Lerp(1.0f, punchPeak, easeOutCubic);
        }
        else
        {
            float u = (t - 0.30f) / 0.70f;
            float inv = 1f - u;
            float easeOutQuad = 1f - (inv * inv);
            scaleFactor = Mathf.Lerp(punchPeak, 1.0f, easeOutQuad);
        }
        transform.localScale = _restScale * scaleFactor;

        // WCAG 2.2 SC 2.3.1 준수: 다중 재점멸(2~5회)을 단일 피크로 단순화하고,
        // 플래시 감소 또는 0.34s 스로틀 시 고휘도 점멸·아이콘 알파 깜빡임 대신 저대비 지속 틴트로 대체
        if (_useReducedTelegraphFlash)
        {
            if (backgroundBadgeImage != null)
            {
                float tintWeight = t < 0.75f ? 1f : Mathf.Clamp01(1f - ((t - 0.75f) / 0.25f));
                Color targetTint = new Color(telegraphFlashColor.r, telegraphFlashColor.g, telegraphFlashColor.b, _restBackgroundColor.a);
                backgroundBadgeImage.color = Color.Lerp(_restBackgroundColor, targetTint, tintWeight * 0.22f);
            }

            if (iconImage != null)
            {
                iconImage.color = _restIconColor;
            }
        }
        else
        {
            // 단일 피크 부드러운 펄스 (기존 telegraphBlinkCycles > 1 직렬화 잔재도 단일 피크로 강제 제한)
            float pulse = Mathf.Sin(t * Mathf.PI);

            if (backgroundBadgeImage != null)
            {
                Color targetFlash = new Color(telegraphFlashColor.r, telegraphFlashColor.g, telegraphFlashColor.b, _restBackgroundColor.a);
                backgroundBadgeImage.color = Color.Lerp(_restBackgroundColor, targetFlash, pulse * 0.55f);
            }

            if (iconImage != null)
            {
                float minAlpha = Mathf.Clamp(telegraphMinIconAlpha, 0.1f, 1f);
                Color c = _restIconColor;
                c.a = Mathf.Lerp(_restIconColor.a, _restIconColor.a * minAlpha, pulse);
                iconImage.color = c;
            }
        }
    }

    private void CompleteTelegraph()
    {
        StopTelegraph(restoreVisuals: true);
    }

    private void RestoreTelegraphVisuals()
    {
        if (_hasCapturedRestScale)
        {
            transform.localScale = _restScale;
        }

        if (_hasCapturedRestBackgroundColor && backgroundBadgeImage != null)
        {
            backgroundBadgeImage.color = _restBackgroundColor;
        }

        if (_hasCapturedRestIconColor && iconImage != null)
        {
            iconImage.color = _restIconColor;
        }
    }

    private void LateUpdate()
    {
        UpdatePosition();
    }

    public void UpdatePosition()
    {
        if (targetTransform == null) return;

        if (cachedCamera == null)
        {
            cachedCamera = Camera.main;
            if (cachedCamera == null) return;
        }

        transform.position = targetTransform.position + worldOffset;

        if (useBillboard)
        {
            transform.rotation = cachedCamera.transform.rotation;
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!_currentIntent.isValid || _currentIntent.intentType == EnemyIntentType.None)
        {
            return;
        }

        _isPointerHovering = true;
        RefreshHoverPresentation();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        ClearHoverVisuals();
    }

    /// <summary>
    /// 일반 전투 모드에서 적 행동 예고 배지 좌클릭 시 플레이어가 해당 적 방향을 바라보도록 회전하고 카메라를 포커싱합니다.
    /// </summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
        {
            return;
        }

        Character target = ResolveTargetCharacter();
        if (RunManager.instance != null && RunManager.instance.playerBattleController != null)
        {
            RunManager.instance.playerBattleController.TryRotatePlayerTowardCharacter(target);
        }

        if (target != null && !target.isDead)
        {
            Vector3 targetPos = target.transform.position;
            bool focusedViaInput = PlayerInputController.HasInstance &&
                                   PlayerInputController.instance.RequestCameraFocus(targetPos);
            if (!focusedViaInput && CameraController.instance != null)
            {
                CameraController.instance.FocusOnPosition(targetPos);
            }
        }
    }

    private void RefreshHoverPresentation()
    {
        if (!_currentIntent.isValid || _currentIntent.intentType == EnemyIntentType.None)
        {
            ClearHoverVisuals();
            return;
        }

        // 1. L2 상세 툴팁 표시 (예고 분류명, 카드명, 예상 수치, 이동 여부, 설명)
        if (TooltipManager.Instance != null)
        {
            string title = IntentIconProvider.GetIntentLabel(_currentIntent.intentType);
            string body = BuildTooltipBody(in _currentIntent);
            TooltipManager.Instance.ShowTooltip(title, body, transform as RectTransform);
            _hasShownTooltip = true;
        }

        // 2. 플레이어 Normal 조작 상태일 때 도달 가능한 공격/방해/특수 행동의 예상 AoE 범위 하이라이트
        if (IsPlayerNormalControlState() &&
            _currentIntent.canReachTarget &&
            _currentIntent.plannedCard != null &&
            _currentIntent.plannedCard.cardData != null &&
            ShouldHighlightIntentAoE(_currentIntent.intentType) &&
            GameMap.current != null)
        {
            Character ownerChar = ResolveTargetCharacter();
            Vector2Int originCoord;
            if (_currentIntent.requiresMove && _currentIntent.plannedMoveTile != null)
            {
                originCoord = _currentIntent.plannedMoveTile.GetCoord();
            }
            else if (ownerChar != null)
            {
                originCoord = GameMap.current.GetCharacterCoordinate(ownerChar);
            }
            else
            {
                originCoord = Vector2Int.zero;
            }

            Vector2Int targetCoord = _currentIntent.targetCharacter != null
                ? GameMap.current.GetCharacterCoordinate(_currentIntent.targetCharacter)
                : originCoord;

            LookDirection facing = LookDirection.East;
            if (originCoord != targetCoord)
            {
                facing = EffectAreaShapeGenerator.GetDirectionFromCoords(originCoord, targetCoord, LookDirection.East);
            }
            else if (ownerChar != null && ownerChar.characterMove != null)
            {
                facing = ownerChar.characterMove.facingDirection;
            }

            CharacterFaction? casterFaction = ownerChar != null ? (CharacterFaction?)ownerChar.faction : null;
            GameMap.current.ShowCardAoE(originCoord, targetCoord, _currentIntent.plannedCard, facing, casterFaction);
            _hasHighlightedAoE = true;
        }
        else if (_hasHighlightedAoE)
        {
            _hasHighlightedAoE = false;
            if (GameMap.current != null && IsPlayerNormalControlState())
            {
                GameMap.current.ClearEffectAreaTiles();
            }
        }
    }

    private void ClearHoverVisuals()
    {
        if (!_isPointerHovering && !_hasShownTooltip && !_hasHighlightedAoE)
        {
            return;
        }

        _isPointerHovering = false;

        if (_hasShownTooltip)
        {
            _hasShownTooltip = false;
            if (TooltipManager.HasInstance && TooltipManager.Instance.gameObject.activeSelf)
            {
                TooltipManager.Instance.HideTooltip();
            }
        }

        if (_hasHighlightedAoE)
        {
            _hasHighlightedAoE = false;
            if (GameMap.current != null && IsPlayerNormalControlState())
            {
                GameMap.current.ClearEffectAreaTiles();
            }
        }
    }

    private Character ResolveTargetCharacter()
    {
        if (_targetCharacter == null && targetTransform != null)
        {
            _targetCharacter = targetTransform.GetComponent<Character>();
        }
        return _targetCharacter;
    }

    private static bool IsPlayerNormalControlState()
    {
        return RunManager.instance != null
            && RunManager.instance.playerBattleController != null
            && RunManager.instance.playerBattleController.controlState == PlayerControlState.Normal;
    }

    private static bool ShouldHighlightIntentAoE(EnemyIntentType intentType)
    {
        return intentType == EnemyIntentType.Attack
            || intentType == EnemyIntentType.AttackMove
            || intentType == EnemyIntentType.Debuff
            || intentType == EnemyIntentType.Special;
    }

    private static string BuildTooltipBody(in EnemyIntentInfo intent)
    {
        StringBuilder sb = new StringBuilder(128);

        string cardTitle = string.Empty;
        if (intent.plannedCard != null && intent.plannedCard.cardData != null)
        {
            cardTitle = intent.plannedCard.cardData.LocalizedName;
        }
        else if (!string.IsNullOrEmpty(intent.cardId))
        {
            cardTitle = intent.cardId;
        }

        if (!string.IsNullOrEmpty(cardTitle))
        {
            sb.Append("예고 행동: ").Append(cardTitle);
        }

        if (intent.estimatedValue > 0)
        {
            if (sb.Length > 0) sb.Append('\n');
            if (intent.intentType == EnemyIntentType.Attack || intent.intentType == EnemyIntentType.AttackMove)
            {
                sb.Append("예상 피해: ").Append(intent.estimatedValue);
            }
            else if (intent.intentType == EnemyIntentType.Defend)
            {
                sb.Append("예상 방어도: ").Append(intent.estimatedValue);
            }
            else
            {
                sb.Append("예상 수치: ").Append(intent.estimatedValue);
            }
        }

        if (intent.intentType != EnemyIntentType.Stunned)
        {
            if (sb.Length > 0) sb.Append('\n');
            if (intent.intentType == EnemyIntentType.MoveOnly)
            {
                sb.Append("이동 여부: 사거리 밖으로 이동만 수행");
            }
            else if (intent.requiresMove)
            {
                sb.Append("이동 여부: 이동 후 행동");
            }
            else
            {
                sb.Append("이동 여부: 제자리 행동");
            }
        }

        string desc = string.Empty;
        if (intent.intentType == EnemyIntentType.Stunned)
        {
            desc = "기절·무장해제·이동 불가 등으로 이번 턴에 행동할 수 없어 대기합니다.";
        }
        else if (intent.intentType == EnemyIntentType.MoveOnly && !intent.canReachTarget)
        {
            desc = "사거리가 닿지 않아 대상을 향해 이동만 수행합니다.";
        }
        else if (intent.plannedCard != null)
        {
            desc = intent.plannedCard.GetDescription();
        }

        if (!string.IsNullOrEmpty(desc))
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(desc);
        }

        return sb.ToString();
    }
}
