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
/// Vocabulary for revealing cards into hand unless an opponent pays life, piles of exiled cards, tokens and spells of an opponent this turn, a ban on casting
/// during a player's next turn, flash for one kind of creature, a spell that gains an enters ability, an amount noted before a destruction, a discard that shares
/// a card type, a count of linked cards, attack requirements, combat damage, graveyards that change, lands that lose abilities, a copy that waits for an attack, mana
/// riders, cards exiled from a hand and owners who may cast their exiled cards.
/// Cards are invented and built from JSON scripts, and played in a small two-player game.
/// </summary>
public class VoyagesVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"voyages-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>"Deal 3 damage to target creature.": a spell with a single creature target.</summary>
    private static CardDefinition CreatureBolt() => Make("Creature Bolt", "Instant", "{R}", null, "Deal 3 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 3, "to": "target"}]}}
        """);

    /// <summary>"Discard a card.": a sorcery that makes its caster discard.</summary>
    private static CardDefinition DiscardSorcery() => Make("Discard Sorcery", "Sorcery", "{0}", null, "Discard a card.", """
        {"spell": {"effects": [{"discard": 1, "who": "you"}], "text": "Discard a card."}}
        """);

    /// <summary>"Deal 1 damage to target player.": an instant that damages a player.</summary>
    private static CardDefinition Jab(int amount) => Make("Searing Jab", "Instant", "{R}", null, $"Deal {amount} damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": AMOUNT, "to": "target"}], "text": "Deal AMOUNT damage to target player."}}
        """.Replace("AMOUNT", amount.ToString()));

    /// <summary>"Reveal the top three cards of your library. For each of them, put it into your hand unless an opponent pays 3 life. Exile the rest.": a sorcery.</summary>
    private static CardDefinition RevealSpell() => Make("Reveal Spell", "Sorcery", "{0}", null, "Reveal the top three cards of your library. For each of them, put it into your hand unless an opponent pays 3 life. Exile the rest.", """
        {"spell": {"effects": [{"revealTopIntoHandUnlessOpponentPaysLife": 3, "life": 3}], "text": "Reveal the top three cards of your library. For each of them, put it into your hand unless an opponent pays 3 life. Exile the rest."}}
        """);

    /// <summary>"Exile up to five target cards from graveyards. An opponent separates them into two piles, and you choose the pile to put onto the battlefield.": a sorcery.</summary>
    private static CardDefinition PileSorcery() => Make("Pile Sorcery", "Sorcery", "{0}", null, "Exile up to five target cards from graveyards. An opponent separates them into two piles, and you choose the pile to put onto the battlefield.", """
        {"spell": {"targets": [{"kind": "graveyardCard", "controller": "any", "upTo": 5}], "effects": [{"exile": "eachTarget"}, {"exiledPilesOntoBattlefield": "exiled"}], "text": "Exile up to five target cards from graveyards. An opponent separates them into two piles, and you choose the pile to put onto the battlefield."}}
        """);

    /// <summary>"Each token that would be created under an opponent's control this turn is created under your control instead.": a sorcery.</summary>
    private static CardDefinition OpposeSorcery() => Make("Oppose Sorcery", "Sorcery", "{0}", null, "Each token that would be created under an opponent's control this turn is created under your control instead.", """
        {"spell": {"effects": [{"opponentsTokensAreYoursThisTurn": true}], "text": "Each token that would be created under an opponent's control this turn is created under your control instead."}}
        """);

    /// <summary>"Create a 1/1 blue Spy creature token.": an instant that makes a token.</summary>
    private static CardDefinition SpyCall() => Make("Spy Call", "Instant", "{0}", null, "Create a 1/1 blue Spy creature token.", """
        {"spell": {"effects": [{"tokens": 1, "token": {"name": "Spy Token", "types": "Creature — Spy", "power": 1, "toughness": 1, "colors": ["U"]}}], "text": "Create a 1/1 blue Spy creature token."}}
        """);

    /// <summary>"Each opponent can't cast instant or sorcery spells during that player's next turn.": a sorcery that bans the opponents' spells.</summary>
    private static CardDefinition QuietSorcery() => Make("Quiet Sorcery", "Sorcery", "{0}", null, "Each opponent can't cast instant or sorcery spells during that player's next turn.", """
        {"spell": {"effects": [{"cantCastDuringNextTurn": {"types": ["instant", "sorcery"]}, "who": "opponents"}], "text": "Each opponent can't cast instant or sorcery spells during that player's next turn."}}
        """);

    /// <summary>"You may cast Dinosaur spells this turn as though they had flash.": a sorcery.</summary>
    private static CardDefinition FlashSorcery() => Make("Flash Sorcery", "Sorcery", "{0}", null, "You may cast Dinosaur spells this turn as though they had flash.", """
        {"spell": {"effects": [{"spellsFlashThisTurn": {"subtype": "Dinosaur"}}], "text": "You may cast Dinosaur spells this turn as though they had flash."}}
        """);

    /// <summary>Dinosaur creature used by the tests.</summary>
    private static CardDefinition Dinosaur(string name) => Make(name, "Creature — Dinosaur", "{1}", "2/2", "", null);

    /// <summary>"Whenever you cast a creature spell, that spell gains the ability: when this creature enters, you gain 3 life.": a permanent that gives creature spells an enters ability.</summary>
    private static CardDefinition GiftWatcher() => Make("Gift Watcher", "Creature — Watcher", "{1}", "1/1", "Whenever you cast a creature spell, that spell gains \"When this creature enters, you gain 3 life.\"", """
        {"abilities": [{"trigger": "castSpell", "filter": {"types": ["creature"]}, "effects": [{"spellGainsAbilities": "triggered", "abilities": [{"trigger": "enters", "effects": [{"gainLife": 3}], "text": "When this creature enters, you gain 3 life."}]}], "text": "Whenever you cast a creature spell, that spell gains \"When this creature enters, you gain 3 life.\""}]}
        """);

    /// <summary>"Target player: destroy each creature that player controls. Deal damage to that player equal to their total power before the destruction.": a sorcery.</summary>
    private static CardDefinition CrushSorcery() => Make("Crush Sorcery", "Sorcery", "{0}", null, "Target player: destroy each creature that player controls. Deal damage to that player equal to their total power before the destruction.", """
        {"spell": {"targets": ["player"], "effects": [{"noteAmount": {"totalPowerOf": {"each": {"types": ["creature"], "controller": "any"}, "controlledBy": "target"}}}, {"destroy": {"each": {"types": ["creature"], "controller": "any"}, "controlledBy": "target"}}, {"damage": "notedAmount", "to": "target"}], "text": "Target player: destroy each creature that player controls. Deal damage to that player equal to their total power before the destruction."}}
        """);

    /// <summary>"Discard two cards. If two cards that share a card type were discarded this way, you gain 3 life.": a sorcery.</summary>
    private static CardDefinition DiscardCheckSorcery() => Make("Discard Check Sorcery", "Sorcery", "{0}", null, "Discard two cards. If two cards that share a card type were discarded this way, you gain 3 life.", """
        {"spell": {"effects": [{"discard": 2, "who": "you"}, {"if": "discardedSharingCardType", "then": [{"gainLife": 3}]}], "text": "Discard two cards. If two cards that share a card type were discarded this way, you gain 3 life."}}
        """);

    /// <summary>"{0}: Exile the top three cards of your library, linked to this artifact. {0}: Gain life equal to the number of different mana values among the cards exiled with this artifact.": an artifact with two abilities.</summary>
    private static CardDefinition StashRelic() => Make("Stash Relic", "Artifact", "{0}", null, "{0}: Exile the top three cards of your library, linked to this artifact.\n{0}: You gain life equal to the number of different mana values among the cards exiled with this artifact.", """
        {"abilities": [{"cost": "{0}", "effects": [{"exileTop": 3, "who": "you", "linked": true}], "text": "{0}: Exile the top three cards of your library, linked to this artifact."}, {"cost": "{0}", "effects": [{"gainLife": {"distinctManaValuesOf": "exiledWithThis"}}], "text": "{0}: You gain life equal to the number of different mana values among the cards exiled with this artifact."}]}
        """);

    /// <summary>"If this creature would deal combat damage to a player, it deals double that damage to that player instead.": a creature with that rule.</summary>
    private static CardDefinition Doubler() => Make("Doubler", "Creature — Warden", "{1}", "4/4", "If this creature would deal combat damage to a player, it deals double that damage to that player instead.", """
        {"doublesOwnCombatDamageToPlayers": true}
        """);

    /// <summary>"Flashback {1}": a sorcery with flashback.</summary>
    private static CardDefinition FlashbackSorcery() => Make("Flashback Sorcery", "Sorcery", "{0}", null, "Gain 1 life.\nFlashback {1}", """
        {"flashback": "{1}", "spell": {"effects": [{"gainLife": 1}], "text": "Gain 1 life."}}
        """);

    /// <summary>"Players can't cast spells from graveyards.": a creature with that rule.</summary>
    private static CardDefinition GraveWarden() => Make("Grave Warden", "Creature — Warden", "{1}", "2/2", "Players can't cast spells from graveyards.", """
        {"playersCantCastFromGraveyards": true}
        """);

    /// <summary>"Players can't activate abilities of cards in graveyards.": a creature with that rule.</summary>
    private static CardDefinition RelicWarden() => Make("Relic Warden", "Creature — Warden", "{1}", "2/2", "Players can't activate abilities of cards in graveyards.", """
        {"graveyardCardAbilitiesCantBeActivated": true}
        """);

    /// <summary>"{1}, Activate this ability only from a graveyard: You gain 1 life.": an artifact with an ability that works from the graveyard.</summary>
    private static CardDefinition GraveRelic() => Make("Grave Relic", "Artifact", "{0}", null, "{1}, Activate this ability only from a graveyard: You gain 1 life.", """
        {"abilities": [{"cost": "{1}, fromGraveyard", "effects": [{"gainLife": 1}], "text": "{1}, Activate this ability only from a graveyard: You gain 1 life."}]}
        """);

    /// <summary>"Lands lose all abilities except mana abilities.": an enchantment with that static ability.</summary>
    private static CardDefinition LandStripper() => Make("Land Stripper", "Enchantment", "{1}", null, "Lands lose all abilities except mana abilities.", """
        {"abilities": [{"static": {"affects": "permanents", "filter": {"types": ["land"], "controller": "any"}, "losesNonManaAbilities": true}, "text": "Lands lose all abilities except mana abilities."}]}
        """);

    /// <summary>"{T}: Add {G}.\n{1}: Get {E}.": a land with a mana ability and another ability.</summary>
    private static CardDefinition DualGround() => Make("Dual Ground", "Land", null, null, "{T}: Add {G}.\n{1}: Get {E}.", """
        {"tapForMana": "{G}", "abilities": [{"cost": "{1}", "effects": [{"getEnergy": 1}], "text": "{1}: Get {E}."}]}
        """);

    /// <summary>"{T}: Add {G}. This land enters the battlefield tapped.": a nonbasic land.</summary>
    private static CardDefinition TappedGround() => Make("Tapped Ground", "Land", null, null, "{T}: Add {G}.\nThis land enters the battlefield tapped.", """
        {"tapForMana": "{G}", "entersTapped": true}
        """);

    /// <summary>"Nonbasic lands are Mountains.": an enchantment that sets the land type of the nonbasic lands.</summary>
    private static CardDefinition MountainMaker() => Make("Mountain Maker", "Enchantment", "{1}", null, "Nonbasic lands are Mountains.", """
        {"abilities": [{"static": {"affects": "permanents", "filter": {"types": ["land"], "notSupertype": "basic"}, "setLandType": "Mountain"}, "text": "Nonbasic lands are Mountains."}]}
        """);

    /// <summary>"If you attacked this turn, you may have this creature enter as a copy of a creature on the battlefield.": a creature that may copy after an attack.</summary>
    private static CardDefinition ShaperCreature() => Make("Copy Shaper", "Creature — Shaper", "{1}", "2/2", "If you attacked this turn, you may have this creature enter as a copy of a creature on the battlefield.", """
        {"entersAsCopy": {"types": ["creature"]}, "entersAsCopyIf": "raid"}
        """);

    /// <summary>"{T}: Add {R}.\nAdditionally, you may tap this land for mana of any color. That mana copies an instant or sorcery spell it is spent on.": a land with a rider option.</summary>
    private static CardDefinition RiderLand() => Make("Rider Land", "Land", null, null, "{T}: Add {R}.\nAdditionally, you may tap this land for mana of any color. That mana copies an instant or sorcery spell it is spent on.", """
        {"tapForMana": "{R}", "extraMana": [{"types": "any", "rider": "CopyInstantOrSorcery"}]}
        """);

    /// <summary>"{0}: Exile the hand of target player face down, linked to this creature. Then that player draws a card for each card exiled this way. When this creature dies, return the cards exiled with it to their owner's hand.": a creature with both abilities.</summary>
    private static CardDefinition HandWarden() => Make("Hand Warden", "Creature — Warden", "{1}", "2/2", "{0}: Exile the hand of target player face down, linked to this creature. Then that player draws a card for each card exiled this way.\nWhen this creature dies, return the cards exiled with it to their owner's hand.", """
        {"abilities": [{"cost": "{0}", "targets": ["player"], "effects": [{"exileHand": "target", "faceDown": true, "linked": true}, {"draw": {"exiled": {}}, "who": "target"}], "text": "{0}: Exile the hand of target player face down, linked to this creature. Then that player draws a card for each card exiled this way."}, {"trigger": "putIntoGraveyard", "effects": [{"returnLinkedExiled": true, "to": "hand"}], "text": "When this creature dies, return the cards exiled with it to their owner's hand."}]}
        """);

    /// <summary>"Exile target creature. Its owner may cast it without paying its mana cost.": a sorcery that exiles a creature and lets its owner cast it for free.</summary>
    private static CardDefinition BanishSorcery() => Make("Banish Sorcery", "Sorcery", "{0}", null, "Exile target creature. Its owner may cast it without paying its mana cost.", """
        {"spell": {"targets": ["creature"], "effects": [{"exile": "target"}, {"ownerMayCastWhileExiled": "exiled", "free": true}], "text": "Exile target creature. Its owner may cast it without paying its mana cost."}}
        """);

    /// <summary>"Exile target creature.": a sorcery that exiles a creature, with no permission for its owner.</summary>
    private static CardDefinition PlainBanishSorcery() => Make("Plain Banish Sorcery", "Sorcery", "{0}", null, "Exile target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"exile": "target"}], "text": "Exile target creature."}}
        """);

    /// <summary>"Reveal the top three cards": the reveal spell puts the three cards of player 0 into hand, unless player 1 pays 3 life for one of them.</summary>
    [Fact]
    public async Task RevealedCardsGoToHandWhenNoOpponentPaysLife()
    {
        Assert.Equal((3, 20, 3, 0), await RevealAfterCast(payFirst: false));
    }

    [Fact]
    public async Task AnOpponentPayingLifeExilesThatCardAndTheOthersGoToHand()
    {
        Assert.Equal((2, 17, 3, 1), await RevealAfterCast(payFirst: true));
    }

    [Fact]
    public async Task AnOpponentWithTooLittleLifeIsNotAsked()
    {
        Assert.Equal((3, 2, 0, 0), await RevealAfterCast(payFirst: false, opponentLife: 2));
    }

    /// <summary>The cards in hand of player 0, the life of player 1, the number of times player 1 is asked to pay and the revealed cards exiled, after player 0 casts the
    /// reveal spell with three cards on top of its library. Player 1 pays for the first card it is asked about when <paramref name="payFirst"/> is set.</summary>
    private static async Task<(int Hand, int Life, int Asked, int Exiled)> RevealAfterCast(bool payFirst, int opponentLife = 20)
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, RevealSpell());
        var top = new List<CardId>();
        for (int i = 0; i < 3; i++) top.Add(duel.InHand(Duel.P0, Bear("Top Bear")));
        var asked = 0;
        duel.Game.State.GetPlayer(Duel.P1).Life = opponentLife;
        duel.Defender.YesNo = (_, _) => asked++ == 0 && payFirst;
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            // The library is shuffled when the game starts, so the three cards are put on its top now.
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, top);
                arranged = true;
            }
            return steps(view, legal);
        };

        await duel.RunUntilTurn();

        return (duel.Game.State.GetPlayer(Duel.P0).Hand.Count, Life(duel, Duel.P1), asked, top.Count(id => duel.Card(id).Zone == Zone.Exile));
    }

    /// <summary>"An opponent separates those cards into two piles": player 1 puts one card in the first pile, and player 0 chooses the first pile. That card comes under
    /// player 0's control on the battlefield, and the two others go to the graveyards of their owner.</summary>
    [Fact]
    public async Task TheChosenPileEntersUnderYourControlAndTheOtherGoesToGraveyards()
    {
        Assert.Equal((Duel.P0, Zone.Battlefield, Zone.Graveyard, Zone.Graveyard), await PileResult());
    }

    /// <summary>The controller and zones of the three graveyard cards of player 1 after player 0 casts the pile spell on them, with the first pile holding only the first card.</summary>
    private static async Task<(PlayerId Controller, Zone First, Zone Second, Zone Third)> PileResult()
    {
        var duel = new Duel();
        var first = PutInGraveyard(duel, Duel.P1, Bear("Dead Bear"));
        var second = PutInGraveyard(duel, Duel.P1, Bear("Dead Bear"));
        var third = PutInGraveyard(duel, Duel.P1, Bear("Dead Bear"));
        var spell = duel.InHand(Duel.P0, PileSorcery());
        duel.Attacker.Targets = Pick(first, second, third, null, null);
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.Choose = (_, request) => request.Options.Where(c => c.Id == first).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        return (duel.Card(first).Controller, duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(third).Zone);
    }

    /// <summary>"Each token that would be created under an opponent's control this turn is created under your control instead": the token of an opponent's instant this
    /// turn is under player 0's control and owned by it, and the token created on player 0's next turn is under the control of its creator.</summary>
    [Fact]
    public async Task AnOpponentsTokenThisTurnIsCreatedUnderYourControl()
    {
        Assert.Equal(new[] { (Duel.P0, Duel.P0), (Duel.P1, Duel.P1) }, await TokenOwners());
    }

    /// <summary>The controller and owner of each Spy token on the battlefield, in the order they were created: one created by player 1 on player 0's turn with the spell
    /// of player 0, and one created by player 1 on the next turn of player 0, after the spell has ended.</summary>
    private static async Task<(PlayerId Controller, PlayerId Owner)[]> TokenOwners()
    {
        var duel = new Duel();
        var oppose = duel.InHand(Duel.P0, OpposeSorcery());
        var spy = duel.InHand(Duel.P1, SpyCall());
        var spyAgain = duel.InHand(Duel.P1, SpyCall());
        duel.Attacker.Act = Steps(Cast(oppose));
        duel.Defender.Act = (_, legal) =>
        {
            // Player 1 answers on player 0's turn, once the spell has resolved (and on turn 3, after the spell has ended).
            if (duel.Card(oppose).Zone == Zone.Graveyard && Cast(spy)(legal) is { } first) return first;
            if (duel.Game.State.TurnNumber == 3 && Cast(spyAgain)(legal) is { } second) return second;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(4);

        return duel.Game.State.Battlefield.Select(id => duel.Card(id)).Where(c => c.Name == "Spy Token").Select(c => (c.Controller, c.Owner)).ToArray();
    }

    /// <summary>"Each opponent can't cast instant or sorcery spells during that player's next turn": after the spell on turn 1, player 1 can't cast an instant or a sorcery on
    /// turn 2 (its next turn), can cast a creature then, and can cast an instant again on turn 3 (player 0's turn) and on turn 4.</summary>
    [Fact]
    public async Task AnOpponentCantCastInstantsOrSorceriesDuringItsNextTurnOnly()
    {
        var offered = await CastsOfTheOpponent();
        Assert.Equal((false, false, true, true, true), (
            offered.Contains((2, "Searing Jab")),
            offered.Contains((2, "Discard Sorcery")),
            offered.Contains((2, "Plain Bear")),
            offered.Contains((3, "Searing Jab")),
            offered.Contains((4, "Searing Jab"))));
    }

    /// <summary>The spells of player 1 offered on each turn, as (turn, card name), after player 0 casts the quiet sorcery on turn 1.</summary>
    private static async Task<HashSet<(int Turn, string Name)>> CastsOfTheOpponent()
    {
        var duel = new Duel();
        duel.Lands(Duel.P1, 3);
        var spell = duel.InHand(Duel.P0, QuietSorcery());
        duel.InHand(Duel.P1, Jab(1));
        duel.InHand(Duel.P1, DiscardSorcery());
        duel.InHand(Duel.P1, Bear("Plain Bear"));
        var offered = new HashSet<(int Turn, string Name)>();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.Act = (_, legal) =>
        {
            foreach (var cast in legal.OfType<CastSpell>())
                offered.Add((duel.Game.State.TurnNumber, duel.Card(cast.Card).Name));
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(5);

        return offered;
    }

    /// <summary>"You may cast Dinosaur spells this turn as though they had flash": at the end step of the turn, both Dinosaurs of player 0 can be cast, and a creature
    /// that isn't a Dinosaur can't.</summary>
    [Fact]
    public async Task DinosaursCanBeCastAtInstantSpeedThisTurnOnly()
    {
        Assert.Equal((true, true, false), await DinosaursOfferedAtEndStep());
    }

    /// <summary>Whether each of the two Dinosaurs and a Bear of player 0 are offered at the end step of turn 1, after the flash spell is cast in its main phase.</summary>
    private static async Task<(bool First, bool Second, bool Bear)> DinosaursOfferedAtEndStep()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 3);
        var sorcery = duel.InHand(Duel.P0, FlashSorcery());
        var first = duel.InHand(Duel.P0, Dinosaur("Dino Rider"));
        var second = duel.InHand(Duel.P0, Dinosaur("Dino Rider"));
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var offered = new HashSet<CardId>();
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.Step == Step.End) offered.UnionWith(legal.OfType<CastSpell>().Select(c => c.Card));
            return Cast(sorcery)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (offered.Contains(first), offered.Contains(second), offered.Contains(bear));
    }

    /// <summary>"Whenever you cast a creature spell, that spell gains an enters ability": the creature cast by player 0 gains 3 life when it enters, and without the
    /// permanent the creature gains nothing.</summary>
    [Fact]
    public async Task ACreatureSpellGainsTheEnterTriggerOfTheWatcher()
    {
        Assert.Equal((23, 20), (await LifeAfterCreatureSpell(watcher: true), await LifeAfterCreatureSpell(watcher: false)));
    }

    /// <summary>The life of player 0 after it casts a creature spell, with or without the watcher on the battlefield.</summary>
    private static async Task<int> LifeAfterCreatureSpell(bool watcher)
    {
        var duel = new Duel();
        if (watcher) duel.Add(Duel.P0, GiftWatcher());
        duel.Lands(Duel.P0, 1);
        var bear = duel.InHand(Duel.P0, Bear("Plain Bear"));
        duel.Attacker.Act = Steps(Cast(bear));

        await duel.RunUntilTurn();

        return Life(duel, Duel.P0);
    }

    /// <summary>"Target player: destroy each creature that player controls. Deal damage to that player equal to their total power before the destruction": the target's
    /// creatures with power 2 and 3 are destroyed, the damage is 5, and the creature of player 0 is not affected.</summary>
    [Fact]
    public async Task DamageIsTheTotalPowerDestroyedBeforehand()
    {
        Assert.Equal((15, Zone.Graveyard, Zone.Graveyard, Zone.Battlefield), await CrushResult());
    }

    /// <summary>The life of player 1, the zones of its two creatures and the zone of the creature of player 0 after the spell of player 0 targets player 1.</summary>
    private static async Task<(int Life, Zone Bear, Zone Ogre, Zone Own)> CrushResult()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Plain Bear", "2/2"));
        var ogre = duel.Add(Duel.P1, Bear("Plain Ogre", "3/3"));
        var own = duel.Add(Duel.P0, Bear("Own Bear", "1/1"));
        var spell = duel.InHand(Duel.P0, CrushSorcery());
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return (Life(duel, Duel.P1), duel.Card(bear).Zone, duel.Card(ogre).Zone, duel.Card(own).Zone);
    }

    /// <summary>"If two cards that share a card type were discarded this way, you gain 3 life": two creature cards discarded gain the life, and a land with a creature
    /// does not.</summary>
    [Fact]
    public async Task ADiscardOfTwoCardsSharingACardTypeIsRecognized()
    {
        Assert.Equal((23, 20), (await LifeAfterDiscard(creatures: true), await LifeAfterDiscard(creatures: false)));
    }

    /// <summary>The life of player 0 after its spell makes it discard two cards: two creatures, or a creature and a land.</summary>
    private static async Task<int> LifeAfterDiscard(bool creatures)
    {
        var duel = new Duel();
        var spell = duel.InHand(Duel.P0, DiscardCheckSorcery());
        duel.InHand(Duel.P0, Bear("Hand Bear"));
        duel.InHand(Duel.P0, creatures ? Bear("Other Bear") : GenericCards.Forest);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return Life(duel, Duel.P0);
    }

    /// <summary>"You gain life equal to the number of different mana values among the cards exiled with this artifact": the three exiled cards have two different mana values
    /// (two of mana value 1 and one of mana value 3), and then one (all of mana value 1).</summary>
    [Fact]
    public async Task ALifeGainCountsTheDistinctManaValuesOfTheLinkedCards()
    {
        Assert.Equal((22, 21), (await LifeAfterLinkedExile(varied: true), await LifeAfterLinkedExile(varied: false)));
    }

    /// <summary>The life of player 0 after its artifact exiles the top three cards of its library and then gains life for the distinct mana values of the exiled cards.</summary>
    private static async Task<int> LifeAfterLinkedExile(bool varied)
    {
        var duel = new Duel();
        var relic = duel.Add(Duel.P0, StashRelic());
        var costs = varied ? new[] { "{1}", "{1}", "{2}{G}" } : new[] { "{1}", "{1}", "{1}" };
        var top = costs.Select(cost => duel.InHand(Duel.P0, Bear("Top Bear", "2/2", cost))).ToList();
        var exiled = false;
        var gained = false;
        var arranged = false;
        duel.Attacker.Act = (_, legal) =>
        {
            // The library is shuffled when the game starts, so the three cards are put on its top now.
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, top);
                arranged = true;
            }
            if (!exiled && Ability(relic, 0)(legal) is { } exile)
            {
                exiled = true;
                return exile;
            }
            // The gain is activated once the cards are exiled.
            if (!gained && exiled && duel.Card(top[0]).Zone == Zone.Exile && Ability(relic, 1)(legal) is { } gain)
            {
                gained = true;
                return gain;
            }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return Life(duel, Duel.P0);
    }

    /// <summary>"Your opponents must attack you or a planeswalker you control with at least one creature each combat if able": with the requirement, a combat with no
    /// attacker is illegal, one attack on that player or on their planeswalker is legal, an attack on another player is not, and the completed declaration has one attacker.</summary>
    [Fact]
    public void AnOpponentMustAttackWithOneCreature()
    {
        var first = new CardId(1);
        var second = new CardId(2);
        var walker = new CardId(3);
        var other = new PlayerId(2);
        var request = new AttackRequest(new[] { first, second }, new[] { Duel.P1, other })
        {
            MustAttackWithOne = new[] { Duel.P1 },
            Planeswalkers = new[] { new AttackablePlaneswalker(walker, Duel.P1) },
        };

        Assert.Equal((false, true, true, false), (
            request.IsLegal(Array.Empty<AttackDeclaration>(), out _),
            request.IsLegal(new[] { new AttackDeclaration(first, Duel.P1) }, out _),
            request.IsLegal(new[] { new AttackDeclaration(second, Duel.P1, walker) }, out _),
            request.IsLegal(new[] { new AttackDeclaration(first, other) }, out _)));
        var completed = request.Complete(Array.Empty<AttackDeclaration>());
        Assert.Single(completed);
        Assert.Equal(Duel.P1, completed[0].Defender);
    }

    /// <summary>"Players can't cast spells from graveyards": a flashback spell in the graveyard is offered with no such permanent, and not with it.</summary>
    [Fact]
    public async Task NobodyCastsFromAGraveyardWhileTheWardenIsOut()
    {
        Assert.Equal((false, true), (await FlashbackOffered(warden: true), await FlashbackOffered(warden: false)));
    }

    /// <summary>Whether the flashback spell in the graveyard of player 0 is offered to it, with or without the permanent that stops casting from graveyards.</summary>
    private static async Task<bool> FlashbackOffered(bool warden)
    {
        var duel = new Duel();
        if (warden) duel.Add(Duel.P0, GraveWarden());
        duel.Lands(Duel.P0, 1);
        var card = PutInGraveyard(duel, Duel.P0, FlashbackSorcery());
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= Cast(card)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Players can't activate abilities of cards in graveyards": an ability with a cost "fromGraveyard" is offered with no such permanent, and not with it.</summary>
    [Fact]
    public async Task AbilitiesOfCardsInGraveyardsCantBeActivatedWhileTheWardenIsOut()
    {
        Assert.Equal((false, true), (await GraveyardAbilityOffered(warden: true), await GraveyardAbilityOffered(warden: false)));
    }

    /// <summary>Whether the ability of the artifact in the graveyard of player 0 is offered to it, with or without the permanent that stops abilities of graveyard cards.</summary>
    private static async Task<bool> GraveyardAbilityOffered(bool warden)
    {
        var duel = new Duel();
        if (warden) duel.Add(Duel.P0, RelicWarden());
        duel.Lands(Duel.P0, 1);
        var relic = PutInGraveyard(duel, Duel.P0, GraveRelic());
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            offered |= Ability(relic, 0)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"If this creature would deal combat damage to a player, it deals double that damage to that player instead": the 4/4 unblocked deals 8, so player 1 is at 12.</summary>
    [Fact]
    public async Task ACreatureDoublesItsCombatDamageToAPlayer()
    {
        Assert.Equal(12, (await DoublerAttack(blocked: false)).Life);
    }

    /// <summary>"Double that damage to that player": the same creature blocked by a 5/5 deals only 4 to the blocker, which keeps the damage until the end step.</summary>
    [Fact]
    public async Task ACreatureDoesNotDoubleItsDamageToABlocker()
    {
        Assert.Equal(4, (await DoublerAttack(blocked: true)).BlockerDamage);
    }

    /// <summary>The life of player 1 after the 4/4 attacks it, and the damage on the 5/5 blocker at the end step of the turn, with the 5/5 blocking or not.</summary>
    private static async Task<(int Life, int BlockerDamage)> DoublerAttack(bool blocked)
    {
        var duel = new Duel();
        var mine = duel.Add(Duel.P0, Doubler());
        var blocker = duel.Add(Duel.P1, Bear("Guard Bear", "5/5"));
        var damage = -1;
        duel.Attacker.Attack = (_, possible, defenders) =>
            duel.Game.State.TurnNumber == 1 && possible.Contains(mine) ? new[] { new AttackDeclaration(mine, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Defender.Block = (_, _) => blocked ? new[] { new BlockDeclaration(blocker, mine) } : Array.Empty<BlockDeclaration>();
        duel.Attacker.Act = (_, _) =>
        {
            // The damage on the blocker is read at the end step, before the cleanup step removes it.
            if (blocked && duel.Game.State.Step == Step.End) damage = duel.Card(blocker).Damage;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (Life(duel, Duel.P1), damage);
    }

    /// <summary>"Lands lose all abilities except mana abilities": with the enchantment, a land keeps its mana ability and loses the other ability, and without it the land
    /// keeps both.</summary>
    [Fact]
    public async Task ALandKeepsItsManaAbilityButLosesItsOtherAbilities()
    {
        Assert.Equal(((true, false), (true, true)), (await LandAbilitiesOffered(stripped: true), await LandAbilitiesOffered(stripped: false)));
    }

    /// <summary>Whether the mana ability and the other ability of a land of player 0 are offered, with or without the enchantment that strips lands.</summary>
    private static async Task<(bool Mana, bool Other)> LandAbilitiesOffered(bool stripped)
    {
        var duel = new Duel();
        if (stripped) duel.Add(Duel.P0, LandStripper());
        var land = duel.Add(Duel.P0, DualGround());
        var offered = (Mana: false, Other: false);
        duel.Attacker.Act = (_, legal) =>
        {
            offered = (offered.Mana || legal.OfType<ActivateManaAbility>().Any(a => a.Source == land), offered.Other || Ability(land, 0)(legal) is not null);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"A land that enters the battlefield tapped": with the enchantment that strips lands, a land with that rule enters untapped (rule 614.12), and without
    /// it, the land enters tapped.</summary>
    [Fact]
    public async Task ALandThatEntersTappedEntersUntappedWhileItLosesItsAbilities()
    {
        Assert.Equal((false, true), (await TappedAfterPlay(LandStripper()), await TappedAfterPlay(null)));
    }

    /// <summary>"Nonbasic lands are Mountains": a nonbasic land that enters tapped enters untapped while the enchantment is on the battlefield.</summary>
    [Fact]
    public async Task ANonbasicLandSetToAMountainEntersUntapped()
    {
        Assert.False(await TappedAfterPlay(MountainMaker()));
    }

    /// <summary>Whether the land of player 0 with the entering-tapped rule is tapped after it is played on turn 1, with the permanent on the battlefield if any.</summary>
    private static async Task<bool> TappedAfterPlay(CardDefinition? permanent)
    {
        var duel = new Duel();
        if (permanent is not null) duel.Add(Duel.P0, permanent);
        var land = duel.InHand(Duel.P0, TappedGround());
        duel.Attacker.Act = (_, legal) => legal.OfType<PlayLand>().FirstOrDefault(a => a.Card == land) is { } play ? play : PassPriority.Instance;

        await duel.RunUntilTurn();

        return duel.Card(land).Tapped;
    }

    /// <summary>"If you attacked this turn, you may have this creature enter as a copy of a creature on the battlefield": without an attack the creature enters as itself
    /// with no question, and after an attack it can enter as a copy.</summary>
    [Fact]
    public async Task ACopyOnlyAfterAnAttack()
    {
        Assert.Equal((("Copy Shaper", false), ("Plain Bear", true)), (await ShaperAfterCast(attacked: false), await ShaperAfterCast(attacked: true)));
    }

    /// <summary>The name of the creature cast by player 0 once it enters, and whether player 0 was asked anything about it, with or without an attack this turn.</summary>
    private static async Task<(string Name, bool Asked)> ShaperAfterCast(bool attacked)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P1, Bear("Plain Bear"));
        var runner = duel.Add(Duel.P0, Bear("Runner Bear", "1/1"));
        var shaper = duel.InHand(Duel.P0, ShaperCreature());
        var asked = false;
        duel.Attacker.Attack = (_, possible, defenders) =>
            attacked && duel.Game.State.TurnNumber == 1 && possible.Contains(runner) ? new[] { new AttackDeclaration(runner, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Act = (_, legal) =>
            Cast(shaper)(legal) is { } cast && (!attacked || duel.Game.State.Step == Step.PostcombatMain) ? cast : PassPriority.Instance;
        duel.Attacker.YesNo = (_, _) => { asked = true; return true; };
        duel.Attacker.Option = (_, _) => { asked = true; return 0; };
        duel.Attacker.Choose = (_, request) =>
        {
            asked = true;
            return request.Options.Take(1).Select(c => c.Id).ToList();
        };

        await duel.RunUntilTurn();

        return (duel.Card(shaper).Name, asked);
    }

    /// <summary>"Whenever you cast a spell with mana from this land, copy an instant or sorcery spell": an instant paid with the rider mana is copied, and without the
    /// rider it is not.</summary>
    [Fact]
    public async Task AnInstantPaidWithTheRiderManaIsCopied()
    {
        Assert.Equal((18, 19), (await OpponentLifeAfterJab(rider: true), await OpponentLifeAfterJab(rider: false)));
    }

    /// <summary>The life of player 1 after player 0 casts the one-damage instant, paid with the rider mana of its land (copied) or with a plain Mountain.</summary>
    private static async Task<int> OpponentLifeAfterJab(bool rider)
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, rider ? RiderLand() : GenericCards.Mountain);
        var jab = duel.InHand(Duel.P0, Jab(1));
        var tapped = false;
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            // The rider mana is the second option of the land: it is tapped first, then the spell is cast with it, both in the main phase.
            if (rider && duel.Game.State.Step != Step.PrecombatMain) return PassPriority.Instance;
            if (rider && !tapped && duel.Game.State.Step == Step.PrecombatMain && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source && a.Option == 1 && a.Type == ManaType.Red) is { } tap)
            {
                tapped = true;
                return tap;
            }
            return Cast(jab)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return Life(duel, Duel.P1);
    }

    /// <summary>"That mana copies an instant or sorcery spell it is spent on": a creature paid with the rider mana isn't copied, so one creature of that name is on the
    /// battlefield.</summary>
    [Fact]
    public async Task ACreatureSpellPaidWithTheRiderManaIsNotCopied()
    {
        Assert.Equal(1, await RiderBearsOnBattlefield());
    }

    /// <summary>The number of creatures named Rider Bear on the battlefield after player 0 casts one, paid with the rider mana of its land.</summary>
    private static async Task<int> RiderBearsOnBattlefield()
    {
        var duel = new Duel();
        var source = duel.Add(Duel.P0, RiderLand());
        var bear = duel.InHand(Duel.P0, Bear("Rider Bear"));
        var tapped = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!tapped && duel.Game.State.Step == Step.PrecombatMain && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source && a.Option == 1 && a.Type == ManaType.Red) is { } tap)
            {
                tapped = true;
                return tap;
            }
            return Cast(bear)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return duel.Game.State.Battlefield.Count(id => duel.Card(id).Name == "Rider Bear");
    }

    /// <summary>"Exile the hand of target player face down, linked to this creature. Then that player draws a card for each card exiled this way": the two cards of
    /// player 1 are exiled and two cards are drawn; when the creature dies, the two exiled cards return to hand.</summary>
    [Fact]
    public async Task TheExiledHandIsReplacedByDrawsAndReturnsWhenTheCreatureDies()
    {
        Assert.Equal(((2, 2, false), (4, 0, true)), (await WardenResult(killed: false), await WardenResult(killed: true)));
    }

    /// <summary>The cards in hand of player 1, the number of its original cards in exile, and whether they are back in its hand, after the ability of the creature
    /// of player 0 on player 1, and then, when <paramref name="killed"/>, a bolt that kills the creature.</summary>
    private static async Task<(int Hand, int Exiled, bool Returned)> WardenResult(bool killed)
    {
        var duel = new Duel();
        var warden = duel.Add(Duel.P0, HandWarden());
        duel.Lands(Duel.P0, 1);
        var bolt = duel.InHand(Duel.P0, CreatureBolt());
        var original = new[] { duel.InHand(Duel.P1, Bear("Hand Bear")), duel.InHand(Duel.P1, Bear("Hand Bear")) };
        var used = false;
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1 || t.Card == warden).Take(1).ToList();
        duel.Attacker.Act = (_, legal) =>
        {
            if (!used && Ability(warden, 0)(legal) is { } activate)
            {
                used = true;
                return activate;
            }
            // The bolt waits until the ability has resolved, so the cards are linked to the creature when it dies.
            if (killed && used && duel.Game.State.Stack.Count == 0 && Cast(bolt)(legal) is { } cast) return cast;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P1);
        return (player.Hand.Count, original.Count(id => duel.Card(id).Zone == Zone.Exile), original.All(id => player.Hand.Contains(id)));
    }

    /// <summary>"Its owner may cast it without paying its mana cost": the owner can cast the creature exiled by the spell on its own turn, with no mana, and only when
    /// the spell gives that permission.</summary>
    [Fact]
    public async Task TheOwnerMayCastTheExiledCardWithoutPaying()
    {
        Assert.Equal((true, false), (await OwnerCastOffered(grant: true), await OwnerCastOffered(grant: false)));
    }

    /// <summary>Whether player 1 is offered the creature exiled by player 0 on turn 2, with no mana, after the spell with or without the permission.</summary>
    private static async Task<bool> OwnerCastOffered(bool grant)
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P1, Bear("Plain Bear"));
        var spell = duel.InHand(Duel.P0, grant ? BanishSorcery() : PlainBanishSorcery());
        duel.Attacker.Targets = Pick(bear);
        duel.Attacker.Act = Steps(Cast(spell));
        var offered = false;
        duel.Defender.Act = (_, legal) =>
        {
            offered |= duel.Game.State.TurnNumber == 2 && Cast(bear)(legal) is not null;
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn(3);

        return offered;
    }
}
