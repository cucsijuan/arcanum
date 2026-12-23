// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="CursesEffect"/>.</summary>
public static partial class CardScriptParser
{
    /// <summary>
    /// { "shuffleSelfRevealNamed": "Card Name" }, { "gainActivatedAbilitiesOf": "triggered" }, { "youGainProtectionFromChosenColor": true },
    /// { "damagePlayerOrTheirPlaneswalker": 1, "who": "activePlayer" },
    /// { "wardYourSpellsAndCreaturesFromSpells": filter },
    /// { "mayCastThisTurnWhenYouDo": "target", "effects": [effects], "text": "When you cast it this turn, …" }. Null when the effect isn't
    /// one of these.
    /// </summary>
    private static Effect? ParseCursesEffect(JsonElement e)
    {
        if (e.TryGetProperty("shuffleSelfRevealNamed", out var named)) return new ShuffleSelfRevealNamed(named.GetString()!);
        if (e.TryGetProperty("gainActivatedAbilitiesOf", out var of)) return new GainActivatedAbilitiesOf(ParseSubject(of));
        if (e.TryGetProperty("damagePlayerOrTheirPlaneswalker", out var dpp)) return new DamagePlayerOrTheirPlaneswalker(ParseQuantity(dpp), ParseSubject(e.GetProperty("who")));
        if (e.TryGetProperty("wardYourSpellsAndCreaturesFromSpells", out var wards)) return new WardYourSpellsAndCreaturesFromSpells(ParseFilter(wards, ControllerFilter.Any));
        if (e.TryGetProperty("youGainProtectionFromChosenColor", out _)) return new YouGainProtectionFromChosenColor();
        if (e.TryGetProperty("mayCastThisTurnWhenYouDo", out var cast))
            return new MayCastThisTurnWhenYouDo(ParseSubject(cast), new TriggeredAbility { Trigger = TriggerEvent.Reflexive, Effects = Effects(e), Text = Text(e) });
        return null;
    }
}
