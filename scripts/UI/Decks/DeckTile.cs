// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Decks;
using Godot;

namespace Arcanum.UI.Decks;

/// <summary>
/// A deck as the deck picker shows it: the art of the card that stands for it (its commander, two commanders split by a
/// gold diagonal, or its chosen or most expensive card) inside a rounded border of the deck's colors in diagonal bands;
/// the set code at the top left, the kind of deck at the top right and the name over the bottom of the art, made smaller
/// down to a least size and then cut short.
/// Click: <see cref="Chosen"/> (again, when already chosen: <see cref="Opened"/>); right-click (a controller's
/// <see cref="PadFocus.AltButton"/>): <see cref="Viewed"/>.
/// </summary>
public partial class DeckTile : Control
{
    public static readonly Vector2 FullSize = new(232, 168);

    private static readonly Dictionary<string, Color> ColorOf = new()
    {
        ["W"] = new("e9dfb8"), ["U"] = new("3f7fc4"), ["B"] = new("6a5f70"), ["R"] = new("c44a30"), ["G"] = new("3a8a4f"),
    };

    private static readonly Color Colorless = new("8d8e96");
    private static Shader? _shader;

    public DeckInfo Info { get; }
    public DeckSummary? Summary { get; private set; }

    public event Action<DeckTile>? Chosen, Opened, Viewed;

    private readonly ColorRect _art = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly ShaderMaterial _material = new();
    private readonly Label _name;
    private readonly PanelContainer _set = Badge(), _kind = Badge();
    private readonly Panel _frame = new() { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    // The glow sits under the art, so it shows only around the tile (a glow drawn over it would wash the art out).
    private readonly Panel _glow = new() { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    private bool _selected;

    public DeckTile(DeckInfo info, DeckSummary? summary, Vector2 size)
    {
        Info = info;
        CustomMinimumSize = size;
        Size = size;
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = info.Name;
        _material.Shader = _shader ??= GD.Load<Shader>("res://shaders/deck_tile.gdshader");
        _art.Material = _material;
        _art.SetAnchorsPreset(LayoutPreset.FullRect);
        _glow.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_glow);
        AddChild(_art);

        // A shade under the name, so it reads on any art.
        var shade = new TextureRect { MouseFilter = MouseFilterEnum.Ignore, StretchMode = TextureRect.StretchModeEnum.Scale, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(0, 0, 0, 0));
        gradient.SetColor(1, new Color(0.02f, 0.01f, 0.04f, 0.92f));
        shade.Texture = new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0, 0), FillTo = new Vector2(0, 1), Width = 4, Height = 64 };
        shade.AnchorLeft = 0; shade.AnchorRight = 1; shade.AnchorTop = 0.5f; shade.AnchorBottom = 1;
        shade.OffsetLeft = 4; shade.OffsetRight = -4; shade.OffsetBottom = -4;
        AddChild(shade);

