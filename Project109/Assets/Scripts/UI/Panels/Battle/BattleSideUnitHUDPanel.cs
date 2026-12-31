using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 화면 좌측(플레이어 팀) 및 우측(전투 중인 모든 적 팀, 1-A안)에
/// 유닛 상세 상태 카드를 상시 표시하고, 타임라인·월드 캐릭터와 3방향 상호 하이라이트를 동기화하는 HUD 패널입니다.
/// </summary>
public class BattleSideUnitHUDPanel : UIPanelBase
{
    public static BattleSideUnitHUDPanel Instance { get; private set; }

    public event Action<Character> OnUnitCardClicked;

    [Header("Team Container References")]
    [SerializeField] private RectTransform leftPlayerContainer;
    [SerializeField] private RectTransform rightEnemyContainer;
    [SerializeField] private BattleSideUnitCardUI unitCardPrefab;

    private readonly List<BattleSideUnitCardUI> _activeLeftCards = new List<BattleSideUnitCardUI>(4);
    private readonly List<BattleSideUnitCardUI> _activeRightCards = new List<BattleSideUnitCardUI>(8);
    private readonly List<BattleSideUnitCardUI> _cardPool = new List<BattleSideUnitCardUI>(8);
    private readonly List<BattleSideUnitCardUI> _nextCardsScratch = new List<BattleSideUnitCardUI>(8);
    private readonly List<Character> _externalTargetingCharacters = new List<Character>(8);
    private readonly List<Character> _externalTargetingScratch = new List<Character>(8);

    private BattleManager _battleManager;
    private bool _isEventsSubscribed;
    private bool _isDirty;

    private BattleSideUnitCardUI _hoveredCard;
    private Character _externalHoveredCharacter;
    private Character _lastFallbackFocusedWorldChar;
    private Character _staminaPreviewTarget;
    private int _staminaPreviewCost;
    private Character _cardHoverPreviewPlayer;
    private TimelinePreviewRequest _cardHoverPreview;

    public override bool DestroyOnClose => false;
    public override bool CanCloseByCancel => false;

    public IReadOnlyList<BattleSideUnitCardUI> ActiveLeftCards => _activeLeftCards;
    public IReadOnlyList<BattleSideUnitCardUI> ActiveRightCards => _activeRightCards;

