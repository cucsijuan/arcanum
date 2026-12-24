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
/// Vocabulary for a morph paid by returning permanents, a creature that copies another as it's turned face up, a damage choice any player may take, a
/// sacrifice unless a reduced cost is paid, damage redirected from a creature this turn, a player remembered for a leaves trigger, a search with a total
/// mana value, a card from outside the game that isn't in exile, a condition on the turn a creature came under control, and a manifested card that enters
/// as a copy. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class MorphCostVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"morph-cost-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>Puts a card into its owner's exile before the game starts (the setup helpers reach hand, library, graveyard and battlefield only).</summary>
    private static CardId PutInExile(Duel duel, PlayerId owner, CardDefinition card)
    {
        var id = duel.InHand(owner, card);
        var player = duel.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        duel.Card(id).Zone = Zone.Exile;
        player.Exile.Add(id);
        return id;
    }

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"Morph—Return two Islands you control to their owner's hand": cast face down for {3} (asked yes or no), then turned face up by returning two Islands.</summary>
    [Fact]
    public async Task AMorphPaidByReturningTwoIslandsIsTurnedFaceUpByReturningThem()
    {
        var duel = new Duel();
        var herald = duel.InHand(Duel.P0, Make("Tide Herald", "Creature — Spirit", "{2}{U}", "2/2", "Morph—Return two Islands you control to their owner's hand.", null, keywords: "Morph"));
        duel.Lands(Duel.P0, 3); // {3} casts it face down
        var islands = Enumerable.Range(0, 2).Select(_ => duel.Add(Duel.P0, GenericCards.Island)).ToList();
        int asked = 0;
        bool offeredFaceDown = false;
        duel.Attacker.YesNo = (_, _) => { asked++; return true; }; // "cast face down?"
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(herald).TurnedFaceDown && legal.OfType<TurnFaceUp>().FirstOrDefault(t => t.Card == herald) is { } up)
            {
                offeredFaceDown = true;
                return up;
            }
            return Cast(herald)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.True(asked > 0);
        Assert.True(offeredFaceDown);
        Assert.Equal((false, Zone.Battlefield, 2), (duel.Card(herald).TurnedFaceDown, duel.Card(herald).Zone, islands.Count(i => duel.Card(i).Zone == Zone.Hand)));
    }

    /// <summary>"Morph—Return two Islands you control to their owner's hand" with one Island: the turn-face-up action isn't offered, and the Island stays.</summary>
    [Fact]
    public async Task WithOneIslandTheMorphIsNotOfferedAsTurnedFaceUp()
    {
        var duel = new Duel();
        var herald = duel.InHand(Duel.P0, Make("Tide Herald", "Creature — Spirit", "{2}{U}", "2/2", "Morph—Return two Islands you control to their owner's hand.", null, keywords: "Morph"));
        duel.Lands(Duel.P0, 3); // {3} casts it face down
        var island = duel.Add(Duel.P0, GenericCards.Island);
        bool offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            offered |= legal.OfType<TurnFaceUp>().Any(t => t.Card == herald);
            return Cast(herald)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((true, false, Zone.Battlefield), (duel.Card(herald).TurnedFaceDown, offered, duel.Card(island).Zone));
    }

    /// <summary>"As this is turned face up, you may choose another creature. If you do, it becomes a copy of it until it's turned face down": face down it stays a 2/2; turned face up it copies the creature chosen, and after its upkeep ability turns it face down, it asks for a copy again.</summary>
    [Fact]
    public async Task ACopyMadeAsItIsTurnedFaceUpEndsWhenItIsTurnedFaceDownAndIsAskedForAgain()
    {
        var duel = new Duel();
        // The copied creature has the upkeep ability: a copy takes the abilities of what it copies. Its controller is the other player, so it doesn't fire on player 0's first upkeep.
        var grand = duel.Add(Duel.P1, Make("Grand Bear", "Creature — Bear", "{3}{G}", "4/4", "At the beginning of your upkeep, turn this creature face down.", """
            { "abilities": [{ "trigger": "upkeep", "effects": [{ "turnFaceDown": "self" }], "text": "At the beginning of your upkeep, turn this creature face down." }] }
            """));
        var plain = duel.Add(Duel.P0, Bear("Plain Bear"));
        var pup = duel.InHand(Duel.P0, Make("Mirror Pup", "Creature — Dog", "{2}{U}", "2/2", "Morph {1}", """
            { "entersAsCopy": { "types": ["creature"] }, "copyAsTurnedFaceUp": true }
            """, keywords: "Morph"));
        duel.Lands(Duel.P0, 4); // {3} casts it face down, {1} turns it face up
        var picks = new Queue<CardId>(new[] { grand, plain });
        var asked = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            if (!picks.TryDequeue(out var pick)) return new List<CardId>();
            asked.Add(pick);
            return request.Options.Where(o => o.Id == pick).Select(o => o.Id).ToList();
        };
        bool faceDownAtFirstOffer = false;
        string? copiedFirst = null;
        duel.Attacker.Act = (view, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (copiedFirst is null && asked.Count == 1 && !duel.Card(pup).TurnedFaceDown) copiedFirst = duel.Card(pup).Name;
            if (view.Step != Step.PrecombatMain) return PassPriority.Instance;
            if (duel.Card(pup).Zone == Zone.Hand) return Cast(pup)(legal) ?? PassPriority.Instance;
            if (duel.Card(pup).TurnedFaceDown && legal.OfType<TurnFaceUp>().FirstOrDefault(t => t.Card == pup && !t.ForManaCost) is { } up)
            {
                if (asked.Count == 0) faceDownAtFirstOffer = duel.Card(pup).Power == 2 && duel.Card(pup).Toughness == 2;
                return up;
            }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(4); // through the upkeep of player 0's next turn

        Assert.True(faceDownAtFirstOffer);
        Assert.Equal("Grand Bear", copiedFirst);
        Assert.Equal(new[] { grand, plain }, asked);
        Assert.Equal(("Plain Bear", false), (duel.Card(pup).Name, duel.Card(pup).TurnedFaceDown));
    }

    /// <summary>"Any player may have this spell deal 5 damage to them. If no one does, draw three cards.": the first player asked declines, the second accepts, so that player loses 5 life and nobody draws.</summary>
    [Fact]
    public async Task TheSecondPlayerTakesTheDamageAndNobodyDraws()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Blood Offer", "Sorcery", "{0}", null, "Any player may have this spell deal 5 damage to them. If no one does, draw three cards.", """
            { "spell": { "effects": [{ "anyPlayerMayTakeDamage": 5, "ifNoOne": [{ "draw": 3 }] }], "text": "Any player may have this spell deal 5 damage to them. If no one does, draw three cards." } }
            """));
        duel.Attacker.YesNo = (_, _) => false;
        duel.Defender.YesNo = (_, _) => true;
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((20, 15, 0), (Life(duel, Duel.P0), Life(duel, Duel.P1), duel.Game.State.GetPlayer(Duel.P0).Hand.Count));
    }

    /// <summary>"Any player may have this spell deal 5 damage to them. If no one does, draw three cards.": nobody accepts, so three cards are drawn and nobody loses life.</summary>
    [Fact]
    public async Task WhenNobodyTakesTheDamageThreeCardsAreDrawn()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Blood Offer", "Sorcery", "{0}", null, "Any player may have this spell deal 5 damage to them. If no one does, draw three cards.", """
            { "spell": { "effects": [{ "anyPlayerMayTakeDamage": 5, "ifNoOne": [{ "draw": 3 }] }], "text": "Any player may have this spell deal 5 damage to them. If no one does, draw three cards." } }
            """));
        duel.Attacker.YesNo = (_, _) => false;
        duel.Defender.YesNo = (_, _) => false;
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((20, 20, 3), (Life(duel, Duel.P0), Life(duel, Duel.P1), duel.Game.State.GetPlayer(Duel.P0).Hand.Count));
    }

    /// <summary>"Any player may have this spell deal 5 damage to them. If no one does, draw three cards.": the first player asked accepts, so the second is never asked.</summary>
    [Fact]
    public async Task WhenTheFirstPlayerAskedAcceptsTheSecondIsNotAsked()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Blood Offer", "Sorcery", "{0}", null, "Any player may have this spell deal 5 damage to them. If no one does, draw three cards.", """
            { "spell": { "effects": [{ "anyPlayerMayTakeDamage": 5, "ifNoOne": [{ "draw": 3 }] }], "text": "Any player may have this spell deal 5 damage to them. If no one does, draw three cards." } }
            """));
        var asked = new List<PlayerId>();
        duel.Attacker.YesNo = (_, _) => { asked.Add(Duel.P0); return true; };
        duel.Defender.YesNo = (_, _) => { asked.Add(Duel.P1); return true; };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((15, 20, 0), (Life(duel, Duel.P0), Life(duel, Duel.P1), duel.Game.State.GetPlayer(Duel.P0).Hand.Count));
        Assert.Equal(new[] { Duel.P0 }, asked);
    }

    /// <summary>"Put a creature card from your hand onto the battlefield. If you do, sacrifice it unless you pay its mana cost reduced by {2}.": paying taps the four lands of the reduced cost and the creature stays; declining sacrifices it.</summary>
    [Theory]
    [InlineData(true, Zone.Battlefield, 4)] // pays {2}{G}{G}: four lands tapped
    [InlineData(false, Zone.Graveyard, 0)] // declines: sacrificed, no land tapped
    public async Task ACreatureIsSacrificedUnlessItsReducedCostIsPaid(bool pays, Zone expected, int tapped)
    {
        var duel = new Duel();
        var drake = duel.InHand(Duel.P0, Make("Deep Drake", "Creature — Drake", "{4}{G}{G}", "5/5", "", null));
        var put = duel.InHand(Duel.P0, Make("Drop Back", "Sorcery", "{0}", null, "Put a creature card from your hand onto the battlefield. If you do, sacrifice it unless you pay its mana cost reduced by {2}.", """
            { "spell": { "effects": [{ "putFromHand": { "types": ["creature"] }, "one": true, "ifYouDo": [{ "sacrificeUnlessPaysManaCost": "enteredThisWay", "reducedBy": 2 }] }], "text": "Put a creature card from your hand onto the battlefield. If you do, sacrifice it unless you pay its mana cost reduced by {2}." } }
            """));
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Lands(Duel.P0, 2);
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == drake).Select(o => o.Id).ToList();
        duel.Attacker.YesNo = (_, _) => pays;
        duel.Attacker.Act = Steps(Cast(put));

        await duel.RunUntilTurn();

        Assert.Equal((expected, tapped), (duel.Card(drake).Zone, duel.Game.State.Battlefield.Select(duel.Card).Count(c => c.Tapped)));
    }

    /// <summary>"{0}: All damage that would be dealt to this creature this turn is dealt to target creature instead.": a later 3 damage to the creature goes to the target, which dies, and the creature survives.</summary>
    [Fact]
    public async Task DamageDealtToTheSourceThisTurnIsDealtToTheTargetInstead()
    {
        var duel = new Duel();
        var guard = duel.Add(Duel.P0, Make("Redirect Guard", "Creature — Soldier", "{2}", "2/2", "{0}: All damage that would be dealt to this creature this turn is dealt to target creature instead.", """
            { "abilities": [{ "cost": "{0}", "targets": ["creature"], "effects": [{ "redirectDamageFromThisTurn": "self", "to": "target" }], "text": "{0}: All damage that would be dealt to this creature this turn is dealt to target creature instead." }] }
            """));
        var bear = duel.Add(Duel.P1, Bear("Plain Bear"));
        var ping = duel.InHand(Duel.P1, Make("Dust Ping", "Instant", "{0}", null, "Dust Ping deals 3 damage to target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }], "text": "Dust Ping deals 3 damage to target creature." } }
            """));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == bear)).ToList();
        duel.Attacker.Act = Steps(legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == guard));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == guard)).ToList();
        duel.Defender.Act = (_, legal) =>
        {
            // Only once the ability has resolved, so the redirect is in force when the damage is dealt.
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(ping)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Graveyard), (duel.Card(guard).Zone, duel.Card(bear).Zone));
    }

    /// <summary>"When this enters, target player. Whenever this leaves the battlefield, that player gains 2 life.": destroyed later, the player chosen as it entered gains the life.</summary>
    [Fact]
    public async Task TheRememberedPlayerGainsLifeWhenThePermanentLeaves()
    {
        var duel = new Duel();
        var idol = duel.InHand(Duel.P0, Make("Oath Idol", "Artifact Creature — Idol", "{1}", "1/1", "When this enters, target player. Whenever this leaves the battlefield, that player gains 2 life.", """
            { "abilities": [{ "trigger": "enters", "targets": ["player"], "effects": [{ "rememberPlayer": "target" }], "text": "When this enters, target player." }, { "trigger": "leaves", "effects": [{ "gainLife": 2, "who": "chosenPlayer" }], "text": "Whenever this leaves the battlefield, that player gains 2 life." }] }
            """));
        var kill = duel.InHand(Duel.P0, Make("Dust Breaker", "Sorcery", "{0}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        duel.Lands(Duel.P0, 1); // {1} casts the idol
        var plan = new Queue<Func<IReadOnlyList<PlayerAction>, PlayerAction?>>(new[] { Cast(idol), Cast(kill) });
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1 || t.Card == idol)).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            // Each step waits for the stack to be empty, so the enters trigger has resolved before the idol is destroyed.
            if (duel.Game.State.Stack.Count > 0 || plan.Count == 0 || plan.Peek()(legal) is not { } action) return PassPriority.Instance;
            plan.Dequeue();
            return action;
        };

        await duel.RunUntilTurn();

        Assert.Equal((20, 22), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"Search your library for any number of creature cards with total mana value 6 or less and put them onto the battlefield": after a card of mana value 4 is chosen, only cards of mana value 2 or less are offered.</summary>
    [Fact]
    public async Task AfterAFourTheSearchOffersOnlyWhatFitsTheRemainingTotal()
    {
        var duel = new Duel(new[] { Bear("Big Bear", "4/4", "{3}{G}"), Bear("Small Bear", "2/2", "{1}{G}"), Bear("Tiny Bear", "1/1", "{G}") });
        var spell = duel.InHand(Duel.P0, Make("Gather Party", "Sorcery", "{0}", null, "Search your library for any number of creature cards with total mana value 6 or less and put them onto the battlefield.", """
            { "spell": { "effects": [{ "search": { "types": ["creature"] }, "count": 100, "totalManaValueAtMost": 6, "to": "battlefield" }], "text": "Search your library for any number of creature cards with total mana value 6 or less and put them onto the battlefield." } }
            """));
        var offers = new List<List<CardId>>();
        duel.Attacker.Choose = (_, request) =>
        {
            var ids = request.Options.Select(o => o.Id).ToList();
            offers.Add(ids);
            if (ids.Count == 0) return new List<CardId>();
            return new List<CardId> { offers.Count == 1 ? ids.Single(id => duel.Card(id).Name == "Big Bear") : ids[0] };
        };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var afterTheFour = offers.Skip(1).SelectMany(o => o).ToList();
        Assert.Equal(2, offers.Count); // the first offer, then the cards that fit the 2 left over; nothing after the 2
        Assert.Equal(new[] { "Small Bear", "Tiny Bear" }, afterTheFour.Select(id => duel.Card(id).Name).Order().ToArray());
        Assert.All(afterTheFour, id => Assert.True(duel.Card(id).ManaValue <= 2));
    }

    /// <summary>"You may reveal a creature card you own from outside the game. Put it into your hand.": a creature card in exile isn't offered, only the one outside the game.</summary>
    [Fact]
    public async Task ACardInExileIsNotOfferedFromOutsideTheGame()
    {
        var duel = new Duel(sideboard: new[] { Bear("Outside Bear") });
        var outside = duel.Game.State.GetPlayer(Duel.P0).Outside.Single();
        var exiled = PutInExile(duel, Duel.P0, Bear("Exiled Bear"));
        var call = duel.InHand(Duel.P0, Make("Outside Call", "Sorcery", "{0}", null, "You may reveal a creature card you own from outside the game. Put it into your hand.", """
            { "spell": { "effects": [{ "fromOutsideToHand": { "types": ["creature"] } }], "text": "You may reveal a creature card you own from outside the game. Put it into your hand." } }
            """));
        var offered = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Id));
            return request.Options.Take(1).Select(o => o.Id).ToList();
        };
        duel.Attacker.Act = Steps(Cast(call));

        await duel.RunUntilTurn();

        Assert.Equal(new[] { outside }, offered.Distinct().ToArray());
        Assert.Equal((Zone.Exile, Zone.Hand), (duel.Card(exiled).Zone, duel.Card(outside).Zone));
    }

    /// <summary>"At the beginning of your end step, if you've controlled this creature continuously since your turn began, you gain 1 life.": the end step of the turn it entered gains nothing; the end step of its controller's next turn does.</summary>
    [Theory]
    [InlineData(2, 20)] // the end step of the turn it entered: no trigger
    [InlineData(4, 21)] // the end step of the next turn: the trigger resolves
    public async Task AnEndStepTriggerNeedsTheCreatureControlledSinceYourTurnBegan(int untilTurn, int expectedLife)
    {
        var duel = new Duel();
        var vigil = duel.InHand(Duel.P0, Make("Vigil Bear", "Creature — Bear", "{1}{G}", "2/2", "At the beginning of your end step, if you've controlled this creature continuously since your turn began, you gain 1 life.", """
            { "abilities": [{ "trigger": "endStep", "if": "controlledSinceTurnStart", "effects": [{ "gainLife": 1 }], "text": "At the beginning of your end step, if you've controlled this creature continuously since your turn began, you gain 1 life." }] }
            """));
        duel.Add(Duel.P0, GenericCards.Forest); // {1}{G}: the green comes from a Forest
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Act = Steps(Cast(vigil));

        await duel.RunUntilTurn(untilTurn);

        Assert.Equal(expectedLife, Life(duel, Duel.P0));
    }

    /// <summary>"Manifest the top card of your library." of a creature card with "You may have it enter as a copy of a creature": it is just a face-down 2/2, and no copy is asked for.</summary>
    [Fact]
    public async Task AManifestedCardEntersAsATwoTwoWithoutACopyChoice()
    {
        var mirror = Make("Mirror Pup", "Creature — Dog", "{2}{U}", "3/3", "You may have this creature enter as a copy of any creature on the battlefield.", """
            { "entersAsCopy": { "types": ["creature"] } }
            """);
        var duel = new Duel(new[] { mirror });
        duel.Add(Duel.P1, Bear("Plain Bear", "3/3")); // a creature it could copy
        var top = duel.Game.State.GetPlayer(Duel.P0).Library.Single();
        var spell = duel.InHand(Duel.P0, Make("Hide Card", "Sorcery", "{0}", null, "Manifest the top card of your library.", """
            { "spell": { "effects": [{ "manifest": 1 }], "text": "Manifest the top card of your library." } }
            """));
        int asks = 0;
        duel.Attacker.YesNo = (_, _) => { asks++; return true; };
        duel.Attacker.Choose = (_, request) => { asks++; return request.Options.Take(request.Min).Select(o => o.Id).ToList(); };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((0, Zone.Battlefield, true, 2, 2), (asks, duel.Card(top).Zone, duel.Card(top).TurnedFaceDown, duel.Card(top).Power, duel.Card(top).Toughness));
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
