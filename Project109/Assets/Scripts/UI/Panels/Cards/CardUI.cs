using CardTypes;
using GameItem.Types;
using LitMotion;
using LitMotion.Extensions;
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class CardUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [SerializeField] private CardData cardData;
    private Card cardInstance;

    public TextMeshProUGUI cardName;
    public TextMeshProUGUI cardDescription;
    public TextMeshProUGUI useStamina;

    public Image cardImage;  //카드 데이터에 맞는 이미지

    public GameObject selectHighlightObject;    //선택을 알려주는 하이라이트 UI

    public EffectAreaCheckButton effectAreaCheckButton; //공격 범위 확인용 버튼

    public UnityEvent OnCardClick = new UnityEvent();  //클릭 시 호출될 이벤트(다양한 변수들도 쉽게 호출하기 위해 UnityEvent 사용)

    public bool bIsCardHighlight;
    public bool bShowEffectAreaUI;

    [Header("Zoom Settings")]
    public bool enableZoom = false;
    public float zoomScale = 1.1f;
    public float zoomYOffset = 90f;
    [SerializeField] private float hoverMotionDuration = 0.12f;
    [SerializeField] private Ease hoverMotionEase = Ease.OutCubic;

    [Header("Play Gesture Settings")]
    public bool usePlayGesture = false;
    public float playDragThresholdY = 140f;
    public float doubleClickInterval = 0.32f;

    [Header("Playability & Hotkey Visuals")]
    [SerializeField] private GameObject playableGlowObject;
    [SerializeField] private Image dimOverlayImage;
    [SerializeField] private GameObject hotkeyHintBadgeObject;
    [SerializeField] private TextMeshProUGUI hotkeyHintText;
    [SerializeField] private RectTransform staminaBackgroundRect;
    [SerializeField] private Color playableGlowColor = new Color(0.35f, 0.88f, 1f, 0.65f);
    [SerializeField] private float playableGlowThickness = 5.5f;
    [SerializeField] private Color insufficientStaminaColor = new Color(1f, 0.34f, 0.32f, 1f);
    [SerializeField] private Color unplayableDimColor = new Color(0.05f, 0.06f, 0.09f, 0.48f);
    [SerializeField] private Color insufficientStaminaDimColor = new Color(0.05f, 0.06f, 0.09f, 0.32f);

    private Vector3 originalScale = Vector3.one;
    private Vector3 originalPosition;
    private int originalSiblingIndex;
    private bool isZoomed = false;

    // 손패 레이아웃 및 상태 동기화 필드
    private RectTransform _rectTransform;
    private CanvasGroup _canvasGroup;
    private readonly List<Graphic> _raycastGraphics = new List<Graphic>();
    private bool _componentsCached = false;

    private bool _isInteractable = true;
    private bool _isEntering = false;
    private bool _isDiscarding = false;
    private bool _isCasting = false;
    private bool _hasHandSlot = false;
    private Vector2 _baseAnchoredPosition;
    private Vector3 _baseScale = Vector3.one;
    private int _baseSiblingIndex = 0;

    private MotionHandle _hoverPosHandle;
    private MotionHandle _hoverScaleHandle;
    private bool _isShowingTooltip = false;
    private bool _isShowingTimelinePreview = false;
    private bool _isShowingImmediateDamagePreview = false;

    private bool _isDragging = false;
    private bool _dragCanceled = false;
    private bool _isDragCancelSubscribed = false;
    private float _lastClickUnscaledTime = -10f;
    private Canvas _cachedRootCanvas;
    private Graphic _hoverRaycastGraphic;
    private Vector4 _originalHoverRaycastPadding;
    private bool _hasHoverRaycastPaddingApplied = false;

    private CardPlayabilityVisualState _playabilityVisualState = CardPlayabilityVisualState.Default;
    private Color _defaultStaminaTextColor = Color.white;
    private bool _hasDefaultStaminaTextColor = false;
    private Sprite _defaultCardSprite;
    private bool _hasDefaultCardSprite = false;
    private bool _isKeyboardSelected = false;
    private bool _hasAppliedHotkeyBadgeLayout = false;

    public CardPlayabilityVisualState CurrentPlayabilityVisualState => _playabilityVisualState;
    public bool IsPlayableGlowActive => playableGlowObject != null && playableGlowObject.activeSelf;
    public bool IsDimOverlayActive => dimOverlayImage != null && dimOverlayImage.gameObject.activeSelf;
    public string CurrentHotkeyHintText => (hotkeyHintBadgeObject != null && hotkeyHintBadgeObject.activeSelf && hotkeyHintText != null) ? hotkeyHintText.text : string.Empty;
    public bool IsKeyboardSelected => _isKeyboardSelected;

    private const float HoverRaycastBottomMargin = 12f;
    private const float DefaultZoomScale = 1.1f;
    private const float DefaultZoomYOffset = 90f;
    private const float DefaultPlayDragThresholdY = 140f;

    private static readonly Vector2 DefaultCardSize = new Vector2(185f, 325f);
    private static readonly Vector2 CenterAnchorPivot = new Vector2(0.5f, 0.5f);
    private static readonly List<CardUI> _activeDraggingCards = new List<CardUI>();
    private static int _activeCardDragCount = 0;
    private static CardUI _activeEffectAreaPreviewOwner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _activeDraggingCards.Clear();
        _activeCardDragCount = 0;
        _activeEffectAreaPreviewOwner = null;
    }

    /// <summary>
    /// 현재 드래그 중인 카드 UI가 하나 이상 존재하는지 여부입니다.
    /// </summary>
    public static bool IsAnyCardDragging
    {
        get
        {
            PruneDeadDraggingCards();
            return _activeCardDragCount > 0;
        }
    }

    /// <summary>
    /// 카드 호버 줌이 시작될 때 외부 레이아웃 트윈과의 충돌을 막기 위해 호출되는 이벤트입니다.
    /// </summary>
    public event Action<CardUI> OnHoverZoomStarted;

    /// <summary>
    /// 카드 호버 줌이 종료될 때 손패 렌더링 순서 정규화를 위해 호출되는 이벤트입니다.
    /// </summary>
    public event Action<CardUI> OnHoverZoomEnded;

    public bool IsInteractable => _isInteractable;
    public bool IsZoomed => isZoomed;
    public bool IsEntering => _isEntering;
    public bool IsDiscarding => _isDiscarding;
    public bool IsCasting => _isCasting;
    public bool IsDragging => _isDragging;

    public CanvasGroup CachedCanvasGroup
    {
        get
        {
            EnsureCachedComponents();
            return _canvasGroup;
        }
    }

    public float CurrentAlpha
    {
        get
        {
            EnsureCachedComponents();
            return _canvasGroup != null ? _canvasGroup.alpha : 1f;
        }
    }

    /// <summary>
    /// 카드 UI의 CanvasGroup 알파를 안전하게 갱신합니다. (시전 페이드 트윈·풀 초기화 공용)
    /// </summary>
    public void SetCanvasGroupAlpha(float alpha)
    {
        EnsureCachedComponents();
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = Mathf.Clamp01(alpha);
        }
    }

    private static void PruneDeadDraggingCards()
    {
        if (_activeDraggingCards.Count == 0)
        {
            _activeCardDragCount = 0;
            return;
        }

        for (int i = _activeDraggingCards.Count - 1; i >= 0; i--)
        {
            CardUI card = _activeDraggingCards[i];
            if (card == null)
            {
                if (!ReferenceEquals(card, null))
                {
                    UIDragInputGuard.EndDrag(card);
                }
                _activeDraggingCards.RemoveAt(i);
            }
        }

        _activeCardDragCount = _activeDraggingCards.Count;
    }

    /// <summary>
    /// 카드의 드래그 상태와 전역 UI 드래그 가드 카운터를 멱등적으로 동기화합니다.
    /// </summary>
    private void SetDraggingState(bool dragging)
    {
        if (dragging)
        {
            if (this == null)
            {
                return;
            }

            _isDragging = true;
            PruneDeadDraggingCards();
            if (!_activeDraggingCards.Contains(this))
            {
                _activeDraggingCards.Add(this);
            }
            _activeCardDragCount = _activeDraggingCards.Count;
            UIDragInputGuard.BeginDrag(this);
            SubscribeDragCancelEvent();
            return;
        }

        _isDragging = false;
        UnsubscribeDragCancelEvent();
        if (this == null)
        {
            PruneDeadDraggingCards();
            UIDragInputGuard.EndDrag(this);
            return;
        }

        _activeDraggingCards.Remove(this);
        PruneDeadDraggingCards();
        _activeCardDragCount = _activeDraggingCards.Count;
        UIDragInputGuard.EndDrag(this);
    }

    private void SubscribeDragCancelEvent()
    {
        if (_isDragCancelSubscribed) return;

        // PlayMode에서는 지연 초기화를 허용하고, EditMode 단위 테스트에서는 테스트가 생성한 인스턴스가 있을 때만 구독하여 씬 오염 방지
        PlayerInputController input = Application.isPlaying
            ? PlayerInputController.instance
            : (PlayerInputController.HasInstance ? PlayerInputController.instance : null);
        if (input != null)
        {
            input.OnCancelEvent -= HandleDragCancelEvent;
            input.OnCancelEvent += HandleDragCancelEvent;
            _isDragCancelSubscribed = true;
        }
    }

    private void UnsubscribeDragCancelEvent()
    {
        if (!_isDragCancelSubscribed) return;

        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnCancelEvent -= HandleDragCancelEvent;
        }
        _isDragCancelSubscribed = false;
    }

    private void HandleDragCancelEvent()
    {
        if (!_isDragging || _dragCanceled) return;

        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.ConsumeCancel();
        }

        CancelDrag();
    }

    public RectTransform CachedRectTransform
    {
        get
        {
            EnsureCachedComponents();
            return _rectTransform;
        }
    }

    void Awake()
    {
        EnsureCachedComponents();

        if (selectHighlightObject != null)
        {
            selectHighlightObject.SetActive(false);
        }

        if (playableGlowObject != null)
        {
            playableGlowObject.SetActive(false);
        }
        if (dimOverlayImage != null)
        {
            dimOverlayImage.gameObject.SetActive(false);
        }
        if (hotkeyHintBadgeObject != null)
        {
            hotkeyHintBadgeObject.SetActive(false);
        }
    }

    private void OnEnable()
    {
        EnsureCachedComponents();

        if (!_isDiscarding)
        {
            ApplyRaycastInteractable(_isInteractable);
        }
    }

    private void OnDisable()
    {
        bool wasDragging = _isDragging;
        _isKeyboardSelected = false;
        SetDraggingState(false);
        _dragCanceled = false;
        _lastClickUnscaledTime = -10f;

        HideCardKeywordTooltips();
        ClearTimelineCardPreview();
        bool hadActiveHoverMotion = _hoverPosHandle.IsActive() || _hoverScaleHandle.IsActive();
        CancelHoverMotions();
        ApplyHoverRaycastBridge(false);

        if (bIsCardHighlight)
        {
            OffSelectHighlight();
        }

        if (bShowEffectAreaUI)
        {
            ClearCardHoverEffectAreaAndRestoreMoveRange();
        }

        if (!_isDiscarding && (isZoomed || wasDragging || hadActiveHoverMotion))
        {
            isZoomed = false;
            RestoreRestingTransformImmediate();
        }
        else
        {
            isZoomed = false;
        }

        if (_isCasting)
        {
            _isCasting = false;
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = 1f;
            }
        }
    }

    private void Update()
    {
        if (!_isDragging || _dragCanceled) return;

        // 우클릭 드래그 취소 (ESC 취소는 PlayerInputController.OnCancelEvent 단일 파이프라인으로 통합 처리)
        if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
        {
            CancelDrag();
        }
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(_activeEffectAreaPreviewOwner, this))
        {
            _activeEffectAreaPreviewOwner = null;
        }
        SetDraggingState(false);
        CancelHoverMotions();
        ApplyHoverRaycastBridge(false);
    }

    private void EnsureCachedComponents()
    {
        if (!_hasDefaultStaminaTextColor && useStamina != null)
        {
            _defaultStaminaTextColor = useStamina.color;
            _hasDefaultStaminaTextColor = true;
        }

        if (!_hasDefaultCardSprite && cardImage != null)
        {
            _defaultCardSprite = cardImage.sprite;
            _hasDefaultCardSprite = true;
        }

        if (_componentsCached) return;
        _componentsCached = true;

        _rectTransform = GetComponent<RectTransform>();
        _canvasGroup = GetComponent<CanvasGroup>();

        if (_canvasGroup == null)
        {
            Graphic[] graphics = GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null && graphics[i].raycastTarget)
                {
                    _raycastGraphics.Add(graphics[i]);
                }
            }
        }

        ResolveHoverRaycastGraphic();
    }

    private void ResolveHoverRaycastGraphic()
    {
        if (_hoverRaycastGraphic != null)
        {
            return;
        }

        Graphic rootGraphic = GetComponent<Graphic>();
        if (rootGraphic != null && rootGraphic.raycastTarget)
        {
            _hoverRaycastGraphic = rootGraphic;
            _originalHoverRaycastPadding = rootGraphic.raycastPadding;
            return;
        }

        Graphic[] childGraphics = GetComponentsInChildren<Graphic>(true);
        Graphic fallbackBest = null;
        float bestArea = -1f;

        for (int i = 0; i < childGraphics.Length; i++)
        {
            Graphic g = childGraphics[i];
            if (g == null || !g.raycastTarget)
            {
                continue;
            }

            if (g is Image && string.Equals(g.gameObject.name, "Background", StringComparison.Ordinal))
            {
                _hoverRaycastGraphic = g;
                _originalHoverRaycastPadding = g.raycastPadding;
                return;
            }

            RectTransform rt = g.rectTransform;
            float area = rt != null ? Mathf.Abs(rt.rect.width * rt.rect.height) : 0f;
            if (fallbackBest == null || area > bestArea)
            {
                fallbackBest = g;
                bestArea = area;
            }
        }

        if (fallbackBest != null)
        {
            _hoverRaycastGraphic = fallbackBest;
            _originalHoverRaycastPadding = fallbackBest.raycastPadding;
        }
    }

    private void ApplyHoverRaycastBridge(bool enable)
    {
        if (enable && zoomYOffset > 0f)
        {
            EnsureCachedComponents();
            if (_hoverRaycastGraphic == null)
            {
                return;
            }

            if (!_hasHoverRaycastPaddingApplied)
            {
                _originalHoverRaycastPadding = _hoverRaycastGraphic.raycastPadding;
            }

            float downwardExtension = (zoomYOffset / Mathf.Max(0.1f, zoomScale)) + HoverRaycastBottomMargin;
            _hoverRaycastGraphic.raycastPadding = new Vector4(
                _originalHoverRaycastPadding.x,
                _originalHoverRaycastPadding.y - downwardExtension,
                _originalHoverRaycastPadding.z,
                _originalHoverRaycastPadding.w);
            _hasHoverRaycastPaddingApplied = true;
            return;
        }

        if (_hasHoverRaycastPaddingApplied && _hoverRaycastGraphic != null)
        {
            _hoverRaycastGraphic.raycastPadding = _originalHoverRaycastPadding;
        }
        _hasHoverRaycastPaddingApplied = false;
    }

    private void ApplyRaycastInteractable(bool interactable)
    {
        EnsureCachedComponents();

        if (_canvasGroup != null)
        {
            _canvasGroup.blocksRaycasts = interactable;
        }
        else
        {
            for (int i = 0; i < _raycastGraphics.Count; i++)
            {
                if (_raycastGraphics[i] != null)
                {
                    _raycastGraphics[i].raycastTarget = interactable;
                }
            }
        }
    }

    /// <summary>
    /// 카드의 포인터 입력/레이캐스트 상호작용 가능 여부를 설정합니다.
    /// CanvasGroup이 없을 경우 초기 RaycastTarget 그래픽 목록으로 안전하게 폴백합니다.
    /// </summary>
    public void SetInteractable(bool interactable)
    {
        _isInteractable = interactable;
        ApplyRaycastInteractable(interactable);

        if (!interactable)
        {
            _isKeyboardSelected = false;
            bool wasDragging = _isDragging;
            SetDraggingState(false);
            _dragCanceled = false;
            _lastClickUnscaledTime = -10f;

            HideCardKeywordTooltips();
            ClearTimelineCardPreview();
            CancelHoverMotions();
            ApplyHoverRaycastBridge(false);

            if (bIsCardHighlight)
            {
                OffSelectHighlight();
            }

            if (isZoomed || wasDragging || ReferenceEquals(_activeEffectAreaPreviewOwner, this))
            {
                if (bShowEffectAreaUI || ReferenceEquals(_activeEffectAreaPreviewOwner, this))
                {
                    ClearCardHoverEffectAreaAndRestoreMoveRange();
                }

                if (isZoomed || wasDragging)
                {
                    isZoomed = false;
                    if (!_isDiscarding)
                    {
                        RestoreRestingTransformImmediate();
                    }
                }
            }
        }
    }

    /// <summary>
    /// 드로우 진입 애니메이션 중 여부를 설정합니다. 진입 중에는 호버 줌이 무시됩니다.
    /// </summary>
    public void SetEntering(bool entering)
    {
        _isEntering = entering;
        if (entering)
        {
            CancelHoverMotions();
            ApplyHoverRaycastBridge(false);
            isZoomed = false;
            SetDraggingState(false);
            _dragCanceled = false;
            _lastClickUnscaledTime = -10f;
        }
    }

    /// <summary>
    /// 버림/사용 연출 중 여부를 설정합니다. 버림 상태에서는 즉시 상호작용과 호버가 차단됩니다.
    /// </summary>
    public void SetDiscarding(bool discarding)
    {
        _isDiscarding = discarding;
        if (discarding)
        {
            // bShowEffectAreaUI 플래그 해제 전 전장 공격 범위 타일 정리 및 이동 범위 복원 선행 평가
            if (bShowEffectAreaUI || ReferenceEquals(_activeEffectAreaPreviewOwner, this))
            {
                ClearCardHoverEffectAreaAndRestoreMoveRange();
            }

            _isKeyboardSelected = false;
            _isEntering = false;
            SetDraggingState(false);
            _dragCanceled = false;
            _lastClickUnscaledTime = -10f;
            ApplyHoverRaycastBridge(false);
            SetInteractable(false);
        }
    }

    /// <summary>
    /// 손패 카드 시전(상향 튕김·페이드 소멸) 연출 중 여부를 설정합니다.
    /// 시전 연출 진입 즉시 입력 차단(SetDiscarding(true))을 적용하여 다음 입력과 충돌하지 않습니다.
    /// </summary>
    public void SetCasting(bool casting)
    {
        _isCasting = casting;
        if (casting)
        {
            SetDiscarding(true);
        }
    }

    /// <summary>
    /// 손패 레이아웃에서의 기준 슬롯 위치, 스케일, 형제 순서를 동기화합니다.
    /// 호버 중일 경우 새로운 슬롯 기준점에 맞춰 호버 목표 위치를 부드럽게 보정합니다.
    /// </summary>
    public void SetHandSlot(Vector2 baseAnchoredPosition, Vector3 baseScale, int baseSiblingIndex)
    {
        _hasHandSlot = true;
        _baseAnchoredPosition = baseAnchoredPosition;
        _baseScale = baseScale;
        _baseSiblingIndex = baseSiblingIndex;

        originalPosition = baseAnchoredPosition;
        originalScale = baseScale;
        originalSiblingIndex = baseSiblingIndex;

        if (!_isDragging && isZoomed && enableZoom && _isInteractable && !_isDiscarding)
        {
            PlayHoverZoomMotion(true);
        }
    }

    /// <summary>
    /// 오브젝트 풀 재사용 또는 반납 전 카드 UI의 트윈 핸들, 상호작용, 변형 상태를 초기화합니다.
    /// </summary>
    public void ResetForPool()
    {
        EnsureCachedComponents();

        // bShowEffectAreaUI 플래그를 내리기 전에 전장 공격 범위 타일을 먼저 정리하고 필요 시 이동 범위를 복원
        if (bShowEffectAreaUI || ReferenceEquals(_activeEffectAreaPreviewOwner, this))
        {
            ClearCardHoverEffectAreaAndRestoreMoveRange();
        }

        HideCardKeywordTooltips();
        ClearTimelineCardPreview();
        CancelHoverMotions();
        ApplyHoverRaycastBridge(false);

        // 단일 진입점만으로 클릭 리스너와 호버 줌 델리게이트를 완전히 정리
        if (OnCardClick != null)
        {
            OnCardClick.RemoveAllListeners();
        }
        OnHoverZoomStarted = null;
        OnHoverZoomEnded = null;

        cardInstance = null;
        cardData = null;

        if (cardImage != null && _hasDefaultCardSprite)
        {
            cardImage.sprite = _defaultCardSprite;
        }

        enableZoom = false;
        zoomScale = DefaultZoomScale;
        zoomYOffset = DefaultZoomYOffset;
        playDragThresholdY = DefaultPlayDragThresholdY;
        bIsCardHighlight = false;
        bShowEffectAreaUI = false;
        usePlayGesture = false;
        isZoomed = false;
        _isEntering = false;
        _isDiscarding = false;
        _isCasting = false;
        _hasHandSlot = false;
        SetDraggingState(false);
        _dragCanceled = false;
        _lastClickUnscaledTime = -10f;
        _cachedRootCanvas = null;

        _baseAnchoredPosition = Vector2.zero;
        _baseScale = Vector3.one;
        _baseSiblingIndex = 0;

        originalPosition = Vector3.zero;
        originalScale = Vector3.one;
        originalSiblingIndex = 0;

        OffSelectHighlight();
        _isKeyboardSelected = false;
        SetPlayabilityVisualState(CardPlayabilityVisualState.Default);
        SetHotkeyHint(null);
        SetInteractable(true);

        EnsureCachedComponents();
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = 1f;
        }
        if (_rectTransform != null)
        {
            // 도감/보상 등의 LayoutGroup이 변경한 좌상단 앵커를 중앙 앵커 규격으로 복원
            _rectTransform.anchorMin = CenterAnchorPivot;
            _rectTransform.anchorMax = CenterAnchorPivot;
            _rectTransform.pivot = CenterAnchorPivot;
            _rectTransform.sizeDelta = DefaultCardSize;
            _rectTransform.anchoredPosition = Vector2.zero;
        }

        transform.localScale = Vector3.one;
        transform.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// 외부 레이아웃 전환(타깃팅, 다른 카드 호버 전환 등) 시 호버 확대 상태와 Raycast 브리지를 즉시 또는 트윈으로 해제합니다.
    /// </summary>
    public void ForceExitHoverZoom(bool immediate = false)
    {
        if (!isZoomed && !_hasHoverRaycastPaddingApplied)
        {
            return;
        }

        isZoomed = false;
        ApplyHoverRaycastBridge(false);
        HideCardKeywordTooltips();
        ClearTimelineCardPreview();

        if (bIsCardHighlight)
        {
            OffSelectHighlight();
        }

        if (immediate)
        {
            CancelHoverMotions();
            RestoreRestingTransformImmediate();
        }
        else
        {
            RestoreSiblingIndexSafely(_hasHandSlot ? _baseSiblingIndex : originalSiblingIndex);
            PlayHoverZoomMotion(false);
        }

        OnHoverZoomEnded?.Invoke(this);
    }

    /// <summary>
    /// 진행 중인 호버 확대/복귀 트윈 핸들을 즉시 취소합니다.
    /// </summary>
    public void CancelHoverMotions()
    {
        if (_hoverPosHandle.IsActive())
        {
            _hoverPosHandle.TryCancel();
        }
        if (_hoverScaleHandle.IsActive())
        {
            _hoverScaleHandle.TryCancel();
        }
        _hoverPosHandle = MotionHandle.None;
        _hoverScaleHandle = MotionHandle.None;
    }

    private void PlayHoverZoomMotion(bool isZoomingIn)
    {
        EnsureCachedComponents();
        CancelHoverMotions();

        Vector2 basePos = _hasHandSlot ? _baseAnchoredPosition : (Vector2)originalPosition;
        Vector3 baseScale = _hasHandSlot ? _baseScale : originalScale;

        Vector2 targetPos = isZoomingIn ? basePos + new Vector2(0f, zoomYOffset) : basePos;
        Vector3 targetScale = isZoomingIn ? baseScale * zoomScale : baseScale;

        if (!Application.isPlaying || !gameObject.activeInHierarchy || hoverMotionDuration <= 0f)
        {
            transform.localScale = targetScale;
            if (_rectTransform != null)
            {
                _rectTransform.anchoredPosition = targetPos;
            }
            else
            {
                transform.localPosition = targetPos;
            }
            return;
        }

        if (_rectTransform != null)
        {
            _hoverPosHandle = LMotion.Create(_rectTransform.anchoredPosition, targetPos, hoverMotionDuration)
                .WithEase(hoverMotionEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAnchoredPosition(_rectTransform);
        }

        _hoverScaleHandle = LMotion.Create(transform.localScale, targetScale, hoverMotionDuration)
            .WithEase(hoverMotionEase)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToLocalScale(transform);
    }

    private void RestoreRestingTransformImmediate()
    {
        EnsureCachedComponents();
        transform.localRotation = Quaternion.identity;

        if (_hasHandSlot)
        {
            transform.localScale = _baseScale;
            if (_rectTransform != null)
            {
                _rectTransform.anchoredPosition = _baseAnchoredPosition;
            }
            RestoreSiblingIndexSafely(_baseSiblingIndex);
        }
        else if (enableZoom || usePlayGesture)
        {
            transform.localScale = originalScale;
            if (_rectTransform != null)
            {
                _rectTransform.anchoredPosition = originalPosition;
            }
            else
            {
                transform.localPosition = originalPosition;
            }
            RestoreSiblingIndexSafely(originalSiblingIndex);
        }
    }

    private void RestoreSiblingIndexSafely(int targetIndex)
    {
        if (transform.parent == null) return;
        int maxIndex = transform.parent.childCount - 1;
        if (maxIndex < 0) return;
        transform.SetSiblingIndex(Mathf.Clamp(targetIndex, 0, maxIndex));
    }

    public void UpdateCardData(CardData newCardData)
    {
        if (newCardData == null)
        {
            Debug.LogWarning("New Card Data is null!");
            return;
        }

        if (cardData != newCardData || cardInstance != null)
        {
            CancelHoverMotions();
            isZoomed = false;
            _isEntering = false;
            _isDiscarding = false;
            SetDraggingState(false);
            _dragCanceled = false;
            _lastClickUnscaledTime = -10f;
            SetInteractable(true);
        }

        cardData = newCardData;
        cardInstance = null;

        if (cardName != null)
        {
            cardName.text = cardData.cardName;
        }
        if (useStamina != null)
        {
            useStamina.text = cardData.stamina.ToString();
        }

        UpdateCardDescription();

        EnsureCachedComponents();
        if (cardImage != null)
        {
            cardImage.sprite = cardData.cardSprite != null ? cardData.cardSprite : _defaultCardSprite;
        }

        if (playableGlowObject != null)
        {
            playableGlowObject.SetActive(false);
        }
        if (dimOverlayImage != null)
        {
            dimOverlayImage.gameObject.SetActive(false);
        }
        if (hotkeyHintBadgeObject != null)
        {
            hotkeyHintBadgeObject.SetActive(false);
        }
    }

    public void UpdateCardInstance(Card newCardInstance)
    {
        if (newCardInstance == null)
        {
            Debug.LogWarning("New Card Instance is null!");
            return;
        }

        // 동일한 카드 인스턴스의 데이터만 갱신(손패 유지 카드)하는 경우가 아니라면 호버/상호작용 상태 초기화
        if (!ReferenceEquals(cardInstance, newCardInstance))
        {
            CancelHoverMotions();
            isZoomed = false;
            _isEntering = false;
            _isDiscarding = false;
            SetDraggingState(false);
            _dragCanceled = false;
            _lastClickUnscaledTime = -10f;
            SetInteractable(true);
        }

        cardInstance = newCardInstance;
        cardData = cardInstance.cardData;

        string displayName = cardInstance.GetDisplayName();
        if (cardName != null)
        {
            cardName.text = displayName;
        }
        if (useStamina != null)
        {
            useStamina.text = cardInstance.currentCost.ToString();
        }

        UpdateCardDescription();

        EnsureCachedComponents();
        if (cardImage != null)
        {
            cardImage.sprite = (cardData != null && cardData.cardSprite != null) ? cardData.cardSprite : _defaultCardSprite;
        }
    }

    public void UpgradeCard()
    {
        if (cardInstance != null)
        {
            UpdateCardInstance(cardInstance);
            return;
        }

        if (cardData != null)
        {
            UpdateCardData(cardData);
        }
    }

    public void UpdateCardDescription()
    {
        string rawDescription = string.Empty;
        if (cardInstance != null)
        {
            rawDescription = cardInstance.GetDescription();
        }
        else if (cardData != null)
        {
            rawDescription = ModObjectFactory.GetCardDescription(cardData);
        }
        string formattedDescription = TooltipManager.ReplaceKeywordsForDisplay(rawDescription);
        if (cardDescription != null)
        {
            cardDescription.SetText(formattedDescription);
        }
    }

    public CardData GetCardData()
    {
        return cardData;
    }

    public Card GetCardInstance()
    {
        return cardInstance;
    }

    public void OnSelectHighlight()
    {
        if (selectHighlightObject != null)
        {
            selectHighlightObject.SetActive(true);
        }
    }

    public void OffSelectHighlight()
    {
        if (selectHighlightObject != null)
        {
            selectHighlightObject.SetActive(false);
        }
    }

    /// <summary>
    /// 손패 카드의 실시간 시전 가능 상태(테두리 하이라이트, 딤, 코스트 색상)를 시각적으로 반영합니다.
    /// </summary>
    public void SetPlayabilityVisualState(CardPlayabilityVisualState state, bool isCostInsufficient = false)
    {
        EnsureCachedComponents();
        _playabilityVisualState = state;

        switch (state)
        {
            case CardPlayabilityVisualState.Playable:
                EnsurePlayableGlowObject();
                if (playableGlowObject != null) playableGlowObject.SetActive(true);
                if (dimOverlayImage != null) dimOverlayImage.gameObject.SetActive(false);
                if (useStamina != null) useStamina.color = _defaultStaminaTextColor;
                break;

            case CardPlayabilityVisualState.InsufficientStamina:
                if (playableGlowObject != null) playableGlowObject.SetActive(false);
                EnsureDimOverlayImage();
                if (dimOverlayImage != null)
                {
                    dimOverlayImage.color = insufficientStaminaDimColor;
                    dimOverlayImage.gameObject.SetActive(true);
                }
                if (useStamina != null) useStamina.color = insufficientStaminaColor;
                break;

            case CardPlayabilityVisualState.UnplayableCondition:
                if (playableGlowObject != null) playableGlowObject.SetActive(false);
                EnsureDimOverlayImage();
                if (dimOverlayImage != null)
                {
                    dimOverlayImage.color = unplayableDimColor;
                    dimOverlayImage.gameObject.SetActive(true);
                }
                if (useStamina != null)
                {
                    useStamina.color = isCostInsufficient ? insufficientStaminaColor : _defaultStaminaTextColor;
                }
                break;

            default:
                if (playableGlowObject != null) playableGlowObject.SetActive(false);
                if (dimOverlayImage != null) dimOverlayImage.gameObject.SetActive(false);
                if (useStamina != null) useStamina.color = _defaultStaminaTextColor;
                break;
        }
    }

    /// <summary>
    /// 손패 카드 좌상단 단축키 힌트 배지(예: "1"~"9")를 표시하거나 숨깁니다.
    /// </summary>
    public void SetHotkeyHint(string hintText)
    {
        if (string.IsNullOrEmpty(hintText))
        {
            if (hotkeyHintBadgeObject != null)
            {
                hotkeyHintBadgeObject.SetActive(false);
            }
            return;
        }

        EnsureHotkeyHintUI();
        if (hotkeyHintText != null)
        {
            hotkeyHintText.text = hintText;
        }
        if (hotkeyHintBadgeObject != null)
        {
            hotkeyHintBadgeObject.SetActive(true);
            hotkeyHintBadgeObject.transform.SetAsLastSibling();
        }
    }

    /// <summary>
    /// 키보드 단축키(1~9) 선택 상태에 따라 카드 하이라이트 및 확대 프리뷰를 동기화합니다.
    /// </summary>
    public void SetKeyboardSelected(bool selected)
    {
        if (_isKeyboardSelected == selected)
        {
            return;
        }

        _isKeyboardSelected = selected;

        if (selected)
        {
            OnSelectHighlight();
            if (enableZoom && _isInteractable && !_isEntering && !_isDiscarding && !_isDragging)
            {
                EnsureCachedComponents();
                OnHoverZoomStarted?.Invoke(this);
                if (!isZoomed)
                {
                    isZoomed = true;
                    if (_hasHandSlot)
                    {
                        originalScale = _baseScale;
                        originalPosition = _baseAnchoredPosition;
                        originalSiblingIndex = _baseSiblingIndex;
                    }
                    else
                    {
                        originalScale = transform.localScale;
                        originalPosition = _rectTransform != null ? (Vector3)_rectTransform.anchoredPosition : transform.localPosition;
                        originalSiblingIndex = transform.GetSiblingIndex();
                    }
                }
                transform.SetAsLastSibling();
                PlayHoverZoomMotion(true);
            }
            return;
        }

        OffSelectHighlight();
        if (enableZoom && isZoomed)
        {
            isZoomed = false;
            RestoreSiblingIndexSafely(_hasHandSlot ? _baseSiblingIndex : originalSiblingIndex);
            PlayHoverZoomMotion(false);
            OnHoverZoomEnded?.Invoke(this);
        }
    }

    private void EnsurePlayableGlowObject()
    {
        // playableGlowObject는 프리팹 [SerializeField]로 정적 바인딩됩니다.
    }

    private void EnsureDimOverlayImage()
    {
        if (dimOverlayImage != null)
        {
            dimOverlayImage.raycastTarget = false;
        }
    }

    private void EnsureHotkeyHintUI()
    {
        if (hotkeyHintBadgeObject == null)
        {
            return;
        }

        if (!_hasAppliedHotkeyBadgeLayout)
        {
            RectTransform badgeRect = hotkeyHintBadgeObject.GetComponent<RectTransform>();
            HotkeyHintSettings.ApplyCardHotkeyBadgeLayout(badgeRect, staminaBackgroundRect);
            _hasAppliedHotkeyBadgeLayout = true;
        }

        if (hotkeyHintText == null)
        {
            hotkeyHintText = hotkeyHintBadgeObject.GetComponentInChildren<TextMeshProUGUI>(true);
        }
    }

    private void ShowCardKeywordTooltips()
    {
        if (TooltipManager.Instance == null) return;

        CardData targetCardData = cardInstance != null ? cardInstance.cardData : cardData;
        string rawDescription = string.Empty;
        System.Collections.Generic.IReadOnlyList<EffectArea> effectAreaOverride = null;
        bool? isUnplayableOverride = null;
        int? minDistanceOverride = null;
        int? maxDistanceOverride = null;
        int? targetCountOverride = null;

        if (cardInstance != null)
        {
            rawDescription = cardInstance.GetDescription();
            effectAreaOverride = cardInstance.GetEffectiveEffectAreaList();
            isUnplayableOverride = cardInstance.IsUnplayable;
            minDistanceOverride = cardInstance.GetEffectiveMinDistance();
            maxDistanceOverride = cardInstance.GetEffectiveMaxDistance();
            targetCountOverride = cardInstance.GetEffectiveTargetCount();
        }
        else if (cardData != null)
        {
            rawDescription = ModObjectFactory.GetCardDescription(cardData);
            effectAreaOverride = cardData.additionalEffectAreaList;
        }

        if (targetCardData != null || !string.IsNullOrEmpty(rawDescription))
        {
            EnsureCachedComponents();
            TooltipManager.Instance.ShowCardTooltips(
                targetCardData,
                rawDescription,
                effectAreaOverride,
                isUnplayableOverride,
                _rectTransform,
                minDistanceOverride: minDistanceOverride,
                maxDistanceOverride: maxDistanceOverride,
                targetCountOverride: targetCountOverride);
            _isShowingTooltip = TooltipManager.Instance.gameObject.activeSelf;
        }
    }

    private void HideCardKeywordTooltips()
    {
        if (!_isShowingTooltip) return;
        _isShowingTooltip = false;

        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
    }

    private void ShowTimelineCardPreview()
    {
        if (!bShowEffectAreaUI || cardInstance == null)
        {
            return;
        }

        if (BattleTimelinePanel.Instance != null)
        {
            _isShowingTimelinePreview = true;
            BattleTimelinePanel.Instance.SetCardHoverPreview(cardInstance);
        }

        if (!IsPlayerTargetSelectionActive()
            && RunManager.instance != null
            && RunManager.instance.playerBattleController != null)
        {
            _isShowingImmediateDamagePreview = true;
            RunManager.instance.playerBattleController.PreviewImmediateCardHover(cardInstance);
        }
    }

    private void ClearTimelineCardPreview()
    {
        if (_isShowingTimelinePreview)
        {
            _isShowingTimelinePreview = false;
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.ClearCardHoverPreview();
            }
        }

        if (_isShowingImmediateDamagePreview)
        {
            _isShowingImmediateDamagePreview = false;
            if (!IsPlayerTargetSelectionActive()
                && RunManager.instance != null
                && RunManager.instance.playerBattleController != null)
            {
                RunManager.instance.playerBattleController.ClearImmediateCardHoverPreview();
            }
        }
    }

    private bool IsPlayerTargetSelectionActive()
    {
        return RunManager.instance != null &&
               RunManager.instance.playerBattleController != null &&
               RunManager.instance.playerBattleController.controlState == PlayerControlState.TargetSelection;
    }

    private void ShowCardHoverEffectArea()
    {
        if (!bShowEffectAreaUI || cardData == null || UIManager.instance == null)
        {
            return;
        }

        _activeEffectAreaPreviewOwner = this;
        UIManager.instance.UpdateEffectAreaUI(cardData);
    }

    private void ClearCardHoverEffectAreaAndRestoreMoveRange()
    {
        if (_activeEffectAreaPreviewOwner != null && !ReferenceEquals(_activeEffectAreaPreviewOwner, this))
        {
            return;
        }

        if (ReferenceEquals(_activeEffectAreaPreviewOwner, this))
        {
            _activeEffectAreaPreviewOwner = null;
        }

        if (IsPlayerTargetSelectionActive())
        {
            return;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.ClearEffectAreaTiles();
        }
        else if (GameMap.current != null)
        {
            GameMap.current.ClearEffectAreaTiles();
        }

        if (RunManager.instance != null && RunManager.instance.playerBattleController != null)
        {
            RunManager.instance.playerBattleController.RestoreModelessMoveTilesIfApplicable();
        }
    }

    private void RefreshCachedRootCanvas()
    {
        Canvas parentCanvas = GetComponentInParent<Canvas>();
        _cachedRootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
    }

    private Camera ResolveDragEventCamera(PointerEventData eventData)
    {
        if (_cachedRootCanvas == null || !_cachedRootCanvas.isActiveAndEnabled)
        {
            RefreshCachedRootCanvas();
        }

        if (_cachedRootCanvas != null)
        {
            if (_cachedRootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                return null;
            }

            if (_cachedRootCanvas.worldCamera != null)
            {
                return _cachedRootCanvas.worldCamera;
            }
        }

        return eventData != null ? eventData.pressEventCamera : null;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!_isInteractable || _isDiscarding || _isDragging) return;
        if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;

        if (!usePlayGesture)
        {
            HideCardKeywordTooltips();
            ClearTimelineCardPreview();
            OnCardClick?.Invoke();
            return;
        }

        bool isDoubleClick =
            (eventData != null && eventData.clickCount >= 2) ||
            (Time.unscaledTime - _lastClickUnscaledTime) <= doubleClickInterval;

        if (isDoubleClick)
        {
            _lastClickUnscaledTime = -10f;
            HideCardKeywordTooltips();
            ClearTimelineCardPreview();
            OnCardClick?.Invoke();
        }
        else
        {
            _lastClickUnscaledTime = Time.unscaledTime;
            OnSelectHighlight();

            if (!IsPlayerTargetSelectionActive())
            {
                ShowCardHoverEffectArea();
            }
            ShowTimelineCardPreview();
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!usePlayGesture || !_isInteractable || _isEntering || _isDiscarding) return;
        if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;

        SetDraggingState(true);
        _dragCanceled = false;
        _lastClickUnscaledTime = -10f;

        EnsureCachedComponents();
        RefreshCachedRootCanvas();

        if (!_hasHandSlot && !isZoomed)
        {
            originalScale = transform.localScale;
            originalPosition = _rectTransform != null ? (Vector3)_rectTransform.anchoredPosition : transform.localPosition;
            originalSiblingIndex = transform.GetSiblingIndex();
        }

        OnHoverZoomStarted?.Invoke(this);
        isZoomed = false;
        ApplyHoverRaycastBridge(false);
        CancelHoverMotions();
        HideCardKeywordTooltips();

        transform.SetAsLastSibling();
        transform.localRotation = Quaternion.identity;

        ShowCardHoverEffectArea();
        ShowTimelineCardPreview();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!_isDragging || _dragCanceled) return;

        EnsureCachedComponents();
        if (_rectTransform != null && eventData != null)
        {
            RectTransform parentRect = _rectTransform.parent as RectTransform;
            if (parentRect != null)
            {
                Camera eventCamera = ResolveDragEventCamera(eventData);
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, eventData.position, eventCamera, out Vector2 localPoint))
                {
                    Rect parentBounds = parentRect.rect;
                    float anchorCenterX = Mathf.Lerp(parentBounds.xMin, parentBounds.xMax, (_rectTransform.anchorMin.x + _rectTransform.anchorMax.x) * 0.5f);
                    float anchorCenterY = Mathf.Lerp(parentBounds.yMin, parentBounds.yMax, (_rectTransform.anchorMin.y + _rectTransform.anchorMax.y) * 0.5f);
                    localPoint.x -= anchorCenterX;
                    localPoint.y -= anchorCenterY;
                    _rectTransform.anchoredPosition = localPoint;
                }
                else
                {
                    float scaleFactor = (_cachedRootCanvas != null && _cachedRootCanvas.scaleFactor > 0.001f)
                        ? _cachedRootCanvas.scaleFactor
                        : 1f;
                    _rectTransform.anchoredPosition = eventData.position / scaleFactor;
                }
            }
            else
            {
                float scaleFactor = (_cachedRootCanvas != null && _cachedRootCanvas.scaleFactor > 0.001f)
                    ? _cachedRootCanvas.scaleFactor
                    : 1f;
                _rectTransform.anchoredPosition = eventData.position / scaleFactor;
            }
        }

        Vector2 basePos = _hasHandSlot ? _baseAnchoredPosition : (Vector2)originalPosition;
        Vector3 baseScale = _hasHandSlot ? _baseScale : originalScale;
        float dragDeltaY = _rectTransform != null ? _rectTransform.anchoredPosition.y - basePos.y : 0f;

        if (dragDeltaY >= playDragThresholdY)
        {
            OnSelectHighlight();
            transform.localScale = baseScale * (zoomScale * 1.05f);
        }
        else
        {
            if (!bIsCardHighlight)
            {
                OffSelectHighlight();
            }
            transform.localScale = baseScale * zoomScale;
        }
    }

    /// <summary>
    /// 진행 중인 카드 드래그를 취소하고 원래 손패 슬롯으로 되돌립니다.
    /// </summary>
    public void CancelDrag()
    {
        UIDragInputGuard.NotifyDragCanceled();
        SetDraggingState(false);
        _dragCanceled = true;
        isZoomed = false;

        HideCardKeywordTooltips();
        ClearTimelineCardPreview();
        OffSelectHighlight();

        if (bShowEffectAreaUI)
        {
            ClearCardHoverEffectAreaAndRestoreMoveRange();
        }

        ReturnToHandSlotAfterDrag();
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (!_isDragging) return;

        SetDraggingState(false);
        isZoomed = false;

        Vector2 basePos = _hasHandSlot ? _baseAnchoredPosition : (Vector2)originalPosition;
        float dragDeltaY = _rectTransform != null ? _rectTransform.anchoredPosition.y - basePos.y : 0f;
        bool shouldPlayCard = !_dragCanceled && dragDeltaY >= playDragThresholdY;

        HideCardKeywordTooltips();
        ClearTimelineCardPreview();
        OffSelectHighlight();
        ReturnToHandSlotAfterDrag();

        if (shouldPlayCard)
        {
            OnCardClick?.Invoke();
        }

        if (bShowEffectAreaUI)
        {
            ClearCardHoverEffectAreaAndRestoreMoveRange();
        }
    }

    private void ReturnToHandSlotAfterDrag()
    {
        EnsureCachedComponents();
        CancelHoverMotions();

        Vector2 targetPos = _hasHandSlot ? _baseAnchoredPosition : (Vector2)originalPosition;
        Vector3 targetScale = _hasHandSlot ? _baseScale : originalScale;
        int targetSiblingIndex = _hasHandSlot ? _baseSiblingIndex : originalSiblingIndex;

        transform.localRotation = Quaternion.identity;
        RestoreSiblingIndexSafely(targetSiblingIndex);

        if (!Application.isPlaying || !gameObject.activeInHierarchy || hoverMotionDuration <= 0f)
        {
            transform.localScale = targetScale;
            if (_rectTransform != null)
            {
                _rectTransform.anchoredPosition = targetPos;
            }
            else
            {
                transform.localPosition = targetPos;
            }
            return;
        }

        if (_rectTransform != null)
        {
            _hoverPosHandle = LMotion.Create(_rectTransform.anchoredPosition, targetPos, hoverMotionDuration)
                .WithEase(hoverMotionEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAnchoredPosition(_rectTransform);
        }

        _hoverScaleHandle = LMotion.Create(transform.localScale, targetScale, hoverMotionDuration)
            .WithEase(hoverMotionEase)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToLocalScale(transform);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!_isInteractable || _isEntering || _isDiscarding || _isDragging)
        {
            return;
        }

        if (bIsCardHighlight)
            OnSelectHighlight();       //카드 하이라이트on

        // 타깃팅 모드(TargetSelection) 진행 중이 아닐 때만 호버 범위 세팅 진행
        if (!IsPlayerTargetSelectionActive())
        {
            ShowCardHoverEffectArea();
        }

        if (enableZoom)
        {
            AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_HOVER, 0.06f);
            EnsureCachedComponents();
            OnHoverZoomStarted?.Invoke(this);

            if (!isZoomed)
            {
                isZoomed = true;
                if (_hasHandSlot)
                {
                    originalScale = _baseScale;
                    originalPosition = _baseAnchoredPosition;
                    originalSiblingIndex = _baseSiblingIndex;
                }
                else
                {
                    originalScale = transform.localScale;
                    originalPosition = _rectTransform != null ? (Vector3)_rectTransform.anchoredPosition : transform.localPosition;
                    originalSiblingIndex = transform.GetSiblingIndex();
                }
            }

            ApplyHoverRaycastBridge(true);
            transform.SetAsLastSibling();
            PlayHoverZoomMotion(true);
        }

        // 호버 확대 상태(회전 초기화, 형제 순서, 줌 모션 시작)가 반영된 직후 툴팁 기준 사분면/경계를 잡도록 후속 배치
        ShowCardKeywordTooltips();
        ShowTimelineCardPreview();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (_isDragging)
        {
            return;
        }

        HideCardKeywordTooltips();
        ClearTimelineCardPreview();
        ApplyHoverRaycastBridge(false);

        if (bIsCardHighlight && !_isKeyboardSelected)
            OffSelectHighlight();       //카드 하이라이트off

        if (!_isInteractable || _isDiscarding)
        {
            return;
        }

        if (bShowEffectAreaUI)
        {
            // 타깃팅 모드(TargetSelection) 진행 중일 때는 마우스가 손패를 벗어나도 사거리/AoE 프리뷰 유지
            ClearCardHoverEffectAreaAndRestoreMoveRange();
        }

        if (enableZoom && isZoomed)
        {
            isZoomed = false;
            RestoreSiblingIndexSafely(_hasHandSlot ? _baseSiblingIndex : originalSiblingIndex);
            PlayHoverZoomMotion(false);
            OnHoverZoomEnded?.Invoke(this);
        }
    }
}
