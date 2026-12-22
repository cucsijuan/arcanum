// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Example;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Example;

/// <summary>The example game's cards as the board's pieces draw them. They have no pictures: the text frame is their face.</summary>
public static class LanternFaces
{
    private static readonly StatTag PowerTag = new("", new Color("b4482f"), new Color("0b0b0d"));

    public static CardFace Of(CardSeen seen, bool inPlay = false, bool tired = false)
    {
        var card = LanternCards.Get(seen.Name);
        return new CardFace
        {
            Id = seen.Id,
            Name = card.Name,
            FaceUp = true,
            Cost = new[] { new CostPip($"{card.Cost}", new Color("e9c065"), new Color("1b1508")) },
            Text = new CardText(new Color(LanternGuide.ColorOf(card).Frame), card.Kind.ToString(),
                (card.Text.Length > 0 ? card.Text + "\n" : "") + $"Guard {card.Guard} · Fuel {card.Fuel}", card.Kind == LanternKind.Charm || inPlay ? "" : $"{card.Power}"),
            Stat = inPlay ? PowerTag with { Text = $"{card.Power}" } : null,
            Marks = tired ? new[] { Loc.T("Tired") } : Array.Empty<string>(),
        };
    }

    /// <summary>A card only its owner sees.</summary>
    public static CardFace Hidden(int id) => new() { Id = id, FaceUp = false };
}
