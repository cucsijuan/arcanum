// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Cards;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Tests;

public class ManaTests
{
    [Theory]
    [InlineData("{2}{G}{G}", 2, 2, 4)]
    [InlineData("{W}", 0, 1, 1)]
    [InlineData("{0}", 0, 0, 0)]
    [InlineData("", 0, 0, 0)]
    [InlineData("{10}{C}", 10, 1, 11)]
    public void ParsesManaCosts(string text, int generic, int pips, int manaValue)
    {
        var cost = ManaCost.Parse(text);
        Assert.Equal(generic, cost.Generic);
        Assert.Equal(pips, cost.Pips.Count);
        Assert.Equal(manaValue, cost.ManaValue);
    }

    [Fact]
    public void RoundTripsToString() => Assert.Equal("{3}{R}{R}", ManaCost.Parse("{3}{R}{R}").ToString());

    [Theory]
    [InlineData("{G/Q}")]
    [InlineData("{Q}")]
    [InlineData("2G")]
    public void RejectsUnsupportedSymbols(string text) => Assert.Throws<FormatException>(() => ManaCost.Parse(text));

    [Fact]
    public void ParsesXAndHybrid()
    {
        var cost = ManaCost.Parse("{X}{1}{G/W}{G}");
        Assert.Equal(1, cost.XCount);
        Assert.Equal(3, cost.ManaValue);
        Assert.Equal("{X}{1}{G/W}{G}", cost.ToString());
        Assert.Equal(ManaCost.Parse("{4}{G}{W}"), cost.WithX(3).Variants().ElementAt(1));
        Assert.Equal(new[] { "W", "G" }, cost.Colors());
    }

    private static GameState StateWithLands(params CardDefinition[] lands)
    {
        var player = new Player(new PlayerId(0), "P", 20);
        var state = new GameState(new[] { player, new Player(new PlayerId(1), "Q", 20) });
        int id = 1;
        foreach (var def in lands)
        {
            var card = new Card(new CardId(id++), def, player.Id) { Zone = Zone.Battlefield };
            state.Cards.Add(card.Id, card);
            state.Battlefield.Add(card.Id);
        }
        return state;
    }

    [Fact]
    public void PaysColoredPipsWithMatchingSources()
    {
        var state = StateWithLands(GenericCards.Mountain, GenericCards.Forest, GenericCards.Forest);
        var plan = ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{1}{G}{G}"));
        Assert.NotNull(plan);
        Assert.Equal(3, plan!.Taps.Count);
        Assert.Equal(2, plan.Taps.Count(t => t.Type == ManaType.Green));
    }

    [Fact]
    public void FailsWhenColorsAreMissing()
    {
        var state = StateWithLands(GenericCards.Mountain, GenericCards.Mountain, GenericCards.Forest);
        Assert.Null(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{G}{G}")));
    }

    [Fact]
    public void AnUnpayableCostWithManyLikeSourcesFailsQuickly()
    {
        // Two red symbols and one red source: before giving up, the forests mustn't be tried in every order (14! of them).
        var state = StateWithLands(Enumerable.Repeat(GenericCards.Forest, 14).Append(GenericCards.Mountain).ToArray());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{R}{R}")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.NotNull(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}{R}")));
    }

    [Fact]
    public void ACostOutOfReachWithManySourcesOfTwoManaFailsQuickly()
    {
        // 25 lands that each add two mana of one of three colors: 50 mana can be paid, 51 fails without trying every use of every land.
        var land = new CardDefinition
        {
            Name = "Prism Vale", Types = CardType.Land,
            ExtraManaOptions = new[] { new ManaOption(new[] { ManaType.Blue, ManaType.Black, ManaType.Red }, 2) },
        };
        var state = StateWithLands(Enumerable.Repeat(land, 25).ToArray());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(25, ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{49}{R}"))?.Taps.Count);
        Assert.Null(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{50}{R}")));
        Assert.Null(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{G}")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public void IgnoresTappedSources()
    {
        var state = StateWithLands(GenericCards.Forest, GenericCards.Forest);
        state.GetCard(new CardId(1)).Tapped = true;
        Assert.Null(ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{1}{G}")));
    }

    [Fact]
    public void UsesFloatingManaFirst()
    {
        var state = StateWithLands(GenericCards.Forest);
        state.GetPlayer(new PlayerId(0)).ManaPool.Add(ManaType.Red);
        var plan = ManaPayment.FindPlan(state, new PlayerId(0), ManaCost.Parse("{1}{G}"));
        Assert.NotNull(plan);
        Assert.Equal(new[] { ManaType.Red }, plan!.FromPool);
        Assert.Single(plan.Taps);
    }
}
