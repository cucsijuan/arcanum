// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// What every game's board has around its table: the in-game menu, the buttons of the top right corner (turn, undo, log),
/// the question panel, the large preview of a card, the log, announcements with their arrows, floating numbers and the end
/// of the game. A game's board builds the parts it wants in its own layout, draws its table and answers the pending
/// decisions; this class knows no game's rules.
/// </summary>
public abstract partial class BoardScreen : Control
{
    protected readonly Label _turnNumber = BoardStyle.MakeLabel("1", 22, bold: true);
    protected readonly ArrowLayer _arrows = new();
    protected readonly Announcer _announcer = new();
    protected Button _undoButton = null!;
    protected readonly Control _menu = new();
    protected Button? _newGameItem;

    // ---------------------------------------------------------------- what the game's board says

    /// <summary>Draws the board again as the game stands now.</summary>
    protected abstract void Refresh();

    /// <summary>The match on this board; null before it starts.</summary>
    protected abstract IMatchSession? Match { get; }

    /// <summary>A question waits for this screen's answer.</summary>
    private bool HasQuestion => Match?.Question is not null;

    /// <summary>Starts a new game like this one.</summary>
    protected abstract void NewGame();

    /// <summary>Takes the last decision back, where the game allows it.</summary>
    protected virtual void Undo() { }

    /// <summary>The game belongs to an event: it ends with a way back to it instead of a new game.</summary>
    protected bool InEvent => Event is not null || Hosted is not null && App.Instance.Online.EventSession is not null;

    /// <summary>The event the match on this device is part of; null: none, or one run by a host.</summary>
    protected virtual EventHook? Event => _event;
    private readonly EventHook? _event = TakeEvent();
    private bool _resultReported;

    private static EventHook? TakeEvent()
    {
        if (App.Instance is not { } app) return null; // a board opened on its own (tests) is made before the application is
        var pending = app.PendingEvent;
        app.PendingEvent = null;
        return pending;
    }

    /// <summary>The match is over: its event is told who won, once (the winning seat; null: a draw).</summary>
    protected void ReportWinner(int? winner)
    {
        if (Event is not { } hook || _resultReported) return;
        _resultReported = true;
        hook.RecordWinner(winner);
    }

    /// <summary>A new game can be started from here (not in a game someone else runs).</summary>
    protected virtual bool CanStartNewGame => true;

    /// <summary>The match is over: back to the event it is part of.</summary>
    protected void BackToEvent()
    {
        if (Event is { } hook) App.Instance.GoTo(hook.ReturnScene);
        else if (App.Instance.Online.EventSession is not null) App.Instance.Online.BackToEvent();
    }

    /// <summary>A panel of the board open over the table (its stops): Esc or the back button closes it. Null: none.</summary>
    protected virtual Control? OpenPanel => null;

    // ---------------------------------------------------------------- corner, menu

    /// <summary>The top right corner: menu, turn counter, undo and log.</summary>
    protected void BuildCorner()
    {
        // Top-right: menu, turn counter, undo, log.
        var corner = new VBoxContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -62, OffsetTop = 14, OffsetRight = -14 };
        corner.AddThemeConstantOverride("separation", 8);
        var menu = BoardStyle.MakeButton("≡", 22, compact: true);
        BoardStyle.RaiseLabel(menu, 3);
        menu.CustomMinimumSize = new Vector2(48, 40);
        menu.Pressed += () => _menu.Visible = true;
        menu.TooltipText = Loc.T("Menu");
        corner.AddChild(menu);

        var turnBox = new PanelContainer { CustomMinimumSize = new Vector2(48, 48) };
        turnBox.AddThemeStyleboxOverride("panel", BoardStyle.Box(BoardStyle.Panel, 6, BoardStyle.PanelBorder, 1));
        var turnStack = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        turnStack.AddThemeConstantOverride("separation", -4);
        var turnTitle = BoardStyle.MakeLabel(Loc.T("TURN"), 9, BoardStyle.TextDim);
        turnTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _turnNumber.HorizontalAlignment = HorizontalAlignment.Center;
        turnStack.AddChild(turnTitle);
        turnStack.AddChild(_turnNumber);
        turnBox.AddChild(turnStack);
        corner.AddChild(turnBox);

