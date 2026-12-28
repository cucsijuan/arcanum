// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// A window over a screen to pick something from a list: a gold-framed panel in the middle with its title and buttons
/// along the top or, on a handheld screen, the whole screen between the play screens' bands with the controller's
/// buttons at the bottom. The controller's back button (or Esc) closes it.
/// </summary>
public abstract partial class PickerWindow : Control
{
    protected bool Compact { get; private set; }
    /// <summary>The buttons at the right of the title.</summary>
    protected HBoxContainer HeaderButtons { get; } = new();
    /// <summary>What goes under the title.</summary>
    protected VBoxContainer Body { get; } = new() { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };

    protected int Px(float size) => Compact ? Mathf.RoundToInt(size) : Mathf.RoundToInt(size * 1.2f);

    protected void Build(string subtitle, string title, params (string Button, string Does)[] hints)
    {
        Compact = GetViewportRect().Size.X < 1700;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        ZIndex = 150;
        HeaderButtons.AddThemeConstantOverride("separation", Px(10));
        Body.AddThemeConstantOverride("separation", Px(10));

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", Px(14));
        var titles = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titles.AddThemeConstantOverride("separation", 0);
        if (subtitle.Length > 0) titles.AddChild(RoundStyle.Title(subtitle.ToUpperInvariant(), Px(Compact ? 13 : 15), RoundStyle.Dim));
        titles.AddChild(RoundStyle.Title(title.ToUpperInvariant(), Px(Compact ? 26 : 30)));
        header.AddChild(titles);
        HeaderButtons.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(HeaderButtons);

        if (Compact) BuildCompact(header, hints);
        else BuildWindow(header);
    }

    private void BuildWindow(HBoxContainer header)
    {
        var dim = new ColorRect { Color = new Color(5 / 255f, 3 / 255f, 10 / 255f, 0.76f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var close = RoundStyle.Button("✕", RoundKind.Button, Px(18));
        close.AddThemeColorOverride("font_color", RoundStyle.Gold);
        close.CustomMinimumSize = new Vector2(Px(42), Px(42));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.TooltipText = Loc.T("Close");
        close.Pressed += Close;
        PadFocus.BackButton(close);
        header.AddChild(close);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(12));
        box.AddChild(header);
        box.AddChild(new RoundDivider { CustomMinimumSize = new Vector2(0, 8) });
        box.AddChild(Body);
        var panel = RoundStyle.Framed(box, Px(20));
        var screen = GetViewportRect().Size;
        panel.CustomMinimumSize = new Vector2(Mathf.Min(Px(1240), screen.X - 40), Mathf.Min(Px(780), screen.Y - 40));
        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        center.AddChild(panel);
        AddChild(center);
    }

    private void BuildCompact(HBoxContainer header, (string Button, string Does)[] hints)
    {
        MenuKit.AddBackdrop(this);
        const float bandHeight = 60, footHeight = 44;
        var band = new Panel { AnchorRight = 1, OffsetBottom = bandHeight, MouseFilter = MouseFilterEnum.Stop };
        band.AddThemeStyleboxOverride("panel", PlayFrame.Band(0.85f, top: false));
        AddChild(band);
        (header.AnchorRight, header.OffsetLeft, header.OffsetRight, header.OffsetBottom) = (1, 16, -16, bandHeight);
        AddChild(header);
        // No close button on the screen: B goes back through an unseen one.
        var back = new Button { Flat = true, FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Ignore, Modulate = Colors.Transparent };
        back.Pressed += Close;
        PadFocus.UnseenBackButton(back);
        header.AddChild(back);

        (Body.AnchorRight, Body.AnchorBottom, Body.OffsetLeft, Body.OffsetRight, Body.OffsetTop, Body.OffsetBottom) = (1, 1, 12, -12, bandHeight + 10, -footHeight - 10);
        AddChild(Body);

        var foot = new Panel { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -footHeight, MouseFilter = MouseFilterEnum.Stop };
        foot.AddThemeStyleboxOverride("panel", PlayFrame.Band(0.92f, top: true));
        AddChild(foot);
        var bar = new HBoxContainer { AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -footHeight, OffsetLeft = 18, OffsetRight = -18 };
        bar.AddChild(RoundStyle.HintBar(hints));
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        bar.AddChild(RoundStyle.HintBar(("B", Loc.T("Back"))));
        AddChild(bar);
    }

    /// <summary>A button for <see cref="HeaderButtons"/>.</summary>
    protected Button HeaderButton(string text, Action pressed)
    {
        var button = RoundStyle.Button(text, RoundKind.Button, Px(16));
        button.CustomMinimumSize = new Vector2(0, Px(Compact ? 38 : 42));
        button.Pressed += pressed;
        HeaderButtons.AddChild(button);
        return button;
    }

    /// <summary>A scrolling grid of tiles as wide as fits in columns, with room around it so the focused one's glow isn't cut off.</summary>
    protected (ScrollContainer Scroll, GridContainer Grid) TileGrid(float tileWidth)
    {
        int gap = Px(Compact ? 10 : 12);
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true,
        };
        var grid = new GridContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", gap);
        grid.AddThemeConstantOverride("v_separation", gap);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 8);
        margin.AddChild(grid);
        scroll.AddChild(margin);
        void Fit() => grid.Columns = Math.Max(1, (int)((scroll.Size.X - 24 + gap) / (tileWidth + gap)));
        scroll.Resized += Fit;
        return (scroll, grid);
    }

    protected void Close()
    {
        if (!IsQueuedForDeletion()) QueueFree();
    }
}

/// <summary>A tile of a <see cref="PickerWindow"/>: a button with a picture over its name. The chosen one is highlighted.</summary>
public partial class PictureTile : Button
{
    private const float Inset = 7;
    private readonly Label _name;

    /// <summary>Where the picture goes, over the name.</summary>
    public Control Picture { get; } = new() { MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };

    public PictureTile(string name, Vector2 size, int font)
    {
        CustomMinimumSize = size;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        FocusMode = FocusModeEnum.All;
        TooltipText = name;
        float line = font * 1.2f + 10;
        Picture.SetAnchorsPreset(LayoutPreset.FullRect);
        (Picture.OffsetLeft, Picture.OffsetTop, Picture.OffsetRight, Picture.OffsetBottom) = (Inset, Inset, -Inset, -line - 2);
        AddChild(Picture);
        _name = RoundStyle.Label(name, font);
        _name.MouseFilter = MouseFilterEnum.Ignore;
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.VerticalAlignment = VerticalAlignment.Center;
        _name.ClipText = true;
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        (_name.AnchorTop, _name.AnchorRight, _name.AnchorBottom, _name.OffsetLeft, _name.OffsetRight, _name.OffsetTop, _name.OffsetBottom) = (1, 1, 1, 10, -10, -line - 2, -4);
        AddChild(_name);
        Chosen = false;
    }

    public bool Chosen
    {
        set
        {
            RoundStyle.StyleButton(this, value ? RoundKind.Primary : RoundKind.Button);
            _name.AddThemeColorOverride("font_color", value ? RoundStyle.TextOnHighlight : RoundStyle.Text);
        }
    }
}
