// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI;

/// <summary>The kinds of control the rounded look styles.</summary>
public enum RoundKind
{
    /// <summary>A plain button: dark violet, thin gold line, a faint inner line.</summary>
    Button,
    /// <summary>The choice to make, or the chosen option of a switch: light violet, brighter gold.</summary>
    Primary,
    /// <summary>A small toggle (a number, a letter): one thin line and a faint inner one, tight corners.</summary>
    Small,
    /// <summary>A small toggle that is on.</summary>
    SmallOn,
    /// <summary>An option of a switch that isn't chosen: only its text, on the switch's dark strip.</summary>
    Flat,
    /// <summary>
    /// The chosen option of a switch or the chosen row of a list: the highlight fill alone, no lines. It shows a choice,
    /// so it must not look like a button.
    /// </summary>
    Chosen,
}

/// <summary>
/// The rounded look of the redesigned screens (the deck builder first; other screens later): a thinner, rounded version
/// of the kit's gold double-line frame, drawn in code so it needs no art files and stays sharp at any size. Panels keep
/// a small gold diamond in each corner; controls get one thin gold line with a faint second line inside.
/// Violet nebula colors, Bebas Neue titles and Alegreya Sans text.
/// </summary>
public static class RoundStyle
{
    // ---------------------------------------------------------------- palette

    /// <summary>Panel fill: deep violet, a little see-through over the nebula.</summary>
    public static readonly Color PanelFill = new("140d22f0");
    /// <summary>Fill of text fields and of the strip behind a switch's options.</summary>
    public static readonly Color WellFill = new("0a0713");
    public static readonly Color ButtonFill = new("21143a");
    /// <summary>The choice to make and the chosen option.</summary>
    public static readonly Color Highlight = new("5c2e87");
    /// <summary>The dark violet behind a switch option or a list row under the pointer or the controller's focus.</summary>
    public static readonly Color HighlightDim = new("3a1d5c");
    /// <summary>The gold of panel lines.</summary>
    public static readonly Color PanelLine = new("cf9c3e");
    /// <summary>The gold of control lines.</summary>
    public static readonly Color Line = new("c9963a");
    /// <summary>The brighter gold of a highlighted control's line.</summary>
    public static readonly Color LineBright = new("e9c065");
    /// <summary>Titles and the text of highlighted items.</summary>
    public static readonly Color Gold = new("f5d98f");
    public static readonly Color Text = new("ece6f5");
    /// <summary>Secondary text (labels, counts); readable on every fill above.</summary>
    public static readonly Color Dim = new("b3a8c7");
    /// <summary>Text on a highlighted fill.</summary>
    public static readonly Color TextOnHighlight = new("fff3cf");

    // ---------------------------------------------------------------- fonts

    private static Font? _title, _body;

    /// <summary>Bebas Neue, for titles, section names and tabs (null when the file is missing).</summary>
    public static Font? TitleFont => _title ??= Load("res://fonts/bebas-neue/BebasNeue-Regular.ttf");

    /// <summary>Alegreya Sans, for text (null when the file is missing).</summary>
    public static Font? BodyFont => _body ??= Load("res://fonts/alegreya-sans/AlegreyaSans-Medium.ttf");

    private static Font? Load(string path) => ResourceLoader.Exists(path) ? GD.Load<Font>(path) : null;

    // ---------------------------------------------------------------- boxes

    /// <summary>A panel: the double gold line with rounded corners and a diamond in each corner.</summary>
    public static RoundFrame Panel(float padding = 16) => new()
    {
        Fill = PanelFill, Line = PanelLine, LineWidth = 2, Radius = 11,
        InnerLine = PanelLine with { A = 0.6f }, InnerInset = 5, Diamonds = true, Padding = new Vector2(padding, padding),
    };

    /// <summary>A text field or any sunken value box.</summary>
    public static RoundFrame Well() => new()
    {
        Fill = WellFill, Line = Line, Radius = 12, InnerLine = Line with { A = 0.3f }, InnerInset = 5,
        Padding = new Vector2(14, 8),
    };

    /// <summary>The dark strip that holds a switch's options (the chosen one is a <see cref="RoundKind.Primary"/> button).</summary>
    public static RoundFrame Strip() => new() { Fill = WellFill, Line = Line, Radius = 12, Padding = new Vector2(4, 4) };

