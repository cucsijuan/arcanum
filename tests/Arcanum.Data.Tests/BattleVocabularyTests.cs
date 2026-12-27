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
/// Vocabulary for a disturbed double-faced card, a battle with its defense and protector, a land put from hand again and again, cards cast from the top of
/// the library under a condition, creatures sacrificed unless their controller pays life, a damage condition at the end step and a trigger filter that
/// matches a token copy of its source. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class BattleVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"battle-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["colors"] = colors ?? new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A nonmodal double-faced card: the front face, and the back face beside it. The script, if any, describes the front face and its "back".</summary>
    private static CardDefinition MakeDouble(string front, string frontType, string? frontCost, string? frontPt, string frontText, string back, string backType, string backText, string? script)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = front, ["mana_cost"] = frontCost, ["type_line"] = frontType, ["oracle_text"] = frontText, ["power"] = frontPt?.Split('/')[0], ["toughness"] = frontPt?.Split('/')[1] },
            new Dictionary<string, object?> { ["name"] = back, ["mana_cost"] = "", ["type_line"] = backType, ["oracle_text"] = backText, ["power"] = "3", ["toughness"] = "3" },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"battle-vocabulary-{_next++}", ["name"] = $"{front} // {back}", ["layout"] = "transform", ["type_line"] = $"{frontType} // {backType}", ["oracle_text"] = "", ["card_faces"] = faces,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    /// <summary>The cast of a card's back face, as from a graveyard by disturb.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> CastBack(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card && a.Back);

    /// <summary>A two-player game: player 0 (the attacker seat) and player 1 (the defender seat), with lands only in the libraries.</summary>
    private sealed class Duel
    {
        public static readonly PlayerId P0 = new(0), P1 = new(1);

        public Seat Attacker { get; } = new();
        public Seat Defender { get; } = new();
        public Game Game { get; }

        /// <summary>The attacker's library: forests unless a test gives its own cards (the library is shuffled when the game starts).</summary>
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, int startingHandSize = 0)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = startingHandSize }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands),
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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"Disturb {1}{W}": cast from the graveyard with its back face up, it enters as the back face, and when destroyed it is exiled instead.</summary>
    [Fact]
    public async Task ADisturbedCardIsCastBackFaceUpAndExiledWhenDestroyed()
    {
        var duel = new Duel();
        var lantern = PutInGraveyard(duel, Duel.P0, MakeDouble("Dusk Lantern", "Creature — Spirit", "{2}{W}", "2/2", "Disturb {1}{W}", "Lantern Wraith", "Creature — Spirit",
            "If Lantern Wraith would be put into a graveyard from anywhere, exile it instead.", null));
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Plains);
        var kill = duel.InHand(Duel.P0, Make("Dusk Snuff", "Sorcery", "{0}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        var plan = new Queue<Func<IReadOnlyList<PlayerAction>, PlayerAction?>>(new[] { CastBack(lantern), Cast(kill) });
        var offered = new List<CastSpell>();
        string? nameOnBattlefield = null;
        duel.Attacker.Act = (_, legal) =>
        {
            offered.AddRange(legal.OfType<CastSpell>().Where(c => c.Card == lantern));
            if (duel.Game.State.Stack.Count > 0 || plan.Count == 0 || plan.Peek()(legal) is not { } action) return PassPriority.Instance;
            plan.Dequeue();
            nameOnBattlefield = duel.Card(lantern).Name;
            return action;
        };
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == lantern)).ToList();

        await duel.RunUntilTurn();

        Assert.NotEmpty(offered);
        Assert.All(offered, c => Assert.True(c.Back));
        Assert.Equal(("Lantern Wraith", Zone.Exile), (nameOnBattlefield, duel.Card(lantern).Zone));
    }

    /// <summary>"Battle — Siege" with defense 4: it enters with four defense counters, protected by an opponent.</summary>
    [Fact]
    public async Task ABattleEntersWithItsDefenseProtectedByAnOpponent()
    {
        var duel = new Duel();
        var siege = duel.InHand(Duel.P0, MakeDouble("Harrow Siege", "Battle — Siege", "{2}", null, "", "Harrow Watch", "Creature — Soldier",
            "Whenever a creature you control dies, you gain 1 life.", """
            { "defense": 4, "back": { "abilities": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "gainLife": 1 }], "text": "Whenever a creature you control dies, you gain 1 life." }] } }
            """));
        duel.Lands(Duel.P0, 2);
        duel.Attacker.Act = Steps(Cast(siege));

        await duel.RunUntilTurn();

        Assert.Equal(4, duel.Card(siege).CounterCount(CounterKind.Defense));
        Assert.Equal(Duel.P1, duel.Card(siege).Protector);
    }

    /// <summary>"Put a land card from your hand onto the battlefield tapped. If you do, draw a card and repeat this process.": the player declines the third time, so two lands enter and the creature stays in hand.</summary>
    [Fact]
    public async Task ALandIsPutFromHandAgainAndAgainWhileThePlayerAccepts()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Land Drop", "Sorcery", "{0}", null, "Put a land card from your hand onto the battlefield tapped. If you do, draw a card and repeat this process.", """
            { "spell": { "effects": [{ "putFromHand": { "types": ["land"] }, "one": true, "tapped": true, "ifYouDo": [{ "draw": 1 }, { "repeatProcess": true }] }], "text": "Put a land card from your hand onto the battlefield tapped. If you do, draw a card and repeat this process." } }
            """));
        var bear = duel.InHand(Duel.P0, Bear());
        duel.InHand(Duel.P0, GenericCards.Forest);
        duel.InHand(Duel.P0, GenericCards.Forest);
        int asked = 0;
        duel.Attacker.Choose = (_, request) => asked++ < 2 ? request.Options.Take(1).Select(c => c.Id).ToList() : new List<CardId>();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var tapped = duel.Game.State.Battlefield.Select(duel.Card).Count(c => c.Name == "Forest" && c.Tapped);
        Assert.Equal((2, 3, Zone.Hand), (tapped, duel.Game.State.GetPlayer(Duel.P0).Hand.Count, duel.Card(bear).Zone));
    }

    /// <summary>"Exile the top card of your library. Until end of turn, you may cast it if it's red.": a red card can be cast from exile, a green one can't.</summary>
    [Theory]
    [InlineData("{R}", Zone.Battlefield)] // red: cast from exile as a creature
    [InlineData("{G}", Zone.Exile)] // green: stays in exile, not castable
    public async Task TheTopCardOfTheLibraryIsCastOnlyWhenItMeetsTheCondition(string cost, Zone expected)
    {
        var duel = new Duel(new[] { Bear("Top Bear", "2/2", cost) });
        var top = duel.Game.State.GetPlayer(Duel.P0).Library.Single();
        var peek = duel.InHand(Duel.P0, Make("Top Peek", "Sorcery", "{0}", null, "Exile the top card of your library. Until end of turn, you may cast it if it's red.", """
            { "spell": { "effects": [{ "exileTopPlayable": 1, "castOnly": true, "playableIf": { "colors": ["R"] } }], "text": "Exile the top card of your library. Until end of turn, you may cast it if it's red." } }
            """));
        duel.Lands(Duel.P0, 2);
        duel.Attacker.Act = Steps(Cast(peek), Cast(top));

        await duel.RunUntilTurn();

        Assert.Equal(expected, duel.Card(top).Zone);
    }

    /// <summary>"Exile the top two cards of your library. You may cast red spells from among them this turn.": both cards are exiled, but only the red one is offered.</summary>
    [Fact]
    public async Task OnlyTheRedCardOfTheTopTwoIsOfferedFromExile()
    {
        var duel = new Duel(new[] { Bear("Red Top", "2/2", "{R}"), Bear("Green Top", "2/2", "{G}") });
        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        var red = library.Single(id => duel.Card(id).Name == "Red Top");
        var green = library.Single(id => duel.Card(id).Name == "Green Top");
        var peek = duel.InHand(Duel.P0, Make("Top Two Peek", "Sorcery", "{0}", null, "Exile the top two cards of your library. You may cast red cards from among them this turn.", """
            { "spell": { "effects": [{ "exileTopPlayable": 2, "chooseOne": false, "castOnly": true, "castFilter": { "colors": ["R"] } }], "text": "Exile the top two cards of your library. You may cast red cards from among them this turn." } }
            """));
        duel.Lands(Duel.P0, 1);
        var offered = new List<CardId>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count == 0 && duel.Card(peek).Zone == Zone.Hand) return Cast(peek)(legal) ?? PassPriority.Instance;
            offered.AddRange(legal.OfType<CastSpell>().Select(c => c.Card));
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { red }, offered.Distinct().ToArray());
        Assert.Equal((Zone.Exile, Zone.Exile), (duel.Card(red).Zone, duel.Card(green).Zone));
    }

    /// <summary>"Sacrifice each creature unless its controller pays 2 life for it": each player keeps the creature they paid for and pays 2 life; the other creature is sacrificed.</summary>
    [Fact]
    public async Task EachPlayerKeepsTheCreaturesTheyPayLifeFor()
    {
        var duel = new Duel();
        var keptA = duel.Add(Duel.P0, Bear("Plain Bear"));
        var sacrificedA = duel.Add(Duel.P0, Bear("Plain Bear"));
        var keptB = duel.Add(Duel.P1, Bear("Plain Bear"));
        var sweep = duel.InHand(Duel.P0, Make("Pay Or Sacrifice", "Sorcery", "{0}", null, "Sacrifice each creature unless its controller pays 2 life.", """
            { "spell": { "effects": [{ "sacrificeEachUnlessPaysLife": { "types": ["creature"], "controller": "any" }, "life": 2 }], "text": "Sacrifice each creature unless its controller pays 2 life." } }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == keptA).Select(c => c.Id).ToList();
        duel.Defender.Choose = (_, request) => request.Options.Where(c => c.Id == keptB).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(sweep));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Graveyard, Zone.Battlefield), (duel.Card(keptA).Zone, duel.Card(sacrificedA).Zone, duel.Card(keptB).Zone));
        Assert.Equal((18, 18), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"At the beginning of each end step, if you were dealt 4 or more damage this turn, you gain 5 life.": the trigger happens after 4 damage, not after 3.</summary>
    [Theory]
    [InlineData(4, 21)] // 20 - 4 + 5: the trigger resolves
    [InlineData(3, 17)] // 20 - 3: no trigger
    public async Task AnEndStepTriggerWaitsForFourDamageDealtToItsController(int damage, int expectedLife)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ember Idol", "Artifact", "{0}", null, "At the beginning of each end step, if you were dealt 4 or more damage this turn, you gain 5 life.", """
            { "abilities": [{ "trigger": "eachEndStep", "if": { "youDealtDamage": 4 }, "effects": [{ "gainLife": 5 }], "text": "At the beginning of each end step, if you were dealt 4 or more damage this turn, you gain 5 life." }] }
            """));
        var ping = duel.InHand(Duel.P1, Make("Ember Ping", "Instant", "{0}", null, $"Ember Ping deals {damage} damage to any target.", $$"""
            { "spell": { "targets": ["any"], "effects": [{ "damage": {{damage}}, "to": "target" }], "text": "Ember Ping deals {{damage}} damage to any target." } }
            """));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P0)).ToList();
        duel.Defender.Act = Steps(Cast(ping));

        await duel.RunUntilTurn();

        Assert.Equal(expectedLife, Life(duel, Duel.P0));
    }

    /// <summary>"Whenever this creature or another nontoken creature you control dies": a token copy of the creature dying triggers, another token dying doesn't.</summary>
    [Fact]
    public async Task ATokenCopyTriggersItsOwnDeathButAnotherTokenDoesNot()
    {
        var duel = new Duel();
        var watcher = Make("Ember Watch", "Creature — Soldier", "{0}", "1/1", "Whenever this creature or another nontoken creature you control dies, you gain 1 life.", """
            { "abilities": [{ "trigger": "creatureDies", "filter": { "anyOf": [ { "self": true }, { "types": ["creature"], "controller": "you", "token": false } ] }, "effects": [{ "gainLife": 1 }], "text": "Whenever this creature or another nontoken creature you control dies, you gain 1 life." }] }
            """) with { IsToken = true };
        var copy = duel.Add(Duel.P0, watcher);
        var other = duel.Add(Duel.P0, Bear("Plain Bear") with { IsToken = true });
        var kill = Make("Ember Snuff", "Sorcery", "{0}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """);
        var plan = new Queue<(CardId Spell, CardId Victim)>(new[] { (duel.InHand(Duel.P0, kill), copy), (duel.InHand(Duel.P0, kill), other) });
        CardId victim = copy;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == victim)).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || plan.Count == 0 || Cast(plan.Peek().Spell)(legal) is not { } action) return PassPriority.Instance;
            victim = plan.Dequeue().Victim;
            return action;
        };

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }
}
