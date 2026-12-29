using System.Collections.Generic;
using EventStructs;
using UnityEngine;

/// <summary>
/// 캐릭터 모델(Character, EffectManager)의 상태 변화 이벤트를 감지하여
/// UIManager에 요청하여 획득한 2개의 독립 머리 위 뷰(CharacterStatusBarUI, CharacterEffectListUI)에 데이터를 갱신하는 컨트롤러입니다.
/// (프리팹 소유 및 생성/소멸 관리는 UIManager가 전담합니다.)
/// </summary>
public class CharacterUIController : MonoBehaviour, IOnBattleStart, IOnBattleEnd
{
    [Header("Model Reference")]
    [SerializeField] private Character character;

    [Header("World Position Offsets")]
    [SerializeField] private Vector3 statusBarOffset = UIConstants.DEFAULT_STATUS_BAR_OFFSET;
    [SerializeField] private Vector3 effectListOffset = UIConstants.DEFAULT_EFFECT_LIST_OFFSET;
    [SerializeField] private Vector3 intentOffset = UIConstants.DEFAULT_INTENT_OFFSET;

    [Header("Targeting Highlight")]
    [SerializeField] private GameObject targetingHighlightRingObj;

    public const int MaxViewRequestRetries = 3;

    private CharacterStatusBarUI statusBarUI;
    private CharacterEffectListUI effectListUI;
    private CharacterIntentUI intentUI;
    private WorldUIRenderController _boundWorldUIRender;
    private bool _isBattleActive = false;
    private bool _isEventBusRegistered = false;
    private bool _isTimelineHighlighted = false;
    private bool _isTargetingHighlighted = false;
    private bool _hasDamagePreview = false;
    private int _viewRequestRetryCount = 0;
    private bool _viewRequestExhausted = false;
    private Renderer[] _cachedRenderers;
    private readonly RendererPulseHighlighter _targetingHighlighter = new RendererPulseHighlighter();
    private CharacterHitFeedback _hitFeedback;

