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
/// Vocabulary for a card that chooses two colors on enter and gains life for each chosen color a spell is, a card that names a card on enter that opponents can't
/// cast and that costs less for its controller, a creature that casts instants from the top of its library and copies them, a static lifelink for blockers and
/// blocked creatures, an exile cost paid with a spell on the stack, a discard cost of two cards with the same name, a pump for a blocking creature and a target that
/// lost life, a search for instants of several mana values, a land that untaps in another player's untap step, counterspells with an uncounterable clause and an
/// overload, a creature that ignores an opponent's hexproof, a hand reveal that gains life, a card exiled from a hand with its namesakes, two creatures put onto the
/// battlefield from the top of the libraries that fight, a creature that exiles cards from its hand and returns them, an enchantment that exiles the top cards of
/// the library and returns the namesakes it plays, a counter cost, a creature that gives its creatures an extra counter, an enter trigger that exiles an
/// opponent's creature, and an upkeep reveal that makes each player lose life. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class GuildsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"guilds-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Ability(CardId source, int index) =>
        legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source && a.Index == index);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Mana(CardId land) =>
        legal => legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == land);

    /// <summary>A two-player game: player 0 (the attacker seat) and player 1 (the defender seat), with lands only in the libraries unless a test gives its own cards.</summary>
    private sealed class Duel
    {
        public static readonly PlayerId P0 = new(0), P1 = new(1);

        public Seat Attacker { get; } = new();
        public Seat Defender { get; } = new();
        public Game Game { get; }

        /// <summary>The libraries: forests unless a test gives its own cards (the library is shuffled when the game starts), and the attacker's sideboard.</summary>
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, IReadOnlyList<CardDefinition>? sideboard = null, IEnumerable<CardDefinition>? defenderLibrary = null)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = 0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands, Sideboard: sideboard),
                new PlayerSetup("Defender", Defender, defenderLibrary?.ToList() ?? lands),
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

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static int HandSize(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Hand.Count;

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    private const string DrawScript = """
        { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
        """;

    /// <summary>"As this artifact enters, choose two colors." and "Whenever you cast a spell, if it's at least one of the chosen colors, you gain 1 life for each of
    /// the chosen colors it is.": the two colors chosen are blue and red; a blue and red spell gains 2 life.</summary>
    [Fact]
    public async Task CastingASpellOfBothChosenColorsGainsOneLifeForEachColor()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var broker = duel.InHand(Duel.P0, Make("Test Broker", "Artifact", "{2}", null, "As this artifact enters, choose two colors.\nWhenever you cast a spell, if it's at least one of the chosen colors, you gain 1 life for each of the chosen colors it is.", """
            { "chooseOnEnter": "twoColors", "abilities": [{ "trigger": "castSpell", "filter": { "chosenColors": true }, "effects": [{ "gainLife": "triggeredChosenColors" }], "text": "Whenever you cast a spell, if it's at least one of the chosen colors, you gain 1 life for each of the chosen colors it is." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Test Ritual", "Instant", "{0}", null, "Draw a card.", DrawScript, new[] { "U", "R" }));
        var picks = new Queue<string>(new[] { "Blue", "Red" });
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf(picks.Dequeue());
        // The spell is cast once the artifact is on the battlefield, so its trigger sees the chosen colors.
        duel.Attacker.Act = Steps(Cast(broker), legal => duel.Card(broker).Zone == Zone.Battlefield ? Cast(spell)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>The same artifact with a green spell: green is neither chosen color, so the trigger does nothing and no life is gained.</summary>
    [Fact]
    public async Task ASpellOfNoChosenColorGainsNoLife()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var broker = duel.InHand(Duel.P0, Make("Test Broker", "Artifact", "{2}", null, "As this artifact enters, choose two colors.\nWhenever you cast a spell, if it's at least one of the chosen colors, you gain 1 life for each of the chosen colors it is.", """
            { "chooseOnEnter": "twoColors", "abilities": [{ "trigger": "castSpell", "filter": { "chosenColors": true }, "effects": [{ "gainLife": "triggeredChosenColors" }], "text": "Whenever you cast a spell, if it's at least one of the chosen colors, you gain 1 life for each of the chosen colors it is." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Test Ritual", "Instant", "{0}", null, "Draw a card.", DrawScript, new[] { "G" }));
        var picks = new Queue<string>(new[] { "Blue", "Red" });
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf(picks.Dequeue());
        duel.Attacker.Act = Steps(Cast(broker), legal => duel.Card(broker).Zone == Zone.Battlefield ? Cast(spell)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P0));
    }

    /// <summary>"As this creature enters, choose a noncreature, nonland card name." and "Your opponents can't cast spells with the chosen name.": the opponent's copy of
    /// the named card is never offered once the creature is on the battlefield.</summary>
    [Fact]
    public async Task OpponentsCantCastACardWithTheChosenName()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Add(Duel.P0, GenericCards.Forest);
        var warden = duel.InHand(Duel.P0, Make("Test Warden", "Creature — Warden", "{2}{W}{U}", "2/4", "As this creature enters, choose a noncreature, nonland card name.\nYour opponents can't cast spells with the chosen name.\nSpells with the chosen name you cast cost {2} less to cast.", """
            { "chooseOnEnter": "noncreatureNonlandCardName", "opponentsCantCastChosenName": true, "abilities": [{ "spellCost": { "spells": { "chosenName": true }, "amount": 2 }, "text": "Spells with the chosen name you cast cost {2} less to cast." }] }
            """));
        var snare = Make("Test Snare", "Instant", "{0}", null, "Draw a card.", DrawScript);
        duel.InHand(Duel.P0, snare);
        var copy = duel.InHand(Duel.P1, snare);
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Test Snare");
        duel.Attacker.Act = Steps(Cast(warden));
        var offered = false;
        duel.Defender.Act = (_, legal) =>
        {
            offered |= duel.Card(warden).Zone == Zone.Battlefield && legal.OfType<CastSpell>().Any(c => c.Card == copy);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal((Zone.Battlefield, Zone.Hand), (duel.Card(warden).Zone, duel.Card(copy).Zone));
    }

    /// <summary>"Spells with the chosen name you cast cost {2} less to cast.": a Creature with the name chosen makes a {2}{U} spell of that name cost {U}, so one
    /// Island pays for it.</summary>
    [Fact]
    public async Task ASpellWithTheChosenNameCostsTwoLessToCast()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        var warden = duel.Add(Duel.P0, Make("Test Warden", "Creature — Warden", "{2}{W}{U}", "2/4", "As this creature enters, choose a noncreature, nonland card name.\nYour opponents can't cast spells with the chosen name.\nSpells with the chosen name you cast cost {2} less to cast.", """
            { "chooseOnEnter": "noncreatureNonlandCardName", "opponentsCantCastChosenName": true, "abilities": [{ "spellCost": { "spells": { "chosenName": true }, "amount": 2 }, "text": "Spells with the chosen name you cast cost {2} less to cast." }] }
            """));
        duel.Card(warden).ChosenName = "Test Snare";
        var snare = duel.InHand(Duel.P0, Make("Test Snare", "Instant", "{2}{U}", null, "Draw a card.", DrawScript));
        duel.Attacker.Act = Steps(Cast(snare));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(snare).Zone);
    }

    /// <summary>"Play with the top card of your library revealed." and "You may cast instant and sorcery spells from the top of your library.": an instant on top of
    /// the library is cast from there, and the copy made by "Whenever you cast an instant or sorcery spell from your library, copy it." draws a second card.</summary>
    [Fact]
    public async Task AnInstantCastFromTheTopOfTheLibraryIsCopied()
    {
        var draw = Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript);
        var duel = new Duel(Enumerable.Repeat(draw, 20));
        duel.Add(Duel.P0, Make("Test Seer", "Creature — Seer", "{4}{U}{R}", "2/4", "Play with the top card of your library revealed.\nYou may cast instant and sorcery spells from the top of your library.\nWhenever you cast an instant or sorcery spell from your library, copy it. You may choose new targets for the copy.", """
            { "playWithTopCardRevealed": true, "playFromLibraryTop": { "types": ["instant", "sorcery"] }, "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant", "sorcery"], "castFromLibrary": true }, "effects": [{ "copySpell": "triggered" }], "text": "Whenever you cast an instant or sorcery spell from your library, copy it. You may choose new targets for the copy." }] }
            """));
        duel.Attacker.Act = Steps(legal => legal.OfType<CastSpell>().FirstOrDefault());

        await duel.RunUntilTurn();

        Assert.Equal(2, HandSize(duel, Duel.P0));
    }

    /// <summary>The same creature with the instant cast from hand: the spell is not cast from the library, so it is not copied and one card is drawn.</summary>
    [Fact]
    public async Task AnInstantCastFromHandIsNotCopied()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Test Seer", "Creature — Seer", "{4}{U}{R}", "2/4", "Play with the top card of your library revealed.\nYou may cast instant and sorcery spells from the top of your library.\nWhenever you cast an instant or sorcery spell from your library, copy it. You may choose new targets for the copy.", """
            { "playWithTopCardRevealed": true, "playFromLibraryTop": { "types": ["instant", "sorcery"] }, "abilities": [{ "trigger": "castSpell", "filter": { "types": ["instant", "sorcery"], "castFromLibrary": true }, "effects": [{ "copySpell": "triggered" }], "text": "Whenever you cast an instant or sorcery spell from your library, copy it. You may choose new targets for the copy." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(1, HandSize(duel, Duel.P0));
    }

    /// <summary>"Creatures blocking or blocked by this creature have lifelink.": the opposing creature blocking this one gains its controller life from the damage it
    /// deals, and this creature itself gains nothing.</summary>
    [Fact]
    public async Task ACreatureBlockingThisGainsLifelink()
    {
        var duel = new Duel();
        var beast = duel.Add(Duel.P0, Make("Ridge Beast", "Creature — Beast", "{2}{W}{B}", "6/6", "Creatures blocking or blocked by this creature have lifelink.", """
            { "abilities": [{ "static": { "affects": "creatures", "filter": { "controller": "any", "blockingOrBlockedBySource": true }, "pump": [0, 0], "keywords": ["Lifelink"] }, "text": "Creatures blocking or blocked by this creature have lifelink." }] }
            """));
        var blocker = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(beast) ? new[] { new AttackDeclaration(beast, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, beast) };

        await duel.RunUntilTurn();

        Assert.Equal((22, 20), (Life(duel, Duel.P1), Life(duel, Duel.P0)));
    }

    /// <summary>The same creature with an unblocked attacker beside it: the unblocked creature is neither blocking nor blocked by this creature, so it has no
    /// lifelink and its controller gains nothing.</summary>
    [Fact]
    public async Task AnUnblockedAttackerOfTheSameControllerHasNoLifelink()
    {
        var duel = new Duel();
        var beast = duel.Add(Duel.P0, Make("Ridge Beast", "Creature — Beast", "{2}{W}{B}", "6/6", "Creatures blocking or blocked by this creature have lifelink.", """
            { "abilities": [{ "static": { "affects": "creatures", "filter": { "controller": "any", "blockingOrBlockedBySource": true }, "pump": [0, 0], "keywords": ["Lifelink"] }, "text": "Creatures blocking or blocked by this creature have lifelink." }] }
            """));
        var plain = duel.Add(Duel.P0, Bear("Plain Bear"));
        var blocker = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(beast)
            ? new[] { new AttackDeclaration(beast, defenders[0]), new AttackDeclaration(plain, defenders[0]) }
            : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, beast) };

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P0));
    }

    /// <summary>"Exile an instant or sorcery spell you control: Put two +1/+1 counters on this creature. (That spell won't resolve.)": the spell is exiled as the cost
    /// while it is on the stack, so it never resolves and nothing is drawn.</summary>
    [Fact]
    public async Task ExilingASpellOnTheStackPutsCountersAndTheSpellDoesNotResolve()
    {
        var duel = new Duel();
        var elemental = duel.Add(Duel.P0, Make("Test Elemental", "Creature — Elemental", "{U/R}", "1/2", "Exile an instant or sorcery spell you control: Put two +1/+1 counters on this creature. (That spell won't resolve.)", """
            { "abilities": [{ "cost": "{0}", "exileSpell": { "types": ["instant", "sorcery"] }, "effects": [{ "counters": 2, "what": "self" }], "text": "Exile an instant or sorcery spell you control: Put two +1/+1 counters on this creature." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.Act = Steps(Cast(spell), Ability(elemental, 0));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Exile, 2, 0), (duel.Card(spell).Zone, duel.Card(elemental).CounterCount(CounterKind.PlusOnePlusOne), HandSize(duel, Duel.P0)));
    }

    /// <summary>"Discard two nonland cards with the same name: Draw four cards.": two copies of one card are discarded and four cards are drawn, so the hand holds four.</summary>
    [Fact]
    public async Task DiscardingTwoCardsWithTheSameNameDrawsFour()
    {
        var duel = new Duel();
        var sphinx = duel.Add(Duel.P0, Make("Test Sphinx", "Creature — Sphinx", "{4}{U}{U}", "5/6", "Discard two nonland cards with the same name: Draw four cards.", """
            { "abilities": [{ "cost": "discard:2", "discardFilter": { "not": ["land"] }, "discardSameName": true, "effects": [{ "draw": 4 }], "text": "Discard two nonland cards with the same name: Draw four cards." }] }
            """));
        var scroll = Make("Test Scroll", "Sorcery", "{0}", null, "Draw a card.", DrawScript);
        duel.InHand(Duel.P0, scroll);
        duel.InHand(Duel.P0, scroll);
        duel.Attacker.Act = Steps(Ability(sphinx, 0));

        await duel.RunUntilTurn();

        Assert.Equal(4, HandSize(duel, Duel.P0));
    }

    /// <summary>The same ability with two cards of different names in hand: they have no name in common, so the ability is never offered.</summary>
    [Fact]
    public async Task TheDiscardAbilityIsNotOfferedForCardsWithDifferentNames()
    {
        var duel = new Duel();
        var sphinx = duel.Add(Duel.P0, Make("Test Sphinx", "Creature — Sphinx", "{4}{U}{U}", "5/6", "Discard two nonland cards with the same name: Draw four cards.", """
            { "abilities": [{ "cost": "discard:2", "discardFilter": { "not": ["land"] }, "discardSameName": true, "effects": [{ "draw": 4 }], "text": "Discard two nonland cards with the same name: Draw four cards." }] }
            """));
        duel.InHand(Duel.P0, Make("Test Scroll", "Sorcery", "{0}", null, "Draw a card.", DrawScript));
        duel.InHand(Duel.P0, Make("Test Letter", "Sorcery", "{0}", null, "Draw a card.", DrawScript));
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == sphinx);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal(2, HandSize(duel, Duel.P0));
    }

    /// <summary>"{B}{R}: Target blocking creature gets -1/-1 until end of turn.": a 1/1 blocker that the attacker's zero power leaves alive dies to the -1/-1.</summary>
    [Fact]
    public async Task ThePumpTargetsABlockingCreature()
    {
        var duel = new Duel();
        var shaman = duel.Add(Duel.P0, Make("Test Shaman", "Creature — Shaman", "{B}{R}", "2/2", "{B}{R}: Target blocking creature gets -1/-1 until end of turn.\n{B}{R}: Target player who lost life this turn loses 1 life.", """
            { "abilities": [{ "cost": "{B}{R}", "targets": [{ "kind": "creature", "controller": "any", "filter": { "blocking": true }, "text": "target blocking creature" }], "effects": [{ "pump": [-1, -1], "what": "target" }], "text": "{B}{R}: Target blocking creature gets -1/-1 until end of turn." }, { "cost": "{B}{R}", "targets": [{ "kind": "player", "controller": "any", "lostLifeThisTurn": true, "text": "target player who lost life this turn" }], "effects": [{ "loseLife": 1, "who": "target" }], "text": "{B}{R}: Target player who lost life this turn loses 1 life." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var wisp = duel.Add(Duel.P0, Bear("Plain Wisp", "0/2", "{0}"));
        var mite = duel.Add(Duel.P1, Bear("Guard Mite", "1/1"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(wisp) ? new[] { new AttackDeclaration(wisp, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(mite, wisp) };
        duel.Attacker.Act = Steps(Ability(shaman, 0));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(mite).Zone);
    }

    /// <summary>"{B}{R}: Target player who lost life this turn loses 1 life.": after combat damage has taken 2 life from the opponent, the ability targets that player
    /// and takes 1 more, down to 17.</summary>
    [Fact]
    public async Task ThePumpTargetsAPlayerWhoLostLifeThisTurn()
    {
        var duel = new Duel();
        var shaman = duel.Add(Duel.P0, Make("Test Shaman", "Creature — Shaman", "{B}{R}", "2/2", "{B}{R}: Target blocking creature gets -1/-1 until end of turn.\n{B}{R}: Target player who lost life this turn loses 1 life.", """
            { "abilities": [{ "cost": "{B}{R}", "targets": [{ "kind": "creature", "controller": "any", "filter": { "blocking": true }, "text": "target blocking creature" }], "effects": [{ "pump": [-1, -1], "what": "target" }], "text": "{B}{R}: Target blocking creature gets -1/-1 until end of turn." }, { "cost": "{B}{R}", "targets": [{ "kind": "player", "controller": "any", "lostLifeThisTurn": true, "text": "target player who lost life this turn" }], "effects": [{ "loseLife": 1, "who": "target" }], "text": "{B}{R}: Target player who lost life this turn loses 1 life." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = Steps(legal => Ability(shaman, 1)(legal));

        await duel.RunUntilTurn();

        Assert.Equal(17, Life(duel, Duel.P1));
    }

    /// <summary>"Search your library for an instant card with mana value 3, reveal it, and put it into your hand. Then repeat this process for instant cards with mana
    /// values 2 and 1. Then shuffle.": one instant of each mana value comes into hand, and the creature of mana value 3 stays in the library.</summary>
    [Fact]
    public async Task ASearchTakesOneInstantOfEachManaValue()
    {
        var library = new[]
        {
            Make("Test Trick", "Instant", "{2}{U}", null, "Draw a card.", DrawScript),
            Make("Test Flash", "Instant", "{1}{U}", null, "Draw a card.", DrawScript),
            Make("Test Snap", "Instant", "{U}", null, "Draw a card.", DrawScript),
            Make("Test Hulk", "Creature — Hulk", "{2}{U}", "3/3", "", null),
        };
        var duel = new Duel(library.Concat(Enumerable.Repeat(GenericCards.Forest, 20)));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 6);
        var spell = duel.InHand(Duel.P0, Make("Test Search", "Instant", "{5}{U}{R}", null, "Search your library for an instant card with mana value 3, reveal it, and put it into your hand. Then repeat this process for instant cards with mana values 2 and 1. Then shuffle.", """
            { "spell": { "effects": [{ "search": { "types": ["instant"], "minManaValue": 3, "maxManaValue": 3 }, "to": "hand", "reveal": true, "noShuffle": true }, { "search": { "types": ["instant"], "minManaValue": 2, "maxManaValue": 2 }, "to": "hand", "reveal": true, "noShuffle": true }, { "search": { "types": ["instant"], "minManaValue": 1, "maxManaValue": 1 }, "to": "hand", "reveal": true }], "text": "Search your library for an instant card with mana value 3, reveal it, and put it into your hand. Then repeat this process for instant cards with mana values 2 and 1. Then shuffle." } }
            """));
        // Each search has exactly one matching card, so the searching player takes it.
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var names = duel.Game.State.GetPlayer(Duel.P0).Hand.Select(id => duel.Card(id).Name).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Test Flash", "Test Snap", "Test Trick" }, names);
    }

    /// <summary>"Enchanted land has \"Untap this land during each other player's untap step.\"": the enchanted land, tapped in its controller's turn, untaps in the other
    /// player's untap step, and the plain Mountain beside it does not.</summary>
    [Fact]
    public async Task AnEnchantedLandUntapsInAnotherPlayersUntapStep()
    {
        var duel = new Duel();
        var enchanted = duel.Add(Duel.P0, GenericCards.Mountain);
        var plain = duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Game.SetupPermanent(Duel.P0, Make("Tethered Grove", "Enchantment — Aura", "{G}", null, "Enchant land\nEnchanted land has \"Untap this land during each other player's untap step.\"", """
            { "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0], "grantsUntapDuringOthersUntapSteps": true }, "text": "Enchanted land has \"Untap this land during each other player's untap step.\"" }] }
            """), enchanted);
        duel.Attacker.Act = Steps(Mana(enchanted), Mana(plain));
        var turn = 0;
        var untapped = new List<(int Turn, CardId Card)>();
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan t) turn = t.TurnNumber;
            if (e is PermanentUntapped u) untapped.Add((turn, u.Card));
        };

        await duel.RunUntilTurn(3);

        Assert.Contains((2, enchanted), untapped);
        Assert.DoesNotContain((2, plain), untapped);
    }

    /// <summary>"Counter target spell you don't control.": a spell of the opponent's is countered, so its draw never happens.</summary>
    [Fact]
    public async Task ACounterSpellCountersTheOpponentsSpell()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var counter = duel.InHand(Duel.P0, Rebuke());
        var draw = duel.InHand(Duel.P1, Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.YesNo = (_, _) => false;
        duel.Attacker.Act = Steps(Cast(counter));
        duel.Defender.Act = Steps(Cast(draw));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Graveyard, 0), (duel.Card(draw).Zone, duel.Card(counter).Zone, HandSize(duel, Duel.P1)));
    }

    /// <summary>"This spell can't be countered.": the opponent answers the counter with a counter of its own, which can't counter this one; this counter then
    /// counters the opponent's draw, so the opponent draws nothing.</summary>
    [Fact]
    public async Task ACounterSpellCantBeCountered()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Add(Duel.P1, GenericCards.Island);
        duel.Add(Duel.P1, GenericCards.Island);
        duel.Add(Duel.P1, GenericCards.Mountain);
        var counter = duel.InHand(Duel.P0, Rebuke());
        var rebuke = duel.InHand(Duel.P1, Rebuke());
        var draw = duel.InHand(Duel.P1, Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.YesNo = (_, _) => false;
        duel.Attacker.Act = Steps(Cast(counter));
        // The opponent's counter is cast once this player's counter is on the stack (the draw is the first spell).
        duel.Defender.Act = Steps(Cast(draw), legal => duel.Game.State.Stack.Count >= 2 ? Cast(rebuke)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Graveyard, Zone.Graveyard, 0), (duel.Card(draw).Zone, duel.Card(counter).Zone, duel.Card(rebuke).Zone, HandSize(duel, Duel.P1)));
    }

    /// <summary>"Overload {1}{U}{U}{R}": cast for the overload cost, the spell is overloaded and counters each spell the opponent controls, so both draws are
    /// countered.</summary>
    [Fact]
    public async Task AnOverloadedCounterCountersEachSpellTheOpponentControls()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Add(Duel.P0, GenericCards.Plains);
        var counter = duel.InHand(Duel.P0, Rebuke());
        var draw = Make("Test Draw", "Instant", "{0}", null, "Draw a card.", DrawScript);
        var first = duel.InHand(Duel.P1, draw);
        var second = duel.InHand(Duel.P1, draw);
        duel.Attacker.YesNo = (_, _) => true;
        duel.Attacker.Act = Steps(legal => duel.Game.State.Stack.Count >= 2 ? Cast(counter)(legal) : null);
        duel.Defender.Act = Steps(Cast(first), Cast(second));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Graveyard, 0), (duel.Card(first).Zone, duel.Card(second).Zone, HandSize(duel, Duel.P1)));
    }

    /// <summary>"Creatures your opponents control with hexproof can be the targets of spells and abilities you control as though they didn't have hexproof.": a
    /// spell of this player's destroys the opponent's hexproof creature.</summary>
    [Fact]
    public async Task AHexproofCreatureOfAnOpponentCanBeTargeted()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ward Relic", "Artifact", "{1}", null, "Creatures your opponents control with hexproof can be the targets of spells and abilities you control as though they didn't have hexproof.", """
            { "ignoresOpponentsHexproof": "creatures" }
            """));
        duel.Add(Duel.P0, GenericCards.Mountain);
        var ward = duel.Add(Duel.P1, Make("Guard Ward", "Creature — Ward", "{1}{G}", "2/2", "Hexproof", null, null, "Hexproof"));
        var zap = duel.InHand(Duel.P0, Make("Test Zap", "Instant", "{R}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        duel.Attacker.Act = Steps(Cast(zap));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(ward).Zone);
    }

    /// <summary>The same spell without the relic: the opponent's hexproof creature can't be targeted, so the spell is never cast and the creature stays.</summary>
    [Fact]
    public async Task AHexproofCreatureOfAnOpponentCantBeTargetedWithoutTheRelic()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Mountain);
        var ward = duel.Add(Duel.P1, Make("Guard Ward", "Creature — Ward", "{1}{G}", "2/2", "Hexproof", null, null, "Hexproof"));
        var zap = duel.InHand(Duel.P0, Make("Test Zap", "Instant", "{R}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        duel.Attacker.Act = Steps(Cast(zap));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Hand), (duel.Card(ward).Zone, duel.Card(zap).Zone));
    }

    /// <summary>"Target player reveals their hand. You gain life equal to the number of cards in that player's hand.": the opponent's three cards are revealed and
    /// this player gains 3 life.</summary>
    [Fact]
    public async Task TheTargetPlayersHandIsRevealedAndYouGainLifeForEachCardInIt()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Island);
        var spell = duel.InHand(Duel.P0, Make("Test Gaze", "Sorcery", "{W}{U}", null, "Target player reveals their hand. You gain life equal to the number of cards in that player's hand.", """
            { "spell": { "targets": ["player"], "effects": [{ "lookAtHand": "target", "reveal": true }, { "gainLife": "targetHandSize" }], "text": "Target player reveals their hand. You gain life equal to the number of cards in that player's hand." } }
            """));
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P1, GenericCards.Forest);
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        var revealed = new List<CardId>();
        duel.Game.EventRaised += e => { if (e is HandRevealed r && r.Player == Duel.P1) revealed.AddRange(r.Cards); };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((3, 23), (revealed.Count, Life(duel, Duel.P0)));
    }

    /// <summary>"You choose up to X nonland cards from it and exile them. For each card exiled this way, search that player's graveyard, hand, and library for any number
    /// of cards with the same name as that card and exile them.": with X of 1, the one nonland card in the opponent's hand is exiled with its namesake from the
    /// graveyard, and the land stays in hand.</summary>
    [Fact]
    public async Task ACardExiledFromAHandTakesItsNamesakesOutOfTheOpponentsZones()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Lands(Duel.P0, 3);
        var note = Make("Guard Note", "Sorcery", "{1}", null, "Draw a card.", DrawScript);
        var chosen = duel.InHand(Duel.P1, note);
        var namesake = PutInGraveyard(duel, Duel.P1, note);
        var land = duel.InHand(Duel.P1, GenericCards.Forest);
        var spell = duel.InHand(Duel.P0, Make("Test Purge", "Sorcery", "{X}{2}{U}{B}", null, "Target opponent reveals their hand. You choose up to X nonland cards from it and exile them. For each card exiled this way, search that player's graveyard, hand, and library for any number of cards with the same name as that card and exile them. Then that player shuffles.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "discardChosen": "target", "filter": { "not": ["land"] }, "countFrom": "X", "upTo": true, "optional": true, "exileInstead": true }, { "namesakesOfExiled": "target" }], "text": "Target opponent reveals their hand. You choose up to X nonland cards from it and exile them. For each card exiled this way, search that player's graveyard, hand, and library for any number of cards with the same name as that card and exile them. Then that player shuffles." } }
            """));
        duel.Attacker.Number = (_, _) => 1;
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Exile, Zone.Exile, Zone.Hand), (duel.Card(chosen).Zone, duel.Card(namesake).Zone, duel.Card(land).Zone));
    }

    /// <summary>"At the beginning of your upkeep, target opponent reveals the top three cards of their library, may put a creature card from among them onto the
    /// battlefield, then puts the rest into their graveyard. ... If two creatures are put onto the battlefield this way, those creatures fight each other.": both
    /// players put a 2/2 onto the battlefield, so the two fight and both die.</summary>
    [Fact]
    public async Task TwoCreaturesPutOntoTheBattlefieldFightEachOther()
    {
        var bears = Enumerable.Range(0, 20).Select(_ => Bear("Guard Bear")).ToList();
        var duel = new Duel(bears, null, bears);
        duel.Add(Duel.P0, Make("Test Pit", "Enchantment", "{5}{R}", null, "At the beginning of your upkeep, target opponent reveals the top three cards of their library, may put a creature card from among them onto the battlefield, then puts the rest into their graveyard. You do the same with the top three cards of your library. If two creatures are put onto the battlefield this way, those creatures fight each other.", """
            { "abilities": [{ "trigger": "upkeep", "targets": ["opponent"], "effects": [{ "revealTopMayPut": 3, "filter": { "types": ["creature"] }, "who": "target" }, { "revealTopMayPut": 3, "filter": { "types": ["creature"] }, "who": "you" }, { "enteredFightEachOther": true }], "text": "At the beginning of your upkeep, target opponent reveals the top three cards of their library, may put a creature card from among them onto the battlefield, then puts the rest into their graveyard. You do the same with the top three cards of your library. If two creatures are put onto the battlefield this way, those creatures fight each other." }] }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Defender.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();

        // The first upkeep is player 0's first turn, and the trigger happens in it.
        await duel.RunUntilTurn();

        var onBattlefield = duel.Game.State.Cards.Values.Count(c => c.Name == "Guard Bear" && c.Zone == Zone.Battlefield);
        Assert.Equal(0, onBattlefield);
    }

    /// <summary>The same enchantment when the opponent declines: only this player's creature is put onto the battlefield, so nothing fights and it stays.</summary>
    [Fact]
    public async Task ACreatureNotPutByTheOpponentDoesNotFight()
    {
        var bears = Enumerable.Range(0, 20).Select(_ => Bear("Guard Bear")).ToList();
        var duel = new Duel(bears, null, bears);
        duel.Add(Duel.P0, Make("Test Pit", "Enchantment", "{5}{R}", null, "At the beginning of your upkeep, target opponent reveals the top three cards of their library, may put a creature card from among them onto the battlefield, then puts the rest into their graveyard. You do the same with the top three cards of your library. If two creatures are put onto the battlefield this way, those creatures fight each other.", """
            { "abilities": [{ "trigger": "upkeep", "targets": ["opponent"], "effects": [{ "revealTopMayPut": 3, "filter": { "types": ["creature"] }, "who": "target" }, { "revealTopMayPut": 3, "filter": { "types": ["creature"] }, "who": "you" }, { "enteredFightEachOther": true }], "text": "At the beginning of your upkeep, target opponent reveals the top three cards of their library, may put a creature card from among them onto the battlefield, then puts the rest into their graveyard. You do the same with the top three cards of your library. If two creatures are put onto the battlefield this way, those creatures fight each other." }] }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Defender.Choose = (_, _) => Array.Empty<CardId>();

        // The first upkeep is player 0's first turn, and the trigger happens in it.
        await duel.RunUntilTurn();

        var onBattlefield = duel.Game.State.Cards.Values.Where(c => c.Name == "Guard Bear" && c.Zone == Zone.Battlefield).ToList();
        Assert.Equal(new[] { Duel.P0 }, onBattlefield.Select(c => c.Owner));
    }

    /// <summary>"{T}: Draw a card, then exile a card from your hand face down." and "{U}{B}, {T}: Return a card exiled with this creature to its owner's hand.":
    /// the first ability exiles one card from hand, so one card is exiled and one stays in hand.</summary>
    [Fact]
    public async Task ATapAbilityExilesACardFromHandFaceDown()
    {
        var duel = new Duel();
        var spy = duel.Add(Duel.P0, Make("Test Spy", "Creature — Rogue", "{1}{U}{B}", "0/3", "{T}: Draw a card, then exile a card from your hand face down.\nYou may look at cards exiled with this creature.\n{U}{B}, {T}: Return a card exiled with this creature to its owner's hand.", """
            { "mayLookAtExiledWithThis": true, "abilities": [{ "cost": "{T}", "effects": [{ "draw": 1 }, { "exileFromOwnHand": 1, "faceDown": true, "linked": true }], "text": "{T}: Draw a card, then exile a card from your hand face down." }, { "cost": "{U}{B}, {T}", "effects": [{ "exiledWithThisToHand": {} }], "text": "{U}{B}, {T}: Return a card exiled with this creature to its owner's hand." }] }
            """));
        duel.InHand(Duel.P0, Make("Test Note", "Sorcery", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Attacker.Act = Steps(Ability(spy, 0));

        await duel.RunUntilTurn();

        var exiled = duel.Game.State.Cards.Values.Count(c => c.Owner == Duel.P0 && c.Zone == Zone.Exile);
        Assert.Equal((1, 1), (exiled, HandSize(duel, Duel.P0)));
    }

    /// <summary>The same creature returns the exiled card on a later turn: "{U}{B}, {T}: Return a card exiled with this creature to its owner's hand." leaves no card
    /// exiled, and the hand holds the card back.</summary>
    [Fact]
    public async Task ASecondAbilityReturnsTheExiledCardToHand()
    {
        var duel = new Duel();
        var spy = duel.Add(Duel.P0, Make("Test Spy", "Creature — Rogue", "{1}{U}{B}", "0/3", "{T}: Draw a card, then exile a card from your hand face down.\nYou may look at cards exiled with this creature.\n{U}{B}, {T}: Return a card exiled with this creature to its owner's hand.", """
            { "mayLookAtExiledWithThis": true, "abilities": [{ "cost": "{T}", "effects": [{ "draw": 1 }, { "exileFromOwnHand": 1, "faceDown": true, "linked": true }], "text": "{T}: Draw a card, then exile a card from your hand face down." }, { "cost": "{U}{B}, {T}", "effects": [{ "exiledWithThisToHand": {} }], "text": "{U}{B}, {T}: Return a card exiled with this creature to its owner's hand." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.InHand(Duel.P0, Make("Test Note", "Sorcery", "{0}", null, "Draw a card.", DrawScript));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        var drew = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!drew && Ability(spy, 0)(legal) is { } draw) { drew = true; return draw; }
            if (drew && Ability(spy, 1)(legal) is { } back) return back;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(4);

        var exiled = duel.Game.State.Cards.Values.Count(c => c.Owner == Duel.P0 && c.Zone == Zone.Exile);
        Assert.Equal(0, exiled);
    }

    /// <summary>"When this enchantment enters, exile the top five cards of your library.": five cards of the library are exiled with the enchantment as it enters.</summary>
    [Fact]
    public async Task AnEnchantmentEntersExilingTheTopFiveCardsOfTheLibrary()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 4);
        var vault = duel.InHand(Duel.P0, VaultCard());
        duel.Attacker.Act = Steps(Cast(vault));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, 5), (duel.Card(vault).Zone, duel.Game.State.Cards.Values.Count(c => c.Owner == Duel.P0 && c.Zone == Zone.Exile)));
    }

    /// <summary>"Whenever you play a card with the same name as one of the exiled cards, you may put one of those cards with that name into its owner's hand.": a
    /// played Forest gets one of the exiled Forests back into hand, and the enchantment stays since cards remain exiled with it.</summary>
    [Fact]
    public async Task PlayingACardWithAnExiledNameReturnsOneOfThemToHand()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 4);
        var vault = duel.InHand(Duel.P0, VaultCard());
        var forest = duel.InHand(Duel.P0, GenericCards.Forest);
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(o => o.Id).ToList();
        duel.Attacker.Act = Steps(Cast(vault), legal => duel.Game.State.Stack.Count == 0 && duel.Card(vault).Zone == Zone.Battlefield ? PlayLand(forest)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, 4, 1), (duel.Card(vault).Zone, duel.Game.State.Cards.Values.Count(c => c.Owner == Duel.P0 && c.Zone == Zone.Exile), HandSize(duel, Duel.P0)));
    }

    /// <summary>"Remove a +1/+1 counter from a creature you control: Draw a card." paid with "{G}{U}": the counter is removed as a cost, and one card is drawn.</summary>
    [Fact]
    public async Task RemovingACounterAsACostDrawsACard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Island);
        var elf = duel.Add(Duel.P0, Make("Test Duo", "Creature — Elf Scout", "{G}{U}", "2/2", "{G}{U}: This turn, each creature you control enters with an additional +1/+1 counter on it.\n{G}{U}, Remove a +1/+1 counter from a creature you control: Draw a card.", """
            { "abilities": [{ "cost": "{G}{U}", "effects": [{ "yourCreaturesEnterWithCountersThisTurn": 1 }], "text": "{G}{U}: This turn, each creature you control enters with an additional +1/+1 counter on it." }, { "cost": "{G}{U}, removePlusOneCounterFrom:creature", "effects": [{ "draw": 1 }], "text": "{G}{U}, Remove a +1/+1 counter from a creature you control: Draw a card." }] }
            """));
        duel.Card(elf).Counters[CounterKind.PlusOnePlusOne] = 1;
        duel.Attacker.Act = Steps(Ability(elf, 1));

        await duel.RunUntilTurn();

        Assert.Equal((0, 1), (duel.Card(elf).CounterCount(CounterKind.PlusOnePlusOne), HandSize(duel, Duel.P0)));
    }

    /// <summary>"{G}{U}: This turn, each creature you control enters with an additional +1/+1 counter on it.": a creature cast after the ability enters with one
    /// +1/+1 counter.</summary>
    [Fact]
    public async Task CreaturesEnterWithAnExtraCounterThisTurn()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Island);
        var elf = duel.Add(Duel.P0, Make("Test Duo", "Creature — Elf Scout", "{G}{U}", "2/2", "{G}{U}: This turn, each creature you control enters with an additional +1/+1 counter on it.\n{G}{U}, Remove a +1/+1 counter from a creature you control: Draw a card.", """
            { "abilities": [{ "cost": "{G}{U}", "effects": [{ "yourCreaturesEnterWithCountersThisTurn": 1 }], "text": "{G}{U}: This turn, each creature you control enters with an additional +1/+1 counter on it." }, { "cost": "{G}{U}, removePlusOneCounterFrom:creature", "effects": [{ "draw": 1 }], "text": "{G}{U}, Remove a +1/+1 counter from a creature you control: Draw a card." }] }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear", "2/2", "{0}"));
        duel.Attacker.Act = Steps(Ability(elf, 0), Cast(bear));

        await duel.RunUntilTurn();

        Assert.Equal(1, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"When this creature enters, for each opponent, exile up to one target creature that player controls and that player gains life equal to its power.":
    /// the opponent's 2/2 is exiled and the opponent gains 2 life.</summary>
    [Fact]
    public async Task AnEnterTriggerExilesAnOpponentsCreatureAndTheyGainLifeEqualToItsPower()
    {
        var duel = new Duel();
        for (int i = 0; i < 7; i++) duel.Add(Duel.P0, GenericCards.Plains);
        var champion = duel.InHand(Duel.P0, Make("Dawn Champion", "Creature — Champion", "{5}{W}{W}", "4/7", "When this creature enters, for each opponent, exile up to one target creature that player controls and that player gains life equal to its power.", """
            { "abilities": [{ "trigger": "enters", "targets": [{ "kind": "creature", "controller": "opponent", "optional": true, "perPlayer": true, "text": "up to one target creature that player controls" }], "effects": [{ "exile": "eachTarget" }, { "forEachTarget": [{ "gainLife": { "power": "target" }, "who": "targetController" }] }], "text": "When this creature enters, for each opponent, exile up to one target creature that player controls and that player gains life equal to its power." }] }
            """));
        var guard = duel.Add(Duel.P1, Bear("Guard Bear"));
        int asked = 0;
        duel.Attacker.Targets = (_, request) =>
        {
            asked = request.Specs.Count;
            return new[] { request.LegalAt(0).First(t => t.Card == guard) };
        };
        duel.Attacker.Act = Steps(Cast(champion));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(champion).Zone);
        Assert.Equal(1, asked); // nothing to choose for the player whose creatures can't be targeted
        Assert.Equal((Zone.Exile, 22), (duel.Card(guard).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>The same trigger when this player chooses no target: "up to one" allows none, so the opponent's creature stays and no life is gained.</summary>
    [Fact]
    public async Task AnEnterTriggerWithNoTargetChangesNothing()
    {
        var duel = new Duel();
        for (int i = 0; i < 7; i++) duel.Add(Duel.P0, GenericCards.Plains);
        var champion = duel.InHand(Duel.P0, Make("Dawn Champion", "Creature — Champion", "{5}{W}{W}", "4/7", "When this creature enters, for each opponent, exile up to one target creature that player controls and that player gains life equal to its power.", """
            { "abilities": [{ "trigger": "enters", "targets": [{ "kind": "creature", "controller": "opponent", "optional": true, "perPlayer": true, "text": "up to one target creature that player controls" }], "effects": [{ "exile": "eachTarget" }, { "forEachTarget": [{ "gainLife": { "power": "target" }, "who": "targetController" }] }], "text": "When this creature enters, for each opponent, exile up to one target creature that player controls and that player gains life equal to its power." }] }
            """));
        var guard = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Targets = (_, request) => request.Specs.Select(_ => default(Arcanum.Engine.Abilities.Target)!).ToList();
        duel.Attacker.Act = Steps(Cast(champion));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, 20), (duel.Card(guard).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>"At the beginning of your upkeep, each player reveals the top card of their library, loses life equal to that card's mana value, then puts it into their
    /// hand.": the opponent's top card has mana value 3, so the opponent goes down to 17 and holds it, while this player's Forest costs nothing.</summary>
    [Fact]
    public async Task EachPlayerRevealsTheTopCardAndLosesLifeEqualToItsManaValue()
    {
        var bears = Enumerable.Range(0, 20).Select(_ => Bear("Guard Bear", "2/2", "{2}{G}")).ToList();
        var duel = new Duel(null, null, bears);
        duel.Add(Duel.P0, Make("Test Oracle", "Creature — Vampire Scholar", "{2}{U}{B}", "4/4", "At the beginning of your upkeep, each player reveals the top card of their library, loses life equal to that card's mana value, then puts it into their hand.", """
            { "abilities": [{ "trigger": "upkeep", "effects": [{ "revealTopLoseLifeToHand": "everyone" }], "text": "At the beginning of your upkeep, each player reveals the top card of their library, loses life equal to that card's mana value, then puts it into their hand." }] }
            """));

        // The first upkeep is player 0's first turn; player 1 has not drawn yet when turn 2 begins.
        await duel.RunUntilTurn();

        Assert.Equal((17, 1, 20), (Life(duel, Duel.P1), HandSize(duel, Duel.P1), Life(duel, Duel.P0)));
    }

    /// <summary>"This spell can't be countered." "Counter target spell you don't control." and its overload, as one card for the counter tests.</summary>
    private static CardDefinition Rebuke() => Make("Test Rebuke", "Instant", "{U}{U}{R}", null, "This spell can't be countered.\nCounter target spell you don't control.\nOverload {1}{U}{U}{R} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")", """
        { "uncounterable": true, "spell": { "targets": [{ "kind": "spell", "controller": "opponent", "text": "target spell you don't control" }], "effects": [{ "counter": "target" }], "text": "Counter target spell you don't control." }, "overload": "{1}{U}{U}{R}", "overloaded": { "effects": [{ "counterAllOfOpponents": true, "spellsOnly": true }], "text": "Counter each spell you don't control." } }
        """);

    /// <summary>The enchantment with its enter exile and its two "same name" abilities, one for a land played and one for a spell cast.</summary>
    private static CardDefinition VaultCard() => Make("Test Vault", "Enchantment", "{4}{U}", null, "When this enchantment enters, exile the top five cards of your library.\nWhenever you play a card with the same name as one of the exiled cards, you may put one of those cards with that name into its owner's hand. Then if there are no cards exiled with this enchantment, sacrifice it. If you do, take an extra turn after this one.", """
        { "abilities": [{ "trigger": "enters", "effects": [{ "exileTop": 5, "linked": true }], "text": "When this enchantment enters, exile the top five cards of your library." }, { "trigger": "youPlayLand", "filter": { "sameNameAsExiledWithSource": true }, "effects": [{ "may": "Put one of the exiled cards with that name into its owner's hand?", "effects": [{ "exiledWithThisToHand": { "sameNameAsTriggered": true } }] }, { "if": { "not": "cardsExiledWithThis" }, "then": [{ "sacrificeIt": "self" }, { "if": "youSacrificed", "then": [{ "extraTurn": true }] }] }], "text": "Whenever you play a card with the same name as one of the exiled cards, you may put one of those cards with that name into its owner's hand. Then if there are no cards exiled with this enchantment, sacrifice it. If you do, take an extra turn after this one." }, { "trigger": "castSpell", "filter": { "sameNameAsExiledWithSource": true }, "effects": [{ "may": "Put one of the exiled cards with that name into its owner's hand?", "effects": [{ "exiledWithThisToHand": { "sameNameAsTriggered": true } }] }, { "if": { "not": "cardsExiledWithThis" }, "then": [{ "sacrificeIt": "self" }, { "if": "youSacrificed", "then": [{ "extraTurn": true }] }] }], "text": "Whenever you play a card with the same name as one of the exiled cards, you may put one of those cards with that name into its owner's hand. Then if there are no cards exiled with this enchantment, sacrifice it. If you do, take an extra turn after this one." }] }
        """);

    /// <summary>Plays a land from hand.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> PlayLand(CardId card) => legal => legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == card);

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
