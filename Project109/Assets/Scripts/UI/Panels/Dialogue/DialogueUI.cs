using System;
using System.Collections;
using System.Collections.Generic;
using LitMotion;
using LitMotion.Extensions;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [122-2] 다크 슬레이트 &amp; 골드 공통 스타일을 적용한 리뉴얼 Dialogue UI 컨트롤러입니다.
/// 패턴 A(하단 대화창 유지 + 중앙 선택지), 좌/우 2슬롯 화자 초상화 포커싱·교체,
/// 내부 좌측 상단 고정 이름표(세로 바 + 굵은 화자명 + 1px 구분선),
/// 선택지 딤드 및 순차 등장(0.05s) 연출을 담당합니다.
/// </summary>
public class DialogueUI : UIPanelBase, IPointerClickHandler
{
    private const float DialogueBoxDimmedAlpha = 0.72f;
    private const float IndicatorBobOffsetY = 4f;
    private const float IndicatorBobDuration = 0.55f;

    [Header("Text & Choice Spawn Settings")]
    public TextMeshProUGUI description;
    public Transform eventButtonSpawnPoint;
    public GameObject eventButtonPrefab;

    [Header("Panel & Dim Overlay References")]
    [SerializeField] private CanvasGroup rootCanvasGroup;
    [SerializeField] private RectTransform dialogueBoxRect;
    [SerializeField] private CanvasGroup dialogueBoxCanvasGroup;
    [SerializeField] private Image choiceDimOverlay;
    [SerializeField] private GameObject choiceContainerRoot;
    [SerializeField] private CanvasGroup choiceContainerCanvasGroup;

    [Header("Speaker Header References (Fixed Top-Left Inside Dialogue Box)")]
    [SerializeField] private GameObject speakerHeaderRoot;
    [SerializeField] private Image speakerAccentBar;
    [SerializeField] private TextMeshProUGUI speakerNameText;
    [SerializeField] private Image headerDivider;

    [Header("Advance Indicator (Bottom-Right ▼)")]
    [SerializeField] private Button advanceIndicatorButton;
    [SerializeField] private CanvasGroup advanceIndicatorCanvasGroup;
    [SerializeField] private RectTransform advanceIndicatorRect;
    [SerializeField] private TextMeshProUGUI advanceIndicatorLabel;

    [Header("Portrait Slots (Left: Player / Right: Opponent)")]
    [SerializeField] private DialoguePortraitSlotUI leftPortraitSlot;
    [SerializeField] private DialoguePortraitSlotUI rightPortraitSlot;

    [Header("Speaker Accent Colors")]
    [SerializeField] private Color playerAccentColor = new Color(124f / 255f, 183f / 255f, 232f / 255f, 1f);
    [SerializeField] private Color opponentAccentColor = new Color(223f / 255f, 180f / 255f, 86f / 255f, 1f);

    [Header("Typewriter Settings")]
    [SerializeField] private float charactersPerSecond = 35f;

    // 선택지 버튼 오브젝트 풀 (테스트 호환을 위해 필드명 유지)
    private readonly List<Button> _buttonPool = new List<Button>();
    private readonly List<Button> _activeButtons = new List<Button>();

    private Coroutine _typingCoroutine;
    private string _fullDescriptionText = string.Empty;
    private WaitForSeconds _cachedTypewriterWait;
    private float _cachedTypewriterDelay = -1f;

    private MotionHandle _panelFadeHandle;
    private MotionHandle _panelScaleHandle;
    private MotionHandle _dimOverlayHandle;
    private MotionHandle _dialogueBoxAlphaHandle;
    private MotionHandle _indicatorBobHandle;

    private Vector2 _baseIndicatorPosition;
    private bool _indicatorPositionCaptured;

    public event Action OnAdvanceRequested;

    public bool IsTyping => _typingCoroutine != null;
    public bool IsChoiceMode { get; private set; }
    public string CurrentSpeakerName { get; private set; } = string.Empty;

