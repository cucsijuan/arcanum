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
/// Script vocabulary of the remaining cards of a block of counters, companions, cycling and planeswalkers: one or two tests for each card, with the
/// outcome its text says. Cards are invented, built from JSON scripts, and played in a small two-player game.
/// </summary>
public class ApexVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"apex-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>Chooses the given cards as <see cref="Pick"/> does, and player 0 for a "target player" spec (the partner trigger of a card with "Partner with").</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> PickOrPlayer(params CardId?[] cards)
    {
        var pick = Pick(cards);
        return (view, request) => request.LegalAt(0).Any(t => t.Card is null && t.Player is not null)
            ? new[] { new Arcanum.Engine.Abilities.Target(null, Duel.P0) }
            : pick(view, request);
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

    /// <summary>A step taken only once nothing is on the stack: a spell cast after a trigger waits until the trigger has resolved.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> WhenEmpty(Duel duel, Func<IReadOnlyList<PlayerAction>, PlayerAction?> step) =>
        legal => duel.Game.State.Stack.Count == 0 ? step(legal) : null;

    /// <summary>The ability of a permanent (or card) as a player action, by its index among its activated abilities.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Ability(CardId source, int index) =>
        legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source && a.Index == index);

    /// <summary>The first ability of a permanent (or card) as a player action: a scripted ability, or a mana ability of a permanent that makes mana.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    /// <summary>A mana ability of a permanent, or else its scripted ability.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Use(CardId source) => legal =>
        (PlayerAction?)legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source)
        ?? legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Player Me(Duel duel) => duel.Game.State.GetPlayer(Duel.P0);

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static void Put(Duel duel, PlayerId owner, CardDefinition card, int count)
    {
        for (int i = 0; i < count; i++) duel.Add(owner, card);
    }

    /// <summary>A free instant or sorcery with this spell object (for example <c>{"effects": [...]}</c>), its mana cost {0}.</summary>
    private static CardDefinition Spell(string name, string body, string type = "Sorcery") => Make(name, type, "{0}", null, "Spell.", """{"spell": """ + body + "}");

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>A creature with cycling {2} and nothing else: its card can be cycled from hand.</summary>
    private static CardDefinition HollowDrifter() => Make("Hollow Drifter", "Creature — Spirit", "{4}", "3/3", "Cycling {2}", null, null, "Cycling");

    /// <summary>The planeswalker of the exile tests: its three abilities, in the order of the card.</summary>
    private static CardDefinition Marro() => Make("Marro, Ashen Outcast", "Legendary Planeswalker — Marro", "{3}{R}{R}", null, "+1: Exile the top three cards of your library. Creature cards exiled this way gain \"You may cast this card from exile as long as you control a Marro planeswalker.\"\n−2: Exile target creature you control, then reveal cards from the top of your library until you reveal a creature card with greater mana value. Put that card onto the battlefield and the rest on the bottom of your library in a random order.\n−7: Each creature you control deals damage equal to its power to each opponent.", """
        {"abilities": [{"cost": "+1", "effects": [{"exileTopPlayable": 3, "chooseOne": false, "forever": true, "castOnly": true, "castTypes": ["creature"], "while": {"control": {"types": ["planeswalker"], "subtype": "Marro"}}}], "text": "+1: Exile the top three cards of your library. Creature cards exiled this way gain \"You may cast this card from exile as long as you control a Marro planeswalker.\""}, {"cost": "-2", "targets": ["creature:you"], "effects": [{"exile": "target"}, {"revealUntil": {"types": ["creature"], "greaterManaValueThanExiled": true}, "to": "battlefield"}], "text": "−2: Exile target creature you control, then reveal cards from the top of your library until you reveal a creature card with greater mana value. Put that card onto the battlefield and the rest on the bottom of your library in a random order."}, {"cost": "-7", "effects": [{"eachDealsDamageEqualToPower": {"each": {"types": ["creature"], "controller": "you"}}, "to": "opponents"}], "text": "−7: Each creature you control deals damage equal to its power to each opponent."}]}
        """);

    // ------------------------------------------------------------------ creatures that enter with choices, counters and damage

    /// <summary>"When Teodric enters, exile another creature you control until Teodric leaves the battlefield. When you do, distribute X +1/+1 counters among any number of target creatures, where X is the exiled creature's power": the creature is exiled and two counters go on the target.</summary>
    private static CardDefinition Teodric() => Make("Teodric, Scavenging Sentinel", "Legendary Creature — Hyena Beast", "{2}{G}{W}", "3/3", "Partner with Corvin, Glade Runner\nVigilance\nWhen Teodric enters, exile another creature you control until Teodric leaves the battlefield. When you do, distribute X +1/+1 counters among any number of target creatures, where X is the exiled creature's power.", """
        {"abilities": [{"trigger": "enters", "effects": [{"choose": {"types": ["creature"], "controller": "you", "other": true}}, {"exileUntilLeaves": "chosen"}, {"whenYouDo": {"if": {"atLeast": {"exiled": {}}, "value": 1}, "amount": "lastExiledCreaturePower", "targets": [{"kind": "creature", "controller": "any", "anyNumber": true, "text": "any number of target creatures"}], "targetRule": "allDifferent", "effects": [{"distributeCounters": "triggerAmount"}], "text": "Distribute X +1/+1 counters among any number of target creatures, where X is the exiled creature's power."}}], "text": "When Teodric enters, exile another creature you control until Teodric leaves the battlefield. When you do, distribute X +1/+1 counters among any number of target creatures, where X is the exiled creature's power."}]}
        """, null, "Partner with", "Vigilance", "Partner");

    [Fact]
    public async Task TheCreatureIsExiledAndTheCountersGoOnTheTarget()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        duel.Add(Duel.P0, GenericCards.Plains);
        var bear = duel.Add(Duel.P0, Bear());
        var foe = duel.Add(Duel.P1, Bear());
        var teodric = duel.InHand(Duel.P0, Teodric());
        duel.Attacker.Targets = PickOrPlayer(foe);
        duel.Attacker.Act = Steps(Cast(teodric));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, 2), (duel.Card(bear).Zone, duel.Card(foe).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>The exiled creature returns when Teodric leaves the battlefield.</summary>
    [Fact]
    public async Task TheExiledCreatureReturnsWhenTeodricLeavesTheBattlefield()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, Bear());
        var foe = duel.Add(Duel.P1, Bear("Iron Hound", "3/3", "{3}"));
        var teodric = duel.InHand(Duel.P0, Teodric());
        var smite = duel.InHand(Duel.P0, Spell("Smite Down Hard", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""", "Instant"));
        CardId? target = foe;
        duel.Attacker.Targets = (view, request) => PickOrPlayer(target)(view, request);
        duel.Attacker.Act = Steps(Cast(teodric), WhenEmpty(duel, legal => { target = teodric; return Cast(smite)(legal); }));
        await duel.RunUntilTurn();
        Assert.Equal((1, Zone.Graveyard), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Plain Bear"), duel.Card(teodric).Zone));
    }

    /// <summary>"For each opponent, choose up to one target creature that player controls, then return that creature to its owner's hand unless its controller has you draw a card": yes keeps the creature and draws, no bounces it.</summary>
    [Theory]
    [InlineData(true, Zone.Battlefield, 1)]
    [InlineData(false, Zone.Hand, 0)]
    public async Task AnOpponentsCreatureStaysOnlyIfItsControllerHasYouDraw(bool draws, Zone foeZone, int hand)
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 3);
        var foe = duel.Add(Duel.P1, Bear());
        var gambit = duel.InHand(Duel.P0, Make("Lure Gambit", "Instant", "{2}{U}", null, "For each opponent, choose up to one target creature that player controls, then return that creature to its owner's hand unless its controller has you draw a card.", """
            {"spell": {"targets": [{"kind": "creature", "controller": "opponent", "optional": true, "perPlayer": true, "text": "up to one target creature that player controls"}], "effects": [{"bounceUnlessControllerHasYouDraw": "eachTarget"}], "text": "For each opponent, choose up to one target creature that player controls, then return that creature to its owner's hand unless its controller has you draw a card."}}
            """));
        duel.Defender.YesNo = (_, _) => draws;
        duel.Attacker.Targets = Pick(foe);
        duel.Attacker.Act = Steps(Cast(gambit));
        await duel.RunUntilTurn();
        Assert.Equal((foeZone, hand), (duel.Card(foe).Zone, Me(duel).Hand.Count));
    }

    /// <summary>"Choose a creature card in your graveyard... Put those cards onto the battlefield under your control": each opponent chooses the card, which comes to the caster's battlefield, and the other stays.</summary>
    [Fact]
    public async Task AnOpponentChoosesACreatureCardFromTheirGraveyardForYou()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Swamp, 1);
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        var first = duel.InZone(Duel.P1, Bear("Hollow Bear"), Zone.Graveyard);
        var second = duel.InZone(Duel.P1, Bear("Iron Hound", "3/3", "{3}"), Zone.Graveyard);
        var tithe = duel.InHand(Duel.P0, Make("Grave Tithe", "Sorcery", "{3}{B}", null, "Each opponent chooses a creature card in their graveyard. Put those cards onto the battlefield under your control.", """{"spell": {"effects": [{"eachChoosesFromGraveyardForYou": {"types": ["creature"]}}], "text": "Each opponent chooses a creature card in their graveyard. Put those cards onto the battlefield under your control."}}"""));
        duel.Defender.Choose = (_, request) => request.Options.Where(c => c.Id == second).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(tithe));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Battlefield, Duel.P0, Zone.Graveyard), (duel.Card(second).Zone, duel.Card(second).Controller, duel.Card(first).Zone));
    }

    /// <summary>"This creature enters with your choice of a flying counter or a hexproof counter on it": the choice made is the counter it has.</summary>
    [Theory]
    [InlineData(0, CounterKind.Flying, CounterKind.Hexproof)]
    [InlineData(1, CounterKind.Hexproof, CounterKind.Flying)]
    public async Task ItEntersWithTheCounterYouChoose(int choice, CounterKind chosen, CounterKind other)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        Put(duel, Duel.P0, GenericCards.Forest, 5);
        var pteron = duel.InHand(Duel.P0, Make("Skyhide Pteron", "Creature — Dinosaur", "{5}{U}", "3/6", "This creature enters with your choice of a flying counter or a hexproof counter on it.", """{"entersWithCounterChoice": ["flying", "hexproof"]}"""));
        duel.Attacker.Option = (_, _) => choice;
        duel.Attacker.Act = Steps(Cast(pteron));
        await duel.RunUntilTurn();
        Assert.Equal((1, 0), (duel.Card(pteron).CounterCount(chosen), duel.Card(pteron).CounterCount(other)));
    }

    /// <summary>"This creature enters with your choice of two different counters on it from among menace, deathtouch, and lifelink": one choice for each counter, and two different kinds.</summary>
    [Fact]
    public async Task ItEntersWithTwoDifferentChosenCounters()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Swamp, 3);
        var gloom = duel.InHand(Duel.P0, Make("Gloomdancer", "Creature — Nightmare", "{1}{B}{B}", "3/3", "Deathtouch\nThis creature enters with your choice of two different counters on it from among menace, deathtouch, and lifelink.", """{"entersWithCounterChoice": ["menace", "deathtouch", "lifelink"], "entersWithCounterChoices": 2}""", null, "Deathtouch"));
        int picks = 0;
        duel.Attacker.Option = (_, _) => picks++;
        duel.Attacker.Act = Steps(Cast(gloom));
        await duel.RunUntilTurn();
        var kinds = duel.Card(gloom).Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
        Assert.Equal((2, 2, true), (picks, kinds.Count, kinds.All(k => k is CounterKind.Menace or CounterKind.Deathtouch or CounterKind.Lifelink)));
    }

    /// <summary>"At the beginning of combat on your turn, choose a kind of counter at random that this creature doesn't have on it ... Put a counter of that kind on this creature": one counter by the end of the first turn's combat, none on the opponent's turn.</summary>
    [Fact]
    public async Task ARandomCounterKindIsPutOnItAtTheBeginningOfYourCombat()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        var giant = duel.InHand(Duel.P0, Make("Prism Colossus", "Artifact Creature — Giant", "{3}", "3/3", "At the beginning of combat on your turn, choose a kind of counter at random that this creature doesn't have on it from among flying, first strike, deathtouch, hexproof, lifelink, menace, reach, trample, vigilance, and +1/+1. Put a counter of that kind on this creature.", """
            {"abilities": [{"trigger": "beginCombat", "effects": [{"randomMissingCounter": ["flying", "first strike", "deathtouch", "hexproof", "lifelink", "menace", "reach", "trample", "vigilance", "+1/+1"], "what": "self"}], "text": "At the beginning of combat on your turn, choose a kind of counter at random that this creature doesn't have on it from among flying, first strike, deathtouch, hexproof, lifelink, menace, reach, trample, vigilance, and +1/+1. Put a counter of that kind on this creature."}]}
            """));
        duel.Attacker.Act = Steps(Cast(giant));
        await duel.RunUntilTurn(3);
        var counters = duel.Card(giant).Counters;
        var kinds = new[] { CounterKind.Flying, CounterKind.FirstStrike, CounterKind.Deathtouch, CounterKind.Hexproof, CounterKind.Lifelink, CounterKind.Menace, CounterKind.Reach, CounterKind.Trample, CounterKind.Vigilance, CounterKind.PlusOnePlusOne };
        Assert.Equal((1, true), (counters.Values.Sum(), counters.Where(kv => kv.Value > 0).All(kv => kinds.Contains(kv.Key))));
    }

    /// <summary>"Lavaspring Venturer": as it enters, choose odd or even (the first option is odd); it has protection from each mana value of the chosen quality, so a spell of that parity can't target it.</summary>
    [Theory]
    [InlineData(0, "{1}", Zone.Battlefield, Zone.Hand)]
    [InlineData(0, "{0}", Zone.Graveyard, Zone.Graveyard)]
    [InlineData(1, "{0}", Zone.Battlefield, Zone.Hand)]
    [InlineData(1, "{1}", Zone.Graveyard, Zone.Graveyard)]
    public async Task ItHasProtectionFromTheChosenParity(int choice, string cost, Zone venturerZone, Zone spellZone)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        var venturer = duel.InHand(Duel.P0, Make("Lavaspring Venturer", "Creature — Human Soldier", "{2}{W}", "3/3", "As this creature enters, choose odd or even.\nThis creature has protection from each mana value of the chosen quality.", """{"chooseOnEnter": "oddOrEven", "abilities": [{"static": {"affects": "self", "pump": [0, 0], "protectionFromChosenParity": true}, "text": "This creature has protection from each mana value of the chosen quality."}]}"""));
        var strike = duel.InHand(Duel.P0, Make("Quiet Strike", "Instant", cost, null, "Destroy target creature.", """{"spell": {"targets": ["creature"], "effects": [{"destroy": "target"}]}}"""));
        duel.Attacker.Option = (_, _) => choice;
        duel.Attacker.Targets = Pick(venturer);
        duel.Attacker.Act = Steps(Cast(venturer), WhenEmpty(duel, Cast(strike)));
        await duel.RunUntilTurn();
        Assert.Equal((venturerZone, spellZone), (duel.Card(venturer).Zone, duel.Card(strike).Zone));
    }

    /// <summary>"As this Equipment becomes attached to a creature, choose a color. Equipped creature gets +2/+0 and has protection from the last chosen color": red is chosen, so a red spell can't target the creature.</summary>
    [Fact]
    public async Task EquippedCreatureGetsPlusTwoPowerAndProtectionFromTheChosenColor()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 6);
        duel.Lands(Duel.P1, 1);
        var bear = duel.Add(Duel.P0, Bear());
        var blade = duel.InHand(Duel.P0, Make("Warden Blade", "Artifact — Equipment", "{2}", null, "As this Equipment becomes attached to a creature, choose a color.\nEquipped creature gets +2/+0 and has protection from the last chosen color.\nEquip {3}", """
            {"choosesColorAsAttached": true, "abilities": [{"static": {"affects": "equipped", "pump": [2, 0], "protectionFromChosenColor": true}, "text": "Equipped creature gets +2/+0 and has protection from the last chosen color."}]}
            """, null, "Equip"));
        var bolt = duel.InHand(Duel.P1, Make("Searing Bolt", "Instant", "{R}", null, "Deal 2 damage to target creature.", """{"spell": {"targets": ["creature"], "effects": [{"damage": 2, "to": "target"}]}}""", new[] { "R" }));
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().FindIndex(o => o.Equals("red", StringComparison.OrdinalIgnoreCase)));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(blade), Activate(blade));
        duel.Defender.Targets = Pick(bear);
        duel.Defender.Act = (_, legal) => (duel.Card(blade).AttachedTo == bear ? Cast(bolt)(legal) : null) ?? PassPriority.Instance;
        await duel.RunUntilTurn();
        Assert.Equal((4, Zone.Hand), (duel.Card(bear).Power, duel.Card(bolt).Zone));
    }

    /// <summary>"If noncombat damage would be dealt to this creature, prevent that damage. Put a +1/+1 counter on this creature for each 1 damage prevented this way": two damage becomes two counters, and the creature survives.</summary>
    [Fact]
    public async Task NoncombatDamageIsPreventedAndBecomesCounters()
    {
        var duel = new Duel();
        var capridor = duel.Add(Duel.P0, Make("Gale Capridor", "Creature — Bird Goat", "{2}{W}", "1/3", "Flying\nIf noncombat damage would be dealt to this creature, prevent that damage. Put a +1/+1 counter on this creature for each 1 damage prevented this way.", """{"preventsNoncombatDamageToSelfForCounters": true}""", null, "Flying"));
        var blast = duel.InHand(Duel.P1, Spell("Quiet Blast", """{"targets": ["creature"], "effects": [{"damage": 2, "to": "target"}]}""", "Instant"));
        duel.Defender.Targets = Pick(capridor);
        duel.Defender.Act = Steps(Cast(blast));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Battlefield, 2, 3), (duel.Card(capridor).Zone, duel.Card(capridor).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(capridor).Power));
    }

    /// <summary>"Lethal damage dealt to creatures you control is determined by their power rather than their toughness": a 1/1 and a 0/4 die to two damage, and a 7/3 survives three.</summary>
    [Theory]
    [InlineData("1/1", 2, Zone.Graveyard)]
    [InlineData("0/4", 2, Zone.Graveyard)]
    [InlineData("7/3", 3, Zone.Battlefield)]
    public async Task LethalDamageOfYourCreaturesIsTheirPower(string pt, int damage, Zone expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ormen, Strength Incarnate", "Legendary Creature — Dinosaur", "{3}{R}{G}", "7/3", "Trample\nLethal damage dealt to creatures you control is determined by their power rather than their toughness.", """{"yourCreaturesLethalDamageByPower": true}""", null, "Trample"));
        var target = duel.Add(Duel.P0, Make("Gravel Brute", "Creature — Brute", "{1}", pt, "", null));
        var blast = duel.InHand(Duel.P0, Spell("Quiet Blast", $$"""{"targets": ["creature"], "effects": [{"damage": {{damage}}, "to": "target"}]}""", "Instant"));
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = Steps(Cast(blast));
        await duel.RunUntilTurn();
        Assert.Equal(expected, duel.Card(target).Zone);
    }

    // ------------------------------------------------------------------ spells that copy, draw and choose

    /// <summary>"If you would copy a spell one or more times, instead copy it that many times plus an additional time": the staff's copy makes two copies, so the spell and its copies gain three life.</summary>
    [Fact]
    public async Task ACopyMadeWithTheStaffIsMadeOneTimeMore()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 7);
        var staff = duel.Add(Duel.P0, Make("Echo Staff", "Artifact", "{3}", null, "If you would copy a spell one or more times, instead copy it that many times plus an additional time. You may choose new targets for the additional copy.\n{7}, {T}: Copy target instant or sorcery spell you control. You may choose new targets for the copy.", """
            {"copiesOfYourSpellsPlusOne": true, "abilities": [{"cost": "{7}, {T}", "targets": [{"kind": "spell", "controller": "you", "filter": {"types": ["instant", "sorcery"]}, "text": "target instant or sorcery spell you control"}], "effects": [{"copySpell": "target"}], "text": "{7}, {T}: Copy target instant or sorcery spell you control. You may choose new targets for the copy."}]}
            """));
        var trick = duel.InHand(Duel.P0, Spell("Quiet Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"));
        duel.Attacker.Act = Steps(Cast(trick), Activate(staff));
        await duel.RunUntilTurn();
        Assert.Equal(23, Life(duel, Duel.P0));
    }

    /// <summary>"Reveal the top seven cards... Put one of the chosen cards onto the battlefield, the other chosen cards into your hand, and the rest into your graveyard": of the two keyword cards one enters and one comes to hand, and the five lands go to the graveyard.</summary>
    [Fact]
    public async Task OneChosenCardEntersTheOthersGoToHandAndTheRestToTheGraveyard()
    {
        var flyer = Make("Gale Wing", "Creature — Bird", "{2}{U}", "2/2", "Flying", null, null, "Flying");
        var sentinel = Make("Watch Sentinel", "Creature — Soldier", "{2}{W}", "2/3", "Vigilance", null, null, "Vigilance");
        var duel = new Duel(new[] { flyer, sentinel }.Concat(Enumerable.Repeat(GenericCards.Forest, 5)));
        Put(duel, Duel.P0, GenericCards.Forest, 2);
        duel.Lands(Duel.P0, 4);
        var selection = duel.InHand(Duel.P0, Make("Keen Selection", "Sorcery", "{4}{G}{G}", null, "Reveal the top seven cards of your library. Choose from among them a card with flying, a card with first strike, and so on for double strike, deathtouch, haste, hexproof, indestructible, lifelink, menace, reach, trample, and vigilance. Put one of the chosen cards onto the battlefield, the other chosen cards into your hand, and the rest into your graveyard.", """
            {"spell": {"effects": [{"revealTopOnePerKeyword": 7, "keywords": ["Flying", "First strike", "Double strike", "Deathtouch", "Haste", "Hexproof", "Indestructible", "Lifelink", "Menace", "Reach", "Trample", "Vigilance"]}], "text": "Reveal the top seven cards of your library. Choose from among them a card with flying, a card with first strike, and so on for double strike, deathtouch, haste, hexproof, indestructible, lifelink, menace, reach, trample, and vigilance. Put one of the chosen cards onto the battlefield, the other chosen cards into your hand, and the rest into your graveyard."}}
            """));
        duel.Attacker.Act = Steps(Cast(selection));
        await duel.RunUntilTurn();
        Assert.Equal((1, 1, 6), (
            duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name is "Gale Wing" or "Watch Sentinel"),
            Me(duel).Hand.Count(id => duel.Card(id).Name is "Gale Wing" or "Watch Sentinel"),
            Me(duel).Graveyard.Count));
    }

    /// <summary>"Creature cards with flying in a graveyard": a creature with a flying card and a lifelink card in the graveyard puts a flying counter and a lifelink counter on the creature, and it gets a +1/+1 counter for each.</summary>
    [Fact]
    public async Task KeywordCountersGoOnACreatureAndAGraveyardKeywordGivesThemOnItself()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Swamp);
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        duel.InZone(Duel.P0, Make("Gale Wing", "Creature — Bird", "{2}{U}", "2/2", "Flying", null, null, "Flying"), Zone.Graveyard);
        duel.InZone(Duel.P0, Make("Ember Leech", "Creature — Leech", "{1}{B}", "1/1", "Lifelink", null, null, "Lifelink"), Zone.Graveyard);
        var oriel = duel.InHand(Duel.P0, Make("Oriel, Aspect Warper", "Legendary Creature — Nightmare Insect", "{2}{W}{B}{G}", "3/3", "When Oriel enters, put a flying counter on any creature you control if a creature card in your graveyard has flying. Repeat this process for first strike, double strike, deathtouch, hexproof, indestructible, lifelink, menace, reach, trample, and vigilance. Then put a +1/+1 counter on Oriel for each counter put on a creature this way.", """
            {"abilities": [{"trigger": "enters", "effects": [{"keywordCountersForGraveyard": ["flying", "first strike", "double strike", "deathtouch", "hexproof", "indestructible", "lifelink", "menace", "reach", "trample", "vigilance"]}, {"counters": "countersPutThisWay", "what": "self"}], "text": "When Oriel enters, put a flying counter on any creature you control if a creature card in your graveyard has flying. Repeat this process for first strike, double strike, deathtouch, hexproof, indestructible, lifelink, menace, reach, trample, and vigilance. Then put a +1/+1 counter on Oriel for each counter put on a creature this way."}]}
            """));
        duel.Attacker.Act = Steps(Cast(oriel));
        await duel.RunUntilTurn();
        Assert.Equal((1, 1, 2), (duel.Card(oriel).CounterCount(CounterKind.Flying), duel.Card(oriel).CounterCount(CounterKind.Lifelink), duel.Card(oriel).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"When this enters, put a hexproof counter on target creature. Then move any number of counters from among creatures you control onto that creature": the target gets the hexproof counter and the counter of the other creature moves onto it.</summary>
    [Fact]
    public async Task TheTargetGetsAHexproofCounterAndTheCountersOfYourCreaturesMoveOntoIt()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 4);
        var first = duel.Add(Duel.P0, Bear("Hollow Bear"));
        duel.Card(first).Counters[CounterKind.PlusOnePlusOne] = 1;
        var second = duel.Add(Duel.P0, Bear("Iron Hound", "3/3", "{3}"));
        var bogbonder = duel.InHand(Duel.P0, Make("Thicket Bogbonder", "Creature — Human Druid", "{3}{G}", "3/3", "Flash\nHexproof\nWhen this creature enters, put a hexproof counter on target creature. Then move any number of counters from among creatures you control onto that creature.", """
            {"abilities": [{"trigger": "enters", "targets": ["creature"], "effects": [{"counters": 1, "kind": "hexproof", "what": "target"}, {"moveAnyCountersFromAmong": {"types": ["creature"], "controller": "you"}, "to": "target"}], "text": "When this creature enters, put a hexproof counter on target creature. Then move any number of counters from among creatures you control onto that creature."}]}
            """, null, "Flash", "Hexproof"));
        duel.Attacker.Targets = Pick(second);
        duel.Attacker.Act = Steps(Cast(bogbonder));
        await duel.RunUntilTurn();
        Assert.Equal((1, 1, 0), (duel.Card(second).CounterCount(CounterKind.Hexproof), duel.Card(second).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(first).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Exile the top three cards of your library... Creature cards exiled this way gain 'You may cast this card from exile as long as you control a Marro planeswalker'": the creature is castable from exile, the lands are exiled too.</summary>
    [Fact]
    public async Task ThePlusExilesTheTopThreeAndACreatureCanBeCastFromExile()
    {
        var hound = Bear("Ember Hound", "2/2", "{1}");
        var duel = new Duel(new[] { hound, GenericCards.Forest, GenericCards.Forest });
        var walker = duel.Add(Duel.P0, Marro());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        duel.Add(Duel.P0, GenericCards.Forest);
        bool castable = false;
        duel.Attacker.Act = Steps(Activate(walker), WhenEmpty(duel, legal =>
        {
            castable |= legal.OfType<CastSpell>().Any(a => duel.Card(a.Card).Zone == Zone.Exile);
            return null;
        }));
        await duel.RunUntilTurn();
        Assert.Equal((3, true), (Me(duel).Exile.Count, castable));
    }

    /// <summary>"−2: Exile target creature you control, then reveal cards from the top of your library until you reveal a creature card with greater mana value. Put that card onto the battlefield": the bear is exiled and the three-drop comes in, the lands go to the bottom.</summary>
    [Fact]
    public async Task TheMinusTwoExilesACreatureAndPutsTheNextGreaterCreatureOntoTheBattlefield()
    {
        var duel = new Duel(new[] { GenericCards.Forest, GenericCards.Forest, Make("Stone Ogre", "Creature — Ogre", "{2}{R}", "3/3", "", null) });
        var bear = duel.Add(Duel.P0, Bear());
        var walker = duel.Add(Duel.P0, Marro());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Ability(walker, 1));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, true, 2), (duel.Card(bear).Zone, duel.Game.State.PermanentsControlledBy(Duel.P0).Any(c => c.Name == "Stone Ogre"), Me(duel).Library.Count));
    }

    /// <summary>"−7: Each creature you control deals damage equal to its power to each opponent": a 2/2 and a 3/3 deal five.</summary>
    [Fact]
    public async Task TheMinusSevenMakesEachCreatureDealItsPowerToEachOpponent()
    {
        var duel = new Duel();
        var walker = duel.Add(Duel.P0, Marro());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 7;
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear("Stone Ogre", "3/3", "{2}{R}"));
        duel.Attacker.Act = Steps(Ability(walker, 2));
        await duel.RunUntilTurn();
        Assert.Equal(15, Life(duel, Duel.P1));
    }

    /// <summary>"Whenever Quilla attacks, exile the top card of each player's library and put a fetch counter on each of them. Put a +1/+1 counter on Quilla for each noncreature card exiled this way": two lands are exiled, Quilla gets two counters and deals five.</summary>
    [Fact]
    public async Task AttackingExilesTheTopCardOfEachLibraryAndNoncreatureCardsGrowIt()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Mountain, 3);
        Put(duel, Duel.P0, GenericCards.Forest, 2);
        var quilla = duel.InHand(Duel.P0, Make("Quilla, Cogwork Fetcher", "Legendary Creature — Elemental Dog", "{3}{R}{G}", "3/3", "Partner with Orsin, Avid Arcanist\nHaste\nWhenever Quilla attacks, exile the top card of each player's library and put a fetch counter on each of them. Put a +1/+1 counter on Quilla for each noncreature card exiled this way.", """
            {"abilities": [{"trigger": "attacks", "effects": [{"exileTop": 1, "who": "everyone"}, {"counters": 1, "kind": "fetch", "what": "exiled"}, {"counters": {"exiled": {"not": ["creature"]}}, "what": "self"}], "text": "Whenever Quilla attacks, exile the top card of each player's library and put a fetch counter on each of them. Put a +1/+1 counter on Quilla for each noncreature card exiled this way."}]}
            """, null, "Partner with", "Haste", "Partner"));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Attacker.Act = Steps(Cast(quilla));
        await duel.RunUntilTurn();
        Assert.Equal((2, 15, 1, 1), (
            duel.Card(quilla).CounterCount(CounterKind.PlusOnePlusOne),
            Life(duel, Duel.P1),
            Me(duel).Exile.Count,
            duel.Game.State.GetPlayer(Duel.P1).Exile.Count));
    }

    /// <summary>"You may play lands and cast noncreature spells from among cards you exiled that have fetch counters on them": the instant with a fetch counter is cast from exile, the creature with one is not.</summary>
    [Theory]
    [InlineData(true, 21, Zone.Graveyard)]
    [InlineData(false, 20, Zone.Exile)]
    public async Task CardsExiledWithFetchCountersCanBeCastExceptCreatures(bool noncreature, int life, Zone zone)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, Make("Orsin, Avid Arcanist", "Legendary Creature — Human Wizard", "{2}{U}", "1/4", "Partner with Quilla, Cogwork Fetcher\nYou may play lands and cast noncreature spells from among cards you exiled that have fetch counters on them, and you may spend mana as though it were mana of any color to cast those spells.", """{"playsCardsYouExiledWithCounter": {"kind": "fetch", "spells": {"not": ["creature", "land"]}}}""", null, "Partner with", "Partner"));
        var card = noncreature ? Spell("Quiet Read", """{"effects": [{"gainLife": 1}]}""", "Instant") : Bear("Hollow Bear");
        var exiled = duel.InZone(Duel.P0, card, Zone.Exile);
        duel.Card(exiled).Counters[CounterKind.Fetch] = 1;
        duel.Card(exiled).ExiledBy = Duel.P0;
        duel.Attacker.Act = Steps(Cast(exiled));
        await duel.RunUntilTurn();
        Assert.Equal((life, zone), (Life(duel, Duel.P0), duel.Card(exiled).Zone));
    }

    // ------------------------------------------------------------------ permanents, extra turns and combat

    /// <summary>"Each player mills four cards" and "put a creature card with an even mana value from among the milled cards onto the battlefield": the even creature enters under the caster's control.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreatureWithAnEvenManaValueIsPutOntoTheBattlefieldFromTheMilledCards(bool wrongParity)
    {
        var milled = wrongParity ? Bear("Odd Bear", "2/2", "{1}") : Bear("Even Bear", "2/2", "{1}{G}");
        var duel = new Duel(new[] { milled, GenericCards.Forest, GenericCards.Forest, GenericCards.Forest });
        Put(duel, Duel.P0, GenericCards.Swamp, 6);
        var murdra = duel.InHand(Duel.P0, Make("Murdra, Deep Doom", "Legendary Creature — Demon Kraken", "{4}{U/B}{U/B}", "6/6", "Companion — Your starting deck contains only cards with even mana values.\nWhen Murdra enters, each player mills four cards. Put a creature card with an even mana value from among the milled cards onto the battlefield under your control.", """
            {"companion": {"each": {"evenManaValue": true}}, "abilities": [{"trigger": "enters", "effects": [{"mill": 4, "who": "everyone"}, {"takeMilled": {"types": ["creature"], "evenManaValue": true}, "count": 1, "to": "battlefield", "required": true}], "text": "When Murdra enters, each player mills four cards. Put a creature card with an even mana value from among the milled cards onto the battlefield under your control."}]}
            """, null, "Companion"));
        duel.Attacker.Act = Steps(Cast(murdra));
        await duel.RunUntilTurn();
        var entered = duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Even Bear");
        Assert.Equal((wrongParity ? 0 : 1, wrongParity ? 4 : 3), (entered, Me(duel).Graveyard.Count));
    }

    /// <summary>"Destroy all creatures. Each player loses life equal to the number of creatures they controlled that were destroyed this way": two of yours and one of theirs.</summary>
    [Fact]
    public async Task EveryCreatureIsDestroyedAndEachPlayerLosesLifeForTheirOwnCreatures()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Swamp, 2);
        Put(duel, Duel.P0, GenericCards.Forest, 4);
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear("Iron Hound", "3/3", "{3}"));
        duel.Add(Duel.P1, Bear("Gravel Brute", "2/2", "{1}"));
        var tempest = duel.InHand(Duel.P0, Make("Grim Tempest", "Sorcery", "{4}{B}{B}", null, "Destroy all creatures. Each player loses life equal to the number of creatures they controlled that were destroyed this way.", """{"spell": {"effects": [{"destroy": {"each": {"controller": "any", "types": ["creature"]}}}, {"eachPlayer": [{"loseLife": "destroyedThisWayTheirs"}]}], "text": "Destroy all creatures. Each player loses life equal to the number of creatures they controlled that were destroyed this way."}}"""));
        duel.Attacker.Act = Steps(Cast(tempest));
        await duel.RunUntilTurn();
        Assert.Equal((18, 19, 0), (Life(duel, Duel.P0), Life(duel, Duel.P1), duel.Game.State.Battlefield.Count(id => duel.Card(id).IsCreature)));
    }

    /// <summary>"Whenever a creature you control with menace becomes blocked, defending player sacrifices a creature of their choice that's blocking it": of the two blockers of the menace creature, one is sacrificed.</summary>
    [Fact]
    public async Task WhenAMenaceCreatureBecomesBlockedDefendingPlayerSacrificesABlocker()
    {
        var duel = new Duel();
        var raptor = duel.Add(Duel.P0, Make("Warren Raptor", "Creature — Nightmare Dinosaur", "{B}{R}", "2/2", "Menace\nWhenever a creature you control with menace becomes blocked, defending player sacrifices a creature of their choice that's blocking it.\n{B}{R}: Creatures you control with menace get +1/+0 until end of turn.", """
            {"abilities": [{"trigger": "creatureBecomesBlocked", "filter": {"types": ["creature"], "controller": "you", "keyword": "Menace"}, "effects": [{"sacrifice": 1, "who": "defendingPlayer", "filter": {"types": ["creature"], "blockingTriggered": true}}], "text": "Whenever a creature you control with menace becomes blocked, defending player sacrifices a creature of their choice that's blocking it."}, {"cost": "{B}{R}", "effects": [{"pump": [1, 0], "what": {"each": {"types": ["creature"], "controller": "you", "keyword": "Menace"}}}], "text": "{B}{R}: Creatures you control with menace get +1/+0 until end of turn."}]}
            """, null, "Menace"));
        var first = duel.Add(Duel.P1, Bear("Hollow Bear"));
        var second = duel.Add(Duel.P1, Bear("Iron Hound", "3/3", "{3}"));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(first, raptor), new BlockDeclaration(second, raptor) };
        await duel.RunUntilTurn();
        Assert.Equal(1, duel.Game.State.PermanentsControlledBy(Duel.P1).Count(c => c.IsCreature));
    }

    /// <summary>"Barrow Wanderer" with the flying of a creature card in any graveyard: it has flying only while such a card is in a graveyard.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ItHasFlyingWhileACreatureCardWithFlyingIsInAGraveyard(bool flyerInGraveyard, bool flies)
    {
        var duel = new Duel();
        var wanderer = duel.Add(Duel.P0, Make("Barrow Wanderer", "Creature — Shapeshifter", "{4}{B}", "4/4", "Changeling\nAs long as a creature card with flying is in a graveyard, this creature has flying. The same is true for fear, first strike, double strike, deathtouch, haste, landwalk, lifelink, protection, reach, trample, shroud, and vigilance.", """{"abilities": [{"static": {"affects": "self", "pump": [0, 0], "keywordsFromExiled": ["Flying", "Fear", "First strike", "Double strike", "Deathtouch", "Haste", "Landwalk", "Lifelink", "Protection", "Reach", "Trample", "Shroud", "Vigilance"], "keywordsFromGraveyards": true}, "text": "As long as a creature card with flying is in a graveyard, this creature has flying. The same is true for fear, first strike, double strike, deathtouch, haste, landwalk, lifelink, protection, reach, trample, shroud, and vigilance."}]}""", null, "Changeling"));
        if (flyerInGraveyard) duel.InZone(Duel.P1, Make("Gale Wing", "Creature — Bird", "{2}{U}", "2/2", "Flying", null, null, "Flying"), Zone.Graveyard);
        await duel.RunUntilTurn();
        Assert.Equal(flies, duel.Card(wanderer).Has(Keyword.Flying));
    }

    /// <summary>"Whenever this creature attacks, you may return an instant it had delved, on attack.</summary>
    [Fact]
    public async Task WhenItAttacksItMayReturnAnInstantOrSorceryExiledWithIt()
    {
        var duel = new Duel();
        var forager = duel.Add(Duel.P0, Make("Mistbound Forager", "Creature — Elemental Whale", "{4}{U}{U}", "3/3", "Delve\nFlying\nWhenever this creature attacks, you may return an instant or sorcery card exiled with this creature to its owner's hand.", """{"abilities": [{"trigger": "attacks", "effects": [{"may": "Return an instant or sorcery card exiled with this creature to its owner's hand?", "effects": [{"exiledWithThisToHand": {"types": ["instant", "sorcery"]}}]}], "text": "Whenever this creature attacks, you may return an instant or sorcery card exiled with this creature to its owner's hand."}]}""", null, "Delve", "Flying"));
        var delved = duel.InZone(Duel.P0, Spell("Quiet Read", """{"effects": [{"gainLife": 1}]}""", "Instant"), Zone.Exile);
        duel.Card(delved).ExiledWith = (forager, duel.Card(forager).Version);
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Hand, 17), (duel.Card(delved).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>"Forestwalk" and "When this creature enters, you may search your library for a Forest card, put it onto the battlefield tapped under target player's control": the Forest comes to the target opponent, tapped.</summary>
    [Fact]
    public async Task ASearchedForestEntersTappedUnderTheTargetPlayersControl()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        var dryad = duel.InHand(Duel.P0, Make("Grove Dryad", "Creature — Dryad", "{1}{G}{G}", "2/1", "Forestwalk\nWhen this creature enters, you may search your library for a Forest card, put it onto the battlefield tapped under target player's control, then shuffle.", """{"abilities": [{"trigger": "enters", "targets": ["player"], "effects": [{"may": "Search your library for a Forest card and put it onto the battlefield tapped under target player's control?", "effects": [{"search": {"subtype": "Forest"}, "to": "battlefield", "tapped": true, "underControlOf": "target"}]}], "text": "When this creature enters, you may search your library for a Forest card, put it onto the battlefield tapped under target player's control, then shuffle."}]}""", null, "Landwalk", "Forestwalk"));
        duel.Attacker.Targets = (_, _) => new[] { new Arcanum.Engine.Abilities.Target(null, Duel.P1) };
        // The search for a Forest is "up to one": the seat takes the card offered.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(dryad));
        bool tapped = false; // it untaps in that player's own untap step
        duel.Defender.Act = (_, _) => { tapped |= duel.Game.State.PermanentsControlledBy(Duel.P1).Any(c => c.Name == "Forest" && c.Tapped); return PassPriority.Instance; };
        await duel.RunUntilTurn();
        var stolen = duel.Game.State.PermanentsControlledBy(Duel.P1).Where(c => c.Name == "Forest").ToList();
        Assert.Equal((1, true, 19), (stolen.Count, tapped, Me(duel).Library.Count));
    }

    /// <summary>"Whenever this creature enters, you may return target instant or sorcery card with a cycling ability from your graveyard to your hand": the instant returns.</summary>
    [Fact]
    public async Task ItsEntersTriggerReturnsAnInstantWithCyclingFromYourGraveyard()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Mountain, 5);
        var trick = duel.InZone(Duel.P0, Make("Drift Spell", "Instant", "{1}{U}", null, "Cycling {2}\nYou gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}""", null, "Cycling"), Zone.Graveyard);
        var phoenix = duel.InHand(Duel.P0, Make("Cinderwing Phoenix", "Creature — Phoenix", "{3}{R}{R}", "4/2", "Flying\nWhen this creature enters, you may return target instant or sorcery card with a cycling ability from your graveyard to your hand.\nAt the beginning of each end step, if you cycled two or more cards this turn, return this card from your graveyard to your hand.", """
            {"abilities": [{"trigger": "enters", "targets": [{"kind": "graveyardCard", "controller": "you", "filter": {"types": ["instant", "sorcery"], "hasCycling": true}, "text": "target instant or sorcery card with a cycling ability from your graveyard"}], "effects": [{"may": "Return the target card to your hand?", "effects": [{"bounce": "target"}]}], "text": "When this creature enters, you may return target instant or sorcery card with a cycling ability from your graveyard to your hand."}, {"trigger": "eachEndStep", "fromGraveyard": true, "if": {"atLeast": "cycledThisTurn", "value": 2}, "effects": [{"bounce": "self"}], "text": "At the beginning of each end step, if you cycled two or more cards this turn, return this card from your graveyard to your hand."}]}
            """, null, "Flying"));
        duel.Attacker.Targets = Pick(trick);
        duel.Attacker.Act = Steps(Cast(phoenix));
        await duel.RunUntilTurn();
        Assert.Equal(Zone.Hand, duel.Card(trick).Zone);
    }

    /// <summary>"At the beginning of each end step, if you cycled two or more cards this turn, return this card from your graveyard to your hand": after two cyclings the phoenix in the graveyard comes back at the end step.</summary>
    [Fact]
    public async Task TheGraveyardPhoenixReturnsAtTheEndStepAfterTwoCyclings()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 4);
        var phoenix = duel.InZone(Duel.P0, Make("Cinderwing Phoenix", "Creature — Phoenix", "{3}{R}{R}", "4/2", "Flying\nWhen this creature enters, you may return target instant or sorcery card with a cycling ability from your graveyard to your hand.\nAt the beginning of each end step, if you cycled two or more cards this turn, return this card from your graveyard to your hand.", """
            {"abilities": [{"trigger": "enters", "targets": [{"kind": "graveyardCard", "controller": "you", "filter": {"types": ["instant", "sorcery"], "hasCycling": true}, "text": "target instant or sorcery card with a cycling ability from your graveyard"}], "effects": [{"may": "Return the target card to your hand?", "effects": [{"bounce": "target"}]}], "text": "When this creature enters, you may return target instant or sorcery card with a cycling ability from your graveyard to your hand."}, {"trigger": "eachEndStep", "fromGraveyard": true, "if": {"atLeast": "cycledThisTurn", "value": 2}, "effects": [{"bounce": "self"}], "text": "At the beginning of each end step, if you cycled two or more cards this turn, return this card from your graveyard to your hand."}]}
            """, null, "Flying"), Zone.Graveyard);
        var first = duel.InHand(Duel.P0, HollowDrifter());
        var second = duel.InHand(Duel.P0, HollowDrifter());
        duel.Attacker.Act = Steps(Activate(first), WhenEmpty(duel, Activate(second)));
        await duel.RunUntilTurn();
        Assert.Equal(Zone.Hand, duel.Card(phoenix).Zone);
    }

    /// <summary>"Exile target card with a cycling ability from your graveyard. Until the end of your next turn, you may play that card": the drifter is exiled and castable from there.</summary>
    [Fact]
    public async Task ACardWithCyclingInYourGraveyardIsExiledAndCanBePlayed()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Mountain, 9);
        var drifter = duel.InZone(Duel.P0, HollowDrifter(), Zone.Graveyard);
        var moloch = duel.InHand(Duel.P0, Make("Rootbound Moloch", "Creature — Lizard", "{4}{R}", "4/4", "When this creature enters, exile target card with a cycling ability from your graveyard. Until the end of your next turn, you may play that card.\nCycling {2}", """
            {"abilities": [{"trigger": "enters", "targets": [{"kind": "graveyardCard", "controller": "you", "filter": {"hasCycling": true}, "text": "target card with a cycling ability from your graveyard"}], "effects": [{"exile": "target", "mayPlayUntilEndOfNextTurn": true}], "text": "When this creature enters, exile target card with a cycling ability from your graveyard. Until the end of your next turn, you may play that card."}]}
            """, null, "Cycling"));
        bool castable = false;
        duel.Attacker.Targets = Pick(drifter);
        duel.Attacker.Act = Steps(Cast(moloch), WhenEmpty(duel, legal =>
        {
            castable |= legal.OfType<CastSpell>().Any(a => a.Card == drifter);
            return null;
        }));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, true), (duel.Card(drifter).Zone, castable));
    }

    /// <summary>"Cycling abilities you activate cost {2} less to activate": a cycling {2} costs nothing, so the card is cycled with no mana and a card is drawn.</summary>
    [Fact]
    public async Task CyclingAbilitiesCostTwoLess()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Cyclic Gizmo", "Artifact", "{2}", null, "Cycling abilities you activate cost {2} less to activate.", """{"abilities": [{"abilityCost": {"sources": {}, "amount": 2, "cyclingOnly": true}, "text": "Cycling abilities you activate cost {2} less to activate."}]}"""));
        var drifter = duel.InHand(Duel.P0, HollowDrifter());
        duel.Attacker.Act = Steps(Activate(drifter));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, 1), (duel.Card(drifter).Zone, Me(duel).Hand.Count));
    }

    /// <summary>"You may pay {0} rather than pay the cycling cost of the first card you cycle each turn": the first cycling is free.</summary>
    [Fact]
    public async Task TheFirstCyclingEachTurnCanBePaidWithNothing()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Nestor, Brood Warden", "Legendary Creature — Human Shaman", "{2}{U}{R}{W}", "2/5", "You may pay {0} rather than pay the cycling cost of the first card you cycle each turn.\nWhenever you draw your second card each turn, create a 2/2 red and white Dinosaur Cat creature token.", """{"firstCyclingEachTurnFree": true, "abilities": [{"trigger": "draw", "nth": 2, "effects": [{"tokens": 1, "token": {"name": "Dinosaur Cat", "types": "Creature — Dinosaur Cat", "power": 2, "toughness": 2, "colors": ["R", "W"]}}], "text": "Whenever you draw your second card each turn, create a 2/2 red and white Dinosaur Cat creature token."}]}"""));
        var drifter = duel.InHand(Duel.P0, HollowDrifter());
        duel.Attacker.Act = Steps(Activate(drifter));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, 1, 0), (duel.Card(drifter).Zone, Me(duel).Hand.Count, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Dinosaur Cat")));
    }

    /// <summary>"Whenever you draw your second card each turn, create a 2/2 red and white Dinosaur Cat creature token": a draw of two makes one token.</summary>
    [Fact]
    public async Task TheSecondCardDrawnEachTurnMakesADinosaurCat()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Nestor, Brood Warden", "Legendary Creature — Human Shaman", "{2}{U}{R}{W}", "2/5", "Whenever you draw your second card each turn, create a 2/2 red and white Dinosaur Cat creature token.", """{"abilities": [{"trigger": "draw", "nth": 2, "effects": [{"tokens": 1, "token": {"name": "Dinosaur Cat", "types": "Creature — Dinosaur Cat", "power": 2, "toughness": 2, "colors": ["R", "W"]}}], "text": "Whenever you draw your second card each turn, create a 2/2 red and white Dinosaur Cat creature token."}]}"""));
        var draw = duel.InHand(Duel.P0, Spell("Quiet Draw", """{"effects": [{"draw": 2}]}"""));
        duel.Attacker.Act = Steps(Cast(draw));
        await duel.RunUntilTurn();
        Assert.Equal((1, 2), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Dinosaur Cat"), Me(duel).Hand.Count));
    }

    /// <summary>"No more than one creature can attack each combat": three creatures are declared, and one attacks.</summary>
    [Fact]
    public async Task NoMoreThanOneCreatureAttacksEachCombat()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Hush Arbiter", "Artifact Creature — Construct", "{4}", "1/5", "No more than one creature can attack each combat.\nNo more than one creature can block each combat.", """{"oneAttackerEachCombat": true, "oneBlockerEachCombat": true}"""));
        duel.Add(Duel.P0, Bear("Hollow Bear"));
        duel.Add(Duel.P0, Bear("Iron Hound", "3/3", "{3}"));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        // Three creatures declared at once: the declaration is illegal and refused.
        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
    }

    /// <summary>"No more than one creature can block each combat": two creatures block one attacker, and only one of them may.</summary>
    [Fact]
    public async Task NoMoreThanOneCreatureBlocksEachCombat()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Hush Arbiter", "Artifact Creature — Construct", "{4}", "1/5", "No more than one creature can attack each combat.\nNo more than one creature can block each combat.", """{"oneAttackerEachCombat": true, "oneBlockerEachCombat": true}"""));
        var attacker = duel.Add(Duel.P0, Bear("Iron Hound", "3/3", "{3}"));
        var first = duel.Add(Duel.P1, Bear());
        var second = duel.Add(Duel.P1, Bear("Gravel Brute"));
        duel.Attacker.Attack = (_, possible, _) => possible.Where(c => c == attacker).Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(first, attacker), new BlockDeclaration(second, attacker) };
        // The second blocker is refused: the declaration is illegal.
        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
    }

    /// <summary>"Players can't cast spells of the chosen type": the archon's enters choice is instant, so the opponent's instant can't be cast.</summary>
    [Fact]
    public async Task PlayersCannotCastSpellsOfTheChosenType()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Lands(Duel.P0, 4);
        var archon = duel.InHand(Duel.P0, Make("Archon of Lasting Oath", "Creature — Archon", "{4}{G}{W}", "5/6", "Flying, vigilance, trample\nAs this creature enters, choose artifact, enchantment, instant, sorcery, or planeswalker.\nPlayers can't cast spells of the chosen type.", """{"chooseOnEnter": "cardType", "chooseCardTypeFrom": ["artifact", "enchantment", "instant", "sorcery", "planeswalker"], "playersCantCastChosenCardType": true}""", null, "Flying", "Vigilance", "Trample"));
        var trick = duel.InHand(Duel.P1, Spell("Quiet Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"));
        duel.Attacker.Option = (_, request) => request.Options.ToList().FindIndex(o => o.Contains("nstant", StringComparison.OrdinalIgnoreCase));
        duel.Attacker.Act = Steps(Cast(archon));
        duel.Defender.Act = (_, legal) => (duel.Card(archon).Zone == Zone.Battlefield ? Cast(trick)(legal) : null) ?? PassPriority.Instance;
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Hand, 20), (duel.Card(trick).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>"Chorus Howler": "Each creature you control with menace can't be blocked except by three or more creatures": two blockers are not enough, three are.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task AMenaceCreatureCanOnlyBeBlockedByThreeOrMore(int blockers, bool legal)
    {
        var duel = new Duel();
        var howler = duel.Add(Duel.P0, Make("Chorus Howler", "Creature — Human Warrior", "{1}{B/R}{B/R}", "2/2", "Menace\nEach creature you control with menace can't be blocked except by three or more creatures.", """{"abilities": [{"static": {"affects": "creatures:you", "filter": {"keyword": "Menace"}, "pump": [0, 0], "minimumBlockers": 3}, "text": "Each creature you control with menace can't be blocked except by three or more creatures."}]}""", null, "Menace"));
        var foes = Enumerable.Range(0, blockers).Select(_ => duel.Add(Duel.P1, Bear())).ToList();
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Defender.Block = (_, _) => foes.Select(f => new BlockDeclaration(f, howler)).ToArray();
        // Two blockers are refused; three may block, and the menace creature deals no damage to the player.
        if (!legal)
        {
            await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
            return;
        }
        await duel.RunUntilTurn();
        Assert.Equal(20, Life(duel, Duel.P1));
    }

    // ------------------------------------------------------------------ lands, artifacts and mana

    /// <summary>"This artifact enters tapped": cast with three Mountains, it comes in tapped.</summary>
    [Fact]
    public async Task ItEntersTapped()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        var refractor = duel.InHand(Duel.P0, Make("Prism Refractor", "Artifact", "{3}", null, "This artifact enters tapped.\nThis artifact has all activated abilities of all lands on the battlefield.\nYou may spend mana as though it were mana of any color to pay the activation costs of this artifact's abilities.", """{"entersTapped": true, "spendAnyColorOnOwnAbilities": true, "abilities": [{"static": {"affects": "self", "pump": [0, 0], "allLandsAbilities": true}, "text": "This artifact has all activated abilities of all lands on the battlefield."}]}"""));
        duel.Attacker.Act = Steps(Cast(refractor));
        await duel.RunUntilTurn();
        Assert.True(duel.Card(refractor).Tapped);
    }

    /// <summary>"This artifact has all activated abilities of all lands on the battlefield": a land's "{2}, {T}: Draw a card" is the artifact's too, paid with other mana.</summary>
    [Fact]
    public async Task ItHasTheActivatedAbilitiesOfTheLands()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        duel.Add(Duel.P0, Make("Prism Quarryfield", "Land", null, null, "{T}: Add {C}.\n{2}, {T}: Draw a card.", """{"tapForMana": "{C}", "abilities": [{"cost": "{2}, {T}", "effects": [{"draw": 1}], "text": "{2}, {T}: Draw a card."}]}"""));
        var refractor = duel.Add(Duel.P0, Make("Prism Refractor", "Artifact", "{3}", null, "This artifact enters tapped.\nThis artifact has all activated abilities of all lands on the battlefield.", """{"entersTapped": true, "spendAnyColorOnOwnAbilities": true, "abilities": [{"static": {"affects": "self", "pump": [0, 0], "allLandsAbilities": true}, "text": "This artifact has all activated abilities of all lands on the battlefield."}]}"""));
        duel.Attacker.Act = Steps(Activate(refractor));
        await duel.RunUntilTurn();
        Assert.Equal(1, Me(duel).Hand.Count);
    }

    /// <summary>"This creature enters with X +1/+1 counters on it": cast with X = 2, the hydra enters with two counters.</summary>
    [Fact]
    public async Task ItEntersWithXCounters()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 3);
        var hydra = duel.InHand(Duel.P0, Make("Stormhorn Hydra", "Creature — Goat Hydra", "{X}{G}", "0/0", "This creature enters with X +1/+1 counters on it.\n{2}: Put a +1/+1 counter on this creature, then you may reselect which player this creature is attacking. Only the player this creature is attacking may activate this ability and only during the declare attackers step.", """
            {"entersWithCounters": "X", "abilities": [{"cost": "{2}", "onlyAttackedPlayer": true, "activateIf": {"step": "DeclareAttackers"}, "effects": [{"counters": 1, "what": "self"}, {"may": "Reselect which player this creature is attacking?", "effects": [{"reselectAttack": "self", "playersOnly": true}]}], "text": "{2}: Put a +1/+1 counter on this creature, then you may reselect which player this creature is attacking. Only the player this creature is attacking may activate this ability and only during the declare attackers step."}]}
            """));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Act = Steps(Cast(hydra));
        await duel.RunUntilTurn();
        Assert.Equal((2, Zone.Battlefield), (duel.Card(hydra).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(hydra).Zone));
    }

    /// <summary>"{2}: Put a +1/+1 counter on this creature ... Only the player this creature is attacking may activate this ability and only during the declare attackers step": the attacked player pays two, and the hydra gets a counter before damage.</summary>
    [Fact]
    public async Task TheAttackedPlayerPaysTwoForACounterDuringDeclareAttackers()
    {
        var duel = new Duel();
        duel.Lands(Duel.P1, 2);
        var hydra = duel.Add(Duel.P0, Make("Stormhorn Hydra", "Creature — Goat Hydra", "{X}{G}", "0/0", "This creature enters with X +1/+1 counters on it.\n{2}: Put a +1/+1 counter on this creature, then you may reselect which player this creature is attacking. Only the player this creature is attacking may activate this ability and only during the declare attackers step.", """
            {"entersWithCounters": "X", "abilities": [{"cost": "{2}", "onlyAttackedPlayer": true, "activateIf": {"step": "DeclareAttackers"}, "effects": [{"counters": 1, "what": "self"}, {"may": "Reselect which player this creature is attacking?", "effects": [{"reselectAttack": "self", "playersOnly": true}]}], "text": "{2}: Put a +1/+1 counter on this creature, then you may reselect which player this creature is attacking. Only the player this creature is attacking may activate this ability and only during the declare attackers step."}]}
            """));
        duel.Card(hydra).Counters[CounterKind.PlusOnePlusOne] = 2;
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Attacker.YesNo = (_, _) => false;
        duel.Defender.YesNo = (_, _) => false;
        duel.Defender.Act = Steps(Activate(hydra));
        await duel.RunUntilTurn();
        Assert.Equal((3, 17), (duel.Card(hydra).CounterCount(CounterKind.PlusOnePlusOne), Life(duel, Duel.P1)));
    }

    /// <summary>"Exile a card from your graveyard: Add {C}. Spend this mana only to cast a spell that's one or more colors without {X} in its mana cost": the colorless mana pays the generic part of a colored spell.</summary>
    [Fact]
    public async Task ACardExiledFromYourGraveyardPaysForAColoredSpell()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Swamp, 2);
        var nest = duel.Add(Duel.P0, Make("Brood Nest", "Enchantment", "{1}{B}{G}{U}", null, "At the beginning of your upkeep, surveil 1.\nExile a card from your graveyard: Add {C}. Spend this mana only to cast a spell that's one or more colors without {X} in its mana cost.", """
            {"abilities": [{"trigger": "upkeep", "effects": [{"surveil": 1}], "text": "At the beginning of your upkeep, surveil 1."}, {"cost": "exileGraveyardCards:1", "effects": [{"addManaCombination": 1, "types": "{C}", "onlyFor": {"colorless": false, "noXInCost": true}}], "text": "Exile a card from your graveyard: Add {C}. Spend this mana only to cast a spell that's one or more colors without {X} in its mana cost."}]}
            """, null, "Surveil"));
        duel.InZone(Duel.P0, Bear(), Zone.Graveyard);
        var rite = duel.InHand(Duel.P0, Make("Ember Rite", "Sorcery", "{2}{B}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        duel.Attacker.YesNo = (_, _) => false;
        // The mana is made in the main phase, where the sorcery can be cast with it.
        duel.Attacker.Act = Steps(legal => duel.Game.State.Step == Step.PrecombatMain ? Use(nest)(legal) : null, Cast(rite));
        await duel.RunUntilTurn();
        Assert.Equal((21, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(rite).Zone));
    }

    /// <summary>"At the beginning of your upkeep, surveil 1": the top card goes to the graveyard when the surveil says so.</summary>
    [Fact]
    public async Task AtTheBeginningOfYourUpkeepYouSurveil()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Brood Nest", "Enchantment", "{1}{B}{G}{U}", null, "At the beginning of your upkeep, surveil 1.", """{"abilities": [{"trigger": "upkeep", "effects": [{"surveil": 1}], "text": "At the beginning of your upkeep, surveil 1."}]}""", null, "Surveil"));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        await duel.RunUntilTurn(3);
        Assert.Equal(1, Me(duel).Graveyard.Count);
    }

    /// <summary>"Each creature you control that's a Cat, Elemental, Nightmare, Dinosaur, or Beast gets +1/+1 and has vigilance": an other Beast gets the pump, and the companion's own text is not that of the creature itself.</summary>
    [Fact]
    public async Task OtherCreaturesOfTheListedTypesGetPlusOneAndVigilance()
    {
        var duel = new Duel();
        var ysara = duel.Add(Duel.P0, Make("Ysara, the Orphanguard", "Legendary Creature — Cat Beast", "{1}{G/W}{G/W}", "3/2", "Each other creature you control that's a Cat, Elemental, Nightmare, Dinosaur, or Beast gets +1/+1 and has vigilance.", """{"abilities": [{"static": {"affects": "creatures:you", "filter": {"anyOf": [{"subtype": "Cat"}, {"subtype": "Elemental"}, {"subtype": "Nightmare"}, {"subtype": "Dinosaur"}, {"subtype": "Beast"}]}, "other": true, "pump": [1, 1], "keywords": ["Vigilance"]}, "text": "Each other creature you control that's a Cat, Elemental, Nightmare, Dinosaur, or Beast gets +1/+1 and has vigilance."}]}""", null, "Vigilance", "Companion"));
        var beast = duel.Add(Duel.P0, Make("Beast Bear", "Creature — Beast", "{2}", "2/2", "", null));
        await duel.RunUntilTurn();
        Assert.Equal((3, true, 3), (duel.Card(beast).Power, duel.Card(beast).Has(Keyword.Vigilance), duel.Card(ysara).Power));
    }

    // ------------------------------------------------------------------ companion decks

    /// <summary>The companion condition of the cards that have one (rule 702.139a), checked as the game checks it: one deck that fulfils it and one that doesn't.</summary>
    [Theory]
    [InlineData(80, true)]
    [InlineData(79, false)]
    public void TheDeckNeedsTwentyCardsMoreThanTheMinimum(int size, bool fulfilled)
    {
        var solenne = Make("Solenne, Sky Nomad", "Legendary Creature — Bird Serpent", "{3}{W/U}{W/U}", "4/5", "Companion — Your starting deck contains at least twenty cards more than the minimum deck size.\nFlying\nWhen Solenne enters, exile any number of other nonland permanents you own and control. Return those cards to the battlefield at the beginning of the next end step.", """{"companion": {"extraCards": 20}, "abilities": [{"trigger": "enters", "effects": [{"flickerAnyNumber": {"not": ["land"], "controller": "you", "ownedByYou": true, "other": true}}], "text": "When Solenne enters, exile any number of other nonland permanents you own and control. Return those cards to the battlefield at the beginning of the next end step."}]}""", null, "Flying", "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, size).ToList();
        Assert.Equal(fulfilled, solenne.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"When Solenne enters, exile any number of other nonland permanents you own and control. Return those cards at the beginning of the next end step": the bear is back after the turn.</summary>
    [Fact]
    public async Task OtherPermanentsChosenOnEntryReturnAtTheNextEndStep()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Island, 5);
        duel.Add(Duel.P0, Bear());
        var solenne = duel.InHand(Duel.P0, Make("Solenne, Sky Nomad", "Legendary Creature — Bird Serpent", "{3}{W/U}{W/U}", "4/5", "Flying\nWhen Solenne enters, exile any number of other nonland permanents you own and control. Return those cards to the battlefield at the beginning of the next end step.", """{"abilities": [{"trigger": "enters", "effects": [{"flickerAnyNumber": {"not": ["land"], "controller": "you", "ownedByYou": true, "other": true}}], "text": "When Solenne enters, exile any number of other nonland permanents you own and control. Return those cards to the battlefield at the beginning of the next end step."}]}""", null, "Flying"));
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Name == "Plain Bear").Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(solenne));
        await duel.RunUntilTurn();
        Assert.Equal((1, 2), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Plain Bear"), duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature)));
    }

    /// <summary>"Companion: each permanent card in your starting deck has an activated ability": the activated abilities of your cards cost {2} less, and a card with {4} to activate costs {2}.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryPermanentCardHasAnActivatedAbility(bool withVanillaBear, bool fulfilled)
    {
        var zirda = Make("Vorna, the Dawnwaker", "Legendary Creature — Elemental Fox", "{1}{R/W}{R/W}", "3/3", "Companion — Each permanent card in your starting deck has an activated ability.", """{"companion": {"among": {"types": ["artifact", "creature", "enchantment", "land", "planeswalker", "battle"]}, "each": {"hasActivatedAbility": true}}, "abilities": [{"abilityCost": {"amount": 2, "leavesOneMana": true, "notManaAbilities": true}, "text": "Abilities you activate that aren't mana abilities cost {2} less to activate. This effect can't reduce the mana in that cost to less than one mana."}]}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(new[] { Make("Brass Gear", "Artifact", "{1}", null, "{4}: Draw a card.", """{"abilities": [{"cost": "{4}", "effects": [{"draw": 1}], "text": "{4}: Draw a card."}]}""") }).ToList();
        if (withVanillaBear) deck.Add(Bear("Vanilla Bear", "2/2", "{1}"));
        Assert.Equal(fulfilled, zirda.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"Abilities you activate that aren't mana abilities cost {2} less to activate": a {4} draw ability is paid with two Mountains.</summary>
    [Fact]
    public async Task AnAbilityCostsTwoLessWithZirda()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        duel.Add(Duel.P0, Make("Vorna, the Dawnwaker", "Legendary Creature — Elemental Fox", "{1}{R/W}{R/W}", "3/3", "Abilities you activate that aren't mana abilities cost {2} less to activate. This effect can't reduce the mana in that cost to less than one mana.", """{"abilities": [{"abilityCost": {"amount": 2, "leavesOneMana": true, "notManaAbilities": true}, "text": "Abilities you activate that aren't mana abilities cost {2} less to activate. This effect can't reduce the mana in that cost to less than one mana."}]}""", null, "Companion"));
        var gear = duel.Add(Duel.P0, Make("Brass Gear", "Artifact", "{1}", null, "{4}: Draw a card.", """{"abilities": [{"cost": "{4}", "effects": [{"draw": 1}], "text": "{4}: Draw a card."}]}"""));
        duel.Attacker.Act = Steps(Activate(gear));
        await duel.RunUntilTurn();
        Assert.Equal(1, Me(duel).Hand.Count);
    }

    /// <summary>"Companion: each creature card in your starting deck is a Cat, Elemental, Nightmare, Dinosaur, or Beast card": the deck with only those creatures fulfils it, one with another creature does not.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryCreatureIsOneOfTheListedTypes(bool withHuman, bool fulfilled)
    {
        var ysara = Make("Ysara, the Orphanguard", "Legendary Creature — Cat Beast", "{1}{G/W}{G/W}", "3/2", "Companion — Each creature card in your starting deck is a Cat, Elemental, Nightmare, Dinosaur, or Beast card.", """{"companion": {"among": {"types": ["creature"]}, "each": {"subtypes": ["Cat", "Elemental", "Nightmare", "Dinosaur", "Beast"]}}}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Make("Beast Bear", "Creature — Beast", "{2}", "2/2", "", null), 5)).ToList();
        if (withHuman) deck.Add(Make("Hollow Scribe", "Creature — Human Scribe", "{1}", "1/1", "", null));
        Assert.Equal(fulfilled, ysara.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"Companion: each permanent card in your starting deck has mana value 2 or less": lands and small permanents fulfil it, a three-drop permanent does not.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryPermanentCardHasManaValueTwoOrLess(bool withThreeDrop, bool fulfilled)
    {
        var yvra = Make("Yvra of the Dream-Glade", "Legendary Creature — Cat Nightmare", "{1}{W/B}{W/B}", "3/2", "Companion — Each permanent card in your starting deck has mana value 2 or less.", """{"companion": {"among": {"types": ["artifact", "creature", "enchantment", "land", "planeswalker", "battle"]}, "each": {"maxManaValue": 2}}}""", null, "Lifelink", "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear(), 5)).ToList();
        deck.Add(Make("Quiet Trick", "Instant", "{3}{U}{U}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        if (withThreeDrop) deck.Add(Bear("Iron Hound", "3/3", "{3}"));
        Assert.Equal(fulfilled, yvra.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"Once during each of your turns, you may cast a permanent spell with mana value 2 or less from your graveyard": a two-drop creature in the graveyard is cast from there.</summary>
    [Fact]
    public async Task OnceEachTurnAPermanentSpellOfTwoOrLessIsCastFromTheGraveyard()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 2);
        duel.Add(Duel.P0, Make("Yvra of the Dream-Glade", "Legendary Creature — Cat Nightmare", "{1}{W/B}{W/B}", "3/2", "Lifelink\nOnce during each of your turns, you may cast a permanent spell with mana value 2 or less from your graveyard.", """{"graveyardCastOncePerTurn": {"filter": {"types": ["artifact", "creature", "enchantment", "planeswalker", "battle"], "maxManaValue": 2}}}""", null, "Lifelink"));
        var bear = duel.InZone(Duel.P0, Bear("Hollow Bear", "2/2", "{1}{G}"), Zone.Graveyard);
        duel.Attacker.Act = Steps(Cast(bear));
        await duel.RunUntilTurn();
        Assert.Equal(Zone.Battlefield, duel.Card(bear).Zone);
    }

    /// <summary>"Companion: each nonland card in your starting deck has a different name": distinct names fulfil it, two copies of one name do not.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryNonlandCardHasADifferentName(bool withCopy, bool fulfilled)
    {
        var ilmara = Make("Ilmara, the Spellweaver", "Legendary Creature — Elemental Otter", "{1}{U/R}{U/R}", "3/2", "Companion — Each nonland card in your starting deck has a different name.", """{"companion": {"among": {"not": ["land"]}, "differentNames": true}}""", null, "Companion", "Flash");
        var deck = Enumerable.Range(0, 5).Select(i => Bear($"Torchlit Strider {i}", "2/2", "{1}")).Cast<CardDefinition>().ToList();
        deck.AddRange(Enumerable.Repeat(GenericCards.Forest, 20));
        if (withCopy) deck.Add(Bear("Torchlit Strider 0", "2/2", "{1}"));
        Assert.Equal(fulfilled, ilmara.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"When Ilmara enters, if you cast it, copy target instant or sorcery spell you control": cast in response to a spell, it copies that spell, so the spell gains two life.</summary>
    [Fact]
    public async Task CastInResponseItCopiesAnInstantOrSorcerySpellYouControl()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Mountain, 3);
        var trick = duel.InHand(Duel.P0, Spell("Quiet Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"));
        var ilmara = duel.InHand(Duel.P0, Make("Ilmara, the Spellweaver", "Legendary Creature — Elemental Otter", "{1}{U/R}{U/R}", "3/2", "Flash\nWhen Ilmara enters, if you cast it, copy target instant or sorcery spell you control. You may choose new targets for the copy.", """{"abilities": [{"trigger": "enters", "if": "wasCast", "targets": [{"kind": "spell", "controller": "you", "filter": {"types": ["instant", "sorcery"]}, "text": "target instant or sorcery spell you control"}], "effects": [{"copySpell": "target"}], "text": "When Ilmara enters, if you cast it, copy target instant or sorcery spell you control. You may choose new targets for the copy."}]}""", null, "Flash"));
        duel.Attacker.Act = Steps(Cast(trick), Cast(ilmara));
        await duel.RunUntilTurn();
        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"Companion: each nonland card in your starting deck shares a card type": the deck of instants and creatures does not share one, the deck of creatures only does.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryNonlandCardSharesACardType(bool withInstant, bool fulfilled)
    {
        var bront = Make("Bront, the Collector", "Legendary Creature — Ooze", "{2}{B/G}{B/G}", "4/5", "Companion — Each nonland card in your starting deck shares a card type.", """{"companion": {"among": {"not": ["land"]}, "shareCardType": true}}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear(), 5)).ToList();
        if (withInstant) deck.Add(Make("Quiet Trick", "Instant", "{U}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        Assert.Equal(fulfilled, bront.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"Spells you cast of the chosen type cost {1} less to cast": with instant chosen, a {1}{U} instant is paid with one Island.</summary>
    [Fact]
    public async Task SpellsOfTheChosenTypeCostOneLess()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 4);
        duel.Add(Duel.P0, GenericCards.Island);
        var bront = duel.InHand(Duel.P0, Make("Bront, the Collector", "Legendary Creature — Ooze", "{2}{B/G}{B/G}", "4/5", "As Bront enters, choose a card type.\nSpells you cast of the chosen type cost {1} less to cast.", """{"companion": {"among": {"not": ["land"]}, "shareCardType": true}, "chooseOnEnter": "cardType", "chooseCardTypeFrom": ["artifact", "battle", "creature", "enchantment", "instant", "kindred", "land", "planeswalker", "sorcery"], "abilities": [{"spellCost": {"spells": {"chosenCardType": true}, "amount": 1}, "text": "Spells you cast of the chosen type cost {1} less to cast."}]}""", null, "Companion"));
        var trick = duel.InHand(Duel.P0, Make("Quiet Trick", "Instant", "{1}{U}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        duel.Attacker.Option = (_, request) => request.Options.ToList().FindIndex(o => o.Contains("nstant", StringComparison.OrdinalIgnoreCase));
        duel.Attacker.Act = Steps(Cast(bront), WhenEmpty(duel, Cast(trick)));
        await duel.RunUntilTurn();
        Assert.Equal((21, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(trick).Zone));
    }

    /// <summary>"Companion — Your starting deck contains only cards with even mana values": a deck with an odd card does not fulfil it.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryCardHasAnEvenManaValue(bool withOdd, bool fulfilled)
    {
        var murdra = Make("Murdra, Deep Doom", "Legendary Creature — Demon Kraken", "{4}{U/B}{U/B}", "6/6", "Companion — Your starting deck contains only cards with even mana values.", """{"companion": {"each": {"evenManaValue": true}}}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear("Even Bear", "2/2", "{1}{G}"), 5)).ToList();
        if (withOdd) deck.Add(Bear("Odd Bear", "2/2", "{1}"));
        Assert.Equal(fulfilled, murdra.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"Companion: each card in your starting deck has an odd mana value": the doubling of an odd source is checked by the damage it deals.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryNonlandCardHasAnOddManaValue(bool withEven, bool fulfilled)
    {
        var dorath = Make("Dorath, the Preyhunter", "Legendary Creature — Hellion Horror", "{3}{B/R}{B/R}", "3/5", "Companion — Your starting deck contains only cards with odd mana values and land cards.", """{"companion": {"among": {"not": ["land"]}, "each": {"oddManaValue": true}}}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear(), 5)).ToList();
        if (withEven) deck.Add(Bear("Even Bear", "2/2", "{1}{G}"));
        Assert.Equal(fulfilled, dorath.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"If a source you control with an odd mana value would deal damage to a permanent or player, it deals double that damage": a two-power bear of mana value one deals four.</summary>
    [Fact]
    public async Task DamageFromAnOddManaValueSourceIsDoubled()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Make("Dorath, the Preyhunter", "Legendary Creature — Hellion Horror", "{3}{B/R}{B/R}", "3/5", "Companion — Your starting deck contains only cards with odd mana values and land cards.\nIf a source you control with an odd mana value would deal damage to a permanent or player, it deals double that damage to that permanent or player instead.", """{"companion": {"among": {"not": ["land"]}, "each": {"oddManaValue": true}}, "doublesDamageOf": {"oddManaValue": true}}""", null, "Companion", "Double"));
        duel.Attacker.Attack = (_, possible, _) => possible.Where(c => c == bear).Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        await duel.RunUntilTurn();
        Assert.Equal(16, Life(duel, Duel.P1));
    }


    /// <summary>"Companion — Each nonland card in your starting deck has a different name" is in Ilmara's test; here the mana value 3 of Lumen's companion: "Your starting deck contains only cards with mana value 3 or greater and land cards."</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void EveryNonlandCardHasAManaValueOfThreeOrMore(bool withTwoDrop, bool fulfilled)
    {
        var lumen = Make("Lumen, the Macrosage", "Legendary Creature — Dinosaur Hippo", "{3}{G/U}{G/U}", "5/4", "Companion — Your starting deck contains only cards with mana value 3 or greater and land cards.", """{"companion": {"among": {"not": ["land"]}, "each": {"minManaValue": 3}}}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear("Iron Hound", "3/3", "{3}"), 5)).ToList();
        if (withTwoDrop) deck.Add(Bear("Two Drop", "2/2", "{1}{G}"));
        Assert.Equal(fulfilled, lumen.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"When Lumen enters, draw a card for each other permanent you control with mana value 3 or greater": one three-drop counts, the one-drop does not.</summary>
    [Fact]
    public async Task DrawsACardForEachOtherPermanentWithManaValueThreeOrGreater()
    {
        var duel = new Duel();
        Put(duel, Duel.P0, GenericCards.Forest, 5);
        duel.Add(Duel.P0, Bear("Iron Hound", "3/3", "{3}"));
        duel.Add(Duel.P0, Bear());
        var lumen = duel.InHand(Duel.P0, Make("Lumen, the Macrosage", "Legendary Creature — Dinosaur Hippo", "{3}{G/U}{G/U}", "5/4", "When Lumen enters, draw a card for each other permanent you control with mana value 3 or greater.", """{"abilities": [{"trigger": "enters", "effects": [{"draw": {"count": {"controller": "you", "other": true, "minManaValue": 3}}}], "text": "When Lumen enters, draw a card for each other permanent you control with mana value 3 or greater."}]}"""));
        duel.Attacker.Act = Steps(Cast(lumen));
        await duel.RunUntilTurn();
        Assert.Equal(1, Me(duel).Hand.Count);
    }

    /// <summary>"No card in your starting deck has more than one of the same mana symbol in its mana cost": a deck with a double-pip card does not fulfil it.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void NoCardHasTheSameManaSymbolTwice(bool withDouble, bool fulfilled)
    {
        var tarvin = Make("Tarvin, the Wellspring", "Legendary Creature — Elemental Elk", "{4}{R/G}", "5/5", "Companion — No card in your starting deck has more than one of the same mana symbol in its mana cost.", """{"companion": "NoRepeatedManaSymbols", "extraMana": [{"types": "{W}{U}{B}{R}{G}", "oneOfEach": true, "cantPayGeneric": true}]}""", null, "Companion");
        var deck = Enumerable.Repeat(GenericCards.Forest, 20).Concat(Enumerable.Repeat(Bear("Hollow Bear", "2/2", "{1}{G}"), 5)).ToList();
        if (withDouble) deck.Add(Bear("Twin Bear", "2/2", "{G}{G}"));
        Assert.Equal(fulfilled, tarvin.Companion!.FulfilledBy(deck, 60));
    }

    /// <summary>"{T}: Add {W}{U}{B}{R}{G}. This mana can't be spent to pay generic mana costs": the five colors pay a five-color spell, and a generic cost is not paid.</summary>
    [Theory]
    [InlineData("{W}{U}{B}{R}{G}", 21)]
    [InlineData("{4}{G}", 20)]
    public async Task TheManaOfEachColorPaysOnlyColoredCosts(string cost, int life)
    {
        var duel = new Duel();
        var tarvin = duel.Add(Duel.P0, Make("Tarvin, the Wellspring", "Legendary Creature — Elemental Elk", "{4}{R/G}", "5/5", "{T}: Add {W}{U}{B}{R}{G}. This mana can't be spent to pay generic mana costs.", """{"companion": "NoRepeatedManaSymbols", "extraMana": [{"types": "{W}{U}{B}{R}{G}", "oneOfEach": true, "cantPayGeneric": true}]}""", null, "Companion"));
        var spell = duel.InHand(Duel.P0, Make("Prism Read", "Instant", cost, null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        duel.Attacker.Act = Steps(Use(tarvin), Cast(spell));
        await duel.RunUntilTurn();
        Assert.Equal(life, Life(duel, Duel.P0));
    }
}
