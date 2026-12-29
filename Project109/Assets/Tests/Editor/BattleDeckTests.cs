using NUnit.Framework;

[TestFixture]
public class BattleDeckTests
{
    private Card CreateDummyCard(int id, int cost = 1)
    {
        var data = new CardData { stamina = cost };
        return new Card(data, null, null, id);
    }

    [Test]
    public void DrawCards_TransfersCardsFromDrawPileToHand()
    {
        // Arrange
        var deck = new BattleDeck(null);
        var card1 = CreateDummyCard(1);
        var card2 = CreateDummyCard(2);
        var card3 = CreateDummyCard(3);

        deck.drawPile.Add(card1);
        deck.drawPile.Add(card2);
        deck.drawPile.Add(card3);

        // Act
        deck.DrawCards(2);

        // Assert
        Assert.AreEqual(2, deck.hand.Count);
        Assert.AreEqual(1, deck.drawPile.Count);
        Assert.AreEqual(card1, deck.hand[0]);
        Assert.AreEqual(card2, deck.hand[1]);
        Assert.AreEqual(card3, deck.drawPile[0]);
    }

    [Test]
    public void DrawCards_WhenDrawPileEmpty_ReshufflesDiscardPileIntoDrawPile()
    {
        // Arrange
        var deck = new BattleDeck(null);
        var card1 = CreateDummyCard(1);
        var card2 = CreateDummyCard(2);

        // 드로우 덱은 비어있고, 버림패에 2장 존재
        deck.discardPile.Add(card1);
        deck.discardPile.Add(card2);

        // Act
        deck.DrawCards(1);

        // Assert
        Assert.AreEqual(1, deck.hand.Count);
        Assert.AreEqual(1, deck.drawPile.Count);
        Assert.AreEqual(0, deck.discardPile.Count);
    }

    [Test]
    public void DiscardHand_MovesCardsFromHandToDiscardPile()
    {
        // Arrange
        var deck = new BattleDeck(null);
        var card1 = CreateDummyCard(1);
        var card2 = CreateDummyCard(2);

        deck.hand.Add(card1);
        deck.hand.Add(card2);

        // Act
        deck.DiscardHand();

        // Assert
        Assert.AreEqual(0, deck.hand.Count);
        Assert.AreEqual(2, deck.discardPile.Count);
    }

    [Test]
    public void ExhaustCard_MovesCardToExhaustPile_IsolatedFromDiscardPile()
    {
        // Arrange
        var deck = new BattleDeck(null);
        var card = CreateDummyCard(99);
        deck.hand.Add(card);

        // Act
        deck.ExhaustCard(card);

        // Assert
        Assert.AreEqual(0, deck.hand.Count);
        Assert.AreEqual(0, deck.discardPile.Count);
        Assert.AreEqual(1, deck.exhaustPile.Count);
        Assert.AreEqual(card, deck.exhaustPile[0]);
    }

    [Test]
    public void DisposeDeck_ClearsAllPilesCompletely()
    {
        // Arrange
        var deck = new BattleDeck(null);
        deck.drawPile.Add(CreateDummyCard(1));
        deck.hand.Add(CreateDummyCard(2));
        deck.resolvingZone.Add(CreateDummyCard(5));
        deck.discardPile.Add(CreateDummyCard(3));
        deck.exhaustPile.Add(CreateDummyCard(4));

        // Act
        deck.DisposeDeck();

        // Assert
        Assert.AreEqual(0, deck.drawPile.Count);
        Assert.AreEqual(0, deck.hand.Count);
        Assert.AreEqual(0, deck.resolvingZone.Count);
        Assert.AreEqual(0, deck.discardPile.Count);
        Assert.AreEqual(0, deck.exhaustPile.Count);
    }

    [Test]
    public void BeginPlayCard_WithFull10CardHand_AllowsDrawingAndResolvesToDiscard()
    {
        var deck = new BattleDeck(null);
        for (int i = 1; i <= BattleDeck.MaxHandSize; i++)
        {
            deck.hand.Add(CreateDummyCard(i));
        }

        Card played = deck.hand[0];
        Card drawTarget = CreateDummyCard(99);
        deck.drawPile.Add(drawTarget);

        int playedEventCount = 0;
        deck.OnCardPlayedFromHand += _ => playedEventCount++;

        Assert.IsTrue(deck.BeginPlayCard(played));
        Assert.AreEqual(1, playedEventCount);
        Assert.AreEqual(9, deck.hand.Count);
        Assert.AreEqual(1, deck.resolvingZone.Count);
        Assert.IsTrue(deck.IsCardResolving(played));

        deck.DrawCards(1);
        Assert.AreEqual(BattleDeck.MaxHandSize, deck.hand.Count);
        Assert.IsTrue(deck.hand.Contains(drawTarget));

        deck.ResolvePlayedCard(played);
        Assert.AreEqual(0, deck.resolvingZone.Count);
        Assert.AreEqual(1, deck.discardPile.Count);
        Assert.AreSame(played, deck.discardPile[0]);
        Assert.AreEqual(1, playedEventCount, "ResolvePlayedCard는 이미 Limbo로 이동된 카드의 OnCardPlayedFromHand를 중복 발행하면 안 됩니다.");
    }

