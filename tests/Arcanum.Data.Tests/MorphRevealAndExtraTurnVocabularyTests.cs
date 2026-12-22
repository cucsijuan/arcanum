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
/// Vocabulary for a morph whose cost is revealing a white card from hand, an outlast ability that makes a token, a creature that untaps
/// during the other player's untap step, a card that skips extra turns and is exiled instead of going to the graveyard, an equipment
/// that costs less to equip a colorless creature, a cost that removes X counters among creatures, a delve spell whose exiled cards put
/// counters on a creature with one batched trigger, a replacement that exiles an opponent's creature cards, a creature that is exiled
/// when it attacks and returns attacking the next turn, and a creature returned from the graveyard at random that is exiled if it leaves.
/// Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class MorphRevealAndExtraTurnVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"morph-reveal-extra-turn-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

        /// <summary>Puts a card straight into its owner's graveyard before the game starts.</summary>
        public CardId InGraveyard(PlayerId owner, CardDefinition card)
        {
            var id = InHand(owner, card);
            var player = Game.State.GetPlayer(owner);
            player.Hand.Remove(id);
            player.Graveyard.Add(id);
            Card(id).Zone = Zone.Graveyard;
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

        /// <summary>Last block request received, for assertions about block legality.</summary>
        public BlockRequest? LastBlockRequest { get; private set; }

        public Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Targets { get; set; } = FirstAllowed;

        public Func<GameView, CardChoiceRequest, IReadOnlyList<CardId>> Choose { get; set; } =
            (_, request) => request.Options.Take(request.Min).Select(c => c.Id).ToList();

        public Func<GameView, NumberRequest, int> Number { get; set; } = (_, request) => request.Max;

        public Func<GameView, OptionRequest, int> Option { get; set; } = (_, _) => 0;

        /// <summary>The answer to each yes or no question (optional costs, optional untaps, optional bottoming): yes by default.</summary>
        public Func<GameView, YesNoRequest, bool> YesNo { get; set; } = (_, _) => true;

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

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Task.FromResult(YesNo(view, request));

        public Task<IReadOnlyList<CardId>> ChooseDiscardAsync(GameView view, int count) =>
            Task.FromResult<IReadOnlyList<CardId>>(view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList());

        public Task<IReadOnlyList<CardId>> ChooseCardsAsync(GameView view, CardChoiceRequest request) => Task.FromResult(Choose(view, request));

        public Task<IReadOnlyList<int>?> ChooseModesAsync(GameView view, ModeRequest request) => Task.FromResult<IReadOnlyList<int>?>(request.Possible.Take(request.Min).ToList());

        public Task<int> ChooseNumberAsync(GameView view, NumberRequest request) => Task.FromResult(Number(view, request));

        public Task<int> ChooseOptionAsync(GameView view, OptionRequest request) => Task.FromResult(Option(view, request));
    }

    // ------------------------------------------------------------------ morph: reveal a white card in your hand to turn it face up

    [Fact]
    public async Task AFaceDownMorphWithNoWhiteCardInHandCannotBeTurnedFaceUp()
    {
        var duel = new Duel();
        var herald = duel.InHand(Duel.P0, Make("Veiled Herald", "Creature — Spirit", "{4}{W}", "3/3",
            "Morph—Reveal a white card in your hand.", null, "Morph"));
        duel.Lands(Duel.P0, 3); // {3} casts it face down
        bool offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            offered |= legal.OfType<TurnFaceUp>().Any(t => t.Card == herald);
            return Cast(herald)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(duel.Card(herald).TurnedFaceDown); // cast face down for {3}
        Assert.False(offered); // no white card in hand to reveal
    }

    [Fact]
    public async Task ARevealedWhiteCardTurnsAFaceDownMorphFaceUpForNoMana()
    {
        var duel = new Duel();
        var herald = duel.InHand(Duel.P0, Make("Veiled Herald", "Creature — Spirit", "{4}{W}", "3/3",
            "Morph—Reveal a white card in your hand.", null, "Morph"));
        var white = duel.InHand(Duel.P0, Make("Plain Guard", "Creature — Soldier", "{W}", "1/1", "", null));
        var lands = Enumerable.Range(0, 3).Select(_ => duel.Add(Duel.P0, GenericCards.Mountain)).ToList(); // {3} casts it face down
        var reveals = new List<CardsRevealed>();
        duel.Game.EventRaised += e => { if (e is CardsRevealed r) reveals.Add(r); };
        bool turned = false, paidNothing = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!turned && legal.OfType<TurnFaceUp>().FirstOrDefault(t => t.Card == herald && !t.ForManaCost) is { } up)
            {
                turned = true;
                paidNothing = lands.All(l => duel.Card(l).Tapped); // offered with every land already tapped by the face-down cast
                return up;
            }
            return Cast(herald)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(turned);
        Assert.True(paidNothing); // the morph cost is the revealed card: no mana needed
        Assert.False(duel.Card(herald).TurnedFaceDown);
        Assert.Equal("Veiled Herald", duel.Card(herald).Name);
        Assert.Equal(3, duel.Card(herald).Power);
        Assert.Equal(Zone.Hand, duel.Card(white).Zone); // the white card stays in hand
        var reveal = Assert.Single(reveals);
        Assert.Equal(Duel.P0, reveal.Player);
        Assert.Equal(new[] { white }, reveal.Cards);
    }

    // ------------------------------------------------------------------ outlast: a 1/1 white Warrior token when you activate it

    [Fact]
    public async Task ActivatingOutlastMakesAWarriorTokenAndPutsTheCounterOnTheCreature()
    {
        var duel = new Duel();
        var scout = duel.Add(Duel.P0, Make("Dusk Scout", "Creature — Scout", "{1}{W}", "1/1", "Outlast {W}",
            """{"abilities":[{"trigger":"youActivateThisOutlast","effects":[{"tokens":1,"token":{"name":"Warrior","types":"Creature — Warrior","power":1,"toughness":1,"colors":["W"]}}],"text":"Whenever you activate this creature's outlast ability, create a 1/1 white Warrior creature token."}]}""", "Outlast"));
        duel.Add(Duel.P0, GenericCards.Plains); // {W}
        bool activated = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated && Activate(scout)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(activated);
        Assert.True(duel.Card(scout).Tapped); // outlast taps the creature
        Assert.Equal(2, duel.Card(scout).Power); // the +1/+1 counter
        Assert.Equal(2, duel.Card(scout).Toughness);
        var tokens = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.Name == "Warrior").ToList();
        Assert.Single(tokens);
        Assert.Equal(1, tokens[0].Power);
        Assert.Equal(1, tokens[0].Toughness);
    }

    [Fact]
    public async Task AnotherCreatureWithOutlastDoesNotTriggerOnTheOtherSourcesActivation()
    {
        var duel = new Duel();
        var scout = duel.Add(Duel.P0, Make("Dusk Scout", "Creature — Scout", "{1}{W}", "1/1", "Outlast {W}",
            """{"abilities":[{"trigger":"youActivateThisOutlast","effects":[{"tokens":1,"token":{"name":"Warrior","types":"Creature — Warrior","power":1,"toughness":1,"colors":["W"]}}],"text":"Whenever you activate this creature's outlast ability, create a 1/1 white Warrior creature token."}]}""", "Outlast"));
        var climber = duel.Add(Duel.P0, Make("Ash Climber", "Creature — Climber", "{1}{W}", "1/1", "Outlast {W}",
            """{"abilities":[{"trigger":"youActivateThisOutlast","effects":[{"tokens":1,"token":{"name":"Warrior","types":"Creature — Warrior","power":1,"toughness":1,"colors":["W"]}}],"text":"Whenever you activate this creature's outlast ability, create a 1/1 white Warrior creature token."}]}""", "Outlast"));
        duel.Add(Duel.P0, GenericCards.Plains); // {W}
        bool activated = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated && Activate(climber)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(2, duel.Card(climber).Power); // the activated creature got the counter
        Assert.Equal(1, duel.Card(scout).Power); // the other creature did not
        var tokens = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.Name == "Warrior").ToList();
        Assert.Single(tokens); // only the activated creature's trigger made a token
    }

    // ------------------------------------------------------------------ untap during each other player's untap step

    [Fact]
    public async Task ATappedCreatureWithACounterUntapsInTheOtherPlayersUntapStep()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Dusk Warden", "Creature — Warden", "{2}{W}", "2/2",
            "Untap each creature you control with a +1/+1 counter on it during each other player's untap step.",
            """{"untapDuringOthersUntapStepsEach":{"types":["creature"],"hasCounterKind":"+1/+1"}}"""));
        var countered = duel.Add(Duel.P0, Make("Tall Mare", "Creature — Horse", "{2}{W}", "2/2", "", null));
        var bare = duel.Add(Duel.P0, Make("Plain Mare", "Creature — Horse", "{2}{W}", "2/2", "", null));
        duel.Card(countered).Counters[CounterKind.PlusOnePlusOne] = 1;
        bool tapped = false;
        bool? countedUntapped = null, bareUntapped = null;
        duel.Attacker.Act = (_, _) =>
        {
            if (!tapped) // after player 0's own untap step of turn 1
            {
                tapped = true;
                duel.Card(countered).Tapped = true;
                duel.Card(bare).Tapped = true;
            }
            return PassPriority.Instance;
        };
        duel.Defender.Act = (view, _) =>
        {
            // the first moment in player 1's turn after its untap step
            if (countedUntapped is null && duel.Game.State.ActivePlayer == Duel.P1 && view.Step == Step.PrecombatMain)
            {
                countedUntapped = !duel.Card(countered).Tapped;
                bareUntapped = !duel.Card(bare).Tapped;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn(3);

        Assert.True(countedUntapped); // untapped during player 1's untap step
        Assert.False(bareUntapped); // no counter: still tapped
    }

    // ------------------------------------------------------------------ extra turns skipped, and exiled instead of the graveyard

    [Fact]
    public async Task WhileItIsOnTheBattlefieldAnExtraTurnIsSkipped()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Clockwork Loop", "Artifact", "{2}", null,
            "If a player would begin an extra turn, that player skips that turn instead.\nIf Clockwork Loop would be put into a graveyard from the battlefield, instead exile it and take an extra turn after this one.",
            """{"playersSkipExtraTurns":true,"exiledForExtraTurnInsteadOfGraveyard":true}"""));
        var extra = duel.InHand(Duel.P0, Make("Borrowed Hour", "Sorcery", "{1}{U}", null, "Take an extra turn after this one.",
            """{"spell":{"effects":[{"extraTurn":true}],"text":"Take an extra turn after this one."}}"""));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 1);
        var turns = new List<TurnBegan>();
        duel.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t); };
        duel.Attacker.Act = (_, legal) => Cast(extra)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(extra).Zone);
        Assert.Equal(2, turns.Last().TurnNumber);
        Assert.Equal(Duel.P1, turns.Last().ActivePlayer); // the extra turn was skipped
    }

    [Fact]
    public async Task DestroyedOnYourTurnItIsExiledAndYouTakeAnExtraTurn()
    {
        var duel = new Duel();
        var relic = duel.Add(Duel.P0, Make("Clockwork Loop", "Artifact", "{2}", null,
            "If a player would begin an extra turn, that player skips that turn instead.\nIf Clockwork Loop would be put into a graveyard from the battlefield, instead exile it and take an extra turn after this one.",
            """{"playersSkipExtraTurns":true,"exiledForExtraTurnInsteadOfGraveyard":true}"""));
        var smash = duel.InHand(Duel.P0, Make("Relic Breaker", "Sorcery", "{B}", null, "Destroy target artifact.",
            """{"spell":{"targets":["artifact"],"effects":[{"destroy":"target"}],"text":"Destroy target artifact."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        var turns = new List<TurnBegan>();
        duel.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t); };
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == relic).Take(1).ToList();
        duel.Attacker.Act = (_, legal) => Cast(smash)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(relic).Zone); // exiled instead of the graveyard
        Assert.Equal(2, turns.Last().TurnNumber);
        Assert.Equal(Duel.P0, turns.Last().ActivePlayer); // the extra turn after this one
    }

    // ------------------------------------------------------------------ equip costs {2} less for a colorless creature

    [Fact]
    public async Task EquipCostsTwoLessWhenItTargetsAColorlessCreature()
    {
        async Task<(bool Offered, CardId Target, CardId? AttachedTo)> Play(bool colorless)
        {
            var duel = new Duel();
            var spur = duel.Add(Duel.P0, Make("Brass Spur", "Artifact — Equipment", "{1}", null,
                "Equip {3}\nThis Equipment's equip ability costs {2} less to activate if it targets a colorless creature.",
                """{"equipCostsLessIfTargets":{"filter":{"types":["creature"],"colorless":true},"less":2}}""", "Equip"));
            var target = duel.Add(Duel.P0, colorless
                ? Make("Clay Guard", "Artifact Creature — Golem", "{3}", "2/2", "", null)
                : Make("Ember Guard", "Creature — Soldier", "{G}", "2/2", "", null));
            duel.Lands(Duel.P0, 1); // one Mountain: {3} minus {2} is payable, {3} is not
            bool offered = false, equipped = false;
            duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == target).Take(1).ToList();
            duel.Attacker.Act = (_, legal) =>
            {
                if (duel.Game.State.Stack.Count > 0 || equipped) return PassPriority.Instance;
                offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == spur);
                if (Activate(spur)(legal) is { } ability)
                {
                    equipped = true;
                    return ability;
                }
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (offered, target, duel.Card(spur).AttachedTo);
        }

        var colorlessResult = await Play(colorless: true);
        Assert.True(colorlessResult.Offered); // {1} after the reduction: the one Mountain pays it
        Assert.Equal(colorlessResult.Target, colorlessResult.AttachedTo);

        var colored = await Play(colorless: false);
        Assert.False(colored.Offered); // {3} with one land: not legal
        Assert.Null(colored.AttachedTo);
    }

    // ------------------------------------------------------------------ {B}, remove X +1/+1 counters among creatures: target creature gets -X/-X

    [Fact]
    public async Task RemovingXCountersAmongCreaturesGivesTheTargetMinusXMinusX()
    {
        var duel = new Duel();
        var altar = duel.Add(Duel.P0, Make("Withering Altar", "Enchantment", "{1}{B}", null,
            "{B}, Remove X +1/+1 counters from among creatures you control: Target creature gets -X/-X until end of turn.",
            """{"abilities":[{"cost":"{B}, removeCountersFromAmong:X:creature:+1/+1","targets":["creature"],"effects":[{"pump":["-X","-X"],"what":"target"}],"text":"{B}, Remove X +1/+1 counters from among creatures you control: Target creature gets -X/-X until end of turn."}]}"""));
        var ox = duel.Add(Duel.P0, Make("Tender Ox", "Creature — Ox", "{2}{B}", "2/2", "", null));
        var hen = duel.Add(Duel.P0, Make("Tender Hen", "Creature — Bird", "{2}{B}", "2/2", "", null));
        duel.Card(ox).Counters[CounterKind.PlusOnePlusOne] = 2;
        duel.Card(hen).Counters[CounterKind.PlusOnePlusOne] = 2;
        var wall = duel.Add(Duel.P1, Make("Iron Wall", "Creature — Wall", "{2}", "3/3", "", null));
        duel.Add(Duel.P0, GenericCards.Swamp); // {B}
        bool activated = false;
        duel.Attacker.Number = (_, _) => 3; // X
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == wall).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated && Activate(altar)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(Zone.Graveyard, duel.Card(wall).Zone); // the 3/3 got -3/-3
        int left = duel.Card(ox).CounterCount(CounterKind.PlusOnePlusOne) + duel.Card(hen).CounterCount(CounterKind.PlusOnePlusOne);
        Assert.Equal(1, left); // four counters, three removed
    }

    // ------------------------------------------------------------------ delve: one batched trigger for all the cards exiled from your graveyard

    [Fact]
    public async Task ADelveSpellExilingThreeCardsPutsThreeCountersOnFromOneTrigger()
    {
        var duel = new Duel();
        var bone = duel.Add(Duel.P0, Make("Bone Watch", "Creature — Spirit", "{2}{B}", "1/1",
            "Whenever one or more cards are exiled from your graveyard, put that many +1/+1 counters on this creature.",
            """{"abilities":[{"trigger":"exiledFromGraveyard","batched":true,"filter":{"controller":"you"},"effects":[{"counters":"batchCount","what":"self"}],"text":"Whenever one or more cards are exiled from your graveyard, put that many +1/+1 counters on this creature."}]}"""));
        var rite = duel.InHand(Duel.P0, Make("Grave Rite", "Sorcery", "{3}{U}", null, "Delve\nDraw a card.",
            """{"delve":true,"spell":{"effects":[{"draw":1}],"text":"Draw a card."}}""", "Delve"));
        for (int i = 0; i < 3; i++) duel.InGraveyard(Duel.P0, Make($"Spent Note {i}", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        duel.Add(Duel.P0, GenericCards.Island); // {U}: the three exiled cards pay the other {3}
        var triggers = new List<AbilityTriggered>();
        duel.Game.EventRaised += e => { if (e is AbilityTriggered t && t.Source == bone) triggers.Add(t); };
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList(); // the three cards exiled
        duel.Attacker.Act = (_, legal) => Cast(rite)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(3, duel.Card(bone).CounterCount(CounterKind.PlusOnePlusOne));
        Assert.Equal(4, duel.Card(bone).Power); // 1/1 with three +1/+1 counters
        Assert.Single(triggers); // one batched trigger for the three exiled cards
    }

    // ------------------------------------------------------------------ an opponent's creature card that would go to a graveyard is exiled instead

    [Fact]
    public async Task AnOpponentsCreatureThatDiesIsExiledAndYourOwnCreatureGoesToYourGraveyard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Exile Warden", "Enchantment", "{2}{W}", null,
            "If a nontoken creature an opponent owns would be put into a graveyard, exile it instead.",
            """{"exiledInsteadOfGraveyard":{"types":["creature"],"token":false,"ownedByOpponent":true}}"""));
        var foe = duel.Add(Duel.P1, Make("Frail Ghoul", "Creature — Zombie", "{1}{B}", "2/2", "", null));
        var own = duel.Add(Duel.P0, Make("Frail Imp", "Creature — Imp", "{1}{B}", "2/2", "", null));
        var first = duel.InHand(Duel.P0, Make("Smite Note", "Sorcery", "{B}", null, "Destroy target creature.",
            """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        var second = duel.InHand(Duel.P0, Make("Smite Note", "Sorcery", "{B}", null, "Destroy target creature.",
            """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Swamp);
        CardId target = foe;
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == target).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(foe).Zone == Zone.Battlefield) return Cast(first)(legal) ?? PassPriority.Instance;
            target = own;
            return Cast(second)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(foe).Zone); // an opponent's nontoken creature
        Assert.Equal(Zone.Graveyard, duel.Card(own).Zone); // your own creature
    }

    [Fact]
    public async Task AnOpponentsCreatureCardDiscardedIsExiledWhileTheirOtherCardsGoToTheGraveyard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Exile Warden", "Enchantment", "{2}{W}", null,
            "If a nontoken creature an opponent owns would be put into a graveyard, exile it instead.",
            """{"exiledInsteadOfGraveyard":{"types":["creature"],"token":false,"ownedByOpponent":true}}"""));
        var ghoul = duel.InHand(Duel.P1, Make("Frail Ghoul", "Creature — Zombie", "{1}{B}", "2/2", "", null));
        var note = duel.InHand(Duel.P1, Make("Spent Note", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var rite = duel.InHand(Duel.P0, Make("Hand Rite", "Sorcery", "{B}", null, "Target opponent discards each creature card in their hand.",
            """{"spell":{"targets":["opponent"],"effects":[{"discardHand":"target","filter":{"types":["creature"]}}],"text":"Target opponent discards each creature card in their hand."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Attacker.Act = (_, legal) => Cast(rite)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(ghoul).Zone); // the creature card discarded: exiled
        Assert.Equal(Zone.Hand, duel.Card(note).Zone); // the discard only took creature cards
    }

    [Fact]
    public async Task AnOpponentsMilledCreatureIsExiledWhileTheirMilledNoncreatureGoesToTheGraveyard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Exile Warden", "Enchantment", "{2}{W}", null,
            "If a nontoken creature an opponent owns would be put into a graveyard, exile it instead.",
            """{"exiledInsteadOfGraveyard":{"types":["creature"],"token":false,"ownedByOpponent":true}}"""));
        var ghoul = duel.Game.SetupInLibrary(Duel.P1, Make("Frail Ghoul", "Creature — Zombie", "{1}{B}", "2/2", "", null));
        var note = duel.Game.SetupInLibrary(Duel.P1, Make("Spent Note", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var mill = duel.InHand(Duel.P0, Make("Mill Rite", "Sorcery", "{B}", null, "Each opponent mills two cards.",
            """{"spell":{"effects":[{"mill":2,"who":"opponents"}],"text":"Each opponent mills two cards."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        bool arranged = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!arranged) // the libraries are shuffled when the game starts: put the two cards on top now
            {
                arranged = true;
                var library = duel.Game.State.GetPlayer(Duel.P1).Library;
                library.Remove(ghoul);
                library.Remove(note);
                library.Insert(0, note); // the second card from the top
                library.Insert(0, ghoul); // the top card
            }
            return Cast(mill)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(ghoul).Zone); // the milled creature card: exiled
        Assert.Equal(Zone.Graveyard, duel.Card(note).Zone); // the milled noncreature card: the graveyard
    }

    // ------------------------------------------------------------------ attacks: exiled, and returns attacking on your next turn

    [Fact]
    public async Task AnAttackerIsExiledAndReturnsAttackingOnYourNextTurn()
    {
        var duel = new Duel();
        var raider = duel.Add(Duel.P0, Make("Lone Raider", "Creature — Raider", "{1}{R}", "3/3",
            "Whenever this creature attacks, exile it. Return it to the battlefield tapped and attacking at the beginning of your next turn's declare attackers step.",
            """{"abilities":[{"trigger":"attacks","effects":[{"exileReturnAttackingNextTurn":"self"}],"text":"Whenever this creature attacks, exile it. Return it to the battlefield tapped and attacking at the beginning of your next turn's declare attackers step."}]}"""));
        bool attacked = false;
        duel.Attacker.Attack = (_, attackers, defenders) =>
        {
            if (attacked || !attackers.Contains(raider)) return Array.Empty<AttackDeclaration>();
            attacked = true; // only on turn 1: on turn 3 the player declares no attackers
            return new[] { new AttackDeclaration(raider, defenders[0]) };
        };
        Zone? onTurn2 = null;
        duel.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) onTurn2 = duel.Card(raider).Zone; };
        await duel.RunUntilTurn(4);

        Assert.Equal(Zone.Exile, onTurn2); // still exiled during the opponent's turn
        Assert.Equal(Zone.Battlefield, duel.Card(raider).Zone);
        Assert.Equal(17, duel.Game.State.GetPlayer(Duel.P1).Life); // the returned 3/3 dealt its damage on turn 3
    }

    // ------------------------------------------------------------------ returned at random from your graveyard, exiled if it leaves

    [Fact]
    public async Task ACreatureReturnedFromTheGraveyardAtRandomIsExiledWhenItLeaves()
    {
        var duel = new Duel();
        var hound = duel.InGraveyard(Duel.P0, Make("Grave Hound", "Creature — Dog", "{1}{B}", "2/2", "", null));
        duel.InGraveyard(Duel.P0, Make("Spent Note", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var raise = duel.InHand(Duel.P0, Make("Grave Call", "Sorcery", "{B}", null,
            "Return a random creature card from your graveyard to the battlefield. Exile it if it leaves the battlefield.",
            """{"spell":{"effects":[{"reanimateRandom":1,"filter":{"types":["creature"]},"exileIfLeaves":true}],"text":"Return a random creature card from your graveyard to the battlefield. Exile it if it leaves the battlefield."}}"""));
        var smite = duel.InHand(Duel.P0, Make("Smite Note", "Sorcery", "{B}", null, "Destroy target creature.",
            """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == hound).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(hound).Zone == Zone.Graveyard) return Cast(raise)(legal) ?? PassPriority.Instance;
            return Cast(smite)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(hound).Zone); // destroyed after it came back: exiled, not in the graveyard
    }

    // ------------------------------------------------------------------ enchanted creature: attack or block costs {3}, its activated abilities cost {3} more

    /// <summary>An Aura that makes the enchanted creature cost {3} to attack or block, and its activated abilities {3} more.</summary>
    private static CardDefinition BindingAura() => Make("Binding Sigil", "Enchantment — Aura", "{1}{U}", null,
        "Enchant creature\nEnchanted creature can't attack or block unless its controller pays {3}.\nActivated abilities of enchanted creature cost {3} more to activate.",
        """{"enchantedAttackOrBlockCost":3,"abilities":[{"abilityCostIncrease":{"amount":3,"sources":{"hostOfSource":true}},"text":"Activated abilities of enchanted creature cost {3} more to activate."}]}""", "Enchant");

    [Fact]
    public async Task AnEnchantedCreatureThatAttacksCostsItsControllerThreeMana()
    {
        async Task<(bool Tapped, int Life)> Play(int mountains)
        {
            var duel = new Duel();
            var hound = duel.Add(Duel.P0, Make("Bound Hound", "Creature — Hound", "{2}{G}", "3/3", "", null));
            duel.Game.SetupPermanent(Duel.P1, BindingAura(), hound);
            var lands = Enumerable.Range(0, mountains).Select(_ => duel.Add(Duel.P0, GenericCards.Mountain)).ToList();
            duel.Attacker.Attack = (_, attackers, defenders) => attackers.Contains(hound) ? new[] { new AttackDeclaration(hound, defenders[0]) } : Array.Empty<AttackDeclaration>();
            await duel.RunUntilTurn();
            return (lands.Count == 3 && lands.All(l => duel.Card(l).Tapped), duel.Game.State.GetPlayer(Duel.P1).Life);
        }

        var paid = await Play(mountains: 3);
        Assert.True(paid.Tapped); // the three lands paid the attack cost
        Assert.Equal(17, paid.Life); // the unblocked 3/3 dealt 3

        var unpaid = await Play(mountains: 0);
        Assert.Equal(20, unpaid.Life); // without {3} it never attacked
    }

    [Fact]
    public async Task AnEnchantedCreatureThatBlocksIsCostedThreeAndDoesNotBlockWithoutTheMana()
    {
        async Task<(int Cost, bool Blocked, int Life)> Play(int mountains)
        {
            var duel = new Duel();
            var guard = duel.Add(Duel.P1, Make("Bound Guard", "Creature — Guard", "{2}{W}", "3/3", "", null));
            duel.Game.SetupPermanent(Duel.P1, BindingAura(), guard);
            duel.Lands(Duel.P1, mountains); // the defender pays the block cost with these
            var raider = duel.Add(Duel.P0, Make("Ridge Raider", "Creature — Raider", "{1}{R}", "2/2", "", null));
            duel.Attacker.Attack = (_, attackers, defenders) => attackers.Contains(raider) ? new[] { new AttackDeclaration(raider, defenders[0]) } : Array.Empty<AttackDeclaration>();
            duel.Defender.Block = (_, request) => request.CanBlock.TryGetValue(guard, out var can) && can.Contains(raider)
                ? new[] { new BlockDeclaration(guard, raider) }
                : Array.Empty<BlockDeclaration>();
            await duel.RunUntilTurn();
            var cost = duel.Defender.LastBlockRequest!.BlockerCosts.GetValueOrDefault(guard);
            return (cost, duel.Card(raider).Zone == Zone.Graveyard, duel.Game.State.GetPlayer(Duel.P1).Life);
        }

        var blocked = await Play(mountains: 3);
        Assert.Equal(3, blocked.Cost); // BlockerCosts holds {3} for the enchanted creature
        Assert.True(blocked.Blocked); // the 3/3 blocked the 2/2 and killed it
        Assert.Equal(20, blocked.Life);

        var unblocked = await Play(mountains: 0);
        Assert.False(unblocked.Blocked); // no mana: no block
        Assert.Equal(18, unblocked.Life); // the unblocked 2/2 dealt 2
    }

    [Fact]
    public async Task AnEnchantedCreaturesActivatedAbilityNeedsThreeMoreManaThanAnotherCreaturesSameAbility()
    {
        async Task<(bool Enchanted, bool Other)> Offered(int lands)
        {
            var duel = new Duel();
            var bound = duel.Add(Duel.P0, Make("Bound Scribe", "Creature — Scribe", "{1}{W}", "1/1", "{1}: You gain 1 life.",
                """{"abilities":[{"cost":"{1}","effects":[{"gainLife":1}],"text":"{1}: You gain 1 life."}]}"""));
            duel.Game.SetupPermanent(Duel.P1, BindingAura(), bound);
            var other = duel.Add(Duel.P0, Make("Free Scribe", "Creature — Scribe", "{1}{W}", "1/1", "{1}: You gain 1 life.",
                """{"abilities":[{"cost":"{1}","effects":[{"gainLife":1}],"text":"{1}: You gain 1 life."}]}"""));
            duel.Lands(Duel.P0, lands);
            bool enchanted = false, plain = false;
            duel.Attacker.Act = (_, legal) =>
            {
                if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
                enchanted |= legal.OfType<ActivateAbility>().Any(a => a.Source == bound);
                plain |= legal.OfType<ActivateAbility>().Any(a => a.Source == other);
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (enchanted, plain);
        }

        var three = await Offered(lands: 3);
        Assert.False(three.Enchanted); // {1} + {3}: four mana, three lands
        Assert.True(three.Other); // {1}: legal

        var four = await Offered(lands: 4);
        Assert.True(four.Enchanted); // four lands pay {1} + {3}
    }

    [Fact]
    public async Task AnEnchantedManaCreatureTapsForGreenOnlyWhenItsExtraManaIsPaid()
    {
        var duel = new Duel();
        var elf = duel.Add(Duel.P0, Make("Glade Mystic", "Creature — Elf", "{1}{G}", "1/1", "{T}: Add {G}.",
            """{"abilities":[{"cost":"{T}","effects":[{"addMana":"{G}"}],"text":"{T}: Add {G}."}]}"""));
        duel.Game.SetupPermanent(Duel.P1, BindingAura(), elf);
        var sprout = duel.InHand(Duel.P0, Make("Sprout Note", "Sorcery", "{G}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        bool manaOffered = false, castOffered = false;
        duel.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            manaOffered |= legal.OfType<ActivateManaAbility>().Any(a => a.Source == elf);
            castOffered |= legal.OfType<CastSpell>().Any(c => c.Card == sprout);
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(manaOffered); // no lands: the {3} can't be paid
        Assert.False(castOffered); // the only green source is the enchanted creature
        Assert.Equal(Zone.Hand, duel.Card(sprout).Zone);
    }

    [Fact]
    public async Task AnEnchantedManaCreatureWithThreeLandsTapsForGreenAndTheLandsAndCreaturePayForIt()
    {
        var duel = new Duel();
        var elf = duel.Add(Duel.P0, Make("Glade Mystic", "Creature — Elf", "{1}{G}", "1/1", "{T}: Add {G}.",
            """{"abilities":[{"cost":"{T}","effects":[{"addMana":"{G}"}],"text":"{T}: Add {G}."}]}"""));
        duel.Game.SetupPermanent(Duel.P1, BindingAura(), elf);
        var lands = Enumerable.Range(0, 3).Select(_ => duel.Add(Duel.P0, GenericCards.Mountain)).ToList();
        bool offered = false, chosen = false;
        int floating = -1;
        duel.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (chosen)
            {
                if (floating < 0) floating = duel.Game.State.GetPlayer(Duel.P0).ManaPool.AllOf(ManaType.Green); // the next decision after the ability (the creature's mana may be a special unit)
                return PassPriority.Instance;
            }
            if (legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == elf) is { } tap)
            {
                offered = true;
                chosen = true;
                return tap;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(offered); // the three lands pay the {3}
        Assert.True(duel.Card(elf).Tapped);
        Assert.All(lands, l => Assert.True(duel.Card(l).Tapped));
        Assert.Equal(1, floating); // one {G} left floating
    }

    // ------------------------------------------------------------------ enters: exile a nonland card from the opponent's hand until this leaves

    [Fact]
    public async Task AnOpponentsChosenCardIsExiledUntilTheCreatureLeavesAndReturnsToTheirHand()
    {
        var duel = new Duel();
        var hollow = duel.InHand(Duel.P0, Make("Hollow Warden", "Creature — Warden", "{1}{B}", "2/2",
            "When this creature enters, target opponent reveals their hand and you choose a nonland card from it. Exile that card until this creature leaves the battlefield.",
            """{"abilities":[{"trigger":"enters","targets":["opponent"],"effects":[{"exileFromHandUntilLeaves":{"not":["land"]},"revealed":true}],"text":"When this creature enters, target opponent reveals their hand and you choose a nonland card from it. Exile that card until this creature leaves the battlefield."}]}"""));
        var bear = duel.InHand(Duel.P1, Make("Tin Bear", "Creature — Bear", "{2}{G}", "3/3", "", null));
        var note = duel.InHand(Duel.P1, Make("Loot Note", "Sorcery", "{U}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var smash = duel.InHand(Duel.P0, Make("Smash Note", "Sorcery", "{B}", null, "Destroy target creature.",
            """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Add(Duel.P0, GenericCards.Swamp);
        CardChoiceRequest? choice = null;
        var revealed = new List<HandRevealed>();
        duel.Game.EventRaised += e => { if (e is HandRevealed h) revealed.Add(h); };
        bool exiledMeanwhile = false;
        duel.Attacker.Choose = (_, request) =>
        {
            choice = request;
            return request.Options.Where(o => o.Id == bear).Select(o => o.Id).ToList();
        };
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(hollow).Zone == Zone.Hand) return Cast(hollow)(legal) ?? PassPriority.Instance;
            if (duel.Card(bear).Zone == Zone.Exile && duel.Card(hollow).Zone == Zone.Battlefield)
            {
                exiledMeanwhile = true;
                return Cast(smash)(legal) ?? PassPriority.Instance;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.NotNull(choice);
        Assert.Equal(1, choice!.Min); // one nonland card is chosen
        Assert.Contains(choice.Options, o => o.Id == bear); // the nonland cards are offered
        Assert.Contains(choice.Options, o => o.Id == note);
        Assert.Contains(revealed, h => h.Player == Duel.P1);
        Assert.True(exiledMeanwhile); // the card was exiled while the creature was on the battlefield
        Assert.Equal(Zone.Hand, duel.Card(bear).Zone); // back in its owner's hand once the creature is destroyed
        Assert.Equal(Zone.Graveyard, duel.Card(hollow).Zone);
        Assert.Equal(Duel.P1, duel.Card(bear).Owner);
    }

    // ------------------------------------------------------------------ instant: any number of targets, each costs {2}{B} more after the first; exile them and their Auras

    [Fact]
    public async Task ExileAnyNumberOfTargetCreaturesAndTheirAurasAndNotAnUntargetedOne()
    {
        var duel = new Duel();
        var first = duel.Add(Duel.P1, Make("Tin Bear", "Creature — Bear", "{2}{G}", "3/3", "", null));
        var second = duel.Add(Duel.P1, Make("Tin Hare", "Creature — Hare", "{2}{G}", "2/2", "", null));
        var third = duel.Add(Duel.P1, Make("Tin Crow", "Creature — Crow", "{2}{G}", "1/1", "", null));
        var firstAura = duel.Game.SetupPermanent(Duel.P0, BindingAura(), first);
        var secondAura = duel.Game.SetupPermanent(Duel.P0, BindingAura(), second);
        var thirdAura = duel.Game.SetupPermanent(Duel.P0, BindingAura(), third);
        var purge = duel.InHand(Duel.P0, Make("Purge Note", "Instant", "{B}", null,
            "Choose any number of target creatures. This spell costs {2}{B} more for each target after the first. Exile each of those creatures and each Aura attached to one of them.",
            """{"extraTargetCost":"{2}{B}","spell":{"targets":[{"kind":"creature","controller":"any","anyNumber":true,"text":"any number of target creatures"}],"targetRule":"allDifferent","effects":[{"simultaneously":[{"exile":{"each":{"subtype":"Aura","controller":"any"},"attachedTo":"eachTarget"}},{"exile":"eachTarget"}]}],"text":"Choose any number of target creatures. This spell costs {2}{B} more for each target after the first. Exile each of those creatures and each Aura attached to one of them."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Lands(Duel.P0, 2); // {B} + {2}{B} for the second target
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Card == first || t.Card == second).ToList();
        duel.Attacker.Act = (_, legal) => Cast(purge)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(first).Zone);
        Assert.Equal(Zone.Exile, duel.Card(second).Zone);
        Assert.Equal(Zone.Exile, duel.Card(firstAura).Zone);
        Assert.Equal(Zone.Exile, duel.Card(secondAura).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(third).Zone); // the untargeted creature stays
        Assert.Equal(Zone.Battlefield, duel.Card(thirdAura).Zone); // and keeps its Aura
    }
}
