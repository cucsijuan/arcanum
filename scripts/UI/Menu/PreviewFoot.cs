// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// A strip under a card shown large, as wide as the card, with facts about it (a tooltip would cover the card). A child
/// of the card's preview, so it moves, shows and hides with it.
/// </summary>
public partial class PreviewFoot : PanelContainer
{
    private const float Gap = 6;

    public PreviewFoot(StyleBox box)
    {
        AddThemeStyleboxOverride("panel", box);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    /// <summary>Puts <paramref name="facts"/> in the strip under <paramref name="preview"/> (null: no strip) and gives the height it adds below the card.</summary>
    public float Fill(Control preview, Control? facts)
    {
        foreach (var child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        Visible = facts is not null;
        if (facts is null) return 0;
        AddChild(facts);
        Position = new Vector2(0, preview.Size.Y + Gap);
        Size = new Vector2(preview.Size.X, GetCombinedMinimumSize().Y);
        return Gap + Size.Y;
    }
}
