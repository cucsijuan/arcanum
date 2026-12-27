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
/// Vocabulary for damage floors, casting from an opponent's hand, copies of exiled cards, targeting and protection, damage to an equipped creature,
/// upkeep conditions, batched combat damage, chosen-color prevention and guesses about the hand. Cards are built from JSON scripts and played in a
/// small two-player game.
/// </summary>
public class CoreSetMoreVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"core-set-more-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
        public Duel(IEnumerable<CardDefinition>? attackerLibrary = null)
        {
            var lands = Enumerable.Repeat(GenericCards.Forest, 20).ToList();
            // No opening hands: each test puts exactly the cards it needs into hand.
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0, StartingHandSize = 0 }, new[]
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

    /// <summary>"Damage can't reduce your life total to less than 7": damage stops at 7 while you have 7 or more life, and applies normally below it.</summary>
    [Theory]
    [InlineData(20, 16, 7)] // the damage stops at 7
    [InlineData(6, 4, 2)] // already below 7: the damage applies normally
    public async Task DamageCantReduceYourLifeBelowSeven(int startLife, int damage, int expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Make("Iron Rampart", "Enchantment", "{0}", null, "As long as you have 7 or more life, damage that would reduce your life total to less than 7 reduces it to 7 instead.", """
            { "damageCantReduceYourLifeBelow": 7 }
            """));
        duel.Game.State.GetPlayer(Duel.P1).Life = startLife;
        var bolt = duel.InHand(Duel.P0, Bolt(damage));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(Cast(bolt));

        await duel.RunUntilTurn();

        Assert.Equal(expected, Life(duel, Duel.P1));
    }

    /// <summary>"When this enters, target opponent reveals their hand": you may cast an instant from it for free, and the creature isn't offered.</summary>
    [Fact]
    public async Task EntersLetsYouCastAnInstantFromTargetOpponentsHandForFree()
    {
        var duel = new Duel();
        var seal = duel.InHand(Duel.P0, Make("Peek Seal", "Enchantment", "{0}", null, "When this enters, target opponent reveals their hand. You may cast an instant or sorcery spell from among those cards without paying its mana cost.", """
            { "abilities": [{ "trigger": "enters", "targets": ["opponent"], "effects": [{ "castFromHandOfFree": "target", "revealed": { "types": ["instant", "sorcery"] } }], "text": "When this enters, target opponent reveals their hand. You may cast an instant or sorcery spell from among those cards without paying its mana cost." }] }
            """));
        var instant = duel.InHand(Duel.P1, Make("Quiet Gain", "Instant", "{0}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """));
        var creature = duel.InHand(Duel.P1, Bear("Shy Bear", "2/2", "{3}"));
        var offered = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(c => c.Id));
            return request.Options.Take(1).Select(c => c.Id).ToList();
        };
        duel.Attacker.Act = Steps(Cast(seal));

        await duel.RunUntilTurn();

        Assert.Equal((true, false, Zone.Graveyard, Zone.Hand, 21), (offered.Contains(instant), offered.Contains(creature), duel.Card(instant).Zone, duel.Card(creature).Zone, Life(duel, Duel.P0)));
    }

    /// <summary>"Exile target card and target card in another graveyard, then cast copies of them without paying their costs": both copies are cast, with no question.</summary>
    [Fact]
    public async Task BothExiledCardsAreCopiedAndTheCopiesCastWithoutAQuestion()
    {
        var duel = new Duel();
        var first = PutInGraveyard(duel, Duel.P1, Gain("Old Gain"));
        var second = PutInGraveyard(duel, Duel.P1, Gain("Older Gain"));
        var echo = duel.InHand(Duel.P0, Make("Grave Echo", "Sorcery", "{0}", null, "Exile target card from a graveyard and target card from another graveyard. You may cast copies of those cards without paying their mana costs.", """
            { "spell": { "targets": ["graveyardCard", "graveyardCard"], "effects": [{ "exile": "target" }, { "exile": "target2" }, { "castCopy": "exiled", "must": true }], "text": "Exile target card from a graveyard and target card from another graveyard. You may cast copies of those cards without paying their mana costs." } }
            """));
        int questions = 0;
        duel.Attacker.Targets = (_, request) => new[] { request.LegalAt(0).First(t => t.Card == first), request.LegalAt(1).First(t => t.Card == second) };
        duel.Attacker.YesNo = (_, _) => { questions++; return false; };
        duel.Attacker.Act = Steps(Cast(echo));

        await duel.RunUntilTurn();

        Assert.Equal((22, 0), (Life(duel, Duel.P0), questions));
    }

    /// <summary>"That creature's {T} abilities can't be activated this turn": with permanent, not on later turns either.</summary>
    [Theory]
    [InlineData(true, false)] // permanent: not offered on the opponent's later turn
    [InlineData(false, true)] // this turn only: offered again on that later turn
    public async Task TheTapAbilityOfTheTargetStaysOffWhenPermanent(bool permanent, bool offeredLater)
    {
        var duel = new Duel();
        var tapper = duel.Add(Duel.P1, Make("Tapper Bear", "Creature — Bear", "{1}", "2/2", "{T}: You gain 1 life.", """
            { "abilities": [{ "cost": "{T}", "effects": [{ "gainLife": 1 }], "text": "{T}: You gain 1 life." }] }
            """));
        var flag = permanent ? "true" : "false";
        var stillness = duel.InHand(Duel.P0, Make("Still Charm", "Sorcery", "{0}", null, "Target creature's {T} abilities can't be activated this turn.", $$"""
            { "spell": { "targets": ["creature"], "effects": [{ "cantActivateThisTurn": "target", "permanent": {{flag}} }], "text": "Target creature's {T} abilities can't be activated this turn." } }
            """));
        AimAt(duel, tapper);
        duel.Attacker.Act = Steps(Cast(stillness));
        bool offered = false;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Game.State.TurnNumber == 4 && legal.OfType<ActivateAbility>().Any(a => a.Source == tapper)) offered = true;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(5);

        Assert.Equal(offeredLater, offered);
    }

    /// <summary>"Enchanted creature deals no damage": the Aura's creature's combat damage to the player is prevented.</summary>
    [Fact]
    public async Task EnchantedCreatureDealsNoDamage()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Ash Bear"));
        duel.Game.SetupPermanent(Duel.P0, Make("Quiet Thorn", "Enchantment — Aura", "{0}", null, "Enchant creature\nEnchanted creature deals no damage.", """
            { "abilities": [{ "static": { "affects": "enchanted", "preventDamage": "dealtBy" }, "text": "Enchanted creature deals no damage." }] }
            """, "Enchant"), attachTo: bear);
        AttackWith(duel, bear);

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P1));
    }

    /// <summary>"Whenever this deals combat damage to a player, that player reveals their hand": the chosen card's namesakes leave hand, graveyard and library for exile.</summary>
    [Fact]
    public async Task CombatDamageExilesTheNamesakesOfACardChosenFromTheDamagedPlayersHand()
    {
        var duel = new Duel();
        var thief = duel.Add(Duel.P1, Make("Name Thief", "Creature — Thief", "{1}", "1/1", "Whenever this creature deals combat damage to a player, that player reveals their hand. You choose a nonland card from it. Exile all cards with that name from their hand, graveyard, and library.", """
            { "abilities": [{ "trigger": "combatDamageToPlayer", "effects": [{ "namesakesOfChosenFromHand": "triggeredPlayer", "filter": { "not": ["land"] } }], "text": "Whenever this creature deals combat damage to a player, that player reveals their hand. You choose a nonland card from it. Exile all cards with that name from their hand, graveyard, and library." }] }
            """));
        duel.InHand(Duel.P0, Gain("Twin Gain"));
        duel.InHand(Duel.P0, Gain("Twin Gain"));
        PutInGraveyard(duel, Duel.P0, Gain("Twin Gain"));
        duel.Game.SetupInLibrary(Duel.P0, Gain("Twin Gain"));
        // The cards found in a hidden zone are the searcher's choice (rule 701.23b): all of them here.
        duel.Defender.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(thief) ? new[] { new AttackDeclaration(thief, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        var owned = duel.Game.State.GetPlayer(Duel.P0);
        int Named(IEnumerable<CardId> zone) => zone.Count(id => duel.Card(id).Name == "Twin Gain");
        Assert.Equal((4, 0, 0, 0), (Named(owned.Exile), Named(owned.Hand), Named(owned.Graveyard), Named(owned.Library)));
    }

    /// <summary>"When this attacks, you choose which creatures block": the attack trigger's controller's Block choice is used; the opponent isn't asked.</summary>
    [Fact]
    public async Task TheControllerOfTheAttackTriggerChoosesTheBlocks()
    {
        var duel = new Duel();
        var herald = duel.Add(Duel.P0, Make("Herald Bear", "Creature — Bear", "{1}", "2/2", "Whenever this creature attacks, you choose which creatures block this combat and how they block.", """
            { "abilities": [{ "trigger": "attacks", "effects": [{ "youChooseBlocksThisCombat": true }], "text": "Whenever this creature attacks, you choose which creatures block this combat and how they block." }] }
            """));
        var wall = duel.Add(Duel.P1, Bear("Ash Bear"));
        int attackerBlocks = 0, defenderBlocks = 0;
        AttackWith(duel, herald);
        duel.Attacker.Block = (_, _) => { attackerBlocks++; return new[] { new BlockDeclaration(wall, herald) }; };
        duel.Defender.Block = (_, _) => { defenderBlocks++; return Array.Empty<BlockDeclaration>(); };

        await duel.RunUntilTurn();

        Assert.Equal((1, 0, 20), (attackerBlocks, defenderBlocks, Life(duel, Duel.P1)));
    }

    /// <summary>"Search your library for an Island card and a Swamp card": one of each goes to hand, revealed.</summary>
    [Fact]
    public async Task SearchOneOfEachFindsAnIslandAndASwampForYourHand()
    {
        var duel = new Duel();
        var island = duel.Game.SetupInLibrary(Duel.P0, GenericCards.Island);
        var swamp = duel.Game.SetupInLibrary(Duel.P0, GenericCards.Swamp);
        var survey = duel.InHand(Duel.P0, Make("Twin Survey", "Sorcery", "{0}", null, "Search your library for an Island card and a Swamp card. Reveal them, put them into your hand, then shuffle.", """
            { "spell": { "effects": [{ "searchOneOfEach": [{ "subtype": "Island" }, { "subtype": "Swamp" }], "to": "hand", "reveal": true }], "text": "Search your library for an Island card and a Swamp card. Reveal them, put them into your hand, then shuffle." } }
            """));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(survey));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Hand, Zone.Hand), (duel.Card(island).Zone, duel.Card(swamp).Zone));
    }

    /// <summary>"Can't be targeted by black or red spells your opponents control": an opponent's red spell can't target it; its controller's can.</summary>
    [Theory]
    [InlineData(true, Zone.Graveyard, Zone.Graveyard)] // the controller's own red spell targets it and it dies
    [InlineData(false, Zone.Hand, Zone.Battlefield)] // an opponent's red spell can't target it
    public async Task AnOpponentsRedSpellCantTargetIt(bool ownerCasts, Zone sparkZone, Zone targetZone)
    {
        var duel = new Duel();
        var target = duel.Add(Duel.P0, Make("Shielded Bear", "Creature — Bear", "{1}", "2/2", "This creature can't be targeted by black or red spells your opponents control.", """
            { "cantBeTargetedBySpells": { "colors": ["B", "R"] }, "cantBeTargetedByOnlyOpponents": true }
            """));
        var caster = ownerCasts ? Duel.P0 : Duel.P1;
        duel.Lands(caster, 1);
        var spark = duel.InHand(caster, Make("Crimson Spark", "Instant", "{R}", null, "This spell deals 3 damage to target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }], "text": "This spell deals 3 damage to target creature." } }
            """));
        var act = Steps(Cast(spark));
        if (ownerCasts) duel.Attacker.Act = act;
        else duel.Defender.Act = act;

        await duel.RunUntilTurn();

        Assert.Equal((sparkZone, targetZone), (duel.Card(spark).Zone, duel.Card(target).Zone));
    }

    /// <summary>"This creature loses defender and gains trample": the change is permanent, so it still has no defender two turns later.</summary>
    [Fact]
    public async Task LosingDefenderIsPermanent()
    {
        var duel = new Duel();
        var wall = duel.Add(Duel.P0, Make("Warding Palisade", "Creature — Wall", "{1}", "0/4", "{0}: This creature loses defender and gains trample.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "pump": [0, 0], "what": "self", "keywords": ["Trample"], "loseKeywords": ["Defender"], "permanent": true }], "text": "{0}: This creature loses defender and gains trample." }] }
            """, "Defender"));
        duel.Attacker.Act = Steps(Activate(wall));

        await duel.RunUntilTurn(4);

        Assert.Equal((false, true), (duel.Card(wall).Has(Keyword.Defender), duel.Card(wall).Has(Keyword.Trample)));
    }

    /// <summary>"The next sorcery spell you cast this turn can be cast as though it had flash": one sorcery, cast on the opponent's turn.</summary>
    [Fact]
    public async Task TheNextSorceryCanBeCastOnTheOpponentsTurnOnlyOnce()
    {
        var duel = new Duel();
        var charm = duel.InHand(Duel.P0, Make("Flash Charm", "Instant", "{0}", null, "The next sorcery spell you cast this turn can be cast as though it had flash.", """
            { "spell": { "effects": [{ "nextSpellFlash": { "types": ["sorcery"] } }], "text": "The next sorcery spell you cast this turn can be cast as though it had flash." } }
            """));
        var first = duel.InHand(Duel.P0, Gain("Flash Gain"));
        var second = duel.InHand(Duel.P0, Gain("Flash Gain"));
        var steps = Steps(Cast(charm), Cast(first), Cast(second));
        duel.Attacker.Act = (view, legal) => duel.Game.State.TurnNumber == 2 ? steps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn(3);

        Assert.Equal((21, Zone.Graveyard, Zone.Hand), (Life(duel, Duel.P0), duel.Card(first).Zone, duel.Card(second).Zone));
    }

    /// <summary>"The next creature spell you cast this turn has flash, can't be countered, and enters with a +1/+1 counter": a counterspell doesn't stop it.</summary>
    [Fact]
    public async Task TheNextCreatureSpellEntersWithACounterAndCantBeCountered()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var charm = duel.InHand(Duel.P0, Make("Surge Charm", "Instant", "{0}", null, "The next creature spell you cast this turn has flash, can't be countered, and enters with a +1/+1 counter on it.", """
            { "spell": { "effects": [{ "nextCreatureSpell": { "flash": true, "uncounterable": true, "counters": 1 } }], "text": "The next creature spell you cast this turn has flash, can't be countered, and enters with a +1/+1 counter on it." } }
            """));
        var creature = duel.InHand(Duel.P0, Bear("Surge Bear", "2/2", "{1}"));
        var counter = duel.InHand(Duel.P1, Make("Quiet Rebuke", "Instant", "{0}", null, "Counter target creature spell.", """
            { "spell": { "targets": [{ "kind": "spell", "filter": { "types": ["creature"] } }], "effects": [{ "counter": "target" }], "text": "Counter target creature spell." } }
            """));
        var steps = Steps(Cast(charm), Cast(creature));
        duel.Attacker.Act = (view, legal) => duel.Game.State.TurnNumber == 2 ? steps(view, legal) : PassPriority.Instance;
        duel.Defender.Act = (_, legal) => Cast(counter)(legal) ?? PassPriority.Instance;

        await duel.RunUntilTurn(3);

        Assert.Equal((Zone.Battlefield, 3), (duel.Card(creature).Zone, duel.Card(creature).Power));
    }

    /// <summary>"Destroy the creature this Aura's Equipment is attached to": each upkeep, the creature wearing the Equipment is destroyed.</summary>
    [Fact]
    public async Task AttachedHostDestroysTheCreatureWearingTheEquipment()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        var blade = duel.Game.SetupPermanent(Duel.P0, Make("Brass Blade", "Artifact — Equipment", null, null, "", null), attachTo: bear);
        duel.Game.SetupPermanent(Duel.P0, Make("Rust Curse", "Enchantment — Aura", "{0}", null, "Enchant Equipment\nAt the beginning of each upkeep, destroy the creature wearing enchanted Equipment.", """
            { "aura": { "kind": "permanent", "filter": { "subtype": "Equipment" } }, "abilities": [{ "trigger": "eachUpkeep", "effects": [{ "destroy": "attachedHost" }], "text": "At the beginning of each upkeep, destroy the creature wearing enchanted Equipment." }] }
            """, "Enchant"), attachTo: blade);

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
    }

    /// <summary>"Exile the top four cards of your library. Choose an instant or sorcery card exiled this way and copy it three times": the copies are cast.</summary>
    [Fact]
    public async Task ExileTheTopFourAndCastThreeCopiesOfAnInstantOrSorcery()
    {
        // Only instants and sorceries in the library, so whatever the shuffle puts on top is a legal choice.
        var gain = Make("Top Gain", "Instant", "{0}", null, "You gain 1 life.", """
            { "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }
            """);
        var duel = new Duel(Enumerable.Repeat(gain, 20));
        var sift = duel.InHand(Duel.P0, Make("Sift Echo", "Sorcery", "{0}", null, "Exile the top four cards of your library. Choose an instant or sorcery card exiled this way. Copy that card three times. You may cast the copies without paying their mana costs.", """
            { "spell": { "effects": [{ "exileTop": 4 }, { "copyOneExiledThisWay": { "types": ["instant", "sorcery"] }, "times": 3 }], "text": "Exile the top four cards of your library. Choose an instant or sorcery card exiled this way. Copy that card three times. You may cast the copies without paying their mana costs." } }
            """));
        duel.Attacker.Act = Steps(Cast(sift));

        await duel.RunUntilTurn();

        Assert.Equal((23, 4), (Life(duel, Duel.P0), duel.Game.State.GetPlayer(Duel.P0).Exile.Count));
    }

    /// <summary>"You can't play lands": no land is offered, and the land stays in hand.</summary>
    [Fact]
    public async Task YouCantPlayLands()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Barren Seal", "Enchantment", "{0}", null, "You can't play lands.", """{ "youCantPlayLands": true }"""));
        var land = duel.InHand(Duel.P0, GenericCards.Forest);
        bool offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<PlayLand>().Any();
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal((false, Zone.Hand), (offered, duel.Card(land).Zone));
    }

    /// <summary>"Protection from each color": an already attached white Aura stays, and a red spell can't target the creature.</summary>
    [Fact]
    public async Task ProtectionFromEachColorKeepsAnAuraAndStopsARedSpell()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Ash Bear"));
        var halo = duel.Game.SetupPermanent(Duel.P0, Make("Pale Halo", "Enchantment — Aura", "{W}", null, "Enchant creature\nEnchanted creature gets +0/+0.", """
            { "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0] }, "text": "Enchanted creature gets +0/+0." }] }
            """, "Enchant"), attachTo: bear);
        duel.Game.SetupPermanent(Duel.P0, Make("Ward Shroud", "Enchantment — Aura", "{0}", null, "Enchant creature\nEnchanted creature has protection from each color.\nThis effect doesn't remove Auras.", """
            { "protectionDoesntRemoveAuras": true, "abilities": [{ "static": { "affects": "enchanted", "protectionFromEachColor": true }, "text": "Enchanted creature has protection from each color." }] }
            """, "Enchant"), attachTo: bear);
        duel.Lands(Duel.P1, 1);
        var spark = duel.InHand(Duel.P1, Make("Crimson Spark", "Instant", "{R}", null, "This spell deals 3 damage to target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }], "text": "This spell deals 3 damage to target creature." } }
            """));
        duel.Defender.Act = Steps(Cast(spark));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, true, Zone.Hand), (duel.Card(halo).Zone, duel.Card(halo).AttachedTo == bear, duel.Card(spark).Zone));
    }

    /// <summary>"Prevent damage from each source equal to the number of creatures you control": 3 damage to the equipped creature becomes 1 with two creatures.</summary>
    [Fact]
    public async Task EquippedCreatureTakesLessDamageFromEachSourceForEachCreatureYouControl()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Ash Bear", "3/3"));
        duel.Add(Duel.P0, Bear("Marsh Bear"));
        duel.Game.SetupPermanent(Duel.P0, Make("Guard Blade", "Artifact — Equipment", "{1}", null, "Prevent damage from each source that would be dealt to equipped creature, equal to the number of creatures you control.", """
            { "preventsFromEachSourceToEquipped": { "count": { "types": ["creature"], "controller": "you" } } }
            """), attachTo: bear);
        var bolt = duel.InHand(Duel.P1, Bolt(3));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == bear)).ToList();
        duel.Defender.Act = Steps(Cast(bolt));

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(bear).Zone);
    }

    /// <summary>"At the beginning of each upkeep, if you lost life last turn, you gain 1 life."</summary>
    [Fact]
    public async Task EachUpkeepIfYouLostLifeLastTurnYouGainLife()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Mourning Vow", "Enchantment", "{0}", null, "At the beginning of each upkeep, if you lost life last turn, you gain 1 life.", """
            { "abilities": [{ "trigger": "eachUpkeep", "if": "youLostLifeLastTurn", "effects": [{ "gainLife": 1 }], "text": "At the beginning of each upkeep, if you lost life last turn, you gain 1 life." }] }
            """));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(4);

        // The attack of turn 2 costs 2 life; the upkeep of turn 3 gains 1 back.
        Assert.Equal(19, Life(duel, Duel.P0));
    }

    /// <summary>"At the beginning of each upkeep, if an opponent lost life last turn, you gain 1 life."</summary>
    [Fact]
    public async Task EachUpkeepIfAnOpponentLostLifeLastTurnYouGainLife()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Gloating Vow", "Enchantment", "{0}", null, "At the beginning of each upkeep, if an opponent lost life last turn, you gain 1 life.", """
            { "abilities": [{ "trigger": "eachUpkeep", "if": "opponentLostLifeLastTurn", "effects": [{ "gainLife": 1 }], "text": "At the beginning of each upkeep, if an opponent lost life last turn, you gain 1 life." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Ash Bear"));
        AttackWith(duel, bear);

        await duel.RunUntilTurn(3);

        // The attack of turn 1 costs the opponent 2 life; the upkeep of turn 2 gains 1.
        Assert.Equal(21, Life(duel, Duel.P0));
    }

    /// <summary>"As long as you control each creature with the greatest power, creatures you control get +1/+0": a tie with an opponent's creature turns it off.</summary>
    [Theory]
    [InlineData(0, 4)] // no opposing creature: you control the greatest power
    [InlineData(2, 4)] // a smaller opposing creature
    [InlineData(3, 3)] // a tie with an opposing creature
    public async Task YourCreaturesGetThePumpOnlyWhileYouControlEachGreatestPower(int opposingPower, int expected)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Crown of Stature", "Enchantment", "{0}", null, "As long as you control each creature with the greatest power, creatures you control get +1/+0.", """
            { "abilities": [{ "static": { "affects": "creatures:you", "pump": [1, 0], "while": "controlEachGreatestPower" }, "text": "As long as you control each creature with the greatest power, creatures you control get +1/+0." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Ash Bear", "3/3"));
        if (opposingPower > 0) duel.Add(Duel.P1, Bear("Marsh Bear", $"{opposingPower}/{opposingPower}"));

        await duel.RunUntilTurn();

        Assert.Equal(expected, duel.Card(bear).Power);
    }

    /// <summary>"Whenever this is dealt combat damage, you gain that much life": noncombat damage doesn't trigger it, combat damage does.</summary>
    [Fact]
    public async Task OnlyCombatDamageTriggersTheBatchedLifeGain()
    {
        var duel = new Duel();
        var ward = duel.Add(Duel.P0, Make("Stone Ward", "Creature — Wall", "{1}", "0/5", "Whenever this creature is dealt combat damage, you gain that much life.", """
            { "abilities": [{ "trigger": "dealtCombatDamage", "batched": true, "sumAmounts": true, "effects": [{ "gainLife": "triggerAmount" }], "text": "Whenever this creature is dealt combat damage, you gain that much life." }] }
            """));
        var bolt = duel.InHand(Duel.P1, Bolt(2));
        var bear = duel.Add(Duel.P1, Bear("Ash Bear"));
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == ward)).ToList();
        duel.Defender.Act = Steps(Cast(bolt));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Block = (_, _) => new[] { new BlockDeclaration(ward, bear) };

        await duel.RunUntilTurn(3);

        // Two noncombat damage gains nothing; the two combat damage gains two.
        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"Whenever you activate an ability of an artifact, you gain 1 life": only the artifact's ability triggers it.</summary>
    [Fact]
    public async Task ActivatingAnArtifactsAbilityTriggersButACreaturesDoesNot()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Gear Watcher", "Enchantment", "{0}", null, "Whenever you activate an ability of an artifact, you gain 1 life.", """
            { "abilities": [{ "trigger": "youActivateNonManaAbility", "filter": { "types": ["artifact"] }, "effects": [{ "gainLife": 1 }], "text": "Whenever you activate an ability of an artifact, you gain 1 life." }] }
            """));
        var trinket = duel.Add(Duel.P0, Make("Gear Trinket", "Artifact", null, null, "{0}: Nothing happens.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 0 }], "text": "{0}: Nothing happens." }] }
            """));
        var tinker = duel.Add(Duel.P0, Make("Tinker Bear", "Creature — Bear", "{1}", "2/2", "{0}: Nothing happens.", """
            { "abilities": [{ "cost": "{0}", "effects": [{ "gainLife": 0 }], "text": "{0}: Nothing happens." }] }
            """));
        duel.Attacker.Act = Steps(Activate(trinket), Activate(tinker));

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }

    /// <summary>"Choose a color. Prevent all damage that sources of that color would deal to target opponent this turn": only that color is prevented.</summary>
    [Fact]
    public async Task ChosenColorDamageIsPreventedAndOtherColorsAreNot()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var warding = duel.InHand(Duel.P0, Make("Warding Hue", "Sorcery", "{0}", null, "Choose a color. Prevent all damage that sources of that color would deal to target opponent this turn.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "chooseColor": true }, { "preventDamage": true, "to": "target", "sources": { "chosenColor": true } }], "text": "Choose a color. Prevent all damage that sources of that color would deal to target opponent this turn." } }
            """));
        var crimson = duel.InHand(Duel.P0, Make("Crimson Bolt", "Instant", "{R}", null, "This spell deals 3 damage to target opponent.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "damage": 3, "to": "target" }], "text": "This spell deals 3 damage to target opponent." } }
            """));
        var tide = duel.Add(Duel.P0, Bear("Tide Bear", "2/2", "{U}"));
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Red");
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        // The second spell waits until the first has resolved, so the prevention is in place when the red spell is dealt.
        var steps = Steps(Cast(warding), Cast(crimson));
        duel.Attacker.Act = (view, legal) => duel.Game.State.Stack.Count == 0 ? steps(view, legal) : PassPriority.Instance;
        AttackWith(duel, tide);

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"The triggered player guesses whether a card's mana value is greater than 4": a wrong guess lets you cast the card without paying its cost.</summary>
    [Theory]
    [InlineData(0, Zone.Hand)] // "It's greater" is right: the card stays in hand
    [InlineData(1, Zone.Battlefield)] // "It isn't greater" is wrong: the card is cast without paying its cost
    public async Task AWrongGuessLetsYouCastTheChosenCardFree(int answer, Zone zone)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Gamble Ward", "Enchantment", "{0}", null, "At the beginning of each upkeep, choose a card in your hand. The triggered player guesses whether its mana value is greater than 4. If the player guessed wrong, you may cast that card without paying its mana cost.", """
            { "abilities": [{ "trigger": "eachUpkeep", "effects": [{ "guessHandCardManaValue": "triggeredPlayer", "greaterThan": 4 }], "text": "At the beginning of each upkeep, choose a card in your hand. The triggered player guesses whether its mana value is greater than 4. If the player guessed wrong, you may cast that card without paying its mana cost." }] }
            """));
        var card = duel.InHand(Duel.P0, Bear("Heavy Bear", "2/2", "{5}"));
        duel.Defender.Option = (_, _) => answer;

        await duel.RunUntilTurn(3);

        Assert.Equal(zone, duel.Card(card).Zone);
    }

    /// <summary>"Your life total becomes your starting life total": 20 again.</summary>
    [Fact]
    public async Task YourLifeTotalBecomesTheStartingLifeTotal()
    {
        var duel = new Duel();
        duel.Game.State.GetPlayer(Duel.P0).Life = 13;
        var reset = duel.InHand(Duel.P0, Make("Clean Slate Rite", "Sorcery", "{0}", null, "Your life total becomes your starting life total.", """
            { "spell": { "effects": [{ "lifeBecomes": "startingLife", "who": "you" }], "text": "Your life total becomes your starting life total." } }
            """));
        duel.Attacker.Act = Steps(Cast(reset));

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P0));
    }

    /// <summary>"As long as an opponent owns a card in exile, creatures you control get +1/+1": the opponents-owned-in-exile count drives the condition.</summary>
    [Theory]
    [InlineData(true, 3)] // a card an opponent owns is in exile
    [InlineData(false, 2)] // none is
    public async Task YourCreaturesGetThePumpWhileAnOpponentOwnsACardInExile(bool exiled, int expected)
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, Make("Exile Lord", "Enchantment", "{0}", null, "As long as an opponent owns a card in exile, creatures you control get +1/+1.", """
            { "abilities": [{ "static": { "affects": "creatures:you", "pump": [1, 1], "while": { "atLeast": "opponentsOwnedInExile", "value": 1 } }, "text": "As long as an opponent owns a card in exile, creatures you control get +1/+1." }] }
            """));
        var bear = duel.Add(Duel.P0, Bear("Ash Bear"));
        if (exiled) duel.Game.SetupExiledUntilLeaves(Duel.P1, Bear("Marsh Bear"), source);

        await duel.RunUntilTurn();

        Assert.Equal(expected, duel.Card(bear).Power);
    }
}
