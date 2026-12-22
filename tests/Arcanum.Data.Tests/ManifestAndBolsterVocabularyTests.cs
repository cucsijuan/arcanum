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
/// Vocabulary for a sorcery that puts counters on the least-toughness creature, a rule that draws a card while its controller has the
/// greatest toughness, a spell that manifests a card from the top of the library, an aura that manifests the top card and attaches to
/// it, an activated ability that lets the next instant or sorcery from hand return to hand, a creature that stops the defending player
/// casting spells while it attacks, a tax on spells that target a player, and an ability that makes the opponents' creatures block as
/// the controller chooses. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class ManifestAndBolsterVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"manifest-bolster-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ bolster puts the counters on the least toughness creature

    [Fact]
    public async Task BolsterPutsTheCountersOnTheCreatureWithTheLeastToughness()
    {
        var duel = new Duel();
        var small = duel.Add(Duel.P0, Make("Mite Scout", "Creature — Scout", "{1}", "1/1", "", null));
        var large = duel.Add(Duel.P0, Make("Iron Brute", "Creature — Brute", "{3}", "3/3", "", null));
        var spell = duel.InHand(Duel.P0, Make("Bolster Rite", "Sorcery", "{R}", null, "Bolster 2.",
            """{ "spell": { "effects": [{ "bolster": 2 }], "text": "Bolster 2." } }"""));
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(small).CounterCount(CounterKind.PlusOnePlusOne)); // the least toughness: two counters
        Assert.Equal(0, duel.Card(large).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ bolster with a tie: one of the tied creatures gets the counters

    [Fact]
    public async Task BolsterWithATieGivesTheCountersToOneOfTheTiedCreaturesAndAnnouncesTheChoice()
    {
        var duel = new Duel();
        var first = duel.Add(Duel.P0, Make("Twin Scout", "Creature — Scout", "{1}", "2/2", "", null));
        var second = duel.Add(Duel.P0, Make("Twin Guard", "Creature — Guard", "{1}", "2/2", "", null));
        var spell = duel.InHand(Duel.P0, Make("Bolster Rite", "Sorcery", "{R}", null, "Bolster 1.",
            """{ "spell": { "effects": [{ "bolster": 1 }], "text": "Bolster 1." } }"""));
        duel.Lands(Duel.P0, 1);
        bool announced = false;
        duel.Game.EventRaised += e => { if (e is ChoiceMade c && c.Choice.Contains("bolster")) announced = true; };
        duel.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        int withCounter = new[] { first, second }.Count(id => duel.Card(id).CounterCount(CounterKind.PlusOnePlusOne) == 1);
        Assert.Equal(1, withCounter); // exactly one of the tied creatures
        Assert.True(announced); // and the choice is announced
    }

    // ------------------------------------------------------------------ draw if you control the greatest toughness

    [Fact]
    public async Task ASpellDrawsACardOnlyWhileItsControllerHasTheCreatureWithTheGreatestToughness()
    {
        async Task<(int HandBefore, int HandAfter)> Play(string defenderPt)
        {
            var duel = new Duel();
            duel.Add(Duel.P0, Make("Stone Keeper", "Creature — Keeper", "{2}{G}", "2/4", "", null));
            duel.Add(Duel.P1, Make("Mire Guard", "Creature — Guard", "{2}{G}", defenderPt, "", null));
            var spell = duel.InHand(Duel.P0, Make("Greatest Ledger", "Sorcery", "{R}", null,
                "Draw a card if you control the creature with the greatest toughness or tied for the greatest toughness.",
                """{ "spell": { "effects": [{ "if": "greatestToughness", "then": [{ "draw": 1 }] }], "text": "Draw a card if you control the creature with the greatest toughness or tied for the greatest toughness." } }"""));
            duel.Lands(Duel.P0, 1);
            int handBefore = -1;
            (int, int)? seen = null;
            duel.Attacker.Act = (_, legal) =>
            {
                if (handBefore < 0) handBefore = duel.Game.State.GetPlayer(Duel.P0).Hand.Count; // the spell is still in hand
                return Cast(spell)(legal) ?? PassPriority.Instance;
            };
            duel.Game.EventRaised += e =>
            {
                if (e is SpellResolved r && r.Card == spell && seen is null)
                    seen = (handBefore, duel.Game.State.GetPlayer(Duel.P0).Hand.Count);
            };
            await duel.RunUntilTurn();
            Assert.NotNull(seen);
            return seen.Value;
        }

        var drew = await Play("3/3"); // the 2/4 has the greatest toughness (4 > 3)
        Assert.Equal(1, drew.HandAfter - (drew.HandBefore - 1)); // the spell left the hand, then one card came in

        var notDrew = await Play("1/5"); // the 1/5 has the greatest toughness (5 > 4)
        Assert.Equal(0, notDrew.HandAfter - (notDrew.HandBefore - 1)); // the spell left the hand, nothing came in
    }

    // ------------------------------------------------------------------ manifest one of the top two cards

    [Fact]
    public async Task ManifestOneOfTheTopTwoCardsMakesOneFaceDownTwoByTwoAndKeepsTheOtherInTheLibrary()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Veiled Study", "Sorcery", "{R}", null,
            "Look at the top two cards of your library. Manifest one of those cards, then put the other on the top or bottom of your library.",
            """{ "spell": { "effects": [{ "manifestOneOfTop": 2 }], "text": "Look at the top two cards of your library. Manifest one of those cards, then put the other on the top or bottom of your library." } }"""));
        duel.Lands(Duel.P0, 1);
        int libraryBefore = -1;
        duel.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore < 0) libraryBefore = duel.Game.State.GetPlayer(Duel.P0).Library.Count;
            return Cast(spell)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        var manifests = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.TurnedFaceDown).ToList();
        Assert.Single(manifests); // exactly one face-down creature
        Assert.Equal(2, manifests[0].Power);
        Assert.Equal(2, manifests[0].Toughness);
        Assert.Equal(libraryBefore - 1, duel.Game.State.GetPlayer(Duel.P0).Library.Count); // the other card stayed in the library
    }

    // ------------------------------------------------------------------ exile the top card face down, then manifest it

    [Fact]
    public async Task ExilingTheTopCardFaceDownAndManifestingItPutsAFaceDownTwoByTwoOnTheBattlefield()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Hidden Draft", "Sorcery", "{R}", null,
            "Exile the top card of your library face down, then manifest it.",
            """{ "spell": { "effects": [{ "exileTopOfLibrary": 1, "faceDown": true }, { "manifestCards": "exiled" }], "text": "Exile the top card of your library face down, then manifest it." } }"""));
        duel.Lands(Duel.P0, 1);
        int libraryBefore = -1;
        duel.Attacker.Act = (_, legal) =>
        {
            if (libraryBefore < 0) libraryBefore = duel.Game.State.GetPlayer(Duel.P0).Library.Count;
            return Cast(spell)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        var manifests = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.TurnedFaceDown).ToList();
        Assert.Single(manifests);
        Assert.Equal(2, manifests[0].Power);
        Assert.Equal(2, manifests[0].Toughness);
        Assert.Equal(libraryBefore - 1, duel.Game.State.GetPlayer(Duel.P0).Library.Count);
        Assert.Empty(duel.Game.State.GetPlayer(Duel.P0).Exile); // the exiled card was manifested, so nothing is left in exile
    }

    // ------------------------------------------------------------------ an enchantment that becomes an aura manifesting the top card

    [Fact]
    public async Task AnEnchantmentThatBecomesAnAuraManifestsTheTopCardAndAttachesToIt()
    {
        var duel = new Duel();
        var seal = duel.InHand(Duel.P0, Make("Waking Seal", "Enchantment", "{1}{W}{W}", null,
            "When this enchantment enters, it becomes an Aura with enchant creature. Manifest the top card of your library and attach this enchantment to it.\nEnchanted creature has flying.",
            """{"abilities":[{"trigger":"enters","effects":[{"becomeAuraManifesting":true}],"text":"When this enchantment enters, it becomes an Aura with enchant creature. Manifest the top card of your library and attach this enchantment to it."},{"static":{"affects":"enchanted","keywords":["Flying"]},"text":"Enchanted creature has flying."}]}"""));
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, GenericCards.Plains); // {1}{W}{W}
        duel.Attacker.Act = (_, legal) => Cast(seal)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(seal).Zone); // still on the battlefield after state-based actions
        var manifested = duel.Card(seal).AttachedTo;
        Assert.NotNull(manifested);
        Assert.True(duel.Card(manifested.Value).TurnedFaceDown); // attached to the face-down creature
        Assert.True(duel.Card(manifested.Value).Has(Keyword.Flying));
    }

    // ------------------------------------------------------------------ an activated ability: the next instant or sorcery from hand returns to hand

    [Fact]
    public async Task AnActivatedAbilityReturnsTheNextSorceryFromHandToHandOnlyOnce()
    {
        var duel = new Duel();
        var engine = duel.Add(Duel.P0, Make("Loop Engine", "Creature — Construct", "{2}", "2/2", "{1}: The next time you cast an instant or sorcery spell from your hand this turn, put that card into your hand instead of into your graveyard as it resolves.",
            """{"abilities":[{"cost":"{1}","effects":[{"nextInstantSorceryFromHandToHand":true}],"text":"{1}: The next time you cast an instant or sorcery spell from your hand this turn, put that card into your hand instead of into your graveyard as it resolves."}]}"""));
        var draw = duel.InHand(Duel.P0, Make("Quiet Draw", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        duel.Lands(Duel.P0, 3); // {1} for the ability, then {R} for each cast
        var zonesAfterResolving = new List<Zone>();
        duel.Game.EventRaised += e => { if (e is SpellResolved r && r.Card == draw) zonesAfterResolving.Add(duel.Card(draw).Zone); };
        bool activated = false;
        int casts = 0;
        duel.Attacker.Act = (view, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated)
            {
                if (Activate(engine)(legal) is { } ability)
                {
                    activated = true;
                    return ability;
                }
                return PassPriority.Instance;
            }
            if (view.Step == Step.PrecombatMain && casts < 2 && Cast(draw)(legal) is { } cast)
            {
                casts++;
                return cast;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(new[] { Zone.Hand, Zone.Graveyard }, zonesAfterResolving); // the first cast returns to hand, the second goes to the graveyard
    }

    // ------------------------------------------------------------------ the defending player can't cast spells while this creature attacks

    [Fact]
    public async Task TheDefendingPlayerCanNotCastASpellOnceACreatureAttacksWithThisRule()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Dusk Lookout", "Creature — Scout", "{1}{R}", "2/2",
            "Defending players can't cast spells while this creature attacks.", """{"defendingPlayerCantCastWhileAttacking":true}"""));
        var instant = duel.InHand(Duel.P1, Make("Spark Ward", "Instant", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        duel.Lands(Duel.P1, 1);
        bool? beforeCombat = null, duringAttack = null;
        duel.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Defender.Act = (view, legal) =>
        {
            if (view.Step == Step.PrecombatMain) beforeCombat ??= Cast(instant)(legal) is not null;
            if (view.Step == Step.DeclareAttackers) duringAttack ??= Cast(instant)(legal) is not null;
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(true, beforeCombat); // before combat the instant can be cast
        Assert.Equal(false, duringAttack); // in the declare attackers step, after the attack, it can not
    }

    // ------------------------------------------------------------------ spells that target you or your permanents cost {2} more

    [Fact]
    public async Task ASpellTargetingThePlayerWhoControlsTheTaxCostsTwoMoreAndIsCastOnlyWhenAffordable()
    {
        async Task<(int Life, Zone Spell)> Play(int mountains)
        {
            var duel = new Duel();
            duel.Add(Duel.P1, Make("Sealed Ward", "Enchantment", "{1}{W}", null,
                "Spells your opponents cast that target you or a permanent you control cost {2} more to cast.",
                """{"abilities":[{"targetingCostIncrease":{"filter":{"controller":"you"},"amount":2,"spells":true,"orYou":true},"text":"Spells your opponents cast that target you or a permanent you control cost {2} more to cast."}]}"""));
            var jolt = duel.InHand(Duel.P0, Make("Ember Jolt", "Instant", "{R}", null, "Ember Jolt deals 2 damage to any target.",
                """{ "spell": { "targets": ["any"], "effects": [{ "damage": 2, "to": "target" }], "text": "Ember Jolt deals 2 damage to any target." } }"""));
            duel.Lands(Duel.P0, mountains);
            int life = duel.Game.State.GetPlayer(Duel.P1).Life;
            bool cast = false;
            // Player 1 is a legal target only when it is affordable: otherwise the choice is cancelled.
            duel.Attacker.Targets = (_, request) =>
            {
                var player = request.Legal[0].Where(t => t.Player == Duel.P1).Take(1).ToList();
                return player.Count == 1 ? player : null;
            };
            duel.Attacker.Act = (_, legal) =>
            {
                if (!cast && Cast(jolt)(legal) is { } c)
                {
                    cast = true;
                    return c;
                }
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (duel.Game.State.GetPlayer(Duel.P1).Life, duel.Card(jolt).Zone);
        }

        var oneMountain = await Play(mountains: 1); // {R} plus {2} of tax is three mana: one Mountain is not enough
        Assert.Equal(20, oneMountain.Life);
        Assert.Equal(Zone.Hand, oneMountain.Spell); // the spell was not cast

        var paid = await Play(mountains: 3);
        Assert.Equal(18, paid.Life); // the spell was cast and dealt 2 damage
        Assert.Equal(Zone.Graveyard, paid.Spell);
    }

    // ------------------------------------------------------------------ the opponents' creatures block as the controller chooses

    [Fact]
    public async Task OpponentsCreaturesMustBlockAndTheControllerChoosesHowTheyBlock()
    {
        var duel = new Duel();
        var captain = duel.Add(Duel.P0, Make("Sway Captain", "Creature — Captain", "{1}{R}", "2/2", "{1}: Creatures your opponents control block this turn if able, and you choose how those creatures block.",
            """{"abilities":[{"cost":"{1}","effects":[{"opponentsBlockThisTurnYouChoose":true}],"text":"{1}: Creatures your opponents control block this turn if able, and you choose how those creatures block."}]}"""));
        var guard = duel.Add(Duel.P1, Make("Small Guard", "Creature — Guard", "{R}", "1/1", "", null));
        duel.Lands(Duel.P0, 1); // {1} for the ability
        bool activated = false;
        var declared = new List<BlockerDeclared>();
        duel.Game.EventRaised += e => { if (e is BlockerDeclared b) declared.Add(b); };
        duel.Attacker.Act = (view, legal) =>
        {
            if (!activated && view.Step == Step.PrecombatMain && Activate(captain)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        duel.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Attacker.Block = (_, request) => new[] { new BlockDeclaration(guard, captain) }; // the controller's choice: the guard blocks
        await duel.RunUntilTurn();

        Assert.NotNull(duel.Attacker.LastBlockRequest); // the block declaration was asked of player 0's seat
        Assert.Contains(guard, duel.Attacker.LastBlockRequest!.MustBlock); // the guard must block
        Assert.Null(duel.Defender.LastBlockRequest); // player 1 did not declare the blocks
        Assert.Contains(declared, b => b.Blocker == guard && b.Attacker == captain); // the resulting combat has the guard blocking
    }
}
