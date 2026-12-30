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
using Arcanum.Engine.Rules;
using Arcanum.Engine.State;
using Arcanum.Engine.Views;

namespace Arcanum.Data.Tests;

/// <summary>
/// Script vocabulary of the guild precinct block's cards: coin flips and rolls, names and sweeps, planeswalkers and graveyards, counters,
/// auras and lands. Cards are invented, built from JSON scripts, and played in a small two-player game.
/// </summary>
public class PrecinctsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"precincts-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["loyalty"] = typeLine.Contains("Planeswalker") ? "5" : null,
            ["colors"] = colors ?? new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    /// <summary>A two-player game: player 0 (the attacker seat) and player 1 (the defender seat), with lands only in the libraries.</summary>
    private sealed class Duel
    {
        public static readonly PlayerId P0 = new(0), P1 = new(1);

        public Seat Attacker { get; } = new();
        public Seat Defender { get; } = new();
        public Game Game { get; }

        /// <summary>The attacker's library: forests unless a test gives its own cards (the library is shuffled when the game starts), and its sideboard.</summary>
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, IReadOnlyList<CardDefinition>? sideboard = null, ulong seed = 1)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = seed, StartingPlayer = P0, StartingHandSize = 0 }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands, Sideboard: sideboard),
                new PlayerSetup("Defender", Defender, lands),
            });
        }

        public CardId Add(PlayerId owner, CardDefinition card) => Game.SetupPermanent(owner, card);

        public CardId InHand(PlayerId owner, CardDefinition card) => Game.SetupInHand(owner, card);

        /// <summary>Puts a card straight into its owner's graveyard or exile before the game starts.</summary>
        public CardId InZone(PlayerId owner, CardDefinition card, Zone zone)
        {
            var id = InHand(owner, card);
            var player = Game.State.GetPlayer(owner);
            player.Hand.Remove(id);
            (zone == Zone.Graveyard ? player.Graveyard : player.Exile).Add(id);
            Card(id).Zone = zone;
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

    /// <summary>Chooses the target for each spec: the given card for that spec, or none when the spec gets null.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Pick(params CardId?[] cards) =>
        (_, request) => cards.Select((card, i) => card is null ? default : request.LegalAt(i).FirstOrDefault(t => t.Card == card)).ToList();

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

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static Player Me(Duel duel) => duel.Game.State.GetPlayer(Duel.P0);

    /// <summary>A free sorcery or instant with this spell object (for example <c>{"effects": [...]}</c>), its mana cost {0}.</summary>
    private static CardDefinition Spell(string name, string body, string type = "Sorcery") => Make(name, type, "{0}", null, "Spell.", """{"spell": """ + body + "}");

    /// <summary>The ability of a permanent, as a player action: a scripted ability or a mana ability of a land or a mana source.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Use(CardId source) => legal =>
        (PlayerAction?)legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source)
        ?? legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source);

    /// <summary>A mana ability of a permanent that produces this color, or else its scripted ability.</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> UseFor(CardId source, ManaType type) => legal =>
        (PlayerAction?)legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source && a.Type == type)
        ?? legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    // ------------------------------------------------------------------ coins, rolls and names

    /// <summary>"Flip a coin for each creature that isn't a Demon, Devil, or Imp. Destroy each creature whose coin comes up tails": the bears are flipped, the Demon and the Imp are not.</summary>
    [Fact]
    public async Task EachCreatureThatIsNotADemonIsFlippedAndTheTailsOnesAreDestroyed()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        for (int i = 0; i < 4; i++) duel.Add(Duel.P0, GenericCards.Forest);
        var ownBear = duel.Add(Duel.P0, Bear());
        var otherBear = duel.Add(Duel.P1, Bear());
        var imp = duel.Add(Duel.P1, Make("Smoke Imp", "Creature — Imp", "{1}", "1/1", "", null));
        var harrower = duel.InHand(Duel.P0, Make("Ashen Harrower", "Legendary Creature — Demon", "{4}{B}{R}", "6/6", "Flying, trample. When this enters, flip a coin for each creature that isn't a Demon, Devil, or Imp. Destroy each creature whose coin came up tails.", """
            {"abilities":[{"trigger":"enters","effects":[{"flipCoinForEach":{"types":["creature"],"controller":"any","notSubtypes":["Demon","Devil","Imp"]},"tails":[{"destroy":"found"}]}],"text":"When this enters, flip a coin for each creature that isn't a Demon, Devil, or Imp. Destroy each creature whose coin came up tails."}]}
            """, null, "Flying", "Trample"));
        var events = new List<GameEvent>();
        duel.Game.EventRaised += events.Add;
        duel.Attacker.Act = Steps(Cast(harrower));
        await duel.RunUntilTurn();
        var flips = events.OfType<ChoiceMade>().Where(e => e.Choice is "heads" or "tails").ToList();
        Assert.Equal(2, flips.Count);
        Assert.True(flips.Select(f => f.Card).ToHashSet().SetEquals(new[] { ownBear, otherBear }));
        Assert.All(flips, f => Assert.Equal(f.Choice == "tails" ? Zone.Graveyard : Zone.Battlefield, duel.Card(f.Card).Zone));
        Assert.Equal((Zone.Battlefield, Zone.Battlefield), (duel.Card(imp).Zone, duel.Card(harrower).Zone));
    }

    /// <summary>"X target creatures that share a creature type" with many creatures of many types: the possible X is found at once (a type with enough members), without trying every order.</summary>
    [Fact]
    public async Task ManyTargetsThatShareACreatureTypeAreFoundWithoutTryingEveryOrder()
    {
        var duel = new Duel();
        for (int i = 0; i < 14; i++) duel.Add(Duel.P0, GenericCards.Island);
        // Two overlapping types with ten members each, and a third with three.
        for (int i = 0; i < 10; i++) duel.Add(Duel.P1, Make($"Reed Walker {i}", "Creature — Human Soldier", "{1}", "2/2", "", null));
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, Make($"Pond Frog {i}", "Creature — Frog", "{1}", "2/2", "", null));
        var snare = duel.InHand(Duel.P0, Make("Wide Net", "Sorcery", "{X}{U}", null, "Return X target creatures of the creature type of your choice to their owner's hand.", """
            {"spell":{"targets":[{"kind":"creature","controller":"any","countOf":"X","text":"X target creatures of the creature type of your choice"}],"targetRule":"shareCreatureType","effects":[{"bounce":"eachTarget"}],"text":"Return X target creatures of the creature type of your choice to their owner's hand."}}
            """));
        int highest = 0;
        duel.Attacker.Act = Steps(Cast(snare));
        duel.Attacker.Number = (_, request) => { highest = Math.Max(highest, request.Max); return Math.Min(10, request.Max); };
        var run = duel.RunUntilTurn();
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))));
        await run;
        Assert.Equal(10, duel.Game.State.GetPlayer(Duel.P1).Hand.Count(id => duel.Card(id).Name.StartsWith("Reed Walker")));
        Assert.Equal(10, highest);
    }

    /// <summary>"Exile target nonland permanent an opponent controls and all other nonland permanents with the same name until this leaves": both bears of that name go, the other creature stays, and they return when the warden is destroyed.</summary>
    [Fact]
    public async Task EveryPermanentWithTheSameNameAsTheTargetIsExiledUntilTheWardenLeaves()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Forest);
        var first = duel.Add(Duel.P1, Bear());
        var second = duel.Add(Duel.P1, Bear());
        var gull = duel.Add(Duel.P1, Bear("Brook Gull", "2/2", "{1}"));
        var warden = duel.InHand(Duel.P0, Make("Lantern Warden", "Creature — Lantern Mage", "{1}{W}{U}", "1/3", "When this creature enters, exile target nonland permanent an opponent controls and all other nonland permanents that player controls with the same name as that permanent until this creature leaves the battlefield.", """
            {"abilities":[{"trigger":"enters","targets":[{"kind":"permanent","controller":"opponent","filter":{"not":["land"]},"text":"target nonland permanent an opponent controls"}],"effects":[{"exileUntilLeaves":"target","andSameName":{"not":["land"]}}],"text":"When this creature enters, exile target nonland permanent an opponent controls and all other nonland permanents that player controls with the same name as that permanent until this creature leaves the battlefield."}]}
            """));
        var kill = duel.InHand(Duel.P0, Spell("Smite", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}"""));
        CardId? target = first;
        duel.Attacker.Targets = (view, request) => Pick(target)(view, request);
        bool exiledWhileWarden = false;
        duel.Attacker.Act = Steps(Cast(warden), legal =>
        {
            if (Cast(kill)(legal) is not { } action) return null;
            exiledWhileWarden = duel.Card(first).Zone == Zone.Exile && duel.Card(second).Zone == Zone.Exile && duel.Card(gull).Zone == Zone.Battlefield;
            target = warden;
            return action;
        });
        await duel.RunUntilTurn();
        Assert.Equal((true, 3), (exiledWhileWarden, duel.Game.State.PermanentsControlledBy(Duel.P1).Count(c => c.IsCreature)));
    }

    /// <summary>"Whenever this deals combat damage to a player, return to your hand target creature card in your graveyard that wasn't put there this combat": the card that died in this combat is not a legal target.</summary>
    [Fact]
    public async Task ACardPutThereThisCombatIsNotATargetOfTheReturn()
    {
        var duel = new Duel();
        var ogre = duel.Add(Duel.P0, Make("Marrow Ogre", "Legendary Creature — Zombie Scout", "{1}{B}{B}{G}", "5/4", "Trample. Whenever this deals combat damage to a player or planeswalker, return to your hand target creature or planeswalker card in your graveyard that wasn't put there this combat.", """
            {"abilities":[{"trigger":"combatDamageToPlayerOrPlaneswalker","targets":[{"kind":"graveyardCard","controller":"you","filter":{"types":["creature","planeswalker"],"notPutThereThisCombat":true},"text":"target creature or planeswalker card in your graveyard that wasn't put there this combat"}],"effects":[{"bounce":"target"}],"text":"Whenever this deals combat damage to a player or planeswalker, return to your hand target creature or planeswalker card in your graveyard that wasn't put there this combat."}]}
            """, null, "Trample"));
        var ally = duel.Add(Duel.P0, Bear());
        var iron = duel.Add(Duel.P1, Bear("Iron Bear", "3/3", "{3}"));
        var old = duel.InZone(Duel.P0, Bear("Old Scout", "2/1", "{1}"), Zone.Graveyard);
        var seen = new List<CardId?>();
        duel.Attacker.Targets = (view, request) =>
        {
            seen.AddRange(request.LegalAt(0).Select(t => t.Card));
            return Pick(old)(view, request);
        };
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(iron, ally) };
        await duel.RunUntilTurn(2);
        Assert.Equal((Zone.Hand, Zone.Graveyard, false), (duel.Card(old).Zone, duel.Card(ally).Zone, seen.Contains((CardId?)ally)));
    }

    /// <summary>"Choose any number of target creature and/or planeswalker cards in graveyards. This deals damage to you equal to their total mana value. Put them onto the battlefield under your control": two cards, 2 + 3 = 5 damage, and only those two enter.</summary>
    [Fact]
    public async Task AnyNumberOfGraveyardCreaturesEnterUnderYourControlAndCostTheirTotalManaValue()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Swamp);
        for (int i = 0; i < 4; i++) duel.Add(Duel.P0, GenericCards.Forest);
        var mine = duel.InZone(Duel.P0, Bear("Mine Scout", "2/2", "{2}"), Zone.Graveyard);
        var theirs = duel.InZone(Duel.P1, Bear("Their Brute", "3/3", "{3}"), Zone.Graveyard);
        var left = duel.InZone(Duel.P0, Bear("Left Scout", "1/1", "{1}"), Zone.Graveyard);
        var muster = duel.InHand(Duel.P0, Make("Grave Muster", "Sorcery", "{4}{B}{B}", null, "Choose any number of target creature and/or planeswalker cards in graveyards. This spell deals damage to you equal to the total mana value of those cards. Put them onto the battlefield under your control.", """
            {"spell":{"targets":[{"kind":"graveyardCard","controller":"any","filter":{"types":["creature","planeswalker"]},"anyNumber":true,"text":"any number of target creature and/or planeswalker cards in graveyards"}],"effects":[{"damage":{"totalManaValueOf":"eachTarget"},"to":"you"},{"reanimate":"eachTarget"}],"text":"Choose any number of target creature and/or planeswalker cards in graveyards. This spell deals damage to you equal to the total mana value of those cards. Put them onto the battlefield under your control."}}
            """));
        duel.Attacker.Targets = (_, _) => new[] { new Arcanum.Engine.Abilities.Target(mine, null), new Arcanum.Engine.Abilities.Target(theirs, null) };
        duel.Attacker.Act = Steps(Cast(muster));
        await duel.RunUntilTurn();
        Assert.Equal((15, Zone.Battlefield, Zone.Battlefield, Duel.P0, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(mine).Zone, duel.Card(theirs).Zone, duel.Card(theirs).Controller, duel.Card(left).Zone));
    }

    /// <summary>"You may look at the top card any time. You may play lands and cast spells from the top of your library. You can't play lands or cast spells from your hand. {3}{R}: Destroy this": a spell is cast from the top, the card in hand stays, and the enchantment can be destroyed.</summary>
    [Fact]
    public async Task TheTopOfYourLibraryIsCastAndTheCardsInHandStay()
    {
        var duel = new Duel(Enumerable.Repeat(Bear(), 20));
        var archive = duel.Add(Duel.P0, Make("Rune Archive", "Enchantment", "{3}{R}", null, "You may look at the top card of your library any time. You may play lands and cast spells from the top of your library. You can't play lands or cast spells from your hand. {3}{R}: Destroy this enchantment.", """
            {"replaces":["LookAtLibraryTop"],"playFromLibraryTop":{},"youCantPlayFromHand":true,"abilities":[{"cost":"{3}{R}","effects":[{"destroy":"self"}],"text":"{3}{R}: Destroy this enchantment."}]}
            """));
        var handBear = duel.InHand(Duel.P0, Bear("Hand Bear", "2/2", "{1}"));
        duel.Lands(Duel.P0, 5);
        duel.Attacker.Act = Steps(legal => legal.OfType<CastSpell>().FirstOrDefault(a => duel.Card(a.Card).Zone == Zone.Library), Use(archive));
        await duel.RunUntilTurn();
        Assert.Equal((1, 1, Zone.Graveyard, Zone.Hand), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), Me(duel).Hand.Count, duel.Card(archive).Zone, duel.Card(handBear).Zone));
    }

    /// <summary>"-3: Look at the top four cards of your library. You may reveal up to two creature cards from among them and put them into your hand. Put the rest on the bottom": two creatures come to hand from a library of creatures, nothing from a library of lands.</summary>
    [Theory]
    [InlineData(true, 2, 18)]
    [InlineData(false, 0, 20)]
    public async Task MinusThreeTakesUpToTwoCreaturesFromTheTopFourAndPutsTheRestOnTheBottom(bool creatures, int inHand, int library)
    {
        var duel = new Duel(creatures ? Enumerable.Repeat(Bear(), 20) : Enumerable.Repeat(GenericCards.Forest, 20));
        var walker = duel.Add(Duel.P0, Make("Ravel, Thornwake", "Legendary Planeswalker — Ravel", "{2}{R}{G}", null, "+1: Add {R} or {G}. If that mana is spent on a creature spell, it gains riot. -3: Look at the top four cards of your library. You may reveal up to two creature cards from among them and put them into your hand. Put the rest on the bottom of your library in a random order. -8: You get an emblem with \"At the beginning of each end step, create a 4/4 red and green Beast creature token with trample.\"", """
            {"abilities":[{"cost":"+1","effects":[{"chooseEffect":[{"text":"Add {R}","effects":[{"addMana":"{R}","rider":"CreatureGainsRiot"}]},{"text":"Add {G}","effects":[{"addMana":"{G}","rider":"CreatureGainsRiot"}]}]}],"text":"+1: Add {R} or {G}. If that mana is spent on a creature spell, it gains riot."},{"cost":"-3","effects":[{"lookAtTop":4,"filter":{"types":["creature"]},"take":2,"to":"hand","reveal":true}],"text":"-3: Look at the top four cards of your library. You may reveal up to two creature cards from among them and put them into your hand. Put the rest on the bottom of your library in a random order."},{"cost":"-8","effects":[{"emblem":"Ravel, Thornwake emblem","abilities":[{"trigger":"eachEndStep","effects":[{"tokens":1,"token":{"name":"Beast","types":"Creature \u2014 Beast","power":4,"toughness":4,"colors":["R","G"],"keywords":["Trample"]}}],"text":"At the beginning of each end step, create a 4/4 red and green Beast creature token with trample."}]}],"text":"-8: You get an emblem with \"At the beginning of each end step, create a 4/4 red and green Beast creature token with trample.\""}]}
            """));
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        duel.Attacker.Choose = (_, request) => request.Options.Take(2).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == walker && a.Index == 1));
        await duel.RunUntilTurn();
        Assert.Equal((inHand, library), (Me(duel).Hand.Count(id => duel.Card(id).IsCreature), Me(duel).Library.Count));
    }

    /// <summary>"This creature enters with X +1/+1 counters on it. If damage would be dealt to it while it has a +1/+1 counter on it, prevent that damage and remove that many counters": two damage removes two counters and the creature lives.</summary>
    [Fact]
    public async Task ACreatureThatEntersWithCountersLosesThemInsteadOfDying()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        var monk = duel.InHand(Duel.P0, Make("Hushed Cenobite", "Creature — Spirit Monk", "{X}", "0/0", "This creature enters with X +1/+1 counters on it. If damage would be dealt to this creature while it has a +1/+1 counter on it, prevent that damage and remove that many +1/+1 counters from this creature.", """{"entersWithCounters":"X","preventsDamageRemovingThatManyCounters":true}"""));
        var blast = duel.InHand(Duel.P0, Spell("Quiet Blast", """{"targets": ["creature"], "effects": [{"damage": 2, "to": "target"}]}"""));
        duel.Attacker.Number = (_, _) => 3;
        duel.Attacker.Act = Steps(Cast(monk), Cast(blast));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Battlefield, 1), (duel.Card(monk).Zone, duel.Card(monk).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    // ------------------------------------------------------------------ spells, counters and costs

    /// <summary>"Spectacle {3}{B}{R}" and "when this enters, if its spectacle cost was paid, each opponent discards a card": only the spectacle cast makes the opponent discard.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task ASpectacleCastMakesEachOpponentDiscard(bool lost, int opponentHand)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, GenericCards.Forest);
        duel.InHand(Duel.P1, Bear());
        var drain = duel.InHand(Duel.P0, Spell("Cinder Drain", """{"effects": [{"loseLife": 2, "who": "opponents"}]}"""));
        var herald = duel.InHand(Duel.P0, Make("Cinder Herald", "Creature — Demon", "{2}{B}{R}", "4/2", "Spectacle {3}{B}{R}. When this enters, if its spectacle cost was paid, each opponent discards a card.", """
            {"spectacle":"{3}{B}{R}","abilities":[{"trigger":"enters","if":"spectaclePaid","effects":[{"discard":1,"who":"opponents"}],"text":"When this enters, if its spectacle cost was paid, each opponent discards a card."}]}
            """, null, "Spectacle"));
        var steps = lost ? new[] { Cast(drain), Cast(herald) } : new[] { Cast(herald) };
        duel.Attacker.Act = Steps(steps);
        await duel.RunUntilTurn();
        Assert.Equal(opponentHand, duel.Game.State.GetPlayer(Duel.P1).Hand.Count);
    }

    /// <summary>"Counter target creature or planeswalker spell. If that spell is countered this way, exile it instead of putting it into its owner's graveyard. Scry 1": the creature spell is exiled, and a sorcery is never a target.</summary>
    [Fact]
    public async Task ACounteredCreatureSpellIsExiledAndASorceryIsNotATarget()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, GenericCards.Island);
        var bear = duel.InHand(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var sorcery = duel.InHand(Duel.P0, Spell("Quiet Read", """{"effects": [{"gainLife": 1}]}"""));
        var rebuttal = duel.InHand(Duel.P1, Make("Quiet Rebuttal", "Instant", "{2}{U}", null, "Counter target creature or planeswalker spell. If that spell is countered this way, exile it instead of putting it into its owner's graveyard. Scry 1.", """
            {"spell":{"targets":[{"kind":"spell","controller":"any","filter":{"types":["creature","planeswalker"]},"text":"target creature or planeswalker spell"}],"effects":[{"counter":"target","exileIfCountered":true},{"scry":1}],"text":"Counter target creature or planeswalker spell. If that spell is countered this way, exile it instead of putting it into its owner's graveyard. Scry 1."}}
            """, null, "Scry"));
        duel.Attacker.Act = Steps(Cast(sorcery), Cast(bear));
        duel.Defender.Act = Steps(Cast(rebuttal));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, Zone.Graveyard), (duel.Card(bear).Zone, duel.Card(sorcery).Zone));
    }

    /// <summary>"Each opponent can't cast noncreature spells with mana value greater than their lands" and "Whenever an opponent casts a spell, if no mana was spent to cast it, counter that spell": a spell cast for no mana is countered, a paid one resolves.</summary>
    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 21)]
    public async Task AnOpponentsSpellCastWithoutManaIsCountered(bool paid, int life)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, Make("Ledger Tyrant", "Legendary Creature — Human Soldier", "{W}{U}", "2/2", "Each opponent can't cast noncreature spells with mana value greater than the number of lands that player controls. Whenever an opponent casts a spell, if no mana was spent to cast it, counter that spell.", """
            {"opponentsNoncreatureSpellsUpToTheirLands":true,"abilities":[{"trigger":"opponentCastsSpell","if":{"not":{"atLeast":"manaSpent","value":1}},"effects":[{"counter":"triggered"}],"text":"Whenever an opponent casts a spell, if no mana was spent to cast it, counter that spell."}]}
            """));
        if (paid) duel.Add(Duel.P1, GenericCards.Island);
        var trick = duel.InHand(Duel.P1, Make("Quiet Trick", "Instant", paid ? "{U}" : "{0}", null, "You gain 1 life.", """{"spell": {"effects": [{"gainLife": 1}]}}"""));
        duel.Defender.Act = Steps(Cast(trick));
        await duel.RunUntilTurn();
        Assert.Equal((life, Zone.Graveyard), (Life(duel, Duel.P1), duel.Card(trick).Zone));
    }

    /// <summary>"Instant and sorcery spells you control have deathtouch": a one-damage spell kills the larger creature.</summary>
    [Fact]
    public async Task AnInstantOrSorcerySpellYouControlHasDeathtouch()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Thornback Shade", "Creature — Spirit", "{2}{B}", "3/2", "Menace, deathtouch. Instant and sorcery spells you control have deathtouch.", """{"yourInstantSorcerySpellsHaveDeathtouch":true}""", null, "Menace", "Deathtouch"));
        var bull = duel.Add(Duel.P1, Make("Ironhide Bull", "Creature — Bull", "{3}", "4/4", "", null));
        var pinprick = duel.InHand(Duel.P0, Spell("Pinprick", """{"targets": ["creature"], "effects": [{"damage": 1, "to": "target"}]}""", "Instant"));
        duel.Attacker.Targets = (view, request) => Pick(bull)(view, request);
        duel.Attacker.Act = Steps(Cast(pinprick));
        await duel.RunUntilTurn();
        Assert.Equal(Zone.Graveyard, duel.Card(bull).Zone);
    }

    /// <summary>"Remove up to five counters from target opponent": the opponent with eight poison counters keeps three.</summary>
    [Fact]
    public async Task RemoveUpToFiveCountersFromAnOpponent()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        var charge = duel.InHand(Duel.P0, Make("Unmake Charge", "Sorcery", "{B}", null, "Remove up to five counters from target artifact, creature, planeswalker, or opponent.", """{"spell":{"targets":[{"kind":"permanentOrPlayer","controller":"any","filter":{"types":["artifact","creature","planeswalker"]},"playerOpponent":true,"text":"target artifact, creature, planeswalker, or opponent"}],"effects":[{"removeUpToCounters":5,"from":"target"}],"text":"Remove up to five counters from target artifact, creature, planeswalker, or opponent."}}"""));
        duel.Game.State.GetPlayer(Duel.P1).Poison = 8;
        duel.Attacker.Targets = (_, _) => new[] { new Arcanum.Engine.Abilities.Target(null, Duel.P1) };
        duel.Attacker.Act = Steps(Cast(charge));
        await duel.RunUntilTurn();
        Assert.Equal(3, duel.Game.State.GetPlayer(Duel.P1).Poison);
    }

    /// <summary>"Target opponent reveals their hand. You choose a nonland card from that player's graveyard or hand and exile it": the chosen bear is exiled, the land stays in hand.</summary>
    [Fact]
    public async Task AnOpponentsNonlandCardIsChosenAndExiled()
    {
        var duel = new Duel();
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, GenericCards.Swamp);
        var bear = duel.InHand(Duel.P1, Bear("Hollow Bear", "2/2", "{1}"));
        var forest = duel.InHand(Duel.P1, GenericCards.Forest);
        var pilfer = duel.InHand(Duel.P0, Make("Pilfer Hand", "Sorcery", "{2}{B}", null, "Target opponent reveals their hand. You choose a nonland card from that player's graveyard or hand and exile it.", """{"spell":{"targets":["opponent"],"effects":[{"exileChosenFromHandOrGraveyard":"target","filter":{"not":["land"]},"noCasting":true}],"text":"Target opponent reveals their hand. You choose a nonland card from that player's graveyard or hand and exile it."}}"""));
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == bear).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(pilfer));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Exile, Zone.Hand), (duel.Card(bear).Zone, duel.Card(forest).Zone));
    }

    /// <summary>"Exile target permanent you control. Return it at the beginning of the next end step. If it enters as a creature, it enters with an additional +1/+1 counter": the creature comes back with one counter.</summary>
    [Fact]
    public async Task ACreatureExiledAndReturnedAtTheEndStepEntersWithACounter()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        var bear = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var veil = duel.InHand(Duel.P0, Make("Phase Veil", "Instant", "{1}{U}", null, "Exile target permanent you control. Return that card to the battlefield under its owner's control at the beginning of the next end step. If it enters as a creature, it enters with an additional +1/+1 counter on it.", """{"spell":{"targets":["permanent:you"],"effects":[{"flicker":"target","counterIfCreature":true,"withCounter":"+1/+1"}],"text":"Exile target permanent you control. Return that card to the battlefield under its owner's control at the beginning of the next end step. If it enters as a creature, it enters with an additional +1/+1 counter on it."}}"""));
        duel.Attacker.Targets = (view, request) => Pick(bear)(view, request);
        duel.Attacker.Act = Steps(Cast(veil));
        await duel.RunUntilTurn();
        var returned = duel.Game.State.PermanentsControlledBy(Duel.P0).Single(c => c.IsCreature);
        Assert.Equal((Zone.Battlefield, 1), (returned.Zone, returned.CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Choose up to four target cards in your graveyard. Otherwise, an opponent chooses two of them. Leave the chosen cards in your graveyard and put the rest into your hand. Exile this": with four cards and no Lantern walker, the opponent's two stay.</summary>
    [Fact]
    public async Task AnOpponentChoosesTwoOfTheCardsWhenYouControlNoLanternWalker()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        var ids = new List<CardId>();
        for (int i = 0; i < 4; i++) ids.Add(duel.InZone(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"), Zone.Graveyard));
        var gambit = duel.InHand(Duel.P0, Make("Grave Gambit", "Sorcery", "{2}{B}", null, "Choose up to four target cards in your graveyard. If you control a Lantern planeswalker, return those cards to your hand. Otherwise, an opponent chooses two of them. Leave the chosen cards in your graveyard and put the rest into your hand. Exile this spell.", """
            {"spell":{"targets":[{"kind":"graveyardCard","controller":"you","upTo":4,"text":"up to four target cards in your graveyard"}],"effects":[{"if":{"control":{"types":["planeswalker"],"subtype":"Lantern","controller":"you"}},"then":[{"bounce":"eachTarget"}],"else":[{"opponentLeavesInGraveyard":2,"of":"eachTarget"}]},{"exileThisSpell":true}],"text":"Choose up to four target cards in your graveyard. If you control a Lantern planeswalker, return those cards to your hand. Otherwise, an opponent chooses two of them. Leave the chosen cards in your graveyard and put the rest into your hand. Exile this spell."}}
            """));
        duel.Attacker.Targets = (_, _) => ids.Select(id => new Arcanum.Engine.Abilities.Target(id, null)).ToArray();
        duel.Attacker.Act = Steps(Cast(gambit));
        await duel.RunUntilTurn();
        Assert.Equal((2, 2, Zone.Exile), (Me(duel).Hand.Count, Me(duel).Graveyard.Count, duel.Card(gambit).Zone));
    }

    /// <summary>"Spells you cast that target only this creature": an instant that targets only the mage is copied to the other creature, and a spell that targets the other creature is not.</summary>
    [Theory]
    [InlineData(true, Zone.Graveyard, Zone.Graveyard)]
    [InlineData(false, Zone.Battlefield, Zone.Graveyard)]
    public async Task ASpellTargetingOnlyTheMageIsCopiedToAnotherCreature(bool onMage, Zone mageZone, Zone bearZone)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Mountain);
        var mage = duel.Add(Duel.P0, Make("Stormtide Mage", "Creature — Tidewright Mage", "{U}{R}", "2/2", "Whenever you cast an instant or sorcery spell that targets only this creature, if you control one or more other creatures that spell could target, choose one of those creatures. Copy that spell. The copy targets the chosen creature.", """
            {"abilities":[{"trigger":"castSpell","filter":{"types":["instant","sorcery"],"singleTarget":true},"targetsSource":true,"effects":[{"copyForEachOtherCreatureItCouldTarget":{"types":["creature"],"controller":"you"},"chooseOne":true}],"text":"Whenever you cast an instant or sorcery spell that targets only this creature, if you control one or more other creatures that spell could target, choose one of those creatures. Copy that spell. The copy targets the chosen creature."}]}
            """));
        var bear = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var shatter = duel.InHand(Duel.P0, Spell("Shatter", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""", "Instant"));
        CardId target = onMage ? mage : bear;
        duel.Attacker.Targets = (view, request) => Pick(target)(view, request);
        duel.Attacker.Act = Steps(Cast(shatter));
        await duel.RunUntilTurn();
        Assert.Equal((mageZone, bearZone), (duel.Card(mage).Zone, duel.Card(bear).Zone));
    }

    /// <summary>"Exile all opponents' graveyards. You may cast spells from among those cards this turn. At the beginning of the next end step, if any remain exiled, return them": the instant is cast from exile, the bear goes back.</summary>
    [Fact]
    public async Task CardsExiledFromTheOpponentsGraveyardsCanBeCastThisTurnAndTheRestReturn()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Forest);
        var trick = duel.InZone(Duel.P1, Spell("Quiet Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"), Zone.Graveyard);
        var bear = duel.InZone(Duel.P1, Bear("Hollow Bear", "2/2", "{1}"), Zone.Graveyard);
        var sweep = duel.InHand(Duel.P0, Make("Sweep the Crypts", "Sorcery", "{1}{U}{B}", null, "Exile all opponents' graveyards. You may cast spells from among those cards this turn, and mana of any type can be spent to cast them. At the beginning of the next end step, if any of those cards remain exiled, return them to their owners' graveyards. Exile this spell.", """
            {"spell":{"effects":[{"exileGraveyard":"opponents","castableThisTurn":true},{"atTheNextEndStep":{"effects":[{"toGraveyard":"batch"}],"text":"If any of those cards remain exiled, return them to their owners' graveyards."},"aboutAll":"exiled"},{"exileThisSpell":true}],"text":"Exile all opponents' graveyards. You may cast spells from among those cards this turn, and mana of any type can be spent to cast them. At the beginning of the next end step, if any of those cards remain exiled, return them to their owners' graveyards. Exile this spell."}}
            """));
        duel.Attacker.Act = Steps(Cast(sweep), Cast(trick));
        await duel.RunUntilTurn();
        Assert.Equal((21, Zone.Graveyard, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(trick).Zone, duel.Card(bear).Zone));
    }

    /// <summary>"Your instant and sorcery spells that target a creature you control are exiled as they resolve and return at the next end step": the spell on your creature comes back, the one on the opponent's does not.</summary>
    [Theory]
    [InlineData(true, Zone.Hand)]
    [InlineData(false, Zone.Graveyard)]
    public async Task ASpellTargetingYourCreatureIsExiledAndReturnsAtTheEndStep(bool onOwn, Zone expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Gilded Seraph", "Legendary Creature — Angel", "{R}{W}{W}", "3/4", "Flying. Whenever you cast an instant or sorcery spell that targets a creature you control, exile that card instead of putting it into your graveyard as it resolves. If you do, return it to your hand at the beginning of the next end step.", """
            {"abilities":[{"trigger":"castSpell","filter":{"types":["instant","sorcery"]},"spellTargets":{"types":["creature"],"controller":"you"},"effects":[{"exileOnResolutionThenToHand":true}],"text":"Whenever you cast an instant or sorcery spell that targets a creature you control, exile that card instead of putting it into your graveyard as it resolves. If you do, return it to your hand at the beginning of the next end step."}]}
            """, null, "Flying"));
        var rival = duel.Add(Duel.P1, Bear());
        var own = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var mend = duel.InHand(Duel.P0, Spell("Gentle Mend", """{"targets": ["creature"], "effects": [{"gainLife": 1}]}""", "Instant"));
        CardId target = onOwn ? own : rival;
        duel.Attacker.Targets = (view, request) => Pick(target)(view, request);
        duel.Attacker.Act = Steps(Cast(mend));
        await duel.RunUntilTurn();
        Assert.Equal(expected, duel.Card(mend).Zone);
    }

    // ------------------------------------------------------------------ libraries, graveyards and lands

    /// <summary>"If it entered from your library or was cast from your library, draw two cards instead. When it becomes the target of a spell, shuffle it into its owner's library": the spell shuffles it back in.</summary>
    [Fact]
    public async Task ACreatureTargetedBySpellIsShuffledIntoItsOwnersLibrary()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        var tinker = duel.InHand(Duel.P0, Make("Eddy Tinker", "Creature — Homunculus", "{1}{U}", "1/1", "When this enters, draw a card. If it entered from your library or was cast from your library, draw two cards instead. When this becomes the target of a spell, shuffle it into its owner's library.", """
            {"abilities":[{"trigger":"enters","effects":[{"if":"enteredOrCastFromLibrary","then":[{"draw":2}],"else":[{"draw":1}]}],"text":"When this enters, draw a card. If it entered from your library or was cast from your library, draw two cards instead."},{"trigger":"becomesTargetOfSpell","effects":[{"shuffleIntoLibrary":"self"}],"text":"When this becomes the target of a spell, shuffle it into its owner's library."}]}
            """));
        var smite = duel.InHand(Duel.P0, Spell("Smite", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}"""));
        duel.Attacker.Act = Steps(Cast(tinker), Cast(smite));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Library, 20, 1), (duel.Card(tinker).Zone, Me(duel).Library.Count, Me(duel).Hand.Count));
    }

    /// <summary>"This creature's power is equal to the total number of instant and sorcery cards you own in exile and in your graveyard": one instant and one sorcery of yours count, a creature and an opponent's instant do not.</summary>
    [Fact]
    public async Task ItsPowerCountsYourInstantAndSorceryCardsInExileAndGraveyard()
    {
        var duel = new Duel();
        for (int i = 0; i < 2; i++) duel.Add(Duel.P0, GenericCards.Island);
        for (int i = 0; i < 2; i++) duel.Add(Duel.P0, GenericCards.Mountain);
        duel.InZone(Duel.P0, Spell("Quiet Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"), Zone.Graveyard);
        duel.InZone(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"), Zone.Graveyard);
        duel.InZone(Duel.P0, Spell("Quiet Read", """{"effects": [{"gainLife": 1}]}"""), Zone.Exile);
        duel.InZone(Duel.P1, Spell("Foreign Trick", """{"effects": [{"gainLife": 1}]}""", "Instant"), Zone.Graveyard);
        var drake = duel.InHand(Duel.P0, Make("Tallow Drake", "Creature — Drake", "{U}{U}{R}{R}", "*/4", "Flying. This creature's power is equal to the total number of instant and sorcery cards you own in exile and in your graveyard. When this enters, draw a card.", """
            {"powerFrom":{"sum":[{"ownedInExile":{"types":["instant","sorcery"]}},{"graveyard":{"types":["instant","sorcery"]}}]},"abilities":[{"trigger":"enters","effects":[{"draw":1}],"text":"When this enters, draw a card."}]}
            """, null, "Flying"));
        duel.Attacker.Act = Steps(Cast(drake));
        await duel.RunUntilTurn();
        Assert.Equal(2, duel.Card(drake).Power);
    }

    /// <summary>"As this enters, you may return a nonland permanent you control to its owner's hand. If you do, it enters with a +1/+1 counter": the counter comes only when the bear is returned.</summary>
    [Theory]
    [InlineData(true, Zone.Hand, 1)]
    [InlineData(false, Zone.Battlefield, 0)]
    public async Task AsItEntersYouMayReturnAPermanentForACounter(bool returns, Zone bearZone, int counters)
    {
        var duel = new Duel();
        for (int i = 0; i < 4; i++) duel.Add(Duel.P0, GenericCards.Island);
        var bear = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var sage = duel.InHand(Duel.P0, Make("Nightwing Sage", "Creature — Sphinx", "{2}{U}{U}", "3/2", "Flying. As this enters, you may return a nonland permanent you control to its owner's hand. If you do, this enters with a +1/+1 counter on it.", """{"entersMayReturn":{"filter":{"not":["land"]},"counters":1}}""", null, "Flying"));
        duel.Attacker.Choose = (_, request) => returns ? request.Options.Take(1).Select(c => c.Id).ToList() : new List<CardId>();
        duel.Attacker.Act = Steps(Cast(sage));
        await duel.RunUntilTurn();
        Assert.Equal((bearZone, counters), (duel.Card(bear).Zone, duel.Card(sage).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Choose a creature card with mana value 1 in your graveyard, then do the same for mana values 2 and 3. Return those cards to the battlefield": one of each, the other two-drop stays in the graveyard.</summary>
    [Fact]
    public async Task OneCreatureOfEachManaValueReturnsToTheBattlefield()
    {
        var duel = new Duel();
        for (int i = 0; i < 2; i++) duel.Add(Duel.P0, GenericCards.Swamp);
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, GenericCards.Forest);
        var one = duel.InZone(Duel.P0, Bear("Dune Scout", "1/1", "{G}"), Zone.Graveyard);
        var two = duel.InZone(Duel.P0, Bear("Reed Scout", "2/2", "{1}{G}"), Zone.Graveyard);
        var extra = duel.InZone(Duel.P0, Bear("Marsh Scout", "2/2", "{1}{B}"), Zone.Graveyard);
        var three = duel.InZone(Duel.P0, Bear("Vault Scout", "3/3", "{1}{G}{G}"), Zone.Graveyard);
        var rite = duel.InHand(Duel.P0, Make("Rite of Returning", "Sorcery", "{3}{B}{B}", null, "Choose a creature card with mana value 1 in your graveyard, then do the same for creature cards with mana value 2 and 3. Return those cards to the battlefield.", """
            {"spell":{"effects":[{"reanimateOneOfEach":[{"types":["creature"],"minManaValue":1,"maxManaValue":1},{"types":["creature"],"minManaValue":2,"maxManaValue":2},{"types":["creature"],"minManaValue":3,"maxManaValue":3}]}],"text":"Choose a creature card with mana value 1 in your graveyard, then do the same for creature cards with mana value 2 and 3. Return those cards to the battlefield."}}
            """));
        var keep = new List<CardId> { one, two, three };
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => keep.Contains(c.Id)).Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(rite));
        await duel.RunUntilTurn();
        Assert.Equal((3, Zone.Graveyard), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), duel.Card(extra).Zone));
    }

    /// <summary>"Lands on the battlefield and land cards in graveyards can't be targeted by your opponents, and your opponents can't play land cards from graveyards": the opponent's land play from its graveyard and its spell on a land are both refused.</summary>
    [Fact]
    public async Task OpponentsCannotPlayLandsFromGraveyardsOrTargetLands()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, Make("Murk Lightkeeper", "Legendary Creature — Human Advisor", "{W}{W}", "2/3", "Flying. Lands on the battlefield and land cards in graveyards can't be the targets of spells or abilities your opponents control. Your opponents can't play land cards from graveyards.", """
            {"graveyardCardsUntargetableByOpponents":{"types":["land"]},"opponentsCantPlayLandsFromGraveyards":true,"abilities":[{"static":{"affects":"permanents","filter":{"types":["land"],"controller":"any"},"pump":[0,0],"untargetableByOpponents":true},"text":"Lands on the battlefield and land cards in graveyards can't be the targets of spells or abilities your opponents control."}]}
            """, null, "Flying"));
        duel.Add(Duel.P1, GenericCards.Mountain);
        var forest = duel.InZone(Duel.P1, GenericCards.Forest, Zone.Graveyard);
        var ruin = duel.InHand(Duel.P1, Spell("Ruin Bolt", """{"targets": [{"kind":"permanent","controller":"any","filter":{"types":["land"]},"text":"target land"}], "effects": [{"destroy": "target"}]}""", "Instant"));
        duel.Defender.Act = (_, legal) => (PlayerAction?)legal.OfType<PlayLand>().FirstOrDefault(a => duel.Card(a.Card).Zone == Zone.Graveyard) ?? Cast(ruin)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(3);
        Assert.Equal((Zone.Graveyard, Zone.Hand, 0), (duel.Card(forest).Zone, duel.Card(ruin).Zone, duel.Game.State.PermanentsControlledBy(Duel.P1).Count(c => c.Definition == GenericCards.Forest)));
    }

    /// <summary>"When this land enters, if you control two or more Gates, you gain 3 life": the land itself counts, so with one other Gate the land gains the life.</summary>
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 23)]
    public async Task ALandGainsLifeOnlyWhenTwoOrMoreGatesAreControlled(int gatesAlready, int life)
    {
        var duel = new Duel();
        var gate = Make("Gatehouse Crossing", "Land — Gate", null, null, "When this land enters, if you control two or more Gates, you gain 3 life. {T}: Add {C}. {T}: Add one mana of any type that a Gate you control could produce.", """
            {"tapForMana":"{C}","extraMana":[{"yourLands":true,"yourLandsWithSubtype":"Gate"}],"abilities":[{"trigger":"enters","if":{"control":{"subtype":"Gate"},"count":2},"effects":[{"gainLife":3}],"text":"When this land enters, if you control two or more Gates, you gain 3 life."}]}
            """);
        for (int i = 0; i < gatesAlready; i++) duel.Add(Duel.P0, gate);
        var played = duel.InHand(Duel.P0, gate);
        duel.Attacker.Act = Steps(legal => legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == played));
        await duel.RunUntilTurn();
        Assert.Equal(life, Life(duel, Duel.P0));
    }

    /// <summary>"When this dies or is put into exile from the battlefield, you may put it into its owner's library third from the top": the creature is third from the top.</summary>
    [Fact]
    public async Task ADyingCreatureGoesThirdFromTheTopOfItsOwnersLibrary()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        var veyra = duel.Add(Duel.P0, Make("Veyra, Sworn Idol", "Legendary Creature — Zombie Idol", "{2}{U}{U}", "4/5", "Flying. You may reveal the first card you draw each turn as you draw it. Whenever you reveal an instant or sorcery card this way, copy that card and you may cast the copy. That copy costs {2} less to cast. When this dies or is put into exile from the battlefield, you may put it into its owner's library third from the top.", """
            {"mayRevealFirstDrawEachTurn":true,"abilities":[{"trigger":"youRevealFirstDraw","filter":{"types":["instant","sorcery"]},"effects":[{"castCopy":"triggered","inPlace":true,"costLess":2}],"text":"Whenever you reveal an instant or sorcery card this way, copy that card and you may cast the copy. That copy costs {2} less to cast."},{"trigger":"diesOrExiled","effects":[{"may":"Put it into its owner's library third from the top?","effects":[{"toLibrary":"self","position":3}]}],"text":"When this dies or is put into exile from the battlefield, you may put it into its owner's library third from the top."}]}
            """, null, "Flying"));
        var smite = duel.InHand(Duel.P0, Spell("Smite", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}"""));
        duel.Attacker.Act = Steps(Cast(smite));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Library, veyra), (duel.Card(veyra).Zone, Me(duel).Library[2]));
    }

    /// <summary>"Whenever you pay life, put that many blood counters on this" and "remove four blood counters: destroy target creature": four life paid, four counters, the creature dies.</summary>
    [Fact]
    public async Task PayingLifeAddsBloodCountersThatPayForDestruction()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Forest);
        var ledger = duel.Add(Duel.P0, Make("Crimson Ledger", "Enchantment", "{B}", null, "Whenever you pay life, put that many blood counters on this enchantment. {1}{B}, Remove four blood counters from this enchantment: Destroy target creature.", """
            {"abilities":[{"trigger":"youPayLife","effects":[{"counters":"triggerAmount","what":"self","kind":"blood"}],"text":"Whenever you pay life, put that many blood counters on this enchantment."},{"cost":"{1}{B}, removeCounters:4:blood","targets":["creature"],"effects":[{"destroy":"target"}],"text":"{1}{B}, Remove four blood counters from this enchantment: Destroy target creature."}]}
            """));
        var bell = duel.Add(Duel.P0, Make("Toll Bell", "Artifact", null, null, "Pay 4 life: Draw a card.", """{"abilities":[{"cost":"life:4","sorcery":true,"effects":[{"draw":1}],"text":"Pay 4 life: Draw a card."}]}"""));
        var bear = duel.Add(Duel.P1, Bear());
        duel.Attacker.Targets = (view, request) => Pick(bear)(view, request);
        duel.Attacker.Act = Steps(Use(bell), Activate(ledger));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, 16, 0), (duel.Card(bear).Zone, Life(duel, Duel.P0), duel.Card(ledger).Counters.Values.Sum()));
    }

    /// <summary>"Enchant creature or planeswalker you control. When enchanted permanent dies or is put into exile, return that card to the battlefield under your control": the enchanted bear comes back, the other one stays in the graveyard.</summary>
    [Fact]
    public async Task WhenTheEnchantedCreatureDiesItReturnsUnderYourControl()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        var kept = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var other = duel.Add(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var bond = duel.InHand(Duel.P0, Make("Warded Bond", "Enchantment — Aura", "{B}", null, "Enchant creature or planeswalker you control. When enchanted permanent dies or is put into exile, return that card to the battlefield under your control.", """
            {"aura":"creatureOrPlaneswalker:you","abilities":[{"trigger":"permanentDiesOrExiled","filter":{"controller":"any","attachedToSource":true},"effects":[{"reanimate":"triggered"}],"text":"When enchanted permanent dies or is put into exile, return that card to the battlefield under your control."}]}
            """, null, "Enchant"));
        var smite = Spell("Smite", """{"targets": ["creature"], "effects": [{"destroy": "target"}]}""");
        var firstKill = duel.InHand(Duel.P0, smite);
        var secondKill = duel.InHand(Duel.P0, smite);
        CardId? target = kept;
        duel.Attacker.Targets = (view, request) => Pick(target)(view, request);
        duel.Attacker.Act = Steps(Cast(bond), legal => { target = other; return Cast(firstKill)(legal); }, legal => { target = kept; return Cast(secondKill)(legal); });
        await duel.RunUntilTurn();
        Assert.Equal((1, Zone.Graveyard, Zone.Graveyard), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), duel.Card(other).Zone, duel.Card(bond).Zone));
    }

    // ------------------------------------------------------------------ combat, coins and turns

    /// <summary>"Whenever a nontoken creature you control enters, flip a coin until you lose a flip. For each flip won, create a token copy with haste, exiled at the next end step": after the turn no copy is left, so only the original bear remains.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task EachFlipWonMakesACopyThatIsGoneAtTheEndStep(ulong seed)
    {
        var duel = new Duel(seed: seed);
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, Make("Gambit Engine", "Enchantment", "{5}{R}", null, "Whenever a nontoken creature you control enters, flip a coin until you lose a flip. For each flip you won, create a token that's a copy of that creature. Those tokens gain haste. Exile them at the beginning of the next end step.", """
            {"abilities":[{"trigger":"creatureEnters","filter":{"types":["creature"],"controller":"you","token":false},"effects":[{"flipUntilYouLose":true},{"copy":"triggered","count":"coinFlipsWon","gainsHaste":true,"atNextEndStep":[{"exile":"triggered"}]}],"text":"Whenever a nontoken creature you control enters, flip a coin until you lose a flip. For each flip you won, create a token that's a copy of that creature. Those tokens gain haste. Exile them at the beginning of the next end step."}]}
            """));
        var bear = duel.InHand(Duel.P0, Bear("Hollow Bear", "2/2", "{1}"));
        var events = new List<GameEvent>();
        duel.Game.EventRaised += events.Add;
        duel.Attacker.Act = Steps(Cast(bear));
        await duel.RunUntilTurn();
        Assert.Equal((1, true), (duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.IsCreature), events.OfType<TokenCreated>().All(t => t.Controller == Duel.P0)));
    }

    /// <summary>"Creatures your opponents control with power less than or equal to that number can't block this turn": the counters are two, so the two-power creature can't block and the three-power one can.</summary>
    [Fact]
    public async Task CreaturesWithPowerNoGreaterThanTheCountersCannotBlock()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 6);
        var ours = duel.Add(Duel.P0, Bear("Plain Bear", "2/2", "{1}"));
        duel.Card(ours).Counters[CounterKind.PlusOnePlusOne] = 2;
        var small = duel.Add(Duel.P1, Bear("Small Hound", "2/2", "{1}"));
        var large = duel.Add(Duel.P1, Bear("Large Hound", "3/3", "{2}"));
        var colossus = duel.InHand(Duel.P0, Make("Surge Colossus", "Creature — Elemental", "{5}{R}", "6/6", "When this enters, count the number of +1/+1 counters on creatures you control. Creatures your opponents control with power less than or equal to that number can't block this turn.", """
            {"abilities":[{"trigger":"enters","effects":[{"cantBlockThisTurn":{"types":["creature"],"controller":"opponent","maxPowerFrom":{"countersAmong":{"types":["creature"],"controller":"you"},"kind":"+1/+1"}}}],"text":"When this enters, count the number of +1/+1 counters on creatures you control. Creatures your opponents control with power less than or equal to that number can't block this turn."}]}
            """));
        var canBlock = new Dictionary<CardId, bool>();
        duel.Attacker.Act = Steps(Cast(colossus));
        duel.Attacker.Attack = (_, possible, _) => possible.Where(c => c == ours).Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Defender.Block = (_, request) =>
        {
            // The block request lists, for each blocker, the attackers it may block.
            foreach (var blocker in new[] { small, large }) canBlock[blocker] = request.CanBlock.TryGetValue(blocker, out var attackers) && attackers.Contains(ours);
            return Array.Empty<BlockDeclaration>();
        };
        await duel.RunUntilTurn();
        Assert.Equal((false, true), (canBlock[small], canBlock[large]));
    }

    /// <summary>"Whenever this deals combat damage to a player, you draw a card" is granted only while you've surveilled this turn: the draw happens only then.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ACreatureDrawsOnCombatDamageOnlyAfterSurveilling(bool surveilled, int inHand)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Quietus Stalker", "Creature — Human Assassin", "{1}{U}{B}", "2/3", "As long as you've surveilled this turn, this creature has deathtouch and \"Whenever this creature deals combat damage to a player, you draw a card.\"", """
            {"abilities":[{"static":{"affects":"self","pump":[0,0],"keywords":["Deathtouch"],"grants":[{"trigger":"combatDamageToPlayer","effects":[{"draw":1}],"text":"Whenever this creature deals combat damage to a player, you draw a card."}],"while":"surveilledThisTurn"},"text":"As long as you've surveilled this turn, this creature has deathtouch and \"Whenever this creature deals combat damage to a player, you draw a card.\""}]}
            """));
        if (surveilled) duel.InHand(Duel.P0, Spell("Peer Down", """{"effects": [{"surveil": 1}]}"""));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        duel.Attacker.Act = Steps(legal => legal.OfType<CastSpell>().FirstOrDefault());
        await duel.RunUntilTurn();
        Assert.Equal(inHand, Me(duel).Hand.Count);
    }

    /// <summary>"Whenever an opponent attacks a planeswalker you control with creatures, this deals 2 damage to that player and you gain 2 life": the enters trigger and the attack trigger both work.</summary>
    [Fact]
    public async Task AnOpponentAttackingYourPlaneswalkerTakesDamageAndYouGainLife()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Forest);
        var walker = duel.Add(Duel.P0, Make("Vessa, Thornwake", "Legendary Planeswalker — Vessa", null, null, "", null));
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        var oath = duel.InHand(Duel.P0, Make("Oath of Veyl", "Legendary Enchantment", "{1}{W}{B}", null, "When this enters, it deals 3 damage to any target and you gain 3 life. Whenever an opponent attacks a planeswalker you control with one or more creatures, this deals 2 damage to that player and you gain 2 life.", """
            {"abilities":[{"trigger":"enters","targets":["any"],"effects":[{"damage":3,"to":"target"},{"gainLife":3}],"text":"When this enters, it deals 3 damage to any target and you gain 3 life."},{"trigger":"opponentAttacksYourPlaneswalker","effects":[{"damage":2,"to":"triggeredPlayer"},{"gainLife":2}],"text":"Whenever an opponent attacks a planeswalker you control with one or more creatures, this deals 2 damage to that player and you gain 2 life."}]}
            """));
        duel.Add(Duel.P1, Bear());
        duel.Attacker.Targets = (_, _) => new[] { new Arcanum.Engine.Abilities.Target(null, Duel.P1) };
        duel.Attacker.Act = Steps(Cast(oath));
        duel.Defender.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P0, walker)).ToArray();
        await duel.RunUntilTurn(3);
        Assert.Equal((25, 15), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"This enchantment enters under the control of an opponent of your choice. At the beginning of your upkeep, choose one that hasn't been chosen": it enters under the opponent's control, and on that opponent's upkeep its life total becomes 4.</summary>
    [Fact]
    public async Task AnEnchantmentEntersUnderAnOpponentsControlAndTheirUpkeepChoosesAMode()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Mountain);
        for (int i = 0; i < 5; i++) duel.Add(Duel.P0, GenericCards.Forest);
        var tablet = duel.InHand(Duel.P0, Make("Bargain Tablet", "Enchantment", "{5}{B}{R}", null, "This enchantment enters under the control of an opponent of your choice. At the beginning of your upkeep, choose one that hasn't been chosen: your life total becomes 4; discard your hand; each opponent creates five 2/2 black Zombie creature tokens.", """
            {"entersUnderOpponentsControl":true,"abilities":[{"trigger":"upkeep","modesOnce":true,"modes":[{"text":"Your life total becomes 4.","effects":[{"lifeBecomes":4}]},{"text":"Discard your hand.","effects":[{"discardHand":"you"}]},{"text":"Each opponent creates five 2/2 black Zombie creature tokens.","effects":[{"tokens":5,"token":{"name":"Zombie","types":"Creature \u2014 Zombie","power":2,"toughness":2,"colors":["B"]},"for":"opponents"}]}],"text":"At the beginning of your upkeep, choose one that hasn't been chosen: your life total becomes 4; discard your hand; each opponent creates five 2/2 black Zombie creature tokens."}]}
            """));
        duel.Attacker.Act = Steps(Cast(tablet));
        await duel.RunUntilTurn(3);
        Assert.Equal((Duel.P1, 4, 20), (duel.Card(tablet).Controller, Life(duel, Duel.P1), Life(duel, Duel.P0)));
    }

    // ------------------------------------------------------------------ mana

    /// <summary>A step only taken in a main phase (mana added in the upkeep would be lost).</summary>
    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> InMain(Duel duel, Func<IReadOnlyList<PlayerAction>, PlayerAction?> step) =>
        legal => duel.Game.State.Step.IsMain() ? step(legal) : null;

    /// <summary>"Whenever you tap a land for mana, add one mana of any type that land produced. You can't cast noncreature spells": one Forest pays {1}{G}.</summary>
    [Fact]
    public async Task ATappedLandAddsOneMoreOfItsManaAndOnlyCreaturesCanBeCast()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Verdant Chieftain", "Creature — Druid", "{5}", "5/5", "You can't cast noncreature spells.", """{"youCantCastNoncreatureSpells":true,"landManaBonus":"yourLandSameType"}"""));
        var forest = duel.Add(Duel.P0, GenericCards.Forest);
        var bear = duel.InHand(Duel.P0, Bear("Hollow Bear", "2/2", "{1}{G}"));
        var spell = duel.InHand(Duel.P0, Spell("Quiet Read", """{"effects": [{"gainLife": 1}]}"""));
        duel.Attacker.Act = Steps(InMain(duel, Use(forest)), Cast(bear), Cast(spell));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Battlefield, 20), (duel.Card(bear).Zone, Life(duel, Duel.P0)));
    }

    /// <summary>"If that mana is spent on a multicolored creature spell, that creature enters with an additional +1/+1 counter on it."</summary>
    [Theory]
    [InlineData("{U}{R}", 1)]
    [InlineData("{1}{R}", 0)]
    public async Task ManaSpentOnAMulticoloredCreatureGivesItACounter(string cost, int counters)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Island);
        var prism = duel.Add(Duel.P0, Make("Fractured Prism", "Land", null, null, "{T}: Add {C}.", """
            {"tapForMana":"{C}","abilities":[{"cost":"{1}, {T}","effects":[{"addManaAnyColor":1,"rider":"MulticoloredCreatureEntersWithCounter"}],"text":"{1}, {T}: Add one mana of any color."}]}
            """));
        var hound = duel.InHand(Duel.P0, Bear("Prism Hound", "2/2", cost));
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().IndexOf("Red"));
        duel.Attacker.Act = Steps(InMain(duel, Activate(prism)), Cast(hound));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Battlefield, counters), (duel.Card(hound).Zone, duel.Card(hound).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Each instant and sorcery spell you cast has replicate. The replicate cost is equal to its mana cost": three lands pay a {1} spell and two copies.</summary>
    [Fact]
    public async Task SpellsGetReplicateForTheirOwnManaCost()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        duel.Add(Duel.P0, Make("Echo Djinn", "Creature — Djinn", "{5}", "3/5", "", """{"abilities":[{"spellsHaveReplicate":{"types":["instant","sorcery"]},"cost":"manaCost","text":"Each instant and sorcery spell you cast has replicate."}]}"""));
        var read = duel.InHand(Duel.P0, Make("Quiet Read", "Sorcery", "{1}", null, "You gain 1 life.", """{"spell":{"effects":[{"gainLife":1}]}}"""));
        duel.Attacker.Act = Steps(Cast(read));
        await duel.RunUntilTurn();
        Assert.Equal(23, Life(duel, Duel.P0));
    }

    // ------------------------------------------------------------------ damage, colors and abilities

    /// <summary>"If this would deal combat damage to a player, instead put that many +1/+1 counters on it and that player mills that many cards."</summary>
    [Fact]
    public async Task CombatDamageToAPlayerBecomesCountersAndMilledCards()
    {
        var duel = new Duel();
        var lord = duel.Add(Duel.P0, Make("Secret Lord", "Creature — Vampire", "{5}", "5/5", "", """{"combatDamageToPlayersCountersAndMill":true}"""));
        duel.Attacker.Attack = (_, possible, _) => possible.Select(c => new AttackDeclaration(c, Duel.P1)).ToArray();
        await duel.RunUntilTurn();
        Assert.Equal((20, 5, 5), (Life(duel, Duel.P1), duel.Card(lord).CounterCount(CounterKind.PlusOnePlusOne), duel.Game.State.GetPlayer(Duel.P1).Graveyard.Count));
    }

    /// <summary>"The next 3 damage that would be dealt to target creature you control this turn is dealt to another target creature instead."</summary>
    [Fact]
    public async Task DamageToACreatureIsDealtToAnotherOneInstead()
    {
        var duel = new Duel();
        var angel = duel.Add(Duel.P0, Make("Shield Angel", "Creature — Angel", "{5}", "6/3", "", """
            {"abilities":[{"cost":"{0}","oncePerTurn":true,"targetRule":"allDifferent","targets":["creature:you","creature"],"effects":[{"redirectDamage":3,"from":"target","to":"target2"}],"text":"{0}: Redirect."}]}
            """));
        var spared = duel.Add(Duel.P0, Bear("Spared Bear", "4/4"));
        var struck = duel.Add(Duel.P1, Bear("Struck Bear", "5/5"));
        var blast = duel.InHand(Duel.P0, Spell("Quiet Blast", """{"targets": ["creature"], "effects": [{"damage": 4, "to": "target"}]}"""));
        duel.Attacker.Targets = (view, request) => request.Specs.Count == 2 ? Pick(spared, struck)(view, request) : Pick(spared)(view, request);
        duel.Attacker.Act = Steps(Activate(angel), Cast(blast));
        var dealt = new List<(CardId?, int)>();
        duel.Game.EventRaised += e => { if (e is DamageDealt d) dealt.Add((d.TargetCard, d.Amount)); };
        await duel.RunUntilTurn();
        Assert.Equal(new (CardId?, int)[] { (spared, 1), (struck, 3) }, dealt.OrderBy(d => d.Item2));
    }

    /// <summary>"Deals X damage to target creature and each other creature that shares a color with it. You gain life equal to the damage dealt this way."</summary>
    [Fact]
    public async Task DamageReachesTheCreaturesThatShareAColorWithTheTarget()
    {
        var duel = new Duel();
        var red = duel.Add(Duel.P1, Bear("Red Bear", "2/2", "{R}"));
        var both = duel.Add(Duel.P0, Bear("Rite Bear", "2/2", "{R}{G}"));
        var green = duel.Add(Duel.P1, Bear("Green Bear", "2/2", "{G}"));
        var flame = duel.InHand(Duel.P0, Spell("Bright Fire", """{"targets":["creature"],"effects":[{"damage":2,"to":{"each":{"types":["creature"],"controller":"any"},"targetAndSharingColor":true}},{"gainLife":"damageDealtThisWay"}]}"""));
        duel.Attacker.Targets = (view, request) => Pick(red)(view, request);
        duel.Attacker.Act = Steps(Cast(flame));
        await duel.RunUntilTurn();
        Assert.Equal((Zone.Graveyard, Zone.Graveyard, Zone.Battlefield, 24), (duel.Card(red).Zone, duel.Card(both).Zone, duel.Card(green).Zone, Life(duel, Duel.P0)));
    }

    /// <summary>"Has all activated abilities of each other creature with a +1/+1 counter on it" (an opponent's too) and "Whenever a player activates an ability that isn't a mana ability, this deals 1 damage to that player".</summary>
    [Theory]
    [InlineData(true, 18, 19)]
    [InlineData(false, 20, 20)]
    public async Task AnAbilityOfAnotherCreatureWithACounterIsActivatedAndItsPlayerIsDamaged(bool counter, int opponentLife, int life)
    {
        var duel = new Duel();
        var ooze = duel.Add(Duel.P0, Make("Mimic Ooze", "Creature — Ooze", "{5}", "4/6", "", """{"abilities":[{"static":{"affects":"self","otherCreaturesAbilities":{"types":["creature"],"hasCounterKind":"+1/+1"}},"text":"Has all activated abilities of each other creature with a +1/+1 counter on it."}]}"""));
        duel.Add(Duel.P0, Make("Tree Shaman", "Creature — Shaman", "{3}", "3/4", "", """{"abilities":[{"trigger":"playerActivatesAbility","effects":[{"damage":1,"to":"triggeredPlayer"}],"text":"Whenever a player activates an ability that isn't a mana ability, this deals 1 damage to that player."}]}"""));
        var pinger = duel.Add(Duel.P1, Make("Storm Archer", "Creature — Archer", "{1}", "1/1", "", """{"abilities":[{"cost":"{T}","effects":[{"loseLife":2,"who":"opponents"}],"text":"{T}: Each opponent loses 2 life."}]}"""));
        if (counter) duel.Card(pinger).Counters[CounterKind.PlusOnePlusOne] = 1;
        duel.Attacker.Act = Steps(Activate(ooze));
        await duel.RunUntilTurn();
        Assert.Equal((opponentLife, life), (Life(duel, Duel.P1), Life(duel, Duel.P0)));
    }

    /// <summary>"Counter target activated ability": a triggered ability isn't a legal target.</summary>
    [Theory]
    [InlineData(true, 20)]
    [InlineData(false, 18)]
    public async Task OnlyAnActivatedAbilityIsCountered(bool activated, int life)
    {
        var duel = new Duel();
        var text = activated ? """{"cost":"{T}","effects":[{"loseLife":2,"who":"opponents"}],"text":"{T}: Each opponent loses 2 life."}""" : """{"trigger":"upkeep","effects":[{"loseLife":2,"who":"opponents"}],"text":"At the beginning of your upkeep, each opponent loses 2 life."}""";
        var archer = duel.Add(Duel.P0, Make("Storm Archer", "Creature — Archer", "{1}", "1/1", "", """{"abilities":[""" + text + "]}"));
        var hush = duel.InHand(Duel.P1, Spell("Hush", """{"targets":[{"kind":"ability","controller":"any","activatedOnly":true,"text":"target activated ability"}],"effects":[{"counter":"target"}]}""", "Instant"));
        duel.Attacker.Act = Steps(Activate(archer));
        duel.Defender.Act = Steps(Cast(hush));
        await duel.RunUntilTurn();
        Assert.Equal(life, Life(duel, Duel.P1));
    }

    // ------------------------------------------------------------------ choices of other players, exile and emblems

    /// <summary>"You choose which creatures attack this turn" on the opponent's turn: only the chosen one attacks, though the active player wanted none to.</summary>
    [Fact]
    public async Task AnotherPlayerChoosesWhichCreaturesAttack()
    {
        var duel = new Duel();
        var strong = duel.Add(Duel.P1, Bear("Strong Bear", "4/4"));
        var weak = duel.Add(Duel.P1, Bear("Weak Bear", "1/1"));
        var order = duel.InHand(Duel.P0, Make("War Order", "Instant", "{0}", null, "Cast this spell only before attackers are declared.", """
            {"castOnlyIf":"beforeAttackers","spell":{"effects":[{"youChooseAttackersThisTurn":true},{"youChooseBlocksThisTurn":true}]}}
            """));
        duel.Attacker.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && Cast(order)(legal) is { } cast ? cast : PassPriority.Instance;
        duel.Attacker.Choose = (_, _) => new[] { weak };
        var attacked = new List<CardId>();
        duel.Game.EventRaised += e => { if (e is AttackerDeclared a) attacked.Add(a.Attacker); };
        await duel.RunUntilTurn(3);
        Assert.Equal(new[] { weak }, attacked);
        Assert.Equal((19, Zone.Battlefield), (Life(duel, Duel.P0), duel.Card(strong).Zone));
    }

    /// <summary>"Reveal the top two cards of your library. An opponent chooses one of them. Put that card into your hand and exile the other with a silver counter on it", then "put a card you own with a silver counter on it from exile into your hand".</summary>
    [Fact]
    public async Task AnOpponentChoosesTheCardForYourHandAndTheOtherWaitsInExileWithACounter()
    {
        var duel = new Duel();
        var plain = duel.InZone(Duel.P0, Bear("Plain Exile", "1/1"), Zone.Exile);
        var reveal = duel.InHand(Duel.P0, Spell("Vault Reveal", """{"effects":[{"revealTopOpponentChooses":2,"restCounter":"silver"}]}"""));
        var open = duel.InHand(Duel.P0, Spell("Vault Opening", """{"effects":[{"putExiledIntoHand":{"hasCounterKind":"silver"}}]}"""));
        PlayerId? asked = null;
        duel.Defender.Choose = (_, request) => { asked = Duel.P1; return new[] { request.Options[1].Id }; };
        (int Hand, int Silver) between = default;
        duel.Attacker.Act = Steps(Cast(reveal), legal =>
        {
            if (Cast(open)(legal) is not { } action) return null;
            between = (Me(duel).Hand.Count, Me(duel).Exile.Count(id => duel.Card(id).CounterCount(CounterKind.Silver) == 1));
            return action;
        });
        await duel.RunUntilTurn();
        Assert.Equal((Duel.P1, (2, 1), 2, Zone.Exile), (asked!.Value, between, Me(duel).Hand.Count, duel.Card(plain).Zone));
    }

    /// <summary>"Choose a card name. That player reveals their hand. If a card with the chosen name is revealed this way, [effects]."</summary>
    [Theory]
    [InlineData("Plain Bear", 25)]
    [InlineData("Own Bear", 20)]
    public async Task TheEffectsHappenOnlyWhenTheChosenNameIsInTheRevealedHand(string name, int life)
    {
        var duel = new Duel();
        duel.InHand(Duel.P1, Bear());
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear("Own Bear"));
        var riddle = duel.InHand(Duel.P0, Spell("Riddle", """{"effects":[{"chooseCardName":true},{"revealHandForChosenName":"opponents","effects":[{"gainLife":5}]}]}"""));
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().IndexOf(name));
        duel.Attacker.Act = Steps(Cast(riddle));
        await duel.RunUntilTurn();
        Assert.Equal(life, Life(duel, Duel.P0));
    }

    /// <summary>An emblem with "You may cast instant and sorcery spells from your graveyard. If a spell cast this way would be put into your graveyard, exile it instead": a spell cast from the hand still goes there.</summary>
    [Fact]
    public async Task AnEmblemLetsSpellsBeCastFromTheGraveyardAndExilesThem()
    {
        var duel = new Duel();
        var emblem = duel.InHand(Duel.P0, Spell("Fire Vow", """{"effects":[{"emblem":"Fire Vow emblem","emblemText":"You may cast instant and sorcery spells from your graveyard.","castFromGraveyardExiling":{"types":["instant","sorcery"]}}]}"""));
        var old = duel.InZone(Duel.P0, Spell("Quiet Read", """{"effects":[{"gainLife":1}]}"""), Zone.Graveyard);
        var bear = duel.InZone(Duel.P0, Bear("Old Bear", "2/2", "{0}"), Zone.Graveyard);
        var fresh = duel.InHand(Duel.P0, Spell("Loud Read", """{"effects":[{"gainLife":2}]}"""));
        bool creature = false;
        duel.Attacker.Act = Steps(Cast(emblem), Cast(old), legal => { creature |= Cast(bear)(legal) is not null; return Cast(fresh)(legal); });
        await duel.RunUntilTurn();
        Assert.Equal((23, Zone.Exile, Zone.Graveyard, false), (Life(duel, Duel.P0), duel.Card(old).Zone, duel.Card(fresh).Zone, creature));
    }

    /// <summary>"Choose target artifact card in a graveyard or artifact on the battlefield. Create three tokens that are copies of it": a creature card isn't a target.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardInAGraveyardOrAPermanentIsTheTargetAndIsCopied(bool inGraveyard)
    {
        var duel = new Duel();
        var relic = Make("Old Relic", "Artifact", "{1}", null, "", null);
        var id = inGraveyard ? duel.InZone(Duel.P1, relic, Zone.Graveyard) : duel.Add(Duel.P1, relic);
        duel.InZone(Duel.P1, Bear(), Zone.Graveyard);
        var work = duel.InHand(Duel.P0, Spell("Relic Work", """{"targets":[{"kind":"permanentOrGraveyardCard","filter":{"types":["artifact"]},"text":"target artifact card in a graveyard or artifact on the battlefield"}],"effects":[{"copy":"target","count":3}]}"""));
        IReadOnlyList<CardId?>? legalTargets = null;
        duel.Attacker.Targets = (view, request) => { legalTargets = request.LegalAt(0).Select(t => t.Card).ToList(); return Pick(id)(view, request); };
        duel.Attacker.Act = Steps(Cast(work));
        await duel.RunUntilTurn();
        Assert.Equal(new CardId?[] { id }, legalTargets);
        Assert.Equal(3, duel.Game.State.PermanentsControlledBy(Duel.P0).Count(c => c.Name == "Old Relic"));
    }

    /// <summary>"That player sacrifices half the [filter] they control, rounded up" counts what each affected player controls.</summary>
    [Fact]
    public async Task EachAffectedPlayersOwnPermanentsAreCounted()
    {
        var duel = new Duel();
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P1, Bear());
        var ruin = duel.InHand(Duel.P0, Spell("Ruin", """{"effects":[{"loseLife":{"affectedControls":{"types":["creature"]}},"who":"everyone"},{"sacrifice":{"halfUp":{"affectedControls":{"types":["creature"]}}},"filter":{"types":["creature"]},"who":"everyone"}]}"""));
        duel.Attacker.Act = Steps(Cast(ruin));
        await duel.RunUntilTurn();
        int Bears(PlayerId player) => duel.Game.State.PermanentsControlledBy(player).Count(c => c.IsCreature);
        Assert.Equal((17, 19, 1, 0), (Life(duel, Duel.P0), Life(duel, Duel.P1), Bears(Duel.P0), Bears(Duel.P1)));
    }
}
