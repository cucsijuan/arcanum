// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using Arcanum.Cards;
using Arcanum.Data.CardData;
using Arcanum.Data.Scripts;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>Bonus sheet mechanics: attack triggers, enter tapped, auras, damage triggers, graveyard targeting, doublers, land mana, zero life, untap, mana creatures, exile and return, destruction triggers, mill counts and time counters. The cards are invented.</summary>
public class BonusSheetMechanicsTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Scripted(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"bonus-mech-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static Scenario Casting()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault() ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    /// <summary>
    /// Like Casting, but taps the mana sources first: the extra mana of a triggered mana ability only exists once a source is tapped.
    /// That is done in a main phase (PlayLand is offered only there), because the mana pool empties at the end of each step.
    /// </summary>
    private static Scenario TapThenCast()
    {
        var s = new Scenario();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().Cast<PlayerAction>().FirstOrDefault()
            ?? (legal.OfType<PlayLand>().Any() ? legal.OfType<ActivateManaAbility>().Cast<PlayerAction>().FirstOrDefault() : null)
            ?? PassPriority.Instance;
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return s;
    }

    /// <summary>Player 0 activates the first ability of the named permanent as soon as it can, and never attacks. The result says whether it did.</summary>
    private static Func<bool> ActivateFirst(Scenario s, string name)
    {
        bool done = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!done && legal.OfType<ActivateAbility>().FirstOrDefault(a => s.Card(a.Source).Name == name) is { } ability) { done = true; return ability; }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, _, _) => Array.Empty<AttackDeclaration>();
        return () => done;
    }

    /// <summary>Puts a card straight into its owner's graveyard before the game starts.</summary>
    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    /// <summary>Attacks with one creature of the given power from player 0 and counts the damage the attack trigger deals to the opponent.</summary>
    private static async Task<(int Life, int Pings)> AttackWith(int power)
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Lookout Drum", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "creatureAttacks", "filter": { "types": ["creature"], "controller": "you", "maxPower": 2 }, "effects": [ { "damage": 1, "to": "attackedByTriggered" } ] } ] }"""));
        s.Add(P0, Creature("Runner", power, 3));
        int before = s.Game.State.GetPlayer(P1).Life;
        await s.RunUntilTurn();
        int pings = s.Game.Log.OfType<DamageDealt>().Count(d => d.TargetPlayer == P1 && !d.IsCombat);
        return (before - s.Game.State.GetPlayer(P1).Life, pings);
    }

    [Fact]
    public async Task AnAttackerOfPowerTwoOrLessMakesTheAttackedPlayerLoseOneMore()
    {
        var small = await AttackWith(power: 2);
        Assert.Equal(3, small.Life); // 2 combat damage and 1 from the trigger
        Assert.Equal(1, small.Pings);

        var big = await AttackWith(power: 3);
        Assert.Equal(3, big.Life); // combat damage only
        Assert.Equal(0, big.Pings); // no trigger for power 3
    }

    [Fact]
    public async Task OpponentsCreaturesAndTokensEnterTappedWhileTheCardIsOnTheBattlefield()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Sealed Gate", "Enchantment", "{0}", """{ "opponentsArtifactsAndCreaturesEnterTapped": true }"""));
        var mine = s.InHand(P0, Creature("Sentry", 1, 1));
        s.Lands(P1, 1);
        var theirs = s.InHand(P1, Creature("Foe", 1, 1));
        s.InHand(P1, Scripted("Thrall Call", "Sorcery", "{0}", """{ "spell": { "effects": [ { "tokens": 1, "token": { "name": "Thrall Token", "types": "Creature — Thrall", "colors": [], "power": 1, "toughness": 1 } } ] } }"""));
        await s.RunUntilTurn(3);
        var token = s.Game.State.Battlefield.Select(s.Card).Single(c => c.Name == "Thrall Token");
        Assert.Equal(Zone.Battlefield, s.Card(theirs).Zone);
        Assert.False(s.Card(mine).Tapped); // player 0's own creature enters untapped
        Assert.True(s.Card(theirs).Tapped); // the opponent's creature enters tapped
        Assert.True(token.Tapped); // and so does the opponent's token
    }

    [Fact]
    public async Task EnchantedCreatureDealingDamageToTheOpponentMakesTheControllerDraw()
    {
        var s = new Scenario();
        int? library = null;
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            library ??= s.Game.State.GetPlayer(P0).Library.Count;
            return act(view, legal);
        };
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        var thorn = s.Add(P0, Scripted("Draw Thorn", "Enchantment — Aura", "{0}", """{ "abilities": [ { "trigger": "enchantedDealsDamageToOpponent", "effects": [ { "draw": 1 } ] } ] }""", "Enchant creature"));
        s.Card(thorn).AttachedTo = bear;
        await s.RunUntilTurn();
        Assert.Equal(18, s.Game.State.GetPlayer(P1).Life); // the enchanted creature hit for 2
        Assert.Equal(1, library!.Value - s.Game.State.GetPlayer(P0).Library.Count);
    }

    [Fact]
    public async Task DamageToACreatureAlsoDealsItsAmountToItsController()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Pain Mirror", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "creatureDealtDamage", "filter": { "types": ["creature"], "controller": "any" }, "effects": [ { "damage": "triggerAmount", "to": "triggeredPlayer" } ] } ] }"""));
        s.Add(P1, Creature("Bear", 3, 3));
        s.InHand(P0, Scripted("Ember Dart", "Sorcery", "{R}", """{ "spell": { "targets": ["creature"], "effects": [ { "damage": 3, "to": "target" } ] } }"""));
        await s.RunUntilTurn();
        Assert.Equal(17, s.Game.State.GetPlayer(P1).Life); // the trigger deals the 3 again to the opponent
    }

    private static async Task<(bool Offered, Zone Bear, bool Returned)> TryRecall(bool warden)
    {
        var s = Casting();
        if (warden) s.Add(P0, Scripted("Grave Warden", "Enchantment", "{0}", """{ "graveyardCardsCantBeTargeted": true }"""));
        var bear = PutInGraveyard(s, P0, Creature("Old Bear", 2, 2));
        var spell = s.InHand(P0, Scripted("Recall Thread", "Sorcery", "{0}", """{ "spell": { "targets": [{ "kind": "graveyardCard" }], "effects": [ { "bounce": "target" } ] } }"""));
        bool offered = false;
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            offered |= legal.OfType<CastSpell>().Any(c => c.Card == spell);
            return act(view, legal);
        };
        await s.RunUntilTurn();
        bool returned = s.Game.Log.Any(e => e is CardMoved m && m.Card == bear && m.To == Zone.Hand);
        return (offered, s.Card(bear).Zone, returned);
    }

    [Fact]
    public async Task CardsInGraveyardsCannotBeTargetedWhileTheCardIsOnTheBattlefield()
    {
        var blocked = await TryRecall(warden: true);
        Assert.False(blocked.Offered); // no legal target, so the spell is not offered
        Assert.Equal(Zone.Graveyard, blocked.Bear);
        Assert.False(blocked.Returned);

        var open = await TryRecall(warden: false);
        Assert.True(open.Offered); // the same spell is offered without the card
        Assert.True(open.Returned);
    }

    private static async Task<int> TokensMadeByOpponent(bool doubler)
    {
        var s = new Scenario();
        if (doubler) s.Add(P0, Scripted("Twin Mirror", "Enchantment", "{0}", """{ "doublesEveryonesTokens": true }"""));
        s.InHand(P1, Scripted("Thrall Call", "Sorcery", "{0}", """{ "spell": { "effects": [ { "tokens": 1, "token": { "name": "Thrall Token", "types": "Creature — Thrall", "colors": [], "power": 1, "toughness": 1 } } ] } }"""));
        await s.RunUntilTurn(3);
        return s.Game.State.Battlefield.Select(s.Card).Count(c => c.Name == "Thrall Token" && c.Controller == P1);
    }

    private static async Task<int> CountersOnOpponentsCreature(bool doubler)
    {
        var s = Casting();
        s.Lands(P0, 1);
        if (doubler) s.Add(P0, Scripted("Counter Mirror", "Enchantment", "{0}", """{ "doublesPlusOneCountersOnAnyCreature": true }"""));
        var bear = s.Add(P1, Creature("Bear", 2, 2));
        s.InHand(P0, Scripted("Sprout Note", "Sorcery", "{1}", """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [ { "counters": 1, "kind": "+1/+1", "what": "target" } ] } }"""));
        await s.RunUntilTurn();
        return s.Card(bear).CounterCount(CounterKind.PlusOnePlusOne);
    }

    [Fact]
    public async Task ATokenOrACounterFromAnyPlayerIsDoubled()
    {
        Assert.Equal(1, await TokensMadeByOpponent(doubler: false));
        Assert.Equal(2, await TokensMadeByOpponent(doubler: true)); // the opponent's single token becomes two

        Assert.Equal(1, await CountersOnOpponentsCreature(doubler: false));
        Assert.Equal(2, await CountersOnOpponentsCreature(doubler: true)); // one counter becomes two
    }

    [Fact]
    public async Task DamageFromYourSourcesIsTripled()
    {
        var s = Casting();
        s.Lands(P0, 1);
        s.Add(P0, Scripted("Ember Triple", "Enchantment", "{0}", """{ "triplesDamageOfYourSources": true }"""));
        s.InHand(P0, Scripted("Ember Dart", "Sorcery", "{1}", """{ "spell": { "targets": ["opponent"], "effects": [ { "damage": 2, "to": "target" } ] } }"""));
        await s.RunUntilTurn();
        Assert.Equal(14, s.Game.State.GetPlayer(P1).Life); // 2 damage tripled to 6
    }

    private static async Task<bool> GreenPairIsCastWithFen(bool withGrove)
    {
        var s = TapThenCast();
        if (withGrove) s.Add(P0, Scripted("Echo Grove", "Enchantment", "{0}", """{ "landManaBonus": "anyLandSameType" }"""));
        s.Add(P0, new CardDefinition { Name = "Sump Fen", Types = CardType.Land, TapForMana = new[] { ManaType.Green } });
        var spell = s.InHand(P0, Scripted("Green Pair", "Sorcery", "{G}{G}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        await s.RunUntilTurn();
        return s.Card(spell).Zone == Zone.Graveyard;
    }

    [Fact]
    public async Task ANonbasicLandTapsForAnExtraManaOfItsType()
    {
        Assert.True(await GreenPairIsCastWithFen(withGrove: true)); // one green from the land, one more of the same type
        Assert.False(await GreenPairIsCastWithFen(withGrove: false)); // one green from the nonbasic land alone
    }

    private static async Task<(bool Lost, int Life, int Poison)> AtZeroLife(bool damaged)
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Plague Ward", "Enchantment", "{0}", """{ "rules": ["NoLossForZeroLife"], "damageToYouAsInfectAtZeroLife": true }"""));
        s.Game.State.GetPlayer(P0).Life = 0;
        if (damaged)
        {
            s.Lands(P1, 1);
            s.InHand(P1, Scripted("Ember Lash", "Sorcery", "{R}", """{ "spell": { "targets": ["opponent"], "effects": [ { "damage": 2, "to": "target" } ] } }"""));
        }
        await s.RunUntilTurn(3);
        var player = s.Game.State.GetPlayer(P0);
        return (player.HasLost, player.Life, player.Poison);
    }

    [Fact]
    public async Task APlayerAtZeroLifeDoesNotLoseAndDamageGivesPoisonInstead()
    {
        var idle = await AtZeroLife(damaged: false);
        Assert.False(idle.Lost); // zero life is not a loss while the card is out

        var hit = await AtZeroLife(damaged: true);
        Assert.False(hit.Lost);
        Assert.Equal(0, hit.Life); // the damage does not lower life any further
        Assert.Equal(2, hit.Poison); // it gives poison counters, one for each point
    }

    [Fact]
    public async Task CreaturesStayTappedThroughTheirControllersUntapStepWhileLandsUntap()
    {
        var s = Casting();
        s.Add(P0, Scripted("Frozen Sigil", "Enchantment", "{0}", """{ "creaturesDontUntap": true }"""));
        var bear = s.Add(P0, Creature("Bear", 2, 2));
        var land = s.Add(P0, GenericCards.Mountain);
        s.Card(bear).Tapped = true;
        s.Card(land).Tapped = true;
        await s.RunUntilTurn(4); // player 0's untap step happens on turn 3
        Assert.True(s.Card(bear).Tapped);
        Assert.False(s.Card(land).Tapped);
    }

    private static async Task<bool> GreenPairIsCastFromElf(bool withLeyline)
    {
        var s = TapThenCast();
        if (withLeyline) s.Add(P0, Scripted("Leyline Brace", "Enchantment", "{0}", """{ "extraGreenWhenYouTapCreatureForMana": true }"""));
        s.Add(P0, Scripted("Glade Elf", "Creature — Elf", "{0}", """{ "tapForMana": "{G}" }""", "", "1", "1"));
        var spell = s.InHand(P0, Scripted("Green Pair", "Sorcery", "{G}{G}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        await s.RunUntilTurn();
        return s.Card(spell).Zone == Zone.Graveyard;
    }

    [Fact]
    public async Task TappingACreatureForGreenAddsAnExtraGreen()
    {
        Assert.True(await GreenPairIsCastFromElf(withLeyline: true)); // the elf's G plus the extra G
        Assert.False(await GreenPairIsCastFromElf(withLeyline: false)); // the elf alone gives one G
    }

    [Fact]
    public async Task TheTopCardIsExiledFaceDownAndReturnsToHandAtTheNextEndStep()
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Seer Idol", "Artifact", "{0}", """{ "abilities": [ { "cost": "life:1", "effects": [ { "exileTop": 1, "faceDown": true }, { "atNextEndStepOf": "you", "about": "exiled", "effects": [ { "bounce": "triggered" } ] } ] } ] }"""));
        CardId? top = null;
        bool exiledFaceDown = false;
        var offered = ActivateFirst(s, "Seer Idol");
        var act = s.Attacker.Act;
        s.Attacker.Act = (view, legal) =>
        {
            top ??= s.Game.State.GetPlayer(P0).Library[0];
            if (top is { } card && s.Card(card).Zone == Zone.Exile) exiledFaceDown |= s.Card(card).FaceDown;
            return act(view, legal);
        };
        int life = s.Game.State.GetPlayer(P0).Life;
        await s.RunUntilTurn();
        Assert.True(offered());
        Assert.Equal(life - 1, s.Game.State.GetPlayer(P0).Life); // the life cost was paid
        Assert.True(exiledFaceDown); // the top card was exiled face down
        Assert.Contains(s.Game.Log, e => e is CardMoved m && m.Card == top && m.To == Zone.Hand); // and it came back at the end step
    }

    /// <summary>The opponent destroys one of player 0's permanents (an artifact, or a creature in the other case). Returns the zones of the opponent's artifact and of player 0's creature.</summary>
    private static async Task<(Zone Lamp, Zone Bear)> DestroyAgainstWatchKeeper(bool creature)
    {
        var s = Casting();
        s.Add(P0, Scripted("Watch Keeper", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "opponentDestroysYourPermanent", "filter": { "not": ["creature"] }, "targets": [{ "kind": "permanent", "controlledByTriggeredPlayer": true }], "effects": [ { "destroy": "target" } ] } ] }"""));
        s.Add(P0, new CardDefinition { Name = "Brass Idol", Types = CardType.Artifact });
        var bear = s.Add(P0, Creature("Old Bear", 2, 2));
        var lamp = s.Add(P1, new CardDefinition { Name = "Tin Lamp", Types = CardType.Artifact });
        s.Lands(P1, 1);
        s.InHand(P1, Scripted("Shatter Note", "Sorcery", "{R}", creature
            ? """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [ { "destroy": "target" } ] } }"""
            : """{ "spell": { "targets": [{ "kind": "permanent", "controller": "opponent", "filter": { "types": ["artifact"] } }], "effects": [ { "destroy": "target" } ] } }"""));
        s.Attacker.Targets = (_, _) => new[] { Abilities.Target.Of(lamp) };
        await s.RunUntilTurn(3);
        return (s.Card(lamp).Zone, s.Card(bear).Zone);
    }

    [Fact]
    public async Task AnOpponentDestroyingANoncreaturePermanentMakesThemLoseOneOfTheirOwn()
    {
        var artifact = await DestroyAgainstWatchKeeper(creature: false);
        Assert.Equal(Zone.Graveyard, artifact.Lamp); // the destroyer's own artifact is destroyed in return

        var creature = await DestroyAgainstWatchKeeper(creature: true);
        Assert.Equal(Zone.Graveyard, creature.Bear); // the creature is destroyed
        Assert.Equal(Zone.Battlefield, creature.Lamp); // but that does not trigger the card
    }

    private static async Task<(int Milled, int TokensLeft)> MilledAfterOpponentsSpell(bool tokens)
    {
        var s = new Scenario();
        s.Add(P0, Scripted("Grave Quill", "Enchantment", "{0}", """{ "abilities": [ { "trigger": "eachEndStep", "effects": [ { "mill": "cardsPutIntoGraveyardThisTurn", "who": "you" } ] } ] }"""));
        if (tokens)
        {
            s.Add(P0, Creature("Thrall Token", 1, 1) with { IsToken = true });
            s.Add(P0, Creature("Thrall Token", 1, 1) with { IsToken = true });
            s.Lands(P1, 2);
            for (int i = 0; i < 2; i++)
                s.InHand(P1, Scripted("Shatter Note", "Sorcery", "{R}", """{ "spell": { "targets": [{ "kind": "creature", "controller": "opponent" }], "effects": [ { "destroy": "target" } ] } }"""));
        }
        else
        {
            s.Lands(P1, 1);
            s.InHand(P1, Scripted("Ash Note", "Sorcery", "{R}", """{ "spell": { "effects": [ { "discard": 2, "who": "opponents" } ] } }"""));
        }
        await s.RunUntilTurn(3);
        int milled = s.Game.Log.OfType<CardMoved>().Count(m => m.Owner == P0 && m.From == Zone.Library && m.To == Zone.Graveyard);
        int left = s.Game.State.Battlefield.Select(s.Card).Count(c => c.Name == "Thrall Token");
        return (milled, left);
    }

    [Fact]
    public async Task CardsPutIntoYourGraveyardThisTurnAreMilledAtTheEndStepButTokensDoNotCount()
    {
        var discarded = await MilledAfterOpponentsSpell(tokens: false);
        Assert.Equal(2, discarded.Milled); // two cards discarded this turn, two milled at the end step

        var destroyed = await MilledAfterOpponentsSpell(tokens: true);
        Assert.Equal(0, destroyed.TokensLeft); // both tokens were destroyed
        Assert.Equal(0, destroyed.Milled); // tokens going to the graveyard are not counted
    }

    [Fact]
    public async Task OneSpellPerTurnCanBeCastForFreeWithTimeCountersAsItsLimit()
    {
        var s = Casting();
        var vault = s.Add(P0, Scripted("Time Vault", "Artifact", "{0}", """{ "freeUpToTimeCountersOncePerTurn": true, "abilities": [ { "trigger": "upkeep", "effects": [ { "counters": 1, "kind": "time", "what": "self" } ] } ] }"""));
        s.Card(vault).Counters[CounterKind.Time] = 2;
        var first = s.InHand(P0, Scripted("Quick Lore", "Sorcery", "{1}{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        var second = s.InHand(P0, Scripted("Quick Note", "Sorcery", "{1}{R}", """{ "spell": { "effects": [ { "gainLife": 1 } ] } }"""));
        bool castFirst = false, offeredSecond = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!castFirst && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == first) is { } cast) { castFirst = true; return cast; }
            offeredSecond |= castFirst && legal.OfType<CastSpell>().Any(c => c.Card == second); // only the first one is free this turn
            return PassPriority.Instance;
        };
        await s.RunUntilTurn();
        Assert.True(castFirst); // a two-mana-value spell with no lands, paid by the time counters
        Assert.Equal(Zone.Graveyard, s.Card(first).Zone);
        Assert.False(offeredSecond);
        Assert.DoesNotContain(s.Game.Log, e => e is SpellCast sc && sc.Card == second);
    }
}
