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
/// Vocabulary for a minimum cost of spells, alternative costs paid with an opponent's life, counters removed as costs, countered spells put into a library,
/// uncounterable spells, lands destroyed by basic land type, horsemanship, discarded power and colors that aren't those of the mana cost. Cards are invented and
/// built from JSON scripts, and played in a small two-player game.
/// </summary>
public class DoubleVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"double-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"Each spell costs at least three mana to cast while this artifact is untapped": a spell costing {1} costs three, and costs {1} again when the artifact is tapped.</summary>
    [Theory]
    [InlineData(1, false, Zone.Hand)] // one land isn't enough for three mana
    [InlineData(3, false, Zone.Graveyard)] // three lands pay the three mana
    [InlineData(1, true, Zone.Graveyard)] // the artifact is tapped: the spell costs {1} again
    public async Task ASpellCostsAtLeastThreeWhileTheArtifactIsUntapped(int lands, bool tapped, Zone spellZone)
    {
        var duel = new Duel();
        var idol = duel.Add(Duel.P0, Make("Floor Idol", "Artifact", "{0}", null, "Each spell costs at least three mana to cast while this artifact is untapped.\n{T}: You gain 1 life.", """
            { "spellsCostAtLeastWhileUntapped": 3, "abilities": [{ "cost": "{T}", "effects": [{ "gainLife": 1 }], "text": "{T}: You gain 1 life." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Floor Charm", "Sorcery", "{1}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        duel.Lands(Duel.P0, lands);
        duel.Attacker.Act = Steps(tapped ? new[] { Activate(idol), Cast(spell) } : new[] { Cast(spell) });

        await duel.RunUntilTurn();

        Assert.Equal((spellZone, tapped), (duel.Card(spell).Zone, duel.Card(idol).Tapped));
    }

    /// <summary>"AtLeast" raises a cost with generic mana to the given amount; a cost that already has that much mana stays the same.</summary>
    [Fact]
    public void ACostIsRaisedToAtLeastTheGivenManaWithGenericMana()
    {
        var cheap = ManaCost.Parse("{R}").AtLeast(3);
        var enough = ManaCost.Parse("{4}{R}");
        Assert.Equal(2, cheap.Generic);
        Assert.Equal(new[] { ManaType.Red }, cheap.Pips);
        Assert.Same(enough, enough.AtLeast(3));
        // A {2/W} symbol paid with {W} is one mana: where that falls short, it's {2}, so the cost is {3} in total.
        var hybrid = ManaCost.Parse("{2/W}").AtLeast(3);
        Assert.Equal(3, hybrid.Generic);
        Assert.Empty(hybrid.MonoHybrid);
    }

    /// <summary>"You may have an opponent gain 3 life rather than pay this spell's mana cost": the spell is cast for no mana and the opponent gains the life.</summary>
    [Fact]
    public async Task AnOpponentGainsLifeInsteadOfPayingTheCost()
    {
        var duel = new Duel();
        var charm = duel.InHand(Duel.P0, Make("Life Charm", "Sorcery", "{2}{R}", null, "You may have an opponent gain 3 life rather than pay this spell's mana cost. You gain 1 life.", """
            { "alternativeCost": { "cost": "{0}", "extra": { "opponentGainsLife": 3 } }, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        duel.Attacker.Act = Steps(Cast(charm));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, 23, 21), (duel.Card(charm).Zone, Life(duel, Duel.P1), Life(duel, Duel.P0)));
    }

    /// <summary>"Players can't gain life": no opponent can gain the life, so the alternative cost isn't offered and the spell stays in hand.</summary>
    [Fact]
    public async Task TheLifeAlternativeIsNotOfferedWhenNoOpponentCanGainLife()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Silent Gate", "Enchantment", "{0}", null, "Players can't gain life.", """
            { "playersCantGainLife": true }
            """));
        var charm = duel.InHand(Duel.P0, Make("Life Charm", "Sorcery", "{2}{R}", null, "You may have an opponent gain 3 life rather than pay this spell's mana cost. You gain 1 life.", """
            { "alternativeCost": { "cost": "{0}", "extra": { "opponentGainsLife": 3 } }, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        duel.Attacker.Act = Steps(Cast(charm));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Hand, 20), (duel.Card(charm).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>"{1}{R}, Remove a +1/+1 counter or a charge counter from a permanent you control: You gain 1 life.": only those two kinds of counter pay the cost.</summary>
    [Theory]
    [InlineData(CounterKind.Charge, 21, 0)] // a charge counter is removed and the life is gained
    [InlineData(CounterKind.MinusOneMinusOne, 20, 1)] // a counter of another kind can't pay: nothing happens
    public async Task ACounterOfAListedKindPaysTheCost(CounterKind kind, int expectedLife, int expectedCounters)
    {
        var duel = new Duel();
        var idol = duel.Add(Duel.P0, Make("Kind Idol", "Artifact", "{0}", null, "{1}{R}, Remove a +1/+1 counter or a charge counter from a permanent you control: You gain 1 life.", """
            { "abilities": [{ "cost": "{1}{R}, removeCounterFrom:permanent", "removeCounterKinds": ["+1/+1", "charge"], "effects": [{ "gainLife": 1 }], "text": "{1}{R}, Remove a +1/+1 counter or a charge counter from a permanent you control: You gain 1 life." }] }
            """));
        duel.Card(idol).Counters[kind] = 1;
        duel.Lands(Duel.P0, 2);
        duel.Attacker.Act = Steps(Activate(idol));

        await duel.RunUntilTurn();

        Assert.Equal((expectedLife, expectedCounters), (Life(duel, Duel.P0), duel.Card(idol).Counters.GetValueOrDefault(kind)));
    }

    /// <summary>"Counter target spell. If that spell is countered this way, put that card on your choice of the top or bottom of its owner's library": the countered card goes where chosen, not to the graveyard.</summary>
    [Theory]
    [InlineData(0, true)] // Top: the first card of the library
    [InlineData(1, false)] // Bottom: the last card of the library
    public async Task ACounteredSpellGoesToTheChosenEndOfItsOwnersLibrary(int choice, bool top)
    {
        var duel = new Duel();
        var gain = duel.InHand(Duel.P1, Make("Plain Gain", "Instant", "{0}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        var counter = duel.InHand(Duel.P0, Make("Plain Counter", "Instant", "{0}", null, "Counter target spell. If that spell is countered this way, put that card on your choice of the top or bottom of its owner's library instead of into that player's graveyard.", """
            { "spell": { "targets": ["spell"], "effects": [{ "counter": "target", "topOrBottomIfCountered": true }], "text": "Counter target spell. If that spell is countered this way, put that card on your choice of the top or bottom of its owner's library instead of into that player's graveyard." } }
            """));
        duel.Attacker.Option = (_, _) => choice;
        duel.Defender.Act = (_, legal) => Cast(gain)(legal) ?? PassPriority.Instance;
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.Count == 1 ? (Cast(counter)(legal) ?? PassPriority.Instance) : PassPriority.Instance;

        await duel.RunUntilTurn();

        var library = duel.Game.State.GetPlayer(Duel.P1).Library;
        Assert.Equal((Zone.Library, top ? 0 : library.Count - 1), (duel.Card(gain).Zone, library.IndexOf(gain)));
    }

    /// <summary>"Target spell can't be countered": a counter spell cast after this one doesn't counter the spell, which resolves.</summary>
    [Fact]
    public async Task ACounterSpellCastAfterTheUncounterableSpellDoesNotCounterIt()
    {
        var duel = new Duel();
        var gain = duel.InHand(Duel.P1, Make("Plain Gain", "Instant", "{0}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        var seal = duel.InHand(Duel.P0, Make("Iron Seal", "Instant", "{0}", null, "Target spell can't be countered.", """
            { "spell": { "targets": ["spell"], "effects": [{ "makeUncounterable": "target" }], "text": "Target spell can't be countered." } }
            """));
        var counter = duel.InHand(Duel.P0, Make("Plain Counter", "Instant", "{0}", null, "Counter target spell.", """
            { "spell": { "targets": ["spell"], "effects": [{ "counter": "target" }], "text": "Counter target spell." } }
            """));
        duel.Defender.Act = (_, legal) => Cast(gain)(legal) ?? PassPriority.Instance;
        // The seal goes on the stack over the gain, and the counter follows only once the seal has resolved.
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count != 1) return PassPriority.Instance;
            return (duel.Card(seal).Zone == Zone.Graveyard ? Cast(counter)(legal) : Cast(seal)(legal)) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Graveyard, 21), (duel.Card(gain).Zone, duel.Card(counter).Zone, Life(duel, Duel.P1)));
    }

    /// <summary>"Choose a land of each basic land type, then destroy those lands": with one Plains and two Forests, the Plains and the chosen Forest are destroyed.</summary>
    [Fact]
    public async Task EachBasicLandTypeLosesTheChosenLand()
    {
        var duel = new Duel();
        var plains = duel.Add(Duel.P0, GenericCards.Plains);
        var kept = duel.Add(Duel.P0, GenericCards.Forest);
        var chosen = duel.Add(Duel.P0, GenericCards.Forest);
        var sweep = duel.InHand(Duel.P0, Make("Basic Sweep", "Sorcery", "{0}", null, "Choose a land of each basic land type, then destroy those lands.", """
            { "spell": { "effects": [{ "destroyLandOfEachBasicType": true }], "text": "Choose a land of each basic land type, then destroy those lands." } }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == chosen).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(sweep));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Battlefield, Zone.Graveyard), (duel.Card(plains).Zone, duel.Card(kept).Zone, duel.Card(chosen).Zone));
    }

    /// <summary>"This creature can't be blocked except by creatures with horsemanship": a creature without horsemanship can't block it, one with horsemanship can.</summary>
    [Theory]
    [InlineData(false, 18)] // the blocker has no horsemanship: the 2 damage gets through
    [InlineData(true, 20)] // the blocker has horsemanship: it blocks
    public async Task ACreatureWithHorsemanshipIsBlockedOnlyByCreaturesWithIt(bool blockerHasHorsemanship, int expectedLife)
    {
        var duel = new Duel();
        var rider = duel.Add(Duel.P0, Make("Rider Bear", "Creature — Bear", "{0}", "2/2", "Horsemanship", null, null, "Horsemanship"));
        var blocker = duel.Add(Duel.P1, Make("Hoof Guard", "Creature — Guard", "{0}", "2/2", blockerHasHorsemanship ? "Horsemanship" : "", null, null, blockerHasHorsemanship ? new[] { "Horsemanship" } : Array.Empty<string>()));
        AttackWith(duel, rider);
        // CanBlock lists, for each blocker, the attackers it may block
        duel.Defender.Block = (_, request) => request.CanBlock.TryGetValue(blocker, out var options) && options.Contains(rider)
            ? new[] { new BlockDeclaration(blocker, rider) }
            : Array.Empty<BlockDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(expectedLife, Life(duel, Duel.P1));
    }

    /// <summary>"Discard a card at random. If you discard a creature card this way, this spell deals damage equal to that card's power to any target": a discarded 3/3 deals 3.</summary>
    [Fact]
    public async Task DamageEqualsThePowerOfTheDiscardedCreatureCard()
    {
        var duel = new Duel();
        var bear = duel.InHand(Duel.P0, Bear("Dropped Bear", "3/3", "{0}"));
        var burn = duel.InHand(Duel.P0, Make("Drop Burn", "Sorcery", "{0}", null, "Discard a card at random. If you discard a creature card this way, this spell deals damage equal to that card's power to any target.", """
            { "spell": { "targets": ["any"], "effects": [{ "discard": 1, "random": true }, { "if": { "atLeast": { "discarded": { "types": ["creature"] } }, "value": 1 }, "then": [{ "damage": "discardedPower", "to": "target" }] }], "text": "Discard a card at random. If you discard a creature card this way, this spell deals damage equal to that card's power to any target." } }
            """));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(Cast(burn));

        await duel.RunUntilTurn();

        Assert.Equal((17, Zone.Graveyard), (Life(duel, Duel.P1), duel.Card(bear).Zone));
    }

    /// <summary>A color indicator: the record's colors are the card's colors, even when its mana cost has no colored symbol.</summary>
    [Fact]
    public void ACardWithColorsThatDifferFromItsManaCostIsThatColor()
    {
        var card = Make("Indicator Bear", "Creature — Bear", "{0}", "2/2", "", null, new[] { "R" });
        Assert.Equal(new[] { "R" }, card.ColorList);
    }
}
