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
/// Vocabulary for day and night (daybound, nightbound, the turns that change them), training, choices among creatures and graveyard cards, a milled card
/// exiled, a total power returned, a smaller hand size, creatures entering with counters, a color hexproof, a vote, a Curse moved to an opponent, a madness
/// cost with life, exile instead of dying, damage and life rules, quantities of combat keywords and creatures, and damage prevented by a creature.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class MoonsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"moons-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

        /// <summary>Runs until the upkeep of <paramref name="turn"/> begins, so the untap step before it has been carried out.</summary>
        public async Task RunUntilUpkeep(int turn = 2)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Game.EventRaised += e => { if (e is StepBegan s && s.Step == Step.Upkeep && Game.State.TurnNumber == turn) cts.Cancel(); };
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

    /// <summary>Chooses the target for each spec: the given card for that spec, or none when the spec gets null.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Pick(params CardId?[] cards) =>
        (_, request) => cards.Select((card, i) => card is null ? default : request.LegalAt(i).FirstOrDefault(t => t.Card == card)).ToList();

    /// <summary>Chooses the given player as the target of the one spec.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> PlayerTarget(PlayerId player) =>
        (_, request) => new List<Arcanum.Engine.Abilities.Target> { request.LegalAt(0).First(t => t.Player == player) };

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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>A double-faced creature with daybound on the front and nightbound on the back: both faces are creatures, 2/2 and 3/3.</summary>
    private static CardDefinition MakeDaybound(string front, string back)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = front, ["mana_cost"] = "{0}", ["type_line"] = "Creature — Werewolf", ["oracle_text"] = "Daybound", ["power"] = "2", ["toughness"] = "2" },
            new Dictionary<string, object?> { ["name"] = back, ["mana_cost"] = "", ["type_line"] = "Creature — Werewolf", ["oracle_text"] = "Nightbound", ["power"] = "3", ["toughness"] = "3" },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"moons-vocabulary-{_next++}", ["name"] = $"{front} // {back}", ["layout"] = "transform", ["type_line"] = "Creature — Werewolf // Creature — Werewolf",
            ["oracle_text"] = "", ["card_faces"] = faces, ["keywords"] = new[] { "Daybound", "Nightbound" },
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var (definition, support) = CardFactory.Create(record, null);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, null)));
        return definition;
    }

    /// <summary>A double-faced creature with a script for its front and back: both faces are creatures, 2/2 and 3/3.</summary>
    private static CardDefinition MakeDouble(string front, string back, string script)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = front, ["mana_cost"] = "{0}", ["type_line"] = "Creature — Human", ["oracle_text"] = "Front face.", ["power"] = "2", ["toughness"] = "2" },
            new Dictionary<string, object?> { ["name"] = back, ["mana_cost"] = "", ["type_line"] = "Creature — Angel", ["oracle_text"] = "Back face.", ["power"] = "3", ["toughness"] = "3" },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"moons-vocabulary-{_next++}", ["name"] = $"{front} // {back}", ["layout"] = "transform", ["type_line"] = "Creature — Human // Creature — Angel",
            ["oracle_text"] = "", ["card_faces"] = faces,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>"It becomes night.": a sorcery that makes it night.</summary>
    private static CardDefinition NightSorcery() => Make("Night Sorcery", "Sorcery", "{0}", null, "It becomes night.", """
        {"spell": {"effects": [{"itBecomes": "night"}], "text": "It becomes night."}}
        """);

    /// <summary>"It becomes day.": a sorcery that makes it day.</summary>
    private static CardDefinition DaySorcery() => Make("Day Sorcery", "Sorcery", "{0}", null, "It becomes day.", """
        {"spell": {"effects": [{"itBecomes": "day"}], "text": "It becomes day."}}
        """);

    /// <summary>"It becomes the other one.": a sorcery that makes it night if it's neither.</summary>
    private static CardDefinition OtherSorcery() => Make("Other Sorcery", "Sorcery", "{0}", null, "It becomes the other one.", """
        {"spell": {"effects": [{"itBecomes": "other"}], "text": "It becomes the other one."}}
        """);

    /// <summary>"It becomes day.": an instant that makes it day.</summary>
    private static CardDefinition DayFlash() => Make("Day Flash", "Instant", "{0}", null, "It becomes day.", """
        {"spell": {"effects": [{"itBecomes": "day"}], "text": "It becomes day."}}
        """);

    /// <summary>"You gain 1 life.": a sorcery.</summary>
    private static CardDefinition GainSorcery() => Make("Gain Sorcery", "Sorcery", "{0}", null, "You gain 1 life.", """
        {"spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
        """);

    /// <summary>"You gain 1 life.": an instant.</summary>
    private static CardDefinition GainFlash() => Make("Gain Flash", "Instant", "{0}", null, "You gain 1 life.", """
        {"spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
        """);

    /// <summary>"If it's night, you gain 3 life.": a sorcery.</summary>
    private static CardDefinition NightGainSorcery() => Make("Night Gain", "Sorcery", "{0}", null, "If it's night, you gain 3 life.", """
        {"spell": {"effects": [{"if": "itsNight", "then": [{"gainLife": 3}]}], "text": "If it's night, you gain 3 life."}}
        """);

    /// <summary>"If it's day, you gain 3 life.": a sorcery.</summary>
    private static CardDefinition DayGainSorcery() => Make("Day Gain", "Sorcery", "{0}", null, "If it's day, you gain 3 life.", """
        {"spell": {"effects": [{"if": "itsDay", "then": [{"gainLife": 3}]}], "text": "If it's day, you gain 3 life."}}
        """);

    /// <summary>"Deal 3 damage to target creature.": an instant that deals damage to a creature.</summary>
    private static CardDefinition CreatureBolt() => Make("Creature Bolt", "Instant", "{R}", null, "Deal 3 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 3, "to": "target"}]}}
        """);

    /// <summary>"Deal N damage to target player.": an instant that damages a player.</summary>
    private static CardDefinition Jab(int amount) => Make("Searing Jab", "Instant", "{R}", null, $"Deal {amount} damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": AMOUNT, "to": "target"}], "text": "Deal AMOUNT damage to target player."}}
        """.Replace("AMOUNT", amount.ToString()));

    /// <summary>"Discard a card.": a sorcery that makes its caster discard.</summary>
    private static CardDefinition DiscardSorcery() => Make("Discard Sorcery", "Sorcery", "{0}", null, "Discard a card.", """
        {"spell": {"effects": [{"discard": 1, "who": "you"}], "text": "Discard a card."}}
        """);

    // ------------------------------------------------------------------ day and night

    /// <summary>A permanent with daybound: a double-faced creature cast from hand makes it day as it enters.</summary>
    [Fact]
    public async Task ADayboundPermanentEnteringMakesItDay()
    {
        var duel = new Duel();
        var wolf = duel.InHand(Duel.P0, MakeDaybound("Dusk Walker", "Dusk Wolf"));
        duel.Attacker.Act = Steps(Cast(wolf));

        await duel.RunUntilUpkeep();

        Assert.Equal(true, duel.Game.State.IsDay);
    }

    /// <summary>By day, if the previous turn's active player cast no spells in it, it becomes night (only the active player counts, and here none).</summary>
    [Fact]
    public async Task NoSpellsByTheActivePlayerLastTurnMakesItNight()
    {
        var duel = new Duel();
        var flash = duel.InHand(Duel.P1, DayFlash());
        duel.Defender.Act = Steps(Cast(flash));

        await duel.RunUntilUpkeep();

        Assert.Equal(false, duel.Game.State.IsDay);
    }

    /// <summary>By night, if the previous turn's active player cast two or more spells in it, it becomes day.</summary>
    [Fact]
    public async Task TwoSpellsByTheActivePlayerLastTurnMakeItDay()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        var gain = duel.InHand(Duel.P0, GainSorcery());
        duel.Attacker.Act = Steps(Cast(night), Cast(gain));

        await duel.RunUntilUpkeep();

        Assert.Equal(true, duel.Game.State.IsDay);
    }

    /// <summary>By night, one spell by the active player is not enough for day.</summary>
    [Fact]
    public async Task OneSpellByTheActivePlayerLastTurnLeavesItNight()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        duel.Attacker.Act = Steps(Cast(night));

        await duel.RunUntilUpkeep();

        Assert.Equal(false, duel.Game.State.IsDay);
    }

    /// <summary>Spells cast by the other player don't count: player 0 cast one spell, player 1 cast two, and it stays night.</summary>
    [Fact]
    public async Task SpellsByTheOtherPlayerDoNotMakeItDay()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        for (int i = 0; i < 2; i++) duel.InHand(Duel.P1, GainFlash());
        duel.Attacker.Act = Steps(Cast(night));
        int casts = 0;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0 || casts == 2 || legal.OfType<CastSpell>().FirstOrDefault() is not { } cast) return PassPriority.Instance;
            casts++;
            return cast;
        };

        await duel.RunUntilUpkeep();

        Assert.Equal(2, casts);
        Assert.Equal(false, duel.Game.State.IsDay);
    }

    /// <summary>"It becomes night.": the sorcery makes it night and that is announced as a change.</summary>
    [Fact]
    public async Task ItBecomesNightSetsNightAndAnnouncesTheChange()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        duel.Attacker.Act = Steps(Cast(night));
        var changes = new List<bool>();
        duel.Game.EventRaised += e => { if (e is DayNightChanged d) changes.Add(d.Day); };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { false }, changes);
        Assert.Equal(false, duel.Game.State.IsDay);
    }

    /// <summary>"It becomes the other one": with neither day nor night, it becomes night.</summary>
    [Fact]
    public async Task ItBecomesTheOtherOneIsNightWhenNeitherIsSet()
    {
        var duel = new Duel();
        var other = duel.InHand(Duel.P0, OtherSorcery());
        duel.Attacker.Act = Steps(Cast(other));

        await duel.RunUntilTurn();

        Assert.Equal(false, duel.Game.State.IsDay);
    }

    /// <summary>"It becomes day." after night: the second sorcery makes it day.</summary>
    [Fact]
    public async Task ItBecomesDayTurnsNightIntoDay()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        var day = duel.InHand(Duel.P0, DaySorcery());
        duel.Attacker.Act = Steps(Cast(night), Cast(day));

        await duel.RunUntilTurn();

        Assert.Equal(true, duel.Game.State.IsDay);
    }

    /// <summary>A daybound double-faced creature transforms to its nightbound face when it becomes night.</summary>
    [Fact]
    public async Task ADayboundPermanentTransformsToItsNightboundFaceWhenItBecomesNight()
    {
        var duel = new Duel();
        // Put on the battlefield, so that only one spell (the sorcery) is cast in the first turn: two would make it day again at the next untap.
        var wolf = duel.Add(Duel.P0, MakeDaybound("Dusk Walker", "Dusk Wolf"));
        var night = duel.InHand(Duel.P0, NightSorcery());
        duel.Attacker.Act = Steps(Cast(night));

        await duel.RunUntilTurn();

        Assert.True(duel.Card(wolf).Transformed);
    }

    /// <summary>The nightbound face transforms back to the daybound face when it becomes day again.</summary>
    [Fact]
    public async Task ANightboundPermanentTransformsBackWhenItBecomesDay()
    {
        var duel = new Duel();
        var wolf = duel.InHand(Duel.P0, MakeDaybound("Dusk Walker", "Dusk Wolf"));
        var night = duel.InHand(Duel.P0, NightSorcery());
        var day = duel.InHand(Duel.P0, DaySorcery());
        duel.Attacker.Act = Steps(Cast(wolf), Cast(night), Cast(day));

        await duel.RunUntilTurn();

        Assert.False(duel.Card(wolf).Transformed);
    }

    /// <summary>"If it's neither day nor night, it becomes day as this creature enters."</summary>
    [Fact]
    public async Task ACreatureThatBecomesDayAsItEntersMakesItDay()
    {
        var duel = new Duel();
        var bear = duel.InHand(Duel.P0, Make("Dawn Bear", "Creature — Bear", "{0}", "2/2", "If it's neither day nor night, it becomes day as this creature enters.", """
            {"becomesDayAsItEnters": true, "abilities": [{"static": {"affects": "self", "pump": [0, 0]}, "text": "If it's neither day nor night, it becomes day as this creature enters."}]}
            """));
        duel.Attacker.Act = Steps(Cast(bear));

        await duel.RunUntilUpkeep();

        Assert.Equal(true, duel.Game.State.IsDay);
    }

    /// <summary>"Whenever it becomes day or night": the trigger fires when the day changes from one to the other, not when it is first set.</summary>
    [Fact]
    public async Task ACreatureWithADayNightTriggerGainsLifeWhenTheDayChanges()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Dawn Watcher", "Creature — Watcher", "{1}", "1/1", "Whenever it becomes day or night, you gain 1 life.", """
            {"abilities": [{"trigger": "dayNightChanges", "effects": [{"gainLife": 1}], "text": "Whenever it becomes day or night, you gain 1 life."}]}
            """));
        var night = duel.InHand(Duel.P0, NightSorcery());
        var day = duel.InHand(Duel.P0, DaySorcery());
        duel.Attacker.Act = Steps(Cast(night), Cast(day));

        await duel.RunUntilTurn();

        Assert.Equal(21, Life(duel, Duel.P0));
    }

    /// <summary>"If it's night": the condition is true at night.</summary>
    [Fact]
    public async Task AConditionOfItsNightIsTrueAtNight()
    {
        var duel = new Duel();
        var night = duel.InHand(Duel.P0, NightSorcery());
        var gain = duel.InHand(Duel.P0, NightGainSorcery());
        duel.Attacker.Act = Steps(Cast(night), Cast(gain));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    /// <summary>"If it's day": the condition is true by day.</summary>
    [Fact]
    public async Task AConditionOfItsDayIsTrueByDay()
    {
        var duel = new Duel();
        var day = duel.InHand(Duel.P0, DaySorcery());
        var gain = duel.InHand(Duel.P0, DayGainSorcery());
        duel.Attacker.Act = Steps(Cast(day), Cast(gain));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    // ------------------------------------------------------------------ training

    /// <summary>Training: attacking with a creature of greater power puts a counter on it, and its own "trains" trigger follows.</summary>
    [Fact]
    public async Task ATrainingCreatureAttackingWithABiggerCreatureTrains()
    {
        var duel = new Duel();
        var trainee = duel.Add(Duel.P0, Make("Trainee", "Creature — Student", "{0}", "1/1", "Training\nWhenever this creature trains, you gain 1 life.", """
            {"abilities": [{"trigger": "trains", "effects": [{"gainLife": 1}], "text": "Whenever this creature trains, you gain 1 life."}]}
            """, null, "Training"));
        var big = duel.Add(Duel.P0, Bear("Big Bear", "3/3"));
        duel.Attacker.Attack = (_, possible, _) => new[] { trainee, big }.Where(possible.Contains).Select(a => new AttackDeclaration(a, Duel.P1)).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((1, 21), (duel.Card(trainee).CounterCount(CounterKind.PlusOnePlusOne), Life(duel, Duel.P0)));
    }

    /// <summary>Training: no counter when no creature attacking with it has greater power.</summary>
    [Fact]
    public async Task ATrainingCreatureWithoutABiggerAttackerDoesNotTrain()
    {
        var duel = new Duel();
        var trainee = duel.Add(Duel.P0, Make("Trainee", "Creature — Student", "{0}", "1/1", "Training\nWhenever this creature trains, you gain 1 life.", """
            {"abilities": [{"trigger": "trains", "effects": [{"gainLife": 1}], "text": "Whenever this creature trains, you gain 1 life."}]}
            """, null, "Training"));
        var equal = duel.Add(Duel.P0, Bear("Equal Bear", "1/1"));
        duel.Attacker.Attack = (_, possible, _) => new[] { trainee, equal }.Where(possible.Contains).Select(a => new AttackDeclaration(a, Duel.P1)).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((0, 20), (duel.Card(trainee).CounterCount(CounterKind.PlusOnePlusOne), Life(duel, Duel.P0)));
    }

    // ------------------------------------------------------------------ effects

    /// <summary>"Choose any number of creatures with different powers": one at a time, and a power already chosen is not offered again.</summary>
    [Fact]
    public async Task ChooseDifferentPowersOffersOneCreaturePerPower()
    {
        var duel = new Duel();
        var one = duel.Add(Duel.P1, Bear("Small Bear", "1/1"));
        var two = duel.Add(Duel.P1, Bear("Medium Bear", "2/2"));
        duel.Add(Duel.P1, Bear("Other Bear", "2/2"));
        var spell = duel.InHand(Duel.P0, Make("Power Sorcery", "Sorcery", "{0}", null, "Choose any number of creatures with different powers.", """
            {"spell": {"effects": [{"chooseDifferentPowers": {"types": ["creature"], "controller": "any"}}], "text": "Choose any number of creatures with different powers."}}
            """));
        var counts = new List<int>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) =>
        {
            counts.Add(request.Options.Count);
            var want = counts.Count == 1 ? two : one;
            return request.Options.Where(c => c.Id == want).Select(c => c.Id).ToList();
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { 3, 1 }, counts);
    }

    /// <summary>"For each different power among creatures on the battlefield, choose a creature with that power": one is required for each power.</summary>
    [Fact]
    public async Task ChooseDifferentPowersEveryPowerRequiresOneCreature()
    {
        var duel = new Duel();
        var one = duel.Add(Duel.P1, Bear("Small Bear", "1/1"));
        var two = duel.Add(Duel.P1, Bear("Medium Bear", "2/2"));
        duel.Add(Duel.P1, Bear("Other Bear", "2/2"));
        var spell = duel.InHand(Duel.P0, Make("Power Sorcery", "Sorcery", "{0}", null, "For each different power among creatures on the battlefield, choose a creature with that power.", """
            {"spell": {"effects": [{"chooseDifferentPowers": {"types": ["creature"], "controller": "any"}, "every": true}], "text": "For each different power among creatures on the battlefield, choose a creature with that power."}}
            """));
        var asked = new List<(int Options, int Min)>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) =>
        {
            asked.Add((request.Options.Count, request.Min));
            var want = asked.Count == 1 ? two : one;
            return request.Options.Where(c => c.Id == want).Select(c => c.Id).ToList();
        };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { (3, 1), (1, 1) }, asked);
    }

    /// <summary>"For each player, choose a creature card in that player's graveyard": the caster is offered each graveyard in turn.</summary>
    [Fact]
    public async Task ChooseFromGraveyardsOffersEachPlayersGraveyardToTheCaster()
    {
        var duel = new Duel();
        var own = PutInGraveyard(duel, Duel.P0, Bear("Own Bear"));
        var theirs = PutInGraveyard(duel, Duel.P1, Bear("Their Bear"));
        var spell = duel.InHand(Duel.P0, Make("Grave Sorcery", "Sorcery", "{0}", null, "For each player, choose a creature card in that player's graveyard.", """
            {"spell": {"effects": [{"chooseFromGraveyards": {"types": ["creature"]}}], "text": "For each player, choose a creature card in that player's graveyard."}}
            """));
        var offered = new List<CardId[]>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) =>
        {
            offered.Add(request.Options.Select(c => c.Id).ToArray());
            return request.Options.Take(request.Min).Select(c => c.Id).ToList();
        };

        await duel.RunUntilTurn();

        Assert.Equal(2, offered.Count);
        Assert.Equal(new[] { own }, offered[0]);
        Assert.Equal(new[] { theirs }, offered[1]);
    }

    /// <summary>"Mill two cards, then you may exile a creature card from among the cards milled this way."</summary>
    [Fact]
    public async Task ACardMilledThisWayCanBeExiled()
    {
        var duel = new Duel(Enumerable.Range(0, 10).Select(_ => Bear()));
        var spell = duel.InHand(Duel.P0, Make("Mill Sorcery", "Sorcery", "{0}", null, "Mill two cards. You may exile a creature card milled this way.", """
            {"spell": {"effects": [{"mill": 2, "who": "you"}, {"exileFromMilled": {"types": ["creature"]}}], "text": "Mill two cards. You may exile a creature card milled this way."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Single(duel.Game.State.GetPlayer(Duel.P0).Exile);
    }

    /// <summary>"Return any number of creature cards with total power 5 or less from your graveyard to the battlefield": the first two chosen fit, the third does not.</summary>
    [Fact]
    public async Task ReturnWithTotalPowerReturnsOnlyWhatFitsTheTotal()
    {
        var duel = new Duel();
        var first = PutInGraveyard(duel, Duel.P0, Bear("Two Bear", "2/2"));
        var second = PutInGraveyard(duel, Duel.P0, Bear("Three Bear", "3/3"));
        var third = PutInGraveyard(duel, Duel.P0, Bear("Other Two Bear", "2/2"));
        var spell = duel.InHand(Duel.P0, Make("Total Sorcery", "Sorcery", "{0}", null, "Return any number of creature cards with total power 5 or less from your graveyard to the battlefield.", """
            {"spell": {"effects": [{"returnWithTotalPower": {"types": ["creature"]}, "atMost": 5}], "text": "Return any number of creature cards with total power 5 or less from your graveyard to the battlefield."}}
            """));
        var picks = new Queue<CardId>(new[] { first, second });
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) => picks.Count > 0 && request.Options.Any(c => c.Id == picks.Peek())
            ? new List<CardId> { picks.Dequeue() } : new List<CardId>();

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Battlefield, Zone.Graveyard),
            (duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(third).Zone));
    }

    /// <summary>"Your maximum hand size is reduced by 2 for the rest of the game."</summary>
    [Fact]
    public async Task ReduceMaximumHandSizeRecordsTheReduction()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Hand Sorcery", "Sorcery", "{0}", null, "Your maximum hand size is reduced by 2 for the rest of the game.", """
            {"spell": {"effects": [{"reduceMaximumHandSize": 2}], "text": "Your maximum hand size is reduced by 2 for the rest of the game."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var reduction = Assert.Single(duel.Game.State.MaximumHandSizeReductions);
        Assert.Equal((Duel.P0, 2), (reduction.Player, reduction.By));
    }

    /// <summary>"Each creature you control enters with an additional +1/+1 counter on it until your next turn": a creature cast after it gets the counter.</summary>
    [Fact]
    public async Task ACreatureEnteringUntilYourNextTurnGetsACounter()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Growth Sorcery", "Sorcery", "{0}", null, "Until your next turn, each creature you control enters with an additional +1/+1 counter on it.", """
            {"spell": {"effects": [{"creaturesUntilNextTurn": 1}], "text": "Until your next turn, each creature you control enters with an additional +1/+1 counter on it."}}
            """));
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear", "2/2", "{0}"));
        duel.Attacker.Act = Steps(Cast(spell), Cast(bear));

        await duel.RunUntilTurn();

        Assert.Equal(1, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"Choose a color. [Target creature] gains hexproof from that color until end of turn": the color chosen is the one it gains.</summary>
    [Fact]
    public async Task HexproofFromTheChosenColorIsGivenToTheTarget()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Plain Bear", "2/2", "{0}"));
        var spell = duel.InHand(Duel.P0, Make("Ward Sorcery", "Sorcery", "{0}", null, "Choose a color. Target creature gains hexproof from that color until end of turn.", """
            {"spell": {"targets": ["creature"], "effects": [{"chooseColor": true}, {"hexproofFromChosenColor": "target"}], "text": "Choose a color. Target creature gains hexproof from that color until end of turn."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Option = (_, _) => 1;

        await duel.RunUntilTurn();

        var shield = duel.Card(bear).HexproofFromColorsThisTurn;
        Assert.Equal(1, shield.Turn);
        Assert.Equal("U", Assert.Single(shield.Colors));
    }

    /// <summary>"Each player votes for a creature card in your graveyard. Return each card with the most votes to your hand": one card comes back.</summary>
    [Fact]
    public async Task AVoteReturnsTheWinningCardToHand()
    {
        var duel = new Duel();
        var first = PutInGraveyard(duel, Duel.P0, Bear("Vote Bear"));
        var second = PutInGraveyard(duel, Duel.P0, Bear("Other Vote Bear"));
        var spell = duel.InHand(Duel.P0, Make("Vote Sorcery", "Sorcery", "{0}", null, "Each player votes for a creature card in your graveyard. Return each card with the most votes to your hand.", """
            {"spell": {"effects": [{"voteToReturnFromGraveyard": {"types": ["creature"]}}], "text": "Each player votes for a creature card in your graveyard. Return each card with the most votes to your hand."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Single(new[] { first, second }.Where(id => duel.Card(id).Zone == Zone.Hand));
    }

    /// <summary>"You may attach a Curse attached to you to one of your opponents. If you do, you gain 1 life."</summary>
    [Fact]
    public async Task AttachingYourCurseToAnOpponentMovesItAndRunsWhatFollows()
    {
        var duel = new Duel();
        var curse = duel.Add(Duel.P0, Make("Sour Curse", "Enchantment — Aura Curse", "{0}", null, "Enchant player", """{"aura": "player"}"""));
        duel.Card(curse).AttachedPlayer = Duel.P0;
        var spell = duel.InHand(Duel.P0, Make("Move Sorcery", "Sorcery", "{0}", null, "You may attach a Curse attached to you to one of your opponents. If you do, you gain 1 life.", """
            {"spell": {"effects": [{"moveCurseToOpponent": [{"gainLife": 1}]}], "text": "You may attach a Curse attached to you to one of your opponents. If you do, you gain 1 life."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((Duel.P1, 21), (duel.Card(curse).AttachedPlayer, Life(duel, Duel.P0)));
    }

    // ------------------------------------------------------------------ roots

    /// <summary>"Madness {0}" with a madness extra cost of 3 life: cast for madness, the life is paid too, and the spell gains 1 life.</summary>
    [Fact]
    public async Task MadnessExtraLifeIsPaidWhenTheCardIsCastForMadness()
    {
        var duel = new Duel();
        var madness = duel.InHand(Duel.P0, Make("Mad Gain", "Sorcery", "{0}", null, "Madness {0}\nYou gain 1 life.", """
            {"madness": "{0}", "madnessExtra": {"life": 3}, "spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
            """, null, "Madness"));
        var discard = duel.InHand(Duel.P0, DiscardSorcery());
        duel.Attacker.Act = Steps(Cast(discard), Cast(madness));

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P0));
    }

    /// <summary>"Spells that would deal damage to you are prevented": a creature of yours with that rule prevents the damage a spell deals to you.</summary>
    [Fact]
    public async Task ASpellsDamageToYouIsPreventedByYourCreature()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Warding Bear", "Creature — Bear", "{0}", "2/2", "If a spell would deal damage to you or another permanent you control, prevent that damage.", """{"preventsSpellDamageToYouAndOtherPermanents": true}"""));
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(3));
        duel.Defender.Act = Steps(Cast(jab));
        duel.Defender.Targets = PlayerTarget(Duel.P0);

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P0));
    }

    /// <summary>"If a spell would deal damage to an opponent, it deals that much damage plus 1 instead": the extra point is dealt.</summary>
    [Fact]
    public async Task ASpellDamageToAnOpponentIsIncreasedByYourCreature()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Spite Bear", "Creature — Bear", "{0}", "2/2", "If a spell would deal damage to an opponent, it deals that much damage plus 1 instead.", """{"spellDamageToOpponentsPlus": 1}"""));
        duel.Lands(Duel.P0, 1);
        var jab = duel.InHand(Duel.P0, Jab(3));
        duel.Attacker.Act = Steps(Cast(jab));
        duel.Attacker.Targets = PlayerTarget(Duel.P1);

        await duel.RunUntilTurn();

        Assert.Equal(16, Life(duel, Duel.P1));
    }

    /// <summary>"If a creature an opponent controls would die, exile it instead."</summary>
    [Fact]
    public async Task ACreatureOfAnOpponentThatDiesIsExiledInstead()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Exile Bear", "Creature — Bear", "{0}", "2/2", "If a creature an opponent controls would die, exile it instead.", """{"exilesOpponentsDying": true}"""));
        var victim = duel.Add(Duel.P1, Bear("Victim Bear", "2/2", "{0}"));
        duel.Lands(Duel.P0, 1);
        var bolt = duel.InHand(Duel.P0, CreatureBolt());
        duel.Attacker.Act = Steps(Cast(bolt));
        duel.Attacker.Targets = Pick(victim);

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(victim).Zone);
    }

    /// <summary>"If your life total would be reduced to 0 or less, instead transform this and your life total becomes 5."</summary>
    [Fact]
    public async Task ZeroLifeTransformsTheCreatureAndSetsLifeToFive()
    {
        var duel = new Duel();
        var angel = duel.Add(Duel.P0, MakeDouble("Angel Front", "Angel Back", """
            {"zeroLifeTransformsInto": 5, "abilities": [{"static": {"affects": "self", "pump": [0, 0]}, "text": "Front face."}], "back": {"abilities": [{"static": {"affects": "self", "pump": [1, 1]}, "text": "Back face."}]}}
            """));
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(20));
        duel.Defender.Act = Steps(Cast(jab));
        duel.Defender.Targets = PlayerTarget(Duel.P0);

        await duel.RunUntilTurn();

        Assert.Equal((5, true), (Life(duel, Duel.P0), duel.Card(angel).Transformed));
    }

    /// <summary>"Creatures enchanted player controls enter tapped": a creature that player casts enters tapped.</summary>
    [Fact]
    public async Task CreaturesOfTheEnchantedPlayerEnterTapped()
    {
        var duel = new Duel();
        var frost = duel.Add(Duel.P0, Make("Frost Aura", "Enchantment — Aura", "{0}", null, "Enchant player\nCreatures enchanted player controls enter tapped.", """
            {"aura": "player", "enchantedPlayersCreaturesEnterTapped": true}
            """));
        duel.Card(frost).AttachedPlayer = Duel.P1;
        var bear = duel.InHand(Duel.P1, Bear("Plain Bear", "2/2", "{0}"));
        duel.Defender.Act = Steps(Cast(bear));

        await duel.RunUntilTurn(3);

        Assert.True(duel.Card(bear).Tapped);
    }

    /// <summary>"As an additional cost, you may exile any number of creature cards from your graveyard. This spell costs {1} less for each." (cost {2}, two exiled)</summary>
    [Fact]
    public async Task ExilingCreaturesFromYourGraveyardReducesTheSpellCost()
    {
        var duel = new Duel();
        var first = PutInGraveyard(duel, Duel.P0, Bear("Grave Bear"));
        var second = PutInGraveyard(duel, Duel.P0, Bear("Other Grave Bear"));
        var spell = duel.InHand(Duel.P0, Make("Buried Gain", "Sorcery", "{2}", null, "As an additional cost to cast this spell, you may exile any number of creature cards from your graveyard. This spell costs {1} less for each.\nYou gain 1 life.", """
            {"additionalExileAnyFromGraveyard": {"filter": {"types": ["creature"]}, "reducesEach": 1}, "spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((21, Zone.Exile, Zone.Exile), (Life(duel, Duel.P0), duel.Card(first).Zone, duel.Card(second).Zone));
    }

    // ------------------------------------------------------------------ quantities

    /// <summary>"You gain life equal to the number of combat keywords among creatures you control": flying and lifelink, not the other player's trample.</summary>
    [Fact]
    public async Task LifeEqualToCombatKeywordsAmongYourCreatures()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Winged Bear", "Creature — Bird", "{1}", "2/2", "Flying", null, null, "Flying"));
        duel.Add(Duel.P0, Make("Drinker Bear", "Creature — Bear", "{1}", "2/2", "Lifelink", null, null, "Lifelink"));
        duel.Add(Duel.P1, Make("Charging Bear", "Creature — Bear", "{1}", "2/2", "Trample", null, null, "Trample"));
        var spell = duel.InHand(Duel.P0, Make("Count Sorcery", "Sorcery", "{0}", null, "You gain life equal to the number of combat keywords among creatures you control.", """
            {"spell": {"effects": [{"gainLife": {"combatKeywordsAmong": {"types": ["creature"], "controller": "you"}}}], "text": "You gain life equal to the number of combat keywords among creatures you control."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(22, Life(duel, Duel.P0));
    }

    /// <summary>"You gain life equal to the greatest number of creatures one player controls": the other player has three.</summary>
    [Fact]
    public async Task LifeEqualToTheGreatestCountOfAPlayer()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Own One"));
        duel.Add(Duel.P0, Bear("Own Two"));
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, Bear($"Their {i}"));
        var spell = duel.InHand(Duel.P0, Make("Greatest Sorcery", "Sorcery", "{0}", null, "You gain life equal to the greatest number of creatures one player controls.", """
            {"spell": {"effects": [{"gainLife": {"greatestCountOfAPlayer": {"types": ["creature"], "controller": "any"}}}], "text": "You gain life equal to the greatest number of creatures one player controls."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    /// <summary>"Sacrifice a creature. You gain life equal to its power": the power of the creature sacrificed.</summary>
    [Fact]
    public async Task LifeEqualToTheGreatestSacrificedPower()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Big Bear", "3/3", "{0}"));
        var spell = duel.InHand(Duel.P0, Make("Offer Sorcery", "Sorcery", "{0}", null, "Sacrifice a creature. You gain life equal to its power.", """
            {"spell": {"effects": [{"sacrifice": 1, "filter": {"types": ["creature"]}, "who": "you"}, {"gainLife": "greatestSacrificedPower"}], "text": "Sacrifice a creature. You gain life equal to its power."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(23, Life(duel, Duel.P0));
    }

    // ------------------------------------------------------------------ static damage prevention

    /// <summary>"Prevent all combat damage that would be dealt by this creature": its unblocked combat damage to the opponent is prevented.</summary>
    [Fact]
    public async Task CombatDamageDealtByTheCreatureIsPrevented()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Quiet Bear", "Creature — Bear", "{0}", "2/2", "Prevent all combat damage that would be dealt by this creature.", """
            {"abilities": [{"static": {"affects": "self", "preventDamage": "CombatDealtBy"}, "text": "Prevent all combat damage that would be dealt by this creature."}]}
            """));
        duel.Attacker.Attack = (_, possible, _) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, Duel.P1) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P1));
    }

    // ------------------------------------------------------------------ returned, blinked and mentioned

    /// <summary>"Return target creature card from your graveyard to the battlefield. It gains 'If this creature would die, exile it instead.'": dealt lethal damage, it's exiled.</summary>
    [Fact]
    public async Task AReturnedCreatureIsExiledInsteadOfDying()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bear = PutInGraveyard(duel, Duel.P0, Bear("Back Bear", "2/2"));
        var spell = duel.InHand(Duel.P0, Make("Back Sorcery", "Sorcery", "{0}", null, "Return target creature card from your graveyard to the battlefield.", """
            {"spell": {"targets": [{"kind": "graveyardCard", "controller": "you", "filter": {"types": ["creature"]}, "text": "target creature card from your graveyard"}],
             "effects": [{"reanimate": "target", "keywords": ["Exiled instead of dying"]}], "text": "Return target creature card from your graveyard to the battlefield."}}
            """));
        var bolt = duel.InHand(Duel.P0, CreatureBolt());
        duel.Attacker.Act = Steps(Cast(spell), Cast(bolt));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Exile, duel.Card(bear).Zone);
    }

    /// <summary>"Exile target creature, then return it under its owner's control. If it entered under your control, put a +1/+1 counter on it.": only for your own creature.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ACreatureThatEnteredThisWayCountsForItsController(bool mine, int counters)
    {
        var duel = new Duel();
        var bear = duel.Add(mine ? Duel.P0 : Duel.P1, Bear("Blink Bear", "2/2"));
        var spell = duel.InHand(Duel.P0, Make("Blink Sorcery", "Sorcery", "{0}", null, "Exile target creature, then return it.", """
            {"spell": {"targets": ["creature"], "effects": [{"blink": "target"},
             {"if": {"enteredThisWay": {"controller": "you"}}, "then": [{"counters": 1, "what": "enteredThisWay"}]}], "text": "Exile target creature, then return it."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(bear).Zone);
        Assert.Equal(counters, duel.Card(bear).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne));
    }

    /// <summary>A keyword its text only gives to other creatures isn't the creature's own; one on a keyword line is.</summary>
    [Fact]
    public void AKeywordOnlyMentionedInAnAbilityIsNotTheCreaturesOwn()
    {
        var card = Make("Mentor Bear", "Creature — Bear", "{0}", "2/2", "Vigilance\nWhenever this creature attacks, another target creature gains flying until end of turn.", """
            {"abilities": [{"trigger": "attacks", "targets": ["creature"], "effects": [{"pump": [0, 0], "what": "target", "keywords": ["Flying"]}], "text": "Whenever this creature attacks, another target creature gains flying until end of turn."}]}
            """, null, "Vigilance", "Flying");

        Assert.Equal((true, false), (card.Keywords.Contains("Vigilance"), card.Keywords.Contains("Flying")));
    }
}
