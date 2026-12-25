using EventStructs;
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 중 플레이어의 카드 덱 상태 및 동작을 전담하는 클래스.
/// 드로우 더미, 손패, 버림패, 소멸패의 데이터를 소유하고 관련 로직(드로우, 셔플 등)을 처리합니다.
/// </summary>
public class BattleDeck
{
    /// <summary>전투 손패 기본 최대 상한 (일반 드로우 중단 및 일반 임시 카드 버림패 직행 기준).</summary>
    public const int MaxHandSize = 10;

    /// <summary>단일 DrawCards 최외곽 호출에서 허용되는 재귀 깊이 및 누적 드로우 상한.</summary>
    public const int MaxDrawChainPerCall = 64;

    private readonly Character owner;
    private readonly PlayerDeck _masterDeck;
    private System.Random _deckRng = new System.Random();
    private int _drawRecursionDepth = 0;
    private int _drawChainCount = 0;
    private bool _drawCapLogged = false;

    /// <summary>현재 전투 덱 셔플 RNG에 주입된 시드 값입니다.</summary>
    public int CurrentSeed { get; private set; }

    // 더미별 변경 이벤트 및 카드 전이 분화 이벤트
    public event Action OnHandChanged;
    public event Action<Card> OnCardPlayedFromHand;
    public event Action<Card> OnCardDiscarded;
    public event Action<Card> OnCardExhausted;
    public event Action OnDrawPileChanged;
    public event Action OnDiscardPileChanged;
    public event Action OnExhaustPileChanged;

    /// <summary>
    /// BattleHandPanel 등 UI 뷰가 다장 드로우 SFX를 카드별 스태거 시작 시점에 동기화 재생 중인지 여부입니다.
    /// false(헤드리스/뷰 미바인딩)일 때는 BattleDeck.DrawCards가 즉시 SFX_CARD_DRAW를 재생합니다.
    /// </summary>
    public bool IsDrawSfxHandledByView { get; set; }

    // 전투 중 카드 더미
    public List<Card> drawPile { get; } = new();
    public List<Card> hand { get; } = new();
    public List<Card> resolvingZone { get; } = new();
    public List<Card> discardPile { get; } = new();
    public List<Card> exhaustPile { get; } = new();

    // 읽기 전용 컬렉션 접근자
    public IReadOnlyList<Card> drawPileList => drawPile;
    public IReadOnlyList<Card> handList => hand;
    public IReadOnlyList<Card> resolvingZoneList => resolvingZone;
    public IReadOnlyList<Card> discardPileList => discardPile;
    public IReadOnlyList<Card> exhaustPileList => exhaustPile;

    public BattleDeck(Character owner, PlayerDeck masterDeck = null)
    {
        this.owner = owner;
        this._masterDeck = masterDeck;
        if (this.owner != null)
        {
            this.owner.activeBattleDeck = this;
        }
    }

    public bool IsCardInHand(Card card)
    {
        return card != null && hand.Contains(card);
    }

    public bool IsCardResolving(Card card)
    {
        return card != null && resolvingZone.Contains(card);
    }

