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
/// Vocabulary for a spell whose additional cost is to reveal a card from hand (checked by the revealed card or a controlled permanent),
/// a creature that enters with a counter under the same condition, a dash cost reduced by a permanent, an equipment that can only be attached
/// to a creature with enough toughness, a casting permission for cards exiled with an enchantment (any owner, one spell each turn), a rule
/// that stops the opponents gaining life, a spell that sets each player's life to a count, a rule that makes a player's permanents untargetable
/// by spells of some colors, an emblem that stops the opponents casting noncreature spells, an ability that sets base power until end of
/// turn, and a creature that exiles an instant or sorcery from its controller's graveyard as it enters, with its power and toughness taken from
/// that card. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class RevealAndExileWithVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"reveal-exile-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    // ------------------------------------------------------------------ reveal a Dragon or control one: the spell's extra damage

    private const string WyrmcallText = "As an additional cost to cast this spell, you may reveal a Dragon card from your hand.\nWyrmcall Bolt deals 3 damage to target creature. If you revealed a Dragon card or controlled a Dragon as you cast this spell, Wyrmcall Bolt deals 3 damage to that creature's controller.";
    private const string WyrmcallScript = """{"mayRevealFromHand":{"subtype":"Dragon"},"spell":{"targets":["creature"],"effects":[{"damage":3,"to":"target"},{"if":"revealedOrControlledAsCast","then":[{"damage":3,"to":"targetController"}]}],"text":"Wyrmcall Bolt deals 3 damage to target creature. If you revealed a Dragon card or controlled a Dragon as you cast this spell, Wyrmcall Bolt deals 3 damage to that creature's controller."}}""";

    /// <summary>Casts Wyrmcall Bolt at the opponent's 2/2; returns the opponent's life, the 2/2's zone and whether the reveal choice was offered.</summary>
    private static async Task<(int Life, Zone Victim, bool Prompted)> PlayWyrmcall(bool controlsDragon, bool dragonInHand)
    {
        var duel = new Duel();
        if (controlsDragon) duel.Add(Duel.P0, Make("Ember Wyrm", "Creature — Dragon", "{3}{R}", "4/4", "", null));
        CardId? cinder = dragonInHand ? duel.InHand(Duel.P0, Make("Cinder Wyrm", "Creature — Dragon", "{2}{R}", "3/3", "", null)) : null;
        var victim = duel.Add(Duel.P1, Make("Frail Guard", "Creature — Guard", "{1}{G}", "2/2", "", null));
        var bolt = duel.InHand(Duel.P0, Make("Wyrmcall Bolt", "Instant", "{1}{R}", null, WyrmcallText, WyrmcallScript));
        duel.Lands(Duel.P0, 2);
        bool prompted = false;
        duel.Attacker.Choose = (_, request) =>
        {
            if (!request.Prompt.StartsWith("Wyrmcall Bolt: you may reveal a card from your hand")) return Array.Empty<CardId>();
            prompted = true;
            return cinder is { } dragon ? new[] { dragon } : Array.Empty<CardId>();
        };
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Card == victim).Take(1).ToList();
        duel.Attacker.Act = (_, legal) => Cast(bolt)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();
        return (duel.Game.State.GetPlayer(Duel.P1).Life, duel.Card(victim).Zone, prompted);
    }

    [Fact]
    public async Task WyrmcallBoltDealsTheExtraDamageWhenTheCasterControlsADragon()
    {
        var played = await PlayWyrmcall(controlsDragon: true, dragonInHand: false);
        Assert.Equal(17, played.Life); // the controller of the target took 3 more
        Assert.Equal(Zone.Graveyard, played.Victim); // the 2/2 took 3 damage too
    }

    [Fact]
    public async Task WyrmcallBoltDealsTheExtraDamageWhenTheCasterRevealsADragonCard()
    {
        var played = await PlayWyrmcall(controlsDragon: false, dragonInHand: true);
        Assert.True(played.Prompted); // the reveal choice was offered and answered with the Dragon card
        Assert.Equal(17, played.Life);
    }

    [Fact]
    public async Task WyrmcallBoltDealsNoExtraDamageWithoutADragon()
    {
        var played = await PlayWyrmcall(controlsDragon: false, dragonInHand: false);
        Assert.Equal(20, played.Life); // no Dragon revealed or controlled: the opponent's life is unchanged
    }

    // ------------------------------------------------------------------ enters with a +1/+1 counter if a Dragon was revealed or controlled

    [Fact]
    public async Task ScaleWardenEntersWithACounterWhenTheCasterControlsADragon()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ember Wyrm", "Creature — Dragon", "{3}{R}", "4/4", "", null));
        var warden = duel.InHand(Duel.P0, Make("Scale Warden", "Creature — Human Soldier", "{G}{G}", "2/3",
            "As an additional cost to cast this spell, you may reveal a Dragon card from your hand.\nThis creature enters with a +1/+1 counter on it if you revealed a Dragon card or controlled a Dragon as you cast this spell.",
            """{"mayRevealFromHand":{"subtype":"Dragon"},"entersWithCounters":1,"entersWithCountersIf":"revealedOrControlledAsCast"}"""));
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Act = (_, legal) => Cast(warden)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(warden).Zone);
        Assert.Equal(3, duel.Card(warden).Power);
        Assert.Equal(4, duel.Card(warden).Toughness); // 2/3 with the counter
    }

    [Fact]
    public async Task ScaleWardenEntersWithoutACounterWhenNoDragonIsRevealedOrControlled()
    {
        var duel = new Duel();
        var warden = duel.InHand(Duel.P0, Make("Scale Warden", "Creature — Human Soldier", "{G}{G}", "2/3",
            "As an additional cost to cast this spell, you may reveal a Dragon card from your hand.\nThis creature enters with a +1/+1 counter on it if you revealed a Dragon card or controlled a Dragon as you cast this spell.",
            """{"mayRevealFromHand":{"subtype":"Dragon"},"entersWithCounters":1,"entersWithCountersIf":"revealedOrControlledAsCast"}"""));
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Act = (_, legal) => Cast(warden)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(warden).Power);
        Assert.Equal(3, duel.Card(warden).Toughness); // 2/3 without the counter
    }

    // ------------------------------------------------------------------ dash costs {2} less while the creature with the reduction is on the battlefield

    [Fact]
    public async Task ADashCostReducedByABattlefieldCreatureLetsAOneManaDashCreatureResolveWithHaste()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Warhorn Captain", "Creature — Captain", "{3}{R}", "3/3",
            "Dash costs you pay cost {2} less (as long as this creature is on the battlefield).\nDash {2}{R}",
            """{"dashCostsLess":2}""", "Dash"));
        var raider = duel.InHand(Duel.P0, Make("Quick Raider", "Creature — Raider", "{1}{R}", "2/1", "Dash {1}{R}",
            """{"dash":"{1}{R}"}""", "Dash"));
        duel.Lands(Duel.P0, 1); // {R} is the dash cost with the reduction: one Mountain is enough
        bool cast = false;
        bool? hasted = null;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (cast && hasted is null && duel.Card(raider).Zone == Zone.Battlefield) hasted = duel.Card(raider).Has(Keyword.Haste);
            if (!cast && Cast(raider)(legal) is { } c)
            {
                cast = true;
                return c;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.True(cast); // the dash cast was offered with one Mountain
        Assert.Empty(duel.Game.FailedActions);
        Assert.True(hasted); // the dashed creature resolved onto the battlefield with haste
    }

    // ------------------------------------------------------------------ equipment that can only be attached to a creature with toughness 4 or greater

    [Fact]
    public async Task AnEquipmentThatAttachesOnlyToAHighToughnessCreatureGivesItThePumpOnlyWhenAttachedToIt()
    {
        async Task<(int Power, CardId? Attached)> Play(bool onTheTwoFour)
        {
            var duel = new Duel();
            var maul = duel.Add(Duel.P0, Make("Gatebreaker Maul", "Artifact — Equipment", "{3}", null,
                "This Equipment can be attached only to a creature with toughness 4 or greater.\nEquipped creature gets +3/+0 and has trample.\nEquip {3}",
                """{"attachOnlyTo":{"minToughness":4},"abilities":[{"static":{"affects":"equipped","pump":[3,0],"keywords":["Trample"]},"text":"Equipped creature gets +3/+0 and has trample."}]}""", "Equip"));
            var small = duel.Add(Duel.P0, Make("Iron Squire", "Creature — Human", "{1}{R}", "2/2", "", null));
            var large = duel.Add(Duel.P0, Make("Iron Sentry", "Creature — Human", "{2}{R}", "2/4", "", null));
            duel.Lands(Duel.P0, 3); // {3} for equip
            var chosen = onTheTwoFour ? large : small;
            bool activated = false;
            duel.Attacker.Targets = (_, request) =>
            {
                var pick = request.Legal[0].Where(t => t.Card == chosen).Take(1).ToList();
                return pick.Count == 1 ? pick : null;
            };
            duel.Attacker.Act = (view, legal) =>
            {
                if (!activated && view.Step == Step.PrecombatMain && Activate(maul)(legal) is { } ability)
                {
                    activated = true;
                    return ability;
                }
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (duel.Card(chosen).Power, duel.Card(maul).AttachedTo);
        }

        var onFour = await Play(onTheTwoFour: true);
        Assert.Equal(5, onFour.Power); // 2 + 3
        Assert.NotNull(onFour.Attached);

        var onTwo = await Play(onTheTwoFour: false);
        Assert.Equal(2, onTwo.Power); // the pump does not apply
        Assert.Null(onTwo.Attached); // the equipment was not attached to the 2/2
    }

    // ------------------------------------------------------------------ cast cards exiled with this enchantment: any owner, one spell each turn

    [Fact]
    public async Task CardsExiledWithTheEnchantmentCanBeCastOnlyOneSpellEachTurnAndItsLandCanBePlayed()
    {
        var duel = new Duel();
        var vault = duel.InHand(Duel.P0, Make("Vault of Spoils", "Enchantment", "{5}{B}{B}", null,
            "When this enchantment enters, exile target opponent's graveyard.\nYou may play lands from among cards exiled with this enchantment.\nYou may cast spells from among cards exiled with this enchantment. You can't cast more than one spell this way each turn.",
            """{"castExiledWithThis":{"filter":{},"play":true,"anyOwner":true,"oneSpellPerTurn":true},"abilities":[{"trigger":"enters","targets":["opponent"],"effects":[{"exileGraveyard":"target","linked":true}],"text":"When this enchantment enters, exile target opponent's graveyard."}]}"""));
        var spark = duel.InGraveyard(Duel.P1, Make("Spark Lesson", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var quick = duel.InGraveyard(Duel.P1, Make("Quick Lesson", "Sorcery", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var land = duel.InGraveyard(Duel.P1, GenericCards.Island);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Lands(Duel.P0, 6); // {5}{B}{B} for the enchantment, then {R} for the first exiled spell
        bool sparkCast = false;
        bool? secondCastable = null, landPlayable = null;
        duel.Attacker.Targets = (_, request) => request.Legal[0].Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(vault).Zone == Zone.Hand) return Cast(vault)(legal) ?? PassPriority.Instance;
            if (!sparkCast)
            {
                if (Cast(spark)(legal) is { } c)
                {
                    sparkCast = true;
                    return c;
                }
                return PassPriority.Instance;
            }
            secondCastable ??= Cast(quick)(legal) is not null; // the second exiled spell, after one has been cast this turn
            landPlayable ??= legal.OfType<PlayLand>().Any(a => a.Card == land);
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(spark).Zone); // the first exiled spell was cast from exile
        Assert.Equal(Zone.Exile, duel.Card(quick).Zone);
        Assert.False(secondCastable); // not castable: one spell from this enchantment each turn
        Assert.True(landPlayable); // the exiled land can still be played
    }

    // ------------------------------------------------------------------ the opponents can't gain life this turn

    [Fact]
    public async Task OpponentsCanNotGainLifeThisTurnButTheCasterCan()
    {
        var duel = new Duel();
        var edict = duel.InHand(Duel.P0, Make("Thirst Edict", "Instant", "{R}", null, "Your opponents can't gain life this turn.",
            """{"spell":{"effects":[{"opponentsCantGainLifeThisTurn":true}],"text":"Your opponents can't gain life this turn."}}"""));
        var ownMend = duel.InHand(Duel.P0, Make("Quick Mend", "Instant", "{G}", null, "You gain 3 life.",
            """{ "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }"""));
        var mend = duel.InHand(Duel.P1, Make("Mend", "Instant", "{G}", null, "You gain 3 life.",
            """{ "spell": { "effects": [{ "gainLife": 3 }], "text": "You gain 3 life." } }"""));
        duel.Lands(Duel.P0, 1); // {R}
        duel.Add(Duel.P0, GenericCards.Forest); // {G} for the caster's own lifegain
        duel.Add(Duel.P1, GenericCards.Forest);
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (duel.Card(edict).Zone == Zone.Hand) return Cast(edict)(legal) ?? PassPriority.Instance;
            return Cast(ownMend)(legal) ?? PassPriority.Instance;
        };
        duel.Defender.Act = (_, legal) =>
            duel.Card(edict).Zone == Zone.Graveyard ? Cast(mend)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(mend).Zone); // the opponent's lifegain resolved, and gained nothing
        Assert.Equal(20, duel.Game.State.GetPlayer(Duel.P1).Life);
        Assert.Equal(23, duel.Game.State.GetPlayer(Duel.P0).Life); // the caster's own lifegain still works
    }

    // ------------------------------------------------------------------ each player's life total becomes the number of creatures they control

    [Fact]
    public async Task EachPlayersLifeBecomesTheNumberOfCreaturesTheyControl()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Ridge Scout", "Creature — Scout", "{1}", "1/1", "", null));
        duel.Add(Duel.P0, Make("Ridge Guard", "Creature — Guard", "{1}", "1/1", "", null));
        duel.Add(Duel.P1, Make("Mire Guard", "Creature — Guard", "{1}", "1/1", "", null));
        var census = duel.InHand(Duel.P0, Make("Census of Ages", "Sorcery", "{G}", null,
            "Each player's life total becomes the number of creatures they control.",
            """{"spell":{"effects":[{"lifeBecomes":{"count":{"types":["creature"]},"controlledBy":"affected"},"who":"everyone"}],"text":"Each player's life total becomes the number of creatures they control."}}"""));
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Act = (_, legal) => Cast(census)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Game.State.GetPlayer(Duel.P0).Life); // the caster controls two creatures
        Assert.Equal(1, duel.Game.State.GetPlayer(Duel.P1).Life); // the opponent controls one
    }

    // ------------------------------------------------------------------ permanents can't be targeted by the opponents' blue or black spells this turn

    [Fact]
    public async Task PermanentsCanNotBeTargetedByTheOpponentsBlackSpellsThisTurnButRedSpellsCan()
    {
        var duel = new Duel();
        var bearer = duel.Add(Duel.P0, Make("Veil Bearer", "Creature — Human", "{1}", "2/2", "", null));
        var veil = duel.InHand(Duel.P0, Make("Veil of Rule", "Instant", "{1}{G}", null,
            "Permanents you control can't be the targets of blue or black spells your opponents control this turn.",
            """{"spell":{"effects":[{"yourPermanentsUntargetableBySpells":{"colors":["U","B"]}}],"text":"Permanents you control can't be the targets of blue or black spells your opponents control this turn."}}"""));
        var nightCut = duel.InHand(Duel.P1, Make("Night Cut", "Instant", "{B}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        var redCut = duel.InHand(Duel.P1, Make("Red Cut", "Instant", "{R}", null, "Destroy target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        duel.Lands(Duel.P0, 1); // {1} of {1}{G}
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P1, GenericCards.Swamp);
        duel.Add(Duel.P1, GenericCards.Mountain);
        bool? blackCastable = null, redCastable = null;
        duel.Attacker.Act = (_, legal) => Cast(veil)(legal) ?? PassPriority.Instance;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Card(veil).Zone != Zone.Graveyard) return PassPriority.Instance;
            blackCastable ??= Cast(nightCut)(legal) is not null;
            redCastable ??= Cast(redCut)(legal) is not null;
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(blackCastable); // the black spell has no legal target: the caster's creature can't be targeted
        Assert.True(redCastable); // the red spell can still target it
        Assert.Equal(Zone.Battlefield, duel.Card(bearer).Zone);
    }

    // ------------------------------------------------------------------ an emblem: the opponents can't cast noncreature spells

    [Fact]
    public async Task AnEmblemStopsTheOpponentsCastingNoncreatureSpells()
    {
        var duel = new Duel();
        var edict = duel.InHand(Duel.P0, Make("Edict of Silence", "Sorcery", "{W}", null,
            "You get an emblem with \"Your opponents can't cast noncreature spells.\"",
            """{"spell":{"effects":[{"emblem":"Silence emblem","opponentsCantCastNoncreatureSpells":true,"emblemText":"Your opponents can't cast noncreature spells.","abilities":[]}],"text":"You get an emblem with \"Your opponents can't cast noncreature spells.\""}}"""));
        var snap = duel.InHand(Duel.P1, Make("Flicker Snap", "Instant", "{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        duel.Add(Duel.P0, GenericCards.Plains);
        duel.Add(Duel.P1, GenericCards.Mountain);
        bool? instantCastable = null;
        duel.Attacker.Act = (_, legal) => Cast(edict)(legal) ?? PassPriority.Instance;
        duel.Defender.Act = (_, legal) =>
        {
            if (duel.Card(edict).Zone != Zone.Graveyard) return PassPriority.Instance;
            instantCastable ??= Cast(snap)(legal) is not null;
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.False(instantCastable); // the opponent can't cast the noncreature instant
    }

    // ------------------------------------------------------------------ an activated ability sets base power until end of turn

    [Fact]
    public async Task AnActivatedAbilitySetsBasePowerEightUntilEndOfTurn()
    {
        var duel = new Duel();
        var titan = duel.Add(Duel.P0, Make("Crag Titan", "Creature — Giant", "{2}{R}", "0/6",
            "{2}{R}: This creature has base power 8 until end of turn.",
            """{"abilities":[{"cost":"{2}{R}","effects":[{"become":"self","power":8}],"text":"{2}{R}: This creature has base power 8 until end of turn."}]}"""));
        duel.Lands(Duel.P0, 3);
        bool activated = false;
        (int, int)? seen = null;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Stack.Count > 0) return PassPriority.Instance;
            if (activated && seen is null) seen = (duel.Card(titan).Power, duel.Card(titan).Toughness); // after the ability resolved
            if (!activated && Activate(titan)(legal) is { } ability)
            {
                activated = true;
                return ability;
            }
            return PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        Assert.NotNull(seen);
        Assert.Equal(8, seen!.Value.Item1); // base power 8
        Assert.Equal(6, seen!.Value.Item2); // toughness unchanged
    }

    // ------------------------------------------------------------------ as it enters, exile an instant or sorcery from your graveyard: its mana value is the power and toughness

    [Fact]
    public async Task ACreatureExilesAnInstantOrSorceryFromYourGraveyardAndTakesItsManaValueAsPowerAndToughness()
    {
        var duel = new Duel();
        var own = duel.InGraveyard(Duel.P0, Make("Lore Lesson", "Sorcery", "{2}{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var opponent = duel.InGraveyard(Duel.P1, Make("Deep Lesson", "Sorcery", "{3}{R}{R}", null, "Draw a card.",
            """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
        var golem = duel.InHand(Duel.P0, Make("Lore Golem", "Creature — Avatar", "{3}{U}", "*/*",
            "As this creature enters, exile an instant or sorcery card from your graveyard.\nLore Golem's power and toughness are each equal to the exiled card's mana value.",
            """{"asEntersExileFromGraveyard":{"filter":{"types":["instant","sorcery"]},"oneFromYourGraveyard":true},"powerFrom":"manaValueExiledWithSource","toughnessFrom":"manaValueExiledWithSource"}"""));
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 3); // {3}{U}
        var offered = new List<CardId>();
        duel.Attacker.Choose = (_, request) =>
        {
            offered.AddRange(request.Options.Select(c => c.Id));
            return request.Options.Where(c => c.Id == own).Select(c => c.Id).ToList();
        };
        duel.Attacker.Act = (_, legal) => Cast(golem)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Contains(own, offered); // the card in the caster's graveyard is offered
        Assert.DoesNotContain(opponent, offered); // the opponent's graveyard is not
        Assert.Equal(3, duel.Card(golem).Power); // the exiled card's mana value is 3
        Assert.Equal(3, duel.Card(golem).Toughness);
        Assert.Equal(Zone.Exile, duel.Card(own).Zone);
    }
}
