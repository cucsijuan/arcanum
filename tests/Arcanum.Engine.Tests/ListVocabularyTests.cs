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
/// Vocabulary for older reprinted cards: library size and library count conditions, counters from the spells cast this turn,
/// devour counts, filters on spells by mana value and by their targets, bounce and pump by owner or name, a permanent that
/// stays tapped while its source is tapped, spell costs for every player, losing life with no life gained, searching another
/// player's library, looking at the top cards, energy triggers, extra blocks, a coin flip with two coins, protection from the card's
/// own colors, a filter for creatures with modular, an unpreventable combat damage rule, an enters trigger on escape, a tax on
/// opponents' noncreature spells and damage equal to power to each creature's controller, an Aura with protection from its
/// controller's colors, draws replaced by an optional counter or by counters on an empty library, a draw shield for the next draw
/// this turn, a discard cost with different names, a counter for a spell with the top card's mana value, a life payment to counter
/// a spell as it is cast and an attack tax by the basic land types, a cascade on the first spell each turn, an X set to the mana
/// value of an exiled card, a token copy made under each token's own controller, a card revealed at random from a hand for damage,
/// a trigger whose target and yes or no are chosen by the triggered player and a free cast that shares a type with a countered spell,
/// a flip card's halves, counters and trample from a kicker-dependent entry, a discard offer for a permanent that puts the card on top
/// of the library, an upkeep trigger that targets an opponent with more cards in hand and a graveyard count for an exiled target, an
/// exile-top permission for instants and sorceries until your next turn, an Adventure offered from hand and a pump counted for each
/// attacking creature, removing every counter of one kind with a may and exiling by mana value up to the counters removed, a heads or
/// tails coin flip that is neither won nor lost, an optional creature target controlled by the player or planeswalker chosen before it,
/// and an activated ability from the graveyard that exiles its own card as a cost, an epic spell that copies itself at each upkeep,
/// offering for a creature by sacrificing a Goblin, a mana ability that adds two mana of different colors, an untap symbol in
/// an activated cost, a land type chosen on entry for landwalk, a sacrifice of the source that destroys a creature blocking it, a
/// sacrifice cost naming two creatures, a training counter with a become effect that grants bushido, counters that remain
/// outside the battlefield, a can only attack alone rule, an attack trigger for an unblocked attacker that sets the defending
/// player's life, an artifact that gives each planeswalker an extra loyalty activation and an end step loss of life when no loyalty
/// ability was activated, an enchantment that offers copies of the spells exiled with it, an artifact that exiles cards from each
/// library and lets a spell's caster cast another of them free, a reveal of one card per pair of colors and a spell that exiles
/// another spell with delay counters and puts it onto the stack when the last counter is removed, soulbond pairs that give both
/// creatures deathtouch, haunt, which exiles a card onto a creature so that the creature's death triggers the exiled card, and
/// assist, which lets another player pay part of a spell's generic cost, players who can't search libraries (a search finds nothing
/// but a shuffle still happens, an optional search isn't offered, and any player may pay to ignore the ban for a turn), and a creature
/// that can be cast from its owner's library while the owner searches it, and a delayed poison counter at the damaged player's next
/// upkeep that the player may pay to avoid, and a draw replacement for every player that exiles an opponent's top card face down,
/// playable only while its source stays on the battlefield, a licid that becomes an Aura attached to a creature until its controller
/// pays to end the effect, banding (bands of attackers and the division of damage they share), and the keys under which every creature
/// able to block must block and the attacking player chooses how each creature blocks.
/// </summary>
public class ListVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"list-vocab-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "2" : null,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>The first of the steps that is legal now, else pass.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps) => (_, legal) =>
        steps.Select(step => step(legal)).FirstOrDefault(a => a is not null) ?? PassPriority.Instance;

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    /// <summary>A flip card (rule 710) as the card source lists it: the top half's name, type and stats, then the bottom half's.</summary>
    private static CardDefinition MakeFlip(string top, string topType, string topPt, string topText, string bottom, string bottomType, string bottomPt, string bottomText, string script)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"list-vocab-{_next++}", ["name"] = $"{top} // {bottom}", ["layout"] = "flip", ["mana_cost"] = "{1}", ["type_line"] = $"{topType} // {bottomType}",
            ["card_faces"] = new object[]
            {
                new Dictionary<string, object?> { ["name"] = top, ["mana_cost"] = "{1}", ["type_line"] = topType, ["oracle_text"] = topText, ["power"] = topPt.Split('/')[0], ["toughness"] = topPt.Split('/')[1] },
                new Dictionary<string, object?> { ["name"] = bottom, ["mana_cost"] = "{1}", ["type_line"] = bottomType, ["oracle_text"] = bottomText, ["power"] = bottomPt.Split('/')[0], ["toughness"] = bottomPt.Split('/')[1] },
            },
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardDefinition Vanilla(string name, string cost, string subtype, int power, int toughness) =>
        Make(name, $"Creature — {subtype}", cost, $"{power}/{toughness}", "", null);

    /// <summary>Moves cards from the top of a player's library to the graveyard until the library has <paramref name="count"/> cards.</summary>
    private static void ShrinkLibrary(Scenario s, PlayerId owner, int count)
    {
        var player = s.Game.State.GetPlayer(owner);
        foreach (var id in player.Library.Skip(count).ToList())
        {
            player.Library.Remove(id);
            s.Card(id).Zone = Zone.Graveyard;
            player.Graveyard.Add(id);
        }
    }

    /// <summary>Moves cards from the hand of a player to the graveyard until the hand has <paramref name="count"/> cards.</summary>
    private static void ShrinkHand(Scenario s, PlayerId owner, int count)
    {
        var player = s.Game.State.GetPlayer(owner);
        foreach (var id in player.Hand.Skip(count).ToList())
        {
            player.Hand.Remove(id);
            s.Card(id).Zone = Zone.Graveyard;
            player.Graveyard.Add(id);
        }
    }

    /// <summary>Puts a card into a player's exile or graveyard before the game starts: the last one put into a graveyard is its top.</summary>
    private static CardId PutInZone(Scenario s, PlayerId owner, CardDefinition card, Zone zone)
    {
        var id = s.Game.SetupInLibrary(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Library.Remove(id);
        s.Card(id).Zone = zone;
        (zone == Zone.Exile ? player.Exile : player.Graveyard).Add(id);
        return id;
    }

    [Fact]
    public async Task AnUpkeepTriggerWithALibrarySizeConditionGainsLifeWithFiveOrMoreCards()
    {
        var s = new Scenario();
        s.Add(P0, Make("Tall Archive", "Enchantment", "{2}", null,
            "At the beginning of your upkeep, if you have five or more cards in your library, you gain 3 life.",
            """{ "abilities": [{ "trigger": "upkeep", "if": { "atLeast": "librarySize", "value": 5 }, "effects": [{ "gainLife": 3 }], "text": "At the beginning of your upkeep, if you have five or more cards in your library, you gain 3 life." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.Equal(26, s.Game.State.GetPlayer(P0).Life); // the upkeeps of turn 1 and turn 3, each with a library of 13 or more cards
    }

    [Fact]
    public async Task AnUpkeepTriggerWithALibrarySizeConditionGainsNothingWithFewerThanFiveCards()
    {
        var s = new Scenario();
        s.Add(P0, Make("Tall Archive", "Enchantment", "{2}", null,
            "At the beginning of your upkeep, if you have five or more cards in your library, you gain 3 life.",
            """{ "abilities": [{ "trigger": "upkeep", "if": { "atLeast": "librarySize", "value": 5 }, "effects": [{ "gainLife": 3 }], "text": "At the beginning of your upkeep, if you have five or more cards in your library, you gain 3 life." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) ShrinkLibrary(s, P0, 4); };
        await s.RunUntilTurn(4);

        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ALibraryAtMostConditionDrawsWhenSomeLibraryHasTwentyOrFewerCards()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Dusk Engine", "Artifact", "{2}", null, "{T}: If a library has twenty or fewer cards in it, draw a card.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "if": { "aLibraryAtMost": 20 }, "then": [{ "draw": 1 }] }], "text": "{T}: If a library has twenty or fewer cards in it, draw a card." }] }"""));
        int before = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (before >= 0 || Activate(engine)(legal) is not { } act) return PassPriority.Instance;
            before = s.Game.State.GetPlayer(P0).Library.Count;
            return act;
        };
        await s.RunUntilTurn();

        Assert.True(before >= 0);
        Assert.Equal(before - 1, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task ALibraryAtMostConditionDoesNotDrawWhenEveryLibraryHasMoreThanTwentyCards()
    {
        var s = new Scenario();
        var engine = s.Add(P0, Make("Dusk Engine", "Artifact", "{2}", null, "{T}: If a library has twenty or fewer cards in it, draw a card.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "if": { "aLibraryAtMost": 20 }, "then": [{ "draw": 1 }] }], "text": "{T}: If a library has twenty or fewer cards in it, draw a card." }] }"""));
        for (int i = 0; i < 10; i++)
        {
            s.Game.SetupInLibrary(P0, GenericCards.Mountain);
            s.Game.SetupInLibrary(P1, GenericCards.Mountain);
        }
        int before = -1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (before >= 0 || Activate(engine)(legal) is not { } act) return PassPriority.Instance;
            before = s.Game.State.GetPlayer(P0).Library.Count;
            return act;
        };
        await s.RunUntilTurn();

        Assert.True(before > 20);
        Assert.Equal(before, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task AnEntersWithCountersQuantityCountsTheOtherSpellsCastThisTurnNotTheCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var spell = s.InHand(P0, Make("Quick Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var newt = s.InHand(P0, Make("Echo Newt", "Creature — Lizard", "{1}", "1/1",
            "This creature enters with a +1/+1 counter on it for each other spell cast this turn.",
            """{ "entersWithCounters": "otherSpellsCastThisTurn" }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(spell), Cast(newt));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(newt).Zone);
        Assert.Equal(1, s.Card(newt).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ADevourQuantityDealsTwoDamagePerDevouredGoblin()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var goblin = s.Add(P0, Vanilla("Goblin Scout", "{1}", "Goblin", 1, 1));
        var bear = s.Add(P0, Vanilla("Plain Bear", "{1}", "Bear", 2, 2));
        var gorger = s.InHand(P0, Make("Gorger", "Creature — Ogre", "{1}", "3/3",
            "Devour 1\nWhen this creature enters, it deals 2 damage to target player for each Goblin it devoured.",
            """{ "devour": 1, "abilities": [{ "trigger": "enters", "targets": ["player"], "effects": [{ "damage": { "devoured": { "subtype": "Goblin" }, "times": 2 }, "to": "target" }], "text": "When this creature enters, it deals 2 damage to target player for each Goblin it devoured." }] }"""));
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == goblin || c.Id == bear).Select(c => c.Id).ToList();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(gorger));
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AMaxManaValueCountFilterAllowsOnlySpellsNoMoreThanTheFaeriesYouControl()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 3);
        s.Add(P0, Vanilla("Test Faerie", "{1}", "Faerie", 1, 1));
        var counter = s.InHand(P0, Make("Faerie Ward", "Instant", "{R}", null,
            "Counter target spell with mana value no greater than the number of Faeries you control.",
            """{ "spell": { "targets": [{ "kind": "spell", "filter": { "maxManaValueCount": { "subtype": "Faerie" } }, "text": "target spell with mana value no greater than the number of Faeries you control" }], "effects": [{ "counter": "target" }], "text": "Counter target spell with mana value no greater than the number of Faeries you control." } }"""));
        var big = s.InHand(P1, Make("Big Note", "Instant", "{1}{R}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." } }"""));
        var small = s.InHand(P1, Make("Small Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0].First(t => t.Card == small) }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == small)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Act = Steps(Cast(big), Cast(small));
        await s.RunUntilTurn(3);

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(small), offered!);
        Assert.DoesNotContain(Target.Of(big), offered!); // mana value 2 is more than the one Faerie
        Assert.Equal(Zone.Graveyard, s.Card(small).Zone);
        Assert.Equal(22, s.Game.State.GetPlayer(P1).Life); // the big spell resolved, the small one was countered
    }

    [Fact]
    public async Task ATargetsYourPermanentFilterCountersOnlySpellsThatTargetAPermanentYouControl()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 2);
        var bear = s.Add(P0, Creature("Guard Bear", 2, 2));
        var counter = s.InHand(P0, Make("Guard Ward", "Instant", "{R}", null,
            "Counter target spell that targets a permanent you control.",
            """{ "spell": { "targets": [{ "kind": "spell", "filter": { "targetsYourPermanent": true }, "text": "target spell that targets a permanent you control" }], "effects": [{ "counter": "target" }], "text": "Counter target spell that targets a permanent you control." } }"""));
        var ping = s.InHand(P1, Make("Quiet Ping", "Instant", "{R}", null, "Target player gains 1 life.",
            """{ "spell": { "targets": ["player"], "effects": [{ "gainLife": 1, "who": "target" }], "text": "Target player gains 1 life." } }"""));
        var zap = s.InHand(P1, Make("Spark Zap", "Instant", "{R}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0].First(t => t.Card == zap) }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == zap)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Targets = (_, request) => request.LegalAt(0).Contains(Target.Of(bear)) ? new[] { Target.Of(bear) } : new[] { Target.Of(P1) };
        s.Defender.Act = Steps(Cast(ping), Cast(zap));
        await s.RunUntilTurn(3);

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(zap), offered!);
        Assert.DoesNotContain(Target.Of(ping), offered!); // it targets only a player
        Assert.Equal(Zone.Graveyard, s.Card(zap).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P1).Life); // the ping resolved
    }

    [Fact]
    public async Task AnOwnedByBounceReturnsOnlyTheTargetPlayersOwnedArtifacts()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var own = s.Add(P1, Make("Owned Gem", "Artifact", "{1}", null, "", null));
        var stolen = s.Add(P1, Make("Stolen Gem", "Artifact", "{1}", null, "", null));
        s.Card(stolen).Controller = P0;
        var mine = s.Add(P0, Make("Own Gem", "Artifact", "{1}", null, "", null));
        var rival = s.Add(P1, Creature("Rival", 2, 2));
        var sweep = s.InHand(P0, Make("Gem Sweep", "Sorcery", "{R}", null, "Return each artifact target player owns to its owner's hand.",
            """{ "spell": { "targets": ["player"], "effects": [{ "bounce": { "each": { "types": ["artifact"] }, "ownedBy": "target" } }], "text": "Return each artifact target player owns to its owner's hand." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sweep));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, s.Card(own).Zone);
        Assert.Equal(Zone.Hand, s.Card(stolen).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(mine).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(rival).Zone);
    }

    [Fact]
    public async Task ASameNameAsPumpGivesTheTargetAndEveryCreatureWithItsNamePlusTwoPlusTwo()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var target = s.Add(P0, Creature("Twin Bear", 2, 2));
        var twin = s.Add(P1, Creature("Twin Bear", 2, 2));
        var wolf = s.Add(P0, Creature("Other Wolf", 2, 2));
        var pump = s.InHand(P0, Make("Twin Pump", "Instant", "{R}", null, "Target creature and each other creature with the same name as it get +2/+2 until end of turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "pump": [2, 2], "what": { "each": { "types": ["creature"] }, "sameNameAs": "target" } }], "text": "Target creature and each other creature with the same name as it get +2/+2 until end of turn." } }"""));
        int[]? powers = null;
        bool cast = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(target) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            // The powers are read once the spell has resolved, before the end of the turn ends the pump.
            if (cast)
            {
                if (powers is null && s.Game.State.Stack.Count == 0) powers = new[] { s.Card(target).Power, s.Card(twin).Power, s.Card(wolf).Power };
                return PassPriority.Instance;
            }
            if (Cast(pump)(legal) is not { } action) return PassPriority.Instance;
            cast = true;
            return action;
        };
        await s.RunUntilTurn();

        Assert.NotNull(powers);
        Assert.Equal(new[] { 4, 4, 2 }, powers!);
    }

    [Fact]
    public async Task ADoesntUntapWhileSourceTappedKeepsTheTargetTappedWhileTheArtifactStaysTapped()
    {
        var s = new Scenario();
        var rival = s.Add(P1, Creature("Field Bear", 2, 2));
        var engine = s.Add(P0, Make("Lock Engine", "Artifact", "{2}", null,
            "{T}: Tap target creature. It doesn't untap during its controller's untap step for as long as this artifact remains tapped.",
            """{ "mayNotUntap": true, "abilities": [{ "cost": "{T}", "targets": ["creature"], "effects": [{ "tap": "target" }, { "doesntUntapWhileSourceTapped": "target" }], "text": "{T}: Tap target creature. It doesn't untap during its controller's untap step for as long as this artifact remains tapped." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(rival) };
        s.Attacker.YesNo = (_, request) => !request.Prompt.StartsWith("Untap "); // the controller chooses not to untap the artifact
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 1 ? Steps(Activate(engine))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(4);

        Assert.True(s.Card(rival).Tapped); // P1's untap step of turn 2 did not untap it
    }

    [Fact]
    public async Task ADoesntUntapWhileSourceTappedLetsTheTargetUntapOnceTheArtifactUntaps()
    {
        var s = new Scenario();
        var rival = s.Add(P1, Creature("Field Bear", 2, 2));
        var engine = s.Add(P0, Make("Lock Engine", "Artifact", "{2}", null,
            "{T}: Tap target creature. It doesn't untap during its controller's untap step for as long as this artifact remains tapped.",
            """{ "mayNotUntap": true, "abilities": [{ "cost": "{T}", "targets": ["creature"], "effects": [{ "tap": "target" }, { "doesntUntapWhileSourceTapped": "target" }], "text": "{T}: Tap target creature. It doesn't untap during its controller's untap step for as long as this artifact remains tapped." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(rival) };
        s.Attacker.YesNo = (_, request) => !request.Prompt.StartsWith("Untap "); // the controller chooses not to untap the artifact
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 1 ? Steps(Activate(engine))(view, legal) : PassPriority.Instance;
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 4 }) s.Card(engine).Tapped = false; };
        await s.RunUntilTurn(5);

        Assert.False(s.Card(rival).Tapped); // the lock is gone: it untapped in its controller's untap step of turn 4
    }

    [Fact]
    public async Task ASpellCostReductionForEveryoneLowersTheOpponentsSorceryCost()
    {
        var s = new Scenario();
        s.Add(P0, Make("Cost Lantern", "Artifact", "{1}", null, "Instant and sorcery spells cost {2} less to cast.",
            """{ "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 2, "everyone": true }, "text": "Instant and sorcery spells cost {2} less to cast." }] }"""));
        s.Lands(P1, 2);
        var rite = s.InHand(P1, Make("Grand Rite", "Sorcery", "{3}{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = Steps(Cast(rite));
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(rite).Zone); // four mana for the spell, two lands for the reduced cost
    }

    [Fact]
    public async Task ALoseLifeWithNegativeTimesNeverGainsLife()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var drain = s.InHand(P0, Make("Hollow Drain", "Sorcery", "{1}", null, "You lose life equal to the number of cards in your hand. Don't gain life.",
            """{ "spell": { "effects": [{ "loseLife": { "quantity": "handSize", "times": -1 }, "who": "you" }], "text": "You lose life equal to the number of cards in your hand. Don't gain life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(drain));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(drain).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task ASearchOfTheTargetLibraryExilesFromThatLibraryOnly()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var raid = s.InHand(P0, Make("Quiet Raid", "Sorcery", "{R}", null, "Target opponent exiles two cards from their library.",
            """{ "spell": { "targets": ["player"], "effects": [{ "search": {}, "count": 2, "to": "exile", "libraryOf": "target" }], "text": "Target opponent exiles two cards from their library." } }"""));
        int ownBefore = -1, rivalBefore = -1;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (ownBefore >= 0 || Cast(raid)(legal) is not { } cast) return PassPriority.Instance;
            ownBefore = s.Game.State.GetPlayer(P0).Library.Count;
            rivalBefore = s.Game.State.GetPlayer(P1).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.True(ownBefore >= 0);
        Assert.Equal(ownBefore, s.Game.State.GetPlayer(P0).Library.Count);
        Assert.Equal(rivalBefore - 2, s.Game.State.GetPlayer(P1).Library.Count);
    }

    [Fact]
    public async Task ALookAtTopRestExileSendsTheCardsNotTakenToExile()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var top = new[]
        {
            s.Game.SetupInLibrary(P0, Vanilla("Top Wolf", "{1}", "Wolf", 2, 2)),
            s.Game.SetupInLibrary(P0, Vanilla("Top Owl", "{1}", "Bird", 1, 1)),
            s.Game.SetupInLibrary(P0, Vanilla("Top Hare", "{1}", "Rabbit", 1, 2)),
        };
        var look = s.InHand(P0, Make("Quick Look", "Sorcery", "{R}", null, "Look at the top three cards of your library. Put one into your hand and exile the rest.",
            """{ "spell": { "effects": [{ "lookAtTop": 3, "take": 1, "required": true, "rest": "exile" }], "text": "Look at the top three cards of your library. Put one into your hand and exile the rest." } }"""));
        bool stacked = false;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList();
        // The card taken would make the hand too big at the cleanup step: a Forest is discarded instead.
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => !top.Contains(c.Id)).Take(count).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, top); }
            return Cast(look)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Single(top.Where(id => s.Card(id).Zone == Zone.Hand));
        Assert.Equal(2, top.Count(id => s.Card(id).Zone == Zone.Exile));
    }

    [Fact]
    public async Task APumpWhileSourceTappedLastsPastTheTurnWhileTheArtifactStaysTapped()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Tough Bear", 2, 2));
        var engine = s.Add(P0, Make("Tough Engine", "Artifact", "{2}", null,
            "{2}, {T}: Target creature gets +0/+3 for as long as this artifact remains tapped.",
            """{ "mayNotUntap": true, "abilities": [{ "cost": "{2}, {T}", "targets": ["creature"], "effects": [{ "pump": [0, 3], "what": "target", "whileSourceTapped": true }], "text": "{2}, {T}: Target creature gets +0/+3 for as long as this artifact remains tapped." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.YesNo = (_, request) => !request.Prompt.StartsWith("Untap "); // the controller chooses not to untap the artifact
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 1 ? Steps(Activate(engine))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(5, s.Card(bear).Toughness);
    }

    [Fact]
    public async Task APumpWhileSourceTappedEndsWhenTheArtifactUntaps()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Tough Bear", 2, 2));
        var engine = s.Add(P0, Make("Tough Engine", "Artifact", "{2}", null,
            "{2}, {T}: Target creature gets +0/+3 for as long as this artifact remains tapped.",
            """{ "mayNotUntap": true, "abilities": [{ "cost": "{2}, {T}", "targets": ["creature"], "effects": [{ "pump": [0, 3], "what": "target", "whileSourceTapped": true }], "text": "{2}, {T}: Target creature gets +0/+3 for as long as this artifact remains tapped." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.YesNo = (_, request) => !request.Prompt.StartsWith("Untap "); // the controller chooses not to untap the artifact
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 1 ? Steps(Activate(engine))(view, legal) : PassPriority.Instance;
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 2 }) s.Card(engine).Tapped = false; };
        await s.RunUntilTurn(3);

        Assert.Equal(2, s.Card(bear).Toughness);
    }

    [Fact]
    public async Task AYouGetEnergyTriggerFiresOncePerEnergyGainOfTheActivation()
    {
        var s = new Scenario();
        s.Add(P0, Make("Energy Watch", "Artifact", "{1}", null, "Whenever you get one or more {E}, you gain 1 life.",
            """{ "abilities": [{ "trigger": "youGetEnergy", "effects": [{ "gainLife": 1 }], "text": "Whenever you get one or more {E}, you gain 1 life." }] }"""));
        var battery = s.Add(P0, Make("Energy Battery", "Artifact", "{1}", null, "{T}: You get {E}{E}.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "getEnergy": 2 }], "text": "{T}: You get {E}{E}." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(battery));
        await s.RunUntilTurn();

        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // one trigger for the activation, not one per energy
    }

    [Fact]
    public async Task ACreatureWithAnExtraBlockKeywordBlocksThreeAttackers()
    {
        var s = new Scenario();
        var guard = s.Add(P1, Make("Mesh Guard", "Creature — Wall", "{2}", "2/5",
            "Can block an additional ninety-nine creatures each combat.",
            """{ "abilities": [{ "static": { "affects": "self", "keywords": ["Can block an additional ninety-nine creatures each combat"] }, "text": "Can block an additional ninety-nine creatures each combat." }] }"""));
        var raiders = Enumerable.Range(0, 3).Select(_ => s.Add(P0, Creature("Raider", 1, 1))).ToList();
        var blocks = new List<BlockDeclaration>();
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) =>
        {
            blocks = attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
            return blocks;
        };
        await s.RunUntilTurn();

        Assert.Equal(3, blocks.Count);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life); // every block was accepted, so no raider dealt damage
        Assert.Equal(Zone.Battlefield, s.Card(guard).Zone);
    }

    [Fact]
    public async Task AFlipTwoCoinsIgnoreOneRuleAsksToKeepACoinWhenTheCoinsDiffer()
    {
        bool anyAsked = false;
        for (int seed = 1; seed <= 20; seed++)
        {
            var s = new Scenario(seed);
            var coin = s.Add(P0, Make("Coin Engine", "Artifact", "{1}", null, "{T}: Flip a coin. If you win the flip, you gain 5 life.",
                """{ "rules": ["FlipTwoCoinsIgnoreOne"], "abilities": [{ "cost": "{T}", "effects": [{ "flipCoin": true, "won": [{ "gainLife": 5 }] }], "text": "{T}: Flip a coin. If you win the flip, you gain 5 life." }] }"""));
            bool asked = false;
            s.Attacker.YesNo = (_, request) =>
            {
                if (request.Prompt.Contains("keep a coin")) asked = true;
                return true; // keep a coin that came up won
            };
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
            s.Attacker.Act = Steps(Activate(coin));
            await s.RunUntilTurn();

            int life = s.Game.State.GetPlayer(P0).Life;
            Assert.Contains(life, new[] { 20, 25 });
            if (asked) Assert.Equal(25, life); // keeping the coin that came up won wins the flip
            anyAsked |= asked;
        }

        Assert.True(anyAsked);
    }

    [Fact]
    public async Task ADealsDamageToPlayerTriggerMakesThePlayerDiscardWhenTheCreatureHitsThem()
    {
        var s = new Scenario();
        s.Add(P0, Make("Hollow Hunter", "Creature — Zombie", "{1}", "2/2",
            "Whenever this creature deals damage to a player, that player discards a card.",
            """{ "abilities": [{ "trigger": "dealsDamageToPlayer", "effects": [{ "discard": 1, "who": "triggeredPlayer" }], "text": "Whenever this creature deals damage to a player, that player discards a card." }] }"""));
        int before = -1;
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            before = s.Game.State.GetPlayer(P1).Hand.Count;
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn();

        Assert.True(before >= 0);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(before - 1, s.Game.State.GetPlayer(P1).Hand.Count);
    }

    [Fact]
    public async Task ADealsDamageToPlayerTriggerDoesNotFireWhenTheCreatureIsBlocked()
    {
        var s = new Scenario();
        s.Add(P0, Make("Hollow Hunter", "Creature — Zombie", "{1}", "2/2",
            "Whenever this creature deals damage to a player, that player discards a card.",
            """{ "abilities": [{ "trigger": "dealsDamageToPlayer", "effects": [{ "discard": 1, "who": "triggeredPlayer" }], "text": "Whenever this creature deals damage to a player, that player discards a card." }] }"""));
        s.Add(P1, Creature("Stone Wall", 0, 5));
        int before = -1;
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            before = s.Game.State.GetPlayer(P1).Hand.Count;
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        s.Defender.Block = (_, blockers, attackers) => attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
        await s.RunUntilTurn();

        Assert.True(before >= 0);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life); // the damage went to the wall
        Assert.Equal(before, s.Game.State.GetPlayer(P1).Hand.Count);
    }

    [Theory]
    [InlineData(3, 1)] // three damage from one source: one discard, once for the damage event
    [InlineData(2, 0)] // two damage is less than three
    public async Task AnOpponentDealtThreeOrMoreDamageByOneSourceMakesThemDiscardOnce(int power, int discards)
    {
        var s = new Scenario();
        s.Add(P0, Make("Pain Lens", "Artifact", "{1}", null,
            "Whenever an opponent is dealt 3 or more damage by a single source, that player discards a card.",
            """{ "abilities": [{ "trigger": "opponentDealtDamage", "if": { "atLeast": "triggerAmount", "value": 3 }, "effects": [{ "discard": 1, "who": "triggeredPlayer" }], "text": "Whenever an opponent is dealt 3 or more damage by a single source, that player discards a card." }] }"""));
        s.Add(P0, Creature("Lunge Bear", power, 2));
        int before = -1;
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            before = s.Game.State.GetPlayer(P1).Hand.Count;
            return attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn();

        Assert.True(before >= 0);
        Assert.Equal(20 - power, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(before - discards, s.Game.State.GetPlayer(P1).Hand.Count);
    }

    [Fact]
    public async Task ADealtDamageTriggerGivesPoisonToTheController()
    {
        var s = new Scenario();
        s.Add(P1, Make("Thorn Wall", "Creature — Wall", "{2}", "0/5",
            "Whenever a source deals damage to this creature, that source's controller gets a poison counter.",
            """{ "abilities": [{ "trigger": "dealtDamage", "effects": [{ "poison": 1, "who": "triggeredPlayer" }], "text": "Whenever a source deals damage to this creature, that source's controller gets a poison counter." }] }"""));
        s.Add(P0, Creature("Lunge Bear", 2, 2));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.GetPlayer(P0).Poison); // the attacking source's controller
        Assert.Equal(0, s.Game.State.GetPlayer(P1).Poison);
    }

    private const string HazeFrame = """
        { "abilities": [
          { "trigger": "enters", "targets": ["creature"], "effects": [{ "phaseOut": "target", "untilLeaves": true, "tapAsItPhasesIn": true }],
            "text": "When this enchantment enters, target creature phases out until this enchantment leaves the battlefield. Tap that creature as it phases in this way." },
          { "cost": "sacrifice", "effects": [], "text": "Sacrifice this enchantment: Nothing happens." }] }
        """;

    [Fact]
    public async Task APhasedOutCreatureIsTappedWhenItPhasesBackIn()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P1, Creature("Field Bear", 2, 2));
        var frame = s.InHand(P0, Make("Haze Frame", "Enchantment", "{2}", null,
            "When this enchantment enters, target creature phases out until this enchantment leaves the battlefield. Tap that creature as it phases in this way.", HazeFrame));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        bool? tappedAsItPhasedIn = null;
        s.Attacker.Act = (_, legal) =>
            s.Game.State.Battlefield.Contains(bear) ? Cast(frame)(legal) ?? PassPriority.Instance
            : s.Game.State.Stack.Count == 0 ? Activate(frame)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Game.EventRaised += e => { if (e is Events.PhasedIn p && p.Card == bear) tappedAsItPhasedIn = s.Card(bear).Tapped; };
        await s.RunUntilTurn();

        Assert.True(tappedAsItPhasedIn.HasValue); // the enchantment was sacrificed, so the creature phased in
        Assert.True(tappedAsItPhasedIn!.Value); // checked as it phased in: P1's untap step of turn 2 untaps it afterwards
    }

    [Fact]
    public async Task AThisSpellToHandEffectReturnsTheSpellToItsOwnersHandInsteadOfTheGraveyard()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var spell = s.InHand(P0, Make("Loop Note", "Sorcery", "{R}", null, "You gain 1 life. Return this spell to its owner's hand.",
            """{ "spell": { "effects": [{ "gainLife": 1 }, { "thisSpellToHand": true }], "text": "You gain 1 life. Return this spell to its owner's hand." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(spell));
        Zone? zoneAfterResolving = null;
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == spell) zoneAfterResolving = s.Card(spell).Zone; };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Hand, zoneAfterResolving); // read as it resolves: the cleanup step may discard down to hand size afterwards
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Theory]
    [InlineData(true, Zone.Battlefield)]
    [InlineData(false, Zone.Hand)]
    public async Task AnOpponentMayCastACreatureSpellOnTheControllersTurnOnlyWhileTheGrantIsOut(bool granted, Zone expected)
    {
        var s = new Scenario();
        if (granted) s.Add(P0, Make("Flash Lantern", "Artifact", "{1}", null, "Any player may cast creature spells as though they had flash.",
            """{ "abilities": [{ "spellCost": { "spells": { "types": ["creature"] }, "amount": 0, "grantsFlash": true, "everyone": true }, "text": "Any player may cast creature spells as though they had flash." }] }"""));
        s.Lands(P1, 1);
        var bear = s.InHand(P1, Creature("Ambush Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = Steps(Cast(bear));
        await s.RunUntilTurn();

        Assert.Equal(expected, s.Card(bear).Zone); // P1 cast it during P0's first turn only with the grant
    }

    [Fact]
    public async Task AnAttackingCreaturePhasesOutAtEndOfCombatAndANonAttackerDoesNot()
    {
        var s = new Scenario();
        s.Add(P0, Make("Fogbank Warden", "Enchantment", "{1}", null,
            "Whenever a creature you control attacks, it phases out at end of combat.",
            """{ "abilities": [{ "trigger": "creatureAttacks", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "atEndOfCombat": true, "about": "triggered", "effects": [{ "phaseOut": "triggered" }] }], "text": "Whenever a creature you control attacks, it phases out at end of combat." }] }"""));
        var attacker = s.Add(P0, Creature("Veil Bear", 2, 2));
        var stay = s.Add(P0, Creature("Idle Wolf", 2, 2));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == attacker).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.DoesNotContain(attacker, s.Game.State.Battlefield);
        Assert.Contains(stay, s.Game.State.Battlefield);
    }

    [Fact]
    public async Task AnEffectThatCreatesOneTreasureCreatesTwoWithThisRule()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Hoard Golem", "Creature — Golem", "{3}", "3/3",
            "If you would create one or more Treasure tokens, instead create those tokens plus an additional Treasure token.",
            """{ "rules": ["ExtraTreasureWithTreasures"], "abilities": [] }"""));
        var cache = s.InHand(P0, Make("Treasure Cache", "Sorcery", "{R}", null, "Create a Treasure token.",
            """{ "spell": { "effects": [{ "tokens": 1, "token": "Treasure" }], "text": "Create a Treasure token." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(cache));
        await s.RunUntilTurn();

        Assert.Equal(2, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Treasure"));
    }

    [Theory]
    [InlineData("\"Food\"", "Food")]
    [InlineData("{ \"name\": \"Pup\", \"types\": \"Creature — Wolf\", \"colors\": [], \"power\": 1, \"toughness\": 1 }", "Pup")]
    public async Task AnEffectThatCreatesNoTreasureGetsNoExtraTreasure(string token, string name)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Hoard Golem", "Creature — Golem", "{3}", "3/3",
            "If you would create one or more Treasure tokens, instead create those tokens plus an additional Treasure token.",
            """{ "rules": ["ExtraTreasureWithTreasures"], "abilities": [] }"""));
        var make = s.InHand(P0, Make("Token Note", "Sorcery", "{R}", null, "Create a token.",
            "{ \"spell\": { \"effects\": [{ \"tokens\": 1, \"token\": " + token + " }], \"text\": \"Create a token.\" } }"));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(make));
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == name));
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Treasure"));
    }

    [Theory]
    [InlineData(3, 0)] // three cards in hand: no opponent has four or more
    [InlineData(4, 1)] // four cards in hand: one opponent, one Wolf
    public async Task AnUpkeepTokenCountEqualsTheOpponentsWithFourOrMoreCardsInHand(int handSize, int wolves)
    {
        var s = new Scenario();
        s.Add(P0, Make("Howl Keeper", "Enchantment", "{2}{G}", null,
            "At the beginning of your upkeep, create X 2/2 green Wolf creature tokens, where X is the number of your opponents with four or more cards in hand.",
            """{ "abilities": [{ "trigger": "upkeep", "effects": [{ "tokens": { "opponentsWithHandAtLeast": 4 }, "token": { "name": "Wolf", "types": "Creature — Wolf", "power": 2, "toughness": 2, "colors": ["G"] } }], "text": "At the beginning of your upkeep, create X 2/2 green Wolf creature tokens, where X is the number of your opponents with four or more cards in hand." }] }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) ShrinkHand(s, P1, handSize); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(wolves, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Wolf"));
    }

    [Fact]
    public async Task ACardInHandWithAnExileFromHandManaAbilityPaysForASpell()
    {
        var s = new Scenario();
        var guide = s.InHand(P0, Make("Mist Guide", "Creature — Spirit", "{0}", "2/2",
            "Exile this card from your hand: Add {R}.",
            """{ "abilities": [{ "cost": "exileFromHand", "effects": [{ "addMana": "{R}" }], "text": "Exile this card from your hand: Add {R}." }] }"""));
        var spell = s.InHand(P0, Make("Ember Note", "Sorcery", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.Step == Step.PrecombatMain ? Steps(Activate(guide), Cast(spell))(view, legal) : PassPriority.Instance; // the mana empties between steps
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(guide).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task APutFromHandByChargeCountersOffersOnlyTheCreatureWithThatManaValue()
    {
        var s = new Scenario();
        var vial = s.Add(P0, Make("Charge Vial", "Artifact", "{1}", null,
            "{T}: You may put a creature card from your hand onto the battlefield if its mana value equals the number of charge counters on this artifact.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "putFromHand": { "types": ["creature"], "manaValueIsSourceCounters": "charge" }, "one": true }], "text": "{T}: You may put a creature card from your hand onto the battlefield if its mana value equals the number of charge counters on this artifact." }] }"""));
        s.Card(vial).Counters[CounterKind.Charge] = 2;
        var small = s.InHand(P0, Vanilla("Two Drake", "{1}{G}", "Drake", 2, 2));
        var large = s.InHand(P0, Vanilla("Three Drake", "{2}{G}", "Drake", 3, 3));
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Choose = (_, request) =>
        {
            offered = request.Options.Select(c => c.Id).ToList();
            return request.Options.Where(c => c.Id == small).Select(c => c.Id).ToList();
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.Step == Step.PrecombatMain ? Steps(Activate(vial))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(small, offered!);
        Assert.DoesNotContain(large, offered!); // mana value three is not the two counters
        Assert.Equal(Zone.Battlefield, s.Card(small).Zone);
        Assert.Equal(Zone.Hand, s.Card(large).Zone);
    }

    [Fact]
    public async Task AnUnlessCostThatExilesTheTopCreatureCardExilesTheLastOneAddedToTheGraveyardWhenPaid()
    {
        var s = new Scenario();
        var ghoul = s.Add(P0, Make("Barrow Skulker", "Creature — Zombie", "{2}{B}", "2/2",
            "At the beginning of your upkeep, sacrifice this creature unless you exile the top creature card of your graveyard.",
            """{ "abilities": [{ "trigger": "upkeep", "effects": [{ "unless": "you", "options": [{ "exileGraveyard": 1, "exileGraveyardFilter": { "types": ["creature"] }, "exileTopmost": true }], "otherwise": [{ "sacrificeIt": "self" }] }], "text": "At the beginning of your upkeep, sacrifice this creature unless you exile the top creature card of your graveyard." }] }"""));
        var below = PutInZone(s, P0, Vanilla("Old Shade", "{1}{B}", "Zombie", 2, 2), Zone.Graveyard);
        var top = PutInZone(s, P0, Vanilla("New Shade", "{1}{B}", "Zombie", 2, 2), Zone.Graveyard);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(below).Zone);
        Assert.Equal(Zone.Exile, s.Card(top).Zone); // the last card put into the graveyard is its top
        Assert.Equal(Zone.Battlefield, s.Card(ghoul).Zone);
    }

    [Fact]
    public async Task AnUnlessCostThatExilesTheTopCreatureCardSacrificesTheCreatureWithoutOneInTheGraveyard()
    {
        var s = new Scenario();
        var ghoul = s.Add(P0, Make("Barrow Skulker", "Creature — Zombie", "{2}{B}", "2/2",
            "At the beginning of your upkeep, sacrifice this creature unless you exile the top creature card of your graveyard.",
            """{ "abilities": [{ "trigger": "upkeep", "effects": [{ "unless": "you", "options": [{ "exileGraveyard": 1, "exileGraveyardFilter": { "types": ["creature"] }, "exileTopmost": true }], "otherwise": [{ "sacrificeIt": "self" }] }], "text": "At the beginning of your upkeep, sacrifice this creature unless you exile the top creature card of your graveyard." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(ghoul).Zone);
    }

    [Fact]
    public async Task AChargeCounterRemovalAddsOneManaOfAnyColorForEachCounterAndAsksEachColorSeparately()
    {
        var s = new Scenario();
        var relic = s.Add(P0, Make("Charge Relic", "Artifact", "{2}", null,
            "{T}: Add one mana of any color.\n{T}: Put a charge counter on this artifact.\nAt the beginning of your first main phase, remove all charge counters from this artifact. Add one mana of any color for each charge counter removed this way.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "addManaAnyColor": 1 }], "text": "{T}: Add one mana of any color." }, { "cost": "{T}", "effects": [{ "counters": 1, "what": "self", "kind": "charge" }], "text": "{T}: Put a charge counter on this artifact." }, { "trigger": "precombatMain", "effects": [{ "removeCounters": { "counters": "charge" }, "what": "self", "kind": "charge" }, { "addManaAnyColor": "countersRemovedThisWay", "eachSeparately": true }], "text": "At the beginning of your first main phase, remove all charge counters from this artifact. Add one mana of any color for each charge counter removed this way." }] }"""));
        s.Card(relic).Counters[CounterKind.Charge] = 2;
        int asked = 0;
        s.Attacker.Option = (_, request) => request.Kind == OptionKind.Color ? asked++ : 0; // the first color asked is white, the second blue
        (int total, int white, int blue)? pool = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, _) =>
        {
            // Read once the trigger has resolved: the counters are gone and the mana is still in the pool of this step.
            if (pool is null && view.Step == Step.PrecombatMain && s.Card(relic).CounterCount(CounterKind.Charge) == 0)
            {
                var mana = s.Game.State.GetPlayer(P0).ManaPool;
                pool = (Enum.GetValues<ManaType>().Sum(t => mana.AllOf(t)), mana.AllOf(ManaType.White), mana.AllOf(ManaType.Blue)); // artifact mana is restricted mana, outside the plain amounts
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.NotNull(pool);
        Assert.Equal(2, pool!.Value.total);
        Assert.Equal(1, pool.Value.white);
        Assert.Equal(1, pool.Value.blue);
        Assert.Equal(2, asked); // the color question was asked for each mana, and the answers differed
        Assert.Equal(0, s.Card(relic).CounterCount(CounterKind.Charge));
    }

    [Fact]
    public async Task ATokenForTheTargetPlayerGoesToThatPlayer()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var catapult = s.Add(P0, Make("Acorn Engine", "Artifact", "{2}", null,
            "{1}, {T}: This artifact deals 1 damage to any target. That permanent's controller or that player creates a 1/1 green Squirrel creature token.",
            """{ "abilities": [{ "cost": "{1}, {T}", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }, { "tokens": 1, "token": { "name": "Squirrel", "types": "Creature — Squirrel", "power": 1, "toughness": 1, "colors": ["G"] }, "for": "targetPlayerOrController" }], "text": "{1}, {T}: This artifact deals 1 damage to any target. That permanent's controller or that player creates a 1/1 green Squirrel creature token." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(catapult));
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Squirrel"));
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Squirrel"));
        Assert.Equal(19, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task ATokenForAnOpponentsCreatureGoesToThatCreaturesController()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var catapult = s.Add(P0, Make("Acorn Engine", "Artifact", "{2}", null,
            "{1}, {T}: This artifact deals 1 damage to any target. That permanent's controller or that player creates a 1/1 green Squirrel creature token.",
            """{ "abilities": [{ "cost": "{1}, {T}", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }, { "tokens": 1, "token": { "name": "Squirrel", "types": "Creature — Squirrel", "power": 1, "toughness": 1, "colors": ["G"] }, "for": "targetPlayerOrController" }], "text": "{1}, {T}: This artifact deals 1 damage to any target. That permanent's controller or that player creates a 1/1 green Squirrel creature token." }] }"""));
        var rival = s.Add(P1, Creature("Rival Bear", 2, 2));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(rival) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(catapult));
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.PermanentsControlledBy(P1).Count(c => c.Name == "Squirrel"));
        Assert.Equal(0, s.Game.State.PermanentsControlledBy(P0).Count(c => c.Name == "Squirrel"));
    }

    [Fact]
    public async Task AReturnExiledWithThisUnderYourControlReturnsTheCreatureUnderYourControl()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var vault = s.Add(P0, Make("Cold Vault", "Artifact", "{3}", null,
            "{3}: Exile target creature you control.\nSacrifice this artifact: Return each creature card exiled with this artifact to the battlefield under your control.",
            """{ "abilities": [{ "cost": "{3}", "targets": [{ "kind": "permanent", "filter": { "types": ["creature"], "controller": "you" }, "text": "target creature you control" }], "effects": [{ "exile": "target", "linked": true }], "text": "{3}: Exile target creature you control." }, { "cost": "sacrifice", "effects": [{ "returnExiledWithThis": true, "to": "battlefield", "underYourControl": true, "filter": { "types": ["creature"] } }], "text": "Sacrifice this artifact: Return each creature card exiled with this artifact to the battlefield under your control." }] }"""));
        var bear = s.Add(P1, Creature("Stolen Bear", 2, 2));
        s.Card(bear).Controller = P0;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            int index = s.Card(bear).Zone == Zone.Battlefield ? 0 : 1; // first exile the creature, then sacrifice the artifact
            return (PlayerAction?)legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == vault && a.Index == index) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(P0, s.Card(bear).Controller); // back under the controller's control, not its owner's
        Assert.Equal(Zone.Graveyard, s.Card(vault).Zone);
    }

    [Fact]
    public async Task AFaceUpExiledCardCanBeTargetedAndIsShuffledIntoItsOwnersLibrary()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var exiled = PutInZone(s, P1, Vanilla("Exiled Bear", "{1}", "Bear", 2, 2), Zone.Exile);
        var sweeper = s.InHand(P0, Make("Gap Sweeper", "Creature — Wizard", "{1}", "2/2",
            "When this creature enters, choose target face-up exiled card. Its owner shuffles it into their library.",
            """{ "abilities": [{ "trigger": "enters", "targets": [{ "kind": "exiledCard", "controller": "any", "filter": { "faceDown": false }, "text": "target face-up exiled card" }], "effects": [{ "shuffleIntoLibrary": "target" }], "text": "When this creature enters, choose target face-up exiled card. Its owner shuffles it into their library." }] }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(exiled) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sweeper));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Library, s.Card(exiled).Zone);
        Assert.Contains(exiled, s.Game.State.GetPlayer(P1).Library);
    }

    [Fact]
    public async Task AFaceDownExiledCardIsNotALegalTargetForAFaceUpFilter()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var hidden = PutInZone(s, P1, Vanilla("Hidden Bear", "{1}", "Bear", 2, 2), Zone.Exile);
        s.Card(hidden).FaceDown = true;
        var open = PutInZone(s, P1, Vanilla("Open Bear", "{1}", "Bear", 2, 2), Zone.Exile);
        IReadOnlyList<Target>? offered = null;
        var sweeper = s.InHand(P0, Make("Gap Sweeper", "Creature — Wizard", "{1}", "2/2",
            "When this creature enters, choose target face-up exiled card. Its owner shuffles it into their library.",
            """{ "abilities": [{ "trigger": "enters", "targets": [{ "kind": "exiledCard", "controller": "any", "filter": { "faceDown": false }, "text": "target face-up exiled card" }], "effects": [{ "shuffleIntoLibrary": "target" }], "text": "When this creature enters, choose target face-up exiled card. Its owner shuffles it into their library." }] }"""));
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0].First(t => t.Card == open) }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(sweeper));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(open), offered!);
        Assert.DoesNotContain(Target.Of(hidden), offered!); // exiled face down: not a face-up card
        Assert.Equal(Zone.Exile, s.Card(hidden).Zone);
        Assert.Equal(Zone.Library, s.Card(open).Zone);
    }

    [Fact]
    public async Task AnAbilitiesTooManaPaysForAnActivatedAbilityOfACreature()
    {
        var s = new Scenario();
        for (int i = 0; i < 4; i++) s.Add(P0, GenericCards.Forest);
        var keep = s.Add(P0, Make("Grove Keep", "Land", "", null,
            "{2}{G}{G}, {T}: Add six {G}. Spend this mana only to cast creature spells or activate abilities of creatures.",
            """{ "abilities": [{ "cost": "{2}{G}{G}, {T}", "effects": [{ "addMana": "{G}{G}{G}{G}{G}{G}", "onlyFor": { "types": ["creature"] }, "abilitiesToo": true }], "text": "{2}{G}{G}, {T}: Add six {G}. Spend this mana only to cast creature spells or activate abilities of creatures." }] }"""));
        var bear = s.Add(P0, Make("Rune Bear", "Creature — Bear", "{1}{G}", "2/2",
            "{G}{G}{G}{G}{G}{G}: You gain 3 life.",
            """{ "abilities": [{ "cost": "{G}{G}{G}{G}{G}{G}", "effects": [{ "gainLife": 3 }], "text": "{G}{G}{G}{G}{G}{G}: You gain 3 life." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.Step == Step.PrecombatMain ? Steps(Activate(keep), Activate(bear))(view, legal) : PassPriority.Instance; // the mana empties between steps
        await s.RunUntilTurn();

        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the restricted mana paid for the creature's ability
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
    }

    [Fact]
    public async Task AnAuraThatSetsALandTypeMakesTheCreatureAColorlessForestAndNotACreature()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P1, Vanilla("Wild Bear", "{1}{G}", "Bear", 2, 2));
        var aura = s.InHand(P0, Make("Thicket Song", "Enchantment — Aura", "{2}", null,
            "Enchant permanent\nEnchanted permanent is a colorless Forest land.",
            """{ "abilities": [{ "static": { "affects": "enchanted", "setTypes": ["land"], "setLandType": "Forest", "setColors": [] }, "text": "Enchanted permanent is a colorless Forest land." }] }""", "Enchant"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(aura));
        await s.RunUntilTurn();

        var card = s.Card(bear);
        Assert.Equal(Zone.Battlefield, s.Card(aura).Zone);
        Assert.False(card.Is(CardType.Creature));
        Assert.True(card.Is(CardType.Land));
        Assert.True(card.HasSubtype("Forest"));
        Assert.False(card.HasSubtype("Bear")); // a creature subtype does not fit a land
        Assert.Empty(card.Colors);
    }

    [Fact]
    public async Task AnAbilityCostReductionForEveryoneLowersTheOpponentsCreatureAbilityCost()
    {
        var s = new Scenario();
        s.Add(P0, Make("Lodestone Idol", "Artifact", "{2}", null,
            "Activated abilities of creatures cost {1} less to activate, but never less than one mana.",
            """{ "abilities": [{ "abilityCost": { "sources": { "types": ["creature"], "controller": "any" }, "amount": 1, "leavesOneMana": true, "everyone": true }, "text": "Activated abilities of creatures cost {1} less to activate, but never less than one mana." }] }"""));
        var bear = s.Add(P1, Make("Gift Bear", "Creature — Bear", "{1}", "2/2", "{2}: You gain 1 life.",
            """{ "abilities": [{ "cost": "{2}", "effects": [{ "gainLife": 1 }], "text": "{2}: You gain 1 life." }] }"""));
        s.Lands(P1, 1); // one land pays the reduced cost of {1}, not the printed {2}
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = Steps(Activate(bear));
        await s.RunUntilTurn();

        Assert.Equal(21, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnAbilityCostReductionLeavesOneManaSoAOneManaCreatureAbilityStillCosts()
    {
        var s = new Scenario();
        s.Add(P0, Make("Lodestone Idol", "Artifact", "{2}", null,
            "Activated abilities of creatures cost {1} less to activate, but never less than one mana.",
            """{ "abilities": [{ "abilityCost": { "sources": { "types": ["creature"], "controller": "any" }, "amount": 1, "leavesOneMana": true, "everyone": true }, "text": "Activated abilities of creatures cost {1} less to activate, but never less than one mana." }] }"""));
        var bear = s.Add(P1, Make("Lamp Bear", "Creature — Bear", "{1}", "2/2", "{1}: You gain 1 life.",
            """{ "abilities": [{ "cost": "{1}", "effects": [{ "gainLife": 1 }], "text": "{1}: You gain 1 life." }] }"""));
        bool listed = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (_, legal) =>
        {
            listed |= legal.OfType<ActivateAbility>().Any(a => a.Source == bear); // no land: a cost reduced to nothing would be payable
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(listed);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    private const string WardingChantScript = """
        { "kicker": "{W}", "spell": { "targets": ["player"], "effects": [
          { "cantCastSpellsThisTurn": "target" },
          { "if": "kicked", "then": [{ "playerCantAttackThisTurn": "everyone" }] }],
          "text": "Target player can't cast spells this turn. If this spell was kicked, creatures can't attack this turn." } }
        """;

    [Fact]
    public async Task ACantCastSpellsThisTurnEffectStopsTheTargetPlayerUntilTheTurnEnds()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        var chant = s.InHand(P0, Make("Warding Chant", "Instant", "{W}", null,
            "Kicker {W}\nTarget player can't cast spells this turn. If this spell was kicked, creatures can't attack this turn.", WardingChantScript));
        s.Lands(P1, 1);
        var note = s.InHand(P1, Make("Quick Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        bool resolved = false, castableBefore = false, checkedAfter = false, castableAfter = false;
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == chant) resolved = true; };
        s.Attacker.YesNo = (_, _) => false; // not kicked
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(chant));
        s.Defender.Act = (_, legal) =>
        {
            bool castable = legal.OfType<CastSpell>().Any(c => c.Card == note);
            if (!resolved) castableBefore |= castable; // with the chant on the stack, the note could be cast
            else { checkedAfter = true; castableAfter |= castable; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(castableBefore);
        Assert.True(checkedAfter);
        Assert.False(castableAfter);
        Assert.Equal(Zone.Hand, s.Card(note).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life);
    }

    [Theory]
    [InlineData(true, 20)] // kicked: no creature can attack this turn
    [InlineData(false, 18)] // not kicked: the creature attacks
    public async Task AKickedWardingChantStopsEveryCreatureFromAttackingThatTurn(bool kicked, int life)
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, Creature("Field Bear", 2, 2));
        var chant = s.InHand(P0, Make("Warding Chant", "Instant", "{W}", null,
            "Kicker {W}\nTarget player can't cast spells this turn. If this spell was kicked, creatures can't attack this turn.", WardingChantScript));
        s.Attacker.YesNo = (_, request) => !request.Prompt.Contains("kick", StringComparison.OrdinalIgnoreCase) || kicked;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Act = Steps(Cast(chant));
        await s.RunUntilTurn();

        Assert.Equal(life, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AProtectionFromOwnColorsCreatureCantBeTargetedByAnOpponentsSpellOfThatColor()
    {
        var s = new Scenario();
        s.Lands(P1, 1);
        var ember = s.Add(P0, Make("Ember Knight", "Creature — Knight", "{R}", "2/2",
            "This creature has protection from each of its colors.",
            """{ "abilities": [{ "static": { "affects": "self", "protectionFromOwnColors": true }, "text": "This creature has protection from each of its colors." }] }"""));
        var other = s.Add(P0, Creature("Plain Bear", 2, 2));
        var zap = s.InHand(P1, Make("Spark Zap", "Instant", "{R}", null, "This spell deals 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Defender.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0].First(t => t.Card == other) }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = Steps(Cast(zap));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.DoesNotContain(Target.Of(ember), offered!); // red spell, red creature: protection from its own color
        Assert.Contains(Target.Of(other), offered!);
        Assert.Equal(Zone.Graveyard, s.Card(zap).Zone);
    }

    [Fact]
    public async Task AFilterForModularCreaturesOffersOnlyTheCreatureWithModular()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var drone = s.Add(P1, Make("Stack Drone", "Creature — Drone", "{1}", "1/1", "Modular 2", null, "Modular"));
        var bear = s.Add(P1, Creature("Plain Bear", 2, 2));
        var pin = s.InHand(P0, Make("Pin Note", "Sorcery", "{R}", null, "Tap target creature with modular.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["creature"], "hasModular": true }, "text": "target creature with modular" }], "effects": [{ "tap": "target" }], "text": "Tap target creature with modular." } }"""));
        IReadOnlyList<Target>? offered = null;
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { request.Legal[0].First(t => t.Card == drone) }; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(pin));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(drone), offered!);
        Assert.DoesNotContain(Target.Of(bear), offered!); // no Modular: not a creature with modular
        Assert.Equal(Zone.Graveyard, s.Card(pin).Zone);
    }

    [Fact]
    public async Task AFogDoesNotPreventCombatDamageFromYourCreaturesWhileTheRuleIsOut()
    {
        var s = new Scenario();
        s.Add(P0, Make("Unbroken Standard", "Enchantment", "{1}", null,
            "Combat damage that would be dealt by creatures you control can't be prevented.",
            """{ "rules": ["YourCreaturesCombatDamageUnpreventable"], "abilities": [] }"""));
        var bear = s.Add(P0, Creature("Lunge Bear", 2, 2));
        var wall = s.Add(P1, Creature("Rival Bear", 2, 2));
        s.Lands(P1, 1);
        var fog = s.InHand(P1, Make("Test Mist", "Instant", "{1}", null, "Prevent all combat damage that would be dealt this turn.",
            """{ "spell": { "effects": [{ "preventDamage": true, "combatOnly": true }], "text": "Prevent all combat damage that would be dealt this turn." } }"""));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => attackers.Select(a => new BlockDeclaration(blockers[0], a)).ToList();
        s.Defender.Act = Steps(Cast(fog));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(wall).Zone); // the damage from Lunge Bear was not prevented
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone); // the damage from Rival Bear was prevented
    }

    [Theory]
    [InlineData(true, 23)] // cast from the graveyard with escape: the enters trigger gains 3 life
    [InlineData(false, 20)] // cast from hand for its mana cost: the condition is not met
    public async Task AnEntersTriggerIfEscapedGainsLifeOnlyWhenCastWithEscape(bool escaped, int life)
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var revenant = Make("Cinder Revenant", "Creature — Spirit", "{R}", "2/2",
            "Escape—{2}, Exile two other cards from your graveyard. (You may cast this card from your graveyard for its escape cost.)\n"
            + "When this creature enters, if it escaped, you gain 3 life.",
            """{ "abilities": [{ "trigger": "enters", "if": "escaped", "effects": [{ "gainLife": 3 }], "text": "When this creature enters, if it escaped, you gain 3 life." }] }""", "Escape");
        var id = escaped ? PutInZone(s, P0, revenant, Zone.Graveyard) : s.InHand(P0, revenant);
        if (escaped)
        {
            PutInZone(s, P0, Vanilla("Bone A", "{1}", "Zombie", 1, 1), Zone.Graveyard);
            PutInZone(s, P0, Vanilla("Bone B", "{1}", "Zombie", 1, 1), Zone.Graveyard);
        }
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.Step == Step.PrecombatMain ? Steps(Cast(id))(view, legal) : PassPriority.Instance; // the mana empties between steps
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(id).Zone);
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnOpponentsNoncreatureSpellCostsTwoMoreOnlyUntilTheControllersNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var decree = s.InHand(P0, Make("Tax Decree", "Sorcery", "{R}", null,
            "Noncreature spells your opponents cast cost {2} more to cast until your next turn.",
            """{ "spell": { "effects": [{ "opponentSpellsCostMoreUntilYourNextTurn": { "not": ["creature"] }, "amount": 2 }], "text": "Noncreature spells your opponents cast cost {2} more to cast until your next turn." } }"""));
        var note = s.InHand(P0, Make("Quick Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Lands(P1, 3);
        var rite = s.InHand(P1, Make("Quick Rite", "Instant", "{1}{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var bear = s.InHand(P1, Vanilla("Field Bear", "{1}{R}", "Bear", 2, 2));
        bool? riteOnTaxedTurn = null, bearOnTaxedTurn = null, riteAfterTax = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        // The controller casts its own spells after the tax resolves: the note is not taxed, and it is cast with the mana the decree left.
        s.Attacker.Act = (view, legal) => view.Step == Step.PrecombatMain && s.Game.State.Stack.Count == 0 ? Steps(Cast(decree), Cast(note))(view, legal) : PassPriority.Instance;
        s.Defender.Act = (view, legal) =>
        {
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 2) // the tax is out: the creature costs its printed mana
            {
                riteOnTaxedTurn ??= legal.OfType<CastSpell>().Any(c => c.Card == rite);
                bearOnTaxedTurn ??= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            }
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 4) riteAfterTax ??= legal.OfType<CastSpell>().Any(c => c.Card == rite);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);

        Assert.NotNull(riteOnTaxedTurn);
        Assert.False(riteOnTaxedTurn!.Value); // three lands cannot pay {1}{R} and the {2} tax
        Assert.NotNull(bearOnTaxedTurn);
        Assert.True(bearOnTaxedTurn!.Value); // a creature spell is not taxed
        Assert.NotNull(riteAfterTax);
        Assert.True(riteAfterTax!.Value); // the tax ended at the start of P0's turn 3
        Assert.Equal(Zone.Graveyard, s.Card(decree).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(note).Zone); // the controller's own spell is not taxed
    }

    [Fact]
    public async Task EachDealsDamageToItsControllerHitsTheControllerOfEachCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Big", 2, 2));
        s.Add(P1, Creature("Wolf", 3, 3));
        var quake = s.InHand(P0, Make("Ground Quake", "Sorcery", "{R}", null,
            "Each creature deals damage equal to its power to its controller.",
            """{ "spell": { "effects": [{ "eachDealsDamageEqualToPower": { "each": { "types": ["creature"], "controller": "any" } }, "to": "itsController" }], "text": "Each creature deals damage equal to its power to its controller." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(quake));
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // the 2 power of the creature P0 controls
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the 3 power of the creature P1 controls
    }

    [Fact]
    public async Task AnAttackTaxFilteredByColorMakesOnlyTheNonblackAttackerPay()
    {
        var s = new Scenario();
        s.Add(P1, Make("Toll Gate", "Enchantment", "{1}", null,
            "Nonblack creatures can't attack you unless their controller pays {2} for each of those creatures.",
            """{ "attackTax": "{2}", "attackTaxPlayerOnly": true, "attackTaxFilter": { "notColors": ["B"] } }"""));
        var bear = s.Add(P0, Vanilla("Plain Bear", "{1}", "Bear", 2, 2));
        var shade = s.Add(P0, Make("Night Shade", "Creature — Specter", "{1}{B}", "2/2", "", null));
        int declarations = 0;
        // The first declaration includes the nonblack creature, which can't pay its tax; the next one declares only the black creature.
        s.Attacker.Attack = (_, attackers, defenders) => (declarations++ == 0 ? attackers : attackers.Where(a => a == shade))
            .Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.False(s.Card(bear).Tapped); // no mana to pay the {2} tax, so the nonblack creature stays home
        Assert.True(s.Card(shade).Tapped); // a black creature attacks free
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnOpponentCantCastACardWithTheNameOfAnExiledCardUntilTheExileEnds()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        s.Lands(P1, 2);
        s.Add(P1, Vanilla("Field Bear", "{1}{R}", "Bear", 2, 2));
        var seal = s.InHand(P0, Make("Name Seal", "Enchantment", "{2}", null,
            "When this enters, exile target nonland permanent an opponent controls until this leaves the battlefield. Your opponents can't cast spells with the same name as the exiled card.",
            """{ "opponentsCantCastExiledName": true, "abilities": [{ "trigger": "enters", "targets": [{ "kind": "permanent", "controller": "opponent", "filter": { "not": ["land"] } }], "effects": [{ "exileUntilLeaves": "target" }], "text": "When this enters, exile target nonland permanent an opponent controls until this leaves the battlefield." }] }"""));
        var breakNote = s.InHand(P0, Make("Break Note", "Sorcery", "{R}", null, "Destroy target enchantment.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["enchantment"] } }], "effects": [{ "destroy": "target" }], "text": "Destroy target enchantment." } }"""));
        var hidden = s.InHand(P1, Vanilla("Field Bear", "{1}{R}", "Bear", 2, 2));
        var other = s.InHand(P1, Vanilla("Other Bear", "{1}{R}", "Bear", 2, 2));
        bool? hiddenOnTurn2 = null, otherOnTurn2 = null, hiddenOnTurn4 = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Targets = (_, request) => request.Legal[0].ToList();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.Step != Step.PrecombatMain || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            var cast = view.TurnNumber == 1 ? Cast(seal)(legal) : view.TurnNumber == 3 ? Cast(breakNote)(legal) : null;
            return cast ?? PassPriority.Instance;
        };
        s.Defender.Act = (view, legal) =>
        {
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 2)
            {
                hiddenOnTurn2 ??= legal.OfType<CastSpell>().Any(c => c.Card == hidden);
                otherOnTurn2 ??= legal.OfType<CastSpell>().Any(c => c.Card == other);
            }
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 4) hiddenOnTurn4 ??= legal.OfType<CastSpell>().Any(c => c.Card == hidden);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);

        Assert.NotNull(hiddenOnTurn2);
        Assert.False(hiddenOnTurn2!.Value); // the exiled card's name is locked while the seal stays
        Assert.NotNull(otherOnTurn2);
        Assert.True(otherOnTurn2!.Value); // another name is castable
        Assert.NotNull(hiddenOnTurn4);
        Assert.True(hiddenOnTurn4!.Value); // the seal left on turn 3, so the name is free again
        Assert.Equal(Zone.Graveyard, s.Card(seal).Zone);
    }

    [Fact]
    public async Task ASacrificeCostRestrictionOnlyTargetsAPlayerDamagedBySourceAndStopsNoncreatureSpells()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Make("Raid Beast", "Creature — Beast", "{1}{G}", "2/2",
            "Sacrifice this creature: Target player who was dealt combat damage by this creature this turn can't cast noncreature spells until your next turn.",
            """{ "abilities": [{ "cost": "sacrifice", "targets": [{ "kind": "player", "combatDamagedBySourceThisTurn": true }], "effects": [{ "cantCastNoncreatureUntilYourNextTurn": "target" }], "text": "Sacrifice this creature: Target player who was dealt combat damage by this creature this turn can't cast noncreature spells until your next turn." }] }"""));
        s.Lands(P1, 2);
        var note = s.InHand(P1, Make("Quiet Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var bear = s.InHand(P1, Vanilla("Field Bear", "{1}{R}", "Bear", 2, 2));
        IReadOnlyList<Target>? offered = null;
        bool? noteOnTurn2 = null, bearOnTurn2 = null, noteOnTurn4 = null;
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Targets = (_, request) => { offered = request.Legal[0]; return new[] { Target.Of(P1) }; };
        s.Attacker.Act = (view, legal) => view.Step == Step.PostcombatMain && Activate(raider)(legal) is { } activate ? activate : PassPriority.Instance;
        s.Defender.Act = (view, legal) =>
        {
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 2)
            {
                noteOnTurn2 ??= legal.OfType<CastSpell>().Any(c => c.Card == note);
                bearOnTurn2 ??= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            }
            if (view.Step == Step.PrecombatMain && view.TurnNumber == 4) noteOnTurn4 ??= legal.OfType<CastSpell>().Any(c => c.Card == note);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(5);

        Assert.NotNull(offered);
        Assert.Contains(Target.Of(P1), offered!); // P1 was dealt combat damage by the creature
        Assert.DoesNotContain(Target.Of(P0), offered!); // P0 was not
        Assert.Equal(Zone.Graveyard, s.Card(raider).Zone);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.NotNull(noteOnTurn2);
        Assert.False(noteOnTurn2!.Value); // the noncreature spell is stopped until P0's next turn
        Assert.NotNull(bearOnTurn2);
        Assert.True(bearOnTurn2!.Value); // a creature spell is not stopped
        Assert.NotNull(noteOnTurn4);
        Assert.True(noteOnTurn4!.Value); // the restriction ended at the start of P0's turn 3
    }

    [Fact]
    public async Task AProwlFaerieIsCastableForItsProwlCostOnlyAfterAFaerieDealtCombatDamageAndDrawsOnlyForProwl()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Island);
        var attacker = s.Add(P0, Vanilla("Test Faerie", "{1}", "Faerie", 1, 1));
        var mist = s.InHand(P0, Make("Mist Faerie", "Creature — Faerie", "{3}{U}", "2/2",
            "Prowl {U}\nWhen this creature enters, if its prowl cost was paid, draw a card.",
            """{ "prowl": "{U}", "abilities": [{ "trigger": "enters", "if": "prowled", "effects": [{ "draw": 1 }], "text": "When this creature enters, if its prowl cost was paid, draw a card." }] }"""));
        bool? castBeforeDamage = null, castAfterDamage = null;
        int libraryBefore = -1;
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.Step == Step.PrecombatMain) castBeforeDamage ??= Cast(mist)(legal) is not null;
            if (view.Step != Step.PostcombatMain) return PassPriority.Instance;
            castAfterDamage ??= Cast(mist)(legal) is not null;
            if (libraryBefore >= 0 || Cast(mist)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.NotNull(castBeforeDamage);
        Assert.False(castBeforeDamage!.Value); // one Island cannot pay the printed cost, and no Faerie has dealt damage yet
        Assert.NotNull(castAfterDamage);
        Assert.True(castAfterDamage!.Value); // the Faerie dealt combat damage to a player this turn
        Assert.Equal(Zone.Battlefield, s.Card(mist).Zone);
        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count); // the enters trigger drew for the prowl cast
    }

    [Fact]
    public async Task AnExperienceCounterForEachSpellWithManaValueAboveTheCountIsGainedOnlyWhenItIsAbove()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        s.Add(P0, Make("Tally Engine", "Enchantment", "{1}", null,
            "Whenever you cast a spell with mana value greater than the number of experience counters you have, you get an experience counter.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "manaValueGreaterThan": "experience" }, "effects": [{ "getExperienceCounter": true }], "text": "Whenever you cast a spell with mana value greater than the number of experience counters you have, you get an experience counter." }] }"""));
        var first = s.InHand(P0, Make("Quick Note", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var second = s.InHand(P0, Make("Quick Dash", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var third = s.InHand(P0, Make("Quick Sip", "Instant", "{1}{R}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." } }"""));
        var order = new[] { first, second, third };
        var counters = new List<int>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.Step != Step.PrecombatMain || s.Game.State.Stack.Count > 0 || counters.Count == order.Length) return PassPriority.Instance;
            if (Cast(order[counters.Count])(legal) is not { } cast) return PassPriority.Instance;
            counters.Add(s.Game.State.GetPlayer(P0).Experience); // the counters before each spell
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(new[] { 0, 1, 1 }, counters); // the second 1-MV spell is not above one counter
        Assert.Equal(2, s.Game.State.GetPlayer(P0).Experience); // the 2-MV spell is above one counter
    }

    [Fact]
    public async Task AMonstrosityXDividesDamageAmongTheOpposingCreaturesAndTheSourceTakesTheirPower()
    {
        var s = new Scenario();
        for (int i = 0; i < 5; i++) s.Add(P0, GenericCards.Forest);
        var beast = s.Add(P0, Make("Test Beast", "Creature — Beast", "{1}{G}", "2/2",
            "Monstrosity X. When this creature becomes monstrous, it deals X damage divided as you choose among any number of target creatures your opponents control. Each of those creatures deals damage equal to its power to this creature.",
            """{ "abilities": [{ "cost": "{X}{X}{G}", "effects": [{ "monstrosity": "X" }], "text": "Monstrosity X." }, { "trigger": "becomesMonstrous", "targets": [{ "kind": "creature", "anyNumber": true, "controller": "opponent" }], "effects": [{ "divideDamage": "triggerAmount" }, { "eachDealsDamageEqualToPower": "eachTarget", "to": "self" }], "text": "When this creature becomes monstrous, it deals X damage divided as you choose among any number of target creatures your opponents control. Each of those creatures deals damage equal to its power to this creature." }] }"""));
        var first = s.Add(P1, Vanilla("Opp Bug", "{1}", "Insect", 1, 1));
        var second = s.Add(P1, Vanilla("Opp Mite", "{1}", "Insect", 1, 1));
        bool activated = false;
        int? damage = null;
        s.Attacker.Targets = (_, request) => request.Legal[0].ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.Step != Step.PrecombatMain) return PassPriority.Instance;
            if (!activated && Activate(beast)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            // Read once the monstrosity and its trigger have resolved, before the cleanup step clears the damage.
            if (activated && damage is null && s.Game.State.Stack.Count == 0) damage = s.Card(beast).Damage;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(first).Zone); // one damage each, from the divided X = 2
        Assert.Equal(Zone.Graveyard, s.Card(second).Zone);
        Assert.True(s.Card(beast).Monstrous);
        Assert.Equal(2, s.Card(beast).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(Zone.Battlefield, s.Card(beast).Zone); // the two 1-power creatures dealt 2 damage to the 4/4 source
        Assert.Equal(2, damage);
    }

    [Fact]
    public async Task AnAuraWithProtectionFromTheColorsOfYourPermanentsCantBeTargetedByThoseColors()
    {
        const string zapScript = """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "This spell deals 1 damage to target creature." } }""";
        var s = new Scenario();
        s.Add(P0, GenericCards.Plains);
        var brute = s.Add(P0, Creature("Brute", 2, 2));
        s.Add(P0, Make("Green Charm", "Artifact", "{G}", null, "", null));
        s.Add(P0, Make("Red Gem", "Artifact", "{R}", null, "", null));
        var aura = s.InHand(P0, Make("Veil Aura", "Enchantment — Aura", "{W}", null,
            "Enchant creature\nEnchanted creature has protection from each color among permanents you control.",
            """{ "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0], "protectionFromColorsAmongYourPermanents": true }, "text": "Enchanted creature has protection from each color among permanents you control." }] }""", "Enchant"));
        s.Add(P1, GenericCards.Mountain);
        s.Add(P1, GenericCards.Forest);
        s.Add(P1, GenericCards.Island);
        var red = s.InHand(P1, Make("Ember Zap", "Instant", "{R}", null, "This spell deals 1 damage to target creature.", zapScript));
        var green = s.InHand(P1, Make("Leaf Zap", "Instant", "{G}", null, "This spell deals 1 damage to target creature.", zapScript));
        var blue = s.InHand(P1, Make("Tide Zap", "Instant", "{U}", null, "This spell deals 1 damage to target creature.", zapScript));
        bool? redLegal = null, greenLegal = null;
        int? damage = null;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(brute) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(aura));
        s.Defender.Act = (view, legal) =>
        {
            if (view.TurnNumber != 2) return PassPriority.Instance;
            redLegal ??= Cast(red)(legal) is not null; // the enchanted creature is not a legal target for these colors
            greenLegal ??= Cast(green)(legal) is not null;
            return Cast(blue)(legal) ?? PassPriority.Instance;
        };
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == blue) damage = s.Card(brute).Damage; };
        await s.RunUntilTurn(3);

        Assert.False(redLegal);
        Assert.False(greenLegal);
        Assert.Equal(1, damage); // the blue spell was allowed to target the creature
        Assert.Equal(brute, s.Card(aura).AttachedTo);
    }

    [Theory]
    [InlineData(true)]  // a study counter is put on the enchantment, and no card is drawn
    [InlineData(false)] // the card is drawn
    public async Task ADrawInsteadOptionalStudyCounterIsPutWhenTheControllerSaysYes(bool yes)
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var lens = s.InHand(P0, Make("Study Lens", "Enchantment", "{1}", null,
            "If you would draw a card, you may put a study counter on this enchantment instead.",
            """{ "drawInstead": { "effects": [{ "counters": 1, "kind": "study", "what": "self" }], "optional": true, "text": "If you would draw a card, you may put a study counter on this enchantment instead." } }"""));
        var draw = s.InHand(P0, Make("Quiet Draw", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        bool asked = false;
        int before = -1, afterResolving = -1;
        s.Attacker.YesNo = (_, _) => { asked = true; return yes; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        // The enchantment is cast first and resolved before the draw, so only that draw is replaced (not the opening hand).
        s.Attacker.Act = (_, legal) =>
        {
            if (before >= 0 || s.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (Cast(lens)(legal) is { } castLens) return castLens;
            if (Cast(draw)(legal) is not { } cast) return PassPriority.Instance;
            before = s.Game.State.GetPlayer(P0).Hand.Count;
            return cast;
        };
        // Read as the spell resolves: the cleanup step discards down to seven cards afterwards.
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == draw) afterResolving = s.Game.State.GetPlayer(P0).Hand.Count; };
        await s.RunUntilTurn();

        Assert.True(asked);
        Assert.Equal(yes ? 1 : 0, s.Card(lens).CounterCount(CounterKind.Study));
        Assert.Equal(yes ? before - 1 : before, afterResolving); // the spell left the hand, and the draw happened only if not taken
    }

    [Theory]
    [InlineData(true)]  // an empty library: five counters instead of the draw, and no loss for drawing
    [InlineData(false)] // a library with cards: the draw is normal
    public async Task ADrawInsteadForAnEmptyLibraryPutsFiveCountersAndTheDrawDoesNotLoseTheGame(bool emptyLibrary)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var golem = s.Add(P0, Make("Hollow Golem", "Creature — Golem", "{2}", "1/1",
            "If you would draw a card while your library has no cards in it, put five +1/+1 counters on this creature instead.",
            """{ "drawInstead": { "effects": [{ "counters": 5, "what": "self" }], "emptyLibraryOnly": true, "text": "If you would draw a card while your library has no cards in it, put five +1/+1 counters on this creature instead." } }"""));
        var draw = s.InHand(P0, Make("Quiet Draw", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        int before = -1, afterResolving = -1;
        s.Game.EventRaised += e => { if (emptyLibrary && e is Events.TurnBegan { TurnNumber: 1 }) ShrinkLibrary(s, P0, 0); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (before >= 0 || Cast(draw)(legal) is not { } cast) return PassPriority.Instance;
            before = s.Game.State.GetPlayer(P0).Hand.Count;
            return cast;
        };
        // Read as the spell resolves: the cleanup step discards down to seven cards afterwards.
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == draw) afterResolving = s.Game.State.GetPlayer(P0).Hand.Count; };
        await s.RunUntilTurn();

        Assert.False(s.Game.State.GetPlayer(P0).HasLost);
        Assert.Equal(emptyLibrary ? 5 : 0, s.Card(golem).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(emptyLibrary ? before - 1 : before, afterResolving);
    }

    [Fact]
    public async Task ANextDrawThisTurnShieldDealsDamageInsteadOfTheFirstDrawOnlyAndExpiresUnused()
    {
        const string drawScript = """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }""";
        var s = new Scenario();
        s.Lands(P0, 4);
        var shield = s.Add(P0, Make("Shock Shield", "Artifact", "{1}", null,
            "{1}: The next time you would draw a card this turn, this artifact deals 2 damage to target player instead.",
            """{ "abilities": [{ "cost": "{1}", "targets": ["any"], "effects": [{ "nextDrawThisTurnInstead": [{ "damage": 2, "to": "target" }], "text": "The next time you would draw a card this turn, this artifact deals 2 damage to target player instead." }], "text": "{1}: The next time you would draw a card this turn, this artifact deals 2 damage to target player instead." }] }"""));
        var drawA = s.InHand(P0, Make("Quiet Draw", "Sorcery", "{R}", null, "Draw a card.", drawScript));
        var drawB = s.InHand(P0, Make("Quiet Draw", "Sorcery", "{R}", null, "Draw a card.", drawScript));
        var plan = new Queue<Func<IReadOnlyList<PlayerAction>, PlayerAction?>>(new[] { Activate(shield), Cast(drawA), Cast(drawB), Activate(shield) });
        var libraryBefore = new Dictionary<CardId, int>();
        var libraryAfter = new Dictionary<CardId, int>();
        int libraryAtTurnThree = -1;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            // One action per step: the mana empties between steps, and each ability or spell resolves before the next.
            if (view.Step != Step.PrecombatMain || s.Game.State.Stack.Count > 0 || plan.Count == 0 || plan.Peek()(legal) is not { } action) return PassPriority.Instance;
            plan.Dequeue();
            if (action is CastSpell cast) libraryBefore[cast.Card] = s.Game.State.GetPlayer(P0).Library.Count;
            return action;
        };
        s.Game.EventRaised += e =>
        {
            if (e is Events.SpellResolved r && (r.Card == drawA || r.Card == drawB)) libraryAfter[r.Card] = s.Game.State.GetPlayer(P0).Library.Count;
            if (e is Events.TurnBegan { TurnNumber: 3 }) libraryAtTurnThree = s.Game.State.GetPlayer(P0).Library.Count;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(libraryBefore[drawA], libraryAfter[drawA]); // the first draw dealt the damage instead
        Assert.Equal(libraryBefore[drawB] - 1, libraryAfter[drawB]); // the second draw drew normally
        Assert.Equal(libraryAtTurnThree - 1, s.Game.State.GetPlayer(P0).Library.Count); // the turn three draw is normal: the second shield expired
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // one 2-damage shield was used
    }

    [Theory]
    [InlineData("Ash Note", "Ash Note", "Birch Note", false)] // two of the three cards share a name
    [InlineData("Ash Note", "Birch Note", "Coal Note", true)] // three different names
    public async Task ADiscardCostWithDifferentNamesNeedsThreeCardsWithThreeNames(string first, string second, string third, bool activatable)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Name Engine", "Artifact", "{1}", null,
            "{1}, Discard three cards with different names: You gain 1 life.",
            """{ "abilities": [{ "cost": "{1}, discard:3", "discardDifferentNames": true, "effects": [{ "gainLife": 1 }], "text": "{1}, Discard three cards with different names: You gain 1 life." }] }"""));
        var hand = new[] { first, second, third }.Select(name => s.InHand(P0, Make(name, "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""))).ToList();
        // The opening hand is cleared of the other cards, so the three cards are the only ones that can be discarded.
        s.Game.EventRaised += e =>
        {
            if (e is not Events.TurnBegan { TurnNumber: 1 }) return;
            var player = s.Game.State.GetPlayer(P0);
            foreach (var id in player.Hand.Where(id => !hand.Contains(id)).ToList())
            {
                player.Hand.Remove(id);
                s.Card(id).Zone = Zone.Graveyard;
                player.Graveyard.Add(id);
            }
        };
        bool? legal = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legalActions) =>
        {
            legal ??= Activate(engine)(legalActions) is not null;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(activatable, legal);
    }

    [Theory]
    [InlineData("{1}{U}", true)]  // the top card has mana value 2, the same as the spell: countered
    [InlineData("{2}{U}", false)] // mana value 3: the spell resolves
    public async Task AnOpponentsSpellIsCounteredWhenTheRevealedTopCardHasTheSameManaValue(string topCost, bool countered)
    {
        var s = new Scenario();
        s.Add(P0, Make("Mirror Watch", "Enchantment", "{1}", null,
            "Whenever an opponent casts a spell, you may reveal the top card of your library. If it has the same mana value as that spell, counter that spell.",
            """{ "abilities": [{ "trigger": "opponentCastsSpell", "effects": [{ "revealTop": { "sameManaValueAsTriggered": true }, "optional": true, "effects": [{ "counter": "triggered" }] }], "text": "Whenever an opponent casts a spell, you may reveal the top card of your library. If it has the same mana value as that spell, counter that spell." }] }"""));
        var top = s.Game.SetupInLibrary(P0, Vanilla("Top Bird", topCost, "Bird", 1, 1));
        s.Lands(P1, 2);
        var spell = s.InHand(P1, Make("Quick Sip", "Instant", "{1}{R}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." } }"""));
        bool restacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, top); }
            return PassPriority.Instance;
        };
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(spell))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(countered ? 20 : 22, s.Game.State.GetPlayer(P1).Life); // the gain happens only if the spell resolved
    }

    [Theory]
    [InlineData(true)]  // the opponent pays 5 life: the counterspell is countered and its target resolves
    [InlineData(false)] // nobody pays: the counterspell counters its target
    public async Task AnyPlayerMayPayLifeToCounterACounterspellWhenItIsCast(bool paid)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var counter = s.InHand(P0, Make("Dash Hold", "Instant", "{R}", null,
            "When you cast this spell, any player may pay 5 life. If a player does, counter Dash Hold. Counter target spell.",
            """{ "abilities": [{ "trigger": "castThis", "effects": [{ "anyPlayerMayPay": { "life": 5 }, "effects": [{ "counter": "triggered" }] }], "text": "When you cast this spell, any player may pay 5 life. If a player does, counter Dash Hold." }], "spell": { "targets": [{ "kind": "spell", "text": "target spell" }], "effects": [{ "counter": "target" }], "text": "Counter target spell." } }"""));
        s.Lands(P1, 1);
        var bear = s.InHand(P1, Creature("Ambush Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.YesNo = (_, _) => false; // the controller of the counterspell does not pay
        s.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bear) };
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == bear)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.YesNo = (_, _) => paid;
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(bear))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(counter).Zone);
        Assert.Equal(paid ? Zone.Battlefield : Zone.Graveyard, s.Card(bear).Zone); // the counterspell's target resolves only if the counterspell is countered
        Assert.Equal(paid ? 15 : 20, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AnAttackTaxOfTheBasicLandTypesChargesEachAttackerAtItsController()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Mountain);
        s.Add(P0, GenericCards.Forest);
        s.Add(P0, Make("Tax Post", "Enchantment", "{1}", null,
            "Creatures can't attack you unless their controller pays {1} for each basic land type among lands you control, for each of those creatures.",
            """{ "attackTax": { "quantity": "domain" }, "attackTaxPlayerOnly": true }"""));
        var lands = Enumerable.Range(0, 4).Select(_ => s.Add(P1, GenericCards.Mountain)).ToList();
        s.Add(P1, Creature("Raid One", 1, 1));
        s.Add(P1, Creature("Raid Two", 1, 1));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (_, _) => PassPriority.Instance;
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn(3);

        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // both creatures attacked: {2} each, paid with the four lands
        Assert.All(lands, land => Assert.True(s.Card(land).Tapped));
    }

    [Theory]
    [InlineData(3, Zone.Battlefield)] // three earlier cycles of the name, this cycle is the fourth
    [InlineData(0, Zone.Library)]     // the first cycle of the name: shuffled into the library
    public async Task ACyclingCardCountsItsEarlierCyclesOfTheSameNameWhenItIsCycled(int earlier, Zone expected)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var seeker = s.InHand(P0, Make("Cycle Seeker", "Creature — Wizard", "{2}", "2/2",
            "Cycling {1}\nWhen you cycle this card, if you've cycled a card named Cycle Seeker four or more times this game, put it onto the battlefield. Otherwise, shuffle it into its owner's library.",
            """{ "abilities": [{ "trigger": "cycled", "effects": [{ "if": { "atLeast": "timesYouCycledThisName", "value": 4 }, "then": [{ "reanimate": "self" }], "else": [{ "shuffleIntoLibrary": "self" }] }], "text": "When you cycle this card, if you've cycled a card named Cycle Seeker four or more times this game, put it onto the battlefield. Otherwise, shuffle it into its owner's library." }] }""",
            "Cycling"));
        for (int i = 0; i < earlier; i++) s.Game.State.GetPlayer(P0).CycledNamesThisGame.Add("Cycle Seeker");
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(seeker));
        await s.RunUntilTurn();

        Assert.Equal(expected, s.Card(seeker).Zone);
    }

    [Fact]
    public async Task AHandDiscardAbilityThatIsNotCyclingIsNotCountedAndDoesNotFireTheCycledTrigger()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var note = s.InHand(P0, Make("Hollow Note", "Creature — Spirit", "{2}", "1/1",
            "{1}, Discard this card: You gain 2 life.\nWhen you cycle this card, you gain 5 life.",
            """{ "abilities": [{ "cost": "{1}, discardthis", "effects": [{ "gainLife": 2 }], "text": "{1}, Discard this card: You gain 2 life." }, { "trigger": "cycled", "effects": [{ "gainLife": 5 }], "text": "When you cycle this card, you gain 5 life." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(note));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(note).Zone);
        Assert.Empty(s.Game.State.GetPlayer(P0).CycledNamesThisGame);
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // the two life of the ability only: no cycled trigger
    }

    [Theory]
    [InlineData(false, false, 20, 0, 1)] // neither kicker: the base cost only
    [InlineData(true, false, 23, 0, 2)]  // the first kicker {W}: the base cost and {W}, and the life gain
    [InlineData(false, true, 20, 1, 4)]  // the second kicker {2}{B}: the base cost and {2}{B}, and the card drawn
    [InlineData(true, true, 23, 1, 5)]   // both: every paid kicker adds its mana and its effect
    public async Task AKickerWithASecondCostIsOfferedEachKickerAndEachPaidKickerGivesItsEffect(bool first, bool second, int life, int draws, int tapped)
    {
        var s = new Scenario();
        var lands = new[] { GenericCards.Plains, GenericCards.Swamp, GenericCards.Mountain, GenericCards.Mountain, GenericCards.Mountain }.Select(land => s.Add(P0, land)).ToList();
        var creature = s.InHand(P0, Make("Dual Warden", "Creature — Spirit", "{1}", "2/2",
            "Kicker {W} and/or {2}{B}\nWhen this creature enters, if it was kicked with its first kicker cost, you gain 3 life.\nWhen this creature enters, if it was kicked with its second kicker cost, draw a card.",
            """{ "abilities": [{ "trigger": "enters", "if": { "kickedWith": 1 }, "effects": [{ "gainLife": 3 }], "text": "When this creature enters, if it was kicked with its first kicker cost, you gain 3 life." }, { "trigger": "enters", "if": { "kickedWith": 2 }, "effects": [{ "draw": 1 }], "text": "When this creature enters, if it was kicked with its second kicker cost, draw a card." }] }""",
            "Kicker"));
        int library = -1;
        s.Attacker.YesNo = (_, request) => request.Prompt.Contains("{W}") ? first : request.Prompt.Contains("{2}{B}") && second;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (library >= 0 || Cast(creature)(legal) is not { } cast) return PassPriority.Instance;
            library = s.Game.State.GetPlayer(P0).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(library - draws, s.Game.State.GetPlayer(P0).Library.Count);
        Assert.Equal(tapped, lands.Count(land => s.Card(land).Tapped)); // the mana spent: the base cost and each paid kicker
    }

    [Fact]
    public async Task AWithLevelUpFilterPutsLevelCountersOnlyOnYourCreaturesWithLevelUp()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var riser = s.Add(P0, Make("Rising Bear", "Creature — Bear", "{1}", "2/2", "Level up {1}",
            """{ "abilities": [{ "cost": "{1}", "effects": [], "text": "Level up {1}" }] }"""));
        var plain = s.Add(P0, Creature("Plain Bear", 2, 2));
        var rival = s.Add(P1, Make("Rival Riser", "Creature — Bear", "{1}", "2/2", "Level up {1}",
            """{ "abilities": [{ "cost": "{1}", "effects": [], "text": "Level up {1}" }] }"""));
        var banner = s.InHand(P0, Make("Level Banner", "Artifact", "{2}", null,
            "When this artifact enters, put two level counters on each creature you control with level up.",
            """{ "abilities": [{ "trigger": "enters", "effects": [{ "counters": 2, "kind": "level", "what": { "each": { "types": ["creature"], "controller": "you", "withLevelUp": true } } }], "text": "When this artifact enters, put two level counters on each creature you control with level up." }] }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(banner));
        await s.RunUntilTurn();

        Assert.Equal(2, s.Card(riser).CounterCount(CounterKind.Level));
        Assert.Equal(0, s.Card(plain).CounterCount(CounterKind.Level)); // no level up ability
        Assert.Equal(0, s.Card(rival).CounterCount(CounterKind.Level)); // an opponent's creature
    }

    [Fact]
    public async Task AProtectionFromSubtypesOnYourCatsStopsTheOpponentsRatsFromTargetingThem()
    {
        var s = new Scenario();
        s.Add(P0, Make("Cat Ward", "Enchantment", "{1}", null, "Creatures you control that are Cats have protection from Rats.",
            """{ "abilities": [{ "static": { "affects": "creatures:you", "subtype": "Cat", "protectionFromSubtypes": ["Rat"] }, "text": "Creatures you control that are Cats have protection from Rats." }] }"""));
        var tabby = s.Add(P0, Vanilla("Tabby", "{1}", "Cat", 2, 2));
        var bear = s.Add(P0, Vanilla("Plain Bear", "{1}", "Bear", 2, 2));
        var rat = s.Add(P1, Make("Sewer Rat", "Creature — Rat", "{1}", "1/1", "{1}: Sewer Rat deals 2 damage to target creature.",
            """{ "abilities": [{ "cost": "{1}", "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }], "text": "{1}: Sewer Rat deals 2 damage to target creature." }] }"""));
        s.Lands(P1, 1);
        bool tabbyOffered = false, bearOffered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Targets = (_, request) =>
        {
            tabbyOffered = request.Legal[0].Any(t => t.Card == tabby);
            bearOffered = request.Legal[0].Any(t => t.Card == bear);
            return new[] { Target.Of(bear) };
        };
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Activate(rat))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.False(tabbyOffered); // the Cat has protection from Rats: the Rat's ability can't target it
        Assert.True(bearOffered);   // your Bear is not a Cat: no such protection
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // the ability's 2 damage was dealt to the Bear
    }

    [Fact]
    public async Task AnAdditionalVoteOfTheVotersPermanentIsCastAndCountsWithItsOwnVote()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Double Voice", "Creature — Advisor", "{1}", "1/1", "While voting, you get an additional vote.",
            """{ "additionalVotes": 1 }"""));
        var ballot = s.InHand(P0, Make("Ballot Box", "Sorcery", "{1}", null,
            "Council's dilemma — Starting with you, each player votes for red or blue. You gain 1 life for each vote for red.",
            """{ "spell": { "effects": [ { "vote": ["red", "blue"] }, { "repeat": { "votes": 0 }, "effects": [ { "gainLife": 1 } ] } ], "text": "Council's dilemma — Starting with you, each player votes for red or blue. You gain 1 life for each vote for red." } }"""));
        int asked = 0;
        s.Attacker.Option = (_, request) =>
        {
            if (request.Prompt.Contains("vote")) asked++;
            return 0; // red
        };
        s.Defender.Option = (_, request) => request.Prompt.Contains("vote") ? 1 : 0; // blue
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(ballot));
        await s.RunUntilTurn();

        Assert.Equal(2, asked); // the controller of Double Voice votes twice
        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // two votes for red: two life, not one
    }

    [Theory]
    [InlineData(1)] // one land card in hand: X can be no more than one
    [InlineData(2)] // two land cards in hand: X of two discards both and destroys two lands
    public async Task ADiscardXAdditionalCostDiscardsXLandCardsAndDestroysXTargetLands(int landsInHand)
    {
        var s = new Scenario();
        var blast = s.InHand(P0, Make("Quarry Blast", "Sorcery", "{X}{R}", null,
            "As an additional cost to cast this spell, discard X land cards. Destroy X target lands.",
            """{ "additionalCost": { "discard": "X", "discardFilter": { "types": ["land"] } }, "spell": { "targets": [{ "kind": "land", "countOf": "X" }], "effects": [{ "destroy": "eachTarget" }] } }"""));
        var forests = Enumerable.Range(0, landsInHand).Select(_ => s.InHand(P0, GenericCards.Forest)).ToList();
        var mountains = Enumerable.Range(0, 3).Select(_ => s.Add(P0, GenericCards.Mountain)).ToList();
        var plains = Enumerable.Range(0, 2).Select(_ => s.Add(P1, GenericCards.Plains)).ToList();
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) ShrinkHand(s, P0, 1 + landsInHand); };
        int offeredMax = -1;
        s.Attacker.Number = (_, request) => { offeredMax = request.Max; return request.Max; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(blast));
        await s.RunUntilTurn();

        Assert.Equal(landsInHand, offeredMax); // X is offered up to the land cards in hand
        Assert.All(forests, land => Assert.Equal(Zone.Graveyard, s.Card(land).Zone)); // discarded to pay X
        Assert.Equal(landsInHand, mountains.Concat(plains).Count(land => s.Card(land).Zone == Zone.Graveyard)); // destroyed targets
        Assert.Equal(Zone.Graveyard, s.Card(blast).Zone);
    }

    /// <summary>{1} 2/2 that lets its controller choose a player as it enters: protection from the chosen player.</summary>
    private static CardDefinition ChosenPlayerWarden() => Make("Warden Sentinel", "Creature — Sentinel", "{1}", "2/2",
        "As this creature enters, choose a player.\nThis creature has protection from the chosen player.",
        """{ "chooseOnEnter": "player", "abilities": [{ "static": { "affects": "self", "protectionFromChosenPlayer": true }, "text": "Protection from the chosen player." }] }""");

    [Theory]
    [InlineData(true, Zone.Battlefield)]  // the opponent is chosen: its spell has no legal target and the Warden survives
    [InlineData(false, Zone.Graveyard)]   // you are chosen: the spell can target the Warden and its 2 damage kills it
    public async Task AChosenOpponentCannotTargetAWardenWithProtectionFromThePlayer(bool chosenOpponent, Zone expected)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var warden = s.InHand(P0, ChosenPlayerWarden());
        s.Lands(P1, 1);
        var pinprick = s.InHand(P1, Make("Pinprick", "Sorcery", "{R}", null, "Pinprick deals 2 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 2, "to": "target" }] } }"""));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf(chosenOpponent ? "Defender" : "Attacker");
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(warden));
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(pinprick))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(expected, s.Card(warden).Zone);
    }

    [Theory]
    [InlineData(true, Zone.Battlefield)]  // the opponent is chosen: the Bear's damage to the Warden is prevented, and the Warden survives the block
    [InlineData(false, Zone.Graveyard)]   // you are chosen: the Bear's 2 damage kills the Warden
    public async Task AChosenOpponentsCreatureDealsNoCombatDamageToAWardenWithProtectionFromThePlayer(bool chosenOpponent, Zone expected)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var warden = s.InHand(P0, ChosenPlayerWarden());
        var bear = s.Add(P1, Vanilla("Brown Bear", "{1}", "Bear", 2, 2));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf(chosenOpponent ? "Defender" : "Attacker");
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(warden));
        s.Attacker.Block = (_, blockers, attackers) => blockers.Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        s.Defender.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // the Warden's 2 damage kills the Bear in both cases
        Assert.Equal(expected, s.Card(warden).Zone);
    }

    [Fact]
    public async Task AComputerPlayerChoosesAnOpponentForItsOwnChosenPlayerCreature()
    {
        var s = new Scenario();
        var bot = new Arcanum.Bots.BotController(P1);
        s.Defender.Option = (view, request) => bot.ChooseOptionAsync(view, request).Result;
        s.Lands(P1, 1);
        var warden = s.InHand(P1, ChosenPlayerWarden());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(warden))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(P0, s.Card(warden).ChosenPlayer); // the opponent's name, not its own
        Assert.Equal(Zone.Battlefield, s.Card(warden).Zone);
    }

    [Fact]
    public async Task ABearThatLosesItsCreatureTypesHasNoneUntilEndOfTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P1, Vanilla("Brown Bear", "{1}", "Bear", 2, 2));
        var shift = s.InHand(P0, Make("Mane Shift", "Sorcery", "{1}", null, "Target creature loses all creature types until end of turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "become": "target", "loseCreatureTypes": true }] } }"""));
        bool? duringTurn = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (duringTurn is null && s.Card(shift).Zone == Zone.Graveyard) duringTurn = s.Card(bear).HasSubtype("Bear");
            return Steps(Cast(shift))(view, legal);
        };
        await s.RunUntilTurn(3);

        Assert.Equal(false, duringTurn); // the creature types are lost after the spell resolves
        Assert.True(s.Card(bear).HasSubtype("Bear")); // back once the turn has ended
    }

    [Fact]
    public async Task AChangelingThatLosesItsCreatureTypesHasNoCreatureType()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var kin = s.Add(P1, Make("Mirror Kin", "Creature — Shapeshifter", "{1}", "2/2", "Changeling", null, "Changeling"));
        var shift = s.InHand(P0, Make("Mane Shift", "Sorcery", "{1}", null, "Target creature loses all creature types until end of turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "become": "target", "loseCreatureTypes": true }] } }"""));
        bool? hasElf = null, hasEvery = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (hasElf is null && s.Card(shift).Zone == Zone.Graveyard)
            {
                hasElf = s.Card(kin).HasSubtype("Elf");
                hasEvery = s.Card(kin).HasEveryCreatureType;
            }
            return Steps(Cast(shift))(view, legal);
        };
        await s.RunUntilTurn(3);

        Assert.Equal(false, hasElf); // the changeling has no creature type while the effect lasts
        Assert.Equal(false, hasEvery);
        Assert.True(s.Card(kin).HasSubtype("Elf")); // changeling again once the turn has ended
    }

    [Fact]
    public async Task ACreatureThatGainsEveryCreatureTypeHasEachCreatureTypeUntilEndOfTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P1, Vanilla("Brown Bear", "{1}", "Bear", 2, 2));
        var mimic = s.InHand(P0, Make("Mimic Dust", "Sorcery", "{1}", null, "Target creature becomes every creature type until end of turn.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "become": "target", "everyCreatureType": true }] } }"""));
        bool? hasElf = null, hasEvery = null;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (hasElf is null && s.Card(mimic).Zone == Zone.Graveyard)
            {
                hasElf = s.Card(bear).HasSubtype("Elf");
                hasEvery = s.Card(bear).HasEveryCreatureType;
            }
            return Steps(Cast(mimic))(view, legal);
        };
        await s.RunUntilTurn(3);

        Assert.Equal(true, hasElf);
        Assert.Equal(true, hasEvery);
        Assert.False(s.Card(bear).HasSubtype("Elf")); // back to its own types once the turn has ended
    }

    [Fact]
    public async Task AFirstSpellEachTurnHasCascadeOnlyOnTheFirstSpellYouCastThatTurn()
    {
        var s = new Scenario();
        s.Add(P0, Make("Cascade Loom", "Enchantment", "{1}", null, "The first spell you cast each turn has cascade.",
            """{ "firstSpellEachTurnHasCascade": true }"""));
        s.Lands(P0, 4);
        var cub = s.Game.SetupInLibrary(P0, Vanilla("Cascaded Cub", "{2}", "Cub", 2, 2));
        var second = s.Game.SetupInLibrary(P0, Vanilla("Second Cub", "{2}", "Cub", 2, 2));
        var burst = s.InHand(P0, Make("Wild Burst", "Sorcery", "{3}{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        var spare = s.InHand(P0, Make("Spare Note", "Sorcery", "{0}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        bool restacked = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, cub, second); }
            return s.Card(burst).Zone == Zone.Graveyard ? Cast(spare)(legal) ?? PassPriority.Instance : Cast(burst)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(cub).Zone); // the first spell of the turn cascades into the cub
        Assert.Equal(Zone.Graveyard, s.Card(spare).Zone); // the second spell is cast
        Assert.Equal(Zone.Library, s.Card(second).Zone); // and does not cascade
    }

    [Fact]
    public async Task AnXIsTheManaValueOfTheArtifactExiledWithTheRelicAndIsNotChosen()
    {
        var s = new Scenario();
        var lands = Enumerable.Range(0, 5).Select(_ => s.Add(P0, GenericCards.Mountain)).ToList();
        var relic = s.InHand(P0, Make("Vault Relic", "Artifact", "{2}", null,
            "When this artifact enters, you may exile an artifact card from your hand.\n{X}, {T}: Create a token that's a copy of the exiled card. X is its mana value.",
            """{ "abilities": [{ "trigger": "enters", "effects": [{ "exileFromHand": 1, "upTo": true, "linked": true, "filter": { "types": ["artifact"] } }], "text": "When this artifact enters, you may exile an artifact card from your hand." }, { "cost": "{X}, {T}", "xIs": "manaValueExiledWithSource", "effects": [{ "copy": "exiledWithThis" }], "text": "{X}, {T}: Create a token that's a copy of the exiled card. X is its mana value." }] }"""));
        var gear = s.InHand(P0, Make("Dull Gear", "Artifact", "{3}", null, "", null));
        bool numberAsked = false;
        s.Attacker.Number = (_, _) => { numberAsked = true; return 0; };
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Card(gear).Zone == Zone.Exile
            ? Activate(relic)(legal) ?? PassPriority.Instance
            : Cast(relic)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(gear).Zone);
        Assert.False(numberAsked); // X is set to the mana value of the exiled card: no choice
        Assert.Equal(5, lands.Count(land => s.Card(land).Tapped)); // the relic's 2 and the 3 for X
        Assert.Single(s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Name == "Dull Gear"));
    }

    [Fact]
    public async Task AnXIsTheManaValueOfTheExiledArtifactCannotBeActivatedWithLessMana()
    {
        var s = new Scenario();
        var lands = Enumerable.Range(0, 4).Select(_ => s.Add(P0, GenericCards.Mountain)).ToList();
        var relic = s.InHand(P0, Make("Vault Relic", "Artifact", "{2}", null,
            "When this artifact enters, you may exile an artifact card from your hand.\n{X}, {T}: Create a token that's a copy of the exiled card. X is its mana value.",
            """{ "abilities": [{ "trigger": "enters", "effects": [{ "exileFromHand": 1, "upTo": true, "linked": true, "filter": { "types": ["artifact"] } }], "text": "When this artifact enters, you may exile an artifact card from your hand." }, { "cost": "{X}, {T}", "xIs": "manaValueExiledWithSource", "effects": [{ "copy": "exiledWithThis" }], "text": "{X}, {T}: Create a token that's a copy of the exiled card. X is its mana value." }] }"""));
        var gear = s.InHand(P0, Make("Dull Gear", "Artifact", "{3}", null, "", null));
        bool? offered = null;
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (offered is null && s.Card(gear).Zone == Zone.Exile) offered = Activate(relic)(legal) is not null;
            return Cast(relic)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(gear).Zone);
        Assert.Equal(false, offered); // 2 mana left for an X of 3
        Assert.Equal(2, lands.Count(land => !s.Card(land).Tapped));
    }

    [Fact]
    public async Task AForItsControllerTokenCopyIsCreatedUnderEachTokensOwnControllerAndNontokensAreNotCopied()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Soldier", 1, 1) with { IsToken = true });
        s.Add(P1, Creature("Thrall", 2, 2) with { IsToken = true });
        s.Add(P0, Creature("Plain Bear", 2, 2));
        var mirror = s.InHand(P0, Make("Mirror Tide", "Sorcery", "{R}", null, "Each creature token gets a copy of it under its controller's control.",
            """{ "spell": { "effects": [{ "copy": { "each": { "types": ["creature"], "token": true, "controller": "any" } }, "each": true, "forItsController": true }], "text": "Each creature token gets a copy of it under its controller's control." } }"""));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(mirror));
        await s.RunUntilTurn();

        var tokens = s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken).ToList();
        Assert.Equal(2, tokens.Count(c => c.Name == "Soldier" && c.Controller == P0)); // yours, under you
        Assert.Equal(2, tokens.Count(c => c.Name == "Thrall" && c.Controller == P1)); // the opponent's, under the opponent
        Assert.Equal(0, tokens.Count(c => c.Name == "Thrall" && c.Controller == P0));
        Assert.Equal(1, s.Game.State.Battlefield.Select(s.Card).Count(c => c.Name == "Plain Bear")); // a nontoken creature is not copied
    }

    [Theory]
    [InlineData(true)]  // the opponent holds one card, of mana value 4: 4 damage, and the card stays in hand
    [InlineData(false)] // the opponent's hand is empty: nothing is revealed and no damage is dealt
    public async Task ARandomCardRevealedFromTheOpponentsHandDealsItsManaValueAsDamage(bool holdsCard)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var probe = s.InHand(P0, Make("Probe Burst", "Sorcery", "{R}", null,
            "Target opponent reveals a card at random from their hand. Probe Burst deals damage to that player equal to that card's mana value.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "revealRandomFromHand": "target" }, { "damage": "foundManaValue", "to": "target" }], "text": "Target opponent reveals a card at random from their hand. Probe Burst deals damage to that player equal to that card's mana value." } }"""));
        var ox = s.InHand(P1, Vanilla("Four Ox", "{3}{G}", "Ox", 3, 3));
        // The opening hand is cleared of the other cards, so the one card is the only one the opponent can reveal.
        s.Game.EventRaised += e =>
        {
            if (e is not Events.TurnBegan { TurnNumber: 1 }) return;
            var player = s.Game.State.GetPlayer(P1);
            foreach (var id in player.Hand.Where(id => id != ox || !holdsCard).ToList())
            {
                player.Hand.Remove(id);
                s.Card(id).Zone = Zone.Graveyard;
                player.Graveyard.Add(id);
            }
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(probe));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(probe).Zone);
        Assert.Equal(holdsCard ? 16 : 20, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(holdsCard ? Zone.Hand : Zone.Graveyard, s.Card(ox).Zone); // revealed, not discarded
    }

    [Fact]
    public async Task ATriggeredPlayerChoosesTheTargetAndTheYesNoForTheirCreatureEntering()
    {
        var s = new Scenario();
        s.Add(P0, Make("Ember Ward", "Enchantment", "{1}", null,
            "Whenever a creature enters, that creature's controller may have it deal damage equal to its power to any target. That player chooses the target.",
            """{ "abilities": [{ "trigger": "creatureEnters", "filter": { "types": ["creature"], "controller": "any" }, "targetsChosenByTriggeredPlayer": true, "targets": [{ "kind": "any" }], "effects": [{ "may": "Deal damage equal to its power?", "who": "triggeredController", "effects": [{ "damage": "triggeredPower", "to": "target", "from": "triggered" }] }], "text": "Whenever a creature enters, that creature's controller may have it deal damage equal to its power to any target. That player chooses the target." }] }"""));
        s.Lands(P1, 2);
        var ox = s.InHand(P1, Vanilla("Charging Ox", "{2}", "Ox", 3, 3));
        bool attackerTargeted = false, attackerAsked = false, defenderTargeted = false;
        s.Attacker.Targets = (_, request) => { attackerTargeted = true; return new[] { Target.Of(P0) }; };
        s.Attacker.YesNo = (_, _) => { attackerAsked = true; return false; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Targets = (_, _) => { defenderTargeted = true; return new[] { Target.Of(P0) }; };
        s.Defender.YesNo = (_, _) => true;
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(ox))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.True(defenderTargeted); // the opponent chose the target
        Assert.False(attackerTargeted); // and not the controller of the enchantment
        Assert.False(attackerAsked); // the opponent also chose the yes or no
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life); // the Ox's 3 power dealt to the chosen player
    }

    [Fact]
    public async Task ACounteredSpellLetsYouCastAFreeSpellThatSharesItsTypeFromYourHand()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var counter = s.InHand(P0, Make("Quiet Snap", "Instant", "{1}", null,
            "Counter target spell. You may cast a spell that shares a card type with it from your hand without paying its mana cost.",
            """{ "spell": { "targets": [{ "kind": "spell", "text": "target spell" }], "effects": [{ "counter": "target" }, { "castFromHandFree": {}, "sharingTypeWithTarget": true }], "text": "Counter target spell. You may cast a spell that shares a card type with it from your hand without paying its mana cost." } }"""));
        var hound = s.InHand(P0, Creature("Free Hound", 2, 2));
        var note = s.InHand(P0, Make("Lone Ink", "Sorcery", "{1}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Lands(P1, 1);
        var bear = s.InHand(P1, Creature("Ambush Bear", 2, 2));
        var offered = new List<CardId>();
        s.Attacker.Choose = (_, request) => { offered.AddRange(request.Options.Select(c => c.Id)); return request.Options.Take(1).Select(c => c.Id).ToList(); };
        s.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == bear)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(bear))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // countered
        Assert.Equal(Zone.Battlefield, s.Card(hound).Zone); // the creature card was cast for free
        Assert.Contains(hound, offered);
        Assert.DoesNotContain(note, offered); // a sorcery shares no card type with a creature spell
        Assert.Equal(Zone.Hand, s.Card(note).Zone);
    }

    [Fact]
    public async Task AnAmplifyCreatureRevealsCardsSharingACreatureTypeForCountersAndOnlySharingCardsAreOffered()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var herald = s.InHand(P0, Make("Dragon Herald", "Creature — Dragon", "{2}{R}", "2/2", "Amplify 3.",
            """{ "amplify": 3, "text": "Amplify 3." }"""));
        var drakes = new[] { s.InHand(P0, Vanilla("Drake Cub", "{1}", "Dragon", 1, 1)), s.InHand(P0, Vanilla("Drake Whelp", "{2}", "Dragon", 2, 2)) };
        var ox = s.InHand(P0, Vanilla("Plain Ox", "{1}", "Ox", 3, 3));
        var offered = new List<CardId>();
        s.Attacker.Choose = (_, request) => { offered.AddRange(request.Options.Select(c => c.Id)); return request.Options.Select(c => c.Id).ToList(); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(herald));
        await s.RunUntilTurn();

        Assert.Equal(2, offered.Count); // the Ox shares no creature type with the Dragon
        Assert.All(drakes, drake => Assert.Contains(drake, offered));
        Assert.DoesNotContain(ox, offered);
        Assert.Equal(6, s.Card(herald).CounterCount(CounterKind.PlusOnePlusOne)); // two Dragons revealed, 2 x 3
    }

    [Fact]
    public async Task AnAmplifyCreatureGetsNoCountersWhenNoSharingCardIsRevealed()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var herald = s.InHand(P0, Make("Dragon Herald", "Creature — Dragon", "{2}{R}", "2/2", "Amplify 3.",
            """{ "amplify": 3, "text": "Amplify 3." }"""));
        s.InHand(P0, Vanilla("Drake Cub", "{1}", "Dragon", 1, 1));
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(herald));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(herald).Zone);
        Assert.Equal(0, s.Card(herald).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ATargetOpponentMayDiscardTwoCardsToGetACopyOfThisSpell()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var offer = s.InHand(P0, Make("Mirror Offer", "Sorcery", "{R}", null,
            "Target opponent may discard two cards. If the player does, that player copies this spell.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "may": "Discard two cards to copy this spell?", "who": "target", "effects": [{ "discard": 2, "who": "target" }, { "copySpell": "self", "by": "target" }] }], "text": "Target opponent may discard two cards. If the player does, that player copies this spell." } }"""));
        int handBefore = -1, asked = 0;
        PlayerId? copyController = null;
        s.Game.EventRaised += e =>
        {
            if (e is Events.TurnBegan { TurnNumber: 1 }) handBefore = s.Game.State.GetPlayer(P1).Hand.Count;
            if (e is Events.SpellCopied copied) copyController = copied.Controller;
        };
        s.Defender.YesNo = (_, _) =>
        {
            asked++;
            return asked == 1; // yes to discarding; no to new targets for the copy
        };
        s.Attacker.Act = Steps(Cast(offer));
        await s.RunUntilTurn();

        Assert.Equal(handBefore - 2, s.Game.State.GetPlayer(P1).Hand.Count); // discarded two
        Assert.Equal(2, asked); // the discard offer, then new targets for the copy (asked of the copy's controller)
        Assert.Equal(P1, copyController); // and the copy is that player's
    }

    [Fact]
    public async Task OnlyTheNewestTokenCopyOfAnOpponentsNontokenCreatureRemainsAndItIsAnArtifact()
    {
        var s = new Scenario();
        s.Add(P0, Make("Echo Lens", "Enchantment", "{2}", null,
            "Whenever a nontoken creature an opponent controls enters, create a token copy of it that is an artifact in addition. Exile the other tokens created this way.",
            """{ "abilities": [{ "trigger": "creatureEnters", "filter": { "types": ["creature"], "controller": "opponent", "token": false }, "effects": [{ "copy": "triggered", "addTypes": ["artifact"] }, { "exile": { "each": { "token": true, "createdWithThis": true, "controller": "any" } }, "exceptCreated": true }], "text": "Whenever a nontoken creature an opponent controls enters, create a token copy of it that is an artifact in addition. Exile the other tokens created this way." }] }"""));
        s.Lands(P1, 2);
        var first = s.InHand(P1, Vanilla("Brass Ox", "{1}", "Ox", 2, 2));
        var second = s.InHand(P1, Vanilla("Clay Mule", "{1}", "Mule", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 && s.Game.State.Stack.Count == 0
            ? Steps(Cast(first), Cast(second))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        var copies = s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Controller == P0).ToList();
        Assert.Single(copies);
        Assert.Equal("Clay Mule", copies[0].Name); // the newest
        Assert.True(copies[0].IsArtifact);
        Assert.Empty(s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Name == "Brass Ox")); // the older copy was exiled
    }

    [Fact]
    public async Task ACounterOnASorceryExilesItsControllersNamesakesFromHandAndLibrary()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var counter = s.InHand(P0, Make("Quiet Snap", "Instant", "{1}", null,
            "Counter target sorcery spell. Exile each card with that name from its controller's hand and library.",
            """{ "spell": { "targets": [{ "kind": "spell", "filter": { "types": ["sorcery"] }, "text": "target sorcery spell" }], "effects": [{ "counter": "target" }, { "namesakesOfTargetSpell": true }], "text": "Counter target sorcery spell. Exile each card with that name from its controller's hand and library." } }"""));
        var lore = Make("Quiet Lore", "Sorcery", "{1}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");
        s.Lands(P1, 1);
        var cast = s.InHand(P1, lore);
        var inHand = s.InHand(P1, lore);
        var inLibrary = s.Game.SetupInLibrary(P1, lore);
        s.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList(); // the countering player picks all
        s.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == cast) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == cast)
            ? Cast(counter)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(cast))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Exile, s.Card(inHand).Zone); // the namesake in hand
        Assert.Equal(Zone.Exile, s.Card(inLibrary).Zone); // the namesake in the library
        Assert.Equal(Zone.Exile, s.Card(cast).Zone); // countered into its owner's graveyard, which is searched too: the countered card is exiled
    }

    [Fact]
    public async Task ASpellThatBecomesColorlessOnTheStackHasNoColorsWhileThere()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.InHand(P0, Make("Ember Bear", "Creature — Bear", "{R}", "2/2", "", null));
        s.Lands(P1, 1);
        var eraser = s.InHand(P1, Make("Hue Eraser", "Instant", "{1}", null, "Target creature spell becomes colorless.",
            """{ "spell": { "targets": [{ "kind": "spell", "filter": { "types": ["creature"] }, "text": "target creature spell" }], "effects": [{ "become": "target", "setColors": [] }], "text": "Target creature spell becomes colorless." } }"""));
        var colorsBefore = new List<string>();
        IReadOnlyList<string>? colorsAfter = null;
        s.Attacker.Act = Steps(Cast(bear));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (_, legal) =>
        {
            if (!s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == bear)) return PassPriority.Instance;
            if (Cast(eraser)(legal) is { } act) { colorsBefore.AddRange(s.Card(bear).Colors); return act; }
            if (s.Card(eraser).Zone == Zone.Graveyard) colorsAfter ??= s.Card(bear).Colors; // the eraser has resolved; the creature spell is still on the stack
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.NotEmpty(colorsBefore); // red before the eraser resolves
        Assert.NotNull(colorsAfter);
        Assert.Empty(colorsAfter!);
    }

    [Fact]
    public async Task ABecomeColorlessSorceryMakesATargetCreatureColorlessUntilEndOfTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Make("Ember Bear", "Creature — Bear", "{R}", "2/2", "", null));
        var fade = s.InHand(P0, Make("Fade Hue", "Sorcery", "{R}", null, "Target creature becomes colorless until end of turn.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["creature"] }, "text": "target creature" }], "effects": [{ "become": "target", "setColors": [] }], "text": "Target creature becomes colorless until end of turn." } }"""));
        IReadOnlyList<string>? colorsDuringTurn = null;
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(fade).Zone == Zone.Graveyard) colorsDuringTurn ??= s.Card(bear).Colors;
            return Cast(fade)(legal) ?? PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(2);

        Assert.NotNull(colorsDuringTurn);
        Assert.Empty(colorsDuringTurn!); // colorless for the rest of the turn
        Assert.NotEmpty(s.Card(bear).Colors); // and red again once the turn ends
    }

    [Fact]
    public async Task AnXSpellTargetingAnArtifactOfManaValueXIsOfferedAndDestroysIt()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var shatter = s.InHand(P0, Make("Shatter Gauge", "Sorcery", "{X}{R}", null, "Destroy target artifact with mana value X.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["artifact"], "manaValueIsX": true }, "text": "target artifact with mana value X" }], "effects": [{ "destroy": "target" }], "text": "Destroy target artifact with mana value X." } }"""));
        var dial = s.Add(P1, Make("Cheap Dial", "Artifact", "{1}", null, "", null));
        bool offered = false;
        s.Attacker.Number = (_, _) => 1;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(shatter)(legal) is not { } act) return PassPriority.Instance;
            offered = true;
            return act;
        };
        await s.RunUntilTurn();

        Assert.True(offered); // castable with 4 mana and an X of 1
        Assert.Equal(Zone.Graveyard, s.Card(dial).Zone); // the artifact of mana value 1 is destroyed
        Assert.Equal(Zone.Graveyard, s.Card(shatter).Zone);
    }

    [Fact]
    public async Task ACardWithPlayFromGraveyardIsCastableFromYourGraveyardOnYourTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Grave Permit", "Enchantment", "{1}", null, "You may cast spells from your graveyard.", """{ "playFromGraveyard": true }"""));
        var note = PutInZone(s, P0, Make("Grave Note", "Sorcery", "{1}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." }, "playFromGraveyard": true }"""), Zone.Graveyard);
        s.Attacker.Act = Steps(Cast(note));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(Zone.Graveyard, s.Card(note).Zone);
    }

    [Fact]
    public async Task AnInstantWithPlayFromGraveyardIsCastableFromYourGraveyardOnAnOpponentsTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Grave Permit", "Enchantment", "{1}", null, "You may cast spells from your graveyard.", """{ "playFromGraveyard": true }"""));
        var spark = PutInZone(s, P0, Make("Grave Spark", "Instant", "{R}", null, "You gain 2 life.",
            """{ "spell": { "effects": [{ "gainLife": 2 }], "text": "You gain 2 life." }, "playFromGraveyard": true }"""), Zone.Graveyard);
        s.Attacker.Act = (view, legal) => view.TurnNumber == 2 ? Cast(spark)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn(3);

        Assert.Equal(22, s.Game.State.GetPlayer(P0).Life); // cast during the opponent's turn
        Assert.Equal(Zone.Graveyard, s.Card(spark).Zone);
    }

    [Fact]
    public async Task ACopyOfTheCreatureChosenFromAnInstantsTwoTargetsIsCreatedAsAToken()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Echo Glass", "Enchantment", "{1}", null,
            "Whenever you cast an instant that targets a permanent you control, create a token copy of one of those permanents.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant"], "controller": "you" }, "spellTargets": { "controller": "you", "other": true, "zone": "battlefield" }, "effects": [{ "copy": "batch", "oneOf": { "controller": "you", "other": true } }], "text": "Whenever you cast an instant that targets a permanent you control, create a token copy of one of those permanents." }] }"""));
        var bearA = s.Add(P0, Creature("Bear A", 2, 2));
        var bearB = s.Add(P0, Creature("Bear B", 2, 2));
        var twin = s.InHand(P0, Make("Twin Nudge", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["creature"], "controller": "you" }, "text": "target creature you control" }, { "kind": "permanent", "filter": { "types": ["creature"], "controller": "you" }, "text": "another target creature you control" }], "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bearA), request.Legal[1].First(t => t.Card == bearB) };
        s.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == bearB).Select(c => c.Id).ToList();
        s.Attacker.Act = Steps(Cast(twin));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        var tokens = s.Game.State.Battlefield.Select(s.Card).Where(c => c.Definition.IsToken && c.Controller == P0).ToList();
        Assert.Single(tokens);
        Assert.Equal("Bear B", tokens[0].Name); // the chosen one
    }

    [Theory]
    [InlineData(true)]  // a land put onto the battlefield by an effect: the trigger happens
    [InlineData(false)] // a land played from hand: the trigger does not happen
    public async Task ALandPutOntoTheBattlefieldByAnEffectTriggersAnOpponentsLandWatchButAPlayedLandDoesNot(bool putByEffect)
    {
        var s = new Scenario();
        s.Add(P0, Make("Land Watch", "Enchantment", "{1}", null, "Whenever a land enters under an opponent's control that wasn't played, you gain 1 life.",
            """{ "abilities": [{ "trigger": "permanentEnters", "batched": true, "filter": { "types": ["land"], "controller": "opponent", "played": false }, "effects": [{ "gainLife": 1 }], "text": "Whenever a land enters under an opponent's control that wasn't played, you gain 1 life." }] }"""));
        s.Lands(P1, 1);
        var surface = s.InHand(P1, Make("Surface Draw", "Sorcery", "{1}", null, "Put the top card of your library onto the battlefield if it's a land.",
            """{ "spell": { "effects": [{ "revealTopPut": { "types": ["land"] } }], "text": "Put the top card of your library onto the battlefield if it's a land." } }"""));
        var forest = s.InHand(P1, GenericCards.Forest);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) =>
        {
            if (view.TurnNumber != 2) return PassPriority.Instance;
            if (putByEffect) return Cast(surface)(legal) ?? PassPriority.Instance;
            return legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == forest) ?? (PlayerAction)PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.Equal(putByEffect ? 21 : 20, s.Game.State.GetPlayer(P0).Life);
    }

    [Theory]
    [InlineData(true)]  // the two choices differ: both creatures are sacrificed
    [InlineData(false)] // the same creature is chosen by both: only that one is sacrificed
    public async Task BothSecretlyChoseACreatureToSacrificeAndAnIdenticalChoiceSacrificesOnlyOne(bool differ)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var sacrifice = s.InHand(P0, Make("Mutual Sacrifice", "Sorcery", "{1}", null,
            "You and target opponent each secretly choose a creature that player controls. Then those choices are revealed, and that player sacrifices those creatures.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "bothSecretlyChooseCreatureToSacrifice": "target" }], "text": "You and target opponent each secretly choose a creature that player controls. Then those choices are revealed, and that player sacrifices those creatures." } }"""));
        var first = s.Add(P1, Creature("Ox A", 2, 2));
        var second = s.Add(P1, Creature("Ox B", 2, 2));
        s.Attacker.Choose = (_, _) => new[] { first };
        s.Defender.Choose = (_, _) => new[] { differ ? second : first };
        s.Attacker.Act = Steps(Cast(sacrifice));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.Equal(differ ? Zone.Graveyard : Zone.Battlefield, s.Card(second).Zone);
    }

    [Fact]
    public async Task ARevealedLandIsPutOntoTheBattlefieldAndTheSpellReturnsToHandFromTheElseBranch()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var forest = s.Game.SetupInLibrary(P0, GenericCards.Forest);
        var spell = s.InHand(P0, Make("Rootward Call", "Sorcery", "{R}", null,
            "Reveal the top card of your library. If it's a creature card, you gain 2 life. Otherwise, put that card onto the battlefield and return Rootward Call to your hand.",
            """{ "spell": { "effects": [{ "revealTop": { "types": ["creature"] }, "effects": [{ "gainLife": 2 }], "else": [{ "reanimate": "found" }, { "thisSpellToHand": true }] }], "text": "Reveal the top card of your library. If it's a creature card, you gain 2 life. Otherwise, put that card onto the battlefield and return Rootward Call to your hand." } }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, forest); };
        Zone? spellZone = null; // checked as it resolves (the full opening hand discards down at cleanup)
        s.Game.EventRaised += e => { if (e is Events.SpellResolved r && r.Card == spell) spellZone = s.Card(spell).Zone; };
        s.Attacker.Act = Steps(Cast(spell));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(forest).Zone); // the land went onto the battlefield
        Assert.Equal(Zone.Hand, spellZone); // and the spell returned to its owner's hand
    }

    [Theory]
    [InlineData(true, 22)]  // a creature on top: it is revealed and its effect gains 2 life
    [InlineData(false, 20)] // a land on top: only looked at, so it stays on top and nothing happens
    public async Task ALookFirstRevealTopRevealsOnlyAMatchingCardOnTop(bool creatureOnTop, int life)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var top = s.Game.SetupInLibrary(P0, creatureOnTop ? Creature("Top Bear", 2, 2) : GenericCards.Forest);
        var peek = s.InHand(P0, Make("Quick Peek", "Sorcery", "{R}", null, "Reveal the top card of your library only if it's a creature card. If you do, you gain 2 life.",
            """{ "spell": { "effects": [{ "revealTop": { "types": ["creature"] }, "lookFirst": true, "effects": [{ "gainLife": 2 }] }], "text": "Reveal the top card of your library only if it's a creature card. If you do, you gain 2 life." } }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, top); };
        s.Attacker.Act = Steps(Cast(peek));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
        Assert.Equal(top, s.Game.State.GetPlayer(P0).Library[0]); // looking does not move the card
    }

    [Fact]
    public async Task APlayTopFreeThatStaysOnTopLeavesADeclinedCardOnTheLibrary()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var hound = s.Game.SetupInLibrary(P0, Creature("Top Hound", 2, 2));
        var glance = s.InHand(P0, Make("Top Glance", "Sorcery", "{R}", null, "Reveal the top card of your library. You may cast it without paying its mana cost. It stays on top if you don't.",
            """{ "spell": { "effects": [{ "playTopFree": true, "staysOnTop": true }], "text": "Reveal the top card of your library. You may cast it without paying its mana cost. It stays on top if you don't." } }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, hound); };
        s.Attacker.YesNo = (_, _) => false; // declines the free cast
        s.Attacker.Act = Steps(Cast(glance));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Library, s.Card(hound).Zone); // not exiled
        Assert.Equal(hound, s.Game.State.GetPlayer(P0).Library[0]); // still on top
    }

    [Fact]
    public async Task RotateNonlandControlSwapsTheNonlandPermanentsOfTwoPlayersAndKeepsLands()
    {
        var s = new Scenario();
        var mountain = s.Add(P0, GenericCards.Mountain);
        var mine = s.Add(P0, Creature("Mine Bear", 2, 2));
        var theirs = s.Add(P1, Creature("Their Bear", 2, 2));
        var turn = s.InHand(P0, Make("Turn Tide", "Sorcery", "{R}", null, "Each player gains control of the nonland permanents controlled by the next player to the left.",
            """{ "spell": { "effects": [{ "rotateNonlandControl": true }], "text": "Each player gains control of the nonland permanents controlled by the next player to the left." } }"""));
        s.Attacker.Act = Steps(Cast(turn));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(P1, s.Card(mine).Controller);
        Assert.Equal(P0, s.Card(theirs).Controller);
        Assert.Equal(P0, s.Card(mountain).Controller); // lands are not rotated
    }

    [Fact]
    public async Task AStaticPumpCountsTheEquipmentAttachedToTheAffectedCreature()
    {
        var s = new Scenario();
        var bear = s.Add(P0, Make("Gear Bear", "Creature — Bear", "{1}", "1/1", "Gets +1/+0 for each Equipment attached to it.",
            """{ "abilities": [{ "static": { "affects": "self", "pump": ["equipmentAttachedToAffected", 0] }, "text": "Gets +1/+0 for each Equipment attached to it." }] }"""));
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var blade = s.Add(P0, Make("Test Blade", "Artifact — Equipment", "{1}", null, "", null));
            s.Card(blade).AttachedTo = bear;
        }
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(3, s.Card(bear).Power); // 1 base plus one for each of the two Equipment
    }

    [Fact]
    public async Task ADamageToTheTriggeringCreatureDealsItsPowerToTheTargetPlayer()
    {
        var s = new Scenario();
        s.Add(P0, Make("Ram Watch", "Enchantment", "{1}", null, "Whenever an opponent's creature enters, it deals damage equal to its power to target player.",
            """{ "abilities": [{ "trigger": "creatureEnters", "filter": { "types": ["creature"], "controller": "opponent" }, "targets": [{ "kind": "player" }], "effects": [{ "damage": { "power": "triggered" }, "to": "target" }], "text": "Whenever an opponent's creature enters, it deals damage equal to its power to target player." }] }"""));
        s.Lands(P1, 2);
        var ox = s.InHand(P1, Vanilla("Charging Ox", "{2}", "Ox", 3, 3));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(ox))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the Ox's 3 power
    }

    [Theory]
    [InlineData(true, 4)]  // an opponent was dealt damage this turn: the creature enters with 2 +1/+1 counters
    [InlineData(false, 2)] // no opponent was dealt damage this turn: it enters with none
    public async Task AGainsBloodthirstCreatureEntersWithCountersOnlyAfterAnOpponentWasDamaged(bool damaged, int power)
    {
        var s = new Scenario();
        s.Add(P0, Make("Thirst Engine", "Enchantment", "{1}", null, "Whenever you cast a creature spell, it gains bloodthirst 2.",
            """{ "abilities": [{ "trigger": "castSpell", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "gainsBloodthirst": 2, "what": "triggered" }], "text": "Whenever you cast a creature spell, it gains bloodthirst 2." }] }"""));
        s.Lands(P0, 2);
        var spark = s.InHand(P0, Make("Quick Spark", "Sorcery", "{R}", null, "Quick Spark deals 1 damage to target opponent.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "damage": 1, "to": "target" }], "text": "Quick Spark deals 1 damage to target opponent." } }"""));
        var bear = s.InHand(P0, Creature("Thirst Bear", 2, 2));
        s.Attacker.Act = damaged ? Steps(Cast(spark), Cast(bear)) : Steps(Cast(bear));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(power, s.Card(bear).Power);
    }

    [Theory]
    [InlineData(true)]  // the spell says you can't become the monarch this turn: the monarch is not given
    [InlineData(false)] // without the restriction the same spell makes you the monarch
    public async Task ACantBecomeMonarchThisTurnSpellStopsBecomingTheMonarchForThatTurn(bool restricted)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var spell = s.InHand(P0, Make("Crown Hold", "Sorcery", "{1}", null, "You become the monarch.",
            restricted
                ? """{ "spell": { "effects": [{ "cantBecomeMonarchThisTurn": "you" }, { "becomeMonarch": "you" }], "text": "You can't become the monarch this turn. Then you become the monarch." } }"""
                : """{ "spell": { "effects": [{ "becomeMonarch": "you" }], "text": "You become the monarch." } }"""));
        s.Attacker.Act = Steps(Cast(spell));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(restricted ? null : P0, s.Game.State.Monarch);
    }

    [Fact]
    public async Task ADamageToACreatureWhileYouAreTheMonarchIsPreventedAndPutAsCounters()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var crown = s.InHand(P0, Make("Crown Seat", "Sorcery", "{R}", null, "You become the monarch.",
            """{ "spell": { "effects": [{ "becomeMonarch": "you" }], "text": "You become the monarch." } }"""));
        var bear = s.Add(P0, Make("Stout Bear", "Creature — Bear", "{R}", "2/2",
            "If damage would be dealt to this creature while you're the monarch, prevent that damage and put that many +1/+1 counters on this creature.",
            """{ "preventsDamageToSelfForCountersWhile": "monarch", "text":"If damage would be dealt to this creature while you're the monarch, prevent that damage and put that many +1/+1 counters on this creature." }"""));
        var jolt = s.InHand(P1, Make("Ember Jolt", "Sorcery", "{R}", null, "Ember Jolt deals 2 damage to target creature.",
            """{ "spell": { "targets": [{ "kind": "permanent", "filter": { "types": ["creature"] }, "text": "target creature" }], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Jolt deals 2 damage to target creature." } }"""));
        s.Attacker.Act = Steps(Cast(crown));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(jolt))(view, legal) : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(P0, s.Game.State.Monarch);
        Assert.Equal(Zone.Battlefield, s.Card(bear).Zone);
        Assert.Equal(2, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)); // the 2 damage became 2 counters
    }

    [Fact]
    public async Task GraveyardPilesLetTheOpponentExileOnePileAndTheOtherReturnsToTheBattlefield()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var cards = Enumerable.Range(0, 3).Select(i => PutInZone(s, P0, Creature($"Pile Bear {i}", 2, 2), Zone.Graveyard)).ToList();
        var split = s.InHand(P0, Make("Split Ranks", "Sorcery", "{R}", null, "Separate the creature cards in your graveyard into two piles. An opponent chooses one to exile; the other returns to the battlefield.",
            """{ "spell": { "effects": [{ "graveyardPilesOpponentExiles": { "types": ["creature"] } }], "text": "Separate the creature cards in your graveyard into two piles. An opponent chooses one to exile; the other returns to the battlefield." } }"""));
        s.Attacker.Choose = (_, _) => new[] { cards[0] }; // the first pile is the one card
        s.Defender.Option = (_, _) => 1; // the opponent exiles the second pile
        s.Attacker.Act = Steps(Cast(split));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(cards[0]).Zone);
        Assert.Equal(P0, s.Card(cards[0]).Controller);
        Assert.Equal(Zone.Exile, s.Card(cards[1]).Zone);
        Assert.Equal(Zone.Exile, s.Card(cards[2]).Zone);
    }

    private const string FlipScript = """{ "abilities": [{ "cost": "{T}", "effects": [{ "flip": "self" }], "text": "{T}: Flip this creature." }], "back": { "abilities": [{ "cost": "{1}", "effects": [{ "gainLife": 3 }], "text": "{1}: You gain 3 life." }] } }""";

    [Fact]
    public async Task AFlipCardTurnsToItsBottomHalfWhenFlippedAndTheBottomHalfsAbilitiesAreUsable()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var flipper = s.Add(P0, MakeFlip("Vesper Shade", "Creature — Spirit", "1/1", "Invented top half.",
            "Vesper Sovereign", "Legendary Creature — Spirit", "3/3", "Invented bottom half.", FlipScript));
        var flips = new List<Events.PermanentFlipped>();
        s.Game.EventRaised += e => { if (e is Events.PermanentFlipped f) flips.Add(f); };
        s.Attacker.Act = (_, legal) => Activate(flipper)(legal) ?? PassPriority.Instance; // the flip, then the bottom half's life gain
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.True(s.Card(flipper).Flipped);
        Assert.Equal("Vesper Sovereign", s.Card(flipper).Name);
        Assert.Equal(3, s.Card(flipper).Power);
        Assert.Equal(3, s.Card(flipper).Toughness);
        Assert.Single(flips);
        Assert.Equal("Vesper Shade", flips[0].FromName);
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the bottom half's ability gained 3 life
    }

    [Fact]
    public async Task FlippingAFlippedCardDoesNothing()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var flipper = s.Add(P0, MakeFlip("Vesper Shade", "Creature — Spirit", "1/1", "Invented top half.",
            "Vesper Sovereign", "Legendary Creature — Spirit", "3/3", "Invented bottom half.", FlipScript));
        var lever = s.InHand(P0, Make("Vesper Lever", "Instant", "{R}", null, "Flip target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "flip": "target" }], "text": "Flip target creature." } }"""));
        var flips = new List<Events.PermanentFlipped>();
        s.Game.EventRaised += e => { if (e is Events.PermanentFlipped f) flips.Add(f); };
        s.Attacker.Act = (_, legal) => s.Card(flipper).Flipped
            ? Cast(lever)(legal) ?? PassPriority.Instance
            : Activate(flipper)(legal) ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.True(s.Card(flipper).Flipped);
        Assert.Equal("Vesper Sovereign", s.Card(flipper).Name);
        Assert.Single(flips); // only the first flip: the spell's flip of the flipped card is no flip
    }

    [Fact]
    public async Task AFlipCardThatLeavesTheBattlefieldIsUnflippedInItsNewZone()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var flipper = s.Add(P0, MakeFlip("Vesper Shade", "Creature — Spirit", "1/1", "Invented top half.",
            "Vesper Sovereign", "Legendary Creature — Spirit", "3/3", "Invented bottom half.", FlipScript));
        var snap = s.InHand(P0, Make("Vesper Snap", "Instant", "{R}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        s.Attacker.Act = (_, legal) => s.Card(flipper).Flipped
            ? Cast(snap)(legal) ?? PassPriority.Instance
            : Activate(flipper)(legal) ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(flipper).Zone);
        Assert.False(s.Card(flipper).Flipped);
        Assert.Equal("Vesper Shade", s.Card(flipper).Name);
    }

    [Theory]
    [InlineData(true, 2)]  // kicked with the first kicker cost: two +1/+1 counters and trample
    [InlineData(false, 0)] // not kicked: no counters and no trample
    public async Task AKickedCreatureEntersWithCountersAndTrampleOnlyWhenKickedWithTheFirstKicker(bool kicked, int counters)
    {
        var s = new Scenario();
        var swamps = Enumerable.Range(0, 3).Select(_ => s.Add(P0, GenericCards.Swamp)).ToList();
        var creature = s.InHand(P0, Make("Dusk Lancer", "Creature — Knight", "{1}", "2/2",
            "Kicker {1}{B} and/or {W}\nIf this creature was kicked with its first kicker cost, it enters with two +1/+1 counters and trample. If it was kicked with its second kicker cost, it enters with a +1/+1 counter and \"Whenever this creature deals damage, you gain that much life.\"",
            """{ "entersWithIf": [{ "if": { "kickedWith": 1 }, "counters": 2, "keywords": ["Trample"] }, { "if": { "kickedWith": 2 }, "counters": 1, "abilities": [{ "trigger": "dealsDamage", "effects": [{ "gainLife": "triggerAmount" }], "text": "Whenever this creature deals damage, you gain that much life." }] }] }""",
            "Kicker"));
        s.Attacker.YesNo = (_, request) => request.Prompt.Contains("{1}{B}") && kicked; // the second kicker {W} is not paid
        s.Attacker.Act = Steps(Cast(creature));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
        Assert.Equal(counters, s.Card(creature).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(kicked, s.Card(creature).Has(Keyword.Trample));
    }

    [Theory]
    [InlineData(true)]  // yes: the card goes on top of the library and is revealed
    [InlineData(false)] // no: the card goes to the graveyard
    public async Task ACardAnOpponentsSpellMakesYouDiscardGoesOnTopOfYourLibraryWhenYouChoose(bool top)
    {
        var s = new Scenario();
        s.Add(P0, Make("Hollow Field", "Land", "", null, "If an opponent causes you to discard a card, you may put it on top of your library instead.",
            """{ "topOfLibraryIfOpponentMakesYouDiscard": true }"""));
        s.Lands(P1, 1);
        var scold = s.InHand(P1, Make("Scold Note", "Sorcery", "{R}", null, "Target opponent discards a card.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "discard": 1, "who": "target" }], "text": "Target opponent discards a card." } }"""));
        var target = s.InHand(P0, Creature("Scrap Bear", 2, 2));
        bool discarding = false;
        int asked = 0;
        var revealed = new List<CardId>();
        s.Game.EventRaised += e => { if (e is Events.CardsRevealed r && r.Player == P0) revealed.AddRange(r.Cards); };
        s.Attacker.YesNo = (_, _) => { asked++; return top; };
        s.Attacker.Discard = (view, count) => discarding && view.Self.Hand.Any(c => c.Id == target)
            ? new List<CardId> { target }
            : view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = (view, legal) =>
        {
            if (view.TurnNumber != 2 || Cast(scold)(legal) is not { } cast) return PassPriority.Instance;
            discarding = true;
            return cast;
        };
        await s.RunUntilTurn(3);

        Assert.Equal(1, asked);
        if (top)
        {
            Assert.Equal(target, s.Game.State.GetPlayer(P0).Library[0]);
            Assert.Equal(Zone.Library, s.Card(target).Zone);
            Assert.Contains(target, revealed);
        }
        else
        {
            Assert.Equal(Zone.Graveyard, s.Card(target).Zone);
            Assert.DoesNotContain(target, revealed);
        }
    }

    [Fact]
    public async Task ACardYouDiscardYourselfGoesToTheGraveyardWithoutTheTopOfLibraryOffer()
    {
        var s = new Scenario();
        s.Add(P0, Make("Hollow Field", "Land", "", null, "If an opponent causes you to discard a card, you may put it on top of your library instead.",
            """{ "topOfLibraryIfOpponentMakesYouDiscard": true }"""));
        s.Lands(P0, 1);
        var target = s.InHand(P0, Creature("Scrap Bear", 2, 2));
        var note = s.InHand(P0, Make("Hollow Note", "Sorcery", "{R}", null, "Discard a card.",
            """{ "spell": { "effects": [{ "discard": 1, "who": "you" }], "text": "Discard a card." } }"""));
        bool discarding = false;
        int asked = 0;
        s.Attacker.YesNo = (_, _) => { asked++; return true; };
        s.Attacker.Discard = (view, count) => discarding && view.Self.Hand.Any(c => c.Id == target)
            ? new List<CardId> { target }
            : view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(note)(legal) is not { } cast) return PassPriority.Instance;
            discarding = true;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(0, asked);
        Assert.Equal(Zone.Graveyard, s.Card(target).Zone);
    }

    [Theory]
    [InlineData(true, 1)]  // the upkeep player has fewer cards in hand than the opponent: the trigger targets the opponent and the offer is made
    [InlineData(false, 0)] // the upkeep player has at least as many cards as the opponent: no target, so the trigger is removed
    public async Task AnEachUpkeepTriggerTargetsAnOpponentWithMoreCardsInHandThanTheUpkeepPlayer(bool fewer, int asked)
    {
        var s = new Scenario();
        s.Add(P0, Make("Hand Watch", "Enchantment", "{1}", null,
            "At the beginning of each upkeep, the player whose upkeep it is may discard their hand and draw three cards. That player chooses a target player who has more cards in hand than they do and is their opponent.",
            """{ "abilities": [{ "trigger": "eachUpkeep", "targetsChosenByTriggeredPlayer": true, "targets": [{ "kind": "player", "opponentOfTriggeredPlayer": true, "moreCardsInHandThanTriggeredPlayer": true, "text": "target player who has more cards in hand than they do and is their opponent" }], "effects": [{ "may": "Discard your hand and draw three cards?", "who": "triggeredPlayer", "effects": [{ "discardHand": "triggeredPlayer" }, { "draw": 3, "who": "triggeredPlayer" }] }], "text": "At the beginning of each upkeep, the player whose upkeep it is may discard their hand and draw three cards. That player chooses a target player who has more cards in hand than they do and is their opponent." }] }"""));
        int prompts = 0;
        s.Attacker.YesNo = (_, _) => { prompts++; return true; };
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) ShrinkHand(s, fewer ? P0 : P1, 1); };
        await s.RunUntilTurn();

        Assert.Equal(asked, prompts);
        if (fewer) Assert.Equal(3, s.Game.State.GetPlayer(P0).Hand.Count); // the hand discarded, then three drawn
        else Assert.Equal(1, s.Game.State.GetPlayer(P1).Hand.Count);
    }

    [Theory]
    [InlineData(1, 25)] // exiling the last card of that graveyard: the life gain
    [InlineData(2, 20)] // another card is left in that graveyard: no life gain
    public async Task AnExiledCardThatLeavesNoCardInItsGraveyardGainsLifeOnlyIfItWasTheLast(int cards, int life)
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var graves = Enumerable.Range(0, cards).Select(i => PutInZone(s, P1, Creature($"Grave Bear {i}", 2, 2), Zone.Graveyard)).ToList();
        var engine = s.Add(P0, Make("Grave Engine", "Artifact", "{1}", null,
            "{1}, Exile target card from an opponent's graveyard. If you exiled the last card in that graveyard, you gain 5 life.",
            """{ "abilities": [{ "cost": "{1}", "targets": [{ "kind": "graveyardCard", "controller": "opponent", "text": "target card from an opponent's graveyard" }], "effects": [{ "exile": "target" }, { "if": { "not": { "atLeast": { "graveyard": {}, "of": "target" }, "value": 1 } }, "then": [{ "gainLife": 5 }] }], "text": "{1}, Exile target card from an opponent's graveyard. If you exiled the last card in that graveyard, you gain 5 life." }] }"""));
        bool used = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (used || Activate(engine)(legal) is not { } act) return PassPriority.Instance;
            used = true;
            return act;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(graves[0]).Zone);
        Assert.Equal(life, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnExileTopInstantIsCastableFromExileUntilYourNextTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Dig Engine", "Artifact", "{1}", null, "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "exileTopPlayable": 1, "chooseOne": false, "castOnly": true, "castTypes": ["instant", "sorcery"], "untilYourNextTurn": true }], "text": "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell." }] }"""));
        var spell = s.Game.SetupInLibrary(P0, Make("Quick Dart", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, spell); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(engine), Cast(spell)); // the spell is offered from exile once the ability has exiled it
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnExileTopCreatureIsExiledButNotCastable()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Dig Engine", "Artifact", "{1}", null, "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "exileTopPlayable": 1, "chooseOne": false, "castOnly": true, "castTypes": ["instant", "sorcery"], "untilYourNextTurn": true }], "text": "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell." }] }"""));
        var bear = s.Game.SetupInLibrary(P0, Creature("Dune Bear", 2, 2));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, bear); };
        int exiledPriorities = 0;
        bool castable = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(bear).Zone == Zone.Exile)
            {
                exiledPriorities++;
                castable |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            }
            return Activate(engine)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(bear).Zone);
        Assert.True(exiledPriorities > 0); // P0 had priority with the creature in exile
        Assert.False(castable);
    }

    [Fact]
    public async Task AnExileTopLandIsExiledButNotPlayable()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Dig Engine", "Artifact", "{1}", null, "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "exileTopPlayable": 1, "chooseOne": false, "castOnly": true, "castTypes": ["instant", "sorcery"], "untilYourNextTurn": true }], "text": "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell." }] }"""));
        var land = s.Game.SetupInLibrary(P0, GenericCards.Mountain);
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, land); };
        int exiledPriorities = 0;
        bool playable = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(land).Zone == Zone.Exile)
            {
                exiledPriorities++;
                playable |= legal.OfType<PlayLand>().Any(p => p.Card == land);
            }
            return Activate(engine)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(land).Zone);
        Assert.True(exiledPriorities > 0); // P0 had priority with the land in exile
        Assert.False(playable);
    }

    [Fact]
    public async Task AnExileTopPermissionLastsThroughTheOpponentsTurnAndEndsWhenYourNextTurnBegins()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Dig Engine", "Artifact", "{1}", null, "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "exileTopPlayable": 1, "chooseOne": false, "castOnly": true, "castTypes": ["instant", "sorcery"], "untilYourNextTurn": true }], "text": "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell." }] }"""));
        var spell = s.Game.SetupInLibrary(P0, Make("Quick Dart", "Instant", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, spell); };
        var castable = new Dictionary<int, bool>(); // per turn: whether P0 was offered the spell from exile at any priority of that turn
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.TurnNumber == 1) return Activate(engine)(legal) ?? PassPriority.Instance; // exiled on P0's first turn, not cast then
            if (s.Card(spell).Zone == Zone.Exile)
                castable[view.TurnNumber] = castable.GetValueOrDefault(view.TurnNumber) || legal.OfType<CastSpell>().Any(c => c.Card == spell);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.True(castable.GetValueOrDefault(2)); // the opponent's turn: still castable at instant speed
        Assert.True(castable.ContainsKey(3)); // P0's next turn began with the spell still in exile
        Assert.False(castable[3]); // the permission ended when P0's next turn began
    }

    [Fact]
    public async Task AnExiledAdventurerWithAnInstantAdventureIsCastableOnlyAsItsAdventure()
    {
        var s = new Scenario();
        s.Lands(P0, 3); // the artifact's tap, and enough for either spell
        var engine = s.Add(P0, Make("Dig Engine", "Artifact", "{1}", null, "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "exileTopPlayable": 1, "chooseOne": false, "castOnly": true, "castTypes": ["instant", "sorcery"], "untilYourNextTurn": true }], "text": "{T}: Exile the top card of your library. Until your next turn, you may cast it if it's an instant or sorcery spell." }] }"""));
        var errand = Make("Quick Errand", "Instant — Adventure", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");
        var knight = s.Game.SetupInLibrary(P0, Make("Wandering Knight", "Creature — Knight", "{1}{R}", "2/2", "", null) with { Adventure = errand });
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 1 }) s.Restack(P0, knight); };
        var casts = new List<CastSpell>();
        int exiledPriorities = 0;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(knight).Zone == Zone.Exile)
            {
                exiledPriorities++;
                casts.AddRange(legal.OfType<CastSpell>().Where(c => c.Card == knight));
                return PassPriority.Instance;
            }
            return Activate(engine)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(exiledPriorities > 0);
        // The instant Adventure is an instant spell; the creature isn't.
        Assert.Contains(new CastSpell(knight, Adventure: true), casts);
        Assert.DoesNotContain(new CastSpell(knight), casts);
    }

    [Fact]
    public async Task APerObjectPumpGivesEachAttackingCreatureOneBonusPerNonbasicLandItsDefenderControls()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Creature("Raid Bear", 2, 2));
        s.Add(P0, Creature("Raid Wolf", 2, 2));
        s.Add(P1, Make("Ruin Flats", "Land", "", null, "", null));
        s.Add(P1, Make("Ruin Mire", "Land", "", null, "", null));
        s.Add(P1, GenericCards.Forest);
        s.Add(P1, GenericCards.Mountain);
        var surge = s.InHand(P0, Make("Raid Surge", "Instant", "{R}", null, "Each attacking creature gets +1/+0 until end of turn for each nonbasic land defending player controls.",
            """{ "spell": { "effects": [{ "pump": [{ "count": { "types": ["land"], "notSupertype": "basic" }, "controlledBy": "defendingPlayer" }, 0], "perObject": true, "what": { "each": { "types": ["creature"], "attacking": true, "controller": "any" } } }], "text": "Each attacking creature gets +1/+0 until end of turn for each nonbasic land defending player controls." } }"""));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Attacker.Act = (view, legal) => view.Step == Step.DeclareBlockers ? Steps(Cast(surge))(view, legal) : PassPriority.Instance; // after the attackers are declared
        await s.RunUntilTurn();

        Assert.Equal(12, s.Game.State.GetPlayer(P1).Life); // each attacker dealt 2 + 2 damage: 4 + 4
    }

    [Fact]
    public async Task ARemoveAllCountersMayExileOtherNonlandPermanentsUpToTheCountersRemoved()
    {
        var s = new Scenario();
        var ogre = s.Add(P0, Make("Counter Ogre", "Creature — Ogre", "{1}", "2/2",
            "At the beginning of your upkeep, if this creature has a +1/+1 counter on it, you may remove all +1/+1 counters from it. If you removed at least one, exile each other nonland permanent with mana value no greater than the number of counters removed this way.",
            """{ "abilities": [{ "trigger": "upkeep", "if": { "atLeast": { "counters": "+1/+1" }, "value": 1 }, "effects": [{ "may": "Remove all +1/+1 counters?", "effects": [{ "removeAllCounters": "self", "kind": "+1/+1" }, { "if": { "atLeast": "countersRemovedThisWay", "value": 1 }, "then": [{ "exile": { "each": { "controller": "any", "other": true, "not": ["land"] } }, "maxManaValue": "countersRemovedThisWay" }] }] }], "text": "At the beginning of your upkeep, if this creature has a +1/+1 counter on it, you may remove all +1/+1 counters from it. If you removed at least one, exile each other nonland permanent with mana value no greater than the number of counters removed this way." }] }"""));
        s.Card(ogre).Counters[CounterKind.PlusOnePlusOne] = 2;
        s.Card(ogre).Counters[CounterKind.Charge] = 1;
        var one = s.Add(P1, Vanilla("Mana One", "{G}", "Elf", 1, 1));
        var two = s.Add(P0, Vanilla("Mana Two", "{1}{G}", "Elf", 2, 2));
        var three = s.Add(P1, Vanilla("Mana Three", "{2}{G}", "Elf", 3, 3));
        var forest = s.Add(P1, GenericCards.Forest);
        s.Attacker.YesNo = (_, _) => true; // P0 accepts the may
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(one).Zone); // mana value 1 is no greater than the 2 counters removed
        Assert.Equal(Zone.Exile, s.Card(two).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(three).Zone); // mana value 3 is greater
        Assert.Equal(Zone.Battlefield, s.Card(forest).Zone); // lands are not exiled
        Assert.Equal(Zone.Battlefield, s.Card(ogre).Zone); // "other": the creature itself stays
        Assert.Equal(0, s.Card(ogre).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(1, s.Card(ogre).CounterCount(CounterKind.Charge)); // only the +1/+1 counters were removed
    }

    // ------------------------------------------------------------------ heads or tails coin flips

    private const string HeadsOrTailsScript = """
        { "spell": { "effects": [{ "flipCoin": true, "heads": [{ "gainLife": 3 }], "tails": [{ "loseLife": 2 }] }], "text": "Flip a coin. If it comes up heads, you gain 3 life. If it comes up tails, you lose 2 life." } }
        """;

    [Fact]
    public async Task AHeadsOrTailsCoinFlipGainsThreeLifeOnHeadsOrLosesTwoOnTails()
    {
        var seen = new HashSet<int>();
        for (int seed = 1; seed <= 20; seed++)
        {
            var s = new Scenario(seed);
            s.Lands(P0, 1);
            var flip = s.InHand(P0, Make("Heads Or Tails", "Sorcery", "{R}", null, "Flip a coin. If it comes up heads, you gain 3 life. If it comes up tails, you lose 2 life.", HeadsOrTailsScript));
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
            s.Attacker.Act = Steps(Cast(flip));
            await s.RunUntilTurn();

            int life = s.Game.State.GetPlayer(P0).Life;
            Assert.Contains(life, new[] { 23, 18 }); // exactly one branch: heads gains 3, tails loses 2
            seen.Add(life);
        }
        Assert.Equal(new HashSet<int> { 23, 18 }, seen); // both branches came up over the seeds
    }

    [Fact]
    public async Task AHeadsOrTailsCoinFlipIsNotAWonFlipSoAYouWinCoinFlipTriggerDoesNotFire()
    {
        for (int seed = 1; seed <= 20; seed++)
        {
            var s = new Scenario(seed);
            s.Lands(P0, 1);
            s.Add(P0, Make("Winner", "Enchantment", "{1}", null, "Whenever you win a coin flip, you gain 1 life.",
                """{ "abilities": [{ "trigger": "youWinCoinFlip", "effects": [{ "gainLife": 1 }], "text": "Whenever you win a coin flip, you gain 1 life." }] }"""));
            var flip = s.InHand(P0, Make("Heads Or Tails", "Sorcery", "{R}", null, "Flip a coin. If it comes up heads, you gain 3 life. If it comes up tails, you lose 2 life.", HeadsOrTailsScript));
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
            s.Attacker.Act = Steps(Cast(flip));
            await s.RunUntilTurn();

            int life = s.Game.State.GetPlayer(P0).Life;
            Assert.Contains(life, new[] { 23, 18 }); // never 24 or 19: the flip wasn't won, so the trigger didn't fire
        }
    }

    [Fact]
    public async Task TheFirstHeadsOrTailsFlipEachTurnComesUpHeadsWhileTheFirstFlipIsAWin()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            var s = new Scenario(seed);
            s.Lands(P0, 1);
            s.Add(P0, Make("Lucky Charm", "Enchantment", "{1}", null, "The first time you flip a coin each turn, you win the flip.", """{ "replaces": ["FirstCoinFlipEachTurnWins"] }"""));
            var flip = s.InHand(P0, Make("Heads Or Tails", "Sorcery", "{R}", null, "Flip a coin. If it comes up heads, you gain 3 life. If it comes up tails, you lose 2 life.", HeadsOrTailsScript));
            s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
            s.Attacker.Act = Steps(Cast(flip));
            await s.RunUntilTurn();

            Assert.Equal(23, s.Game.State.GetPlayer(P0).Life); // the first flip of the turn is heads, so +3
        }
    }

    // ------------------------------------------------------------------ an optional creature controlled by the earlier target's controller

    [Fact]
    public async Task AnOptionalCreatureTargetControlledByTheChosenPlaneswalkersControllerIsLegalOnlyForThatPlayer()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var engine = s.Add(P0, Make("Split Shot", "Artifact", "{1}", null, "{1}: This artifact deals 3 damage to target player or planeswalker and 3 damage to up to one target creature that player or that planeswalker's controller controls.",
            """{ "abilities": [{ "cost": "{1}", "targets": [{ "kind": "playerOrPlaneswalker", "text": "target player or planeswalker" }, { "kind": "creature", "optional": true, "controlledByPlayerTarget": "target", "text": "up to one target creature that player or that planeswalker's controller controls" }], "effects": [{ "damage": 3, "to": "target" }, { "damage": 3, "to": "target2" }], "text": "{1}: This artifact deals 3 damage to target player or planeswalker and 3 damage to up to one target creature that player or that planeswalker's controller controls." }] }"""));
        var walker = s.Add(P1, Make("Rival Walker", "Planeswalker — Wizard", "{2}{U}", null, "", null));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        var theirs = s.Add(P1, Creature("Rival Bear", 3, 3));
        var ours = s.Add(P0, Creature("Own Bear", 3, 3));
        bool theirsAllowed = false, oursAllowed = false;
        s.Attacker.Targets = (_, request) =>
        {
            var first = new[] { Target.Of(walker) }; // the planeswalker P1 controls is the first target
            theirsAllowed = request.IsAllowed(1, Target.Of(theirs), first);
            oursAllowed = request.IsAllowed(1, Target.Of(ours), first);
            return new[] { Target.Of(walker), Target.Of(theirs) };
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(engine));
        await s.RunUntilTurn();

        Assert.True(theirsAllowed); // P1 controls the planeswalker, so P1's creature is a legal second target
        Assert.False(oursAllowed); // P0's creature is not
        Assert.Equal(Zone.Graveyard, s.Card(walker).Zone); // 3 damage to a planeswalker with 2 loyalty
        Assert.Equal(Zone.Graveyard, s.Card(theirs).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(ours).Zone);
    }

    // ------------------------------------------------------------------ an activated ability from the graveyard with an exile cost

    [Fact]
    public async Task AnActivatedAbilityFromTheGraveyardExilesItsOwnCardAsACostAndDealsDamage()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var spirit = PutInZone(s, P0, Make("Grave Spirit", "Creature — Spirit", "{1}{B}", "2/2",
            "{1}, Exile this card from your graveyard: It deals 3 damage to target player.",
            """{ "abilities": [{ "cost": "{1}, exileFromGraveyard", "fromGraveyard": true, "targets": ["player"], "effects": [{ "damage": 3, "to": "target" }], "text": "{1}, Exile this card from your graveyard: It deals 3 damage to target player." }] }"""), Zone.Graveyard);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(spirit));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(spirit).Zone); // the exile cost was paid with the card itself
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life);
    }

    // ------------------------------------------------------------------ an activated ability from the graveyard that exiles its card

    [Fact]
    public async Task AnActivatedAbilityFromTheGraveyardExilesItsCardAsACostAndGainsLife()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var herald = PutInZone(s, P0, Make("Grave Herald", "Creature — Herald", "{1}{R}", "2/2",
            "{1}, Exile this card from your graveyard: You gain 3 life.",
            """{ "abilities": [{ "cost": "{1}, exile", "fromGraveyard": true, "effects": [{ "gainLife": 3 }], "text": "{1}, Exile this card from your graveyard: You gain 3 life." }] }"""), Zone.Graveyard);
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(herald));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(herald).Zone); // the exile cost was paid with the card itself
        Assert.Equal(23, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AnActivatedAbilityFromTheGraveyardIsNotOfferedForTheSameCreatureOnTheBattlefield()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var herald = s.Add(P0, Make("Grave Herald", "Creature — Herald", "{1}{R}", "2/2",
            "{1}, Exile this card from your graveyard: You gain 3 life.",
            """{ "abilities": [{ "cost": "{1}, exile", "fromGraveyard": true, "effects": [{ "gainLife": 3 }], "text": "{1}, Exile this card from your graveyard: You gain 3 life." }] }"""));
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == herald);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(offered); // the ability works only from the graveyard
        Assert.Equal(Zone.Battlefield, s.Card(herald).Zone);
        Assert.Equal(20, s.Game.State.GetPlayer(P0).Life);
    }

    // ------------------------------------------------------------------ an epic spell

    [Fact]
    public async Task AnEpicSpellIsCopiedAtEachOfYourUpkeepsAndStopsYouCastingSpells()
    {
        var s = new Scenario();
        s.Lands(P0, 2); // the epic spell and the other spell each cost {1}
        var epic = s.InHand(P0, Make("Endless Hex", "Sorcery", "{1}", null,
            "Target opponent loses 2 life.\nEpic (For the rest of the game, you can't cast spells. At the beginning of each of your upkeeps, copy this spell except for its epic ability. You may choose a new target for the copy.)",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "loseLife": 2, "who": "target" }], "text": "Target opponent loses 2 life." } }""",
            "Epic"));
        var other = s.InHand(P0, Make("Plain Draught", "Sorcery", "{1}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != other).TakeLast(count).Select(c => c.Id).ToList(); // keeps the other spell in hand
        bool castableBeforeEpic = false;
        var castableAfterEpic = new List<int>(); // the turns on which the other spell was offered once the epic spell had resolved
        var lifeAtTurn = new Dictionary<int, int>(); // P1's life when each turn began
        var copiesAtTurn = new Dictionary<int, int>(); // copies made so far when each turn began
        int copies = 0;
        s.Game.EventRaised += e =>
        {
            if (e is Events.SpellCopied) copies++;
            if (e is Events.TurnBegan t)
            {
                lifeAtTurn[t.TurnNumber] = s.Game.State.GetPlayer(P1).Life;
                copiesAtTurn[t.TurnNumber] = copies;
            }
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Card(epic).Zone != Zone.Graveyard) // cast on the first turn, before it resolves
            {
                castableBeforeEpic |= legal.OfType<CastSpell>().Any(c => c.Card == other);
                return Steps(Cast(epic))(view, legal);
            }
            if (legal.OfType<CastSpell>().Any(c => c.Card == other)) castableAfterEpic.Add(view.TurnNumber);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(6);

        Assert.True(castableBeforeEpic); // the other spell was castable before the epic spell resolved
        Assert.Empty(castableAfterEpic); // after it resolved, P0 can't cast spells for the rest of the game
        Assert.Equal(18, lifeAtTurn[2]); // the spell of the first turn
        Assert.Equal(0, copiesAtTurn[2]); // no copy on the turn it was cast
        Assert.Equal(16, lifeAtTurn[4]); // the copy at the upkeep of the third turn
        Assert.Equal(1, copiesAtTurn[4]);
        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life); // and the copy at the upkeep of the fifth turn
        Assert.Equal(2, copies); // one copy per upkeep: the copy itself adds no epic and makes no copy
        Assert.Single(s.Game.State.Epics); // the copy doesn't add another epic
    }

    // ------------------------------------------------------------------ offering by sacrificing a Goblin

    [Fact]
    public async Task AnOfferingCreatureIsCastBySacrificingAGoblinAndPayingOnlyTheDifference()
    {
        var s = new Scenario();
        var lands = Enumerable.Range(0, 4).Select(_ => s.Add(P0, GenericCards.Mountain)).ToList(); // four mana: {4}{R}{R} less {1}{R}
        var goblin = s.Add(P0, Make("Tin Goblin", "Creature — Goblin", "{1}{R}", "2/2", "", null));
        var brute = s.InHand(P0, Make("Offer Brute", "Creature — Brute", "{4}{R}{R}", "5/5",
            "Goblin offering (You may cast this spell any time you could cast an instant by sacrificing a Goblin and paying the difference in mana costs between this and the sacrificed Goblin. Mana cost includes color.)",
            """{ "offering": { "subtype": "Goblin" } }""", "Offering"));
        s.Attacker.Choose = (_, _) => new[] { goblin }; // the Goblin is the permanent sacrificed
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == brute);
            return Steps(Cast(brute))(view, legal);
        };
        await s.RunUntilTurn();

        Assert.True(offered); // four lands can't pay the full cost, so only offering offers it
        Assert.Equal(Zone.Battlefield, s.Card(brute).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(goblin).Zone); // the Goblin was sacrificed
        Assert.Equal(4, lands.Count(id => s.Card(id).Tapped)); // only four mana was spent
    }

    [Fact]
    public async Task AnOfferingCreatureIsOfferedAtInstantSpeedOnAnOpponentsTurnWhenYouControlAGoblin()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        s.Add(P0, Make("Tin Goblin", "Creature — Goblin", "{1}{R}", "2/2", "", null));
        var brute = s.InHand(P0, Make("Offer Brute", "Creature — Brute", "{4}{R}{R}", "5/5",
            "Goblin offering (You may cast this spell any time you could cast an instant by sacrificing a Goblin and paying the difference in mana costs between this and the sacrificed Goblin. Mana cost includes color.)",
            """{ "offering": { "subtype": "Goblin" } }""", "Offering"));
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != brute).TakeLast(count).Select(c => c.Id).ToList(); // keeps the creature in hand
        bool offeredOnOpponentsTurn = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.TurnNumber == 2) offeredOnOpponentsTurn |= legal.OfType<CastSpell>().Any(c => c.Card == brute);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(offeredOnOpponentsTurn); // on P1's turn, through offering only
    }

    [Fact]
    public async Task AnOfferingCreatureWithoutAGoblinIsNotOfferedOutsideYourMainPhaseEvenWithEnoughMana()
    {
        var s = new Scenario();
        s.Lands(P0, 6); // enough for the full cost
        var brute = s.InHand(P0, Make("Offer Brute", "Creature — Brute", "{4}{R}{R}", "5/5",
            "Goblin offering (You may cast this spell any time you could cast an instant by sacrificing a Goblin and paying the difference in mana costs between this and the sacrificed Goblin. Mana cost includes color.)",
            """{ "offering": { "subtype": "Goblin" } }""", "Offering"));
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != brute).TakeLast(count).Select(c => c.Id).ToList(); // keeps the creature in hand
        bool inMainPhase = false, onOpponentsTurn = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (view.TurnNumber == 1) inMainPhase |= legal.OfType<CastSpell>().Any(c => c.Card == brute);
            if (view.TurnNumber == 2) onOpponentsTurn |= legal.OfType<CastSpell>().Any(c => c.Card == brute);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(inMainPhase); // castable at sorcery speed for the full cost
        Assert.False(onOpponentsTurn); // no Goblin to sacrifice, so no instant speed
    }

    [Fact]
    public async Task AnOfferingCreatureWithoutAGoblinCannotBeCastWithFourLands()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var brute = s.InHand(P0, Make("Offer Brute", "Creature — Brute", "{4}{R}{R}", "5/5",
            "Goblin offering (You may cast this spell any time you could cast an instant by sacrificing a Goblin and paying the difference in mana costs between this and the sacrificed Goblin. Mana cost includes color.)",
            """{ "offering": { "subtype": "Goblin" } }""", "Offering"));
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != brute).TakeLast(count).Select(c => c.Id).ToList(); // keeps the creature in hand
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == brute);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.False(offered); // neither the full cost nor the offering is payable
        Assert.Equal(Zone.Hand, s.Card(brute).Zone);
    }

    // ------------------------------------------------------------------ two mana of different colors

    [Fact]
    public async Task ASecondColorOfDifferentColorsManaIsChosenFromTheColorsNotYetChosen()
    {
        var s = new Scenario();
        var land = s.Add(P0, Make("Duo Pool", "Land", "", null, "{T}: Add two mana of different colors.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "addManaAnyColor": 2, "differentColors": true }], "text": "{T}: Add two mana of different colors." }] }"""));
        var prompts = new List<IReadOnlyList<string>>(); // the color options offered at each prompt
        var manaTypes = new List<ManaType>();
        s.Game.EventRaised += e => { if (e is Events.ManaAdded m && m.Source == land) manaTypes.Add(m.Type); };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(land));
        s.Attacker.Option = (_, request) =>
        {
            prompts.Add(request.Options);
            return prompts.Count == 1 ? request.Options.ToList().IndexOf("Red") : 0; // the first color chosen is red
        };
        await s.RunUntilTurn();

        Assert.Equal(2, prompts.Count); // one prompt for each of the two mana
        Assert.Equal(5, prompts[0].Count);
        Assert.DoesNotContain("Red", prompts[1]); // the second color can't be the first color
        Assert.Equal(4, prompts[1].Count);
        Assert.Equal(new List<ManaType> { ManaType.Red, ManaType.White }, manaTypes); // two different-color ManaAdded events
    }

    // ------------------------------------------------------------------ an untap symbol in an activated cost

    private const string UntapManaScript = """{ "abilities": [{ "cost": "{2}, {Q}", "effects": [{ "addManaAnyColor": 1 }], "text": "{2}, {Q}: Add one mana of any color." }] }""";

    [Fact]
    public async Task AnUntapSymbolCostIsNotOfferedWhileTheCreatureIsUntapped()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var golem = s.Add(P0, Make("Gear Golem", "Artifact Creature — Construct", "{2}", "2/2", "{2}, {Q}: Add one mana of any color.", UntapManaScript));
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == golem);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(offered); // {Q} needs the creature to be tapped
        Assert.False(s.Card(golem).Tapped);
    }

    [Fact]
    public async Task AnUntapSymbolCostUntapsTheTappedCreatureAndAddsOneMana()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var golem = s.Add(P0, Make("Gear Golem", "Artifact Creature — Construct", "{2}", "2/2", "{2}, {Q}: Add one mana of any color.", UntapManaScript));
        var manaAdded = new List<ManaType>();
        s.Game.EventRaised += e => { if (e is Events.ManaAdded m && m.Source == golem) manaAdded.Add(m.Type); };
        bool tapped = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (!tapped) { s.Card(golem).Tapped = true; tapped = true; return PassPriority.Instance; } // the activation is offered from the next priority
            return Steps(Activate(golem))(view, legal);
        };
        await s.RunUntilTurn();

        Assert.Single(manaAdded); // one mana of any color
        Assert.False(s.Card(golem).Tapped); // the {Q} cost untapped it
    }

    [Fact]
    public async Task ASummoningSickCreatureCannotPayAnUntapSymbolCostEvenWhenTapped()
    {
        var s = new Scenario();
        s.Lands(P0, 4); // two for the creature, two for the ability
        var golem = s.InHand(P0, Make("Gear Golem", "Artifact Creature — Construct", "{2}", "2/2", "{2}, {Q}: Add one mana of any color.", UntapManaScript));
        bool tapped = false, sick = false, offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Card(golem).Zone != Zone.Battlefield) return Steps(Cast(golem))(view, legal);
            if (!tapped)
            {
                sick = s.Card(golem).IsSummoningSick; // entered this turn
                s.Card(golem).Tapped = true;
                tapped = true;
                return PassPriority.Instance;
            }
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == golem);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(tapped);
        Assert.True(sick);
        Assert.False(offered); // the summoning sickness rule applies to the {Q} cost
    }

    // ------------------------------------------------------------------ a land type chosen on entry for landwalk

    private const string LandwalkAuraScript = """{ "chooseOnEnter": "landType", "abilities": [{ "static": { "affects": "enchanted", "landwalkChosenType": true }, "text": "Enchanted creature has landwalk of the chosen type." }] }""";

    [Fact]
    public async Task AnAuraChoosingALandTypeOffersTheBasicTypesAndTheNonbasicOnes()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Trail Bear", 2, 2));
        var aura = s.InHand(P0, Make("Dune Song", "Enchantment — Aura", "{2}", null, "Enchant creature\nEnchanted creature has landwalk of the chosen type.", LandwalkAuraScript, "Enchant"));
        IReadOnlyList<string>? options = null;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(aura));
        s.Attacker.Option = (_, request) =>
        {
            if (!request.Prompt.EndsWith(": choose a land type")) return 0;
            options ??= request.Options;
            return request.Options.ToList().IndexOf("Desert");
        };
        await s.RunUntilTurn();

        Assert.NotNull(options);
        Assert.Contains("Plains", options);
        Assert.Contains("Island", options);
        Assert.Contains("Swamp", options);
        Assert.Contains("Mountain", options);
        Assert.Contains("Forest", options);
        Assert.Contains("Gate", options);
        Assert.Contains("Urza's", options);
        Assert.Equal(Zone.Battlefield, s.Card(aura).Zone);
        Assert.Equal("Desert", s.Card(aura).ChosenType);
    }

    [Theory]
    [InlineData(true, 18)]  // P1 controls a Desert: the enchanted creature can't be blocked by P1's creature, so 2 damage
    [InlineData(false, 20)] // P1 has no Desert: P1's creature blocks
    public async Task AnAuraChoosingDesertGivesLandwalkThatStopsBlocksOnlyWhenTheDefenderControlsADesert(bool defenderHasDesert, int expectedLife)
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Trail Bear", 2, 2));
        var aura = s.InHand(P0, Make("Dune Song", "Enchantment — Aura", "{2}", null, "Enchant creature\nEnchanted creature has landwalk of the chosen type.", LandwalkAuraScript, "Enchant"));
        if (defenderHasDesert) s.Add(P1, Make("Dune Flats", "Land — Desert", "", null, "", null));
        var guard = s.Add(P1, Vanilla("Idle Guard", "{1}", "Soldier", 2, 2));
        var blockersOffered = new List<CardId>();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Desert");
        s.Attacker.Act = Steps(Cast(aura));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) =>
        {
            blockersOffered.AddRange(blockers);
            return blockers.Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        };
        await s.RunUntilTurn();

        Assert.Equal(defenderHasDesert, !blockersOffered.Contains(guard)); // the landwalk leaves P1's creature out of the legal blockers only with a Desert
        Assert.Equal(expectedLife, s.Game.State.GetPlayer(P1).Life);
    }

    // ------------------------------------------------------------------ an activated ability that sacrifices itself and destroys a blocker

    [Fact]
    public async Task AnAbilityThatSacrificesItsSourceDestroysACreatureBlockingIt()
    {
        var s = new Scenario();
        s.Add(P0, GenericCards.Swamp);
        var stalker = s.Add(P0, Make("Thorn Stalker", "Creature — Stalker", "{2}{B}", "3/3", "{B}, Sacrifice this creature: Destroy target creature blocking it.",
            """{ "abilities": [{ "cost": "{B}, sacrifice", "targets": [{ "kind": "creature", "filter": { "blockingSource": true }, "text": "target creature blocking it" }], "effects": [{ "destroy": "target" }], "text": "{B}, Sacrifice this creature: Destroy target creature blocking it." }] }"""));
        var guard = s.Add(P1, Creature("Guard Bear", 2, 2));
        var idle = s.Add(P1, Creature("Idle Bear", 2, 2));
        bool idleAllowed = false;
        s.Attacker.Targets = (_, request) =>
        {
            idleAllowed = request.IsAllowed(0, Target.Of(idle), Array.Empty<Target>()); // not blocking, so not a legal target
            return new[] { Target.Of(guard) };
        };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => blockers.Where(b => b == guard).Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        s.Attacker.Act = (view, legal) => view.Step == Step.DeclareBlockers ? Steps(Activate(stalker))(view, legal) : PassPriority.Instance; // after the blockers are declared
        await s.RunUntilTurn();

        Assert.False(idleAllowed);
        Assert.Equal(Zone.Graveyard, s.Card(guard).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(stalker).Zone); // the source was sacrificed as the cost
        Assert.Equal(Zone.Battlefield, s.Card(idle).Zone);
    }

    // ------------------------------------------------------------------ a cost that sacrifices creatures by name

    private const string NamedSacrificeScript = """{ "abilities": [{ "cost": "sacrificeEachNamed:Ember Hound+Ash Crow, sacrifice", "effects": [{ "search": { "name": "Night Herald" }, "to": "battlefield" }], "text": "Sacrifice a creature named Ember Hound, a creature named Ash Crow, and this creature: Search your library for a card named Night Herald, put that card onto the battlefield, then shuffle." }] }""";

    [Fact]
    public async Task AnAbilityWithASacrificeCostNamingTwoCreaturesSacrificesThemAndSearchesForACard()
    {
        var s = new Scenario();
        var herald = s.Game.SetupInLibrary(P0, Make("Night Herald", "Creature — Herald", "{2}{B}", "3/3", "", null));
        var source = s.Add(P0, Make("Hollow Sentry", "Creature — Sentry", "{1}", "2/2", "Sacrifice a creature named Ember Hound, a creature named Ash Crow, and this creature: Search your library for a card named Night Herald, put that card onto the battlefield, then shuffle.", NamedSacrificeScript));
        var hound = s.Add(P0, Creature("Ember Hound", 2, 2));
        var crow = s.Add(P0, Creature("Ash Crow", 1, 1));
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Activate(source));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(hound).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(crow).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(source).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(herald).Zone); // put onto the battlefield from the library
    }

    [Fact]
    public async Task AnAbilityWithASacrificeCostNamingTwoCreaturesIsNotOfferedWithoutTheSecondName()
    {
        var s = new Scenario();
        var source = s.Add(P0, Make("Hollow Sentry", "Creature — Sentry", "{1}", "2/2", "Sacrifice a creature named Ember Hound, a creature named Ash Crow, and this creature: Search your library for a card named Night Herald, put that card onto the battlefield, then shuffle.", NamedSacrificeScript));
        s.Add(P0, Creature("Ember Hound", 2, 2));
        bool offered = false;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == source);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.False(offered); // no creature named Ash Crow to sacrifice
        Assert.Equal(Zone.Battlefield, s.Card(source).Zone);
    }

    // ------------------------------------------------------------------ a training counter and a become effect that grants bushido

    [Fact]
    public async Task ATrainingCounterAndABecomeEffectMakeTheCreatureASamuraiWithBushidoThatLastsPastTheTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var stone = s.Add(P0, Make("Drill Stone", "Artifact", "{1}", null,
            "Sorcery speed. {1}, {T}: Put a training counter on target creature. That creature becomes a Samurai with bushido 1 for the rest of the game.",
            """{ "abilities": [{ "cost": "{1}, {T}", "sorcery": true, "targets": ["creature"], "effects": [{ "counters": 1, "what": "target", "kind": "training" }, { "become": "target", "permanent": true, "addSubtypes": ["Samurai"], "abilities": [{ "trigger": "blocks", "effects": [{ "pump": [1, 1], "what": "self" }], "text": "Bushido 1" }, { "trigger": "becomesBlocked", "effects": [{ "pump": [1, 1], "what": "self" }], "text": "Bushido 1" }] }], "text": "Sorcery speed. {1}, {T}: Put a training counter on target creature. That creature becomes a Samurai with bushido 1 for the rest of the game." }] }"""));
        var trainee = s.Add(P0, Creature("Trainee", 2, 2));
        var bear = s.Add(P1, Creature("Stout Bear", 1, 3));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(trainee) };
        s.Attacker.Act = (view, legal) => view.TurnNumber == 1 ? Steps(Activate(stone))(view, legal) : PassPriority.Instance;
        s.Attacker.Attack = (view, attackers, defenders) => view.TurnNumber == 3
            ? attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList()
            : Array.Empty<AttackDeclaration>();
        s.Defender.Block = (_, blockers, attackers) => blockers.Where(b => b == bear).Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        await s.RunUntilTurn(4);

        Assert.Equal(1, s.Card(trainee).CounterCount(CounterKind.Training));
        Assert.True(s.Card(trainee).HasSubtype("Samurai")); // still a Samurai on a later turn
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // blocked: +1/+1 that turn, so 3 damage kills the 1/3
        Assert.Equal(Zone.Battlefield, s.Card(trainee).Zone);
        Assert.Equal(2, s.Card(trainee).Power); // the +1/+1 ended with the turn
    }

    // ------------------------------------------------------------------ counters that remain outside the battlefield

    private const string LedgerSmiteScript = """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }""";

    [Fact]
    public async Task ACreatureThatKeepsItsCountersKeepsThemInTheGraveyardAndOnTheBattlefieldButNotInHand()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var bear = s.Add(P0, Make("Ledger Bear", "Creature — Bear", "{1}{G}", "2/2", "This creature keeps its +1/+1 counters except when it moves to a hand or library.", """{ "countersRemainExceptHandOrLibrary": true }"""));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        var smite = s.InHand(P0, Make("Ledger Smite", "Sorcery", "{1}", null, "Destroy target creature.", LedgerSmiteScript));
        var revive = s.InHand(P0, Make("Ledger Revive", "Sorcery", "{1}", null, "Return target creature card from your graveyard to the battlefield.",
            """{ "spell": { "targets": [{ "kind": "graveyardCard", "filter": { "types": ["creature"] } }], "effects": [{ "reanimate": "target" }] } }"""));
        var bounce = s.InHand(P0, Make("Ledger Bounce", "Sorcery", "{1}", null, "Return target creature to its owner's hand.", """{ "spell": { "targets": ["creature"], "effects": [{ "bounce": "target" }] } }"""));
        int graveyardCounters = -1, battlefieldCounters = -1, handCounters = -1;
        s.Attacker.Discard = (view, count) => view.Self.Hand.Where(c => c.Id != bear).TakeLast(count).Select(c => c.Id).ToList(); // keeps the creature in hand
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) =>
        {
            if (s.Card(bear).Zone == Zone.Battlefield && s.Card(smite).Zone == Zone.Hand) return Steps(Cast(smite))(view, legal);
            if (s.Card(bear).Zone == Zone.Graveyard)
            {
                graveyardCounters = s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne);
                return Steps(Cast(revive))(view, legal);
            }
            if (s.Card(bear).Zone == Zone.Battlefield && s.Card(bounce).Zone == Zone.Hand)
            {
                battlefieldCounters = s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne);
                return Steps(Cast(bounce))(view, legal);
            }
            if (s.Card(bear).Zone == Zone.Hand) handCounters = s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(2, graveyardCounters); // the counters stay in the graveyard
        Assert.Equal(2, battlefieldCounters); // and are there when it returns to the battlefield
        Assert.Equal(0, handCounters); // moving to hand removes them
        Assert.Equal(Zone.Hand, s.Card(bear).Zone);
    }

    [Fact]
    public async Task ACreatureWithoutTheCountersKeyLosesItsCountersInTheGraveyard()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Plain Bear", 2, 2));
        s.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 2;
        var smite = s.InHand(P0, Make("Ledger Smite", "Sorcery", "{1}", null, "Destroy target creature.", LedgerSmiteScript));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(smite));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(0, s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)); // no counters remain outside the battlefield
    }

    // ------------------------------------------------------------------ can only attack alone (506.5)

    private const string LoneRiderScript = """{ "abilities": [{ "static": { "affects": "self", "keywords": ["Can only attack alone"] } }] }""";

    [Fact]
    public async Task ACreatureThatCanOnlyAttackAloneIsLegalAloneAndRejectedWithAnotherAttacker()
    {
        var s = new Scenario();
        var rider = s.Add(P0, Make("Solitary Outrider", "Creature — Knight", "{1}", "2/2", "Can only attack alone.", LoneRiderScript));
        var hound = s.Add(P0, Vanilla("Hunting Hound", "{1}", "Hound", 2, 2));
        AttackRequest? request = null;
        s.Attacker.Attack = (view, _, _) => { request = view.AttackRequest; return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn();

        Assert.NotNull(request);
        Assert.False(request!.IsLegal(new[] { new AttackDeclaration(rider, P1), new AttackDeclaration(hound, P1) }, out var reason));
        Assert.Contains("That creature can only attack alone.", reason);
        Assert.True(request.IsLegal(new[] { new AttackDeclaration(rider, P1) }, out _));
        Assert.True(request.IsLegal(new[] { new AttackDeclaration(hound, P1) }, out _));
    }

    [Fact]
    public async Task AnAttackWithACanOnlyAttackAloneCreatureAndAnotherAttackerIsRejected()
    {
        var s = new Scenario();
        s.Add(P0, Make("Solitary Outrider", "Creature — Knight", "{1}", "2/2", "Can only attack alone.", LoneRiderScript));
        s.Add(P0, Vanilla("Hunting Hound", "{1}", "Hound", 2, 2));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        var error = await Assert.ThrowsAsync<InvalidDecisionException>(() => s.RunUntilTurn());
        Assert.Contains("alone", error.Message);
    }

    [Fact]
    public async Task ACreatureThatCanOnlyAttackAloneDealsItsDamageWhenItAttacksAlone()
    {
        var s = new Scenario();
        var rider = s.Add(P0, Make("Solitary Outrider", "Creature — Knight", "{1}", "2/2", "Can only attack alone.", LoneRiderScript));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == rider).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task OtherCreaturesCanAttackTogetherWithoutACanOnlyAttackAloneCreature()
    {
        var s = new Scenario();
        var rider = s.Add(P0, Make("Solitary Outrider", "Creature — Knight", "{1}", "2/2", "Can only attack alone.", LoneRiderScript));
        s.Add(P0, Vanilla("Hunting Hound", "{1}", "Hound", 2, 2));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a != rider).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
        Assert.Equal(Zone.Battlefield, s.Card(rider).Zone);
    }

    // ------------------------------------------------------------------ an attack trigger for an attacker that is not blocked

    private const string LancerScript = """{ "abilities": [{ "static": { "affects": "self", "keywords": ["First strike", "Deathtouch"] } }, { "trigger": "attacksPlayerUnblocked", "effects": [{ "lifeBecomes": 1, "who": "triggeredPlayer" }, { "assignsNoCombatDamageThisCombat": true }], "text": "Whenever this creature attacks a player and isn't blocked, that player's life total becomes 1 and this creature assigns no combat damage this combat." }] }""";

    [Fact]
    public async Task AnUnblockedAttackerSetsTheDefendingPlayersLifeToOneAndDealsNoCombatDamage()
    {
        var s = new Scenario();
        var lancer = s.Add(P0, Make("Hollow Lancer", "Creature — Knight", "{2}", "1/4", "First strike, deathtouch. Whenever this creature attacks a player and isn't blocked, that player's life total becomes 1 and this creature assigns no combat damage this combat.", LancerScript));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.Equal(1, s.Game.State.GetPlayer(P1).Life); // not 0: no combat damage is assigned
        Assert.Equal(Zone.Battlefield, s.Card(lancer).Zone);
    }

    [Fact]
    public async Task ABlockedAttackerDoesNotSetTheLifeTotalAndItsDeathtouchDamageStillKillsTheBlocker()
    {
        var s = new Scenario();
        var lancer = s.Add(P0, Make("Hollow Lancer", "Creature — Knight", "{2}", "1/4", "First strike, deathtouch. Whenever this creature attacks a player and isn't blocked, that player's life total becomes 1 and this creature assigns no combat damage this combat.", LancerScript));
        var bear = s.Add(P1, Creature("Stout Bear", 2, 3));
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        s.Defender.Block = (_, blockers, attackers) => blockers.Where(b => b == bear).Select(b => new BlockDeclaration(b, attackers[0])).ToList();
        await s.RunUntilTurn();

        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life); // the trigger didn't fire, so the life total is unchanged
        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // first strike deathtouch damage kills the blocker
        Assert.Equal(Zone.Battlefield, s.Card(lancer).Zone);
    }

    // ------------------------------------------------------------------ an extra loyalty activation for each planeswalker from an artifact

    private const string SageScript = """{ "abilities": [{ "cost": "+1", "effects": [{ "gainLife": 1 }], "text": "+1: You gain 1 life." }] }""";

    private const string LoopEngineScript = """{ "abilities": [{ "cost": "{4}, {T}", "effects": [{ "extraLoyaltyActivationEachPlaneswalker": true }], "text": "{4}, {T}: Each planeswalker you control can activate one more loyalty ability this turn." }] }""";

    /// <summary>How many times the source's ability has resolved (its cost paid and its effects done).</summary>
    private static int Resolutions(Scenario s, CardId source) => s.Game.Log.OfType<AbilityResolved>().Count(e => e.Source == source);

    /// <summary>How many times the source's ability has been activated.</summary>
    private static int Activations(Scenario s, CardId source) => s.Game.Log.OfType<AbilityActivated>().Count(e => e.Source == source);

    [Fact]
    public async Task AnArtifactAbilityGivesEachPlaneswalkerOneMoreLoyaltyActivationThisTurn()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        var walker = s.Add(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{3}", null, "+1: You gain 1 life.", SageScript));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        var engine = s.Add(P0, Make("Loop Engine", "Artifact", "{2}", null, "{4}, {T}: Each planeswalker you control can activate one more loyalty ability this turn.", LoopEngineScript));
        bool offeredAfterFirst = false, offeredAfterEngine = false, offeredThird = false;
        s.Attacker.Act = (view, legal) =>
        {
            bool offered = Activate(walker)(legal) is not null;
            if (Resolutions(s, walker) == 0) return Steps(Activate(walker))(view, legal); // its normal activation
            if (Resolutions(s, engine) == 0 && Activations(s, engine) == 0)
            {
                offeredAfterFirst = offered; // the walker's loyalty ability is spent now
                return Steps(Activate(engine))(view, legal);
            }
            if (Resolutions(s, engine) == 0) return PassPriority.Instance;
            if (Activations(s, walker) == 1)
            {
                offeredAfterEngine = offered; // offered again because of the artifact
                return Steps(Activate(walker))(view, legal);
            }
            offeredThird |= offered;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.False(offeredAfterFirst);
        Assert.True(offeredAfterEngine);
        Assert.False(offeredThird); // only the one extra activation
        Assert.Equal(4, s.Card(walker).CounterCount(CounterKind.Loyalty)); // 2, then +1 twice
    }

    [Fact]
    public async Task APlaneswalkerThatEntersAfterTheArtifactAbilityResolvedGetsOnlyItsNormalActivation()
    {
        var s = new Scenario();
        s.Lands(P0, 6);
        var engine = s.Add(P0, Make("Loop Engine", "Artifact", "{2}", null, "{4}, {T}: Each planeswalker you control can activate one more loyalty ability this turn.", LoopEngineScript));
        var walker = s.InHand(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{2}", null, "+1: You gain 1 life.", SageScript));
        bool offeredAgain = false;
        s.Attacker.Act = (view, legal) =>
        {
            if (Resolutions(s, engine) == 0) return Steps(Activate(engine))(view, legal);
            if (Activations(s, walker) == 0) return Steps(Cast(walker), Activate(walker))(view, legal);
            offeredAgain |= Activate(walker)(legal) is not null;
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        await s.RunUntilTurn();

        Assert.False(offeredAgain); // its normal activation only
        Assert.Equal(3, s.Card(walker).CounterCount(CounterKind.Loyalty)); // 2, then +1 once
    }

    // ------------------------------------------------------------------ an end step loss of life when no loyalty ability was activated

    private const string DrainLedgerScript = """{ "abilities": [{ "trigger": "endStep", "if": { "not": "activatedLoyaltyAbilityThisTurn" }, "effects": [{ "loseLife": 2 }], "text": "At the beginning of your end step, if you haven't activated a loyalty ability this turn, you lose 2 life." }] }""";

    [Fact]
    public async Task AControllerLosesLifeAtTheEndStepWhenNoLoyaltyAbilityWasActivated()
    {
        var s = new Scenario();
        s.Add(P0, Make("Drain Ledger", "Enchantment", "{1}", null, "At the beginning of your end step, if you haven't activated a loyalty ability this turn, you lose 2 life.", DrainLedgerScript));
        await s.RunUntilTurn();

        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life);
    }

    [Fact]
    public async Task AControllerKeepsTheirLifeWhenALoyaltyAbilityWasActivatedThisTurn()
    {
        var s = new Scenario();
        var walker = s.Add(P0, Make("Ember Sage", "Legendary Planeswalker — Sage", "{3}", null, "+1: You gain 1 life.", SageScript));
        s.Card(walker).Counters[CounterKind.Loyalty] = 2;
        s.Add(P0, Make("Drain Ledger", "Enchantment", "{1}", null, "At the beginning of your end step, if you haven't activated a loyalty ability this turn, you lose 2 life.", DrainLedgerScript));
        s.Attacker.Act = Steps(Activate(walker));
        await s.RunUntilTurn();

        Assert.Equal(3, s.Card(walker).CounterCount(CounterKind.Loyalty)); // the loyalty ability was activated
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // gained 1 from the +1, and no 2 life lost at the end step
    }

    // ------------------------------------------------------------------ an enchantment that exiles each spell cast and offers copies of the exiled cards

    private const string GallerySentinelScript = """{ "abilities": [{ "trigger": "anyPlayerCastsSpell", "filter": { "types": ["instant", "sorcery"], "token": false }, "effects": [{ "exileSpell": "triggered", "linked": true }, { "eachPlayer": [{ "castCopiesOfExiledFree": "exiledWithThis" }], "who": "triggeredPlayer" }], "text": "Whenever a player casts an instant or sorcery spell, exile that spell instead of putting it into a graveyard. Then that player may cast a copy of each card exiled with this enchantment without paying its mana cost." }] }""";

    private const string QuarrelSparkScript = """{ "spell": { "targets": ["player"], "effects": [{ "damage": 2, "to": "target" }], "text": "This spell deals 2 damage to target player." } }""";

    [Fact]
    public async Task ASpellCastWhileTheEnchantmentIsOutIsExiledAndItsCopyIsOfferedFreeToItsCaster()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Gallery Sentinel", "Enchantment", "{2}", null, "Whenever a player casts an instant or sorcery spell, exile that spell instead of putting it into a graveyard. Then that player may cast a copy of each card exiled with this enchantment without paying its mana cost.", GallerySentinelScript));
        var spark = s.InHand(P0, Make("Quarrel Spark", "Instant", "{R}", null, "This spell deals 2 damage to target player.", QuarrelSparkScript));
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) =>
        {
            offered = request.Options.Select(o => o.Id).ToList();
            return request.Options.Take(1).Select(o => o.Id).ToList(); // cast the copy of the one card offered
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(spark));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(spark).Zone); // exiled instead of going to the graveyard
        Assert.NotNull(offered);
        Assert.Equal(new[] { spark }, offered!);
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the copy dealt the damage once; the original never resolved
    }

    [Fact]
    public async Task EachSpellExiledWithTheEnchantmentOffersItsCopyWhenAnotherSpellIsCast()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        s.Add(P0, Make("Gallery Sentinel", "Enchantment", "{2}", null, "Whenever a player casts an instant or sorcery spell, exile that spell instead of putting it into a graveyard. Then that player may cast a copy of each card exiled with this enchantment without paying its mana cost.", GallerySentinelScript));
        var spark = Make("Quarrel Spark", "Instant", "{R}", null, "This spell deals 2 damage to target player.", QuarrelSparkScript);
        var first = s.InHand(P0, spark);
        var second = s.InHand(P0, spark);
        var offers = new List<IReadOnlyList<CardId>>();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) =>
        {
            var ids = request.Options.Select(o => o.Id).ToList();
            offers.Add(ids);
            return ids.Take(1).ToList();
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => s.Game.State.Stack.Count > 0 ? PassPriority.Instance : Steps(Cast(first), Cast(second))(view, legal);
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(first).Zone);
        Assert.Equal(Zone.Exile, s.Card(second).Zone);
        Assert.Equal(3, offers.Count); // the first cast offers one copy; the second cast offers both exiled cards, then the one left
        Assert.Equal(2, offers[1].Count);
        Assert.Contains(first, offers[1]);
        Assert.Contains(second, offers[1]);
        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life); // three copies of 2 damage each
    }

    [Fact]
    public async Task ACopyCastFromTheEnchantmentDoesNotTriggerItAgain()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, Make("Gallery Sentinel", "Enchantment", "{2}", null, "Whenever a player casts an instant or sorcery spell, exile that spell instead of putting it into a graveyard. Then that player may cast a copy of each card exiled with this enchantment without paying its mana cost.", GallerySentinelScript));
        var spark = s.InHand(P0, Make("Quarrel Spark", "Instant", "{R}", null, "This spell deals 2 damage to target player.", QuarrelSparkScript));
        var offers = new List<IReadOnlyList<CardId>>();
        s.Attacker.Targets = (_, _) => new[] { Target.Of(P1) };
        s.Attacker.Choose = (_, request) =>
        {
            var ids = request.Options.Select(o => o.Id).ToList();
            offers.Add(ids);
            return ids.Take(1).ToList();
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(spark));
        await s.RunUntilTurn();

        Assert.Single(offers); // the copy is a token, so casting it offers nothing
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // one copy resolved, no second cast
    }

    [Fact]
    public async Task AnOpponentWhoCastsASpellIsOfferedTheCopiesNotTheEnchantmentsController()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        s.Add(P0, Make("Gallery Sentinel", "Enchantment", "{2}", null, "Whenever a player casts an instant or sorcery spell, exile that spell instead of putting it into a graveyard. Then that player may cast a copy of each card exiled with this enchantment without paying its mana cost.", GallerySentinelScript));
        var spark = s.InHand(P1, Make("Quarrel Spark", "Instant", "{R}", null, "This spell deals 2 damage to target player.", QuarrelSparkScript));
        s.Defender.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Defender.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        s.Defender.Act = Steps(Cast(spark));
        await s.RunUntilTurn(3);

        Assert.Null(s.Attacker.LastChoice); // the enchantment's controller isn't offered anything
        Assert.NotNull(s.Defender.LastChoice); // the caster is offered the copy
        Assert.Equal(18, s.Game.State.GetPlayer(P0).Life); // the copy cast by the opponent dealt the damage
    }

    // ------------------------------------------------------------------ an artifact that exiles cards from each library and lets a spell's caster cast another of them

    private const string CommonReservoirScript = """{ "abilities": [{ "trigger": "enters", "effects": [{ "exileTop": 3, "who": "everyone", "linked": true }], "text": "When this artifact enters, each player exiles the top three cards of their library." }, { "trigger": "anyPlayerCastsSpell", "filter": { "castFromHand": true }, "effects": [{ "exileSpell": "triggered", "linked": true }, { "eachPlayer": [{ "castOneExiledWithThisFree": true, "otherThanExiledThisWay": true }], "who": "triggeredPlayer" }], "text": "Whenever a player casts a spell from their hand, exile that spell. Then that player may cast one of the other cards exiled with this artifact without paying its mana cost." }] }""";

    private const string GainOneScript = """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""";

    private const string GainThreeScript = """{ "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }""";

    private const string ReservoirText = "When this artifact enters, each player exiles the top three cards of their library. Whenever a player casts a spell from their hand, exile that spell. Then that player may cast one of the other cards exiled with this artifact without paying its mana cost.";

    [Fact]
    public async Task EachPlayerHasThreeCardsExiledWithTheArtifactWhenItEnters()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var reservoir = s.InHand(P0, Make("Common Reservoir", "Artifact", "{1}", null, ReservoirText, CommonReservoirScript));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(reservoir));
        await s.RunUntilTurn();

        Assert.Equal(3, s.Game.State.GetPlayer(P0).Exile.Count);
        Assert.Equal(3, s.Game.State.GetPlayer(P1).Exile.Count);
    }

    [Fact]
    public async Task ACardCastFromHandIsExiledAndItsCasterMayCastAnotherExiledCardFreeButNotThatOne()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var reservoir = s.InHand(P0, Make("Common Reservoir", "Artifact", "{1}", null, ReservoirText, CommonReservoirScript));
        var sorcery = s.InHand(P0, Make("Tidy Reckoning", "Sorcery", "{R}", null, "You gain 3 life.", GainThreeScript));
        var pulse = s.Game.SetupInLibrary(P0, Make("Hollow Pulse", "Instant", "{R}", null, "You gain 1 life.", GainOneScript));
        var whisper = s.Game.SetupInLibrary(P0, Make("Dim Whisper", "Instant", "{R}", null, "You gain 1 life.", GainOneScript));
        var glimmer = s.Game.SetupInLibrary(P0, Make("Cinder Glimmer", "Instant", "{R}", null, "You gain 1 life.", GainOneScript));
        bool stacked = false;
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Choose = (_, request) =>
        {
            offered = request.Options.Select(o => o.Id).ToList();
            return request.Options.Take(1).Select(o => o.Id).ToList();
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, pulse, whisper, glimmer); } // the three instants are the top of the library: exiled by the artifact
            return Cast(reservoir)(legal) ?? Cast(sorcery)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(sorcery).Zone); // exiled, so it never resolved
        Assert.NotNull(offered);
        Assert.Equal(3, offered!.Count);
        Assert.Contains(pulse, offered);
        Assert.Contains(whisper, offered);
        Assert.Contains(glimmer, offered);
        Assert.DoesNotContain(sorcery, offered); // the spell just exiled is not one of the other cards
        Assert.Equal(Zone.Graveyard, s.Card(offered[0]).Zone); // the instant cast free resolved
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // one instant's 1 life; the sorcery's 3 life never happened
    }

    // ------------------------------------------------------------------ an artifact that reveals the top ten cards and puts one card of each color pair into hand

    private const string PrismCacheScript = """{ "abilities": [{ "trigger": "enters", "effects": [{ "revealOnePerColorPair": 10 }], "text": "When this artifact enters, reveal the top ten cards of your library. For each pair of colors, you may put a card of exactly those two colors from among them into your hand. Put the rest on the bottom of your library in a random order." }] }""";

    [Fact]
    public async Task ARevealOnePerColorPairPutsOneCardOfEachPairIntoHandAndTheRestOnTheBottom()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var cache = s.InHand(P0, Make("Prism Cache", "Artifact", "{1}", null, "When this artifact enters, reveal the top ten cards of your library. For each pair of colors, you may put a card of exactly those two colors from among them into your hand. Put the rest on the bottom of your library in a random order.", PrismCacheScript));
        var dusk = s.Game.SetupInLibrary(P0, Make("Dusk Herald", "Creature — Bird", "{W}{U}", "1/1", "", null));
        var dawn = s.Game.SetupInLibrary(P0, Make("Dawn Herald", "Creature — Bird", "{W}{U}", "1/1", "", null));
        var thief = s.Game.SetupInLibrary(P0, Make("Tidewatch Thief", "Creature — Rogue", "{U}{B}", "2/1", "", null));
        var sentry = s.Game.SetupInLibrary(P0, Make("Ember Sentry", "Creature — Soldier", "{R}", "1/1", "", null));
        var warden = s.Game.SetupInLibrary(P0, Make("Triad Warden", "Creature — Soldier", "{W}{U}{B}", "2/2", "", null));
        bool stacked = false;
        var offers = new List<IReadOnlyList<CardId>>();
        s.Attacker.Choose = (_, request) =>
        {
            var ids = request.Options.Select(o => o.Id).ToList();
            offers.Add(ids);
            return ids.Take(1).ToList();
        };
        s.Attacker.Discard = (view, count) => view.Self.Hand.Take(count).Select(c => c.Id).ToList(); // cleanup discards down to seven: keep the cards put into hand
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (!stacked) { stacked = true; s.Restack(P0, dusk, dawn, thief, sentry, warden); } // the five cards are the top of the library
            return Cast(cache)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        var player = s.Game.State.GetPlayer(P0);
        Assert.Equal(2, offers.Count); // one choice for the white and blue pair (two cards), one for the blue and black pair (one card)
        Assert.Equal(2, offers[0].Count);
        Assert.Contains(dusk, offers[0]);
        Assert.Contains(dawn, offers[0]);
        Assert.Equal(new[] { thief }, offers[1]);
        Assert.Contains(dusk, player.Hand); // the white and blue card chosen
        Assert.Contains(thief, player.Hand); // the blue and black card, taken without a real choice
        Assert.DoesNotContain(dawn, player.Hand);
        Assert.DoesNotContain(sentry, player.Hand); // one color: no pair
        Assert.DoesNotContain(warden, player.Hand); // three colors: no pair
        Assert.Contains(dawn, player.Library.TakeLast(8)); // the rest go to the bottom
        Assert.Contains(sentry, player.Library.TakeLast(8));
        Assert.Contains(warden, player.Library.TakeLast(8));
    }

    // ------------------------------------------------------------------ a spell that exiles another spell with X delay counters and casts it when the last counter is removed

    private const string StillwaterHoldScript = """{ "minX": 1, "spell": { "targets": [{ "kind": "spell" }],"effects": [{ "exileSpell": "target", "delayCounters": "X" }], "text": "Exile target spell with X delay counters on it. At the beginning of each upkeep of that spell's controller, remove a delay counter from it. When the last one is removed, that player puts it onto the stack." } }""";

    private const string EmberDrainScript = """{ "spell": { "targets": ["player"], "effects": [{ "loseLife": 3, "who": "target" }], "text": "Target player loses 3 life." } }""";

    [Fact]
    public async Task ASpellExiledWithDelayCountersGoesOntoTheStackWhenItsLastCounterIsRemovedAtItsOwnersUpkeep()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var hold = s.InHand(P0, Make("Stillwater Hold", "Instant", "{X}{R}", null, "Exile target spell with X delay counters on it. At the beginning of each upkeep of that spell's controller, remove a delay counter from it. When the last one is removed, that player puts it onto the stack.", StillwaterHoldScript));
        s.Lands(P1, 1);
        var drain = s.InHand(P1, Make("Ember Drain", "Instant", "{R}", null, "Target player loses 3 life.", EmberDrainScript));
        int minX = -1;
        bool responded = false;
        int midCounters = -1;
        Zone? midZone = null;
        s.Game.EventRaised += e => { if (e is Events.TurnBegan { TurnNumber: 5 }) { midCounters = s.Card(drain).CounterCount(CounterKind.Delay); midZone = s.Card(drain).Zone; } };
        s.Attacker.Number = (_, request) => { minX = request.Min; return 2; }; // X = 2, and the lowest X offered is 1
        s.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == drain) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (responded || !s.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == drain)) return PassPriority.Instance;
            responded = true;
            return Cast(hold)(legal) ?? PassPriority.Instance;
        };
        s.Defender.Targets = (_, _) => new[] { Target.Of(P0) };
        s.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Steps(Cast(drain))(view, legal) : PassPriority.Instance; // cast on its own turn
        await s.RunUntilTurn(7);

        Assert.Equal(1, minX); // X can't be 0
        Assert.Equal(1, midCounters); // the upkeep of turn 4 removed one of the two counters
        Assert.Equal(Zone.Exile, midZone); // and the card stayed exiled
        Assert.Equal(17, s.Game.State.GetPlayer(P0).Life); // the upkeep of turn 6 put the spell onto the stack, and it resolved with its original target
        Assert.Equal(Zone.Graveyard, s.Card(drain).Zone); // then it went to its owner's graveyard
    }

    // ------------------------------------------------------------------ soulbond: a pair of creatures both have deathtouch while they are paired

    private const string SilentRendScript = """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }""";

    private const string TetheredAdeptScript = """{ "abilities": [{ "static": { "affects": "selfAndPaired", "keywords": ["Deathtouch"] }, "text": "As long as this creature is paired with another creature, both creatures have deathtouch." }] }""";

    [Fact]
    public async Task ASoulbondCreatureEnteringPairsWithTheCreatureChosenAndBothHaveDeathtouch()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Marsh Sentinel", 2, 2));
        var adept = s.InHand(P0, Make("Tethered Adept", "Creature — Human Wizard", "{1}", "2/2",
            "Soulbond\nAs long as this creature is paired with another creature, both creatures have deathtouch.", TetheredAdeptScript, "Soulbond"));
        IReadOnlyList<CardId>? offered = null;
        s.Attacker.Choose = (_, request) =>
        {
            offered = request.Options.Select(o => o.Id).ToList();
            return new[] { bear };
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(adept));
        await s.RunUntilTurn();

        Assert.NotNull(offered);
        Assert.Equal(new[] { bear }, offered!); // the only other unpaired creature is offered
        Assert.Equal(bear, s.Card(adept).PairedWith!.Value.Card);
        Assert.Equal(adept, s.Card(bear).PairedWith!.Value.Card);
        Assert.True(s.Card(adept).Has(Keyword.Deathtouch));
        Assert.True(s.Card(bear).Has(Keyword.Deathtouch));
    }

    [Fact]
    public async Task ASoulbondCreatureEnteringPairsWithNoneWhenNoCreatureIsChosen()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var bear = s.Add(P0, Creature("Marsh Sentinel", 2, 2));
        var adept = s.InHand(P0, Make("Tethered Adept", "Creature — Human Wizard", "{1}", "2/2",
            "Soulbond\nAs long as this creature is paired with another creature, both creatures have deathtouch.", TetheredAdeptScript, "Soulbond"));
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>();
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(adept));
        await s.RunUntilTurn();

        Assert.Null(s.Card(adept).PairedWith);
        Assert.Null(s.Card(bear).PairedWith);
        Assert.False(s.Card(adept).Has(Keyword.Deathtouch));
        Assert.False(s.Card(bear).Has(Keyword.Deathtouch));
    }

    [Fact]
    public async Task ASoulbondCreatureAloneIsAskedToPairWithTheNextCreatureThatEnters()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var adept = s.Add(P0, Make("Tethered Adept", "Creature — Human Wizard", "{1}", "2/2",
            "Soulbond\nAs long as this creature is paired with another creature, both creatures have deathtouch.", TetheredAdeptScript, "Soulbond"));
        var fen = s.InHand(P0, Vanilla("Fen Acolyte", "{1}", "Human", 1, 1));
        var questions = new List<string>();
        s.Attacker.YesNo = (_, request) => { questions.Add(request.Prompt); return true; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(fen));
        await s.RunUntilTurn();

        Assert.Single(questions);
        Assert.StartsWith("Pair ", questions[0]);
        Assert.Equal(fen, s.Card(adept).PairedWith!.Value.Card);
        Assert.Equal(adept, s.Card(fen).PairedWith!.Value.Card);
        Assert.True(s.Card(adept).Has(Keyword.Deathtouch));
        Assert.True(s.Card(fen).Has(Keyword.Deathtouch));
    }

    [Fact]
    public async Task APairedSoulbondCreatureLosesDeathtouchWhenItsPartnerDiesAndMayPairAgain()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        var bear = s.Add(P0, Creature("Marsh Sentinel", 2, 2));
        var adept = s.InHand(P0, Make("Tethered Adept", "Creature — Human Wizard", "{1}", "2/2",
            "Soulbond\nAs long as this creature is paired with another creature, both creatures have deathtouch.", TetheredAdeptScript, "Soulbond"));
        var rend = s.InHand(P0, Make("Silent Rend", "Sorcery", "{R}", null, "Destroy target creature.", SilentRendScript));
        var fen = s.InHand(P0, Vanilla("Fen Acolyte", "{1}", "Human", 1, 1));
        s.Attacker.Choose = (_, _) => new[] { bear };
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        int questions = 0;
        bool midChecked = false, midPaired = true, midDeathtouch = true;
        s.Attacker.YesNo = (_, _) => { questions++; return true; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(adept)(legal) is { } cast) return cast;
            if (Cast(rend)(legal) is { } kill) return kill;
            if (!midChecked && s.Card(bear).Zone == Zone.Graveyard) // the partner is gone: the soulbond creature is unpaired again
            {
                midChecked = true;
                midPaired = s.Card(adept).PairedWith is not null;
                midDeathtouch = s.Card(adept).Has(Keyword.Deathtouch);
            }
            return Cast(fen)(legal) ?? PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(midChecked);
        Assert.False(midPaired);
        Assert.False(midDeathtouch);
        Assert.Equal(1, questions); // the creature that entered after the partner died was asked whether to pair
        Assert.Equal(fen, s.Card(adept).PairedWith!.Value.Card);
        Assert.Equal(adept, s.Card(fen).PairedWith!.Value.Card);
        Assert.True(s.Card(adept).Has(Keyword.Deathtouch));
    }

    [Fact]
    public async Task ASoulbondCreatureAlreadyPairedIsNotAskedAboutAThirdCreatureThatEnters()
    {
        var s = new Scenario();
        s.Lands(P0, 2);
        var bear = s.Add(P0, Creature("Marsh Sentinel", 2, 2));
        var adept = s.InHand(P0, Make("Tethered Adept", "Creature — Human Wizard", "{1}", "2/2",
            "Soulbond\nAs long as this creature is paired with another creature, both creatures have deathtouch.", TetheredAdeptScript, "Soulbond"));
        var reed = s.InHand(P0, Vanilla("Reed Walker", "{1}", "Human", 1, 1));
        int questions = 0;
        s.Attacker.Choose = (_, _) => new[] { bear };
        s.Attacker.YesNo = (_, _) => { questions++; return true; };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(adept), Cast(reed));
        await s.RunUntilTurn();

        Assert.Equal(0, questions); // both creatures are paired, so the third one is not offered a pair
        Assert.Equal(bear, s.Card(adept).PairedWith!.Value.Card);
        Assert.Null(s.Card(reed).PairedWith);
        Assert.False(s.Card(reed).Has(Keyword.Deathtouch));
    }

    // ------------------------------------------------------------------ haunt: a card exiled onto a creature whose death triggers the card's ability

    private const string PaleRevenantScript = """{ "abilities": [{ "trigger": "hauntedCreatureDies", "effects": [{ "loseLife": 2, "who": "opponents" }], "text": "When the creature it haunts dies, each opponent loses 2 life." }] }""";

    private const string TidalRecallScript = """{ "spell": { "targets": ["creature"], "effects": [{ "bounce": "target" }], "text": "Return target creature to its owner's hand." } }""";

    [Fact]
    public async Task AHauntCreatureThatDiesIsExiledHauntingTheChosenCreatureAndTheHauntedCreatureDyingTriggersIt()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var revenant = s.Add(P0, Make("Pale Revenant", "Creature — Spirit", "{1}", "2/2",
            "Haunt\nWhen the creature it haunts dies, each opponent loses 2 life.", PaleRevenantScript, "Haunt"));
        var wolf = s.Add(P1, Creature("Dune Wolf", 2, 2));
        var rend = Make("Silent Rend", "Sorcery", "{R}", null, "Destroy target creature.", SilentRendScript);
        var first = s.InHand(P1, rend);
        var second = s.InHand(P0, rend);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(wolf) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber == 3 ? Steps(Cast(second))(view, legal) : PassPriority.Instance;
        s.Defender.Targets = (_, _) => new[] { Target.Of(revenant) };
        s.Defender.Act = Steps(Cast(first));
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Exile, s.Card(revenant).Zone); // exiled when it died, instead of staying in the graveyard
        Assert.Equal(wolf, s.Card(revenant).Haunting!.Value.Card);
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone); // the haunted creature died on the third turn
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the exiled card's ability made the opponent lose 2 life
    }

    [Fact]
    public async Task AHauntedCreatureThatLeavesByBounceDoesNotTriggerTheExiledCardEvenWhenCastAgainAndKilled()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var revenant = s.Add(P0, Make("Pale Revenant", "Creature — Spirit", "{1}", "2/2",
            "Haunt\nWhen the creature it haunts dies, each opponent loses 2 life.", PaleRevenantScript, "Haunt"));
        var wolf = s.Add(P1, Creature("Dune Wolf", 2, 2));
        var rend = Make("Silent Rend", "Sorcery", "{R}", null, "Destroy target creature.", SilentRendScript);
        var first = s.InHand(P1, rend);
        var second = s.InHand(P0, rend);
        var recall = s.InHand(P0, Make("Tidal Recall", "Sorcery", "{1}", null, "Return target creature to its owner's hand.", TidalRecallScript));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(wolf) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (view, legal) => view.TurnNumber switch
        {
            3 => Steps(Cast(recall))(view, legal), // the haunted creature returns to its owner's hand
            5 => Steps(Cast(second))(view, legal), // the recast creature is a new object: nothing haunts it
            _ => PassPriority.Instance,
        };
        s.Defender.Targets = (_, _) => new[] { Target.Of(revenant) };
        s.Defender.Act = (view, legal) => view.TurnNumber switch
        {
            2 => Steps(Cast(first))(view, legal),
            4 => Steps(Cast(wolf))(view, legal), // the owner recasts the creature
            _ => PassPriority.Instance,
        };
        await s.RunUntilTurn(6);

        Assert.Equal(Zone.Exile, s.Card(revenant).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(wolf).Zone); // the recast creature died
        Assert.Equal(20, s.Game.State.GetPlayer(P1).Life); // no haunt ability: the first haunted creature only left the battlefield
    }

    [Fact]
    public async Task AHauntCreatureThatDiesWithNoCreatureOnTheBattlefieldStaysInTheGraveyard()
    {
        var s = new Scenario();
        s.Lands(P1, 1);
        var revenant = s.Add(P0, Make("Pale Revenant", "Creature — Spirit", "{1}", "2/2",
            "Haunt\nWhen the creature it haunts dies, each opponent loses 2 life.", PaleRevenantScript, "Haunt"));
        var rend = s.InHand(P1, Make("Silent Rend", "Sorcery", "{R}", null, "Destroy target creature.", SilentRendScript));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Defender.Targets = (_, _) => new[] { Target.Of(revenant) };
        s.Defender.Act = Steps(Cast(rend));
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(revenant).Zone); // the haunt trigger had no creature to target
        Assert.Null(s.Card(revenant).Haunting);
    }

    [Fact]
    public async Task AHauntInstantThatResolvesIsExiledHauntingTheChosenCreature()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var wolf = s.Add(P1, Creature("Dune Wolf", 2, 2));
        var vow = s.InHand(P0, Make("Shade Vow", "Instant", "{R}", null, "Haunt\nYou gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""", "Haunt"));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(wolf) };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = Steps(Cast(vow));
        await s.RunUntilTurn();

        Assert.Equal(Zone.Exile, s.Card(vow).Zone); // a haunt spell is exiled haunting a creature once it resolves
        Assert.Equal(wolf, s.Card(vow).Haunting!.Value.Card);
        Assert.Equal(Zone.Battlefield, s.Card(wolf).Zone);
        Assert.Equal(21, s.Game.State.GetPlayer(P0).Life); // the spell resolved first: its 1 life was gained
    }

    // ------------------------------------------------------------------ assist: another player pays part of the generic cost

    private const string TitheDrawScript = """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }""";

    /// <summary>Records the caster's library size when the spell is cast, so the draw can be counted after it resolves.</summary>
    private static PlayerAction WithLibraryCount(Scenario s, PlayerAction cast, ref int before)
    {
        before = s.Game.State.GetPlayer(P0).Library.Count;
        return cast;
    }

    [Fact]
    public async Task AnAssistSpellTapsEveryLandOfTheCasterWhenNoOneIsChosen()
    {
        var s = new Scenario();
        var lands = new List<CardId> { s.Add(P0, GenericCards.Island) };
        for (int i = 0; i < 5; i++) lands.Add(s.Add(P0, GenericCards.Mountain));
        var spell = s.InHand(P0, Make("Hollow Tithe", "Sorcery", "{5}{U}", null, "Assist\nDraw a card.", TitheDrawScript, "Assist"));
        var asked = new List<OptionRequest>();
        s.Attacker.Option = (_, request) => { if (request.Prompt.StartsWith("Assist:")) asked.Add(request); return 0; }; // "No one"
        var before = -1;
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) is { } cast ? WithLibraryCount(s, cast, ref before) : PassPriority.Instance;
        await s.RunUntilTurn();

        var request = Assert.Single(asked);
        Assert.StartsWith("Assist: choose a player", request.Prompt);
        Assert.Equal(new[] { "No one", "Defender" }, request.Options);
        Assert.All(lands, id => Assert.True(s.Card(id).Tapped)); // no helper: the caster pays all six
        Assert.Equal(before - 1, s.Game.State.GetPlayer(P0).Library.Count); // the spell resolved and drew a card
    }

    [Fact]
    public async Task AnAssistSpellLetsTheChosenPlayerPayItsNumberOfGenericManaFromTheirLands()
    {
        var s = new Scenario();
        var lands = new List<CardId> { s.Add(P0, GenericCards.Island) };
        for (int i = 0; i < 5; i++) lands.Add(s.Add(P0, GenericCards.Mountain));
        var rivalLands = new List<CardId>();
        for (int i = 0; i < 3; i++) rivalLands.Add(s.Add(P1, GenericCards.Mountain));
        var spell = s.InHand(P0, Make("Hollow Tithe", "Sorcery", "{5}{U}", null, "Assist\nDraw a card.", TitheDrawScript, "Assist"));
        var numbers = new List<NumberRequest>();
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Defender");
        s.Defender.Number = (_, request) => { numbers.Add(request); return 3; };
        s.Attacker.Act = Steps(Cast(spell));
        await s.RunUntilTurn();

        var request = Assert.Single(numbers);
        Assert.StartsWith("Assist: pay how much", request.Prompt);
        Assert.Equal(0, request.Min);
        Assert.Equal(3, request.Max); // the helper has three untapped lands
        var manaTapped = s.Game.Log.OfType<TappedForMana>().Select(e => e.Source).ToList(); // the helper's untap step may have untapped them since
        Assert.All(rivalLands, id => Assert.Contains(id, manaTapped));
        Assert.Equal(3, lands.Count(id => s.Card(id).Tapped)); // the caster pays the other three
        Assert.Contains(s.Game.Log.OfType<ChoiceMade>(), e => e.Choice == "Defender pays {3} of Hollow Tithe's cost");
    }

    [Fact]
    public async Task AnAssistSpellPaidNothingByTheChosenPlayerIsPaidByTheCasterAlone()
    {
        var s = new Scenario();
        var lands = new List<CardId> { s.Add(P0, GenericCards.Island) };
        for (int i = 0; i < 5; i++) lands.Add(s.Add(P0, GenericCards.Mountain));
        var rivalLands = new List<CardId>();
        for (int i = 0; i < 3; i++) rivalLands.Add(s.Add(P1, GenericCards.Mountain));
        var spell = s.InHand(P0, Make("Hollow Tithe", "Sorcery", "{5}{U}", null, "Assist\nDraw a card.", TitheDrawScript, "Assist"));
        s.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Defender");
        s.Defender.Number = (_, _) => 0;
        s.Attacker.Act = Steps(Cast(spell));
        await s.RunUntilTurn();

        Assert.All(lands, id => Assert.True(s.Card(id).Tapped)); // the chosen player paid 0, so the caster pays all six
        var manaTapped = s.Game.Log.OfType<TappedForMana>().Select(e => e.Source).ToList();
        Assert.DoesNotContain(rivalLands, id => manaTapped.Contains(id));
        Assert.DoesNotContain(s.Game.Log.OfType<ChoiceMade>(), e => e.Choice.Contains(" pays "));
    }

    [Fact]
    public async Task ASpellWithoutAssistNeverOffersAnAssistChoice()
    {
        var s = new Scenario();
        for (int i = 0; i < 6; i++) s.Add(P0, i == 0 ? GenericCards.Island : GenericCards.Mountain);
        var spell = s.InHand(P0, Make("Lone Tithe", "Sorcery", "{5}{U}", null, "Draw a card.", TitheDrawScript));
        var asked = new List<OptionRequest>();
        s.Attacker.Option = (_, request) => { if (request.Prompt.StartsWith("Assist:")) asked.Add(request); return 0; };
        var before = -1;
        s.Attacker.Act = (_, legal) => Cast(spell)(legal) is { } cast ? WithLibraryCount(s, cast, ref before) : PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Empty(asked); // no assist keyword: the caster is never asked to choose a helper
        Assert.Equal(before - 1, s.Game.State.GetPlayer(P0).Library.Count); // the spell still resolved and drew a card
    }

    // ------------------------------------------------------------------ players can't search libraries: a search that finds nothing, a cost to ignore the ban, and a creature cast while its owner searches

    [Fact]
    public async Task APlayersCantSearchLibrariesPermanentMakesASearchFindNothingButTheShuffleStillHappens()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Hushed Sphere", "Artifact", "{3}", null, "Players can't search libraries.",
            """{ "playersCantSearchLibraries": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        int libraryBefore = -1, logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            logBefore = s.Game.Log.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Equal(libraryBefore, s.Game.State.GetPlayer(P0).Library.Count); // nothing was found
        Assert.DoesNotContain(s.Game.Log.Skip(logBefore), e => e is CardMoved { From: Zone.Library, To: Zone.Hand });
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is ChoiceMade m && m.Choice.EndsWith("can't search libraries"));
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is LibraryShuffled { Player.Value: 0 }); // the "then shuffle" still happens
    }

    [Fact]
    public async Task AnOptionalSearchIsNotOfferedWhilePlayersCantSearchLibraries()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P1, Make("Hushed Sphere", "Artifact", "{3}", null, "Players can't search libraries.",
            """{ "playersCantSearchLibraries": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Quiet Scout", "Sorcery", "{1}", null, "You may search your library for a land card, put it into your hand.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand", "optional": true }], "text": "You may search your library for a land card, put it into your hand." } }"""));
        var prompts = new List<string>();
        s.Attacker.YesNo = (_, request) => { prompts.Add(request.Prompt); return true; };
        int libraryBefore = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.DoesNotContain("Search your library?", prompts); // a player who can't search isn't asked whether to
        Assert.Equal(libraryBefore, s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task APlayerWhoPaysTheIgnoreCostMaySearchWhileTheBanStandsForEveryoneElse()
    {
        var s = new Scenario();
        s.Lands(P0, 3); // {2} to ignore the ban, then {1} for the search
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList(); // the land found
        var idol = s.Add(P1, Make("Gatekeeper Idol", "Artifact", "{3}", null, "Players can't search libraries. Any player may pay {2} for that player to ignore this effect until end of turn.",
            """{ "playersCantSearchLibraries": true, "searchBanIgnoreCost": "{2}", "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        int libraryBefore = -1, logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore < 0 && legal.OfType<IgnoreSearchBan>().FirstOrDefault(a => a.Card == idol) is { } ignore) return ignore;
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            logBefore = s.Game.Log.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice.EndsWith("to ignore Gatekeeper Idol until end of turn"));
        Assert.DoesNotContain(s.Game.Log, e => e is ChoiceMade m && m.Choice.EndsWith("can't search libraries"));
        Assert.Equal(libraryBefore - 1, s.Game.State.GetPlayer(P0).Library.Count); // the land was found
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is CardMoved { From: Zone.Library, To: Zone.Hand });
    }

    [Fact]
    public async Task APlayerWhoDoesNotPayTheIgnoreCostFindsNothingWhileTheBanStands()
    {
        var s = new Scenario();
        s.Lands(P0, 3);
        s.Add(P1, Make("Gatekeeper Idol", "Artifact", "{3}", null, "Players can't search libraries. Any player may pay {2} for that player to ignore this effect until end of turn.",
            """{ "playersCantSearchLibraries": true, "searchBanIgnoreCost": "{2}", "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        int libraryBefore = -1, logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore >= 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            libraryBefore = s.Game.State.GetPlayer(P0).Library.Count;
            logBefore = s.Game.Log.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.DoesNotContain(s.Game.Log, e => e is ChoiceMade m && m.Choice.Contains(" pays "));
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is ChoiceMade m && m.Choice.EndsWith("can't search libraries"));
        Assert.Equal(libraryBefore, s.Game.State.GetPlayer(P0).Library.Count); // nothing was found
    }

    [Theory]
    [InlineData(true, Zone.Battlefield)]
    [InlineData(false, Zone.Library)]
    public async Task ACreatureThatCanBeCastWhileItsOwnerSearchesTheLibraryIsCastOnYesAndStaysInTheLibraryOnNo(bool cast, Zone expected)
    {
        var s = new Scenario();
        s.Lands(P0, 4); // {1} for the search, {2} for the creature
        var wurm = s.Game.SetupInLibrary(P0, Make("Burrowing Wurm", "Creature — Wurm", "{2}", "3/3", "",
            """{ "castWhileSearchingLibrary": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        var prompts = new List<string>();
        s.Attacker.YesNo = (_, request) => { prompts.Add(request.Prompt); return cast; };
        s.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(o => o.Id).ToList(); // the land found
        int logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (logBefore > 0 || Cast(search)(legal) is not { } c) return PassPriority.Instance;
            logBefore = s.Game.Log.Count;
            return c;
        };
        await s.RunUntilTurn();

        Assert.Contains("Cast Burrowing Wurm from your library while you search it?", prompts);
        Assert.Equal(expected, s.Card(wurm).Zone);
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is CardMoved { From: Zone.Library, To: Zone.Hand }); // the search still found a land
    }

    [Fact]
    public async Task ACreatureThatCanBeCastWhileSearchingIsNotOfferedWhileNoPlayerCanSearch()
    {
        var s = new Scenario();
        s.Lands(P0, 4);
        s.Add(P1, Make("Hushed Sphere", "Artifact", "{3}", null, "Players can't search libraries.",
            """{ "playersCantSearchLibraries": true, "abilities": [] }"""));
        var wurm = s.Game.SetupInLibrary(P0, Make("Burrowing Wurm", "Creature — Wurm", "{2}", "3/3", "",
            """{ "castWhileSearchingLibrary": true, "abilities": [] }"""));
        var search = s.InHand(P0, Make("Seek the Grove", "Sorcery", "{1}", null, "Search your library for a land card, put it into your hand, then shuffle.",
            """{ "spell": { "effects": [{ "search": { "types": ["land"] }, "to": "hand" }, { "shuffle": "you" }], "text": "Search your library for a land card, put it into your hand, then shuffle." } }"""));
        var prompts = new List<string>();
        s.Attacker.YesNo = (_, request) => { prompts.Add(request.Prompt); return true; };
        int logBefore = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (logBefore > 0 || Cast(search)(legal) is not { } cast) return PassPriority.Instance;
            logBefore = s.Game.Log.Count;
            return cast;
        };
        await s.RunUntilTurn();

        Assert.DoesNotContain(prompts, p => p.StartsWith("Cast "));
        Assert.Equal(Zone.Library, s.Card(wurm).Zone);
        Assert.Contains(s.Game.Log.Skip(logBefore), e => e is ChoiceMade m && m.Choice.EndsWith("can't search libraries"));
    }

    // ------------------------------------------------------------------ a delayed poison counter the damaged player may pay to avoid before their next upkeep

    private const string VenomfangAdderText = "Whenever this creature deals damage to a player, that player gets a poison counter. At the beginning of that player's next upkeep, that player gets a poison counter unless they pay {2}.";

    private const string VenomfangAdderScript = """
        { "abilities": [{ "trigger": "dealsDamageToPlayer", "effects": [{ "poison": 1, "who": "triggeredPlayer" },
            { "atNextUpkeep": { "effects": [{ "poison": 1, "who": "triggeredPlayer" }], "text": "At the beginning of that player's next upkeep, that player gets a poison counter." },
              "player": "triggeredPlayer", "theirs": true, "unlessPaid": "{2}" }],
          "text": "Whenever this creature deals damage to a player, that player gets a poison counter. At the beginning of that player's next upkeep, that player gets a poison counter unless they pay {2}." }] }
        """;

    [Fact]
    public async Task ADamageTriggerGivesPoisonNowAndAgainAtTheDamagedPlayersNextUpkeepUnlessTheyPay()
    {
        var s = new Scenario();
        s.Add(P0, Make("Venomfang Adder", "Creature — Snake", "{2}", "2/2", VenomfangAdderText, VenomfangAdderScript));
        s.Lands(P1, 2); // able to pay {2}, but doesn't
        bool offered = false;
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.GetPlayer(P1).Poison == 1) offered |= legal.OfType<PayToAvoidDelayedTrigger>().Any();
            return PassPriority.Instance;
        };
        int? poisonAtNextTurn = null;
        s.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) poisonAtNextTurn = s.Game.State.GetPlayer(P1).Poison; };
        await s.RunUntilTurn(3);

        Assert.Equal(1, poisonAtNextTurn); // the counter from the damage, before P1's upkeep
        Assert.True(offered); // the damaged player may pay to avoid the second counter
        Assert.Equal(2, s.Game.State.GetPlayer(P1).Poison); // not paid: the upkeep trigger resolved
    }

    [Fact]
    public async Task PayingTheCostAvoidsTheDelayedPoisonCounterAtTheDamagedPlayersNextUpkeep()
    {
        var s = new Scenario();
        s.Add(P0, Make("Venomfang Adder", "Creature — Snake", "{2}", "2/2", VenomfangAdderText, VenomfangAdderScript));
        s.Lands(P1, 2);
        s.Defender.Act = (_, legal) => legal.OfType<PayToAvoidDelayedTrigger>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        int? poisonAtNextTurn = null;
        s.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) poisonAtNextTurn = s.Game.State.GetPlayer(P1).Poison; };
        await s.RunUntilTurn(3);

        Assert.Equal(1, poisonAtNextTurn);
        Assert.Equal(1, s.Game.State.GetPlayer(P1).Poison); // paid: no second counter after the upkeep
        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice.EndsWith("pays {2} to avoid Venomfang Adder's delayed ability"));
    }

    [Fact]
    public async Task TheDelayedPoisonCounterStillComesWhenTheCreatureLeavesBeforeTheUpkeep()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var adder = s.Add(P0, Make("Venomfang Adder", "Creature — Snake", "{2}", "2/2", VenomfangAdderText, VenomfangAdderScript));
        var kill = s.InHand(P0, Make("Ground Snare", "Instant", "{R}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(adder) };
        s.Attacker.Act = (_, legal) =>
            s.Game.State.GetPlayer(P1).Poison == 1 && Cast(kill)(legal) is { } cast ? cast : PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(adder).Zone); // the creature died before P1's upkeep
        Assert.Equal(2, s.Game.State.GetPlayer(P1).Poison);
    }

    [Fact]
    public async Task TheCreaturesControllerIsNotOfferedThePayToAvoidAction()
    {
        var s = new Scenario();
        s.Add(P0, Make("Venomfang Adder", "Creature — Snake", "{2}", "2/2", VenomfangAdderText, VenomfangAdderScript));
        s.Lands(P1, 2);
        bool attackerOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            attackerOffered |= legal.OfType<PayToAvoidDelayedTrigger>().Any();
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.False(attackerOffered);
        Assert.Equal(2, s.Game.State.GetPlayer(P1).Poison); // nobody paid
    }

    [Fact]
    public async Task TheDamagedPlayerIsNotOfferedThePayToAvoidActionWithoutTwoManaAvailable()
    {
        var s = new Scenario();
        s.Add(P0, Make("Venomfang Adder", "Creature — Snake", "{2}", "2/2", VenomfangAdderText, VenomfangAdderScript));
        s.Lands(P1, 1);
        bool offered = false;
        s.Defender.Act = (_, legal) =>
        {
            if (s.Game.State.GetPlayer(P1).Poison == 1) offered |= legal.OfType<PayToAvoidDelayedTrigger>().Any();
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.False(offered);
        Assert.Equal(2, s.Game.State.GetPlayer(P1).Poison);
    }

    // ------------------------------------------------------------------ a draw replacement for every player that exiles an opponent's top card face down, playable while its source stays out

    private const string VeiledLanternText = "If a player would draw a card, that player exiles the top card of an opponent's library face down instead. For as long as this enchantment remains on the battlefield, that player may play that card.";

    private const string VeiledLanternScript = """
        { "drawInstead": { "anyPlayer": true, "text": "Exile the top card of an opponent's library face down instead.",
            "effects": [{ "chooseOpponent": true }, { "exileTopPlayable": 1, "of": "chosenPlayer", "faceDown": true, "chooseOne": false, "whileSourceOnBattlefield": true }] },
          "abilities": [] }
        """;

    [Fact]
    public async Task AnOpponentsDrawExilesTheTopCardOfTheControllersLibraryFaceDownAndOnlyTheDrawingPlayerMayPlayIt()
    {
        var s = new Scenario();
        s.Add(P0, Make("Veiled Lantern", "Enchantment", "{4}{U}", null, VeiledLanternText, VeiledLanternScript));
        s.Lands(P0, 1);
        s.Lands(P1, 1);
        var moth = s.Game.SetupInLibrary(P0, Vanilla("Lantern Moth", "{1}", "Insect", 1, 1));
        bool restacked = false, p0Offered = false, p1Offered = false;
        int? logAtTurnTwo = null;
        s.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) logAtTurnTwo = s.Game.Log.Count; };
        s.Attacker.Act = (_, legal) =>
        {
            if (!restacked) { restacked = true; s.Restack(P0, moth); }
            p0Offered |= legal.OfType<CastSpell>().Any(c => c.Card == moth);
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            p1Offered |= legal.OfType<CastSpell>().Any(c => c.Card == moth);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.Equal(Zone.Exile, s.Card(moth).Zone); // P0's top card, exiled by P1's draw
        Assert.True(s.Card(moth).FaceDown);
        Assert.True(p1Offered); // the drawing player may cast it
        Assert.False(p0Offered); // its owner may not
        Assert.DoesNotContain(s.Game.Log.Skip(logAtTurnTwo ?? 0), e => e is CardDrawn { Player.Value: 1 }); // P1's draw was replaced
    }

    [Fact]
    public async Task TheControllersOwnDrawExilesTheTopCardOfTheOpponentsLibrary()
    {
        var s = new Scenario();
        s.Add(P0, Make("Veiled Lantern", "Enchantment", "{4}{U}", null, VeiledLanternText, VeiledLanternScript));
        CardId? p1Top = null;
        int? logAtTurnThree = null;
        s.Game.EventRaised += e =>
        {
            if (e is not TurnBegan { TurnNumber: 3 }) return;
            p1Top = s.Game.State.GetPlayer(P1).Library[0];
            logAtTurnThree = s.Game.Log.Count;
        };
        bool p0Offered = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (p1Top is { } top) p0Offered |= legal.OfType<PlayLand>().Any(l => l.Card == top);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.NotNull(p1Top);
        Assert.Equal(Zone.Exile, s.Card(p1Top!.Value).Zone); // the opponent's top card, exiled by the controller's own draw
        Assert.True(s.Card(p1Top!.Value).FaceDown);
        Assert.True(p0Offered); // the exiler (the controller) may play it as its land drop
        Assert.DoesNotContain(s.Game.Log.Skip(logAtTurnThree ?? 0), e => e is CardDrawn { Player.Value: 0 });
    }

    [Fact]
    public async Task ACardExiledByTheLanternStaysExiledAndIsNoLongerPlayableOnceTheLanternLeavesTheBattlefield()
    {
        var s = new Scenario();
        var lantern = s.Add(P0, Make("Veiled Lantern", "Enchantment", "{4}{U}", null, VeiledLanternText, VeiledLanternScript));
        s.Lands(P0, 1);
        var kill = s.InHand(P0, Make("Lantern Breaker", "Instant", "{R}", null, "Destroy target permanent.",
            """{ "spell": { "targets": ["permanent"], "effects": [{ "destroy": "target" }], "text": "Destroy target permanent." } }"""));
        CardId? forest = null;
        bool killed = false, offeredAfterKill = false;
        s.Attacker.Targets = (_, _) => new[] { Target.Of(lantern) };
        s.Attacker.Act = (_, legal) =>
        {
            forest ??= s.Game.State.GetPlayer(P0).Library[0];
            if (!killed && s.Card(forest.Value).Zone == Zone.Exile && Cast(kill)(legal) is { } cast)
            {
                killed = true;
                return cast;
            }
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            if (killed) offeredAfterKill |= legal.OfType<PlayLand>().Any(l => l.Card == forest);
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(4);

        Assert.True(killed); // P0 destroyed the Lantern in response to P1's draw
        Assert.Equal(Zone.Graveyard, s.Card(lantern).Zone);
        Assert.Equal(Zone.Exile, s.Card(forest!.Value).Zone); // still exiled
        Assert.False(offeredAfterKill); // no longer playable by its exiler
    }

    [Fact]
    public async Task ACardExiledByTheLanternIsPlayedAsTheExilersLandDrop()
    {
        var s = new Scenario();
        s.Add(P0, Make("Veiled Lantern", "Enchantment", "{4}{U}", null, VeiledLanternText, VeiledLanternScript));
        s.Lands(P1, 1);
        CardId? forest = null;
        bool offered = false;
        s.Attacker.Act = (_, _) =>
        {
            forest ??= s.Game.State.GetPlayer(P0).Library[0];
            return PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            if (forest is { } exiled && legal.OfType<PlayLand>().FirstOrDefault(l => l.Card == exiled) is { } play)
            {
                offered = true;
                return play;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.True(offered); // the drawing player's land drop on its turn 2
        Assert.Equal(Zone.Battlefield, s.Card(forest!.Value).Zone);
        Assert.Equal(P1, s.Card(forest!.Value).Controller);
    }

    // ------------------------------------------------------------------ everything colorless, and players spend mana as though it were any color

    private const string StillwaterMonolithText = "All cards that aren't on the battlefield, spells, and permanents are colorless. Permanents are artifacts in addition to their other types and are colorless. Players may spend mana as though it were mana of any color.";

    private const string StillwaterMonolithScript = """
        { "everythingIsColorless": true, "playersSpendManaAsAnyColor": true,
          "abilities": [{ "static": { "affects": "permanents", "addTypes": ["artifact"] }, "text": "Permanents are artifacts in addition to their other types." },
                        { "static": { "affects": "permanents", "setColors": [] }, "text": "Permanents are colorless." }] }
        """;

    private static CardDefinition StillwaterMonolith() => Make("Stillwater Monolith", "Artifact", "{6}", null, StillwaterMonolithText, StillwaterMonolithScript);

    [Fact]
    public async Task WhileItIsOnTheBattlefieldPermanentsAreArtifactsAndColorlessAndCardsElsewhereAreColorless()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        s.Add(P0, StillwaterMonolith());
        var bear = s.Add(P1, Make("Verdant Bear", "Creature — Bear", "{1}{G}", "2/2", "", null));
        var red = s.InHand(P0, Make("Ember Hound", "Creature — Hound", "{R}", "1/1", "", null));
        var blue = PutInZone(s, P0, Make("Azure Mare", "Creature — Horse", "{1}{U}", "2/2", "", null), Zone.Graveyard);
        var spell = s.InHand(P0, Make("Ember Bolt", "Sorcery", "{R}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        IReadOnlyList<string>? onStack = null;
        s.Attacker.Act = (_, legal) =>
        {
            if (Cast(spell)(legal) is { } cast) return cast;
            if (s.Game.State.Stack.Count > 0) onStack ??= s.Card(spell).Colors;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Empty(s.Card(bear).Colors); // a green creature on the battlefield is colorless
        Assert.True(s.Card(bear).Is(CardType.Artifact)); // and an artifact
        Assert.Contains("R", s.Card(red).Definition.ColorList); // the card's own color
        Assert.Empty(s.Card(red).Colors);
        Assert.Empty(s.Card(blue).Colors);
        Assert.NotNull(onStack);
        Assert.Empty(onStack!); // the spell on the stack is colorless
    }

    [Fact]
    public async Task AfterItLeavesTheBattlefieldTheColorsComeBack()
    {
        var s = new Scenario();
        s.Lands(P0, 1); // a Mountain for the removal spell
        var monolith = s.Add(P0, StillwaterMonolith());
        var red = s.InHand(P0, Make("Ember Hound", "Creature — Hound", "{R}", "1/1", "", null));
        var kill = s.InHand(P0, Make("Lantern Breaker", "Instant", "{R}", null, "Destroy target permanent.",
            """{ "spell": { "targets": ["permanent"], "effects": [{ "destroy": "target" }], "text": "Destroy target permanent." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(monolith) };
        s.Attacker.Act = (_, legal) => Cast(kill)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(monolith).Zone);
        Assert.Equal(new[] { "R" }, s.Card(red).Colors); // its own color again
    }

    [Theory]
    [InlineData(true, Zone.Graveyard)]
    [InlineData(false, Zone.Hand)]
    public async Task AnOpponentWithOnlyForestsCastsABlueSpellWhileTheMonolithIsOut(bool monolithOut, Zone expected)
    {
        var s = new Scenario();
        if (monolithOut) s.Add(P0, StillwaterMonolith());
        s.Add(P1, GenericCards.Forest);
        s.Add(P1, GenericCards.Forest);
        var note = s.InHand(P1, Make("Azure Note", "Sorcery", "{U}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = (_, legal) => Cast(note)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(expected, s.Card(note).Zone); // {U} is paid with Forests only while the monolith is out
    }

    [Theory]
    [InlineData(true, 21)]
    [InlineData(false, 20)]
    public async Task AnActivatedAbilityCostingRedIsPaidWithAPlainsWhileTheMonolithIsOut(bool monolithOut, int expectedLife)
    {
        var s = new Scenario();
        if (monolithOut) s.Add(P0, StillwaterMonolith());
        s.Add(P1, GenericCards.Plains);
        var idol = s.Add(P1, Make("Ember Idol", "Artifact", "{1}", null, "{R}: You gain 1 life.",
            """{ "abilities": [{ "cost": "{R}", "effects": [{ "gainLife": 1 }], "text": "{R}: You gain 1 life." }] }"""));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        bool activated = false; // once: the Plains untaps again in P1's own turn
        s.Defender.Act = (_, legal) =>
        {
            if (!activated && Activate(idol)(legal) is { } act) { activated = true; return act; }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(3);

        Assert.Equal(expectedLife, s.Game.State.GetPlayer(P1).Life);
    }

    [Fact]
    public async Task AColorlessManaCostStillNeedsColorlessManaWhileTheMonolithIsOut()
    {
        var s = new Scenario();
        s.Add(P0, StillwaterMonolith());
        s.Add(P1, GenericCards.Forest);
        var note = s.InHand(P1, Make("Null Note", "Sorcery", "{C}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = (_, legal) => Cast(note)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Hand, s.Card(note).Zone); // a Forest is green, not colorless
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChosenColorAndColorlessFollowTimestampOrder(bool chosenFirst)
    {
        var s = new Scenario();
        s.Lands(P0, 8);
        var lantern = Make("Hue Lantern", "Artifact", "{2}", null, "As this artifact enters, choose a color. Everything is the chosen color in addition to its other colors.",
            """{ "chooseOnEnter": "color", "everythingIsChosenColor": true }""");
        var monolith = StillwaterMonolith();
        var (first, second) = chosenFirst ? (lantern, monolith) : (monolith, lantern);
        var red = s.InHand(P0, Make("Ember Hound", "Creature — Hound", "{R}", "1/1", "", null));
        var firstId = s.InHand(P0, first);
        var secondId = s.InHand(P0, second);
        s.Attacker.Option = (_, _) => 1; // blue
        s.Attacker.Act = (_, legal) =>
        {
            if (s.Card(firstId).Zone == Zone.Hand && Cast(firstId)(legal) is { } a) return a;
            if (s.Card(firstId).Zone == Zone.Battlefield && s.Card(secondId).Zone == Zone.Hand && Cast(secondId)(legal) is { } b) return b;
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, s.Card(secondId).Zone);
        Assert.Equal(chosenFirst ? Array.Empty<string>() : new[] { "U" }, s.Card(red).Colors); // the one entering last decides: colorless after the chosen color, else the chosen color only
    }

    // ------------------------------------------------------------------ lands that produce {B} instead when tapped for mana

    private const string AshenSluiceScript = """
        { "landsTappedProduceBlackInstead": true,
          "abilities": [{ "trigger": "upkeep", "effects": [{ "unless": "you", "options": [{ "sacrifice": { "types": ["creature"] } }], "otherwise": [{ "sacrificeIt": "self" }] }],
            "text": "At the beginning of your upkeep, sacrifice a creature unless you do; if you don't, sacrifice this enchantment." }] }
        """;

    private const string AshenSluiceText = "If a land is tapped for mana, it produces {B} instead of any other type and amount. At the beginning of your upkeep, sacrifice a creature unless you do; if you don't, sacrifice this enchantment.";

    private static CardDefinition AshenSluice() => Make("Ashen Sluice", "Enchantment", "{2}{B}", null, AshenSluiceText, AshenSluiceScript);

    [Theory]
    [InlineData("{B}", Zone.Graveyard)]
    [InlineData("{G}", Zone.Hand)]
    public async Task AnOpponentWithOnlyForestsCastsOnlyBlackSpellsWhileTheLandsProduceBlack(string cost, Zone expected)
    {
        var s = new Scenario();
        s.Add(P0, AshenSluice());
        s.Add(P0, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2)); // the upkeep trigger takes this one, so the enchantment stays
        s.Add(P1, GenericCards.Forest);
        s.Add(P1, GenericCards.Forest);
        var note = s.InHand(P1, Make("Ash Note", "Sorcery", cost, null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        s.Defender.Act = (_, legal) => Cast(note)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(expected, s.Card(note).Zone); // each Forest taps for {B} only while the enchantment is out
    }

    [Fact]
    public async Task ALandWithAnAbilityMakingTwoManaGivesExactlyOneBlackWhileTheEnchantmentIsOut()
    {
        var s = new Scenario();
        s.Add(P0, AshenSluice());
        s.Add(P0, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2)); // the upkeep trigger takes this one, so the enchantment stays
        var basin = s.Add(P0, Make("Dune Basin", "Land", "", null, "{T}: Add {C}{C}.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{C}{C}" }], "text": "{T}: Add {C}{C}." }] }"""));
        s.Attacker.Act = (_, legal) => Activate(basin)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        var mana = s.Game.Log.OfType<ManaAdded>().Where(e => e.Source == basin).ToList();
        Assert.Single(mana); // {C}{C} replaced by one {B}
        Assert.Equal(ManaType.Black, mana[0].Type);
    }

    [Fact]
    public async Task AfterTheEnchantmentLeavesTheForestsMakeGreenAgain()
    {
        var s = new Scenario();
        s.Lands(P0, 1);
        var sluice = s.Add(P0, AshenSluice());
        s.Add(P0, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2)); // the upkeep trigger takes this one, so the enchantment stays
        s.Add(P1, GenericCards.Forest);
        s.Add(P1, GenericCards.Forest);
        var kill = s.InHand(P0, Make("Lantern Breaker", "Instant", "{B}", null, "Destroy target permanent.",
            """{ "spell": { "targets": ["permanent"], "effects": [{ "destroy": "target" }], "text": "Destroy target permanent." } }"""));
        var green = s.InHand(P1, Make("Moss Note", "Sorcery", "{G}", null, "You gain 1 life.",
            """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(sluice) };
        s.Attacker.Act = (_, legal) => s.Game.State.Stack.Count == 0 ? Cast(kill)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        s.Defender.Act = (_, legal) => Cast(green)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, s.Card(sluice).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(green).Zone); // the Forests make {G} again
    }

    [Fact]
    public async Task ItsControllerSacrificesACreatureAtUpkeepAndKeepsTheEnchantment()
    {
        var s = new Scenario();
        var sluice = s.Add(P0, AshenSluice());
        var bear = s.Add(P0, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2));
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone); // the creature was sacrificed instead
        Assert.Equal(Zone.Battlefield, s.Card(sluice).Zone);
    }

    [Fact]
    public async Task WithNoCreatureToSacrificeTheEnchantmentIsSacrificedAtUpkeep()
    {
        var s = new Scenario();
        var sluice = s.Add(P0, AshenSluice());
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        s.Attacker.Act = (_, _) => PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(sluice).Zone);
    }

    // ------------------------------------------------------------------ a licid: a creature that becomes an Aura attached to a creature until its controller pays to end the effect

    private const string HollowLicidText = "{W}, {T}: This creature becomes an Aura attached to target creature. You may pay {W} to end this effect. Enchanted creature can't attack.";

    private const string HollowLicidScript = """
        { "abilities": [{ "cost": "{W}, {T}", "targets": ["creature"], "effects": [{ "becomeLicidAura": "{W}", "curse": true }],
            "text": "{W}, {T}: This creature becomes an Aura attached to target creature. You may pay {W} to end this effect." },
          { "static": { "affects": "enchanted", "pump": [0, 0], "keywords": ["Can't attack"] }, "text": "Enchanted creature can't attack." }] }
        """;

    private static CardDefinition HollowLicid() => Make("Hollow Licid", "Creature — Horror", "{2}{W}", "2/2", HollowLicidText, HollowLicidScript);

    [Fact]
    public async Task ActivatingALicidMakesItAnAuraAttachedToAnOpposingCreatureThatCantAttack()
    {
        var s = new Scenario();
        var licid = s.Add(P0, HollowLicid());
        s.Add(P0, GenericCards.Plains);
        var bear = s.Add(P1, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2));
        var hauler = s.Add(P1, Vanilla("Ridge Hauler", "{2}", "Hauler", 1, 1));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) => Activate(licid)(legal) ?? PassPriority.Instance;
        IReadOnlyList<CardId> possible = Array.Empty<CardId>();
        s.Defender.Attack = (_, attackers, _) => { possible = attackers; return Array.Empty<AttackDeclaration>(); };
        await s.RunUntilTurn(3);

        Assert.True(s.Card(licid).Is(CardType.Enchantment));
        Assert.Contains("Aura", s.Card(licid).CurrentSubtypes);
        Assert.False(s.Card(licid).IsCreature);
        Assert.Equal(bear, s.Card(licid).AttachedTo);
        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice == "Hollow Licid becomes an Aura");
        Assert.Contains(hauler, possible); // the other creature may attack
        Assert.DoesNotContain(bear, possible); // the enchanted creature can't
    }

    [Fact]
    public async Task TheActivatingPlayerMayPayToEndTheEffectAndTheLicidIsACreatureAgain()
    {
        var s = new Scenario();
        var licid = s.Add(P0, HollowLicid());
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, GenericCards.Plains); // one for the activation, one for ending the effect
        var bear = s.Add(P1, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        bool attackerOffered = false, defenderOffered = false;
        s.Attacker.Act = (_, legal) =>
        {
            attackerOffered |= legal.OfType<EndLicidEffect>().Any(a => a.Card == licid);
            return Activate(licid)(legal) ?? legal.OfType<EndLicidEffect>().Where(a => a.Card == licid).Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        };
        s.Defender.Act = (_, legal) =>
        {
            defenderOffered |= legal.OfType<EndLicidEffect>().Any();
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.True(attackerOffered);
        Assert.False(defenderOffered); // only the player who activated it may end it
        Assert.True(s.Card(licid).IsCreature);
        Assert.False(s.Card(licid).Is(CardType.Enchantment));
        Assert.Null(s.Card(licid).AttachedTo);
        Assert.Contains(s.Card(licid).Definition.Abilities.OfType<ActivatedAbility>(), a => a.Effects.Any(e => e is BecomeLicidAura)); // the ability is back
        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice.EndsWith("is a creature again"));
    }

    [Fact]
    public async Task WhenTheEnchantedCreatureDiesTheLicidGoesToTheGraveyard()
    {
        var s = new Scenario();
        var licid = s.Add(P0, HollowLicid());
        s.Add(P0, GenericCards.Plains);
        s.Add(P0, GenericCards.Mountain);
        var bear = s.Add(P1, Vanilla("Lantern Bear", "{2}", "Bear", 2, 2));
        var kill = s.InHand(P0, Make("Cinder Lash", "Instant", "{R}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        s.Attacker.Targets = (_, _) => new[] { Target.Of(bear) };
        s.Attacker.Act = (_, legal) =>
        {
            if (Activate(licid)(legal) is { } activate) return activate;
            return s.Game.State.Stack.Count == 0 && s.Card(licid).Is(CardType.Enchantment) ? Cast(kill)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        };
        await s.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, s.Card(bear).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(licid).Zone); // an Aura with nothing to enchant goes to the graveyard
    }

    [Fact]
    public async Task TargetingItselfMakesTheLicidAnAuraWithNothingToEnchantAndItGoesToTheGraveyard()
    {
        var s = new Scenario();
        var licid = s.Add(P0, HollowLicid());
        s.Add(P0, GenericCards.Plains);
        s.Attacker.Targets = (_, _) => new[] { Target.Of(licid) };
        s.Attacker.Act = (_, legal) => Activate(licid)(legal) ?? PassPriority.Instance;
        await s.RunUntilTurn();

        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice == "Hollow Licid becomes an Aura");
        Assert.Equal(Zone.Graveyard, s.Card(licid).Zone);
    }

    // ------------------------------------------------------------------ banding (rule 702.22): bands of attackers, and the damage of blockers and attackers in a band

    [Fact]
    public async Task ABandingAttackerFormsABandWithAnotherAttackerAndTheBlockOfOneBandMemberBlocksBoth()
    {
        var s = new Scenario();
        var scout = s.Add(P0, Creature("Banded Scout", 2, 2, Keyword.Banding));
        var drover = s.Add(P0, Vanilla("Plain Drover", "{2}", "Drover", 3, 3));
        var blocker = s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 2, 2));
        var prompts = new List<string>();
        s.Attacker.Choose = (_, request) => { prompts.Add(request.Prompt); return request.Options.Select(c => c.Id).ToList(); };
        s.Defender.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(blockers[0], attackers.Single(a => a == drover)) };
        await s.RunUntilTurn();

        Assert.Single(prompts.Where(p => p.StartsWith("Form a band with Banded Scout?")));
        Assert.Contains(s.Game.Log, e => e is ChoiceMade m && m.Choice == "Banded Scout and Plain Drover attack as a band");
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == blocker && b.Attacker == drover);
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == blocker && b.Attacker == scout); // rule 702.22h
    }

    [Fact]
    public async Task TheAttackingPlayerDividesTheDamageOfABlockerThatBlocksABand()
    {
        var s = new Scenario();
        var scout = s.Add(P0, Creature("Banded Scout", 2, 2, Keyword.Banding));
        var drover = s.Add(P0, Vanilla("Plain Drover", "{2}", "Drover", 3, 3));
        var blocker = s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 4, 4));
        DamageAssignmentRequest? request = null;
        s.Attacker.Choose = (_, choice) => choice.Options.Select(c => c.Id).ToList();
        s.Attacker.AssignDamage = (_, r) =>
        {
            request = r;
            return new DamageAssignment(new Dictionary<CardId, int> { [scout] = r.Power }); // all 4 on the banding creature
        };
        s.Defender.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(blockers[0], attackers.Single(a => a == drover)) };
        await s.RunUntilTurn();

        Assert.NotNull(request);
        Assert.True(request!.ByBlocker);
        Assert.Equal(blocker, request.Attacker);
        Assert.Equal(4, request.Power);
        Assert.Equal(2, request.Blockers.Count);
        Assert.Contains(scout, request.Blockers);
        Assert.Contains(drover, request.Blockers);
        Assert.Equal(Zone.Graveyard, s.Card(scout).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(drover).Zone);
    }

    [Fact]
    public async Task TheDefendingPlayerDividesTheDamageOfAnAttackerBlockedByABandingCreature()
    {
        var s = new Scenario();
        var drover = s.Add(P0, Vanilla("Plain Drover", "{2}", "Drover", 3, 3));
        s.Add(P1, Creature("Banded Scout", 1, 1, Keyword.Banding));
        s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 2, 2));
        DamageAssignmentRequest? request = null;
        bool attackerAsked = false;
        s.Defender.AssignDamage = (_, r) => { request = r; return r.Suggested; };
        s.Attacker.AssignDamage = (_, r) => { attackerAsked = true; return r.Suggested; };
        s.Defender.Block = (_, blockers, attackers) => blockers.Select(b => new BlockDeclaration(b, attackers.Single(a => a == drover))).ToList();
        await s.RunUntilTurn();

        Assert.NotNull(request);
        Assert.False(request!.ByBlocker);
        Assert.Equal(drover, request.Attacker);
        Assert.Equal(3, request.Power);
        Assert.Equal(2, request.Blockers.Count);
        Assert.False(attackerAsked); // the defending player divides it, not the attacking one
    }

    [Fact]
    public async Task ABandCantIncludeTwoCreaturesWithoutBanding()
    {
        var s = new Scenario();
        s.Add(P0, Creature("Banded Scout", 2, 2, Keyword.Banding));
        s.Add(P0, Vanilla("Plain Drover", "{2}", "Drover", 3, 3));
        s.Add(P0, Vanilla("Ridge Hauler", "{2}", "Hauler", 1, 1));
        s.Attacker.Choose = (_, choice) => choice.Options.Select(c => c.Id).ToList(); // both without banding
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        var error = await Assert.ThrowsAsync<InvalidDecisionException>(() => s.RunUntilTurn());
        Assert.Contains("only one creature without banding", error.Message);
    }

    [Fact]
    public async Task ABandingAttackerAttackingAloneIsNotAskedToFormABand()
    {
        var s = new Scenario();
        var scout = s.Add(P0, Creature("Banded Scout", 2, 2, Keyword.Banding));
        var prompts = new List<string>();
        s.Attacker.Choose = (_, choice) => { prompts.Add(choice.Prompt); return Array.Empty<CardId>(); };
        s.Attacker.Attack = (_, attackers, defenders) => attackers.Where(a => a == scout).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await s.RunUntilTurn();

        Assert.DoesNotContain(prompts, p => p.StartsWith("Form a band"));
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life);
    }

    // ------------------------------------------------------------------ all creatures block if able, and the attacking player chooses how each creature blocks

    private const string BlockadeText = "All creatures able to block each combat do so. The attacking player chooses how each creature blocks each combat.";

    private const string BlockadeScript = """{ "allCreaturesBlockIfAble": true, "attackingPlayerChoosesBlocks": true, "abilities": [] }""";

    private static CardDefinition Blockade() => Make("Blockade Edict", "Enchantment", "{2}{R}", null, BlockadeText, BlockadeScript);

    [Fact]
    public async Task TheAttackingPlayerChoosesTheBlocksAndEveryCreatureAbleToBlockIsRequiredTo()
    {
        var s = new Scenario();
        s.Add(P0, Blockade());
        var raider = s.Add(P0, Vanilla("Raider", "{2}", "Warrior", 2, 2));
        var first = s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 2, 2));
        var second = s.Add(P1, Vanilla("Ridge Hauler", "{2}", "Hauler", 1, 1));
        s.Attacker.Block = (_, blockers, attackers) => blockers.Select(b => new BlockDeclaration(b, attackers.Single(a => a == raider))).ToList();
        s.Defender.Block = (_, _, _) => throw new InvalidOperationException("The defending player declares no blocks.");
        await s.RunUntilTurn();

        var request = s.Attacker.LastBlockRequest;
        Assert.NotNull(request);
        Assert.Contains(first, request!.MustBlock);
        Assert.Contains(second, request.MustBlock);
        Assert.Null(s.Defender.LastBlockRequest); // the defending player is never asked
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == first && b.Attacker == raider);
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == second && b.Attacker == raider);
    }

    [Fact]
    public async Task ADeclarationLeavingACreatureAbleToBlockOutIsRejected()
    {
        var s = new Scenario();
        s.Add(P0, Blockade());
        var raider = s.Add(P0, Vanilla("Raider", "{2}", "Warrior", 2, 2));
        var first = s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 2, 2));
        s.Add(P1, Vanilla("Ridge Hauler", "{2}", "Hauler", 1, 1));
        s.Attacker.Block = (_, _, _) => new[] { new BlockDeclaration(first, raider) }; // the other creature doesn't block
        var error = await Assert.ThrowsAsync<InvalidDecisionException>(() => s.RunUntilTurn());
        Assert.Contains("must block as required", error.Message);
    }

    [Fact]
    public async Task WithoutTheEnchantmentTheDefendingPlayerDeclaresItsOwnBlocks()
    {
        var s = new Scenario();
        var raider = s.Add(P0, Vanilla("Raider", "{2}", "Warrior", 2, 2));
        var first = s.Add(P1, Vanilla("Fen Warden", "{2}", "Warden", 2, 2));
        s.Add(P1, Vanilla("Ridge Hauler", "{2}", "Hauler", 1, 1));
        s.Defender.Block = (_, blockers, attackers) => new[] { new BlockDeclaration(blockers.Single(b => b == first), attackers.Single(a => a == raider)) };
        await s.RunUntilTurn();

        Assert.Null(s.Attacker.LastBlockRequest); // the attacking player isn't asked
        Assert.NotNull(s.Defender.LastBlockRequest);
        Assert.Empty(s.Defender.LastBlockRequest!.MustBlock);
        Assert.Contains(s.Game.Log, e => e is BlockerDeclared b && b.Blocker == first && b.Attacker == raider);
    }
}
