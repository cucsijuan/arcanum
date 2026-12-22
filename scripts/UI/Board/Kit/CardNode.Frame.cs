// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// The text frame drawn while a card's picture loads or when there is none (offline): laid out like a printed card, in
/// the card's color, with a light title bar (name and cost), an empty art window, a light type bar, the rules text
/// in a gray box and its numbers in the bottom-right corner. Dark text on light boxes, so it reads on
/// every frame color; sizes follow the card's width, and the rules text shrinks until it fits its box.
/// </summary>
public partial class CardNode
{
    /// <summary>The width the frame's sizes are designed for (the large preview); smaller cards scale down.</summary>
    private const float FrameDesignWidth = 375;

    private static readonly Color FrameInk = new("16171a");
    private static readonly Color FrameBar = new("ecebe6");
    private static readonly Color FrameTextBox = new("d3d4d8");
    private static readonly Color FrameEdge = new("0b0b0d");

    private readonly Panel _fallback = new();
    private readonly Panel _titleBar = new();
    private readonly FrameLine _titleName = new();
    private readonly HBoxContainer _titleCost = new();
    private readonly Panel _artWindow = new();
    private readonly Panel _typeBar = new();
    private readonly FrameLine _typeLine = new();
    private readonly Panel _textBox = new();
    private readonly Label _rulesText = new();
    private readonly Panel _statBox = new();
    private readonly FrameLine _statLabel = new() { Centered = true };

    /// <summary>The cost drawn in the title bar (when the card doesn't show its cost above itself), and its symbols as text to compare it.</summary>
    private IReadOnlyList<CostPip> _framePips = Array.Empty<CostPip>();
    private string _frameCost = "";

    private void BuildFrame()
    {
        _fallback.MouseFilter = MouseFilterEnum.Ignore;
        _fallback.ClipContents = true; // small cards: text never spills outside the card
        _fallback.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var part in new Control[] { _titleBar, _artWindow, _typeBar, _textBox, _statBox }) Add(_fallback, part);
        Add(_titleBar, _titleName);
        Add(_titleBar, _titleCost);
        Add(_typeBar, _typeLine);
        Add(_textBox, _rulesText);
        Add(_statBox, _statLabel);
        _rulesText.AddThemeColorOverride("font_color", FrameInk);
        _rulesText.ClipText = true;
        _rulesText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _titleCost.AddThemeConstantOverride("separation", 2);
        _titleCost.Alignment = BoxContainer.AlignmentMode.End;
        AddChild(_fallback);

