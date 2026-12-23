// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>A token a card can create, as listed by the card source (with the token's own printing id).</summary>
public sealed record RelatedToken(string Name, string Id, string TypeLine = "");

/// <summary>
/// One printing of a card in a set: where it was printed and which picture it has. Rules text is the same in every
/// printing; only the set, number, rarity and art change.
/// </summary>
/// <param name="Set">Set code, lower case ("abc").</param>
/// <param name="Id">The printing's identifier in the card source (used for its exact image).</param>
/// <param name="Booster">Whether this printing can be found in the set's boosters.</param>
/// <param name="Tokens">Tokens of this printing (the ones printed alongside it), for their exact images.</param>
/// <param name="Foil">Whether this printing was also made in foil (a deck may then ask for foil copies of it).</param>
public sealed record Printing(
    string Set, string SetName, string CollectorNumber, string Rarity, string Id, string Released, string SetType, bool Booster,
    IReadOnlyList<RelatedToken> Tokens, bool Foil = false)
{
    /// <summary>Made only in foil (collector booster treatments, surge foils): every copy of it is a foil.</summary>
    public bool FoilOnly { get; init; }

    /// <summary>Its foils are fracture foils (a foil treatment with a shattered pattern): every foil copy shows it.</summary>
    public bool Fracture { get; init; }

    /// <summary>Its foils are ripple foils (a foil treatment whose rings spread like ripples on water): every foil copy shows it.</summary>
    public bool Ripple => PromoTypes.Contains("ripplefoil");

    /// <summary>Its foils are galaxy foils (a foil treatment with round lights and star dust in it): every foil copy shows it.</summary>
    public bool Galaxy => PromoTypes.Contains("galaxyfoil");

    /// <summary>The artwork's identifier in the card source (the same picture across printings), when it has one.</summary>
    public string? Illustration { get; init; }

    /// <summary>What a copy sold for when the card data was downloaded (null: not listed): Cardmarket in euros, TCGplayer in dollars.</summary>
    public PrintingPrices Prices { get; init; } = PrintingPrices.None;

    /// <summary>Made in etched foil.</summary>
    public bool Etched { get; init; }

    /// <summary>Made in glossy finish.</summary>
    public bool Glossy { get; init; }

    /// <summary>Full-art card: the art covers the text box.</summary>
    public bool FullArt { get; init; }

    /// <summary>Printed without rules text.</summary>
    public bool Textless { get; init; }

    /// <summary>The card source has a high-resolution scan of it.</summary>
    public bool HighRes { get; init; }

    /// <summary>Border color ("black", "white", "borderless", "silver", "gold").</summary>
    public string Border { get; init; } = "";

    /// <summary>Frame edition ("1993", "1997", "2003", "2015", "future").</summary>
    public string Frame { get; init; } = "";

    /// <summary>Frame effects ("showcase", "extendedart", "colorshifted", "inverted", ...).</summary>
    public IReadOnlyList<string> FrameEffects { get; init; } = Array.Empty<string>();

    /// <summary>The name printed on it when it differs from the card's (another language's, a world's own).</summary>
    public string? PrintedName { get; init; }

    /// <summary>The other name it is printed with beside the card's own (a crossover printing).</summary>
    public string? FlavorName { get; init; }

    /// <summary>Promo kinds ("prerelease", "datestamped", "buyabox", "boosterfun", "serialized", ...).</summary>
    public IReadOnlyList<string> PromoTypes { get; init; } = Array.Empty<string>();
}

/// <summary>Market prices of one printing (null: not listed).</summary>
public sealed record PrintingPrices(double? Eur, double? EurFoil, double? Usd, double? UsdFoil)
{
    public static readonly PrintingPrices None = new(null, null, null, null);

    /// <summary>The euro price of a copy: foil or not when known, else the cheaper one listed.</summary>
    public double? EurFor(bool? foil) => foil switch { true => EurFoil, false => Eur, _ => Min(Eur, EurFoil) };

    /// <summary>The dollar price of a copy: foil or not when known, else the cheaper one listed.</summary>
    public double? UsdFor(bool? foil) => foil switch { true => UsdFoil, false => Usd, _ => Min(Usd, UsdFoil) };

    private static double? Min(double? a, double? b) => a is { } x && b is { } y ? Math.Min(x, y) : a ?? b;
}

/// <summary>A set as seen through its printings.</summary>
public sealed record SetInfo(string Code, string Name, string Released, string Type, int CardCount);