    private static bool RemoveAllOccurrences(List<Card> zone, Card card)
    {
        bool removed = false;
        for (int i = zone.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(zone[i], card))
            {
                zone.RemoveAt(i);
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>
    /// 카드를 모든 전투 존(draw/hand/resolving/discard/exhaust)에서 선제거한 뒤
    /// 지정한 단일 목적지 존(destination == null이면 완전 제거)에만 중복 없이 삽입합니다.
    /// </summary>
    private bool MoveCard(
        Card card,
        List<Card> destination,
        bool suppressEvents,
        out bool handChanged,
        out bool drawChanged,
        out bool discardChanged,
        out bool exhaustChanged)
    {
        handChanged = false;
        drawChanged = false;
        discardChanged = false;
        exhaustChanged = false;
        if (card == null) return false;

        bool removedFromDraw = RemoveAllOccurrences(drawPile, card);
        bool removedFromHand = RemoveAllOccurrences(hand, card);
        bool removedFromResolving = RemoveAllOccurrences(resolvingZone, card);
        bool removedFromDiscard = RemoveAllOccurrences(discardPile, card);
        bool removedFromExhaust = RemoveAllOccurrences(exhaustPile, card);

        bool inserted = false;
        if (destination != null)
        {
            destination.Add(card);
            inserted = true;
        }

        drawChanged = removedFromDraw || (inserted && ReferenceEquals(destination, drawPile));
        handChanged = removedFromHand || (inserted && ReferenceEquals(destination, hand));
        discardChanged = removedFromDiscard || (inserted && ReferenceEquals(destination, discardPile));
        exhaustChanged = removedFromExhaust || (inserted && ReferenceEquals(destination, exhaustPile));

        if (!suppressEvents)
        {
            if (handChanged) OnHandChanged?.Invoke();
            if (drawChanged) OnDrawPileChanged?.Invoke();
            if (discardChanged) OnDiscardPileChanged?.Invoke();
            if (exhaustChanged) OnExhaustPileChanged?.Invoke();
        }

        return removedFromDraw || removedFromHand || removedFromResolving || removedFromDiscard || removedFromExhaust || inserted;
    }

    /// <summary>
    /// 카드 시전 코스트 커밋 직후 손패에서 해결 중(Limbo) 존으로 이동시켜
    /// Execute/ExtraDrawOnPlay 도중 손패 상한(10장) 씹힘 및 중복 존 삽입을 방지합니다.
    /// </summary>
    public bool BeginPlayCard(Card card)
    {
        if (card == null || card.IsDisposed) return false;
        if (resolvingZone.Contains(card)) return true;

        bool wasInHand = hand.Contains(card);
        if (wasInHand)
        {
            OnCardPlayedFromHand?.Invoke(card);
        }

        MoveCard(card, resolvingZone, suppressEvents: false, out _, out _, out _, out _);
        return true;
    }

    /// <summary>
    /// 시전 도중 취소/중단되어 코스트 미커밋 또는 NoDiscard 복귀가 필요한 카드를 Limbo 존에서 손패로 안전 회수합니다.
    /// </summary>
    public bool CancelPlayCard(Card card)
    {
        if (card == null || card.IsDisposed) return false;
        if (!resolvingZone.Contains(card)) return false;

        MoveCard(card, hand, suppressEvents: false, out _, out _, out _, out _);
        return true;
    }

    /// <summary>
    /// CardInfo가 주어지지 않았을 때 이벤트용 기본 CardInfo를 생성합니다.
    /// </summary>
    private CardInfo EnsureCardInfo(Card card, CardInfo info, CardFlag defaultFlags = CardFlag.Normal)
    {
        if (info != null) return info;
        return new CardInfo(owner, card, defaultFlags);
    }

    /// <summary>
    /// 전투 종료 또는 덱 재초기화 시 런타임 복제 카드들의 리소스를 해제하고 이벤트 버스 구독을 완전히 정리합니다.
    /// </summary>
    public void DisposeDeck(bool suppressEvents = false)
    {
        DisposeCardList(drawPile);
        DisposeCardList(hand);
        DisposeCardList(resolvingZone);
        DisposeCardList(discardPile);
        DisposeCardList(exhaustPile);

        if (owner != null && ReferenceEquals(owner.activeBattleDeck, this))
        {
            owner.activeBattleDeck = null;
        }

        if (!suppressEvents)
        {
            OnHandChanged?.Invoke();
            OnDrawPileChanged?.Invoke();
            OnDiscardPileChanged?.Invoke();
            OnExhaustPileChanged?.Invoke();
        }
    }

    private void DisposeCardList(List<Card> cardList)
    {
        if (cardList == null) return;
        for (int i = 0; i < cardList.Count; i++)
        {
            if (cardList[i] != null)
            {
                cardList[i].Dispose();
            }
        }
        cardList.Clear();
    }

    /// <summary>
    /// 전투 덱 전용 셔플 RNG 시드를 지정합니다. (전역 UnityEngine.Random 미오염)
    /// </summary>
    public void SetSeed(int seed)
    {
        CurrentSeed = seed;
        _deckRng = new System.Random(seed);
    }

    public void InitDeck(IReadOnlyList<Card> masterDeck, int? seed = null)
    {
        if (seed.HasValue)
        {
            SetSeed(seed.Value);
        }

        // 이전 전투에서 남아있는 복제 카드 및 태그의 이벤트 리스너를 완전히 해제
        DisposeDeck();
        if (owner != null)
        {
            owner.activeBattleDeck = this;
        }
        
        // 마스터 덱 카드를 복제하여 전투 전용 덱 구성 (🚨 참조 공유로 인한 데이터 오염 방지)
        if (masterDeck != null)
        {
            foreach (var card in masterDeck)
            {
                if (card != null)
                {
                    // 전투 중에는 마스터 덱 카드의 runtimeID를 그대로 활용해 고유성을 띰
                    drawPile.Add(card.Clone(owner, card.runtimeID));
                }
            }
        }
        
        ShuffleDrawPile(suppressEvent: true);

        OnHandChanged?.Invoke();
        OnDrawPileChanged?.Invoke();
        OnDiscardPileChanged?.Invoke();
        OnExhaustPileChanged?.Invoke();
    }

    /// <summary>
    /// 지정된 개수만큼 카드를 드로우합니다.
    /// 손패가 상한(10장)에 도달하면 즉시 중단하며(드로우 더미 유지, IOnDrawCard 미발생),
    /// 드로우 성공 시 반드시 hand.Add(card) 이후에 IOnDrawCard를 발행합니다.
    /// </summary>
    public void DrawCards(int count)
    {
        if (count <= 0) return;

        if (_drawRecursionDepth >= MaxDrawChainPerCall || _drawChainCount >= MaxDrawChainPerCall)
        {
            if (!_drawCapLogged)
            {
                _drawCapLogged = true;
                Debug.LogError($"[BattleDeck] 드로우 연쇄/재귀 최대 상한({MaxDrawChainPerCall}회)을 초과하여 잔여 드로우를 강제 차단합니다!");
            }
            return;
        }

        bool reshuffled = false;
        bool drewAny = false;
        _drawRecursionDepth++;
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (_drawChainCount >= MaxDrawChainPerCall)
                {
                    if (!_drawCapLogged)
                    {
                        _drawCapLogged = true;
                        Debug.LogError($"[BattleDeck] 드로우 연쇄/재귀 최대 상한({MaxDrawChainPerCall}회)을 초과하여 잔여 드로우를 강제 차단합니다!");
                    }
                    break;
                }

                if (hand.Count >= MaxHandSize)
                {
                    break;
                }

                if (drawPile.Count == 0)
                {
                    // 뽑을 카드가 없으면 묘지(버림패) -> 드로우 파일로 셔플
                    if (discardPile.Count == 0) break;
                    drawPile.AddRange(discardPile);
                    discardPile.Clear();
                    reshuffled = true;
                    ShuffleDrawPile(suppressEvent: true);
                }

                var card = drawPile[0];
                drawPile.RemoveAt(0);

                hand.Add(card);
                drewAny = true;
                _drawChainCount++;

                if (owner != null)
                {
                    CombatEventDispatcher.DispatchDrawCard(owner.eventBus, card);
                }

                if (!IsDrawSfxHandledByView)
                {
                    AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_DRAW, 0.06f);
                }
            }
        }
        finally
        {
            _drawRecursionDepth--;
            if (_drawRecursionDepth == 0)
            {
                _drawChainCount = 0;
                _drawCapLogged = false;
            }
        }

