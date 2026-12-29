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
/// Vocabulary for Ingest and awaken filters, a cheaper cost after another spell, an own name in every zone, even mana values for spells and blockers, a permanent
/// that may pay to enter with counters, a discarded card's mana value as X, colorless mana for colorless costs, damage prevented for the next event or for an
/// opponent's creatures, a card its owner can't cast, a revealed hand, triggers on being targeted, on an aura's damage and on blocking, several creatures dealing
/// damage at once, a copy of a library card, colors among creatures, and colors of mana spent to cast a creature.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class TidesVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"tides-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>Puts a card into its owner's exile before the game starts (the setup helpers can't reach exile without a source).</summary>
    private static CardId PutInExile(Duel duel, PlayerId owner, CardDefinition card)
    {
        var id = duel.InHand(owner, card);
        var player = duel.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        duel.Card(id).Zone = Zone.Exile;
        player.Exile.Add(id);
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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>Adds the five basic lands, one of each, to the battlefield of a player.</summary>
    private static void Basics(Duel duel, PlayerId owner)
    {
        foreach (var land in new[] { GenericCards.Plains, GenericCards.Island, GenericCards.Swamp, GenericCards.Mountain, GenericCards.Forest }) duel.Add(owner, land);
    }

    /// <summary>"You gain 1 life.": a sorcery with the given name and cost.</summary>
    private static CardDefinition GainSorcery(string name = "Gain Sorcery", string cost = "{0}") => Make(name, "Sorcery", cost, null, "You gain 1 life.", """
        {"spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
        """);

    /// <summary>"Deal 3 damage to target creature.": an instant that deals damage to a creature.</summary>
    private static CardDefinition CreatureBolt() => Make("Creature Bolt", "Instant", "{R}", null, "Deal 3 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 3, "to": "target"}]}}
        """);

    /// <summary>"Cast for {3}{R}, or for {1}{R} if you've cast another spell this turn. If the alternative cost was paid, you gain 3 life.": a sorcery.</summary>
    private static CardDefinition AlternativeBlast() => Make("Cheap Blast", "Sorcery", "{3}{R}", null, "If this spell's alternative cost was paid, you gain 3 life.", """
        {"alternativeCost": {"cost": "{1}{R}", "if": "castAnotherSpellThisTurn"}, "spell": {"effects": [{"if": "alternativeCostPaid", "then": [{"gainLife": 3}]}], "text": "If this spell's alternative cost was paid, you gain 3 life."}}
        """);

    /// <summary>"{T}: Add {C}." The colorless mana is for colorless spells, and for abilities and costs with {C} as well.</summary>
    private static CardDefinition PlainRock() => Make("Plain Rock", "Artifact", "{0}", null, "{T}: Add {C}.", """
        {"tapForMana": "{C}", "manaOnlyFor": {"colorless": true}, "extraMana": [{"types": "{C}", "onlyFor": {"colorless": true}, "abilitiesToo": true, "forColorlessCosts": true}]}
        """);

    // ------------------------------------------------------------------ keywords

    /// <summary>Ingest: a creature that deals combat damage to a player makes that player exile the top card of their library.</summary>
    [Fact]
    public async Task IngestExilesTheTopCardOfTheDamagedPlayersLibrary()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Ingest Bear", "Creature — Bear", "{1}", "2/2", "Ingest", null, null, "Ingest"));
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, Duel.P1) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal((18, 1), (Life(duel, Duel.P1), duel.Game.State.GetPlayer(Duel.P1).Exile.Count));
    }

    /// <summary>Ingest needs combat damage: a creature with no power that gets through exiles nothing.</summary>
    [Fact]
    public async Task IngestWithoutCombatDamageExilesNothing()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Null Bear", "Creature — Bear", "{1}", "0/2", "Ingest", null, null, "Ingest"));
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, Duel.P1) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Empty(duel.Game.State.GetPlayer(Duel.P1).Exile);
    }

    // ------------------------------------------------------------------ conditions

    /// <summary>"Alternative cost {1}{R} if you've cast another spell this turn": the cheaper cost is not there for the first spell of the turn.</summary>
    [Theory]
    [InlineData(false, Zone.Hand)]
    [InlineData(true, Zone.Graveyard)]
    public async Task TheCheaperCostNeedsAnotherSpellThisTurn(bool another, Zone expected)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var blast = duel.InHand(Duel.P0, AlternativeBlast());
        var gain = duel.InHand(Duel.P0, GainSorcery());
        duel.Attacker.Act = another ? Steps(Cast(gain), Cast(blast)) : Steps(Cast(blast));

        await duel.RunUntilTurn();

        Assert.Equal(expected, duel.Card(blast).Zone);
    }

    /// <summary>"If this spell's alternative cost was paid, you gain 3 life": true only when the cheaper cost was paid (with four lands the normal cost is paid).</summary>
    [Theory]
    [InlineData(true, 24)]
    [InlineData(false, 20)]
    public async Task AlternativeCostPaidIsTrueOnlyWhenTheCheaperCostWasPaid(bool another, int life)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, another ? 2 : 4);
        var blast = duel.InHand(Duel.P0, AlternativeBlast());
        var gain = duel.InHand(Duel.P0, GainSorcery());
        duel.Attacker.Act = another ? Steps(Cast(gain), Cast(blast)) : Steps(Cast(blast));

        await duel.RunUntilTurn();

        Assert.Equal(life, Life(duel, Duel.P0));
    }

    /// <summary>"If you own a card named Plain Bear in exile, in your hand, in your graveyard, and on the battlefield, you gain 3 life.": one zone without one means no life.</summary>
    [Theory]
    [InlineData(true, 23)]
    [InlineData(false, 20)]
    public async Task OwnNamedInEachZoneNeedsACardInEveryZone(bool withExile, int life)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear());
        duel.InHand(Duel.P0, Bear());
        PutInGraveyard(duel, Duel.P0, Bear());
        if (withExile) PutInExile(duel, Duel.P0, Bear());
        var spell = duel.InHand(Duel.P0, Make("Name Sorcery", "Sorcery", "{0}", null, "If you own a card named Plain Bear in exile, in your hand, in your graveyard, and on the battlefield, you gain 3 life.", """
            {"spell": {"effects": [{"if": {"ownNamedInEachZone": "Plain Bear"}, "then": [{"gainLife": 3}]}], "text": "If you own a card named Plain Bear in exile, in your hand, in your graveyard, and on the battlefield, you gain 3 life."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(life, Life(duel, Duel.P0));
    }

    // ------------------------------------------------------------------ filters

    /// <summary>"Deal 3 damage to target creature with even mana value.": zero is even, so a creature with mana value 0 is the only legal target, not one with 1.</summary>
    [Fact]
    public async Task EvenManaValueCountsZeroAsEven()
    {
        var duel = new Duel();
        var zero = duel.Add(Duel.P1, Bear("Zero Bear", "2/2", "{0}"));
        var odd = duel.Add(Duel.P1, Bear("Odd Bear", "2/2", "{1}"));
        var spell = duel.InHand(Duel.P0, Make("Even Bolt", "Instant", "{0}", null, "Deal 3 damage to target creature with even mana value.", """
            {"spell": {"targets": [{"kind": "creature", "filter": {"evenManaValue": true}, "text": "target creature with even mana value"}], "effects": [{"damage": 3, "to": "target"}], "text": "Deal 3 damage to target creature with even mana value."}}
            """));
        var offered = new List<CardId>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Targets = (view, request) =>
        {
            offered.AddRange(request.LegalAt(0).Where(t => t.Card is not null).Select(t => t.Card!.Value));
            return Pick(zero)(view, request);
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { zero }, offered);
        Assert.Equal((Zone.Graveyard, Zone.Battlefield), (duel.Card(zero).Zone, duel.Card(odd).Zone));
    }

    /// <summary>"Deal 3 damage to target creature with awaken.": only a creature whose card has awaken is a legal target.</summary>
    [Fact]
    public async Task HasAwakenOnlyMatchesCardsWithAwaken()
    {
        var duel = new Duel();
        var plain = duel.Add(Duel.P1, Bear("Plain Bear", "2/2", "{0}"));
        var waking = duel.Add(Duel.P1, Make("Waking Bear", "Creature — Bear", "{0}", "2/2", "Awaken 2—{5}{R}", """{"awaken": "{5}{R}"}""", null, "Awaken"));
        var spell = duel.InHand(Duel.P0, Make("Awaken Bolt", "Instant", "{0}", null, "Deal 3 damage to target creature with awaken.", """
            {"spell": {"targets": [{"kind": "creature", "filter": {"hasAwaken": true}, "text": "target creature with awaken"}], "effects": [{"damage": 3, "to": "target"}], "text": "Deal 3 damage to target creature with awaken."}}
            """));
        var offered = new List<CardId>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Targets = (view, request) =>
        {
            offered.AddRange(request.LegalAt(0).Where(t => t.Card is not null).Select(t => t.Card!.Value));
            return Pick(waking)(view, request);
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { waking }, offered);
        Assert.Equal((Zone.Battlefield, Zone.Graveyard), (duel.Card(plain).Zone, duel.Card(waking).Zone));
    }

    // ------------------------------------------------------------------ roots

    /// <summary>"Your opponents can't cast spells with even mana values.": an opponent can't cast a 2-mana spell and can cast a 3-mana one; the controller can cast both.</summary>
    [Theory]
    [InlineData(true, "{1}{R}", false)]
    [InlineData(true, "{2}{R}", true)]
    [InlineData(false, "{1}{R}", true)]
    public async Task OpponentsCannotCastEvenManaValueSpells(bool opponent, string cost, bool castable)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Quiet Shrine", "Enchantment", "{0}", null, "Your opponents can't cast spells with even mana values.", """{"opponentsCantCastEvenManaValues": true}"""));
        var owner = opponent ? Duel.P1 : Duel.P0;
        duel.Lands(owner, 3);
        var spell = duel.InHand(owner, GainSorcery("Even Gain", cost));
        bool seen = false;
        (opponent ? duel.Defender : duel.Attacker).Act = (_, legal) =>
        {
            seen |= legal.OfType<CastSpell>().Any(a => a.Card == spell);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        Assert.Equal(castable, seen);
    }

    /// <summary>"Your opponents can't block with creatures with even mana values.": the creature with mana value 0 is not offered as a blocker, the one with 1 is.</summary>
    [Fact]
    public async Task OpponentsCannotBlockWithEvenManaValueCreatures()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Blockade Charm", "Enchantment", "{0}", null, "Your opponents can't block with creatures with even mana values.", """{"opponentsCantBlockWith": {"evenManaValue": true}}"""));
        var attacker = duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P1, Bear("Zero Bear", "2/2", "{0}"));
        var odd = duel.Add(Duel.P1, Bear("Odd Bear", "2/2", "{1}"));
        var offered = new List<CardId>();
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, Duel.P1) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, request) =>
        {
            offered.AddRange(request.CanBlock.Keys);
            return Array.Empty<BlockDeclaration>();
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { odd }, offered);
    }

    /// <summary>"As this enters, you may put two cards your opponents own from exile into their owners' graveyards. If you do, it enters with four +1/+1 counters on it.": with two such cards and a yes, both go and it has four counters; with no, or only one card, neither.</summary>
    [Theory]
    [InlineData(2, true, 4, 2)]
    [InlineData(2, false, 0, 0)]
    [InlineData(1, true, 0, 0)]
    public async Task APermanentMayPayToEnterWithCounters(int exiled, bool yes, int counters, int graveyard)
    {
        var duel = new Duel();
        for (int i = 0; i < exiled; i++) PutInExile(duel, Duel.P1, Bear($"Exiled Bear {i}"));
        var walker = duel.InHand(Duel.P0, Make("Stone Walker", "Creature — Golem", "{0}", "1/1", "As this enters, you may put two cards your opponents own from exile into their owners' graveyards. If you do, it enters with four +1/+1 counters on it.", """
            {"entersMayPay": {"question": "Put two cards your opponents own from exile into their owners' graveyards?", "cost": {"process": 2}, "counters": 4}}
            """));
        duel.Attacker.Act = Steps(Cast(walker));
        duel.Attacker.YesNo = (_, _) => yes;

        await duel.RunUntilTurn();

        Assert.Equal((counters, graveyard), (duel.Card(walker).CounterCount(CounterKind.PlusOnePlusOne), duel.Game.State.GetPlayer(Duel.P1).Graveyard.Count));
    }

    // ------------------------------------------------------------------ effects

    /// <summary>"Discard a card with mana value X: Counter target spell with mana value X.": X is one of the cards in hand, so the hand needs a card with the spell's mana value.</summary>
    [Theory]
    [InlineData("{1}{R}", true)]
    [InlineData("{2}{R}", false)]
    public async Task DiscardedCardsManaValueMustMatchTheSpell(string handCost, bool legal)
    {
        var duel = new Duel();
        var ward = duel.Add(Duel.P0, Make("Discard Ward", "Creature — Wizard", "{0}", "1/1", "Discard a card with mana value X: Counter target spell with mana value X.", """
            {"abilities": [{"cost": "discard", "xFromDiscardedManaValue": true, "targets": [{"kind": "spell", "filter": {"manaValueIsX": true}, "text": "target spell with mana value X"}], "effects": [{"counter": "target"}], "text": "Discard a card with mana value X: Counter target spell with mana value X."}]}
            """));
        duel.InHand(Duel.P0, GainSorcery("Held Sorcery", handCost));
        var spell = duel.InHand(Duel.P1, GainSorcery("Plain Gain", "{1}{R}"));
        duel.Lands(Duel.P1, 2);
        duel.Defender.Act = Steps(Cast(spell));
        bool seen = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) seen |= legal.OfType<ActivateAbility>().Any(a => a.Source == ward);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        Assert.Equal(legal, seen);
    }

    /// <summary>"As an additional cost, reveal a creature card from your hand. You gain life equal to the revealed card's power.": the power of the card revealed.</summary>
    [Fact]
    public async Task RevealedForCostPowerIsThePowerOfTheRevealedCard()
    {
        var duel = new Duel();
        duel.InHand(Duel.P0, Bear("Revealed Bear", "3/3", "{0}"));
        var spell = duel.InHand(Duel.P0, Make("Reveal Gain", "Sorcery", "{0}", null, "As an additional cost to cast this spell, reveal a creature card from your hand.\nYou gain life equal to the revealed card's power.", """
            {"additionalCost": {"revealFromHand": {"types": ["creature"]}}, "spell": {"effects": [{"gainLife": "revealedForCostPower"}], "text": "You gain life equal to the revealed card's power."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    /// <summary>"{T}: Add {C}." pays for an ability of a colored creature whose cost is {C}.</summary>
    [Fact]
    public async Task ColorlessManaPaysAnAbilityOfAColoredPermanentWithAColorlessCost()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, PlainRock());
        var gem = duel.Add(Duel.P0, Make("Green Gem", "Creature — Elemental", "{G}", "2/2", "{C}: You gain 1 life.", """
            {"abilities": [{"cost": "{C}", "effects": [{"gainLife": 1}], "text": "{C}: You gain 1 life."}]}
            """, new[] { "G" }));
        duel.Attacker.Act = Steps(legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == gem));

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }

    /// <summary>"Spend this mana only on colorless spells": a colorless spell is paid with the colorless mana.</summary>
    [Fact]
    public async Task ColorlessManaPaysAColorlessSpell()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, PlainRock());
        var spell = duel.InHand(Duel.P0, GainSorcery("Colorless Gain", "{1}"));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((21, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(spell).Zone));
    }

    /// <summary>The colorless mana doesn't pay for a colored creature spell, so the creature stays in hand.</summary>
    [Fact]
    public async Task ColorlessManaDoesNotPayAColoredCreatureSpell()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, PlainRock());
        var creature = duel.InHand(Duel.P0, Make("Green Bear", "Creature — Bear", "{1}", "2/2", "", null, new[] { "G" }));
        duel.Attacker.Act = Steps(Cast(creature));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Hand, duel.Card(creature).Zone);
    }

    /// <summary>"The next time target creature would deal damage, prevent that damage.": its next damage event is prevented and the one after is not.</summary>
    [Fact]
    public async Task TheNextDamageEventOfTheCreatureIsPreventedAndTheOneAfterIsNot()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear());
        var spell = duel.InHand(Duel.P0, Make("Next Shield", "Sorcery", "{0}", null, "The next time target creature would deal damage, prevent that damage.", """
            {"spell": {"targets": ["creature"], "effects": [{"preventDamage": true, "dealtBy": "target", "nextTime": true}], "text": "The next time target creature would deal damage, prevent that damage."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, Duel.P1) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(4);

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"Prevent all combat damage that would be dealt by creatures target opponent controls.": cast in the opponent's combat, it prevents their creature's combat damage.</summary>
    [Fact]
    public async Task CombatDamageFromTheTargetOpponentsCreaturesIsPrevented()
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P1, Bear());
        var shield = duel.InHand(Duel.P0, Make("Combat Shield", "Instant", "{0}", null, "Prevent all combat damage that would be dealt by creatures target opponent controls.", """
            {"spell": {"targets": ["opponent"], "effects": [{"preventDamage": true, "combatOnly": true, "sources": {"types": ["creature"]}, "sourcesControlledBy": "target"}], "text": "Prevent all combat damage that would be dealt by creatures target opponent controls."}}
            """));
        duel.Defender.Attack = (_, possible, _) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, Duel.P0) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.TurnNumber == 2 && legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == shield) is { } cast) return cast;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        Assert.Equal(20, Life(duel, Duel.P0));
    }

    /// <summary>"That creature's owner can't cast spells with the same name as that creature until your next turn." The owner can cast the card again after that turn.</summary>
    [Fact]
    public async Task TheOwnerCannotCastTheSameNameUntilYourNextTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P1, 1);
        duel.Add(Duel.P1, Bear());
        var spell = duel.InHand(Duel.P0, Make("Name Bounce", "Sorcery", "{0}", null, "That creature's owner can't cast spells with the same name as that creature until your next turn. Return that creature to its owner's hand.", """
            {"spell": {"targets": ["creature"], "effects": [{"ownerCantCastSameName": "target"}, {"bounce": "target"}], "text": "That creature's owner can't cast spells with the same name as that creature until your next turn. Return that creature to its owner's hand."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        var castable = new HashSet<int>();
        duel.Defender.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().Any(a => duel.Card(a.Card).Name == "Plain Bear")) castable.Add(duel.Game.State.TurnNumber);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(5);

        Assert.Equal(new[] { 4 }, castable.Order());
    }

    /// <summary>"Reveal your hand.": a reveal of the cards in the caster's hand, which here is the card left after the spell was cast.</summary>
    [Fact]
    public async Task RevealYourHandShowsTheCardsInHand()
    {
        var duel = new Duel();
        var held = duel.InHand(Duel.P0, GainSorcery("Held Sorcery"));
        var spell = duel.InHand(Duel.P0, Make("Show Sorcery", "Sorcery", "{0}", null, "Reveal your hand.", """{"spell": {"effects": [{"revealYourHand": true}], "text": "Reveal your hand."}}"""));
        var reveals = new List<CardsRevealed>();
        duel.Game.EventRaised += e => { if (e is CardsRevealed r) reveals.Add(r); };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var reveal = Assert.Single(reveals);
        Assert.Equal(Duel.P0, reveal.Player);
        Assert.Equal(new[] { held }, reveal.Cards);
    }

    /// <summary>"Whenever this creature becomes the target of a spell an opponent controls, counter that spell unless its controller discards a card.": with no card to
    /// discard the spell is countered and the creature survives; with one, the spell resolves and the creature dies.</summary>
    [Theory]
    [InlineData(false, Zone.Battlefield)]
    [InlineData(true, Zone.Graveyard)]
    public async Task TargetingThisCreatureCountersUnlessTheCasterDiscards(bool cardToDiscard, Zone expected)
    {
        var duel = new Duel();
        var guard = duel.Add(Duel.P0, Make("Guard Bear", "Creature — Bear", "{0}", "3/3", "Whenever this creature becomes the target of a spell an opponent controls, counter that spell unless its controller discards a card.", """
            {"abilities": [{"trigger": "becomesTargetOfOpponentSpell", "effects": [{"counterTriggeringUnlessCost": {"discard": 1}}], "text": "Whenever this creature becomes the target of a spell an opponent controls, counter that spell unless its controller discards a card."}]}
            """));
        duel.Lands(Duel.P1, 1);
        if (cardToDiscard) duel.InHand(Duel.P1, GainSorcery("Spare Sorcery"));
        var bolt = duel.InHand(Duel.P1, CreatureBolt());
        duel.Defender.Act = Steps(Cast(bolt));
        duel.Defender.Targets = Pick(guard);

        await duel.RunUntilTurn();

        Assert.Equal(expected, duel.Card(guard).Zone);
    }

    /// <summary>"Whenever enchanted creature deals damage, its controller loses that much life.": the enchanted creature's controller (not the Aura's) loses the damage
    /// it dealt. The opponent's creature hits player 0 for 2 and then its controller, player 1, loses 2.</summary>
    [Fact]
    public async Task TheEnchantedCreaturesControllerLosesTheDamageItDeals()
    {
        var duel = new Duel();
        var victim = duel.Add(Duel.P1, Bear("Victim Bear", "2/2", "{0}"));
        duel.Game.SetupPermanent(Duel.P0, Make("Shackle Aura", "Enchantment — Aura", "{0}", null, "Enchant creature\nWhenever enchanted creature deals damage, its controller loses that much life.", """
            {"aura": "creature", "abilities": [{"trigger": "enchantedDealsDamage", "effects": [{"loseLife": "triggerAmount", "who": "triggeredController"}], "text": "Whenever enchanted creature deals damage, its controller loses that much life."}]}
            """), victim);
        duel.Defender.Attack = (_, possible, _) => possible.Contains(victim) ? new[] { new AttackDeclaration(victim, Duel.P0) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal((18, 18), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"Each creature you control deals damage equal to its power to target creature an opponent controls.": the creatures deal their damage together, and the
    /// target dies to the total.</summary>
    [Fact]
    public async Task SeveralCreaturesDealDamageAtOnce()
    {
        var duel = new Duel();
        var small = duel.Add(Duel.P0, Bear("Small Bear", "2/2", "{0}"));
        var big = duel.Add(Duel.P0, Bear("Big Bear", "3/3", "{0}"));
        var victim = duel.Add(Duel.P1, Bear("Victim Bear", "5/5", "{0}"));
        var spell = duel.InHand(Duel.P0, Make("Joint Blow", "Sorcery", "{0}", null, "Each creature you control deals damage equal to its power to target creature an opponent controls.", """
            {"spell": {"targets": ["creature:opponent"], "effects": [{"bite": {"each": {"types": ["creature"], "controller": "you"}}, "to": "target"}], "text": "Each creature you control deals damage equal to its power to target creature an opponent controls."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Targets = Pick(victim);

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Battlefield, Zone.Battlefield), (duel.Card(victim).Zone, duel.Card(small).Zone, duel.Card(big).Zone));
    }

    /// <summary>"Reveal the top card of your library. If it's a creature card, target creature becomes a copy of it.": the target takes the revealed card's power.</summary>
    [Fact]
    public async Task ATargetBecomesACopyOfTheRevealedLibraryCard()
    {
        var duel = new Duel(Enumerable.Range(0, 10).Select(_ => Bear("Library Bear", "4/4", "{0}")));
        var bear = duel.Add(Duel.P0, Bear("Plain Bear", "2/2", "{0}"));
        var spell = duel.InHand(Duel.P0, Make("Mirror Sorcery", "Sorcery", "{0}", null, "Reveal the top card of your library. If it's a creature card, target creature you control becomes a copy of it.", """
            {"spell": {"targets": ["creature:you"], "effects": [{"revealTop": {"types": ["creature"]}, "effects": [{"becomeCopy": "target", "target": "found", "ofLibraryCard": true, "lasting": true}]}], "text": "Reveal the top card of your library. If it's a creature card, target creature you control becomes a copy of it."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(4, duel.Card(bear).Power);
    }

    /// <summary>"You gain life equal to the number of colors among Bears you control.": white and blue, two colors; the opponent's Bear isn't counted.</summary>
    [Fact]
    public async Task LifeEqualToTheColorsAmongYourBears()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("White Bear", "2/2", "{W}"));
        duel.Add(Duel.P0, Bear("Other White Bear", "2/2", "{1}{W}"));
        duel.Add(Duel.P0, Bear("Blue Bear", "2/2", "{U}"));
        duel.Add(Duel.P1, Bear("Red Bear", "2/2", "{R}"));
        var spell = duel.InHand(Duel.P0, Make("Color Count", "Sorcery", "{0}", null, "You gain life equal to the number of colors among Bears you control.", """
            {"spell": {"effects": [{"gainLife": {"colorsAmong": {"types": ["creature"], "controller": "you", "subtype": "Bear"}}}], "text": "You gain life equal to the number of colors among Bears you control."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"Whenever equipped creature becomes blocked by a creature, you gain 1 life." (batched): two blockers are one event, so one life.</summary>
    [Fact]
    public async Task EquippedBlockedByCreatureIsBatchedAcrossBlockers()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Armed Bear", "2/2", "{0}"));
        duel.Game.SetupPermanent(Duel.P0, Make("Blade Gear", "Artifact — Equipment", "{0}", null, "Whenever equipped creature becomes blocked by a creature, you gain 1 life.", """
            {"abilities": [{"trigger": "equippedBlockedByCreature", "filter": {"types": ["creature"]}, "batched": true, "effects": [{"gainLife": 1}], "text": "Whenever equipped creature becomes blocked by a creature, you gain 1 life."}]}
            """), bear);
        duel.Add(Duel.P1, Bear("Wall A", "1/3", "{0}"));
        duel.Add(Duel.P1, Bear("Wall B", "1/3", "{0}"));
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, Duel.P1) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, request) => request.Blockers.Select(b => new BlockDeclaration(b, request.Attackers[0])).ToList();

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }

    // ------------------------------------------------------------------ mana

    /// <summary>The suggested payment for {3}{W} with one land of each basic type spends four different colors: one color for each generic mana.</summary>
    [Fact]
    public void TheSuggestedPaymentSpendsAColorForEachGenericMana()
    {
        var duel = new Duel();
        Basics(duel, Duel.P0);

        var plan = ManaPayment.FindPlan(duel.Game.State, Duel.P0, ManaCost.Parse("{3}{W}"), manyColors: true);

        Assert.Equal(4, plan!.Taps.Select(t => t.Type).Distinct().Count());
    }

    /// <summary>"This creature enters with a +1/+1 counter on it for each color of mana spent to cast it.": the suggested payment spends four colors, so four counters.</summary>
    [Fact]
    public async Task ACreatureEntersWithACounterForEachColorSpentToCast()
    {
        var duel = new Duel();
        Basics(duel, Duel.P0);
        var prism = duel.InHand(Duel.P0, Make("Prism Bear", "Creature — Bear", "{3}{W}", "2/2", "This creature enters with a +1/+1 counter on it for each color of mana spent to cast it.", """
            {"entersWithCounters": {"quantity": "colorsSpentToCast"}}
            """));
        duel.Attacker.Act = Steps(Cast(prism));

        await duel.RunUntilTurn();

        Assert.Equal(4, duel.Card(prism).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ the rest of a replacement

    /// <summary>
    /// "If a nontoken creature an opponent controls would die, instead exile that card and create a 2/2 token.": the token comes at once, without the stack,
    /// and the replacement also applies to creatures that would die at the same time as its own source.
    /// </summary>
    [Fact]
    public async Task AReplacementAppliesToCreaturesDyingWithItsSourceAndItsTokensDontUseTheStack()
    {
        const string Text = "If a nontoken creature an opponent controls would die, instead exile that card and create a 2/2 black Zombie creature token.";
        var duel = new Duel();
        var collector = duel.Add(Duel.P0, Make("Grave Collector", "Creature — Vampire", "{0}", "3/4", Text, """
            {"replaces": ["OpponentsNontokenCreaturesExiledInsteadOfDying"], "abilities": [{"trigger": "creatureExiledInstead", "partOfReplacement": true,
              "effects": [{"tokens": 1, "token": {"name": "Zombie", "types": "Creature — Zombie", "colors": ["B"], "power": 2, "toughness": 2}}], "text": "TEXT"}]}
            """.Replace("TEXT", Text)));
        var bears = new[] { duel.Add(Duel.P1, Bear("Bear One", "2/2", "{0}")), duel.Add(Duel.P1, Bear("Bear Two", "2/2", "{0}")) };
        var wipe = duel.InHand(Duel.P0, Make("Wipe Away", "Sorcery", "{0}", null, "Destroy all creatures.", """
            {"spell": {"effects": [{"destroy": {"each": {"types": ["creature"], "controller": "any"}}}], "text": "Destroy all creatures."}}
            """));
        duel.Attacker.Act = Steps(Cast(wipe));
        var triggered = new List<AbilityTriggered>();
        duel.Game.EventRaised += e => { if (e is AbilityTriggered t && t.Source == collector) triggered.Add(t); };

        await duel.RunUntilTurn();

        Assert.All(bears, b => Assert.Equal(Zone.Exile, duel.Card(b).Zone));
        Assert.Equal(Zone.Graveyard, duel.Card(collector).Zone);
        Assert.Equal(2, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Zombie"));
        Assert.Empty(triggered);
    }
}
