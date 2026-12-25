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
/// Vocabulary for a card that doubles all damage whoever controls its sources, an Aura that gives its enchanted land two mana of any colors, a creature put beneath
/// the top X cards of its owner's library, a spell that costs less for each creature it targets, each player revealing the top card of their library, a quantity
/// divided down, a batched trigger of an equipped creature's block that exiles one blocker and bans the name, and a draw replaced by two cards with a life cost while the hand is empty. Cards are invented and built from JSON scripts, and played in a small
/// two-player game.
/// </summary>
public class PerTargetAndRevealVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"per-target-reveal-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Ability(CardId source, int index) =>
        legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source && a.Index == index);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Mana(CardId land) =>
        legal => legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == land);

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

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static int HandSize(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Hand.Count;

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead.": a 2/2 creature of the
    /// card's controller deals 4 to the defending player.</summary>
    [Fact]
    public async Task ADoublerDoublesTheDamageOfACreatureItsControllerControls()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Mirror Warden", "Creature — Bear", "{2}{R}", "2/2", "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead.", """
            { "doublesAllDamage": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(16, Life(duel, Duel.P1));
    }

    /// <summary>The same doubler with an opponent's 3/3 attacking its controller: the 3 damage is doubled to 6, and the controller goes down to 14.</summary>
    [Fact]
    public async Task ADoublerDoublesTheDamageOfAnOpponentsCreatureDealtToItsController()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Mirror Warden", "Creature — Bear", "{2}{R}", "2/2", "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead.", """
            { "doublesAllDamage": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead." }] }
            """));
        var brute = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        // The defending player takes the turn after player 0's first, so its attack happens in turn 2.
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(brute) ? new[] { new AttackDeclaration(brute, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal(14, Life(duel, Duel.P0));
    }

    /// <summary>Two such cards, one under each player's control: the damage is doubled twice, so a 2/2 deals 8 and the defending player goes down to 12.</summary>
    [Fact]
    public async Task TwoDoublersMultiplyTheDamageByFour()
    {
        var duel = new Duel();
        var doubler = Make("Mirror Warden", "Creature — Bear", "{2}{R}", "2/2", "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead.", """
            { "doublesAllDamage": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "If a source would deal damage to a permanent or player, it deals double that damage to that permanent or player instead." }] }
            """);
        duel.Add(Duel.P0, doubler);
        duel.Add(Duel.P1, doubler);
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(12, Life(duel, Duel.P1));
    }

    /// <summary>"Enchant land": tapping the enchanted land adds its own red mana plus two mana of colors its controller chooses (asked twice), and tapping the other
    /// Mountain adds only its own mana.</summary>
    [Fact]
    public async Task AnEnchantedLandAddsItsOwnManaPlusTwoChosenColors()
    {
        var duel = new Duel();
        var enchanted = duel.Add(Duel.P0, GenericCards.Mountain);
        var plain = duel.Add(Duel.P0, GenericCards.Mountain);
        var aura = duel.Game.SetupPermanent(Duel.P0, Make("Tinted Grove", "Enchantment — Aura", "{1}{G}", null, "Enchant land\nWhenever enchanted land is tapped for mana, add two mana in any combination of colors.", """
            { "landManaBonus": "enchantedTwoAnyColors", "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "Whenever enchanted land is tapped for mana, add two mana in any combination of colors." }] }
            """), enchanted);
        var added = new List<ManaAdded>();
        duel.Game.EventRaised += e => { if (e is ManaAdded m) added.Add(m); };
        // Player 0 chooses Blue for the first extra mana and Black for the second.
        var asked = 0;
        duel.Attacker.Option = (_, _) => asked++ == 0 ? 1 : 2;
        // The mana after each tap: three from the enchanted land, then one more from the other Mountain.
        var step = 0;
        var counts = new List<int>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (step == 0 && Mana(enchanted)(legal) is { } first) { step = 1; return first; }
            if (step == 1 && Mana(plain)(legal) is { } second) { counts.Add(added.Count); step = 2; return second; }
            if (step == 2) { counts.Add(added.Count); step = 3; }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(2, asked);
        Assert.Equal(new[] { 3, 4 }, counts);
        Assert.Equal(new[] { ManaType.Blue, ManaType.Black }, added.Where(m => m.Source == aura).Select(m => m.Type));
        Assert.Equal(ManaType.Red, added.First(m => m.Source == enchanted).Type);
    }

    /// <summary>"Put target creature into its owner's library just beneath the top X cards of that library, where X is the number of Forests you control.": the
    /// position is the Forest count plus one, so with no Forests the creature is on top, and past the end of the library it goes to the bottom.</summary>
    [Theory]
    [InlineData(0, 0)] // no Forests: the creature is on top
    [InlineData(2, 2)] // two Forests: beneath the top two cards
    [InlineData(5, 3)] // more than the library holds: the bottom of the three-card library plus the creature
    public async Task ACreaturePutBeneathTheTopXCardsOfItsOwnersLibrary(int forests, int expectedIndex)
    {
        var duel = new Duel(Enumerable.Range(0, 3).Select(_ => Bear("Library Bear")));
        var bear = duel.Add(Duel.P0, Bear("Tucked Bear"));
        for (int i = 0; i < forests; i++) duel.Add(Duel.P0, GenericCards.Forest);
        var spell = duel.InHand(Duel.P0, Make("Tuck Away", "Sorcery", "{0}", null, "Put target creature into its owner's library just beneath the top X cards of that library, where X is the number of Forests you control.", """
            { "spell": { "targets": ["creature"], "effects": [{ "toLibrary": "target", "position": { "sum": [{ "count": { "subtype": "Forest", "controller": "you" } }, 1] } }], "text": "Put target creature into its owner's library just beneath the top X cards of that library, where X is the number of Forests you control." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        Assert.Equal(Zone.Library, duel.Card(bear).Zone);
        Assert.Equal(expectedIndex, library.IndexOf(bear));
    }

    /// <summary>"This spell costs {1} less to cast for each creature it targets": an instant {2}{B} with one creature target costs {1}{B}, so two lands pay for it.</summary>
    [Fact]
    public async Task AnInstantCostsOneLessForACreatureTarget()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tally Stone", "Artifact", "{1}", null, "Instant and sorcery spells you cast cost {1} less to cast for each creature they target.", """
            { "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1, "perTarget": { "types": ["creature"] } }, "text": "Instant and sorcery spells you cast cost {1} less to cast for each creature they target." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var target = duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, Make("Pale Rebuke", "Instant", "{2}{B}", null, "Exile target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "exile": "target" }], "text": "Exile target creature." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(target).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(spell).Zone);
    }

    /// <summary>The same spell with two different creature targets costs {2} less, so {2}{B} comes down to {B}: a single Swamp pays for it.</summary>
    [Fact]
    public async Task AnInstantCostsTwoLessForTwoDifferentCreatureTargets()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tally Stone", "Artifact", "{1}", null, "Instant and sorcery spells you cast cost {1} less to cast for each creature they target.", """
            { "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1, "perTarget": { "types": ["creature"] } }, "text": "Instant and sorcery spells you cast cost {1} less to cast for each creature they target." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Swamp);
        var first = duel.Add(Duel.P1, Bear("Guard One"));
        var second = duel.Add(Duel.P1, Bear("Guard Two"));
        var spell = duel.InHand(Duel.P0, Make("Pale Rebuke", "Instant", "{2}{B}", null, "Exile each of two target creatures.", """
            { "spell": { "targets": ["creature", "creature"], "effects": [{ "exile": "eachTarget" }], "text": "Exile each of two target creatures." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Exile, Zone.Exile, Zone.Graveyard), (duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(spell).Zone));
    }

    /// <summary>The reduction is only for generic mana: {1}{B} with two creature targets still needs a black source, so a Mountain alone can't pay for it.</summary>
    [Fact]
    public async Task ThePerTargetReductionNeverGoesBelowTheColoredMana()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tally Stone", "Artifact", "{1}", null, "Instant and sorcery spells you cast cost {1} less to cast for each creature they target.", """
            { "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1, "perTarget": { "types": ["creature"] } }, "text": "Instant and sorcery spells you cast cost {1} less to cast for each creature they target." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Mountain);
        var first = duel.Add(Duel.P1, Bear("Guard One"));
        var second = duel.Add(Duel.P1, Bear("Guard Two"));
        var spell = duel.InHand(Duel.P0, Make("Pale Rebuke", "Instant", "{1}{B}", null, "Exile each of two target creatures.", """
            { "spell": { "targets": ["creature", "creature"], "effects": [{ "exile": "eachTarget" }], "text": "Exile each of two target creatures." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Battlefield, Zone.Hand), (duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(spell).Zone));
    }

    /// <summary>The reduction counts creature targets only: an instant {2}{B} aimed at a card in a graveyard costs full price, and two lands don't pay for it.</summary>
    [Fact]
    public async Task ThePerTargetReductionDoesNotApplyToANonCreatureTarget()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tally Stone", "Artifact", "{1}", null, "Instant and sorcery spells you cast cost {1} less to cast for each creature they target.", """
            { "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1, "perTarget": { "types": ["creature"] } }, "text": "Instant and sorcery spells you cast cost {1} less to cast for each creature they target." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var card = PutInGraveyard(duel, Duel.P1, Make("Lost Note", "Sorcery", "{0}", null, "Draw a card.", """
            { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
            """));
        var spell = duel.InHand(Duel.P0, Make("Quiet Rebuke", "Instant", "{2}{B}", null, "Exile target card from a graveyard.", """
            { "spell": { "targets": ["graveyardCard"], "effects": [{ "exile": "target" }], "text": "Exile target card from a graveyard." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Hand), (duel.Card(card).Zone, duel.Card(spell).Zone));
    }

    /// <summary>"Mass Note" costs {R} plus {1} for each target after the first. With the reducer (one less for each creature it targets), three creatures can be
    /// targeted with one Mountain.</summary>
    [Fact]
    public async Task ThreeCreatureTargetsCostOneLessEachWithTheReducer()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tally Stone", "Artifact", "{1}", null, "Instant and sorcery spells you cast cost {1} less to cast for each creature they target.", """
            { "abilities": [{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1, "perTarget": { "types": ["creature"] } }, "text": "Instant and sorcery spells you cast cost {1} less to cast for each creature they target." }] }
            """));
        duel.Lands(Duel.P0, 1);
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, Make("Mass Note", "Sorcery", "{R}", null, "Choose any number of target creatures. This spell costs {1} more for each target after the first. You gain 1 life.", """
            { "extraTargetCost": "{1}", "spell": { "targets": [{ "kind": "creature", "anyNumber": true }], "effects": [{ "gainLife": 1 }] } }
            """));
        var chosen = 0;
        duel.Attacker.Targets = (_, request) =>
        {
            var targets = request.LegalAt(0).Take(3).ToList();
            chosen = targets.Count;
            return targets;
        };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(3, chosen);
        Assert.Equal(Zone.Graveyard, duel.Card(spell).Zone);
    }

    /// <summary>The same spell without the reducer: a second target costs another {1} that the single Mountain can't pay, so the choice is refused.</summary>
    [Fact]
    public async Task WithoutTheReducerTheSecondTargetCantBePaidFor()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, Make("Mass Note", "Sorcery", "{R}", null, "Choose any number of target creatures. This spell costs {1} more for each target after the first. You gain 1 life.", """
            { "extraTargetCost": "{1}", "spell": { "targets": [{ "kind": "creature", "anyNumber": true }], "effects": [{ "gainLife": 1 }] } }
            """));
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Take(2).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
        Assert.Equal(Zone.Hand, duel.Card(spell).Zone);
    }

    /// <summary>"Each player reveals the top card of their library. You may put the revealed cards into their owners' graveyards. If you don't, each player draws a
    /// card.": accepted, both revealed cards go to graveyards and nobody draws; declined, each player draws the card revealed.</summary>
    [Theory]
    [InlineData(true)] // accepted: both revealed cards go to their owners' graveyards
    [InlineData(false)] // declined: each player draws the card revealed from their library
    public async Task EachPlayerRevealsTheTopCardAndTheyGoToGraveyardsOrAreDrawn(bool putInGraveyards)
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Open Ledger", "Sorcery", "{0}", null, "Each player reveals the top card of their library. You may put the revealed cards into their owners' graveyards. If you don't, each player draws a card.", """
            { "spell": { "effects": [{ "eachRevealsTopGraveyardOrDraw": true }], "text": "Each player reveals the top card of their library. You may put the revealed cards into their owners' graveyards. If you don't, each player draws a card." } }
            """));
        var revealed = new List<CardId>();
        duel.Game.EventRaised += e => { if (e is CardsRevealed r) revealed.AddRange(r.Cards); };
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.YesNo = (_, _) => putInGraveyards;

        await duel.RunUntilTurn();

        var zone = putInGraveyards ? Zone.Graveyard : Zone.Hand;
        Assert.Equal(2, revealed.Count);
        Assert.All(revealed, id => Assert.Equal(zone, duel.Card(id).Zone));
        Assert.Equal(putInGraveyards ? 0 : 1, HandSize(duel, Duel.P0));
        Assert.Equal(putInGraveyards ? 0 : 1, HandSize(duel, Duel.P1));
    }

    /// <summary>"You gain life equal to half the number of Bears you control, rounded down.": with five Bears the divided quantity is 2, with four it is 2, and with
    /// one it is 0.</summary>
    [Theory]
    [InlineData(5, 2)]
    [InlineData(4, 2)]
    [InlineData(1, 0)]
    public async Task HalfTheBearsRoundedDownIsTheLifeGained(int bears, int gained)
    {
        var duel = new Duel();
        for (int i = 0; i < bears; i++) duel.Add(Duel.P0, Bear("Chorus Bear"));
        var spell = duel.InHand(Duel.P0, Make("Chorus Note", "Sorcery", "{0}", null, "You gain life equal to half the number of Bears you control, rounded down.", """
            { "spell": { "effects": [{ "gainLife": { "dividedDown": { "count": { "subtype": "Bear", "controller": "you" } }, "by": 2 } }], "text": "You gain life equal to half the number of Bears you control, rounded down." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(20 + gained, Life(duel, Duel.P0));
    }

    /// <summary>"Remove all counters from this creature: Take an extra turn for each five counters removed this way.": with eleven +1/+1 counters, two extra turns
    /// follow the current one.</summary>
    [Fact]
    public async Task ElevenCountersGiveTwoExtraTurns()
    {
        var duel = new Duel();
        var titan = duel.Add(Duel.P0, Make("Counter Titan", "Creature — Giant", "{3}", "2/2", "Remove all counters from this creature: Take an extra turn for each five counters removed this way.", """
            { "abilities": [{ "cost": "removeCounters:all", "effects": [{ "repeat": { "dividedDown": "X", "by": 5 }, "effects": [{ "extraTurn": true }] }], "text": "Remove all counters from this creature: Take an extra turn for each five counters removed this way." }] }
            """));
        duel.Card(titan).Counters[CounterKind.PlusOnePlusOne] = 11;
        var turns = new List<TurnBegan>();
        duel.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t); };
        duel.Attacker.Act = Steps(Ability(titan, 0));

        await duel.RunUntilTurn(4);

        // Turn 1 is player 0's, then two extra turns for player 0, then player 1's turn.
        Assert.Equal(new[] { Duel.P0, Duel.P0, Duel.P0, Duel.P1 }, turns.Select(t => t.ActivePlayer));
    }

    /// <summary>"Whenever equipped creature blocks or becomes blocked by one or more creatures, choose one of those creatures and exile it. You can't cast spells with
    /// that name." Blocked by two creatures: the trigger happens once, exiles only the chosen one, and the opponent can't cast a card with its name but can cast another.</summary>
    [Fact]
    public async Task ABatchedBlockTriggerExilesOneBlockerAndBansItsName()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        var equipment = duel.Game.SetupPermanent(Duel.P0, Make("Sealing Blade", "Artifact — Equipment", "{1}", null, "Whenever equipped creature blocks or becomes blocked by one or more creatures, choose one of those creatures and exile it. Your opponents can't cast spells with that name.", """
            { "opponentsCantCastExiledName": true, "abilities": [{ "trigger": "equippedBlocksOrBlocked", "batched": true, "effects": [{ "choose": { "types": ["creature"] }, "among": "batch", "optional": true }, { "exile": "chosen", "linked": true }], "text": "Whenever equipped creature blocks or becomes blocked by one or more creatures, choose one of those creatures and exile it. Your opponents can't cast spells with that name." }] }
            """), bear);
        var ox = duel.Add(Duel.P1, Bear("Guard Ox", "1/4"));
        var hen = duel.Add(Duel.P1, Bear("Guard Hen", "1/4"));
        var banned = duel.InHand(Duel.P1, Make("Guard Ox", "Instant", "{0}", null, "Draw a card.", """
            { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
            """));
        var other = duel.InHand(Duel.P1, Make("Quiet Draw", "Instant", "{0}", null, "Draw a card.", """
            { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
            """));
        var chooses = 0;
        duel.Attacker.Choose = (_, request) =>
        {
            chooses++;
            return request.Options.Where(o => o.Name == "Guard Ox").Select(o => o.Id).ToList();
        };
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(ox, bear), new BlockDeclaration(hen, bear) };
        // Only once the blocker is exiled: the banned card is never offered, and the other card is cast.
        var offeredBanned = false;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Card(ox).Zone != Zone.Exile) return PassPriority.Instance;
            offeredBanned |= legal.OfType<CastSpell>().Any(c => c.Card == banned);
            return Cast(other)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(1, chooses);
        Assert.Equal((Zone.Exile, Zone.Battlefield), (duel.Card(ox).Zone, duel.Card(hen).Zone));
        Assert.False(offeredBanned);
        Assert.Equal((Zone.Hand, Zone.Graveyard), (duel.Card(banned).Zone, duel.Card(other).Zone));
    }

    /// <summary>"If you would draw a card while you have no cards in hand, instead you draw two cards and you lose 1 life." With an empty hand the draw of a spell
    /// gives two cards and costs 1 life; with a card in hand it gives one card and no life is lost. The permanent is set up before the game, so the life is
    /// compared around the draw under test only.</summary>
    [Theory]
    [InlineData(false, 1)] // empty hand: two cards, and 1 life lost
    [InlineData(true, 0)] // a card in hand: one card, and no life lost
    public async Task ADrawWithAnEmptyHandDrawsTwoAndLosesLife(bool cardInHand, int lost)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Greedy Ledger", "Enchantment", "{1}{U}", null, "If you would draw a card while you have no cards in hand, instead you draw two cards and you lose 1 life.", """
            { "drawTwoInstead": { "not": { "atLeast": "handSize", "value": 1 } }, "drawTwoInsteadLoseLife": 1, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "If you would draw a card while you have no cards in hand, instead you draw two cards and you lose 1 life." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Quiet Read", "Sorcery", "{0}", null, "Draw a card.", """
            { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
            """));
        if (cardInHand) duel.InHand(Duel.P0, Bear("Spare Bear"));
        var before = 0;
        var cast = false;
        duel.Attacker.Act = (_, legal) =>
        {
            // The life before the draw is read as the spell is cast, so the draw under test is the only change.
            if (!cast && Cast(spell)(legal) is { } action) { cast = true; before = Life(duel, Duel.P0); return action; }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(before - lost, Life(duel, Duel.P0));
        Assert.Equal(2, HandSize(duel, Duel.P0));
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

    /// <summary>"Cards exiled with this" still finds them once this was sacrificed to pay for the ability that asks (rule 607.2a).</summary>
    [Theory]
    [InlineData("sacrifice", 23)]
    [InlineData("{0}", 23)]
    public async Task CardsExiledWithACreatureAreFoundAfterItIsSacrificed(string cost, int life)
    {
        var duel = new Duel();
        var keeper = duel.InHand(Duel.P0, Make("Archive Keeper", "Creature — Wizard", "{0}", "2/2", "When this creature enters, exile the top card of your library.\nPay: If all cards exiled with this creature share a card type, you gain 3 life.", $$"""
            { "abilities": [
              { "trigger": "enters", "effects": [{ "exileTop": 1, "who": "you", "linked": true }], "text": "When this creature enters, exile the top card of your library." },
              { "cost": "{{cost}}", "oncePerTurn": true, "effects": [{ "if": "cardsExiledWithThisShareType", "then": [{ "gainLife": 3 }] }], "text": "Pay: If all cards exiled with this creature share a card type, you gain 3 life." }] }
            """));
        // The enters trigger resolves first: the ability is activated with an empty stack.
        duel.Attacker.Act = Steps(Cast(keeper), legal => duel.Game.State.Stack.Count > 0 ? null : Ability(keeper, 1)(legal));

        await duel.RunUntilTurn();

        Assert.Equal(cost == "sacrifice" ? Zone.Graveyard : Zone.Battlefield, duel.Card(keeper).Zone);
        Assert.Equal(life, duel.Game.State.GetPlayer(Duel.P0).Life);
    }
}
