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

/// <summary>
/// Vocabulary for cipher (a spell encoded on a creature that copies it when the creature deals combat damage to a player), a mana
/// rider that lets an instant or sorcery be exiled with an artifact and cast from exile free, a creature that enters as a copy of a
/// creature card in a graveyard and exiles two, and a spell that casts a graveyard card this way and copies it.
/// </summary>
public class CipherAndCopyVocabularyTests
{
    private static int _next;

    /// <summary>A card from invented oracle data and a script, built through the card factory like an import.</summary>
    private static CardDefinition Make(string name, string typeLine, string manaCost, string script, string oracle = "", string? power = null, string? toughness = null, params string[] keywords)
    {
        var fields = new Dictionary<string, object?>
        {
            ["oracle_id"] = $"cipher-{_next++}", ["name"] = name, ["layout"] = "normal", ["mana_cost"] = manaCost,
            ["type_line"] = typeLine, ["oracle_text"] = oracle, ["keywords"] = keywords,
        };
        if (power is not null) { fields["power"] = power; fields["toughness"] = toughness; }
        var record = OracleJsonl.Import(new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields)))).First();
        var parsed = CardScriptParser.Parse(script);
        var (definition, support) = CardFactory.Create(record, parsed);
        Assert.True(support == CardSupport.Full, string.Join("; ", CardFactory.Explain(record, parsed)));
        return definition;
    }

    private static CardId PutInGraveyard(Scenario s, PlayerId owner, CardDefinition card)
    {
        var id = s.InHand(owner, card);
        var player = s.Game.State.GetPlayer(owner);
        player.Hand.Remove(id);
        player.Graveyard.Add(id);
        s.Card(id).Zone = Zone.Graveyard;
        return id;
    }

    /// <summary>The number of cards player 0 has drawn so far in the game.</summary>
    private static int Draws(Scenario s) => s.Game.Log.Count(e => e is CardDrawn d && d.Player == P0);

    /// <summary>A sorcery with cipher that draws a card.</summary>
    private static CardDefinition Ciphered() => Make("Test Cipher Draw", "Sorcery", "{1}", """{ "spell": { "effects": [{ "draw": 1 }] } }""", "", null, null, "Cipher");

    // ------------------------------------------------------------------ cipher: encoded, then copied on combat damage

    [Fact]
    public async Task EncodedCipherSpellCopiesItselfWhenTheCreatureDealsCombatDamage()
    {
        var s = new Scenario();
        var creature = s.Add(P0, Creature("Test Codebreaker", 2, 2));
        var spell = s.InHand(P0, Ciphered());
        s.Lands(P0, 1);
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == creature).Select(o => o.Id).ToList();
        int beforeCast = 0, beforeCombat = 0;
        bool cast = false;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } castSpell)
            {
                cast = true;
                beforeCast = Draws(s);
                return castSpell;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            if (s.Game.State.TurnNumber == 3) beforeCombat = Draws(s);
            return attackers.Where(a => a == creature && s.Game.State.TurnNumber == 3).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Exile, s.Card(spell).Zone); // encoded instead of going to the graveyard
        Assert.Equal(1, Draws(s) - beforeCast);
        await s.RunUntilTurn(4);
        Assert.Equal(1, Draws(s) - beforeCombat); // the copy, cast without paying its mana cost
        Assert.Equal(Zone.Exile, s.Card(spell).Zone); // the encoded card stays in exile
    }

    [Fact]
    public async Task CipherSpellGoesToTheGraveyardWhenYouDoNotEncodeIt()
    {
        var s = new Scenario();
        var creature = s.Add(P0, Creature("Test Codebreaker", 2, 2));
        var spell = s.InHand(P0, Ciphered());
        s.Lands(P0, 1);
        s.Attacker.Choose = (_, _) => Array.Empty<CardId>();
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Graveyard, s.Card(spell).Zone);
        Assert.Equal(Zone.Battlefield, s.Card(creature).Zone);
    }

    [Fact]
    public async Task CipherEndsWhenTheEncodedCreatureLeavesTheBattlefield()
    {
        var smash = Make("Test Smash", "Instant", "{1}", """{ "spell": { "targets": [{ "kind": "creature", "controller": "any" }], "effects": [{ "destroy": "target" }] } }""");
        var s = new Scenario();
        var encoded = s.Add(P0, Creature("Test Codebreaker", 2, 2));
        var replacement = s.Add(P0, Creature("Test Replacement", 2, 2));
        var spell = s.InHand(P0, Ciphered());
        var smashId = s.InHand(P0, smash);
        s.Lands(P0, 2);
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == encoded).Select(o => o.Id).ToList();
        bool cast = false, smashed = false;
        int beforeCombat = 0;
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == spell) is { } castSpell)
            {
                cast = true;
                return castSpell;
            }
            if (cast && !smashed && s.Game.State.TurnNumber == 3 && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == smashId) is { } smashCast)
            {
                smashed = true;
                return smashCast;
            }
            return PassPriority.Instance;
        };
        s.Attacker.Attack = (_, attackers, defenders) =>
        {
            if (s.Game.State.TurnNumber == 3) beforeCombat = Draws(s);
            return attackers.Where(a => a == replacement && s.Game.State.TurnNumber == 3).Select(a => new AttackDeclaration(a, defenders[0])).ToList();
        };
        await s.RunUntilTurn(4);
        Assert.True(smashed);
        Assert.Equal(Zone.Graveyard, s.Card(encoded).Zone); // the encoded creature was destroyed
        Assert.Equal(Zone.Exile, s.Card(spell).Zone);
        Assert.Equal(0, Draws(s) - beforeCombat); // no copy offered for the new creature's damage
    }

    // ------------------------------------------------------------------ artifact that exiles a small instant or sorcery when its mana is spent

    private static CardDefinition Relic() => Make("Test Relic Reservoir", "Artifact", "{0}",
        """{ "extraMana": [{ "types": "{U}", "rider": "MayExileSmallInstantOrSorceryWithSource" }], "abilities": [{ "cost": "{0}", "effects": [{ "castExiledFreeAnyNumber": true, "among": "exiledWithThis" }] }] }""");

    [Fact]
    public async Task SpellPaidWithTheRiderManaCanBeExiledWithTheArtifactAndCastFreeLater()
    {
        var pulse = Make("Test Pulse", "Instant", "{U}", """{ "spell": { "effects": [{ "draw": 1 }] } }""");
        var s = new Scenario();
        var relic = s.Add(P0, Relic());
        var pulseId = s.InHand(P0, pulse);
        bool cast = false, activated = false;
        int beforeActivate = 0;
        Zone? zoneBeforeActivate = null;
        CardId? exiledWithBeforeActivate = null;
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == pulseId).Select(o => o.Id).ToList();
        s.Attacker.Act = (_, legal) =>
        {
            if (!cast && legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == pulseId) is { } castPulse)
            {
                cast = true;
                return castPulse;
            }
            if (s.Card(pulseId).Zone == Zone.Exile && !activated && legal.OfType<ActivateAbility>().FirstOrDefault(a => a.Source == relic) is { } ability)
            {
                activated = true;
                zoneBeforeActivate = s.Card(pulseId).Zone;
                exiledWithBeforeActivate = s.Card(pulseId).ExiledWith?.Source;
                beforeActivate = Draws(s);
                return ability;
            }
            return PassPriority.Instance;
        };
        await s.RunUntilTurn(2);
        Assert.True(activated);
        Assert.Equal(Zone.Exile, zoneBeforeActivate); // the spell was exiled as it resolved
        Assert.Equal(relic, exiledWithBeforeActivate);
        Assert.Equal(1, Draws(s) - beforeActivate); // cast free from exile, it draws again
        Assert.Equal(Zone.Graveyard, s.Card(pulseId).Zone); // cast from exile, so it goes to the graveyard when it resolves
    }

    [Fact]
    public async Task InstantOfManaValueFourDoesNotTriggerTheRider()
    {
        var surge = Make("Test Surge", "Instant", "{3}{U}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = new Scenario();
        s.Add(P0, Relic());
        var surgeId = s.InHand(P0, surge);
        s.Lands(P0, 3);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == surgeId) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Graveyard, s.Card(surgeId).Zone);
        Assert.Null(s.Card(surgeId).ExiledWith);
    }

    // ------------------------------------------------------------------ enters as a copy, exiling two creature cards from graveyards

    private static CardDefinition Mirror() => Make("Test Mirror Bear", "Creature — Bear", "{2}",
        """{ "entersAsCopy": { "types": ["creature"] }, "entersAsCopyFromGraveyards": true, "entersAsCopyExilingTwo": true }""", "", "2", "2");

    [Fact]
    public async Task EntersAsACopyOfACreatureCardExilingTwoFromGraveyards()
    {
        var s = new Scenario();
        var brute = PutInGraveyard(s, P1, Creature("Test Brute", 3, 3));
        var lout = PutInGraveyard(s, P0, Creature("Test Lout", 4, 1));
        var mirror = s.InHand(P0, Mirror());
        s.Lands(P0, 2);
        int picks = 0;
        s.Attacker.Choose = (_, request) => picks++ == 0
            ? request.Options.Where(o => o.Id == brute || o.Id == lout).Select(o => o.Id).ToList()
            : new List<CardId> { brute };
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mirror) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal("Test Brute", s.Card(mirror).Name);
        Assert.Equal(7, s.Card(mirror).Power); // 3 + four +1/+1 counters
        Assert.Equal(7, s.Card(mirror).Toughness);
        Assert.Equal(Zone.Exile, s.Card(brute).Zone);
        Assert.Equal(Zone.Exile, s.Card(lout).Zone);
    }

    [Fact]
    public async Task WithOnlyOneCreatureCardInGraveyardsItEntersAsItself()
    {
        var s = new Scenario();
        var brute = PutInGraveyard(s, P1, Creature("Test Brute", 3, 3));
        var mirror = s.InHand(P0, Mirror());
        s.Lands(P0, 2);
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mirror) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal("Test Mirror Bear", s.Card(mirror).Name);
        Assert.Equal(2, s.Card(mirror).Power);
        Assert.Equal(Zone.Graveyard, s.Card(brute).Zone);
    }

    // ------------------------------------------------------------------ cast this way, and copies of the spell

    private static CardDefinition EchoRite() => Make("Test Echo Rite", "Sorcery", "{X}", """
        { "spell": {
            "targets": [{ "kind": "graveyardCard", "controller": "you", "filter": { "types": ["instant"], "maxManaValueX": true } }],
            "effects": [
                { "castFromGraveyard": {}, "card": "target", "free": true, "maxManaValue": "X" },
                { "if": { "xAtLeast": 10 }, "then": [{ "copySpell": "castThisWay", "count": 2 }] }
            ] } }
        """);

    /// <summary>Casts the rite with X set to <paramref name="x"/> and returns the controller's life and the zone of the instant.</summary>
    private static async Task<(int Life, Zone Zone)> CastRite(int x)
    {
        var tonic = Make("Test Tonic", "Instant", "{1}{U}", """{ "spell": { "effects": [{ "gainLife": 1 }] } }""");
        var s = new Scenario();
        var tonicId = PutInGraveyard(s, P0, tonic);
        var rite = s.InHand(P0, EchoRite());
        s.Lands(P0, x);
        s.Attacker.Number = (_, _) => x;
        s.Attacker.Choose = (_, request) => request.Options.Where(o => o.Id == tonicId).Select(o => o.Id).Take(request.Max).ToList(); // cast the instant
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == rite) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        return (s.Game.State.GetPlayer(P0).Life, s.Card(tonicId).Zone);
    }

    [Fact]
    public async Task WithXOfTenTheSpellAndItsTwoCopiesEachCastTheGraveyardInstant()
    {
        var (life, zone) = await CastRite(10);
        Assert.Equal(23, life); // the instant three times: 1 + 2 copies
        Assert.Equal(Zone.Exile, zone);
    }

    [Fact]
    public async Task WithXOfTwoTheInstantIsCastOnceAndNoCopiesAreMade()
    {
        var (life, zone) = await CastRite(2);
        Assert.Equal(21, life);
        Assert.Equal(Zone.Exile, zone);
    }

    // ------------------------------------------------------------------ madness: discarded, cast for its madness cost

    private static CardDefinition MadnessDraw() => Make("Test Madness Draw", "Sorcery", "{3}{R}",
        """{ "madness": "{R}", "spell": { "effects": [{ "draw": 1 }] } }""", "", null, null, "Madness");

    /// <summary>Discards the madness card with a spell of the controller's, answering the madness prompt with <paramref name="cast"/>.</summary>
    private static async Task<(Zone Zone, int Drawn, int Discarded)> DiscardToMadness(bool cast)
    {
        var s = new Scenario();
        var mindDump = s.InHand(P0, Make("Test Mind Dump", "Sorcery", "{R}", """{ "spell": { "effects": [{ "discard": 1 }] } }"""));
        var madness = s.InHand(P0, MadnessDraw());
        s.Lands(P0, 2);
        int beforeCast = 0, discardedThisTurn = -1;
        s.Attacker.Act = (_, legal) =>
        {
            if (legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == mindDump) is { } dump)
            {
                beforeCast = Draws(s);
                return dump;
            }
            // the first priority after the discard spell resolved: the count before cleanup resets it
            if (discardedThisTurn < 0 && s.Card(mindDump).Zone == Zone.Graveyard) discardedThisTurn = s.Game.State.GetPlayer(P0).CardsDiscardedThisTurn;
            return PassPriority.Instance;
        };
        s.Attacker.YesNo = (_, request) => cast;
        bool discarded = false; // the spell's discard takes the madness card; later discards take the last card
        s.Attacker.Discard = (view, count) =>
        {
            if (discarded) return view.Self.Hand.TakeLast(count).Select(c => c.Id).ToList();
            discarded = true;
            return new List<CardId> { madness };
        };
        await s.RunUntilTurn(2);
        return (s.Card(madness).Zone, Draws(s) - beforeCast, discardedThisTurn);
    }

    [Fact]
    public async Task DiscardedMadnessCardCanBeCastForItsMadnessCost()
    {
        var (zone, drawn, discarded) = await DiscardToMadness(cast: true);
        Assert.Equal(1, drawn); // cast for {R}, it draws
        Assert.Equal(Zone.Graveyard, zone);
        Assert.Equal(1, discarded); // the discard still counts
    }

    [Fact]
    public async Task DiscardedMadnessCardGoesToTheGraveyardWhenNotCast()
    {
        var (zone, drawn, discarded) = await DiscardToMadness(cast: false);
        Assert.Equal(0, drawn);
        Assert.Equal(Zone.Graveyard, zone);
        Assert.Equal(1, discarded);
    }

    // ------------------------------------------------------------------ cleave: another cost that can target any creature

    private static CardDefinition CleaveBolt() => Make("Test Cleave Bolt", "Instant", "{1}{R}", """
        { "cleave": "{3}",
          "spell": { "targets": [{ "kind": "creature", "filter": { "attacking": true } }], "effects": [{ "destroy": "target" }] },
          "cleaved": { "targets": ["creature"], "effects": [{ "destroy": "target" }] } }
        """);

    [Fact]
    public async Task WithoutCleaveTheSpellCannotTargetANonAttackingCreature()
    {
        var s = new Scenario();
        var target = s.Add(P1, Creature("Test Bystander", 2, 2));
        var bolt = s.InHand(P0, CleaveBolt());
        s.Lands(P0, 2);
        s.Attacker.YesNo = (_, _) => false; // decline the cleave cost
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bolt) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Battlefield, s.Card(target).Zone);
        Assert.Equal(Zone.Hand, s.Card(bolt).Zone); // no legal target, so it isn't cast
    }

    [Fact]
    public async Task CleavedSpellDestroysANonAttackingCreature()
    {
        var s = new Scenario();
        var target = s.Add(P1, Creature("Test Bystander", 2, 2));
        var bolt = s.InHand(P0, CleaveBolt());
        s.Lands(P0, 3); // the cleave cost {3} has no red
        s.Attacker.YesNo = (_, _) => true; // pay the cleave cost
        s.Attacker.Act = (_, legal) => legal.OfType<CastSpell>().FirstOrDefault(c => c.Card == bolt) as PlayerAction ?? PassPriority.Instance;
        await s.RunUntilTurn(2);
        Assert.Equal(Zone.Graveyard, s.Card(target).Zone);
        Assert.Equal(Zone.Graveyard, s.Card(bolt).Zone);
    }
}
