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
/// Vocabulary for awaken, creatures that attack and aren't blocked, a spell cast from another player's graveyard, damage prevented to players
/// only, cards put face down from the hand, creatures that convoked and +1/+1 counters put this turn. Cards are built from JSON scripts and
/// played in a small two-player game.
/// </summary>
public class AwakenAndGraveyardCastVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"awaken-grave-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    /// <summary>A two-player game: player 0 (the attacker seat) and player 1 (the defender seat), with lands only in the libraries.</summary>
    private sealed class Duel
    {
        public static readonly PlayerId P0 = new(0), P1 = new(1);

        public Seat Attacker { get; } = new();
        public Seat Defender { get; } = new();
        public Game Game { get; }

        public Duel()
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, lands),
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

        /// <summary>Last block request received, for assertions about block legality.</summary>
        public BlockRequest? LastBlockRequest { get; private set; }

        public Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Targets { get; set; } = FirstAllowed;

        public Func<GameView, CardChoiceRequest, IReadOnlyList<CardId>> Choose { get; set; } =
            (_, request) => request.Options.Take(request.Min).Select(c => c.Id).ToList();

        public Func<GameView, NumberRequest, int> Number { get; set; } = (_, request) => request.Max;

        public Func<GameView, OptionRequest, int> Option { get; set; } = (_, _) => 0;

        private static IReadOnlyList<Arcanum.Engine.Abilities.Target>? FirstAllowed(GameView view, TargetRequest request)
        {
            var chosen = new List<Arcanum.Engine.Abilities.Target>();
            for (int i = 0; i < request.Specs.Count; i++)
                chosen.Add(request.LegalAt(i).FirstOrDefault(t => request.IsAllowed(i, t, chosen)));
            return chosen;
        }

        public Task<bool> KeepHandAsync(GameView view, int mulligansTaken) => Task.FromResult(true);

        public Task<IReadOnlyList<CardId>> ChooseCardsToBottomAsync(GameView view, int count) =>
            Task.FromResult<IReadOnlyList<CardId>>(view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList());

        public Task<PlayerAction> ChooseActionAsync(GameView view, IReadOnlyList<PlayerAction> legalActions) => Task.FromResult(Act(view, legalActions));

        public Task<IReadOnlyList<ManaTap>?> ChooseManaPaymentAsync(GameView view, ManaPaymentRequest request) => Task.FromResult(request.SuggestedTaps);

        public Task<IReadOnlyList<Arcanum.Engine.Abilities.Target>?> ChooseTargetsAsync(GameView view, TargetRequest request) => Task.FromResult(Targets(view, request));

        public Task<IReadOnlyList<AttackDeclaration>> DeclareAttackersAsync(GameView view, IReadOnlyList<CardId> possibleAttackers, IReadOnlyList<PlayerId> defenders) =>
            Task.FromResult(Attack(view, possibleAttackers, defenders));

        public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request)
        {
            LastBlockRequest = request;
            return Task.FromResult(Block(view, request));
        }

        public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Task.FromResult(request.Suggested);

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Task.FromResult(true);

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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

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

    private static void AttackWith(Duel duel, CardId attacker) =>
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();

    // ------------------------------------------------------------------ awaken

    [Theory]
    [InlineData(3, false)]
    [InlineData(6, true)]
    public async Task AwakenAlsoTurnsALandIntoACreature(int lands, bool awakened)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, lands);
        var bear = duel.Add(Duel.P1, Bear());
        var spell = duel.InHand(Duel.P0, Make("Stirring Blow", "Sorcery", "{2}{R}", null, "Destroy target creature.\nAwaken 2—{5}{R}", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." },
              "awaken": "{5}{R}",
              "awakened": { "targets": ["creature", "land:you"], "effects": [{ "destroy": "target" }, { "counters": 2, "what": "target2" },
                { "become": "target2", "power": 0, "toughness": 0, "addTypes": ["creature"], "addSubtypes": ["Elemental"], "permanent": true }], "text": "Destroy target creature. Awaken 2." } }
            """, "Awaken"));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
        Assert.Equal(awakened ? 1 : 0, duel.Game.State.Cards.Values.Count(c => c.Zone == Zone.Battlefield && c.Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne) == 2));
    }

    // ------------------------------------------------------------------ attacks and isn't blocked

    [Theory]
    [InlineData(false, 16)]
    [InlineData(true, 20)]
    public async Task ACreatureThatIsNotBlockedSetsOffTheTrigger(bool blocked, int life)
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Make("Open Road", "Enchantment", "{1}", null, "Whenever a creature you control attacks and isn't blocked, it gets +2/+0 until end of turn.", """
            { "abilities": [{ "trigger": "creatureAttacksUnblocked", "filter": { "controller": "you" }, "effects": [{ "pump": [2, 0], "what": "triggered" }],
              "text": "Whenever a creature you control attacks and isn't blocked, it gets +2/+0 until end of turn." }] }
            """));
        var blocker = duel.Add(Duel.P1, Bear("Wall Bear", "0/5"));
        AttackWith(duel, attacker);
        if (blocked) duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, attacker) };

        await duel.RunUntilTurn();

        Assert.Equal(life, duel.Game.State.GetPlayer(Duel.P1).Life);
    }

    // ------------------------------------------------------------------ one spell from that player's graveyard

    [Fact]
    public async Task OneSpellMayBeCastFromThePlayersGraveyardWithManaOfAnyColor()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var attacker = duel.Add(Duel.P0, Make("Grave Robber", "Creature — Human", "{1}", "1/1", "Whenever this creature deals combat damage to a player, you may cast a creature spell from that player's graveyard this turn, and mana of any type can be spent to cast that spell.", """
            { "abilities": [{ "trigger": "combatDamageToPlayer", "effects": [{ "mayCastFromGraveyardOf": "triggeredPlayer", "filter": { "types": ["creature"] }, "anyColorMana": true }],
              "text": "Whenever this creature deals combat damage to a player, you may cast a creature spell from that player's graveyard this turn, and mana of any type can be spent to cast that spell." }] }
            """));
        var first = PutInGraveyard(duel, Duel.P1, Bear("Green Bear", "2/2", "{1}{G}"));
        var second = PutInGraveyard(duel, Duel.P1, Bear("Blue Bear", "2/2", "{1}{U}"));
        AttackWith(duel, attacker);
        duel.Attacker.Act = Steps(Cast(first), Cast(second));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Duel.P0), (duel.Card(first).Zone, duel.Card(first).Controller));
        Assert.Equal(Zone.Graveyard, duel.Card(second).Zone);
    }

    // ------------------------------------------------------------------ damage to players only

    [Fact]
    public async Task PreventionForPlayersLeavesDamageToCreatures()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var free = duel.Add(Duel.P0, Bear("Free Bear"));
        var met = duel.Add(Duel.P0, Bear("Met Bear"));
        var blocker = duel.Add(Duel.P1, Bear());
        var hush = duel.InHand(Duel.P0, Make("Hearth Hush", "Instant", "{R}", null, "Prevent all combat damage that would be dealt to players this turn.", """
            { "spell": { "effects": [{ "preventDamage": "toPlayers", "combatOnly": true }], "text": "Prevent all combat damage that would be dealt to players this turn." } }
            """));
        duel.Attacker.Act = Steps(Cast(hush));
        duel.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(free, defenders[0]), new AttackDeclaration(met, defenders[0]) };
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, met) };

        await duel.RunUntilTurn();

        Assert.Equal(20, duel.Game.State.GetPlayer(Duel.P1).Life);
        Assert.Equal((Zone.Graveyard, Zone.Graveyard), (duel.Card(met).Zone, duel.Card(blocker).Zone));
    }

    // ------------------------------------------------------------------ +1/+1 counters put this turn

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task TheEndStepSeesACounterPutThisTurn(bool cast, int counters)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P0, Bear());
        var watcher = duel.Add(Duel.P0, Make("Fair Piper", "Creature — Human", "{1}", "2/2", "At the beginning of each end step, if a +1/+1 counter was put on a permanent under your control this turn, put a +1/+1 counter on this creature.", """
            { "abilities": [{ "trigger": "eachEndStep", "if": "plusOneCounterPutOnYourPermanentThisTurn", "effects": [{ "counters": 1, "what": "self" }],
              "text": "At the beginning of each end step, if a +1/+1 counter was put on a permanent under your control this turn, put a +1/+1 counter on this creature." }] }
            """));
        var grow = duel.InHand(Duel.P0, Make("Small Growth", "Instant", "{R}", null, "Put a +1/+1 counter on target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "counters": 1, "what": "target" }], "text": "Put a +1/+1 counter on target creature." } }
            """));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == bear)).ToList();
        if (cast) duel.Attacker.Act = Steps(Cast(grow));

        await duel.RunUntilTurn();

        Assert.Equal(counters, duel.Card(watcher).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ creatures that convoked

    [Fact]
    public async Task ItEntersWithCountersForTheCreaturesThatConvoked()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        for (int i = 0; i < 2; i++) duel.Add(Duel.P0, Bear());
        var beast = duel.InHand(Duel.P0, Make("Called Beast", "Creature — Beast", "{3}", "1/1", "Convoke\nThis creature enters with two +1/+1 counters on it for each creature that convoked it.",
            """{ "entersWithCounters": { "quantity": "convokedCount", "times": 2 } }""", "Convoke"));
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Min(2, request.Max)).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(beast));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(beast).Zone);
        Assert.Equal(4, duel.Card(beast).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ face down from the hand

    [Fact]
    public async Task CardsFromTheHandEnterFaceDownAsWhatTheEffectSays()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var hidden = duel.InHand(Duel.P0, Make("Hidden Scroll", "Sorcery", "{9}", null, "Draw a card.", """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var spell = duel.InHand(Duel.P0, Make("Tin Parade", "Sorcery", "{R}", null, "Put a card from your hand onto the battlefield face down. It's a 5/5 artifact creature.", """{ "spell": { "effects": [{"putFromHand": {}, "faceDownAs": {"name": "", "types": "Artifact Creature", "power": 5, "toughness": 5, "colors": []}}], "text": "Put a card from your hand onto the battlefield face down. It's a 5/5 artifact creature." } }"""));
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == hidden).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var card = duel.Card(hidden);
        Assert.Equal((Zone.Battlefield, true), (card.Zone, card.TurnedFaceDown));
        Assert.Equal(5, card.Definition.Power);
    }
}
