// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Data.Tests;

/// <summary>
/// Vocabulary for ripple on every spell a player casts, a hand put on the bottom of the library and drawn back, spells of a color that can't be countered,
/// a noncreature on top of the library cast as though it had flash, counters and a subtype for other creatures entering, a land that circles two colors
/// before the game, an extra turn with a loss at its end step, a mana ability that triggers on its own land, an opponent choosing from the library, a random
/// creature reanimated from the opponent's graveyard, a land put on top of the library, a life gain trigger for spells, creatures exiled and returned at the
/// next combat, and a static bonus from the number of colors of the equipped creature. Cards are invented and built from JSON scripts, and played in a small
/// two-player game.
/// </summary>
public class RippleVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"ripple-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["colors"] = colors ?? new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    /// <summary>A two-player game: player 0 (the attacker seat) and player 1 (the defender seat), with lands only in the libraries.</summary>
    private sealed class Duel
    {
        public static readonly PlayerId P0 = new(0), P1 = new(1);

        public Seat Attacker { get; } = new();
        public Seat Defender { get; } = new();
        public Game Game { get; }

        /// <summary>The attacker's library: forests unless a test gives its own cards (the library is shuffled when the game starts), and its sideboard.</summary>
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, IReadOnlyList<CardDefinition>? sideboard = null)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = 0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands, Sideboard: sideboard),
                new PlayerSetup("Defender", Defender, lands),
            });
        }

        public CardId Add(PlayerId owner, CardDefinition card) => Game.SetupPermanent(owner, card);

        public CardId InHand(PlayerId owner, CardDefinition card) => Game.SetupInHand(owner, card);

        /// <summary>Gives a player untapped Mountains on the battlefield.</summary>
        public void Lands(PlayerId owner, int count)
        {
            for (int i = 0; i < count; i++) Add(owner, GenericCards.Mountain);
        }

        public Arcanum.Engine.State.Card Card(CardId id) => Game.State.GetCard(id);

        /// <summary>Runs until <paramref name="turn"/> begins (default: the end of player 0's first turn).</summary>
        public async Task RunUntilTurn(int turn = 2)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == turn) cts.Cancel(); };
            try { await Game.RunAsync(cts.Token); }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>A scriptable seat: passes, attacks with nothing, blocks with nothing and takes the first legal targets and choices, each overridable.</summary>
    private sealed class Seat : IPlayerController
    {
        public Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Act { get; set; } = (_, _) => PassPriority.Instance;

        public Func<GameView, IReadOnlyList<CardId>, IReadOnlyList<PlayerId>, IReadOnlyList<AttackDeclaration>> Attack { get; set; } = (_, _, _) => Array.Empty<AttackDeclaration>();

        public Func<GameView, BlockRequest, IReadOnlyList<BlockDeclaration>> Block { get; set; } = (_, _) => Array.Empty<BlockDeclaration>();

        public Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Targets { get; set; } = FirstAllowed;

        public Func<GameView, CardChoiceRequest, IReadOnlyList<CardId>> Choose { get; set; } =
            (_, request) => request.Options.Take(request.Min).Select(c => c.Id).ToList();

        public Func<GameView, NumberRequest, int> Number { get; set; } = (_, request) => request.Max;

        public Func<GameView, OptionRequest, int> Option { get; set; } = (_, _) => 0;

        public Func<GameView, int, bool> KeepHand { get; set; } = (_, _) => true;

        private static IReadOnlyList<Arcanum.Engine.Abilities.Target>? FirstAllowed(GameView view, TargetRequest request)
        {
            var chosen = new List<Arcanum.Engine.Abilities.Target>();
            for (int i = 0; i < request.Specs.Count; i++)
                chosen.Add(request.LegalAt(i).FirstOrDefault(t => request.IsAllowed(i, t, chosen)));
            return chosen;
        }

        public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) => Task.FromResult(KeepHand(view, mulligansTaken));

        public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) =>
            Task.FromResult<IReadOnlyList<CardId>>(view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList());

        public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) => Task.FromResult(Act(view, legalActions));

        public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) => Task.FromResult(request.SuggestedTaps);

        public Task<IReadOnlyList<Arcanum.Engine.Abilities.Target>?> ChooseTargetsAsync(GameView view, TargetRequest request) => Task.FromResult(Targets(view, request));

        public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
            Task.FromResult(Attack(view, possibleAttackers, defenders));

        public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) => Task.FromResult(Block(view, request));

        public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Task.FromResult(request.Suggested);

        public Func<GameView, YesNoRequest, bool> YesNo { get; set; } = (_, _) => true;

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Task.FromResult(YesNo(view, request));

        public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) =>
            Task.FromResult<IReadOnlyList<CardId>>(view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList());

        public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) => Task.FromResult(Choose(view, request));

        public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) => Task.FromResult<IReadOnlyList<int>?>(request.Possible.Take(request.Min).ToList());

        public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) => Task.FromResult(Number(view, request));

        public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) => Task.FromResult(Option(view, request));
    }

    /// <summary>Puts a card into its owner's graveyard before the game starts (the setup helpers reach hand, library, exile and battlefield only).</summary>
    private static CardId PutInGraveyard(Duel duel, PlayerId owner, CardDefinition card)
    {
        var id = duel.InHand(owner, card);
        var player = duel.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        duel.Card(id).Zone = Zone.Graveyard;
        player.Graveyard.Add(id);
        return id;
    }

    /// <summary>Moves the given cards to the top of a player's library, in the order given (the library is shuffled when the game starts).</summary>
    private static void PutOnTop(Duel duel, PlayerId owner, params CardId[] cards)
    {
        var library = duel.Game.State.GetPlayer(owner).Library;
        library.RemoveAll(id => cards.Contains(id));
        library.InsertRange(0, cards);
    }

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"Spells you cast have ripple 4." with a {0} creature cast from hand and two copies of it among the top four cards: the first ripple reveals
    /// them, both copies are cast for free (each copy's own ripple is asked and answered no), and the two other revealed cards go to the bottom.</summary>
    [Fact]
    public async Task RippleCastsBothCopiesAndPutsTheOtherRevealedCardsOnTheBottom()
    {
        var cub = Make("Ripple Cub", "Creature — Cub", "{0}", "1/1", "", null);
        var duel = new Duel(new[] { cub, cub, GenericCards.Forest, GenericCards.Forest, GenericCards.Forest });
        duel.Add(Duel.P0, Make("Ripple Lord", "Enchantment", null, null, "Spells you cast have ripple 4.", """
            { "abilities": [ { "spellsHaveRipple": {}, "ripple": 4 } ] }
            """));
        var cast = duel.InHand(Duel.P0, cub);
        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        var copies = library.Where(id => duel.Card(id).Name == "Ripple Cub").ToList();
        var asks = 0;
        var arranged = false;
        var revealed = new List<CardId>();
        var last = default(CardId);
        duel.Attacker.YesNo = (_, _) => asks++ == 0; // the first ripple reveals; the copies' own ripples don't
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (arranged || Cast(cast)(legal) is not { } action) return PassPriority.Instance;
            arranged = true;
            PutOnTop(duel, Duel.P0, copies[0], copies[1]);
            revealed = library.Skip(2).Take(2).ToList(); // the top four are the two copies and these two
            last = library[4];
            return action;
        };

        await duel.RunUntilTurn();

        Assert.Equal(3, asks);
        Assert.Equal(new[] { Zone.Battlefield, Zone.Battlefield }, copies.Select(id => duel.Card(id).Zone));
        Assert.Equal(last, library[0]);
        Assert.Equal(revealed.OrderBy(id => id.Value), library.Skip(1).OrderBy(id => id.Value));
    }

    /// <summary>"Spells you cast have ripple 4.": answering no to the ripple reveals nothing, so the library keeps its order.</summary>
    [Fact]
    public async Task AnsweringNoToRippleRevealsNothingAndTheLibraryKeepsItsOrder()
    {
        var cub = Make("Ripple Cub", "Creature — Cub", "{0}", "1/1", "", null);
        var duel = new Duel(new[] { cub, cub, GenericCards.Forest, GenericCards.Forest, GenericCards.Forest });
        duel.Add(Duel.P0, Make("Ripple Lord", "Enchantment", null, null, "Spells you cast have ripple 4.", """
            { "abilities": [ { "spellsHaveRipple": {}, "ripple": 4 } ] }
            """));
        var cast = duel.InHand(Duel.P0, cub);
        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        var copies = library.Where(id => duel.Card(id).Name == "Ripple Cub").ToList();
        var asks = 0;
        var arranged = false;
        var before = new List<CardId>();
        duel.Attacker.YesNo = (_, _) => { asks++; return false; };
        duel.Attacker.Act = (_, legal) =>
        {
            if (arranged || Cast(cast)(legal) is not { } action) return PassPriority.Instance;
            arranged = true;
            PutOnTop(duel, Duel.P0, copies[0], copies[1]);
            before = library.ToList();
            return action;
        };

        await duel.RunUntilTurn();

        Assert.Equal(1, asks);
        Assert.Equal(before, library);
    }

    /// <summary>"Put your hand on the bottom of your library in any order, then draw that many cards.": the three cards in hand go to the bottom, and three
    /// cards are drawn from the top.</summary>
    [Fact]
    public async Task YourHandGoesToTheBottomAndThatManyCardsAreDrawn()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Hand Reset", "Sorcery", "{0}", null, "Put your hand on the bottom of your library in any order, then draw that many cards.", """
            { "spell": { "effects": [{ "handToBottom": "all" }, { "draw": "putIntoLibraryThisWay" }], "text": "Put your hand on the bottom of your library in any order, then draw that many cards." } }
            """));
        var hand = Enumerable.Range(0, 3).Select(_ => duel.InHand(Duel.P0, Bear("Hand Bear"))).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Equal(3, player.Hand.Count);
        Assert.All(player.Hand, id => Assert.Equal("Forest", duel.Card(id).Name));
        Assert.Equal(hand.OrderBy(id => id.Value), player.Library.TakeLast(3).OrderBy(id => id.Value));
        Assert.Equal(20, player.Library.Count);
    }

    /// <summary>"Green spells you cast can't be countered.": the opponent's counterspell can't counter a green creature spell, and does counter a blue one.</summary>
    [Theory]
    [InlineData(true, Zone.Battlefield)] // a green spell: the counter does nothing to it
    [InlineData(false, Zone.Graveyard)] // a blue spell: countered
    public async Task AGreenSpellCantBeCounteredButABlueOneIs(bool green, Zone expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Green Ward", "Enchantment", "{1}{G}", null, "Green spells you cast can't be countered.", """
            { "yourMatchingSpellsCantBeCountered": { "colors": ["G"] } }
            """));
        var spell = duel.InHand(Duel.P0, Make("Spell Beast", "Creature — Beast", green ? "{G}" : "{U}", "2/2", "", null));
        duel.Add(Duel.P0, green ? GenericCards.Forest : GenericCards.Island);
        var counter = duel.InHand(Duel.P1, Make("Blue Refusal", "Instant", "{U}", null, "Counter target spell.", """
            { "spell": { "targets": ["spell"], "effects": [{ "counter": "target" }], "text": "Counter target spell." } }
            """));
        duel.Add(Duel.P1, GenericCards.Island);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? (Cast(counter)(legal) ?? PassPriority.Instance) : PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((expected, Zone.Graveyard), (duel.Card(spell).Zone, duel.Card(counter).Zone));
    }

    /// <summary>"You may cast noncreature, nonland cards from the top of your library as though they had flash.": a noncreature artifact on top is cast in
    /// response to a spell only with the flash key.</summary>
    [Theory]
    [InlineData(true)] // with the flash key: offered in response, and cast
    [InlineData(false)] // without it: not offered in response, and it stays on top
    public async Task ANoncreatureOnTopOfTheLibraryIsCastInResponseOnlyWithFlash(bool withFlash)
    {
        var relic = Make("Glint Relic", "Artifact", "{0}", null, "", null);
        var duel = new Duel(new[] { relic });
        var relicId = duel.Game.State.GetPlayer(Duel.P0).Library.Single();
        duel.Add(Duel.P0, Make("Top Scout", "Enchantment", null, null, "You may cast noncreature, nonland cards from the top of your library.", withFlash
            ? """{ "playFromLibraryTop": { "not": ["creature", "land"] }, "playFromLibraryTopAsThoughFlash": true }"""
            : """{ "playFromLibraryTop": { "not": ["creature", "land"] } }"""));
        var gain = duel.InHand(Duel.P1, Make("Gift Spell", "Instant", "{0}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        var offered = false;
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count == 0 && Cast(gain)(legal) is { } cast ? cast : PassPriority.Instance;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count == 0) return PassPriority.Instance;
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == relicId);
            return Cast(relicId)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((withFlash, withFlash ? Zone.Battlefield : Zone.Library), (offered, duel.Card(relicId).Zone));
    }

    /// <summary>"Other creatures you control enter with a +1/+1 counter on them for each power of this creature. They are Mutants.": a creature and a token
    /// that enter under your control get three counters and the subtype; an opponent's creature gets neither.</summary>
    [Fact]
    public async Task OtherCreaturesYouControlEnterWithCountersAndTheSubtype()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Hive Mutator", "Creature — Hive", "{1}{G}", "3/3", "Other creatures you control enter with a +1/+1 counter on them for each power of this creature. They are Mutants.", """
            { "othersEnterWithCounters": { "power": "self" }, "othersEnterAddSubtypes": ["Mutant"] }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var maker = duel.InHand(Duel.P0, Make("Elf Call", "Sorcery", "{0}", null, "Create a 1/1 green Elf creature token.", """
            { "spell": { "effects": [{ "tokens": 1, "token": { "name": "Elf", "types": "Creature — Elf", "power": 1, "toughness": 1, "colors": ["G"] } }], "text": "Create a 1/1 green Elf creature token." } }
            """));
        var rival = duel.InHand(Duel.P1, Bear("Rival Bear"));
        duel.Lands(Duel.P0, 1); // {1} casts the bear
        duel.Lands(Duel.P1, 1); // {1} casts the rival
        duel.Attacker.Act = Steps(Cast(bear), Cast(maker));
        duel.Defender.Act = Steps(Cast(rival)); // on player 1's turn, the second turn

        await duel.RunUntilTurn(3);

        var elf = duel.Game.State.Battlefield.Select(duel.Card).Single(c => c.Name == "Elf");
        Assert.Equal((5, 3, true), (duel.Card(bear).Power, duel.Card(bear).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne), duel.Card(bear).HasSubtype("Mutant")));
        Assert.Equal((3, true), (elf.Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne), elf.HasSubtype("Mutant")));
        Assert.Equal((2, 0, false), (duel.Card(rival).Power, duel.Card(rival).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne), duel.Card(rival).HasSubtype("Mutant")));
    }

    /// <summary>"As you create your deck, circle two of the colors below.": before the game each copy asks twice for a color, the second question doesn't
    /// offer the first color, and the land taps for those two colors only.</summary>
    [Fact]
    public async Task EachCopyCirclesTwoColorsBeforeTheGame()
    {
        var ring = Make("Ring Glade", "Land", null, null, "As you create your deck, circle two of the colors below.\nThis land enters tapped.\n{T}: Add one mana of either of the circled colors.", """
            { "circlesTwoColors": true, "entersTapped": true }
            """);
        var duel = new Duel(new[] { ring, ring });
        var lands = duel.Game.State.GetPlayer(Duel.P0).Library.ToList();
        var picks = new Queue<string>(new[] { "Green", "Red", "Green", "Blue" });
        var offered = new List<IReadOnlyList<string>>();
        duel.Attacker.Option = (_, request) =>
        {
            offered.Add(request.Options);
            return request.Options.ToList().IndexOf(picks.Dequeue());
        };

        await duel.RunUntilTurn();

        Assert.Equal(4, offered.Count);
        Assert.DoesNotContain("Green", offered[1]);
        Assert.DoesNotContain("Green", offered[3]);
        Assert.Equal(new[] { ManaType.Red, ManaType.Green }, duel.Card(lands[0]).Definition.TapForMana);
        Assert.Equal(new[] { ManaType.Blue, ManaType.Green }, duel.Card(lands[1]).Definition.TapForMana);
    }

    /// <summary>"Take an extra turn after this one. At the beginning of that turn's end step, you lose the game.": the loss comes at the end step of the
    /// extra turn, not at the end step of the turn it was cast in.</summary>
    [Fact]
    public async Task TheLossComesAtTheEndStepOfTheExtraTurn()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Last Turn", "Sorcery", "{0}", null, "Take an extra turn after this one. At the beginning of that turn's end step, you lose the game.", """
            { "spell": { "effects": [{ "extraTurn": true, "atItsEndStep": { "effects": [{ "loseGame": true }], "text": "At the beginning of that turn's end step, you lose the game." } }], "text": "Take an extra turn after this one. At the beginning of that turn's end step, you lose the game." } }
            """));
        (int, Step, PlayerId)? lost = null;
        duel.Game.EventRaised += e => { if (e is PlayerLost l) lost = (duel.Game.State.TurnNumber, duel.Game.State.Step, l.Player); };
        duel.Attacker.Act = Steps(Cast(spell));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await duel.Game.RunAsync(cts.Token);

        Assert.NotNull(lost);
        Assert.Equal((2, Step.End, Duel.P0), lost.Value);
    }

    /// <summary>"{T}: Add one mana of any color. Whenever you tap this land for mana, you gain 1 life.": tapping this land triggers it, and tapping
    /// another land doesn't.</summary>
    [Fact]
    public async Task TappingTheLandItselfTriggersItAndAnotherLandDoesNot()
    {
        var duel = new Duel();
        var glade = duel.Add(Duel.P0, Make("Watch Glade", "Land", null, null, "{T}: Add one mana of any color. Whenever you tap this land for mana, you gain 1 life.", """
            { "tapForMana": "any", "abilities": [{ "trigger": "playerTapsLandForMana", "filter": { "self": true }, "effects": [{ "gainLife": 1 }], "text": "Whenever you tap this land for mana, you gain 1 life." }] }
            """));
        var forest = duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Act = Steps(
            legal => legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == glade),
            legal => legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == forest));

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }

    /// <summary>"Reveal your library. An opponent of yours chooses a creature card, a land card and a card that is neither: those go to your hand.": the
    /// opponent is asked for each kind that is in the library, and only the other kinds are asked when there is no creature.</summary>
    [Theory]
    [InlineData(true)] // a creature, a land and another card: three questions
    [InlineData(false)] // no creature: the land and the other card only
    public async Task TheOpponentChoosesOneCardOfEachKindInTheLibrary(bool withCreature)
    {
        var relic = Make("Dig Relic", "Artifact", "{0}", null, "", null);
        var duel = new Duel(withCreature ? new[] { Bear("Dig Bear"), GenericCards.Forest, relic } : new[] { GenericCards.Forest, relic });
        var dig = duel.InHand(Duel.P0, Make("Dig Deep", "Sorcery", "{0}", null, "Reveal your library. An opponent of yours chooses a creature card, a land card and a card that is neither: those go to your hand.", """
            { "spell": { "effects": [{ "revealLibraryOpponentChooses": [ { "types": ["creature"] }, { "types": ["land"] }, { "not": ["creature", "land"] } ] }], "text": "Reveal your library. An opponent of yours chooses a creature card, a land card and a card that is neither: those go to your hand." } }
            """));
        var offered = new List<string>();
        duel.Defender.Choose = (_, request) =>
        {
            offered.Add(string.Join(", ", request.Options.Select(o => o.Name)));
            return request.Options.Take(1).Select(o => o.Id).ToList();
        };
        duel.Attacker.Act = Steps(Cast(dig));

        await duel.RunUntilTurn();

        var expected = withCreature ? new[] { "Dig Bear", "Forest", "Dig Relic" } : new[] { "Forest", "Dig Relic" };
        Assert.Equal(expected, offered);
        Assert.Equal(expected.Order(), duel.Game.State.GetPlayer(Duel.P0).Hand.Select(id => duel.Card(id).Name).Order());
    }

    /// <summary>"Target opponent: return a random creature card from that player's graveyard to the battlefield under your control.": the only creature
    /// card in the opponent's graveyard enters under your control, and the non-creature stays.</summary>
    [Fact]
    public async Task ARandomCreatureOfTheOpponentsGraveyardEntersUnderYourControl()
    {
        var duel = new Duel();
        var fallen = PutInGraveyard(duel, Duel.P1, Bear("Fallen Bear"));
        var relic = PutInGraveyard(duel, Duel.P1, Make("Fallen Relic", "Artifact", "{0}", null, "", null));
        var grave = duel.InHand(Duel.P0, Make("Grave Hand", "Sorcery", "{0}", null, "Target opponent: return a random creature card from that player's graveyard to the battlefield under your control.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "reanimateRandom": 1, "filter": { "types": ["creature"] }, "from": "target" }], "text": "Target opponent: return a random creature card from that player's graveyard to the battlefield under your control." } }
            """));
        duel.Attacker.Act = Steps(Cast(grave));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Duel.P0, Zone.Graveyard), (duel.Card(fallen).Zone, duel.Card(fallen).Controller, duel.Card(relic).Zone));
    }

    /// <summary>"Put up to one land card from your graveyard on top of your library.": only land cards are offered, choosing one puts it on top, and
    /// choosing none moves nothing.</summary>
    [Theory]
    [InlineData(true)] // one land chosen: it is on top
    [InlineData(false)] // none chosen: nothing moves
    public async Task UpToOneLandCardFromTheGraveyardGoesOnTopOfTheLibrary(bool chooseOne)
    {
        var duel = new Duel();
        var forest = PutInGraveyard(duel, Duel.P0, GenericCards.Forest);
        PutInGraveyard(duel, Duel.P0, Bear("Fallen Bear"));
        var spell = duel.InHand(Duel.P0, Make("Tidy Up", "Sorcery", "{0}", null, "Put up to one land card from your graveyard on top of your library.", """
            { "spell": { "effects": [{ "graveyardToLibraryTop": 1, "filter": { "types": ["land"] }, "upTo": true }], "text": "Put up to one land card from your graveyard on top of your library." } }
            """));
        var offered = new List<string>();
        var before = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Name ?? ""));
            return chooseOne ? request.Options.Take(1).Select(o => o.Id).ToList() : new List<CardId>();
        };
        duel.Attacker.Act = Steps(legal =>
        {
            before = duel.Game.State.GetPlayer(Duel.P0).Library.ToList();
            return Cast(spell)(legal);
        });

        await duel.RunUntilTurn();

        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        Assert.Equal(new[] { "Forest" }, offered);
        Assert.Equal(chooseOne ? Zone.Library : Zone.Graveyard, duel.Card(forest).Zone);
        if (chooseOne) Assert.Equal(forest, library[0]);
        else Assert.Equal(before, library);
    }

    /// <summary>"Whenever a white instant or sorcery you cast causes you to gain life, you gain 1 life.": a white instant that gains life triggers it, and a
    /// red one that gains life doesn't.</summary>
    [Theory]
    [InlineData(true, 24)] // a white instant gains 3 life, and the trigger gains 1 more
    [InlineData(false, 23)] // a red instant gains 3 life, and nothing else
    public async Task ASpellThatGainsLifeTriggersOnlyForAWhiteOne(bool white, int expectedLife)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Life Keeper", "Enchantment", "{2}{W}", null, "Whenever a white instant or sorcery you cast causes you to gain life, you gain 1 life.", """
            { "abilities": [{ "trigger": "spellCausesYouToGainLife", "filter": { "types": ["instant", "sorcery"], "colors": ["W"] }, "effects": [{ "gainLife": 1 }], "text": "Whenever a white instant or sorcery you cast causes you to gain life, you gain 1 life." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Gift Spell", "Instant", white ? "{W}" : "{R}", null, "You gain 3 life.", """
            { "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }
            """));
        duel.Add(Duel.P0, white ? GenericCards.Plains : GenericCards.Mountain);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(expectedLife, Life(duel, Duel.P0));
    }

    /// <summary>"{0}: You gain 2 life.": life gained by an ability of a permanent doesn't trigger a white spell trigger.</summary>
    [Fact]
    public async Task LifeGainedByAnAbilityDoesNotTriggerTheSpellTrigger()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Life Keeper", "Enchantment", "{2}{W}", null, "Whenever a white instant or sorcery you cast causes you to gain life, you gain 1 life.", """
            { "abilities": [{ "trigger": "spellCausesYouToGainLife", "filter": { "types": ["instant", "sorcery"], "colors": ["W"] }, "effects": [{ "gainLife": 1 }], "text": "Whenever a white instant or sorcery you cast causes you to gain life, you gain 1 life." }] }
            """));
        var basin = duel.Add(Duel.P0, Make("Spring Basin", "Artifact", null, null, "{0}: You gain 2 life.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 2 }], "text": "{0}: You gain 2 life." }] }
            """));
        duel.Attacker.Act = Steps(legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == basin));

        await duel.RunUntilTurn();

        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"Exile each creature you control. At the beginning of the next combat, return those cards to the battlefield under their owners' control.":
    /// cast after combat, the creatures come back at the beginning of the next turn's combat, not before.</summary>
    [Fact]
    public async Task CreaturesExiledAfterCombatReturnAtTheNextTurnsCombat()
    {
        var duel = new Duel();
        var creatures = new[] { duel.Add(Duel.P0, Bear("Plain Bear")), duel.Add(Duel.P0, Bear("Plain Bear")) };
        var spell = duel.InHand(Duel.P0, Make("Pull Back", "Sorcery", "{0}", null, "Exile each creature you control. At the beginning of the next combat, return those cards to the battlefield under their owners' control.", """
            { "spell": { "effects": [
                { "exile": { "each": { "types": ["creature"], "controller": "you" } } },
                { "atNextCombatThisTurn": true, "anyTurn": true, "aboutAll": "exiled", "effects": [{ "reanimate": "batch", "ownerControl": true }], "text": "At the beginning of the next combat, return those cards to the battlefield under their owners' control." }
              ], "text": "Exile each creature you control. At the beginning of the next combat, return those cards to the battlefield under their owners' control." } }
            """));
        Zone[]? beforeCombat = null, atCombat = null;
        duel.Attacker.Act = (view, legal) => view.Step == Step.PostcombatMain && Cast(spell)(legal) is { } cast ? cast : PassPriority.Instance;
        duel.Defender.Act = (view, _) =>
        {
            if (duel.Game.State.Stack.Count == 0 && duel.Game.State.TurnNumber == 2 && view.Step == Step.PrecombatMain) beforeCombat ??= creatures.Select(id => duel.Card(id).Zone).ToArray();
            if (duel.Game.State.Stack.Count == 0 && duel.Game.State.TurnNumber == 2 && view.Step == Step.BeginCombat) atCombat ??= creatures.Select(id => duel.Card(id).Zone).ToArray();
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        Assert.Equal(new[] { Zone.Exile, Zone.Exile }, beforeCombat);
        Assert.Equal(new[] { Zone.Battlefield, Zone.Battlefield }, atCombat);
        Assert.All(creatures, id => Assert.Equal(Duel.P0, duel.Card(id).Controller));
    }

    /// <summary>"Equipped creature gets +X/+0, where X is its number of colors.": an equipped two-color creature gets +2/+0.</summary>
    [Fact]
    public async Task AnEquippedCreatureGetsPowerForEachColorItHas()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Duo Bear", "2/2", "{G}{U}"));
        duel.Game.SetupPermanent(Duel.P0, Make("Hue Blade", "Artifact — Equipment", "{1}", null, "Equipped creature gets +X/+0, where X is its number of colors.", """
            { "abilities": [{ "static": { "affects": "equipped", "pump": [{ "colorsOf": "affected" }, 0] }, "text": "Equipped creature gets +X/+0, where X is its number of colors." }] }
            """), bear);

        await duel.RunUntilTurn();

        Assert.Equal((4, 2), (duel.Card(bear).Power, duel.Card(bear).Toughness));
    }

    /// <summary>A static pump that reads the colors of the attached creature is rejected: only the affected creature's colors are read.</summary>
    [Fact]
    public void AStaticPumpReadingTheColorsOfTheAttachedCreatureIsRejected()
    {
        Assert.Throws<FormatException>(() => CardScriptParser.Parse("""
            { "abilities": [{ "static": { "affects": "equipped", "pump": [{ "colorsOf": "attached" }, 0] }, "text": "Equipped creature gets +X/+0, where X is its number of colors." }] }
            """));
    }

    /// <summary>Takes each step once, in order, as soon as it is legal; passes otherwise.</summary>
    private static Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Steps(params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps)
    {
        int next = 0;
        return (_, legal) =>
        {
            if (next < steps.Length && steps[next](legal) is { } action) { next++; return action; }
            return PassPriority.Instance;
        };
    }
}
