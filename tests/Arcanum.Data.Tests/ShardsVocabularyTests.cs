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
/// Vocabulary for a creature whose ability sacrifices one creature of each color, a card that replaces losing the game, a damage prevention that exiles cards from
/// the graveyard, creatures and tokens that enter under another player's control, piles and searches, a delayed trigger that the opponent may pay to avoid, lands
/// that change their land types, cycling on one line, and a few counter and filter rules. Cards are invented and built from JSON scripts, and played in a small
/// two-player game.
/// </summary>
public class ShardsVocabularyTests
{
    private static int _next;

    private static CardDefinition Make(string name, string typeLine, string? cost, string? pt, string text, string? script, string[]? colors = null, params string[] keywords)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"shards-vocabulary-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = cost, ["type_line"] = typeLine, ["oracle_text"] = text,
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

    /// <summary>How many tokens or other permanents of this name a player controls on the battlefield.</summary>
    private static int Named(Duel duel, PlayerId owner, string name) =>
        duel.Game.State.Battlefield.Select(duel.Game.State.GetCard).Count(c => c.Controller == owner && c.Name == name);

    /// <summary>How many cards of this name a player has in the graveyard.</summary>
    private static int InGraveyard(Duel duel, PlayerId owner, string name) =>
        duel.Game.State.GetPlayer(owner).Graveyard.Count(c => duel.Card(c).Name == name);

    private static CardDefinition Bear(string name = "Plain Bear", string pt = "2/2", string? cost = "{1}") => Make(name, "Creature — Bear", cost, pt, "", null);

    /// <summary>A creature of the given colors and no cost, so the colors are only those given.</summary>
    private static CardDefinition Colored(string name, string[] colors) => Make(name, "Creature — Soldier", null, "2/2", "", null, colors);

    /// <summary>"{T}, Sacrifice a white creature, a blue creature, and a black creature: Draw a card.": the sacrifice needs three different creatures, one of each color.</summary>
    private static CardDefinition TriadEngine() => Make("Triad Engine", "Creature — Construct", "{2}", "1/1", "{T}, Sacrifice a white creature, a blue creature, and a black creature: Draw a card.", """
        {"name": "Triad Engine", "abilities": [{"cost": "{T}, sacrificeEachColor:W+U+B", "effects": [{"draw": 1}], "text": "{T}, Sacrifice a white creature, a blue creature, and a black creature: Draw a card."}]}
        """);

    /// <summary>"If you would lose the game, instead shuffle your hand, graveyard, and permanents into your library, draw seven cards, and your life total becomes 20.": the
    /// replacement of the loss.</summary>
    private static CardDefinition WardedRelic() => Make("Warded Relic", "Artifact", "{2}", null, "If you would lose the game, instead shuffle your hand, graveyard, and permanents into your library, draw seven cards, and your life total becomes 20.", """
        {"name": "Warded Relic", "loseGameInstead": [{"shuffleIntoLibraries": "you", "hand": true, "graveyard": true, "permanents": true}, {"draw": 7}, {"lifeBecomes": 20}]}
        """);

    /// <summary>"You lose the game.": a sorcery whose only effect is the loss.</summary>
    private static CardDefinition FinalGambit() => Make("Final Gambit", "Sorcery", "{1}", null, "You lose the game.", """
        {"spell": {"effects": [{"loseGame": true}], "text": "You lose the game."}}
        """);

