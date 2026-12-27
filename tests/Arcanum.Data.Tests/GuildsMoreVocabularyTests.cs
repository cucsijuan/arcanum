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
/// Vocabulary for a sorcery that shuffles itself and graveyard cards away from one graveyard, an instant that searches for creatures and keeps one at random, a split
/// card whose halves gain control of a permanent or make each player sacrifice, a batch of enchantment and planeswalker abilities, equipment that copies an ability,
/// an Evolve creature whose counters spread to its friends, and a spell that deals damage to every creature and player at once. Cards are invented and built from
/// JSON scripts, and played in a small two-player game.
/// </summary>
public class GuildsMoreVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"guilds-more-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
            ["power"] = pt?.Split('/')[0], ["toughness"] = pt?.Split('/')[1], ["keywords"] = keywords,
            ["colors"] = colors ?? new[] { "W", "U", "B", "R", "G" }.Where(c => cost?.Contains(c) == true).ToArray(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = script is null ? null : CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A planeswalker with a loyalty value, built the same way as <see cref="Make"/>.</summary>
    private static CardDefinition MakeWalker(string name, string cost, string loyalty, string text, string script)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"guilds-more-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = "Legendary Planeswalker — Oracle",
            ["oracle_text"] = text, ["loyalty"] = loyalty, ["colors"] = new[] { "B", "G" },
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    /// <summary>A split card: two halves, each a sorcery, built from a split script with one half per entry.</summary>
    private static CardDefinition MakeSplit(string script)
    {
        var faces = new[]
        {
            new Dictionary<string, object?> { ["name"] = "Dawn Tithe", ["mana_cost"] = "{1}{U}{R}", ["type_line"] = "Sorcery", ["oracle_text"] = "Gain control of target permanent until end of turn. Untap it. It gains haste until end of turn." },
            new Dictionary<string, object?> { ["name"] = "Dusk Toll", ["mana_cost"] = "{4}{R}{W}", ["type_line"] = "Sorcery", ["oracle_text"] = "Each player sacrifices an artifact, a creature, an enchantment, a land, and a planeswalker of their choice." },
        };
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"guilds-more-vocabulary-{_next++}", ["name"] = "Dawn Tithe // Dusk Toll", ["layout"] = "split", ["mana_cost"] = "{1}{U}{R} // {4}{R}{W}", ["type_line"] = "Sorcery // Sorcery",
            ["oracle_text"] = "", ["colors"] = new[] { "U", "R", "W" }, ["card_faces"] = faces,
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Cast(CardId card) => legal => legal.OfType<CastSpell>().FirstOrDefault(a => a.Card == card);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Ability(CardId source, int index) =>
        legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source && a.Index == index);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Activate(CardId source) => legal => legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == source);

    private static Func<IReadOnlyList<PlayerAction>, PlayerAction?> Mana(CardId land) =>
        legal => legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == land);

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

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    private static CardDefinition QuietRite() => Make("Quiet Rite", "Sorcery", "{G}", null, "Shuffle Quiet Rite and up to three target cards from a single graveyard into their owners' libraries.", """
        {"spell": {"targets": [{"kind": "graveyardCard", "controller": "any", "optional": true, "text": "up to one target card from a single graveyard"}, {"kind": "graveyardCard", "controller": "any", "optional": true, "text": "up to one target card from a single graveyard"}, {"kind": "graveyardCard", "controller": "any", "optional": true, "text": "up to one target card from a single graveyard"}], "targetRule": "sameGraveyard", "effects": [{"shuffleSelfAndTargetsIntoLibraries": true}], "text": "Shuffle Quiet Rite and up to three target cards from a single graveyard into their owners' libraries."}}
        """);

    private static CardDefinition HuntLottery() => Make("Hunt Lottery", "Instant", "{R}{G}", null, "Search your library for three creature cards and reveal them. If you reveal three cards with different names, choose one of them at random and put that card into your hand. Shuffle the rest into your library.", """
        {"spell": {"effects": [{"searchRevealRandomToHand": {"types": ["creature"]}, "count": 3}], "text": "Search your library for three creature cards and reveal them. If you reveal three cards with different names, choose one of them at random and put that card into your hand. Shuffle the rest into your library."}}
        """);

    private static CardDefinition QuietRead() => Make("Quiet Read", "Instant", "{1}", null, "Draw a card.", """
        {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
        """);

    /// <summary>The script of the split card: one entry per half, each half's text the line of its own half.</summary>
    private static readonly string DawnTitheScript = """
        {"split": [{"spell": {"targets": ["permanent"], "effects": [{"gainControl": "target", "untilEndOfTurn": true}, {"untap": "target"}, {"pump": [0, 0], "what": "target", "keywords": ["Haste"]}], "text": "Gain control of target permanent until end of turn. Untap it. It gains haste until end of turn."}}, {"spell": {"effects": [{"sacrificeOneOfEach": ["artifact", "creature", "enchantment", "land", "planeswalker"], "who": "everyone"}], "text": "Each player sacrifices an artifact, a creature, an enchantment, a land, and a planeswalker of their choice."}}]}
        """;

    private static CardDefinition SharedLedger() => Make("Shared Ledger", "Enchantment", "{3}{R}{R}", null, "Whenever a player casts a spell from their hand, that player exiles it, then exiles cards from the top of their library until they exile a card that shares a card type with it. That player may cast that card without paying its mana cost. Then they put all cards exiled with this enchantment on the bottom of their library in a random order.", """
        {"abilities": [{"trigger": "anyPlayerCastsSpell", "filter": {"castFromHand": true}, "effects": [{"exileForSharedTypeCastFree": true}], "text": "Whenever a player casts a spell from their hand, that player exiles it, then exiles cards from the top of their library until they exile a card that shares a card type with it. That player may cast that card without paying its mana cost. Then they put all cards exiled with this enchantment on the bottom of their library in a random order."}]}
        """);

    private static CardDefinition TintScroll() => Make("Tint Scroll", "Sorcery", "{U}", null, "Change the text of target permanent by replacing all instances of one color word with another or one basic land type with another until end of turn.\nCipher (Then you may exile this spell card encoded on a creature you control. Whenever that creature deals combat damage to a player, its controller may cast a copy of the encoded card without paying its mana cost.)", """
        {"spell": {"targets": ["permanent"], "effects": [{"changeColorOrLandTypeText": "target"}], "text": "Change the text of target permanent by replacing all instances of one color word with another or one basic land type with another until end of turn."}}
        """);

    private static CardDefinition BullWarden() => Make("Bull Warden", "Creature — Minotaur Soldier", "{5}{R}{W}", "5/5", "At the beginning of each combat, up to one target creature attacks or blocks this combat if able and up to one target creature can't attack or block this combat.", """
        {"abilities": [{"trigger": "eachBeginCombat", "targets": [{"kind": "creature", "controller": "any", "optional": true, "text": "up to one target creature that attacks or blocks this combat if able"}, {"kind": "creature", "controller": "any", "optional": true, "text": "up to one target creature that can't attack or block this combat"}], "effects": [{"attacksThisCombat": "target"}, {"blocksThisCombat": "target"}, {"cantAttackThisCombat": "target2"}, {"cantBlockThisCombat": "target2"}], "text": "At the beginning of each combat, up to one target creature attacks or blocks this combat if able and up to one target creature can't attack or block this combat."}]}
        """);

    private static CardDefinition DreadCommand() => Make("Dread Command", "Sorcery", "{3}{R}", null, "Target creature an opponent controls blocks this turn if able. Untap that creature. Other creatures that player controls can't block this turn.", """
        {"spell": {"targets": [{"kind": "creature", "controller": "opponent", "text": "target creature an opponent controls"}], "effects": [{"pump": [0, 0], "what": "target", "keywords": ["Blocks each combat if able"]}, {"untap": "target"}, {"cantBlockThisTurn": {"types": ["creature"]}, "otherThanTarget": true, "controlledByTargetController": true}], "text": "Target creature an opponent controls blocks this turn if able. Untap that creature. Other creatures that player controls can't block this turn."}}
        """);

    private static CardDefinition IronSentinel() => Make("Iron Sentinel", "Artifact Creature — Construct", "{3}", "2/1", "Prevent all combat damage that would be dealt to this creature by creatures blocking it.", """
        {"preventsCombatDamageToSelfFrom": {"controller": "any", "types": ["creature"], "blockingSource": true}}
        """);

    private static CardDefinition GloomWarden() => Make("Gloom Warden", "Legendary Creature — Troll Warrior", "{1}{B}{G}", "2/2", "Each creature card in your graveyard has scavenge. The scavenge cost is equal to its mana cost. (Exile a creature card from your graveyard and pay its mana cost: Put a number of +1/+1 counters equal to that card's power on target creature. Scavenge only as a sorcery.)\nSacrifice another creature: Regenerate Gloom Warden.", """
        {"graveyardCardsHaveScavenge": {"types": ["creature"]}, "abilities": [{"cost": "sacrifice:creature", "effects": [{"regenerate": "self"}], "text": "Sacrifice another creature: Regenerate Gloom Warden."}]}
        """);

    private static CardDefinition HoardCharm() => Make("Hoard Charm", "Enchantment — Aura", "{3}{W}{U}", null, "Enchant creature\nEnchanted creature gets +1/+1 for each card in its controller's hand.\nAt the beginning of the draw step of enchanted creature's controller, that player draws an additional card.", """
        {"abilities": [{"static": {"affects": "enchanted", "pump": ["affectedHandSize", "affectedHandSize"]}, "text": "Enchanted creature gets +1/+1 for each card in its controller's hand."}, {"trigger": "enchantedControllersDrawStep", "effects": [{"draw": 1, "who": "triggeredPlayer"}], "text": "At the beginning of the draw step of enchanted creature's controller, that player draws an additional card."}]}
        """);

    private static CardDefinition EchoLens() => Make("Echo Lens", "Artifact — Equipment", "{2}", null, "Whenever an ability of equipped creature is activated, if it isn't a mana ability, copy that ability. You may choose new targets for the copy.\nEquip {3}", """
        {"abilities": [{"trigger": "equippedAbilityActivated", "effects": [{"copyTriggeredAbility": true}], "text": "Whenever an ability of equipped creature is activated, if it isn't a mana ability, copy that ability. You may choose new targets for the copy."}]}
        """);

    private static CardDefinition TuneBear() => Make("Tune Bear", "Creature — Bear", "{1}", "2/2", "{1}: Put a +1/+1 counter on this creature.", """
        {"abilities": [{"cost": "{1}", "effects": [{"counters": 1, "what": "self"}], "text": "{1}: Put a +1/+1 counter on this creature."}]}
        """);

    private static CardDefinition RidgeCaptain() => Make("Ridge Captain", "Creature — Minotaur Soldier", "{3}{R}{W}", "5/3", "Whenever an instant or sorcery spell you control deals damage, create two 1/1 red and white Soldier creature tokens with haste.", """
        {"abilities": [{"trigger": "yourSpellDealsDamage", "filter": {"types": ["instant", "sorcery"]}, "effects": [{"tokens": 2, "token": {"name": "Soldier", "types": "Creature — Soldier", "power": 1, "toughness": 1, "colors": ["R", "W"], "keywords": ["Haste"]}}], "text": "Whenever an instant or sorcery spell you control deals damage, create two 1/1 red and white Soldier creature tokens with haste."}]}
        """);

    private static CardDefinition SparkShot() => Make("Spark Shot", "Instant", "{R}", null, "Deal 2 damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": 2, "to": "target"}], "text": "Deal 2 damage to target player."}}
        """);

    private static CardDefinition SableOracle() => MakeWalker("Sable Oracle", "{3}{B}{G}", "5", "+1: Until your next turn, whenever a creature deals combat damage to Sable Oracle, destroy that creature.\n−3: Destroy target nonland permanent.\n−7: Create three 1/1 black Assassin creature tokens with \"Whenever this token deals combat damage to a player, that player loses the game.\"", """
        {"abilities": [{"cost": "+1", "effects": [{"untilYourNextTurnWhenever": {"trigger": "creatureCombatDamageToThis", "effects": [{"destroy": "triggered"}], "text": "Whenever a creature deals combat damage to Sable Oracle, destroy that creature."}}], "text": "+1: Until your next turn, whenever a creature deals combat damage to Sable Oracle, destroy that creature."}, {"cost": "-3", "targets": [{"kind": "permanent", "controller": "any", "filter": {"not": ["land"]}, "text": "target nonland permanent"}], "effects": [{"destroy": "target"}], "text": "−3: Destroy target nonland permanent."}, {"cost": "-7", "effects": [{"tokens": 3, "token": {"name": "Assassin", "types": "Creature — Assassin", "power": 1, "toughness": 1, "colors": ["B"], "abilities": [{"trigger": "combatDamageToPlayer", "effects": [{"loseGame": true, "who": "triggeredPlayer"}], "text": "Whenever this token deals combat damage to a player, that player loses the game."}], "text": "Whenever this token deals combat damage to a player, that player loses the game."}}], "text": "−7: Create three 1/1 black Assassin creature tokens with \"Whenever this token deals combat damage to a player, that player loses the game.\""}]}
        """);

    private static CardDefinition GrowthBeast() => Make("Growth Beast", "Creature — Beast Mutant", "{1}{G}{G}", "3/2", "Evolve (Whenever a creature you control enters, if that creature has greater power or toughness than this creature, put a +1/+1 counter on this creature.)\nWhenever this creature evolves, put a +1/+1 counter on each other creature you control with a +1/+1 counter on it.", """
        {"abilities": [{"trigger": "evolves", "effects": [{"counters": 1, "what": {"each": {"types": ["creature"], "controller": "you", "other": true, "hasCounterKind": "+1/+1"}}}], "text": "Whenever this creature evolves, put a +1/+1 counter on each other creature you control with a +1/+1 counter on it."}]}
        """, null, "Evolve");

    private static CardDefinition GlowDruid() => Make("Glow Druid", "Creature — Human Druid", "{R}{G}", "1/1", "{T}: Add {G}.\nWhenever you tap this creature for mana, it deals 1 damage to each opponent.", """
        {"abilities": [{"trigger": "youTapThisForMana", "effects": [{"damage": 1, "to": "opponents"}], "text": "Whenever you tap this creature for mana, it deals 1 damage to each opponent."}]}
        """);

    private static CardDefinition StonewallAdvisor() => Make("Stonewall Advisor", "Creature — Human Advisor", "{3}{W/U}{W/U}", "3/5", "At the beginning of your upkeep, put a filibuster counter on this creature. Then if this creature has five or more filibuster counters on it, you win the game.\nWhenever a source deals damage to you, remove a filibuster counter from this creature.", """
        {"abilities": [{"trigger": "upkeep", "effects": [{"counters": 1, "what": "self", "kind": "filibuster"}, {"if": {"counters": 5, "kind": "filibuster"}, "then": [{"winGame": true}]}], "text": "At the beginning of your upkeep, put a filibuster counter on this creature. Then if this creature has five or more filibuster counters on it, you win the game."}, {"trigger": "youAreDealtDamage", "effects": [{"removeCounters": 1, "what": "self", "kind": "filibuster"}], "text": "Whenever a source deals damage to you, remove a filibuster counter from this creature."}]}
        """);

    private static CardDefinition RallyStandard() => Make("Rally Standard", "Enchantment", "{3}{R}{W}", null, "At the beginning of your upkeep, put a muster counter on this enchantment. Then create a 1/1 red and white Soldier creature token with haste for each muster counter on this enchantment.", """
        {"abilities": [{"trigger": "upkeep", "effects": [{"counters": 1, "what": "self", "kind": "muster"}, {"tokens": {"counters": "muster"}, "token": {"name": "Soldier", "types": "Creature — Soldier", "power": 1, "toughness": 1, "colors": ["R", "W"], "keywords": ["Haste"]}}], "text": "At the beginning of your upkeep, put a muster counter on this enchantment. Then create a 1/1 red and white Soldier creature token with haste for each muster counter on this enchantment."}]}
        """);

    private static CardDefinition DebtSeal() => Make("Debt Seal", "Enchantment — Aura", "{1}{W}", null, "Enchant nonland permanent\nAt the beginning of the upkeep of enchanted permanent's controller, that player sacrifices it unless they pay {X}, where X is its mana value.", """
        {"aura": {"kind": "permanent", "filter": {"not": ["land"]}, "text": "nonland permanent"}, "abilities": [{"trigger": "enchantedControllersUpkeep", "effects": [{"playerMayPay": {"manaValue": "triggered"}, "who": "triggeredPlayer", "ifNot": [{"sacrificeIt": "triggered", "by": "triggeredPlayer"}]}], "text": "At the beginning of the upkeep of enchanted permanent's controller, that player sacrifices it unless they pay {X}, where X is its mana value."}]}
        """);

    private static CardDefinition SiphonMutant() => Make("Siphon Mutant", "Creature — Mutant Wizard", "{1}{U}{U}", "0/1", "Evolve (Whenever a creature you control enters, if that creature has greater power or toughness than this creature, put a +1/+1 counter on this creature.)\n{T}, Remove one or more +1/+1 counters from this creature: Gain control of target creature with power less than or equal to the number of +1/+1 counters removed this way.", """
        {"abilities": [{"cost": "{T}, removeCounters:X", "minX": 1, "targets": [{"kind": "creature", "controller": "any", "filter": {"maxPowerFrom": "X"}, "text": "target creature with power less than or equal to the number of +1/+1 counters removed this way"}], "effects": [{"gainControl": "target"}], "text": "{T}, Remove one or more +1/+1 counters from this creature: Gain control of target creature with power less than or equal to the number of +1/+1 counters removed this way."}]}
        """, null, "Evolve");

    private static CardDefinition TwinBoost() => Make("Twin Boost", "Instant", "{1}{G}{W}", null, "Put a +1/+1 counter on target creature.\nPut a +1/+1 counter on target creature.", """
        {"spell": {"targets": ["creature", {"kind": "creature", "word": 2}], "effects": [{"simultaneously": [{"counters": 1, "what": "target"}, {"counters": 1, "what": "target2"}]}]}}
        """);

    private static CardDefinition RollingBlast() => Make("Rolling Blast", "Instant", "{2}{R}", null, "Deal 2 damage to each creature and each player.", """
        {"spell": {"effects": [{"damage": 2, "to": {"each": {"types": ["creature"]}}}, {"damage": 2, "to": "everyone"}], "text": "Deal 2 damage to each creature and each player."}}
        """);

    /// <summary>"Shuffle ~ and up to three target cards from a single graveyard into their owners' libraries.": the spell and the three chosen cards from one graveyard all
    /// go into libraries.</summary>
    [Fact]
    public async Task AShuffleSpellPutsItselfAndThreeGraveyardCardsIntoTheLibraries()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        var cards = Enumerable.Range(0, 3).Select(i => PutInGraveyard(duel, Duel.P1, Bear($"Lost Bear {i}"))).ToList();
        var spell = duel.InHand(Duel.P0, QuietRite());
        duel.Attacker.Targets = Pick(cards[0], cards[1], cards[2]);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.All(cards, id => Assert.Equal(Zone.Library, duel.Card(id).Zone));
        Assert.Equal(Zone.Library, duel.Card(spell).Zone);
    }

    /// <summary>The targets must come from a single graveyard: one card from each player's graveyard is refused, and the spell stays in hand.</summary>
    [Fact]
    public async Task ShuffleTargetsMustAllComeFromOneGraveyard()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        var own = PutInGraveyard(duel, Duel.P0, Bear("Own Bear"));
        var theirs = PutInGraveyard(duel, Duel.P1, Bear("Lost Bear"));
        var spell = duel.InHand(Duel.P0, QuietRite());
        duel.Attacker.Targets = Pick(theirs, own);
        duel.Attacker.Act = Steps(Cast(spell));

        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
        Assert.Equal((Zone.Graveyard, Zone.Graveyard, Zone.Hand), (duel.Card(theirs).Zone, duel.Card(own).Zone, duel.Card(spell).Zone));
    }

    /// <summary>"Search your library for three creature cards and reveal them. If you reveal three cards with different names, choose one of them at random and put that
    /// card into your hand. Shuffle the rest into your library.": three creatures with different names leave one in hand and two in the library.</summary>
    [Fact]
    public async Task ASearchOfThreeDifferentNamesPutsOneCreatureInHand()
    {
        var duel = new Duel(new[] { Bear("Aster Bear"), Bear("Briar Bear"), Bear("Cedar Bear") });
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, GenericCards.Forest);
        // The search lets the player reveal up to three: the seat reveals the most it may.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        var spell = duel.InHand(Duel.P0, HuntLottery());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Single(player.Hand);
        Assert.Contains(duel.Card(player.Hand[0]).Name, new[] { "Aster Bear", "Briar Bear", "Cedar Bear" });
        Assert.Equal(2, player.Library.Count);
    }

    /// <summary>The same search with three creatures of one name: they don't have different names, so nothing goes to hand and all three are shuffled back.</summary>
    [Fact]
    public async Task ASearchOfOneNameFindsNothingForHand()
    {
        var duel = new Duel(Enumerable.Range(0, 3).Select(_ => Bear("Twin Bear")));
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        var spell = duel.InHand(Duel.P0, HuntLottery());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Empty(player.Hand);
        Assert.Equal(3, player.Library.Count);
    }

    /// <summary>The left half, "Gain control of target permanent until end of turn. Untap it. It gains haste until end of turn.": the caster controls and untaps the
    /// tapped Bear during the turn, and it goes back to its controller on the next turn.</summary>
    [Fact]
    public async Task TheFirstHalfGainsControlOfAPermanentUntilEndOfTurn()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Card(bear).Tapped = true;
        var spell = duel.InHand(Duel.P0, MakeSplit(DawnTitheScript));
        duel.Attacker.Targets = Pick(bear);
        PlayerId? controller = null;
        var tapped = true;
        duel.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell && c.Half == 0) is { } cast) return cast;
            // Once the spell has resolved, the Bear is looked at before the turn ends.
            if (controller is null && duel.Card(spell).Zone == Zone.Graveyard) { controller = duel.Card(bear).Controller; tapped = duel.Card(bear).Tapped; }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.Equal(Duel.P0, controller);
        Assert.False(tapped);
        Assert.Equal(Duel.P1, duel.Card(bear).Controller);
    }

    /// <summary>The right half, "Each player sacrifices an artifact, a creature, an enchantment, a land, and a planeswalker of their choice.": each player sacrifices
    /// one creature and one land, so both Bears and the opponent's Forest go to graveyards.</summary>
    [Fact]
    public async Task TheSecondHalfMakesEachPlayerSacrificeOneOfEachType()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 5);
        duel.Add(Duel.P0, GenericCards.Plains);
        var mine = duel.Add(Duel.P0, Bear("Own Bear"));
        var theirs = duel.Add(Duel.P1, Bear("Guard Bear"));
        var land = duel.Add(Duel.P1, GenericCards.Forest);
        var spell = duel.InHand(Duel.P0, MakeSplit(DawnTitheScript));
        duel.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell && c.Half == 1) ?? (PlayerAction)PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, Zone.Graveyard, Zone.Graveyard), (duel.Card(mine).Zone, duel.Card(theirs).Zone, duel.Card(land).Zone));
    }

    /// <summary>"Whenever a player casts a spell from their hand": the cast spell is exiled and the matching card in the library is cast without paying, and the
    /// three creatures that were not a match go back to the library (on the bottom), so the library holds them and the spell.</summary>
    [Fact]
    public async Task ASpellCastFromHandIsExiledAndAMatchingCardIsCastFree()
    {
        var duel = new Duel(new[] { Bear("Ledger Bear"), Bear("Ledger Bear"), Bear("Ledger Bear"), Make("Mirror Note", "Sorcery", "{0}", null, "You gain 1 life.", """
            {"spell": {"effects": [{"gainLife": 1}], "text": "You gain 1 life."}}
            """) });
        duel.Add(Duel.P0, SharedLedger());
        var spell = duel.InHand(Duel.P0, Make("Quiet Read", "Sorcery", "{0}", null, "Draw a card.", """
            {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
            """));
        duel.Attacker.Act = Steps(Cast(spell), legal => legal.OfType<CastSpell>().FirstOrDefault(c => duel.Card(c.Card).Zone == Zone.Exile));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        Assert.Equal(Zone.Library, duel.Card(spell).Zone);
        Assert.Equal(4, player.Library.Count);
        Assert.Single(player.Graveyard.Where(c => duel.Card(c).Name == "Mirror Note"));
    }

    /// <summary>"Change the text of target permanent by replacing all instances of one color word with another or one basic land type with another until end of turn.":
    /// a Mountain's land type word is replaced by the first other basic land type, Plains, until the end of the turn.</summary>
    [Fact]
    public async Task ALandTypeWordOfTargetPermanentIsReplacedUntilEndOfTurn()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        var mountain = duel.Add(Duel.P1, GenericCards.Mountain);
        var spell = duel.InHand(Duel.P0, TintScroll());
        duel.Attacker.Targets = Pick(mountain);
        duel.Attacker.Act = Steps(Cast(spell));

        var during = new List<string>();
        duel.Game.EventRaised += e => { if (e is SpellResolved { Card: var resolved } && resolved == spell) during.AddRange(duel.Card(mountain).Definition.Subtypes.Concat(duel.Card(mountain).Definition.TapForMana.Select(m => m.ToString()))); };

        await duel.RunUntilTurn();

        Assert.Equal(new[] { "Plains", "White" }, during);
        Assert.Equal(new[] { "Mountain" }, duel.Card(mountain).Definition.Subtypes);
        Assert.Empty(duel.Card(mountain).TextChanges);
    }

    /// <summary>The same spell aimed at a creature whose text has no color word or basic land type: nothing is replaced.</summary>
    [Fact]
    public async Task ATargetWithoutAColorOrLandWordIsNotChanged()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Island);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, TintScroll());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Empty(duel.Card(bear).TextChanges);
        Assert.Equal(Zone.Graveyard, duel.Card(spell).Zone);
    }

    /// <summary>"At the beginning of each combat, up to one target creature attacks or blocks this combat if able": the targeted Bear must attack in the turn's combat,
    /// so a declaration of no attacks is refused.</summary>
    [Fact]
    public async Task ACreatureTargetedAtBeginningOfCombatMustAttack()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, BullWarden());
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Targets = Pick(bear, null);

        var error = await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
        Assert.Contains("must attack", error.Message);
    }

    /// <summary>"Up to one target creature can't attack or block this combat": the Bear targeted for that can't block the attacking Bear, so the attack is not
    /// blocked and the defending player takes 2 damage.</summary>
    [Fact]
    public async Task ACreatureTargetedToNotBlockCantBlockThisCombat()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, BullWarden());
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        var guard = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Targets = Pick(null, guard);
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(guard, bear) };

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>"Other creatures that player controls can't block this turn": with two attackers, the target blocks the first and the second, unblocked, deals its
    /// 2 damage.</summary>
    [Fact]
    public async Task TheOtherCreaturesOfThatPlayerCantBlockThisTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var target = duel.Add(Duel.P1, Bear("Guard One"));
        duel.Add(Duel.P1, Bear("Guard Two"));
        var attackers = new[] { duel.Add(Duel.P0, Bear("Plain One")), duel.Add(Duel.P0, Bear("Plain Two")) };
        var spell = duel.InHand(Duel.P0, DreadCommand());
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) => attackers.Where(a => possible.Contains(a)).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(target, attackers[0]) };

        await duel.RunUntilTurn();

        Assert.Equal(18, Life(duel, Duel.P1));
    }

    /// <summary>The same attack with the other creature declared as a blocker too: the declaration is refused, because that creature can't block this turn.</summary>
    [Fact]
    public async Task AnotherCreatureOfThatPlayerCantBeDeclaredAsABlockerThisTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var target = duel.Add(Duel.P1, Bear("Guard One"));
        var other = duel.Add(Duel.P1, Bear("Guard Two"));
        var attackers = new[] { duel.Add(Duel.P0, Bear("Plain One")), duel.Add(Duel.P0, Bear("Plain Two")) };
        var spell = duel.InHand(Duel.P0, DreadCommand());
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) => attackers.Where(a => possible.Contains(a)).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(target, attackers[0]), new BlockDeclaration(other, attackers[1]) };

        var error = await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
        Assert.Contains("can't block", error.Message);
    }

    /// <summary>"Untap that creature": the tapped target is untapped by the spell and, being untapped, must block the attacker if able, so the 2 damage is blocked
    /// and the defending player stays at 20.</summary>
    [Fact]
    public async Task TheTargetIsUntappedAndMustBlockIfAble()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 4);
        var target = duel.Add(Duel.P1, Bear("Guard One"));
        duel.Card(target).Tapped = true;
        var attacker = duel.Add(Duel.P0, Bear("Plain One"));
        var spell = duel.InHand(Duel.P0, DreadCommand());
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();
        // The untapped target must block: a block by it is only legal once the spell has untapped it.
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(target, attacker) };

        await duel.RunUntilTurn();

        Assert.Equal((20, false), (Life(duel, Duel.P1), duel.Card(target).Tapped));
    }

    /// <summary>"Prevent all combat damage that would be dealt to this creature by creatures blocking it": the attacking artifact creature is blocked by a 3/3 and
    /// takes no damage, so it stays on the battlefield.</summary>
    [Fact]
    public async Task ACreatureBlockedWhenAttackingTakesNoDamageFromItsBlockers()
    {
        var duel = new Duel();
        var sentinel = duel.Add(Duel.P0, IronSentinel());
        var guard = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(sentinel) ? new[] { new AttackDeclaration(sentinel, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(guard, sentinel) };

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Battlefield), (duel.Card(sentinel).Zone, duel.Card(guard).Zone));
    }

    /// <summary>The same creature blocking: the 3/3 attacker is not blocking it, so its damage is not prevented and the 2/1 dies.</summary>
    [Fact]
    public async Task ACreatureBlockingTakesDamageFromAnAttackerThatIsNotBlocking()
    {
        var duel = new Duel();
        var sentinel = duel.Add(Duel.P0, IronSentinel());
        var guard = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(guard) ? new[] { new AttackDeclaration(guard, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Block = (_, _) => new[] { new BlockDeclaration(sentinel, guard) };

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(sentinel).Zone);
    }

    /// <summary>"Scavenge": a creature card in the graveyard is exiled and its mana cost paid to put counters, equal to its power, on target creature. The Bear with
    /// power 2 puts two counters on the Warden.</summary>
    [Fact]
    public async Task ACreatureCardInTheGraveyardScavengesWithItsPowerInCounters()
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P0, GloomWarden());
        var bear = PutInGraveyard(duel, Duel.P0, Bear("Plain Bear"));
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Act = Steps(Activate(bear));

        await duel.RunUntilTurn();

        Assert.Equal((2, Zone.Exile), (duel.Card(warden).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(bear).Zone));
    }

    /// <summary>"Each creature card in your graveyard has scavenge": a noncreature card in the graveyard has no scavenge ability to activate.</summary>
    [Fact]
    public async Task ANoncreatureCardInTheGraveyardHasNoScavenge()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GloomWarden());
        var instant = PutInGraveyard(duel, Duel.P0, QuietRead());
        duel.Lands(Duel.P0, 1);
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == instant);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        Assert.False(offered);
    }

    /// <summary>"Enchanted creature gets +1/+1 for each card in its controller's hand": the Aura on a Bear whose controller holds three cards makes it a 5/5.</summary>
    [Fact]
    public async Task AnAuraPumpsItsCreatureByTheCardsInItsControllersHand()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Game.SetupPermanent(Duel.P0, HoardCharm(), bear);
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P1, Bear("Spare Bear"));

        await duel.RunUntilTurn();

        Assert.Equal(5, duel.Card(bear).Power);
    }

    /// <summary>"At the beginning of the draw step of enchanted creature's controller, that player draws an additional card": the Bear's controller draws two in its
    /// draw step, and the Aura's controller draws nothing.</summary>
    [Fact]
    public async Task TheEnchantedCreaturesControllerDrawsAnAdditionalCard()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Game.SetupPermanent(Duel.P0, HoardCharm(), bear);

        await duel.RunUntilTurn(3);

        Assert.Equal((0, 2), (HandSize(duel, Duel.P0), HandSize(duel, Duel.P1)));
    }

    /// <summary>"Whenever an ability of equipped creature is activated, if it isn't a mana ability, copy that ability": the Bear's {1} counter ability, activated once,
    /// is copied, so the Bear gets two counters.</summary>
    [Fact]
    public async Task AnAbilityOfTheEquippedCreatureIsCopied()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P0, TuneBear());
        duel.Game.SetupPermanent(Duel.P0, EchoLens(), bear);
        duel.Attacker.Act = Steps(Ability(bear, 0));

        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"Whenever an instant or sorcery spell you control deals damage, create two 1/1 red and white Soldier creature tokens with haste": an instant that deals
    /// 2 damage to a player makes two Soldier tokens.</summary>
    [Fact]
    public async Task AnInstantThatDealsDamageMakesTwoSoldierTokens()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, RidgeCaptain());
        duel.Add(Duel.P0, GenericCards.Mountain);
        var spark = duel.InHand(Duel.P0, SparkShot());
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = Steps(Cast(spark));

        await duel.RunUntilTurn();

        Assert.Equal(2, Named(duel, Duel.P0, "Soldier"));
    }

    /// <summary>The same permanent with an instant that deals no damage: nothing is created.</summary>
    [Fact]
    public async Task AnInstantThatDealsNoDamageMakesNoTokens()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, RidgeCaptain());
        duel.Add(Duel.P0, GenericCards.Mountain);
        var spell = duel.InHand(Duel.P0, QuietRead());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(0, Named(duel, Duel.P0, "Soldier"));
    }

    /// <summary>"−3: Destroy target nonland permanent.": the Bear is destroyed and the planeswalker goes from five loyalty to two.</summary>
    [Fact]
    public async Task MinusThreeDestroysTargetNonlandPermanent()
    {
        var duel = new Duel();
        var walker = duel.Add(Duel.P0, SableOracle());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Ability(walker, 1));

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Graveyard, 2), (duel.Card(bear).Zone, duel.Card(walker).CounterCount(CounterKind.Loyalty)));
    }

    /// <summary>"−7: Create three 1/1 black Assassin creature tokens": seven loyalty is spent for three Assassin tokens.</summary>
    [Fact]
    public async Task MinusSevenCreatesThreeAssassinTokens()
    {
        var duel = new Duel();
        var walker = duel.Add(Duel.P0, SableOracle());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 7;
        duel.Attacker.Act = Steps(Ability(walker, 2));

        await duel.RunUntilTurn();

        Assert.Equal(3, Named(duel, Duel.P0, "Assassin"));
    }

    /// <summary>"+1: Until your next turn, whenever a creature deals combat damage to Sable Oracle, destroy that creature.": a Bear that hits the planeswalker
    /// in the opponent's combat is destroyed.</summary>
    [Fact]
    public async Task PlusOneDestroysACreatureThatDamagesTheWalker()
    {
        var duel = new Duel();
        var walker = duel.Add(Duel.P0, SableOracle());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 5;
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Act = Steps(Ability(walker, 0));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0], walker) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
    }

    /// <summary>"Evolve": a bigger creature entering makes the Beast evolve, and each other creature with a +1/+1 counter gets one more. The Bear with no counter
    /// gets none.</summary>
    [Fact]
    public async Task AnEvolvedCreaturePutsCountersOnItsOtherCreaturesThatHaveCounters()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, GrowthBeast());
        var marked = duel.Add(Duel.P0, Bear("Marked Bear"));
        duel.Card(marked).Counters[CounterKind.PlusOnePlusOne] = 1;
        var plain = duel.Add(Duel.P0, Bear("Plain Bear"));
        var big = duel.InHand(Duel.P0, Bear("Big Bear", "4/4"));
        duel.Attacker.Act = Steps(Cast(big));

        await duel.RunUntilTurn();

        Assert.Equal((2, 0), (duel.Card(marked).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(plain).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"{T}: Add {G}." and "Whenever you tap this creature for mana, it deals 1 damage to each opponent.": tapping the creature for mana deals 1 damage to the
    /// opponent.</summary>
    [Fact]
    public async Task TappingTheCreatureForManaDealsDamageToEachOpponent()
    {
        var duel = new Duel();
        var druid = duel.Add(Duel.P0, GlowDruid());
        duel.Attacker.Act = Steps(Mana(druid));

        await duel.RunUntilTurn();

        Assert.Equal(19, Life(duel, Duel.P1));
    }

    /// <summary>The same creature's trigger is only for tapping the creature itself: tapping a Mountain for mana deals no damage.</summary>
    [Fact]
    public async Task TappingAnotherLandForManaDealsNoDamage()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GlowDruid());
        var mountain = duel.Add(Duel.P0, GenericCards.Mountain);
        duel.Attacker.Act = Steps(Mana(mountain));

        await duel.RunUntilTurn();

        Assert.Equal(20, Life(duel, Duel.P1));
    }

    /// <summary>"At the beginning of your upkeep, put a filibuster counter on this creature.": one upkeep of the controller's puts one counter on the creature.</summary>
    [Fact]
    public async Task AnUpkeepPutsAFilibusterCounterOnTheCreature()
    {
        var duel = new Duel();
        var advisor = duel.Add(Duel.P0, StonewallAdvisor());

        await duel.RunUntilTurn(3);

        Assert.Equal(1, duel.Card(advisor).CounterCount(CounterKind.Filibuster));
    }

    /// <summary>"Whenever a source deals damage to you, remove a filibuster counter from this creature.": the Bear's damage to the controller takes away the counter
    /// the upkeep put on.</summary>
    [Fact]
    public async Task DamageToTheControllerRemovesAFilibusterCounter()
    {
        var duel = new Duel();
        var advisor = duel.Add(Duel.P0, StonewallAdvisor());
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Defender.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        Assert.Equal((0, 18), (duel.Card(advisor).CounterCount(CounterKind.Filibuster), Life(duel, Duel.P0)));
    }

    /// <summary>"At the beginning of your upkeep, put a muster counter on this enchantment. Then create a 1/1 red and white Soldier creature token with haste for each
    /// muster counter on this enchantment.": the first upkeep makes one token, the second makes two more.</summary>
    [Fact]
    public async Task EachUpkeepMakesATokenForEveryMusterCounter()
    {
        var duel = new Duel();
        var standard = duel.Add(Duel.P0, RallyStandard());

        await duel.RunUntilTurn(4);

        Assert.Equal((3, 2), (Named(duel, Duel.P0, "Soldier"), duel.Card(standard).CounterCount(CounterKind.Muster)));
    }

    /// <summary>"Enchant nonland permanent ... that player sacrifices it unless they pay {X}, where X is its mana value.": with no mana, the Bear of mana value 1 is
    /// sacrificed in its controller's upkeep.</summary>
    [Fact]
    public async Task AnEnchantedPermanentIsSacrificedWhenItsControllerCantPay()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Game.SetupPermanent(Duel.P0, DebtSeal(), bear);

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
    }

    /// <summary>The same Aura when its controller has a Mountain to pay {1} with: the controller pays, and the Bear stays on the battlefield.</summary>
    [Fact]
    public async Task AnEnchantedPermanentStaysWhenItsControllerPays()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Add(Duel.P1, GenericCards.Mountain);
        duel.Game.SetupPermanent(Duel.P0, DebtSeal(), bear);

        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Battlefield, duel.Card(bear).Zone);
    }

    /// <summary>"{T}, Remove one or more +1/+1 counters from this creature: Gain control of target creature with power less than or equal to the number of +1/+1
    /// counters removed this way.": removing two counters takes a 2/2, and one counter stays.</summary>
    [Fact]
    public async Task RemovedCountersSetHowMuchPowerACreatureCanHaveToBeStolen()
    {
        var duel = new Duel();
        var mutant = duel.Add(Duel.P0, SiphonMutant());
        duel.Card(mutant).Counters[CounterKind.PlusOnePlusOne] = 3;
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Ability(mutant, 0));

        await duel.RunUntilTurn();

        Assert.Equal((Duel.P0, 1), (duel.Card(bear).Controller, duel.Card(mutant).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>The same ability with two counters removed can't target a 3/3, whose power is more than the two removed: the choice is refused and nothing changes.</summary>
    [Fact]
    public async Task ACreatureWithMorePowerThanTheRemovedCountersCantBeTargeted()
    {
        var duel = new Duel();
        var mutant = duel.Add(Duel.P0, SiphonMutant());
        duel.Card(mutant).Counters[CounterKind.PlusOnePlusOne] = 3;
        var big = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        duel.Attacker.Number = (_, _) => 2;
        duel.Attacker.Targets = Pick(big);
        duel.Attacker.Act = Steps(Ability(mutant, 0));

        await Assert.ThrowsAsync<InvalidDecisionException>(() => duel.RunUntilTurn());
        Assert.Equal((Duel.P1, 3), (duel.Card(big).Controller, duel.Card(mutant).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Put a +1/+1 counter on target creature." twice, with both targets the same creature: the Bear gets two counters.</summary>
    [Fact]
    public async Task BothTargetsCanBeTheSameCreature()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Plains);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, TwinBoost());
        duel.Attacker.Targets = (_, request) =>
        {
            var target = request.LegalAt(0).First(t => t.Card == bear);
            return new[] { target, target };
        };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal(2, duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>The same spell with two different creatures: each gets one counter.</summary>
    [Fact]
    public async Task EachTargetGetsItsOwnCounterWhenTheyAreDifferentCreatures()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Forest);
        duel.Add(Duel.P0, GenericCards.Plains);
        var first = duel.Add(Duel.P1, Bear("Guard One"));
        var second = duel.Add(Duel.P1, Bear("Guard Two"));
        var spell = duel.InHand(Duel.P0, TwinBoost());
        duel.Attacker.Targets = Pick(first, second);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((1, 1), (duel.Card(first).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(second).CounterCount(CounterKind.PlusOnePlusOne)));
    }

    /// <summary>"Deal 2 damage to each creature and each player.": the instant's damage to all of them is one event, so the permanent with "Whenever an instant or
    /// sorcery spell you control deals damage" triggers once and makes two tokens, not four.</summary>
    [Fact]
    public async Task OneSpellDamagingEveryCreatureAndPlayerTriggersOnce()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        duel.Add(Duel.P0, RidgeCaptain());
        duel.Add(Duel.P1, Bear("Guard Bear"));
        var spell = duel.InHand(Duel.P0, RollingBlast());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((2, 18, 18), (Named(duel, Duel.P0, "Soldier"), Life(duel, Duel.P0), Life(duel, Duel.P1)));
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
