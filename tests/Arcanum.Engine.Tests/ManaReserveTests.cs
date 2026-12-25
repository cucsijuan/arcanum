// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Mana sources the rest of a cost also needs: only as many as needed are kept back while the mana is paid, whichever the mana can be
/// paid without, and the ones the player picked for the cost whenever that is possible.
/// </summary>
public class ManaReserveTests
{
    /// <summary>An artifact that sacrifices itself for one mana of the given type.</summary>
    private static CardDefinition Coin(string name, ManaType type) => new()
    {
        Name = name, Types = CardType.Artifact, SacrificeForMana = true, ExtraManaOptions = new[] { new ManaOption(new[] { type }) },
    };

    private static CardDefinition ManaBear(string name, ManaType type) =>
        Creature(name, 1, 1, Keyword.Haste) with { ExtraManaOptions = new[] { new ManaOption(new[] { type }) } };

    /// <summary>An enchantment with "[cost]: You gain 5 life."</summary>
    private static CardDefinition Shrine(string mana, ExtraCost? extra, Func<AbilityCost, AbilityCost>? change = null, CardDefinition? on = null)
    {
        var cost = new AbilityCost(ManaCost.Parse(mana)) { Extra = extra };
        return (on ?? new CardDefinition { Name = "Shrine", Types = CardType.Enchantment }) with
        {
            Abilities = new AbilityDefinition[]
            {
                new ActivatedAbility { Cost = change?.Invoke(cost) ?? cost, Text = "Gain", Effects = new Effect[] { new GainLife(5, Subject.You) } },
            },
        };
    }

    private static readonly ObjectFilter Artifact = new(CardType.Artifact);