        _undoButton = BoardStyle.MakeButton("↶", 22, compact: true);
        BoardStyle.RaiseLabel(_undoButton, 4);
        _undoButton.CustomMinimumSize = new Vector2(48, 40);
        _undoButton.TooltipText = Loc.T("Undo (Ctrl+Z)");
        _undoButton.Pressed += Undo;
        corner.AddChild(_undoButton);

        // The log, with a badge for its unread entries.
        var logButton = BoardStyle.MakeButton(Loc.T("Log"), 13, compact: true);
        logButton.CustomMinimumSize = new Vector2(48, 40);
        logButton.TooltipText = Loc.T("Game log");
        logButton.Pressed += ToggleLog;
        var badge = new Panel { Position = new Vector2(34, -8), Size = new Vector2(20, 18), MouseFilter = MouseFilterEnum.Ignore, Name = "Badge" };
        badge.AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color("b3261e"), 9));
        _logBadge.HorizontalAlignment = HorizontalAlignment.Center;
        _logBadge.Size = badge.Size;
        badge.AddChild(_logBadge);
        logButton.AddChild(badge);
        corner.AddChild(logButton);
        AddChild(corner);
    }

    /// <summary>In-game menu opened from the ≡ button (or Escape).</summary>
    protected void BuildMenu()
    {
        _menu.SetAnchorsPreset(LayoutPreset.FullRect);
        _menu.ZIndex = BoardStyle.Z.Menu;
        _menu.Visible = false;
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.6f), AnchorRight = 1, AnchorBottom = 1 };
        shade.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) _menu.Visible = false; };
        _menu.AddChild(shade);

        var panel = new PanelContainer();
        panel.SetAnchorsPreset(LayoutPreset.Center);
        panel.GrowHorizontal = GrowDirection.Both;
        panel.GrowVertical = GrowDirection.Both;
        panel.AddThemeStyleboxOverride("panel", BoardStyle.DialogBox(PanelKind.Modal, BoardStyle.Panel, 12, BoardStyle.PanelBorder, 1, artPadding: 24));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        var title = BoardStyle.MakeTitle(Loc.T("Menu"), 24);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        box.AddChild(UiArt.Divider());
        Button Item(string text, Action action, bool primary = false)
        {
            var button = BoardStyle.MakeModalButton(text, primary, 20);
            button.CustomMinimumSize = new Vector2(280, 40);
            button.Pressed += () => { _menu.Visible = false; action(); };
            box.AddChild(button);
            return button;
        }
        Item(Loc.T("Resume"), () => { }, primary: true);
        _newGameItem = Item(Loc.T("New game (same decks)"), () => NewGame());
        // Not in an event's game: its result counts.
        _menu.VisibilityChanged += () => { if (_menu.Visible && _newGameItem is not null) _newGameItem.Visible = !InEvent && CanStartNewGame && Hosted is null; };
        Item(Loc.T("Main menu"), () => App.Instance.GoTo(App.MainMenuScene));
        panel.AddChild(box);
        _menu.AddChild(panel);
        AddChild(_menu);
        Arcanum.UI.PadFocus.OfferWhenShown(_menu);
        ReturnToQuestion(_menu);
    }

    /// <summary>Once <paramref name="over"/> (the menu, a panel over the table) closes, the keys go back to the question's answer.</summary>
    protected void ReturnToQuestion(Control over) => over.VisibilityChanged += () =>
    {
        if (over.Visible) return;
        Callable.From(() =>
        {
            if (IsInsideTree() && !over.Visible && !_menu.Visible && OpenPanel is null && _actionPanel.Visible)
                Arcanum.UI.PadFocus.Offer(_actionPanel, PanelAnswer());
        }).CallDeferred();
    };

    // ---------------------------------------------------------------- announcements, floating numbers

    /// <summary>The arrows and the announcements over the table.</summary>
    protected void BuildAnnouncer()
    {
        _announcer.ZIndex = BoardStyle.Z.Announcer;
        _announcer.ArrowsChanged += arrows => _arrows.SetOverlayArrows(arrows);
        _announcer.Shown += PreviewGivesWay;
        AddChild(_announcer);
    }

    protected ulong _holdUntilMs;

    protected void Hold(double seconds) =>
        _holdUntilMs = Math.Max(_holdUntilMs, Time.GetTicksMsec() + (ulong)(seconds * BoardStyle.AnimationScale * 1000));

    /// <summary>The board is still showing what happened: the game waits (see <see cref="PresentationAsync"/>).</summary>
    protected virtual bool IsPresenting => _announcer.Busy || Time.GetTicksMsec() < _holdUntilMs;

    /// <summary>Completes once queued announcements and short holds are over.</summary>
    protected async Task PresentationAsync()
    {
        while (IsInstanceValid(this) && IsPresenting)
            await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
    }

    /// <summary>The number floating over each life counter or card right now, to add the next change of the same kind to it.</summary>
    protected readonly Dictionary<string, (Label Label, int Total, ulong At)> _floats = new();

    protected readonly Dictionary<Label, Tween> _floatTweens = new();

    /// <summary>
    /// Shows a life or damage change as a floating number; a change of the same kind to the same place soon after (the same
    /// ability resolving again and again) adds to the number already floating instead of showing another. Returns whether
    /// a new number was shown (the burst and flash go with the first one only).
    /// </summary>
    /// <param name="key">What the change is about (the place and the card causing it); null: never added to another.</param>
    protected bool FloatChange(string? key, int change, Vector2 globalCenter, Color color, float rise)
    {
        if (key is not null && _floats.TryGetValue(key, out var shown) && IsInstanceValid(shown.Label) && Time.GetTicksMsec() - shown.At < 1500 * BoardStyle.AnimationScale)
        {
            int total = shown.Total + change;
            var label = shown.Label;
            label.Text = total > 0 ? $"+{total}" : $"{total}";
            // Seen again from the start: the fading begins anew.
            if (_floatTweens.Remove(label, out var old)) old.Kill();
            label.Modulate = Colors.White;
            var fade = label.CreateTween();
            fade.TweenProperty(label, "modulate:a", 0.0f, 0.5 * BoardStyle.AnimationScale).SetDelay(0.9 * BoardStyle.AnimationScale);
            fade.TweenCallback(Callable.From(() => { _floatTweens.Remove(label); label.QueueFree(); }));
            _floatTweens[label] = fade;
            _floats[key] = (label, total, Time.GetTicksMsec());
            return false;
        }
        var made = SpawnFloatingText(change > 0 ? $"+{change}" : $"{change}", globalCenter, color, rise);
        if (key is not null) _floats[key] = (made, change, Time.GetTicksMsec());
        return true;
    }

    protected Label SpawnFloatingText(string text, Vector2 globalCenter, Color color, float rise = 60)
    {
        var label = BoardStyle.MakeLabel(text, 34, color);
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        label.ZIndex = BoardStyle.Z.Floaters;
        AddChild(label);
        label.ResetSize();
        label.GlobalPosition = globalCenter - label.Size / 2;
        var tween = label.CreateTween().SetParallel();
        float k = BoardStyle.AnimationScale;
        tween.TweenProperty(label, "position:y", label.Position.Y - rise, 1.1 * k).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        tween.TweenProperty(label, "modulate:a", 0.0f, 0.5 * k).SetDelay(0.6 * k);
        tween.Chain().TweenCallback(Callable.From(() => { _floatTweens.Remove(label); label.QueueFree(); }));
        _floatTweens[label] = tween;
        return label;
    }

    // ---------------------------------------------------------------- end of the game

    protected readonly Control _gameOver = new();
    protected readonly Label _gameOverText = BoardStyle.MakeTitle("", 42);
    protected readonly Label _gameOverReasons = BoardStyle.MakeLabel("", 18, BoardStyle.TextDim);
    private Button? _newGameButton, _backToEventButton;

    protected void BuildGameOver()
    {
        // Game over overlay.
        _gameOver.SetAnchorsPreset(LayoutPreset.FullRect);
        _gameOver.Visible = false;
        _gameOver.ZIndex = BoardStyle.Z.GameOver;
        _gameOver.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.7f), AnchorRight = 1, AnchorBottom = 1 });
        var overBox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, AnchorRight = 1, AnchorBottom = 1 };
        overBox.AddThemeConstantOverride("separation", 24);
        _gameOverText.HorizontalAlignment = HorizontalAlignment.Center;
        overBox.AddChild(_gameOverText);
        _gameOverReasons.HorizontalAlignment = HorizontalAlignment.Center;
        overBox.AddChild(_gameOverReasons);
        var again = BoardStyle.MakePrimaryButton(Loc.T("New game"), 20);
        again.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        again.CustomMinimumSize = new Vector2(220, 52);
        again.Pressed += () => NewGame();
        overBox.AddChild(again);
        _newGameButton = again;
        var back = BoardStyle.MakePrimaryButton(Loc.T("Back to event"), 20);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        back.CustomMinimumSize = new Vector2(220, 52);
        back.Visible = false;
        back.Pressed += BackToEvent;
        overBox.AddChild(back);
        _backToEventButton = back;
        var toMenu = BoardStyle.MakeButton(Loc.T("Main menu"), 18);
        toMenu.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        toMenu.CustomMinimumSize = new Vector2(220, 46);
        toMenu.Pressed += () => App.Instance.GoTo(App.MainMenuScene);
        overBox.AddChild(toMenu);
        _gameOver.AddChild(overBox);
        AddChild(_gameOver);
        Arcanum.UI.PadFocus.OfferWhenShown(_gameOver);
    }

    protected void ShowGameOver(string message)
    {
        var lines = message.Split('\n', 2);
        _gameOverText.Text = lines[0];
        _gameOverReasons.Text = lines.Length > 1 ? lines[1] : "";
        bool shown = _gameOver.Visible;
        _gameOver.Visible = true;
        _actionPanel.Visible = false;
        if (_newGameButton is not null) _newGameButton.Visible = !InEvent && CanStartNewGame;
        if (_backToEventButton is not null)
        {
            _backToEventButton.Visible = InEvent;
            if (Event?.ReturnText is { } text) _backToEventButton.Text = text;
        }
        // It covers the table: the controller's arrows reach only its buttons, its main one first.
        if (shown) return;
        Control? first = _backToEventButton is { Visible: true } ? _backToEventButton : _newGameButton is { Visible: true } ? _newGameButton : null;
        Arcanum.UI.PadFocus.Cover(_gameOver, first);
    }

    // ---------------------------------------------------------------- match

    public override void _Process(double delta) => Match?.Poll();

    public override void _ExitTree() => Match?.Leave();

    // ---------------------------------------------------------------- keys

    /// <summary>
    /// Whether Space gives the question's default answer: not while the menu or a panel is open over the table, nor when it presses the
    /// focused button (a button doesn't keep the key to itself).
    /// </summary>
    protected bool SpaceAnswers => !_menu.Visible && OpenPanel is null && GetViewport().GuiGetFocusOwner() is not BaseButton;

    public override void _Input(InputEvent @event)
    {
        // A button or a card clicked with the mouse doesn't keep the focus: Space goes on answering the question.
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
            Callable.From(() =>
            {
                if (IsInsideTree() && GetViewport().GuiGetFocusOwner() is { } clicked and (BaseButton or CardNode) && IsAncestorOf(clicked)) clicked.ReleaseFocus();
            }).CallDeferred();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (PadFocus.IsStray(@event)) return;
        // Esc or the back button closes what is open, the menu first (it is on top); with nothing open, Esc opens the menu.
        bool escape = @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape };
        if (escape || @event.IsActionPressed("ui_cancel"))
        {
            if (_menu.Visible) _menu.Visible = false;
            else if (OpenPanel is { } open) open.Visible = false;
            else if (escape) _menu.Visible = true;
            else return;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_menu.Visible) return; // it covers the board: the board's keys wait

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Z, CtrlPressed: true })
        {
            Undo();
            GetViewport().SetInputAsHandled();
            return;
        }

        // T (the controller's − button) shows the previewed card's rules text beside it (and keeps doing so for later
        // previews) or hides it.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.T } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back }
            && _preview.Visible && _previewShown is not null)
        {
            _previewShowsText = !_previewShowsText;
            ShowPreviewFace();
            GetViewport().SetInputAsHandled();
            return;
        }

        // F (the controller's R button) flips the preview of a double-faced card to its other face and back.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder }
            && _preview.Visible && _previewShown?.OtherFace is not null)
        {
            _previewOtherFace = !_previewOtherFace;
            ShowPreviewFace();
            GetViewport().SetInputAsHandled();
            return;
        }

        // Space gives the default answer (the gold one, wherever it stands); a question without one waits for a choice.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space } && _actionPanel.Visible && SpaceAnswers)
        {
            if (_primaryAction is { Disabled: false } primary && IsInstanceValid(primary) && !primary.IsQueuedForDeletion())
                primary.EmitSignal(BaseButton.SignalName.Pressed);
            GetViewport().SetInputAsHandled();
        }
    }
}
