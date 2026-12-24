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
/// Vocabulary for a creature that can't be blocked unless all creatures of the defending player block it, a creature that can't attack unless its controller
/// returns an enchantment, a token that enters blocking the attacker its source blocks, a spell that gives an opponent's spell to its controller in exchange for
/// a creature, a creature that goes to the library with the creature blocking it, a sacrifice into random piles, a card-level draw limit, a creature that can't
/// block this combat, the costs that tap or sacrifice other creatures and remove counters, and a sacrifice of X other creatures for X graveyard creature cards.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class BlockAndExchangeVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"block-exchange-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>"This creature can't be blocked unless all creatures defending player controls block it.": blocked by both of the defending player's two creatures,
    /// the attack is legal and no damage reaches the player.</summary>
    [Fact]
    public async Task ACreatureBlockedByAllTheDefendersCreaturesIsLegal()
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P0, Make("Wall Breaker", "Creature — Bear", "{1}", "2/2", "This creature can't be blocked unless all creatures defending player controls block it.", """
            { "cantBeBlockedUnlessAllBlock": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "This creature can't be blocked unless all creatures defending player controls block it." }] }
            """));
        var first = duel.Add(Duel.P1, Bear("Guard One"));
        var second = duel.Add(Duel.P1, Bear("Guard Two"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(first, attacker), new BlockDeclaration(second, attacker) };

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P1));
    }

    /// <summary>The same creature blocked by only one of the defending player's two creatures: that block is illegal, so the declaration is refused.</summary>
    [Fact]
    public async Task ACreatureBlockedByOnlyOneOfTheDefendersTwoCreaturesIsIllegal()
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P0, Make("Wall Breaker", "Creature — Bear", "{1}", "2/2", "This creature can't be blocked unless all creatures defending player controls block it.", """
            { "cantBeBlockedUnlessAllBlock": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "This creature can't be blocked unless all creatures defending player controls block it." }] }
            """));
        var first = duel.Add(Duel.P1, Bear("Guard One"));
        duel.Add(Duel.P1, Bear("Guard Two"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(first, attacker) };

        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
    }

    /// <summary>The same creature left unblocked: the attack is legal and deals its damage to the player.</summary>
    [Fact]
    public async Task AnUnblockedCreatureWithThisRestrictionDealsItsDamage()
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P0, Make("Wall Breaker", "Creature — Bear", "{1}", "2/2", "This creature can't be blocked unless all creatures defending player controls block it.", """
            { "cantBeBlockedUnlessAllBlock": true, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "This creature can't be blocked unless all creatures defending player controls block it." }] }
            """));
        duel.Add(Duel.P1, Bear("Guard One"));
        duel.Add(Duel.P1, Bear("Guard Two"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"This creature can't attack unless you return an enchantment you control to its owner's hand.": attacking returns the enchantment to hand as the
    /// cost, and the creature deals its damage.</summary>
    [Fact]
    public async Task AttackingReturnsAnEnchantmentToHandAsTheCost()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Gated Bear", "Creature — Bear", "{1}", "2/2", "This creature can't attack unless you return an enchantment you control to its owner's hand.", """
            { "attackCostReturn": { "types": ["enchantment"] }, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "This creature can't attack unless you return an enchantment you control to its owner's hand." }] }
            """));
        var charm = duel.Add(Duel.P0, Make("Glass Charm", "Enchantment", "{0}", null, "", null));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Hand, duel.Card(charm).Zone);
        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>The same creature without an enchantment to return: it is not offered to attack at all.</summary>
    [Fact]
    public async Task WithoutAnEnchantmentToReturnTheCreatureCantAttack()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Gated Bear", "Creature — Bear", "{1}", "2/2", "This creature can't attack unless you return an enchantment you control to its owner's hand.", """
            { "attackCostReturn": { "types": ["enchantment"] }, "abilities": [{ "static": { "affects": "self", "pump": [0, 0] }, "text": "This creature can't attack unless you return an enchantment you control to its owner's hand." }] }
            """));
        var offered = false;
        duel.Attacker.Attack = (_, possible, defenders) =>
        {
            offered |= possible.Contains(bear);
            return possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        };

        await duel.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal(20, Life(duel, Duel.P1));
    }

    /// <summary>"Whenever this creature blocks a creature, create a 1/2 white Soldier creature token that's blocking that creature.": the token enters blocking the
    /// attacker, and its combat damage kills the 1/1 attacker, since the blocker deals none.</summary>
    [Fact]
    public async Task ATokenThatEntersBlockingTheAttackerDealsCombatDamageToIt()
    {
        var duel = new Duel();
        var sentry = duel.Add(Duel.P1, Make("Sentry Guard", "Creature — Wall", "{1}", "0/4", "Whenever this creature blocks a creature, create a 1/2 white Soldier creature token that's blocking that creature.", """
            { "abilities": [{ "trigger": "blocks", "effects": [{ "tokens": 1, "token": { "name": "Plain Soldier", "types": "Creature — Soldier", "power": 1, "toughness": 2, "colors": ["W"] }, "blockingTriggered": true }], "text": "Whenever this creature blocks a creature, create a 1/2 white Soldier creature token that's blocking that creature." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Plain Bear", "1/1"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, request) => request.Attackers.Contains(bear) ? new[] { new BlockDeclaration(sentry, bear) } : Array.Empty<BlockDeclaration>();

        await duel.RunUntilTurn();

        var soldier = duel.Game.State.Battlefield.Select(duel.Card).Single(c => c.Name == "Plain Soldier");
        Assert.Equal(Duel.P1, soldier.Controller);
        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
    }

    /// <summary>"Whenever an opponent casts a spell, you may exchange control of this creature and that spell.": accepted, the creature goes to the opponent and the
    /// spell comes to its controller, who draws from it; declined, nothing changes and the caster draws.</summary>
    [Theory]
    [InlineData(true)] // accepted: the spell resolves under the creature's controller, who draws a card
    [InlineData(false)] // declined: the spell resolves under its caster, who draws a card
    public async Task AnOpponentsSpellIsExchangedForTheCreatureWhenAccepted(bool accepted)
    {
        var duel = new Duel();
        var chimera = duel.Add(Duel.P0, Make("Swap Chimera", "Creature — Chimera", "{2}{U}", "3/3", "Whenever an opponent casts a spell, you may exchange control of this creature and that spell.", """
            { "abilities": [{ "trigger": "anyPlayerCastsSpell", "filter": { "controller": "opponent" }, "effects": [{ "gainControlOfSpell": "triggered", "inExchangeFor": "self" }], "text": "Whenever an opponent casts a spell, you may exchange control of this creature and that spell." }] }
            """));
        var spell = duel.InHand(Duel.P1, Make("Quiet Draw", "Instant", "{0}", null, "Draw a card.", """
            { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
            """));
        duel.Defender.Act = Steps(Cast(spell));
        duel.Attacker.YesNo = (_, _) => accepted;

        await duel.RunUntilTurn();

        Assert.Equal(accepted ? Duel.P1 : Duel.P0, duel.Card(chimera).Controller);
        Assert.Equal(accepted ? 1 : 0, HandSize(duel, Duel.P0));
        Assert.Equal(accepted ? 0 : 1, HandSize(duel, Duel.P1));
    }

    /// <summary>"{0}: Put this creature and each creature blocking or blocked by it on top of their owners' libraries, then those players shuffle.": the creature
    /// blocking the source goes to its owner's library too, so no combat damage is dealt by either.</summary>
    [Fact]
    public async Task TheCreatureBlockingTheSourceGoesToItsOwnersLibraryToo()
    {
        var duel = new Duel();
        var keeper = duel.Add(Duel.P0, Make("Vortex Keeper", "Creature — Elemental", "{1}{U}", "2/2", "{0}: Put this creature and each creature blocking or blocked by it on top of their owners' libraries, then those players shuffle.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "selfAndBlockedOnTopThenShuffle": true, "andBlocking": true }], "text": "{0}: Put this creature and each creature blocking or blocked by it on top of their owners' libraries, then those players shuffle." }] }
            """));
        var blocker = duel.Add(Duel.P1, Bear("Plain Bear"));
        var blocked = false;
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(keeper) ? new[] { new AttackDeclaration(keeper, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) =>
        {
            blocked = true;
            return new[] { new BlockDeclaration(blocker, keeper) };
        };
        // Activated once, and only once the creature is blocked, in the declare blockers step.
        var activated = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (blocked && !activated && Ability(keeper, 0)(legal) is { } action)
            {
                activated = true;
                return action;
            }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Library, Zone.Library), (duel.Card(keeper).Zone, duel.Card(blocker).Zone));
        Assert.Contains(keeper, duel.Game.State.GetPlayer(Duel.P0).Library);
        Assert.Contains(blocker, duel.Game.State.GetPlayer(Duel.P1).Library);
        Assert.Equal(20, Life(duel, Duel.P1));
    }

    /// <summary>"Starting with you, each player separates all permanents they control into three piles. Then each player chooses one of their piles at random and
    /// sacrifices those permanents.": each player sacrifices exactly one of the piles they made, and keeps the permanents of the other two.</summary>
    [Fact]
    public async Task EachPlayerSacrificesOneRandomPileOfThree()
    {
        var duel = new Duel();
        var mine = Enumerable.Range(0, 4).Select(_ => duel.Add(Duel.P0, Bear("Pile Bear"))).ToList();
        var theirs = Enumerable.Range(0, 3).Select(_ => duel.Add(Duel.P1, Bear("Rival Pile Bear"))).ToList();
        var mySplit = new List<List<CardId>>();
        var theirSplit = new List<List<CardId>>();
        duel.Attacker.Choose = (_, request) => NextPile(mySplit, request);
        duel.Defender.Choose = (_, request) => NextPile(theirSplit, request);
        var spell = duel.InHand(Duel.P0, Make("Split Fortunes", "Sorcery", "{0}", null, "Starting with you, each player separates all permanents they control into three piles. Then each player chooses one of their piles at random and sacrifices those permanents.", """
            { "spell": { "effects": [{ "eachPlayerSacrificesRandomPile": 3 }], "text": "Starting with you, each player separates all permanents they control into three piles. Then each player chooses one of their piles at random and sacrifices those permanents." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.All(mine.Concat(theirs), id => Assert.Contains(duel.Card(id).Zone, new[] { Zone.Battlefield, Zone.Graveyard }));
        Assert.True(PileSets(mySplit, mine).Any(pile => pile.SetEquals(SacrificedFrom(duel, mine))));
        Assert.True(PileSets(theirSplit, theirs).Any(pile => pile.SetEquals(SacrificedFrom(duel, theirs))));
    }

    /// <summary>The permanents of <paramref name="cards"/> that were sacrificed (in the graveyard).</summary>
    private static HashSet<CardId> SacrificedFrom(Duel duel, IEnumerable<CardId> cards) =>
        cards.Where(id => duel.Card(id).Zone == Zone.Graveyard).ToHashSet();

    /// <summary>The piles a player made, with the permanents left over as the last pile.</summary>
    private static List<HashSet<CardId>> PileSets(List<List<CardId>> made, IEnumerable<CardId> all)
    {
        var sets = made.Select(pile => pile.ToHashSet()).ToList();
        sets.Add(all.Where(id => !made.Any(pile => pile.Contains(id))).ToHashSet());
        return sets;
    }

    /// <summary>The first pile takes two of the permanents left, the next takes one, and the rest make the last pile.</summary>
    private static IReadOnlyList<CardId> NextPile(List<List<CardId>> made, CardChoiceRequest request)
    {
        var pile = request.Options.Take(made.Count == 0 ? 2 : 1).Select(c => c.Id).ToList();
        made.Add(pile);
        return pile;
    }

    /// <summary>"Players can't draw more than one card each turn." (a card-level flag): a spell that draws two cards draws only one that turn.</summary>
    [Fact]
    public async Task ADrawTwoSpellDrawsOnlyOneCardWhilePlayersDrawAtMostOne()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ledger Spirit", "Creature — Spirit", "{2}{W}", "2/2", "Each player can't draw more than one card each turn.", """
            { "playersDrawAtMostOne": true }
            """));
        var spell = duel.InHand(Duel.P0, Make("Double Read", "Sorcery", "{0}", null, "Draw two cards.", """
            { "spell": { "effects": [{ "draw": 2 }], "text": "Draw two cards." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(1, HandSize(duel, Duel.P0));
    }

    /// <summary>"Target creature can't block this combat.": the targeted creature is not allowed to block, so the attacker it would have blocked is unblocked.</summary>
    [Fact]
    public async Task TheTargetCantBlockThisCombat()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        var blocker = duel.Add(Duel.P1, Bear("Plain Bear"));
        var spell = duel.InHand(Duel.P0, Make("Pin Down", "Instant", "{0}", null, "Target creature can't block this combat.", """
            { "spell": { "targets": [{ "kind": "creature", "text": "target creature" }], "effects": [{ "cantBlockThisCombat": "target" }], "text": "Target creature can't block this combat." } }
            """));
        var attacked = false;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == blocker)).ToList();
        duel.Attacker.Attack = (_, possible, defenders) =>
        {
            if (!possible.Contains(bear)) return Array.Empty<AttackDeclaration>();
            attacked = true;
            return new[] { new AttackDeclaration(bear, defenders[0]) };
        };
        // Cast once the attack is declared, so "this combat" is the combat it is in.
        duel.Attacker.Act = (_, legal) =>
        {
            if (attacked && Cast(spell)(legal) is { } action) return action;
            return PassPriority.Instance;
        };
        // Never asked: the blocker is not a creature that can block, so the defender gets no block choice at all.
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, bear) };

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"As an additional cost, sacrifice another creature": "sacrifice:creature:other" is an error, because "sacrifice:" already means another creature.</summary>
    [Fact]
    public void AnotherCreatureSacrificeWithAnOtherLimitIsAnError()
    {
        Assert.Throws<FormatException>(() => CardScriptParser.Parse("""
            { "abilities": [{ "cost": "{0}, sacrifice:creature:other", "effects": [{ "draw": 1 }], "text": "{0}, Sacrifice another creature: Draw a card." }] }
            """));
    }

    /// <summary>"{0}, Sacrifice a creature: Draw a card.": "sacrifice:creature" is the plain form and parses.</summary>
    [Fact]
    public void ASacrificeOfACreatureParses()
    {
        var card = Make("Fodder Caller", "Creature — Bear", "{1}", "1/1", "{0}, Sacrifice a creature: Draw a card.", """
            { "abilities": [{ "cost": "{0}, sacrifice:creature", "effects": [{ "draw": 1 }], "text": "{0}, Sacrifice a creature: Draw a card." }] }
            """);

        Assert.Equal("Fodder Caller", card.Name);
    }

    /// <summary>"{0}, Tap another untapped creature you control: This creature gets +1/+1 until end of turn.": with only the source itself untapped, the ability is
    /// not legal.</summary>
    [Fact]
    public async Task TappingAnotherCreatureNeedsAnotherUntappedCreature()
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, Make("Rally Bear", "Creature — Bear", "{1}", "2/2", "{0}, Tap another untapped creature you control: This creature gets +1/+1 until end of turn.", """
            { "abilities": [{ "cost": "{0}, tapPermanents:1:creature", "tapFilter": { "types": ["creature"], "other": true }, "effects": [{ "pump": [1, 1], "what": "self" }], "text": "{0}, Tap another untapped creature you control: This creature gets +1/+1 until end of turn." }] }
            """));
        // The other creature attacks, which taps it (no vigilance): from then on the source is the only untapped creature.
        var other = duel.Add(Duel.P0, Bear("Attacking Bear"));
        var attacked = false;
        var offered = false;
        duel.Attacker.Attack = (_, possible, defenders) =>
        {
            if (!possible.Contains(other)) return Array.Empty<AttackDeclaration>();
            attacked = true;
            return new[] { new AttackDeclaration(other, defenders[0]) };
        };
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= attacked && Ability(source, 0)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.True(duel.Card(other).Tapped);
        Assert.False(offered);
        Assert.False(duel.Card(source).Tapped);
    }

    /// <summary>The same ability with another untapped creature: that creature is tapped as the cost, and the source is not.</summary>
    [Fact]
    public async Task TappingAnotherCreatureTapsThatCreatureAndNotTheSource()
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, Make("Rally Bear", "Creature — Bear", "{1}", "2/2", "{0}, Tap another untapped creature you control: This creature gets +1/+1 until end of turn.", """
            { "abilities": [{ "cost": "{0}, tapPermanents:1:creature", "tapFilter": { "types": ["creature"], "other": true }, "effects": [{ "pump": [1, 1], "what": "self" }], "text": "{0}, Tap another untapped creature you control: This creature gets +1/+1 until end of turn." }] }
            """));
        var other = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Act = Steps(Ability(source, 0));

        await duel.RunUntilTurn();

        Assert.True(duel.Card(other).Tapped);
        Assert.False(duel.Card(source).Tapped);
    }

    /// <summary>"{0}, Sacrifice X other creatures: Return X target creature cards from your graveyard to the battlefield.": with X at two, two other creatures are
    /// sacrificed and the two targeted cards return.</summary>
    [Fact]
    public async Task SacrificingXOtherCreaturesReturnsXCreatureCards()
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P0, Make("Grave Warden", "Creature — Zombie", "{3}{B}", "3/3", "{0}, Sacrifice X other creatures: Return X target creature cards from your graveyard to the battlefield.", """
            { "abilities": [{ "cost": "{0}, sacrifice:creature*X", "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] }, "countOf": "X", "text": "X target creature cards from your graveyard" }], "effects": [{ "reanimate": "eachTarget" }], "text": "{0}, Sacrifice X other creatures: Return X target creature cards from your graveyard to the battlefield." }] }
            """));
        var fodderA = duel.Add(Duel.P0, Bear("Fodder Bear"));
        var fodderB = duel.Add(Duel.P0, Bear("Fodder Bear"));
        var graveA = PutInGraveyard(duel, Duel.P0, Bear("Grave Bear"));
        var graveB = PutInGraveyard(duel, Duel.P0, Bear("Grave Bear"));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Act = Steps(Ability(warden, 0));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Battlefield, Zone.Graveyard, Zone.Graveyard, Zone.Battlefield),
            (duel.Card(graveA).Zone, duel.Card(graveB).Zone, duel.Card(fodderA).Zone, duel.Card(fodderB).Zone, duel.Card(warden).Zone));
    }

    /// <summary>"{1}, Remove a counter from a permanent you control: Draw a card.": the only counter is on an artifact that sacrifices itself for mana, and the only
    /// mana is from that artifact, so the ability is not legal: removing the counter needs the artifact to stay.</summary>
    [Fact]
    public async Task TheCounterCantBeRemovedWhenThePaymentWouldSacrificeItsArtifact()
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, Make("Counter Bear", "Creature — Bear", "{1}", "2/2", "{1}, Remove a counter from a permanent you control: Draw a card.", """
            { "abilities": [{ "cost": "{1}, removeCounterFrom:permanent", "effects": [{ "draw": 1 }], "text": "{1}, Remove a counter from a permanent you control: Draw a card." }] }
            """));
        var relic = duel.Add(Duel.P0, Make("Charged Relic", "Artifact", "{0}", null, "{T}, Sacrifice this artifact: Add one mana of any color.", """
            { "abilities": [{ "cost": "{T}, sacrifice", "effects": [{ "addManaAnyColor": 1 }], "text": "{T}, Sacrifice this artifact: Add one mana of any color." }] }
            """));
        duel.Card(relic).Counters[CounterKind.PlusOnePlusOne] = 1;
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= Ability(source, 0)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal(Zone.Battlefield, duel.Card(relic).Zone);
        Assert.Equal(1, duel.Card(relic).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    /// <summary>The same ability with a land too: the land pays the {1}, the counter comes off the artifact, and the artifact stays on the battlefield.</summary>
    [Fact]
    public async Task WithALandTheCounterIsRemovedAndTheArtifactStays()
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, Make("Counter Bear", "Creature — Bear", "{1}", "2/2", "{1}, Remove a counter from a permanent you control: Draw a card.", """
            { "abilities": [{ "cost": "{1}, removeCounterFrom:permanent", "effects": [{ "draw": 1 }], "text": "{1}, Remove a counter from a permanent you control: Draw a card." }] }
            """));
        var relic = duel.Add(Duel.P0, Make("Charged Relic", "Artifact", "{0}", null, "{T}, Sacrifice this artifact: Add one mana of any color.", """
            { "abilities": [{ "cost": "{T}, sacrifice", "effects": [{ "addManaAnyColor": 1 }], "text": "{T}, Sacrifice this artifact: Add one mana of any color." }] }
            """));
        var mountain = duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Card(relic).Counters[CounterKind.PlusOnePlusOne] = 1;
        duel.Attacker.Act = Steps(Ability(source, 0));

        await duel.RunUntilTurn();

        Assert.True(duel.Card(mountain).Tapped);
        Assert.Equal(Zone.Battlefield, duel.Card(relic).Zone);
        Assert.Equal(0, duel.Card(relic).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
        Assert.Equal(1, HandSize(duel, Duel.P0));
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
}
