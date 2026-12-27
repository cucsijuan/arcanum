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
/// Vocabulary for a sorcery that separates a player's permanents into two piles, an aura searched out of a graveyard and attached
/// to a creature, a rule that limits untapping to one creature, a permanent that stops casting from graveyards and libraries and
/// keeps creature cards out of play, a creature that grows whenever a player sacrifices a creature, a creature that destroys a
/// creature with its own name, an instant that gathers cards with different names for its caster and an opponent to split, and a
/// sorcery with miracle. Cards are built from JSON scripts and played in a small two-player game.
/// </summary>
public class PilesAndCageVocabularyTests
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

    [Fact]
    public async Task APlayerSeparatesPermanentsIntoPilesAndTheOtherSacrificesOnePile()
    {
        var duel = new Duel();
        var sorcery = duel.InHand(Duel.P0, Make("Pile Sweep", "Sorcery", "{B}", null,
            "Split all permanents target player controls into two piles. That player sacrifices the permanents in the pile of their choice.",
            """{ "spell": { "targets": ["player"], "effects": [{ "permanentPilesSacrifice": "target" }], "text": "Split all permanents target player controls into two piles. That player sacrifices the permanents in the pile of their choice." } }"""));
        duel.Add(Duel.P0, GenericCards.Swamp);
        var idol = duel.Add(Duel.P1, Make("Tin Idol", "Artifact", "{2}", null, "", null));
        var bear = duel.Add(Duel.P1, Make("Ash Bear", "Creature — Bear", "{1}{B}", "2/2", "", null));
        var lantern = duel.Add(Duel.P1, Make("Reed Lantern", "Artifact", "{1}", null, "", null));
        CardId? kept = null;
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Player == Duel.P1) };
        duel.Attacker.Choose = (_, request) =>
        {
            kept = request.Options[0].Id; // pile 1 is the first permanent chosen; pile 2 is the rest
            return new[] { kept.Value };
        };
        duel.Defender.Option = (_, _) => 1; // sacrifices pile 2
        duel.Attacker.Act = (_, legal) => Cast(sorcery)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(kept!.Value).Zone); // pile 1 stays
        foreach (var doomed in new[] { idol, bear, lantern }.Where(id => id != kept.Value))
            Assert.Equal(Zone.Graveyard, duel.Card(doomed).Zone); // pile 2 is sacrificed
    }

    // ------------------------------------------------------------------ search the graveyard and library for an aura, attach it to a creature

    [Fact]
    public async Task AnActivatedAbilitySearchesForAnAuraAndAttachesItToATargetCreature()
    {
        var duel = new Duel();
        var aura = PutInGraveyard(duel, Duel.P0, Make("Webbing Net", "Enchantment — Aura", "{1}{B}", null,
            "Enchant creature\nEnchanted creature can't attack or block.",
            """{ "abilities": [{ "static": { "affects": "enchanted", "keywords": ["Can't attack", "Can't block"] }, "text": "Enchanted creature can't attack or block." }] }"""));
        var weaver = duel.Add(Duel.P0, Make("Web Weaver", "Creature — Spider", "{1}{B}", "1/1", "{1}: Fetch the aura named Webbing Net and attach it to target creature.",
            """{ "abilities": [{ "cost": "{1}", "targets": ["creature"], "effects": [{ "searchLibraryOrGraveyard": { "name": "Webbing Net" }, "to": "battlefield", "attachTo": "target" }], "text": "{1}: Fetch the aura named Webbing Net and attach it to target creature." }] }"""));
        var bear = duel.Add(Duel.P1, Make("Ash Bear", "Creature — Bear", "{1}{B}", "2/2", "", null));
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Card == bear) };
        duel.Attacker.Act = (_, legal) => Activate(weaver)(legal) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Equal(Zone.Battlefield, duel.Card(aura).Zone);
        Assert.Equal(bear, duel.Card(aura).AttachedTo);
    }

    // ------------------------------------------------------------------ players can't untap more than one creature

    [Fact]
    public async Task OnlyOneTappedCreatureUntapsDuringAnUntapStep()
    {
        var duel = new Duel();
        duel.Add(Duel.P1, Make("Stillness Engine", "Artifact", "{2}", null, "Players can't untap more than one creature during their untap steps.",
            """{ "untapAtMostOneCreature": true }"""));
        var first = duel.Add(Duel.P0, Make("Gray Hound", "Creature — Hound", "{1}{G}", "2/2", "", null));
        var second = duel.Add(Duel.P0, Make("Gray Stag", "Creature — Stag", "{1}{G}", "2/2", "", null));
        duel.Card(first).Tapped = true;
        duel.Card(second).Tapped = true;
        await duel.RunUntilTurn(2); // turn 1's untap step has passed

        Assert.Equal(1, new[] { first, second }.Count(id => !duel.Card(id).Tapped));
    }

    // ------------------------------------------------------------------ creature cards can't enter from graveyards and libraries, and casting from them stops

    [Fact]
    public async Task AGraveyardCageKeepsCreatureCardsOutOfPlayAndStopsCastingFromGraveyards()
    {
        async Task<(bool FlashbackOffered, bool ReanimateCast, Zone Bear)> PlayFirstTurn(bool withCage)
        {
            var duel = new Duel();
            if (withCage)
                duel.Add(Duel.P1, Make("Grave Cage", "Artifact", "{1}", null,
                    "Creature cards in graveyards and libraries can't enter the battlefield.\nPlayers can't cast spells from graveyards or libraries.",
                    """{ "creatureCardsInGraveyardsAndLibrariesCantEnter": true, "playersCantCastFromGraveyardsOrLibraries": true }"""));
            var bear = PutInGraveyard(duel, Duel.P0, Make("Dead Bear", "Creature — Bear", "{1}{B}", "2/2", "", null));
            var flash = PutInGraveyard(duel, Duel.P0, Make("Late Thought", "Instant", "{U}", null, "Draw a card.\nFlashback {1}",
                """{ "spell": { "effects": [{ "draw": 1 }], "text": "Draw a card." } }"""));
            var reanimate = duel.InHand(Duel.P0, Make("Grave Call", "Sorcery", "{B}", null, "Return target creature card from your graveyard to the battlefield.",
                """{ "spell": { "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["creature"] }, "text": "target creature card from your graveyard" }], "effects": [{ "reanimate": "target" }], "text": "Return target creature card from your graveyard to the battlefield." } }"""));
            duel.Add(Duel.P0, GenericCards.Swamp);
            duel.Lands(Duel.P0, 1);
            bool flashbackOffered = false, reanimateCast = false;
            duel.Attacker.Act = (_, legal) =>
            {
                if (Cast(flash)(legal) is not null) flashbackOffered = true;
                if (Cast(reanimate)(legal) is { } cast)
                {
                    reanimateCast = true;
                    return cast;
                }
                return PassPriority.Instance;
            };
            await duel.RunUntilTurn();
            return (flashbackOffered, reanimateCast, duel.Card(bear).Zone);
        }

        var caged = await PlayFirstTurn(withCage: true);
        Assert.True(caged.ReanimateCast); // the sorcery was cast...
        Assert.Equal(Zone.Graveyard, caged.Bear); // ...but the creature card stayed in the graveyard
        Assert.False(caged.FlashbackOffered); // no casting from the graveyard

        var open = await PlayFirstTurn(withCage: false);
        Assert.Equal(Zone.Battlefield, open.Bear); // without the cage the creature comes back
        Assert.True(open.FlashbackOffered); // and the flashback card can be cast from the graveyard
    }

    // ------------------------------------------------------------------ whenever a player sacrifices a creature

    [Fact]
    public async Task AWatcherGetsACounterWhenAnyPlayerSacrificesACreature()
    {
        var duel = new Duel();
        var watcher = duel.Add(Duel.P0, Make("Vigil Watcher", "Creature — Watcher", "{1}{B}", "1/1",
            "Whenever a player sacrifices a creature, put a +1/+1 counter on this creature.",
            """{ "abilities": [{ "trigger": "playerSacrifices", "filter": { "types": ["creature"], "controller": "any" }, "effects": [{ "counters": 1, "what": "self" }], "text": "Whenever a player sacrifices a creature, put a +1/+1 counter on this creature." }] }"""));
        var gnat = duel.Add(Duel.P0, Make("Thorn Gnat", "Creature — Insect", "{B}", "1/1", "", null));
        var bear = duel.Add(Duel.P1, Make("Ash Bear", "Creature — Bear", "{1}{B}", "2/2", "", null));
        var offering = Make("Grim Offer", "Instant", "{1}", null, "Sacrifice a creature.",
            """{ "spell": { "effects": [{ "sacrifice": 1, "filter": { "types": ["creature"] }, "who": "you" }], "text": "Sacrifice a creature." } }""");
        var ownOffer = duel.InHand(Duel.P0, offering);
        var theirOffer = duel.InHand(Duel.P1, offering);
        duel.Lands(Duel.P0, 1);
        duel.Lands(Duel.P1, 1);
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == gnat).Select(o => o.Id).ToList(); // P0 sacrifices the gnat, not the watcher
        duel.Attacker.Act = (_, legal) => Cast(ownOffer)(legal) ?? PassPriority.Instance;
        duel.Defender.Act = (view, legal) => view.TurnNumber == 2 ? Cast(theirOffer)(legal) ?? PassPriority.Instance : PassPriority.Instance;
        await duel.RunUntilTurn(3);

        Assert.Equal(Zone.Graveyard, duel.Card(gnat).Zone); // P0's own sacrifice
        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone); // the opponent's sacrifice
        Assert.Equal(2, duel.Card(watcher).CounterCount(CounterKind.PlusOnePlusOne)); // one counter for each sacrifice
    }

    // ------------------------------------------------------------------ destroy a creature with the same name as this creature

    [Fact]
    public async Task AnAbilityTargetsOnlyCreaturesWithTheSameNameAsItsSource()
    {
        var duel = new Duel();
        var duelist = Make("Mirror Duelist", "Creature — Duelist", "{1}{R}", "2/2", "{1}: Destroy target creature with the same name as this creature.",
            """{ "abilities": [{ "cost": "{1}", "targets": [{ "kind": "creature", "controller": "any", "filter": { "namedLikeSource": true }, "text": "target creature with the same name as this creature" }], "effects": [{ "destroy": "target" }], "text": "{1}: Destroy target creature with the same name as this creature." }] }""");
        var mine = duel.Add(Duel.P0, duelist);
        var theirs = duel.Add(Duel.P1, duelist);
        var plain = duel.Add(Duel.P1, Make("Plain Bear", "Creature — Bear", "{1}{R}", "2/2", "", null));
        duel.Lands(Duel.P0, 1);
        List<Arcanum.Engine.Abilities.Target> legal = new();
        duel.Attacker.Targets = (_, request) =>
        {
            legal = request.Legal[0].ToList();
            return new[] { request.Legal[0].First(t => t.Card == theirs) };
        };
        duel.Attacker.Act = (_, actions) => Activate(mine)(actions) ?? PassPriority.Instance;
        await duel.RunUntilTurn();

        Assert.Contains(legal, t => t.Card == theirs); // the same name: legal
        Assert.DoesNotContain(legal, t => t.Card == plain); // another name: not legal
        Assert.Equal(Zone.Graveyard, duel.Card(theirs).Zone);
        Assert.Equal(Zone.Battlefield, duel.Card(plain).Zone);
    }

    // ------------------------------------------------------------------ gather cards with different names, the opponent gives two to the graveyard

    [Fact]
    public async Task AnOpponentChoosesTwoOfTheGatheredCardsForTheGraveyardAndTheRestGoToHand()
    {
        var duel = new Duel();
        var gifts = duel.InHand(Duel.P0, Make("Gather Offer", "Instant", "{1}", null,
            "Look at your library for up to four cards with different names. Target opponent chooses two of them. Put the chosen cards into your graveyard and the rest into your hand. Then shuffle.",
            """{ "spell": { "targets": ["opponent"], "effects": [{ "searchDifferentNamesOpponentPicks": 4, "picks": 2, "chooser": "target" }], "text": "Look at your library for up to four cards with different names. Target opponent chooses two of them. Put the chosen cards into your graveyard and the rest into your hand. Then shuffle." } }"""));
        var found = new[]
        {
            duel.Game.SetupInLibrary(Duel.P0, Make("Gather Alpha", "Creature — Gather", "{1}", "1/1", "", null)),
            duel.Game.SetupInLibrary(Duel.P0, Make("Gather Beta", "Creature — Gather", "{1}", "1/1", "", null)),
            duel.Game.SetupInLibrary(Duel.P0, Make("Gather Gamma", "Creature — Gather", "{1}", "1/1", "", null)),
            duel.Game.SetupInLibrary(Duel.P0, Make("Gather Delta", "Creature — Gather", "{1}", "1/1", "", null)),
        };
        duel.Lands(Duel.P0, 1);
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Player == Duel.P1) };
        duel.Attacker.Choose = (_, request) => request.Options.Where(o => found.Contains(o.Id)).Take(1).Select(o => o.Id).ToList(); // the caster takes all four, one at a time
        duel.Attacker.Act = (_, legal) => Cast(gifts)(legal) ?? PassPriority.Instance;
        int inGraveyard = -1, inHand = -1;
        duel.Game.EventRaised += e =>
        {
            // Read as the spell resolves: the caster's cleanup step later discards the hand over seven.
            if (e is SpellResolved r && r.Card == gifts)
            {
                inGraveyard = found.Count(id => duel.Card(id).Zone == Zone.Graveyard);
                inHand = found.Count(id => duel.Card(id).Zone == Zone.Hand);
            }
        };
        await duel.RunUntilTurn();

        Assert.Equal(2, inGraveyard); // the opponent's two
        Assert.Equal(2, inHand); // the rest
    }

    // ------------------------------------------------------------------ miracle: the first draw of the turn, cast for the miracle cost with X chosen

    [Fact]
    public async Task AMiracleSorceryIsCastForItsMiracleCostWithXChosenAndDamagesThePlayerAndTheirCreatures()
    {
        var duel = new Duel();
        var ember = duel.Game.SetupInLibrary(Duel.P0, Make("Ember Dawn", "Sorcery", "{X}{X}{R}", null,
            "Ember Dawn deals X damage to target player or planeswalker and each creature that player or that planeswalker's controller controls.\nMiracle {X}{R}",
            """{ "miracle": "{X}{R}", "spell": { "targets": ["playerOrPlaneswalker"], "effects": [{ "simultaneously": [{ "damage": "X", "to": "target" }, { "damage": "X", "to": { "each": { "types": ["creature"] }, "controlledBy": "target" } }] }], "text": "Ember Dawn deals X damage to target player or planeswalker and each creature that player or that planeswalker's controller controls." } }"""));
        var bear = duel.Add(Duel.P1, Make("Ash Bear", "Creature — Bear", "{1}{B}", "2/2", "", null));
        duel.Lands(Duel.P0, 3); // {2}{R} for X = 2
        bool placed = false;
        duel.Attacker.Act = (view, _) => // the libraries are shuffled as the game starts: the card goes on top in turn 3's upkeep, before its draw step
        {
            if (!placed && view.TurnNumber == 3 && view.Step == Step.Upkeep)
            {
                placed = true;
                var library = duel.Game.State.GetPlayer(Duel.P0).Library;
                library.Remove(ember);
                library.Insert(0, ember);
            }
            return PassPriority.Instance;
        };
        duel.Attacker.Targets = (_, request) => new[] { request.Legal[0].First(t => t.Player == Duel.P1) };
        duel.Attacker.Number = (_, _) => 2;
        await duel.RunUntilTurn(4);

        Assert.Equal(18, duel.Game.State.GetPlayer(Duel.P1).Life);
        Assert.Equal(Zone.Graveyard, duel.Card(ember).Zone);
        Assert.Equal(Zone.Graveyard, duel.Card(bear).Zone);
    }
}