    [Test]
    public void ResolvePlayedCard_NoDiscardFromResolvingZone_ReturnsCardToHand()
    {
        var deck = new BattleDeck(null);
        Card card = CreateDummyCard(10);
        deck.hand.Add(card);

        Assert.IsTrue(deck.BeginPlayCard(card));
        Assert.AreEqual(0, deck.hand.Count);
        Assert.AreEqual(1, deck.resolvingZone.Count);

        var info = new EventStructs.CardInfo(null, card, EventStructs.CardFlag.NoDiscard);
        deck.ResolvePlayedCard(card, info);

        Assert.AreEqual(0, deck.resolvingZone.Count);
        Assert.AreEqual(1, deck.hand.Count);
        Assert.AreSame(card, deck.hand[0]);
        Assert.AreEqual(0, deck.discardPile.Count);
    }

    [Test]
    public void SingleZoneInvariant_RandomizedTransitionsFromNonHandZones_NeverDuplicate()
    {
        var deck = new BattleDeck(null);
        var cards = new System.Collections.Generic.List<Card>();
        for (int i = 1; i <= 15; i++)
        {
            Card c = CreateDummyCard(i);
            cards.Add(c);
            switch (i % 5)
            {
                case 0: deck.drawPile.Add(c); break;
                case 1: deck.hand.Add(c); break;
                case 2: deck.resolvingZone.Add(c); break;
                case 3: deck.discardPile.Add(c); break;
                case 4: deck.exhaustPile.Add(c); break;
            }
        }

        var rng = new System.Random(15700);
        for (int step = 0; step < 200; step++)
        {
            Card target = cards[rng.Next(cards.Count)];
            int op = rng.Next(4);
            switch (op)
            {
                case 0:
                    if (!target.IsDisposed) deck.DiscardCard(target);
                    break;
                case 1:
                    if (!target.IsDisposed) deck.ExhaustCard(target);
                    break;
                case 2:
                    if (!target.IsDisposed) deck.BeginPlayCard(target);
                    break;
                case 3:
                    if (!target.IsDisposed && rng.Next(5) == 0) deck.EraseCard(target);
                    break;
            }

            foreach (Card c in cards)
            {
                int occurrences = 0;
                occurrences += CountOccurrences(deck.drawPile, c);
                occurrences += CountOccurrences(deck.hand, c);
                occurrences += CountOccurrences(deck.resolvingZone, c);
                occurrences += CountOccurrences(deck.discardPile, c);
                occurrences += CountOccurrences(deck.exhaustPile, c);

                if (c.IsDisposed)
                {
                    Assert.AreEqual(0, occurrences, $"소거된 카드({c.runtimeID})가 존에 남아있습니다.");
                }
                else
                {
                    Assert.AreEqual(1, occurrences, $"생존 카드({c.runtimeID})가 정확히 1개 존에만 존재해야 합니다 (실제={occurrences}).");
                }
            }
        }
    }

