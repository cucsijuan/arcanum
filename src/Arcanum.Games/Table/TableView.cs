// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Games.Table;

/// <summary>
/// The table API: a game says what is on its table and the platform draws it, takes the clicks and gives back answers.
/// It only grows: something new is a property with a default that leaves the tables made before as they were, so a module
/// built for an older version goes on working. These records are filled by their properties, never by constructors.
/// </summary>
public static class TableApi
{
    /// <summary>Raised when something is added. A module built for a later one than the program's isn't loaded.</summary>
    public const int Version = 3;
}

/// <summary>What a seat sees of a match: everything its board shows. No sizes, places in pixels or colors of the board: those are the platform's.</summary>
public sealed record TableView
{
    /// <summary>1 is the first turn.</summary>
    public int Turn { get; init; }

    /// <summary>What the turn is called, when it isn't "Turn" and its number ("Round 3"). Since version 3.</summary>
    public string TurnName { get; init; } = "";

    /// <summary>The seat whose turn it is; -1: nobody's.</summary>
    public int Active { get; init; } = -1;

    /// <summary>The part of the turn, said after whose turn it is ("Action phase"); empty: only the turn is said.</summary>
    public string Moment { get; init; } = "";

    /// <summary>A line beside it: how the fight goes ("Power 4 · Defense 3 · 1 damage").</summary>
    public string Note { get; init; } = "";

    /// <summary>The players, by seat.</summary>
    public IReadOnlyList<TableSide> Sides { get; init; } = Array.Empty<TableSide>();

    /// <summary>What happens between the players, from left to right: attacks and what stands against them.</summary>
    public IReadOnlyList<TableGroup> Middle { get; init; } = Array.Empty<TableGroup>();

    /// <summary>Cards in play that are nobody's, or everybody's: they lie between the players. Since version 2.</summary>
    public IReadOnlyList<TableCard> Shared { get; init; } = Array.Empty<TableCard>();

    /// <summary>
    /// Places the players fight over, each a lane across the table with the cards of both at its sides, from top to bottom
    /// (three fit). A table with lanes is laid out around them: it has no <see cref="Middle"/> and no <see cref="Shared"/>,
    /// and the cards of <see cref="TablePlace.Front"/> are small ones beside the player's piles (four fit). Since version 3.
    /// </summary>
    public IReadOnlyList<TableLane> Lanes { get; init; } = Array.Empty<TableLane>();

    /// <summary>What waits to resolve; the last one is on top.</summary>
    public IReadOnlyList<TableItem> Stack { get; init; } = Array.Empty<TableItem>();

    public IReadOnlyList<TableArrow> Arrows { get; init; } = Array.Empty<TableArrow>();

    /// <summary>What this seat is asked; null: nothing.</summary>
    public TableAsk? Ask { get; init; }

    /// <summary>The seats that won, once it is over (none: a draw); null while it is being played.</summary>
    public IReadOnlyList<int>? Winners { get; init; }

    /// <summary>Why it ended ("Ana has no life left").</summary>
    public string Ending { get; init; } = "";
}

/// <summary>A place the players fight over. Since version 3.</summary>
public sealed record TableLane
{
    /// <summary>The place itself, as a card in the middle of the lane.</summary>
    public TableCard Card { get; init; } = new();

    public string Name { get; init; } = "";

    /// <summary>How it goes there, a line each ("Power: you 3, them 2").</summary>
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();

    /// <summary>The seat that has it now: it takes their color; -1: nobody.</summary>
    public int Holder { get; init; } = -1;

    /// <summary>Each seat's cards on it, in the order they got there: from the middle outwards.</summary>
    public IReadOnlyList<IReadOnlyList<TableCard>> Sides { get; init; } = Array.Empty<IReadOnlyList<TableCard>>();
}

/// <summary>One player's half of the table.</summary>
public sealed record TableSide
{
    public string Name { get; init; } = "";

    /// <summary>The number that matters most, written big (life).</summary>
    public string Score { get; init; } = "";

    /// <summary>What that number is.</summary>
    public string ScoreName { get; init; } = "";

    /// <summary>Other things they have, a line each ("2 resources").</summary>
    public IReadOnlyList<string> Counters { get; init; } = Array.Empty<string>();

    /// <summary>Where their cards are. Zones in the same place go one after the other in this order.</summary>
    public IReadOnlyList<TableZone> Zones { get; init; } = Array.Empty<TableZone>();
}

/// <summary>Where a zone is on the table. The platform knows where that is on each screen.</summary>
public enum TablePlace
{
    /// <summary>A pile beside the player's name, of which the top card is seen (four fit).</summary>
    Piles,

    /// <summary>The row of cards in play.</summary>
    Front,

    /// <summary>The hand. Without cards to show, their backs.</summary>
    Hand,

    /// <summary>Only a button with how many there are, while there are any; it opens them.</summary>
    Aside,
}

public sealed record TableZone
{
    /// <summary>Tells it from the player's other zones.</summary>
    public string Id { get; init; } = "";

    public TablePlace Place { get; init; }

    /// <summary>What a pile or a button is called ("Graveyard").</summary>
    public string Title { get; init; } = "";