    /// <summary>"Deal {amount} damage to target player.": an instant that deals damage to a player.</summary>
    private static CardDefinition Jab(int amount, string name = "Searing Jab") => Make(name, "Instant", "{R}", null, $"Deal {amount} damage to target player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": AMOUNT, "to": "target"}], "text": "Deal AMOUNT damage to target player."}}
        """.Replace("AMOUNT", amount.ToString()));

    /// <summary>"If damage would be dealt to you, prevent that damage. Exile that many cards from your graveyard, chosen by you.": the damage is prevented, and as many cards
    /// as were prevented are exiled from the graveyard.</summary>
    private static CardDefinition AshenWard() => Make("Ashen Ward", "Enchantment", "{2}{W}", null, "If damage would be dealt to you, prevent that damage. Exile that many cards from your graveyard, chosen by you.", """
        {"name": "Ashen Ward", "preventDamageToYou": {"amount": "all", "then": [{"exileFromGraveyardChosen": {}, "count": "triggerAmount"}]}}
        """);

    /// <summary>"Creatures enter the battlefield under your control this turn.": an instant that gives its caster the creatures entering this turn.</summary>
    private static CardDefinition BorrowedTurn() => Make("Borrowed Turn", "Instant", "{1}", null, "Creatures enter the battlefield under your control this turn.", """
        {"spell": {"effects": [{"enterUnderYourControlThisTurn": {"types": ["creature"]}}], "text": "Creatures enter the battlefield under your control this turn."}}
        """);

    /// <summary>"Create two 1/1 colorless Spirit creature tokens.": a sorcery making two tokens.</summary>
    private static CardDefinition TwinCall() => Make("Twin Call", "Sorcery", "{2}", null, "Create two 1/1 colorless Spirit creature tokens.", """
        {"spell": {"effects": [{"tokens": 2, "token": {"name": "Spirit", "types": "Creature — Spirit", "power": 1, "toughness": 1}}], "text": "Create two 1/1 colorless Spirit creature tokens."}}
        """);

    private static CardDefinition DullTrinket() => Make("Dull Trinket", "Artifact", "{1}", null, "", null);

    /// <summary>"Exile the top five cards of your library. An opponent separates them into two piles. Choose a pile; put the cards in it into your hand or onto the
    /// battlefield."</summary>
    private static CardDefinition PileSplit() => Make("Pile Split", "Sorcery", "{1}", null, "Exile the top five cards of your library. An opponent separates them into two piles. Choose a pile. You may play the cards in it.", """
        {"spell": {"effects": [{"exilePilesPlayOne": 5}], "text": "Exile the top five cards of your library. An opponent separates them into two piles. Choose a pile. You may play the cards in it."}}
        """);

    private static CardDefinition QuietSpell() => Make("Quiet Spell", "Instant", "{U}", null, "Draw a card.", """
        {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
        """);

    /// <summary>"Search your library for a creature card with the same name as each creature you control, put them onto the battlefield tapped.": one copy per creature
    /// controlled with that name.</summary>
    private static CardDefinition KinCall() => Make("Kin Call", "Sorcery", "{1}", null, "Search your library for up to five creature cards, each with the same name as a creature you control. Put them onto the battlefield tapped.", """
        {"spell": {"effects": [{"searchNamesakesOfChosen": 5, "tapped": true}], "text": "Search your library for up to five creature cards, each with the same name as a creature you control. Put them onto the battlefield tapped."}}
        """);

    /// <summary>"Target opponent reveals the top three cards of their library. That player may put them into their hand. If they don't, put them into the graveyard and
    /// draw five cards.": the opponent chooses, and the cards go to the caster's hand or graveyard.</summary>
    private static CardDefinition DeepPlea() => Make("Deep Plea", "Sorcery", "{1}", null, "Reveal the top three cards of your library. Target opponent chooses whether you put them into your hand. If not, put them into your graveyard and draw five cards.", """
        {"spell": {"targets": ["opponent"], "effects": [{"revealTopCards": 3}, {"opponentChooses": "Put them into that player's hand?", "yes": [{"bounce": "found"}], "no": [{"toGraveyard": "found"}, {"draw": 5}]}], "text": "Reveal the top three cards of your library. Target opponent chooses whether you put them into your hand. If not, put them into your graveyard and draw five cards."}}
        """);

    /// <summary>"Whenever you tap a Mountain, a Forest, or a Plains for mana, add one additional mana of that type.": the extra mana of the same type, for the three basic
    /// types.</summary>
    private static CardDefinition PrismSprout() => Make("Prism Sprout", "Creature — Plant", "{1}{G}", "2/2", "Whenever you tap a Mountain, a Forest, or a Plains for mana, add one additional mana of that type.", """
        {"name": "Prism Sprout", "landManaBonus": "anyLandSameType:Mountain+Forest+Plains"}
        """);

    /// <summary>"Enchant land\nEnchanted land is a Mountain, a Forest, and a Plains. It loses all other land types.": the land becomes those three types.</summary>
    private static CardDefinition TerrainGraft() => Make("Terrain Graft", "Enchantment — Aura", "{1}", null, "Enchant land\nEnchanted land is a Mountain, a Forest, and a Plains. It loses all other land types.", """
        {"aura": "land", "abilities": [{"static": {"affects": "enchanted", "setLandType": ["Mountain", "Forest", "Plains"]}, "text": "Enchanted land is a Mountain, a Forest, and a Plains. It loses all other land types."}]}
        """);

    /// <summary>"This spell can be cast for {0} with flash while a creature attacks you, if you control a Forest and a Plains.": a creature with an alternative cost.</summary>
    private static CardDefinition GladeWarden() => Make("Glade Warden", "Creature — Elf Warrior", "{1}{G}{W}", "3/3", "You may cast this spell for {0} if a creature is attacking you, you control a Forest, and you control a Plains. It has flash.", """
        {"name": "Glade Warden", "alternativeCost": {"cost": "{0}", "flash": true, "if": {"all": ["creatureAttackingYou", {"control": {"subtype": "Forest"}}, {"control": {"subtype": "Plains"}}]}}}
        """);

    /// <summary>"The top card of your library is revealed. You may activate the abilities of artifact and creature cards on top of your library."</summary>
    private static CardDefinition LookoutImp() => Make("Lookout Imp", "Creature — Imp", "{1}", "1/1", "The top card of your library is revealed.\nYou may activate the abilities of artifact and creature cards on top of your library.", """
        {"name": "Lookout Imp", "playWithTopCardRevealed": true, "abilities": [{"static": {"affects": "self", "topOfLibraryAbilities": {"types": ["artifact", "creature"]}}, "text": "You may activate the abilities of artifact and creature cards on top of your library."}]}
        """);

    private static CardDefinition SparkPinger() => Make("Spark Pinger", "Creature — Imp", "{1}", "1/1", "{T}: Spark Pinger deals 1 damage to any target.", """
        {"abilities": [{"cost": "{T}", "targets": ["any"], "effects": [{"damage": 1, "to": "target"}], "text": "{T}: Spark Pinger deals 1 damage to any target."}]}
        """);

    private static CardDefinition QuickSpark() => Make("Quick Spark", "Instant", "{R}", null, "Deal 1 damage to any target.", """
        {"spell": {"targets": ["any"], "effects": [{"damage": 1, "to": "target"}], "text": "Deal 1 damage to any target."}}
        """);

    /// <summary>"Deal 3 damage to target player. At the beginning of that player's next upkeep, that player may pay {U}. If they don't, Dawn Spite deals 3 damage to
    /// them.": the delayed trigger on the target's next upkeep, which the target may pay to avoid.</summary>
    private static CardDefinition DawnSpite() => Make("Dawn Spite", "Sorcery", "{1}", null, "Deal 3 damage to target player. At the beginning of that player's next upkeep, that player may pay {U}. If they don't, Dawn Spite deals 3 damage to that player.", """
        {"spell": {"targets": ["player"], "effects": [{"damage": 3, "to": "target"}, {"atNextUpkeep": {"effects": [{"damage": 3, "to": "triggeredPlayer"}], "text": "At the beginning of that player's next upkeep, that player may pay {U}. If they don't, Dawn Spite deals 3 damage to that player."}, "yours": true, "player": "target", "unlessPaid": "{U}"}], "text": "Deal 3 damage to target player. At the beginning of that player's next upkeep, that player may pay {U}. If they don't, Dawn Spite deals 3 damage to that player."}}
        """);

    /// <summary>"Deal 1 damage to target creature. That creature may attack this turn only.": an instant that makes its target the only creature allowed to attack.</summary>
    private static CardDefinition LoneSummons() => Make("Lone Summons", "Instant", "{R}", null, "Deal 1 damage to target creature. That creature may attack this turn only.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 1, "to": "target"}, {"onlyMayAttackThisTurn": "target"}], "text": "Deal 1 damage to target creature. That creature may attack this turn only."}}
        """);

    /// <summary>"Draw a card.": a sorcery of the opponent that the instant answers.</summary>
    private static CardDefinition QuietNotice() => Make("Quiet Notice", "Sorcery", "{1}", null, "Draw a card.", """
        {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
        """);

    /// <summary>"As this creature enters, choose an opponent. This creature gets -1/-1 for each card in that opponent's hand.": a 7/7 whose size comes from the hand.</summary>
    private static CardDefinition HandGiant() => Make("Hand Giant", "Creature — Giant", "{5}", "7/7", "As this creature enters, choose an opponent.\nThis creature gets -1/-1 for each card in the chosen opponent's hand.", """
        {"name": "Hand Giant", "chooseOnEnter": "opponent", "abilities": [{"static": {"affects": "self", "pump": [{"quantity": "chosenPlayerHandSize", "times": -1}, {"quantity": "chosenPlayerHandSize", "times": -1}]}, "text": "This creature gets -1/-1 for each card in the chosen opponent's hand."}]}
        """);

    /// <summary>"As this creature enters, you may reveal any number of artifact cards from your hand. This creature enters with a +1/+1 counter on it for each card revealed
    /// this way.": the cards stay in hand.</summary>
    private static CardDefinition RevealingScout() => Make("Revealing Scout", "Creature — Scout", "{2}", "2/2", "As this creature enters, you may reveal any number of artifact cards from your hand. This creature enters with a +1/+1 counter on it for each card revealed this way.", """
        {"name": "Revealing Scout", "entersRevealingForCounters": {"types": ["artifact"]}}
        """);

    /// <summary>"Whenever a creature dealt damage by equipped creature this turn dies, exile it.": the equipment exiles the creatures its equipped creature killed.</summary>
    private static CardDefinition BloodthornBlade() => Make("Bloodthorn Blade", "Artifact — Equipment", "{1}", null, "Whenever a creature that was damaged by equipped creature dies, exile it.", """
        {"name": "Bloodthorn Blade", "abilities": [{"trigger": "creatureDies", "filter": {"controller": "any", "types": ["creature"], "damagedByAttached": true}, "effects": [{"exile": "triggered"}], "text": "Whenever a creature that was damaged by equipped creature dies, exile it."}]}
        """);

    /// <summary>"Deal 1 damage to target creature.": an instant that kills a creature with one damage.</summary>
    private static CardDefinition SparkDart() => Make("Spark Dart", "Instant", "{R}", null, "Deal 1 damage to target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"damage": 1, "to": "target"}], "text": "Deal 1 damage to target creature."}}
        """);

    private static CardDefinition QuarryHall() => Make("Quarry Hall", "Land", null, null, "", null);

    /// <summary>"Choose a nonland card name. Target opponent reveals a card from hand... ": a sorcery naming a card, that deals 3 damage for each revealed card of the name
    /// and exiles all of them.</summary>
    private static CardDefinition NameAndBurn() => Make("Name and Burn", "Sorcery", "{1}", null, "Choose a nonland card name. Target opponent reveals their hand. Name and Burn deals 3 damage to that player for each card with the chosen name revealed this way, then exile all cards with that name from that player's hand and graveyard.", """
        {"name": "Name and Burn", "spell": {"targets": ["opponent"], "effects": [{"nameAndExile": "target", "nameFilter": {"not": ["land"]}, "damagePerRevealed": 3, "all": true}], "text": "Choose a nonland card name. Target opponent reveals their hand. Name and Burn deals 3 damage to that player for each card with the chosen name revealed this way, then exile all cards with that name from that player's hand and graveyard."}}
        """);

    /// <summary>"Create a 1/1 red Whelp creature token with devour 2.": the token that devours a creature when it enters.</summary>
    private static CardDefinition WhelpCall() => Make("Whelp Call", "Sorcery", "{1}", null, "Create a 1/1 red Whelp creature token with devour 2.", """
        {"spell": {"effects": [{"tokens": 1, "token": {"name": "Whelp", "types": "Creature — Dragon", "power": 1, "toughness": 1, "colors": ["R"], "devour": 2}}], "text": "Create a 1/1 red Whelp creature token with devour 2."}}
        """);

    /// <summary>"As this creature enters, choose a color.": a creature whose color is chosen by its controller on entering.</summary>
    private static CardDefinition HueSentinel() => Make("Hue Sentinel", "Creature — Construct", "{2}", "2/2", "As this creature enters, choose a color.", """
        {"name": "Hue Sentinel", "chooseOnEnter": "color"}
        """);

    private static CardDefinition MirrorCall() => Make("Mirror Call", "Sorcery", "{1}", null, "Create a token that's a copy of target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"copy": "target"}], "text": "Create a token that's a copy of target creature."}}
        """);

    /// <summary>"At the beginning of each end step, if it's not your turn and the opponent hasn't cast a creature spell this turn, create a 1/1 Mote token.": the
    /// token is made only at the end step of an opponent's turn without a creature spell.</summary>
    private static CardDefinition QuietShrine() => Make("Quiet Shrine", "Enchantment", "{1}", null, "At the beginning of each end step, if it's not your turn and no creature spell was cast this turn by the turn's player, create a 1/1 colorless Mote creature token.", """
        {"name": "Quiet Shrine", "abilities": [{"trigger": "eachEndStep", "when": {"all": [{"not": "yourTurn"}, {"not": {"triggeredPlayerCastSpellThisTurn": {"types": ["creature"]}}}]}, "effects": [{"tokens": 1, "token": {"name": "Mote", "types": "Creature — Spirit", "power": 1, "toughness": 1}}], "text": "At the beginning of each end step, if it's not your turn and no creature spell was cast this turn by the turn's player, create a 1/1 colorless Mote creature token."}]}
        """);

    /// <summary>"Whenever equipped creature blocks a creature, that creature doesn't untap during its controller's next untap step.": the blocked creature.</summary>
    private static CardDefinition FrostbindHook() => Make("Frostbind Hook", "Artifact — Equipment", "{1}", null, "Whenever equipped creature blocks a creature, that creature doesn't untap during its controller's next untap step.", """
        {"name": "Frostbind Hook", "abilities": [{"trigger": "equippedBlocksCreature", "effects": [{"skipNextUntap": "triggered"}], "text": "Whenever equipped creature blocks a creature, that creature doesn't untap during its controller's next untap step."}]}
        """);

    /// <summary>"Enchant creature\nWhenever enchanted creature deals damage to a player, that player discards two cards.": the Aura's trigger.</summary>
    private static CardDefinition VenomThorn() => Make("Venom Thorn", "Enchantment — Aura", "{1}", null, "Enchant creature\nWhenever enchanted creature deals damage to a player, that player discards two cards.", """
        {"aura": "creature", "abilities": [{"trigger": "attachedDealsDamageToPlayer", "effects": [{"discard": 2, "who": "triggeredPlayer"}], "text": "Whenever enchanted creature deals damage to a player, that player discards two cards."}]}
        """);

    /// <summary>"Whenever a source an opponent controls deals damage to you, put that many +1/+1 counters on this creature.": the counters come from the damage.</summary>
    private static CardDefinition EmberWarden() => Make("Ember Warden", "Creature — Imp", "{1}{R}", "1/1", "Whenever a source an opponent controls deals damage to you, put that many +1/+1 counters on Ember Warden.", """
        {"name": "Ember Warden", "abilities": [{"trigger": "opponentSourceDamagesYou", "effects": [{"counters": "triggerAmount", "what": "self"}], "text": "Whenever a source an opponent controls deals damage to you, put that many +1/+1 counters on Ember Warden."}]}
        """);

    /// <summary>"Put a bribery counter on target creature.": a sorcery that puts a counter of its own kind.</summary>
    private static CardDefinition BribeNote() => Make("Bribe Note", "Sorcery", "{1}", null, "Put a bribery counter on target creature.", """
        {"spell": {"targets": ["creature"], "effects": [{"counters": 1, "kind": "bribery", "what": "target"}], "text": "Put a bribery counter on target creature."}}
        """);

    /// <summary>"Creatures with a bribery counter on them can't attack or block.": a static ability on the creatures with the counter.</summary>
    private static CardDefinition BribeSeal() => Make("Bribe Seal", "Enchantment", "{1}", null, "Creatures with a bribery counter on them can't attack or block.", """
        {"name": "Bribe Seal", "abilities": [{"static": {"affects": "creatures", "filter": {"hasCounterKind": "bribery"}, "pump": [0, 0], "keywords": ["Can't attack", "Can't block"]}, "text": "Creatures with a bribery counter on them can't attack or block."}]}
        """);

    /// <summary>"Return all creatures to their owners' hands, along with all creature cards in graveyards.": a sorcery that bounces creatures from both battlefields and
    /// both graveyards.</summary>
    private static CardDefinition MassRecall() => Make("Mass Recall", "Sorcery", "{1}", null, "Return all creatures to their owners' hands. Return all creature cards in graveyards to their owners' hands.", """
        {"spell": {"effects": [{"bounceAll": {"types": ["creature"], "controller": "any"}, "andGraveyards": true}], "text": "Return all creatures to their owners' hands. Return all creature cards in graveyards to their owners' hands."}}
        """);

    private static CardDefinition OldNotice() => Make("Old Notice", "Sorcery", "{1}", null, "Draw a card.", """
        {"spell": {"effects": [{"draw": 1}], "text": "Draw a card."}}
        """);

    /// <summary>"Counter target spell. If that spell is countered this way, put it on top of its owner's library instead of into the graveyard.": the countered spell
    /// goes on top of its owner's library.</summary>
    private static CardDefinition TopVeto() => Make("Top Veto", "Instant", "{1}", null, "Counter target spell. If that spell is countered this way, put it on top of its owner's library instead of into its owner's graveyard.", """
        {"spell": {"targets": [{"kind": "spell", "controller": "any", "text": "target spell"}], "effects": [{"counter": "target", "topIfCountered": true}], "text": "Counter target spell. If that spell is countered this way, put it on top of its owner's library instead of into its owner's graveyard."}}
        """);

    /// <summary>"Destroy target creature if it has the least power among creatures on the battlefield.": the least power, a tie included.</summary>
    private static CardDefinition CullTheWeak() => Make("Cull the Weak", "Sorcery", "{1}", null, "Destroy target creature if it has the least power among creatures on the battlefield.", """
        {"spell": {"targets": ["creature"], "effects": [{"if": {"target": "target", "is": {"controller": "any", "types": ["creature"], "leastPowerOnBattlefield": true}}, "then": [{"destroy": "target"}]}], "text": "Destroy target creature if it has the least power among creatures on the battlefield."}}
        """);

    /// <summary>"Prevent all damage that would be dealt to artifact creatures this turn.": an instant that prevents damage to artifact creatures.</summary>
    private static CardDefinition WardingFog() => Make("Warding Fog", "Instant", "{1}", null, "Prevent all damage that would be dealt to artifact creatures this turn.", """
        {"spell": {"effects": [{"preventDamage": true, "toMatching": {"controller": "any", "types": ["creature"], "allTypes": ["artifact"]}}], "text": "Prevent all damage that would be dealt to artifact creatures this turn."}}
        """);

    private static CardDefinition GearCub() => Make("Gear Cub", "Artifact Creature — Construct", "{1}", "2/2", "", null);

    /// <summary>"{T}: Target land you control becomes the basic land type of your choice until end of turn.": the land type chosen by name.</summary>
    private static CardDefinition ShiftingCharm() => Make("Shifting Charm", "Artifact", "{1}", null, "{1}: Target land you control becomes the basic land type of your choice until end of turn.", """
        {"name": "Shifting Charm", "abilities": [{"cost": "{1}", "targets": ["land:you"], "effects": [{"become": "target", "setLandType": "choice"}], "text": "{1}: Target land you control becomes the basic land type of your choice until end of turn."}]}
        """);

    /// <summary>"Swampcycling {2}, mountaincycling {2}": a card with two cycling lines on one line of oracle text.</summary>
    private static CardDefinition RidgeCycler() => Make("Ridge Cycler", "Creature — Beast", "{2}{G}", "2/2", "Swampcycling {2}, mountaincycling {2}", "{}", null, "Swampcycling", "Mountaincycling", "Landcycling");

    /// <summary>"Sacrifice a white creature, a blue creature, and a black creature": the ability needs three different creatures, one of each color.</summary>
    [Fact]
    public async Task SacrificeOneCreatureOfEachColorNeedsThreeDifferentCreatures()
    {
        Assert.Equal((false, 0, 0), await TriadDraw(three: false));
        Assert.Equal((true, 1, 3), await TriadDraw(three: true));
    }

    /// <summary>Whether the Triad Engine's ability is offered, the hand size and the creature cards in the graveyard after the ability is taken when it is offered.</summary>
    private static async Task<(bool Offered, int Hand, int Graveyard)> TriadDraw(bool three)
    {
        var duel = new Duel();
        var engine = duel.Add(Duel.P0, TriadEngine());
        duel.Add(Duel.P0, Colored("Pale Sentry", new[] { "W" }));
        duel.Add(Duel.P0, Colored("Dusk Warden", new[] { "U", "B" }));
        if (three) duel.Add(Duel.P0, Colored("Dawn Pilot", new[] { "W", "U" }));
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (Ability(engine, 0)(legal) is { } use) { offered = true; return use; }
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        return (offered, player.Hand.Count, player.Graveyard.Count);
    }

    /// <summary>"If you would lose the game, instead shuffle...": a loss is replaced, and the player is at 20 life with seven cards in hand, the artifact shuffled away.
    /// Without the artifact, the same loss ends the game.</summary>
    [Fact]
    public async Task LosingTheGameIsReplacedByTheArtifactOnlyWhenItIsInPlay()
    {
        var duel = new Duel();
        var relic = duel.Add(Duel.P0, WardedRelic());
        duel.Game.State.GetPlayer(Duel.P0).Life = 3;
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(5));
        duel.Defender.Act = Steps(Cast(jab));

        await duel.RunUntilTurn();

        Assert.Equal((20, 7, Zone.Library), (Life(duel, Duel.P0), HandSize(duel, Duel.P0), duel.Card(relic).Zone));
    }

    /// <summary>"You lose the game.": the same loss from a spell of the player's own, replaced with the artifact in play and ending the game without it.</summary>
    [Fact]
    public async Task AnOwnSpellThatLosesTheGameIsReplacedOnlyWithTheArtifactInPlay()
    {
        var withRelic = await OwnLoseSpell(withRelic: true);
        Assert.Equal((20, 7, (Zone?)Zone.Library, (PlayerId?)null), (withRelic.Life, withRelic.Hand, withRelic.Zone, withRelic.Winner));
        var without = await OwnLoseSpell(withRelic: false);
        Assert.Equal((PlayerId?)Duel.P1, without.Winner);
    }

    /// <summary>Player 0 casts the losing spell, with or without the artifact: the life, hand, artifact zone and winner after the spell.</summary>
    private static async Task<(int Life, int Hand, Zone? Zone, PlayerId? Winner)> OwnLoseSpell(bool withRelic)
    {
        var duel = new Duel();
        var relic = withRelic ? duel.Add(Duel.P0, WardedRelic()) : (CardId?)null;
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, FinalGambit());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return (Life(duel, Duel.P0), HandSize(duel, Duel.P0), relic is { } id ? (Zone?)duel.Card(id).Zone : null, duel.Game.State.Winner);
    }

    /// <summary>"Prevent all damage that would be dealt to you. Exile that many cards from your graveyard, chosen by you.": five damage is prevented and five cards are
    /// exiled from seven, and three cards are all exiled from three.</summary>
    [Fact]
    public async Task PreventedDamageExilesThatManyCardsFromTheGraveyard()
    {
        Assert.Equal((20, 2, 5), await ShieldAgainstDamage(7));
        Assert.Equal((20, 0, 3), await ShieldAgainstDamage(3));
    }

    /// <summary>The life, graveyard size and exile size of player 0 after player 1 deals 5 to player 0 with the Ashen Ward on the battlefield.</summary>
    private static async Task<(int Life, int Graveyard, int Exiled)> ShieldAgainstDamage(int cards)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, AshenWard());
        for (int i = 0; i < cards; i++) PutInGraveyard(duel, Duel.P0, Bear());
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(5));
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Defender.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
        duel.Defender.Act = Steps(Cast(jab));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        return (Life(duel, Duel.P0), player.Graveyard.Count, player.Exile.Count);
    }

    /// <summary>"Creatures enter the battlefield under your control this turn": the creature in response enters under the caster's control, a token pair created by the
    /// opponent's sorcery that turn too (owned by the opponent), while the opponent's artifact and the creature of the next turn stay with the opponent.</summary>
    [Fact]
    public async Task CreaturesEnterUnderYourControlOnlyThisTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 4);
        var borrowed = duel.InHand(Duel.P0, BorrowedTurn());
        var creature = duel.InHand(Duel.P1, Bear("Plain Bear"));
        var sorcery = duel.InHand(Duel.P1, TwinCall());
        var trinket = duel.InHand(Duel.P1, DullTrinket());
        var late = duel.InHand(Duel.P1, Bear("Spare Bear"));
        var defenderSteps = Steps(Cast(creature), Cast(sorcery), Cast(trinket));
        var borrowedSteps = Steps(Cast(borrowed));
        duel.Attacker.Act = (view, legal) => duel.Card(creature).Zone == Zone.Stack ? borrowedSteps(view, legal) : PassPriority.Instance;
        duel.Defender.Act = (view, legal) => duel.Game.State.TurnNumber == 4 ? (Cast(late)(legal) ?? PassPriority.Instance) : defenderSteps(view, legal);

        await duel.RunUntilTurn(5);

        var tokens = duel.Game.State.Battlefield.Select(duel.Game.State.GetCard).Where(c => c.Name == "Spirit").ToList();
        Assert.Equal((Duel.P0, Duel.P1), (duel.Card(creature).Controller, duel.Card(creature).Owner));
        Assert.Equal(new[] { (Duel.P0, Duel.P1), (Duel.P0, Duel.P1) }, tokens.Select(c => (c.Controller, c.Owner)));
        Assert.Equal(Duel.P1, duel.Card(trinket).Controller);
        Assert.Equal(Duel.P1, duel.Card(late).Controller);
    }

    /// <summary>"Exile the top five cards of your library. An opponent separates them into two piles. Choose a pile": the opponent's first pile (the land and the first
    /// creature) is played, and the other three cards stay in exile.</summary>
    [Fact]
    public async Task TheOpponentsPileIsPlayedFromTheTopFiveCards()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, PileSplit());
        var land = duel.InHand(Duel.P0, GenericCards.Forest);
        var instant = duel.InHand(Duel.P0, QuietSpell());
        var first = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var second = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var third = duel.InHand(Duel.P0, Bear("Plain Bear"));
        var top = new[] { land, instant, first, second, third };
        var arranged = false;
        var steps = Steps(Cast(spell));
        duel.Attacker.Act = (view, legal) =>
        {
            // The library is shuffled when the game starts, so the five cards are put on its top now.
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, top);
                arranged = true;
            }
            return steps(view, legal);
        };
        duel.Attacker.Option = (_, _) => 0;
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Defender.Choose = (_, request) => request.Options.Where(c => c.Id == land || c.Id == first).Select(c => c.Id).ToList();

        await duel.RunUntilTurn();

        Assert.Equal(
            (Zone.Battlefield, Zone.Exile, Zone.Battlefield, Zone.Exile, Zone.Exile),
            (duel.Card(land).Zone, duel.Card(instant).Zone, duel.Card(first).Zone, duel.Card(second).Zone, duel.Card(third).Zone));
    }

    /// <summary>"Search your library for up to five creature cards, each with the same name as a creature you control": one copy for each creature controlled with that
    /// name, so two bears and one cub enter tapped and the third bear stays in the library.</summary>
    [Fact]
    public async Task SearchForNamesakesOfTheCreaturesYouControl()
    {
        var duel = new Duel(new[] { Bear(), Bear(), Bear(), Bear("Other Cub") });
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear());
        duel.Add(Duel.P0, Bear("Other Cub"));
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, KinCall());
        // The search is "up to five": the seat takes every card offered.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var battlefield = duel.Game.State.Battlefield.Select(duel.Game.State.GetCard).ToList();
        var library = duel.Game.State.GetPlayer(Duel.P0).Library.Select(duel.Card).ToList();
        Assert.Equal(((4, 2, 1), (2, 1)), (
            (battlefield.Count(c => c.Name == "Plain Bear" && c.Controller == Duel.P0), battlefield.Count(c => c.Name == "Other Cub" && c.Controller == Duel.P0), library.Count(c => c.Name == "Plain Bear")),
            (battlefield.Count(c => c.Name == "Plain Bear" && c.Tapped), battlefield.Count(c => c.Name == "Other Cub" && c.Tapped))));
    }

    /// <summary>"Reveal the top three cards of your library. Target opponent chooses whether you put them into your hand. If not, put them into your graveyard and draw
    /// five cards.": when the opponent says yes, the cards go to hand; when no, to the graveyard and five cards are drawn.</summary>
    [Fact]
    public async Task TheOpponentChoosesWhetherTheRevealedCardsGoToYourHand()
    {
        Assert.Equal(((3, 1), (5, 4)), (await DeepPleaResult(yes: true), await DeepPleaResult(yes: false)));
    }

    /// <summary>The hand size and graveyard size of player 0 after Deep Plea, with the opponent's answer.</summary>
    private static async Task<(int Hand, int Graveyard)> DeepPleaResult(bool yes)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var spell = duel.InHand(Duel.P0, DeepPlea());
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = Steps(Cast(spell));
        duel.Defender.YesNo = (_, _) => yes;

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P0);
        return (player.Hand.Count, player.Graveyard.Count);
    }

    /// <summary>"Whenever you tap a Mountain, a Forest, or a Plains for mana, add one additional mana of that type": the Forest gives two green, the Island gives one blue,
    /// and the opponent's Mountain gives two red on the opponent's turn.</summary>
    [Fact]
    public async Task ALandOfTheThreeTypesTapsForAnExtraManaOfItsType()
    {
        Assert.Equal((2, 1, 2), (
            await PoolAfterTap(GenericCards.Forest, ManaType.Green, onDefenderTurn: false),
            await PoolAfterTap(GenericCards.Island, ManaType.Blue, onDefenderTurn: false),
            await PoolAfterTap(GenericCards.Mountain, ManaType.Red, onDefenderTurn: true)));
    }

    /// <summary>How much mana of one type the land's controller has in the pool after tapping that land for it, with Prism Sprout on the battlefield of player 0.</summary>
    private static async Task<int> PoolAfterTap(CardDefinition land, ManaType type, bool onDefenderTurn)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, PrismSprout());
        var owner = onDefenderTurn ? Duel.P1 : Duel.P0;
        var source = duel.Add(owner, land);
        var tapped = false;
        var result = -1;
        PlayerAction Act(IReadOnlyList<PlayerAction> legal)
        {
            if (!tapped && legal.OfType<ActivateManaAbility>().FirstOrDefault(a => a.Source == source && a.Type == type) is { } tap)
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

        await duel.RunUntilTurn(onDefenderTurn ? 3 : 2);

        return result;
    }

    /// <summary>Whether the Swamp is a Mountain during the turn, whether it is still a Swamp during the turn, and whether it is a Swamp at the next turn.</summary>
    private static async Task<(bool Mountain, bool Swamp, bool SwampNextTurn)> SwampAfterCharm()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var swamp = duel.Add(Duel.P0, GenericCards.Swamp);
        var charm = duel.Add(Duel.P0, ShiftingCharm());
        var activated = false;
        var mountain = false;
        var swampDuring = true;
        duel.Attacker.Targets = Pick(swamp);
        duel.Attacker.Option = (_, request) => request.Options.ToList().IndexOf("Mountain");
        duel.Attacker.Act = (_, legal) =>
        {
            if (activated)
            {
                mountain = duel.Card(swamp).HasSubtype("Mountain");
                swampDuring = duel.Card(swamp).HasSubtype("Swamp");
                return PassPriority.Instance;
            }
            activated = true;
            return Ability(charm, 0)(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return (mountain, swampDuring, duel.Card(swamp).HasSubtype("Swamp"));
    }

    /// <summary>"Terrain Graft": a Swamp enchanted with the Aura has the three basic land types, not Swamp, and taps for red, green and white but not black.</summary>
    [Fact]
    public async Task AnEnchantedLandHasTheThreeLandTypesAndTapsForTheirMana()
    {
        var duel = new Duel();
        var swamp = duel.Add(Duel.P0, GenericCards.Swamp);
        duel.Game.SetupPermanent(Duel.P0, TerrainGraft(), swamp);
        var types = new HashSet<ManaType>();
        duel.Attacker.Act = (_, legal) =>
        {
            foreach (var a in legal.OfType<ActivateManaAbility>().Where(a => a.Source == swamp)) types.Add(a.Type);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        var card = duel.Card(swamp);
        Assert.Equal((true, true, true, false, false), (card.HasSubtype("Mountain"), card.HasSubtype("Forest"), card.HasSubtype("Plains"), card.HasSubtype("Swamp"), types.Contains(ManaType.Black)));
        Assert.True(types.SetEquals(new[] { ManaType.Red, ManaType.Green, ManaType.White }));
    }

    /// <summary>"You may cast this spell for {0} if a creature is attacking you, you control a Forest, and you control a Plains": castable in combat with both lands, not
    /// without the Plains, and not outside combat.</summary>
    [Fact]
    public async Task GladeWardenIsCastForNothingOnlyInCombatWithAForestAndAPlains()
    {
        Assert.Equal((true, false, false), (
            await GladeWardenCastable(plains: true, attack: true),
            await GladeWardenCastable(plains: false, attack: true),
            await GladeWardenCastable(plains: true, attack: false)));
    }

    /// <summary>Whether Glade Warden is offered to player 0 on player 1's turn, with the Forest (and the Plains) tapped, and a creature of player 1 attacking or not.</summary>
    private static async Task<bool> GladeWardenCastable(bool plains, bool attack)
    {
        var duel = new Duel();
        var forest = duel.Add(Duel.P0, GenericCards.Forest);
        duel.Card(forest).Tapped = true;
        if (plains)
        {
            var white = duel.Add(Duel.P0, GenericCards.Plains);
            duel.Card(white).Tapped = true;
        }
        var warden = duel.InHand(Duel.P0, GladeWarden());
        var raider = duel.Add(Duel.P1, Bear("Raider Bear"));
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (duel.Game.State.TurnNumber == 2) offered |= legal.OfType<CastSpell>().Any(c => c.Card == warden);
            return PassPriority.Instance;
        };
        duel.Defender.Attack = (_, possible, defenders) => attack && possible.Contains(raider) ? new[] { new AttackDeclaration(raider, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(3);

        return offered;
    }

    /// <summary>"Playing with the top card revealed": the abilities of an artifact or creature card on top of the library can be activated from the creature; an instant
    /// on top has none.</summary>
    [Fact]
    public async Task TheTopCardsCreatureAbilityIsActivatableFromTheLookoutOnly()
    {
        Assert.Equal((true, false), (await TopCardAbilityOffered(creatureOnTop: true), await TopCardAbilityOffered(creatureOnTop: false)));
    }

    /// <summary>Whether player 0 can activate an ability of the card on top of its library, which is a creature or an instant, while the Lookout Imp is in play.</summary>
    private static async Task<bool> TopCardAbilityOffered(bool creatureOnTop)
    {
        var duel = new Duel();
        var lookout = duel.Add(Duel.P0, LookoutImp());
        var top = duel.InHand(Duel.P0, creatureOnTop ? SparkPinger() : QuickSpark());
        var arranged = false;
        var offered = false;
        duel.Attacker.Act = (_, legal) =>
        {
            if (!arranged)
            {
                PutOnTop(duel, Duel.P0, new[] { top });
                arranged = true;
                return PassPriority.Instance;
            }
            offered |= legal.OfType<ActivateAbility>().Any(a => a.Source == lookout);
            return PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        return offered;
    }

    /// <summary>"Delayed trigger: at the beginning of that player's next upkeep, that player may pay {U}. If they don't, Dawn Spite deals 3 damage to them": with no payment
    /// the target is at 14 on turn 4, and with an Island paying the {U} it is at 17.</summary>
    [Fact]
    public async Task TheOpponentMayPayToAvoidTheDelayedDamage()
    {
        Assert.Equal((14, 17), (await LifeAfterDawnSpite(payWithIsland: false), await LifeAfterDawnSpite(payWithIsland: true)));
    }

    /// <summary>The life of player 1 on turn 4, after Dawn Spite and the upkeep of turn 2, with or without an Island to pay {U}.</summary>
    private static async Task<int> LifeAfterDawnSpite(bool payWithIsland)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        if (payWithIsland) duel.Add(Duel.P1, GenericCards.Island);
        var spell = duel.InHand(Duel.P0, DawnSpite());
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Act = Steps(Cast(spell));
        // Paying is an action the player may take before that step.
        duel.Defender.Act = (_, legal) => (payWithIsland ? legal.OfType<PayToAvoidDelayedTrigger>().FirstOrDefault() : null) ?? (PlayerAction)PassPriority.Instance;

        await duel.RunUntilTurn(4);

        return Life(duel, Duel.P1);
    }

    /// <summary>"Target creature may attack this turn only" with "Deal 1 damage to target creature": after the instant, the target is the only one of the opponent's creatures
    /// that may attack on the opponent's turn.</summary>
    [Fact]
    public async Task OnlyTheTargetOfTheInstantMayAttackThatTurn()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var target = duel.Add(Duel.P1, Bear("Guard Brute", "3/3"));
        var other = duel.Add(Duel.P1, Bear("Spare Bear"));
        var notice = duel.InHand(Duel.P1, QuietNotice());
        var instant = duel.InHand(Duel.P0, LoneSummons());
        var steps = Steps(Cast(instant));
        var possible = new List<CardId>();
        // The instant is cast while the spell of player 1 is on the stack.
        duel.Attacker.Act = (view, legal) => duel.Card(notice).Zone == Zone.Stack ? steps(view, legal) : PassPriority.Instance;
        duel.Attacker.Targets = Pick(target);
        duel.Defender.Act = (_, legal) => Cast(notice)(legal) ?? PassPriority.Instance;
        duel.Defender.Attack = (_, attackers, _) =>
        {
            possible.AddRange(attackers);
            return Array.Empty<AttackDeclaration>();
        };

        await duel.RunUntilTurn(3);

        Assert.Equal((false, true), (possible.Contains(other), possible.Contains(target)));
    }

    /// <summary>"As this creature enters, choose an opponent": the creature gets -1/-1 for each card in the chosen opponent's hand, so three cards make a 4/4.</summary>
    [Fact]
    public async Task TheChosenOpponentsHandSizeShrinksTheCreature()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 5);
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P1, Bear("Spare Bear"));
        var giant = duel.InHand(Duel.P0, HandGiant());
        duel.Attacker.Act = Steps(Cast(giant));

        await duel.RunUntilTurn();

        Assert.Equal((4, 4), (duel.Card(giant).Power, duel.Card(giant).Toughness));
    }

    /// <summary>"As this creature enters, you may reveal any number of artifact cards from your hand": with two artifact cards revealed, the creature enters with two +1/+1
    /// counters, and the two artifacts stay in hand.</summary>
    [Fact]
    public async Task RevealedArtifactsGiveCountersAndStayInHand()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var first = duel.InHand(Duel.P0, DullTrinket());
        var second = duel.InHand(Duel.P0, DullTrinket());
        var scout = duel.InHand(Duel.P0, RevealingScout());
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(scout));

        await duel.RunUntilTurn();

        Assert.Equal((2, Zone.Hand, Zone.Hand), (duel.Card(scout).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne), duel.Card(first).Zone, duel.Card(second).Zone));
    }

    /// <summary>"Whenever a creature that was damaged by equipped creature dies, exile it": a blocker killed by the equipped creature is exiled, and a creature killed by
    /// another source stays in the graveyard.</summary>
    [Fact]
    public async Task EquipmentExilesCreaturesItsCreatureKilled()
    {
        Assert.Equal((Zone.Exile, Zone.Graveyard), (await BlockerZone(byCombat: true), await BlockerZone(byCombat: false)));
    }

    /// <summary>The zone of the 1/1 of player 1 after it dies, killed in combat by the equipped creature, or by a spell of player 0 that is not an attack.</summary>
    private static async Task<Zone> BlockerZone(bool byCombat)
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Plain Bear", "3/3"));
        duel.Game.SetupPermanent(Duel.P0, BloodthornBlade(), bear);
        var guard = duel.Add(Duel.P1, Bear("Guard Cub", "1/1"));
        if (byCombat)
        {
            duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();
            duel.Defender.Block = (_, _) => new[] { new BlockDeclaration(guard, bear) };
        }
        else
        {
            duel.Lands(Duel.P0, 1);
            var dart = duel.InHand(Duel.P0, SparkDart());
            duel.Attacker.Targets = Pick(guard);
            duel.Attacker.Act = Steps(Cast(dart));
        }

        await duel.RunUntilTurn();

        return duel.Card(guard).Zone;
    }

    /// <summary>"Choose a nonland card name": the names offered have no land (the Forest and the nonbasic land are not offered), the named card is one of the names, and
    /// the two copies in hand are revealed for 6 damage, with the three copies exiled.</summary>
    [Fact]
    public async Task NameAndBurnOffersNoLandsAndExilesEveryCopy()
    {
        var result = await NameAndBurnResult();
        Assert.Equal((false, false, true), (result.Offered.Contains("Forest"), result.Offered.Contains("Quarry Hall"), result.Offered.Contains("Hunter Pact")));
        Assert.Equal((14, 3), (result.Life, result.Exiled));
    }

    /// <summary>The names offered when the card is cast, and the life and exile size of player 1 after Name and Burn names the card in hand and graveyard.</summary>
    private static async Task<(IReadOnlyList<string> Offered, int Life, int Exiled)> NameAndBurnResult()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P1, QuarryHall());
        duel.InHand(Duel.P1, Bear("Hunter Pact"));
        duel.InHand(Duel.P1, Bear("Hunter Pact"));
        var spell = duel.InHand(Duel.P0, NameAndBurn());
        PutInGraveyard(duel, Duel.P1, Bear("Hunter Pact"));
        IReadOnlyList<string> offered = Array.Empty<string>();
        duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P1).Take(1).ToList();
        duel.Attacker.Option = (_, request) =>
        {
            offered = request.Options;
            return request.Options.ToList().IndexOf("Hunter Pact");
        };
        duel.Attacker.Choose = (_, request) => request.Options.Select(c => c.Id).ToList();
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        var player = duel.Game.State.GetPlayer(Duel.P1);
        return (offered, Life(duel, Duel.P1), player.Exile.Count);
    }

    /// <summary>"Create a 1/1 red Whelp creature token with devour 2": a Bear devoured by the Whelp makes it a 3/3, and a copy of a creature with "choose a color"
    /// has a color chosen by its controller.</summary>
    [Fact]
    public async Task DevourAndCopiesOfChosenColorCreatures()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 2);
        var bear = duel.Add(Duel.P0, Bear());
        var sentinel = duel.Add(Duel.P0, HueSentinel());
        var whelpSpell = duel.InHand(Duel.P0, WhelpCall());
        var mirror = duel.InHand(Duel.P0, MirrorCall());
        duel.Attacker.Choose = (_, request) => request.Options.Where(c => duel.Card(c.Id).Name == "Plain Bear").Take(request.Max).Select(c => c.Id).ToList();
        duel.Attacker.Targets = Pick(sentinel);
        duel.Attacker.Act = Steps(Cast(whelpSpell), Cast(mirror));

        await duel.RunUntilTurn();

        var battlefield = duel.Game.State.Battlefield.Select(duel.Game.State.GetCard).ToList();
        var whelp = battlefield.First(c => c.Name == "Whelp");
        var copy = battlefield.FirstOrDefault(c => c.Name == "Hue Sentinel" && c.Id != sentinel);
        Assert.Equal((3, 3, Zone.Graveyard), (whelp.Power, whelp.Toughness, duel.Card(bear).Zone));
        Assert.NotNull(copy?.ChosenColor);
    }

    /// <summary>"At the beginning of each end step, if it's not your turn and no creature spell was cast this turn by the turn's player": one Mote is made at the
    /// opponent's end step with no creature cast, none when the opponent casts a creature, and none at the controller's own end step.</summary>
    [Fact]
    public async Task AnEndStepTokenOnlyAtAnOpponentsTurnWithoutACreatureSpell()
    {
        Assert.Equal((1, 0), (await MotesAfterTurnTwo(castCreature: false), await MotesAfterTurnTwo(castCreature: true)));
    }

    /// <summary>The number of Motes player 0 controls after the opponent's second turn, with or without a creature spell by the opponent.</summary>
    private static async Task<int> MotesAfterTurnTwo(bool castCreature)
    {
        var duel = new Duel();
        duel.Add(Duel.P0, QuietShrine());
        duel.Lands(Duel.P1, 1);
        var bear = duel.InHand(Duel.P1, Bear("Spare Bear"));
        if (castCreature) duel.Defender.Act = Steps(Cast(bear));

        await duel.RunUntilTurn(3);

        return Named(duel, Duel.P0, "Mote");
    }

    /// <summary>"Whenever equipped creature blocks a creature, that creature doesn't untap during its controller's next untap step": the blocked attacker is still tapped
    /// during turn 4.</summary>
    [Fact]
    public async Task ACreatureBlockedByAnEquippedCreatureStaysTapped()
    {
        Assert.True(await BlockedCreatureTapped());
    }

    /// <summary>Whether the attacker of player 1, blocked by the equipped creature of player 0 on turn 2, is still tapped at the start of turn 5 (after turn 4).</summary>
    private static async Task<bool> BlockedCreatureTapped()
    {
        var duel = new Duel();
        var equipped = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Game.SetupPermanent(Duel.P0, FrostbindHook(), equipped);
        var attacker = duel.Add(Duel.P1, Bear("Wall Pup", "0/9"));
        duel.Defender.Attack = (_, possible, defenders) =>
            duel.Game.State.TurnNumber == 2 && possible.Contains(attacker) ? new[] { new AttackDeclaration(attacker, defenders[0]) } : Array.Empty<AttackDeclaration>();
        duel.Attacker.Block = (_, _) => new[] { new BlockDeclaration(equipped, attacker) };

        await duel.RunUntilTurn(5);

        return duel.Card(attacker).Tapped;
    }

    /// <summary>"Whenever enchanted creature deals damage to a player, that player discards two cards": the opponent of the enchanted creature discards two of its three
    /// cards after the combat damage.</summary>
    [Fact]
    public async Task AnAuraDamageTriggerMakesTheDamagedPlayerDiscard()
    {
        var duel = new Duel();
        var bear = duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Game.SetupPermanent(Duel.P0, VenomThorn(), bear);
        for (int i = 0; i < 3; i++) duel.InHand(Duel.P1, Bear("Spare Bear"));
        duel.Attacker.Attack = (_, possible, defenders) => possible.Contains(bear) ? new[] { new AttackDeclaration(bear, defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn();

        Assert.Equal(1, HandSize(duel, Duel.P1));
    }

    /// <summary>"Whenever a source an opponent controls deals damage to you, put that many +1/+1 counters on this creature": three from the opponent's spell, and none from
    /// the creature's own controller's damage.</summary>
    [Fact]
    public async Task DamageFromAnOpponentsSourcePutsCountersOnTheCreature()
    {
        Assert.Equal((3, 0), (await WardenCountersAfter(opponentsSource: true), await WardenCountersAfter(opponentsSource: false)));
    }

    /// <summary>The +1/+1 counters on Ember Warden after the damage to player 0 from a spell of the opponent, or from a spell of player 0 itself.</summary>
    private static async Task<int> WardenCountersAfter(bool opponentsSource)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var warden = duel.Add(Duel.P0, EmberWarden());
        if (opponentsSource)
        {
            var jab = duel.InHand(Duel.P1, Jab(3));
            duel.Defender.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
            duel.Defender.Act = Steps(Cast(jab));
        }
        else
        {
            var burn = duel.InHand(Duel.P0, Jab(3, "Self Burn"));
            duel.Attacker.Targets = (_, request) => request.LegalAt(0).Where(t => t.Player == Duel.P0).Take(1).ToList();
            duel.Attacker.Act = Steps(Cast(burn));
        }

        await duel.RunUntilTurn();

        return duel.Card(warden).Counters.GetValueOrDefault(CounterKind.PlusOnePlusOne);
    }

    /// <summary>"Creatures with a bribery counter on them can't attack or block": the bribed creature is not offered as an attacker nor as a blocker, and an unbribed
    /// creature is offered as both.</summary>
    [Fact]
    public async Task ACreatureWithABriberyCounterCantAttackOrBlock()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var bribed = duel.Add(Duel.P1, Bear("Guard Bear"));
        var other = duel.Add(Duel.P1, Bear("Spare Bear"));
        duel.Add(Duel.P0, Bear("Own Bear", "3/3"));
        duel.Add(Duel.P0, BribeSeal());
        var note = duel.InHand(Duel.P0, BribeNote());
        var attackers = new List<CardId>();
        var blockers = new List<CardId>();
        duel.Attacker.Targets = Pick(bribed);
        duel.Attacker.Act = Steps(Cast(note));
        duel.Defender.Attack = (_, possible, _) =>
        {
            attackers.AddRange(possible);
            return Array.Empty<AttackDeclaration>();
        };
        duel.Defender.Block = (_, request) =>
        {
            blockers.AddRange(request.Blockers);
            return Array.Empty<BlockDeclaration>();
        };
        duel.Attacker.Attack = (_, possible, defenders) => duel.Game.State.TurnNumber == 3 && possible.Count > 0 ? new[] { new AttackDeclaration(possible[0], defenders[0]) } : Array.Empty<AttackDeclaration>();

        await duel.RunUntilTurn(4);

        Assert.Equal((false, true, false, true), (attackers.Contains(bribed), attackers.Contains(other), blockers.Contains(bribed), blockers.Contains(other)));
    }

    /// <summary>"Return all creatures to their owners' hands. Return all creature cards in graveyards to their owners' hands.": creatures on both battlefields and creature
    /// cards in both graveyards go back to hand, and a sorcery card in the graveyard stays there.</summary>
    [Fact]
    public async Task MassRecallReturnsCreaturesFromBothBattlefieldsAndGraveyards()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Add(Duel.P0, Bear("Plain Bear"));
        duel.Add(Duel.P1, Bear("Guard Bear"));
        PutInGraveyard(duel, Duel.P0, Bear("Spare Bear"));
        PutInGraveyard(duel, Duel.P1, Bear("Late Bear"));
        var stale = PutInGraveyard(duel, Duel.P0, OldNotice());
        var spell = duel.InHand(Duel.P0, MassRecall());
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        Assert.Equal((2, 2, Zone.Graveyard), (HandSize(duel, Duel.P0), HandSize(duel, Duel.P1), duel.Card(stale).Zone));
    }

    /// <summary>"Counter target spell... put it on top of its owner's library": the countered spell is the top card of its owner's library.</summary>
    [Fact]
    public async Task ACounteredSpellGoesOnTopOfItsOwnersLibrary()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        var jab = duel.InHand(Duel.P1, Jab(2, "Spark Jab"));
        var veto = duel.InHand(Duel.P0, TopVeto());
        var vetoSteps = Steps(Cast(veto));
        duel.Defender.Act = Steps(Cast(jab));
        duel.Attacker.Act = (view, legal) => duel.Card(jab).Zone == Zone.Stack ? vetoSteps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((jab, Zone.Library), (duel.Game.State.GetPlayer(Duel.P1).Library[0], duel.Card(jab).Zone));
    }

    /// <summary>"Destroy target creature if it has the least power among creatures on the battlefield": a 6/4 survives beside a 2/2, the 2/2 dies, and one of two tied
    /// 2/2 dies.</summary>
    [Fact]
    public async Task OnlyACreatureWithTheLeastPowerIsDestroyed()
    {
        Assert.Equal((Zone.Battlefield, Zone.Graveyard, Zone.Graveyard), (
            await CullZone(new[] { "6/4", "2/2" }, 0),
            await CullZone(new[] { "6/4", "2/2" }, 1),
            await CullZone(new[] { "2/2", "2/2" }, 0)));
    }

    /// <summary>The zone of the creature at <paramref name="index"/> after Cull the Weak targets it, for player 1's creatures of the given powers and toughnesses.</summary>
    private static async Task<Zone> CullZone(string[] stats, int index)
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var creatures = stats.Select((pt, i) => duel.Add(Duel.P1, Bear($"Creature {i}", pt))).ToList();
        var spell = duel.InHand(Duel.P0, CullTheWeak());
        duel.Attacker.Targets = Pick(creatures[index]);
        duel.Attacker.Act = Steps(Cast(spell));

        await duel.RunUntilTurn();

        return duel.Card(creatures[index]).Zone;
    }

    /// <summary>"Prevent all damage that would be dealt to artifact creatures this turn": the artifact creature blocking an attacker survives, and the other blocker dies.</summary>
    [Fact]
    public async Task DamageToArtifactCreaturesIsPreventedOnlyForThem()
    {
        var duel = new Duel();
        duel.Lands(Duel.P0, 1);
        var first = duel.Add(Duel.P0, Bear("Brave Bear", "3/3"));
        var second = duel.Add(Duel.P0, Bear("Brave Bear", "3/3"));
        var gear = duel.Add(Duel.P1, GearCub());
        var plain = duel.Add(Duel.P1, Bear("Plain Bear"));
        var fog = duel.InHand(Duel.P0, WardingFog());
        var blocked = false;
        var steps = Steps(Cast(fog));
        duel.Attacker.Attack = (_, possible, defenders) => new[] { first, second }.Where(possible.Contains).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        duel.Defender.Block = (_, _) =>
        {
            blocked = true;
            return new[] { new BlockDeclaration(gear, first), new BlockDeclaration(plain, second) };
        };
        // The fog is cast once the blocks are declared, before combat damage.
        duel.Attacker.Act = (view, legal) => blocked ? steps(view, legal) : PassPriority.Instance;

        await duel.RunUntilTurn();

        Assert.Equal((Zone.Battlefield, Zone.Graveyard), (duel.Card(gear).Zone, duel.Card(plain).Zone));
    }

    /// <summary>"{1}: Target land you control becomes the basic land type of your choice until end of turn": the land is a Mountain during the turn, and a Swamp again on
    /// the next turn.</summary>
    [Fact]
    public async Task ChosenLandTypeLastsUntilTheEndOfTheTurn()
    {
        var (during, swampDuring, swampNextTurn) = await SwampAfterCharm();
        Assert.Equal((true, false, true), (during, swampDuring, swampNextTurn));
    }

    /// <summary>Two cycling lines on one card, the second of which finds a Mountain, and a cycling line without a script (not a supported card).</summary>
    [Fact]
    public async Task TwoCyclingLinesOnOneLineAreBothOffered()
    {
        var duel = new Duel(new[] { GenericCards.Mountain, GenericCards.Forest });
        duel.Lands(Duel.P0, 2);
        var card = duel.InHand(Duel.P0, RidgeCycler());
        // The search for a Mountain is "up to one": the seat takes the card offered.
        duel.Attacker.Choose = (_, request) => request.Options.Take(request.Max).Select(c => c.Id).ToList();
        var offered = new HashSet<int>();
        var cycle = Ability(card, 1);
        duel.Attacker.Act = (_, legal) =>
        {
            offered.UnionWith(legal.OfType<ActivateAbility>().Where(a => a.Source == card).Select(a => a.Index));
            return cycle(legal) ?? PassPriority.Instance;
        };

        await duel.RunUntilTurn();

        var hand = duel.Game.State.GetPlayer(Duel.P0).Hand;
        Assert.Equal(new[] { 0, 1 }, offered.OrderBy(i => i).ToArray());
        Assert.Equal(1, hand.Count(c => duel.Card(c).Name == "Mountain"));
        Assert.NotEqual(CardSupport.Full, OracleOnlySupport());
    }

    /// <summary>The support level of a card whose only line is "Cycling—Sacrifice a land" with no script.</summary>
    private static CardSupport OracleOnlySupport()
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = $"shards-vocabulary-{_next++}", ["name"] = "Dune Walker", ["layout"] = "normal", ["mana_cost"] = "{2}", ["type_line"] = "Creature — Beast",
            ["oracle_text"] = "Cycling—Sacrifice a land", ["power"] = "2", ["toughness"] = "2", ["keywords"] = new[] { "Cycling" }, ["colors"] = Array.Empty<string>(),
        });
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(json))).First();
        var (_, support) = CardFactory.Create(record, null);
        return support;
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
