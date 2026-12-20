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
/// Vocabulary for a land that taps for two or more mana to make colorless only, a spell cost that rises with each other spell cast
/// this turn, cycling for life, a card name chosen and exiled from the opponent's hand and library with draws for the copies from
/// hand, and a counter that exiles the namesakes of the countered spell from its caster's hand and draws for them. Cards are built
/// from JSON scripts and played in a small two-player game.
/// </summary>
public class DampingAndNamingVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"damping-naming-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>The ability of a permanent that taps it for mana, as a player action (a scripted one or a basic land's).</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Tap(CardId source) => legal =>
        (PlayerAction?)legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source)
        ?? legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source);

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

    /// <summary>A scriptable seat: passes, attacks with nothing and takes the first legal targets and choices, each overridable.</summary>
    private sealed class Seat : IPlayerController
    {
        public Func<GameView, IReadOnlyList<PlayerAction>, PlayerAction> Act { get; set; } = (_, _) => PassPriority.Instance;

        public Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Targets { get; set; } = FirstAllowed;

        public Func<GameView, CardChoiceRequest, IReadOnlyList<CardId>> Choose { get; set; } =
            (_, request) => request.Options.Take(request.Min).Select(c => c.Id).ToList();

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
            Task.FromResult<IReadOnlyList<AttackDeclaration>>(Array.Empty<AttackDeclaration>());

        public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request) =>
            Task.FromResult<IReadOnlyList<BlockDeclaration>>(Array.Empty<BlockDeclaration>());

        public Task<DamageAssignment> AssignCombatDamageAsync(GameView view, DamageAssignmentRequest request) => Task.FromResult(request.Suggested);

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Task.FromResult(true);

        public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) =>
            Task.FromResult<IReadOnlyList<CardId>>(view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList());

        public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) => Task.FromResult(Choose(view, request));

        public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) => Task.FromResult<IReadOnlyList<int>?>(request.Possible.Take(request.Min).ToList());

        public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) => Task.FromResult(request.Max);

        public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) => Task.FromResult(Option(view, request));
    }

    // ------------------------------------------------------------------ a land tapped for two

    private static CardDefinition Damper() => Make("Stillwater Lens", "Artifact", "{2}", null,
        "While this is on the battlefield, a land tapped for two or more mana produces only {C}.",
        """{ "landsTappedForTwoProduceColorless": true }""");

    private static CardDefinition TwinMine() => Make("Twin Mine", "Land", null, null, "{T}: Add {C}{C}.",
        """{ "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{C}{C}" }], "text": "{T}: Add {C}{C}." }] }""");

    [Fact]
    public async Task ALandTappedForTwoAddsOneColorlessWhileTheArtifactIsOut()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Damper());
        var twin = duel.Add(Duel.P0, TwinMine());
        var mountain = duel.Add(Duel.P0, GenericCards.Mountain);
        int colorless = -1, red = -1;
        duel.Attacker.Act = (_, legal) =>
        {
            if (Tap(twin)(legal) is { } tapTwin) return tapTwin;
            if (Tap(mountain)(legal) is { } tapMountain) return tapMountain;
            if (colorless < 0) (colorless, red) = (duel.Game.State.GetPlayer(Duel.P0).ManaPool[ManaType.Colorless], duel.Game.State.GetPlayer(Duel.P0).ManaPool[ManaType.Red]);
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal((1, 1), (colorless, red)); // the two-mana land makes one {C}; the basic land keeps its one {R}
    }

    [Fact]
    public async Task ALandTappedForTwoAddsTwoAgainWhenTheArtifactIsGone()
    {
        var duel = new Duel();
        var damper = duel.Add(Duel.P0, Damper());
        var twin = duel.Add(Duel.P0, TwinMine());
        bool removed = false;
        int colorless = -1;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!removed)
            {
                // The artifact leaves the battlefield before the land is tapped.
                removed = true;
                var player = duel.Game.State.GetPlayer(Duel.P0);
                duel.Game.State.Battlefield.Remove(damper);
                duel.Card(damper).Zone = Zone.Graveyard;
                player.Graveyard.Add(damper);
            }
            if (Tap(twin)(legal) is { } tap) return tap;
            if (colorless < 0) colorless = duel.Game.State.GetPlayer(Duel.P0).ManaPool[ManaType.Colorless];
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(removed);
        Assert.Equal(2, colorless);
    }

    // ------------------------------------------------------------------ spells cost more each time

    [Fact]
    public async Task EachSpellAfterTheFirstThisTurnCostsOneMoreThanTheLastOne()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Toll Bell", "Artifact", "{1}", null,
            "Spells you cast cost {1} more for each other spell you cast this turn.",
            """{ "abilities": [{ "spellCostIncrease": { "spells": {}, "amount": 1, "perOtherSpellThisTurn": true } }] }"""));
        var lore = Make("Quiet Lore", "Sorcery", "{R}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");
        duel.Lands(Duel.P0, 6); // {R}, then {1}{R}, then {2}{R}
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P0, lore);
        var paid = new List<int>();
        duel.Game.EventRaised += e => { if (e is ManaSpentOnSpell m && m.Player == Duel.P0) paid.Add(m.After - m.Before); };
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.Any() ? PassPriority.Instance : (PlayerAction?)legal.OfType<CastSpell>().FirstOrDefault() ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(new[] { 1, 2, 3 }, paid);
        Assert.Equal(23, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    // ------------------------------------------------------------------ cycling for life

    [Fact]
    public async Task CyclingPayTwoLifeNeedsNoManaAndDrawsACard()
    {
        var duel = new Duel();
        var sprite = duel.InHand(Duel.P0, Make("Tide Sprite", "Creature — Sprite", "{2}", "1/1", "Cycling\u2014Pay 2 life", null, "Cycling"));
        int? library = null;
        duel.Attacker.Act = (_, legal) =>
        {
            if (Activate(sprite)(legal) is not { } cycle) return PassPriority.Instance;
            library ??= duel.Game.State.GetPlayer(Duel.P0).Library.Count;
            return cycle;
        };
        await duel.RunUntilTurn();

        Assert.Empty(duel.Game.State.Battlefield); // no lands: the cycling cost is life alone
        Assert.Equal(Zone.Graveyard, duel.Card(sprite).Zone);
        Assert.Equal(18, duel.Game.State.GetPlayer(Duel.P0).Life);
        Assert.Equal(library - 1, duel.Game.State.GetPlayer(Duel.P0).Library.Count);
    }

    // ------------------------------------------------------------------ naming a card and exiling its copies

    private const string NameAndExileDrawing = """{ "spell": { "targets": ["opponent"], "effects": [{ "nameAndExile": "target", "upTo": 4, "drawForHand": true }] } }""";
    private const string NameAndExile = """{ "spell": { "targets": ["opponent"], "effects": [{ "nameAndExile": "target", "upTo": 4 }] } }""";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedCopiesAreExiledAndTheOpponentDrawsOnePerCopyFromHand(bool drawForHand)
    {
        var duel = new Duel();
        var verdict = duel.InHand(Duel.P0, Make("Quiet Verdict", "Sorcery", "{1}", null,
            "Name a card. Exile each card with that name from target opponent's hand and library.",
            drawForHand ? NameAndExileDrawing : NameAndExile));
        duel.Lands(Duel.P0, 1);
        var hound = Make("Marrow Hound", "Creature — Hound", "{1}", "2/2", "", null);
        duel.Game.SetupInLibrary(Duel.P0, hound); // the caster knows the name: a card of theirs in their library
        duel.InHand(Duel.P1, hound);
        duel.InHand(Duel.P1, hound);
        var inLibrary = duel.Game.SetupInLibrary(Duel.P1, hound);
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Marrow Hound");
        duel.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList(); // every copy the chosen name finds
        duel.Attacker.Act = (_, legal) => Cast(verdict)(legal) ?? PassPriority.Instance;
        // The opening hand is drawn at random, so the copies in the hand are those there when the verdict is cast.
        List<CardId> copiesInHand = new();
        bool counting = false;
        int draws = 0;
        duel.Game.EventRaised += e =>
        {
            if (e is SpellCast cast && cast.Player == Duel.P0 && duel.Card(cast.Card).Name == "Quiet Verdict")
            {
                counting = true;
                copiesInHand = duel.Game.State.GetPlayer(Duel.P1).Hand.Where(id => duel.Card(id).Name == "Marrow Hound").ToList();
            }
            if (counting && e is CardDrawn { Player: var player } && player == Duel.P1) draws++;
        };
        await duel.RunUntilTurn();

        Assert.True(copiesInHand.Count >= 2);
        Assert.All(copiesInHand, id => Assert.Equal(Zone.Exile, duel.Card(id).Zone));
        Assert.Equal(Zone.Exile, duel.Card(inLibrary).Zone);
        Assert.Equal(drawForHand ? copiesInHand.Count : 0, draws);
    }

    private const string CounterAndNamesakes = """
        { "spell": { "targets": [{ "kind": "spell", "filter": { "types": ["instant"] }, "text": "target instant spell" }],
                     "effects": [{ "counter": "target" }, { "namesakesOfTargetSpell": true, "drawForHand": true }] } }
        """;

    [Fact]
    public async Task ACounterOnAnInstantExilesTheCasterDuplicatesFromHandAndDrawsForThem()
    {
        var duel = new Duel();
        var rebuke = duel.InHand(Duel.P0, Make("Quiet Rebuke", "Instant", "{1}", null,
            "Counter target instant spell. Exile each card with that name from its controller's hand. That player draws a card for each card exiled this way.",
            CounterAndNamesakes));
        duel.Lands(Duel.P0, 1);
        var ember = Make("Pale Ember", "Instant", "{1}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }""");
        duel.Lands(Duel.P1, 1);
        var cast = duel.InHand(Duel.P1, ember);
        var copies = new[] { duel.InHand(Duel.P1, ember), duel.InHand(Duel.P1, ember) };
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == cast) };
        duel.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList(); // the countering player picks all
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == cast)
            ? Cast(rebuke)(legal) ?? PassPriority.Instance
            : PassPriority.Instance;
        duel.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Cast(cast)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        bool counting = false;
        int draws = 0;
        duel.Game.EventRaised += e =>
        {
            if (e is SpellCast c && c.Player == Duel.P0 && duel.Card(c.Card).Name == "Quiet Rebuke") counting = true;
            // The counter is cast in the other player's upkeep: their draw step, which follows, is not part of it.
            if (e is StepBegan) counting = false;
            if (counting && e is CardDrawn { Player: var player } && player == Duel.P1) draws++;
        };
        await duel.RunUntilTurn(3);

        Assert.All(copies, id => Assert.Equal(Zone.Exile, duel.Card(id).Zone));
        Assert.Equal(2, draws);
    }
}
