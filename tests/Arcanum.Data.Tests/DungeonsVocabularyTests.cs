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
/// Dungeons (venturing, choosing rooms, completing them, and what cares about it) and dice (results tables, additions, ignored rolls, abilities about
/// rolling). Cards and dungeons are invented, built from JSON scripts, and played in a small two-player game.
/// </summary>
public class DungeonsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"dungeons-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, IReadOnlyList<CardDefinition>? sideboard = null, ulong seed = 1)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = seed, StartingPlayer = P0, StartingHandSize = 0, Dungeons = CardScriptParser.ParseDungeons(TwoDungeons) }, new[]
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

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    /// <summary>A short dungeon with a fork, and one with a single room.</summary>
    private const string TwoDungeons = """
        [{ "name": "Twin Path Cellar", "rooms": [
            { "name": "Hatch", "text": "You gain 1 life.", "leadsTo": ["Pantry", "Well"], "effects": [{ "gainLife": 1 }] },
            { "name": "Pantry", "text": "You gain 10 life.", "leadsTo": ["Vault"], "effects": [{ "gainLife": 10 }] },
            { "name": "Well", "text": "Each opponent loses 5 life.", "leadsTo": ["Vault"], "effects": [{ "loseLife": 5, "who": "opponents" }] },
            { "name": "Vault", "text": "Draw a card.", "effects": [{ "draw": 1 }] }] },
         { "name": "Lone Burrow", "rooms": [{ "name": "Burrow", "text": "You gain 100 life.", "effects": [{ "gainLife": 100 }] }] }]
        """;

    private static CardDefinition Venture(string name = "Descent") => Make(name, "Sorcery", "{0}", null, "Venture into the dungeon.", """
        {"spell": {"effects": [{"venture": true}], "text": "Venture into the dungeon."}}
        """);

    /// <summary>A free sorcery with these effects.</summary>
    private static CardDefinition Free(string name, string effects) => Make(name, "Sorcery", "{0}", null, "Rolls.",
        """{"spell": {"text": "Rolls.", "effects": [""" + effects + "]}}");

    /// <summary>Casts that many ventures in the first turn, one after the other.</summary>
    private static async Task<List<GameEvent>> VentureTimes(Duel duel, int times, params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] after)
    {
        var events = new List<GameEvent>();
        duel.Game.EventRaised += events.Add;
        var cards = Enumerable.Range(0, times).Select(i => duel.InHand(Duel.P0, Venture($"Descent {i}"))).ToList();
        duel.Attacker.Act = Steps(cards.Select(Cast).Concat(after).ToArray());
        await duel.RunUntilTurn();
        return events;
    }

    private static Player Me(Duel duel) => duel.Game.State.GetPlayer(Duel.P0);

    // ------------------------------------------------------------------ dungeons

    /// <summary>The first venture puts a dungeon into the command zone, on its topmost room, whose ability triggers.</summary>
    [Fact]
    public async Task TheFirstVentureEntersTheTopmostRoom()
    {
        var duel = new Duel();
        await VentureTimes(duel, 1);
        Assert.Equal((21, 0, 0), (Life(duel, Duel.P0), Me(duel).DungeonRoom, Me(duel).CompletedDungeons.Count));
        var view = duel.Game.ViewFor(Duel.P1).Players[0].Dungeon;
        Assert.Equal(("Twin Path Cellar", 4), (view!.Name, view.Rooms.Count));
    }

    /// <summary>The next one moves along an arrow of the player's choice; the other room does nothing.</summary>
    [Theory]
    [InlineData(0, 31, 20)]
    [InlineData(1, 21, 15)]
    public async Task TheNextRoomIsChosenAmongThoseTheArrowsLeadTo(int pick, int mine, int theirs)
    {
        var duel = new Duel();
        duel.Attacker.Option = (_, request) => request.Kind == OptionKind.Dungeon ? 0 : pick;
        await VentureTimes(duel, 2);
        Assert.Equal((mine, theirs), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>The bottommost room's ability resolves first; then the dungeon leaves the game and counts as completed.</summary>
    [Fact]
    public async Task ADungeonIsCompletedOnceItsLastRoomResolves()
    {
        var duel = new Duel();
        var events = await VentureTimes(duel, 3);
        Assert.Equal(new[] { "Twin Path Cellar" }, Me(duel).CompletedDungeons);
        Assert.Null(Me(duel).Dungeon);
        Assert.True(events.FindIndex(e => e is CardDrawn { Player.Value: 0 }) < events.FindIndex(e => e is DungeonCompleted));
    }

    /// <summary>Venturing with the marker on the bottommost room completes that dungeon and starts another at once.</summary>
    [Fact]
    public async Task VenturingFromTheLastRoomStartsAnotherDungeon()
    {
        var duel = new Duel();
        duel.Attacker.Option = (_, request) => request.Kind == OptionKind.Dungeon ? 1 : 0;
        duel.InHand(Duel.P0, Bear());
        var twice = duel.InHand(Duel.P0, Free("Double Descent", """{"venture": true}, {"venture": true}"""));
        duel.Attacker.Act = Steps(Cast(twice));
        await duel.RunUntilTurn();
        // Both room abilities resolve, though the first dungeon was gone by then.
        Assert.Equal(220, Life(duel, Duel.P0));
        Assert.Equal(2, Me(duel).CompletedDungeons.Count);
    }

    /// <summary>"Whenever you complete a dungeon" from the graveyard too, for the player who completed it only.</summary>
    [Fact]
    public async Task CompletingADungeonTriggersAbilitiesOfThatPlayer()
    {
        var duel = new Duel();
        var watcher = Make("Cellar Fan", "Creature — Bear", "{1}", "2/2", "Whenever you complete a dungeon, you gain 1000 life.", """
            {"abilities": [{"trigger": "youCompleteDungeon", "effects": [{"gainLife": 1000}], "text": "Whenever you complete a dungeon, you gain 1000 life."}]}
            """);
        var crawler = PutInGraveyard(duel, Duel.P0, Make("Cellar Crawler", "Creature — Bear", "{1}", "2/2", "Whenever you complete a dungeon, you may return this card from your graveyard to your hand.", """
            {"abilities": [{"trigger": "youCompleteDungeon", "fromGraveyard": true, "effects": [{"bounce": "self"}], "text": "Whenever you complete a dungeon, you may return this card from your graveyard to your hand."}]}
            """));
        duel.Add(Duel.P0, watcher);
        duel.Add(Duel.P1, watcher);
        duel.Attacker.Option = (_, request) => request.Kind == OptionKind.Dungeon ? 1 : 0;
        await VentureTimes(duel, 1);
        Assert.Equal((1120, 20, Zone.Hand), (Life(duel, Duel.P0), Life(duel, Duel.P1), duel.Card(crawler).Zone));
    }

    /// <summary>"As long as you've completed a dungeon", the one named, and the number of differently named ones.</summary>
    [Fact]
    public async Task CompletedDungeonsAreKnownToConditionsAndQuantities()
    {
        var duel = new Duel();
        var check = duel.InHand(Duel.P0, Free("Census", """
            {"if": "completedDungeon", "then": [{"loseLife": 1, "who": "opponents"}]},
            {"if": {"completedDungeon": "Lone Burrow"}, "then": [{"loseLife": 2, "who": "opponents"}]},
            {"if": {"completedDungeon": "Twin Path Cellar"}, "then": [{"loseLife": 4, "who": "opponents"}]},
            {"loseLife": "dungeonsCompleted", "who": "opponents"}
            """));
        duel.Attacker.Option = (_, request) => request.Kind == OptionKind.Dungeon ? 1 : 0;
        await VentureTimes(duel, 2, Cast(check));
        Assert.Equal(20 - 1 - 2 - 1, Life(duel, Duel.P1)); // the same dungeon twice is one name
    }

    /// <summary>"Room abilities of dungeons you own trigger an additional time."</summary>
    [Fact]
    public async Task RoomAbilitiesMayTriggerAnAdditionalTime()
    {
        var duel = new Duel();
        var seeker = Make("Cellar Seeker", "Creature — Bear", "{1}", "2/2", "Room abilities of dungeons you own trigger an additional time.", """{"roomAbilitiesTriggerAgain": true}""");
        duel.Add(Duel.P0, seeker);
        duel.Add(Duel.P1, seeker);
        await VentureTimes(duel, 1);
        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"Each opponent can't venture into the dungeon more than once each turn": its controller isn't held back.</summary>
    [Theory]
    [InlineData(1, 21)]
    [InlineData(0, 31)]
    public async Task AnOpponentMayBeHeldToOneVentureEachTurn(int owner, int life)
    {
        var duel = new Duel();
        duel.Add(new PlayerId(owner), Make("Cellar Sentry", "Creature — Bear", "{1}", "2/2", "Each opponent can't venture into the dungeon more than once each turn.", """{"opponentsVentureOncePerTurn": true}"""));
        await VentureTimes(duel, 2);
        Assert.Equal(life, Life(duel, Duel.P0));
    }

    /// <summary>"You may play them": the exiled cards are played during the resolution for their costs, and a land uses the land play.</summary>
    [Fact]
    public async Task ExiledCardsArePlayedAtOnceForTheirCosts()
    {
        var duel = new Duel(Enumerable.Repeat(Bear(), 20));
        duel.Lands(Duel.P0, 1);
        var dig = duel.InHand(Duel.P0, Free("Cave Dig", """{"exileTop": 2}, {"playExiledNow": true}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(dig));
        await duel.RunUntilTurn();
        // One Mountain pays for one of the two bears.
        Assert.Equal((1, 1), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), Me(duel).Exile.Count));
    }

    [Fact]
    public async Task AnExiledLandIsPlayedWithTheLandPlay()
    {
        var duel = new Duel();
        var dig = duel.InHand(Duel.P0, Free("Cave Dig", """{"exileTop": 2}, {"playExiledNow": true}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(dig));
        await duel.RunUntilTurn();
        Assert.Equal((1, 1), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(), Me(duel).Exile.Count));
    }

    /// <summary>"Draw three cards and reveal them. You may cast one of them without paying its mana cost."</summary>
    [Fact]
    public async Task OneOfTheCardsDrawnMayBeCastFree()
    {
        var duel = new Duel(Enumerable.Repeat(Bear(cost: "{5}{G}"), 20));
        var insight = duel.InHand(Duel.P0, Free("Lair Insight", """{"draw": 3, "reveal": true}, {"castFreeNow": "found"}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(insight));
        await duel.RunUntilTurn();
        Assert.Equal((1, 2), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), Me(duel).Hand.Count));
    }

    /// <summary>A room no arrow names, or a dungeon with an arrow to nowhere, is told as a mistake of the file.</summary>
    [Fact]
    public void AnArrowToNoRoomIsAnError() =>
        Assert.Throws<FormatException>(() => CardScriptParser.ParseDungeons("""[{"name": "Bad", "rooms": [{"name": "A", "leadsTo": ["B"], "effects": []}]}]"""));

    /// <summary>Optional check of a module's own dungeons.json: it reads, and every room can be reached from the topmost one.</summary>
    [Fact]
    public void TheModulesDungeonsReadWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("ARCANUM_MODULE_PATH") is not { Length: > 0 } dir) return;
        var errors = new List<string>();
        var dungeons = Arcanum.Data.Modules.ContentModule.Load(dir).LoadDungeons(errors);
        Assert.Empty(errors);
        foreach (var rooms in dungeons.Select(d => d.Dungeon!.Rooms))
        {
            var seen = new HashSet<int> { 0 };
            var next = new Queue<int>(seen);
            while (next.TryDequeue(out int room))
                foreach (int to in rooms[room].LeadsTo)
                    if (seen.Add(to)) next.Enqueue(to);
            Assert.Equal(rooms.Count, seen.Count);
        }
    }

    // ------------------------------------------------------------------ dice

    private static async Task<(Duel Duel, DiceRolled Roll)> Roll(string effects, ulong seed, params CardDefinition[] mine)
    {
        var duel = new Duel(seed: seed);
        DiceRolled? roll = null;
        duel.Game.EventRaised += e => roll ??= e as DiceRolled;
        foreach (var card in mine) duel.Add(Duel.P0, card);
        duel.Attacker.Act = Steps(Cast(duel.InHand(Duel.P0, Free("Gamble", effects))));
        await duel.RunUntilTurn();
        return (duel, roll!);
    }

    /// <summary>Exactly the row of the table holding the result applies, and the result can be read as a quantity.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public async Task TheRowOfTheResultApplies(ulong seed)
    {
        var (duel, roll) = await Roll("""
            {"rollDie": 20, "table": [{"max": 9, "effects": [{"gainLife": 100}]}, {"min": 10, "max": 19, "effects": [{"gainLife": 200}]}, {"min": 20, "effects": [{"gainLife": 300}]}]},
            {"loseLife": "rolled", "who": "opponents"}
            """, seed);
        int result = roll.Results.Single();
        Assert.InRange(result, 1, 20);
        Assert.Equal(20 + (result < 10 ? 100 : result < 20 ? 200 : 300), Life(duel, Duel.P0));
        Assert.Equal(20 - result, Life(duel, Duel.P1));
    }

    /// <summary>"… and add the number of …": what is added counts for the table, not for the natural result.</summary>
    [Fact]
    public async Task WhatIsAddedCountsForTheResult()
    {
        var (duel, roll) = await Roll("""{"rollDie": 20, "add": 1000, "subtract": 1, "table": [{"min": 1000, "effects": [{"gainLife": "rolled"}]}]}""", 1);
        Assert.Equal((999, roll.Results.Single() + 999), (roll.Added, roll.Total));
        Assert.Equal(20 + roll.Total, Life(duel, Duel.P0));
    }

    /// <summary>"Roll two d20 and ignore the lower roll."</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task TheLowestRollIsIgnored(ulong seed)
    {
        var (duel, roll) = await Roll("""{"rollDie": 20, "count": 2, "ignoreLowest": 1}, {"gainLife": "rolled"}""", seed);
        Assert.True(roll.Ignored.Single() <= roll.Results.Single());
        Assert.Equal(20 + roll.Results.Single(), Life(duel, Duel.P0));
    }

    /// <summary>"Instead roll that many dice plus one and ignore the lowest roll": each such permanent adds a die.</summary>
    [Fact]
    public async Task ExtraDiceAreRolledAndTheLowestIgnored()
    {
        var guide = Make("Lucky Guide", "Creature — Bear", "{1}", "2/2", "If you would roll one or more dice, instead roll that many dice plus one and ignore the lowest roll.", """{"rollsExtraDie": true}""");
        var (_, roll) = await Roll("""{"rollDie": 6, "count": 2}""", 3, guide, guide);
        Assert.Equal((2, 2), (roll.Results.Count, roll.Ignored.Count));
        Assert.True(roll.Ignored.Max() <= roll.Results.Min());
    }

    /// <summary>"Roll two d8 and choose one result": the chosen one and the other are both known.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task OneOfTwoResultsIsChosen(ulong seed)
    {
        var (duel, roll) = await Roll("""{"rollDie": 8, "count": 2, "chooseOne": true}, {"gainLife": "rolled"}, {"loseLife": "otherRolled", "who": "opponents"}""", seed);
        Assert.Equal((20 + roll.Results[0], 20 - roll.Results[1]), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"Whenever you roll one or more dice" triggers once for the roll, "a die's highest natural result" for each such die.</summary>
    [Fact]
    public async Task RollingDiceTriggersAbilities()
    {
        var fan = Make("Dice Fan", "Creature — Bear", "{1}", "2/2", "Rolling.", """
            {"abilities": [
              {"trigger": "youRollDice", "effects": [{"gainLife": 1}], "text": "Whenever you roll one or more dice, you gain 1 life."},
              {"trigger": "youRollHighestNatural", "effects": [{"gainLife": 100}], "text": "Whenever you roll a die's highest natural result, you gain 100 life."},
              {"trigger": "youRollNatural20", "effects": [{"gainLife": 10000}], "text": "Whenever you roll a natural 20, you gain 10000 life."}]}
            """);
        var (duel, _) = await Roll("""{"rollDie": 1, "count": 3}""", 1, fan);
        Assert.Equal(20 + 1 + 300, Life(duel, Duel.P0));
    }

    /// <summary>"You may roll again": the whole roll is made again while the player wants.</summary>
    [Fact]
    public async Task ARowMayLetThePlayerRollAgain()
    {
        var duel = new Duel();
        int asked = 0;
        duel.Attacker.YesNo = (_, _) => ++asked < 3;
        duel.Attacker.Act = Steps(Cast(duel.InHand(Duel.P0, Free("Gamble", """{"rollDie": 4, "table": [{"mayRollAgain": true, "effects": [{"gainLife": 1}]}]}"""))));
        await duel.RunUntilTurn();
        Assert.Equal((3, 23), (asked, Life(duel, Duel.P0)));
    }

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);
}
