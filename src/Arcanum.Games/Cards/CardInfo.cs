// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

/// <summary>
/// What every game knows about a card, whatever its rules: what it is called, where it was printed and where it may be
/// played. Each game extends it with its own facts (costs, types, text, numbers).
/// </summary>
public abstract record CardInfo
{
    /// <summary>What tells the card from every other, the same in all its printings (the card source's identifier).</summary>
    public abstract string RulesId { get; }

    public required string Name { get; init; }

    /// <summary>Where the card may be played: "legal", "restricted" or "banned" by format key.</summary>
    public IReadOnlyDictionary<string, string> Legalities { get; init; } = new Dictionary<string, string>();

    public bool IsToken { get; init; }

    /// <summary>Tokens this card creates, for picking the exact token image.</summary>
    public IReadOnlyList<RelatedToken> RelatedTokens { get; init; } = Array.Empty<RelatedToken>();

    /// <summary>The card source's default printing (its image is shown when no printing is chosen).</summary>
    public string? DefaultPrintingId { get; init; }

    /// <summary>Every paper printing of the card, oldest first (empty when the module has no printings source).</summary>
    public IReadOnlyList<Printing> Printings { get; init; } = Array.Empty<Printing>();

    /// <summary>The printing shown when none is chosen (the card source's default), if it is one of the card's printings.</summary>
    public Printing? DefaultPrinting => Printings.FirstOrDefault(p => p.Id == DefaultPrintingId);

    /// <summary>The printing with this set code and collector number, if the card has one.</summary>
    public Printing? FindPrinting(string set, string? collectorNumber = null) =>
        Printings.FirstOrDefault(p => p.Set.Equals(set, StringComparison.OrdinalIgnoreCase)
                                      && (collectorNumber is null || p.CollectorNumber.Equals(collectorNumber, StringComparison.OrdinalIgnoreCase)));
}
