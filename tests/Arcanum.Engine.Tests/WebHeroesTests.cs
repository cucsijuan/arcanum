// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Rules first needed by a set of web-slinging heroes and its bonus cards: playing or casting from anywhere other than the hand,
/// mayhem on lands and mayhem given to graveyard cards, riot for a creature type, "each creature attacks a player other than you",
/// the legend rule switched off for a creature type, copies that gain haste, "your first or second card each turn", removing
/// counters of one kind from among all permanents, taking a card from a whole graveyard after a mill and web-slinging given to
/// spells. The cards are invented; their scripts use the same vocabulary as the module's.
/// </summary>
public class WebHeroesTests
{
    private static int _next;

    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle, string? power = null, string? toughness = null, params string[] keywords)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"hero-wh-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        if (keywords.Length > 0) fields["keywords"] = keywords;
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card, bool discardedNow = false)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        if (discardedNow) s.Card(id).DiscardedTurn = 1;
        return id;
    }

    private static CardDefinition Sorcery(string name, string manaCost, string effectsJson, string text) =>
        Scripted(name, "Sorcery", manaCost, $$"""{ "spell": { "effects": {{effectsJson}}, "text": "{{text}}" } }""", text);

    /// <summary>Player 0 casts <paramref name="card"/> once, as soon as it's offered.</summary>
    private static Func<bool> CastWhenOffered(Scenario s, CardId card)
    {
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!offered && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == card) is { } spell) { offered = true; return spell; }
            return PassPriority.Instance;
        };
        return () => offered;
    }

    // ------------------------------------------------------------------ not from the hand, mayhem

    private const string LandMayhemText = "Mayhem (You may play this card from your graveyard if you discarded it this turn. Timing rules still apply.)";

    [Fact]
    public async Task ALandWithMayhemIsPlayedFromTheGraveyardAndCountsAsNotFromTheHand()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Futurist", "Creature — Spider Human Hero", "{U}{R}", """
            { "abilities": [ { "trigger": "endStep", "if": "playedOrCastNotFromHandThisTurn", "effects": [ { "damage": 2, "to": "opponents" } ],
              "text": "At the beginning of your end step, if you've played a land or cast a spell this turn from anywhere other than your hand, this creature deals 2 damage to each opponent." } ] }
            """, "At the beginning of your end step, if you've played a land or cast a spell this turn from anywhere other than your hand, this creature deals 2 damage to each opponent.", "2", "3"));
        var hideout = PutInGraveyard(s, P0, Scripted("Test Hideout", "Land", "", """{ "abilities": [] }""", LandMayhemText, null, null, "Mayhem"), discardedNow: true);
        var stale = PutInGraveyard(s, P0, Scripted("Test Old Hideout", "Land", "", """{ "abilities": [] }""", LandMayhemText, null, null, "Mayhem"));
        bool staleOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            staleOffered |= legal.OfType<PlayLand>().Any(p => p.Card == stale);
            return legal.OfType<PlayLand>().FirstOrDefault(p => p.Card == hideout) is { } play ? play : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(hideout).Zone);
        Assert.False(staleOffered); // not discarded this turn
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task WithoutAPlayFromElsewhereTheEndStepConditionFails()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Futurist", "Creature — Spider Human Hero", "{U}{R}", """
            { "abilities": [ { "trigger": "endStep", "if": "playedOrCastNotFromHandThisTurn", "effects": [ { "damage": 2, "to": "opponents" } ],
              "text": "At the beginning of your end step, if you've played a land or cast a spell this turn from anywhere other than your hand, this creature deals 2 damage to each opponent." } ] }
            """, "At the beginning of your end step, if you've played a land or cast a spell this turn from anywhere other than your hand, this creature deals 2 damage to each opponent.", "2", "3"));
        var land = s.InHand(P0, GenericCards.Mountain);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<PlayLand>().FirstOrDefault(p => p.Card == land) is { } play ? play : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(land).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task GraveyardCardsGivenMayhemAreCastForTheirManaCost()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Test Schemer", "Legendary Creature — Goblin Human Villain", "{1}{B}{R}", """
            { "graveyardNonlandHaveMayhem": true, "abilities": [ { "static": { "affects": "self", "pump": [0, 0] }, "text": "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost." } ] }
            """, "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost.", "3", "3"));
        var spark = PutInGraveyard(s, P0, Sorcery("Test Spark", "{R}", """[ { "gainLife": 3 } ]""", "You gain 3 life."), discardedNow: true);
        var offered = CastWhenOffered(s, spark);
        await s.RunUntilTurn();
        Assert.True(offered());
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task GivenMayhemNeedsTheCardDiscardedThisTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Test Schemer", "Legendary Creature — Goblin Human Villain", "{1}{B}{R}", """
            { "graveyardNonlandHaveMayhem": true, "abilities": [ { "static": { "affects": "self", "pump": [0, 0] }, "text": "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost." } ] }
            """, "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost.", "3", "3"));
        var spark = PutInGraveyard(s, P0, Sorcery("Test Spark", "{R}", """[ { "gainLife": 3 } ]""", "You gain 3 life."));
        var offered = CastWhenOffered(s, spark);
        await s.RunUntilTurn();
        Assert.False(offered());
    }

    // ------------------------------------------------------------------ riot for a type, attack requirements, legend rule

    [Fact]
    public async Task OtherCreaturesOfATypeHaveRiotAsTheyEnter()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Scripted("Test Rebel", "Legendary Creature — Spider Human Hero", "{1}{R}", """
            { "otherSubtypeHaveRiot": "Spider", "abilities": [ { "static": { "affects": "creatures:you", "other": true, "subtype": "Spider", "keywords": ["Riot"] }, "text": "Other Spiders you control have riot." } ] }
            """, "Other Spiders you control have riot.", "2", "1"));
        var spider = s.InHand(P0, Creature("Test Spiderling", 1, 1) with { Subtypes = new[] { "Spider" } });
        var bear = s.InHand(P0, Creature("Test Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spider || c.Card == bear) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(spider).CounterCount(CounterKind.PlusOnePlusOne)); // riot: the counter
        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task EachCreatureAttacksAPlayerOtherThanTheCasterUntilTheirNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var foe = s.Add(P1, Creature("Test Brute", 2, 2));
        s.InHand(P0, Sorcery("Test Frenzy", "{R}", """[ { "eachCreatureMustAttackOthers": true } ]""",
            "Until your next turn, each creature attacks each combat if able and attacks a player other than you if able."));
        IReadOnlyList<AttackRequirement>? requirements = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (view, _, _) =>
        {
            requirements = view.AttackRequest!.Requirements;
            return view.AttackRequest!.Complete(new[] { new AttackDeclaration(foe, P0) });
        };
        await s.RunUntilTurn(3);
        Assert.NotNull(requirements);
        Assert.Contains(requirements!, r => r.Attacker == foe && r.Kind == AttackRequirementKind.Attacks);
        Assert.Contains(requirements!, r => r.Attacker == foe && r.Kind == AttackRequirementKind.AttacksPlayerOtherThan && r.Player == P0);
        Assert.Empty(s.Game.State.EachCreatureMustAttackOthers); // gone at the caster's next turn
    }

    private static CardDefinition Legend(string name, params string[] subtypes) =>
        Creature(name, 1, 1) with { Supertypes = Supertype.Legendary, Subtypes = subtypes };

    [Fact]
    public async Task TheLegendRuleDoesntApplyToTheNamedType()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Multiverse", "Enchantment", "{3}{R}{R}", """
            { "abilities": [ { "static": { "affects": "self", "pump": [0, 0], "noLegendRuleFor": { "subtype": "Spider" } }, "text": "The \"legend rule\" doesn't apply to Spiders you control." } ] }
            """, "The \"legend rule\" doesn't apply to Spiders you control."));
        var spiderA = s.Add(P0, Legend("Test Hero", "Spider", "Human"));
        var spiderB = s.Add(P0, Legend("Test Hero", "Spider", "Human"));
        var otherA = s.Add(P0, Legend("Test Villain", "Human"));
        var otherB = s.Add(P0, Legend("Test Villain", "Human"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(spiderA).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(spiderB).Zone);
        Assert.Single(new[] { otherA, otherB }, id => s.Card(id).Zone == Zone.Battlefield);
    }

    // ------------------------------------------------------------------ copies with haste, first or second card

    [Fact]
    public async Task ACopiedPermanentSpellCastFromElsewhereGainsHaste()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Test Schemer", "Legendary Creature — Goblin Human Villain", "{1}{B}{R}", """
            { "graveyardNonlandHaveMayhem": true, "abilities": [ { "static": { "affects": "self", "pump": [0, 0] }, "text": "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost." } ] }
            """, "Each nonland card in your graveyard has mayhem. The mayhem cost is equal to its mana cost.", "3", "3"));
        s.Add(P0, Scripted("Test Multiverse", "Enchantment", "{3}{R}{R}", """
            { "abilities": [ { "trigger": "castSpell", "filter": { "castNotFromHand": true }, "effects": [ { "may": "Copy that spell?", "oncePerTurn": true, "effects": [ { "copySpell": "triggered", "gainsHaste": true } ] } ],
              "text": "Whenever you cast a spell from anywhere other than your hand, you may copy it. If you do, you may choose new targets for the copy. If the copy is a permanent spell, it gains haste. Do this only once each turn." } ] }
            """, "Whenever you cast a spell from anywhere other than your hand, you may copy it. If you do, you may choose new targets for the copy. If the copy is a permanent spell, it gains haste. Do this only once each turn."));
        var cub = PutInGraveyard(s, P0, Creature("Test Cub", 2, 2) with { ManaCost = ManaCost.Parse("{R}") }, discardedNow: true);
        var offered = CastWhenOffered(s, cub);
        await s.RunUntilTurn();
        Assert.True(offered());
        var cubs = s.Game.State.Battlefield.Where(id => s.Card(id).Name == "Test Cub").ToList();
        Assert.Equal(2, cubs.Count);
        var copy = Assert.Single(cubs, id => id != cub);
        Assert.True(s.Card(copy).Has(Keyword.Haste));
        Assert.False(s.Card(cub).Has(Keyword.Haste));
    }

    [Fact]
    public async Task TriggersOnTheFirstAndSecondCardDrawnEachTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var inventor = s.Add(P0, Scripted("Test Inventor", "Legendary Creature — Human Scientist Villain", "{U}", """
            { "abilities": [ { "trigger": "draw", "nth": 2, "nthOrEarlier": true, "effects": [ { "counters": 1, "kind": "ingenuity", "what": "self" } ],
              "text": "Whenever you draw your first or second card each turn, put an ingenuity counter on this creature." } ] }
            """, "Whenever you draw your first or second card each turn, put an ingenuity counter on this creature.", "0", "2"));
        var study = s.InHand(P0, Sorcery("Test Study", "{R}", """[ { "draw": 3 } ]""", "Draw three cards."));
        int before = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            // Counted from the cast: the test's opening hand is drawn with this permanent already set up.
            if (before < 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == study) is { } cast) { before = s.Card(inventor).CounterCount(CounterKind.Ingenuity); return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(before + 2, s.Card(inventor).CounterCount(CounterKind.Ingenuity)); // the first and second of three
    }

    // ------------------------------------------------------------------ counters among permanents, whole graveyard, granted web-slinging

    [Fact]
    public async Task RemovesUpToNCountersOfAKindFromAmongAllPermanents()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var a = s.Add(P1, Creature("Test Dazed", 2, 2));
        var b = s.Add(P1, Creature("Test Stunned", 2, 2));
        s.Card(a).Counters[CounterKind.Stun] = 2;
        s.Card(b).Counters[CounterKind.Stun] = 2;
        s.Card(b).Counters[CounterKind.PlusOnePlusOne] = 1;
        var shock = s.InHand(P0, Sorcery("Test Wakeup", "{R}",
            """[ { "removeUpToCounters": 3, "from": { "each": { "controller": "any" } }, "kind": "stun", "among": true }, { "draw": "countersRemovedThisWay" } ]""",
            "Remove up to three stun counters from among all permanents. Draw cards equal to the number of stun counters removed this way."));
        int libraryBefore = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore < 0 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == shock) is { } cast) { libraryBefore = s.Game.State.GetPlayer(P0).Library.Count; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(1, s.Card(a).CounterCount(CounterKind.Stun) + s.Card(b).CounterCount(CounterKind.Stun)); // three of four removed
        Assert.Equal(1, s.Card(b).CounterCount(CounterKind.PlusOnePlusOne));                                     // other kinds stay
        Assert.Equal(libraryBefore - 3, s.Game.State.GetPlayer(P0).Library.Count); // drew three
    }

    [Fact]
    public async Task TakesAnArtifactFromTheWholeGraveyardAfterTheMill()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var relic = PutInGraveyard(s, P1, new CardDefinition { Name = "Test Relic", ManaCost = ManaCost.Parse("{2}"), Types = CardType.Artifact });
        s.InHand(P0, Scripted("Test Tentacles", "Sorcery", "{R}", """
            { "spell": { "targets": ["opponent"], "effects": [ { "mill": 2, "who": "target" }, { "takeMilled": { "types": ["artifact"] }, "count": 1, "to": "battlefield", "fromGraveyardOf": "target" } ],
              "text": "Target opponent mills two cards. You may put an artifact card from that player's graveyard onto the battlefield under your control." } }
            """, "Target opponent mills two cards. You may put an artifact card from that player's graveyard onto the battlefield under your control."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, r) => r.Options.Where(o => o.Id == relic).Select(o => o.Id).ToList();
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(relic).Zone); // it was there before the mill
        Assert.Equal(P0, s.Card(relic).Controller);
    }

    [Fact]
    public async Task WebSlingingGivenToLegendaryColoredSpells()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, Scripted("Test Mentor", "Legendary Creature — Spider Human Hero", "{1}{G}{W}{U}", """
            { "grantsWebSlinging": { "filter": { "supertype": "legendary", "colorless": false }, "cost": "{W}" },
              "abilities": [ { "static": { "affects": "self", "pump": [0, 0] }, "text": "Each legendary spell you cast that's one or more colors has web-slinging {W}." } ] }
            """, "Each legendary spell you cast that's one or more colors has web-slinging {W}.", "4", "4"));
        var tired = s.Add(P0, Creature("Tired Bear", 2, 2));
        var legend = s.InHand(P0, Legend("Test Champion", "Human") with { ManaCost = ManaCost.Parse("{3}{W}{W}"), Colors = new[] { "W" } });
        var plain = s.InHand(P0, Creature("Test Plain", 1, 1) with { ManaCost = ManaCost.Parse("{3}{W}{W}"), Colors = new[] { "W" } });
        bool tapped = false, plainOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != tired).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!tapped) { tapped = true; s.Card(tired).Tapped = true; return PassPriority.Instance; }
            plainOffered |= legal.OfType<CastSpell>().Any(c => c.Card == plain);
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == legend) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(legend).Zone);
        Assert.Equal(Zone.Hand, s.Card(tired).Zone);
        Assert.False(plainOffered); // not legendary: no web-slinging
    }

    // ------------------------------------------------------------------ exiling, life, playing from the top

    [Fact]
    public async Task LooksAtTheTopAndExilesTwoFaceDownToPlay()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.InHand(P0, Scripted("Test Night Prowl", "Sorcery", "{R}", """
            { "spell": { "targets": ["opponent"], "effects": [ { "lookAtTopExileOneFaceDown": 9, "of": "target", "exileCount": 2 } ],
              "text": "Look at the top nine cards of target opponent's library, exile two of them face down, then put the rest on the bottom of their library in a random order. You may play the exiled cards for as long as they remain exiled. Mana of any type can be spent to cast spells this way." } }
            """, "Look at the top nine cards of target opponent's library, exile two of them face down, then put the rest on the bottom of their library in a random order. You may play the exiled cards for as long as they remain exiled. Mana of any type can be spent to cast spells this way."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        s.Attacker.Choose = (_, r) => r.Options.Take(r.Max).Select(o => o.Id).ToList();
        await s.RunUntilTurn();
        var exiled = s.Game.State.GetPlayer(P1).Exile;
        Assert.Equal(2, exiled.Count);
        Assert.All(exiled, id => Assert.True(s.Card(id).FaceDown));
        Assert.Equal(2, s.Game.State.PlayableFromExile.Count(p => p.Player == P0 && exiled.Contains(p.Card)));
    }

    [Fact]
    public async Task TokensAreExiledWhenTheirSourceLeaves()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var illusionist = s.Add(P0, Scripted("Test Illusionist", "Legendary Creature — Human Villain", "{3}{U}", """
            { "abilities": [ { "cost": "{1}", "effects": [ { "tokens": 2, "token": { "name": "Illusion", "types": "Creature — Illusion", "colors": ["U"], "power": 3, "toughness": 3 } }, { "exileWhenSourceLeaves": "created" } ],
              "text": "{1}: Create two 3/3 blue Illusion creature tokens. Exile those tokens when this creature leaves the battlefield." } ] }
            """, "{1}: Create two 3/3 blue Illusion creature tokens. Exile those tokens when this creature leaves the battlefield.", "2", "2"));
        var vanish = s.InHand(P0, Sorcery("Test Vanish", "{R}", """[ { "bounce": { "each": { "types": ["creature"], "supertype": "legendary" } } } ]""", "Return each legendary creature to its owner's hand."));
        bool activated = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != illusionist).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == illusionist) is { } make) { activated = true; return make; }
            if (activated && s.Game.State.Battlefield.Any(id => s.Card(id).Name == "Illusion") && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == vanish) is { } cast) return cast;
            return PassPriority.Instance;
        };
        s.Lands(P0, 1);
        await s.RunUntilTurn();
        Assert.Equal(Zone.Hand, s.Card(illusionist).Zone);
        Assert.DoesNotContain(s.Game.State.Battlefield, id => s.Card(id).Name == "Illusion");
    }

    [Fact]
    public async Task TwoPlayersRevealTheirTopCardsAndLoseTheOthersManaValue()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var big = s.Game.SetupInLibrary(P0, Creature("Test Giant", 5, 5) with { ManaCost = ManaCost.Parse("{4}{G}") });
        var small = s.Game.SetupInLibrary(P1, Creature("Test Imp", 1, 1) with { ManaCost = ManaCost.Parse("{1}{B}") });
        s.InHand(P0, Scripted("Test Bad Luck", "Sorcery", "{R}", """
            { "spell": { "targetRule": "allDifferent", "targets": ["player", { "kind": "player", "text": "another target player" }], "effects": [ { "revealTopLoseOthersManaValue": "eachTarget" } ],
              "text": "Two target players each reveal the top card of their library. They each lose life equal to the mana value of the card revealed by the other player. Then they each put the card they revealed into their hand." } }
            """, "Two target players each reveal the top card of their library. They each lose life equal to the mana value of the card revealed by the other player. Then they each put the card they revealed into their hand."));
        bool stacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != big).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(P0), Abilities.Target.Of(P1) };
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, big); s.Restack(P1, small); }
            return legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // the other's card: mana value 2
        Assert.Equal(15, s.Game.State.GetPlayer(P1).Life); // mana value 5
        Assert.Equal(Zone.Hand, s.Card(big).Zone);
        Assert.Equal(Zone.Hand, s.Card(small).Zone);
    }

    [Fact]
    public async Task ExchangingLifeTotalsDrawsWhatWasLost()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.InHand(P0, Scripted("Test Inversion", "Sorcery", "{R}", """
            { "spell": { "targets": ["opponent"], "effects": [ { "exchangeLifeTotals": "target" }, { "draw": "lifeLostThisWay" } ],
              "text": "Exchange life totals with target opponent. If you lost life this way, draw that many cards." } }
            """, "Exchange life totals with target opponent. If you lost life this way, draw that many cards."));
        s.Game.State.GetPlayer(P1).Life = 17;
        int libraryBefore = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore < 0 && legal.OfType<CastSpell>().FirstOrDefault() is { } cast) { libraryBefore = s.Game.State.GetPlayer(P0).Library.Count; return cast; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(libraryBefore - 3, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task SpellsFromTheTopAreCastForLifeInsteadOfMana()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var top = s.Game.SetupInLibrary(P0, Creature("Test Brute", 3, 3) with { ManaCost = ManaCost.Parse("{2}{G}") });
        s.InHand(P0, Sorcery("Test Symbiosis", "{R}", """[ { "playFromLibraryTopThisTurn": true, "forLife": true } ]""",
            "Until end of turn, you may look at the top card of your library any time and you may play cards from the top of your library. If you cast a spell this way, pay life equal to its mana value rather than pay its mana cost."));
        bool stacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, top); }
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == top) is { } fromTop) return fromTop;
            return legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(top).Zone);
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ each player's first main phase, mayhem paid, web-slinging returns

    [Fact]
    public async Task EachPlayersFirstMainPhaseLetsThatPlayerPutTheCounter()
    {
        var s = new Scenario();
        var crowd = s.Add(P0, Scripted("Test Crowd", "Creature — Human Citizen", "{3}{G}", """
            { "abilities": [ { "trigger": "eachPrecombatMain", "effects": [ { "may": "Put a +1/+1 counter on this creature? If you do, you add {C} for each counter on it.", "who": "triggeredPlayer",
              "effects": [ { "counters": 1, "what": "self", "by": "triggeredPlayer" }, { "addMana": "{C}", "times": "countersOnSelf", "who": "triggeredPlayer" } ] } ],
              "text": "At the beginning of each player's first main phase, that player may put a +1/+1 counter on this creature. If they do, they add {C} for each counter on it." } ] }
            """, "At the beginning of each player's first main phase, that player may put a +1/+1 counter on this creature. If they do, they add {C} for each counter on it.", "2", "2"));
        var asked = new List<string>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.YesNo = (_, r) => { asked.Add("P0"); return true; };
        s.Defender.YesNo = (_, r) => { asked.Add("P1"); return true; };
        await s.RunUntilTurn(3);
        Assert.Equal(new[] { "P0", "P1" }, asked);
        Assert.Equal(2, s.Card(crowd).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AMayhemCastKnowsItsMayhemCostWasPaid()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var sink = PutInGraveyard(s, P0, Scripted("Test Sinkhole", "Sorcery", "{2}{B}{B}", """
            { "spell": { "effects": [ { "if": "mayhemPaid", "then": [ { "gainLife": 5 } ], "else": [ { "gainLife": 1 } ] } ],
              "text": "You gain 1 life. If this spell's mayhem cost was paid, you gain 5 life instead." } }
            """, "Mayhem {R}\nYou gain 1 life. If this spell's mayhem cost was paid, you gain 5 life instead.", null, null, "Mayhem"), discardedNow: true);
        var offered = CastWhenOffered(s, sink);
        await s.RunUntilTurn();
        Assert.True(offered());
        Assert.Equal(25, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task WebSlingingEntersWithCountersForTheReturnedCreaturesManaValue()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        var tired = s.Add(P0, Creature("Tired Ox", 3, 3) with { ManaCost = ManaCost.Parse("{2}{G}") });
        var save = s.InHand(P0, Scripted("Test Rescuer", "Legendary Creature — Spider Human Hero", "{1}{R}{G}", """{ "webSlingingCountersFromReturned": true }""",
            "Web-slinging {W} (You may cast this spell for {W} if you also return a tapped creature you control to its owner's hand.)\nIf this creature was cast using web-slinging, it enters with X +1/+1 counters on it, where X is the mana value of the returned creature.",
            "4", "3", "Web-slinging"));
        bool tapped = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != tired).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!tapped) { tapped = true; s.Card(tired).Tapped = true; return PassPriority.Instance; }
            return legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == save) is { } cast ? cast : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, s.Card(save).Zone);
        Assert.Equal(3, s.Card(save).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ damage replacements, different names, mana value equal to power

    [Fact]
    public async Task DamageToItIsPreventedForCounters()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var healer = s.Add(P0, Scripted("Test Healer", "Legendary Creature — Symbiote Hero", "{W}{W}{W}{W}{W}", """{ "preventsDamageToSelfForCounters": true }""",
            "If damage would be dealt to this creature, prevent that damage and put that many +1/+1 counters on it.", "5", "5"));
        s.InHand(P0, Scripted("Test Zap", "Sorcery", "{R}", """{ "spell": { "targets": ["creature"], "effects": [ { "damage": 3, "to": "target" } ], "text": "Test Zap deals 3 damage to target creature." } }""",
            "Test Zap deals 3 damage to target creature."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(healer) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(0, s.Card(healer).Damage);
        Assert.Equal(3, s.Card(healer).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task DamageToYouIsDealtToTheEnchantedCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var ox = s.Add(P0, Creature("Test Ox", 4, 4));
        s.Game.SetupPermanent(P0, Scripted("Test Great Burden", "Enchantment — Aura", "{3}{W}", """{ "redirectsYourDamageToEnchanted": true, "aura": { "kind": "creature", "controller": "you" } }""",
            "Enchant creature you control\nAll damage that would be dealt to you is dealt to enchanted creature instead.", null, null, "Enchant"), attachTo: ox);
        s.InHand(P0, Scripted("Test Backfire", "Sorcery", "{R}", """{ "spell": { "effects": [ { "damage": 3, "to": "you" } ], "text": "Test Backfire deals 3 damage to you." } }""",
            "Test Backfire deals 3 damage to you."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        int toOx = 0;
        s.Game.EventRaised += e => { if (e is Events.DamageDealt { TargetCard: { } hurt } d && hurt == ox) toOx += d.Amount; };
        await s.RunUntilTurn();
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(3, toOx);
    }

    [Fact]
    public async Task TargetsWithDifferentNamesOnly()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var a = PutInGraveyard(s, P0, Creature("Test Twin", 1, 1));
        var b = PutInGraveyard(s, P0, Creature("Test Twin", 1, 1));
        var c = PutInGraveyard(s, P0, Creature("Test Loner", 1, 1));
        s.InHand(P0, Scripted("Test Reunion", "Sorcery", "{R}", """
            { "spell": { "targetRule": "differentNames", "targets": [ { "kind": "graveyardCard", "controller": "you", "upTo": 3, "filter": { "types": ["creature"] }, "text": "up to three target creature cards with different names from your graveyard" } ],
              "effects": [ { "reanimate": "eachTarget" } ], "text": "Return up to three target creature cards with different names from your graveyard to the battlefield." } }
            """, "Return up to three target creature cards with different names from your graveyard to the battlefield."));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(a), Abilities.Target.Of(b), Abilities.Target.Of(c) };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault() is { } cast ? cast : PassPriority.Instance;
        await Assert.ThrowsAnyAsync<Exception>(() => s.RunUntilTurn()); // two cards with the same name can't both be chosen
    }

    [Fact]
    public async Task CopiesCreatureSpellsWithManaValueEqualToItsPower()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Scripted("Test Geneticist", "Legendary Creature — Human Scientist Villain", "{U}{R}", """
            { "abilities": [ { "trigger": "castSpell", "filter": { "types": ["creature"], "manaValueIsSourcePower": true }, "effects": [ { "copySpell": "triggered", "notLegendary": true } ],
              "text": "Whenever you cast a creature spell with mana value equal to this creature's power, copy that spell, except the copy isn't legendary." } ] }
            """, "Whenever you cast a creature spell with mana value equal to this creature's power, copy that spell, except the copy isn't legendary.", "1", "3"));
        var match = s.InHand(P0, Creature("Test Clone", 1, 1) with { ManaCost = ManaCost.Parse("{R}") });
        var miss = s.InHand(P0, Creature("Test Bigger", 2, 2) with { ManaCost = ManaCost.Parse("{R}{R}") });
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == match) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(2, s.Game.State.Battlefield.Count(id => s.Card(id).Name == "Test Clone"));
        Assert.Equal(Zone.Hand, s.Card(miss).Zone);
    }

    // ------------------------------------------------------------------ land plays from elsewhere, return costs, every subtype

    [Fact]
    public async Task ALandPlayedFromTheGraveyardTriggersButOneFromTheHandDoesnt()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Test Vengeance", "Enchantment", "{1}{R}", """
            { "abilities": [ { "trigger": "youPlayLand", "filter": { "castNotFromHand": true }, "effects": [ { "damage": 1, "to": "opponents" } ],
              "text": "Whenever you play a land from anywhere other than your hand, this enchantment deals 1 damage to each opponent." } ] }
            """, "Whenever you play a land from anywhere other than your hand, this enchantment deals 1 damage to each opponent."));
        var hideout = PutInGraveyard(s, P0, Scripted("Test Hideout", "Land", "", """{ "abilities": [] }""", LandMayhemText, null, null, "Mayhem"), discardedNow: true);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => legal.OfType<PlayLand>().FirstOrDefault(p => p.Card == hideout) is { } play ? play : PassPriority.Instance;
        await s.RunUntilTurn();
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life);

        var t = new Scenario();
        t.Add(P0, Scripted("Test Vengeance", "Enchantment", "{1}{R}", """
            { "abilities": [ { "trigger": "youPlayLand", "filter": { "castNotFromHand": true }, "effects": [ { "damage": 1, "to": "opponents" } ],
              "text": "Whenever you play a land from anywhere other than your hand, this enchantment deals 1 damage to each opponent." } ] }
            """, "Whenever you play a land from anywhere other than your hand, this enchantment deals 1 damage to each opponent."));
        var fromHand = t.InHand(P0, GenericCards.Mountain);
        t.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        t.Attacker.Act = (_, legal) => legal.OfType<PlayLand>().FirstOrDefault(p => p.Card == fromHand) is { } play ? play : PassPriority.Instance;
        await t.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, t.Card(fromHand).Zone);
        Assert.Equal(20, t.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AReturnCostCanAskForATappedCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var tired = s.Add(P0, Creature("Tired Bear", 2, 2));
        var fresh = s.Add(P0, Creature("Fresh Bear", 2, 2));
        var retreat = s.InHand(P0, Scripted("Test Retreat", "Land", "", """
            { "abilities": [ { "cost": "{2}, returnPermanent:creature, fromHand", "returnFilter": { "types": ["creature"], "tapped": true }, "sorcery": true, "effects": [ { "reanimate": "self" } ],
              "text": "{2}, Return a tapped creature you control to its owner's hand: Put this card from your hand onto the battlefield. Activate only as a sorcery." } ] }
            """, "{2}, Return a tapped creature you control to its owner's hand: Put this card from your hand onto the battlefield. Activate only as a sorcery."));
        bool tapped = false, offeredUntapped = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != tired).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            offeredUntapped |= !tapped && legal.OfType<ActivateAbility>().Any(a => a.Source == retreat);
            if (!tapped) { tapped = true; s.Card(tired).Tapped = true; return PassPriority.Instance; }
            return legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == retreat) is { } act ? act : PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.False(offeredUntapped); // no tapped creature yet
        Assert.Equal(Zone.Battlefield, s.Card(retreat).Zone);
        Assert.Equal(Zone.Hand, s.Card(tired).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(fresh).Zone);
    }

    [Fact]
    public void AFilterCanNeedEverySubtype()
    {
        var script = CardScriptParser.Parse("""{ "spell": { "effects": [ { "search": { "allSubtypes": ["Spider", "Hero"] }, "to": "hand" } ], "text": "x" } }""");
        var search = Assert.IsType<SearchLibrary>(Assert.Single(script.Spell!.Effects));
        Assert.Equal(new[] { "Spider", "Hero" }, search.Filter.AllSubtypes);
    }
}
