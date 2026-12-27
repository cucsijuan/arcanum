// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// A short text (a mana symbol's "2" or "G") drawn with its letters' ink centered in the control, both ways. A label
/// centers the font's whole line, which is as tall as its tallest symbol fallback, so small text sits off center.
/// </summary>
public partial class InkCenteredText : Control
{
    private string _text = "";

    public string Text { get => _text; set { _text = value ?? ""; QueueRedraw(); } }
    public int FontSize { get; set; } = 12;
    public Color Color { get; set; } = Colors.White;

    public override void _Draw()
    {
        if (_text.Length == 0) return;
        var font = GetThemeFont("font");
        var rids = font.GetRids();
        if (rids.Count == 0) return;
        var server = TextServerManager.GetPrimaryInterface();
        var rid = rids[0];
        var size = new Vector2I(FontSize, 0);
        // The ink's top and bottom from each glyph's box (above the baseline is negative); the font's ascent and descent
        // for a character the font doesn't have.
        float top = 0, bottom = 0;
        bool any = false;
        foreach (var c in _text)
        {
            long glyph = server.FontGetGlyphIndex(rid, FontSize, c, 0);
            if (glyph == 0) continue;
            var offset = server.FontGetGlyphOffset(rid, size, glyph);
            var box = server.FontGetGlyphSize(rid, size, glyph);
            if (box.Y <= 0) continue;
            top = any ? Mathf.Min(top, offset.Y) : offset.Y;
            bottom = any ? Mathf.Max(bottom, offset.Y + box.Y) : offset.Y + box.Y;
            any = true;
        }
        if (!any)
        {
            top = -(float)server.FontGetAscent(rid, FontSize);
            bottom = (float)server.FontGetDescent(rid, FontSize);
        }
        float width = font.GetStringSize(_text, HorizontalAlignment.Left, -1, FontSize).X;
        var at = new Vector2((Size.X - width) / 2, (Size.Y - (top + bottom)) / 2);
        DrawString(font, at, _text, HorizontalAlignment.Left, -1, FontSize, Color);
    }
}
