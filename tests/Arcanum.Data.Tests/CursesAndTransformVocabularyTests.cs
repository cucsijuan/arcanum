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
/// Vocabulary for Auras that enchant players (their upkeep, their creatures, damage to them, copying their spells, searching for more of
/// them), creatures that transform by what was cast last turn and one that forbids it, creatures that enter as copies of another, damage
/// replaced by milling or by losing one counter, costs paid with an exiled card's own mana cost, a chosen name nobody can cast, protection
/// from creatures of a kind and of a player from a color, a creature that shuffles itself away and is found again, and more. Cards are built
/// from JSON scripts and played in a small two-player game.
/// </summary>
public class CursesAndTransformVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"curses-transform-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>A double-faced creature: both faces 1/1 and 3/3 with these rules texts.</summary>
    private static CardDefinition MakeDouble(string front, string frontType, string frontText, string back, string backType, string backText, string script)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = front, ["mana_cost"] = "{0}", ["type_line"] = frontType, ["oracle_text"] = frontText, ["power"] = "1", ["toughness"] = "1" },
            new Dictionary<string, object?> { ["name"] = back, ["mana_cost"] = "", ["type_line"] = backType, ["oracle_text"] = backText, ["power"] = backType.Contains("Creature") ? "3" : null, ["toughness"] = backType.Contains("Creature") ? "3" : null },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"curses-transform-{_next++}", ["name"] = $"{front} // {back}", ["layout"] = "transform", ["type_line"] = $"{frontType} // {backType}", ["oracle_text"] = "", ["card_faces"] = faces,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>Takes each step once, in order, when it is legal and the stack is empty; otherwise passes.</summary>
    private static void Play(Duel duel, params Func<IReadOnlyList<PlayerAction>, PlayerAction?>[] steps)
    {
        int next = 0;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || next >= steps.Length || duel.Game.State.ActivePlayer != Duel.P0) return PassPriority.Instance;
            if (steps[next](legal) is not { } action) return PassPriority.Instance;
            next++;
            return action;
        };
        // An Aura that enchants a player goes on the other player.
        var first = duel.Attacker.Targets;
        duel.Attacker.Targets = (view, request) => request.Specs.Count == 1 && request.LegalAt(0).Any(t => t.Player == Duel.P1)
            ? new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P1) } : first(view, request);
    }

    private static CardDefinition Creature(string name, string type, string pt, string text = "", string? script = null, params string[] keywords) =>
        Make(name, $"Creature — {type}", "{0}", pt, text, script, keywords);

    private static CardDefinition Hex(string name, string text, string script) => Make(name, "Enchantment — Aura Curse", "{0}", null, "Enchant player\n" + text, script);

    private static readonly IReadOnlyList<AttackDeclaration> NoAttack = Array.Empty<AttackDeclaration>();

    /// <summary>Player 0's creatures named here attack player 1 on player 0's first turn.</summary>
    private static void AttackWith(Duel duel, params CardId[] attackers) =>
        duel.Attacker.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 1 ? attackers.Where(possible.Contains).Select(a => new AttackDeclaration(a, Duel.P1)).ToList() : NoAttack;

    /// <summary>Puts a card of a player's hand on the bottom of their library, once the opening hands are drawn.</summary>
    private static void ToLibraryBottom(Duel duel, CardId id)
    {
        var owner = duel.Game.State.GetPlayer(duel.Card(id).Owner);
        owner.Hand.Remove(id);
        owner.Library.Add(id);
        duel.Card(id).Zone = Zone.Library;
    }

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static List<Arcanum.Engine.State.Card> Mine(Duel duel, PlayerId player, string name) => duel.Game.State.PermanentsControlledBy(player).Where(c => c.Name == name).ToList();

    // ------------------------------------------------------------------ Auras that enchant players

    [Fact]
    public async Task AnAuraOnAPlayerActsAtThatPlayersUpkeepAndWeakensOnlyTheirCreatures()
    {
        var duel = new Duel();
        var hex = duel.InHand(Duel.P0, Hex("Withering Hex", "Creatures enchanted player controls get -1/-1.\nAt the beginning of enchanted player's upkeep, that player exiles two cards from their graveyard.",
            """{"abilities":[{"static":{"affects":"creatures","filter":{"controlledByEnchantedPlayer":true,"controller":"any"},"pump":[-1,-1]},"text":"Creatures enchanted player controls get -1/-1."},{"trigger":"eachUpkeep","when":"enchantedPlayersTurn","effects":[{"eachPlayer":[{"exileFromGraveyardChosen":{},"count":2}],"who":"activePlayer"}],"text":"At the beginning of enchanted player's upkeep, that player exiles two cards from their graveyard."}]}"""));
        var theirs = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var ours = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        for (int i = 0; i < 3; i++) duel.InGraveyard(Duel.P1, GenericCards.Mountain);
        duel.InGraveyard(Duel.P0, GenericCards.Mountain);
        Play(duel, Cast(hex));
        await duel.RunUntilTurn(3);

        Assert.Equal(Duel.P1, duel.Card(hex).AttachedPlayer);
        Assert.Equal(2, duel.Card(theirs).Power);
        Assert.Equal(3, duel.Card(ours).Power);
        Assert.Equal(2, duel.Game.State.GetPlayer(Duel.P1).Exile.Count);
        Assert.Single(duel.Game.State.GetPlayer(Duel.P0).Graveyard);
    }

    [Fact]
    public async Task DamageToTheEnchantedPlayerIsDoubledButNotDamageToTheirCreatures()
    {
        var duel = new Duel();
        var hex = duel.InHand(Duel.P0, Hex("Bleeding Hex", "If a source would deal damage to enchanted player, it deals double that damage to that player instead.", """{"doublesDamageToEnchantedPlayer":true}"""));
        var bolt = duel.InHand(Duel.P0, Make("Split Spark", "Sorcery", "{0}", null, "Split Spark deals 2 damage to target player and 2 damage to target creature.",
            """{"spell":{"targets":["player","creature"],"effects":[{"damage":2,"to":"target"},{"damage":2,"to":"target2"}],"text":"Split Spark deals 2 damage to target player and 2 damage to target creature."}}"""));
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        Play(duel, Cast(hex), Cast(bolt));
        var pick = duel.Attacker.Targets;
        duel.Attacker.Targets = (view, request) => request.Specs.Count == 2 ? new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P1), Arcanum.Engine.Abilities.Target.Of(ox) } : pick(view, request);
        await duel.RunUntilTurn();

        Assert.Equal(16, Life(duel, Duel.P1));
        Assert.Equal(Zone.Battlefield, duel.Card(ox).Zone);
    }

    [Fact]
    public async Task ACreatureThatDamagesTheEnchantedPlayerInCombatGrows()
    {
        var duel = new Duel();
        var hex = duel.InHand(Duel.P0, Hex("Hunting Hex", "Whenever a creature deals combat damage to enchanted player, put a +1/+1 counter on that creature.",
            """{"abilities":[{"trigger":"creatureCombatDamageToPlayer","when":"triggeredPlayerIsEnchanted","filter":{"types":["creature"],"controller":"any"},"effects":[{"counters":1,"what":"triggered"}],"text":"Whenever a creature deals combat damage to enchanted player, put a +1/+1 counter on that creature."}]}"""));
        var wolf = duel.Add(Duel.P0, Creature("Grey Hound", "Dog", "2/2"));
        var back = duel.Add(Duel.P1, Creature("Red Hound", "Dog", "2/2"));
        Play(duel, Cast(hex));
        AttackWith(duel, wolf);
        duel.Defender.Attack = (_, possible, _) => possible.Contains(back) ? new[] { new AttackDeclaration(back, Duel.P0) } : NoAttack;
        await duel.RunUntilTurn(3);

        Assert.Equal(3, duel.Card(wolf).Power);
        Assert.Equal(2, duel.Card(back).Power); // it damaged the other player
    }

    [Fact]
    public async Task ASearchForACurseSkipsNamesAlreadyOnThatPlayerAndAttachesTheOneFoundToThem()
    {
        var duel = new Duel();
        const string find = """{"abilities":[{"trigger":"upkeep","effects":[{"search":{"subtype":"Curse","notNamedLikeCursesOnEnchantedPlayer":true},"count":1,"to":"battlefield","attachTo":"enchantedPlayer","optional":true}],"text":"At the beginning of your upkeep, you may search your library for a Curse card that doesn't have the same name as a Curse attached to enchanted player, put it onto the battlefield attached to that player, then shuffle."}]}""";
        const string text = "At the beginning of your upkeep, you may search your library for a Curse card that doesn't have the same name as a Curse attached to enchanted player, put it onto the battlefield attached to that player, then shuffle.";
        var hex = duel.InHand(Duel.P0, Hex("Endless Hex", text, find));
        var same = duel.InHand(Duel.P0, Hex("Endless Hex", text, find));
        var other = duel.InHand(Duel.P0, Hex("Counting Hex", "At the beginning of enchanted player's upkeep, this Aura deals damage to that player equal to the number of Curses attached to them.",
            """{"abilities":[{"trigger":"eachUpkeep","when":"enchantedPlayersTurn","effects":[{"damage":{"count":{"subtype":"Curse","controller":"any","attachedToEnchantedPlayer":true}},"to":"activePlayer"}],"text":"At the beginning of enchanted player's upkeep, this Aura deals damage to that player equal to the number of Curses attached to them."}]}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        Play(duel, Cast(hex));
        var act = duel.Attacker.Act;
        duel.Attacker.Act = (view, legal) =>
        {
            foreach (var id in new[] { same, other }.Where(i => duel.Card(i).Zone == Zone.Hand)) ToLibraryBottom(duel, id);
            return act(view, legal);
        };
        await duel.RunUntilTurn(5);

        Assert.NotEqual(Zone.Battlefield, duel.Card(same).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(other).Zone);
        Assert.Equal(Duel.P1, duel.Card(other).AttachedPlayer);
        Assert.Equal(18, Life(duel, Duel.P1)); // two Curses, one upkeep
    }

    [Fact]
    public async Task EachOtherPlayerMayCopyTheEnchantedPlayersSpell()
    {
        var duel = new Duel();
        var hex = duel.InHand(Duel.P0, Hex("Echoing Hex", "Whenever enchanted player casts an instant or sorcery spell, each other player may copy that spell and may choose new targets for the copy they control.",
            """{"abilities":[{"trigger":"enchantedPlayerCastsSpell","filter":{"types":["instant","sorcery"]},"effects":[{"copySpell":"triggered","eachOtherPlayer":true,"optional":true}],"text":"Whenever enchanted player casts an instant or sorcery spell, each other player may copy that spell and may choose new targets for the copy they control."}]}"""));
        var gain = duel.InHand(Duel.P1, Make("Warm Meal", "Sorcery", "{0}", null, "You gain 3 life.", """{"spell":{"effects":[{"gainLife":3}],"text":"You gain 3 life."}}"""));
        Play(duel, Cast(hex));
        duel.Defender.Act = (_, legal) => Cast(gain)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(23, Life(duel, Duel.P1));
        Assert.Equal(23, Life(duel, Duel.P0)); // the copy is its controller's
    }

    [Fact]
    public async Task TheEnchantedPlayerCastsOnlyOneSpellEachTurn()
    {
        var duel = new Duel();
        var hex = duel.InHand(Duel.P0, Hex("Weary Hex", "Enchanted player can't cast more than one spell each turn.", """{"enchantedPlayerOneSpellPerTurn":true}"""));
        var cards = Enumerable.Range(0, 2).Select(i => duel.InHand(Duel.P1, Creature($"Small Ox {i}", "Ox", "1/1"))).ToList();
        var ours = Enumerable.Range(0, 2).Select(i => duel.InHand(Duel.P0, Creature($"Calf {i}", "Ox", "1/1"))).ToList();
        Play(duel, Cast(hex), Cast(ours[0]), Cast(ours[1]));
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? PassPriority.Instance : legal.OfType<CastSpell>().FirstOrDefault() ?? (PlayerAction)PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(1, cards.Count(c => duel.Card(c).Zone == Zone.Battlefield));
        Assert.All(ours, c => Assert.Equal(Zone.Battlefield, duel.Card(c).Zone));
    }

    [Fact]
    public async Task AnAuraPutOntoTheBattlefieldWithoutBeingCastIsAttachedToAPlayerItsControllerChooses()
    {
        var duel = new Duel();
        var hex = duel.InGraveyard(Duel.P0, Hex("Idle Hex", "Enchanted player can't cast more than one spell each turn.", """{"enchantedPlayerOneSpellPerTurn":true}"""));
        var raise = duel.InHand(Duel.P0, Make("Restore the Rite", "Sorcery", "{0}", null, "Return target enchantment card from your graveyard to the battlefield.",
            """{"spell":{"targets":[{"kind":"graveyardCard","controller":"you","filter":{"types":["enchantment"]},"text":"target enchantment card from your graveyard"}],"effects":[{"reanimate":"target"}],"text":"Return target enchantment card from your graveyard to the battlefield."}}"""));
        Play(duel, Cast(raise));
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(hex).Zone);
        Assert.Equal(Duel.P1, duel.Card(hex).AttachedPlayer);
    }

    // ------------------------------------------------------------------ transforming by what was cast last turn

    [Fact]
    public async Task AQuietTurnTransformsItAndTwoSpellsFromOnePlayerTransformItBack()
    {
        var duel = new Duel();
        var miller = duel.Add(Duel.P0, MakeDouble("Quiet Miller", "Creature — Human Werewolf", "At the beginning of each upkeep, if no spells were cast last turn, transform this creature.",
            "Moonlit Miller", "Creature — Werewolf", "At the beginning of each upkeep, if a player cast two or more spells last turn, transform this creature.",
            """{"abilities":[{"trigger":"eachUpkeep","if":{"not":{"spellsCastLastTurn":1}},"effects":[{"transform":"self"}],"text":"At the beginning of each upkeep, if no spells were cast last turn, transform this creature."}],"back":{"abilities":[{"trigger":"eachUpkeep","if":{"spellsCastLastTurn":2},"effects":[{"transform":"self"}],"text":"At the beginning of each upkeep, if a player cast two or more spells last turn, transform this creature."}]}}"""));
        var spells = Enumerable.Range(0, 2).Select(i => duel.InHand(Duel.P1, Creature($"Small Ox {i}", "Ox", "1/1"))).ToList();
        var seen = new List<(int Turn, bool Back)>();
        duel.Game.EventRaised += e => { if (e is PermanentTransformed p) seen.Add((duel.Game.State.TurnNumber, p.BackFaceUp)); };
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? PassPriority.Instance : legal.OfType<CastSpell>().FirstOrDefault() ?? (PlayerAction)PassPriority.Instance;
        await duel.RunUntilTurn(4);

        Assert.Equal(new[] { (1, true), (3, false) }, seen); // nothing cast before the first upkeep, two spells on turn 2
    }

    [Fact]
    public async Task WhileItIsForbiddenAnOnlyWolfDoesNotTransformBackButTheHumanSideStillTurns()
    {
        var duel = new Duel();
        var miller = duel.Add(Duel.P0, MakeDouble("Quiet Miller", "Creature — Human Werewolf", "At the beginning of each upkeep, if no spells were cast last turn, transform this creature.",
            "Moonlit Miller", "Creature — Werewolf", "At the beginning of each upkeep, if a player cast two or more spells last turn, transform this creature.",
            """{"abilities":[{"trigger":"eachUpkeep","if":{"not":{"spellsCastLastTurn":1}},"effects":[{"transform":"self"}],"text":"At the beginning of each upkeep, if no spells were cast last turn, transform this creature."}],"back":{"abilities":[{"trigger":"eachUpkeep","if":{"spellsCastLastTurn":2},"effects":[{"transform":"self"}],"text":"At the beginning of each upkeep, if a player cast two or more spells last turn, transform this creature."}]}}"""));
        duel.Add(Duel.P0, Creature("Pack Mother", "Wolf", "2/2", "Non-Human Werewolves you control can't transform.", """{"cantTransform":{"subtype":"Werewolf","notSubtype":"Human","controller":"you"}}"""));
        foreach (var i in Enumerable.Range(0, 2)) duel.InHand(Duel.P1, Creature($"Small Ox {i}", "Ox", "1/1"));
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? PassPriority.Instance : legal.OfType<CastSpell>().FirstOrDefault() ?? (PlayerAction)PassPriority.Instance;
        await duel.RunUntilTurn(4);

        Assert.True(duel.Card(miller).Transformed);
    }

    [Fact]
    public async Task ACreatureThatTransformsIntoAnAuraAttachesToTheTargetAndControlsIt()
    {
        var duel = new Duel();
        var seizer = duel.Add(Duel.P0, MakeDouble("Grasping Shade", "Creature — Spirit", "When this creature deals combat damage to a player, you may transform it. If you do, attach it to target creature that player controls.",
            "Shade's Grasp", "Enchantment — Aura", "Enchant creature\nYou control enchanted creature.",
            """{"abilities":[{"trigger":"combatDamageToPlayer","targets":[{"kind":"creature","controlledByTriggeredPlayer":true,"text":"target creature that player controls"}],"effects":[{"may":"Transform it?","effects":[{"transform":"self"},{"if":"transformed","then":[{"attach":"target"}]}]}],"text":"When this creature deals combat damage to a player, you may transform it. If you do, attach it to target creature that player controls."}],"back":{"abilities":[{"static":{"affects":"enchanted","pump":[0,0],"givesControl":true},"text":"You control enchanted creature."}]}}"""));
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        AttackWith(duel, seizer);
        await duel.RunUntilTurn();

        Assert.True(duel.Card(seizer).Transformed);
        Assert.Equal(ox, duel.Card(seizer).AttachedTo);
        Assert.Equal(Duel.P0, duel.Card(ox).Controller);
    }

    // ------------------------------------------------------------------ entering as copies, damage and counters

    [Fact]
    public async Task CreaturesAndTokensYouControlEnterAsCopiesWithoutTheirOwnEnterAbilities()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Creature("Shaping Wild", "Avatar", "6/6", "Creatures you control enter as a copy of this creature.", """{"yourCreaturesEnterAsCopies":true}"""));
        var own = duel.InHand(Duel.P0, Creature("Eager Cub", "Bear", "1/1", "This creature enters with two +1/+1 counters on it.", """{"entersWithCounters":2}"""));
        var tokens = duel.InHand(Duel.P0, Make("Call the Cubs", "Sorcery", "{0}", null, "Create two 1/1 green Bear creature tokens.",
            """{"spell":{"effects":[{"tokens":2,"token":{"name":"Bear","types":"Creature — Bear","power":1,"toughness":1,"colors":["G"]}}],"text":"Create two 1/1 green Bear creature tokens."}}"""));
        var theirs = duel.InHand(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        Play(duel, Cast(own), Cast(tokens));
        duel.Defender.Act = (_, legal) => Cast(theirs)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(3);

        var copies = Mine(duel, Duel.P0, "Shaping Wild");
        Assert.Equal(4, copies.Count);
        Assert.All(copies, c => Assert.Equal(6, c.Power)); // no counters: "enters with" is no longer its text
        Assert.Equal(2, copies.Count(c => c.Definition.IsToken));
        Assert.Equal("River Ox", duel.Card(theirs).Name);
    }

    [Fact]
    public async Task CombatDamageToAPlayerBecomesMillingAndTheirCreatureCardsBecomeTokens()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Creature("Grave Chemist", "Zombie", "4/2", "If a Zombie you control would deal combat damage to a player, instead that player mills that many cards.\nWhenever a creature card is put into an opponent's graveyard from their library, exile that card and create a 2/2 black Zombie creature token.",
            """{"combatDamageToPlayersMillsInstead":{"subtype":"Zombie"},"abilities":[{"trigger":"cardPutIntoAnyGraveyard","fromZone":"library","filter":{"types":["creature"],"controller":"any","ownedByOpponent":true},"effects":[{"exile":"triggered"},{"tokens":1,"token":{"name":"Zombie","types":"Creature — Zombie","power":2,"toughness":2,"colors":["B"]}}],"text":"Whenever a creature card is put into an opponent's graveyard from their library, exile that card and create a 2/2 black Zombie creature token."}]}"""));
        var zombie = duel.Add(Duel.P0, Creature("Slow Corpse", "Zombie", "3/3"));
        var human = duel.Add(Duel.P0, Creature("Young Guard", "Human", "2/2"));
        var ox = duel.InHand(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var defender = duel.Game.State.GetPlayer(Duel.P1);
        int atStart = 0;
        // The ox goes on top of the library before anything happens.
        duel.Attacker.Act = (_, _) =>
        {
            if (atStart == 0) { defender.Hand.Remove(ox); defender.Library.Insert(0, ox); duel.Card(ox).Zone = Zone.Library; atStart = defender.Library.Count; }
            return PassPriority.Instance;
        };
        AttackWith(duel, zombie, human);
        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1)); // only the Human's damage
        Assert.Equal(atStart - 3, defender.Library.Count);
        Assert.Equal(Zone.Exile, duel.Card(ox).Zone);
        Assert.Single(Mine(duel, Duel.P0, "Zombie"));
    }

    [Fact]
    public async Task DamageFromSeveralSourcesAtOnceRemovesOnlyOneCounter()
    {
        var duel = new Duel();
        var horde = duel.InHand(Duel.P0, Creature("Counted Horde", "Zombie", "0/0", "This creature enters with a +1/+1 counter on it for each other Zombie you control and each Zombie card in your graveyard.\nIf this creature would be dealt damage, prevent that damage and remove a +1/+1 counter from it.",
            """{"entersWithCounters":{"sum":[{"count":{"subtype":"Zombie","controller":"you","other":true}},{"graveyard":{"subtype":"Zombie"}}]},"preventsDamageToSelfRemovingCounter":true}""", "Haste"));
        duel.Add(Duel.P0, Creature("Slow Corpse", "Zombie", "3/3"));
        for (int i = 0; i < 2; i++) duel.InGraveyard(Duel.P0, Creature($"Old Corpse {i}", "Zombie", "3/3"));
        var blockers = Enumerable.Range(0, 2).Select(i => duel.Add(Duel.P1, Creature($"River Ox {i}", "Ox", "5/5"))).ToList();
        Play(duel, Cast(horde));
        AttackWith(duel, horde);
        duel.Defender.Block = (_, _) => blockers.Select(b => new BlockDeclaration(b, horde)).ToList();
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(horde).Zone);
        Assert.Equal(2, duel.Card(horde).CounterCount(CounterKind.PlusOnePlusOne)); // three, less one for the whole event
    }

    [Fact]
    public async Task AnEquipmentDoublesCombatDamageDealtByAndToItsCreature()
    {
        var duel = new Duel();
        var flail = duel.Add(Duel.P0, Make("Heavy Flail", "Artifact — Equipment", "{0}", null, "If equipped creature would deal combat damage, it deals double that damage instead.\nIf another creature would deal combat damage to equipped creature, it deals double that damage to equipped creature instead.\nEquip {0}",
            """{"doublesEquippedCombatDamage":true,"doublesCombatDamageToEquipped":true}""", "Equip"));
        var guard = duel.Add(Duel.P0, Creature("Young Guard", "Human", "2/6"));
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/4"));
        Play(duel, Activate(flail));
        AttackWith(duel, guard);
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(ox, guard) };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(ox).Zone); // 4 damage
        Assert.Equal(Zone.Graveyard, duel.Card(guard).Zone); // 6 damage
    }

    [Fact]
    public async Task TheTokensPowerCountsTheCountersOfThePermanentThatMadeIt()
    {
        var duel = new Duel();
        var grime = duel.Add(Duel.P0, Make("Creeping Slick", "Enchantment", "{0}", null, "{0}: Put a slime counter on this enchantment, then create a green Ooze creature token with \"This token's power and toughness are each equal to the number of slime counters on Creeping Slick.\" Activate only once each turn.",
            """{"abilities":[{"cost":"{0}","oncePerTurn":true,"effects":[{"counters":1,"what":"self","kind":"slime"},{"tokens":1,"token":{"name":"Ooze","types":"Creature — Ooze","colors":["G"],"powerFrom":{"countersOnCreator":"slime"},"toughnessFrom":{"countersOnCreator":"slime"}}}],"text":"{0}: Put a slime counter on this enchantment, then create a green Ooze creature token."}]}"""));
        Play(duel, Activate(grime), Activate(grime));
        await duel.RunUntilTurn(4);

        var oozes = Mine(duel, Duel.P0, "Ooze");
        Assert.Equal(2, oozes.Count);
        Assert.All(oozes, o => Assert.Equal((2, 2), (o.Power, o.Toughness)));
    }

    // ------------------------------------------------------------------ costs, names, protection and finding itself

    [Fact]
    public async Task AnAbilityPaysTheManaCostOfTheCardItExiles()
    {
        var duel = new Duel();
        var brink = duel.Add(Duel.P0, Make("Edge of Return", "Enchantment", "{0}", null, "Exile a creature card from your graveyard and pay its mana cost: Create a token that's a copy of that card. Activate only as a sorcery.",
            """{"abilities":[{"cost":"payExiledCardsCost, exileGraveyardCards:1:creature","sorcery":true,"effects":[{"copy":"exiledForCost"}],"text":"Exile a creature card from your graveyard and pay its mana cost: Create a token that's a copy of that card."}]}"""));
        var cheap = duel.InGraveyard(Duel.P0, Make("Ember Cub", "Creature — Bear", "{1}{R}", "2/2", "", null));
        var dear = duel.InGraveyard(Duel.P0, Make("Ember Titan", "Creature — Giant", "{5}{R}", "7/7", "", null));
        duel.Lands(Duel.P0, 3);
        IReadOnlyList<CardId>? offered = null;
        duel.Attacker.Choose = (_, request) => { offered ??= request.Options.Select(o => o.Id).ToList(); return request.Options.Take(Math.Max(1, request.Min)).Select(o => o.Id).ToList(); };
        Play(duel, Activate(brink), Activate(brink));
        await duel.RunUntilTurn();

        Assert.Equal(new[] { cheap }, offered); // the other can't be paid for
        Assert.Equal(Zone.Exile, duel.Card(cheap).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(dear).Zone);
        Assert.Single(Mine(duel, Duel.P0, "Ember Cub"));
        Assert.Equal(2, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Is(CardType.Land) && c.Tapped));
    }

    [Fact]
    public async Task XCardsExiledFromTheGraveyardPayForASpell()
    {
        var duel = new Duel();
        var pyre = duel.InHand(Duel.P0, Make("Bone Pyre", "Instant", "{0}", null, "As an additional cost to cast this spell, exile X cards from your graveyard.\nBone Pyre deals X damage to target creature.",
            """{"additionalCost":{"exileGraveyard":"X"},"spell":{"targets":["creature"],"effects":[{"damage":"X","to":"target"}],"text":"Bone Pyre deals X damage to target creature."}}"""));
        for (int i = 0; i < 4; i++) duel.InGraveyard(Duel.P0, GenericCards.Mountain);
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        int max = -1;
        duel.Attacker.Number = (_, request) => { max = request.Max; return 3; };
        Play(duel, Cast(pyre));
        await duel.RunUntilTurn();

        Assert.Equal(4, max);
        Assert.Equal(3, duel.Game.State.GetPlayer(Duel.P0).Exile.Count);
        Assert.Equal(Zone.Graveyard, duel.Card(ox).Zone);
    }

    [Fact]
    public async Task ASpellDealsTheExiledCardsPowerAsDamage()
    {
        var duel = new Duel();
        var lunge = duel.InHand(Duel.P0, Make("Bone Lunge", "Instant", "{0}", null, "As an additional cost to cast this spell, exile a creature card from your graveyard.\nBone Lunge deals damage equal to the exiled card's power to target creature.",
            """{"additionalCost":{"exileGraveyard":1,"exileGraveyardFilter":{"types":["creature"]}},"spell":{"targets":["creature"],"effects":[{"damage":"exiledForCostPower","to":"target"}],"text":"Bone Lunge deals damage equal to the exiled card's power to target creature."}}"""));
        duel.InGraveyard(Duel.P0, Creature("Old Corpse", "Zombie", "4/1"));
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/4"));
        Play(duel, Cast(lunge));
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(ox).Zone);
        Assert.Single(duel.Game.State.GetPlayer(Duel.P0).Exile);
    }

    [Fact]
    public async Task NobodyCanCastSpellsWithTheChosenName()
    {
        var duel = new Duel();
        var never = duel.InHand(Duel.P0, Make("Silent Edict", "Enchantment", "{0}", null, "As this enchantment enters, choose a nonland card name.\nSpells with the chosen name can't be cast.", """{"chooseOnEnter":"nonlandCardName","chosenNameCantBeCast":true}"""));
        var mine = duel.InHand(Duel.P0, Creature("River Ox", "Ox", "3/3"));
        var theirs = duel.InHand(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().IndexOf("River Ox"));
        Play(duel, Cast(never), Cast(mine));
        duel.Defender.Act = (_, legal) => Cast(theirs)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal("River Ox", duel.Card(never).ChosenName);
        Assert.Equal(Zone.Hand, duel.Card(mine).Zone);
        Assert.Equal(Zone.Hand, duel.Card(theirs).Zone);
    }

    [Fact]
    public async Task ProtectionFromNonHumanCreaturesStopsAnOxButNotAHuman()
    {
        var duel = new Duel();
        var spare = duel.InHand(Duel.P0, Make("Hold the Dark", "Instant", "{0}", null, "Creatures you control gain protection from non-Human creatures until end of turn.",
            """{"spell":{"effects":[{"pump":[0,0],"what":{"each":{"types":["creature"],"controller":"you"}},"protectionFrom":{"types":["creature"],"notSubtype":"Human"}}],"text":"Creatures you control gain protection from non-Human creatures until end of turn."}}"""));
        var guard = duel.Add(Duel.P0, Creature("Young Guard", "Human", "2/2"));
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var human = duel.Add(Duel.P1, Creature("Old Guard", "Human", "1/1"));
        Play(duel, Cast(spare));
        AttackWith(duel, guard);
        await duel.RunUntilTurn();

        Assert.False(duel.Defender.LastBlockRequest!.IsLegal(new[] { new BlockDeclaration(ox, guard) }, out _));
        Assert.True(duel.Defender.LastBlockRequest!.IsLegal(new[] { new BlockDeclaration(human, guard) }, out _));
    }

    [Fact]
    public async Task APlayerWithProtectionFromAColorTakesNoDamageOfItAndLosesTheAuraOfThatColor()
    {
        var duel = new Duel();
        var shield = duel.InHand(Duel.P0, Make("Ward of Faith", "Instant", "{0}", null, "You gain protection from the color of your choice until end of turn.",
            """{"spell":{"effects":[{"chooseColor":true},{"youGainProtectionFromChosenColor":true}],"text":"You gain protection from the color of your choice until end of turn."}}"""));
        var ember = duel.Add(Duel.P1, Make("Ember Fiend", "Creature — Devil", "{R}", "3/3", "", null));
        var ox = duel.Add(Duel.P1, Make("River Ox", "Creature — Ox", "{G}", "2/2", "", null));
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Red");
        duel.Attacker.Act = (_, legal) => duel.Game.State.TurnNumber == 2 ? Cast(shield)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Attack = (_, possible, _) => possible.Select(p => new AttackDeclaration(p, Duel.P0)).ToList();
        await duel.RunUntilTurn(3);

        Assert.Equal(18, Life(duel, Duel.P0)); // only the green one's damage
    }

    [Fact]
    public async Task ItIsShuffledInAndTheNextCardOfThatNameComesOut()
    {
        var duel = new Duel();
        var phantasm = duel.Add(Duel.P0, Make("Mirrored Haunt", "Creature — Spirit", "{0}", "5/1", "{0}: This creature's owner shuffles it into their library. If that player does, they reveal cards from the top of that library until a card named Mirrored Haunt is revealed. The player puts that card onto the battlefield and all other cards revealed this way into their graveyard.",
            """{"abilities":[{"cost":"{0}","effects":[{"shuffleSelfRevealNamed":"Mirrored Haunt"}],"text":"{0}: This creature's owner shuffles it into their library."}]}"""));
        var player = duel.Game.State.GetPlayer(Duel.P0);
        int before = player.Library.Count, version = duel.Card(phantasm).Version;
        Play(duel, Activate(phantasm));
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(phantasm).Zone);
        Assert.True(duel.Card(phantasm).Version > version);
        Assert.Equal(20, player.Library.Count + player.Graveyard.Count + player.Hand.Count);
    }

    [Fact]
    public async Task CastingTheTargetedCardFromAnyGraveyardGivesTheCreatureItsActivatedAbilities()
    {
        var duel = new Duel();
        var lich = duel.Add(Duel.P0, Creature("Haven Scholar", "Zombie", "4/4", "{0}: You may cast target creature card in a graveyard this turn. When you cast it this turn, this creature gains all activated abilities of that card until end of turn. Activate only once each turn.",
            """{"abilities":[{"cost":"{0}","oncePerTurn":true,"targets":[{"kind":"graveyardCard","controller":"any","filter":{"types":["creature"]},"text":"target creature card in a graveyard"}],"effects":[{"mayCastThisTurnWhenYouDo":"target","effects":[{"gainActivatedAbilitiesOf":"triggered"}],"text":"When you cast it this turn, this creature gains all activated abilities of that card until end of turn."}],"text":"{0}: You may cast target creature card in a graveyard this turn."}]}"""));
        var pinger = duel.InGraveyard(Duel.P1, Creature("Spark Mage", "Human", "1/1", "{T}: You gain 4 life.", """{"abilities":[{"cost":"{T}","effects":[{"gainLife":4}],"text":"{T}: You gain 4 life."}]}"""));
        Play(duel, Activate(lich), Cast(pinger), legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == lich && a.Index > 0));
        await duel.RunUntilTurn();

        Assert.Equal(Duel.P0, duel.Card(pinger).Controller);
        Assert.Equal(24, Life(duel, Duel.P0));
        Assert.True(duel.Card(lich).Tapped);
    }

    [Fact]
    public async Task EachPlayerKeepsOneCreatureAndTheRestAreDestroyed()
    {
        var duel = new Duel();
        var reckoning = duel.InHand(Duel.P0, Make("Hard Choice", "Sorcery", "{0}", null, "Each player chooses a creature they control. Destroy the rest.",
            """{"spell":{"effects":[{"keepOneOfEachType":"everyone","kinds":["creature"],"destroyRest":true}],"text":"Each player chooses a creature they control. Destroy the rest."}}"""));
        foreach (var player in new[] { Duel.P0, Duel.P1 })
            for (int i = 0; i < 3; i++) duel.Add(player, Creature($"Ox {i}", "Ox", "2/2"));
        var sturdy = duel.Add(Duel.P1, Creature("Iron Ox", "Ox", "2/2", "Indestructible", null, "Indestructible"));
        duel.Lands(Duel.P0, 2);
        Play(duel, Cast(reckoning));
        await duel.RunUntilTurn();

        Assert.Single(duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.IsCreature));
        Assert.Equal(2, duel.Game.State.PermanentsControlledBy(Duel.P1).Count(c => c.IsCreature)); // the one kept and the indestructible one
        Assert.Equal(2, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Is(CardType.Land)));
    }

    // ------------------------------------------------------------------ flashback with X, delayed returns, wards and blocks

    [Fact]
    public async Task AFlashbackCostWithXAsksForXAndMillsTwiceThatManyFromTheGraveyard()
    {
        var duel = new Duel();
        var fog = duel.InGraveyard(Duel.P0, Make("Growing Fog", "Sorcery", "{X}{U}", null, "Target player mills X cards. If this spell was cast from a graveyard, that player mills twice that many cards instead.\nFlashback {X}{R}",
            """{"spell":{"targets":["player"],"effects":[{"if":"castFromGraveyard","then":[{"mill":{"sum":["X","X"]},"who":"target"}],"else":[{"mill":"X","who":"target"}]}],"text":"Target player mills X cards."}}""", "Flashback"));
        duel.Lands(Duel.P0, 3);
        Play(duel, Cast(fog));
        await duel.RunUntilTurn();

        Assert.Equal(4, duel.Game.State.GetPlayer(Duel.P1).Graveyard.Count); // X = 2
        Assert.Equal(Zone.Exile, duel.Card(fog).Zone);
    }

    [Fact]
    public async Task ACreatureThatDiesReturnsTransformedAtTheNextEndStep()
    {
        var duel = new Duel();
        var guard = duel.Add(Duel.P0, MakeDouble("Faithful Guard", "Creature — Human Soldier", "When this creature dies, return it to the battlefield transformed under your control at the beginning of the next end step.",
            "Faithless Guard", "Creature — Zombie Soldier", "This creature can't block.",
            """{"abilities":[{"trigger":"dies","effects":[{"atNextEndStepAbout":"self","effects":[{"reanimate":"triggered","transformed":true}]}],"text":"When this creature dies, return it to the battlefield transformed under your control at the beginning of the next end step."}],"back":{"abilities":[{"static":{"affects":"self","keywords":["Can't block"]},"text":"This creature can't block."}]}}"""));
        var kill = duel.InHand(Duel.P0, Make("Quick End", "Instant", "{0}", null, "Destroy target creature.", """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        Play(duel, Cast(kill));
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(guard).Zone);
        Assert.True(duel.Card(guard).Transformed);
    }

    [Fact]
    public async Task ATokenMadeAttackingIsExiledAtEndOfCombat()
    {
        var duel = new Duel();
        var saint = duel.Add(Duel.P0, Creature("Bright Saint", "Spirit", "2/2", "Whenever Bright Saint attacks, create a 4/4 white Angel creature token with flying that's tapped and attacking. Exile that token at end of combat.",
            """{"abilities":[{"trigger":"attacks","effects":[{"tokens":1,"token":{"name":"Angel","types":"Creature — Angel","power":4,"toughness":4,"colors":["W"],"keywords":["Flying"]},"tapped":true,"attackingChosenDefender":true,"exileAtEndOfCombat":true}],"text":"Whenever Bright Saint attacks, create a 4/4 white Angel creature token with flying that's tapped and attacking. Exile that token at end of combat."}]}"""));
        AttackWith(duel, saint);
        await duel.RunUntilTurn();

        Assert.Equal(14, Life(duel, Duel.P1));
        Assert.Empty(Mine(duel, Duel.P0, "Angel"));
    }

    [Fact]
    public async Task WardedCreaturesCannotBeTargetedByBlackSpellsOfEitherPlayerThisTurn()
    {
        var duel = new Duel();
        var veil = duel.InHand(Duel.P0, Make("Green Veil", "Instant", "{0}", null, "Spells you control can't be countered by blue or black spells this turn, and creatures you control can't be the targets of blue or black spells this turn.",
            """{"spell":{"effects":[{"wardYourSpellsAndCreaturesFromSpells":{"colors":["U","B"]}}],"text":"Spells you control can't be countered by blue or black spells this turn, and creatures you control can't be the targets of blue or black spells this turn."}}"""));
        const string kill = """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}""";
        var black = duel.InHand(Duel.P0, Make("Dark End", "Instant", "{B}", null, "Destroy target creature.", kill));
        var red = duel.InHand(Duel.P0, Make("Hot End", "Instant", "{R}", null, "Destroy target creature.", kill));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Lands(Duel.P0, 1);
        var ox = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        bool blackOffered = false, veiled = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!veiled) { veiled = true; return Cast(veil)(legal)!; }
            blackOffered |= Cast(black)(legal) is not null;
            return Cast(red)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(blackOffered);
        Assert.Equal(Zone.Graveyard, duel.Card(ox).Zone); // the red one can target it
    }

    [Fact]
    public async Task AnEquipmentTriggersOnceForEachBlockerOfItsCreature()
    {
        var duel = new Duel();
        var lens = duel.Add(Duel.P0, Make("Scouting Lens", "Artifact — Equipment", "{0}", null, "Whenever equipped creature becomes blocked by a creature, you gain 2 life.\nEquip {0}",
            """{"abilities":[{"trigger":"equippedBlockedByCreature","effects":[{"gainLife":2}],"text":"Whenever equipped creature becomes blocked by a creature, you gain 2 life."}]}""", "Equip"));
        var ox = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var blockers = Enumerable.Range(0, 2).Select(i => duel.Add(Duel.P1, Creature($"River Ox {i}", "Ox", "1/1"))).ToList();
        Play(duel, Activate(lens));
        AttackWith(duel, ox);
        duel.Defender.Block = (_, _) => blockers.Select(b => new BlockDeclaration(b, ox)).ToList();
        await duel.RunUntilTurn();

        Assert.Equal(24, Life(duel, Duel.P0));
    }
}
