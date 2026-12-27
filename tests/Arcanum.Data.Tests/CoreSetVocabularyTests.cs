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
/// Vocabulary for name-based reveals, forced free casts, cast and attack restrictions, damage counted by an effect, damage prevention that is
/// dealt elsewhere, control scrambling, skipped combat phases, regeneration, namesakes, exile from the graveyard for stats, combat damage from
/// a graveyard, paid X costs and auras that return to a chosen creature. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class CoreSetVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"core-set-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["colors"] = new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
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

        public Duel()
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = 0 }, new[]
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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    private static CardDefinition Bolt(int damage = 3, string name = "Plain Spark") => Make(name, "Instant", "{0}", null, $"This spell deals {damage} damage to any target.", $$"""
        { "spell": { "targets": ["any"], "effects": [{ "damage": {{damage}}, "to": "target" }], "text": "This spell deals {{damage}} damage to any target." } }
        """);

    private static CardDefinition Gain(string name) => Make(name, "Sorcery", "{0}", null, "You gain 1 life.", """
        { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
        """);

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

    private static void AimAt(Duel duel, params CardId[] cards) => duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) =>
        cards.Select(c => request.LegalAt(i).FirstOrDefault(t => t.Card == c)).FirstOrDefault(t => t.Card is not null) is { Card: not null } hit ? hit : request.LegalAt(i).First()).ToList();

    /// <summary>Each player names a card; the top card goes to hand only for the player who named it.</summary>
    [Fact]
    public async Task EachPlayerNamesACardAndRevealsTheTopOfTheirLibrary()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Plain Bear"));
        var gamble = duel.InHand(Duel.P0, Make("Name Gamble", "Sorcery", "{0}", null, "Each player names a card, then reveals the top card of their library. A player who revealed the named card puts it into their hand. Each other player puts the revealed card on the bottom of their library.", """
            { "spell": { "effects": [{ "eachNamesThenRevealsTop": "everyone" }], "text": "Each player names a card, then reveals the top card of their library. A player who revealed the named card puts it into their hand. Each other player puts the revealed card on the bottom of their library." } }
            """));
        var revealed = new Dictionary<PlayerId, CardId>();
        duel.Game.EventRaised += e => { if (e is CardsRevealed reveal) revealed[reveal.Player] = reveal.Cards[0]; };
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Forest");
        duel.Defender.Option = (_, request) => request.Options.ToList().IndexOf("Plain Bear");
        duel.Attacker.Act = Steps(Cast(gamble));

        await duel.RunUntilTurn();

        var library = duel.Game.State.GetPlayer(Duel.P1).Library;
        Assert.Equal((Zone.Hand, Zone.Library, true), (duel.Card(revealed[Duel.P0]).Zone, duel.Card(revealed[Duel.P1]).Zone, library.Last() == revealed[Duel.P1]));
    }

    /// <summary>The triggered player's random card: a land enters the battlefield under their control.</summary>
    [Fact]
    public async Task EachUpkeepPutsALandFromTheTriggeredPlayersHandOntoTheBattlefield()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Shore Crier", "Enchantment", "{0}", null, "At the beginning of each upkeep, the active player reveals a random card from their hand. If it's a land card, put it onto the battlefield. Otherwise, they may cast it without paying its mana cost if able.", """
            { "abilities": [{ "trigger": "eachUpkeep", "effects": [{ "revealRandomPutLandOrCastFree": "triggeredPlayer" }], "text": "At the beginning of each upkeep, the active player reveals a random card from their hand. If it's a land card, put it onto the battlefield. Otherwise, they may cast it without paying its mana cost if able." }] }
            """));
        var land = duel.InHand(Duel.P1, GenericCards.Forest);

        await duel.RunUntilTurn(3);

        Assert.Equal((Zone.Battlefield, Duel.P1), (duel.Card(land).Zone, duel.Card(land).Controller));
    }

    /// <summary>The triggered player's random card: a creature card in hand is cast without paying its mana cost.</summary>
    [Fact]
    public async Task EachUpkeepCastsACreatureFromTheTriggeredPlayersHandWithoutPayingItsCost()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Shore Crier", "Enchantment", "{0}", null, "At the beginning of each upkeep, the active player reveals a random card from their hand. If it's a land card, put it onto the battlefield. Otherwise, they may cast it without paying its mana cost if able.", """
            { "abilities": [{ "trigger": "eachUpkeep", "effects": [{ "revealRandomPutLandOrCastFree": "triggeredPlayer" }], "text": "At the beginning of each upkeep, the active player reveals a random card from their hand. If it's a land card, put it onto the battlefield. Otherwise, they may cast it without paying its mana cost if able." }] }
            """));
        var creature = duel.InHand(Duel.P1, Bear("Free Bear", "2/2", "{3}"));

        await duel.RunUntilTurn(3);

        Assert.Equal((Zone.Battlefield, Duel.P1), (duel.Card(creature).Zone, duel.Card(creature).Controller));
    }

    /// <summary>A player who cast a spell this turn can't attack; the card is the one the opponent has.</summary>
    [Theory]
    [InlineData(true, 20)] // the defender cast a spell this turn: the attack is forbidden
    [InlineData(false, 18)] // no spell cast: the attack goes through
    public async Task AnOpponentWhoCastASpellThisTurnCantAttackYou(bool cast, int life)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Silent Warden", "Enchantment", "{0}", null, "Each opponent who cast a spell this turn can't attack with creatures.", """{ "opponentsWhoCastCantAttack": true }"""));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        var gain = duel.InHand(Duel.P1, Gain("Quiet Gain"));
        if (cast) duel.Defender.Act = Steps(Cast(gain));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal(life, Life(duel, Duel.P0));
    }

    /// <summary>A player who attacked this turn can't cast spells afterwards, here in the second main phase.</summary>
    [Theory]
    [InlineData(true, Zone.Hand)] // the attacker's opponent has the card: the spell stays in hand
    [InlineData(false, Zone.Graveyard)] // no such card: the spell is cast after combat
    public async Task AnOpponentWhoAttackedThisTurnCantCastSpells(bool rule, Zone zone)
    {
        var duel = new Duel();
        if (rule) duel.Add(Duel.P0, Make("Hushed Vow", "Enchantment", "{0}", null, "Each opponent who attacked with a creature this turn can't cast spells.", """{ "opponentsWhoAttackedCantCast": true }"""));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        var gain = duel.InHand(Duel.P1, Gain("Quiet Gain"));
        duel.Defender.Act = (_, legal) => duel.Game.State.GetPlayer(Duel.P1).AttackedThisTurn ? Cast(gain)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal((zone, 18), (duel.Card(gain).Zone, Life(duel, Duel.P0)));
    }

    /// <summary>The damage the effect just dealt is counted for the life gained after it.</summary>
    [Fact]
    public async Task YouGainLifeEqualToTheDamageThatEffectJustDealt()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        var strike = duel.InHand(Duel.P0, Make("Marrow Tithe", "Sorcery", "{0}", null, "Marrow Tithe deals 3 damage to target creature. You gain life equal to the damage dealt this way.", """
            { "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }, { "gainLife": "damageDealtThisWay" }], "text": "Marrow Tithe deals 3 damage to target creature. You gain life equal to the damage dealt this way." } }
            """));
        AimAt(duel, bear);
        duel.Attacker.Act = Steps(Cast(strike));

        await duel.RunUntilTurn();

        Assert.Equal((23, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(bear).Zone));
    }

    /// <summary>Damage prevented for you is dealt to the target of the ability instead.</summary>
    [Fact]
    public async Task PreventedDamageIsDealtToTheTargetInstead()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var totem = duel.Add(Duel.P0, Make("Mirror Totem", "Artifact", "{0}", null, "{1}: Prevent the next 2 damage that would be dealt to you this turn. Damage prevented this way is dealt to target player or planeswalker instead.", """
            { "abilities": [{ "cost": "{1}", "targets": ["playerOrPlaneswalker"], "effects": [{ "preventDamage": true, "to": "you", "next": 2, "immediately": true, "whenPrevented": [{ "damage": "triggerAmount", "to": "target" }] }], "text": "{1}: Prevent the next 2 damage that would be dealt to you this turn. Damage prevented this way is dealt to target player or planeswalker instead." }] }
            """));
        var bolt = duel.InHand(Duel.P1, Bolt());
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? Activate(totem)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P0)).ToList();
        duel.Defender.Act = Steps(Cast(bolt));

        await duel.RunUntilTurn(3);

        Assert.Equal((19, 18), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>Every nonland permanent gets a random controller and is untapped; lands keep their controllers.</summary>
    [Fact]
    public async Task ScrambleControlGivesNonlandPermanentsRandomControllersAndUntapsThem()
    {
        var duel = new Duel();
        var ours = duel.Add(Duel.P0, Bear("Plain Bear"));
        var theirs = duel.Add(Duel.P1, Bear("Marsh Bear"));
        var ourLand = duel.Add(Duel.P0, GenericCards.Mountain);
        var theirLand = duel.Add(Duel.P1, GenericCards.Mountain);
        var scramble = duel.InHand(Duel.P0, Make("Mixed Signals", "Sorcery", "{0}", null, "For each nonland permanent, its controller is chosen at random, then untap those permanents.", """
            { "spell": { "effects": [{ "scrambleControl": { "not": ["land"] } }], "text": "For each nonland permanent, its controller is chosen at random, then untap those permanents." } }
            """));
        AttackWith(duel, ours);
        duel.Attacker.Act = (_, legal) => duel.Game.State.GetPlayer(Duel.P0).AttackedThisTurn ? Cast(scramble)(legal) ?? PassPriority.Instance : PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, false, Zone.Battlefield, false, Duel.P0, Duel.P1),
            (duel.Card(ours).Zone, duel.Card(ours).Tapped, duel.Card(theirs).Zone, duel.Card(theirs).Tapped, duel.Card(ourLand).Controller, duel.Card(theirLand).Controller));
    }

    /// <summary>The target opponent skips the combat phase of their next turn only.</summary>
    [Fact]
    public async Task TheTargetOpponentSkipsOnlyTheCombatPhaseOfTheirNextTurn()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        var lull = duel.InHand(Duel.P0, Make("Lull Charm", "Sorcery", "{0}", null, "Target opponent skips their next combat phase.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "skipNextCombatPhase": "target" }], "text": "Target opponent skips their next combat phase." } }
            """));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(Cast(lull));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(5);

        // Turn 2 has no combat; the attack of turn 4 deals 2.
        Assert.Equal(18, Life(duel, Duel.P0));
    }

    /// <summary>A creature damaged by the spell can't be regenerated when the spell says so.</summary>
    [Theory]
    [InlineData(true, Zone.Graveyard)] // the regeneration shield is not allowed: the creature dies
    [InlineData(false, Zone.Battlefield)] // no restriction: the shield replaces the destruction
    public async Task ACreatureDamagedThisWayCantBeRegeneratedWhenTheSpellSaysSo(bool restricted, Zone zone)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P0, Make("Shield Bear", "Creature — Bear", "{1}", "2/2", "{1}: Regenerate this creature.", """
            { "abilities": [{ "cost": "{1}", "effects": [{ "regenerate": "self" }], "text": "{1}: Regenerate this creature." }] }
            """));
        var effects = restricted
            ? """{ "damage": 3, "to": "target" }, { "cantBeRegeneratedThisTurn": { "damagedThisWay": { "types": ["creature"] } } }"""
            : """{ "damage": 3, "to": "target" }""";
        var burn = duel.InHand(Duel.P0, Make("Quiet Burn", "Sorcery", "{0}", null, "This spell deals 3 damage to target creature.", $$"""
            { "spell": { "targets": ["creature"], "effects": [{{effects}}], "text": "This spell deals 3 damage to target creature." } }
            """));
        AimAt(duel, bear);
        duel.Attacker.Act = Steps(Activate(bear), Cast(burn));

        await duel.RunUntilTurn();

        Assert.Equal(zone, duel.Card(bear).Zone);
        if (!restricted) Assert.True(duel.Card(bear).Tapped); // regeneration taps the creature
    }

    /// <summary>One search for namesakes: up to one more card with the name for each permanent of yours that has it.</summary>
    [Fact]
    public async Task SearchNamesakesPutsOneMoreCardWithTheNameForEachPermanentThatHasIt()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Twin Bear"));
        duel.Add(Duel.P0, Bear("Twin Bear"));
        duel.Game.SetupInLibrary(Duel.P0, Bear("Twin Bear"));
        duel.Game.SetupInLibrary(Duel.P0, Bear("Twin Bear"));
        var search = duel.InHand(Duel.P0, Make("Kin Search", "Sorcery", "{0}", null, "Search your library for a creature card with the same name as each creature you control, put up to one of each onto the battlefield.", """
            { "spell": { "effects": [{ "searchNamesakesOfYours": { "types": ["creature"] }, "card": { "types": ["creature"] } }], "text": "Search your library for a creature card with the same name as each creature you control, put up to one of each onto the battlefield." } }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(search));

        await duel.RunUntilTurn();

        var twins = duel.Game.State.Battlefield.Count(id => duel.Card(id).Name == "Twin Bear" && duel.Card(id).Controller == Duel.P0);
        Assert.Equal(4, twins);
    }

    /// <summary>Damage to you is prevented on your turn only.</summary>
    [Fact]
    public async Task DamageToYouIsPreventedOnlyDuringYourTurn()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Tide Ward", "Enchantment", "{0}", null, "Prevent all damage that would be dealt to you during your turn.", """{ "preventDamageToYou": { "amount": "all", "while": "yourTurn" } }"""));
        var spark = duel.InHand(Duel.P1, Bolt());
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P0)).ToList();
        duel.Defender.Act = (_, legal) => duel.Game.State.ActivePlayer == Duel.P0 ? Cast(spark)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        // The spell on player 0's turn is prevented; the attack on player 1's turn deals 2.
        Assert.Equal(18, Life(duel, Duel.P0));
    }

    /// <summary>The power and toughness come from the creature cards exiled as it entered.</summary>
    [Fact]
    public async Task ItExilesAnyNumberOfCreatureCardsFromYourGraveyardAsItEnters()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var first = PutInGraveyard(duel, Duel.P0, Bear("Dusty Bear"));
        var second = PutInGraveyard(duel, Duel.P0, Bear("Dusty Bear"));
        var golem = duel.InHand(Duel.P0, Make("Marrow Golem", "Creature — Golem", "{2}", "0/0", "As this creature enters, you may exile any number of creature cards from your graveyard. This creature's power is the total power of the cards exiled this way, and its toughness is their total toughness.", """
            { "asEntersExileFromGraveyard": { "filter": { "types": ["creature"] }, "anyNumber": true }, "powerFrom": "powerExiledWithSource", "toughnessFrom": "toughnessExiledWithSource" }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(golem));

        await duel.RunUntilTurn();

        Assert.Equal((4, 4, Zone.Exile, Zone.Exile), (duel.Card(golem).Power, duel.Card(golem).Toughness, duel.Card(first).Zone, duel.Card(second).Zone));
    }

    /// <summary>Two creatures dealing combat damage to you together trigger the ability once.</summary>
    [Fact]
    public async Task CombatDamageFromSeveralCreaturesTriggersOnceFromYourGraveyard()
    {
        var duel = new Duel();
        PutInGraveyard(duel, Duel.P0, Make("Grave Watcher", "Creature — Spirit", "{1}", "1/1", "Whenever combat damage is dealt to you or a planeswalker you control, you gain 1 life.", """
            { "abilities": [{ "trigger": "combatDamageToYouOrPlaneswalker", "fromGraveyard": true, "effects": [{ "gainLife": 1 }], "text": "Whenever combat damage is dealt to you or a planeswalker you control, you gain 1 life." }] }
            """));
        var first = duel.Add(Duel.P1, Bear("Ash Bear"));
        var second = duel.Add(Duel.P1, Bear("Marsh Bear"));
        duel.Defender.Attack = (_, _, defenders) => new[] { new AttackDeclaration(first, defenders[0]), new AttackDeclaration(second, defenders[0]) };

        await duel.RunUntilTurn(3);

        // Four damage once, and one life gained once.
        Assert.Equal(17, Life(duel, Duel.P0));
    }

    /// <summary>The X paid is at most the mana left after the other costs.</summary>
    [Fact]
    public async Task PayingXAndRedAtMostThreeWithFourMountains()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var ember = duel.InHand(Duel.P0, Make("Ember Ritual", "Sorcery", "{0}", null, "You may pay {X}{R}. If you do, this spell deals X damage to any target.", """
            { "spell": { "targets": ["any"], "effects": [{ "mayPayX": "Pay {X}{R}?", "plus": "{R}", "effects": [{ "damage": "X", "to": "target" }] }], "text": "You may pay {X}{R}. If you do, this spell deals X damage to any target." } }
            """));
        int maxX = -1;
        duel.Attacker.Number = (_, request) => { maxX = request.Max; return request.Max; };
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(Cast(ember));

        await duel.RunUntilTurn();

        Assert.Equal((3, 17), (maxX, Life(duel, Duel.P1)));
    }

    /// <summary>When the enchanted creature of the triggered player dies, that player chooses an opponent's creature for the Aura to return to.</summary>
    [Fact]
    public async Task TheAuraReturnsToACreatureChosenByTheTriggeredPlayer()
    {
        var duel = new Duel();
        var doomed = duel.Add(Duel.P1, Bear("Marsh Bear"));
        var chosen = duel.Add(Duel.P0, Bear("Ash Bear"));
        var tether = duel.Game.SetupPermanent(Duel.P0, Make("Grave Tether", "Enchantment — Aura", "{1}", null, "Enchant creature\nWhen enchanted creature dies, return this Aura to the battlefield attached to a creature an opponent of that creature's controller controls. That player chooses which one.", """
            { "abilities": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "any", "attachedToSource": true }, "targets": [{ "kind": "creature", "controller": "any", "opponentOfTriggeredPlayer": true, "text": "creature an opponent of the triggered player controls" }], "targetsChosenByTriggeredPlayer": true, "effects": [{ "reanimate": "self", "attachTo": "target" }], "text": "When enchanted creature dies, return this Aura to the battlefield attached to a creature an opponent of that creature's controller controls. That player chooses which one." }] }
            """, "Enchant"), attachTo: doomed);
        var spark = duel.InHand(Duel.P0, Bolt());
        AimAt(duel, doomed);
        duel.Attacker.Act = Steps(Cast(spark));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == chosen)).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, true, Duel.P0), (duel.Card(tether).Zone, duel.Card(tether).AttachedTo == chosen, duel.Card(tether).Controller));
    }
}