    /// <summary>Player 0 activates the shrine's ability whenever it is offered; returns how many times it was activated.</summary>
    private static async Task<int> ActivationsAsync(Scenario s, CardId shrine, int most = 99)
    {
        int times = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (times >= most || legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == shrine) is not { } activate) return PassPriority.Instance;
            times++;
            return activate;
        };
        await s.RunUntilTurn();
        return times;
    }

    private static bool Here(Scenario s, CardId id) => s.Game.State.Battlefield.Contains(id);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)] // one gives the mana, the other is sacrificed
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    public async Task OneOfTheCoinsPaysAndAnotherIsSacrificed(int coins, int activations)
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{1}", new ExtraCost(Sacrifice: Artifact)));
        for (int i = 0; i < coins; i++) s.Add(P0, Coin("Coin", ManaType.Red));
        Assert.Equal(activations, await ActivationsAsync(s, shrine));
        Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(coins - 2 * activations, s.Game.State.Battlefield.Select(s.Card).Count(c => c.Name == "Coin"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCoinTheManaNeedsIsNotTheOneKeptBack(bool redFirst)
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{R}", new ExtraCost(Sacrifice: Artifact)));
        var first = s.Add(P0, Coin(redFirst ? "Red Coin" : "Blue Coin", redFirst ? ManaType.Red : ManaType.Blue));
        var second = s.Add(P0, Coin(redFirst ? "Blue Coin" : "Red Coin", redFirst ? ManaType.Blue : ManaType.Red));
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.False(Here(s, first) || Here(s, second));
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ThePickedCoinIsTheOneSacrificedAndItGivesNoMana()
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{1}", new ExtraCost(Sacrifice: Artifact)));
        var coins = Enumerable.Range(0, 3).Select(_ => s.Add(P0, Coin("Coin", ManaType.Red))).ToList();
        int asked = 0;
        ManaPaymentRequest? payment = null;
        s.Attacker.Choose = (_, _) => { asked++; return new[] { coins[1] }; };
        s.Attacker.Pay = (_, r) => { payment = r; return r.SuggestedTaps; };
        Assert.Equal(1, await ActivationsAsync(s, shrine, most: 1));
        Assert.Equal(1, asked);
        Assert.Equal(new[] { coins[0], coins[2] }, payment!.Sources.Select(o => o.Source).OrderBy(id => id.Value));
        Assert.False(Here(s, coins[1]));
    }

    [Fact]
    public async Task CoinsWithDifferentNamesAreKeptBackForACostThatAsksForThem()
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{1}", new ExtraCost(Sacrifice: Artifact, SacrificeCount: 2) { SacrificeDifferentNames = true }));
        s.Add(P0, Coin("Coin", ManaType.Red));
        s.Add(P0, Coin("Coin", ManaType.Red));
        Assert.Equal(0, await ActivationsAsync(s, shrine));

        s = new Scenario();
        shrine = s.Add(P0, Shrine("{1}", new ExtraCost(Sacrifice: Artifact, SacrificeCount: 2) { SacrificeDifferentNames = true }));
        s.Add(P0, Coin("Coin", ManaType.Red));
        s.Add(P0, Coin("Coin", ManaType.Red));
        s.Add(P0, Coin("Medal", ManaType.Red));
        s.Attacker.Choose = (_, r) => r.Options.GroupBy(o => o.Name).Select(g => g.First().Id).Take(r.Min).ToList();
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task OneManaCreatureIsTappedForManaAndAnotherForTheCost(int bears, int activations)
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{1}", new ExtraCost { TapCreatures = new ObjectFilter(CardType.Creature), TapCount = 1 }));
        for (int i = 0; i < bears; i++) s.Add(P0, ManaBear("Mana Bear", ManaType.Green));
        Assert.Equal(activations, await ActivationsAsync(s, shrine));
        Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task OneCoinIsReturnedOrExiledAndAnotherPays(int coins, int activations)
    {
        foreach (var extra in new[] { new ExtraCost { ReturnToHand = Artifact, ReturnToHandCount = 1 }, new ExtraCost { ExileYouControl = Artifact, ExileYouControlCount = 1 } })
        {
            var s = new Scenario();
            var shrine = s.Add(P0, Shrine("{1}", extra));
            for (int i = 0; i < coins; i++) s.Add(P0, Coin("Coin", ManaType.Red));
            Assert.Equal(activations, await ActivationsAsync(s, shrine, most: 1));
            Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task ASourceSacrificedForItsOwnAbilityCannotAlsoPayForIt(bool land, int activations)
    {
        var s = new Scenario();
        var coin = s.Add(P0, Shrine("{1}", null, c => c with { SacrificeSelf = true }, Coin("Coin", ManaType.Red)));
        if (land) s.Lands(P0, 1);
        Assert.Equal(activations, await ActivationsAsync(s, coin));
        Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task XIsAtMostWhatCanBePaidWithTheSacrificeKeptBack()
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{X}", new ExtraCost(Sacrifice: Artifact)));
        for (int i = 0; i < 3; i++) s.Add(P0, Coin("Coin", ManaType.Red));
        int? most = null;
        s.Attacker.Number = (_, r) => { most = r.Max; return r.Max; };
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.Equal(2, most);
        Assert.DoesNotContain(s.Game.State.Battlefield.Select(s.Card), c => c.Name == "Coin");
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task ASpellWithASacrificeCostIsPaidTheSameWay(int coins, int casts)
    {
        var s = new Scenario();
        var spell = s.InHand(P0, new CardDefinition
        {
            Name = "Offering", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Sorcery, AdditionalCost = new ExtraCost(Sacrifice: Artifact),
        });
        // The last coin is the red one: the first has to be the one sacrificed.
        for (int i = 0; i < coins; i++) s.Add(P0, Coin(i == 0 ? "Blue Coin" : "Red Coin", i == 0 ? ManaType.Blue : ManaType.Red));
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) ?? (PlayerAction)PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(casts, s.Game.Log.OfType<SpellCast>().Count());
        Assert.Equal(coins - 2 * casts, s.Game.State.Battlefield.Select(s.Card).Count(c => c.Is(CardType.Artifact)));
    }

    /// <summary>A land with "{T}, Remove any number of [kind] counters from this: Add {R} for each" (or that much mana in any combination of two colors).</summary>
    private static CardId Storage(Scenario s, int counters, bool combination = false, CounterKind kind = CounterKind.Charge)
    {
        var id = s.Add(P0, new CardDefinition
        {
            Name = "Storage", Types = CardType.Land,
            ExtraManaOptions = new[] { new ManaOption(combination ? new[] { ManaType.Red, ManaType.Green } : new[] { ManaType.Red }) { RemovesCounters = kind, Combination = combination } },
        });
        s.Card(id).Counters[kind] = counters;
        return id;
    }

    private static ExtraCost Counters(int count, bool fromOne = false, bool different = false) => new()
    {
        RemoveCountersFromYourCreatures = count, RemoveCountersFrom = new ObjectFilter(CardType.Land), RemoveCountersKind = CounterKind.Charge,
        RemoveCountersFromOne = fromOne, RemoveCountersFromDifferent = different,
    };

    [Theory]
    [InlineData("{2}", 1, 3, 1, false)] // two for mana, one for the cost
    [InlineData("{2}", 1, 3, 1, true)]
    [InlineData("{2}", 1, 2, 0, false)]
    [InlineData("{2}", 1, 2, 0, true)]
    [InlineData("{1}", 2, 3, 1, false)]
    [InlineData("{1}", 3, 3, 0, false)]
    [InlineData("{R}{R}{R}", 2, 5, 1, true)]
    public async Task ASourceGivesTheCountersTheCostDoesNotNeed(string mana, int removed, int counters, int activations, bool combination)
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine(mana, Counters(removed)));
        var storage = Storage(s, counters, combination);
        ManaPaymentRequest? payment = null;
        s.Attacker.Pay = (_, r) => { payment = r; return r.SuggestedTaps; };
        Assert.Equal(activations, await ActivationsAsync(s, shrine));
        Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(activations == 0 ? counters : counters - removed - ManaCost.Parse(mana).ManaValue, s.Card(storage).CounterCount(CounterKind.Charge));
        if (activations > 0) Assert.Equal(counters - removed, Assert.Single(payment!.Sources).Amount);
    }

    [Theory]
    [InlineData(false, false)] // one left on each, or two on either
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheCountersLeftAreWhereTheCostCanTakeThem(bool fromOne, bool different)
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{4}", Counters(2, fromOne, different)));
        var first = Storage(s, 3);
        var second = Storage(s, 3);
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.Equal(0, s.Card(first).CounterCount(CounterKind.Charge) + s.Card(second).CounterCount(CounterKind.Charge));

        s = new Scenario();
        shrine = s.Add(P0, Shrine("{5}", Counters(2, fromOne, different)));
        Storage(s, 3);
        Storage(s, 3);
        Assert.Equal(0, await ActivationsAsync(s, shrine));
    }

    [Theory]
    [InlineData(1, 0)] // three counters: two for mana and two for the cost don't fit
    [InlineData(2, 1)]
    public async Task TwoCountersFromOneOrFromDifferentPermanents(int onSecond, int activations)
    {
        foreach (bool fromOne in new[] { true, false })
        {
            var s = new Scenario();
            var shrine = s.Add(P0, Shrine("{2}", Counters(2, fromOne, !fromOne)));
            Storage(s, 2);
            Storage(s, onSecond);
            Assert.Equal(activations, await ActivationsAsync(s, shrine));
        }
    }

    [Fact]
    public async Task CountersOfAnotherKindAreAllForMana()
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{3}", Counters(1)));
        var storage = Storage(s, 3, kind: CounterKind.Oil);
        s.Card(storage).Counters[CounterKind.Charge] = 1;
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.Equal(0, s.Card(storage).Counters.Values.Sum());
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(2, 0)]
    public async Task ACostThatTakesCountersFromItsOwnSourceLeavesThemOnIt(int counters, int activations)
    {
        var s = new Scenario();
        var storage = s.Add(P0, Shrine("{2}", null, c => c with { RemoveCounters = 1, RemoveCounterKind = CounterKind.Charge }, new CardDefinition
        {
            Name = "Storage", Types = CardType.Land, ExtraManaOptions = new[] { new ManaOption(new[] { ManaType.Red }) { RemovesCounters = CounterKind.Charge } },
        }));
        s.Card(storage).Counters[CounterKind.Charge] = counters;
        Assert.Equal(activations, await ActivationsAsync(s, storage));
        Assert.Equal(20 + 5 * activations, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACoinWithCountersIsKeptWhenAnotherSourceNeedsItsOwn()
    {
        // {3}: the land gives its three only if the two for the cost come from the coin, which then gives no mana.
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{3}", Counters(2) with { RemoveCountersFrom = new ObjectFilter() }));
        var coin = s.Add(P0, Coin("Coin", ManaType.Red));
        s.Card(coin).Counters[CounterKind.Charge] = 2;
        var storage = Storage(s, 3);
        Assert.Equal(1, await ActivationsAsync(s, shrine));
        Assert.True(Here(s, coin));
        Assert.Equal(0, s.Card(coin).CounterCount(CounterKind.Charge) + s.Card(storage).CounterCount(CounterKind.Charge));
    }

    [Fact]
    public async Task MoreCountersThanOfferedAreNotAccepted()
    {
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{2}", Counters(1)));
        var storage = Storage(s, 3);
        s.Attacker.Pay = (_, r) => new[] { new ManaTap(storage, ManaType.Red) { Amount = 3 } };
        await Assert.ThrowsAnyAsync<Exception>(() => ActivationsAsync(s, shrine));
    }

    [Fact]
    public async Task ManyDifferentSourcesAreDecidedQuickly()
    {
        // {U}{U} can't be paid by any of them: every way of keeping five back must not be tried.
        var s = new Scenario();
        var shrine = s.Add(P0, Shrine("{U}{U}", new ExtraCost { TapCreatures = new ObjectFilter(CardType.Creature), TapCount = 5 }));
        for (int i = 0; i < 18; i++) s.Add(P0, ManaBear($"Mana Bear {i}", i % 2 == 0 ? ManaType.Green : ManaType.Red));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(0, await ActivationsAsync(s, shrine));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"It took {clock.Elapsed}.");
    }
}