    /// <summary>One state of a control of the given kind.</summary>
    public static RoundFrame Control(RoundKind kind, UiArt.ButtonState state = UiArt.ButtonState.Normal)
    {
        if (kind is RoundKind.Flat or RoundKind.Chosen)
        {
            // Options and rows: a fill and no lines. The chosen one is the highlight; another under the pointer or the
            // focus is the dark violet.
            var flat = new RoundFrame { Fill = Colors.Transparent, Line = Colors.Transparent, Radius = 10, LineWidth = 0, Padding = new Vector2(16, 8) };
            if (kind == RoundKind.Chosen) flat.Fill = state == UiArt.ButtonState.Focus ? Colors.Transparent : Highlight;
            else if (state is UiArt.ButtonState.Hover or UiArt.ButtonState.Focus or UiArt.ButtonState.Pressed) flat.Fill = HighlightDim;
            return flat;
        }
        bool small = kind is RoundKind.Small or RoundKind.SmallOn;
        bool on = kind is RoundKind.Primary or RoundKind.SmallOn;
        var fill = on ? Highlight : ButtonFill;
        var line = on ? LineBright : Line;
        var box = new RoundFrame
        {
            Line = line, Radius = small ? 7 : 10, InnerLine = (on ? Gold : Line) with { A = on ? 0.45f : 0.25f },
            InnerInset = small ? 3 : 4, Padding = small ? new Vector2(8, 4) : new Vector2(16, 8),
        };
        switch (state)
        {
            case UiArt.ButtonState.Hover: box.Fill = fill.Lightened(0.15f); break;
            case UiArt.ButtonState.Pressed: box.Fill = fill.Darkened(0.3f); break;
            case UiArt.ButtonState.Disabled:
                box.Fill = new Color(0.11f, 0.1f, 0.14f, 0.85f);
                box.Line = new Color(0.5f, 0.47f, 0.42f, 0.7f);
                box.InnerLine = Colors.Transparent;
                break;
            case UiArt.ButtonState.Focus:
                box.Fill = fill.Lightened(0.08f);
                box.Glow = Gold with { A = 0.55f };
                break;
            default: box.Fill = fill; break;
        }
        return box;
    }

    // ---------------------------------------------------------------- styling controls

    /// <summary>Gives a button the rounded look for every state (and the focus glow pads and keyboards move).</summary>
    public static void StyleButton(BaseButton button, RoundKind kind)
    {
        button.AddThemeStyleboxOverride("normal", Control(kind));
        button.AddThemeStyleboxOverride("hover", Control(kind, UiArt.ButtonState.Hover));
        button.AddThemeStyleboxOverride("pressed", Control(kind, UiArt.ButtonState.Pressed));
        button.AddThemeStyleboxOverride("hover_pressed", Control(kind, UiArt.ButtonState.Pressed));
        button.AddThemeStyleboxOverride("disabled", Control(kind, UiArt.ButtonState.Disabled));
        button.AddThemeStyleboxOverride("focus", Control(kind, UiArt.ButtonState.Focus));
        var text = kind is RoundKind.Primary or RoundKind.SmallOn or RoundKind.Chosen ? TextOnHighlight : kind == RoundKind.Flat ? Dim : Text;
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(color, text);
        button.AddThemeColorOverride("font_disabled_color", Dim with { A = 0.7f });
        if (BodyFont is { } font) button.AddThemeFontOverride("font", font);
    }

    /// <summary>
    /// A list's row (a nav's kinds of game, a picker's groups) shows the controller's focus itself, with no ring or glow
    /// over its own box: its text turns gold and, when it isn't the chosen row, a faint highlight shows behind it. The
    /// chosen row keeps its highlight box. <paramref name="text"/> is the label carrying the row's text when the button
    /// has none of its own.
    /// </summary>
    public static void ListRow(Button row, bool chosen, Godot.Label? text = null, Color? normal = null)
    {
        PadFocus.ShowsOwnFocus(row);
        Godot.StyleBox focus = chosen
            ? new StyleBoxEmpty()
            : new RoundFrame { Fill = HighlightDim, Line = Colors.Transparent, LineWidth = 0, Radius = 10 };
        row.AddThemeStyleboxOverride("focus", focus);
        // Set again when the row changes (a switch's option chosen or not); the focus handlers are added once.
        row.SetMeta("row_normal", normal ?? (chosen ? TextOnHighlight : Text));
        ShowRowFocus(row, text, row.HasFocus() && PadFocus.UsingButtons);
        if (row.HasMeta("row_hooked")) return;
        row.SetMeta("row_hooked", true);
        row.FocusEntered += () => ShowRowFocus(row, text, PadFocus.UsingButtons);
        row.FocusExited += () => ShowRowFocus(row, text, false);
    }

