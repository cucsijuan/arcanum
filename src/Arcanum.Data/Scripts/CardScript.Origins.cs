// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="OriginsEffect"/> (see "Sweeps, casting while resolving and naming" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "shuffleIntoLibraries": "everyone", "hand": true, "graveyard": true, "permanents": true, "drawThatMany": true },
    /// { "eachPutsFromHand": filter, "who": "everyone" },
    /// { "revealTopCastFree": 7, "of": "target", "filter": f, "casts": 1, "moreCastsIf": condition, "moreCasts": 2, "rest": "graveyard" },
    /// { "nameAndExile": "target", "nameFilter": f }. Null when the effect isn't one of these.
    /// </summary>
    private static Effect? ParseOriginsEffect(JsonElement e)
    {
        bool Flag(string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();
        Subject Who(string name, string fallback) => e.TryGetProperty(name, out var v) ? ParseSubject(v) : ParseSubject(fallback);

        if (e.TryGetProperty("shuffleIntoLibraries", out var sil))
            return new ShuffleIntoLibraries(ParseSubject(sil), Flag("hand"), Flag("graveyard"), Flag("permanents") || e.TryGetProperty("permanentFilter", out _))
            {
                DrawThatMany = Flag("drawThatMany"),
                PermanentFilter = e.TryGetProperty("permanentFilter", out var silf) ? ParseFilter(silf, ControllerFilter.Any) : null,
                RevealCreatureIfNontokenShuffled = Flag("revealCreatureIfNontokenShuffled"),
            };
        if (e.TryGetProperty("eachPutsFromHand", out var eph))
            return new EachPutsFromHand(Who("who", "everyone"), ParseFilter(eph, ControllerFilter.Any)) { Max = e.TryGetProperty("max", out var ephm) ? ephm.GetInt32() : 0 };
        if (e.TryGetProperty("revealTopCastFree", out var rtc))
            return new RevealTopCastFree(Who("of", "you"), rtc.ValueKind == JsonValueKind.Number ? rtc.GetInt32() : 0,
                e.TryGetProperty("filter", out var rtf) ? ParseFilter(rtf, ControllerFilter.Any) : ObjectFilter.Anything,
                e.TryGetProperty("casts", out var casts) ? casts.GetInt32() : 1)
            {
                MoreCastsIf = e.TryGetProperty("moreCastsIf", out var mci) ? ParseCondition(mci) : null,
                MoreCasts = e.TryGetProperty("moreCasts", out var mc) ? mc.GetInt32() : 0,
                CountFrom = rtc.ValueKind == JsonValueKind.Number ? null : ParseQuantity(rtc),
                RestToGraveyard = e.TryGetProperty("rest", out var rest) && rest.GetString() == "graveyard",
                ExileRestToBottom = Flag("exileRestToBottom"),
                Look = Flag("look"),
                OncePerTurn = Flag("oncePerTurn"),
            };
        // "Exile a card from an opponent's graveyard. Then search its owner's graveyard, hand, and library for any number of cards with
        // that name and exile them. That player shuffles, then draws a card for each card exiled from their hand this way."
        if (e.TryGetProperty("namesakesOfTargetGraveyardCard", out var ntg) && ntg.GetBoolean())
            return new NameThenExileFromAllZones(Subject.TargetAt(0), ObjectFilter.Anything)
            {
                FromTargetGraveyardCard = true,
                ExileTargetFirst = e.TryGetProperty("exileTargetFirst", out var etf) && etf.GetBoolean(),
                PlayOneWhileYouControl = e.TryGetProperty("playOneWhileYouControl", out var powc) && powc.GetBoolean(),
                All = e.TryGetProperty("all", out var nall) && nall.GetBoolean(),
            };
        // "That player reveals their hand. You choose a nonland card from it. Search that player's graveyard, hand, and library for all cards with the same name …"
        if (e.TryGetProperty("namesakesOfChosenFromHand", out var noch))
            return new NameThenExileFromAllZones(ParseSubject(noch), e.TryGetProperty("filter", out var nochf) ? ParseFilter(nochf, ControllerFilter.Any) : ObjectFilter.Anything) { FromRevealedHand = true, All = true };
        if (e.TryGetProperty("namesakesOfTargetSpell", out var nts) && nts.GetBoolean())
            return new NameThenExileFromAllZones(Subject.TargetAt(0), ObjectFilter.Anything) { FromTargetSpell = true, DrawForHandExiled = Flag("drawForHand") };
        if (e.TryGetProperty("namesakesOfExiled", out var nox)) return new NameThenExileFromAllZones(ParseSubject(nox), ObjectFilter.Anything) { FromExiled = true };
        if (e.TryGetProperty("exileTargetThenNamesakes", out var etn) && etn.GetBoolean())
            return new NameThenExileFromAllZones(Subject.TargetAt(0), ObjectFilter.Anything) { FromTargetPermanent = true };
        if (e.TryGetProperty("exileFromOpponentsGraveyardThenNamesakes", out var efo) && efo.GetBoolean())
            return new NameThenExileFromAllZones(Subject.Self, ObjectFilter.Anything) { FromOpponentsGraveyardCard = true }; // the searched player is the exiled card's owner
        // { "atNextCombatThisTurn": subject, "effects": [...], "text": "..." }: "at the beginning of the next combat this turn, …" about that object.
        if (e.TryGetProperty("atNextCombatThisTurn", out var anc))
            return new AtNextCombatThisTurn(anc.ValueKind == JsonValueKind.True ? null : ParseSubject(anc), new TriggeredAbility
            {
                Trigger = TriggerEvent.NextUpkeep, Effects = EffectList(e.GetProperty("effects")),
                Targets = e.TryGetProperty("targets", out var anctg) ? anctg.EnumerateArray().Select(ParseTarget).ToList() : Array.Empty<TargetSpec>(),
                TargetRule = e.TryGetProperty("targetRule", out var anctr) ? Enum.Parse<TargetRule>(anctr.GetString()!, ignoreCase: true) : TargetRule.None,
                Text = e.TryGetProperty("text", out var anct) ? anct.GetString() ?? "" : "",
            })
            {
                AnyTurn = Bool(e, "anyTurn"), // "at the beginning of the next combat", with "aboutAll" for "those cards"
                AboutAll = e.TryGetProperty("aboutAll", out var ancall) ? ParseSubject(ancall) : null,
            };
        // { "atEndOfCombat": true, "effects": [...], "text": "..." }: "at end of combat, …" (a delayed ability).
        if (e.TryGetProperty("atEndOfCombat", out var aeoc) && aeoc.ValueKind == JsonValueKind.True)
            return new AtEndOfCombatDelayed(new TriggeredAbility
            {
                Trigger = TriggerEvent.NextUpkeep, Effects = EffectList(e.GetProperty("effects")),
                Text = e.TryGetProperty("text", out var aeoct) ? aeoct.GetString() ?? "" : "",
            })
            {
                About = e.TryGetProperty("about", out var aeoca) ? ParseSubject(aeoca) : null,
                AboutAll = e.TryGetProperty("aboutAll", out var aeocl) ? ParseSubject(aeocl) : null,
                ThisTurn = e.TryGetProperty("thisTurn", out var aeocn) && aeocn.GetBoolean(),
            };
        if (e.TryGetProperty("nameAndExile", out var nae))
            return new NameThenExileFromAllZones(ParseSubject(nae),
                e.TryGetProperty("nameFilter", out var nf) ? ParseFilter(nf, ControllerFilter.Any) : ObjectFilter.Anything)
                { MaxCount = e.TryGetProperty("upTo", out var nau) ? nau.GetInt32() : null, DrawForHandExiled = Flag("drawForHand"),
                    All = Flag("all"), DamagePerRevealed = e.TryGetProperty("damagePerRevealed", out var nad) ? nad.GetInt32() : 0 };
        return null;
    }
}
