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
/// Vocabulary for damage and counters that change on a creature, a search and a cycling that are limited, a graveyard and a hand that are changed, a land that doesn't untap,
/// a creature that must attack, an emblem, a second spell of a name, exert, embalm and a mana option that gains life.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class MonumentsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"monuments-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>Puts cards on the top of an owner's library, the first one on top (the setup helpers reach hand and battlefield only). Call it once the game has started.</summary>
    private static void PutOnTop(Duel duel, PlayerId owner, IReadOnlyList<CardId> top)
    {
        var player = duel.Game.State.GetPlayer(owner);
        for (int i = top.Count - 1; i >= 0; i--)
        {
            player.Hand.Remove(top[i]);
            player.Library.Insert(0, top[i]);
            duel.Card(top[i]).Zone = Zone.Library;
        }
    }

    /// <summary>Chooses the target for each spec: the given card for that spec, or none when the spec gets null.</summary>
    private static Func<GameView, TargetRequest, IReadOnlyList<Arcanum.Engine.Abilities.Target>?> Pick(params CardId?[] cards) =>
        (_, request) => cards.Select((card, i) => card is null ? default : request.LegalAt(i).FirstOrDefault(t => t.Card == card)).ToList();

    private static int Life(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Life;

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

    /// <summary>"If a source you control would deal noncombat damage to a creature an opponent controls, put that many -1/-1 counters on that creature instead.": a creature with that rule.</summary>
    private static CardDefinition WitheringWarden() => Make("Withering Warden", "Creature — Warden", "{1}", "2/2", "If a source you control would deal noncombat damage to a creature an opponent controls, put that many -1/-1 counters on that creature instead.", """
        {"noncombatDamageToOpponentsCreaturesAsMinusCounters": true}
        """);

    /// <summary>"Deal 3 damage to target creature.": a spell with a single creature target.</summary>
    private static CardDefinition CreatureBolt() => Make("Creature Bolt", "Instant", "{R}", null, "Deal 3 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 3, "to": "target"}]}}
        """);

    /// <summary>"If one or more -1/-1 counters would be put on a creature you control, that many -1/-1 counters minus one are put on it instead.": a permanent with that rule.</summary>
    private static CardDefinition CounterWarden() => Make("Counter Warden", "Creature — Warden", "{1}", "2/2", "If one or more -1/-1 counters would be put on a creature you control, that many -1/-1 counters minus one are put on it instead.", """
        {"yourCreaturesMinusCountersMinusOne": true}
        """);

    /// <summary>"Put two -1/-1 counters on target creature.": a sorcery that puts two counters of that kind.</summary>
    private static CardDefinition DoubleShrink() => Make("Double Shrink", "Sorcery", "{1}", null, "Put two -1/-1 counters on target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"counters": 2, "kind": "minusOneMinusOne", "what": "target"}], "text": "Put two -1/-1 counters on target creature."}}
        """);

    /// <summary>"If an opponent would search a library, that player searches the top four cards of that library instead.": a permanent that limits the opponents' searches.</summary>
    private static CardDefinition SearchWarden() => Make("Search Warden", "Creature — Warden", "{1}", "2/2", "If an opponent would search a library, that player searches the top four cards of that library instead.", """
        {"opponentsSearchTopOnly": 4}
        """);

    /// <summary>"Search your library for a creature card, put it into your hand, then shuffle.": a sorcery that searches for a creature.</summary>
    private static CardDefinition SearchSorcery() => Make("Search Sorcery", "Sorcery", "{1}", null, "Search your library for a creature card, put it into your hand, then shuffle.", """
        {"spell": {"effects": [{"search": {"types": ["creature"]}, "count": 1, "to": "hand"}], "text": "Search your library for a creature card, put it into your hand, then shuffle."}}
        """);

    /// <summary>"As long as you have seven or more cards in hand, you may pay {0} rather than pay cycling costs.": a permanent with that rule.</summary>
    private static CardDefinition FreeCycleWarden() => Make("Free Cycle Warden", "Creature — Warden", "{1}", "2/2", "As long as you have seven or more cards in hand, you may pay {0} rather than pay cycling costs.", """
        {"freeCyclingWithHandSize": 7}
        """);

    /// <summary>"Cycling {2}": a creature card with cycling, used by the tests.</summary>
    private static CardDefinition Cycler() => Make("Drift Cycler", "Creature — Drifter", "{1}", "1/1", "Cycling {2}", null, null, "Cycling");

    /// <summary>"Counters can't be put on creatures or players.": a permanent with that rule.</summary>
    private static CardDefinition QuietWarden() => Make("Quiet Warden", "Creature — Warden", "{1}", "2/2", "Counters can't be put on creatures or players.", """
        {"noCountersOnPlayersOrMostPermanents": true}
        """);

    /// <summary>"Put a +1/+1 counter on target creature.": a sorcery that puts a counter of the default kind.</summary>
    private static CardDefinition TallySeed() => Make("Tally Seed", "Sorcery", "{1}", null, "Put a +1/+1 counter on target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"counters": 1, "what": "target"}], "text": "Put a +1/+1 counter on target creature."}}
        """);

    /// <summary>"Enchant player\nEnchanted player can't activate abilities that aren't mana abilities or loyalty abilities.": a curse on a player.</summary>
    private static CardDefinition HushCurse() => Make("Hush Curse", "Enchantment — Aura", "{1}", null, "Enchant player\nEnchanted player can't activate abilities that aren't mana abilities or loyalty abilities.", """
        {"aura": "player", "enchantedPlayerOnlyManaAndLoyaltyAbilities": true}
        """);

    /// <summary>"{1}: Get {E}.": a plain artifact with an ability that is not a mana ability.</summary>
    private static CardDefinition GadgetStone() => Make("Gadget Stone", "Artifact", "{0}", null, "{1}: Get {E}.", """
        {"abilities": [{"cost": "{1}", "effects": [{"getEnergy": 1}], "text": "{1}: Get {E}."}]}
        """);

    /// <summary>"If a card that has cycling would be put into your graveyard from anywhere, exile it instead unless you cycled it.": a permanent that exiles discarded cycling cards,
    /// and lets you cast cards with cycling from your graveyard.</summary>
    private static CardDefinition CycleWarden() => Make("Cycle Warden", "Creature — Warden", "{1}", "2/2", "If a card that has cycling would be put into your graveyard from anywhere, exile it instead unless you cycled it.\nYou may cast cards with cycling from your graveyard.", """
        {"yourCyclingCardsExiledUnlessCycled": true, "castFromGraveyardMatching": {"hasCycling": true}}
        """);

    /// <summary>"Discard a card.": a sorcery that makes its caster discard.</summary>
    private static CardDefinition DiscardSorcery() => Make("Discard Sorcery", "Sorcery", "{0}", null, "Discard a card.", """
        {"spell": {"effects": [{"discard": 1, "who": "you"}], "text": "Discard a card."}}
        """);

    /// <summary>"If damage would be dealt to a planeswalker you control, prevent 1 of that damage.": damage to your planeswalker is one less, damage to you is not.</summary>
    private static CardDefinition PreventWarden() => Make("Prevent Warden", "Creature — Warden", "{1}", "2/2", "If a source would deal damage to a planeswalker you control, prevent 1 of that damage.", """
        {"preventDamageToYou": {"sources": {}, "amount": 1, "toYourPermanents": {"types": ["planeswalker"]}, "notToYou": true}}
        """);

    /// <summary>"Deal 3 damage to any target.": an instant that can target any player or permanent.</summary>
    private static CardDefinition AnyBolt() => Make("Any Bolt", "Instant", "{R}", null, "Deal 3 damage to any target.", """
        {"spell": {"targets": ["any"], "effects": [{"damage": 3, "to": "target"}], "text": "Deal 3 damage to any target."}}
        """);

    /// <summary>"Each opponent chooses two cards in their graveyard to keep. Exile the rest.": a sorcery that makes each opponent keep two cards in the graveyard.</summary>
    private static CardDefinition GraveyardPurge() => Make("Graveyard Purge", "Sorcery", "{0}", null, "Each opponent chooses two cards in their graveyard. Exile the rest.", """
        {"spell": {"effects": [{"keepGraveyardCards": 2, "who": "opponents"}], "text": "Each opponent chooses two cards in their graveyard. Exile the rest."}}
        """);

    /// <summary>"Choose a card name. Your opponents can't cast spells with that name until your next turn.": a sorcery that names a card for the opponents.</summary>
    private static CardDefinition NameBanSorcery() => Make("Name Ban Sorcery", "Sorcery", "{1}", null, "Choose a card name. Your opponents can't cast spells with that name until your next turn.", """
        {"spell": {"effects": [{"opponentsCantCastANameUntilYourNextTurn": true}], "text": "Choose a card name. Your opponents can't cast spells with that name until your next turn."}}
        """);

    /// <summary>"Search your library and graveyard for a card named Plain Bear and a card named Dull Trinket. Put them into your hand.": a sorcery that searches for two names.</summary>
    private static CardDefinition NamedSearchSorcery() => Make("Named Search Sorcery", "Sorcery", "{0}", null, "Search your library and graveyard for a card named Plain Bear and a card named Dull Trinket. Put them into your hand.", """
        {"spell": {"effects": [{"searchLibraryAndGraveyardForNames": ["Plain Bear", "Dull Trinket"]}], "text": "Search your library and graveyard for a card named Plain Bear and a card named Dull Trinket. Put them into your hand."}}
        """);

    /// <summary>"Dull Trinket": a plain artifact used by the tests.</summary>
    private static CardDefinition DullTrinket() => Make("Dull Trinket", "Artifact", "{1}", null, "", null);

    /// <summary>"Exile target creature. Then reveal its controller's hand and exile each card in it with the same name as that creature.": the namesakes of the creature leave the hand.</summary>
    private static CardDefinition NamesakeExile() => Make("Namesake Exile", "Sorcery", "{1}", null, "Exile target creature. Then reveal its controller's hand and exile each card in it with the same name as that creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"exile": "target"}, {"revealHandExileNamesakes": "target"}], "text": "Exile target creature. Then reveal its controller's hand and exile each card in it with the same name as that creature."}}
        """);

    /// <summary>"Lands you control don't untap during your next untap step.": a sorcery that holds the lands of its caster.</summary>
    private static CardDefinition UntapDelaySorcery() => Make("Untap Delay Sorcery", "Sorcery", "{3}", null, "Lands you control don't untap during your next untap step.", """
        {"spell": {"effects": [{"dontUntapNextStep": {"types": ["land"]}}], "text": "Lands you control don't untap during your next untap step."}}
        """);

    /// <summary>"Creatures target opponent controls attack this turn if able.": an instant that makes the opponent's creatures attack.</summary>
    private static CardDefinition CompelInstant() => Make("Compel Instant", "Instant", "{0}", null, "Creatures target opponent controls attack this turn if able.", """
        {"spell": {"targets": ["opponent"], "effects": [{"creaturesOfPlayerAttackThisTurn": "target"}], "text": "Creatures target opponent controls attack this turn if able."}}
        """);

    /// <summary>"Unless target creature's controller sacrifices a nonland permanent other than that creature or discards a card, that player loses 3 life.": the target can't be the
    /// permanent sacrificed.</summary>
    private static CardDefinition UnlessSpell() => Make("Unless Spell", "Sorcery", "{1}", null, "Unless target creature's controller sacrifices a nonland permanent other than that creature or discards a card, that player loses 3 life.", """
        {"spell": {"targets": ["creature"], "effects": [{"unless": "targetController", "options": [{"sacrifice": {"not": ["land"]}}, {"discard": 1}], "otherwise": [{"loseLife": 3, "who": "triggeredPlayer"}], "notTheTarget": true}], "text": "Unless target creature's controller sacrifices a nonland permanent other than that creature or discards a card, that player loses 3 life."}}
        """);

    /// <summary>"Distribute two -1/-1 counters among two target creatures.": a sorcery that gives each target at least one counter.</summary>
    private static CardDefinition DistributeSorcery() => Make("Distribute Sorcery", "Sorcery", "{1}", null, "Distribute two -1/-1 counters among two target creatures.", """
        {"spell": {"targets": ["creature", "creature"], "effects": [{"distributeCounters": 2, "kind": "-1/-1"}], "text": "Distribute two -1/-1 counters among two target creatures."}}
        """);

    /// <summary>"You get an emblem with \"As long as you control a creature, you can't lose the game.\"": a sorcery that gives its caster that emblem.</summary>
    private static CardDefinition KeeperEmblemSorcery() => Make("Keeper Emblem Sorcery", "Sorcery", "{1}", null, "You get an emblem with \"As long as you control a creature, you can't lose the game.\"", """
        {"spell": {"effects": [{"emblem": "Keeper emblem", "youCantLoseWhileControlling": {"types": ["creature"]}, "emblemText": "As long as you control a creature, you can't lose the game."}], "text": "You get an emblem with \"As long as you control a creature, you can't lose the game.\""}}
        """);

    /// <summary>"Deal 5 damage to target player.": an instant that damages a player.</summary>
    private static CardDefinition Jab(int amount) => Make("Searing Jab", "Instant", "{R}", null, $"Deal {amount} damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": AMOUNT, "to": "target"}], "text": "Deal AMOUNT damage to target player."}}
        """.Replace("AMOUNT", amount.ToString()));

    /// <summary>"If this is the second spell with this name you've cast this game and you cast it from your hand, you win the game.": a sorcery that wins on its second cast.</summary>
    private static CardDefinition TwinSorcery() => Make("Twin Sorcery", "Sorcery", "{0}", null, "If this is the second spell with this name you've cast this game and you cast it from your hand, you win the game.", """
        {"spell": {"effects": [{"if": {"all": ["castAnotherSpellOfThisNameThisGame", "castFromHand"]}, "then": [{"winGame": true}]}], "text": "If this is the second spell with this name you've cast this game and you cast it from your hand, you win the game."}}
        """);

    /// <summary>"Target creature that blocked or was blocked this turn gets 1 damage.": an instant whose target must have been in a block this turn.</summary>
    private static CardDefinition BlockedFilterInstant() => Make("Blocked Filter Instant", "Instant", "{0}", null, "Deal 1 damage to target creature that blocked or was blocked this turn.", """
        {"spell": {"targets": [{"kind": "creature", "filter": {"blockedOrBlockedBy": {"types": ["creature"]}}, "text": "target creature that blocked or was blocked this turn"}], "effects": [{"damage": 1, "to": "target"}], "text": "Deal 1 damage to target creature that blocked or was blocked this turn."}}
        """);

    /// <summary>"Return all cards discarded this turn from your graveyard to your hand.": a sorcery that returns the cards discarded this turn.</summary>
    private static CardDefinition ReturnSorcery() => Make("Return Sorcery", "Sorcery", "{0}", null, "Return all cards discarded this turn from your graveyard to your hand.", """
        {"spell": {"effects": [{"returnFromGraveyardAll": {"discardedThisTurn": true}}], "text": "Return all cards discarded this turn from your graveyard to your hand."}}
        """);

    /// <summary>"Embalm {2}": a creature card with embalm, used by the tests.</summary>
    private static CardDefinition EmbalmBear() => Make("Embalm Bear", "Creature — Zombie", "{2}", "2/2", "Embalm {2}", null, null, "Embalm");

    /// <summary>"Whenever you activate an embalm or eternalize ability, you gain 1 life.": a creature that watches embalm.</summary>
    private static CardDefinition EmbalmWatcher() => Make("Embalm Watcher", "Creature — Watcher", "{1}", "1/1", "Whenever you activate an embalm or eternalize ability, you gain 1 life.", """
        {"abilities": [{"trigger": "youActivateEmbalmOrEternalize", "effects": [{"gainLife": 1}], "text": "Whenever you activate an embalm or eternalize ability, you gain 1 life."}]}
        """);

    /// <summary>"{T}, Exert this creature: Get {E}.": a creature with an exert cost.</summary>
    private static CardDefinition ExertBear() => Make("Exert Bear", "Creature — Bear", "{1}", "2/2", "{T}, Exert this creature: Get {E}.", """
        {"abilities": [{"cost": "{T}, exert", "effects": [{"getEnergy": 1}], "text": "{T}, Exert this creature: Get {E}."}]}
        """);

    /// <summary>"Whenever a creature is exerted, you gain 1 life.": a creature that watches exert.</summary>
    private static CardDefinition ExertWatcher() => Make("Exert Watcher", "Creature — Watcher", "{1}", "1/1", "Whenever a creature is exerted, you gain 1 life.", """
        {"abilities": [{"trigger": "exerted", "filter": {"types": ["creature"]}, "effects": [{"gainLife": 1}], "text": "Whenever a creature is exerted, you gain 1 life."}]}
        """);

    /// <summary>"Embalm abilities of creature cards in your graveyard cost {1} less to activate.": a creature that makes its graveyard embalm cheaper.</summary>
    private static CardDefinition ReducerWarden() => Make("Reducer Warden", "Creature — Warden", "{1}", "2/2", "Embalm abilities of creature cards in your graveyard cost {1} less to activate.", """
        {"abilities": [{"abilityCost": {"sources": {"types": ["creature"]}, "amount": 1, "inYourGraveyard": true}, "text": "Embalm abilities of creature cards in your graveyard cost {1} less to activate."}]}
        """);

    /// <summary>"{2}: Get {E}.": a creature with an activated ability of its own on the battlefield.</summary>
    private static CardDefinition TinkerBear() => Make("Tinker Bear", "Creature — Bear", "{1}", "2/2", "{2}: Get {E}.", """
        {"abilities": [{"cost": "{2}", "effects": [{"getEnergy": 1}], "text": "{2}: Get {E}."}]}
        """);

    /// <summary>"{T}: Add {C}.\nAdditionally, you may tap this artifact for {G} or {U}. You gain 2 life if you control a Knight.": a rock with an extra mana option.</summary>
    private static CardDefinition GemRock() => Make("Gem Rock", "Artifact", "{0}", null, "{T}: Add {C}.\nAdditionally, you may tap this artifact for {G} or {U}. You gain 2 life if you control a Knight.", """
        {"tapForMana": "{C}", "extraMana": [{"types": "{G}{U}", "gainLife": 2, "gainLifeIf": {"control": {"subtype": "Knight"}}}]}
        """);

    /// <summary>A plain Knight creature, used by the tests.</summary>
    private static CardDefinition KnightBear() => Make("Knight Bear", "Creature — Knight", "{1}", "2/2", "", null);

    /// <summary>"Plain Walker": a planeswalker with no abilities, given its loyalty counters in the setup.</summary>
    private static CardDefinition Walker() => Make("Plain Walker", "Planeswalker — Test", "{2}", null, "", null);

    /// <summary>"Noncombat damage to an opponent's creature is put as -1/-1 counters": the -1/-1 counters and the damage on a 4/4 that a 3-damage spell hit, with the spell's
    /// target being an opponent's creature, and then the same spell aimed at the caster's own creature.</summary>
    [Fact]
    public async Task NoncombatDamageToOpponentsCreaturesIsPutAsMinusCounters()
    {
        Assert.Equal(((3, 0), (0, 3)), (await DamageAfterBolt(ownCreature: false), await DamageAfterBolt(ownCreature: true)));
    }

    /// <summary>The -1/-1 counters and the damage on the creature hit by the spell of player 0, when the creature is player 0's own or the opponent's.</summary>
    private static async Task<(int MinusCounters, int Damage)> DamageAfterBolt(bool ownCreature)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, WitheringWarden());
        duel.Lands(Duel.P0, 1);
        var target = duel.Add(ownCreature ? Duel.P0 : Duel.P1, Bear("Plain Bear", "4/4"));
        var bolt = duel.InHand(Duel.P0, CreatureBolt());
        var damage = -1;
        duel.Attacker.Targets = Pick(target);
        duel.Attacker.Act = (_, legal) =>
        {
            // The damage is read before the end of the turn removes it.
            if (duel.Card(bolt).Zone == Zone.Graveyard && damage < 0) damage = duel.Card(target).Damage;
            return Cast(bolt)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (duel.Card(target).CounterCount(CounterKind.MinusOneMinusOne), damage);
    }

    /// <summary>"If one or more -1/-1 counters would be put on a creature you control, that many minus one": two counters become one with the rule, and stay two without it.</summary>
    [Fact]
    public async Task MinusCountersPutOnYourCreatureAreOneFewer()
    {
        Assert.Equal((1, 2), (await MinusCountersOnOwnCreature(warden: true), await MinusCountersOnOwnCreature(warden: false)));
    }

    /// <summary>The -1/-1 counters on player 0's creature after two are put on it, with or without the permanent with the rule.</summary>
    private static async Task<int> MinusCountersOnOwnCreature(bool warden)
    {
        var duel = new Duel();
        if (warden) duel.Add(Duel.P0, CounterWarden());
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P0, Bear("Plain Bear", "3/3"));
        var spell = duel.InHand(Duel.P0, DoubleShrink());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return duel.Card(bear).CounterCount(CounterKind.MinusOneMinusOne);
    }

    /// <summary>"Search the top four cards": an opponent searching a library is shown only the top four, and without the permanent the whole library is shown.</summary>
    [Fact]
    public async Task AnOpponentSearchesOnlyTheTopFourCards()
    {
        Assert.Equal((4, 5), (await CreaturesOfferedToSearch(warden: true), await CreaturesOfferedToSearch(warden: false)));
    }

    /// <summary>The number of creature cards offered to player 0 by its search, with four creatures and then one more creature on top of its library.</summary>
    private static async Task<int> CreaturesOfferedToSearch(bool warden)
    {
        var duel = new Duel();
        if (warden) duel.Add(Duel.P1, SearchWarden());
        duel.Lands(Duel.P0, 1);
        var top = new List<CardId>();
        for (int i = 0; i < 4; i++) top.Add(duel.InHand(Duel.P0, Bear("Top Bear")));
        top.Add(duel.InHand(Duel.P0, Bear("Deep Bear")));
        var spell = duel.InHand(Duel.P0, SearchSorcery());
        var arranged = false;
        var offered = 0;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            // The library is shuffled when the game starts, so the five creatures are put on its top now.
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, top);
                arranged = true;
            }
            return steps(view, legal);
        };
        duel.Attacker.Choose = (_, request) =>
        {
            offered = request.Options.Count;
            return request.Options.Take(request.Min).Select(c => c.Id).ToList();
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Cycling costs can be paid with {0} with seven or more cards in hand": cycling is offered for {0} with seven cards and not with six, and the player has no mana.</summary>
    [Fact]
    public async Task CyclingCostsNothingWithSevenCardsInHand()
    {
        Assert.Equal((true, false), (await CyclingOffered(handSize: 7), await CyclingOffered(handSize: 6)));
    }

    /// <summary>Whether the cycling of the creature card in hand is offered to player 0 with the given number of cards in hand, and no mana on the battlefield.</summary>
    private static async Task<bool> CyclingOffered(int handSize)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, FreeCycleWarden());
        var cycler = duel.InHand(Duel.P0, Cycler());
        for (int i = 1; i < handSize; i++) duel.InHand(Duel.P0, Bear("Hand Bear"));
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= Ability(cycler, 0)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Counters can't be put on creatures or players": with the permanent, the counter from a spell of player 0 is not put on its creature; without it, the counter is.</summary>
    [Fact]
    public async Task CountersAreNotPutOnCreaturesOrPlayers()
    {
        Assert.Equal((0, 1), (await CountersOnOwnBear(quiet: true), await CountersOnOwnBear(quiet: false)));
    }

    /// <summary>The +1/+1 counters on player 0's creature after its spell puts one counter on it, with or without the permanent that stops counters.</summary>
    private static async Task<int> CountersOnOwnBear(bool quiet)
    {
        var duel = new Duel();
        if (quiet) duel.Add(Duel.P0, QuietWarden());
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P0, Bear());
        var spell = duel.InHand(Duel.P0, TallySeed());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne);
    }

    /// <summary>"Enchanted player can't activate abilities that aren't mana abilities or loyalty abilities": the enchanted player is not offered the ability, and the player
    /// without the curse is.</summary>
    [Fact]
    public async Task AnEnchantedPlayerActivatesOnlyManaAndLoyaltyAbilities()
    {
        Assert.Equal((false, true), (await GadgetOffered(enchanted: true), await GadgetOffered(enchanted: false)));
    }

    /// <summary>Whether player 1 is offered the ability of its artifact on turn 2, with or without the curse of player 0 on player 1.</summary>
    private static async Task<bool> GadgetOffered(bool enchanted)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var gadget = duel.Add(Duel.P1, GadgetStone());
        var offered = false;
        if (enchanted)
        {
            var curse = duel.InHand(Duel.P0, HushCurse());
            duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
            duel.Attacker.Act = Steps(Cast(curse));
        }
        duel.Defender.Act = (_, legal) =>
        {
            offered |= duel.Game.State.TurnNumber == 2 && Ability(gadget, 0)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        return offered;
    }

    /// <summary>"Exile a discarded card with cycling, unless it was cycled; cast cards with cycling from your graveyard": a discarded cycling card is exiled, and a cycled one
    /// goes to the graveyard and can be cast from there.</summary>
    [Fact]
    public async Task CyclingCardsDiscardedAreExiledButCycledOnesCanBeCastFromTheGraveyard()
    {
        Assert.Equal(((Zone.Exile, false), (Zone.Graveyard, true)), (await CyclerAfter(cycled: false), await CyclerAfter(cycled: true)));
    }

    /// <summary>The zone of the cycling card and whether it is offered to be cast from there, after it is discarded or cycled by player 0 with the permanent on the battlefield.</summary>
    private static async Task<(Zone Zone, bool Castable)> CyclerAfter(bool cycled)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        duel.Add(Duel.P0, CycleWarden());
        var cycler = duel.InHand(Duel.P0, Cycler());
        var discard = cycled ? (CardId?)null : duel.InHand(Duel.P0, DiscardSorcery());
        var castable = false;
        var steps = discard is { } sorcery ? Steps(Cast(sorcery)) : null;
        duel.Attacker.Act = (view, legal) =>
        {
            if (cycled)
            {
                if (duel.Card(cycler).Zone == Zone.Hand && Ability(cycler, 0)(legal) is { } cycle) return cycle;
                castable |= duel.Card(cycler).Zone == Zone.Graveyard && Cast(cycler)(legal) is not null;
                return PassPriority.Instance;
            }
            return steps!(view, legal);
        };

        await duel.RunUntilTurn();

        return (duel.Card(cycler).Zone, castable);
    }

    /// <summary>"If damage would be dealt to a planeswalker you control, prevent 1 of that damage": a bolt at the planeswalker leaves it one less damaged, and a bolt at player 0
    /// is not reduced.</summary>
    [Fact]
    public async Task DamageToYourPlaneswalkerIsOneLessAndDamageToYouIsNot()
    {
        Assert.Equal(((2, 20), (4, 17)), (await AfterAnyBolt(atWalker: true), await AfterAnyBolt(atWalker: false)));
    }

    /// <summary>The loyalty of player 0's planeswalker and the life of player 0 after player 1's bolt, aimed at the planeswalker or at player 0.</summary>
    private static async Task<(int Loyalty, int Life)> AfterAnyBolt(bool atWalker)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, PreventWarden());
        var walker = duel.Add(Duel.P0, Walker());
        duel.Card(walker).Counters[CounterKind.Loyalty] = 4;
        duel.Lands(Duel.P1, 1);
        var bolt = duel.InHand(Duel.P1, AnyBolt());
        duel.Defender.Targets = (_, request) => request.LegalAt(0).Where(t => atWalker ? t.Card == walker : t.Player == Duel.P0).Take(1).ToList();
        duel.Defender.Act = Steps(Cast(bolt));

        await duel.RunUntilTurn(3);

        return (duel.Card(walker).CounterCount(CounterKind.Loyalty), Life(duel, Duel.P0));
    }

    /// <summary>"Each opponent chooses two cards in their graveyard. Exile the rest": the opponent keeps two of its four graveyard cards, and without the spell it keeps all four.</summary>
    [Fact]
    public async Task AnOpponentKeepsTwoCardsInItsGraveyard()
    {
        Assert.Equal((2, 4), (await OpponentGraveyardAfter(cast: true), await OpponentGraveyardAfter(cast: false)));
    }

    /// <summary>The number of cards left in the graveyard of player 1 after the spell of player 0 is cast or not.</summary>
    private static async Task<int> OpponentGraveyardAfter(bool cast)
    {
        var duel = new Duel();
        for (int i = 0; i < 4; i++) PutInGraveyard(duel, Duel.P1, Bear("Dead Bear"));
        var spell = duel.InHand(Duel.P0, GraveyardPurge());
        duel.Attacker.Act = cast ? Steps(Cast(spell)) : (_, _) => PassPriority.Instance;

        await duel.RunUntilTurn();

        return duel.Game.State.GetPlayer(Duel.P1).Graveyard.Count;
    }

    /// <summary>"Choose a card name. Your opponents can't cast spells with that name until your next turn": the opponent can't cast the named card on its turn 2, and can on
    /// turn 4, after player 0's next turn.</summary>
    [Fact]
    public async Task OpponentsCantCastTheNamedCardUntilYourNextTurn()
    {
        Assert.Equal((false, true), await OfferedAfterNaming());
    }

    /// <summary>Whether player 1 is offered its card named by player 0 on turn 2 and on turn 4.</summary>
    private static async Task<(bool Turn2, bool Turn4)> OfferedAfterNaming()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var spell = duel.InHand(Duel.P0, NameBanSorcery());
        // The name is offered from the cards the caster can see: a copy in its own hand, and the one in the opponent's hand that is cast.
        duel.InHand(Duel.P0, Bear("Hunter Pact"));
        var pact = duel.InHand(Duel.P1, Bear("Hunter Pact"));
        var turn2 = false;
        var turn4 = false;
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Hunter Pact");
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.Act = (_, legal) =>
        {
            turn2 |= duel.Game.State.TurnNumber == 2 && Cast(pact)(legal) is not null;
            turn4 |= duel.Game.State.TurnNumber == 4 && Cast(pact)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(5);

        return (turn2, turn4);
    }

    /// <summary>"Search your library and graveyard for a card named Plain Bear and a card named Dull Trinket": the card in the graveyard and the one on top of the library both
    /// come into hand.</summary>
    [Fact]
    public async Task SearchesForNamedCardsInTheLibraryAndTheGraveyard()
    {
        Assert.Equal((true, true), await NamedCardsFound());
    }

    /// <summary>Whether a card named Plain Bear (in the graveyard) and one named Dull Trinket (on top of the library) are in the hand of player 0 after the spell.</summary>
    private static async Task<(bool Bear, bool Trinket)> NamedCardsFound()
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, NamedSearchSorcery());
        PutInGraveyard(duel, Duel.P0, Bear("Plain Bear"));
        var trinket = duel.InHand(Duel.P0, DullTrinket());
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, new[] { trinket });
                arranged = true;
            }
            return steps(view, legal);
        };
        duel.Attacker.Choose = (_, request) => request.Options.Take(1).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        var names = duel.Game.State.GetPlayer(Duel.P0).Hand.Select(id => duel.Card(id).Name).ToList();
        return (names.Contains("Plain Bear"), names.Contains("Dull Trinket"));
    }

    /// <summary>"Exile target creature. Then reveal its controller's hand and exile each card with the same name": the namesakes in the hand of the opponent are exiled, and the
    /// other card stays.</summary>
    [Fact]
    public async Task TheNamesakesOfTheExiledCreatureLeaveTheRevealedHand()
    {
        Assert.Equal((0, 1, 2), await NamesakesAfterExile());
    }

    /// <summary>The namesakes left in the hand of player 1, the other card left in its hand, and the namesakes exiled, after player 0 exiles its creature.</summary>
    private static async Task<(int Namesakes, int Others, int Exiled)> NamesakesAfterExile()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bear = duel.Add(Duel.P1, Bear("Guard Bear"));
        var namesakes = new[] { duel.InHand(Duel.P1, Bear("Guard Bear")), duel.InHand(Duel.P1, Bear("Guard Bear")) };
        var other = duel.InHand(Duel.P1, Bear("Spare Bear"));
        var spell = duel.InHand(Duel.P0, NamesakeExile());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var hand = duel.Game.State.GetPlayer(Duel.P1).Hand;
        return (hand.Count(id => duel.Card(id).Name == "Guard Bear"), hand.Count(id => id == other), namesakes.Count(id => duel.Card(id).Zone == Zone.Exile));
    }

    /// <summary>"Lands you control don't untap during your next untap step": the four lands are still tapped at the next untap step, including a land that came under control
    /// after the spell resolved, and all four untap at the one after.</summary>
    [Fact]
    public async Task LandsDontUntapInTheNextUntapStepOnly()
    {
        Assert.Equal((0, 4), await UntappedLandsAcrossUntapSteps());
    }

    /// <summary>The number of untapped lands of player 0 at the start of turn 3 and of turn 5, after the spell of turn 1 and a land that came later.</summary>
    private static async Task<(int Next, int Later)> UntappedLandsAcrossUntapSteps()
    {
        var duel = new Duel();
        var lands = new List<CardId>();
        for (int i = 0; i < 3; i++) lands.Add(duel.Add(Duel.P0, GenericCards.Mountain));
        // The spell costs three, so the three lands are tapped to pay for it on turn 1.
        var spell = duel.InHand(Duel.P0, UntapDelaySorcery());
        // The land that comes later is played from hand after the spell resolves, then tapped for mana.
        var later = duel.InHand(Duel.P0, GenericCards.Mountain);
        lands.Add(later);
        var laterTapped = false;
        int next = -1, after = -1;
        duel.Attacker.Act = (_, legal) =>
        {
            // The untapped lands are counted at the first priority of the turn, after its untap step.
            var turn = duel.Game.State.TurnNumber;
            if (turn == 3 && next < 0) next = lands.Count(id => !duel.Card(id).Tapped);
            if (turn == 5 && after < 0) after = lands.Count(id => !duel.Card(id).Tapped);
            if (turn != 1) return PassPriority.Instance;
            if (duel.Card(spell).Zone == Zone.Graveyard)
            {
                if (duel.Card(later).Zone == Zone.Hand && legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == later) is { } play) return play;
                if (!laterTapped && duel.Card(later).Zone == Zone.Battlefield && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == later) is { } laterTap)
                {
                    laterTapped = true;
                    return laterTap;
                }
            }
            return Cast(spell)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn(6);

        return (next, after);
    }

    /// <summary>"Creatures target opponent controls attack this turn if able": after the spell on turn 2 (player 1's turn), player 1 can't decline to attack with its
    /// creature; without the spell, declaring no attack is accepted.</summary>
    [Fact]
    public async Task CreaturesOfAnOpponentAttackThisTurnIfAble()
    {
        Assert.Equal((false, true), (await NoAttackAccepted(compel: true), await NoAttackAccepted(compel: false)));
    }

    /// <summary>Whether player 1's declaration of no attackers on turn 2 is accepted, after player 0 casts the compelling instant on turn 2 or doesn't.</summary>
    private static async Task<bool> NoAttackAccepted(bool compel)
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Bear("Plain Bear"));
        var spell = compel ? duel.InHand(Duel.P0, CompelInstant()) : (CardId?)null;
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = (_, legal) => spell is { } card && duel.Game.State.TurnNumber == 2 && Cast(card)(legal) is { } cast ? cast : PassPriority.Instance;
        try
        {
            await duel.RunUntilTurn(4);
            return true;
        }
        catch (InvalidDecisionException)
        {
            return false;
        }
    }

    /// <summary>"Unless target creature's controller sacrifices a nonland permanent other than that creature or discards a card, that player loses 3 life": with nothing else to
    /// sacrifice, the opponent loses three life and its creature stays.</summary>
    [Fact]
    public async Task TheTargetIsNotTheSacrificedPermanentWhenItsControllerPays()
    {
        Assert.Equal((17, Zone.Battlefield), await UnlessResult());
    }

    /// <summary>The life of player 1 and the zone of its creature after the spell aimed at that creature, with only a land and the creature in play.</summary>
    private static async Task<(int Life, Zone Target)> UnlessResult()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var bear = duel.Add(Duel.P1, Bear("Plain Bear"));
        var spell = duel.InHand(Duel.P0, UnlessSpell());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return (Life(duel, Duel.P1), duel.Card(bear).Zone);
    }

    /// <summary>"Distribute two -1/-1 counters among two target creatures": each of the two targets gets one counter, at least one each.</summary>
    [Fact]
    public async Task CountersAreDistributedAmongTheTargets()
    {
        Assert.Equal((1, 1), await CountersAfterDistribution());
    }

    /// <summary>The -1/-1 counters on each of the two creatures of player 1 after the spell of player 0 distributes two.</summary>
    private static async Task<(int First, int Second)> CountersAfterDistribution()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var first = duel.Add(Duel.P1, Bear("Plain Bear", "3/3"));
        var second = duel.Add(Duel.P1, Bear("Spare Bear", "3/3"));
        var spell = duel.InHand(Duel.P0, DistributeSorcery());
        duel.Attacker.Targets = Pick(first, second);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return (duel.Card(first).CounterCount(CounterKind.MinusOneMinusOne), duel.Card(second).CounterCount(CounterKind.MinusOneMinusOne));
    }

    /// <summary>"You get an emblem with \"As long as you control a creature, you can't lose the game\": at zero life with a creature the player stays in the game, and without
    /// one the opponent wins.</summary>
    [Fact]
    public async Task AnEmblemKeepsThePlayerInTheGameWhileControllingACreature()
    {
        Assert.Equal(((-3, (PlayerId?)null), (-3, (PlayerId?)Duel.P1)), (await LifeAndWinnerAfterEmblem(creature: true), await LifeAndWinnerAfterEmblem(creature: false)));
    }

    /// <summary>The life of player 0 and the winner after the emblem of player 0 and a 5-damage spell of player 1 at player 0 on turn 2, with or without a creature of player 0.</summary>
    private static async Task<(int Life, PlayerId? Winner)> LifeAndWinnerAfterEmblem(bool creature)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        if (creature) duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Lands(Duel.P1, 1);
        var emblem = duel.InHand(Duel.P0, KeeperEmblemSorcery());
        var jab = duel.InHand(Duel.P1, Jab(5));
        duel.Game.State.GetPlayer(Duel.P0).Life = 2;
        duel.Attacker.Act = Steps(Cast(emblem));
        duel.Defender.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
        var jabSteps = Steps(Cast(jab));
        duel.Defender.Act = (view, legal) => duel.Game.State.TurnNumber == 2 ? jabSteps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn(3);

        return (Life(duel, Duel.P0), duel.Game.State.Winner);
    }

    /// <summary>"Cast it twice from your hand: you win the game the second time": the first cast of the sorcery doesn't win, and the second one from hand does.</summary>
    [Fact]
    public async Task ASecondSpellOfTheSameNameWinsWhenCastFromHand()
    {
        Assert.Equal(((PlayerId?)null, (PlayerId?)Duel.P0), (await WinnerAfterCasts(casts: 1), await WinnerAfterCasts(casts: 2)));
    }

    /// <summary>The winner after player 0 casts the given number of copies of the sorcery from its hand, one after another.</summary>
    private static async Task<PlayerId?> WinnerAfterCasts(int casts)
    {
        var duel = new Duel();
        var copies = Enumerable.Range(0, casts).Select(_ => duel.InHand(Duel.P0, TwinSorcery())).ToList();
        duel.Attacker.Act = Steps(copies.Select(id => Cast(id)).ToArray());

        await duel.RunUntilTurn();

        return duel.Game.State.Winner;
    }

    /// <summary>"Target creature that blocked or was blocked this turn": the blocker and the attacker that it blocked are offered, and a creature that took no part in
    /// the combat is not.</summary>
    [Fact]
    public async Task ATargetThatBlockedOrWasBlockedThisTurnIsOffered()
    {
        Assert.Equal((true, true, false), await OfferedAfterBlock());
    }

    /// <summary>Whether the blocker, the attacker and a creature that took no part in the combat are offered as the target of the spell cast after the block.</summary>
    private static async Task<(bool Blocker, bool Attacker, bool Spare)> OfferedAfterBlock()
    {
        var duel = new Duel();
        var mine = duel.Add(Duel.P0, Bear("Plain Bear"));
        var blocker = duel.Add(Duel.P1, Bear("Guard Bear"));
        var spare = duel.Add(Duel.P1, Bear("Spare Bear"));
        var spell = duel.InHand(Duel.P0, BlockedFilterInstant());
        var blocked = false;
        var offered = (Blocker: false, Attacker: false, Spare: false);
        duel.Attacker.Attack = (_, possible, defenders) =>
            duel.Game.State.TurnNumber == 1 && possible.Contains(mine) ? new[] { new AttackDeclaration(mine, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) =>
        {
            blocked = true;
            return new[] { new BlockDeclaration(blocker, mine) };
        };
        duel.Attacker.Targets = (_, request) =>
        {
            var legal = request.LegalAt(0).Select(t => t.Card).ToList();
            offered = (legal.Contains(blocker), legal.Contains(mine), legal.Contains(spare));
            return request.LegalAt(0).Take(1).ToList();
        };
        duel.Attacker.Act = (_, legal) => blocked ? (Cast(spell)(legal) ?? PassPriority.Instance) : PassPriority.Instance;

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Return all cards discarded this turn from your graveyard to your hand": the creature discarded this turn comes back, and a card that was put into the graveyard
    /// without being discarded stays there.</summary>
    [Fact]
    public async Task DiscardedCardsReturnFromTheGraveyardToTheHand()
    {
        Assert.Equal((true, true), await ReturnedAfterDiscard());
    }

    /// <summary>Whether the card discarded this turn is in the hand of player 0 after the return spell, and whether the other graveyard card is still in the graveyard.</summary>
    private static async Task<(bool Returned, bool Stayed)> ReturnedAfterDiscard()
    {
        var duel = new Duel();
        var oldBear = PutInGraveyard(duel, Duel.P0, Bear("Old Bear"));
        var returnSpell = duel.InHand(Duel.P0, ReturnSorcery());
        var fallen = duel.InHand(Duel.P0, Bear("Fallen Bear"));
        var discard = duel.InHand(Duel.P0, DiscardSorcery());
        duel.Attacker.Act = Steps(Cast(discard), Cast(returnSpell));

        await duel.RunUntilTurn();

        return (duel.Game.State.GetPlayer(Duel.P0).Hand.Contains(fallen), duel.Card(oldBear).Zone == Zone.Graveyard);
    }

    /// <summary>"Whenever you activate an embalm or eternalize ability, you gain 1 life": activating the embalm from the graveyard gains player 0 one life.</summary>
    [Fact]
    public async Task ActivatingEmbalmTriggersTheWatcher()
    {
        Assert.Equal(21, await LifeAfterEmbalm());
    }

    /// <summary>The life of player 0 after it activates the embalm ability of its creature card in the graveyard, with the watcher on the battlefield.</summary>
    private static async Task<int> LifeAfterEmbalm()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        duel.Add(Duel.P0, EmbalmWatcher());
        var embalm = PutInGraveyard(duel, Duel.P0, EmbalmBear());
        duel.Attacker.Act = (_, legal) => Ability(embalm, 0)(legal) ?? PassPriority.Instance;

        await duel.RunUntilTurn();

        return Life(duel, Duel.P0);
    }

    /// <summary>"{T}, Exert this creature": the exerted creature stays tapped through player 0's next untap step, and the watcher gains player 0 one life.</summary>
    [Fact]
    public async Task AnExertedCreatureStaysTappedAndTriggersTheWatcher()
    {
        Assert.Equal((true, 21), await ExertResult());
    }

    /// <summary>Whether the exerted creature is tapped at the start of player 0's next turn (turn 3), and the life of player 0 at the end.</summary>
    private static async Task<(bool Tapped, int Life)> ExertResult()
    {
        var duel = new Duel();
        var exerter = duel.Add(Duel.P0, ExertBear());
        duel.Add(Duel.P0, ExertWatcher());
        var used = false;
        var tapped = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!used && Ability(exerter, 0)(legal) is { } exert)
            {
                used = true;
                return exert;
            }
            return PassPriority.Instance;
        };
        duel.Game.EventRaised += e => { if (e is TurnBegan t && t.TurnNumber == 3) tapped = duel.Card(exerter).Tapped; };

        await duel.RunUntilTurn(4);

        return (tapped, Life(duel, Duel.P0));
    }

    /// <summary>"Embalm abilities of creature cards in your graveyard cost {1} less": the embalm in the graveyard is offered for one mana, and the creature's own ability
    /// on the battlefield, which costs two, is not offered with one mana.</summary>
    [Fact]
    public async Task AnEmbalmInTheGraveyardCostsOneLessButAnAbilityOnTheBattlefieldDoesNot()
    {
        Assert.Equal((true, false), await EmbalmAndTinkerOffered());
    }

    /// <summary>Whether the embalm in the graveyard and the battlefield creature's ability are offered to player 0 with one Mountain on turn 1.</summary>
    private static async Task<(bool Embalm, bool Tinker)> EmbalmAndTinkerOffered()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, ReducerWarden());
        var tinker = duel.Add(Duel.P0, TinkerBear());
        var embalm = PutInGraveyard(duel, Duel.P0, EmbalmBear());
        var offered = (Embalm: false, Tinker: false);
        duel.Attacker.Act = (_, legal) =>
        {
            offered = (offered.Embalm || Ability(embalm, 0)(legal) is not null, offered.Tinker || Ability(tinker, 0)(legal) is not null);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"{T}: Add {C}. ... You gain 2 life if you control a Knight": tapping the rock gains player 0 two life with a Knight, and nothing without one.</summary>
    [Fact]
    public async Task AManaOptionGainsLifeOnlyWhileControllingAKnight()
    {
        Assert.Equal((22, 20), (await LifeAfterTapping(knight: true), await LifeAfterTapping(knight: false)));
    }

    /// <summary>The life of player 0 after it taps the rock for mana once, with or without a Knight of its own.</summary>
    private static async Task<int> LifeAfterTapping(bool knight)
    {
        var duel = new Duel();
        var rock = duel.Add(Duel.P0, GemRock());
        if (knight) duel.Add(Duel.P0, KnightBear());
        var tapped = false;
        duel.Attacker.Act = (_, legal) =>
        {
            // The extra mana option is the second one of the rock (the printed tap for {C} is the first).
            if (!tapped && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == rock && a.Option == 1) is { } tap)
            {
                tapped = true;
                return tap;
            }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return Life(duel, Duel.P0);
    }
}
