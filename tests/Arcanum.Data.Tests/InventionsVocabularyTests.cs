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
/// Vocabulary for counters that are moved, added and doubled, a card that exchanges the hand with the top of the library, energy paid or lost on entering, an aura that
/// changes the target of an opponent's spell, vehicles that are crewed and attack, a maximum hand size, a loss that is replaced, and a few mana and quantity rules.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class InventionsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"inventions-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    private static int HandSize(Duel duel, PlayerId player) => duel.Game.State.GetPlayer(player).Hand.Count;

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>"{T}: Put another counter of a kind you choose on target creature or player, of a kind it already has.": a creature or a player that can take the counter.</summary>
    private static CardDefinition CounterTally() => Make("Counter Tally", "Creature — Construct", "{1}", "2/2", "{T}: Put another counter of a kind you choose on target creature or player, of a kind it already has.", """
        {"abilities": [{"cost": "{T}", "targets": ["permanentOrPlayer"], "effects": [{"anotherCounterOfChosenKind": "target"}]}]}
        """);

    /// <summary>"{T}: Move any number of +1/+1 counters from this creature to another target creature.": the number moved is chosen on entering.</summary>
    private static CardDefinition CounterMover() => Make("Counter Mover", "Creature — Construct", "{2}", "2/2", "When this creature enters, move any number of +1/+1 counters from it to another target creature.", """
        {"name": "Counter Mover", "entersWithCounters": 3, "abilities": [{"trigger": "enters", "targets": [{"kind": "creature", "controller": "any", "filter": {"other": true}, "text": "another target creature"}], "effects": [{"moveAnyNumberOfCounters": {"from": "self", "to": "target"}}]}]}
        """);

    /// <summary>"Exile two cards from your hand, then put the top cards of your library into your hand...": the hand and the top of the library are exchanged.</summary>
    private static CardDefinition ExchangeSorcery() => Make("Exchange Sorcery", "Sorcery", "{0}", null, "Exchange cards in your hand with the same number of cards from the top of your library.", """
        {"spell": {"effects": [{"exchangeHandCardsWithLibraryTop": true}]}}
        """);

    /// <summary>"Look at the top ten cards of your library. Target opponent may take one of the creature cards exiled this way.": the creatures are exiled, and the opponent may take one.</summary>
    private static CardDefinition LookSorcery() => Make("Look Sorcery", "Sorcery", "{1}", null, "Exile up to two creature cards from the top ten cards of your library. Target opponent may take one of them.", """
        {"spell": {"targets": ["opponent"], "effects": [{"lookAtTop": 10, "filter": {"types": ["creature"]}, "take": 2, "to": "exile", "rest": "shuffle"}, {"opponentMayTakeOneOfExiled": "target"}]}}
        """);

    /// <summary>"Exile the top card of your library. Until end of turn, you may play that card.": the card is playable this turn only.</summary>
    private static CardDefinition ExileTopSorcery() => Make("Exile Top Sorcery", "Sorcery", "{1}", null, "Exile the top card of your library. You may play it this turn.", """
        {"spell": {"effects": [{"exileTop": 1}, {"playExiledThisTurn": true}]}}
        """);

    /// <summary>"When this creature enters, pay {E}{E}. If you can't, return it to its owner's hand and get {E}.": the creature returns unless energy is paid.</summary>
    private static CardDefinition TitheSprite() => Make("Tithe Sprite", "Creature — Sprite", "{1}", "2/2", "When this creature enters, pay {E}{E}. If you can't, return this creature to its owner's hand and you get {E}.", """
        {"abilities": [{"trigger": "enters", "effects": [{"payEnergyOrElse": 2, "else": [{"bounce": "self"}, {"getEnergy": 1}]}]}]}
        """);

    /// <summary>"Enchant creature an opponent controls\nWhenever an opponent casts a spell that targets only one creature, you may change that spell's target to enchanted creature.":
    /// the opponent's spell aimed at a creature is aimed at the enchanted creature instead.</summary>
    private static CardDefinition RedirectAura() => Make("Redirect Aura", "Enchantment — Aura", "{1}", null, "Enchant creature an opponent controls\nWhenever an opponent casts a spell that targets only one creature, change that spell's target to enchanted creature.", """
        {"aura": {"kind": "creature", "controller": "opponent"}, "abilities": [{"trigger": "opponentCastsSpell", "filter": {"singleTarget": true}, "effects": [{"changeTarget": "triggered", "to": "attached", "must": true}]}]}
        """);

    /// <summary>"Deal 3 damage to target creature.": a spell with a single creature target.</summary>
    private static CardDefinition CreatureBolt() => Make("Creature Bolt", "Instant", "{R}", null, "Deal 3 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 3, "to": "target"}]}}
        """);

    /// <summary>"Deal 1 damage to any target.": an instant that can target any player or creature.</summary>
    private static CardDefinition AnySpark() => Make("Any Spark", "Instant", "{R}", null, "Deal 1 damage to any target.", """
        {"spell": {"targets": ["any"], "effects": [{"damage": 1, "to": "target"}], "text": "Deal 1 damage to any target."}}
        """);

    /// <summary>"Destroy target land.": a spell that can only target a land.</summary>
    private static CardDefinition LandDust() => Make("Land Dust", "Sorcery", "{R}", null, "Destroy target land.", """
        {"spell": {"targets": ["land"], "effects": [{"destroy": "target"}]}}
        """);

    /// <summary>"Enchanted-card trigger: when you cast a planeswalker spell from your graveyard, exile this card, and that spell's permanent enters with an additional loyalty counter.": the card in the graveyard.</summary>
    private static CardDefinition LoyaltyEcho() => Make("Loyalty Echo", "Enchantment", "{1}", null, "Whenever you cast a planeswalker spell from your graveyard, exile this card. That planeswalker enters with an additional loyalty counter on it.", """
        {"name": "Loyalty Echo", "abilities": [{"trigger": "castSpell", "filter": {"types": ["planeswalker"]}, "fromGraveyard": true, "effects": [{"exile": "self"}, {"entersWithAdditionalCounters": "triggered", "count": 1, "kind": "loyalty"}]}]}
        """);

    /// <summary>"Planeswalker that enters with four loyalty counters.": the walker cast in the tests.</summary>
    private static CardDefinition LoyaltyWalker() => Make("Loyalty Walker", "Planeswalker — Test", "{2}", null, "", """
        {"name": "Loyalty Walker", "entersWithCounters": 4, "entersWithCounterKind": "loyalty"}
        """);

    /// <summary>A planeswalker with no abilities, given its loyalty counters in the setup.</summary>
    private static CardDefinition Walker() => Make("Plain Walker", "Planeswalker — Test", "{2}", null, "", null);

    /// <summary>"Untap up to two lands during your untap step, unless this artifact is tapped.": a permanent that limits the untap step.</summary>
    private static CardDefinition ThawEngine() => Make("Thaw Engine", "Artifact", "{1}", null, "During your untap step, untap up to two lands you control. If this artifact is tapped, untap all lands you control instead.", """
        {"name": "Thaw Engine", "untapAtMost": 2, "untapAtMostWhileUntapped": true}
        """);

    /// <summary>"Target opponent's untap step: that player untaps at most two permanents during their untap step.": an emblem limiting the opponent's untap step.</summary>
    private static CardDefinition LimitEmblem() => Make("Limit Emblem", "Sorcery", "{1}", null, "You get an emblem with \"Each opponent untaps at most two permanents during their untap step.\"", """
        {"spell": {"effects": [{"emblem": "Test emblem", "opponentsUntapAtMost": 2, "abilities": [], "emblemText": "Each opponent untaps at most two permanents during their untap step."}]}}
        """);

    /// <summary>"Hour counters: your maximum hand size is the number of hour counters on this enchantment.": the maximum hand size from the counters.</summary>
    private static CardDefinition HourWard() => Make("Hour Ward", "Enchantment", "{1}", null, "This enchantment enters with three hour counters on it.\nYour maximum hand size is equal to the number of hour counters on this enchantment.", """
        {"entersWithCounters": 3, "entersWithCounterKind": "hour", "yourMaximumHandSizeFrom": {"counters": "hour"}}
        """);

    /// <summary>"When this creature enters, you have no maximum hand size.": the creature removes the maximum hand size for its controller.</summary>
    private static CardDefinition NoMaximumCreature() => Make("Open Sprite", "Creature — Sprite", "{1}", "1/1", "When this creature enters, you have no maximum hand size.", """
        {"abilities": [{"trigger": "enters", "effects": [{"noMaxHandSize": true}]}]}
        """);

    /// <summary>"Creatures, artifacts and players gain counters: the doubling creature of the tests.": one more counter of each kind, and one more energy.</summary>
    private static CardDefinition CounterDoubler() => Make("Counter Doubler", "Creature — Construct", "{2}", "2/2", "If you would put one or more counters on an artifact or creature you control, put one more.\nIf you would get one or more {E}, get one more.", """
        {"name": "Counter Doubler", "plusOneCountersPlusOneOn": {"types": ["artifact", "creature"], "controller": "you"}, "countersPlusOneAnyKind": true, "countersPlusOneByAnyone": true, "yourPlayerCountersPlusOne": true}
        """);

    /// <summary>"Get {E}{E}.": a sorcery that gives its caster two energy.</summary>
    private static CardDefinition EnergySpell() => Make("Energy Spell", "Sorcery", "{1}", null, "Get {E}{E}.", """
        {"spell": {"effects": [{"getEnergy": 2}], "text": "Get {E}{E}."}}
        """);

    /// <summary>"Put a +1/+1 counter on target creature.": a sorcery that puts a counter of the default kind.</summary>
    private static CardDefinition TallySeed() => Make("Tally Seed", "Sorcery", "{1}", null, "Put a +1/+1 counter on target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"counters": 1, "what": "target"}], "text": "Put a +1/+1 counter on target creature."}}
        """);

    /// <summary>"Put a -1/-1 counter on target creature.": a sorcery that puts a -1/-1 counter.</summary>
    private static CardDefinition ShrinkDust() => Make("Shrink Dust", "Sorcery", "{1}", null, "Put a -1/-1 counter on target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"counters": 1, "kind": "minusOneMinusOne", "what": "target"}], "text": "Put a -1/-1 counter on target creature."}}
        """);

    /// <summary>"As this artifact enters, choose a color. Basic lands of the chosen color produce one additional mana of that color.": the chosen color is red.</summary>
    private static CardDefinition HueStone() => Make("Hue Stone", "Artifact", "{0}", null, "As this artifact enters, choose a color.\nWhenever a basic land of the chosen color is tapped for mana, it produces one additional mana of that color.", """
        {"name": "Hue Stone", "chooseOnEnter": "color", "landManaBonus": "basicChosenColor"}
        """);

    /// <summary>"Whenever a land you control is exiled..." : a land of the same type as the exiled land produces an additional mana of its type.</summary>
    private static CardDefinition NamesakeRelic() => Make("Namesake Relic", "Artifact", "{0}", null, "Lands of the same land type as a land you exiled with this artifact produce an additional mana of that type.\nAs this artifact enters, you may exile target land you control.", """
        {"name": "Namesake Relic", "landManaBonus": "namesakeOfExiledSameType", "abilities": [{"trigger": "enters", "targets": ["land:you"], "effects": [{"may": "Exile the land?", "effects": [{"exile": "target", "linked": true}]}]}]}
        """);

    /// <summary>"Spells your opponents cast cost {3} more to cast, except on their own turn.": an artifact that taxes the opponent's spells.</summary>
    private static CardDefinition TaxTotem() => Make("Tax Totem", "Artifact", "{0}", null, "Each spell costs {3} more to cast except during its controller's turn.", """
        {"name": "Tax Totem", "abilities": [{"spellCostIncrease": {"spells": {}, "amount": 3, "exceptOnCastersTurn": true}, "text": "Each spell costs {3} more to cast except during its controller's turn."}]}
        """);

    /// <summary>"Crew 3\n{Remove a loyalty counter from a planeswalker you control}: This Vehicle becomes an artifact creature until end of turn.": a Vehicle that is crewed by
    /// removing loyalty.</summary>
    private static CardDefinition LoyaltyVehicle() => Make("Loyalty Vehicle", "Artifact — Vehicle", "{0}", "4/4", "Crew 3\nRemove a loyalty counter from a planeswalker you control instead of crewing this Vehicle: this Vehicle becomes an artifact creature.", """
        {"name": "Loyalty Vehicle", "abilities": [{"cost": "removeLoyaltyInsteadOfCrew", "effects": [{"become": "self", "addTypes": ["creature"]}]}]}
        """, null, "Crew");

    /// <summary>"Crew 3\nAt end of combat, if this Vehicle attacked or blocked this combat, put a velocity counter on it.": a Vehicle that counts its combats.</summary>
    private static CardDefinition VelocityCart() => Make("Velocity Cart", "Artifact — Vehicle", "{0}", "4/4", "Crew 3\nAt end of combat, if this Vehicle attacked or blocked this combat, put a velocity counter on it.", """
        {"name": "Velocity Cart", "abilities": [{"trigger": "endOfCombat", "if": "attackedOrBlockedThisCombat", "effects": [{"counters": 1, "what": "self", "kind": "velocity"}]}]}
        """, null, "Crew");

    /// <summary>"Crew 3": a plain Vehicle with no script of its own.</summary>
    private static CardDefinition PlainCart() => Make("Plain Cart", "Artifact — Vehicle", "{0}", "4/4", "Crew 3", """
        {"name": "Plain Cart"}
        """, null, "Crew");

    /// <summary>"Target Vehicle gets +2/+2 until end of turn.": an instant that pumps a Vehicle.</summary>
    private static CardDefinition VehiclePump() => Make("Vehicle Pump", "Instant", "{0}", null, "Target Vehicle gets +2/+2 until end of turn.", """
        {"spell": {"targets": [{"kind": "permanent", "filter": {"subtype": "Vehicle"}, "text": "target Vehicle"}], "effects": [{"pump": [2, 2], "what": "target"}], "text": "Target Vehicle gets +2/+2 until end of turn."}}
        """);

    /// <summary>"When an opponent... at the beginning of each upkeep, if the chosen opponent is that player, this artifact deals damage to that player equal to the number of
    /// cards in their hand minus four.": the chosen opponent's upkeep.</summary>
    private static CardDefinition OathIdol() => Make("Oath Idol", "Artifact", "{0}", null, "As this artifact enters, choose an opponent.\nAt the beginning of the upkeep of the chosen opponent, that player is dealt damage equal to the number of cards in their hand minus four.", """
        {"name": "Oath Idol", "chooseOnEnter": "opponent", "abilities": [{"trigger": "eachUpkeep", "when": "triggeredPlayerIsChosen", "effects": [{"damage": {"sum": ["triggeredPlayerHandSize", -4]}, "to": "triggeredPlayer"}]}]}
        """);

    /// <summary>"Reveal cards from the top of your library until you reveal an artifact card. Put that card onto the battlefield, then this spell deals damage to you equal to the number
    /// of cards revealed this way.": the revealed cards.</summary>
    private static CardDefinition RevealSorcery() => Make("Reveal Sorcery", "Sorcery", "{1}", null, "Reveal cards from the top of your library until you reveal an artifact card. Put that card onto the battlefield, then this spell deals damage to you equal to the number of cards revealed this way.", """
        {"spell": {"effects": [{"revealUntil": {"types": ["artifact"]}, "to": "battlefield"}, {"damage": "revealedUntilThisWay", "to": "you"}]}}
        """);

    /// <summary>"Deal damage to each opponent equal to two more than the number of creatures you control.": a quantity with an offset.</summary>
    private static CardDefinition BurstSorcery() => Make("Burst Sorcery", "Sorcery", "{1}", null, "Deal damage to each opponent equal to two plus the number of creatures you control.", """
        {"spell": {"effects": [{"damage": {"count": {"types": ["creature"], "controller": "you"}, "offset": 2}, "to": "opponents"}], "text": "Deal damage to each opponent equal to two plus the number of creatures you control."}}
        """);

    /// <summary>"Choose a nonartifact, nonland card name. Target opponent reveals their hand. Deal 3 damage to that player for each card with the chosen name revealed this way.": the
    /// names offered exclude artifacts and lands.</summary>
    private static CardDefinition NameShade() => Make("Name Shade", "Sorcery", "{0}", null, "Choose a nonartifact, nonland card name. Target opponent reveals their hand. Name Shade deals 3 damage to that player for each card with the chosen name revealed this way.", """
        {"name": "Name Shade", "spell": {"targets": ["opponent"], "effects": [{"nameAndExile": "target", "nameFilter": {"not": ["artifact", "land"]}, "damagePerRevealed": 3, "all": true}], "text": "Choose a nonartifact, nonland card name. Target opponent reveals their hand. Name Shade deals 3 damage to that player for each card with the chosen name revealed this way."}}
        """);

    /// <summary>"If you would lose the game, instead exile this creature and your life total becomes 20.": a loss replaced by a creature.</summary>
    private static CardDefinition LossGuard(string name = "Loss Guard") => Make(name, "Creature — Guard", "{2}", "5/5", "If you would lose the game, instead exile this creature and your life total becomes 20.", $$"""
        {"name": "{{name}}", "loseGameInstead": [{"exile": "self"}, {"lifeBecomes": 20}]}
        """);

    /// <summary>"Deal 5 damage to each creature and each player.": a sorcery that damages everything.</summary>
    private static CardDefinition Quake() => Make("Quake", "Sorcery", "{1}", null, "Deal 5 damage to each creature and each player.", """
        {"spell": {"effects": [{"damage": 5, "to": {"each": {"types": ["creature"]}}}, {"damage": 5, "to": "everyone"}], "text": "Deal 5 damage to each creature and each player."}}
        """);

    /// <summary>"Deal 5 damage to target player.": an instant that damages a player.</summary>
    private static CardDefinition Jab(int amount) => Make("Searing Jab", "Instant", "{R}", null, $"Deal {amount} damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": AMOUNT, "to": "target"}], "text": "Deal AMOUNT damage to target player."}}
        """.Replace("AMOUNT", amount.ToString()));

    /// <summary>"Proliferate.": a sorcery that proliferates.</summary>
    private static CardDefinition SpreadSpell() => Make("Spread Spell", "Sorcery", "{0}", null, "Proliferate.", """
        {"spell": {"effects": [{"proliferate": true}], "text": "Proliferate."}}
        """);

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

    /// <summary>Casts the spell or ability chosen by the given function (player 0 and player 1 alike), taps the land for the given type once ready, and returns the pool of
    /// that type right after the tap.</summary>
    private static async Task<int> PoolAfterTap(Duel duel, PlayerId owner, CardId land, ManaType type, int turn, Func<IReadOnlyList<PlayerAction>, PlayerAction?> before, Func<bool> ready)
    {
        var tapped = false;
        var result = -1;
        PlayerAction Act(IReadOnlyList<PlayerAction> legal)
        {
            if (before(legal) is { } first) return first;
            if (!tapped && ready() && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == land && a.Type == type) is { } tap)
            {
                tapped = true;
                return tap;
            }
            // The mana is still in the pool on the next priority of the same step.
            if (tapped && result < 0) result = duel.Game.State.GetPlayer(owner).ManaPool.AllOf(type);
            return PassPriority.Instance;
        }
        duel.Attacker.Act = (_, legal) => Act(legal);
        duel.Defender.Act = (_, legal) => Act(legal);

        await duel.RunUntilTurn(turn);

        return result;
    }

    /// <summary>"Vehicle crewed by removing loyalty": with no creatures and a planeswalker of loyalty four, the Vehicle's ability is offered and the planeswalker goes to three
    /// loyalty; without a planeswalker it is not offered.</summary>
    [Fact]
    public async Task RemovingLoyaltyCrewsTheVehicleOnlyWithAPlaneswalker()
    {
        Assert.Equal((true, 3, true), await LoyaltyCrew(planeswalker: true));
        Assert.False((await LoyaltyCrew(planeswalker: false)).Offered);
    }

    /// <summary>Whether the loyalty crew ability is offered and taken, the loyalty left on the planeswalker, and whether the Vehicle is a creature afterwards.</summary>
    private static async Task<(bool Offered, int Loyalty, bool Creature)> LoyaltyCrew(bool planeswalker)
    {
        var duel = new Duel();
        var vehicle = duel.Add(Duel.P0, LoyaltyVehicle());
        var walker = planeswalker ? duel.Add(Duel.P0, Walker()) : (CardId?)null;
        if (walker is { } id) duel.Card(id).Counters[CounterKind.Loyalty] = 4;
        var offered = false;
        var done = false;
        // The Vehicle is a creature until the end of the turn, so it is looked at on the turn it is crewed.
        var creature = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (done)
            {
                creature |= duel.Card(vehicle).IsCreature;
                return PassPriority.Instance;
            }
            if (Ability(vehicle, 0)(legal) is { } use)
            {
                offered = true;
                done = true;
                return use;
            }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (offered, walker is { } w ? duel.Card(w).CounterCount(CounterKind.Loyalty) : -1, creature);
    }

    /// <summary>"At end of combat, if this Vehicle attacked or blocked this combat, put a velocity counter on it": one counter after an attack, none without one, and one
    /// after a block on the opponent's turn.</summary>
    [Fact]
    public async Task AVehicleThatAttacksOrBlocksGetsAVelocityCounter()
    {
        Assert.Equal((1, 0, 1), (await VelocityAfterCombat(attacks: true, blocks: false), await VelocityAfterCombat(attacks: false, blocks: false), await VelocityAfterCombat(attacks: false, blocks: true)));
    }

    /// <summary>The velocity counters on the Vehicle after the combat: crewed and attacking on turn 1, or crewed and blocking on turn 2.</summary>
    private static async Task<int> VelocityAfterCombat(bool attacks, bool blocks)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, Bear("Crew Bear", "3/3"));
        var cart = duel.Add(Duel.P0, VelocityCart());
        var raider = duel.Add(Duel.P1, Bear("Raider Bear"));
        var crewed = false;
        duel.Attacker.Act = (_, legal) =>
        {
            var turn = duel.Game.State.TurnNumber;
            // The Vehicle's script has a triggered ability, so its crew ability is the second one (index 1).
            if (!crewed && ((attacks && turn == 1) || (blocks && turn == 2)) && Ability(cart, 1)(legal) is { } crew)
            {
                crewed = true;
                return crew;
            }
            return PassPriority.Instance;
        };
        duel.Attacker.Attack = (_, possible, defenders) =>
            attacks && duel.Game.State.TurnNumber == 1 && possible.Contains(cart) ? new[] { new AttackDeclaration(cart, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Attack = (_, possible, defenders) =>
            blocks && duel.Game.State.TurnNumber == 2 && possible.Contains(raider) ? new[] { new AttackDeclaration(raider, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Block = (_, _) => blocks && duel.Game.State.TurnNumber == 2 ? new[] { new BlockDeclaration(cart, raider) } : Array.Empty<BlockDeclaration>();

        await duel.RunUntilTurn(3);

        return duel.Card(cart).CounterCount(CounterKind.Velocity);
    }

    /// <summary>"Counter Tally: put another counter of a kind you choose of the chosen kind gets one more, and a player's energy gets one more.</summary>
    [Fact]
    public async Task AnotherCounterOfTheChosenKindIsAddedToACreatureOrAPlayer()
    {
        Assert.Equal(((2, 1), 4), (await ChargeAfterAnotherCounter(), await EnergyAfterAnotherCounter()));
    }

    /// <summary>The charge and +1/+1 counters of the creature after its ability chooses the charge kind.</summary>
    private static async Task<(int Charge, int PlusOne)> ChargeAfterAnotherCounter()
    {
        var duel = new Duel();
        var tally = duel.Add(Duel.P0, CounterTally());
        duel.Card(tally).Counters[CounterKind.PlusOnePlusOne] = 1;
        duel.Card(tally).Counters[CounterKind.Charge] = 1;
        duel.Attacker.Targets = Pick(tally);
        duel.Attacker.Option = (_, request) => request.Options.ToList().FindIndex(o => o.Contains("harge", StringComparison.OrdinalIgnoreCase));
        duel.Attacker.Act = (_, legal) => Ability(tally, 0)(legal) ?? PassPriority.Instance;

        await duel.RunUntilTurn();

        return (duel.Card(tally).CounterCount(CounterKind.Charge), duel.Card(tally).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>The energy of player 0 after its ability targets player 0, who has three energy.</summary>
    private static async Task<int> EnergyAfterAnotherCounter()
    {
        var duel = new Duel();
        var tally = duel.Add(Duel.P0, CounterTally());
        duel.Game.State.GetPlayer(Duel.P0).Energy = 3;
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
        duel.Attacker.Act = (_, legal) => Ability(tally, 0)(legal) ?? PassPriority.Instance;

        await duel.RunUntilTurn();

        return duel.Game.State.GetPlayer(Duel.P0).Energy;
    }

    /// <summary>"Move any number of +1/+1 counters from this creature to another target creature": the number chosen moves, and zero moves none.</summary>
    [Fact]
    public async Task CountersMoveToAnotherCreatureOnlyForTheNumberChosen()
    {
        Assert.Equal(((1, 2), (3, 0)), (await CountersMoved(2), await CountersMoved(0)));
    }

    /// <summary>The +1/+1 counters left on the entering creature and the number put on the other creature, when the number chosen is the given one.</summary>
    private static async Task<(int Self, int Other)> CountersMoved(int chosen)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P0, Bear());
        var mover = duel.InHand(Duel.P0, CounterMover());
        duel.Attacker.Number = (_, _) => chosen;
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(mover));

        await duel.RunUntilTurn();

        return (duel.Card(mover).CounterCount(CounterKind.PlusOnePlusOne), duel.Card(bear).CounterCount(CounterKind.PlusOnePlusOne));
    }

    /// <summary>"Exchange cards in your hand with the same number of cards from the top of your library": two cards are exchanged with the two on top, and none changes nothing.</summary>
    [Fact]
    public async Task HandCardsAreExchangedWithTheTopOfTheLibrary()
    {
        Assert.Equal(((3, 2, 2), (3, 0, 0)), (await ExchangeResult(exile: 2), await ExchangeResult(exile: 0)));
    }

    /// <summary>The hand size after the spell, how many of the two former top cards are in hand, and how many of the exiled cards are on top of the library.</summary>
    private static async Task<(int Hand, int TopInHand, int ExiledOnTop)> ExchangeResult(int exile)
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, ExchangeSorcery());
        var first = duel.InHand(Duel.P0, Bear("Hand Bear"));
        var second = duel.InHand(Duel.P0, Bear("Hand Bear"));
        var third = duel.InHand(Duel.P0, Bear("Hand Bear"));
        var top = new[] { duel.InHand(Duel.P0, Bear("Top Bear")), duel.InHand(Duel.P0, Bear("Top Bear")) };
        var chosen = new[] { first, second }.Take(exile).ToList();
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            // The library is shuffled when the game starts, so the two cards are put on its top now.
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, top);
                arranged = true;
            }
            return steps(view, legal);
        };
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => chosen.Contains(c.Id)).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        return (player.Hand.Count, top.Count(id => duel.Card(id).Zone == Zone.Hand), player.Library.Take(2).Count(chosen.Contains));
    }

    /// <summary>"Look at the top ten cards, exile up to two creatures, and the opponent may take one": the opponent takes one (one creature each), or declines (both are with
    /// player 0).</summary>
    [Fact]
    public async Task TheOpponentMayTakeOneOfTheExiledCreatures()
    {
        Assert.Equal(((1, 1, true), (2, 0, true)), (await ExiledCreatures(take: true), await ExiledCreatures(take: false)));
    }

    /// <summary>How many of the two exiled creatures end under each player's control, and whether both are owned by player 0.</summary>
    private static async Task<(int Mine, int Theirs, bool OwnedByP0)> ExiledCreatures(bool take)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, LookSorcery());
        var first = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var second = duel.InHand(Duel.P0, Bear("Spare Bear"));
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, new[] { first, second });
                arranged = true;
            }
            return steps(view, legal);
        };
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == first || o.Id == second).Take(request.Max).Select(o => o.Id).ToList();
        duel.Defender.YesNo = (_, _) => take;
        duel.Defender.Choose = (_, request) => take ? request.Options.Take(1).Select(c => c.Id).ToList() : new List<CardId>();

        await duel.RunUntilTurn();

        var cards = new[] { first, second }.Select(duel.Card).ToList();
        return (
            cards.Count(c => c.Zone == Zone.Battlefield && c.Controller == Duel.P0),
            cards.Count(c => c.Zone == Zone.Battlefield && c.Controller == Duel.P1),
            cards.All(c => c.Owner == Duel.P0));
    }

    /// <summary>"Exile the top card of your library. You may play it this turn": the card is playable this turn, and not on the next turn.</summary>
    [Fact]
    public async Task AnExiledCardIsPlayableOnlyThisTurn()
    {
        Assert.Equal((true, false), await ExiledCardPlayable());
    }

    /// <summary>Whether the exiled creature is offered to player 0 on turn 1 after the spell and on turn 3, its next turn.</summary>
    private static async Task<(bool ThisTurn, bool NextTurn)> ExiledCardPlayable()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var spell = duel.InHand(Duel.P0, ExileTopSorcery());
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var arranged = false;
        var thisTurn = false;
        var nextTurn = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, new[] { bear });
                arranged = true;
            }
            if (duel.Card(bear).Zone == Zone.Exile)
            {
                if (duel.Game.State.TurnNumber == 1) thisTurn |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
                if (duel.Game.State.TurnNumber == 3) nextTurn |= legal.OfType<CastSpell>().Any(c => c.Card == bear);
            }
            return steps(view, legal);
        };

        await duel.RunUntilTurn(4);

        return (thisTurn, nextTurn);
    }

    /// <summary>"When this creature enters, pay {E}{E}. If you can't, return it to its owner's hand and get {E}": with no energy the creature returns and gets one energy;
    /// with two energy it stays and the energy is paid.</summary>
    [Fact]
    public async Task AnEnteringCreatureReturnsToHandUnlessEnergyIsPaid()
    {
        Assert.Equal(((Zone.Hand, 1), (Zone.Battlefield, 0)), (await EnteredWithEnergy(0), await EnteredWithEnergy(2)));
    }

    /// <summary>The zone of the creature and the energy of player 0 after it enters with the given energy.</summary>
    private static async Task<(Zone Zone, int Energy)> EnteredWithEnergy(int energy)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Game.State.GetPlayer(Duel.P0).Energy = energy;
        var creature = duel.InHand(Duel.P0, TitheSprite());
        duel.Attacker.Act = Steps(Cast(creature));

        await duel.RunUntilTurn();

        return (duel.Card(creature).Zone, duel.Game.State.GetPlayer(Duel.P0).Energy);
    }

    /// <summary>"Whenever an opponent casts a spell that targets only one creature, change its target to enchanted creature": the opponent's spell aimed at a creature hits the
    /// enchanted creature instead, and a spell that can only target a land is not changed.</summary>
    [Fact]
    public async Task AnOpponentsSpellAimedAtACreatureIsRedirectedToTheEnchantedCreature()
    {
        Assert.Equal(((Zone.Graveyard, Zone.Battlefield), Zone.Graveyard), (await SpellRedirected(), await LandSpellUnchanged()));
    }

    /// <summary>The zones of the enchanted creature of player 1 and of player 0's creature after player 1's spell aimed at player 0's creature on turn 2.</summary>
    private static async Task<(Zone Enchanted, Zone Own)> SpellRedirected()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var enchanted = duel.Add(Duel.P1, Bear("Guard Bear"));
        var own = duel.Add(Duel.P0, Bear("Plain Bear"));
        var aura = duel.InHand(Duel.P0, RedirectAura());
        var bolt = duel.InHand(Duel.P1, CreatureBolt());
        duel.Attacker.Targets = Pick(enchanted);
        duel.Attacker.Act = Steps(Cast(aura));
        duel.Defender.Targets = Pick(own);
        var boltSteps = Steps(Cast(bolt));
        duel.Defender.Act = (view, legal) => duel.Game.State.TurnNumber == 2 ? boltSteps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn(3);

        return (duel.Card(enchanted).Zone, duel.Card(own).Zone);
    }

    /// <summary>The zone of player 0's Mountain after player 1 casts a spell that can only target a land at it, with the aura on the battlefield.</summary>
    private static async Task<Zone> LandSpellUnchanged()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var enchanted = duel.Add(Duel.P1, Bear("Guard Bear"));
        var aura = duel.InHand(Duel.P0, RedirectAura());
        var mountain = duel.Add(Duel.P0, GenericCards.Mountain);
        var dust = duel.InHand(Duel.P1, LandDust());
        duel.Attacker.Targets = Pick(enchanted);
        duel.Attacker.Act = Steps(Cast(aura));
        duel.Defender.Targets = Pick(mountain);
        var dustSteps = Steps(Cast(dust));
        duel.Defender.Act = (view, legal) => duel.Game.State.TurnNumber == 2 ? dustSteps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn(3);

        return duel.Card(mountain).Zone;
    }

    /// <summary>"Entering with an additional loyalty counter, when you cast a planeswalker spell from your graveyard": the walker enters with five loyalty, and the card in the
    /// graveyard is exiled.</summary>
    [Fact]
    public async Task ACardInTheGraveyardAddsLoyaltyToThePlaneswalkerCastFromIt()
    {
        Assert.Equal((5, Zone.Exile), await LoyaltyAfterCast());
    }

    /// <summary>The loyalty of the planeswalker cast by player 0 and the zone of the card that was in the graveyard.</summary>
    private static async Task<(int Loyalty, Zone Echo)> LoyaltyAfterCast()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var echo = PutInGraveyard(duel, Duel.P0, LoyaltyEcho());
        var walker = duel.InHand(Duel.P0, LoyaltyWalker());
        duel.Attacker.Act = Steps(Cast(walker));

        await duel.RunUntilTurn();

        return (duel.Card(walker).CounterCount(CounterKind.Loyalty), duel.Card(echo).Zone);
    }

    /// <summary>"Untap up to two lands during your untap step, unless this artifact is tapped": two of four tapped lands untap, and all four when the artifact is tapped.</summary>
    [Fact]
    public async Task AnUntapStepUntapsAtMostTwoLandsUnlessTheArtifactIsTapped()
    {
        Assert.Equal((2, 4), (await UntappedLandsAfterUntapStep(artifactTapped: false), await UntappedLandsAfterUntapStep(artifactTapped: true)));
    }

    /// <summary>The number of untapped lands of player 0 after its untap step, with four tapped lands and the artifact of player 0 untapped or tapped.</summary>
    private static async Task<int> UntappedLandsAfterUntapStep(bool artifactTapped)
    {
        var duel = new Duel();
        var lands = new List<CardId>();
        for (int i = 0; i < 4; i++)
        {
            var land = duel.Add(Duel.P0, GenericCards.Mountain);
            duel.Card(land).Tapped = true;
            lands.Add(land);
        }
        // Tapped under player 1's control, it doesn't untap in player 0's untap step.
        var artifact = duel.Add(artifactTapped ? Duel.P1 : Duel.P0, ThawEngine());
        duel.Card(artifact).Tapped = artifactTapped;

        await duel.RunUntilTurn(2);

        return lands.Count(id => !duel.Card(id).Tapped);
    }

    /// <summary>"Each opponent untaps at most two permanents during their untap step": the opponent untaps two of its four tapped lands on its turn, and player 0 untaps all of its
    /// own lands on its next turn.</summary>
    [Fact]
    public async Task AnEmblemLimitsTheOpponentsUntapStepOnly()
    {
        Assert.Equal((2, 5), await UntapsWithEmblem());
    }

    /// <summary>The number of untapped lands of player 1 at the start of turn 3, and of player 0 at the start of turn 4 (five lands).</summary>
    private static async Task<(int Opponent, int Own)> UntapsWithEmblem()
    {
        var duel = new Duel();
        var own = new List<CardId> { duel.Add(Duel.P0, GenericCards.Mountain) };
        var emblem = duel.InHand(Duel.P0, LimitEmblem());
        duel.Attacker.Act = Steps(Cast(emblem));
        var opponent = new List<CardId>();
        for (int i = 0; i < 4; i++)
        {
            var land = duel.Add(Duel.P1, GenericCards.Mountain);
            duel.Card(land).Tapped = true;
            opponent.Add(land);
        }
        for (int i = 0; i < 4; i++)
        {
            var land = duel.Add(Duel.P0, GenericCards.Mountain);
            duel.Card(land).Tapped = true;
            own.Add(land);
        }
        int opponentUntapped = -1, ownUntapped = -1;
        duel.Game.EventRaised += e =>
        {
            if (e is TurnBegan t && t.TurnNumber == 3) opponentUntapped = opponent.Count(id => !duel.Card(id).Tapped);
            if (e is TurnBegan u && u.TurnNumber == 4) ownUntapped = own.Count(id => !duel.Card(id).Tapped);
        };

        await duel.RunUntilTurn(4);

        return (opponentUntapped, ownUntapped);
    }

    /// <summary>"Maximum hand size from hour counters": with seven cards and no other effect, the hand is cut to three at the end of the turn; a creature that says "no maximum
    /// hand size" that enters after the enchantment stops the discard, and one that enters before does not.</summary>
    [Fact]
    public async Task TheMaximumHandSizeFromTheCountersAppliesUnlessNoMaximumEntersAfterIt()
    {
        Assert.Equal((3, 7, 3), (await HandAfterTurnOne(HandOrder.Plain), await HandAfterTurnOne(HandOrder.NoMaximumEntersAfter), await HandAfterTurnOne(HandOrder.NoMaximumEntersBefore)));
    }

    /// <summary>The order of the enchantment and of the "no maximum hand size" creature in the test.</summary>
    private enum HandOrder { Plain, NoMaximumEntersAfter, NoMaximumEntersBefore }

    /// <summary>The hand size of player 0 at the end of its first turn, with seven cards and the enchantment and the creature in the order given.</summary>
    private static async Task<int> HandAfterTurnOne(HandOrder order)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        if (order == HandOrder.NoMaximumEntersBefore)
        {
            var creature = duel.InHand(Duel.P0, NoMaximumCreature());
            var ward = duel.InHand(Duel.P0, HourWard());
            duel.Attacker.Act = Steps(Cast(creature), Cast(ward));
        }
        else
        {
            var ward = duel.Add(Duel.P0, HourWard());
            duel.Card(ward).Counters[CounterKind.Hour] = 3;
            if (order == HandOrder.NoMaximumEntersAfter)
            {
                var creature = duel.InHand(Duel.P0, NoMaximumCreature());
                duel.Attacker.Act = Steps(Cast(creature));
            }
        }
        for (int i = 0; i < 7; i++) duel.InHand(Duel.P0, Bear("Hand Bear"));

        await duel.RunUntilTurn();

        return HandSize(duel, Duel.P0);
    }

    /// <summary>"Creatures and players get one more counter": one more +1/+1 counter on the creature, one more energy, and one more -1/-1 counter placed on the creature by the
    /// opponent; with two doublers the energy gets two more, and the opponent's counter on its own creature gets none.</summary>
    [Fact]
    public async Task CounterPlacementsAreIncreasedByOnePerDoubler()
    {
        Assert.Equal((3, 2, 2, 4, 1), (
            await EnergyAfterGain(doublers: 1),
            await CountersAfter(1, Duel.P0, TallySeed(), Duel.P0, "Plain Bear", CounterKind.PlusOnePlusOne),
            await CountersAfter(1, Duel.P1, ShrinkDust(), Duel.P0, "Big Bear", CounterKind.MinusOneMinusOne),
            await EnergyAfterGain(doublers: 2),
            await CountersAfter(2, Duel.P1, TallySeed(), Duel.P1, "Plain Bear", CounterKind.PlusOnePlusOne)));
    }

    /// <summary>The energy of player 0 after its spell gives two, with the given number of doublers.</summary>
    private static async Task<int> EnergyAfterGain(int doublers)
    {
        var duel = new Duel();
        for (int i = 0; i < doublers; i++) duel.Add(Duel.P0, CounterDoubler());
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, EnergySpell());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn(3);

        return duel.Game.State.GetPlayer(Duel.P0).Energy;
    }

    /// <summary>The counters of the given kind on a creature after a spell of the caster puts one counter on it, with the given number of doublers of player 0.</summary>
    private static async Task<int> CountersAfter(int doublers, PlayerId caster, CardDefinition spell, PlayerId owner, string name, CounterKind kind)
    {
        var duel = new Duel();
        for (int i = 0; i < doublers; i++) duel.Add(Duel.P0, CounterDoubler());
        duel.Lands(caster, 1);
        var bear = duel.Add(owner, Bear(name, kind == CounterKind.MinusOneMinusOne ? "5/5" : "2/2"));
        var card = duel.InHand(caster, spell);
        var steps = Steps(Cast(card));
        var targets = Pick(bear);
        if (caster == Duel.P0)
        {
            duel.Attacker.Targets = targets;
            duel.Attacker.Act = steps;
        }
        else
        {
            duel.Defender.Targets = targets;
            duel.Defender.Act = steps;
        }

        await duel.RunUntilTurn(3);

        return duel.Card(bear).CounterCount(kind);
    }

    /// <summary>"Proliferate": with two doublers and two energy, the chosen creature gets a counter and player 0 gets energy, one more than the proliferate gives.</summary>
    [Fact]
    public async Task ProliferateGoesThroughTheSameCounterIncrease()
    {
        Assert.Equal(4, await EnergyAfterProliferate());
    }

    /// <summary>The energy of player 0 after proliferate, with the creature of the doubler's kind chosen and two energy before.</summary>
    private static async Task<int> EnergyAfterProliferate()
    {
        var duel = new Duel();
        var doubler = duel.Add(Duel.P0, CounterDoubler());
        duel.Card(doubler).Counters[CounterKind.PlusOnePlusOne] = 1;
        duel.Game.State.GetPlayer(Duel.P0).Energy = 2;
        var spell = duel.InHand(Duel.P0, SpreadSpell());
        // Proliferate lets the controller choose the permanents with counters: the doubler is chosen, and the energy of player 0 is given another.
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == doubler).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return duel.Game.State.GetPlayer(Duel.P0).Energy;
    }

    /// <summary>"Choose a color": a red choice gives a Mountain RR, a nonbasic land that taps for red gives one R, a Forest gives one G, and the opponent's Mountain gives RR.</summary>
    [Fact]
    public async Task ABasicLandOfTheChosenColorTapsForAnExtraMana()
    {
        Assert.Equal((2, 1, 1, 2), (
            await PoolFromLand(GenericCards.Mountain, Duel.P0, ManaType.Red),
            await PoolFromLand(EmberField(), Duel.P0, ManaType.Red),
            await PoolFromLand(GenericCards.Forest, Duel.P0, ManaType.Green),
            await PoolFromLand(GenericCards.Mountain, Duel.P1, ManaType.Red)));
    }

    /// <summary>"{T}: Add {R}.": a nonbasic land that taps for red.</summary>
    private static CardDefinition EmberField() => Make("Ember Field", "Land", null, null, "{T}: Add {R}.", """
        { "abilities": [{ "cost": "{T}", "effects": [{ "addMana": "{R}" }], "text": "{T}: Add {R}." }] }
        """);

    /// <summary>The pool of the given type after the land of the owner is tapped, with the red Hue Stone in play.</summary>
    private static async Task<int> PoolFromLand(CardDefinition land, PlayerId owner, ManaType type)
    {
        var duel = new Duel();
        var stone = duel.InHand(Duel.P0, HueStone());
        var source = duel.Add(owner, land);
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Red");
        return await PoolAfterTap(duel, owner, source, type, owner == Duel.P1 ? 3 : 2,
            legal => duel.Card(stone).Zone == Zone.Hand ? Cast(stone)(legal) : null,
            () => duel.Card(stone).Zone == Zone.Battlefield);
    }

    /// <summary>"Choose a land type of an exiled land": after the Forest is exiled with the artifact, another Forest gives GG, and an Island gives one U.</summary>
    [Fact]
    public async Task ALandOfAnExiledLandTypeTapsForAnExtraMana()
    {
        Assert.Equal((2, 1), (await PoolAfterExile(GenericCards.Forest, ManaType.Green), await PoolAfterExile(GenericCards.Island, ManaType.Blue)));
    }

    /// <summary>The pool of the given type after tapping the land, once the Forest of player 0 is exiled by the artifact that enters.</summary>
    private static async Task<int> PoolAfterExile(CardDefinition land, ManaType type)
    {
        var duel = new Duel();
        var relic = duel.InHand(Duel.P0, NamesakeRelic());
        var exiled = duel.Add(Duel.P0, GenericCards.Forest);
        var source = duel.Add(Duel.P0, land);
        duel.Attacker.Targets = Pick(exiled);
        return await PoolAfterTap(duel, Duel.P0, source, type, 2,
            legal => duel.Card(relic).Zone == Zone.Hand ? Cast(relic)(legal) : null,
            () => duel.Card(exiled).Zone == Zone.Exile);
    }

    /// <summary>"Each spell costs {3} more except during its controller's turn": player 1 casts a one-mana instant with one land on its own turn, and with four lands on
    /// player 0's turn.</summary>
    [Fact]
    public async Task AnOpponentsSpellCostsThreeMoreExceptOnItsOwnTurn()
    {
        Assert.Equal((false, true, true), (await CastableOnTurn(lands: 1, turn: 1), await CastableOnTurn(lands: 1, turn: 2), await CastableOnTurn(lands: 4, turn: 1)));
    }

    /// <summary>Whether player 1 is offered the one-mana instant on the given turn, with the given number of Mountains.</summary>
    private static async Task<bool> CastableOnTurn(int lands, int turn)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, TaxTotem());
        duel.Lands(Duel.P1, lands);
        var spell = duel.InHand(Duel.P1, AnySpark());
        var offered = false;
        duel.Defender.Act = (_, legal) =>
        {
            offered |= duel.Game.State.TurnNumber == turn && legal.OfType<CastSpell>().Any(c => c.Card == spell);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(turn + 1);

        return offered;
    }

    /// <summary>"Crew 3" and "Target Vehicle gets +2/+2": the Vehicle, pumped in response to its crew ability, is 6/6 once it is crewed.</summary>
    [Fact]
    public async Task APumpOnAVehicleAppliesOnceItIsCrewed()
    {
        Assert.Equal((6, 6), await CrewedVehicleSize());
    }

    /// <summary>The power and toughness of the Vehicle after it is crewed and pumped in response to the crew ability.</summary>
    private static async Task<(int Power, int Toughness)> CrewedVehicleSize()
    {
        var duel = new Duel();
        var cart = duel.Add(Duel.P0, PlainCart());
        var crewBear = duel.Add(Duel.P0, Bear("Crew Bear", "3/3"));
        var pump = duel.InHand(Duel.P0, VehiclePump());
        var crewed = false;
        var size = (Power: -1, Toughness: -1);
        duel.Attacker.Targets = Pick(cart);
        duel.Attacker.Act = (_, legal) =>
        {
            if (!crewed && Ability(cart, 0)(legal) is { } crew)
            {
                crewed = true;
                return crew;
            }
            // The pump is cast while the crew ability is on the stack, so it resolves first.
            if (crewed && duel.Card(pump).Zone == Zone.Hand && Cast(pump)(legal) is { } cast) return cast;
            if (size.Power < 0 && duel.Card(pump).Zone == Zone.Graveyard && duel.Card(cart).IsCreature)
                size = (duel.Card(cart).Power, duel.Card(cart).Toughness);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return size;
    }

    /// <summary>"Deal damage to each opponent equal to two plus the number of creatures you control": one creature gives three damage, none gives two.</summary>
    [Fact]
    public async Task AQuantityWithAnOffsetAddsToTheCount()
    {
        Assert.Equal((17, 18), (await OpponentLifeAfterBurst(creatures: 1), await OpponentLifeAfterBurst(creatures: 0)));
    }

    /// <summary>The life of player 1 after the sorcery, with the given number of creatures of player 0.</summary>
    private static async Task<int> OpponentLifeAfterBurst(int creatures)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        for (int i = 0; i < creatures; i++) duel.Add(Duel.P0, Bear());
        var spell = duel.InHand(Duel.P0, BurstSorcery());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return Life(duel, Duel.P1);
    }

    /// <summary>"Choose a nonartifact, nonland card name": the names offered have no artifact and no land, and the creature card in hand is offered.</summary>
    [Fact]
    public async Task TheNamesOfferedAreNeitherArtifactsNorLands()
    {
        var offered = await NamesOffered();
        Assert.Equal((false, false, true), (offered.Contains("Dull Trinket"), offered.Contains("Quarry Hall"), offered.Contains("Hunter Pact")));
    }

    /// <summary>The names offered to player 0 when Name Shade names a card, with an artifact and a land on the battlefield of player 1, and a creature card in its hand.</summary>
    private static async Task<IReadOnlyList<string>> NamesOffered()
    {
        var duel = new Duel();
        duel.Add(Duel.P1, DullTrinket());
        duel.Add(Duel.P1, QuarryHall());
        duel.InHand(Duel.P1, Bear("Hunter Pact"));
        duel.InHand(Duel.P1, Bear("Hunter Pact"));
        PutInGraveyard(duel, Duel.P1, Bear("Hunter Pact"));
        var spell = duel.InHand(Duel.P0, NameShade());
        IReadOnlyList<string> offered = Array.Empty<string>();
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Option = (_, request) =>
        {
            offered = request.Options;
            return request.Options.ToList().IndexOf("Hunter Pact");
        };
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Reveal cards until an artifact card, put it onto the battlefield, and this spell deals damage to you equal to the cards revealed": the artifact enters, and player 0
    /// takes three damage from the three cards revealed.</summary>
    [Fact]
    public async Task RevealedCardsAreTheDamageToTheCaster()
    {
        Assert.Equal((Zone.Battlefield, 17), await RevealResult());
    }

    /// <summary>The zone of the artifact and the life of player 0 after the revealing sorcery, with two lands and an artifact on top of the library.</summary>
    private static async Task<(Zone Artifact, int Life)> RevealResult()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, RevealSorcery());
        var first = duel.InHand(Duel.P0, GenericCards.Forest);
        var second = duel.InHand(Duel.P0, GenericCards.Forest);
        var artifact = duel.InHand(Duel.P0, DullTrinket());
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, new[] { first, second, artifact });
                arranged = true;
            }
            return steps(view, legal);
        };

        await duel.RunUntilTurn();

        return (duel.Card(artifact).Zone, Life(duel, Duel.P0));
    }

    /// <summary>"Dull Trinket": a plain artifact used by the tests.</summary>
    private static CardDefinition DullTrinket() => Make("Dull Trinket", "Artifact", "{1}", null, "", null);

    /// <summary>"Quarry Hall": a plain land used by the tests.</summary>
    private static CardDefinition QuarryHall() => Make("Quarry Hall", "Land", null, null, "", null);

    /// <summary>"At the beginning of the chosen opponent's upkeep, that player is dealt damage equal to the cards in hand minus four": the damage to player 1 at its upkeep with
    /// seven cards is three, with four cards none, and the caster is never damaged at its own upkeep.</summary>
    [Fact]
    public async Task TheChosenOpponentsUpkeepDamageIsItsHandMinusFour()
    {
        Assert.Equal(((17, 20), (20, 20)), (await LifeAfterUpkeeps(opponentHand: 7), await LifeAfterUpkeeps(opponentHand: 4)));
    }

    /// <summary>The life of player 1 and of player 0 by the start of turn 4, with the idol in play and player 1 holding the given number of cards.</summary>
    private static async Task<(int Opponent, int Own)> LifeAfterUpkeeps(int opponentHand)
    {
        var duel = new Duel();
        var idol = duel.InHand(Duel.P0, OathIdol());
        for (int i = 0; i < 7; i++) duel.InHand(Duel.P0, Bear("Plain Bear"));
        for (int i = 0; i < opponentHand; i++) duel.InHand(Duel.P1, Bear("Spare Bear"));
        duel.Attacker.Act = Steps(Cast(idol));

        await duel.RunUntilTurn(4);

        return (Life(duel, Duel.P1), Life(duel, Duel.P0));
    }

    /// <summary>"If you would lose the game, instead exile this creature and your life total becomes 20": player 0 at two life is put to 20 by its creature when player 1's
    /// sorcery deals five damage to each creature and each player, and the game goes on.</summary>
    [Fact]
    public async Task ALossReplacedByACreatureKeepsTheGameGoing()
    {
        Assert.Equal((20, (PlayerId?)null), await LifeAndWinnerAfterQuake());
    }

    /// <summary>The life of player 0 and the winner after player 1's sorcery, with the replacement creature of player 0 on the battlefield.</summary>
    private static async Task<(int Life, PlayerId? Winner)> LifeAndWinnerAfterQuake()
    {
        var duel = new Duel();
        duel.Add(Duel.P0, LossGuard());
        duel.Game.State.GetPlayer(Duel.P0).Life = 2;
        duel.Lands(Duel.P1, 1);
        var quake = duel.InHand(Duel.P1, Quake());
        duel.Defender.Act = Steps(Cast(quake));

        // The sorcery of player 1 is cast on its own turn, turn 2.
        await duel.RunUntilTurn(3);

        return (Life(duel, Duel.P0), duel.Game.State.Winner);
    }

    /// <summary>"If you would lose the game, instead exile this creature...": with two such creatures, player 0 is asked which one applies, and only the chosen one is used.</summary>
    [Fact]
    public async Task OnlyTheChosenLossReplacementIsUsed()
    {
        var duel = new Duel();
        var alpha = duel.Add(Duel.P0, LossGuard("Ward Alpha"));
        var beta = duel.Add(Duel.P0, LossGuard("Ward Beta"));
        duel.Game.State.GetPlayer(Duel.P0).Life = 2;
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(5));
        duel.Defender.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
        duel.Defender.Act = Steps(Cast(jab));
        // The choice between the two replacements is a card choice of player 0.
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => c.Id == beta).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Exile, 20), (duel.Card(alpha).Zone, duel.Card(beta).Zone, Life(duel, Duel.P0)));
    }
}
