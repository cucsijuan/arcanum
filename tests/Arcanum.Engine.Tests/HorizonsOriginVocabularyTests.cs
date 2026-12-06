// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>
/// Cycling triggers, naming a card to discard, casting from exile with cards put on the bottom, unearth granted to graveyard
/// cards, shroud, casting from the graveyard once a turn, mana that can't be spent on a creature, random returns from the
/// graveyard, paying a cost for another player's effect, quantities and filters on creatures, exploit conditions, hideaway
/// returns, tokens sacrificed at the next upkeep, retrace from an emblem, discarding by color and snow mana in costs.
/// </summary>
public class HorizonsOriginVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"horizons-origin-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static int Tokens(Scenario s, PlayerId owner) =>
        s.Game.State.Cards.Values.Count(c => c.PrintedDefinition.IsToken && c.Owner == owner && c.Zone == Zone.Battlefield);

    [Fact]
    public async Task CyclingAnotherCardTriggersAPlayerCyclesAbilityThatGainsLife()
    {
        var s = new Scenario();
        s.Add(P0, Make("Cycle Ledger", "Enchantment", "{1}", null, "Whenever you cycle another card, you gain 2 life.",
            """{ "abilities": [{ "trigger": "playerCycles", "when": "triggeredPlayerIsYou", "effects": [{ "gainLife": 2 }], "text": "Whenever you cycle another card, you gain 2 life." }] }"""));
        var cycler = s.InHand(P0, Make("Loose Cycler", "Creature — Wizard", "{2}", "1/1", "Cycling {0}", null, "Cycling"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(cycler));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(cycler).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task NamingACardDiscardsEveryNonlandCopyFromTheTargetHand()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var first = s.InHand(P1, Vanilla("Echo Warden", "{1}", "Spirit", 1, 1));
        var second = s.InHand(P1, Vanilla("Echo Warden", "{1}", "Spirit", 1, 1));
        var other = s.InHand(P1, Vanilla("Quiet Owl", "{1}", "Bird", 1, 1));
        // The namer is offered only the names of cards they can see: one copy in their own graveyard makes the name known to them.
        InGraveyard(s, P0, Vanilla("Echo Warden", "{1}", "Spirit", 1, 1));
        var blight = s.InHand(P0, Make("Name Blight", "Sorcery", "{1}", null, "Target opponent names a nonland card. Each opponent discards all cards with that name from their hand.",
            """{ "spell": { "targets": ["player"], "effects": [{ "nameNonlandDiscardAll": "target" }], "text": "Target opponent names a nonland card. Each opponent discards all cards with that name from their hand." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Echo Warden");
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(blight));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone);
        Assert.Equal(Zone.Hand, s.Card(other).Zone);
    }

    [Fact]
    public async Task CastingNoExiledCardPutsTheRestOnTheBottomOfTheLibrary()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var top = Enumerable.Range(0, 3).Select(_ => s.InHand(P0, Make("Top Scrap", "Sorcery", "{1}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }] } }"""))).ToArray();
        var dig = s.InHand(P0, Make("Deep Dig", "Sorcery", "{1}", null,
            "Exile the top three cards of your library. You may cast any number of sorcery spells with mana value 3 or less from among them this way. Put the rest on the bottom of your library in a random order.",
            """{ "spell": { "effects": [{ "exileTop": 3 }, { "castExiledFreeAnyNumber": true, "filter": { "types": ["sorcery"] }, "maxManaValue": 3, "max": 2, "rest": "bottomRandom" }], "text": "Exile the top three cards of your library. You may cast any number of sorcery spells with mana value 3 or less from among them this way. Put the rest on the bottom of your library in a random order." } }"""));
        bool stacked = false;
        s.Attacker.Choose = (_, _) => new List<CardId>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, top); }
            return Cast(dig)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var library = s.Game.State.GetPlayer(P0).Library;
        Assert.All(top, id => Assert.Equal(Zone.Library, s.Card(id).Zone));
        Assert.All(top, id => Assert.Contains(id, library.TakeLast(3)));
    }

    [Fact]
    public async Task ASliverInYourGraveyardCanBeUnearthedWithHasteAndIsExiledAtTheEndStep()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Make("Sliver Chorus", "Enchantment", "{2}", null, "Each Sliver creature card in your graveyard has unearth {2}.",
            """{ "graveyardCardsHaveUnearth": { "filter": { "types": ["creature"], "subtype": "Sliver" }, "cost": "{2}" }, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "Each Sliver creature card in your graveyard has unearth {2}." }] }"""));
        var hound = InGraveyard(s, P0, Vanilla("Sliver Hound", "{1}", "Sliver", 2, 2));
        bool sawHaste = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(hound).Zone == Zone.Battlefield && s.Card(hound).Has(Keyword.Haste)) sawHaste = true;
            return Activate(hound)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(sawHaste);
        Assert.Equal(Zone.Exile, s.Card(hound).Zone);
    }

    [Fact]
    public async Task APlayerWithShroudCannotBeTargetedByAnOpponentsSpellThisTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var veil = s.InHand(P0, Make("Veil Spell", "Instant", "{1}", null, "You gain shroud until end of turn.",
            """{ "spell": { "effects": [{ "gainShroud": "you" }], "text": "You gain shroud until end of turn." } }"""));
        var probe = s.InHand(P1, Make("Probe Drain", "Instant", "{1}", null, "Target player loses 1 life.",
            """{ "spell": { "targets": ["player"], "effects": [{ "loseLife": 1, "who": "target" }], "text": "Target player loses 1 life." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(veil));
        s.Defender.Targets = (_, request) => { offered = request.Legal[0]; return new[] { Target.Of(P1) }; };
        s.Defender.Act = (_, legal) => s.Game.State.Stack.Count == 0 ? Cast(probe)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.DoesNotContain(Target.Of(P0), offered!);
        Assert.Contains(Target.Of(P1), offered!);
    }

    [Fact]
    public async Task ACardCastFromTheGraveyardOncePerTurnIsExiledInsteadOfGoingBack()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Ledger Stone", "Enchantment", "{1}", null, "You may cast one instant or sorcery card from your graveyard each turn. If you do, exile it instead.",
            """{ "graveyardCastOncePerTurn": { "filter": { "types": ["instant", "sorcery"] }, "exileInstead": true }, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "You may cast one instant or sorcery card from your graveyard each turn. If you do, exile it instead." }] }"""));
        var flash = InGraveyard(s, P0, Make("Grave Flash", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(flash));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(flash).Zone);
    }

    [Fact]
    public async Task ACreatureThatCantHaveManaSpentOnItIsNotCastable()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var bear = s.InHand(P0, Make("Dim Bear", "Creature — Bear", "{2}", "2/2", "This spell can't be cast with mana.",
            """{ "cantSpendManaToCast": true }"""));
        bool castOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            castOffered |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(castOffered);
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ReturnRandomToHandReturnsExactlyTheNumberOfCardsNamed()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var grave = Enumerable.Range(0, 4).Select(_ => InGraveyard(s, P0, Creature("Grave Bone", 1, 1))).ToList();
        var gather = s.InHand(P0, Make("Grave Gather", "Sorcery", "{1}", null, "Return two random cards from your graveyard to your hand.",
            """{ "spell": { "effects": [{ "returnRandomToHand": 2 }], "text": "Return two random cards from your graveyard to your hand." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var returned = new List<CardId>();
        s.Game.EventRaised += e => { if (e is CardMoved { From: Zone.Graveyard, To: Zone.Hand } m) returned.Add(m.Card); };
        s.Attacker.Act = Steps(Cast(gather));
        await s.RunUntilTurn();

        // Counted as they move: the cleanup step then discards the hand down to seven.
        Assert.Equal(2, returned.Count);
        Assert.All(returned, id => Assert.Contains(id, grave));
    }

    [Fact]
    public async Task TheTargetControllerMayPayToMakeThemselvesTheGainer()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var bear = s.Add(P1, Creature("Ward Bear", 2, 2));
        var tithe = s.InHand(P0, Make("Tithe Bounce", "Instant", "{1}", null, "Return target creature to its owner's hand. Its controller may pay {1}. If they do, they gain 3 life.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "bounce": "target" }, { "mayPay": "Pay {1}?", "who": "targetController", "mana": "{1}", "effects": [{ "gainLife": 3, "who": "targetController" }] }], "text": "Return target creature to its owner's hand. Its controller may pay {1}. If they do, they gain 3 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        var asked = new List<PlayerId>();
        s.Defender.YesNo = (_, _) => { asked.Add(P1); return true; };
        s.Attacker.YesNo = (_, _) => { asked.Add(P0); return true; };
        s.Attacker.Act = Steps(Cast(tithe));
        await s.RunUntilTurn();

        Assert.Equal(new[] { P1 }, asked); // the target's controller decides

        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
        Assert.Equal(23, s.Game.State.GetPlayer(P1).Life); // the payer, P1, gains the life
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ACostReducedByTheCreatureTypesYouControlPaysForEachType()
    {
        var s = new Scenario();
        s.Lands(P0, 5);
        s.Add(P0, Vanilla("Pack Bear", "{1}", "Bear", 1, 1));
        s.Add(P0, Vanilla("Pack Wolf", "{1}", "Wolf", 1, 1));
        var titan = s.InHand(P0, Make("Costly Titan", "Creature — Giant", "{7}", "5/5",
            "This spell costs {1} less to cast for each creature type among creatures you control.",
            """{ "costReduction": { "amount": 0, "amountFrom": { "creatureTypesAmongYours": 5 } } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(titan));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(titan).Zone);
    }

    [Fact]
    public async Task AnUnblockedAttackerGetsTheBonusAndABlockedOneDoesNot()
    {
        var s = new Scenario();
        s.Add(P0, Make("Bolster Field", "Enchantment", "{1}", null, "Unblocked attacking creatures you control get +1/+0.",
            """{ "abilities": [{ "static": { "affects": "creatures:you", "filter": { "attacking": true, "unblocked": true }, "pump": [1, 0] }, "text": "Unblocked attacking creatures you control get +1/+0." }] }"""));
        s.Add(P0, Vanilla("Fast Bear", "{1}", "Bear", 2, 2));
        var wolf = s.Add(P0, Vanilla("Slow Wolf", "{1}", "Wolf", 2, 2));
        s.Add(P1, Creature("Wall Bear", 1, 4));
        s.Defender.Block = (_, blockers, _) => new[] { new BlockDeclaration(blockers[0], wolf) };
        await s.RunUntilTurn();

        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the unblocked Fast Bear deals 3; the blocked Slow Wolf deals nothing to the player
    }

    [Theory]
    [InlineData(true, 25)]  // the creature it exploited dies: gain 5
    [InlineData(false, 20)] // another creature dies instead: no life
    public async Task ACreatureDyingTriggersOnlyForTheCreatureItExploited(bool exploited, int life)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Old Bear", 2, 2));
        var wall = s.Add(P1, Creature("Wall Bear", 1, 1));
        var warden = s.InHand(P0, Make("Hollow Warden", "Creature — Human", "{1}", "2/2",
            "Exploit\nWhenever a creature dies, if this creature exploited it, you gain 5 life.",
            """{ "abilities": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "any" }, "effects": [{ "if": "triggeredExploitedBySource", "then": [{ "gainLife": 5 }] }], "text": "Whenever a creature dies, if this creature exploited it, you gain 5 life." }] }""", "Exploit"));
        s.Attacker.Choose = (_, request) => exploited ? request.Options.Where(c => c.Id == bear).Select(c => c.Id).ToList() : new List<CardId>();
        s.Defender.Block = (_, blockers, attackers) => exploited ? Array.Empty<BlockDeclaration>() : new[] { new BlockDeclaration(blockers[0], attackers[0]) };
        s.Attacker.Act = Steps(Cast(warden));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(exploited ? bear : wall).Zone);
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ShuffleUpToTwoCardsFromTheGraveyardIntoTheLibrary()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var grave = Enumerable.Range(0, 4).Select(_ => InGraveyard(s, P0, Creature("Grave Bone", 1, 1))).ToList();
        var rummage = s.InHand(P0, Make("Quiet Rummage", "Sorcery", "{1}", null, "Shuffle up to two cards from your graveyard into your library.",
            """{ "spell": { "effects": [{ "shuffleFromGraveyard": {}, "upTo": 2 }], "text": "Shuffle up to two cards from your graveyard into your library." } }"""));
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(rummage));
        await s.RunUntilTurn();

        Assert.Equal(2, grave.Count(id => s.Card(id).Zone == Zone.Library));
        Assert.Equal(2, grave.Count(id => s.Card(id).Zone == Zone.Graveyard));
    }

    [Fact]
    public async Task LeavingTheBattlefieldPutsTheHideawayCardIntoTheHand()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var warden = s.InHand(P0, Make("Hidden Warden", "Creature — Spirit", "{1}", "2/2",
            "Hideaway 2\nWhen this creature leaves the battlefield, put the exiled card into its owner's hand.",
            """{ "abilities": [{ "trigger": "enters", "effects": [{ "hideaway": 2 }], "text": "Hideaway 2" }, { "trigger": "leaves", "effects": [{ "returnLinkedExiled": true, "to": "hand" }], "text": "When this creature leaves the battlefield, put the exiled card into its owner's hand." }] }"""));
        var bounce = s.InHand(P0, Make("Quick Bounce", "Instant", "{1}", null, "Return target creature to its owner's hand.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "bounce": "target" }], "text": "Return target creature to its owner's hand." } }"""));
        CardId? hidden = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (s.Card(warden).Zone == Zone.Battlefield)
            {
                hidden ??= s.Game.State.GetPlayer(P0).Exile.Single();
                return Cast(bounce)(legal) ?? PassPriority.Instance;
            }
            return Cast(warden)(legal) ?? PassPriority.Instance;
        };
        var toHand = new List<CardId>();
        s.Game.EventRaised += e => { if (e is CardMoved { From: Zone.Exile, To: Zone.Hand } m) toHand.Add(m.Card); };
        await s.RunUntilTurn();

        Assert.NotNull(hidden);
        Assert.Equal(new[] { hidden!.Value }, toHand); // (the cleanup step may discard it afterwards: the hand is over seven)
    }

    [Fact]
    public async Task TokensWithSacrificeAtYourNextUpkeepAreSacrificedOnlyAtThatUpkeep()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var burst = s.InHand(P0, Make("Ember Burst", "Instant", "{1}", null, "Create two 3/1 red Elemental creature tokens with haste. Sacrifice them at the beginning of your next upkeep.",
            """{ "spell": { "effects": [{ "tokens": 2, "token": { "name": "Elemental", "types": "Creature — Elemental", "power": 3, "toughness": 1, "colors": ["R"], "keywords": ["Haste"] }, "sacrificeAtYourNextUpkeep": true }], "text": "Create two 3/1 red Elemental creature tokens with haste. Sacrifice them at the beginning of your next upkeep." } }"""));
        int? beforeUpkeep = null;
        s.Game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == 3) beforeUpkeep = Tokens(s, P0); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.TurnNumber == 2 ? Cast(burst)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(2, beforeUpkeep);
        Assert.Equal(0, Tokens(s, P0));
    }

    [Fact]
    public async Task AnEmblemLetsAnInstantBeCastFromTheGraveyardByDiscardingALand()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var oath = s.InHand(P0, Make("Test Oath", "Sorcery", "{1}", null, "You get an emblem with the text below.",
            """{ "spell": { "effects": [{ "emblem": "Test emblem", "abilities": [], "grantsRetraceInGraveyard": { "types": ["instant", "sorcery"] }, "emblemText": "You may cast instant and sorcery cards from your graveyard by discarding a land card in addition to paying their other costs." }], "text": "You get an emblem with the text below." } }"""));
        var ember = InGraveyard(s, P0, Make("Grave Ember", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var land = s.InHand(P0, GenericCards.Mountain);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(ember), Cast(oath))(view, legal); // the sorcery itself gains retrace once it's in the graveyard
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(land).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task DiscardHandWithAFilterDiscardsOnlyTheMatchingCards()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var gold = s.InHand(P1, Vanilla("Gold Chime", "{R}{G}", "Spirit", 1, 1));
        var plain = s.InHand(P1, Vanilla("Plain Chime", "{R}", "Spirit", 1, 1));
        var sweep = s.InHand(P0, Make("Hand Sweep", "Sorcery", "{1}", null, "Target opponent discards each multicolored card in their hand.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "discardHand": "target", "filter": { "multicolored": true } }], "text": "Target opponent discards each multicolored card in their hand." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sweep));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(gold).Zone);
        Assert.Equal(Zone.Hand, s.Card(plain).Zone);
    }

    [Theory]
    [InlineData(true, 21)]  // a snow source pays the {S}: the ability is activated
    [InlineData(false, 20)] // no snow source: the ability can't be activated
    public async Task ASnowSymbolInAnAbilityCostNeedsASnowManaSource(bool snowSource, int life)
    {
        var s = new Scenario();
        var idol = s.Add(P0, Make("Frost Idol", "Artifact", "{2}", null, "{1}{S}: You gain 1 life.",
            """{ "abilities": [{ "cost": "{1}{S}", "effects": [{ "gainLife": 1 }], "text": "{1}{S}: You gain 1 life." }] }"""));
        if (snowSource)
        {
            s.Lands(P0, 1);
            s.Add(P0, new CardDefinition { Name = "Frost Field", Types = CardType.Land, Supertypes = Supertype.Snow, TapForMana = new[] { ManaType.Colorless } });
        }
        else s.Lands(P0, 2);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(idol));
        await s.RunUntilTurn();

        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }
}