    private void Awake()
    {
        uiLayerType = UILayerType.Top;
        blockWorldInput = false;

        if (Instance == null || Instance == this)
        {
            Instance = this;
            SubscribeTargetingPreviewEvents();
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        if (leftPlayerContainer == null)
        {
            Debug.LogError("[BattleSideUnitHUDPanel] leftPlayerContainer가 바인딩되지 않았습니다! BattleSideUnitHUDPanel 프리팹 설정을 확인하세요.", this);
        }
        if (rightEnemyContainer == null)
        {
            Debug.LogError("[BattleSideUnitHUDPanel] rightEnemyContainer가 바인딩되지 않았습니다! BattleSideUnitHUDPanel 프리팹 설정을 확인하세요.", this);
        }
        if (unitCardPrefab == null)
        {
            Debug.LogError("[BattleSideUnitHUDPanel] unitCardPrefab이 바인딩되지 않았습니다! BattleSideUnitHUDPanel 프리팹 설정을 확인하세요.", this);
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        SubscribeTargetingPreviewEvents();
        if (_battleManager != null)
        {
            SubscribeBattleEvents();
            RebuildRoster();
        }
    }

    protected override void OnDisable()
    {
        UnsubscribeTargetingPreviewEvents();
        ClearAllHoverState();
        UnsubscribeBattleEvents();
        base.OnDisable();
    }

    private void OnDestroy()
    {
        UnsubscribeTargetingPreviewEvents();
        ClearAllHoverState();
        ReturnAllCardsToPool();
        UnsubscribeBattleEvents();
        OnUnitCardClicked = null;

        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void SubscribeTargetingPreviewEvents()
    {
        BattleTargetingPreviewer.OnExternalTargetingTargetsChanged -= HandleExternalTargetingTargetsChanged;
        BattleTargetingPreviewer.OnExternalTargetingTargetsChanged += HandleExternalTargetingTargetsChanged;
        BattleTargetingPreviewer.OnTargetingPreviewCleared -= HandleTargetingPreviewCleared;
        BattleTargetingPreviewer.OnTargetingPreviewCleared += HandleTargetingPreviewCleared;
    }

    private void UnsubscribeTargetingPreviewEvents()
    {
        BattleTargetingPreviewer.OnExternalTargetingTargetsChanged -= HandleExternalTargetingTargetsChanged;
        BattleTargetingPreviewer.OnTargetingPreviewCleared -= HandleTargetingPreviewCleared;
    }

    private void HandleExternalTargetingTargetsChanged(IReadOnlyList<Character> targets)
    {
        if (this == null)
        {
            UnsubscribeTargetingPreviewEvents();
            return;
        }

        SetExternalTargetingCharacters(targets);
    }

    private void HandleTargetingPreviewCleared()
    {
        if (this == null)
        {
            UnsubscribeTargetingPreviewEvents();
            return;
        }

        SetExternalTargetingCharacters(null);
    }

    public override void OnOpen()
    {
        base.OnOpen();
        if (_battleManager != null)
        {
            SubscribeBattleEvents();
            RebuildRoster();
        }
    }

    public override void OnClose()
    {
        ClearAllHoverState();
        ReturnAllCardsToPool();
        UnsubscribeBattleEvents();
        base.OnClose();
    }

    /// <summary>
    /// 현재 전투의 BattleManager를 바인딩하고 팀 로스터 이벤트를 구독합니다.
    /// </summary>
    public void BindBattle(BattleManager bm)
    {
        if (ReferenceEquals(_battleManager, bm))
        {
            if (_battleManager != null && isActiveAndEnabled)
            {
                SubscribeBattleEvents();
                RebuildRoster();
            }
            return;
        }

        ClearAllHoverState();
        UnsubscribeBattleEvents();
        _battleManager = bm;

        if (_battleManager != null && isActiveAndEnabled)
        {
            SubscribeBattleEvents();
            RebuildRoster();
        }
        else if (_battleManager == null)
        {
            _isDirty = false;
            ReturnAllCardsToPool();
        }
    }

    /// <summary>
    /// 다음 LateUpdate에서 로스터를 재동기화하도록 Dirty 플래그를 설정합니다.
    /// </summary>
    public void MarkDirty()
    {
        _isDirty = true;
    }

    /// <summary>
    /// 플레이어 팀(좌측)과 살아있는 적 팀(우측)의 상태 카드 목록을 즉시 재구성합니다.
    /// 기존 생존 유닛의 카드 인스턴스를 재사용하여 깜빡임 및 호버 이탈을 방지합니다.
    /// </summary>
    public void RebuildRoster()
    {
        _isDirty = false;

        if (_battleManager == null)
        {
            ReturnAllCardsToPool();
            return;
        }

        RebuildTeamCards(_battleManager.PlayerTeam, leftPlayerContainer, _activeLeftCards, isPlayerSide: true);
        RebuildTeamCards(_battleManager.EnemyTeam, rightEnemyContainer, _activeRightCards, isPlayerSide: false);
        RefreshCardHighlights();
    }

    /// <summary>
    /// 사이드 유닛 카드에 마우스 포인터가 진입했을 때 3방향 하이라이트를 전파합니다.
    /// </summary>
    public void NotifyCardPointerEnter(BattleSideUnitCardUI card)
    {
        _hoveredCard = card;
        RefreshCardHighlights();

        Character hoveredChar = card != null ? card.BoundCharacter : null;
        PushHoverToExternalSystems(hoveredChar);
    }

    /// <summary>
    /// 사이드 유닛 카드에서 마우스 포인터가 이탈했을 때 3방향 하이라이트를 갱신합니다.
    /// </summary>
    public void NotifyCardPointerExit(BattleSideUnitCardUI card)
    {
        if (_hoveredCard == card)
        {
            _hoveredCard = null;
            RefreshCardHighlights();
            PushHoverToExternalSystems(null);
        }
    }

    /// <summary>
    /// 타임라인 슬롯이나 월드 캐릭터 등 외부 호버 대상을 사이드 카드 하이라이트에 반영합니다.
    /// </summary>
    public void SetExternalHoverCharacter(Character target)
    {
        if (_externalHoveredCharacter == target) return;

        _externalHoveredCharacter = target;
        RefreshCardHighlights();
    }

    /// <summary>
    /// 카드 타깃팅 모드에서 피격·적용 예정 다중 대상 목록을 사이드 카드 하이라이트에 동기화합니다. (GC 무할당)
    /// </summary>
    public void SetExternalTargetingCharacters(IReadOnlyList<Character> targets)
    {
        _externalTargetingScratch.Clear();
        if (targets != null)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Character c = targets[i];
                if (c != null && !c.isDead && !ContainsCharacter(_externalTargetingScratch, c))
                {
                    _externalTargetingScratch.Add(c);
                }
            }
        }

        if (AreCharacterListsEquivalent(_externalTargetingCharacters, _externalTargetingScratch))
        {
            _externalTargetingScratch.Clear();
            return;
        }

        _externalTargetingCharacters.Clear();
        for (int i = 0; i < _externalTargetingScratch.Count; i++)
        {
            _externalTargetingCharacters.Add(_externalTargetingScratch[i]);
        }
        _externalTargetingScratch.Clear();

        RefreshCardHighlights();
    }

    /// <summary>
    /// 지정한 유닛 카드의 스태미나 게이지에 예상 이동 소모량 미리보기(깎임 바 및 수치)를 적용합니다.
    /// </summary>
    public void SetStaminaCostPreview(Character target, int staminaCost)
    {
        if (target == null || target.isDead || staminaCost <= 0)
        {
            ClearStaminaCostPreview();
            return;
        }

        if (_staminaPreviewTarget == target && _staminaPreviewCost == staminaCost)
        {
            return;
        }

        _staminaPreviewTarget = target;
        _staminaPreviewCost = staminaCost;
        ApplyStaminaCostPreviewToCards();
    }

    /// <summary>
    /// 사이드 유닛 카드에 적용된 스태미나 소모량 미리보기를 모두 해제합니다.
    /// </summary>
    public void ClearStaminaCostPreview()
    {
        if (_staminaPreviewTarget == null && _staminaPreviewCost == 0)
        {
            return;
        }

        _staminaPreviewTarget = null;
        _staminaPreviewCost = 0;
        ApplyStaminaCostPreviewToCards();
    }

    /// <summary>
    /// 카드·효과 호버 시 타임라인 예측 요청을 시전자 및 대상 사이드 카드 스태미나·회복 속도 미리보기에 반영합니다.
    /// </summary>
    public void SetTimelineHoverPreview(Character playerChar, in TimelinePreviewRequest preview)
    {
        if (playerChar == null || !preview.hasPreview)
        {
            ClearTimelineHoverPreview();
            return;
        }

        _cardHoverPreviewPlayer = playerChar;
        _cardHoverPreview = preview;
        ApplyStaminaCostPreviewToCards();
    }

    /// <summary>
    /// 카드·효과 호버에 의한 스태미나·회복 속도 미리보기를 해제합니다.
    /// </summary>
    public void ClearTimelineHoverPreview()
    {
        if (_cardHoverPreviewPlayer == null && !_cardHoverPreview.hasPreview)
        {
            return;
        }

        _cardHoverPreviewPlayer = null;
        _cardHoverPreview = default;
        ApplyStaminaCostPreviewToCards();
    }

    private void ApplyStaminaCostPreviewToCards()
    {
        ApplyStaminaCostPreviewToList(_activeLeftCards);
        ApplyStaminaCostPreviewToList(_activeRightCards);
    }

    private void ApplyStaminaCostPreviewToList(List<BattleSideUnitCardUI> cards)
    {
        for (int i = 0; i < cards.Count; i++)
        {
            ApplyStaminaPreviewToCard(cards[i]);
        }
    }

    private void ApplyStaminaPreviewToCard(BattleSideUnitCardUI card)
    {
        if (card == null) return;

        Character boundChar = card.BoundCharacter;
        if (_cardHoverPreview.hasPreview && boundChar != null)
        {
            bool isCaster = _cardHoverPreviewPlayer != null && boundChar == _cardHoverPreviewPlayer;
            bool isTarget = _cardHoverPreview.targetCharacter != null && boundChar == _cardHoverPreview.targetCharacter;
            if (isCaster || isTarget)
            {
                card.SetStaminaPreview(in _cardHoverPreview, isCaster);
                return;
            }
        }

        if (_staminaPreviewTarget != null && _staminaPreviewCost > 0 && boundChar == _staminaPreviewTarget)
        {
            card.SetStaminaCostPreview(_staminaPreviewCost);
        }
        else
        {
            card.ClearStaminaCostPreview();
        }
    }

    /// <summary>
    /// 사이드 유닛 카드 좌클릭 시 클릭 이벤트를 발행하고 일반 전투 모드 회전 및 카메라 포커싱을 수행합니다.
    /// </summary>
    public void NotifyCardClicked(BattleSideUnitCardUI card)
    {
        Character clickedChar = card != null ? card.BoundCharacter : null;
        if (clickedChar == null) return;

        OnUnitCardClicked?.Invoke(clickedChar);

        if (RunManager.instance != null && RunManager.instance.playerBattleController != null)
        {
            RunManager.instance.playerBattleController.TryRotatePlayerTowardCharacter(clickedChar);
        }

        RequestUnitCameraFocus(clickedChar);
    }

    private static void RequestUnitCameraFocus(Character target)
    {
        if (target == null || target.isDead)
        {
            return;
        }

        Vector3 targetPos = target.transform.position;
        bool focusedViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFocus(targetPos);
        if (!focusedViaInput && CameraController.instance != null)
        {
            CameraController.instance.FocusOnPosition(targetPos);
        }
    }

    private void LateUpdate()
    {
        if (_isDirty && _battleManager != null)
        {
            RebuildRoster();
        }
    }

    private void RebuildTeamCards(
        IReadOnlyList<ICharacterController> team,
        RectTransform container,
        List<BattleSideUnitCardUI> activeCards,
        bool isPlayerSide)
    {
        if (container == null) return;

        _nextCardsScratch.Clear();
        ICharacterController currentTurn = _battleManager != null ? _battleManager.currentTurnController : null;

        if (team != null)
        {
            for (int i = 0; i < team.Count; i++)
            {
                ICharacterController controller = team[i];
                if (controller == null || controller.controlledCharacter == null || controller.controlledCharacter.isDead)
                {
                    continue;
                }

                BattleSideUnitCardUI card = TakeMatchingActiveCard(activeCards, controller.controlledCharacter);
                if (card == null)
                {
                    card = AcquireCardFromPool(container);
                }

                if (card == null) continue;

                if (card.transform.parent != container)
                {
                    card.transform.SetParent(container, false);
                }
                card.gameObject.SetActive(true);
                card.Bind(controller, isPlayerSide);
                card.transform.SetSiblingIndex(_nextCardsScratch.Count);
                card.SetCurrentTurn(ReferenceEquals(currentTurn, controller));
                ApplyStaminaPreviewToCard(card);

                _nextCardsScratch.Add(card);
            }
        }

        // 사망/제거된 유닛 카드는 풀에 반납 (호버 참조 조기 소거로 외부 하이라이트 해제 통지가 우회되지 않도록 ReturnCardToPool에서 순서 보장)
        for (int i = 0; i < activeCards.Count; i++)
        {
            ReturnCardToPool(activeCards[i]);
        }

        activeCards.Clear();
        activeCards.AddRange(_nextCardsScratch);
        _nextCardsScratch.Clear();
    }

    private static BattleSideUnitCardUI TakeMatchingActiveCard(List<BattleSideUnitCardUI> activeCards, Character targetChar)
    {
        for (int i = 0; i < activeCards.Count; i++)
        {
            BattleSideUnitCardUI candidate = activeCards[i];
            if (candidate != null && candidate.BoundCharacter == targetChar)
            {
                activeCards.RemoveAt(i);
                return candidate;
            }
        }
        return null;
    }

    private BattleSideUnitCardUI AcquireCardFromPool(RectTransform container)
    {
        for (int i = _cardPool.Count - 1; i >= 0; i--)
        {
            BattleSideUnitCardUI pooled = _cardPool[i];
            _cardPool.RemoveAt(i);
            if (pooled != null)
            {
                if (pooled.transform.parent != container)
                {
                    pooled.transform.SetParent(container, false);
                }
                pooled.gameObject.SetActive(true);
                return pooled;
            }
        }

        if (unitCardPrefab == null || container == null)
        {
            return null;
        }

        BattleSideUnitCardUI inst = Instantiate(unitCardPrefab, container, false);
        UIManager.SetLayerRecursively(inst.gameObject, gameObject.layer);
        inst.gameObject.SetActive(true);
        return inst;
    }

    private void ReturnCardToPool(BattleSideUnitCardUI card)
    {
        if (card == null) return;

        bool wasHovered = ReferenceEquals(_hoveredCard, card);
        card.Unbind();
        if (wasHovered && ReferenceEquals(_hoveredCard, card))
        {
            // 직접 NotifyCardPointerEnter 호출 등으로 ClearPointerHover가 NotifyCardPointerExit를 경유하지 못한 경우에도 외부 하이라이트 해제 보장
            _hoveredCard = null;
            PushHoverToExternalSystems(null);
        }

        if (card.gameObject != null)
        {
            card.gameObject.SetActive(false);
        }
        if (!_cardPool.Contains(card))
        {
            _cardPool.Add(card);
        }
    }

    private void ReturnAllCardsToPool()
    {
        for (int i = 0; i < _activeLeftCards.Count; i++)
        {
            ReturnCardToPool(_activeLeftCards[i]);
        }
        _activeLeftCards.Clear();

        for (int i = 0; i < _activeRightCards.Count; i++)
        {
            ReturnCardToPool(_activeRightCards[i]);
        }
        _activeRightCards.Clear();
    }

    private void RefreshCardHighlights()
    {
        Character hoveredCardChar = _hoveredCard != null ? _hoveredCard.BoundCharacter : null;

        RefreshTeamCardHighlights(_activeLeftCards, hoveredCardChar);
        RefreshTeamCardHighlights(_activeRightCards, hoveredCardChar);
    }

    private void RefreshTeamCardHighlights(List<BattleSideUnitCardUI> cards, Character hoveredCardChar)
    {
        for (int i = 0; i < cards.Count; i++)
        {
            BattleSideUnitCardUI card = cards[i];
            if (card == null) continue;

            Character c = card.BoundCharacter;
            bool shouldHighlight = (card == _hoveredCard)
                || (hoveredCardChar != null && c == hoveredCardChar)
                || (_externalHoveredCharacter != null && c == _externalHoveredCharacter)
                || (c != null && ContainsCharacter(_externalTargetingCharacters, c));

            card.SetHighlighted(shouldHighlight);
        }
    }

    private void PushHoverToExternalSystems(Character hoveredChar)
    {
        if (BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetExternalHoverCharacter(hoveredChar);
            return;
        }

        // 타임라인 패널이 없는 단독 테스트/비활성 환경에서는 월드 UI 포커스를 직접 동기화
        if (_lastFallbackFocusedWorldChar != hoveredChar)
        {
            if (_lastFallbackFocusedWorldChar != null)
            {
                CharacterUIController.SetTimelineHighlightFor(_lastFallbackFocusedWorldChar, false);
            }
            if (hoveredChar != null)
            {
                CharacterUIController.SetTimelineHighlightFor(hoveredChar, true);
            }
            _lastFallbackFocusedWorldChar = hoveredChar;
        }
    }

    private void ClearAllHoverState()
    {
        bool hadCardHover = _hoveredCard != null;
        _hoveredCard = null;
        _externalHoveredCharacter = null;
        _staminaPreviewTarget = null;
        _staminaPreviewCost = 0;
        _cardHoverPreviewPlayer = null;
        _cardHoverPreview = default;
        _externalTargetingCharacters.Clear();
        _externalTargetingScratch.Clear();

        if (_lastFallbackFocusedWorldChar != null)
        {
            CharacterUIController.SetTimelineHighlightFor(_lastFallbackFocusedWorldChar, false);
            _lastFallbackFocusedWorldChar = null;
        }

        if (hadCardHover && BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetExternalHoverCharacter(null);
        }

        ApplyStaminaCostPreviewToCards();
        RefreshCardHighlights();
    }

    private void SubscribeBattleEvents()
    {
        if (_battleManager == null || _isEventsSubscribed) return;

        _battleManager.OnTimelineDirty -= HandleTimelineDirty;
        _battleManager.OnTimelineDirty += HandleTimelineDirty;
        _isEventsSubscribed = true;
    }

    private void UnsubscribeBattleEvents()
    {
        if (_battleManager != null && _isEventsSubscribed)
        {
            _battleManager.OnTimelineDirty -= HandleTimelineDirty;
        }
        _isEventsSubscribed = false;
    }

    private void HandleTimelineDirty()
    {
        MarkDirty();
    }

    private static bool ContainsCharacter(List<Character> list, Character target)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], target))
            {
                return true;
            }
        }
        return false;
    }

    private static bool AreCharacterListsEquivalent(List<Character> a, List<Character> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!ContainsCharacter(b, a[i]))
            {
                return false;
            }
        }
        return true;
    }
}
