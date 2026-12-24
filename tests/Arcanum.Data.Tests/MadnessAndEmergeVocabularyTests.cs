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
/// Vocabulary for madness (its cost paid, given by a permanent), spells of low mana value forbidden, a spell exiled that its owner may cast again,
/// spells that cost less for what they target, doubled damage, a creature and another permanent sacrificed together, damage from an opponent's
/// sources, an extra turn after a controlled one, and more. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class MadnessAndEmergeVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"madness-emerge-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

        public Task<bool> ChooseYesNoAsync(GameView view, YesNoRequest request) => Task.FromResult(true);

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

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    public async Task ASpellCanDependOnItsMadnessCostHavingBeenPaid(bool madness, int damage)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 6);
        var outlet = duel.Add(Duel.P0, Make("Open Cellar", "Enchantment", "{1}", null, "Discard a card: You gain 1 life.", """
            { "abilities": [{ "cost": "discard", "effects": [{ "gainLife": 1 }], "text": "Discard a card: You gain 1 life." }] }
            """));
        var spell = duel.InHand(Duel.P0, Make("Split Fury", "Sorcery", "{1}{R}", null, "Madness {X}{R}\nThis deals 2 damage divided as you choose among any number of targets. If this spell's madness cost was paid, it deals X damage divided as you choose instead.", """
            { "madness": "{X}{R}", "spell": { "targets": [{ "kind": "any", "anyNumber": true, "text": "any number of targets" }], "effects": [{ "divideDamage": { "either": ["X", 2], "if": "madnessCostPaid" } }], "text": "This deals 2 damage divided as you choose among any number of targets. If this spell's madness cost was paid, it deals X damage divided as you choose instead." } }
            """, "Madness"));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).Contains(spell) ? new[] { spell } : request.Options.Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Number = (_, request) => Math.Min(4, request.Max);
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();
        duel.Attacker.Act = Steps(madness ? Activate(outlet) : Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(20 - damage, duel.Game.State.GetPlayer(Duel.P1).Life);
    }

    [Fact]
    public async Task APermanentGivesMadnessToCardsOffTheBattlefield()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var outlet = duel.Add(Duel.P0, Make("Open Cellar", "Enchantment", "{1}", null, "Discard a card: You gain 1 life.", """
            { "abilities": [{ "cost": "discard", "effects": [{ "gainLife": 1 }], "text": "Discard a card: You gain 1 life." }] }
            """));
        var giver = duel.Add(Duel.P0, Make("Mad Host", "Creature — Bat", "{1}", "2/1", "Each Bat creature card you own that isn't on the battlefield has madness. The madness cost is equal to its mana cost.", """
            { "offBattlefieldMadness": { "types": ["creature"], "subtype": "Bat" } }
            """));
        var bat = duel.InHand(Duel.P0, Make("Cave Bat", "Creature — Bat", "{1}{R}", "3/3", "", null));
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).Contains(bat) ? new[] { bat } : request.Options.Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Activate(outlet));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Battlefield), (duel.Card(giver).Zone, duel.Card(bat).Zone));
    }

    [Theory]
    [InlineData("{2}{R}", false)]
    [InlineData("{3}{R}", true)]
    public async Task OpponentsCannotCastSpellsOfLowManaValue(string cost, bool cast)
    {
        var duel = new Duel();
        duel.Lands(Duel.P1, 6);
        var silence = duel.Add(Duel.P0, Make("Voice of Hush", "Creature — Horror", "{7}", "4/4", "Your opponents can't cast spells with mana value 3 or less.", """
            { "opponentsCantCastManaValueAtMost": 3 }
            """));
        var spell = duel.InHand(Duel.P1, Bear("Slow Bear", "2/2", cost));
        duel.Defender.Act = Steps(Cast(spell));

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(silence).Zone);
        Assert.Equal(cast, duel.Card(spell).Zone == Zone.Battlefield);
    }

    [Fact]
    public async Task TheOwnerOfAnExiledSpellMayCastItOnceTheExilerLeaves()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        duel.Lands(Duel.P1, 3);
        var catcher = duel.InHand(Duel.P1, Make("Spell Catcher", "Creature — Spirit", "{2}{R}", "2/2", "Flash\nWhen this creature enters, exile target spell with mana value 4 or less.\nWhen this creature leaves the battlefield, the exiled card's owner may cast that card without paying its mana cost.", """
            { "abilities": [{ "trigger": "enters", "targets": [{ "kind": "spell", "filter": { "maxManaValue": 4 }, "text": "target spell with mana value 4 or less" }], "effects": [{ "exileSpell": "target", "linked": true }], "text": "When this creature enters, exile target spell with mana value 4 or less." }, { "trigger": "leaves", "effects": [{ "ownersMayCastLinkedFree": true }], "text": "When this creature leaves the battlefield, the exiled card's owner may cast that card without paying its mana cost." }] }
            """, "Flash"));
        var kill = duel.InHand(Duel.P0, Make("Clean Cut", "Instant", "{R}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        var bear = duel.InHand(Duel.P0, Bear("Caught Bear", "3/3", "{1}{R}"));
        duel.Attacker.Act = Steps(Cast(bear), legal => duel.Game.State.Stack.Count == 0 ? Cast(kill)(legal) : null); // once the spell has been exiled
        duel.Defender.Act = (_, legal) => duel.Game.State.Stack.OfType<SpellOnStack>().Any(s => s.Card == bear)
            ? legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == catcher) ?? (PlayerAction)PassPriority.Instance : PassPriority.Instance;
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(catcher).Zone);
        Assert.Equal((Zone.Battlefield, Duel.P0), (duel.Card(bear).Zone, duel.Card(bear).Controller));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task SpellsTargetingItCostOpponentsLess(int lands, bool cast)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, lands);
        var mark = duel.Add(Duel.P1, Make("Marked Witch", "Creature — Human", "{3}", "2/2", "Spells your opponents cast that target this creature cost {1} less to cast.", """
            { "abilities": [{ "spellCost": { "spells": {}, "amount": 1, "opponentsSpellsTargetingThis": true }, "text": "Spells your opponents cast that target this creature cost {1} less to cast." }] }
            """));
        var other = duel.Add(Duel.P1, Bear());
        var kill = duel.InHand(Duel.P0, Make("Slow Cut", "Sorcery", "{2}{R}", null, "Destroy target creature.", """
            { "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }
            """));
        duel.Attacker.Act = Steps(Cast(kill));
        // With two lands only the creature that makes it cheaper can be chosen.
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => cast && t.Card == mark || !cast)).ToList();

        await duel.RunUntilTurn();

        Assert.Equal(cast ? Zone.Graveyard : Zone.Battlefield, duel.Card(mark).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(other).Zone);
    }

    [Fact]
    public async Task DamageToYouAndToItIsDoubled()
    {
        var duel = new Duel();
        var proud = duel.Add(Duel.P1, Make("Proud Angel", "Creature — Angel", "{4}", "4/9", "If a source would deal damage to you, it deals double that damage to you instead.\nIf a source would deal damage to this creature, it deals double that damage to this creature instead.", """
            { "doublesDamageToYou": true, "doublesDamageToSelf": true }
            """));
        var free = duel.Add(Duel.P0, Bear("Free Bear"));
        var met = duel.Add(Duel.P0, Bear("Met Bear"));
        duel.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(free, defenders[0]), new AttackDeclaration(met, defenders[0]) };
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(proud, met) };
        int marked = 0;
        duel.Game.EventRaised += e => { if (e is DamageDealt { TargetCard: { } hit } d && hit == proud) marked += d.Amount; };

        await duel.RunUntilTurn();

        Assert.Equal((16, 4), (duel.Game.State.GetPlayer(Duel.P1).Life, marked));
    }

    [Fact]
    public async Task ASacrificeOfTwoKindsTakesTwoPermanentsIfAble()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var both = duel.Add(Duel.P1, Make("Tin Bear", "Artifact Creature — Bear", "{2}", "2/2", "", null));
        var plain = duel.Add(Duel.P1, Bear());
        var spare = duel.Add(Duel.P1, Bear("Spare Bear"));
        var spell = duel.InHand(Duel.P0, Make("Double Toll", "Sorcery", "{R}", null, "Target player sacrifices a creature and an artifact of their choice.", """
            { "spell": { "targets": ["player"], "effects": [{ "sacrifice": 1, "filter": { "types": ["creature"] }, "and": { "types": ["artifact"] }, "who": "target" }], "text": "Target player sacrifices a creature and an artifact of their choice." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Targets = (_, request) => request.Specs.Select((_, i) => request.LegalAt(i).First(t => t.Player == Duel.P1)).ToList();

        await duel.RunUntilTurn();

        // The artifact creature is the only artifact, so it can't be given as the creature.
        Assert.Equal(Zone.Graveyard, duel.Card(both).Zone);
        Assert.Single(new[] { plain, spare }, id => duel.Card(id).Zone == Zone.Graveyard);
    }

    [Fact]
    public async Task AnOpponentsSourceDamagingYouAndYoursTriggersForEach()
    {
        var duel = new Duel();
        var angel = duel.Add(Duel.P1, Make("Grim Angel", "Creature — Angel", "{4}", "4/4", "Whenever a source an opponent controls deals damage to you or a permanent you control, you may have this creature deal 1 damage to that source's controller.", """
            { "abilities": [{ "trigger": "opponentSourceDamagesYouOrYours", "effects": [{ "damage": 1, "to": "triggeredPlayer" }], "text": "Whenever a source an opponent controls deals damage to you or a permanent you control, you may have this creature deal 1 damage to that source's controller." }] }
            """));
        var free = duel.Add(Duel.P0, Bear("Free Bear"));
        var met = duel.Add(Duel.P0, Bear("Met Bear"));
        duel.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(free, defenders[0]), new AttackDeclaration(met, defenders[0]) };
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(angel, met) };

        await duel.RunUntilTurn();

        Assert.Equal((18, 18), (duel.Game.State.GetPlayer(Duel.P0).Life, duel.Game.State.GetPlayer(Duel.P1).Life));
    }

    [Theory]
    [InlineData(true, 26)]
    [InlineData(false, 21)]
    public async Task ADiscardTriggerLooksAtItsFilter(bool creature, int life)
    {
        var duel = new Duel();
        var outlet = duel.Add(Duel.P0, Make("Open Cellar", "Enchantment", "{1}", null, "Discard a card: You gain 1 life.", """
            { "abilities": [{ "cost": "discard", "effects": [{ "gainLife": 1 }], "text": "Discard a card: You gain 1 life." }] }
            """));
        var ghoul = duel.Add(Duel.P0, Make("Bone Eater", "Creature — Zombie", "{2}", "2/2", "Whenever you discard a creature card, you gain 5 life.", """
            { "abilities": [{ "trigger": "playerDiscards", "when": "triggeredPlayerIsYou", "filter": { "types": ["creature"] }, "effects": [{ "gainLife": 5 }], "text": "Whenever you discard a creature card, you gain 5 life." }] }
            """));
        var thrown = duel.InHand(Duel.P0, creature ? Bear() : GenericCards.Mountain);
        duel.Attacker.Choose = (_, request) => request.Options.Any(c => c.Id == thrown) ? new[] { thrown } : request.Options.Take(request.Min).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Activate(outlet));

        await duel.RunUntilTurn();

        Assert.Equal(life, duel.Game.State.GetPlayer(Duel.P0).Life);
        Assert.Equal(Zone.Battlefield, duel.Card(ghoul).Zone);
    }

    [Fact]
    public async Task TheDamagedCreatureBecomesACopyOfACreatureThatHasDied()
    {
        var duel = new Duel();
        var mass = duel.Add(Duel.P0, Make("Spreading Mass", "Creature — Ooze", "{1}", "1/3", "Whenever this creature deals combat damage to a creature, that creature becomes a copy of this creature.", """
            { "abilities": [{ "trigger": "dealsCombatDamageToCreature", "effects": [{ "becomeCopy": "triggered", "target": "self", "lasting": true }], "text": "Whenever this creature deals combat damage to a creature, that creature becomes a copy of this creature." }] }
            """));
        var wall = duel.Add(Duel.P1, Bear("Big Bear", "3/5"));
        AttackWith(duel, mass);
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(wall, mass) };

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(mass).Zone);
        Assert.Equal("Spreading Mass", duel.Card(wall).Name);
    }

    [Fact]
    public async Task TheControlledPlayerTakesAnExtraTurnAfterThatOne()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, Make("Borrowed Will", "Sorcery", "{R}", null, "You control target opponent during that player's next turn. After that turn, that player takes an extra turn.", """
            { "spell": { "targets": ["opponent"], "effects": [{ "controlPlayerNextTurn": "target", "thenExtraTurn": true }], "text": "You control target opponent during that player's next turn. After that turn, that player takes an extra turn." } }
            """));
        duel.Attacker.Act = Steps(Cast(spell));
        var turns = new List<PlayerId>();
        duel.Game.EventRaised += e => { if (e is TurnBegan t) turns.Add(t.ActivePlayer); };

        await duel.RunUntilTurn(5);

        Assert.Equal(new[] { Duel.P0, Duel.P1, Duel.P1, Duel.P0 }, turns.Take(4));
    }

    [Theory]
    [InlineData("{R}", true)]
    [InlineData("{G}", false)]
    public async Task ManaOfAColorAmongTheCardsInYourGraveyard(string color, bool cast)
    {
        var duel = new Duel();
        var stone = duel.Add(Duel.P0, Make("Grave Lens", "Artifact", "{2}", null, "{T}: Choose a color of a card in your graveyard. Add one mana of that color.", """
            { "extraMana": [{ "colorsAmongGraveyard": true }] }
            """));
        PutInGraveyard(duel, Duel.P0, Bear("Gone Bear", "2/2", color));
        var spell = duel.InHand(Duel.P0, Bear("Red Bear", "2/2", "{R}"));
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(stone).Zone);
        Assert.Equal(cast, duel.Card(spell).Zone == Zone.Battlefield);
    }

    [Fact]
    public async Task OnlyACreatureOfThatKindMustBlock()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var attacker = duel.Add(Duel.P0, Bear());
        var lure = duel.Add(Duel.P0, Make("Hunting Call", "Enchantment", "{1}", null, "Creatures you control must be blocked by a Horror if able.", """
            { "abilities": [{ "static": { "affects": "creatures:you", "pump": [0, 0], "mustBeBlockedBy": { "subtype": "Horror" } }, "text": "Creatures you control must be blocked by a Horror if able." }] }
            """));
        var bear = duel.Add(Duel.P1, Bear("Idle Bear"));
        var horror = duel.Add(Duel.P1, Make("Deep Horror", "Creature — Horror", "{1}", "1/1", "", null));
        AttackWith(duel, attacker);
        BlockRequest? asked = null;
        duel.Defender.Block = (_, request) => { asked = request; return request.Complete(Array.Empty<BlockDeclaration>()); };

        await duel.RunUntilTurn();

        Assert.False(asked!.IsLegal(Array.Empty<BlockDeclaration>(), out _));
        Assert.False(asked.IsLegal(new[] { new BlockDeclaration(bear, attacker) }, out _));
        Assert.True(asked.IsLegal(new[] { new BlockDeclaration(horror, attacker) }, out _));
        Assert.Equal(Zone.Battlefield, duel.Card(lure).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(horror).Zone);
    }
}
