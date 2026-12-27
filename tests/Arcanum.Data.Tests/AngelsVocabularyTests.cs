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
/// Vocabulary for creatures that prevent or redirect damage, an Aura that gathers Auras, creatures and players that sacrifice or exile by type, a spell that taps
/// creatures for its cost, a copy effect that reaches the creatures entering later, a spell that counters by target or by its place in the turn, and a few
/// soulbond and protection rules. Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class AngelsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"angels-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>Chooses the target for each spec: the given card for that spec, or none when the spec gets null.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Pick(params CardId?[] cards) =>
        (_, request) => cards.Select((card, i) => card is null ? default : request.LegalAt(i).FirstOrDefault(t => t.Card == card)).ToList();

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

    private static int HandSize(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Hand.Count;

    /// <summary>How many tokens or other permanents of this name a player controls on the battlefield.</summary>
    private static int Named(Duel duel, PlayerId owner, string name) =>
        duel.Game.State.Battlefield.Select(duel.Game.State.GetCard).Count(c => c.Controller == owner && c.Name == name);

    /// <summary>How many cards of this name a player has in the graveyard.</summary>
    private static int InGraveyard(Duel duel, PlayerId owner, string name) =>
        duel.Game.State.GetPlayer(owner).Graveyard.Count(c => duel.Card(c).Name == name);

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"Prevent all combat damage that would be dealt to this creature.": the wall-like blocker of the damage test.</summary>
    private static CardDefinition BulwarkGolem() => Make("Bulwark Golem", "Creature — Golem", "{2}", "2/2", "Prevent all combat damage that would be dealt to this creature.", """
        {"preventsCombatDamageToSelfFrom": {"controller": "any", "types": ["creature"]}}
        """);

    private static CardDefinition VelmoraGaunt() => Make("Velmora Gaunt", "Creature — Elemental Spirit", "{3}{R}{R}", "*/*","Velmora Gaunt's power and toughness are each equal to half the highest life total among your opponents, rounded up.\nDamage that would be dealt by this creature can't be prevented.", """
        {"name": "Velmora Gaunt", "powerFrom": {"halfUp": "highestOpponentLifeTotal"}, "toughnessFrom": {"halfUp": "highestOpponentLifeTotal"}, "damageBySelfCantBePrevented": true}
        """);

    private static CardDefinition MurkwellSurgeon() => Make("Murkwell Surgeon", "Creature — Spirit", "{1}{B}", "2/1", "If combat damage would be dealt to this creature, prevent that damage and exile that many cards from the top of your library.", """
        {"name": "Murkwell Surgeon", "combatDamageToSelfExilesLibrary": true}
        """);

    private static CardDefinition OrielVeilOfDawn() => Make("Oriel, Veil of Dawn", "Legendary Creature — Angel", "{3}{W}{W}{U}", "5/5", "Flying, vigilance\nWhenever Oriel attacks or blocks, you may attach to it any number of Auras on the battlefield and you may put onto the battlefield attached to it any number of Aura cards that could enchant it from your graveyard and/or hand.", """
        {"name": "Oriel, Veil of Dawn", "abilities": [{"trigger": "attacksOrBlocks", "effects": [{"gatherAuras": "self"}], "text": "Whenever Oriel attacks or blocks, you may attach to it any number of Auras on the battlefield and you may put onto the battlefield attached to it any number of Aura cards that could enchant it from your graveyard and/or hand."}]}
        """, null, "Flying", "Vigilance");

    private static CardDefinition GraceVeil() => Make("Grace Veil", "Enchantment — Aura", "{1}", null, "Enchant creature\nEnchanted creature gets +1/+1.", """
        {"abilities": [{"static": {"affects": "enchanted", "pump": [1, 1]}, "text": "Enchanted creature gets +1/+1."}]}
        """);

    private static CardDefinition LedgerOfAshes() => Make("Ledger of Ashes", "Enchantment", "{3}{B}{B}", null, "At the beginning of your upkeep, put a despair counter on this enchantment, then each player exiles X permanents they control and/or cards from their hand, where X is the number of despair counters on this enchantment.", """
        {"abilities": [{"trigger": "upkeep", "effects": [{"counters": 1, "what": "self", "kind": "despair"}, {"eachPlayerExilesPermanentsOrHand": {"counters": "despair"}}], "text": "At the beginning of your upkeep, put a despair counter on this enchantment, then each player exiles X permanents they control and/or cards from their hand, where X is the number of despair counters on this enchantment."}]}
        """);

    private static CardDefinition PlainRelic() => Make("Plain Relic", "Artifact", "{1}", null, "", null);

    private static CardDefinition RiteOfCinders() => Make("Rite of Cinders", "Sorcery", "{1}", null, "Choose an order for artifacts, creatures, and lands. Each player sacrifices one permanent of their choice of the first type, sacrifices two of their choice of the second type, then sacrifices three of their choice of the third type.", """
        {"name": "Rite of Cinders", "spell": {"effects": [{"sacrificeTypesInChosenOrder": ["artifact", "creature", "land"]}], "text": "Choose an order for artifacts, creatures, and lands. Each player sacrifices one permanent of their choice of the first type, sacrifices two of their choice of the second type, then sacrifices three of their choice of the third type."}}
        """);

    private static CardDefinition TyrantOfVexation() => Make("Tyrant of Vexation", "Creature — Elemental", "{1}", "7/7", "When this creature enters, target opponent chooses a permanent they control at random and sacrifices it. If a nonland permanent is sacrificed this way, repeat this process.", """
        {"name": "Tyrant of Vexation", "abilities": [{"trigger": "enters", "targets": ["opponent"], "effects": [{"sacrificeAtRandomUntilLand": "target"}], "text": "When this creature enters, target opponent chooses a permanent they control at random and sacrifices it. If a nonland permanent is sacrificed this way, repeat this process."}]}
        """);

    private static CardDefinition GrimNotice() => Make("Grim Notice", "Sorcery", "{1}", null, "Draw a card.", """
        {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
        """);

    private static CardDefinition FeralTide() => Make("Feral Tide", "Sorcery", "{1}", null, "Exile the top card of your library. If it's a permanent card, you may put it onto the battlefield. If you do, repeat this process.", """
        {"name": "Feral Tide", "spell": {"effects": [{"exileTopPutPermanentRepeat": true}], "text": "Exile the top card of your library. If it's a permanent card, you may put it onto the battlefield. If you do, repeat this process."}}
        """);

    private static CardDefinition HaloHerald() => Make("Halo Herald", "Creature — Angel", "{1}{W}{W}{W}", "3/3", "Flying\nOther nonblack creatures you control get +1/+1.\nPlayers can't pay life or sacrifice creatures to cast spells or activate abilities.", """
        {"name": "Halo Herald", "rules": ["NoLifeOrCreatureSacrificeForCosts"], "abilities": [{"static": {"affects": "creatures:you", "other": true, "filter": {"notColors": ["B"]}, "pump": [1, 1]}, "text": "Other nonblack creatures you control get +1/+1."}]}
        """, null, "Flying");

    /// <summary>A creature with a "Pay 2 life" ability and a "Sacrifice a creature" ability, each of which puts a counter on it.</summary>
    private static CardDefinition LifeboundMender() => Make("Lifebound Mender", "Creature — Spirit", "{1}", "2/2", "Pay 2 life: Put a +1/+1 counter on this creature.\nSacrifice a creature: Put a +1/+1 counter on this creature.", """
        {"abilities": [{"cost": "life:2", "effects": [{"counters": 1, "what": "self"}], "text": "Pay 2 life: Put a +1/+1 counter on this creature."},{"cost": "sacrifice:creature", "effects": [{"counters": 1, "what": "self"}], "text": "Sacrifice a creature: Put a +1/+1 counter on this creature."}]}
        """);

    private static CardDefinition PyreVerdict() => Make("Pyre Verdict", "Sorcery", "{2}{R}{R}{R}", null, "As an additional cost to cast this spell, tap any number of untapped creatures you control.\nPyre Verdict deals damage to any target equal to three times the number of creatures tapped this way.", """
        {"name": "Pyre Verdict", "additionalTapAny": {"types": ["creature"]}, "tapAnyNoReduction": true, "spell": {"targets": ["any"], "effects": [{"damage": {"quantity": "tappedForCost", "times": 3}, "to": "target"}], "text": "Pyre Verdict deals damage to any target equal to three times the number of creatures tapped this way."}}
        """);

    private static CardDefinition MirrorCovenant() => Make("Mirror Covenant", "Enchantment — Aura", "{1}", null, "Enchant creature\nWhen this Aura enters attached to a creature, each other nontoken creature you control becomes a copy of that creature.\nNontoken creatures you control enter as a copy of enchanted creature.", """
        {"name": "Mirror Covenant", "nontokenCreaturesEnterAsEnchanted": true, "abilities": [{"trigger": "enters", "effects": [{"becomeCopy": {"each": {"types": ["creature"], "controller": "you", "token": false, "notAttachedToSource": true}}, "target": "attached", "lasting": true}], "text": "When this Aura enters attached to a creature, each other nontoken creature you control becomes a copy of that creature."}]}
        """);

    private static CardDefinition WardingRecall() => Make("Warding Recall", "Instant", "{X}{R}", null, "Prevent the next X damage that would be dealt to you and/or permanents you control this turn. If damage is prevented this way, Warding Recall deals that much damage to any target.", """
        {"name": "Warding Recall", "spell": {"targets": ["any"], "effects": [{"preventDamage": true, "to": "you", "toYourPermanents": true, "next": "X", "immediately": true, "whenPrevented": [{"damage": "triggerAmount", "to": "target"}], "whenPreventedText": "If damage is prevented this way, Warding Recall deals that much damage to any target."}], "text": "Prevent the next X damage that would be dealt to you and/or permanents you control this turn. If damage is prevented this way, Warding Recall deals that much damage to any target."}}
        """);

    private static CardDefinition DreadVeil() => Make("Dread Veil", "Instant", "{1}", null, "Prevent all combat damage that would be dealt by creatures other than target creature this turn.", """
        {"name": "Dread Veil", "spell": {"targets": ["creature"], "effects": [{"preventDamage": true, "combatOnly": true, "sources": {"controller": "any", "types": ["creature"]}, "exceptTarget": true}], "text": "Prevent all combat damage that would be dealt by creatures other than target creature this turn."}}
        """);

    private static CardDefinition SlyRebuff() => Make("Sly Rebuff", "Instant", "{1}", null, "Counter target spell that targets a player.", """
        {"name": "Sly Rebuff", "spell": {"targets": [{"kind": "spell", "controller": "any", "filter": {"targetsAPlayer": true}, "text": "target spell that targets a player"}], "effects": [{"counter": "target"}], "text": "Counter target spell that targets a player."}}
        """);

    private static CardDefinition TwiceDenied() => Make("Twice Denied", "Instant", "{1}{R}", null, "Counter target spell that's the second spell cast this turn.", """
        {"name": "Twice Denied", "spell": {"targets": [{"kind": "spell", "controller": "any", "filter": {"spellNumberOfTurn": 2}, "text": "target spell that's the second spell cast this turn"}], "effects": [{"counter": "target"}], "text": "Counter target spell that's the second spell cast this turn."}}
        """);

    private static CardDefinition HuntersWager() => Make("Hunter's Wager", "Enchantment — Aura", "{B}", null, "Enchant creature\nEnchanted creature gets +2/+1.\nEnchanted creature has intimidate as long as its controller controls no other creatures. (It can't be blocked except by artifact creatures and/or creatures that share a color with it.)", """
        {"name": "Hunter's Wager", "abilities": [{"static": {"affects": "enchanted", "pump": [2, 1]}, "text": "Enchanted creature gets +2/+1."}, {"static": {"affects": "enchanted", "pump": [0, 0], "keywords": ["Intimidate"], "while": {"attachedIs": {"onlyCreatureOfItsController": true}}}, "text": "Enchanted creature has intimidate as long as its controller controls no other creatures."}]}
        """);

    private static CardDefinition RidersOfStoneford() => Make("Riders of Stoneford", "Creature — Human Knight", "{1}", "3/3", "Vigilance\nAs this creature enters, choose a creature type.\nHuman creatures you control have protection from creatures of the chosen type.", """
        {"name": "Riders of Stoneford", "chooseOnEnter": "creatureType", "abilities": [{"static": {"affects": "creatures:you", "filter": {"subtype": "Human"}, "protectionFromCreaturesOfChosenType": true}, "text": "Human creatures you control have protection from creatures of the chosen type."}]}
        """, null, "Vigilance");

    private static CardDefinition StasisChain() => Make("Stasis Chain", "Enchantment — Aura", "{1}", null, "Enchant creature\nEnchanted creature doesn't untap during its controller's untap step.\nWhen enchanted creature becomes the target of a spell, sacrifice this Aura.", """
        {"name": "Stasis Chain", "abilities": [{"static": {"affects": "enchanted", "pump": [0, 0], "keywords": ["Doesn't untap"]}, "text": "Enchanted creature doesn't untap during its controller's untap step."}, {"trigger": "attachedBecomesTargetOfSpell", "effects": [{"sacrificeIt": "self"}], "text": "When enchanted creature becomes the target of a spell, sacrifice this Aura."}]}
        """);

    private static CardDefinition TwinSurge() => Make("Twin Surge", "Instant", "{1}", null, "Target creature gets +2/+2 until end of turn. If it's paired with a creature, that creature also gets +2/+2 until end of turn.", """
        {"name": "Twin Surge", "spell": {"targets": ["creature"], "effects": [{"pump": [2, 2], "what": "target"}, {"pump": [2, 2], "what": "pairedWithTarget"}], "text": "Target creature gets +2/+2 until end of turn. If it's paired with a creature, that creature also gets +2/+2 until end of turn."}}
        """);

    private static CardDefinition GnarledStalwart() => Make("Gnarled Stalwart", "Creature — Treefolk", "{3}{G}", "5/5", "This creature can't attack or block unless it's paired with a creature with soulbond.", """
        {"name": "Gnarled Stalwart", "abilities": [{"static": {"affects": "self", "pump": [0, 0], "keywords": ["Can't attack", "Can't block"], "while": {"not": "pairedWithSoulbond"}}, "text": "This creature can't attack or block unless it's paired with a creature with soulbond."}]}
        """);

    private static CardDefinition TetheredAlly() => Make("Tethered Ally", "Creature — Human Wizard", "{1}", "2/2", "Soulbond", null, null, "Soulbond");

    private static CardDefinition EmberJab() => Make("Ember Jab", "Instant", "{R}", null, "Deal 2 damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": 2, "to": "target"}], "text": "Deal 2 damage to target player."}}
        """);

    private static CardDefinition EmberBolt() => Make("Ember Bolt", "Instant", "{R}", null, "Deal 1 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 1, "to": "target"}], "text": "Deal 1 damage to target creature."}}
        """);

    private static CardDefinition Stinger() => Make("Stinger", "Creature — Insect", "{1}", "1/1", "{1}: Stinger deals 1 damage to target creature.", """
        {"abilities": [{"cost": "{1}", "targets": ["creature"], "effects": [{"damage": 1, "to": "target"}], "text": "{1}: Stinger deals 1 damage to target creature."}]}
        """);

    private static CardDefinition HumanBear() => Make("Human Bear", "Creature — Human", "{1}", "2/2", "", null);

    private static CardDefinition GoblinBear() => Make("Goblin Bear", "Creature — Goblin", "{1}", "2/2", "", null);

    /// <summary>"Gather": the attacking creature takes the Aura from another creature and the Auras from the graveyard and the hand, all of which enchant it.</summary>
    [Fact]
    public async Task AttackingCreatureGathersAurasFromTheBattlefieldGraveyardAndHand()
    {
        var duel = new Duel();
        var oriel = duel.Add(Duel.P0, OrielVeilOfDawn());
        var other = duel.Add(Duel.P0, Bear());
        var onField = duel.Game.SetupPermanent(Duel.P0, GraceVeil(), other);
        var fromGraveyard = PutInGraveyard(duel, Duel.P0, GraceVeil());
        var fromHand = duel.InHand(Duel.P0, GraceVeil());
        // The seat takes every Aura offered.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(oriel) ? new[] { new AttackDeclaration(oriel, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(oriel, duel.Card(onField).AttachedTo);
        Assert.Equal(oriel, duel.Card(fromGraveyard).AttachedTo);
        Assert.Equal(oriel, duel.Card(fromHand).AttachedTo);
    }

    /// <summary>"Damage that would be dealt by this creature can't be prevented." and "power and toughness are each equal to half the highest life total among your
    /// opponents, rounded up": at 20 life the creature is 10/10, and its damage kills a blocker whose ability prevents the combat damage dealt to it.</summary>
    [Fact]
    public async Task ACreatureWhoseDamageCantBePreventedKillsItsPreventingBlocker()
    {
        var duel = new Duel();
        var giant = duel.Add(Duel.P0, VelmoraGaunt());
        var blocker = duel.Add(Duel.P1, BulwarkGolem());
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(giant) ? new[] { new AttackDeclaration(giant, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(blocker, giant) };

        await duel.RunUntilTurn();

        Assert.Equal((10, Zone.Graveyard), (duel.Card(giant).Power, duel.Card(blocker).Zone));
    }

    /// <summary>"If combat damage would be dealt to this creature, prevent that damage and exile that many cards from the top of your library.": a 3/3 is blocked by
    /// the creature, which survives, and its controller exiles three cards from the library.</summary>
    [Fact]
    public async Task CombatDamageToTheCreatureExilesThatManyCardsFromTheLibrary()
    {
        var duel = new Duel();
        var attacker = duel.Add(Duel.P0, Bear("Plain Bear", "3/3"));
        var surgeon = duel.Add(Duel.P1, MurkwellSurgeon());
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(surgeon, attacker) };

        await duel.RunUntilTurn();

        var defender = duel.Game.State.GetPlayer(Duel.P1);
        Assert.Equal((Zone.Battlefield, 3, 17), (duel.Card(surgeon).Zone, defender.Exile.Count, defender.Library.Count));
    }

    /// <summary>"At the beginning of your upkeep, put a despair counter on this enchantment, then each player exiles X permanents they control and/or cards from their
    /// hand": after the first upkeep, the owner has exiled a Bear from the battlefield, and the opponent a card from hand.</summary>
    [Fact]
    public async Task EachPlayerExilesOnePermanentOrCardFromHandAfterTheUpkeep()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, LedgerOfAshes());
        var bear = duel.Add(Duel.P0, Bear());
        var held = duel.InHand(Duel.P1, Bear("Spare Bear"));
        // The owner chooses the Bear among its permanents (the Ledger is the other choice).
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => duel.Card(c.Id).Name == "Plain Bear").Take(request.Max).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Exile, Zone.Exile), (duel.Card(bear).Zone, duel.Card(held).Zone));
        Assert.Equal((1, 1), (duel.Game.State.GetPlayer(Duel.P0).Exile.Count, duel.Game.State.GetPlayer(Duel.P1).Exile.Count));
    }

    /// <summary>"Choose an order for artifacts, creatures, and lands. Each player sacrifices one permanent of their choice of the first type, sacrifices two of their
    /// choice of the second type, then sacrifices three of their choice of the third type.": with the first order offered, each player sacrifices an artifact, two
    /// creatures and three lands.</summary>
    [Fact]
    public async Task EachPlayerSacrificesInTheChosenOrderOfTypes()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        duel.Add(Duel.P0, PlainRelic());
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P1, PlainRelic());
        duel.Add(Duel.P1, Bear());
        duel.Add(Duel.P1, Bear());
        for (int i = 0; i < 3; i++) duel.Add(Duel.P1, GenericCards.Forest);
        var spell = duel.InHand(Duel.P0, RiteOfCinders());
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((1, 2, 3), (InGraveyard(duel, Duel.P0, "Plain Relic"), InGraveyard(duel, Duel.P0, "Plain Bear"), InGraveyard(duel, Duel.P0, "Mountain")));
        Assert.Equal((1, 2, 3), (InGraveyard(duel, Duel.P1, "Plain Relic"), InGraveyard(duel, Duel.P1, "Plain Bear"), InGraveyard(duel, Duel.P1, "Forest")));
    }

    /// <summary>"Target opponent chooses a permanent they control at random and sacrifices it. If a nonland permanent is sacrificed this way, repeat this process.":
    /// with two Forests and two Bears, the opponent sacrifices until one Forest goes, and the other Forest stays.</summary>
    [Fact]
    public async Task TheOpponentSacrificesAtRandomUntilALandGoes()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var tyrant = duel.InHand(Duel.P0, TyrantOfVexation());
        for (int i = 0; i < 2; i++) duel.Add(Duel.P1, GenericCards.Forest);
        for (int i = 0; i < 2; i++) duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Act = Steps(Cast(tyrant));

        await duel.RunUntilTurn();

        Assert.Equal((1, 1), (InGraveyard(duel, Duel.P1, "Forest"), Named(duel, Duel.P1, "Forest")));
    }

    /// <summary>"Exile the top card of your library. If it's a permanent card, you may put it onto the battlefield. If you do, repeat this process.": two permanents on
    /// top enter the battlefield, and the sorcery under them is exiled, which stops the process.</summary>
    [Fact]
    public async Task ExileTheTopCardsOntoTheBattlefieldUntilASorceryIsExiled()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, FeralTide());
        // The top of the library, in order: permanent, permanent, sorcery.
        var top = new[] { duel.InHand(Duel.P0, Bear()), duel.InHand(Duel.P0, Bear()), duel.InHand(Duel.P0, GrimNotice()) };
        var steps = Steps(Cast(spell));
        var arranged = false;
        duel.Attacker.Act = (view, legal) =>
        {
            if (!arranged)
            {
                // The library is shuffled when the game starts, so the three cards are put on its top now.
                var player = duel.Game.State.GetPlayer(Duel.P0);
                for (int i = top.Length - 1; i >= 0; i--)
                {
                    player.Hand.Remove(top[i]);
                    player.Library.Insert(0, top[i]);
                    duel.Card(top[i]).Zone = Zone.Library;
                }
                arranged = true;
            }
            return steps(view, legal);
        };

        await duel.RunUntilTurn();

        Assert.Equal((2, Zone.Exile), (Named(duel, Duel.P0, "Plain Bear"), duel.Card(top[2]).Zone));
    }

    /// <summary>"Players can't pay life or sacrifice creatures to cast spells or activate abilities.": with the rule on the battlefield, the Mender's "Pay 2 life" and
    /// "Sacrifice a creature" abilities are not offered; without it, both are.</summary>
    [Fact]
    public async Task NoPlayerCanPayLifeOrSacrificeCreaturesForCosts()
    {
        Assert.Equal((false, false), await CostAbilitiesOffered(withRule: true));
        Assert.Equal((true, true), await CostAbilitiesOffered(withRule: false));
    }

    /// <summary>Whether the Mender's life-cost ability and its sacrifice ability are offered to player 0, with or without Halo Herald on the battlefield.</summary>
    private static async Task<(bool Life, bool Sacrifice)> CostAbilitiesOffered(bool withRule)
    {
        var duel = new Duel();
        var mender = duel.Add(Duel.P0, LifeboundMender());
        duel.Add(Duel.P0, Bear());
        if (withRule) duel.Add(Duel.P0, HaloHerald());
        var offered = new List<int>();
        duel.Attacker.Act = (_, legal) =>
        {
            offered.AddRange(legal.OfType<ActivateAbility>().Where(a => a.Source == mender).Select(a => a.Index));
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (offered.Contains(0), offered.Contains(1));
    }

    /// <summary>"Tap any number of untapped creatures you control" and "three times the number of creatures tapped this way": three tapped creatures deal 9 to the
    /// opponent, and the five Mountains pay the full cost, so all of them are tapped.</summary>
    [Fact]
    public async Task TappingCreaturesForTheCostDealsThreeTimesThemAndDoesNotReduceTheManaCost()
    {
        var duel = new Duel();
        var lands = Enumerable.Range(0, 5).Select(_ => duel.Add(Duel.P0, GenericCards.Mountain)).ToList();
        var bears = Enumerable.Range(0, 3).Select(_ => duel.Add(Duel.P0, Bear())).ToList();
        var spell = duel.InHand(Duel.P0, PyreVerdict());
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((11, true, true), (Life(duel, Duel.P1), bears.All(b => duel.Card(b).Tapped), lands.All(l => duel.Card(l).Tapped)));
    }

    /// <summary>"When this Aura enters attached to a creature, each other nontoken creature you control becomes a copy of that creature." and "Nontoken creatures you
    /// control enter as a copy of enchanted creature.": the other Bear becomes a copy of the enchanted one, and a creature cast later enters as a copy too.</summary>
    [Fact]
    public async Task NontokenCreaturesBecomeCopiesOfTheEnchantedCreature()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var guard = duel.Add(Duel.P0, Bear("Guard Bear", "3/3"));
        var plain = duel.Add(Duel.P0, Bear());
        var aura = duel.InHand(Duel.P0, MirrorCovenant());
        var later = duel.InHand(Duel.P0, Bear("Spare Bear"));
        duel.Attacker.Targets = Pick(guard);
        duel.Attacker.Act = Steps(Cast(aura), Cast(later));

        await duel.RunUntilTurn();

        Assert.Equal(("Guard Bear", 3), (duel.Card(plain).Name, duel.Card(plain).Power));
        Assert.Equal(("Guard Bear", 3), (duel.Card(later).Name, duel.Card(later).Power));
    }

    /// <summary>"Prevent the next X damage that would be dealt to you and/or permanents you control this turn. If damage is prevented this way, Warding Recall deals that
    /// much damage to any target.": the blocker's 3 damage to the attacker is prevented, and 3 goes to the blocker instead, so the attacker survives and the blocker dies.</summary>
    [Fact]
    public async Task DamageToYourPermanentIsPreventedAndDealtToTheTarget()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var bear = duel.Add(Duel.P0, Bear());
        var guard = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        var spell = duel.InHand(Duel.P0, WardingRecall());
        var blocked = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) =>
        {
            blocked = true;
            return new[] { new BlockDeclaration(guard, bear) };
        };
        duel.Attacker.Number = (_, _) => 3;
        duel.Attacker.Targets = Pick(guard);
        // The spell is cast once the block is declared, before combat damage.
        duel.Attacker.Act = (view, legal) => blocked ? steps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Battlefield), (duel.Card(guard).Zone, duel.Card(bear).Zone));
    }

    /// <summary>"Prevent all combat damage that would be dealt by creatures other than target creature this turn.": of two attackers only the target's combat damage
    /// is dealt, so the opponent takes 2, not 4.</summary>
    [Fact]
    public async Task OnlyTheTargetCreaturesCombatDamageIsDealt()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var target = duel.Add(Duel.P0, Bear("Plain One"));
        var other = duel.Add(Duel.P0, Bear("Plain Two"));
        var spell = duel.InHand(Duel.P0, DreadVeil());
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) => new[] { target, other }.Where(possible.Contains).Select(a => new AttackDeclaration(a, defenders[0])).ToList();

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"Counter target spell that targets a player": a spell aimed at a player can be countered, and one aimed at a creature can't be, so the counter is
    /// offered in the first game only.</summary>
    [Fact]
    public async Task ACounterOfASpellThatTargetsAPlayerIsOfferedOnlyForThoseSpells()
    {
        Assert.Equal((true, false), (await SlyRebuffOffered(atPlayer: true), await SlyRebuffOffered(atPlayer: false)));
    }

    /// <summary>Whether Sly Rebuff is offered to player 1 against a spell that player 0 casts at a player or at a creature.</summary>
    private static async Task<bool> SlyRebuffOffered(bool atPlayer)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, atPlayer ? EmberJab() : EmberBolt());
        var rebuff = duel.InHand(Duel.P1, SlyRebuff());
        var offered = false;
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => atPlayer ? t.Player == Duel.P1 : t.Card == bear).Take(1).ToList();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.Act = (_, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == rebuff);
            return Cast(rebuff)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Counter target spell that's the second spell cast this turn.": the first spell resolves, and the second is countered, so the caster draws only the
    /// card of the first.</summary>
    [Fact]
    public async Task OnlyTheSecondSpellOfTheTurnIsCountered()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        duel.Lands(Duel.P1, 2);
        var first = duel.InHand(Duel.P0, GrimNotice());
        var second = duel.InHand(Duel.P0, GrimNotice());
        var guess = duel.InHand(Duel.P1, TwiceDenied());
        // The second spell is cast once the first has resolved.
        duel.Attacker.Act = (_, legal) => (duel.Card(first).Zone == Zone.Hand ? Cast(first)(legal) : Cast(second)(legal)) ?? PassPriority.Instance;
        duel.Defender.Act = (_, legal) => duel.Card(second).Zone == Zone.Stack ? Cast(guess)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        duel.Defender.Targets = Pick(second);

        await duel.RunUntilTurn();

        Assert.Equal((1, Zone.Graveyard, Zone.Graveyard), (HandSize(duel, Duel.P0), duel.Card(second).Zone, duel.Card(guess).Zone));
    }

    /// <summary>"Enchanted creature has intimidate as long as its controller controls no other creatures.": the Aura gives intimidate to a creature that is alone, and
    /// the keyword is gone once its controller controls a second creature.</summary>
    [Fact]
    public async Task IntimidateIsOnlyWhileTheCreatureIsTheOnlyOne()
    {
        Assert.Equal((true, false), (await IntimidateOnBear(secondCreature: false), await IntimidateOnBear(secondCreature: true)));
    }

    /// <summary>Whether the Bear enchanted by the Aura has intimidate, with or without a second creature of its controller on the battlefield.</summary>
    private static async Task<bool> IntimidateOnBear(bool secondCreature)
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear());
        duel.Game.SetupPermanent(Duel.P0, HuntersWager(), bear);
        if (secondCreature) duel.Add(Duel.P0, Bear("Spare Bear"));

        await duel.RunUntilTurn();

        return duel.Card(bear).Has(Keyword.Intimidate);
    }

    /// <summary>"As this creature enters, choose a creature type." and "Human creatures you control have protection from creatures of the chosen type.": the chosen
    /// type is Goblin, so a Goblin can't block the Human Bear, which deals its damage to the player; without the Knight the Goblin blocks it.</summary>
    [Fact]
    public async Task HumanCreaturesCantBeBlockedByCreaturesOfTheChosenType()
    {
        Assert.Equal((18, 20), (await LifeAfterTheHumanAttacks(withKnight: true), await LifeAfterTheHumanAttacks(withKnight: false)));
    }

    /// <summary>The life of the defending player after the Human Bear attacks into a Goblin that blocks whenever it may.</summary>
    private static async Task<int> LifeAfterTheHumanAttacks(bool withKnight)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var human = duel.Add(Duel.P0, HumanBear());
        var goblin = duel.Add(Duel.P1, GoblinBear());
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Goblin");
        if (withKnight) duel.Attacker.Act = Steps(Cast(duel.InHand(Duel.P0, RidersOfStoneford())));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(human) ? new[] { new AttackDeclaration(human, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(goblin, human) };

        await duel.RunUntilTurn();

        return Life(duel, Duel.P1);
    }

    /// <summary>"When enchanted creature becomes the target of a spell, sacrifice this Aura.": a spell aimed at the enchanted Bear sacrifices the Aura, and an ability
    /// aimed at it does not.</summary>
    [Fact]
    public async Task ASpellTargetingTheEnchantedCreatureSacrificesTheAuraButAnAbilityDoesNot()
    {
        Assert.Equal((Zone.Graveyard, Zone.Battlefield), (await StasisChainZone(bySpell: true), await StasisChainZone(bySpell: false)));
    }

    /// <summary>The zone of the Stasis Chain on the Bear after the Bear is targeted by a spell (Ember Bolt) or by an ability (Stinger).</summary>
    private static async Task<Zone> StasisChainZone(bool bySpell)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        var chain = duel.Game.SetupPermanent(Duel.P0, StasisChain(), bear);
        duel.Attacker.Targets = Pick(bear);
        if (bySpell)
        {
            var spell = duel.InHand(Duel.P0, EmberBolt());
            duel.Attacker.Act = Steps(Cast(spell));
        }
        else
        {
            var stinger = duel.Add(Duel.P0, Stinger());
            duel.Attacker.Act = Steps(Ability(stinger, 0));
        }

        await duel.RunUntilTurn();

        return duel.Card(chain).Zone;
    }

    /// <summary>"Target creature gets +2/+2 until end of turn. If it's paired with a creature, that creature also gets +2/+2 until end of turn.": the paired creature of
    /// the target, a Tethered Ally paired with a Bear, is pumped as well, so both are 4/4 when the spell resolves.</summary>
    [Fact]
    public async Task TheCreaturePairedWithTheTargetAlsoGetsThePump()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P0, Bear());
        var ally = duel.InHand(Duel.P0, TetheredAlly());
        var spell = duel.InHand(Duel.P0, TwinSurge());
        duel.Attacker.Targets = Pick(ally);
        // The ally pairs with the Bear: the seat chooses the creature it pairs with.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        // The spell waits until the ally has resolved and is on the battlefield, so it can be targeted.
        duel.Attacker.Act = (_, legal) => (duel.Card(ally).Zone == Zone.Battlefield && duel.Game.State.Stack.Count == 0 ? Cast(spell)(legal) : Cast(ally)(legal)) ?? PassPriority.Instance;
        var during = (0, 0);
        duel.Game.EventRaised += e => { if (e is SpellResolved { Card: var resolved } && resolved == spell) during = (duel.Card(ally).Power, duel.Card(bear).Power); };

        await duel.RunUntilTurn();

        Assert.Equal((4, 4), during);
    }

    /// <summary>"This creature can't attack or block unless it's paired with a creature with soulbond.": alone, the creature isn't offered as an attacker and no damage
    /// is dealt; paired with a Tethered Ally (Soulbond), it attacks for 5.</summary>
    [Fact]
    public async Task ACreatureNeedingAPairedSoulboundCreatureCantAttackAlone()
    {
        Assert.Equal((20, 15), (await StalwartLifeAfterAttack(paired: false), await StalwartLifeAfterAttack(paired: true)));
    }

    /// <summary>The life of the defending player after a Gnarled Stalwart attacks, paired with a soulbond creature or alone.</summary>
    private static async Task<int> StalwartLifeAfterAttack(bool paired)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var stalwart = duel.Add(Duel.P0, GnarledStalwart());
        if (paired)
        {
            var ally = duel.InHand(Duel.P0, TetheredAlly());
            // The ally pairs with the creature that needs it.
            duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
            duel.Attacker.Act = Steps(Cast(ally));
        }
        duel.Attacker.Attack = (_, _, defenders) => new[] { new AttackDeclaration(stalwart, defenders[0]) };

        await duel.RunUntilTurn();

        return Life(duel, Duel.P1);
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
