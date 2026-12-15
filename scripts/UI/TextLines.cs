// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI;

/// <summary>
/// Normal line spacing for every label in the game (a rich text sets its lines by the font's own height already). A font's line is as tall as the tallest of it and its symbol
/// fallbacks (the math symbols' font is very tall), which spreads a label's lines far apart: each label's lines are set
/// <see cref="LineHeight"/> times its font size apart instead, again whenever its font or size changes. A label whose
/// screen sets its own line spacing keeps it.
/// </summary>
public partial class TextLines : Node
{
    /// <summary>A line's height, in font sizes.</summary>
    public const float LineHeight = 1.35f;

    /// <summary>The line spacing this set on a label (so a later one set by its screen is told apart).</summary>
    private const string SetMeta = "text_lines_spacing";

    private const string WatchedMeta = "text_lines_watched";

    public override void _Ready()
    {
        var tree = GetTree();
        tree.NodeAdded += Added;
        Visit(tree.Root);
    }

    public override void _ExitTree() => GetTree().NodeAdded -= Added;

    private static void Visit(Node node)
    {
        Added(node);
        foreach (var child in node.GetChildren()) Visit(child);
    }

    private static void Added(Node node)
    {
        if (node is not Label label || label.HasMeta(WatchedMeta)) return;
        label.SetMeta(WatchedMeta, true);
        // A new font or size (a screen scaling its text) changes the theme.
        label.ThemeChanged += () => Fit(label);
        Fit(label);
    }

    private static void Fit(Label label)
    {
        if (!GodotObject.IsInstanceValid(label)) return;
        const string constant = "line_spacing";
        bool ours = label.HasMeta(SetMeta);
        if (label.HasThemeConstantOverride(constant)
            && (!ours || label.GetThemeConstant(constant) != label.GetMeta(SetMeta).AsInt32()))
        {
            // Its screen set its own.
            if (ours) label.RemoveMeta(SetMeta);
            return;
        }
        var font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        if (font is null || size <= 0) return;
        int spacing = Mathf.RoundToInt(LineHeight * size - font.GetHeight(size));
        if (ours && label.GetMeta(SetMeta).AsInt32() == spacing) return;
        label.SetMeta(SetMeta, spacing);
        label.AddThemeConstantOverride(constant, spacing);
    }
}
