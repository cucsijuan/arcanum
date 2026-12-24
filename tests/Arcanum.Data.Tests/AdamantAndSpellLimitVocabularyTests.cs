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
/// Vocabulary for conditions on the colors of mana spent, limits on the spells a player casts, creatures whose deaths don't cause triggers,
/// damage prevented by counters, graveyard sizes, hand size, life gained by counting card types, spells forbidden for a turn, adapt, attack
/// taxes, copied spells and optional tap costs. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class AdamantAndSpellLimitVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"spell-limit-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["colors"] = new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    private static CardDefinition Bolt(int damage = 3, string name = "Plain Spark") => Make(name, "Instant", "{0}", null, $"This spell deals {damage} damage to any target.", $$"""
        { "spell": { "targets": ["any"], "effects": [{ "damage": {{damage}}, "to": "target" }], "text": "This spell deals {{damage}} damage to any target." } }
        """);

    private static CardDefinition Gain(string name) => Make(name, "Sorcery", "{0}", null, "You gain 1 life.", """
        { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
        """);

    private static CardDefinition Growth(string name = "Small Growth") => Make(name, "Sorcery", "{0}", null, "Put a +1/+1 counter on target creature.", """
        { "spell": { "targets": ["creature"], "effects": [{ "counters": 1, "what": "target" }], "text": "Put a +1/+1 counter on target creature." } }
        """);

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

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static void AimAt(Duel duel, params CardId[] cards) => duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) =>
        cards.Select(c => request.LegalAt(i).FirstOrDefault(t => t.Card == c)).FirstOrDefault(t => t.Card is not null) is { Card: not null } hit ? hit : request.LegalAt(i).First()).ToList();

    [Theory]
    [InlineData("GGG", 1)]
    [InlineData("GGU", 0)] // two of one color and one of another
    public async Task ACreatureEntersWithACounterWhenThreeManaOfOneColorIsSpent(string paid, int counters)
    {
        var duel = new Duel();
        foreach (var color in paid) duel.Add(Duel.P0, color == 'U' ? GenericCards.Island : GenericCards.Forest);
        var bear = duel.InHand(Duel.P0, Make("Adamant Bear", "Creature — Bear", "{3}", "2/2", "This creature enters with a +1/+1 counter on it if at least three mana of the same color was spent to cast it.", """
            { "entersWithCounters": 1, "entersWithCountersIf": { "sameColorSpent": 3 } }
            """));
        duel.Attacker.Act = Steps(Cast(bear));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, counters), (duel.Card(bear).Zone, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    [Fact]
    public async Task AnEffectAllowsOneMoreSpellThisTurnAndNoMore()
    {
        var duel = new Duel();
        var burst = duel.InHand(Duel.P0, Make("Quick Burst", "Sorcery", "{0}", null, "You gain 1 life. You can cast only one more spell this turn.", """
            { "spell": { "effects": [{ "gainLife": 1 }, { "onlyMoreSpellsThisTurn": 1 }], "text": "You gain 1 life. You can cast only one more spell this turn." } }
            """));
        var second = duel.InHand(Duel.P0, Gain("Quick Gain"));
        var third = duel.InHand(Duel.P0, Gain("Late Gain"));
        duel.Attacker.Act = Steps(Cast(burst), Cast(second), Cast(third));

        await duel.RunUntilTurn();

        Assert.Equal((22, Zone.Graveyard, Zone.Graveyard, Zone.Hand), (Life(duel, Duel.P0), duel.Card(burst).Zone, duel.Card(second).Zone, duel.Card(third).Zone));
    }

    [Fact]
    public async Task TheExtraSpellAllowanceIsNormalOnTheNextTurn()
    {
        var duel = new Duel();
        var burst = duel.InHand(Duel.P0, Make("Quick Burst", "Sorcery", "{0}", null, "You gain 1 life. You can cast only one more spell this turn.", """
            { "spell": { "effects": [{ "gainLife": 1 }, { "onlyMoreSpellsThisTurn": 1 }], "text": "You gain 1 life. You can cast only one more spell this turn." } }
            """));
        var second = duel.InHand(Duel.P0, Gain("Quick Gain"));
        var third = duel.InHand(Duel.P0, Gain("Late Gain"));
        duel.Attacker.Act = Steps(Cast(burst), Cast(second), Cast(third));

        await duel.RunUntilTurn(4);

        Assert.Equal((23, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(third).Zone));
    }

    [Fact]
    public async Task AChosenCardFromAnotherPlayersZoneIsExiledAndCastWithManaOfAnyColor()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1); // a red source only
        var quiet = duel.InHand(Duel.P1, Bear("Quiet Bear", "2/2", "{U}"));
        var old = PutInGraveyard(duel, Duel.P1, Make("Old Spell", "Instant", "{U}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        var theft = duel.InHand(Duel.P0, Make("Quiet Theft", "Sorcery", "{0}", null, "Choose a nonland card from target opponent's hand or graveyard and exile it. You may cast it while it remains exiled.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "exileChosenFromHandOrGraveyard": "target", "filter": { "not": ["land"] } }], "text": "Choose a nonland card from target opponent's hand or graveyard and exile it. You may cast it while it remains exiled." } }
            """));
        var seen = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            seen.AddRange(request.Options.Select(o => o.Id));
            return new[] { old };
        };
        duel.Attacker.Act = Steps(Cast(theft), legal => duel.Card(old).Zone == Zone.Exile ? Cast(old)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal((true, true, Zone.Graveyard, 21), (seen.Contains(quiet), seen.Contains(old), duel.Card(old).Zone, Life(duel, Duel.P0)));
    }

    [Theory]
    [InlineData(true, Zone.Graveyard)]
    [InlineData(false, Zone.Hand)]
    public async Task YouCastSpellsOnlyDuringYourTurn(bool yourTurn, Zone zone)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Daylight Rule", "Enchantment", "{0}", null, "You can cast spells only during your turn.", """{ "youCastOnlyDuringYourTurn": true }"""));
        var spark = duel.InHand(Duel.P0, Bolt());
        duel.Attacker.Act = yourTurn
            ? Steps(Cast(spark))
            : (_, legal) => duel.Game.State.ActivePlayer == Duel.P1 ? Cast(spark)(legal) ?? PassPriority.Instance : PassPriority.Instance;

        await duel.RunUntilTurn(3);

        Assert.Equal(zone, duel.Card(spark).Zone);
    }

    [Fact]
    public async Task YourSpellsPerTurnAreLimited()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Spell Warden", "Enchantment", "{0}", null, "You can cast no more than two spells each turn.", """{ "yourSpellsPerTurnLimit": 2 }"""));
        var first = duel.InHand(Duel.P0, Gain("First Gain"));
        var second = duel.InHand(Duel.P0, Gain("Second Gain"));
        var third = duel.InHand(Duel.P0, Gain("Third Gain"));
        duel.Attacker.Act = Steps(Cast(first), Cast(second), Cast(third));

        await duel.RunUntilTurn();

        Assert.Equal((22, Zone.Graveyard, Zone.Graveyard, Zone.Hand), (Life(duel, Duel.P0), duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(third).Zone));
    }

    [Theory]
    [InlineData(0, 20)] // the creature dies while the other one is on the battlefield: no trigger
    [InlineData(1, 20)] // both die at the same time: no trigger
    [InlineData(2, 21)] // the other one has already left the battlefield: the trigger happens
    public async Task CreaturesDyingDontTriggerWhileTheOtherIsOnTheBattlefield(int order, int life)
    {
        var duel = new Duel();
        var nest = duel.Add(Duel.P0, Make("Quiet Nest", "Creature — Bird", "{1}", "1/1", "Creatures dying don't cause abilities to trigger.", """{ "dyingCreaturesDontTrigger": true }"""));
        var tomb = duel.Add(Duel.P0, Make("Tomb Bear", "Creature — Bear", "{1}", "2/2", "When this creature dies, you gain 1 life.", """
            { "abilities": [{ "trigger": "dies", "effects": [{ "gainLife": 1 }], "text": "When this creature dies, you gain 1 life." }] }
            """));
        var first = duel.InHand(Duel.P0, Bolt());
        var second = duel.InHand(Duel.P0, Bolt());
        var sweep = duel.InHand(Duel.P0, Make("Plain Purge", "Sorcery", "{0}", null, "Destroy all creatures.", """
            { "spell": { "effects": [{ "destroy": { "each": { "types": ["creature"] } } }], "text": "Destroy all creatures." } }
            """));
        var aim = order == 2 ? nest : tomb;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == aim)).ToList();
        duel.Attacker.Act = order switch
        {
            0 => Steps(Cast(first)),
            1 => Steps(Cast(sweep)),
            _ => Steps(Cast(first), legal =>
            {
                if (duel.Game.State.Stack.Count > 0) return null; // once the first one has resolved, the other creature is the target
                aim = tomb;
                return Cast(second)(legal);
            }),
        };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, life), (duel.Card(tomb).Zone, Life(duel, Duel.P0)));
    }

    [Fact]
    public async Task DamageToACounteredCreatureIsPreventedAndOneCounterIsRemoved()
    {
        var duel = new Duel();
        var wall = duel.Add(Duel.P1, Make("Warded Wall", "Creature — Wall", "{1}", "2/2", "If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove a +1/+1 counter from it.", """
            { "preventsDamageToSelfWhileCountered": true }
            """));
        var grow = duel.InHand(Duel.P0, Growth());
        var spark = duel.InHand(Duel.P0, Bolt());
        AimAt(duel, wall);
        duel.Attacker.Act = Steps(Cast(grow), legal => duel.Game.State.Stack.Count == 0 ? Cast(spark)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, 0), (duel.Card(wall).Zone, duel.Card(wall).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    [Fact]
    public async Task CombatDamageFromTwoBlockersRemovesOnlyOneCounter()
    {
        var duel = new Duel();
        var wall = duel.Add(Duel.P0, Make("Warded Wall", "Creature — Wall", "{1}", "2/2", "If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove a +1/+1 counter from it.", """
            { "preventsDamageToSelfWhileCountered": true }
            """));
        var firstGrow = duel.InHand(Duel.P0, Growth("First Growth"));
        var secondGrow = duel.InHand(Duel.P0, Growth("Second Growth"));
        var blockerOne = duel.Add(Duel.P1, Bear("Blocker One"));
        var blockerTwo = duel.Add(Duel.P1, Bear("Blocker Two"));
        AimAt(duel, wall);
        duel.Attacker.Act = Steps(Cast(firstGrow), Cast(secondGrow));
        duel.Attacker.Attack = (_, _, defenders) => duel.Game.State.TurnNumber == 1 ? new[] { new AttackDeclaration(wall, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blockerOne, wall), new BlockDeclaration(blockerTwo, wall) };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, 1), (duel.Card(wall).Zone, duel.Card(wall).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task ACreatureCantAttackUnlessTheDefenderHasSevenCardsInTheGraveyard(int cards, bool attacks)
    {
        var duel = new Duel();
        var hound = duel.Add(Duel.P0, Make("Grave Hound", "Creature — Dog", "{1}", "3/3", "This creature can't attack unless defending player has seven or more cards in their graveyard.", """
            { "cantAttackUnlessDefenderGraveyard": 7 }
            """));
        for (int i = 0; i < cards; i++) PutInGraveyard(duel, Duel.P1, Bear("Dusty Bear"));
        AttackWith(duel, hound);

        await duel.RunUntilTurn();

        Assert.Equal(attacks ? 17 : 20, Life(duel, Duel.P1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NeitherPlayerDiscardsToTheMaximumHandSize(bool rule)
    {
        var duel = new Duel();
        if (rule) duel.Add(Duel.P0, Make("Open Hands", "Enchantment", "{0}", null, "Players have no maximum hand size.", """{ "playersHaveNoMaximumHandSize": true }"""));
        for (int i = 0; i < 9; i++)
        {
            duel.InHand(Duel.P0, Bear());
            duel.InHand(Duel.P1, Bear());
        }
        int discards = 0;
        duel.Game.EventRaised += e => discards += e is CardMoved { From: Zone.Hand, To: Zone.Graveyard } ? 1 : 0;

        await duel.RunUntilTurn(3);

        Assert.Equal(rule, discards == 0);
    }

    [Theory]
    [InlineData(0, 1)] // an instant you control deals damage to a player
    [InlineData(1, 0)] // an instant you control deals damage to a creature
    [InlineData(2, 0)] // another creature you control deals damage to a player
    public async Task TheScribeDrawsOnlyForDamageToAPlayerFromItselfOrASpell(int source, int draws)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Spark Scribe", "Creature — Human", "{1}", "1/1", "Whenever a source you control deals damage to a player, if it's this creature or an instant or sorcery spell, draw a card.", """
            { "abilities": [{ "trigger": "yourSourceDealsDamageToPlayer", "filter": { "anyOf": [{ "self": true }, { "types": ["instant", "sorcery"], "isSpell": true }] }, "effects": [{ "draw": 1 }], "text": "Whenever a source you control deals damage to a player, if it's this creature or an instant or sorcery spell, draw a card." }] }
            """));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        int drawn = 0;
        bool counting = false;
        duel.Game.EventRaised += e =>
        {
            if (counting && e is CardDrawn { Player: var player } && player == Duel.P0) drawn++;
        };
        if (source == 2)
        {
            var raider = duel.Add(Duel.P0, Bear("Raider Bear"));
            duel.Attacker.Attack = (_, _, defenders) =>
            {
                counting = true;
                return new[] { new AttackDeclaration(raider, defenders[0]) };
            };
        }
        else
        {
            var spark = duel.InHand(Duel.P0, Bolt());
            if (source == 0) duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
            else AimAt(duel, bear);
            duel.Attacker.Act = Steps(legal =>
            {
                var cast = Cast(spark)(legal);
                counting |= cast is not null;
                return cast;
            });
        }

        await duel.RunUntilTurn();

        Assert.Equal(draws, drawn);
    }

    [Fact]
    public async Task LifeGainCountsTheCardTypesAmongPermanentsAndGraveyard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Add(Duel.P0, Make("Quiet Charm", "Enchantment", "{1}", null, "", null));
        PutInGraveyard(duel, Duel.P0, Make("Dusty Idol", "Artifact", "{1}", null, "", null));
        var count = duel.InHand(Duel.P0, Make("Count Up", "Sorcery", "{0}", null, "You gain life equal to the number of card types among permanents and cards in your graveyard.", """
            { "spell": { "effects": [{ "gainLife": "cardTypesAmongPermanentsAndGraveyard" }], "text": "You gain life equal to the number of card types among permanents and cards in your graveyard." } }
            """));
        duel.Attacker.Act = Steps(Cast(count));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    [Theory]
    [InlineData(6, 2)]
    [InlineData(7, -4)]
    public async Task AnAuraGivesMinusSixPowerWhileItsControllersGraveyardIsFull(int cards, int power)
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        for (int i = 0; i < cards; i++) PutInGraveyard(duel, Duel.P1, Bear("Old Bear"));
        var cloak = duel.InHand(Duel.P0, Make("Frail Cloak", "Enchantment — Aura", "{1}", null, "Enchant creature\nEnchanted creature gets -6/-0 while its controller has seven or more cards in their graveyard.", """
            { "abilities": [{ "static": { "affects": "enchanted", "pump": [-6, 0], "while": { "atLeast": { "graveyard": {}, "of": "attachedController" }, "value": 7 } }, "text": "Enchanted creature gets -6/-0 while its controller has seven or more cards in their graveyard." }] }
            """, "Enchant"));
        duel.Lands(Duel.P0, 1);
        AimAt(duel, bear);
        duel.Attacker.Act = Steps(Cast(cloak));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, power), (duel.Card(cloak).Zone, duel.Card(bear).Power));
    }

    [Fact]
    public async Task NeitherPlayerCastsCreatureSpellsUntilTheEndOfYourNextTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var decree = duel.InHand(Duel.P0, Make("Grim Decree", "Sorcery", "{0}", null, "Players can't cast creature spells until the end of your next turn.", """
            { "spell": { "effects": [{ "spellsForbiddenUntilEndOfYourNextTurn": { "types": ["creature"] } }], "text": "Players can't cast creature spells until the end of your next turn." } }
            """));
        var mine = duel.InHand(Duel.P0, Bear("Early Bear"));
        var theirs = duel.InHand(Duel.P1, Bear("Late Bear"));
        int theirsCastOn = 0;
        duel.Attacker.Act = Steps(Cast(decree), Cast(mine));
        duel.Defender.Act = (_, legal) =>
        {
            var cast = Cast(theirs)(legal);
            if (cast is not null) theirsCastOn = duel.Game.State.TurnNumber;
            return cast ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn(5);

        Assert.Equal((Zone.Hand, 4), (duel.Card(mine).Zone, theirsCastOn));
    }

    [Fact]
    public async Task TheNextAdaptIgnoresItsCountersOnce()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var beast = duel.Add(Duel.P0, Make("Growing Beast", "Creature — Beast", "{2}", "2/2", "{1}: Adapt 1.", """
            { "abilities": [{ "cost": "{1}", "effects": [{ "adapt": 1 }], "text": "{1}: Adapt 1." }] }
            """));
        var familiar = duel.Add(Duel.P0, Make("Quiet Familiar", "Creature — Human", "{1}", "1/1", "{T}: The next time target creature adapts this turn, it adapts as though it had no +1/+1 counters on it.", """
            { "abilities": [{ "cost": "{T}", "targets": ["creature"], "effects": [{ "nextAdaptAsWithoutCounters": "target" }], "text": "{T}: The next time target creature adapts this turn, it adapts as though it had no +1/+1 counters on it." }] }
            """));
        AimAt(duel, beast);
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> adapt = legal => duel.Game.State.Stack.Count == 0 ? Activate(beast)(legal) : null;
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> nudge = legal => duel.Game.State.Stack.Count == 0 ? Activate(familiar)(legal) : null;
        duel.Attacker.Act = Steps(adapt, nudge, adapt);

        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(beast).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnAdaptWithCountersAlreadyOnTheCreatureDoesNothing()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var beast = duel.Add(Duel.P0, Make("Growing Beast", "Creature — Beast", "{2}", "2/2", "{1}: Adapt 1.", """
            { "abilities": [{ "cost": "{1}", "effects": [{ "adapt": 1 }], "text": "{1}: Adapt 1." }] }
            """));
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> adapt = legal => duel.Game.State.Stack.Count == 0 ? Activate(beast)(legal) : null;
        duel.Attacker.Act = Steps(adapt, adapt);

        await duel.RunUntilTurn();

        Assert.Equal(1, duel.Card(beast).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(0, 20)] // no mana to pay the tax
    [InlineData(2, 18)] // paid, so the attack goes through
    public async Task AnOpponentMustPayToAttackYouWhileTheTaxLasts(int lands, int life)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spirit = duel.InHand(Duel.P0, Make("Warning Spirit", "Creature — Spirit", "{1}", "1/1", "When this creature enters, until your next turn, creatures your opponents control can't attack you or planeswalkers you control unless their controller pays {2} for each of those creatures.", """
            { "abilities": [{ "trigger": "enters", "effects": [{ "attackTaxUntilYourNextTurn": "{2}", "planeswalkersToo": true }], "text": "When this creature enters, until your next turn, creatures your opponents control can't attack you or planeswalkers you control unless their controller pays {2} for each of those creatures." }] }
            """));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        duel.Lands(Duel.P1, lands);
        duel.Attacker.Act = Steps(Cast(spirit));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal(life, Life(duel, Duel.P0));
    }

    [Fact]
    public async Task ASpellWithACopyTriggerResolvesTwice()
    {
        var duel = new Duel();
        var charm = duel.InHand(Duel.P0, Make("Mirror Charm", "Sorcery", "{0}", null, "You gain 1 life. When you cast this spell, copy it.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." }, "abilities": [{ "trigger": "castThis", "effects": [{ "copySpell": "self" }], "text": "When you cast this spell, copy it." }] }
            """));
        duel.Attacker.Act = Steps(Cast(charm));

        await duel.RunUntilTurn();

        Assert.Equal((22, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(charm).Zone));
    }

    [Fact]
    public async Task AMayPayTapCostWithoutTapCountTapsExactlyOneCreature()
    {
        var duel = new Duel();
        var first = duel.Add(Duel.P0, Bear("First Bear"));
        var second = duel.Add(Duel.P0, Bear("Second Bear"));
        var offer = duel.InHand(Duel.P0, Make("Tap Offer", "Sorcery", "{0}", null, "You may tap a creature you control. If you do, you gain 1 life.", """
            { "spell": { "effects": [{ "mayPay": "Tap a creature you control to gain 1 life?", "cost": { "tap": { "types": ["creature"] } }, "effects": [{ "gainLife": 1 }] }], "text": "You may tap a creature you control. If you do, you gain 1 life." } }
            """));
        duel.Attacker.Act = Steps(Cast(offer));

        await duel.RunUntilTurn();

        Assert.Equal((1, 21), ((duel.Card(first).Tapped ? 1 : 0) + (duel.Card(second).Tapped ? 1 : 0), Life(duel, Duel.P0)));
    }
}
