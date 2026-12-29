// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for the effects in <see cref="TidesEffect"/> (see "Tides" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseTidesEffect(JsonElement e)
    {
        if (e.TryGetProperty("ownerCantCastSameName", out var occs)) return new OwnerCantCastSameName(ParseSubject(occs));
        if (e.TryGetProperty("revealYourHand", out _)) return new RevealYourHand();
        return null;
    }
}
