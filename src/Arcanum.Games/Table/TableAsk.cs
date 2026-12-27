// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Table;

/// <summary>
/// A question, as the panel shows it. An answer is a list of numbers, whose meaning is the game's: cards' ids, an option's
/// number, an amount. Everything here that can be pressed carries its answer.
/// </summary>
public sealed record TableAsk
{
    /// <summary>What it is about (a card's name, the part of the turn).</summary>
    public string Title { get; init; } = "";

    /// <summary>What is wanted. It is asked for again each time a card is picked, so it can say what the picks come to.</summary>
    public string Text { get; init; } = "";

    /// <summary>What waits on the stack, when the question is whether to answer it: it is said instead of the title and the text.</summary>
    public TableAbout? About { get; init; }

    /// <summary>The cards that can be used or picked.</summary>
    public IReadOnlyList<TableChoice> Cards { get; init; } = Array.Empty<TableChoice>();

    /// <summary>The lanes that can be chosen: clicking one answers. Since version 3.</summary>
    public IReadOnlyList<TableLaneChoice> Lanes { get; init; } = Array.Empty<TableLaneChoice>();

    /// <summary>How many cards are picked. When it is exactly one, clicking it answers; otherwise the picks are the answer of a button that has none of its own.</summary>
    public int Min { get; init; }
    public int Max { get; init; } = int.MaxValue;

    /// <summary>The order they are picked in matters: it is written over them.</summary>
    public bool Ordered { get; init; }

    /// <summary>The cards are only to be looked at.</summary>
    public bool Look { get; init; }

    /// <summary>With a controller the focus starts on the cards: the panel has nothing to press yet.</summary>
    public bool StartsOnCards { get; init; }

    /// <summary>Things to choose from that aren't cards, one under the other.</summary>
    public IReadOnlyList<TableOption> Options { get; init; } = Array.Empty<TableOption>();

    /// <summary>A long list to search in, the likeliest first.</summary>
    public IReadOnlyList<TableOption> Names { get; init; } = Array.Empty<TableOption>();

    /// <summary>An amount to set; the answer is the amount.</summary>
    public TableAmount? Amount { get; init; }

    public IReadOnlyList<TableButton> Buttons { get; init; } = Array.Empty<TableButton>();
}

/// <summary>A card a question offers.</summary>
public sealed record TableChoice
{
    public int Card { get; init; }

    /// <summary>The card, for one that may not be on the table: it is shown to choose from.</summary>
    public TableCard? Face { get; init; }

    /// <summary>What it is worth for the question, written over it ("Defense 3").</summary>
    public string Caption { get; init; } = "";

    /// <summary>What can be done with it, each an answer by itself. None: the card is picked.</summary>
    public IReadOnlyList<TableUse> Uses { get; init; } = Array.Empty<TableUse>();
}

/// <summary>A lane a question offers. Since version 3.</summary>
public sealed record TableLaneChoice
{
    /// <summary>Its place in <see cref="TableView.Lanes"/>.</summary>
    public int Lane { get; init; }

    public IReadOnlyList<int> Answer { get; init; } = Array.Empty<int>();
}

public sealed record TableUse
{
    /// <summary>An ability's words; empty: the card is played.</summary>
    public string Text { get; init; } = "";

    /// <summary>What it costs, said after the words ("cost 2"); empty: nothing.</summary>
    public string Cost { get; init; } = "";

    public IReadOnlyList<int> Answer { get; init; } = Array.Empty<int>();
}

public sealed record TableOption
{
    public string Text { get; init; } = "";
    public IReadOnlyList<int> Answer { get; init; } = Array.Empty<int>();
}

public sealed record TableAmount
{
    public int Min { get; init; }
    public int Max { get; init; }

    /// <summary>What it starts at; null: the most.</summary>
    public int? Start { get; init; }
}

public sealed record TableButton
{
    public string Text { get; init; } = "";

    /// <summary>What it answers; null: the cards picked.</summary>
    public IReadOnlyList<int>? Answer { get; init; }

    /// <summary>The usual answer: it stands out, and the space bar gives it.</summary>
    public bool Primary { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>What the player settled with it for the questions to come (a turn to pass in), as <see cref="ITable.Settled"/> takes it; null: nothing.</summary>
    public int? Settles { get; init; }
}

/// <summary>What waits on the stack, said by the question that lets it be answered.</summary>
public sealed record TableAbout
{
    public TableCard Card { get; init; } = new();

    /// <summary>Whose it is and what it is, in small.</summary>
    public string Origin { get; init; } = "";

    public string Text { get; init; } = "";

    /// <summary>What it is aimed at, after the text.</summary>
    public string Aim { get; init; } = "";

    /// <summary>Whether it can be answered.</summary>
    public string Hint { get; init; } = "";

    /// <summary>The hint is good news.</summary>
    public bool CanAnswer { get; init; }
}
