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
/// Script vocabulary of the dungeon block's cards: rolls as costs and on entering, cards of other players' libraries, spells exiled with a permanent,
/// treasure mana, blocks chosen by another player. Cards are invented, built from JSON scripts, and played in a small two-player game.
/// </summary>
public class DungeonsCardsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"dungeons-cards-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
            Game = new Game(new GameConfig { Seed = seed, StartingPlayer = P0, StartingHandSize = 0 }, new[]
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

    private static Player Me(Duel duel) => duel.Game.State.GetPlayer(Duel.P0);

    /// <summary>A free sorcery or instant with this spell object (for example <c>{"effects": [...]}</c>), its mana cost {0}.</summary>
    private static CardDefinition Spell(string name, string body, string type = "Sorcery") => Make(name, type, "{0}", null, "Spell.", """{"spell": """ + body + "}");

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    /// <summary>The first spell cast from exile, if one is legal.</summary>
    private static PlayerAction? CastFromExile(Duel duel, IReadOnlyList<PlayerAction> legal) => legal.OfType<CastSpell>().FirstOrDefault(a => duel.Card(a.Card).Zone == Zone.Exile);

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    // ------------------------------------------------------------------ cards and libraries

    /// <summary>"The first spell you cast each turn from exile has cascade": a spell cast from exile cascades, the second one that turn doesn't.</summary>
    [Fact]
    public async Task TheFirstSpellCastFromExileEachTurnHasCascade()
    {
        var duel = new Duel(Enumerable.Repeat(Make("Cascade Bait", "Creature — Bird", "{0}", "1/1", "", null), 20));
        var gull = Make("Big Gull", "Creature — Gull", "{2}", "2/2", "", null);
        duel.InHand(Duel.P0, gull);
        duel.InHand(Duel.P0, gull);
        var lodge = duel.InHand(Duel.P0, Make("Lodge Watcher", "Enchantment", "{0}", null, "When this enters, exile two cards from your hand. You may cast them without paying their mana costs. The first spell you cast each turn from exile has cascade.", """
            {"firstExileSpellEachTurnHasCascade": true, "castExiledWithThis": {"filter": {}, "free": true},
             "abilities": [{"trigger": "enters", "effects": [{"exileFromHand": 2, "linked": true}], "text": "When this enters, exile two cards from your hand."}]}
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(lodge), legal => CastFromExile(duel, legal), legal => CastFromExile(duel, legal));
        await duel.RunUntilTurn();
        // The first cast from exile cascades into the bait on top of the library; the second one finds nothing to cascade into.
        Assert.Equal((3, 19), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), Me(duel).Library.Count));
    }

    /// <summary>"If a [Warlock] you control would die, exile it instead": a Warlock you control goes to exile, another creature to the graveyard.</summary>
    [Fact]
    public async Task AWarlockYouControlIsExiledInsteadOfDying()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Warlock Keeper", "Creature — Human", "{1}", "1/1", "If a Warlock you control would die, exile it instead.", """{"exilesYourDying": {"subtype": "Warlock"}, "abilities": [{"trigger": "enters", "effects": [{"gainLife": 0}], "text": "Enters."}]}"""));
        var warlock = duel.Add(Duel.P0, Make("Hex Apprentice", "Creature — Warlock", "{1}", "1/1", "", null));
        var bear = duel.Add(Duel.P0, Bear());
        CardId? target = warlock;
        duel.Attacker.Targets = (view, request) => Pick(target)(view, request);
        var smite = Spell("Smite", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""");
        var first = duel.InHand(Duel.P0, smite);
        var second = duel.InHand(Duel.P0, smite);
        duel.Attacker.Act = Steps(Cast(first), legal => { target = bear; return Cast(second)(legal); });
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, Zone.Graveyard), (duel.Card(warlock).Zone, duel.Card(bear).Zone));
    }

    /// <summary>"Enters with a +1/+1 counter for each of the dice": between 2 and 12 counters, the total of the rolls that entered it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ItEntersWithCountersRolledOnEntering(ulong seed)
    {
        var duel = new Duel(seed: seed);
        var hydra = duel.InHand(Duel.P0, Make("Rolling Hydra", "Creature — Hydra", "{0}", "1/1", "Enters with counters equal to the total of two d6.", """{"entersRollingCounters": {"die": 6, "count": 2}}"""));
        var events = new List<GameEvent>();
        duel.Game.EventRaised += events.Add;
        duel.Attacker.Act = Steps(Cast(hydra));
        await duel.RunUntilTurn();
        var total = events.OfType<DiceRolled>().Where(r => r.Source == hydra).Sum(r => r.Results.Sum());
        Assert.InRange(total, 2, 12);
        Assert.Equal(total, duel.Card(hydra).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"Reveal a Dragon from your hand so it enters with a counter": a Dragon in hand gives the counter, none gives nothing.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ItEntersWithACounterOnlyWhenADragonIsRevealed(bool hasDragon, int counters)
    {
        var duel = new Duel();
        var disciple = duel.InHand(Duel.P0, Make("Dragon Keeper", "Creature — Human", "{0}", "1/1", "As this enters, you may reveal a Dragon card from your hand. If you do, it enters with a +1/+1 counter.", """{"chooseOnEnter": "revealForCounters", "enterReveal": {"subtype": "Dragon"}, "entersWithCounters": 1}"""));
        if (hasDragon) duel.InHand(Duel.P0, Make("Hidden Wyrm", "Creature — Dragon", "{0}", "2/2", "", null));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(disciple));
        await duel.RunUntilTurn();
        Assert.Equal(counters, duel.Card(disciple).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"This spell costs {U} less for each instant or sorcery spell you cast this turn": four blue become two.</summary>
    [Theory]
    [InlineData(2, Zone.Battlefield)]
    [InlineData(1, Zone.Hand)]
    public async Task ACostGetsOneBlueLessForEachInstantOrSorceryCastThisTurn(int spells, Zone expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        var quick = Enumerable.Range(0, spells).Select(_ => duel.InHand(Duel.P0, Spell("Quick Read", """{"effects": [{"gainLife": 1}]}"""))).ToList();
        var sage = duel.InHand(Duel.P0, Make("Tidal Sage", "Creature — Bird", "{U}{U}{U}{U}", "2/2", "This spell costs {U} less to cast for each instant or sorcery spell you cast this turn.", """{"costReduction": {"amount": 0, "color": "{U}", "colorTimesAmount": true, "amountFrom": {"spellsCast": {"types": ["instant", "sorcery"]}}}}"""));
        duel.Attacker.Act = Steps(quick.Select(Cast).Append(Cast(sage)).ToArray());
        await duel.RunUntilTurn();
        Assert.Equal(expected, duel.Card(sage).Zone);
    }

    // ------------------------------------------------------------------ cards of other players' libraries

    /// <summary>"During each player's turn, that player may play a land or cast a spell from among cards exiled with this": each player plays the card exiled from their library.</summary>
    [Fact]
    public async Task EachPlayerMayPlayTheCardsExiledWithAPermanent()
    {
        var duel = new Duel(Enumerable.Repeat(Make("Tide Bear", "Creature — Bear", "{U}", "1/1", "", null), 20));
        duel.Lands(Duel.P0, 1);
        var share = duel.InHand(Duel.P0, Make("Share Test", "Enchantment", "{0}", null, "When this enters, exile the top card of each player's library.", """
            {"castExiledWithThis": {"filter": {}, "play": true, "eachPlayer": true, "oncePerTurn": true, "anyColorMana": true},
             "abilities": [{"trigger": "enters", "effects": [{"exileTop": 1, "who": "everyone", "linked": true}], "text": "When this enters, exile the top card of each player's library."},
                           {"trigger": "playerPlaysExiledWithThis", "effects": [{"exileTop": 1, "who": "triggeredPlayer", "linked": true}], "text": "Whenever a player plays a card exiled with this, exile the top card of that player's library."}]}
            """));
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> playExiled = legal => legal.OfType<PlayLand>().FirstOrDefault(a => duel.Game.State.GetPlayer(Duel.P1).Exile.Contains(a.Card));
        duel.Attacker.Act = Steps(Cast(share), legal => CastFromExile(duel, legal));
        duel.Defender.Act = Steps(playExiled);
        await duel.RunUntilTurn(3);
        var defender = duel.Game.State.GetPlayer(Duel.P1);
        Assert.Equal((1, 1, 1), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), duel.Game.State.PermanentsControlledBy(Duel.P1).Count(), defender.Exile.Count));
    }

    /// <summary>"You may cast creature spells from the top of your library": the top card is cast, and the permanent's trigger follows it.</summary>
    [Fact]
    public async Task TheTopOfYourLibraryIsCastWithAPermanent()
    {
        var duel = new Duel(Enumerable.Repeat(Bear(), 20));
        duel.Add(Duel.P0, Make("Top Scout", "Enchantment", "{0}", null, "You may cast Bear spells from the top of your library. Whenever you do, you gain 3 life.", """
            {"castFromLibraryTop": {"subtype": "Bear"}, "abilities": [{"trigger": "youCastFromLibraryTopWithThis", "effects": [{"gainLife": 3}], "text": "Whenever you cast a spell this way, you gain 3 life."}]}
            """));
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Act = Steps(legal => legal.OfType<CastSpell>().FirstOrDefault(a => duel.Card(a.Card).Zone == Zone.Library));
        await duel.RunUntilTurn();
        Assert.Equal((23, 19, 1), (Life(duel, Duel.P0), Me(duel).Library.Count, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature)));
    }

    /// <summary>"Exile it instead of putting it into a graveyard as it resolves", and "return a card exiled with this to its owner's hand".</summary>
    [Fact]
    public async Task ASpellResolvingIsExiledWithThePermanentAndCanReturn()
    {
        var duel = new Duel();
        var rod = duel.Add(Duel.P0, Make("Quiet Rod", "Artifact", "{0}", null, "Exile instant and sorcery spells as they resolve.", """
            {"abilities": [{"trigger": "anyPlayerCastsSpell", "filter": {"types": ["instant", "sorcery"]}, "effects": [{"exileSpellWithThisAsItResolves": true}], "text": "Exile instant and sorcery spells as they resolve."},
                           {"cost": "{T}", "effects": [{"exiledWithThisToHand": {}}], "text": "Return a card exiled with this to its owner's hand."}]}
            """));
        var spell = duel.InHand(Duel.P0, Make("Quiet Spell", "Instant", "{0}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        duel.Attacker.Act = Steps(Cast(spell), legal => duel.Card(spell).Zone == Zone.Exile ? Activate(rod)(legal) : null);
        await duel.RunUntilTurn();
        Assert.Equal((21, Zone.Hand), (Life(duel, Duel.P0), duel.Card(spell).Zone));
    }

    /// <summary>"Any number of spells … with total mana value X or less without paying their mana costs": the ones that fit are cast free.</summary>
    [Fact]
    public async Task AnyNumberOfExiledSpellsWithTotalManaValueAtMostXIsCastFree()
    {
        // Three identical spells with mana value 2 are exiled with the artifact; with X = 3 only one of them fits.
        var duel = new Duel(Enumerable.Repeat(Bear("Plain Bear", "2/2", "{2}"), 20));
        var rod = duel.InHand(Duel.P0, Make("Vault Rod", "Artifact", "{0}", null, "When this enters, exile the top three cards of your library. Cast any number of spells exiled with this with total mana value X or less without paying their mana costs.", """
            {"abilities": [{"trigger": "enters", "effects": [{"exileTop": 3, "linked": true}], "text": "When this enters, exile the top three cards of your library."},
                           {"cost": "{X}, {T}", "effects": [{"castExiledFreeAnyNumber": true, "among": "exiledWithThis", "totalManaValueAtMost": "X"}], "text": "Cast any number of spells exiled with this with total mana value X or less without paying their mana costs."}]}
            """));
        duel.Lands(Duel.P0, 3);
        duel.Attacker.Number = (_, _) => 3;
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(rod), legal => Me(duel).Exile.Count == 3 ? Activate(rod)(legal) : null);
        await duel.RunUntilTurn();
        Assert.Equal((1, 2), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), Me(duel).Exile.Count));
    }

    // ------------------------------------------------------------------ rules that play cards from outside or other libraries

    /// <summary>"You may play a card you own from outside the game this turn": one card from the sideboard, not two.</summary>
    [Fact]
    public async Task OneCardFromOutsideTheGameIsPlayedThisTurn()
    {
        var outside = Bear("Outside Bear", "1/1", "{0}");
        var duel = new Duel(sideboard: new[] { outside, outside });
        var wish = duel.InHand(Duel.P0, Spell("Wish", """{"effects": [{"playOneFromOutsideThisTurn": true}]}"""));
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> fromOutside = legal => legal.OfType<CastSpell>().FirstOrDefault(a => duel.Card(a.Card).Name == "Outside Bear");
        duel.Attacker.Act = Steps(Cast(wish), fromOutside, fromOutside);
        await duel.RunUntilTurn();
        Assert.Equal(1, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature));
    }

    /// <summary>"That player can't cast spells, and you may play the top card of their library" until end of turn.</summary>
    [Fact]
    public async Task AnOpponentCannotCastAndTheTopOfTheirLibraryIsPlayed()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Lock Warden", "Enchantment", "{0}", null, "At the beginning of your upkeep, choose target opponent. That player can't cast spells, and you may play the top card of their library.", """
            {"abilities": [{"trigger": "upkeep", "targets": ["opponent"], "effects": [{"lockAndPlayLibraryTop": "target"}], "text": "At the beginning of your upkeep, choose target opponent. That player can't cast spells, and you may play the top card of their library."}]}
            """));
        var instant = duel.InHand(Duel.P1, Make("Quiet Spell", "Instant", "{0}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        // The opponent's instant is tried only after the top card is played, so that the lock, which starts on resolution, is what stops it.
        bool played = false;
        Func<IReadOnlyList<PlayerAction>, PlayerAction?> playTop = legal =>
        {
            if (legal.OfType<PlayLand>().FirstOrDefault(a => duel.Game.State.GetPlayer(Duel.P1).Library.Contains(a.Card)) is not { } land) return null;
            played = true;
            return land;
        };
        duel.Attacker.Act = Steps(playTop);
        duel.Defender.Act = Steps(legal => played ? Cast(instant)(legal) : null);
        await duel.RunUntilTurn();
        Assert.Equal((1, 19, Zone.Hand), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Definition == GenericCards.Forest), duel.Game.State.GetPlayer(Duel.P1).Library.Count, duel.Card(instant).Zone));
    }

    /// <summary>"Exchange your hand and your library": the hand goes to the library, the library to the hand.</summary>
    [Fact]
    public async Task TheHandAndTheLibraryChangePlaces()
    {
        var duel = new Duel();
        duel.InHand(Duel.P0, Bear());
        duel.InHand(Duel.P0, Bear());
        var swap = duel.InHand(Duel.P0, Spell("Swap", """{"effects": [{"exchangeHandAndLibrary": true}]}"""));
        duel.Attacker.Act = Steps(Cast(swap));
        await duel.RunUntilTurn();
        // The hand is cut back to seven at the cleanup step, so the hand is checked for its cards only: they came from the library.
        var library = Me(duel).Library;
        Assert.Equal((2, 2, true), (library.Count, library.Count(id => duel.Card(id).Name == "Plain Bear"), Me(duel).Hand.All(id => duel.Card(id).Name == "Forest")));
    }

    /// <summary>"Return half the creatures they control to their owner's hand, rounded up": three creatures, two return.</summary>
    [Fact]
    public async Task HalfTheCreaturesRoundedUpReturnToHand()
    {
        var duel = new Duel();
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, Bear());
        var split = duel.InHand(Duel.P0, Spell("Halve the Camp", """{"targets": ["player"], "effects": [{"bounceHalfCreaturesOf": "target"}]}"""));
        duel.Attacker.Targets = (_, _) => new[] { new Arcanum.Engine.Abilities.Target(null, Duel.P1) };
        duel.Attacker.Act = Steps(Cast(split));
        await duel.RunUntilTurn();
        Assert.Equal((1, 2), (duel.Game.State.PermanentsControlledBy(Duel.P1).Count(c => c.IsCreature), duel.Game.State.GetPlayer(Duel.P1).Hand.Count));
    }

    /// <summary>"You choose how the defending creatures block this turn": the attacking player is asked for the blocks, the defending player isn't.</summary>
    [Fact]
    public async Task TheAttackingPlayerChoosesTheBlocks()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P1, Bear());
        var frenzy = duel.InHand(Duel.P0, Make("Frenzy Wager", "Instant", "{0}", null, "Roll a d20. On a result of 1 or more, you choose how the defending creatures block this turn.", """
            {"castOnlyIf": "beforeBlockers", "spell": {"effects": [{"rollDie": 20, "table": [{"min": 1, "effects": [{"youChooseBlocksThisTurn": true}]}]}]}}
            """));
        bool asked = false, defenderAsked = false;
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Attacker.Block = (_, _) => { asked = true; return Array.Empty<BlockDeclaration>(); };
        duel.Defender.Block = (_, _) => { defenderAsked = true; return Array.Empty<BlockDeclaration>(); };
        duel.Attacker.Act = Steps(Cast(frenzy));
        await duel.RunUntilTurn();
        Assert.Equal((true, false), (asked, defenderAsked));
    }

    /// <summary>"For each opponent, …": the effects run once for each opponent, which is one in a two-player game.</summary>
    [Fact]
    public async Task EffectsRunForEachOpponent()
    {
        var duel = new Duel();
        var rally = duel.InHand(Duel.P0, Spell("Rally", """{"effects": [{"forEachOpponent": [{"loseLife": 3, "who": "opponents"}]}]}"""));
        duel.Attacker.Act = Steps(Cast(rally));
        await duel.RunUntilTurn();
        Assert.Equal((20, 17), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    // ------------------------------------------------------------------ treasure mana, costs and targets

    /// <summary>"Creatures you control enter with a +1/+1 counter for each mana from a Treasure spent to cast them": the creature gets one.</summary>
    [Fact]
    public async Task ACreatureCastWithTreasureManaEntersWithCounters()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Treasure Painter", "Creature — Human", "{1}", "1/1", "Creatures you control enter with an additional +1/+1 counter for each mana from a Treasure spent to cast them.", """
            {"countersPerTreasureManaSpent": true, "abilities": [{"trigger": "enters", "effects": [{"tokens": 1, "token": "Treasure"}], "text": "When this enters, create a Treasure token."}]}
            """));
        var rush = duel.InHand(Duel.P0, Spell("Coin Flurry", """{"effects": [{"tokens": 1, "token": "Treasure"}]}"""));
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear", "1/1", "{1}"));
        duel.Attacker.Act = Steps(Cast(rush), Cast(bear));
        await duel.RunUntilTurn();
        Assert.Equal(1, duel.Card(bear).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"This ability costs {X} less to activate, where X is the power of the creature it targets": a 3-power target makes the {10} equip {7}.</summary>
    [Theory]
    [InlineData(7, true)]
    [InlineData(6, false)]
    public async Task AnEquipAbilityCostsLessForThePowerOfTheTarget(int mountains, bool attached)
    {
        var duel = new Duel();
        var belt = duel.Add(Duel.P0, Make("Strength Belt", "Artifact — Equipment", null, null, "Equipped creature has base power and toughness 10/10. Equip {10}. This ability costs {X} less to activate, where X is the power of the creature it targets.", """
            {"abilities": [{"cost": "{10}", "sorcery": true, "equip": true, "costReductionPerTargetPower": true, "targets": ["creature:you"], "effects": [{"attach": "target"}], "text": "Equip {10}. This ability costs {X} less to activate, where X is the power of the creature it targets."}]}
            """));
        var bear = duel.Add(Duel.P0, Bear("Big Bear", "3/3"));
        duel.Lands(Duel.P0, mountains);
        duel.Attacker.Act = Steps(Activate(belt));
        await duel.RunUntilTurn();
        Assert.Equal(attached, duel.Card(belt).AttachedTo == bear);
    }

    /// <summary>"Equip—Pay 1 life for each card in your hand": three cards in hand cost three life.</summary>
    [Fact]
    public async Task EquipPaysLifeForEachCardInHand()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear());
        var equipment = duel.Add(Duel.P0, Make("Withered Palm", "Artifact — Equipment", null, null, "Equip—Pay 1 life for each card in your hand.", """
            {"abilities": [{"cost": "life:handsize", "sorcery": true, "equip": true, "targets": ["creature:you"], "effects": [{"attach": "target"}], "text": "Equip—Pay 1 life for each card in your hand."}]}
            """));
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P0, Bear());
        duel.Attacker.Act = Steps(Activate(equipment));
        await duel.RunUntilTurn();
        Assert.Equal(17, Life(duel, Duel.P0));
        Assert.Equal(bear, duel.Card(equipment).AttachedTo);
    }

    /// <summary>"{6}, Roll a d8: …": the cost rolls the die, and the effect reads the result.</summary>
    [Fact]
    public async Task ACostCanRollADie()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Dice Golem", "Artifact Creature — Golem", null, "3/3", "{6}, Roll a d8: You gain life equal to the result.", """
            {"abilities": [{"cost": "{6}, rolldie:8", "effects": [{"gainLife": "rolled"}], "text": "{6}, Roll a d8: You gain life equal to the result."}]}
            """));
        duel.Lands(Duel.P0, 6);
        var events = new List<GameEvent>();
        duel.Game.EventRaised += events.Add;
        duel.Attacker.Act = Steps(legal => legal.OfType<ActivateAbility>().FirstOrDefault());
        await duel.RunUntilTurn();
        var roll = events.OfType<DiceRolled>().Single();
        Assert.Equal((8, 20 + roll.Results.Single()), (roll.Sides, Life(duel, Duel.P0)));
    }

    /// <summary>"Tap up to one untapped creature you control. You gain life equal to the power of the creature tapped this way."</summary>
    [Fact]
    public async Task TheTotalPowerTappedThisWayIsAQuantity()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Big Bear", "3/3"));
        var tithe = duel.InHand(Duel.P0, Spell("Tithe", """{"effects": [{"tapAnyNumber": {"types": ["creature"]}, "max": 1}, {"gainLife": "tappedThisWayPower"}]}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(tithe));
        await duel.RunUntilTurn();
        Assert.Equal((23, true), (Life(duel, Duel.P0), duel.Card(bear).Tapped));
    }

    /// <summary>"Target three creatures": a spell with a fixed count of targets needs exactly that many legal targets.</summary>
    [Theory]
    [InlineData(2, Zone.Hand)]
    [InlineData(3, Zone.Graveyard)]
    public async Task ASpellNeedsThatManyLegalTargets(int creatures, Zone expected)
    {
        var duel = new Duel();
        for (int i = 0; i < creatures; i++) duel.Add(Duel.P1, Bear());
        var spell = duel.InHand(Duel.P0, Spell("Triple Strike", """{"targets": [{"kind": "creature", "controller": "any", "countOf": 3, "text": "three target creatures"}], "effects": [{"destroy": "eachTarget"}]}"""));
        duel.Attacker.Act = Steps(Cast(spell));
        await duel.RunUntilTurn();
        Assert.Equal(expected, duel.Card(spell).Zone);
    }

    /// <summary>"You can't cast this spell unless it's before blockers are declared": after blockers, the spell can't be cast.</summary>
    [Theory]
    [InlineData(false, Zone.Graveyard)]
    [InlineData(true, Zone.Hand)]
    public async Task ASpellCastOnlyBeforeBlockersIsNotCastAfterThem(bool attacks, Zone expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P1, Bear());
        var ward = duel.InHand(Duel.P0, Make("Quick Ward", "Instant", "{0}", null, "You gain 1 life.", """{"castOnlyIf": "beforeBlockers", "spell": {"effects": [{"gainLife": 1}]}}"""));
        bool blocked = false;
        duel.Attacker.Attack = (_, possible, _) => attacks ? possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray() : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => { blocked = true; return Array.Empty<BlockDeclaration>(); };
        duel.Attacker.Act = (_, legal) =>
        {
            // With an attack, the spell is offered only once blockers are declared, to see that it is no longer castable then.
            if (!attacks || blocked) foreach (var cast in legal.OfType<CastSpell>()) if (cast.Card == ward) return cast;
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();
        Assert.Equal(expected, duel.Card(ward).Zone);
    }

    /// <summary>An emblem's "at end of combat" ability triggers for the player who got the emblem.</summary>
    [Fact]
    public async Task AnEmblemTriggersAtEndOfCombat()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear());
        var oath = duel.InHand(Duel.P0, Spell("Oath", """{"effects": [{"emblem": "Oath emblem", "abilities": [{"trigger": "endOfCombat", "effects": [{"gainLife": 2}], "text": "At the end of combat, you gain 2 life."}], "text": "You get an emblem that gains you 2 life at the end of combat."}]}"""));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Attacker.Act = Steps(Cast(oath));
        await duel.RunUntilTurn();
        Assert.Equal((22, 18), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }
}