        _name = RoundStyle.Label(DisplayName(info), 18, RoundStyle.TextOnHighlight);
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _name.ClipText = true;
        _name.MouseFilter = MouseFilterEnum.Ignore;
        _name.AnchorLeft = 0; _name.AnchorRight = 1; _name.AnchorTop = 1; _name.AnchorBottom = 1;
        _name.OffsetLeft = 12; _name.OffsetRight = -12; _name.OffsetTop = -34; _name.OffsetBottom = -8;
        _name.VerticalAlignment = VerticalAlignment.Bottom;
        _name.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.9f));
        _name.AddThemeConstantOverride("shadow_offset_y", 1);
        AddChild(_name);

        _set.Position = new Vector2(9, 9);
        AddChild(_set);
        _kind.AnchorLeft = 1; _kind.AnchorRight = 1;
        _kind.GrowHorizontal = GrowDirection.Begin;
        _kind.OffsetRight = -9; _kind.OffsetTop = 9;
        AddChild(_kind);

        _frame.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_frame);

        Resized += Layout;
        // The arrows choose the deck they reach (a click chooses it on its own: see _GuiInput).
        FocusEntered += () => { ShowFrame(); if (PadFocus.UsingButtons) Chosen?.Invoke(this); };
        FocusExited += ShowFrame;
        MouseEntered += ShowFrame;
        MouseExited += ShowFrame;
        PadFocus.Pressable(this);
        SetSummary(summary);
        Layout();
    }

    /// <summary>
    /// The deck's name as shown: a premade deck's file name ("abc-starter-hare-raising", "abc-bg") loses what its badges
    /// show, the set code and the kind; a set's archetype deck is named by its colors ("Black-Green").
    /// </summary>
    public static string DisplayName(DeckInfo info)
    {
        if (!info.IsStarter) return info.Name;
        var words = System.IO.Path.GetFileNameWithoutExtension(info.Path).Split('-', '_', ' ').Where(w => w.Length > 0).ToList();
        if (words.Count == 2 && words[1].Length is 2 or 3 && words[1].All(c => "wubrg".Contains(c)))
            return string.Join("-", words[1].Select(c => ColorWords[c]));
        var rest = words.Skip(1).Where(w => !KindWords.Contains(w)).ToList();
        if (rest.Count == 0) return info.Name.Replace(" (starter)", "");
        return string.Join(' ', rest.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static readonly Dictionary<char, string> ColorWords = new() { ['w'] = "White", ['u'] = "Blue", ['b'] = "Black", ['r'] = "Red", ['g'] = "Green" };
    private static readonly HashSet<string> KindWords = new(StringComparer.OrdinalIgnoreCase) { "starter", "welcome", "theme", "jumpstart" };

    public bool Selected
    {
        get => _selected;
        set { _selected = value; ShowFrame(); }
    }

    /// <summary>Shows what is known of the deck (its art, colors and badges) once worked out.</summary>
    public void SetSummary(DeckSummary? summary)
    {
        Summary = summary;
        var colors = summary?.Colors.Select(c => ColorOf.GetValueOrDefault(c, Colorless)).ToList() ?? new List<Color>();
        if (colors.Count == 0) colors.Add(summary is null ? RoundStyle.Line : Colorless);
        var bands = new Vector4[5];
        for (int i = 0; i < bands.Length; i++)
        {
            var c = colors[Math.Min(i, colors.Count - 1)];
            bands[i] = new Vector4(c.R, c.G, c.B, 1);
        }
        _material.SetShaderParameter("colors", bands);
        _material.SetShaderParameter("count", colors.Count);
        _material.SetShaderParameter("has_a", false);
        _material.SetShaderParameter("has_b", false);
        SetBadge(_set, summary?.Set?.ToUpperInvariant());
        SetBadge(_kind, summary is null ? null : KindLabel(summary, Info));
        if (summary is null) return;
        _material.SetShaderParameter("split", summary.Covers.Count > 1);
        // The pictures are asked for once the tile shows (a list of hundreds of decks asks only for those in view).
        _pendingCovers = summary.Covers;
        SetProcess(true);
    }

    private IReadOnlyList<string>? _pendingCovers;

    public override void _Process(double delta)
    {
        if (_pendingCovers is not { } covers) { SetProcess(false); return; }
        if (!IsVisibleInTree() || !GetGlobalRect().Intersects(ClipRect())) return;
        _pendingCovers = null;
        SetProcess(false);
        for (int i = 0; i < Math.Min(2, covers.Count); i++) LoadArt(covers[i], i == 0 ? "a" : "b");
    }

    /// <summary>The part of the screen the tile can show in: its list's, else the window's.</summary>
    private Rect2 ClipRect()
    {
        for (var node = GetParent(); node is not null; node = node.GetParent())
            if (node is ScrollContainer scroll) return scroll.GetGlobalRect();
        return GetViewportRect();
    }

    /// <summary>What kind of deck it is, as its badge says: a ready-made deck's kind, or the format a deck of the player's is for.</summary>
    public static string KindLabel(DeckSummary summary, DeckInfo info) => summary.Kind == DeckSummaries.Yours
        ? App.Instance.Formats.FirstOrDefault(f => f.Id == info.FormatId)?.Name ?? info.FormatId
        : summary.Kind;

    private void LoadArt(string cardName, string which)
    {
        if (App.Instance.Cards?.Find(cardName) is not { } card) return;
        var key = CardImageCache.KeysFor(card.Definition).FirstOrDefault();
        if (key is null) return;
        CardImageCache.Request(key, texture =>
        {
            if (!IsInstanceValid(this)) return;
            var size = texture.GetSize();
            // The art of a usual card frame: most of the width, from under the name to above the type line.
            var region = new Vector4(0.08f, 0.11f, 0.84f, 0.44f);
            _material.SetShaderParameter("art_" + which, texture);
            _material.SetShaderParameter("region_" + which, region);
            _material.SetShaderParameter("aspect_" + which, size.Y > 0 ? size.X * region.Z / (size.Y * region.W) : 1.37f);
            _material.SetShaderParameter("has_" + which, true);
        });
    }

    private void Layout()
    {
        _material.SetShaderParameter("size", Size);
        _material.SetShaderParameter("radius", 12f);
        _material.SetShaderParameter("ring", Size.X < 200 ? 3f : 4f);
        FitName();
    }

    /// <summary>The name a little smaller when it doesn't fit, down to a least size; past that it is cut short with "…".</summary>
    private void FitName()
    {
        var font = _name.GetThemeFont("font");
        float width = Size.X - 24;
        if (font is null || width <= 0) return;
        int largest = Size.X < 200 ? 16 : 18, least = 12;
        int size = largest;
        while (size > least && font.GetStringSize(_name.Text, HorizontalAlignment.Left, -1, size).X > width) size--;
        _name.AddThemeFontSizeOverride("font_size", size);
    }

    private static PanelContainer Badge()
    {
        var badge = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        badge.AddThemeStyleboxOverride("panel", new RoundFrame
        {
            Fill = new Color(0.04f, 0.02f, 0.08f, 0.82f), Line = RoundStyle.Line with { A = 0.8f }, Radius = 6, Padding = new Vector2(7, 1),
        });
        var label = RoundStyle.Title("", 15, RoundStyle.Gold);
        badge.AddChild(label);
        return badge;
    }

    private static void SetBadge(PanelContainer badge, string? text)
    {
        badge.Visible = !string.IsNullOrEmpty(text);
        badge.GetChild<Label>(0).Text = text ?? "";
    }

    private void ShowFrame()
    {
        bool focused = HasFocus() && PadFocus.UsingButtons;
        bool hovered = GetGlobalRect().HasPoint(GetGlobalMousePosition()) && !PadFocus.UsingButtons;
        bool strong = _selected || focused;
        _frame.Visible = strong || hovered;
        _frame.AddThemeStyleboxOverride("panel", new RoundFrame
        {
            Fill = Colors.Transparent, Radius = 12, LineWidth = strong ? 2 : 1,
            Line = strong ? RoundStyle.TextOnHighlight : RoundStyle.LineBright,
        });
        _glow.Visible = strong;
        _glow.AddThemeStyleboxOverride("panel", new RoundFrame
        {
            Fill = RoundStyle.Gold with { A = 0.6f }, Radius = 12, LineWidth = 0, Line = Colors.Transparent,
            Glow = RoundStyle.Gold with { A = 0.6f },
        });
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true } click) return;
        if (click.ButtonIndex == MouseButton.Left)
        {
            if (_selected || click.DoubleClick) Opened?.Invoke(this);
            else Chosen?.Invoke(this);
            AcceptEvent();
        }
        else if (click.ButtonIndex == MouseButton.Right)
        {
            Viewed?.Invoke(this);
            AcceptEvent();
        }
    }
}
