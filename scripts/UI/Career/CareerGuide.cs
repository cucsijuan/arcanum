// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.UI.Menu;
using Godot;

namespace Arcanum.UI.Career;

/// <summary>
/// A guided tour over a screen: someone speaks in a bubble with their portrait while what they talk about is lit (the
/// rest of the screen darkened around it). Each step first goes where it shows (opens a page, a place), then waits for
/// Next. The screen under it can't be used until the tour ends or is skipped.
/// </summary>
public partial class CareerGuide : Control
{
    /// <param name="Text">What is said.</param>
    /// <param name="Target">Where what is talked about is on the screen now (null: nothing is lit).</param>
    /// <param name="Enter">Goes where the step shows, as it begins.</param>
    public sealed record Step(string Text, Func<Rect2?> Target, Action? Enter = null);

    private readonly IReadOnlyList<Step> _steps;
    private readonly Action _finished;
    private readonly PanelContainer _bubble;
    private readonly Label _text, _count;
    private readonly Button _next;
    private int _index = -1;
    private Rect2? _lit;
    private Tween? _typing;
    private float _pulse;

    public CareerGuide(string speaker, Texture2D? portrait, IReadOnlyList<Step> steps, Action finished)
    {
        _steps = steps;
        _finished = finished;
        ZIndex = 90;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Theme = CareerStyle.Notes;

        _bubble = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        var paper = CareerStyle.Box(CareerStyle.Paper, CareerStyle.PaperEdge, 3, 10, 16);
        paper.ShadowColor = new Color(0, 0, 0, 0.5f);
        paper.ShadowSize = 14;
        paper.ShadowOffset = new Vector2(0, 6);
        _bubble.AddThemeStyleboxOverride("panel", paper);
        AddChild(_bubble);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        _bubble.AddChild(row);
        row.AddChild(Portrait(speaker, portrait));

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        row.AddChild(column);
        column.AddChild(CareerStyle.Text(speaker, 20, CareerStyle.PaperEdge));
        _text = CareerStyle.Text("", 21, CareerStyle.Ink, wrap: true);
        _text.CustomMinimumSize = new Vector2(500, 0);
        _text.AddThemeConstantOverride("line_spacing", 2);
        column.AddChild(_text);
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        var skip = CareerStyle.Button("Skip the tour", End, 18);
        buttons.AddChild(skip);
        _count = CareerStyle.Text("", 16, CareerStyle.InkDim);
        _count.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _count.VerticalAlignment = VerticalAlignment.Center;
        buttons.AddChild(_count);
        _next = CareerStyle.Button("Next  >", Next, 20, primary: true);
        buttons.AddChild(_next);
        column.AddChild(buttons);
        foreach (var b in new[] { skip, _next }) b.FocusMode = FocusModeEnum.All;
    }

    public override void _Ready()
    {
        PadFocus.Cover(this, _next);
        _next.GrabFocus();
        Next();
    }

    /// <summary>The speaker's picture, or their initial in a circle when there's none.</summary>
    private static Control Portrait(string speaker, Texture2D? portrait)
    {
        var size = new Vector2(112, 112);
        if (portrait is not null)
            return new TextureRect { Texture = portrait, CustomMinimumSize = size, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest };
        var badge = new PanelContainer { CustomMinimumSize = size, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        badge.AddThemeStyleboxOverride("panel", CareerStyle.Box(CareerStyle.TitleBar, CareerStyle.PaperEdge, 3, 56));
        var initial = CareerStyle.Text(speaker.Length > 0 ? speaker[..1].ToUpperInvariant() : "?", 56, CareerStyle.Paper);
        initial.HorizontalAlignment = HorizontalAlignment.Center;
        initial.VerticalAlignment = VerticalAlignment.Center;
        badge.AddChild(initial);
        return badge;
    }

    /// <summary>Shows the rest of the text being written, else goes to the next step (the last one ends the tour).</summary>
    private void Next()
    {
        if (_typing is { } typing && typing.IsRunning())
        {
            typing.Kill();
            _text.VisibleRatio = 1;
            return;
        }
        if (++_index >= _steps.Count)
        {
            End();
            return;
        }
        var step = _steps[_index];
        step.Enter?.Invoke();
        _text.Text = step.Text;
        _text.VisibleRatio = 0;
        _typing = CreateTween();
        _typing.TweenProperty(_text, "visible_ratio", 1f, Math.Clamp(step.Text.Length / 90.0, 0.3, 1.6));
        _count.Text = $"{_index + 1} / {_steps.Count}";
        _next.Text = _index == _steps.Count - 1 ? "Let's go!" : "Next  >";
    }

    private void End()
    {
        if (IsQueuedForDeletion()) return;
        QueueFree();
        _finished();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // Back doesn't leave the tour by mistake: it only finishes the text being written.
        if (!e.IsActionPressed("ui_cancel")) return;
        if (_typing is { } typing && typing.IsRunning())
        {
            typing.Kill();
            _text.VisibleRatio = 1;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        _pulse += (float)delta;
        _lit = _index >= 0 && _index < _steps.Count ? _steps[_index].Target() : null;
        PlaceBubble();
        QueueRedraw();
    }

    /// <summary>Below what is lit if it fits, else above it, else at the bottom of the screen; kept on the screen.</summary>
    private void PlaceBubble()
    {
        var screen = Size;
        var size = _bubble.GetCombinedMinimumSize();
        _bubble.Size = size;
        const float gap = 18, margin = 16;
        Vector2 at;
        if (_lit is { } lit)
        {
            float below = lit.End.Y + gap, above = lit.Position.Y - gap - size.Y;
            float y = below + size.Y <= screen.Y - margin ? below : above >= margin ? above : screen.Y - size.Y - margin;
            at = new Vector2(lit.GetCenter().X - size.X / 2, y);
        }
        else at = new Vector2((screen.X - size.X) / 2, screen.Y - size.Y - 40);
        at.X = Math.Clamp(at.X, margin, Math.Max(margin, screen.X - size.X - margin));
        at.Y = Math.Clamp(at.Y, margin, Math.Max(margin, screen.Y - size.Y - margin));
        _bubble.Position = at;
    }

    /// <summary>The screen darkened around what is lit, with a breathing gold edge around it.</summary>
    public override void _Draw()
    {
        var shade = new Color(0, 0, 0, 0.55f);
        var screen = new Rect2(Vector2.Zero, Size);
        if (_lit is not { } lit)
        {
            DrawRect(screen, new Color(0, 0, 0, 0.35f));
            return;
        }
        var hole = lit.Grow(8).Intersection(screen);
        DrawRect(new Rect2(0, 0, Size.X, hole.Position.Y), shade);
        DrawRect(new Rect2(0, hole.End.Y, Size.X, Size.Y - hole.End.Y), shade);
        DrawRect(new Rect2(0, hole.Position.Y, hole.Position.X, hole.Size.Y), shade);
        DrawRect(new Rect2(hole.End.X, hole.Position.Y, Size.X - hole.End.X, hole.Size.Y), shade);
        float glow = 0.6f + 0.4f * Mathf.Sin(_pulse * 4);
        DrawRect(hole, new Color(CareerStyle.Gold, glow), filled: false, width: 4);
        DrawRect(hole.Grow(4), new Color(CareerStyle.Gold, glow * 0.35f), filled: false, width: 3);
    }
}
