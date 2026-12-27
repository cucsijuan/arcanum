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
/// Vocabulary for boast abilities, foretelling given and made cheaper by permanents, snow mana counted by the spells it pays for, excess
/// damage, counters doubled and halved, a card with an ability in exile, creatures that enter as copies of a chosen one, a creature that
/// returns as an Aura, damage redirected until your next turn and more. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class BoastAndForetellVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"boast-foretell-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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
            Game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, new[]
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

        /// <summary>Last block request received, for assertions about block legality.</summary>
        public BlockRequest? LastBlockRequest { get; private set; }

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

        public Task<IReadOnlyList<BlockDeclaration>> DeclareBlockersAsync(GameView view, BlockRequest request)
        {
            LastBlockRequest = request;
            return Task.FromResult(Block(view, request));
        }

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

    private static List<Arcanum.Engine.State.Card> Mine(Duel duel, PlayerId player, string name) => duel.Game.State.PermanentsControlledBy(player).Where(c => c.Name == name).ToList();

    private static CardDefinition SnowLand(string color = "G") => Make($"Frozen {color} Field", "Snow Land", null, null, $"{{T}}: Add {{{color}}}.", $$"""
        { "tapForMana": "{{{color}}}" }
        """);

    private static CardDefinition Bolt(int damage = 3, string name = "Plain Spark") => Make(name, "Instant", "{0}", null, $"This spell deals {damage} damage to any target.", $$"""
        { "spell": { "targets": ["any"], "effects": [{ "damage": {{damage}}, "to": "target" }], "text": "This spell deals {{damage}} damage to any target." } }
        """);

    private static CardDefinition Boaster(string cost = "{0}") => Make("Loud Skald", "Creature — Human Warrior", "{2}", "2/2", $"Boast — {cost}: Put a +1/+1 counter on this creature.", $$"""
        { "abilities": [{ "cost": "{{cost}}", "boast": true, "effects": [{ "counters": 1, "what": "self" }], "text": "Boast — {{cost}}: Put a +1/+1 counter on this creature." }] }
        """);

    private static void AimAt(Duel duel, params CardId[] cards) => duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) =>
        cards.Select(c => request.LegalAt(i).FirstOrDefault(t => t.Card == c)).FirstOrDefault(t => t.Card is not null) is { Card: not null } hit ? hit : request.LegalAt(i).First()).ToList();

    [Theory]
    [InlineData(false, false, 0)] // didn't attack
    [InlineData(true, false, 1)]
    [InlineData(true, true, 2)]
    public async Task ABoastAbilityNeedsAnAttackAndWorksOnceEachTurn(bool attacks, bool twice, int counters)
    {
        var duel = new Duel();
        var skald = duel.Add(Duel.P0, Boaster());
        var listener = duel.Add(Duel.P0, Make("Keen Listener", "Creature — Human", "{1}", "1/1", "Whenever you activate a boast ability, put a +1/+1 counter on this creature.", """
            { "abilities": [{ "trigger": "youActivateBoast", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever you activate a boast ability, put a +1/+1 counter on this creature." }] }
            """));
        if (twice) duel.Add(Duel.P0, Make("Tale Hall", "Enchantment", "{1}", null, "Creatures you control can boast twice during each of your turns rather than once.", """
            { "yourCreaturesBoastTwice": true }
            """));
        duel.Attacker.Attack = (_, possible, defenders) => attacks && duel.Game.State.TurnNumber == 1 ? new[] { new AttackDeclaration(skald, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = Steps(Activate(skald), Activate(skald), Activate(skald));

        await duel.RunUntilTurn();

        Assert.Equal((counters, counters), (duel.Card(skald).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(listener).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public async Task BoastAbilitiesCostLess(int dragons, bool activated)
    {
        var duel = new Duel();
        var skald = duel.Add(Duel.P0, Boaster("{2}"));
        duel.Add(Duel.P0, Make("Dragon Friend", "Creature — Human", "{1}", "1/1", "Boast abilities you activate cost {1} less to activate for each Dragon you control.", """
            { "abilities": [{ "abilityCost": { "sources": {}, "boastOnly": true, "amount": { "count": { "subtype": "Dragon", "controller": "you" } } }, "text": "Boast abilities you activate cost {1} less to activate for each Dragon you control." }] }
            """));
        for (int i = 0; i < dragons; i++) duel.Add(Duel.P0, Make("Small Dragon", "Creature — Dragon", "{1}", "1/1", "", null));
        duel.Attacker.Attack = (_, _, defenders) => duel.Game.State.TurnNumber == 1 ? new[] { new AttackDeclaration(skald, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = Steps(Activate(skald));

        await duel.RunUntilTurn();

        Assert.Equal(activated ? 1 : 0, duel.Card(skald).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(1, false, true)] // one land pays {2} less {1}
    [InlineData(1, true, true)]
    [InlineData(0, false, false)]
    public async Task CardsInHandGetForetellAndItCostsLess(int lands, bool free, bool foretold)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, lands);
        var giver = duel.Add(Duel.P0, Make("Dozing Glutton", "Creature — Demon", "{1}", "0/3", "Each nonland card in your hand without foretell has foretell. Its foretell cost is equal to its mana cost reduced by {2}.\nWhenever you foretell a card, put a +1/+1 counter on this creature.", """
            { "handCardsHaveForetell": 2, "abilities": [{ "trigger": "youForetell", "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever you foretell a card, put a +1/+1 counter on this creature." }] }
            """));
        duel.Add(Duel.P0, free
            ? Make("Watchful Spirit", "Creature — Spirit", "{1}", "2/3", "The first card you foretell each turn costs {0} to foretell.", """{ "firstForetellEachTurnFree": true }""")
            : Make("Star Horse", "Creature — Horse", "{1}", "3/3", "Foretelling cards from your hand costs {1} less and can be done on any player's turn.", """{ "foretellReduction": 1, "foretellOnAnyTurn": true }"""));
        var bear = duel.InHand(Duel.P0, Bear("Planned Bear", "2/2", "{2}"));
        duel.Attacker.Act = Steps(Activate(bear), legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == bear && duel.Card(bear).Zone == Zone.Exile));

        await duel.RunUntilTurn(4);

        // Foretold on the first turn, cast for {0} on a later one.
        Assert.Equal(foretold ? Zone.Battlefield : Zone.Hand, duel.Card(bear).Zone);
        Assert.Equal(foretold ? 1 : 0, duel.Card(giver).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACardExiledFaceDownByAnEffectIsForetold()
    {
        var duel = new Duel();
        var teacher = duel.InHand(Duel.P0, Make("Star Teacher", "Creature — Angel", "{0}", "4/4", "When this creature enters, exile a card from your hand face down. It becomes foretold. Its foretell cost is its mana cost reduced by {2}.\nThis creature gets +1/+0 for each foretold card you own in exile.", """
            { "abilities": [{ "trigger": "enters", "effects": [{ "foretellFromHand": 2 }], "text": "When this creature enters, exile a card from your hand face down. It becomes foretold. Its foretell cost is its mana cost reduced by {2}." },
              { "static": { "affects": "self", "pump": ["foretoldInExile", 0] }, "text": "This creature gets +1/+0 for each foretold card you own in exile." }] }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Planned Bear", "2/2", "{4}"));
        duel.Attacker.Choose = (_, request) => request.Options.Any(o => o.Id == bear) ? new[] { bear } : request.Options.Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(teacher));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Exile, true, 5), (duel.Card(bear).Zone, duel.Card(bear).FaceDown, duel.Card(teacher).Power));
        Assert.Equal(2, duel.Card(bear).ForetoldCost!.ManaValue);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    public async Task ASpellCountsTheSnowManaSpentOnIt(int snow, int gained)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        for (int i = 0; i < snow; i++) duel.Add(Duel.P0, SnowLand());
        var spell = duel.InHand(Duel.P0, Make("Winter Rest", "Sorcery", "{3}", null, "You gain 1 life for each {S} spent to cast this spell.", """
            { "spell": { "effects": [{ "gainLife": "snowManaSpent" }], "text": "You gain 1 life for each {S} spent to cast this spell." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        // The snow lands are suggested first, since the spell counts their mana.
        Assert.Equal(20 + gained, Life(duel, Duel.P0));
    }

    [Theory]
    [InlineData("G", 1)]
    [InlineData("U", 0)] // snow mana, but of no color of the spell
    public async Task SnowManaOfTheSpellsColorsGivesItACounter(string color, int counters)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, SnowLand(color));
        if (color != "G") duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, Make("Border Rider", "Creature — Elf", "{1}", "3/2", "Whenever you cast a creature spell, if {S} of any of that spell's colors was spent to cast it, that creature enters with an additional +1/+1 counter on it.", """
            { "abilities": [{ "trigger": "castSpell", "filter": { "types": ["creature"], "snowManaOfItsColorsSpent": true }, "effects": [{ "entersWithAdditionalCounters": "triggered", "count": 1 }], "text": "Whenever you cast a creature spell, if {S} of any of that spell's colors was spent to cast it, that creature enters with an additional +1/+1 counter on it." }] }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Green Bear", "2/2", color == "G" ? "{G}" : "{1}{G}"));
        duel.Attacker.Act = Steps(Cast(bear));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, counters), (duel.Card(bear).Zone, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    [Theory]
    [InlineData("2/2", true)]
    [InlineData("3/3", false)]
    public async Task ExcessDamageIsNoticedOnceForEachPermanent(string size, bool excess)
    {
        var duel = new Duel();
        var giant = duel.Add(Duel.P0, Make("Cold Giant", "Creature — Giant", "{3}", "3/9", "Whenever a creature an opponent controls is dealt excess damage, if a Giant or spell you controlled dealt damage to it this turn, you gain 1 life.", """
            { "abilities": [{ "trigger": "excessDamage", "filter": { "types": ["creature", "planeswalker"], "controller": "opponent", "damagedThisTurnByYourPermanentOrSpell": { "subtype": "Giant" } }, "effects": [{ "gainLife": 1 }], "text": "Whenever a creature an opponent controls is dealt excess damage, if a Giant or spell you controlled dealt damage to it this turn, you gain 1 life." }] }
            """));
        var victim = duel.Add(Duel.P1, Bear("Small Bear", size));
        duel.Attacker.Attack = (_, _, defenders) => duel.Game.State.TurnNumber == 1 ? new[] { new AttackDeclaration(giant, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(victim, giant) };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, excess ? 21 : 20), (duel.Card(victim).Zone, Life(duel, Duel.P0)));
    }

    [Theory]
    [InlineData(false, 0)] // half of 1, rounded down
    [InlineData(true, 1)] // doubled, then halved, as its controller chooses
    public async Task CountersOpponentsPutAreHalved(bool doubled, int counters)
    {
        var duel = new Duel();
        CardDefinition Raider() => Make("Vast Raider", "Creature — Beast", "{6}", "6/6", "If you would put one or more counters on a permanent or player, put twice that many of each of those kinds of counters on that permanent or player instead.\nIf an opponent would put one or more counters on a permanent or player, they put half that many of each of those kinds of counters on that permanent or player instead, rounded down.", """
            { "doublesCountersYouPut": true, "halvesCountersOpponentsPut": true }
            """);
        duel.Add(Duel.P1, Raider());
        if (doubled) duel.Add(Duel.P0, Raider());
        var bear = duel.Add(Duel.P0, Bear());
        var grow = duel.InHand(Duel.P0, Make("Small Growth", "Sorcery", "{0}", null, "Put a +1/+1 counter on target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "counters": 1, "what": "target" }], "text": "Put a +1/+1 counter on target creature." } }
            """));
        AimAt(duel, bear);
        duel.Attacker.Option = (_, request) => Math.Max(0, request.Options.ToList().FindIndex(o => o.StartsWith("Twice")));
        duel.Attacker.Act = Steps(Cast(grow));

        await duel.RunUntilTurn();

        Assert.Equal(counters, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    public async Task ACardInExileKeepsTheAbilityItGained(int voyages, int counters)
    {
        var duel = new Duel();
        var sailor = duel.InHand(Duel.P0, Make("Far Sailor", "Creature — God", "{0}", "2/4", "When this creature enters, if you cast it, exile it. If you do, it gains \"Whenever a land you control enters, if this card is exiled, you may put a voyage counter on it. If you don't, return it to the battlefield with X +1/+1 counters on it and draw X cards, where X is the number of voyage counters on it.\"", """
            { "abilities": [{ "trigger": "enters", "if": "wasCast", "effects": [{ "exileSelfGaining": { "trigger": "landfall", "effects": [{ "counterOnExiledSelfOrReturn": "Keep sailing?", "kind": "voyage" }], "text": "Whenever a land you control enters, if this card is exiled, you may put a voyage counter on it. If you don't, return it to the battlefield with X +1/+1 counters on it and draw X cards, where X is the number of voyage counters on it." } }],
              "text": "When this creature enters, if you cast it, exile it. If you do, it gains \"Whenever a land you control enters, if this card is exiled, you may put a voyage counter on it. If you don't, return it to the battlefield with X +1/+1 counters on it and draw X cards, where X is the number of voyage counters on it.\"" }] }
            """));
        var lands = duel.InHand(Duel.P0, Make("Three Shores", "Sorcery", "{0}", null, "Put three lands from your hand onto the battlefield, one at a time.", """
            { "spell": { "effects": [{ "putFromHand": { "types": ["land"] }, "one": true }, { "putFromHand": { "types": ["land"] }, "one": true }, { "putFromHand": { "types": ["land"] }, "one": true }], "text": "Put three lands from your hand onto the battlefield, one at a time." } }
            """));
        int kept = 0;
        duel.Attacker.YesNo = (_, request) => request.Prompt != "Keep sailing?" || kept++ < voyages;
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(sailor), legal => duel.Game.State.Stack.Count == 0 && duel.Card(sailor).Zone == Zone.Exile ? Cast(lands)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, counters), (duel.Card(sailor).Zone, duel.Card(sailor).CounterCount(CounterKind.PlusOnePlusOne)));
        Assert.Equal(13 - counters, duel.Game.State.GetPlayer(Duel.P0).Library.Count);
    }

    [Fact]
    public async Task TheNextCreaturesToEnterAreCopiesAllAtOnce()
    {
        var duel = new Duel();
        var model = duel.Add(Duel.P1, Bear("Proud Giant", "5/5", "{5}"));
        var mirror = duel.InHand(Duel.P0, Make("Odd Mirror", "Sorcery", "{0}", null, "Choose target creature. The next time one or more creatures or planeswalkers enter this turn, they enter as copies of the chosen creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "nextEnteringAreCopiesOf": "target" }], "text": "Choose target creature. The next time one or more creatures or planeswalkers enter this turn, they enter as copies of the chosen creature." } }
            """));
        var pair = duel.InHand(Duel.P0, Make("Two Imps", "Sorcery", "{0}", null, "Create two 1/1 red Imp creature tokens.", """
            { "spell": { "effects": [{ "tokens": 2, "token": { "name": "Imp", "types": "Creature — Imp", "power": 1, "toughness": 1, "colors": ["R"] } }], "text": "Create two 1/1 red Imp creature tokens." } }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Late Bear"));
        AimAt(duel, model);
        duel.Attacker.Act = Steps(Cast(mirror), Cast(pair), Cast(bear));

        await duel.RunUntilTurn();

        Assert.Equal(2, Mine(duel, Duel.P0, "Proud Giant").Count(c => c.Power == 5));
        Assert.Equal("Late Bear", duel.Card(bear).Name); // used up by the tokens
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreatureReturnsAsAnAuraWithEnchantForest(bool forest)
    {
        var duel = new Duel();
        if (forest) duel.Add(Duel.P0, GenericCards.Forest);
        var troll = duel.Add(Duel.P0, Make("Root Troll", "Creature — Troll", "{3}", "4/4", "When this creature dies, if it was a creature, return it to the battlefield. It's an Aura enchantment with enchant Forest you control and \"Enchanted Forest has '{T}: Add {G}{G}.'\"", """
            { "abilities": [{ "trigger": "dies", "if": { "sourceWas": { "types": ["creature"] } }, "effects": [{ "returnSelfAsAura": { "enchant": { "kind": "land", "controller": "you", "filter": { "subtype": "Forest" }, "text": "Forest you control" },
              "abilities": [{ "static": { "affects": "enchanted", "pump": [0, 0], "grants": [{ "cost": "{T}", "effects": [{ "addMana": "{G}{G}" }], "text": "{T}: Add {G}{G}." }] }, "text": "Enchanted Forest has \"{T}: Add {G}{G}.\"" }] } }],
              "text": "When this creature dies, if it was a creature, return it to the battlefield. It's an Aura enchantment with enchant Forest you control and \"Enchanted Forest has '{T}: Add {G}{G}.'\"" }] }
            """));
        var spark = duel.InHand(Duel.P0, Bolt(4));
        AimAt(duel, troll);
        duel.Attacker.Act = Steps(Cast(spark));

        await duel.RunUntilTurn();

        Assert.Equal(forest ? Zone.Battlefield : Zone.Graveyard, duel.Card(troll).Zone);
        if (!forest) return;
        Assert.Equal((false, true), (duel.Card(troll).IsCreature, duel.Card(troll).HasSubtype("Aura")));
        Assert.NotNull(duel.Card(troll).AttachedTo);
        Assert.True(duel.Card(troll).CopiableDefinition.IsCreature()); // a copy of it is the creature
    }

    [Fact]
    public async Task DamageToYourCreaturesGoesToTheChosenOneUntilYourNextTurn()
    {
        var duel = new Duel();
        var shield = duel.Add(Duel.P0, Bear("Broad Bear", "1/9"));
        var small = duel.Add(Duel.P0, Bear("Small Bear", "1/1"));
        var guard = duel.InHand(Duel.P0, Make("Worthy Oath", "Sorcery", "{0}", null, "Choose a creature you control. Until your next turn, all damage that would be dealt to creatures you control is dealt to that creature instead.", """
            { "spell": { "effects": [{ "choose": { "types": ["creature"], "controller": "you" } }, { "redirectYourCreaturesDamageTo": "chosen" }], "text": "Choose a creature you control. Until your next turn, all damage that would be dealt to creatures you control is dealt to that creature instead." } }
            """));
        var spark = duel.InHand(Duel.P1, Bolt());
        duel.Attacker.Choose = (_, request) => request.Options.Any(o => o.Id == shield) ? new[] { shield } : request.Options.Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(guard));
        duel.Defender.Act = (_, legal) => duel.Game.State.ActivePlayer == Duel.P1 ? Cast(spark)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == small)).ToList();
        int onShield = 0;
        duel.Game.EventRaised += e => { if (e is DamageDealt { TargetCard: { } hit } d && hit == shield) onShield += d.Amount; };

        await duel.RunUntilTurn(3);

        Assert.Equal((3, Zone.Battlefield), (onShield, duel.Card(small).Zone));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task ACardExiledWithACounterIsCastWithSnowManaOfAnyColor(int snow, bool cast)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ice Warden", "Creature — Zombie", "{3}", "4/4", "If a nontoken creature an opponent controls would die, exile that card with an ice counter on it instead.\nYou may cast spells from among cards in exile your opponents own with ice counters on them, and you may spend mana from snow sources as though it were mana of any color to cast those spells.", """
            { "opponentsNontokenCreaturesExiledWithCounter": "ice", "castOpponentsExiledWithCounterSnow": "ice" }
            """));
        for (int i = 0; i < snow; i++) duel.Add(Duel.P0, SnowLand("U"));
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P1, Bear("White Bear", "2/2", "{1}{W}"));
        var spark = duel.InHand(Duel.P0, Bolt());
        AimAt(duel, bear);
        duel.Attacker.Act = Steps(Cast(spark), legal => duel.Card(bear).Zone == Zone.Exile ? Cast(bear)(legal) : null);

        await duel.RunUntilTurn();

        Assert.Equal(cast ? Zone.Battlefield : Zone.Exile, duel.Card(bear).Zone);
        if (cast) Assert.Equal(Duel.P0, duel.Card(bear).Controller);
        else Assert.Equal(1, duel.Card(bear).CounterCount(CounterKind.Ice));
    }

    [Fact]
    public async Task PermanentsThatWouldDieReturnAtTheNextEndStep()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear());
        var plan = duel.InHand(Duel.P0, Make("Kind Fate", "Instant", "{0}", null, "If a permanent you control would be put into a graveyard from the battlefield this turn, exile it instead. Return it to the battlefield under its owner's control at the beginning of the next end step.", """
            { "spell": { "effects": [{ "exileDyingPermanentsAndReturn": true }], "text": "If a permanent you control would be put into a graveyard from the battlefield this turn, exile it instead. Return it to the battlefield under its owner's control at the beginning of the next end step." } }
            """));
        var spark = duel.InHand(Duel.P0, Bolt());
        AimAt(duel, bear);
        duel.Attacker.Act = Steps(Cast(plan), legal => duel.Game.State.Stack.Count == 0 ? Cast(spark)(legal) : null); // once it has resolved
        bool exiled = false;
        duel.Game.EventRaised += e => exiled |= e is CardMoved { To: Zone.Exile } m && m.Card == bear;

        await duel.RunUntilTurn();

        Assert.Equal((true, Zone.Battlefield), (exiled, duel.Card(bear).Zone));
    }

    [Fact]
    public async Task AWatcherCountsWhatYouExileFromYourHandOrTheBattlefield()
    {
        var duel = new Duel();
        var hero = duel.Add(Duel.P0, Make("Star Hero", "Creature — Human", "{2}", "1/1", "Whenever one or more cards are put into exile from your hand or a spell or ability you control exiles one or more permanents from the battlefield, put that many +1/+1 counters on this creature.", """
            { "abilities": [{ "trigger": "youExileFromHandOrBattlefield", "batched": true, "effects": [{ "counters": "batchCount", "what": "self" }], "text": "Whenever one or more cards are put into exile from your hand or a spell or ability you control exiles one or more permanents from the battlefield, put that many +1/+1 counters on this creature." }] }
            """));
        duel.Add(Duel.P1, Bear("First Bear"));
        duel.Add(Duel.P1, Bear("Second Bear"));
        var sweep = duel.InHand(Duel.P0, Make("Clear Sky", "Sorcery", "{0}", null, "Exile all creatures your opponents control.", """
            { "spell": { "effects": [{ "exile": { "each": { "types": ["creature"], "controller": "opponent" } } }], "text": "Exile all creatures your opponents control." } }
            """));
        duel.Attacker.Act = Steps(Cast(sweep));

        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(hero).CounterCount(CounterKind.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFirstOfTwoTargetsNeedsAPartnerOfItsKind(bool partner)
    {
        var duel = new Duel();
        var lone = duel.Add(Duel.P0, Make("Lone Charm", "Enchantment", "{1}", null, "", null));
        var ring = duel.Add(Duel.P0, Make("First Ring", "Artifact", "{1}", null, "", null));
        var other = duel.Add(Duel.P1, partner ? Make("Second Ring", "Artifact", "{1}", null, "", null) : Bear());
        var swap = duel.InHand(Duel.P0, Make("Sly Swap", "Sorcery", "{0}", null, "Exchange control of two target noncreature permanents that share a card type.", """
            { "spell": { "targetRule": "shareCardType", "targets": [{ "kind": "permanent", "filter": { "not": ["creature"] }, "text": "two target noncreature permanents that share a card type" }, { "kind": "permanent", "filter": { "not": ["creature"] }, "text": "two target noncreature permanents that share a card type" }],
              "effects": [{ "exchangeControl": "target", "with": "target2" }], "text": "Exchange control of two target noncreature permanents that share a card type." } }
            """));
        bool loneOffered = false;
        duel.Attacker.Targets = (_, request) =>
        {
            loneOffered |= request.LegalAt(0).Any(t => t.Card == lone);
            var first = request.LegalAt(0).First(t => t.Card == ring);
            return new[] { first, request.LegalAt(1).First(t => request.IsAllowed(1, t, new[] { first })) };
        };
        duel.Attacker.Act = Steps(Cast(swap));

        await duel.RunUntilTurn();

        Assert.False(loneOffered);
        Assert.Equal(partner ? Zone.Graveyard : Zone.Hand, duel.Card(swap).Zone);
        Assert.Equal(partner ? Duel.P0 : Duel.P1, duel.Card(other).Controller);
    }
}