        static void Add(Control parent, Control child)
        {
            child.MouseFilter = MouseFilterEnum.Ignore;
            parent.AddChild(child);
        }
    }

    /// <summary>Fills the frame with the card's name, cost, type line, rules text and numbers.</summary>
    private void FillFrame(CardFace face, bool costShownAbove)
    {
        var frame = face.Text.Frame;
        _fallback.AddThemeStyleboxOverride("panel", BoardStyle.Box(frame, 6, FrameEdge, 2));
        _artWindow.AddThemeStyleboxOverride("panel", BoardStyle.Box(frame.Darkened(0.45f), 2, FrameEdge, 1));
        _titleBar.AddThemeStyleboxOverride("panel", BoardStyle.Box(FrameBar, 4, FrameEdge, 1));
        _typeBar.AddThemeStyleboxOverride("panel", BoardStyle.Box(FrameBar, 4, FrameEdge, 1));
        _textBox.AddThemeStyleboxOverride("panel", BoardStyle.Box(FrameTextBox, 3, FrameEdge, 1));
        _statBox.AddThemeStyleboxOverride("panel", BoardStyle.Box(FrameBar, 4, FrameEdge, 1));

        _titleName.Text = face.Name ?? "";
        _framePips = costShownAbove ? Array.Empty<CostPip>() : face.Cost;
        _frameCost = string.Join(" ", _framePips.Select(p => p.Symbol));
        _typeLine.Text = face.Text.TypeLine;
        _rulesText.Text = face.Text.Rules;
        _statLabel.Text = face.Text.Stat;
        _statBox.Visible = _statLabel.Text.Length > 0;
        _frameCostBuilt = null;
        LayoutFrame();
    }

    /// <summary>What the frame was last laid out for: cards resized by a layout animation don't measure their text every frame for nothing.</summary>
    private (Vector2, string, string, string, bool)? _laidOut;

    private string? _frameCostBuilt;
    private float _frameCostSize;

    /// <summary>Places the frame's boxes for the card's current size and fits the rules text in its box.</summary>
    private void LayoutFrame()
    {
        if (Face is null || Size.X < 1 || Size.Y < 1) return;
        if (_laidOut == (Size, _rulesText.Text, _titleName.Text, _frameCost, _statBox.Visible)) return;
        _laidOut = (Size, _rulesText.Text, _titleName.Text, _frameCost, _statBox.Visible);
        float w = Size.X, h = Size.Y, s = w / FrameDesignWidth;
        float pad = Mathf.Max(3, 13 * s), gap = Mathf.Max(2, 7 * s), inner = Mathf.Max(3, 9 * s);
        int titleSize = (int)Mathf.Max(9, 22 * s), typeSize = (int)Mathf.Max(8, 18 * s), statSize = (int)Mathf.Max(9, 21 * s);
        float barW = w - 2 * pad;

        // Title bar: the name, then the cost at the right.
        float titleH = Mathf.Round(titleSize * 1.55f);
        Place(_titleBar, pad, pad, barW, titleH);
        float pip = Mathf.Round(titleSize * 0.95f);
        if (_frameCostBuilt != _frameCost || _frameCostSize != pip)
        {
            foreach (var child in _titleCost.GetChildren())
            {
                _titleCost.RemoveChild(child); // at once: the row's width is only the new pips'
                child.QueueFree();
            }
            foreach (var symbol in _framePips) _titleCost.AddChild(BoardStyle.MakePip(symbol, pip, (int)Mathf.Max(7, pip * 0.62f)));
            _frameCostBuilt = _frameCost;
            _frameCostSize = pip;
        }
        int pips = _framePips.Count;
        float costW = pips == 0 ? 0 : pips * pip + (pips - 1) * 2;
        Place(_titleCost, barW - inner - costW, (titleH - pip) / 2, costW, pip);
        _titleName.FontSize = titleSize;
        Place(_titleName, inner, 0, Mathf.Max(0, barW - 2 * inner - costW - (costW > 0 ? inner / 2 : 0)), titleH);

        // Bottom up: the numbers straddle the text box's lower edge, as on a printed card.
        float statH = _statBox.Visible ? Mathf.Round(statSize * 1.5f) : 0, statW = _statBox.Visible ? Mathf.Max(statH * 1.9f, w * 0.24f) : 0;
        float textBottom = h - pad - (statH > 0 ? statH * 0.45f : 0);
        float typeH = Mathf.Round(typeSize * 1.55f);
        _typeLine.FontSize = typeSize;

        // The rules text takes the room it needs at its normal size; the art window gets what's left, and once that is
        // gone the text gets smaller until it fits.
        float top = pad + titleH + gap;
        float maxText = textBottom - (top + typeH + 2 * gap); // the text box's height with no art window
        float textW = barW - 2 * inner;
        int normal = (int)Mathf.Max(7, 19 * s), smallest = (int)Mathf.Max(6, 9 * s);
        float artMin = Mathf.Round(h * 0.06f), artMax = Mathf.Round(h * 0.40f);
        // The text's box holds its margins and, at the bottom, the part of the numbers' box that overlaps it.
        float reserve = (statH > 0 ? statH * 0.55f : 0) + 2; // and a little for the boxes' rounding to whole pixels
        int size = normal;
        float need = TextHeight(_rulesText.Text, size, textW) + 2 * inner + reserve;
        while (need > maxText - artMin && size > smallest)
        {
            size--;
            need = TextHeight(_rulesText.Text, size, textW) + 2 * inner + reserve;
        }
        float art = Mathf.Clamp(maxText - need, artMin, artMax);
        if (_rulesText.Text.Length == 0) art = artMax;
        Place(_artWindow, pad + inner, top, barW - 2 * inner, art);
        float typeY = top + art + gap;
        Place(_typeBar, pad, typeY, barW, typeH);
        Place(_typeLine, inner, 0, barW - 2 * inner, typeH);
        float textY = typeY + typeH + gap;
        Place(_textBox, pad + inner * 0.5f, textY, barW - inner, Mathf.Max(0, textBottom - textY));
        _rulesText.AddThemeFontSizeOverride("font_size", size);
        Place(_rulesText, inner * 0.5f, inner, textW, Mathf.Max(0, textBottom - textY - 2 * inner - reserve));
        _textBox.Visible = _rulesText.Text.Length > 0 || h > 200;

        _statLabel.FontSize = statSize;
        _statLabel.Bold = true;
        Place(_statBox, w - pad - statW, h - pad - statH, statW, statH);
        Place(_statLabel, 0, 0, statW, statH);
    }

    private static void Place(Control control, float x, float y, float width, float height)
    {
        control.Position = new Vector2(Mathf.Round(x), Mathf.Round(y));
        control.Size = new Vector2(Mathf.Round(width), Mathf.Round(height));
    }

    /// <summary>The height of the rules text at a size and width, as its label sets it (lines and line spacing).</summary>
    private float TextHeight(string text, int size, float width)
    {
        if (text.Length == 0 || width <= 0) return 0;
        _rulesText.AddThemeFontSizeOverride("font_size", size);
        _rulesText.Size = new Vector2(width, _rulesText.Size.Y);
        int lines = _rulesText.GetLineCount();
        // The spacing TextLines gives every label (worked out here too: it may not have seen the new size yet).
        int spacing = Mathf.RoundToInt(TextLines.LineHeight * size - _rulesText.GetThemeFont("font").GetHeight(size));
        return lines * _rulesText.GetLineHeight() + (lines - 1) * spacing;
    }

    /// <summary>
    /// One line of the frame (name, type line, numbers): its letters centered in the bar's height by the font's own
    /// ascent and descent (a label's line is as tall as the font's tallest symbol fallback, which sets the text low),
    /// cut with "…" when too long.
    /// </summary>
    private sealed partial class FrameLine : Control
    {
        private string _text = "";
        private int _fontSize = 12;

        public string Text { get => _text; set { if (_text == value) return; _text = value ?? ""; QueueRedraw(); } }
        public int FontSize { get => _fontSize; set { if (_fontSize == value) return; _fontSize = value; QueueRedraw(); } }
        public bool Centered { get; init; }
        public bool Bold { get; set; }

        public override void _Draw()
        {
            if (_text.Length == 0) return;
            var font = GetThemeFont("font");
            var fonts = font.GetRids();
            if (fonts.Count == 0) return;
            var server = TextServerManager.GetPrimaryInterface();
            float ascent = (float)server.FontGetAscent(fonts[0], _fontSize), descent = (float)server.FontGetDescent(fonts[0], _fontSize);
            string shown = _text;
            float Width(string t) => font.GetStringSize(t, HorizontalAlignment.Left, -1, _fontSize).X;
            if (Width(shown) > Size.X)
            {
                while (shown.Length > 1 && Width(shown.TrimEnd() + "…") > Size.X) shown = shown[..^1];
                shown = shown.TrimEnd() + "…";
            }
            float x = Centered ? (Size.X - Width(shown)) / 2 : 0;
            var at = new Vector2(Mathf.Round(x), Mathf.Round((Size.Y + ascent - descent) / 2));
            if (Bold) DrawStringOutline(font, at, shown, HorizontalAlignment.Left, -1, _fontSize, 1, FrameInk);
            DrawString(font, at, shown, HorizontalAlignment.Left, -1, _fontSize, FrameInk);
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized && !_face.Visible) LayoutFrame();
    }
}
