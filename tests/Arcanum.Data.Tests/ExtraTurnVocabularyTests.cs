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
/// Vocabulary for a creature that can't attack during extra turns, a spell whose target and sacrificed creature return at the next upkeep of its controller,
/// a delayed end-of-combat tap and untap skip for the attackers a targeted creature blocked this turn, a required choice of a creature with mana value X exiled
/// by an ability that gives it an added subtype, any number of creature and land cards exiled and put onto the battlefield, and creature cards returned from
/// every graveyard to their owners' hands. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class ExtraTurnVocabularyTests
{
    private static int _next;

    private const string HoldFastScript = """
        { "spell": { "targets": [{ "kind": "creature", "text": "target creature" }], "effects": [{ "atEndOfCombat": true, "thisTurn": true, "aboutAll": "eachTarget", "effects": [{ "tap": "blockedByBatchThisTurn" }, { "skipNextUntap": "blockedByBatchThisTurn" }], "text": "At the end of this turn's combat, tap each creature blocked by that creature this turn. Those creatures don't untap during their controller's next untap step." }], "text": "Target creature. At the end of this turn's combat, tap each creature blocked by that creature this turn. Those creatures don't untap during their controller's next untap step." } }
        """;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"extra-turn-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"This creature can't attack during extra turns.": offered to attack in the normal turns 1 and 4, not in the extra turn 2 that a spell gave its
    /// controller, so the opponent takes damage in two turns and not three.</summary>
    [Fact]
    public async Task ACreatureThatCantAttackDuringExtraTurnsAttacksAgainInANormalTurn()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Make("Torpor Bear", "Creature — Bear", "{1}", "2/2", "This creature can't attack during extra turns.", """
            { "abilities": [{ "static": { "affects": "self", "pump": [0, 0], "keywords": ["Can't attack"], "while": "extraTurn" }, "text": "This creature can't attack during extra turns." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Borrowed Hour", "Sorcery", "{0}", null, "Take an extra turn after this one.", """
            { "spell": { "effects": [{ "extraTurn": true }], "text": "Take an extra turn after this one." } }
            """));
        var offered = new List<int>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) =>
        {
            if (!possible.Contains(bear)) return Array.Empty<AttackDeclaration>();
            offered.Add(duel.Game.State.TurnNumber);
            return new[] { new AttackDeclaration(bear, defenders[0]) };
        };

        await duel.RunUntilTurn(5);

        Assert.Equal(new[] { 1, 4 }, offered);
        Assert.Equal(16, Life(duel, Duel.P1));
    }

    /// <summary>"As an additional cost to cast this spell, sacrifice a creature. Return target creature card from your graveyard to the battlefield. At the
    /// beginning of your next upkeep, return that card and the sacrificed creature to the battlefield.": both are back at the upkeep of the spell's controller,
    /// and not at the opponent's upkeep before it.</summary>
    [Fact]
    public async Task TheTargetAndTheSacrificedCreatureReturnAtYourNextUpkeep()
    {
        var duel = new Duel();
        var fodder = duel.Add(Duel.P0, Bear("Fodder Bear"));
        var fallen = PutInGraveyard(duel, Duel.P0, Bear("Fallen Bear"));
        var spell = duel.InHand(Duel.P0, Make("Rising Rite", "Sorcery", "{0}", null, "As an additional cost to cast this spell, sacrifice a creature. Return target creature card from your graveyard to the battlefield. At the beginning of your next upkeep, return that card and the sacrificed creature to the battlefield.", """
            { "additionalCost": { "sacrifice": { "types": ["creature"] } }, "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] }, "text": "target creature card in your graveyard" }], "effects": [{ "atNextUpkeep": { "effects": [{ "reanimate": "batch" }], "text": "At the beginning of your next upkeep, return that card and the sacrificed creature to the battlefield." }, "yours": true, "aboutAll": { "anyOf": ["target", "sacrificed"] } }], "text": "Return target creature card from your graveyard to the battlefield." } }
            """));
        Zone[]? beforeYourUpkeep = null, afterYourUpkeep = null;
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan { TurnNumber: 3 }) beforeYourUpkeep = new[] { duel.Card(fallen).Zone, duel.Card(fodder).Zone };
            if (e is TurnBegan { TurnNumber: 4 }) afterYourUpkeep = new[] { duel.Card(fallen).Zone, duel.Card(fodder).Zone };
        };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn(4);

        Assert.Equal(new[] { Zone.Graveyard, Zone.Graveyard }, beforeYourUpkeep); // turn 2 is the opponent's upkeep: nothing yet
        Assert.Equal(new[] { Zone.Battlefield, Zone.Battlefield }, afterYourUpkeep);
        Assert.Equal((Duel.P0, Duel.P0), (duel.Card(fallen).Controller, duel.Card(fodder).Controller));
    }

    /// <summary>"Target creature. At the end of this turn's combat, tap each creature blocked by that creature this turn. Those creatures don't untap during
    /// their controller's next untap step.": the attacker the target blocked is tapped at end of combat (it has vigilance, so the tap is the effect's) and stays
    /// tapped through its controller's next untap step, while the unblocked attacker untaps as usual.</summary>
    [Fact]
    public async Task AnAttackerBlockedByTheTargetIsTappedAtEndOfCombatAndSkipsItsNextUntap()
    {
        var duel = new Duel();
        var wall = duel.Add(Duel.P1, Bear("Stone Guard", "0/4"));
        var vigilant = duel.Add(Duel.P0, Make("Vigilant Bear", "Creature — Bear", "{1}", "2/2", "Vigilance", null, null, "Vigilance"));
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        var spell = duel.InHand(Duel.P0, Make("Hold Fast", "Sorcery", "{0}", null, "Target creature. At the end of this turn's combat, tap each creature blocked by that creature this turn. Those creatures don't untap during their controller's next untap step.", HoldFastScript));
        var tapped = new Dictionary<int, (bool Vigilant, bool Plain)>();
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan { TurnNumber: 2 or 4 } t) tapped[t.TurnNumber] = (duel.Card(vigilant).Tapped, duel.Card(bear).Tapped);
        };
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == wall)).ToList();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, _, defenders) => duel.Game.State.TurnNumber == 1
            ? new[] { new AttackDeclaration(vigilant, defenders[0]), new AttackDeclaration(bear, defenders[0]) }
            : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, request) => request.Attackers.Contains(vigilant) ? new[] { new BlockDeclaration(wall, vigilant) } : Array.Empty<BlockDeclaration>();

        await duel.RunUntilTurn(5);

        Assert.Equal((true, true), tapped[2]); // the blocked attacker is tapped at end of combat; the other one is still tapped from attacking
        Assert.Equal((true, false), tapped[4]); // the blocked attacker skipped its untap step of turn 3; the unblocked one untapped in it
    }

    /// <summary>The same spell cast after combat: its delayed ability is for the end of that turn's combat only, so the creature the target blocks in a later
    /// combat is not tapped at its end.</summary>
    [Fact]
    public async Task ACastAfterCombatDoesNothingInALaterCombat()
    {
        var duel = new Duel();
        var wall = duel.Add(Duel.P1, Bear("Stone Guard", "0/4"));
        var vigilant = duel.Add(Duel.P0, Make("Vigilant Bear", "Creature — Bear", "{1}", "2/2", "Vigilance", null, null, "Vigilance"));
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        var spell = duel.InHand(Duel.P0, Make("Hold Fast", "Sorcery", "{0}", null, "Target creature. At the end of this turn's combat, tap each creature blocked by that creature this turn. Those creatures don't untap during their controller's next untap step.", HoldFastScript));
        bool? tappedInLaterCombat = null;
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan { TurnNumber: 4 }) tappedInLaterCombat = duel.Card(vigilant).Tapped;
        };
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Card == wall)).ToList();
        duel.Attacker.Act = (view, legal) => view.Step == Step.PostcombatMain && Cast(spell)(legal) is { } cast ? cast : PassPriority.Instance;
        duel.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(vigilant, defenders[0]), new AttackDeclaration(bear, defenders[0]) };
        duel.Defender.Block = (_, request) => request.Attackers.Contains(vigilant) ? new[] { new BlockDeclaration(wall, vigilant) } : Array.Empty<BlockDeclaration>();

        await duel.RunUntilTurn(5);

        Assert.Equal(Zone.Graveyard, duel.Card(spell).Zone); // cast and resolved in turn 1
        Assert.Equal(false, tappedInLaterCombat); // turn 3's combat: the blocked attacker is not tapped
    }

    /// <summary>"Exile the top three cards of target player's library. Those cards are linked to this artifact.", and "Put a creature card with mana value X
    /// exiled with this artifact onto the battlefield under your control. It's a Nightmare in addition to its other types.": only the creature with mana value
    /// X is offered, one must be chosen, and it enters under your control with the subtype added to its own.</summary>
    [Fact]
    public async Task ACreatureWithManaValueXExiledWithTheArtifactEntersWithTheAddedSubtype()
    {
        var duneDef = Make("Dune Bear", "Creature — Bear", "{2}{G}", "2/2", "", null);
        var mireDef = Make("Mire Bear", "Creature — Bear", "{1}{G}", "2/2", "", null);
        var duel = new Duel(new[] { duneDef, mireDef, GenericCards.Forest });
        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        var dune = library.Single(id => duel.Card(id).Name == "Dune Bear");
        var mire = library.Single(id => duel.Card(id).Name == "Mire Bear");
        var forest = library.Single(id => duel.Card(id).Name == "Forest");
        var vault = duel.Add(Duel.P0, Make("Hollow Reliquary", "Artifact", "{0}", null, "{0}: Exile the top three cards of target player's library. Those cards are linked to this artifact.\n{X}: Put a creature card with mana value X exiled with this artifact onto the battlefield under your control. It's a Nightmare in addition to its other types.", """
            { "abilities": [
                { "cost": "{0}", "targets": ["player"], "effects": [{ "exileTop": 3, "who": "target", "linked": true }], "text": "{0}: Exile the top three cards of target player's library. Those cards are linked to this artifact." },
                { "cost": "{X}", "effects": [{ "putExiledWithThis": { "types": ["creature"], "manaValueIsX": true }, "required": true, "addSubtypes": ["Nightmare"] }], "text": "{X}: Put a creature card with mana value X exiled with this artifact onto the battlefield under your control. It's a Nightmare in addition to its other types." }
            ] }
            """));
        duel.Lands(Duel.P0, 3);
        var offered = new List<string>();
        var minimum = -1;
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P0)).ToList();
        duel.Attacker.Number = (_, _) => 3;
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Name ?? ""));
            minimum = request.Min;
            return request.Options.Take(request.Min).Select(o => o.Id).ToList();
        };
        duel.Attacker.Act = Steps(Ability(vault, 0), legal => duel.Game.State.Stack.Count == 0 ? Ability(vault, 1)(legal) : null); // the X ability waits for the exile

        await duel.RunUntilTurn();

        Assert.Equal(new[] { "Dune Bear" }, offered);
        Assert.Equal(1, minimum); // choosing none isn't allowed
        Assert.Equal((Zone.Battlefield, Duel.P0), (duel.Card(dune).Zone, duel.Card(dune).Controller));
        Assert.True(duel.Card(dune).HasSubtype("Nightmare") && duel.Card(dune).HasSubtype("Bear"));
        Assert.Equal((Zone.Exile, Zone.Exile), (duel.Card(mire).Zone, duel.Card(forest).Zone));
    }

    /// <summary>"It's a Nightmare in addition to its other types.": the subtype is not limited to the turn it was added in, so the creature still has it in the
    /// opponent's next turn.</summary>
    [Fact]
    public async Task TheAddedSubtypeStaysOnTheCreatureInLaterTurns()
    {
        var duneDef = Make("Dune Bear", "Creature — Bear", "{2}{G}", "2/2", "", null);
        var duel = new Duel(new[] { duneDef, GenericCards.Forest, GenericCards.Forest });
        var library = duel.Game.State.GetPlayer(Duel.P0).Library;
        var dune = library.Single(id => duel.Card(id).Name == "Dune Bear");
        var vault = duel.Add(Duel.P0, Make("Hollow Reliquary", "Artifact", "{0}", null, "{0}: Exile the top three cards of target player's library. Those cards are linked to this artifact.\n{X}: Put a creature card with mana value X exiled with this artifact onto the battlefield under your control. It's a Nightmare in addition to its other types.", """
            { "abilities": [
                { "cost": "{0}", "targets": ["player"], "effects": [{ "exileTop": 3, "who": "target", "linked": true }], "text": "{0}: Exile the top three cards of target player's library. Those cards are linked to this artifact." },
                { "cost": "{X}", "effects": [{ "putExiledWithThis": { "types": ["creature"], "manaValueIsX": true }, "required": true, "addSubtypes": ["Nightmare"] }], "text": "{X}: Put a creature card with mana value X exiled with this artifact onto the battlefield under your control. It's a Nightmare in addition to its other types." }
            ] }
            """));
        duel.Lands(Duel.P0, 3);
        bool? nightmareOnTurnTwo = null;
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan { TurnNumber: 2 }) nightmareOnTurnTwo = duel.Card(dune).HasSubtype("Nightmare");
        };
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P0)).ToList();
        duel.Attacker.Number = (_, _) => 3;
        duel.Attacker.Act = Steps(Ability(vault, 0), legal => duel.Game.State.Stack.Count == 0 ? Ability(vault, 1)(legal) : null); // the X ability waits for the exile

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(dune).Zone);
        Assert.True(nightmareOnTurnTwo);
    }

    /// <summary>"Exile the top seven cards of your library. You may put any number of creature and land cards exiled this way onto the battlefield.": the
    /// creature and land cards are offered and the artifacts are not; put them all, or none, and the others stay exiled either way.</summary>
    [Theory]
    [InlineData(true)] // every offered card goes onto the battlefield
    [InlineData(false)] // none does: all seven stay in exile
    public async Task AnyNumberOfTheCreatureAndLandCardsExiledThisWayGoOntoTheBattlefield(bool putThem)
    {
        var bear = Bear("Plain Bear");
        var relic = Make("Glint Relic", "Artifact", "{0}", null, "", null);
        var duel = new Duel(new[] { bear, GenericCards.Forest, relic, bear, GenericCards.Forest, relic, bear });
        var all = duel.Game.State.GetPlayer(Duel.P0).Library.ToList();
        var spell = duel.InHand(Duel.P0, Make("Deep Sweep", "Sorcery", "{0}", null, "Exile the top seven cards of your library. You may put any number of creature and land cards exiled this way onto the battlefield.", """
            { "spell": { "effects": [{ "exileTop": 7 }, { "putExiledThisWay": { "types": ["creature", "land"] } }], "text": "Exile the top seven cards of your library. You may put any number of creature and land cards exiled this way onto the battlefield." } }
            """));
        var offered = new List<string>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(o => o.Name ?? ""));
            return putThem ? request.Options.Select(o => o.Id).ToList() : new List<CardId>();
        };

        await duel.RunUntilTurn();

        var expected = all.Select(id => putThem && duel.Card(id).Name != "Glint Relic" ? Zone.Battlefield : Zone.Exile).ToList();
        Assert.Equal(new[] { "Forest", "Forest", "Plain Bear", "Plain Bear", "Plain Bear" }, offered.Order());
        Assert.Equal(expected, all.Select(id => duel.Card(id).Zone).ToList());
    }

    /// <summary>"Each player returns all creature cards from their graveyard to their owner's hand." with "who": "everyone": every player's creature cards go
    /// back, and the other cards stay. Without "who" only your own creature cards go back.</summary>
    [Theory]
    [InlineData(true, Zone.Hand)] // "who": "everyone": the opponent's creature card goes to the opponent's hand
    [InlineData(false, Zone.Graveyard)] // no "who": only your own creature card goes back
    public async Task CreatureCardsFromEveryGraveyardReturnToTheirOwnersHands(bool everyone, Zone opponentsZone)
    {
        var duel = new Duel();
        var own = PutInGraveyard(duel, Duel.P0, Bear("Grave Bear"));
        var ownRelic = PutInGraveyard(duel, Duel.P0, Make("Grave Relic", "Artifact", "{0}", null, "", null));
        var rival = PutInGraveyard(duel, Duel.P1, Bear("Rival Bear"));
        var rivalRelic = PutInGraveyard(duel, Duel.P1, Make("Rival Relic", "Artifact", "{0}", null, "", null));
        var spell = duel.InHand(Duel.P0, Make("Mass Recall", "Sorcery", "{0}", null, "Return all creature cards from each graveyard to their owners' hands.", everyone
            ? """{ "spell": { "effects": [{ "returnFromGraveyardAll": { "types": ["creature"] }, "who": "everyone" }], "text": "Return all creature cards from each graveyard to their owners' hands." } }"""
            : """{ "spell": { "effects": [{ "returnFromGraveyardAll": { "types": ["creature"] } }], "text": "Return all creature cards from your graveyard to your hand." } }"""));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Hand, opponentsZone, Zone.Graveyard, Zone.Graveyard), (duel.Card(own).Zone, duel.Card(rival).Zone, duel.Card(ownRelic).Zone, duel.Card(rivalRelic).Zone));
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
