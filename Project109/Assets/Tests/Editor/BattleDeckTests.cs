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
}
