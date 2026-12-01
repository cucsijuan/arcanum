// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Scripts;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Disguise (702.168), cloak (701.58), suspect (701.60) and unleash (702.98): face-down 2/2s with ward {2}, the suspected
/// designation (menace, can't block) and the optional +1/+1 counter that stops a creature from blocking.
/// </summary>
public class DisguiseAndSuspectTests
{
    private static CardDefinition Scripted(CardDefinition card, string json)
    {
        var script = CardScriptParser.Parse(json);
        return script.ApplyTo(card with { Abilities = script.Abilities, Spell = script.Spell ?? card.Spell });
    }

    private static void NoAttacks(Scenario s) => s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();

    /// <summary>A creature with disguise: cast face down for {3}, turned face up for {2}{R}.</summary>
    private static CardDefinition Masked() => new()
    {
        Name = "Masked Brute",
        ManaCost = ManaCost.Parse("{4}{R}{R}"),
        Types = CardType.Creature,
        Power = 5,
        Toughness = 5,
        Keywords = new[] { "Trample" },
        Disguise = ManaCost.Parse("{2}{R}"),
    };

    [Fact]
    public async Task ADisguisedCreatureIsAFaceDown2of2WithWard2()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Lands(P0, 3);
        var id = s.InHand(P0, Masked());
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(id);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.True(card.TurnedFaceDown);
        Assert.Equal(2, card.Power);
        Assert.False(card.Has(Keyword.Trample));
        Assert.Equal(ManaCost.Parse("{2}"), card.Definition.WardMana);
    }

    [Fact]
    public async Task ADisguisedCreatureTurnsFaceUpForItsDisguiseCostAndLosesTheWard()
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Lands(P0, 3);
        var id = s.InHand(P0, Masked());
        var turned = new List<TurnedFaceUp>();
        s.Game.EventRaised += e => { if (e is TurnedFaceUp t) turned.Add(t); };
        s.Attacker.Act = (_, legal) =>
            legal.Contains(new TurnFaceUp(id)) ? new TurnFaceUp(id)
            : legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn(4);
        var card = s.Card(id);
        Assert.False(card.TurnedFaceDown);
        Assert.Equal("Masked Brute", card.Name);
        Assert.Equal(5, card.Power);
        Assert.True(card.Has(Keyword.Trample));
        Assert.Null(card.Definition.WardMana);
        Assert.Single(turned);
    }

    [Fact]
    public async Task CloakPutsTheTopCardFaceDownWithWardAndACreatureCardTurnsUpForItsManaCost()
    {
        var s = new Scenario();
        NoAttacks(s);
        var spell = s.InHand(P0, Scripted(new CardDefinition { Name = "Shroud", ManaCost = ManaCost.Parse("{U}"), Types = CardType.Sorcery },
            """{ "spell": { "effects": [ { "cloak": 1 } ], "text": "Cloak the top card of your library." } }"""));
        var top = s.InHand(P0, Creature("Hidden Bear", 2, 3));
        s.Add(P0, Arcanum.Cards.GenericCards.Island);
        bool stacked = false;
        var legalTurnUp = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, top); }
            legalTurnUp |= legal.Contains(new TurnFaceUp(top, ForManaCost: true));
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } cast ? cast : PassPriority.Instance;
        };
        s.Lands(P0, 2);
        await s.RunUntilTurn(3);
        var card = s.Card(top);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.True(card.TurnedFaceDown && card.Cloaked);
        Assert.Equal(ManaCost.Parse("{2}"), card.Definition.WardMana);
        Assert.True(legalTurnUp);
    }

    [Fact]
    public async Task ASuspectedCreatureHasMenaceAndCantBlockUntilItsNoLongerSuspected()
    {
        var s = new Scenario();
        NoAttacks(s);
        var foe = s.Add(P1, Creature("Rival", 2, 2));
        var accuse = s.InHand(P0, Scripted(new CardDefinition { Name = "Accuse", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Instant },
            """{ "spell": { "targets": [ { "kind": "creature", "controller": "any", "text": "target creature" } ], "effects": [ { "suspect": "target" } ], "text": "Suspect target creature." } }"""));
        s.Add(P0, Arcanum.Cards.GenericCards.Mountain);
        var suspects = new List<Suspected>();
        s.Game.EventRaised += e => { if (e is Suspected su) suspects.Add(su); };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == accuse) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(foe);
        Assert.True(card.Suspected);
        Assert.True(card.Has(Keyword.Menace));
        Assert.True(card.Has(Keyword.CantBlock));
        Assert.Single(suspects);
    }

    [Fact]
    public async Task UnsuspectEndsTheDesignationAndTheSuspectedFilterSeesIt()
    {
        var s = new Scenario();
        NoAttacks(s);
        var mine = s.Add(P0, Creature("Witness", 2, 2));
        var both = s.InHand(P0, Scripted(new CardDefinition { Name = "Clear Name", ManaCost = ManaCost.Parse("{W}"), Types = CardType.Sorcery },
            """
            { "spell": { "effects": [
                { "suspect": { "each": { "kind": "creature", "controller": "you" } } },
                { "unsuspect": { "each": { "kind": "creature", "controller": "you", "suspected": true } } }
              ], "text": "Suspect each creature you control. Then they're no longer suspected." } }
            """));
        s.Add(P0, Arcanum.Cards.GenericCards.Plains);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == both) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(mine);
        Assert.False(card.Suspected);
        Assert.False(card.Has(Keyword.Menace));
        Assert.False(card.Has(Keyword.CantBlock));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnleashGivesAnOptionalCounterThatStopsBlocking(bool unleash)
    {
        var s = new Scenario();
        NoAttacks(s);
        s.Lands(P0, 2);
        var id = s.InHand(P0, Creature("Wild Hound", 2, 2) with { ManaCost = ManaCost.Parse("{1}{R}"), Keywords = new[] { "Unleash" } });
        s.Attacker.YesNo = (_, r) => r.Prompt.StartsWith("Unleash") ? unleash : true;
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == id) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        var card = s.Card(id);
        Assert.Equal(Zone.Battlefield, card.Zone);
        Assert.Equal(unleash ? 3 : 2, card.Power);
        Assert.Equal(unleash, card.Has(Keyword.CantBlock));
    }
}
