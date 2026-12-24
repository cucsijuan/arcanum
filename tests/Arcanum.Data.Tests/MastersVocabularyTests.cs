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
/// Vocabulary for chosen colors, Aura curses on players, mulligans, chosen sources and names, emblems, alternative costs, reveals as costs,
/// reanimation, flashback with X and graveyard triggers. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class MastersVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"masters-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

        /// <summary>The attacker's library: forests unless a test gives its own cards (the library is shuffled when the game starts).</summary>
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null, int startingHandSize = 0)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands unless a test asks for one: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = startingHandSize }, new[]
            {
                new PlayerSetup("Attacker", Attacker, attackerLibrary?.ToList() ?? lands),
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

    /// <summary>"Choose a color. This creature becomes that color until end of turn": only the chosen color, and the original color is back next turn.</summary>
    [Fact]
    public async Task TheCreatureHasOnlyTheChosenColorUntilEndOfTurn()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Verdant Bear", "Creature — Bear", "{G}", "2/2", "{0}: Choose a color. This creature becomes that color until end of turn.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "chooseColor": true }, { "become": "self", "setChosenColor": true }], "text": "{0}: Choose a color. This creature becomes that color until end of turn." }] }
            """));
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Blue");
        var activate = Activate(bear);
        bool activated = false;
        IReadOnlyList<string> during = Array.Empty<string>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (activated)
            {
                if (during.Count == 0 && duel.Game.State.Stack.Count == 0) during = duel.Card(bear).Colors;
                return PassPriority.Instance;
            }
            if (activate(legal) is { } action) { activated = true; return action; }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { "U" }, during);
        Assert.Equal(new[] { "G" }, duel.Card(bear).Colors);
    }

    /// <summary>"Enchant player. Whenever a creature attacks enchanted player, put a +1/+1 counter on that creature": only attacks on the enchanted player count.</summary>
    [Theory]
    [InlineData(true, 3)] // the curse enchants the defending player, who is attacked
    [InlineData(false, 2)] // the curse enchants the attacker, who attacks the other player: no counter
    public async Task AnAuraOnAPlayerTriggersOnlyForAttacksOnThatPlayer(bool enchantsDefender, int expectedPower)
    {
        var duel = new Duel();
        var curse = duel.InHand(Duel.P0, Make("Sour Curse", "Enchantment — Aura Curse", "{0}", null, "Enchant player\nWhenever a creature attacks enchanted player, put a +1/+1 counter on that creature.", """
            { "aura": "player", "abilities": [{ "trigger": "creatureAttacks", "filter": { "types": ["creature"], "controller": "any", "attackingEnchantedPlayer": true }, "effects": [{ "counters": 1, "what": "triggered" }], "text": "Whenever a creature attacks enchanted player, put a +1/+1 counter on that creature." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Ash Bear"));
        var enchanted = enchantsDefender ? Duel.P1 : Duel.P0;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == enchanted)).ToList();
        duel.Attacker.Act = Steps(Cast(curse));
        AttackWith(duel, bear);

        await duel.RunUntilTurn();

        Assert.Equal(expectedPower, duel.Card(bear).Power);
    }

    /// <summary>"Any time you could mulligan and this card is in your hand, you may exile your hand and draw that many cards": no mulligan is counted.</summary>
    [Fact]
    public async Task APlayerWhoDoesntKeepCanExileTheHandInsteadOfAMulligan()
    {
        var powder = Make("Pale Powder", "Enchantment", "{0}", null, "Any time you could mulligan and this card is in your hand, you may exile all the cards from your hand, then draw that many cards.", """
            { "exileHandInsteadOfMulligan": true }
            """);
        // Every card in the library is the powder, so the opening hand of seven is all powder.
        var duel = new Duel(Enumerable.Repeat(powder, 20), startingHandSize: 7);
        var asked = new List<int>();
        duel.Attacker.KeepHand = (_, mulligans) => { asked.Add(mulligans); return asked.Count > 1; };

        await duel.RunUntilTurn();

        var owned = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Equal(7, owned.Hand.Count);
        Assert.Equal(7, owned.Exile.Count);
        Assert.Equal(new[] { 0, 0 }, asked.ToArray());
    }

    /// <summary>"Choose a red source. Prevent all damage that source would deal this turn": only red sources are offered.</summary>
    [Fact]
    public async Task OnlyRedSourcesAreOfferedAsTheChosenSource()
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Make("Crimson Bear", "Creature — Bear", "{R}", "2/2", "", null));
        duel.Add(Duel.P1, Make("Verdant Bear", "Creature — Bear", "{G}", "2/2", "", null));
        duel.Add(Duel.P0, Bear("Plain Bear"));
        var ward = duel.InHand(Duel.P0, Make("Red Ward", "Sorcery", "{0}", null, "Choose a red source. Prevent all damage that source would deal this turn.", """
            { "spell": { "effects": [{ "preventDamage": true, "fromChosenSource": true, "sources": { "colors": ["R"] } }], "text": "Choose a red source. Prevent all damage that source would deal this turn." } }
            """));
        var offered = new List<string>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(c => c.Name ?? ""));
            return request.Options.Take(request.Min).Select(c => c.Id).ToList();
        };
        duel.Attacker.Act = Steps(Cast(ward));

        await duel.RunUntilTurn();

        Assert.Equal((true, false, false), (offered.Contains("Crimson Bear"), offered.Contains("Verdant Bear"), offered.Contains("Plain Bear")));
    }

    /// <summary>"Whenever you gain life this turn, each opponent loses that much life": life gained later this turn costs the opponent the same.</summary>
    [Fact]
    public async Task LifeGainedLaterThisTurnMakesTheOpponentLoseThatMuch()
    {
        var duel = new Duel();
        var seal = duel.InHand(Duel.P0, Make("Ledger Seal", "Sorcery", "{0}", null, "Whenever you gain life this turn, each opponent loses that much life.", """
            { "spell": { "effects": [{ "emblem": "Ledger emblem", "untilEndOfTurn": true, "emblemText": "Whenever you gain life this turn, each opponent loses that much life.", "abilities": [{ "trigger": "gainLife", "effects": [{ "loseLife": "triggerAmount", "who": "opponents" }], "text": "Whenever you gain life this turn, each opponent loses that much life." }] }], "text": "Whenever you gain life this turn, each opponent loses that much life." } }
            """));
        var gain = duel.InHand(Duel.P0, Make("Ledger Gain", "Sorcery", "{0}", null, "You gain 3 life.", """
            { "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }
            """));
        duel.Attacker.Act = Steps(Cast(seal), Cast(gain));

        await duel.RunUntilTurn();

        Assert.Equal((23, 17), (Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"As this enters, choose a card name. You have protection from the chosen name": a spell with that name can't target you, and a source with it deals no damage to you.</summary>
    [Fact]
    public async Task AChosenNameCantTargetYouAndItsDamageIsPrevented()
    {
        var duel = new Duel();
        var ward = duel.InHand(Duel.P0, Make("Name Ward", "Enchantment", "{0}", null, "As this enters, choose a card name. You have protection from the chosen name.", """
            { "chooseOnEnter": "cardName", "youHaveProtectionFromChosenName": true }
            """));
        var named = duel.Add(Duel.P1, Bear("Plain Spark"));
        var bolt = duel.InHand(Duel.P1, Bolt(3));
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Plain Spark");
        duel.Attacker.Act = Steps(Cast(ward));
        bool playerTargetable = false;
        duel.Defender.Targets = (_, request) =>
        {
            playerTargetable |= request.Specs.Select((_, i) => request.LegalAt(i)).Any(options => options.Any(t => t.Player == Duel.P0));
            return request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        };
        bool cast = false;
        duel.Defender.Act = (_, legal) => duel.Game.State.TurnNumber == 2 && Cast(bolt)(legal) is { } spark ? (cast = true, spark).spark : PassPriority.Instance; // not in response to the ward
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(named) ? new[] { new AttackDeclaration(named, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal(("Plain Spark", true, false, 20, 17), (duel.Card(ward).ChosenName, cast, playerTargetable, Life(duel, Duel.P0), Life(duel, Duel.P1)));
    }

    /// <summary>"Return target creature card from your graveyard to the battlefield": the reanimated creature is exiled, a cast creature stays, and a token enters.</summary>
    [Fact]
    public async Task AReanimatedCreatureIsExiledButACastCreatureAndATokenEnter()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Warded Gate", "Enchantment", "{0}", null, "Creature cards put onto the battlefield without being cast are exiled instead.", """
            { "uncastNontokenCreaturesExiled": true }
            """));
        var old = PutInGraveyard(duel, Duel.P0, Bear("Old Bear"));
        var fresh = duel.InHand(Duel.P0, Bear("Fresh Bear", "2/2", "{0}"));
        var maker = duel.InHand(Duel.P0, Make("Imp Maker", "Sorcery", "{0}", null, "Create a 1/1 red Imp creature token.", """
            { "spell": { "effects": [{ "tokens": 1, "token": { "name": "Imp", "types": "Creature — Imp", "power": 1, "toughness": 1, "colors": ["R"] } }], "text": "Create a 1/1 red Imp creature token." } }
            """));
        var raise = duel.InHand(Duel.P0, Make("Raise Spell", "Sorcery", "{0}", null, "Return target creature card from your graveyard to the battlefield.", """
            { "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] }, "text": "target creature card from your graveyard" }], "effects": [{ "reanimate": "target" }], "text": "Return target creature card from your graveyard to the battlefield." } }
            """));
        duel.Attacker.Act = Steps(Cast(fresh), Cast(maker), Cast(raise));

        await duel.RunUntilTurn();

        var imps = duel.Game.State.Battlefield.Count(id => duel.Card(id).Name == "Imp");
        Assert.Equal((Zone.Battlefield, Zone.Exile, 1), (duel.Card(fresh).Zone, duel.Card(old).Zone, imps));
    }

    /// <summary>"Spells with mana value 4 or more that aren't creature spells, and spells with {X} in their costs, can't be cast."</summary>
    [Theory]
    [InlineData("{3}{R}", "Sorcery", false)] // a noncreature spell with mana value 4
    [InlineData("{X}{R}", "Sorcery", false)] // a noncreature spell with {X}
    [InlineData("{2}{R}", "Sorcery", true)] // a noncreature spell with mana value 3
    [InlineData("{3}{R}", "Creature — Bear", true)] // a creature spell with mana value 4
    public async Task SpellsThatCantBeCastAreNotOffered(string cost, string typeLine, bool offered)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Theory Gate", "Enchantment", "{0}", null, "Spells with mana value 4 or more that aren't creature spells, and spells with {X} in their costs, can't be cast.", """
            { "spellsThatCantBeCast": [{ "not": ["creature"], "minManaValue": 4 }, { "not": ["creature"], "hasX": true }] }
            """));
        duel.Lands(Duel.P0, 4);
        bool creature = typeLine.Contains("Creature");
        var spell = duel.InHand(Duel.P0, creature
            ? Make("Theory Bear", typeLine, cost, "2/2", "", null)
            : Make("Theory Charm", typeLine, cost, null, "You gain 1 life.", """
                { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
                """));
        bool seen = false;
        duel.Attacker.Act = (_, legal) =>
        {
            seen |= legal.OfType<CastSpell>().Any(a => a.Card == spell);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(offered, seen);
    }

    /// <summary>"You may exile a green card from your hand rather than pay this spell's mana cost. If you do, X is its mana value": exiling a 3-mana green card gains 3 life.</summary>
    [Fact]
    public async Task ExilingAGreenCardAsTheAlternativeCostSetsX()
    {
        var duel = new Duel();
        var green = duel.InHand(Duel.P0, Make("Green Three", "Creature — Bear", "{2}{G}", "3/3", "", null));
        var wish = duel.InHand(Duel.P0, Make("Verdant Wish", "Sorcery", "{X}{G}{G}", null, "You may exile a green card from your hand rather than pay this spell's mana cost. If you do, X is that card's mana value. You gain X life.", """
            { "alternativeCost": { "cost": "{0}", "extra": { "exileFromHand": { "colors": ["G"] }, "exileFromHandSetsX": true } }, "spell": { "effects": [{ "gainLife": "X" }], "text": "You gain X life." } }
            """));
        duel.Attacker.Act = Steps(Cast(wish));

        await duel.RunUntilTurn();

        Assert.Equal((23, Zone.Exile), (Life(duel, Duel.P0), duel.Card(green).Zone));
    }

    /// <summary>"As an additional cost, discard two cards, one of which is an Island card": castable only with an Island among the two discards.</summary>
    [Theory]
    [InlineData(true, Zone.Graveyard)] // an Island and another card: castable
    [InlineData(false, Zone.Hand)] // two other cards: not castable
    public async Task AlternativeCostNeedsAnIslandAmongTheDiscards(bool hasIsland, Zone spellZone)
    {
        var duel = new Duel();
        var charm = duel.InHand(Duel.P0, Make("Island Charm", "Sorcery", "{2}{U}{U}", null, "Rather than pay this spell's mana cost, you may discard two cards, one of which is an Island card. You gain 1 life.", """
            { "alternativeCost": { "cost": "{0}", "extra": { "discard": 2, "discardIncluding": { "subtype": "Island" } } }, "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        if (hasIsland) duel.InHand(Duel.P0, GenericCards.Island);
        duel.InHand(Duel.P0, Bear("Spare Bear", "2/2", "{0}"));
        if (!hasIsland) duel.InHand(Duel.P0, Bear("Other Bear", "2/2", "{0}"));
        duel.Attacker.Act = Steps(Cast(charm));

        await duel.RunUntilTurn();

        Assert.Equal(spellZone, duel.Card(charm).Zone);
    }

    /// <summary>"{1}, reveal X white cards from your hand, sacrifice this artifact: you gain 3 life for each card revealed."</summary>
    [Fact]
    public async Task RevealingWhiteCardsAsACostGivesThreeLifeEach()
    {
        var duel = new Duel();
        var idol = duel.Add(Duel.P0, Make("Glow Idol", "Artifact", "{0}", null, "{1}, reveal X white cards from your hand, sacrifice this artifact: You gain 3 life for each card revealed.", """
            { "abilities": [{ "cost": "{1}, revealFromHand:X, sacrifice", "revealFilter": { "colors": ["W"] }, "effects": [{ "gainLife": { "quantity": "X", "times": 3 } }], "text": "{1}, reveal X white cards from your hand, sacrifice this artifact: You gain 3 life for each card revealed." }] }
            """));
        duel.Lands(Duel.P0, 1);
        var first = duel.InHand(Duel.P0, Make("Pale Guard", "Creature — Bear", "{W}", "1/1", "", null));
        var second = duel.InHand(Duel.P0, Make("Pale Herald", "Creature — Bear", "{W}", "1/1", "", null));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Choose = (_, request) => request.Options.Take(2).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Activate(idol));

        await duel.RunUntilTurn();

        Assert.Equal((26, Zone.Hand, Zone.Hand, Zone.Graveyard), (Life(duel, Duel.P0), duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(idol).Zone));
    }

    /// <summary>"Whenever this card is put into your hand from your graveyard, you gain 2 life": returning it triggers, drawing it doesn't.</summary>
    [Theory]
    [InlineData(true, 22)] // returned from the graveyard to hand: the ability happens
    [InlineData(false, 20)] // drawn from the library: no ability
    public async Task ReturnedFromTheGraveyardTriggersButADrawnCardDoesNot(bool returned, int expected)
    {
        var card = Make("Recall Bear", "Creature — Bear", "{0}", "2/2", "Whenever this card is put into your hand from your graveyard, you gain 2 life.", """
            { "abilities": [{ "trigger": "putIntoHandFromGraveyard", "effects": [{ "gainLife": 2 }], "text": "Whenever this card is put into your hand from your graveyard, you gain 2 life." }] }
            """);
        var duel = new Duel(returned ? null : Enumerable.Repeat(card, 20));
        if (returned) PutInGraveyard(duel, Duel.P0, card);
        var spell = returned
            ? Make("Recall Charm", "Sorcery", "{0}", null, "Return target creature card from your graveyard to your hand.", """
                { "spell": { "effects": [{ "returnFromGraveyard": { "types": ["creature"] } }], "text": "Return target creature card from your graveyard to your hand." } }
                """)
            : Make("Draw Charm", "Sorcery", "{0}", null, "Draw a card.", """
                { "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }
                """);
        var charm = duel.InHand(Duel.P0, spell);
        duel.Attacker.Act = Steps(Cast(charm));

        await duel.RunUntilTurn();

        Assert.Equal(expected, Life(duel, Duel.P0));
    }

    /// <summary>"Name a card. Reveal cards from the top of your library until you reveal the named card. Put that card into your hand and exile the other revealed cards. You lose 1 life for each card exiled this way."</summary>
    [Fact]
    public async Task NameThenRevealUntilTakesTheNamedCardAndLosesLifeForEachExile()
    {
        var filler = Bear("Hunt Filler", "1/1", "{0}");
        var gem = Bear("Hunt Gem", "1/1", "{0}");
        var duel = new Duel(Enumerable.Repeat(filler, 19));
        var gemId = duel.Game.SetupInLibrary(Duel.P0, gem);
        var seeker = duel.InHand(Duel.P0, Make("Hunt Seeker", "Sorcery", "{0}", null, "Name a card. Reveal cards from the top of your library until you reveal the named card. Put that card into your hand and exile the other revealed cards. You lose 1 life for each card exiled this way.", """
            { "spell": { "effects": [{ "nameThenRevealUntil": true }], "text": "Name a card. Reveal cards from the top of your library until you reveal the named card. Put that card into your hand and exile the other revealed cards. You lose 1 life for each card exiled this way." } }
            """));
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Hunt Gem");
        duel.Attacker.Act = Steps(Cast(seeker));

        await duel.RunUntilTurn();

        var owned = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Equal((Zone.Hand, 20 - owned.Exile.Count), (duel.Card(gemId).Zone, Life(duel, Duel.P0)));
    }

    /// <summary>"As this enters, choose an opponent. It enters with a -1/-1 counter for each creature that player controls": a 6/6 with two of them is a 4/4.</summary>
    [Fact]
    public async Task EntersWithCountersForTheCreaturesOfTheChosenOpponent()
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Bear("Marsh Bear"));
        duel.Add(Duel.P1, Bear("Reed Bear"));
        duel.Lands(Duel.P0, 6);
        var brute = duel.InHand(Duel.P0, Make("Gloom Brute", "Creature — Brute", "{6}", "6/6", "As this creature enters, choose an opponent. It enters with a -1/-1 counter on it for each creature that player controls.", """
            { "chooseOnEnter": "opponent", "entersWithCounterKind": "-1/-1", "entersWithCounters": { "count": { "types": ["creature"], "controller": "any", "controlledByChosenPlayer": true } } }
            """));
        duel.Attacker.Act = Steps(Cast(brute));

        await duel.RunUntilTurn();

        Assert.Equal((4, 4), (duel.Card(brute).Power, duel.Card(brute).Toughness));
    }

    /// <summary>"Flashback {R}{R}. As an additional cost to cast this spell from your graveyard, discard X cards. This spell deals X damage to any target."</summary>
    [Fact]
    public async Task FlashbackAnnouncesXDiscardsThatManyCardsAndDealsThatMuchDamage()
    {
        var duel = new Duel();
        var card = PutInGraveyard(duel, Duel.P0, Make("Split Flame", "Sorcery", "{X}{R}", null, "Flashback {R}{R}. As an additional cost to cast this spell from a graveyard, discard X cards. This spell deals X damage to any target.", """
            { "flashback": "{R}{R}", "flashbackExtra": { "discard": "X" }, "spell": { "targets": ["any"], "effects": [{ "divideDamage": "X" }], "text": "This spell deals X damage to any target." } }
            """));
        duel.Lands(Duel.P0, 2);
        duel.InHand(Duel.P0, Bear("Spare Bear", "2/2", "{0}"));
        duel.InHand(Duel.P0, Bear("Extra Bear", "2/2", "{0}"));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(Cast(card));

        await duel.RunUntilTurn();

        Assert.Equal((18, 0, Zone.Exile), (Life(duel, Duel.P1), duel.Game.State.GetPlayer(Duel.P0).Hand.Count, duel.Card(card).Zone));
    }

    /// <summary>"Whenever you cast a spell, if this card is in your graveyard, you gain 1 life": the ability works only from the graveyard.</summary>
    [Theory]
    [InlineData(true, 22)] // in the graveyard: the cast triggers it, and the spell gains 1 more
    [InlineData(false, 21)] // on the battlefield: the cast doesn't trigger it
    public async Task ACastTriggerWithFromGraveyardWorksOnlyFromTheGraveyard(bool inGraveyard, int expected)
    {
        var duel = new Duel();
        var watch = Make("Grave Watch", "Creature — Bear", "{0}", "1/1", "Whenever you cast a spell, if this card is in your graveyard, you gain 1 life.", """
            { "abilities": [{ "trigger": "castSpell", "fromGraveyard": true, "effects": [{ "gainLife": 1 }], "text": "Whenever you cast a spell, if this card is in your graveyard, you gain 1 life." }] }
            """);
        if (inGraveyard) PutInGraveyard(duel, Duel.P0, watch);
        else duel.Add(Duel.P0, watch);
        var gain = duel.InHand(Duel.P0, Gain("Plain Gain"));
        duel.Attacker.Act = Steps(Cast(gain));

        await duel.RunUntilTurn();

        Assert.Equal(expected, Life(duel, Duel.P0));
    }

    /// <summary>"When this enters, you may search your library or graveyard for an Aura that enchants creatures and put it onto the battlefield attached to this creature."</summary>
    [Fact]
    public async Task TheSearchOffersOnlyAurasThatCanEnchantTheSource()
    {
        var duel = new Duel();
        var creatureAura = PutInGraveyard(duel, Duel.P0, Make("Seek Aura", "Enchantment — Aura", "{0}", null, "Enchant creature", """
            { "aura": { "kind": "permanent", "filter": { "types": ["creature"] } } }
            """, "Enchant"));
        duel.Game.SetupInLibrary(Duel.P0, Make("Grove Aura", "Enchantment — Aura", "{0}", null, "Enchant land", """
            { "aura": { "kind": "permanent", "filter": { "types": ["land"] } } }
            """, "Enchant"));
        var seeker = duel.InHand(Duel.P0, Make("Seeker Bear", "Creature — Bear", "{1}", "2/2", "When this creature enters, you may search your library or graveyard for an Aura card that enchants creatures and put it onto the battlefield attached to this creature.", """
            { "abilities": [{ "trigger": "enters", "effects": [{ "searchHandOrLibrary": { "subtype": "Aura" }, "alsoGraveyard": true, "to": "battlefield", "attachTo": "self" }], "text": "When this creature enters, you may search your library or graveyard for an Aura card that enchants creatures and put it onto the battlefield attached to this creature." }] }
            """));
        duel.Lands(Duel.P0, 1);
        var offered = new List<string>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(c => c.Name ?? ""));
            return request.Options.Take(1).Select(c => c.Id).ToList();
        };
        duel.Attacker.Act = Steps(Cast(seeker));

        await duel.RunUntilTurn();

        Assert.Equal((true, false, Zone.Battlefield, true), (offered.Contains("Seek Aura"), offered.Contains("Grove Aura"), duel.Card(creatureAura).Zone, duel.Card(creatureAura).AttachedTo == seeker));
    }

    /// <summary>"tapForMana" lists the types to choose from: a repeated type is a mistake for "manaAmount" and an error.</summary>
    [Theory]
    [InlineData("{ \"tapForMana\": \"{C}{C}\" }", false)]
    [InlineData("{ \"tapForMana\": \"{C}\", \"manaAmount\": 2 }", true)]
    [InlineData("{ \"tapForMana\": \"{R}{G}\" }", true)]
    public void ARepeatedTypeOfManaIsAnError(string script, bool valid)
    {
        var error = Record.Exception(() => CardScriptParser.Parse(script));
        Assert.Equal(valid, error is null);
    }
}
