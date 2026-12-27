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
/// Vocabulary for a counter that returns the countered card to its owner's hand and draws, a permanent that exiles a countered
/// spell so its controller may play it, protection from multicolored spells, a creature that can't be targeted by spells of some
/// colors, damage prevented into cards drawn by the damage's source, an ability that stops one creature from blocking another,
/// an aura that taps its creature each upkeep, and a creature whose X counters are doubled above a threshold. Cards are built from
/// JSON scripts and played in a small two-player game.
/// </summary>
public class ReturnAndRebuttalVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"return-rebuttal-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ a counter that returns the card to hand and draws

    [Fact]
    public async Task ACounteredCreatureSpellReturnsToItsOwnersHandAndTheCounteringPlayerDraws()
    {
        var duel = new Duel();
        var imp = Make("Marsh Imp", "Creature — Imp", "{1}", "1/1", "", null);
        var rebuttal = duel.InHand(Duel.P0, Make("Quiet Rebuttal", "Instant", "{U}{U}",
            null,
            "Counter target spell, then return it to its owner's hand instead of into that player's graveyard.\nDraw a card.",
            """{ "spell": { "targets": ["spell"], "effects": [{ "counter": "target", "toHandIfCountered": true }, { "draw": 1 }], "text": "Counter target spell, then return it to its owner's hand instead of into that player's graveyard.\nDraw a card." } }"""));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P1, 1);
        var creature = duel.InHand(Duel.P1, imp);
        duel.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Cast(creature)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == creature)
            ? Cast(rebuttal)(legal) ?? PassPriority.Instance
            : PassPriority.Instance;
        bool counting = false;
        int draws = 0;
        Zone? afterCounter = null;
        duel.Game.EventRaised += e =>
        {
            if (e is SpellCast c && c.Player == Duel.P0 && duel.Card(c.Card).Name == "Quiet Rebuttal") counting = true;
            // The counter is cast in the other player's turn: their draw step, which follows, is not part of it.
            if (e is StepBegan) counting = false;
            if (counting && e is CardDrawn { Player: var player } && player == Duel.P0) draws++;
            // Read as the counter resolves: the owner's cleanup step may later discard it to hand size.
            if (e is SpellCountered { Card: var countered } && countered == creature) afterCounter = duel.Card(creature).Zone;
        };
        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Hand, afterCounter); // returned to its owner's hand, not put into the graveyard
        Assert.Equal(1, draws);
    }

    // ------------------------------------------------------------------ protection from multicolored spells

    [Fact]
    public async Task AProtectedCreatureCanBeTargetedByAnAbilityButNotByARedSpell()
    {
        var duel = new Duel();
        var ward = duel.Add(Duel.P1, Make("Gilded Ward", "Creature — Warrior", "{2}{W}", "2/2", "Protection from spells that are one or more colors",
            """{ "abilities": [{ "static": { "affects": "self", "keywords": ["Protection from spells that are one or more colors"] }, "text": "Protection from spells that are one or more colors" }] }"""));
        var pinger = duel.Add(Duel.P0, Make("Brass Pinger", "Artifact", "{2}", null, "{T}: deal 1 damage to any target.",
            """{ "abilities": [{ "cost": "{T}", "targets": ["any"], "effects": [{ "damage": 1, "to": "target" }], "text": "{T}: deal 1 damage to any target." }] }"""));
        var shot = duel.InHand(Duel.P0, Make("Cinder Shot", "Instant", "{R}", null, "Deal 2 damage to any target.",
            """{ "spell": { "targets": ["any"], "effects": [{ "damage": 2, "to": "target" }], "text": "Deal 2 damage to any target." } }"""));
        duel.Lands(Duel.P0, 1);
        List<Arcanum.Engine.Abilities.Target> spellLegal = new(), pingerLegal = new();
        bool cast = false, pinged = false;
        duel.Attacker.Targets = (_, request) =>
        {
            if (request.Source == pinger) pingerLegal = request.Legal[0].ToList();
            else spellLegal = request.Legal[0].ToList();
            return new[] { request.Legal[0].First(t => t.Player == Duel.P1) }; // the opponent's face
        };
        duel.Attacker.Act = (_, legal) =>
        {
            if (!cast && Cast(shot)(legal) is { } spell)
            {
                cast = true;
                return spell;
            }
            if (!pinged && Activate(pinger)(legal) is { } ping)
            {
                pinged = true;
                return ping;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.DoesNotContain(spellLegal, t => t.Card == ward); // protection: the spell can't target it
        Assert.Contains(pingerLegal, t => t.Card == ward); // the artifact's ability can
    }

    // ------------------------------------------------------------------ can't be the target of spells of some colors

    [Fact]
    public async Task ACreatureCantBeTargetedByBlackSpellsButCanBeByRedOnes()
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P1, Make("Shade Warden", "Creature — Warden", "{1}{U}", "2/2", "This creature can't be the target of blue or black spells.",
            """{ "cantBeTargetedBySpells": { "colors": ["U", "B"] } }"""));
        var hex = duel.InHand(Duel.P0, Make("Murk Hex", "Sorcery", "{B}", null, "Deal 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "Deal 1 damage to target creature." } }"""));
        var spark = duel.InHand(Duel.P0, Make("Flare Spark", "Instant", "{R}", null, "Deal 1 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 1, "to": "target" }], "text": "Deal 1 damage to target creature." } }"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Lands(Duel.P0, 1);
        bool hexOffered = false;
        List<Arcanum.Engine.Abilities.Target> sparkLegal = new();
        duel.Attacker.Targets = (_, request) =>
        {
            sparkLegal = request.Legal[0].ToList();
            return new[] { request.Legal[0].First(t => t.Card == warden) };
        };
        duel.Attacker.Act = (_, legal) =>
        {
            if (Cast(hex)(legal) is not null) hexOffered = true; // a black spell has no legal target: it isn't offered
            return Cast(spark)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(hexOffered);
        Assert.Contains(sparkLegal, t => t.Card == warden);
    }

    // ------------------------------------------------------------------ a counter that exiles the spell so it can be played

    [Fact]
    public async Task ACounterExilesTheCounteredSpellAndTheCountererCastsItForFree()
    {
        var duel = new Duel();
        var watch = duel.Add(Duel.P0, Make("Lattice Watch", "Enchantment", "{1}{U}", null,
            "If a spell or ability you control would counter a spell, instead exile that spell and you may play that card without paying its mana cost.",
            """{ "counterBecomesExileAndPlay": true }"""));
        var quash = duel.InHand(Duel.P0, Make("Plain Quash", "Instant", "{U}{U}", null, "Counter target spell.",
            """{ "spell": { "targets": ["spell"], "effects": [{ "counter": "target" }], "text": "Counter target spell." } }"""));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P1, 2);
        var hound = Make("Thorn Hound", "Creature — Hound", "{1}{R}", "2/2", "", null);
        var creature = duel.InHand(Duel.P1, hound);
        duel.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Cast(creature)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == creature) };
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == creature)
            ? Cast(quash)(legal) ?? PassPriority.Instance
            : PassPriority.Instance;
        duel.Attacker.Choose = (_, request) => request.Options.Select(o => o.Id).ToList(); // the countering player may cast the exiled card
        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(creature).Zone); // cast for free, so it resolved onto the battlefield
        Assert.Equal(Duel.P0, duel.Card(creature).Controller); // under the countering player's control
        Assert.Equal(Zone.Battlefield, duel.Card(watch).Zone);
    }

    // ------------------------------------------------------------------ damage prevented into cards drawn by its source's controller

    [Fact]
    public async Task DamagePreventedByACreatureMakesTheDamageSourcesControllerDrawThatMany()
    {
        var duel = new Duel();
        var shield = duel.Add(Duel.P0, Make("Ironbark Shield", "Creature — Wall", "{2}{G}", "1/4",
            "Prevent all damage that would be dealt to this creature. The source's controller draws cards equal to the damage prevented this way.",
            """{ "preventsDamageToSelfSourceControllerDraws": true }"""));
        var lance = duel.InHand(Duel.P1, Make("Cinder Lance", "Instant", "{R}", null, "Deal 3 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }], "text": "Deal 3 damage to target creature." } }"""));
        duel.Lands(Duel.P1, 1);
        int library = -1;
        duel.Defender.Act = (view, legal) =>
        {
            if (view.TurnNumber != 2 || view.Step != Step.PrecombatMain || Cast(lance)(legal) is not { } cast) return PassPriority.Instance; // in the main phase: the draw step is later
            library = duel.Game.State.GetPlayer(Duel.P1).Library.Count;
            return cast;
        };
        bool counting = false;
        int draws = 0;
        duel.Game.EventRaised += e =>
        {
            if (e is SpellCast c && c.Player == Duel.P1 && duel.Card(c.Card).Name == "Cinder Lance") counting = true;
            if (e is StepBegan) counting = false;
            if (counting && e is CardDrawn { Player: var player } && player == Duel.P1) draws++;
        };
        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(shield).Zone); // no damage was dealt to it
        Assert.Equal(0, duel.Card(shield).Damage);
        Assert.Equal(3, draws);
        Assert.Equal(library - 3, duel.Game.State.GetPlayer(Duel.P1).Library.Count);
    }

    // ------------------------------------------------------------------ an ability that stops one creature blocking one attacker

    [Fact]
    public async Task ACreatureChosenByAnAttackersAbilityCantBlockThatAttackerOnly()
    {
        var duel = new Duel();
        var raider = duel.Add(Duel.P0, Make("Rally Raider", "Creature — Raider", "{1}{R}", "2/2", "{1}: Target creature can't block this creature this turn.",
            """{ "abilities": [{ "cost": "{1}", "targets": ["creature"], "effects": [{ "cantBlockSourceThisTurn": "target" }], "text": "{1}: Target creature can't block this creature this turn." }] }"""));
        var runner = duel.Add(Duel.P0, Make("Vale Runner", "Creature — Runner", "{1}{R}", "2/2", "", null));
        var sentry = duel.Add(Duel.P1, Make("Dusk Sentry", "Creature — Sentry", "{1}{R}", "1/3", "", null));
        duel.Lands(Duel.P0, 1);
        bool activated = false;
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == sentry) };
        duel.Attacker.Act = (_, legal) =>
        {
            if (!activated && Activate(raider)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        duel.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await duel.RunUntilTurn();

        var request = duel.Defender.LastBlockRequest!;
        Assert.DoesNotContain(raider, request.CanBlock[sentry]); // can't block the creature that targeted it
        Assert.Contains(runner, request.CanBlock[sentry]); // but it can block another attacker
    }

    // ------------------------------------------------------------------ an aura that taps its creature each upkeep

    [Fact]
    public async Task AnAuraThatTapsItsCreatureInEachUpkeepLeavesTheCreatureTapped()
    {
        var duel = new Duel();
        var ox = duel.Add(Duel.P1, Make("Hollow Ox", "Creature — Ox", "{2}", "2/2", "", null));
        var chain = duel.Add(Duel.P0, Make("Chain Lash", "Enchantment — Aura", "{1}", null,
            "At the beginning of each upkeep, if enchanted creature is untapped, tap it.",
            """{ "aura": "creature", "abilities": [{ "trigger": "eachUpkeep", "if": { "attachedIs": { "tapped": false } }, "effects": [{ "tap": "attached" }], "text": "At the beginning of each upkeep, if enchanted creature is untapped, tap it." }] }"""));
        duel.Card(chain).AttachedTo = ox;
        await duel.RunUntilTurn(3); // turn 1's and turn 2's upkeeps have passed

        Assert.True(duel.Card(ox).Tapped);
    }

    // ------------------------------------------------------------------ X counters, doubled from a threshold

    [Fact]
    public async Task ACreatureWithXCountersGetsAnExtraXCountersWhenXIsFiveOrMore()
    {
        async Task<int> CountersAfterCastingWith(int x)
        {
            var duel = new Duel();
            var colossus = duel.InHand(Duel.P0, Make("Kindle Colossus", "Creature — Colossus", "{X}{R}{G}", "0/0",
                "This creature enters with X +1/+1 counters on it. If X is 5 or more, it enters with an additional X +1/+1 counters on it instead.",
                """{ "entersWithCounters": "X", "extraXCountersIfXAtLeast": 5 }"""));
            duel.Lands(Duel.P0, x + 1); // {R} and the generic part of {X}
            duel.Add(Duel.P0, GenericCards.Forest); // {G}
            duel.Attacker.Number = (_, _) => x;
            duel.Attacker.Act = (_, legal) => Cast(colossus)(legal) ?? PassPriority.Instance;
            await duel.RunUntilTurn();
            return duel.Card(colossus).CounterCount(CounterKind.PlusOnePlusOne);
        }

        Assert.Equal(10, await CountersAfterCastingWith(5));
        Assert.Equal(2, await CountersAfterCastingWith(2));
    }
}
