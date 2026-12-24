// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.UI;

/// <summary>Words about cards as the player reads them; the code keeps to the English ones, or to letters.</summary>
public static class CardWords
{
    /// <summary>A group of a deck's cards (<see cref="Arcanum.Data.Decks.DeckSummaries.GroupOrder"/>).</summary>
    public static string Group(string group) => Arcanum.Data.CardData.ClassicCardGuide.GroupName(group);

    /// <summary>A color by its letter (W, U, B, R, G; C colorless, M multicolor).</summary>
    public static string Color(string letter) => letter switch
    {
        "W" => Loc.T("White"), "U" => Loc.T("Blue"), "B" => Loc.T("Black"), "R" => Loc.T("Red"), "G" => Loc.T("Green"),
        "M" => Loc.T("Multicolor"), "C" => Loc.T("Colorless"), _ => letter,
    };

    /// <summary>A rarity by its English word ("mythic").</summary>
    public static string Rarity(string rarity) => Client.App.Game.Cards.Search.Rarities.FirstOrDefault(r => r.Id.Equals(rarity, StringComparison.OrdinalIgnoreCase))?.Name
        ?? rarity.ToLowerInvariant() switch
    {
        "basic" => Loc.C("rarity", "Basic"), "common" => Loc.T("Common"), "uncommon" => Loc.T("Uncommon"), "rare" => Loc.T("Rare"), "mythic" => Loc.T("Mythic"), "special" => Loc.T("Special"),
        "land" => Loc.T("Basic land"), { Length: > 0 } other => char.ToUpperInvariant(other[0]) + other[1..], _ => "",
    };
}