    public TextMeshProUGUI SpeakerNameText => speakerNameText;
    public Image SpeakerAccentBar => speakerAccentBar;
    public Image HeaderDivider => headerDivider;
    public Image ChoiceDimOverlay => choiceDimOverlay;
    public GameObject ChoiceContainerRoot => choiceContainerRoot;
    public Button AdvanceIndicatorButton => advanceIndicatorButton;
    public DialoguePortraitSlotUI LeftPortraitSlot => leftPortraitSlot;
    public DialoguePortraitSlotUI RightPortraitSlot => rightPortraitSlot;

    private void Awake()
    {
        EnsureIndicatorBasePositionCaptured();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        EnsureIndicatorBasePositionCaptured();
        CancelPanelMotions();

        if (Application.isPlaying)
        {
            UIMotionUtility.PlayPanelOpen(rootCanvasGroup, dialogueBoxRect, ref _panelFadeHandle, ref _panelScaleHandle);
        }
        else
        {
            if (rootCanvasGroup != null)
            {
                rootCanvasGroup.alpha = 1f;
            }

            if (dialogueBoxRect != null)
            {
                dialogueBoxRect.localScale = Vector3.one;
            }
        }
    }

    public override void OnClose()
    {
        StopTypingCoroutine();
        CancelAllMotions();
        base.OnClose();
    }

    protected override void OnDisable()
    {
        StopTypingCoroutine();
        CancelAllMotions();
        base.OnDisable();
    }

    private void OnDestroy()
    {
        OnAdvanceRequested = null;
        StopTypingCoroutine();
        CancelAllMotions();

        // 씬 전환/UI 파괴 시 풀링된 버튼들 정리
        for (int i = 0; i < _buttonPool.Count; i++)
        {
            if (_buttonPool[i] != null)
            {
                Destroy(_buttonPool[i].gameObject);
            }
        }
        _buttonPool.Clear();
        _activeButtons.Clear();
    }

    /// <summary>
    /// 새 대화 시작 시 초상화 슬롯, 선택지 딤드, 대기 인디케이터 상태를 초기 상태로 리셋합니다.
    /// </summary>
    public void ResetDialogueVisuals()
    {
        StopTypingCoroutine();
        CancelAllMotions();
        ClearChoiceButton();

        CurrentSpeakerName = string.Empty;

        if (leftPortraitSlot != null)
        {
            leftPortraitSlot.HideImmediate();
        }

        if (rightPortraitSlot != null)
        {
            rightPortraitSlot.HideImmediate();
        }

        SetChoiceMode(false, immediate: true);
    }

    /// <summary>
    /// 현재 발화자 이름표(좌측 상단 고정 + 세로 바 포인트 컬러)와 좌/우 2슬롯 초상화 포커싱을 갱신합니다.
    /// 플레이어는 좌측 슬롯, 상대 화자는 우측 슬롯에 배치되며 2인 초과 시 우측 슬롯을 교체합니다.
    /// </summary>
    public void SetSpeaker(string speakerName)
    {
        string trimmedName = string.IsNullOrWhiteSpace(speakerName) ? string.Empty : speakerName.Trim();
        CurrentSpeakerName = trimmedName;

        bool hasSpeaker = !string.IsNullOrEmpty(trimmedName);
        bool isPlayer = IsPlayerSpeaker(trimmedName);
        Color accentColor = isPlayer ? playerAccentColor : opponentAccentColor;

        if (speakerHeaderRoot != null)
        {
            speakerHeaderRoot.SetActive(hasSpeaker);
        }

        if (headerDivider != null)
        {
            headerDivider.gameObject.SetActive(hasSpeaker);
        }

        if (speakerNameText != null)
        {
            speakerNameText.text = trimmedName;
            speakerNameText.alignment = TextAlignmentOptions.MidlineLeft;
            speakerNameText.color = UIStyleTokens.TextPrimary;
        }

        if (speakerAccentBar != null)
        {
            speakerAccentBar.color = accentColor;
        }

        UpdatePortraitSlots(trimmedName, hasSpeaker, isPlayer, accentColor);
    }

