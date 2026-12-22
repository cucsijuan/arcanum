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
/// Vocabulary for a trigger on a creature fighting, a fight spell whose two creatures are chosen as targets, a life loss for the
/// controller of a creature that was destroyed, an activated cost that exiles X cards from the graveyard (X chosen as the cost is paid),
/// two creatures put on the bottom of their owner's library (the owner orders them), a creature blinked face down, a graveyard cast that
/// costs more for each other creature card in the graveyard, a creature that can block a flying Dragon as though it had reach, a creature
/// that can't attack or block unless its controller pays a tax, and a land's mana that can only be spent on a face-down creature spell or
/// to turn a face-down creature face up. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class FightAndMorphManaVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"fight-morph-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ whenever a creature you control fights, it gets a +1/+1 counter

    [Fact]
    public async Task ACreatureYouControlFightsAndGetsACounterFromPitOfRivals()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Pit of Rivals", "Enchantment", "{1}{G}", null,
            "Whenever a creature you control fights, put a +1/+1 counter on it.",
            """{"abilities":[{"trigger":"creatureFights","filter":{"types":["creature"],"controller":"you"},"effects":[{"counters":1,"what":"triggered"}],"text":"Whenever a creature you control fights, put a +1/+1 counter on it."}]}"""));
        var bear = duel.Add(Duel.P0, Make("Ridge Bear", "Creature — Bear", "{2}{G}", "3/3", "", null));
        var small = duel.Add(Duel.P1, Make("Mire Pup", "Creature — Dog", "{1}", "1/1", "", null));
        var brawl = duel.InHand(Duel.P0, Make("Brawl Call", "Sorcery", "{G}", null,
            "Target creature you control fights target creature you don't control.",
            """{"spell":{"targets":["creature:you",{"kind":"creature","controller":"opponent","text":"target creature you don't control"}],"effects":[{"fight":"target","with":"target2"}],"text":"Target creature you control fights target creature you don't control."}}"""));
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bear), request.Legal[1].First(t => t.Card == small) };
        duel.Attacker.Act = (_, legal) => Cast(brawl)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(4, duel.Card(bear).Power); // 3/3 with one +1/+1 counter from the trigger
        Assert.Equal(4, duel.Card(bear).Toughness);
        Assert.Equal(Zone.Graveyard, duel.Card(small).Zone); // the 1/1 died in the fight
    }

    // ------------------------------------------------------------------ destroy a creature: its controller loses 2 life

    [Fact]
    public async Task EachDestroyedControllerLosesLifeWhenTheirCreatureIsDestroyedByTollOfRuin()
    {
        var duel = new Duel();
        var victim = duel.Add(Duel.P1, Make("Frail Guard", "Creature — Guard", "{1}{G}", "2/2", "", null));
        var toll = duel.InHand(Duel.P0, Make("Toll of Ruin", "Sorcery", "{B}", null,
            "Destroy target creature. Its controller loses 2 life.",
            """{"spell":{"targets":["creature"],"effects":[{"destroy":"target"},{"loseLife":2,"who":"eachDestroyedController"}],"text":"Destroy target creature. Its controller loses 2 life."}}"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == victim).Take(1).ToList();
        duel.Attacker.Act = (_, legal) => Cast(toll)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(victim).Zone);
        Assert.Equal(18, duel.Game.State.GetPlayer(Duel.P1).Life); // the destroyed creature's controller lost 2 life
        Assert.Equal(20, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    // ------------------------------------------------------------------ {1}, exile X cards from your graveyard: X +1/+1 counters

    [Fact]
    public async Task AnActivatedCostThatExilesXCardsFromYourGraveyardPaysForXCounters()
    {
        var duel = new Duel();
        var sifter = duel.Add(Duel.P0, Make("Ash Sifter", "Creature — Sifter", "{1}{G}", "2/2",
            "{1}, Exile X cards from your graveyard: Put X +1/+1 counters on this creature.",
            """{"abilities":[{"cost":"{1}, exileGraveyardCards:X","effects":[{"counters":"X","what":"self"}],"text":"{1}, Exile X cards from your graveyard: Put X +1/+1 counters on this creature."}]}"""));
        for (int i = 0; i < 3; i++) duel.InGraveyard(Duel.P0, Make($"Spent Note {i}", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        duel.Lands(Duel.P0, 1); // {1}
        duel.Attacker.Number = (_, request) => 2; // X
        duel.Attacker.Choose = (_, request) => request.Options.Take(2).Select(c => c.Id).ToList(); // the two cards exiled
        bool activated = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!activated && Activate(sifter)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(activated);
        Assert.Equal(4, duel.Card(sifter).Power); // 2/2 with two +1/+1 counters
        Assert.Equal(4, duel.Card(sifter).Toughness);
        Assert.Single(duel.Game.State.GetPlayer(Duel.P0).Graveyard); // one of the three cards is left
    }

    // ------------------------------------------------------------------ put two target creatures on the bottom of their owners' libraries: the owner orders them

    [Fact]
    public async Task TwoCreaturesPutOnTheBottomAreOrderedByTheirOwnerAndEndTheLibrary()
    {
        var duel = new Duel();
        var first = duel.Add(Duel.P1, Make("Tomb Walker", "Creature — Zombie", "{1}", "1/1", "", null));
        var second = duel.Add(Duel.P1, Make("Tomb Sentinel", "Creature — Zombie", "{1}", "1/1", "", null));
        var burial = duel.InHand(Duel.P0, Make("Twin Burial", "Sorcery", "{U}", null,
            "Put two target creatures on the bottom of their owners' libraries.",
            """{"spell":{"targets":["creature","creature"],"effects":[{"toLibrary":"eachTarget","bottom":true}],"text":"Put two target creatures on the bottom of their owners' libraries."}}"""));
        duel.Add(Duel.P0, GenericCards.Island);
        string? prompt = null;
        duel.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == first), request.LegalAt(1).First(t => t.Card == second) };
        duel.Defender.Choose = (_, request) =>
        {
            prompt ??= request.Prompt;
            return request.Options.Take(1).Select(c => c.Id).ToList(); // the owner puts the first card it picks deepest
        };
        duel.Attacker.Act = (_, legal) => Cast(burial)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        var library = duel.Game.State.GetPlayer(Duel.P1).Library;
        Assert.NotNull(prompt);
        Assert.Contains("bottom", prompt!); // the owner was asked to order the cards on the bottom
        Assert.Contains("(first goes deepest)", prompt!);
        Assert.Equal(Zone.Library, duel.Card(first).Zone);
        Assert.Equal(Zone.Library, duel.Card(second).Zone);
        Assert.Equal(new[] { second, first }, library.TakeLast(2)); // the first card the owner picks ends deepest
    }

    // ------------------------------------------------------------------ exile this creature, then return it face down

    [Fact]
    public async Task ATideShifterBlinkedFaceDownIsATwoByTwoFaceDownCreature()
    {
        var duel = new Duel();
        var tide = duel.Add(Duel.P0, Make("Tide Shifter", "Creature — Shifter", "{2}{U}", "3/3",
            "Morph {2}{U}\n{1}: Exile this creature, then return it to the battlefield face down.",
            """{"abilities":[{"cost":"{1}","effects":[{"blink":"self","faceDown":true}],"text":"{1}: Exile this creature, then return it to the battlefield face down."}]}""", "Morph"));
        duel.Lands(Duel.P0, 1); // {1}
        bool activated = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (!activated && Activate(tide)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        var faceDown = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.TurnedFaceDown).ToList();
        Assert.True(activated);
        Assert.Single(faceDown); // the creature came back face down
        Assert.Equal(2, faceDown[0].Power);
        Assert.Equal(2, faceDown[0].Toughness);
    }

    // ------------------------------------------------------------------ cast from your graveyard: {1} more for each other creature card in your graveyard

    [Fact]
    public async Task GallowsRevenantCanBeCastFromTheGraveyardOnlyWhenItsExtraCostIsPaid()
    {
        async Task<(bool Castable, Zone Zone)> Play(int forests)
        {
            var duel = new Duel();
            var revenant = duel.InGraveyard(Duel.P0, Make("Gallows Revenant", "Creature — Zombie", "{1}{B}{B}", "3/2",
                "You may cast this card from your graveyard. It costs {1} more to cast this way for each other creature card in your graveyard.",
                """{"graveyardCastIf":{"all":[]},"graveyardCastMoreFor":{"graveyard":{"types":["creature"],"other":true}}}"""));
            duel.InGraveyard(Duel.P0, Make("Grave Hound", "Creature — Dog", "{1}", "1/1", "", null));
            duel.InGraveyard(Duel.P0, Make("Grave Mite", "Creature — Insect", "{1}", "1/1", "", null));
            duel.Add(Duel.P0, GenericCards.Swamp);
            duel.Add(Duel.P0, GenericCards.Swamp);
            for (int i = 0; i < forests; i++) duel.Add(Duel.P0, GenericCards.Forest);
            bool? castable = null; // the first check, in the precombat main phase before anything is spent
            duel.Attacker.Act = (view, legal) =>
            {
                if (duel.Game.State.Stack.Count > 0 || duel.Card(revenant).Zone != Zone.Graveyard || view.Step != Step.PrecombatMain) return PassPriority.Instance;
                castable ??= Cast(revenant)(legal) is not null;
                return Cast(revenant)(legal) ?? PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (castable ?? false, duel.Card(revenant).Zone);
        }

        var short4 = await Play(forests: 2); // {3}{B}{B} needs five lands: four is one short
        Assert.False(short4.Castable);
        Assert.Equal(Zone.Graveyard, short4.Zone);

        var full5 = await Play(forests: 3);
        Assert.True(full5.Castable);
        Assert.Equal(Zone.Battlefield, full5.Zone);
    }

    // ------------------------------------------------------------------ can block as though it had reach, but only Dragons

    [Fact]
    public async Task WyrmStalkerCanBlockOnlyTheFlyingDragonAsThoughItHadReach()
    {
        var duel = new Duel();
        var stalker = duel.Add(Duel.P1, Make("Wyrm Stalker", "Creature — Stalker", "{1}{G}", "2/2",
            "This creature can block Dragons as though it had reach.",
            """{"blocksAsThoughReach":{"subtype":"Dragon"}}"""));
        var wyrm = duel.Add(Duel.P0, Make("Sky Wyrm", "Creature — Dragon", "{3}{R}", "3/3", "Flying", null, "Flying"));
        var hawk = duel.Add(Duel.P0, Make("Sky Hawk", "Creature — Bird", "{1}{R}", "1/1", "Flying", null, "Flying"));
        duel.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        await duel.RunUntilTurn();

        var request = duel.Defender.LastBlockRequest!;
        Assert.Contains(wyrm, request.CanBlock[stalker]); // the flying Dragon can be blocked by it
        Assert.DoesNotContain(hawk, request.CanBlock[stalker]); // the flying non-Dragon can't
    }

    // ------------------------------------------------------------------ can't attack or block unless its controller pays {2}

    [Fact]
    public async Task TuskedBruteAttacksOnlyWhenItsAttackTaxIsPaid()
    {
        async Task<(int Life, bool Paid)> Play(int mountains)
        {
            var duel = new Duel();
            var brute = duel.Add(Duel.P0, Make("Tusked Brute", "Creature — Boar", "{4}{G}", "5/5",
                "This creature can't attack or block unless you pay {2}.", """{"attackOrBlockCost":2}"""));
            var lands = Enumerable.Range(0, mountains).Select(_ => duel.Add(Duel.P0, GenericCards.Mountain)).ToList();
            duel.Attacker.Attack = (_, attackers, defenders) => attackers.Contains(brute) ? new[] { new AttackDeclaration(brute, defenders[0]) } : Array.Empty<AttackDeclaration>();
            await duel.RunUntilTurn();
            return (duel.Game.State.GetPlayer(Duel.P1).Life, lands.All(l => duel.Card(l).Tapped));
        }

        var unpaid = await Play(mountains: 0);
        Assert.Equal(20, unpaid.Life); // without {2} the 5/5 never attacked: no damage

        var paid = await Play(mountains: 2);
        Assert.True(paid.Paid); // the two lands paid the tax
        Assert.Equal(15, paid.Life); // the unblocked 5/5 dealt 5
    }

    [Fact]
    public async Task TuskedBruteBlocksOnlyWhenItsBlockTaxIsPaid()
    {
        var duel = new Duel();
        var brute = duel.Add(Duel.P1, Make("Tusked Brute", "Creature — Boar", "{4}{G}", "5/5",
            "This creature can't attack or block unless you pay {2}.", """{"attackOrBlockCost":2}"""));
        var lands = Enumerable.Range(0, 2).Select(_ => duel.Add(Duel.P1, GenericCards.Forest)).ToList();
        var attacker = duel.Add(Duel.P0, Make("Gate Runner", "Creature — Runner", "{1}{G}", "2/2", "", null));
        bool? paid = null;
        duel.Attacker.Attack = (_, attackers, defenders) => attackers.Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Defender.Block = (_, request) => request.CanBlock[brute].Contains(attacker)
            ? new[] { new BlockDeclaration(brute, attacker) }
            : Array.Empty<BlockDeclaration>();
        duel.Attacker.Act = (_, _) =>
        {
            // read the lands after combat damage, before the defender's own untap step at the start of turn 2
            if (paid is null && duel.Card(attacker).Zone == Zone.Graveyard) paid = lands.All(l => duel.Card(l).Tapped);
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(attacker).Zone); // the 5/5 blocked the 2/2 and killed it
        Assert.Equal(Zone.Battlefield, duel.Card(brute).Zone);
        Assert.True(paid); // the two lands paid the block tax
        Assert.Equal(20, duel.Game.State.GetPlayer(Duel.P1).Life); // the attacker was blocked, so no damage
    }

    // ------------------------------------------------------------------ mana that can only be spent on a face-down creature spell, or to turn one face up

    [Fact]
    public async Task MaskWeaverManaPaysToTurnAMorphFaceUpButNotForANormalCreature()
    {
        var duel = new Duel();
        var weaver = duel.Add(Duel.P0, Make("Mask Weaver", "Creature — Weaver", "{1}{G}", "1/1",
            "{T}: Add {C}. Spend this mana only to cast a face-down creature spell, pay a mana cost that includes {X} for a face-down creature, or turn a face-down creature face up.",
            """{"extraMana":[{"types":"{C}","onlyFor":{"faceDown":true},"forMorph":true}]}"""));
        var pup = duel.Add(Duel.P0, Make("Veiled Pup", "Creature — Dog", "{2}{U}", "2/2", "Morph {1}", null, "Morph"));
        duel.Card(pup).TurnedFaceDown = true; // a face-down creature with morph {1}
        var rat = duel.InHand(Duel.P0, Make("Bare Rat", "Creature — Rat", "{1}", "1/1", "", null));
        bool? ratCastable = null;
        bool turned = false;
        duel.Attacker.Act = (view, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || view.Step != Step.PrecombatMain) return PassPriority.Instance;
            ratCastable ??= Cast(rat)(legal) is not null; // checked before any mana is spent
            if (!turned && legal.OfType<TurnFaceUp>().FirstOrDefault(t => t.Card == pup) is { } up)
            {
                turned = true;
                return up;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(ratCastable); // the {C} can't pay for a normal creature spell
        Assert.True(turned); // the turn-face-up action was offered for the morph cost
        Assert.False(duel.Card(pup).TurnedFaceDown); // the face-down creature was turned face up
        Assert.True(duel.Card(weaver).Tapped); // Mask Weaver's {C} paid the morph cost
    }
}