    private static void ShowRowFocus(Button row, Godot.Label? text, bool gold)
    {
        var color = gold ? Gold : row.GetMeta("row_normal").AsColor();
        if (text is not null) text.AddThemeColorOverride("font_color", color);
        else
            foreach (var name in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
                row.AddThemeColorOverride(name, color);
    }

    /// <summary>Gives a drop-down (or a picker button) the rounded look, its text at <paramref name="size"/>.</summary>
    public static void StyleOption(BaseButton option, int size = 16)
    {
        StyleButton(option, RoundKind.Button);
        option.AddThemeFontSizeOverride("font_size", size);
        option.AddThemeConstantOverride("arrow_margin", 14);
        option.FocusMode = Godot.Control.FocusModeEnum.All;
    }

    /// <summary>Gives a text field the rounded well look.</summary>
    public static void StyleField(LineEdit field)
    {
        field.AddThemeStyleboxOverride("normal", Well());
        var focus = Well();
        focus.Line = LineBright;
        focus.Glow = Gold with { A = 0.35f };
        field.AddThemeStyleboxOverride("focus", focus);
        field.AddThemeStyleboxOverride("read_only", Well());
        field.AddThemeColorOverride("font_color", Text);
        field.AddThemeColorOverride("font_placeholder_color", Dim);
        field.AddThemeColorOverride("caret_color", Gold);
        field.AddThemeColorOverride("selection_color", Highlight);
        if (BodyFont is { } font) field.AddThemeFontOverride("font", font);
    }

    /// <summary>A title or section label in Bebas Neue gold, letters spaced as the mockups show.</summary>
    public static Godot.Label Title(string text, int size = 24, Color? color = null)
    {
        var label = new Godot.Label { Text = text };
        label.AddThemeColorOverride("font_color", color ?? Gold);
        label.AddThemeFontSizeOverride("font_size", size);
        if (TitleFont is { } font)
        {
            // Bebas Neue is all capitals and tight: a little spacing between letters reads better.
            var spaced = new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.06f) };
            label.AddThemeFontOverride("font", spaced);
        }
        return label;
    }

    /// <summary>
    /// The controller's button hints along the bottom of a handheld screen: each button's name in a small gold-lined
    /// disc ("A", "ZL", "+") and what it does beside it.
    /// </summary>
    public static HBoxContainer HintBar(params (string Button, string Does)[] hints)
    {
        var bar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        bar.AddThemeConstantOverride("separation", 22);
        foreach (var (button, does) in hints)
        {
            var hint = new HBoxContainer();
            hint.AddThemeConstantOverride("separation", 7);
            // "L R": a key each.
            foreach (var name in button.Split(' ', StringSplitOptions.RemoveEmptyEntries)) hint.AddChild(Key(name, 13));
            var text = Label(does, 15, Text);
            text.VerticalAlignment = VerticalAlignment.Center;
            hint.AddChild(text);
            bar.AddChild(hint);
        }
        return bar;
    }

    /// <summary>A button with the rounded look.</summary>
    public static Button Button(string text, RoundKind kind = RoundKind.Button, int size = 16)
    {
        var button = new Button { Text = text, FocusMode = Godot.Control.FocusModeEnum.All };
        StyleButton(button, kind);
        button.AddThemeFontSizeOverride("font_size", size);
        return button;
    }

    /// <summary>A text field with the rounded look.</summary>
    public static LineEdit Field(string placeholder, int size = 16)
    {
        var field = new LineEdit { PlaceholderText = placeholder };
        StyleField(field);
        field.AddThemeFontSizeOverride("font_size", size);
        return field;
    }

    /// <summary>A panel with the rounded look holding <paramref name="content"/>.</summary>
    public static PanelContainer Framed(Godot.Control content, float padding = 16)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Panel(padding));
        panel.AddChild(content);
        return panel;
    }

    /// <summary>A small rounded tag (a legal format, a set code).</summary>
    public static PanelContainer Chip(string text, bool on = false, int size = 14)
    {
        var chip = new PanelContainer { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        chip.AddThemeStyleboxOverride("panel", Control(on ? RoundKind.SmallOn : RoundKind.Small));
        chip.AddChild(Label(text, size, on ? TextOnHighlight : Text));
        return chip;
    }

    /// <summary>Bebas Neue at a size, letters spaced as the mockups show (null when the file is missing).</summary>
    public static Font? SpacedTitleFont(int size) =>
        TitleFont is { } font ? new FontVariation { BaseFont = font, SpacingGlyph = Mathf.RoundToInt(size * 0.06f) } : null;

    /// <summary>Alegreya Sans made bold (the counts and values the mockups set in bold).</summary>
    public static Font? BoldFont => _bold ??= BodyFont is { } font ? new FontVariation { BaseFont = font, VariationEmbolden = 0.7f } : null;
    private static Font? _bold;

    /// <summary>
    /// A switch: its options side by side on a dark strip, the chosen one a <see cref="RoundKind.Primary"/> button and the
    /// others only their text. <paramref name="titles"/> sets them in Bebas capitals (the views' tabs). Every option has the
    /// same width (the widest label's) and the chosen and focused looks stay inside each option's box, so choosing one never
    /// moves, resizes or overlaps the others.
    /// </summary>
    public static (PanelContainer Strip, List<Button> Options) Switch(IReadOnlyList<string> labels, int size, Action<int> chosen, bool titles = false, float height = 36)
    {
        var strip = new PanelContainer();
        strip.AddThemeStyleboxOverride("panel", new RoundFrame { Fill = WellFill, Line = Line, Radius = 12, Padding = new Vector2(4, 4) });
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", SwitchGap);
        strip.AddChild(row);
        var options = new List<Button>();
        float width = 0;
        for (int i = 0; i < labels.Count; i++)
        {
            int index = i;
            var button = Button(titles ? labels[i].ToUpperInvariant() : labels[i], RoundKind.Flat, size);
            StyleSwitchOption(button, false, Dim);
            if (titles && SpacedTitleFont(size) is { } font) button.AddThemeFontOverride("font", font);
            if (button.GetThemeFont("font") is { } used)
                width = Mathf.Max(width, used.GetStringSize(button.Text, HorizontalAlignment.Left, -1, size).X);
            button.SizeFlagsHorizontal = Godot.Control.SizeFlags.ExpandFill;
            button.ClipText = true;
            button.Pressed += () => chosen(index);
            options.Add(button);
            row.AddChild(button);
        }
        // Room for the label, the padding of either look, and a little air on both sides.
        foreach (var button in options) button.CustomMinimumSize = new Vector2(Mathf.Ceil(width) + 2 * 16 + 12, height);
        return (strip, options);
    }

    /// <summary>The room between a switch's options.</summary>
    private const int SwitchGap = 4;

    /// <summary>Shows option <paramref name="on"/> of a <see cref="Switch"/> as the chosen one.</summary>
    public static void SetSwitch(IReadOnlyList<Button> options, int on, Color? offText = null)
    {
        for (int i = 0; i < options.Count; i++)
        {
            var font = options[i].GetThemeFont("font");
            StyleSwitchOption(options[i], i == on, i == on ? TextOnHighlight : offText ?? Dim);
            options[i].AddThemeFontOverride("font", font);
        }
    }

    /// <summary>
    /// A switch option's look, chosen or not: the highlight fill alone when chosen, the dark violet under the pointer.
    /// Like a list's row it shows the controller's focus itself (gold text), with no ring spilling over the next option.
    /// </summary>
    private static void StyleSwitchOption(Button button, bool on, Color text)
    {
        StyleButton(button, on ? RoundKind.Chosen : RoundKind.Flat);
        ListRow(button, on, null, text);
    }

    /// <summary>A controller button's name as the mockups draw it: a light disc ("A", "+"), or a light rounded tab for the shoulder buttons ("L", "ZR").</summary>
    public static PanelContainer Key(string name, int size = 13)
    {
        bool shoulder = name is "L" or "R" or "ZL" or "ZR" or "L R";
        var key = new PanelContainer { MouseFilter = Godot.Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(size + 11, size + 11), SizeFlagsVertical = Godot.Control.SizeFlags.ShrinkCenter };
        var box = new StyleBoxFlat { BgColor = Text, ContentMarginLeft = 5, ContentMarginRight = 5 };
        box.SetCornerRadiusAll(shoulder ? 6 : 99);
        key.AddThemeStyleboxOverride("panel", box);
        var label = Label(name, size, new Color("140d22"));
        if (BoldFont is { } bold) label.AddThemeFontOverride("font", bold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        key.AddChild(label);
        return key;
    }

    /// <summary>The green "✓ Legal" pill (or a red one for problems) of the editor's header.</summary>
    public static PanelContainer Pill(Godot.Label label, bool good)
    {
        var pill = new PanelContainer { SizeFlagsVertical = Godot.Control.SizeFlags.ShrinkCenter };
        SetPill(pill, label, good);
        pill.AddChild(label);
        return pill;
    }

    public static void SetPill(PanelContainer pill, Godot.Label label, bool good)
    {
        var box = new StyleBoxFlat
        {
            BgColor = good ? new Color("10301c") : new Color("3a1510"), BorderColor = good ? new Color("4fb06a") : new Color("d0603f"),
            ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 3, ContentMarginBottom = 3,
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(99);
        pill.AddThemeStyleboxOverride("panel", box);
        label.AddThemeColorOverride("font_color", good ? new Color("8fe8ad") : new Color("ffab90"));
        if (BoldFont is { } bold) label.AddThemeFontOverride("font", bold);
    }

    /// <summary>
    /// A heading with a gold rule: "TITLE · 22 ——◆" (<paramref name="count"/> after the title, a diamond closing the
    /// rule) or "TITLE —— 22" (<paramref name="countAtEnd"/>: the count closes the rule).
    /// </summary>
    public static HBoxContainer RuleHeading(string title, string count, int size, bool countAtEnd = false)
    {
        var row = new HBoxContainer { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(Title(countAtEnd || count.Length == 0 ? title.ToUpperInvariant() : $"{title.ToUpperInvariant()} · {count}", size));
        var rule = new ColorRect { Color = Line with { A = 0.5f }, CustomMinimumSize = new Vector2(12, 1), SizeFlagsHorizontal = Godot.Control.SizeFlags.ExpandFill, SizeFlagsVertical = Godot.Control.SizeFlags.ShrinkCenter, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        row.AddChild(rule);
        if (countAtEnd) row.AddChild(Title(count, size));
        else row.AddChild(new Diamond { CustomMinimumSize = new Vector2(8, 8), SizeFlagsVertical = Godot.Control.SizeFlags.ShrinkCenter });
        return row;
    }

    /// <summary>
    /// Takes every child out of <paramref name="node"/> now and frees it: children only queued for freeing still count in
    /// their container's size until the frame ends, which can make a layout that is built again on resize go round.
    /// </summary>
    public static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    /// <summary>A text label in Alegreya Sans.</summary>
    public static Godot.Label Label(string text, int size = 16, Color? color = null)
    {
        var label = new Godot.Label { Text = text };
        label.AddThemeColorOverride("font_color", color ?? Text);
        label.AddThemeFontSizeOverride("font_size", size);
        if (BodyFont is { } font) label.AddThemeFontOverride("font", font);
        return label;
    }

    /// <summary>
    /// Sets the lines of every label, button and field under <paramref name="root"/> as tall as the mockups' pages draw
    /// them, now and whenever one is added later (a part built again). The fonts' own line height is about twice their
    /// size; a page's is 1.2 times (1 for big titles, about 1.35 for wrapped notes).
    /// </summary>
    public static void TightLines(Godot.Control root)
    {
        if (root.HasMeta("tight_lines")) return;
        if (root.GetTree() is not { } tree) { root.Ready += () => TightLines(root); return; }
        root.SetMeta("tight_lines", true);
        void Added(Node node)
        {
            if (node is Godot.Control control && (node == root || root.IsAncestorOf(node)))
                Callable.From(() => { if (GodotObject.IsInstanceValid(control)) Tighten(control); }).CallDeferred();
        }
        tree.NodeAdded += Added;
        root.TreeExiting += () => tree.NodeAdded -= Added;
        TightenAll(root);
    }

    private static void TightenAll(Node node)
    {
        if (node is Godot.Control control) Tighten(control);
        foreach (var child in node.GetChildren()) TightenAll(child);
    }

    private static readonly Dictionary<(Font, int, int), FontVariation> TightFonts = new();

    /// <summary>One control's lines (see <see cref="TightLines"/>); a control already set is left as it is.</summary>
    public static void Tighten(Godot.Control control)
    {
        if (control is not (Godot.Label or Godot.Button or LineEdit) || control.HasMeta("tight")) return;
        control.SetMeta("tight", true);
        var font = control.GetThemeFont("font");
        int size = control.GetThemeFontSize("font_size");
        if (font is null || size <= 0) return;
        bool title = IsTitle(font);
        bool wrapped = control is Godot.Label { AutowrapMode: not TextServer.AutowrapMode.Off };
        float height = title && size >= 26 ? 1f : wrapped ? 1.35f : 1.2f;
        int line = Mathf.RoundToInt(height * size);
        if (!TightFonts.TryGetValue((font, size, line), out var tight))
        {
            // A page sets a line around its font alone: the font's own ascent and descent, with the rest of the line's
            // height shared equally above and below, which puts the baseline at `target`. Here a control is as tall as
            // the tallest of the font and its symbol fallbacks (`full`) plus the spacing, but its text is set by the
            // fonts it uses: a run as high as the font's own ascent plus the top spacing and as deep as its descent
            // plus the bottom spacing (none, when that is below zero), centered in the control. Cutting the same from
            // the top and the bottom would leave the text high; split the cut so the baseline lands on `target`.
            var own = font.GetRids();
            if (own.Count == 0) return;
            var server = TextServerManager.GetPrimaryInterface();
            float ascent = (float)server.FontGetAscent(own[0], size), descent = (float)server.FontGetDescent(own[0], size);
            int full = Mathf.RoundToInt(font.GetHeight(size)), cut = line - full;
            float target = ascent + (line - ascent - descent) / 2;
            // Baseline = (line + ascent + top) / 2 while the run has no depth, else (full - ascent - descent) / 2 + ascent + top.
            int top = Mathf.RoundToInt(2 * target - line - ascent);
            if (descent + cut - top > 0) top = Mathf.RoundToInt(target - ascent - (full - ascent - descent) / 2);
            // A variation of a variation drops the inner one's letter spacing: copy it instead.
            tight = font is FontVariation variation ? (FontVariation)variation.Duplicate() : new FontVariation { BaseFont = font };
            tight.SpacingTop += top;
            tight.SpacingBottom += cut - top;
            TightFonts[(font, size, line)] = tight;
        }
        control.AddThemeFontOverride("font", tight);
        if (wrapped) control.AddThemeConstantOverride("line_spacing", 0);
    }

    private static bool IsTitle(Font font) => font == TitleFont || font is FontVariation { BaseFont: { } inner } && IsTitle(inner);

    /// <summary>Makes a label wrap, with its lines set as close as body text (the font's own line height is loose).</summary>
    public static void Wrap(Godot.Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.AddThemeConstantOverride("line_spacing", -Mathf.RoundToInt(label.GetThemeFontSize("font_size") * 0.55f));
    }
}

/// <summary>
/// A rounded box: a fill, a gold line, an optional fainter line a few pixels inside, an optional glow around it and,
/// for panels, a small gold diamond in each corner between the two lines.
/// </summary>
public partial class RoundFrame : StyleBox
{
    public Color Fill { get; set; } = RoundStyle.ButtonFill;
    public Color Line { get; set; } = RoundStyle.Line;
    public int LineWidth { get; set; } = 1;
    public float Radius { get; set; } = 10;
    /// <summary>The second line; transparent for none.</summary>
    public Color InnerLine { get; set; } = Colors.Transparent;
    /// <summary>How far inside the outer edge the second line runs.</summary>
    public float InnerInset { get; set; } = 4;
    public bool Diamonds { get; set; }
    /// <summary>A soft glow around the box (focus); transparent for none.</summary>
    public Color Glow { get; set; } = Colors.Transparent;
    /// <summary>Room between the box's edge and its content.</summary>
    public Vector2 Padding
    {
        get => new(ContentMarginLeft, ContentMarginTop);
        set
        {
            ContentMarginLeft = ContentMarginRight = value.X;
            ContentMarginTop = ContentMarginBottom = value.Y;
        }
    }


    private StyleBoxFlat? _fill, _outer, _inner;

    private static StyleBoxFlat Box(Color color, float radius, bool filled, int border = 0)
    {
        var box = new StyleBoxFlat { BgColor = color, DrawCenter = filled, BorderColor = color, AntiAliasing = true };
        box.SetCornerRadiusAll(Mathf.RoundToInt(Mathf.Max(0, radius)));
        box.SetBorderWidthAll(border);
        return box;
    }

    public override void _Draw(Rid toCanvasItem, Rect2 rect)
    {
        _fill ??= Box(Fill, Radius, true);
        if (Glow.A > 0)
        {
            _fill.ShadowColor = Glow;
            _fill.ShadowSize = 8;
        }
        _outer ??= Box(Line, Radius, false, LineWidth);
        if (Fill.A > 0 || Glow.A > 0) _fill.Draw(toCanvasItem, rect);
        _outer.Draw(toCanvasItem, rect);
        if (InnerLine.A > 0)
        {
            _inner ??= Box(InnerLine, Radius - InnerInset, false, 1);
            var inner = rect.Grow(-InnerInset);
            if (inner.Size.X > 0 && inner.Size.Y > 0) _inner.Draw(toCanvasItem, inner);
        }
        if (Diamonds) DrawDiamonds(toCanvasItem, rect);
    }

    /// <summary>A diamond on each corner's diagonal, between the outer line's curve and the inner one's.</summary>
    private void DrawDiamonds(Rid canvasItem, Rect2 rect)
    {
        const float Diagonal = 0.2929f; // 1 - cos 45°: how far in along each axis a corner curve's middle point is
        float outer = Radius * Diagonal;
        float inner = InnerInset + Mathf.Max(0, Radius - InnerInset) * Diagonal;
        float at = (outer + inner) / 2, half = Mathf.Max(3, (inner - outer) / 2 + 2.2f);
        var color = new[] { Line.Lightened(0.15f) };
        foreach (var (corner, sx, sy) in new[]
                 {
                     (rect.Position, 1f, 1f), (new Vector2(rect.End.X, rect.Position.Y), -1f, 1f),
                     (new Vector2(rect.Position.X, rect.End.Y), 1f, -1f), (rect.End, -1f, -1f),
                 })
        {
            var c = corner + new Vector2(sx * at, sy * at);
            RenderingServer.CanvasItemAddPolygon(canvasItem,
                new[] { c + new Vector2(0, -half), c + new Vector2(half, 0), c + new Vector2(0, half), c + new Vector2(-half, 0) }, color);
        }
    }
}

/// <summary>A small gold diamond (the end of a heading's rule).</summary>
public partial class Diamond : Godot.Control
{
    public Diamond() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Draw()
    {
        var c = Size / 2;
        float h = Math.Min(Size.X, Size.Y) / 2;
        DrawColoredPolygon(new[] { c + new Vector2(0, -h), c + new Vector2(h, 0), c + new Vector2(0, h), c + new Vector2(-h, 0) }, RoundStyle.LineBright);
    }
}

/// <summary>
/// An on/off switch row as the mockups draw it: its text on the left, a small rounded switch on the right (violet with a
/// gold knob when on, dark when off).
/// </summary>
public partial class RoundSwitch : Button
{
    public RoundSwitch(string text, bool on, int size = 16)
    {
        Text = text;
        ToggleMode = true;
        ButtonPressed = on;
        Flat = true;
        Alignment = HorizontalAlignment.Left;
        FocusMode = FocusModeEnum.All;
        AddThemeFontSizeOverride("font_size", size);
        if (RoundStyle.BodyFont is { } font) AddThemeFontOverride("font", font);
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            AddThemeColorOverride(name, RoundStyle.Text);
        var empty = new StyleBoxEmpty();
        foreach (var name in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) AddThemeStyleboxOverride(name, empty);
        var focus = new RoundFrame { Fill = Colors.Transparent, Line = RoundStyle.LineBright with { A = 0.6f }, Radius = 8 };
        AddThemeStyleboxOverride("focus", focus);
        Toggled += _ => QueueRedraw();
    }

    public override void _Draw()
    {
        float h = Math.Min(22, Size.Y - 4), w = Mathf.Round(h * 1.8f);
        var rect = new Rect2(Size.X - w - 2, (Size.Y - h) / 2, w, h);
        var box = new StyleBoxFlat
        {
            BgColor = ButtonPressed ? RoundStyle.Highlight : RoundStyle.WellFill,
            BorderColor = ButtonPressed ? new Color("e2b04a") : new Color("e2b04a") with { A = 0.5f },
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(99);
        box.AntiAliasing = true;
        DrawStyleBox(box, rect);
        float knob = h - 6;
        var center = new Vector2(ButtonPressed ? rect.End.X - 3 - knob / 2 : rect.Position.X + 3 + knob / 2, rect.Position.Y + h / 2);
        DrawCircle(center, knob / 2, ButtonPressed ? RoundStyle.Gold : new Color("6d6380"), true, -1, true);
    }
}

/// <summary>A thin gold line that fades out at both ends, as the mockups part a panel's sections.</summary>
public partial class FadeDivider : Godot.Control
{
    public FadeDivider()
    {
        CustomMinimumSize = new Vector2(0, 1);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        float y = Mathf.Round(Size.Y / 2), mid = Size.X / 2;
        var on = new Color("e2b04a") with { A = 0.6f };
        var off = on with { A = 0 };
        DrawPolygon(new[] { new Vector2(0, y), new Vector2(mid, y), new Vector2(mid, y + 1), new Vector2(0, y + 1) }, new[] { off, on, on, off });
        DrawPolygon(new[] { new Vector2(mid, y), new Vector2(Size.X, y), new Vector2(Size.X, y + 1), new Vector2(mid, y + 1) }, new[] { on, off, off, on });
    }
}

/// <summary>A thin gold line with a diamond in the middle, between sections.</summary>
public partial class RoundDivider : Godot.Control
{
    public RoundDivider()
    {
        CustomMinimumSize = new Vector2(0, 10);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        float y = Mathf.Round(Size.Y / 2) + 0.5f, mid = Size.X / 2, half = 3.5f;
        var line = RoundStyle.PanelLine with { A = 0.55f };
        DrawLine(new Vector2(0, y), new Vector2(mid - half - 4, y), line, 1);
        DrawLine(new Vector2(mid + half + 4, y), new Vector2(Size.X, y), line, 1);
        DrawColoredPolygon(new[] { new Vector2(mid, y - half), new Vector2(mid + half, y), new Vector2(mid, y + half), new Vector2(mid - half, y) },
            RoundStyle.PanelLine);
    }
}

/// <summary>
/// A chart bar: a rounded rectangle filled with one color or a gradient (left to right, or top to bottom), with each
/// corner's radius set apart so a column can round only its top.
/// </summary>
public partial class RoundBar : Control
{
    public Color From = Colors.White, To = Colors.White;
    public bool Vertical;
    public float RadiusTop = 3, RadiusBottom;

    public RoundBar() => MouseFilter = MouseFilterEnum.Ignore;

    public static RoundBar Solid(Color color, float radiusTop, float radiusBottom = 0) =>
        new() { From = color, To = color, RadiusTop = radiusTop, RadiusBottom = radiusBottom };

    public override void _Draw()
    {
        var size = Size;
        if (size.X <= 0 || size.Y <= 0) return;
        float limit = Mathf.Min(size.X, size.Y) / 2;
        float top = Mathf.Min(RadiusTop, limit), bottom = Mathf.Min(RadiusBottom, limit);
        var points = new List<Vector2>();
        void Corner(Vector2 center, float radius, float start)
        {
            if (radius <= 0.01f) { points.Add(center); return; }
            for (int i = 0; i <= 6; i++)
            {
                float a = start + Mathf.Pi / 2 * i / 6;
                points.Add(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
        }
        Corner(new Vector2(top, top), top, Mathf.Pi);
        Corner(new Vector2(size.X - top, top), top, -Mathf.Pi / 2);
        Corner(new Vector2(size.X - bottom, size.Y - bottom), bottom, 0);
        Corner(new Vector2(bottom, size.Y - bottom), bottom, Mathf.Pi / 2);
        var colors = points.Select(p => From.Lerp(To, Vertical ? p.Y / size.Y : p.X / size.X)).ToArray();
        DrawPolygon(points.ToArray(), colors);
    }
}
