// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Activating from the graveyard, delve counters, a chosen escape counter, token copies that are not legendary, modular counters
/// that move to an artifact creature, exact mana cost filters, loyalty-only counters, playing an exiled card next turn, echo by
/// discarding, combat damage to a creature, exploit triggers, counters and power counted by quantities, returning cards with the
/// same name, a life total condition and extra mana from lands.
/// </summary>
public class HorizonsVocabulary2Tests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-vocab2-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId InGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        s.Card(id).Zone = Zone.Graveyard;
        player.Graveyard.Add(id);
        return id;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    [Fact]
    public async Task AnAbilityWithAlsoFromGraveyardCanBeActivatedFromTheGraveyard()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var boon = InGraveyard(s, P0, Make("Grave Boon", "Enchantment", "{1}{R}", null,
            "{1}{R}: Return this to its owner's hand. Activate only if this is on the battlefield or in your graveyard.",
            """{ "abilities": [{ "cost": "{1}{R}, alsoFromGraveyard", "effects": [{ "bounce": "self" }], "text": "{1}{R}: Return this to its owner's hand. Activate only if this is on the battlefield or in your graveyard." }] }"""));
        // The returned card would make the hand too big at the cleanup step, so a Forest is discarded instead.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != boon).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(boon));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(boon).Zone);
    }

    [Fact]
    public async Task DelveCreatureEntersWithACounterForEachInstantOrSorceryExiledToCastIt()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        var sprite = s.InHand(P0, Make("Delve Sprite", "Creature — Spirit", "{3}{U}", "1/1",
            "Delve\nThis creature enters with a +1/+1 counter on it for each instant and sorcery card exiled with delve to cast it.",
            """{ "delve": true, "entersWithCounters": { "delved": { "types": ["instant", "sorcery"] } } }""", "Delve"));
        var spells = Enumerable.Range(0, 3).Select(_ => InGraveyard(s, P0, Make("Dim Pulse", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""))).ToList();
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sprite));
        await s.RunUntilTurn();

        Assert.Equal(3, s.Card(sprite).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.All(spells, id => Assert.Equal(Zone.Exile, s.Card(id).Zone));
    }

    [Fact]
    public async Task EscapeLetsThePlayerChooseTheCounterItEntersWith()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var wraith = InGraveyard(s, P0, Make("Ash Revenant", "Creature — Spirit", "{R}", "1/1",
            "Escape—{2}, Exile two other cards from your graveyard. (You may cast this card from your graveyard for its escape cost.)\n"
            + "This creature escapes with your choice of a +1/+1 counter or a flying counter on it.",
            """{ "escapesWithCounterChoice": ["+1/+1", "flying"] }""", "Escape"));
        InGraveyard(s, P0, Creature("Grave Bone", 1, 1));
        InGraveyard(s, P0, Creature("Grave Bone", 1, 1));
        s.Attacker.Option = (_, _) => 1; // the second kind offered: the flying counter
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(wraith));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(wraith).Zone);
        Assert.Equal(1, s.Card(wraith).CounterCount(CounterKind.Flying));
        Assert.Equal(0, s.Card(wraith).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ATokenCopyOfALegendaryCardIsNotLegendarySoBothStay()
    {
        var s = new Scenario();
        var legend = Make("Star Captain", "Legendary Creature — Human Soldier", "{2}", "2/2", "",
            """{ "notLegendaryIfToken": true }""");
        var original = s.Add(P0, legend);
        var copy = s.Add(P0, legend with { IsToken = true });
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(original).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(copy).Zone);
        Assert.Equal(0, (int)(s.Card(copy).Supertypes & Supertype.Legendary));
    }

    private static CardDefinition ModularCreature() => Make("Stack Drone", "Creature — Drone", "{1}", "1/1", "Modular 2", null, "Modular");

    private static CardDefinition Zap() => Make("Spark Zap", "Sorcery", "{R}", null, "This spell deals 5 damage to target creature.",
        """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 5, "to": "target" }], "text": "This spell deals 5 damage to target creature." } }""");

    [Fact]
    public async Task ModularCountersGoOntoATargetArtifactCreatureWhenTheModularCreatureDies()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var golem = s.Add(P0, Make("Tin Golem", "Artifact Creature — Golem", "{2}", "1/1", "", null));
        var drone = s.InHand(P0, ModularCreature());
        var zap = s.InHand(P0, Zap());
        s.Attacker.Targets = (view, request) => request.Legal[0].Contains(Target.Of(drone)) ? new[] { Target.Of(drone) } : TestController.FirstAllowed(view, request);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(drone), Cast(zap))(view, legal);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(drone).Zone);
        Assert.Equal(2, s.Card(golem).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ModularCountersMovedToAnArtifactCreatureGetOneMoreForEachModularPlusOnePermanent()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var golem = s.Add(P0, Make("Tin Golem", "Artifact Creature — Golem", "{2}", "1/1", "", null));
        s.Add(P0, Make("Lattice Core", "Artifact", "{2}", null, "Modular triggers you control put one more +1/+1 counter on a creature you control.",
            """{ "modularCountersPlusOne": true }"""));
        var drone = s.InHand(P0, ModularCreature());
        var zap = s.InHand(P0, Zap());
        s.Attacker.Targets = (view, request) => request.Legal[0].Contains(Target.Of(drone)) ? new[] { Target.Of(drone) } : TestController.FirstAllowed(view, request);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(drone), Cast(zap))(view, legal);
        await s.RunUntilTurn();

        Assert.Equal(3, s.Card(golem).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AFilterWithManaCostIsMatchesOnlyCardsWithExactlyThatManaCost()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var match = s.Add(P1, Vanilla("Match Drake", "{2}", "Drake", 2, 2));
        var other = s.Add(P1, Vanilla("Other Drake", "{3}", "Drake", 2, 2));
        var blank = s.Add(P1, Make("Blank Drake", "Creature — Drake", "", "2/2", "", null));
        var land = s.Add(P1, GenericCards.Mountain);
        var probe = s.InHand(P0, Make("Cost Probe", "Instant", "{R}", null, "Destroy target permanent with mana cost {2}.",
            """{ "spell": { "targets": [{ "kind": "permanent", "controller": "any", "filter": { "manaCostIs": ["{2}"] }, "text": "target permanent with mana cost {2}" }], "effects": [{ "destroy": "target" }], "text": "Destroy target permanent with mana cost {2}." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0][0] }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(probe));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(match), offered!);
        Assert.DoesNotContain(Target.Of(other), offered!);
        Assert.DoesNotContain(Target.Of(blank), offered!);
        Assert.DoesNotContain(Target.Of(land), offered!);
    }

    [Fact]
    public async Task CounterTargetingALoyaltyAbilityOffersOnlyLoyaltyAbilitiesOnTheStack()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var walker = s.Add(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{3}", null, "+1: You gain 1 life.",
            """{ "abilities": [{ "cost": "+1", "effects": [{ "gainLife": 1 }], "text": "+1: You gain 1 life." }] }"""));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        var rock = s.Add(P0, Make("Test Rock", "Artifact", "{2}", null, "{T}: You gain 1 life.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "gainLife": 1 }], "text": "{T}: You gain 1 life." }] }"""));
        var snuff = s.InHand(P0, Make("Loyal Snuff", "Instant", "{1}{R}", null, "Counter target loyalty ability.",
            """{ "spell": { "targets": [{ "kind": "ability", "loyaltyOnly": true, "text": "target loyalty ability" }], "effects": [{ "counter": "target" }], "text": "Counter target loyalty ability." } }"""));
        IReadOnlyList<Target>? offered = null;
        bool rockOn = false, walkerOn = false;
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0][0] }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!rockOn && Activate(rock)(legal) is { } first) { rockOn = true; return first; }
            if (!walkerOn && Activate(walker)(legal) is { } second) { walkerOn = true; return second; }
            return Cast(snuff)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Single(offered!); // the rock's ability is on the stack too, but it isn't a loyalty ability
    }

    [Fact]
    public async Task AnExiledTopCardCanBePlayedDuringYourNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.InHand(P0, Vanilla("Top Bear", "{1}", "Bear", 2, 2));
        var relay = s.InHand(P0, Make("Test Relay", "Instant", "{1}{R}", null, "Exile the top card of your library. During your next turn, you may play that card.",
            """{ "spell": { "effects": [{ "exileTopPlayable": 1, "duringYourNextTurn": true }], "text": "Exile the top card of your library. During your next turn, you may play that card." } }"""));
        bool stacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, bear); }
            return Cast(bear)(legal) ?? Cast(relay)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task EchoDiscardACardAtYourNextUpkeepWhenPaid()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var hound = s.InHand(P0, Make("Lantern Hound", "Creature — Hound", "{1}", "2/2", "Echo—Discard a card", null, "Echo"));
        var spare = s.InHand(P0, Vanilla("Spare Bear", "{1}", "Bear", 1, 1));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == spare).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(hound));
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(spare).Zone);
    }

    [Fact]
    public async Task ATriggerOnDealingCombatDamageToACreatureFiresWhenItBlocks()
    {
        var s = new Scenario();
        var brawler = s.Add(P0, Make("Tusk Brawler", "Creature — Beast", "{1}", "2/2",
            "Whenever this creature deals combat damage to a creature, you gain 2 life.",
            """{ "abilities": [{ "trigger": "dealsCombatDamageToCreature", "effects": [{ "gainLife": 2 }], "text": "Whenever this creature deals combat damage to a creature, you gain 2 life." }] }"""));
        s.Add(P1, Creature("Wall Bear", 1, 4));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(blockers[0], attackers[0]) };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(brawler).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ASelfExploitTriggerFiresWhenTheCreatureExploitsACreature()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Old Bear", 2, 2));
        var exploiter = s.InHand(P0, Make("Sable Exploiter", "Creature — Human", "{2}{R}", "3/3",
            "Exploit\nWhen this creature exploits a creature, you gain 3 life.",
            """{ "abilities": [{ "trigger": "exploits", "effects": [{ "gainLife": 3 }], "text": "When this creature exploits a creature, you gain 3 life." }] }""", "Exploit"));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == bear).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(exploiter));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task YouGainLifeEqualToTheCountersOnTheTargetCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P1, Creature("Field Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        s.Card(bear).Counters[CounterKind.Time] = 1;
        var sip = s.InHand(P0, Make("Hollow Sip", "Instant", "{R}", null, "You gain life equal to the number of counters on target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "gainLife": { "allCountersOn": "target" } }], "text": "You gain life equal to the number of counters on target creature." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sip));
        await s.RunUntilTurn();

        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ReturningACardAlsoReturnsEveryOtherCardWithTheSameName()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var first = InGraveyard(s, P0, Creature("Twin Bear", 2, 2));
        var second = InGraveyard(s, P0, Creature("Twin Bear", 2, 2));
        var other = InGraveyard(s, P0, Creature("Other Wolf", 2, 2));
        var recall = s.InHand(P0, Make("Grave Recall", "Sorcery", "{1}", null,
            "Return target creature card from your graveyard to your hand, along with each other card with the same name as it.",
            """{ "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] }, "text": "target creature card from your graveyard" }], "effects": [{ "returnWithSameName": "target" }], "text": "Return target creature card from your graveyard to your hand, along with each other card with the same name as it." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(first) };
        // The returned cards would make the hand too big at the cleanup step, so a card from the hand is discarded instead.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != first && c.Id != second).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(recall));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(first).Zone);
        Assert.Equal(Zone.Hand, s.Card(second).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(other).Zone);
    }

    [Fact]
    public async Task LifeGainedIsTheGreatestPowerOfTheCreaturesPutIntoTheGraveyard()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var small = s.InHand(P0, Creature("Tiny Bear", 1, 1));
        var mid = s.InHand(P0, Creature("Mid Wolf", 2, 2));
        var big = s.InHand(P0, Creature("Big Ox", 4, 4));
        var survey = s.InHand(P0, Make("Quiet Survey", "Sorcery", "{R}", null,
            "Look at the top four cards of your library. Put one of them into your hand and the rest into your graveyard. You gain life equal to the greatest power among creatures put into your graveyard this way.",
            """{ "spell": { "effects": [{ "lookAtTop": 4, "take": 1, "rest": "graveyard" }, { "gainLife": { "greatestPowerPutIntoGraveyardThisWay": { "types": ["creature"] } } }], "text": "Look at the top four cards of your library. Put one of them into your hand and the rest into your graveyard. You gain life equal to the greatest power among creatures put into your graveyard this way." } }"""));
        bool stacked = false;
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == big).Select(c => c.Id).ToList();
        // The hand is one card too big at the cleanup step: a Forest is discarded instead of the card that was taken.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != big).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, small, mid, big); }
            return Cast(survey)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(big).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(mid).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // the greatest power put into the graveyard is the 2 of the Mid Wolf
    }

    [Fact]
    public async Task AConditionOfHavingMoreLifeThanAnOpponentIsMetWhenYouDo()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Game.State.GetPlayer(P1).Life = 15;
        var knight = s.InHand(P0, Make("Proud Recruit", "Creature — Human Knight", "{1}{R}", "2/2",
            "When this creature enters, if you have more life than an opponent, you gain 3 life.",
            """{ "abilities": [{ "trigger": "enters", "if": "moreLifeThanAnOpponent", "effects": [{ "gainLife": 3 }], "text": "When this creature enters, if you have more life than an opponent, you gain 3 life." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(knight));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(knight).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ARootExtraManaFromLandsAddsAManaOfTheLandsTypeWhenALandIsTapped()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Tide Lantern", "Artifact", "{1}", null,
            "Whenever you tap a land for mana, add one mana of any type that land produced.",
            """{ "extraManaFromLands": true }"""));
        var bear = s.InHand(P0, Vanilla("Red Pair Bear", "{R}{R}", "Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(bear));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }
}