    private static readonly Dictionary<Character, CharacterUIController> _controllersByCharacter = new Dictionary<Character, CharacterUIController>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _controllersByCharacter.Clear();
    }

    /// <summary>
    /// 지정된 캐릭터에 대응하는 CharacterUIController의 타임라인 하이라이트 상태를 설정합니다.
    /// </summary>
    public static void SetTimelineHighlightFor(Character target, bool highlighted)
    {
        if (target == null) return;

        if (_controllersByCharacter.TryGetValue(target, out CharacterUIController ctrl) && ctrl != null)
        {
            ctrl.SetTimelineHighlight(highlighted);
        }
    }

    /// <summary>
    /// 지정된 캐릭터에 대응하는 CharacterUIController의 카드 타깃팅 피격 예정 하이라이트 상태를 설정합니다.
    /// </summary>
    public static void SetTargetingHighlightFor(Character target, bool highlighted)
    {
        if (target == null) return;

        if (_controllersByCharacter.TryGetValue(target, out CharacterUIController ctrl) && ctrl != null)
        {
            ctrl.SetTargetingHighlight(highlighted);
        }
    }

    /// <summary>
    /// 현재 등록된 모든 캐릭터의 카드 타깃팅 피격 예정 하이라이트를 일괄 해제합니다.
    /// </summary>
    public static void ClearAllTargetingHighlights()
    {
        foreach (KeyValuePair<Character, CharacterUIController> kvp in _controllersByCharacter)
        {
            CharacterUIController ctrl = kvp.Value;
            if (ctrl != null && (ctrl._isTargetingHighlighted || ctrl._targetingHighlighter.HasAppliedBlock))
            {
                ctrl.SetTargetingHighlight(false);
            }
        }
    }

    public Character Character => character;
    public CharacterStatusBarUI StatusBarUI => statusBarUI;
    public CharacterEffectListUI EffectListUI => effectListUI;
    public CharacterIntentUI IntentUI => intentUI;
    public bool IsTargetingHighlighted => _isTargetingHighlighted;
    public RendererPulseHighlighter TargetingHighlighter => _targetingHighlighter;
    public int ViewRequestRetryCount => _viewRequestRetryCount;
    public bool IsViewRequestExhausted => _viewRequestExhausted;

    /// <summary>
    /// 테스트 및 외부 수동 프레임 갱신에서 타깃팅 점멸 하이라이트를 지정한 시간만큼 진행합니다.
    /// 피격 플래시가 진행 중일 때는 MaterialPropertyBlock 덮어쓰기를 보류합니다.
    /// </summary>
    public void TickTargetingHighlight(float unscaledDeltaTime)
    {
        if (_isTargetingHighlighted && !IsHitFlashActive())
        {
            _targetingHighlighter.Tick(unscaledDeltaTime);
        }
    }

    private void Awake()
    {
        if (character == null)
        {
            character = GetComponent<Character>();
        }

        if (targetingHighlightRingObj != null)
        {
            targetingHighlightRingObj.SetActive(false);
        }

        // 동적 스폰 프레임에 Start() 이전에 전투 합류(NotifyJoinedBattle) 이벤트가 발생할 수 있으므로 선등록
        RegisterEvents();
    }

    private void Start()
    {
        RequestViewsFromUIManager();
        RegisterEvents();

        // Start() 이전에 이미 전투 합류로 활성화된 경우 숨기지 않고 UI를 유지합니다.
        if (_isBattleActive)
        {
            ShowUI();
        }
        else
        {
            // 초기 생성 시(은신처 및 필드 탐색)에는 머리 위 UI를 숨겨 시야와 가시성을 확보하고, 전투 시에만 켭니다.
            HideUI();
        }
    }

    private void OnDisable()
    {
        _hasDamagePreview = false;
        if (statusBarUI != null)
        {
            statusBarUI.ClearDamagePreview();
        }
        if (intentUI != null)
        {
            intentUI.StopTelegraph(restoreVisuals: true);
        }
        SetTimelineHighlight(false);
        SetTargetingHighlight(false);
    }

    private void OnDestroy()
    {
        _hasDamagePreview = false;
        SetTimelineHighlight(false);
        SetTargetingHighlight(false);
        if (character != null && _controllersByCharacter.TryGetValue(character, out CharacterUIController registered) && registered == this)
        {
            _controllersByCharacter.Remove(character);
        }

        UnregisterEvents();

        CharacterStatusBarUI statusBarToRelease = statusBarUI;
        CharacterEffectListUI effectListToRelease = effectListUI;
        CharacterIntentUI intentToRelease = intentUI;
        statusBarUI = null;
        effectListUI = null;
        intentUI = null;
        UnbindWorldUIRenderController();

        // UIManager에 UI 해제 및 소멸 요청
        if (UIManager.instance != null)
        {
            if (statusBarToRelease != null)
            {
                UIManager.instance.ReleaseWorldUI(statusBarToRelease);
            }

            if (effectListToRelease != null)
            {
                UIManager.instance.ReleaseWorldUI(effectListToRelease);
            }

            if (intentToRelease != null)
            {
                intentToRelease.StopTelegraph(restoreVisuals: true);
                UIManager.instance.ReleaseWorldUI(intentToRelease);
            }
        }
    }

    private void LateUpdate()
    {
        DetachStaleViewsIfNeeded();

        // 에셋 캐시 초기 로딩이 진행 중일 때는 프리팹 미준비 상태이므로 재시도 횟수를 소모하지 않고 대기한다.
        bool isAssetCacheStillLoading = AssetCacheManager.instance != null && !AssetCacheManager.instance.isLoadComplete;

        // UIManager 타이밍 지연 대응: 뷰가 아직 생성되지 않은 경우 상한 내에서만 재시도
        bool needsIntentView = character != null && character.faction == CharacterFaction.Enemy && intentUI == null;
        if (!isAssetCacheStillLoading && (statusBarUI == null || effectListUI == null || needsIntentView) && !_viewRequestExhausted && UIManager.instance != null)
        {
            bool hadStatusBarBefore = statusBarUI != null;
            bool hadEffectListBefore = effectListUI != null;
            bool hadIntentBefore = intentUI != null;
            _viewRequestRetryCount++;
            RequestViewsFromUIManager();

            bool stillMissing = statusBarUI == null ||
                                effectListUI == null ||
                                (character != null && character.faction == CharacterFaction.Enemy && intentUI == null);
            if (!stillMissing)
            {
                _viewRequestRetryCount = 0;
            }
            else if (_viewRequestRetryCount >= MaxViewRequestRetries)
            {
                _viewRequestExhausted = true;
                Debug.LogError($"[CharacterUIController] 월드 UI 뷰 생성 재시도 상한({MaxViewRequestRetries}회)에 도달하여 자동 재시도를 중단합니다. ({name})", this);
            }

            bool acquiredAnyView = (!hadStatusBarBefore && statusBarUI != null) ||
                                   (!hadEffectListBefore && effectListUI != null) ||
                                   (!hadIntentBefore && intentUI != null);
            if (acquiredAnyView)
            {
                if (_isBattleActive)
                {
                    ShowUI();
                }
                else
                {
                    HideUI();
                }
            }
        }

        if (_isTargetingHighlighted && !IsHitFlashActive())
        {
            _targetingHighlighter.Tick(Time.unscaledDeltaTime);
        }
    }

    /// <summary>
    /// UIManager에 상태바 및 이펙트 리스트 UI 생성을 요청하고 인스턴스를 바인딩합니다.
    /// </summary>
    private void RequestViewsFromUIManager()
    {
        if (UIManager.instance == null) return;

        BindWorldUIRenderController(UIManager.instance.WorldUIRender);
        DetachStaleViewsIfNeeded();

        if (statusBarUI == null)
        {
            statusBarUI = UIManager.instance.CreateStatusBarUI(transform, statusBarOffset);
            if (statusBarUI != null)
            {
                statusBarUI.SetPreviewWorldOffsets(new Vector3(0f, 0.92f, 0f), intentOffset + new Vector3(0f, -0.34f, 0f));
                if (character != null && _isBattleActive)
                {
                    _hasDamagePreview = character.CurrentDamagePreview.isValid;
                    statusBarUI.SetDamagePreview(character.CurrentDamagePreview);
                }
                else
                {
                    statusBarUI.Hide();
                }
            }
        }

        if (effectListUI == null)
        {
            effectListUI = UIManager.instance.CreateEffectListUI(transform, effectListOffset);
            if (!_isBattleActive && effectListUI != null) effectListUI.Hide();
        }

        if (intentUI == null && character != null && character.faction == CharacterFaction.Enemy)
        {
            intentUI = UIManager.instance.CreateIntentUI(transform, intentOffset);
            if (intentUI != null)
            {
                intentUI.SetIntent(character.CurrentIntent);
                if (!_isBattleActive || !character.CurrentIntent.isValid || character.CurrentIntent.intentType == EnemyIntentType.None)
                {
                    intentUI.Hide();
                }
            }
        }

        ApplyWorldUIHighlightPresentation();
    }

    /// <summary>
    /// 풀에 반납되었거나 레이어가 초기화된 월드 UI 참조를 컨트롤러에서 즉시 분리하고 재요청/강조 상태를 초기화합니다.
    /// </summary>
    public void DetachWorldUIViews()
    {
        statusBarUI = null;
        effectListUI = null;
        intentUI = null;
        _viewRequestRetryCount = 0;
        _viewRequestExhausted = false;
        _hasDamagePreview = false;
        _isTimelineHighlighted = false;

        if (_isTargetingHighlighted || _targetingHighlighter.HasAppliedBlock ||
            (targetingHighlightRingObj != null && targetingHighlightRingObj.activeSelf))
        {
            SetTargetingHighlight(false);
        }
        else
        {
            _isTargetingHighlighted = false;
        }

        UnbindWorldUIRenderController();
    }

    private void BindWorldUIRenderController(WorldUIRenderController renderController)
    {
        if (ReferenceEquals(_boundWorldUIRender, renderController))
        {
            return;
        }

        UnbindWorldUIRenderController();

        if (renderController == null)
        {
            return;
        }

        _boundWorldUIRender = renderController;
        _boundWorldUIRender.OnWorldUILayerCleared += HandleWorldUILayerCleared;
        _boundWorldUIRender.OnWorldUIReleased += HandleWorldUIReleased;
    }

    private void UnbindWorldUIRenderController()
    {
        if (_boundWorldUIRender == null)
        {
            return;
        }

        _boundWorldUIRender.OnWorldUILayerCleared -= HandleWorldUILayerCleared;
        _boundWorldUIRender.OnWorldUIReleased -= HandleWorldUIReleased;
        _boundWorldUIRender = null;
    }

    private void HandleWorldUILayerCleared()
    {
        if (this == null)
        {
            UnbindWorldUIRenderController();
            return;
        }

        DetachWorldUIViews();
    }

    private void HandleWorldUIReleased(Component releasedComponent)
    {
        if (this == null)
        {
            UnbindWorldUIRenderController();
            return;
        }

        if (releasedComponent == null)
        {
            return;
        }

        bool detachedAny = false;
        if (ReferenceEquals(statusBarUI, releasedComponent))
        {
            statusBarUI = null;
            _hasDamagePreview = false;
            detachedAny = true;
        }

        if (ReferenceEquals(effectListUI, releasedComponent))
        {
            effectListUI = null;
            detachedAny = true;
        }

        if (ReferenceEquals(intentUI, releasedComponent))
        {
            intentUI = null;
            detachedAny = true;
        }

        if (detachedAny)
        {
            _viewRequestRetryCount = 0;
            _viewRequestExhausted = false;

            if (statusBarUI == null && effectListUI == null && intentUI == null)
            {
                UnbindWorldUIRenderController();
            }
        }
    }

    /// <summary>
    /// 캐싱된 월드 UI 참조가 풀에 반납되었거나 다른 타깃·신규 WorldUIRenderController로 소유권이 이전된 경우 즉시 분리합니다.
    /// </summary>
    private void DetachStaleViewsIfNeeded()
    {
        if (_boundWorldUIRender != null && UIManager.instance != null &&
            !ReferenceEquals(_boundWorldUIRender, UIManager.instance.WorldUIRender))
        {
            DetachWorldUIViews();
            return;
        }

        bool detachedAny = false;
        if (IsViewStale(statusBarUI))
        {
            statusBarUI = null;
            _hasDamagePreview = false;
            detachedAny = true;
        }

        if (IsViewStale(effectListUI))
        {
            effectListUI = null;
            detachedAny = true;
        }

        if (IsViewStale(intentUI))
        {
            intentUI = null;
            detachedAny = true;
        }

        if (detachedAny)
        {
            _viewRequestRetryCount = 0;
            _viewRequestExhausted = false;
        }
    }

    private bool IsViewStale(Component view)
    {
        if (view == null)
        {
            return false;
        }

        if (_boundWorldUIRender != null && _boundWorldUIRender.IsPooled(view))
        {
            return true;
        }

        if (view is IWorldFollowUI followUI)
        {
            Transform currentTarget = followUI.TargetTransform;
            if (currentTarget != null && currentTarget != transform)
            {
                return true;
            }

            if (_boundWorldUIRender != null && currentTarget == null)
            {
                return true;
            }
        }

        return false;
    }

    #region Event Registration

    private void RegisterEvents()
    {
        if (character == null) return;

        _controllersByCharacter[character] = this;

        character.OnCharacterHealthChanged -= OnHealthChanged;
        character.OnCharacterHealthChanged += OnHealthChanged;

        character.OnCharacterShieldChanged -= OnShieldChanged;
        character.OnCharacterShieldChanged += OnShieldChanged;

        character.OnCharacterStaminaChanged -= OnStaminaChanged;
        character.OnCharacterStaminaChanged += OnStaminaChanged;

        character.OnCharacterDied -= OnCharacterDied;
        character.OnCharacterDied += OnCharacterDied;

        character.OnCharacterJoinedBattle -= OnJoinedBattle;
        character.OnCharacterJoinedBattle += OnJoinedBattle;

        character.OnCharacterLeftBattle -= OnLeftBattle;
        character.OnCharacterLeftBattle += OnLeftBattle;

        character.OnIntentChanged -= OnIntentChanged;
        character.OnIntentChanged += OnIntentChanged;

        character.OnDamagePreviewChanged -= OnDamagePreviewChanged;
        character.OnDamagePreviewChanged += OnDamagePreviewChanged;

        character.OnActionTelegraphStarted -= OnActionTelegraphStarted;
        character.OnActionTelegraphStarted += OnActionTelegraphStarted;

        character.OnActionTelegraphCanceled -= OnActionTelegraphCanceled;
        character.OnActionTelegraphCanceled += OnActionTelegraphCanceled;

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= OnEffectAdded;
            character.effectManager.OnEffectAdded += OnEffectAdded;

            character.effectManager.OnEffectStacked -= OnEffectStacked;
            character.effectManager.OnEffectStacked += OnEffectStacked;

            character.effectManager.OnEffectRemoved -= OnEffectRemoved;
            character.effectManager.OnEffectRemoved += OnEffectRemoved;

            character.effectManager.OnEffectDurationChanged -= OnEffectDurationChanged;
            character.effectManager.OnEffectDurationChanged += OnEffectDurationChanged;
        }

        if (!_isEventBusRegistered && character.eventBus != null)
        {
            character.eventBus.Add<IOnBattleStart>(this);
            character.eventBus.Add<IOnBattleEnd>(this);
            _isEventBusRegistered = true;
        }

        EnsureHitFeedbackBound();
    }

    private void UnregisterEvents()
    {
        if (character == null) return;

        character.OnCharacterHealthChanged -= OnHealthChanged;
        character.OnCharacterShieldChanged -= OnShieldChanged;
        character.OnCharacterStaminaChanged -= OnStaminaChanged;
        character.OnCharacterDied -= OnCharacterDied;
        character.OnCharacterJoinedBattle -= OnJoinedBattle;
        character.OnCharacterLeftBattle -= OnLeftBattle;
        character.OnIntentChanged -= OnIntentChanged;
        character.OnDamagePreviewChanged -= OnDamagePreviewChanged;
        character.OnActionTelegraphStarted -= OnActionTelegraphStarted;
        character.OnActionTelegraphCanceled -= OnActionTelegraphCanceled;

        if (character.effectManager != null)
        {
            character.effectManager.OnEffectAdded -= OnEffectAdded;
            character.effectManager.OnEffectStacked -= OnEffectStacked;
            character.effectManager.OnEffectRemoved -= OnEffectRemoved;
            character.effectManager.OnEffectDurationChanged -= OnEffectDurationChanged;
        }

        if (_isEventBusRegistered && character.eventBus != null)
        {
            character.eventBus.Remove<IOnBattleStart>(this);
            character.eventBus.Remove<IOnBattleEnd>(this);
            _isEventBusRegistered = false;
        }

        if (_hitFeedback != null)
        {
            _hitFeedback.OnHitFlashEnded -= HandleHitFlashEnded;
        }
    }

    #endregion

    #region Model Event Handlers

    private void OnHealthChanged(Character c)
    {
        if (!_isBattleActive || statusBarUI == null || c == null) return;
        float maxHp = (c.curCharacterStat != null && c.curCharacterStat.maxHealth > 0f)
            ? c.curCharacterStat.maxHealth
            : Mathf.Max(1f, c.curHealth);

        statusBarUI.UpdateHealth(c.curHealth, maxHp, c.shield);
    }

    private void OnShieldChanged(Character c)
    {
        if (!_isBattleActive || statusBarUI == null || c == null) return;
        float maxHp = (c.curCharacterStat != null && c.curCharacterStat.maxHealth > 0f)
            ? c.curCharacterStat.maxHealth
            : Mathf.Max(1f, c.curHealth);

        statusBarUI.UpdateHealth(c.curHealth, maxHp, c.shield);
    }

    private void OnStaminaChanged(Character c)
    {
        if (!_isBattleActive || statusBarUI == null || c == null) return;
        float maxStamina = (c.curCharacterStat != null && c.curCharacterStat.maxStamina > 0f)
            ? c.curCharacterStat.maxStamina
            : Mathf.Max(1f, c.curStamina);

        statusBarUI.UpdateStamina(c.curStamina, maxStamina, c.staminaChargeProgress);
    }

    private void OnCharacterDied(Character c)
    {
        HideUI();
    }

    private void OnJoinedBattle(Character c)
    {
        ShowUI();
    }

    private void OnLeftBattle(Character c)
    {
        HideUI();
    }

    private void OnIntentChanged(EnemyIntentInfo intent)
    {
        if (!_isBattleActive || character == null || character.isDead) return;

        if (intentUI == null && !_viewRequestExhausted && character.faction == CharacterFaction.Enemy && UIManager.instance != null)
        {
            RequestViewsFromUIManager();
        }

        if (intentUI != null)
        {
            intentUI.SetIntent(intent);
            if (intent.isValid && intent.intentType != EnemyIntentType.None)
            {
                intentUI.Show();
            }
            else
            {
                intentUI.Hide();
            }
        }
    }

    private void OnActionTelegraphStarted(Character c, float durationSeconds)
    {
        if (!_isBattleActive || character == null || character.isDead || intentUI == null)
        {
            return;
        }

        if (character.CurrentIntent.isValid && character.CurrentIntent.intentType != EnemyIntentType.None)
        {
            intentUI.PlayTelegraph(durationSeconds);
        }
    }

    private void OnActionTelegraphCanceled(Character c)
    {
        if (intentUI != null)
        {
            intentUI.StopTelegraph(restoreVisuals: true);
        }
    }

    private void OnDamagePreviewChanged(DamagePreviewInfo preview)
    {
        if (!_isBattleActive || character == null || character.isDead)
        {
            _hasDamagePreview = false;
            if (statusBarUI != null)
            {
                statusBarUI.ClearDamagePreview();
            }
            ApplyWorldUIHighlightPresentation();
            return;
        }

        _hasDamagePreview = preview.isValid;
        if (statusBarUI != null)
        {
            statusBarUI.SetDamagePreview(in preview);
        }
        ApplyWorldUIHighlightPresentation();
    }

    private void OnEffectAdded(Effect effect)
    {
        if (!_isBattleActive) return;

        if (effectListUI != null)
        {
            effectListUI.AddEffect(effect);
        }
    }

    private void OnEffectStacked(Effect effect)
    {
        if (!_isBattleActive) return;

        if (effectListUI != null)
        {
            effectListUI.UpdateEffect(effect);
        }
    }

    private void OnEffectRemoved(Effect effect)
    {
        if (!_isBattleActive) return;

        if (effectListUI != null)
        {
            effectListUI.RemoveEffect(effect);
        }
    }

    private void OnEffectDurationChanged(Effect effect)
    {
        if (!_isBattleActive || effectListUI == null || effect == null) return;

        effectListUI.RefreshEffectDuration(effect);
    }

    #endregion

    #region Public Controls

    /// <summary>
    /// 모든 UI 상태(체력, 스태미나, 활성 이펙트 목록)를 모델 상태에 맞추어 즉시 동기화합니다.
    /// </summary>
    public void RefreshAll()
    {
        if (character == null) return;

        if (statusBarUI != null)
        {
            float maxHp = (character.curCharacterStat != null && character.curCharacterStat.maxHealth > 0f)
                ? character.curCharacterStat.maxHealth
                : Mathf.Max(1f, character.curHealth);
            statusBarUI.UpdateHealth(character.curHealth, maxHp, character.shield);

            float maxStamina = (character.curCharacterStat != null && character.curCharacterStat.maxStamina > 0f)
                ? character.curCharacterStat.maxStamina
                : Mathf.Max(1f, character.curStamina);
            statusBarUI.UpdateStamina(character.curStamina, maxStamina, character.staminaChargeProgress);
            statusBarUI.SetPreviewWorldOffsets(new Vector3(0f, 0.92f, 0f), intentOffset + new Vector3(0f, -0.34f, 0f));

            _hasDamagePreview = _isBattleActive && character.CurrentDamagePreview.isValid;
            if (_isBattleActive)
            {
                statusBarUI.SetDamagePreview(character.CurrentDamagePreview);
            }
            else
            {
                statusBarUI.ClearDamagePreview();
            }
        }

        if (effectListUI != null)
        {
            effectListUI.ClearAll();
            if (character.effectManager != null)
            {
                var effects = character.effectManager.GetEffects();
                if (effects != null)
                {
                    for (int i = 0; i < effects.Count; i++)
                    {
                        effectListUI.AddEffect(effects[i]);
                    }
                }
            }
            effectListUI.SyncUnitTags(character.AttachedUnitTags);
        }

        if (intentUI != null)
        {
            intentUI.SetIntent(character.CurrentIntent);
            if (_isBattleActive && character.CurrentIntent.isValid && character.CurrentIntent.intentType != EnemyIntentType.None)
            {
                intentUI.Show();
            }
            else
            {
                intentUI.Hide();
            }
        }
    }

    #region Battle Lifecycle Events

    public void OnBattleStart()
    {
        ShowUI();
    }

    public void OnBattleEnd()
    {
        HideUI();
    }

    #endregion

    public void ShowUI()
    {
        _isBattleActive = true;
        DetachStaleViewsIfNeeded();
        bool missingIntentView = character != null && character.faction == CharacterFaction.Enemy && intentUI == null;
        if (!_viewRequestExhausted && (statusBarUI == null || effectListUI == null || missingIntentView) && UIManager.instance != null)
        {
            RequestViewsFromUIManager();
        }
        if (statusBarUI != null) statusBarUI.Show();
        if (effectListUI != null) effectListUI.Show();
        RefreshAll();
    }

    public void HideUI()
    {
        _isBattleActive = false;
        _hasDamagePreview = false;
        SetTimelineHighlight(false);
        SetTargetingHighlight(false);
        if (statusBarUI != null) statusBarUI.Hide();
        if (effectListUI != null) effectListUI.Hide();
        if (intentUI != null)
        {
            intentUI.StopTelegraph(restoreVisuals: true);
            intentUI.Hide();
        }
    }

    /// <summary>
    /// 호버·타임라인 강조 시 해당 유닛의 월드 UI만 좌표 이동 없이 최상단 형제 순서(SetAsLastSibling)로 올리고 상태바를 소폭 강조합니다.
    /// </summary>
    public void SetTimelineHighlight(bool highlighted)
    {
        _isTimelineHighlighted = highlighted;
        ApplyWorldUIHighlightPresentation();
    }

    /// <summary>
    /// 카드 타깃팅 모드에서 피격·적용 예정 유닛의 3D 모델 MaterialPropertyBlock 틴트/발광, 바닥 링 및 월드 UI 강조를 설정합니다.
    /// </summary>
    public void SetTargetingHighlight(bool highlighted)
    {
        _isTargetingHighlighted = highlighted;
        ApplyWorldUIHighlightPresentation();

        if (targetingHighlightRingObj != null)
        {
            targetingHighlightRingObj.SetActive(highlighted);
        }

        bool hitFlashActive = IsHitFlashActive();

        if (highlighted)
        {
            EnsureHighlightCache();
            _targetingHighlighter.SetRenderers(_cachedRenderers);
            _targetingHighlighter.BeginPulse(IsHostileAppearance()
                ? RendererPulseHighlighter.PulseColorProfile.HostileTarget
                : RendererPulseHighlighter.PulseColorProfile.FriendlyTarget,
                applyImmediately: !hitFlashActive);
        }
        else
        {
            _targetingHighlighter.Clear(resetPropertyBlock: !hitFlashActive);
        }
    }

    /// <summary>
    /// 타임라인 호버 강조와 카드 타깃팅 피격 강조를 병합하여 월드 UI 깊이/오버레이 레이어, 형제 순서와 상태바 스케일을 갱신합니다.
    /// 적 캐릭터의 상태바/이펙트 목록은 평소 3D 깊이 테스트를 적용해 앞쪽 플레이어를 가리지 않으며, 호버·강조 시에만 Overlay로 통과 표시합니다.
    /// </summary>
    private void ApplyWorldUIHighlightPresentation()
    {
        bool anyHighlight = _isTimelineHighlighted || _isTargetingHighlighted || _hasDamagePreview;
        bool isEnemy = character != null && character.faction == CharacterFaction.Enemy;
        bool useOverlay = !isEnemy || anyHighlight;

        if (UIManager.instance != null)
        {
            if (effectListUI != null)
            {
                UIManager.instance.SetWorldUIOverlay(effectListUI, useOverlay);
                UIManager.instance.SetWorldUIHighlighted(effectListUI, anyHighlight);
            }
            if (statusBarUI != null)
            {
                UIManager.instance.SetWorldUIOverlay(statusBarUI, useOverlay);
                UIManager.instance.SetWorldUIHighlighted(statusBarUI, anyHighlight);
            }
            if (intentUI != null)
            {
                UIManager.instance.SetWorldUIHighlighted(intentUI, anyHighlight);
            }
        }

        if (anyHighlight)
        {
            if (effectListUI != null)
            {
                effectListUI.transform.SetAsLastSibling();
            }
            if (statusBarUI != null)
            {
                statusBarUI.transform.SetAsLastSibling();
                statusBarUI.transform.localScale = new Vector3(1.12f, 1.12f, 1.12f);
            }
            if (intentUI != null)
            {
                intentUI.transform.SetAsLastSibling();
            }
        }
        else
        {
            if (statusBarUI != null)
            {
                statusBarUI.transform.localScale = Vector3.one;
            }
        }
    }

    /// <summary>
    /// WorldUI 레이어 및 링 오브젝트를 제외한 캐릭터 3D 렌더러 배열을 1회 캐싱합니다.
    /// </summary>
    private void EnsureHighlightCache()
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
            if (IsHighlightTargetRenderer(allRenderers[i], worldUiLayer))
            {
                validCount++;
            }
        }

        _cachedRenderers = new Renderer[validCount];
        int writeIdx = 0;
        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (IsHighlightTargetRenderer(r, worldUiLayer))
            {
                _cachedRenderers[writeIdx++] = r;
            }
        }
    }

    private bool IsHighlightTargetRenderer(Renderer r, int worldUiLayer)
    {
        if (r == null) return false;
        if (worldUiLayer >= 0 && r.gameObject.layer == worldUiLayer) return false;
        if (targetingHighlightRingObj != null && (r.gameObject == targetingHighlightRingObj || r.transform.IsChildOf(targetingHighlightRingObj.transform))) return false;
        return true;
    }

    private bool _hasSearchedHitFeedback;

    private void EnsureHitFeedbackBound()
    {
        if (!_hasSearchedHitFeedback)
        {
            _hasSearchedHitFeedback = true;
            if (_hitFeedback == null)
            {
                _hitFeedback = GetComponent<CharacterHitFeedback>();
            }
        }

        if (_hitFeedback != null)
        {
            if (targetingHighlightRingObj != null)
            {
                _hitFeedback.SetExcludedRendererRoot(targetingHighlightRingObj);
            }

            _hitFeedback.OnHitFlashEnded -= HandleHitFlashEnded;
            _hitFeedback.OnHitFlashEnded += HandleHitFlashEnded;
        }
    }

    private bool IsHitFlashActive()
    {
        EnsureHitFeedbackBound();
        return _hitFeedback != null && _hitFeedback.IsFlashActive;
    }

    private void HandleHitFlashEnded(CharacterHitFeedback feedback)
    {
        if (!_isTargetingHighlighted || !isActiveAndEnabled)
        {
            return;
        }

        EnsureHighlightCache();
        _targetingHighlighter.SetRenderers(_cachedRenderers);
        _targetingHighlighter.Reapply();
    }

    /// <summary>
    /// 플레이어 기준으로 이 캐릭터가 적대 진영인지 아군/플레이어 진영인지 판별합니다.
    /// </summary>
    private bool IsHostileAppearance()
    {
        if (character == null) return true;

        if (RunManager.instance != null &&
            RunManager.instance.playerBattleController != null &&
            RunManager.instance.playerBattleController.controlledCharacter != null)
        {
            Character playerChar = RunManager.instance.playerBattleController.controlledCharacter;
            if (!ReferenceEquals(playerChar, character))
            {
                return playerChar.IsHostileTo(character);
            }
            return false;
        }

        return character.faction == CharacterFaction.Enemy;
    }

    #endregion

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Vector3 basePos = transform.position;
        Vector3 statusPos = basePos + statusBarOffset;
        Vector3 effectPos = basePos + effectListOffset;

        // 1. 상태바 (체력/스태미나 바) 프리뷰
        // 캐릭터 중심 -> 상태바 연결선
        Gizmos.color = new Color(0.2f, 0.8f, 0.2f, 0.7f);
        Gizmos.DrawLine(basePos, statusPos);

        // 체력바 형태의 와이어 박스 (가로 1.2, 세로 0.2, 두께 0.05)
        Gizmos.DrawWireCube(statusPos, new Vector3(1.2f, 0.2f, 0.05f));
        // 내부 반투명 채우기
        Gizmos.color = new Color(0.2f, 0.8f, 0.2f, 0.2f);
        Gizmos.DrawCube(statusPos, new Vector3(1.2f, 0.2f, 0.05f));

        // 2. 이펙트 리스트 (버프/디버프 아이콘 슬롯) 프리뷰
        // 상태바 -> 이펙트 리스트 연결선
        Gizmos.color = new Color(1f, 0.6f, 0f, 0.7f);
        Gizmos.DrawLine(statusPos, effectPos);

        // 버프 아이콘 슬롯 형태 (작은 구체 3개로 슬롯 느낌 표현)
        Gizmos.DrawWireSphere(effectPos + Vector3.left * 0.25f, 0.1f);
        Gizmos.DrawWireSphere(effectPos, 0.1f);
        Gizmos.DrawWireSphere(effectPos + Vector3.right * 0.25f, 0.1f);

        // 3. 씬 뷰 텍스트 라벨 표시
        GUIStyle labelStyle = new GUIStyle();
        labelStyle.normal.textColor = Color.white;
        labelStyle.fontSize = 11;
        labelStyle.fontStyle = FontStyle.Bold;
        labelStyle.alignment = TextAnchor.MiddleCenter;

        UnityEditor.Handles.Label(statusPos + Vector3.up * 0.18f, "Status Bar", labelStyle);
        UnityEditor.Handles.Label(effectPos + Vector3.up * 0.18f, "Effect List", labelStyle);
    }
#endif
}