    /// <summary>
    /// 선택지 대기 모드를 전환합니다.
    /// 선택지 모드 진입 시 배경·하단 대화창을 소프트 딤드하고 '다음(▼)' 대기 인디케이터를 숨깁니다.
    /// </summary>
    public void SetChoiceMode(bool isChoiceMode, bool immediate = false)
    {
        IsChoiceMode = isChoiceMode;

        if (choiceContainerRoot != null)
        {
            choiceContainerRoot.SetActive(isChoiceMode);
        }

        if (isChoiceMode)
        {
            HideAdvanceIndicator();
        }

        Color targetDimColor = isChoiceMode
            ? UIStyleTokens.DimFocusOverlay
            : new Color(UIStyleTokens.DimFocusOverlay.r, UIStyleTokens.DimFocusOverlay.g, UIStyleTokens.DimFocusOverlay.b, 0f);
        float targetBoxAlpha = isChoiceMode ? DialogueBoxDimmedAlpha : 1.0f;

        UIMotionUtility.CancelIfActive(ref _dimOverlayHandle);
        UIMotionUtility.CancelIfActive(ref _dialogueBoxAlphaHandle);

        if (immediate || !Application.isPlaying)
        {
            if (choiceDimOverlay != null)
            {
                choiceDimOverlay.color = targetDimColor;
                choiceDimOverlay.enabled = isChoiceMode;
            }

            if (dialogueBoxCanvasGroup != null)
            {
                dialogueBoxCanvasGroup.alpha = targetBoxAlpha;
            }
            return;
        }

        if (choiceDimOverlay != null)
        {
            choiceDimOverlay.enabled = true;
            _dimOverlayHandle = LMotion.Create(choiceDimOverlay.color, targetDimColor, UIStyleTokens.MotionPanelDuration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(() =>
                {
                    if (choiceDimOverlay != null && !IsChoiceMode)
                    {
                        choiceDimOverlay.enabled = false;
                    }
                })
                .BindToColor(choiceDimOverlay);
        }

        if (dialogueBoxCanvasGroup != null)
        {
            _dialogueBoxAlphaHandle = LMotion.Create(dialogueBoxCanvasGroup.alpha, targetBoxAlpha, UIStyleTokens.MotionPanelDuration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAlpha(dialogueBoxCanvasGroup);
        }
    }

    /// <summary>
    /// 하단 대화창 우측 하단의 '다음(▼)' 대기 인디케이터 버튼을 활성화하고 진행 콜백을 바인딩합니다.
    /// </summary>
    public Button ConfigureAdvanceButton(UnityAction onAdvance)
    {
        if (advanceIndicatorButton == null)
        {
            Button fallbackBtn = CreateChoiceButton("▼");
            if (fallbackBtn != null && onAdvance != null)
            {
                fallbackBtn.onClick.AddListener(onAdvance);
            }
            return fallbackBtn;
        }

        advanceIndicatorButton.gameObject.SetActive(true);
        advanceIndicatorButton.interactable = true;
        advanceIndicatorButton.onClick.RemoveAllListeners();
        if (onAdvance != null)
        {
            advanceIndicatorButton.onClick.AddListener(onAdvance);
        }

        if (advanceIndicatorLabel != null)
        {
            advanceIndicatorLabel.text = "▼";
            advanceIndicatorLabel.color = UIStyleTokens.AccentGold;
        }

        if (!_activeButtons.Contains(advanceIndicatorButton))
        {
            _activeButtons.Add(advanceIndicatorButton);
        }

        UpdateAdvanceIndicatorMotion();
        return advanceIndicatorButton;
    }

    /// <summary>
    /// 본문 설명 텍스트를 설정합니다. 옵션에 따라 타이핑 연출을 실행합니다.
    /// </summary>
    public void SetDescription(string newDescription, bool useTypewriter = true)
    {
        if (description == null) return;

        StopTypingCoroutine();

        _fullDescriptionText = newDescription ?? string.Empty;

        if (useTypewriter && gameObject.activeInHierarchy && _fullDescriptionText.Length > 0)
        {
            _typingCoroutine = StartCoroutine(TypewriterCoroutine(_fullDescriptionText));
        }
        else
        {
            description.text = _fullDescriptionText;
            description.maxVisibleCharacters = _fullDescriptionText.Length;
        }

        UpdateAdvanceIndicatorMotion();
    }

    private IEnumerator TypewriterCoroutine(string text)
    {
        description.text = text;
        description.maxVisibleCharacters = 0;

        float delay = 1f / Mathf.Max(1f, charactersPerSecond);
        if (_cachedTypewriterWait == null || !Mathf.Approximately(_cachedTypewriterDelay, delay))
        {
            _cachedTypewriterDelay = delay;
            _cachedTypewriterWait = new WaitForSeconds(delay);
        }

        int totalChars = text.Length;
        for (int i = 1; i <= totalChars; i++)
        {
            description.maxVisibleCharacters = i;
            yield return _cachedTypewriterWait;
        }

        _typingCoroutine = null;
        UpdateAdvanceIndicatorMotion();
    }

    /// <summary>
    /// 타이핑 연출 진행 중 클릭 시 전체 텍스트를 즉시 노출합니다.
    /// </summary>
    public void SkipTyping()
    {
        StopTypingCoroutine();

        if (description != null)
        {
            description.text = _fullDescriptionText;
            description.maxVisibleCharacters = _fullDescriptionText.Length;
        }

        UpdateAdvanceIndicatorMotion();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (IsPointerOverChoiceButton(eventData))
        {
            return;
        }

        if (IsTyping)
        {
            SkipTyping();
            return;
        }

        OnAdvanceRequested?.Invoke();
    }

    private bool IsPointerOverChoiceButton(PointerEventData eventData)
    {
        if (eventData == null) return false;

        if (IsChoiceButtonObject(eventData.pointerCurrentRaycast.gameObject))
        {
            return true;
        }

        if (IsChoiceButtonObject(eventData.pointerPress))
        {
            return true;
        }

        return false;
    }

    private bool IsChoiceButtonObject(GameObject target)
    {
        if (target == null) return false;

        Button parentButton = target.GetComponentInParent<Button>();
        if (parentButton == null) return false;

        if (advanceIndicatorButton != null && parentButton == advanceIndicatorButton)
        {
            return true;
        }

        if (eventButtonSpawnPoint != null && parentButton.transform.IsChildOf(eventButtonSpawnPoint))
        {
            return true;
        }

        return _activeButtons.Contains(parentButton);
    }

    /// <summary>
    /// 단일 문자열만으로 선택지 버튼을 생성하는 호환 진입점입니다.
    /// </summary>
    public Button CreateChoiceButton(string buttonDescription)
    {
        return CreateChoiceButton(buttonDescription, string.Empty, isSelectable: true, staggerIndex: _activeButtons.Count);
    }

    /// <summary>
    /// 오브젝트 풀링을 활용하여 선택지 버튼을 재사용 또는 생성하고,
    /// 제목/조건·결과 태그/비활성 상태/순차 등장 모션(0.05s)을 바인딩합니다.
    /// </summary>
    public Button CreateChoiceButton(string title, string tagText, bool isSelectable, int staggerIndex)
    {
        if (eventButtonPrefab == null || eventButtonSpawnPoint == null)
        {
            Debug.LogError("[DialogueUI] eventButtonPrefab 또는 eventButtonSpawnPoint가 바인딩되지 않았습니다!", this);
            return null;
        }

        Button targetButton = null;

        // 1. 풀에서 비활성 버튼 탐색
        for (int i = 0; i < _buttonPool.Count; i++)
        {
            if (_buttonPool[i] != null && !_buttonPool[i].gameObject.activeSelf)
            {
                targetButton = _buttonPool[i];
                break;
            }
        }

        // 2. 풀에 없으면 신규 생성
        if (targetButton == null)
        {
            GameObject buttonObj = Instantiate(eventButtonPrefab, eventButtonSpawnPoint);
            targetButton = buttonObj != null ? buttonObj.GetComponent<Button>() : null;
            if (targetButton != null)
            {
                _buttonPool.Add(targetButton);
            }
        }

        if (targetButton != null)
        {
            targetButton.gameObject.SetActive(true);
            targetButton.transform.SetAsLastSibling();
            targetButton.onClick.RemoveAllListeners();

            DialogueChoiceButtonUI choiceView = targetButton.GetComponent<DialogueChoiceButtonUI>();
            if (choiceView != null)
            {
                choiceView.Bind(title, tagText, isSelectable, staggerIndex);
            }
            else
            {
                targetButton.interactable = isSelectable;
                var textMesh = targetButton.GetComponentInChildren<TextMeshProUGUI>(true);
                if (textMesh != null)
                {
                    textMesh.text = string.IsNullOrWhiteSpace(tagText) ? title : $"{title}\n{tagText}";
                    textMesh.textWrappingMode = TextWrappingModes.Normal;
                }
            }

            var rectTransform = targetButton.transform as RectTransform;
            if (rectTransform != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
            }

            if (eventButtonSpawnPoint is RectTransform spawnRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(spawnRect);
            }

            _activeButtons.Add(targetButton);
            return targetButton;
        }

        return null;
    }

    /// <summary>
    /// 현재 활성화된 선택지 버튼 및 대기 인디케이터를 정리합니다.
    /// </summary>
    public void ClearChoiceButton()
    {
        for (int i = 0; i < _activeButtons.Count; i++)
        {
            Button btn = _activeButtons[i];
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.gameObject.SetActive(false);
            }
        }
        _activeButtons.Clear();
        HideAdvanceIndicator();
    }

    /// <summary>
    /// 현재 활성화된 선택지 버튼들의 상호작용 가능 상태를 일괄 설정합니다.
    /// </summary>
    public void SetChoiceButtonsInteractable(bool interactable)
    {
        for (int i = 0; i < _activeButtons.Count; i++)
        {
            Button btn = _activeButtons[i];
            if (btn == null) continue;

            DialogueChoiceButtonUI choiceView = btn.GetComponent<DialogueChoiceButtonUI>();
            if (choiceView != null)
            {
                choiceView.SetInteractable(interactable);
            }
            else
            {
                btn.interactable = interactable;
            }
        }
    }

    /// <summary>
    /// 화자명이 플레이어 측인지 판별합니다.
    /// </summary>
    public static bool IsPlayerSpeaker(string speakerName)
    {
        if (string.IsNullOrWhiteSpace(speakerName))
        {
            return false;
        }

        string trimmed = speakerName.Trim();
        return string.Equals(trimmed, "플레이어", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Player", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "주인공", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "나", StringComparison.OrdinalIgnoreCase);
    }

    private void UpdatePortraitSlots(string speakerName, bool hasSpeaker, bool isPlayer, Color accentColor)
    {
        if (!hasSpeaker)
        {
            if (leftPortraitSlot != null)
            {
                leftPortraitSlot.SetFocused(false, playerAccentColor);
            }
            if (rightPortraitSlot != null)
            {
                rightPortraitSlot.SetFocused(false, opponentAccentColor);
            }
            return;
        }

        Sprite portraitSprite = TryResolveSpeakerPortrait(speakerName, isPlayer, out Color portraitTint);

        if (isPlayer)
        {
            if (leftPortraitSlot != null)
            {
                leftPortraitSlot.ShowSpeaker(speakerName, portraitSprite, portraitTint, accentColor, isFocused: true, animateSwap: true);
            }
            if (rightPortraitSlot != null && rightPortraitSlot.IsShown)
            {
                rightPortraitSlot.SetFocused(false, opponentAccentColor);
            }
        }
        else
        {
            if (rightPortraitSlot != null)
            {
                rightPortraitSlot.ShowSpeaker(speakerName, portraitSprite, portraitTint, accentColor, isFocused: true, animateSwap: true);
            }
            if (leftPortraitSlot != null && leftPortraitSlot.IsShown)
            {
                leftPortraitSlot.SetFocused(false, playerAccentColor);
            }
        }
    }

    private Sprite TryResolveSpeakerPortrait(string speakerName, bool isPlayer, out Color baseTint)
    {
        if (AssetCacheManager.instance != null)
        {
            Sprite cached = null;
            if (isPlayer)
            {
                if (AssetCacheManager.instance.TryGetTexture("Portrait_Player", out cached) && cached != null)
                {
                    baseTint = Color.white;
                    return cached;
                }
            }
            else if (!string.IsNullOrEmpty(speakerName))
            {
                if ((AssetCacheManager.instance.TryGetTexture("Portrait_" + speakerName, out cached) && cached != null)
                    || (AssetCacheManager.instance.TryGetTexture(speakerName, out cached) && cached != null))
                {
                    baseTint = Color.white;
                    return cached;
                }
            }
        }

        baseTint = isPlayer ? playerAccentColor : opponentAccentColor;
        return BattleUnitPortraitProvider.GetOrCreateFallbackEmblem(isPlayer);
    }

    private void HideAdvanceIndicator()
    {
        UIMotionUtility.CancelIfActive(ref _indicatorBobHandle);
        if (advanceIndicatorButton != null)
        {
            advanceIndicatorButton.onClick.RemoveAllListeners();
            advanceIndicatorButton.gameObject.SetActive(false);
        }

        if (_indicatorPositionCaptured && advanceIndicatorRect != null)
        {
            advanceIndicatorRect.anchoredPosition = _baseIndicatorPosition;
        }
    }

    private void UpdateAdvanceIndicatorMotion()
    {
        UIMotionUtility.CancelIfActive(ref _indicatorBobHandle);
        EnsureIndicatorBasePositionCaptured();

        if (advanceIndicatorButton == null || !advanceIndicatorButton.gameObject.activeSelf || IsChoiceMode)
        {
            return;
        }

        if (advanceIndicatorCanvasGroup != null)
        {
            advanceIndicatorCanvasGroup.alpha = IsTyping ? 0.35f : 1.0f;
        }

        if (advanceIndicatorRect != null)
        {
            advanceIndicatorRect.anchoredPosition = _baseIndicatorPosition;

            if (Application.isPlaying && !IsTyping)
            {
                Vector2 downPos = new Vector2(_baseIndicatorPosition.x, _baseIndicatorPosition.y - IndicatorBobOffsetY);
                _indicatorBobHandle = LMotion.Create(_baseIndicatorPosition, downPos, IndicatorBobDuration)
                    .WithEase(Ease.InOutSine)
                    .WithLoops(-1, LoopType.Yoyo)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .BindToAnchoredPosition(advanceIndicatorRect);
            }
        }
    }

    private void EnsureIndicatorBasePositionCaptured()
    {
        if (_indicatorPositionCaptured || advanceIndicatorRect == null)
        {
            return;
        }

        _baseIndicatorPosition = advanceIndicatorRect.anchoredPosition;
        _indicatorPositionCaptured = true;
    }

    private void StopTypingCoroutine()
    {
        if (_typingCoroutine != null)
        {
            StopCoroutine(_typingCoroutine);
            _typingCoroutine = null;
        }
    }

    private void CancelPanelMotions()
    {
        UIMotionUtility.CancelIfActive(ref _panelFadeHandle);
        UIMotionUtility.CancelIfActive(ref _panelScaleHandle);
    }

    private void CancelAllMotions()
    {
        CancelPanelMotions();
        UIMotionUtility.CancelIfActive(ref _dimOverlayHandle);
        UIMotionUtility.CancelIfActive(ref _dialogueBoxAlphaHandle);
        UIMotionUtility.CancelIfActive(ref _indicatorBobHandle);
    }
}