    /// <summary>What it is called over its cards when it is opened ("Ana's graveyard"); empty: as <see cref="Title"/>.</summary>
    public string Heading { get; init; } = "";

    /// <summary>Its cards, as far as this seat may see them; the last one of a pile is on top. Empty with a <see cref="Count"/>: only how many there are is known.</summary>
    public IReadOnlyList<TableCard> Cards { get; init; } = Array.Empty<TableCard>();

    /// <summary>How many cards it has, when they aren't in <see cref="Cards"/>.</summary>
    public int Count { get; init; }

    /// <summary>Cards that look the same are one with how many they are (tokens).</summary>
    public bool Gathers { get; init; }
}

/// <summary>A card as it is drawn.</summary>
public sealed record TableCard
{
    /// <summary>A card that can't be told from others (a hidden one).</summary>
    public const int Unknown = -1;

    /// <summary>Tells it from every other card of the match; an answer names it by this. Zero or more, or <see cref="Unknown"/>.</summary>
    public int Id { get; init; } = Unknown;

    public string Name { get; init; } = "";

    /// <summary>Its face is seen; otherwise its back is.</summary>
    public bool FaceUp { get; init; } = true;

    /// <summary>The picture, as the module's picture sources name it ("id:" and a printing's id), or a file of the module ("file:" and its whole path); null: it has none, and the frame says what it is.</summary>
    public string? Picture { get; init; }

    /// <summary>A shiny copy.</summary>
    public bool Foil { get; init; }

    public IReadOnlyList<TableSymbol> Cost { get; init; } = Array.Empty<TableSymbol>();

    /// <summary>The color of the frame drawn without a picture (six hexadecimal digits).</summary>
    public string Frame { get; init; } = "6d6f75";

    public string TypeLine { get; init; } = "";

    /// <summary>What it says, for the frame and the large view.</summary>
    public string Rules { get; init; } = "";

    /// <summary>The number printed at its corner, for the frame.</summary>
    public string Printed { get; init; } = "";

    /// <summary>The number that counts now, over the card; null: none.</summary>
    public TableNumber? Number { get; init; }

    /// <summary>A few words over it ("Arsenal"); what it is worth for a question goes over this.</summary>
    public string Caption { get; init; } = "";

    /// <summary>What is on it, a line each ("steam ×2").</summary>
    public IReadOnlyList<string> Counters { get; init; } = Array.Empty<string>();

    /// <summary>Short words about how it is ("Tapped").</summary>
    public IReadOnlyList<string> Marks { get; init; } = Array.Empty<string>();

    /// <summary>It is attacking now.</summary>
    public bool Attacking { get; init; }

    /// <summary>Other ids that mean this card (the attack a weapon makes).</summary>
    public IReadOnlyList<int> AlsoIds { get; init; } = Array.Empty<int>();

    /// <summary>The other face of a card with two.</summary>
    public TableCard? OtherFace { get; init; }

    /// <summary>A card this seat may not see.</summary>
    public static TableCard Hidden { get; } = new() { FaceUp = false };
}

/// <summary>A round symbol of a cost; the colors are six hexadecimal digits.</summary>
public sealed record TableSymbol
{
    public string Text { get; init; } = "";
    public string Background { get; init; } = "e9c065";
    public string Ink { get; init; } = "1b1508";
}

/// <summary>What a number is, which decides how it is drawn.</summary>
public enum TableNumberKind { Plain, Attack, Defense, Life }

public sealed record TableNumber
{
    public string Text { get; init; } = "";
    public TableNumberKind Kind { get; init; }

    /// <summary>The life that goes after an attack, in a color of its own ("2" and then "3": 2 / 3); empty: none. Since version 3.</summary>
    public string Life { get; init; } = "";

    /// <summary>It isn't the printed one.</summary>
    public bool Changed { get; init; }
}

/// <summary>A card between the players and the ones that stand against it.</summary>
public sealed record TableGroup
{
    public TableCard Lead { get; init; } = new();

    /// <summary>Whose <see cref="Lead"/> is.</summary>
    public int Seat { get; init; }

    public IReadOnlyList<TableCard> Against { get; init; } = Array.Empty<TableCard>();

    /// <summary>What is happening now: it is bigger.</summary>
    public bool Active { get; init; }
}

/// <summary>Something that waits to resolve: a card, or words of one.</summary>
public sealed record TableItem
{
    public TableCard Card { get; init; } = new();

    /// <summary>The words of an ability; empty: the card itself.</summary>
    public string Text { get; init; } = "";

    /// <summary>Equal ones that follow each other are shown as one with how many they are.</summary>
    public bool Gathers { get; init; }
}

/// <summary>A card, by its id, or a player, by their seat. With both it is the card or, when that isn't in sight, the player.</summary>
public readonly record struct TableSpot(int Card, int Seat)
{
    public static TableSpot Of(int card) => new(card, -1);
    public static TableSpot Player(int seat) => new(TableCard.Unknown, seat);
}

public enum TableArrowKind { Attack, Target }

public sealed record TableArrow
{
    public TableSpot From { get; init; }
    public TableSpot To { get; init; }
    public TableArrowKind Kind { get; init; }
}
