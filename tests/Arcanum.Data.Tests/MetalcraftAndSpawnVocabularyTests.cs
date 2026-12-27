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
/// Vocabulary for artifacts that lock a player's life total, equipment that sacrifices the creature it leaves, enchantments that bounce what
/// damages their controller, lands entering under an opponent's control, revealed and exiled cards that are cast or found later, spells
/// that cost less by a card type, blocking restrictions, damage prevention and replacement, rebound, additional costs paid by revealing,
/// planeswalkers that force attacks and more. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class MetalcraftAndSpawnVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"metal-spawn-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A planeswalker with the given loyalty, built the same way as <see cref="Make"/>.</summary>
    private static CardDefinition MakeWalker(string name, string loyalty, string text, string script)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"metal-spawn-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = "{0}", ["type_line"] = "Legendary Planeswalker — Keeper",
            ["oracle_text"] = text, ["loyalty"] = loyalty,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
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

        /// <summary>A game where player 0 may also have cards outside the game (the sideboard).</summary>
        public Duel(IReadOnlyList<CardDefinition>? sideboard = null)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, lands, Sideboard: sideboard),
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

    private static readonly IReadOnlyList<AttackDeclaration> NoAttack = Array.Empty<AttackDeclaration>();

    /// <summary>Player 0's creatures named here attack player 1 on player 0's first turn.</summary>
    private static void AttackWith(Duel duel, params CardId[] attackers) =>
        duel.Attacker.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 1 ? attackers.Where(possible.Contains).Select(a => new AttackDeclaration(a, Duel.P1)).ToList() : NoAttack;

    /// <summary>Puts a card of a player's hand on the top of their library, once the opening hands are drawn.</summary>
    private static void ToLibraryTop(Duel duel, CardId id)
    {
        var owner = duel.Game.State.GetPlayer(duel.Card(id).Owner);
        owner.Hand.Remove(id);
        owner.Library.Insert(0, id);
        duel.Card(id).Zone = Zone.Library;
    }

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static List<Arcanum.Engine.State.Card> Mine(Duel duel, PlayerId player, string name) => duel.Game.State.PermanentsControlledBy(player).Where(c => c.Name == name).ToList();

    /// <summary>Player 0's life after a 3 damage spell from the opponent (burn) or a 3 life gain of its own, with or without its artifact that locks life totals.</summary>
    private static async Task<int> LifeAfterBurnOrGain(bool idol, bool burn)
    {
        var duel = new Duel();
        var artifact = duel.InHand(Duel.P0, Make("Tin Idol", "Artifact Creature — Construct", "{0}", "2/2", "Your life total can't change.", """{"rules":["YourLifeTotalCantChange"]}"""));
        var bolt = duel.InHand(Duel.P1, Make("Ember Lash", "Instant", "{0}", null, "Ember Lash deals 3 damage to target player.", """{"spell":{"targets":["player"],"effects":[{"damage":3,"to":"target"}],"text":"Ember Lash deals 3 damage to target player."}}"""));
        var gain = duel.InHand(Duel.P0, Make("Warm Meal", "Sorcery", "{0}", null, "You gain 3 life.", """{"spell":{"effects":[{"gainLife":3}],"text":"You gain 3 life."}}"""));
        duel.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        duel.Defender.Act = (_, legal) => burn && duel.Game.State.TurnNumber == 2 && duel.Game.State.Stack.Count == 0 ? Cast(bolt)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        var steps = new List<Func<IReadOnlyList<PlayerAction>, PlayerAction?>>();
        if (idol) steps.Add(Cast(artifact));
        if (!burn) steps.Add(Cast(gain));
        Play(duel, steps.ToArray());
        await duel.RunUntilTurn(3);
        return Life(duel, Duel.P0);
    }

    /// <summary>Player 1's life after a creature of player 0's attacks, with or without an artifact on the defending side.</summary>
    private static async Task<int> DefenderLifeAfterAttack(bool artifact)
    {
        var duel = new Duel();
        var shadow = duel.Add(Duel.P0, Creature("Shadow Ox", "Ox", "3/3", "This creature can't be blocked if defending player controls an artifact.", """{"cantBeBlockedIfDefenderControls":{"types":["artifact"]}}"""));
        var blocker = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        if (artifact) duel.Add(Duel.P1, Make("Rusty Bell", "Artifact", "{0}", null, "", null));
        duel.Defender.Block = (_, request) =>
        {
            var blocks = new[] { new BlockDeclaration(blocker, shadow) };
            return request.IsLegal(blocks, out string? reason) ? blocks : Array.Empty<BlockDeclaration>();
        };
        AttackWith(duel, shadow);
        await duel.RunUntilTurn();
        return Life(duel, Duel.P1);
    }

    /// <summary>Player 1's life after a 2/2 of player 0's attacks, with or without poison counters on player 1.</summary>
    private static async Task<int> PoisonedAttackLife(bool poisoned)
    {
        var duel = new Duel();
        var hound = duel.Add(Duel.P0, Creature("Poison Hound", "Hound", "2/2", "Whenever this creature attacks, if defending player has a poison counter, it gets +1/+1 until end of turn.",
            """{"abilities":[{"trigger":"attacks","if":"defendingPlayerPoisoned","effects":[{"pump":[1,1],"what":"self"}],"text":"Whenever this creature attacks, if defending player has a poison counter, it gets +1/+1 until end of turn."}]}"""));
        duel.Game.State.GetPlayer(Duel.P1).Poison = poisoned ? 1 : 0;
        AttackWith(duel, hound);
        await duel.RunUntilTurn();
        return Life(duel, Duel.P1);
    }

    /// <summary>Power of a lord that gets +2/+2 while its controller has a creature with three or more level counters.</summary>
    private static async Task<int> LordPower(int levelCounters)
    {
        var duel = new Duel();
        var lord = duel.Add(Duel.P0, Creature("Level Lord", "Ally", "2/2", "Level Lord gets +2/+2 as long as you control a creature with three or more level counters on it.",
            """{"abilities":[{"static":{"affects":"self","pump":[2,2],"while":{"control":{"types":["creature"],"countersAtLeast":{"kind":"level","count":3}}}},"text":"Level Lord gets +2/+2 as long as you control a creature with three or more level counters on it."}]}"""));
        var pup = duel.Add(Duel.P0, Creature("Level Pup", "Pup", "2/2"));
        duel.Card(pup).Counters[CounterKind.Level] = levelCounters;
        await duel.RunUntilTurn();
        return duel.Card(lord).Power;
    }

    /// <summary>Where the card found by a search ends up and the hand size before and after the spell, with the opponent giving it or not.</summary>
    private static async Task<(Zone Found, int Before, int After)> QuietHunt(bool give)
    {
        var duel = new Duel();
        var hunt = duel.InHand(Duel.P0, Make("Quiet Hunt", "Sorcery", "{0}", null, "Search your library for a card and exile it. Any opponent may have you put it into your hand. If no opponent does, draw three cards.",
            """{"spell":{"effects":[{"search":{},"count":1,"to":"exile"},{"anyOpponentMay":"Give it?","effects":[{"bounce":"found"}],"otherwise":[{"draw":3}]}],"text":"Search your library for a card and exile it. Any opponent may have you put it into your hand. If no opponent does, draw three cards."}}"""));
        CardId? found = null;
        int before = 0;
        duel.Attacker.Choose = (_, request) => { found ??= request.Options[0].Id; return new[] { request.Options[0].Id }; };
        duel.Defender.YesNo = (_, _) => give;
        int after = 0;
        var zone = Zone.Library;
        // Counted when the spell resolves: the cleanup step discards down to seven afterwards.
        duel.Game.EventRaised += e => { if (e is SpellResolved r && r.Card == hunt) { after = duel.Game.State.GetPlayer(Duel.P0).Hand.Count; zone = duel.Card(found!.Value).Zone; } };
        Play(duel, legal => { before = duel.Game.State.GetPlayer(Duel.P0).Hand.Count; return Cast(hunt)(legal); });
        await duel.RunUntilTurn();
        return (zone, before, after);
    }

    // ------------------------------------------------------------------ life totals, equipment and damage triggers

    [Fact]
    public async Task YourLifeTotalCantChangeHoldsOnlyWhileTheArtifactCreatureIsOnTheBattlefield()
    {
        Assert.Equal(20, await LifeAfterBurnOrGain(idol: true, burn: true)); // no damage
        Assert.Equal(20, await LifeAfterBurnOrGain(idol: true, burn: false)); // no life gain
        Assert.Equal(17, await LifeAfterBurnOrGain(idol: false, burn: true));
        Assert.Equal(23, await LifeAfterBurnOrGain(idol: false, burn: false));
    }

    [Fact]
    public async Task EquipmentSacrificesTheCreatureItLeavesWhenItMovesToAnotherCreature()
    {
        var duel = new Duel();
        var spur = duel.Add(Duel.P0, Make("Iron Spur", "Artifact — Equipment", "{0}", null, "Whenever equipped creature becomes unattached from you, sacrifice it.\nEquip {0}",
            """{"abilities":[{"trigger":"becomesUnattached","if":{"triggered":{"controller":"you"}},"effects":[{"sacrificeIt":"triggered"}],"text":"Whenever equipped creature becomes unattached from you, sacrifice it."},{"cost":"{0}","sorcery":true,"equip":true,"targets":["creature:you"],"effects":[{"attach":"target"}],"text":"Equip {0}"}]}""", "Equip"));
        var a = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var b = duel.Add(Duel.P0, Creature("Young Guard", "Human", "2/2"));
        var want = a;
        duel.Attacker.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(want) };
        Play(duel, Activate(spur), legal => { want = b; return Activate(spur)(legal); });
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(a).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(b).Zone);
        Assert.Equal(b, duel.Card(spur).AttachedTo);
    }

    [Fact]
    public async Task EquipmentSacrificesItsCreatureWhenItIsDestroyedWhileAttached()
    {
        var duel = new Duel();
        var spur = duel.Add(Duel.P0, Make("Iron Spur", "Artifact — Equipment", "{0}", null, "Whenever equipped creature becomes unattached from you, sacrifice it.\nEquip {0}",
            """{"abilities":[{"trigger":"becomesUnattached","if":{"triggered":{"controller":"you"}},"effects":[{"sacrificeIt":"triggered"}],"text":"Whenever equipped creature becomes unattached from you, sacrifice it."},{"cost":"{0}","sorcery":true,"equip":true,"targets":["creature:you"],"effects":[{"attach":"target"}],"text":"Equip {0}"}]}""", "Equip"));
        var guard = duel.Add(Duel.P0, Creature("Young Guard", "Human", "2/2"));
        var shatter = duel.InHand(Duel.P0, Make("Shatter Spell", "Sorcery", "{0}", null, "Destroy target artifact.", """{"spell":{"targets":["artifact"],"effects":[{"destroy":"target"}],"text":"Destroy target artifact."}}"""));
        var want = guard;
        duel.Attacker.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(want) };
        Play(duel, Activate(spur), legal => { want = spur; return Cast(shatter)(legal); });
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(guard).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(spur).Zone);
    }

    [Fact]
    public async Task PermanentsThatDealDamageToYouAreReturnedToHandButInstantsAreNot()
    {
        var watch = Make("Watch Ward", "Enchantment", "{0}", null, "Whenever a permanent deals damage to you, return that permanent to its owner's hand.",
            """{"abilities":[{"trigger":"permanentDealsDamageToYou","effects":[{"bounce":"triggered"}],"text":"Whenever a permanent deals damage to you, return that permanent to its owner's hand."}]}""");
        var lash = Make("Ember Lash", "Instant", "{0}", null, "Ember Lash deals 2 damage to target player.", """{"spell":{"targets":["player"],"effects":[{"damage":2,"to":"target"}],"text":"Ember Lash deals 2 damage to target player."}}""");

        // An instant doesn't return anything.
        var instant = new Duel();
        var watchA = instant.Add(Duel.P0, watch);
        var ox = instant.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var spell = instant.InHand(Duel.P1, lash);
        instant.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        instant.Defender.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await instant.RunUntilTurn(3);
        Assert.Equal(18, Life(instant, Duel.P0));
        Assert.Equal(Zone.Battlefield, instant.Card(ox).Zone);

        // A creature that deals combat damage to you is returned.
        var combat = new Duel();
        combat.Add(Duel.P0, watch);
        var attacker = combat.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        combat.Defender.Attack = (_, possible, _) => combat.Game.State.TurnNumber == 2 ? possible.Where(p => p == attacker).Select(p => new AttackDeclaration(p, Duel.P0)).ToList() : NoAttack;
        // Counted when it moves: the cleanup step discards down to seven afterwards.
        bool returned = false;
        combat.Game.EventRaised += e => { if (e is CardMoved m && m.Card == attacker && m.To == Zone.Hand) returned = true; };
        await combat.RunUntilTurn(3);
        Assert.True(returned);
        Assert.Equal(17, Life(combat, Duel.P0));
    }

    [Fact]
    public async Task OpponentsSecondLandThisTurnDealsDamageButTheFirstDoesNot()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Pair Watch", "Enchantment", "{0}", null, "Whenever a land enters under an opponent's control, if that player already had another land enter this turn, Pair Watch deals 3 damage to that player.",
            """{"abilities":[{"trigger":"permanentEnters","filter":{"types":["land"],"controller":"opponent"},"if":{"triggeredControllerHadAnotherEnter":{"types":["land"]}},"effects":[{"damage":3,"to":"triggeredController"}],"text":"Whenever a land enters under an opponent's control, if that player already had another land enter this turn, Pair Watch deals 3 damage to that player."}]}"""));
        var fetch = Make("Grove Fetch", "Sorcery", "{0}", null, "Search your library for a land card and put it onto the battlefield.",
            """{"spell":{"effects":[{"search":{"types":["land"]},"count":1,"to":"battlefield"}],"text":"Search your library for a land card and put it onto the battlefield."}}""");
        duel.Defender.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(o => o.Id).ToList();
        var fetches = new[] { duel.InHand(Duel.P1, fetch), duel.InHand(Duel.P1, fetch) };
        int used = 0, afterFirst = -1;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || duel.Game.State.ActivePlayer != Duel.P1) return PassPriority.Instance;
            if (used == 1 && afterFirst < 0) afterFirst = Life(duel, Duel.P1);
            if (used < 2 && Cast(fetches[used])(legal) is { } action) { used++; return action; }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn(3);

        Assert.Equal(20, afterFirst); // the first land: nothing
        Assert.Equal(17, Life(duel, Duel.P1)); // the second: 3 damage
    }

    [Fact]
    public async Task TwoLandsEnteringAtOnceEachSeeTheOtherAndBothDealDamage()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Pair Watch", "Enchantment", "{0}", null, "Whenever a land enters under an opponent's control, if that player already had another land enter this turn, Pair Watch deals 3 damage to that player.",
            """{"abilities":[{"trigger":"permanentEnters","filter":{"types":["land"],"controller":"opponent"},"if":{"triggeredControllerHadAnotherEnter":{"types":["land"]}},"effects":[{"damage":3,"to":"triggeredController"}],"text":"Whenever a land enters under an opponent's control, if that player already had another land enter this turn, Pair Watch deals 3 damage to that player."}]}"""));
        duel.Defender.Choose = (_, request) => request.Options.Take(2).Select(o => o.Id).ToList();
        var twin = duel.InHand(Duel.P1, Make("Twin Grove", "Sorcery", "{0}", null, "Search your library for two land cards and put them onto the battlefield.",
            """{"spell":{"effects":[{"search":{"types":["land"]},"count":2,"to":"battlefield"}],"text":"Search your library for two land cards and put them onto the battlefield."}}"""));
        Play(duel);
        duel.Defender.Act = (_, legal) => duel.Game.State.ActivePlayer == Duel.P1 ? Cast(twin)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(14, Life(duel, Duel.P1)); // 3 + 3
    }

    // ------------------------------------------------------------------ revealed and exiled cards

    [Fact]
    public async Task RevealedTopCardDealsItsManaValueAsDamageAndStaysOnTop()
    {
        var duel = new Duel();
        var peer = duel.InHand(Duel.P0, Make("Peer Into", "Sorcery", "{0}", null, "Reveal the top card of target player's library. Peer Into deals damage to that player equal to its mana value. If it's a land card, put Peer Into into your hand.",
            """{"spell":{"targets":["player"],"effects":[{"revealTopOf":"target"},{"damage":{"manaValue":"found"},"to":"target"},{"if":{"foundHas":{"types":["land"]}},"then":[{"thisSpellToHand":true}]}],"text":"Reveal the top card of target player's library. Peer Into deals damage to that player equal to its mana value. If it's a land card, put Peer Into into your hand."}}"""));
        var wyrm = duel.InHand(Duel.P1, Make("Stone Wyrm", "Creature — Wyrm", "{3}{R}", "4/4", "", null));
        var revealed = new List<CardsRevealed>();
        duel.Game.EventRaised += e => { if (e is CardsRevealed r) revealed.Add(r); };
        bool placed = false;
        Play(duel, Cast(peer));
        var act = duel.Attacker.Act;
        duel.Attacker.Act = (view, legal) => { if (!placed) { placed = true; ToLibraryTop(duel, wyrm); } return act(view, legal); };
        await duel.RunUntilTurn();

        Assert.Equal(16, Life(duel, Duel.P1));
        Assert.Equal(wyrm, duel.Game.State.GetPlayer(Duel.P1).Library[0]);
        Assert.Contains(revealed, r => r.Cards.Contains(wyrm));
    }

    [Fact]
    public async Task SpellsSharingACardTypeWithTheExiledCardCostTwoLessAfterTheExile()
    {
        var duel = new Duel();
        var watcher = duel.InHand(Duel.P0, Make("Kin Seal", "Enchantment", "{0}", null, "When this enters, you may exile a nonland card from your hand.\nSpells you cast cost {2} less to cast if they share a card type with the exiled card.",
            """{"abilities":[{"trigger":"enters","effects":[{"exileFromHand":1,"upTo":true,"filter":{"not":["land"]},"linked":true}],"text":"When this enters, you may exile a nonland card from your hand."},{"spellCost":{"spells":{"sharesCardTypeWithExiledWithSource":true},"amount":2},"text":"Spells you cast cost {2} less to cast if they share a card type with the exiled card."}]}"""));
        var ox = duel.InHand(Duel.P0, Make("Hill Ox", "Creature — Ox", "{2}", "3/3", "", null));
        var ram = duel.InHand(Duel.P0, Make("Hill Ram", "Creature — Ram", "{2}", "2/2", "", null));
        var burst = duel.InHand(Duel.P0, Make("Quiet Burst", "Sorcery", "{2}", null, "You gain 1 life.", """{"spell":{"effects":[{"gainLife":1}],"text":"You gain 1 life."}}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Name == "Hill Ox").Select(o => o.Id).ToList();
        bool cast = false;
        IReadOnlyList<CardId>? offered = null;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || duel.Game.State.ActivePlayer != Duel.P0) return PassPriority.Instance;
            if (!cast && Cast(watcher)(legal) is { } watch) { cast = true; return watch; }
            // Taken once the creature is in exile, after the enter trigger has resolved.
            if (offered is null && duel.Card(ox).Zone == Zone.Exile) offered = legal.OfType<CastSpell>().Select(c => c.Card).ToList();
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(ox).Zone);
        Assert.Contains(ram, offered!);
        Assert.DoesNotContain(burst, offered!);
    }

    [Fact]
    public async Task ACardExiledFaceDownWithACreatureCantBePlayedAndEntersWhenTheCreatureDies()
    {
        var duel = new Duel();
        var warden = duel.InHand(Duel.P0, Creature("Hidden Warden", "Warden", "2/2", "When this creature enters, look at the top four cards of your library. Exile one of them face down.\nWhen this creature dies, turn the exiled card face up. If it's a creature card, put it onto the battlefield.",
            """{"abilities":[{"trigger":"enters","effects":[{"lookAtTopExileOneFaceDown":4,"of":"you","restAnyOrder":true,"noPlay":true}],"text":"When this creature enters, look at the top four cards of your library. Exile one of them face down."},{"trigger":"dies","effects":[{"turnExiledFaceUp":"exiledWithThis"},{"if":{"foundHas":{"types":["creature"]}},"then":[{"reanimate":"found"}]}],"text":"When this creature dies, turn the exiled card face up. If it's a creature card, put it onto the battlefield."}]}"""));
        var hidden = duel.InHand(Duel.P0, Creature("Hidden Ox", "Ox", "3/3"));
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Name == "Hidden Ox").Select(o => o.Id).ToList();
        bool placed = false, checkedExiled = false, faceDown = false, exiledOffered = true;
        var rend = duel.InHand(Duel.P0, Make("Clean Cut", "Sorcery", "{0}", null, "Destroy target creature.", """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"}],"text":"Destroy target creature."}}"""));
        Play(duel, Cast(warden), Cast(rend));
        var play = duel.Attacker.Act;
        duel.Attacker.Act = (view, legal) =>
        {
            if (!placed) { placed = true; ToLibraryTop(duel, hidden); }
            if (!checkedExiled && duel.Game.State.Stack.Count == 0 && duel.Card(warden).Zone == Zone.Battlefield && duel.Card(hidden).Zone == Zone.Exile)
            {
                checkedExiled = true;
                faceDown = duel.Card(hidden).FaceDown;
                exiledOffered = legal.OfType<CastSpell>().Any(c => c.Card == hidden) || legal.OfType<PlayLand>().Any(l => l.Card == hidden);
            }
            return play(view, legal);
        };
        await duel.RunUntilTurn();

        Assert.True(checkedExiled);
        Assert.True(faceDown);
        Assert.False(exiledOffered);
        // It dies: the exiled card is turned face up and, a creature card, enters the battlefield.
        Assert.Equal(Zone.Graveyard, duel.Card(warden).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(hidden).Zone);
    }

    [Fact]
    public async Task AnOpponentWhoAgreesPutsTheSearchedCardIntoYourHand()
    {
        var (zone, before, after) = await QuietHunt(give: true);

        Assert.Equal(Zone.Hand, zone);
        Assert.Equal(before, after); // the spell left the hand and the card came in: nothing was drawn
    }

    [Fact]
    public async Task AnOpponentWhoDeclinesMakesYouDrawThreeAndTheSearchedCardStaysExiled()
    {
        var (found, before, after) = await QuietHunt(give: false);
        Assert.Equal(Zone.Exile, found); // stays exiled
        Assert.Equal(before - 1 + 3, after); // the spell left the hand, three drawn
    }

    [Fact]
    public async Task SearchOnlyTakesCardsNamedLikeAPermanent()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var dig = duel.InHand(Duel.P0, Make("Dig Deep", "Sorcery", "{0}", null, "Look at the top seven cards of your library. Put a card that shares a name with a permanent you control onto the battlefield. Put the rest on the bottom of your library in any order.",
            """{"spell":{"effects":[{"lookAtTop":7,"filter":{"sharesNameWithAPermanent":true},"take":1,"to":"battlefield","rest":"bottomAnyOrder"}],"text":"Look at the top seven cards of your library. Put a card that shares a name with a permanent you control onto the battlefield."}}"""));
        var namedCard = duel.InHand(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var bear = duel.InHand(Duel.P0, Creature("Hill Bear", "Bear", "2/2"));
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(o => o.Id).ToList();
        bool placed = false;
        Play(duel, Cast(dig));
        var act = duel.Attacker.Act;
        duel.Attacker.Act = (view, legal) =>
        {
            if (!placed) { placed = true; ToLibraryTop(duel, namedCard); ToLibraryTop(duel, bear); }
            return act(view, legal);
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(namedCard).Zone);
        Assert.NotEqual(Zone.Battlefield, duel.Card(bear).Zone);
        Assert.Equal(2, Mine(duel, Duel.P0, "Hill Ox").Count);
    }

    // ------------------------------------------------------------------ names, damage prevention and blocking

    [Fact]
    public async Task AChosenNameCantActivateAbilitiesOfPermanentsWithThatNameIncludingManaAbilities()
    {
        var duel = new Duel();
        var seal = duel.InHand(Duel.P0, Make("Name Seal", "Enchantment", "{0}", null, "As this enters, choose a nonland card name.\nSources with the chosen name can't activate abilities, not even mana abilities.",
            """{"chooseOnEnter":"nonlandCardName","rules":["ChosenNameCantBeActivated"]}"""));
        const string idolScript = """{"abilities":[{"cost":"{T}","effects":[{"addMana":"{G}"}],"text":"{T}: Add {G}."},{"cost":"{0}","effects":[{"gainLife":1}],"text":"{0}: You gain 1 life."}]}""";
        var idolCard = Make("Tin Idol", "Artifact", "{0}", null, "{T}: Add {G}.\n{0}: You gain 1 life.", idolScript);
        duel.InHand(Duel.P0, idolCard); // a card with the name in hand, so that the name is offered
        var named = duel.Add(Duel.P0, idolCard);
        var other = duel.Add(Duel.P0, Make("Brass Idol", "Artifact", "{0}", null, "{T}: Add {G}.\n{0}: You gain 1 life.", idolScript));
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().IndexOf("Tin Idol"));
        bool sealedCast = false, checkedAfter = false, namedOffered = true, otherOffered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || duel.Game.State.ActivePlayer != Duel.P0) return PassPriority.Instance;
            if (!sealedCast && Cast(seal)(legal) is { } sealAction) { sealedCast = true; return sealAction; }
            if (!checkedAfter && duel.Card(seal).Zone == Zone.Battlefield)
            {
                checkedAfter = true;
                namedOffered = Activate(named)(legal) is not null || Tap(named)(legal) is not null;
                otherOffered = Activate(other)(legal) is not null || Tap(other)(legal) is not null;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal("Tin Idol", duel.Card(seal).ChosenName);
        Assert.True(checkedAfter);
        Assert.False(namedOffered);
        Assert.True(otherOffered);
    }

    [Fact]
    public async Task DamageToACreatureWithThisRuleGivesMinusOneCountersInsteadOfDamage()
    {
        var duel = new Duel();
        var golem = duel.Add(Duel.P0, Make("Iron Golem", "Creature — Golem", "{0}", "7/7", "If damage would be dealt to this creature, prevent that damage and put that many -1/-1 counters on it instead.",
            """{"rules":["PreventsDamageToSelfForMinusCounters"]}"""));
        var spark = duel.InHand(Duel.P1, Make("Ember Spark", "Instant", "{0}", null, "Ember Spark deals 3 damage to target creature.", """{"spell":{"targets":["creature"],"effects":[{"damage":3,"to":"target"}],"text":"Ember Spark deals 3 damage to target creature."}}"""));
        duel.Defender.Act = (_, legal) => Cast(spark)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(3, duel.Card(golem).CounterCount(CounterKind.MinusOneMinusOne));
        Assert.Equal(0, duel.Card(golem).Damage);
        Assert.Equal(4, duel.Card(golem).Power);
        Assert.Equal(Zone.Battlefield, duel.Card(golem).Zone);
    }

    [Fact]
    public async Task CreaturesThatAttackThisTurnCantBeBlockedIncludingOnesThatEnteredAfterwards()
    {
        var duel = new Duel();
        var step = duel.InHand(Duel.P0, Make("Ghost Step", "Sorcery", "{0}", null, "Creatures can't be blocked this turn.",
            """{"spell":{"effects":[{"cantBeBlockedThisTurn":{"types":["creature"],"controller":"any"}}],"text":"Creatures can't be blocked this turn."}}"""));
        var hound = duel.InHand(Duel.P0, Creature("Dash Hound", "Hound", "2/2", "Haste", null, "Haste"));
        var old = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var blockers = Enumerable.Range(0, 2).Select(i => duel.Add(Duel.P1, Creature($"River Ox {i}", "Ox", "3/3"))).ToList();
        Play(duel, Cast(step), Cast(hound));
        AttackWith(duel, old, hound);
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blockers[0], old), new BlockDeclaration(blockers[1], hound) };
        await duel.RunUntilTurn();

        Assert.Equal(15, Life(duel, Duel.P1)); // 3 + 2, nothing blocked
    }

    [Fact]
    public async Task PreventDamageFromTheChosenSourceOnlyToYou()
    {
        var duel = new Duel();
        var shield = duel.InHand(Duel.P0, Make("Mirror Veil", "Instant", "{0}", null, "Prevent all damage that would be dealt to you this turn by target creature.",
            """{"spell":{"targets":["creature"],"effects":[{"preventDamage":true,"toYou":true,"fromChosenSource":true}],"text":"Prevent all damage that would be dealt to you this turn by target creature."}}"""));
        var big = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var small = duel.Add(Duel.P1, Creature("Hill Hound", "Hound", "2/2"));
        duel.Attacker.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(big) };
        bool cast = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (cast || duel.Game.State.Stack.Count > 0 || duel.Game.State.TurnNumber != 2 || !duel.Card(big).Tapped) return PassPriority.Instance;
            cast = true;
            return Cast(shield)(legal) ?? PassPriority.Instance;
        };
        duel.Defender.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 2 ? possible.Where(p => p == big || p == small).Select(p => new AttackDeclaration(p, Duel.P0)).ToList() : NoAttack;
        await duel.RunUntilTurn(3);

        Assert.Equal(18, Life(duel, Duel.P0)); // only the small one's 2
    }

    [Fact]
    public async Task ACreatureIsUnblockableOnlyWhileTheDefenderControlsAnArtifact()
    {
        Assert.Equal(17, await DefenderLifeAfterAttack(artifact: true)); // unblockable
        Assert.Equal(20, await DefenderLifeAfterAttack(artifact: false)); // blocked
    }

    [Fact]
    public async Task AnAttackerGetsPumpedWhenTheDefendingPlayerIsPoisoned()
    {
        Assert.Equal(17, await PoisonedAttackLife(poisoned: true)); // 3 damage
        Assert.Equal(18, await PoisonedAttackLife(poisoned: false)); // 2 damage
    }

    [Fact]
    public async Task InstantAndSorceryPlaysWithReboundAreCastAgainOnYourNextUpkeep()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Rebound Ward", "Enchantment", "{0}", null, "Instant and sorcery spells you control have rebound.",
            """{"abilities":[{"spellsHaveRebound":{"types":["instant","sorcery"]},"text":"Instant and sorcery spells you control have rebound."}]}"""));
        var bolt = duel.InHand(Duel.P0, Make("Rebound Bolt", "Instant", "{0}", null, "Rebound Bolt deals 3 damage to target player.", """{"spell":{"targets":["player"],"effects":[{"damage":3,"to":"target"}],"text":"Rebound Bolt deals 3 damage to target player."}}"""));
        Play(duel, Cast(bolt), Cast(bolt));
        await duel.RunUntilTurn(4);

        Assert.Equal(14, Life(duel, Duel.P1));
        Assert.Equal(Zone.Graveyard, duel.Card(bolt).Zone);
    }

    [Fact]
    public async Task AnAdditionalCostRevealingACreatureGainsItsManaValueAndOnlyWorksWithOneInHand()
    {
        // With a creature card in hand: it is revealed, stays in hand and the life gain is its mana value.
        var duel = new Duel();
        var vow = duel.InHand(Duel.P0, Make("Ancestral Vow", "Sorcery", "{0}", null, "As an additional cost to cast this spell, reveal a creature card from your hand.\nYou gain life equal to the revealed card's mana value.",
            """{"additionalCost":{"revealFromHand":{"types":["creature"]}},"spell":{"effects":[{"gainLife":"revealedForCostManaValue"}],"text":"You gain life equal to the revealed card's mana value."}}"""));
        var wyrm = duel.InHand(Duel.P0, Make("Stone Wyrm", "Creature — Wyrm", "{3}{R}", "4/4", "", null));
        Play(duel, Cast(vow));
        await duel.RunUntilTurn();

        Assert.Equal(24, Life(duel, Duel.P0));
        Assert.Equal(Zone.Hand, duel.Card(wyrm).Zone);

        // Without a creature card in hand: the spell isn't offered.
        var bare = new Duel();
        var noCreatureVow = bare.InHand(Duel.P0, Make("Ancestral Vow", "Sorcery", "{0}", null, "As an additional cost to cast this spell, reveal a creature card from your hand.\nYou gain life equal to the revealed card's mana value.",
            """{"additionalCost":{"revealFromHand":{"types":["creature"]}},"spell":{"effects":[{"gainLife":"revealedForCostManaValue"}],"text":"You gain life equal to the revealed card's mana value."}}"""));
        bool checkedBare = false, offered = true;
        bare.Attacker.Act = (_, legal) =>
        {
            if (!checkedBare && bare.Game.State.Stack.Count == 0 && bare.Game.State.ActivePlayer == Duel.P0)
            {
                checkedBare = true;
                offered = legal.OfType<CastSpell>().Any(c => c.Card == noCreatureVow);
            }
            return PassPriority.Instance;
        };
        await bare.RunUntilTurn();

        Assert.True(checkedBare);
        Assert.False(offered);
    }

    [Fact]
    public async Task LowestLifeTotalBecomesTheLifeTotalOfEveryone()
    {
        var duel = new Duel();
        var equalize = duel.InHand(Duel.P0, Make("Equalize", "Sorcery", "{0}", null, "Each player's life total becomes the lowest life total among all players.",
            """{"spell":{"effects":[{"lifeBecomes":"lowestLifeTotal","who":"everyone"}],"text":"Each player's life total becomes the lowest life total among all players."}}"""));
        duel.Game.State.GetPlayer(Duel.P0).Life = 5;
        Play(duel, Cast(equalize));
        await duel.RunUntilTurn();

        Assert.Equal(5, Life(duel, Duel.P0));
        Assert.Equal(5, Life(duel, Duel.P1));
    }

    [Fact]
    public async Task LordGetsItsBonusOnlyWithACreatureWithThreeLevelCounters()
    {
        Assert.Equal(4, await LordPower(levelCounters: 3));
        Assert.Equal(2, await LordPower(levelCounters: 2));
    }

    [Fact]
    public async Task OpponentsCreaturesMustAttackTheWalkerNextTurnOnly()
    {
        var duel = new Duel();
        var walker = duel.Add(Duel.P0, MakeWalker("Dune Keeper", "6", "+2: Target opponent's creatures attack Dune Keeper during their next turn if able.",
            """{"abilities":[{"cost":"+2","targets":["opponent"],"effects":[{"attacksSourceNextTurn":"target"}],"text":"+2: Target opponent's creatures attack Dune Keeper during their next turn if able."}]}"""));
        duel.Card(walker).Counters[CounterKind.Loyalty] = 6; // SetupPermanent doesn't put on loyalty counters
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var late = duel.InHand(Duel.P1, Creature("Late Ox", "Ox", "2/2", "Haste", null, "Haste"));
        Play(duel, Activate(walker));
        duel.Defender.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && duel.Game.State.Stack.Count == 0 ? Cast(late)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 2
            ? possible.Select(p => new AttackDeclaration(p, Duel.P0, walker)).ToList() : NoAttack;
        await duel.RunUntilTurn(5);

        Assert.Equal(3, duel.Card(walker).CounterCount(CounterKind.Loyalty)); // 6 + 2 - 3 - 2
        Assert.Equal(Zone.Battlefield, duel.Card(ox).Zone);
    }

    [Fact]
    public async Task TheNextDamageToYouIsPrevented()
    {
        var duel = new Duel();
        var veil = duel.InHand(Duel.P0, Make("Thin Veil", "Instant", "{0}", null, "Prevent the next 1 damage that would be dealt to you this turn.",
            """{"spell":{"effects":[{"preventDamage":true,"to":"you","next":1}],"text":"Prevent the next 1 damage that would be dealt to you this turn."}}"""));
        var lash = Make("Ember Lash", "Instant", "{0}", null, "Ember Lash deals 3 damage to target player.", """{"spell":{"targets":["player"],"effects":[{"damage":3,"to":"target"}],"text":"Ember Lash deals 3 damage to target player."}}""");
        var first = duel.InHand(Duel.P1, lash);
        var second = duel.InHand(Duel.P1, lash);
        Play(duel, Cast(veil));
        duel.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? PassPriority.Instance : Cast(first)(legal) ?? Cast(second)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(15, Life(duel, Duel.P0)); // 3 - 1 prevented, then 3
    }

    [Fact]
    public async Task BlocksOrBecomesBlockedTriggersOncePerBlockedOrBlockingCreature()
    {
        var duel = new Duel();
        var bait = duel.Add(Duel.P0, Creature("Bait Hound", "Hound", "3/3", "Vigilance\nWhenever this creature blocks or becomes blocked, you gain 1 life.",
            """{"abilities":[{"trigger":"blocksOrBecomesBlocked","effects":[{"gainLife":1}],"text":"Whenever this creature blocks or becomes blocked, you gain 1 life."}]}""", "Vigilance"));
        var oxen = Enumerable.Range(0, 2).Select(i => duel.Add(Duel.P1, Creature($"River Ox {i}", "Ox", "1/1"))).ToList();
        var rider = duel.Add(Duel.P1, Creature("Late Rider", "Rider", "2/2"));
        AttackWith(duel, bait);
        duel.Defender.Block = (_, _) => oxen.Select(o => new BlockDeclaration(o, bait)).ToList();
        duel.Defender.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 2 ? possible.Where(p => p == rider).Select(p => new AttackDeclaration(p, Duel.P0)).ToList() : NoAttack;
        duel.Attacker.Block = (_, _) => duel.Game.State.TurnNumber == 2 ? new[] { new BlockDeclaration(bait, rider) } : Array.Empty<BlockDeclaration>();
        await duel.RunUntilTurn(3);

        Assert.Equal(22, Life(duel, Duel.P0)); // once for being blocked by two, once for blocking the rider
    }

    [Fact]
    public async Task OpponentsCantMakeYouSacrificeButYourOwnSacrificeWorks()
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P0, Creature("Rule Warden", "Warden", "2/2", "Your opponents can't make you sacrifice creatures.", """{"rules":["OpponentsCantMakeYouSacrifice"]}"""));
        var plain = duel.Add(Duel.P0, Creature("Plain Ox", "Ox", "3/3"));
        var offer = Make("Self Offer", "Sorcery", "{0}", null, "Target player sacrifices a creature.",
            """{"spell":{"targets":["player"],"effects":[{"sacrifice":1,"filter":{"types":["creature"]},"who":"target"}],"text":"Target player sacrifices a creature."}}""");
        var ownOffer = duel.InHand(Duel.P0, offer);
        var oppOffer = duel.InHand(Duel.P1, offer);
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Name == "Plain Ox").Select(o => o.Id).ToList();
        Play(duel, Cast(ownOffer));
        duel.Attacker.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        duel.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        duel.Defender.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && duel.Game.State.Stack.Count == 0 ? Cast(oppOffer)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(plain).Zone); // your own sacrifice
        Assert.Equal(Zone.Battlefield, duel.Card(warden).Zone); // the opponent's does nothing
    }

    [Fact]
    public async Task YouBecomeTargetOfSpellTriggersForAnySpellTargetingYouOnly()
    {
        var duel = new Duel();
        var bell = duel.Add(Duel.P0, Creature("Ward Bell", "Bell", "1/1", "Whenever a spell targets you, put a +1/+1 counter on this creature.",
            """{"abilities":[{"trigger":"youBecomeTargetOfSpell","effects":[{"counters":1,"what":"self"}],"text":"Whenever a spell targets you, put a +1/+1 counter on this creature."}]}"""));
        var nudge = Make("Flick Aside", "Instant", "{0}", null, "Target player takes 1 damage.", """{"spell":{"targets":["player"],"effects":[{"damage":1,"to":"target"}],"text":"Target player takes 1 damage."}}""");
        var pinch = Make("Pin Prick", "Instant", "{0}", null, "Pin Prick deals 1 damage to target creature.", """{"spell":{"targets":["creature"],"effects":[{"damage":1,"to":"target"}],"text":"Pin Prick deals 1 damage to target creature."}}""");
        var selfNudge = duel.InHand(Duel.P0, nudge);
        var pin = duel.InHand(Duel.P0, pinch);
        var theirs = duel.InHand(Duel.P1, nudge);
        var ox = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        Arcanum.Engine.Abilities.Target? next = null;
        duel.Attacker.Targets = (_, _) => new[] { next!.Value };
        int step = 0;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || duel.Game.State.ActivePlayer != Duel.P0) return PassPriority.Instance;
            if (step == 0)
            {
                next = Arcanum.Engine.Abilities.Target.Of(Duel.P0);
                if (Cast(selfNudge)(legal) is { } a) { step++; return a; }
            }
            if (step == 1)
            {
                next = Arcanum.Engine.Abilities.Target.Of(ox);
                if (Cast(pin)(legal) is { } b) { step++; return b; }
            }
            return PassPriority.Instance;
        };
        duel.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(Duel.P0) };
        duel.Defender.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && duel.Game.State.Stack.Count == 0 ? Cast(theirs)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(2, duel.Card(bell).CounterCount(CounterKind.PlusOnePlusOne)); // our own spell and theirs, not the one at the creature
    }

    [Fact]
    public async Task StaticPreventsOneDamageFromEachSourceToYouAndYourCreatures()
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P0, Creature("Iron Warden", "Warden", "1/1", "Prevent 1 damage from each source that would be dealt to you or a creature you control.",
            """{"abilities":[{"static":{"affects":"self","pump":[0,0],"preventsFromEachSource":1},"text":"Prevent 1 damage from each source that would be dealt to you or a creature you control."}]}"""));
        var hillOx = duel.Add(Duel.P0, Creature("Hill Ox", "Ox", "3/3"));
        var riverOx = duel.Add(Duel.P1, Creature("River Ox", "Ox", "3/3"));
        var rat = duel.Add(Duel.P1, Creature("Sewer Rat", "Rat", "2/2"));
        var spark = duel.InHand(Duel.P1, Make("Ember Spark", "Instant", "{0}", null, "Ember Spark deals 3 damage to target creature.", """{"spell":{"targets":["creature"],"effects":[{"damage":3,"to":"target"}],"text":"Ember Spark deals 3 damage to target creature."}}"""));
        duel.Defender.Targets = (_, _) => new[] { Arcanum.Engine.Abilities.Target.Of(hillOx) };
        duel.Defender.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && duel.Game.State.Stack.Count == 0 ? Cast(spark)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Attack = (_, possible, _) => duel.Game.State.TurnNumber == 2
            ? possible.Where(p => p == riverOx || p == rat).Select(p => new AttackDeclaration(p, Duel.P0)).ToList() : NoAttack;
        var dealt = new List<DamageDealt>();
        duel.Game.EventRaised += e => { if (e is DamageDealt d) dealt.Add(d); };
        await duel.RunUntilTurn(3);

        Assert.Equal(17, Life(duel, Duel.P0)); // 3 - 1 and 2 - 1
        Assert.Equal(2, dealt.Where(d => d.TargetCard == hillOx).Sum(d => d.Amount)); // the spark's 3, less 1
        Assert.Equal(Zone.Battlefield, duel.Card(warden).Zone);
    }

    // ------------------------------------------------------------------ shuffling, outside cards, looks and searches

    [Fact]
    public async Task ShuffleFromHandAfterDrawLeavesTheLibraryOneSmaller()
    {
        var duel = new Duel();
        int handAtResolution = -1, libraryAtResolution = -1;
        var churn = duel.InHand(Duel.P0, Make("Churn Thought", "Sorcery", "{0}", null, "Draw two cards, then shuffle a card from your hand into your library.",
            """{"spell":{"effects":[{"draw":2},{"shuffleFromHand":1}],"text":"Draw two cards, then shuffle a card from your hand into your library."}}"""));
        int hand0 = 0, library0 = 0;
        // Counted when the spell resolves: the cleanup step discards down to seven afterwards.
        duel.Game.EventRaised += e =>
        {
            if (e is SpellResolved r && r.Card == churn)
            {
                handAtResolution = duel.Game.State.GetPlayer(Duel.P0).Hand.Count;
                libraryAtResolution = duel.Game.State.GetPlayer(Duel.P0).Library.Count;
            }
        };
        Play(duel, legal =>
        {
            hand0 = duel.Game.State.GetPlayer(Duel.P0).Hand.Count;
            library0 = duel.Game.State.GetPlayer(Duel.P0).Library.Count;
            return Cast(churn)(legal);
        });
        await duel.RunUntilTurn();

        Assert.Equal(hand0 - 1 + 2 - 1, handAtResolution); // the spell left, two drawn, one shuffled back
        Assert.Equal(library0 - 2 + 1, libraryAtResolution); // two drawn, one put in
    }

    [Fact]
    public async Task CastFromOutsideFreeBringsOnlyTheMatchingCardsIntoPlay()
    {
        var watcher = Make("Void Watcher", "Creature — Eldritch Beast", "{4}{U}", "3/3", "", null);
        var ox = Make("Plain Ox", "Creature — Ox", "{2}", "3/3", "", null);
        var duel = new Duel(new[] { watcher, ox });
        var call = duel.InHand(Duel.P0, Make("Summon Call", "Sorcery", "{0}", null, "Cast a free Eldritch card from outside the game.",
            """{"spell":{"effects":[{"castFromOutsideFree":{"subtype":"Eldritch"}}],"text":"Cast a free Eldritch card from outside the game."}}"""));
        var outside = duel.Game.State.GetPlayer(Duel.P0).Outside;
        var watcherId = outside.Single(id => duel.Card(id).Name == "Void Watcher");
        var oxId = outside.Single(id => duel.Card(id).Name == "Plain Ox");
        IReadOnlyList<CardId>? offered = null;
        duel.Attacker.Choose = (_, request) => { offered ??= request.Options.Select(o => o.Id).ToList(); return request.Options.Take(Math.Max(1, request.Min)).Select(o => o.Id).ToList(); };
        Play(duel, Cast(call));
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(watcherId).Zone);
        Assert.Equal(Zone.Outside, duel.Card(oxId).Zone);
        Assert.DoesNotContain(oxId, offered ?? Array.Empty<CardId>());
    }

    [Fact]
    public async Task LookAtLibraryTopRaisesAnEventWithTheLookerTheOwnerAndTheCard()
    {
        var duel = new Duel();
        var peek = duel.InHand(Duel.P0, Make("Peek Down", "Sorcery", "{0}", null, "Look at the top card of target player's library.",
            """{"spell":{"targets":["player"],"effects":[{"lookAtLibraryTop":1,"of":"target"}],"text":"Look at the top card of target player's library."}}"""));
        var looks = new List<LibraryTopLookedAt>();
        duel.Game.EventRaised += e => { if (e is LibraryTopLookedAt l) looks.Add(l); };
        CardId top = default;
        Play(duel, legal => { top = duel.Game.State.GetPlayer(Duel.P1).Library[0]; return Cast(peek)(legal); });
        await duel.RunUntilTurn();

        var look = Assert.Single(looks);
        Assert.Equal(Duel.P0, look.Looker);
        Assert.Equal(Duel.P1, look.Player);
        Assert.Equal(new[] { top }, look.Cards);
    }

    [Fact]
    public async Task SearchWithDifferentNamesOpponentPicksOffersOnlyLands()
    {
        var duel = new Duel();
        var dusk = duel.InHand(Duel.P0, Creature("Dusk Ox", "Ox", "3/3"));
        var search = duel.InHand(Duel.P0, Make("Pick Lands", "Sorcery", "{0}", null, "Search your library for up to four cards with different names. An opponent chooses two of them, and you put those into your hand.",
            """{"spell":{"effects":[{"searchDifferentNamesOpponentPicks":4,"picks":2,"filter":{"types":["land"]},"chooser":"opponents"}],"text":"Search your library for up to four cards with different names. An opponent chooses two of them, and you put those into your hand."}}"""));
        IReadOnlyList<string?>? names = null;
        duel.Attacker.Choose = (_, request) => { names ??= request.Options.Select(o => o.Name).ToList(); return request.Options.Take(1).Select(o => o.Id).ToList(); };
        duel.Defender.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(o => o.Id).ToList();
        bool placed = false;
        Play(duel, Cast(search));
        var act = duel.Attacker.Act;
        duel.Attacker.Act = (view, legal) => { if (!placed) { placed = true; ToLibraryTop(duel, dusk); } return act(view, legal); };
        await duel.RunUntilTurn();

        Assert.NotNull(names);
        Assert.Contains("Forest", names!);
        Assert.DoesNotContain("Dusk Ox", names!);
    }

    [Fact]
    public async Task DiscardChosenShufflesTheCardIntoTheLibraryWithoutADiscardEvent()
    {
        var duel = new Duel();
        var quiet = duel.InHand(Duel.P0, Make("Quiet Thought", "Sorcery", "{0}", null, "Target player chooses a card in their hand. That player shuffles it into their library instead of discarding it.",
            """{"spell":{"targets":["player"],"effects":[{"discardChosen":"target","shuffleInstead":true}],"text":"Target player chooses a card in their hand. That player shuffles it into their library instead of discarding it."}}"""));
        var discards = new List<CardDiscarded>();
        duel.Game.EventRaised += e => { if (e is CardDiscarded d) discards.Add(d); };
        int hand0 = 0, library0 = 0;
        Play(duel, legal =>
        {
            var target = duel.Game.State.GetPlayer(Duel.P1);
            hand0 = target.Hand.Count;
            library0 = target.Library.Count;
            return Cast(quiet)(legal);
        });
        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P1);
        Assert.Empty(discards);
        Assert.Equal(hand0 - 1, player.Hand.Count);
        Assert.Equal(library0 + 1, player.Library.Count);
    }

    [Fact]
    public async Task AnXActivationIsOfferedOnlyWhenACardCostsAtMostYourLands()
    {
        Assert.True(await XAbilityOffered(cheapCard: true)); // a card with mana value 2 and two lands
        Assert.False(await XAbilityOffered(cheapCard: false)); // the only card costs six
    }

    private static async Task<bool> XAbilityOffered(bool cheapCard)
    {
        var duel = new Duel();
        var engine = duel.Add(Duel.P0, Make("Tomb Engine", "Artifact", "{0}", null, "{X}: Exile target card from a graveyard with mana value X.",
            """{"abilities":[{"cost":"{X}","targets":[{"kind":"graveyardCard","controller":"any","filter":{"manaValueIsX":true}}],"effects":[{"exile":"target"}],"text":"{X}: Exile target card from a graveyard with mana value X."}]}"""));
        duel.Lands(Duel.P0, 2);
        duel.InGraveyard(Duel.P1, cheapCard
            ? Make("Small Ox", "Creature — Ox", "{1}{G}", "2/2", "", null)
            : Make("Ember Titan", "Creature — Giant", "{5}{R}", "7/7", "", null));
        bool offered = false, checkedOnce = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!checkedOnce && duel.Game.State.Stack.Count == 0 && duel.Game.State.ActivePlayer == Duel.P0)
            {
                checkedOnce = true;
                offered = Activate(engine)(legal) is not null;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();
        return offered;
    }

    /// <summary>"Counter target spell if you control more creatures than that spell's controller": the count follows the targeted spell's controller.</summary>
    [Theory]
    [InlineData(1, 20)]
    [InlineData(2, 17)]
    public async Task ACountCanFollowTheControllerOfTheTargetedSpell(int theirCreatures, int lifeLeft)
    {
        var duel = new Duel();
        for (int i = 0; i < 2; i++) duel.Add(Duel.P1, Creature($"Dock Hand {i}", "Human", "1/1"));
        for (int i = 0; i < theirCreatures; i++) duel.Add(Duel.P0, Creature($"Field Hand {i}", "Human", "1/1"));
        var bolt = duel.InHand(Duel.P0, Make("Ember Lash", "Instant", "{0}", null, "Ember Lash deals 3 damage to target player.", """{"spell":{"targets":["player"],"effects":[{"damage":3,"to":"target"}],"text":"Ember Lash deals 3 damage to target player."}}"""));
        var veto = duel.InHand(Duel.P1, Make("Crowd Veto", "Instant", "{0}", null, "Counter target spell if you control more creatures than that spell's controller.",
            """{"spell":{"targets":["spell"],"effects":[{"if":{"lessThan":[{"count":{"types":["creature"],"controller":"any"},"controlledBy":"target"},{"count":{"types":["creature"],"controller":"you"}}]},"then":[{"counter":"target"}]}],"text":"Counter target spell if you control more creatures than that spell's controller."}}"""));
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.Count == 1 ? Cast(veto)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        Play(duel, Cast(bolt));
        await duel.RunUntilTurn();

        Assert.Equal(lifeLeft, Life(duel, Duel.P1));
    }
}
