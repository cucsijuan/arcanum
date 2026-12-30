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
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Data.Tests;

/// <summary>
/// Script vocabulary of the mutate cards: casting for the mutate cost, merging on top of or under a creature, the permanent that several cards
/// make, and what leaves it. Cards are invented, built from JSON scripts, and played in a small two-player game.
/// </summary>
public class MutateVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords) =>
        Build(name, "normal", typeLine, cost, pt, text, script, colors, keywords);

    /// <summary>A card with a mutate line: its layout is "mutate" in the card data.</summary>
    private static CardDefinition Mutator(string name, string typeLine, string? cost, string pt, string text, string? script, params string[] keywords) =>
        Build(name, "mutate", typeLine, cost, pt, text, script, null, keywords);

    private static CardDefinition Build(string name, string layout, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors, string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"mutate-vocabulary-{_next++}", ["name"] = name, ["layout"] = layout, ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "5" : null,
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
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, IReadOnlyList<CardDefinition>? sideboard = null, ulong seed = 1)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = seed, StartingPlayer = P0, StartingHandSize = 0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands, Sideboard: sideboard),
                new PlayerSetup("Defender", Defender, lands),
            });
        }

        public CardId Add(PlayerId owner, CardDefinition card) => Game.SetupPermanent(owner, card);

        public CardId InHand(PlayerId owner, CardDefinition card) => Game.SetupInHand(owner, card);

        /// <summary>Puts a card straight into its owner's graveyard or exile before the game starts.</summary>
        public CardId InZone(PlayerId owner, CardDefinition card, Zone zone)
        {
            var id = InHand(owner, card);
            var player = Game.State.GetPlayer(owner);
            player.Hand.Remove(id);
            (zone == Zone.Graveyard ? player.Graveyard : player.Exile).Add(id);
            Card(id).Zone = zone;
            return id;
        }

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

    /// <summary>Chooses the target for each spec: the given card for that spec, or none when the spec gets null.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Pick(params CardId?[] cards) =>
        (_, request) => cards.Select((card, i) => card is null ? default : request.LegalAt(i).FirstOrDefault(t => t.Card == card)).ToList();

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

    /// <summary>A step taken only once nothing is on the stack: a spell cast after a mutate waits until the merge and its triggers have resolved.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> WhenEmpty(Duel duel, Func<IReadOnlyList<PlayerAction>, PlayerAction?> step) =>
        legal => duel.Game.State.Stack.Count == 0 ? step(legal) : null;

    private static Player Me(Duel duel) => duel.Game.State.GetPlayer(Duel.P0);

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static void Put(Duel duel, PlayerId owner, CardDefinition card, int count)
    {
        for (int i = 0; i < count; i++) duel.Add(owner, card);
    }

    /// <summary>A free instant or sorcery with this spell object (for example <c>{"effects": [...]}</c>), its mana cost {0}.</summary>
    private static CardDefinition Spell(string name, string body, string type = "Sorcery") => Make(name, type, "{0}", null, "Spell.", """{"spell": """ + body + "}");

    private static CardDefinition PlainBear() => Make("Plain Bear", "Creature — Bear", "{1}", "2/2", "", null);

    /// <summary>The card the mutate tests merge: a flying creature that draws a card whenever it mutates.</summary>
    private static CardDefinition Heron() => Mutator("Vaporveil Heron", "Creature — Elemental Bird", "{4}{U}", "3/4", "Mutate {3}{U}\nFlying\nWhenever this creature mutates, draw a card.", """
        {"abilities": [{"trigger": "mutates", "effects": [{"draw": 1}], "text": "Whenever this creature mutates, draw a card."}]}
        """, "Flying", "Mutate");

    /// <summary>A creature with nothing but a mutate line, for piling several cards onto one creature.</summary>
    private static CardDefinition Pup(string name) => Mutator(name, "Creature — Dog", "{U}", "1/1", "Mutate {U}", null, "Mutate");

    // ------------------------------------------------------------------ casting for the mutate cost and merging

    /// <summary>"Whenever this creature mutates, draw a card": the card on top gives the name, power and toughness, and its trigger draws.</summary>
    [Fact]
    public async Task MutatingOnTopGivesTheNameAndStatsAndTheMutateTriggerDraws()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron));
        await duel.RunUntilTurn();
        Assert.Equal(("Vaporveil Heron", 3, 4, 1), (duel.Card(bear).Name, duel.Card(bear).Power, duel.Card(bear).Toughness, Me(duel).Hand.Count));
        Assert.Equal(new[] { "Vaporveil Heron", "Plain Bear" }, duel.Card(bear).Merged!.Select(m => m.Card.PrintedDefinition.Name));
    }

    /// <summary>The merged creature keeps the id and the counters of the original creature, and as it wasn't summoning sick it attacks this turn.</summary>
    [Fact]
    public async Task TheMutatedCreatureKeepsItsCountersAndAttacksWithoutBeingSickAgain()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        duel.Card(bear).Counters[CounterKind.PlusOnePlusOne] = 1;
        var heron = duel.InHand(Duel.P0, Heron());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        await duel.RunUntilTurn();
        Assert.Equal((1, 16, Zone.Battlefield), (duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne), Life(duel, Duel.P1), duel.Card(bear).Zone));
    }

    /// <summary>Under the card: the creature keeps its name and power and toughness, and has the flying keyword and the mutate trigger of the card under.</summary>
    [Fact]
    public async Task MutatingUnderKeepsTheNameAndStatsButGetsTheAbilitiesOfTheCardUnder()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 1;
        duel.Attacker.Act = Steps(Cast(heron));
        await duel.RunUntilTurn();
        Assert.Equal(("Plain Bear", 2, 2, true, 1), (duel.Card(bear).Name, duel.Card(bear).Power, duel.Card(bear).Toughness, duel.Card(bear).Has(Keyword.Flying), Me(duel).Hand.Count));
        Assert.Equal(new[] { "Plain Bear", "Vaporveil Heron" }, duel.Card(bear).Merged!.Select(m => m.Card.PrintedDefinition.Name));
    }

    /// <summary>Answering no: the card is cast for its mana cost and is a creature of its own, with nothing merged.</summary>
    [Fact]
    public async Task AnsweringNoCastsItForItsManaCostAsASeparateCreature()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 5);
        duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var asked = new List<string>();
        duel.Attacker.YesNo = (_, request) => { asked.Add(request.Prompt); return false; };
        duel.Attacker.Act = Steps(Cast(heron));
        await duel.RunUntilTurn();
        var creatures = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.IsCreature).ToList();
        Assert.Equal((1, true, Zone.Battlefield), (
            asked.Count(q => q.StartsWith("Cast Vaporveil Heron for its mutate cost") && q.EndsWith("?")),
            creatures.All(c => c.MergedInto is null),
            duel.Card(heron).Zone));
        Assert.Equal(new[] { "Plain Bear", "Vaporveil Heron" }, creatures.Select(c => c.Name).OrderBy(n => n));
    }

    /// <summary>With no creature but a Human, the card is cast normally and no mutate question is asked.</summary>
    [Fact]
    public async Task NoMutateQuestionIsAskedWhenTheOnlyCreatureIsAHuman()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 5);
        duel.Add(Duel.P0, Make("Hollow Scribe", "Creature — Human Scribe", "{1}", "1/1", "", null));
        var heron = duel.InHand(Duel.P0, Heron());
        var asked = new List<string>();
        duel.Attacker.YesNo = (_, request) => { asked.Add(request.Prompt); return true; };
        duel.Attacker.Act = Steps(Cast(heron));
        await duel.RunUntilTurn();
        Assert.Equal((0, 2, Zone.Battlefield), (asked.Count, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), duel.Card(heron).Zone));
    }

    /// <summary>The target leaves in response: the spell resolves as a creature spell on its own, and the creature enters as itself.</summary>
    [Fact]
    public async Task WhenItsTargetLeavesInResponseTheCardResolvesAsACreatureOnItsOwn()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var smite = duel.InHand(Duel.P0, Spell("Smite Down Hard", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(heron), Cast(smite));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, Zone.Battlefield, true, 1), (duel.Card(bear).Zone, duel.Card(heron).Zone, duel.Card(heron).MergedInto is null, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature)));
    }

    // ------------------------------------------------------------------ what leaves the merged permanent

    /// <summary>Destroyed: both cards go to the graveyard.</summary>
    [Fact]
    public async Task WhenTheMergedPermanentIsDestroyedBothCardsGoToTheGraveyard()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var smite = duel.InHand(Duel.P0, Spell("Smite Down Hard", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(smite)));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, Zone.Graveyard), (duel.Card(bear).Zone, duel.Card(heron).Zone));
    }

    /// <summary>Bounced: both cards go to their owner's hand.</summary>
    [Fact]
    public async Task WhenTheMergedPermanentIsBouncedBothCardsGoToTheHand()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var snap = duel.InHand(Duel.P0, Spell("Snap Back", """{"targets": ["creature"], "effects": [{"bounce": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(snap)));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Hand, Zone.Hand), (duel.Card(bear).Zone, duel.Card(heron).Zone));
    }

    /// <summary>Exiled: both cards go to exile.</summary>
    [Fact]
    public async Task WhenTheMergedPermanentIsExiledBothCardsGoToExile()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var seal = duel.InHand(Duel.P0, Spell("Sealed Off", """{"targets": ["creature"], "effects": [{"exile": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(seal)));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, Zone.Exile), (duel.Card(bear).Zone, duel.Card(heron).Zone));
    }

    /// <summary>Shuffled into the library: both cards are in the library.</summary>
    [Fact]
    public async Task WhenTheMergedPermanentIsShuffledIntoTheLibraryBothCardsAreInTheLibrary()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var tuck = duel.InHand(Duel.P0, Spell("Tuck Away", """{"targets": ["creature"], "effects": [{"shuffleIntoLibrary": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(tuck)));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Library, Zone.Library), (duel.Card(bear).Zone, duel.Card(heron).Zone));
    }

    /// <summary>Blinked: both cards return to the battlefield, each as a creature of its own.</summary>
    [Fact]
    public async Task WhenTheMergedPermanentIsBlinkedBothCardsReturnAsSeparateCreatures()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var blink = duel.InHand(Duel.P0, Spell("Quick Step", """{"targets": ["creature"], "effects": [{"blink": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(blink)));
        await duel.RunUntilTurn();
        var creatures = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.IsCreature).ToList();
        Assert.Equal(new[] { "Plain Bear", "Vaporveil Heron" }, creatures.Select(c => c.Name).OrderBy(n => n));
        Assert.All(creatures, c => Assert.Null(c.MergedInto));
    }

    /// <summary>A token under the card dies with the merged permanent: only the card goes to the graveyard.</summary>
    [Fact]
    public async Task WhenATokenUnderTheCardDiesOnlyTheCardGoesToTheGraveyard()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var call = duel.InHand(Duel.P0, Spell("Beast Call", """{"effects": [{"tokens": 1, "token": {"name": "Beast", "types": "Creature — Beast", "power": 2, "toughness": 2, "colors": ["G"]}}]}"""));
        var heron = duel.InHand(Duel.P0, Heron());
        var smite = duel.InHand(Duel.P0, Spell("Smite Down Hard", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""", "Instant"));
        CardId? token = null;
        CardId Beast() => duel.Game.State.PermanentsControlledBy(Duel.P0).Single(c => c.Name == "Beast").Id;
        duel.Attacker.Targets = (view, request) => { token ??= Beast(); return Pick(token)(view, request); };
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(call), WhenEmpty(duel, Cast(heron)), WhenEmpty(duel, Cast(smite)));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, true, false), (duel.Card(heron).Zone, duel.Card(token!.Value).CeasedToExist, Me(duel).Graveyard.Contains(token.Value)));
    }

    // ------------------------------------------------------------------ several mutations and other permanents

    /// <summary>"Tap up to X target creatures, where X is the number of times this creature has mutated": the third mutation taps three.</summary>
    [Fact]
    public async Task ThirdMutationTapsAsManyCreaturesAsTheNumberOfTimesItHasMutated()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 8);
        var bear = duel.Add(Duel.P0, PlainBear());
        var foes = Enumerable.Range(0, 4).Select(_ => duel.Add(Duel.P1, PlainBear())).ToList();
        var pupA = duel.InHand(Duel.P0, Pup("Tide Pup A"));
        var pupB = duel.InHand(Duel.P0, Pup("Tide Pup B"));
        var leviathan = duel.InHand(Duel.P0, Mutator("Brinewake Leviathan", "Creature — Leviathan", "{5}{U}{U}", "7/7", "Mutate {5}{U}\nWhenever this creature mutates, tap up to X target creatures, where X is the number of times this creature has mutated. Those creatures don't untap during their controller's next untap step.", """
            {"abilities": [{"trigger": "mutates", "targets": [{"kind": "creature", "controller": "any", "optional": true, "upTo": {"quantity": "timesMutated"}, "text": "up to X target creatures"}], "effects": [{"tap": "eachTarget"}, {"skipNextUntap": "eachTarget"}], "text": "Whenever this creature mutates, tap up to X target creatures, where X is the number of times this creature has mutated. Those creatures don't untap during their controller's next untap step."}]}
            """, "Mutate"));
        var foeIds = foes.ToHashSet();
        duel.Attacker.Targets = (view, request) => request.LegalAt(0).Any(t => t.Card is { } c && foeIds.Contains(c))
            ? request.LegalAt(0).Where(t => t.Card is { } c && foeIds.Contains(c)).Take(3).ToList()
            : Pick(bear)(view, request);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(pupA), WhenEmpty(duel, Cast(pupB)), WhenEmpty(duel, Cast(leviathan)));
        await duel.RunUntilTurn();
        Assert.Equal(new[] { true, true, true, false }, foes.Select(f => duel.Card(f).Tapped));
    }

    /// <summary>"Whenever a creature you control mutates" on another permanent: the mutated creature gets a counter and its controller gains 2 life.</summary>
    [Fact]
    public async Task ACreatureYouControlMutatingPutsACounterOnItAndGainsLife()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        duel.Add(Duel.P0, Make("Mossfang Symbiote", "Creature — Beast", "{1}{G}", "2/2", "Whenever a creature you control mutates, put a +1/+1 counter on that creature and you gain 2 life.", """
            {"abilities": [{"trigger": "creatureMutates", "filter": {"types": ["creature"], "controller": "you"}, "effects": [{"counters": 1, "what": "triggered"}, {"gainLife": 2}], "text": "Whenever a creature you control mutates, put a +1/+1 counter on that creature and you gain 2 life."}]}
            """));
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(heron));
        await duel.RunUntilTurn();
        Assert.Equal((1, 22), (duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne), Life(duel, Duel.P0)));
    }

    /// <summary>A token copy of the merged permanent has the name, stats and abilities of the whole permanent, the flying of the card under too.</summary>
    [Fact]
    public async Task ACopyOfTheMergedPermanentHasAllItsAbilities()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 4);
        var bear = duel.Add(Duel.P0, PlainBear());
        var heron = duel.InHand(Duel.P0, Heron());
        var mirror = duel.InHand(Duel.P0, Spell("Mirror Trick", """{"targets": ["creature"], "effects": [{"copy": "target"}]}"""));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 1;
        duel.Attacker.Act = Steps(Cast(heron), WhenEmpty(duel, Cast(mirror)));
        await duel.RunUntilTurn();
        var copy = duel.Game.State.PermanentsControlledBy(Duel.P0).Single(c => c.IsCreature && c.Id != bear);
        Assert.Equal(("Plain Bear", 2, 2, true, true), (copy.Name, copy.Power, copy.Toughness, copy.Definition.IsToken, copy.Has(Keyword.Flying)));
    }

    /// <summary>"You may cast this card from your graveyard using its mutate ability": the card is merged from the graveyard.</summary>
    [Fact]
    public async Task ACardInTheGraveyardIsCastForItsMutateCost()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 2);
        Put(duel, Duel.P0, GenericCards.Island, 1);
        Put(duel, Duel.P0, GenericCards.Swamp, 2);
        var bear = duel.Add(Duel.P0, PlainBear());
        var brokkos = duel.InZone(Duel.P0, Mutator("Varrok, Ever Returning", "Legendary Creature — Nightmare Beast Elemental", "{2}{B}{G}{U}", "6/6", "Mutate {2}{U/B}{G}{G}\nTrample\nYou may cast this card from your graveyard using its mutate ability.", """{"mutateFromGraveyard": true}""", "Mutate", "Trample"), Zone.Graveyard);
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(brokkos));
        await duel.RunUntilTurn();
        Assert.Equal(new[] { brokkos, bear }, duel.Card(bear).Merged!.Select(m => m.Card.Id));
        Assert.Equal(bear, duel.Card(brokkos).MergedInto);
    }
}
