// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Table;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>The cards a game describes (<see cref="TableCard"/>) as the board's pieces draw them.</summary>
public static class TableFaces
{
    private static readonly Color Edge = new("0b0b0d"), LifeInk = new("b9f5c8");

    public static CardFace Of(TableCard card) => Of(card, card.Id);

    /// <param name="id">What tells it apart on this board, for a hidden card that has no id of its own.</param>
    public static CardFace Of(TableCard card, int id) => !card.FaceUp ? new CardFace { Id = id, FaceUp = false, Marks = card.Marks } : new CardFace
    {
        Id = id,
        Name = card.Name,
        FaceUp = true,
        ImageKey = card.Picture,
        Foil = card.Foil,
        Cost = card.Cost.Select(c => new CostPip(c.Text, new Color(c.Background), new Color(c.Ink))).ToList(),
        Text = new CardText(new Color(card.Frame), card.TypeLine, card.Rules, card.Printed),
        Stat = card.Number is { } number ? Tag(number) : null,
        Counters = card.Counters,
        Marks = card.Marks,
        OtherFace = card.OtherFace is { } other ? Of(other, id) : null,
    };

    /// <summary>A number of a card: with a gold edge when it isn't the printed one.</summary>
    private static StatTag Tag(TableNumber number) => new(number.Kind == TableNumberKind.Life ? "♥ " + number.Text : number.Text, new Color(number.Kind switch
    {
        TableNumberKind.Attack => "a3302a",
        TableNumberKind.Defense => "46505e",
        TableNumberKind.Life => "8c2f45",
        _ => "3a3b40",
    }), number.Changed ? BoardStyle.ActiveBorder : Edge, number.Changed ? 2 : 1,
        number.Life.Length > 0 ? " / " + number.Life : "", LifeInk);
}
