// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.CardData;

/// <summary>One face of a card with several (split, transforming, adventure...).</summary>
/// <param name="Colors">The face's colors (from its mana cost, or its color indicator on a back face without one); empty when the source doesn't say.</param>
public sealed record CardFaceRecord(string Name, string ManaCost, string TypeLine, string OracleText, string? Power, string? Toughness)
{
    public string? Loyalty { get; init; }
    public IReadOnlyList<string> Colors { get; init; } = Array.Empty<string>();
}

/// <summary>
/// The classic game's raw card data (what it adds to <see cref="CardInfo"/>) as imported from a module's card source, before it becomes an engine
/// <see cref="Engine.Cards.CardDefinition"/>. Stored locally in a compact form so startup doesn't re-import.
/// </summary>
public sealed record CardRecord : CardInfo
{
    public override string RulesId => OracleId;
    public required string OracleId { get; init; }
    public required string Layout { get; init; }
    public string ManaCost { get; init; } = "";
    public string TypeLine { get; init; } = "";
    public string OracleText { get; init; } = "";
    public string? Power { get; init; }
    public string? Toughness { get; init; }
    public string? Loyalty { get; init; }
    public IReadOnlyList<string> Colors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ColorIdentity { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ProducedMana { get; init; } = Array.Empty<string>();
    public IReadOnlyList<CardFaceRecord> Faces { get; init; } = Array.Empty<CardFaceRecord>();

    /// <summary>On the reserved list (never reprinted).</summary>
    public bool Reserved { get; init; }

    /// <summary>On the Commander format's list of cards that change games the most.</summary>
    public bool GameChanger { get; init; }
}
