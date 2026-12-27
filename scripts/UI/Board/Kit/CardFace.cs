// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// What a card looks like on the screen, whatever game it belongs to: each game makes it from its own card, and the
/// board's pieces (<see cref="CardNode"/>, piles, viewers, announcements) only know this.
/// </summary>
public sealed record CardFace
{
    /// <summary>Tells the card apart from the others on the board.</summary>
    public required int Id { get; init; }

    /// <summary>The card's name; null when this screen doesn't know the card.</summary>
    public string? Name { get; init; }

    /// <summary>Its face is seen; otherwise the card back is drawn.</summary>
    public required bool FaceUp { get; init; }

    /// <summary>The picture's key (<see cref="Arcanum.Client.CardImageCache"/>); null for a card without one: the text frame stays.</summary>
    public string? ImageKey { get; init; }

    /// <summary>Its picture is read from the other end.</summary>
    public bool UpsideDown { get; init; }

    /// <summary>A shiny copy: its picture shines under the pointer.</summary>
    public bool Foil { get; init; }

    /// <summary>Special printings the picture is drawn with ("surge", "etched" or a special foil treatment: "ripple", "galaxy", ...).</summary>
    public IReadOnlyCollection<string> Finishes { get; init; } = Array.Empty<string>();

    /// <summary>What it costs, as round symbols.</summary>
    public IReadOnlyList<CostPip> Cost { get; init; } = Array.Empty<CostPip>();

    /// <summary>What the text frame says while there is no picture.</summary>
    public CardText Text { get; init; } = new(new Color("6d6f75"));

    /// <summary>The tag of the bottom-right corner: the card's current numbers in play.</summary>
    public StatTag? Stat { get; init; }

    /// <summary>A second tag beside <see cref="Stat"/> (how far along the card is).</summary>
    public string? Progress { get; init; }

    /// <summary>The counters on it, one line each (top-right corner).</summary>
    public IReadOnlyList<string> Counters { get; init; } = Array.Empty<string>();

    /// <summary>Short status marks (bottom-left corner).</summary>
    public IReadOnlyList<string> Marks { get; init; } = Array.Empty<string>();

    /// <summary>The other face of a two-faced card, shown beside a large preview.</summary>
    public CardFace? OtherFace { get; init; }

    /// <summary>The game's own card this was made from, for the game's board.</summary>
    public object? Card { get; init; }
}

/// <summary>A round symbol of a cost.</summary>
public readonly record struct CostPip(string Symbol, Color Background, Color Ink);

/// <param name="Frame">The frame's color.</param>
/// <param name="Stat">The numbers printed in the bottom-right corner (none: "").</param>
public sealed record CardText(Color Frame, string TypeLine = "", string Rules = "", string Stat = "");

/// <param name="Second">Drawn after <paramref name="Text"/> in its own color.</param>
public sealed record StatTag(string Text, Color Background, Color Border, int BorderWidth = 1, string Second = "", Color? SecondColor = null);