        if (drewAny)
        {
            OnHandChanged?.Invoke();
        }
        if (drewAny || reshuffled)
        {
            OnDrawPileChanged?.Invoke();
        }
        if (reshuffled)
        {
            OnDiscardPileChanged?.Invoke();
        }
    }

    /// <summary>
    /// 전투 중 임시 생성 카드를 손패에 추가합니다.
    /// 손패가 10장 이상일 때 일반 임시 카드(ignoreHandLimit=false)는 버림패로 직행하고,
    /// 필수 기믹 임시 카드(ignoreHandLimit=true)는 상한을 초과하여 손패에 추가합니다.
    /// </summary>
    /// <returns>손패에 추가되었으면 true, 상한 초과로 버림패로 직행했으면 false</returns>
    public bool AddTemporaryCard(Card card, bool ignoreHandLimit = false)
    {
        if (card == null) return false;

        card.isTemporary = true;
        if (ignoreHandLimit || hand.Count < MaxHandSize)
        {
            MoveCard(card, hand, suppressEvents: false, out _, out _, out _, out _);
            return true;
        }

        MoveCard(card, discardPile, suppressEvents: false, out _, out _, out _, out _);
        return false;
    }

    /// <summary>
    /// CardData로부터 전투 전용 임시 카드를 생성해 손패(또는 상한 초과 시 버림패)에 추가합니다.
    /// </summary>
    public Card CreateTemporaryCard(CardData cardData, bool ignoreHandLimit = false)
    {
        if (cardData == null) return null;

        int tempId = Card.AllocateTemporaryRuntimeId();
        Card tempCard = ModObjectFactory.CreateCard(cardData, owner, tempId, fallbackToPrototypeWithoutLuaManager: true);
        if (tempCard == null) return null;

        AddTemporaryCard(tempCard, ignoreHandLimit);
        return tempCard;
    }

    /// <summary>
    /// CardData로부터 전투 전용 임시 카드(예: 방해 카드 화상/부상/혼란)를 생성해 버림 더미에 투입합니다.
    /// </summary>
    public Card CreateTemporaryCardToDiscardPile(CardData cardData)
    {
        if (cardData == null) return null;

        int tempId = Card.AllocateTemporaryRuntimeId();
        Card tempCard = ModObjectFactory.CreateCard(cardData, owner, tempId, fallbackToPrototypeWithoutLuaManager: true);
        if (tempCard == null) return null;

        tempCard.isTemporary = true;
        MoveCard(tempCard, discardPile, suppressEvents: false, out _, out _, out _, out _);
        return tempCard;
    }

    /// <summary>
    /// CardData로부터 전투 전용 임시 카드를 생성해 드로우 더미에 투입합니다.
    /// </summary>
    public Card CreateTemporaryCardToDrawPile(CardData cardData, bool shuffle = true)
    {
        if (cardData == null) return null;

        int tempId = Card.AllocateTemporaryRuntimeId();
        Card tempCard = ModObjectFactory.CreateCard(cardData, owner, tempId, fallbackToPrototypeWithoutLuaManager: true);
        if (tempCard == null) return null;

        tempCard.isTemporary = true;
        MoveCard(tempCard, drawPile, suppressEvents: true, out _, out _, out _, out _);
        if (shuffle)
        {
            drawPile.Shuffle(_deckRng);
        }
        OnDrawPileChanged?.Invoke();
        return tempCard;
    }

    /// <summary>
    /// 드로우 더미를 전용 시드 RNG(_deckRng)로 결정론적 셔플합니다.
    /// </summary>
    public void ShuffleDrawPile(bool suppressEvent = false)
    {
        if (owner != null)
        {
            CombatEventDispatcher.DispatchShuffleDeck(owner.eventBus, drawPile);
        }

        drawPile.Shuffle(_deckRng);

        if (!suppressEvent)
        {
            OnDrawPileChanged?.Invoke();
        }
    }

    /// <summary>
    /// 현재 손패의 모든 카드를 버림패 더미로 보냅니다.
    /// </summary>
    public void DiscardHand()
    {
        bool anyHandChanged = false;
        bool anyDrawChanged = false;
        bool anyDiscardChanged = false;
        bool anyExhaustChanged = false;
        for (int i = hand.Count - 1; i >= 0; i--)
        {
            if (i >= hand.Count) continue;
            var card = hand[i];
            if (card == null) continue;

            // 1. 턴 종료 손패 잔류 페널티 콜백 실행 (저주 배신의 낙인, 방해 화상 등)
            card.InvokeOnTurnEndInHand(owner, this);
            if (!hand.Contains(card))
            {
                continue;
            }
            if (owner != null && owner.isDead)
            {
                break;
            }

            // 2. 휘발(Ethereal) 태그: 턴 종료 시 미사용 자동 소멸
            if (card.IsEthereal)
            {
                CardInfo etherealInfo = EnsureCardInfo(card, null, CardFlag.Exhaust);
                ExhaustCard(card, etherealInfo);
                continue;
            }

            // 3. Preserve 태그 확인하여 기본 플래그 설정
            CardFlag initialFlags = CardFlag.Normal;
            if (card.HasTag("Preserve"))
            {
                initialFlags |= CardFlag.NoDiscard;
            }

            CardInfo info = EnsureCardInfo(card, null, initialFlags);
            if (owner != null)
            {
                CombatEventDispatcher.DispatchDiscardCard(owner.eventBus, info);
            }

            // NoDiscard 플래그가 세팅되어 있다면 버리지 않고 보존
            if (info.cardFlags.HasFlag(CardFlag.NoDiscard))
            {
                continue;
            }

            // OnDiscardCard 리스너가 이미 카드를 소거(Dispose)했거나 다른 존으로 옮긴 경우 덮어쓰기/부활 차단
            if (card.IsDisposed || !hand.Contains(card))
            {
                continue;
            }

            if (MoveCard(card, discardPile, suppressEvents: true, out bool hC, out bool drC, out bool diC, out bool exC))
            {
                anyHandChanged |= hC;
                anyDrawChanged |= drC;
                anyDiscardChanged |= diC;
                anyExhaustChanged |= exC;
                if (diC)
                {
                    OnCardDiscarded?.Invoke(card);
                    AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_DISCARD, 0.06f);
                }
            }
        }

        if (anyHandChanged) OnHandChanged?.Invoke();
        if (anyDrawChanged) OnDrawPileChanged?.Invoke();
        if (anyDiscardChanged) OnDiscardPileChanged?.Invoke();
        if (anyExhaustChanged) OnExhaustPileChanged?.Invoke();
    }

    /// <summary>
    /// 손패에서 특정 카드를 제거합니다. (단순 제거용)
    /// </summary>
    public bool RemoveFromHand(Card card)
    {
        bool removed = hand.Remove(card);
        if (removed)
        {
            OnHandChanged?.Invoke();
        }
        return removed;
    }

    /// <summary>
    /// 특정 카드를 소거(Erase)하여 모든 전투 존에서 영구 제거하고 이벤트를 발생시킵니다.
    /// deferDispose가 true이면 Lua/이벤트 리소스 해제를 호출자(예: CardPlayAction)에게 위임합니다.
    /// </summary>
    public void EraseCard(Card card, CardInfo info = null, bool deferDispose = false)
    {
        if (card == null) return;

        CardInfo finalInfo = EnsureCardInfo(card, info);
        if (owner != null)
        {
            CombatEventDispatcher.DispatchEraseCard(owner.eventBus, finalInfo);
        }

        MoveCard(card, null, suppressEvents: false, out _, out _, out _, out _);
        if (!deferDispose)
        {
            card.Dispose();
        }
    }

    /// <summary>
    /// 특정 카드를 현재 속한 존에서 선제거하고 버림패(묘지) 더미에 단일 삽입합니다.
    /// </summary>
    public void DiscardCard(Card card, CardInfo info = null)
    {
        if (card == null || card.IsDisposed) return;

        CardInfo finalInfo = EnsureCardInfo(card, info);
        if (owner != null)
        {
            CombatEventDispatcher.DispatchDiscardCard(owner.eventBus, finalInfo);
        }

        if (card.IsDisposed) return;

        if (MoveCard(card, discardPile, suppressEvents: false, out _, out _, out bool discardChanged, out _) && discardChanged)
        {
            OnCardDiscarded?.Invoke(card);
            AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_DISCARD, 0.06f);
        }
    }

    /// <summary>
    /// 특정 카드를 파괴(Destroy) 처리하여 소멸 더미에 넣지 않고 이번 전투에서 완전히 제외합니다.
    /// (마스터 덱 원본은 유지됩니다.)
    /// </summary>
    public void DestroyCard(Card card, CardInfo info = null, bool deferDispose = false)
    {
        EraseCard(card, info, deferDispose);
    }

    /// <summary>
    /// 일회용(SingleUse) 카드를 이번 전투에서 완전 제외(소멸 더미 미포함)하고,
    /// 마스터 덱(PlayerDeck)에서도 원본 카드를 영구 제거합니다.
    /// </summary>
    public void ConsumeSingleUseCard(Card card, CardInfo info = null, bool deferDispose = false)
    {
        if (card == null) return;

        int masterRuntimeId = card.runtimeID;
        bool wasTemporary = card.isTemporary;

        EraseCard(card, info, deferDispose);

        if (!wasTemporary && masterRuntimeId >= 0)
        {
            PlayerDeck targetMasterDeck = _masterDeck;
            if (targetMasterDeck == null && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
            {
                targetMasterDeck = GameSceneManager.instance.player.deck;
            }

            if (targetMasterDeck != null)
            {
                targetMasterDeck.RemoveCard(masterRuntimeId);
            }
        }
    }

    /// <summary>
    /// 시전 완료된 카드를 태그 및 플래그에 따라 SingleUse / Destroy / Exhaust / Discard 4갈래로 정산합니다.
    /// 이미 Execute/효과에 의해 손패·Limbo 외 다른 존으로 이동했거나 소거된 카드는 중복 이동하지 않습니다.
    /// deferDispose가 true이고 Destroy/SingleUse 경로로 소거된 경우 true를 반환하여 호출자가 AfterUseCard 이후 안전 해제하도록 알립니다.
    /// </summary>
    public bool ResolvePlayedCard(Card card, CardInfo info = null, bool deferDispose = false)
    {
        if (card == null || card.IsDisposed) return false;

        bool inHand = hand.Contains(card);
        bool inResolving = resolvingZone.Contains(card);

        if (info != null && info.cardFlags.HasFlag(CardFlag.NoDiscard))
        {
            if (inResolving)
            {
                MoveCard(card, hand, suppressEvents: false, out _, out _, out _, out _);
            }
            return false;
        }

        if (!inHand && !inResolving)
        {
            return false;
        }

        if (inHand)
        {
            OnCardPlayedFromHand?.Invoke(card);
        }

        bool allowExhaust = info == null || !info.cardFlags.HasFlag(CardFlag.NoExhaust);
        if (allowExhaust)
        {
            if (card.IsSingleUse)
            {
                ConsumeSingleUseCard(card, info, deferDispose);
                return deferDispose;
            }

            if (card.IsDestroyOnPlay || card.IsPower)
            {
                DestroyCard(card, info, deferDispose);
                return deferDispose;
            }

            if (card.IsExhaustOnPlay || (info != null && info.cardFlags.HasFlag(CardFlag.Exhaust)))
            {
                ExhaustCard(card, info);
                return false;
            }
        }

        DiscardCard(card, info);
        return false;
    }

    /// <summary>
    /// 특정 카드를 현재 속한 존에서 선제거하고 소멸패(제외) 더미에 단일 삽입합니다.
    /// </summary>
    public void ExhaustCard(Card card, CardInfo info = null)
    {
        if (card == null || card.IsDisposed) return;

        CardInfo finalInfo = EnsureCardInfo(card, info);
        if (owner != null)
        {
            CombatEventDispatcher.DispatchExhaustCard(owner.eventBus, finalInfo);
        }

        if (card.IsDisposed) return;

        if (MoveCard(card, exhaustPile, suppressEvents: false, out _, out _, out _, out bool exhaustChanged) && exhaustChanged)
        {
            OnCardExhausted?.Invoke(card);
            AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_CARD_EXHAUST, 0.06f);
        }
    }
}
