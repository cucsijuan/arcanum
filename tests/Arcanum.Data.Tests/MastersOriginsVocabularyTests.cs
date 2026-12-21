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
/// Vocabulary for an artifact that gains control of a creature for as long as it stays tapped, a spell that prevents damage to a
/// creature and puts counters on it for each point prevented, a creature that enters with a counter for each color of mana spent
/// to cast it, a look at the top cards that may be put on the bottom of the library, a trigger that reveals cards from the top until
/// a nonland card, an effect that skips a player's next untap step, a rule that allows one nonartifact spell each turn, and a kicked
/// instant that has split second while kicked. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class MastersOriginsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"masters-origins-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ an artifact that steals a creature while it stays tapped

    [Fact]
    public async Task AnArtifactThatTapsToGainControlOfACreatureKeepsItOnlyWhileTheArtifactStaysTapped()
    {
        async Task<(PlayerId? During, PlayerId After, bool EngineTapped)> Play(bool untap)
        {
            var duel = new Duel();
            var engine = duel.Add(Duel.P0, Make("Tether Engine", "Artifact", "{3}", null,
                "You may choose not to untap this artifact during your untap step.\n{2}, {T}: Gain control of target creature for as long as this artifact remains tapped.",
                """{ "mayNotUntap": true, "abilities": [{ "cost": "{2}, {T}", "targets": ["creature"], "effects": [{ "gainControl": "target", "whileSourceTapped": true }], "text": "{2}, {T}: Gain control of target creature for as long as this artifact remains tapped." }] }"""));
            var bear = duel.Add(Duel.P1, Make("Stray Bear", "Creature — Bear", "{1}{G}", "2/2", "", null));
            duel.Lands(Duel.P0, 2); // {2} of the cost
            PlayerId? during = null;
            duel.Game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) during = duel.Card(bear).Controller; };
            bool activated = false;
            duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bear) };
            duel.Attacker.Act = (_, legal) =>
            {
                if (!activated && Activate(engine)(legal) is { } ability)
                {
                    activated = true;
                    return ability;
                }
                return PassPriority.Instance;
            };
            duel.Attacker.YesNo = (_, _) => untap; // the question in player 0's untap step about the artifact
            await duel.RunUntilTurn(4); // turn 3, player 0's untap step, has passed
            return (during, duel.Card(bear).Controller, duel.Card(engine).Tapped);
        }

        var untapped = await Play(untap: true);
        Assert.Equal(Duel.P0, untapped.During); // control was gained in turn 1
        Assert.False(untapped.EngineTapped); // untapped in the untap step...
        Assert.Equal(Duel.P1, untapped.After); // ...so control returns to the owner

        var kept = await Play(untap: false);
        Assert.Equal(Duel.P0, kept.During);
        Assert.True(kept.EngineTapped); // not untapped: the artifact stays tapped
        Assert.Equal(Duel.P0, kept.After); // so control is kept
    }

    // ------------------------------------------------------------------ prevented damage becomes counters

    [Fact]
    public async Task DamagePreventedFromACreatureAddsOnePlusOneCounterForEachPointPrevented()
    {
        var duel = new Duel();
        var ox = duel.Add(Duel.P1, Make("Stone Ox", "Creature — Ox", "{2}{R}", "3/3", "", null));
        var shield = duel.InHand(Duel.P0, Make("Ward Veil", "Instant", "{R}", null,
            "Prevent the next 3 damage that would be dealt to target creature. When damage is prevented this way, put that many +1/+1 counters on that creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "preventDamage": true, "to": "target", "next": 3, "immediately": true, "whenPrevented": [{ "counters": "triggerAmount", "what": "target" }] }], "text": "Prevent the next 3 damage that would be dealt to target creature. When damage is prevented this way, put that many +1/+1 counters on that creature." } }"""));
        var lance = duel.InHand(Duel.P0, Make("Cinder Lance", "Instant", "{R}", null, "Deal 5 damage to target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "damage": 5, "to": "target" }], "text": "Deal 5 damage to target creature." } }"""));
        duel.Lands(Duel.P0, 2);
        bool shielded = false;
        int damageWhenLanceResolved = -1;
        // Read as the damage spell resolves: the damage is removed in the cleanup step.
        duel.Game.EventRaised += e => { if (e is SpellResolved r && r.Card == lance) damageWhenLanceResolved = duel.Card(ox).Damage; };
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == ox) };
        duel.Attacker.Act = (_, legal) =>
        {
            if (!shielded)
            {
                if (Cast(shield)(legal) is { } cast)
                {
                    shielded = true;
                    return cast;
                }
                return PassPriority.Instance;
            }
            // The damage is cast once the shield has resolved, so the shield is already in place.
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            return Cast(lance)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(ox).Zone);
        Assert.Equal(2, damageWhenLanceResolved); // 5 dealt, 3 prevented
        Assert.Equal(3, duel.Card(ox).CounterCount(CounterKind.PlusOnePlusOne)); // one for each point prevented
    }

    // ------------------------------------------------------------------ enters with a counter for each color of mana spent

    [Fact]
    public async Task AModularSunburstCreatureEntersWithOneCounterForEachColorOfManaSpentToCastIt()
    {
        var duel = new Duel();
        var frame = duel.InHand(Duel.P0, Make("Gear Frame", "Artifact Creature — Construct", "{6}", "0/0",
            "Modular—Sunburst (This creature enters with a +1/+1 counter on it for each color of mana spent to cast it. When it dies, you may put its +1/+1 counters on target artifact creature.)",
            "{}"));
        duel.Lands(Duel.P0, 3); // red
        for (int i = 0; i < 3; i++) duel.Add(Duel.P0, GenericCards.Island); // blue: six mana of two colors pays for the spell
        duel.Attacker.Act = (_, legal) => Cast(frame)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(frame).Zone);
        Assert.True(duel.Card(frame).Definition.ModularSunburst);
        Assert.Equal(2, duel.Card(frame).CounterCount(CounterKind.PlusOnePlusOne));
    }

    // ------------------------------------------------------------------ look at the top three, may put them on the bottom

    [Fact]
    public async Task LookingAtTheTopThreeMayBottomThemAndThisSpellReturnsToHandOtherwiseTheCasterDraws()
    {
        async Task<(int HandBefore, int HandAfter, Zone Spell, bool Bottomed, bool Drawn)> Play(bool bottom)
        {
            var duel = new Duel();
            var sorcery = duel.InHand(Duel.P0, Make("Peek Ledger", "Sorcery", "{R}", null,
                "Look at the top three cards of your library. You may put them on the bottom of your library in any order. If you do, return this spell to its owner's hand. Otherwise, draw three cards.",
                """{ "spell": { "effects": [{ "lookAtTopMayBottom": "you", "count": 3, "ifYouDo": [{ "thisSpellToHand": true }], "otherwise": [{ "draw": 3 }] }], "text": "Look at the top three cards of your library. You may put them on the bottom of your library in any order. If you do, return this spell to its owner's hand. Otherwise, draw three cards." } }"""));
            duel.Lands(Duel.P0, 1);
            var top = Enumerable.Range(0, 3).Select(_ => duel.Game.SetupInLibrary(Duel.P0, GenericCards.Mountain)).ToList();
            int handBefore = -1;
            bool placed = false;
            duel.Attacker.Act = (view, legal) =>
            {
                if (!placed) // the libraries are shuffled as the game starts: the cards go on top before the spell is cast
                {
                    placed = true;
                    var library = duel.Game.State.GetPlayer(Duel.P0).Library;
                    foreach (var id in top) library.Remove(id);
                    library.InsertRange(0, top);
                    handBefore = duel.Game.State.GetPlayer(Duel.P0).Hand.Count;
                }
                return Cast(sorcery)(legal) ?? PassPriority.Instance;
            };
            duel.Attacker.YesNo = (_, _) => bottom; // "Put those cards on the bottom of your library?"
            // Read the result as the spell resolves: a hand of eight is cut to seven in the cleanup step.
            (int, int, Zone, bool, bool)? seen = null;
            duel.Game.EventRaised += e =>
            {
                if (e is not SpellResolved r || r.Card != sorcery || seen is not null) return;
                var p0 = duel.Game.State.GetPlayer(Duel.P0);
                seen = (handBefore, p0.Hand.Count, duel.Card(sorcery).Zone, top.All(id => p0.Library.TakeLast(3).Contains(id)), top.All(id => p0.Hand.Contains(id)));
            };
            await duel.RunUntilTurn();
            Assert.NotNull(seen);
            return seen.Value;
        }

        var yes = await Play(bottom: true);
        Assert.True(yes.Bottomed); // those three are now the bottom three of the library
        Assert.Equal(Zone.Hand, yes.Spell); // and the spell is back in hand
        Assert.Equal(yes.HandBefore, yes.HandAfter); // the spell returned, nothing drawn

        var no = await Play(bottom: false);
        Assert.Equal(Zone.Graveyard, no.Spell); // the spell resolved and went to the graveyard
        Assert.True(no.Drawn); // the three cards were drawn
        Assert.Equal(no.HandBefore - 1 + 3, no.HandAfter); // the spell left the hand, then three cards came in
    }

    // ------------------------------------------------------------------ reveal from the top, lands go to the graveyard, repeat

    [Fact]
    public async Task EachRevealedLandGoesToTheGraveyardAndTheFirstNonlandStaysOnTop()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ash Ledger", "Enchantment", "{1}{G}", null,
            "At the beginning of your upkeep, reveal the top card of your library. If it's a land card, put it into your graveyard and reveal again.",
            """{ "abilities": [{ "trigger": "upkeep", "effects": [{ "revealTop": { "types": ["land"] }, "effects": [{ "toGraveyard": "found" }, { "repeatProcess": true }] }], "text": "At the beginning of your upkeep, reveal the top card of your library. If it's a land card, put it into your graveyard and reveal again." }] }"""));
        var lands = new[] { duel.Game.SetupInLibrary(Duel.P0, GenericCards.Forest), duel.Game.SetupInLibrary(Duel.P0, GenericCards.Mountain) };
        var nonland = duel.Game.SetupInLibrary(Duel.P0, Make("Plain Bear", "Creature — Bear", "{1}{G}", "2/2", "", null));
        bool placed = false;
        duel.Attacker.Act = (view, _) => // the libraries are shuffled as the game starts: the cards go on top in turn 1's upkeep, before the trigger resolves
        {
            if (!placed && view.TurnNumber == 1 && view.Step == Step.Upkeep)
            {
                placed = true;
                var library = duel.Game.State.GetPlayer(Duel.P0).Library;
                var top = new[] { lands[0], lands[1], nonland };
                foreach (var id in top) library.Remove(id);
                library.InsertRange(0, top);
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(lands[0]).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(lands[1]).Zone);
        Assert.Equal(Zone.Library, duel.Card(nonland).Zone);
        Assert.Equal(nonland, duel.Game.State.GetPlayer(Duel.P0).Library[0]); // the nonland is still on top
    }

    // ------------------------------------------------------------------ a player skips their next untap step only

    [Fact]
    public async Task TargetPlayerSkipsOnlyTheirNextUntapStep()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, Make("Frozen Pause", "Sorcery", "{R}", null,
            "Target player skips their next untap step.",
            """{ "spell": { "targets": ["player"], "effects": [{ "skipNextUntapStep": "target" }], "text": "Target player skips their next untap step." } }"""));
        var bear = duel.Add(Duel.P1, Make("Frost Bear", "Creature — Bear", "{1}{G}", "2/2", "", null));
        duel.Card(bear).Tapped = true;
        duel.Lands(Duel.P0, 1);
        var skipped = new List<PlayerId>();
        bool stillTappedInTurn3 = false;
        duel.Game.EventRaised += e =>
        {
            if (e is UntapStepSkipped s) skipped.Add(s.Player);
            // Read at the start of turn 3: turn 2 (player 1's) untap step has passed.
            if (e is TurnBegan { TurnNumber: 3 }) stillTappedInTurn3 = duel.Card(bear).Tapped;
        };
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Player == Duel.P1) };
        duel.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn(5); // turn 4 (player 1's next untap step) has passed

        Assert.True(stillTappedInTurn3); // the skipped untap step kept it tapped
        Assert.False(duel.Card(bear).Tapped); // the step after that untaps it
        Assert.Single(skipped);
        Assert.Equal(Duel.P1, skipped[0]);
    }

    // ------------------------------------------------------------------ one nonartifact spell each turn

    [Fact]
    public async Task WithTheRuleOnTheBattlefieldASecondNonartifactSpellInATurnIsNotCastButAnArtifactSpellIs()
    {
        async Task<(bool SecondOffered, bool ArtifactOffered)> Play(bool withRule)
        {
            var duel = new Duel();
            if (withRule)
                duel.Add(Duel.P1, Make("Sealed Gate", "Artifact", "{2}", null,
                    "Each player can cast only one nonartifact spell each turn.",
                    """{ "oneNonartifactSpellEachTurn": true }"""));
            var first = duel.InHand(Duel.P0, Make("Quick Draw", "Instant", "{R}", null, "Draw a card.",
                """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
            var second = duel.InHand(Duel.P0, Make("Quick Scout", "Instant", "{R}", null, "Draw a card.",
                """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
            var trinket = duel.InHand(Duel.P0, Make("Tin Trinket", "Artifact", "{R}", null, "", null));
            duel.Lands(Duel.P0, 3);
            bool cast = false, checkedAfter = false, secondOffered = false, artifactOffered = false;
            duel.Attacker.Act = (view, legal) =>
            {
                if (view.Step != Step.PrecombatMain) return PassPriority.Instance; // sorcery speed: the main phase only
                if (!cast)
                {
                    if (Cast(first)(legal) is { } firstCast)
                    {
                        cast = true;
                        return firstCast;
                    }
                    return PassPriority.Instance;
                }
                // The first spell has resolved: the stack is empty again, and it is still the main phase.
                if (duel.Game.State.Stack.Count > 0 || checkedAfter) return PassPriority.Instance;
                checkedAfter = true;
                secondOffered = Cast(second)(legal) is not null;
                artifactOffered = Cast(trinket)(legal) is not null;
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (secondOffered, artifactOffered);
        }

        var ruled = await Play(withRule: true);
        Assert.False(ruled.SecondOffered); // a second nonartifact spell this turn: not castable
        Assert.True(ruled.ArtifactOffered); // an artifact spell is not limited by the rule

        var open = await Play(withRule: false);
        Assert.True(open.SecondOffered); // without the rule, the second spell is castable
    }

    // ------------------------------------------------------------------ a kicked instant has split second

    [Fact]
    public async Task AKickedSpellWithSplitSecondCanNotBeRespondedToWhileOnTheStack()
    {
        async Task<bool?> ResponseOffered(bool kicked)
        {
            var duel = new Duel();
            var glint = duel.InHand(Duel.P0, Make("Glint Surge", "Instant", "{R}", null,
                "Kicker {1}\nIf this spell was kicked, it has split second.\nDraw a card.",
                """{ "splitSecondIfKicked": true, "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }""", "Kicker"));
            var response = duel.InHand(Duel.P1, Make("Quick Draw", "Instant", "{R}", null, "Draw a card.",
                """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
            duel.Lands(Duel.P0, 2); // {R} and the kicker {1}
            duel.Lands(Duel.P1, 1); // {R} for the response
            bool? offered = null;
            duel.Attacker.YesNo = (_, _) => kicked; // "Pay kicker {1} for Glint Surge?"
            duel.Attacker.Act = (_, legal) => Cast(glint)(legal) ?? PassPriority.Instance;
            duel.Defender.Act = (_, legal) =>
            {
                if (offered is null && duel.Game.State.Stack.OfType<SpellOnStack>().Any(sp => sp.Card == glint))
                    offered = Cast(response)(legal) is not null;
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return offered;
        }

        Assert.Equal(false, await ResponseOffered(kicked: true)); // kicked: split second, so no spell can be cast in response
        Assert.Equal(true, await ResponseOffered(kicked: false)); // not kicked: the response is castable
    }
}
