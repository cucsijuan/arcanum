// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Cards;

public sealed record DeckLine(CardListing Card, int Count);

/// <summary>The deck a game's statistics count.</summary>
/// <param name="Played">Every card the deck plays with.</param>
/// <param name="Drawn">Those among them that are drawn (not the ones that start in play or beside it).</param>
/// <param name="First">Counting as the player who takes the first turn.</param>
public sealed record DeckCount(IReadOnlyList<DeckLine> Played, IReadOnlyList<DeckLine> Drawn, bool First);

/// <summary>A deck in a small chart and a line under it.</summary>
/// <param name="Columns">Drawn small: only their total, key and tip show.</param>
public sealed record DeckGlance(IReadOnlyList<ChartColumn> Columns, string Note);

/// <summary>A panel of a deck's statistics.</summary>
public abstract record DeckPanel(string Title)
{
    /// <summary>A few words beside the title.</summary>
    public string? Note { get; init; }

    /// <summary>The note is the panel's result, shown as such.</summary>
    public bool NoteStands { get; init; }

    /// <summary>A line under the panel's content.</summary>
    public string? Footnote { get; init; }

    /// <summary>What it says when there is nothing to count.</summary>
    public string? Empty { get; init; }
}

/// <summary>One part of a column, in a color ("rrggbb").</summary>
public sealed record ColumnPart(string Color, double Amount);

/// <param name="Parts">From the top down.</param>
public sealed record ChartColumn(string Value, IReadOnlyList<ColumnPart> Parts, string Key, string Tip);

/// <summary>A column chart; the tallest column fills it.</summary>
public sealed record ColumnsPanel(string Title, IReadOnlyList<ChartColumn> Columns) : DeckPanel(Title)
{
    /// <summary>The colors used, explained under the chart.</summary>
    public IReadOnlyList<CardColor> Legend { get; init; } = Array.Empty<CardColor>();

    /// <summary>Even the smallest amounts show a trace.</summary>
    public bool Traces { get; init; }
}

public sealed record AmountPair(string Name, string Detail, string Color, double Above, double Below);

/// <summary>Two bars for each item, one over the other (what is asked for, what there is).</summary>
public sealed record PairsPanel(string Title, IReadOnlyList<AmountPair> Items) : DeckPanel(Title);

/// <param name="Id">What a screen finds the row by, to put its own numbers beside it.</param>
public sealed record BarRow(string Id, string Name, string Value, double Amount);

/// <summary>A bar for each row.</summary>
public sealed record BarsPanel(string Title, IReadOnlyList<BarRow> Rows) : DeckPanel(Title)
{
    /// <summary>What a full bar is worth (null: the largest amount).</summary>
    public double? Full { get; init; }

    /// <summary>The numbers depend on who takes the first turn: the panel lets the player choose.</summary>
    public bool AsksWhoIsFirst { get; init; }

    /// <summary>The rows are chances, not counts.</summary>
    public bool Chances { get; init; }
}