    private static int CountOccurrences(System.Collections.Generic.List<Card> list, Card card)
    {
        int count = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], card)) count++;
        }
        return count;
    }

    [Test]
    public void DrawCards_MutualInfiniteOnDrawTrigger_StopsAt64CapWithoutStackOverflow()
    {
        var go = new UnityEngine.GameObject("DrawLoopOwner");
        try
        {
            Character owner = go.AddComponent<Character>();
            var awakeMethod = typeof(Character).GetMethod(
                "Awake",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            awakeMethod?.Invoke(owner, null);

            var deck = new BattleDeck(owner);
            for (int i = 1; i <= 5; i++)
            {
                deck.drawPile.Add(CreateDummyCard(i));
            }

            var listener = new InfiniteDrawListener(deck);
            owner.eventBus.Add<IOnDrawCard>(listener);

            UnityEngine.TestTools.LogAssert.Expect(
                UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("드로우 연쇄/재귀 최대 상한\\(64회\\)을 초과"));

            deck.DrawCards(1);

            Assert.AreEqual(BattleDeck.MaxDrawChainPerCall, listener.DrawCount);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void TemporaryRuntimeIdSequence_IsStrictlyUnifiedBetweenCardAndBattleDeck()
    {
        var data = new CardData { cardName = "temp_seq_test", stamina = 0 };
        var deck = new BattleDeck(null);

        Card cardA = Card.AllocateTemporaryRuntimeId() is int idA ? new Card(data, null, null, idA) : null;
        Card cardB = deck.CreateTemporaryCard(data);
        Card cardC = cardA.Clone();

        Assert.Less(cardA.runtimeID, 0);
        Assert.Less(cardB.runtimeID, cardA.runtimeID);
        Assert.Less(cardC.runtimeID, cardB.runtimeID);
        Assert.AreEqual(cardA.runtimeID - 1, cardB.runtimeID, "Card와 BattleDeck 임시 ID 시퀀스가 단일화되어야 합니다.");
        Assert.AreEqual(cardB.runtimeID - 1, cardC.runtimeID, "Card.Clone 임시 ID가 동일 단일 시퀀스를 공유해야 합니다.");
    }

    private class InfiniteDrawListener : IOnDrawCard
    {
        private readonly BattleDeck _deck;
        public int DrawCount { get; private set; }

        public InfiniteDrawListener(BattleDeck deck)
        {
            _deck = deck;
        }

        public void OnDrawCard(Card card)
        {
            DrawCount++;
            _deck.DiscardCard(card);
            _deck.DrawCards(1);
        }
    }

    [Test]
    public void ShuffleDrawPile_FourCards24000Trials_PassesChiSquareUniformity()
    {
        var counts = new System.Collections.Generic.Dictionary<int, int>(24);
        var deck = new BattleDeck(null);
        deck.SetSeed(159001);

        Card c1 = CreateDummyCard(1);
        Card c2 = CreateDummyCard(2);
        Card c3 = CreateDummyCard(3);
        Card c4 = CreateDummyCard(4);

        const int trials = 24000;
        for (int t = 0; t < trials; t++)
        {
            deck.drawPile.Clear();
            deck.drawPile.Add(c1);
            deck.drawPile.Add(c2);
            deck.drawPile.Add(c3);
            deck.drawPile.Add(c4);

            deck.ShuffleDrawPile(suppressEvent: true);

            int permKey = deck.drawPile[0].runtimeID * 1000
                        + deck.drawPile[1].runtimeID * 100
                        + deck.drawPile[2].runtimeID * 10
                        + deck.drawPile[3].runtimeID;

            if (counts.TryGetValue(permKey, out int existing))
            {
                counts[permKey] = existing + 1;
            }
            else
            {
                counts[permKey] = 1;
            }
        }

        Assert.AreEqual(24, counts.Count, "4! = 24개의 모든 순열이 최소 1회 이상 출현해야 합니다.");
        double expected = trials / 24.0;
        double chiSquare = 0.0;
        foreach (int observed in counts.Values)
        {
            double diff = observed - expected;
            chiSquare += (diff * diff) / expected;
        }

        Assert.Less(chiSquare, 41.6, $"4카드 24,000회 셔플 카이제곱 균일성 실패 (chi^2={chiSquare:F2} >= 41.6, df=23, p<0.01)");
    }

    [Test]
    public void BattleDeckAndPickRandomTargets_SameSeed_ReplaysIdentically_AndDoesNotPolluteUnityRandom()
    {
        UnityEngine.Random.InitState(424242);
        UnityEngine.Random.State savedState = UnityEngine.Random.state;

        var masterA = new System.Collections.Generic.List<Card>();
        var masterB = new System.Collections.Generic.List<Card>();
        for (int i = 1; i <= 12; i++)
        {
            masterA.Add(CreateDummyCard(i));
            masterB.Add(CreateDummyCard(i));
        }

        var deckA = new BattleDeck(null);
        var deckB = new BattleDeck(null);
        deckA.InitDeck(masterA, seed: 77777);
        deckB.InitDeck(masterB, seed: 77777);

        var tempData = new CardData { cardName = "temp_rng_card", stamina = 0 };
        deckA.CreateTemporaryCardToDrawPile(tempData, shuffle: true);
        deckB.CreateTemporaryCardToDrawPile(tempData, shuffle: true);

        Assert.AreEqual(deckA.drawPile.Count, deckB.drawPile.Count);
        for (int i = 0; i < deckA.drawPile.Count; i++)
        {
            Assert.AreEqual(deckA.drawPile[i].cardName, deckB.drawPile[i].cardName);
            Assert.AreEqual(deckA.drawPile[i].runtimeID >= 0, deckB.drawPile[i].runtimeID >= 0);
            if (deckA.drawPile[i].runtimeID >= 0)
            {
                Assert.AreEqual(deckA.drawPile[i].runtimeID, deckB.drawPile[i].runtimeID);
            }
        }

        var objs = new System.Collections.Generic.List<UnityEngine.GameObject>();
        try
        {
            var candidates = new System.Collections.Generic.List<Character>();
            for (int i = 0; i < 6; i++)
            {
                var go = new UnityEngine.GameObject($"RngTarget_{i}");
                objs.Add(go);
                candidates.Add(go.AddComponent<Character>());
            }

            var queryA = new BattleTargetQuery(null);
            var queryB = new BattleTargetQuery(null);
            queryA.SetRandomSeed(99999);
            queryB.SetRandomSeed(99999);

            var picksNoDupA = queryA.PickRandomTargets(candidates, 4, allowDuplicate: false);
            var picksNoDupB = queryB.PickRandomTargets(candidates, 4, allowDuplicate: false);
            CollectionAssert.AreEqual(picksNoDupA, picksNoDupB);

            var picksDupA = queryA.PickRandomTargets(candidates, 5, allowDuplicate: true);
            var picksDupB = queryB.PickRandomTargets(candidates, 5, allowDuplicate: true);
            CollectionAssert.AreEqual(picksDupA, picksDupB);

            // 전역 UnityEngine.Random 상태가 전혀 오염되지 않았는지 검증
            UnityEngine.Random.State afterState = UnityEngine.Random.state;
            Assert.AreEqual(savedState, afterState, "BattleDeck 셔플 및 PickRandomTargets는 전역 UnityEngine.Random을 오염시키면 안 됩니다.");
        }
        finally
        {
            for (int i = objs.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(objs[i]);
            }
        }
    }

    private static Character CreateInitializedCharacter(string name, CharacterFaction faction, System.Collections.Generic.List<UnityEngine.GameObject> created)
    {
        var go = new UnityEngine.GameObject(name);
        created.Add(go);
        Character c = go.AddComponent<Character>();
        var awakeMethod = typeof(Character).GetMethod(
            "Awake",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        awakeMethod?.Invoke(c, null);
        c.faction = faction;
        c.InitializeStat(new CharacterStat
        {
            maxHealth = 100f,
            maxStamina = 100f,
            staminaRegenPerSecond = 10f,
            moveStaminaCost = 4
        });
        return c;
    }

    private class SimpleDummyController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public SimpleDummyController(Character character) => controlledCharacter = character;
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }

    private class EraseOrExhaustOnDiscardListener : IOnDiscardCard
    {
        private readonly BattleDeck _deck;
        private readonly Card _cardToErase;
        private readonly Card _cardToExhaust;

        public EraseOrExhaustOnDiscardListener(BattleDeck deck, Card cardToErase, Card cardToExhaust)
        {
            _deck = deck;
            _cardToErase = cardToErase;
            _cardToExhaust = cardToExhaust;
        }

        public void OnDiscardCard(EventStructs.CardInfo info)
        {
            if (info == null || info.card == null) return;
            if (ReferenceEquals(info.card, _cardToErase))
            {
                _deck.EraseCard(info.card);
            }
            else if (ReferenceEquals(info.card, _cardToExhaust))
            {
                _deck.ExhaustCard(info.card);
            }
        }
    }

    private class EraseOnExhaustListener : IOnExhaustCard
    {
        private readonly BattleDeck _deck;
        private readonly Card _targetCard;

        public EraseOnExhaustListener(BattleDeck deck, Card targetCard)
        {
            _deck = deck;
            _targetCard = targetCard;
        }

        public void OnExhaustCard(EventStructs.CardInfo info)
        {
            if (info != null && ReferenceEquals(info.card, _targetCard))
            {
                _deck.EraseCard(info.card);
            }
        }
    }

    private class BranchingMutualShieldListener : IOnAfterTakeShield
    {
        private readonly Character _self;
        private readonly Character _other;
        public int CallCount { get; private set; }

        public BranchingMutualShieldListener(Character self, Character other)
        {
            _self = self;
            _other = other;
        }

        public void OnAfterTakeShield(EventStructs.ShieldInfo info)
        {
            CallCount++;
            if (_other != null && !_other.isDead)
            {
                _other.TakeShield(_self, 1f);
            }
            if (_self != null && !_self.isDead)
            {
                _self.TakeShield(_self, 1f);
            }
        }
    }

    [Test]
    public void CardPlayAction_WithFull10CardHandAndExtraDrawOnPlay_DrawsAndResolvesWithoutDropping()
    {
        var created = new System.Collections.Generic.List<UnityEngine.GameObject>();
        var prevRun = RunManager.instance;
        BattleManager bm = null;
        try
        {
            var runGo = new UnityEngine.GameObject("Run_Card157_ExtraDraw");
            created.Add(runGo);
            RunManager runManager = runGo.AddComponent<RunManager>();
            typeof(RunManager).GetProperty("instance").SetValue(null, runManager);

            bm = new BattleManager();
            bm.Initialize();
            typeof(RunManager).GetProperty("battleManager").SetValue(runManager, bm);

            Character caster = CreateInitializedCharacter("Caster_ExtraDraw157", CharacterFaction.Player, created);
            Character enemy = CreateInitializedCharacter("Enemy_ExtraDraw157", CharacterFaction.Enemy, created);

            bm.InitBattle(
                new System.Collections.Generic.List<ICharacterController> { new SimpleDummyController(caster) },
                new System.Collections.Generic.List<ICharacterController> { new SimpleDummyController(enemy) });
            bm.StartCombat();
            // InitBattle -> InitCombatant가 시작 스태미나를 초기화하므로 전투 시작 이후 시전 스태미나를 부여
            caster.curStamina = 100f;

            // GameSceneManager.player 미설정 상태에서도 ResolveOwnerBattleDeck() -> activeBattleDeck 경로로 동작 검증
            var deck = new BattleDeck(caster);
            var playedData = new CardData { cardName = "extra_draw_card", stamina = 10, cardType = "Skill", targetType = "Self" };
            Card playedCard = new Card(playedData, caster, null, -15701);
            var extraDrawUpgrade = new CardUpgradeOptionData { upgradeId = "test_extra_draw_1", extraDraw = 1 };
            var pool = new System.Collections.Generic.Dictionary<string, CardUpgradeOptionData>
            {
                { extraDrawUpgrade.upgradeId, extraDrawUpgrade }
            };
            Assert.IsTrue(playedCard.ApplyBranchUpgrade(extraDrawUpgrade.upgradeId, pool));
            Assert.AreEqual(1, playedCard.ExtraDrawOnPlay);

            deck.hand.Add(playedCard);
            for (int i = 2; i <= BattleDeck.MaxHandSize; i++)
            {
                deck.hand.Add(CreateDummyCard(i));
            }
            Assert.AreEqual(BattleDeck.MaxHandSize, deck.hand.Count);

            Card drawTarget = CreateDummyCard(999);
            deck.drawPile.Add(drawTarget);

            var action = new CardPlayAction(caster, playedCard, new System.Collections.Generic.List<Character>(), UnityEngine.Vector2Int.zero);
            var routine = action.ExecuteRoutine();
            int steps = 0;
            while (routine.MoveNext() && ++steps < 100) { }
            Assert.Less(steps, 100);

            Assert.AreEqual(BattleDeck.MaxHandSize, deck.hand.Count, "10장 손패에서 ExtraDrawOnPlay 시전 시 Limbo 이동으로 드로우 1장이 정상 합류해야 합니다.");
            Assert.IsTrue(deck.hand.Contains(drawTarget), "드로우 더미의 카드가 손패에 정상 드로우되어야 합니다.");
            Assert.IsFalse(deck.hand.Contains(playedCard));
            Assert.AreEqual(0, deck.resolvingZone.Count);
            Assert.AreEqual(1, deck.discardPile.Count);
            Assert.AreSame(playedCard, deck.discardPile[0]);

            deck.DisposeDeck(suppressEvents: true);
        }
        finally
        {
            bm?.Dispose();
            typeof(RunManager).GetProperty("instance").SetValue(null, prevRun);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
            }
            CombatFacing.ClearActiveCastSession();
            CombatResolutionBarrier.ResetAll();
        }
    }

    [Test]
    public void DiscardHand_WhenOnDiscardListenerErasesOrExhaustsCard_DoesNotResurrectOrOverwriteZone()
    {
        var created = new System.Collections.Generic.List<UnityEngine.GameObject>();
        try
        {
            Character owner = CreateInitializedCharacter("DiscardHandOwner157", CharacterFaction.Player, created);
            var deck = new BattleDeck(owner);

            Card cardToErase = CreateDummyCard(201);
            Card cardToExhaust = CreateDummyCard(202);
            Card cardNormal = CreateDummyCard(203);
            deck.hand.Add(cardToErase);
            deck.hand.Add(cardToExhaust);
            deck.hand.Add(cardNormal);

            owner.eventBus.Add<IOnDiscardCard>(new EraseOrExhaustOnDiscardListener(deck, cardToErase, cardToExhaust));

            deck.DiscardHand();

            Assert.IsTrue(cardToErase.IsDisposed, "OnDiscardCard에서 EraseCard된 카드는 폐기 상태여야 합니다.");
            Assert.AreEqual(0, CountOccurrences(deck.hand, cardToErase));
            Assert.AreEqual(0, CountOccurrences(deck.discardPile, cardToErase), "폐기된 카드가 discardPile로 부활하면 안 됩니다.");
            Assert.AreEqual(0, CountOccurrences(deck.exhaustPile, cardToErase));

            Assert.AreEqual(0, CountOccurrences(deck.discardPile, cardToExhaust), "OnDiscardCard에서 ExhaustCard된 카드가 discardPile로 덮어쓰여지면 안 됩니다.");
            Assert.AreEqual(1, CountOccurrences(deck.exhaustPile, cardToExhaust), "ExhaustCard된 카드는 exhaustPile에 유지되어야 합니다.");

            Assert.AreEqual(1, CountOccurrences(deck.discardPile, cardNormal));
            Assert.AreEqual(0, deck.hand.Count);

            deck.DisposeDeck(suppressEvents: true);
        }
        finally
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
            }
        }
    }

    [Test]
    public void DiscardCardAndExhaustCard_DisposedCardBeforeOrDuringEvent_NeverReentersPile()
    {
        var created = new System.Collections.Generic.List<UnityEngine.GameObject>();
        try
        {
            Character owner = CreateInitializedCharacter("DisposedGuardOwner157", CharacterFaction.Player, created);
            var deck = new BattleDeck(owner);

            // 1. 이미 Dispose된 카드는 DiscardCard/ExhaustCard 호출 시 어떤 존에도 재진입하면 안 됨
            Card preDisposed = CreateDummyCard(301);
            preDisposed.Dispose();
            deck.DiscardCard(preDisposed);
            deck.ExhaustCard(preDisposed);
            Assert.AreEqual(0, deck.discardPile.Count);
            Assert.AreEqual(0, deck.exhaustPile.Count);

            // 2. DiscardCard 이벤트 도중 EraseCard로 폐기된 카드는 discardPile에 삽입되면 안 됨
            Card eraseOnDiscard = CreateDummyCard(302);
            deck.hand.Add(eraseOnDiscard);
            owner.eventBus.Add<IOnDiscardCard>(new EraseOrExhaustOnDiscardListener(deck, eraseOnDiscard, null));
            deck.DiscardCard(eraseOnDiscard);
            Assert.IsTrue(eraseOnDiscard.IsDisposed);
            Assert.AreEqual(0, deck.hand.Count);
            Assert.AreEqual(0, deck.discardPile.Count, "OnDiscardCard 중 EraseCard된 카드가 discardPile에 재삽입되면 안 됩니다.");

            // 3. ExhaustCard 이벤트 도중 EraseCard로 폐기된 카드는 exhaustPile에 삽입되면 안 됨
            Card eraseOnExhaust = CreateDummyCard(303);
            deck.hand.Add(eraseOnExhaust);
            owner.eventBus.Add<IOnExhaustCard>(new EraseOnExhaustListener(deck, eraseOnExhaust));
            deck.ExhaustCard(eraseOnExhaust);
            Assert.IsTrue(eraseOnExhaust.IsDisposed);
            Assert.AreEqual(0, deck.hand.Count);
            Assert.AreEqual(0, deck.exhaustPile.Count, "OnExhaustCard 중 EraseCard된 카드가 exhaustPile에 재삽입되면 안 됩니다.");

            deck.DisposeDeck(suppressEvents: true);
        }
        finally
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
            }
        }
    }

    [Test]
    public void NonDamagePipeline_TwoWayBranchingMutualTrigger_StopsAt64ChainCapWithoutHang()
    {
        var created = new System.Collections.Generic.List<UnityEngine.GameObject>();
        try
        {
            CombatResolutionBarrier.ResetAll();
            Character unitA = CreateInitializedCharacter("BranchShieldA", CharacterFaction.Player, created);
            Character unitB = CreateInitializedCharacter("BranchShieldB", CharacterFaction.Enemy, created);

            var listenerA = new BranchingMutualShieldListener(unitA, unitB);
            var listenerB = new BranchingMutualShieldListener(unitB, unitA);
            unitA.eventBus.Add<IOnAfterTakeShield>(listenerA);
            unitB.eventBus.Add<IOnAfterTakeShield>(listenerB);

            UnityEngine.TestTools.LogAssert.Expect(
                UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("비-피해 전투 파이프라인\\(TakeShield\\) 재귀 최대 상한\\(64회\\)을 초과"));

            unitA.TakeShield(unitA, 1f);

            Assert.AreEqual(
                CombatResolutionBarrier.MaxNonDamageRecursionDepth,
                listenerA.CallCount + listenerB.CallCount,
                "2-분기 상호 트리거에서도 누적 연쇄 횟수가 64회 상한에서 즉시 차단되어야 합니다.");
            Assert.AreEqual(0, CombatResolutionBarrier.NonDamageRecursionDepth);
            Assert.AreEqual(0, CombatResolutionBarrier.NonDamageChainCount);
        }
        finally
        {
            CombatResolutionBarrier.ResetAll();
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
            }
        }
    }

    [Test]
    public void RunManager_OnMapStateChanged_Battle_PropagatesIndependentDerivedSeedsToDeckPlayerAndEnemies()
    {
        UnityEngine.Random.InitState(515151);
        UnityEngine.Random.State savedState = UnityEngine.Random.state;

        var created = new System.Collections.Generic.List<UnityEngine.GameObject>();
        bool hadAudioManagerBefore = AudioManager.HasInstance;
        Player player = null;
        BattleManager bm = null;
        NPCUnitController enemyCtrl0 = null;
        NPCUnitController enemyCtrl1 = null;
        NPCUnitController replayEnemyCtrlA = null;
        NPCUnitController replayEnemyCtrlB = null;

        try
        {
            EditorTestResetUtility.ResetTransientSingletons();

            Character playerChar = CreateInitializedCharacter("Player_SeedProp159", CharacterFaction.Player, created);
            player = new Player(playerChar);
            for (int i = 1; i <= 10; i++)
            {
                player.deck.AddCard(new CardData { cardName = $"seed_card_{i}", displayName = $"카드{i}", cardType = "Attack", stamina = 10 });
            }

            var gsmGo = new UnityEngine.GameObject("GSM_SeedProp159");
            created.Add(gsmGo);
            GameSceneManager gsm = gsmGo.AddComponent<GameSceneManager>();
            gsm.player = player;
            EditorTestResetUtility.SetStaticBackingField<GameSceneManager>("instance", gsm);

            var runGo = new UnityEngine.GameObject("RunManager_SeedProp159");
            created.Add(runGo);
            RunManager runManager = runGo.AddComponent<RunManager>();
            EditorTestResetUtility.SetStaticBackingField<RunManager>("instance", runManager);

            bm = new BattleManager();
            bm.Initialize();
            typeof(RunManager).GetProperty("battleManager").SetValue(runManager, bm);
            runManager.currentStage = new StageManager();

            Character enemyChar0 = CreateInitializedCharacter("Enemy0_SeedProp159", CharacterFaction.Enemy, created);
            Character enemyChar1 = CreateInitializedCharacter("Enemy1_SeedProp159", CharacterFaction.Enemy, created);
            enemyCtrl0 = new NPCUnitController(enemyChar0, null);
            enemyCtrl1 = new NPCUnitController(enemyChar1, null);

            var enemyList = (System.Collections.Generic.List<ICharacterController>)typeof(StageManager)
                .GetField("_currentEnemyControllers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(runManager.currentStage);
            enemyList.Add(enemyCtrl0);
            enemyList.Add(enemyCtrl1);

            // 1. stageSeed != 0 경로: 덱·플레이어 타깃·적 AI별 독립 파생 시드 주입 및 동일 시드 리플레이 검증
            const int explicitStageSeed = 1592026;
            runManager.currentExploreNode = new ExploreNode(2, 1)
            {
                encounterData = new EncounterData
                {
                    encountType = EncountType.Battle,
                    stageSeed = explicitStageSeed,
                    mapDataId = "Temple_Battle_01",
                    battleDataId = "Act1_Battle_01"
                }
            };

            runManager.OnMapStateChanged(MapState.Battle);

            int expectedDeckSeed = unchecked((explicitStageSeed * 397) ^ 0x51F7D2A1);
            int expectedPlayerTargetSeed = unchecked((explicitStageSeed * 733) ^ 0x2C1B3C6D);
            int expectedEnemy0Seed = RunManager.DeriveEnemyTargetSeed(explicitStageSeed, 0);
            int expectedEnemy1Seed = RunManager.DeriveEnemyTargetSeed(explicitStageSeed, 1);

            Assert.AreEqual(expectedDeckSeed, player.battleDeck.CurrentSeed);
            Assert.AreEqual(expectedPlayerTargetSeed, runManager.playerBattleController.TargetQuery.CurrentRandomSeed);
            Assert.AreEqual(expectedEnemy0Seed, enemyCtrl0.CurrentRandomSeed);
            Assert.AreEqual(expectedEnemy1Seed, enemyCtrl1.CurrentRandomSeed);

            var distinctSeeds = new System.Collections.Generic.HashSet<int>
            {
                expectedDeckSeed,
                expectedPlayerTargetSeed,
                expectedEnemy0Seed,
                expectedEnemy1Seed
            };
            Assert.AreEqual(4, distinctSeeds.Count, "전투 덱·플레이어 타깃·적 AI 인덱스별 파생 시드는 서로 독립적이어야 합니다.");

            var firstRunOrder = new System.Collections.Generic.List<int>(player.battleDeck.drawPile.Count);
            for (int i = 0; i < player.battleDeck.drawPile.Count; i++)
            {
                firstRunOrder.Add(player.battleDeck.drawPile[i].runtimeID);
            }

            // 동일 시드로 전투 재진입 시 드로우 더미 초기 셔플 순서가 완전히 일치해야 함
            runManager.OnMapStateChanged(MapState.Battle);
            var replayOrder = new System.Collections.Generic.List<int>(player.battleDeck.drawPile.Count);
            for (int i = 0; i < player.battleDeck.drawPile.Count; i++)
            {
                replayOrder.Add(player.battleDeck.drawPile[i].runtimeID);
            }
            CollectionAssert.AreEqual(firstRunOrder, replayOrder, "동일 stageSeed로 전투 재시작 시 초기 덱 셔플 순서가 동일해야 합니다.");

            // 2. stageSeed == 0 폴백 경로: ComputeDeterministicStageSeed 기반 결정론 파생 검증
            runManager.currentExploreNode = new ExploreNode(3, 2)
            {
                encounterData = new EncounterData
                {
                    encountType = EncountType.Battle,
                    stageSeed = 0,
                    mapDataId = "Temple_Battle_02",
                    battleDataId = "Act1_Battle_02"
                }
            };

            runManager.OnMapStateChanged(MapState.Battle);

            int fallbackSeed = StageManager.ComputeDeterministicStageSeed(3, 2, "Temple_Battle_02", "Act1_Battle_02");
            Assert.AreEqual(unchecked((fallbackSeed * 397) ^ 0x51F7D2A1), player.battleDeck.CurrentSeed);
            Assert.AreEqual(unchecked((fallbackSeed * 733) ^ 0x2C1B3C6D), runManager.playerBattleController.TargetQuery.CurrentRandomSeed);
            Assert.AreEqual(RunManager.DeriveEnemyTargetSeed(fallbackSeed, 0), enemyCtrl0.CurrentRandomSeed);
            Assert.AreEqual(RunManager.DeriveEnemyTargetSeed(fallbackSeed, 1), enemyCtrl1.CurrentRandomSeed);

            // 3. NPCUnitController.SetRandomSeed 주입 시 TargetQuery.PickRandomTargets 리플레이 결정론 검증
            var candidateTargets = new System.Collections.Generic.List<Character>
            {
                playerChar,
                CreateInitializedCharacter("Ally1_SeedProp159", CharacterFaction.Player, created),
                CreateInitializedCharacter("Ally2_SeedProp159", CharacterFaction.Player, created),
                CreateInitializedCharacter("Ally3_SeedProp159", CharacterFaction.Player, created)
            };

            replayEnemyCtrlA = new NPCUnitController(enemyChar0, null);
            replayEnemyCtrlB = new NPCUnitController(enemyChar1, null);
            replayEnemyCtrlA.SetRandomSeed(expectedEnemy0Seed);
            replayEnemyCtrlB.SetRandomSeed(expectedEnemy0Seed);

            CollectionAssert.AreEqual(
                replayEnemyCtrlA.TargetQuery.PickRandomTargets(candidateTargets, 3, allowDuplicate: false),
                replayEnemyCtrlB.TargetQuery.PickRandomTargets(candidateTargets, 3, allowDuplicate: false));
            CollectionAssert.AreEqual(
                replayEnemyCtrlA.TargetQuery.PickRandomTargets(candidateTargets, 5, allowDuplicate: true),
                replayEnemyCtrlB.TargetQuery.PickRandomTargets(candidateTargets, 5, allowDuplicate: true));

            Assert.AreEqual(savedState, UnityEngine.Random.state, "RunManager 시드 전파 및 적 TargetQuery 추첨은 전역 UnityEngine.Random을 오염시키면 안 됩니다.");
        }
        finally
        {
            replayEnemyCtrlA?.Dispose();
            replayEnemyCtrlB?.Dispose();
            enemyCtrl0?.Dispose();
            enemyCtrl1?.Dispose();
            bm?.Dispose();
            player?.Dispose();

            if (!hadAudioManagerBefore && AudioManager.HasInstance && AudioManager.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(AudioManager.Instance.gameObject);
            }

            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i] != null) UnityEngine.Object.DestroyImmediate(created[i]);
            }

            EditorTestResetUtility.ResetTransientSingletons();
        }
    }

    [Test]
    public void BattleDeck_DrawDiscardReshuffleCycle_SameSeed_ReplaysIdentically_AndDoesNotPolluteUnityRandom()
    {
        UnityEngine.Random.InitState(626262);
        UnityEngine.Random.State savedState = UnityEngine.Random.state;

        var masterA = new System.Collections.Generic.List<Card>();
        var masterB = new System.Collections.Generic.List<Card>();
        var masterOther = new System.Collections.Generic.List<Card>();
        for (int i = 1; i <= 12; i++)
        {
            masterA.Add(CreateDummyCard(i));
            masterB.Add(CreateDummyCard(i));
            masterOther.Add(CreateDummyCard(i));
        }

        var deckA = new BattleDeck(null);
        var deckB = new BattleDeck(null);
        var deckOther = new BattleDeck(null);
        deckA.InitDeck(masterA, seed: 159999);
        deckB.InitDeck(masterB, seed: 159999);
        deckOther.InitDeck(masterOther, seed: 159998);

        var sequenceA = new System.Collections.Generic.List<int>();
        var sequenceOther = new System.Collections.Generic.List<int>();

        // 12장 덱에서 5장씩 6턴 진행하여 복수 회 버림패 -> 드로우 더미 재셔플 사이클 검증
        for (int turn = 0; turn < 6; turn++)
        {
            deckA.DrawCards(5);
            deckB.DrawCards(5);
            deckOther.DrawCards(5);

            Assert.AreEqual(deckA.hand.Count, deckB.hand.Count, $"턴 {turn} 손패 수 불일치");
            for (int i = 0; i < deckA.hand.Count; i++)
            {
                Assert.AreEqual(deckA.hand[i].runtimeID, deckB.hand[i].runtimeID, $"턴 {turn} 손패[{i}] 리플레이 불일치");
                sequenceA.Add(deckA.hand[i].runtimeID);
                sequenceOther.Add(deckOther.hand[i].runtimeID);
            }

            Assert.AreEqual(deckA.drawPile.Count, deckB.drawPile.Count, $"턴 {turn} 드로우 더미 수 불일치");
            for (int i = 0; i < deckA.drawPile.Count; i++)
            {
                Assert.AreEqual(deckA.drawPile[i].runtimeID, deckB.drawPile[i].runtimeID, $"턴 {turn} 드로우 더미[{i}] 리플레이 불일치");
            }

            deckA.DiscardHand();
            deckB.DiscardHand();
            deckOther.DiscardHand();

            Assert.AreEqual(deckA.discardPile.Count, deckB.discardPile.Count, $"턴 {turn} 버림 더미 수 불일치");
            for (int i = 0; i < deckA.discardPile.Count; i++)
            {
                Assert.AreEqual(deckA.discardPile[i].runtimeID, deckB.discardPile[i].runtimeID, $"턴 {turn} 버림 더미[{i}] 리플레이 불일치");
            }
        }

        bool anyDifference = false;
        for (int i = 0; i < sequenceA.Count; i++)
        {
            if (sequenceA[i] != sequenceOther[i])
            {
                anyDifference = true;
                break;
            }
        }
        Assert.IsTrue(anyDifference, "서로 다른 시드는 재셔플 사이클에서 다른 드로우 시퀀스를 생성해야 합니다.");
        Assert.AreEqual(savedState, UnityEngine.Random.state, "DrawCards->DiscardHand->재셔플 사이클은 전역 UnityEngine.Random을 오염시키면 안 됩니다.");
    }
}
