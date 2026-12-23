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
/// Vocabulary for the party (a Cleric, a Rogue, a Warrior and a Wizard) and creatures that are also other types, kicked spells (discounts and mana for
/// them alone), costs that can't take life or nonland permanents, copies with their own loyalty, deaths seen by an ability that depended on
/// what died, lands that lose their types, cards from outside the game by name, and more. Cards are built from JSON scripts and played in a
/// small two-player game.
/// </summary>
public class PartyAndKickerVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"piles-cage-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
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

    // ------------------------------------------------------------------ separate permanents into two piles, the other player sacrifices one pile

    private static readonly string[] Roles = { "Cleric", "Rogue", "Warrior", "Wizard" };

    private static CardId Role(Duel duel, string role, string pt = "1/1") => duel.Add(Duel.P0, Make($"Plain {role}", $"Creature — Human {role}", "{1}", pt, "", null));

    [Theory]
    [InlineData(new[] { "Cleric", "Cleric" }, 1)]
    [InlineData(new[] { "Cleric", "Rogue", "Wizard" }, 3)]
    public async Task ThePartyCountsOneCreatureForEachRole(string[] roles, int party)
    {
        var duel = new Duel();
        foreach (var role in roles) Role(duel, role);
        var spell = duel.InHand(Duel.P0, Make("Shared Rest", "Sorcery", "{0}", null, "You gain life equal to the number of creatures in your party.",
            """{ "spell": { "effects": [{ "gainLife": "partySize" }], "text": "You gain life equal to the number of creatures in your party." } }"""));
        duel.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(20 + party, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Fact]
    public async Task ACreatureThatIsAlsoOtherTypesFillsAnyRole()
    {
        var duel = new Duel();
        Role(duel, "Cleric");
        var jack = duel.Add(Duel.P0, Make("Jack of Trades", "Creature — Beast", "{2}", "2/1", "Jack of Trades is also a Cleric, Rogue, Warrior, and Wizard.",
            """{ "alsoSubtypes": ["Cleric", "Rogue", "Warrior", "Wizard"] }"""));
        var spell = duel.InHand(Duel.P0, Make("Shared Rest", "Sorcery", "{0}", null, "You gain life equal to the number of creatures in your party.",
            """{ "spell": { "effects": [{ "gainLife": "partySize" }], "text": "You gain life equal to the number of creatures in your party." } }"""));
        Assert.All(Roles.Append("Beast"), role => Assert.True(duel.Card(jack).HasSubtype(role)));
        duel.Attacker.Act = (_, legal) => Cast(spell)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(22, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Fact]
    public async Task OnlyTheFirstKickedSpellOfTheTurnCostsLess()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Make("Kick Teacher", "Enchantment", "{1}", null, "The first kicked spell you cast each turn costs {1} less to cast.",
            """{ "abilities": [{ "spellCost": { "spells": { "kicked": true }, "amount": 1, "firstOfTurn": true }, "text": "The first kicked spell you cast each turn costs {1} less to cast." }] }"""));
        CardDefinition Bolt(string name) => Make(name, "Sorcery", "{R}", null, "Kicker {2}\nYou gain 1 life. If this spell was kicked, you gain 5 life instead.",
            """{ "spell": { "effects": [{ "if": "kicked", "then": [{ "gainLife": 5 }], "else": [{ "gainLife": 1 }] }], "text": "You gain 1 life. If this spell was kicked, you gain 5 life instead." } }""", "Kicker");
        var first = duel.InHand(Duel.P0, Bolt("First Spark"));
        var second = duel.InHand(Duel.P0, Bolt("Second Spark"));
        duel.Lands(Duel.P0, 4); // kicked costs 3: the first one 2, then only 2 lands are left, not enough to kick again
        duel.Attacker.Act = (_, legal) => Cast(first)(legal) ?? Cast(second)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(26, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManaForKickedSpellsOnlyPaysForKickedSpells(bool withSpareLand)
    {
        var duel = new Duel();
        var throne = duel.Add(Duel.P0, Make("Kick Shrine", "Artifact", "{1}", null, "{T}: Add two mana of any one color. Spend this mana only to cast kicked spells.",
            """{ "abilities": [{ "cost": "{T}", "effects": [{ "addManaAnyColor": 2, "onlyFor": { "kicked": true } }], "text": "{T}: Add two mana of any one color. Spend this mana only to cast kicked spells." }] }"""));
        var spell = duel.InHand(Duel.P0, Make("First Spark", "Sorcery", "{1}", null, "Kicker {2}\nYou gain 1 life. If this spell was kicked, you gain 5 life instead.",
            """{ "spell": { "effects": [{ "if": "kicked", "then": [{ "gainLife": 5 }], "else": [{ "gainLife": 1 }] }], "text": "You gain 1 life. If this spell was kicked, you gain 5 life instead." } }""", "Kicker"));
        if (withSpareLand) duel.Lands(Duel.P0, 1);
        bool tapped = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!tapped && duel.Game.State.Step.IsMain() && Activate(throne)(legal) is { } mana) { tapped = true; return mana; }
            return Cast(spell)(legal) ?? PassPriority.Instance;
        };
        await duel.RunUntilTurn();

        // Alone, its two mana can't pay {1} for the unkicked spell, nor the three of the kicked one.
        Assert.Equal(withSpareLand ? 25 : 20, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    private const string StillEarth = """{ "rules": ["NoLifeOrNonlandSacrificeForCosts"] }""";

    [Theory]
    [InlineData("Artifact", "{1}, Sacrifice this artifact: You gain 3 life.", """{ "cost": "{1}, sacrifice", "effects": [{ "gainLife": 3 }], "text": "{1}, Sacrifice this artifact: You gain 3 life." }""", false)]
    [InlineData("Land", "{1}, Sacrifice this land: You gain 3 life.", """{ "cost": "{1}, sacrifice", "effects": [{ "gainLife": 3 }], "text": "{1}, Sacrifice this land: You gain 3 life." }""", true)]
    [InlineData("Artifact", "{1}, Pay 1 life: You gain 3 life.", """{ "cost": "{1}, life:1", "effects": [{ "gainLife": 3 }], "text": "{1}, Pay 1 life: You gain 3 life." }""", false)]
    public async Task CostsCantTakeLifeOrNonlandPermanents(string type, string text, string ability, bool allowed)
    {
        foreach (bool banned in new[] { false, true })
        {
            var duel = new Duel();
            if (banned) duel.Add(Duel.P1, Make("Still Earth", "Enchantment", "{2}", null, "Players can't pay life or sacrifice nonland permanents to cast spells or activate abilities.", StillEarth));
            var source = duel.Add(Duel.P0, Make("Odd Source", type, type == "Land" ? null : "{1}", null, text, $"{{ \"abilities\": [{ability}] }}"));
            duel.Lands(Duel.P0, 1);
            bool offered = false;
            duel.Attacker.Act = (_, legal) => { offered |= Activate(source)(legal) is not null; return PassPriority.Instance; };
            await duel.RunUntilTurn();

            Assert.Equal(!banned || allowed, offered);
        }
    }

    [Fact]
    public async Task ATreasureDoesntPayWhileNonlandsCantBeSacrificedAndAnEffectsCostStillCan()
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Make("Still Earth", "Enchantment", "{2}", null, "Players can't pay life or sacrifice nonland permanents to cast spells or activate abilities.", StillEarth));
        duel.Add(Duel.P0, PredefinedTokens.Treasure);
        var spell = duel.InHand(Duel.P0, Make("Small Gain", "Sorcery", "{1}", null, "You gain 1 life.", """{ "spell": { "effects": [{ "gainLife": 1 }], "text": "You gain 1 life." } }"""));
        // Its cost is paid as its ability resolves, not to cast or activate anything.
        duel.Add(Duel.P0, Make("Hungry Altar", "Enchantment", "{1}", null, "At the beginning of your end step, you may sacrifice an artifact. If you do, you gain 5 life.",
            """{ "abilities": [{ "trigger": "endStep", "effects": [{ "mayPay": "Sacrifice an artifact?", "cost": { "sacrifice": { "types": ["artifact"] } }, "effects": [{ "gainLife": 5 }] }], "text": "At the beginning of your end step, you may sacrifice an artifact. If you do, you gain 5 life." }] }"""));
        bool offered = false;
        duel.Attacker.Act = (_, legal) => { offered |= Cast(spell)(legal) is not null; return PassPriority.Instance; };
        duel.Attacker.Choose = (_, request) => request.Options.Take(Math.Max(1, request.Min)).Select(c => c.Id).ToList();
        await duel.RunUntilTurn();

        Assert.False(offered);
        Assert.Equal(25, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Fact]
    public async Task ATokenCopyEntersWithItsOwnCounters()
    {
        var duel = new Duel();
        var hydra = duel.InHand(Duel.P0, Make("Counted Hydra", "Creature — Hydra", "{0}", "0/0", "This creature enters with three +1/+1 counters on it.\nWhen this creature enters, if it was cast, create a token that's a copy of it.",
            """{ "entersWithCounters": 3, "abilities": [{ "trigger": "enters", "if": "wasCast", "effects": [{ "copy": "self" }], "text": "When this creature enters, if it was cast, create a token that's a copy of it." }] }"""));
        duel.Attacker.Act = (_, legal) => Cast(hydra)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        var hydras = duel.Game.State.PermanentsControlledBy(Duel.P0).Where(c => c.Name == "Counted Hydra").ToList();
        Assert.Equal(2, hydras.Count);
        Assert.All(hydras, h => Assert.Equal(3, h.Power));
    }

    [Fact]
    public async Task AnAbilityThatNeedsACreatureSeesItDie()
    {
        var duel = new Duel();
        var cleric = Role(duel, "Cleric");
        duel.Add(Duel.P0, Make("Mourning Bell", "Artifact", "{1}", null, "As long as you control a Cleric, this artifact has \"Whenever a creature you control dies, you gain 1 life.\"",
            """{ "abilities": [{ "static": { "affects": "self", "while": { "control": { "subtype": "Cleric" } }, "grants": [{ "trigger": "creatureDies", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "gainLife": 1 }], "text": "Whenever a creature you control dies, you gain 1 life." }] }, "text": "As long as you control a Cleric, this artifact has \"Whenever a creature you control dies, you gain 1 life.\"" }] }"""));
        var end = duel.InHand(Duel.P0, Make("Sudden End", "Instant", "{0}", null, "Destroy target creature.", """{ "spell": { "targets": ["creature"], "effects": [{ "destroy": "target" }], "text": "Destroy target creature." } }"""));
        duel.Attacker.Act = (_, legal) => Cast(end)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Graveyard, duel.Card(cleric).Zone);
        Assert.Equal(21, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Fact]
    public async Task ALandLosesItsTypesAndGetsManaAbilitiesOneOfWhichCostsLife()
    {
        var duel = new Duel();
        var island = duel.Add(Duel.P0, GenericCards.Island);
        var blight = duel.InHand(Duel.P0, Make("Gray Blight", "Enchantment — Aura", "{0}", null, "Enchant land\nEnchanted land loses all land types and abilities and has \"{T}: Add {C}\" and \"{T}, Pay 1 life: Add one mana of any color.\"",
            """{ "abilities": [{ "static": { "affects": "enchanted", "losesLandTypes": true, "losesAbilities": true, "grantsMana": "{C}" }, "text": "Enchanted land loses all land types and abilities and has \"{T}: Add {C}\"" }, { "static": { "affects": "enchanted", "grantsMana": "any", "grantsManaLifeCost": 1 }, "text": "and \"{T}, Pay 1 life: Add one mana of any color.\"" }] }"""));
        var spell = duel.InHand(Duel.P0, Make("Red Gain", "Sorcery", "{R}", null, "You gain 5 life.", """{ "spell": { "effects": [{ "gainLife": 5 }], "text": "You gain 5 life." } }"""));
        duel.Attacker.Act = (_, legal) => duel.Card(blight).Zone == Zone.Battlefield ? Cast(spell)(legal) ?? PassPriority.Instance : Cast(blight)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.False(duel.Card(island).HasSubtype("Island"));
        Assert.Equal(24, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Fact]
    public async Task TargetsWithDifferentManaValuesComeBackTogether()
    {
        var duel = new Duel();
        CardId Dead(string name, string cost) => PutInGraveyard(duel, Duel.P0, Make(name, "Creature — Bear", cost, "2/2", "", null));
        var one = Dead("One Bear", "{B}");
        var two = Dead("Two Bear", "{1}{B}");
        var other = Dead("Other Two", "{B}{B}");
        var big = Dead("Big Bear", "{4}{B}");
        var rise = duel.InHand(Duel.P0, Make("Uneven Rise", "Sorcery", "{X}", null, "Return from your graveyard to the battlefield any number of target creature cards that each have a different mana value X or less.",
            """{ "spell": { "targetRule": "differentManaValues", "targets": [{ "kind": "graveyardCard", "controller": "you", "optional": true, "anyNumber": true, "filter": { "types": ["creature"], "maxManaValueX": true } }], "effects": [{ "reanimate": "eachTarget" }], "text": "Return from your graveyard to the battlefield any number of target creature cards that each have a different mana value X or less." } }"""));
        duel.Lands(Duel.P0, 2);
        bool sameValueAllowed = true;
        duel.Attacker.Targets = (_, request) =>
        {
            var chosen = new List<Arcanum.Engine.Abilities.Target>();
            foreach (var wanted in new[] { one, two, other, big })
                if (request.Legal[0].FirstOrDefault(t => t.Card == wanted) is { Card: not null } target)
                {
                    bool ok = request.IsAllowed(0, target, chosen);
                    if (wanted == other) sameValueAllowed = ok;
                    if (ok) chosen.Add(target);
                }
            return chosen;
        };
        duel.Attacker.Act = (_, legal) => Cast(rise)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.False(sameValueAllowed);
        Assert.Equal(new[] { Zone.Battlefield, Zone.Battlefield, Zone.Graveyard, Zone.Graveyard }, new[] { one, two, other, big }.Select(id => duel.Card(id).Zone));
    }

    [Fact]
    public async Task ACardInTheGraveyardSeesCountersPutAndOneOnTheBattlefieldDoesnt()
    {
        var duel = new Duel();
        CardDefinition Roots(string name) => Make(name, "Creature — Plant", "{1}{G}", "2/2", "Whenever one or more +1/+1 counters are put on a creature you control, if this card is in your graveyard, you gain 1 life.",
            """{ "abilities": [{ "trigger": "countersPlaced", "counterKind": "+1/+1", "batched": true, "fromGraveyard": true, "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "gainLife": 1 }], "text": "Whenever one or more +1/+1 counters are put on a creature you control, if this card is in your graveyard, you gain 1 life." }] }""");
        duel.Add(Duel.P0, Roots("Living Roots"));
        PutInGraveyard(duel, Duel.P0, Roots("Buried Roots"));
        var grow = duel.InHand(Duel.P0, Make("Slow Growth", "Sorcery", "{0}", null, "Put two +1/+1 counters on target creature.",
            """{ "spell": { "targets": ["creature"], "effects": [{ "counters": 2, "what": "target" }], "text": "Put two +1/+1 counters on target creature." } }"""));
        duel.Attacker.Act = (_, legal) => Cast(grow)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(21, duel.Game.State.GetPlayer(Duel.P0).Life);
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(7, false)]
    public async Task AnXThatOnlyADiscountForItsTargetPaysForIsOffered(int buried, bool castable)
    {
        var duel = new Duel();
        for (int i = 0; i < buried; i++) PutInGraveyard(duel, Duel.P1, GenericCards.Forest);
        var giant = duel.Add(Duel.P1, Make("Hill Ogre", "Creature — Ogre", "{3}{R}", "3/3", "", null));
        var charm = duel.InHand(Duel.P0, Make("Deep Charm", "Sorcery", "{X}{R}", null, "This spell costs {3} less to cast if it targets a creature whose controller has eight or more cards in their graveyard.\nGain control of target creature with mana value X.",
            """{ "costReduction": { "amount": 3, "ifTargets": { "types": ["creature"], "controllerGraveyardAtLeast": 8 } }, "spell": { "targets": [{ "kind": "creature", "filter": { "manaValueIsX": true } }], "effects": [{ "gainControl": "target" }], "text": "Gain control of target creature with mana value X." } }"""));
        duel.Lands(Duel.P0, 2);
        duel.Attacker.Number = (_, request) => request.Max;
        duel.Attacker.Act = (_, legal) => Cast(charm)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(castable ? Duel.P0 : Duel.P1, duel.Card(giant).Controller);
    }

    [Fact]
    public async Task UnattachingAnEquipmentFromYourCreatureFindsThatCreature()
    {
        var duel = new Duel();
        var squire = Role(duel, "Warrior");
        var blade = duel.InHand(Duel.P0, Make("Loose Blade", "Artifact — Equipment", "{0}", null, "When this Equipment enters, attach it to target creature you control.\nEquip {9}",
            """{ "abilities": [{ "trigger": "enters", "targets": ["creature:you"], "effects": [{ "attach": "target" }], "text": "When this Equipment enters, attach it to target creature you control." }] }"""));
        var drill = duel.InHand(Duel.P0, Make("Drop Arms", "Sorcery", "{0}", null, "You may unattach an Equipment from a creature you control. If you do, tap that creature.",
            """{ "spell": { "effects": [{ "unattachFromYourCreature": "Choose an Equipment to unattach, or none", "effects": [{ "tap": "found" }] }], "text": "You may unattach an Equipment from a creature you control. If you do, tap that creature." } }"""));
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();
        duel.Attacker.Act = (_, legal) => duel.Game.State.Stack.Count > 0 ? PassPriority.Instance : Cast(blade)(legal) ?? (duel.Card(blade).AttachedTo is not null ? Cast(drill)(legal) : null) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Null(duel.Card(blade).AttachedTo);
        Assert.Equal(Zone.Graveyard, duel.Card(drill).Zone);
        Assert.True(duel.Card(squire).Tapped);
    }
}
